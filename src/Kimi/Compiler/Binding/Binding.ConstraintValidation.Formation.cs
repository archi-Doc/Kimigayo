// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// A Type's formation in a scope (SPEC 8.3, 15.6.1; DECISIONS BU-19, BU-55, R4-M163, PLAN G464), a part of constraint validation.
// - Responsibility: two walks over one per-part step. The step (BeginTypeFormation, EndTypeFormation) judges a part's declaration
//   context, its Origin clauses and a constructed part's clauses with every enclosing container's under its arguments. The per-use
//   walk (CheckTypeConstraints) judges an instantiated Type; the declaration walk (CheckDeclaredTypeConstraints) judges a callee's
//   declared signature in its own scope (FormSignature; CheckSignatureTypeConstraints keeps its Proven as the declaration query
//   SignatureVerdict). Both enter every component but a Function Type's, at any depth (SPEC 15.6.1, 15.3.4: a nested signature); they
//   differ only in the clause fact the per-use walk hands on and the declaration walk's SignatureVerdict. An instance's evidence
//   (InstanceFormation, SPEC 8.6.3) reads the step's declaration context and Constraints at its arguments, never its Origin clauses,
//   which are each use's obligations (SPEC 15.3.3, 15.6.1; O-866 (A)); the step alone is read by the question which
//   parts of a Refuted signature failed where written (RefutedSignatureParts, DECISIONS Q13 rule W), at each part's root.
// - Inputs: a Type and the scope whose premises apply; the declaration contexts, Origin declarations and constraint clauses bound so far.
// - Outputs: the proof, combined as P < E < U < L < R in a conjunction, with the cause it rests on read into the enclosing proof scope;
//   in the per-use walk, also the clause fact at the part's verdict, handed on as a clause list hands its own (LeaveClause; PLAN G354 (2)).
// - Invariants: the step runs in the same order in both walks: the declaration context, the Origin clauses, the walk's components, the
//   clauses; each walk then closes the part's proof scope; each distinct part with components is decided once per query, and each walk
//   call begins its own query, so the two walks never share an entry; a per-use walk call made while a per-use walk of the same scope
//   runs (a conformance's instance formation inside a part's clauses) first reads a part that walk has decided on settled verdicts
//   alone (no dependence on an open obligation, EndAnswer, no provisional read, ProvisionalReads, and no part read that was not), which
//   holds at the call's deeper obligation, and stores nothing in that walk's query, so the walk is linear in the distinct parts however deep its
//   instances nest, and an answer formed while an obligation or a capability request is pending is never read past it. A cached part
//   and a computed one leave the same facts.
// - Prohibitions: no record and no failure is written here; a nested signature's result is judged where it is written
//   (FormNestedResult, R4-M162) and its inputs at its calls (RequireInputPremises, R4-M137), never by either walk; the declaration walk
//   hands no clause fact on while PLAN G375's sigref1 stays open.
public sealed partial class Binding
{
    // CheckTypeConstraints' and CheckDeclaredTypeConstraints' proofs of a Type's parts in one query, each with the cause it rests on
    // (DECISIONS BU-55), the clause fact it hands on (G354 (2); none in the declaration walk) and whether its computation read only
    // settled verdicts (a nested per-use call's condition; the declaration walk's entries are read by their own walk only): its proof
    // depends on no obligation open before it began (EndAnswer, R1.1: a decided proof holds whatever the obligation settles to), and
    // neither ProvisionalReads nor unsettledReads grew over it. Settled goes with ProvisionalReads (removal: R7-C2e2 e2-5b, the answer's
    // Completion). A kept entry is the one recomputing it would give: a settled proof holds whatever the open obligations settle to, an
    // unsettled reuse counts into unsettledReads as a recomputation reading the same open obligation does (ReadPart), and the query
    // nested between a part's store and its reuse, a clause's proof at a deeper obligation, stores nothing in this one (TypeMemo's frames).
    private readonly TypeMemo<BoundType, (ConstraintProof Proof, ICheckCause? Cause, CallableUnknown? Fact, ClauseFact? Clause, bool Settled)> formedParts = new();

    // The walks the SignatureVerdict row ran in this pass.
    private int signatureWalks;

