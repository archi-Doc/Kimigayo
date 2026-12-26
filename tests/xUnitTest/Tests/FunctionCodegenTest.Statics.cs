// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.RegularExpressions;
using Kimi.Compiler;
using Kimi.Compiler.Backend;
using Kimi.Testing;
using Xunit;

namespace XunitTest;

// The statics of MIR code generation (R5 C7b; SPEC 22.4.3, 22.4.4, 22.5.1, 22.5.2; DECISIONS R5-M106): a StaticInit item's slot, state and
// ensure function, an access's state test, the fold of a constant StaticInit, a slot's registration, finish function and shutdown, and
// statics natively.
public sealed partial class FunctionCodegenTest
{
    // A Library's statics: first-access i32, bool and i128 ones; constant ones, legacy's folded set (a signed literal, a bool, a
    // parenthesized literal) and f32 and f64 literals; a non-literal 1 + 2; read by functions and by both instances of a generic one.
    private const string Statics =
        "group Values\n    public let count: i32 = start()\n    public let flag: bool = Values.count > 0\n    public let wide: i128 = make()\n" +
        "    public let minus: i64 = -5\n    public let yes: bool = true\n    public let paren: i32 = (7)\n    public let single: f32 = 0.1\n" +
        "    public let tenth: f64 = 0.1\n    public let sum: i32 = 1 + 2\n    func start() -> i32 => 4\n" +
        "    func make() -> i128 => 170141183460469231731687303715884105727\n" +
        "func read() -> i32 => Values.count + Values.paren + Values.sum\nfunc pick<T>(value: T) -> i32 => Values.count\n" +
        "func both() -> i32 => pick(1) + pick(true)\n" +
        "func others() -> bool => Values.flag and Values.yes and Values.minus < 0 and Values.single > 0.0 and Values.tenth > 0.0 and Values.wide > 0\n";

    // Statics shutdown destroys (SPEC 22.4.3): a `var`, a `let` and a string, whose value is one MIR constant; and a program that starts one.
    private const string Destroyed =
        "struct Res\n    let pad: i64 = 0\n    public let id: i32\n    public init(id: i32) => self.id = id\n    drop => Console.writeLine(\"res\")\n" +
        "group Held\n    public var first: Res = Res.init(1)\n    public let second: Res = Res.init(2)\n    public let text: string = \"ab\"\n";

    private const string DestroyedMain = Destroyed + "public func main() => _ = Held.first.id\n";

    // SPEC 22.4.3 (DECISIONS R5-M106): first-access statics initialized once, in dependency order, each printing when it runs: char, f32,
    // f64 and bool ones folded or not, one read through a generic function in a loop, and one whose initializer reads another.
    public static TheoryData<string, string, string> StaticPrograms => new()
    {
        {
            "StaticRows",
            "group Values\n    public let count: i32 = start()\n    public let letter: char = 'k'\n    public let small: f32 = 0.25\n" +
            "    public let flag: bool = check()\n    public let tenth: f64 = 0.1\n    public let first: i64 = 41\n" +
            "    public let next: i64 = Values.first + 1\n" +
            "    func start() -> i32\n        Console.writeLine(\"start\")\n        return 3\n" +
            "    func check() -> bool\n        Console.writeLine(\"check\")\n        return Values.count == 3\n" +
            "func read<T>(value: T) -> i32 => Values.count\nvar total: i64 = 0\nvar i: i32 = 0\nwhile i < 4\n" +
            "    total = total + Values.next + read(i)@i64\n    i += 1\n" +
            "require total == 180 and Values.flag and Values.letter == 'k' and Values.small == 0.25 and Values.tenth == 0.1 else => $abort(\"statics\")\n" +
            "Console.writeLine(\"done\")\n",
            "start\ncheck\ndone\n"
        },
        {
            // SPEC 11.8, 12.2, 13.7.1, 13.7.2, 22.4.3: a `var` read before a later operand's initializer writes it, a first write that initializes
            // and then replaces, an update whose right side starts the static or writes it, a `var` with a constant initializer beside an
            // equal one, a loop whose condition a callee ends, and a stored Closure's read.
            "StaticVarRows",
            "group Values\n    public var log: i32 = 1\n    public var twin: i32 = 1\n    public var first: i32 = start()\n    public var late: i32 = 4 + Values.log\n" +
            "    public var go: bool = true\n    public var rounds: u8 = 0\n" +
            "    func start() -> i32\n        Console.writeLine(\"start\")\n        log = log * 10 + 2\n        return 5\n" +
            "    public func next() -> i32\n        log += 1\n        return 10\n" +
            "    public func step()\n        rounds += 1\n        if rounds == 5 => go = false\n" +
            "let left = Values.log + Values.first\n" +
            "require left == 6 and Values.log == 12 and Values.twin == 1 else => $abort(\"order\")\n" +
            "Values.late = Values.log\nrequire Values.late == 12 else => $abort(\"first write\")\n" +
            "Values.log += Values.next()\nrequire Values.log == 23 else => $abort(\"update\")\n" +
            "var turns = 0\nwhile Values.go\n    turns += 1\n    Values.step()\nrequire turns == 5 and Values.rounds == 5 else => $abort(\"loop\")\n" +
            "let read: () -> i32 = func [] () => Values.log\nValues.log = 7\nrequire read() == 7 else => $abort(\"closure\")\nConsole.writeLine(\"done\")\n",
            "start\ndone\n"
        },
    };

