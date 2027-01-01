// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

/// <summary>SPEC 14.8.1, 13.5.5, 15.1.6, 10.2: the layer step of a Pattern position (Binding.Patterns.Layers). A binding selected
/// through several reference layers depends on the Origins those layers grant: a ref layer restarts the dependency, and each uniq
/// layer below it adds its own. A Binding selects nothing: it takes the item that its path reached as what it is (DECISIONS Q161).</summary>
public class PatternLayerOriginTest
{
    private const string Cards = "contract Counted\n    func count(self: ref/Self) -> i32\nstruct Card\n    Self is Counted\n    public var n: i32\n    public init(n: i32) => self.n = n\n    public func count(self: ref/Self) -> i32 => self.n\nfunc edit(x: uniq/Card) -> i32\n    x.n += 1\n    return x.n\nfunc keep<T>(x: T) -> i32 => 2\n" +
        "func both(a: uniq/Card, b: uniq/Card) -> i32 => a.n + b.n\nfunc describe<K>(x: ref/K) -> i32\n    K is Counted\n    return x.count()\n";

    private const string Beside = "let other = Card.init(1)\n            return if ";

    private const string Parameter = "r: ref{origin a}/uniq{origin b}/Option<i32>";

    // A getter result of (E, i32), of E and of a pair application, and two helpers.
    private const string Declarations = "struct Holder<E>\n    public computed p: (E, i32)\n        get(self: ref/Self)\n            $abort(\"p\")\n" +
        "struct Single<E>\n    public computed v: E\n        get(self: ref/Self)\n            $abort(\"v\")\n" +
        "struct Applied<s/T> {origin a}\n    s is value or valueborrow\n    public let anchor: ref{a}/i32\n" +
        "    public computed o: s{a}/Option<i32>\n        get(self: ref/Self)\n            $abort(\"o\")\n" +
        "func use<T>(value: ref/T) => ()\nfunc same<T>(a: ref/T, b: ref/T) -> bool => true\n";

    [Fact]
    public void AnExclusiveLayerBelowASharedOneKeepsTheOuterDependency()
    {
        var c = MinimalEmissionTest.Analyze("func f(" + Parameter + ") -> ref{b}/i32\n    match r\n        .Some(let v) => return v\n        .None => $abort(\"none\")\npublic func main() => ()");
        Assert.Empty(c.Binding.Issues); // R7-O1 H: the relation is A5's record alone (Binding judges no body relation).

        // The failed return reports no dependent result mismatch: the published Errors are exactly the cause's.
        Assert.Equal(["UnprovenOriginRelation_Kd v"], CompilationTestHelper.PublishedErrors(c).Select(static x => $"{x.Code} {x.Text}"));
    }

