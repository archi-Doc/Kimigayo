// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.RegularExpressions;
using Xunit;

namespace XunitTest;

// SPEC 15.4.2, 15.4.4, 6.6 (the owner's O-1106 no. 5; PLAN G2976, G4189): a local without an initializer infers the Origins that its annotation leaves
// out, and "the assignments that initialize it count as its initializer".
public partial class LocalRegionInferenceTest
{
    private const string GivenTypes = "struct View {origin x}\n    Self is Copy\n    public let at: ref{x}/i32\n    public init(at: ref{x}/i32) => self.at = at\n" +
        "struct Join {origin l, origin r}\n    Self is Copy\n    public let at: ref{l}/i32\n    public let by: ref{r}/i32\n    public init(at: ref{l}/i32, by: ref{r}/i32)\n        self.at = at\n        self.by = by\n" +
        "struct Same {origin l, origin r}\n    l outlives r\n    r outlives l\n    public let at: ref{l}/i32\n    public let by: ref{r}/i32\n    public init(at: ref{l}/i32, by: ref{r}/i32)\n        self.at = at\n        self.by = by\n" +
        "struct Take {origin x}\n    public let on: (ref{x}/i32) -> i32\n    public init(on: (ref{x}/i32) -> i32) => self.on = on@move\nfunc wrap {origin p} (on: (ref{p}/i32) -> i32) -> Take{p} => Take.init(on@move)\n" +
        "func both {origin p} (at: ref{p}/i32, by: ref{p}/i32) -> ref{p}/i32 => at\nfunc held {origin p} (x: Option<ref{p}/i32>, y: ref{p}/i32) -> Take{p} => $abort(\"no\")\n";

    private const string GivenMain = "public func main() => ()\n";

