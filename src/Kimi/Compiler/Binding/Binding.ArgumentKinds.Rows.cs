// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// Position rows (SPEC 10.5.1, 14.9.2 step 2, 15.6.4 step 3; DECISIONS BU-94, BU-99, BU-104; the Position Rows proposal §4): what each
// position of a call's argument is to its call, one row per position.
// - Responsibility: the one representation of a position's contribution (F1, R4-M164): a root row per argument of each candidate, the
//   argument's own position, and the child rows of an argument, the positions of its composition (ChildPositions, AddChildPosition),
//   composed once per candidate at its first solve (RetainChildRows, the probe's state) and retained, which every later solve of the
//   candidate (CollectPositionPremises) and its selected call's judgment (JudgePositionRows) read, each leaf at its own sub-Type; both
//   readers stay here until PLAN G3325 (a). Its evidence leaves (IsEvidenceLeaf) are read by a value
//   call's solve (SolveValueCallOrigins, PLAN G504), an erasure pair's only where it is its place's one part (IsOnePart, PLAN G537); the
//   variables its rows name, by CollectPositionNames (J2, PLAN G936), and whether a candidate has a position without evidence at all
//   (HasWaitingPosition, the same rows).
// - Inputs: the arguments, the candidate's parameter patterns, solution and contributions (SlotSolution.Contribute);
//   the position composition (Binding.ArgumentKinds.Positions.cs) and each part's contribution (OwnContribution) for child rows.
// - Outputs: PositionRow; SlotSolution.Rows, the candidate's root rows, a slice of CallEvaluation.Rows (rowScratch); childRows, the
//   retained child rows, each candidate's slice (SlotSolution.ChildSlice: start and count, count -1 until composed); positionRows, a
//   judgment's reading of one argument's rows with their Types.
// - Invariants: a row's Pattern is the parameter's Type at its position as the callee writes it (a value call's, as formed); a retained
//   row holds only structure (Argument, Parent relative to its slice, Index under its parent, Part), Pattern and Contribution, and a
//   reading derives Types: a solve instantiates Pattern under its own solution, the judgment top-down from the operation's Type by Index. Rows are in pre-order with a
//   row's children right after it (IsLeaf), grouped by argument; a slice is written once, by its candidate's first solve, and a re-run
//   or the judgment composes nothing; a part's failure is read at the reading (rule W, SPEC 23.1.2). The composition reads
//   patterns alone, so it is the same whatever its slots hold: a join's sources stand at the join's own pattern, a slot's included,
//   while a literal at a pattern without its shape, a slot's (R1), has no child rows, since its solution's parts are its contributor's
//   (the premise visits stop there likewise where no evidence is supplied). The selected call's reading fails Internal where a child's
//   Type is not derivable. Root rows have the
//   stride and lifetime of the call's candidate evaluation (a construction's, a fixed construction's re-check's and a property update's
//   rows their own), and rowScratch buffers are returned cleared; an evaluation's child rows are removed from childRows when it ends.
// - Prohibitions: no fit or evidence here, and no solve beyond handing each leaf's premise to it (CollectInputPremises,
//   DiscoverPremiseOrigins); no composition after a candidate's first solve, and no bound read from a completed part's Type; the
//   composition stays the positions' (Binding.ArgumentKinds.Positions.cs).
public sealed partial class Binding
{
    private readonly ScratchBuffers<PositionRow> rowScratch = new();
    private readonly List<PositionRow> positionRows = new();
    private readonly List<PositionRow> childRows = new();
    private readonly HashSet<(BoundType Written, BoundType Type, BoundType Own, OriginVariance Variance)> projectionsMet = new(); // CollectProjections' walk, per argument.

    // A position of a call's argument: Argument, the call argument's index; Parent, the index in its slice of the enclosing position's
    // row, -1 for a root row and for a child of one (Rows[Argument]); Index, the child position's index under its parent (a Tuple or
    // array element's, a join's results 0); Part, the position's part (the argument for a root row; a Tuple or array element or a join's
    // result part for a child row); Pattern, the parameter's Type there as the callee writes it, a payload's declared Type included,
    // which a reader maps to the call (FrameType, CallBound); a value call's is its formed Type, beside which its judgment reads the
    // written one (WrittenItemPart); a child row's its parent's sub-pattern; Type, the reading's instantiation of
    // Pattern (null in a retained child row and where the substitution fails: no bound); Contribution, what the position contributes to
    // its call: Evidence where the position has a Type of its own (a typed part, an independently typed join), else Signature.
    private readonly record struct PositionRow(int Argument, int Parent, int Index, ArgumentPart Part, BoundType? Pattern, BoundType? Type, Contribution Contribution);

