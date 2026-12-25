// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// What a body can show of a region of it that is read as its strongest lower bound, for the bodies nested in it (SPEC 15.3.6, 15.6.5; PLAN G3212). A nested
// body reads such a region as equal to that candidate, but the body's relations show only that the region outlives it. The other half holds only where the
// candidate outlives all that the region leads to there: "every fixed Origin, finite Origin and meet that the body's relations lead to from it" are its
// lower bounds, and two that no premise orders leave it without a candidate, so without that premise.
// Inputs: the region graph with every relation of the body, before a nested body or behind it (LocalRegion.Below), a region's value where a reader takes it
// (Taken: "where the body's relations lead on from it to that candidate, the candidate is reached as any other Origin"), and the body's own oracle, which
// holds what the bodies around this one can show of theirs, asked the same way, so complete before it answers. An inferred result's Origin is no end: the
// graph has no relation of that fit (RecordLocalRegionBound).
// Output: OutlivesBelow, read by a nested body's oracle for its value edges (UniversalRelations.ValueEdge).
// Cost: each region once for each candidate and case set, whichever nested bodies, relations and walks reach it (belowAnswers).
// Must not: judge a relation of the body (A5's), or answer before the pass's rows are formed, when Final has marked every value that a reader takes; a judgment
// at Final asks what outlives `static` alone, which no such edge changes, as a region that leads to `static` has it as its strongest.
namespace Kimi.Compiler;

public sealed partial class Binding
{
    private readonly Dictionary<(BoundOrigin Region, BoundOrigin Candidate, RegionCases Cases), bool> belowAnswers = []; // By one Origin, no meet, as the candidate.
    private ulong belowVersion; // The pass whose answers it holds (storageVersion).

    // Whether `candidate` outlives all that `region` leads to in its own body in each case of `cases`.
    private bool OutlivesBelow(BoundOrigin candidate, BoundOrigin region, RegionCases cases)
    {
        if (this.originRowsVersion != this.storageVersion)
        {
            return false;
        }

        if (candidate.Kind == OriginKind.Intersection)
        {
            // SPEC 15.3.6: `(a and b) outlives c` exactly when each does, each by its own operand of a meet c.
            for (var i = 0; i < candidate.Operands.Count; i++)
            {
                if (!this.OutlivesBelow(candidate.Operands[i], region, cases))
                {
                    return false;
                }
            }

            return true;
        }

        if (this.belowVersion != this.storageVersion)
        {
            this.belowVersion = this.storageVersion;
            this.belowAnswers.Clear();
        }

        if (this.belowAnswers.TryGetValue((region, candidate, cases), out var known))
        {
            return known;
        }

        using var relations = this.UniversalRelationsOf(region.Body);
        var scratch = this.RentRegionScratch();
        try
        {
            var walk = new BelowWalk(this, relations, scratch.Work, candidate, cases, region.Body);
            if (walk.Holds(region))
            {
                return true;
            }

            walk.TakeBack(0);
            return false;
        }
        finally
        {
            this.ReturnRegionScratch(scratch);
        }
    }

    // One walk over the region graph for `candidate`, one Origin. An answer is true while its node is open, so a cycle asks nothing twice; one that rests on a node that failed later is
    // taken back, with the operand that it was found under or with the whole walk. `opened` lists the nodes of this walk.
    private readonly struct BelowWalk(Binding binding, UniversalRelations relations, List<BoundOrigin> opened, BoundOrigin candidate, RegionCases cases, ExecutableBody body)
    {
        internal bool Holds(BoundOrigin end)
        {
            if (end.Kind == OriginKind.Intersection)
            {
                // SPEC 15.6.5: a meet once for each choice of one end per operand, none where an operand reaches none: the candidate outlives every choice
                // exactly where it outlives each end of one operand, or where a premise names the meet.
                for (var i = 0; i < end.Operands.Count; i++)
                {
                    var start = opened.Count;
                    if (this.Holds(end.Operands[i]))
                    {
                        return true;
                    }

                    this.TakeBack(start);
                }

                return this.Proven(end);
            }

            if (ReferenceEquals(end, candidate) || BodyLocalIn(end, body) || binding.Rests(end))
            {
                return true; // A finite Origin of the body asks nothing of what outlives it, and one that rests on a failure is that record's (23.1.2).
            }

            if (!InnerNodeIn(end, body))
            {
                return this.Proven(end);
            }

            var key = (end, candidate, cases);
            if (binding.belowAnswers.TryGetValue(key, out var known))
            {
                return known;
            }

            binding.belowAnswers.Add(key, true);
            opened.Add(end);
            var holds = true;
            if (binding.SourcesAreValue(end) || binding.TakenIn(end, cases.Fixed))
            {
                binding.readRegions.Clear();
                holds = binding.ReadAt(end, cases, body) is var read && (ReferenceEquals(read, end) || this.Holds(read));
            }

            var (row, function) = (binding.Region(end), binding.BodyFunction(body));
            for (var i = 0; holds && row is not null && i < row.BelowCount; i++)
            {
                var target = row.Below(i);
                holds = target.Cases.And(cases).IsEmpty || this.Holds(binding.ReadTarget(target.Origin, function, cases.Fixed | target.Cases.Fixed));
            }

            return binding.belowAnswers[key] = holds;
        }

        // Forgets each answer `true` of the nodes from `start` on, which may rest on one that failed; a `false` rests on its own end.
        internal void TakeBack(int start)
        {
            for (var i = start; i < opened.Count; i++)
            {
                if (binding.belowAnswers[(opened[i], candidate, cases)])
                {
                    binding.belowAnswers.Remove((opened[i], candidate, cases));
                }
            }

            opened.RemoveRange(start, opened.Count - start);
        }

        private bool Proven(BoundOrigin end)
        {
            relations.Close(end, cases.Fixed, cases.Numbers);
            return relations.Outlives(candidate);
        }
    }
}