    // One verdict and one set of records for the two forms of a local: each row states the initialized one alone, and `let*` or `var*` marks a local that the
    // other form gives its value in the next statement, where a record at the declaration then stands. The groups: one value and two, in each shape of Type;
    // an Origin that the annotation declares or a clause fixes; a call over a contravariant slot, whose result takes no bound from it (take-, 15.3.6), and a
    // chain of two locals; a nested body inside the value and one that captures the local; a use that is judged on the value and never widens it (later-);
    // the Loans; a value that failed (23.1.2: one cause, one record).
    [Theory]
    [InlineData("one-v", "func f(a: ref/i32) -> ref{a}/i32\n    let* v: ref/i32 = a\n    return v\n", "")]
    [InlineData("two-v", "func f(c: bool, a: ref/i32, b: ref/i32) -> ref{a and b}/i32\n    let* v: ref/i32 = if c => a else => b\n    return v\n", "")]
    [InlineData("two-i", "func f(c: bool, a: ref/i32, b: ref/i32) -> ref{a}/i32\n    let* v: ref/i32 = if c => a else => b\n    return v\n", "UnprovenOriginRelation_Kd: return v")]
    [InlineData("option-v", "func f(a: ref/i32) -> Option<ref{a}/i32>\n    let* v: Option<ref/i32> = .Some(a)\n    return v\n", "")]
    [InlineData("view-v", "func f(a: ref/i32) -> View{a}\n    let* v: View = View.init(a)\n    return v\n", "")]
    [InlineData("view-i", "func f(a: ref/i32, b: ref/i32) -> View{a}\n    let* v: View = View.init(b)\n    return v\n", "UnprovenOriginRelation_Kd: return v")]
    [InlineData("join-v", "func f(a: ref/i32, b: ref/i32) -> Join{l: a, r: b}\n    let* v: Join = Join.init(a, b)\n    return v\n", "")]
    [InlineData("join-i", "func f(a: ref/i32, b: ref/i32) -> Join{l: a, r: a}\n    let* v: Join = Join.init(a, b)\n    return v\n", "UnprovenOriginRelation_Kd: return v")]
    [InlineData("part-i", "func f(a: ref/i32, b: ref/i32) -> ref{b}/i32\n    let* v: Join{l: a} = Join.init(b, b)\n    return v.by\n", "UnprovenOriginRelation_Kd: *")]
    [InlineData("tuple-v", "func f(a: ref/i32, b: ref/i32) -> ref{b}/i32\n    let* v: (ref/i32, ref/i32) = (a, b)\n    return v.1\n", "")]
    [InlineData("array-i", "func f(a: ref/i32, b: ref/i32) -> ref{b}/i32\n    let* v: [2 of ref/i32] = [a, b]\n    return v[1]\n", "UnprovenOriginRelation_Kd: return v[1]")]
    [InlineData("named-v", "func f(a: ref/i32) -> ref{a}/i32\n    let* v: ref{origin j}/i32 = a\n    let w: ref{j}/i32 = v\n    return w\n", "")]
    [InlineData("named-i", "func f(a: ref/i32, b: ref/i32) -> i32\n    let* v: ref{origin j}/i32 = a\n    let w: ref{j}/i32 = b\n    return 0\n", "UnprovenOriginRelation_Kd: let w: ref{j}/i32 = b")]
    [InlineData("same-v", "func f(a: ref/i32) -> ref{a}/i32\n    let* v: Same{l: a} = Same.init(a, a)\n    return v.by\n", "")]
    [InlineData("same-i", "func f(a: ref/i32, b: ref/i32) -> ref{a}/i32\n    let* v: Same = Same.init(a, b)\n    return v.by\n", "UnprovenOriginRelation_Kd: return v.by")]
    [InlineData("take-v", "func f(a: ref/i32) -> i32\n    let* t: Take = wrap(func [] (n: ref{a}/i32) -> i32 => 1)\n    return t.on(a)\n", "")]
    [InlineData("take-i", "func f(a: ref/i32, b: ref/i32) -> i32\n    let* t: Take = wrap(func [] (n: ref{a}/i32) -> i32 => 1)\n    return t.on(b)\n", "UnprovenOriginRelation_Kd: return t.on(b)")]
    [InlineData("take-held-i", "func f(a: ref/i32, m: ref/i32, n: ref/i32) -> i32\n    let* t: Take{origin q} = held(.Some(a), m)\n    return t.on(n)\n", "UnprovenOriginRelation_Kd: return t.on(n)")]
    [InlineData("chain-v", "func f(a: ref/i32, b: ref/i32) -> ref{a and b}/i32\n    let* v: ref/i32 = both(a, a)\n    let* w: ref/i32 = both(v, b)\n    return w\n", "")]
    [InlineData("chain-i", "func f(a: ref/i32, b: ref/i32) -> ref{b}/i32\n    let* v: ref/i32 = both(a, a)\n    let* w: ref/i32 = both(v, b)\n    return w\n", "UnprovenOriginRelation_Kd: return w")]
    [InlineData("inside-v", "func f(a: ref/i32) -> ref{a}/i32\n    let* v: ref/i32 = (func [a] () => a)()\n    return v\n", "")]
    [InlineData("inside-i", "func f(a: ref/i32, b: ref/i32) -> ref{b}/i32\n    let* v: ref/i32 = (func [a] () => a)()\n    return v\n", "UnprovenOriginRelation_Kd: return v")]
    [InlineData("capture-v", "func f(a: ref/i32) -> ref{a}/i32\n    let* v: ref/i32 = a\n    let k = func [v] () -> ref{a}/i32 => v\n    return k()\n", "")]
    [InlineData("capture-i", "func f(c: bool, a: ref/i32, b: ref/i32) -> ref{a}/i32\n    let* v: ref/i32 = if c => a else => b\n    let k = func [v] () -> ref{a}/i32 => v\n    return k()\n", "UnprovenOriginRelation_Kd: let k = func [v] () -> ref{a}/i32 => v")]
    [InlineData("later-i", "func f(a: ref/i32, b: ref/i32) -> i32\n    let* v: ref/i32 = a\n    let w: Option<ref{v}/i32> = .Some(b)\n    return 0\n", "UnprovenOriginRelation_Kd: let w: Option<ref{v}/i32> = .Some(b)")]
    [InlineData("loan-v", "func f() -> i32\n    var n: i32 = 1\n    let* v: ref/i32 = n@ref\n    let r = v@follow\n    n = 2\n    return r\n", "")]
    [InlineData("loan-i", "func f() -> i32\n    var n: i32 = 1\n    let* v: ref/i32 = n@ref\n    n = 2\n    return v@follow\n", "ComparisonLoanConflict_Kd: n = 2")]
    [InlineData("failed-i", "func f(a: ref/i32) -> ref{a}/i32\n    let* v: ref/i32 = nosuch(a)\n    let k = func [v] () -> ref{a}/i32 => v\n    return k()\n", "UnresolvedBinding_Kd: *")]
    [InlineData("failed-take-i", "func f(a: ref/i32) -> i32\n    let* t: Take = wrap(nosuch)\n    let k = func [t@move] (n: ref{a}/i32) -> i32 => t.on(n)\n    return k(a)\n", "UnresolvedBinding_Kd: *")]
    [InlineData("var-v", "func f(a: ref/i32) -> ref{a}/i32\n    var* v: ref/i32 = a\n    return v\n", "")]
    [InlineData("var-i", "func f(a: ref/i32, b: ref/i32) -> ref{a}/i32\n    var* v: ref/i32 = b\n    return v\n", "UnprovenOriginRelation_Kd: return v")]
    public void AGivenLocalIsJudgedAsAnInitializedOne(string form, string program, string records)
    {
        var (at, given) = (string.Empty, string.Empty);
        var initialized = MarkedLocal().Replace(program, x => at = $"{x.Groups["kind"].Value} {x.Groups["name"].Value}: {x.Groups["type"].Value} = {x.Groups["value"].Value}");
        var later = MarkedLocal().Replace(program, x => $"{x.Groups["kind"].Value} {x.Groups["name"].Value}: {x.Groups["type"].Value}\n    {given = $"{x.Groups["name"].Value} = {x.Groups["value"].Value}"}");
        CompilationTestHelper.AssertRecordsAtLines(form, GivenTypes + initialized + GivenMain, records.Replace("*", at, StringComparison.Ordinal));
        CompilationTestHelper.AssertRecordsAtLines(form + ", given later", GivenTypes + later + GivenMain, records.Replace("*", given, StringComparison.Ordinal));
    }

