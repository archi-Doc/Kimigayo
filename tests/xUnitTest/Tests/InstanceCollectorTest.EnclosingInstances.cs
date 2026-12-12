// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Compiler.Backend;
using Kimi.Compiler.Mir;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

// NestedFunctionsNeedTheirEnclosingInstance's companion for definitions outside a named function's body (unit fi-closure, DECISIONS
// R5-M157; BU-60): a Closure in a generic struct's Field initializer or getter, and a function declared in one.
public sealed partial class InstanceCollectorTest
{
    // SPEC 8.13.3, 6.1.3 (R7-P7b-2, design-b2a D, twin key6): View's Closure read in its own frame (`self.q`, no context) and through
    // `View during static` (`w.q`, a held context differing only in Origins): one Closure item (TyCtxtTest reads it too).
    internal const string ViewKey = "struct View {source}\n    public let data: ref/i32 during source\n    public let q = func [] () -> isize => 4\n" +
        "    public init(data: ref/i32 during source) => self.data = data\n    public func mine(self: ref/Self) -> isize\n        let c = self.q\n" +
        "        return c()\nfunc pick(w: ref/(View during static)) -> isize\n    let d = w.q\n    return d() + w.mine()\nConsole.writeLine(\"ok\")\n";

    // A Closure whose body depends on the struct's T, one naming no slot, one declaring a function that depends on T, and the uses of the
    // struct's two instances.
    private const string Capacity = "Array<T>.init(capacity: 4).capacity";
    private const string Sized = "func [] () -> isize => " + Capacity;
    private const string Four = "func [] () -> isize => 4";
    private const string Sizer = "func [] () -> isize\n        func size() -> isize => " + Capacity + "\n        return size()";
    private const string Built = "let a = Box<i32>.init()\nlet b = Box<i64>.init()\n";
    private const string Got = "let a = Box<i32>.init().get()\nlet b = Box<i64>.init().get()\n";
    private const string Read = "let a = Box<i32>.init().size\nlet b = Box<i64>.init().size\n";
    private const string Stored = "    public func get(self: ref/Self) -> isize => self.f()\n" + Got;
    private const string Inner = "let a = Outer<i32>.Inner.init()\nlet b = Outer<i64>.Inner.init()\n";

    // The struct's declaration up to a definition: a Field initializer's (also in a struct nested in a generic one), a constructor's (also a
    // method's) and a getter's; a constructor after a Field; a getter's body declaring a function; a closed struct's Field initializer with
    // a Closure.
    private const string FieldHead = "struct Box<T>\n    var v: isize = ";
    private const string ItemBox = "struct Box<T>\n    public var p = func [] ()\n        func size() -> isize => " + Capacity + "\n        return size" + Init;
    private const string GroupStaticHead = "struct Box<T>\n    public init() => ()\n    public group G\n        public let s = ";
    private const string GroupStaticCall = "\nlet n = Box<i32>.G.s()\n";
    private const string NestedHead = "struct Outer<T>\n    public struct Inner\n        var v: isize = ";
    private const string Plain = "struct Box<T>\n    var v: isize\n    public init() => self.v = ";
    private const string GetterHead = Plain + "0\n    public computed size: isize\n        get() -> isize";
    private const string Init = "\n    public init() => ()\n";
    private const string Make = "\n            func make() -> isize => " + Capacity + "\n            return make()\n";
    private const string ClosedField = "struct Box\n    var v: isize = (func [] () -> isize => Array<i32>.init(capacity: 4).capacity)()";

