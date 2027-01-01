// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Xunit;

namespace XunitTest;

// SPEC 8.2.3, 3.4.3, 8.15 (PLAN G772): a clause that names the target of a pair layer (`a: s/T` with `T is X`) makes the layer one over X
// wherever the layer is used, as a written `ref/T` is one, with no `@follow`: the class form reads the original `s/T` as `s` applied to its target.
public partial class TypeIdentityTest
{
    private const string PairTargets = "struct Point\n    public var x: i32\n    public init(x: i32) => self.x = x\n    public func twice(self: ref/Self) -> i32 => self.x * 2\n" +
        "    public func grow(self: uniq/Self) => self.x += 10\nenum Light\n    Off\n    On(i32)\nopen struct Animal\n    public var legs: i32\n    public init(legs: i32) => self.legs = legs\n" +
        "struct Dog : Animal\n    public init() : base(4) => ()\nfunc through<W>(w: ref{origin o}/W) -> ref{o}/W => w@move\n" +
        "func look(x: ref/Array<i32>) -> i32 => 1\nfunc look<W>(x: ref/W) -> i32 => 2\nstruct Tool<T>\n    public init() => ()\n" +
        "    public func look(self: ref/Self, x: ref/T) -> i32 => 1\n    public func look<W>(self: ref/Self, x: ref/W) -> i32 => 2\n";

    // Fail-before: a false error at the use, CheckFaulted_Kd for the iteration and InternalInvariant_Kd for `a + 1`; `-a` alone was read.
    [Theory]
    [InlineData("Point", "return a.x + a.twice()")]
    [InlineData("Array<i32>", "return a[0]")]
    [InlineData("Array<i32>", "let part = a[0..1]\n    return part[0]")]
    [InlineData("Array<i32>", "var n = 0\n    for x in a\n        n += x\n    return n")]
    [InlineData("(i32, i32)", "return match a\n        (let x, let y) => x + y")]
    [InlineData("Light", "return match a\n        .On(let x) => x\n        .Off => 0")]
    [InlineData("obj/Animal", "return if a is Dog => a.legs else => 0")]
    [InlineData("i32", "return a + 1")]
    [InlineData("i32", "return -a")]
    public void ANamedPairTargetIsReadBelowItsLayer(string target, string body)
    {
        foreach (var premise in new[] { "s is ref", "s is uniq", "s is ref or uniq", "s is owner or ref", "s is value or valueborrow" })
        {
            var codes = PairTargetCodes($"func f<s/T>(a: s/T) -> i32\n    {premise}\n    T is {target}\n    {body}\n");
            Assert.Equal((premise, string.Empty), (premise, codes));
        }
    }

    // The layer keeps its own capability and loan: what a written `uniq/X` or `ref/X` permits or refuses, and a second layer below the first.
    [Theory]
    [InlineData("(a: s/T)", "s is uniq", "Array<i32>", "a.append(1)\n    a[0] = 5", "")]
    [InlineData("(a: s/T)", "s is uniq", "Point", "a.x = 5\n    a.grow()", "")]
    [InlineData("(a: s{origin b}/T, c: s/T) -> s{b}/T", "s is ref or uniq", "Array<i32>", "let n = a[0] + c[0]\n    return a@move", "")]
    [InlineData("<t/U>(a: s/T, r: t/U) -> i32", "s is ref or uniq\n    t is ref or uniq\n    U is Array<i32>", "t/U", "return a[0] + r[0]", "")]
    [InlineData("(a: s/T)", "s is ref or uniq", "Array<i32>", "a.append(1)", "SharedPathAccess_Kd")]
    [InlineData("(a: s/T)", "s is ref or uniq", "Point", "a.x = 5", "SharedPathAccess_Kd")]
    [InlineData("(a: s/T)", "s is uniq", "Array<i32>", "for x in a\n        a.append(1)", "ComparisonLoanConflict_Kd")]
    [InlineData("(a: s/T) -> i32", "s is ref or uniq", "Point", "return a.z", "UnresolvedBinding_Kd")]
    [InlineData("(a: s/T) -> i32", "s is ref or uniq", "Array<i32>", "return a[\"x\"]", "TypeMismatch_Kd")]
    [InlineData("(a: s/T, c: s/Array<i32>) -> s/T", "s is ref or uniq", "Array<i32>", "return c@move", "UnprovenOriginRelation_Kd")]
    [InlineData("(a: s{origin b}/T, c: s/T) -> s/T", "s is ref or uniq", "Array<i32>", "return a@move", "UnprovenOriginRelation_Kd")]
    [InlineData("(x: ref{origin a}/i32, v: s{origin b}/T)", "s is owner or uniq", "uniq{a}/Array<i32>", "let g = func [v@move] () -> i32 => 1", "")]
    [InlineData("(x: ref{origin a}/i32, v: s{origin b}/T)", "s is owner or uniq", "uniq{a}/Array<i32>", "var o = v@move\n    let g = func [o] () -> isize => o.length\n    o.append(1)\n    _ = g()", "ComparisonLoanConflict_Kd")]
    public void ANamedPairTargetKeepsItsLayersCapabilityAndLoan(string signature, string premises, string target, string body, string codes)
    {
        signature = signature.StartsWith('<') ? "<s/T, " + signature[1..] : "<s/T>" + signature;
        Assert.Equal(codes, PairTargetCodes($"func f{signature}\n    {premises}\n    T is {target}\n    {body}\n"));
    }

