// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Owns publication of HIR facts from the Binding pass: a Final pass's Check publishes between its failure producers and its counting.
// Input: that pass's decisions and syntax slots. Output: Op, Completion, Adjust and Place columns (the jump binding writes the jump
// target rows) and the plan rows' published facts, an explicit discard's in-place destruction among them (DestroysInPlace), and
// the take by which a kept operand's Error's form reads it whole and whether it takes it as an invocation's input (KeptAdjust and
// KeptInput: the Adjust rule run for the Error's form, DECISIONS D-986), whether what it reads so is Copy (KeptCopy: Binding's rule and
// the premises at the operand), and the container occurrence of a generic container's static at each of its names (StaticOwner).
// Publication is versioned and reused; it decides nothing beyond Binding's existing facts.
// The walk is a lasting component: it holds what a node's parent gives it (the parent, its Op, the position, the capability its use needs
// with a by-case need's decider) and passes those to the rows' rules, which read no walk state.
// Two by-case needs meeting at one node have deciders of one pair, which decide alike (UseNeed.Meet: a discarded group's take and its
// operand's, one pair's occurrences annotated apart); deciders of two pairs meeting is a broken contract (InternalInvariant).
// Invariant (DECISIONS Z16): every failure fact it publishes (FailureFact) has its causes (RestingCauses); one without is on Broken.
// Invariant (DECISIONS BU-310): a Place other than a value sits only where HirPlaceKind admits it (PlaceAdmitted); one elsewhere is on Broken.
// Must not resolve again.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// The HIR publisher (plan R2b): the Op, Completion, Adjust and PlaceShape columns of every module, read from the facts the latest pass
// keeps; it decides nothing Binding has not decided.
public sealed partial class Binding
{
    private HirPublisher? hirPublisher;
    private ulong hirVersion;

    // The library module's publication version (HirTables.LibraryVersion; PLAN G949 Stage 2 U3): Frozen once the compilation's library is
    // frozen, the same in every compilation; 0 for a library not frozen (the freeze compilation's before its freeze, a refused one).
    internal ulong LibraryVersion => this.Library.Frozen ? Frozen : 0;

    // The nodes the publisher's jump walk visited (Keeps, DECISIONS BU-106): a scaling check's work measure.
    internal long KeptTargetWork => this.hirPublisher?.TargetWork ?? 0;

    // SPEC 22.10.5: whether a formatting write writes a literal text (a text segment, or a string literal written as a value), whose bytes
    // are known and which needs no Type argument; the one classification the published formatting facts (HasFacts) and the MIR builder's
    // interpolation terms read (DECISIONS R5-M79).
    internal static bool WritesText(CallPlan write) => write.ArgumentOperations[1].Source is StringLiteralKoto;

    // Returns the pass the published columns of the program pass's modules describe (0: none), by which the MIR builder caches its
    // program. A Final pass published them itself (Check, DECISIONS BU-81); another finished pass publishes here, once. The library's
    // module is published by its own pass, which is Final in every Bind (Run).
    internal ulong PublishHir()
    {
        if (this.running || this.Result == default || this.hirVersion == this.storageVersion)
        {
            return this.hirVersion;
        }

        this.PublishPass();
        return this.hirVersion;
    }

    // The columns of the pass's modules, in their order, from the pass's facts. RB1 (PLAN G949 S1-r1b; review-s1r1 Re-check 3; C-379
    // F1): a pass that holds the library module publishes it at its end, since the program pass empties the per-pass tables the
    // publisher reads for the library's nodes; its version is the library's (LibraryVersion: Frozen once frozen), never
    // hirVersion, which PublishHir compares for the program pass's modules. So the library pass, Final in every Bind, leaves a
    // Provisional program pass's modules to PublishHir.
    private void PublishPass()
    {
        if (this.pass.Library is null)
        {
            this.hirVersion = this.storageVersion;
        }

        var publisher = this.hirPublisher ??= new(this);
        for (var i = 0; i < this.pass.Count; i++)
        {
            publisher.Publish(this.pass[i].Syntax, this.pass[i].RootKoto);
        }
    }

    // One walk of the tree through its child slots; each node's position follows from the slot its parent holds it in.
    private sealed partial class HirPublisher(Binding binding) : KotoVisitor
    {
        private Koto? parent;
        private HirOp parentOp;
        private HirPosition position;
        private UseNeed need;
        private bool? rooted; // Whether the parent is rooted at a raw Place (IsRawRooted); null until asked, passed down a rooted step (D-932).

        // Binding's structural completion with its Never evidence, one per body.
        private StructuralCompletion? completion;
        private SyntaxTable? table;
        private RowUses uses; // The record of the uses of the module being published.