    // A construction's or a re-check's own slice, unset (R3).
    private static Span<int> ResetSlice(int[] slice)
    {
        slice[0] = 0;
        slice[1] = -1;
        return slice.AsSpan(0, 2);
    }

    // CollectPositionNames' index of `origin`, or -1 for no variable of the candidate: an Origin parameter or per-call input of the callee, CallSlotCount + its slot, an
    // input after the Origin parameters, then an Origin of the constructed Type, by its declaration or as the call opens it (DeclaringSlotRegion).
    private static int OriginNameIndex(in SlotSolution solution, BoundOrigin origin)
        => IsOwnVariable(origin, solution.Binder) ? CallSlotCount(solution.Binder) + (origin.Kind == OriginKind.Input ? CallOriginCount(solution.Binder) : 0) + origin.Slot
            : !solution.Constructor ? -1
            : IsOwnVariable(origin, solution.SlotOwner) ? OriginNameCount(solution.Binder) - DeclaringSlotCount(solution.Binder) + origin.Slot
            : IsDeclaringSlot(origin) && ReferenceEquals(origin.Binder, solution.Call) ? OriginNameCount(solution.Binder) - DeclaringSlotCount(solution.Binder) + DeclaringSlotKey - origin.Slot : -1;

    // The width of a set over those indices.
    private static int OriginNameCount(Koto binder) => CallSlotCount(binder) + CallOriginCount(binder) + InputOriginCount(binder) + DeclaringSlotCount(binder);

    // How many Origins the Type that the constructor `binder` constructs declares; none of any other callee's is a variable of its solve (OriginInference.SolvesDeclaringSlot).
    private static int DeclaringSlotCount(Koto binder) => binder is FunctionKoto { IsConstructor: true } ? CallOriginCount(CallSlotOwner(binder)) : 0;

    // Whether retained row `j` of a slice ending at `end` has no child row: the next row is not its child (pre-order).
    private bool IsLeaf(int sliceStart, int j, int end)
        => j + 1 >= end || this.childRows[j + 1].Parent != j - sliceStart;

    // Whether retained row `j` of a group ending at `end` is an evidence position, a leaf with a Type of its own (R4', DECISIONS BU-104):
    // the one reading of an evidence leaf, for a value call's solve (SolveValueCallOrigins).
    private bool IsEvidenceLeaf(in SlotSolution solution, int j, int end)
        => this.IsLeaf(solution.ChildSlice[0], j, end) && this.childRows[j].Contribution == Contribution.Evidence;

    // SPEC 4.3.1 Places, 10.5.1 ¶2 (PLAN G537): whether retained row `j` of the group [start, end) is the one part at its place, and each
    // row enclosing it at its own: no other row under its parent stands there (ShapeChildren: a join's results and an array's elements
    // stand at one place), so its own Type is the place's meet. A second reading of who shares a place beside the named call's
    // EvidencePlaces (both from ShapeChildren): removed when the rows publish the shared-place fact (PLAN G537's rest).
    private bool IsOnePart(in SlotSolution solution, int j, int start, int end)
    {
        var (parent, index) = (this.childRows[j].Parent, this.childRows[j].Index);
        var one = ShapeChildren(Core(parent < 0 ? solution.Rows[this.childRows[j].Argument].Part : this.childRows[solution.ChildSlice[0] + parent].Part).Node!) == 1;
        for (var k = start; k < end; k++)
        {
            if (k != j && this.childRows[k].Parent == parent && (one || this.childRows[k].Index == index))
            {
                return false;
            }
        }

        return parent < 0 || this.IsOnePart(solution, solution.ChildSlice[0] + parent, start, end);
    }

    // The retained rows of `argument` in the candidate's slice, [start, end); empty when the argument's root has no child rows.
    private void ChildGroup(in SlotSolution solution, int argument, out int start, out int end)
    {
        start = end = 0;
        if (solution.ChildSlice.IsEmpty)
        {
            return; // A property update's rows: typed parts, no child positions.
        }

        var sliceEnd = solution.ChildSlice[0] + Math.Max(0, solution.ChildSlice[1]);
        start = solution.ChildSlice[0];
        while (start < sliceEnd && this.childRows[start].Argument < argument)
        {
            start++;
        }

        end = start;
        while (end < sliceEnd && this.childRows[end].Argument == argument)
        {
            end++;
        }
    }

