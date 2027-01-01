// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Xunit;

namespace XunitTest;

public partial class CallOriginRelationTest
{
    // t's invariant slot takes p alone, so put needs c outlives p.
    private const string FreshSlot = "struct Inv {origin s}\n    public let f: (ref{s}/i32) -> ref{s}/i32\n    public init(f: (ref{s}/i32) -> ref{s}/i32) => self.f = f@move\n" +
        "func put {origin k} (t: ref/Inv{k}, v: ref{k}/i32) -> () => ()\nfunc idr<T>(v: T) -> T => v@move\n";

    private const string FreshClauses = "    s2 is owner or ref\n    wp outlives r\n    a0 outlives r\n";

    private const string FreshMaker = "func mk<s2/U> {origin a0, origin r} (wp: ref/i32, wa: s2{a0}/U) -> Inv{r}\n" + FreshClauses + "    return $abort(\"no\")\n";

    private const string NotOwned = "UnprovenConstraint_Kd: needOwned(t@move)";

    private const string HeldTypes = "struct S {origin a}\n    static outlives a\n    public let v: Option<ref{a}/i32>\nstruct R<T> {origin b}\n    public let d: ref{b}/T\n";

    // SPEC 8.1.2, 15.3.6, 15.6.4 (PLAN G2905): where the call binds a pair to an owner, its occurrence has no outer Origin, so an argument that waits
    // names none there, as its typed twin gives none: the callee's other bounds alone fix the call's region. `*`: the argument.
    [Theory]
    [InlineData("literal", FreshMaker, "", "mk<i32>(wp, *)", "1", "n@move")]
    [InlineData("inferred", FreshMaker, "", "mk(wp, *)", "1", "n@move")]
    [InlineData("case", FreshMaker, "", "mk<Option<i32>>(wp, *)", ".None", "o@move")]
    [InlineData("call", FreshMaker, "", "mk<i32>(wp, *)", "idr(1)", "n@move")]
    [InlineData("value-call", FreshMaker, "    let g = mk<i32>\n", "g(wp, *)", "1", "n@move")]
    [InlineData("option", "func mk<s2/U> {origin a0, origin r} (wp: ref/i32, wa: Option<s2{a0}/U>) -> Inv{r}\n" + FreshClauses + "    return $abort(\"no\")\n", "", "mk<i32>(wp, *)", ".None", "o@move")]
    [InlineData("meet", "func mk<s2/U> {origin a0, origin b0, origin r} (wp: ref/i32, wa: s2{a0 and b0}/U, pa: Option<ref{a0}/i32> = .None, pb: Option<ref{b0}/i32> = .None) -> Inv{r}\n" + FreshClauses + "    return $abort(\"no\")\n", "", "mk<i32>(wp, *)", "1", "n@move")]
    [InlineData("before", "func mk<s2/U> {origin a0, origin b0, origin r} (wa: s2{a0}/U, wp: ref/i32, wb: s2{b0}/U) -> Inv{r}\n" + FreshClauses + "    b0 outlives r\n    return $abort(\"no\")\n", "", "mk(*, wp, m@move)", "1", "n@move")]
    [InlineData("default", "func mk<s2/U> {origin a0, origin r} (wp: ref/i32, wa: s2{a0}/U, wb: Option<ref{a0}/i32> = .None) -> Inv{r}\n" + FreshClauses + "    return $abort(\"no\")\n", "", "mk<i32>(wp, *)", "1", "n@move")]
    public void AWaitingArgumentNamesNoOriginThatItsPositionHasNot(string form, string callee, string before, string call, string waiting, string typed)
    {
        foreach (var argument in (string[])[waiting, typed])
        {
            var program = FreshSlot + callee + "func f(wp: ref/i32, x: ref/i32, n: i32, m: i32, o: Option<i32>) -> i32\n#" + before + $"    var t = {call.Replace("*", argument)}\n    put(t@ref, x)\n    return 0\n" + Main;
            CompilationTestHelper.AssertRecordsAtLines($"{form}: {argument}", program.Replace("#", "    x outlives wp\n"), string.Empty);
            CompilationTestHelper.AssertRecordsAtLines($"{form}-i: {argument}", program.Replace("#", string.Empty), $"UnprovenOriginRelation_Kd: var t = {call.Replace("*", argument)}");
        }
    }

    // The callee's own body: the Type argument names a0, which is no Origin of the position either (the formed layer has none).
    [Theory]
    [InlineData("Option<ref{a0}/i32>", ".None")]
    [InlineData("(Option<ref{a0}/i32>, i32)", "(.None, 1)")]
    public void AWaitingArgumentOfARecursiveCallNamesNoOriginThatItsTypeArgumentHolds(string type, string argument)
    {
        var program = FreshSlot + "func mk<s2/U> {origin a0, origin r} (wp: ref/i32, wa: s2{a0}/U, x: ref/i32) -> Inv{r}\n" + FreshClauses + $"#    var t = mk<{type}>(wp, {argument}, x)\n    put(t@ref, x)\n    return $abort(\"no\")\n" + Main;
        CompilationTestHelper.AssertRecordsAtLines(type, program.Replace("#", "    x outlives wp\n"), string.Empty);
        CompilationTestHelper.AssertRecordsAtLines(type + "-i", program.Replace("#", string.Empty), $"UnprovenOriginRelation_Kd: var t = mk<{type}>(wp, {argument}, x)");
    }

    // A value call has no frame: its callee's Types are formed.
    [Theory]
    [InlineData("    let g = pq<i32>\n    return g(1, b)\n")]
    [InlineData("    let g = func (v: i32, w: ref/i32) -> ref{w}/i32 => w\n    return g(1, b)\n")]
    public void AWaitingArgumentOfAValueCallReadsItsFormedType(string body)
        => CompilationTestHelper.AssertRecordsAtLines(body, "func pq<s2/U> {origin q} (a: s2{q}/U, b: ref/i32) -> ref{q and b}/i32\n    s2 is owner or ref\n    return b\nfunc f(b: ref/i32) -> ref{b}/i32\n" + body + Main, string.Empty);

