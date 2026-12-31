// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// SPEC 15.3.4, 8.5.4, 8.2.3 (PLAN G3943): a member's clause that names an input (`{v}`) asks the Type of that input before the associated Types have their values. The header alone gives
// the Type its form, `ref{v}/i32` for `ref/E.(C).X`, so the argument gives `v` its Origin. Fail-before: InternalInvariant_Kd at the call, also before a call opened its callee's Origins
// first where a row says "older"; UnprovenOriginRelation_Kd in a group.
public partial class CallOriginRelationTest
{
    private const string Named =
        """
        contract C
            associate X
        contract Has<T>
            func has(self: ref/Self, x: T) -> i32
        struct E
            Self is C
            associate C.X is i32
        struct W {origin o}
            Self is Has<ref{o}/i32>
            let one: ref{o}/i32
            public init(one: ref{o}/i32) => self.one = one
            public func has(self: ref/Self, x: ref{o}/i32) -> i32 => x@follow
        group U
            public func same(x: ref/i32) -> ref{x}/i32 => x
        group H
            public func apply<F, U>(f: F, v: ref/E.(C).X) -> U
                F is Callable<(ref{v}/i32) -> U>
                return f(v)
        struct D
            let n: i32
            public func apply<F, U>(f: F, v: ref/E.(C).X) -> U
                F is Callable<(ref{v}/i32) -> U>
                return f(v)
            public func both<F, G>(f: F, g: G, v: ref/E.(C).X, w: ref/E.(C).X) -> i32
                F is Callable<(ref{v}/i32, ref{w}/i32) -> i32>
                G is Callable<(ref{v}/i32) -> i32>
                return f(v, w) + g(v)
            public func write<F, U>(f: F, v: uniq/E.(C).X) -> U
                F is Callable<(uniq{v}/i32) -> U>
                return f(v)
            public func pick<P>(p: ref/P, v: ref/E.(C).X) -> i32
                P is Has<ref{v}/i32>
                return p.has(v)
            public func back<P>(p: ref/P, v: ref/E.(C).X) -> ref{v}/i32
                P is Has<ref{v}/i32>
                return v

        """;

    [Theory]
    [InlineData("a Closure", "n: ref/i32, m: ref/i32) -> ref{n}/i32", "return D.apply(func (x) -> ref/i32 => x, n)", "")]
    [InlineData("a Closure with a written input (older)", "n: ref/i32, m: ref/i32) -> ref{n}/i32", "return D.apply(func (x: ref/i32) -> ref/i32 => x, n)", "")]
    [InlineData("a function (older)", "n: ref/i32, m: ref/i32) -> ref{n}/i32", "return D.apply(U.same, n)", "")]
    [InlineData("a member of a group", "n: ref/i32, m: ref/i32) -> ref{n}/i32", "return H.apply(func (x) -> ref/i32 => x, n)", "")]
    [InlineData("two inputs and two clauses", "n: ref/i32, m: ref/i32) -> i32", "return D.both(func (x, y) -> i32 => x@follow + y@follow, func (x) -> i32 => x@follow, n, m)", "")]
    [InlineData("an exclusive input", "n: uniq/i32) -> ()", "return D.write(func (x) -> () => x@follow = 8, n)", "")]
    [InlineData("another number's Origin", "n: ref/i32, m: ref/i32) -> ref{m}/i32", "return D.apply(func (x) -> ref/i32 => x, n)", "UnprovenOriginRelation_Kd")]
    [InlineData("another Type", "n: ref/u8) -> i32", "return D.apply(func (x) -> i32 => 1, n)", "NoApplicableOverload_Kd")]
    public void AClauseThatNamesAnInputLeavesItsTypeToTheHeader(string gives, string signature, string call, string record)
        => CompilationTestHelper.AssertRecordsAtLines(
            gives, Named + $"struct Caller\n    let n: i32\n    public func e({signature}\n        {call}\npublic func main() => ()\n", record.Length == 0 ? string.Empty : $"{record}: {call}");