    // The form, the program, its Closure items and the collector's records (code and source text, joined by " | ").
    public static TheoryData<string, string, int, string> EnclosedCases => new()
    {
        { "initializer", $"{FieldHead}({Sized})(){Init}{Built}", 2, string.Empty },
        { "two constructors", $"{FieldHead}({Sized})(){Init}    public init(n: isize) => ()\n{Built}", 2, string.Empty },
        { "two constructors of one instance", $"{FieldHead}({Sized})(){Init}    public init(n: isize) => ()\nlet a = Box<i32>.init()\nlet b = Box<i32>.init(n: 1)\n", 1, string.Empty },
        { "erased", $"struct Box<T>\n    T is Owned\n    var f: () -> isize = {Sized}{Init}{Built}", 2, string.Empty },
        { "stored, called in a method", $"struct Box<T>\n    var f = {Sized}{Init}{Stored}", 2, string.Empty },
        { "nested Type", $"{NestedHead}({Sized})()\n        public init() => ()\n{Inner}", 2, string.Empty },
        { "naming no slot", $"{FieldHead}({Four})(){Init}{Built}", 2, string.Empty },
        { "function in the initializer", $"{FieldHead}({Sizer}\n    )(){Init}{Built}", 2, string.Empty },
        { "function in the initializer, an owner with an Origin position", $"{BoxHead}p = {Sizer}{BoxInit}func use(x: ref/i32) -> isize\n    let b = Box<ref/i32>.init(v: x)\n    let g = b.p\n    return g()\n{Ok}", 1, string.Empty },
        { "function in a getter", $"{GetterHead}{Make}{Read}", 0, string.Empty },
        { "item of a function in the initializer", $"{ItemBox}let a = Box<i32>.init().p()\nlet b = Box<i64>.init().p()\nlet n = a() + b()\n", 2, string.Empty },
        { "item of a function in the initializer, erased", $"{ItemBox}let e: () -> isize = Box<i32>.init().p()\nlet n = e()\n", 1, string.Empty },
        { "getter", $"{GetterHead} => ({Sized})()\n{Read}", 2, string.Empty },
        { "constructor", $"{Plain}({Sized})()\n{Built}", 2, string.Empty },
        { "method", $"{Plain}0\n    public func get(self: ref/Self) -> isize => ({Sized})()\n{Got}", 2, string.Empty },
        { "specialization", $"{Plain}0\n    public func f<U>(x: U) -> isize => 1\n    specialize func f<i32>(x: i32) -> isize => ({Sized})()\nlet a = Box<i32>.f(5)\nlet b = Box<i64>.f(5)\n", 2, string.Empty },
        { "specialization, an inherited Origin binder", $"{Plain}0\n    public func f<U>(x: ref/U) -> isize => 1\n    specialize func f<i32>(x: ref/i32) -> isize\n        let c = func () -> isize\n            _ = x\n            return {Capacity}\n        return c()\nlet five: i32 = 5\nlet a = Box<i32>.f(five@ref)\nlet b = Box<i64>.f(five@ref)\n", 2, string.Empty },
        { "closed struct", $"{ClosedField}{Init}let a = Box.init()\n", 1, string.Empty },
        { "no definition", $"{FieldHead}{Capacity}{Init}{Built}", 0, string.Empty },
        { "stored, read through another instance", $"struct Box<T>\n    var f = {Sized}{Init}{Cross}", 2, string.Empty },
        { "a function's Closure in a held context", Program(GenericClosureIdentityTest.HeldContext), 4, string.Empty },
        { "the same with an Origin parameter", Program(GenericClosureIdentityTest.HeldContextRef), 4, string.Empty },
        { "a held context in a held context", Program(GenericClosureIdentityTest.HeldContextNested), 6, string.Empty },
        { "holder in the owner's frame", HolderFrame, 1, string.Empty },
        { "own frame and an instance differing only in Origins", ViewKey, 1, string.Empty },
    };

    // A stored Closure of Box<i64> read and called in Box<i32>'s method.
    private const string Cross = "    public func cross(self: ref/Self, other: Box<i64>) -> isize\n        let g = other.f\n        return g()\n" +
        "let a = Box<i32>.init().cross(Box<i64>.init())\n";

    // A Closure passing its T through, and two owners whose erased instance, Box<ref/i32>, has an Origin position: one static, one not.
    private const string Pass = "func [] (x: T) -> T => x";
    private const string PassBox = BoxHead + "f = " + Pass + BoxInit;

    // Box<T> holding a T and one Closure Field (its declaration between the two).
    private const string BoxHead = "struct Box<T>\n    T is Copy\n    public var v: T\n    public var ";
    private const string BoxInit = "\n    public init(v: T) => self.v = v\n";

