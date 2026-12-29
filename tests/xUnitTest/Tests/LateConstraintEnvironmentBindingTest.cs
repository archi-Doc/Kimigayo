// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

public class LateConstraintEnvironmentBindingTest
{
    [Theory]
    [InlineData("string is Copy", false)]
    [InlineData("i32 is string", false)]
    [InlineData("string is not Copy", true)]
    public void ContractConditionsControlExpandedConsumerPremises(string clause, bool valid)
    {
        var c = MinimalEmissionTest.Analyze("public contract Marker: Copy\n    " + clause + Consumers);
        Assert.Empty(TestDiagnostics.Of(c, "Hello.kimi"));
        AssertConsumers(c, valid);
        Assert.Equal(valid, c.Bind().IsComplete);
        AssertConsumers(c, valid);
        var restored = CompilationTestHelper.Reload(c);
        Assert.Equal(valid, restored.Bind().IsComplete);
        AssertConsumers(restored, valid);
    }

    private const string Consumers = "\ngroup G\n    func take<T>()\n        T is Copy\n        ()\n    func caller<T>(value: T)\n        T is Marker\n        take<T>()";

    [Theory]
    [InlineData("struct", "Marker", false)]
    [InlineData("struct", "Marker", true)]
    [InlineData("enum", "Marker", false)]
    [InlineData("enum", "Marker", true)]
    [InlineData("struct", "Upper", false)]
    [InlineData("struct", "Upper", true)]
    public void InvalidPremisesRevokeGenericTypeCertificates(string kind, string premise, bool reverse)
    {
        const string marker = "public contract Marker: Copy\n    string is Copy\npublic contract Upper: Marker\n";
        var target = "public " + kind + " Target<T>\n    T is " + premise + "\n    Self is C\n" + (kind == "enum" ? "    A\n" : string.Empty);
        var c = MinimalEmissionTest.Analyze("public contract C\n" + (reverse ? target + marker : marker + target));
        Assert.Empty(TestDiagnostics.Of(c, "Hello.kimi"));
        Assert.False(c.Binding.Result.IsComplete);
        var container = c.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "Target");
        var contract = c.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "C");
        Assert.Equal(BindingState.Invalid, container.StateOf());
        Assert.False(c.Binding.GetConformanceDefinition(container.TypeOf()!, contract.SymbolOf()!)!.IsVerified);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LateFailureDoesNotInvalidateIndependentPremises(bool provisional)
    {
        var c = MinimalEmissionTest.Analyze("public contract Marker: Copy\n    string is Copy" + Consumers + "\n    func independent<T>(value: T)\n        T is Copy\n        take<T>()");
        c.Binding.Bind(provisional ? BindingMode.Provisional : BindingMode.Final);
        var function = c.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "G").Members.OfType<FunctionKoto>().Single(x => x.Name == "independent");
        Assert.Equal(BindingState.Resolved, function.StateOf());
        Assert.Equal(ConstraintProof.Proven, c.Binding.ProveCopy(function.Parameters[0].Type.TypeOf()!, function));
        Assert.NotNull(Assert.IsType<InvocationKoto>(function.Body!.Items.Single()).CallOf());
        var caller = Caller(c);
        Assert.Equal(ConstraintProof.Error, c.Binding.ProveCopy(caller.Parameters[0].Type.TypeOf()!, caller));
    }

    [Fact]
    public void RepairingTheContractRestoresItsConsumers()
    {
        const string source = "public contract Marker: Copy\n    string is Copy";
        var c = MinimalEmissionTest.Analyze(source + Consumers);
        var clause = c.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "Marker").ConstraintNodes[0];
        var original = clause.Right;
        var donor = MinimalEmissionTest.Analyze(source.Replace("string is Copy", "string is not Copy", StringComparison.Ordinal) + Consumers);
        var replacement = donor.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "Marker").ConstraintNodes[0].Right;
        ParseTestHelper.Detach(replacement, new CodeBlockKoto(replacement.CodeContext));
        Assert.True(KotoHelper.Replace(clause, original, replacement));
        Assert.True(c.Bind().IsComplete);
        AssertConsumers(c, true);
        Assert.True(KotoHelper.Replace(clause, replacement, original));
        Assert.False(c.Bind().IsComplete);
        AssertConsumers(c, false);
    }

    // SPEC 8.3.2 (Contract refinement, Error), 3.1.2 (`owner/string` is Non-Copy); PLAN G949 S1-1c: a late failure reaches its consumer
    // through a diamond chain of 32 refinements (M(i) refines M(i-1) and L(i-1), L(i) refines M(i-1)). M0's Constraint `string is Copy` is
    // Refuted, so `T is M32`, which supplies M0's facts, names an invalid declaration: an Error, `caller` invalid, which the certificate
    // round's judgment of its environment finds after the closed Constraint failed; with `string is not Copy` every declaration is valid.
    // A walk that followed each path would meet about 2^23 of them; the chain binds within the deadline either way.
    [Theory]
    [InlineData("string is Copy", false)]
    [InlineData("string is not Copy", true)]
    public async Task ALateFailureReachesItsConsumerThroughADiamondChain(string clause, bool valid)
    {
        const int n = 32;
        var source = "public contract M0: Copy\n    " + clause + "\npublic contract L0: M0\n" +
            string.Concat(Enumerable.Range(1, n).Select(static i => $"public contract M{i}: M{i - 1}, L{i - 1}\npublic contract L{i}: M{i - 1}\n")) +
            Consumers.Replace("T is Marker", $"T is M{n}", StringComparison.Ordinal);
        var cancel = TestContext.Current.CancellationToken;
        var run = Task.Run(() => MinimalEmissionTest.Analyze(source), cancel);
        Assert.Same(run, await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(60), cancel)));
        var c = await run;
        Assert.Empty(TestDiagnostics.Of(c, "Hello.kimi"));
        Assert.Equal(valid, c.Binding.Result.IsComplete);
        AssertConsumers(c, valid);
        Assert.Equal(valid, c.Bind().IsComplete);
        AssertConsumers(c, valid);
    }

    // SPEC 8.3.2 (directly available `P` and `not P` is contradictory evidence, an Error); PLAN G949 S1-1c: each pass's first walk
    // judges every environment, so an edit that makes an environment contradictory, with nothing failed before the walk, is found on
    // the next Bind: valid with `T is Copy` and `T is Owned`, invalid once the second premise reads `T is not Copy`, valid again when
    // it is restored.
    [Fact]
    public void AnEditedEnvironmentIsJudgedOnTheNextBind()
    {
        const string source = "group G\n    func take<T>(value: T)\n        T is Copy\n        T is Owned\n        ()";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var function = Take(c);
        var clause = Assert.IsType<IsKoto>(function.TypeConstraints[1]);
        var original = clause.Right!;
        var donor = MinimalEmissionTest.Analyze(source.Replace("T is Owned", "T is not Copy", StringComparison.Ordinal));
        var replacement = Assert.IsType<IsKoto>(Take(donor).TypeConstraints[1]).Right!;
        ParseTestHelper.Detach(replacement, new CodeBlockKoto(replacement.CodeContext));
        Assert.True(KotoHelper.Replace(clause, original, replacement));
        Assert.False(c.Bind().IsComplete);
        Assert.Equal(BindingState.Invalid, function.StateOf());
        Assert.True(KotoHelper.Replace(clause, replacement, original));
        Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));

        static FunctionKoto Take(Compilation c)
            => c.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "G").Members.OfType<FunctionKoto>().Single(x => x.Name == "take");
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmEnvironmentRevalidationAllocatesNothing()
    {
        var c = MinimalEmissionTest.Analyze("public contract Marker: Copy\n    i32 is Copy" + Consumers);
        Assert.True(c.Bind().IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            if (!c.Bind().IsComplete)
            {
                throw new InvalidOperationException("Constraint environment revalidation failed.");
            }
        }));
    }

    // R7-C3 C3-1b (F's C2 rulings 287-290; SPEC 3.1.2, 8.2.3, 8.3.1, 8.6.3, 8.7.1, 23.1.2): Marker's closed `string is Copy` is Refuted
    // (`owner/string` is Non-Copy), so Marker is an invalid declaration; a premise naming it is its declaration's premise error, reported
    // once there, never at uses (a call, a requirement); a conformance's otherwise-Proven verdict is unverified and keeps dev's record at
    // the conformance (a kept dependent, DECISIONS Q13; ruling 294). A conformance's own failure keeps its record (s.c: Target is not
    // Copy; u.k: `U is i32` is not proven from `U is E`); u.k.mv is its control with Marker valid.
    // u.k's comparison reads E's row `E is Marker` through the identity. Marker, whose failure is reported, would not have given `U is i32`,
    // so the open answer rests on nothing and has its own record, as in the control (PLAN G3285).
    // uk-sig's signature is refuted with no premise read, so its record is independent and keeps its code.
    [Theory]
    [InlineData("p1.call", Marker + "group G\n    func take<T>()\n        T is Copy\n        ()\n    func caller<T>(value: T)\n        T is Marker\n        take<T>()\n", "UnsatisfiedConstraint_Kd string is Copy")]
    [InlineData("p1.req", Marker + Needs, "UnsatisfiedConstraint_Kd string is Copy")]
    [InlineData("p1.bare", "public contract Marker\n    string is Copy\n" + Needs, "UnsatisfiedConstraint_Kd string is Copy")]
    [InlineData("p1.cond", "public contract C\n" + Marker + "struct W<T>\n    Self is C when T is Marker\n", "UnsatisfiedConstraint_Kd string is Copy")]
    [InlineData("p1.struct", "public contract C\n" + Marker + "public struct Target<T>\n    T is Marker\n    Self is C\n", "UnsatisfiedConstraint_Kd string is Copy")]
    [InlineData("s.c", "public contract C: Copy\n" + Marker + "public struct Target<T>\n    T is Marker\n    Self is C\n    public var s: string = \"\"\n", "UnsatisfiedConstraint_Kd string is Copy | UnsatisfiedConstraint_Kd Self is C")]
    [InlineData("u.k", Marker + Puts, "UnsatisfiedConstraint_Kd string is Copy | UnprovenConstraint_Kd Self is Put<E>")]
    [InlineData("u.k.mv", "public contract Marker: Copy\n    string is not Copy\n" + Puts, "UnprovenConstraint_Kd Self is Put<E>")]
    [InlineData("uk-sig", Marker + Sizes, "UnsatisfiedConstraint_Kd string is Copy | IncompatibleContractImplementation_Kd Self is Size<E>")]
    public void AnInvalidContractIsItsUsersDeclarationsPremiseErrorOnce(string id, string declarations, string records)
    {
        var source = declarations + "public func main() -> ()\n    return\n";
        Assert.Equal((id, records), (id, string.Join(" | ", DiagnosticCorpus.Check(source).Diagnostics.Select(x => $"{x.Code} {(x.Span is { } at ? source.Substring(at.Start, at.Length).Split('\n')[0] : string.Empty)}"))));
    }

    // SPEC 8.2.3, 8.3.3, 23.1.2 (Q-1707; BindDocumentLocalDeclarations): a header rank without a function still settles what the settle before it left.
    // No function here is one of the program or of a body, and H's conformance is refused behind the Container declarations' settle: the premise over it
    // fails in the first empty rank, so u's body reads a failed premise and reports nothing of its own.
    [Fact]
    public void ARankWithoutAFunctionFailsThePremisesOverARefusedConformance()
        => AssertPlaces(
            "contract V\n    associate Item\n    func get(self: ref/Self) -> Self.Item\nstruct H<T>\n    T is Copy\n    Self is V\n    associate V.Item is string\n    public var f: T\n    public func get(self: ref/Self) -> i32 => 1\n" +
            "group G\n    public func u<T, X>(x: X, t: ref/T) -> i32\n        T is Copy\n        X is H<T>.(V).Item\n        let a = x\n        let b = x\n        return 0\n",
            "IncompatibleContractImplementation_Kd 6:5");

    // f's settle fails its premise at the height limit, and the bodies' empty rank cuts the filings that this left stale: f keeps its own two
    // records (21:6, 22:5) and gets none at the use `P<T>.(HasX).X`. P's own use `W<T>` (19:25) reads P's premise, which is refused itself, and rests
    // on its record (17:5; PLAN G3285, TypeHeightLimitTest.ASupplyPastTheLimitIsRecordedAtItsDeclarationAlone).
    [Fact]
    public void ARankWithoutAFunctionCutsTheFilingsOfAFailedPremise()
    {
        static string Tall(string type, int height) => new string('(', height) + type + string.Concat(Enumerable.Repeat(", i32)", height));

        var chain = string.Concat(Enumerable.Range(1, 8).Select(i => $"contract C{i}<X>: C{i - 1}<{Tall("X", 1000)}>\n"));
        AssertPlaces(
            $"contract Base\ncontract C0<X>: Base\n{chain}contract HasX\n    associate X\nstruct W<U>\n    U is Base\n    var w: i32\nstruct P<T>\n    T is C8<{Tall("T", 195)}>\n    Self is HasX\n" +
            $"    associate HasX.X is W<T>\n    var n: i32\nfunc f<T, A, B>(a: ref/A, b: ref/B, t: ref/T)\n    T is C8<{Tall("T", 195)}>\n    A is P<T>.(HasX).X\n    ()\n",
            "TypeHeightLimit_Kd 16:1 | TypeHeightLimit_Kd 17:5 | TypeHeightLimit_Kd 21:6 | TypeHeightLimit_Kd 22:5");
    }

    // SPEC 8.2.3, 8.3.2 (DECISIONS Q70; Q-1666): a Contract obtains its own `Self is C`, so where its scope makes Self the constructed Type I, which is
    // refuted to conform to it, it is the Contract's one premise error, used or not, never again at uses. The twin, where I declares C, stands.
    [Theory]
    [InlineData("alone", "contract C: P\n", "")]
    [InlineData("function", "contract C: P\n", "func f<T>(x: ref/T) -> ()\n    T is C\n    ()\n")]
    [InlineData("function beside a premise", "contract C: P\n", "contract Mk\nfunc f<T, U>(x: ref/T, y: ref/U) -> ()\n    T is C\n    U is Mk\n    ()\n")]
    [InlineData("closed clause", "contract C: P\n    O is Mk\n", "contract Mk\nstruct O\n    Self is Mk\n    public var n: i32\nfunc f<T>(x: ref/T) -> ()\n    T is C\n    ()\n")]
    [InlineData("struct", "contract C: P\n", "struct D<T>\n    T is C\n    public var t: T\n")]
    [InlineData("condition", "contract C: P\n", "contract Mk\nstruct D<T>\n    Self is Mk when T is C\n    public var t: T\n")]
    [InlineData("associated Type", "contract C: P\n", "contract D\n    associate X is C\n")]
    [InlineData("associated Type's use", "contract C: P\n", "contract D\n    associate X is C\nfunc g<T>(x: ref/T) -> ()\n    T is D\n    ()\n")]
    [InlineData("requirement", "contract C: P\n", "contract D\n    func m<U>(self: ref/Self, u: ref/U) -> ()\n        U is C\n")]
    [InlineData("requirement's projection", "contract C: P\n", "contract D\n    associate X\n    func m(self: ref/Self) -> ()\n        Self.(D).X is C\n")]
    public void AContractIsJudgedForTheTypeThatItMakesSelf(string id, string contract, string use)
    {
        foreach (var (declared, records) in new[] { ("P", "InvalidConstraint_Kd: contract C: P"), ("C", string.Empty) })
        {
            var program = $"struct I\n    Self is {declared}\n    associate P.X is I\n    public var n: i32\ncontract P\n    associate X is Self\n    Self.(P).X is I\n" + contract + use + "public func main() => ()\n";
            CompilationTestHelper.AssertRecordsInEveryOrder($"{id}, {declared}", program, records);
        }
    }

    // The same by the whole identity of the Contract's scope. Each Contract is its own proposition (`Self is D` beside a refused C), a failed
    // implementation is the implementing Type's record, and what stays open leaves the Contract standing: its uses are judged.
    [Theory]
    [InlineData("generic", "struct G<A>\n    Self is P<A>\n    associate P<A>.X is G<A>\n    public var a: A\ncontract P<A>\n    associate X is Self\n    Self.(P<A>).X is G<A>\ncontract C<A>: P<A>\n", "InvalidConstraint_Kd: contract C<A>: P<A>")]
    [InlineData("generic, declared", "struct G<A>\n    Self is C<A>\n    associate P<A>.X is G<A>\n    public var a: A\ncontract P<A>\n    associate X is Self\n    Self.(P<A>).X is G<A>\ncontract C<A>: P<A>\n", "")]
    [InlineData("child of a refused one", "struct I\n    Self is P\n    associate P.X is I\n    public var n: i32\ncontract P\n    associate X is Self\n    Self.(P).X is I\ncontract C: P\ncontract D: C\n", "InvalidConstraint_Kd: contract C: P | InvalidConstraint_Kd: contract D: C")]
    [InlineData("child alone", "struct I\n    Self is C\n    associate P.X is I\n    public var n: i32\ncontract P\n    associate X is Self\n    Self.(P).X is I\ncontract C: P\ncontract D: C\n", "InvalidConstraint_Kd: contract D: C")]
    [InlineData("child, declared", "struct I\n    Self is D\n    associate P.X is I\n    public var n: i32\ncontract P\n    associate X is Self\n    Self.(P).X is I\ncontract C: P\ncontract D: C\n", "")]
    [InlineData("at the second link", "struct I\n    public var n: i32\nstruct J\n    Self is Q<I>\n    public var n: i32\ncontract Q<S>\n    S is I\ncontract C\n    associate X is Q<Self>\n", "InvalidConstraint_Kd: contract C")]
    [InlineData("at the second link, declared", "struct I\n    Self is C\n    associate C.X is J\n    public var n: i32\nstruct J\n    Self is Q<I>\n    public var n: i32\ncontract Q<S>\n    S is I\ncontract C\n    associate X is Q<Self>\n", "")]
    [InlineData("through two associated Types", "struct I\n    Self is P\n    associate P.X is I\n    associate P.Y is I\n    public var n: i32\ncontract P\n    associate X is Self\n    associate Y\n    Self.(P).X is Self.(P).Y\n    Self.(P).Y is I\ncontract C: P\n", "InvalidConstraint_Kd: contract C: P")]
    [InlineData("through two associated Types, declared", "struct I\n    Self is C\n    associate P.X is I\n    associate P.Y is I\n    public var n: i32\ncontract P\n    associate X is Self\n    associate Y\n    Self.(P).X is Self.(P).Y\n    Self.(P).Y is I\ncontract C: P\n", "")]
    [InlineData("through the parent's argument", "struct I\n    Self is P\n    Self is As<I>\n    associate P.X is I\n    associate As<I>.Y is I\n    public var n: i32\ncontract P\n    associate X is Self\n    Self.(P).X is I\ncontract As<A>\n    associate Y is Self\n    Self.(As<A>).Y is A\ncontract C: As<I>\n", "InvalidConstraint_Kd: contract C: As<I>")]
    [InlineData("through the enclosing Type's Constraint", "struct I\n    Self is P\n    Self is As<I>\n    associate P.X is I\n    associate As<I>.Y is I\n    public var n: i32\ncontract P\n    associate X is Self\n    Self.(P).X is I\ncontract As<A>\n    associate Y is Self\n    Self.(As<A>).Y is A\nstruct W<T>\n    T is P\n    public contract C: As<T>\n", "InvalidConstraint_Kd: public contract C: As<T>")]
    [InlineData("with a requirement", "struct I\n    Self is P\n    associate P.X is I\n    public var n: i32\n    public func m(self: ref/Self) -> i32\n        return 1\ncontract P\n    associate X is Self\n    Self.(P).X is I\ncontract C: P\n    func m(self: ref/Self) -> i32\nfunc f<T>(x: ref/T) -> i32\n    T is C\n    return x.m()\n", "InvalidConstraint_Kd: contract C: P")]
    [InlineData("with a requirement, declared", "struct I\n    Self is C\n    associate P.X is I\n    public var n: i32\n    public func m(self: ref/Self) -> i32\n        return 1\ncontract P\n    associate X is Self\n    Self.(P).X is I\ncontract C: P\n    func m(self: ref/Self) -> i32\nfunc f<T>(x: ref/T) -> i32\n    T is C\n    return x.m()\n", "")]
    [InlineData("a failed implementation", "struct I\n    Self is C\n    associate P.X is I\n    public var n: i32\ncontract P\n    associate X is Self\n    Self.(P).X is I\ncontract C: P\n    func m(self: ref/Self) -> i32\nfunc f<T>(x: ref/T) -> ()\n    T is C\n    ()\n", "MissingContractImplementation_Kd: Self is C")]
    [InlineData("open", "contract Mark\nstruct Box<A>\n    Self is C when A is Mark\n        associate C.E is A\n        associate C.X is Box<A>\n    public var a: A\ncontract C\n    associate E\n    associate X is Self\n    Self.(C).X is Box<Self.(C).E>\nfunc f<T>(x: ref/T) -> ()\n    T is C\n    ()\nfunc g(b: ref/Box<M>) -> () => f(b)\nstruct M\n    Self is Mark\n    public var m: i32\n", "")]
    [InlineData("open, proven by a clause", "contract Mark\nstruct Box<A>\n    Self is C when A is Mark\n        associate C.E is A\n        associate C.X is Box<A>\n    public var a: A\ncontract C\n    associate E is Mark\n    associate X is Self\n    Self.(C).X is Box<Self.(C).E>\nfunc f<T>(x: ref/T) -> ()\n    T is C\n    ()\n", "")]
    [InlineData("open, refuted at a use", "contract Mark\nstruct Box<A>\n    Self is C<A> when A is Mark\n        associate C<A>.X is Box<A>\n    public var a: A\ncontract C<A>\n    associate X is Self\n    Self.(C<A>).X is Box<A>\nfunc f<T>(x: ref/T) -> ()\n    T is C<i32>\n    ()\n", "InvalidConstraint_Kd: func f<T>(x: ref/T) -> ()")]
    [InlineData("inside a generic Type, declared for one of its instances", "struct G<A>\n    public var a: A\n    public contract C\n        associate X is Self\n        Self.(C).X is H<A>\nstruct H<B>\n    Self is G<i32>.C when B is i32\n        associate G<i32>.C.X is H<i32>\n    public var b: B\nfunc f<T>(x: ref/T) -> ()\n    T is G<i32>.C\n    ()\nfunc g(h: ref/H<i32>) -> () => f(h)\n", "")]
    [InlineData("refused, a second error of its own under it", "struct I\n    Self is P\n    associate P.X is I\n    public var n: i32\ncontract P\n    associate X is Self\n    Self.(P).X is I\ncontract C: P\n    func m(self: ref/Self) -> i32\nfunc f<T>(x: ref/T) -> i32\n    T is C\n    let a: bool = x.m()\n    return 1\n", "InvalidConstraint_Kd: contract C: P | NoApplicableOverload_Kd: let a: bool = x.m()")]
    public void AContractsSelfIsReadInItsWholeScope(string id, string program, string records)
        => CompilationTestHelper.AssertRecordsInEveryOrder(id, program + "public func main() => ()\n", records);

    private static void AssertPlaces(string source, string records)
        => Assert.Equal(records, string.Join(" | ", DiagnosticCorpus.LocatedRecords(source + "()\n").Select(static x => string.Join(' ', x.Split(' ').Take(2)))));

    private const string Marker = "public contract Marker: Copy\n    string is Copy\n";

    private const string Needs = "group G\n    func need<T>()\n        T is Marker\n        ()\n    func caller<T>(value: T)\n        T is Marker\n        need<T>()\n";

    private const string Puts = "contract Put<T>\n    func put<U>(self: uniq/Self, u: U)\n        U is T\nstruct Box<E>\n    E is Marker\n    Self is Put<E>\n    public func put<U>(self: uniq/Self, u: U)\n        U is i32\n        return\n";

    private const string Sizes = "contract Size<T>\n    func size(self: ref/Self) -> i32\nstruct Box<E>\n    E is Marker\n    Self is Size<E>\n    public func size(self: ref/Self) -> i64\n        return 1\n";

    private static FunctionKoto Caller(Compilation c)
        => c.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "G").Members.OfType<FunctionKoto>().Single(x => x.Name == "caller");

    private static void AssertConsumers(Compilation c, bool valid)
    {
        var caller = Caller(c);
        Assert.Equal(valid ? BindingState.Resolved : BindingState.Invalid, caller.StateOf());
        Assert.Equal(valid ? ConstraintProof.Proven : ConstraintProof.Error, c.Binding.ProveCopy(caller.Parameters[0].Type.TypeOf()!, caller));
        Assert.Equal(valid, Assert.IsType<InvocationKoto>(caller.Body!.Items.Single()).CallOf() is not null);
    }
}
