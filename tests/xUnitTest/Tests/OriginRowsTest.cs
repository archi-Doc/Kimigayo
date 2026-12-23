// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Mir;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

/// <summary>The C1-F4 view (2a0-D §2-§4; docs/dev/DECISIONS.md R4-M94, R4-M101): each Origin relation a body checks is one row of the body
/// Binding formed it in (its formation context, never its Use's syntax), with its ends resolved at the use and classed by SPEC 15.6.5's
/// precedence relative to that body; a declaration's rows are in no slice; a constructor's slice ends with its layer's Field-initializer
/// rows, judged with the layer's premises; the body's fixed-fixed oracle agrees with Binding's proof.</summary>
public sealed partial class OriginRowsTest
{
    private const string ClauseS = "struct S {a, b}\n    origin a outlives b\n    public let x: ref/i32 during a\n    public let y: ref/i32 during b\n" +
        "    public init(x: ref/i32 during a, y: ref/i32 during b)\n        self.x = x\n        self.y = y\n" +
        "func keep<T>(value: T) -> i32 => 0\n";

    private const string Main = "public func main() => ()\n";

    private const string Pick = "func pick(x: ref/i32 during s, y: ref/i32 during s) -> i32 => x@follow\n";

    // A default whose Type is well formed only when `b outlives a` (PLAN G277 (1)).
    private const string Put2 = "func put2(slot: uniq/(ref/i32 during a), v: ref/i32 during b, w: Option<ref/(ref/i32 during b) during a> = .None)\n" +
        "    slot@follow = v\n";

    // Pick in a group, for callers a top-level function does not reach (a group's or struct's member).
    private const string Util = "group Util\n    public func pick(x: ref/i32 during s, y: ref/i32 during s) -> i32 => x@follow\n";

    // A Closure storing a Borrow of an environment binding through a captured exclusive reference (2a0-D's rv/env-store), under an
    // Exclusive receiver and, consuming another capture, under `owner/Self`.
    private const string EnvStore = "func store(target: uniq/(ref/i32 during t), value: ref/i32 during t) -> ()\n    target@follow = value\n" +
        "func g(x: i32, target: uniq/(ref/i32 during t)) -> ()\n    var f = func [x, target] () => store(target, value: x@ref)\n    f()\n";

    private const string EnvStoreConsuming = "func store(target: uniq/(ref/i32 during t), value: ref/i32 during t) -> ()\n    target@follow = value\n" +
        "func consume(s: string) => ()\nfunc g(x: i32, target: uniq/(ref/i32 during t), s: string) -> ()\n    let f = func [x, target, s@move] ()\n" +
        "        consume(s@move)\n        store(target, value: x@ref)\n    f@move()\n";

    // A struct whose Field initializer forms rows, with two constructors (2a0-D F2; the review's f2-init-two-ctors).
    private const string FieldInit = Util + "struct S\n    public var n: i32 = Util.pick(3@ref, 4@ref)\n    public init() => ()\n    public init(k: i32) => self.n = k\n";

    // A Field initializer's local annotation needing `b outlives a`, which only the constructor's parameter implies (the review's probes).
    private const string InitPremise = "struct Pair {a, b}\n    public let p: ref/i32 during a\n    public var n: i32 = if true\n" +
        "        let t: Option<ref/(ref/i32 during b) during a> = Option.None\n        yield 0\n    else => 0\n" +
        "    public init(p: ref/i32 during a, w: ref/(ref/i32 during b) during a)\n        self.p = p\n";

    // A getter iterating a borrowed sequence (2a0-D's cf/p/accessor-for): its `for` row is the accessor's.
    private const string Getter = "struct Wrap {s}\n    public let values: Slice<i32> during s\n    public init(values: Slice<i32> during s) => self.values = values\n" +
        "    public computed first: i32\n        get() -> i32\n            var sum = 0\n            for v in self.values\n                sum = sum + v@follow\n            return sum\n";

    // An enclosing body's local whose value Origin a named nested signature names (BU-56's unannotated class; DECISIONS BU-89).
    private const string Local = "func leak(a: ref/i32) -> i32\n    var arr: Array<ref/i32> = []\n    arr.append(a)\n    let r = arr[0]\n";

    // The same in a Closure body, and a root function naming a document-local.
    private const string ClosureBodyLocal = "func leak(a: ref/i32) -> i32\n    var arr: Array<ref/i32> = []\n    arr.append(a)\n    let c = func [arr@ref] () -> i32\n" +
        "        let r2 = arr[0]\n        func put(slot: uniq/Array<ref/i32 during r2>, v: ref/i32 during r2) => slot@follow.append(v)\n        return 0\n" +
        "    _ = c()\n    return 0\n";

    private const string DocumentLocal = "var arr: Array<ref/i32> = []\nlet z: i32 = 0\narr.append(z@ref)\nlet r = arr[0]\n" +
        "func put(slot: uniq/Array<ref/i32 during r>, v: ref/i32 during r) => slot@follow.append(v)\nvar other: Array<ref/i32> = []\nother.append(z@ref)\n" +
        "put(other@uniq, r)\n";

    private const string AtU = "    let u = two(t, wo)\n    let g: Option<ref/i32 during u> = .Some(wy)\n    return 0\n";

    // m0 of ring has the lower end x0 alone, so t gives u nothing and is read as what the call recorded.
    private const string Ring = "func ring(wb: ref/i32 during x0) -> ref/i32 during m0\n    origin m0 outlives x0\n    return $abort(\"no\")\nfunc two(p: ref/i32 during w0, q: ref/i32 during w0) -> ref/i32 during w0 => p\nfunc f(wb: ref/i32 during b, wo: ref/i32 during o, wy: ref/i32 during y) -> i32\n#    let t = ring(wb)\n" +
        AtU;

    // SPEC 15.6.1: in the library, the milestones, the goldens and the accepting SPEC variants, each Origin row lies once in the slice of the
    // body Binding formed it in; Binding's declaration judge consumes a declaration's rows (DECISIONS BU-26), so none remains; every
    // body's slice builds, so no contract breaks (the view throws, BU-102), and no row names another declaration's universal atom (+cen: I-1's
    // shape, closed by G216 (a) U3a-r, and a Value call's `null`, closed by PLAN G584, were its producers; neither occurs in them). A row's
    // ends are read as the view reads them, at the row's Condition (Binding.RowEndAtomIn): where a `let` region has a value per Semantics case
    // (RS-7f c1b-2), a row whose two ends read as one Origin there is no row (golden/cases' wPartial, `w outlives x.a` where s is uniq).
    [Fact]
    public void EachCensusRowLiesOnceInTheSliceOfItsBody()
    {
        foreach (var (name, c, library) in Census())
        {
            var program = MirBuildTest.LibraryRange(c); // Every library body, the library case's layers' constructors included (PLAN G951 U2-T).
            foreach (var body in program.Bodies)
            {
                Assert.NotNull(c.Types.OriginRows(body.Key.Body)); // Its rows' atoms classed: another declaration's throws (row 1, Z9 c2).
            }

            foreach (var o in Rows(c, library))
            {
                Assert.True(o.Body.IsBody, $"{name}: the declaration row at {o.Use} remains");
                var slice = c.Types.OriginRows(o.Body);
                var longer = slice.Atoms[c.Binding.RowEndAtomIn(o, o.Longer!)]; // as the row's producer read it, at its Condition
                var shorter = slice.Atoms[c.Binding.RowEndAtomIn(o, o.Shorter!)];
                var count = slice.Rows.Take(slice.LayerStart).Count(x => x.Site == SourceRef.Of(o.Site ?? o.Use) && slice.Atoms[x.Longer] == longer &&
                    slice.Atoms[x.Shorter] == shorter && x.Equality == o.Equality && ReferenceEquals(x.Destination, o.Type));
                Assert.True(count == (ReferenceEquals(longer.Atom, shorter.Atom) ? 0 : 1), $"{name}: {count} rows at {o.Use}");
            }

            // PLAN G215: every layer with rows has a constructor whose slice includes them.
            foreach (var layer in Rows(c, library).Select(static x => x.Body).Where(static x => x.Definition is { Kind: BindingSymbolKind.Type }).Distinct())
            {
                Assert.Contains(program.Bodies.ToArray(), x => AdtDef.IsConstructor(x.Key.Decl) && ReferenceEquals(x.Key.Decl!.Scope.Owner.SymbolOf(), layer.Definition));
            }
        }
    }