    /// <summary>Gets the walks the SignatureVerdict row ran in the latest pass, which a scaling check reads.</summary>
    internal int SignatureWalkWork => this.signatureWalks;

    // The innermost per-use walk running: its scope and query (no scope outside every per-use walk).
    private (BindingScope? Scope, uint Query) openFormation;

    // The reads of a part not decided on settled verdicts: a part whose computation read one rests on a provisional verdict through it.
    // Temporary with Settled and ProvisionalReads; removal: R7-C2e2 e2-5b (a part's Completion meets its parts').
    private int unsettledReads;

    // Whether part `part` is in a set RefutedSignatureParts gave; a part past bit 63 is in none, so it is compared as written.
    private static bool RefutedPart(ulong parts, int part) => (uint)part < 64 && (parts & (1UL << part)) != 0;

    // The per-use walk over an instantiated Type. A part's proof and the cause it rests on depend on the part alone in one query (its
    // scope fixed), so each distinct part is proven once (FormedPart). A call made while a per-use walk of the same scope runs (a
    // part's clause proving a conformance, whose evidence rests on the instance's formation: InstanceFormation) reads a part that walk
    // has decided, so a nested instance is not formed again per enclosing level. It runs inside a clause's proof, at a deeper obligation
    // than the walk's, so it reads only a part decided on settled verdicts (an assumption or a re-entry read holds only at the depth it
    // was read at), and it stores nothing in that walk's query: what it computes there may rest on provisional verdicts and is decided in
    // a query of its own, which ends with it. Every part is judged at the walk's site, one node per walk, so its clauses are read there
    // (CheckConstraints, JudgedUse; PLAN G2582) and a part's answer holds for the walk: the Type itself is never read, since a contract
    // part of it keeps its own Origins (RegionValuesAt) and its clauses would compare one Origin read two ways.
    private ConstraintProof CheckTypeConstraints(BoundType type, BindingScope scope, QuerySite site)
    {
        if (ReferenceEquals(this.openFormation.Scope, scope) && this.formedParts.TryGet(type, this.openFormation.Query, out var decided) && decided.Settled)
        {
            this.BeginProof(site);
            return this.ReadPart(decided);
        }

        var outer = this.openFormation;
        var query = this.formedParts.Begin(this.storageVersion);
        this.openFormation = (scope, query);
        try
        {
            return this.CheckTypeConstraints(type, scope, query, site);
        }
        finally
        {
            this.formedParts.End(query);
            this.openFormation = outer;
        }
    }

    private ConstraintProof CheckTypeConstraints(BoundType type, BindingScope scope, uint query, QuerySite site)
    {
        if (this.BeginTypeFormation(type, scope, site) is not { } proof)
        {
            return ConstraintProof.Error;
        }

        // SPEC 15.6.1, 15.3.4 (PLAN G464): a Function Type is a nested signature, whose inputs are its premises, proven at its calls
        // (RequireInputPremises), and whose result is formed where it is written (FormNestedResult, R4-M162); no use forms either.
        for (var i = 0; type.Kind != BoundTypeKind.Function && i < type.Components.Count; i++)
        {
            proof = CombineProof(proof, this.FormedPart(type.Components[i], scope, query, site), true);
        }

        // G354 (2): a Type's formation is one judgment, which hands its clause lists' fact at its verdict on to its enclosing scope.
        proof = this.EndTypeFormation(type, scope, proof, site);
        var clause = this.ProofClause(proof);
        var verdict = this.EndProof(proof);
        this.LeaveClause(clause, proof);
        return verdict;
    }

    // SPEC 15.6.1, 15.3.4 (DECISIONS R4-M163): the declaration walk, over a Type written in a callee's own signature, in that callee's
    // scope. It enters no Function Type's components at any depth: a nested signature's result is judged where it is written
    // (BindFunctionType, R4-M162), and its inputs are that signature's premises, proven at its value calls (R4-M137).
    private ConstraintProof CheckDeclaredTypeConstraints(BoundType type, BindingScope scope, QuerySite site)
    {
        var query = this.formedParts.Begin(this.storageVersion);
        try
        {
            return this.CheckDeclaredTypeConstraints(type, scope, query, site);
        }
        finally
        {
            this.formedParts.End(query);
        }
    }

