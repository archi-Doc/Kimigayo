// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.RegularExpressions;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

public class ConstantLengthBindingTest
{
    private const string LengthDeclarations = """
        struct Box<T>
            public let t: T
            public group Helpers
                public let N: isize = 1
        struct Outer {origin o}
            public let r: ref{o}/i32
            public init(r: ref{o}/i32) => self.r = r
            public group Helpers
                public let N: isize = 1
        group GG
            public let N: isize = 2
        func g<length N>() -> i32 => 0
        public func main() => ()

        """;

    private const string LimitsN = "group Limits\n    public let n: isize = ";
    private const string InheritedK = "open struct Base\n    public group G\n        public let k: isize = 3\nstruct D: Base\n";
    private const string FamilyH = "struct Family<T>\n    public group H\n        public func f() -> i32 => 1\n";
    private const string UseF = "public func main() -> ()\n    let x = f()\n";

    [Theory]
    [InlineData("let Width: isize = 4\nlet row: [Width of u8] = [1, 2, 3, 4]", 4)]
    [InlineData("let Small = 4\nlet row: [(Small * 2) of u8]", 8)]
    [InlineData("let Width: isize = 4\nlet Height = Width - 1\nlet row: [(Width * Height) of u8]", 12)]
    [InlineData("group Dimensions\n    public let Width: isize = 4\nfunc f(row: [Dimensions.Width of u8]) => ()", 4)]
    [InlineData("let Max: u128 = 340282366920938463463374607431768211455\nlet row: [(Max - Max) of u8]", 0)]
    [InlineData("let Min: i128 = -170141183460469231731687303715884105728\nlet row: [(Min - Min) of u8]", 0)]
    [InlineData("let Small: u8 = 1\nlet row: [((200 + 54) + Small) of u8]", 255)]
    [InlineData("let row: [((-9223372036854775808 + 9223372036854775807) + 1) of u8]", 0)]
    [InlineData("let N: isize = -9223372036854775808\nlet row: [(N % -1) of u8]", 0)]
    [InlineData("group Dimensions\n    private let Width: isize = 4\n    public func f(row: [Width of u8]) => ()", 4)]
    [InlineData("group Dimensions\n    public let Width: isize = Height + 1\n    private let Height: isize = 3\nfunc f(row: [Dimensions.Width of u8]) => ()", 4)]
    public void ConstantReadableBindingsFormLengths(string source, long expected)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var array = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FixedArrayTypeKoto>());
        Assert.Equal(expected, array.TypeOf()!.Length);
    }

    [Theory]
    [InlineData("var N = 4\nlet row: [N of u8]")]
    [InlineData("let N: i32\nlet row: [N of u8]")]
    [InlineData("func f(N: i32)\n    let row: [N of u8]")]
    [InlineData("func get() -> i32 => 4\nlet N = get()\nlet row: [N of u8]")]
    [InlineData("let N = 4\nlet M: isize = 2\nlet row: [(N + M) of u8]")]
    [InlineData("let N = 2147483647\nlet row: [((N + 1) - N) of u8]")]
    [InlineData("let N: u8 = 1\nlet row: [((255 + N) - N) of u8]")]
    [InlineData("let N: u128 = 340282366920938463463374607431768211455\nlet row: [((N + 1) - N) of u8]")]
    [InlineData("let N: i128 = -170141183460469231731687303715884105728\nlet row: [(-N) of u8]")]
    [InlineData("let N: isize = -9223372036854775808\nlet row: [(N / -1) of u8]")]
    [InlineData("let N = 4\nlet row: [(N / 0) of u8]")]
    [InlineData("let N = 4\nlet row: [(N % 0) of u8]")]
    [InlineData("let N = -1\nlet row: [N of u8]")]
    [InlineData("let N: u64 = 9223372036854775808\nlet row: [N of u8]")]
    [InlineData("let N = true\nlet row: [N of u8]")]
    [InlineData("group Dimensions\n    public let N: i32 = 4\n        get() => storage\nfunc f(row: [Dimensions.N of u8]) => ()")]
    [InlineData("group Dimensions\n    public let N: i32 = M\n    public let M: i32 = N\nfunc f(row: [Dimensions.N of u8]) => ()")]
    public void NonconstantOrInvalidArithmeticCannotFormLengths(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Contains(c.Binding.Issues, issue => issue.Node.FailureOf() == BindingRequirement.InvalidTypeFormation);
        using var writer = new StringWriter();
        Assert.False(c.Generate(writer));
        Assert.Empty(writer.ToString());
    }

    [Theory]
    [InlineData("let row: [N of u8]\nlet N = 4", "N", "UnresolvedBinding_Kd")]
    [InlineData("group Dimensions\n    private let N: isize = 4\nfunc f(row: [Dimensions.N of u8]) => ()", "Dimensions.N", "InaccessibleBinding_Kd")]
    [InlineData("group Dimensions\n    public let N: i32 = 4\n        private get\nfunc f(row: [Dimensions.N of u8]) => ()", "Dimensions.N", "InaccessibleBinding_Kd")]
    [InlineData("struct S\n    let N: i32\n    func f(self: ref/Self)\n        let row: [N of u8]", "N", "QualificationRequired_Kd")]
    [InlineData("struct S\n    let N: i32\n    func f(self: ref/Self)\n        let row: [self.N of u8]", "self.N", "UnresolvedBinding_Kd")]
    public void UnavailableLengthNamesKeepTheLookupCause(string source, string text, string code)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete);
        c.Binding.ReportDiagnostics();
        var error = Assert.Single(TestDiagnostics.Of(c), static x => x.Severity == Kimi.Diagnostics.DiagnosticSeverity.Error);
        Assert.Equal(code, error.Code);
        Assert.Equal(text, error.Text);
        using var writer = new StringWriter();
        Assert.False(c.Generate(writer));
        Assert.Empty(writer.ToString());
    }

    // SPEC 4.2, 9.6 (R7-N1 c-b): a length named through a member path is published by the path's one writer, so an inaccessible
    // member reports its access once and the length rests on it (SPEC 23.1.2; rb40i, rb41i; through a nested group, rb87i), and the public
    // twins form the length (rb40v, rb88v).
    [Theory]
    [InlineData("group Dimensions\n    public let Width: isize = 4\nfunc f<length N>() -> i32 => 0\nfunc g() -> i32 => f<Dimensions.Width>()\n", "")]
    [InlineData("group Dimensions\n    let Width: isize = 4\nfunc f<length N>() -> i32 => 0\nfunc g() -> i32 => f<Dimensions.Width>()\n", "InaccessibleBinding_Kd Dimensions.Width|NoApplicableOverload_Kd f<Dimensions.Width>()")]
    [InlineData("group Dimensions\n    let Width: isize = 4\nfunc f<length N>() -> i32 => 0\nfunc g() -> i32\n    let h = f<Dimensions.Width>\n    return 0\n", "InaccessibleBinding_Kd Dimensions.Width")]
    [InlineData("group Outer\n    public group Inner\n        let Width: isize = 4\nfunc f(row: [Outer.Inner.Width of u8]) => ()\n", "InaccessibleBinding_Kd Outer.Inner.Width")]
    [InlineData("group Outer\n    public group Inner\n        public let Width: isize = 4\nfunc f(row: [Outer.Inner.Width of u8]) => ()\n", "")]
    public void ALengthThroughAMemberPathIsPublishedOnce(string source, string records)
    {
        var c = CompilationTestHelper.Parse(source);
        Assert.Equal(records.Length == 0, c.Bind().IsComplete);
        Assert.Equal(records, string.Join('|', c.Binding.Issues.Select(static x => $"{x.Code} {x.Node}").Order(StringComparer.Ordinal)));
    }

    // SPEC F.5 (ConstantName): a length names its constant by Names alone, in all three positions: with Type arguments, an Origin list, a group or `Self`
    // on its path it is no length, one record at the length beside those that the path's own parts have. A group and an operator stand around a name.
    // Such a path needs no Origin (SPEC 9.7.2), but each outer Type argument that it leaves out must be the environment's (9.7.1).
    [Theory]
    [InlineData("func f() -> ()\n    let N: isize = 3\n    let a = [N of 0]\n", "")]
    [InlineData("func f() -> ()\n    let N: isize = 3\n    let a = [(((N))) of 0]\n", "")]
    [InlineData("func f() -> ()\n    let N: isize = 3\n    let a = [(GG.N + 1) of 0]\n    let b: [(-GG.N + N) of i32] = [1]\n", "")]
    [InlineData("func f() -> ()\n    let a = [::GG.N of 0]\n    let b: [::GG.N of i32] = [1, 2]\n", "")]
    [InlineData("func f() -> i32 => g<Outer.Helpers.N>()\n", "")]
    [InlineData("func f() -> ()\n    let a = [Outer.Helpers.N of 0]\n    let b = [(Outer.Helpers.N + 1) of 0]\n    let c: [Outer.Helpers.N of i32] = [1]\n", "")]
    [InlineData("struct W\n    public let b: [Outer.Helpers.N of i32]\n    public init() => $abort(\"\")\n", "")]
    [InlineData("func f<length M>() -> i32 => g<M>()\n", "")]
    [InlineData("func f() -> ()\n    let a = [Box.Helpers.N of 0]\n", "InvalidTypeFormation_Kd 2:14 Box, ")]
    [InlineData("func f() -> i32 => g<Box.Helpers.N>()\n", "NoApplicableOverload_Kd 1:20 g<Box.Helpers.N>(), g | InvalidTypeFormation_Kd 1:22 Box, ")]
    [InlineData("func f() -> ()\n    let a = [Box<i32>.Helpers.N of 0]\n", "InvalidTypeFormation_Kd 2:14 Box<i32>.Helpers.N")]
    [InlineData("func f() -> ()\n    let a = [Outer{static}.Helpers.N of 0]\n", "InvalidTypeFormation_Kd 2:14 Outer{static}.Helpers.N")]
    [InlineData("func f() -> ()\n    let a = [(Outer{static}.Helpers.N) of 0]\n", "InvalidTypeFormation_Kd 2:14 (Outer{static}.Helpers.N)")]
    [InlineData("func f() -> ()\n    let a = [(Box<i32>.Helpers.N + 1) of 0]\n", "InvalidTypeFormation_Kd 2:14 (Box<i32>.Helpers.N + 1)")]
    [InlineData("struct S\n    public group Helpers\n        public let N: isize = 1\n    public func f() -> ()\n        let a = [Self.Helpers.N of 0]\n", "InvalidTypeFormation_Kd 5:18 Self.Helpers.N")]
    [InlineData("struct S<T>\n    public let t: T\n    public group Helpers\n        public let N: isize = 1\n    public func f() -> ()\n        let a = [Self.Helpers.N of 0]\n", "InvalidTypeFormation_Kd 6:18 Self.Helpers.N")]
    [InlineData("contract C\n    associate Item\nstruct S\n    Self is C\n    associate Item is Box<i32>\nfunc f() -> ()\n    let a = [S.(C).Item.Helpers.N of 0]\n", "InvalidTypeFormation_Kd 7:14 S.(C).Item.Helpers.N")]
    [InlineData("struct S\n    public group Helpers\n        public let N: isize = 1\n    public func f() -> i32 => Q.g<Self.Helpers.N>()\ngroup Q\n    public func g<length M>() -> i32 => 0\n", "NoApplicableOverload_Kd 4:31 Q.g<Self.Helpers.N>(), g | InvalidTypeFormation_Kd 4:35 Self.Helpers.N")]
    [InlineData("func f() -> i32 => g<Box<i32>.Helpers.N>()\n", "NoApplicableOverload_Kd 1:20 g<Box<i32>.Helpers.N>(), g | InvalidTypeFormation_Kd 1:22 Box<i32>.Helpers.N")]
    [InlineData("func f() -> i32\n    let h = g<Outer{static}.Helpers.N>\n    return h()\n", "InvalidTypeFormation_Kd 2:15 Outer{static}.Helpers.N")]
    [InlineData("func f<length M>() -> i32\n    let h = g<M{static}>\n    return h()\n", "InvalidTypeFormation_Kd 2:15 M{static}")]
    [InlineData("func f<length M>() -> i32\n    let h = g<M{static}>()\n    return true\n", "NoApplicableOverload_Kd 2:13 g<M{static}>(), g | InvalidTypeFormation_Kd 2:15 M{static} | TypeMismatch_Kd 3:12 true")]
    [InlineData("func f() -> ()\n    let a = [Box<Nosuch>.Helpers.N of 0]\n", "InvalidTypeFormation_Kd 2:14 Box<Nosuch>.Helpers.N | UnresolvedBinding_Kd 2:18 Nosuch")]
    [InlineData("func f() -> ()\n    let a = [h(nosuch).N of 0]\nfunc h(a: i32) -> i32 => 0\n", "InvalidTypeFormation_Kd 2:14 h(nosuch).N | UnresolvedBinding_Kd 2:16 nosuch")]
    [InlineData("func f() -> ()\n    let a = [(1, 2).0 of 0]\n", "InvalidTypeFormation_Kd 2:14 (1, 2).0")]
    [InlineData("func f() -> ()\n    let a = [(GG).N of 0]\n", "InvalidTypeFormation_Kd 2:14 (GG).N | UnresolvedBinding_Kd 2:15 GG")]
    [InlineData("func f() -> ()\n    let a: [Box<i32>.Helpers.N of i32] = [1]\n", "ExpectedSyntax_Kd 2:16 <")]
    [InlineData("func f() -> ()\n    let a: [Outer{static}.Helpers.N of i32] = [1]\n", "ExpectedSyntax_Kd 2:18 {")]
    [InlineData("func f() -> ()\n    let a: Option<[Outer{origin a}.Helpers.N of i32]> = .None\n", "ExpectedSyntax_Kd 2:25 {")]
    [InlineData("func f() -> ()\n    let a: [(Box<i32>.Helpers.N + 1) of i32] = [1]\n", "ExpectedSyntax_Kd 2:17 <")]
    public void ALengthTakesOnlyNames(string source, string records) => AssertLengthRecords(source, records);

    // SPEC 4.2, 9.6: a path in a length is a Type path alone, in every place of a length: a variable of its first Name is not seen, whether the variable has
    // the member or not, and a failed path is the Type path's. An initializer names its constant as any expression does, so both of its paths are read.
    [Theory]
    [InlineData("    let a: [GG.N of i32] = [1, 2]\n", "")]
    [InlineData("    let a = [GG.N of 0]\n", "")]
    [InlineData("    let a = [(GG.N + 1) of GG.N]\n", "AmbiguousBinding_Kd 7:28 GG.N")]
    [InlineData("    let a = g<GG.N>()\n", "")]
    [InlineData("    func h(a: [GG.N of i32]) -> i32 => a[0]\n    let a = h([1, 2])\n", "")]
    [InlineData("    let a: Option<[2 of i32]> = .None\n    match a\n        Option<[GG.N of i32]>.Some(let b) => ()\n        .None => ()\n", "")]
    [InlineData("    let a: [GG.M of i32] = [1]\n", "UnresolvedBinding_Kd 7:13 GG.M")]
    [InlineData("    let a = g<GG.M>()\n", "NoApplicableOverload_Kd 7:13 g<GG.M>(), g | UnresolvedBinding_Kd 7:15 GG.M")]
    [InlineData("    let v = V.init()\n    let a: [v.N of i32] = [1, 2, 3]\n", "UnresolvedBinding_Kd 8:13 v.N")]
    [InlineData("    let v = V.init()\n    let a = [v.N of 0]\n", "UnresolvedBinding_Kd 8:14 v.N")]
    [InlineData("    let a: [VV.N of i32] = [1, 2]\n    let VV = V.init()\n", "InvalidTypeFormation_Kd 7:13 VV.N")]
    [InlineData("    let n: isize = GG.N\n    let a = [n of 0]\n", "AmbiguousBinding_Kd 7:20 GG.N | InvalidTypeFormation_Kd 8:14 n")]
    public void APathInALengthSeesNoVariable(string body, string records)
        => AssertLengthRecords("struct V\n    public let N: isize = 3\n    public let M: isize = 1\n    public init() => ()\nfunc f() -> ()\n    let GG = V.init()\n" + body + "group VV\n    public var N: isize = 2\n", records);

    // A variable whose initializer calls the function with the length beside it: its header asks for no Type of the variable.
    [Fact]
    public void ALengthBesideAVariableOfItsGroupsNameRuns()
        => ScalarEmissionTest.EmitFixture("ConstantLengthBesideVariable", "group Config\n    public let size: isize = 4\nstruct Settings\n    public let name: string\n    public init(name: string) => self.name = name@move\nfunc first() -> string\n    let Config = load([1, 2, 3, 4])\n    func load(chunk: [Config.size of i32]) -> Settings => Settings.init(\"\\(chunk[0])\")\n    return Config.name@move\nfunc generic() -> string\n    let Config = load([1, 2, 3, 4])\n    func load<T>(chunk: [Config.size of T]) -> Settings\n        T is Copy\n        return Settings.init(\"b\")\n    return Config.name@move\nfunc view() -> i32\n    let data: Array<i32> = [1, 2, 3, 4, 5]\n    let Config = find(data, [2, 3, 4, 5])\n    func find(source: ref/Array<i32>, chunk: [Config.size of i32]) -> Slice<i32>{source} => source.slice()\n    return Config[1]\nfunc pick(n: i32, p: ref/i32) -> ref{p}/i32 => p\nfunc number() -> i32\n    let x: i32 = 5\n    let Config = pick(sum([1, 2, 3, 4]), x@ref)\n    func sum(chunk: [Config.size of i32]) -> i32 => chunk[0]\n    return Config@follow\npublic func main() => Console.writeLine(\"\\(first()) \\(generic()) \\(view()) \\(number())\")\n", "1 b 2 5\n");

    // SPEC 4.2, 6.5.2: a length in a Case Pattern's Type argument is a length as in every other Type: its Names are the ones outside the Pattern (14.8.2),
    // and one that is no length fails as it does there. The Pattern's Type must equal the matched one.
    [Theory]
    [InlineData("N", "")]
    [InlineData("(M - 1)", "")]
    [InlineData("GG.N", "")]
    [InlineData("::GG.N", "")]
    [InlineData("(L + 1)", "")]
    [InlineData("M", "InvalidPattern_Kd 6:9 Option<[M of i32]>.Some(let N)")]
    [InlineData("p", "InvalidPattern_Kd 6:9 Option<[p of i32]>.Some(let N) | InvalidTypeFormation_Kd 6:17 p")]
    [InlineData("nosuch", "InvalidPattern_Kd 6:9 Option<[nosuch of i32]>.Some(let N) | UnresolvedBinding_Kd 6:17 nosuch")]
    [InlineData("GG.M", "InvalidPattern_Kd 6:9 Option<[GG.M of i32]>.Some(let N) | UnresolvedBinding_Kd 6:17 GG.M")]
    [InlineData("N + 0", "InvalidPattern_Kd 6:9 Option<[N + 0 of i32]>.Some(let N) | MisplacedSyntax_Kd 6:17 N + 0")]
    public void ALengthInACasePatternIsReadAsInEveryType(string length, string records)
        => AssertLengthRecords($"func f<length L>(p: isize, a: Option<[2 of i32]>, b: Option<[(L + 1) of i32]>) -> i32\n    let N: isize = 2\n    let M = N + 1\n    match {(length == "(L + 1)" ? "b" : "a")}\n        .None => return 0\n        Option<[{length} of i32]>.Some(let N) => return 1\n", records);

    [Fact]
    public void ACasePatternsLengthRuns()
        => ScalarEmissionTest.EmitFixture("ConstantLengthCasePattern", "group Window\n    public let size: isize = 2\nfunc first<length N>(found: Option<[N of i32]>, other: i32) -> i32\n    match found\n        Option<[N of i32]>.Some(let row) => return row[0]\n        .None => return other\npublic func main()\n    let size = 3\n    let found: Option<[3 of i32]> = .Some([3, 4, 5])\n    match found\n        Option<[size of i32]>.Some(let row) => Console.writeLine(\"\\(row[2]) \\(row.length)\")\n        .None => ()\n    let pair: Option<[2 of i32]> = .Some([6, 7])\n    match pair\n        Option<[Window.size of i32]>.Some(let row) => Console.writeLine(\"\\(row[1]) \\(first(pair, 8)) \\(first<2>(.None, 8))\")\n        .None => ()", "5 3\n7 6 8\n");

    // SPEC 23.1.2: a length whose name failed rests on that name's record, in a group too, and under an operator whose other operand stands or rests on a
    // name of its own; an operand or a name that is by itself no length leaves the verdict to the length.
    [Theory]
    [InlineData("func f() -> ()\n    let a = [(nosuch) of 0]\n", "UnresolvedBinding_Kd 2:15 nosuch")]
    [InlineData("func f() -> ()\n    let a = [(nosuch + 1) of 0]\n", "UnresolvedBinding_Kd 2:15 nosuch")]
    [InlineData("func f() -> ()\n    let a = [(nosuch + nope) of 0]\n", "UnresolvedBinding_Kd 2:15 nosuch | UnresolvedBinding_Kd 2:24 nope")]
    [InlineData("func f() -> ()\n    let a = [(Box<i32>.Helpers.N + nosuch) of 0]\n", "InvalidTypeFormation_Kd 2:14 (Box<i32>.Helpers.N + nosuch) | UnresolvedBinding_Kd 2:36 nosuch")]
    [InlineData("func f() -> ()\n    let a = [(nosuch + 4 / 0) of 0]\n", "InvalidTypeFormation_Kd 2:14 (nosuch + 4 / 0) | UnresolvedBinding_Kd 2:15 nosuch")]
    [InlineData("func f(p: isize) -> ()\n    let a = [(p + nosuch) of 0]\n", "InvalidTypeFormation_Kd 2:14 (p + nosuch) | UnresolvedBinding_Kd 2:19 nosuch")]
    [InlineData("func f() -> ()\n    let a: [(1 - (-nosuch)) of i32] = [1]\n", "UnresolvedBinding_Kd 2:20 nosuch")]
    [InlineData("func f() -> ()\n    let a = take([(nosuch + 1) of 0])\nfunc take(a: [2 of i32]) -> i32 => 0\n", "UnresolvedBinding_Kd 2:20 nosuch")]
    [InlineData("func f() -> ()\n    let a = take([(PP.P + 1) of 0])\nfunc take(a: [2 of i32]) -> i32 => 0\ngroup PP\n    private let P: isize = 2\n", "InaccessibleBinding_Kd 2:20 PP.P, inaccessible declaration 'P'")]
    [InlineData("func f() -> ()\n    let m: Nosuch = 3\n    let a = [m of 0]\n", "UnresolvedBinding_Kd 2:12 Nosuch")]
    [InlineData("func f() -> i32\n    let m: Nosuch = 3\n    return g<m>()\n", "UnresolvedBinding_Kd 2:12 Nosuch | NoApplicableOverload_Kd 3:12 g<m>(), g")]
    [InlineData("func f() -> i32 => g<HH.N>()\ngroup HH\n    public let N: Nosuch = 3\n", "NoApplicableOverload_Kd 1:20 g<HH.N>(), g | UnresolvedBinding_Kd 3:19 Nosuch")]
    [InlineData("func f() -> ()\n    let a = [HH.N of 0]\ngroup HH\n    public let N: isize = nosuch\n", "InvalidTypeFormation_Kd 2:14 HH.N | UnresolvedBinding_Kd 4:27 nosuch")]
    [InlineData("func f() -> ()\n    let N: isize = 3\n    let a = [(N + HH.N) of 0]\ngroup HH\n    public let N: i32 = 3\n", "InvalidTypeFormation_Kd 3:14 (N + HH.N)")]
    public void ALengthRestsOnItsFailedName(string source, string records) => AssertLengthRecords(source, records);

    // SPEC 4.2, 18.2.1 (the owner's O-1292): a length in an alias's target names direct members alone, but a constant that it names is read
    // where it is declared, by the ordinary rules: through a member that D inherits, whose base another alias opens.
    // A constant that needs the alias itself, directly, through another alias or through a base clause, forms no length, and the use that closes
    // the circle has its record. No order of the aliases or the declarations changes an answer; in a circle of two aliases the closing use is the
    // one that needs the alias formed first (`turned`: the records with the aliases turned, where they differ).
    [Theory]
    [InlineData("alias Family<[Limits.n of i32]>.H\n" + LimitsN + "D.G.k\n" + InheritedK + FamilyH + UseF, "")]
    [InlineData("alias Family<[Limits.n of i32]>.H\n" + LimitsN + "D.G.k\n" + InheritedK + FamilyH + UseF + "    let y = D.G.k\n", "")]
    [InlineData("alias Family<[Limits.n of i32]>\n" + LimitsN + "D.G.k\n" + InheritedK + "struct Family<T>\n    public func f() -> i32 => 1\n" + UseF, "")]
    [InlineData("alias Family<[Limits.n of i32]>.H\nalias Names\n" + LimitsN + "D.G.k\ngroup Names\n    public open struct Q\n        public group G\n            public let k: isize = 3\nstruct D: Q\n" + FamilyH + UseF, "")]
    [InlineData("alias Family<[D.G.k of i32]>.H\n" + InheritedK + FamilyH + UseF, "UnresolvedBinding_Kd D.G.k")]
    [InlineData("alias Family<[Base.G.k of i32]>.H\n" + InheritedK + FamilyH + UseF, "")]
    [InlineData("alias Family<[Limits.n of i32]>.H\n" + LimitsN + "k\n" + FamilyH + "        public let k: isize = 3\n" + UseF, "CyclicBinding_Kd k|InvalidTypeFormation_Kd Limits.n")]
    [InlineData("alias Family<[Limits.n of i32]>.H\nalias Other<[Limits.p of i32]>.J\n" + LimitsN + "j\n    public let p: isize = k\nstruct Other<T>\n    public group J\n        public let j: isize = 3\n" + FamilyH + "        public let k: isize = 3\n" + UseF, "CyclicBinding_Kd k|InvalidTypeFormation_Kd Limits.n|InvalidTypeFormation_Kd Limits.p", "CyclicBinding_Kd j|InvalidTypeFormation_Kd Limits.n|InvalidTypeFormation_Kd Limits.p")]
    [InlineData("alias Family<[Limits.n of i32]>.H\n" + LimitsN + "D.G.k\n" + FamilyH + "        public open struct Q\n            public group G\n                public let k: isize = 3\nstruct D: Q\n" + UseF, "CyclicBinding_Kd Q|InvalidTypeFormation_Kd Limits.n")]
    public void ATargetsLengthReadsItsConstantWhereItIsDeclared(string source, string records, string? turned = null)
    {
        var parts = Regex.Split(source.TrimEnd('\n'), "\n(?! )");
        string[] reversed = [.. parts.Where(IsAlias).Reverse(), .. parts.Where(static x => !IsAlias(x)).Reverse()];
        foreach (var (program, expected) in new[] { (source, records), (string.Join('\n', reversed), turned ?? records) })
        {
            var c = CompilationTestHelper.Parse(program);
            Assert.Equal(expected.Length == 0, c.Bind().IsComplete);
            Assert.Equal(expected, string.Join('|', c.Binding.Issues.Select(static x => $"{x.Code} {x.Node}").Order(StringComparer.Ordinal)));
        }

        static bool IsAlias(string part) => part.StartsWith("alias ", StringComparison.Ordinal);
    }

    [Fact]
    public void AdaptationSyntaxIsNotPartOfLengthExpressions()
    {
        var c = MinimalEmissionTest.Analyze("let N = 4\nlet row: [(N@isize) of u8]");
        Assert.Contains(KotoTree.Walk(c.Kotonoha.RootKoto), static x => x.Akind == KotoKind.Error || x.CodeContext.RecoveryCause(x) is not null);
        Assert.False(c.Binding.Result.IsComplete);
    }

    [Fact]
    public void LocalConstantsProduceExecutableFixedArrays()
        => ScalarEmissionTest.EmitFixture("ConstantLengthLocal", "let N: isize = 2\nlet M = N + 1\nlet row: [M of string] = [\"one\", \"two\", \"three\"]\nConsole.writeLine(row[2])", "three\n");

    [Fact]
    public void SymbolicLengthsRetainExpandedPrivateConstants()
    {
        var c = MinimalEmissionTest.Analyze("group Dimensions\n    private let Width: isize = 4\n    public func f<length N>(row: [(N + Width) of u8]) => ()");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var array = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FixedArrayTypeKoto>());
        var expression = array.TypeOf()!.LengthExpression!;
        Assert.Equal(LengthOperation.Add, expression.Operation);
        var constant = expression.Left!.IsConstant ? expression.Left : expression.Right!;
        Assert.Equal(4, constant.Value);
        Assert.Null(constant.Parameter);
        Assert.Contains(c.Binding.Obligations, x => x.Kind == BindingObligationKind.TypeFormation && ReferenceEquals(x.Use, array.Length));
    }

    [Theory]
    [InlineData("i8")]
    [InlineData("u8")]
    [InlineData("i16")]
    [InlineData("u16")]
    [InlineData("i32")]
    [InlineData("u32")]
    [InlineData("i64")]
    [InlineData("u64")]
    [InlineData("isize")]
    [InlineData("usize")]
    [InlineData("i128")]
    [InlineData("u128")]
    public void EveryIntegerTypeChecksItsOwnIntermediateRange(string name)
    {
        var type = BoundType.Primitives[name];
        var width = type.Width;
        var max = (System.Numerics.BigInteger.One << (width - (type.IsSigned ? 1 : 0))) - 1;
        var declaration = $"let Max: {name} = {max}\n";
        var valid = MinimalEmissionTest.Analyze(declaration + "let row: [(Max - Max) of u8]");
        Assert.True(valid.Binding.Result.IsComplete, MinimalEmissionTest.Describe(valid));
        foreach (var expression in new[] { "(Max + 1) - Max", "(Max * 2) - Max" })
        {
            var invalid = MinimalEmissionTest.Analyze(declaration + $"let row: [({expression}) of u8]");
            Assert.False(invalid.Binding.Result.IsComplete);
            Assert.Contains(invalid.Binding.Issues, x => x.Node.FailureOf() == BindingRequirement.InvalidTypeFormation);
        }
    }

    [Fact]
    public void RebindingRecomputesChangedInitializerValues()
    {
        var c = MinimalEmissionTest.Analyze("let N: isize = 2\nlet row: [N of u8]");
        var variable = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<VariableKoto>().Single(x => x.NameKoto.IdentifierName == "N");
        var array = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FixedArrayTypeKoto>());
        var oldType = array.TypeOf();
        var replacementSource = MinimalEmissionTest.Analyze("3");
        var replacement = Assert.Single(KotoTree.Walk(replacementSource.Kotonoha.RootKoto).OfType<NumberLiteralKoto>());
        ParseTestHelper.Detach(replacement, new CodeBlockKoto(replacement.CodeContext));
        Assert.True(KotoHelper.Replace(variable, variable.InitializerKoto!, replacement));
        Assert.True(c.Bind().IsComplete);
        Assert.Equal(3, array.TypeOf()!.Length);
        Assert.NotSame(oldType, array.TypeOf());
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void ReloadAndWarmRebindingPreserveConstantLengths()
    {
        var c = MinimalEmissionTest.Analyze("let N: isize = 2\nlet row: [N of string] = [\"one\", \"two\"]\nConsole.writeLine(row[1])");
        using var original = new StringWriter();
        Assert.True(c.Generate(original), MinimalEmissionTest.Describe(c));
        var restored = CompilationTestHelper.Reload(c);
        restored.Bind();
        restored.Binding.CheckStartup(OutputKind.Application);
        restored.Analyze();
        using var writer = new StringWriter();
        Assert.True(restored.Generate(writer), MinimalEmissionTest.Describe(restored));
        Assert.Equal(original.ToString(), writer.ToString());
        ScalarEmissionTest.WriteFixture("ConstantLengthReload", writer.ToString(), "two\n");

        Assert.True(c.Bind().IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            if (!c.Bind().IsComplete)
            {
                throw new InvalidOperationException("Constant length Binding failed.");
            }
        }));
    }

    // SPEC 4.2 (O-79 (a)): a length is representable in the profile's isize in every Compilation, with or without a target; a
    // substituted length is bounded the same way (ValidLength).
    [Theory]
    [InlineData("func p<T>(x: ref/[0 of T]) => ()", true)]
    [InlineData("func p<T>(x: ref/[65536 of T]) => ()", true)]
    [InlineData("func p(x: ref/[9223372036854775807 of u8]) => ()", true)]
    [InlineData("group Sizes\n    public let M: usize = 2\nfunc p(x: ref/[(Sizes.M + 1) of u8]) => ()", true)]
    [InlineData("func take<length N>(x: ref/[N of u8]) => ()\nfunc p(x: ref/[4294967296 of u8]) => take(x)", true)]
    [InlineData("func p<T>(x: ref/[(-1) of T]) => ()", false)]
    [InlineData("func p(x: ref/[9223372036854775808 of u8]) => ()", false)]
    [InlineData("func p(x: ref/[(9223372036854775807 + 1) of u8]) => ()", false)]
    public void LengthsUseTheProfileWidthInEveryTargetMode(string source, bool valid)
    {
        string[] expected = valid ? [] : [nameof(Kimi.DiagnosticCode.InvalidTypeFormation_Kd)];
        Assert.Equal(expected, CompilationTestHelper.BindInEveryTargetMode(source));
    }

    private static void AssertLengthRecords(string source, string records)
        => Assert.Equal(records, string.Join(" | ", DiagnosticCorpus.LocatedRecords(source + LengthDeclarations)));
}
