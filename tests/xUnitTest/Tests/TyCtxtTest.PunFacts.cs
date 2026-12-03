// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

// C-189: the Binding facts A5's pun rule reads (the Middle's G667b), for the Middle's named programs and the design reviews' forms
// (Q1-Q7), and C-211's leading step (the Middle's G667c). Fail-before: PlaceKey, Select, SameStructure, NoStore and Leading do not exist.
public sealed partial class TyCtxtTest
{
    // pOver (I): the pun target's own layers with their step and pointee (a raw layer states no Origin but the owning mark, S1-h44).
    private const string StatedSource =
        "func s() -> raw/u8\n    return Raw.allocate<u8>(8)\n" +
        "func keep(slot: raw/(raw/u8), value: raw/u8) => ()\n" +
        "func u()\n    var kk: u8 = 1\n    let r = kk@uniq\n    var spare: raw/u8 = r@follow@raw\n    var other: raw/u8 = null\n" +
        "    var p: raw/(raw/u8) = other@raw\n    let bytes = p@raw@raw/usize\n    unsafe => *bytes = s()@usize\n    keep(p, spare)\n    kk = 2\n" +
        "struct Packet\n    internal var pair: (raw/u8 during self, i32)\n    public init() => self.pair = (null, 0)\n" +
        "struct Wrap<T>\n    public var value: T\n" +
        "struct Nest\n    internal var inner: Packet\n" +
        "struct Plain\n    public var p: raw/u8\n" +
        "struct Via\n    internal var p: raw/Packet during self\n" +
        "enum Cell\n    Some(raw/i32 during self)\n    None\n" +
        "enum Ev\n    A(Packet)\n    B\n" +
        "contract HasItem\n    associate Item\n" +
        "struct Src\n    Self is HasItem\n    associate HasItem.Item is raw/u8\n" +
        "struct HA<S>\n    S is HasItem\n    var x: S.Item\n" +
        "func pp<b/B, c/C, d/D>(pr: b/Packet, po: c/Packet, pd: d/Packet) -> ()\n    b is ref or uniq\n    c is owner or uniq\n    d is ref\n    return ()\n" +
        "func cl(y: uniq/u8 during e, p: raw/u8)\n    var b = Packet.init()\n    let k = func [p] () => p\n    _ = k()\n" +
        "    let m = func [b@move] () => ()\n    m()\n" +
        "func probe(b: Packet, x: uniq/u8 during a, y: uniq/u8 during e, bare: (raw/u8, i32),\n" +
        "    two: [2 of u8], three: [3 of u8], w: (u8, raw/(raw/u8)), n: Nest,\n" +
        "    h: raw/Packet, gg: raw/(raw/Packet),\n" +
        "    rb: uniq/Packet during a, sb: ref/Packet during a, pl: Plain, via: Via, cell: Cell, arr: Array<Packet>,\n" +
        "    ha: raw/Array<Packet>, fb: (raw/u8) -> (), wb: Wrap<raw/u8>,\n" +
        "    tb: [2 of raw/u8], rr: ref/(raw/Packet), hr: raw/(ref/Packet during a), he: raw/Ev,\n" +
        "    hc: raw/Cell, hy: HA<Src>) -> ()\n    return ()\n" +
        "#Layout(\"C\")\nstruct CNode\n    public var tag: u32\n    public var next: raw/u8\n" +
        "#Layout(\"C\")\nstruct CArr\n    public var items: [2 of CNode]\n    public var n: u32\n" +
        "struct KNode\n    public var tag: u32\n    public var next: raw/u8\n" +
        "func lead<length N>(la: [2 of u16], lz: [0 of u16], ln: [N of u16], lnn: [2 of [N of raw/u8]], lc: CNode, lca: CArr,\n" +
        "    lk: KNode, lr: raw/CNode) -> ()\n    return ()\n" +
        "struct OBox\n    public var v: u64\n" +
        "#Layout(\"C\")\nstruct CLink {a}\n    public var link: Option<ref/u32 during a>\n    public var next: raw/u8\n" +
        "func leadO<T>(oR: Option<ref/u8 during a>, oU: Option<uniq/u8 during a>, oO: Option<obj/OBox>, oRc: Option<rc/OBox>,\n" +
        "    oA: Option<arc/OBox>, oOr: Option<objref/OBox during a>, oOu: Option<objuniq/OBox during a>, oRaw: Option<raw/u8>,\n" +
        "    oOpt: Option<Option<ref/u8 during a>>, oTup: Option<(ref/u8 during a, i32)>, oI: Option<i32>, oT: Option<T>, cl: CLink) -> ()\n    return ()\n" +
        "public func main() => ()\n";

