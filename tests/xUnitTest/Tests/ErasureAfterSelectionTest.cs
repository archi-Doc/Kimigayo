// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

// SPEC 10.1, 10.2, 10.5, 7.7.4, 15.2.3: a call's applicability uses an erasure's signature part, its Shared receiver and its Owned
// environment where the forming body refutes it; the rest of a Closure value's erasure is judged after selection, at the argument.
public class ErasureAfterSelectionTest
{
    private const string Call = "func call(action: (i32) -> i32, x: i32) -> i32 => action(x)\nfunc run<T>(action: (T) -> i32, x: T) -> i32 => action(x@move)\n";

    private const string ValueH = "func k(h: ((i32) -> i32, i32) -> i32) -> i32\n";

    private const string Copied = "    let y: i32 = 2\n    let f = func [y] (n: i32) => n + y\n";

    private const string FieldS = "struct S\n    public var h: ((i32) -> i32, i32) -> i32\nfunc k(s: ref/S) -> i32\n";

    private const string ActEnum = "enum Act\n    Run((i32) -> i32)\nfunc k() -> Act\n";

    private const string ActRun = "enum Act\n    Run((i32) -> i32)\nfunc k() -> i32\n";

    private const string NonCopy = "    let s = \"abc\"\n    let f = func [s@move] (n: i32) => n + 1\n";

    private const string FnK = "func k(g: (i32) -> i32) -> i32\n    return 0\n";

    private const string GenericK = "func k<T>(g: (T) -> T, x: T) -> T\n    return x@move\n";

    // A struct whose Field n holds a part 34 entries down, past StorageBound: an i64 (DeepDS), or a Function value, which the contract of a call that takes the struct hands its body.
    private const string DeepOpen = "struct DS\n    public var p: raw/i32\n    public var n: (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, ";

    private const string DeepClose = ")))))))))))))))))))))))))))))))))\n";

    private const string DeepDS = DeepOpen + "i64" + DeepClose;

    private const string OwnedCall = "func k() -> i32\n    let o = Own.init()\n    let c = ";

    private const string RunRef = "func run(f: () -> ref/i32) -> i32 => 0\nfunc run<F>(f: F) -> i32 => 1\n";

    // An owner of one i32 behind a raw layer, whose methods give a borrow of it and its address.
    private const string Owner = "struct Own\n    internal let data: raw/i32\n    public init()\n        unsafe\n            let p = Raw.allocate<i32>(1)\n            Raw.initialize(p, 7)\n" +
        "            self.data = p\n    public func first(self: ref/Self) -> ref/i32\n        unsafe => return self.data[0]@ref\n    public func address(self: ref/Self) -> raw/i32 => self.data\n" +
        "    drop => unsafe => Raw.release(self.data)\n";

    // SPEC 7.7.4, 10.1, 10.2, 15.6.5 (the owner's O-404, O-1242 (A)): a stored Closure with an Exclusive receiver has no erasure row, so its lone candidate is not
    // applicable: one record at the call. One holding a borrow of a body local fails by an Origin alone, which drops no candidate: the conversion's record at its argument.
    [Theory]
    [InlineData("    let y: i32 = 2\n    let f = func [y@ref] (n: i32) => n + y@follow\n    let r = call(f, 1)\n", "UnsatisfiedConstraint_Kd", "f")]
    [InlineData("    let y: i32 = 2\n    let f = func [y@ref] (n: i32) => n + y@follow\n    let r = run(f, 2)\n", "UnsatisfiedConstraint_Kd", "f")]
    [InlineData("    var total = 0\n    var f = func [var total] (n: i32) -> i32\n        total = total + n\n        return total\n    let r = call(f, 1)\n", "NoApplicableOverload_Kd", "call(f, 1)")]
    [InlineData("    var total = 0\n    var f = func [var total] (n: i32) -> i32\n        total = total + n\n        return total\n    let r = run(f, 2)\n", "NoApplicableOverload_Kd", "run(f, 2)")]
    public void AStoredClosureFailingAnErasureConditionIsOneRecord(string body, string code, string at)
    {
        var source = Call + "public func main() -> ()\n" + body;
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal((code, at), (error.Code, Text(source, error.Span)));
    }

