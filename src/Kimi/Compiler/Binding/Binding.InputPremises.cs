// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// The one enumeration of what a definition is given of one input (InputPremises; SPEC 15.6.1, 15.3.3, 8.1.1, 15.6.5; G2213).
// Responsibility: the premises a body assumes of a well-formed input Type: each of its Types' clauses after substitution, in the
// Semantics cases each holds in (NextClause; an equality one item; a formation row once published, AwaitsPublication; the conditions of the
// conformances that its formation uses as evidence, GivenEvidence), and each Origin
// stored below a well-formedness layer (WellFormedLayer: a borrow or Slice layer in
// every case, a pair layer in its binder's borrow cases, SPEC 15.6.5; StoredOrigins) outliving that layer's Origin; each Type slot stored
// there is one item, `OwnedOrigins(T)` outliving the layer's Origin. A nested Function Type adds none: its inputs' well-formedness is that
// signature's premise and its result is judged where it is written (SPEC 15.3.4; DECISIONS R4-M137, R4-M162). An input's owner case
// (AddOwnerCase) is no item: its longer end is a Type argument's own `o` or a per-call Origin and its shorter one `static`, so it is no
// occurrence of a slot (SPEC 15.3.5, Input premises).
// Inputs: the input Type; the Types already entered, under the instance the walk is read in (each entered once); the use whose
// constraint scope gives a pair layer's cases (UseScope) and the comparison the walk belongs to (RelationScope).
// Outputs: InputPremise items in the order the walk meets them: a relation (Longer, Shorter, Equality) or a slot (Slot, Shorter), with
// the Semantics cases it holds in (Condition).
// Consumers: AddTypePremises (a premise environment's edges; a slot names no Origin the premise graph holds) and the premise scan
// (declaration variance, SPEC 15.3.5, Input premises; Binding.SlotProperties.Premises.cs). Beside it, what a Constraint gives a body
// (PremiseOf: SPEC 15.2.3), read by the premise scan of a virtual slot (SPEC 15.3.5, Virtual slots).
// Invariants: lazy: an item is formed when MoveNext reaches it, so a consumer's work between items is done before the next one. A relation
// that holds by itself is an item too, and a stored part met again may repeat its items: each consumer applies its own contract to them,
// its joins idempotent, and may leave out what a nested layer's own walk states (SkipNestedLayer). One stored walk at a time, begun at
// its layer and disposed when it ends, its query and frames LIFO with a consumer's. The frames are Binding's scratch (inputFrames), one
// stack per enumeration, returned at Dispose.
// Must not: judge, record, oblige, form an edge or join a variance; read a Closure's body or call receiver.
public sealed partial class Binding
{
    // The enumerations' frame stacks: a consumer may begin another enumeration between the items of one.
    private readonly ScratchBuffers<InputFrame> inputFrames = new();

    // SPEC 15.2.3, 8.3.1 (PLAN G2278): the Origin premise that a Constraint fact gives the body it is assumed in, or none: `P is Owned`
    // gives (P, static); `P is C`, where C declares or inherits an associated Type, gives (C's reference, P): OwnedOrigins of each Type
    // argument and each Origin argument of C, unused and inherited ones included, outlives the meet of OwnedOrigins(P). Any other fact gives
    // none: a Callable bound and an identity premise relate no Origin (SPEC 8.2.3, 8.10). A refinement's supply is a fact of its own
    // (SPEC 8.3.2). Its one reader is the variance of a virtual slot (JoinVirtualPremises); a body is not given it yet (PLAN G2278).
    private static ConstraintPremise? PremiseOf(BoundConstraint fact)
        => fact is not { Kind: ConstraintKind.Contract, Subject: { } subject, Contract: { } contract } ? null
            : contract.Intrinsic == IntrinsicKind.Owned ? new(subject, null)
            : contract.Type is { } reference && (reference.Symbol ?? contract).Contract is { AssociatedTypes.Count: > 0 } ? new(reference, subject)
            : null;

    // A premise of an input: `Longer outlives Shorter` (both ways where Equality), or `OwnedOrigins(Slot) outlives Shorter` for a Type
    // slot stored below a layer, in the Semantics cases Condition (None for every case); Rule and FixedBinders: a clause's own (OriginRelation).
    private readonly record struct InputPremise(
        BoundOrigin? Longer, BoundType? Slot, BoundOrigin Shorter, bool Equality, BorrowPattern Condition, OriginPremiseRule? Rule = null, BorrowPattern FixedBinders = default);

    // A premise a Constraint gives a body (SPEC 15.2.3): every Origin in OwnedOrigins(Longer) outlives the meet of OwnedOrigins(Shorter),
    // `static` where Shorter is null. A Type at either end (PLAN G2278).
    private readonly record struct ConstraintPremise(BoundType Longer, BoundType? Shorter);

