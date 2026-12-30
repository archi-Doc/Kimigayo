// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// The Type relation's one walk (SPEC 3.8, 10.7, 15.6.1).
// - Responsibility: whether `actual` is a subtype of `expected`, part by part, and a Function Type by one Callable comparison
//   (FunctionFits), two at an invariant position, one each way (SPEC 3.8, 15.3.5), whose implementation conditions it judges at every
//   nesting when it has a Binding.
// - Inputs: the walk's owner, the Binding whose member made it (always the maker), which decides its outer-Origin fits and Origin
//   argument variances; the query: the premises reader, the Binding and use whose premises and Origins the Origin part reads, and in
//   whose view, with the root's comparison, the root's two sides are formed (ClassForm, R7-C2c2 c2-4b's J3, in the relation's scope:
//   RelationScope, DECISIONS BU-209; none: the relation as written), which Origin bindings
//   count (OriginPart) and the row sink of a reader of a comparison's region conjuncts (CallableInstance.Rows: its root comparisons
//   take it, a nested one inherits its enclosing comparison's; none: such a conjunct is not proven).
// - Outputs: whether the relation holds and, when it does not, its first failure where the walk found it (ComparisonFailure), which the
//   reader that records the failure takes from the walk that decided, with the components down to the failure that ended it
//   and whether it is that part's own shape (ComponentPath); a recording root's walk (FitsTypeAt's, CheckTypeUse's, JudgeCallFit's) also
//   keeps one fact per failing position (comparisonFacts, design-r2 Amendment 1 A2), one RelationPart per part it walks outside every
//   Callable comparison and one RelationPosition per differing Origin position of such a part, in walk order, from which its reader
//   forms its rows without walking again (DECISIONS R7-M234); a relation of shared parts that it meets again adds a part alone
//   (RelationPart.Same). A walk with a row sink appends to it each region conjunct its comparisons left as rows (LeavesBodyRows); the
//   reader that set the sink forms or drops them, so "holds" there is conditional on them.
//   Under a comparison's scope (CallableInstance.Scope) a side the evidence determines (EvidenceProjection) is related as its image, and
//   a pair with a side no evidence decides (HeldPair's held side: an Undecided projection, or a projection rested on a reached limit's
//   record, whose record joins the proof's limit) holds and binds nothing, never Refuted (SPEC 8.2.3 Refuted, 8.3.3 Limits, 23.1.2;
//   O-639 (e) A4-2), and is counted in the held sink (heldPairs), so "holds" there is Unknown for the comparison's readers, which read
//   the sink against their mark; every other pair is judged on its own. Outside every comparison's scope a rested side holds the same
//   way (OE-414), and the root that held one is Unknown: it does not hold, its failure a part's that failed on its own (Held).
// - Invariants: one order of the parts: the outer Origin, the Origin arguments, then the components; within a Callable comparison its
//   inputs, its result, then the implementation's own well-formedness. A Callable comparison stops at its first failure, which is its
//   one fact (SPEC 15.6.1); outside every comparison a recording root's walk goes on past an Origin position's or a Function
//   component's failure, keeping each in position order; a structural failure ends it. The first fact is the walk's failure. An `==`
//   Origin position fits both directions and an invariant Function part runs both comparisons, so no verdict, fit effect or failure
//   kind depends on the side written first (PositionFits). A part arrives in its fit's orientation with the variance composed down to it
//   (ComposeVariance, SPEC 15.3.5); only Oriented turns it into the relation's pair, which the tables' keys and Relate's steps read.
// - Prohibitions: no reader walks a relation again to explain it; a mode that changes what the relation is goes into the query, never
//   into a parameter of one entry.
public sealed partial class Binding
{
    // The facts of the last recording root's walk (FitsTypeAt, CheckTypeUse's walks), one per failing position, which the root clears
    // when it starts (warm 0 B); RecordMismatch reads them when their first is the failure it records.
    private readonly List<ComparisonFailure> comparisonFacts = new();

    // The pair those facts' walk walked, as Intake formed it: published by the first recording walk after the reader that opens
    // the facts clears both, so its parts and facts are parts and facts of this pair (F's C2 ruling 315).
    private (BoundType? Actual, BoundType? Expected) comparisonRoot;

    // What failed where a relation does not hold (SPEC 10.7, 15.6.1); the closed rows of ComparisonFailure.Kind.
    internal enum ComparisonFailureKind : byte
    {
        // The relation holds.
        None,

        // The structural part (SPEC 15.6.1: the only Type mismatch).
        Shape,

        // A plain Origin position, outside every Callable comparison.
        Position,

        // A member's Origin position inside a Callable comparison.
        Origin,

        // The implementation's own well-formedness, its Part-th input's or (Part -1) its result's (the owner's (a)).
        WellFormedness,

        // An Item's declared clause, proven for the comparison's solution (Clause names it).
        Clause,

        // A named function's result premise, proven for its substituted result.
        ResultPremise,

        // The well-formedness of a Type that an implementation's where clause names.
        WhereType,

        // What a function passes on that the implementation sees in its Part-th input, and the requirement does not (SPEC 8.6.3).
        Function,

        // A Constraint of the definition that names one of its call Origins, for the comparison's solution (Constraint holds it): the Constraint's own record.
        Constraint,

        // A member's Origin position whose relation only an inferred or body-local region decides (the judge proves it through the
        // region's sources, or finds it Unrepresentable; SPEC 15.6.5): the located limit until region-inference edges exist, recorded as
        // the plain position's search records it (design-r2 Amendment 1, A1); in a whole-contract comparison (OriginPart.Contract) only
        // an implementation's per-call Origin no bound of which reaches a fixed Origin, even through a representative
        // SolveComparison holds (SPEC 15.3.6), or any condition over a region that ComparedRegionLimit names.
        Limit,
    }