    // Box<T> with a Closure naming T, and GV<T>{o}'s member reading its own instance's and another owner's Closure.
    private const string SizedBox = "struct Box<T>\n    public var n = " + Sized + "\n    public init() => ()\n";
    private const string SelfOwner = "struct GV<T> {o}\n    T is Copy\n    let r: ref/i32 during o\n    public var n = " + Sized +
        "\n    public init(r: ref/i32 during o) => self.r = r\n    public func pick(self: ref/Self, c: bool, x: ref/i32) -> isize\n        let other = GV<T>.init(x)\n";

    private const string UseSelf = "\nfunc use(x: ref/i32) -> isize\n    let v = GV<i64>.init(x)\n    return v.pick(true, x)\nConsole.writeLine(\"ok\")\n";

    // Box<T>'s member joining self.n and Holder<T>.g (Box<U>.init().n): one Closure Type in the owner's frame.
    private const string HolderFrame = SizedBox + "    public func pick(self: ref/Self, c: bool) -> isize\n        let h = Holder<T>.init()\n" +
        "        let g = if c => self.n else => h.g\n        return g()\nstruct Holder<U>\n    public var g = Box<U>.init().n\n    public init() => ()\n" +
        "let k = Box<i64>.init().pick(true)\n";

    // R7-P7b-2 (design-b2a R1 and N4, F's held twins): Box<T>'s k stored, read and called; N's need of an Owned T; m's inner literal
    // returning k read in Box<ref/i32> under m's x; and W {a}, whose `a` only g's held instance Box<ref/i32 during a> names.
    private const string HeldBox = BoxHead + "k = " + Four + BoxInit;

    // R7-P7b-2 (design-b23-stop7 §1, its twins cva-vbn): Box<T>'s k naming T only as a parameter (contravariant) and o naming it only in
    // its result (covariant), HeldBox's k naming no T (invariant); a static and a per-call Box, and a place's two held instances.
    private const string ParameterBox = BoxHead + "k = func [] (y: T) -> isize => 4" + BoxInit;
    private const string ResultBox = BoxHead + "o = func [] () -> Option<T> => .None" + BoxInit;
    private const string PickSX = "func pick(s: ref/i32 during static, x: ref/i32) -> ";
    private const string TwoBoxes = "    let bs = Box<ref/i32 during static>.init(v: s)\n    let bx = Box<ref/i32>.init(v: x)\n";
    private const string PickPlace = "func pick(s: ref/Box<ref/i32 during static>, w: ref/Box<ref/i32 during a>) -> ";
    private const string Ok = "Console.writeLine(\"ok\")\n";

    // SPEC 4.3.1, 15.3.6, 15.3.5 (R7-P7b-2, B's ruling (m) Q2; R7-P7b-3): an array place of two held Closure values whose `r` names
    // `source` only in its result (covariant): the place's Type keeps the held meet (`View during a`) through RebuildParts, so either
    // order is accepted (before R7-P7b-3: UnresolvedBinding_Kd at the place, DECISIONS BU-73's limit).
    private const string ViewPlace = "struct View {source}\n    public let data: ref/i32 during source\n" +
        "    public let r = func [] () -> Option<ref/i32 during source> => .None\n    public init(data: ref/i32 during source) => self.data = data\n" +
        "func pick(s: ref/(View during static), w: ref/(View during a)) -> isize\n";

    private const string HeldNeed = "struct N\n    public func need<T>(value: T) -> isize\n        T is Owned\n        return 4\n";
    private const string HeldMade = "    let m = func (x: ref/i32)\n        let h = Box<ref/i32>.init(v: x).k\n        return func [h] () => h\n" +
        "    let g = m(y)\n    let h2 = g()\n";

    private const string HeldW = "struct Box<T>\n    public var k = func [] () -> isize => 4\n    public init() => ()\nstruct W {a}\n" +
        "    public var g = Box<ref/i32 during a>.init().k\n    public init() => ()\n";