    // SPEC 5.7 Origins, Reading a Field, Writing a Field (C-189 B1, B2): a raw layer's step at a Place, by the Place's path from its root.
    // Labels from SPEC before output: Address = no Origin, Own = `self` on every path (S1-h44: the owning mark belongs to the layer's
    // position; a raw layer states no other Origin), Exclusive = a borrow's referent, Unsupported = U2. A path step: MIR's Arg (`*`: a step
    // past the value, Arg 0).
    [Theory]
    [InlineData("u.p", "", "raw/raw/u8 Address raw/u8")] // pOver: p states none.
    [InlineData("u.other", "", "raw/u8 Address u8")]
    [InlineData("x", "", "- Exclusive u8")] // A uniq layer: its referent is Past.
    [InlineData("b", "0", "raw/u8 Own u8")] // b.pair: the `self` layer through no dereference (5.7 Writing a Field).
    [InlineData("b", "0 0", "raw/u8 Own u8")] // b.pair.0.
    [InlineData("n", "0 0 0", "raw/u8 Own u8")] // n.inner.pair.0 (review K3): one instance deeper, still Own.
    [InlineData("pl", "0", "raw/u8 Address u8")] // An unstated layer.
    [InlineData("h", "* 0 0", "raw/u8 Own u8")] // (*h).pair.0: past an unstated raw pointer, still the `self` layer.
    [InlineData("gg", "* * 0 0", "raw/u8 Own u8")] // (**gg).pair.0: past two dereferenced pointers.
    [InlineData("rb", "* 0 0", "raw/u8 Own u8")] // Through a uniq borrow.
    [InlineData("sb", "* 0 0", "raw/u8 Own u8")] // Through a ref borrow: the same.
    [InlineData("via", "0 * 0 0", "raw/u8 Own u8")] // (*via.p).pair.0: past via.p's own `self` layer.
    [InlineData("cell", "0 0", "raw/i32 Own i32")] // A Case payload's `self` layer (Downcast, then the component).
    [InlineData("arr", "* 0 0", "raw/u8 Own u8")] // An Array element: an own step keeps no dereference.
    [InlineData("ha", "* * 0 0", "raw/u8 Own u8")] // (*ha)[i].pair.0.
    [InlineData("pr", "* 0 0", "raw/u8 Own u8")] // Review Q1: a pair admitting ref or uniq: through its dereference.
    [InlineData("pd", "* 0 0", "raw/u8 Own u8")] // Review Q1: a pair admitting ref: the same.
    [InlineData("po", "* 0 0", "raw/u8 Unsupported u8")] // Review Q2: a pair admitting owner: U2 (PathOrigin's), no stated Origin.
    [InlineData("rr", "* * 0 0", "raw/u8 Own u8")] // Review Q5: the last dereferenced pointer is the unstated raw one.
    [InlineData("hr", "* * 0 0", "raw/u8 Own u8")] // Review Q5: the last is the ref.
    [InlineData("he", "* 0 0 0 0", "raw/u8 Own u8")] // Review Q6: an enum payload behind an unstated raw layer.
    [InlineData("hc", "* 0 0", "raw/i32 Own i32")]
    [InlineData("hy", "0", "raw/u8 Address u8")]
    [InlineData("m", "0 0 0", "raw/u8 Own u8")] // Review Q4: a captured Packet's `self` layer, by value.
    public void C189TheStatedLayerFollowsThePlacesPath(string root, string path, string expected)
    {
        var (c, locals, p) = PunForms();
        var key = PlaceKey.Root(root.Contains('.') ? locals[(root.Split('.')[0], root.Split('.')[1])] : p[root]);
        foreach (var step in path.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            key = c.Types.Select(key, step == "*" ? 0 : int.Parse(step), []);
        }

        var into = new List<OwnLayer>();
        Assert.True(c.Types.OwnLayers(key, [], into));
        Assert.Equal(expected, Describe(into));
    }

