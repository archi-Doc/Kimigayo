// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Xunit;

namespace XunitTest;

public partial class CallOriginRelationTest
{
    // t's invariant slot takes p alone, so put needs c outlives p.
    private const string FreshSlot = "struct Inv {s}\n    public let f: (ref/i32 during s) -> ref/i32 during s\n    public init(f: (ref/i32 during s) -> ref/i32 during s) => self.f = f@move\n" +
        "func put(t: ref/Inv{k}, v: ref/i32 during k.s) -> () => ()\nfunc idr<T>(v: T) -> T => v@move\n";

    private const string FreshClauses = "    s2 is owner or ref\n    origin p0 outlives r.s\n    origin a0 outlives r.s\n";

    private const string FreshMaker = "func mk<s2/U>(wp: ref/i32 during p0, wa: s2/U during a0) -> Inv{r}\n" + FreshClauses + "    return $abort(\"no\")\n";

    private const string HeldTypes = "struct S {a}\n    origin static outlives a\n    public let v: Option<ref/i32 during a>\nstruct R<T> {b}\n    public let d: ref/T during b\n";

    // SPEC 8.1.2, 15.3.6, 15.6.4 (PLAN G2905): where the call binds a pair to an owner, its occurrence has no outer Origin, so an argument that waits
    // names none there, as its typed twin gives none: the callee's other bounds alone fix the call's region. `*`: the argument.
    [Theory]
    [InlineData("literal", FreshMaker, "", "mk<i32>(wp, *)", "1", "n@move")]
    [InlineData("inferred", FreshMaker, "", "mk(wp, *)", "1", "n@move")]
    [InlineData("case", FreshMaker, "", "mk<Option<i32>>(wp, *)", ".None", "o@move")]
    [InlineData("call", FreshMaker, "", "mk<i32>(wp, *)", "idr(1)", "n@move")]
    [InlineData("value-call", FreshMaker, "    let g = mk<i32>\n", "g(wp, *)", "1", "n@move")]
    [InlineData("option", "func mk<s2/U>(wp: ref/i32 during p0, wa: Option<s2/U during a0>) -> Inv{r}\n" + FreshClauses + "    return $abort(\"no\")\n", "", "mk<i32>(wp, *)", ".None", "o@move")]
    [InlineData("meet", "func mk<s2/U>(wp: ref/i32 during p0, wa: s2/U during (a0 and b0)) -> Inv{r}\n" + FreshClauses + "    return $abort(\"no\")\n", "", "mk<i32>(wp, *)", "1", "n@move")]
    [InlineData("before", "func mk<s2/U>(wa: s2/U during a0, wp: ref/i32 during p0, wb: s2/U during b0) -> Inv{r}\n" + FreshClauses + "    origin b0 outlives r.s\n    return $abort(\"no\")\n", "", "mk(*, wp, m@move)", "1", "n@move")]
    [InlineData("default", "func mk<s2/U>(wp: ref/i32 during p0, wa: s2/U during a0, wb: Option<ref/i32 during a0> = .None) -> Inv{r}\n" + FreshClauses + "    return $abort(\"no\")\n", "", "mk<i32>(wp, *)", "1", "n@move")]
    public void AWaitingArgumentNamesNoOriginThatItsPositionHasNot(string form, string callee, string before, string call, string waiting, string typed)
    {
        foreach (var argument in (string[])[waiting, typed])
        {
            var program = FreshSlot + callee + "func f(wp: ref/i32 during p, x: ref/i32 during c, n: i32, m: i32, o: Option<i32>) -> i32\n#" + before + $"    var t = {call.Replace("*", argument)}\n    put(t@ref, x)\n    return 0\n" + Main;
            CompilationTestHelper.AssertRecordsAtLines($"{form}: {argument}", program.Replace("#", "    origin c outlives p\n"), string.Empty);
            CompilationTestHelper.AssertRecordsAtLines($"{form}-i: {argument}", program.Replace("#", string.Empty), $"UnprovenOriginRelation_Kd: var t = {call.Replace("*", argument)}");
        }
    }