    // A part of the walk: the next of its Type's clauses (Clauses) and the step it resumes at.
    private record struct InputFrame(BoundType Type)
    {
        internal ClauseCursor Clauses;

        internal int Step { get; set; }
    }

    private ref struct InputPremises
    {
        private readonly Binding binding;
        private readonly HashSet<(BoundType Type, BoundType? Instance)> entered;
        private readonly BoundType? instance;
        private readonly ref UseScope at;
        private readonly CallableInstance comparison;
        private InputFrame[] frames;
        private int depth;

        // The layer whose stored walk (`stored`) runs: its Origin and the cases it exists in; null while none runs.
        private (BoundOrigin Outer, BorrowPattern Condition)? layer;
        private StoredOrigins stored;

        internal InputPremises(
            Binding binding, BoundType input, HashSet<(BoundType Type, BoundType? Instance)> entered, BoundType? instance, ref UseScope at, in CallableInstance comparison)
        {
            this.binding = binding;
            this.entered = entered;
            this.instance = instance;
            this.at = ref at;
            this.comparison = comparison;
            this.frames = binding.inputFrames.Rent(16);
            this.EnterPart(input);
        }

        public InputPremise Current { readonly get; private set; }

        public readonly InputPremises GetEnumerator() => this;

        public bool MoveNext()
        {
            while (true)
            {
                if (this.layer is { } layer)
                {
                    if (this.stored.MoveNext())
                    {
                        var item = this.stored.Current;
                        this.Current = new(item.Origin, item.Origin is null ? item.Type : null, layer.Outer, Equality: false, layer.Condition | item.Case);
                        return true;
                    }

                    this.EndLayer();
                }

                if (this.depth == 0)
                {
                    return false;
                }

                if (this.NextPart(ref this.frames[this.depth - 1]))
                {
                    return true;
                }
            }
        }

        // Ends a stored walk left open by an enumeration stopped early, and returns the frames.
        public void Dispose()
        {
            if (this.layer is not null)
            {
                this.EndLayer();
            }

            this.binding.inputFrames.Return(this.frames, clearArray: true);
        }

        // After a relation that states a nested layer's Origin outlives the running one's: leaves out what that layer stores, which its own
        // walk relates to its Origin. Only a layer that is there in every case and that this enumeration enters as a part of its own, so
        // none of a held Function Type's signature; nothing after any other item. Whether the relations left out say more is the consumer's.
        internal void SkipNestedLayer()
        {
            if (this.layer is not null && this.stored.Current is { Held: false, Type: var type } &&
                this.binding.WellFormedLayer(type, ref this.at, this.comparison) is { Condition.IsNone: true })
            {
                this.stored.SkipParts();
            }
        }

        // A part, entered once under the walk's instance; a nested Function Type adds none.
        private void EnterPart(BoundType type)
        {
            if (type.Kind == BoundTypeKind.Function || !this.entered.Add((type, this.instance)))
            {
                return;
            }

            if (this.depth == this.frames.Length)
            {
                // The top of the scratch: every enumeration a consumer began between items has returned its frames.
                var frames = this.frames;
                this.binding.inputFrames.Return(frames);
                this.frames = this.binding.inputFrames.Rent(2 * frames.Length);
                frames.AsSpan(0, this.depth).CopyTo(this.frames);
            }

            this.frames[this.depth++] = new(type) { Clauses = this.binding.GivenClauses(type, this.at.Use, this.comparison) };
        }

        // One step of a part: its Type's next clause, then the stored walk of the layer it forms, then its parts (a pair layer's target,
        // every other Type's components); whether the step formed an item.
        private bool NextPart(ref InputFrame frame)
        {
            var type = frame.Type;
            while (this.binding.NextClause(type, ref frame.Clauses, this.at.Use, this.comparison, out var clause))
            {
                if (!this.binding.AwaitsPublication(frame.Clauses))
                {
                    this.Current = new(clause.Longer, null, clause.Shorter, clause.Equality, clause.Condition, clause.Rule, clause.FixedBinders);
                    return true;
                }
            }

            var step = frame.Step++;
            if (step == 0)
            {
                if (this.binding.WellFormedLayer(type, ref this.at, this.comparison) is { } formed)
                {
                    this.stored = new(this.binding, formed.Target, ref this.at, this.comparison);
                    this.layer = (formed.Outer, formed.Condition); // Last: a walk that failed to begin is none to end (Dispose).
                }
            }
            else if (step - 1 < PartCount(type))
            {
                this.EnterPart(Part(type, step - 1)); // The frame moves.
            }
            else
            {
                this.depth--;
            }

            return false;
        }

        private void EndLayer()
        {
            this.stored.Dispose();
            this.layer = null;
        }
    }
}
