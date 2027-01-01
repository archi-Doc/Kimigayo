// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Xunit;

namespace XunitTest;

// SPEC 8.2.3, 8.3.4 (PLAN G4070): what the premises say of the Semantics of a Type is said of every pair that they make one with it, so the admitted set
// of `s` in `S.(Source).Element is s/U` holds what a Contract says of the element; where that leaves `owner` alone, `s/U` is `U`.
public partial class TypeIdentityTest
{
    private const string PairSets = "contract Source\n    associate Element\n    func read(self: ref/Self) -> Self.(Source).Element\n" +
        "contract Viewer<s/U>\n    s is ref\n    func show(self: ref/Self, x: s/U) -> ()\n" +
        "contract Lent<s/U>\n    s is ref or uniq\n    func show(self: ref/Self, x: s/U) -> ()\n" +
        "contract Keeper<s/U>\n    s is owner\n    func keep(self: ref/Self, x: s/U) -> ()\n" +
        "contract Stock<s/U>\n    associate Room is Keeper<s/U>\ncontract Show<s/U>\n    associate Room is Viewer<s/U>\n" +
        "struct Shelf<T>\n    T is Copy\n    Self is Source\n    associate Source.Element is T\n    let mine: T\n    public init(mine: T) => self.mine = mine\n" +
        "    public func read(self: ref/Self) -> T => self.mine\nstruct Card\n    let n: i32\n    public init(n: i32) => self.n = n\n";

    private const string ViewedElement = "S is Source\n    S.(Source).Element is s/U\n    V is Viewer<S.(Source).Element>\n    ";
    private const string KeptElement = "S is Source\n    S.(Source).Element is s/U\n    V is Keeper<S.(Source).Element>\n    ";

    // Fail-before: TransferRequired_Kd at each second use of a thing that is viewed, and what `s is owner` gives was refused; the rows that keep `s/U` alone
    // (`-> s/U`, `let item: s/U`, `keep(first@move)`), or a projection that a binding selects (`Shelf<s/U>`), passed and must.
    [Theory]
    [InlineData("<s/U, S, V>(source: ref/S, viewer: ref/V)", ViewedElement + "let item = source.read()\n    viewer.show(item)\n    viewer.show(item)")]
    [InlineData("<s/U, S, V>(source: ref/S, viewer: ref/V)", ViewedElement + "let item: s/U = source.read()\n    let below: ref/U = item@follow@ref\n    viewer.show(item)\n    _ = below")]
    [InlineData("<s/U, S, V>(first: s/U, source: ref/S, viewer: ref/V) -> (s/U, s/U)", ViewedElement + "viewer.show(source.read())\n    return (first, first)")]
    [InlineData("<s/U, V, W>(x: s/U, viewer: ref/W, like: ref/V) -> (s/U, s/U)", "V is s/U\n    W is Viewer<V>\n    return (x, x)")]
    [InlineData("<s/U, V, W>(x: s/U, shown: ref/W, like: ref/V) -> (s/U, s/U)", "V is s/U\n    W is Show<V>\n    return (x, x)")]
    [InlineData("<s/U, V>(x: s/U, viewer: ref/V) -> (s/U, s/U)", "U is Copy\n    s is ref or owner\n    V is Viewer<Shelf<s/U>.(Source).Element>\n    return (x, x)")]
    [InlineData("<s/U, S, V>(source: ref/S, keeper: ref/V) -> U", KeptElement + "return source.read()")]
    [InlineData("<s/U, S, V>(source: ref/S, keeper: ref/V) -> s/U", KeptElement + "return source.read()")]
    [InlineData("<s/U, S, V>(source: ref/S, keeper: ref/V)", KeptElement + "let item: s/U = source.read()\n    keeper.keep(item@move)")]
    [InlineData("<s/U, S, V>(first: s/U, source: ref/S, keeper: ref/V)", KeptElement + "keeper.keep(first@move)\n    keeper.keep(source.read())")]
    [InlineData("<s/U, S, V>(source: ref/S, keeper: ref/V)", KeptElement + "let item: U = source.read()\n    keeper.keep(item@move)")]
    [InlineData("<s/U, S, V>(source: ref/S, keeper: ref/V, into: uniq/Array<U>)", KeptElement + "into.append(source.read())")]
    [InlineData("<s/U, S, V>(source: ref/S, keeper: ref/V, n: s/i32) -> i32", KeptElement + "return n")]
    [InlineData("<s/U, S, V>(source: ref/S, stock: ref/V) -> U", "S is Source\n    S.(Source).Element is s/U\n    V is Stock<S.(Source).Element>\n    return source.read()")]
    [InlineData("<s/U, X, S, V>(source: ref/S, keeper: ref/V, like: ref/X) -> U", "X is Copy\n    S is Source\n    S.(Source).Element is s/U\n    S.(Source).Element is X\n    V is Keeper<Shelf<X>.(Source).Element>\n    return source.read()")]
    [InlineData("<A, s/U, t/W, V>(a: ref/A, x: s/U, keeper: ref/V) -> W", "A is s/U\n    A is t/W\n    V is Keeper<A>\n    return x@move")]
    public void WhatIsSaidOfAnElementIsSaidOfItsPair(string signature, string body)
        => Assert.Equal(string.Empty, PairSetCodes($"func f{signature}\n    {body}\n"));