    // R3 (DECISIONS BU-104): the candidate's child rows, composed once at its first solve, where the probe's facts (a waiting join, its
    // flattened nested joins, each part's recorded kind) are live, and retained in childRows for every later reading.
    private void RetainChildRows(ref SlotSolution solution)
    {
        if (solution.ChildSlice.IsEmpty || solution.ChildSlice[1] >= 0)
        {
            return;
        }

        for (var i = 0; i < solution.Rows.Length; i++)
        {
            this.RetainArgumentRows(ref solution, i);
        }
    }

    // Appends argument `argument`'s child rows to the solution's slice, after those of the arguments before it; a value call composes
    // each argument this way once its part is prepared and before it is completed (BindValueCall).
    private void RetainArgumentRows(ref SlotSolution solution, int argument)
    {
        if (solution.ChildSlice[1] < 0)
        {
            solution.ChildSlice[0] = this.childRows.Count;
            solution.ChildSlice[1] = 0;
        }

        if (solution.Rows[argument] is { Pattern: { } pattern } root)
        {
            this.ComposePositionRows(solution.ChildSlice[0], argument, -1, root.Part, pattern);
        }

        solution.ChildSlice[1] = this.childRows.Count - solution.ChildSlice[0];
    }

    // R2 (SPEC 15.6.4 step 3, 15.3.6; DECISIONS BU-99, BU-104; PLAN G1115): every well-formedness premise of each instantiated input
    // bounds the candidate's solve: each leaf row of its arguments and the receiver, at its own sub-Type under this solve's solution,
    // walked at its pattern, once the slots are solved, so a slot's solution that replaced an argument's Origin bounds the per-call Origin
    // of the layer above it (15.3.6: the meet of all upper bounds); its selected call requires those its argument's own Type does not
    // satisfy (JudgeSelectedCall, JudgePositionRows). The first Signature row begins the solve's inference, and its callee Origins
    // become variables (DiscoverPremiseOrigins).
    private void CollectPositionPremises(ref SlotSolution solution)
    {
        for (var i = 0; i < solution.Rows.Length; i++)
        {
            solution.Rows[i] = solution.Rows[i] with { Type = solution.Rows[i].Pattern is { } written ? solution.FrameType(written) : null };
            this.ChildGroup(solution, i, out var start, out var end);
            if (start == end)
            {
                this.CollectLeafPremises(ref solution, solution.Rows[i]);
                continue;
            }

            for (var j = start; j < end; j++)
            {
                if (this.IsLeaf(solution.ChildSlice[0], j, end) && this.childRows[j] is { Pattern: { } pattern } row)
                {
                    this.CollectLeafPremises(ref solution, row with { Type = solution.FrameType(pattern) });
                }
            }
        }

        var symbol = solution.Binder is FunctionKoto binder ? HirTables.Symbol(binder) : null;
        if (symbol is { ReceiverIndex: >= 0 and var index } &&
            solution.Receiver is { } receiver &&
            this.ParameterOf(solution.Signature, index) is { } receiverPattern)
        {
            var receiverType = solution.FrameType(receiverPattern);
            this.CollectLeafPremises(ref solution, new(-1, -1, 0, receiver, receiverPattern, receiverType, Contribution.Evidence));
        }
    }

    // J2 (SPEC 15.3.6, 10.8): whether what the position of `row`, one without evidence, gives its Type slots is still to come: its part's bound is no
    // binding the solve holds (below).
    private bool Waits(in PositionRow row, in SlotSolution solution)
        => this.Waits(row.Part, row.Pattern!, this.KindOf(row.Part) != PartKind.Aggregate ? null : solution.Frame.IsSet ? solution.FrameType(row.Pattern!) : row.Pattern);

    // A part at `pattern`, an aggregate's solved to `type`, has given its bound once its own Type is the binding (OwnTypeAt), as a completed one's is, but for a
    // nested call's (WasDeferred). A literal that a slot took whole gave it its Type so (BindWholes): its parts answer, each at its place there that has an Origin;
    // one with a place of another shape, which lends the literal's temporary (SPEC 10.2 row 2), waits.
    private bool Waits(in ArgumentPart part, BoundType pattern, BoundType? type)
    {
        var deferred = this.WasDeferred(part);
        if (deferred || this.KindOf(part) != PartKind.Aggregate || type is null)
        {
            return deferred || this.OwnTypeAt(Core(part), pattern) is null;
        }

        var (start, waits) = (this.OpenPosition(part), false);
        for (var i = this.ChildPositions(start, start + 1) - 1; !waits && i >= 0; i--)
        {
            var child = this.positionParts.Count;
            var place = this.AddChildPosition(start, start + 1, i, type);
            waits = place is null;
            for (var j = child; !waits && place!.CarriesOrigin && j < this.positionParts.Count; j++)
            {
                waits = this.Waits(this.positionParts[j], place, place);
            }

            this.ClosePosition(child);
        }

        this.ClosePosition(start);
        return waits;
    }