    [Theory]
    [MemberData(nameof(StaticPrograms))]
    public void StaticProgramsRun(string name, string source, string stdout)
        => ScalarEmissionTest.EmitFixture(name, source, stdout);

    // SPEC 22.4.3 (DECISIONS R5-M106): a first-access static's slot, zero, and its state, Not started, are globals of its StaticInit item; its
    // ensure function Aborts with KIMI_E_STATIC_CYCLE at the location it receives when the slot has started, else marks it Initializing,
    // calls the StaticInit into the slot (a bool widened) and marks it Initialized.
    [Theory]
    [InlineData("count", "i32", 4, "call i32 @()", "store i32 %, ptr @, align 4")]
    [InlineData("flag", "i8", 1, "call i1 @()", "zext i1 % to i8", "store i8 %, ptr @, align 1")]
    [InlineData("wide", "i128", 16, "call i128 @()", "store i128 %, ptr @, align 16")]
    public void AStaticIsInitializedOnceByItsEnsureFunction(string name, string storage, int alignment, params string[] initialize)
    {
        var c = Analyze(Statics, OutputKind.Library);
        var ir = GeneratedIr.Parse(Generate(c));
        var definition = Assert.Single(ItemTexts(c, name));
        var slot = Regex.Match(definition, $@"(?m)^@(__kimi_static\d+) = internal global {storage} zeroinitializer, align {alignment}$").Groups[1].Value;
        Assert.Matches($@"(?m)^@{slot}_state = internal global i8 0, align 1$", definition);
        var ensure = ir.Function(slot + "_ensure");
        Assert.Equal("internal void (ptr, i64)", ensure.Signature);
        Assert.Equal(
            ["load i8, ptr @, align 1", "icmp ne i8 %, 0", "br i1 %, label %, label %", "call void @(i32 16, ptr %, i64 %, i64 -2)", "unreachable",
                "store i8 1, ptr @, align 1", .. initialize, "store i8 2, ptr @, align 1", "ret void"],
            ensure.Instructions.Select(static x => x.Shape));
        Assert.Equal(ensure.Parameters, ensure.Instructions[3].Operands);
        Assert.Same(Assert.Single(FunctionsOf(ir, c, name)), ensure.Instructions[6].Callee);
        Assert.Same(ir.Function("__kimi_abort"), ensure.Instructions[3].Callee);
    }

