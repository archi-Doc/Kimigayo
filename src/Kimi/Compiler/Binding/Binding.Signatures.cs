// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.CompilerServices;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// Signatures: a declaration's header, its declared signature (FnSig) and the signature rules of a member group.
// - Responsibility: BindHeader, the owner of Binding.DeclQuery's Signature kind, binds a function's, property's or annotated variable's
//   header when first demanded (BindDeclarations' header loop forces the rest), once per pass, except while a withheld node (Withheld)
//   keeps a function's header open: BindFunctionHeader then leaves it unbound (AbandonQuery), and a later BindHeader binds it again
//   (never while an associated-inference request is open: its runs read the header bound before it, Binding.AssociatedInference.Demand). A
//   demand while the header is being bound returns, and an anonymous function's header belongs to its expression context.
//   FnSig is the one read of a callable's declared signature (SPEC 9.1: generic count and ordered parameter Types, the receiver
//   included; with its result, Origin count and binder): a view over what the header published, read by every signature comparison,
//   the 7.3 receiver shape and the 7.4 checker's correspondence (Binding.ParameterShapes) included; the generic slots' kinds are the
//   bound Schema's (SameGenericShape) and the syntax's (SameExplicitArgumentShape, SameSlotKinds), read once their counts compared equal.
//   ValidateSignatures checks a member group's one receiver shape (SPEC 7.3), its duplicate overloads (SPEC 9.1, by SharesSignature,
//   only between functions of one SignatureHash: a hash per function, so the check is linear in a group whose Signatures differ within
//   the top two layers of their parameter Types; Signatures that differ only deeper share a hash and are compared pairwise, as every two
//   functions of one generic count are in a group that holds a defaulted parameter: any of them may be left out)
//   and a Contract's same-name requirements with those they inherit (SPEC 8.4.2).
// - Inputs: the declared symbols and scopes; the bound parameter Types. Outputs: each header's Type, its Signature state (BeginQuery,
//   CompleteQuery, AbandonQuery; FailQuery and the declaration's CyclicBinding_Kd by the kind's re-entry rule, ReenterHeader), FnSig,
//   and the ReceiverShapeMismatch and Duplicate failures; the parameter-shape checks are Binding.ParameterShapes.cs's.
// - Invariants: a header is its declaration's, never the body that demands it (BindHeader binds it outside any body). FnSig copies
//   nothing: a function's parameter Types are its parameter symbols' (BindFunctionHeader's: the Types BindType published on its
//   parameters, BindType's formed value while a withheld node (Withheld) keeps the header open), its result the symbol's Type (likewise),
//   its receiver index the declaration's `self` parameter (Binding.Indexing); an accessor's are its BoundAccessor's (BindPropertyHeader);
//   a Case construction's are its Case's payload Types (BoundEnumCase.Payload).
// - Prohibitions: no call is selected and no overload ranked here; ValidateSignatures only fails declarations; no signature
//   comparison reads a function's parameter Types, receiver index, result or generic count other than through FnSig; SignatureHash
//   reads nothing SignatureEquals does not compare, and both classify a Type's kind only by SignaturePartsCompared and
//   SignatureSymbolBySlot, so two functions of one Signature never have different hashes. A value call's FnSig (its callee's
//   Function Type) is read only as FunctionType: its other members, Parameter included, read a function's or an accessor's header
//   or a Case's payloads.
public sealed partial class Binding
{
    // SPEC 9.1: the member group being checked, its functions in chain order, each with its SignatureHash (null: an unbound parameter
    // Type), in a group with a defaulted parameter its generic count alone, and the index of the next later function of that hash (-1:
    // none). Cleared after the check, so no group stays alive between passes; its capacity is reused, so a warm rebind allocates nothing.
    private readonly List<(BindingSymbol Symbol, FunctionKoto Function, int? Hash, int SameHash)> signatureGroup = [];

    // SignatureGroup's scratch: each hash's latest function in the group being linked; empty between groups (each removes its own).
    private readonly Dictionary<int, int> signatureHashes = [];

    // PLAN G140, G4001: the pairs of parts that one comparison has decided, SignatureEquals' (Proven or Refuted) and, in a query of its own,
    // FormedRelation's or IdentityClasses.Distinct's (Unknown: no known difference).
    private readonly TypeMemo<(BoundType A, BoundType B), ConstraintProof> signaturePairs = new();