    // What the initialized form cannot say: SPEC 15.4.4's two examples and 6.6's; a `match`, a loop's body and a nested block; a use before an assignment, whose
    // bound counts (before-); two declarations against their order, which decides nothing (order-); a `var`, whose region takes each relation of the body;
    // a local that is never given, whose slot has no candidate (15.3.6); one given on one path, read before it is given, or given twice; one failed value of
    // two, on which a relation rests unless the other value fails it whatever the failed one is (23.1.2), and a callback that reads a local given such a value.
    [Theory]
    [InlineData("either-v", "func either(first: bool, a: ref/i32, b: ref/i32) -> ref{a and b}/i32\n    let chosen: ref/i32\n    if first\n        chosen = a\n    else\n        chosen = b\n    return chosen\n", "")]
    [InlineData("either-near-i", "func eitherNear(first: bool, a: ref/i32) -> ref{a}/i32\n    let near: i32 = 3\n    let chosen: ref/i32\n    if first\n        chosen = a\n    else\n        chosen = near@ref\n    return chosen\n", "UnsatisfiedOriginRelation_Kd: return chosen")]
    [InlineData("limit-v", "func f() -> i32\n    let limit: i32 = 3\n    let r: ref/i32\n    r = limit@ref\n    return r@follow\n", "")]
    [InlineData("match-v", "func f(c: bool, a: ref/i32, b: ref/i32) -> View{a and b}\n    let v: View\n    match c\n        true => v = View.init(a)\n        false => v = View.init(b)\n    return v\n", "")]
    [InlineData("loop-v", "func f(xs: ref/[3 of i32]) -> i32\n    var sum = 0\n    for i in 0..3\n        let k: i32 = 9\n        let v: ref/i32\n        if i == 1\n            v = k@ref\n        else\n            v = xs[i]@ref\n        sum += v@follow\n    return sum\n", "")]
    [InlineData("inner-i", "func f() -> i32\n    let v: ref/i32\n    do\n        let n: i32 = 1\n        v = n@ref\n    return v@follow\n", "ComparisonLoanConflict_Kd: let n: i32 = 1")]
    [InlineData("before-v", "func f(a: ref/i32) -> i32\n    let v: ref/i32\n    let w: Option<ref{v}/i32> = .Some(a)\n    v = a\n    return 0\n", "")]
    [InlineData("before-i", "func f(a: ref/i32, b: ref/i32) -> i32\n    let v: ref/i32\n    let w: Option<ref{v}/i32> = .Some(b)\n    v = a\n    return 0\n", "UnprovenOriginRelation_Kd: let w: Option<ref{v}/i32> = .Some(b)")]
    [InlineData("order-i", "func f(a: ref/i32, b: ref/i32) -> ref{b}/i32\n    let w: ref/i32\n    let v: ref/i32\n    v = both(a, a)\n    w = both(v, b)\n    return w\n", "UnprovenOriginRelation_Kd: return w")]
    [InlineData("var-v", "func f(a: ref/i32, b: ref/i32) -> ref{a and b}/i32\n    var v: ref/i32\n    v = a\n    v = b\n    return v\n", "")]
    [InlineData("var-i", "func f(a: ref/i32, b: ref/i32) -> ref{b}/i32\n    var v: ref/i32\n    v = a\n    v = b\n    return v\n", "UnprovenOriginRelation_Kd: return v")]
    [InlineData("stored-i", "struct Fill<V>\n    public init() => ()\n    public func empty<F is Callable<(uniq/Option<V>) -> ()>>(self: Self, set: F) -> Option<V>\n        var out: Option<V> = .None\n        set(out@uniq)\n        return out@move\nfunc filled(a: ref/i32, b: ref/i32) -> Option<ref{b}/i32>\n    var got: Option<ref{origin g}/i32>\n    got = Fill<ref{g}/i32>.init().empty(func [a] (out) => out@follow = .Some(a))\n    return got\n", "UnprovenOriginRelation_Kd: got = Fill<ref{g}/i32>.init().empty(func [a] (out) => out@follow = .Some(a))")]
    [InlineData("never-v", "func f() -> i32\n    let v: ref/i32\n    var w: Option<View>\n    return 0\n", "")]
    [InlineData("half-i", "func f(c: bool, a: ref/i32) -> i32\n    let v: ref/i32\n    if c\n        v = a\n    return v@follow\n", "UninitializedPlace_Kd: return v@follow")]
    [InlineData("early-i", "func f(a: ref/i32) -> i32\n    let v: ref/i32\n    let n = v@follow\n    v = a\n    return n\n", "UninitializedPlace_Kd: let n = v@follow")]
    [InlineData("twice-i", "func f(a: ref/i32, b: ref/i32) -> i32\n    let v: ref/i32\n    v = a\n    v = b\n    return 0\n", "ReassignedLet_Kd: v = b")]
    [InlineData("failed-one-i", "func f(c: bool, a: ref/i32, b: ref/i32) -> i32\n    let v: ref/i32\n    if c\n        v = b\n    else\n        v = nosuch(a)\n    let w: Option<ref{v}/i32> = .Some(a)\n    return 0\n", "UnresolvedBinding_Kd: v = nosuch(a)")]
    [InlineData("failed-other-i", "func f(c: bool, a: ref/i32, b: ref/i32) -> ref{a}/i32\n    let v: ref/i32\n    if c\n        v = b\n    else\n        v = nosuch(a)\n    return v\n", "UnresolvedBinding_Kd: v = nosuch(a) | UnprovenOriginRelation_Kd: return v")]
    [InlineData("failed-call-i", "func each<F>(n: i32, on: uniq/F)\n    F is Callable<uniq, (i32) -> ()>\n    for i in 0..n => on(i)\nfunc f {origin k} (a: ref/i32, list: uniq/Array<ref{k}/i32>)\n    a outlives k\n    let v: ref/i32\n    v = nosuch\n    var add = func [v, list@move] (i: i32) => list.append(v)\n    each(3, add@uniq)\n", "UnresolvedBinding_Kd: v = nosuch")]
    public void AnAssignmentInitializesALocalWhereverItStands(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, GivenTypes + program + GivenMain, records);