    // SPEC 10.7, 15.6.1, 23.1: the first failure of one walk, where the walk found it: the failing condition (Kind, Part), its ends as
    // written with the comparison that instantiates them, and the members from the nearest Callable comparison (Path, one byte per member,
    // the outermost highest: a parameter n + 1, the result ResultStep; Depth saturates at 8).
    internal readonly record struct ComparisonFailure(
        ComparisonFailureKind Kind, BoundOrigin? Longer, BoundOrigin? Shorter, bool Equality, CallableInstance Instance)
    {
        internal const byte ResultStep = 0xFF;

        // The failure of a site whose expected Type is a description or whose Types differ in their shape.
        internal static readonly ComparisonFailure Shape = new(ComparisonFailureKind.Shape, null, null, false, default);

        internal int Part { get; init; }

        internal ulong Path { get; init; }

        internal byte Depth { get; init; }

        // For Clause, the clause's syntax.
        internal Koto? Clause { get; init; }

        // For Constraint, the clause with its verdict.
        internal System.Runtime.CompilerServices.StrongBox<ReferenceConstraintFailure>? Constraint { get; init; }

        // SPEC 8.3.2 Conjunction, 23.1.2 (OE-418, OE-419): the failing pair, as walked, whose own comparison failed (a part's own shape,
        // its outer Origin, a Function part's arity); none for a description (Shape) or a position. A record's dependence is read at it
        // (RecordTypeMismatch), not over parts that did not fail; Same ignores it.
        internal BoundType? Actual { get; init; }

        internal BoundType? Expected { get; init; }

        // Whether it fails a condition of a whole-contract comparison (SPEC 15.6.1): Proof class, one UnprovenOriginContract_Kd at the value.
        internal bool IsCondition => this.Kind is ComparisonFailureKind.Origin or ComparisonFailureKind.WellFormedness or ComparisonFailureKind.Clause or
            ComparisonFailureKind.ResultPremise or ComparisonFailureKind.WhereType or ComparisonFailureKind.Function;

        // Whether `other` is this failure: the same condition at the same position with the same ends (without the record's boxing Equals).
        internal bool Same(in ComparisonFailure other) => this.Kind == other.Kind && ReferenceEquals(this.Longer, other.Longer) &&
            ReferenceEquals(this.Shorter, other.Shorter) && this.Path == other.Path && this.Depth == other.Depth;

        // The failure as the enclosing comparison sees it: within its member `step`.
        internal ComparisonFailure Within(byte step) => this.Depth == 8 ? this :
            this with { Path = this.Path | ((ulong)step << (8 * this.Depth)), Depth = (byte)(this.Depth + 1) };
    }

    // SPEC 3.8: the components from a walk's root down to its failure, outside Function Types: one byte per component (n + 1), the
    // outermost lowest: a Tuple's element, a constructed Type's argument, an array's element, a layer's target. None (0) where the
    // failure is the root's own; a Function Type's comparison publishes none below it (its members are ComparisonFailure.Path's).
    // The path holds the eight outermost steps (a deeper one is shifted out), and a component beyond the 254th publishes none
    // below it. Shape: the failure is the own shape of the part the steps reach (SameShape: its kind, Semantics, symbol, lengths or
    // arity), not a failure inside it; a path that loses a step loses it (G812 ruling 116).
    internal readonly record struct ComponentPath(ulong Path, bool Shape)
    {
        // A failure at the root's own shape.
        internal static readonly ComponentPath AtShape = new(0, true);

        // The path as the enclosing part sees it: within its component `index`.
        internal ComponentPath Within(int index)
            => index >= 0xFF ? default : new((this.Path << 8) | (uint)(index + 1), this.Shape && (this.Path >> 56) == 0);

        // The path as the part `outer` names sees it: within each of `outer`'s steps, its innermost first.
        internal ComponentPath Within(ComponentPath outer)
        {
            var steps = 0;
            for (var rest = outer.Path; rest != 0; rest >>= 8)
            {
                steps++;
            }

            var path = this;
            for (var k = steps - 1; k >= 0; k--)
            {
                path = path.Within((int)((outer.Path >> (8 * k)) & 0xFF) - 1);
            }

            return path;
        }

        // The part of `type`, a Type whose formation gave the compared shape, that the path names (false: none): its component at
        // each step, as far as formation keeps the components in their positions (a Tuple, a constructed Type, an array, a written
        // layer; not a pair application, whose case decides whether it is a layer). A failure at the shape of a part that formation
        // keeps is that shape's, which no binding changes (G812 ruling 116): the part forms no Type (`member` null).
        internal bool Names(BoundType type, out BoundType? member)
        {
            member = type;
            var path = this.Path;
            for (; path != 0 && KeepsComponents(member); path >>= 8)
            {
                var step = (int)(byte)path;
                if (step == 0 || step > member.Components.Count)
                {
                    member = null;
                    return false;
                }

                member = member.Components[step - 1];
            }

            var shape = path == 0 && this.Shape && KeepsComponents(member);
            var named = shape || !ReferenceEquals(member, type);
            member = shape || !named ? null : member;
            return named;
        }

        private static bool KeepsComponents(BoundType type)
            => type.Kind is BoundTypeKind.Tuple or BoundTypeKind.Constructed or BoundTypeKind.Array or BoundTypeKind.FixedArray or BoundTypeKind.Semantics;
    }

    // SPEC 15.6.1, 23.1.2 (DECISIONS R7-M234): one part of a recording root's walk outside every Callable comparison, as a walk rooted
    // at it would answer it: the pair in the fit's orientation with its variance composed down to it (SPEC 15.3.5), whether the relation
    // holds there, whether a position in it leaves its row although it held (fitLeavesRows), its first failure (a structural one where the
    // walk ended at the pair itself), its facts' range in comparisonFacts, its own positions' range (RelationPosition) and the index after
    // its own parts, and its Type part's index among its parent's (Component, PartsOf numbering; -1 at the root). A part that identity
    // discharges has none. A relation of composite parts the walk entered before in the same invariance is entered once (PLAN G492-a (ii)): a later
    // meeting, in either orientation, is a part of its own pair and variance that names the earlier one (Same, its index + 1), with the
    // earlier's answers and ranges and no parts of its own.
    internal readonly record struct RelationPart(
        BoundType Actual, BoundType Expected, OriginVariance Variance, bool Holds, bool LeavesRows, ComparisonFailure Failure, int FactStart, int FactEnd,
        int PositionStart, int PositionEnd, int End, int Same = 0, int Component = -1);

    // SPEC 15.3.5, 15.6.1 (DECISIONS R7-M234): one differing Origin position of a RelationPart, its outer Origin (Index -1) or its Origin
    // argument Index, as the walk relates it: `Longer` outlives `Shorter`, both ways where Equality (an `==` names the fit's actual side's
    // end first); Condition is the pair slot's Semantics cases at the outer Origin (SlotCondition) and none at an Origin argument. A
    // Function part has none: its Callable comparison is its one fact (SPEC 10.7).
    internal readonly record struct RelationPosition(int Index, BoundOrigin Longer, BoundOrigin Shorter, bool Equality, BorrowPattern Condition);