    // J2 (PLAN G936, G1127 R2): whether the candidate has a position without evidence, of the rows CollectPositionNames reads: a
    // Signature root without child rows or a Signature leaf row (BU-104 R4: a root with child rows is read through them), so a join
    // argument whose sources wait (an Evidence root over Signature leaves) has one. SlotSolution.Waited's gate: a candidate without one
    // opens nothing.
    private bool HasWaitingPosition(in SlotSolution solution)
    {
        for (var i = 0; i < solution.Rows.Length; i++)
        {
            this.ChildGroup(solution, i, out var start, out var end);
            if (start == end && solution.Rows[i] is { Pattern: not null, Contribution: Contribution.Signature })
            {
                return true;
            }

            for (var j = start; j < end; j++)
            {
                if (this.IsLeaf(solution.ChildSlice[0], j, end) && this.childRows[j] is { Pattern: not null, Contribution: Contribution.Signature })
                {
                    return true;
                }
            }
        }

        return false;
    }

    // J2 (SPEC 10.5.1, 10.8, 15.3.6, 15.3.7; the owner's O-358 (a), O-362 (a); PLAN G936, G942): the callee variables that the
    // candidate's positions without evidence name, a Type slot g at index g, an Origin parameter k at CallSlotCount + k and a per-call
    // input i at CallSlotCount + CallOriginCount + i (SPEC 15.3.4: both are abstract Origins of the callee, the call's fresh regions), in
    // one walk of the retained rows: a Signature leaf row, or a Signature root without child rows, names every variable it holds into
    // `waiting`, but a Type slot that stands only where its fit bounds the slot from below, as in a function's parameter (AddNames) (a pair layer's outer Origin only where the call binds the pair to a borrow: PLAN G2905). `blocked` is O-368 (a)'s set,
    // narrowed to J2's variables (G944). A variable in `waiting` and not in `blocked` (WaitedNames) is one that a bound the solve does not
    // see in every case bounds as well as those it holds, which the candidate opens as a region of the call (SlotSolution.OpenWaited).
    // A Type slot is so only by a position that waits (Waits), and in a later solve once an earlier one opened it (KeepsSlot), so that every solve of the call opens
    // the same slots: a part completed at the slot's regions names them, and its bound is recorded on them. What bounds it already is no fact of the rows: an Origin
    // parameter's or an input's polarity in the solve decides (`Openable`; PLAN G441), and the bounds of each Origin inside a Type slot do (PlaceSlotVariables; PLAN G3966).
    private void CollectPositionNames(in SlotSolution solution, ref SlotSet waiting, ref SlotSet blocked)
    {
        var slots = this.RentSlotSet(OriginNameCount(solution.Binder));
        for (var i = 0; i < solution.Rows.Length; i++)
        {
            this.ChildGroup(solution, i, out var start, out var end);
            for (var j = start == end ? start - 1 : start; j < end; j++)
            {
                var row = start == end ? solution.Rows[i] : this.childRows[j];
                if (row is { Pattern: { } pattern, Contribution: Contribution.Signature } && (start == end || this.IsLeaf(solution.ChildSlice[0], j, end)))
                {
                    this.AddNames(pattern, 1, solution, ref waiting);
                    if (this.Waits(row, solution))
                    {
                        this.AddNames(pattern, 1, solution, ref slots);
                    }
                }
            }
        }

        for (var g = CallSlotCount(solution.Binder) - 1; g >= 0; g--)
        {
            if (waiting.Contains(g) && !slots.Contains(g) && (solution.FirstSolve || !this.KeepsSlot(solution.KeptInference(), g)))
            {
                waiting.Remove(g);
            }
        }

        this.ReturnSlotSet(slots);

        // O-368 (a): a variable that a Constraint of the callee reads and a position without evidence names (J2's) is judged by its proof
        // from premises (SPEC 8.3, 10.1 step 5), which reads no bound its region takes after selection, so it keeps the evidence's binding
        // (`T is Owned`, `F is Callable<() -> T>`). The Constraints are the lists step five proves for the candidate (CandidateClauses): its
        // own and, at a constructor, what its owner Type's formation judges of its clauses (RolePart): no conformance that the Type states.
        this.AddClauseNames(solution, ref blocked);
        for (var x = OriginNameCount(solution.Binder) - 1; x >= 0; x--)
        {
            if (!waiting.Contains(x))
            {
                blocked.Remove(x);
            }
        }
    }