    // C-211 (PLAN G667c): the one step of a Place's leading chain, the part the specification places at the Place's own address: a fixed
    // array's element at any length (SPEC 4.1: element i at offset i * stride; the step reads no length), a `#Layout("C")` struct's first
    // Field (IMPL 21.1.2: offset 0); no other Type promises one. Labels from SPEC before output: each step's kind (E: an element, F: a
    // first Field) and Type, to the chain's end. The first written Field is MIR's Field 0, and they cannot differ: C layout has no base
    // and one storage fragment (SPEC 6.7.1), a struct has no static Field, and stored Fields keep declaration order (AdtDef.Fields;
    // a computed property is no stored Field): no row can tell them apart.
    [Theory]
    [InlineData("la", "", "E u16")] // A constant length.
    [InlineData("lz", "", "E u16")] // Length 0.
    [InlineData("ln", "", "E u16")] // A generic length.
    [InlineData("lnn", "", "E [N of raw/u8]; E raw/u8")] // A nest of arrays.
    [InlineData("lc", "", "F u32")]
    [InlineData("lca", "", "F [2 of CNode]; E CNode; F u32")] // A C struct whose first Field is a fixed array of C structs.
    [InlineData("lr", "*", "F u32")] // Past a dereference, which the step keeps.
    [InlineData("lk", "", "")] // A Kimigayo-layout struct.
    [InlineData("bare", "", "")] // A Tuple.
    [InlineData("cell", "", "")] // An enum,
    [InlineData("cell", "0", "")] // and its Case key.
    [InlineData("h", "", "")] // A raw pointer.
    [InlineData("oR", "", "F ref/u8")] // G808 (IMPL 21.1.3): a nonnull Option's Some payload is its whole word, at its address (the Some Case, component 0),
    [InlineData("oU", "", "F uniq/u8")] // for each of IMPL's seven layer kinds;
    [InlineData("oO", "", "F obj/OBox")]
    [InlineData("oRc", "", "F rc/OBox")]
    [InlineData("oA", "", "F arc/OBox")]
    [InlineData("oOr", "", "F objref/OBox")]
    [InlineData("oOu", "", "F objuniq/OBox")]
    [InlineData("cl", "", "F Option<ref/u32>; F ref/u32")] // a C struct's first Field, then its payload;
    [InlineData("oR", "0", "")] // the Some Case key is no step of its own;
    [InlineData("oRaw", "", "")] // IMPL 21.1.3 excludes raw/T,
    [InlineData("oOpt", "", "")] // Option<Option<R>>,
    [InlineData("oTup", "", "")] // a Tuple containing a reference,
    [InlineData("oI", "", "")] // a Scalar payload,
    [InlineData("oT", "", "")] // and an abstract one (SPEC 8.15.1: a binding's).
    public void C211TheLeadingStepIsThePartAtAPlacesOwnAddress(string root, string path, string expected)
    {
        var (c, _, p) = PunForms();
        var key = PlaceKey.Root(p[root]);
        foreach (var step in path.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            key = c.Types.Select(key, step == "*" ? 0 : int.Parse(step), []);
        }

        var rows = new List<string>();
        var part = c.Types.Leading(key, [], out var element);
        for (; part.Type is not null; part = c.Types.Leading(part, [], out element))
        {
            Assert.Same(key.Through, part.Through);
            rows.Add($"{(element ? "E" : "F")} {Binding.DiagnosticTypeName(part.Type)}");
        }

        Assert.False(element); // `element` true always comes with a part: the chain's end, a null Type, is no element step.
        Assert.Equal(expected, string.Join("; ", rows));
    }

    // C-211: total: an unbound key has no part.
    [Fact]
    public void C211AnUnboundKeyLeadsNowhere()
    {
        var (c, _, _) = PunForms();
        Assert.Null(c.Types.Leading(new PlaceKey(null, null, null, -1, null), [], out var element).Type);
        Assert.False(element);
    }

    [Fact]
    [Trait("Purpose", "Allocation")]
    public void C211AWarmLeadingStepAllocatesNothing()
    {
        var (c, _, p) = PunForms();
        var (t, forms) = (c.Types, p.Values.ToArray());
        void Read()
        {
            foreach (var form in forms)
            {
                for (var part = t.Leading(PlaceKey.Root(form), [], out _); part.Type is not null; part = t.Leading(part, [], out _))
                {
                }
            }
        }

        Read();
        Assert.Equal(0, AllocationMeasurement.Measure(Read));
    }

    // A call input's Type-level walk past a layer (the Middle's first step and past it): OwnLayers' Past key carries the dereference.
    [Fact]
    public void C189PastALayerTheKeyCarriesTheDereference()
    {
        var (c, _, p) = PunForms();
        var into = new List<OwnLayer>();
        string Past(string root)
        {
            into.Clear();
            Assert.True(c.Types.OwnLayers(PlaceKey.Root(p[root]), [], into));
            var past = into[0].Past;
            into.Clear();
            Assert.True(c.Types.OwnLayers(past, [], into));
            return Describe(into);
        }

        Assert.Equal("raw/u8 Own u8", Past("h")); // Review form 2.
        Assert.Equal("raw/u8 Own u8", Past("rb"));
    }