    // The callee's own body: the Type argument names a0, which is no Origin of the position either (the formed layer has none).
    [Theory]
    [InlineData("Option<ref/i32 during a0>", ".None")]
    [InlineData("(Option<ref/i32 during a0>, i32)", "(.None, 1)")]
    public void AWaitingArgumentOfARecursiveCallNamesNoOriginThatItsTypeArgumentHolds(string type, string argument)
    {
        var program = FreshSlot + "func mk<s2/U>(wp: ref/i32 during p0, wa: s2/U during a0, x: ref/i32 during c) -> Inv{r}\n" + FreshClauses + $"#    var t = mk<{type}>(wp, {argument}, x)\n    put(t@ref, x)\n    return $abort(\"no\")\n" + Main;
        CompilationTestHelper.AssertRecordsAtLines(type, program.Replace("#", "    origin c outlives p0\n"), string.Empty);
        CompilationTestHelper.AssertRecordsAtLines(type + "-i", program.Replace("#", string.Empty), $"UnprovenOriginRelation_Kd: var t = mk<{type}>(wp, {argument}, x)");
    }

    // A value call has no frame: its callee's Types are formed.
    [Theory]
    [InlineData("    let g = pq<i32>\n    return g(1, b)\n")]
    [InlineData("    let g = func (v: i32, w: ref/i32) -> ref/i32 during w => w\n    return g(1, b)\n")]
    public void AWaitingArgumentOfAValueCallReadsItsFormedType(string body)
        => CompilationTestHelper.AssertRecordsAtLines(body, "func pq<s2/U>(a: s2/U during q, b: ref/i32) -> ref/i32\n    s2 is owner or ref\n    return b\nfunc f(b: ref/i32) -> ref/i32 during b\n" + body + Main, string.Empty);

    // A Constraint reads q, which is p alone where the waiting argument's position has no Origin.
    [Theory]
    [InlineData("1")]
    [InlineData("n@move")]
    public void AWaitingArgumentLeavesAConstraintTheCallsOrigin(string argument)
    {
        var program = "contract Eats<A>\n    func eat(self: ref/Self, a: A) -> i32\nfunc pick<V, s2/U>(u: V, wp: ref/i32 during p0, wa: s2/U during a0) -> ref/i32 during q\n    V is Eats<ref/i32 during q>\n    s2 is owner or ref\n" +
            $"    origin p0 outlives q\n    origin a0 outlives q\n    return $abort(\"no\")\nfunc f<T>(u: T, wp: ref/i32 during p, n: i32) -> i32\n    T is Eats<ref/i32 during p>\n    var t = pick<T, i32>(u@move, wp, {argument})\n    return 0\n" + Main;
        CompilationTestHelper.AssertRecordsAtLines(argument, program, string.Empty);
    }

    // SPEC 8.3, 10.1 step 5: a Constraint is proven as declared, so a pair layer in it names its outer Origin although the call binds the pair to an owner: a0 is no
    // region that the waiting argument alone may fix. `*`: the Constraint's Type.
    [Theory]
    [InlineData("explicit", "Option<s2/U during a0>", "mk<Option<i32>, i32>(o, n, wp, .None)")]
    [InlineData("inferred", "Option<s2/U during a0>", "mk(o, n, wp, .None)")]
    [InlineData("array", "[2 of s2/U during a0]", "mk<[2 of i32], i32>(a, n, wp, .None)")]
    public void AConstraintNamesItsOriginsWhateverTheCallBinds(string form, string required, string call)
    {
        var program = FreshSlot + "func mk<V, s2/U>(v: V, u: s2/U, wp: ref/i32 during p0, wa: Option<ref/i32 during a0>) -> Inv{r}\n" + FreshClauses + $"    V is {required}\n    return $abort(\"no\")\n" +
            $"func f(wp: ref/i32 during p, x: ref/i32 during c, n: i32, o: Option<i32>, a: [2 of i32]) -> i32\n#    var t = {call}\n    put(t@ref, x)\n    return 0\n" + Main;
        CompilationTestHelper.AssertRecordsAtLines(form, program.Replace("#", "    origin c outlives p\n"), string.Empty);
        CompilationTestHelper.AssertRecordsAtLines(form + "-i", program.Replace("#", string.Empty), $"UnprovenOriginRelation_Kd: var t = {call}");
    }

