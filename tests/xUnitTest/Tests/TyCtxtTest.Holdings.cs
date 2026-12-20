// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Compiler.Mir;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

// The storage a value of a Type holds (TyCtxt.Holdings, contract in Binding.Holdings.cs; G416): one row per form, dev's answer in each entry.
public sealed partial class TyCtxtTest
{
    private const string HoldingsSource =
        "open struct Base\n    internal let b: i32\n" +
        "struct Plain: Base\n    internal let pair: (i32, bool)\n    internal let bare: raw/u8\n    internal let deep: Array<raw/u8>\n" +
        "enum Cell\n    Some(i32, raw/u8)\n    None\n" +
        "struct Empty<T>\n" +
        "struct Generic<T>\n    internal let item: T\n" +
        "struct SelfOnly<T>\n    internal let data: raw/i64 during self\n    internal let item: T\n" +
        "struct SelfOrigin {s}\n    internal let data: raw/i64 during self\n    internal let loan: Loan<uniq/i32 during s>\n" +
        "struct RefSlot {s}\n    internal let loan: Loan<ref/i32 during s>\n    internal let at: raw/i32\n" +
        "struct UniqSlot {s}\n    internal let loan: Loan<uniq/i64 during s>\n    internal let at: raw/i64\n" +
        "func probe<T, P>(i: i32, unit: (), tuple: (i32, bool), two: [2 of i32], one: [1 of i32], zero: [0 of i32], plain: Plain, cell: Cell, empty: Empty<bool>,\n" +
        "    generic: Generic<bool>, ref: ref/Plain, uniq: uniq/Plain, slice: Slice<i32>, uniqSlice: UniqSlice<i32>, obj: obj/Plain, rc: rc/Plain,\n" +
        "    arc: arc/Plain, array: Array<i32>, dictionary: Dictionary<i32, i32>, text: string, bare: raw/u8,\n" +
        "    parameter: T, projection: P.(Iterator).Item, function: (i32) -> i32, heap: Text.HeapBuffer, start: Start, selfOnly: SelfOnly<bool>, x: uniq/i32,\n" +
        "    selfOrigin: SelfOrigin during x, refSlot: RefSlot during x, uniqSlot: UniqSlot during x) -> ()\n    P is Iterator\n    return ()\n" +
        "func pairs<a/A, b/B, c/C>(all: a/A, some: b/B, rawOnly: c/C) -> ()\n    b is owner or uniq\n    c is raw\n    return ()\n" +
        "public func main() => ()\n";

    // SPEC 3.3.4 (G416, fact.md rows 1-21): each form's entries, by a parameter of `probe` or a stored part: rows 1 (none), 2, 3 with 3b,
    // 5-8, 9, 11, 14, 17, 18 and 20; `Written` and `Holder` read on through a stored part. A constant length 0 holds no element (G810).
    [Theory]
    [InlineData("i", "")]
    [InlineData("unit", "")]
    [InlineData("tuple", "i32 Inline Its; bool Inline Its")]
    [InlineData("two", "i32 Inline Its Repeated")]
    [InlineData("one", "i32 Inline Its")]
    [InlineData("zero", "i32 Inline Its Repeated, Empty")]
    [InlineData("plain", "Base Inline Its; (i32, bool) Inline Its written holder; raw/u8 Inline Its written holder; Array<raw/u8> Inline Its written holder")]
    [InlineData("cell", "i32 Inline Its written holder; raw/u8 Inline Its written holder")]
    [InlineData("empty", "bool Loan Its")]
    [InlineData("generic", "bool Loan Its; bool Inline Its written holder")]
    [InlineData("ref", "Plain Shared Its")]
    [InlineData("uniq", "Plain Exclusive Its")]
    [InlineData("slice", "i32 Shared Its Repeated")]
    [InlineData("uniqSlice", "i32 Exclusive Its Repeated")]
    [InlineData("obj", "Plain Own Its")]
    [InlineData("rc", "Plain Own Its ReadOnly")]
    [InlineData("arc", "Plain Own Its ReadOnly")]
    [InlineData("array", "i32 Own Its Repeated")]
    [InlineData("dictionary", "(i32, i32) Own Its Repeated")]
    [InlineData("text", "u8 Own Its Repeated")]
    [InlineData("bare", "u8 Address Its Raw")]
    [InlineData("parameter", "T Abstract Premised")]
    [InlineData("projection", "P.Item Abstract Premised")]
    [InlineData("function", "- Erased Nothing")]
    [InlineData("heap", "raw/u8 Inline Its written holder; isize Inline Its written holder; isize Inline Its written holder; isize Inline Its written holder")]
    [InlineData("start", "")]
    public void EachFormHoldsItsRowsEntries(string parameter, string entries)
    {
        var (c, p) = HoldingsLayers();
        Assert.Equal(entries, Shown(Entries(c, p[parameter], null, null)));
    }