    // A Constraint reads q, which is p alone where the waiting argument's position has no Origin.
    [Theory]
    [InlineData("1")]
    [InlineData("n@move")]
    public void AWaitingArgumentLeavesAConstraintTheCallsOrigin(string argument)
    {
        var program = "contract Eats<A>\n    func eat(self: ref/Self, a: A) -> i32\nfunc pick<V is Eats<ref{q}/i32>, s2/U> {origin a0, origin q} (u: V, wp: ref/i32, wa: s2{a0}/U) -> ref{q}/i32\n    s2 is owner or ref\n" +
            $"    wp outlives q\n    a0 outlives q\n    return $abort(\"no\")\nfunc f<T is Eats<ref{{wp}}/i32>>(u: T, wp: ref/i32, n: i32) -> i32\n    var t = pick<T, i32>(u@move, wp, {argument})\n    return 0\n" + Main;
        CompilationTestHelper.AssertRecordsAtLines(argument, program, string.Empty);
    }

    // SPEC 8.3, 10.1 step 5: a Constraint is proven as declared, so a pair layer in it names its outer Origin although the call binds the pair to an owner: a0 is no
    // region that the waiting argument alone may fix. `*`: the Constraint's Type.
    [Theory]
    [InlineData("explicit", "Option<s2{a0}/U>", "mk<Option<i32>, i32>(o, n, wp, .None)")]
    [InlineData("inferred", "Option<s2{a0}/U>", "mk(o, n, wp, .None)")]
    [InlineData("array", "[2 of s2{a0}/U]", "mk<[2 of i32], i32>(a, n, wp, .None)")]
    public void AConstraintNamesItsOriginsWhateverTheCallBinds(string form, string required, string call)
    {
        var program = FreshSlot + "func mk<V is " + required + ", s2/U> {origin a0, origin r} (v: V, u: s2/U, wp: ref/i32, wa: Option<ref{a0}/i32>) -> Inv{r}\n" + FreshClauses + "    return $abort(\"no\")\n" +
            $"func f(wp: ref/i32, x: ref/i32, n: i32, o: Option<i32>, a: [2 of i32]) -> i32\n#    var t = {call}\n    put(t@ref, x)\n    return 0\n" + Main;
        CompilationTestHelper.AssertRecordsAtLines(form, program.Replace("#", "    x outlives wp\n"), string.Empty);
        CompilationTestHelper.AssertRecordsAtLines(form + "-i", program.Replace("#", string.Empty), $"UnprovenOriginRelation_Kd: var t = {call}");
    }

    // SPEC 15.3.6 ("A relation of a callee's contract that holds unconditionally as declared .. gives no bound"; the owner's O-948 (2); PLAN G2513): the clause, a
    // published condition and a layer of a parameter Type alike. Where s is owner, q has no other bound: with none t's region has no candidate, and
    // (t and r) outlives r is no premise. A relation that only the call makes one over `static` stays q's bound (PLAN G1944).
    [Theory]
    [InlineData("none", "", "", "", false)]
    [InlineData("clause", "", "    static outlives q\n", "", false)]
    [InlineData("published", ", p: Option<S{q}>", "", ", .None", false)]
    [InlineData("layer", ", p: Option<ref{q}/ref{static}/i32>", "", ", .None", false)]
    [InlineData("formation", ", p: Option<R<ref{static}/i32>{q}>", "", ", .None", false)]
    [InlineData("equality", "", "    q outlives static\n    static outlives q\n", "", true)]
    [InlineData("clause-at-call", ", p: ref/i32", "    static outlives q\n    p outlives q\n", ", o", true)]
    [InlineData("layer-at-call", ", p: ref/i32, u: Option<ref{q}/ref{p}/i32>", "", ", o, .None", true)]
    [InlineData("formation-at-call", ", p: ref/i32, u: Option<R<ref{p}/i32>{q}>", "", ", o, .None", true)]
    public void ARelationThatHoldsAsDeclaredGivesNoCandidate(string form, string parameter, string clause, string argument, bool bounds)
    {
        var (own, layer) = form == "equality" ? (", origin u", "s{u}/U") : (string.Empty, "s{q}/U"); // The equality fixes q to `static`, which z's Origin is not.
        foreach (var call in (string[])["    let t = g5<s/i32>(", "    let g = g5<s/i32>\n    let t = g("])
        {
            var program = HeldTypes + $"func g5<s/U> {{origin q{own}}} (x: Option<ref{{q}}/i32>, y: {layer}{parameter}) -> ref{{q}}/i32\n    s is owner or ref\n{clause}    return $abort(\"no\")\n" +
                "func k<s/T> {origin m} (z: s{m}/i32, r: ref/i32, n: ref{m}/i32, o: ref{static}/i32) -> ref{r}/i32\n    s is owner or ref\n    m outlives r\n" +
                call + $".None, z@move{argument})\n    let d = func [t] (w: ref{{t and r}}/i32) -> ref{{r}}/i32 => w\n    return d(n)\n" + Main;
            CompilationTestHelper.AssertRecordsAtLines(form, program, bounds ? string.Empty : "UnprovenOriginRelation_Kd: let d = func [t] (w: ref{t and r}/i32) -> ref{r}/i32 => w");
        }
    }

