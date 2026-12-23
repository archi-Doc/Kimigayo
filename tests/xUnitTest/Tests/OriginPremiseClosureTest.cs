// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Xunit;

namespace XunitTest;

public class OriginPremiseClosureTest
{
    // SPEC 15.3.6: the closure entails exactly what reflexivity, the maximality of static, the meet laws, the premises and
    // transitivity derive, on every subset of the candidate premises of a small universe.
    [Fact]
    public void ClosureMatchesTheRuleOracleOnEverySmallGraph()
    {
        var a = Atom("a");
        var b = Atom("b");
        var c = Atom("c");
        BoundOrigin[] universe = [a, b, c, Meet(a, b), Meet(b, c), BoundOrigin.Static];
        var candidates = new List<(int Longer, int Shorter)>();
        for (var i = 0; i < 4; i++)
        {
            for (var j = 0; j < 4; j++)
            {
                if (i != j)
                {
                    candidates.Add((i, j));
                }
            }
        }

        var closure = new OriginPremiseClosure();
        var premises = new List<(int Longer, int Shorter)>();
        for (var subset = 0; subset < 1 << candidates.Count; subset++)
        {
            premises.Clear();
            for (var i = 0; i < candidates.Count; i++)
            {
                if ((subset & (1 << i)) != 0)
                {
                    premises.Add(candidates[i]);
                }
            }

            AssertMatchesOracle(closure, universe, premises);
        }
    }

    // SPEC 15.3.6: the same agreement on generated graphs with nested meets, static endpoints and equalities.
    [Fact]
    public void ClosureMatchesTheRuleOracleOnGeneratedGraphs()
    {
        var closure = new OriginPremiseClosure();
        for (var seed = 0; seed < 300; seed++)
        {
            var (universe, premises) = Generate(seed);
            AssertMatchesOracle(closure, universe, premises);
        }
    }

    // SPEC 15.3.6: a premise over a meet proves that meet without proving either operand.
    [Fact]
    public void ACompositePremiseProvesOnlyTheComposite()
    {
        var a = Atom("a");
        var b = Atom("b");
        var x = Atom("x");
        var ab = Meet(a, b);
        var entails = Entailments([x, a, b, ab], [(0, 3)]);
        Assert.True(entails[0, 3]);
        Assert.False(entails[0, 1]);
        Assert.False(entails[0, 2]);
    }

    // SPEC 15.3.6: a cycle with no supporting premise proves only its own members.
    [Fact]
    public void AnUnsupportedCycleAddsNothing()
    {
        var entails = Entailments([Atom("a"), Atom("b"), Atom("c")], [(0, 1), (1, 0)]);
        Assert.True(entails[0, 1]);
        Assert.True(entails[1, 0]);
        Assert.False(entails[0, 2]);
        Assert.False(entails[1, 2]);
    }

    // SPEC 15.3.3, 15.3.6: `a == b` supplies both directions, and each side then outlives what the other outlives.
    [Fact]
    public void EqualityProvidesBothDirections()
    {
        var entails = Entailments([Atom("a"), Atom("b"), Atom("c")], [(0, 1), (1, 0), (1, 2)]);
        Assert.True(entails[0, 1]);
        Assert.True(entails[1, 0]);
        Assert.True(entails[0, 2]);
        Assert.False(entails[2, 0]);
    }

    // SPEC 5.2.2, 15.2.3: a raw-borrow anchor outlives every Origin, and a meet keeps it, so the meet outlives what its other
    // operands outlive.
    [Fact]
    public void AnAnchorOutlivesEveryTargetInsideAMeet()
    {
        var anchor = new BoundOrigin(OriginKind.Anchor, name: "anchor");
        var x = Atom("x");
        var y = Atom("y");
        var entails = Entailments([anchor, x, y, Meet(anchor, x)], [(1, 2)]);
        Assert.True(entails[0, 2]);
        Assert.True(entails[3, 2]);
        Assert.False(entails[3, 0]);
        Assert.False(entails[2, 1]);
    }

