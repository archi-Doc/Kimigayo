// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// The open regions of a solve's node and a call's evidence variables (SPEC 10.8, 15.3.6; PLAN G2342).
// - Responsibility: one open region per (node, key) (openOrigins: the own regions of a call and of a fit, its slot regions and slot variables, a value
//   call's result region, an annotated outer region, a waited part's regions); a call's evidence variables, one per evidence occurrence and per-call Origin, the
//   call's first slot variables (EvidenceVariable, EvidenceOf, EvidenceVariablesOf: the Work family NodeColumns.EvidenceVariables over the
//   pooled lists), and the instantiation of a known call signature with them (OpenKnownOrigins, with inferPairs and ownQuantifiers).
// - Invariants: an evidence variable stands for no slot and only bounds it; a call's lists are reset at each run and released at the freeze.
// - Prohibitions: no record; no node-keyed table of its own.

// SPEC 10.8, 15.3.6: a known call signature as evidence for an outer candidate's slots. Binder quantifies the signature's own Origins
// (the Function Item or closure declaration, or the Function Type's own syntax); Source is the argument that supplied it.
internal readonly record struct SignatureEvidence(Koto? Binder, Koto Source);

public sealed partial class Binding
{
    // The key of a call's own open region for the callee's i-th Origin, the top of the call-region family (a known call signature's
    // per-call Origins are the call's evidence variables, PLAN G2342).
    private const int UnsolvedKey = int.MinValue / 2;

    // The top of the keys of a call's regions for its Type slots' Origins (SlotRegion), below UnsolvedKey / 2.
    private const int SlotRegionKey = (UnsolvedKey / 2) - 1;

    // G1128: the top of the keys of a call's slot variables (SlotVariable), below SlotRegion's range.
    private const int SlotVariableKey = SlotRegionKey - (1 << 28) - 1;

    // B1 (C-488 C1, D-C1): the key of a value call's call result region (CallResultRegion), the one key of the call-region family
    // between SlotRegion's range (SlotRegionKey - 2^28, SlotRegionKey] and SlotVariable's (SlotVariableKey - 2^26, SlotVariableKey]: below
    // UnsolvedKey / 2 (IsCallRegion), above UnsolvedKey, so no input key UnsolvedKey - 1 - i of any arity, and reached by a parameter key
    // UnsolvedKey + i only past i = 2^28 - 1, beyond the parameters that already stay below SlotVariable's range. Below SlotVariable's
    // range, DeclaringSlotRegion's keys run down from DeclaringSlotKey.
    private const int CallResultKey = SlotRegionKey - (1 << 28);

    // G1128 (C1): the count of a call's slot variables its key range holds (IsSlotVariable); past it the call is the located limit.
    private const int MaxSlotVariables = 1 << 26;

    // PLAN G1862 (SPEC 10.8.1): the top of the keys of a call's regions for its declaring Type's own slots (DeclaringSlotRegion), just
    // below SlotVariable's range (SlotVariableKey - MaxSlotVariables, SlotVariableKey], far above the CallRegion keys of any arity.
    private const int DeclaringSlotKey = SlotVariableKey - MaxSlotVariables;

    // SPEC 14.9.2 steps 2-3 (PLAN G2947): the top of the keys of a waited part's own regions (PartRegion), below DeclaringSlotRegion's range and
    // far above the CallRegion keys of any arity, and that of those at an invariant position (IsPlaceVariable), each over MaxPartRegions keys.
    private const int PartRegionKey = DeclaringSlotKey - MaxSlotVariables;
    private const int MaxPartRegions = 1 << 24;
    private const int PlaceVariableKey = PartRegionKey - MaxPartRegions;

    // SPEC 14.9.2 step 2 (PLAN G1421): the top of the keys of a place's own regions (PlaceRegion), below PlaceVariable's range, one for each path of its root.
    private const int PlaceRegionKey = PlaceVariableKey - MaxPartRegions;

    // SPEC 10.8, 4.3.1 (PLAN G1421): the keys of a call's variables for the positions of the places of its evidence (PlaceEvidence), one for each number of a
    // position (PlaceCommonType), below every key of a signature's Origin.
    private const int PlaceEvidenceKey = int.MinValue;

    // J2: the polarity of a walk that names every callee variable a Type holds, whatever its position's polarity: a position without
    // evidence's and a Constraint's (CollectPositionNames), beside 1, -1 and 0.
    private const int EveryPosition = 2;

    // One open region per (node, key): a call's own regions (OpenUnsolvedOrigins, SlotRegion, SlotVariable with the evidence variables,
    // CallResultRegion), an annotated outer region (AnnotatedOuterRegion) and a waited part's regions (PartRegion).
    private readonly OpenOriginRows openOrigins;

    // The Function Types an OpenKnownOrigins or OccurrenceOpening walk is inside, whose own Origins stay their own (QuantifiesInputsOf; DECISIONS R7-M387).
    private readonly List<BoundType> ownQuantifiers = new();

    // PLAN G2342 (SPEC 10.8, 15.3.4): the Function Type pairs an Infer walk is inside, each the actual side's binder and the callee's
    // (pattern) Function Type it meets, whose per-call inputs a slot reads across their quantifier (EnterInferPair). A Function Type the
    // walk never entered, such as a function reference's required signature S around the parameter part it matches, keeps its own: the
    // reference's per-call rule reads them (PerCallReferenceSlot; DIAGNOSTICS "Inference boundaries and function references").
    private readonly List<(Koto Actual, Koto Pattern)> inferPairs = new();

    // PLAN G2342 (SPEC 10.8, 15.3.6): the run's evidence variables (EvidenceVariable), a call's in index order in the list its
    // NodeColumns.EvidenceVariables row names, each with its evidence occurrence (the callee's Function Type a nested input's pair met, or
    // the argument whose known signature quantifies the Origin) and the Origin's key there; the count opens them in the call's solve
    // (SlotSolution.OpenSlotVariables) and an entry names the occurrence a variable stands for (EvidenceOf). The lists are pooled:
    // BeginRun gives them back with the run's work counters (the stamped rows go stale with it), so a later run mints the same indices in
    // the same walk and a warm run allocates none.
    private readonly List<List<(Koto Occurrence, int Key)>> evidenceLists = new();
    private int evidenceListCount;

    // An Origin that a known call signature's binder quantifies, or that a nested Function Type's own syntax binds per call.
    private static bool QuantifiedBy(BoundOrigin origin, Koto binder)
    {
        if (origin.Kind is OriginKind.Input or OriginKind.Parameter)
        {
            return ReferenceEquals(origin.Binder, binder) || origin.Binder is FunctionTypeKoto;
        }

        for (var i = 0; i < origin.Operands.Count; i++)
        {
            if (QuantifiedBy(origin.Operands[i], binder))
            {
                return true;
            }
        }

        return false;
    }

    // Whether an Origin is a call's own region (OpenUnsolvedOrigins), keyed from UnsolvedKey, far from every argument evidence key.
    private static bool IsCallRegion(BoundOrigin origin) => origin is { Kind: OriginKind.Inference, Open: true } && origin.Slot < UnsolvedKey / 2;

    // G1128: whether an Origin is a call's slot variable, the `index`-th distinct (bindings' sub-Types, polarity) query.
    private static bool IsSlotVariable(BoundOrigin origin) => IsCallRegion(origin) && origin.Slot is <= SlotVariableKey and > SlotVariableKey - MaxSlotVariables;

    // Whether `origin` is a region of its call for an Origin of the declaring Type (DeclaringSlotRegion).
    private static bool IsDeclaringSlot(BoundOrigin origin) => IsCallRegion(origin) && origin.Slot is <= DeclaringSlotKey and > PartRegionKey;

    private static int SlotVariableIndex(BoundOrigin origin) => SlotVariableKey - origin.Slot;

    // SPEC 14.9.2 step 2, 15.6.1 (PLAN G2947): whether an Origin is a waited part's region at an invariant position (PartRegion): the place's own
    // variable, which the part's fit equates with the Origin of the place's Type there (CallCandidate).
    private static bool IsPlaceVariable(BoundOrigin origin) => IsCallRegion(origin) && origin.Slot is <= PlaceVariableKey and > PlaceVariableKey - MaxPartRegions;