    // PLAN G147 D-940: Holdings is total over the Types Binding forms, so a Type with no row breaks Binding's formation contract and throws,
    // never an entry. One row per throw site, each by the only Type of its form, which no value has: a library declaration's own unapplied
    // Type (a collection kind with no component), a `Semantics` layer whose Semantics is a parameter, and a group's Type (an environment).
    [Theory]
    [InlineData("declaration")]
    [InlineData("layer")]
    [InlineData("group")]
    public void ATypeWithNoRowIsABrokenFormationContract(string form)
    {
        var c = MinimalEmissionTest.Analyze("public func main() => ()\n");
        var group = c.Library.BoolFormatMembers!.SymbolOf(c)!;
        Assert.Equal(BindingSymbolKind.Container, group.Kind); // SPEC 9.2: a group is a Container, so no Type position admits it.
        var type = form switch
        {
            "declaration" => c.Library.GetSymbol(KimiDeclarationId.Array)!.Type!,
            "layer" => c.Types.Intern(BoundTypeKind.Semantics, null, SemanticsKind.Parameter, [BoundType.I32]),
            _ => c.Types.Intern(BoundTypeKind.Nominal, group, SemanticsKind.Owner, []),
        };
        Assert.Contains("InternalInvariant", Assert.Throws<InvalidOperationException>(() => c.Types.Holdings(type, null, null, [], [])).Message, StringComparison.Ordinal);
    }

    // SPEC 5.7, 5.2.1 condition 3, 8.1.1, 15.6.4: a raw layer's entries through its stored part, by its step (StepOf; rows 12, 13 with
    // and without an Origin argument, 14 and 15); a layer stating no Origin is row 11 at any depth, whoever wrote it (raw-c C1d: no
    // declaration's mark, N7).
    [Fact]
    public void ARawLayerHoldsByItsStoredStep()
    {
        var (c, p) = HoldingsLayers();
        Assert.Equal("u8 Address Its Raw", ShownAt(c, p["plain"], 1, []));
        var deep = c.Types.StoredParts(p["plain"], out _)[2]!;
        Assert.Equal("u8 Address Its Raw", Shown(Entries(c, deep.Components[0], null, null)));
        Assert.Equal("u8 Address Its Raw", ShownAt(c, p["cell"], 0, [1]));
        Assert.Equal("i64 Own Its Raw; bool Own Its Raw", ShownAt(c, p["selfOnly"], 0, []));
        Assert.Equal("i64 Own Its Raw; - Own AnyOf Raw, ExclusiveOrigin holder", ShownAt(c, p["selfOrigin"], 0, []));
        Assert.Equal("i32 Address Its Raw", ShownAt(c, p["refSlot"], 1, []));
        Assert.Equal("i64 Address Its Raw", ShownAt(c, p["uniqSlot"], 1, []));
    }

    // SPEC 15.3.5 (PLAN G2594): a library Loan's argument is a Type argument that also stands for storage whose Places no Type shows;
    // any other nominal's argument is a dependency alone (rows "empty", "generic").
    [Fact]
    public void ALoansArgumentStandsForStorageOfNoShownType()
    {
        var (c, p) = HoldingsLayers();
        Assert.Equal("ref/i32 Loan Owned holder", ShownAt(c, p["refSlot"], 0, []));
        Assert.Equal("uniq/i64 Loan Owned holder", ShownAt(c, p["uniqSlot"], 0, []));
    }