    // The composite parts a recording root's walk entered, by the relation's pair and invariance
    // (Oriented): the part's index in its RelationPart list. A meeting of the same relation of two interned Types in the same invariance
    // within one walk relates them as the first did, reading the same premises and Origins, so its verdict, resting and facts are the
    // first's (DECISIONS BU-19's table, one query per root walk (Intake); warm 0 B). One bit is the mode: a contravariant pair keys as its
    // swap, and no walk's variance is Unused (a root is Covariant or Invariant, and ComposeVariance gives Unused only below Unused).
    private readonly TypeMemo<(BoundType Sub, BoundType Sup, bool Invariant), int> enteredParts = new();

    // DECISIONS BU-19's table for the relation's walk (its pairwise walks; R7-C2e2 e2-5b 3b3): the composite pairs of two distinct Types
    // the current root walk found holding, of which it compared no Origin (Origin-free ones, any in a walk that compares none,
    // Everywhere, and those without a Callable comparison in a Structural one), by the relation's pair and invariance (as enteredParts),
    // with the Callable comparison it related them under (the visit's further input, TypeMemo's contract), one query per root walk
    // (Intake). A repeat under the same comparison holds as the first did and adds nothing: it fits no Origin and appends no fact or
    // row; a held side's count already grew (heldPairs, read only against an earlier mark) and an open slot's mark is already set
    // (MetOpenSlot); a failing pair is not kept.
    private readonly TypeMemo<(BoundType Sub, BoundType Sup, bool Invariant), CallableInstance> fittingParts = new();

    // SPEC 8.6.3, 8.3.1, 15.3.6 (R7-C2e2 e2-5b, design R2.2 and R2.10 N1; O-639 (e) A4-2): the held sink, the count of sides R9 held
    // (HeldSide, its writer: an Undecided projection, or a rested projection, in a comparison's relations or identification; UnreadLoan: a layer without its Origin): such a
    // pair neither holds nor fails, so a comparison's reader marks the count before its judgments and reads a verdict that may rest on
    // one (`heldPairs != mark`, RestsOnHeld) as Unknown. Only grows.
    private int heldPairs;

    // The pairs the relation's walks related in the latest pass: one per Relate entry, none for a repeat its tables answer (fittingParts,
    // enteredParts).
    private long relationVisits;

    /// <summary>Gets the pairs the relation's walks (RelationWalk) related in the latest pass, one per Relate entry past their tables,
    /// which the scaling checks read.</summary>
    internal long RelationVisitWork => this.relationVisits;

    // Which Origin bindings a relation walk compares: every one (Judged), every one as a whole-contract comparison's Origin part, from the
    // premises alone, so a member that only an inferred or body-local region decides is no limit (Contract, SPEC 15.6.1, 15.3.7: a
    // Callable signature fit or a conversion's contract comparison; DECISIONS BU-93), none outside Function Types (Structural, SPEC
    // 15.6.1), or none at all (Everywhere, SPEC 10.4 step 2, since Origin bindings never rank candidates).
    private enum OriginPart : byte
    {
        Judged,
        Contract,
        Structural,
        Everywhere,
    }

    // One walk of the relation with its query and its result (see the file contract).
    private struct RelationWalk
    {
        private readonly Binding owner;
        private readonly Binding? binding;
        private readonly Koto? use;
        private readonly List<ComparisonFailure>? facts;
        private readonly List<RelationPart>? parts;
        private readonly List<RelationPosition>? positions;
        private readonly int start;
        private uint fitQuery; // the root walk's query of fittingParts (Intake)
        private uint partQuery; // the root walk's query of enteredParts, where it keeps parts (Intake)
        private OriginPart part;
        private ComparisonFailure failure;
        private ComparisonFailure limit; // the first limit of the Callable comparison being walked (PastLimit)
        private bool ended;
        private int comparisons; // the Callable comparisons run so far (RelateOnce)
        private ComponentPath components;
        private bool formed; // whether the root's pair was formed (J3: only the root forms; its parts are parts of formed Types)
        private bool metOpenSlot;
        private bool scoped; // whether the root is a comparison's (CallableInstance.Scope)
        private int heldMark; // the held sink at the intake (Held)
        private BindingScope? view; // the view it forms Types in: the reader's (a candidate's fit), else the use's, read once by BodySide
        private (BoundType Actual, BoundType Expected) root; // the pair formed at the intake, which the walk walked

        internal RelationWalk(Binding owner, Binding? binding, Koto? use, OriginPart part, BindingScope? view = null)
        {
            this.owner = owner;
            this.view = view;
            this.binding = binding;
            this.use = use;
            this.part = part;
        }

        // A recording root's walk: its facts follow `facts`' current end, which the root truncates back once it has read them. It keeps one
        // RelationPart per part outside every Callable comparison, appended to `parts`, and its positions, appended to `positions`, which its
        // reader truncates, so that a relation of shared parts is entered once and leaves its facts once; its query of enteredParts is the
        // walk's (Intake). `part` is the reader's: Judged for the use-site fits (FitsTypeAt, CheckTypeUse), Everywhere for a selected call's
        // fit (JudgeCallFit), whose positions are its rows.
        internal RelationWalk(
            Binding owner, Binding binding, Koto use, List<ComparisonFailure> facts, List<RelationPart> parts, List<RelationPosition> positions, OriginPart part)
            : this(owner, binding, use, part)
        {
            this.facts = facts;
            this.start = facts.Count;
            this.parts = parts;
            this.positions = positions;
        }

        // The first failure of the walk's last false answer.
        internal readonly ComparisonFailure Failure => this.facts is { } kept && kept.Count > this.start ? kept[this.start] : this.failure;

        // The components down to the failure that ended the walk's last false answer (ComponentPath): a failure the walk went on
        // past (a recording root's, outside every Callable comparison) adds no step.
        internal readonly ComponentPath FailedComponents => this.components;

        // PLAN G924 AF-3b v3-A (ArgFlow ruling 151 B-a): whether the walk held a part against an open atom (Binding.OpenSlots), which an
        // identity question reads: such a pair holds for a fit and is identical for none (SPEC 10.8 Unbound slots). A reference-equal
        // pair is discharged before the atom arm, so one atom met by itself never sets it.
        internal readonly bool MetOpenSlot => this.metOpenSlot;