    // DECISIONS R4-M101 E1, as an oracle independent of the formation context: each body row's owner and each formed atom's body is the body
    // containing its Use or binder, but for the formation exceptions (a Closure's header is its evaluating body's, a Property's initializer and
    // its fit are a static's own body or the layer's, a default is its template, a signature is no body).
    [Fact]
    public void FormationAgreesWithContainmentOverTheCensus()
    {
        foreach (var (name, c, library) in Census())
        {
            foreach (var o in Rows(c, library))
            {
                Assert.True(Contains(o.Body, o.Use), $"{name}: the row at {o.Use} is {Show(o.Body)}");
                for (var i = 0; o.Body.IsBody && i < 2; i++)
                {
                    var end = i == 0 ? o.Longer! : o.Shorter!;
                    foreach (var atom in end.Kind == OriginKind.Intersection ? end.Operands : [end])
                    {
                        if (atom is { Kind: OriginKind.Projection or OriginKind.Inference or OriginKind.Anchor, Binder: { } binder } &&
                            binder is not (FunctionKoto or PropertyAccessorKoto or PropertyKoto))
                        {
                            Assert.True(Contains(atom.Body, binder), $"{name}: {atom.Name} at {o.Use} is {Show(atom.Body)}");
                        }
                    }
                }
            }
        }
    }

    // DECISIONS R4-M101 E2, E3 and BU-26: rows formed while Binding binds a declaration (an instance Field's or computed Property's declared
    // Type, a requirement's or an override's signature) are formed with no body and consumed by Binding's declaration judge, so no row whose
    // Use lies in a declaration part remains, and none is in a slice. The second form is PLAN G214's: its header and getter result assume
    // the getter's result well formed (SPEC 11.4, 11.5, 15.6.1), so it is complete; the first, a Field's nested borrow, is no result.
    // BU-89 (SPEC 15.3.4): a named nested or root function's row naming an enclosing body's Origin, a fixed Origin of it, is the judge's
    // too: an input's (also in a Closure body or naming a document-local) and a nested Function Type's result its inputs entail are its
    // premises, and one they do not entail is Binding's record (dev left each row to the view's InternalInvariant_Kd finding, PLAN G409).
    [Theory]
    // O-757 C1 (o757 ruling 9.1, group A; O-757 (A), SPEC 15.3.2, 15.3.3): Pair's Field condition `b outlives a` is its published
    // formation, so the declaration alone is complete; a use proves it.
    [InlineData("struct Pair {a, b}\n    public let x: ref/(ref/i32 during b) during a\n    public init(x: ref/(ref/i32 during b) during a) => self.x = x\n", true)]
    [InlineData("struct Pair {a, b}\n    public let p: ref/i32 during a\n    public init(p: ref/i32 during a) => self.p = p\n    public computed y: Option<ref/(ref/i32 during b) during a>\n        get() -> Option<ref/(ref/i32 during b) during a> => Option.None\n", true)]
    [InlineData("contract C\n    func f(x: ref/(ref/i32 during b) during a) -> i32\n", true)]
    [InlineData("open struct Base\n    public init() => ()\n    public virtual func f(self: objref/Self, x: ref/(ref/i32 during b) during a) -> i32 => 0\nstruct Derived : Base\n    public init() : base() => ()\n    override func f(self: objref/Self, x: ref/(ref/i32 during b) during a) -> i32 => 1\n", true)]
    [InlineData(Local + "    func put(slot: uniq/Array<ref/i32 during r>) -> i32 => 0\n    return 0\n", true)]
    [InlineData(Local + "    func k(cb: (ref/(ref/i32 during r)) -> Option<ref/(ref/i32 during r)>) -> i32 => 0\n    return 0\n", true)]
    [InlineData(Local + "    func k(cb: (ref/i32) -> Option<ref/(ref/i32 during r)>) -> i32 => 0\n    return 0\n", false)]
    [InlineData(ClosureBodyLocal, true)]
    [InlineData(DocumentLocal, true)]
    public void ADeclarationsRowsAreConsumedByBinding(string source, bool complete)
    {
        var c = MirBuildTest.Compile(source + Main);
        Assert.Equal(complete, c.Binding.Result.IsComplete);
        Assert.DoesNotContain(Rows(c, false), static x => Contains(default, x.Use));
        TheViewBuilds(c);
    }

    // DECISIONS R4-M101 E3 for a specialization: its signature's well-formedness rows are a declaration's, formed with no body, so Binding's
    // declaration judge proves and consumes them (BU-26).
    [Fact]
    public void ASpecializationsSignatureRowsAreADeclarations()
    {
        var c = MirBuildTest.Compile("func f<T>(x: ref/(ref/T during b) during a) -> i32 => 0\n" +
            "specialize func f<i32>(x: ref/(ref/i32 during b) during a) -> i32 => 1\n" + Main);
        Assert.True(c.Binding.Result.IsComplete);
        Assert.DoesNotContain(Rows(c, false), static x => Within(x.Use, static y => y is FunctionKoto { IsSpecialization: true }));
        TheViewBuilds(c);
    }

    // DECISIONS R4-M101 E1 (2a0-D D3): a row is the body's Binding binds it in: a function's, a Closure's body, a Closure literal's fit in
    // its evaluating body, a getter's and a `for` in it, a default as its template, a static initializer, a Field initializer as its layer,
    // a module's top-level statements, a user loop's parentless `$for.iterator` Use, a default's well-formedness at its call in the calling
    // body (DECISIONS BU-51).
    [Theory]
    [InlineData(EnvStoreConsuming, "x@ref", "Closure")]
    [InlineData(EnvStore, "func [x, target]() => store(target, value: x@ref)", "Fn:g")]
    [InlineData(Getter, "$for.iterator", "Accessor")]
    [InlineData(Pick + "func g(a: i32 = pick(3@ref, 4@ref)) -> i32 => a\n", "3@ref", "Default:g:0")]
    [InlineData(Pick + "func h(n: i32, f: () -> i32 = func [] () => pick(7@ref, 8@ref)) -> i32 => f()\n", "7@ref", "Closure")]
    [InlineData(Util + "group G\n    public let n: i32 = Util.pick(3@ref, 4@ref)\n", "3@ref", "Static:n")]
    [InlineData(FieldInit, "3@ref", "Layer:S")]
    [InlineData(Pick + "let v = pick(3@ref, 4@ref)\n", "3@ref", "TopLevel")]
    [InlineData("func total(values: Slice<i32>) -> i32\n    var sum = 0\n    for v in values\n        sum = sum + v@follow\n    return sum\n", "$for.iterator", "Fn:total")]
    [InlineData(Put2 + "func outer() -> i32\n    let long = 1\n    var keep = long@ref\n    if true\n        let short = 2\n        put2(keep@uniq, short@ref)\n    return keep@follow\n", "put2(keep@uniq, short@ref)", "Fn:outer")]
    public void ARowIsTheBodyBindingFormsItIn(string source, string site, string expected)
    {
        var c = CompilationTestHelper.Parse(source + (source.Contains("\nlet v", StringComparison.Ordinal) ? string.Empty : Main), "Program.kimi");
        c.Bind();
        var rows = Rows(c, false).Where(x => First(x.Use) == site).ToList();
        Assert.NotEmpty(rows);
        Assert.All(rows, x => Assert.Equal(expected, Describe(x.Body)));
    }