    // No callable stands in it: the clause asks a conformance at the argument's Origin. Fail-before: UnprovenConstraint_Kd for `pick`, InternalInvariant_Kd (older) for `back`.
    [Theory]
    [InlineData("n", "i32", "pick", "")]
    [InlineData("n", "ref{n}/i32", "back", "")]
    [InlineData("m", "i32", "pick", "UnprovenConstraint_Kd")]
    public void AClauseThatNamesAnInputAsksItsConformance(string origin, string result, string member, string record)
    {
        var program = Named + $"func e<P>(p: ref/P, n: ref/i32, m: ref/i32) -> {result}\n    P is Has<ref{{{origin}}}/i32>\n    return D.{member}(p, n)\npublic func main() => ()\n";
        CompilationTestHelper.AssertRecordsAtLines(member, program, record.Length == 0 ? string.Empty : $"{record}: return D.{member}(p, n)");
    }

    // SPEC 7.5, 8.3.3 Finality (guard): the clauses stand in any order, also beside an input whose Type a later one gives its meaning.
    [Theory]
    [InlineData("", "v: ref/T.X", "T.X is Copy", "return 1")]
    [InlineData("", "t: ref/T, v: ref/T.X", "T.X is i32", "return v@follow")]
    [InlineData("self: ref/Self, ", "t: ref/T, v: ref/T.X", "T.X is Copy", "let one = v@follow\n        return self.n")]
    public void AProjectionsClauseMayStandBeforeItsConformance(string self, string inputs, string clause, string body)
    {
        var program = $"contract C\n    associate X\nstruct Bag\n    let n: i32\n    public func f<T>({self}{inputs}) -> i32\n        {clause}\n        T is C\n        {body}\npublic func main() => ()\n";
        CompilationTestHelper.AssertRecordsAtLines(clause, program, string.Empty);
    }

    // A family that is specified wrongly: the clause's binding of the input leaves no application of it behind (a record more at the input), so the records are those without the clause's name.
    [Theory]
    [InlineData("ref{v}/i32")]
    [InlineData("ref/i32")]
    public void AnApplicationThatAClauseNamedIsJudgedOnce(string named)
    {
        var program = "contract L\n    associate V{origin p}\nstruct K {origin s}\n    Self is L\n    associate L.V{origin p} is ref{p}/ref{s}/i32 for ref{p}/Self\n    let a: ref{s}/i32\n" +
            $"struct D\n    let n: i32\n    public func apply<F>(f: F, k: ref/i32, v: ref/K{{k}}.(L).V{{k}}) -> ()\n        F is Callable<({named}) -> ()>\n        return\npublic func main() => ()\n";
        CompilationTestHelper.AssertRecordsAtLines(named, program, "InvalidAssociatedType_Kd: Self is L | InvalidConstraint_Kd: associate L.V{origin p} is ref{p}/ref{s}/i32 for ref{p}/Self");
    }

    // The clause's binding of the input goes whole: the header's records the projection's failure, once, and a second pass binds as the first.
    [Fact]
    public void AnInputThatAClauseNamedIsBoundOnce()
    {
        const string Input = "public func apply<F>(f: F, v: ref/G.(C).X) -> ()";
        CompilationTestHelper.AssertRecordsAtLines(
            "no conformance", $"contract C\n    associate X\nstruct G\n    let n: i32\nstruct D\n    let n: i32\n    {Input}\n        F is Callable<(ref{{v}}/i32) -> ()>\n        return\npublic func main() => ()\n", "UnsatisfiedConstraint_Kd: " + Input);
        var c = CompilationTestHelper.ParseSuccess(Named + "func e(n: ref/i32) -> ref{n}/i32 => D.apply(func (x) -> ref/i32 => x, n)\npublic func main() => ()\n");
        Assert.True(c.Bind().IsComplete && c.Bind().IsComplete);
    }

    [Fact]
    public void AnInputThatAClauseNamedIsReadAtRun()
    {
        var program = Named +
            """
            func pick(n: ref/i32) -> i32
                let w = W.init(n)
                return D.pick(w@ref, n)
            public func main()
                var n = 7
                let m = 30
                D.write(func (x) -> () => x@follow = 8, n@uniq)
                Console.writeLine("\(D.apply(func (x) -> ref/i32 => x, n@ref)@follow)")
                Console.writeLine("\(D.apply(U.same, n@ref)@follow)")
                Console.writeLine("\(D.both(func (x, y) -> i32 => x@follow + y@follow, func (x) -> i32 => x@follow, n@ref, m@ref))")
                Console.writeLine("\(pick(n@ref))")

            """;
        ScalarEmissionTest.EmitFixture("CallOriginNamedInput", program, "8\n8\n46\n8\n");
    }

