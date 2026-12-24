// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Diagnostics;

namespace Kimi.Compiler.Mir;

// A5's location driver (A3 5, Check sets and err(conflict), with E5 and E13 (1)): at each location of the checks replay, its accesses of
// borrowed roots (MirBorrows.Accesses) with the check sets they take, a Call's or Drop's effect access after them, and the reservations it
// activates; one gather of their check sets (MirBorrows.CheckSets); each access compared with the Loans on its root by the conflicts
// relation, its first conflict recorded by MirBorrows.Reports; then a guard candidate's EndBorrow (err(ended)); what the graphs of the
// location's call or `drop`s leave undecided (Carrying's `limit` and `deep`), a located Unsupported_Kd or OwnershipDepthLimit_Kd, the latter
// also for a borrowed root's destruction past the destruction walk's bound (R4-M153); a Value call whose contract is broken (G136,
// MirBorrows.Deliveries' Broken), InternalInvariant_Kd; the location's activations (MirBorrows.Activations), its effects (MirBorrows.Effects,
// whose keys select other case views), a default template's stores in E and at its Return R26-borrow.
// Must not decide whether an access meets a Loan (MirBorrows.Checks) or which problem a conflict becomes (MirBorrows.Reports).
internal sealed partial class MirBorrows
{
    private MirStep[] accessSteps = [];

    // The checks at a location (A3 5, E13 (1)): its accesses of borrowed roots, a guard candidate's EndBorrow, its activations and its
    // effects, on the check sets of one gather; the first conflicting Loan of each access is its problem; a
    // default template's stores in E (R26-borrow's place); at a Return, R26-borrow on its own gather.
    private void Check(ulong[] state, int block, int index, int location)
    {
        this.accessCount = 0;
        var at = new MirLocation(block, index);
        var terminates = index == this.body.Blocks[block].Count;
        var statement = index < this.body.Blocks[block].Count ? this.body.Statements[location] : default;
        var visitor = new Accessing(this, at, this.Reborrowing(statement));
        MirUses.ForEach(cases, at, ref visitor);
        var accessed = this.accessCount; // The location's own accesses; its effect access follows them.
        this.Effecting(block, index);
        this.Reserving(state, at);
        var ended = statement is { Kind: MirStatementKind.EndBorrow, Place.Root: var guard } && this.MarkerOf(guard) == Marker.Guard;
        if (this.accessCount + this.reserving.Count > 0 || ended)
        {
            var into = !terminates && statement.Kind == MirStatementKind.Assign ? statement.Place : default(MirPlace?);
            into = terminates && this.body.Blocks[block].Terminator is { Kind: MirTerminatorKind.Call, Target: >= 0, Place: var result } ? result : into;
            this.Gather(state, at, into is { Projection: 0, Root: >= 0 and var whole } ? whole : -1);
        }

        for (var a = 0; a < accessed; a++)
        {
            var access = this.accesses[a];
            if (access.Kind == AccessKind.Unclassified)
            {
                this.Limit(this.Subject(at), MirOutcome.Deep); // A borrowed root's destruction past the destruction walk's bound (R4-M153).
                continue;
            }

            var count = this.placeSteps.Walk(access.Place, access.Reborrow, ref this.accessSteps);
            var key = this.Key(access.Place.Root);
            var steps = this.accessSteps.AsSpan(0, count);

            // What a shared reference carries only takes candidates out of the scan (CarrierRead), so it is asked where the scan without it names one.
            var c = this.Conflict(key, steps, access.Kind, access.Taking, -1, 0);
            if (c != None && this.Carrier(state, access, count) is not 0 and var carried)
            {
                c = this.Conflict(key, steps, access.Kind, access.Taking, -1, carried);
            }

            if (c != None)
            {
                this.Report(this.Code(this.candidates[c], access.Kind, DiagnosticCode.ComparisonLoanConflict_Kd), c, access.Taking, at, -1, null);
            }
        }

        if (ended)
        {
            this.Ended(at, statement.Place.Root);
        }

        // What the location's graphs leave undecided, one verdict: a form that is not classified (R4-M154), one past a walk's bound (R4-M153).
        this.Limit(this.Subject(at), (this.limit ? MirOutcome.Limit : MirOutcome.None).Join(this.deep ? MirOutcome.Deep : MirOutcome.None));
        (this.limit, this.deep) = (false, false);
        if (terminates && this.Broken(this.body.Blocks[block].Terminator))
        {
            this.Internal(at); // G136 (R4-M148).
        }

        this.Activations(state, at);
        if (accessed < this.accessCount)
        {
            this.Effects(at, this.accesses[accessed].Taking);
        }

        this.DefaultStores(location);
        if (terminates && this.body.Blocks[block].Terminator.Kind == MirTerminatorKind.Return)
        {
            this.DefaultBorrows(state);
        }
    }
}
