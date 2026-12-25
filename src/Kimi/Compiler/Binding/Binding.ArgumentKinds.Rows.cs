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
//   or the judgment composes nothing; a part's failure is read at the reading (rule W, SPEC 23.1.2). A position whose pattern is not
//   shaped like its Type, a slot's (R1), has no child rows, since its solution's parts are its contributor's (the premise visits stop
//   there likewise where no evidence is supplied). A candidate's composition may stop early on a trial whose literal shape does not
//   fit, which the fit rejects; the selected call's reading fails Internal where a child's Type is not derivable. Root rows have the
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

    // CollectPositionNames' index of `origin`, an Origin parameter or per-call input of the callee `binder`: CallSlotCount + its slot, an
    // input after the Origin parameters.
    private static int OriginNameIndex(Koto binder, BoundOrigin origin)
        => CallSlotCount(binder) + (origin.Kind == OriginKind.Input ? CallOriginCount(binder) : 0) + origin.Slot;

    // The width of a set over those indices.
    private static int OriginNameCount(Koto binder) => CallSlotCount(binder) + CallOriginCount(binder) + InputOriginCount(binder);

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

        if (solution.Rows[argument] is { Pattern: { } pattern, Type: { } type } root)
        {
            _ = this.ComposePositionRows(solution.ChildSlice[0], argument, -1, root.Part, pattern, type); // A trial's mismatch: the fit's.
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
        this.RetainChildRows(ref solution);
        for (var i = 0; i < solution.Rows.Length; i++)
        {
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
    // candidate's positions name, a Type slot g at index g, an Origin parameter k at CallSlotCount + k and a per-call input i at
    // CallSlotCount + CallOriginCount + i (SPEC 15.3.4: both are abstract Origins of the callee, the call's fresh regions), by what each
    // position contributes, in one walk of the retained rows: a position without evidence (a Signature leaf row, or a Signature root
    // without child rows) names into `waiting` each variable that its check gives an upper bound or an equality, at a covariant or an invariant
    // position (SPEC 10.8; at a contravariant one it gives a lower bound, which no such candidate reads, 15.3.6: PLAN G379), but none at an input that a function reference
    // takes freely (TakesFreely), and a pair layer's outer Origin only where the call binds the pair to a borrow (PLAN G2905); an evidence position (an Evidence leaf row, an
    // Evidence root without child rows, the receiver) names into `covariant` a Type slot where the bound it gives is an upper bound (SPEC 15.3.6's direction;
    // SlotComponentPolarity, a Function Type's interior as the solve composes it), and none
    // elsewhere: BindsCovariantly, the slot's polarity gate, holds vacuously where no binding was made. An Origin parameter or input needs
    // no such name: its polarity in the solve decides (`Openable`), and what bounds it there, evidence, a premise or a clause, is an
    // upper bound beside the waiting part's (PLAN G441). `blocked` is O-368 (a)'s set,
    // narrowed to J2's variables (those a position without evidence names; G944). A variable in `waiting` and not in `blocked`, a Type
    // slot in `covariant` too (WaitedNames, the one opening
    // rule), is one that a bound the solve does not see in every case bounds as well as those it holds, which the candidate opens as a
    // region of the call (SlotSolution.OpenWaited). The expected result (SlotSolution.ExpectedResult) is an evidence position, walked at
    // the reversed polarity, the one the solve discovers for it and `Openable` reads (SPEC 15.3.6: a result reverses the bound; PLAN
    // G1862).
    private void CollectPositionNames(in SlotSolution solution, ref SlotSet waiting, ref SlotSet covariant, ref SlotSet blocked)
    {
        for (var i = 0; i < solution.Rows.Length; i++)
        {
            this.ChildGroup(solution, i, out var start, out var end);
            if (start == end && solution.Rows[i] is { Pattern: { } pattern } root)
            {
                this.AddPositionNames(root, pattern, solution, ref waiting, ref covariant);
            }

            for (var j = start; j < end; j++)
            {
                if (this.IsLeaf(solution.ChildSlice[0], j, end) && this.childRows[j] is { Pattern: { } leaf } row)
                {
                    this.AddPositionNames(row, leaf, solution, ref waiting, ref covariant);
                }
            }
        }

        if (solution.Binder is FunctionKoto binder && HirTables.Symbol(binder) is { ReceiverIndex: >= 0 and var receiver } &&
            this.ParameterOf(solution.Signature, receiver) is { } receiverPattern)
        {
            this.AddNames(receiverPattern, 1, solution, ref covariant);
        }

        // SPEC 10.8, 15.3.6 ("a result reverses the bound, so its contravariant positions are covariant"; PLAN G1862): the expected
        // result is an evidence position (CollectExpectedResult): it names what the reversed polarity makes covariant, a Function
        // Type's interior by direction, as every evidence position's walk.
        if (solution.ExpectedResult is { } result)
        {
            this.AddNames(result, -1, solution, ref covariant);
        }

        // O-368 (a): a variable that a Constraint of the callee reads and a position without evidence names (J2's) is judged by its proof
        // from premises (SPEC 8.3, 10.1 step 5), which reads no bound its region takes after selection, so it keeps the evidence's binding
        // (`T is Owned`, `F is Callable<() -> T>`). The Constraints are the lists step five proves for the candidate (CandidateClauses): its
        // own and, at a constructor, its owner Type's.
        for (var list = 0; list < 2; list++)
        {
            var clauses = CandidateClauses(solution.Binder, solution.SlotOwner, list);
            for (var c = 0; clauses is not null && c < clauses.Count; c++)
            {
                if (clauses[c] is IsKoto clause && HirTables.Constraint(clause) is { } constraint)
                {
                    this.AddConstraintNames(constraint, solution, ref blocked);
                }
            }
        }

        for (var x = OriginNameCount(solution.Binder) - 1; x >= 0; x--)
        {
            if (!waiting.Contains(x))
            {
                blocked.Remove(x);
            }
        }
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
                this.AddNames(type, EveryPosition, solution with { Frame = default }, ref blocked);
            }
        }

        this.AddConstraintNames(constraint.Left, solution, ref blocked);
        this.AddConstraintNames(constraint.Right, solution, ref blocked);
    }

    private void AddPositionNames(in PositionRow row, BoundType pattern, in SlotSolution solution, ref SlotSet waiting, ref SlotSet covariant)
    {
        if (row.Contribution != Contribution.Signature)
        {
            this.AddNames(pattern, 1, solution, ref covariant);
        }
        else if (pattern is { Kind: BoundTypeKind.Function, OriginArguments.Count: 0, Components: [var inputs, var result] } &&
            row.Part.Node is { } node && PartCore(node) is var use && this.KindOf(use) == PartKind.Reference)
        {
            for (var i = 0; i < inputs.Components.Count; i++)
            {
                if (!this.TakesFreely(use, i, inputs.Components.Count))
                {
                    this.AddNames(inputs.Components[i], this.SlotComponentPolarity(inputs, i, this.SlotComponentPolarity(pattern, 0, 1)), solution, ref waiting, 0);
                }
            }

            this.AddNames(result, this.SlotComponentPolarity(pattern, 1, 1), solution, ref waiting, 0);
        }
        else
        {
            this.AddNames(pattern, 1, solution, ref waiting, 0);
        }
    }

    // SPEC 10.5.1, 10.5.3, 10.8 (PLAN G379): whether the function reference at `use` bounds nothing that S's input `index` names from above: each function of its group with S's `count`
    // inputs takes that one by a slot of its own that no written argument, clause, result or other input bounds from above, so the slot is above it whatever it is.
    private bool TakesFreely(Koto use, int index, int count)
    {
        if (KotoHelper.UnwrapParentheses(use) is GenericsKoto || HirTables.Symbol(use) is not { } head)
        {
            return false;
        }

        foreach (var candidate in this.GroupOf(use, head))
        {
            if (candidate.Declaration is not FunctionKoto function || function.Parameters.Count != count)
            {
                continue;
            }

            this.BindHeader(candidate);
            var signature = new FnSig(function);
            if (this.ParameterOf(signature, index) is not { Kind: BoundTypeKind.Parameter, Symbol: { } slot } taken || !ReferenceEquals(slot.Scope.Owner, function) ||
                this.OuterOrigin(taken) is not null || (signature.Result is { } result && this.OccurrenceVariance(result, null, taken) != OriginVariance.Unused))
            {
                return false;
            }

            for (var i = 0; i < count; i++)
            {
                if (this.ParameterOf(signature, i) is not { } input || this.OccurrenceVariance(input, null, taken) is not (OriginVariance.Unused or OriginVariance.Covariant))
                {
                    return false;
                }
            }

            var clauses = CandidateClauses(function, null, 0);
            for (var i = 0; clauses is not null && i < clauses.Count; i++)
            {
                if (clauses[i] is IsKoto clause && Binds(HirTables.Constraint(clause)))
                {
                    return false;
                }
            }
        }

        return true;

        static bool Binds(BoundConstraint? constraint) => constraint is null or { Kind: ConstraintKind.TypeIdentity or ConstraintKind.Callable or ConstraintKind.Unresolved or ConstraintKind.Error } ||
            (constraint.Kind is ConstraintKind.And or ConstraintKind.Or && (Binds(constraint.Left) || Binds(constraint.Right)));
    }

    // The callee variables `type` names into `names` (CollectPositionNames' indices), those at a position of polarity `least` or above: from `polarity` 1 the Type slots
    // at a covariant position, with `least` 0 the slots and Origins at an invariant one too, at EveryPosition every slot and Origin. One query of visitedParts per call, its solution and set fixed: a part met again
    // at a polarity only adds the names it added then, so each distinct part is visited once per polarity (a bit per polarity; DECISIONS
    // BU-19, BU-63; PLAN G140 U3).
    private void AddNames(BoundType type, int polarity, in SlotSolution solution, ref SlotSet names, int least = 1)
    {
        var query = this.visitedParts.Begin(this.storageVersion);
        try
        {
            this.AddNames(type, polarity, solution, ref names, least, query);
        }
        finally
        {
            this.visitedParts.End(query);
        }
    }

    private void AddNames(BoundType type, int polarity, in SlotSolution solution, ref SlotSet names, int least, uint query)
    {
        if (polarity >= least && OwnSlot(type, solution.SlotOwner) is >= 0 and var slot)
        {
            names.Add(slot);
        }

        var parts = this.PartsOf(type);
        if (type.CarriesOrigin && (least == 0 || polarity == EveryPosition))
        {
            // SPEC 8.1.2: a pair layer's outer Origin stands only where its binder is a borrow, so it is read off the layer that the frame
            // forms; a value call has no frame, since its callee's Types are formed already, and a Constraint none (AddConstraintNames).
            var outer = polarity < least ? null : type.Origin is not null && solution.Frame.IsSet && solution.FrameType(type) is { } layer ? layer.Origin : type.Origin;
            this.AddOriginNames(outer, solution, ref names);
            for (var i = 0; i < parts.Origins.Count; i++)
            {
                this.AddOriginNames(OriginArgumentPolarity(type, i, polarity, this) >= least ? parts.Origins[i] : null, solution, ref names);
            }
        }

        for (var i = 0; i < parts.Types.Count; i++)
        {
            var at = this.SlotComponentPolarity(type, i, polarity); // -1, 0, 1 or EveryPosition: a bit each.
            if (this.FirstVisit(parts.Types[i], query, (byte)(1 << (at + 1))))
            {
                this.AddNames(parts.Types[i], at, solution, ref names, least, query);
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

        if (IsOwnVariable(origin, solution.Binder))
        {
            names.Add(OriginNameIndex(solution.Binder, origin));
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

        var inference = solution.OriginInference;
        if (row.Contribution == Contribution.Signature)
        {
            inference = solution.BeginInference();
            DiscoverPremiseOrigins(inference, type);
        }
        else if (inference is null || this.FailureOf(Core(row.Part)) != BindingRequirement.None)
        {
            // An Evidence position that carries an Origin has begun the inference (InferFrom); a failed one (rule W, SPEC 23.1.2)
            // supplies none, as at the judge (RequireInputPremises).
            return;
        }

        this.CollectInputPremises(pattern, type, row.Contribution == Contribution.Evidence ? BoundTypeOf(Core(row.Part)) : null, inference, solution.Call, solution.Pairs, null);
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

    // The rows of the child positions of `part`, whose position's pattern is `pattern` and Type `type`, appended to childRows (Parent
    // `parent`, relative to the slice at `sliceStart`); none at a pattern not shaped like the Type, a slot's (R1). False when a child
    // position's Type is not derivable: a trial whose literal shape does not fit its parameter Type, which the fit rejects.
    private bool ComposePositionRows(int sliceStart, int argument, int parent, in ArgumentPart part, BoundType pattern, BoundType type)
    {
        if (pattern.Kind != type.Kind)
        {
            return true;
        }

        var start = this.OpenPosition(part);
        var core = Core(part);
        var count = this.ChildPositions(start, start + 1);
        for (var i = 0; i < count; i++)
        {
            var child = this.positionParts.Count;
            var element = this.AddChildPosition(start, start + 1, i, type);
            var elementPattern = ExpectedChild(core.Node!, i, pattern);
            if (element is not null && child == this.positionParts.Count && LiteralPartCount(core.Node!) > 0)
            {
                // A part of Type Never is no part of its place (AddResultPart), but the call proves its position (OwnContribution, DECISIONS
                // R7-M599).
                this.childRows.Add(new(argument, parent, i, LiteralPart(core.Node!, i, out _), elementPattern, null, Contribution.Signature));
            }

            for (int j = child, end = this.positionParts.Count; element is not null && j < end; j++)
            {
                var node = this.positionParts[j].Node!;
                if (!this.PartFailed(KotoHelper.UnwrapParentheses(node)))
                {
                    this.childRows.Add(new(argument, parent, i, node, elementPattern, null, this.OwnContribution(node)));
                    element = this.ComposePositionRows(sliceStart, argument, this.childRows.Count - 1 - sliceStart, node, elementPattern!, element) ? element : null;
                }
            }

            if (element is null)
            {
                this.ClosePosition(start);
                return false;
            }

            this.ClosePosition(child);
        }

        this.ClosePosition(start);
        return true;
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
            this.RequireInputPremises(at, row.Pattern, pairs, row.Type!, own == Contribution.Evidence ? BoundTypeOf(core) : null, own, solution.Binder, solved);
        }
    }
}
