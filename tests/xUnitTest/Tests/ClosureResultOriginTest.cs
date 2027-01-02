// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.Json;
using Kimi;
using Kimi.Compiler;
using Kimi.Diagnostics;
using Verification;
using Xunit;

namespace XunitTest;

public partial class ClosureResultOriginTest
{
    private const string Inspect = "func inspect(value: ref/i32) => ()\n";

    private const string Apply = "func apply(f: () -> i32) -> i32 => f()\n";

    private const string Generic = "func applyG<F is Callable<() -> i32>>(f: ref/F) -> i32\n    return 0\n";

    private const string Use = "func use()\n";

    private const string ApplyA = "    let a = outer(3)\n    let r = apply(a)\npublic func main() => ()\n";

    private const string GenericA = "    let a = outer(3)\n    let r = applyG(a@ref)\npublic func main() => ()\n";

    private const string RawUse = "func use(p: raw/i32)\n";

    private const string RawMaker = "    let outer = func (q: raw/i32)\n        unsafe\n            let r = (*q)@ref\n            return func [r] () -> i32 => r@follow\n";

    private const string FailMaker = "    let outer = func (x: i32) => func [x@ref] () -> i32 => x@follow\n";

    private const string FailLiteral = "func [x@ref] () -> i32 => x@follow";

    private const string Confined = "struct Item\n    public var value: i32 = 7\n    drop => Console.writeLine(\"drop\")\nfunc apply<F>(f: F) -> i32\n" +
        "    F is Callable<owner, () -> i32>\n        effect confined\n    return f@move()\npublic func main() => ()\nfunc entry() -> i32\n";

    private const string ConfinedF = "    let f = outer(3, Item.init())\n    return apply(f@move)\n";

    private const string NestedUniq = "func use() -> i32\n    var n = 1\n    let c = func [var n] ()\n";

    private const string NestedCall = "    c()\n    return 0\npublic func main() => ()\n";

    private const string Captured = "let n = 7\nlet values: [1 of ref/i32] = [n@ref]\nlet f = func [values] () => values[0]\n";

    // A `D {origin a, origin b}` whose second stored view needs the first's Origin to outlive its own, its clause over the two.
    private const string Related = "struct D {origin a, origin b}\n    Self is Copy\n    a outlives b\n    public let p: Option<ref{a}/i32>\n    public let q: Option<ref{b}/i32>\n" +
        "    public init(p: Option<ref{a}/i32>, q: Option<ref{b}/i32>)\n        self.p = p\n        self.q = q\n";

    private const string RelatedUse = "func f(a: ref/i32, x: ref/i32, p: raw/i32) -> ref{x}/i32\n";

    private const string RelatedOutlives = RelatedUse + "    a outlives x\n";

    private const string RawRelated = "    let mk = func [x, p] ()\n        unsafe => return D.init(p: .Some((*p)@ref), q: .Some(x))\n";

    private const string RawBoth = "    let mk = func [p] ()\n        unsafe => return D.init(p: .Some((*p)@ref), q: .Some((*p)@ref))\n    let t = mk()\n";

    private const string RawTuple = "    let mk = func [x, p] ()\n        unsafe => return (D.init(p: .Some((*p)@ref), q: .Some(x)), 1)\n    let t = mk().0\n" + Launder + "    return k(a)\n" + MainUnit;

    private const string RawOption = "    let mk = func [x, p] ()\n        unsafe => return Option.Some(D.init(p: .Some((*p)@ref), q: .Some(x)))\n" +
        "    match mk()\n        .Some(let t)\n        " + Launder + "            return k(a)\n        .None => return x\n" + MainUnit;

    private const string RawLayer = "struct E {origin a}\n    Self is Copy\n    public let p: Option<ref{a}/i32>\n    public init(p: Option<ref{a}/i32>) => self.p = p\n" +
        "func lay<T>(v: T, x: ref/i32) -> Option<ref{x}/T> => .None\n";

    private const string RawLayerUse = "    let mk = func [x, p] ()\n        unsafe => return lay(E.init(.Some((*p)@ref)), x)\n    match mk()\n        .Some(let e)\n" +
        "            let k = func [e] (z: ref{e.a}/i32) -> ref{x}/i32 => z\n            return k(a)\n        .None => return x\n" + MainUnit;

    private const string RawMaking = "    let mm = func [x, p] ()\n        return func [x, p] ()\n            unsafe => return D.init(p: .Some((*p)@ref), q: .Some(x))\n    let mk = mm()\n    let t = mk()\n" +
        Launder + "    return k(a)\n" + MainUnit;

    private const string RawNested = "    let go = func [x, p, a] () -> ref{x}/i32\n        let mk = func [x, p] ()\n            unsafe => return D.init(p: .Some((*p)@ref), q: .Some(x))\n" +
        "        let t = mk()\n    " + Launder + "        return k(a)\n    return go()\n" + MainUnit;

    // A Closure that takes a view at D's first Origin and gives it back at the second, valid by `t`'s own Type.
    private const string Launder = "    let k = func [t] (z: ref{t.a}/i32) -> ref{t.b}/i32 => z\n";

    private const string LaunderA = "    let t = mk()\n" + Launder + "    return k(a)\n" + MainUnit;

    private const string HeldInVar = "    var t = mk()\n" + Launder + "    return k(a)\n" + MainUnit;

    private const string SafeRelated = "    let mk = func [x] () => D.init(p: .Some(x), q: .Some(x))\n";

    private const string TakesRelated = "func go {origin wA} (t: D{a: wA}, z: ref{wA}/i32) -> ref{t.b}/i32 => z\n";

    private const string UnprovenMaker = "UnprovenOriginRelation_Kd: let t = mk()";

    private const string UnprovenMatch = "UnprovenOriginRelation_Kd: match mk()";

    [Theory]
    [InlineData("Array", Captured + "let first = f()\nlet second = f()\nrequire first == 7 and second == 7 else => $abort(\"result\")")]
    [InlineData("BorrowedClosure", Captured + "let borrowed = f@ref\nlet result = borrowed()\nrequire result == 7 else => $abort(\"result\")")]
    [InlineData("Direct", "let n = 7\nlet view = n@ref\nlet f = func [view] () => view\nlet result = f()\nrequire result == 7 else => $abort(\"result\")")]
    [InlineData("Slot", "let n = 7\nlet f = func [n@ref] () => n\nlet result = f()\nrequire result == 7 else => $abort(\"result\")")]
    [InlineData("Tuple", "let n = 7\nlet view = n@ref\nlet f = func [view] () => (view, 9)\nlet result = f()\nrequire result.0 == 7 and result.1 == 9 else => $abort(\"result\")")]
    [InlineData("Option", "let n = 7\nlet view = n@ref\nlet f = func [view] () => Option.Some(view)\nlet result = f()\nmatch result\n    .Some(let item)\n        require item == 7 else => $abort(\"result\")\n    .None => $abort(\"none\")")]
    [InlineData("Input", "func read(n: ref/i32) -> i32\n    let values: [1 of ref/i32] = [n]\n    let f = func [values] () => values[0]\n    let result = f()\n    return result\nlet n = 7\nrequire read(n@ref) == 7 else => $abort(\"result\")")]
    [InlineData("FreshArgument", "var n = 7\nlet view = n@ref\nlet f = func [view] (other: ref/i32) => view\nvar other = 9\nlet result = f(other@ref)\nother = 11\nrequire result == 7 and other == 11 else => $abort(\"result\")")]
    public void ConcreteResultsKeepFixedExternalOrigins(string name, string source)
        => ScalarEmissionTest.EmitFixture("ClosureResultOrigin" + name, source, string.Empty);