    // The other way round: read as `static`, a would leave d alone in (a and d), which r does not outlive.
    [Theory]
    [InlineData("none", "", "", "")]
    [InlineData("clause", "", "    static outlives a\n", "")]
    [InlineData("meet", "", "    a outlives (a and d)\n", "")]
    [InlineData("published", ", q: Option<S{a}>", "", ", .None")]
    [InlineData("layer", ", q: Option<ref{a}/ref{static}/i32>", "", ", .None")]
    [InlineData("formation", ", q: Option<R<ref{static}/i32>{a}>", "", ", .None")]
    public void ARelationThatHoldsAsDeclaredFixesNoOperandOfAMeet(string form, string parameter, string clause, string argument)
    {
        var program = HeldTypes + "func mk {origin f, origin a, origin g, origin d} (p: Option<ref{f}/ref{a}/i32>, y: uniq/ref{f}/i32, w: Option<ref{g}/ref{d}/i32>, z: uniq/ref{g}/i32, x: ref{a and d}/i32" +
            $"{parameter}) -> i32\n{clause}    return 0\nfunc k(r: ref/i32, e: ref/i32, ur: uniq/ref{{r}}/i32, ue: uniq/ref{{e}}/i32) -> i32 => mk(.None, ur, .None, ue, r{argument})\n" + Main;
        CompilationTestHelper.AssertRecordsAtLines(form, program, string.Empty);
    }

    // The callee's own text alone decides: an Origin of the declaring Type, or a Type argument, that is `static` at the call bounds q by it, whichever way the
    // callee is named (`{c}`, `V`); `static` in that text gives q nothing, so the result is not Owned. An argument's known signature stands in a Type argument of the call, whose own
    // relation gives none, whichever text writes it (`item-`; the owner's O-1416, DECISIONS Q154, Q157).
    [Theory]
    [InlineData("method", "struct B {origin c}\n    public let v: ref{c}/i32\n    public func g {origin q} (self: ref/Self, *) -> Option<ref{q}/i32>\n        return .None\n", "b: ref/B{static}", "", "b.g(.None)", "ref{c}/i32", "")]
    [InlineData("generic-method", "struct B<V>\n    public let v: Option<V>\n    public func g {origin q} (self: ref/Self, *) -> Option<ref{q}/i32>\n        return .None\n", "b: ref/B<ref{static}/i32>", "", "b.g(.None)", "V", "")]
    [InlineData("requirement", "contract Mk<V>\n    func g {origin q} (self: ref/Self, *) -> Option<ref{q}/i32>\n", "b: ref/T", "T is Mk<ref{static}/i32>", "b.g(.None)", "V", "")]
    [InlineData("function", "func g<V> {origin q} (*) -> Option<ref{q}/i32>\n    return .None\n", "b: i32", "", "g<ref{static}/i32>(.None)", "V", "")]
    [InlineData("value-call", "func g<V> {origin q} (*) -> Option<ref{q}/i32>\n    return .None\n", "b: i32", "    let h = g<ref{static}/i32>\n", "h(.None)", "V", "")]
    [InlineData("constructor", "struct C<V> {origin q}\n    public let v: Option<ref{q}/i32>\n    public init(u: Option<ref{q}/V>) => self.v = .None\n", "b: i32", "", "C<ref{static}/i32>.init(.None)", "V", "")]
    [InlineData("case", "enum N<V> {origin q}\n    One(Option<ref{q}/V>)\n    Two(Option<ref{q}/i32>)\n", "b: i32", "", "N<ref{static}/i32>.One(.None)", "V", "")]
    [InlineData("item-argument", "func g<V> {origin q} (*) -> Option<ref{q}/i32>\n    return .None\nfunc two<A, B>(f: (A) -> B, g: (A) -> B) -> Option<B> => .None\n", "b: i32", "", "two(g<ref{static}/i32>, g<ref{static}/i32>)", "V", NotOwned)]
    [InlineData("item-argument-let", "func g<V> {origin q} (*) -> Option<ref{q}/i32>\n    return .None\nfunc two<A, B>(f: (A) -> B, g: (A) -> B) -> Option<B> => .None\n", "b: i32", "    let h = g<ref{static}/i32>\n", "two(h, h)", "V", NotOwned)]
    [InlineData("item-arguments", "func g<V> {origin q} (*) -> Option<ref{q}/i32>\n    return .None\nfunc g2<V> {origin q} (*) -> Option<ref{q}/i32>\n    return .None\nfunc two<A, B>(f: (A) -> B, g: (A) -> B) -> Option<B> => .None\n", "b: i32", "", "two(g<ref{static}/i32>, g2<ref{static}/i32>)", "V", NotOwned)]
    [InlineData("item-argument-called", "func g<V> {origin q} (*) -> Option<ref{q}/i32>\n    return .None\nfunc two<A, B>(f: (A) -> B, g: (A) -> B, a: A) -> B => f(a@move)\n", "b: i32", "", "two(g<ref{static}/i32>, g<ref{static}/i32>, .None)", "V", NotOwned)]
    [InlineData("item-argument-method", "func g<V> {origin q} (*) -> Option<ref{q}/i32>\n    return .None\nstruct Q\n    public let n: i32\n    public func two<A, B>(self: ref/Self, f: (A) -> B, g: (A) -> B) -> Option<B> => .None\n", "b: ref/Q", "", "b.two(g<ref{static}/i32>, g<ref{static}/i32>)", "V", NotOwned)]
    public void AnOriginThatTheCallMakesStaticStaysABound(string form, string callee, string parameter, string before, string call, string referent, string records)
    {
        var asked = before.StartsWith("T is ", StringComparison.Ordinal);
        foreach (var written in (string[])[referent, "ref{static}/i32"])
        {
            var program = "func needOwned<T is Owned>(value: T) -> () => ()\n" + callee.Replace("*", $"u: Option<ref{{q}}/{written}>").Replace("Option<ref{q}/V>", $"Option<ref{{q}}/{written}>") +
                $"func k<{(asked ? before : "T")}>({parameter}) -> ()\n{(asked ? string.Empty : before)}    let t = {call}\n    needOwned(t@move)\n" + Main;
            CompilationTestHelper.AssertRecordsAtLines($"{form}: {written}", program, written == referent ? records : NotOwned);
        }
    }

