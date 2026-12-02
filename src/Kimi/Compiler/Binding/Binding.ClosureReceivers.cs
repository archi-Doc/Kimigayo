// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// A Closure's call receiver (SPEC 7.7.3, 7.7.2): the minimum receiver a call of the Closure needs, classified from the uses of its
// captures in its bound body.
// - Responsibility: ClosureEffects, one reusable visitor: a capture or a stored part of it that its use moves (the one place-use
//   rule's Consuming, Binding.UseOf), or an outer environment binding a nested Closure's entry moves, makes the call Consuming; a
//   Place reached from a capture (the capture itself or a Place its path reaches through NextPathStep's steps: a part of it, a
//   captured referent, a raw pointer's referent) whose use needs it exclusively (NeedsExclusively, by the same rule over its
//   consumer's takes; past a raw step also a Take or an in-place destruction, and the path continues through a pointer derived from
//   a reached one, Below: SPEC 7.7.3's environment rule; a use of a body local whose own storage holds a raw pointer in some admitted
//   case (Held, SPEC 8.15.2) that every definition derives from an environment pointer starts the walk past its own Place,
//   Derive, R7-Y2c; its definitions are its initializer, a plain write of it or a stored part and, with a holding no traced value
//   states, an exclusive take or an address of it, G1611; a lend is one step, whose level the walk counts until a dereference leaves
//   the start's storage, Lend, G1615), or a nested entry that Reborrows or exclusively borrows an outer
//   environment binding, makes it Exclusive; every other use borrows (Shared). An acquisition of the binding itself
//   by value without an operator (TakenByCase: as the Adjust rule takes it from its consumer, a discarded Place included, or a
//   nested bare entry) that Reborrows in some admitted cases makes it Exclusive in exactly those (SPEC 8.14): the capture is marked
//   (BoundCapture.BareReborrows); every other use counts in every case (CaseFreeReceiver). Every use of such a capture is taken by
//   its consumer's Adjust rule or explained: a use a failure explains (SPEC 23.1.2: its own, its consumer's failure or dependency
//   outside a bare acquisition position, or a consumer the HIR publisher keeps Error or Unset) or that a Syntax node holds is taken
//   by no acquisition and marks nothing. A use no consumer takes is a broken contract, published (Unlisted).
// - Inputs: the Closure's bound body (each node's bound symbol, Type, call, value call and conversion), the adaptations Binding
//   recorded, a nested Closure's published Storage; the Adjust rule (AdjustChildren, ChildAdjust, Discarded, Covers, OpOf, UseOf),
//   IsBareAcquisitionPosition, HasFailureCauses and BareReborrows; each node's value identity (SourceRef), the key of what a Classify
//   knows of it.
// - Outputs: BoundClosure's receiver facts: Receiver, the strongest over every case, which every reader of a Closure's call
//   receiver reads (value calls, candidate selection and Callable proofs, effects and the MIR builder);
//   CaseFreeReceiver and the captures' BareReborrows, from which a view of one case reads that case's receiver; Classified;
//   ExclusiveUse and ExclusiveReborrow, the Exclusive cause a write record names (Binding.Diagnostics.cs); Unlisted, which
//   BindConcreteClosure fails as a broken contract, a located InternalInvariant_Kd (DECISIONS R7-M53; R4-M145's net); Undecided,
//   the uses whose need no fact decides (a foreign import's call passed a pointer reached from a capture, DECISIONS R7-Y2; a write through
//   a body local only some definitions derive from an environment pointer, R7-Y2c), which it fails alike.
// - Invariants: Classify runs once per binding of a Closure that bound its body, right after it, from the facts BindClosure and
//   BindConcreteClosure reset (Shared, no mark, no cause, not Classified); only this binding's captures are classified; the
//   case-free receiver only strengthens, Receiver is derived from the facts once at the end and the first exclusive use while the
//   call is not Consuming is kept; a nested function's body is never visited, so one Closure is classified at a time. What a
//   Classify knows of a node (Facts: its Op, its children's takes recorded, its own takes) is that Classify's: the store is emptied at
//   its start, holds one row per node met (a consumer, a child it takes, a parent or a definition's root whose Op is read) and is never
//   sized by the module. A row's key is its node's SourceRef.Of, which numbers no node here and moves none to another table: every node
//   met is one the Adjust rule reads in a bound body, so its module's table already numbers it (FactsOf, TakeRecord.Row).
// - Prohibitions: no record or failure; no other component classifies a Closure's receiver.