    // SPEC 22.4.3, 22.5.1 (DECISIONS R5-M106): an access of a slot that is not a constant reads its state and, unless Initialized, calls its
    // ensure function with the start of the Place expression, its qualifier included; both paths reach the access. Both instances of a
    // generic reader access the one slot (SPEC 22.4.4: one key per Field here).
    [Fact]
    public void AnAccessEnsuresItsSlotUnlessInitialized()
    {
        var c = Analyze(Statics, OutputKind.Library);
        var text = Generate(c);
        var ir = GeneratedIr.Parse(text);
        var ensure = ir.Function(Regex.Match(Assert.Single(ItemTexts(c, "count")), @"define internal void @(__kimi_static\d+_ensure)\(").Groups[1].Value);
        var read = Assert.Single(FunctionsOf(ir, c, "read"));
        Assert.Equal(2, read.Instructions.Count(static x => x.Shape == "icmp eq i8 %, 2")); // count's and sum's; paren folds.
        var test = read.Blocks.First(static x => x.Instructions.Any(static y => y.Shape == "icmp eq i8 %, 2"));
        Assert.Equal(["load i8, ptr @, align 1", "icmp eq i8 %, 2", "br i1 %, label %, label %"], test.Instructions.TakeLast(3).Select(static x => x.Shape));
        var (ready, cold) = (test.Successors[0], test.Successors[1]);
        var location = LocationText(Statics, "Values.count + Values.paren");
        Assert.Equal([$"call void @(ptr @, i64 {location.Length})", "br label %"], cold.Instructions.Select(static x => x.Shape));
        Assert.Same(ensure, cold.Instructions[0].Callee);
        Assert.Contains(Constant(location), text);
        Assert.Equal([ready], cold.Successors);
        Assert.Equal(3, read.Instructions.Count(static x => x.Shape == "load i32, ptr @, align 4")); // Each slot's value.
        Assert.All(FunctionsOf(ir, c, "pick"), x => Assert.Same(ensure, Assert.Single(CallsOf(x)).Callee));
        Assert.Equal(2, FunctionsOf(ir, c, "pick").Length);
    }

    // Package C 3.7's fold (DECISIONS R5-M106): a StaticInit whose block 0 holds only storage markers and one _0 = Use(Const), then Return,
    // is its slot's constant, spelled as an operand's (a float's exact double bits), with no state, ensure function or function, and its
    // reads test nothing; the old generator's folded set (signed and bool literals, parenthesized) is among them, 1 + 2 is not. It is never
    // unnamed_addr: each static is one Place, whose address a Borrow shows (SPEC 22.4.4), and at O2 two equal ones were one (PLAN G157 (23)).
    [Theory]
    [InlineData("minus", "i64 -5, align 8")]
    [InlineData("yes", "i8 1, align 1")]
    [InlineData("paren", "i32 7, align 4")]
    [InlineData("single", "float 0x3FB99999A0000000, align 4")]
    [InlineData("tenth", "double 0x3FB999999999999A, align 8")]
    public void AConstantStaticIsItsSlotsValue(string name, string constant)
    {
        var c = Analyze(Statics, OutputKind.Library);
        var ir = GeneratedIr.Parse(Generate(c));
        Assert.Matches($@"^@__kimi_static\d+ = internal constant {constant}\n$", Assert.Single(ItemTexts(c, name)));
        Assert.Matches(@"define internal i32 @__kimi_f\d+\(", Assert.Single(ItemTexts(c, "sum")));
        Assert.DoesNotMatch(@"__kimi_statics|@__kimi_static\d+_(link|finish)", Generate(c)); // Shutdown passes over every Scalar.
        Assert.Equal(2, Assert.Single(FunctionsOf(ir, c, "others")).Instructions.Count(static x => x.Shape == "icmp eq i8 %, 2")); // flag, wide.
    }

