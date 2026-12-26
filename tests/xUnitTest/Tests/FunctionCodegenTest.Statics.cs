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
    // parenthesized literal) and f32 and f64 literals; a non-literal 1 + 2; aggregate, zero-sized and raw pointer ones, no Scalar; read by
    // functions and by both instances of a generic one.
    private const string Statics =
        "group Values\n    public let count: i32 = start()\n    public let flag: bool = Values.count > 0\n    public let wide: i128 = make()\n" +
        "    public let minus: i64 = -5\n    public let yes: bool = true\n    public let paren: i32 = (7)\n    public let single: f32 = 0.1\n" +
        "    public let tenth: f64 = 0.1\n    public let sum: i32 = 1 + 2\n    public let pair: (i32, i32) = (1, 2)\n    public let unit: () = ()\n" +
        "    public let none: [0 of i64] = []\n    public let pointer: raw/i32 = null\n    func start() -> i32 => 4\n" +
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
        {
            // SPEC 11.8, 12.2, 13.7.1, 22.4.3: aggregates without destruction: a `var` a call writes in a loop, read by its parts; each part of a
            // nested one its own bytes, by a constant and a checked position, also after a write of the second alone; an argument's Copy before
            // the callee writes the static; a value rebuilt from its own parts; operands secured before a later one's initializer writes them; an
            // enum a call writes after its binding's last use; a raw pointer followed; a zero-sized one, initialized once.
            "StaticAggregateRows",
            "struct Cell\n    Self is Copy\n    public var tag: u8\n    public var at: (i64, [2 of i32])\n    public init(tag: u8, a: i64, b: i32, c: i32)\n" +
            "        self.tag = tag\n        self.at = (a, [b, c])\nstruct Mark\n    Self is Copy\n    public init() => Console.writeLine(\"mark\")\n" +
            "group G\n    public var acc: (i64, [3 of i32]) = (0, [1, 2, 3])\n" +
            "    public var cells: [2 of Cell] = [Cell.init(1, 2, 3, 4), Cell.init(5, 6, 7, 8)]\n    public var pair: (i32, i32) = (1, 2)\n" +
            "    public let late: (i32, i32) = made()\n    public var phase: Option<i32> = .Some(1)\n    public var pointer: raw/(i32, i64) = null\n" +
            "    public let mark: Mark = Mark.init()\n    public let unit: () = ()\n    public var mixed: (i32, i64) = (1, 2)\n" +
            "    public var held: (u8, Cell, bool) = (1, Cell.init(2, 3, 4, 5), true)\n    public func step(i: i32)\n" +
            "        acc = (acc.0 + i@i64, [acc.1[1], acc.1[2], i])\n    public func put(i: isize, j: isize, v: i32) => cells[i].at.1[j] = v\n" +
            "    public func taken(p: (i32, i32)) -> i32\n        pair = (7, 8)\n        return p.0 + p.1\n    func made() -> (i32, i32)\n" +
            "        pair = (9, 9)\n        return (4, 5)\n    public func next(n: i32) => phase = if n < 3 => .Some(n + 1) else => .None\n" +
            "var i: i32 = 0\nvar sum: i64 = 0\nwhile i < 5\n    G.step(i)\n    sum += G.acc.1[0]@i64 * 10 + G.acc.0\n    i += 1\n" +
            "require sum == 100 and G.acc.1[2] == 4 else => $abort(\"loop\")\n" +
            "G.put(1, 1, 80)\nG.cells[0].at.0 = 20\nlet cell = G.cells[1]\n" +
            "require G.cells[0].tag == 1 and G.cells[0].at.0 == 20 and G.cells[0].at.1[0] == 3 and G.cells[0].at.1[1] == 4 else => $abort(\"first\")\n" +
            "require cell.tag == 5 and cell.at.0 == 6 and cell.at.1[0] == 7 and cell.at.1[1] == 80 else => $abort(\"second\")\n" +
            "require G.taken(G.pair) == 3 and G.pair.1 == 8 else => $abort(\"argument\")\n" +
            "G.pair = (G.pair.1, G.pair.0)\nrequire G.pair.0 == 8 and G.pair.1 == 7 else => $abort(\"rebuilt\")\n" +
            "let t = (G.pair.1, G.late.1, G.pair.1)\nrequire t.0 == 7 and t.1 == 5 and t.2 == 9 else => $abort(\"order\")\n" +
            "var seen = 0\nvar going = true\nwhile going\n    match G.phase\n        .Some(let n)\n            let v = n@follow\n            seen += v\n" +
            "            G.next(v)\n        .None => going = false\nrequire seen == 6 else => $abort(\"phase\")\n" +
            "var local: (i32, i64) = (1, 2)\nG.pointer = local@raw\nunsafe => (*G.pointer).1 = 6\nrequire local.0 == 1 and local.1 == 6 else => $abort(\"raw\")\n" +
            "G.mixed.1 = 0x0102030405060708\nrequire G.mixed.0 == 1 and G.mixed.1 == 0x0102030405060708 else => $abort(\"mixed\")\n" +
            "G.held.1.at = (30, [40, 50])\nrequire G.held.0 == 1 and G.held.1.tag == 2 and G.held.1.at.0 == 30 and G.held.1.at.1[1] == 50 and G.held.2 else => $abort(\"held\")\n" +
            "let a = G.mark\nlet b = G.mark\nlet u = G.unit\nConsole.writeLine(\"done\")\n",
            "mark\ndone\n"
        },
    };

    [Theory]
    [MemberData(nameof(StaticPrograms))]
    public void StaticProgramsRun(string name, string source, string stdout)
        => ScalarEmissionTest.EmitFixture(name, source, stdout);

    // SPEC 4.7.4, 22.5.1, 22.5.2: a position of a static's fixed array is checked, after the call that gives it.
    [Fact]
    public void AStaticsElementIsCheckedAgainstItsLength()
    {
        const string Source =
            "group G\n    public var list: [3 of i32] = [1, 2, 3]\n    public func far() -> isize\n        Console.writeLine(\"index\")\n        return 3\n" +
            "G.list[G.far()] = 5\nConsole.writeLine(\"no\")\n";
        ScalarEmissionTest.EmitFixture("StaticElementBounds", Source, "index\n", 1, "Hello.kimi:6:1: abort KIMI_E_INDEX_BOUNDS: Index out of bounds\n");
    }

    // SPEC 22.4.3 (DECISIONS R5-M106): a first-access static's slot, zero, and its state, Not started, are globals of its StaticInit item; its
    // ensure function Aborts with KIMI_E_STATIC_CYCLE at the location it receives when the slot has started, else marks it Initializing,
    // calls the StaticInit into the slot (a bool widened; an aggregate's result slot) and marks it Initialized. A constant of a Type that is
    // no Scalar (Unit) does not fold, and a slot of size 0 is an empty array.
    [Theory]
    [InlineData("count", "i32", 4, "call i32 @()", "store i32 %, ptr @, align 4")]
    [InlineData("flag", "i8", 1, "call i1 @()", "zext i1 % to i8", "store i8 %, ptr @, align 1")]
    [InlineData("wide", "i128", 16, "call i128 @()", "store i128 %, ptr @, align 16")]
    [InlineData("pair", "{ [0 x i32], [8 x i8] }", 4, "call void @(ptr @)")]
    [InlineData("unit", "[0 x i8]", 1, "call void @()")]
    [InlineData("none", "[0 x i8]", 8, "call void @()")]
    public void AStaticIsInitializedOnceByItsEnsureFunction(string name, string storage, int alignment, params string[] initialize)
    {
        var c = Analyze(Statics, OutputKind.Library);
        var ir = GeneratedIr.Parse(Generate(c));
        var definition = Assert.Single(ItemTexts(c, name));
        var slot = Regex.Match(definition, $@"(?m)^@(__kimi_static\d+) = internal global {Regex.Escape(storage)} zeroinitializer, align {alignment}$").Groups[1].Value;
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
        Assert.DoesNotMatch(@"_link|_finish", Assert.Single(ItemTexts(c, name))); // Shutdown passes over every Scalar.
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

    // SPEC 22.4.3: shutdown does not pass over a raw pointer or a stored borrow, whose destruction has no work: the slot is registered, and its
    // finish function marks it Finished alone. A constant of a Type that is no Scalar (null) does not fold.
    [Fact]
    public void ASlotWithoutDestructionWorkIsFinishedAllTheSame()
    {
        var c = Analyze(Statics, OutputKind.Library);
        var ir = GeneratedIr.Parse(Generate(c));
        var slot = Regex.Match(Assert.Single(ItemTexts(c, "pointer")), @"(?m)^@(__kimi_static\d+)_state = internal global i8 0, align 1$").Groups[1].Value;
        Assert.Same(ir.Function("__kimi_statics_open"), ir.Function(slot + "_ensure").Instructions[0].Callee);
        Assert.Equal(["store i8 3, ptr @, align 1", "ret void"], ir.Function(slot + "_finish").Instructions.Select(static x => x.Shape));
    }

    // SPEC 22.4.3, 15.2.3: shutdown passes over a slot of plain values exactly when OwnedOrigins of its Type is empty: every argument counts, an
    // unused one, a call signature's and what a declaration that it names stores (S) too; a pair layer's slot (D) where the instance's binder is a
    // borrow alone.
    [Theory]
    [InlineData("ref/i32 during static", true)]
    [InlineData("S", true)]
    [InlineData("(ref/i32 during static) -> ()", true)]
    [InlineData("P<Option<S>>", true)]
    [InlineData("D<ref/i32 during static>", true)]
    [InlineData("i32", false)]
    [InlineData("P<string>", false)]
    [InlineData("(i32) -> ()", false)]
    [InlineData("(ref/i32) -> ()", false)]
    [InlineData("D<i32>", false)]
    [InlineData("P<D<i32>>", false)]
    [InlineData("(E<i32>) -> ()", false)]
    public void ShutdownAsksOwnedOriginsOfASlotsType(string argument, bool registered)
    {
        var c = Analyze(
            "struct P<T>\n    public init() => ()\nstruct S\n    public let r: ref/i32 during static\n    public init(r: ref/i32 during static) => self.r = r\n" +
            "struct D<s/T>\n    s is owner or ref\n    public let x: s/T during static\n    public init(x: s/T during static) => self.x = x@move\n" +
            "struct E<s/T>\n    s is owner or ref\n    public let d: D<s/T>\n    public init(d: D<s/T>) => self.d = d@move\n" +
            $"group G\n    public let h: P<{argument}> = P<{argument}>.init()\n",
            OutputKind.Library);
        Assert.Empty(Records(c));
        Assert.Equal(registered, Assert.Single(ItemTexts(c, "h")).Contains("_finish", StringComparison.Ordinal));
    }

    // The same of a Type that no program writes, which a generic container's slot has by its instance (22.4.4): a Function Item and a Closure count
    // by their call signature as instantiated, whose per-call Origins do not count, and never by an argument that they bind (`size<T>`). A Field's
    // `static` counts beside a per-call argument (`lent`), through another container's pair too (`deep`), and not where the pair is an owner.
    [Theory]
    [InlineData("G.look", true)]
    [InlineData("G.result", true)]
    [InlineData("G.field", true)]
    [InlineData("G.same<ref/i32 during static>", true)]
    [InlineData("func (x: ref/i32 during static) -> i32 => 7", true)]
    [InlineData("(1, G.look)", true)]
    [InlineData("G.lent", true)]
    [InlineData("G.deep", true)]
    [InlineData("G.call", false)]
    [InlineData("G.view", false)]
    [InlineData("G.higher", false)]
    [InlineData("G.owned", false)]
    [InlineData("G.size<ref/i32 during static>", false)]
    [InlineData("G.same<i32>", false)]
    [InlineData("func (x: ref/i32) -> i32 => 7", false)]
    public void ShutdownAsksACallablesSignature(string callable, bool registered)
    {
        var c = Analyze(
            "struct P<T>\n    public let n: i32 = 1\n    public init() => ()\nstruct Slot<T>\n    T is Owned\n    public group G\n" +
            "        public let p: P<T> = P<T>.init()\nstruct S\n    public let r: ref/i32 during static\n    public init(r: ref/i32 during static) => self.r = r\n" +
            "struct D<s/T>\n    s is owner or ref\n    public let x: s/T during static\n    public init(x: s/T during static) => self.x = x@move\n" +
            "struct E<s/T>\n    s is owner or ref\n    public let d: D<s/T>\n    public init(d: D<s/T>) => self.d = d@move\n" +
            "struct V {a}\n    public let r: ref/i32 during a\n    public init(r: ref/i32 during a) => self.r = r\n" +
            "group G\n    public func look(x: ref/i32 during static) -> i32 => 7\n    public func result() -> Option<ref/i32 during static> => .None\n" +
            "    public func field(x: S) -> i32 => 7\n    public func same<T>(x: T) -> i32 => 7\n    public func call(x: ref/i32) -> i32 => 7\n" +
            "    public func view(x: V{a}) -> i32 => 7\n    public func higher(f: (ref/i32) -> i32) -> i32 => 7\n    public func size<T>() -> i32 => 7\n" +
            "    public func lent(x: D<ref/i32 during a>) -> i32 => 7\n    public func deep(x: E<ref/i32 during a>) -> i32 => 7\n    public func owned(x: E<i32>) -> i32 => 7\n" +
            "func probe<T>(value: T) -> i32\n    T is Owned\n    return Slot<T>.G.p.n\n" +
            $"func use() -> i32\n    let f = {callable}\n    return probe(f)\n",
            OutputKind.Library);
        Assert.Empty(Records(c));
        Assert.Equal(registered, Assert.Single(ItemTexts(c, "p")).Contains("_finish", StringComparison.Ordinal));
    }

    // SPEC 22.4.3, IMPL 21.4.2: every entry runs shutdown once, after its root's call and before it ends the process, where the module holds a
    // slot shutdown concerns (Windows, Linux and its C path, whose main returns 0, and a platform's), and none otherwise; a Library with such a slot
    // defines the part and calls it nowhere.
    [Fact]
    public void AnEntryRunsShutdownAfterItsRoot()
    {
        const string Native = "group Native\n    #LibraryImport(\"codec\", \"codec_add\")\n    public unsafe func add(value: i32) -> i32\n";
        foreach (var (row, source, end) in new[]
        {
            (TargetProfile.Windows, DestroyedMain, "call"), (TargetProfile.Linux, DestroyedMain, "call"),
            (TargetProfile.Linux, Destroyed + Native + "public func main()\n    _ = Held.first.id\n    unsafe => _ = Native.add(1)\n", "ret"),
            (TargetProfile.None, DestroyedMain + KernelSources.FieldlessBoard, "call"),
        })
        {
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

    // SPEC 3.4.1, 4.7.4, 22.4.3: a part of a static is its slot's address, then each step, a Field's offset or a checked position's, after the
    // slot's ensure, for a store, whose value is secured first, as for a load (fail-before: the slot's own address, no step and no check).
    [Fact]
    public void APartOfAStaticIsAStepFromItsSlot()
    {
        var c = Analyze(
            "group Values\n    public var pair: (i32, i32) = (1, 2)\n    public var list: [3 of i32] = [1, 2, 3]\n" +
            "func put() => Values.pair.1 = 3\nfunc at(i: isize) -> i32 => Values.list[i]\n",
            OutputKind.Library);
        var ir = GeneratedIr.Parse(Generate(c));
        AssertSteps("put", ["store i32 3, ptr %, align 4", "icmp eq i8 %, 2", "getelementptr i8, ptr @, i64 4", "store i32 %, ptr %, align 4"]);
        AssertSteps("at", ["icmp eq i8 %, 2", "icmp uge i64 %, 3", "getelementptr i8, ptr @, i64 %"]);

        void AssertSteps(string function, string[] steps)
            => Assert.Equal(steps, Assert.Single(FunctionsOf(ir, c, function)).Instructions.Select(static x => x.Shape).Where(x => Array.IndexOf(steps, x) >= 0));
    }
}
