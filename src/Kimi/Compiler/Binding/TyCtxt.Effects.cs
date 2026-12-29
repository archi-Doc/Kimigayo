// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// The effect facts Binding decided, in MIR terms (DECISIONS R4-M22, R4-M23): who owes `confined`, the bounds a call may use under a
// definition's premises, what a function without a MIR body does, the bodies a call may run and the original a specialization implements,
// whose call contract and ABI its body keeps (SPEC 8.13.2), and the Copy, Sealed and Transferable facts its summaries read, all under one
// premise scope per definition (Binding.EffectPremises).
internal sealed partial class TyCtxt
{
    private readonly Dictionary<BindingSymbol, CopyFacts> copies = new(); // By the definition's declaration symbol, never an instance's (a symbol is its declaration's identity, MirDefKey's), a view (ResetViews).
    private readonly Dictionary<SourceRef, CopyFacts> copied = new(); // By the body's syntax (MirBody.Source), a view (ResetViews).
    private CopyFacts? topLevelCopies; // A module's top-level statements' (definition null): the library root's premises (a view, ResetViews).
    private bool callsRowsChecked; // Whether CheckCallsRows has held: the catalog's Calls rows are checked once, not at each read.

    // SPEC 8.11.2, 22.1, 22.6: what a function without a MIR body is, the one decider, from facts fixed when Binding is final: an
    // intrinsic, a shim or a form by its Definition (the library's `#Intrinsic`, Binding.PrepareBuiltinTargets, a catalog entry's Form
    // row); a definition Binding rejected
    // (R4-M18: its parts are not published) or whose Body the parser recorded missing (SPEC 14.2.1; MissingBody is set with its record;
    // PLAN G890) a dependent of that error; a foreign function (`#LibraryImport`) an import; any other is unclassified. Its readers, A4
    // (MirEffects, which reads an intrinsic's MirDescriptors row by its Definition's IntrinsicId) and the instance collector
    // (InstanceCollector.Callees), key on the category; neither reads syntax.
    internal static BodylessKind Bodyless(BindingSymbol function) => function switch
    {
        { Definition.Kind: DispositionKind.Intrinsic } => BodylessKind.Intrinsic,
        { Definition.Kind: DispositionKind.Shim } => BodylessKind.Shim,
        { Definition.Kind: DispositionKind.Form } => BodylessKind.Form,
        { Declaration: { } declared } when HirTables.State(declared) != BindingState.Resolved || declared is FunctionKoto { MissingBody: true } => BodylessKind.Dependent,
        { Declaration: FunctionKoto declaration } when declaration.FindAttribute(AttributeKind.LibraryImport) is not null => BodylessKind.Import,
        _ => BodylessKind.Unclassified,
    };

    // SPEC 8.7.5: whether a dispatching callee is `tryResolve`, the one requirement a closed Contract declares, whose every implementation
    // reads only its boundaries and the length and has no other effect (Binding.DispatchBounds: every bound; A4's Discharged). The `format`
    // they inherit is Utf8Format's and takes its bound from their effect item.
    internal static bool ClosedRequirement(BindingSymbol callee)
        => HirTables.Symbol(callee.Scope.Owner)?.LibraryDeclaration is KimiDeclarationId.Position or KimiDeclarationId.PositionRange;

    // SPEC 4.9.6, 12.4.3: an operation's published row in MIR terms (KimiLibraryCatalog.Row): the requirement it runs on the Type below
    // parameter On, the parameter slots below which it destroys (bit i: slot i, 0 for none), and the by-value Callable parameter
    // it calls through a shared borrow, -1 for none (`removeAll`; its destruction is a Destroys slot); null for an operation without a row.
    internal (BindingSymbol? Runs, int On, int Destroys, int Calls)? Published(BindingSymbol operation)
    {
        if (KimiLibraryCatalog.Row(operation) is not { } row)
        {
            return null;
        }

        if (row.Calls >= 0 && !this.callsRowsChecked)
        {
            this.CheckCallsRows();
        }

        var requirement = row.Runs is { } runs ? this.OwnRequirement(runs) : null; // The one its Contract declares, not an inherited one.
        return (requirement, row.On, row.Destroys, row.Calls);
    }

    // R4-M22: the confined obligations of the latest pass (Binding.EffectObligations), appended to a caller-owned list.
    internal void EffectObligations(List<EffectObligation> rows) => binding.EffectObligations(rows);

