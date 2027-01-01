// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text;
using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Xunit;

namespace XunitTest;

// SPEC 23.2.2, 23.4: what a check leaves for questions about its sources.
public sealed class KeptAnalysisTest
{
    // A Faulted check may leave a compilation as well, of which nothing may be asked.
    [Theory]
    [InlineData(CheckOutcome.Completed, true)]
    [InlineData(CheckOutcome.Blocked, false)]
    [InlineData(CheckOutcome.Faulted, false)]
    public void OnlyACompletedCheckLeavesAnAnalysis(CheckOutcome outcome, bool left)
    {
        var context = new CheckContext(TestInputs.Disk()) { Compilation = Compilation.CreateForTest() };
        Assert.Equal(left, KeptAnalysis.Of(context, new(outcome, false, TestPresence.Unknown, [], [])) is not null);
    }

    // A question is a site of the compile stack (DECISIONS R4-M178): asked from a thread with an ordinary stack, as here, about a Type of 4,096 layers, it
    // ends the process without its hop.
    [Fact]
    public void AQuestionIsAskedOnTheCompileStack()
    {
        var input = Path.GetFullPath("deep.kimi");
        var inputs = new MemoryInputSource(new() { [input] = Encoding.UTF8.GetBytes(TypeHeightLimitTest.Doubling(12) + "func p(x: ref/D12<i32>.Item) => ()\n") });
        Assert.Null(Project.Load(Kimigayo.CreateSilent(), null, input, inputs, TargetProfile.Windows.Target, out var project));
        var context = new CheckContext(inputs, collectHover: true);
        var output = CheckService.Run(project!, TargetProfile.Windows.Target, CheckMode.Product, false, context, TestContext.Current.CancellationToken);
        Assert.Equal((null, "Hover depth limit exceeded"), KeptAnalysis.Of(context, output)!.Index());
    }
}