    // SPEC 10.2.2 item 1: a pair layer is no borrow, so a bare one binds `W = s/X` at `ref/W` and its slot is borrowed, whether the layer is
    // the original, one over a named target or a written `s/X` (fail-before: the written one NoApplicableOverload_Kd).
    [Theory]
    [InlineData("(a: s/T) -> i32", "s is value or valueborrow", "let b = through(a)\n    return 0", "")]
    [InlineData("(a: s/T) -> i32", "s is value or valueborrow\n    T is Array<i32>", "return through(a)[0]", "")]
    [InlineData("(a: s/Array<i32>, like: s/T) -> i32", "s is value or valueborrow", "return through(a)[0]", "")]
    [InlineData("(a: s{origin b}/T) -> ref{b}/i32", "s is ref\n    T is Array<i32>", "return through(a)[0]@ref", "")]
    [InlineData("(a: s{origin b}/T) -> ref{b}/i32", "s is ref or uniq\n    T is Array<i32>", "return through(a)[0]@ref", "UnsatisfiedOriginRelation_Kd")]
    [InlineData("(a: s{origin b}/Array<i32>, like: s/T) -> ref{b}/i32", "s is ref or uniq", "return through(a)[0]@ref", "UnsatisfiedOriginRelation_Kd")]
    public void ABarePairLayerIsBorrowedAtAnOpenReference(string signature, string premises, string body, string codes)
        => Assert.Equal(codes, PairTargetCodes($"func f<s/T>{signature}\n    {premises}\n    {body}\n"));

    // SPEC 13.5.5, 10.2.2, 10.4 step 1: a pair layer ranks by its worst admitted case, and where one Semantics is left it is that Type (`s is uniq`, DECISIONS Q170: as `uniq/X` there). A stored `ref/X` is Copied as it stands, Exact, so it prefers
    // `ref/X` to `ref/W`, as a plain `ref/X` does; an owned Place's borrow and a `uniq/X`'s shared Reborrow are of the slot borrow's class, and `ref/X`
    // beside `ref/(s/X)` is ambiguous (fail-before: `s is ref`, Tool's in every form).
    [Theory]
    [InlineData("(a: s/Array<i32>, like: s/T) -> i32", "s is ref", "return look(a)", "")]
    [InlineData("(a: s/T) -> i32", "s is ref\n    T is Array<i32>", "return look(a)", "")]
    [InlineData("(a: s/Array<i32>, like: s/T) -> i32", "s is ref", "return look(if a.length == 0 => a else => a)", "")]
    [InlineData("(a: s/T, tool: ref/Tool<T>) -> i32", "s is ref", "return tool.look(a)", "")]
    [InlineData("(a: s/T, tool: ref/Tool<T>) -> i32", "s is uniq", "return tool.look(a)", "")]
    [InlineData("(a: s/Array<i32>, like: s/T) -> i32", "s is uniq", "return look(a)", "")]
    [InlineData("(a: s/Array<i32>, like: s/T) -> i32", "s is ref or uniq", "return look(a)", "AmbiguousBinding_Kd")]
    [InlineData("(a: s/Array<i32>, like: s/T) -> i32", "s is owner or ref", "return look(a)", "AmbiguousBinding_Kd")]
    [InlineData("(a: s/Array<i32>, like: s/T) -> i32", "s is value or valueborrow", "return look(a@follow@ref)", "")]
    public void APairLayerRanksByItsWorstAdmittedCase(string signature, string premises, string body, string codes)
        => Assert.Equal(codes, PairTargetCodes($"func f<s/T>{signature}\n    {premises}\n    {body}\n"));

