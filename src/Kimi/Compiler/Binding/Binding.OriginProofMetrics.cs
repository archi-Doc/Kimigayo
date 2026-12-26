// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Compiler;

public sealed partial class Binding
{
    /// <summary>Gets or sets the opt-in Origin proof counters; null, the default, collects nothing.</summary>
    internal OriginProofMetrics? OriginProofMetrics { get; set; }
}

/// <summary>
/// Opt-in work counters of Origin proof (PLAN G74). They are collected only while <see cref="Binding.OriginProofMetrics"/> is set,
/// so an unmeasured compilation pays one null check per proof request and allocates nothing.
/// </summary>
internal sealed class OriginProofMetrics
{
    private readonly long[] edges = new long[(int)OriginPremiseRule.Way + 1];
    private long toReceiver;
    private long toStatic;
    private long unchanged;

    /// <summary>Gets the top-level proof requests: requests made while no premise environment was active.</summary>
    internal long Requests { get; private set; }

    /// <summary>Gets every proof request, nested ones included.</summary>
    internal long Entries { get; private set; }

    /// <summary>Gets the premise closures: one per request the structural instances did not answer, and one per part of a request asked case
    /// by case (OriginPremiseClosure.Entails).</summary>
    internal long Closures { get; private set; }

    /// <summary>Gets the premise environments built for requests: one per request outside a premise session, one per anchor and Origin
    /// state within one (PLAN G778).</summary>
    internal long Environments { get; private set; }

    /// <summary>Gets the premise edges written for requests: an environment's when it is built and a session request's own, the
    /// construction work a premise session shares among the requests at one anchor (PLAN G778).</summary>
    internal long WrittenEdges { get; private set; }

    /// <summary>Gets the environments built while another one was being built.</summary>
    internal long NestedClosures { get; private set; }

    /// <summary>Gets the nodes of all environments: the Origin expressions of the queries, premises and their operands.</summary>
    internal long Nodes { get; private set; }

    /// <summary>Gets the premise edges of all environments.</summary>
    internal long Edges { get; private set; }

    /// <summary>Gets the meet operand incidences of all environments.</summary>
    internal long MeetIncidences { get; private set; }

    /// <summary>Gets the most nodes of one environment.</summary>
    internal int MaxNodes { get; private set; }

    /// <summary>Gets the most edges of one environment.</summary>
    internal int MaxEdges { get; private set; }

    /// <summary>Gets the local regions the fixed-fixed oracle read through their bounds (<c>UniversalRelations.Outlives</c>).</summary>
    internal long RegionReads { get; private set; }

    /// <summary>Gets the carried-region walks formed (<c>Binding.CarriedRegions</c>: one per Closure per region-graph version).</summary>
    internal long CarriedWalks { get; private set; }

    /// <summary>Gets the meets formed as the union of their operands (<c>Binding.Meet</c> past its shortcuts).</summary>
    internal long Unions { get; private set; }

    /// <summary>Gets the admissions of a Closure's own entry's region (<c>Binding.AdmittedEntry</c>: while a body is bound, one per
    /// enclosing Closure the region is carried through; at Final, one per entry per walk).</summary>
    internal long CarriedAdmissions { get; private set; }

    /// <summary>Gets the reads of a region's value in a body that were computed (<c>Binding.ValueIn</c>: once per Origin and body per
    /// region-graph version once no body is being bound).</summary>
    internal long ValueInReads { get; private set; }

    /// <summary>Gets the receiver resolution's Closure-row reads (<c>Binding.ResolveReceiver</c>, the step after SuppliedAtUse; PLAN G922
    /// envr R1.6, ruling G922-43): an environment atom read as its Closure's receiver Origin ρ, ρ read as static, and a receiver atom read
    /// as itself.</summary>
    internal (long ToReceiver, long ToStatic, long Unchanged) ClosureRows => (this.toReceiver, this.toStatic, this.unchanged);

    /// <summary>Gets the region-graph version moves a Closure's classification made (<c>Binding.ClassifyReceiver</c>).</summary>
    internal long ClassifyMoves { get; private set; }

    /// <summary>Gets the regions whose recorded bounds a local region's candidate reads (<c>Binding.BoundAtoms</c>: one per region whose
    /// recorded bounds OutlivesCycles or a case variable reads, CaseSet, UpperEntries, CaseBounds, GivesNothing or the exclusion's walk
    /// (LeadsToOrigin) follows, or whose Targets PublishRegionValue reads, one per Target); at most 2W per FixDeclaredRegions close of W waiting regions,
    /// not counting the reads of the `var` runs (RegionValue's `var` candidate) that the close's CaseStrongest starts.</summary>
    internal long CandidateSteps { get; private set; }