    private ConstraintProof CheckDeclaredTypeConstraints(BoundType type, BindingScope scope, uint query, QuerySite site)
    {
        if (this.BeginTypeFormation(type, scope, site) is not { } proof)
        {
            return ConstraintProof.Error;
        }

        for (var i = 0; type.Kind != BoundTypeKind.Function && i < type.Components.Count; i++)
        {
            proof = CombineProof(proof, this.DeclaredPart(type.Components[i], scope, query), true);
        }

        // It hands no clause fact on while PLAN G375's sigref1 stays open (G354 (2)): a failed signature is computed again at each use.
        return this.EndProof(this.EndTypeFormation(type, scope, proof, QuerySite.Nested));
    }

    // The step's opening: a part whose declaration context failed is Error with no component entered (null); otherwise its proof scope
    // opens with its unresolved declaration context and its Origin clauses; `site` is the walk's (a part's: Nested).
    private ConstraintProof? BeginTypeFormation(BoundType type, BindingScope scope, QuerySite site)
    {
        if (type.Symbol is { } symbol && this.InvalidDeclarationContext(symbol.Declaration))
        {
            return null;
        }

        this.BeginProof(site);
        var proof = type.Symbol is { } declaration && UnresolvedTypeDeclarationContext(declaration.Declaration) ?
            ConstraintProof.Unknown : ConstraintProof.Proven;

        // A temporary second judge of a declaration's written Type, beside the declaration judge's roots (ValidateOriginRelations): a
        // pass-level validator forming it in its container's or an accessor's scope (a base, a Property Type's or an enum Case's
        // projection, an accessor's circular proof of its Field's Type). Removal condition: R7-E5 or G491 D1's owner decision, whichever
        // comes first; this part then judges only a Type with no written occurrence (PLAN G1459).
        // SPEC 8.5.4 (DECISIONS R7-M422): in a family's formation scope (AssociatedFormationScope, owned by its requirement) the conformance's
        // requirement proof reads its right-hand side's one judge, the specification's, the refinement's or the fixed side's published
        // well-formedness, and judges none of its Origin relations again.
        // A relation the case bound leaves undecided rests, as an Unknown does on its limit, on the definition's CaseLimit record.
        if (IsAssociatedRequirement(scope.Owner))
        {
            return proof;
        }

        var relations = this.CheckTypeOriginRelations(type, scope.Owner, this.JudgedBody(scope)) switch
        {
            OriginEntailment.Proven => ConstraintProof.Proven,
            OriginEntailment.Undecided when this.CaseLimitOf(Definition(JudgedAt(scope))) is { } definition => this.ReadVerdict(ConstraintProof.Unknown, new PremiseFailure(definition, null), null),
            _ => ConstraintProof.Unknown,
        };
        return CombineProof(proof, relations, true);
    }

    // The step's closing judgment, after the walk's components: a constructed part's clauses and every enclosing container's under its
    // arguments, each list judged at `site` (a per-use walk's, whose clauses are read at its node; Nested reads nothing); the walk then
    // closes the part's proof scope.
    private ConstraintProof EndTypeFormation(BoundType type, BindingScope scope, ConstraintProof proof, QuerySite site)
    {
        if (type is { Kind: BoundTypeKind.Constructed or BoundTypeKind.Dictionary, Symbol.Declaration: DeclarationContainerKoto container } &&
            (type.Kind != BoundTypeKind.Dictionary || type.Components.Count != 0))
        {
            for (var parent = container; parent is not null && !parent.IsRoot; parent = parent.Parent as DeclarationContainerKoto)
            {
                proof = CombineProof(proof, this.CheckConstraints(parent.ConstraintNodes, new CallSubstitution(container, (BoundType[])type.Components, origins: (BoundOrigin[])type.OriginArguments), scope, site), true);
            }
        }

        return proof;
    }