    // Whether an Origin is a waited part's region at a covariant position (PartRegion), which every bound of the part has reached once it is bound.
    private static bool IsPartRegion(BoundOrigin origin) => IsCallRegion(origin) && origin.Slot is <= PartRegionKey and > PartRegionKey - MaxPartRegions;

    // Whether an Origin is a place's own region (PlaceRegion).
    private static bool IsPlaceRegion(BoundOrigin origin) => IsCallRegion(origin) && origin.Slot is <= PlaceRegionKey and > PlaceRegionKey - MaxPartRegions;

    // G1128 R1.3 (e) 1: a slot variable's index in its solve's span, whose width is the count measured at the slot step; an index past
    // it is a broken contract (Release check).
    private static int SlotVariableIndex(BoundOrigin origin, ReadOnlySpan<BoundOrigin> slotValues)
        => SlotVariableIndex(origin) is var index && (uint)index < (uint)slotValues.Length ? index
            : throw new InvalidOperationException("A slot variable is read only within its solve's span of SlotVariableCount values (InternalInvariant).");

    // Whether `origin` is `part` or a meet holding it.
    private static bool HoldsOrigin(BoundOrigin origin, BoundOrigin part)
    {
        if (ReferenceEquals(origin, part))
        {
            return true;
        }

        for (var i = 0; i < origin.Operands.Count; i++)
        {
            if (HoldsOrigin(origin.Operands[i], part))
            {
                return true;
            }
        }

        return false;
    }

    // Whether `source`, a bound of the solution `(E and region)`, is a bound of `region` of its own: neither an operand of the
    // solution (E outlives the meet by SPEC 15.3.6's law, which bounds nothing) nor an Origin holding the region.
    private static bool BoundsSolved(BoundOrigin source, BoundOrigin solution, BoundOrigin region)
    {
        for (var i = 0; i < solution.Operands.Count; i++)
        {
            if (ReferenceEquals(source, solution.Operands[i]))
            {
                return false;
            }
        }

        return !HoldsOrigin(source, region);
    }

    // J2: the polarity of Origin argument `index` of `type` at `polarity` (SlotComponentPolarity's), by its variance.
    private static int OriginArgumentPolarity(BoundType type, int index, int polarity, Binding binding)
        => polarity == EveryPosition ? EveryPosition : ComposePolarity(polarity, binding.OriginArgumentVariance(type, index));

    // The polarity of a position of `variance` at `polarity` (1, -1 or 0), the one composition of an Origin solve's walks.
    private static int ComposePolarity(int polarity, OriginVariance variance)
        => variance == OriginVariance.Covariant ? polarity : variance == OriginVariance.Contravariant ? -polarity : 0;

    // Whether an Origin the evidence of `call` supplied at a position of `polarity` is opened there, by J2 (OpenSlotOrigins) or as a slot
    // variable (BecomesSlotVariable): a fixed Origin (static, a parameter's or an input's, a local's region, a borrow's, an anonymous
    // function's omitted nested input Origin, fixed in its enclosing body), or a meet; an open stand-in is kept (BU-223; PLAN G1127 R1:
    // a local input is no stand-in, so `keep(.Some(a@ref), q)` with a Closure's `q: ref/(ref/i32)` opens it as rc3v's captures are).
    // At a covariant position a meet is opened unless it holds a region of this call: its candidate is the meet of every binding's Origin
    // (SPEC 10.8, 15.3.6), so a region that another call opened and its `let` fixed is an operand like any other (PLAN G2000: kept, it
    // left a binding's Origin out). Elsewhere a meet is opened only where each operand is: the other candidates compare bounds by premises,
    // which relate no region, so two bindings `(p and r1)` and `(p and r2)` with r1 = r2 = p would give none (conc2-v, pc2-v). Removed
    // when that comparison reads a region fixed at its call as its value; PLAN G1921's fixing alone does not (conc2-v, conc2m-v, pc2-v).
    private static bool OpensAsSlotRegion(BoundOrigin origin, int polarity, Koto call)
    {
        switch (origin.Kind)
        {
            case OriginKind.Static or OriginKind.Parameter or OriginKind.Input or OriginKind.Inference or OriginKind.Projection:
                return !origin.IsOpenStandIn;
            case OriginKind.Intersection when polarity == 1:
                return !HoldsOpenFrom(origin, call);
            case OriginKind.Intersection:
                for (var i = 0; i < origin.Operands.Count; i++)
                {
                    if (!OpensAsSlotRegion(origin.Operands[i], polarity, call))
                    {
                        return false;
                    }
                }

                return origin.Operands.Count != 0;
            default:
                return false;
        }
    }

    // Whether `origin` is an open region that `source` supplied or a meet holding one.
    private static bool HoldsOpenFrom(BoundOrigin origin, Koto source)
    {
        for (var i = 0; i < origin.Operands.Count; i++)
        {
            if (HoldsOpenFrom(origin.Operands[i], source))
            {
                return true;
            }
        }

        return origin.Open && ReferenceEquals(origin.Binder, source);
    }

    // SPEC 10.8, 15.6.4 step 3 (the owner's O-983): whether `origin`, the shorter end of a condition of a conformance, names an Origin that `call` opened inside a Type
    // argument of `occurrence` (OpenOccurrence): no condition bounds one, so the call owes the condition against its fixed solution (OweOccurrence, OweEvidence). An own
    // slot is an Origin of the callee's signature, which a condition bounds.
    private static bool OpenedInArgument(BoundOrigin origin, BoundType occurrence, Koto call)
    {
        for (var i = 0; i < origin.Operands.Count; i++)
        {
            if (OpenedInArgument(origin.Operands[i], occurrence, call))
            {
                return true;
            }
        }

        return IsDeclaringSlot(origin) && ReferenceEquals(origin.Binder, call) && !occurrence.OriginArguments.Contains(origin);
    }

    // Whether `type` names an open region that `source` supplied.
    private bool HasOpenOriginOf(BoundType type, Koto source)
    {
        foreach (var node in this.SummaryOf(type).Nodes)
        {
            if (HoldsOpenFrom(node, source))
            {
                return true;
            }
        }

        return false;
    }

    // Whether `a` and `b` name a region of `call`, and none but those of its declaring Type's slots (DeclaringSlotRegion).
    private bool OverDeclaringSlots(BoundType a, BoundType b, Koto call)
    {
        var over = false;
        foreach (var type in (ReadOnlySpan<BoundType>)[a, b])
        {
            foreach (var origin in this.NamedOrigins(type))
            {
                if (origin.Open && ReferenceEquals(origin.Binder, call) && !(over = IsDeclaringSlot(origin)))
                {
                    return false;
                }
            }
        }

        return over;
    }

    // Whether `type` holds the call's variable for a per-call Origin of the known call signature of `source` (EvidenceVariable), itself or
    // as an operand of a meet.
    private bool HasOpenOriginFrom(BoundType type, Koto source)
    {
        foreach (var node in this.SummaryOf(type).Nodes)
        {
            if (this.EvidenceOf(node) is { } found && ReferenceEquals(found.Occurrence, source))
            {
                return true;
            }
        }

        return false;
    }

    // SPEC 15.3.6, 15.6.4 steps 1, 3 (DECISIONS BU-104, superseding BU-51's region clause): after a candidate's solve, every Origin of
    // the callee that the solve leaves unsolved (no evidence, no equality, no result and no representative), whatever names it, a
    // supplied parameter's premise included, is a local region of the call, solved with the body's other local regions by its uses
    // until a `let` declaration fixes it (SPEC 15.4.4: the local's own region then, with no candidate where none is recorded, Reaches)
    // where its call recorded no upper bound on it, and fixed at its call where it did
    // (FixCallRegions, PLAN G1862); the premises the call's judgment visits over it, the waiting part's fit
    // included, are that region's bounds, recorded on its row (a result-only `s` of `constant() -> ref{s}/i32`, one only a default
    // names, the Origins only a join's or an aggregate's `.None` leaves name), and whether it has a candidate (SPEC 15.3.6) is read
    // from those bounds: one with none recorded has none. One that a `let` declaration or its call fixes (LocalRegion.FixedBy) is no
    // call region still forming (OriginClasses' FormingCallRegion), so a Closure body that carries it reads it through those bounds, or
    // as a fixed Origin with no premise where none is recorded (15.6.5).
    // It needs no annotation and is never replaced by static. It is the call's open region (CallRegion); the input Origins are opened
    // too (an elided parameter Origin a Never argument leaves without one, SPEC 10.8; PLAN G410). `origins` and `inputs` are the callee
    // binder's slots, a Function Type's none and its per-call inputs.
    private void OpenUnsolvedOrigins(Koto call, Span<BoundOrigin> origins, Span<BoundOrigin> inputs, int first = 0)
    {
        for (var i = 0; i < origins.Length; i++)
        {
            origins[i] ??= this.CallRegion(call, first + i);
        }

        for (var i = 0; i < inputs.Length; i++)
        {
            inputs[i] ??= this.CallRegion(call, -1 - first - i);
        }
    }