    // The form, the program and its records.
    public static TheoryData<string, string, string> OneInstanceCases => new()
    {
        { "self joined", $"{SelfOwner}        let g = if c => self.n else => other.n\n        return g(){UseSelf}", "UnprovenOriginRelation_Kd if c => self.n else => other.n; UnprovenOriginRelation_Kd if c => self.n else => other.n" }, // R7-I2 e1 (I2D2-51 item 2, class 2 under F3): neither direction proven, two.
        { "self assigned", $"{SelfOwner}        var g = self.n\n        g = other.n\n        return g(){UseSelf}", "UnprovenOriginRelation_Kd other.n" },
        { "holder in the owner's frame", HolderFrame, string.Empty },
        { "a place of result Origins, static first (vb1)", $"{ResultBox}{PickPlace}isize\n    let gs = [s.o, w.o]\n    return 4\n{Ok}", string.Empty },
        { "a place of result Origins, a first (vb2)", $"{ResultBox}{PickPlace}isize\n    let gs = [w.o, s.o]\n    return 4\n{Ok}", string.Empty },
        { "view place, static first", $"{ViewPlace}    let gs = [s.r, w.r]\n    return 4\n{Ok}", string.Empty },
        { "view place, a first", $"{ViewPlace}    let gs = [w.r, s.r]\n    return 4\n{Ok}", string.Empty },
        {
            "two instances",
            $"{PassBox}func two(x: ref/i32, w: ref/i64) -> ()\n    let a = Box<ref/i32>.init(v: x)\n    let b = Box<ref/i64>.init(v: w)\n    var g = a.f\n    g = b.f\n    return\nConsole.writeLine(\"ok\")\n",
            "TypeMismatch_Kd b.f"
        },
        {
            "two instances erased",
            $"{SizedBox}func use(y: ref/i32, z: ref/i64) -> isize\n    let a = Box<ref/i32>.init()\n    let b = Box<ref/i64>.init()\n" +
                "    let ea: () -> isize = a.n\n    let eb: () -> isize = b.n\n    return ea() + eb()\nConsole.writeLine(\"ok\")\n",
            "UnprovenConstraint_Kd a.n; UnprovenConstraint_Kd b.n"
        },
        {
            "two static instances erased",
            $"{SizedBox}func use(y: ref/i32 during static, z: ref/i64 during static) -> isize\n    let a = Box<ref/i32 during static>.init()\n" +
                "    let b = Box<ref/i64 during static>.init()\n" +
                "    let ea: () -> isize = a.n\n    let eb: () -> isize = b.n\n    return ea() + eb()\nConsole.writeLine(\"ok\")\n",
            string.Empty
        },
        {
            "a held row its signature does not name (wv)",
            "struct GV {o}\n    let r: ref/i32 during o\n    public var n = func [] () -> isize => 4\n    public init(r: ref/i32 during o) => self.r = r\n" +
                "func use(x: ref/i32) -> isize\n    let v = GV.init(x)\n    let f = v.n\n    return f()\nConsole.writeLine(\"ok\")\n",
            string.Empty
        },
        {
            "a held Type captured and called (wa)",
            $"{HeldBox}func pick(x: ref/i32) -> isize\n    let bx = Box<ref/i32>.init(v: x)\n    let h = bx.k\n    let g = func [h] () -> isize => h()\n" +
                "    return g()\nConsole.writeLine(\"ok\")\n",
            string.Empty
        },
        {
            "an Origin only a held instance names, unequal (w4)",
            $"{HeldW}func take(w: W during static) -> isize => 4\nfunc pick(x: ref/i32) -> isize\n    let w: W during x = W.init()\n" +
                "    return take(w@move)\nConsole.writeLine(\"ok\")\n",
            "UnprovenOriginRelation_Kd w@move"
        },
        {
            "an Origin only a held instance names, equal (w4v)",
            $"{HeldW}func take(w: W during x, x: ref/i32) -> isize => 4\nfunc pick(x: ref/i32) -> isize\n    let w: W during x = W.init()\n" +
                "    return take(w@move, x)\nConsole.writeLine(\"ok\")\n",
            string.Empty
        },
        { "a held instance returned by a literal (held)", $"{HeldBox}func pick(y: ref/i32) -> isize\n{HeldMade}    return h2()\nConsole.writeLine(\"ok\")\n", string.Empty },
        {
            "the same, Owned under a static Origin (heldn)",
            $"{HeldBox}{HeldNeed}func pick(y: ref/i32 during static) -> isize\n{HeldMade}    return N.need(h2)\nConsole.writeLine(\"ok\")\n",
            string.Empty
        },
        {
            "the same, Owned under a per-call Origin (heldi)",
            $"{HeldBox}{HeldNeed}func pick(y: ref/i32) -> isize\n{HeldMade}    return N.need(h2)\nConsole.writeLine(\"ok\")\n",
            "UnprovenConstraint_Kd N.need(h2)"
        },
        { "a parameter's held Origin, assigned (cva)", $"{ParameterBox}{PickSX}isize\n{TwoBoxes}    var g = bx.k\n    g = bs.k\n    return g(s)\n{Ok}", string.Empty },
        { "the same, called with x (cvai)", $"{ParameterBox}{PickSX}isize\n{TwoBoxes}    var g = bx.k\n    g = bs.k\n    return g(x)\n{Ok}", "UnprovenOriginRelation_Kd bs.k" },
        {
            "a result's held Origin, assigned (cvoi)",
            $"{ResultBox}{PickSX}Option<ref/i32 during static>\n{TwoBoxes}    var g = bs.o\n    g = bx.o\n    return g()\n{Ok}",
            "UnprovenOriginRelation_Kd g()"
        },
        { "an invariant held Origin, assigned (nva)", $"{HeldBox}{PickSX}isize\n{TwoBoxes}    var g = bx.k\n    g = bs.k\n    return g()\n{Ok}", "UnprovenOriginRelation_Kd bs.k" },
        {
            "the same, both static (nvav)",
            $"{HeldBox}func pick(s: ref/i32 during static, t: ref/i32 during static) -> isize\n    let bs = Box<ref/i32 during static>.init(v: s)\n" +
                $"    let bt = Box<ref/i32 during static>.init(v: t)\n    var g = bs.k\n    g = bt.k\n    return g()\n{Ok}",
            string.Empty
        },
        {
            "the place read and called (vbr)",
            $"{ResultBox}{PickPlace}Option<ref/i32 during static>\n    let gs = [s.o, w.o]\n    let h = gs[0]\n    return h()\n{Ok}",
            "UnprovenOriginRelation_Kd h()"
        },
        { "a place of invariant Origins (vbn)", $"{HeldBox}{PickPlace}isize\n    let gs = [s.k, w.k]\n    return 4\n{Ok}", "UnprovenOriginRelation_Kd s.k" },
        {
            "an Origin only a held instance's parameter names (kv)",
            "struct Box<T>\n    public var k = func [] (y: T) -> isize => 4\n    public init() => ()\nstruct Keep {a}\n    public var g = Box<ref/i32 during a>.init().k\n" +
                "    public init() => ()\nfunc take(k: Keep during static) -> isize => 4\nfunc pick(x: ref/i32) -> isize\n    let k: Keep during x = Keep.init()\n" +
                "    return take(k@move)\nConsole.writeLine(\"ok\")\n",
            string.Empty
        },
    };

