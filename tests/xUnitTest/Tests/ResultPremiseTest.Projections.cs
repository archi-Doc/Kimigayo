// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// SPEC 8.2.3, 15.6.1: what a written projection's subject, its Contract reference and the projection itself need belongs to the place where it is
// written: in a signature a premise that the body assumes and each use proves, in a header that restates its original's contract the original's to
// give, in a body a row there.
public partial class ResultPremiseTest
{
    private const string Projections = "contract Src\n    associate Item\n" +
        "contract Kx<A>\n    associate Item\n" +
        "struct Win {origin a, origin b}\n    a outlives b\n    Self is Src\n    associate Src.Item is i32\n    public let w: Option<ref{a}/i32>\n    public init() => self.w = .None\n" +
        "struct Px<T>\n    Self is Src\n    associate Src.Item is i32\n    Self is Kx<T>\n    associate Kx<T>.Item is i32\n    public init() => ()\n" +
        "struct Need<T is Copy>\n    public init() => ()\n";

    // Each body gives a borrow of `p` for one of `q`, which the written Win{a: p, b: q} alone relates; so the use that takes it proves `s outlives t`.
    [Theory]
    [InlineData("a subject", "func h {origin p, origin q} (x: ref{p}/i32, y: ref{q}/i32, w: Option<Win{a: p, b: q}.(Src).Item>) -> Option<ref{q}/i32> => .Some(x)\n", "h(x, y, .None)")]
    [InlineData("a subject's argument", "func h {origin p, origin q} (x: ref{p}/i32, y: ref{q}/i32, w: Option<Px<Option<Win{a: p, b: q}>>.(Src).Item>) -> Option<ref{q}/i32> => .Some(x)\n", "h(x, y, .None)")]
    [InlineData("a Contract reference", "func h {origin p, origin q} (x: ref{p}/i32, y: ref{q}/i32, w: Option<Px<Option<Win{a: p, b: q}>>.(Kx<Option<Win{a: p, b: q}>>).Item>) -> Option<ref{q}/i32> => .Some(x)\n", "h(x, y, .None)")]
    [InlineData("a result", "func h(x: ref/i32, y: ref/i32) -> (Option<ref{y}/i32>, Option<Win{a: x, b: y}.(Src).Item>) => (.Some(x), .None)\n", "h(x, y).0")]
    [InlineData("a method", "", "k.take(.None)", "k", "    public func take(self: uniq/Self, w: Option<Win{a: p, b: q}.(Src).Item>) -> Option<ref{q}/i32> => self.x\n")]
    [InlineData("a computed Property", "", "k.got.1", null, "    public computed got: (Option<Win{a: p, b: q}.(Src).Item>, Option<ref{q}/i32>)\n        get() => (.None, self.x)\n")]
    [InlineData("a layer in a computed Property", "", "k.got.1", null, "    public computed got: (Option<Slice<ref{p}/i32>{q}.(Indexable<isize>).Element>, Option<ref{q}/i32>)\n        get() => (.None, self.x)\n")]
    [InlineData("a requirement", "contract Op\n    func h {origin p, origin q} (self: ref/Self, x: ref{p}/i32, y: ref{q}/i32, w: Option<Win{a: p, b: q}.(Src).Item>) -> Option<ref{q}/i32>\nstruct Pl\n    Self is Op\n    public init() => ()\n    public func h {origin p, origin q} (self: ref/Self, x: ref{p}/i32, y: ref{q}/i32, w: Option<Win{a: p, b: q}.(Src).Item>) -> Option<ref{q}/i32> => .Some(x)\n", "Pl.init().h(x, y, .None)")]
    public void AWrittenProjectionIsAPremiseOfItsSignature(string form, string declared, string use, string? at = null, string member = "")
    {
        foreach (var given in new[] { "    s outlives t\n", string.Empty })
        {
            var source = Projections + "struct Hold {origin p, origin q}\n    public let x: Option<ref{p}/i32>\n    public let y: Option<ref{q}/i32>\n    public init()\n        self.x = .None\n        self.y = .None\n" + member + declared +
                $"func c {{origin s, origin t}} (k: uniq/Hold{{p: s, q: t}}, x: ref{{s}}/i32, y: ref{{t}}/i32) -> Option<ref{{t}}/i32>\n{given}    return {use}\n";
            OriginRelationDiagnosticTest.AssertRecords($"{form} {given}", source, given.Length != 0 ? string.Empty : $"UnprovenOriginRelation_Kd {at ?? use}", null);
        }
    }