    [Theory]
    [InlineData("func f(" + Parameter + ") -> ref{a and b}/i32\n    match r\n        .Some(let v) => return v\n        .None => $abort(\"none\")")]
    [InlineData("func f(r: ref{origin a}/ref{origin b}/Option<i32>) -> ref{b}/i32\n    match r\n        .Some(let v) => return v@follow@ref\n        .None => $abort(\"none\")")]
    public void TheMeetOfTheGrantingLayersIsAccepted(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    // SPEC 14.8.1, 15.1.6, 14.6.2 (DECISIONS Q161): a Binding takes a part of an owned Subject or item as its stored Type, `s/T` whatever its set
    // admits: an element, a whole Subject, a getter's result, a for slot, a guarded arm, whose guard sees it below one layer more (14.8.3).
    // Where one Semantics is left it is that Type (Q170). Past a layer that a structural Pattern selects, and on a borrowed path, it binds a reference (13.5.5, 15.1.6). The rows with `s/T` but the last two bound ref/T or uniq/T before.
    [Theory]
    [InlineData("func f<s/T>(pair: (s/T, i32))\n    s is owner or uniq\n    match pair@move\n        (let x, _) => use(x)", "s/T")]
    [InlineData("func f<s/T>(pair: (s/T, i32))\n    s is owner or ref\n    match pair@move\n        (let x, _) => use(x)", "s/T")]
    [InlineData("func f<s/T>(pair: (s/T, i32))\n    s is owner\n    match pair@move\n        (let x, _) => use(x)", "s/T")]
    [InlineData("func f<s/T>(value: s/T)\n    s is owner or uniq\n    match value@move\n        let x => use(x)", "s/T")]
    [InlineData("func f<s/T>(holder: ref/Holder<s/T>)\n    s is uniq\n    match holder.p\n        (let x, _) => use(x)", "uniq/T")]
    [InlineData("func f<s/T>(holder: ref/Holder<s/T>)\n    s is owner or ref\n    match holder.p\n        (let x, _) => use(x)", "s/T")]
    [InlineData("func f<s/T>(pair: (s/T, i32), value: T)\n    s is owner or uniq\n    T is Copy\n    match pair@move\n        (var x, _) => x@follow = value", "s/T")]
    [InlineData("func f<s/T>(pair: (s/T, i32), probe: T)\n    s is owner or uniq\n    match pair@move\n        (let x, _) if same(x@follow@follow@ref, probe@ref) => use(x)\n        _ => ()", "s/T")]
    [InlineData("func f<s/T>(o: s/Option<i32>, marker: s/T)\n    s is owner or uniq\n    match o@move\n        .Some(let x) => use(x)\n        .None => ()", "uniq/i32")]
    [InlineData("func f<s/T>(arr: Array<(s/T, i32)>)\n    s is owner or uniq\n    for (x, _) in arr@move => use(x)", "s/T")]
    [InlineData("func f<s/T>(items: Array<s{origin a}/(i32, i32)>, marker: s/T)\n    s is owner or uniq\n    for (x, y) in items => use(x)", "ref/i32")]
    [InlineData("func f<s/T>(items: uniq/Array<s{origin a}/(i32, i32)>, marker: s/T)\n    s is owner or uniq\n    for (x, y) in items => x@follow += 1", "uniq/i32")]
    [InlineData("func f<s/T>(pair: (s/T, i32))\n    s is owner or uniq\n    match pair\n        (let x, _) => use(x)", "ref/s/T")]
    [InlineData("func f<s/T>(arr: Array<s/T>)\n    s is owner or uniq\n    for x in arr@move => use(x@ref)", "s/T")]
    [InlineData("func f<s/T>(pair: (s/T, i32))\n    s is owner or obj\n    match pair@move\n        (let x, _) => ()", "s/T")]
    public void ABindingTakesTheItemAsWhatItIs(string source, string type)
    {
        var c = MinimalEmissionTest.Analyze(Declarations + source + "\n");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var symbol = KotoTree.Walk(c.Kotonoha.RootKoto).Select(x => PatternPlan.Of(c.Binding, x)).OfType<PatternPlan>()
            .SelectMany(static x => x.Positions).Select(static x => x.BodySymbol).First(static x => x?.Name is "x")!;
        Assert.Equal(type, System.Text.RegularExpressions.Regex.Replace(c.Binding.HoverTypeName(symbol.Type!), @"\{[^{}]*\}", string.Empty));
    }

    // SPEC 17.3: a try's value is its operand's payload extracted as a value, so no pair layer is selected: its plan's Value is the
    // payload Type as the operand gives it.
    [Fact]
    public void ATryValueSelectsNoPairLayer()
    {
        var c = MinimalEmissionTest.Analyze(Declarations + "func f<s/T>(o: Option<s/T>) -> Option<s/T>\n    s is owner or uniq\n    let x = try o@move\n    return .Some(x@move)\n");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var plan = HirTables.TryPlanOf(Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<TryKoto>()))!;
        Assert.Equal("s/T", System.Text.RegularExpressions.Regex.Replace(c.Binding.HoverTypeName(plan.Value), @"\{[^{}]*\}", string.Empty));
    }

    // SPEC 15.1.6, 15.1.5, 11.5: exclusive access past a pair layer admitting owner lends the Subject Place itself, which a getter
    // result cannot lend exclusively: a structural Pattern's binding that needs it is an error, never a shared binding (the SPEC 15.1.6 example and its
    // forms: a parenthesized getter and a guarded arm). A part of the result itself is taken as any owned part (the rows of ABindingTakesAPartOfAGetterResult were
    // errors before DECISIONS Q161).
    [Theory]
    [InlineData("s is owner or uniq\n    match holder.o\n        .Some(let x) => use(x)\n        .None => ()")]
    [InlineData("s is owner or uniq\n    match (holder.o)\n        .Some(let x) => use(x)\n        .None => ()")]
    [InlineData("s is owner or uniq\n    match holder.o\n        .Some(let x) if true => use(x)\n        _ => ()")]
    public void AnExclusiveBindingIntoAGetterResultIsAnError(string body)
    {
        var c = MinimalEmissionTest.Analyze(Declarations + $"func f<s/T>(holder: ref/Applied<s/T>)\n    {body}\n");
        var issue = Assert.Single(c.Binding.Issues);
        Assert.Equal((DiagnosticCode.InvalidAssignment_Kd, "let x"), (issue.Code, issue.Node.ToString()));
    }