    // The library's `for` in Slice.contains forms its row at a parentless Use; it is contains' own.
    [Fact]
    public void TheLibrarysForRowIsItsFunctions()
    {
        var c = SemanticSnapshotTest.Bind("library").Compilation;
        var rows = Rows(c, true).Where(static x => First(x.Use) == "$for.iterator").ToList();
        Assert.NotEmpty(rows);
        Assert.All(rows, x => Assert.Equal("Fn:contains", Describe(x.Body)));
    }

    // DECISIONS R4-M101 E4 (Q1 (a)): a constructor's slice is its own rows, then its layer's, the same in each constructor; the layer's rows
    // are judged with the Type's public premises, as Binding judges them today, even where the constructor's premises would prove them.
    [Fact]
    public void EachConstructorEndsWithItsLayersRowsJudgedWithTheLayersPremises()
    {
        var c = MirBuildTest.Compile(FieldInit + Main);
        var constructors = Bodies(c).Where(IsProgramConstructor).Select(x => c.Types.OriginRows(x.Key.Body)).ToList();
        Assert.Equal(2, constructors.Count);
        Assert.All(constructors, x => Assert.Equal("Layer:S", Describe(x.Layer)));
        Assert.All(constructors, x => Assert.Equal(2, x.Rows.Count - x.LayerStart));
        Assert.All(constructors, x => Assert.All(x.Rows.Skip(x.LayerStart), y => Assert.Equal(OriginAtomKind.Finite, x.Atoms[y.Longer].Kind)));
        TheViewBuilds(c);

        c = MirBuildTest.Compile(InitPremise + Main);
        var init = Bodies(c).Single(IsProgramConstructor);
        var slice = c.Types.OriginRows(init.Key.Body);
        var row = Assert.Single(slice.Rows.Skip(slice.LayerStart));
        var (longer, shorter) = (slice.Atoms[row.Longer], slice.Atoms[row.Shorter]);
        Assert.Equal((OriginAtomKind.Fixed, OriginAtomKind.Fixed), (longer.Kind, shorter.Kind));
        Assert.False(Entails(c, slice.Layer, longer.Atom, shorter.Atom, row.Cases.Fixed));
        Assert.True(Entails(c, slice.Body, longer.Atom, shorter.Atom, row.Cases.Fixed));
    }

    // M's o757 ruling 48 (SPEC 8.2.3, 8.15.2, 15.3.2): a layer's identity premise numbers its slots' binder in the struct's own scope, so the
    // layer's oracle proves U's Origins outlive q where s is owner (U is i32) and where it is ref (z's formation gives c outlives q). Read on
    // the graph, the layer's oracle itself (a Field initializer's written Type forms an abstract Type's owned-atom row as a body row; only
    // a declaration row is consumed at a StoredTypeSite, owner O-875 (A)).
    [Fact]
    public void ALayersIdentityPremiseHoldsInEachOfItsCases()
    {
        var c = MirBuildTest.Compile("struct D<s/T, U> {c, q}\n    s is owner or ref\n    U is s/i32 during c\n    public let z: Option<ref/(s/i32 during c) during q>\n" +
            "    public let n: i32 = 0\n    public init(z: Option<ref/(s/i32 during c) during q>) => self.z = z@move\n" + Main);
        Assert.True(c.Binding.Result.IsComplete, string.Join(", ", c.Binding.Issues.Select(static x => $"{x.Code} {x.Node}")));
        var init = Bodies(c).Single(IsProgramConstructor);
        var z = init.Locals.ToArray().Single(static x => x.Name == "z").Type!;
        var slots = c.Kotonoha.RootKoto.NestedDeclarationContainers.OfType<StructKoto>().Single(static x => x.Name == "D").SymbolOf()!.Schema!.GenericSlots;
        var (u, q) = (c.Binding.OwnedOrigin(slots.Single(static x => x.Symbol.Name == "U").Symbol.Type!)!, z.Components[0].Origin!);
        using var oracle = c.Types.UniversalRelations(c.Types.OriginRows(init.Key.Body).Layer);
        Assert.Equal(BorrowPattern.Of(0), oracle.OwnerCases);
        foreach (var borrows in (BorrowPattern[])[BorrowPattern.None, BorrowPattern.Of(0)])
        {
            oracle.Close(q, borrows, BorrowPattern.Of(0));
            Assert.True(oracle.Outlives(u));
        }
    }

    // DECISIONS R4-M101 E4 (BU's B2): the body key decides the composition: the template of a constructor's default holds only its own rows.
    [Fact]
    public void AConstructorsDefaultTemplateHoldsOnlyItsOwnRows()
    {
        var c = MirBuildTest.Compile(FieldInit[..FieldInit.IndexOf("    public init()", StringComparison.Ordinal)] +
            "    public init(k: i32 = Util.pick(5@ref, 6@ref)) => self.n = k\n" + Main);
        var slices = Bodies(c).Where(IsProgramConstructor).Select(x => c.Types.OriginRows(x.Key.Body)).ToList();
        var template = Assert.Single(slices, static x => x.Body.Index == 0);
        Assert.Equal((2, 2, false), (template.Rows.Count, template.LayerStart, template.Layer.IsBody));
        var init = Assert.Single(slices, static x => x.Body.Index < 0);
        Assert.Equal(("Layer:S", 2), (Describe(init.Layer), init.Rows.Count - init.LayerStart));
        TheViewBuilds(c);
    }

    // G215 (DECISIONS R7-M115, superseding R4-M168's located limit): a layer whose struct has no Published constructor (its omitted base
    // clause selects none) has a MIR body of its own, keyed by the struct, and that body's slice is the layer's Field-initializer rows as
    // its own part, the one source of the slice; FieldInit's S, whose constructors' slices include its layer's rows, has no layer body.
    [Fact]
    public void AConstructorlessLayersBodysSliceIsTheLayersRows()
    {
        var c = MirBuildTest.Compile(Util + "open struct Base\n    protected init(a: i32 = 1) => ()\n    protected init(b: string = \"x\") => ()\n" +
            "struct Leaf: Base\n    public var n: i32 = Util.pick(3@ref, 4@ref)\n" + Main);
        Assert.True(c.Binding.Result.IsComplete, string.Join(", ", c.Binding.Issues.Select(static x => $"{x.Code} {x.Node}")));
        var leaf = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<StructKoto>().Single(static x => x.Name == "Leaf").SymbolOf()!;
        Assert.DoesNotContain(Bodies(c), x => AdtDef.IsConstructor(x.Key.Decl) && ReferenceEquals(x.Key.Decl!.Scope.Owner.SymbolOf(), leaf));
        var layer = Assert.Single(Bodies(c), static x => x.Key.Kind == MirBodyKind.Layer);
        Assert.Equal(new ExecutableBody(leaf), layer.Key.Body);
        var slice = c.Types.OriginRows(layer.Key.Body);
        Assert.Equal((2, 2), (slice.Rows.Count, slice.LayerStart));

        c = MirBuildTest.Compile(FieldInit + Main);
        Assert.DoesNotContain(Bodies(c), static x => x.Key.Kind == MirBodyKind.Layer);
    }