    // SPEC 8.3.4: only what is said counts; that `s/U` is `U` never proves its own ground (`V is U`, `V` a whole thing), an identity with a constructed Type (a
    // struct, also as the Element that a binding selects, or another pair) gives `s` no premise (8.2.3, Compared attributes), and a set that two Contracts empty is the declaration's Error.
    // The third row from the end is one of the Errors that nothing tells since DECISIONS Q170 (UC265): what is said of `V` leaves `ref`, so `Stock<s/U>` is read as `Stock<ref/U>`.
    // Fail-before: the fourth and the second row from the end were accepted. The rows of Card and Shelf<i32> pass before and must: an earlier form of the rule accepted them.
    [Theory]
    [InlineData("<s/U, S, V>(source: ref/S, viewer: ref/V) -> (s/U, s/U)", "S is Source\n    S.(Source).Element is s/U\n    V is Lent<S.(Source).Element>\n    let item: s/U = source.read()\n    return (item, item)", "ComparisonLoanConflict_Kd")]
    [InlineData("<s/U, S, V>(source: ref/S, viewer: ref/V)", ViewedElement + "var item: s/U = source.read()\n    let below: uniq/U = item@follow@uniq\n    _ = below", "SharedPathAccess_Kd")]
    [InlineData("<s/U, V, W>(x: s/U, like: ref/V, keeper: ref/W) -> U", "s is ref or owner\n    V is U\n    W is Keeper<V>\n    return x@move", "TypeMismatch_Kd")]
    [InlineData("<s/U, S, V>(x: s/U, source: ref/S, keeper: ref/V) -> U", "s is ref or owner\n    S is Source\n    S.(Source).Element is U\n    V is Keeper<S.(Source).Element>\n    return x@move", "TypeMismatch_Kd")]
    [InlineData("<s/U, S, V>(source: ref/S, keeper: ref/V) -> U", "S is Source\n    S.(Source).Element is s/U\n    S.(Source).Element is Card\n    V is Keeper<Card>\n    return source.read()", "UnprovenConstraint_Kd UnprovenConstraint_Kd NoApplicableOverload_Kd")]
    [InlineData("<s/U, S, V>(source: ref/S, keeper: ref/V) -> U", "S is Source\n    S.(Source).Element is s/U\n    S.(Source).Element is i32\n    V is Keeper<Shelf<i32>.(Source).Element>\n    return source.read()", "UnprovenConstraint_Kd UnprovenConstraint_Kd NoApplicableOverload_Kd")]
    [InlineData("<A, s/U, t/W, V>(a: ref/A, x: s/U, viewer: ref/V) -> (s/U, s/U)", "A is s/U\n    A is t/W\n    V is Viewer<t/W>\n    return (x, x)", "UnprovenConstraint_Kd")]
    [InlineData("<s/U, S, V, W>(source: ref/S, viewer: ref/V, keeper: ref/W)", ViewedElement + "W is Keeper<S.(Source).Element>\n    ()", "InvalidConstraint_Kd")]
    [InlineData("<s/U, V, T, W>(x: s/i32, like: ref/V, shown: ref/T, stock: ref/W) -> i32", "V is s/U\n    T is Show<V>\n    W is Stock<s/U>\n    let y: i32 = x\n    return y", "")] // INVALID (docs/UNSETTLED_CODE.md UC265)
    [InlineData("<s/U, V, T, W>(x: s/i32, like: ref/V, shown: ref/T, stock: ref/W) -> i32", "V is s/U\n    T is Show<s/U>\n    W is Stock<V>\n    let y: i32 = x\n    return y", "TypeMismatch_Kd")]
    [InlineData("<s/U, V, T, W>(x: s/i32, like: ref/V, shown: ref/T, stock: ref/W) -> i32", "V is s/U\n    T is Show<V>\n    W is Stock<V>\n    let y: i32 = x\n    return y", "TypeMismatch_Kd")]
    public void WhatIsSaidOfAnElementIsNoMoreThanThat(string signature, string body, string codes)
        => Assert.Equal(codes, PairSetCodes($"func f{signature}\n    {body}\n"));