        // SPEC 8.3.3 Limits, 23.1.2 (R9 for every walk, OE-414; DECISIONS R7-M275): whether a root walk outside a comparison's scope held a
        // rested side (HeldPair, the held sink against the intake's mark): its answer is Unknown, so the walk does not hold, and its failure
        // is a part's that failed on its own, or none (RestedFit reads it). Under a scope the comparison's readers read the sink themselves.
        internal readonly bool Held => !this.scoped && this.owner.heldPairs != this.heldMark;

        // The query's row sink, set by the reader that walks (the file contract's Inputs; CallableInstance.Rows); none: not proven.
        internal List<BindingObligation>? Rows { get; init; }

        // The node of its proofs' judgment (QuerySite): its use, else Nested (the context-free relations Fits reads).
        private readonly QuerySite Site => this.use is { } at ? at : QuerySite.Nested;

        // SPEC 3.8: the relation; Never relates only to itself. A Function Type's own syntax binds its per-call inputs (SPEC 8.10).
        // The pair is in its fit's orientation and `variance` is its position's, composed down to it (SPEC 15.3.5): Covariant relates
        // `actual` to `expected`, Contravariant the reverse, Invariant both ways. `instance` is the Callable comparison whose per-call
        // Origins the parts are compared under.
        internal bool Fits(
            BoundType actual, BoundType expected, OriginVariance variance = OriginVariance.Covariant, CallableInstance instance = default)
        {
            if (this.fitQuery == 0)
            {
                // The root's call: the walk's queries (Intake) end with it; a walk is fitted once.
                (actual, expected) = this.Intake(actual, expected, instance);
                (this.scoped, this.heldMark) = (instance.Scope is not null, this.owner.heldPairs);
                try
                {
                    return this.Fits(actual, expected, variance, instance) && !this.Held;
                }
                finally
                {
                    this.owner.fittingParts.End(this.fitQuery);
                    if (this.partQuery != 0)
                    {
                        this.binding!.enteredParts.End(this.partQuery);
                    }
                }
            }

            if (this.parts is not { } parts || instance.Expected is not null || this.Discharged(actual, expected))
            {
                return this.RelateOnce(actual, expected, variance, instance);
            }

            // A relation of composite parts entered before in this invariance answers as it did there (RelationPart.Same), a part of this
            // meeting's own pair and variance; the comparison of a Function part and a root's own inputs are walked where they occur.
            var (sub, sup) = Oriented(actual, expected, variance);
            var key = (sub, sup, variance == OriginVariance.Invariant);
            var once = sub.Components.Count != 0 && sub.Kind is not (BoundTypeKind.Function or BoundTypeKind.FunctionItem);
            if (once && this.binding!.enteredParts.TryGet(key, this.partQuery, out var earlier))
            {
                var first = parts[earlier];
                this.binding.fitLeavesRows |= first.LeavesRows;
                this.failure = first.Holds ? this.failure : first.Failure;
                parts.Add(first with { Actual = actual, Expected = expected, Variance = variance, End = parts.Count + 1, Same = earlier + 1 });
                return first.Holds;
            }

            // A part's mark is its own (FitOrigin sets fitLeavesRows), and the enclosing part's includes it. Its own positions precede its
            // parts' (Relate records them, and their end, while it is the last part entered).
            var entry = parts.Count;
            var factStart = this.facts!.Count;
            var positionStart = this.positions!.Count;
            var outerLeavesRows = this.binding!.fitLeavesRows;
            parts.Add(default(RelationPart) with { PositionEnd = positionStart });
            this.binding.fitLeavesRows = false;
            var holds = this.Relate(actual, expected, variance, instance);
            var failed = holds ? default : this.facts.Count > factStart ? this.facts[factStart] : this.failure;
            parts[entry] = new(
                actual, expected, variance, holds, this.binding.fitLeavesRows, failed, factStart, this.facts.Count, positionStart, parts[entry].PositionEnd, parts.Count);
            if (once)
            {
                this.binding.enteredParts.Set(key, this.partQuery, entry);
            }

            this.binding.fitLeavesRows |= outerLeavesRows;
            return holds;
        }

        // SPEC 10.7, 15.3.7, 15.6.1 (RR-1 c2 design 0.1, 2.1 (W)): a whole-contract comparison rooted at the walk's Function arm, the
        // implementation `contract` against `comparison`'s required signature, as a nested comparison is compared; the root's queries open
        // and end here, its pair formed once in its relation scope as a root's is (Intake, Form; J3), and a held part makes it Unknown (Held).
        internal bool Compare(in ComparedContract contract, in CallableInstance comparison)
        {
            this.fitQuery = this.owner.fittingParts.Begin(this.owner.storageVersion);
            (this.scoped, this.heldMark) = (comparison.Scope is not null, this.owner.heldPairs);
            try
            {
                var (signature, _) = this.Form(contract.Signature, comparison.Expected!, comparison);
                return this.FunctionFits(false, contract with { Signature = signature }, comparison) && !this.Held;
            }
            finally
            {
                this.owner.fittingParts.End(this.fitQuery);
            }
        }

        // The root's pair in its class's form, formed once (Intake's formation), which the walk's reader may read before the root's call
        // (PLAN G2357: JudgeCallFit's Origin gate decides by it whether to walk at all), so no reader forms a pair of its own. A later
        // call returns the formed pair. Opens no query and publishes nothing: the root's call does (Intake). The view is the relation's scope
        // (Binding.RelationScope, DECISIONS BU-209): the root comparison's own, a conformance scope, else the use's; a comparison's use is
        // the Contract's requirement, whose own scope a conformance's pair is not in (SPEC 8.6.3, 8.8.2).
        internal (BoundType Actual, BoundType Expected) Form(BoundType actual, BoundType expected, in CallableInstance comparison)
        {
            if (this.formed)
            {
                return this.root;
            }

            this.formed = true;
            this.root = (actual, expected);
            if (this.binding is { } judge && this.use is { } at && (actual.HasAbstractPart || expected.HasAbstractPart))
            {
                // The judge decides its domain (R7-C3, C-b: SPEC 8.2.3's abstract Types) before it reads the use's scope, once for the
                // pair (F's C2 ruling 317 (4)).
                var view = this.view ?? judge.RelationScope(at, comparison)!;
                this.root = (judge.ClassForm(actual, view, out _), judge.ClassForm(expected, view, out _));
            }

            return this.root;
        }