    [Theory]
    [InlineData("Holder<s/T>", "s is owner or uniq\n    match holder.p\n        (let x, _) => use(x)")]
    [InlineData("Holder<s/T>", "s is owner\n    match holder.p\n        (let x, _) => use(x)")]
    [InlineData("Holder<s/T>", "s is owner or uniq\n    match (holder.p)\n        (let x, _) => use(x)")]
    [InlineData("Holder<s/T>", "s is owner or uniq\n    match holder.p\n        (let x, _) if true => ()\n        _ => ()")]
    [InlineData("Single<s/T>", "s is owner or uniq\n    match holder.v\n        let x => use(x)")]
    [InlineData("Single<Option<s/T>>", "s is owner or uniq\n    match holder.v\n        .Some(let x) => use(x)\n        .None => ()")]
    public void ABindingTakesAPartOfAGetterResult(string holder, string body)
        => Assert.Equal(string.Empty, Codes($"func f<s/T>(holder: ref/{holder})\n    {body}\n"));

    // SPEC 14.8.1, 15.1.6 (DECISIONS Q161): the item that a Pattern takes is given on as `s/T`, as the one that `for item in` takes and as without the clause
    // on `s`. Fail-before: TypeMismatch_Kd in each row with a clause but that of `for item in`.
    [Theory]
    [InlineData("(items: Option<s/T>, other: s/T) -> s/T", "return match items@move\n        .Some(let item) => item@move\n        .None => other@move")]
    [InlineData("(items: Array<(s/T, i32)>, other: s/T) -> s/T", "var kept: s/T = other@move\n    for (item, _) in items@move\n        kept = item@move\n    return kept@move")]
    [InlineData("(items: Array<s/T>, other: s/T) -> s/T", "var kept: s/T = other@move\n    for item in items@move\n        kept = item@move\n    return kept@move")]
    [InlineData("(pair: (s/T, i32)) -> s/T", "match pair@move\n        (let x, _) => return x@move")]
    public void AnItemTakenByAPatternIsGivenOnAsItIs(string signature, string body)
    {
        foreach (var clause in new[] { string.Empty, "s is owner or ref", "s is owner or uniq", "s is ref or uniq", "s is ref", "s is uniq", "s is value or valueborrow" })
        {
            var source = $"func f<s/T>{signature}\n    {(clause.Length == 0 ? clause : clause + "\n    ")}{body}\n";
            Assert.Equal((source, string.Empty), (source, Codes(source)));
        }
    }

    // SPEC 3.5, 13.5.5 (DECISIONS Q161): the item is no reference to a part of the Subject any more, so what uses it as one says so: a bare use takes `@move` or a
    // borrow, a write through the `owner` case a `var`, and a parameter `uniq/T`, or a `T` with a Constraint or told by another argument too (10.8; DECISIONS Q181), a
    // borrow past the layer.
    // Each first form was accepted before; the second was, too.
    [Theory]
    [InlineData("s is owner or ref", "let", "let r = item\n            return r.n", "let r = item@follow@ref\n            return r.n", "TransferRequired_Kd")]
    [InlineData("s is owner or uniq", "let", "item.n += 1\n            return item.n", null, "InvalidAssignment_Kd")]
    [InlineData("s is owner or uniq", "var", "return edit(item)", "return edit(item@follow@uniq)", "NoApplicableOverload_Kd")]
    [InlineData("s is owner or ref", "let", Beside + "same(item, other@ref) => 1 else => 0", Beside + "same(item@follow@ref, other@ref) => 1 else => 0", "NoApplicableOverload_Kd")]
    [InlineData("s is owner or ref", "let", "return describe(item)", "return describe(item@follow@ref)", "UnprovenConstraint_Kd")]
    public void AnItemUsedAsABorrowSaysSo(string clause, string word, string body, string? way, string code)
    {
        Assert.Equal(code, Codes(Source(word, body)));
        Assert.Equal(string.Empty, Codes(way is null ? Source("var", body) : Source(word, way)));

        string Source(string word, string body) => Cards + $"func f<s/T>(pair: (s/Card, i32), like: ref/(s/T)) -> i32\n    {clause}\n    match pair@move\n        ({word} item, _)\n            {body}\n";
    }

    // SPEC 13.5.5 (DECISIONS Q170): where one Semantics is left, the item is that Type, so it is given on as one without a word more.
    [Theory]
    [InlineData("s is uniq", "i32", "return edit(item) + edit(item)")]
    [InlineData("s is uniq", "uniq{a}/Card", "return item@move")]
    [InlineData("s is ref", "ref{a}/Card", "return item")]
    [InlineData("s is ref", "i32", Beside + "same(item, other@ref) => 1 else => 0")]
    public void AnItemOfOneSemanticsIsThatType(string clause, string result, string body)
        => Assert.Equal(string.Empty, Codes(Cards + $"func f<s/T>{(result == "i32" ? string.Empty : "{origin a}")}(pair: (s{(result == "i32" ? string.Empty : "{a}")}/Card, i32), like: ref/(s/T)) -> {result}\n    {clause}\n    match pair@move\n        (let item, _)\n            {body}\n"));