    /// <summary>Gets the arcs that the closures of local declarations' equalities read (<c>Binding.CloseEqualities</c>: each clause's once a round).</summary>
    internal long EqualityClauses { get; private set; }

    /// <summary>Gets the rows of RegionTable.Binders' walks (<c>Binding.RowBinders</c>: one per region each walk visits; a region with a
    /// row at the table's key is read, not visited, so once per region per key where the table holds, PremiseCases with it).</summary>
    internal long BinderRows { get; private set; }

    /// <summary>Gets the strongest-end solves of the lower rows (<c>Binding.StrongestEnd</c>: one per region and case each time it is
    /// solved), so that a lower floor's case solves are a count (RS-3's lower-floor rows).</summary>
    internal long CaseSolves { get; private set; }

    /// <summary>Gets the candidates that the solve of a call forms (<c>Binding.SolveCases</c>): one for a class of its variables in a Semantics case, so
    /// that its cost per call is a count.</summary>
    internal long CallCaseSteps { get; private set; }

    /// <summary>Gets the value reads (<c>Binding.RegionValue</c>) of a <c>var</c> region whose variable is still open in the running close
    /// (O-799 (P), M's G2188 rulings 4.3 (6) and 8): zero is the contract, as <c>InTurn</c> reads such a region as its variable.</summary>
    internal long OpenPassVarReads { get; private set; }

    /// <summary>Gets the members the <c>let</c> closes published (<c>Binding.ClosePending</c>, <c>RemovePublishedMembers</c>; M's G2188 ruling
    /// 12): one per region, with no walk over the pass's regions.</summary>
    internal long CloseMembers { get; private set; }

    /// <summary>Gets the declaration judge's chain work (<c>TyCtxt.OriginChains.Work</c> of its graphs, PLAN G318): the core's only, as
    /// the minimal-condition rule at a last edge is quadratic in its key's conditions by design (at most 64 binders), as the copy's was.</summary>
    internal long ChainWork { get; private set; }

    /// <summary>Gets the parts the well-formedness walks visited: a pattern part beside its Type at the use, above a borrow layer or
    /// below one (R7-O1 d).</summary>
    internal long WellFormedParts { get; private set; }

    /// <summary>Gets the premises the premise scan of declaration variance read (<c>Binding.JoinInputPremises</c>, SPEC 15.3.5).</summary>
    internal long ScannedPremises { get; private set; }

    /// <summary>Gets the premise closures the fixed-fixed oracle formed (<c>Binding.UniversalRelations</c>, A5's and the published
    /// readings'), which <see cref="Closures"/> does not count: one per target, condition and case while its graph stands.</summary>
    internal long OracleClosures { get; private set; }

    /// <summary>Gets the closures of the contracts' graphs (<c>Binding.FormContract</c>), which <see cref="Closures"/> does not count: one for each node,
    /// and one more where an edge is no premise (<see cref="OriginPremiseRule.Way"/>); and one for each part that a premise alone names and a callable may choose.</summary>
    internal long ContractClosures { get; private set; }

    /// <summary>Gets the pairs of parts that the comparisons of two projections walked (<c>Binding.AtEachPlace</c>), the projections among them.</summary>
    internal long ComparedParts { get; private set; }

    /// <summary>Gets the places of the Types that premises make one with a part at some choice of a callable (<c>Binding.FormPlaces</c>).</summary>
    internal long FormedPlaces { get; private set; }

    /// <summary>Gets the readings of what families state (<c>Binding.StatedReferences</c>).</summary>
    internal long FamilyReadings { get; private set; }

    /// <summary>Gets the ties of identical parts that the growth of what no call chooses has read (<c>Binding.Quantified</c>).</summary>
    internal long TieReadings { get; private set; }

    /// <summary>Gets the worklist insertions of all closures.</summary>
    internal long Insertions { get; private set; }

    /// <summary>Gets the edge activations of all closures.</summary>
    internal long Activations { get; private set; }

    /// <summary>Gets the operand decrements of all closures.</summary>
    internal long Decrements { get; private set; }

    /// <summary>Gets the time spent building environments and closing them, in Stopwatch ticks.</summary>
    internal long ClosureTicks { get; private set; }

    /// <summary>Gets the published facts of the Origins premises prove `static` (Binding.PremisesProveStatic): those formed, and their
    /// closures' insertions.</summary>
    internal (long Facts, long Insertions) StaticPremises { get; private set; }

    /// <summary>Gets the closures whose work exceeded their graph: insertions over nodes, activations over edges or decrements over
    /// meet incidences (proposal §3.7); always zero.</summary>
    internal long BoundViolations { get; private set; }