        // SPEC 15.3.5 (N1): a pair in its fit's orientation as the relation relates it at a position of `variance`, `Sub` to `Sup`: a
        // contravariant position reverses it, and reversing again restores the fit's orientation.
        private static (T Sub, T Sup) Oriented<T>(T actual, T expected, OriginVariance variance)
            => variance == OriginVariance.Contravariant ? (expected, actual) : (actual, expected);

        // SPEC 8.2.3, 8.3.3 Limits (C2's one re-forming, BodyForm; OE-414): a side outside every comparison's scope as the use's body reads
        // it, for HeldPair alone: no evidence query forms a projection there, so a projection the body's view rests on a reached limit's
        // record is its rested form, which HeldPair holds; any other side is related as it is.
        private BoundType BodySide(BoundType side)
        {
            if (side.Kind != BoundTypeKind.AssociatedProjection || this.binding is not { } judge || this.use is not { } at)
            {
                return side;
            }

            this.view ??= judge.ConstraintScope(at);
            return judge.BodyForm(side, this.view);
        }

        // DECISIONS BU-19 (fittingParts): a composite pair of two distinct Types this walk found holding under `instance`, comparing no Origin
        // of them, holds again without a visit; any other pair is related. A Structural walk compares one only in a Callable comparison.
        private bool RelateOnce(BoundType actual, BoundType expected, OriginVariance variance, in CallableInstance instance)
        {
            var (sub, sup) = Oriented(actual, expected, variance);
            var key = (sub, sup, variance == OriginVariance.Invariant);
            var free = this.part == OriginPart.Everywhere || (!sub.CarriesAnyOrigin && !sup.CarriesAnyOrigin);
            var once = (free || this.part == OriginPart.Structural) && sub.Components.Count != 0 && !this.Discharged(sub, sup);
            if (once && this.owner.fittingParts.TryGet(key, this.fitQuery, out var under) && under.Same(instance))
            {
                return true;
            }

            var compared = this.comparisons;
            var holds = this.Relate(actual, expected, variance, instance);
            if (once && holds && (free || this.comparisons == compared))
            {
                this.owner.fittingParts.Set(key, this.fitQuery, instance);
            }

            return holds;
        }

        // The parts of the relation no Origin binding decides: Kind, Semantics, Symbol, Closure context, lengths and arity; an inferred
        // length (`[_ of T]`) admits any, and a length holding an atom (Binding.OpenSlots) holds against any length, which the walk publishes
        // (MetOpenSlot) when the rest of the shape holds.
        private bool SameShape(BoundType actual, BoundType expected)
        {
            var inferredLength = expected.Kind == BoundTypeKind.FixedArray && expected.Length < 0;
            var openLength = actual.LengthExpression is { ContainsOpenSlot: true } || expected.LengthExpression is { ContainsOpenSlot: true };
            var same = actual.Kind == expected.Kind && actual.Semantics == expected.Semantics && ReferenceEquals(actual.Symbol, expected.Symbol) &&
                this.owner.types.SameContext(actual, expected) && actual.LengthArguments.AsSpan().SequenceEqual(expected.LengthArguments) &&
                (inferredLength || openLength || (actual.Length == expected.Length && ReferenceEquals(actual.LengthExpression, expected.LengthExpression))) &&
                actual.Components.Count == expected.Components.Count && actual.OriginArguments.Count == expected.OriginArguments.Count;
            this.metOpenSlot |= same && openLength && !ReferenceEquals(actual.LengthExpression, expected.LengthExpression);
            return same;
        }

        // R7-C2c2 c2-4b (design R4.12b, J3), F's C2 ruling 315: the relation's one intake, the one formation of the root's pair: at a use,
        // its two sides in their class's form in the relation's view (SPEC 8.2.3: all Type checking in the scope treats identical Types as one
        // Type), the Completion unthreaded (ClassForm's contract; R7-C3: the judge decides its domain); nested parts are parts of formed
        // Types. Without a use (SameStructuralPart, IsSubtype) the walk reads no premise and compares as written. The first recording walk
        // after its reader opened the facts publishes the root pair with them (comparisonRoot), so no reader of the parts or facts forms a
        // pair of its own.
        private (BoundType Actual, BoundType Expected) Intake(BoundType actual, BoundType expected, in CallableInstance comparison)
        {
            this.fitQuery = this.owner.fittingParts.Begin(this.owner.storageVersion);
            this.partQuery = this.parts is null ? 0 : this.binding!.enteredParts.Begin(this.binding.storageVersion);
            this.Form(actual, expected, comparison);
            if (this.facts is not null && this.owner.comparisonRoot.Actual is null)
            {
                this.owner.comparisonRoot = this.root;
            }

            return this.root;
        }

