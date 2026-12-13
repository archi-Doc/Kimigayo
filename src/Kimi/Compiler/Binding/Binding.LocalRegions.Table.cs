// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// RegionTable (RegionSolution Rule 4; the owner's O-727 (a)): the value of each local region of one executable body in each Semantics case,
// read through its borrow pattern (SPEC 8.15.2, 15.3.6, 15.6.5).
// Responsibility: hold, for one region-graph version, what LocalRegions' solver answered for the body's regions, so that each
// (component, case) is solved once and each read is a lookup.
// Inputs: the region graph (LocalRegion rows, their bounds and targets), the premises of each case, the published values of `let` regions.
// Outputs: the rows of the private RegionValue's requests (requestRows: (region, least case, endInTurn) to (Value, Every, Lowers)), each
// completed upper case variable's meet written as its members' request rows (EndCaseSets' harvest), StrongestEnd's rows (strongestRows:
// (region, borrows, endInTurn) to (End, Read)), the kept walk (Chains: endIndex, endSets, keptEnds, everyIndex, everyEnds), the kept outlives
// variables (outlivesKept) and ValueIn's reads (valueInReads: (Origin, reading body, case or none)). The case-free value (D1) keeps its own
// rule and validity (LocalRegion.Solution at SolutionVersion; M2's fallback) until RS-4b and RS-6.
// Validity: one test, TableHolds (no body being bound, no reading-cycle pass open, no `let` fix running, the stores at the current key
// (regionVersion, regionValues, completedDefaults)), gates every read and every write of every row; where it fails a read solves in
// per-read scratch (caseSets ranges, nestedReads, a walk not kept) and neither reads nor writes a row. A completed default (Final's proof of a
// deferred slot) moves the key: the rows store completed Origins. A row computed through a ring operand read in turn (endInTurn) carries it in
// its key. KeepTable is the one clear point. A row is written only under the key its read began at: each read (a run, a range of case sets)
// takes the key after its KeepTable and writes only where the table holds at that same key (TableHolds and tableAt unchanged).
// Invariants: a row is written once per key and never changed; a row's value does not depend on which read filled it (one exception until
// RS-4b removes the ring read: a nested body's kept chain ends whose walk compared an enclosing region read inside a ring read in turn, as
// before the table; an open row); a value names no region whose value names it back, at any case. A published value is no row of the table:
// it is read from LocalRegion.Value, completed at each read (ResolveReceiver over CompletedOrigin), so a reader that keeps it keeps it per
// key. A case read of ValueIn that set the deferral fact is not stored; a case-free one is, as before the table (M6), until RS-4b's "no table
// yet" replaces the fact's arms.
// Prohibitions: no row read or written where TableHolds fails (its proofs read premises still forming, or its inputs are a pass's); no row
// for a frozen library row (contract C); no read of a region of another body (a carried region is read from its own body's table).
public sealed partial class Binding
{
    // The key no store holds: the stores were cleared where the table does not hold, or not yet.
    private static readonly (int Version, int Values, int Defaults) NoTableKey = (-1, -1, -1);

    // The requests' rows (T2) and StrongestEnd's (T1b's strongest end), reused across runs.
    private readonly Dictionary<(BoundOrigin Region, BorrowPattern? Request, bool InTurn), (BoundOrigin? Value, BoundOrigin? Every, bool Lowers)> requestRows = new();
    private readonly Dictionary<(BoundOrigin Region, BorrowPattern Borrows, bool InTurn), (BoundOrigin? End, BoundOrigin? Read)> strongestRows = new();

    // ValueIn's reads (T4), per (Origin, reading body, case or none): a DAG of regions is read in turn, so an unmemoized reading is exponential
    // in its depth; reused. The body is keyed by its SourceRef (R7-N5 B8; DECISIONS BU-220: one run's memo, within one numbering; a module's
    // top-level statements have no symbol).
    private readonly Dictionary<(BoundOrigin Origin, SourceRef Body, BorrowPattern? Request), (BoundOrigin Read, bool Cased)> valueInReads = new();

    private (int Version, int Values, int Defaults) tableAt = NoTableKey; // the key the stores were cleared at

    private (int Version, int Values, int Defaults) TableKey => (this.regionVersion, this.regionValues, this.completedDefaults);