    // SPEC 8.11.3, 8.7: whether confined is available to a requirement or virtual call under the calling definition's own premises, null
    // for a callee that does not dispatch (Binding.DispatchBounds).
    internal bool? DispatchBounds(BindingSymbol? definition, BindingSymbol callee, BoundType? self, BindingSymbol? contract)
        => binding.DispatchBounds(definition, callee, self, contract);

    // SPEC 8.11.4: whether confined is available to a call through an abstract Callable input with the signature the call selected
    // (Binding.CallableBounds).
    internal bool CallableBounds(BindingSymbol? definition, BoundType input, BoundType signature, SemanticsKind receiver)
        => binding.CallableBounds(definition, input, signature, receiver);

    // SPEC 4.9.6, 8.10: the one signature a published row's Callable input declares in its operation's terms (Binding.OneCallable),
    // which CheckCallsRows guarantees.
    internal BoundType CallsSignature(BindingSymbol operation, int calls)
        => binding.OneCallable(operation, this.Signature(operation, null, calls, out _)!)!.Value.Signature;

    // SPEC 8.11.3: a requirement function item's dispatching Contract reference (DispatchBounds' contract), the recorded one for every
    // Self; null for another item.
    internal BindingSymbol? ItemContract(BoundType item) => binding.FunctionItemContext(item)?.RequirementContract;

    // SPEC 8.7.2, 16.3.3: the Copy facts of a definition's premises (CopyFacts), the analyses' door, one per definition, whose premises are
    // read at its declaration (Binding.DefinitionUse), a view memo (ResetViews; DECISIONS BU-88): a view keyed by its definition, as the
    // other views, since a library definition's facts are the program's proofs, which the frozen library's node columns cannot hold.
    internal CopyFacts Copies(BindingSymbol? definition)
    {
        if (definition is null)
        {
            return this.topLevelCopies ??= this.Copies(binding.EffectPremises(null));
        }

        if (!this.copies.TryGetValue(definition, out var facts))
        {
            facts = this.Copies(binding.EffectPremises(definition));
            this.copies.Add(definition, facts);
        }

        return facts;
    }

    // The same door under premises that no definition keys, those of a contract's view (Binding.CopiesIn): each Type is proven in every Semantics
    // case (SPEC 8.14, 8.15.2; G642). A contract's Types are numbered (NumberedInstance) and lost the names of their Origins, so it is asked of the
    // premises without Origins (BindingScope.SelectionView): a Type that is Copy at some Origins holds nothing to write through at any.
    internal CopyFacts Copies(BindingScope premises)
        => new(binding, type => binding.ProveCopy(type, premises, Binding.QuerySite.AfterPass) == ConstraintProof.Proven);

    // SPEC 3.5.2: the Copy facts of one body as Binding decided them at its nodes (Binding.CopiedTypes), the builder's and the validator's
    // door, a view memo (ResetViews; DECISIONS BU-88): keyed by the body's syntax, since a Closure's, an accessor's or an initializer's
    // body has no definition symbol of its own.
    internal CopyFacts Copied(SourceRef body)
    {
        if (!this.copied.TryGetValue(body, out var facts))
        {
            facts = new(binding, new Binding.CopiedTypes(binding, body).Contains);
            this.copied.Add(body, facts);
        }

        return facts;
    }

    // SPEC 8.7.2, 16.3.3: whether a Type is proven Sealed, whose handle's destruction runs only its own destructor, under a definition's
    // premises.
    internal bool Sealed(BindingSymbol? definition, BoundType type) => binding.ProveSealed(type, binding.EffectPremises(definition), Binding.QuerySite.AfterPass) == ConstraintProof.Proven;

    // SPEC 8.11.2, 15.2.4 (DECISIONS R4-M89, R7-M642): the proof that a static's Type is Transferable where a definition reads it, under the
    // definition's premises, which A4 asks where a body accesses an immutable one, with whether it rests on a component summary's limit, which
    // has no record of its own (Binding.ProveTransferable); Error without one is a Type Binding failed, whose record stands.
    internal ConstraintProof Transferable(BindingSymbol? definition, BoundType? type, out bool limited)
    {
        limited = false;
        return type is null ? ConstraintProof.Error : binding.ProveTransferable(type, binding.EffectPremises(definition), Binding.QuerySite.AfterPass, out limited);
    }