        // The jumps a rejected labeled do's subtree holds (Keeps), one walk reused across nodes and passes.
        private TargetWalk? targets;

        // The rule of Copy with the proof at one kept operand (IsKeptCopy), one door reused across operands and passes.
        private TyCtxt.CopyFacts? keptFacts;
        private Koto? kept;

        // The running publish's number, which the FormReads rows it writes carry: advanced by Binding.NextQuery at each Publish.
        private uint publication;

        // The nodes the jump walk visited (TargetWalk), which a scaling check reads; kept across passes.
        internal long TargetWork => this.targets?.Visited ?? 0;

        public override void Visit(Koto node)
        {
            var (parent, parentOp, outer, need, rooted) = (this.parent, this.parentOp, this.position, this.need, this.rooted);
            var position = this.PositionOf(node, parent, parentOp, outer);
            var op = this.OpOf(node, position);
            var parts = this.Parts(node, op, position);
            var claimed = this.uses.Claimed(node); // The takes' claim, which the rows of a kept or an Error node replace.
            if (parentOp == HirOp.Error && position == HirPosition.Evaluated)
            {
                this.uses.FixAdjust(node, new(HirAcquire.None, HirAdaptation.None), default); // A kept operand of an Error (Keeps), used in place.
                // Its Error's form's take of its whole Place, whether the form takes it as an invocation's input (DECISIONS D-986) and whether the read is a Copy.
                var (take, input) = FormReads.Of(binding, node, this.publication);
                var copy = take.Reads && this.IsKeptCopy(node, this.Layers(node, parent, parentOp));
                ref var kept = ref HirTables.PlanFor(node, take != default || input);
                (kept.KeptAdjust, kept.KeptInput, kept.KeptCopy) = (take, input, copy);
            }
            else if (op == HirOp.Error)
            {
                this.Derived(node); // Any other consumer uses it as its derived value (DECISIONS R4-M109).
            }

            if (op == HirOp.Body)
            {
                this.completion?.Clear();
            }

            if (node.SyntaxOwner is { } table)
            {
                ref var hir = ref HirTables.In(table);
                if (hir.Ops is { } ops && hir.Completions is { } completions && hir.Places is { } places && node.SyntaxId < ops.Length)
                {
                    // A failure fact without its causes is a broken HIR contract, such as an Error Binding resolved without rejecting it, which
                    // lacks the facts its Op guarantees (HasFacts); so is an Error with a slot neither typed nor failed, whatever its state
                    // (SlotsStated, PLAN G1073), and a Type holding a split's mark, which is never a node's (BoundTypeKind.Open; G812 ruling 156),
                    // an open atom, which ends at selection (Binding.OpenSlots), or a rested projection, which never outlives its query's
                    // consumers: the one validator of "no published Type holds one" (BoundTypeKind.RestedProjection; TyCtxt.Unrested's four
                    // publishers; the owner's O-690 (a)).
                    var broken = (binding.FailureFact(node, op) && !binding.HasRestingCauses(node)) || (op == HirOp.Error && !binding.SlotsStated(node)) ||
                        HirTables.TypeOf(node) is { ContainsOpen: true } or { ContainsOpenSlot: true } or { ContainsRested: true };

                    ops[node.SyntaxId] = op;
                    completions[node.SyntaxId] = op is HirOp.Unset or HirOp.Syntax or HirOp.Body ? HirCompletion.Unset
                        : (this.completion ??= new(binding, null, static (ref NodeColumns columns) => ref columns.PublishedCompletions)).CanComplete(node) ? HirCompletion.Completes : HirCompletion.Diverges;
                    BoundType? discardedType = null;
                    if (completions[node.SyntaxId] != HirCompletion.Unset)
                    {
                        places[node.SyntaxId] = new(this.KindOf(node, op), this.Layers(node, parent, parentOp));
                        if (places[node.SyntaxId].Kind != HirPlaceKind.Value)
                        {
                            discardedType = this.DiscardRow(node);
                        }
                    }

                    // So is a Place HirPlaceKind does not admit on the node's Op (PlaceAdmitted), read after the node's own write: a plan's write
                    // on a Pattern binding (Bindings) precedes the binding's visit.
                    if (broken || !PlaceAdmitted(op, places[node.SyntaxId].Kind))
                    {
                        HirTables.In(node.SyntaxOwner).Broken!.Add(node);
                    }

                    // Every node a publish reaches gets its discarded Type, null where it is none, so no row keeps an earlier pass's (BU-98).
                    HirTables.PlanFor(node, discardedType is not null).DiscardedType = discardedType;
                    if (node is DiscardKoto discard)
                    {
                        var inPlace = binding.DestroysInPlace(discard); // SPEC 14.2.4: a raw Place's Take destroyed in place (HirTables.DestroysInPlace).
                        HirTables.WriteDestroysInPlace(discard, inPlace);
                    }
                }
            }

            // Every take of the node has written its row: its consumer's, then its container's discard row (DECISIONS BU-8).
            this.need = this.NeedOf(node, parent, parentOp, claimed, need, ref rooted);
            this.rooted = parent is ParenthesizedKoto || (parent is BinaryKoto step && ReferenceEquals(step.Left, node) && !IsRawRoot(step) && binding.IsRootedStep(step)) ? rooted : null;
            this.Fold(node, op);
            this.Owner(node);
            if (parts is not (HirOp.Unset or HirOp.Error) &&
                (parts != HirOp.Syntax || (node is FunctionKoto function && binding.PartsPublished(function) && (position & HirPosition.Replaced) == 0)))
            {
                // The selection by which AdjustChildren uses a user index's inputs, recorded for its ExpansionPlan (SPEC 4.7.1, 8.14), and a
                // selection by case with its decider, read through HirTables.CaseDecider (R7 plan Z23).
                if (node is IndexKoto index)
                {
                    var mode = binding.SelectionMode(index, this.need.Use);
                    HirTables.WriteSelection(index, mode, mode == 2 ? this.need.Decider : null);
                }

                binding.AdjustChildren(node, parts, this.need.Use, ref this.uses);
            }
            else if (parts == HirOp.Error && HirTables.State(node) != BindingState.Unvisited && binding.KindOp(node) is not (HirOp.Unset or HirOp.Syntax) and var form)
            {
                // The takes an Error's form gives its children, of which its kept operands record the whole-Place reads (DECISIONS D-986);
                // an Error Binding never visited (a parser recovery) keeps none, its children's Op being Unset.
                var record = new FormReads(binding, this.publication);
                binding.AdjustChildren(node, form, this.need.Use, ref record);
            }

            (this.parent, this.parentOp, this.position) = (node, parts, parts == op ? position : HirPosition.None);
            node.VisitChildren(this);
            if (node is StructKoto structure && node.SyntaxOwner is { } owner && HirTables.In(owner).Ops is { } written && node.SyntaxId < written.Length)
            {
                written[node.SyntaxId] = LayerOp(structure); // It reads its members' Ops, written now (DECISIONS R7-M364).
            }

            if (node is ForKoto loop && HirTables.Iteration(loop) is { } iteration && op == HirOp.For)
            {
                this.Visit(iteration.Receiver); // The step's receiver, the iterator local the loop declares (SPEC 14.6.2).
                if (HirTables.Symbol(iteration.Subject) is not null)
                {
                    this.Visit(iteration.Subject); // The entry's input, the Subject Place of a Subject borrowed in place (SPEC 15.1.6).
                }
            }

            (this.parent, this.parentOp, this.position, this.need, this.rooted) = (parent, parentOp, outer, need, rooted);
        }