    // SPEC 15.3.6 ("A relation of a callee's contract that holds unconditionally as declared .. gives no bound"; the owner's O-948 (2); PLAN G2513): the clause, a
    // published condition and a layer of a parameter Type alike. Where s is owner, q has no other bound: with none t's region has no candidate, and
    // (t and r) outlives r is no premise. A relation that only the call makes one over `static` stays q's bound (PLAN G1944).
    [Theory]
    [InlineData("none", "", "", "", false)]
    [InlineData("clause", "", "    origin static outlives q\n", "", false)]
    [InlineData("published", ", p: Option<S during q>", "", ", .None", false)]
    [InlineData("layer", ", p: Option<ref/(ref/i32 during static) during q>", "", ", .None", false)]
    [InlineData("formation", ", p: Option<R<ref/i32 during static> during q>", "", ", .None", false)]
    [InlineData("equality", "", "    origin q == static\n", "", true)]
    [InlineData("clause-at-call", ", p: ref/i32 during m0", "    origin static outlives q\n    origin m0 outlives q\n", ", o", true)]
    [InlineData("layer-at-call", ", p: ref/i32 during m0, u: Option<ref/(ref/i32 during m0) during q>", "", ", o, .None", true)]
    [InlineData("formation-at-call", ", p: ref/i32 during m0, u: Option<R<ref/i32 during m0> during q>", "", ", o, .None", true)]
    public void ARelationThatHoldsAsDeclaredGivesNoCandidate(string form, string parameter, string clause, string argument, bool bounds)
    {
        var position = form == "equality" ? "u" : "q"; // The equality fixes q to `static`, which z's Origin is not.
        foreach (var call in (string[])["    let t = g5<s/i32>(", "    let g = g5<s/i32>\n    let t = g("])
        {
            var program = HeldTypes + $"func g5<s/U>(x: Option<ref/i32 during q>, y: s/U during {position}{parameter}) -> ref/i32 during q\n    s is owner or ref\n{clause}    return $abort(\"no\")\n" +
                "func k<s/T>(z: s/i32 during m, r: ref/i32, n: ref/i32 during m, o: ref/i32 during static) -> ref/i32 during r\n    s is owner or ref\n    origin m outlives r\n" +
                call + $".None, z@move{argument})\n    let d = func [t] (w: ref/i32 during (t and r)) -> ref/i32 during r => w\n    return d(n)\n" + Main;
            CompilationTestHelper.AssertRecordsAtLines(form, program, bounds ? string.Empty : "UnprovenOriginRelation_Kd: let d = func [t] (w: ref/i32 during (t and r)) -> ref/i32 during r => w");
        }
    }

    // The other way round: read as `static`, a would leave d alone in (a and d), which r does not outlive.
    [Theory]
    [InlineData("none", "", "", "")]
    [InlineData("clause", "", "    origin static outlives a\n", "")]
    [InlineData("meet", "", "    origin a outlives (a and d)\n", "")]
    [InlineData("published", ", q: Option<S during a>", "", ", .None")]
    [InlineData("layer", ", q: Option<ref/(ref/i32 during static) during a>", "", ", .None")]
    [InlineData("formation", ", q: Option<R<ref/i32 during static> during a>", "", ", .None")]
    public void ARelationThatHoldsAsDeclaredFixesNoOperandOfAMeet(string form, string parameter, string clause, string argument)
    {
        var program = HeldTypes + "func mk(p: Option<ref/(ref/i32 during a) during f>, y: uniq/(ref/i32 during f), w: Option<ref/(ref/i32 during d) during g>, z: uniq/(ref/i32 during g), x: ref/i32 during (a and d)" +
            $"{parameter}) -> i32\n{clause}    return 0\nfunc k(r: ref/i32, e: ref/i32, ur: uniq/(ref/i32 during r), ue: uniq/(ref/i32 during e)) -> i32 => mk(.None, ur, .None, ue, r{argument})\n" + Main;
        CompilationTestHelper.AssertRecordsAtLines(form, program, string.Empty);
    }