        // The relation of a pair in its fit's orientation: its head orients it once, every asymmetric step reads `sub` and `sup`, and
        // each component goes on in the fit's orientation with its variance composed (ComposeVariance).
        private bool Relate(BoundType actual, BoundType expected, OriginVariance variance, in CallableInstance instance)
        {
            this.owner.relationVisits++;
            var (sub, sup) = Oriented(actual, expected, variance);
            var invariant = variance == OriginVariance.Invariant;
            if (this.Discharged(sub, sup) || sub.Kind == BoundTypeKind.Open || sup.Kind == BoundTypeKind.Open)
            {
                return true; // DECISIONS BU-240 (rule W): a position a split binding decides holds without a record, judged case by case.
            }

            if (IsOpenAtom(sub) || IsOpenAtom(sup))
            {
                this.metOpenSlot = true; // Binding.OpenSlots: an atom holds against any part and binds nothing.
                return true;
            }

            var (heldSub, heldSup) = instance.Scope is null ? (this.BodySide(sub), this.BodySide(sup)) : (sub, sup);
            this.owner.HeldPair(heldSub, heldSup, instance, this.Site, out var subImage, out var supImage, out var held);
            if (held)
            {
                return true; // A side no evidence decides (HeldSide): the pair holds and binds nothing; a limit's record joins the proof's limit.
            }

            if (subImage is not null || supImage is not null)
            {
                // A determined side is its image, related in the fit's orientation.
                var (actualImage, expectedImage) = Oriented(subImage ?? sub, supImage ?? sup, variance);
                return this.Relate(actualImage, expectedImage, variance, instance);
            }

            if (sub.Kind == BoundTypeKind.Primitive || sup.Kind == BoundTypeKind.Primitive || !this.SameShape(sub, sup))
            {
                _ = this.End(instance, actual, expected);
                this.components = ComponentPath.AtShape; // The failure is this part's own shape.
                return false;
            }

            var structural = this.part is OriginPart.Structural or OriginPart.Everywhere;
            var (outer, longer, shorter) = this.owner.FitOuterOrigins(sub, sup, this.use, this.Site, instance);
            if (outer == OuterOriginFit.Mismatch && !this.owner.UnreadLoan(instance))
            {
                return this.End(instance, actual, expected);
            }

            // A recording root's walk keeps the part's own differing Origin positions outside every Callable comparison, as it relates
            // them (RelationPosition), whatever Origin bindings it compares (an Everywhere walk's are its reader's rows); a Function part
            // has none.
            var positions = instance.Expected is null && sub.Kind != BoundTypeKind.Function ? this.positions : null;
            var condition = outer == OuterOriginFit.Relation && (!structural || positions is not null) ? SlotCondition(sub, this.binding, this.use, instance) ??
                throw new InvalidOperationException($"A related slot that no admitted case has at `{this.use}` (InternalInvariant; FitOuterOrigins relates only an active slot).") : BorrowPattern.None;
            if (outer == OuterOriginFit.Relation)
            {
                positions?.Add(new(-1, longer, shorter, invariant, condition));
            }

            var holds = true;
            if (outer == OuterOriginFit.Relation && !structural && !this.PositionFits(longer, shorter, invariant, instance, condition, out var outerFailed))
            {
                holds = false;
                if (!this.Keep(outerFailed, instance))
                {
                    return false;
                }
            }

            var (subParts, supParts) = (this.owner.PartsOf(sub), this.owner.PartsOf(sup));
            for (var i = this.owner.OriginsRest(sub, sup, this.Site) ? subParts.Origins.Count : 0; i < subParts.Origins.Count; i++)
            {
                var a = subParts.Origins[i];
                var b = supParts.Origins[i];
                if (ReferenceEquals(a, b) || (structural && positions is null))
                {
                    continue;
                }

                var argument = this.owner.OriginArgumentVariance(sub, i);
                var both = invariant || argument is OriginVariance.Invariant or OriginVariance.Unused;
                var (x, y) = argument == OriginVariance.Contravariant && !both ? (b, a) : (a, b);
                if (positions is not null)
                {
                    var (fitLonger, fitShorter) = both ? Oriented(x, y, variance) : (x, y);
                    positions.Add(new(i, fitLonger, fitShorter, both, BorrowPattern.None));
                }

                if (!structural && !this.PositionFits(x, y, both, instance, BorrowPattern.None, out var failed))
                {
                    holds = false;
                    if (!this.Keep(failed, instance))
                    {
                        return false;
                    }
                }
            }

            if (positions is not null)
            {
                this.parts![^1] = this.parts[^1] with { PositionEnd = positions.Count };
            }

            if (sub.Kind == BoundTypeKind.Function && sub.Components.Count == 2)
            {
                // A Function component is one comparison: its first failure is one fact of the walk that reached it. At an invariant
                // position the two Function Types relate both ways (SPEC 3.8, 15.3.5): a Callable comparison is oriented (it instantiates
                // only the implementation's per-call inputs and judges only its well-formedness, SPEC 10.7), so each side is the
                // implementation of one comparison, whose members relate `==`. The second runs whatever the first answers, unless the first
                // ended at the shape, which the second shares (an inferred length, the one asymmetric shape, exists only in an initializer
                // expectation's FixedArray chain, ArrayInference.cs); the failure is the first's unless only the second's is no limit, so
                // neither the verdict nor the failure's kind depends on the side written first. A comparison that fails keeps none of the
                // region conjuncts it left as rows: its failure is its one fact (SPEC 15.6.1, 23.1.2); one that holds keeps them for the
                // reader, also when another part of the walk fails.
                // Each comparison opens its own required side, at one level of the chain.
                var enclosing = instance.Enclosing;
                var comparison = this.Comparison(sup, enclosing, instance, InComparison(instance) ? instance.Rows : this.Rows);
                var rows = comparison.Rows?.Count ?? 0;
                var fits = this.FunctionFits(invariant, new(sub), comparison);
                if (invariant && !ReferenceEquals(sub, sup) && !this.ended)
                {
                    var first = this.failure;
                    var exchanged = this.FunctionFits(invariant, new(sup), this.Comparison(sub, enclosing, instance, comparison.Rows));
                    this.failure = fits || (!exchanged && first.Kind == ComparisonFailureKind.Limit && this.failure.Kind != ComparisonFailureKind.Limit) ? this.failure : first;
                    fits &= exchanged;
                }

                if (fits)
                {
                    return holds;
                }

                comparison.Rows?.RemoveRange(rows, comparison.Rows.Count - rows);
                if (!this.ended && this.PastLimit(this.failure, instance))
                {
                    return holds;
                }

                _ = !this.ended && this.Keep(this.failure, instance);
                this.components = default;
                return false;
            }

            var (actualParts, expectedParts) = Oriented(subParts, supParts, variance);
            for (var i = 0; i < actualParts.Types.Count; i++)
            {
                // SPEC 15.3.5: a part's variance is PartVariance's, the canonical table, read in this walk's relation context (`use`,
                // `instance`), composed with this position's; an Open mark's parts are never walked (Relate stops on it) (B's rulings
                // (m), (z15)).
                var position = ComposeVariance(variance, this.owner.PartVariance(sub, i, this.binding, this.use, instance));
                if (position != OriginVariance.Invariant && this.part != OriginPart.Everywhere && KeepsQuantification(sub, i) &&
                    !this.owner.OneButForFreeOrigins(subParts.Types[i], supParts.Types[i], this.owner.RelationScope(this.use, instance) ?? this.owner.ModuleScope(sub.Symbol!.Declaration)))
                {
                    // SPEC 15.3.5, Virtual slots: an argument that has to keep its per-call Origins is compared as an invariant one where it is not
                    // shown to, so its Function Types' two comparisons name what differs. A reader without a use (a join's sources, an equality's
                    // operands) asks where no premise stands, the module's scope: the two Types' own parts show it.
                    position = OriginVariance.Invariant;
                }

                var child = this.parts?.Count ?? 0;
                var fits = this.Fits(actualParts.Types[i], expectedParts.Types[i], position, instance: instance);
                if (this.parts is { } kept && kept.Count > child)
                {
                    kept[child] = kept[child] with { Component = i }; // The part Fits entered for this component (RelationPart.Component).
                }

                if (!fits && instance.Scope is { } scope && (this.owner.HeldSide(sub, false, scope) || this.owner.HeldSide(sup, false, scope)))
                {
                    (fits, this.failure, this.components) = (true, default, default); // SPEC 8.2.3, 8.3.3 Limits: they differ in Origins alone, and what each names is not known.
                }

                if (!fits)
                {
                    holds = false;
                    if (!this.Goes(instance))
                    {
                        this.components = this.components.Within(i);
                        return false;
                    }
                }
            }

            return holds;
        }