    // SPEC 15.6.1, 15.2.3: a written Type over a projection that names the local's Origin is judged on the value that the assignments give it, wherever the Type stands: behind the last local
    // and before another (later-), in a callback, whose body reads the Origin as fixed (inner-), with a callback's local between (between-), inside the assignment (inside-), and where the
    // declaration failed (failed-). A premise over the whole projection proves it where its parts do not (whole-).
    [Theory]
    [InlineData("last-v", "K and Owned", "", "a", "return none<ref{b}/P.(K).X{k}>(a)", "")]
    [InlineData("last-i", "K and Owned", "", "near@ref", "return none<ref{b}/P.(K).X{k}>(a)", "UnsatisfiedOriginRelation_Kd: return none<ref{b}/P.(K).X{k}>(a)")]
    [InlineData("later-i", "K and Owned", "", "near@ref", "let r = none<ref{b}/P.(K).X{k}>(a)\n    return r", "UnsatisfiedOriginRelation_Kd: let r = none<ref{b}/P.(K).X{k}>(a)")]
    [InlineData("part-i", "K", "", "a", "return none<ref{b}/P.(K).X{k}>(a)", "UnprovenOriginRelation_Kd: return none<ref{b}/P.(K).X{k}>(a)")]
    [InlineData("whole-v", "K", ", h: Option<ref{b}/P.(K).X{b}>", "a", "return none<ref{b}/P.(K).X{k}>(a)", "")]
    [InlineData("whole-later-v", "K", ", h: Option<ref{b}/P.(K).X{b}>", "a", "let r = none<ref{b}/P.(K).X{k}>(a)\n    return r", "")]
    [InlineData("whole-i", "K", ", h: Option<ref{q}/P.(K).X{q}>", "a", "return none<ref{b}/P.(K).X{k}>(a)", "UnprovenOriginRelation_Kd: return none<ref{b}/P.(K).X{k}>(a)")]
    [InlineData("inner-v", "K and Owned", "", "c", "return (func [a] () -> ref{b}/i32 => none<ref{b}/P.(K).X{k}>(a))()", "")]
    [InlineData("inner-i", "K and Owned", "", "near@ref", "return (func [a] () -> ref{b}/i32 => none<ref{b}/P.(K).X{k}>(a))()", "UnprovenOriginRelation_Kd: return (func [a] () -> ref{b}/i32 => none<ref{b}/P.(K).X{k}>(a))()")]
    [InlineData("inner-whole-v", "K", ", h: Option<ref{b}/P.(K).X{b}>", "a", "return (func [a] () -> ref{b}/i32 => none<ref{b}/P.(K).X{k}>(a))()", "")]
    [InlineData("between-v", "K and Owned", "", "c", "return first(none<ref{b}/P.(K).X{k}>(a), (func [a] () -> ref{b}/i32\n        let r = a\n        return r\n    )())", "")]
    [InlineData("between-i", "K and Owned", "", "near@ref", "return first(none<ref{b}/P.(K).X{k}>(a), (func [a] () -> ref{b}/i32\n        let r = a\n        return r\n    )())", "UnsatisfiedOriginRelation_Kd: return first(none<ref{b}/P.(K).X{k}>(a), (func [a] () -> ref{b}/i32")]
    [InlineData("failed-i", "K", "", "\"3\"", "return none<ref{b}/P.(K).X{k}>(a)", "TypeMismatch_Kd: * | UnprovenOriginRelation_Kd: return none<ref{b}/P.(K).X{k}>(a)")]
    public void AProjectionOverAGivenLocalsOriginIsJudgedOnItsValue(string form, string premises, string input, string value, string rest, string records)
    {
        var head = "contract K\n    associate X{origin step}\nfunc none<T>(a: ref/i32) -> ref{a}/i32 => a\nfunc first {origin c} (x: ref{c}/i32, y: ref{c}/i32) -> ref{c}/i32 => x\n" +
            $"func f<P is {premises}> {{origin b{(input.Contains("{q}", StringComparison.Ordinal) ? ", origin q" : string.Empty)}}} (a: ref{{b}}/i32, c: ref{{b}}/i32{input}) -> ref{{b}}/i32\n    let near: i32 = 3\n";
        CompilationTestHelper.AssertRecordsAtLines(form, $"{head}    let v: ref{{origin k}}/i32 = {value}\n    {rest}\n{GivenMain}", records.Replace("*", $"let v: ref{{origin k}}/i32 = {value}", StringComparison.Ordinal));
        CompilationTestHelper.AssertRecordsAtLines(form + ", given later", $"{head}    let v: ref{{origin k}}/i32\n    v = {value}\n    {rest}\n{GivenMain}", records.Replace("*", $"v = {value}", StringComparison.Ordinal));
    }