    // The callee variables that its Constraints name, its own and, at a constructor, what its owner Type's formation judges of its clauses (CandidateClauses, RolePart), into `names`.
    private void AddClauseNames(in SlotSolution solution, ref SlotSet names)
    {
        for (var list = 0; list < 2; list++)
        {
            var clauses = CandidateClauses(solution.Binder, solution.SlotOwner, list);
            for (var c = 0; clauses is not null && c < clauses.Count; c++)
            {
                if (clauses[c] is IsKoto clause && HirTables.Constraint(clause) is { } stated && (list == 0 ? stated : this.RolePart(clause, stated, RoleColumn.Formed)) is { } constraint)
                {
                    this.AddConstraintNames(constraint, solution, ref names);
                }
            }
        }
    }

    // Whether an earlier solve of the call opened an Origin inside its Type slot `slot` (OriginInference.OpensRegion).
    private bool KeepsSlot(OriginInference inference, int slot)
    {
        foreach (var region in inference.OpensRegion)
        {
            if (this.StandsFor(region) is { Occurrence: null } place && place.Key == slot)
            {
                return true;
            }
        }

        return false;
    }

    // The callee variables a Constraint's Types name (its subject, its required Type, its operands'), all into `blocked`. It is proven
    // as declared, from premises (SPEC 8.3, 10.1 step 5), so its Types are read without the call's frame: a pair layer names its outer
    // Origin whatever the call binds. Its Contract reference is not read (PLAN G1834, the Front's open issue).
    private void AddConstraintNames(BoundConstraint? constraint, in SlotSolution solution, ref SlotSet blocked)
    {
        if (constraint is null)
        {
            return;
        }

        foreach (var type in (ReadOnlySpan<BoundType?>)[constraint.Subject, constraint.RequiredType])
        {
            if (type is not null)
            {
                this.AddNames(type, 0, solution with { Frame = default }, ref blocked);
            }
        }

        this.AddConstraintNames(constraint.Left, solution, ref blocked);
        this.AddConstraintNames(constraint.Right, solution, ref blocked);
    }

    // The callee variables that `type`, a position of `polarity`, names, into `names` (CollectPositionNames' indices): every Origin variable, whose polarity its reader
    // asks, and each Type slot that a binding there would bound from above ("each binding places it at the polarity of its position", SPEC 10.8), so none that a function's
    // parameter alone names. One query of visitedParts per call, its solution and set fixed, so each distinct part is visited once per polarity (DECISIONS BU-19, BU-63; PLAN G140 U3).
    private void AddNames(BoundType type, int polarity, in SlotSolution solution, ref SlotSet names)
    {
        var query = this.visitedParts.Begin(this.storageVersion);
        try
        {
            this.AddNames(type, polarity, solution, ref names, query);
        }
        finally
        {
            this.visitedParts.End(query);
        }
    }

    private void AddNames(BoundType type, int polarity, in SlotSolution solution, ref SlotSet names, uint query)
    {
        if (polarity >= 0 && OwnSlot(type, solution.SlotOwner) is >= 0 and var slot)
        {
            names.Add(slot);
        }

        var parts = this.PartsOf(type);
        if (type.CarriesOrigin)
        {
            // SPEC 8.1.2: a pair layer's outer Origin stands only where its binder is a borrow, so it is read off the layer that the frame
            // forms; a value call has no frame, since its callee's Types are formed already, and a Constraint none (AddConstraintNames).
            this.AddOriginNames(type.Origin is not null && solution.Frame.IsSet && solution.FrameType(type) is { } layer ? layer.Origin : type.Origin, solution, ref names);
            for (var i = 0; i < parts.Origins.Count; i++)
            {
                this.AddOriginNames(parts.Origins[i], solution, ref names);
            }
        }

        for (var i = 0; i < parts.Types.Count; i++)
        {
            var at = this.ComponentPolarity(type, i, polarity, default);
            if (this.FirstVisit(parts.Types[i], query, (byte)(1 << (at + 1))))
            {
                this.AddNames(parts.Types[i], at, solution, ref names, query);
            }
        }
    }

    // The callee's own variables (IsOwnVariable) that `origin` names (a meet's operands included), at OriginNameIndex.
    private void AddOriginNames(BoundOrigin? origin, in SlotSolution solution, ref SlotSet names)
    {
        if (origin is null)
        {
            return;
        }

        if (OriginNameIndex(solution, origin) is >= 0 and var index)
        {
            names.Add(index);
        }

        for (var i = 0; i < origin.Operands.Count; i++)
        {
            this.AddOriginNames(origin.Operands[i], solution, ref names);
        }
    }