        internal void Publish(SyntaxTable table, Koto root)
        {
            table.EnsureWritable(nameof(HirPublisher)); // The one entry of the publisher's direct column writes.
            ref var hir = ref HirTables.In(table);
            if (hir.Ops?.Length != hir.States.Length)
            {
                (hir.Ops, hir.Completions, hir.Adjusts, hir.Places) = (new HirOp[hir.States.Length], new HirCompletion[hir.States.Length], new HirAdjust[hir.States.Length], new HirPlace[hir.States.Length]);
            }
            else
            {
                Array.Clear(hir.Ops);
                Array.Clear(hir.Completions!);
                Array.Clear(hir.Adjusts!);
                Array.Clear(hir.Places!);
            }

            // A plan row's Adjust is a take of this publish, as the column's is, so a claim (Claimed) reads no earlier pass's row; a kept
            // operand's take, input and Copy by its Error's form (KeptAdjust, KeptInput, KeptCopy) are this publish's too.
            for (var i = 1; i <= hir.PlanCount; i++)
            {
                (hir.Plans[i].Adjust, hir.Plans[i].KeptAdjust, hir.Plans[i].KeptInput, hir.Plans[i].KeptCopy) = (default, default, false, false);
            }

            (hir.Defaults ??= []).Clear();
            (hir.Broken ??= []).Clear();
            (this.table, this.uses, this.publication) = (table, new(binding, table), Binding.NextQuery(this.publication));
            this.completion?.Clear();
            (this.parent, this.position, this.need, this.rooted) = (null, HirPosition.None, default, null);
            this.Visit(root);
        }

