// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// The uses of a Type's Copy that Binding.ConformanceConditions owes (SPEC 3.5.2, 8.6.1, 8.7.1; the owner's O-828 (A); PLAN G2242 part (c)): no
// Contract is named where a value is Copied, so no other owing site meets one.
// - Responsibility: what the Copy of a Type rests on (AddCopyRows: its structure's parts; a struct's or enum's is its conformance, whose paths
//   publish the evidence of their stored Types' Copy, AddCopyParts) and each acquisition that Copies (OweCopies).
// - Inputs: the Adjust column, the one fact of how a Place is acquired, and the captures that a Closure's creation Copies; each node bound in a
//   body with that body (NoteBound), since no body is derived from syntax (Binding.ExecutableBodies).
// - Invariants: an operation that needs Copy of a value it acquires otherwise (a fill's element, an explicit Copy of a temporary) owes at its own
//   judgment (OweCopy); one that does not need it (a Move, a borrow, an inspection, SPEC 13.4) owes nothing.
// - Must not: judge Copy (the capability engine's) or decide an acquisition (the Adjust rule's).
public sealed partial class Binding
{
    // The nodes bound in a body of the pass with that body, kept while a conformance of the pass may publish a condition (NoteBound).
    private readonly List<(Koto Node, ExecutableBody Body)> boundInBody = [];

    private static bool Copies(HirAdjust adjust) => adjust.Acquire is HirAcquire.Copy or HirAcquire.ByCase;

    private void NoteBound(Koto node)
    {
        if (this.publishesConditions != false && this.formingBody.IsBody)
        {
            this.boundInBody.Add((node, this.formingBody));
        }
    }

    // Whether the Copy of `type` may rest on a conformance: its own Semantics or kind decides that of a reference, most of what a body Copies.
    private bool CopyRests(BoundType? type) => type is { StoresOrigin: true } && !this.TryLeafCapability(type, IntrinsicKind.Copy, out _);

    private void OweCopy(BoundType type, Koto use)
    {
        if (this.CopyRests(type))
        {
            this.OweEvidence(type, this.Library.Copy, this.ConstraintScope(EvaluatedAt(use)), use);
        }
    }

    // Each Place of a body that its consumer Copies, by case too (SPEC 8.14: the owner case of a pair layer), owes at the Place, in its body. The
    // column is of a publication made for it, which Check's own replaces: only a pass that publishes a condition makes one. A node with a Copy
    // there is an expression that a form uses, which BindNode or a value call's callee binds (NoteBound), or a Pattern binding, which no body
    // notes and whose Copy never rests: it Copies a whole Subject's reference layer alone (AcquireBinding).
    private void OweCopies()
    {
        if (this.publishesConditions != true || this.boundInBody.Count == 0)
        {
            return;
        }

        this.PublishPass();
        var bodies = new Dictionary<Koto, ExecutableBody>(ReferenceEqualityComparer.Instance);
        foreach (var (node, body) in this.boundInBody)
        {
            bodies[node] = body;
        }

        foreach (var node in this.nodes)
        {
            if ((Copies(HirTables.AdjustOf(node)) || Copies(HirTables.PlanOf(node).Adjust)) && HirTables.TypeOf(node) is var type && this.CopyRests(type))
            {
                var saved = this.EnterBody(bodies.TryGetValue(node, out var body) ? body
                    : throw new InvalidOperationException($"The Place `{node}` is Copied in no known body (InternalInvariant; PLAN G2242)."));
                this.OweCopy(type!, node);
                this.formingBody = saved;
            }
        }

        this.boundInBody.Clear();
    }

    // SPEC 7.7.2: each capture that the creation of `function` Copies, at the literal, in the body that creates it.
    private void OweCaptures(FunctionKoto function, BoundClosure plan)
    {
        if (this.publishesConditions != true || function.BindingFailure != BindingFailure.None)
        {
            return;
        }

        var saved = this.EnterBody(this.symbols[function].DeclaringBody);
        foreach (var (source, environment) in plan.Storage)
        {
            if (environment.CaptureAcquisition is CaptureAcquisition.Copy or CaptureAcquisition.Bare && source.Type is { StoresOrigin: true } type)
            {
                this.OweCopy(type, function);
            }
        }

        this.formingBody = saved;
    }

