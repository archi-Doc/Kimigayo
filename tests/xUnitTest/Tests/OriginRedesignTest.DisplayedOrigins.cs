// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

// SPEC 15.3.1: the Origins of a Type that the compiler displays, in the braces in which a program writes them.
public partial class OriginRedesignTest
{
    private const string Main = "\npublic func main() => ()\n";

    private const string Nested = "struct Outer<T> {origin o}\n    public let r: ref{o}/T\n    public struct In<U> {origin i}\n        public let n: ref{i}/U\n        public let m: ref{o}/T\n" +
        "    public struct Bare<U>\n        public let q: ref{o}/T\n        public let v: U\n    public struct Two<U, V> {origin i, origin j}\n        public let n: ref{i}/U\n        public let l: ref{j}/V\n        public let m: ref{o}/T\n";

    private const string Source = "contract Source\n    associate Item\n";

    private const string Peek = "contract Peek\n    associate Item{origin o}\n    func peek(self: ref/Self) -> Self.Item{self}\n";

    // Hover shows every Origin of a Type (Binding.HoverTypeName): the parameters and the result of `f`, wherever it stands.
    [Theory]
    [InlineData("layer", "func f(x: ref/i32) -> ref{x}/i32 => x", "ref{x}/i32, ref{x}/i32")]
    [InlineData("layer, a declared Origin", "func f {origin a} (x: ref{a}/i32, y: ref{a}/i32) -> ref{a}/i32 => x", "ref{a}/i32, ref{a}/i32, ref{a}/i32")]
    [InlineData("layers", "func f {origin b} (x: uniq/ref{b}/i32, y: ref{b}/i32) -> ref{static}/ref{static}/i32 => $abort(\"x\")", "uniq{x}/ref{b}/i32, ref{b}/i32, ref{static}/ref{static}/i32")]
    [InlineData("pair layers", "func f<s/T>(a: ref/i32, x: s{a}/T, y: s{a}/i32) -> i32\n    s is ref\n    0", "ref{a}/i32, s{a}/T, s{a}/i32, i32")]
    [InlineData("a Slice", "func f(x: ref/i32, v: Slice<i32>{x}) -> i32 => 0", "ref{x}/i32, Kimi.Slice<i32>{x}, i32")]
    [InlineData("one slot", "func f(x: ref/i32, v: S{x}, w: Option<S{static}>) -> i32 => 0", "ref{x}/i32, S{x}, Kimi.Option<S{static}>, i32")]
    [InlineData("two slots", TwoSlots + "func f(x: ref/i32, v: Pair{b: x, a: static}) -> i32 => 0", "ref{x}/i32, Pair{a: static, b: x}, i32")]
    [InlineData("segments", Nested + "    func f(self: ref/Self, q: ref/i32, w: In<bool>{q}) -> i32 => 0", "ref{self}/Outer<T>{o}, ref{q}/i32, Outer<T>{o}.In<bool>{q}, i32")]
    [InlineData("a segment without slots", Nested + "    func f(q: ref/i32, w: Bare<bool>, x: Option<Bare<Self>>) -> i32 => 0", "ref{q}/i32, Outer<T>{o}.Bare<bool>, Kimi.Option<Outer<T>{o}.Bare<Outer<T>{o}>>, i32")]
    [InlineData("a segment with two slots", Nested + "    func f(q: ref/i32, w: Two<bool, char>{j: q, i: static}) -> i32 => 0", "ref{q}/i32, Outer<T>{o}.Two<bool, char>{i: static, j: q}, i32")]
    [InlineData("a projection", "contract Peek\n    associate Item{origin o}\nfunc f<T>(x: ref/T, y: T.Item{x}, z: T.Item{static}) -> i32\n    T is Peek\n    0", "ref{x}/T, T.Item{x}, T.Item{static}, i32")]
    [InlineData("a meet", "func f(x: ref/i32, y: ref/i32) -> ref{x and y}/i32 => x", "ref{x}/i32, ref{y}/i32, ref{x and y}/i32")]
    [InlineData("a slot of the Type itself", TwoSlots + "    func f(self: ref/Self) -> ref{self.b}/i32 => self.right", "ref{self}/Pair{a: a, b: b}, ref{b}/i32")]
    [InlineData("a Function Type below a layer", "func f(g: ref/(() -> i32)) -> i32 => 0", "ref{g}/(() -> i32), i32")]
    [InlineData("a per-call Origin", "func f(g: (ref/i32) -> i32) -> i32 => 0", "(ref{<omitted origin: ref/i32>}/i32,) -> i32, i32")]
    [InlineData("a meet of per-call Origins", "func f(g: (a: ref/i32, ref/i32, b: ref/i32) -> ref{a and b}/i32) -> i32 => 0", "(a: ref{a}/i32, ref{<omitted origin: ref/i32>}/i32, b: ref{b}/i32) -> ref{a and b}/i32, i32")]
    [InlineData("an omitted slot", TwoSlots + "func f(x: ref/i32, v: Pair{a: x}) -> i32 => 0", "ref{x}/i32, Pair{a: x, b: v.b}, i32")]
    [InlineData("a requirement's own Origins", "contract Q\n    func f(self: ref/Self, x: ref/i32) -> ref{self and x}/i32", "ref{self}/Self, ref{x}/i32, ref{self and x}/i32")]
    public void HoverShowsEveryOriginInBraces(string form, string source, string types)
    {
        var c = Bound(source);
        var function = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "f");
        Assert.Equal((form, types), (form, string.Join(", ", function.Parameters.Select(static x => x.Type).Append(function.ReturnType!).Select(x => c.Binding.HoverTypeName(x.TypeOf()!)))));
    }

    // SPEC 5.7: a raw layer shows no Origin. A constructor's receiver is `self`, and an inferred region its place: no name.
    [Theory]
    [InlineData("struct B {origin b}\n    let data: raw/ref{b}/u8", "data", "raw/ref{b}/u8")]
    [InlineData("func f(x: ref/i32) -> i32\n    let v = S.init(x)\n    return v.v@follow", "v", "S{<inference origin at 5:5>}")]
    [InlineData("func f(x: ref/i32) -> i32\n    let v: S{x} = S.init(x)\n    return v.v@follow", "v", "S{x}")]
    public void HoverShowsTheOriginsOfAVariable(string source, string name, string type)
    {
        var c = Bound(source);
        var variable = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<VariableKoto>().Last(x => x.NameKoto.IdentifierName == name);
        Assert.Equal(type, c.Binding.HoverTypeName(HirTables.Symbol(variable)!.Type!));
    }

    // SPEC 15.3.1: a path's qualifier has no Origin in a slot that its own segment leaves open (BindContainerQualifier): the slot is not shown,
    // and no braces where none is left.
    [Fact]
    public void AnOpenSlotOfAQualifierIsNotShown()
    {
        var c = Bound(Nested + "    func f(q: ref/i32, w: Two<bool, char>{j: q, i: static}) -> i32 => 0");
        var type = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "f").Parameters[1].Type.TypeOf()!;
        Assert.Equal("Outer<T>{o}.Two<bool, char>{j: q}, Outer<T>{o}.Two<bool, char>", string.Join(", ", Open(1), Open(2)));

        string Open(int count) => c.Binding.HoverTypeName(c.Types.Intern(type.Kind, type.Symbol, type.Semantics, (BoundType[])type.Components, originArguments: [.. Enumerable.Repeat<BoundOrigin>(null!, count), .. type.OriginArguments.Skip(count)]));
    }

    // A record's Type shows the Origin of the borrow layer that failed, a projection its arguments; a layer whose Origin has no name has no braces.
    [Theory]
    [InlineData("the layer", "func f(p: ref/i32, q: ref/i32) -> i32\n    let r: ref{p}/i32 = q\n    return 0", "ref{p}/i32")]
    [InlineData("static", "func f(q: ref/i32) -> ref{static}/i32 => q", "ref{static}/i32")]
    [InlineData("the outer layer", "func f(q: ref/ref{static}/i32, p: ref/i32) -> ref{p}/ref{static}/i32 => q", "ref{p}/ref/i32")]
    [InlineData("the inner layer", "func needs(x: uniq/ref{static}/i32) -> () => ()\nfunc f(p: ref/i32) -> i32\n    var y = p\n    needs(y@uniq)\n    return 1", "uniq/ref{static}/i32")]
    [InlineData("a layer in an argument", "func needs(x: ref/Option<ref{static}/i32>) -> i32 => 1\nfunc f(p: ref/i32) -> i32\n    let o: Option<ref/i32> = .Some(p)\n    return needs(o@ref)", "ref/Option<ref{static}/i32>")]
    [InlineData("a meet", "func f(p: ref/i32, q: ref/i32, r: ref/i32) -> ref{p and q}/i32 => r", "ref{p and q}/i32")]
    [InlineData("a slot of the receiver", TwoSlots + "    func f(self: ref/Self, x: ref/i32) -> ref{self.a}/i32 => x", "ref{self.a}/i32")]
    [InlineData("a Function Type", "func f(a: ref/((i32) -> i32), b: ref/i32) -> i32\n    let c: ref{b}/((i32) -> i32) = a\n    return 0", "ref{b}/((i32) -> i32)")]
    [InlineData("a meet with a pair's Origin", "func f<s/T> {origin xOrigin} (x: s{xOrigin}/T, y: ref/i32) -> ref{xOrigin and y}/i32\n    s is ref\n    let l = 1\n    return l@ref", "ref{xOrigin and y}/i32")]
    [InlineData("an unnamed Origin", "func f<s/T>(x: s/T) -> ref/i32\n    s is ref\n    let l = 1\n    return l@ref", "ref/i32")]
    public void ARecordShowsTheOriginOfTheFailedLayer(string form, string source, string destination)
    {
        var record = Assert.Single(DiagnosticCorpus.Check(source + Main).Diagnostics);
        Assert.Equal((form, destination), (form, record.Reason!.Single(static x => x.Name == "destination").Value));
    }

    // SPEC 8.5: the arguments of a projection by their names, never by the kind of an atom; one without a name has a sign that no program can write.
    [Theory]
    [InlineData("a: ref/T", "a.peek()", "T.Item{a}")]
    [InlineData("a: ref/T, b: ref/T, c: bool", "(if c => a else => b).peek()", "T.Item{a and b}")]
    [InlineData("a: ref{static}/T", "a.peek()", "T.Item{static}")]
    [InlineData("a: ref/ref/T", "a@follow.peek()", "T.Item{<omitted origin: ref/T>}")]
    public void ARecordShowsTheArgumentsOfAProjection(string inputs, string call, string actual)
    {
        var record = Assert.Single(DiagnosticCorpus.Check(Peek + "func f<T is Peek>(" + inputs + ") -> i32\n    let v = " + call + "\n    let y: i32 = v\n    return 0" + Main).Diagnostics);
        Assert.Equal(("TypeMismatch_Kd", $"expected i32, found {actual}"), (record.Code, record.Label));
    }

    // SPEC 10.1, 15.3.6: where the parts of a function reference's required Type bind one slot apart, the clause is asked at the Item that the reference
    // forms, whose Type argument is one name, whatever the order of the parts; that the parts are apart is the contract's own failure.
    [Theory]
    [InlineData("x", "y")]
    [InlineData("y", "x")]
    public void ARecordShowsTheOriginOfAReferencesSlot(string first, string second)
    {
        var records = DiagnosticCorpus.Check(Peek + "contract Mark\n    func mark(self: ref/Self) -> i32\nfunc gen<U is Mark>(a: U, b: U) -> ()\n    $abort(\"x\")\nfunc f<T is Peek>(x: ref/i32, y: ref/i32) -> i32\n    let g: (T.Item{" + first + "}, T.Item{" + second + "}) -> () = gen\n    return 0" + Main).Diagnostics;
        Assert.Equal(["UnprovenConstraint_Kd", "UnprovenOriginContract_Kd"], records.Select(static x => x.Code));
        Assert.Contains("this condition cannot be proven for T.Item{x}", records[0].Note, StringComparison.Ordinal);
    }

    // SPEC 15.6.4: two choices of a contract, `static` and a placeholder are four Origins, and a projection's display tells them apart.
    [Fact]
    public void AProjectionTellsAChoiceFromStatic()
    {
        var c = Bound("contract Peek\n    associate Item{origin o}\nfunc f<T is Peek>(x: T.Item{static}) -> i32\n    0");
        var item = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "f").Parameters[0].Type.TypeOf()!;
        Assert.Equal("T.Item{static}, T.Item{some1}, T.Item{some2}", string.Join(", ", item, Of(c.Types.Choice(1)), Of(c.Types.Choice(2))));

        BoundType Of(BoundOrigin origin) => c.Types.Intern(item.Kind, item.Symbol, item.Semantics, (BoundType[])item.Components, originArguments: [origin]);
    }

    // SPEC 15.3.1, 15.3.4: what is displayed can be written: a local whose annotation is the displayed Type of a parameter takes that parameter,
    // and has the same Type.
    [Theory]
    [InlineData("(x: ref/i32)", "x")]
    [InlineData(" {origin b} (x: ref/ref{b}/i32, y: ref{b}/i32)", "x")]
    [InlineData("(x: ref/i32, y: ref/i32, v: Slice<i32>{x and y})", "v")]
    [InlineData("(x: ref/i32, v: S{x})", "v@move")]
    [InlineData("(x: ref/i32, v: Pair{b: x, a: static})", "v@move")]
    [InlineData("(x: ref/i32, v: Option<Pair{b: x, a: x}>)", "v@move")]
    [InlineData("(x: ref/i32, v: (S{x}, ref{x}/bool))", "v@move")]
    [InlineData("(x: ref/((i32) -> i32))", "x")]
    [InlineData(" {origin a} (x: raw/ref{a}/i32, y: ref{a}/i32)", "x")]
    public void ADisplayedTypeCanBeWritten(string signature, string value)
    {
        var head = TwoSlots + "func f" + signature + " -> i32\n";
        var c = Bound(head + "    return 0");
        var displayed = c.Binding.HoverTypeName(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "f").Parameters.Single(x => value.StartsWith(x.InternalName, StringComparison.Ordinal)).Type.TypeOf()!);
        c = Bound($"{head}    let again: {displayed} = {value}\n    return 0");
        Assert.Equal(displayed, c.Binding.HoverTypeName(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<VariableKoto>().Single(static x => x.NameKoto.IdentifierName == "again").TypeKoto!.TypeOf()!));
    }

    // SPEC 23.1: a record's Type names an Origin that no program can write by the words of the relation records: a local, the region of a
    // local, an environment binding, a Pattern binding, each by its Name; a temporary by its first line. It holds no line and column, so a line
    // above changes no record.
    [Theory]
    [InlineData("    var mine = it@move\n    let item = mine.next()\n    return item", "{<borrow origin: mine>}")]
    [InlineData("    var mine = it@move\n    let lent = mine@uniq\n    let item = lent.next()\n    return item", "{<omitted origin: lent>}")]
    [InlineData("    let item = make().next()\n    return item", "{<omitted origin: I> and <borrow origin: make()>}")]
    [InlineData("    let item = held.next()\n    return item", "{held}")]
    [InlineData("    var mine = it@move\n    let run = func [var mine@move] () -> i32\n        let item = mine.next()\n        return item\n    return 1", "{<omitted origin: I> and <borrow origin: mine>}")]
    [InlineData("    let some: Option<I> = .Some(it@move)\n    match some@move\n        .Some(var two)\n            let item = two.next()\n            return item\n        .None => return 0", "{<omitted origin: I> and <borrow origin: two>}")]
    [InlineData("    let item = kept(it@move, func () -> i32\n        let limit = 10\n        return limit\n    ).next()\n    return item\nfunc kept<I>(source: I, keep: () -> i32) -> I => source@move", "{<omitted origin: I> and <borrow origin: kept(it@move, func () -> i32…>}")]
    public void ARecordNamesAnUnnamedOriginWithoutItsPlace(string body, string origins)
    {
        foreach (var above in new[] { string.Empty, "// A line above.\n" })
        {
            var check = DiagnosticCorpus.Check(above + "func f<I>(it: I, held: uniq/I, make: () -> I) -> i32\n    I is LendingIterator\n" + body + Main);
            Assert.Equal($"expected i32, found Option<I.LentItem{origins}>", Assert.Single(check.Diagnostics, static x => x.Code == nameof(DiagnosticCode.TypeMismatch_Kd)).Label);
        }
    }

    // SPEC 23.1, 11.3: an accessor's input by its Name, and a Borrow that is written over lines by its first one, in a relation record as in a Type.
    [Theory]
    [InlineData("contract Book\n    associate Page{origin o} for ref{o}/Self\n    func open(self: ref/Self) -> Self.Page{self}\nstruct Shelf<B>\n    B is Book\n    public computed best: B\n        get(self: ref/Self) => $abort(\"none\")\n        set(self: uniq/Self, value: B)\n            let page = value.open()\n            let n: i32 = page\n", "expected i32, found B.Page{<omitted origin: B> and <borrow origin: value>}")]
    [InlineData("func page(row: ref/i32, keep: (i32) -> bool) -> i32 => 1\nfunc first(source: ref/i32) -> ref{static}/i32\n    return page(source, func (n: i32) -> bool\n        let limit = 10\n        return n < limit\n    )@ref\n", "requires the borrow page(source, func (n: i32) -> bool… outlives static, which is false")]
    [InlineData("func kept(x: ref{static}/ref{static}/i32) -> () -> i32 => func [x] () -> i32 => x@follow@follow\nfunc f(p: ref{static}/i32, b: bool) -> () -> i32 => kept((if b => p else => p)@ref)\n", "requires the borrow (if b => p… outlives static, which is false")]
    public void ARecordNamesAPlaceByItsNameOrTheFirstLineOfItsText(string source, string label)
        => Assert.Equal(label, Assert.Single(DiagnosticCorpus.Check(source + Main).Diagnostics).Label);

    // SPEC F.8: no entry of a list begins with `<`, so the sign of an Origin without a name is no Origin of a program.
    [Theory]
    [InlineData("func f(g: (ref{<omitted origin: ref/i32>}/i32) -> i32) -> i32 => 0")]
    [InlineData("func f(g: S{<inference origin at 5:5>}) -> i32 => 0")]
    public void TheSignOfAnUnnamedOriginIsNoSyntax(string source)
        => Assert.Contains(DiagnosticCorpus.Check(OneSlot + source + Main).Diagnostics, static x => x.Code == "ExpectedSyntax_Kd");

    private static Compilation Bound(string source)
    {
        var c = MinimalEmissionTest.Analyze(OneSlot + source + Main);
        Assert.True(c.Binding.Result.IsComplete, source + "\n" + string.Join("\n", c.Binding.Issues));
        return c;
    }
}