    // SPEC 15.3.4, 7.5, 8.3.3 (PLAN G4244): the Name reaches the borrow layer that its input writes, whatever stands below it, so a clause may stand before what says that Type: the struct's own
    // conformance, which is registered after the first clauses, or another clause. Fail-before: InvalidConstraint_Kd at the clause and at the function.
    private const string Reached =
        """
        contract C
            associate X
        struct D
            Self is C
            associate C.X is i32
            public func apply<F, U>(f: F, v: ref/Self.X) -> U
                F is Callable<(ref{v}/i32) -> U>
                return f(v)
            public func grouped<F, U>(f: F, v: (ref/Self.X)) -> U
                F is Callable<(ref{v}/i32) -> U>
                return f(v)
            public func write<F, U>(f: F, v: uniq/Self.X) -> U
                F is Callable<(uniq{v}/i32) -> U>
                return f(v)
            public func shared<F, U> {origin a} (f: F, v: ref{a}/Self.X, w: ref{a}/i32) -> U
                F is Callable<(ref{v}/i32) -> U>
                return f(w)

        """;

    [Theory]
    [InlineData("n", "D.apply(func (x) -> ref/i32 => x, n)", "")]
    [InlineData("n", "D.grouped(func (x) -> ref/i32 => x, n)", "")]
    [InlineData("n", "D.shared(func (x) -> ref/i32 => x, n, n)", "")]
    [InlineData("m", "D.apply(func (x) -> ref/i32 => x, n)", "UnprovenOriginRelation_Kd")]
    public void AClauseNamesTheLayerOfAnInputWhoseTypeIsNotKnownYet(string origin, string call, string record)
        => CompilationTestHelper.AssertRecordsAtLines(
            call, Reached + $"func e(n: ref/i32, m: ref/i32) -> ref{{{origin}}}/i32\n    return {call}\npublic func main() => ()\n", record.Length == 0 ? string.Empty : $"{record}: return {call}");

    // The clause that names `v` may stand before the one that gives `T.X` its meaning, in a member, in a function and in a function of a body.
    [Theory]
    [InlineData("F is Callable<(ref{v}/i32) -> U>", "T.X is i32", "T is C")]
    [InlineData("F is Callable<(ref{v}/i32) -> U>", "T is C", "T.X is i32")]
    [InlineData("T.X is i32", "F is Callable<(ref{v}/i32) -> U>", "T is C")]
    public void AClauseThatNamesAnInputStandsInAnyOrder(string first, string second, string third)
    {
        foreach (var (head, indent) in ((string, string)[])[("struct S\n    public ", "    "), (string.Empty, string.Empty), ("func around()\n    ", "    ")])
        {
            var function = $"{head}func apply<T, F, U>(t: ref/T, f: F, v: ref/T.X) -> U\n{indent}    {first}\n{indent}    {second}\n{indent}    {third}\n{indent}    return f(v)\n";
            CompilationTestHelper.AssertRecordsAtLines(head, $"contract C\n    associate X\n{function}public func main() => ()\n", string.Empty);
        }
    }

    // SPEC 23.1.2: the layer is there, whatever becomes of the Type below it, so the failure of that Type is no failure of the Name. Fail-before: InvalidOriginBinding_Kd at both results.
    [Fact]
    public void ANameOfAnInputWithoutATypeHasNoRecord()
        => CompilationTestHelper.AssertRecordsAtLines(
            "no value",
            "contract C\n    associate X\nstruct F\n    Self is C\ncontract K\n    func k(v: ref/F.(C).X) -> ref{v}/i32\nstruct V\n    Self is K\n    public func k(v: ref/F.(C).X) -> ref{v}/i32 => $abort(\"x\")\npublic func main() => ()\n",
            "AssociatedTypeInferenceFailed_Kd: Self is C");

    [Fact]
    public void ANameOfAnInputBeforeItsTypeIsReadAtRun()
    {
        var program = Reached +
            """
            public func main()
                var n = 7
                let m = 30
                D.write(func (x) -> () => x@follow = 8, n@uniq)
                Console.writeLine("\(D.apply(func (x) -> ref/i32 => x, n@ref)@follow)")
                Console.writeLine("\(D.shared(func (x) -> i32 => x@follow, n@ref, m@ref))")

            """;
        ScalarEmissionTest.EmitFixture("CallOriginNamedLayer", program, "8\n30\n");
    }
}