    // SPEC 5.2.2, 15.2.3, 15.6.5 (PLAN G1968): an exclusive raw borrow's anchor outlives every Origin but `static` and one the premises put
    // there, a meet only where each operand is there; a meet with it outlives what its other operands outlive elsewhere.
    [Fact]
    public void AnExclusiveAnchorOutlivesEveryTargetNotAtStatic()
    {
        var anchor = new BoundOrigin(OriginKind.Anchor, slot: BoundOrigin.ExclusiveAnchorSlot, name: "anchor");
        var (x, y, z) = (Atom("x"), Atom("y"), Atom("z"));
        var universe = new[] { anchor, x, y, z, BoundOrigin.Static, Meet(anchor, x), Meet(x, y), Meet(x, z) };
        List<(int Longer, int Shorter)> premises = [(1, 4), (3, 1)]; // x outlives static, and z outlives x.
        var entails = Entailments(universe, premises);
        Assert.Equal([true, false, true, false, false, true, true, false], Enumerable.Range(0, universe.Length).Select(i => entails[0, i]));
        Assert.Equal((true, true), (entails[5, 2], entails[5, 6]));
        Assert.False(entails[5, 1]);
        AssertMatchesOracle(new OriginPremiseClosure(), universe, premises);
    }

    // SPEC 15.3.6's solver rules, 15.6.5 (PLAN G2377): an anchor's top reading is its own rule, I3 (OriginPremiseRule.Anchor): a request
    // that excludes it reaches no anchor, shared or exclusive, while `static` (I2) and a premise's edge still reach the target.
    [Theory]
    [InlineData(0)]
    [InlineData(BoundOrigin.ExclusiveAnchorSlot)]
    public void ARequestExcludingTheAnchorRuleReachesNoAnchor(int slot)
    {
        var closure = new OriginPremiseClosure();
        var anchor = closure.Node(new BoundOrigin(OriginKind.Anchor, slot: slot, name: "anchor"), out _);
        var (x, y, top) = (closure.Node(Atom("x"), out _), closure.Node(Atom("y"), out _), closure.Node(BoundOrigin.Static, out _));
        closure.AddEdge(y, x, OriginPremiseRule.Input, Binding.CaseSet(BorrowPattern.None, BorrowPattern.None));
        var every = Binding.CaseSet(BorrowPattern.None, BorrowPattern.None);
        var excluded = OriginPremiseRules.Of(OriginPremiseRule.Anchor);
        Assert.Equal((true, false), (closure.Entails(anchor, x, every) == OriginEntailment.Proven, closure.Entails(anchor, x, every, excluded) == OriginEntailment.Proven));
        Assert.Equal((true, true), (closure.Entails(top, x, every, excluded) == OriginEntailment.Proven, closure.Entails(y, x, every, excluded) == OriginEntailment.Proven));
    }

    // SPEC 15.4.3, 15.6.5 (PLAN G1968): x is at `static` where t is no borrow (its owner case) and n outlives x where s is one, so n is at
    // `static` in that case alone and bars an exclusive anchor; under one binder the two edges hold in no one case. Each edge names one
    // binder by its number; the condition names binder 1 or none (-1).
    [Theory]
    [InlineData(0, 1, -1, false)]
    [InlineData(0, 1, 1, true)]
    [InlineData(0, 0, -1, true)]
    public void AnExclusiveAnchorIsBarredWhereOneCaseHasEachEdge(int borrow, int owner, int condition, bool entailed)
    {
        var closure = new OriginPremiseClosure();
        var anchor = closure.Node(new BoundOrigin(OriginKind.Anchor, slot: BoundOrigin.ExclusiveAnchorSlot, name: "anchor"), out _);
        var (n, x, atStatic) = (closure.Node(Atom("n"), out _), closure.Node(Atom("x"), out _), closure.Node(BoundOrigin.Static, out _));
        closure.AddEdge(n, x, OriginPremiseRule.Input, Binding.CaseSet(BorrowPattern.Of(borrow), BorrowPattern.None));
        closure.AddEdge(x, atStatic, OriginPremiseRule.OwnerCase, Binding.CaseSet(BorrowPattern.None, BorrowPattern.Of(owner)));
        Assert.Equal(entailed, closure.Entails(anchor, n, Binding.CaseSet(condition < 0 ? BorrowPattern.None : BorrowPattern.Of(condition), BorrowPattern.None)) == OriginEntailment.Proven);
    }