    // The hashes and comparisons of this run's duplicate check (SPEC 9.1).
    private int duplicateSteps;

    /// <summary>Gets the hashes and comparisons of the latest run's duplicate check (SPEC 9.1), which a scaling check reads.</summary>
    internal int DuplicateCheckWork => this.duplicateSteps;

    /// <summary>Gets the receiver shape of a function with a receiver (SPEC 7.3): its receiver's Semantics, or null.</summary>
    private static SemanticsKind? ReceiverShape(BindingSymbol symbol)
        => symbol is { Kind: BindingSymbolKind.Function, Declaration: FunctionKoto { IsSpecialization: false } function } &&
            new FnSig(function) is { ReceiverIndex: >= 0 } signature && signature.Input(signature.ReceiverIndex) is { } receiver ? receiver.Semantics : null;

    // SPEC 9.1: whether two declared parameters are one slot number of the two binders, or one symbol; a made selector's symbol is no other's.
    private static bool SameSlot(BindingSymbol? a, BindingSymbol? b, Koto aBinder, Koto bBinder)
        => ReferenceEquals(a, b) || (a is { Selected: null } && b is { Selected: null } && ReferenceEquals(a.Scope.Owner, aBinder) && ReferenceEquals(b.Scope.Owner, bBinder) && a.Slot == b.Slot);

    // SPEC 9.1: whether SignatureEquals compares a Type's parts; a generic parameter or a target projection is its slot alone.
    private static bool SignaturePartsCompared(BoundTypeKind kind) => kind is not (BoundTypeKind.Parameter or BoundTypeKind.TargetProjection);

    // SPEC 9.1: whether SignatureEquals compares a Type's symbol by slot number under the two binders (SignatureSlotEquals: a made selector's
    // by the Type that it stands for), not by identity.
    private static bool SignatureSymbolBySlot(BoundTypeKind kind)
        => !SignaturePartsCompared(kind) || kind is BoundTypeKind.SemanticsApplication or BoundTypeKind.SemanticsAdaptation;

    // SPEC 9.1: a hash of a function's declared Signature (its generic count and ordered parameter Types), or null when a parameter Type
    // is unbound (such a Signature equals no other). Equal Signatures have equal hashes: it reads, of each parameter Type and of its
    // direct parts where SignaturePartsCompared, only what SignatureEquals compares before any part (SignatureLayer), below their Semantics
    // and pair layers, for a declaration may read a pair layer as its head (SharesSignature).
    private static int? SignatureHash(FnSig signature)
    {
        var hash = HashCode.Combine(signature.GenericCount, signature.InputCount);
        for (var i = 0; i < signature.InputCount; i++)
        {
            if (Bare(signature.Input(i)) is not { } input)
            {
                return null;
            }

            hash = HashCode.Combine(hash, SignatureLayer(input));
            var parts = SignaturePartsCompared(input.Kind) ? input.Components.Count : 0;
            for (var p = 0; p < parts; p++)
            {
                hash = HashCode.Combine(hash, SignatureLayer(Bare(input.Components[p])!));
            }
        }

        return hash;
    }

    // `type` below its Semantics and pair layers.
    private static BoundType? Bare(BoundType? type)
    {
        while (type is { Kind: BoundTypeKind.SemanticsApplication or BoundTypeKind.Semantics, Components.Count: 1 })
        {
            type = type.Components[0];
        }

        return type;
    }

    // What SignatureEquals compares of a Type before its parts: Kind, Semantics, Length, the part count and the symbol, by slot number
    // where SignatureSymbolBySlot and by identity elsewhere.
    private static int SignatureLayer(BoundType type)
        => HashCode.Combine(type.Kind, type.Semantics, type.Length, type.Components.Count, SignatureSymbolBySlot(type.Kind) ? type.Symbol?.Root.Slot ?? -1 : RuntimeHelpers.GetHashCode(type.Symbol));