    // SPEC 6.1.3, 6.3.3, 8.13.3 (DECISIONS R5-M43, R5-M157, BU-60): an instance of a definition generic in its context holds the instance it
    // instantiates in. A Closure in a generic struct's Field initializer (also a nested struct's), wherever it is made, called, erased or
    // stored and called from a method's instance, and whether or not its body names a slot, holds its Type's instance: one item per
    // instance, shared by every constructor and member, also when read through another instance (before: each request of its body was
    // the EnclosingInstance gap). Its held instance holding a generic function's Closure (Holder<C>), also through a function with an Origin
    // parameter or inside a second held context, is closed in each of the function's instances: one key per instance, none open (before:
    // InternalInvariant_Kd, R5's B1). An owner instance with an Origin position is no longer withheld (O-560 (a); its reads are
    // AnOwnerWithAnOriginPositionIsReadThroughItsInstance's; before: that gap, PLAN G300). A
    // function nested in such an initializer or in a generic getter holds its chain's columns, as in a method, and its call has no record
    // (DECISIONS R7-M153; before: the EnclosingInstance gap at its call, PLAN G149). A Closure in a getter, a constructor, a method or a
    // specialization's body (before R7-P7c: InternalInvariant_Kd; also capturing a parameter whose Origin binder the specialization
    // inherits, SPEC 8.13.2) has one item per instance, a closed struct's initializer Closure is a root and an initializer
    // without a definition has none, each without a record. Every admitted representative closes its body: also Box<i64>'s n where Box<T>'s
    // member joins self.n and Holder<T>.g, the evidence for OneInstanceModuloOriginsHasOneClosureType's accepted row (BU-60's condition).
    [Theory]
    [MemberData(nameof(EnclosedCases))]
    public void DefinitionsOutsideAFunctionBodyNeedTheirEnclosingInstance(string form, string source, int closures, string records)
    {
        var c = MirBuildTest.Compile(source);
        Assert.True(c.Binding.Result.IsComplete, form + ": " + MinimalEmissionTest.Describe(c));
        var program = c.BuildMir();
        Assert.Empty(program.Findings);
        var set = new InstanceCollector(c.Types, c.Layout).Run(program, 1);
        Assert.Equal(records, string.Join(" | ", program.Records(MirRecordClass.Collection).Select(x => $"{x.Code} {Text(c.SyntaxOf(x.Subject))}")));
        Assert.Equal(closures, set.Items.ToArray().Count(static x => x.Key.Body.Def.Kind == MirBodyKind.Closure));
        Assert.All(set.Items.ToArray(), x => Assert.True(Closed(c, program, x), form));

        string Text(Koto node) => source.Substring(node.Span.Start, node.Span.Length);
    }