    // SPEC 15.3.6 (Contract comparison): each Origin of a function that the solve of its value's fit to `required` at `use` leaves without a value is a region of
    // the body, one for every call of the value. Its key is that of a call's one (CallRegion) a level on (BoundOrigin.InputSlot): level 0 is that of `use`
    // where it is a call, and a fit that a Constraint of another asks at the same node, whose `required` names the other's regions, takes the next.
    private void OpenComparedOrigins(Koto use, Span<BoundOrigin> origins, Span<BoundOrigin> inputs, BoundType required)
    {
        var level = 1;
        while (Names(this.NamedOrigins(required), use, level))
        {
            level++;
        }

        this.OpenUnsolvedOrigins(use, origins, inputs, BoundOrigin.InputSlot(level, 0));

        static bool Names(ReadOnlySpan<BoundOrigin> named, Koto use, int level)
        {
            foreach (var origin in named)
            {
                if (ReferenceEquals(origin.Binder, use) && IsCallRegion(origin) && BoundOrigin.InputLevel(Math.Abs(origin.Slot - UnsolvedKey)) == level)
                {
                    return true;
                }
            }

            return false;
        }
    }

    // SPEC 15.3.6, 15.6.4 step 1: the region of `call` for a callee Origin no evidence supplies: Origin parameter `index` (from 0) or
    // input Origin `-1 - index`, or a Never `$tryWrite` writer's Origin argument `index` (BindTryWrite). Keyed apart from argument
    // evidence by UnsolvedKey, parameters up and inputs down, a pair's outer Origin (PairOuterOrigin, a negative slot) 2^29 further down, all
    // below UnsolvedKey / 2, so IsCallRegion holds for every one.
    private BoundOrigin CallRegion(Koto call, int index) => this.OpenOrigin(call, UnsolvedKey + index);

    // The region of `call` for a variable of its solve (CallName), an Origin parameter or a per-call input of the callee. By
    // design it is BU-104's region for the call's unsolved Origins (OpenUnsolvedOrigins), so the call has one region per (call, Origin): an
    // input that the solve names and leaves unsolved (a Never argument's) is that one region.
    private BoundOrigin CallRegion(Koto call, BoundOrigin variable) => this.CallRegion(call, variable.Kind == OriginKind.Input ? -1 - variable.Slot : variable.Slot < 0 ? variable.Slot - (1 << 29) : variable.Slot);

    // SPEC 10.8.1, 15.3.6, 15.6.4 step 1 (PLAN G1862): the region of `call` for its declaring Type's own slot `index` that no argument and
    // no expected Type fixes (a construction's, ConstructorType), keyed by the call, so that the call is its binder as for every other
    // region of the call (CallRegionComplete, FixCallRegions); apart from the callee's own Origin parameters'
    // keys (CallRegion). IsCallRegion holds; IsSlotVariable does not.
    private BoundOrigin DeclaringSlotRegion(Koto call, int index) => this.OpenOrigin(call, DeclaringSlotKey - (index & (MaxSlotVariables - 1)));

    // SPEC 15.6.4 step 1 (PLAN G3250, G834, G2252): `type`, the Type of a receiver of `call` that declares its callee, with each Origin at a covariant or a
    // contravariant position (`receiver`: the variance of the receiver's place), its own and those inside its Type arguments, opened as a region of the call:
    // the receiver bounds it by its fit, from above or from below (15.3.6), as every argument that names it does. Position n in the order of RebuildEachPart
    // is the region of slot n (DeclaringSlotRegion), opened or not, so an own slot keeps the key that CalleeRegion reads. An invariant position keeps the
    // receiver's Origin, which an equality gives it. So does a position that a proposition names which the call has to prove of the opened Type and which is not proven
    // there (UnprovenRegions), unless that is proven with the position open and the others kept. Its limit: a call that agrees only at Origins of its own is refused, as a function's is (PLAN G710).
    private BoundType OpenOccurrence(BoundType type, Koto call, OriginVariance receiver, BindingSymbol? member, BoundConformance? conformance)
    {
        if (receiver != OriginVariance.Covariant || !type.RelatesOrigin)
        {
            return type;
        }

        var opened = this.OpenOccurrence(type, call, null);
        Debug.Assert(this.openingCall is null, "A proof opens no receiver: the rows of a question are of one opening (unprovenRows; InternalInvariant).");
        Debug.Assert(this.FailureReported(call) || this.OpensFreely(opened, call), "A receiver opens before its call has a relation or a Type, so what is proven at the opened Type holds for every choice of its regions (InternalInvariant).");
        var session = this.OpenPremiseSession(); // PLAN G778: the comparisons of the first asking and of each later one share the premise environment at the call.
        try
        {
            return this.UnprovenRegions(this.OpenedPropositions(opened, call, member, conformance), call) == 0 ? opened : this.KeepUnproven(type, opened, call);
        }
        finally
        {
            this.unprovenRows.Clear();
            this.keptOrigins.Clear();
            this.openedOrigins.Clear();
            session?.Close();
        }
    }

    // `opened`, the opened `type`, with the receiver's Origins at the regions of unprovenRows (UnprovenRegions) that stay kept: of them each opens after all, in the order of the positions, where the propositions
    // that name it are proven with it open and the others kept; any other proposition is the same as before. The last one stays: with it open, all are.
    private BoundType KeepUnproven(BoundType type, BoundType opened, Koto call)
    {
        var (rows, kept) = (this.unprovenRows, this.keptOrigins);
        rows.Sort(static (x, y) => x.Region.Slot != y.Region.Slot ? y.Region.Slot.CompareTo(x.Region.Slot) : x.At.CompareTo(y.At));
        foreach (var row in rows)
        {
            kept[row.Region] = row.Region; // The walk gives the receiver's Origin.
        }

        _ = this.OpenOccurrence(type, call, kept);
        for (int start = 0, end, count = rows.Count; start < count; start = end)
        {
            for (end = start + 1; end < count && ReferenceEquals(rows[end].Region, rows[start].Region); end++)
            {
            }

            if (kept.Count != 1 && kept.Remove(rows[start].Region, out var origin) && this.StaysUnproven(start, end, call))
            {
                kept.Add(rows[start].Region, origin);
            }
        }

        return this.KeepOccurrence(opened, kept);
    }

    // SPEC 8.9.2, 15.6.4 step 1: whether some choice of the call's regions has the Callable condition `opened` of the Type that the call opened for its receiver, which bounds each region by its own Origin (openedOrigins): through the relations
    // that the comparison leaves, what bounds a longer region from above has to outlive what bounds a shorter one from below. A chain has at most one region between, as each Origin of the callable has one position. Two fixed Origins for which that is
    // not proven refuse the way, and nothing else does: what a region of the body decides is the judge's. The selected row, which is asked once more, has its answer (openedOrigins is empty).
    private bool HoldsAtReceiver(BoundConstraint opened, BindingScope scope)
    {
        var (rows, start, use, saved) = (this.comparisonRows, this.comparisonRows.Count, JudgedAt(scope), this.EnterBody(this.JudgedBody(scope)));
        try
        {
            var refused = false;
            for (var i = this.openedOrigins.Count != 0 && MayRefuse() && this.LeavesCallable(opened, scope, use) ? start : rows.Count; i < rows.Count && !refused; i++)
            {
                var row = rows[i];
                if (Bound(row.Longer!, above: true) is { } longer)
                {
                    refused = Refuses(longer, row.Shorter!, row.Cases);
                    for (var j = start; j < rows.Count && !refused; j++)
                    {
                        refused = ReferenceEquals(rows[j].Longer, row.Shorter) && rows[j].Cases == row.Cases && Refuses(longer, rows[j].Shorter!, row.Cases);
                    }
                }
            }

            return !refused;
        }
        finally
        {
            this.DropComparisonRows(start);
            this.formingBody = saved;
        }

        // Whether any two ends that the condition names would: the comparison, which reads the premises for itself and which the call's rows make again, is asked only then.
        bool MayRefuse()
        {
            var (subject, required) = (this.SummaryOf(opened.Subject!).Nodes, this.SummaryOf(opened.RequiredType!).Nodes);
            for (var i = 0; i < subject.Length + required.Length; i++)
            {
                for (var j = 0; Bound(End(i), above: true) is { } longer && j < subject.Length + required.Length; j++)
                {
                    if (Refuses(longer, End(j), default))
                    {
                        return true;
                    }
                }
            }

            return false;

            BoundOrigin End(int at) => at < subject.Length ? subject[at] : required[at - subject.Length];
        }

        BoundOrigin? Bound(BoundOrigin end, bool above) => !this.openedOrigins.TryGetValue(end, out var at) ? end : at.Above == above ? at.Origin : null;
        bool Refuses(BoundOrigin longer, BoundOrigin end, RegionCases cases) => Bound(end, above: false) is { } shorter && !ReferenceEquals(longer, shorter) &&
            FixedIn(longer, this.formingBody) && FixedIn(shorter, this.formingBody) && !this.ProvesOriginOutlives(longer, shorter, use, this.formingBody, cases);
    }

