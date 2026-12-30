// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

// C-189: Binding facts over stated layers: normalized Type identity with Origins equal and an operation's no-store inputs, for the
// Middle's named programs and the design reviews' forms (Q1-Q7).
public sealed partial class TyCtxtTest
{
    // pOver (I): the pun target's own layers with their step and pointee (a raw layer states no Origin but the owning mark, S1-h44).
    private const string StatedSource =
        "func s() -> raw/u8\n    return Raw.allocate<u8>(8)\n" +
        "func keep(slot: raw/(raw/u8), value: raw/u8) => ()\n" +
        "func u()\n    var kk: u8 = 1\n    let r = kk@uniq\n    var spare: raw/u8 = r@follow@raw\n    var other: raw/u8 = null\n" +
        "    var p: raw/(raw/u8) = other@raw\n    let bytes = p@raw@raw/usize\n    unsafe => *bytes = s()@usize\n    keep(p, spare)\n    kk = 2\n" +
        "struct Packet\n    internal var data: raw{own}/u8\n    public init() => self.data = null\n" +
        "struct Wrap<T>\n    public var value: T\n" +
        "struct Nest\n    internal var inner: Packet\n" +
        "struct Plain\n    public var p: raw/u8\n" +
        "struct Via\n    internal var p: raw{own}/Packet\n" +
        "enum Cell\n    Some(raw{own}/i32)\n    None\n" +
        "enum Ev\n    A(Packet)\n    B\n" +
        "contract HasItem\n    associate Item\n" +
        "struct Src\n    Self is HasItem\n    associate HasItem.Item is raw/u8\n" +
        "struct HA<S>\n    S is HasItem\n    var x: S.Item\n" +
        "func pp<b/B, c/C, d/D>(pr: b/Packet, po: c/Packet, pd: d/Packet) -> ()\n    b is ref or uniq\n    c is owner or uniq\n    d is ref\n    return ()\n" +
        "func cl(y: uniq{origin e}/u8, p: raw/u8)\n    var b = Packet.init()\n    let k = func [p] () => p\n    _ = k()\n" +
        "    let m = func [b@move] () => ()\n    m()\n" +
        "func probe(b: Packet, x: uniq{origin a}/u8, y: uniq{origin e}/u8, bare: (raw/u8, i32),\n" +
        "    two: [2 of u8], three: [3 of u8], w: (u8, raw/(raw/u8)), n: Nest,\n" +
        "    h: raw/Packet, gg: raw/(raw/Packet),\n" +
        "    rb: uniq{a}/Packet, sb: ref{a}/Packet, pl: Plain, via: Via, cell: Cell, arr: Array<Packet>,\n" +
        "    ha: raw/Array<Packet>, fb: (raw/u8) -> (), wb: Wrap<raw/u8>,\n" +
        "    tb: [2 of raw/u8], rr: ref/(raw/Packet), hr: raw/ref{a}/Packet, he: raw/Ev,\n" +
        "    hc: raw/Cell, hy: HA<Src>) -> ()\n    return ()\n" +
        "#Layout(\"C\")\nstruct CNode\n    public var tag: u32\n    public var next: raw/u8\n" +
        "#Layout(\"C\")\nstruct CArr\n    public var items: [2 of CNode]\n    public var n: u32\n" +
        "struct KNode\n    public var tag: u32\n    public var next: raw/u8\n" +
        "func lead<length N>(la: [2 of u16], lz: [0 of u16], ln: [N of u16], lnn: [2 of [N of raw/u8]], lc: CNode, lca: CArr,\n" +
        "    lk: KNode, lr: raw/CNode) -> ()\n    return ()\n" +
        "struct OBox\n    public var v: u64\n" +
        "#Layout(\"C\")\nstruct CLink {origin a}\n    public var link: Option<ref{a}/u32>\n    public var next: raw/u8\n" +
        "func leadO<T>(oR: Option<ref{origin a}/u8>, oU: Option<uniq{a}/u8>, oO: Option<obj/OBox>, oRc: Option<rc/OBox>,\n" +
        "    oA: Option<arc/OBox>, oOr: Option<objref{a}/OBox>, oOu: Option<objuniq{a}/OBox>, oRaw: Option<raw/u8>,\n" +
        "    oOpt: Option<Option<ref{a}/u8>>, oTup: Option<(ref{a}/u8, i32)>, oI: Option<i32>, oT: Option<T>, cl: CLink) -> ()\n    return ()\n" +
        "public func main() => ()\n";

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
        Same(true, p["x"], p["y"]); // uniq{a}/u8, uniq{e}/u8.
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
        var t = c.Types;
        var forms = locals.Values.Concat(p.Values).ToArray();
        void Read()
        {
            foreach (var a in forms)
            {
                foreach (var b in forms)
                {
                    _ = t.SameStructuralPart(a, b);
                }
            }
        }

        Read();
        Assert.Equal(0, AllocationMeasurement.Measure(Read));
    }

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