    // SPEC 3.2.1, 6.1.3, 8.13.3 (PLAN G846; DECISIONS R5-M157): the Item of a function declared in a Field initializer's Closure holds its
    // Container's instance, which its substitution carries as its declaring Type (TyCtxt.SubstOfItem), so a call of the Item value
    // admits one item of the function per instance (before: the EnclosingInstance gap at `return size`). A direct call of such a
    // function admits one item per instance too ("function in the initializer"; DECISIONS R7-M153).
    [Fact]
    public void AnItemOfAFieldInitializersFunctionHasOneItemPerInstance()
    {
        var c = MirBuildTest.Compile(ItemBox + "let a = Box<i32>.init().p()\nlet b = Box<i64>.init().p()\nlet n = a() + b()\n");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var program = c.BuildMir();
        var set = new InstanceCollector(c.Types, c.Layout).Run(program, 1);
        Assert.Empty(program.Records(MirRecordClass.Collection));
        var items = set.Items.ToArray().Where(x => x.BodyOrdinal >= 0 && program.Body(x.BodyOrdinal).Key.Decl?.Declaration is FunctionKoto { IsAnonymous: false, Name: "size" }).ToArray();
        Assert.Equal(["Box<i32>", "Box<i64>"], items.Select(static x => TyCtxt.Name(x.Representative!.Declaring!)).Order(StringComparer.Ordinal));
    }

    // SPEC 6.1.3, 15.3.5, 14.9.2 (the owner's O-560 (a); R7-P7b-2 commit 2): an owner instance with an Origin position, Box<ref/i32 during
    // static> or Box<ref/i32>, holds its Closure's instance with its Origins, so each read is judged (before: the EnclosingInstance gap at
    // the literal, PLAN G300, beside Binding's NoApplicableOverload_Kd at a call whose signature names T). `f` names T as a parameter and
    // a result, so its held slot is invariant: the join of the two owners' reads relates its Origins (14.9.2 step 2), `x outlives static`
    // unproven (before: the located Unsupported_Kd at FailJoin), the
    // assignment needs x outlives static at `bs.f`, and a static owner's read called with a static argument is accepted.
    [Theory]
    [InlineData("let g = if c => bs.f else => bx.f", "UnprovenOriginRelation_Kd if c => bs.f else => bx.f")] // R7-I2 e1 (I2D2-51 item 2, class 2 under F3): one unproven direction.
    [InlineData("var g = bx.f\n    g = bs.f", "UnprovenOriginRelation_Kd bs.f")]
    [InlineData("let g = bs.f\n    _ = g(s)", "")]
    public void AnOwnerWithAnOriginPositionIsReadThroughItsInstance(string body, string records)
        => Assert.Equal(records, CheckRecords(OriginPositionOwners(body)));