using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    private ClosureEffects? closureEffects;

    /// <summary>Gets the children's takes ClosureEffects recorded (once per consumer and selection) and the definitions it read, which a
    /// scaling check reads.</summary>
    internal long ClosureWork => this.closureEffects?.Work ?? 0;

    // One reusable visitor classifies each closure's receiver from the uses of its captures (SPEC 7.7.3); it never visits a
    // nested function's body, so one closure is classified at a time.
    private sealed class ClosureEffects(Binding binding) : KotoVisitor
    {
        // What this Classify knows of each node it met (Facts), by the node's value identity; kept across Classify calls, so a warm
        // classification reuses its storage, which the nodes met size.
        private readonly Dictionary<SourceRef, Facts> met = new();

        // SPEC 5.2.1 condition 3, 7.7.3, 8.15.2 (R7-Y2c, G1611, G1615): each definition of a body local whose storage holds a raw pointer in
        // some admitted case (PointerLocal) by the root it is reached from and its value (Define; null: no traced value); the uses of such
        // locals; what each local's definitions hold and its level, the least over them (Derive); each local's PointerLocal answer, read
        // once per Classify; and Held's fold storage.
        private readonly List<(BindingSymbol Local, Koto? Root, Koto? Value)> definitions = new();
        private readonly List<Koto> localUses = new();
        private readonly Dictionary<BindingSymbol, (Holds Held, int Lent)> holds = new();
        private readonly Dictionary<BindingSymbol, bool> pointerLocals = new();
        private readonly List<Hold> heldScratch = new();
        private readonly HashSet<BoundType> heldSeen = new(ReferenceEqualityComparer.Instance);
        private FunctionKoto function = null!;
        private BoundClosure plan = null!;

        // The children's takes recorded and the definitions Derive read, over every Classify: a scaling check reads it (ClosureWork).
        public long Work { get; private set; }

        // The uses of a capture that Reborrows in some admitted case that no consumer takes (TakenByCase is null): broken contracts.
        public List<Koto> Unlisted { get; } = new();

        // The uses whose need no published fact decides, each a located Unsupported_Kd: a call of a foreign import that a pointer reached
        // from a capture is passed to, whose contract's writes are prose (ContractWritesThrough; DECISIONS R7-Y2); a write-capability access
        // through a body local that only some definitions derive from an environment pointer, where no flow fact states which one reaches
        // the access (R7-Y2c).
        public List<Koto> Undecided { get; } = new();

        public void Classify(FunctionKoto function, BoundClosure plan)
        {
            this.met.Clear();
            this.definitions.Clear();
            this.localUses.Clear();
            this.holds.Clear();
            this.pointerLocals.Clear();
            this.function = function;
            this.plan = plan;
            this.Unlisted.Clear();
            this.Undecided.Clear();
            if ((function.Body as Koto ?? function.ExpressionBody) is { } body)
            {
                this.Visit(body);
            }

            // SPEC 5.2.1 condition 3, 7.7.3: a use of a body local holding a pointer derived from an environment pointer starts the walk as
            // a capture's use does; its own Place is the body's (UsesExclusively).
            this.Derive();
            foreach (var use in this.localUses)
            {
                if (this.HoldsOf(use) is var held && held.HasFlag(Holds.Environment) && this.UsesExclusively(use, null, this.LevelOf(use, use)).Use == PlaceUse.Exclusive)
                {
                    if (held != Holds.Environment)
                    {
                        this.Undecided.Add(use); // Only some definitions hold one: no flow fact states which reaches this use.
                    }
                    else if (this.plan.CaseFreeReceiver != SemanticsKind.Owner)
                    {
                        this.plan.CaseFreeReceiver = SemanticsKind.Uniq;
                        this.plan.ExclusiveUse ??= use;
                    }
                }
            }

            // SPEC 7.7.3: the strongest requirement over every admitted case.
            var receiver = plan.CaseFreeReceiver;
            for (var i = 0; receiver == SemanticsKind.Ref && i < plan.Storage.Count; i++)
            {
                receiver = plan.Storage[i].BareReborrows ? SemanticsKind.Uniq : receiver;
            }

            plan.Receiver = receiver;
            plan.Classified = true;
        }

        public override void Visit(Koto node)
        {
            if (node is FunctionKoto nested)
            {
                if (nested.ClosureDefinition is { } child)
                {
                    this.VisitEntries(nested, child);
                }

                return;
            }

            if (node.BoundSymbol is { Kind: BindingSymbolKind.Capture } symbol && this.CaptureOf(symbol) is >= 0 and var at)
            {
                var use = node;
                while (use.Parent is ParenthesizedKoto ||
                    (use.Parent is IndexKoto index && ReferenceEquals(index.Left, use) && use.BoundType?.Kind == BoundTypeKind.FixedArray) ||
                    (use.Parent is MemberAccessKoto part && ReferenceEquals(part.Left, use) &&
                        (use.BoundType?.Kind == BoundTypeKind.Tuple || (AdtDef.IsStruct(use.BoundType) && part.BoundSymbol?.Property?.IsStored == true && !IsGetterResult(part)))))
                {
                    // Reading or updating a captured stored part obtains that part's authority, not a whole-value Move: the
                    // Consuming need is the take of the stored part a use takes.
                    use = use.Parent;
                }

                var need = this.UsesExclusively(node, use, 0);
                if (need.Use is PlaceUse.ByCase or PlaceUse.Exclusive)
                {
                    if (need.Use == PlaceUse.ByCase)
                    {
                        this.plan.Storage[at] = this.plan.Storage[at] with { BareReborrows = true };
                    }
                    else if (this.plan.CaseFreeReceiver != SemanticsKind.Owner)
                    {
                        this.plan.CaseFreeReceiver = SemanticsKind.Uniq;
                    }

                    if (this.plan.CaseFreeReceiver != SemanticsKind.Owner && this.plan.ExclusiveUse is null)
                    {
                        // The Reborrow cause holds in every case only for a take that is no by-case one: a pair layer's Reborrow is its
                        // exclusive cases' (PLAN G254), which the general cause covers without naming a case.
                        this.plan.ExclusiveUse = node;
                        this.plan.ExclusiveReborrow = need.Use == PlaceUse.Exclusive && binding.adaptations.TryGetValue(use, out var adaptation) &&
                            adaptation.Kind == ExpectedAdaptationKind.Reborrow;
                    }
                }
                else if (need.Use == PlaceUse.Consuming)
                {
                    // SPEC 7.7.3, 13.5.3: transferring a capture out of the environment makes the call Consuming; a Consuming call of
                    // a captured Copy Closure Copies it. Ownership rejects a Move out of a capture in a Shared or Exclusive call.
                    this.plan.CaseFreeReceiver = SemanticsKind.Owner;
                }

                if (!need.Listed)
                {
                    this.Unlisted.Add(node); // No consumer takes this use: a broken contract (TakenByCase).
                }
            }
            else if (node.BoundSymbol is { Kind: BindingSymbolKind.Local } local && this.PointerLocal(local, node))
            {
                this.localUses.Add(node);
                this.Redefines(local, node);
            }

            // The definitions (Derive) of a local whose own storage holds a raw pointer: its initializer, and what a use of it writes or takes
            // (Redefines).
            if (node is VariableKoto { InitializerKoto: { } value } variable && variable.NameKoto.BoundSymbol is { Kind: BindingSymbolKind.Local } declared &&
                this.PointerLocal(declared, variable))
            {
                this.Define(declared, value);
            }

            // SPEC 14.6.2 (G1611-4 B-1, G1615 B2): each `for` slot is the payload of its loop's published `next` call, read by the call's own
            // row (HoldsOf): a slot taken by reference is a reference the call returns.
            if (node is ForKoto loop && BoundMatch.Of(binding, loop) is { } slots)
            {
                for (var i = 0; i < slots.Positions.Count; i++)
                {
                    if (slots.Positions[i] is { Kind: BoundPatternKind.Binding, BodySymbol: { Kind: BindingSymbolKind.Local } slot } && this.PointerLocal(slot, loop))
                    {
                        this.Define(slot, HirTables.Iteration(loop)!.Next);
                    }
                }
            }

            node.VisitChildren(this);
        }

        // The operation by which a call takes the Place as an argument, or null.
        private static BoundArgumentOperation? ArgumentOf(ReadOnlySpan<BoundArgumentOperation> arguments, Koto place)
        {
            foreach (ref readonly var argument in arguments)
            {
                if (ReferenceEquals(argument.Source, place))
                {
                    return argument;
                }
            }

            return null;
        }

        // SPEC 5.2.1 condition 3, 5.3 (R7-Y2c, G1611): a definition of a body local (Derive) by a value: none where the value's Type holds no
        // pointer; through each child its operation acquires where the root the value is reached from is an Aggregate (a construction) or a
        // Group (an operand evaluated as it is), its published Op's rows (AdjustChildren); else that root. A null value (Redefines' take) is a
        // definition no traced value states, whose holding is unknown (HoldsOf).
        private void Define(BindingSymbol local, Koto? value)
        {
            this.holds.TryAdd(local, (Holds.None, int.MaxValue));
            if (value is null)
            {
                this.definitions.Add((local, null, null));
                return;
            }

            if (value.BoundType is not { } type || !this.Held(type, value).Pointer)
            {
                return;
            }

            var root = this.RootOf(value);
            if (this.OpOf(root, ref this.FactsOf(root)) is var op and (HirOp.Aggregate or HirOp.Group))
            {
                var children = new Definitions(this, local);
                binding.AdjustChildren(root, op, PlaceUse.Shared, ref children);
                return;
            }

            this.definitions.Add((local, root, value));
        }

        // SPEC 13.7.1, 5.3, 15.1.5, 5.2.1 condition 3 (G1611): what a use of a body local makes of its definitions, read climbing the local's
        // own storage from the use (its parts' Member, InlinePart and ArrayElement steps, Below's, and groups): at a plain write `p = v` the
        // local is defined by v, at an update it keeps its provenance (SPEC 5.3); else, where the one place-use rule takes `p` exclusively
        // (UseOf: an exclusive borrow, a `uniq` receiver or argument, an Exclusive Subject) or its address is taken (`p@raw`, in some case
        // of a case adaptation too), it is defined with a holding no traced value states. The climb ends at either.
        private void Redefines(BindingSymbol local, Koto use)
        {
            for (var place = use; ; place = place.Parent!)
            {
                if (IsWriteTarget(place, out var write))
                {
                    if (write)
                    {
                        this.Define(local, ((BinaryKoto)Grouped(place).Parent!).Right);
                    }

                    return;
                }

                if (this.UseOf(place) is PlaceUse.Exclusive or PlaceUse.ByCase || this.Addressed(place))
                {
                    this.Define(local, null);
                    return;
                }

                if (place.Parent is not { } parent || !(IsGroup(parent) ||
                    (ReferenceEquals(this.Below(parent, out var step), place) && step is PathStep.Member or PathStep.InlinePart or PathStep.ArrayElement)))
                {
                    return;
                }
            }
        }

        // SPEC 5.2.1 condition 3: whether a Place's address is taken (`P@raw`), by its conversion or in some admitted case of a case
        // adaptation (the plan's AddressBorrow).
        private bool Addressed(Koto place) => place.Parent is ConversionKoto conversion && ReferenceEquals(conversion.Left, place) &&
            (conversion.ConversionBinding == ConversionBinding.Address ||
                (conversion.ConversionBinding == ConversionBinding.CaseAdaptation && binding.AdaptationOf(conversion)?.AddressBorrow is not null));

        // The root a value is reached from, Below's steps descended: a call's result, a literal or a binding (SPEC 5.2.1 condition 3).
        private Koto RootOf(Koto value)
        {
            while (this.Below(value, out _) is { } below)
            {
                value = below;
            }

            return value;
        }

        // Whether a body local's definitions and uses are walked (R7-Y2c, G1611): its storage holds a raw pointer in some admitted case
        // (Held, SPEC 8.15.2), since the receiver is one answer for every case, the strongest over them (7.7.3). Read once per
        // Classify, at the local's first meeting (its declaration, whose scope admits every case a later use's does: premises only narrow).
        private bool PointerLocal(BindingSymbol local, Koto at)
        {
            ref var known = ref CollectionsMarshal.GetValueRefOrAddDefault(this.pointerLocals, local, out var met);
            if (!met)
            {
                known = local.Type is { } type && this.Held(type, at).Pointer;
            }

            return known;
        }

        // SPEC 3.3.4, 5.2.1 condition 3, 8.15.2, 13.5.6 (G1611 C1, C-d; G1615 B2): what a value of a Type holds, one level at a time
        // (Binding.Holdings): a raw pointer in some admitted case (Pointer), where the Type itself possibly is one (IsPointerInSomeCase) or a
        // part it passes on (Hold.PassesOn, not a Loan, which has no Places: an inline part, an own step through no raw layer) or a safe
        // reference's referent (Hold.IsReference) holds one; and a reference row (Reference), a referent no traced value states (SPEC 7.7.3's
        // last sentence covers a pointer a call returns, not storage a reference it returns refers to). A raw layer is not the value's
        // storage. Nothing past Binding's Limit (Holdings false) or a part Binding did not bind (a null Part) is read: a located record of
        // Binding rejects the program, so this check, reading the failed input, adds nothing there.
        private (bool Pointer, bool Reference) Held(BoundType type, Koto at)
        {
            this.heldScratch.Clear();
            this.heldSeen.Clear();
            var (pointer, reference) = (false, false);
            for (var (next, read) = (type, 0); ; next = this.heldScratch[read++].Part!)
            {
                if (this.heldSeen.Add(next))
                {
                    if (binding.IsPointerInSomeCase(next, at))
                    {
                        pointer = true;
                    }
                    else if (!binding.Holdings(next, read == 0 ? null : this.heldScratch[read - 1].Written, read == 0 ? null : this.heldScratch[read - 1].Holder, this.heldScratch))
                    {
                        break;
                    }
                }

                while (read < this.heldScratch.Count && !((this.heldScratch[read].PassesOn && this.heldScratch[read].Step != HoldStep.Loan) || this.heldScratch[read].IsReference))
                {
                    read++;
                }

                if ((pointer && reference) || read == this.heldScratch.Count || this.heldScratch[read].Part is null)
                {
                    break;
                }

                reference |= this.heldScratch[read].IsReference;
            }

            return (pointer, reference);
        }

        // One step of the walk from a node toward what it is reached from (UsesExclusively climbs it): a group's operand, the path's next
        // Place (NextPathStep, step), a derived pointer's operand, SPEC 5.2.1 condition 3's closed list (5.3, 5.4): a displacement `p + n` or
        // `p - n`, a conversion between raw pointer Types, an Origin-stating or Origin-dropping conversion or fit, or an identity conversion,
        // each keeping the operand's provenance, a case adaptation's in some admitted case (DerivesFromOperand, 8.15.2), or a lend's operand,
        // the Place its reference, object view or address refers to (LendsOperand, 13.5.6, 5.4: the level Lend counts); null where none. No
        // other form derives: a `usize` round trip has none (5.5), and a pointer a call with a body returns is not derived from its arguments
        // (the owner's O-76 (b) (i)).
        private Koto? Below(Koto node, out PathStep step)
        {
            step = binding.NextPathStep(node, out var next);
            return node switch
            {
                ParenthesizedKoto group => group.Operand,
                LabeledKoto label => label.Target,
                _ when !ReferenceEquals(next, node) => next,
                BinaryKoto { Akind: KotoKind.Plus or KotoKind.Minus } displacement when displacement.BoundType is { IsPointer: true } &&
                    displacement.Left.BoundType is { IsPointer: true } => displacement.Left,
                ConversionKoto conversion when binding.DerivesFromOperand(conversion) || binding.LendsOperand(conversion) => conversion.Left,
                _ => null,
            };
        }

        // SPEC 7.7.2, 7.7.3: a nested Closure's entries of this binding's captures, each taken as the one place-use rule's Take takes its
        // acquisition (BoundCapture.Adjust) at the nested Closure: moving an outer environment value is Consuming; Reborrowing it or
        // borrowing its slot exclusively needs exclusive access to the outer environment, in the cases where it Reborrows for a bare entry.
        private void VisitEntries(FunctionKoto nested, BoundClosure child)
        {
            // Indexed over the storage list: enumerating the read-only interface boxes its enumerator on every pass.
            for (var i = 0; i < child.Storage.Count; i++)
            {
                var capture = child.Storage[i];
                if (this.CaptureOf(capture.Source) is not (>= 0 and var outer))
                {
                    // SPEC 5.3, 15.1.5 (G1611 B-2): an entry that takes a walked body local exclusively, as the climb's take row (Redefines),
                    // defines it with a holding no traced value states.
                    if (capture.Source is { Kind: BindingSymbolKind.Local } local && this.PointerLocal(local, nested) &&
                        binding.Take(local.Type, nested, capture.Adjust) is PlaceUse.Exclusive or PlaceUse.ByCase)
                    {
                        this.Define(local, null);
                    }

                    continue;
                }

                var use = binding.Take(capture.Source.Type, nested, capture.Adjust);
                if (use == PlaceUse.Consuming)
                {
                    this.plan.CaseFreeReceiver = SemanticsKind.Owner;
                    continue;
                }

                if (use == PlaceUse.Shared)
                {
                    continue;
                }

                if (use == PlaceUse.ByCase)
                {
                    this.plan.Storage[outer] = this.plan.Storage[outer] with { BareReborrows = true };
                }
                else if (this.plan.CaseFreeReceiver != SemanticsKind.Owner)
                {
                    this.plan.CaseFreeReceiver = SemanticsKind.Uniq;
                }

                if (this.plan.CaseFreeReceiver != SemanticsKind.Owner)
                {
                    this.plan.ExclusiveUse ??= nested;
                }
            }
        }

        // SPEC 7.7.3, 7.7.2: whether the body uses a Place reached from a capture (the capture itself or a Place its path reaches, one
        // NextPathStep at a time: a part of it through Fields or elements, a captured referent through a follow, a raw pointer's
        // referent, `*p` as `p[0]`, SPEC 5.2) exclusively. Such a body uses its environment, or what it reaches, exclusively, so the call is
        // Exclusive, by case only where that use is an acquisition of the capture itself by value that Reborrows in some admitted cases,
        // which the capture's case Type tells. Such a Reborrow of a Place reached through the capture takes that Place's cases, which
        // the capture's do not tell, so it counts in every case: the strongest receiver (PLAN G13). A Move of the capture or of a stored
        // part of it (owned, Visit's) transfers it out of the environment (Consuming). Whether a rule decides the need by case (Listed) is
        // the capture's own (NeedsExclusively). From a body local holding an environment pointer (owned null, R7-Y2c) the walk starts the
        // same way at the local's level (lent, G1615), but the start's storage is the body's: until a dereference leaves it (Lend) only an
        // operation contract's write through the pointer counts.
        private Need UsesExclusively(Koto capture, Koto? owned, int lent)
        {
            var listed = true;
            var raw = false;
            for (var place = capture; ; place = place.Parent!)
            {
                var need = owned is null && lent >= 0
                    ? new Need(this.ContractWritesThrough(place) ? PlaceUse.Exclusive : PlaceUse.Shared, true)
                    : this.NeedsExclusively(place, raw);
                listed = ReferenceEquals(place, capture) ? need.Listed : listed;
                if (need.Use is PlaceUse.ByCase or PlaceUse.Exclusive)
                {
                    var byCase = need.Use == PlaceUse.ByCase && ReferenceEquals(KotoHelper.UnwrapParentheses(place), capture);
                    return new(byCase ? PlaceUse.ByCase : PlaceUse.Exclusive, listed);
                }

                if (need.Use == PlaceUse.Consuming && ReferenceEquals(place, owned))
                {
                    return new(PlaceUse.Consuming, listed);
                }

                // SPEC 7.7.3: past a raw pointer's pointee the environment's write authority is what an access needs. A pointer derived
                // from an environment pointer (Below) is that pointer, and a pointer read through a raw Place the environment reaches is
                // read from the environment (the owner's O-76 (c) (i)), so the walk continues past a raw step.
                if (!ReferenceEquals(this.Below(place.Parent!, out var step), place))
                {
                    return new(PlaceUse.Shared, listed);
                }

                raw |= step == PathStep.RawFollow;
                lent = this.Lend(lent, place.Parent!, step, place);
            }
        }

        // SPEC 13.5.5-6, 5.4, 3.4.3 (G1615-3 item 3, C3): the level past one step of the walk from `next` to `node`: a lend of its operand
        // (LendsOperand) pushes; each borrow, pair, Slice or raw layer the step dereferences (DereferencedLayers, PlaceAuthority's one rule)
        // pops once; a pop at level 0 leaves the start's storage (-1), which no later step re-enters; an own step neither pops nor leaves.
        // A level no definition bounds (int.MaxValue, Derive) stays unbounded.
        private int Lend(int lent, Koto node, PathStep step, Koto next)
            => lent is < 0 or int.MaxValue ? lent
                : node is ConversionKoto conversion && binding.LendsOperand(conversion) ? lent + 1
                : Math.Max(lent - binding.DereferencedLayers(step, next.BoundType), -1);

        // SPEC 5.2.1 condition 3 ("every pointer derived from it (copies, ...)"), 7.7.3 (R7-Y2c, G1615 B1): what the definitions of each body
        // local whose storage holds a raw pointer in some admitted case (PointerLocal) hold, the union of their roots' (HoldsOf), and its level,
        // the least of theirs (LevelOf), one least fixpoint: holdings only grow and levels only fall. A definition above the local's level is
        // still in body storage where the local's walk leaves it, so it adds Own. Each pass reads every definition, and the passes are bounded
        // by the locals and their levels; a level no definition bounds (a cycle of copies) holds nothing.
        private void Derive()
        {
            for (var changed = true; changed;)
            {
                changed = false;
                this.Work += this.definitions.Count;
                foreach (var (local, root, value) in this.definitions)
                {
                    var level = root is null ? 0 : this.LevelOf(root, value!);
                    var lent = Math.Min(this.holds[local].Lent, level);
                    var held = this.holds[local].Held | this.HoldsOf(root) | (level > lent && level < int.MaxValue ? Holds.Own : Holds.None);
                    changed |= (held, lent) != this.holds[local];
                    this.holds[local] = (held, lent);
                }
            }
        }

        // SPEC 13.5.5-6, 5.4 (G1615 B1, C3): the level of a definition's value: a body local root's (0 for one with no holds row, whose
        // storage is the body's) counted to the value as the walk counts it (Lend), a definition left at -1 at 0; any other root's 0, its
        // storage no body local's. A root's level no definition bounds yet bounds none.
        private int LevelOf(Koto root, Koto value)
        {
            if (HirTables.ResOf(root) != HirRes.Local)
            {
                return 0;
            }

            var lent = this.holds.TryGetValue(root.BoundSymbol!, out var row) ? row.Lent : 0;
            for (var place = root; !ReferenceEquals(place, value); place = place.Parent!)
            {
                this.Below(place.Parent!, out var step);
                lent = this.Lend(lent, place.Parent!, step, place);
            }

            return Math.Max(lent, 0);
        }

        // SPEC 5.2.1 condition 3, 7.7.3 (G1611 C3, G1615 B2): what a root holds, a whitelist of the roots whose holding is known: a capture of
        // this binding, an environment pointer; a body local, what its definitions hold so far, or none where its storage holds no pointer; a
        // parameter, a static or a literal, a pointer of its own; a call served by a body or a value call (its result is not derived from its
        // arguments, the owner's O-76 (b) (i); a foreign import's environment arguments are Undecided, R7-Y2) or an intrinsic whose result is
        // fresh (IntrinsicDisposition.FreshResult), a pointer of its own, unless its result holds a reference row (Held: Unknown); a
        // `noinit`, or an Error or Unset root its own record explains (SPEC 23.1.2), none. Every other root, a definition no traced value
        // states (null, G1611 C-a) and a body local with no definition (a Pattern binding) are Unknown. A lend is no root (Below).
        private Holds HoldsOf(Koto? root) => root is null ? Holds.Unknown : HirTables.ResOf(root) switch
        {
            HirRes.Capture when this.CaptureOf(root.BoundSymbol!) >= 0 => Holds.Environment,
            HirRes.Local => this.holds.TryGetValue(root.BoundSymbol!, out var row) ? row.Held : this.PointerLocal(root.BoundSymbol!, root) ? Holds.Unknown : Holds.None,
            HirRes.Param or HirRes.PreparedParam or HirRes.Static => Holds.Own,
            _ => this.OpOf(root, ref this.FactsOf(root)) switch
            {
                HirOp.Literal => Holds.Own,
                HirOp.Call when root is InvocationKoto { BoundType: { } result } call && (binding.ValueCallOf(call) is not null ||
                    (binding.CallOf(call)?.Target.Definition is { } served && (served.Kind == DispositionKind.Body || IntrinsicDisposition.FreshResult(served.Id)))) => this.Held(result, root).Reference ? Holds.Unknown : Holds.Own,
                HirOp.NoInit or HirOp.Error or HirOp.Unset => Holds.None,
                _ => Holds.Unknown,
            },
        };

        // What the use of a Place needs (SPEC 7.7.3, 3.5.1, UseOf): exclusively, past a raw step (raw) also by a Take or an in-place
        // destruction (SPEC 5.2.1 condition 3, 5.2.3); by case when only a pair-case acquisition that Reborrows in some admitted cases needs
        // it (SPEC 8.14), which TakenByCase decides for such a Place; else its value moved (Consuming) or nothing (Shared).
        private Need NeedsExclusively(Koto place, bool raw)
        {
            var use = this.UseOf(place);
            if (use == PlaceUse.Exclusive || (raw && use == PlaceUse.Consuming) || this.ContractWritesThrough(place))
            {
                return new(PlaceUse.Exclusive, true);
            }

            var byCase = place.BoundType is { } bare && binding.BareReborrows(bare, place) ? this.TakenByCase(place) : false;
            return new(byCase == true ? PlaceUse.ByCase : use == PlaceUse.Consuming ? PlaceUse.Consuming : PlaceUse.Shared, byCase is not null);
        }

        // SPEC 5.2, 7.7.3 (the owner's O-21 (ii)): whether a pointer reached from a capture is passed to a call whose operation contract
        // performs an access that needs write capability through it (IntrinsicDisposition.WritesThrough, by its intrinsic), the body's own
        // access. A foreign import's contract is prose the compiler cannot read (SPEC 22.6), so its call is kept as Undecided, a located
        // Unsupported_Kd.
        private bool ContractWritesThrough(Koto place)
        {
            if (place.BoundType is not { IsPointer: true } || place.Parent is not InvocationKoto invocation || binding.CallOf(invocation) is not { } call ||
                ArgumentOf(call.ArgumentOperations, place) is not { } argument)
            {
                return false;
            }

            if (call.Target.Declaration is FunctionKoto declaration && declaration.FindAttribute(AttributeKind.LibraryImport) is not null)
            {
                if (!this.Undecided.Contains(invocation))
                {
                    this.Undecided.Add(invocation);
                }

                return false;
            }

            return IntrinsicDisposition.WritesThrough(call.Target.Definition.Id, argument.ParameterIndex);
        }

        // What the use of a Place reached from a capture needs, as the one place-use rule decides it (Binding.UseOf) over its consumer's
        // takes under the shared selection (TakesOf: an exclusive use of a user index's element is found above it, SPEC 4.7.1). A grouped
        // Place is taken as its group.
        private PlaceUse UseOf(Koto place)
        {
            if (IsGroup(place.Parent))
            {
                return PlaceUse.Shared;
            }

            var takes = this.TakesOf(place, exclusive: false) ?? default;
            return binding.UseOf(place, takes.Last, takes.Earlier, place.Parent);
        }

        // A node's evaluated Op (Binding.OpOf), read once per Classify: a call's Op reads its N argument operations, so every capture use
        // of its consumer reads it once.
        private HirOp OpOf(Koto node, ref Facts facts)
        {
            if ((facts.Marks & Marks.Op) == 0)
            {
                facts.Op = binding.OpOf(node);
                facts.Marks |= Marks.Op;
            }

            return facts.Op;
        }

        // The row of a node met, created when absent; it is valid until the next row is created.
        private ref Facts FactsOf(Koto node) => ref CollectionsMarshal.GetValueRefOrAddDefault(this.met, SourceRef.Of(node), out _);

        // SPEC 3.5, 8.14, 14.2.2, 23.1.2 (DECISIONS R4-M145): whether a Place is taken by case (Take's ByCase, a pair-case acquisition that
        // Reborrows in some admitted case) as the Adjust rule takes it (TakesOf), its groups taken through: false where its own failure
        // explains it; null, a broken contract, where an evaluated consumer takes no such child or a user index's two selections take it
        // differently, which SPEC 4.7.1 excludes (both take the key by `ref/Key` and the receiver by a borrow).
        private bool? TakenByCase(Koto place)
        {
            if (Rejected(place))
            {
                return false;
            }

            var shared = this.TakesOf(place, exclusive: false)?.ByCase(binding, place);
            return shared == this.TakesOf(place, exclusive: true)?.ByCase(binding, place) ? shared : null;
        }

        // SPEC 3.5, 14.2.2, 23.1.2: a Place's takes, its groups taken through, under one capability of its consumer's own use: in Discard
        // Context, as its container discards it (Binding.Discarded, the plan-row Adjust the MIR builder reads); else as its consumer takes
        // it, the nearest ancestor its parent does not cover (Binding.Covers), the Closure under classification taken as a Closure. A
        // consumer whose failure or dependency explains its inputs (HasFailureCauses) leaves only a position that acquires by bare
        // acquisition by itself its own take (IsBareAcquisitionPosition); one the HIR publisher's walk takes no child of takes none.
        // One consumer's takes are recorded once per Classify and selection (TakeRecord, every child's two rows), so a consumer with N capture
        // uses is walked once, not once per use; null where it takes no such child.
        private ConsumedTakes? TakesOf(Koto place, bool exclusive)
        {
            var target = Grouped(place);
            if (!IsValueContext(target))
            {
                return new(binding.Discarded(place), default);
            }

            var consumer = target.Parent!;
            while (consumer.Parent is { } outer && binding.Covers(outer, consumer))
            {
                consumer = outer;
            }

            var closure = ReferenceEquals(consumer, this.function);
            if (!closure && binding.HasFailureCauses(consumer))
            {
                return new(IsBareAcquisitionPosition(target) ? binding.ChildAdjust(target, HirAdaptation.None, UseKind.Acquisition, claimed: PlaceUse.Shared) : default, default);
            }

            ref var facts = ref this.FactsOf(consumer);
            var op = closure ? HirOp.Closure : this.OpOf(consumer, ref facts);
            if (op is HirOp.Unset or HirOp.Error or HirOp.Syntax)
            {
                // The HIR publisher's walk takes no child of such a consumer, so none is acquired: an Error's or Unset's own record
                // explains it (SPEC 23.1.2: Binding's, the parser's, or the builder's at a broken or Unset node, R4-M61; an admitted
                // misfit's value is the write's), and a Syntax node evaluates none.
                return new(default, default);
            }

            var walked = exclusive ? Marks.ExclusiveWalk : Marks.SharedWalk;
            if ((facts.Marks & walked) == 0)
            {
                facts.Marks |= walked;
                var record = new TakeRecord(binding, this.met, exclusive);
                binding.AdjustChildren(consumer, op, exclusive ? PlaceUse.Exclusive : PlaceUse.Shared, ref record);
                this.Work += record.Count;
            }

            return this.met.TryGetValue(SourceRef.Written(target), out var taken) ? taken.Takes(exclusive) : null;
        }

        // The index of the capture of this binding whose environment binding a use names, or -1 (SPEC 7.7.3: the resolved operations of
        // the body this binding bound).
        private int CaptureOf(BindingSymbol environment)
        {
            for (var i = 0; i < this.plan.Storage.Count; i++)
            {
                if (ReferenceEquals(this.plan.Storage[i].Environment, environment))
                {
                    return i;
                }
            }

            return -1;
        }

        // What the definitions of a body local whose own storage holds a raw pointer in some admitted case hold (R7-Y2c, G1611): a pointer derived
        // from an environment pointer, one of its own, or both on some definitions, where no flow fact states which one reaches a use.
        [Flags]
        private enum Holds : byte
        {
            None = 0,

            // A pointer of its own: a call's result, an allocation, a literal, a parameter.
            Own = 1,

            // A pointer derived from an environment pointer.
            Environment = 2,

            // Either: no traced value states which (HoldsOf).
            Unknown = Own | Environment,
        }

        // What a Classify knows of a node (Facts.Marks): its Op is read (OpOf); its children's takes are recorded under the shared and the
        // exclusive selection (TakesOf); its consumer's record took it under each (TakeRecord).
        [Flags]
        private enum Marks : byte
        {
            None = 0,
            Op = 1,
            SharedWalk = 2,
            ExclusiveWalk = 4,
            SharedTake = 8,
            ExclusiveTake = 16,
        }

        // What a use of a Place needs of the environment (SPEC 7.7.3, 8.14): exclusive access (Exclusive), or only in the admitted cases
        // where its acquisition by value Reborrows (ByCase), its value moved out (Consuming), or none of these (Shared); and whether a rule
        // decides its acquisition by case (Listed: not where no consumer takes it, TakenByCase).
        private readonly record struct Need(PlaceUse Use, bool Listed);

        // One child's takes by its consumer, as the Adjust rule gives them and the HIR publisher writes them: the last, the column's, and
        // the earlier call's that a later one replaces by another (EarlierAdjust, the plan row's).
        private readonly record struct ConsumedTakes(HirAdjust Last, HirAdjust Earlier)
        {
            // Whether either take is a pair-case acquisition of the child that Reborrows in some admitted case (Binding.Take's ByCase).
            public bool ByCase(Binding binding, Koto child) =>
                binding.Take(child.BoundType, child, this.Last) == PlaceUse.ByCase || binding.Take(child.BoundType, child, this.Earlier) == PlaceUse.ByCase;
        }

        // What one Classify knows of a node it met: its evaluated Op (OpOf) and its takes by its consumer under each selection (TakeRecord),
        // each read only where its mark is set.
        private struct Facts
        {
            public ConsumedTakes Shared;
            public ConsumedTakes Exclusive;
            public HirOp Op;
            public Marks Marks;

            // The node's takes under a selection, or null where its consumer's record took it under none.
            public readonly ConsumedTakes? Takes(bool exclusive) =>
                (this.Marks & (exclusive ? Marks.ExclusiveTake : Marks.SharedTake)) == 0 ? null : exclusive ? this.Exclusive : this.Shared;
        }

        // The record of one consumer's takes under one selection (TakesOf), every child's as the publisher's RowUses writes them: each
        // completed by the claim of its two rows so far (Claimed, DECISIONS R7-M8).
        private struct TakeRecord(Binding binding, Dictionary<SourceRef, Facts> met, bool exclusive) : IHirUses
        {
            private int call = -1;
            private Koto? preceding; // The call's preceding input (EarlierAdjust), reset by Call.

            // The takes recorded (ClosureWork).
            public int Count { get; private set; }

            public void Call(int ordinal) => (this.call, this.preceding) = (ordinal, null);

            public readonly void Unselected(CallPlan call)
            {
            }

            public void Use(Koto? child, HirAdaptation adaptation, UseKind kind)
            {
                if (child is not null)
                {
                    ref var takes = ref this.Row(child, out var taken);
                    this.Fix(child, ref takes, binding.ChildAdjust(child, adaptation, kind, taken ? binding.Claimed(child, takes.Last, takes.Earlier) : PlaceUse.Shared));
                }
            }

            public void Use(Koto? child, in BoundArgumentOperation operation)
            {
                if (child is not null)
                {
                    ref var takes = ref this.Row(child, out var taken);
                    this.Fix(child, ref takes, binding.ChildAdjust(child, operation, taken ? binding.Claimed(child, takes.Last, takes.Earlier) : PlaceUse.Shared));
                }
            }

            public void FixAdjust(Koto? child, HirAdjust adjust, HirPlace place)
            {
                if (child is not null)
                {
                    this.Fix(child, ref this.Row(child, out _), adjust);
                }
            }

            // The child's takes so far under this selection, marked taken for the take that follows (Fix), and whether one was recorded.
            private readonly ref ConsumedTakes Row(Koto child, out bool taken)
            {
                ref var facts = ref CollectionsMarshal.GetValueRefOrAddDefault(met, SourceRef.Of(child), out _);
                var mark = exclusive ? Marks.ExclusiveTake : Marks.SharedTake;
                taken = (facts.Marks & mark) != 0;
                facts.Marks |= mark;
                return ref exclusive ? ref facts.Exclusive : ref facts.Shared;
            }

            private void Fix(Koto child, ref ConsumedTakes takes, HirAdjust adjust)
            {
                this.Count++;
                takes = new(adjust, this.call >= 0 ? EarlierAdjust(this.call, child, this.preceding, takes.Last, adjust) : takes.Earlier);
                this.preceding = child;
            }
        }

        // The definitions of a body local through the children an Aggregate or Group root's operation acquires (Define), each counted
        // (ClosureWork).
        private readonly struct Definitions(ClosureEffects effects, BindingSymbol local) : IHirUses
        {
            public void Call(int ordinal)
            {
            }

            public void Unselected(CallPlan call)
            {
            }

            public void Use(Koto? child, HirAdaptation adaptation, UseKind kind) => this.Child(child);

            public void Use(Koto? child, in BoundArgumentOperation operation) => this.Child(child);

            public void FixAdjust(Koto? child, HirAdjust adjust, HirPlace place) => this.Child(child);

            private void Child(Koto? child)
            {
                if (child is not null)
                {
                    effects.Work++;
                    effects.Define(local, child);
                }
            }
        }
    }
}