        // HirPlaceKind's contract (DECISIONS BU-310): a Place other than a value on a node that designates one (SPEC 3.4.3, 3.5, 4.7.1, 15.1.3),
        // on a group of one, or on a Pattern binding its plan borrows, which is published Syntax (SPEC 15.1.6).
        private static bool PlaceAdmitted(HirOp op, HirPlaceKind kind) => kind is HirPlaceKind.Unset or HirPlaceKind.Value || op switch
        {
            HirOp.Name or HirOp.Field or HirOp.Index or HirOp.Deref => true, // A Place expression.
            HirOp.Call => kind == HirPlaceKind.CallResult, // A subscript's selected call: the referent of the reference it returns.
            HirOp.Group => true, // A parenthesized Place: its operand's.
            HirOp.Syntax => kind is HirPlaceKind.Field or HirPlaceKind.Downcast, // A Pattern binding: an element's Field or a payload's Downcast.
            _ => false,
        };

        // The constant Binding decided that a node's own plan row keeps (Folded): a number literal's value as Binding fits it (SPEC 3.1,
        // 13.5.4), its floating-point Type's bits, else its integer value as its Type's payload (TyCtxt.Normalize, DECISIONS BU-133;
        // a literal its Type does not hold, the operand of a folded wrap conversion or the number under a direct literal's sign, keeps
        // its value modulo 2^N, and a generic literal its value); a fixed-array element's constant index (SPEC 15.1.3, 15.6.2;
        // Binding.ConstantIndex): a ConstIndex Place's position, beside its PlaceShape, and an Index Place's constant, which Place
        // comparison reads; a Tuple element's position (SPEC 3.2), the integer its Field names.
        private void Fold(Koto node, HirOp op)
        {
            if (op == HirOp.Literal && KotoHelper.SignedNumber(node, out var negative) is { } number)
            {
                var value = HirTables.TypeOf(node) is { IsFloatingPoint: true } type ? TryFloatLiteral(number, type, negative, out var bits) ? (Int128)bits : null
                    : number.TryGetIntegerMagnitude(out var magnitude) ? (Int128?)TyCtxt.Normalize(unchecked((Int128)(negative ? 0 - magnitude : magnitude)), HirTables.TypeOf(node)?.Width ?? 0)
                    : null;
                HirTables.PlanFor(node, value is not null).Folded = value;
            }
            else if (node is IndexKoto index && binding.ConstantIndex(index) is >= 0 and var constant)
            {
                HirTables.PlanFor(node, written: true).Folded = constant;
            }
            else if (op == HirOp.Field && node is MemberAccessKoto { Right: NumberLiteralKoto element } && element.TryGetIntegerMagnitude(out var position))
            {
                HirTables.PlanFor(node, written: true).Folded = unchecked((Int128)position);
            }
        }

        // SPEC 22.4.4: the container occurrence of a static's name where its Field has a slot per occurrence (TyCtxt.Instantiates), which a
        // name's own plan row keeps (HirTables.StaticOwner): the Type its selection published, an import's, or the enclosing container's own
        // (DeclaringOccurrence), with its Origins. The name after a qualifier has its access's; an accessor's storage names its Property's
        // Field (SPEC 11.3), the unqualified form.
        private void Owner(Koto node)
        {
            if (node is not (IdentifierNameKoto or MemberAccessKoto))
            {
                return;
            }

            var symbol = HirTables.Symbol(node);
            var field = symbol?.Kind == BindingSymbolKind.Storage ? HirTables.Symbol(symbol.Declaration) : symbol;
            var name = node.Parent is MemberAccessKoto access && ReferenceEquals(access.Right, node) ? access : node;
            var keyed = IsStatic(field) && binding.types.Instantiates(field!);
            HirTables.WriteStaticOwner(node, keyed ? binding.DeclaringOccurrence(name, field!, binding.ConstraintScope(name)) : null);
        }