    // DECISIONS R5-M157, BU-60 (N5): a generic container's group has no instance (its statics' storage is keyed by their symbols, X33 (a),
    // R5-M82), so its static's Closure was closed in no instance and its body is requested in the Closure's own identity: the
    // EnclosingInstance gap at the call, beside the static-storage gap at the declaration and Binding's record at the access, whether or
    // not the body names a slot (before: admitted under the group's open identity, the call's record lost).
    [Theory]
    [InlineData(Four)]
    [InlineData(Sized)]
    public void AGroupStaticsClosureIsTheGap(string closure)
        => Assert.Equal(
            $"Unsupported_Kd let s = {closure}; Unsupported_Kd Box<i32>.G.s; Unsupported_Kd Box<i32>.G.s()",
            CheckRecords($"struct Box<T>\n    T is Owned\n    public init() => ()\n    public group G\n        public let s = {closure}\nlet n = Box<i32>.G.s()\n"));

    // SPEC 3.2.1, 6.1.3, 15.2.3, 7.7.4 (the owner's O-249 Q4 (a); PLAN G846, G856): without `T is Owned` the rows above are invalid: a Closure in
    // `Box<T>` holds Box's T in its instantiation, so its erasure in a Field (DefinitionsOutsideAFunctionBodyNeedTheirEnclosingInstance's
    // "erased" until G856) and a static holding it (AGroupStaticsClosureIsTheGap's programs) need T Owned. A static that Binding rejects
    // publishes no body of a Closure in its initializer, and a call of that Closure through the failed access is checked as a request
    // and then rests on Binding's record (InstanceCollector.Callee, as ACallOfAClosureBindingDidNotPublishRestsOnBindingsRecord's).
    [Theory]
    [InlineData("struct Box<T>\n    var f: () -> isize = " + Sized + Init + Built, "UnprovenConstraint_Kd " + Sized)]
    [InlineData(GroupStaticHead + Four + GroupStaticCall, "UnprovenConstraint_Kd let s = " + Four + "; Unsupported_Kd Box<i32>.G.s; Unsupported_Kd Box<i32>.G.s()")]
    [InlineData(GroupStaticHead + Sized + GroupStaticCall, "UnprovenConstraint_Kd let s = " + Sized + "; Unsupported_Kd Box<i32>.G.s; Unsupported_Kd Box<i32>.G.s()")]
    public void ADefinitionOutsideABodyNeedsItsContainersParametersOwned(string source, string records)
        => Assert.Equal(records, CheckRecords(source));

    // SPEC 11.8, DECISIONS R5-M183: a static that Binding rejects (its Type is not Owned) publishes no body of a Closure in its initializer,
    // and a call of that Closure, through the failed access or through a function reference initialized from it, is checked as a request
    // (the EnclosingInstance gap, as AGroupStaticsClosureIsTheGap's call) and then rests on Binding's record (InstanceCollector.Callee;
    // before: CheckFaulted_Kd, a null body read).
    [Theory]
    [InlineData("let n = Box<i32>.G.s.1()", "Unsupported_Kd Box<i32>.G.s.1; Unsupported_Kd Box<i32>.G.s.1()")]
    [InlineData("let f = Box<i32>.G.s.1\nlet n = f()", "Unsupported_Kd f()")]
    public void ACallOfAClosureBindingDidNotPublishRestsOnBindingsRecord(string use, string records)
        => Assert.Equal(
            $"UnprovenConstraint_Kd let s = (Array<T>.init(capacity: 4), {Four}); {records}",
            CheckRecords($"{GroupStaticHead}(Array<T>.init(capacity: 4), {Four})\n{use}\n"));