    [Theory]
    [InlineData("var n = 7\nlet values: [1 of ref/i32] = [n@ref]\nlet f = func [values] () => values[0]\nlet result = f()\nn = 9\nrequire result == 7 else => $abort(\"result\")")]
    [InlineData("var n = 7\nlet f = func [n@ref] () => n\nlet result = f()\nn = 9\nrequire result == 7 else => $abort(\"result\")")]
    public void TheReturnedViewProtectsTheOwnerAfterTheLastClosureUse(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.Contains(c.Problems, x => x.Code.IsLoanConflict());
        Assert.DoesNotContain(c.Problems, x => x.Code == DiagnosticCode.Unsupported_Kd);
        Assert.False(c.Generate(TextWriter.Null));
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void ReturningAnExternalReferenceDoesNotRetainTheEnvironment()
        => NativeAllocationAudit.WriteFixture("ClosureResultOriginCleanup", "struct Item\n    public let id: i32 = 7\n    drop => Console.writeLine(\"drop\")\nlet owner = Item.init()@obj\nlet n = 7\nlet values: [1 of ref/i32] = [n@ref]\nlet f = func [values, owner@move] () => values[0]\nlet result = f@move()\nrequire result == 7 else => $abort(\"result\")", 1, 1, 20, "drop\n");

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void StoredObjectResultsKeepHeaderIdentityAndTheOwner()
        => NativeAllocationAudit.WriteFixture("ClosureResultOriginObject", "struct Item\n    public let id: i32 = 7\n    drop => Console.writeLine(\"drop\")\nlet owner = Item.init()@obj\nlet values: [1 of objref/Item] = [owner@objref]\nlet f = func [values] () => values[0]\nlet result = f()\nrequire result.id == 7 else => $abort(\"result\")", 1, 1, 20, "drop\n");

    // SPEC 15.8.2, 15.6.4, 7.7.3: a call's result over the closure's environment depends on the call receiver. Binding binds it with the
    // receiver's Origin (DECISIONS R4-M152), and the MIR judges it (MirBorrowsTest), so since the MIR decides acceptance (H5, R5-M182) each
    // program is accepted with no record and generated (1a, the owner's list of 2026-11-03; the old analysis's located Unsupported_Kd at the
    // call went with its gate): a borrow of an environment binding, through a reference receiver, a Reborrow through a captured exclusive
    // reference, a result beside a per-call input, a temporary closure, a Consuming call that moves a captured reference out, a returned
    // closure that borrows the environment, a call inside a closure argument (bound under its call's selection: F4) and a nested Closure's call
    // in its maker's body, each call's result bound or used.
    [Theory]
    [InlineData("let n = 7\nlet f = func [n] () => n@ref\nlet r = f()")]
    [InlineData("let n = 7\nlet f = func [n] () => n@ref\nlet g = f@ref\nlet r = g()")]
    [InlineData("var n = 7\nlet view = n@uniq\nlet f = func [view] () => view@follow@ref\nlet r = f()")]
    [InlineData("func pick(a: ref/i32, b: ref/i32) -> ref{a and b}/i32 => a\nlet n = 7\nlet f = func [n] (x: ref/i32) => pick(n@ref, x)\nlet m = 8\nlet r = f(m@ref)")]
    [InlineData("let n = 7\nlet r = (func [n] () => n@ref)()")]
    [InlineData("var n = 7\nlet view = n@uniq\nvar f = func [view] () => view\nlet r = f()")]
    [InlineData("func id<V>(x: V) -> V => x@move\nvar n = 7\nlet view = n@uniq\nvar f = func [view] () => id(view)\nlet r = f()")]
    [InlineData("func id<V>(x: V) -> V => x@move\nvar n = 7\nlet view = n@uniq\nvar f = func [view@move] () => id(view)\nlet r = f()")]
    [InlineData("var n = 7\nlet view = n@uniq\nlet take = func [view@move] () => view@move\nlet r = take@move()")]
    [InlineData("let n = 7\nlet outer = func [n] () => func [n@ref] () => n\nlet inner = outer()")]
    [InlineData("func apply(f: () -> i32) -> i32 => f()\nlet n: i32 = 4\nlet get = func [n] () => n@ref\nlet r = apply(func [get] () => get()@follow)")]
    [InlineData("var x: i32 = 1\nlet u = x@uniq\nvar outer = func [u] () -> i32\n    let i = func [u] () => u@move\n    let p = i@move()\n    p@follow = 2\n    return 0\n_ = outer()")]
    [InlineData("struct C {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\nfunc f(t: ref/i32, p: ref/i32) -> i32\n    let k = func [p] ()\n        var a: ref/i32 = p\n        var h: Option<C{origin x}> = .None\n        let z: ref{x}/i32 = p\n        a = z\n        return a\n    return 0\nlet n = 7\nlet r = f(n@ref, n@ref)\nlet c = C.init(func (v: ref/i32) -> i32 => 5)")] // l6-resolve: V (SPEC 15.3.6, 15.6.5, 15.8.2): a = (p and x), x an inferred region, and k's result is outlived by its sources
    public void AResultOverTheEnvironmentIsAccepted(string source)
    {
        Assert.Empty(DiagnosticCorpus.Check(source).Diagnostics);
        MinimalEmissionTest.GeneratedBodies(source, OutputKind.Application, accepted: true);
    }

    // SPEC 15.8.2, 15.3.6, 15.6.5 (rs-6g D-1; BU-303, O-766 (B), O-768 (a); labels rs-6j/attack-cyc5/labels.md, re-read V by O-768 (a)): a
    // Closure's result that names a raw anchor of its body through a meet (a call's result, `choose(u, y)`, or a `let` region's) gets no bound
    // from the anchor: a covariant position publishes the meet of the sources above the region (SourcesAbove, PLAN G2722), where a raw
    // Borrow the body forms gives no bound (15.8.2) and stands only where raw Borrows alone lead there, as the call's own region, and a
    // later bound on the anchor takes no part in its candidate (15.6.5). Each is accepted.
    [Theory]
    [InlineData("e3-meetcall-v", "struct C {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\nfunc choose<T>(x: ref/T, y: ref/T) -> ref{x and y}/T => x\nfunc clobber(a: i32) -> i32\n    var b: i32 = a * 3\n    var c: i32 = b + 1000\n    return b + c\nfunc f(w: ref/i32, y: ref/i32, p: raw/i32) -> ref{w}/i32\n    y outlives w\n    let c = func ()\n        var h: Option<C{origin x}> = .None\n        let k2: Option<ref{w}/ref{x}/i32> = .None\n        let k3: Option<ref{x}/ref{y}/i32> = .None\n        unsafe\n            let u = (*p)@ref\n            let b0: Option<ref{u}/ref{x}/i32> = .None\n            return choose(u, y)\n    let r: ref{w}/i32 = c()\n    return r\nfunc outer(y: ref/i32) -> i32\n    let short: i32 = 7\n    let d = f(short@ref, y, short@raw)\n    return d@follow\npublic func main()\n    let one: i32 = 1\n    let d1 = outer(one@ref)\n    let x1: i32 = clobber(11)\n    Console.writeLine(\"local7 \\(d1) \\(x1)\")\n")]
    [InlineData("e3-meetcall-i", "struct C {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\nfunc choose<T>(x: ref/T, y: ref/T) -> ref{x and y}/T => x\nfunc clobber(a: i32) -> i32\n    var b: i32 = a * 3\n    var c: i32 = b + 1000\n    return b + c\nfunc f(w: ref/i32, y: ref/i32, p: raw/i32) -> ref{y}/i32\n    y outlives w\n    let c = func ()\n        var h: Option<C{origin x}> = .None\n        let k2: Option<ref{w}/ref{x}/i32> = .None\n        let k3: Option<ref{x}/ref{y}/i32> = .None\n        unsafe\n            let u = (*p)@ref\n            let b0: Option<ref{u}/ref{x}/i32> = .None\n            return choose(u, y)\n    let r: ref{y}/i32 = c()\n    return r\nfunc outer(y: ref/i32) -> ref{y}/i32\n    let short: i32 = 7\n    return f(short@ref, y, short@raw)\npublic func main()\n    let one: i32 = 1\n    let d1 = outer(one@ref)\n    let x1: i32 = clobber(11)\n    Console.writeLine(\"local7 \\(d1@follow) \\(x1)\")\n")]
    [InlineData("e4-meetlet-v", "struct C {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\nfunc clobber(a: i32) -> i32\n    var b: i32 = a * 3\n    var c: i32 = b + 1000\n    return b + c\nfunc f(w: ref/i32, y: ref/i32, p: raw/i32) -> ref{w}/i32\n    y outlives w\n    let c = func ()\n        var h: Option<C{origin x}> = .None\n        let k2: Option<ref{w}/ref{x}/i32> = .None\n        let k3: Option<ref{x}/ref{y}/i32> = .None\n        unsafe\n            let u = (*p)@ref\n            let b0: Option<ref{u}/ref{x}/i32> = .None\n            let m: ref{u and y}/i32 = u\n            return m\n    let r: ref{w}/i32 = c()\n    return r\nfunc outer(y: ref/i32) -> i32\n    let short: i32 = 7\n    let d = f(short@ref, y, short@raw)\n    return d@follow\npublic func main()\n    let one: i32 = 1\n    let d1 = outer(one@ref)\n    let x1: i32 = clobber(11)\n    Console.writeLine(\"local7 \\(d1) \\(x1)\")\n")]
    [InlineData("e4-meetlet-i", "struct C {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\nfunc clobber(a: i32) -> i32\n    var b: i32 = a * 3\n    var c: i32 = b + 1000\n    return b + c\nfunc f(w: ref/i32, y: ref/i32, p: raw/i32) -> ref{y}/i32\n    y outlives w\n    let c = func ()\n        var h: Option<C{origin x}> = .None\n        let k2: Option<ref{w}/ref{x}/i32> = .None\n        let k3: Option<ref{x}/ref{y}/i32> = .None\n        unsafe\n            let u = (*p)@ref\n            let b0: Option<ref{u}/ref{x}/i32> = .None\n            let m: ref{u and y}/i32 = u\n            return m\n    let r: ref{y}/i32 = c()\n    return r\nfunc outer(y: ref/i32) -> ref{y}/i32\n    let short: i32 = 7\n    return f(short@ref, y, short@raw)\npublic func main()\n    let one: i32 = 1\n    let d1 = outer(one@ref)\n    let x1: i32 = clobber(11)\n    Console.writeLine(\"local7 \\(d1@follow) \\(x1)\")\n")]
    public void AResultMeetWithARawAnchorPublishesTheAnchorAsItself(string name, string source)
        => Assert.Equal($"{name}: ", $"{name}: {string.Join(" | ", DiagnosticCorpus.LocatedRecords(source))}");

    // Kept apart, not counted for G273 (PLAN G280; R4's G273 problem check K3). SPEC 15.8.2, 23.1.2 (DECISIONS R4-M152 P8, R5-M63): a
    // returned Closure literal that P8 fails, a maker's expression body at any nesting, keeps its definition: its record is at the literal,
    // as the block form's `return` places it, and the returned value stays callable, with no derived NotCallable_Kd or UnresolvedBinding_Kd
    // (review 2's B1: v2, a08, f03 = G273's p8_param_bad, f04, f07; each with its block-form twin). A reader reaching a closure through its
    // Type reads its definition (ClosureDef.Of), whatever its literal's creation outcome. The record is A5's one, at the literal in either
    // form (R7-O1 H; its twin at the literal or the block form's `return`, H5, R4-M108, went with Binding's). P8's relation is A5's
    // record, so Binding is complete, and P9 images the Closure's call result atom, a per-call Origin (SPEC 15.8.2), as its call's own
    // call result region in the calling body (B1; P9's Unbound image went with R7-O1 H): a value read in place, called after its `let` or
    // called directly (`outer(3)()`, whose inner call's result names that region, not the maker's atom: F1 is not reached) gives no
    // record beside the literal's (23.1.2; the direct call's located limit went with B1). Nor does the maker's parameter where its storage
    // ends: the Loan of the literal's `@ref` capture is in the returned value alone, and the failed relation passes none (15.6.5, 15.8.2).
    [Theory]
    [InlineData("let outer = func (x: i32) => func [x@ref] () => x\nlet a = outer(3)\nlet r = a()", "func [x@ref] () => x")]
    [InlineData("let outer = func (x: i32)\n    return func [x@ref] () => x\nlet a = outer(3)\nlet r = a()", "func [x@ref] () => x")]
    [InlineData(Inspect + "let outer = func (x: i32) => func [x@ref] () => x\nlet a = outer(3)\ninspect(a())", "func [x@ref] () => x")]
    [InlineData(Inspect + "let outer = func (x: i32)\n    return func [x@ref] () => x\nlet a = outer(3)\ninspect(a())", "func [x@ref] () => x")]
    [InlineData("let outer = func (x: i32) => func (y: i32) => func [y@ref] () => y\nlet m = outer(3)\nlet a = m(4)\nlet r = a()", "func [y@ref] () => y")]
    [InlineData(
        "let outer = func (x: i32)\n    return func (y: i32) => func [y@ref] () => y\nlet m = outer(3)\nlet a = m(4)\nlet r = a()",
        "func [y@ref] () => y")]
    [InlineData(
        "let outer = func (x: i32)\n    return func (y: i32)\n        return func [y@ref] () => y\nlet m = outer(3)\nlet a = m(4)\nlet r = a()",
        "func [y@ref] () => y")]
    [InlineData("let outer = func (x: i32) => func [x@ref] () => x\nlet r = outer(3)()", "func [x@ref] () => x")]
    [InlineData("let outer = func (x: i32)\n    return func [x@ref] () => x\nlet r = outer(3)()", "func [x@ref] () => x")]
    public void AFailedReturnedLiteralKeepsItsDefinitionPendingG280(string source, string literal, string? use = null)
        => Assert.Equal($"{Unsatisfied} {literal}" + (use is null ? string.Empty : $"; {use}"), Records(source));

    // DECISIONS R4-M152 (round 3, BU's re-check 2): a returned value P8 failed whose result is `ref/i32`, passed to a generic
    // `F is Callable<() -> i32>`, keeps beside the record at the literal an independent NoApplicableOverload_Kd, since a valid Closure of
    // that signature gets it too (dev had a derived NotCallable_Kd); the literal's record is A5's one (R7-O1 H; its twin at the `return`,
    // H5, R4-M108, went with Binding's).
    [Fact]
    public void AFailedReturnedLiteralsCallableUseKeepsItsIndependentRecord()
        => Assert.Equal(
            "UnsatisfiedOriginRelation_Kd func [x@ref] () => x; NoApplicableOverload_Kd apply(a@ref)",
            Records("func apply<F is Callable<() -> i32>>(f: ref/F) -> i32\n    return 0\nlet outer = func (x: i32)\n    return func [x@ref] () => x\n" +
                "let a = outer(3)\nlet r = apply(a@ref)"));

    // SPEC 7.7.4, 8.11, 23.1.2 (DECISIONS R4-M152, R5-M63 (1)): a use that reaches a returned literal P8 failed through its Type reads the
    // closure's definition, so the bare expression body gives its parenthesized and block twins' records: no TransferRequired_Kd with an
    // inapplicable Repair at a `() -> i32` parameter (review 3's h1, BU's d3), no InvalidConstraint_Kd from the failed-context walk, where
    // the literal keeps its signature (h4, d4, and eff1, whose MIR keeps its independent UnsatisfiedEffectBound_Kd). The literal's record
    // is A5's one (R7-O1 H; its twin at the literal or the block form's `return`, H0b §5.4, R4-M108, went with Binding's), and eff1's
    // UnsatisfiedEffectBound_Kd is published at `f@move` (R5-M184). B1 (C-488; SPEC 15.8.2, 15.6.4): P9 images the Closure's call result
    // atom in the environment's Borrow as the call's own call result region, which has no source: `apply(a)`'s Owned proof over it is
    // Unknown, never Refuted (8.3.1), so the candidate stays applicable (10.1) and the erasure's Constraint failure is recorded after
    // selection at the argument, `UnprovenConstraint_Kd a` (BU-107; R1-a reads the complete region at once; F's R1-a ruling 1 (e), the
    // Middle's agreement on C-488: dev's NoApplicableOverload_Kd at the call came from the maker's atom refuted at step 5, another body's
    // root there); `applyG(a@ref)`'s premise bound relates a region of the calling body, so it gives no record beside the literal's
    // (23.1.2; dev's located limit at `a@ref`, the view's row 9, went with B1).
    [Theory]
    [InlineData(Apply + Use + "    let outer = func (x: i32) => func [x@ref] () -> i32 => x@follow\n" + ApplyA, "func [x@ref] () -> i32 => x@follow", "UnprovenConstraint_Kd a", null)]
    [InlineData(Apply + Use + "    let outer = func (x: i32) => (func [x@ref] () -> i32 => x@follow)\n" + ApplyA, "(func [x@ref] () -> i32 => x@follow)", "UnprovenConstraint_Kd a", null)]
    [InlineData(Apply + Use + "    let outer = func (x: i32)\n        return func [x@ref] () -> i32 => x@follow\n" + ApplyA, "func [x@ref] () -> i32 => x@follow", "UnprovenConstraint_Kd a", null)]
    [InlineData(Apply + Use + "    let outer = func (x: i32) => func [x@ref] () => x@follow\n" + ApplyA, "func [x@ref] () => x@follow", "UnprovenConstraint_Kd a", null)]
    [InlineData(Apply + Use + "    let outer = func (x: i32)\n        return func [x@ref] () => x@follow\n" + ApplyA, "func [x@ref] () => x@follow", "UnprovenConstraint_Kd a", null)]
    [InlineData(Generic + Use + "    let outer = func (x: i32) => func [x@ref] () -> i32 => x@follow\n" + GenericA, "func [x@ref] () -> i32 => x@follow", null, null)]
    [InlineData(Generic + Use + "    let outer = func (x: i32) => (func [x@ref] () -> i32 => x@follow)\n" + GenericA, "(func [x@ref] () -> i32 => x@follow)", null, null)]
    [InlineData(Generic + Use + "    let outer = func (x: i32)\n        return func [x@ref] () -> i32 => x@follow\n" + GenericA, "func [x@ref] () -> i32 => x@follow", null, null)]
    [InlineData(Generic + Use + "    let outer = func (x: i32) => func [x@ref] () => x@follow\n" + GenericA, "func [x@ref] () => x@follow", null, null)]
    [InlineData(Generic + Use + "    let outer = func (x: i32)\n        return func [x@ref] () => x@follow\n" + GenericA, "func [x@ref] () => x@follow", null, null)]
    [InlineData(
        Confined + "    let outer = func (x: i32, item: Item) => func [item@move, x@ref] () -> i32 => item.value\n" + ConfinedF,
        "func [item@move, x@ref] () -> i32 => item.value",
        null,
        "f@move")]
    [InlineData(
        Confined + "    let outer = func (x: i32, item: Item)\n        return func [item@move, x@ref] () -> i32 => item.value\n" + ConfinedF,
        "func [item@move, x@ref] () -> i32 => item.value",
        null,
        "f@move")]
    public void AUseOfAFailedReturnedLiteralReadsItsDefinition(string source, string literal, string? use, string? effect)
    {
        var expected = $"{Unsatisfied} {literal}" +
            (use is null ? string.Empty : $"; {use}") +
            (effect is null ? string.Empty : $"; {nameof(DiagnosticCode.UnsatisfiedEffectBound_Kd)} {effect}");
        Assert.Equal(expected, Records(source));

        var c = VerifiedSpecExampleTest.Bind(source);
        c.Analyze();
        var effects = MirTargetSide.MirSide(c).Where(static x => x.Requirement?.Partition != DiagnosticPartition.Binding && x.Code == DiagnosticCode.UnsatisfiedEffectBound_Kd);
        Assert.Equal(effect is null ? [] : [effect], effects.Select(x => source.Substring(x.Node.Span.Start, x.Node.Span.Length)));
    }

    // SPEC 5.2.2, 15.8.2 (R7-O1 H; the Front's review C1; R7-M66 Open r01, closed by B1): a raw Place's Borrow `(*q)@ref` captured by a
    // returned literal is valid (its Origin is fitted to its destination and may be static); P8's BodyLocalIn leaves its Anchor out, so the
    // published result names the Closure's call result atom, which each call images as its own call result region in the calling body
    // (B1), and the use `applyG(a@ref)` relates that region there: accepted (dev's located limit at `a@ref`, the view's row 9, went).
    [Fact]
    public void ARawPlaceBorrowInAReturnedEnvironmentFitsItsUse()
        => Assert.Equal(
            string.Empty,
            Records(Generic + "func use(p: raw/i32)\n    let outer = func (q: raw/i32)\n        unsafe\n            let r = (*q)@ref\n" +
                "            return func [r] () -> i32 => r@follow\n    let a = outer(p)\n    let r = applyG(a@ref)\npublic func main() => ()\n"));

    // SPEC 15.8.2, 05:96, 15:914 (PLAN G1526 P2a; labels from SPEC b3ed3d884 before the runs, temp\g1526): a raw Borrow formed in a
    // Closure body is judged there as in its own body: a body-local source returned beside it stays Refuted at the returned value
    // (rwcr-i), and the raw Borrow returned under a written result is fitted to it, in a function (rw3) and in a Closure (rw3c).
    [Theory]
    [InlineData("rwcr-i", "func f(p: raw/i64, c: bool) -> i64\n    let g = func [p, c] ()\n        let local: i64 = 1\n        if c\n            unsafe => return (*p)@ref\n        return local@ref\n    let r = g()\n    return 0\nConsole.writeLine(\"ok\")\n", "UnsatisfiedOriginRelation_Kd: return local@ref")]
    [InlineData("rw3", "func f(p: raw/i64, x: ref/i64) -> ref{x}/i64\n    unsafe\n        return (*p)@ref\nConsole.writeLine(\"ok\")\n", "")]
    [InlineData("rw3c", "func f(p: raw/i64) -> i64\n    let g = func [p] (x: ref/i64) -> ref{x}/i64\n        unsafe\n            return (*p)@ref\n    return 0\nConsole.writeLine(\"ok\")\n", "")]
    public void ARawBorrowIsJudgedInTheBodyThatFormsIt(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program, records);

    // SPEC 7.7.2, 11.3, 15.6.5 (PLAN G3509; class 1): a Borrow of a static var's `storage` that a Closure in the accessor forms (here a match's
    // binding) is bounded by that Closure's body as a Borrow of a local of it is, so a result that keeps it is refused at its source, in a
    // getter (match-i), a setter (set-i), a Closure inside the Closure (nested-i) or as the capture of the Closure it returns (closure-i). A
    // result that copies the value (match-v), a Borrow kept within the forming body (nested-v) and the accessor's own Borrow, captured and
    // returned, that ends before the write (capture-v) are accepted.
    [Theory]
    [InlineData("match-i", "group G\n    public var n: i32 = 4\n        get()\n            let c = func [] ()\n                match storage\n                    let q => return q\n            let p = c()\n            storage = 5\n            return p@follow\npublic func main() => Console.writeLine(\"\\(G.n)\")\n", "UnsatisfiedOriginRelation_Kd: let q => return q")]
    [InlineData("match-v", "group G\n    public var n: i32 = 4\n        get()\n            let c = func [] () -> i32\n                match storage\n                    let q => return q@follow\n            let p = c()\n            storage = 5\n            return p\npublic func main() => Console.writeLine(\"\\(G.n)\")\n", "")]
    [InlineData("nested-i", "group G\n    public var n: i32 = 4\n        get()\n            let c = func [] ()\n                let d = func [] ()\n                    match storage\n                        let q => return q\n                return d()\n            let p = c()\n            storage = 5\n            return p@follow\npublic func main() => Console.writeLine(\"\\(G.n)\")\n", "UnsatisfiedOriginRelation_Kd: let q => return q")]
    [InlineData("nested-v", "group G\n    public var n: i32 = 4\n        get()\n            let c = func [] () -> i32\n                match storage\n                    let q\n                        let d = func [q] () -> i32 => q@follow\n                        return d()\n            let p = c()\n            storage = 5\n            return p\npublic func main() => Console.writeLine(\"\\(G.n)\")\n", "")]
    [InlineData("set-i", "group G\n    public var n: i32 = 4\n        get\n        set(value: i32)\n            let c = func [] ()\n                match storage\n                    let q => return q\n            let p = c()\n            storage = 5\n            storage = p@follow\npublic func main() => G.n = 1\n", "UnsatisfiedOriginRelation_Kd: let q => return q")]
    [InlineData("closure-i", "group G\n    public var n: i32 = 4\n        get\n        set(value: i32)\n            let c = func [] ()\n                match storage\n                    let q => return func [q] () -> i32 => q@follow\n            let g = c()\n            storage = 5\n            storage = g()\npublic func main() => G.n = 1\n", "UnsatisfiedOriginRelation_Kd: let q => return func [q] () -> i32 => q@follow")]
    [InlineData("capture-v", "group G\n    public var n: i32 = 4\n        get\n        set(value: i32)\n            let r = storage@ref\n            let c = func [r] () => r\n            let p = c()\n            let v = p@follow\n            storage = v + value\npublic func main() => G.n = 1\n", "")]
    public void ABorrowOfAccessorStorageIsJudgedInTheBodyThatFormsIt(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program, records);

    // B1 (C-488's coverage rows B6, B7; SPEC 15.8.2, 15.6.4, 15.2.3, 10.1, 23.1.2; the owner's O-523 (a)): each call of a maker images its
    // per-call result Origin as its own region, so a holder fitted twice is a fit that holds (f_raw_two, valid; f_g_var and f_g_twice give
    // the literal's record alone). The region has no source: through a `let` holder or as a direct argument, `apply`'s erasure is Unknown,
    // the candidate applicable and the Constraint failure recorded at the argument (d_raw_let, d_direct, d_raw_direct; R1-a); with two
    // candidates no one is strictly best (x_pair_let: AmbiguousBinding_Kd; dev accepted it, the maker's atom refuting the erasure). A `var`
    // holder is the same (d_var, d_raw_var): selection reads no Origin (SPEC 10.1, the owner's O-1228 (A)), so the later assignments that can
    // still refute the region decide no candidate, and the selected one owes the Owned environment (SPEC 7.7.4), recorded at the argument with
    // the capture and its Origins; before, PLAN G1030's located limit there. The same in a nested Closure that calls
    // the maker through a captured reference (b_nested_call, b_raw_nested_call: the Constraint failure at the argument, not dev's
    // NoApplicableOverload_Kd at the call); the raw family's value used by a generic borrow in a nested Closure or after a move to another
    // `let` is accepted (b_raw_nested_gen, b_raw_move: valid, dev's located limit at the use; R7-M66 Open r01's class).
    [Theory]
    [InlineData("f_raw_two", Generic + RawUse + RawMaker + "    var a = outer(p)\n    a = outer(p)\n    let s = applyG(a@ref)\n" + MainUnit, "")]
    [InlineData("f_g_var", Generic + Use + FailMaker + "    var a = outer(3)\n    a = outer(4)\n    let r = applyG(a@ref)\n" + MainUnit, Unsatisfied + " " + FailLiteral)]
    [InlineData("f_g_twice", Generic + Use + FailMaker + "    let a = outer(3)\n    let b = outer(4)\n    let r = applyG(a@ref)\n    let t = applyG(b@ref)\n" + MainUnit, Unsatisfied + " " + FailLiteral)]
    [InlineData("d_raw_let", Apply + RawUse + RawMaker + "    let a = outer(p)\n    let r = apply(a)\n" + MainUnit, "UnprovenConstraint_Kd a")]
    [InlineData("d_direct", Apply + Use + FailMaker + "    let r = apply(outer(3))\n" + MainUnit, Unsatisfied + " " + FailLiteral + "; UnprovenConstraint_Kd outer(3)")]
    [InlineData("d_raw_direct", Apply + RawUse + RawMaker + "    let r = apply(outer(p))\n" + MainUnit, "UnprovenConstraint_Kd outer(p)")]
    [InlineData("x_pair_let", "func run(f: () -> i32) -> i32 => 0\nfunc run<F>(f: F) -> i32 => 1\n" + RawUse + RawMaker + "    let a = outer(p)\n    let n = run(a)\n" + MainUnit, "AmbiguousBinding_Kd run(a)")]
    [InlineData("d_var", Apply + Use + FailMaker + "    var a = outer(3)\n    let r = apply(a)\n" + MainUnit, Unsatisfied + " " + FailLiteral + "; UnprovenConstraint_Kd a")]
    [InlineData("d_raw_var", Apply + RawUse + RawMaker + "    var a = outer(p)\n    let r = apply(a)\n" + MainUnit, "UnprovenConstraint_Kd a")]
    [InlineData("b_nested_call", Apply + Use + FailMaker + "    let g = func [outer@ref] () -> i32 => apply(outer(3))\n    let n = g()\n" + MainUnit, Unsatisfied + " " + FailLiteral + "; UnprovenConstraint_Kd outer(3)")]
    [InlineData("b_raw_nested_call", Apply + RawUse + RawMaker + "    let g = func [outer@ref, p] () -> i32 => apply(outer(p))\n    let n = g()\n" + MainUnit, "UnprovenConstraint_Kd outer(p)")]
    [InlineData("b_raw_nested_gen", Generic + RawUse + RawMaker + "    let g = func [outer@ref, p] () -> i32\n        let a = outer(p)\n        return applyG(a@ref)\n    let n = g()\n" + MainUnit, "")]
    [InlineData("b_raw_move", Generic + RawUse + RawMaker + "    let a = outer(p)\n    let b = a@move\n    let r = applyG(b@ref)\n" + MainUnit, "")]
    public void AMakersCallResultIsItsCallsOwnRegion(string form, string source, string records)
        => Assert.Equal($"{form}: {records}", $"{form}: {Records(source)}");

    // SPEC 15.6.4 step 3, 15.3.3, 8.1.1 (PLAN G1988; DECISIONS R7-M307; labels `artifacts/units/g1982/labels*.txt`, from SPEC before the
    // runs): a raw Borrow left out of a Closure's published result makes the call's result name the call's own region, and the call proves
    // what that result's Type needs of it, its clause (`c outlives x`) or its borrow layer, as a named callee's call does. Each `-i` was
    // accepted before R7-M307 (fail-first): the view the caller put in at the region came out at `x`, wr7-i's its own local; the record is
    // at the call, whose relation fails. The region through a `let`, a Tuple part, a pattern, a maker's Closure and a nested body, with the
    // twin whose `a` outlives `x`; the guards relate the region to nothing (ok9-v, dir8-v), to the function's own result Origin (ok9b-v), to
    // itself (rr8-v, rrk-v, and rrk-i, whose record is the launder's alone) or at a parameter of the Type (gr6, ir6), and hold it at the
    // shorter end (sh13-v, sho13-v). wrw and rcl hold the result in a `var`, whose own regions its declaration relates (PLAN G1995, R7-M310).
    // A later use that puts a region with no source above the raw Borrow gives nothing, one region or two in a cycle (lay9-one-v, lay9-cyc-v;
    // SPEC 15.6.5, 15.8.2; PLAN G2722).
    [Theory]
    [InlineData("wr6-i", Related + RelatedUse + RawRelated + LaunderA, UnprovenMaker)]
    [InlineData("wr6-v", Related + RelatedOutlives + RawRelated + LaunderA, "")]
    [InlineData("wr7-i", Related + "func f(x: ref/i32, p: raw/i32) -> ref{x}/i32\n    let own: i32 = 7\n" + RawRelated + "    let t = mk()\n" + Launder + "    return k(own@ref)\n" + MainUnit, "UnsatisfiedOriginRelation_Kd: let t = mk()")]
    [InlineData("wr7-v", Related + "func f(x: ref/i32, p: raw/i32) -> ref{x}/i32\n    let own: i32 = 7\n" + RawRelated + "    let t = mk()\n" + Launder + "    return k(x)\n" + MainUnit, "")]
    [InlineData("tup8-i", Related + RelatedUse + RawTuple, "UnprovenOriginRelation_Kd: let t = mk().0")]
    [InlineData("tup8-v", Related + RelatedOutlives + RawTuple, "")]
    [InlineData("opt8-i", Related + RelatedUse + RawOption, UnprovenMatch)]
    [InlineData("opt8-v", Related + RelatedOutlives + RawOption, "")]
    [InlineData("lay9-i", RawLayer + RelatedUse + RawLayerUse, UnprovenMatch)]
    [InlineData("lay9-v", RawLayer + RelatedOutlives + RawLayerUse, "")]
    [InlineData("lay9-one-v", "struct C {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\nstruct E {origin a}\n    Self is Copy\n    public let p: Option<ref{a}/i32>\n    public init(p: Option<ref{a}/i32>) => self.p = p\nfunc lay<T>(v: T, x: ref/i32) -> Option<ref{x}/T> => .None\nfunc f(a: ref/i32, x: ref/i32, p: raw/i32) -> ref{x}/i32\n    a outlives x\n    let mk = func [x, p] ()\n        var h: Option<C{origin hx}> = .None\n        unsafe\n            let u = (*p)@ref\n            let b0: Option<ref{u}/ref{hx}/i32> = .None\n            return lay(E.init(.Some(u)), x)\n    match mk()\n        .Some(let e)\n            let k = func [e] (z: ref{e.a}/i32) -> ref{x}/i32 => z\n            return k(a)\n        .None => return x\n\npublic func main() => ()\n", "")]
    [InlineData("lay9-cyc-v", "struct C {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\nstruct E {origin a}\n    Self is Copy\n    public let p: Option<ref{a}/i32>\n    public init(p: Option<ref{a}/i32>) => self.p = p\nfunc lay<T>(v: T, x: ref/i32) -> Option<ref{x}/T> => .None\nfunc f(a: ref/i32, x: ref/i32, p: raw/i32) -> ref{x}/i32\n    a outlives x\n    let mk = func [x, p] ()\n        var h: Option<C{origin hx}> = .None\n        var g: Option<C{origin gz}> = .None\n        unsafe\n            let u = (*p)@ref\n            let c1: Option<ref{gz}/ref{hx}/i32> = .None\n            let c2: Option<ref{hx}/ref{gz}/i32> = .None\n            let b0: Option<ref{u}/ref{hx}/i32> = .None\n            return lay(E.init(.Some(u)), x)\n    match mk()\n        .Some(let e)\n            let k = func [e] (z: ref{e.a}/i32) -> ref{x}/i32 => z\n            return k(a)\n        .None => return x\n\npublic func main() => ()\n", "")]
    [InlineData("mak9-i", Related + RelatedUse + RawMaking, UnprovenMaker)]
    [InlineData("mak9-v", Related + RelatedOutlives + RawMaking, "")]
    [InlineData("cb9-i", Related + RelatedUse + RawNested, UnprovenMaker)]
    [InlineData("cb9-v", Related + RelatedOutlives + RawNested, "")]
    [InlineData("wrw-i", Related + RelatedUse + RawRelated + HeldInVar, "UnprovenOriginRelation_Kd: return k(a)")]
    [InlineData("wrw-v", Related + RelatedOutlives + RawRelated + HeldInVar, "")]
    [InlineData("rcl-i", Related + RelatedUse + SafeRelated + HeldInVar, "UnprovenOriginRelation_Kd: return k(a)")]
    [InlineData("rcl-v", Related + RelatedOutlives + SafeRelated + HeldInVar, "")]
    [InlineData("ok9-v", Related + "func f(x: ref/i32, p: raw/i32) -> i32\n" + RawRelated + "    let t = mk()\n    let u = t\n    match u.q\n        .Some(let q) => return q@follow\n        .None => return 0\n" + MainUnit, "")]
    [InlineData("ok9b-v", Related + "func f(x: ref/i32, p: raw/i32) -> D{b: x}\n" + RawRelated + "    return mk()\n" + MainUnit, "")]
    [InlineData("dir8-v", Related + RelatedOutlives + RawRelated + "    let t = mk()\n    return x\n" + MainUnit, "")]
    [InlineData("rr8-v", Related + RelatedOutlives + RawBoth + "    let u: ref{t.b}/i32 = x\n    return x\n" + MainUnit, "")]
    [InlineData("rrk-v", Related + "func f(x: ref/i32, y: ref/i32, p: raw/i32) -> i32\n" + RawBoth + "    let k = func [t] (z: ref{t.b}/i32) -> i32 => z@follow\n    return k(y)\n" + MainUnit, "")]
    [InlineData("rrk-i", Related + RelatedUse + RawBoth + Launder + "    return k(a)\n" + MainUnit, "UnprovenOriginRelation_Kd: return k(a)")]
    [InlineData("gr6-i", Related + TakesRelated + RelatedUse + RawRelated + "    return go(mk(), a)\n" + MainUnit, "UnprovenOriginRelation_Kd: return go(mk(), a)")]
    [InlineData("gr6-v", Related + TakesRelated + RelatedOutlives + RawRelated + "    return go(mk(), a)\n" + MainUnit, "")]
    [InlineData("ir6-i", Related + RelatedUse + RawRelated + "    let h: Option<D{a: origin wa, b: origin wb}> = .None\n    return (func [] (t: D{a: wa, b: wb}, z: ref{wa}/i32) -> ref{wb}/i32 => z)(mk(), a)\n" + MainUnit, "UnprovenOriginRelation_Kd: *")]
    [InlineData("ir6-v", Related + RelatedOutlives + RawRelated + "    let h: Option<D{a: origin wa, b: origin wb}> = .None\n    return (func [] (t: D{a: wa, b: wb}, z: ref{wa}/i32) -> ref{wb}/i32 => z)(mk(), a)\n" + MainUnit, "")]
    [InlineData("sh13-v", "func f(x: ref/i32, p: raw/ref{x}/i32) -> i32\n    let mk = func [p] ()\n        unsafe => return (*p)@ref\n    let t = mk()\n    let u = t@follow\n    return u@follow\n" + MainUnit, "")]
    [InlineData("sho13-v", "func f(x: ref/i32, y: ref/i32, p: raw/ref{x}/i32) -> ref{y}/ref{x}/i32\n    let mk = func [p] ()\n        unsafe => return (*p)@ref\n    return mk()\n" + MainUnit, "")]
    public void AClosureCallProvesWhatItsResultNeedsOfTheCallsRegion(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program, records);

    // SPEC 7.7.3, 23.1.2 (DECISIONS R4-M152): the receiver classification reads a nested Closure's definition, so a nested literal whose
    // erasure fails (its creation failed) still makes its maker Exclusive through its `n@uniq` capture: `c()` through a `let` is
    // InvalidAssignment_Kd at `c`, the independent record its created twin has (BU's zz3_n2 and zz3_n2ok).
    [Theory]
    [InlineData(
        "func run(f: () -> ()) => f()\n" + NestedUniq + "        run(func [n@uniq] () => ())\n" + NestedCall,
        "UnprovenConstraint_Kd func [n@uniq] () => (); InvalidAssignment_Kd c")]
    [InlineData(NestedUniq + "        let k = func [n@uniq] () => ()\n        k()\n" + NestedCall, "InvalidAssignment_Kd c")]
    public void ANestedClosureWhoseCreationFailedStillClassifiesItsMaker(string source, string records)
    {
        Assert.Equal(records, Records(source));
    }

    // SPEC 15.8.2, 13.5.6 (DECISIONS R4-M152): a Closure literal's own temporary is its ClosureValueSlot atom, the receiver Origin ρ of a
    // call on the literal, so a Borrow of it kept past its statement is the Loan conflict at its storage end (its slot 0 read as the
    // literal's parameter); used within its statement it is valid. Since the MIR decides (H5, R5-M182), the one record is A5's, at the
    // temporary whose storage ends (the old analysis placed it at the statement).
    [Theory]
    [InlineData(Inspect + "func same<T>(x: ref/T) -> ref{x}/T => x\nlet n: i32 = 1\nlet r = same((func [n] () => n)@ref)\ninspect(r()@ref)", "ComparisonLoanConflict_Kd (func [n] () => n)")]
    [InlineData(Inspect + "let n: i32 = 1\ninspect((func [n] () => n)@ref()@ref)", "")]
    public void AClosureLiteralsTemporaryIsItsReceiverAtom(string source, string records)
    {
        var found = DiagnosticCorpus.Check(source).Diagnostics.Select(x => $"{x.Code} {source.Substring(x.Span!.Value.Start, x.Span.Value.Length)}");
        Assert.Equal(records, string.Join("; ", found));
    }

    [Fact]
    public void CommonFunctionErasureCannotHideAnExternalOrigin()
    {
        var c = MinimalEmissionTest.Analyze(Captured + "let erased: () -> ref/i32 = f\nerased()");
        Assert.False(c.Binding.Result.IsComplete);
        Assert.False(c.Generate(TextWriter.Null));
    }

    // SPEC 7.7.4, 15.6.1, 23.1: a common Function value cannot return a borrow of its hidden environment receiver, so the erasure of
    // a closure whose result borrows its environment is one UnprovenOriginContract_Kd at the converted value, whose longer end is the
    // closure display "call receiver", related at the anonymous function's header. It was displayed as a borrow of the closure's text.
    [Theory]
    [InlineData("    let n = 7\n    let f = func [n] () => n@ref\n    let e: () -> ref/i32 = f\n", "f")]
    [InlineData("    let text = \"abc\"\n    let f = func [text@move] () => text@ref\n    let e: () -> ref/string = f@move\n", "f@move")]
    public void AnErasedResultCannotBorrowTheCallReceiver(string body, string text)
    {
        var source = "public func main() -> ()\n" + body;
        var output = DiagnosticCorpus.Check(source);
        var error = Assert.Single(output.Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.UnprovenOriginContract_Kd), text), (error.Code, error.Span is { } span ? source.Substring(span.Start, span.Length) : string.Empty));
        var header = Assert.Single(error.Related!, static x => x.Role == "origin").Span!.Value;
        Assert.StartsWith("func [", source.Substring(header.Start, header.Length), StringComparison.Ordinal);
        Assert.EndsWith("] ()", source.Substring(header.Start, header.Length), StringComparison.Ordinal);
        Assert.Equal("A common Function value cannot return a borrow of its hidden environment receiver (SPEC 7.7.4)", error.Note);
        var result = new DiagnosticResult(output.Diagnostics, output.Sources);
        var console = new DiagnosticContractTest.DiagnosticConsole();
        new Kimigayo(console).Render(result, string.Empty);
        Assert.Contains("the result requires the closure's call receiver outlives static, which is not proven", console.Text, StringComparison.Ordinal);
        var json = JsonSerializer.Serialize(result, DiagnosticJsonContext.Default.DiagnosticResult);
        Assert.Contains("{\"name\":\"longer\",\"kind\":\"Origin\",\"value\":\"call receiver\",\"elided\":false,\"origin\":\"closure\"}", json, StringComparison.Ordinal);
    }

    [Fact]
    public void AReturnedViewCannotOutliveItsExternalOwner()
    {
        var c = MinimalEmissionTest.Analyze("func bad() -> ref{static}/i32\n    let n = 7\n    let values: [1 of ref/i32] = [n@ref]\n    let f = func [values] () => values[0]\n    return f()\nbad()");
        // Binding judges no body relation, so it is complete (R7-O1 H, F-H1-5); A5's record rejects the program and nothing is generated.
        Assert.True(c.Binding.Result.IsComplete);
        Assert.Contains(c.Problems, static x => x.Code == DiagnosticCode.UnsatisfiedOriginRelation_Kd);
        Assert.DoesNotContain(c.Binding.Issues, x => x.Failure == BindingRequirement.Unsupported);
        Assert.False(c.Generate(TextWriter.Null));
    }

    // SPEC 15.4.3, 7.7.1, 14.4: a written result over an input's Origin, the input's Type written or not; an omitted one names no nested Origin of an input, so it is
    // `static`; and two function values of one Function Type join.
    [Theory]
    [InlineData("no-type-v", "func run(n: ref/i32) -> i32\n    let values: Array<ref{n}/i32> = [n]\n    let f: (ref/Array<ref{n}/i32>) -> ref/ref{n}/i32 = func (v) -> ref/ref{n}/i32 => v[0]@ref\n    return f(values)@follow@follow\n", "")]
    [InlineData("written-v", "func use {origin a} (n: ref{a}/i32, f: (ref/ref{a}/i32) -> ref/ref{a}/i32) -> i32 => f(n@ref)@follow@follow\nfunc run(n: ref/i32) -> i32 => use(n, func (v: ref/ref{n}/i32) -> ref/ref{n}/i32 => v)\n", "")]
    [InlineData("item-v", "func at {origin a} (v: ref/Array<ref{a}/i32>) -> ref/ref{a}/i32 => v[0]@ref\nfunc run(n: ref/i32) -> i32\n    let values: Array<ref{n}/i32> = [n]\n    let f: (ref/Array<ref{n}/i32>) -> ref/ref{n}/i32 = at\n    return f(values)@follow@follow\n", "")]
    [InlineData("omitted-is-static-i", "func go()\n    let same: (Option<ref/i32>) -> Option<ref/i32> = func [] (o) => o\n", "UnprovenOriginRelation_Kd: let same: (Option<ref/i32>) -> Option<ref/i32> = func [] (o) => o")]
    [InlineData("named-v", "func go(r: ref/i32)\n    let same: (Option<ref{r}/i32>) -> Option<ref{r}/i32> = func [] (o) => o\n", "")]
    [InlineData("join-v", OriginRedesignTest.TokenStruct + "struct Parser\n    var on: (Token) -> ()\n    public init(on: (Token) -> ()) => self.on = on@move\nfunc pick(loud: bool, a: (Token) -> (), b: (Token) -> ()) -> (Token) -> () => if loud => a@move else => b@move\nfunc go() -> Parser => Parser.init(pick(true, func [] (t) => (), func [] (t: Token) => ()))\n", "")]
    public void AResultNamesItsInputsOrigins(string name, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(name, program + "public func main() => ()\n", records);

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmBindingAnalysisAndEmissionReuseFixedContracts()
    {
        var c = MinimalEmissionTest.Analyze(Captured + "let result = f()\nrequire result == 7 else => $abort(\"result\")");
        var expected = CompilationTestHelper.WriteIr(c);
        var valid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete));
        Assert.True(c.Binding.CheckStartup(OutputKind.Application).IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Analyze().IsVerified));
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Generate(TextWriter.Null)));
        Assert.True(valid);
        Assert.Equal(expected, CompilationTestHelper.WriteIr(c));
    }

    // A program's published records in source order, each as its code and its span's text.
    private static string Records(string source)
        => string.Join("; ", ContextualCaptureTest.PublishedRecords(source).OrderBy(static x => x.Span.Start)
            .Select(x => $"{x.Code} {source.Substring(x.Span.Start, x.Span.Length)}"));
}
