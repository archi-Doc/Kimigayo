// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Xunit;

namespace XunitTest;

// SPEC 23.1.2: a check that rests on a failed declaration is a derived problem. A call whose candidate or selected target is
// in a failed declaration, and the Property proof of a member whose declaration context failed, name that declaration as
// their prerequisite and are suppressed by its published Error, while independent problems stay visible.
public sealed class FailedDeclarationUseTest
{
    [Theory]
    [InlineData("func add(a: i32) -> i32 => a\nfunc add(a: i32) -> i32 => a\npublic func main()\n    let x = add(1)\n", nameof(DiagnosticCode.DuplicateBinding_Kd))]
    [InlineData("struct Kimi\n    public var v: i32 = 0\npublic func main()\n    let k = Kimi.init()\n", nameof(DiagnosticCode.DuplicateBinding_Kd))]
    [InlineData("open struct Base\n    public var a: i32 = 0\n    public struct Node\n        public var v: i32 = 0\nstruct Derived: Base\n    public var b: i32 = 0\n    public struct Node\n        public var w: i32 = 0\npublic func main()\n    let x: i32 = 1\n", nameof(DiagnosticCode.DuplicateBinding_Kd))]
    // A parameter whose Origin names nothing keeps the candidate pending at each call, which published UnprovenConstraint_Kd at the
    // call beside the declaration's record.
    [InlineData("func read(p: ref/uniq{nosuch.at}/i32) -> i32 => p@follow@follow\npublic func main()\n    var a = 1\n    let t = (a@uniq, 2)\n    let x = read(t.0@ref)\n", nameof(DiagnosticCode.InvalidOriginBinding_Kd))]
    [InlineData("func total<V>(d: ref/Dictionary<i32, ref{nosuch.at}/V>) -> i32 => d.length\npublic func main()\n    var a = 1\n    let entries = [7: a@ref]\n    let n = total(entries@ref)\n", nameof(DiagnosticCode.InvalidOriginBinding_Kd))]
    // m1's store without its clause: its valid twin reports the store's append, which reads the failed clause's resting slot directly
    // in the program, so it rests there (DECISIONS Q13 rule W, PLAN G739).
    [InlineData("struct V<T> {origin source}\n    public let value: ref{source}/T\n    public init(value: ref{source}/T) => self.value = value\nfunc identity {origin r} (x: V<i32>) -> V<i32>{r}\n    r outlives x.source and\n    return x@move\nfunc user(y: V<i32>) -> i32\n    let z = identity(y@move)\n    let k: i32 = z.value@follow\n    return k\nfunc pass(y: V<i32>) -> V<i32>{y.source}\n    return identity(y@move)\nfunc store(y: V<i32>, sink: uniq/Array<V<i32>>) => sink@follow.append(identity(y@move))\npublic func main() => ()\n", nameof(DiagnosticCode.MissingSyntax_Kd))]
    // PLAN G2166 (SPEC 23.1.2, 15.3.6): a local whose initializer failed gives each Origin its written Type omits the Unbound
    // image of its region, resting on the initializer, so a relation over it adds no record (xV `var` slot, vL `let`, vProj a projection,
    // vRef a borrow layer: dev added UnprovenOriginRelation_Kd at the Closure's `=> w`); with a valid initializer (vRefOk) the relation
    // keeps its own record, and where the initializer is a call that gives x no candidate (vOk, and by a function) it meets a limit (R7-M946). Binding's readers rest on the image's cause, for a local whose declaration was begun (owB, `C{x}`) as for one
    // whose was not (owU): the Owned judgment at the call adds no UnprovenConstraint_Kd, which owB kept while a begun declaration's image
    // had no cause (owBOk: a valid initializer keeps it).
    [InlineData("struct C {origin s}\n    public var v: Option<ref{s}/i32>\n    public init() => self.v = .None\nfunc f(r: ref/i32, v: ref/i32) -> ref{r}/i32\n    var t: C{origin x} = nosuch()\n    let g = func [t@move] (w: ref{x and r}/i32) -> ref{r}/i32 => w\n    return g(v)\npublic func main() => ()\n", nameof(DiagnosticCode.UnresolvedBinding_Kd))]
    [InlineData("struct C {origin s}\n    public var v: Option<ref{s}/i32>\n    public init() => self.v = .None\nfunc f(r: ref/i32, v: ref/i32) -> ref{r}/i32\n    let t: C{origin x} = nosuch()\n    let g = func [t@move] (w: ref{x and r}/i32) -> ref{r}/i32 => w\n    return g(v)\npublic func main() => ()\n", nameof(DiagnosticCode.UnresolvedBinding_Kd))]
    [InlineData("struct C {origin s}\n    public var v: Option<ref{s}/i32>\n    public init() => self.v = .None\nfunc f(r: ref/i32, v: ref/i32) -> ref{r}/i32\n    var t: C = nosuch()\n    let g = func (w: ref{t.s and r}/i32) -> ref{r}/i32 => w\n    return g(v)\npublic func main() => ()\n", nameof(DiagnosticCode.UnresolvedBinding_Kd))]
    [InlineData("func f(r: ref/i32, v: ref/i32) -> ref{r}/i32\n    let k: ref/i32 = nosuch()\n    let g = func (w: ref{k and r}/i32) -> ref{r}/i32 => w\n    return g(v)\npublic func main() => ()\n", nameof(DiagnosticCode.UnresolvedBinding_Kd))]
    [InlineData("struct C {origin s}\n    public var v: Option<ref{s}/i32>\n    public init() => self.v = .None\nfunc f(r: ref/i32, v: ref/i32) -> ref{r}/i32\n    var t: C{origin x} = C.init()\n    let g = func [t@move] (w: ref{x and r}/i32) -> ref{r}/i32 => w\n    return g(v)\npublic func main() => ()\n", nameof(DiagnosticCode.Unsupported_Kd))]
    [InlineData("struct C {origin s}\n    public var v: Option<ref{s}/i32>\n    public init() => self.v = .None\nfunc mk {origin s} () -> C{s} => C{s}.init()\nfunc f(r: ref/i32, v: ref/i32) -> ref{r}/i32\n    var t: C{origin x} = mk()\n    let g = func [t@move] (w: ref{x and r}/i32) -> ref{r}/i32 => w\n    return g(v)\npublic func main() => ()\n", nameof(DiagnosticCode.Unsupported_Kd))]
    [InlineData("func f(r: ref/i32, v: ref/i32) -> ref{r}/i32\n    let k: ref/i32 = r\n    let g = func (w: ref{k and r}/i32) -> ref{r}/i32 => w\n    return g(v)\npublic func main() => ()\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd))]
    [InlineData("struct C {origin s}\n    public var v: Option<ref{s}/i32>\n    public init() => self.v = .None\nfunc own<T is Owned>(x: T) -> i32\n    return 0\nfunc f() -> i32\n    var t: C{origin x} = nosuch()\n    return own(t@move)\npublic func main() => ()\n", nameof(DiagnosticCode.UnresolvedBinding_Kd))]
    [InlineData("struct C {origin s}\n    public var v: Option<ref{s}/i32>\n    public init() => self.v = .None\nfunc own<T is Owned>(x: T) -> i32\n    return 0\nfunc f() -> i32\n    var t: C = nosuch()\n    return own(t@move)\npublic func main() => ()\n", nameof(DiagnosticCode.UnresolvedBinding_Kd))]
    [InlineData("struct C {origin s}\n    public var v: Option<ref{s}/i32>\n    public init() => self.v = .None\nfunc own<T is Owned>(x: T) -> i32\n    return 0\nfunc f() -> i32\n    var t: C{origin x} = C.init()\n    return own(t@move)\npublic func main() => ()\n", nameof(DiagnosticCode.UnprovenConstraint_Kd))]
    // PLAN G2165 (SPEC 23.1.2, 15.2.1): a written Origin outside a named function's header that names a value whose Type source failed
    // with a reported record rests on that source, as a value use does (dev added InvalidOriginBinding_Kd at the name): a local whose
    // initializer failed (xF), through a meet (rp), a projection (ts) or a Type argument (targf), and a parameter whose written Type failed,
    // named in a body local, an accessor's, or an accessor's header (a getter's `self`). A local whose Type is formed and has no borrow
    // Origin keeps its own record
    // (xI), and one whose written Type is formed selects its Origin (xFw).
    [InlineData("func k(p: ref/i32, n: ref/i32) -> i32\n    n outlives p\n    let t = nosuch(p)\n    let r = t\n    let m: ref{r}/i32 = n\n    return m@follow\npublic func main() => ()\n", nameof(DiagnosticCode.UnresolvedBinding_Kd))]
    [InlineData("func k(p: ref/i32, n: ref/i32) -> i32\n    n outlives p\n    let t = nosuch(p)\n    let r = t\n    let m: ref{r and p}/i32 = n\n    return m@follow\npublic func main() => ()\n", nameof(DiagnosticCode.UnresolvedBinding_Kd))]
    [InlineData("struct C {origin s}\n    public var v: Option<ref{s}/i32>\n    public init() => self.v = .None\nfunc k(p: ref/i32, n: ref/i32) -> i32\n    n outlives p\n    let t = nosuch(p)\n    let m: ref{t.s}/i32 = n\n    return m@follow\npublic func main() => ()\n", nameof(DiagnosticCode.UnresolvedBinding_Kd))]
    [InlineData("func k(p: ref/i32) -> i32\n    let t = nosuch(p)\n    let r = t\n    let m: Option<ref{r}/i32> = .None\n    return 0\npublic func main() => ()\n", nameof(DiagnosticCode.UnresolvedBinding_Kd))]
    [InlineData("func k(x: Nosuch, n: ref/i32) -> i32\n    let m: ref{x}/i32 = n\n    return m@follow\npublic func main() => ()\n", nameof(DiagnosticCode.UnresolvedBinding_Kd))]
    [InlineData("group Api\n    public var item: i64 = 0\n        get() => storage\n        set(value: Nosuch)\n            let m: ref{value}/i64 = storage@ref\n            storage = 1\npublic func main() => ()\n", nameof(DiagnosticCode.UnresolvedBinding_Kd))]
    [InlineData("struct S\n    var v: i64 = 0\n    public init() => ()\n    public computed item: ref{self}/i64\n        get(self: ref/Nosuch) => self.v@ref\npublic func main() => ()\n", nameof(DiagnosticCode.UnresolvedBinding_Kd))]
    [InlineData("func k(p: ref/i32, n: ref/i32) -> i32\n    n outlives p\n    let t = nosuch(p)\n    let r: ref/i32 = t\n    let m: ref{r}/i32 = n\n    return m@follow\npublic func main() => ()\n", nameof(DiagnosticCode.UnresolvedBinding_Kd))]
    [InlineData("func k(p: ref/i32, n: ref/i32) -> i32\n    let r: i32 = 3\n    let m: ref{r}/i32 = n\n    return m@follow\npublic func main() => ()\n", nameof(DiagnosticCode.InvalidOriginBinding_Kd))]
    // PLAN G2190: an Origin naming an enclosing literal's capture whose entry failed (a capture's lookup reads nothing) rests on that entry,
    // which the Type it is written in reads too: a literal's result (it was InternalInvariant_Kd at the literal) or parameter, nested in a
    // Type argument, a local's annotation (an added UnresolvedBinding_Kd at the local), a projection (an added PrerequisiteUnavailable_Kd).
    [InlineData("func k(p: ref/i32) -> i32\n    let outer = func [q] () -> i32\n        let inner = func [q] () -> uniq{q}/i32 => q@move\n        return 0\n    return 0\npublic func main() => ()\n", nameof(DiagnosticCode.InvalidCaptureBinding_Kd))]
    [InlineData("func k(p: ref/i32) -> i32\n    let outer = func [q] () -> i32\n        let inner = func (x: ref{q}/i32) -> i32 => 0\n        return 0\n    return 0\npublic func main() => ()\n", nameof(DiagnosticCode.InvalidCaptureBinding_Kd))]
    [InlineData("func k(p: ref/i32) -> i32\n    let outer = func [q] () -> i32\n        let inner = func (x: Option<ref{q}/i32>) -> i32 => 0\n        return 0\n    return 0\npublic func main() => ()\n", nameof(DiagnosticCode.InvalidCaptureBinding_Kd))]
    [InlineData("func k(p: ref/i32) -> i32\n    let outer = func [q, p] () -> i32\n        let m: ref{q}/i32 = p\n        let r = m\n        return r@follow\n    return 0\npublic func main() => ()\n", nameof(DiagnosticCode.InvalidCaptureBinding_Kd))]
    [InlineData("struct C {origin s}\n    public var v: Option<ref{s}/i32>\n    public init() => self.v = .None\nfunc k(p: ref/i32) -> i32\n    let outer = func [q, p] () -> i32\n        let inner = func [p] () -> ref{q.s}/i32 => p\n        return 0\n    return 0\npublic func main() => ()\n", nameof(DiagnosticCode.InvalidCaptureBinding_Kd))]
    // PLAN G3391 (SPEC 12.7, 23.1.2): a use through a base path rests on its failed declaration as its direct twin does. A Property whose
    // declaration failed (an unknown Attribute) gives a read, an operand of `==` and a write its record alone, and a method whose group
    // fails SPEC 7.3's shape keeps its signature, for a call and as a conformance's witness (each had an UnprovenConstraint_Kd at the use,
    // the witness an IncompatibleContractImplementation_Kd at its clause).
    [InlineData("open struct Base\n    public init() => ()\n    #Foo\n    public computed v: i32\n        get() => 1\n        set(value: i32) => ()\nstruct Leaf: Base\n    public init(): base() => ()\nfunc f(l: ref/Leaf) -> i32 => l.v\npublic func main() => ()\n", nameof(DiagnosticCode.UnresolvedBinding_Kd))]
    [InlineData("open struct Base\n    public init() => ()\n    #Foo\n    public computed v: i32\n        get() => 1\n        set(value: i32) => ()\nstruct Leaf: Base\n    public init(): base() => ()\nfunc f(l: ref/Leaf) -> bool => l.v == 0\npublic func main() => ()\n", nameof(DiagnosticCode.UnresolvedBinding_Kd))]
    [InlineData("open struct Base\n    public init() => ()\n    #Foo\n    public computed v: i32\n        get() => 1\n        set(value: i32) => ()\nstruct Leaf: Base\n    public init(): base() => ()\nfunc f(l: uniq/Leaf) -> () => l.v = 1\npublic func main() => ()\n", nameof(DiagnosticCode.UnresolvedBinding_Kd))]
    [InlineData("contract C\n    func v(self: ref/Self) -> i32\nopen struct Base\n    public init() => ()\n    public func v(self) -> i32 => 1\n    public func v(self: uniq/Self) -> i32 => 1\nstruct Leaf: Base\n    Self is C\n    public init(): base() => ()\nfunc f(l: ref/Leaf) -> i32 => l.v()\npublic func main() => ()\n", nameof(DiagnosticCode.ReceiverShapeMismatch_Kd))]
    // PLAN G1280: an operation whose operand fails after it was judged: a comparison's, a member's and a static's Property (each had a
    // CheckFaulted_Kd), and a conversion's (an InternalInvariant_Kd).
    [InlineData("group G\n    #Foo\n    public computed v: i32\n        get() => 1\nfunc f() -> i64 => G.v@i64\npublic func main() => ()\n", nameof(DiagnosticCode.UnresolvedBinding_Kd))]
    [InlineData("struct Meter\n    var hits: i32\n    public init() => self.hits = 0\n    public computed reading: i32\n        get(self: uniq/Self) => self.hits\npublic func main()\n    var meter = Meter.init()\n    let b = meter.reading == 0\n    let c = 0 < meter.reading\n", nameof(DiagnosticCode.AccessorReceiverShape_Kd))]
    [InlineData("group G\n    #Foo\n    public computed text: string\n        get() => \"a\"\npublic func main()\n    if G.text == \"x\"\n        ()\n", nameof(DiagnosticCode.UnresolvedBinding_Kd))]
    // PLAN G3831 (SPEC 7.7.2, 7.7.4): a Closure given at a Function Type captures a local whose Type is written and whose initializer failed: what its
    // conversion asks of the capture rests on that initializer.
    [InlineData("func run(f: () -> i32) -> i32 => f()\nfunc f(n: ref/i32) -> i32\n    let limit: ref/i32 = maxx(n)\n    return run(func [limit] () => limit@follow + 1)\npublic func main() => ()\n", nameof(DiagnosticCode.UnresolvedBinding_Kd))]
    [InlineData("func pick(n: ref/i32) -> ref/i32 => n\nfunc run(f: () -> i32) -> i32 => f()\nfunc f(n: ref/i32) -> i32\n    let limit: ref/i32 = pick(n, 2)\n    return run(func [limit] () => limit@follow + 1)\npublic func main() => ()\n", nameof(DiagnosticCode.NoApplicableOverload_Kd))]
    public void UsesOfAFailedDeclarationRestOnIt(string source, string code)
    {
        var records = DiagnosticCorpus.Check(source).Diagnostics;
        Assert.NotEmpty(records);
        Assert.All(records, x => Assert.Equal(code, x.Code));
    }

    // SPEC 23.1.2: a use's own failure is independent of its declaration's, through a base path as on the member itself, where the base's
    // header failed and where the Property itself did.
    [Theory]
    [InlineData("open struct Base: Missing\n    public init() => ()\n    public computed v: i32\n        get() => 1\nstruct Leaf: Base\n    public init(): base() => ()\n", "UnresolvedBinding_Kd: open struct Base: Missing")]
    [InlineData("open struct Base\n    public init() => ()\n    #Foo\n    public computed v: i32\n        get() => 1\nstruct Leaf: Base\n    public init(): base() => ()\n", "UnresolvedBinding_Kd: #Foo")]
    public void AUseThroughABasePathKeepsItsOwnFailure(string declarations, string record)
        => CompilationTestHelper.AssertRecordsAtLines(
            record,
            declarations + "func f(l: ref/Leaf) -> string => l.v\nfunc g(l: ref/Base) -> string => l.v\npublic func main() => ()\n",
            "TypeMismatch_Kd: func f(l: ref/Leaf) -> string => l.v | TypeMismatch_Kd: func g(l: ref/Base) -> string => l.v | " + record);

    // SPEC 6.5.2, 8.3, 23.1.2 (PLAN G3255): a Case whose payload's Type fails in its instance, here an associated Type that the implementation
    // misspells or does not give, rests on that failure, constructed or matched; an unknown name inside the payload is its own.
    [Theory]
    [InlineData("    associate Item is i23\n", "func f(n: i32) -> Option<Count.(Source).Item> => .Some(n)\n", "UnresolvedBinding_Kd: associate Item is i23")]
    [InlineData("", "func f(n: i32) -> Option<Count.(Source).Item> => .Some(n)\n", "AssociatedTypeInferenceFailed_Kd: Self is Source")]
    [InlineData("    associate Item is i23\n", "func f(o: Option<Count.(Source).Item>) -> i32\n    return match o\n        .Some(let v) => 1\n        .None => 0\n", "UnresolvedBinding_Kd: associate Item is i23")]
    [InlineData("    associate Item is i23\n", "func f() -> Option<Count.(Source).Item>\n    return .Some(missing)\n", "UnresolvedBinding_Kd: associate Item is i23 | UnresolvedBinding_Kd: return .Some(missing)")]
    [InlineData("    associate Item is i32\n", "func f(n: i32) -> Option<Count.(Source).Item> => .Some(n)\nfunc g(o: Option<Count.(Source).Item>) -> i32\n    return match o\n        .Some(let v) => v\n        .None => 0\n", "")]
    public void ACaseRestsOnThePayloadTypeThatFailsInItsInstance(string binding, string use, string records)
        => CompilationTestHelper.AssertRecordsAtLines(use, "contract Source\n    associate Item\nstruct Count\n    Self is Source\n" + binding + use + "public func main() => ()\n", records);

    // SPEC 23.1.2, 15.6.2 (PLAN G1280): an operator that rests on a failed operand reads its other one, so what that one conflicts with is reported.
    [Theory]
    [InlineData("G.v + n")]
    [InlineData("n + G.v")]
    [InlineData("G.v == n")]
    [InlineData("n < G.v")]
    public void AnOperatorOverAFailedOperandReadsItsOther(string operation)
        => CompilationTestHelper.AssertRecordsAtLines(
            string.Empty,
            $"group G\n    #Foo\n    public computed v: i32\n        get() => 1\nfunc keep(x: uniq/i32) -> () => ()\nfunc f()\n    var n = 1\n    let r = n@uniq\n    let q = {operation}\n    keep(r)\npublic func main() => ()\n",
            $"UnresolvedBinding_Kd: #Foo | ComparisonLoanConflict_Kd: let q = {operation}");

    // SPEC 23.1.2 (PLAN G2183): a written Origin reads the Type of the value that it names, so over a Type that failed it is dependent and
    // that Type's record stands alone, in a named function too: a parameter's Type naming itself (selfpar), a sibling parameter whose Type
    // failed (parf, a method's; its projection `x.s`), a nested header's clause naming such a parameter (clsf) and, in a body, a Type
    // argument in a `return` that names a failed local (bexpr). A local's annotation does not see the local itself (selfloc; SPEC 15.3.4),
    // and a name of the failed Type's own set keeps its record (`v.at`). A Closure's parameter whose Type only the expected Function Type gives
    // (SPEC 7.7.1) has not failed: a Closure in its body names its Origin (par-inf-v), which is not that of another input (par-inf-i).
    [Theory]
    [InlineData("func k(n: ref{n}/i32) -> i32 => 0\n", "CyclicBinding_Kd@1:11")]
    [InlineData("func k(x: Nosuch, n: ref{x}/i32) -> i32 => 0\n", "UnresolvedBinding_Kd@1:11")]
    [InlineData("struct S\n    var v: i64 = 0\n    public init() => ()\n    public computed item: i64\n        get(self: ref/Nosuch) => 0\n    public func m(self: ref/Self, x: Nosuch, y: ref{x}/i64) -> i64 => 0\n", "UnresolvedBinding_Kd@5:23 | UnresolvedBinding_Kd@6:38")]
    [InlineData("func k(p: ref/i32, t: Missing) -> i32\n    func inner(x: ref{p}/i32) -> i32\n        p outlives t\n        return 0\n    return inner(p)\n", "UnresolvedBinding_Kd@1:23")]
    [InlineData("func k(p: ref/i32, n: ref/i32) -> i32\n    let m: ref{m}/i32 = n\n    return m@follow\n", "MissingOriginBinding_Kd@2:16")]
    [InlineData("func id<T>(x: T) -> T => x@move\nfunc k(p: ref/i32, n: ref/i32) -> i32\n    n outlives p\n    let t = nosuch(p)\n    let r = t\n    return id<ref{r}/i32>(n)@follow\n", "UnresolvedBinding_Kd@4:13")]
    [InlineData("func k(x: Nosuch, n: ref{x.s}/i32) -> i32 => 0\n", "UnresolvedBinding_Kd@1:11")]
    [InlineData("func f {origin v} (y: ref/i32, x: Missing{v}) -> i32\n    v.at outlives y\n    return 0\n", "UnresolvedBinding_Kd@1:35 | InvalidOriginBinding_Kd@2:5")]
    [InlineData("func f(p: ref/i32) -> i32\n    let c: (ref/i32) -> i32 = func [] (x) -> i32\n        let h = func [] (v: ref{x}/i32) -> i32 => v@follow\n        return h(x)\n    return c(p)\n", "")]
    [InlineData("func f(p: ref/i32) -> i32\n    let c: (ref/i32) -> i32 = func [] (x) -> i32\n        let h = func [] (v: ref/i32) -> ref{x}/i32 => v\n        return h(x)@follow\n    return c(p)\n", "UnprovenOriginRelation_Kd@3:55")]
    public void ANamedFunctionsOriginRestsOnTheFailedTypeItReads(string declarations, string sites)
        => Assert.Equal(sites, TestDiagnostics.ErrorSites(MinimalEmissionTest.Check(declarations + "public func main() => ()\n"), declarations));

    // PLAN G206, rule W at the candidate's verdict: a parameter or result Type that failed to bind is a wildcard in every fit. A candidate
    // that would apply rests the call on that failure (it was CheckFaulted_Kd at a failed default: a function, generic or not, beside an
    // independent record, a method, generic or not, a generic constructor; a valid twin). One that another part refutes leaves the call to
    // another overload, which keeps its records: a typed argument, a Literal, an aggregate or the arity refutes it, at a failed default,
    // result or mapped parameter, a constructor's, a method's or a generic one's. The last row's failed overload is refuted by nothing.
    [Theory]
    [InlineData("func gref<T>(x: T, y: ref{x}/T = x@ref) => ()\npublic func main()\n    gref(3)\n", "InvalidOriginBinding_Kd")]
    [InlineData("func gref(x: i64, y: ref{x}/i64 = x@ref) => ()\npublic func main()\n    gref(3)\n", "InvalidOriginBinding_Kd")]
    [InlineData("func gref<T>(x: T, y: ref{x}/T = x@ref) => ()\npublic func main()\n    gref(3)\n    let z: i32 = true\n", "InvalidOriginBinding_Kd; TypeMismatch_Kd")]
    [InlineData("struct S\n    var v: i64 = 0\n    public init() => ()\n    public func m<T>(self: ref/Self, x: T, y: ref{x}/T = x@ref) => ()\npublic func main()\n    let s = S.init()\n    s.m(3)\n", "InvalidOriginBinding_Kd")]
    [InlineData("struct S\n    var v: i64 = 0\n    public init() => ()\n    public func m(self: ref/Self, x: i64, y: ref{x}/i64 = x@ref) => ()\npublic func main()\n    let s = S.init()\n    s.m(3)\n", "InvalidOriginBinding_Kd")]
    [InlineData("struct S<T>\n    var v: i64 = 0\n    public init(x: T, y: ref{x}/T = x@ref) => ()\npublic func main()\n    let s = S.init(3)\n", "InvalidOriginBinding_Kd")]
    [InlineData("func gref<T> {origin a} (x: ref{a}/T, y: ref{a}/T = x) => ()\npublic func main()\n    let v = 3\n    gref(v@ref)\n", "")]
    [InlineData("func f(x: i64, y: ref{x}/i64 = x@ref) -> i64 => 1\nfunc f(x: bool) -> bool => x\npublic func main()\n    let z = f(true)\n    let q: i64 = z\n", "InvalidOriginBinding_Kd; TypeMismatch_Kd")]
    [InlineData("func f(x: i64) -> Missing => 1\nfunc f(x: bool) -> bool => x\npublic func main()\n    let z = f(true)\n    let q: i64 = z\n", "TypeMismatch_Kd; UnresolvedBinding_Kd")]
    [InlineData("func f(x: i64, y: Missing) -> i64 => 1\nfunc f(x: bool, y: i64) -> bool => x\npublic func main()\n    let z = f(true, 1)\n    let q: i64 = z\n", "TypeMismatch_Kd; UnresolvedBinding_Kd")]
    [InlineData("func f(y: Missing, x: i64) -> i64 => 1\nfunc f(y: i64, x: bool) -> bool => x\npublic func main()\n    let z = f(1, true)\n    let q: i64 = z\n", "TypeMismatch_Kd; UnresolvedBinding_Kd")]
    [InlineData("struct S\n    var v: i64 = 0\n    public init(x: i64, y: ref{x}/i64 = x@ref) => ()\n    public init(x: bool) => ()\npublic func main()\n    let s = S.init(true)\n    let q: i64 = s\n", "InvalidOriginBinding_Kd; TypeMismatch_Kd")]
    [InlineData("struct S\n    var v: i64 = 0\n    public init() => ()\n    public func m(self: ref/Self, x: i64, y: ref{x}/i64 = x@ref) -> i64 => 1\n    public func m(self: ref/Self, x: bool) -> bool => x\npublic func main()\n    let s = S.init()\n    let z = s.m(true)\n    let q: i64 = z\n", "InvalidOriginBinding_Kd; TypeMismatch_Kd")]
    [InlineData("func f<T>(x: T, y: ref{x}/T = x@ref, w: i64) -> T => x\nfunc f(x: bool) -> bool => x\npublic func main()\n    let z = f(true)\n    let q: i64 = z\n", "InvalidOriginBinding_Kd; TransferRequired_Kd; TypeMismatch_Kd")]
    [InlineData("enum Failure\n    Busy\nfunc f(x: i64) -> Missing => 1\nfunc f(x: bool) -> Result<i32, Failure> => .Ok(1)\npublic func main()\n    f(true)\n", "DiscardedResult_Kd; UnresolvedBinding_Kd")]
    [InlineData("func f(x: bool, y: ref{x}/i64 = x@ref) -> i64 => 1\nfunc f(x: i64) -> bool => true\npublic func main()\n    let z = f(1)\n    let q: i64 = z\n", "InvalidOriginBinding_Kd; TypeMismatch_Kd")]
    [InlineData("func f(x: bool) -> Missing => 1\nfunc f(x: i64) -> bool => true\npublic func main()\n    let z = f(1)\n    let q: i64 = z\n", "TypeMismatch_Kd; UnresolvedBinding_Kd")]
    [InlineData("func f(x: bool, y: Missing) -> i64 => 1\nfunc f(x: i64, y: i64) -> bool => true\npublic func main()\n    let z = f(1, 2)\n    let q: i64 = z\n", "TypeMismatch_Kd; UnresolvedBinding_Kd")]
    [InlineData("func f(x: (bool, bool)) -> Missing => 1\nfunc f(x: (i64, i64)) -> bool => true\npublic func main()\n    let z = f((1, 2))\n    let q: i64 = z\n", "TypeMismatch_Kd; UnresolvedBinding_Kd")]
    [InlineData("enum Failure\n    Busy\nfunc f(x: bool) -> Missing => 1\nfunc f(x: i64) -> Result<i32, Failure> => .Ok(1)\npublic func main()\n    f(1)\n", "DiscardedResult_Kd; UnresolvedBinding_Kd")]
    [InlineData("func f(x: i64, y: Missing) -> i64 => 1\nfunc f(x: bool, y: i64) -> bool => x\npublic func main()\n    let z = f(1, 1)\n    let q: bool = z\n", "UnresolvedBinding_Kd")]
    public void ACandidateWithAFailedSignatureRestsTheCallUnlessAnotherPartRefutesIt(string source, string codes)
        => Assert.Equal(codes, string.Join("; ", DiagnosticCorpus.Check(source).Diagnostics.Select(static x => x.Code).Order(StringComparer.Ordinal)));

    [Fact]
    public void AMemberOfAStructWithAnInvalidAttributeAddsNoConstraintRecord()
    {
        var records = DiagnosticCorpus.Check("#Layout(\"c\")\nstruct P\n    public var x: i32 = 0\npublic func main()\n    let p = P.init()\n    let y = p.x\n").Diagnostics;
        Assert.Contains(records, x => x.Code == nameof(DiagnosticCode.InvalidLayoutAttribute_Kd));
        Assert.DoesNotContain(records, x => x.Code == nameof(DiagnosticCode.InvalidConstraint_Kd));
    }

    [Fact]
    public void AnIndependentProblemNextToAFailedDeclarationStaysVisible()
    {
        var records = DiagnosticCorpus.Check("func add(a: i32) -> i32 => a\nfunc add(a: i32) -> i32 => a\npublic func main()\n    let x = add(1)\n    let y: i32 = true\n").Diagnostics;
        Assert.Contains(records, x => x.Code == nameof(DiagnosticCode.DuplicateBinding_Kd));
        Assert.Contains(records, x => x.Code == nameof(DiagnosticCode.TypeMismatch_Kd));
        Assert.DoesNotContain(records, x => x.Code == nameof(DiagnosticCode.InvalidConstraint_Kd));
    }

    // PLAN G2200 (SPEC 8.2.3 "never again at uses", 23.1.2; DECISIONS R7-M63 "its uses rest"; G2200f unit A, twins
    // `artifacts\units\g2200f\`, labelled from SPEC first): an occurrence whose clauses failed only on another declaration's failed premise
    // is a use, which rests on it: `Box<i32>` over Box's contradiction (occx) or its missing Contract (occm), `Self` in Box's member (occself)
    // or over Box's premise naming a failed Contract (rce), and `Self` in a conditional conformance beside the conditional's own meeting
    // (encmeet: its two records stay); dev recorded each use again. A use whose own clause fails beside the failed premise keeps its record:
    // Refuted (occind's `i32 is Marker`, unk-r's `bool is Marker`) or Unknown (unk-s, unk-d2: nothing in f proves `U is Marker`, whichever
    // clause is first; unk-s-v without the failed clause), at a call (mix-call) and at a base clause, whose Type is judged before it fails
    // its struct (mix-base). Where the use's own clause holds (unk-e: f's premise `U is Marker`), only the
    // failed read is left, and the use rests. The occurrence inside the failed declaration itself keeps its record (encconf's `Self`, a
    // self-read: PLAN G1640), beside the conformance's own (R7-M63). Evidence for both polarities is reported once, where the premises causing
    // it first meet, a Contract for what its Constraints alone cause, never again at uses (8.2.3): P1 asks `N is Copy`, which N's declaration
    // refutes, so S9's `Self is Copy` over `let a: N` (meet) and h's `B<N>` (meet-arg) rest on P1's record, beside the header whose premise
    // failed; where S9 asks `T is Cvc<N>` itself, the record is S9's (meet-own).
    [Theory]
    [InlineData("occx", "struct Box<T is Copy and not Copy>\n    let value: T\nfunc f(b: ref/Box<i32>) -> i32 => 0\n", "InvalidConstraint_Kd@1:1")]
    [InlineData("occm", "struct Box<T is Nope>\n    let value: T\nfunc f(b: ref/Box<i32>) -> i32 => 0\n", "UnresolvedBinding_Kd@1:17")]
    [InlineData("occself", "struct Box<T is Copy and not Copy>\n    let value: T\n    func m(self: ref/Self) -> i32 => 0\n", "InvalidConstraint_Kd@1:1")]
    [InlineData("rce", "contract Foo\n    Self is Nope\nstruct Box<T is Foo>\n    let value: T\n    func m<F is Copy>(self: ref/Self, f: F) -> i32\n        return 0\n", "UnresolvedBinding_Kd@2:13")]
    [InlineData("encmeet", "contract Marker\nstruct Box<T is Copy and not Copy and not Marker>\n    let value: T\n    Self is Marker when T is Marker\n", "InvalidConstraint_Kd@2:1 | InvalidConstraint_Kd@4:5")]
    [InlineData("occind", "contract Marker\nstruct Box<T is Copy and not Copy and Marker>\n    let value: T\nfunc f(b: ref/Box<i32>) -> i32 => 0\n", "InvalidConstraint_Kd@2:1 | UnsatisfiedConstraint_Kd@4:15")]
    [InlineData("unk-r", "contract Marker\nstruct Box<T is Gone and Marker>\n    let value: T\nfunc f(b: ref/Box<bool>) -> i32 => 0\n", "UnresolvedBinding_Kd@2:17 | UnsatisfiedConstraint_Kd@4:15")]
    [InlineData("unk-s", "contract Marker\nstruct Box<T is Marker, V is Gone>\n    let value: T\nfunc f<U>(b: ref/Box<U, i32>) -> i32 => 0\n", "UnresolvedBinding_Kd@2:30 | UnprovenConstraint_Kd@4:18")]
    [InlineData("unk-s-v", "contract Marker\nstruct Box<T is Marker, V>\n    let value: T\nfunc f<U>(b: ref/Box<U, i32>) -> i32 => 0\n", "UnprovenConstraint_Kd@4:18")]
    [InlineData("unk-d2", "contract Marker\nstruct Box<T is Marker and Gone>\n    let value: T\nfunc f<U>(b: ref/Box<U>) -> i32 => 0\n", "UnresolvedBinding_Kd@2:28 | UnprovenConstraint_Kd@4:18")]
    [InlineData("mix-call", "contract Marker\nfunc g<T is Marker, V is Gone>(x: ref/T, y: ref/V) -> i32\n    return 0\nfunc f<U>(u: ref/U) -> i32\n    let one: i32 = 1\n    return g(u, one@ref)\n", "UnresolvedBinding_Kd@2:26 | UnprovenConstraint_Kd@6:12 <- 2:6")]
    [InlineData("mix-base", "contract Marker\nopen struct Box<T is Marker, V is Gone>\n    protected init() => ()\nstruct D<U>: Box<U, i32>\n    public init(): base() => ()\n", "UnresolvedBinding_Kd@2:35 | UnprovenConstraint_Kd@4:14")]
    [InlineData("unk-e", "contract Marker\nstruct Box<T is Gone and Marker>\n    let value: T\nfunc f<U is Marker>(b: ref/Box<U>) -> i32\n    return 0\n", "UnresolvedBinding_Kd@2:17")]
    [InlineData("encconf", "contract Marker\nstruct Box<T is Copy and not Copy>\n    let value: T\n    Self is Marker\n", "InvalidConstraint_Kd@2:1")]
    [InlineData("meet", "contract Cvc<T is Copy>\nstruct N\n    public init() => ()\ncontract P1: Cvc<N>\nstruct S9<T is P1>\n    Self is Copy\n    let a: N\n", "InvalidConstraint_Kd@4:1 | InvalidConstraint_Kd@5:1")]
    [InlineData("meet-arg", "contract Cvc<T is Copy>\nstruct N\n    public init() => ()\ncontract P1: Cvc<N>\nstruct B<V is Copy>\nfunc h<T is P1>(x: ref/B<N>) -> () => ()\n", "InvalidConstraint_Kd@4:1 | InvalidConstraint_Kd@6:6")]
    [InlineData("meet-own", "contract Cvc<T is Copy>\nstruct N\n    public init() => ()\nstruct S9<T is Cvc<N>>\n    Self is Copy\n    let a: N\n", "InvalidConstraint_Kd@4:1")]
    public void AUseOfAnotherDeclarationsFailedPremiseRestsUnlessItFailsOnItsOwn(string form, string declarations, string sites)
        => Assert.Equal((form, sites), (form, TestDiagnostics.ErrorSites(MinimalEmissionTest.Check(declarations + "public func main() => ()\n"), declarations)));

    // SPEC 23.1.2 (Q-1865): a reader that holds the failed part in its hand rests on it, whatever failed there. A `for` judges its Subject and
    // the shape of its item before its names and its body (PLAN G3278; `let y = i` had UnresolvedBinding_Kd), so its own failure explains
    // them and a repeated name stands beside it; an independent slip of the body stays. A clause rests on its requirement for a wrong number of
    // arguments and an ambiguous Name as for a missing one, and a Contract's own clause too (PLAN G2211; each had InvalidConstraint_Kd); a
    // known requirement that a Contract's clause may not state keeps that record (own-known). Each part of a Function Type has its own record,
    // and a result's omitted Origin rests on a failed input (PLAN G3715). A projection in a Contract's clause whose family is applied to an Origin
    // that nothing declares has its record there, and a conformance to that Contract reads no Type from it (family-*; the compiler faulted).
    [Theory]
    [InlineData("for", "func f(n: i32)\n    var sum = 0\n    for i in n\n        let y = i\n        sum += y\n        let z = missing\n", "UnsatisfiedConstraint_Kd@3:14 | UnresolvedBinding_Kd@6:17")]
    [InlineData("for-tuple", "func f(n: i32)\n    for (a, b) in n\n        let c = b\n", "UnsatisfiedConstraint_Kd@2:19")]
    [InlineData("for-repeated", "func f(n: i32)\n    for (a, a) in n => ()\n", "DuplicateBinding_Kd@2:13 <- 2:10 | UnsatisfiedConstraint_Kd@2:19")]
    [InlineData("for-shape", "func f(ages: ref/Dictionary<string, i32>)\n    for (name, age, zip) in ages\n        let a = zip\n        let b: i32 = zip\n", "TypeMismatch_Kd@2:5")]
    [InlineData("arity", "contract Named\nstruct User\n    Self is Named<User>\nfunc f<T is Named<T>>(x: T)\n    ()\nstruct Box<T is Named<T>>\n", "TypeMismatch_Kd@3:13 | TypeMismatch_Kd@4:13 | TypeMismatch_Kd@6:17")]
    [InlineData("ambiguous", "alias A\nalias B\ngroup A\n    public contract Size\ngroup B\n    public contract Size\nstruct Box\n    Self is Size\n", "AmbiguousBinding_Kd@8:13")]
    [InlineData("own", "contract Shape\n    Self is Measured\n    func area(self: ref/Self) -> i32\nstruct Square\n    Self is Shape\n    public func area(self: ref/Self) -> i32 => 4\n", "UnresolvedBinding_Kd@2:13")]
    [InlineData("own-known", "contract Measured\ncontract Shape\n    Self is Measured\n", "InvalidConstraint_Kd@3:5")]
    [InlineData("function-type", "func f(g: (Missing1, Missing2) -> Missing3) => ()\n", "UnresolvedBinding_Kd@1:12 | UnresolvedBinding_Kd@1:22 | UnresolvedBinding_Kd@1:35")]
    [InlineData("function-type-omitted", "func f(g: (ref/Missing1) -> ref/i32) => ()\n", "UnresolvedBinding_Kd@1:16")]
    [InlineData("family-premise", "contract Shelf\n    associate Lid{origin a} for uniq{a}/Self\ncontract Num\ncontract Opens<M is Shelf>\n    M.Lid{r} is Num\nstruct Shop<M is Shelf>\n    Self is Opens<M>\n", "MissingOriginBinding_Kd@5:11")]
    [InlineData("family-result", "contract Shelf\n    associate Lid{origin a} for uniq{a}/Self\ncontract Opens<M is Shelf, F is Callable<(Missing) -> M.Lid{r}>>\nstruct Shop<M is Shelf, F>\n    Self is Opens<M, F>\n", "UnresolvedBinding_Kd@3:43 | MissingOriginBinding_Kd@3:61")]
    public void AReaderRestsOnTheFailedPartItHolds(string form, string declarations, string sites)
        => Assert.Equal((form, sites), (form, TestDiagnostics.ErrorSites(MinimalEmissionTest.Check(declarations + "public func main() => ()\n"), declarations)));

    // SPEC 8.2.3, 8.3.2, 23.1.2: two valid premises that contradict each other fail their declaration by themselves, also beside a premise whose
    // Contract failed (P1's `Self.Q9`): in any order, through a child Contract, at any declaration, in one clause, through an identity and
    // where a member's premise meets its Type's. So does a clause that is refuted by itself (refuted), on whose record its Contract and the
    // Contract's child rest. Without a contradiction (alone), or where it would need what the failed Contract states (needed), the
    // declaration rests on that Contract's record.
    [Theory]
    [InlineData("first", "func g<T is P1 and Copy and not Copy>(x: ref/T) -> () => ()\n", " | InvalidConstraint_Kd@6:6")]
    [InlineData("around", "func g<T is Copy and P1 and not Copy>(x: ref/T) -> () => ()\n", " | InvalidConstraint_Kd@6:6")]
    [InlineData("child", "func g<T is Copy and not Copy and D>(x: ref/T) -> () => ()\n", " | InvalidConstraint_Kd@6:6")]
    [InlineData("type", "struct B<T is Copy and not Copy and P1>\n    public init() => ()\n", " | InvalidConstraint_Kd@6:1")]
    [InlineData("type-first", "struct B<T is P1 and Copy and not Copy>\n    public init() => ()\n", " | InvalidConstraint_Kd@6:1")]
    [InlineData("method", "struct B<T is Copy and P1>\n    public init() => ()\n    func m(self: ref/Self) -> ()\n        T is not Copy\n", " | InvalidConstraint_Kd@8:10")]
    [InlineData("enum", "enum V<T is Copy and not Copy and P1>\n    A(i32)\n", " | InvalidConstraint_Kd@6:1")]
    [InlineData("contract", "contract K\n    associate Y\n    Self.Y is Copy\n    Self.Y is not Copy\n    Self.Y is P1\n", " | InvalidConstraint_Kd@6:1")]
    [InlineData("parent", "contract K0\n    associate Y\n    Self.Y is Copy\ncontract K: K0\n    Self.Y is not Copy\n    Self.Y is P1\n", " | InvalidConstraint_Kd@9:1")]
    [InlineData("one clause", "func g<T is Copy and not Copy and P1>(x: ref/T) -> () => ()\n", " | InvalidConstraint_Kd@6:6")]
    [InlineData("identity", "func g<T is i32 and not Copy and P1>(x: ref/T) -> () => ()\n", " | InvalidConstraint_Kd@6:6")]
    [InlineData("source", "contract H\n    func item(self: ref/Self) -> i32\nstruct S\n    Self is H\n    public init() => ()\ncontract P2\n    S is H\nfunc g<T is P2 and Copy and not Copy>(x: ref/T) -> () => ()\n", " | MissingContractImplementation_Kd@9:5 | InvalidConstraint_Kd@13:6")]
    [InlineData("source, identity", "contract H\n    func item(self: ref/Self) -> i32\nstruct S\n    Self is H\n    public init() => ()\ncontract P2\n    S is H\nfunc g<T is i32 and not Copy and P2>(x: ref/T) -> () => ()\n", " | MissingContractImplementation_Kd@9:5 | InvalidConstraint_Kd@13:6")]
    [InlineData("refuted", "struct N\n    public init() => ()\ncontract K: P1\n    N is Copy\ncontract E: K\n", " | UnsatisfiedConstraint_Kd@9:5")]
    [InlineData("alone", "func g<T is Copy and P1>(x: ref/T) -> () => ()\n", "")]
    [InlineData("needed", "func g<T is (not Copy) and Pc>(x: ref/T) -> () => ()\n", "")]
    public void ADeclarationsOwnContradictionStandsBesideAFailedContract(string form, string declaration, string sites)
    {
        const string Contracts = "contract P1\n    Self.Q9 is i32\ncontract D: P1\ncontract Pc: Copy\n    Self.Q9 is i32\n";
        var program = Contracts + declaration;
        Assert.Equal((form, "UnresolvedBinding_Kd@2:5 | UnresolvedBinding_Kd@5:5" + sites), (form, TestDiagnostics.ErrorSites(MinimalEmissionTest.Check(program + "public func main() => ()\n"), program)));
    }

    // DECISIONS G52-1 (G449): a container's or a Property's verdict reads no binding result of the declarations it contains, so a member or
    // accessor resting on a syntax recovery (a clause that ends in `and`) leaves the container's own record: the form is its valid-clause twin
    // plus the clause's record. A header duplicate, a nested Type's redeclared slot, an inline cycle, a Property's initializer mismatch.
    [Theory]
    [InlineData("struct Holder<E> {origin h, origin h}\n    func f(self: ref/Self, x: ref/E, y: ref/E) -> i32\n        x outlives y%\n        y outlives x\n        return 0\n", nameof(DiagnosticCode.DuplicateBinding_Kd))]
    [InlineData("struct Outer {origin h}\n    let v: i32\n    struct Holder<E> {origin h}\n        func f(self: ref/Self, x: ref/E, y: ref/E) -> i32\n            x outlives y%\n            y outlives x\n            return 0\n", nameof(DiagnosticCode.DuplicateBinding_Kd))]
    [InlineData("struct Node\n    var next: Option<Node>\n    func f(self: ref/Self, x: ref/i32, y: ref/i32) -> i32\n        x outlives y%\n        y outlives x\n        return 0\n", nameof(DiagnosticCode.InvalidInlineLayout_Kd))]
    [InlineData("struct S {origin s, origin t}\n    let p: ref{s}/i32\n    let q: ref{t}/i32\n    let v: i32 = true\n        get(self: ref/Self)\n            s outlives t%\n            t outlives s\n            return 0\n", nameof(DiagnosticCode.TypeMismatch_Kd))]
    public void AContainedDeclarationsRecoveryLeavesItsContainersRecord(string declarations, string code)
    {
        var twin = Codes(declarations.Replace("%", string.Empty, StringComparison.Ordinal));
        Assert.Contains(code, twin);
        Assert.Equal([.. twin.Append(nameof(DiagnosticCode.MissingSyntax_Kd)).Order(StringComparer.Ordinal)], Codes(declarations.Replace("%", " and", StringComparison.Ordinal)));
    }

    // DECISIONS G52-1 (G449): a Field's syntax recovery leaves its struct's header duplicate, with no unavailable prerequisite in its place.
    [Fact]
    public void AFieldsRecoveryLeavesItsStructsHeaderDuplicate()
        => Assert.Equal([nameof(DiagnosticCode.DuplicateBinding_Kd), nameof(DiagnosticCode.ExpectedSyntax_Kd)], Codes("struct Holder {origin h, origin h}\n    let v: [2 i32]\n"));

    // SPEC 23.1.2, DIAGNOSTICS 4.3 (G651 a2-1): an heir's base rule fails reading its base A, whose own failure rests on A's clause, a
    // syntax recovery, so the heir's clause and struct derive from the syntax record and record nothing (brec1-I, brec2-I).
    [Theory]
    [InlineData("L0<i32 i32>", nameof(DiagnosticCode.ExpectedSyntax_Kd))]
    [InlineData("L0<i32", nameof(DiagnosticCode.MissingSyntax_Kd))]
    public void AnHeirOfABaseWithARecoveredClauseRestsOnItsSyntaxRecord(string clause, string code)
        => Assert.Equal([code], Codes("contract U\nopen struct L0<X>\n    Self is U\nopen struct A<X> : " + clause + "\nopen struct B<X> : A<X>\n"));

    // SPEC 23.1.2, 6.2.2, 6.3.3 (PLAN G651 a2-2b; F's C8 rulings 21, 26 and 31): an heir whose base clause failed (a sealed base, an
    // inheritance cycle) gives its instances no stored base part (AdtDef.BaseNotStored); a Field read, write or by-value read through it
    // rests on the clause's record (MIR's Field derives), a base call selects through the clause's kept Type and keeps an independent
    // record (an arity mismatch; a valid `: base()` adds none, R7-E5 c2-rw), a base call with no
    // base to select through (a cycle) rests, and a refuted step-5 clause of an inherited call is its own record beside the receiver's
    // failed declaration (dev's `InvalidConstraint_Kd` absorbed it). Named moves (DECISIONS Q13): the cycles' base calls (cycc-I, gcyc-c-I)
    // and `v.n` (cycf-I, dev's located `Unsupported_Kd` for a valid form) rest; bnopen-gn-I's refutation replaces dev's InvalidConstraint_Kd.
    // A Field whose own slot failed, read through the heir (bnopen-ff-I; F's C8 ruling 33): the walk names no stored slot (FieldOwner's
    // Index none), so the use is no Field Place of no Type and rests, as on dev; open-ff-I, its base stored, is the Field Place (PLAN G1184).
    // G1141-in B1 (DECISIONS Q13 class 4; SPEC 6.2.2, 23.1.2): a struct's record over its failed base clause names it (derived; y3's form,
    // InvalidTypeFormation_Kd -1 each), a clause over a failed parent names it as its input (derived), and an inheritance cycle keeps one
    // record, at the clause that closes the walk (rule C; the cycles -3, G's -1). A cycle with a sealed member keeps the sealed base's record
    // and the cycle's (m2x, a must-stay row).
    [Theory]
    [InlineData("struct L0<X>\n    public var n: i32 = 0\nopen struct A<X> : L0<X>\nfunc t(v: ref/A<i32>) -> i32 => v.n\n", "InvalidTypeFormation_Kd")]
    [InlineData("struct L0<X>\n    public var n: Missing\nopen struct A<X> : L0<X>\nfunc t(v: ref/A<i32>) -> i32 => v.n\n", "InvalidTypeFormation_Kd UnresolvedBinding_Kd")]
    [InlineData("open struct L0<X>\n    public var n: Missing\nopen struct A<X> : L0<X>\nfunc t(v: ref/A<i32>) -> i32 => v.n\n", "UnresolvedBinding_Kd")]
    [InlineData("struct L0<X>\n    public var n: i32 = 0\nopen struct A<X> : L0<X>\nfunc t(v: uniq/A<i32>)\n    v.n = 1\n", "InvalidTypeFormation_Kd")]
    [InlineData("struct L0<X>\n    public var n: i32 = 0\nopen struct A<X> : L0<X>\nfunc t(a: A<i32>) -> i32 => a.n\n", "InvalidTypeFormation_Kd")]
    [InlineData("struct L0<X>\n    public var n: i32 = 0\n    public init() => ()\nopen struct A<X> : L0<X>\n    public init() : base() => ()\nfunc t() -> i32 => A<i32>.init().n\n", "InvalidTypeFormation_Kd")]
    [InlineData("struct L0<X>\n    public init() => ()\nopen struct A<X> : L0<X>\n    public init() : base(1) => ()\n", "InvalidTypeFormation_Kd NoApplicableOverload_Kd")]
    [InlineData("contract Flag\nstruct L0<X>\n    public func need<T is Flag>(self: ref/Self, x: T) -> i32\n        return 0\nopen struct A<X> : L0<X>\nfunc t(v: ref/A<i32>) -> i32 => v.need(1)\n", "InvalidTypeFormation_Kd UnsatisfiedConstraint_Kd")]
    [InlineData("open struct A : B\n    public init() : base() => ()\nopen struct B : A\n    public init() => ()\n", "InvalidInlineLayout_Kd InvalidInlineLayout_Kd InvalidTypeFormation_Kd")]
    [InlineData("open struct A : B\nopen struct B : A\n    public var n: i32 = 0\nfunc t(v: ref/A) -> i32 => v.n\n", "InvalidInlineLayout_Kd InvalidInlineLayout_Kd InvalidTypeFormation_Kd")]
    [InlineData("open struct G<T> : G<Option<T>>\n    public init() : base() => ()\n", "InvalidInlineLayout_Kd InvalidTypeFormation_Kd")]
    [InlineData("struct A : B\nopen struct B : A\n", "InvalidInlineLayout_Kd InvalidInlineLayout_Kd InvalidTypeFormation_Kd InvalidTypeFormation_Kd")]
    // Q-1682: the clause of a layer above the base ended the lookup; a base call and an override rest on it, or on the clause that gave the
    // layer its arguments.
    [InlineData("contract C\n    associate E\nopen struct A<T>\n    public init() => ()\n    public func g(self) -> i32 => 1\n    public virtual func q(self: objref/Self) -> i32 => 1\nopen struct B<T> : A<T.(C).E>\n    public init() : base() => ()\nstruct D : B<i32>\n    public init() : base() => ()\n    func h(self) -> i32 => base.g()\n", "UnprovenConstraint_Kd")]
    [InlineData("contract C\n    associate E\nopen struct A<T>\n    public init() => ()\n    public func g(self) -> i32 => 1\n    public virtual func q(self: objref/Self) -> i32 => 1\nopen struct B<T> : A<T.(C).E>\n    public init() : base() => ()\nstruct D : B<i32>\n    public init() : base() => ()\n    override func q(self: objref/Self) -> i32 => base.q()\n", "UnprovenConstraint_Kd")]
    [InlineData("contract C\n    associate E\nstruct X\n    Self is C\n    associate E is Missing\nopen struct A<T>\n    public init() => ()\n    public virtual func q(self: objref/Self) -> i32 => 1\nopen struct B<T is C> : A<T.(C).E>\n    public init() : base() => ()\nstruct D : B<X>\n    public init() : base() => ()\n    override func q(self: objref/Self) -> i32 => base.q()\n", "UnresolvedBinding_Kd")]
    public void AReaderOfAnHeirsFailedBaseRestsAndKeepsItsIndependentRecords(string declarations, string codes)
        => Assert.Equal(codes, string.Join(' ', Codes(declarations)));

    // SPEC 6.2.2, 23.1.2 (G1141-in B1, rule C): a base cycle's one record is at the clause that closes the node-order walk (B's clause; an
    // earlier outside heir moves it to A's, m2o), and a sealed base's record shows the base it judged as its related declaration, beside
    // the cycle's record at the same clause (m2x).
    [Theory]
    [InlineData("open struct A : B\n    public init() : base() => ()\nopen struct B : A\n    public init() => ()\n", "InvalidInlineLayout_Kd@1:6 | InvalidInlineLayout_Kd@3:6 | InvalidTypeFormation_Kd@3:17")]
    [InlineData("open struct X : B\nopen struct A : B\nopen struct B : A\n", "InvalidInlineLayout_Kd@2:6 | InvalidTypeFormation_Kd@2:17 | InvalidInlineLayout_Kd@3:6")]
    [InlineData("struct A : B\nopen struct B : A\n", "InvalidInlineLayout_Kd@1:1 | InvalidInlineLayout_Kd@2:6 | InvalidTypeFormation_Kd@2:17 <- 1:1 | InvalidTypeFormation_Kd@2:17")]
    public void ABaseCyclesRecordIsAtTheClauseThatClosesTheWalk(string declarations, string sites)
        => Assert.Equal(sites, TestDiagnostics.ErrorSites(MinimalEmissionTest.Check(declarations + "public func main() => ()\n"), declarations));

    // SPEC 15.3.3, 23.1.2 (H11b-0 B1): a failed Origin clause fails itself, not its owner or the declaration's other clauses, so a
    // program's records are its twin's (the clause repaired or removed) beside the clause's own: each check of the owner, its members and
    // its uses that rested on the owner's failure is reported (PLAN G611, G612, G613), and a slot only the clause names rests on it.
    [Theory]
    // G613's form: a struct's redeclared inherited Field (ml2 / ml2n).
    [InlineData("open struct Base\n    public var n: i32 = 1\n    public init() => ()\nstruct Leaf {origin s, origin t}: Base\n    s outlives t and\n    public var n: i32 = 2\n    public init() => ()\n", "    s outlives t and\n", "")]
    // G612's form: an override's result mismatch (vo1 / vo1n).
    [InlineData("open struct Base\n    public init() => ()\n    public virtual func score(self: objref/Self) -> i32 => 1\nstruct Leaf {origin s, origin t}: Base\n    s outlives t and\n    public init() => ()\n    override func score(self: objref/Self) -> bool => true\n", "    s outlives t and\n", "")]
    // G612's form through a derived struct (vo2b / vo2bn).
    [InlineData("open struct Base {origin a}\n    a outlives a and\n    public init() => ()\n    public virtual func score(self: objref/Self) -> i32 => 1\nstruct Leaf {origin b}: Base{b}\n    public init() => ()\n    override func score(self: objref/Self) -> bool => true\n", "    a outlives a and\n", "")]
    // a member's unsatisfied constraint (q7 / q7r).
    [InlineData("contract Marked\nstruct V<T is Marked> {origin source}\n    public let item: ref{source}/T\nstruct S {origin a}\n    a outlives a and\n    public let item: V<i32>{a}\n\npublic func main() => ()\n", "    a outlives a and\n", "    a outlives a\n")]
    // a callee's effect bound (e1_caller_clause / e1n_caller_noclause).
    [InlineData("group State\n    public var count: i32 = 0\nfunc apply<F>(f: ref/F) -> i32\n    F is Callable<() -> i32>\n        effect confined\n    return f()\nfunc touch(x: ref/i32, y: ref/i32) -> i32\n    x outlives y and\n    State.count = 3\n    return 0\npublic func main() => ()\nfunc entry() -> i32\n    let f = func [] () -> i32\n        let one = 1\n        return touch(one@ref, one@ref)\n    return apply(f@ref)\n", "    x outlives y and\n", "")]
    // a call's Type constraint (cc1 / cc1n).
    [InlineData("contract Marker\nfunc f<T is Marker>(x: ref/T, y: ref/T) -> i32\n    x outlives y and\n    return 0\nfunc use() -> i32\n    let one = 1\n    return f(one@ref, one@ref)\nlet wrong: i32 = true\n", "    x outlives y and\n", "")]
    // a result slot named only by the failed clause, borrowed, returned and stored (m1 / m1r); the store states its clause, since a use
    // its twin rejects reads the resting slot directly in the program, whose record rests (DECISIONS Q13 rule W, PLAN G739).
    [InlineData("struct V<T> {origin source}\n    public let value: ref{source}/T\n    public init(value: ref{source}/T) => self.value = value\nfunc identity {origin r} (x: V<i32>) -> V<i32>{r}\n    r outlives x.source and\n    return x@move\nfunc user(y: V<i32>) -> i32\n    let z = identity(y@move)\n    let k: i32 = z.value@follow\n    return k\nfunc pass(y: V<i32>) -> V<i32>{y.source}\n    return identity(y@move)\nfunc store {origin q} (y: V<i32>, sink: uniq/Array<V<i32>{q}>)\n    y.source outlives q\n    sink@follow.append(identity(y@move))\npublic func main() => ()\n", "    r outlives x.source and\n", "    r outlives x.source\n    x.source outlives r\n")]
    // a Function value read out of a result slot into an annotated local, moved (fn4 / fn4t) and not (fn3, whose twin's TransferRequired_Kd
    // it keeps): the local's fit holds by the resting slot and answers so (PLAN G739; InternalInvariant_Kd at the local before).
    [InlineData("struct C {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\nfunc pickC {origin r} (c: C) -> C{r}\n    r outlives zz\n    return c@move\nfunc use(a: ref/i32, g0: (ref{a}/i32) -> i32) -> i32\n    let h = pickC(C.init(g0@move))\n    let g: (ref{a}/i32) -> i32 = h.call@move\n    return g(a)\npublic func main() => ()\n", "    r outlives zz\n", "    r outlives c.s\n    c.s outlives r\n")]
    [InlineData("struct C {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\nfunc pickC {origin r} (c: C) -> C{r}\n    r outlives zz\n    return c@move\nfunc use(a: ref/i32, g0: (ref{a}/i32) -> i32) -> i32\n    let h = pickC(C.init(g0@move))\n    let g: (ref{a}/i32) -> i32 = h.call\n    return g(a)\npublic func main() => ()\n", "    r outlives zz\n", "    r outlives c.s\n    c.s outlives r\n")]
    // an enum's payload in its slot, constructed and matched (e1 / e1n).
    [InlineData("enum Box {origin s, origin t}\n    s outlives t and\n    Value(ref{s}/i32)\n    Empty\nfunc f(x: ref/i32) -> i32\n    let b: Box = .Value(x)\n    match b\n        .Value(let n) => return n@follow\n        .Empty => return 0\npublic func main() => ()\n", "    s outlives t and\n", "")]
    // a C-layout struct held by value and in a fixed array (b1 / b1n).
    [InlineData("#Layout(\"C\")\nstruct S\n    static outlives static and\n    public let v: i32\n    public init(v: i32) => self.v = v\n#Layout(\"C\")\nstruct Outer\n    public let inner: S\n    public init(inner: S) => self.inner = inner@move\nfunc make() -> Outer => Outer.init(inner: S.init(v: 1))\nfunc arr() -> i32\n    let a: [2 of S] = [S.init(v: 1), S.init(v: 2)]\n    return a[0].v\nlet wrong: i32 = true\n", "    static outlives static and\n", "")]
    // A5's record on a newly published body: a local's borrow returned `{static}` (c01 / its valid twin).
    [InlineData("func f(x: ref/i32, y: ref/i32) -> ref{static}/i32\n    x outlives y and\n    let local = 1\n    return local@ref\nlet wrong: i32 = true\n", "    x outlives y and\n", "    x outlives y\n    y outlives x\n")]
    public void AFailedOriginClauseFailsOnlyItself(string source, string written, string repair)
    {
        // A record whose span holds the clause shows the twin's text in its place.
        var start = source.IndexOf(written, StringComparison.Ordinal);
        var records = Records(source, start, written.Length).Select(x => x.Replace(written, repair, StringComparison.Ordinal)
            .Replace(written.TrimEnd('\n'), repair.TrimEnd('\n'), StringComparison.Ordinal)).Order(StringComparer.Ordinal);
        Assert.Equal(Records(source.Replace(written, repair, StringComparison.Ordinal), start, repair.Length), records);
    }

    // PLAN G1071 gate 1 (SPEC 23.1.2; F's C2 rulings 251, 253, 256; the owner's O-436 (a)): a definition's parts are published when
    // Binding bound them, whatever its own failure, so their independent records (A5's ComparisonLoanConflict_Kd and MovedPlace_Kd) are
    // reported beside the declaration's: under a premise conflict (8.2.3), contradictory evidence (8.3.2, with R7-C3's gate 2) or a
    // direction contradiction (13.3.4), a failed #Layout (6.7.1) on a generic definition a valid caller instantiates, a misplaced protected
    // (9.4) on a function or a computed Property's getter or setter, an overload shape violation (7.3) in the member it names; in a
    // Closure, beside a parameter default (nothing at the default), in a failed definition a valid caller calls, beside a parameter of
    // unresolved Type and its default, also a default reading it, and a local of unresolved Type and its uses (failed slots: each read
    // rests), in a Closure whose own result Type failed (R5-M63's rule). Each fails before (the declaration's record alone). Unchanged (guards): a valid body under the same failures; parts no case of which is
    // verified (Binding.CaseLimits' PartsVerified: a case limit, a premise closure limit, both Resource failures, SPEC 8.15.2, 8.3.3
    // Limits); valid and Resolved controls. A definition whose own Type failed (a function's or an accessor's result, a Property's Type:
    // a failed slot, PLAN G1073) keeps its body's W; a delivery into the slot rests. No row has InternalInvariant_Kd.
    public static TheoryData<string, string, string> FailedDefinitionBodyRows => new()
    {
        { "e.conf+W", "func f<T is Option<U> and Array<U>, U>(t: T) -> i32\n    var x = 1\n    let r = x@uniq\n    let k = x\n    r@follow = 2\n    return k\n", "ComparisonLoanConflict_Kd: let k = x | InvalidConstraint_Kd: func f<T is Option<U> and Array<U>, U>(t: T) -> i32" },
        { "e.a0n+M", "func use(x: string) => ()\nfunc f<L is Addable<R>, R is LeftAddable<L>>(left: ref/L, right: ref/R)\n    let s = \"s\"\n    let s2 = s@move\n    use(s)\n", "ArithmeticDirection_Kd: func f<L is Addable<R>, R is LeftAddable<L>>(left: ref/L, right: ref/R) | MovedPlace_Kd: use(s) | TransferRequired_Kd: use(s)" },
        { "k.prot+W", "group G\n    protected func f() -> i32\n        var x = 1\n        let r = x@uniq\n        let k = x\n        r@follow = 2\n        return k\n", "ComparisonLoanConflict_Kd: let k = x | ProtectedPlacement_Kd: protected func f() -> i32" },
        { "k.shape2+W", "struct Box<T>\n    func f<U>(x: T) -> i32 => 1\n    func f<V>(x: V) -> i32\n        var y = 1\n        let r = y@uniq\n        let k = y\n        r@follow = 2\n        return k\n", "ComparisonLoanConflict_Kd: let k = y | ParameterShapeMismatch_Kd: func f<V>(x: V) -> i32" },
        { "r.conf+Wcl2", "func f<T is Option<U> and Array<U>, U>(t: T) -> i32\n    let c = func [] () -> i32\n        var x = 1\n        let r = x@uniq\n        let k = x\n        r@follow = 2\n        return k\n    return c()\n", "ComparisonLoanConflict_Kd: let k = x | InvalidConstraint_Kd: func f<T is Option<U> and Array<U>, U>(t: T) -> i32" },
        { "r.conf+Wd", "func f<T is Option<U> and Array<U>, U>(t: T, n: i32 = 1) -> i32\n    var x = 1\n    let r = x@uniq\n    let k = x\n    r@follow = 2\n    return k\n", "ComparisonLoanConflict_Kd: let k = x | InvalidConstraint_Kd: func f<T is Option<U> and Array<U>, U>(t: T, n: i32 = 1) -> i32" },
        { "r.conf+Wc", "func f<T is Option<U> and Array<U>, U>(t: T) -> i32\n    var x = 1\n    let r = x@uniq\n    let k = x\n    r@follow = 2\n    return k\nfunc h() -> i32\n    let m = f<Option<i32>, i32>(.None)\n    var y = 1\n    let q = y@uniq\n    let n = y\n    q@follow = 2\n    return n\n", "ComparisonLoanConflict_Kd: let k = x | ComparisonLoanConflict_Kd: let n = y | InvalidConstraint_Kd: func f<T is Option<U> and Array<U>, U>(t: T) -> i32 | NoApplicableOverload_Kd: let m = f<Option<i32>, i32>(.None)" },
        { "r.propP+W", "group G\n    protected computed p: i32\n        get()\n            var x = 1\n            let r = x@uniq\n            let k = x\n            r@follow = 2\n            return k\n", "ComparisonLoanConflict_Kd: let k = x | ProtectedPlacement_Kd: protected computed p: i32" },
        { "r4.propP+setW", "group G\n    protected computed p: i32\n        get() => 0\n        set(value: i32)\n            var x = 1\n            let r = x@uniq\n            let k = x\n            r@follow = 2\n", "ComparisonLoanConflict_Kd: let k = x | ProtectedPlacement_Kd: protected computed p: i32" },
        { "r.a0n+Mop", "func use(x: string) => ()\nfunc f<L is Addable<R>, R is LeftAddable<L>>(left: L, right: R)\n    let z = left + right\n    let s = \"s\"\n    let s2 = s@move\n    use(s)\n", "ArithmeticDirection_Kd: func f<L is Addable<R>, R is LeftAddable<L>>(left: L, right: R) | MovedPlace_Kd: use(s) | TransferRequired_Kd: use(s)" }, // PLAN G1356, Q13 rule W: its dependent TypeMismatch_Kd at `left + right` goes
        // A direction contradiction fails only its pair's own written premises (SPEC 13.3.4, 8.2.3, 23.1.2; F's C2 rulings 324-326, the
        // Middle's B1): a check reading none of them is judged, so a T-local Loan conflict beside `T is Copy` stays beside the ADK under
        // a written pair (x.cp+W) and under x41n's pair of clause instances (x.cpi+W); an enclosing premise outside the pair stays
        // evidence in a member (x.x18n: (X, Y) at g); a member's re-meeting of its parent's pair is no second report (x.mem+W), and a
        // member's new pair over its parent's premises is reported there (x.memnew+W). Each fails on ruling 320 (c)'s FailFacts.
        { "x.cp+W", "func f<L is Addable<R>, R is LeftAddable<L>, T is Copy>(left: ref/L, right: ref/R, t: T) -> T\n    var x = t\n    let r = x@uniq\n    let k = x\n    r@follow = t\n    return k\n", "ArithmeticDirection_Kd: func f<L is Addable<R>, R is LeftAddable<L>, T is Copy>(left: ref/L, right: ref/R, t: T) -> T | ComparisonLoanConflict_Kd: let k = x" },
        { "x.cpi+W", "contract K1\n    associate A\n    Self.(K1).A is LeftAddable<Self>\ncontract W\n    associate C is K1\n    associate D\n    Self.(W).D is Addable<Self.(W).C.(K1).A>\ncontract Z\n    associate E is W\nfunc f<L is Z, T is Copy>(left: ref/L, t: T) -> T\n    L.(Z).E.(W).D is L.(Z).E.(W).C\n    var x = t\n    let r = x@uniq\n    let k = x\n    r@follow = t\n    return k\n", "ArithmeticDirection_Kd: func f<L is Z, T is Copy>(left: ref/L, t: T) -> T | ComparisonLoanConflict_Kd: let k = x" },
        { "x.x18n", "struct Box<L is Addable<R>, R is LeftAddable<L>, X is Addable<Y>, Y>\n    public func g(self)\n        Y is LeftAddable<X>\n        ()\n", "ArithmeticDirection_Kd: public func g(self) | ArithmeticDirection_Kd: struct Box<L is Addable<R>, R is LeftAddable<L>, X is Addable<Y>, Y>" },
        { "x.mem+W", "contract K1\n    associate A\n    Self.(K1).A is LeftAddable<Self>\ncontract W\n    associate C is K1\n    associate D\n    Self.(W).D is Addable<Self.(W).C.(K1).A>\ncontract Z\n    associate E is W\nstruct Box<L is Z>\n    L.(Z).E.(W).D is L.(Z).E.(W).C\n    public func g<T is Copy>(self, t: T) -> T\n        var x = t\n        let r = x@uniq\n        let k = x\n        r@follow = t\n        return k\n", "ArithmeticDirection_Kd: struct Box<L is Z> | ComparisonLoanConflict_Kd: let k = x" },
        { "x.memnew+W", "contract K1\n    associate A\n    Self.(K1).A is LeftAddable<Self>\ncontract W\n    associate C is K1\n    associate D\n    Self.(W).D is Addable<Self.(W).C.(K1).A>\ncontract Z\n    associate E is W\nstruct Box<L is Z, P is Addable<Q>, Q is LeftAddable<P>>\n    public func g<T is Copy>(self, t: T) -> T\n        L.(Z).E.(W).D is L.(Z).E.(W).C\n        var x = t\n        let r = x@uniq\n        let k = x\n        r@follow = t\n        return k\n", "ArithmeticDirection_Kd: public func g<T is Copy>(self, t: T) -> T | ArithmeticDirection_Kd: struct Box<L is Z, P is Addable<Q>, Q is LeftAddable<P>> | ComparisonLoanConflict_Kd: let k = x" },
        { "r2.shape2+Wd", "struct Box<T>\n    func f<U>(x: T) -> i32 => 1\n    func f<V>(x: V, n: i32 = 1) -> i32\n        var y = 1\n        let r = y@uniq\n        let k = y\n        r@follow = 2\n        return k\n", "ComparisonLoanConflict_Kd: let k = y | ParameterShapeMismatch_Kd: func f<V>(x: V, n: i32 = 1) -> i32" },
        { "r4.conf+unresT+W", "func f<T is Option<U> and Array<U>, U>(t: T, n: Missing) -> i32\n    var x = 1\n    let r = x@uniq\n    let k = x\n    r@follow = 2\n    return k\n", "ComparisonLoanConflict_Kd: let k = x | InvalidConstraint_Kd: func f<T is Option<U> and Array<U>, U>(t: T, n: Missing) -> i32 | UnresolvedBinding_Kd: func f<T is Option<U> and Array<U>, U>(t: T, n: Missing) -> i32" },
        { "r4.conf+unresTd+W", "func f<T is Option<U> and Array<U>, U>(t: T, n: Missing = 1) -> i32\n    var x = 1\n    let r = x@uniq\n    let k = x\n    r@follow = 2\n    return k\n", "ComparisonLoanConflict_Kd: let k = x | InvalidConstraint_Kd: func f<T is Option<U> and Array<U>, U>(t: T, n: Missing = 1) -> i32 | UnresolvedBinding_Kd: func f<T is Option<U> and Array<U>, U>(t: T, n: Missing = 1) -> i32" },
        { "r4.conf+clU+W", "func f<T is Option<U> and Array<U>, U>(t: T) -> i32\n    let c = func [] () -> Missing\n        var x = 1\n        let r = x@uniq\n        let k = x\n        r@follow = 2\n        return k\n    var y = 1\n    let q = y@uniq\n    let j = y\n    q@follow = 2\n    return j\n", "ComparisonLoanConflict_Kd: let j = y | ComparisonLoanConflict_Kd: let k = x | InvalidConstraint_Kd: func f<T is Option<U> and Array<U>, U>(t: T) -> i32 | UnresolvedBinding_Kd: let c = func [] () -> Missing" },
        { "rv2.conf+dfrU+W", "func f<T is Option<U> and Array<U>, U>(t: T, n: Missing, m: i32 = n) -> i32\n    var x = 1\n    let r = x@uniq\n    let k = x\n    r@follow = 2\n    return k\n", "ComparisonLoanConflict_Kd: let k = x | InvalidConstraint_Kd: func f<T is Option<U> and Array<U>, U>(t: T, n: Missing, m: i32 = n) -> i32 | UnresolvedBinding_Kd: func f<T is Option<U> and Array<U>, U>(t: T, n: Missing, m: i32 = n) -> i32" },
        { "m.prot+locU+uses+W", "group G\n    func g(v: i32) -> i32 => v\n    protected func f() -> i32\n        var y: Missing = 1\n        let z = y\n        y = 2\n        let b = y@ref\n        let c = g(y)\n        let d = func [y] () -> i32 => 0\n        let p = (y, 1)\n        var x = 1\n        let r = x@uniq\n        let k = x\n        r@follow = 2\n        return k\n", "ComparisonLoanConflict_Kd: let k = x | ProtectedPlacement_Kd: protected func f() -> i32 | UnresolvedBinding_Kd: var y: Missing = 1" },
        { "rv2.layout+W", "#Layout(\"c\")\nfunc f() -> i32\n    var x = 1\n    let r = x@uniq\n    let k = x\n    r@follow = 2\n    return k\n", "ComparisonLoanConflict_Kd: let k = x | InvalidLayoutAttribute_Kd: #Layout(\"c\")" },
        // With R7-C3 C3-1's completed gate 2 (contradictory evidence, SPEC 8.3.2: its premise errors fail their facts, not the
        // environment, so the body builds its accesses); two reads of t rest on the premise error (8.2.3), as under a premise conflict
        // (r.conf+Wt, and r2.conf+Tt without W: gate 2's Copy answer for an identity premise error, F's C2 rulings 249 B2, 266 N1).
        { "e.copy+W", "func f<T is Copy and not Copy>(t: T) -> i32\n    var x = 1\n    let r = x@uniq\n    let k = x\n    r@follow = 2\n    return k\n", "ComparisonLoanConflict_Kd: let k = x | InvalidConstraint_Kd: func f<T is Copy and not Copy>(t: T) -> i32" },
        { "e.copy+Wt", "func f<T is Copy and not Copy>(t: T) -> i32\n    var x = 1\n    let r = x@uniq\n    let k = x\n    r@follow = 2\n    let u = t\n    let v = t\n    return k\n", "ComparisonLoanConflict_Kd: let k = x | InvalidConstraint_Kd: func f<T is Copy and not Copy>(t: T) -> i32" },
        { "r.conf+Wt", "func f<T is Option<U> and Array<U>, U>(t: T) -> i32\n    var x = 1\n    let r = x@uniq\n    let k = x\n    r@follow = 2\n    let u = t\n    let v = t\n    return k\n", "ComparisonLoanConflict_Kd: let k = x | InvalidConstraint_Kd: func f<T is Option<U> and Array<U>, U>(t: T) -> i32" },
        { "r2.conf+Tt", "func f<T is Option<U> and Array<U>, U>(t: T) -> i32\n    let u = t\n    let v = t\n    return 0\n", "InvalidConstraint_Kd: func f<T is Option<U> and Array<U>, U>(t: T) -> i32" },
        // A failed #Layout (6.7.1) or a misplaced protected (9.4) on a generic definition a valid caller instantiates, beside a stated Copy
        // premise read twice, a local, a Closure result or a parameter of unresolved Type, a default, a callee needing Copy (F's C2 ruling
        // 268's N3, the Middle's C-413 twins): the failure is no premise, so no judgment of the body reads it (gate 2) and W stands beside
        // the declaration's record.
        { "m.lay+gen+call+W", "#Layout(\"C\")\nfunc g<T is Copy>(t: T) -> i32\n    let a = t\n    let b = t\n    var x = 1\n    let r = x@uniq\n    let k = x\n    r@follow = 2\n    return k\nfunc h() -> i32 => g<i32>(1)\n", "ComparisonLoanConflict_Kd: let k = x | InvalidLayoutAttribute_Kd: #Layout(\"C\")" },
        { "m.lay+gen+cap+call", "#Layout(\"C\")\nfunc g<T is Copy>(t: T) -> i32\n    let c = func [t] () -> i32 => 0\n    let n = c()\n    var x = 1\n    let r = x@uniq\n    let k = x\n    r@follow = 2\n    return k\nfunc h() -> i32 => g<i32>(1)\n", "ComparisonLoanConflict_Kd: let k = x | InvalidLayoutAttribute_Kd: #Layout(\"C\")" },
        { "m.lay+gen+locU+call", "#Layout(\"C\")\nfunc g<T is Copy>(t: T) -> i32\n    var y: Missing = 1\n    let z = y\n    let a = t\n    var x = 1\n    let r = x@uniq\n    let k = x\n    r@follow = 2\n    return k\nfunc h() -> i32 => g<i32>(1)\n", "ComparisonLoanConflict_Kd: let k = x | InvalidLayoutAttribute_Kd: #Layout(\"C\") | UnresolvedBinding_Kd: var y: Missing = 1" },
        { "m.lay+gen+clU+call", "#Layout(\"C\")\nfunc g<T is Copy>(t: T) -> i32\n    let c = func [] () -> Missing => 1\n    let v = c()\n    var x = 1\n    let r = x@uniq\n    let k = x\n    r@follow = 2\n    return k\nfunc h() -> i32 => g<i32>(1)\n", "ComparisonLoanConflict_Kd: let k = x | InvalidLayoutAttribute_Kd: #Layout(\"C\") | UnresolvedBinding_Kd: let c = func [] () -> Missing => 1" },
        { "m.lay+gen+parU+call", "#Layout(\"C\")\nfunc g<T>(t: T, n: Missing) -> i32\n    let z = n\n    var x = 1\n    let r = x@uniq\n    let k = x\n    r@follow = 2\n    return k\nfunc h() -> i32 => g<i32>(1, 2)\n", "ComparisonLoanConflict_Kd: let k = x | InvalidLayoutAttribute_Kd: #Layout(\"C\") | UnresolvedBinding_Kd: func g<T>(t: T, n: Missing) -> i32" },
        { "m.lay+gen+dflt+call", "#Layout(\"C\")\nfunc g<T>(t: T, m: i32 = 3) -> i32\n    var x = 1\n    let r = x@uniq\n    let k = x\n    r@follow = 2\n    return k + m\nfunc h() -> i32 => g<i32>(1)\n", "ComparisonLoanConflict_Kd: let k = x | InvalidLayoutAttribute_Kd: #Layout(\"C\")" },
        { "m.lay+gen+need", "func need<U is Copy>(u: U) -> i32\n    return 0\n#Layout(\"C\")\nfunc g<T>(t: T) -> i32\n    var y: Missing = 1\n    let q = need(y)\n    var x = 1\n    let r = x@uniq\n    let k = x\n    r@follow = 2\n    return k\nfunc h() -> i32 => g<i32>(1)\n", "ComparisonLoanConflict_Kd: let k = x | InvalidLayoutAttribute_Kd: #Layout(\"C\") | UnresolvedBinding_Kd: var y: Missing = 1" },
        { "m.prot+gen+call", "group G\n    protected func g<T is Copy>(t: T) -> i32\n        var y: Missing = 1\n        let z = y\n        let a = t\n        var x = 1\n        let r = x@uniq\n        let k = x\n        r@follow = 2\n        return k\n    func h() -> i32 => g<i32>(1)\n", "ComparisonLoanConflict_Kd: let k = x | ProtectedPlacement_Kd: protected func g<T is Copy>(t: T) -> i32 | UnresolvedBinding_Kd: var y: Missing = 1" },
        // SPEC 9.4.1, 23.1.2 (PLAN G1390): a misplaced protected's record stands beside a syntax recovery.
        { "tw3-f", "open struct L0<X>\n    public var n: i32 = 0\nopen struct B<X> : L0<i32\ngroup G\n    protected func f<T is B<i32>>(x: T) -> i32\n        return 0\n", "MissingSyntax_Kd: open struct B<X> : L0<i32 | ProtectedPlacement_Kd: protected func f<T is B<i32>>(x: T) -> i32" },
        // A Property initializer that does not fit the Property's Type (SPEC 11.6, 10.2) fails the initializer, the node that delivers the
        // value, as a body's delivering node does (F's C2 ruling 266, the Middle's C-413 B1): its value is the Error, so a constructor or a
        // static's initializer delivers no misfitting value (each failed before with InternalInvariant_Kd beside TypeMismatch_Kd), and
        // the Property keeps its Type: a use reads it (its own record where it misfits, 23.1.2), a misplaced protected and a conformance
        // read through the Field are judged (11.9.2). A misplaced protected is a parse record that fails nothing in Binding (SRCCHK SC-4), so
        // the misfit stands beside it as an independent record (SPEC 23.1.2).
        { "b.staticMis", "group G\n    var v: i32 = \"s\"\n", "TypeMismatch_Kd: var v: i32 = \"s\"" },
        { "m.fieldMis", "struct S\n    var p: i32 = \"s\"\n    public init() => ()\n", "TypeMismatch_Kd: var p: i32 = \"s\"" },
        { "m.prot+staticMis", "group G\n    protected var v: i32 = \"s\"\n", "ProtectedPlacement_Kd: protected var v: i32 = \"s\" | TypeMismatch_Kd: protected var v: i32 = \"s\"" },
        { "b.structStaticMis", "struct S\n    public static let p: i32 = \"s\"\n", "MisplacedSyntax_Kd: public static let p: i32 = \"s\" | TypeMismatch_Kd: public static let p: i32 = \"s\"" },
        { "b.fieldMis+use", "struct S\n    public var p: i32 = \"s\"\n    public init() => ()\nfunc h() -> i32\n    let s = S.init()\n    return s.p\n", "TypeMismatch_Kd: public var p: i32 = \"s\"" },
        { "b.fieldMis2", "struct S\n    var p: (i32, i32) = (\"s\", 1)\n    public init() => ()\n", "TypeMismatch_Kd: var p: (i32, i32) = (\"s\", 1)" },
        { "u2.useFit", "group G\n    public let v: i32 = \"s\"\nfunc h() -> i32 => G.v + 1\n", "TypeMismatch_Kd: public let v: i32 = \"s\"" },
        { "u2.useMis", "group G\n    public let v: i32 = \"s\"\nfunc h()\n    let s: string = G.v\n", "TypeMismatch_Kd: let s: string = G.v | TypeMismatch_Kd: public let v: i32 = \"s\"" },
        { "u.fieldUseMis", "struct S\n    public var p: i32 = \"s\"\n    public init() => ()\nfunc h()\n    let s = S.init()\n    let t: string = s.p\n", "TypeMismatch_Kd: let t: string = s.p | TypeMismatch_Kd: public var p: i32 = \"s\"" },
        { "u2.staticInStatic", "group G\n    public let v: i32 = \"s\"\n    public let w: i32 = G.v + 1\n", "TypeMismatch_Kd: public let v: i32 = \"s\"" },
        { "t.prot+staticMis+W", "group G\n    protected var v: i32 = \"s\"\n    func f() -> i32\n        var x = 1\n        let r = x@uniq\n        let k = x\n        r@follow = 2\n        return k\n", "ComparisonLoanConflict_Kd: let k = x | ProtectedPlacement_Kd: protected var v: i32 = \"s\" | TypeMismatch_Kd: protected var v: i32 = \"s\"" },
        { "t.conf+fieldMis+W", "struct Box<T is Option<U> and Array<U>, U>\n    var p: i32 = \"s\"\n    public init() => ()\n    func f() -> i32\n        var x = 1\n        let r = x@uniq\n        let k = x\n        r@follow = 2\n        return k\n", "ComparisonLoanConflict_Kd: let k = x | InvalidConstraint_Kd: struct Box<T is Option<U> and Array<U>, U> | TypeMismatch_Kd: var p: i32 = \"s\"" },
        { "t2.cfm+fieldMis+W", "contract HasCount\n    property count: i32 has get\nstruct S\n    Self is HasCount\n    public var count: i32 = \"s\"\n    public init() => ()\n    func f() -> i32\n        var x = 1\n        let r = x@uniq\n        let k = x\n        r@follow = 2\n        return k\n", "ComparisonLoanConflict_Kd: let k = x | TypeMismatch_Kd: public var count: i32 = \"s\"" },
        { "t2.cfm+fieldMis+use", "contract HasCount\n    property count: i32 has get\nstruct S\n    Self is HasCount\n    public var count: i32 = \"s\"\n    public init() => ()\nfunc size<T is HasCount>(t: ref/T) -> i32\n    return t.count\nfunc h() -> i32\n    let s = S.init()\n    return size<S>(s@ref)\n", "TypeMismatch_Kd: public var count: i32 = \"s\"" },
        // The failed-slot family (its W rows, its expression bodies and its Field, which keep the slot's record alone), a Type height
        // refused at the definition, a case limit, an emptied case set and a premise closure limit (alone, beside W, beside a stated Copy
        // premise, behind a misplaced protected, behind a premise conflict recorded above it, at an enclosing struct: F's C2 ruling 258),
        // the valid-body twins and the controls.
        { "r3.conf+unresR+W", "func f<T is Option<U> and Array<U>, U>(t: T) -> Missing\n    var x = 1\n    let r = x@uniq\n    let k = x\n    r@follow = 2\n    return k\n", "ComparisonLoanConflict_Kd: let k = x | InvalidConstraint_Kd: func f<T is Option<U> and Array<U>, U>(t: T) -> Missing | UnresolvedBinding_Kd: func f<T is Option<U> and Array<U>, U>(t: T) -> Missing" },
        { "r3.prot+unresR+W", "group G\n    protected func f() -> Missing\n        var x = 1\n        let r = x@uniq\n        let k = x\n        r@follow = 2\n        return k\n", "ComparisonLoanConflict_Kd: let k = x | ProtectedPlacement_Kd: protected func f() -> Missing | UnresolvedBinding_Kd: protected func f() -> Missing" },
        { "r3.prot+unresR+E", "group G\n    protected func f() -> Missing => 1\n", "ProtectedPlacement_Kd: protected func f() -> Missing => 1 | UnresolvedBinding_Kd: protected func f() -> Missing => 1" },
        { "r3.shape+unresR", "struct Box<T>\n    func f<U>(x: T) -> i32 => 1\n    func f<V>(x: V) -> Missing => 1\n", "ParameterShapeMismatch_Kd: func f<V>(x: V) -> Missing => 1 | UnresolvedBinding_Kd: func f<V>(x: V) -> Missing => 1" },
        { "p.unresR+W", "func f() -> Missing\n    var x = 1\n    let r = x@uniq\n    let k = x\n    r@follow = 2\n    $abort(\"x\")\n", "ComparisonLoanConflict_Kd: let k = x | UnresolvedBinding_Kd: func f() -> Missing" },
        { "p.unresR+Wr", "func f() -> Missing\n    var x = 1\n    let r = x@uniq\n    let k = x\n    r@follow = 2\n    return k\n", "ComparisonLoanConflict_Kd: let k = x | UnresolvedBinding_Kd: func f() -> Missing" },
        { "p.unresR+V", "func f() -> Missing\n    var x = 1\n    let r = x@uniq\n    r@follow = 2\n    let k = x\n    return k\n", "UnresolvedBinding_Kd: func f() -> Missing" },
        { "r.unresR+E", "func f() -> Missing => 1\n", "UnresolvedBinding_Kd: func f() -> Missing => 1" },
        { "r.unresR+Wd", "func f(n: i32 = 1) -> Missing\n    var x = 1\n    let r = x@uniq\n    let k = x\n    r@follow = 2\n    return k\n", "ComparisonLoanConflict_Kd: let k = x | UnresolvedBinding_Kd: func f(n: i32 = 1) -> Missing" },
        { "r.unresR+Wif", "func f(c: bool) -> Missing\n    var x = 1\n    let r = x@uniq\n    let k = x\n    r@follow = 2\n    if c\n        return k\n    return 0\n", "ComparisonLoanConflict_Kd: let k = x | UnresolvedBinding_Kd: func f(c: bool) -> Missing" },
        { "r2.unresR+Wcl", "func f() -> Missing\n    let c = func [] () -> i32\n        var x = 1\n        let r = x@uniq\n        let k = x\n        r@follow = 2\n        return k\n    return c()\n", "ComparisonLoanConflict_Kd: let k = x | UnresolvedBinding_Kd: func f() -> Missing" },
        { "r2.getE", "struct S\n    public computed p: Missing\n        get() => 1\n", "UnresolvedBinding_Kd: public computed p: Missing" },
        { "r.propU+W", "struct S\n    public computed p: Missing\n        get()\n            var x = 1\n            let r = x@uniq\n            let k = x\n            r@follow = 2\n            return k\n", "ComparisonLoanConflict_Kd: let k = x | UnresolvedBinding_Kd: public computed p: Missing" },
        // F's C2 ruling 308 (DECISIONS Q13): a `protected` member of a group keeps its ProtectedPlacement_Kd beside its declaration's
        // other failure (SPEC 9.4.1, 23.1.2; R7-E2 E2-3a's M1), here and in r4.propPU+setW, r.prot+CL and rc3.prot+lim+Tt.
        { "r3.propP+unresT", "group G\n    protected computed p: Missing\n        get() => 1\n", "ProtectedPlacement_Kd: protected computed p: Missing | UnresolvedBinding_Kd: protected computed p: Missing" },
        { "r4.setR+W", "struct S\n    public computed p: i32\n        get() => 0\n        set(value: Missing)\n            var x = 1\n            let r = x@uniq\n            let k = x\n            r@follow = 2\n", "ComparisonLoanConflict_Kd: let k = x | UnresolvedBinding_Kd: set(value: Missing)" },
        { "r4.propPU+setW", "group G\n    protected computed p: Missing\n        get() => 0\n        set(value: Missing)\n            var x = 1\n            let r = x@uniq\n            let k = x\n            r@follow = 2\n", "ComparisonLoanConflict_Kd: let k = x | ProtectedPlacement_Kd: protected computed p: Missing | UnresolvedBinding_Kd: protected computed p: Missing | UnresolvedBinding_Kd: set(value: Missing)" },
        { "m.unresR+Wexp", "func f() -> Missing\n    var x = 1\n    let r = x@uniq\n    let k = x\n    r@follow = 2\n    return k + 1\n", "ComparisonLoanConflict_Kd: let k = x | UnresolvedBinding_Kd: func f() -> Missing" },
        { "m.unresR+Wloop", "func f(c: bool) -> Missing\n    var x = 1\n    let r = x@uniq\n    let k = x\n    r@follow = 2\n    while c\n        if c\n            return k\n    return 0\n", "ComparisonLoanConflict_Kd: let k = x | UnresolvedBinding_Kd: func f(c: bool) -> Missing" },
        { "m.rv.genR+W", "func g<T>(t: T) -> Missing\n    var x = 1\n    let r = x@uniq\n    let k = x\n    r@follow = 2\n    return k\nfunc h() -> i32\n    g(1)\n    return 0\n", "ComparisonLoanConflict_Kd: let k = x | UnresolvedBinding_Kd: func g<T>(t: T) -> Missing" },
        { "x.resGenArgU+W", "func f() -> Option<Missing>\n    var x = 1\n    let r = x@uniq\n    let k = x\n    r@follow = 2\n    return .None\n", "ComparisonLoanConflict_Kd: let k = x | UnresolvedBinding_Kd: func f() -> Option<Missing>" },
        { "x.resArrU+W", "func f() -> [3 of Missing]\n    var x = 1\n    let r = x@uniq\n    let k = x\n    r@follow = 2\n    $abort(\"x\")\n", "ComparisonLoanConflict_Kd: let k = x | UnresolvedBinding_Kd: func f() -> [3 of Missing]" },
        { "x.resNotType+W", "func f() -> main\n    var x = 1\n    let r = x@uniq\n    let k = x\n    r@follow = 2\n    return k\n", "ComparisonLoanConflict_Kd: let k = x | UnresolvedBinding_Kd: func f() -> main" },
        { "x.resMethodU+W", "struct S\n    var n: i32 = 0\n    func m(self: ref/Self) -> Missing\n        var x = 1\n        let r = x@uniq\n        let k = x\n        r@follow = 2\n        return k\n", "ComparisonLoanConflict_Kd: let k = x | UnresolvedBinding_Kd: func m(self: ref/Self) -> Missing" },
        { "x.resGenU+call+W", "func f<T>(t: T) -> Missing\n    var x = 1\n    let r = x@uniq\n    let k = x\n    r@follow = 2\n    return k\nfunc g() -> i32\n    let m = f(1)\n    return 0\n", "ComparisonLoanConflict_Kd: let k = x | UnresolvedBinding_Kd: func f<T>(t: T) -> Missing" },
        { "x.resRecU+W", "func f(n: i32) -> Missing\n    var x = 1\n    let r = x@uniq\n    let k = x\n    r@follow = 2\n    return f(n)\n", "ComparisonLoanConflict_Kd: let k = x | UnresolvedBinding_Kd: func f(n: i32) -> Missing" },
        { "x.accStaticGetU+W", "group G\n    public computed p: Missing\n        get()\n            var x = 1\n            let r = x@uniq\n            let k = x\n            r@follow = 2\n            return k\n", "ComparisonLoanConflict_Kd: let k = x | UnresolvedBinding_Kd: public computed p: Missing" },
        { "y.resTupleU+W", "func f() -> (i32, Missing)\n    var x = 1\n    let r = x@uniq\n    let k = x\n    r@follow = 2\n    return (k, 1)\n", "ComparisonLoanConflict_Kd: let k = x | UnresolvedBinding_Kd: func f() -> (i32, Missing)" },
        { "y.resLoopU+W", "func f() -> Missing\n    var x = 1\n    let r = x@uniq\n    let k = x\n    r@follow = 2\n    while true\n        return k\n", "ComparisonLoanConflict_Kd: let k = x | UnresolvedBinding_Kd: func f() -> Missing" },
        { "z.resHeight+W", "contract HasItem\n    associate Item\nstruct D0<T>\n    Self is HasItem\n    associate HasItem.Item is (T, i32)\nstruct D1<T>\n    Self is HasItem\n    associate HasItem.Item is D0<D0<T>.Item>.Item\nstruct D2<T>\n    Self is HasItem\n    associate HasItem.Item is D1<D1<T>.Item>.Item\nstruct D3<T>\n    Self is HasItem\n    associate HasItem.Item is D2<D2<T>.Item>.Item\nstruct D4<T>\n    Self is HasItem\n    associate HasItem.Item is D3<D3<T>.Item>.Item\nstruct D5<T>\n    Self is HasItem\n    associate HasItem.Item is D4<D4<T>.Item>.Item\nstruct D6<T>\n    Self is HasItem\n    associate HasItem.Item is D5<D5<T>.Item>.Item\nstruct D7<T>\n    Self is HasItem\n    associate HasItem.Item is D6<D6<T>.Item>.Item\nstruct D8<T>\n    Self is HasItem\n    associate HasItem.Item is D7<D7<T>.Item>.Item\nstruct D9<T>\n    Self is HasItem\n    associate HasItem.Item is D8<D8<T>.Item>.Item\nstruct D10<T>\n    Self is HasItem\n    associate HasItem.Item is D9<D9<T>.Item>.Item\nstruct D11<T>\n    Self is HasItem\n    associate HasItem.Item is D10<D10<T>.Item>.Item\nstruct D12<T>\n    Self is HasItem\n    associate HasItem.Item is D11<D11<T>.Item>.Item\nfunc f() -> D12<(D12<i32>.Item, i32)>.Item\n    var y = 1\n    let r = y@uniq\n    let k = y\n    r@follow = 2\n    $abort(\"x\")\n", "ComparisonLoanConflict_Kd: let k = y | TypeHeightLimit_Kd: func f() -> D12<(D12<i32>.Item, i32)>.Item" },
        { "z.resProj+W", "func f<T>(t: T) -> T.Item\n    var x = 1\n    let r = x@uniq\n    let k = x\n    r@follow = 2\n    $abort(\"x\")\n", "ComparisonLoanConflict_Kd: let k = x | UnresolvedBinding_Kd: func f<T>(t: T) -> T.Item" },
        { "z.accSelfU+W", "struct S\n    public computed p: i32\n        get(self: ref/Missing)\n            var x = 1\n            let r = x@uniq\n            let k = x\n            r@follow = 2\n            return k\n", "ComparisonLoanConflict_Kd: let k = x | UnresolvedBinding_Kd: get(self: ref/Missing)" },
        { "r2.fieldU", "struct S\n    var p: Missing = 1\n    public init() => ()\n", "UnresolvedBinding_Kd: var p: Missing = 1" },
        // B1's guards (ruling 266): a generic Field's misfit; a Property without a Type whose initializer failed (two records; its use
        // rests); a Field beyond the case bound, whose initializer stays unpublished with a valid own Type, beside a written and an
        // implicit constructor, each beyond the bound too (they share the struct's binders), so no constructor builds it.
        { "b.fieldMisGen", "struct Box<T>\n    var p: T = 1\n    public init() => ()\n", "TypeMismatch_Kd: var p: T = 1" },
        { "u2.noHeaderType", "group G\n    public let v = missing\nfunc h() -> i32 => G.v\n", "ExpectedSyntax_Kd: public let v = missing | UnresolvedBinding_Kd: public let v = missing" },
        { "c.fieldCL", "struct Box<s/T, q/U>\n    var n: i32 = 1\n    public init() => ()\n", "OwnershipCaseLimit_Kd: public init() => () | OwnershipCaseLimit_Kd: var n: i32 = 1" },
        { "c.fieldCLimp", "struct Box<s/T, q/U>\n    var n: i32 = 1\n", "OwnershipCaseLimit_Kd: struct Box<s/T, q/U> | OwnershipCaseLimit_Kd: var n: i32 = 1" },
        // F's C2 ruling 311 (DECISIONS Q13, record selection; the cause goes to ruling 298's follow-up unit): R7-C3's premise
        // judgment records the height refusal at `func f` and at the premise's `D12<i32>.Item`.
        { "rh.f+W", "contract HasItem\n    associate Item\nstruct D0<T>\n    Self is HasItem\n    associate HasItem.Item is (T, i32)\nstruct D1<T>\n    Self is HasItem\n    associate HasItem.Item is D0<D0<T>.Item>.Item\nstruct D2<T>\n    Self is HasItem\n    associate HasItem.Item is D1<D1<T>.Item>.Item\nstruct D3<T>\n    Self is HasItem\n    associate HasItem.Item is D2<D2<T>.Item>.Item\nstruct D4<T>\n    Self is HasItem\n    associate HasItem.Item is D3<D3<T>.Item>.Item\nstruct D5<T>\n    Self is HasItem\n    associate HasItem.Item is D4<D4<T>.Item>.Item\nstruct D6<T>\n    Self is HasItem\n    associate HasItem.Item is D5<D5<T>.Item>.Item\nstruct D7<T>\n    Self is HasItem\n    associate HasItem.Item is D6<D6<T>.Item>.Item\nstruct D8<T>\n    Self is HasItem\n    associate HasItem.Item is D7<D7<T>.Item>.Item\nstruct D9<T>\n    Self is HasItem\n    associate HasItem.Item is D8<D8<T>.Item>.Item\nstruct D10<T>\n    Self is HasItem\n    associate HasItem.Item is D9<D9<T>.Item>.Item\nstruct D11<T>\n    Self is HasItem\n    associate HasItem.Item is D10<D10<T>.Item>.Item\nstruct D12<T>\n    Self is HasItem\n    associate HasItem.Item is D11<D11<T>.Item>.Item\nfunc f<\n    T is D12<(D12<i32>.Item, i32)> and HasItem\n>(x: i32) -> i32\n    T.Item is Sealed\n    var y = 1\n    let r = y@uniq\n    let k = y\n    r@follow = 2\n    return k\n", "TypeHeightLimit_Kd: func f< | TypeHeightLimit_Kd: T is D12<(D12<i32>.Item, i32)> and HasItem" },
        { "r.cl+W", "func f<s/T, q/U>(a: s/T, b: q/U) -> i32\n    var x = 1\n    let r = x@uniq\n    let k = x\n    r@follow = 2\n    return k\n", "OwnershipCaseLimit_Kd: func f<s/T, q/U>(a: s/T, b: q/U) -> i32" },
        { "r.prot+CL", "group G\n    protected func f<s/T, q/U>(a: s/T, b: q/U) -> i32\n        var x = 1\n        let r = x@uniq\n        let k = x\n        r@follow = 2\n        return k\n", "OwnershipCaseLimit_Kd: protected func f<s/T, q/U>(a: s/T, b: q/U) -> i32 | ProtectedPlacement_Kd: protected func f<s/T, q/U>(a: s/T, b: q/U) -> i32" },
        { "r.empty+W", "func f<s/T>(a: s/T) -> i32\n    s is ref\n    s is uniq\n    var x = 1\n    let r = x@uniq\n    let k = x\n    r@follow = 2\n    return k\n", "InvalidConstraint_Kd: func f<s/T>(a: s/T) -> i32 | ComparisonLoanConflict_Kd: let k = x" },
        { "rc3.lim+W+Tt", "contract C\n    associate X\nstruct L\n    Self is C\n    associate C.X is i32\n    public var v: i32\nstruct B<A is C>\n    Self is C\n    associate C.X is A.(C).X\n    public var a: A\nfunc f<T is B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<L>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>, V is T.(C).X>(x: V) -> i32\n    let u = x\n    let w = x\n    var y = 1\n    let r = y@uniq\n    let k = y\n    r@follow = 2\n    return k\n", "AnalysisLimit_Kd: func f<T is B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<L>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>, V is T.(C).X>(x: V) -> i32" },
        { "rc3.lim+Tt", "contract C\n    associate X\nstruct L\n    Self is C\n    associate C.X is i32\n    public var v: i32\nstruct B<A is C>\n    Self is C\n    associate C.X is A.(C).X\n    public var a: A\nfunc f<T is B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<L>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>, V is T.(C).X>(x: V) -> i32\n    let u = x\n    let w = x\n    return 0\n", "AnalysisLimit_Kd: func f<T is B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<L>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>, V is T.(C).X>(x: V) -> i32" },
        { "rc3.lim+W", "contract C\n    associate X\nstruct L\n    Self is C\n    associate C.X is i32\n    public var v: i32\nstruct B<A is C>\n    Self is C\n    associate C.X is A.(C).X\n    public var a: A\nfunc f<T is B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<L>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>, V is T.(C).X>(x: ref/V) -> i32\n    var y = 1\n    let r = y@uniq\n    let k = y\n    r@follow = 2\n    return k\n", "AnalysisLimit_Kd: func f<T is B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<L>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>, V is T.(C).X>(x: ref/V) -> i32" },
        { "rc3.lim+Vc+W", "contract C\n    associate X\nstruct L\n    Self is C\n    associate C.X is i32\n    public var v: i32\nstruct B<A is C>\n    Self is C\n    associate C.X is A.(C).X\n    public var a: A\nfunc f<T is B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<L>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>, V is T.(C).X and Copy>(x: V) -> i32\n    let u = x\n    let w = x\n    var y = 1\n    let r = y@uniq\n    let k = y\n    r@follow = 2\n    return k\n", "AnalysisLimit_Kd: func f<T is B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<L>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>, V is T.(C).X and Copy>(x: V) -> i32" },
        { "rc3.prot+lim+Tt", "contract C\n    associate X\nstruct L\n    Self is C\n    associate C.X is i32\n    public var v: i32\nstruct B<A is C>\n    Self is C\n    associate C.X is A.(C).X\n    public var a: A\ngroup G\n    protected func f<T is B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<L>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>, V is T.(C).X>(x: V) -> i32\n        let u = x\n        let w = x\n        return 0\n", "AnalysisLimit_Kd: protected func f<T is B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<L>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>, V is T.(C).X>(x: V) -> i32 | ProtectedPlacement_Kd: protected func f<T is B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<L>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>, V is T.(C).X>(x: V) -> i32" },
        { "rc3.conf+lim+Tt", "contract C\n    associate X\nstruct L\n    Self is C\n    associate C.X is i32\n    public var v: i32\nstruct B<A is C>\n    Self is C\n    associate C.X is A.(C).X\n    public var a: A\nfunc f<T is B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<L>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>, V is T.(C).X, S is Option<U> and Array<U>, U>(x: V) -> i32\n    let u = x\n    let w = x\n    return 0\n", "InvalidConstraint_Kd: func f<T is B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<L>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>, V is T.(C).X, S is Option<U> and Array<U>, U>(x: V) -> i32" },
        { "rc3.conf+lim+W", "contract C\n    associate X\nstruct L\n    Self is C\n    associate C.X is i32\n    public var v: i32\nstruct B<A is C>\n    Self is C\n    associate C.X is A.(C).X\n    public var a: A\nfunc f<T is B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<L>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>, V is T.(C).X, S is Option<U> and Array<U>, U>(x: ref/V) -> i32\n    var y = 1\n    let r = y@uniq\n    let k = y\n    r@follow = 2\n    return k\n", "InvalidConstraint_Kd: func f<T is B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<L>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>, V is T.(C).X, S is Option<U> and Array<U>, U>(x: ref/V) -> i32" },
        { "rc3.outer+conf+Tt", "contract C\n    associate X\nstruct L\n    Self is C\n    associate C.X is i32\n    public var v: i32\nstruct B<A is C>\n    Self is C\n    associate C.X is A.(C).X\n    public var a: A\nstruct Holder<T is B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<L>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>, V is T.(C).X>\n    var n: i32 = 0\n    func m<S is Option<U> and Array<U>, U>(self: ref/Self, x: V) -> i32\n        let u = x\n        let w = x\n        return 0\n", "InvalidConstraint_Kd: func m<S is Option<U> and Array<U>, U>(self: ref/Self, x: V) -> i32 | AnalysisLimit_Kd: struct Holder<T is B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<L>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>, V is T.(C).X>" },
        { "k.prot+V", "group G\n    protected func f() -> i32\n        var x = 1\n        let r = x@uniq\n        r@follow = 2\n        let k = x\n        return k\n", "ProtectedPlacement_Kd: protected func f() -> i32" },
        { "r.propP+V", "group G\n    protected computed p: i32\n        get()\n            var x = 1\n            let r = x@uniq\n            r@follow = 2\n            let k = x\n            return k\n", "ProtectedPlacement_Kd: protected computed p: i32" },
        { "e.copy+V", "func f<T is Copy and not Copy>(t: T) -> i32\n    var x = 1\n    let r = x@uniq\n    r@follow = 2\n    let k = x\n    return k\n", "InvalidConstraint_Kd: func f<T is Copy and not Copy>(t: T) -> i32" },
        { "r4.conf+Vb", "func f<T is Option<U> and Array<U>, U>(t: T) -> i32\n    var x = 1\n    let k = x\n    return k\n", "InvalidConstraint_Kd: func f<T is Option<U> and Array<U>, U>(t: T) -> i32" },
        { "d.V", "func f<T is Copy>(t: T) -> i32\n    var x = 1\n    let r = x@uniq\n    r@follow = 2\n    let k = x\n    return k\n", string.Empty },
        { "r4.d.V", "struct S\n    public computed p: i32\n        get() => 1\n        set(value: i32)\n            let k = value\nfunc f<T is Copy>(t: T) -> i32\n    let c = func [] () -> i32 => 1\n    let u = t\n    let v = t\n    return c()\n", string.Empty },
        { "d.W", "func f<T is Copy>(t: T) -> i32\n    var x = 1\n    let r = x@uniq\n    let k = x\n    r@follow = 2\n    return k\n", "ComparisonLoanConflict_Kd: let k = x" },
        { "k.shape+W", "struct Box<T>\n    func f<U>(x: T) -> i32\n        var y = 1\n        let r = y@uniq\n        let k = y\n        r@follow = 2\n        return k\n    func f<V>(x: V) -> i32 => 1\n", "ComparisonLoanConflict_Kd: let k = y | ParameterShapeMismatch_Kd: func f<V>(x: V) -> i32 => 1" },
        { "r.sig+W", "struct Box<T is Copy>\n    var v: T\nfunc f<T>(b: Box<T>) -> i32\n    var x = 1\n    let r = x@uniq\n    let k = x\n    r@follow = 2\n    return k\n", "ComparisonLoanConflict_Kd: let k = x | UnprovenConstraint_Kd: func f<T>(b: Box<T>) -> i32" },
        { "p.unresR+Wc", "func f() -> Missing\n    var x = 1\n    let r = x@uniq\n    let k = x\n    r@follow = 2\n    return k\nfunc g() -> i32\n    let m = f()\n    var y = 1\n    let q = y@uniq\n    let n = y\n    q@follow = 2\n    return n\n", "ComparisonLoanConflict_Kd: let k = x | ComparisonLoanConflict_Kd: let n = y | UnresolvedBinding_Kd: func f() -> Missing" },
        { "r4.clU+W", "func f() -> i32\n    let c = func [] () -> Missing\n        var x = 1\n        let r = x@uniq\n        let k = x\n        r@follow = 2\n        return k\n    return 0\n", "ComparisonLoanConflict_Kd: let k = x | UnresolvedBinding_Kd: let c = func [] () -> Missing" },
        { "r4.unresTd", "func g(n: Missing = 1) -> i32 => 0\n", "UnresolvedBinding_Kd: func g(n: Missing = 1) -> i32 => 0" },
        // PLAN G1073's MIR rows (rule W at the instance collector, a held value of no Type): a generic body that holds a value of no Type
        // (a failed local's statement, a Closure of a failed parameter) and a valid call reaches; its instance has no layout obligation for it.
        { "rv.genU+call", "func g<T>(t: T) -> i32\n    let y: Missing = 1\n    return 0\nfunc h() -> i32\n    return g(1)\n", "UnresolvedBinding_Kd: let y: Missing = 1" },
        { "rv.genCl+call", "func g<T>(t: T) -> i32\n    let c = func (x: Missing) -> i32 => 1\n    return 0\nfunc h() -> i32\n    return g(1)\n", "UnresolvedBinding_Kd: let c = func (x: Missing) -> i32 => 1" },
        { "c1.genHeldW", "func g<T>(t: T) -> i32\n    let y: Missing = 1\n    var x = 1\n    let r = x@uniq\n    let k = x\n    r@follow = 2\n    return k\nfunc h() -> i32\n    return g(1)\n", "ComparisonLoanConflict_Kd: let k = x | UnresolvedBinding_Kd: let y: Missing = 1" },
        // A Closure whose parameter or result slot failed (PLAN G1110, DECISIONS R5-M63 (1) as amended): its creation fails, its body is
        // published with the failed slot, so the body's W, a captured value's TransferRequired_Kd, an inferred result's refuted source
        // and a nested receiver's InvalidAssignment_Kd are kept beside the slot's record (each failed before).
        { "d.pW", "func f() -> i32\n    let c = func [] (v: Missing) -> i32\n        var x = 1\n        let r = x@uniq\n        let k = x\n        r@follow = 2\n        return k\n    return 0\n", "ComparisonLoanConflict_Kd: let k = x | UnresolvedBinding_Kd: let c = func [] (v: Missing) -> i32" },
        { "d.rW", "func f(b: bool) -> i32\n    let c = func [b] ()\n        var x = 1\n        let r = x@uniq\n        let k = x\n        r@follow = 2\n        if b\n            return k\n        return \"a\"\n    return 0\n", "ComparisonLoanConflict_Kd: let k = x | TypeMismatch_Kd: let c = func [b] ()" },
        { "d.prW", "func f(b: bool) -> i32\n    let c = func [b] (v: Missing)\n        var x = 1\n        let r = x@uniq\n        let k = x\n        r@follow = 2\n        if b\n            return k\n        return \"a\"\n    return 0\n", "ComparisonLoanConflict_Kd: let k = x | TypeMismatch_Kd: let c = func [b] (v: Missing) | UnresolvedBinding_Kd: let c = func [b] (v: Missing)" },
        { "d.callW", "func f() -> i32\n    let c = func [] (v: Missing) -> i32\n        var x = 1\n        let r = x@uniq\n        let k = x\n        r@follow = 2\n        return k\n    let n = c(1)\n    var y = 1\n    let q = y@uniq\n    let j = y\n    q@follow = 2\n    return j\n", "ComparisonLoanConflict_Kd: let j = y | ComparisonLoanConflict_Kd: let k = x | UnresolvedBinding_Kd: let c = func [] (v: Missing) -> i32" },
        { "d.nestIn", "func f() -> i32\n    let o = func [] () -> i32\n        let i = func [] (v: Missing) -> i32\n            var x = 1\n            let r = x@uniq\n            let k = x\n            r@follow = 2\n            return k\n        return 0\n    return o()\n", "ComparisonLoanConflict_Kd: let k = x | UnresolvedBinding_Kd: let i = func [] (v: Missing) -> i32" },
        { "loc", "func f() -> i32\n    let c = func [] (v: Missing)\n        let local: i32 = 1\n        return local@ref\n    return 0\n", "UnresolvedBinding_Kd: let c = func [] (v: Missing) | UnsatisfiedOriginRelation_Kd: return local@ref" },
        { "omit", "func f() -> i32\n    var x = 1\n    let r = x@uniq\n    let c = func (v: Missing) -> i32 => r@follow\n    return 0\n", "TransferRequired_Kd: let c = func (v: Missing) -> i32 => r@follow | UnresolvedBinding_Kd: let c = func (v: Missing) -> i32 => r@follow" },
        { "recv", "func f() -> i32\n    var x = 1\n    let o = func [var x] () -> i32\n        let i = func [x@uniq] (v: Missing) -> i32 => 0\n        return 1\n    return o()\n", "InvalidAssignment_Kd: return o() | UnresolvedBinding_Kd: let i = func [x@uniq] (v: Missing) -> i32 => 0" },
        { "gen", "func g<T is Copy>(value: T) -> i32\n    let c = func [value] (v: Missing) -> i32\n        var x = 1\n        let r = x@uniq\n        let k = x\n        r@follow = 2\n        return k\n    return 0\nfunc f() -> i32 => g(1)\n", "ComparisonLoanConflict_Kd: let k = x | UnresolvedBinding_Kd: let c = func [value] (v: Missing) -> i32" },
        { "resInfW", "func f(b: bool) -> i32\n    let c = func [b] ()\n        var x = 1\n        let r = x@uniq\n        let k = x\n        r@follow = 2\n        if b\n            return 1\n        return \"a\"\n    return 0\n", "ComparisonLoanConflict_Kd: let k = x | TypeMismatch_Kd: return 1" },
        // A stored exclusive reference delivered into a failed slot is Reborrowed at its own Type, its fit unjudged (DECISIONS R7-M64; PLAN
        // G2012): a declared result, and a Closure's inferred result over a failed source or a nested join's conflict, beside the slot's
        // record alone. Each has an InternalInvariant_Kd at `u` before.
        { "reb.res", "func f(u: uniq/i64) -> Missing => u\n", "UnresolvedBinding_Kd: func f(u: uniq/i64) -> Missing => u" },
        { "reb.cl", "func f(u: uniq/i64)\n    let c = func [u@move] (b: bool) => (if b => u else => missing)\n", "UnresolvedBinding_Kd: let c = func [u@move] (b: bool) => (if b => u else => missing)" },
        { "reb.clJoin", "func f(x: i64, u: uniq/i64)\n    let c = func [x, u@move] (b: bool) => (if b => (if b => x else => b) else => u)\n", "TypeMismatch_Kd: let c = func [x, u@move] (b: bool) => (if b => (if b => x else => b) else => u)" },
        // A transfer's result of no Type in transit (SPEC 16.2.2; PLAN G2012): a join that rests on its function's failed result, returned or
        // exited from an inner scope, is moved into the result temp of no Type beside the function's record alone. Each has an
        // InternalInvariant_Kd at its transfer before.
        { "tr.join", "func idt<T>(v: T) -> T => v@move\nfunc f(x: i64, w: i32)\n    let q = func [x, w] (a: bool, b: bool)\n        if a => return (if b => x else => idt(1))\n        return w\n", "TypeMismatch_Kd: let q = func [x, w] (a: bool, b: bool)" },
        { "tr.both", "func idt<T>(v: T) -> T => v@move\nfunc f(x: i64, w: i32)\n    let q = func [x, w] (a: bool, b: bool)\n        if a => return (if b => x else => idt(1))\n        return (if b => w else => idt(2))\n", "TypeMismatch_Kd: let q = func [x, w] (a: bool, b: bool)" },
        { "tr.whole", "func idt<T>(v: T) -> T => v@move\nfunc f(x: i64, w: i32)\n    let q = func [x, w] (a: bool, b: bool)\n        if a => return (if b => (x, 1) else => (2, 2))\n        return w\n", "TypeMismatch_Kd: let q = func [x, w] (a: bool, b: bool)" },
        { "tr.loop", "func idt<T>(v: T) -> T => v@move\nfunc f(x: i64, w: i32)\n    let q = func [x, w] (a: bool, b: bool)\n        if a => return (loop\n                if b => exit x\n                exit idt(1)\n        )\n        return w\n", "TypeMismatch_Kd: let q = func [x, w] (a: bool, b: bool)" },
        // A transfer's result of no Type in transit into a Field whose own Type failed (SPEC 6.3.3, 16.2.2; PLAN G2915): a construct that
        // leaves a scope with its result, a constructor's or a constructorless layer's initializer, itself or a part of another construct,
        // beside the Field's record alone, or beside the body's own MovedPlace_Kd and Loan conflict, as in the typed twin. Each has an
        // InternalInvariant_Kd at its construct before, and no record of its body.
        { "fld.do", "struct S\n    public var a: Missing = label b: do\n        let m: i32 = 2\n        exit to b m\n    public init() => ()\n", "UnresolvedBinding_Kd: public var a: Missing = label b: do" },
        { "fld.loop", "struct S {origin z}\n    public let p: ref{z}/i32\n    public var a: Missing = label b: loop\n        exit to b 3\n", "UnresolvedBinding_Kd: public var a: Missing = label b: loop" },
        { "fld.inner", "struct S\n    public var a: Missing = if 1 == 1 => (label b: do\n        var t: Array<i32> = []\n        t.append(1)\n        exit to b t@move\n    ) else => []\n    public init() => ()\n", "UnresolvedBinding_Kd: public var a: Missing = if 1 == 1 => (label b: do" },
        { "fld.do+M", "struct S\n    public var a: Missing = label b: do\n        let t: Array<i32> = []\n        let u = t@move\n        let v = t@move\n        exit to b 3\n    public init() => ()\n", "MovedPlace_Kd: let v = t@move | UnresolvedBinding_Kd: public var a: Missing = label b: do" },
        { "fld.do+W", "struct S\n    public var a: Missing = label b: do\n        var x = 1\n        let r = x@uniq\n        let k = x\n        r@follow = 2\n        exit to b k\n    public init() => ()\n", "ComparisonLoanConflict_Kd: let k = x | UnresolvedBinding_Kd: public var a: Missing = label b: do" },
        // PLAN G1073 with A5's write slots (MirBorrows.Holders' Whole): a failed result delivered after a Scope Exit (a match arm's
        // return) beside a write through `uniq`; with gate 1's exclusion deleted its delivery reads a whole Place of no Type, no
        // reference (MirCases.KnownTypeOf): a guard (CheckFaulted_Kd there before the dev merge's conversion).
        { "wh.xchgArmU", "struct RS {origin s}\n    public let r: ref{s}/u8\n    public let n: u64\n    public init(r: ref{s}/u8, n: u64)\n        self.r = r\n        self.n = n\nfunc mk(x: uniq/i32) -> Result<uniq/i32, u64> => .Ok(x)\nfunc f() -> Missing\n    var kk: u8 = 1\n    let s = RS.init(r: kk@ref, n: 3)\n    var b: i32 = 0\n    var res: Result<uniq/i32, u64> = .Err(s.n)\n    let old = res@exchange(mk(b@uniq))\n    match old@move\n        .Ok(_) => return 0\n        .Err(let e)\n            let k = e\n            return 1\n", "UnresolvedBinding_Kd: func f() -> Missing" },
        { "r2.free+Tt", "func f<T, U>(t: T) -> i32\n    let u = t\n    let v = t\n    return 0\n", "TransferRequired_Kd: let u = t | TransferRequired_Kd: let v = t" },
        // SPEC 10.5.4, 23.1.2 (G812 rulings 174-181 at A5): the body of a literal in a stored Property's initializer is bound once, so its own Loan
        // conflict is reported (f2Li); f2v is the valid twin.
        { "f2Li", "group Tools\n    public func keep(x: ref/i32) -> ref{x}/i32 => x\n    public func take(text: string) => ()\n    public func apply<R>(f: () -> R) -> R => f()\n    public func feed(f: (string) -> i32) -> i32 => f(\"x\")\n    public func two(a: string, b: string) -> i32 => 0\ngroup V\n    let a: i32 = match Option.Some(1)\n        Option.Some(let x) => x\n        .None\n            let g = func () -> i32\n                var c: i32 = 1\n                let r = Tools.keep(c@ref)\n                c = 2\n                return r@follow\n            yield g()\n", "ComparisonLoanConflict_Kd: c = 2" },
        { "f2v", "group Tools\n    public func keep(x: ref/i32) -> ref{x}/i32 => x\n    public func take(text: string) => ()\n    public func apply<R>(f: () -> R) -> R => f()\n    public func feed(f: (string) -> i32) -> i32 => f(\"x\")\n    public func two(a: string, b: string) -> i32 => 0\ngroup V\n    let a: i32 = match Option.Some(1)\n        Option.Some(let x) => x\n        .None\n            let g = func () -> i32\n                var c: i32 = 1\n                let r = Tools.keep(c@ref)\n                let n = r@follow\n                c = 2\n                return n\n            yield g()\n", string.Empty },
    };

    [Theory]
    [MemberData(nameof(FailedDefinitionBodyRows))]
    public void ABodyOfAFailedDefinitionKeepsItsIndependentRecords(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines($"{form} [G1071]", "public func main() => ()\n" + program, records);

    private static string[] Codes(string declarations)
        => [.. DiagnosticCorpus.Check(declarations + "public func main()\n    let x: i32 = 1\n").Diagnostics.Select(static x => x.Code).Order(StringComparer.Ordinal)];

    // A program's records as code and shown text, in order, but those located in its clause's line (`start`, `length`).
    private static string[] Records(string source, int start, int length)
        => [.. DiagnosticCorpus.Check(source).Diagnostics
            .Where(x => x.Span is not { } span || span.Start < start || span.Start >= start + length)
            .Select(x => x.Code + " " + (x.Span is { } span ? source.Substring(span.Start, span.Length) : string.Empty))
            .Order(StringComparer.Ordinal)];
}