    // SPEC 15.2.3, 22.4.3: whether OwnedOrigins of a closed Type has an Origin (Binding.OwnsOrigin), which shutdown asks of a static's.
    internal bool OwnsOrigin(BoundType type) => binding.OwnsOrigin(type);

    // SPEC 8.13.3: a body a call of a function with a substitution may run, by index (Binding.Implementation); null past the last.
    internal BindingSymbol? Implementation(BindingSymbol function, Subst? subst, int index) => binding.Implementation(function, subst, index);

    // SPEC 8.13, 15.6.4: a function's verified specializations in their order, by position (Binding.SpecializationAt); null past the last.
    internal BindingSymbol? SpecializationAt(BindingSymbol function, int index) => binding.SpecializationAt(function, index);

    // SPEC 8.13.2: the function whose call contract and ABI a body keeps: a specialization's original, else the function itself.
    internal BindingSymbol? Original(BindingSymbol? function) => binding.SpecializationOriginal(function) ?? function;

    // The catalog's contract (DECISIONS BU-70), checked for every row once, before the first Calls row is formed: a row's Callable input is
    // called through a shared borrow, which its premise declares; a violation is a defect of the compiler build.
    private void CheckCallsRows()
    {
        foreach (var entry in KimiLibraryCatalog.Entries)
        {
            if (entry.Row is { Calls: >= 0 and var calls } && library.GetSymbol(entry.Id) is { } operation &&
                binding.OneCallable(operation, this.Signature(operation, null, calls, out _)!) is not { Receiver: SemanticsKind.Ref })
            {
                throw new InvalidOperationException($"{operation.Name}'s published Callable input is not called through `ref` (InternalInvariant).");
            }
        }

        this.callsRowsChecked = true;
    }

    /// <summary>Whether each Type is Copy, whose destruction does nothing (SPEC 8.7.2, 16.3.3), in one definition or body: by Binding's
    /// rule (CopyGroundOf), and by the door's own evidence where premises decide a Type or a part of it: a premise may name any composed Type,
    /// a closed one too. Each Type is answered at its first question (DECISIONS BU-88).</summary>
    /// <param name="binding">The Binding that owns the rule.</param>
    /// <param name="premised">Whether a Type that premises decide is Copy: by the proof, under a definition's premises (Copies) or at a kept operand (PlanRow.KeptCopy), or by a node's decision (Copied).</param>
    internal sealed class CopyFacts(Binding binding, Func<BoundType, bool> premised)
    {
        private readonly Dictionary<BoundType, bool?> answers = new();
        private readonly List<BoundType> parts = []; // Those of each Type whose answer is asked now, the innermost last.

        internal bool Copy(BoundType type) => this.Answer(type) == true;

        // Forgets the answers: the evidence is another one now.
        internal void Restart() => this.answers.Clear();

        // False: the rule says no of the Type or a part of it, and a premise that says otherwise is refused (SPEC 8.8); null: premises
        // decide it, and the door has no evidence.
        internal bool? Answer(BoundType type)
        {
            if (!this.answers.TryGetValue(type, out var copy))
            {
                var first = this.parts.Count;
                copy = binding.CopyGroundOf(type, this.parts) switch
                {
                    Binding.CopyGround.Yes => true,
                    Binding.CopyGround.No => false,
                    Binding.CopyGround.Parts => this.All(first),
                    _ => null,
                };
                this.parts.RemoveRange(first, this.parts.Count - first);
                copy ??= premised(type) ? true : null;
                this.answers.Add(type, copy);
            }

            return copy;
        }

        // Whether a value at a position may be written through: not one behind which no exclusive layer stands, as the declarations show it or the premises
        // do, that prove a hidden part Copy (SPEC 3.5, 15.6).
        internal bool Exclusive(in OriginPlace at) => at.Exclusive && !this.Copied(at);

        // Whether a part that is Copy, hidden or named by its Origin, stands there behind no exclusive layer.
        internal bool Copied(in OriginPlace at) => at is { ExclusiveLayers: 0, Part: { } part } && this.Copy(part);

        private bool? All(int first)
        {
            bool? all = true;
            var end = this.parts.Count;
            for (var i = first; i < end; i++)
            {
                all &= this.Answer(this.parts[i]);
            }

            return all;
        }
    }
}