    // SPEC 9.1: whether two Types are one under their binders (`a` under `aBinder`, `b` under `bBinder`): the same layer
    // (SameSignatureLayer) and, where SignaturePartsCompared, the same parts. The binders are the comparison's, so a pair of parts has one
    // answer in it and is decided once, however many places share it (signaturePairs).
    private bool SignatureEquals(BoundType a, BoundType b, Koto aBinder, Koto bBinder)
    {
        var query = this.signaturePairs.Begin(this.storageVersion);
        try
        {
            return this.SignatureEquals(a, b, aBinder, bBinder, query);
        }
        finally
        {
            this.signaturePairs.End(query);
        }
    }

    private bool SignatureEquals(BoundType a, BoundType b, Koto aBinder, Koto bBinder, uint query)
    {
        if (ReferenceEquals(a, b))
        {
            return true;
        }

        if (this.signaturePairs.TryGet((a, b), query, out var proof))
        {
            return proof == ConstraintProof.Proven;
        }

        var equal = this.SameSignatureLayer(a, b, aBinder, bBinder, query);
        for (var i = 0; equal && SignaturePartsCompared(a.Kind) && i < a.Components.Count; i++)
        {
            equal = this.SignatureEquals(a.Components[i], b.Components[i], aBinder, bBinder, query);
        }

        this.signaturePairs.Set((a, b), query, equal ? ConstraintProof.Proven : ConstraintProof.Refuted);
        return equal;
    }

    private bool SignatureSlotEquals(BindingSymbol? a, BindingSymbol? b, Koto aBinder, Koto bBinder, uint query)
        => a?.Selected is { } left && b?.Selected is { } right ? this.SignatureEquals(left, right, aBinder, bBinder, query) : SameSlot(a, b, aBinder, bBinder);

    // What SignatureEquals compares at one node before its parts (SignatureLayer's fields, the lengths under the binders, and the symbol:
    // by slot number where SignatureSymbolBySlot, by identity elsewhere; a Type without compared parts is decided here).
    private bool SameSignatureLayer(BoundType a, BoundType b, Koto aBinder, Koto bBinder, uint query)
    {
        if (a.Kind != b.Kind || a.Semantics != b.Semantics || a.Length != b.Length || !SameLengthSignature(a.LengthExpression, b.LengthExpression, aBinder, bBinder) || a.Components.Count != b.Components.Count || a.LengthArguments.Length != b.LengthArguments.Length)
        {
            return false;
        }

        for (var i = 0; i < a.LengthArguments.Length; i++)
        {
            if (!SameLengthSignature(a.LengthArguments[i], b.LengthArguments[i], aBinder, bBinder))
            {
                return false;
            }
        }

        if (!SignaturePartsCompared(a.Kind))
        {
            return this.SignatureSlotEquals(a.Symbol, b.Symbol, aBinder, bBinder, query);
        }

        if (a.Components.Count == 0)
        {
            return a.Symbol is not null && ReferenceEquals(a.Symbol, b.Symbol);
        }

        return SignatureSymbolBySlot(a.Kind) ? this.SignatureSlotEquals(a.Symbol, b.Symbol, aBinder, bBinder, query) : a.Symbol == b.Symbol;
    }

    // SPEC 8.6.3, 8.8.2 ("with both sides normalized there"), 8.2.3: the one relation of a requirement's Type `a` with an implementation's
    // `b`, each as its side reads it (RequirementPart, ContractType) and here in its class's form in the conformance scope `scope`
    // (ClassForm), whose identity premises are the condition's, the declaration's and the requirement's: under `T is B`, `x: T`
    // implements `x: B`. Read by MatchesRequirement, by CompareCallableContracts and by a stored Field's bridge (MatchPropertyOperation's
    // storage arms, the Field's Type against the required one; O-639 (e) A4-2); SignatureEquals stays the identity its other readers ask;
    // Types that are identical as given form nothing.
    private ConstraintProof SignatureRelation(BoundType a, BoundType b, Koto aBinder, Koto bBinder, BindingScope scope, QuerySite site)
    {
        if (this.SignatureEquals(a, b, aBinder, bBinder))
        {
            return ConstraintProof.Proven;
        }

        (a, b) = (this.ClassForm(a, scope, out _), this.ClassForm(b, scope, out _));
        var (equal, formed) = (this.signaturePairs.Begin(this.storageVersion), this.signaturePairs.Begin(this.storageVersion));
        try
        {
            return this.FormedRelation(a, b, aBinder, bBinder, scope, site, equal, formed);
        }
        finally
        {
            this.signaturePairs.End(formed);
            this.signaturePairs.End(equal);
        }
    }