    // RS-6b (the Close's case set (B, F) as Binding.CaseSet's (Fixed, Free); design §2 rule 4 (rv1)): x is at `static` where binder 0 is no
    // borrow (an OwnerCase edge, (∅, All & ~{0})), so a closure follows the edge only where each of its cases fixes binder 0 (F holds it) as
    // no borrow (the condition B lacks it): with F none (every case above B, a proof), binder 1 alone, or B holding binder 0, it does not.
    [Theory]
    [InlineData(-1, -1, false)]
    [InlineData(64, -1, true)]
    [InlineData(64, 0, false)]
    [InlineData(0, -1, true)]
    [InlineData(1, -1, false)]
    public void AnOwnerCaseEdgeHoldsWhereTheClosuresCasesFixItsBinder(int fixedBinders, int condition, bool entailed)
    {
        var closure = new OriginPremiseClosure();
        var (x, atStatic) = (closure.Node(Atom("x"), out _), closure.Node(BoundOrigin.Static, out _));
        closure.AddEdge(x, atStatic, OriginPremiseRule.OwnerCase, Binding.CaseSet(BorrowPattern.None, BorrowPattern.Of(0)));
        var cases = fixedBinders switch { < 0 => BorrowPattern.None, 64 => BorrowPattern.All, _ => BorrowPattern.Of(fixedBinders) };
        Assert.Equal(entailed, closure.Entails(x, atStatic, Binding.CaseSet(condition < 0 ? BorrowPattern.None : BorrowPattern.Of(condition), cases)) == OriginEntailment.Proven);
    }

    // M's o757 ruling 47 (SPEC 8.15.2, 15.6.1): a request in every case is proven where each case's edges prove it: x outlives y where binder 0
    // is no borrow by one edge (rule Associated) and where it is one by another (Input), both of which a single closure over every case
    // follows none of. Without the second it is not, nor where the excluded rule is the first's, in any part; a request in one case asks
    // its own edge alone. LastWork sums the request's closures.
    [Theory]
    [InlineData(true, false, -1, true, 3)]
    [InlineData(false, false, -1, false, 3)]
    [InlineData(true, true, -1, false, 2)]
    [InlineData(true, true, 0, true, 1)]
    public void ARequestInEveryCaseIsProvenByEachCasesEdges(bool borrowed, bool excluded, int condition, bool entailed, int closes)
    {
        var closure = new OriginPremiseClosure();
        var (x, y) = (closure.Node(Atom("x"), out _), closure.Node(Atom("y"), out _));
        closure.AddEdge(x, y, OriginPremiseRule.Associated, Binding.CaseSet(BorrowPattern.None, BorrowPattern.Of(0)));
        if (borrowed)
        {
            closure.AddEdge(x, y, OriginPremiseRule.Input, Binding.CaseSet(BorrowPattern.Of(0), BorrowPattern.None));
        }

        var cases = Binding.CaseSet(condition < 0 ? BorrowPattern.None : BorrowPattern.Of(condition), BorrowPattern.None);
        Assert.Equal(entailed, closure.Entails(x, y, cases, excluded ? OriginPremiseRules.Of(OriginPremiseRule.Associated) : default) == OriginEntailment.Proven);
        Assert.Equal(closes, closure.LastWork.Closes);
        Assert.Equal(BorrowPattern.Of(0), closure.OwnerCases);
    }

    // M's o757 ruling 47 (SPEC 8.15, 23.1.1): a chain of n links, each proven by one edge where its own binder is no borrow and by another where
    // it is one, is asked in each of its 2^n patterns within PairBinder.CaseBound (n = 6), and beyond it in none (n = 7), at one closure.
    [Theory]
    [InlineData(6, 2, 65)] // Proven
    [InlineData(7, 1, 1)] // Undecided
    public void ARequestIsAskedCaseByCaseWithinTheCaseBound(int links, int answer, int closes)
    {
        var closure = new OriginPremiseClosure();
        var nodes = Enumerable.Range(0, links + 1).Select(i => closure.Node(Atom($"x{i}"), out _)).ToArray();
        for (var i = 0; i < links; i++)
        {
            closure.AddEdge(nodes[i], nodes[i + 1], OriginPremiseRule.Associated, Binding.CaseSet(BorrowPattern.None, BorrowPattern.Of(i)));
            closure.AddEdge(nodes[i], nodes[i + 1], OriginPremiseRule.Input, Binding.CaseSet(BorrowPattern.Of(i), BorrowPattern.None));
        }

        Assert.Equal(answer, (int)closure.Entails(nodes[0], nodes[links], Binding.CaseSet(BorrowPattern.None, BorrowPattern.None)));
        Assert.Equal(closes, closure.LastWork.Closes);
    }