    // Whether the region of the rows of unprovenRows from `start` to `end` is still unproven by their propositions, each asked once, with it open and those of keptOrigins kept.
    private bool StaysUnproven(int start, int end, Koto call)
    {
        var (rows, stays) = (this.unprovenRows, false);
        this.keptPropositions.Clear();
        for (var i = start; i < end; i++)
        {
            if (i == start || !ReferenceEquals(rows[i].Proposition, rows[i - 1].Proposition))
            {
                this.keptPropositions.Add(this.KeepOccurrence(rows[i].Proposition, this.keptOrigins));
            }
        }

        for (var added = this.UnprovenRegions(this.keptPropositions, call); added > 0; added--)
        {
            stays |= ReferenceEquals(rows[^1].Region, rows[start].Region);
            rows.RemoveAt(rows.Count - 1);
        }

        return stays;
    }

    // Whether nothing relates or gives a region of `call` that `opened` names, and the call has no Type, which would complete one (CallRegionComplete).
    private bool OpensFreely(BoundType opened, Koto call)
    {
        foreach (var origin in this.NamedOrigins(opened))
        {
            if (origin.Kind == OriginKind.Inference && ReferenceEquals(origin.Binder, call) &&
                this.Region(origin) is { } row && (!row.Published.IsEmpty || row.FixedBy != RegionFixing.None || row.Parents.Count != 0 || row.BelowCount != 0 || row.AtCall is not null))
            {
                return false;
            }
        }

        return HirTables.TypeOf(call) is null;
    }

    // `kept`, unless null, takes the receiver's Origin at the position of each region that it holds.
    private BoundType OpenOccurrence(BoundType type, Koto call, Dictionary<BoundOrigin, BoundOrigin>? kept)
    {
        Debug.Assert(type.Origin is null || type.OriginArguments.Count == 0, "A declared Type's own slots are its first positions.");
        var query = this.partForms.Begin(this.storageVersion);
        try
        {
            var opened = new OccurrenceOpening(this, call, query, kept).Part(type, OriginVariance.Covariant);
            Debug.Assert(
                opened.OriginArguments.Count is var own && (own == 0 || ReferenceEquals(opened.OriginArguments[own - 1], type.OriginArguments[own - 1]) || ReferenceEquals(opened.OriginArguments[own - 1], this.DeclaringSlotRegion(call, own - 1))),
                "An own slot's region is the one that CalleeRegion reads.");
            return opened;
        }
        finally
        {
            this.partForms.End(query);
        }
    }

    // `type`, a Type of what a call opened for its receiver (OpenOccurrence), with the receiver's Origin at each region of `kept`, linear in its distinct parts (partForms).
    private BoundType KeepOccurrence(BoundType type, Dictionary<BoundOrigin, BoundOrigin> kept)
    {
        var query = this.partForms.Begin(this.storageVersion);
        try
        {
            return new OccurrenceKeeping(this, query, kept).Part(type, OriginVariance.Covariant);
        }
        finally
        {
            this.partForms.End(query);
        }
    }

    private BoundConstraint KeepOccurrence(BoundConstraint proposition, Dictionary<BoundOrigin, BoundOrigin> kept) => proposition switch
    {
        { Kind: ConstraintKind.Not, Left: { } negated } => this.NegateConstraint(this.KeepOccurrence(negated, kept)),
        { Kind: ConstraintKind.And or ConstraintKind.Or, Left: { } left, Right: { } right } => this.InternConstraint(new(proposition.Kind, left: this.KeepOccurrence(left, kept), right: this.KeepOccurrence(right, kept))),
        { Subject: { } subject } => this.InternConstraint(new(
            proposition.Kind,
            this.KeepOccurrence(subject, kept),
            proposition.RequiredType is { } required ? this.KeepOccurrence(required, kept) : null,
            proposition.Contract is { } contract && IsBoundContractReference(contract) ? this.BoundContractReference(this.KeepOccurrence(contract.Type!, kept)) : proposition.Contract,
            proposition.Mask)),
        _ => proposition,
    };

    // Whether an argument of the method `callee` can shorten an Origin of its receiver's Type: a parameter beside the receiver, or a clause, names a slot of the
    // declaring Type, or the callee states a relation, which may bound one slot by another. Any other occurrence keeps the receiver's Origins, which the receiver's fit alone gives.
    // Its limit: a slot that the receiver's own borrow names (`self: ref{s}/Self`), or that a fixed expected result bounds at an invariant position (15.3.6), could be
    // shorter than the receiver's Origin, and such a call is refused though the function that writes the receiver's Type out is accepted (PLAN G3250).
    private bool NamesOccurrence(FunctionKoto callee, DeclarationContainerKoto container, int receiver)
    {
        if (this.originDeclarations.TryGetValue(callee, out var stated) && stated.Relations.Length != 0)
        {
            return true;
        }

        var slots = this.AllSlots(HirTables.Symbol(container)!.Schema?.GenericSlots.Count ?? 0);
        for (var i = 0; i < callee.Parameters.Count; i++)
        {
            if (i != receiver && Names(new FnSig(callee).Input(i)))
            {
                return true;
            }
        }

        for (var i = 0; i < callee.TypeConstraints.Count; i++)
        {
            if (callee.TypeConstraints[i] is not IsKoto clause || HirTables.Constraint(clause) is not { } constraint || Named(constraint))
            {
                return true;
            }
        }

        return false;

        bool Named(BoundConstraint? clause)
            => clause is not null && (Names(clause.Subject) || Names(clause.RequiredType) || Names(clause.Contract?.Type) || Named(clause.Left) || Named(clause.Right));

        bool Names(BoundType? type)
        {
            foreach (var origin in this.NamedOrigins(type))
            {
                if (origin.Kind == OriginKind.Parameter && origin.Binder is DeclarationContainerKoto)
                {
                    return true;
                }
            }

            return type is not null && this.MentionsSlots(type, container, slots);
        }
    }

    // The region of `call` for `origin`, an Origin that a parameter of the callee `function` names as declared: its declaring Type's slot
    // of that Origin (DeclaringSlotRegion), an enclosing Type's at its place in the schema, or the callee's own (CallRegion). An enclosing
    // function's is a fixed Origin of the callee (SPEC 15.3.4), no Origin of the call: it has none.
    private BoundOrigin? CalleeRegion(Koto call, FunctionKoto function, BoundOrigin origin)
    {
        var slots = HirTables.Symbol(function) is { Scope.Owner: DeclarationContainerKoto owner } ? HirTables.Symbol(owner)!.Schema?.Origins : null;
        for (var i = 0; i < slots?.Count; i++)
        {
            if (ReferenceEquals(slots[i].Origin, origin))
            {
                return this.DeclaringSlotRegion(call, i);
            }
        }

        return ReferenceEquals(origin.Binder, function) ? this.CallRegion(call, origin) : null;
    }