    // 2a0-D D2 (DECISIONS R7-M348): a row's Condition is in the one numbering of every scope (PairBinder.Bit), so the body's row keeps its
    // Use's Condition: each binder it names is a binder of the body (MirBody.Binders) with the same number.
    [Fact]
    public void ACaseMaskNumbersTheBodysPairBinders()
    {
        var c = MirDumpTest.Compile("adaptations");
        var masked = 0;
        foreach (var body in c.BuildMir().Bodies)
        {
            var slice = c.Types.OriginRows(body.Key.Body);
            foreach (var o in Rows(c, false).Where(x => x.Body == slice.Body && !x.Cases.Fixed.IsNone))
            {
                var useBinders = new List<PairBinder>();
                c.Binding.PairBinders(o.Use, useBinders);
                foreach (var binder in useBinders.Where(x => !x.Bit.IsNone && x.Bit.PresentIn(o.Cases.Fixed)))
                {
                    Assert.Contains(body.Binders, x => ReferenceEquals(x.Target, binder.Target) && x.Bit == binder.Bit);
                }

                Assert.Contains(slice.Rows, x => x.Site == SourceRef.Of(o.Use) && x.Cases.Fixed == o.Cases.Fixed);
                masked++;
            }
        }

        Assert.NotEqual(0, masked);
    }