    // SPEC 8.15.2: a walk over the cases of some numbers (BorrowPattern.Next, and Before the other way) meets each case once and no pattern with both numbers of a
    // binder, from none to the last one, where each binder is a borrow if it can be; beside a case that fixes a binder it varies neither of its numbers.
    [Fact]
    public void AWalkOverCasesMeetsNoPairOfNumbers()
    {
        var (first, third) = (BorrowPattern.Of(0) | BorrowPattern.OtherOf(0), BorrowPattern.OtherOf(63));
        var within = first | BorrowPattern.Of(1) | third;
        var (up, down) = (new List<BorrowPattern> { BorrowPattern.None }, new List<BorrowPattern>());
        for (var k = BorrowPattern.None.Next(within); !k.IsNone; k = k.Next(within))
        {
            up.Add(k);
        }

        for (var k = BorrowPattern.None.Before(within); !k.IsNone; k = k.Before(within))
        {
            down.Insert(0, k);
        }

        Assert.Equal(12, up.Distinct().Count());
        Assert.Equal(up, down.Prepend(BorrowPattern.None));
        Assert.All(up, x => Assert.True(x.IsCase && x.PresentIn(within)));
        Assert.Equal(BorrowPattern.Of(0) | BorrowPattern.Of(1) | third, up[^1]);
        Assert.Equal(BorrowPattern.Of(1) | third, BorrowPattern.OtherOf(0).Beside(within));
    }

    // SPEC 8.15.2, 23.1.1 (PLAN G2957): a binder's two numbers stand together in no case (BorrowPattern.IsCase), so a split of n binders with both and `links` with one has 3^n * 2^links
    // patterns: that is what the case bound counts and what is closed (54 of 128 for three and one, within it; 162 for four and one, beyond it, at one closure), and a pattern that is no case
    // is not asked.
    [Theory]
    [InlineData(1, 1, true, 2, 7)] // Proven
    [InlineData(1, 1, false, 0, 5)] // Unproven
    [InlineData(3, 1, true, 2, 55)] // Proven
    [InlineData(4, 1, true, 1, 1)] // Undecided
    public void AnExcludedPairIsNoCaseOfARequest(int pairs, int links, bool borrowed, int answer, int closes)
    {
        var closure = new OriginPremiseClosure();
        var (x, y) = (closure.Node(Atom("x"), out _), closure.Node(Atom("y"), out _));
        for (var i = 0; i < pairs; i++)
        {
            var both = BorrowPattern.Of(links + i) | BorrowPattern.OtherOf(links + i);
            closure.AddEdge(x, y, OriginPremiseRule.Associated, Binding.CaseSet(BorrowPattern.None, both));
        }

        for (var i = 0; i < links; i++)
        {
            closure.AddEdge(x, y, OriginPremiseRule.Associated, Binding.CaseSet(BorrowPattern.None, BorrowPattern.Of(i)));
            if (borrowed)
            {
                closure.AddEdge(x, y, OriginPremiseRule.Input, Binding.CaseSet(BorrowPattern.Of(i), BorrowPattern.None));
            }
        }

        Assert.Equal(answer, (int)closure.Entails(x, y, Binding.CaseSet(BorrowPattern.None, BorrowPattern.None)));
        Assert.Equal(closes, closure.LastWork.Closes);
    }

    // SPEC 8.15.2, 23.1.1 (PLAN G2957): a premise of a binder without a number (PairBinder.Bit All) holds in no case that a request names, so a relation that it would prove is a
    // limit, in a part of a split too; one that only another binder's borrow case proves stays unproven beside it.
    [Theory]
    [InlineData(true, false, 1)] // Undecided
    [InlineData(true, true, 1)]
    [InlineData(false, false, 0)] // Unproven
    [InlineData(false, true, 0)]
    public void APremiseOfABinderWithoutANumberLeavesItsRelationUndecided(bool proves, bool split, int answer)
    {
        var closure = new OriginPremiseClosure();
        var (x, y, z) = (closure.Node(Atom("x"), out _), closure.Node(Atom("y"), out _), closure.Node(Atom("z"), out _));
        closure.AddEdge(proves ? x : z, y, OriginPremiseRule.Input, Binding.CaseSet(BorrowPattern.All, BorrowPattern.None));
        closure.AddEdge(x, y, OriginPremiseRule.Input, Binding.CaseSet(BorrowPattern.Of(0), BorrowPattern.None));
        if (split)
        {
            closure.AddEdge(x, y, OriginPremiseRule.Associated, Binding.CaseSet(BorrowPattern.None, BorrowPattern.Of(1)));
        }

        Assert.Equal(answer, (int)closure.Entails(x, y, Binding.CaseSet(BorrowPattern.None, BorrowPattern.None)));
    }