    private void CollectLeafPremises(ref SlotSolution solution, in PositionRow row)
    {
        if (row is not { Pattern: { StoresOrigin: true } pattern, Type: { } type })
        {
            return;
        }

        BoundType? own = null;
        if (row.Contribution == Contribution.Evidence)
        {
            if (this.FailureOf(Core(row.Part)) != BindingRequirement.None)
            {
                return; // A failed position (rule W, SPEC 23.1.2) supplies no evidence, as at the judge (RequireInputPremises).
            }

            own = BoundTypeOf(Core(row.Part));
        }

        if (pattern.NamesAssociatedProjection)
        {
            this.CollectProjections(pattern, solution.CalleeImage(pattern), own, row.Part, ref solution, solution.Scope);
        }

        var inference = solution.OriginInference;
        if (row.Contribution == Contribution.Signature)
        {
            inference = solution.BeginInference();
            this.DiscoverPremiseOrigins(inference, type);
        }
        else if (inference is null)
        {
            return; // An Evidence position that carries an Origin has begun the inference (InferFrom).
        }

        this.CollectInputPremises(pattern, type, own, inference, solution.Call, solution.Pairs, null);
    }

    // SPEC 15.3.6, 15.3.5 Projections (PLAN G4100): what `actual`, an argument's Type or, for a `result`, the expected one, gives the Origins that `written` names in an application of an
    // associated Type, read where the callee's slots have their Types (`type`; null where one has none yet, which gives nothing). What the application is at every Origin, by the binding that a known subject selects or by what a Contract
    // says (IdentityClasses.Equivalent), takes the evidence at its own positions and variances: `P.Part{s}` read as `Num{s}`. Elsewhere it fits only by a premise:
    // `P.Part{s}` takes a `ref{a}/i32` as `P.Part{a}`, so `s == a`. The stated applications (NextApplication) are asked with the other side's Type as it stands first, and only where none takes that
    // as 10.2 hands it over; where several fit, this fit gives nothing, and the other bounds decide.
    // `source` is the argument part that stands at the place itself, which has there what 10.2 hands over (HandedAt); null below it, where a part of its Type stands as it is, and for a result.
    // `actual` is null for a part without a Type of its own: it is asked by what it gives there (FitsStated), and below the place by the parts that it holds (ChildPart).
    private void CollectProjections(BoundType written, BoundType? type, BoundType? actual, ArgumentPart? source, ref SlotSolution solution, BindingScope scope, bool result = false)
    {
        if (!written.NamesAssociatedProjection || type is null)
        {
            return;
        }

        var classes = HasTypeIdentity(scope) ? this.ClassesOf(scope, out _) : null;
        this.projectionsMet.Clear();
        Part(written, type, actual, source, result ? OriginVariance.Contravariant : OriginVariance.Covariant, ref solution); // A result is the side that fits.

        void Part(BoundType written, BoundType type, BoundType? own, ArgumentPart? source, OriginVariance variance, ref SlotSolution solution)
        {
            if (!written.NamesAssociatedProjection || (own is not null && !this.projectionsMet.Add((written, type, own, variance))))
            {
                return; // Types are DAGs: a pair that several parts share is read once, by what is written there: the Type that an application is asks for the parts that it holds itself.
            }

            if (written.Kind == BoundTypeKind.AssociatedProjection)
            {
                if ((type.Kind != BoundTypeKind.AssociatedProjection ? type : classes?.Equivalent(type)) is { } form)
                {
                    var given = own is not null && source is { } part ? this.HandedAt(part, own, form, scope) : own;
                    if (given is not null && new RelationWalk(this, this, solution.Call, OriginPart.Everywhere).Fits(given, form, variance))
                    {
                        this.CollectOnce(form, given, solution.BeginInference(), solution.Call, ComposePolarity(result ? -1 : 1, variance), result);
                    }

                    Part(form, form, own, source, variance, ref solution); // The parts of it that a premise alone states.
                    return;
                }

                var (only, taken) = (default(BoundType), 0);
                for (var step = 0; taken == 0 && step < (source is null ? 1 : 2); step++)
                {
                    for (var at = 0; taken < 2 && classes?.NextApplication(type, ref at) is { } stated;)
                    {
                        if (step == 0 && own is not null ? new RelationWalk(this, this, solution.Call, OriginPart.Judged).Fits(own, stated, variance)
                            : this.FitsStated(source!.Value, this.CallableContractType(stated, scope), scope, solution.Call, adapts: step > 0))
                        {
                            only = ++taken == 1 ? stated : null;
                        }
                    }
                }

                if (only is not null)
                {
                    this.CollectOnce(type, only, solution.BeginInference(), solution.Call, result: result);
                }
            }

            if (own is null)
            {
                for (var i = 0; written.Kind != BoundTypeKind.AssociatedProjection && this.ChildPart(source!.Value, i, written, scope, out var held) is { } inner && this.ChildPart(source.Value, i, type, scope, out _) is { } there; i++)
                {
                    Part(inner, there, BoundTypeOf(Core(held)), held, variance, ref solution);
                }

                return;
            }

            own = source is { } whole ? this.HandedAt(whole, own, type, scope) : own;
            var (writtenParts, parts, ownParts) = (this.PartsOf(written).Types, this.PartsOf(type).Types, this.PartsOf(own).Types);
            for (var i = 0; type.Kind == own.Kind && i < Math.Min(Math.Min(writtenParts.Count, parts.Count), ownParts.Count); i++)
            {
                Part(writtenParts[i], parts[i], ownParts[i], null, ComposeVariance(variance, this.PartVariance(type, i, this, solution.Call, default)), ref solution);
            }
        }
    }