    // SPEC 22.4.3, 22.5.1: the ensure function of a slot shutdown concerns, a constant string's too, first asks whether shutdown began, with
    // the location it received, and registers the slot in its phase's chain (0 a `var`'s, 1 a `let`'s) after it is Initialized; its finish
    // function, which only its link names, marks it Finished before its Type's glue destroys it, whose failures report the declaration.
    [Theory]
    [InlineData("first", "var first", 0)]
    [InlineData("second", "let second", 1)]
    [InlineData("text", "let text", 1)]
    public void ASlotShutdownConcernsIsRegisteredAndFinished(string name, string declaration, int phase)
    {
        var c = Analyze(Destroyed, OutputKind.Library);
        var text = Generate(c);
        var ir = GeneratedIr.Parse(text);
        var definition = Assert.Single(ItemTexts(c, name));
        var slot = Regex.Match(definition, @"(?m)^@(__kimi_static\d+)_state = internal global i8 0, align 1$").Groups[1].Value;
        Assert.Contains($"\n@{slot}_link = internal global {{ ptr, ptr }} {{ ptr null, ptr @{slot}_finish }}, align 8\n", definition);
        var ensure = ir.Function(slot + "_ensure");
        Assert.Equal(
            ["call void @(ptr %, i64 %)", "load i8, ptr @, align 1", "icmp ne i8 %, 0", "br i1 %, label %, label %",
                "call void @(i32 16, ptr %, i64 %, i64 -2)", "unreachable", "store i8 1, ptr @, align 1", "call void @(ptr @)",
                "store i8 2, ptr @, align 1", $"call void @(ptr @, i64 {phase})", "ret void"],
            ensure.Instructions.Select(static x => x.Shape));
        Assert.Equal(ensure.Parameters, ensure.Instructions[0].Operands);
        Assert.Equal(
            [ir.Function("__kimi_statics_open"), ir.Function("__kimi_statics_register")],
            [ensure.Instructions[0].Callee, ensure.Instructions[9].Callee]);
        var finish = ir.Function(slot + "_finish");
        var location = LocationText(Destroyed, declaration);
        Assert.Equal(["store i8 3, ptr @, align 1", $"call void @(ptr @, ptr @, i64 {location.Length})", "ret void"], finish.Instructions.Select(static x => x.Shape));
        Assert.Equal("internal void (ptr, ptr, i64)", finish.Instructions[1].Callee!.Signature);
        Assert.Contains(Constant(location), text);
        Assert.Equal(2, Regex.Count(text, $@"@{slot}_finish\b")); // Its definition and its link.
    }

    // SPEC 22.4.3, IMPL 21.4.2: every entry runs shutdown once, after its root's call and before it ends the process, where the module holds a
    // slot shutdown concerns (Windows, Linux and its C path, whose main returns 0), and none otherwise; a Library with such a slot
    // defines the part and calls it nowhere.
    [Fact]
    public void AnEntryRunsShutdownAfterItsRoot()
    {
        const string Native = "group Native\n    #LibraryImport(\"codec\", \"codec_add\")\n    public unsafe func add(value: i32) -> i32\n";
        foreach (var (row, native, end) in new[]
        {
            (TargetProfile.Windows, string.Empty, "call"), (TargetProfile.Linux, string.Empty, "call"), (TargetProfile.Linux, Native, "ret"),
        })
        {
            var source = native.Length == 0 ? DestroyedMain : Destroyed + Native + "public func main()\n    _ = Held.first.id\n    unsafe => _ = Native.add(1)\n";
            var c = ForeignEmissionTest.AnalyzeAs(row, source, "static", OutputKind.Application);
            var ir = GeneratedIr.Parse(CompilationTestHelper.WriteIr(c));
            var entry = Assert.Single(ir.Functions, x => CallsOf(x).Any(y => y.Callee == ir.Function("__kimi_statics_shutdown")));
            var calls = CallsOf(entry);
            var shutdown = Assert.Single(calls, x => x.Callee == ir.Function("__kimi_statics_shutdown"));
            Assert.Same(Assert.Single(FunctionsOf(ir, c, "main")), calls[Array.IndexOf(calls, shutdown) - 1].Callee);
            Assert.Equal(end, NextOf(entry, shutdown).Opcode);
        }

        Assert.DoesNotContain("__kimi_statics", Generate(Statics + "public func main() => _ = read()\n"), StringComparison.Ordinal);
        var library = Generate(Analyze(Destroyed, OutputKind.Library));
        Assert.Equal(1, Regex.Count(library, "@__kimi_statics_shutdown\\b"));
    }