    // DECISIONS BU-58 (rows moved from TyCtxtTest's two WrittenAt tests, which raw-c C1c deleted with WrittenAt): a stored part's entries
    // carry the Type its declaration writes there (Hold.Written): a struct Field's root, a Case payload's component at its first position,
    // a Tuple's component and a fixed array's element below them, a raw-free written Tuple included; down a closed projection's written
    // DAG (TypeDagScalingTest's projection chain) to its leaf, the kept part's own nodes, where the leaf states `static` (as written).
    [Fact]
    public void AStoredPartsEntriesCarryTheTypeItsDeclarationWrites()
    {
        var (types, p) = StoredLayers();
        (BoundType Instance, int Part, int[] Positions)[] rows =
            [(p[3], 0, []), (p[4], 0, [0]), (p[5], 0, []), (p[5], 0, [0]), (p[5], 1, []), (p[5], 1, [1]), (p[11], 0, []), (p[12], 0, [])];
        Assert.Equal(
            ["raw/u8 during Holder", "raw/u8 during Holder", "(raw/u8, isize)", "raw/u8 during Holder", "[2 of raw/u8]", "raw/u8 during Holder", "(T, i32)", "[2 of T]"],
            rows.Select(x => Shown(HeldWritten(types, x.Instance, x.Part, x.Positions))));
        var c = MirBuildTest.Compile(TypeDagScalingTest.ProjectionChain("(ref/i32 during static, i32)", 8));
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var holder = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "pv").Parameters[1].Type.TypeOf()!;
        var kept = c.Types.StoredParts(holder, out _)[1]!;
        var path = new int[8];
        for (var k = 0; k <= 8; k++)
        {
            Assert.Same(kept, HeldWritten(c.Types, holder, 1, path.AsSpan(0, k)));
            kept = k < 8 ? kept.Components[0] : kept;
        }
    }

    // SPEC 8.1.1: a pair layer holds one entry per admitted case, by the view table (rows 5-8), its raw case unstepped until U3b (row 16); an
    // unconstrained binder admits all of them.
    [Fact]
    public void APairLayerHoldsOneEntryPerAdmittedCase()
    {
        var c = MinimalEmissionTest.Analyze(HoldingsSource);
        var pairs = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "pairs");
        var all = pairs.Parameters.Select(static x => x.Type.TypeOf()!).ToArray();
        Assert.Equal(
            "A Inline Its; A Shared Its; A Exclusive Its; A Own Its; A Own Its ReadOnly; A Own Its ReadOnly; A Shared Its; A Exclusive Its; A Exclusive Its Raw",
            Shown(Entries(c, all[0], null, null)));
        Assert.Equal("B Inline Its; B Exclusive Its", Shown(Entries(c, all[1], null, null)));
        Assert.Equal("C Exclusive Its Raw", Shown(Entries(c, all[2], null, null)));
    }

    // SPEC 23.1.2 (DECISIONS BU-36): a Field Binding did not bind holds any value, a dependent of the reported error; a null Type too.
    [Fact]
    public void APartBindingDidNotBindHoldsAny()
    {
        var c = MinimalEmissionTest.Analyze("struct S\n    internal let bad: Missing\n    internal let good: i32\nfunc probe(s: S) -> ()\npublic func main() => ()\n");
        Assert.False(c.Binding.Result.IsComplete);
        var s = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "probe").Parameters[0].Type.TypeOf()!;
        Assert.Equal("- Inline Any holder; i32 Inline Its written holder", Shown(Entries(c, s, null, null)));
        Assert.Equal("- Inline Any", Shown(Entries(c, null, null, null)));
    }

    // A Closure's environment bindings as its body sees them; a captured raw layer is row 11, as any raw layer stating no Origin.
    [Fact]
    public void AClosuresBindingsAreItsParts()
    {
        var c = MinimalEmissionTest.Analyze(
            "func probe() -> ()\n    let n: raw/u8 = null\n    let k = func [n] () => n\n    _ = k()\npublic func main() => ()\n");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var closure = LocalTypes(c).First(static x => x is { Kind: BoundTypeKind.Closure })!;
        Assert.Equal("raw/u8 Inline Its", Shown(Entries(c, closure, null, null)));
        Assert.Equal("u8 Address Its Raw", Shown(Entries(c, closure.Components[0], null, null)));
    }

    // A projection's Contract, which rule A's hold walk meets through the projection's components (row 3b's rule): its Type arguments.
    [Fact]
    public void AContractHoldsItsTypeArgumentsAsLoans()
    {
        var c = MinimalEmissionTest.Analyze("func probe<S>(x: S.(Indexable<isize>).Element) -> ()\n    S is Indexable<isize>\n    return ()\npublic func main() => ()\n");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var projection = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "probe").Parameters[0].Type.TypeOf()!;
        Assert.Equal("isize Loan Its", Shown(Entries(c, projection.Components[1], null, null)));
    }

    // A growing Type is at Binding's Limit from its first level: the accessor publishes its entries, for a reader with a bound of its own
    // (A5), and storage preparation answers Limit.
    [Fact]
    public void AStorageLimitStillPublishesItsEntries()
    {
        var c = MinimalEmissionTest.Analyze("struct N<X>\n    public var next: raw/N<(X, X)>\nfunc probe(n: N<i32>) -> ()\n    return ()\npublic func main() => ()\n");
        var n = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "probe").Parameters[0].Type.TypeOf()!;
        var into = new List<Hold>();
        c.Types.Holdings(n, null, null, [], into);
        Assert.Equal("i32 Loan Its; raw/N<(i32, i32)> Inline Its written holder", Shown(into));
        Assert.Equal(Binding.StorageOutcome.Limit, c.Binding.PrepareTypeStorage(n));
    }

    // Q2's condition 2 over the corpus: at every raw layer an instance of the library and the milestones stores, the accessor's step is the
    // path query's (a Tuple's and a fixed array's inline positions included), `Any` exactly where a declaration wrote it, every struct's or
    // enum's stored parts are its entries in order, and no reachable form lacks a row.
    [Theory]
    [MemberData(nameof(HirColumnsTest.Corpus), MemberType = typeof(HirColumnsTest))]
    public void EveryStoredPartsEntryIsThePathQuerysAnswer(string name)
    {
        var (c, _) = SemanticSnapshotTest.Bind(name);
        var (types, into, seen, layers, pending) = (c.Types, new List<Hold>(), new HashSet<BoundType>(), 0, new Stack<BoundType>());
        foreach (var local in LocalTypes(c))
        {
            pending.Push(local!);
        }

        while (pending.TryPop(out var type))
        {
            if (type is null || !seen.Add(type))
            {
                continue;
            }

            into.Clear();
            types.Holdings(type, null, null, [], into);
            foreach (var entry in into)
            {
                pending.Push(entry.Part!);
            }

            var parts = types.StoredParts(type, out _);
            for (var i = 0; type.Symbol?.LibraryDeclaration != KimiDeclarationId.UniqSlice && i < parts.Length; i++)
            {
                var enumCase = AdtDef.IsEnum(type);
                for (var j = 0; parts[i] is { } part && j < (enumCase ? part.Components.Count : 1); j++)
                {
                    layers += StoredLayers(types, type, i, enumCase ? part.Components[j] : part, enumCase ? [j] : [], into);
                }
            }
        }

        Assert.True(layers > 0, name);
    }

    // SPEC 3.3.4's contract: a warm call allocates nothing, a Dictionary's interned entry included.
    [Fact]
    [Trait("Purpose", "Allocation")]
    public void AWarmHoldingsReadAllocatesNothing()
    {
        var (c, p) = HoldingsLayers();
        var (types, into, forms) = (c.Types, new List<Hold>(16), p.Values.ToArray());
        var dictionary = p["dictionary"];
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            foreach (var form in forms)
            {
                into.Clear();
                types.Holdings(form, null, null, [], into);
            }

            into.Clear();
            types.Holdings(dictionary, null, null, [], into);
        }));
    }

    // PLAN G1854 (DECISIONS BU-309): a Holdings read publishes entries alone, so a read of a growing instance interns no Type past its
    // own level; the storage verdict, a walk of up to 256 Types, is asked only by a reader that stops at Binding's Limit.
    [Fact]
    [Trait("Purpose", "Allocation")]
    public void AHoldingsReadOfAGrowingTypeInternsNothingPastItsLevel()
    {
        var c = CompilationTestHelper.Parse("struct N<X>\n    public var next: raw/N<(X, X)>\nfunc probe(n: N<i32>) -> ()\n    return ()\npublic func main() => ()\n");
        Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
        var n = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "probe").Parameters[0].Type.TypeOf()!;
        _ = c.Types.StoredParts(n, out _); // Its level: the instance and its parts (Binding.Instance, no storage walk).
        var count = c.Types.TypeCount;
        c.Types.Holdings(n, null, null, [], []);
        Assert.Equal(count, c.Types.TypeCount);
    }

    // The Type an instance's declaration writes at a part and inline positions as Holdings publishes it (Hold.Written): the instance's
    // entry for the stored part (an enum Case's payload component at the first position), then per position its inline entry's.
    internal static BoundType? HeldWritten(TyCtxt types, BoundType instance, int part, ReadOnlySpan<int> positions)
    {
        var entries = new List<Hold>();
        var parts = types.StoredParts(instance, out _);
        var enumCase = AdtDef.IsEnum(instance);
        types.Holdings(instance, null, null, [], entries);
        var at = enumCase ? positions[0] : part;
        for (var i = 0; enumCase && i < part; i++)
        {
            at += parts[i]?.Components.Count ?? 0;
        }

        var stored = entries.FindAll(static x => x.Holder is not null)[at];
        var (layer, written) = (stored.Part, stored.Written);
        foreach (var position in positions[(enumCase ? 1 : 0)..])
        {
            entries.Clear();
            types.Holdings(layer, written, instance, [], entries);
            var inline = entries[layer!.Kind == BoundTypeKind.FixedArray ? 0 : position];
            (layer, written) = (inline.Part, inline.Written);
        }

        return written;
    }

    // The Types of every MIR local of a compilation, the library's bodies' included (the library check's root range, PLAN G951 U2-T).
    private static List<BoundType?> LocalTypes(Compilation c)
    {
        var locals = new List<BoundType?>();
        foreach (var body in new MirBuilder(c).Build(SyntaxTable.LibraryModule + 1).Bodies)
        {
            foreach (var local in body.Locals)
            {
                locals.Add(local.Type);
            }
        }

        return locals;
    }

    // A stored part's raw layers at inline positions: each one's entries, a raw layer's entry never Any; the number of layers.
    private static int StoredLayers(TyCtxt types, BoundType instance, int part, BoundType type, int[] positions, List<Hold> into)
    {
        if (type.Semantics == SemanticsKind.Raw)
        {
            var written = HeldWritten(types, instance, part, positions);
            into.Clear();
            types.Holdings(type, written, instance, [], into);
            Assert.NotEqual(HoldContent.Any, into[0].Holds);
            return 1;
        }

        var layers = 0;
        for (var i = 0; type.Kind is BoundTypeKind.Tuple or BoundTypeKind.FixedArray && i < type.Components.Count; i++)
        {
            layers += StoredLayers(types, instance, part, type.Components[i], [.. positions, i], into);
        }

        return layers;
    }

    // The compilation of HoldingsSource and its `probe`'s parameter Types by name.
    private static (Compilation C, Dictionary<string, BoundType> Parameters) HoldingsLayers()
    {
        var c = MinimalEmissionTest.Analyze(HoldingsSource);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var probe = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "probe");
        return (c, probe.Parameters.ToDictionary(static x => x.InternalName, static x => x.Type.TypeOf()!));
    }

    private static List<Hold> Entries(Compilation c, BoundType? type, BoundType? written, BoundType? holder)
    {
        var into = new List<Hold>();
        c.Types.Holdings(type, written, holder, [], into);
        return into;
    }

    // The entries of the raw layer an instance stores at a part and inline positions, read with its declaration's key.
    private static string ShownAt(Compilation c, BoundType instance, int part, int[] positions)
    {
        return Shown(Entries(c, KeptLayer(c.Types, instance, part, positions), HeldWritten(c.Types, instance, part, positions), instance));
    }

    private static string Shown(List<Hold> entries) => string.Join("; ", entries.Select(static x =>
        $"{(x.Part is null ? "-" : Binding.DiagnosticTypeName(x.Part))} {x.Step} {x.Holds}" + (x.Flags == HoldFlags.None ? string.Empty : $" {x.Flags}") +
        (x.Written is null ? string.Empty : " written") + (x.Holder is null ? string.Empty : " holder")));
}