    // SPEC 10.2, 15.3.6 (PLAN G4268): the Type that a part of Type `own` has at a place of Type `type`, as the common adaptation hands it there; its own where that forms none. Nothing is recorded.
    private BoundType HandedAt(in ArgumentPart part, BoundType own, BoundType type, BindingScope scope)
    {
        var enclosing = this.acquisitionFailure;
        var adapts = this.AdaptInput(Core(part), FixedPattern.Open(type), own, scope, null, null, out var adapted, out _, out _, recordPair: false, deferAcquisition: true);
        this.acquisitionFailure = enclosing;
        return adapts ? adapted : own;
    }

    // SPEC 15.3.6 Applications (PLAN G4268): whether `part` fits `type`, what a premise says of an application, by its Origins, as it stands or as 10.2 hands it over there (`adapts`): by its own Type or, where it awaits its call, by that of the result
    // that its own resolution there gives (CheckedAt, in the scope of its use); without one, by the parts that it holds (ChildPart). What else these need, a literal's own fit and a callable that is
    // erased there (SPEC 7.7.4) among it, is judged with the call.
    private bool FitsStated(in ArgumentPart part, BoundType type, BindingScope scope, Koto use, bool adapts)
    {
        var core = Core(part);
        if (this.PartFailed(core))
        {
            return false; // Rule W (SPEC 23.1.2): it supplies no evidence.
        }

        var own = BoundTypeOf(core);
        if (own is null && this.AwaitedKind(core) is { } kind and (PartKind.Call or PartKind.Case))
        {
            var verdict = this.CheckedAt(core.Node!, kind, type, scope);
            own = verdict.Result;
            if (own is null && verdict.OwnsResult != true)
            {
                return false; // It does not stand there, or nothing says what it is; a Case construction is what it holds.
            }
        }

        if (own is not null)
        {
            return (adapts && this.ErasureSignatureFits(own, type, use, scope)) || new RelationWalk(this, this, use, OriginPart.Judged).Fits(adapts ? this.HandedAt(part, own, type, scope) : own, type);
        }

        var fits = true;
        for (var i = 0; fits && this.ChildPart(part, i, type, scope, out var held) is { } child; i++)
        {
            fits = this.FitsStated(held, child, scope, use, adapts);
        }

        return fits;
    }

    // The part `i` that an argument without a Type of its own holds, a literal's or a Case's payload, with its place in `type`; null past the last and where `type` has none.
    private BoundType? ChildPart(in ArgumentPart part, int i, BoundType type, BindingScope scope, out ArgumentPart held)
    {
        held = part;
        type = this.ExpectedTypeOf(type);
        switch (Core(part).Node)
        {
            case { } literal when LiteralPartCount(literal) is >= 0 and var count:
                if (i >= count)
                {
                    return null;
                }

                held = LiteralPart(literal, i, out var child);
                return ExpectedChild(literal, child, type);
            case InvocationKoto { Method: { } method } call when i < PartCount(call) && this.ConstructionAt(KotoHelper.UnwrapParentheses(method), type, scope)?.Case.EnumCase is { } selected &&
                ReferenceEquals(selected.Owner, type.Symbol) && i < selected.Payload.Length:
                held = PartAt(call, i);
                return WrittenType(selected.Payload[i]) is { } declared ? this.KeptType(declared, type) : null;
            default:
                return null;
        }
    }