    // SPEC 3, 6.1.3 (DECISIONS BU-60, the owner's O-560 (a)): one producer forms a held closure's context from the instance with its
    // Origins (HeldContext), none in the owner's own frame (the identity test), so every read of one instance has one Closure Type, two
    // instances never share one, and two that differ only in Origins are two Types whose held rows relate (Binding.PartsOf).
    // In GV<T>{o}'s member, self.n and GV<T>.init(x).n, and in Box<T>'s, self.n and Holder<T>.g (Box<U>.init().n), join or assign as one
    // Type (before: TypeMismatch_Kd hiding the records). Since the MIR decides acceptance (H5, DECISIONS R5-M182), GV's records are the
    // collector's gaps at the literal and at the call g() (1x: the old analysis's read-site gap at self.n and its UninitializedPlace_Kd at
    // the join went), and Box's program is accepted (1a, the owner's list of 2026-11-03), its one Closure item closed
    // (DefinitionsOutsideAFunctionBodyNeedTheirEnclosingInstance). An instance with an Origin position is no longer withheld (O-560 (a),
    // R7-P7b-2 commit 2; before: the collector's gap at the literal, PLAN G300): GV's join, of held rows whose Origins alone differ,
    // relates them (14.9.2 step 2), two UnprovenOriginRelation_Kd with neither direction proven (before: the located Unsupported_Kd at
    // FailJoin), and its assignment is UnprovenOriginRelation_Kd at `other.n`.
    // Box<ref/i32> and Box<ref/i64> are two instances (SPEC 3's Concrete Closure Type): TypeMismatch_Kd at the assignment (before: none,
    // one shared Type). An erased read judges the Closure's inherited argument (the owner's O-249 Q4 (a); PLAN G856): `ref/i32` with a
    // per-call Origin is not Owned, UnprovenConstraint_Kd at each read, and `ref/i32 during static` is accepted (before: the located
    // limit at the definition for both, and before G856 the collector's gaps at the literal and at each read). A local's Type is opened
    // over its held row, each part at its variance (design-b23-stop7 §1; Binding.PartsOf): a held Origin that k names only as a
    // parameter relates contravariantly (cva accepted; cvai needs x outlives static at bs.k), one that o names only in its result
    // covariantly (cvoi at g(), vbr at h() through a place; vb1 and vb2 accepted in either order), and one a Closure naming no T holds
    // invariantly (nva at bs.k, vbn at the place's first element; nvav accepted). Before: the gap at the literal beside Binding's record
    // at the call, and vbn accepted. A container's slot that only a Field Closure's held instance names reads that Closure's signature
    // (R7-P7b-3): named nowhere it is invariant (w4), named only as k's parameter contravariant, so `Keep during x` fits `Keep during
    // static` (kv; before: UnprovenOriginRelation_Kd at k@move), and View's `r`, naming `source` in its result, is read through each
    // instance into one place (the view place rows; before: UnresolvedBinding_Kd at the place, BU-73's limit).
    [Theory]
    [MemberData(nameof(OneInstanceCases))]
    public void OneInstanceModuloOriginsHasOneClosureType(string form, string source, string records)
        => Assert.True(CheckRecords(source) is var actual && actual == records, $"{form}: {actual}");

    private static string OriginPositionOwners(string body)
        => $"{PassBox}func pick(c: bool, s: ref/i32 during static, x: ref/i32) -> i32\n    let bs = Box<ref/i32 during static>.init(v: s)\n" +
            $"    let bx = Box<ref/i32>.init(v: x)\n    {body}\n    return 1\nConsole.writeLine(\"ok\")\n";

    private static string Program(string[] lines) => string.Join('\n', lines) + "\n";

    // The check's records: code and source text, joined by "; ".
    private static string CheckRecords(string source)
        => string.Join("; ", DiagnosticCorpus.Check(source).Diagnostics.Select(x => $"{x.Code} {(x.Span is { } span ? source.Substring(span.Start, span.Length) : string.Empty)}"));
}