    // IMPL 20.6.1, SPEC 22.4.3: a test case's body is its startup body, so shutdown runs after each case's call, within the case, in the
    // shutdown phase, saved and restored in the one entry function.
    [Fact]
    public void ATestCaseRunsShutdownInItsPhase()
    {
        var c = Analyze(Destroyed + "#Test\nfunc one() => Held.first = Res.init(3)\n#Test\nfunc two() => ()\n");
        var ir = GeneratedIr.Parse(Generate(c));
        var entry = ir.Function(TargetProfile.Windows.EntrySymbol);
        var calls = CallsOf(entry);
        var shutdowns = calls.Where(x => x.Callee == ir.Function("__kimi_statics_shutdown")).ToArray();
        Assert.Equal(
            [Assert.Single(FunctionsOf(ir, c, "one")), Assert.Single(FunctionsOf(ir, c, "two"))],
            shutdowns.Select(x => calls[Array.IndexOf(calls, x) - 1].Callee));
        Assert.All(shutdowns, x => Assert.Equal((int)TestRuntime.Phase.Shutdown, PhaseOf(entry, x)));
        Assert.Equal(2, Windows(entry).Count(static x => x.Restore is not null));
        Assert.All(shutdowns, x => Assert.Equal("store i32 %, ptr @", NextOf(entry, x).Shape));
    }

    // IMPL 21.1.2: a part of a static's value is read at its offset in the slot, as a part of a local's (fail-before: at the slot's start,
    // whatever the projection, while every static was a Scalar).
    [Fact]
    public void APartOfAStaticIsAtItsOffset()
    {
        var c = Analyze(Destroyed + "func read() -> i32 => Held.second.id\n", OutputKind.Library);
        var read = Assert.Single(FunctionsOf(GeneratedIr.Parse(Generate(c)), c, "read"));
        var load = Assert.Single(read.Instructions, static x => x.Shape.StartsWith("load i32, ptr %", StringComparison.Ordinal) && x.Operands is [{ Opcode: "getelementptr" }]);
        Assert.Equal("getelementptr i8, ptr @, i64 8", load.Operands[0].Shape);
    }

    // SPEC 11.8, 22.4.3, 22.4.4: a `var` whose initializer folds is a global that starts with its value, never a constant, which may merge
    // with an equal one: its accesses load and store the slot and test nothing. A first-access one is ensured before a write as before a read.
    [Fact]
    public void AStaticThatCanBeSetIsAGlobalItsAccessesLoadAndStore()
    {
        var c = Analyze(
            "group Values\n    public var count: i32 = 7\n    public var twin: i32 = 7\n    public var late: i32 = start()\n    func start() -> i32 => 4\n" +
            "func bump() -> i32\n    Values.count = Values.count + 1\n    return Values.count\nfunc write() => Values.late = 3\n",
            OutputKind.Library);
        var ir = GeneratedIr.Parse(Generate(c));
        Assert.Matches(@"^@__kimi_static\d+ = internal global i32 7, align 4\n$", Assert.Single(ItemTexts(c, "count")));
        Assert.Matches(@"^@__kimi_static\d+ = internal global i32 7, align 4\n$", Assert.Single(ItemTexts(c, "twin")));
        var bump = Assert.Single(FunctionsOf(ir, c, "bump")).Instructions.Select(static x => x.Shape).ToArray();
        Assert.Equal(2, bump.Count(static x => x == "load i32, ptr @, align 4"));
        Assert.Equal(1, bump.Count(static x => x == "store i32 %, ptr @, align 4"));
        Assert.DoesNotContain("icmp eq i8 %, 2", bump);
        var write = Assert.Single(FunctionsOf(ir, c, "write"));
        Assert.Equal(1, write.Instructions.Count(static x => x.Shape == "icmp eq i8 %, 2"));
        Assert.Equal(1, write.Instructions.Count(static x => x.Shape == "store i32 %, ptr @, align 4"));
    }
}
