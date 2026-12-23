// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // G1128 R1.3 (i) (G147 rulings 23, 26) and G944 (the owner's O-710 (a), O-712 (a)): each of the solve's published facts over its
    // variables (OriginInference.Marked, Apart, Folded) grows from the variables the solve wrote it for (an own equality failed; the fold, the
    // departure) to every variable whose bounds or premises read one, as an upper or a lower bound, a direct read inside the solve.
    private static void GrowFact(OriginInference inference, List<BoundOrigin> facts)
    {
        for (var grown = facts.Count != 0; grown;)
        {
            grown = false;
            foreach (var variable in inference.Variables)
            {
                if (!OriginInference.Reads(facts, variable.Origin) && ReadsFact(inference, facts, variable.Origin))
                {
                    facts.Add(variable.Origin);
                    grown = true;
                }
            }
        }
    }

    // Whether a bound or an input's premise of `variable` names a variable of `facts` (Marked, Folded) at its other end, itself or as
    // an operand of a meet.
    private static bool ReadsFact(OriginInference inference, List<BoundOrigin> facts, BoundOrigin variable)
    {
        foreach (var bound in inference.Bounds)
        {
            if ((ReferenceEquals(OriginInference.UpperBounded(bound), variable) && OriginInference.Reads(facts, bound.Longer)) || (ReferenceEquals(OriginInference.LowerBounded(bound), variable) && OriginInference.Reads(facts, bound.Shorter)))
            {
                return true;
            }
        }

        foreach (var premise in inference.WellFormed)
        {
            if (ReferenceEquals(premise.Shorter, variable) && OriginInference.Reads(facts, premise.Longer))
            {
                return true;
            }
        }

        return false;
    }

    // SPEC 15.3.6 ("Unless fixed by equality"), 15.6.1: what a solve knows of its invariant variables' equalities before any value is read: the variables that two
    // partners fix apart (Apart), those whose own equality fails (Marked), each with what reads one, and the value of each such class (Fixed). Facts of every case.
    private void MarkEqualities(OriginInference inference)
    {
        inference.Marked.Clear();
        inference.Apart.Clear();
        inference.Fixed.Clear();
        foreach (var (variable, polarity) in inference.Variables)
        {
            if (polarity == 3 && !inference.Statics.ContainsKey(variable))
            {
                this.ReadEquality(inference, variable);
            }
        }

        // A call's checks over a marked variable read its class's partners (OweOverMarks), so its value is one of them; a comparison's read the
        // value (ContractFits, CompareCallableContracts), so nothing is fixed there and a marked variable bounds no other (Bounding).
        if (!InComparison(inference.Comparison) && inference.Apart.Count != 0)
        {
            GrowFact(inference, inference.Marked);
            GrowFact(inference, inference.Apart);
            this.FixClasses(inference);
        }
    }

    // Writes an invariant variable whose fixed equality partners are apart, two not proven equal in every case (Apart), and whether its own equality
    // fails (Marked): the premises decide the relation of two partners, which the partners' fits form and record, and do not prove it in the cases
    // that have both places (their Conditions, SPEC 8.15.2). So a mark has a record, on which a check left out over it may rest: were both fits
    // proven, each at the class's one value (Fixed), the two would be equal. A body chain is no failure (IsBodyChain): A5 may accept its row. Every two
    // are asked, whatever the order of the arguments (PLAN G3104, B10), but none beside a region of the body once the variable is apart. The
    // variable's other bounds (a clause, a covariant binding, a premise) are checks of their own.
    private void ReadEquality(OriginInference inference, BoundOrigin variable)
    {
        var apart = false;
        for (var i = inference.NextPartner(variable, 0, out var one); i >= 0; i = inference.NextPartner(variable, i + 1, out one))
        {
            if (apart && this.IsBodyChain(one, one, inference.Use, inference.Bounds[i].Condition))
            {
                continue;
            }

            for (var j = inference.NextPartner(variable, i + 1, out var other); j >= 0; j = inference.NextPartner(variable, j + 1, out other))
            {
                if (this.EqualAtUse(inference, one, other, BorrowPattern.None))
                {
                    continue;
                }

                if (!apart)
                {
                    apart = true;
                    inference.Apart.Add(variable);
                }

                var condition = inference.Bounds[i].Condition | inference.Bounds[j].Condition;
                if (!this.IsBodyChain(one, other, inference.Use, condition) && (condition.IsNone || !this.EqualAtUse(inference, one, other, condition)))
                {
                    inference.Marked.Add(variable);
                    return;
                }
            }

            if (!apart)
            {
                return; // Each equals the first.
            }
        }
    }

    private bool EqualAtUse(OriginInference inference, BoundOrigin one, BoundOrigin other, BorrowPattern condition)
        => this.ProvesOriginOutlives(one, other, inference.Use, this.formingBody, inference.Comparison, new(condition)) && this.ProvesOriginOutlives(other, one, inference.Use, this.formingBody, inference.Comparison, new(condition));

    // The value that the fixed partners of one equality give, null for none. SPEC 15.3.6, 15.6.1: they are
    // equal, so which of them is the value never depends on which input states it first. An Origin that holds no region of the body is the
    // value and a region alone is checked against it, and that region is the value before a meet that holds one, whose other operands'
    // relations to it are rows of their own. Where no region stands alone, such a meet is the value before one that holds none: it alone
    // says what its region is equal to. The fits and the checks owe that they are equal.
    private BoundOrigin? EqualityValue(List<BoundOrigin> partners)
    {
        var (exact, region, meet) = ((BoundOrigin?)null, (BoundOrigin?)null, (BoundOrigin?)null);
        foreach (var partner in partners)
        {
            ref var first = ref RegionIn(partner, this.formingBody) ? ref region : ref NamesBodyRegion(partner, this.formingBody) ? ref meet : ref exact;
            first ??= partner;
        }

        return region is null ? meet ?? exact : exact ?? region;
    }

    // Writes OriginInference.Fixed from the variables whose partners are apart, each class once.
    private void FixClasses(OriginInference inference)
    {
        foreach (var variable in inference.Apart)
        {
            if (!inference.Fixed.ContainsKey(variable))
            {
                inference.WalkClass(variable);
                var value = this.EqualityValue(inference.ClassPartners);
                foreach (var member in inference.ClassMembers)
                {
                    inference.Fixed.TryAdd(member, value);
                }
            }
        }
    }
}