    // The callee's own text alone decides: an Origin of the declaring Type, or a Type argument, that is `static` at the call bounds q by it, whichever way the
    // callee is named (`during c`, `V`), an argument's known signature by its Item's own text too; `static` in that text gives q nothing, so the result is not Owned.
    [Theory]
    [InlineData("method", "struct B {c}\n    public let v: ref/i32 during c\n    public func g(self: ref/Self, *) -> Option<ref/i32 during q>\n        return .None\n", "b: ref/(B during static)", "", "b.g(.None)", "ref/i32 during c")]
    [InlineData("generic-method", "struct B<V>\n    public let v: Option<V>\n    public func g(self: ref/Self, *) -> Option<ref/i32 during q>\n        return .None\n", "b: ref/B<ref/i32 during static>", "", "b.g(.None)", "V")]
    [InlineData("requirement", "contract Mk<V>\n    func g(self: ref/Self, *) -> Option<ref/i32 during q>\n", "b: ref/T", "    T is Mk<ref/i32 during static>\n", "b.g(.None)", "V")]
    [InlineData("function", "func g<V>(*) -> Option<ref/i32 during q>\n    return .None\n", "b: i32", "", "g<ref/i32 during static>(.None)", "V")]
    [InlineData("value-call", "func g<V>(*) -> Option<ref/i32 during q>\n    return .None\n", "b: i32", "    let h = g<ref/i32 during static>\n", "h(.None)", "V")]
    [InlineData("constructor", "struct C<V> {q}\n    public let v: Option<ref/i32 during q>\n    public init(*) => self.v = .None\n", "b: i32", "", "C<ref/i32 during static>.init(.None)", "V")]
    [InlineData("case", "enum N<V> {q}\n    One(Option<ref/V during q>)\n    Two(Option<ref/i32 during q>)\n", "b: i32", "", "N<ref/i32 during static>.One(.None)", "V")]
    [InlineData("item-argument", "func g<V>(*) -> Option<ref/i32 during q>\n    return .None\nfunc two<A, B>(f: (A) -> B, g: (A) -> B) -> Option<B> => .None\n", "b: i32", "", "two(g<ref/i32 during static>, g<ref/i32 during static>)", "V")]
    [InlineData("item-argument-let", "func g<V>(*) -> Option<ref/i32 during q>\n    return .None\nfunc two<A, B>(f: (A) -> B, g: (A) -> B) -> Option<B> => .None\n", "b: i32", "    let h = g<ref/i32 during static>\n", "two(h, h)", "V")]
    [InlineData("item-arguments", "func g<V>(*) -> Option<ref/i32 during q>\n    return .None\nfunc g2<V>(*) -> Option<ref/i32 during q>\n    return .None\nfunc two<A, B>(f: (A) -> B, g: (A) -> B) -> Option<B> => .None\n", "b: i32", "", "two(g<ref/i32 during static>, g2<ref/i32 during static>)", "V")]
    [InlineData("item-argument-called", "func g<V>(*) -> Option<ref/i32 during q>\n    return .None\nfunc two<A, B>(f: (A) -> B, g: (A) -> B, a: A) -> B => f(a@move)\n", "b: i32", "", "two(g<ref/i32 during static>, g<ref/i32 during static>, .None)", "V")]
    [InlineData("item-argument-method", "func g<V>(*) -> Option<ref/i32 during q>\n    return .None\nstruct Q\n    public let n: i32\n    public func two<A, B>(self: ref/Self, f: (A) -> B, g: (A) -> B) -> Option<B> => .None\n", "b: ref/Q", "", "b.two(g<ref/i32 during static>, g<ref/i32 during static>)", "V")]
    public void AnOriginThatTheCallMakesStaticStaysABound(string form, string callee, string parameter, string before, string call, string referent)
    {
        foreach (var written in (string[])[referent, "ref/i32 during static"])
        {
            var program = "func needOwned<T>(value: T) -> ()\n    T is Owned\n" + callee.Replace("*", $"u: Option<ref/({written}) during q>").Replace("Option<ref/V during q>", $"Option<ref/({written}) during q>") +
                $"func k<T>({parameter}) -> ()\n{before}    let t = {call}\n    needOwned(t@move)\n" + Main;
            CompilationTestHelper.AssertRecordsAtLines($"{form}: {written}", program, written == referent ? string.Empty : "UnprovenConstraint_Kd: needOwned(t@move)");
        }
    }