    // SPEC 8.2.3: the meaning depends neither on the order of the premises nor on that of the parameters.
    [Theory]
    [InlineData("(source: ref/S, viewer: ref/V)", "Viewer", "let item = source.read()\n    viewer.show(item)\n    viewer.show(item)")]
    [InlineData("(source: ref/S, keeper: ref/V) -> U", "Keeper", "return source.read()")]
    [InlineData("(first: s/U, source: ref/S, keeper: ref/V)", "Keeper", "keeper.keep(first@move)\n    keeper.keep(source.read())")]
    public void AnElementsSetIsReadInEveryOrder(string signature, string contract, string body)
    {
        int[][] orders = [[0, 1, 2], [0, 2, 1], [1, 0, 2], [1, 2, 0], [2, 0, 1], [2, 1, 0]];
        string[] clauses = ["S is Source", "S.(Source).Element is s/U", $"V is {contract}<S.(Source).Element>"];
        string[] parameters = ["s/U", "S", "V"];
        foreach (var c in orders)
        {
            foreach (var p in orders)
            {
                var source = $"func f<{string.Join(", ", p.Select(i => parameters[i]))}>{signature}\n    {string.Join("\n    ", c.Select(i => clauses[i]))}\n    {body}\n";
                Assert.Equal((source, string.Empty), (source, PairSetCodes(source)));
            }
        }
    }

    // SPEC 8.3.4: the identity stands at the struct and the viewer at one member, whose set another member does not have; a function and a struct whose
    // body names it again.
    [Fact]
    public void AnElementsSetIsThatOfTheScope()
    {
        const string Shown = "struct Shown<s/U, S> {origin o}\n    S is Source\n    S.(Source).Element is s/U\n    let source: ref{o}/S\n    public init(source: ref{o}/S) => self.source = source\n" +
            "    public func again(self: ref/Self) -> Shown<s/U, S>{o} => Shown<s/U, S>.init(self.source)\n" +
            "    public func run<V>(self: ref/Self, viewer: ref/V) -> (s/U, s/U)\n        V is Viewer<S.(Source).Element>\n        let item: s/U = self.source.read()\n        return (item, item)\n";
        Assert.Equal(string.Empty, PairSetCodes(Shown));
        Assert.Equal("TransferRequired_Kd TransferRequired_Kd", PairSetCodes(Shown + "    public func pair(self: ref/Self) -> (s/U, s/U)\n        let item: s/U = self.source.read()\n        return (item, item)\n"));
        Assert.Equal(string.Empty, PairSetCodes("func twice<s/U, S, V>(first: s/U, source: ref/S, viewer: ref/V, again: bool)\n    " + ViewedElement +
            "let item = source.read()\n    viewer.show(item)\n    viewer.show(first)\n    if again\n        twice(item, source, viewer, false)\n        twice(first, source, viewer, false)\n"));
    }

    // SPEC 8.5.5 (review of G4070): while an Element is inferred, the table of the view is not final, and what a pair is, asked by that very table, reads it as it
    // stands. Fail-before: CheckFaulted_Kd in each row where neither Element is stated (the table was opened again under a walk of the unifier).
    [Theory]
    [InlineData("s is ref", "Viewer", "s/U", "self.shelf.read()")]
    [InlineData("s is ref", "Viewer", "i32", "5")]
    [InlineData("U is Copy\n    s is ref or owner", "Viewer", "s/U", "self.shelf.read()")]
    [InlineData("U is Copy\n    s is ref or owner", "Keeper", "i32", "5")]
    public void AnElementsSetIsReadWhileAnotherIsInferred(string premises, string contract, string result, string read)
    {
        var clause = $"V is {contract}<Shelf<s/U>.(Source).Element>";
        const string Fields = "    let shelf: Shelf<s/U>\n    let other: V\n    public init(shelf: Shelf<s/U>, other: V)\n        self.shelf = shelf@move\n        self.other = other@move\n";
        foreach (var (own, given) in new[] { (false, false), (false, true), (true, false), (true, true) })
        {
            var sets = own ? PairSets : PairSets.Replace("    associate Source.Element is T\n", string.Empty, StringComparison.Ordinal);
            var said = given ? $"    associate Source.Element is {result}\n" : string.Empty;
            var all = $"struct Board<s/U, V>\n    {premises}\n    {clause}\n    Self is Source\n{said}{Fields}    public func read(self: ref/Self) -> {result} => {read}\n";
            var some = $"struct Board<s/U, V>\n    {premises}\n{Fields}    Self is Source when {clause}\n{(given ? "    " + said : said)}        public func read(self: ref/Self) -> {result} => {read}\n";
            foreach (var source in new[] { all, some })
            {
                var codes = string.Join(" ", TestDiagnostics.Of(MinimalEmissionTest.Check(sets + source + "public func main() => ()\n")).Select(static x => x.Code));
                Assert.Equal((source, string.Empty), (source, codes));
            }
        }
    }