    // SPEC 14.9.2 steps 2-3, 15.3.6 (PLAN G2947): region `index` of the waited part `core` in the form of its place's Type (PartForm), the part its
    // binder as a call is its regions'; at an invariant position the place's own variable (IsPlaceVariable). IsCallRegion holds, so what the part is
    // made of bounds it and FixCallRegions fixes it when the part is bound. Its row is its position's `variance` (SPEC 15.3.6), joined at each, and `place`, the
    // Origin that the place's Type has there, what the part's fit to the place relates it to (LocalRegion.Place); `root`: the place's, or null.
    private BoundOrigin PartRegion(Koto core, Koto? root, int index, OriginVariance variance, BoundOrigin place)
    {
        var region = this.OpenOrigin(core, (variance == OriginVariance.Invariant ? PlaceVariableKey : PartRegionKey) - index);
        this.JoinRow(region, RegionRow.Of(variance));
        this.WrittenRegion(region).Place = place;
        if (root is not null && variance != OriginVariance.Invariant)
        {
            this.placeParts.Add((root, region));
        }

        if (IsPlaceRegion(place))
        {
            this.WrittenRegion(place).Place = place; // The typed parts differ: a part that asks early names that region, whichever of them stands first.
        }

        return region;
    }

    // SPEC 14.9.2 step 2, 15.3.6 (PLAN G1421): the region of the contravariant position `site` of a root's place where the parts' Origins differ, the same one in every
    // walk. Each part's fit bounds it, a typed part's Origin from here on (a waited part asks before any fit: PlaceEnd), and EndPlace, which its root owes now, fixes it.
    private BoundOrigin PlaceRegion(PlaceSite site, BoundOrigin left, BoundOrigin right)
    {
        var region = this.OpenOrigin(site.Root!, PlaceRegionKey - site.At);
        this.JoinRow(region, RegionRow.Of(OriginVariance.Contravariant));
        var (row, shared) = (this.WrittenRegion(region), ReferenceEquals(left.Binder, site.Root) ? this.Region(left) : null);
        if (!ReferenceEquals(row.Place, region))
        {
            // `left` may be the region that this position shared with another one while the parts were the same at both (placeTypes): its bounds so far are this one's.
            for (var i = 0; !ReferenceEquals(shared, row) && i < (shared?.BelowCount ?? 1); i++)
            {
                _ = this.RecordTarget(region, row, shared?.Below(i) ?? new(left));
            }

            _ = this.RecordTarget(region, row, new(right));
            row.Place ??= shared is null ? left : ReferenceEquals(shared.Place, left) ? region : shared.Place;
        }

        CollectionsMarshal.GetValueRefOrAddDefault(this.placeRoots, SourceRef.Of(site.Root!), out _).Minted = true;
        return region;
    }

    // SPEC 15.3.6, 15.4.4, 15.6.4, 15.6.5 (R1-a, PLAN G2334, G2369; Binding.LocalRegions' RegionBounded reads it): whether a call's region
    // has every bound its candidate reads, so that the candidate has an answer before the body is bound. Three answers. **Its value:** the
    // region is fixed at its call, which published its value (FixCallRegions), and no later statement changes what that value gives. **No candidate** (true, no published value):
    // a `let` declaration fixed the region so, and no later relation gives it one (SPEC 15.4.4); at covariant positions alone, the region is open with no recorded upper bound, so no later use bounds it (below); one whose bounds reach
    // nothing has a published value, what it is read as (LocalRegion.GivesNothing). At contravariant positions alone, it is open with no
    // recorded lower bound: a later use relates it as the shorter end, an upper bound, which no contravariant candidate reads. **None yet**
    // (false): an open region at an invariant position, which later uses bound, or with a recorded bound that its candidate reads; and a
    // region fixed at its call whose bounds are not complete, an exclusive raw borrow of another declaration among them, or whose value names a `var`'s region or
    // is not known in some case yet (LocalRegion.Unsettled), or that waits for its body's end (LocalRegion.AtCall), also where a `let` declaration fixed it: a reader takes the safe answer, undecided, and that value is complete with its body
    // (RegionBounded). The answer is a function of the region's final row (no bound is recorded on it after the call), so it is read, not stored.
    // No candidate: its binder node is bound and its bound Type names the
    // region only at covariant positions (OccurrenceVariance), and the region has no recorded upper bound. The binder node is the call
    // (its result; a construction's unsupplied slot too, DeclaringSlotRegion), or for the regions keyed
    // elsewhere: an interpolation's segment call (Binding.Interpolation), a function reference's use (Binding.OriginInference); the
    // composition of variances keeps each safe: a callee's Function Type composes its result covariantly and its inputs contravariantly, and
    // a region its node's Type does not name is Unused, not complete. Such a region is no destination: a later use relates it as the longer
    // end, a lower bound, which no covariant candidate reads (15.3.6); a later slot solve keeps it only beside another open region
    // (FillOpenOrigins), within the expression or after a `let` declaration fixed it (15.4.4). With no bound it has no answer (DECISIONS
    // BU-127): Owned over it is Unknown, never Refuted (8.3.1), so step 5 leaves the candidate applicable (10.1). A region a later write or
    // call can bound (an invariant or contravariant position), or one with a recorded upper bound, waits for the body (PLAN G1030).
    // OccurrenceVariance begins a `visitedParts` query on RegionBounded's path, which may run inside another `visitedParts` walk (CarryPart,
    // the existence walks HasLocalRegion and HasRegionBounds): a nested query has its own frame (Binding.TypeMemo's invariant), so the
    // nesting changes no answer; no memo (the window's RP8 Bind reading decides whether one is needed).
    private bool CallRegionComplete(BoundOrigin region)
    {
        var row = this.Region(region);
        if (row?.AtCall is not null)
        {
            return false;
        }

        if (row is { GivesNothing: true } or { FixedBy: RegionFixing.Declaration } or { FixedBy: RegionFixing.Call, Published.IsEmpty: false, Unsettled: false })
        {
            return true;
        }

        var result = region.Binder is { } binder ? HirTables.TypeOf(binder) : null;
        return IsCallRegion(region) && result is not null && row is not { FixedBy: RegionFixing.Call } && this.OccurrenceVariance(result, region, null) switch
        {
            OriginVariance.Covariant => !this.HasRecordedBound(region),
            OriginVariance.Contravariant => row is not { BelowCount: not 0 },
            _ => false,
        };
    }

    // SPEC 15.8.2, 15.6.4, 15.3.6 (B1; DECISIONS BU-104): a value call's instance of its callee Closure's call result atom, the per-call
    // result Origin P8 publishes where a source was left out: a region of the calling body that only the call's result names, so with no
    // source it has no answer (CallRegionComplete reads it once the call is bound). Binding.ValueCalls' ValueCallResult builds it.
    private BoundOrigin CallResultRegion(Koto call) => this.OpenOrigin(call, CallResultKey);

    // SPEC 8.1.2, 10.8: the open region of a solve's node (a call, a function reference's use) for the outer Origin that an annotated
    // occurrence of pair slot `slot`'s original leaves to other evidence; keyed apart from argument evidence and from CallRegion.
    private BoundOrigin AnnotatedOuterRegion(Koto source, int slot) => this.OpenOrigin(source, (UnsolvedKey / 4) - slot);

    // J2 (SPEC 10.8, 15.3.6; the owner's O-358 (a); PLAN G936): the region of `call` for the `ordinal`-th Origin position of its callee's
    // Type slot `slot`'s solution (OpenSlotOrigins), keyed down from SlotRegionKey, between the CallRegion keys and UnsolvedKey / 2, so
    // IsCallRegion holds for every one; slots and positions past 2^14 share a region, which only joins their bounds.
    private BoundOrigin SlotRegion(Koto call, int slot, int ordinal) => this.OpenOrigin(call, SlotRegionKey - (((slot & 0x3FFF) << 14) | (ordinal & 0x3FFF)));