    // RS-6b (design §2 rule 4 (rv1) C1): a case set is over every bit a Condition can carry, so an edge whose Condition names a binder no
    // other edge or closure varies (binder 9) holds in the proof closure that borrows it (B = {9}, F none) and in no closure without it.
    [Theory]
    [InlineData(9, true)]
    [InlineData(-1, false)]
    [InlineData(1, false)]
    public void AnEdgeOfABinderNothingElseVariesHoldsWhereTheClosureBorrowsIt(int condition, bool entailed)
    {
        var closure = new OriginPremiseClosure();
        var (n, x) = (closure.Node(Atom("n"), out _), closure.Node(Atom("x"), out _));
        closure.AddEdge(n, x, OriginPremiseRule.Input, Binding.CaseSet(BorrowPattern.Of(9), BorrowPattern.None));
        Assert.Equal(entailed, closure.Entails(n, x, Binding.CaseSet(condition < 0 ? BorrowPattern.None : BorrowPattern.Of(condition), BorrowPattern.None)) == OriginEntailment.Proven);
    }

    // RS-6b (design §2 rules 4 and 5 (rv1) C1): a case set fixes as no borrow only its fixed binders outside its borrows (the bits
    // OutlivesWhere reads an entry absent by), never a bit of a binder no case varies: a proof's CaseSet(B, None) none, so an entry of any
    // Condition is asked at B | c; AtStatic's CaseSet(B, All) every bit outside B; a class's CaseSet(B, F) F outside B. A program cannot
    // name such a bit: a Closure's VaryingBinders hold its enclosing binders (Binding.PairBinders walks the scope chain), and a binder
    // admitting only borrows writes Condition None.
    [Fact]
    public void ACaseSetFixesAsNoBorrowOnlyItsFixedBindersOutsideItsBorrows()
    {
        var (b, f) = (BorrowPattern.Of(1), BorrowPattern.Of(1) | BorrowPattern.Of(2));
        Assert.True(OwnerFixed(Binding.CaseSet(b, BorrowPattern.None)).IsNone);
        Assert.Equal(BorrowPattern.All.Less(b), OwnerFixed(Binding.CaseSet(b, BorrowPattern.All)));
        Assert.Equal(BorrowPattern.Of(2), OwnerFixed(Binding.CaseSet(b, f)));

        static BorrowPattern OwnerFixed((BorrowPattern Fixed, BorrowPattern Free) cases) => BorrowPattern.All.Less(cases.Fixed | cases.Free);
    }

    // SPEC 15.3.6 (PLAN G2519): a node interned after a closure has no edge, so it outlives the closure's target by the rules needing none:
    // a meet each of whose operands does (one, nested or with `static`), and `static`; a fresh atom does not. A node the closure saw gets
    // the closure's own answer, and the copied marks are not written.
    [Fact]
    public void ANodeInternedAfterAClosureOutlivesItsTargetByTheRulesNeedingNoEdge()
    {
        var closure = new OriginPremiseClosure();
        var (u, x, y, z) = (Atom("u"), Atom("x"), Atom("y"), Atom("z"));
        var (nu, nx, ny, nz) = (closure.Node(u, out _), closure.Node(x, out _), closure.Node(y, out _), closure.Node(z, out _));
        var early = closure.Node(Meet(x, z), out _);
        var every = Binding.CaseSet(BorrowPattern.None, BorrowPattern.None);
        closure.AddEdge(nx, nu, OriginPremiseRule.Declaration, every);
        closure.AddEdge(ny, nu, OriginPremiseRule.Declaration, every);
        closure.Close(nu, -1, every);
        var marks = Enumerable.Range(0, closure.NodeCount).Select(n => closure.Reached(n) ? 7 : 0).ToArray();
        var copy = marks.ToArray();
        var late = new[] { Meet(x, y), Meet(Meet(x, y), BoundOrigin.Static), Meet(x, z), BoundOrigin.Static, Atom("w") };
        var answers = late.Select(origin => closure.Outlives(closure.Node(origin, out _), marks, 7)).ToArray();
        Assert.Equal(new[] { true, true, false, true, false }, answers);
        Assert.Equal((true, true, false, false), (closure.Outlives(nx, marks, 7), closure.Outlives(ny, marks, 7), closure.Outlives(nz, marks, 7), closure.Outlives(early, marks, 7)));
        Assert.Equal(copy, marks);
    }