        // SPEC 14.2.2, 14.2.4 (DECISIONS R4-M145, BU-98): a discarded Place's plan row. A Place in Discard Context is acquired by bare
        // acquisition, its row's Adjust (Discarded), a take that claims as a consumer's does (Claimed; PLAN G426), so a user index whose
        // discarded element is Reborrowed selects indexUniq; the Place a container or an explicit discard takes (Discards, outside
        // any group) holds the value its acquisition supplies, its row's DiscardedType (SuppliedType), which no consumer states. No
        // consumer takes such a Place but the group around it (Grouped's IsGroup) or the explicit discard, so only a Place with no Adjust,
        // a group's operand or a discard's operand is asked for its context, the builder's reach, not every Place. Returns the discarded
        // Type, which Visit writes, null for a Place no container or explicit discard takes.
        private BoundType? DiscardRow(Koto node)
        {
            var unset = HirTables.AdjustOf(node).Acquire == HirAcquire.Unset;
            var grouped = IsGroup(node.Parent);
            if ((unset || grouped) && !IsValueContext(node))
            {
                var discarded = binding.Discarded(node);
                HirTables.PlanFor(node, discarded != default).Adjust = discarded;
            }

            return !grouped && (unset || node.Parent is DiscardKoto) && Discards(node) ? binding.SuppliedType(node) : null;
        }

        // SPEC 3.4.3, 3.5, 4.7.1, 13.5.5, 15.1.3: the Place a node designates, as its Op, Res and Binding's element, follow and call facts
        // give it; a parenthesized Place is its operand's.
        private HirPlaceKind KindOf(Koto node, HirOp op) => op switch
        {
            HirOp.Name => HirTables.ResOf(node) switch
            {
                HirRes.Local or HirRes.Param or HirRes.PreparedParam or HirRes.Capture => HirPlaceKind.Local,
                HirRes.Static => HirPlaceKind.Static,
                HirRes.Field => HirPlaceKind.Field, // An accessor's storage (Binding.StorageProjection): the implicit self's Field, or static storage (MirBuilder.Places).
                _ => HirPlaceKind.Value,
            },
            HirOp.Field => HirPlaceKind.Field,
            HirOp.Deref => binding.PairAdmitted(node) == SemanticsMask.None ? HirPlaceKind.Deref : HirPlaceKind.PairLayer,
            HirOp.Index => binding.IsSlicing(node) ? HirPlaceKind.Value : binding.StaticSelector((IndexKoto)node) < 0 ? HirPlaceKind.Index : HirPlaceKind.ConstIndex,
            HirOp.Call => binding.IsUserIndex(node) ? HirPlaceKind.CallResult : HirPlaceKind.Value,
            HirOp.Group when node is ParenthesizedKoto && KotoHelper.UnwrapParentheses(node) is var inner => this.KindOf(inner, binding.OpOf(inner)),
            _ => HirPlaceKind.Value,
        };

        // The layers a node's consumer follows before it projects or borrows the node (SPEC 3.4.3, 13.5.5): every reference, object
        // handle and pair layer of the receiver of a stored Field, a Tuple element, a sequence's metadata or a built-in element, the pair
        // layers Binding follows at a receiver or Subject down to their terminal target, and the safe value-reference layers of a runtime
        // Type test's operand down to its object handle (SPEC 13.6.4).
        private ushort Layers(Koto node, Koto? parent, HirOp parentOp)
        {
            var projected = (parentOp is HirOp.Field or HirOp.Index || (parentOp == HirOp.PrimitiveOp && parent is MemberAccessKoto)) && ReferenceEquals(Operand(parent), node);
            var type = HirTables.TypeOf(node);
            var terminal = projected ? null
                : parentOp == HirOp.RuntimeTypeTest ? binding.OperandTerminal(node, type!)
                : !TryPairLayer(type, out _, out _) || binding.ImplicitPairAdmitted(node) == SemanticsMask.None ? null : binding.PairTerminalOf(node);
            ushort layers = 0;
            while ((projected || terminal is not null) && !ReferenceEquals(type, terminal) && TyCtxt.Layer(type, out type, out _) != HirPlaceKind.Value)
            {
                layers++;
            }

            return layers;
        }

        // SPEC 3.5.2, 23.1.2: whether the Place that an Error's form reads at a kept operand, below the layers followed there, is of a Copy Type, by the
        // rule and, where premises decide, by those at the operand (PlanRow.KeptCopy): a take that borrows it says nothing of that.
        private bool IsKeptCopy(Koto kept, int layers)
        {
            if (TyCtxt.Below(HirTables.TypeOf(kept), layers) is not { } type)
            {
                return false;
            }

            this.kept = kept;
            this.keptFacts ??= new(binding, x => binding.ProveCopy(x, this.kept!) == ConstraintProof.Proven);
            this.keptFacts.Restart();

            // A question of its own, for the plan alone: it judges nothing, so it publishes nothing (BeginSelectionQuery), and a limit that it reaches is held as a trial's is.
            var query = binding.BeginSelectionQuery();
            binding.candidateTrials++;
            try
            {
                return this.keptFacts.Copy(type);
            }
            finally
            {
                binding.candidateTrials--;
                binding.EndSelectionQuery(query);
            }
        }
    }
}