    // J2 (SlotSolution.OpenWaited): a Type slot's solution with each Origin E at a covariant position (`polarity` 1 at the root;
    // SlotComponentPolarity) that its evidence supplied written as SPEC 15.3.6's covariant candidate, the meet `(E and region)` of the
    // evidence's bound and the call's region for that position (SlotRegion), which stands for the bounds the waiting part gives after
    // selection; in pre-order (a Type's own Origin, its Origin arguments, then each component's), so every run of the candidate opens
    // the same regions, and E is kept beside its region in the candidate's openings (`opened`, OriginInference.Open). The meet is
    // the fixpoint of SPEC 10.8's covariant binding: a later run's evidence and its completed waiting part give it back, and it is
    // kept, as every meet holding a region of this call. A contravariant Origin's candidate is a lower bound and an invariant one's the
    // equality, which keep the evidence's binding. Kept also: an open region (already a region the body's solve decides: a call's,
    // an argument's per-call stand-in), an Origin that no substitution replaces (a raw anchor, a Constraint set's slot), a raw layer's
    // Origin, and a Function Type as the evidence binds it: its Origins include its own per-call quantification (SPEC 15.3.4), which
    // this walk does not track (PLAN G942's slot form).
    private BoundType OpenSlotOrigins(BoundType type, Koto call, int slot, int polarity, ref int ordinal, OriginInference opened)
    {
        if (!type.CarriesOrigin || polarity != 1 || type.Kind == BoundTypeKind.Function)
        {
            return type;
        }

        var origin = type.Origin is { } outer && OpensAsSlotRegion(outer, polarity, call) ? this.OpenSlotOrigin(outer, this.SlotRegion(call, slot, ordinal++), opened) : type.Origin;
        var parts = this.PartsOf(type);
        var components = this.RentTypes(parts.Types.Count);
        var origins = this.originScratch.Rent(parts.Origins.Count);
        try
        {
            var changed = !ReferenceEquals(origin, type.Origin);
            for (var i = 0; i < parts.Origins.Count; i++)
            {
                var own = OriginArgumentPolarity(type, i, polarity, this);
                origins[i] = own == 1 && OpensAsSlotRegion(parts.Origins[i], own, call)
                    ? this.OpenSlotOrigin(parts.Origins[i], this.SlotRegion(call, slot, ordinal++), opened) : parts.Origins[i];
                changed |= !ReferenceEquals(origins[i], parts.Origins[i]);
            }

            for (var i = 0; i < parts.Types.Count; i++)
            {
                components[i] = this.OpenSlotOrigins(parts.Types[i], call, slot, this.SlotComponentPolarity(type, i, polarity), ref ordinal, opened);
                changed |= !ReferenceEquals(components[i], parts.Types[i]);
            }

            return changed ? this.RebuildParts(type, this.types.Rebuild(type, components.AsSpan(0, type.Components.Count), origin, origins.AsSpan(0, type.OriginArguments.Count)), components.AsSpan(0, parts.Types.Count), origins.AsSpan(0, parts.Origins.Count)) : type;
        }
        finally
        {
            this.typeScratch.Return(components, clearArray: true);
            this.originScratch.Return(origins, clearArray: true);
        }
    }

    // An opened slot Origin: the evidence's bound, kept in the candidate's openings, met with its region.
    private BoundOrigin OpenSlotOrigin(BoundOrigin bound, BoundOrigin region, OriginInference opened) => this.Meet(opened.Open(region, bound), region);

    // J2: the polarity of component `index` of `type` at `polarity` (1 covariant, -1 contravariant, 0 invariant), as an Origin solve
    // collects it (ComponentPolarity), a Function Type's interior included: there a callee variable's polarity is the direction of the
    // bound its position gives (SPEC 15.3.6, 10.8), the composition the solve's walk reads (CollectOriginInference); EveryPosition stays.
    // Shared by the solution's walk (OpenSlotOrigins) and the positions' (CollectPositionNames).
    private int SlotComponentPolarity(BoundType type, int index, int polarity)
        => polarity == EveryPosition ? EveryPosition : this.ComponentPolarity(type, index, polarity, default);

    // G1128: the call's `index`-th slot variable (IsSlotVariable).
    private BoundOrigin SlotVariable(Koto call, int index) => this.OpenOrigin(call, SlotVariableKey - index);

    private BoundOrigin OpenOrigin(Koto source, int key, bool localInput = false)
    {
        if (!this.openOrigins.TryGetValue((source, key), out var origin))
        {
            origin = new(OriginKind.Inference, source, key) { Open = true, InputIndex = -1, IsLocalInput = localInput, Body = this.formingBody };
            this.openOrigins.Add((source, key), origin);
        }

        return origin;
    }

    // SPEC 10.8 ("a per-call Origin cannot itself be the solution of an Origin inside a slot"; its instantiation's bounds contribute
    // under 15.3.6), 15.3.4: the evidence Type a slot takes, with each Origin
    // that a Function Type around it quantifies replaced by the call's inference variable for it (EvidenceVariable; PLAN G2342): the
    // known call signature's own (`binder`'s, an Item's or a Closure's or its Function Type's), for the argument `source`, and the per-call
    // input of a Function Type whose pair the walk entered at a covariant position (inferPairs: one the evidence nests in a container, a
    // Field's Type or a Function result), for the callee's Function Type it met. An Origin that a Function Type inside `type` quantifies
    // stays its own: the slot then holds that whole Type.
    private BoundType OpenKnownOrigins(BoundType type, Koto? binder, Koto? source, Koto call)
    {
        if (!type.CarriesOrigin || !this.HoldsQuantified(type, binder))
        {
            return type;
        }

        var enclosing = this.ownQuantifiers.Count;
        if (type.Kind == BoundTypeKind.Function)
        {
            this.ownQuantifiers.Add(type);
        }

        var origin = type.Origin is { } outer ? this.OpenKnownOrigin(outer, binder, source, call) : null;
        var parts = this.PartsOf(type);
        var components = this.RentTypes(parts.Types.Count);
        var origins = this.originScratch.Rent(parts.Origins.Count);
        try
        {
            var changed = !ReferenceEquals(origin, type.Origin);
            for (var i = 0; i < parts.Types.Count; i++)
            {
                components[i] = this.OpenKnownOrigins(parts.Types[i], binder, source, call);
                changed |= !ReferenceEquals(components[i], parts.Types[i]);
            }

            for (var i = 0; i < parts.Origins.Count; i++)
            {
                origins[i] = this.OpenKnownOrigin(parts.Origins[i], binder, source, call);
                changed |= !ReferenceEquals(origins[i], parts.Origins[i]);
            }

            return changed ? this.RebuildParts(type, this.types.Rebuild(type, components.AsSpan(0, type.Components.Count), origin, origins.AsSpan(0, type.OriginArguments.Count)), components.AsSpan(0, parts.Types.Count), origins.AsSpan(0, parts.Origins.Count)) : type;
        }
        finally
        {
            this.ownQuantifiers.RemoveRange(enclosing, this.ownQuantifiers.Count - enclosing);
            this.typeScratch.Return(components, clearArray: true);
            this.originScratch.Return(origins, clearArray: true);
        }
    }

    // Whether `type` names an Origin that OpenKnownOrigin would replace, before the walk rebuilds anything.
    private bool HoldsQuantified(BoundType type, Koto? binder)
    {
        foreach (var node in this.SummaryOf(type).Nodes)
        {
            if ((node.Kind is OriginKind.Input or OriginKind.Parameter && ReferenceEquals(node.Binder, binder)) || this.EnteredPattern(node) is not null)
            {
                return true;
            }
        }

        return false;
    }

    private BoundOrigin OpenKnownOrigin(BoundOrigin origin, Koto? binder, Koto? source, Koto call)
    {
        if (origin.Kind is OriginKind.Input or OriginKind.Parameter && origin.Binder is { } quantifier && !this.QuantifiedInside(quantifier))
        {
            if (ReferenceEquals(quantifier, binder))
            {
                return this.EvidenceVariable(call, source!, origin.Kind == OriginKind.Input ? origin.Slot : -1 - origin.Slot);
            }

            if (this.EnteredPattern(origin) is { } pattern)
            {
                return this.EvidenceVariable(call, pattern, origin.Slot);
            }
        }

        if (origin.Kind == OriginKind.Intersection && origin.Operands.Count != 0)
        {
            var image = new OpenKnownImage(this, binder, source, call);
            return this.MeetImage(origin, ref image, out _);
        }

        return origin;
    }

    // Whether `origin` is one that a Function Type around it quantifies (ownQuantifiers), or a meet holding one.
    private bool QuantifiedInside(BoundOrigin origin)
    {
        if (origin.Kind is OriginKind.Input or OriginKind.Parameter && origin.Binder is { } quantifier && this.QuantifiedInside(quantifier))
        {
            return true;
        }

        for (var i = 0; i < origin.Operands.Count; i++)
        {
            if (this.QuantifiedInside(origin.Operands[i]))
            {
                return true;
            }
        }

        return false;
    }

