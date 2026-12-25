// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Lexing;
using Kimi.Compiler.Parsing;
using Verification;
using Xunit;

namespace XunitTest;

// PLAN G74 U5: premise environments live for one proof request. Their storage is reused, keeps no Origin, Type or syntax
// reference between requests, and its capacity is the largest environment it has held, so edits and repeated analyses neither
// see stale premises nor grow it.
public class OriginPremiseLifecycleTest
{
    // SPEC 15.3.3, 15.3.6: removing a clause the body needs makes its relation unproven, and restoring it proves the relation
    // again with the same obligations and verdicts; storage after each analysis holds no reference and does not grow.
    [Fact]
    public void RemovingAndRestoringAClauseChangesOnlyItsJudgment()
    {
        var source = OriginProofWorkloads.Create("proven", 4);
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
        var obligations = c.Binding.Obligations.Count;
        var storage = c.Binding.OriginPremiseStorage;
        Assert.False(storage.Retains);

        var function = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "g");
        var clause = Clause(source, function, "origin a outlives x");
        var edited = source.Replace("origin a outlives x", "origin b outlives a", StringComparison.Ordinal);
        var donor = MinimalEmissionTest.Analyze(edited);
        var replacement = Clause(edited, KotoTree.Walk(donor.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "g"), "origin b outlives a");
        var reader = new TokenReader(replacement.CodeContext, string.Empty, []);
        var placeholder = new OriginRelationKoto(
            ref reader,
            default,
            new CodeBlockKoto(replacement.CodeContext),
            new CodeBlockKoto(replacement.CodeContext),
            equality: true);
        ParseTestHelper.Detach(replacement, placeholder);
        for (var i = 0; i < 3; i++)
        {
            Assert.True(KotoHelper.Replace(clause.Parent!, clause, replacement));
            Reanalyze(c);
            Assert.Contains(DiagnosticCode.UnprovenOriginRelation_Kd, c.Binding.Issues.Select(static x => x.Code).Concat(c.Problems.Select(static x => x.Code)));
            Assert.Equal((storage.Environments, storage.Nodes, storage.Edges, false), c.Binding.OriginPremiseStorage);

            Assert.True(KotoHelper.Replace(replacement.Parent!, replacement, clause));
            Reanalyze(c);
            Assert.True(c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
            Assert.Equal(obligations, c.Binding.Obligations.Count);
            Assert.Equal((storage.Environments, storage.Nodes, storage.Edges, false), c.Binding.OriginPremiseStorage);
        }
    }

    // SPEC 15.3.6: each Compilation proves from its own premises; alternating an accepted and a rejected program, and a large one
    // before a small one, changes neither result: check's verdict (R6-check H5) and the rejected one's Binding record.
    [Fact]
    public void CompilationsKeepTheirOwnPremises()
    {
        var accepted = MinimalEmissionTest.Analyze(OriginProofWorkloads.Create("valid", 16));
        var rejected = MinimalEmissionTest.Analyze(OriginProofWorkloads.Create("composite", 16));
        var small = MinimalEmissionTest.Analyze(OriginProofWorkloads.Create("proven", 1));
        for (var i = 0; i < 3; i++)
        {
            foreach (var (c, valid) in new[] { (accepted, true), (rejected, false), (small, true) })
            {
                Reanalyze(c);
                Assert.Equal(valid, c.Accepts);
                // R7-O1 H: A5's records (Binding judges no body relation), one per failing operand of the composite join (Q13 rule 3).
                Assert.Equal(valid ? [] : [DiagnosticCode.UnprovenOriginRelation_Kd, DiagnosticCode.UnprovenOriginRelation_Kd], c.Problems.Select(static x => x.Code));
                Assert.False(c.Binding.OriginPremiseStorage.Retains);
            }
        }

        Assert.True(small.Binding.OriginPremiseStorage.Nodes <= accepted.Binding.OriginPremiseStorage.Nodes);
    }

    // PLAN G74 U5: warm Binding and ownership analysis of the workload families, accepted and rejected, allocate nothing.
    [Trait("Purpose", "Allocation")]
    [Theory]
    [InlineData("valid")]
    [InlineData("composite")]
    [InlineData("proven")]
    [InlineData("result")]
    [InlineData("chain-broken")]
    public void WarmProofAllocatesNothing(string family)
    {
        var c = MinimalEmissionTest.Analyze(OriginProofWorkloads.Create(family, 8));
        Reanalyze(c);
        Assert.Equal(0, AllocationMeasurement.Measure(() => c.Bind()));
        Assert.Equal(0, AllocationMeasurement.Measure(() => c.Analyze()));
    }

    // SPEC 15.3.6: each declaration's Origins are judged from its own premises, and an environment gives way to later ones, so the
    // environments that a Compilation retains do not grow with the declarations that state an Origin. Both programs state more than a session
    // holds (Binding's OriginPremiseSession.Kept, sixteen), so each has filled it.
    [Fact]
    public void RetainedEnvironmentsDoNotGrowWithTheDeclarations()
    {
        Assert.Equal(Environments(32), Environments(128));

        static int Environments(int count)
        {
            var c = MinimalEmissionTest.Analyze(
                "struct View<T> {a, b}\n    let first: ref/T during a\n    let second: ref/T during b\n" +
                string.Concat(Enumerable.Range(0, count).Select(static i =>
                    $"func f{i}(x: View<i32>{{v}}, y: ref/(ref/i32 during a) during b)\n    origin v.a == a\n    origin v.b == b\n    origin a outlives b\n    ()\n")));
            Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
            return c.Binding.OriginPremiseStorage.Environments;
        }
    }

    private static void Reanalyze(Compilation c)
    {
        c.Bind();
        c.Binding.CheckStartup(OutputKind.Application);
        c.Analyze();
    }

    private static OriginRelationKoto Clause(string source, FunctionKoto function, string text)
        => KotoTree.Walk(function).OfType<OriginRelationKoto>().Single(x => source.Substring(x.Span.Start, x.Span.Length).Contains(text["origin ".Length..], StringComparison.Ordinal));
}