    // SPEC 8.6.3, 8.5.5 (R7-C2e2 e2-5b, design R1.1, R2.3, R2.10 N2 and R3.3.5): SignatureRelation of two formed Types at the
    // conformance's use `site`, SignatureEquals' walk in three values. At each node a pair identical under the binders (SignatureEquals) is Proven and not descended; a side no evidence decides
    // (R9's HeldSide: a projection that depends on a missing associated Type of the current definition or rests on a value held pending in
    // the run, ProjectionOutcome.Undecided, or a projection rested on a reached limit's record, whose record joins the proof's limit) is
    // Unknown and binds nothing; a differing layer is Refuted; the parts are conjoined (CombineProof), so a mismatched sibling of an
    // undecided part refutes the pair. Each pair of parts is decided once a comparison, as SignatureEquals decides it (`equal`, its query; `formed`, this walk's).
    private ConstraintProof FormedRelation(BoundType a, BoundType b, Koto aBinder, Koto bBinder, BindingScope scope, QuerySite site, uint equal, uint formed)
    {
        if (this.SignatureEquals(a, b, aBinder, bBinder, equal))
        {
            return ConstraintProof.Proven;
        }

        if (this.signaturePairs.TryGet((a, b), formed, out var proof))
        {
            return proof;
        }

        if (this.HeldSide(a, this.UndecidedProjection(a, scope, site), scope) || this.HeldSide(b, this.UndecidedProjection(b, scope, site), scope))
        {
            proof = ConstraintProof.Unknown;
        }
        else
        {
            proof = this.SameSignatureLayer(a, b, aBinder, bBinder, equal) ? ConstraintProof.Proven : ConstraintProof.Refuted;
            for (var i = 0; SignaturePartsCompared(a.Kind) && i < a.Components.Count && proof != ConstraintProof.Refuted; i++)
            {
                proof = CombineProof(proof, this.FormedRelation(a.Components[i], b.Components[i], aBinder, bBinder, scope, site, equal, formed), true);
            }
        }

        this.signaturePairs.Set((a, b), formed, proof);
        return proof;
    }

    private void BindHeader(BindingSymbol symbol)
    {
        // While an associated-inference request is open no header is bound: its runs read the headers bound before it (R7-C4 design R4,
        // ruling 6 (ii)).
        if (this.inferenceRequest >= 0 || symbol.Declaration is FunctionKoto { IsAnonymous: true })
        {
            // An anonymous header belongs to its fixed expression context, including on a later binding pass.
            return;
        }

        switch (this.BeginQuery(symbol, DeclQueryKind.Signature))
        {
            case DeclState.Running:
                this.ReenterHeader(symbol);
                return;
            case not DeclState.NotStarted:
                return;
        }

        // A header is its declaration's, never the body that binds it lazily (SPEC 15.6.1; DECISIONS R4-M101 E3), nor a later clause that
        // introduces one of its sets (OriginCandidate's rule, PLAN G2437).
        var (saved, clause) = (this.EnterBody(default), this.bindingConstraintTypes);
        this.bindingConstraintTypes &= !this.clausesBindable;
        var judge = this.SuspendJudge(); // Nor is it part of the selection whose judgment demands it (a body's function's header; PLAN G2945):
        var evaluation = (this.candidateTrials, this.resolutionWork, this.resolutionLimited); // its fits record (RecordsFacts), and its resolutions count their own.
        this.candidateTrials = 0;
        var proofs = (this.bindingContainerHeader, this.unreadyReads); // Nor does an answer that binds it rest on what it asked too early.
        this.bindingContainerHeader = HeaderRank(symbol) == DeclarationRank;
        try
        {
            if (symbol.Declaration is FunctionKoto function)
            {
                if (!this.BindFunctionHeader(symbol, function))
                {
                    this.AbandonQuery(symbol, DeclQueryKind.Signature);
                    return;
                }
            }
            else if (symbol.Property is { } property)
            {
                if (!this.BindPropertyHeader(property))
                {
                    this.AbandonQuery(symbol, DeclQueryKind.Signature);
                    return;
                }
            }
            else if (symbol.Declaration is VariableKoto variable && variable.TypeKoto is { } type)
            {
                symbol.Type = this.BindType(type, symbol.Scope);
            }

            this.CompleteQuery(symbol, DeclQueryKind.Signature);
        }
        finally
        {
            (this.formingBody, this.bindingConstraintTypes) = (saved, clause);
            (this.candidateTrials, this.resolutionWork, this.resolutionLimited) = evaluation;
            (this.bindingContainerHeader, this.unreadyReads) = proofs;
            this.ResumeJudge(judge);
        }
    }