    // A component's formation (CheckTypeConstraints), each distinct one with components proven once per query: its proof and the cause it
    // rests on are read again into its own proof scope (ReadVerdict) where it recurs, as EndProof reads a recomputation; a leaf is cheaper
    // to prove again than to record.
    private ConstraintProof FormedPart(BoundType part, BindingScope scope, uint query, QuerySite site)
    {
        if (part.Components.Count == 0)
        {
            return this.CheckTypeConstraints(part, scope, query, site);
        }

        this.BeginProof(QuerySite.Nested);
        if (!this.formedParts.TryGet(part, query, out var known))
        {
            var (mark, reads) = (this.BeginAnswer(), this.ProvisionalReads + this.unsettledReads);
            var proof = this.CheckTypeConstraints(part, scope, query, site);
            var settled = !this.EndAnswer(mark, proof) && this.ProvisionalReads + this.unsettledReads == reads;
            known = (proof, this.ProofCause(proof), this.ProofFact(proof), this.ProofClause(proof), settled);
            this.formedParts.Set(part, query, known);
        }

        return this.ReadPart(known);
    }

    // A decided part read into the proof scope its reader opened: a cached formation and a computed one leave the same facts.
    private ConstraintProof ReadPart(in (ConstraintProof Proof, ICheckCause? Cause, CallableUnknown? Fact, ClauseFact? Clause, bool Settled) known)
    {
        this.unsettledReads += known.Settled ? 0 : 1;
        var verdict = this.EndProof(this.ReadVerdict(known.Proof, known.Cause, known.Fact));
        this.LeaveClause(known.Clause, known.Proof);
        return verdict;
    }

    // A component's formation in the declaration walk (CheckDeclaredTypeConstraints), decided once per query as FormedPart's is.
    private ConstraintProof DeclaredPart(BoundType part, BindingScope scope, uint query)
    {
        if (part.Components.Count == 0)
        {
            return this.CheckDeclaredTypeConstraints(part, scope, query, QuerySite.Nested);
        }

        this.BeginProof(QuerySite.Nested);
        if (!this.formedParts.TryGet(part, query, out var known))
        {
            var proof = this.CheckDeclaredTypeConstraints(part, scope, query, QuerySite.Nested);
            known = (proof, this.ProofCause(proof), this.ProofFact(proof), null, false);
            this.formedParts.Set(part, query, known);
        }

        return this.EndProof(this.ReadVerdict(known.Proof, known.Cause, known.Fact));
    }

    // A callee's declared signature, formed in its own scope by the declaration walk, at a call's candidate evaluation and a function
    // reference. Its Proven is a declaration query (DeclQueryKind.SignatureVerdict; PLAN G375), which leaves nothing to its reader. Any
    // other answer depends on who asks (a cause written to the channel), so each use computes it in its own scope (PLAN G375, until R7-C2).
    // A requirement candidate's trial (Prove, the one caller passing `requirement`, the Contract reference it is tried under, SPEC 8.6.4)
    // forms the declared signature under that reference, outside the query; the `requirement` parameter is removed by R7-C2 (b) (PLAN
    // G375), when the declared signature is a declaration query read under the call's substitution. A demand before the gate
    // (contractHeadersReady; DECISIONS BU-120's line, PLAN G949 S1-r2) also forms the signature without entering the row, so no Running
    // state is set and no Done is read before the gate, for every subject, and it counts as a walk.
    private ConstraintProof CheckSignatureTypeConstraints(FunctionKoto function, QuerySite site, BindingSymbol? requirement)
    {
        if (requirement is not null || !this.contractHeadersReady)
        {
            var enclosing = this.activeRequirementContract;
            if (requirement is null)
            {
                this.signatureWalks++; // A pre-gate demand counts its walk, as the query's did (the S1-r2 note's C4).
            }
            else
            {
                this.activeRequirementContract = requirement;
            }

            try
            {
                return this.FormSignature(function, site);
            }
            finally
            {
                this.activeRequirementContract = enclosing;
            }
        }

        var symbol = HirTables.Symbol(function)!;
        switch (this.BeginQuery(symbol, DeclQueryKind.SignatureVerdict))
        {
            case DeclState.Done:
                this.BeginProof(site); // A kept answer and a computed one leave the same facts: outside every scope, the frame drops untaken ones.
                return this.EndProof(ConstraintProof.Proven);
            case DeclState.Running:
                return ConstraintProof.Unknown; // SPEC 8.3.3: a revisited obligation supplies no evidence.
        }

        // A frozen library verdict (PLAN G949 S1-1; G949 ruling 187 (c)) is read, never written: Done answered above, and one the freeze
        // left not Done is final too, so its use forms the signature in its own scope (PLAN G375's per-use form) and completes nothing.
        this.signatureWalks++;
        var proof = this.FormSignature(function, site);
        if (symbol.QueriesFrozen)
        {
            return proof;
        }

        if (proof == ConstraintProof.Proven)
        {
            this.CompleteQuery(symbol, DeclQueryKind.SignatureVerdict);
        }
        else
        {
            this.AbandonQuery(symbol, DeclQueryKind.SignatureVerdict);
        }

        return proof;
    }

