// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

// C-189: the Binding facts the Middle's G667b gave A5 (W's keys and designation judge since A4 deleted the pun rule, DECISIONS R7-M217),
// for the Middle's named programs and the design reviews' forms (Q1-Q7). Fail-before: PlaceKey, SameStructure and NoStore do not exist.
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
    // position; a raw layer states no other Origin), Exclusive = a borrow's referent, Unsupported = U2. OwnLayers lists a value's inline
    // parts by value; a path step: the part listed there, by its index, past which the key steps (OwnLayer.Past). Through a raw pointer or
    // a uniq borrow: C189PastALayerTheKeyCarriesTheDereference.
    [Theory]
    [InlineData("u.p", "", "raw/raw/u8 Address raw/u8")] // pOver: p states none.
    [InlineData("u.other", "", "raw/u8 Address u8")]
    [InlineData("x", "", "- Exclusive u8")] // A uniq layer: its referent is Past.
    [InlineData("b", "", "raw/u8 Own u8")] // b.pair.0: the `self` layer through no dereference (5.7 Writing a Field).
    [InlineData("n", "", "raw/u8 Own u8")] // n.inner.pair.0 (review K3): one instance deeper, still Own.
    [InlineData("pl", "", "raw/u8 Address u8")] // An unstated layer.
    [InlineData("gg", "0 0", "raw/u8 Own u8")] // (**gg).pair.0: past two dereferenced pointers.
    [InlineData("sb", "0", "raw/u8 Own u8")] // Through a ref borrow: as through a uniq one.
    [InlineData("via", "0", "raw/u8 Own u8")] // (*via.p).pair.0: past via.p's own `self` layer.
    [InlineData("cell", "", "raw/i32 Own i32")] // A Case payload's `self` layer.
    [InlineData("arr", "", "raw/u8 Own u8")] // An Array element: an own step keeps no dereference.
    [InlineData("ha", "0", "raw/u8 Own u8")] // (*ha)[i].pair.0.
    [InlineData("pr", "0", "raw/u8 Own u8")] // Review Q1: a pair admitting ref or uniq: through its dereference.
    [InlineData("pd", "0", "raw/u8 Own u8")] // Review Q1: a pair admitting ref: the same.
    [InlineData("po", "1", "raw/u8 Unsupported u8")] // Review Q2: a pair admitting owner: U2 (PathOrigin's), no stated Origin.
    [InlineData("rr", "0 0", "raw/u8 Own u8")] // Review Q5: the last dereferenced pointer is the unstated raw one.
    [InlineData("hr", "0 0", "raw/u8 Own u8")] // Review Q5: the last is the ref.
    [InlineData("he", "0", "raw/u8 Own u8")] // Review Q6: an enum payload behind an unstated raw layer.
    [InlineData("hc", "0", "raw/i32 Own i32")]
    [InlineData("hy", "", "raw/u8 Address u8")]
    [InlineData("m", "", "raw/u8 Own u8")] // Review Q4: a captured Packet's `self` layer, by value.
    public void C189TheStatedLayerFollowsThePlacesPath(string root, string path, string expected)
    {
        var (c, locals, p) = PunForms();
        var key = PlaceKey.Root(root.Contains('.') ? locals[(root.Split('.')[0], root.Split('.')[1])] : p[root]);
        var into = new List<OwnLayer>();
        foreach (var step in path.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            into.Clear();
            Assert.True(c.Types.OwnLayers(key, [], into));
            key = into[int.Parse(step)].Past;
        }

        into.Clear();
        Assert.True(c.Types.OwnLayers(key, [], into));
        Assert.Equal(expected, Describe(into));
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

        // SPEC 4.9.6 (DECISIONS R7-M165): a 4.9 operation stores nothing through an input but its receiver, and a construction
        // through none.
        var append = c.Library.GetSymbol(KimiDeclarationId.ArrayAppend);
        var repeating = c.Library.GetSymbol(KimiDeclarationId.ArrayRepeating);
        Assert.Equal([false, true], [TyCtxt.NoStore(append, 0), TyCtxt.NoStore(append, 1)]);
        Assert.Equal([true, true], [TyCtxt.NoStore(repeating, 0), TyCtxt.NoStore(repeating, 1)]);
    }

    [Fact]
    [Trait("Purpose", "Allocation")]
    public void C189AWarmPunFactsReadAllocatesNothing()
    {
        var (c, locals, p) = PunForms();
        var (t, into) = (c.Types, new List<OwnLayer>(16));
        var forms = locals.Values.Concat(p.Values).ToArray();
        var (h, ha, via, pr) = (p["h"], p["ha"], p["via"], p["pr"]);
        void Past(BoundType root)
        {
            into.Clear();
            _ = t.OwnLayers(PlaceKey.Root(root), [], into);
            var past = into[0].Past;
            into.Clear();
            _ = t.OwnLayers(past, [], into);
        }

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

            Past(h);
            Past(ha);
            Past(via);
            Past(pr);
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
