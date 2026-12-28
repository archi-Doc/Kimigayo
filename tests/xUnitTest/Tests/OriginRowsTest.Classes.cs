// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Compiler.Mir;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

// The C1-F4 view's atom classes (2a0-D §3 with DECISIONS R4-M101 E5): one class per precedence row and slot role.
public sealed partial class OriginRowsTest
{
    // The destruction receiver's part and its helper borrow (G161's two forms, with C0c's ReceiverSlot).
    private const string Destructors = "struct Buffer\n    public var n: i32 = 0\n    public init() => ()\n" +
        "struct Holder {origin a}\n    public var buffer: Buffer\n    public var view: ref{a}/Buffer\n" +
        "    public init(other: ref{a}/Buffer)\n        self.buffer = Buffer.init()\n        self.view = other\n" +
        "    drop\n        let old = Kimi.Intrinsics.exchange(self.view@uniq, with: self.buffer@ref)\n" +
        "struct Holder2 {origin a}\n    public var buffer: Buffer\n    public var view: ref{a}/Buffer\n" +
        "    public init(other: ref{a}/Buffer)\n        self.buffer = Buffer.init()\n        self.view = other\n" +
        "    drop\n        let whole = self@ref\n        let k = Kimi.Intrinsics.exchange(self.view@uniq, with: whole.buffer@ref)\n";

    // A guard candidate's Borrow stored into a fixed Origin (2a0-D's rv/guard-annot).
    private const string Guard = "func keep(slot: uniq/ref{origin a}/i32, value: ref{a}/i32) -> bool\n    slot@follow = value\n    return true\n" +
        "func g(anchor: ref/i32, x: Option<i32>) -> i32\n    var t: ref{anchor}/i32 = anchor\n    match x\n" +
        "        .Some(let v) if keep(t@uniq, v@ref) => return 1\n        _ => return 0\n";

    // A mutable local whose omitted Origin is a region, its initializer the fixed input's row (SPEC 15.4.4; the twin of TypeBindingTest's
    // LocalOmissionsRetainFixedVariablesAndInitializerConstraints, which reads Binding's obligation, 2a-4).
    private const string LocalOmission = "func f(x: ref/i32)\n    var local: ref/i32 = x\n";

    // A callee's meet of its own Origins, judged with its Parameter atoms (2a0-D's rv/meet-trans-ok).
    private const string MeetTrans = "func put(slot: uniq/ref{a and b}/i32, v: ref{a and b}/i32, at: Option<(ref{origin a}/i32, ref{origin b}/i32)> = .None) -> ()\n    slot@follow = v\n" +
        "func mt(x: ref/i32, y: ref/i32) -> i32\n    var t = x\n    put(t@uniq, y)\n    return 0\n";

    // The Origin `x` that D's conformance clause declares stands at the shorter end of `f`'s row at `local@ref`. FailedLine relates it to
    // `zz`, an unknown Origin, so it stays Unbound (a Binding failure), a Dependent node (DECISIONS R4-M118).
    private const string FailedLine = FailedHead + "x outlives zz" + FailedTail;

    private const string FailedHead = "struct C {origin s}\n    public let call: (ref{s}/i32) -> i32\n" +
        "    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\ncontract K<X>\nstruct D\n    Self is K<C{origin x}>\n    origin ";

    private const string FailedTail = "\n    public func f(a: ref/i32, h: C{x}) -> i32\n        let local: i32 = 5\n        return h.call(local@ref)\n";

    // A `let` local's own slot region.
    private const string LetSlot = "struct Holder {origin a}\n    public let item: ref{a}/i32\n" +
        "    public init(item: ref{a}/i32) => self.item = item\n    public func peek(self: ref/Self) -> i32 => self.item@follow\n" +
        "func run(h: ref/Holder{origin x}) -> i32\n    let k: ref/Holder{origin y} = h\n    return k.peek()\n";

    // PLAN G216's h1 and h2: a Closure header omitting its parameter's inner Origin, not called and called; a Function Type annotation
    // omitting it, called; and a named function's Function Type parameter naming it, called with an argument whose own Type proves it.
    private const string HeaderOnly = "func g() -> i32\n    let h = func [] (p: ref/(ref/i32)) -> i32 => 1\n    return 0\n";