    // Whether a Function Type that the walk is inside (OpenKnownOrigins, OccurrenceOpening) quantifies `quantifier`'s Origins.
    private bool QuantifiedInside(Koto quantifier)
    {
        foreach (var inside in this.ownQuantifiers)
        {
            if (QuantifiesInputsOf(inside, quantifier))
            {
                return true;
            }
        }

        return false;
    }

    // PLAN G2342 (SPEC 10.8, 15.3.6, 10.7): the call's one inference variable for the per-call Origin `key` of an evidence occurrence, a
    // slot variable of `call`'s solve (SlotVariable, counted with the others and under MaxSlotVariables' limit): one per occurrence and
    // Origin, so the slots that one occurrence's input and result bind (A and B of `(A) -> B`, retfn-v) name one variable and two
    // occurrences two. The occurrence is the callee's Function Type a nested input's pair met (key: the input), or the argument whose
    // known call signature quantifies the Origin (key: an Input slot, or -1 - a Parameter slot). Every binding and fit bounds it at its
    // polarity (CollectOriginInference), no other binding rewrites it, and the call's solve values it once for all its slots; without a
    // candidate it stays the call's region (SlotValue).
    private BoundOrigin EvidenceVariable(Koto call, Koto occurrence, int key)
    {
        ref var row = ref HirTables.Of(call).Families.EvidenceVariables.Ref(call.SyntaxId, this);
        if (row == 0)
        {
            if (this.evidenceListCount == this.evidenceLists.Count)
            {
                this.evidenceLists.Add(new());
            }

            this.evidenceLists[this.evidenceListCount].Clear();
            row = ++this.evidenceListCount;
        }

        var minted = this.evidenceLists[row - 1];
        var index = 0;
        while (index < minted.Count && !(ReferenceEquals(minted[index].Occurrence, occurrence) && minted[index].Key == key))
        {
            index++;
        }

        if (index == minted.Count)
        {
            minted.Add((occurrence, key));
            this.slotVariables++;
        }

        return this.SlotVariable(call, index);
    }

    // SPEC 10.8, 4.3.1 Places, 15.3.6 (PLAN G1421): the variable of the call's solve `solve` at the contravariant position `site` of a place of its evidence,
    // the same one for the same parts (a slot variable, OfSkeleton), bounded there by the parts' Origins `left` and `right`, one of which may be itself, in the cases of
    // `layer`'s outer slot; every case for an Origin argument.
    private BoundOrigin PlaceEvidence(PlaceSite site, OriginInference solve, BoundType? layer, BoundOrigin left, BoundOrigin right)
    {
        var variable = this.EvidenceVariable(solve.Use, site.Root!, PlaceEvidenceKey + site.At);
        solve.SlotVariableCount = Math.Max(solve.SlotVariableCount, this.EvidenceVariableCount(solve.Use));
        var condition = layer is null ? BorrowPattern.None : SlotCondition(layer, this, solve.Use, solve.Comparison);
        foreach (var part in (ReadOnlySpan<BoundOrigin>)[left, right])
        {
            if (!ReferenceEquals(part, variable))
            {
                this.AddOriginBound(solve, variable, part, -1, condition is { } cases ? new RegionCases(cases) : null, result: false, known: null);
            }
        }

        return variable;
    }

    // The evidence occurrence and key an evidence variable stands for (EvidenceVariable); null for any other Origin, a place's variable (PlaceEvidence) too,
    // which stands for no signature's Origin.
    private (Koto Occurrence, int Key)? EvidenceOf(BoundOrigin origin)
        => IsSlotVariable(origin) && origin.Binder is { } call && this.EvidenceVariablesOf(call) is { } minted && SlotVariableIndex(origin) < minted.Count &&
            minted[SlotVariableIndex(origin)] is { Key: >= PlaceEvidenceKey + MaxPartRegions } found ? found : null;

    // SPEC 23.1 (PLAN G239, G2342): the node an unnamed stand-in occurs at, for an Origin fact recorded where its check fails: an evidence
    // variable's occurrence (EvidenceOf), else the stand-in's Binder (a call's region at its call); null for any other Origin.
    private Koto? StandInNode(BoundOrigin origin)
        => origin is { Kind: OriginKind.Inference, IsOpenStandIn: true, Binder: { } binder } ? this.EvidenceOf(origin)?.Occurrence ?? binder : null;

    // The count of a call's evidence variables (EvidenceVariable), its first slot variables.
    private int EvidenceVariableCount(Koto call) => this.EvidenceVariablesOf(call)?.Count ?? 0;

    // A call's list of evidence variables in this run (evidenceLists); null where it minted none.
    private List<(Koto Occurrence, int Key)>? EvidenceVariablesOf(Koto call)
        => call.SyntaxOwner is { } table && HirTables.In(table).Families.EvidenceVariables.Get(call.SyntaxId, this) is > 0 and var row ? this.evidenceLists[row - 1] : null;

    // Whether `type` names one of the slot variables `inference` values (an evidence variable among them).
    private bool NamesSlotVariable(BoundType type, OriginInference inference)
    {
        foreach (var node in this.SummaryOf(type).Nodes)
        {
            if (inference.SolvesSlotVariable(node))
            {
                return true;
            }
        }

        return false;
    }

    // Enters an Infer walk's Function Type pair (inferPairs) at `polarity` and returns the depth to leave it at. Only a pair at a covariant
    // position is entered: there the fit instantiates the actual Type's per-call inputs; at any other the callee supplies them, so they are
    // rigid and propose nothing (DECISIONS BU-221; SPEC 10.7, 15.3.7).
    private int EnterInferPair(BoundType pattern, BoundType actual, int polarity)
    {
        var enclosing = this.inferPairs.Count;
        if (polarity == 1 && pattern.Kind == BoundTypeKind.Function && actual.Kind == BoundTypeKind.Function && actual.Binder is { } own)
        {
            this.inferPairs.Add((own, pattern.Binder ?? own));
        }

        return enclosing;
    }

    private void LeaveInferPair(int enclosing) => this.inferPairs.RemoveRange(enclosing, this.inferPairs.Count - enclosing);

    // The callee's Function Type that the walk met the actual Function Type quantifying `origin` with, a per-call input of an entered pair
    // (a rigid Origin is none: its comparison quantifies it); null for any other Origin.
    private Koto? EnteredPattern(BoundOrigin origin)
    {
        for (var i = this.inferPairs.Count - 1; origin is { Kind: OriginKind.Input, IsRigid: false } && i >= 0; i--)
        {
            if (ReferenceEquals(this.inferPairs[i].Actual, origin.Binder))
            {
                return this.inferPairs[i].Pattern;
            }
        }

        return null;
    }

    // SPEC 15.3.6, 10.8: after selection, a slot that only the argument's own per-call Origin would satisfy is MissingOriginBinding_Kd
    // at the call (ReportPerCallOrigin), with the argument related (role 1) and, for the Type parameter that slot is, the selected
    // declaration (role 2, read for the parameter's name and not shown) and its ordinal; with no such parameter ("the Type argument")
    // the argument alone, so no Reason is -1.
    private BoundType? FailPerCallOrigin(InvocationKoto call, FunctionKoto selected, ReadOnlySpan<BoundType?> slots, Koto argument)
    {
        for (var g = 0; g < selected.GenericArguments.Count; g++)
        {
            if (slots[g] is { } solution && this.HasOpenOriginFrom(solution, argument))
            {
                return this.Record(
                    call,
                    BindingRequirement.MissingOrigin,
                    [new(ProblemFactKind.Related, this.FactSite(argument), 1), new(ProblemFactKind.Related, this.FactSite(selected), 2), new(ProblemFactKind.Reason, SourceRef.Of(call), g)]);
            }
        }

        return this.Record(call, BindingRequirement.MissingOrigin, [new(ProblemFactKind.Related, this.FactSite(argument), 1)]);
    }

    // SPEC 15.3.6, 10.8: `type` with each evidence variable of `source` for its k-th per-call input (EvidenceOf; PLAN G2342)
    // replaced by the outer Origin of the k-th input of `signature`, the required call signature at that parameter: the per-call Origin
    // that alone would satisfy the slot. Null when `type` holds no such open region. With `fixedOnly`, only a required input over a
    // fixed Origin, such as the callee's `x` of `(ref{x}/i32) -> T`, replaces its open region: SPEC 10.7 instantiates the
    // argument's per-call input to that Origin, which is then a solution of the slot, not a per-call Origin.
    private BoundType? PerCallStandIn(BoundType type, Koto source, BoundType signature, bool fixedOnly = false)
    {
        var replaced = this.ReplaceOpenOrigins(type, source, signature, fixedOnly);
        return ReferenceEquals(replaced, type) ? null : replaced;
    }