    // SPEC 11.4, 15.3.4, 15.6.1: a computed Property's header is its getter's result, so a clause of the getter holds there too: a nested result, which is proven
    // where it is written, rests on it. The relation the wrong way round, or stated by nobody, proves none.
    [Theory]
    [InlineData("            p outlives q\n", "")]
    [InlineData("            q outlives p\n", "UnprovenOriginRelation_Kd Slice<ref{p}/i32>{q}")]
    [InlineData("", "UnprovenOriginRelation_Kd Slice<ref{p}/i32>{q}")]
    public void AHeaderHasTheClausesOfItsGetter(string clause, string records)
    {
        foreach (var written in new[] { "Slice<ref{p}/i32>{q}", "Slice<ref{p}/i32>{q}.(Indexable<isize>).Element" })
        {
            var source = $"struct Hold {{origin p, origin q}}\n    public let x: Option<ref{{p}}/i32>\n    public let y: Option<ref{{q}}/i32>\n    public init()\n        self.x = .None\n        self.y = .None\n" +
                $"    public computed got: Option<() -> {written}>\n        get()\n{clause}            return .None\n";
            OriginRelationDiagnosticTest.AssertRecords(written, source, records, null);
        }
    }

    // SPEC 15.3.4, 15.6.1: a nested result is proven where it is written, so what a projection in it needs is no premise of the signature around it: the
    // subject has the one record that the same Type written alone has there.
    [Theory]
    [InlineData("Win{a: p, b: q}", "Win{a: p, b: q}")]
    [InlineData("Win{a: p, b: q}.(Src).Item", "Win{a: p, b: q}")]
    [InlineData("Px<Option<Win{a: p, b: q}>>.(Src).Item", "Px<Option<Win{a: p, b: q}>>")]
    [InlineData("Px<Option<Win{a: p, b: q}>>.(Kx<Option<Win{a: p, b: q}>>).Item", "Px<Option<Win{a: p, b: q}>>")]
    [InlineData("Slice<ref{p}/i32>{q}.(Indexable<isize>).Element", "Slice<ref{p}/i32>{q}")]
    public void ANestedResultProvesItsProjection(string written, string at)
    {
        foreach (var given in new[] { "    p outlives q\n", string.Empty })
        {
            var records = given.Length != 0 ? string.Empty : "UnprovenOriginRelation_Kd " + at;
            foreach (var (form, inputs, result, body) in new[] { ("an input", $", f: () -> {written}", "i32", "0"), ("a result", string.Empty, $"Option<() -> {written}>", ".None"), ("an input's input", $", f: (() -> {written}) -> i32", "i32", "0") })
            {
                OriginRelationDiagnosticTest.AssertRecords($"{form} {given}", $"{Projections}func h(p: ref/i32, q: ref/i32{inputs}) -> {result}\n{given}    return {body}\n", records, null);
            }

            foreach (var member in new[] { $"func h(self: ref/Self, f: () -> {written}) -> i32 => 0\n", $"computed h: Option<() -> {written}>\n        get() => .None\n", $"computed h: i32\n        get() => 0\n        set(value: () -> {written})\n            ()\n" })
            {
                var source = $"{Projections}struct Hold {{origin p, origin q}}\n{given}    public let x: Option<ref{{p}}/i32>\n    public let y: Option<ref{{q}}/i32>\n    public init()\n        self.x = .None\n        self.y = .None\n    public {member}";
                OriginRelationDiagnosticTest.AssertRecords($"{member} {given}", source, records, null);
            }
        }
    }