    // C3 (G216 (a) U2.2 U2; SPEC 10.5.1, 15.6.4 step 3; DECISIONS R4-M164, BU-99, BU-104): an argument `at` is judged by its positions'
    // rows, the candidate's retained composition read top-down from its root row at the Type `root.Type` of the operation: each leaf at
    // its own sub-Type by what it contributes, and the argument's own position by its root row when it has no child rows (`[]`, a
    // completed waiting part). No aggregate of the leaves is formed. Every record is at the argument (S1; the sites are U4's). A failed
    // part is a wildcard (rule W, SPEC 23.1.2). A child whose Type is not derivable fails the argument once, after the rows before it.
    // `solved` is the call's solve, whose published Marked fact a leaf's premises read (RequireInputPremises); `pairs` is the binding of the
    // callee that writes root.Pattern, off which each child's sub-pattern is read as its Type is: none below a slot, whose solution is the call's.
    private void JudgePositionRows(Koto at, in PositionRow root, in SlotSolution solution, in CallSubstitution pairs, OriginInference? solved)
    {
        if (this.PartFailed(KotoHelper.UnwrapParentheses(at)))
        {
            return;
        }

        this.ChildGroup(solution, root.Argument, out var start, out var end);
        if (start == end)
        {
            this.JudgeLeafPosition(at, root, solution, pairs, solved);
            return;
        }

        var sliceStart = solution.ChildSlice[0];
        var first = this.positionRows.Count;
        var derived = true;
        for (var j = start; derived && j < end; j++)
        {
            var row = this.childRows[j];
            var parent = row.Parent < 0 ? root : this.positionRows[first + (row.Parent - (start - sliceStart))];
            var node = Core(parent.Part).Node!;
            var type = ExpectedChild(node, row.Index, parent.Type);
            this.positionRows.Add(row with { Pattern = ExpectedChild(node, row.Index, parent.Pattern), Type = type });
            derived = type is not null;
        }

        for (var j = start; j < end && first + (j - start) < this.positionRows.Count; j++)
        {
            if (this.IsLeaf(sliceStart, j, end) && this.positionRows[first + (j - start)] is { Type: not null } leaf)
            {
                this.JudgeLeafPosition(at, leaf, solution, pairs, solved);
            }
        }

        this.positionRows.RemoveRange(first, this.positionRows.Count - first);
        if (!derived)
        {
            this.Record(at, BindingRequirement.Internal, []);
        }
    }

    // The rows of the child positions of `part`, whose position's pattern is `pattern`, appended to childRows (Parent `parent`, relative to
    // the slice at `sliceStart`), each at its own sub-pattern (ExpectedChild): a join's sources at the join's, a slot's included, a
    // literal's parts where the pattern writes the literal's shape; none elsewhere (R1).
    private void ComposePositionRows(int sliceStart, int argument, int parent, in ArgumentPart part, BoundType pattern)
    {
        var start = this.OpenPosition(part);
        var core = Core(part);
        var count = this.ChildPositions(start, start + 1);
        for (var i = 0; i < count; i++)
        {
            var child = this.positionParts.Count;
            if (this.AddChildPosition(start, start + 1, i, pattern) is { } element)
            {
                if (child == this.positionParts.Count && LiteralPartCount(core.Node!) > 0)
                {
                    // A part of Type Never is no part of its place (AddResultPart), but the call proves its position (OwnContribution, DECISIONS
                    // R7-M599).
                    this.childRows.Add(new(argument, parent, i, LiteralPart(core.Node!, i, out _), element, null, Contribution.Signature));
                }

                for (int j = child, end = this.positionParts.Count; j < end; j++)
                {
                    var node = this.positionParts[j].Node!;
                    if (!this.PartFailed(KotoHelper.UnwrapParentheses(node)))
                    {
                        this.childRows.Add(new(argument, parent, i, node, element, null, this.OwnContribution(node)));
                        this.ComposePositionRows(sliceStart, argument, this.childRows.Count - 1 - sliceStart, node, element);
                    }
                }
            }

            this.ClosePosition(child);
        }

        this.ClosePosition(start);
    }

    // A leaf position's well-formedness at its parameter Type (SPEC 15.6.4 step 3), by its part's own Type (OwnContribution): a typed
    // part only where its fit replaced an Origin; any other part, and an aggregate whose positions no part fills (`[]`), at every
    // position (RequireInputPremises), its pairs under the call's binding (`pairs`). A part that failed after the composition,
    // in its completion, is a wildcard (rule W).
    private void JudgeLeafPosition(Koto at, in PositionRow row, in SlotSolution solution, in CallSubstitution pairs, OriginInference? solved)
    {
        var core = Core(row.Part);
        var own = this.OwnContribution(core);
        if (!this.PartFailed(core) && (own == Contribution.Signature || BoundTypeOf(core) is not null))
        {
            this.RequireInputPremises(at, row.Pattern, pairs, row.Type!, own == Contribution.Evidence ? BoundTypeOf(core) : null, own, solution.Binder, solved, solution.Call);
        }
    }
}