    // SPEC 10.7, 10.8: the slot solutions with each open region of `source` at a required input over a fixed Origin instantiated to that
    // Origin, once the fit holds with it (PerCallStandIn with `fixedOnly`).
    private void InstantiateOpenOrigins(SlotFrame frame, int count, Koto source, BoundType signature)
    {
        for (var g = 0; g < count; g++)
        {
            if (frame.Types[g] is { } solution)
            {
                frame.SetType(g, this.ReplaceOpenOrigins(solution, source, signature, true));
            }
        }
    }

    private BoundType ReplaceOpenOrigins(BoundType type, Koto source, BoundType signature, bool fixedOnly = false)
    {
        if (!type.CarriesOrigin)
        {
            return type;
        }

        var origin = type.Origin is { } outer ? this.ReplaceOpenOrigin(outer, source, signature, fixedOnly) : null;
        var parts = this.PartsOf(type);
        var components = this.RentTypes(parts.Types.Count);
        var origins = this.originScratch.Rent(parts.Origins.Count);
        try
        {
            var changed = !ReferenceEquals(origin, type.Origin);
            for (var i = 0; i < parts.Types.Count; i++)
            {
                components[i] = this.ReplaceOpenOrigins(parts.Types[i], source, signature, fixedOnly);
                changed |= !ReferenceEquals(components[i], parts.Types[i]);
            }

            for (var i = 0; i < parts.Origins.Count; i++)
            {
                origins[i] = this.ReplaceOpenOrigin(parts.Origins[i], source, signature, fixedOnly);
                changed |= !ReferenceEquals(origins[i], parts.Origins[i]);
            }

            return changed ? this.RebuildParts(type, this.types.Rebuild(type, components.AsSpan(0, type.Components.Count), origin, origins.AsSpan(0, type.OriginArguments.Count)), components.AsSpan(0, parts.Types.Count), origins.AsSpan(0, parts.Origins.Count)) : type;
        }
        finally
        {
            this.typeScratch.Return(components, clearArray: true);
            this.originScratch.Return(origins, clearArray: true);
        }
    }

    private BoundOrigin ReplaceOpenOrigin(BoundOrigin origin, Koto source, BoundType signature, bool fixedOnly)
    {
        if (this.EvidenceOf(origin) is { } found && ReferenceEquals(found.Occurrence, source))
        {
            var slot = found.Key;
            // A required input's own per-call Origin is the outer Origin of a direct borrow that the signature's binder
            // (BoundType.Binder) quantifies at that position (SPEC 8.10); any other Origin there is fixed.
            var inputs = signature.Components[0];
            return slot >= 0 && slot < inputs.Components.Count && inputs.Components[slot].Origin is { Open: false } perCall &&
                !(fixedOnly && perCall is { Kind: OriginKind.Input, Occurrence: null } && ReferenceEquals(perCall.Binder, signature.Binder) && perCall.Slot == slot) ? perCall : origin;
        }

        if (origin.Kind == OriginKind.Intersection && origin.Operands.Count != 0)
        {
            var image = new ReplacedOpenImage(this, source, signature, fixedOnly);
            return this.MeetImage(origin, ref image, out _);
        }

        return origin;
    }

    // OpenOccurrence's opening for `call`. Past `Apart` positions a part met again keeps its regions, so the walk is linear in the distinct parts (partForms).
    private struct OccurrenceOpening(Binding binding, Koto call, uint query, Dictionary<BoundOrigin, BoundOrigin>? kept) : IPartRewrite
    {
        private const int Apart = 1 << 8;
        private int next;

        public BoundOrigin Origin(BoundOrigin origin, OriginVariance row, int place = -1)
        {
            var region = binding.DeclaringSlotRegion(call, this.next++);
            if (row is not (OriginVariance.Covariant or OriginVariance.Contravariant) || binding.QuantifiedInside(origin))
            {
                return origin;
            }

            if (kept?.ContainsKey(region) == true)
            {
                kept[region] = origin;
            }

            binding.openedOrigins[region] = (origin, row == OriginVariance.Covariant);
            return region;
        }

        public BoundType Part(BoundType current, OriginVariance variance, in PartSite at = default)
        {
            if (variance is not (OriginVariance.Covariant or OriginVariance.Contravariant) || !current.RelatesOrigin)
            {
                return current;
            }

            if (this.next >= Apart && binding.partForms.TryGet((current, variance), query, out var opened))
            {
                return opened;
            }

            opened = current.Kind == BoundTypeKind.Function ? this.Signature(current, variance) : binding.OpenPart(current, variance, ref this);
            binding.partForms.Set((current, variance), query, opened);
            return opened;
        }

        // A Function Type: the Origins that it quantifies stay its own (SPEC 15.3.4).
        private BoundType Signature(BoundType current, OriginVariance variance)
        {
            binding.ownQuantifiers.Add(current);
            try
            {
                return binding.RebuildEachPart(current, variance, ref this);
            }
            finally
            {
                binding.ownQuantifiers.RemoveAt(binding.ownQuantifiers.Count - 1);
            }
        }
    }

    // KeepOccurrence's rewrite.
    private readonly struct OccurrenceKeeping(Binding binding, uint query, Dictionary<BoundOrigin, BoundOrigin> kept) : IPartRewrite, IOriginImage
    {
        public BoundOrigin Of(BoundOrigin atom) => kept.GetValueOrDefault(atom, atom);

        public BoundOrigin Origin(BoundOrigin origin, OriginVariance row, int place = -1)
        {
            var image = this;
            return binding.MeetImage(origin, ref image, out _);
        }

        public BoundType Part(BoundType current, OriginVariance variance, in PartSite at = default)
        {
            if (!current.CarriesOrigin)
            {
                return current;
            }

            if (!binding.partForms.TryGet((current, variance), query, out var formed))
            {
                var rewrite = this;
                formed = binding.RebuildEachPart(current, variance, ref rewrite);
                binding.partForms.Set((current, variance), query, formed);
            }

            return formed!;
        }
    }

    private readonly struct OpenKnownImage(Binding binding, Koto? binder, Koto? source, Koto call) : IOriginImage
    {
        public BoundOrigin Of(BoundOrigin atom) => binding.OpenKnownOrigin(atom, binder, source, call);
    }

    private readonly struct ReplacedOpenImage(Binding binding, Koto source, BoundType signature, bool fixedOnly) : IOriginImage
    {
        public BoundOrigin Of(BoundOrigin atom) => binding.ReplaceOpenOrigin(atom, source, signature, fixedOnly);
    }

    /// <summary>The `openOrigins` family's one accessor (DECISIONS BU-220): a kept interner, a source's open regions (Inference atoms whose
    /// slot is the key) in its module's NodeColumns at its SyntaxId, one KeyedRow of them, never reset; a renumbering moves the row with
    /// its source. A proof at the library's root (DefinitionUse) opens the program's own (programAtoms). Its members keep the names and the tuple key its readers use.</summary>
    private readonly struct OpenOriginRows(Binding binding)
    {
        internal bool TryGetValue((Koto Source, int Key) key, [NotNullWhen(true)] out BoundOrigin? origin)
            => (origin = key.Source.SyntaxOwner is { } table ? binding.FindAtom(HirTables.In(table).Families.OpenOrigins, key.Source, new(OriginKind.Inference, key.Key, false, key.Source)) : null) is not null;

        internal void Add((Koto Source, int Key) key, BoundOrigin origin)
        {
            if (this.TryGetValue(key, out _))
            {
                throw new ArgumentException($"An open region is already interned at {key}.", nameof(key));
            }

            var atom = Interned(origin, key.Source, new(OriginKind.Inference, key.Key, false, key.Source));
            if (!binding.PutProgramAtom(key.Source, atom))
            {
                KeyedRow.Put(ref HirTables.Of(key.Source).Families.OpenOrigins.Ref(key.Source.SyntaxId), atom, AtomKey, ref binding.originRowProbes);
            }
        }
    }
}