    // SPEC 15.3.6: adding a premise never removes an entailment.
    [Fact]
    public void AddingAPremiseIsMonotone()
    {
        for (var seed = 0; seed < 200; seed++)
        {
            var (universe, premises) = Generate(seed);
            var before = Entailments(universe, premises);
            var random = new Random(seed + 10_000);
            premises.Add((random.Next(universe.Length), random.Next(universe.Length)));
            var after = Entailments(universe, premises);
            for (var i = 0; i < universe.Length; i++)
            {
                for (var j = 0; j < universe.Length; j++)
                {
                    Assert.True(!before[i, j] || after[i, j], $"seed {seed}: {universe[i]} >= {universe[j]}");
                }
            }
        }
    }

    // SPEC 15.3.6: permuting or duplicating premises changes no entailment.
    [Fact]
    public void PremiseOrderAndDuplicatesChangeNothing()
    {
        for (var seed = 0; seed < 200; seed++)
        {
            var (universe, premises) = Generate(seed);
            var expected = Entailments(universe, premises);
            var shuffled = new List<(int Longer, int Shorter)>(premises);
            shuffled.AddRange(premises);
            new Random(seed + 20_000).Shuffle(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(shuffled));
            AssertSameEntailments(expected, Entailments(universe, shuffled));
        }
    }

    // PLAN G74: the same graph yields the same witnesses and work, and each witness leads back to the target or a top seed.
    [Fact]
    public void WitnessesAndWorkAreDeterministic()
    {
        var first = new OriginPremiseClosure();
        var second = new OriginPremiseClosure();
        for (var seed = 0; seed < 100; seed++)
        {
            var (universe, premises) = Generate(seed);
            var left = Build(first, universe, premises);
            var right = Build(second, universe, premises);
            for (var l = 0; l < universe.Length; l++)
            {
                for (var s = 0; s < universe.Length; s++)
                {
                    var entailed = first.Entails(left[l], left[s], Binding.CaseSet(BorrowPattern.None, BorrowPattern.None));
                    Assert.Equal(entailed, second.Entails(right[l], right[s], Binding.CaseSet(BorrowPattern.None, BorrowPattern.None)));
                    Assert.Equal(first.LastWork, second.LastWork);
                    if (entailed != OriginEntailment.Proven)
                    {
                        continue;
                    }

                    var steps = 0;
                    var node = left[l];
                    for (var other = right[l]; first.ReachedFrom(node) >= 0; node = first.ReachedFrom(node), other = second.ReachedFrom(other), steps++)
                    {
                        Assert.Equal(first.ReachedRule(node), second.ReachedRule(other));
                        Assert.True(steps < first.NodeCount);
                    }

                    Assert.True(node == left[s] ? first.ReachedRule(node) == OriginPremiseRule.Target : first.ReachedRule(node) == OriginPremiseRule.Top);
                }
            }
        }
    }

    // SPEC 15.3.6: Origin identity belongs to its binder: renaming every atom consistently changes no entailment, and two atoms
    // with the same spelling stay distinct.
    [Fact]
    public void RenamingIsInvariantAndSpellingIsNotIdentity()
    {
        for (var seed = 0; seed < 100; seed++)
        {
            var (universe, premises) = Generate(seed);
            var renamed = Rename(universe);
            AssertSameEntailments(Entailments(universe, premises), Entailments(renamed, premises));
        }

        var a1 = Atom("a");
        var a2 = Atom("a");
        var entails = Entailments([a1, a2, Atom("x")], [(0, 2)]);
        Assert.True(entails[0, 2]);
        Assert.False(entails[1, 2]);
    }

