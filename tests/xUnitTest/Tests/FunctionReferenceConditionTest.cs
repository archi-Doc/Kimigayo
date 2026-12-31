// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Lsp;
using Xunit;

namespace XunitTest;

public class FunctionReferenceConditionTest(ITestOutputHelper output)
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void ExpectedFunctionTypesKeepTheReferencedConditions(bool block, bool virtualSlot)
    {
        foreach (var type in new[] { "string", "i32" })
        {
            var path = Path.GetFullPath("reference-condition.kimi");
            var source = Program(block, virtualSlot, type);
            var c = MinimalEmissionTest.Analyze(source, path);
            Assert.Equal(type == "i32", c.Binding.Result.IsComplete);
            if (type == "i32")
            {
                ScalarEmissionTest.EmitFixture($"FunctionReferenceCondition{block}{virtualSlot}", source, string.Empty);
                continue;
            }

            c.Binding.ReportDiagnostics();
            c.Diagnostics.AddInput(c.Diagnostics.FindDocument(path)!, c.Kotonoha);
            var result = c.Diagnostics.Finalize();
            var error = Assert.Single(result.Diagnostics);
            Assert.Equal("UnsatisfiedConstraint_Kd", error.Code);
            Assert.Contains(error.Reason!, x => x.Name == "subject" && x.Value == "string");
            Assert.Contains(error.Reason!, x => x.Name == "constraint" && x.Value == "T is Copy");
            Assert.Single(error.Related!, x => x.Role == "constraint");
            var console = new DiagnosticContractTest.DiagnosticConsole();
            new Kimigayo(console).Render(result, string.Empty);
            Assert.Contains("Copy", console.Text, StringComparison.Ordinal);
            output.WriteLine(console.Text);
            var identity = SourceIdentity.FromPath(path);
            foreach (var related in new[] { false, true })
            {
                var shown = Assert.Single(DiagnosticPlacement.Place(new(CheckOutcome.Completed, false, TestPresence.No, result), [identity], identity, related)[identity]);
                Assert.Contains("Copy", shown.Message, StringComparison.Ordinal);
                Assert.Contains("string", shown.Message, StringComparison.Ordinal);
                output.WriteLine(shown.Message);
            }
        }
    }

    // SPEC 10.4 step 3, 8.3: the best fitting reference, here the non-generic one, is selected even when its condition is unknown, and the
    // generic one never takes its place. (SPEC 3.8: the reference fits `((i32) -> i32) -> i32` exactly; `(i32) -> Never` would fit none.)
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnknownConditionsNeverSelectAnotherReference(bool overload)
    {
        var source = "struct Box<T>\n    public func choose(value: (i32) -> i32) -> i32\n        T is Copy\n        return 1\n" +
            (overload ? "    public func choose<U>(value: U) -> i32 => 2\n" : string.Empty) +
            "func use<T>()\n    T is Owned\n    let f: ((i32) -> i32) -> i32 = Box<T>.choose\n()";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete);
        c.Binding.ReportDiagnostics();
        var error = Assert.Single(TestDiagnostics.Of(c));
        Assert.Equal("UnprovenConstraint_Kd", error.Code);
        Assert.Contains("Copy", error.Note, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("func keep<T>(value: T) -> T\n    T is Owned\n    return value@move\nfunc host(p: ref/i32)\n    let h: (ref{p}/i32) -> ref{p}/i32 = keep\n()", "T is Owned", "UnprovenConstraint_Kd")]
    [InlineData("func pair<T>(value: T) -> (T, T)\n    T is Copy\n    return (value, value)\nlet f: (string) -> (string, string) = pair", "T is Copy", "UnsatisfiedConstraint_Kd")]
    // Owned needs a static Origin proof (at a per-call Origin T has no Type to ask it of: GenericFunctionReferenceTest, keep-owned-i and first-owned-i).
    [InlineData("func firstOf<T>(a: T, b: ref/i32) -> T\n    T is Owned\n    return a@move\nfunc host(p: ref/i32)\n    let f: (ref{p}/i32, ref/i32) -> ref{p}/i32 = firstOf\n()", "T is Owned", "UnprovenConstraint_Kd")]
    // A composite clause names the subject its operands share.
    [InlineData("func need<T>(value: T)\n    T is not Copy\n    ()\nlet f: (i32) -> () = need", "T is not Copy", "UnsatisfiedConstraint_Kd")]
    [InlineData("func need<T>(value: T)\n    T is string or bool\n    ()\nlet f = need<i32>", "T is string or bool", "UnsatisfiedConstraint_Kd")]
    [InlineData("func need<T>(value: ref/T)\n    T is Copy or Owned\n    ()\nfunc outer<T>(value: ref/T)\n    _ = need<T>\n()", "T is Copy or Owned", "UnprovenConstraint_Kd")]
    // A reference judged once its body is bound names its clause as one judged at once does, in one record (PLAN G2331): `t` had a value at
    // the reference; `b` had none, and of the two clauses the one that stays unproven is told.
    [InlineData("func need<T>(value: T)\n    T is Owned\n    ()\nfunc id2(x: Option<ref{origin q}/i32>) -> ref{q}/i32 => $abort(\"no\")\nfunc f(p: ref{static}/i32, n: ref/i32)\n    var b = p\n    let t = id2(.Some(b))\n    let r = need<ref{t}/i32>\n    b = n\n()", "T is Owned", "UnprovenConstraint_Kd")]
    [InlineData("func need<T, U>(value: T, other: U)\n    T is Owned\n    U is Copy\n    ()\nfunc f<V>(p: ref{static}/i32, w: V)\n    var b = p\n    let r = need<ref{b}/i32, V>\n    b = p\n()", "U is Copy", "UnprovenConstraint_Kd")]
    public void FailedGenericConditionsKeepTheirConcreteObligation(string source, string clause, string code)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete);
        c.Binding.ReportDiagnostics();
        var error = Assert.Single(TestDiagnostics.Of(c));
        Assert.Equal(code, error.Code);
        Assert.Contains(clause, error.Note, StringComparison.Ordinal);
        Assert.DoesNotContain("per-call", error.Note, StringComparison.Ordinal);
    }

    // SPEC 15.3.7, 15.6.4 step 3, 10.5.3 (PLAN G3740, G457 (R2)): a Constraint that names an Origin which its function's signature quantifies, or a Type
    // that one names, is proven for the Origin that a use chooses: at a signature by the comparison, without one by each call of the value, as a direct
    // call proves it. In the function's own body the Constraint is a premise for that body's Origin alone.
    [Theory]
    // Erased at a common Function Type.
    [InlineData("", "    let v: (ref/A, ref{k}/i32, ref/i32) -> A.(Get).Item = mk<A>\n    return y\n", "")]
    [InlineData("", "    let v: (ref/A, ref/i32, ref/i32) -> A.(Get).Item = mk<A>\n    return y\n", "UnprovenConstraint_Kd@mk<A>")]
    // A named value: one record.
    [InlineData("", "    let f = mk<A>\n    let v: (ref/A, ref/i32, ref/i32) -> A.(Get).Item = f\n    return y\n", "UnprovenConstraint_Kd@f")]
    [InlineData("", "    let f = mk<A>\n    let v: (ref/A, ref{k}/i32, ref/i32) -> A.(Get).Item = f\n    return y\n", "")]
    // An untyped value asks at its call.
    [InlineData("", "    let g = mk<A>\n    let r = g(x, y, z)\n    return y\n", "")]
    // One record, as the direct call's.
    [InlineData("", "    let g = mk<A>\n    return g(x, z, z)\n", "UnprovenConstraint_Kd@g(x, z, z)")]
    [InlineData("", "    return mk<A>(x, z, z)\n", "UnprovenConstraint_Kd@mk<A>(x, z, z)")]
    // At a Callable Constraint.
    [InlineData("func give<F, X>(f: F, x: ref/X, y: ref{origin j}/i32) -> i32\n    X is Get\n    F is Callable<(ref/X, ref{j}/i32, ref/i32) -> X.(Get).Item>\n    return 0\n", "    let n = give(mk<A>, x, y)\n    return y\n", "")]
    [InlineData("func give<F, X>(f: F, x: ref/X, y: ref/i32) -> i32\n    X is Get\n    F is Callable<(ref/X, ref/i32, ref/i32) -> X.(Get).Item>\n    return 0\n", "    let n = give(mk<A>, x, y)\n    return y\n", "UnprovenConstraint_Kd@give(mk<A>, x, y)")]
    // From outside the declaration.
    [InlineData("func at(p: ref{static}/i32)\n    let v: (ref/S, ref{static}/i32, ref/i32) -> ref{static}/i32 = mk<S>\n    ()\n", "    return y\n", "")]
    [InlineData("func at(p: ref{static}/i32)\n    let v: (ref/S, ref/i32, ref/i32) -> ref{static}/i32 = mk<S>\n    ()\n", "    return y\n", "UnprovenConstraint_Kd@mk<S>")]
    // A requirement's own Constraint.
    [InlineData("contract Rq<X>\n    func m(self: ref/Self, y: ref/i32) -> i32\n        X is Conv<ref{y}/i32>\nfunc go<T, X>(t: ref/T, w: ref/X, p: ref{origin e}/i32) -> i32\n    T is Rq<X>\n    X is Conv<ref{e}/i32>\n    let v: (ref/T, ref{e}/i32) -> i32 = T.m\n    return 0\n", "    return y\n", "")]
    [InlineData("contract Rq<X>\n    func m(self: ref/Self, y: ref/i32) -> i32\n        X is Conv<ref{y}/i32>\nfunc go<T, X>(t: ref/T, w: ref/X, p: ref{origin e}/i32) -> i32\n    T is Rq<X>\n    X is Conv<ref{e}/i32>\n    let v: (ref/T, ref/i32) -> i32 = T.m\n    return 0\n", "    return y\n", "UnprovenConstraint_Kd@T.m")]
    [InlineData("contract Rq<X>\n    func m(self: ref/Self, y: ref/i32) -> i32\n        X is Conv<ref{y}/i32>\nfunc go<T, X>(t: ref/T, w: ref/X, p: ref{origin e}/i32, q: ref/i32) -> i32\n    T is Rq<X>\n    X is Conv<ref{e}/i32>\n    let g = T.m\n    return g(t, p)\n", "    return y\n", "")]
    [InlineData("contract Rq<X>\n    func m(self: ref/Self, y: ref/i32) -> i32\n        X is Conv<ref{y}/i32>\nfunc go<T, X>(t: ref/T, w: ref/X, p: ref{origin e}/i32, q: ref/i32) -> i32\n    T is Rq<X>\n    X is Conv<ref{e}/i32>\n    let g = T.m\n    return g(t, q)\n", "    return y\n", "UnprovenConstraint_Kd@g(t, q)")]
    // A Type that the clause names.
    [InlineData("struct Two {origin a, origin b}\n    a outlives b\n    public let v: ref{a}/i32\n    public init(v: ref{a}/i32) => self.v = v\ncontract F2\n    associate V{origin p, origin q}\n        p outlives q\nstruct Fa\n    Self is F2\n    associate V{origin p, origin q} is Two{a: p, b: q}\n    public init() => ()\nfunc wt<K>(h: ref/K, x: ref/i32, y: ref/i32) -> ref{y}/i32\n    K is F2\n    K.(F2).V{x, y} is Two{a: x, b: y}\n    return x\nfunc at<K>(h: ref/K, p: ref{origin e}/i32, q: ref{origin f}/i32) -> i32\n    e outlives f\n    let v: (ref/Fa, ref{e}/i32, ref{f}/i32) -> ref{f}/i32 = wt<Fa>\n    return 0\n", "    return y\n", "")]
    [InlineData("struct Two {origin a, origin b}\n    a outlives b\n    public let v: ref{a}/i32\n    public init(v: ref{a}/i32) => self.v = v\ncontract F2\n    associate V{origin p, origin q}\n        p outlives q\nstruct Fa\n    Self is F2\n    associate V{origin p, origin q} is Two{a: p, b: q}\n    public init() => ()\nfunc wt<K>(h: ref/K, x: ref/i32, y: ref/i32) -> ref{y}/i32\n    K is F2\n    K.(F2).V{x, y} is Two{a: x, b: y}\n    return x\nfunc at<K>(h: ref/K, p: ref{origin e}/i32, q: ref{origin f}/i32) -> i32\n    let v: (ref/Fa, ref{e}/i32, ref{f}/i32) -> ref{f}/i32 = wt<Fa>\n    return 0\n", "    return y\n", "UnprovenOriginContract_Kd@wt<Fa>")]
    // The relation bounds the regions of the call, which may be shorter than its arguments' (15.3.6): it holds with the result unused, and with r used the first argument's lender lasts as long.
    [InlineData("struct Two {origin a, origin b}\n    a outlives b\n    public let v: ref{a}/i32\n    public init(v: ref{a}/i32) => self.v = v\ncontract F2\n    associate V{origin p, origin q}\n        p outlives q\nstruct Fa\n    Self is F2\n    associate V{origin p, origin q} is Two{a: p, b: q}\n    public init() => ()\nfunc wt<K>(h: ref/K, x: ref/i32, y: ref/i32) -> ref{y}/i32\n    K is F2\n    K.(F2).V{x, y} is Two{a: x, b: y}\n    return x\nfunc at<K>(h: ref/K, p: ref{origin e}/i32, q: ref{origin f}/i32) -> i32\n    let g = wt<Fa>\n    let r = g(Fa.init()@ref, p, q)\n    return 0\n", "    return y\n", "")]
    [InlineData("struct Two {origin a, origin b}\n    a outlives b\n    public let v: ref{a}/i32\n    public init(v: ref{a}/i32) => self.v = v\ncontract F2\n    associate V{origin p, origin q}\n        p outlives q\nstruct Fa\n    Self is F2\n    associate V{origin p, origin q} is Two{a: p, b: q}\n    public init() => ()\nfunc wt<K>(h: ref/K, x: ref/i32, y: ref/i32) -> ref{y}/i32\n    K is F2\n    K.(F2).V{x, y} is Two{a: x, b: y}\n    return x\nfunc at<K>(h: ref/K, p: ref{origin e}/i32, q: ref{origin f}/i32) -> i32\n    let g = wt<Fa>\n    var r = q\n    do\n        let near: Array<i32> = [7]\n        r = g(Fa.init()@ref, near[0]@ref, q)\n    return r@follow\n", "    return y\n", "ComparisonLoanConflict_Kd@let near: Array<i32> = [7]")]
    [InlineData("struct Two {origin a, origin b}\n    a outlives b\n    public let v: ref{a}/i32\n    public init(v: ref{a}/i32) => self.v = v\ncontract F2\n    associate V{origin p, origin q}\n        p outlives q\nstruct Fa\n    Self is F2\n    associate V{origin p, origin q} is Two{a: p, b: q}\n    public init() => ()\nfunc wt<K>(h: ref/K, x: ref/i32, y: ref/i32) -> ref{y}/i32\n    K is F2\n    K.(F2).V{x, y} is Two{a: x, b: y}\n    return x\nfunc at<K>(h: ref/K, p: ref{origin e}/i32, q: ref{origin f}/i32) -> i32\n    let g = wt<Fa>\n    let near: Array<i32> = [7]\n    var r = q\n    do\n        r = g(Fa.init()@ref, near[0]@ref, q)\n    return r@follow\n", "    return y\n", "")]
    [InlineData("struct Two {origin a, origin b}\n    a outlives b\n    public let v: ref{a}/i32\n    public init(v: ref{a}/i32) => self.v = v\ncontract F2\n    associate V{origin p, origin q}\n        p outlives q\nstruct Fa\n    Self is F2\n    associate V{origin p, origin q} is Two{a: p, b: q}\n    public init() => ()\nfunc wt<K>(h: ref/K, x: ref/i32, y: ref/i32) -> ref{y}/i32\n    K is F2\n    K.(F2).V{x, y} is Two{a: x, b: y}\n    return x\nfunc at<K>(h: ref/K, p: ref{origin e}/i32, q: ref{origin f}/i32) -> ref{f}/i32\n    let g = wt<Fa>\n    return g(Fa.init()@ref, p, q)\n", "    return y\n", "UnprovenOriginRelation_Kd@g(Fa.init()@ref, p, q)")]
    // A pair's Origin.
    [InlineData("func pk<s/U>(a: s{origin q}/U, u: ref/U, b: ref{q}/i32) -> i32\n    s is owner or ref\n    U is Conv<ref{q}/i32>\n    let v: (s{q}/U, ref/U, ref{q}/i32) -> i32 = pk<s/U>\n    return 0\n", "    return y\n", "")]
    [InlineData("func pk<s/U>(a: s{origin q}/U, u: ref/U, b: ref{q}/i32) -> i32\n    s is owner or ref\n    U is Conv<ref{q}/i32>\n    let v: (s{q}/U, ref/U, ref/i32) -> i32 = pk<s/U>\n    return 0\n", "    return y\n", "UnprovenConstraint_Kd@pk<s/U>")]
    // A region of the body at `owner`: VALID by SPEC 15.3.6, and refused as its direct call is (PLAN G3956).
    [InlineData("func po<s/U, W>(a: s{origin q}/U, w: ref/W) -> i32\n    s is owner or ref\n    W is Conv<ref{q}/i32>\n    let v: (i32, ref/W) -> i32 = po<owner/i32, W>\n    return 0\n", "    return y\n", "UnprovenConstraint_Kd@po<owner/i32, W>")]
    // A refuted clause leaves the selection at the reference.
    [InlineData("func h<T>(t: T, y: ref{origin j}/i32) -> i32\n    T is ref{j}/i32\n    return 1\nfunc h<A, B>(a: A, y: ref/B) -> i32 => 2\nfunc at()\n    let v: (i32, ref/i32) -> i32 = h\n    ()\n", "    return y\n", "")]
    public void AConditionOverACallOriginIsProvenWhereItIsChosen(string declarations, string body, string records)
        => ResultPremiseTest.AssertRecords(
            "contract Get\n    associate Item\nstruct S\n    Self is Get\n    associate Item is ref{static}/i32\n    public init() => ()\ncontract Conv<X>\n    func conv(self: ref/Self, x: X) -> i32\n" +
            declarations + "func mk<A>(x: ref/A, y: ref{origin k}/i32, z: ref/i32) -> A.(Get).Item\n    A is Get\n    A.(Get).Item is ref{k}/i32\n" + body + "public func main() => ()\n",
            records);

    // SPEC 15.3.6 (Contract comparison, No candidate): an Origin that a fit's solve leaves without a candidate is one region of the body, and a chain through it ends at a
    // per-call Origin of the required signature as at a fixed one.
    [Theory]
    // Valid: a relation that a clause or a family states over it bounds the region (15.6.1), at each place where a fit stands.
    [InlineData("func take<K, s/T>(a: s{origin q}/T) -> i32\n    K is Src\n    s is owner or ref\n    K.(Src).V{q} is Copy\n    return 1\nfunc at(x: ref{origin k}/i32, y: ref{static}/i32)\n    let g: (i32) -> i32 = take<Fr, owner/i32>\n    ()\n", "")]
    [InlineData("func f<s/U, K>(a: s{origin q}/U, y: ref{origin b}/i32) -> ref{b}/i32\n    s is owner or ref\n    K is F2\n    K.(F2).V{q, b} is Two{a: q, b: b}\n    return y\nfunc at(x: ref{origin k}/i32, y: ref{static}/i32)\n    let g: (i32, ref{k}/i32) -> ref{k}/i32 = f<owner/i32, Fa>\n    let h: (i32, ref/i32) -> ref/i32 = f<owner/i32, Fa>\n    let u = f<owner/i32, Fa>(1, x)\n    let e = f<owner/i32, Fa>\n    let r = e(1, x)\n", "")]
    [InlineData("func f<K>(c: H{origin t}, b: ref{origin r}/i32, u: K.(F2).V{t, origin q}, w: K.(F2).V{q, r}) -> ref{r}/i32\n    K is F2\n    return c.r\nfunc at(x: ref{origin k}/i32, y: ref{static}/i32)\n    let g: (H{static}, ref/i32, i32, i32) -> ref/i32 = f<Nu>\n    ()\n", "")]
    [InlineData("func f<K>(c: H{origin t}, b: ref{origin r}/i32, u: K.(F2).V{t, origin q}, v: K.(F2).V{q, origin p}, w: K.(F2).V{p, r}) -> ref{r}/i32\n    K is F2\n    return c.r\nfunc ap<A>(g: A)\n    A is Callable<(H{static}, ref/i32, i32, i32, i32) -> ref/i32>\n    ()\nfunc at() => ap(f<Nu>)\n", "")]
    [InlineData("func f<s/U>(a: s{origin q}/U, n: i32) -> i32\n    s is owner or ref\n    q outlives static\n    return n\nfunc at(m: i32) -> i32\n    let g = f<owner/i32>\n    return g(5, m)\n", "")]
    // A chain through the region: k over it, and it over the result's per-call Origin or static; through two; beside a `var`'s region; asked by Callable Constraints and by identities.
    [InlineData("func f<K>(c: H{origin t}, b: ref{origin r}/i32, u: K.(F2).V{t, origin q}, w: K.(F2).V{q, r}) -> ref{r}/i32\n    K is F2\n    return c.r\nfunc at(x: ref{origin k}/i32, y: ref{static}/i32)\n    let g: (H{k}, ref/i32, i32, i32) -> ref/i32 = f<Nu>\n    ()\n", "UnprovenOriginRelation_Kd@f<Nu>")]
    [InlineData("func f<K>(c: H{origin t}, b: ref{origin r}/i32, u: K.(F2).V{t, origin q}, w: K.(F2).V{q, r}) -> ref{r}/i32\n    K is F2\n    return c.r\nfunc at(x: ref{origin k}/i32, y: ref{static}/i32)\n    let g: (H{k}, ref{static}/i32, i32, i32) -> ref{static}/i32 = f<Nu>\n    ()\n", "UnprovenOriginRelation_Kd@f<Nu>")]
    [InlineData("func f<s/U, K>(a: s{origin q}/U, c: H{origin t}, b: ref{origin r}/i32) -> ref{r}/i32\n    s is owner or ref\n    K is F2\n    K.(F2).V{t, q} is Two{a: t, b: q}\n    K.(F2).V{q, r} is Two{a: q, b: r}\n    return c.r\nfunc at(x: ref{origin k}/i32, y: ref{static}/i32)\n    let g: (i32, H{k}, ref/i32) -> ref/i32 = f<owner/i32, Fa>\n    ()\n", "UnprovenOriginRelation_Kd@f<owner/i32, Fa>")]
    [InlineData("func f<K>(c: H{origin t}, b: ref{origin r}/i32, u: K.(F2).V{t, origin q}, v: K.(F2).V{q, origin p}, w: K.(F2).V{p, r}) -> ref{r}/i32\n    K is F2\n    return c.r\nfunc at(x: ref{origin k}/i32, y: ref{static}/i32)\n    let g: (H{k}, ref/i32, i32, i32, i32) -> ref/i32 = f<Nu>\n    ()\n", "UnprovenOriginRelation_Kd@f<Nu>")]
    [InlineData("func f<K>(c: H{origin t}, b: ref{origin r}/i32, u: K.(F2).V{t, origin q}, v: K.(F2).V{q, origin p}, w: K.(F2).V{p, r}) -> ref{r}/i32\n    K is F2\n    return c.r\nfunc ap<A>(g: A, x: ref{origin k}/i32) -> i32\n    A is Callable<(H{k}, ref/i32, i32, i32, i32) -> ref/i32>\n    return 0\nfunc at(x: ref/i32) -> i32 => ap(f<Nu>, x)\n", "UnprovenOriginRelation_Kd@ap(f<Nu>, x)")]
    [InlineData("func f<K>(c: H{origin t}, b: ref{origin r}/i32, u: K.(F2).V{t, origin q}, w: K.(F2).V{q, r}) -> ref{r}/i32\n    K is F2\n    return c.r\nfunc at(x: ref{origin k}/i32, y: ref{static}/i32)\n    var v = x\n    v = x\n    let g: (H{v}, ref/i32, i32, i32) -> ref/i32 = f<Nu>\n    ()\n", "UnprovenOriginRelation_Kd@f<Nu>")]
    [InlineData("func f<s/U, A, C>(a: s{origin q}/U, c: H{origin t}, b: ref{origin r}/i32, g: ref/A, h: ref/C) -> i32\n    s is owner or ref\n    A is Callable<(ref{t}/i32) -> ref{q}/i32>\n    C is Callable<(ref{q}/i32) -> ref{r}/i32>\n    return 0\nfunc at(x: ref{origin k}/i32, y: ref{static}/i32)\n    let g: (i32, H{k}, ref/i32, ref/((ref/i32) -> ref/i32), ref/((ref/i32) -> ref/i32)) -> i32 = f<owner/i32, ((ref/i32) -> ref/i32), ((ref/i32) -> ref/i32)>\n    ()\n", "UnprovenConstraint_Kd@f<owner/i32, ((ref/i32) -> ref/i32), ((ref/i32) -> ref/i32)>")]
    [InlineData("func f<s/U, K>(a: s{origin q}/U, c: H{origin t}, b: ref{origin r}/i32) -> i32\n    s is owner or ref\n    K is Src\n    K.(Src).V{t} is ref{q}/i32\n    K.(Src).V{q} is ref{r}/i32\n    return 0\nfunc at(x: ref{origin k}/i32, y: ref{static}/i32)\n    let g: (i32, H{k}, ref/i32) -> i32 = f<owner/i32, Fr>\n    ()\n", "UnprovenConstraint_Kd@f<owner/i32, Fr>")]
    [InlineData("func ap<A>(f: ref/A)\n    A is Callable<(ref/i32) -> Option<ref/i32>>\n    ()\nfunc at(x: ref{origin k}/i32, y: ref{static}/i32)\n    var v: Option<ref/i32> = .None\n    v = .Some(x)\n    let c = func [v] (a: ref/i32) => v\n    ap(c@ref)\n", "UnprovenOriginRelation_Kd@ap(c@ref)")]
    // One region for every call: no per-call Origin of the required signature is it. At a fixed Origin the second is VALID, and refused as its direct call is (PLAN G3956).
    [InlineData("func same<K, s/T>(a: s{origin q}/T, b: ref{origin r}/i32) -> i32\n    K is Src\n    s is owner or ref\n    K.(Src).V{q} is ref{r}/i32\n    return 1\nfunc at(x: ref{origin k}/i32, y: ref{static}/i32)\n    let g: (i32, ref/i32) -> i32 = same<Fr, owner/i32>\n    ()\n", "UnprovenConstraint_Kd@same<Fr, owner/i32>")]
    [InlineData("func same<K, s/T>(a: s{origin q}/T, b: ref{origin r}/i32) -> i32\n    K is Src\n    s is owner or ref\n    K.(Src).V{q} is ref{r}/i32\n    return 1\nfunc at(x: ref{origin k}/i32, y: ref{static}/i32)\n    let g: (i32, ref{k}/i32) -> i32 = same<Fr, owner/i32>\n    ()\n", "UnprovenConstraint_Kd@same<Fr, owner/i32>")]
    // VALID, at the limit of a `let` region that a comparison reads (PLAN G1100).
    [InlineData("func f<s/U, K>(a: s{origin q}/U, y: ref{origin b}/i32) -> ref{b}/i32\n    s is owner or ref\n    K is F2\n    K.(F2).V{q, b} is Two{a: q, b: b}\n    return y\nfunc at(x: ref{origin k}/i32, y: ref{static}/i32)\n    let p = x\n    let g: (i32, ref{p}/i32) -> ref{p}/i32 = f<owner/i32, Fa>\n    ()\n", "Unsupported_Kd@f<owner/i32, Fa>")]
    public void AnOriginWithoutAValueIsARegionOfTheFit(string source, string records)
        => ResultPremiseTest.AssertRecords(
            "contract Src\n    associate V{origin p}\nstruct Num\n    Self is Src\n    associate V{_} is i32\nstruct Fr\n    Self is Src\n    associate V{origin p} is ref{p}/i32\nstruct H {origin h}\n    public let r: ref{h}/i32\nstruct Two {origin a, origin b}\n    a outlives b\n    public let v: ref{a}/i32\ncontract F2\n    associate V{origin p, origin q}\n        p outlives q\nstruct Fa\n    Self is F2\n    associate V{origin p, origin q} is Two{a: p, b: q}\nstruct Nu\n    Self is F2\n    associate V{_, _} is i32\n" + source + "public func main() => ()\n",
            records);

    // The VALID twin of the leak (PLAN G3740), at the body's own Origin.
    [Fact]
    public void AFunctionTakesItselfAsAValueAtItsOwnOrigin()
        => ScalarEmissionTest.EmitFixture("FunctionReferenceConditionOrigin", "contract Get\n    associate Item\nstruct S\n    Self is Get\n    associate Item is ref{static}/i32\n    public init() => ()\ngroup Fixed\n    public let nine: i32 = 9\nfunc mk<A>(x: ref/A, y: ref{origin k}/i32, d: i32) -> A.(Get).Item\n    A is Get\n    A.(Get).Item is ref{k}/i32\n    if d == 0 => return y\n    let v: (ref/A, ref{k}/i32, i32) -> A.(Get).Item = mk<A>\n    let g = mk<A>\n    return if d == 1 => v(x, y, 0) else => g(x, y, 0)\nlet s = S.init()\nrequire mk(s@ref, Fixed.nine@ref, 1)@follow + mk(s@ref, Fixed.nine@ref, 2)@follow == 18 else => $abort(\"value\")", string.Empty);

    // A value whose region is of the body that made it: returned, captured by a returned Closure, and called with borrows of different lengths.
    [Fact]
    public void AValueOutlivesTheBodyOfItsRegion()
        => ScalarEmissionTest.EmitFixture("FunctionReferenceConditionRegion", "struct Two {origin a, origin b}\n    a outlives b\n    public let v: ref{a}/i32\ncontract F2\n    associate V{origin p, origin q}\n        p outlives q\nstruct Fa\n    Self is F2\n    associate V{origin p, origin q} is Two{a: p, b: q}\nfunc f<s/U, K>(a: s{origin q}/U, y: ref{origin b}/i32) -> ref{b}/i32\n    s is owner or ref\n    K is F2\n    K.(F2).V{q, b} is Two{a: q, b: b}\n    return y\nfunc given() -> ((i32, ref/i32) -> ref/i32) => f<owner/i32, Fa>\nfunc held() -> ((ref/i32) -> i32)\n    let g: (i32, ref/i32) -> ref/i32 = f<owner/i32, Fa>\n    return func [g@move] (x: ref/i32) => g(1, x)@follow\nfunc twice(one: i32) -> i32\n    let g = given()\n    var two: i32 = 2\n    let long = g(1, one@ref)\n    let short = g(2, two@ref)@follow\n    two = 3\n    return (long@follow * 100) + (short * 10) + two\nlet h = held()\nlet four: i32 = 4\nrequire twice(1) == 123 and h(four@ref) == 4 else => $abort(\"value\")", string.Empty);

    // SPEC 23.1.2 (rule W), 7.7.4, 10.7: a callee whose own declared signature failed where it is written (8.3: `Box<string>`, with
    // `T is i32` refuted) is a failed input of a reference that needs a Function Type: the reference rests on that record and adds none,
    // never an internal error (triage row 9: InternalInvariant_Kd at an annotated `let`), whatever the states of its written Types when
    // the reference binds. Each published error as Code@line:column, in source order. A reference erased at a call argument keeps the
    // record of the call's trial, which folds the callee's verdict into its proof (7:17; PLAN G375's site, not this rule's). With an
    // overload the selection runs first, as a call's does (10.1): a valid candidate that wins keeps its own records (7.6: an unsafe one
    // taken as a value, 9:30), and only when none applies does the reference rest on the failed one. It rests only on a candidate whose
    // own check read that signature: one that fails step 1 (written Type arguments: no candidate, 10.5.3) or the arity check reads
    // none, so the reference keeps its own record (8:27, 7:24). A parameter or result whose own Type failed is a wildcard and every other
    // part and clause is still judged, whatever its position (no order, 10.7): a mismatch at a part that did not fail (7:33 before or
    // after the failed part, 7:32 under `g<bool>`, 8:33 in a group) or a refuted clause of the callee's own (11:33, `U is Marker` for
    // bool; 13:38 beside a signature whose verdict is Error, an independent record where a proof combining both rested) keeps the
    // reference's record. A part whose failed Type is nested in it (`Result<Box<string>, i32>`) is compared as a whole, so a mismatch
    // of its other component keeps the reference's record (7:38 with the failed Type first or second, 7:47 at a generic callee's
    // parameter). Controls: the reference without a Function Type (its Item's own records, unchanged), a valid callee (none), a valid
    // callee under a failed annotation (the annotation's record and its dependent mismatch, unchanged). PLAN G1278 (G1278-A, Q13; F's
    // G1278-10 (2)): the Function `g` carries its written result, so the record is the written Type's alone (4:13; dev's second record
    // of that Type at `g`, 4:6, goes: one Type, one record). G2200f unit A (DECISIONS R7-M63 "its uses rest", SPEC 8.2.3): `Bad<i32>` reads
    // only Bad's failed `T is Missing`, so its uses (8:20, 13:19) rest on Bad's records (5:1, 6:10).
    [Theory]
    [InlineData("() -> Box<string>", "", "    let f: () -> Box<string> = g\n    return 0", "UnsatisfiedConstraint_Kd@4:13 | UnsatisfiedConstraint_Kd@7:18")]
    [InlineData("() -> Box<string>", "func take(f: () -> Box<string>) -> i32 => 0", "    return take(g)", "UnsatisfiedConstraint_Kd@4:13 | UnsatisfiedConstraint_Kd@5:20 | UnsatisfiedConstraint_Kd@7:17")]
    [InlineData("() -> Box<string>", "", "    let f: () -> i32 = g\n    return 0", "UnsatisfiedConstraint_Kd@4:13")]
    [InlineData("() -> Box<string>", "", "    let f = g\n    return 0", "UnsatisfiedConstraint_Kd@4:13 | UnsatisfiedConstraint_Kd@7:13")]
    [InlineData("(x: Box<string>) -> i32", "/// - safety: none.\nunsafe func g(x: string) -> i32 => 0\n", "    let f: (string) -> i32 = g\n    return 0", "UnsatisfiedConstraint_Kd@4:11 | DirectCallFunctionValue_Kd@9:30")]
    [InlineData("(x: Box<string>) -> i32", "func g(x: bool, y: bool) -> i32 => 0\n", "    let f: (i32) -> i32 = g\n    return 0", "UnsatisfiedConstraint_Kd@4:11")]
    [InlineData("(x: Box<string>) -> i32", "func g<U>(x: U) -> i32 => 0\n", "    let f: (i32) -> i32 = g<bool>\n    return 0", "UnsatisfiedConstraint_Kd@4:11 | NoApplicableOverload_Kd@8:27")]
    [InlineData("(x: Box<string>) -> i32", "", "    let f: () -> i32 = g\n    return 0", "UnsatisfiedConstraint_Kd@4:11 | TypeMismatch_Kd@7:24")]
    [InlineData("(x: i32, y: Box<string>) -> i32", "", "    let f: (bool, i32) -> i32 = g\n    return 0", "UnsatisfiedConstraint_Kd@4:19 | TypeMismatch_Kd@7:33")]
    [InlineData("(x: Box<string>, y: i32) -> i32", "", "    let f: (i32, bool) -> i32 = g\n    return 0", "UnsatisfiedConstraint_Kd@4:11 | TypeMismatch_Kd@7:33")]
    [InlineData("<U>(x: U, y: Box<string>) -> i32", "", "    let f: (i32, i32) -> i32 = g<bool>\n    return 0", "UnsatisfiedConstraint_Kd@4:20 | TypeMismatch_Kd@7:32")]
    [InlineData("(x: i32, y: Box<string>) -> i32", "func g(x: bool) -> i32 => 0\n", "    let f: (bool, i32) -> i32 = g\n    return 0", "UnsatisfiedConstraint_Kd@4:19 | NoApplicableOverload_Kd@8:33")]
    [InlineData("_unused() -> i32", "contract Marker\nfunc g<U>(x: U, y: Box<string>) -> i32\n    U is Marker\n    return 0\n", "    let f: (bool, i32) -> i32 = g\n    return 0", "UnsatisfiedConstraint_Kd@6:20 | UnsatisfiedConstraint_Kd@11:33")]
    [InlineData("_unused() -> i32", "struct Bad<T>\n    T is Missing\ncontract Marker\nfunc g<U>(x: U, y: Bad<i32>) -> i32\n    U is Marker\n    return 0\n", "    let f: (bool, Bad<i32>) -> i32 = g\n    return 0", "UnresolvedBinding_Kd@6:10 | UnsatisfiedConstraint_Kd@13:38")]
    [InlineData("() -> Result<Box<string>, i32>", "", "    let f: () -> Result<i32, bool> = g\n    return 0", "UnsatisfiedConstraint_Kd@4:20 | TypeMismatch_Kd@7:38")]
    [InlineData("() -> Result<i32, Box<string>>", "", "    let f: () -> Result<bool, i32> = g\n    return 0", "UnsatisfiedConstraint_Kd@4:25 | TypeMismatch_Kd@7:38")]
    [InlineData("<U>(x: U, y: Result<Box<string>, i32>) -> i32", "", "    let f: (bool, Result<i32, bool>) -> i32 = g\n    return 0", "UnsatisfiedConstraint_Kd@4:27 | TypeMismatch_Kd@7:47")]
    [InlineData("() -> Box<i32>", "", "    let f: () -> Box<i32> = g\n    return 0", "")]
    [InlineData("() -> Box<i32>", "", "    let f: () -> Box<string> = g\n    return 0", "UnsatisfiedConstraint_Kd@7:18 | TypeMismatch_Kd@7:32")]
    public void AFailedSignatureIsTheReferencesFailedInput(string signature, string declaration, string body, string expected)
    {
        var source = $"struct Box<T>\n    T is i32\n\nfunc g{signature} => $abort(\"no\")\n{declaration}\nfunc host() -> i32\n{body}\n\npublic func main() => ()";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.Equal(expected.Length == 0, c.Binding.Result.IsComplete);
        c.Binding.ReportDiagnostics();
        var errors = TestDiagnostics.Of(c).Where(static x => x.Severity == Kimi.Diagnostics.DiagnosticSeverity.Error).OrderBy(static x => x.Span.Start);
        Assert.Equal(expected, string.Join(" | ", errors.Select(x => $"{x.Code}@{LineColumn(source, x.Span.Start)}")));
    }

    [Fact]
    public void UnknownOwnSlotConditionsBlockReferenceSelection()
    {
        var c = MinimalEmissionTest.Analyze("func pick<T>(value: T) -> i32\n    T is Copy\n    return 1\nfunc use<U>(value: U)\n    U is Owned\n    let f: (U) -> i32 = pick\n()");
        Assert.False(c.Binding.Result.IsComplete);
        c.Binding.ReportDiagnostics();
        var error = Assert.Single(TestDiagnostics.Of(c));
        Assert.Equal("UnprovenConstraint_Kd", error.Code);
        Assert.Contains("T is Copy", error.Note, StringComparison.Ordinal);
        Assert.Contains("U", error.Note, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("string")]
    [InlineData("i32")]
    public void RefutedCandidatesDoNotPreventAnApplicableReference(string type)
    {
        var source = "func fail(value: i32) -> Never => $abort(\"not called\")\nstruct Box<T>\n    public func choose(value: (i32) -> i32) -> i32\n        T is Copy\n        return 1\n    public func choose(value: (i32) -> Never) -> i32 => 2\n" +
            $"let f: ((i32) -> Never) -> i32 = Box<{type}>.choose\nlet value: (i32) -> Never = fail\nrequire f(value@move) == 2 else => $abort(\"choice\")";
        ScalarEmissionTest.EmitFixture("FunctionReferenceConditionChoice" + type, source, string.Empty);
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void ConditionChecksReuseBindingStorage()
    {
        var c = MinimalEmissionTest.Analyze(Program(true, true, "i32"));
        var valid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete));
        Assert.True(valid);
    }

    private static string Program(bool block, bool virtualSlot, string type)
    {
        var receiver = virtualSlot ? "self: objref/Self" : string.Empty;
        var function = $"public {(virtualSlot ? "virtual " : string.Empty)}func read({receiver}) -> i32";
        var member = block ? $"    Self is Marker when T is Copy\n        {function} => 1\n"
            : $"    {function}\n        T is Copy\n        return 1\n";
        var inputs = virtualSlot ? $"objref/Box<{type}>" : string.Empty;
        var call = virtualSlot ? $"let owner = Box<{type}>.init()@obj\nrequire action(owner@objref) == 1 else => $abort(\"reference\")" : "require action() == 1 else => $abort(\"reference\")";
        return $"contract Marker\n{(virtualSlot ? "open " : string.Empty)}struct Box<T>\n    public init() => ()\n" + member + $"let action: ({inputs}) -> i32 = Box<{type}>.read\n" + call;
    }

    // The 1-based line:column of an offset in an ASCII source.
    private static string LineColumn(string source, int offset)
    {
        var start = offset == 0 ? 0 : source.LastIndexOf('\n', offset - 1) + 1;
        return $"{source.AsSpan(0, offset).Count('\n') + 1}:{offset - start + 1}";
    }
}