    // The Signature kind's re-entry rule (Binding.DeclQuery's row; SPEC 4.2 "cyclic initializers are excluded", SPEC 9): a demand of a
    // Property's header while it is computed and its Type is not yet formed (its Type names the Property in a length) is CyclicBinding_Kd at the declaration, and the
    // query fails (Error), so a use of the Property in the pass, in the computation the re-entry interrupted too, rests on that record. The
    // cycle is recorded once per pass, at the header that started first (DECISIONS BU-105). Any other header's re-entry reads its output
    // as far as formed and records nothing (SPEC 10.5, 10.8).
    private void ReenterHeader(BindingSymbol symbol)
    {
        if (symbol.Property is not null && symbol.Type is null)
        {
            this.RecordPending(symbol.Declaration, BindingRequirement.Cycle, []);
            this.FailQuery(symbol, DeclQueryKind.Signature);
        }
    }

    // The groups and Contracts of the ranks lowest to highest (InRanks).
    private void ValidateSignatures(int lowest, int highest)
    {
        foreach (var scope in this.scopes.Values.In(this.pass))
        {
            foreach (var first in scope.Values.Values)
            {
                if (!InRanks(first, lowest, highest))
                {
                    continue;
                }

                // SPEC 7.4: the functions of one Name acquire corresponding parameters of overlapping Types in one mode; a Contract's
                // requirements are checked below with the ones they inherit.
                if (scope.Owner is not ContractKoto)
                {
                    this.ValidateParameterShapes(first);
                }

                var group = this.SignatureGroup(first);
                foreach (var (a, fa, _, sameHash) in group)
                {
                    var sa = new FnSig(fa);

                    // SPEC 7.3: every function with a receiver in one member group shares one receiver shape.
                    if (ReceiverShape(a) is { } shape)
                    {
                        for (var b = a.Next; b is not null; b = b.Next)
                        {
                            if (ReceiverShape(b) is { } other && other != shape)
                            {
                                // SPEC 23.1.2: a declaration that already failed, such as one whose receiver forms no Type, keeps its first
                                // failure, the input this mismatch rests on.
                                this.RecordFirst(fa, BindingRequirement.ReceiverShapeMismatch);
                                this.RecordFirst(b.Declaration, BindingRequirement.ReceiverShapeMismatch);
                            }
                        }
                    }

                    // SPEC 9.1: a later function with a Signature in common has the same SignatureHash; only those are compared, in chain order.
                    for (var k = sameHash; k >= 0; k = group[k].SameHash)
                    {
                        this.duplicateSteps++;
                        var (ra, rb) = this.SignaturesAsRead(fa, group[k].Function);
                        if (this.SharesSignature(ra, rb, out var whole) ||
                            (this.SignaturesAsWritten(fa, group[k].Function) is var (x, y) && this.SharesSignature(x, y, out whole)))
                        {
                            this.FailDuplicate(fa, group[k].Function, role: whole ? 0 : DefaultsOmitted);
                        }
                    }
                }
            }
        }

        this.signatureGroup.Clear();

        // SPEC 8.4.2: a Contract's same-name requirements, including those inherited by refinement, share one receiver shape.
        for (var n = 0; n < this.nodes.Count; n++)
        {
            if (this.nodes[n] is not ContractKoto contract || HirTables.Symbol(contract) is not { Contract: { } shape } symbol || !InRanks(symbol, lowest, highest))
            {
                continue;
            }

            foreach (var members in shape.MembersByName.Values)
            {
                this.ValidateContractParameterShapes(contract, members);
                SemanticsKind? expected = null;
                for (var i = 0; i < members.Count; i++)
                {
                    if (ReceiverShape(members[i].Symbol) is not { } current)
                    {
                        continue;
                    }

                    if (expected is null)
                    {
                        expected = current;
                    }
                    else if (expected != current)
                    {
                        // SPEC 23.1.2: as a member group's mismatch, a requirement that already failed keeps its first failure, the input
                        // this mismatch rests on.
                        this.RecordFirst(contract, BindingRequirement.ReceiverShapeMismatch);
                        if (ReferenceEquals(members[i].Symbol.Declaration.Parent, contract))
                        {
                            this.RecordFirst(members[i].Symbol.Declaration, BindingRequirement.ReceiverShapeMismatch);
                        }
                    }
                }
            }
        }
    }