    /// <summary>Gets the premise edges a catalog rule introduced in all environments.</summary>
    /// <param name="rule">The rule.</param>
    /// <returns>The edge count.</returns>
    internal long EdgesOf(OriginPremiseRule rule) => this.edges[(int)rule];

    internal void Reset()
    {
        this.Requests = 0;
        this.Entries = 0;
        this.Closures = 0;
        this.Environments = 0;
        this.WrittenEdges = 0;
        this.NestedClosures = 0;
        this.Nodes = 0;
        this.Edges = 0;
        this.MeetIncidences = 0;
        this.MaxNodes = 0;
        this.MaxEdges = 0;
        this.Insertions = 0;
        this.Activations = 0;
        this.Decrements = 0;
        this.BoundViolations = 0;
        this.ClosureTicks = 0;
        this.ChainWork = 0;
        this.WellFormedParts = 0;
        this.ScannedPremises = 0;
        this.CarriedWalks = 0;
        this.Unions = 0;
        this.CarriedAdmissions = 0;
        this.ValueInReads = 0;
        this.CandidateSteps = 0;
        this.CaseSolves = 0;
        this.CallCaseSteps = 0;
        this.BinderRows = 0;
        (this.toReceiver, this.toStatic, this.unchanged) = (0, 0, 0);
        this.ClassifyMoves = 0;
        this.OracleClosures = 0;
        this.ContractClosures = 0;
        this.ComparedParts = 0;
        this.FamilyReadings = 0;
        this.FormedPlaces = 0;
        this.TieReadings = 0;
        Array.Clear(this.edges);
    }

    internal void RegionRead() => this.RegionReads++;

    internal void CarriedWalk() => this.CarriedWalks++;

    internal void Union() => this.Unions++;

    internal void OracleClosure() => this.OracleClosures++;

    internal void ContractClosure() => this.ContractClosures++;

    internal void ComparedPart() => this.ComparedParts++;

    internal void FamilyReading() => this.FamilyReadings++;

    internal void FormedPlace() => this.FormedPlaces++;

    internal void TiesRead(int count) => this.TieReadings += count;

    internal void CarriedAdmission() => this.CarriedAdmissions++;

    internal void ValueInRead() => this.ValueInReads++;

    internal void CandidateStep() => this.CandidateSteps++;

    internal void EqualityClause(int arcs) => this.EqualityClauses += arcs;

    internal void CaseSolve() => this.CaseSolves++;

    internal void CallCaseStep() => this.CallCaseSteps++;

    internal void OpenPassVarRead() => this.OpenPassVarReads++;

    internal void CloseMember() => this.CloseMembers++;

    internal void BinderRow() => this.BinderRows++;

    internal void ClosureRow(BoundOrigin atom, BoundOrigin read)
    {
        if (ReferenceEquals(read, atom))
        {
            this.unchanged++;
        }
        else if (read.Kind == OriginKind.Static)
        {
            this.toStatic++;
        }
        else
        {
            this.toReceiver++;
        }
    }

    internal void ClassifyMove() => this.ClassifyMoves++;

    internal void Chained(long work) => this.ChainWork += work;

    internal void WellFormedPart() => this.WellFormedParts++;

    internal void ScannedPremise() => this.ScannedPremises++;

    internal void Enter(int depth)
    {
        this.Entries++;
        if (depth == 0)
        {
            this.Requests++;
        }
    }

    internal void Construction(int edges, bool built)
    {
        this.WrittenEdges += edges;
        if (built)
        {
            this.Environments++;
        }
    }

    internal void StaticPremise(OriginPremiseClosure closure) => this.StaticPremises = (this.StaticPremises.Facts + 1, this.StaticPremises.Insertions + closure.LastWork.Insertions);

    internal void Closure(OriginPremiseClosure closure, bool nested, long ticks)
    {
        var (closes, insertions, activations, decrements) = closure.LastWork;
        this.Closures += closes;
        this.ClosureTicks += ticks;
        if (nested)
        {
            this.NestedClosures++;
        }

        this.Nodes += closure.NodeCount;
        this.Edges += closure.EdgeCount;
        this.MeetIncidences += closure.MeetIncidences;
        this.MaxNodes = Math.Max(this.MaxNodes, closure.NodeCount);
        this.MaxEdges = Math.Max(this.MaxEdges, closure.EdgeCount);
        this.Insertions += insertions;
        this.Activations += activations;
        this.Decrements += decrements;
        if (insertions > closes * closure.NodeCount || activations > closes * closure.EdgeCount || decrements > closes * closure.MeetIncidences)
        {
            this.BoundViolations++;
        }

        for (var i = 0; i < closure.EdgeCount; i++)
        {
            this.edges[(int)closure.EdgeRule(i)]++;
        }
    }
}