    // SPEC 15.1.3, 15.6: what is taken is judged as any owned thing: taken twice, lent past the Subject where `owner` is admitted, lent twice exclusively, and written below
    // a shared layer. They were refused before as well.
    [Theory]
    [InlineData("s is owner or ref", "keep(item@move) + keep(item@move)", "MovedPlace_Kd")]
    [InlineData("s is uniq", "keep(item@move) + item@follow.n", "MovedPlace_Kd")]
    [InlineData("s is owner or uniq", "both(item@follow@uniq, item@follow@uniq)", "CallReservationConflict_Kd")]
    [InlineData("s is ref", "edit(item@follow@uniq)", "SharedPathAccess_Kd")]
    public void AnItemTakenIsJudgedAsAnyOwnedThing(string clause, string value, string code)
        => Assert.Equal(code, Codes(Cards + $"func f<s/T>(items: Option<s/Card>, like: ref/(s/T)) -> i32\n    {clause}\n    return match items@move\n        .Some(var item) => {value}\n        .None => 0\n"));

    // SPEC 15.1.6, 16.2.1: each thing ends once, whatever the case of `s`: given on, left where it was bound, taken in one branch, in a loop that is left early,
    // and written through.
    [Fact]
    public void AnItemTakenByAPatternEndsOnce()
    {
        const string Things = "struct Thing\n    public var n: i32\n    public init(n: i32) => self.n = n\n    drop => Console.writeLine(\"end \\(self.n)\")\nfunc say(x: ref/Thing) => Console.writeLine(\"see \\(x.n)\")\n" +
            "func give<s/T>{origin a}(items: Option<s{a}/Thing>, like: ref/(s/T)) -> Option<s{a}/Thing>\n    s is value or valueborrow\n    return match items@move\n        .Some(let item) => .Some(item@move)\n        .None => .None\n" +
            "func see<s/T>(pair: (s/Thing, Thing), like: ref/(s/T), keep: bool)\n    s is owner or ref\n    match pair@move\n        (let item, _)\n            say(item)\n            if keep\n                let other = item@move\n" +
            "                Console.writeLine(\"kept\")\n            Console.writeLine(\"arm\")\n" +
            "func fill<s/T>{origin a}(items: Array<(s{a}/Thing, i32)>, like: ref/(s/T), into: uniq/Array<s{a}/Thing>)\n    s is value or valueborrow\n    for (item, k) in items@move\n        if k == 2\n            exit\n        into.append(item@move)\n    Console.writeLine(\"filled\")\n" +
            "func bump<s/T>(pair: (s/Thing, i32), like: ref/(s/T)) -> i32\n    s is owner or uniq\n    match pair@move\n        (var item, let by)\n            item@follow.n += by\n            return item.n\n";
        const string Start = "let i: i32 = 0\nvar j: i32 = 0\nlet r = i@ref\nlet u = j@uniq\n";
        const string Given = "do\n    let own = give(.Some(Thing.init(1)), i@ref)\n    Console.writeLine(\"one\")\ndo\n    let t = Thing.init(2)\n    match give(.Some(t@ref), r@ref)@move\n        .Some(let x) => say(x)\n        .None => ()\n";
        const string Seen = "see((Thing.init(3), Thing.init(9)), i@ref, false)\nsee((Thing.init(4), Thing.init(9)), i@ref, true)\n";
        const string Filled = "do\n    var kept: Array<Thing> = []\n    fill([(Thing.init(5), 1), (Thing.init(6), 2), (Thing.init(7), 3)], i@ref, kept@uniq)\n";
        const string Bumped = "do\n    var t = Thing.init(8)\n    let b = bump((t@uniq, 10), u@ref)\n    Console.writeLine(\"\\(bump((Thing.init(20), 1), i@ref)) \\(b)\")\n";
        ScalarEmissionTest.EmitFixture(
            "PatternItemEndsOnce",
            Things + Start + Given + Seen + Filled + Bumped,
            "one\nend 1\nsee 2\nend 2\nsee 3\narm\nend 3\nend 9\nsee 4\nkept\nend 4\narm\nend 9\nend 6\nend 7\nfilled\nend 5\nend 21\n21 18\nend 18\n");
    }

    private static string Codes(string source)
        => string.Join(" ", TestDiagnostics.Of(MinimalEmissionTest.Check(Declarations + source + "public func main() => ()\n")).Select(static x => x.Code));
}