    // The one test of every read and write of the table's rows (above).
    private bool TableHolds() => this.TableContext() && this.tableAt == this.TableKey;

    // Whether reads here may keep rows: no body is being bound, no reading-cycle pass is open and no `let` fix runs (a `let` fix runs
    // only while its body is being bound: so no held row is read under one; design §3.2).
    private bool TableContext()
    {
        Debug.Assert(this.fixingLocal is null || this.formingBody.IsBody, "A `let` fix runs only while its body is being bound (RS-3 §3.2).");
        return !this.formingBody.IsBody && this.waitingSet.Count == 0 && this.fixingLocal is null;
    }

    // The one clear point, at each entry of the stores (ValueIn, a request, ChainsOf and EveryEnds, BeginOutlivesRun, StrongestEnd): where
    // the table does not hold, each store with no read of it open is cleared, capacity kept (the walk with no walk open, the kept outlives
    // variables with no run open beyond them), and the stores take the current key where all were cleared and the context keeps rows.
    private void KeepTable()
    {
        if (this.TableHolds())
        {
            return;
        }

        this.requestRows.Clear();
        this.strongestRows.Clear();
        this.valueInReads.Clear();
        var walk = this.endStack.Count == 0;
        if (walk)
        {
            this.endIndex.Clear();
            this.endSets.Clear();
            this.keptEnds.Clear();
            this.everyIndex.Clear();
            this.everyEnds.Clear();
        }

        var runs = this.outlivesVariables.Count == this.outlivesKept.Variables;
        if (runs)
        {
            for (var m = 0; m < this.outlivesKept.Members; m++)
            {
                this.regionVariables.Remove(this.outlivesMembers[m]);
            }

            this.outlivesMembers.Clear();
            this.outlivesVariables.Clear();
            this.outlivesKept = (0, 0);
        }

        this.tableAt = walk && runs && this.TableContext() ? this.TableKey : NoTableKey;
    }

    // ValueIn's reading of `origin` in `body` for `request` kept where the table holds. A case read that set the deferral fact is not
    // stored (each such read sets it again); the fact is detected per read, the caller's own kept apart (R1), as StaticOrigin does.
    private (BoundOrigin Read, bool Cased) ValueInRow(BoundOrigin origin, Koto? function, BorrowPattern? request)
    {
        var body = SourceRef.Written(function);
        Debug.Assert(function is null || body != default, "A body ValueIn's memo keys is numbered: an unnumbered one would key as no body (SourceRef.Written's default).");
        Debug.Assert(!this.endInTurn, "No solve path reads ValueIn, so no row of it is read under a ring read in turn (design §1.5).");
        var (key, at) = ((origin, body, request), this.tableAt);
        if (this.valueInReads.TryGetValue(key, out var read))
        {
            return read;
        }

        var held = this.readsUnboundedRegion;
        this.readsUnboundedRegion = false;
        read = this.ReadValueIn(origin, function, request);
        if ((request is null || !this.readsUnboundedRegion) && this.TableHolds() && this.tableAt == at)
        {
            this.valueInReads[key] = read;
        }

        this.readsUnboundedRegion |= held;
        return read;
    }

    // EndCaseSets' harvest (T1a): each completed set of the range from `start` that reads its upper bounds writes its meet as the request row
    // of each member that is a candidate region with an answer, at the set's own case, as the member's own request computes it (VarCandidate's
    // upper arm, completed); a case variable is so solved once per (component, case). Only where the table holds.
    private void HarvestCaseSets(int start)
    {
        for (var k = start; k < this.caseSets.Count; k++)
        {
            var row = this.caseSets[k];
            if (row.Set != k || !row.Read || row.Lowers != false)
            {
                continue;
            }

            var value = row.Value is null ? null : this.ResolveReceiver(this.CompletedOrigin(row.Value));
            for (var m = k; m < this.caseSets.Count && this.caseSets[m].Set == k; m++)
            {
                var member = this.caseSets[m].Member;
                if (CandidateRegion(member, this.Region(member)) && !this.FixedAtCall(member) && !this.NoAnswerYet(member) &&
                    (row.Borrows & this.EveryBorrow(member.Binder!)) == row.Borrows)
                {
                    this.requestRows.TryAdd((member, row.Borrows, false), (value, value, false));
                }
            }
        }
    }
}