    private const string HeaderCalled = "func k(q: ref/i32) -> i32\n    let h = func [] (p: ref/(ref/i32)) -> i32 => p@follow@follow\n    let x = 5\n" +
        "    return h(x@ref@ref)\n";

    private const string FunctionTypeCalled = "func f() -> i32\n    let apply: (ref/(ref/i32)) -> i32 = func (value) => value@follow@follow\n" +
        "    let n = 7\n    let view = n@ref\n    return apply(view@ref)\n";

    private const string FunctionTypeParameter = "func g(a: ref/i32, cb: (ref/ref{a}/i32) -> i32) -> i32 => cb(a@ref)\n";

    // A Closure header's struct input, whose well-formedness each call discharges (CallBorrows).
    private const string StructInput = "struct S {origin a}\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n" +
        "func k(q: ref/i32) -> i32\n    let h = func [] (p: ref/S) -> i32 => p.x@follow\n    let s = S.init(q)\n    return h(s@ref)\n";

    // Explicit in-group static Borrows, mutable and immutable, and the mutable one inside a Closure (2a0-D §3 rows 6 and 7).
    private const string Statics = "group State\n    public var count: i32 = 0\n    public let limit: i32 = 10\n" +
        "    func reads() -> i32\n        let c = count@ref\n        let l = limit@ref\n        let f = func [c] () -> i32\n            let own = count@ref\n" +
        "            return c@follow + own@follow\n        return f() + l@follow\n";