    // SPEC 8.13.2, 9.3: a specialization's or an override's header has the original's contract and no premise of its own, so what it writes is proven there.
    [Theory]
    [InlineData("a subject", "Win{a: p, b: q}.(Src).Item", "Win{a: p, b: q}")]
    [InlineData("a subject's argument", "Px<Option<Win{a: p, b: q}>>.(Src).Item", "Px<Option<Win{a: p, b: q}>>")]
    [InlineData("a Contract reference", "Px<Option<Win{a: p, b: q}>>.(Kx<Option<Win{a: p, b: q}>>).Item", "Px<Option<Win{a: p, b: q}>>")]
    public void AHeaderThatRestatesItsOriginalProvesItsProjection(string form, string written, string at)
    {
        const string Inputs = "x: uniq/ref{p}/i32, y: uniq/ref{q}/i32, named: (ref{p}/i32, ref{q}/i32), w: Option<i32>) -> i32\n";
        foreach (var given in new[] { "p outlives q\n", string.Empty })
        {
            var records = given.Length != 0 ? string.Empty : "UnprovenOriginRelation_Kd " + at;
            var restated = $"x: uniq/ref{{p}}/i32, y: uniq/ref{{q}}/i32, named: (ref{{p}}/i32, ref{{q}}/i32), w: Option<{written}>) -> i32 => 0\n";
            OriginRelationDiagnosticTest.AssertRecords($"specialization, {form} {given}", $"{Projections}func go<T> {{origin p, origin q}} (t: ref/T, {Inputs}{(given.Length != 0 ? "    " + given : given)}    return 0\nspecialize func go<i32>(t: ref/i32, {restated}", records, null);
            OriginRelationDiagnosticTest.AssertRecords($"override, {form} {given}", $"{Projections}open struct Ba\n    public init() => ()\n    public virtual func go {{origin p, origin q}} (self: objref/Self, {Inputs}{(given.Length != 0 ? "        " + given : given)}        return 0\nstruct Le : Ba\n    public init() : base() => ()\n    override func go(self: objref/Self, {restated}", records, null);
        }
    }

    // SPEC 10.8, 15.6.1: what only a conformance or a projection's subject asks shortens no Origin that a written Type or an input fixes: each program lent past its
    // storage where the relation was taken as given, or as a bound of the call's own choice.
    [Theory]
    [InlineData("inputs under uniq", "func again {origin a, origin b} (k: uniq/ref{a}/i32, m: uniq/ref{b}/i32) -> Win{a: a, b: b}.(Src).Item => 1\nfunc use(x: uniq/ref/i32, y: uniq/ref/i32) -> i32\n    return again(x@follow@uniq, y@follow@uniq)\n", "UnprovenOriginRelation_Kd x@follow@uniq")]
    [InlineData("a local's Loan", "func h {origin p} (x: ref{p}/i32, w: Option<Win{a: p, b: static}.(Src).Item>) -> i32 => x@follow\nfunc c(d: i32) -> i32\n    let n: i32 = d\n    return h(n@ref, .None)\n", "UnsatisfiedOriginRelation_Kd n@ref")]
    [InlineData("a relation nobody states", "struct Lax {origin a, origin b}\n    Self is Src\n    associate Src.Item is i32\n    public init() => ()\nfunc h {origin p, origin q} (x: ref{p}/i32, y: ref{q}/i32, w: Option<Lax{a: p, b: q}.(Src).Item>) -> ref{q}/i32 => x\n", "UnprovenOriginRelation_Kd x")]
    [InlineData("a conformance's Type, given", Taken + "func keep(k: ref/i32, y: ref/i32, t: ref/Tk{a: k, b: y}) -> ref{k}/i32\n    return th(k, y, t)\n", "UnprovenOriginRelation_Kd th(k, y, t)")]
    [InlineData("a conformance's Type, given and stated", Taken + "func keep(k: ref/i32, y: ref/i32, t: ref/Tk{a: k, b: y}) -> ref{k}/i32\n    y outlives k\n    return th(k, y, t)\n", "")]
    [InlineData("a conformance's Type, made", Taken + "func keep(k: ref/i32, y: ref/i32) -> ref{k}/i32\n    let t = Tk{a: k, b: y}.init()\n    return th(k, y, t@ref)\n", "UnprovenOriginRelation_Kd th(k, y, t@ref)")]
    [InlineData("a conformance's Type, made and stated", Taken + "func keep(k: ref/i32, y: ref/i32) -> ref{k}/i32\n    y outlives k\n    let t = Tk{a: k, b: y}.init()\n    return th(k, y, t@ref)\n", "")]
    [InlineData("a conformance's Type over a local", Taken + "func leak(k: ref/i32) -> ref{k}/i32\n    let n: i32 = 41\n    let y = n@ref\n    let t = Tk{a: k, b: y}.init()\n    return th(k, y, t@ref)\n", "UnsatisfiedOriginRelation_Kd th(k, y, t@ref)")]
    public void AProjectionsRelationIsNoChoiceOfItsUse(string form, string declared, string records)
        => OriginRelationDiagnosticTest.AssertRecords(form, Projections + declared, records, null);