    // SPEC 15.6.4 step 3, 15.3.4, 15.3.6: the layer stands in a nested signature, so it is none that g writes, whichever text writes it; A's solution holds it, whose own relation it
    // is, so it gives q no candidate (the owner's O-1416, DECISIONS Q154, Q157).
    [Theory]
    [InlineData("V")]
    [InlineData("ref{static}/i32")]
    public void AKnownSignaturesOriginTakesNoValueFromTheSlotThatHoldsIt(string written)
    {
        var program = $"func needOwned<T is Owned>(value: T) -> () => ()\nfunc g<V> {{origin q}} (u: (Option<ref{{q}}/{written}>) -> ()) -> Option<ref{{q}}/i32>\n    return .None\n" +
            "func ap<A> {origin r} (f: ((A) -> ()) -> Option<ref{r}/i32>, x: Option<ref{r}/i32>) -> Option<A> => .None\n" +
            "func k() -> ()\n    let t = ap(g<ref{static}/i32>, .None)\n    needOwned(t@move)\n" + Main;
        CompilationTestHelper.AssertRecordsAtLines(written, program, NotOwned);
    }

    // So do the clauses that its Types publish, a chain of them between two evidence variables included: `a outlives b` and `b outlives static` fix both.
    [Fact]
    public void AKnownSignaturesOriginIsFixedByTheClausesOfTheSlotThatHoldsIt()
    {
        var program = "func needOwned<T is Owned>(value: T) -> () => ()\nstruct D {origin a, origin b}\n    a outlives b\n    b outlives static\n    public let v: Option<ref{a}/i32>\n    public let w: Option<ref{b}/i32>\n" +
            "func g {origin s, origin q} (u: (D{a: q, b: s}) -> (), w: Option<ref{s}/i32>) -> Option<ref{q}/i32>\n    return .None\n" +
            "func ap<A> {origin r, origin z} (f: ((A) -> (), Option<ref{z}/i32>) -> Option<ref{r}/i32>, x: Option<ref{r}/i32>, y: Option<ref{z}/i32>) -> Option<A> => .None\nfunc k() -> ()\n    let t = ap(g, .None, .None)\n    needOwned(t@move)\n" + Main;
        CompilationTestHelper.AssertRecordsAtLines("clauses", program, string.Empty);
    }

    // Both bounds of q stand: `static`, by the Item's text, and p, by the argument, so the region is p.
    [Fact]
    public void AKnownSignaturesBoundStandsBesideItsArguments()
    {
        var program = "func g<V> {origin q} (u: Option<ref{q}/V>) -> Option<ref{q}/i32>\n    return .None\nfunc app<A, B>(f: (A) -> B, g: (A) -> B, a: A) -> B => f(a@move)\n" +
            "func k(x: ref/ref{static}/i32) -> Option<ref{x}/i32>\n    let o: Option<ref{x}/ref{static}/i32> = .Some(x)\n    return app(g<ref{static}/i32>, g<ref{static}/i32>, o@move)\n" + Main;
        CompilationTestHelper.AssertRecordsAtLines("app", program, string.Empty);
    }

    // SPEC 10.8 (`checkedAfter`), 15.6.4: the solution of A owes the condition that Pair's conformance publishes, c outlives d; the condition shortens no Origin of it, whether one binding gives A or two (PLAN G3408). In `h`, Pair's b is x, so the ordinary meet of g and h gives Pair over c and (c and d), which owes nothing more.
    [Theory]
    [InlineData("ae(g", "    c outlives d\n", "")]
    [InlineData("ae(g", "", "UnprovenOriginRelation_Kd: let t = ae(g, p@move, q@move, .None)")]
    [InlineData("a2(g, g", "    c outlives d\n", "")]
    [InlineData("a2(g, g", "", "UnprovenOriginRelation_Kd: let t = a2(g, g, p@move, q@move, .None)")]
    [InlineData("a2(g, h", "", "")]
    public void AConformancesConditionBoundsNoSlotOfAKnownSignature(string call, string clause, string records)
    {
        const string Signature = " {origin x, origin y} (u: (Option<Shelf<Pair{a: x, b: %}>>) -> (), xx: Option<ref{x}/i32>, yy: Option<ref{y}/i32>) -> Option<ref{y}/i32>\n";
        const string Taken = "((A) -> (), Option<ref{m}/i32>, Option<ref{n}/i32>) -> Option<ref{r}/i32>";
        const string Rest = ", xx: Option<ref{m}/i32>, yy: Option<ref{n}/i32>, zz: Option<ref{r}/i32>) -> Option<A> => .None\n";
        var program = "contract Keeper\n    associate Kept\nstruct Pair {origin a, origin b}\n    Self is Keeper\n    associate Kept is ref{b}/ref{a}/i32\n    public let first: ref{a}/i32\n    public let second: ref{b}/i32\n" +
            "struct Shelf<T is Keeper>\n    public let item: Option<T>\n" +
            "func g" + Signature.Replace("%", "y", StringComparison.Ordinal) + "    return .None\nfunc h" + Signature.Replace("%", "x", StringComparison.Ordinal) + "    return .None\nfunc ae<A> {origin m, origin n, origin r} (f: " + Taken + Rest + "func a2<A> {origin m, origin n, origin r} (f: " + Taken + ", h: " + Taken + Rest +
            $"func k {{origin c, origin d}} (p: Option<ref{{c}}/i32>, q: Option<ref{{d}}/i32>, named: Option<(ref{{c}}/i32, ref{{d}}/i32)>) -> ()\n{clause}    let t = {call}, p@move, q@move, .None)\n" + Main;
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
        var program = $"func k(a: ref/Array<i32>, s: Slice<i32>) -> ref{{s.source}}/i32\n    let t = {view}\n    let f = func () => t.index(0)\n    return f()\n" + Main;
        CompilationTestHelper.AssertRecordsAtLines(view, program, records);
    }

