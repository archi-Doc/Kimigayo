// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

public partial class TypeDagScalingTest
{
    // SPEC 15.3.6 (PLAN G4100): an argument is compared with each application that the header states of the parameter's associated Type: n calls under m premises cost n times m, linear in each alone.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AStatedPartIsComparedOncePerPremise(bool premises)
    {
        var work = new[] { 16, 32, 64 }.Select(n => premises ? Work(8, n) : Work(n, 8)).ToArray();
        Assert.True(MirBorrowsTest.Grows(work, 2), string.Join(' ', work));

        static long Work(int calls, int premises)
        {
            var names = Enumerable.Range(0, premises).ToArray();
            var program = "contract Kind\n    associate Part{origin s}\n    func count(part: Self.Part{origin s}) -> i32\n" +
                $"func f<P>({string.Join(", ", names.Select(static i => $"r{i}: ref{{origin a{i}}}/i32"))}) -> i32\n    P is Kind\n" +
                string.Concat(names.Select(static i => $"    P.(Kind).Part{{a{i}}} is ref{{a{i}}}/i32\n")) +
                string.Concat(Enumerable.Range(0, calls).Select(static i => $"    let n{i} = P.count(r{i % 8})\n")) + "    return 0\npublic func main() => ()\n";
            var c = MinimalEmissionTest.Analyze(program);
            Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
            return c.Binding.RelationVisitWork;
        }
    }
}