        // Whether identity decides the relation of two parts: always, except in a whole-contract comparison (Contract), where a part that
        // carries an Origin may hold a Function Type whose Callable comparison has its own condition, the implementation's own
        // well-formedness at the use (the owner's (a); DECISIONS BU-93), which no identity discharges.
        private readonly bool Discharged(BoundType actual, BoundType expected)
            => ReferenceEquals(actual, expected) && (this.part != OriginPart.Contract || !actual.CarriesOrigin);

        // SPEC 3.8, 15.3.5: one Origin position, `longer` outlives `shorter`, both ways where `equality`: each direction is fitted whatever
        // the other answers, so neither the verdict, the fits' effects nor the failure depends on the end named first; and the walk's one
        // classification of its failure: a member's inside a Callable comparison, a plain position outside every one. A member's is the
        // located limit (SPEC 15.6.5) where the relation judge, in the conjunct's case, refutes no failed direction and leaves none Unknown
        // from the premises alone (each holds, or is Unrepresentable, only through an inferred or body-local region), except in a whole-contract comparison
        // (Contract), which no region decides but a `let` region the comparison reads as the region (ComparedRegionLimit, O-400 (b),
        // symmetric for `==`). A direction that held by leaving a row (LeavesBodyRows) counts as failed there: the failed comparison drops its rows
        // (its one fact), so the judge decides it as it decides a failed one. The failure names the failed direction's longer end first
        // where one direction fails, as an obligation's record does (JudgeOriginObligation).
        private bool PositionFits(
            BoundOrigin longer, BoundOrigin shorter, bool equality, in CallableInstance instance, BorrowPattern condition, out ComparisonFailure failure)
        {
            var rows = instance.Rows?.Count ?? 0;
            var forward = this.OriginFits(longer, shorter, instance, condition);
            var forwardRows = instance.Rows?.Count ?? 0;
            var backward = !equality || this.OriginFits(shorter, longer, instance, condition);
            var kind = forward && backward ? ComparisonFailureKind.None
                : instance.Expected is null ? ComparisonFailureKind.Position : ComparisonFailureKind.Origin;
            forward &= forwardRows == rows;
            backward &= (instance.Rows?.Count ?? 0) == forwardRows;
            if (kind == ComparisonFailureKind.Origin && this.binding is { } judge && this.use is { } at)
            {
                var regional = this.part != OriginPart.Contract && (forward || Regional(judge, longer, shorter, at, condition, instance)) &&
                    (backward || Regional(judge, shorter, longer, at, condition, instance));
                kind = regional || judge.ComparedRegionLimit(longer, shorter, equality, at, instance, condition) ? ComparisonFailureKind.Limit : kind;
            }

            if (kind == ComparisonFailureKind.None && instance.Supplies)
            {
                this.binding!.PublishSupply(longer, shorter, equality, this.use!, instance, condition);
            }

            failure = new(kind, forward ? shorter : longer, forward ? longer : shorter, equality, instance);
            return kind == ComparisonFailureKind.None || this.PastLimit(failure, instance);

            static bool Regional(Binding judge, BoundOrigin longer, BoundOrigin shorter, Koto at, BorrowPattern condition, in CallableInstance instance)
                => judge.JudgeOriginRelation(longer, shorter, at, judge.formingBody, condition, instance.LiteralAlone) is not (OriginJudgment.Refuted or OriginJudgment.Unknown or OriginJudgment.Undecided);
        }

        // SPEC 8.3.3 Limits (a conjunct Unknown on its own decides beside one that rests on a limit), 23.1.2: a Callable comparison is the
        // conjunction of its conditions, so in a Constraint's proof (CallableInstance.Proof) a limit ends none. The walk keeps the comparison's
        // first and goes on, and the comparison fails with it only where no other condition fails (FunctionFits).
        private bool PastLimit(in ComparisonFailure failure, in CallableInstance instance)
        {
            if (failure.Kind != ComparisonFailureKind.Limit || !instance.Proof)
            {
                return false;
            }

            this.limit = this.limit.Kind == ComparisonFailureKind.None ? failure : this.limit;
            return true;
        }

        private bool Fail(in ComparisonFailure failure)
        {
            this.failure = failure;
            this.components = default;
            return false;
        }

        // Whether a recording root's walk goes on past a failure at `instance`'s level: outside every Callable comparison, unless a
        // structural failure ended it.
        private readonly bool Goes(in CallableInstance instance) => this.facts is not null && instance.Expected is null && !this.ended;

        // A failure at a position: outside every comparison a recording root keeps it and goes on (true); otherwise it is the
        // comparison's failure (false).
        private bool Keep(in ComparisonFailure failure, in CallableInstance instance)
        {
            this.failure = failure;
            this.components = default;
            if (!this.Goes(instance))
            {
                return false;
            }

            this.facts!.Add(failure);
            return true;
        }

        // A structural failure: the walk's last fact, and it ends the walk at the last part entered (inside a Callable comparison, the
        // comparison's part), whose failure it is, at its failing pair.
        private bool End(in CallableInstance instance, BoundType actual, BoundType expected)
        {
            _ = this.Keep(ComparisonFailure.Shape with { Actual = actual, Expected = expected }, instance);
            this.ended = true;
            return false;
        }

        private readonly bool OriginFits(BoundOrigin a, BoundOrigin b, in CallableInstance instance, BorrowPattern condition = default)
            => this.binding is null ? OriginOutlives(a, b)
                : instance.Expected is not null ? this.binding.ComparedFit(a, b, this.use!, instance, condition, null) : this.binding.FitOrigin(a, b, this.use!, instance, condition);