    // Row 6 through a Closure in a default: the template's prepared input is Fixed in the Closure, a root of its evaluating body.
    [Fact]
    public void ADefaultsPreparedInputIsFixedInAClosureItEvaluates()
    {
        var c = MirBuildTest.Compile(Pick + "func h(n: i32, f: () -> i32 = func [] () => pick(7@ref, 8@ref)) -> i32 => f()\n" + Main);
        var closure = Bodies(c).Single(IsProgramClosure);
        var h = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "h");
        var input = new BoundOrigin(OriginKind.Projection, h, 0);
        Assert.Equal(OriginAtomKind.Fixed, Atom(c, closure.Key.Body, input, h).Kind);
        Assert.Equal(OriginAtomKind.Finite, Atom(c, new ExecutableBody(h.SymbolOf(), 1), input, h).Kind);
    }

    // 2a0-D §3 with DECISIONS R4-M101 E5: one class per precedence row and slot role, on rows the programs form. Row 4, an environment
    // binding's own atom, stays a Finite root under `owner/Self` (DECISIONS R4-M126 P5, superseding the interim Finite in every receiver
    // mode); under a borrowed receiver it resolves to ρ, so its relation is fixed-fixed and Binding's, no row (AClosuresValueAndAReceiverAre
    // ClassedByTheirRole reads its class). The longer end at a `let` local's own Type is its slot region, whose value its declaration fixes
    // (SPEC 15.3.6; R7-O2 A4-L under the owner's O-544 (b)), and a reader in the body reads that value (R8-M56), so the end is Fixed; a
    // `var` k's region publishes none and stays Inferred (PLAN G492-a (ii)).
    [Theory]
    [InlineData(Destructors, "drop", "self.buffer@ref", "Finite", "Receiver")]
    [InlineData(Destructors, "drop", "whole.buffer@ref", "Finite", "Helper")]
    [InlineData(EnvStoreConsuming, "", "x@ref", "Finite", "Environment")]
    [InlineData(Guard, "g", "v@ref", "Finite", "Place")]
    [InlineData(Pick + "func g(n: i32, r: i32 = pick(n@ref, 5@ref)) -> i32 => r\n", "g", "n@ref", "Finite", "Parameter")]
    [InlineData(Pick + "func g(n: i32, r: i32 = pick(n@ref, 5@ref)) -> i32 => r\n", "g", "5@ref", "Finite", "Place")]
    [InlineData("func total(values: Slice<i32>) -> i32\n    var sum = 0\n    for v in values\n        sum = sum + v@follow\n    return sum\n", "total", "$for.iterator", "Finite", "Place")]
    [InlineData(LetSlot, "run", "ref/Holder{origin y}", "Fixed", "None")]
    [InlineData(LocalOmission, "f", "x", "Fixed", "None")]
    public void TheLongerEndOfARowTakesItsClass(string source, string body, string site, string kind, string role)
    {
        var (slice, row) = RowAt(source, body, site);
        Assert.Equal((kind, role), (slice.Atoms[row.Longer].Kind.ToString(), slice.Atoms[row.Longer].Role.ToString()));
    }

    // Rows 1, 2' and 8 on the shorter ends: B's contract and static are Fixed, a meet with a Finite operand an Inferred node, a local's
    // inference Inferred, and a call's meet of its call regions Inferred (MeetTrans' `t@uniq`; classed by no row while they were the callee's
    // Parameter atoms, U3-design.md's twelfth amendment); an end a Binding failure left Unbound, an Origin that a Type's failed line
    // names (FailedLine), is Dependent (DECISIONS R4-M118); a failed line that names no bound Origin rests none (H11b-0 B1), so the same
    // end is Fixed under it.
    [Theory]
    [InlineData(EnvStoreConsuming, "", "x@ref", "Fixed")]
    [InlineData(Pick + "func g(a: i32 = pick(3@ref, 4@ref)) -> i32 => a\n", "g", "3@ref", "Inferred")]
    [InlineData(MeetTrans, "mt", "x", "Inferred")]
    [InlineData(MeetTrans, "mt", "t@uniq", "Inferred")]
    [InlineData("func needsStatic(x: ref{static}/i32) -> i32 => x@follow\nfunc caller() -> i32\n    let local = 3\n    return needsStatic(local@ref)\n", "caller", "local@ref", "Fixed")]
    [InlineData(FailedLine, "f", "local@ref", "Dependent")]
    [InlineData(FailedHead + "w outlives zz" + FailedTail, "f", "local@ref", "Fixed")]
    [InlineData(LocalOmission, "f", "x", "Inferred")]
    public void TheShorterEndOfARowTakesItsClass(string source, string body, string site, string kind)
    {
        var (slice, row) = RowAt(source, body, site);
        Assert.Equal(kind, slice.Atoms[row.Shorter].Kind.ToString());
    }

    // DECISIONS BU-102, R4-M118 (Z9 c2): in an incomplete compilation a meet with an operand no row classes (row 1, another declaration's
    // atom; row 9, another body's root) is the placeholder Dependent whatever its other operands and their order, here f's own Fixed atom
    // (`a`'s Input Origin), so only the unclassed operand makes it Dependent. No program forms such a meet: it is built in one compilation
    // from FailedLine's failure and an operand no row classes that sorts before f's atom (`put`'s own Parameter atom, taken from its
    // declaration, since a caller's rows name call regions instead) or after it (an anchor formed in another body, `mt`), since a canonical
    // meet orders its operands by kind. The meet is formed through Meet, the one producer of a meet (PLAN G2066: one built outside it
    // bypasses OriginAtomIn's contract). The operands' own classes are ABrokenContractThrowsInACompleteCompilationOnly's.
    [Fact]
    public void AnAtomNoRowClassesIsDependentInAnIncompleteCompilation()
    {
        var c = MirBuildTest.Compile(FailedLine + MeetTrans + Main);
        Assert.False(c.Binding.Result.IsComplete);
        var f = Bodies(c).Single(static x => x.Key.Decl?.Name == "f").Key.Body;
        var site = c.SyntaxOf(c.Types.OriginRows(f).Rows.First(x => Site(c, x) == "local@ref").Site);
        var own = ((FunctionKoto)f.Definition!.Declaration!).Parameters[0].Type.TypeOf()!.Origin!;
        var (foreign, anchor) = NoRowClasses(c);
        var met = typeof(Binding).GetMethod("Meet", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        Assert.Equal((OriginKind.Input, OriginAtomKind.Fixed), (own.Kind, Atom(c, f, own, site).Kind));
        foreach (var (other, order) in new[] { (foreign, "Parameter Input"), (anchor, "Input Anchor") })
        {
            var meet = Atom(c, f, (BoundOrigin)met.Invoke(c.Binding, [own, other])!, site);
            Assert.Equal((order, OriginAtomKind.Dependent), (string.Join(' ', meet.Atom.Operands.Select(static x => x.Kind)), meet.Kind));
        }
    }

    // Rows 6 and 7 (SPEC 11.8, 15.6.5): each Borrow of a mutable static has a finite Origin of its own (2a0-D's rv/st-both: two atoms, per
    // Borrow site), Finite in the body that forms it, and the enclosing body's one that a Closure captures is Fixed there; an immutable
    // static's is `static`, Fixed.
    [Fact]
    public void AStaticsBorrowIsClassedByItsMutabilityAndItsBody()
    {
        var c = MirBuildTest.Compile(Statics + Main);
        Assert.True(c.Binding.Result.IsComplete, string.Join(", ", c.Binding.Issues.Select(static x => $"{x.Code} {x.Node}")));
        var borrows = KotoTree.Walk(c.Kotonoha.RootKoto).Where(static x => x is ConversionKoto && First(x) is "count@ref" or "limit@ref").ToArray();
        var origins = borrows.Select(static x => HirTables.TypeOf(x)!.Origin!).ToArray();
        var reads = Bodies(c).Single(static x => x.Key.Decl?.Name == "reads").Key.Body;
        var closure = Bodies(c).Single(IsProgramClosure).Key.Body;
        Assert.Equal(["count@ref", "limit@ref", "count@ref"], borrows.Select(First));
        Assert.NotEqual(origins[0], origins[2]);
        Assert.Equal(
            (OriginAtomKind.Finite, OriginAtomKind.Fixed, OriginAtomKind.Fixed, OriginAtomKind.Finite),
            (Atom(c, reads, origins[0], borrows[0]).Kind, Atom(c, reads, origins[1], borrows[1]).Kind, Atom(c, closure, origins[0], borrows[0]).Kind, Atom(c, closure, origins[2], borrows[2]).Kind));
        TheViewBuilds(c);
    }

    // Rows 3 and 7 for an accessor's `storage` (DECISIONS R4-M101, BU's B1): a root of its Property's accessors, Finite for a mutable static
    // (SPEC 11.3.1) and Inferred for an instance Property (it reads through the receiver); an immutable static's Borrow is `static` itself,
    // no root (SPEC 11.8).
    [Theory]
    [InlineData("group Api\n    public var item: i32 = 0\n        get() -> i32 => Util.pick(storage@ref, 5@ref)\n        set(value: i32) -> () => storage = value\n", "Finite", "Storage")]
    [InlineData("group Api\n    public let item: i32 = 0\n        get() -> i32 => Util.pick(storage@ref, 5@ref)\n", "Fixed", "None")]
    [InlineData("struct Api\n    public var item: i32 = 0\n        get() -> i32 => Util.pick(storage@ref, 5@ref)\n        set(value: i32) -> () => storage = value\n    public init() => ()\n", "Inferred", "Storage")]
    public void AnAccessorsStorageIsClassedByItsProperty(string source, string kind, string role)
    {
        var c = MirBuildTest.Compile(Util + source + Main);
        Assert.True(c.Binding.Result.IsComplete, string.Join(", ", c.Binding.Issues.Select(static x => $"{x.Code} {x.Node}")));
        var getter = Bodies(c).Select(x => c.Types.OriginRows(x.Key.Body)).Single(x => x.Rows.Any(y => Site(c, y) == "storage@ref"));
        var storage = getter.Atoms[getter.Rows.First(x => Site(c, x) == "storage@ref").Longer];
        Assert.Equal((kind, role), (storage.Kind.ToString(), storage.Role.ToString()));
        TheViewBuilds(c);
    }

    // Row 7 in a Closure of the accessor (SPEC 7.7.2, 15.6.5): the Borrow of a static var's `storage` that the Closure forms is a root of the
    // Closure's body, Finite there, as its Borrow of the static's qualified name is.
    [Fact]
    public void AClosuresBorrowOfItsAccessorsStorageIsItsOwn()
    {
        var c = MirBuildTest.Compile("group Api\n    public var item: i32 = 0\n        get() -> i32\n            let f = func [] () -> i32 => storage@ref@follow\n            return f()\n" + Main);
        Assert.True(c.Binding.Result.IsComplete, string.Join(", ", c.Binding.Issues.Select(static x => $"{x.Code} {x.Node}")));
        var borrow = KotoTree.Walk(c.Kotonoha.RootKoto).Single(static x => x is ConversionKoto && First(x) == "storage@ref");
        var storage = Atom(c, Bodies(c).Single(IsProgramClosure).Key.Body, HirTables.TypeOf(borrow)!.Origin!, borrow);
        Assert.Equal((OriginAtomKind.Finite, "Storage"), (storage.Kind, storage.Role.ToString()));
        TheViewBuilds(c);
    }

    // Row 6's Closure case through an accessor's storage: the getter's Borrow of its Property's storage is
    // Finite there for a mutable static (row 7), and a Closure the getter evaluates sees it, through its capture of that Borrow, as a root
    // of its evaluating body, Fixed (row 6); an immutable static's is `static` in both.
    [Theory]
    [InlineData("var", "Finite", "Storage")]
    [InlineData("let", "Fixed", "None")]
    public void AnAccessorsStorageCapturedByAClosureIsFixedThere(string declaration, string kind, string role)
    {
        var setter = declaration == "var" ? "        set(value: i32) -> () => storage = value\n" : string.Empty;
        var c = MirBuildTest.Compile($"group Api\n    public {declaration} item: i32 = 0\n        get() -> i32\n            let c = storage@ref\n" +
            "            let f = func [c] () -> i32 => c@follow\n            return f()\n" + setter + Main);
        Assert.True(c.Binding.Result.IsComplete, string.Join(", ", c.Binding.Issues.Select(static x => $"{x.Code} {x.Node}")));
        var borrow = KotoTree.Walk(c.Kotonoha.RootKoto).Single(static x => x is ConversionKoto && First(x) == "storage@ref");
        var storage = HirTables.TypeOf(borrow)!.Origin!;
        var accessor = Bodies(c).Single(static x => x.Key is { Kind: MirBodyKind.Getter, Decl: { } decl } && InProgram(decl.Declaration));
        var getter = Atom(c, accessor.Key.Body, storage, borrow);
        var closure = Atom(c, Bodies(c).Single(IsProgramClosure).Key.Body, storage, borrow);
        Assert.Equal((kind, role), (getter.Kind.ToString(), getter.Role.ToString()));
        Assert.Equal((OriginAtomKind.Fixed, role), (closure.Kind, closure.Role.ToString()));
        TheViewBuilds(c);
    }

    // Row 3's referent clause for a Place: the atom PlaceOrigin names for a Borrow of an expression read as its referent is Inferred.
    [Fact]
    public void APlaceReadThroughAReferenceIsInferred()
    {
        var c = MirBuildTest.Compile("func g(r: ref/i32) -> i32\n    let y: i32 = r\n    return y\n" + Main);
        var g = Bodies(c).Single(static x => x.Key.Decl?.Name == "g").Key.Body;
        var read = KotoTree.Walk(c.Kotonoha.RootKoto).Single(x => x is IdentifierNameKoto && First(x) == "r" && c.Binding.ReadsReferent(x));
        var atom = Atom(c, g, new BoundOrigin(OriginKind.Projection, read, 0) { Body = g }, read);
        Assert.Equal((OriginAtomKind.Inferred, ProjectionRole.Place), (atom.Kind, atom.Role));
    }

    // SPEC 15.6.5 (PLAN G922 tms, envr): each Borrow of a local, a parameter, a constructor's receiver or an environment binding has its
    // own finite Origin, so two Borrows of one Place are two atoms (one before), each a Finite root of the role its Place's binder gives
    // (rows 3 and 4's Place, Parameter, Receiver and Environment: a Closure that consumes its environment, whose bindings are its call's
    // own storage, SPEC 15.8.2).
    [Theory]
    [InlineData("func outer(p: ref/i64) -> i32\n    let t = (p, p)\n    let a = t@ref\n    let b = t@ref\n    return 0\n", "outer", "t@ref", "Place")]
    [InlineData("func outer(q: i64) -> i32\n    let a = q@ref\n    let b = q@ref\n    return 0\n", "outer", "q@ref", "Parameter")]
    [InlineData("struct S\n    var m: i64\n    var n: i64\n    init(v: i64)\n        self.m = v\n        self.n = v\n        let a = self.m@ref\n        let b = self.m@ref\n", "init", "self.m@ref", "Receiver")]
    [InlineData("func consume(s: string) => ()\nfunc outer(p: ref/i64, s: string) -> i32\n    let t = (p, p)\n    let h = func [t@move, s@move] () -> i32\n        let a = t@ref\n        let b = t@ref\n        consume(s@move)\n        return 0\n    return h@move()\n", "", "t@ref", "Environment")]
    public void EachBorrowOfARootIsItsOwnAtomOfTheRootsRole(string source, string body, string site, string role)
    {
        var c = MirBuildTest.Compile(source + Main);
        Assert.True(c.Binding.Result.IsComplete, string.Join(", ", c.Binding.Issues.Select(static x => $"{x.Code} {x.Node}")));
        var key = Bodies(c).Single(x => x.Key.Decl is { } decl && decl.Name == body && InProgram(decl.Declaration)).Key.Body;
        var atoms = KotoTree.Walk(c.Kotonoha.RootKoto).Where(x => x is ConversionKoto && InProgram(x) && First(x) == site)
            .Select(x => Atom(c, key, HirTables.TypeOf(x)!.Origin!, x)).ToArray();
        Assert.Equal(2, atoms.Length);
        Assert.NotSame(atoms[0].Atom, atoms[1].Atom);
        Assert.All(atoms, x => Assert.Equal(("Finite", role), (x.Kind.ToString(), x.Role.ToString())));
    }

    // PLAN G216 (SPEC 15.3.4, 15.6.1; DECISIONS R4-M126 P10, R4-M137): a nested signature's input, an anonymous function's or a Function
    // Type's parameter, is well formed by premise in that signature and by proof at each call, so its well-formedness forms no row of the
    // body it is written in: no row lies at a Type occurrence and no other declaration's Input is in that body's slice. An omitted inner
    // Origin ι is the body's variable, which the call's rows name where the body calls the value (k's argument fits into ι) and no row
    // names otherwise (g). The forms: G216's h1 and h2, a Closure body that needs the premise, a written enclosing Origin, a struct input,
    // a Function Type annotation called, a named function's Function Type parameter called (its row was a declaration's), and a Function
    // Type inside a Closure's parameter. Two inputs related by a written Origin, `(p: ref/i32, r: ref/ref{p}/i32)`, name the
    // signature's own per-call Origin in an input, which SPEC 15.3.4 and 8.10 forbid (PLAN G972, the owner's O-403 (b)): its record is
    // OriginRelationDiagnosticTest's g216 row.
    [Theory]
    [InlineData(HeaderOnly, "g", true, false)]
    [InlineData(HeaderCalled, "k", true, true)]
    [InlineData("func g() -> i32\n    let h = func [] (p: ref/(ref/i32)) -> ref/i32 => p@follow\n    return 0\n", "g", true, false)]
    [InlineData("func k(q: ref/i32) -> i32\n    let h = func [] (p: ref/ref{q}/i32) -> i32 => p@follow@follow\n    return h(q@ref)\n", "k", false, false)]
    [InlineData(StructInput, "k", false, false)]
    [InlineData(FunctionTypeCalled, "f", true, true)]
    [InlineData(FunctionTypeParameter, "g", false, false)]
    [InlineData("func k(q: ref/i32) -> i32\n    let h = func [] (cb: (ref/ref{q}/i32) -> i32) -> i32 => 0\n    return 0\n", "k", false, false)]
    public void ANestedSignaturesInputWellFormednessIsNoRowOfItsEvaluatingBody(string source, string body, bool omitted, bool namedByCalls)
    {
        var c = MirBuildTest.Compile(source + Main);
        Assert.True(c.Binding.Result.IsComplete, string.Join(", ", c.Binding.Issues.Select(static x => $"{x.Code} {x.Node}")));
        Assert.DoesNotContain(Rows(c, false), static x => x.Use is TypeKoto);
        var slice = c.Types.OriginRows(Bodies(c).Single(x => x.Key.Decl?.Name == body).Key.Body);
        TheViewBuilds(c);
        if (omitted)
        {
            var header = KotoTree.Walk(c.Kotonoha.RootKoto).First(static x => x is TypeSemanticsKoto && InProgram(x) && First(x) == "ref/(ref/i32)");
            var inner = header.TypeOf()!.Components[0].Origin!;
            Assert.Equal(OriginKind.Inference, inner.Kind);
            Assert.Equal(namedByCalls, slice.Rows.Any(x => slice.Atoms[x.Shorter].Atom == inner || slice.Atoms[x.Longer].Atom == inner));
        }
    }

    // Row 5 and the receiver's part (E5, DECISIONS R4-M103): a Closure literal's value is Fixed in its own body and a Finite temporary of
    // the body evaluating it; an environment binding's own atom resolves to it under a borrowed receiver (row 4, DECISIONS R4-M126 P5); a
    // Closure's call result is Fixed in it; a constructor's receiver is a Finite root of the constructor.
    [Fact]
    public void AClosuresValueAndAReceiverAreClassedByTheirRole()
    {
        var c = MirBuildTest.Compile(EnvStore + Destructors + Main);
        var program = c.BuildMir();
        var bodies = program.Bodies.ToArray();
        var g = bodies.Single(static x => x.Key.Decl?.Name == "g").Key.Body;
        var closure = bodies.Single(IsProgramClosure);
        var literal = (FunctionKoto)closure.Key.Decl!.Declaration;
        var value = new BoundOrigin(OriginKind.Projection, literal, Binding.ClosureValueSlot);
        Assert.Equal(OriginAtomKind.Fixed, Atom(c, closure.Key.Body, value, literal).Kind);
        var environment = Atom(c, closure.Key.Body, new(OriginKind.Projection, literal, Binding.EnvironmentSlot(0)), literal);
        Assert.Equal((OriginAtomKind.Fixed, ProjectionRole.ClosureValue), (environment.Kind, environment.Role));
        Assert.Equal(OriginAtomKind.Finite, Atom(c, g, value, literal).Kind);
        Assert.Equal(OriginAtomKind.Fixed, Atom(c, closure.Key.Body, new(OriginKind.Projection, literal, Binding.CallResultSlot), literal).Kind);
        var init = bodies.First(IsProgramConstructor);
        var constructor = (FunctionKoto)init.Key.Decl!.Declaration;
        var receiver = Atom(c, init.Key.Body, new(OriginKind.Projection, constructor, Binding.ReceiverSlot), constructor);
        Assert.Equal((OriginAtomKind.Finite, ProjectionRole.Receiver), (receiver.Kind, receiver.Role));
    }

    // DECISIONS R4-M126 §2.5 (c), D-3: a Closure that is not classified (its header's parameter Type its expected signature refutes, so
    // its plan formed but no body was bound) has pending receiver and environment atoms, Dependent (R4-M118): never a source or a judged
    // target. The row expires with PLAN's open issue on a refuted closure header, which leaves its body unbound (BindClosure returns
    // before BindConcreteClosure; SPEC 23.1.2). A Closure whose capture
    // entry failed has its body bound and is classified (DECISIONS R7-M150, R5-M63), so its ρ and env_0 are Fixed, as its valid twin's
    // are. A Dependent atom is a broken contract, which throws, in a complete compilation only (BU-102), which classifies every Closure:
    // the valid twin's ρ is Fixed (row 5) and its env_0 resolves to ρ.
    [Theory]
    [InlineData("let f: (i32) -> i32 = func [text@move] (x: bool) -> i32 => 1", false, "Dependent")]
    [InlineData("let f = func [text] () -> i32 => 1", false, "Fixed")]
    [InlineData("let f = func [text@move] () -> i32 => 1", true, "Fixed")]
    public void AnUnclassifiedClosuresAtomsAreDependent(string binding, bool complete, string kind)
    {
        var c = MirBuildTest.Compile($"func g() -> i32\n    let text = \"a\"\n    {binding}\n    return 0\n" + Main);
        var literal = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.IsAnonymous);
        var body = new ExecutableBody(literal.SymbolOf());
        Assert.Equal(complete, c.Binding.Result.IsComplete);
        Assert.Equal(kind, Atom(c, body, new BoundOrigin(OriginKind.Projection, literal, Binding.ClosureValueSlot), literal).Kind.ToString());
        Assert.Equal(kind, Atom(c, body, new BoundOrigin(OriginKind.Projection, literal, Binding.EnvironmentSlot(0)), literal).Kind.ToString());
        TheViewBuilds(c);
    }

    // DECISIONS BU-102: the view is its own validator. Its contract holds by construction (a body stamps every non-declaration atom it
    // forms; only a Binding failure leaves an Unbound one, but for BU-102's two unverified cases), so MIR's input is built directly: an
    // atom MIR reads that no precedence row classes (E5: a Place atom formed outside every body; row 1, another declaration's atom; row 9,
    // another body's root) or a Dependent one (an Unbound end, R4-M118) throws in a complete compilation, and again on a later read, as
    // nothing is stored; in an incomplete one it rests on a Binding failure, and the view keeps it as Dependent (an atom no row classes:
    // the placeholder, Z9 c2).
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ABrokenContractThrowsInACompleteCompilationOnly(bool complete)
    {
        var c = MirBuildTest.Compile("func f(x: ref/i32) -> i32 => x@follow\n" + MeetTrans + (complete ? string.Empty : "func g() -> i32 => missing\n") + Main);
        Assert.Equal(complete, c.Binding.Result.IsComplete);
        var f = Bodies(c).Single(static x => x.Key.Decl?.Name == "f").Key.Body;
        var site = ((FunctionKoto)f.Definition!.Declaration!).ExpressionBody!;
        var (foreign, anchor) = NoRowClasses(c);
        Assert.Equal(OriginKind.Parameter, foreign.Kind);
        foreach (var atom in new[] { new BoundOrigin(OriginKind.Unbound, site), new BoundOrigin(OriginKind.Projection, site), foreign, anchor })
        {
            if (complete)
            {
                Assert.Throws<InvalidOperationException>(() => c.Types.OriginAtom(f, atom, SourceRef.Of(site)));
                Assert.Throws<InvalidOperationException>(() => c.Types.OriginAtom(f, atom, SourceRef.Of(site)));
            }
            else
            {
                Assert.Equal(OriginAtomKind.Dependent, Atom(c, f, atom, site).Kind);
            }
        }
    }

    // The row of a body (by its definition's name; "" for the Closure) at a site.
    private static (Binding.OriginRowSet Slice, OriginRow Row) RowAt(string source, string body, string site)
    {
        var c = MirBuildTest.Compile(source + Main);
        var key = Bodies(c).First(x => (body.Length == 0 ? IsProgramClosure(x) : x.Key.Decl?.Name == body) && Has(c, x.Key, site)).Key;
        var slice = c.Types.OriginRows(key.Body);
        return (slice, slice.Rows.First(x => Site(c, x) == site));
    }

    // MeetTrans' atoms no row of another body classes: `put`'s own Parameter atom, taken from its declaration (row 1; a caller's rows name
    // call regions instead), and an anchor formed in `mt` (row 9).
    private static (BoundOrigin Foreign, BoundOrigin Anchor) NoRowClasses(Compilation c)
    {
        var mt = Bodies(c).Single(static x => x.Key.Decl?.Name == "mt").Key.Body;
        var put = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "put");
        var anchor = new BoundOrigin(OriginKind.Anchor, c.SyntaxOf(c.Types.OriginRows(mt).Rows[0].Site)) { Body = mt };
        return (put.Parameters[1].Type.TypeOf()!.Origin!.Operands[0], anchor);
    }

    private static bool Has(Compilation c, MirDefKey key, string site) => c.Types.OriginRows(key.Body).Rows.Any(x => Site(c, x) == site);
}