    // SPEC 15.6: what the set gives is judged as before: a copy of a lent thing holds its Loan, and so does a whole thing that is taken as `U`.
    [Fact]
    public void AnElementReadByItsSetExecutes()
    {
        const string Things = "struct Rack {origin q}\n    Self is Source\n    associate Source.Element is ref{q}/i32\n    let mine: ref{q}/i32\n    public init(mine: ref{q}/i32) => self.mine = mine\n" +
            "    public func read(self: ref/Self) -> ref{q}/i32 => self.mine\n" +
            "struct Printer {origin q}\n    Self is Viewer<ref{q}/i32>\n    let last: ref{q}/i32\n    public init(last: ref{q}/i32) => self.last = last\n    public func show(self: ref/Self, x: ref{q}/i32) -> () => Console.writeLine(\"\\(x@follow)\")\n" +
            "struct Sheet {origin q}\n    let mine: ref{q}/i32\n    public init(mine: ref{q}/i32) => self.mine = mine\n    public func value(self: ref/Self) -> i32 => self.mine@follow\n    drop\n        Console.writeLine(\"end\")\n" +
            "struct Deck {origin q}\n    Self is Source\n    associate Source.Element is Sheet{q}\n    let mine: ref{q}/i32\n    public init(mine: ref{q}/i32) => self.mine = mine\n    public func read(self: ref/Self) -> Sheet{q} => Sheet.init(self.mine)\n" +
            "struct Case {origin q}\n    Self is Keeper<Sheet{q}>\n    let last: ref{q}/i32\n    public init(last: ref{q}/i32) => self.last = last\n    public func keep(self: ref/Self, x: Sheet{q}) -> () => Console.writeLine(\"kept \\(x.value())\")\n" +
            "func both<s/U, S, V>(first: s/U, source: ref/S, viewer: ref/V) -> (s/U, s/U)\n    " + ViewedElement + "let item: s/U = source.read()\n    viewer.show(item)\n    viewer.show(first)\n    return (item, item)\n" +
            "func take<s/U, S, V>(first: s/U, source: ref/S, keeper: ref/V) -> U\n    " + KeptElement + "let item: U = source.read()\n    keeper.keep(first@move)\n    return item@move\n";
        const string Start = "var n: i32 = 7\nlet r = n@ref\nlet rack = Rack.init(r)\nlet printer = Printer.init(r)\nlet deck = Deck.init(r)\nlet box = Case.init(r)\n";
        const string Both = "let two = both(r, rack@ref, printer@ref)\n";
        const string Take = "let card = take(Sheet.init(r), deck@ref, box@ref)\n";
        ScalarEmissionTest.EmitFixture(
            "TypeIdentityPairSets", PairSets + Things + Start + Both + "Console.writeLine(\"\\(two.0@follow) \\(two.1@follow)\")\n" + Take + "Console.writeLine(\"\\(card.value())\")", "7\n7\n7 7\nkept 7\nend\n7\nend\n");
        Assert.Equal("ComparisonLoanConflict_Kd", Codes(Things + Start + Both + "n = 8\nConsole.writeLine(\"\\(two.1@follow)\")\n"));
        Assert.Equal("ComparisonLoanConflict_Kd", Codes(Things + Start + Take + "n = 8\nConsole.writeLine(\"\\(card.value())\")\n"));

        static string Codes(string source) => string.Join(" ", TestDiagnostics.Of(MinimalEmissionTest.Check(PairSets + source)).Select(static x => x.Code));
    }

    [Trait("Purpose", "Allocation")]
    [Theory]
    [InlineData("Viewer", "let item = source.read()\n    viewer.show(item)\n    viewer.show(item)")]
    [InlineData("Keeper", "let item: U = source.read()\n    viewer.keep(item@move)")]
    public void AWarmRebindOfAnElementsSetAllocatesNothing(string contract, string body)
    {
        var c = CompilationTestHelper.BindSuccess(
            PairSets + $"func f<s/U, S, V>(source: ref/S, viewer: ref/V)\n    S is Source\n    S.(Source).Element is s/U\n    V is {contract}<S.(Source).Element>\n    {body}\n()");
        Assert.Equal(0, AllocationMeasurement.Measure(() => c.Binding.Bind(BindingMode.Final)));
    }

    private static string PairSetCodes(string source)
        => string.Join(" ", TestDiagnostics.Of(MinimalEmissionTest.Check(PairSets + source + "public func main() => ()\n")).Select(static x => x.Code));
}
