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
    private const string ItemBox = "struct Box<T>\n    T is Owned\n    public var p: () -> (() -> isize) = func [] ()\n        func size() -> isize => " + Capacity + "\n        return size" + Init;
    private const string GroupStaticHead = "struct Box<T>\n    public init() => ()\n    public group G\n        public let s: () -> isize = ";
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
        { "stored, called in a method", $"struct Box<T>\n    T is Owned\n    var f: () -> isize = {Sized}{Init}{Stored}", 2, string.Empty },
        { "nested Type", $"{NestedHead}({Sized})()\n        public init() => ()\n{Inner}", 2, string.Empty },
        { "naming no slot", $"{FieldHead}({Four})(){Init}{Built}", 2, string.Empty },
        { "function in the initializer", $"{FieldHead}({Sizer}\n    )(){Init}{Built}", 2, string.Empty },
        { "function in a getter", $"{GetterHead}{Make}{Read}", 0, string.Empty },
        { "item of a function in the initializer", $"{ItemBox}let a = Box<i32>.init().p()\nlet b = Box<i64>.init().p()\nlet n = a() + b()\n", 2, string.Empty },
        { "getter", $"{GetterHead} => ({Sized})()\n{Read}", 2, string.Empty },
        { "constructor", $"{Plain}({Sized})()\n{Built}", 2, string.Empty },
        { "method", $"{Plain}0\n    public func get(self: ref/Self) -> isize => ({Sized})()\n{Got}", 2, string.Empty },
        { "specialization", $"{Plain}0\n    public func f<U>(x: U) -> isize => 1\n    specialize func f<i32>(x: i32) -> isize => ({Sized})()\nlet a = Box<i32>.f(5)\nlet b = Box<i64>.f(5)\n", 2, string.Empty },
        { "specialization, an inherited Origin binder", $"{Plain}0\n    public func f<U>(x: ref/U) -> isize => 1\n    specialize func f<i32>(x: ref/i32) -> isize\n        let c = func () -> isize\n            _ = x\n            return {Capacity}\n        return c()\nlet five: i32 = 5\nlet a = Box<i32>.f(five@ref)\nlet b = Box<i64>.f(five@ref)\n", 2, string.Empty },
        { "closed struct", $"{ClosedField}{Init}let a = Box.init()\n", 1, string.Empty },
        { "no definition", $"{FieldHead}{Capacity}{Init}{Built}", 0, string.Empty },
        { "stored, called through another instance", $"struct Box<T>\n    T is Owned\n    var f: () -> isize = {Sized}{Init}{Cross}", 2, string.Empty },
        { "a function's Closure in a held context", Program(GenericClosureIdentityTest.HeldContext), 4, string.Empty },
        { "the same with an Origin parameter", Program(GenericClosureIdentityTest.HeldContextRef), 4, string.Empty },
    };

    // A stored Closure of Box<i64> called in Box<i32>'s method.
    private const string Cross = "    public func cross(self: ref/Self, other: Box<i64>) -> isize => other.f()\n" +
        "let a = Box<i32>.init().cross(Box<i64>.init())\n";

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
    // without a definition has none, each without a record. Every admitted representative closes its body (BU-60's condition).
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

    // SPEC 6.1.3, 7.7.4, 22.4.4 (PLAN G300): the group of a generic container has an instance, so a Closure in a static's initializer, whether
    // or not its body names a slot and also in a nested group, is closed in the occurrence of the static's slot, one Closure Type per slot.
    [Theory]
    [InlineData("    public group G\n        public let n: isize = (" + Sized + ")()\n", "G", "G<i32> | G<i64>")]
    [InlineData("    public group G\n        public let n: isize = (" + Four + ")()\n", "G", "G<i32> | G<i64>")]
    [InlineData("    public group G\n        public group H\n            public let n: isize = (" + Sized + ")()\n", "G.H", "H<i32> | H<i64>")]
    public void AGroupStaticsClosureIsClosedInItsSlot(string members, string group, string contexts)
    {
        var c = MirBuildTest.Compile($"struct Box<T>\n{members}func read() -> isize => Box<i32>.{group}.n + Box<i64>.{group}.n\n");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var bodies = c.BuildMir().Bodies.ToArray();
        var closure = bodies.Single(static x => x.Key.Kind == MirBodyKind.StaticInit && x.Key.Decl?.Name == "n").Locals.ToArray()
            .Select(static x => x.Type).OfType<BoundType>().First(static x => x.Kind == BoundTypeKind.Closure);
        var slots = bodies.Single(static x => x.Key.Decl?.Name == "read").Statics.ToArray();
        var held = slots.Select(x => TyCtxt.HeldType(c.Types.Settled(closure, x.Slot).Type!)).ToArray();
        Assert.Equal(contexts, string.Join(" | ", held.Select(static x => x is null ? string.Empty : TyCtxt.Name(x))));
    }

    // DECISIONS R5-M82, BU-60 (N5): the static-storage gap at the declaration and Binding's record at the access, whether or not the body
    // names a slot.
    [Theory]
    [InlineData(Four)]
    [InlineData(Sized)]
    public void AGroupStaticsClosureIsTheStorageLimit(string closure)
        => Assert.Equal(
            $"Unsupported_Kd let s: () -> isize = {closure}; Unsupported_Kd Box<i32>.G.s",
            CheckRecords($"struct Box<T>\n    T is Owned\n    public init() => ()\n    public group G\n        public let s: () -> isize = {closure}\nlet n = Box<i32>.G.s()\n"));

    // SPEC 3.2.1, 6.1.3, 15.2.3, 7.7.4 (the owner's O-249 Q4 (a); PLAN G846, G856): without `T is Owned` the rows above are invalid: a Closure in
    // `Box<T>` holds Box's T in its instantiation, so its erasure in a Field (DefinitionsOutsideAFunctionBodyNeedTheirEnclosingInstance's
    // "erased" until G856) and a static holding it (AGroupStaticsClosureIsTheStorageLimit's programs) need T Owned.
    [Theory]
    [InlineData("struct Box<T>\n    var f: () -> isize = " + Sized + Init + Built, "UnprovenConstraint_Kd " + Sized)]
    [InlineData(GroupStaticHead + Four + GroupStaticCall, "Unsupported_Kd let s: () -> isize = " + Four + "; UnprovenConstraint_Kd " + Four + "; Unsupported_Kd Box<i32>.G.s")]
    [InlineData(GroupStaticHead + Sized + GroupStaticCall, "Unsupported_Kd let s: () -> isize = " + Sized + "; UnprovenConstraint_Kd " + Sized + "; Unsupported_Kd Box<i32>.G.s")]
    public void ADefinitionOutsideABodyNeedsItsContainersParametersOwned(string source, string records)
        => Assert.Equal(records, CheckRecords(source));

    private static string Program(string[] lines) => string.Join('\n', lines) + "\n";

    // The check's records: code and source text, joined by "; ".
    private static string CheckRecords(string source)
        => string.Join("; ", DiagnosticCorpus.Check(source).Diagnostics.Select(x => $"{x.Code} {(x.Span is { } span ? source.Substring(span.Start, span.Length) : string.Empty)}"));
}