    // SPEC 8.1.1, 8.2.3: over a target that is the pair's own by a clause the layer is the whole Type argument, whose outer Semantics is `s` in every
    // case, so a declaration that splits it reads one split (fail-before: Unsupported_Kd at Entry and Slot, UnprovenConstraint_Kd at lend, and `s2 is ref`
    // was taken as proven). It is so however the value is held, since no Origin decides a layer: in a `var`, in an anonymous function, over a pair
    // whose Origin has no name. Another target that may be a borrow shows its own layer where s is owner, which is PLAN G2158's limit.
    [Theory]
    [InlineData("(x: ref{origin a}/string, v: s{origin b}/T)", "T is ref{a}/string", "let entry = Entry.init(v@move)", "")]
    [InlineData("(x: ref{origin a}/string, v: s{origin b}/T)", "T is ref{a}/string", "let entry = Entry<s/T>.init(v@move)", "")]
    [InlineData("(x: ref{origin a}/string, v: s{origin b}/ref{a}/string, like: s/T)", "T is ref{a}/string", "let entry = Entry.init(v@move)", "")]
    [InlineData("(x: ref{origin a}/i32, v: s{origin b}/T)", "T is ref{a}/i32", "let n = match Slot<s/T>.Both(v@move, x)\n        .Both(let p, let r) => r@follow", "")]
    [InlineData("(x: ref{origin a}/i32, v: s{origin b}/T)", "T is objref{a}/Animal", "let w = lend(v@move)", "")]
    [InlineData("(x: ref{origin a}/i32, v: s{origin b}/T)", "T is uniq{a}/Array<i32>", "let w = lend(v@move)", "")]
    [InlineData("(x: ref{origin a}/i32, v: s{origin b}/T, w: s{b}/T)", "T is ref{a}/Array<i32>", "var e = Entry.init(v@move)\n    e = Entry.init(w@move)", "")]
    [InlineData("(x: ref{origin a}/i32, v: s{origin b}/T)", "T is ref{a}/string", "let g = func [v@move] () -> i32\n        let entry = Entry.init(v@move)\n        return 1", "")]
    [InlineData("<t/U>(v: s{origin b}/T, m: t/U)", "t is owner or ref\n    T is t/U", "let entry = Entry.init(v@move)", "")]
    [InlineData("<t/U>(x: ref{origin a}/i32, v: s{origin b}/T, m: t{a}/U)", "t is owner or ref\n    T is t{a}/U\n    U is string", "let entry = Entry.init(v@move)", "")]
    [InlineData("(x: ref{origin a}/i32, v: s/T)", "T is objref{a}/Animal", "var k = v@move\n    let w = lend(k@move)", "")]
    [InlineData("(x: ref{origin a}/string, v: s/T)", "T is ref{a}/string", "var k = v@move\n    shared(k@move)", "UnprovenConstraint_Kd")]
    [InlineData("(x: ref{origin a}/string, v: s/T)", "T is ref{a}/string", "shared(v@move)", "UnprovenConstraint_Kd")]
    [InlineData("(x: ref{origin a}/string, v: s{origin b}/ref{a}/string, like: s/T)", "T is Array<i32>", "let entry = Entry.init(v@move)", "Unsupported_Kd Unsupported_Kd")]
    public void APairLayerOverItsOwnTargetIsSplitOnce(string signature, string clause, string body, string codes)
    {
        signature = signature.StartsWith('<') ? "<s/T, " + signature[1..] : "<s/T>" + signature;
        Assert.Equal(codes, PairTargetCodes("struct Entry<s2/U> {origin c}\n    s2 is owner or ref\n    public let value: s2{c}/U\n    public init(value: s2{c}/U) => self.value = value@move\n" +
            "enum Slot<s2/U> {origin c}\n    s2 is owner or ref\n    Both(s2{c}/U, ref{c}/i32)\nfunc lend<s2/U>(v: s2/U) -> s2/U\n    s2 is owner or ref\n    return v@move\n" +
            $"func shared<s2/U>(v: s2/U)\n    s2 is ref\n    return ()\nfunc f{signature}\n    s is owner or ref\n    {clause}\n    {body}\n"));
    }