    // SPEC 15.3.6: meets are idempotent, commutative and associative: equal meets outlive and are outlived by the same Origins.
    [Fact]
    public void MeetNormalizationChangesNothing()
    {
        var a = Atom("a");
        var b = Atom("b");
        var c = Atom("c");
        var x = Atom("x");
        BoundOrigin[] universe = [a, b, c, x, Meet(a, b), Meet(b, a), Meet(a, a), Meet(Meet(a, b), c), Meet(a, Meet(b, c)), Meet(a, b, c), BoundOrigin.Static];
        (int Same, int As)[] equal = [(5, 4), (6, 0), (8, 7), (9, 7)];
        for (var seed = 0; seed < 200; seed++)
        {
            var random = new Random(seed);
            var premises = new List<(int Longer, int Shorter)>();
            for (var i = random.Next(6); i >= 0; i--)
            {
                premises.Add((random.Next(4), random.Next(4)));
            }

            var entails = Entailments(universe, premises);
            foreach (var (same, @as) in equal)
            {
                for (var i = 0; i < universe.Length; i++)
                {
                    Assert.Equal(entails[@as, i], entails[same, i]);
                    Assert.Equal(entails[i, @as], entails[i, same]);
                }
            }
        }
    }

    // PLAN G74: a warm closure allocates nothing.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void AWarmClosureAllocatesNothing()
    {
        var (universe, premises) = Generate(7);
        var closure = new OriginPremiseClosure();
        Assert.Equal(0, AllocationMeasurement.Measure(Run));

        void Run()
        {
            closure.Clear();
            for (var i = 0; i < universe.Length; i++)
            {
                closure.Node(universe[i], out _);
            }

            for (var i = 0; i < premises.Count; i++)
            {
                closure.AddEdge(closure.Node(universe[premises[i].Longer], out _), closure.Node(universe[premises[i].Shorter], out _), OriginPremiseRule.Declaration, Binding.CaseSet(BorrowPattern.None, BorrowPattern.None));
            }

            for (var i = 0; i < closure.NodeCount; i++)
            {
                closure.Entails(0, i, Binding.CaseSet(BorrowPattern.None, BorrowPattern.None));
            }
        }
    }

    private static BoundOrigin Atom(string name) => new(OriginKind.Parameter, name: name);

    private static BoundOrigin Meet(params BoundOrigin[] operands) => new(OriginKind.Intersection, operands: operands);

    private static int[] Build(OriginPremiseClosure closure, BoundOrigin[] universe, List<(int Longer, int Shorter)> premises)
    {
        closure.Clear();
        var nodes = new int[universe.Length];
        for (var i = 0; i < universe.Length; i++)
        {
            nodes[i] = closure.Node(universe[i], out _);
        }

        foreach (var (longer, shorter) in premises)
        {
            closure.AddEdge(nodes[longer], nodes[shorter], OriginPremiseRule.Declaration, Binding.CaseSet(BorrowPattern.None, BorrowPattern.None));
        }

        return nodes;
    }

    private static bool[,] Entailments(BoundOrigin[] universe, List<(int Longer, int Shorter)> premises)
    {
        var closure = new OriginPremiseClosure();
        var nodes = Build(closure, universe, premises);
        var entails = new bool[universe.Length, universe.Length];
        for (var l = 0; l < universe.Length; l++)
        {
            for (var s = 0; s < universe.Length; s++)
            {
                entails[l, s] = closure.Entails(nodes[l], nodes[s], Binding.CaseSet(BorrowPattern.None, BorrowPattern.None)) == OriginEntailment.Proven;
                var (_, insertions, activations, decrements) = closure.LastWork;
                Assert.True(insertions <= closure.NodeCount && activations <= closure.EdgeCount && decrements <= closure.MeetIncidences);
            }
        }

        return entails;
    }

    private static void AssertSameEntailments(bool[,] expected, bool[,] actual)
    {
        for (var i = 0; i < expected.GetLength(0); i++)
        {
            for (var j = 0; j < expected.GetLength(1); j++)
            {
                Assert.Equal(expected[i, j], actual[i, j]);
            }
        }
    }

    private static void AssertMatchesOracle(OriginPremiseClosure closure, BoundOrigin[] universe, List<(int Longer, int Shorter)> premises)
    {
        var expected = Oracle(universe, premises);
        var nodes = Build(closure, universe, premises);
        for (var l = 0; l < universe.Length; l++)
        {
            for (var s = 0; s < universe.Length; s++)
            {
                if ((closure.Entails(nodes[l], nodes[s], Binding.CaseSet(BorrowPattern.None, BorrowPattern.None)) == OriginEntailment.Proven) != expected[l, s])
                {
                    Assert.Fail($"{universe[l]} >= {universe[s]}: oracle {expected[l, s]} under [{string.Join(", ", premises.Select(x => $"{universe[x.Longer]} >= {universe[x.Shorter]}"))}]");
                }

                var (_, insertions, activations, decrements) = closure.LastWork;
                Assert.True(insertions <= closure.NodeCount && activations <= closure.EdgeCount && decrements <= closure.MeetIncidences);
            }
        }
    }