    // SPEC 15.6.4 step 3, 15.3.4: the layer stands in a nested signature, so it is none of g's own relations, whichever text writes it; A's solution holds it, and that is
    // the call's own, so it bounds q.
    [Theory]
    [InlineData("V")]
    [InlineData("ref/i32 during static")]
    public void AKnownSignaturesOriginIsBoundByTheSlotThatHoldsIt(string written)
    {
        var program = $"func needOwned<T>(value: T) -> ()\n    T is Owned\nfunc g<V>(u: (Option<ref/({written}) during q>) -> ()) -> Option<ref/i32 during q>\n    return .None\n" +
            "func ap<A>(f: ((A) -> ()) -> Option<ref/i32 during r>, x: Option<ref/i32 during r>) -> Option<A> => .None\n" +
            "func k() -> ()\n    let t = ap(g<ref/i32 during static>, .None)\n    needOwned(t@move)\n" + Main;
        CompilationTestHelper.AssertRecordsAtLines(written, program, string.Empty);
    }

    // So do the clauses that its Types publish, a chain of them between two evidence variables included: `a outlives b` and `b outlives static` fix both.
    [Fact]
    public void AKnownSignaturesOriginIsFixedByTheClausesOfTheSlotThatHoldsIt()
    {
        var program = "func needOwned<T>(value: T) -> ()\n    T is Owned\nstruct D {a, b}\n    origin a outlives b\n    origin b outlives static\n    public let v: Option<ref/i32 during a>\n    public let w: Option<ref/i32 during b>\n" +
            "func g(u: (D{t}) -> (), w: Option<ref/i32 during s>) -> Option<ref/i32 during q>\n    origin t.a == q\n    origin t.b == s\n    return .None\n" +
            "func ap<A>(f: ((A) -> (), Option<ref/i32 during z>) -> Option<ref/i32 during r>, x: Option<ref/i32 during r>, y: Option<ref/i32 during z>) -> Option<A> => .None\nfunc k() -> ()\n    let t = ap(g, .None, .None)\n    needOwned(t@move)\n" + Main;
        CompilationTestHelper.AssertRecordsAtLines("clauses", program, string.Empty);
    }

    // Both bounds of q stand: `static`, by the Item's text, and p, by the argument, so the region is p.
    [Fact]
    public void AKnownSignaturesBoundStandsBesideItsArguments()
    {
        var program = "func g<V>(u: Option<ref/V during q>) -> Option<ref/i32 during q>\n    return .None\nfunc app<A, B>(f: (A) -> B, g: (A) -> B, a: A) -> B => f(a@move)\n" +
            "func k(x: ref/(ref/i32 during static) during p) -> Option<ref/i32 during p>\n    let o: Option<ref/(ref/i32 during static) during p> = .Some(x)\n    return app(g<ref/i32 during static>, g<ref/i32 during static>, o@move)\n" + Main;
        CompilationTestHelper.AssertRecordsAtLines("app", program, string.Empty);
    }