    // SPEC 9.1 (DECISIONS Q80): whether some list of parameter Types is left of both functions, of one generic count, once defaulted parameters
    // are omitted, any of them, all or none; `whole`: none need be. `reached` holds the positions of b that a list left of a's inputs so far may
    // end before, so each two inputs are compared once. An unbound input equals none, and one with a default is omitted. SPEC 7.5, 9.1, 13.5.5 (DECISIONS
    // Q101): two whole Signatures are compared as each declaration reads its own pair layers, then as written (SignaturesAsWritten).
    private bool SharesSignature(FnSig a, FnSig b, out bool whole)
    {
        whole = a.GenericCount == b.GenericCount && a.InputCount == b.InputCount;
        if (a.GenericCount != b.GenericCount)
        {
            return false;
        }

        var count = b.InputCount;
        var scope = HirTables.Symbol(a.Function!)!.Scope; // of the member group
        var reached = this.RentSlotSet(count + 1);
        reached.Add(0);
        OmitDefaults(b, ref reached);
        for (var i = 0; i < a.InputCount && !reached.IsEmpty; i++)
        {
            var omitted = a.IsDefaulted(i);
            for (var j = count - 1; j >= 0; j--)
            {
                // From the last position down, so that an input of a matches one of b's alone.
                var equal = reached.Contains(j) && a.Input(i) is { } x && b.Input(j) is { } y && this.SignatureEquals(this.ContractType(x, scope), this.ContractType(y, scope), a.Binder, b.Binder);
                whole &= equal || i != j;
                if (equal)
                {
                    reached.Add(j + 1);
                }
                else if (!omitted)
                {
                    reached.Remove(j + 1);
                }
            }

            if (!omitted)
            {
                reached.Remove(0);
            }

            OmitDefaults(b, ref reached);
        }

        var shares = reached.Contains(count);
        this.ReturnSlotSet(reached);
        return shares;

        static void OmitDefaults(FnSig signature, ref SlotSet reached)
        {
            for (var j = 0; j < signature.InputCount; j++)
            {
                if (reached.Contains(j) && signature.IsDefaulted(j))
                {
                    reached.Add(j + 1);
                }
            }
        }
    }

    // SPEC 9.1: a member group's functions in chain order, each linked to the next later function of the same SignatureHash, or of the same
    // generic count where one of the group has a default (SharesSignature); without one, a function with an unbound parameter Type is
    // linked to none. The hashes' scratch is emptied by removing the group's own hashes: a Clear would cost the widest group's capacity
    // again for every later group.
    private List<(BindingSymbol Symbol, FunctionKoto Function, int? Hash, int SameHash)> SignatureGroup(BindingSymbol first)
    {
        var group = this.signatureGroup;
        var latest = this.signatureHashes;
        group.Clear();
        var defaults = false;
        for (var symbol = first; symbol is not null && !defaults; symbol = symbol.Next)
        {
            for (var i = 0; !defaults && symbol.Declaration is FunctionKoto { IsSpecialization: false } function && i < function.Parameters.Count; i++)
            {
                defaults = new FnSig(function).IsDefaulted(i);
            }
        }

        for (var symbol = first; symbol is not null; symbol = symbol.Next)
        {
            if (symbol.Declaration is not FunctionKoto { IsSpecialization: false } function)
            {
                continue;
            }

            this.duplicateSteps++;
            var hash = defaults ? new FnSig(function).GenericCount : SignatureHash(new FnSig(function));
            if (hash is { } key)
            {
                if (latest.TryGetValue(key, out var last))
                {
                    group[last] = group[last] with { SameHash = group.Count };
                }

                latest[key] = group.Count;
            }

            group.Add((symbol, function, hash, -1));
        }

        foreach (var row in group)
        {
            if (row.Hash is { } key)
            {
                latest.Remove(key);
            }
        }

        return group;
    }