    // SPEC 15.3.6, written from the rules alone: the least relation over the universe closed under reflexivity, the maximality
    // of static and anchors, `operand >= meet`, `meet >= x` when every operand outlives x, the premises and transitivity; then, read after
    // that fixed point, an exclusive anchor outlives what is not at static, and the relation is closed again.
    private static bool[,] Oracle(BoundOrigin[] universe, List<(int Longer, int Shorter)> premises)
    {
        var n = universe.Length;
        var r = new bool[n, n];
        var atStatic = Array.IndexOf(universe, BoundOrigin.Static);
        Close(static (_, _) => false);
        var barred = Enumerable.Range(0, n).Select(y => atStatic >= 0 && r[y, atStatic]).ToArray();
        Close((x, y) => universe[x].Exclusive && !barred[y]);
        return r;

        void Close(Func<int, int, bool> exclusive)
        {
            var changed = true;
            while (changed)
            {
                changed = false;
                for (var x = 0; x < n; x++)
                {
                    Set(x, x);
                    for (var y = 0; y < n; y++)
                    {
                        if (universe[x].Kind == OriginKind.Static || universe[x] is { Kind: OriginKind.Anchor, Exclusive: false } || exclusive(x, y))
                        {
                            Set(x, y);
                        }

                        if (universe[x].Kind == OriginKind.Intersection && universe[x].Operands.All(o => r[Array.IndexOf(universe, o), y]))
                        {
                            Set(x, y);
                        }
                    }

                    foreach (var operand in universe[x].Operands)
                    {
                        Set(Array.IndexOf(universe, operand), x);
                    }
                }

                foreach (var (longer, shorter) in premises)
                {
                    Set(longer, shorter);
                }

                for (var i = 0; i < n; i++)
                {
                    for (var j = 0; j < n; j++)
                    {
                        for (var k = 0; r[i, j] && k < n; k++)
                        {
                            if (r[j, k])
                            {
                                Set(i, k);
                            }
                        }
                    }
                }
            }

            void Set(int longer, int shorter)
            {
                if (!r[longer, shorter])
                {
                    r[longer, shorter] = true;
                    changed = true;
                }
            }
        }
    }

    // Atoms, meets over atoms and earlier meets, static, and premises among them, two of them equalities.
    private static (BoundOrigin[] Universe, List<(int Longer, int Shorter)> Premises) Generate(int seed)
    {
        var random = new Random(seed);
        var universe = new List<BoundOrigin>();
        for (var i = 3 + random.Next(5); i > 0; i--)
        {
            universe.Add(Atom("a" + universe.Count));
        }

        for (var i = random.Next(4); i > 0; i--)
        {
            var operands = new BoundOrigin[2 + random.Next(2)];
            for (var j = 0; j < operands.Length; j++)
            {
                operands[j] = universe[random.Next(universe.Count)];
            }

            universe.Add(Meet(operands));
        }

        universe.Add(BoundOrigin.Static);
        var premises = new List<(int Longer, int Shorter)>();
        for (var i = random.Next(12); i > 0; i--)
        {
            premises.Add((random.Next(universe.Count), random.Next(universe.Count)));
        }

        for (var i = 0; i < 2 && universe.Count > 1; i++)
        {
            var x = random.Next(universe.Count);
            var y = random.Next(universe.Count);
            premises.Add((x, y));
            premises.Add((y, x));
        }

        return (universe.ToArray(), premises);
    }

    // Fresh atoms with the same spellings, and the meets rebuilt over them.
    private static BoundOrigin[] Rename(BoundOrigin[] universe)
    {
        var renamed = new BoundOrigin[universe.Length];
        for (var i = 0; i < universe.Length; i++)
        {
            var origin = universe[i];
            renamed[i] = origin.Kind switch
            {
                OriginKind.Intersection => Meet(origin.Operands.Select(o => renamed[Array.IndexOf(universe, o)]).ToArray()),
                OriginKind.Static => origin,
                _ => Atom(origin.Name),
            };
        }

        return renamed;
    }
}