    // The same where only an assignment can write the Type (inside-: an initializer names no Origin of its own local, 15.3.4) or give two values (ways-).
    [Theory]
    [InlineData("inside-v", "K and Owned", "v = none<ref{k}/P.(K).X{k}>(a)\n    return v", "")]
    [InlineData("inside-i", "K", "v = none<ref{k}/P.(K).X{k}>(a)\n    return v", "UnprovenOriginRelation_Kd: v = none<ref{k}/P.(K).X{k}>(a)")]
    [InlineData("inside-near-i", "K and Owned", "v = none<ref{b}/P.(K).X{k}>(near@ref)\n    return a", "UnsatisfiedOriginRelation_Kd: v = none<ref{b}/P.(K).X{k}>(near@ref)")]
    [InlineData("ways-i", "K and Owned", "if way\n        v = a\n    else\n        v = near@ref\n    return none<ref{b}/P.(K).X{k}>(a)", "UnsatisfiedOriginRelation_Kd: return none<ref{b}/P.(K).X{k}>(a)")]
    public void AProjectionInsideTheAssignmentIsJudgedToo(string form, string premises, string rest, string records)
    {
        var head = "contract K\n    associate X{origin step}\nfunc none<T>(a: ref/i32) -> ref{a}/i32 => a\n" +
            $"func f<P is {premises}> {{origin b}} (way: bool, a: ref{{b}}/i32, c: ref{{b}}/i32) -> ref{{b}}/i32\n    let near: i32 = 3\n    let v: ref{{origin k}}/i32\n";
        CompilationTestHelper.AssertRecordsAtLines(form, $"{head}    {rest}\n{GivenMain}", records);
    }