        // The comparison with `required`, opened (OpenedSignature; as written where the walk compares no Origins), nested in the comparisons
        // `outer` names and judged for the requirement of `around`, the instance it is met in, whose literal it carries (CallableInstance.Literal),
        // its region conjuncts taken by `rows` (CallableInstance.Rows).
        private readonly CallableInstance Comparison(BoundType required, ComparisonPremises? outer, in CallableInstance around, List<BindingObligation>? rows)
            => new(this.part == OriginPart.Everywhere ? required : this.owner.OpenedSignature(required, outer), required.Binder, outer) { Requirement = around.Requirement, Literal = around.Literal, Rows = rows, Supplies = around.Rows is not null ? around.Supplies : this.binding?.Supplies(required, rows, null) == true };

        // SPEC 10.7, 15.3.7: an implementation fits a required signature when its inputs accept the required inputs and its result fits
        // the required result. Each input the implementation binds per call is instantiated at the required input in the same position,
        // per call or fixed: the implementation is compared as that image (Image); every other input is compared as written, contravariantly. Inside a Function
        // Type only `Everywhere` treats Origin bindings as equal, and `Contract` stays a whole-contract comparison. Under the owner's (a),
        // the implementation's own well-formedness, its inputs' and result's, is one of its conditions, proven from the required
        // signatures' own well-formedness (the instance's premises) and the premises at the use, and a definition's contract owes its
        // declared clauses and result premises too (Binding.Owe), a failure classed as every failed condition of a comparison is
        // (ComparedRegionLimit), in a Constraint's proof the first that is no limit, else the first (PastLimit); without a Binding no
        // premise is visible. `contract` is the implementation (ComparedContract): a nested
        // comparison's Function Type, or a root comparison's signature under the solution its reader solved (Compare).
        private bool FunctionFits(bool invariant, in ComparedContract contract, in CallableInstance comparison)
        {
            this.comparisons++;
            var instance = comparison with { Proof = this.part == OriginPart.Contract && comparison.Rows is null };
            var (implementation, expected) = (contract.Signature, instance.Expected!);
            var (implementationInputs, expectedInputs) = (implementation.Components[0], expected.Components[0]);
            if (!ReferenceEquals(implementationInputs, expectedInputs) &&
                (implementationInputs.Kind != expectedInputs.Kind || implementationInputs.Components.Count != expectedInputs.Components.Count))
            {
                return this.Fail(ComparisonFailure.Shape with { Actual = this.Image(implementation, expected), Expected = expected });
            }

            // The implementation under the comparison's solution (RR-1 c2 design 2.2 step 2): with a Binding, wherever the walk compares
            // Origins, its solve (ContractRelations.Solved), at every depth as at a root; else the positional proposals, P := R (Image).
            var unsolved = default(ComparisonFailure);
            var actual = this.binding is { } judge && this.part != OriginPart.Everywhere
                ? judge.Solved(implementation, instance, this.use!, this.Site, out unsolved) : this.Image(implementation, expected);
            if (actual is null)
            {
                return this.Fail(unsolved);
            }

            var (outer, outerLimit) = (this.part, this.limit);
            var everywhere = outer == OriginPart.Everywhere;
            this.part = outer is OriginPart.Everywhere or OriginPart.Contract ? outer : OriginPart.Judged;
            this.limit = default;
            var fits = this.MembersFit(invariant, actual, instance);
            var limit = this.limit;
            (this.part, this.limit) = (outer, outerLimit);
            if (!fits || this.binding is null || everywhere)
            {
                return fits; // Without a Binding or an Origin part no condition is a limit.
            }

            var owed = this.binding.Owe(contract, actual, instance, this.use!);
            if (owed.Kind is ComparisonFailureKind.None or ComparisonFailureKind.Limit && limit.Kind != ComparisonFailureKind.None)
            {
                owed = limit;
            }

            return owed.Kind == ComparisonFailureKind.None || this.Fail(owed);
        }

        // The members in the comparison's orientation: each input at a contravariant position and the result at a covariant one, both
        // `==` where the Function part is invariant (SPEC 15.3.5).
        private bool MembersFit(bool invariant, BoundType actual, in CallableInstance instance)
        {
            var expected = instance.Expected!;
            var actualInputs = actual.Components[0];
            var expectedInputs = expected.Components[0];
            var (inputs, result) = invariant ? (OriginVariance.Invariant, OriginVariance.Invariant) : (OriginVariance.Contravariant, OriginVariance.Covariant);
            for (var i = 0; !this.Discharged(actualInputs, expectedInputs) && i < actualInputs.Components.Count; i++)
            {
                if (!this.Fits(actualInputs.Components[i], expectedInputs.Components[i], inputs, instance))
                {
                    return this.Fail(this.failure.Within((byte)(i + 1)));
                }
            }

            return this.Fits(actual.Components[1], expected.Components[1], result, instance) ||
                this.Fail(this.failure.Within(ComparisonFailure.ResultStep));
        }

        // SPEC 10.7, 15.3.4: the implementation's image under the comparison's positional solution: each input's own per-call Origin, the
        // outer Origin its syntax declares at a borrow or a pair layer, replaced by the required input's outer Origin at the same position,
        // everywhere the signature names it (SubstituteSignature; a nested signature of the same syntax keeps its own). Without such an
        // Origin the implementation is its own image.
        private readonly BoundType Image(BoundType implementation, BoundType required)
        {
            var (inputs, requiredInputs) = (implementation.Components[0].Components, required.Components[0].Components);
            var count = Math.Min(inputs.Count, requiredInputs.Count);
            var first = 0;
            while (first < count && !Imaged(first))
            {
                first++;
            }

            if (first == count)
            {
                return implementation;
            }

            var images = this.owner.originScratch.Rent(inputs.Count);
            Array.Clear(images, 0, inputs.Count);
            try
            {
                for (var i = first; i < count; i++)
                {
                    if (Imaged(i))
                    {
                        images[i] = requiredInputs[i].Origin!;
                    }
                }

                return this.owner.SubstituteSignature(implementation, implementation.Binder!, new(images.AsSpan(0, inputs.Count), null, null));
            }
            finally
            {
                this.owner.originScratch.Return(images, clearArray: true);
            }

            // Whether input `i`'s outer Origin is the implementation's own per-call Origin at that position, and the required input has one.
            bool Imaged(int i)
                => inputs[i].Origin is { Kind: OriginKind.Input, Occurrence: null } own && ReferenceEquals(own.Binder, implementation.Binder) && own.Slot == i &&
                    requiredInputs[i].Origin is not null;
        }
    }
}