    // SPEC 10.8 (`checkedAfter`), 15.6.4: the solution of A owes the condition that Pair's conformance publishes, c outlives d; the condition shortens no Origin of it, whether one binding gives A or two (PLAN G3408). `h` states t.b == x, so the ordinary meet of g and h gives Pair over c and (c and d), which owes nothing more.
    [Theory]
    [InlineData("ae(g", "    origin c outlives d\n", "")]
    [InlineData("ae(g", "", "UnprovenOriginRelation_Kd: let t = ae(g, p@move, q@move, .None)")]
    [InlineData("a2(g, g", "    origin c outlives d\n", "")]
    [InlineData("a2(g, g", "", "UnprovenOriginRelation_Kd: let t = a2(g, g, p@move, q@move, .None)")]
    [InlineData("a2(g, h", "", "")]
    public void AConformancesConditionBoundsNoSlotOfAKnownSignature(string call, string clause, string records)
    {
        const string Signature = "(u: (Option<Shelf<Pair{t}>>) -> (), xx: Option<ref/i32 during x>, yy: Option<ref/i32 during y>) -> Option<ref/i32 during y>\n    origin t.a == x\n";
        const string Taken = "((A) -> (), Option<ref/i32 during m>, Option<ref/i32 during n>) -> Option<ref/i32 during r>";
        const string Rest = ", xx: Option<ref/i32 during m>, yy: Option<ref/i32 during n>, zz: Option<ref/i32 during r>) -> Option<A> => .None\n";
        var program = "contract Keeper\n    associate Kept\nstruct Pair {a, b}\n    Self is Keeper\n    associate Kept is ref/(ref/i32 during a) during b\n    public let first: ref/i32 during a\n    public let second: ref/i32 during b\n" +
            "struct Shelf<T>\n    T is Keeper\n    public let item: Option<T>\n" +
            "func g" + Signature + "    origin t.b == y\n    return .None\nfunc h" + Signature + "    origin t.b == x\n    return .None\nfunc ae<A>(f: " + Taken + Rest + "func a2<A>(f: " + Taken + ", h: " + Taken + Rest +
            $"func k(p: Option<ref/i32 during c>, q: Option<ref/i32 during d>) -> ()\n{clause}    let t = {call}, p@move, q@move, .None)\n" + Main;
        CompilationTestHelper.AssertRecordsAtLines("condition " + call + clause, program, records);
    }

    // SPEC 15.6.4 step 3, 4.8.2, 14.6.2 (PLAN G3603): the solve of a member's call reads the Origins that the member's Type declares as the receiver's Type gives them, a
    // Slice's `source` too: where the handle is a captured value, its borrow is the Closure's own, and `source` outlives it.
    [Theory]
    [InlineData("for", "i32", "() -> i32\n        var n = 0\n        for v in s => n += v\n        return n")]
    [InlineData("index", "i32", "() -> i32 => s.index(0)@follow")]
    [InlineData("list", "i32", "[s] () -> i32 => s.index(0)@follow")]
    [InlineData("iterate", "i32", "() => s.iterate()")]
    [InlineData("nested", "i32", "() -> i32\n        let g = func () -> i32 => s.index(0)@follow\n        return g()")]
    [InlineData("abstract", "T", "() -> isize\n        for v in s => return 1\n        return 0")]
    public void AMembersOriginIsTheReceiversInACapturedSlice(string form, string element, string body)
    {
        var program = $"func k<T>(s: Slice<{element}>)\n    let f = func {body}\n    _ = f()\n" + Main;
        CompilationTestHelper.AssertRecordsAtLines(form, program, string.Empty);
    }

    // The element keeps `source`, so it outlives the Closure and the handle, and no storage that the Slice borrows.
    [Theory]
    [InlineData("s.slice()", "")]
    [InlineData("a.slice()", "UnprovenOriginRelation_Kd: return f()")]
    public void AnElementOfACapturedSliceKeepsItsSource(string view, string records)
    {
        var program = $"func k(a: ref/Array<i32> during b, s: Slice<i32> during c) -> ref/i32 during c\n    let t = {view}\n    let f = func () => t.index(0)\n    return f()\n" + Main;
        CompilationTestHelper.AssertRecordsAtLines(view, program, records);
    }
}