    // And in the two bodies that are no function's own: a default value's and a getter's form what waits in them at their own ends.
    [Fact]
    public void AProjectionInADefaultValueAndInAGetterIsJudgedToo()
    {
        const string Source = $$"""
            contract K
                associate X{origin step}
            func d<P is K and Owned>(x: P, y: i32 = label m: do
                let z: i32 = 1
                let v: ref{origin k}/i32
                v = z@ref
                let one = Option<ref{static}/P.(K).X{k}>.None
                exit to m v@follow
            ) -> i32 => y
            struct S<P is K and Owned>
                public init() => ()
                public computed n: i32
                    get()
                        let z: i32 = 1
                        let v: ref{origin k}/i32
                        v = z@ref
                        _ = Option<ref{static}/P.(K).X{k}>.None
                        return v@follow
            {{GivenMain}}
            """;
        CompilationTestHelper.AssertRecordsAtLines("parts-i", Source, "UnsatisfiedOriginRelation_Kd: let one = Option<ref{static}/P.(K).X{k}>.None | UnsatisfiedOriginRelation_Kd: _ = Option<ref{static}/P.(K).X{k}>.None");
    }

    // The values that the locals keep when they run: of two branches, of a `match`, of a loop's rounds, through a Closure and through a callback's holder.
    [Fact]
    public void AGivenLocalKeepsItsValue()
    {
        const string Source = GivenTypes +
            "func either(first: bool, a: ref/i32, b: ref/i32) -> ref{a and b}/i32\n    let chosen: ref/i32\n    if first\n        chosen = a\n    else\n        chosen = b\n    return chosen\n" +
            "func seen(c: bool, a: ref/i32, b: ref/i32) -> i32\n    let v: Join\n    match c\n        true => v = Join.init(a, b)\n        false => v = Join.init(b, a)\n    let k = func [v] () => v.at@follow * 10 + v.by@follow\n    return k()\n" +
            "func sum(xs: ref/[3 of i32]) -> i32\n    var sum = 0\n    for i in 0..3\n        let k: i32 = 9\n        let v: Option<ref/i32>\n        if i == 1\n            v = .Some(k@ref)\n        else\n            v = .Some(xs[i]@ref)\n        match v\n            .Some(let n) => sum += n@follow\n            .None => ()\n    return sum\n" +
            "func asked(a: ref/i32) -> i32\n    let t: Take\n    t = wrap(func [] (n: ref{a}/i32) -> i32 => n@follow + 1)\n    return t.on(a)\n" +
            "public func main()\n    let x: i32 = 3\n    let y: i32 = 4\n    let xs: [3 of i32] = [1, 2, 5]\n    Console.writeLine(\"\\(either(true, x@ref, y@ref)@follow) \\(either(false, x@ref, y@ref)@follow) \\(seen(true, x@ref, y@ref)) \\(seen(false, x@ref, y@ref)) \\(sum(xs@ref)) \\(asked(x@ref))\")\n";
        ScalarEmissionTest.EmitFixture("GivenLocal", Source, "3 4 34 43 15 4\n");
    }

    [GeneratedRegex(@"(?<kind>let|var)\* (?<name>\w+): (?<type>.+?) = (?<value>.+)", RegexOptions.ExplicitCapture)]
    private static partial Regex MarkedLocal();
}