    [Fact]
    public void NamedPairTargetsExecute()
    {
        const string Source = PairTargets +
            "func total<s/T>(items: s/T) -> i32\n    s is value or valueborrow\n    T is Array<i32>\n    var n = through(items)[0] * 100\n    for x in items\n        n += x\n    return n\n" +
            "func sum<s/T>(pair: s/T) -> i32\n    s is ref or uniq\n    T is (i32, i32)\n    return match pair\n        (let x, let y) => x + y\n" +
            "func next<s/T>(n: s/T) -> i32\n    s is owner or uniq\n    T is i32\n    return -n + 1\n" +
            "func level<s/T>(light: s/T) -> i32\n    s is ref\n    T is Light\n    return match light\n        .On(let x) => x\n        .Off => 0\n" +
            "func legs<s/T>(pet: s/T) -> i32\n    s is ref or uniq\n    T is obj/Animal\n    return if pet is Dog => pet.legs else => 0\n" +
            "func change<s/T, t/U>(items: s/T, point: t/U)\n    s is uniq\n    T is Array<i32>\n    t is uniq\n    U is Point\n    items.append(9)\n    items[0] = 5\n    point.x = 5\n    point.grow()\n" +
            "func pick<s/T>(items: s/T, same: s/Array<i32>) -> i32\n    s is ref\n    T is Array<i32>\n    return look(items) * 10 + look(same)\n" +
            "struct Entry<s2/U> {origin c}\n    s2 is owner or ref\n    public let value: s2{c}/U\n    public let note: ref{c}/i32\n    public init(value: s2{c}/U, note: ref{c}/i32)\n" +
            "        self.value = value@move\n        self.note = note\nfunc noted<s/T>(v: s{origin b}/T, x: ref{origin a}/i32) -> i32\n    s is owner or ref\n    T is ref{a}/i32\n    let entry = Entry.init(v@move, x)\n    return entry.note@follow\n" +
            "func latest<s/T>(x: ref{origin a}/i32, v: s{origin b}/T, w: s{b}/T) -> i32\n    s is owner or ref\n    T is ref{a}/i32\n    var entry = Entry.init(v@move, x)\n    entry = Entry.init(w@move, x)\n    return entry.value@follow@follow\n" +
            "var v: Array<i32> = [1, 2, 3]\nvar p = Point.init(1)\nvar n = 5\nvar pet: obj/Animal = Dog.init()@obj@obj/Animal\nlet two = (3, 4)\nlet rest: Array<i32> = [8]\nlet light = Light.On(7)\nlet six = 6\nlet lent = six@ref\n" +
            "change(v@uniq, p@uniq)\n" +
            "Console.writeLine(\"\\(total(v@ref)) \\(total(v@uniq)) \\(total(v@move)) \\(p.twice())\")\n" +
            "Console.writeLine(\"\\(sum(two@ref)) \\(next(n@uniq)) \\(next(n)) \\(level(light@ref)) \\(legs(pet@ref)) \\(legs(pet@uniq)) \\(pick(rest@ref, rest@ref)) \\(noted(lent@ref, lent)) \\(latest(lent, lent@ref, lent@ref))\")";
        ScalarEmissionTest.EmitFixture("TypeIdentityPairTargets", Source, "519 519 519 30\n7 -4 -4 7 4 4 11 6 6\n");
    }

    // The form of a pair layer over a named target is interned once: a warm rebind of its uses allocates nothing.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void AWarmRebindBelowANamedPairTargetAllocatesNothing()
    {
        var c = CompilationTestHelper.BindSuccess(
            "func f<s/T>(a: s/T, i: isize) -> i32\n    s is ref or uniq\n    T is Array<i32>\n    return a[i] + a[0]\n()");
        Assert.Equal(0, AllocationMeasurement.Measure(() => c.Binding.Bind(BindingMode.Final)));
    }

    private static string PairTargetCodes(string source)
        => string.Join(" ", TestDiagnostics.Of(MinimalEmissionTest.Check(PairTargets + source + "public func main() => ()\n")).Select(static x => x.Code));
}
