// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

public partial class TypeDagScalingTest
{
    // R7-C2e2 e2-3b-cached (the cut's delta review X1, e2 ruling 84; DECISIONS BU-19, BU-64): a requirement's evidence keeps a projection
    // its route holds pending in the image it reads (SPEC 8.3.3 Finality), so the proof normalization walks that image; it normalizes each
    // distinct part once per query, linear in a diamond chain of N cached bindings over such a bottom (`Box<S>.(K).X`, Box's `T is C`
    // resting on `S is C`), whose paths are 2^N as a tree. Valid by SPEC 8.6.3: P is M unconditionally, so `Item is M` reads no part of P.
    // O-639 (e) U6 c2: the subject moved. J1 reads the image as ContractType answers it, each distinct part once per query (contractParts),
    // so the row measures ContractPartWork; it grows with N (w10 < w20), so the row cannot pass on an empty measure (OE-75 For F 3 (a)).
    [Fact]
    public void AProofNormalizesEachDistinctPartOnce()
    {
        var (w10, w20, w30) = (Work(10), Work(20), Work(30));
        Assert.True(w10 < w20 && w30 - w20 <= 2 * (w20 - w10), $"{w10} at 10, {w20} at 20, {w30} at 30");

        static int Work(int n)
        {
            var c = MinimalEmissionTest.Analyze(HeldDiamond(n) + "public func main() -> ()\n    return\n");
            Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
            return c.Binding.ContractPartWork;
        }

        static string HeldDiamond(int n)
            => "contract M\ncontract K\n    associate X\ncontract D\n    associate Y\ncontract C\n    associate Item is M\nstruct R\n    Self is M\n" +
                "struct P<A, B>\n    Self is M\nstruct Box<T>\n    T is C\n    Self is K\n    associate K.X is R\n" +
                "struct L0\n    Self is D\n    associate D.Y is P<Box<S>.(K).X, Box<S>.(K).X>\n" +
                string.Concat(Enumerable.Range(1, n).Select(static k => $"struct L{k}\n    Self is D\n    associate D.Y is P<L{k - 1}.(D).Y, L{k - 1}.(D).Y>\n")) +
                $"struct S\n    Self is C\n    associate C.Item is L{n}.(D).Y\n";
    }

    // SPEC 15.3.4: of n premises that each quantify an Origin, n uses of their declaration ask n x n questions. The premise that is the question itself is
    // found by reference, over a wrapper once the question is normalized, and one whose subject ends elsewhere compares with none: a question normalizes
    // its own parts, never each premise's (Binding.BeyondPremises), so the work follows the questions.
    [Theory]
    [InlineData("T{0}", true)]
    [InlineData("Wr<T{0}>", true)]
    [InlineData("Fixd<T{0}>", false)]
    public void AQuestionForEveryChoiceIsNormalizedOnce(string argument, bool proven)
    {
        var (w5, w10, w20) = (Work(5), Work(10), Work(20));
        Assert.True(w5 < w10 && w20 - w10 <= 5 * (w10 - w5), $"{w5} at 5, {w10} at 10, {w20} at 20");

        int Work(int n)
        {
            string Each(string part, string between) => string.Join(between, Enumerable.Range(0, n).Select(i => string.Format(part, i)));
            var c = MinimalEmissionTest.Analyze(
                "struct Cur {origin at}\n    public let item: ref{at}/i32\ncontract Fm\n    associate V{origin a}\n" +
                "struct Wr<T>\n    T is Fm\n    Self is Fm\n    associate V{origin a} is T.(Fm).V{a}\nstruct Fixd<T>\n    Self is Fm\n    associate V{_} is Cur{static}\n" +
                $"struct R<{Each("T{0}", ", ")}>\n{Each("    T{0} is Fm\n    T{0}.(Fm).V{{j{0}}} is Cur{{origin j{0}}}\n", string.Empty)}" +
                $"    public func m(self: ref/Self, {Each($"o{{0}}: ref/R<{Each(argument, ", ")}>", ", ")}) -> i32 => 0\npublic func main() => ()\n");
            Assert.Equal(proven, c.Binding.Result.IsComplete);
            return c.Binding.ContractPartWork;
        }
    }
}