    // SPEC 23.1.2: a subject's failed Constraint is its own node's one record, wherever the projection stands. A nested signature whose inputs write the Type
    // that relates the Origins beside the projection is well formed as a declaration (15.6.1).
    [Theory]
    [InlineData("a Field", "struct D<T>\n    public let c: Option<Px<Need<T>>.(Src).Item>\n    public init() => self.c = .None\n", "UnprovenConstraint_Kd Need<T>")]
    [InlineData("a Case", "enum D<T>\n    One(Option<Px<Need<T>>.(Src).Item>)\n    Two\n", "UnprovenConstraint_Kd Need<T>")]
    [InlineData("a computed Property", "struct D<T>\n    public init() => ()\n    public computed c: Option<Px<Need<T>>.(Src).Item>\n        get() => .None\n", "UnprovenConstraint_Kd Need<T>")]
    [InlineData("a function", "func d<T>(x: ref/T, c: Option<Px<Need<T>>.(Src).Item>) -> i32 => 0\n", "UnprovenConstraint_Kd Need<T>")]
    [InlineData("a Field's nested signature", "struct D {origin p, origin q}\n    public let x: Option<ref{p}/i32>\n    public let y: Option<ref{q}/i32>\n    public let z: Option<(Option<Win{a: p, b: q}>, Option<Px<Option<Win{a: p, b: q}>>.(Src).Item>) -> i32>\n    public init()\n        self.x = .None\n        self.y = .None\n        self.z = .None\n", "")]
    [InlineData("a Case's nested signature", "enum D {origin p, origin q}\n    One(ref{p}/i32, ref{q}/i32, Option<(Option<Win{a: p, b: q}>, Option<Px<Option<Win{a: p, b: q}>>.(Src).Item>) -> i32>)\n    Two\n", "")]
    public void AProjectionsSubjectIsJudgedAtItsOwnNode(string form, string declared, string records)
        => OriginRelationDiagnosticTest.AssertRecords(form, Projections + declared, records, null);

    private const string Taken = "contract Take<X>\n    func take(self: ref/Self, t: X) -> i32\n" +
        "struct R {origin a, origin b}\n    b outlives a\n    let z: Option<ref{a}/ref{b}/i32>\n    public init() => self.z = .None\n" +
        "struct Tk {origin a, origin b}\n    Self is Take<Option<R{a: a, b: b}>>\n    let y: Option<ref{a}/i32>\n    let z: Option<ref{b}/i32>\n    public init()\n        self.y = .None\n        self.z = .None\n    public func take(self: ref/Self, t: Option<R{a: a, b: b}>) -> i32 => 0\n" +
        "func th<T is Take<Option<R{a: x, b: y}>>>(x: ref/i32, y: ref/i32, t: ref/T) -> ref{x}/i32\n    return y\n";
}