    [Fact]
    public void C189SameStructureTreatsOriginsAsEqual()
    {
        var (c, locals, p) = PunForms();
        var t = c.Types;
        void Same(bool expected, BoundType a, BoundType b)
        {
            Assert.Equal(expected, t.SameStructuralPart(a, b));
            Assert.Equal(expected, t.SameStructuralPart(b, a)); // Symmetric (review N1).
        }

        Same(false, locals[("u", "other")], locals[("u", "bytes")]); // raw/u8, raw/usize.
        Same(true, p["x"], p["y"]); // uniq/u8 during a, during e.
        Same(false, p["two"], p["three"]); // Lengths.
        Same(false, p["bare"], p["w"]);
        foreach (var form in p.Values)
        {
            Assert.True(t.SameStructuralPart(form, form)); // Reflexive without a reference test (review N2: the walk discharges it).
        }

        Same(true, AdtDef.FieldType(c.Types, p["b"], 0)!, c.Types.StoredParts(p["b"], out _)[0]!); // AdtDef's view, kept part.
    }

    [Fact]
    public void C189AnOperationStoresNoValueThroughTheseInputs()
    {
        var c = MinimalEmissionTest.Analyze(StatedSource);
        var slice = c.Library.GetSymbol(KimiDeclarationId.RawSlice);
        var initialize = c.Library.GetSymbol(KimiDeclarationId.RawInitialize);
        var keep = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "keep").SymbolOf();
        Assert.Equal([true, false], [TyCtxt.NoStore(slice, 0), TyCtxt.NoStore(slice, 1)]);
        Assert.Equal([false, true], [TyCtxt.NoStore(initialize, 0), TyCtxt.NoStore(initialize, 1)]);
        Assert.Equal([false, false], [TyCtxt.NoStore(keep, 0), TyCtxt.NoStore(keep, 1)]);
    }

    [Fact]
    [Trait("Purpose", "Allocation")]
    public void C189AWarmPunFactsReadAllocatesNothing()
    {
        var (c, locals, p) = PunForms();
        var (t, into) = (c.Types, new List<OwnLayer>(16));
        var forms = locals.Values.Concat(p.Values).ToArray();
        var (h, ha, via, pr) = (p["h"], p["ha"], p["via"], p["pr"]);
        void Read()
        {
            foreach (var a in forms)
            {
                into.Clear();
                _ = t.OwnLayers(PlaceKey.Root(a), [], into);
                foreach (var b in forms)
                {
                    _ = t.SameStructuralPart(a, b);
                }
            }

            into.Clear();
            _ = t.OwnLayers(t.Select(t.Select(t.Select(PlaceKey.Root(h), 0, []), 0, []), 0, []), [], into);
            into.Clear();
            _ = t.OwnLayers(t.Select(t.Select(t.Select(PlaceKey.Root(ha), 0, []), 0, []), 0, []), [], into);
            into.Clear();
            _ = t.OwnLayers(t.Select(t.Select(t.Select(t.Select(PlaceKey.Root(via), 0, []), 0, []), 0, []), 0, []), [], into);
            into.Clear();
            _ = t.OwnLayers(t.Select(t.Select(t.Select(PlaceKey.Root(pr), 0, []), 0, []), 0, []), [], into);
        }

        Read();
        Assert.Equal(0, AllocationMeasurement.Measure(Read));
    }

    private static string Describe(List<OwnLayer> into)
        => string.Join("; ", into.Select(static x => $"{(x.Layer is null ? "-" : Binding.DiagnosticTypeName(x.Layer))} {x.Step} "
            + $"{(x.Past.Type is null ? "-" : Binding.DiagnosticTypeName(x.Past.Type))}"));

    private static (Compilation C, Dictionary<(string Body, string Local), BoundType> Locals, Dictionary<string, BoundType> Parameters) PunForms()
    {
        var c = MinimalEmissionTest.Analyze(StatedSource);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var locals = new Dictionary<(string, string), BoundType>();
        var parameters = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Where(static x => x.Name is "probe" or "pp" or "lead" or "leadO")
            .SelectMany(static x => x.Parameters).ToDictionary(static x => x.InternalName, static x => x.Type.TypeOf()!);
        foreach (var body in c.BuildMir().Bodies)
        {
            if (body.Key.Decl?.Name is "u" or "cl" && body.Key.Decl.Name is var name)
            {
                foreach (var local in body.Locals)
                {
                    if (local.Name is { } named)
                    {
                        locals.TryAdd((name, named), local.Type!);
                    }

                    if (name == "cl" && local.Name is "k" or "m")
                    {
                        parameters.TryAdd(local.Name, local.Type!);
                    }
                }
            }
        }

        return (c, locals, parameters);
    }
}