    // A callable's declared signature (SPEC 9.1, 8.6.3): a view over a function's or an accessor's published header (no temporary
    // FunctionKoto or copied parameter lists). An accessor has no generic parameter and two inputs, its receiver and its value input.
    // A value call's row holds its callee's Function Type (SPEC 7.7, 8.10), read only as FunctionType: the value form's steps read
    // the Type whole (DECISIONS R7-M132), and no shared step reads a value row's view. A Case construction's signature is its Case's
    // payload Types in order, with the enum's slots and Origins and no receiver (SPEC 6.5.2, 10.8.1).
    private readonly struct FnSig
    {
        private readonly FunctionKoto? function;
        private readonly BoundAccessor? accessor;
        private readonly BoundType? functionType;
        private readonly BoundEnumCase? enumCase;
        private readonly (Binding Writer, BindingScope Scope)? read;

        internal FnSig(FunctionKoto function) => this.function = function;

        // A function's signature as `scope` reads what it writes (SignaturesAsWritten, SignaturesAsRead).
        internal FnSig(FunctionKoto function, Binding writer, BindingScope scope) => (this.function, this.read) = (function, (writer, scope));

        internal FnSig(BoundAccessor accessor) => this.accessor = accessor;

        internal FnSig(BoundType functionType) => this.functionType = functionType;

        internal FnSig(BoundEnumCase enumCase) => this.enumCase = enumCase;

        internal BoundType? FunctionType => this.functionType;

        internal Koto Binder => (Koto?)this.function ?? (Koto?)this.accessor?.Binder ?? this.enumCase!.Owner.Declaration;

        // The function or the accessor viewed, for the signature's parts as written (WrittenSignaturePart).
        internal FunctionKoto? Function => this.function;

        internal BoundAccessor? Accessor => this.accessor;

        internal bool IsWritten => this.read is not null;

        internal int GenericCount => this.function?.GenericArguments.Count ?? 0;

        internal int OriginCount => this.enumCase is not null ? CallOriginCount(this.Binder) : this.function?.Origins.Count ?? this.accessor?.Declaration?.Origins.Count ?? 0;

        internal int InputCount => this.enumCase?.Payload.Length ?? this.function?.Parameters.Count ?? 2;

        internal int ReceiverIndex => this.enumCase is not null ? -1 : this.function is { } f ? HirTables.Symbol(f)!.ReceiverIndex : this.accessor!.Receiver is null ? -1 : 0;

        internal BoundType? Result => this.function is { } f ? HirTables.Symbol(f)?.Type : this.accessor!.Result;

        // SPEC 6.5.2, 9.7: a construction's result is its owner's Type over all its slots (a constructor's, a Case's).
        internal bool ResultHoldsEverySlot => this.function is { IsConstructor: true } || this.enumCase is not null;

        // A function's input is its parameter symbol's Type (BindFunctionHeader's): the Type published on the parameter, or while a withheld node
        // (Withheld) keeps the header open its formed value, as Result reads the symbol's (R7-C4 design R4: a run reads the header
        // bound before its request).
        internal BoundType? Input(int index)
        {
            var input = this.enumCase is { } c ? HirTables.TypeOf(c.Payload[index]) : this.function is { } f ? DeclaredSymbols.Parameter(f, index).Type : index == 0 ? this.accessor!.Receiver : this.accessor!.Input;
            return this.read is var (binding, scope) && input is not null ? binding.AsWritten(this.function!.Parameters[index].Type, scope, input) : input;
        }

        // SPEC 7.2.2, 9.1: whether a call may omit a function's input.
        internal bool IsDefaulted(int index) => this.function!.Parameters[index].DefaultValue is not null;

        // SPEC 11.3: the input a call's parameter `index` binds, in the executed function's order (CallPlan's mapping, an operation's
        // ParameterIndex; FunctionKoto(BoundAccessor)): a function's or a Case's Input; an accessor's receiver, then its value input,
        // a static accessor having no receiver. Input keeps the signature's two positions (SPEC 9.1, the Origin inputs).
        internal BoundType? Parameter(int index) => this.accessor is { Receiver: null } ? this.Input(index + 1) : this.Input(index);
    }
}