    // 2a0-D D4: an Origin a local's annotation omits is pending while its initializer is bound; it reads as its resolution at the uses
    // in that initializer, so the bound the initializer recorded becomes a self-loop, which forms no row, and resolves to the borrowed
    // local's atom. Each local's pending Origin is its own (two locals of one Type keep two keys, each resolved to its own initializer's).
    [Fact]
    public void AnInitializerAliasResolvesToTheBorrowedLocalsAtom()
    {
        var c = MirBuildTest.Compile("struct H {s}\n    public let item: ref/i32 during s\n    public init(item: ref/i32 during s) => self.item = item\n" +
            "func g(p: ref/i32) -> i32\n    let local = 3\n    let h: H = H.init(local@ref)\n    let k: H = H.init(p)\n    return h.item@follow + k.item@follow\n" + Main);
        var aliases = Rows(c, false).Where(static x => First(x.Use).StartsWith("H.init(", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, aliases.Count);
        Assert.NotSame(aliases[0].Shorter, aliases[1].Shorter);
        foreach (var alias in aliases)
        {
            var longer = Atom(c, alias.Body, alias.Longer!, alias.Use);
            var shorter = Atom(c, alias.Body, alias.Shorter!, alias.Use);
            Assert.Equal(OriginKind.Inference, alias.Shorter!.Kind);
            Assert.Same(longer.Atom, shorter.Atom);
            Assert.DoesNotContain(c.Types.OriginRows(alias.Body).Rows, x => x.Site == SourceRef.Of(alias.Use));
        }

        Assert.Equal(OriginAtomKind.Finite, Atom(c, aliases[0].Body, aliases[0].Shorter!, aliases[0].Use).Kind);
        Assert.Equal(OriginAtomKind.Fixed, Atom(c, aliases[1].Body, aliases[1].Shorter!, aliases[1].Use).Kind);
    }

    // 2a0-D D5 (T1): no row comes from a Constraint proof: a Type's own clause forms rows only at the sites that form the Type, the local
    // annotation and the construction beside it (DECISIONS R7-M318; each is judged by itself, Q13), never at a use of the formed value
    // (`keep(s@move)`) that its Constraint check proves (CheckTypeOriginRelations). The clause is a body chain here (w.b is a local
    // Borrow's Origin), a row A5 judges; a fixed-fixed one the premises entail is Binding's proof and no row (the next fact; 2a0-D D1,
    // PLAN G962).
    [Fact]
    public void ATypesClauseFormsRowsOnlyWhereTheTypeIsFormed()
    {
        var c = MirBuildTest.Compile(ClauseS + "func f(p: ref/i32) -> i32\n    let v: i32 = 1\n    let s: S{w} = S.init(p, v@ref)\n" +
            "        origin w.a == p\n    return keep(s@move)\n" + Main);
        var clauses = Rows(c, false).Where(static x => x.Body.IsBody && x.Clause is { } clause && Within(clause, static y => y is StructKoto)).ToList();
        Assert.NotEmpty(clauses);
        Assert.All(clauses, x => Assert.True(Within(x.Use, static y => y.Parent is FieldKoto local && ReferenceEquals(local.TypeKoto, y)) || First(x.Use) == "S.init(p, v@ref)", $"{x.Use}"));
    }

    // 2a0-D D1 (PLAN G962): a Type's clause at a local annotation whose substituted relation is fixed-fixed and entailed by the premises
    // at the annotation (`p outlives q`) is Binding's direct proof and forms no row, as a declaration row its premises entail. Both of
    // the clause's ends are fixed by equalities, so the relation is fixed-fixed when it is formed (R7-O2 A4-L under the owner's
    // O-544 (b), design-a4l §1: an omitted slot is a region with no value then; AnOmittedSlotsTypeClauseIsAChainRow).
    [Fact]
    public void AFixedTypeClauseThePremisesEntailFormsNoRow()
    {
        var c = MirBuildTest.Compile(ClauseS + "func f(p: ref/i32, q: ref/i32) -> i32\n    origin p outlives q\n    let s: S{w} = S.init(p, q)\n" +
            "        origin w.a == p\n        origin w.b == q\n    return keep(s@move)\n" + Main);
        Assert.DoesNotContain(Rows(c, false), static x => x.Body.IsBody && x.Clause is { } clause && Within(clause, static y => y is StructKoto));
    }

    // SPEC 15.3.3, 15.3.6 (R7-O2 A4-L under the owner's O-544 (b), design-a4l §1): with w.b omitted, the Type's clause at the `let`
    // (`w.a outlives w.b`) is formed while w.b's region has no value, so it is a body chain A5 judges with the value the declaration
    // fixes (q, from the fit), not Binding's direct proof; the premise `p outlives q` proves it and the program is accepted.
    [Fact]
    public void AnOmittedSlotsTypeClauseIsAChainRow()
    {
        const string Program = ClauseS + "func f(p: ref/i32, q: ref/i32) -> i32\n    origin p outlives q\n    let s: S{w} = S.init(p, q)\n" +
            "        origin w.a == p\n    return keep(s@move)\n" + Main;
        Assert.Empty(DiagnosticCorpus.Check(Program).Diagnostics);
        var row = Assert.Single(Rows(MirBuildTest.Compile(Program), false), static x => x.Body.IsBody && x.Clause is { } clause && Within(clause, static y => y is StructKoto));
        Assert.Equal(("S{w}", "origin a outlives b"), (First(row.Use), First(row.Clause!)));
    }

    // SPEC 15.6.1, 23.1: a Type occurrence's relation, its inner Origin outliving the outer one, is that occurrence's well-formedness, a
    // WellFormed row (published without a destination); the fit of the local's initializer stays a Fit row, at the initializer (H11b D5).
    [Theory]
    [InlineData("ref/(ref/i32 during b) during a", "WellFormed")]
    [InlineData("slot", "Fit")]
    public void ATypeOccurrencesRelationIsAWellFormedRow(string site, string source)
    {
        const string Program = "func f(a: ref/i32, b: ref/i32, slot: ref/(ref/i32 during a) during b) -> i32\n" +
            "    let r: ref/(ref/i32 during b) during a = slot\n    return 0\n";
        var (_, row) = RowAt(Program, "f", site);
        Assert.Equal(source, row.Source.ToString());
    }

    // SPEC 15.6.1, 23.1.2 (PLAN G412): an occurrence's well-formedness is one row. A transparent wrapper (parentheses, a named Type's
    // layer) returns its inner node's Type, whose relation that node formed; the wrapper forms it only where it supplies the outer
    // Origin itself (a slice's trailing `during`, written or omitted).
    [Theory]
    [InlineData("let r: ref/(ref/i32 during b) during a = slot", "ref/(ref/i32 during b) during a")]
    [InlineData("let r: ((ref/(ref/i32 during b) during a)) = slot", "ref/(ref/i32 during b) during a")]
    [InlineData("var r: Option<(ref/(ref/i32 during b) during a)> = .None", "ref/(ref/i32 during b) during a")]
    [InlineData("let r: S.Item(b, a) = slot", "S.Item(b, a)")]
    [InlineData("var r: Option<(S.Item(b, a))> = .None", "S.Item(b, a)")]
    [InlineData("var r: Option<(Slice<ref/i32 during b> during a)> = .None", "Slice<ref/i32 during b> during a")]
    [InlineData("var r: Option<Slice<ref/i32 during b>> = .None", "Slice<ref/i32 during b>")]
    public void AnOccurrencesWellFormednessIsOneRow(string local, string site)
    {
        var c = MirBuildTest.Compile("contract C\n    associate Item(a, b) is ref/(ref/i32 during a) during b\nstruct S\n    Self is C\n" +
            $"func f(a: ref/i32, b: ref/i32, slot: ref/(ref/i32 during a) during b) -> i32\n    {local}\n    return 0\n" + Main);
        Assert.Equal(site, First(Assert.Single(Rows(c, false), static x => x.WellFormed).Use));
    }

    // 2a0-D §4 (D8): the body's oracle, extracted once at its root, agrees with Binding's per-request proof at the use on every fixed-fixed
    // row of the census, per Semantics case; a layer's rows with the layer's oracle.
    [Fact]
    public void TheOracleAgreesWithBindingOnEveryFixedRow()
    {
        var compared = 0;
        foreach (var (name, c, library) in Census().Append(("layer", MirBuildTest.Compile(InitPremise + Main), false)))
        {
            foreach (var o in Rows(c, library).Where(static x => x.Body.IsBody))
            {
                var slice = c.Types.OriginRows(o.Body);
                var (longer, shorter) = (Atom(c, o.Body, o.Longer!, o.Use), Atom(c, o.Body, o.Shorter!, o.Use));
                if (longer.Kind != OriginAtomKind.Fixed || shorter.Kind != OriginAtomKind.Fixed || ReferenceEquals(longer.Atom, shorter.Atom))
                {
                    continue;
                }

                var row = slice.Rows.First(x => x.Site == SourceRef.Of(o.Use) && slice.Atoms[x.Longer] == longer && slice.Atoms[x.Shorter] == shorter);
                var oracle = Entails(c, o.Body, longer.Atom, shorter.Atom, row.Cases.Fixed) &&
                    (!o.Equality || Entails(c, o.Body, shorter.Atom, longer.Atom, row.Cases.Fixed));
                Assert.True(oracle == c.Binding.IsVerifiedOriginObligation(o), $"{name}: {o.Use} {longer.Atom.Name} >= {shorter.Atom.Name}");
                compared++;
            }
        }

        Assert.NotEqual(0, compared);
    }

    // SPEC 7.2.3: a default sees only the parameters before it, also from a Closure inside it (the formation context, DECISIONS R4-M101 E1).
    [Theory]
    [InlineData("func f(a: i32 = b, b: i32 = 1) -> i32 => a\n", false)]
    [InlineData("func f(g: () -> i32 = func [] () => b, b: i32 = 1) -> i32 => g()\n", false)]
    [InlineData("func f(a: i32, b: i32 = a) -> i32 => b\n", true)]
    [InlineData("func f(a: i32, g: () -> i32 = func [a] () => a) -> i32 => g()\n", true)]
    public void ADefaultSeesOnlyTheParametersBeforeIt(string source, bool complete)
    {
        var c = MirBuildTest.Compile(source + Main);
        Assert.Equal(complete, c.Binding.Result.IsComplete);
    }

    // Immutable after Bind and pooled: a warm rebind and the view's reads (slices, atoms, an oracle) allocate nothing, and the rebind
    // stamps each row and atom with the same body.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void AWarmRebindAndTheViewsReadsAllocateNothing()
    {
        var c = MirBuildTest.Compile(EnvStore + FieldInit + Pick + "func h(a: i32 = pick(3@ref, 4@ref)) -> i32 => a\n" + Main);
        var bodies = c.BuildMir().Bodies.ToArray().Select(static x => x.Key.Body).ToArray();
        var (counts, rowStamps, atomStamps) = (Read(), RowStamps(), AtomStamps());
        Assert.Equal(counts, Read());
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            c.Binding.Bind(BindingMode.Final);
            _ = Read();
        }));
        Assert.Equal(counts, Read());
        Assert.Equal(rowStamps, RowStamps());

        // The baseline's tables hold the atoms MirOrigins appended during that pass's BuildMir (the view's contract: appended atoms are
        // per pass), so the new pass is read by the same MIR reader before the whole tables are compared.
        _ = c.BuildMir();
        Assert.Equal(atomStamps, AtomStamps());

        ExecutableBody[] RowStamps() => [.. Rows(c, false).Select(static x => x.Body)];

        (BoundOrigin Atom, ExecutableBody Body, OriginAtomKind Kind)[] AtomStamps()
            => [.. bodies.SelectMany(x => c.Types.OriginRows(x).Atoms).Select(static x => (x.Atom, x.Atom.Body, x.Kind))];

        int Read()
        {
            var rows = 0;
            foreach (var body in bodies)
            {
                var slice = c.Types.OriginRows(body);
                rows += slice.Rows.Count;
                for (var i = 0; i < slice.Rows.Count; i++)
                {
                    var row = slice.Rows[i];
                    using var oracle = c.Types.UniversalRelations(i < slice.LayerStart ? body : slice.Layer);
                    oracle.Close(slice.Atoms[row.Shorter].Atom, row.Cases.Fixed);
                    rows += oracle.Outlives(slice.Atoms[row.Longer].Atom) ? 1 : 0;
                }
            }

            return rows;
        }
    }

    // A warm rebind of nested signatures' headers (PLAN G216's forms and a Function Type annotation, each called or not) allocates nothing.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void AWarmRebindOfNestedSignatureHeadersAllocatesNothing()
    {
        var c = MirBuildTest.Compile(HeaderOnly + HeaderCalled + FunctionTypeCalled + Main);
        Assert.True(c.Binding.Result.IsComplete, string.Join(", ", c.Binding.Issues.Select(static x => $"{x.Code} {x.Node}")));
        Assert.Equal(0, AllocationMeasurement.Measure(() => c.Binding.Bind(BindingMode.Final)));
    }

    // PLAN G492-a (ii) with (iii) (the owner's O-363 (a), O-375 Q1 (a)): a Callable comparison's row names a `let` region of its body as
    // the region, an Inferred atom, and the view forms that region's bound beside it, `value outlives region`, at the row's site and
    // under its case mask; a MIR read of the local at a MIR site resolves to the value's atom, never the region's. r5n: `h`'s clause
    // leaves `z outlives x` over two `let` regions; r5nq (`let z = x`): both values are `p`, so the row is left (the owner's O-400 (b): a
    // comparison leaves a row only where its ends' values prove it; r5n, z's value the Borrow of x, is the located limit there).
    [Fact]
    public void AComparedLetRegionIsAnAtomBoundedByItsValue()
    {
        var (c, outer, slice) = ComparedSlice("r5nq");
        var (x, z) = (Slot(c, outer, slice, "x"), Slot(c, outer, slice, "z"));
        Assert.Equal((OriginAtomKind.Inferred, OriginAtomKind.Inferred, OriginAtomKind.Fixed), (slice.Atoms[x.Region].Kind, slice.Atoms[z.Region].Kind, slice.Atoms[x.Value].Kind));
        var compared = Assert.Single(slice.Rows, r => r.Longer == z.Region && r.Shorter == x.Region);
        Assert.Contains(slice.Rows, r => r is { Source: OriginRowSource.Fit, Equality: false } && (r.Longer, r.Shorter, r.Site, r.Cases.Fixed) == (x.Value, x.Region, compared.Site, compared.Cases.Fixed));
        Assert.Contains(slice.Rows, r => r is { Source: OriginRowSource.Fit, Equality: false } && (r.Longer, r.Shorter, r.Site, r.Cases.Fixed) == (z.Value, z.Region, compared.Site, compared.Cases.Fixed));
        Assert.DoesNotContain(slice.Rows, r => r.Site != compared.Site && (r.Longer == x.Region || r.Shorter == x.Region || r.Longer == z.Region || r.Shorter == z.Region));
    }

    // SPEC 15.3.6 (PLAN G492-a (ii), design §13.13; TyCtxt.MeetOperand): an operand of a table meet is named as the meet holds it, never
    // resolved again at the asking site. veqzq (veqz with `let z = x`, whose values prove the row; O-400 (b)): the meet a comparison's
    // row names holds x's region, and its operand is that region's
    // atom, the one the value row `p outlives region` bounds, whatever site asks; resolved at a site it was the value's atom, `p`'s, so
    // the region's bound never reached the meet.
    [Fact]
    public void ATableMeetsOperandIsNamedAsTheMeetHoldsIt()
    {
        var (c, outer, slice) = ComparedSlice("veqzq");
        var x = Slot(c, outer, slice, "x");
        var meet = Assert.Single(Enumerable.Range(0, slice.Atoms.Count), i => slice.Atoms[i].Atom is { Kind: OriginKind.Intersection } atom &&
            atom.Operands.Any(o => ReferenceEquals(o, slice.Atoms[x.Region].Atom)));
        var operands = Operands(slice.Rows[0].Site);
        Assert.Contains(x.Region, operands);
        Assert.Contains(slice.Rows, r => r.Longer == x.Value && r.Shorter == x.Region);
        Assert.Equal(operands, Operands(slice.Rows[^1].Site));

        int[] Operands(SourceRef site) => [.. Enumerable.Range(0, slice.Atoms[meet].Atom.Operands.Count).Select(i => c.Types.MeetOperand(outer.Key.Body, meet, i, site))];
    }

    // RS-6b (§2; M's ruling 2.2, artifacts/units/rs-6b/labels.md; M's o757 ruling 47): a body's ValueBinders, the binders the values and the
    // premises its view reads depend on (bits by number, `.`-joined). The values: a Closure carrying r, whose value `a and b` has b under s (e1) and under t (e2), both (tb-up-v);
    // one carrying r, whose value a is the same in every case, none (same-up-v); the function itself, which carries nothing and has no call
    // region, none; k, whose region of g5's call is fixed at its call with lv's region a source where s is ref (clo-r5u-v), s. The premises:
    // f, whose input `x: s/T` has no Origin where s is owner, s (an OwnerCase edge), and so its Closure's body; one whose `U is s/T during c`
    // stores c only where s is ref (Identity edges), s.
    [Theory]
    [InlineData("tb-up-v", true, "0.1")]
    [InlineData("tb-up-v", false, "")]
    [InlineData("same-up-v", true, "")]
    [InlineData("clo-r5u-v", false, "0")]
    [InlineData("owner-case-v", false, "0")]
    [InlineData("owner-case-v", true, "0")]
    [InlineData("id-pair-v", false, "0")]
    [InlineData("id-pair-v", true, "0")]
    public void ABodysValueBindersAreThoseOfTheValuesAndPremisesItReads(string program, bool closure, string binders)
    {
        var c = MirBuildTest.Compile(ValueBinderProgram(program));
        Assert.True(c.Binding.Result.IsComplete, string.Join(", ", c.Binding.Issues.Select(static x => $"{x.Code} {x.Node}")));
        var body = Bodies(c).Single(x => closure ? IsProgramClosure(x) : !IsProgramClosure(x) && x.Key.Decl?.Name is "f" or "k");
        using var relations = c.Types.UniversalRelations(body.Key.Body);
        var read = c.Types.ValueBinders(body.Key.Body, relations);
        Assert.Equal(binders, string.Join('.', Enumerable.Range(0, 64).Where(j => BorrowPattern.Of(j).PresentIn(read))));
    }

    // RS-6b rule 7 (M's ruling 3.1; PLAN G2146): rxv-hy-v (artifacts/units/m-twins-1214/p/rxv-hy-v, V): the Closure d carries y.s and z.s,
    // whose D1 values name each other (D1 answers each region at its own case: y.s's is the owner case's `z.s and t`, z.s's the ref case's
    // y.s), which overflowed the stack while the view interned them. Its slice forms, its carried regions are marked read by value, and
    // each one's kind read in each case of s ends, Fixed.
    [Fact]
    public void ACarriedPairWhoseCaseFreeValuesNameEachOtherIsReadPerClass()
    {
        var c = MirBuildTest.Compile("struct C {s}\n    public let call: (ref/i32 during s) -> i32\n" +
            "    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\n" +
            "func f<s/T>(t: ref/i32, u: ref/i32, q: ref/i32, hy: C, hz: C) -> i32\n    s is owner or ref\n    origin t outlives hy.s\n" +
            "    origin hz.s outlives hy.s\n    origin hz.s outlives t\n    origin u outlives t\n    origin u outlives hz.s\n" +
            "    var b: (C{y}, C{z}, Option<s/(ref/i32 during y.s) during z.s>, Option<s/(ref/i32 during y.s) during u>) = (hy@move, hz@move, .None, .None)\n" +
            "        origin y.s outlives (z.s and t)\n    let d = func [b@move] () -> i32\n" +
            "        let e: Option<ref/(ref/i32 during y.s) during hy.s> = .None\n        return 0\n    return 0\n" + Main);
        Assert.True(c.Binding.Result.IsComplete, string.Join(", ", c.Binding.Issues.Select(static x => $"{x.Code} {x.Node}")));
        var body = Bodies(c).Single(IsProgramClosure).Key.Body;
        var slice = c.Types.OriginRows(body);
        var valued = Enumerable.Range(0, slice.Atoms.Count).Where(i => slice.Atoms[i] is { ByValue: true, Atom.Kind: not OriginKind.Intersection }).ToArray();
        Assert.NotEmpty(valued);
        foreach (var borrows in (BorrowPattern[])[BorrowPattern.None, BorrowPattern.Of(0)])
        {
            Assert.All(valued, i => Assert.Equal(OriginAtomKind.Fixed, c.Types.ClassKind(body, i, borrows, BorrowPattern.None).Kind));
        }
    }

    // RS-6b (M's ruling 2.2; F's c1 review B2): a library body's call regions fixed at their calls stay published with its frozen rows after
    // the program pass (PassPart.CallFixedRegions, CallRegionsFixedIn), each once. ValueBinders cannot observe the set, so its count is
    // asserted (F's re-check R1). Today the library has no such region (both counts 0, artifacts/units/rs-6b/impl-b/c1r/ff.log), so the row
    // fails on 533795949 only once one appears.
    [Fact]
    public void ALibraryBodysCallFixedRegionsStayPublishedAfterTheProgramPass()
    {
        var part = MirBuildTest.Compile("public func main() => ()\n").Binding.Library.Layer.Part;
        var fixedAtCall = part.Regions.Count(static x => x.Value.FixedBy is Binding.RegionFixing.Call or Binding.RegionFixing.CaseLimits);
        Assert.Equal(fixedAtCall, part.CallFixedRegions.Values.Sum(static x => x.Count));
    }

    // SPEC 15.3.6 ("Where its row has bounds and none gives anything, it is read as what the row forms from them as recorded"; "To another variable's candidate it still gives nothing"), 15.6.5, 8.15.2:
    // where s is an owner the call's region has no candidate and is the one its upper bound names, so wy's chain through it
    // needs `y outlives c.s` (open: two's r.q is r.p, open-let: a `let`'s region), and the error stands at u, "the relation that leads into its last end".
    // (The blind reader names g, the chain's first relation.) From a lower bound alone it is recorded as nothing: u is wo's o, neither wb's b nor less, and wy needs `y outlives o`.
    // Labels, blind: .85 / .85, .85 (1225-m-rc), .78, .86, .87, .78 / .70 (1225-m-ru, recorded-both-v 1225ds).
    [Theory]
    [InlineData("open-v", CallOriginRelationTest.Takes + "struct Two {p, q}\n    public let u: Option<ref/i32 during p>\n    public let w: Option<ref/i32 during q>\nfunc two<s2/U>(wa: s2/U during a0) -> Two{r}\n    s2 is owner or ref\n    origin r.p == a0\n    origin a0 outlives r.q\n    return $abort(\"no\")\nfunc f<s/T>(wa: s/i32 during a, wy: ref/i32 during y, hc: C{c}, k: Option<ref/(s/i32 during a) during c.s>) -> i32\n    s is owner or ref\n    origin y outlives a\n#    let t: Two{h} = two(wa@move)\n    let z: Option<ref/i32 during h.p> = .None\n    let u: Option<ref/i32 during c.s> = z\n    let g: Option<ref/i32 during h.q> = .Some(wy)\n    return 0\n", "    origin y outlives c.s\n", "")]
    [InlineData("open-i", CallOriginRelationTest.Takes + "struct Two {p, q}\n    public let u: Option<ref/i32 during p>\n    public let w: Option<ref/i32 during q>\nfunc two<s2/U>(wa: s2/U during a0) -> Two{r}\n    s2 is owner or ref\n    origin r.p == a0\n    origin a0 outlives r.q\n    return $abort(\"no\")\nfunc f<s/T>(wa: s/i32 during a, wy: ref/i32 during y, hc: C{c}, k: Option<ref/(s/i32 during a) during c.s>) -> i32\n    s is owner or ref\n    origin y outlives a\n#    let t: Two{h} = two(wa@move)\n    let z: Option<ref/i32 during h.p> = .None\n    let u: Option<ref/i32 during c.s> = z\n    let g: Option<ref/i32 during h.q> = .Some(wy)\n    return 0\n", "", "UnprovenOriginRelation_Kd: let u: Option<ref/i32 during c.s> = z")]
    [InlineData("open-let-i", CallOriginRelationTest.Waits + CallOriginRelationTest.Takes + "func pick<s2/U>(wa: s2/U during a0, we: Option<ref/i32 during a0>) -> ref/i32 during x0\n    s2 is owner or ref\n    origin a0 outlives x0\n    return $abort(\"no\")\nfunc f<s/T>(wa: s/i32 during a, wy: ref/i32 during y, hc: C{c}) -> i32\n    s is owner or ref\n    origin y outlives a\n    let b: Option<D{q}> = .None\n    let e: Option<ref/i32 during q.s> = .None\n    let t = pick(wa@move, e)\n    let u: Option<ref/i32 during c.s> = e\n" + CallOriginRelationTest.SomeWy, "", "UnprovenOriginRelation_Kd: let u: Option<ref/i32 during c.s> = e")]
    [InlineData("recorded-v", Ring, "    origin y outlives o\n", "")]
    [InlineData("recorded-both-v", Ring, "    origin y outlives o\n    origin b outlives o\n", "")]
    [InlineData("recorded-through-v", Ring, "    origin y outlives b\n    origin b outlives o\n", "")]
    [InlineData("recorded-case-v", "func ring<s2/U>(wa: s2/U during x0, wb: ref/i32 during x0) -> ref/i32 during m0\n    s2 is owner or ref\n    origin m0 outlives x0\n    return $abort(\"no\")\nfunc two(p: ref/i32 during w0, q: ref/i32 during w0) -> ref/i32 during w0 => p\nfunc f<s/T>(wa: s/i32 during a, wb: ref/i32 during b, wo: ref/i32 during o, wy: ref/i32 during y) -> i32\n    s is owner or ref\n#    let t = ring(wa@move, wb)\n" + AtU, "    origin y outlives o\n", "")]
    [InlineData("recorded-i", Ring, "    origin y outlives b\n", "UnprovenOriginRelation_Kd: let g: Option<ref/i32 during u> = .Some(wy)")]
    public void ARegionWithoutACandidateIsReadAsRecordedInEachCase(string form, string program, string given, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program.Replace("#", given, StringComparison.Ordinal) + Main, records);

    // The census sets as MirCensusTest loads them (R4-M12): the library, the milestones, the goldens and the accepting SPEC variants.
    private static IEnumerable<(string Name, Compilation Compilation, bool Library)> Census()
    {
        foreach (var name in SemanticSnapshotTest.CaseNames().Where(static x => x == "library" || x.StartsWith("milestone/", StringComparison.Ordinal)))
        {
            yield return (name, SemanticSnapshotTest.Bind(name).Compilation, name == "library");
        }

        foreach (var program in MirDumpTest.Programs)
        {
            yield return ("golden/" + program.Data, MirDumpTest.Compile(program.Data), false);
        }

        foreach (var example in DiagnosticCorpus.SpecCases)
        {
            for (var i = 0; i < example.Variants.Length; i++)
            {
                if (example.Variants[i].Expected.Length == 0)
                {
                    yield return ($"spec/{example.Name}/{i}", VerifiedSpecExampleTest.Bind(DiagnosticCorpus.Source(example, example.Variants[i])), false);
                }
            }
        }
    }

    // The Origin obligations of the body-origin deadline whose Use is in the program, or in the library for the library.
    private static IEnumerable<BindingObligation> Rows(Compilation c, bool library)
        => c.Binding.Obligations.Where(x => x is { Kind: BindingObligationKind.OriginOutlives, Deadline: BindingDeadline.BodyOrigins } &&
            x is { Longer: not null, Shorter: not null } &&
            x.Use.CodeContext.SourceDocument?.Path?.StartsWith("compiler://", StringComparison.Ordinal) == library);

    // A MIR body's key in the view's form: a default template's index, or a module's ordinal for top-level statements.
    // An atom's entry in a body's table, read through the view at a syntax site (the view takes MIR's SourceRef and returns the index).
    private static OriginAtomEntry Atom(Compilation c, ExecutableBody body, BoundOrigin origin, Koto site)
        => c.Types.OriginRows(body).Atoms[c.Types.OriginAtom(body, origin, SourceRef.Of(site))];

    // A row of OriginPremiseCatalogTest's ComparisonRegionRows by name: its compilation, `outer`'s MIR body and that body's slice.
    private static (Compilation Compilation, MirBody Outer, Binding.OriginRowSet Slice) ComparedSlice(string row)
    {
        var c = MirBuildTest.Compile(OriginPremiseCatalogTest.ComparisonRegionRows.Single(x => x.Data.Item1 == row).Data.Item2 + Main);
        Assert.True(c.Binding.Result.IsComplete, string.Join(", ", c.Binding.Issues.Select(static x => $"{x.Code} {x.Node}")));
        var outer = Bodies(c).Single(static x => x.Key.Decl?.Name == "outer");
        return (c, outer, c.Types.OriginRows(outer.Key.Body));
    }

    // RS-6b's twins (artifacts/units/rs-6b/p/), each valid.
    private static string ValueBinderProgram(string program) => program switch
    {
        "tb-up-v" => "func f<s/T, t/U>(a: ref/i32, b: ref/i32, x: ref/i32, w: ref/Option<s/T during b> during x, w2: ref/Option<t/U during b> during x) -> i32\n" +
            "    s is owner or ref\n    t is owner or ref\n    origin a outlives x\n    var r: ref/i32 = a\n    let e1: Option<s/(ref/i32 during b) during r> = .None\n" +
            "    let e2: Option<t/(ref/i32 during b) during r> = .None\n    let d = func [r@move] () -> ref/i32 during x => r\n    return 0\n" + Main,
        "same-up-v" => "func f<s/T>(a: ref/i32, b: ref/i32, x: ref/i32) -> i32\n    s is owner or ref\n    origin a outlives x\n    var r: ref/i32 = a\n" +
            "    let d = func [r@move] () -> ref/i32 during x => r\n    return 0\n" + Main,
        "id-pair-v" => "func f<s/T, U>(t: ref/T during b, x: ref/i32 during c) -> i32\n    s is owner or ref\n    U is s/T during c\n    origin c outlives b\n" +
            "    let d = func () -> i32\n        let w: Option<ref/U during b> = .None\n        return 0\n    return 0\n" + Main,
        "owner-case-v" => "func f<s/T>(x: s/T) -> i32\n    s is owner or ref\n    let d = func () -> i32 => 0\n    return 0\n" + Main,
        _ => "func g5<s2/U>(x: Option<ref/i32 during q>, y: s2/U during q) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\n" +
            "func k<s/T>(p: ref/i32, z: s/i32 during m) -> i32\n    s is owner or ref\n    origin m outlives p\n    var lv: s/i32 = z@move\n" +
            "    let t = g5<s/i32>(.Some(p), lv@move)\n    let d = func [t@move] () -> ref/i32 during p => t\n    return 0\n" + Main,
    };

    // A `let` local's slot in a body's table: its region's own atom, found by identity since no MIR site resolves to it, and the atom its
    // MIR Type's Origin resolves to at the local's declaration, the value's.
    private static (int Region, int Value) Slot(Compilation c, MirBody body, Binding.OriginRowSet slice, string name)
    {
        var local = body.Locals.ToArray().Single(x => x.Name == name);
        var value = c.Types.OriginAtom(body.Key.Body, local.Type!.Origin!, body.Subject(local.Source));
        var region = Enumerable.Range(0, slice.Atoms.Count).Where(i => ReferenceEquals(slice.Atoms[i].Atom, local.Type.Origin)).DefaultIfEmpty(-1).Single();
        var table = string.Join(" ", slice.Atoms.Select(static (x, i) => $"{i}:{x.Kind}:{x.Atom.Kind}")) + "; " +
            string.Join(" ", slice.Rows.Select(static x => $"{x.Longer}>{x.Shorter}{(x.Equality ? "=" : string.Empty)}:{x.Source}"));
        Assert.True(region >= 0 && region != value, $"{name}: region {region}, value {value}; {table}");
        return (region, value);
    }

    // A row's Site as its syntax's first line (the view publishes a SourceRef).
    private static string Site(Compilation c, OriginRow row) => First(c.SyntaxOf(row.Site));

    private static string First(Koto node) => (node.ToString() ?? string.Empty).Split('\n')[0].Trim();

    private static bool InProgram(Koto node) => node.CodeContext.SourceDocument?.Path == "Program.kimi";

    private static MirBody[] Bodies(Compilation c) => c.BuildMir().Bodies.ToArray();

    // DECISIONS BU-102: every MIR body's slice of the view builds; a broken contract throws in a complete compilation.
    private static void TheViewBuilds(Compilation c) => Assert.All(Bodies(c), x => _ = c.Types.OriginRows(x.Key.Body));

    private static bool IsProgramConstructor(MirBody body) => body.Key.Decl is { Name: "init" } constructor && InProgram(constructor.Declaration);

    private static bool IsProgramClosure(MirBody body) => body.Key is { Kind: MirBodyKind.Closure, Decl: { } literal } && InProgram(literal.Declaration);

    private static bool IsBodyOf(FunctionKoto function, Koto part) => ReferenceEquals(part, function.Body) || ReferenceEquals(part, function.ExpressionBody);

    private static string Describe(ExecutableBody body) => body.Definition switch
    {
        null => body.IsBody ? "TopLevel" : "None",
        { Declaration: FunctionKoto { IsAnonymous: true } } => "Closure",
        { Kind: BindingSymbolKind.PropertyAccessor } => "Accessor",
        { Kind: BindingSymbolKind.Property } symbol => $"Static:{symbol.Name}",
        { Kind: BindingSymbolKind.Function } symbol => body.Index >= 0 ? $"Default:{symbol.Name}:{body.Index}" : $"Fn:{symbol.Name}",
        { } symbol => $"Layer:{symbol.Name}",
    };

    private static string Show(ExecutableBody body) => $"{Describe(body)} {body.Definition?.Declaration.ToString()?.Split('\n')[0]}";

    // Whether a node has an ancestor (or is one) that the predicate accepts.
    private static bool Within(Koto node, Func<Koto, bool> predicate)
    {
        for (var current = node; current is not null; current = current.Parent)
        {
            if (predicate(current))
            {
                return true;
            }
        }

        return false;
    }

    // The census oracle: whether a body is the one syntactic containment gives a node (true for a node without parents, which only the
    // formation context can place), with the formation exceptions.
    private static bool Contains(ExecutableBody body, Koto node)
    {
        Koto? previous = null;
        for (var current = node; current is not null; previous = current, current = current.Parent)
        {
            switch (current)
            {
                case FunctionKoto { IsAnonymous: true } closure when previous is not null && IsBodyOf(closure, previous):
                    return ReferenceEquals(body.Definition?.Declaration, closure) && body.Index < 0;
                case FunctionKoto { IsAnonymous: true }:
                    continue; // A Closure's header and its literal are its evaluating body's.
                case FunctionKoto function:
                    return FunctionPart(body, function, previous);
                case PropertyAccessorKoto accessor:
                    return previous is not null && ReferenceEquals(previous, accessor.Body)
                        ? ReferenceEquals(body.Definition?.Declaration, accessor) : !body.IsBody;
                case PropertyKoto property:
                    return previous is null && property.InitializerKoto is null ? !body.IsBody : InitializerPart(body, property, previous);
                case DeclarationContainerKoto or AliasKoto:
                    return !body.IsBody;
            }
        }

        return true;
    }

    // A function's body, base initializer and `=> e` are its own body (a module's top-level statements by the module's ordinal); default i
    // is its template i; its signature is no body.
    private static bool FunctionPart(ExecutableBody body, FunctionKoto function, Koto? part)
    {
        if (part is not null && (IsBodyOf(function, part) || ReferenceEquals(part, function.BaseInitializer)))
        {
            return function.IsGenerated ? body.Definition is null && body.Index == function.SyntaxOwner!.Module
                : ReferenceEquals(body.Definition?.Declaration, function) && body.Index < 0;
        }

        for (var i = 0; i < function.Parameters.Count; i++)
        {
            if (part is not null && ReferenceEquals(part, function.Parameters[i].DefaultValue))
            {
                return ReferenceEquals(body.Definition?.Declaration, function) && body.Index == i;
            }
        }

        return !body.IsBody;
    }

    // A Property's initializer and its fit (at the Property itself) are a static's own body or the layer's, its struct; its declared Type
    // is no body.
    private static bool InitializerPart(ExecutableBody body, PropertyKoto property, Koto? part)
    {
        if (part is not null && !ReferenceEquals(part, property.InitializerKoto))
        {
            return !body.IsBody;
        }

        return ReferenceEquals(body.Definition?.Declaration, property.Parent is GroupKoto ? property : property.Parent);
    }

    // Whether a body's oracle entails `longer outlives shorter` in a Semantics case.
    private static bool Entails(Compilation c, ExecutableBody body, BoundOrigin longer, BoundOrigin shorter, BorrowPattern condition)
    {
        using var oracle = c.Types.UniversalRelations(body);
        oracle.Close(shorter, condition);
        return oracle.Outlives(longer);
    }
}