    // SPEC 8.1.1, 15.3.2, 15.6.4 step 3, 15.3.6 (PLAN G4060): the formation of a parameter's Type over a pair, `o(s/T) outlives o`, bounds the callee's `o` as
    // `OwnedOrigins(T) outlives o` does over a Type parameter: the Type argument gives both ends' Origins, so a window lent for longer than its entries' slot is
    // read for as long as they all live, and a result that needs more is refused. Each program stands beside its twin over a Type parameter (Plain), with one
    // verdict and one record. Fail first on 3b585eaba: each program over the pair that has no `-i`.
    [Theory]
    [InlineData("function", "struct Window<s/T> {origin o}\n    Self is Copy\n    s is ref or uniq\n    public let first: ref{o}/s/T\nfunc ask<s/T>(w: Window<s/T>, like: ref/s/T) -> bool\n    s is ref or uniq\n    return true\n", "bool", "Window<ref{a}/i32>", "", "ask(w, mine@ref)", "")]
    [InlineData("function-i", "struct Window<s/T> {origin o}\n    Self is Copy\n    s is ref or uniq\n    public let first: ref{o}/s/T\nfunc ask<s/T>(w: Window<s/T>, like: ref/s/T) -> ref{w.o}/s/T\n    s is ref or uniq\n    return w.first\n", "ref{w.o}/ref{a}/i32", "Window<ref{a}/i32>", "", "ask(w, mine@ref)", "UnsatisfiedOriginRelation_Kd: return ask(w, mine@ref)")]
    [InlineData("struct in a struct", "struct Window<s/T> {origin o}\n    Self is Copy\n    s is ref or uniq\n    public let first: ref{o}/s/T\nstruct Frame<s/T> {origin o}\n    Self is Copy\n    s is ref or uniq\n    public let win: Window<s/T>{o}\nfunc ask<s/T>(w: Frame<s/T>, like: ref/s/T) -> bool\n    s is ref or uniq\n    return true\n", "bool", "Frame<ref{a}/i32>", "", "ask(w, mine@ref)", "")]
    [InlineData("struct in a struct-i", "struct Window<s/T> {origin o}\n    Self is Copy\n    s is ref or uniq\n    public let first: ref{o}/s/T\nstruct Frame<s/T> {origin o}\n    Self is Copy\n    s is ref or uniq\n    public let win: Window<s/T>{o}\nfunc ask<s/T>(w: Frame<s/T>, like: ref/s/T) -> ref{w.o}/s/T\n    s is ref or uniq\n    return w.win.first\n", "ref{w.o}/ref{a}/i32", "Frame<ref{a}/i32>", "", "ask(w, mine@ref)", "UnsatisfiedOriginRelation_Kd: return ask(w, mine@ref)")]
    [InlineData("enum", "enum Slot<s/T> {origin o}\n    Self is Copy\n    s is ref or uniq\n    Some(ref{o}/s/T)\n    None\nfunc ask<s/T>(w: Slot<s/T>, like: ref/s/T) -> bool\n    s is ref or uniq\n    return true\n", "bool", "Slot<ref{a}/i32>", "", "ask(w, mine@ref)", "")]
    [InlineData("enum-i", "enum Slot<s/T> {origin o}\n    Self is Copy\n    s is ref or uniq\n    Some(ref{o}/s/T)\n    None\nfunc ask<s/T>(w: Slot<s/T>, like: ref/s/T) -> ref{w.o}/s/T\n    s is ref or uniq\n    return match w\n        .Some(let first) => first\n        .None => $abort(\"none\")\n", "ref{w.o}/ref{a}/i32", "Slot<ref{a}/i32>", "", "ask(w, mine@ref)", "UnsatisfiedOriginRelation_Kd: return ask(w, mine@ref)")]
    [InlineData("requirement", "struct Window<s/T> {origin o}\n    Self is Copy\n    s is ref or uniq\n    public let first: ref{o}/s/T\ncontract Rule\n    func ask<s/T>(self: ref/Self, w: Window<s/T>, like: ref/s/T) -> bool\n        s is ref or uniq\n", "bool", "Window<ref{a}/i32>, r: ref/R", "<R is Rule>", "r.ask(w, mine@ref)", "")]
    [InlineData("requirement-i", "struct Window<s/T> {origin o}\n    Self is Copy\n    s is ref or uniq\n    public let first: ref{o}/s/T\ncontract Rule\n    func ask<s/T>(self: ref/Self, w: Window<s/T>, like: ref/s/T) -> ref{w.o}/s/T\n        s is ref or uniq\n", "ref{w.o}/ref{a}/i32", "Window<ref{a}/i32>, r: ref/R", "<R is Rule>", "r.ask(w, mine@ref)", "UnsatisfiedOriginRelation_Kd: return r.ask(w, mine@ref)")]
    [InlineData("exclusive", "struct Window<s/T> {origin o}\n    Self is Copy\n    s is uniq\n    public let first: ref{o}/s/T\nfunc ask<s/T>(w: Window<s/T>, like: ref/s/T) -> bool\n    s is uniq\n    return true\n", "bool", "Window<uniq{a}/i32>", "", "ask(w, mine@ref)", "")]
    [InlineData("exclusive-i", "struct Window<s/T> {origin o}\n    Self is Copy\n    s is uniq\n    public let first: ref{o}/s/T\nfunc ask<s/T>(w: Window<s/T>, like: ref/s/T) -> ref{w.o}/s/T\n    s is uniq\n    return w.first\n", "ref{w.o}/uniq{a}/i32", "Window<uniq{a}/i32>", "", "ask(w, mine@ref)", "UnsatisfiedOriginRelation_Kd: return ask(w, mine@ref)")]
    [InlineData("borrow or value", "struct Window<s/T> {origin o}\n    public let first: ref{o}/s/T\nfunc ask<s/T>(w: ref/Window<s/T>, like: ref/s/T) -> bool\n    return true\n", "bool", "ref/Window<ref{a}/i32>", "", "ask(w, mine@ref)", "")]
    [InlineData("borrow or value-i", "struct Window<s/T> {origin o}\n    public let first: ref{o}/s/T\nfunc ask<s/T>(w: ref/Window<s/T>, like: ref/s/T) -> ref{w.o}/s/T\n    return w.first\n", "ref{w.o}/ref{a}/i32", "ref/Window<ref{a}/i32>", "", "ask(w, mine@ref)", "UnsatisfiedOriginRelation_Kd: return ask(w, mine@ref)")]
    public void APairsOuterOriginBoundsACallAsATypeParametersOriginsDo(string form, string declarations, string result, string window, string asked, string call, string records)
    {
        var local = window.Contains("uniq", StringComparison.Ordinal) ? "    var c: i32 = 1\n    let mine = c@uniq\n" : "    let c: i32 = 1\n    let mine = c@ref\n";
        var program = $"{declarations}func look{asked} {{origin a}} (w: {window}, named: Option<ref{{a}}/i32>) -> {result}\n{local}    return {call}\n" + Main;
        CompilationTestHelper.AssertRecordsAtLines(form, program, records);
        CompilationTestHelper.AssertRecordsAtLines(form + " over T", Plain(program), records);
    }