    // PLAN G949 S1-e: every library function's SignatureVerdict, formed by the last declaration step, after the gate (contractHeadersReady,
    // set by ValidateConformances), each in its own proof frame as a call's trial forms it (Solution). A Proven one is kept (Done), so a
    // program's use reads it and computes nothing; any other answer is abandoned, as at a use. The library's are all Proven in a Final pass
    // (KimiLibraryShapeTest). An accessor's execution function, made by the step before, is no node here and is not formed.
    private void FormLibrarySignatures()
    {
        var library = this.Library.Kotonoha;
        for (var i = 0; i < this.nodes.Count; i++)
        {
            if (this.nodes[i] is FunctionKoto function && ReferenceEquals(function.CodeContext?.Kotonoha, library) &&
                HirTables.Symbol(function) is { Kind: BindingSymbolKind.Function } symbol && ReferenceEquals(symbol.Declaration, function))
            {
                this.BeginProof(function);
                this.EndProof(this.CheckSignatureTypeConstraints(function, QuerySite.Nested, null));
            }
        }
    }

    private ConstraintProof FormSignature(FunctionKoto function, QuerySite site)
    {
        // The callee's own declaration check, not part of typing a header that calls it (SPEC 11.6, 15.3.5): its requests walk nothing.
        var inferring = this.inferringHeader;
        this.inferringHeader = false;
        var scope = this.scopes[function];
        var proof = HirTables.Symbol(function)?.Type is { } result ? this.CheckDeclaredTypeConstraints(result, scope, site) : ConstraintProof.Unknown;
        for (var i = 0; i < function.Parameters.Count; i++)
        {
            proof = CombineProof(
                proof,
                this.ParameterOf(new FnSig(function), i) is { } parameter ? this.CheckDeclaredTypeConstraints(parameter, scope, site) : ConstraintProof.Unknown,
                true);
        }

        this.inferringHeader = inferring;
        return proof;
    }

    // SPEC 23.1.2 (DECISIONS Q13 rule W): the parts of a callee's declared signature whose own written Type is the failed occurrence,
    // as bits (its input i at bit i, its result at the parameter count): the signature's verdict is Refuted and the step alone at the
    // part's root (BeginTypeFormation, EndTypeFormation; no component) is Refuted. A part whose failed Type lies under its root
    // (`Option<Box<string>>`) is none: it is compared, and its other components with it. Only a reader that reads the verdict itself
    // takes them as the wildcards of its comparison against a required Function Type (a function-group reference: ContractFits,
    // InferReferenceSlots); every other comparison takes none. An Error verdict gives none: an Error part that misfits leaves the
    // candidate inapplicable, and its record is as without the rule. The question is no proof: it runs in a scope of its own, opening no
    // site frame (Nested), whose reads, an Error's cause among them, it drops; a Proven verdict is the kept query, so a valid callee
    // walks nothing.
    private ulong RefutedSignatureParts(FunctionKoto function)
    {
        var parts = 0UL;
        this.BeginProof(QuerySite.Nested);
        if (this.CheckSignatureTypeConstraints(function, QuerySite.Nested, null) == ConstraintProof.Refuted)
        {
            var scope = this.scopes[function];
            for (var i = 0; i <= function.Parameters.Count && i < 64; i++)
            {
                var written = i < function.Parameters.Count ? this.ParameterOf(new FnSig(function), i) : HirTables.Symbol(function)?.Type;
                if (written is not null && this.BeginTypeFormation(written, scope, QuerySite.Nested) is { } open &&
                    this.EndProof(this.EndTypeFormation(written, scope, open, QuerySite.Nested)) == ConstraintProof.Refuted)
                {
                    parts |= 1UL << i;
                }
            }
        }

        this.EndProof(ConstraintProof.Proven);
        return parts;
    }
}