    // SPEC 15.2.3: a capture of a generic Type that is not proven Owned is Unknown, so the record is UnprovenConstraint_Kd at the argument.
    [Fact]
    public void AnUnprovenEnvironmentIsTheUnprovenConstraintRecord()
    {
        var source = Call + "func g<T>(v: T) -> i32\n    let f = func [v@move] (n: i32) => n\n    return call(f@move, 1)\npublic func main() -> ()\n    let r = g(1)\n";
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.UnprovenConstraint_Kd), "f@move"), (error.Code, Text(source, error.Span)));
    }

    // SPEC 7.7.4, 10.1 step 5, 10.2 (the owner's O-404, O-1242 (A)): an erasure's structural condition takes part in applicability, so a Closure with an Exclusive receiver
    // makes the erasure candidate inapplicable and the F candidate is selected. `Owned` asks Origins alone, which no selection reads: a Closure holding a borrow of a
    // body local (not Owned, SPEC 15.6.5) leaves both candidates, neither better.
    [Theory]
    [InlineData("F is Callable<(i32) -> i32>\n    return action(x)", "    let y: i32 = 2\n    let f = func [y@ref] (n: i32) => n + y@follow\n", "AmbiguousBinding_Kd")]
    [InlineData("F is Callable<owner, (i32) -> i32>\n    return action@move(x)", "    var total = 0\n    var f = func [var total] (n: i32) -> i32\n        total = total + n\n        return total\n", "")]
    public void AFailingErasureConditionMakesTheErasureCandidateInapplicable(string clause, string body, string records)
    {
        var source = "func call(action: (i32) -> i32, x: i32) -> i32 => action(x)\nfunc call<F>(action: F, x: i32) -> i32\n    " + clause + "\npublic func main() -> ()\n" + body + "    let r = call(f@move, 1)\n";
        Assert.Equal(records, string.Join(" | ", DiagnosticCorpus.Check(source).Diagnostics.Select(static x => x.Code)));
    }

    // SPEC 10.1, 23.1.2 (the owner's O-1242 (A)): erasure arguments that are not Owned leave the lone candidate selected, each conversion's own failure at its argument.
    [Fact]
    public void FailingErasureArgumentsOfALoneCandidateAreOneRecordEach()
    {
        var source = "func call3(a: (i32) -> i32, b: (i32) -> i32, c: (i32) -> i32) -> i32 => a(1) + b(2) + c(3)\npublic func main() -> ()\n    let y: i32 = 2\n    let f = func [y@ref] (n: i32) => n + y@follow\n    let h = func [y] (n: i32) => n + y\n    let g = func [y@ref] (n: i32) => n * y@follow\n    let r = call3(f, h, g)\n";
        var errors = DiagnosticCorpus.Check(source).Diagnostics;
        Assert.Equal([(nameof(DiagnosticCode.UnsatisfiedConstraint_Kd), "f"), (nameof(DiagnosticCode.UnsatisfiedConstraint_Kd), "g")], errors.Select(x => (x.Code, Text(source, x.Span))));
    }

    // SPEC 7.7.4: a stored closure with a Shared receiver and an Owned environment converts at both parameters, and the calls run.
    [Fact]
    public void AnOwnedSharedClosureConverts()
        => ScalarEmissionTest.EmitFixture("ErasureAfterSelectionValid", Call + "let y: i32 = 2\nlet f = func [y] (n: i32) => n + y\nrequire call(f, 1) == 3 and run(f, 2) == 4 else => $abort(\"valid\")", string.Empty);

    // SPEC 7.7.4, 3.5, 12.5.2 (G341, rule E, DECISIONS BU-83): an erasure acquires its source ordinarily, by bare acquisition of the
    // source's own Type, so a stored Copy Closure converts at a value call's Function parameter as at a named call's (en_ok), whatever
    // the callee: a parameter (ev_ok, ev_nocap, ev_implicit, ev_twice), a `ref/` parameter (ev_refh), a local of a Function Type
    // (ev_local), a Function Item local (ev_localitem), a Field (ev_field, ev_fieldp) or a Closure (ev_clos). A Non-Copy source (ev_nc)
    // and a value already of the erased Type (ev_erased) still need `@move`.
    [Theory]
    [InlineData("ev_ok", ValueH + Copied + "    return h(f, 1)\n", "")]
    [InlineData("ev_nocap", ValueH + "    let f = func [] (n: i32) => n + 1\n    return h(f, 1)\n", "")]
    [InlineData("ev_implicit", ValueH + "    let y: i32 = 2\n    let f = func (n: i32) => n + y\n    return h(f, 1)\n", "")]
    [InlineData("ev_twice", ValueH + Copied + "    return h(f, 1) + h(f, 2)\n", "")]
    [InlineData("ev_refh", "func k(h: ref/(((i32) -> i32, i32) -> i32)) -> i32\n" + Copied + "    return h(f, 1)\n", "")]
    [InlineData("ev_local", Call + "func k() -> i32\n    let h: ((i32) -> i32, i32) -> i32 = call\n" + Copied + "    return h(f, 1)\n", "")]
    [InlineData("ev_localitem", Call + "func k() -> i32\n    let h = call\n" + Copied + "    return h(f, 1)\n", "")]
    [InlineData("ev_field", FieldS + Copied + "    return s.h(f, 1)\n", "")]
    [InlineData("ev_fieldp", FieldS + Copied + "    return (s.h)(f, 1)\n", "")]
    [InlineData("ev_clos", "func k() -> i32\n    let g = func [] (a: (i32) -> i32, x: i32) -> i32 => a(x)\n" + Copied + "    return g(f, 1)\n", "")]
    [InlineData("en_ok", Call + "func k() -> i32\n" + Copied + "    return call(f, 1)\n", "")]
    [InlineData("ev_nc", ValueH + "    let s = \"abc\"\n    let f = func [s@move] (n: i32) => n + 1\n    return h(f, 1)\n", "TransferRequired_Kd f")]
    [InlineData("ev_erased", ValueH + "    let y: i32 = 2\n    let f: (i32) -> i32 = func [y] (n: i32) => n + y\n    return h(f, 1)\n", "TransferRequired_Kd f")]
    public void AStoredCopyClosureErasesAtAValueCallAsAtANamedCall(string form, string source, string records)
        => AssertRecords(form, source, records);

    // SPEC 7.7.4, 3.5, 6.5.2 (G341, rule E, DECISIONS BU-83): a Case payload at a Function Type acquires its erased source by the
    // source's own Type too, contextual (ec_ok) or qualified (ec_q); a Non-Copy source still needs `@move` (ec_nc).
    [Theory]
    [InlineData("ec_ok", ActEnum + Copied + "    return .Run(f)\n", "")]
    [InlineData("ec_q", ActEnum + Copied + "    return Act.Run(f)\n", "")]
    [InlineData("ec_nc", ActEnum + "    let s = \"abc\"\n    let f = func [s@move] (n: i32) => n + 1\n    return .Run(f)\n", "TransferRequired_Kd f")]
    public void AStoredCopyClosureErasesAtACasePayload(string form, string source, string records)
        => AssertRecords(form, source, records);

    // SPEC 7.7.4, 3.5, 23.1.2 (G341, rule E, DECISIONS BU-83): Binding judges an erased source's bare acquisition once, at the source,
    // so a Non-Copy source's record stands beside an independent one (q_v_nc_berr, r_geninst_nc), inside a payload's failing argument
    // (p_typemis) and at each use, with no Move of the source (r_twice_nc). `T is Owned` changes nothing (r_geninst_nc_unowned): the
    // Closure holds a string and no T (SPEC 7.7.4; the owner's O-1112 question 1 (A), DECISIONS R7-M595; before, the erasure in `k<T>`
    // was invalid first, O-249 Q4 (a)).
    [Theory]
    [InlineData("q_v_nc_berr", ValueH + NonCopy + "    return h(f, 1)\nfunc z() -> i32\n    return \"x\"\n", "TransferRequired_Kd f; TypeMismatch_Kd \"x\"")]
    [InlineData("r_geninst_nc", "func k<T>(h: ((i32) -> i32, i32) -> i32, t: T) -> i32\n    T is Owned\n" + NonCopy + "    return h(f, 1)\nfunc m(h: ((i32) -> i32, i32) -> i32) -> i32\n    return k(h, 1)\n", "TransferRequired_Kd f; TransferRequired_Kd h")]
    [InlineData("r_geninst_nc_unowned", "func k<T>(h: ((i32) -> i32, i32) -> i32, t: T) -> i32\n" + NonCopy + "    return h(f, 1)\nfunc m(h: ((i32) -> i32, i32) -> i32) -> i32\n    return k(h, 1)\n", "TransferRequired_Kd f; TransferRequired_Kd h")]
    [InlineData("p_typemis", "enum Act\n    Run((i32) -> i32)\nfunc k(h: ((i32) -> i32, i32) -> i32) -> Act\n" + NonCopy + "    return .Run(h(f, 1) + 0)\n", "TransferRequired_Kd f")]
    [InlineData("r_twice_nc", ValueH + NonCopy + "    return h(f, 1) + h(f, 2)\n", "TransferRequired_Kd f; TransferRequired_Kd f")]
    public void ANonCopyErasedSourceIsBindingsRecordAtEachUse(string form, string source, string records)
        => AssertRecords(form, source, records);

    // SPEC 7.7.4, 3.5 (G341, rule E, DECISIONS BU-83): a payload's erasure Copies a Copy source, which stays usable afterwards
    // (p_useafter_ok, p_useafter2_ok, p_gen_useafter_ok), in a second payload (p_twice_ok) or at a value call (p_then_v_ok); the
    // payload slot's Move takes only the fresh erased value. A Non-Copy source still needs `@move` at each payload (p_twice_nc).
    [Theory]
    [InlineData("p_useafter_ok", ActRun + Copied + "    let a = Act.Run(f)\n    return f(1)\n", "")]
    [InlineData("p_useafter2_ok", ActRun + Copied + "    let a: Act = .Run(f)\n    return f(1)\n", "")]
    [InlineData("p_twice_ok", ActRun + Copied + "    let a = Act.Run(f)\n    let b = Act.Run(f)\n    return 1\n", "")]
    [InlineData("p_then_v_ok", "enum Act\n    Run((i32) -> i32)\n" + ValueH + Copied + "    let a = Act.Run(f)\n    return h(f, 1)\n", "")]
    [InlineData("p_gen_useafter_ok", "enum Act<T>\n    Run((T) -> T)\nfunc k() -> i32\n" + Copied + "    let a: Act<i32> = .Run(f)\n    return f(1)\n", "")]
    [InlineData("p_twice_nc", ActRun + NonCopy + "    let a = Act.Run(f)\n    let b = Act.Run(f)\n    return 1\n", "TransferRequired_Kd f; TransferRequired_Kd f")]
    public void APayloadErasureLeavesACopySourceUsable(string form, string source, string records)
        => AssertRecords(form, source, records);

    // SPEC 7.7.4, 12.4.1, 10.5.1 (G386; DECISIONS BU-83's rule E): a parenthesized anonymous function at a Function parameter is the
    // unparenthesized argument, erased once (HirFormsTest.AnErasureIsAdjustedOnceAtTheNodeBindingErased holds the other forms), also at a
    // parameter holding Origins and in a callee that calls it; an invalid one keeps its record: a header that does not fit
    // (NoApplicableOverload_Kd, at the call), an environment that is not Owned (UnprovenConstraint_Kd, at the grouping's operand, the
    // value the erasure converts; DECISIONS BU-107).
    [Theory]
    [InlineData("g386", "func k(q: ref/i32, r: ref/i32, g: (Option<ref{r}/ref{q}/i32>) -> i32) -> i32\n    return 0\nfunc run(a: ref/i32, b: ref/i32) -> i32\n    return k(a, b, (func [] (o) => 0))\n", "")]
    [InlineData("w6", "func k(g: (i32) -> i32) -> i32\n    return g(1)\nfunc run() -> i32\n    return k((func [] (o) => o))\n", "")]
    [InlineData("i386a", FnK + "func run() -> i32\n    return k((func [] (o: bool) => 0))\n", "NoApplicableOverload_Kd k((func [] (o: bool) => 0))")]
    [InlineData("a7", FnK + "func run() -> i32\n    return k(((func [] (o: bool) => 0)))\n", "NoApplicableOverload_Kd k(((func [] (o: bool) => 0)))")]
    [InlineData("a13", GenericK + "func run() -> i32\n    return k((func [] (o: bool) => o), 1)\n", "NoApplicableOverload_Kd k((func [] (o: bool) => o), 1)")]
    [InlineData("i386c", FnK + "func run(x: ref/i32) -> i32\n    return k((func [x] (o) => x@follow))\n", "UnprovenConstraint_Kd func [x] (o) => x@follow")]
    [InlineData("a8", FnK + "func run(x: ref/i32) -> i32\n    return k(((func [x] (o) => x@follow)))\n", "UnprovenConstraint_Kd func [x] (o) => x@follow")]
    public void AGroupedCallableArgumentIsErasedOnce(string form, string source, string records)
        => AssertRecords(form, source, records);

    // SPEC 7.7.4, 15.6.4, 5.7 (DECISIONS BU-116; S1-h12 removes rule A, S2-h2/h3: a raw layer stating no Origin retains nothing): a
    // concrete Closure is erased where its result contract does not depend on its call receiver. A result whose raw layer states no
    // Origin, also as a Tuple element (e04) or an Option payload (e06), retains nothing, so it does not depend on the receiver and the
    // Closure converts: at an initialization (t09; e02, the result the fixed expected signature gives; e03, with no capture; e07, a Copy
    // capture and a parameter), a call argument (e01; e08, a waiting Closure at a pair's instantiated `raw/i32`) and a return (e05); the
    // owner's O-37 rows, invalid while rule A retained the receiver. A raw result (w01; w06, its twin stating `static`, went with raw C
    // C1b-2b, S1-h44, as w01's own `static` did), a Function Item (w02), a
    // result with no raw layer (w03) and a raw layer the call writes through a parameter (w05) convert too. So does a Closure whose input d
    // lies past StorageBound (DeepDS; eraBad, eraArgBad: the located limit until the graph of the contract was asked) or holds a Function value past
    // HandedBound (deep-function): what the graph leaves unread there hides no Origin below the receiver's own. A Closure that gives the address of what an owner in its
    // environment keeps behind a raw layer converts (own-address), alone or beside run<F> (own-address-q: ambiguous); one that gives a borrow of it,
    // of its own or through a captured Closure, a struct or an arm, depends on the receiver: no erasure (own-first, own-lone, own-deep and own-deep-arm beside a
    // part that the graph leaves unread; own-associate, by an
    // associated Type with an Origin, beside own-associate-item, whose Type has none and converts), and run<F> is selected (own-q, own-nest, own-view,
    // own-arm, own-heap; own-value, own-bound and own-contract by a captured function value, a Callable bound and a requirement).
    [Theory]
    [InlineData("t09", "func f(p: raw/i32) -> raw/i32\n    let g: () -> raw/i32 = func () -> raw/i32 => p\n    return g()\n", "")] // V from B1a (S1-h12, S2-h2/h3)
    [InlineData("e01", "func run(g: () -> raw/i32) -> i32 => 0\nfunc f(p: raw/i32) -> i32\n    return run(func () -> raw/i32 => p)\n", "")] // V from B1a (S1-h12, S2-h2/h3)
    [InlineData("e02", "func f(p: raw/i32) -> raw/i32\n    let g: () -> raw/i32 = func () => p\n    return g()\n", "")] // V from B1a (S1-h12, S2-h2/h3)
    [InlineData("e03", "func f(p: raw/i32) -> raw/i32\n    let g: (raw/i32) -> raw/i32 = func (q: raw/i32) -> raw/i32 => q\n    return g(p)\n", "")] // V from B1a (S1-h12, S2-h2/h3)
    [InlineData("e04", "func f(p: raw/i32) -> i32\n    let g: () -> (i32, raw/i32) = func () -> (i32, raw/i32) => (1, p)\n    return g().0\n", "")] // V from B1a (S1-h12, S2-h2/h3)
    [InlineData("e05", "func mk(p: raw/i32) -> (() -> raw/i32)\n    return func () -> raw/i32 => p\n", "")] // V from B1a (S1-h12, S2-h2/h3)
    [InlineData("e06", "func f(p: raw/i32) -> raw/i32?\n    let g: () -> raw/i32? = func () -> raw/i32? => .Some(p)\n    return g()\n", "")] // V from B1a (S1-h12, S2-h2/h3)
    [InlineData("e07", "func f(address: usize) -> raw/u8\n    let concrete = func [address] (offset: isize) -> raw/u8 => address@raw/u8\n    let erased: (isize) -> raw/u8 = concrete\n    return erased(0)\n", "")] // V from B1a (S1-h12, S2-h2/h3)
    [InlineData("e08", "func call<s/T>(v: s/T, f: (s/T) -> s/T) -> s/T => f(v@move)\nfunc g(x: ref/i32, p: raw/i32) -> raw/i32 => call(p, func (w) => w)\n", "")] // V from B1a (S1-h12, S2-h2/h3)
    [InlineData("eraBad", DeepDS + "func f() -> i32\n    let g: (DS) -> (raw/i16, i64) = func (d: DS) -> (raw/i16, i64) => (null, 0)\n    return 0\n", "")]
    [InlineData("eraArgBad", DeepDS + "func run(g: (DS) -> (raw/i16, i64)) -> i32 => 0\nfunc f() -> i32\n    return run(func (d: DS) -> (raw/i16, i64) => (null, 0))\n", "")]
    [InlineData("deep-function", DeepOpen + "((ref/i32) -> ref/i32)" + DeepClose + "func f(x: ref{static}/i32) -> i32\n    let g: (DS) -> ref{static}/i32 = func [x] (d: DS) => x\n    return 0\n", "")]
    [InlineData("w01", "func f() -> raw/i32\n    let g: () -> raw/i32 = func () -> raw/i32 => null\n    return g()\n", "")]
    [InlineData("w02", "func h(q: raw/i32) -> raw/i32 => q\nfunc f(p: raw/i32) -> raw/i32\n    let g: (raw/i32) -> raw/i32 = h\n    return g(p)\n", "")]
    [InlineData("w03", "func f(n: i32) -> i32\n    let g: () -> i32 = func () -> i32 => n\n    return g()\n", "")]
    [InlineData("w05", "func f(p: raw/i32)\n    let g: (uniq/(raw/i32)) -> () = func (s: uniq/(raw/i32)) => s@follow = p\n    var t: raw/i32 = null\n    g(t@uniq)\n", "")]
    [InlineData("own-address", Owner + "func f() -> raw/i32\n    let o = Own.init()\n    let c = func [o@move] () => o.address()\n    let g: () -> raw/i32 = c@move\n    return g()\n", "")]
    [InlineData("own-first", Owner + "func f()\n    let o = Own.init()\n    let c = func [o@move] () => o.first()\n    let g: () -> ref/i32 = c@move\n", "UnprovenOriginContract_Kd c@move")]
    [InlineData("own-lone", Owner + "func run(f: () -> ref/i32) -> i32 => 0\n" + OwnedCall + "func [o@move] () => o.first()\n    return run(c@move)\n", "NoApplicableOverload_Kd run(c@move)")]
    [InlineData("own-q", Owner + RunRef + OwnedCall + "func [o@move] () => o.first()\n    return run(c@move)\n", "")]
    [InlineData("own-address-q", Owner + "func run(f: () -> raw/i32) -> i32 => 0\nfunc run<F>(f: F) -> i32 => 1\n" + OwnedCall + "func [o@move] () => o.address()\n    return run(c@move)\n", "AmbiguousBinding_Kd run(c@move)")]
    [InlineData("own-nest", Owner + RunRef + OwnedCall + "func [o@move] () => o.first()\n    let n = func [c@move] () => c()\n    return run(n@move)\n", "")]
    [InlineData("own-view", Owner + "struct View {origin a}\n    public let r: ref{a}/i32\n    public init(r: ref{a}/i32) => self.r = r\nfunc run(f: () -> View) -> i32 => 0\nfunc run<F>(f: F) -> i32 => 1\n" + OwnedCall + "func [o@move] () => View.init(o.first())\n    return run(c@move)\n", "")]
    [InlineData("own-arm", Owner + "func run(f: (ref/i32) -> ref/i32) -> i32 => 0\nfunc run<F>(f: F) -> i32 => 1\n" + OwnedCall + "func [o@move] (x: ref/i32) => if x@follow == 0 => x else => o.first()\n    return run(c@move)\n", "")]
    [InlineData("own-deep", DeepOpen + "((ref/i32) -> ref/i32)" + DeepClose + Owner + "func run(f: (DS) -> ref/i32) -> i32 => 0\n" + OwnedCall + "func [o@move] (d: DS) => o.first()\n    return run(c@move)\n", "NoApplicableOverload_Kd run(c@move)")]
    [InlineData("own-deep-arm", DeepOpen + "((ref/i32) -> ref/i32)" + DeepClose + Owner + "func run(f: (DS, ref/i32) -> ref/i32) -> i32 => 0\n" + OwnedCall + "func [o@move] (d: DS, x: ref/i32) => if x@follow == 0 => x else => o.first()\n    return run(c@move)\n", "NoApplicableOverload_Kd run(c@move)")]
    [InlineData("own-value", RunRef + "func k(g: (ref/i32) -> ref/i32) -> i32\n    let n: i32 = 3\n    let c = func [g@move, n] () => g(n@ref)\n    return run(c@move)\n", "")]
    [InlineData("own-bound", RunRef + "func k<G>(g: G) -> i32\n    G is Callable<(ref/i32) -> ref/i32>\n    G is Owned\n    let n: i32 = 3\n    let c = func [g@move, n] () => g(n@ref)\n    return run(c@move)\n", "")]
    [InlineData("own-contract", "contract Shows\n    func view(self: ref/Self) -> ref/i32\n" + RunRef + "func k<T>(t: T) -> i32\n    T is Shows\n    T is Owned\n    let c = func [t@move] () => t.view()\n    return run(c@move)\n", "")]
    [InlineData("own-associate", "contract Lends\n    associate View{origin a}\n    func view(self: ref/Self) -> Self.View{self}\n    associate Item\n    func item(self: ref/Self) -> Self.Item\nfunc pick<R>(f: () -> R) -> i32 => 0\nfunc k<T>(t: T) -> i32\n    T is Lends\n    T is Owned\n    let c = func [t@move] () => t.view()\n    return pick(c@move)\n", "NoApplicableOverload_Kd pick(c@move)")]
    [InlineData("own-associate-item", "contract Lends\n    associate View{origin a}\n    func view(self: ref/Self) -> Self.View{self}\n    associate Item\n    func item(self: ref/Self) -> Self.Item\nfunc pick<R>(f: () -> R) -> i32 => 0\nfunc k<T>(t: T) -> i32\n    T is Lends\n    T is Owned\n    let c = func [t@move] () => t.item()\n    return pick(c@move)\n", "")]
    [InlineData("own-heap", "func run(f: () -> Slice<u8>) -> i32 => 0\nfunc run<F>(f: F) -> i32 => 1\nfunc k() -> i32\n    let o = Text.heap(8)\n    let c = func [o@move] () => o.bytes()\n    return run(c@move)\n", "")]
    public void AClosureWhoseResultRetainsNoReceiverIsErased(string form, string source, string records)
        => AssertRecords(form, source, records);

    // The contract of a Closure with more than TyCtxt.FlowBound places has no graph, so whether its result depends on the receiver is undecided: the
    // located limit; a result that holds no Loan is asked nothing.
    [Theory]
    [InlineData(1000, "ref{static}/i32", "x", "")]
    [InlineData(1025, "ref{static}/i32", "x", "Unsupported_Kd")]
    [InlineData(1025, "i32", "x@follow", "")]
    public void AContractPastTheBoundOfItsGraphIsTheLocatedLimit(int places, string result, string value, string code)
    {
        var type = $"({string.Join(", ", Enumerable.Repeat("ref/i32", places))})";
        var source = $"func f(x: ref{{static}}/i32) -> i32\n    let g: ({type}) -> {result} = func [x] (d: {type}) => {value}\n    return 0\npublic func main() => ()\n";
        Assert.Equal(code, string.Join("; ", DiagnosticCorpus.Check(source).Diagnostics.Select(static x => x.Code)));
    }

    // The program's records, each `Code text` in report order ("; " between them), with a startup body.
    private static CheckDiagnostic[] AssertRecords(string form, string source, string records)
    {
        source += "public func main() -> () => ()\n";
        var diagnostics = DiagnosticCorpus.Check(source).Diagnostics;
        var shown = string.Join("; ", diagnostics.Select(x => $"{x.Code} {Text(source, x.Span)}"));
        Assert.True(shown == records, $"{form}: expected [{records}], found [{shown}]");
        return diagnostics;
    }

    private static string Text(string source, SourceSpan? span) => span is { } value ? source.Substring(value.Start, value.Length) : string.Empty;
}