    // SPEC 15.3.6, 15.6.1, 15.6.4 step 3, 15.3.7 (PLAN G2396): a relation that a parameter's or a result's Type states, with an Origin of the callee and what a
    // Type argument stores in one end, as of `Hold<(ref{p}/i32, s/T)>{y}`, bounds the call by each operand of that end: the callee's by its place, the argument's
    // by what it gives. So an argument that waits lets a result live as long as they all do (`%` at `holds`), and a result that needs more than one of them gives
    // is refused at the line of `record` (`%` at each of `fails`), over a pair and over a Type parameter alike. Fail first on d883725b0: every form but
    // `recursion`, `argument` by CheckFaulted_Kd.
    [Theory]
    [InlineData("function", "func limit<s/T> {origin p} (w: Option<Hold<(ref{p}/i32, s/T)>{y}>, z: ref{p}/i32, y: ref/i32) -> ref{y}/i32\n    s is ref or uniq\n    return y\nfunc keep(z: ref/i32, a: ref/i32, k: ref/i32) -> ref{%}/i32 => limit<ref{k}/i32>(.None, z, a)\n", "a and z and k", "a and z|a and k", "UnprovenOriginRelation_Kd: func keep")]
    [InlineData("number", "func limit<s/T> {origin p} (w: Option<Hold<(ref{p}/i32, s/T)>{y}>, z: ref{p}/i32, y: ref/i32) -> ref{y}/i32\n    s is owner or ref\n    return y\nfunc keep(z: ref/i32, a: ref/i32) -> ref{%}/i32 => limit<i32>(.None, z, a)\n", "a and z", "a", "UnprovenOriginRelation_Kd: func keep")]
    [InlineData("caller's own pair", "func limit<s/T> {origin p} (w: Option<Hold<(ref{p}/i32, s/T)>{y}>, z: ref{p}/i32, y: ref/i32) -> ref{y}/i32\n    s is ref or uniq\n    return y\nfunc keep<t/U>(z: ref/i32, a: ref/i32, k: ref/t/U) -> %\n", "i32\n    t is ref or uniq\n    return limit<t/U>(.None, z, a)@follow", "ref{a and z}/i32\n    t is ref or uniq\n    return limit<t/U>(.None, z, a)", "UnprovenOriginRelation_Kd: return limit")]
    [InlineData("member", "struct Shelf<s/T>\n    s is ref or uniq\n    public let entry: s/T\n    public init(entry: s/T) => self.entry = entry@move\n    public func limit {origin p} (self: ref/Self, w: Option<Hold<(ref{p}/i32, s/T)>{y}>, z: ref{p}/i32, y: ref/i32) -> ref{y}/i32 => y\nfunc keep {origin b} (k: ref/Shelf<ref{b}/i32>, z: ref/i32, a: ref/i32, named: ref{b}/i32) -> ref{%}/i32 => k.limit(.None, z, a)\n", "a and z and b", "a and z|a and b", "UnprovenOriginRelation_Kd: func keep")]
    [InlineData("enum", "enum Slot<U> {origin o}\n    one(ref{o}/U)\n    none\nfunc limit<s/T> {origin p} (w: Option<Slot<(ref{p}/i32, s/T)>{y}>, z: ref{p}/i32, y: ref/i32) -> ref{y}/i32\n    s is ref or uniq\n    return y\nfunc keep(z: ref/i32, a: ref/i32, k: ref/i32) -> ref{%}/i32 => limit<ref{k}/i32>(.None, z, a)\n", "a and z and k", "a and z|a and k", "UnprovenOriginRelation_Kd: func keep")]
    [InlineData("two pairs", "func limit<s/T, t/U> {origin p} (w: Option<Hold<(ref{p}/i32, s/T, t/U)>{y}>, z: ref{p}/i32, y: ref/i32) -> ref{y}/i32\n    s is ref or uniq\n    t is ref or uniq\n    return y\nfunc keep(z: ref/i32, a: ref/i32, k: ref/i32, l: ref/i32) -> ref{%}/i32 => limit<ref{k}/i32, ref{l}/i32>(.None, z, a)\n", "a and z and k and l", "a and z and k|a and k and l", "UnprovenOriginRelation_Kd: func keep")]
    [InlineData("formation of two operands", "struct Two<U> {origin p, origin o}\n    public let held: Option<Hold<(ref{p}/i32, U)>{o}>\n    public init(held: Option<Hold<(ref{p}/i32, U)>{o}>) => self.held = held@move\nfunc limit<s/T>(w: Option<Two<(ref{x}/i32, s/T)>{p: z, o: y}>, x: ref/i32, z: ref/i32, y: ref/i32) -> ref{y}/i32\n    s is ref or uniq\n    return y\nfunc keep(x: ref/i32, z: ref/i32, a: ref/i32, k: ref/i32) -> ref{%}/i32 => limit<ref{k}/i32>(.None, x, z, a)\n", "a and z and x and k", "a and z and k|a and x and k|a and z and x", "UnprovenOriginRelation_Kd: func keep")]
    [InlineData("result", "func empty<s/T>(z: ref/i32, y: ref/i32) -> Option<Hold<(ref{z}/i32, s/T)>{y}>\n    s is ref or uniq\n    return .None\nfunc keep(z: ref/i32, a: ref/i32, k: ref/i32) -> i32\n    let none: Option<Hold<(ref{z}/i32, ref{k}/i32)>{%}> = empty<ref{k}/i32>(z, a)\n    return 0\n", "a and z and k", "a", "UnprovenOriginRelation_Kd: let none")]
    [InlineData("recursion", "func again<s/T> {origin p} (n: i32, w: Option<Hold<(ref{p}/i32, s/T)>{y}>, z: ref{p}/i32, x: ref/i32, y: ref/i32) -> ref{y}/i32\n    s is ref or uniq\n    if n == 0 => return y\n    let r: ref{%}/i32 = again<ref{p}/i32>(n - 1, .None, x, x, y)\n    return y\n", "y and x", "y and p", "UnprovenOriginRelation_Kd: let r")]
    [InlineData("construction in its own body", "struct Look<s/T> {origin p, origin y}\n    s is ref or uniq\n    public let mark: ref{y}/i32\n    public let kept: Option<(ref{p}/i32, s/T)>\n    public init(tag: ref{p}/i32, mark: ref{y}/i32, held: Option<Hold<(ref{p}/i32, s/T)>{y}>)\n        self.mark = mark\n        self.kept = .None\n    public func again(self: ref/Self, tag: ref/i32, mark: ref/i32) -> ref{%}/i32\n        let w = Look<ref{p}/i32>.init(tag, mark, .None)\n        return w.mark\n", "mark and tag and p", "mark and tag|mark and p", "UnprovenOriginRelation_Kd: return w.mark")]
    [InlineData("conformance", "contract Limits\n    func limit<s/T> {origin q} (self: ref/Self, w: Option<Hold<(ref/i32, s/T)>{q}>, z: ref/i32, y: ref/i32, named: Option<ref{q}/i32>) -> ref{%}/i32\n        s is ref or uniq\nstruct Least\n    Self is Limits\n    public init() => ()\n    public func limit<s/T>(self: ref/Self, w: Option<Hold<(ref{z}/i32, s/T)>{y}>, z: ref/i32, y: ref/i32, named: Option<ref/i32>) -> ref{y}/i32\n        s is ref or uniq\n        return y\n", "y and q and z", "y and q|y and z", "IncompatibleContractImplementation_Kd: Self is Limits")]
    [InlineData("argument", "struct Shelf<s/T>\n    s is ref or uniq\n    public let entry: s/T\n    public init(entry: s/T) => self.entry = entry@move\n    public func limit {origin p} (self: ref/Self, w: Hold<(ref{p}/i32, s/T)>{y}, z: ref{p}/i32, y: ref/i32) -> ref{y}/i32 => y\nfunc keep {origin b, origin c} (k: ref/Shelf<ref{b}/i32>, w: Hold<(ref{c}/i32, ref{b}/i32)>, z: ref{c}/i32, a: ref/i32) -> ref{%}/i32\n    let r = k.limit(w@move, z, a)\n    return r\n", "a and w.o", "a and c", "UnprovenOriginRelation_Kd: return r")]
    public void EachOperandOfACalleesLongerEndBoundsTheCall(string form, string program, string holds, string fails, string record)
    {
        const string hold = "struct Hold<U> {origin o}\n    public let first: ref{o}/U\n    public init(first: ref{o}/U) => self.first = first\n";
        var at = record.IndexOf(' ') + 1;
        foreach (var limit in (string[])[holds, .. fails.Split('|')])
        {
            var pairs = (hold + program + Main).Replace("%", limit, StringComparison.Ordinal);
            foreach (var text in (string[])[pairs, Plain(pairs)])
            {
                var line = text.Split('\n').Last(x => x.Contains(record[at..], StringComparison.Ordinal)).Trim();
                CompilationTestHelper.AssertRecordsAtLines($"{form}, {limit}", text, limit == holds ? string.Empty : record[..at] + line);
            }
        }
    }