    // SPEC 3.5.2: the Copy of a Type that no declaration judges rests on the Copy of its parts (CapabilityParts: a Tuple's components, a fixed
    // array's element, a Closure's captures) and of a pair layer's owner case; a reference, a raw pointer, a Slice and a Function Item are Copy
    // for every part (TryLeafCapability). SPEC 15.6.5 ("it is Proven only from premises that hold in that case"), 8.15.2: the owner case's rows hold where the
    // binder is no borrow (OriginRelation.FixedBinders), by the admitted set of the relation (AdmittedScope), whose comparison's scope, not the
    // requirement's, holds the conforming Type's binder. Where those cases are more than the owner case (another Semantics is no borrow either, or the
    // binder has no number, so every case) a use owes the rows in all of them and no Type gives them (EvidenceUse.Given).
    private void AddCopyRows(List<OriginRelation> rows, BoundType type, BindingSymbol copy, in EvidenceUse at)
    {
        if (TryPairLayer(type, out var pair, out _))
        {
            var owner = new PairCase(pair.Symbol!, SemanticsKind.Owner);
            var admitted = this.AdmittedSemantics(pair, AdmittedScope(pair.Symbol!, at.Comparison.Scope ?? at.Scope));
            var use = new UseScope(at.Read);
            var named = this.PairSlotCondition(type, ref use, at.Comparison) is { } bit && bit != BorrowPattern.All ? bit : BorrowPattern.None;
            var exact = admitted == SemanticsMask.Owner || ((admitted & ~SemanticsMask.Borrow) == SemanticsMask.Owner && !named.IsNone);
            if ((admitted & SemanticsMask.Owner) != 0 && (exact || !at.Given) && this.CaseType(type, new(in owner)) is var value &&
                !(TryPairLayer(value, out var rest, out _) && ReferenceEquals(rest.Symbol, pair.Symbol)))
            {
                Join(rows, this.EvidenceRows(value, copy, at).ConvertAll(x => x with { FixedBinders = x.FixedBinders | named }));
            }
        }
        else if (!this.TryLeafCapability(type, copy.Intrinsic, out _))
        {
            foreach (var (part, _, _) in new CapabilityParts(type, BoundType.Unit))
            {
                if (part is { StoresOrigin: true })
                {
                    Join(rows, this.EvidenceRows(part, copy, at));
                }
            }
        }
    }

    // SPEC 3.5.2 "it publishes those of the evidence that the Copy of its Fields, payloads and base needs", 11.9.2: the atoms that the verification
    // of each path of the pass proves of Copy, for its column (PublishEvidence): the stored Types of a Copy conformance, and the Field that a
    // standard getter's witness Copies.
    private void AddCopyParts()
    {
        foreach (var path in this.impls.InPass.Paths)
        {
            if (path.InheritedFrom is not null || path.Invalid)
            {
                continue;
            }

            for (var i = 0; ReferenceEquals(path.Contract, this.Library.Copy) && i < path.Type.Adt?.Types.Count; i++)
            {
                Add(path, HirTables.TypeOf(path.Type.Adt.Types[i]));
            }

            foreach (var witness in path.PropertyWitnessStorage)
            {
                Add(path, witness.Kind == PropertyWitnessKind.StorageCopy ? this.StoredType(witness.Implementation.Property.Type!, witness.ImplementationType) : null);
            }
        }

        void Add(BoundConformancePath path, BoundType? copied)
        {
            if (copied is { StoresOrigin: true })
            {
                this.evidenceParts.Add((path, path.Type.Declaration!, path.Declaration, copied, this.Proposition(copied, this.Library.Copy), null));
            }
        }
    }
}
