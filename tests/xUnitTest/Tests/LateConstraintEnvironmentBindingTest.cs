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
    [InlineData("struct", false)]
    [InlineData("struct", true)]
    [InlineData("enum", false)]
    [InlineData("enum", true)]
    public void InvalidPremisesRevokeGenericTypeCertificates(string kind, bool reverse)
    {
        const string marker = "public contract Marker: Copy\n    string is Copy\n";
        var target = "public " + kind + " Target<T>\n    T is Marker\n    Self is C\n" + (kind == "enum" ? "    A\n" : string.Empty);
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
    // R7-C2c2 c2-5b2 (F's CC-27 (3), DECISIONS Q13, a named move at the same site, four records before and after): u.k's comparison now
    // reads E's row `E is Marker` through the identity, Marker's failure (reported) writes the limit and the open answer rests, an Error
    // ContractMatching reports as IncompatibleContractImplementation_Kd (dependent; UnprovenConstraint_Kd before; PLAN's open issue).
    // R7-C5 r3 (DECISIONS Q13, BU-22): the comparison's limit read (AvailableConstraintFact) joins the verification's scope, whose close
    // rests the Unknown on the premise: the record stays at `Self is Put<E>` and its code is record selection (InvalidConstraint_Kd).
    // uk-sig's signature is refuted with no premise read, so its record is independent and keeps its code.
    [Theory]
    [InlineData("p1.call", Marker + "group G\n    func take<T>()\n        T is Copy\n        ()\n    func caller<T>(value: T)\n        T is Marker\n        take<T>()\n", "UnsatisfiedConstraint_Kd string is Copy")]
    [InlineData("p1.req", Marker + Needs, "UnsatisfiedConstraint_Kd string is Copy")]
    [InlineData("p1.bare", "public contract Marker\n    string is Copy\n" + Needs, "UnsatisfiedConstraint_Kd string is Copy")]
    [InlineData("p1.cond", "public contract C\n" + Marker + "struct W<T>\n    Self is C when T is Marker\n", "UnsatisfiedConstraint_Kd string is Copy")]
    [InlineData("p1.struct", "public contract C\n" + Marker + "public struct Target<T>\n    T is Marker\n    Self is C\n", "UnsatisfiedConstraint_Kd string is Copy")]
    [InlineData("s.c", "public contract C: Copy\n" + Marker + "public struct Target<T>\n    T is Marker\n    Self is C\n    public var s: string = \"\"\n", "UnsatisfiedConstraint_Kd string is Copy | UnsatisfiedConstraint_Kd Self is C")]
    [InlineData("u.k", Marker + Puts, "UnsatisfiedConstraint_Kd string is Copy")]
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
    // records (21:6, 22:5) and gets none at the use `P<T>.(HasX).X`. Nor has P's `W<T>`: what is asked of T there rests on P's own clause (17:5; Q-1666, DECISIONS Q13).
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

    // SPEC 8.2.3, 8.3.3 (DECISIONS Q70; Q-1766): a Contract whose own and inherited Constraints make Self one constructed Type, which is refuted to
    // conform to it with `Self is C` held pending, is a premise error at its declaration, once, used or not. A conformance through a child counts,
    // an open condition leaves the Contract standing, and a declared conformance that failed is that Type's own record. SPEC 23.1.2: the Contract keeps
    // its context, so its record relates the Constraints that rest on `Self is C`, no right one, and a second error of its Constraints has its own.
    [Theory]
    [InlineData("declared", "MeterScale", MeterScale + Twice, "")]
    [InlineData("declared by a child", "Named", MeterScale + "contract Named: MeterScale\n" + Twice, "")]
    [InlineData("undeclared", "Scalable", MeterScale, Refused + " <- ")]
    [InlineData("undeclared, used by a function", "Scalable", MeterScale + Twice, Refused)]
    [InlineData("undeclared, used by a Type", "Scalable", MeterScale + "struct Rod<T>\n    T is MeterScale\n    public let part: T\n", Refused)]
    [InlineData("undeclared, used by a condition", "Scalable", MeterScale + "contract Mark\nstruct Rod<T>\n    Self is Mark when T is MeterScale\n    public let part: T\n", Refused)]
    [InlineData("undeclared, used by an associated Type", "Scalable", MeterScale + "contract Tool\n    associate Part is MeterScale\n", Refused)]
    [InlineData("undeclared, inside a Type", "Scalable", "struct Rod<T>\n    public let part: T\n    public contract MeterScale: Scalable\n        Self.(Scalable).Output is Meter\n", "InvalidConstraint_Kd: public contract MeterScale: Scalable")]
    [InlineData("a child of a refused one", "Scalable", MeterScale + "contract Named: MeterScale\n", Refused + " | InvalidConstraint_Kd: contract Named: MeterScale")]
    [InlineData("a child of a declared one", "MeterScale", MeterScale + "contract Named: MeterScale\n", "InvalidConstraint_Kd: contract Named: MeterScale")]
    [InlineData("beside a failure of its own", "Scalable", MeterScale + "    func mend(x: Missing) -> ()\n", "UnresolvedBinding_Kd: func mend(x: Missing) -> () | " + Refused)]
    [InlineData("beside a Constraint that is right", "Scalable", MeterScale + "    Self.(Scalable).Output is Scalable\n", Refused + " <- ")]
    [InlineData("beside one over its own associated Type", "Scalable", "contract MeterScale: Scalable\n    associate Part\n    Self.(Scalable).Output is Meter\n    Self.(MeterScale).Part is Copy\n", Refused + " <- Self.(MeterScale).Part is Copy")]
    [InlineData("beside two Types for one associated Type", "Scalable\n    Self is Tagged\n    associate Tagged.Tag is i32", "contract Tagged\n    associate Tag\ncontract MeterScale: Scalable, Tagged\n    Self.(Scalable).Output is Meter\n    Self.(Tagged).Tag is string\n", "InvalidConstraint_Kd: contract MeterScale: Scalable, Tagged | InvalidConstraint_Kd: Self.(Tagged).Tag is string")]
    [InlineData("a parameter", "Same<Meter>", Same + "func twice<T>(x: ref/T) -> i32\n    T is Same<T>\n    return x.scale(2)\n", "")]
    [InlineData("a child fixes the parameter", "Same<Meter>", Same + "contract Whole: Same<i32>\n", "InvalidConstraint_Kd: contract Whole: Same<i32>")]
    [InlineData("two parents", "MeterScale", MeterScale + "struct Foot\n    Self is FootScale\n    associate Scalable.Output is Foot\n    public func scale(self: ref/Self, by: i32) -> i32 => by\ncontract FootScale: Scalable\n    Self.(Scalable).Output is Foot\ncontract Both: MeterScale, FootScale\n", "InvalidConstraint_Kd: contract Both: MeterScale, FootScale")]
    [InlineData("the implementation is missing", "Scalable", "struct Foot\n    Self is FootScale\n    associate Scalable.Output is Foot\n    public let v: i32\ncontract FootScale: Scalable\n    Self.(Scalable).Output is Foot\nfunc twice<T>(x: ref/T) -> i32\n    T is FootScale\n    return 2\n", "MissingContractImplementation_Kd: Self is FootScale")]
    [InlineData("a number", "Scalable", "contract Number: Addable<Self>\n    Self.(Addable<Self>).Output is Self\ncontract Whole: Number\n    Self.(Addable<Self>).Output is i32\n", "InvalidConstraint_Kd: contract Whole: Number <- ")]
    [InlineData("a library Type", "Scalable", "contract Optional\n    associate Whole is Self\n    associate Item\n    Self.(Optional).Whole is Option<Self.(Optional).Item>\n", "InvalidConstraint_Kd: contract Optional <- associate Whole is Self; Self.(Optional).Whole is Option<Self.(Optional).Item>")] // both read a projection by `Self is Optional`
    [InlineData("a generic Type, undeclared", "Scalable", Box + BoxScale, "InvalidConstraint_Kd: contract BoxScale<T>: Scalable")]
    [InlineData("a generic Type, open by a condition", "Scalable", Box + "    Self is BoxScale<T> when T is Copy\n" + BoxScale + Both, "")]
    [InlineData("a generic Type, open by one argument", "Scalable", Box + "    Self is BoxScale<T> when T is i32\n" + BoxScale + Both, "")]
    [InlineData("a generic Type, the condition proven", "Scalable", Box + "    Self is TextScale when T is string\ncontract TextScale: Scalable\n    Self.(Scalable).Output is Box<string>\n", "")]
    [InlineData("two equal arguments", "Scalable", "struct Pair<A, B>\n    Self is Scalable\n    associate Scalable.Output is Pair<A, B>\n    public let a: A\n    public let b: B\n    public func scale(self: ref/Self, by: i32) -> i32 => by\n    Self is Even<A> when A is B\ncontract Even<A>: Scalable\n    Self.(Scalable).Output is Pair<A, A>\nfunc twice<P, A>(p: ref/P, a: ref/A) -> i32\n    P is Even<A>\n    return p.scale(2)\n", "")]
    [InlineData("the Type has a clause with a wrong name", "Scalable\n    Self is MeterScal", MeterScale + Twice, "UnresolvedBinding_Kd: Self is MeterScal")]
    [InlineData("the Type has a clause with a wrong name, used where it is called", "Scalable\n    Self is MeterScal\n    public init(v: i32) => self.v = v", MeterScale + Twice + "func plain<T>(x: ref/T) -> i32\n    T is not MeterScale\n    return 1\nfunc g() -> i32\n    let m = Meter.init(2)\n    return twice(m@ref) + plain(m@ref)\n", "UnresolvedBinding_Kd: Self is MeterScal")]
    [InlineData("the Type has a clause with a wrong name, used by an operator of a body", "Scalable\n    Self is Equatabel\n    public func equals(self: ref/Self, other: ref/Self) -> bool => self.v == other.v", "func same(a: ref/Meter, b: ref/Meter) -> bool => a == b\n", "UnresolvedBinding_Kd: Self is Equatabel")]
    [InlineData("a base has a clause with a wrong name", "Scalable", "open struct Gauge\n    Self is GaugeScal\nstruct Dial: Gauge\n    Self is Scalable\n    associate Scalable.Output is Dial\n    public func scale(self: ref/Self, by: i32) -> i32 => by\ncontract DialScale: Scalable\n    Self.(Scalable).Output is Dial\n", "UnresolvedBinding_Kd: Self is GaugeScal")]
    [InlineData("the Type has a conditional clause with a wrong name", "Scalable", "struct Rod<T>\n    Self is Scalable\n    associate Scalable.Output is Rod<T>\n    public let part: T\n    public func scale(self: ref/Self, by: i32) -> i32 => by\n    Self is RodScal<T> when T is Copy\ncontract RodScale<T>: Scalable\n    Self.(Scalable).Output is Rod<T>\n", "UnresolvedBinding_Kd: Self is RodScal<T> when T is Copy")]
    [InlineData("the Type has a clause that is not supported yet", "Scalable\n    Self is Into<File.Item>", "contract Source\n    associate Item\nstruct File\n    Self is Source\n    associate Source.Item is i32\ncontract Into<T>: Scalable\n    Self.(Scalable).Output is Meter\n", "Unsupported_Kd: Self is Into<File.Item>")]
    [InlineData("the Type declares a Contract whose parent has a wrong name", "Scalable\n    Self is FileMeter", MeterScale + "contract FileMeter: MeterScal\n", "UnresolvedBinding_Kd: contract FileMeter: MeterScal")]
    [InlineData("the Type declares a Contract whose parent is not supported yet", "Scalable\n    Self is FileMeter\n    public func entry(self: ref/Self) -> i32 => self.v", MeterScale + "contract Source\n    associate Item\nstruct File\n    Self is Source\n    associate Source.Item is i32\ncontract MeterEntry<T>: MeterScale\n    func entry(self: ref/Self) -> T\ncontract FileMeter: MeterEntry<File.Item>\n", "Unsupported_Kd: contract FileMeter: MeterEntry<File.Item>")]
    public void AContractThatNoTypeCanMeetIsItsDeclarationsError(string id, string declared, string declarations, string records)
    {
        var program = Meter.Replace("DECLARED", declared, StringComparison.Ordinal) + declarations + "public func main() => ()\n";
        CompilationTestHelper.AssertRecordsInEveryOrder(id, program, records);
        Assert.Equal((id, records.Length == 0 ? 0 : records.Split(" | ").Length), (id, CompilationTestHelper.PublishedErrors(MinimalEmissionTest.Analyze(program)).Length));
    }

    private static void AssertPlaces(string source, string records)
        => Assert.Equal(records, string.Join(" | ", DiagnosticCorpus.LocatedRecords(source + "()\n").Select(static x => string.Join(' ', x.Split(' ').Take(2)))));

    private const string Meter = "contract Scalable\n    associate Output is Self\n    func scale(self: ref/Self, by: i32) -> i32\n" +
        "struct Meter\n    Self is DECLARED\n    associate Scalable.Output is Meter\n    public let v: i32\n    public func scale(self: ref/Self, by: i32) -> i32 => self.v * by\n";

    private const string MeterScale = "contract MeterScale: Scalable\n    Self.(Scalable).Output is Meter\n";

    private const string Refused = "InvalidConstraint_Kd: contract MeterScale: Scalable";

    private const string Twice = "func twice<T>(x: ref/T) -> i32\n    T is MeterScale\n    return x.scale(2)\n";

    private const string Same = "contract Same<T>: Scalable\n    Self.(Scalable).Output is T\n";

    private const string Box = "struct Box<T>\n    Self is Scalable\n    associate Scalable.Output is Box<T>\n    public let n: i32\n    public let v: T\n    public func scale(self: ref/Self, by: i32) -> i32 => self.n * by\n";

    private const string BoxScale = "contract BoxScale<T>: Scalable\n    Self.(Scalable).Output is Box<T>\n";

    private const string Both = "func twice<B, T>(b: ref/B, v: ref/T) -> i32\n    B is BoxScale<T>\n    return b.scale(2)\n";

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