    // SPEC 15.4.1, 8.1.2 (PLAN G4060, G2396): an Origin of a result is the meet of `a`'s Origin and of a named Origin of the pair's layer. As a shorter end it
    // stays the callee's, and the solve takes no bound from it: `mixed`. As a longer end it is its operands, each a bound (SPEC 15.3.6): `layer` and `clause`.
    [Theory]
    [InlineData("mixed", "func find<s/T> {origin vOrigin, origin x} (a: ref/i32, v: s{vOrigin}/T) -> Option<ref{a and vOrigin}/ref{x}/i32>\n    s is ref or uniq\n    return .None\nfunc keep(p: ref/i32, q: ref/i32) -> i32\n    let r = find(p, q)\n    return 0\n", "")]
    [InlineData("mixed-i", "func find<s/T> {origin vOrigin, origin x} (a: ref/i32, v: s{vOrigin}/T) -> Option<ref{a and vOrigin}/ref{x}/i32>\n    s is ref or uniq\n    return .None\nfunc keep(p: ref/i32) -> i32\n    var best: Option<ref/ref/i32> = .None\n    do\n        let c: i32 = 2\n        best = find(p, c@ref)\n    match best\n        .Some(let r) => return r@follow@follow\n        .None => return 0\n", "ComparisonLoanConflict_Kd: let c: i32 = 2")]
    [InlineData("layer", "func none<s/T> {origin vOrigin, origin y} (a: ref/i32, v: s{vOrigin}/T, n: Option<ref{y}/i32>) -> (Option<ref{y}/i32>, Option<ref{y}/ref{a and vOrigin}/i32>)\n    s is ref or uniq\n    return (n@move, .None)\nfunc keep(q: ref/i32, p: ref/i32, n: ref/i32) -> Option<ref{n and q and p}/i32>\n    let some: Option<ref{n}/i32> = .Some(n)\n    return none(p, q, some@move).0\n", "")]
    [InlineData("layer-i", "func none<s/T> {origin vOrigin, origin y} (a: ref/i32, v: s{vOrigin}/T, n: Option<ref{y}/i32>) -> (Option<ref{y}/i32>, Option<ref{y}/ref{a and vOrigin}/i32>)\n    s is ref or uniq\n    return (n@move, .None)\nfunc keep(q: ref/i32, p: ref/i32, n: ref/i32) -> Option<ref{n and q}/i32>\n    let some: Option<ref{n}/i32> = .Some(n)\n    return none(p, q, some@move).0\n", "UnprovenOriginRelation_Kd: return none(p, q, some@move).0")]
    [InlineData("layer-i", "func none<s/T> {origin vOrigin, origin y} (a: ref/i32, v: s{vOrigin}/T, n: Option<ref{y}/i32>) -> (Option<ref{y}/i32>, Option<ref{y}/ref{a and vOrigin}/i32>)\n    s is ref or uniq\n    return (n@move, .None)\nfunc keep(q: ref/i32, p: ref/i32, n: ref/i32) -> Option<ref{n and p}/i32>\n    let some: Option<ref{n}/i32> = .Some(n)\n    return none(p, q, some@move).0\n", "UnprovenOriginRelation_Kd: return none(p, q, some@move).0")]
    [InlineData("clause", "struct Ends {origin a, origin b}\n    a outlives b\n    public let first: ref{a}/i32\n    public let last: ref{b}/i32\n    public init(first: ref{a}/i32, last: ref{b}/i32)\n        self.first = first\n        self.last = last\nfunc none<s/T> {origin vOrigin, origin y} (a: ref/i32, v: s{vOrigin}/T, n: Option<ref{y}/i32>) -> (Option<ref{y}/i32>, Option<Ends{a: a and vOrigin, b: y}>)\n    s is ref or uniq\n    return (n@move, .None)\nfunc keep(q: ref/i32, p: ref/i32, n: ref/i32) -> Option<ref{n and q and p}/i32>\n    let some: Option<ref{n}/i32> = .Some(n)\n    return none(p, q, some@move).0\n", "")]
    [InlineData("clause-i", "struct Ends {origin a, origin b}\n    a outlives b\n    public let first: ref{a}/i32\n    public let last: ref{b}/i32\n    public init(first: ref{a}/i32, last: ref{b}/i32)\n        self.first = first\n        self.last = last\nfunc none<s/T> {origin vOrigin, origin y} (a: ref/i32, v: s{vOrigin}/T, n: Option<ref{y}/i32>) -> (Option<ref{y}/i32>, Option<Ends{a: a and vOrigin, b: y}>)\n    s is ref or uniq\n    return (n@move, .None)\nfunc keep(q: ref/i32, p: ref/i32, n: ref/i32) -> Option<ref{n and q}/i32>\n    let some: Option<ref{n}/i32> = .Some(n)\n    return none(p, q, some@move).0\n", "UnprovenOriginRelation_Kd: return none(p, q, some@move).0")]
    [InlineData("clause-i", "struct Ends {origin a, origin b}\n    a outlives b\n    public let first: ref{a}/i32\n    public let last: ref{b}/i32\n    public init(first: ref{a}/i32, last: ref{b}/i32)\n        self.first = first\n        self.last = last\nfunc none<s/T> {origin vOrigin, origin y} (a: ref/i32, v: s{vOrigin}/T, n: Option<ref{y}/i32>) -> (Option<ref{y}/i32>, Option<Ends{a: a and vOrigin, b: y}>)\n    s is ref or uniq\n    return (n@move, .None)\nfunc keep(q: ref/i32, p: ref/i32, n: ref/i32) -> Option<ref{n and p}/i32>\n    let some: Option<ref{n}/i32> = .Some(n)\n    return none(p, q, some@move).0\n", "UnprovenOriginRelation_Kd: return none(p, q, some@move).0")]
    public void AnEndThatAPairsOriginSharesIsTheCallees(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + Main, records);

    // `text` over a Type parameter in place of each pair `s/T`, `t/U`.
    private static string Plain(string text)
        => string.Join('\n', text.Split('\n').Where(static x => !x.TrimStart().StartsWith("s is ", StringComparison.Ordinal) && !x.TrimStart().StartsWith("t is ", StringComparison.Ordinal)))
            .Replace("s/T", "T", StringComparison.Ordinal).Replace("t/U", "U", StringComparison.Ordinal);
}
