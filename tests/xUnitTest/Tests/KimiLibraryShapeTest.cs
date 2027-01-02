// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Backend;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

/// <summary>The shapes of the embedded Kimi library that the compiler and the static <c>.ll.in</c> runtime rely on (SPEC 22.1).
/// A shape is the declaration's source header with its direct member lines; Binding gives the same text the same meaning.</summary>
public partial class KimiLibraryShapeTest
{
    // Read-only: no test changes the library or its Binding. The library of a compilation without a target is windows-x64's selection
    // (the Tatara plan's F1 (a)); each row's library is selected under its own Conditions (B7b6: no Kimi.Windows
    // where `windows` does not hold, Time over the platform layer's clock), bound once on its first read (LibraryOf).
    private static readonly Lazy<Compilation> Library = new(() => BoundLibrary(null));
    private static readonly Dictionary<string, Lazy<Compilation>> Libraries = TargetProfile.Rows.Select(static x => x.Target).Prepend(string.Empty)
        .ToDictionary(static x => x, static x => x.Length == 0 ? Library : new Lazy<Compilation>(() => BoundLibrary(x)));

    // PLAN G776-b (the owner's O-194 (a): a built-in conformance adds no member): the receiver groups no witness-table row names, the
    // fixed array's member group (SPEC 22.1).
    private static readonly WitnessMembers[] ReceiverOnlyGroups = [WitnessMembers.FixedArray];

    // R8-S1 C1: what a witness group declares for each Contract it serves: the Contract's own requirement by name, with the group's `self`.
    private static readonly (WitnessMembers Group, KimiDeclarationId Contract, string Header)[] WitnessRequirements =
    [
        (WitnessMembers.FixedArrayEntries, KimiDeclarationId.Iterable,
            "public func iterate<E, length N>(self: ref/[N of E]) -> ArrayIterator<E>{self}"),
        (WitnessMembers.FixedArrayEntries, KimiDeclarationId.UniqIterable,
            "public func iterateUniq<E, length N>(self: uniq/[N of E]) -> ArrayUniqIterator<E>{self}"),
        (WitnessMembers.FixedArrayEntries, KimiDeclarationId.IntoIterable,
            "public func intoIterator<E, length N>(self: [N of E]) -> FixedArrayOwningIterator<E, [N of E]>"),
        (WitnessMembers.FixedArrayEntries, KimiDeclarationId.Indexable,
            "public func index<E, length N>(self: ref/[N of E], key: ref/isize) -> ref{self}/E"),
        (WitnessMembers.FixedArrayEntries, KimiDeclarationId.UniqIndexable,
            "public func indexUniq<E, length N>(self: uniq/[N of E], key: ref/isize) -> uniq{self}/E"),
        (WitnessMembers.IntegerPosition, KimiDeclarationId.Position, "public func tryResolve<I is PrimitiveInteger>(self: I, length: isize) -> Option<isize>"),
        (WitnessMembers.String, KimiDeclarationId.Equatable, "func equals(self: ref/string, other: ref/string) -> bool"),
        (WitnessMembers.String, KimiDeclarationId.Comparable, "func compare(self: ref/string, other: ref/string) -> i32"),
        (WitnessMembers.BoolFormat, KimiDeclarationId.Utf8Format, "func format(self: ref/bool, writer: uniq/Utf8Writer) -> Result<(), BufferFull>"),
        (WitnessMembers.CharFormat, KimiDeclarationId.Utf8Format, "func format(self: ref/char, writer: uniq/Utf8Writer) -> Result<(), BufferFull>"),
        (WitnessMembers.UnitFormat, KimiDeclarationId.Utf8Format, "func format(self: ref/(), writer: uniq/Utf8Writer) -> Result<(), BufferFull>"),
        (WitnessMembers.Utf8SliceFormat, KimiDeclarationId.Utf8Format,
            "func format(self: ref/Text.Utf8Slice, writer: uniq/Utf8Writer) -> Result<(), BufferFull>"),
        (WitnessMembers.F32Format, KimiDeclarationId.Utf8Format, "func format(self: ref/f32, writer: uniq/Utf8Writer) -> Result<(), BufferFull>"),
        (WitnessMembers.F64Format, KimiDeclarationId.Utf8Format, "func format(self: ref/f64, writer: uniq/Utf8Writer) -> Result<(), BufferFull>"),
        (WitnessMembers.String, KimiDeclarationId.Utf8Format, "func format(self: ref/string, writer: uniq/Utf8Writer) -> Result<(), BufferFull>"),
        (WitnessMembers.WrappingFormat, KimiDeclarationId.Utf8Format, "func format<I is PrimitiveInteger>(self: ref/Wrapping<I>, writer: uniq/Utf8Writer) -> Result<(), BufferFull>"),
        (WitnessMembers.IntegerFormat, KimiDeclarationId.Utf8Format, "func format<I is PrimitiveInteger>(self: ref/I, writer: uniq/Utf8Writer) -> Result<(), BufferFull>"),
    ];

    // Code generation and the runtime call these bodiless functions by position: parameter order,
    // Types, overload position and constraints. Those with a lang item by it, the others by their library path (UnnamedCompilerFunctionShapes).
    private static readonly (KimiDeclarationId Id, string Shape)[] CompilerFunctionShapes =
    [
        (KimiDeclarationId.TestTempDirectory, "public func tempDirectory() -> string"),
        (KimiDeclarationId.MakeObj, "internal func makeObj<T is ObjectPayload>(value: T) -> obj/T"),
        (KimiDeclarationId.MakeRc, "internal func makeRc<T is ObjectPayload>(value: T) -> rc/T"),
        (KimiDeclarationId.MakeArc, "internal func makeArc<T is ObjectPayload>(value: T) -> arc/T"),
        (KimiDeclarationId.Clone, "internal func clone<s/T>(value: ref/(s/T)) -> s/T\ns is rc or arc"),
        (KimiDeclarationId.ArrayWithCapacity, "public init(! capacity: isize)"),
        (KimiDeclarationId.ArrayRepeating, "public init(! repeating: T, count: isize)\nT is Copy"),
        (KimiDeclarationId.StorageTransferBytes, "internal unsafe func transferBytes(destination: raw/u8, source: raw/u8, count: isize)"),
        (KimiDeclarationId.RawRelease, "public unsafe func release<T>(storage: raw/T)"),
        (KimiDeclarationId.RawInitialize, "public unsafe func initialize<T>(storage: raw/T, value: T)"),
        (KimiDeclarationId.RawSlice, "public unsafe func slice<T> {origin s} (storage: raw/T, length: isize) -> Slice<T>{s}"),
        (KimiDeclarationId.ViewStart, "internal unsafe func viewStart<P, R is PositionRange>(storage: P, start: isize) -> P"), // The builder's Form (L2).
        (KimiDeclarationId.RawReadVolatile, "public unsafe func readVolatile<T is PrimitiveInteger>(storage: raw/T) -> T"),
    ];

    // The rows whose library holds a Condition (SPEC 19.2.1): `windows` does not hold (linux-x64's and none-x64's), `os == "none"`.
    private static readonly string[] NotWindows = [TargetProfile.Linux.Target, TargetProfile.None.Target];
    private static readonly string[] OsNone = [TargetProfile.None.Target];

    // The Instruction members that take a raw parameter (IMPL 21.6), each of which only reads through it or accesses nothing there
    // (invalidatePage's): KimiLibraryCatalog.NoStore's family clause holds while the family has no other.
    private static readonly string[] ReadOnlyInstructions = ["lidt", "lgdt", "invlpg"];

    // The bodiless compiler functions without a lang item (R8-G1 G1-6: no C# reader names them), by their library path, each with the
    // rows whose library declares it under its Conditions (null: every row's, read in the library without a target; the Tatara plan's
    // B7b6: Time.monotonicNanoseconds where `windows` does not hold; OSF1a and OSF1b: Kimi.X86's pause, readTimestamp and cpuid on every
    // x86-64 row, its other members where `os == "none"`).
    private static readonly (string Path, string Shape, string[]? Targets)[] UnnamedCompilerFunctionShapes =
    [
        ("Console.writeStdout", "internal unsafe func writeStdout(data: raw/u8, length: isize)", null),
        ("Storage.missingDictionaryKey", "internal func missingDictionaryKey() -> Never", null),
        ("Storage.countOverflow", "internal func countOverflow() -> Never", null),
        ("Storage.allocationSizeExceeded", "internal func allocationSizeExceeded() -> Never", null),
        ("Storage.clockFailure", "internal func clockFailure() -> Never", null),
        ("Storage.formattingFailed", "internal func formattingFailed() -> Never", null),
        ("Storage.tryAllocateBytes", "internal func tryAllocateBytes(bytes: isize) -> raw/u8", null),
        ("Storage.stride", "internal func stride<T>() -> isize", null),
        ("Storage.destroyValues", "internal unsafe func destroyValues<T>(storage: raw/u8, count: isize)", null),
        ("Storage.erasedReserve", "internal func erasedReserve(writer: uniq/Utf8Writer, minimum: isize) -> Result<WriteWindow{writer.target}, BufferFull>", null),
        ("Storage.reserveDispatch", "internal func reserveDispatch<W is BufferWriter>() -> raw/u8", null),
        ("Storage.formatFloat", "internal func formatFloat(bits: u64 ! narrow: bool, destination: uniq/[24 of u8]) -> isize", null),
        ("Storage.formatInteger128", "internal func formatInteger128(value: u128 ! destination: uniq/[40 of u8]) -> isize", null),
        ("Raw.allocate", "public func allocate<T>(count: isize) -> raw/T", null),
        ("Raw.writeVolatile", "public unsafe func writeVolatile<T is PrimitiveInteger>(storage: raw/T, value: T)", null),
        ("Storage.argumentOutOfRange", "internal func argumentOutOfRange() -> Never", null),
        ("Storage.indexBounds", "internal func indexBounds() -> Never", null),
        ("Time.monotonicNanoseconds", "func monotonicNanoseconds() -> i64", NotWindows),
        ("X86.pause", "public func pause()", null),
        ("X86.readTimestamp", "public func readTimestamp() -> u64", null),
        ("X86.halt", "public func halt()", OsNone),
        ("X86.disableInterrupts", "public func disableInterrupts()", OsNone),
        ("X86.enableInterrupts", "public func enableInterrupts()", OsNone),
        ("X86.readPort8", "public unsafe func readPort8(port: u16) -> u8", OsNone),
        ("X86.writePort8", "public unsafe func writePort8(port: u16, value: u8)", OsNone),
        ("X86.readPort16", "public unsafe func readPort16(port: u16) -> u16", OsNone),
        ("X86.writePort16", "public unsafe func writePort16(port: u16, value: u16)", OsNone),
        ("X86.readPort32", "public unsafe func readPort32(port: u16) -> u32", OsNone),
        ("X86.writePort32", "public unsafe func writePort32(port: u16, value: u32)", OsNone),
        ("X86.cpuid", "public func cpuid(leaf: u32, subleaf: u32) -> CpuidResult", null),
        ("X86.enableInterruptsAndHalt", "public func enableInterruptsAndHalt()", OsNone),
        ("X86.loadInterruptTable", "public unsafe func loadInterruptTable(descriptor: raw/u8)", OsNone),
        ("X86.loadDescriptorTable", "public unsafe func loadDescriptorTable(descriptor: raw/u8)", OsNone),
        ("X86.loadTaskRegister", "public unsafe func loadTaskRegister(selector: u16)", OsNone),
        ("X86.invalidatePage", "public unsafe func invalidatePage(address: raw/())", OsNone),
        ("X86.readCr0", "public func readCr0() -> u64", OsNone),
        ("X86.readCr2", "public func readCr2() -> u64", OsNone),
        ("X86.readCr3", "public func readCr3() -> u64", OsNone),
        ("X86.readCr4", "public func readCr4() -> u64", OsNone),
        ("X86.writeCr0", "public unsafe func writeCr0(value: u64)", OsNone),
        ("X86.writeCr3", "public unsafe func writeCr3(value: u64)", OsNone),
        ("X86.writeCr4", "public unsafe func writeCr4(value: u64)", OsNone),
        ("X86.readMsr", "public unsafe func readMsr(index: u32) -> u64", OsNone),
        ("X86.writeMsr", "public unsafe func writeMsr(index: u32, value: u64)", OsNone),
        ("X86.entry", "public unsafe func entry<H is InterruptHandler>() -> usize", OsNone), // OSF3b's interrupt entries (IMPL 21.6).
        ("X86.errorCodeEntry", "public unsafe func errorCodeEntry<H is ErrorCodeHandler>() -> usize", OsNone),
    ];

    public static TheoryData<KimiDeclarationId> CatalogEntries
    {
        get
        {
            var data = new TheoryData<KimiDeclarationId>();
            foreach (var entry in KimiLibraryCatalog.Entries)
            {
                data.Add(entry.Id);
            }

            return data;
        }
    }

    public static TheoryData<KimiDeclarationId, string> CompilerFunctions
    {
        get
        {
            var data = new TheoryData<KimiDeclarationId, string>();
            foreach (var (id, shape) in CompilerFunctionShapes)
            {
                data.Add(id, shape);
            }

            return data;
        }
    }

    public static TheoryData<string, string, string> UnnamedCompilerFunctions
    {
        get
        {
            var data = new TheoryData<string, string, string>();
            foreach (var (path, shape, targets) in UnnamedCompilerFunctionShapes)
            {
                foreach (var target in targets ?? [string.Empty])
                {
                    data.Add(path, shape, target);
                }
            }

            return data;
        }
    }

    [Theory]
    [InlineData("", 92)]
    [InlineData("x86_64-unknown-linux-musl", 93)]
    [InlineData("x86_64-unknown-none", 118)]
    public void LibraryBindsCompletely(string target, int unnamed)
    {
        var c = LibraryOf(target);
        Assert.False(c.Diagnostics.HasSyntaxErrors(c.Library.Kotonoha));
        Assert.Null(c.Library.Kotonoha.GeneratedFunction);
        // Text.fixed and FixedBuffer.text, a direct line's (R8-W2 a2); Never (G704); bool, char, Unit format (R8-S2a); f32, f64 format,
        // formatFloat (R8-S2c); string, view and Wrapping<T> format (R8-S2d1); the integers' format (R8-S2b1); formatInteger128 (R8-S2b2);
        // Utf8Writer.deferLiteral, an owning interpolation's literal before a value (R8-W2 c1); Utf8Writer.finish, its end (R8-W2 c3a).
        // R8-G1 G1-6 (the owner's O-307 (a)): only the lang items a C# reader identifies are cataloged; 92 other declarations carry
        // `#Intrinsic` or `#CallerLocation` and are registered unnamed (Storage.reserveDispatch, R8-W2 b2-1, among them; PLAN G71's
        // three `splitAt`, four position and range `format` bodies, Array and fixed array `index` and `indexUniq`, Slice `index`, and seven Time functions; the Time unit's
        // `Storage.clockFailure` and `Time.readCounterFrequency`; R8-X1's Storage.growthTarget, the growth target growArray and DictionaryStorage.grow share, PLAN G970; OSF2's Raw.writeVolatile,
        // whose pair Raw.readVolatile is cataloged for its NoStore row; SPEC 22.9's Utf8Slice.split, Text.join and its Storage.formattingFailed); the library where `windows` does not hold (linux-x64's,
        // none-x64's) adds Time.monotonicNanoseconds (B7b6); OSF1a's Kimi.X86 adds pause and readTimestamp on every x86-64 row and its
        // nine other members where `os == "none"` (none-x64's); OSF1b's adds cpuid on every x86-64 row and 14 members where `os == "none"`.
        // OSF3b's two interrupt entries are unnamed where `os == "none"` (none-x64's). G1-3b-2: every entry is sourced, the Weak family
        // written `#Unsupported`. Platform (SPEC 22.4.5) is cataloged on every target; OSF3b's InterruptFrame and two handler Contracts are
        // `Kimi.X86` entries (EntryFlags.X86, T's ruling 197), present on each row here (all x86-64) and absent elsewhere
        // (TheLibraryPassCompletesEveryQuery). O-412 (1)'s Array.sort(by:), which destroys `by` inside the operation, is cataloged for its
        // row (P3). Transferable, and the six iterators whose raw storage it passes over (SPEC 15.2.4), are G124's. CloneWeak, Downgrade and
        // Upgrade are the functions of `@clone`, `@downgrade` and `@upgrade` (Q-1751). Comparison.compare and Dictionary.tryGetUniq are cataloged for their rows (SPEC 13.4.1, 4.9.6).
        Assert.Equal(138, KimiLibraryCatalog.Entries.Length);
        foreach (var entry in KimiLibraryCatalog.Entries)
        {
            Assert.NotNull(c.Library.GetSymbol(entry.Id));
        }

        var registered = c.Library.RegisteredSymbols.ToArray();
        foreach (var symbol in registered)
        {
            Assert.Same(symbol, symbol.Declaration.SymbolOf(c));
            Assert.Equal(BindingState.Resolved, symbol.Declaration.StateOf(c));
        }

        Assert.Equal((138, unnamed), (registered.Count(static x => x.LibraryDeclaration is not null), registered.Count(static x => x.LibraryDeclaration is null)));
    }

    // DECISIONS BU-112: the library's trees are compiler-owned source, fixed at build time, so they are checked here and not walked at
    // run time: each lies within IMPL A.4's syntax depth L, measured as SyntaxNesting measures it (a node's distance from its root; a
    // directive's marker and the generated function with its Body count no level, G144-25).
    [Fact]
    public void TheLibraryLiesWithinTheSyntaxNestingLimit()
        => WithinTheSyntaxNestingLimit(Compilation.CreateForTest().Library.Kotonoha.RootKoto);

    // R5 K package 4.4 (P5, DECISIONS R5-M41 D-B, amended by the Tatara plan's F3): the bundled library collected with every module a root
    // module, so every closed library body is a root, has no collector record; each target's library is one freeze (its declarations
    // selected by that target's Conditions), so rooting it in each compilation would add none, checked for the library without a target
    // and for each row's. Its own build has the library range, which builds every library body (PLAN G951).
    [Theory]
    [InlineData("")]
    [InlineData("x86_64-pc-windows-msvc")]
    [InlineData("x86_64-unknown-linux-musl")]
    [InlineData("x86_64-unknown-none")]
    public void TheLibraryCollectsWithoutRecords(string target)
    {
        var c = BoundLibrary(target.Length == 0 ? null : target);
        var program = new Kimi.Compiler.Mir.MirAnalysis(c.Types).Run(new Kimi.Compiler.Mir.MirBuilder(c).Build(SyntaxTable.LibraryModule + 1), c.SourceModules.Length);
        var set = new Kimi.Compiler.Backend.InstanceCollector(c.Types, c.Layout).Run(program, SyntaxTable.LibraryModule + 1);
        Assert.Empty(program.Records(Kimi.Compiler.Mir.MirRecordClass.Collection));
        Assert.True(set.RootCount > 50 && set.Items.Length > set.RootCount, $"{set.RootCount} roots, {set.Items.Length} items");
    }

    // Registration binds each cataloged entry to the one declaration whose `#Lang` names it (row L1), under that declaration's name and
    // kind, in its declaring container's scope, with the body kind its role requires.
    [Theory]
    [MemberData(nameof(CatalogEntries))]
    public void CatalogEntriesResolveExactlyOnce(KimiDeclarationId id)
    {
        var c = Library.Value;
        var entry = KimiLibraryCatalog.Entries[KimiLibraryCatalog.Index(id)];
        var symbol = c.Library.GetSymbol(id);
        Assert.NotNull(symbol);
        var declaration = symbol.Declaration;
        Assert.Equal(id.ToString(), LangName(declaration));
        Assert.Equal(declaration is FunctionKoto function ? (function.Name, BindingSymbolKind.Function) : (((DeclarationContainerKoto)declaration).Name, BindingSymbolKind.Type), (symbol.Name, symbol.Kind));
        Assert.Same(Container(declaration), Assert.IsAssignableFrom<DeclarationContainerKoto>(symbol.Scope.Owner));
        if (entry.Intrinsic != IntrinsicKind.None)
        {
            Assert.Equal(entry.Intrinsic, symbol.Intrinsic);
        }

        if (symbol.Definition.Kind is DispositionKind.Intrinsic or DispositionKind.Form || entry.Implementation is not null)
        {
            Assert.False(HasBody(declaration));
        }
        else if (declaration is FunctionKoto)
        {
            Assert.Equal(DispositionKind.Body, symbol.Definition.Kind);
            Assert.NotEqual(declaration.FindAttribute(AttributeKind.Unsupported) is not null, HasBody(declaration)); // An `#Unsupported` one omits it.
        }

        // SPEC 22.1: a linked public declaration is defined by an internal source function of the same container, which carries the
        // caller location (SPEC 22.5.1).
        if (entry.Implementation is { } implementation)
        {
            var linkedSymbol = c.Library.GetSymbol(implementation)!;
            Assert.Equal((DispositionKind.Body, DispositionKind.Body), (symbol.Definition.Kind, linkedSymbol.Definition.Kind));
            var linked = Assert.IsType<FunctionKoto>(linkedSymbol.Declaration);
            Assert.Equal(ModifierKind.Internal, linked.Modifier);
            Assert.True(HasBody(linked));
            Assert.Same(declaration.Parent, linked.Parent);
            Assert.True(KimiLibraryCatalog.RequiresCallerLocation(linkedSymbol));
        }
    }

    // Registration binds each declaration without a lang item that carries `#Intrinsic` or `#CallerLocation` (R8-G1 G1-6) under its name,
    // as a function, in its declaring container's scope, with the body kind its `#Intrinsic` states.
    [Fact]
    public void UnnamedDeclarationsResolveExactlyOnce()
    {
        var c = Library.Value;
        var unnamed = c.Library.RegisteredSymbols.ToArray().Where(static x => x.LibraryDeclaration is null).ToArray();
        Assert.Equal(92, unnamed.Length); // O-412 (1)'s Array.sort(by:) is cataloged for its row (P3). Slice.index and the fixed array's two are G715's.
        foreach (var symbol in unnamed)
        {
            var function = Assert.IsType<FunctionKoto>(symbol.Declaration);
            Assert.Null(LangName(function));
            Assert.True(function.FindAttribute(AttributeKind.Intrinsic) is not null || function.FindAttribute(AttributeKind.CallerLocation) is not null, Line(function));
            Assert.Equal((function.Name, BindingSymbolKind.Function), (symbol.Name, symbol.Kind));
            Assert.Same(Container(function), Assert.IsAssignableFrom<DeclarationContainerKoto>(symbol.Scope.Owner));
            Assert.Equal(IntrinsicKind.None, symbol.Intrinsic);
            Assert.Equal(symbol.Definition.Kind != DispositionKind.Intrinsic, HasBody(function));
        }
    }

    // IMPL 21.3.4 (R8-G1 row L2): a function or constructor without a definition, outside a Contract, is a foreign import, or a
    // cataloged compiler function carrying `#Intrinsic` exactly when its symbol's Definition is an intrinsic, or a `#Lang`
    // constructor the catalog links to the internal function that defines it, or a `#Lang` function whose catalog entry has the Form flag
    // (PLAN G597's L2: Storage.viewStart); a function with a definition carries no `#Intrinsic`.
    // An `#Unsupported` declaration omits its Body too (rows L9-L11, R8-G1 G1-3b-2). Every library source is ordinary
    // (R8-G1 G1-5): such a declaration omits its Body by its Attribute (FunctionKoto.OmitsBody).
    [Fact]
    public void BodilessFunctionsAreCompilerFunctions()
    {
        var c = Library.Value;
        var registered = c.Library.RegisteredSymbols.ToArray().ToHashSet();
        Visit(c.Library.Kotonoha.RootKoto);

        // SPEC 13.6.3, 22.1: `Weak`, its one function, and the three functions of the `@` operations over a `Weak` handle, each alone under its name.
        var operations = Assert.IsType<GroupKoto>(c.Library.GetSymbol(KimiDeclarationId.MakeObj)!.Declaration.Parent);
        var weak = Assert.IsType<StructKoto>(c.Library.GetSymbol(KimiDeclarationId.Weak)?.Declaration);
        var unsupported = LibraryAttributes(Library.Value, AttributeKind.Unsupported).Select(static x => x.Target).ToArray();
        Assert.Equal(["Weak", "cyclic", "cloneWeak", "downgrade", "upgrade"], unsupported.Select(static x => x is FunctionKoto function ? function.Name : ((StructKoto)x).Name));
        foreach (var function in unsupported.OfType<FunctionKoto>())
        {
            Assert.False(function.IsSpecialization || HasBody(function) || function.FindAttribute(AttributeKind.Intrinsic) is not null, Line(function));
            Assert.Same(function.Name == "cyclic" ? weak : operations, function.Parent);
            Assert.Same(function, Assert.Single(((DeclarationContainerKoto)function.Parent!).Members.OfType<FunctionKoto>(), x => x.Name == function.Name));
        }

        Assert.Same(unsupported[0], weak);
        Assert.Null(weak.SynthesizedConstructor);

        void Visit(DeclarationContainerKoto container)
        {
            for (var i = 0; container is not ContractKoto && i < container.Members.Count; i++)
            {
                if (container.Members[i] is not FunctionKoto { IsRequirement: false } function)
                {
                    continue;
                }

                var intrinsic = function.FindAttribute(AttributeKind.Intrinsic) is not null;
                if (HasBody(function) || function.FindAttribute(AttributeKind.LibraryImport) is not null || function.FindAttribute(AttributeKind.Unsupported) is not null)
                {
                    Assert.False(intrinsic, Line(function));
                    continue;
                }

                // Its symbol is the one registration gives it: its lang item's, or an unnamed one (R8-G1 G1-6).
                var symbol = function.SymbolOf(c);
                Assert.True(symbol is not null && registered.Contains(symbol), Line(function));
                Assert.True(symbol!.LibraryDeclaration is not { } id ? LangName(function) is null : ReferenceEquals(c.Library.GetSymbol(id), symbol) && LangName(function) == id.ToString(), Line(function));
                var served = symbol.Definition.Kind == DispositionKind.Intrinsic;
                var linked = function.IsConstructor && symbol.Definition.Kind == DispositionKind.Body && symbol.LibraryDeclaration is { } linkedId && KimiLibraryCatalog.ImplementationOf(linkedId) is not null;
                var form = !function.IsConstructor && symbol.Definition.Kind == DispositionKind.Form;
                Assert.True(intrinsic == served && (served || linked || form), Line(function));
            }

            foreach (var nested in container.NestedContainers)
            {
                Visit(nested);
            }
        }
    }

    [Theory]
    [InlineData("", 33)]
    [InlineData("x86_64-unknown-linux-musl", 34)]
    [InlineData("x86_64-unknown-none", 59)]
    public void EveryCompilerFunctionHasAShape(string target, int count)
    {
        // Every registered intrinsic, Form function (L2) or linked constructor, named or not (R8-G1 G1-6), and no other declaration, has
        // its row: the rows of every target's library and those of this target's alone (B7b6).
        var library = LibraryOf(target).Library;
        var expected = new HashSet<Koto>(ReferenceEqualityComparer.Instance);
        foreach (var symbol in library.RegisteredSymbols)
        {
            if (symbol.Definition.Kind is DispositionKind.Intrinsic or DispositionKind.Form || (symbol.LibraryDeclaration is { } id && KimiLibraryCatalog.ImplementationOf(id) is not null))
            {
                expected.Add(symbol.Declaration);
            }
        }

        Koto[] shaped =
        [
            .. CompilerFunctionShapes.Select(x => library.GetSymbol(x.Id)!.Declaration),
            .. UnnamedCompilerFunctionShapes.Where(x => x.Targets is null || x.Targets.Contains(target)).Select(x => LibrarySource.Declaration(library, x.Path)),
        ];
        Assert.Equal((count, count), (expected.Count, shaped.Length));
        Assert.True(expected.SetEquals(shaped));
    }

    // Plan 5.8: every library function and $abort has one disposition, its symbol's Definition: an intrinsic serves at most one of them,
    // except a family (IntrinsicDisposition.TakesMember), whose declarations each name their member: Fail's a fixed SPEC 22.5.2 code,
    // Instruction's a row of InstructionRows (OSF1a, design C2; the Tatara plan's decisions 36-43); a symbol of no compiler function has
    // its Body; there are at most 32 intrinsics (OSF2's volatile pair, OSF1a's Instruction and OSF3b's InterruptEntry, the owner's O-489; MonotonicClock, the
    // Tatara plan's decision 25, the owner's O-478 (i)), the temporary ones of the owner's approvals of 2026-10-11 gone (FormatBuffer
    // at R8-W2 c3b, FormatFinish at c3a, FormatSegment, R5-M133's rename of FormatHint, at c2b). A built-in target's Shim is MirBuildTest's
    // census key.
    [Fact]
    public void EveryCompilerFunctionHasOneDisposition()
    {
        var spec = File.ReadAllText(System.IO.Path.Combine(Repository.Root, "docs", "spec", "22-core-execution-and-foreign-functions.md"));
        var library = Library.Value.Library;
        var symbols = library.RegisteredSymbols.ToArray().Append(library.Abort).ToArray();
        foreach (var symbol in symbols)
        {
            var row = symbol.Definition;
            var coded = row.Member is null ? !IntrinsicDisposition.TakesMember(row.Id) : row.Id switch
            {
                IntrinsicId.Fail => spec.Contains($"{row.Member} (", StringComparison.Ordinal) || spec.Contains($"`{row.Member}: ", StringComparison.Ordinal),
                IntrinsicId.Instruction => InstructionRows.Find(row.Member) >= 0,
                IntrinsicId.InterruptEntry => InterruptEntries.Find(row.Member) >= 0,
                _ => false,
            };
            Assert.True((row.Kind == DispositionKind.Intrinsic) == (row.Id != IntrinsicId.None) && row.Kind != DispositionKind.Shim && coded, symbol.Name);
        }

        var served = symbols.Select(static x => x.Definition.Id).Where(static x => x != IntrinsicId.None && !IntrinsicDisposition.TakesMember(x)).ToArray();
        Assert.Equal(served.Distinct(), served);
        Assert.Equal(new IntrinsicDisposition(DispositionKind.Intrinsic, IntrinsicId.Abort), library.Abort.Definition);
        Assert.True(Enum.GetValues<IntrinsicId>().Length <= 32);
    }

    // IMPL 21.3.4, 21.6 (the Tatara plan's decisions 36-43; design C-457 4.3, B N2): each `#Intrinsic("Instruction", m)` declaration of a
    // row's library names a row of InstructionRows whose routine has the declaration's lowered signature (its result's and parameters'
    // Types in order, under the internal convention and the inline attribute, `cpuid`'s result slot included), whose asm result is the
    // routine's result or, for a routine with a result slot, Layout's storage Type of the declared result, and no member takes a pointer
    // operand outside the read-only ones.
    [Theory]
    [InlineData("", 3)]
    [InlineData("x86_64-unknown-linux-musl", 3)]
    [InlineData("x86_64-unknown-none", 26)]
    public void EveryInstructionMemberHasItsRow(string target, int count)
    {
        var c = LibraryOf(target);
        var members = c.Library.RegisteredSymbols.ToArray().Where(static x => x.Definition.Id == IntrinsicId.Instruction).ToArray();
        Assert.Equal(count, members.Length);
        foreach (var symbol in members)
        {
            var index = InstructionRows.Find(symbol.Definition.Member);
            Assert.True(index >= 0, symbol.Name);
            var row = InstructionRows.Row(index);
            var routine = row.Routine;
            var result = c.Types.Signature(symbol, null, -1, out var arity)!;
            BoundType[] parameters = [.. Enumerable.Range(0, arity).Select(x => c.Types.Signature(symbol, null, x, out _)!)];
            Assert.True(Abi.Matches(routine, c.Layout, Abi.Convention.Internal, Abi.Flags.Inline, result, parameters), symbol.Name);
            Assert.Equal(routine.ResultSlot ? c.Layout.Of(result).Value!.Layout.StorageType : routine.Result, row.Result);
            Assert.True(
                ReadOnlyInstructions.Contains(symbol.Definition.Member!) || routine.Parameters.All(static x => x.Kind == AbiParameterKind.ResultSlot || x.Type != "ptr"),
                symbol.Name);
        }
    }

    // R3 decision 5: the MIR builder serves a built-in form (a slicing) by a library function it names by its lang item, which the
    // library registers as the intrinsic it calls; a direct line's fixed arm invokes Text.writer's body since R8-W2 b2-1. PLAN G597's
    // L2 (the owner's O-490 (a)): the one Form function, whose call the builder writes as its MIR form, is Storage.viewStart.
    [Fact]
    public void ServedFunctionsHaveTheirDeclarations()
    {
        var library = Library.Value.Library;
        Assert.Equal(
            [IntrinsicId.RawSlice],
            new[] { KimiDeclarationId.RawSlice }.Select(x => library.GetSymbol(x)!.Definition.Id));
        var forms = library.RegisteredSymbols.ToArray().Where(static x => x.Definition.Kind == DispositionKind.Form).ToArray();
        Assert.Equal([KimiDeclarationId.ViewStart], forms.Select(static x => x.LibraryDeclaration!.Value));
    }

    // SPEC 4.9.6, 12.4.3: each published row, as TyCtxt.Published gives it to the MIR: the requirement it runs and the parameter below
    // which, the parameter slots below which it destroys (bit i: slot i; 0: none, so a row without user code destroys nothing), and the
    // by-value Callable parameter it calls, `removeAll`'s `matching` only (PLAN G264 U0′: `truncate` destroys as `clear` does); the
    // Array mutation operations SPEC 4.9.6 gives None have that row (R6-check H4).
    [Fact]
    public void PublishedRowsAreFixed()
    {
        var c = Library.Value;
        var rows = KimiLibraryCatalog.Entries.ToArray().Where(static x => x.Row is not null)
            .Select(x => (x.Id, Row: c.Types.Published(c.Library.GetSymbol(x.Id)!)!.Value)).Select(static x => $"{x.Id} {x.Row.Runs?.Name} {x.Row.On} {x.Row.Destroys} {x.Row.Calls}");
        Assert.Equal(
            [
                "ArrayReserve  -1 0 -1", "ArrayAppend  -1 0 -1", "ArrayInsert  -1 0 -1", "ArrayPop  -1 0 -1", "ArrayRemove  -1 0 -1",
                "ArrayClear  -1 1 -1", "ArrayShrinkToFit  -1 0 -1", "ArraySwap  -1 0 -1", "ArrayCapacityImplementation  -1 0 -1", "ArrayRepeatingImplementation  -1 0 -1",
                "TextToString format 0 0 -1", "TextTryFormat format 0 0 -1", "WriterWrite format 1 0 -1", "DictionaryReserve  -1 0 -1",
                "DictionaryTryInsert equals 1 0 -1", "DictionaryInsertOrReplace equals 1 2 -1", "DictionaryRemove equals 1 0 -1",
                "DictionaryTryGet equals 1 0 -1", "DictionaryClear  -1 1 -1", "DictionaryShrinkToFit  -1 0 -1",
                "DictionaryIndexUniq equals 1 0 -1", "StorageArrayCapacity  -1 0 -1", "DictionaryStorageCapacity  -1 0 -1",
                "DictionaryStorageFindEntry equals 1 0 -1", "ArrayAppendCopies  -1 0 -1",
                "ArrayTruncate  -1 1 -1", "ArrayRemoveAll  -1 3 1", "ArrayInsertPosition  -1 0 -1", "ArrayAppendAll  -1 0 -1",
                "ArrayRemovePosition  -1 0 -1", "ArraySwapPositions  -1 0 -1", "ArraySwapRemove  -1 0 -1", "ArrayReverse  -1 0 -1",
                "ArraySortBy  -1 2 1", "ComparisonCompare compare 0 0 -1", "DictionaryTryGetUniq equals 1 0 -1",
            ],
            rows);
    }

    // SPEC 4.9.6, 15.6.4 (DECISIONS BU-40): a 4.9 operation's added and replacing inputs (KimiLibraryCatalog.Added) are exactly its inputs,
    // other than the receiver and not borrowed (a borrowed key is read, never stored), that its declared contract retains in the receiver's
    // storage, and a member without a receiver (construction) has none, so an Array or Dictionary member that adds an input cannot miss its
    // row and a row names no input it does not store.
    [Fact]
    public void AddedInputsAreTheInputsStoredInTheReceiver()
    {
        var c = Library.Value;
        var added = new List<string>();
        foreach (var id in new[] { KimiDeclarationId.Array, KimiDeclarationId.Dictionary })
        {
            var container = Assert.IsAssignableFrom<DeclarationContainerKoto>(c.Library.GetSymbol(id)!.Declaration);
            foreach (var function in container.Members.OfType<FunctionKoto>())
            {
                var symbol = function.SymbolOf(c)!;
                var writes = c.Types.OwnRetains(symbol).Writes.ToArray();
                for (var i = 0; i < function.Parameters.Count; i++)
                {
                    var stored = symbol.ReceiverIndex >= 0 && i != symbol.ReceiverIndex && !Borrowed(c.Types.Signature(symbol, null, i, out _)!) &&
                        writes.Any(x => x.Output == symbol.ReceiverIndex && (x.Own.Kinds[i] | x.All.Kinds[i]) != RetentionKind.None);
                    Assert.True(stored == KimiLibraryCatalog.Added(symbol, i), $"{Line(function)}: input {i}");
                    if (stored)
                    {
                        added.Add($"{function.Name} {i}");
                    }
                }
            }
        }

        Assert.Equal(["insert 2", "appendAll 1", "appendCopies 1", "append 1", "insertAt 2", "tryInsert 1", "tryInsert 2", "insertOrReplace 1", "insertOrReplace 2"], added);

        static bool Borrowed(BoundType type) => type is { Kind: BoundTypeKind.Semantics, Semantics: SemanticsKind.Ref or SemanticsKind.Uniq or SemanticsKind.ObjRef or SemanticsKind.ObjUniq };
    }

    // SPEC 4.9.6, 4.8 (DECISIONS BU-42): CallRetention.ReferentStores takes a 4.6 to 4.8 view's referent as its own handle, sound only
    // while no 4.6 to 4.8 operation writes an element through a view. The 4.6 to 4.8 operations the fact covers (a library function with
    // a referent store, not a member of Array or Dictionary, nor of the fixed array's two groups) are exactly these, each lending or
    // advancing its receiver,
    // and none retains another input in its receiver's storage, so an operation that would store a value through a view, or a parameter
    // added to one of these, fails here first.
    [Fact]
    public void ReferentStoresWriteNoElementThroughAView()
    {
        var c = Library.Value;
        var covered = new List<string>();
        foreach (var function in KotoTree.Walk(c.Library.Kotonoha.RootKoto).OfType<FunctionKoto>())
        {
            var symbol = function.SymbolOf(c)!;
            var retention = c.Types.OwnRetains(symbol);
            if (retention.ReferentStores.IsEmpty || (function.Parent is { } parent && c.Library.MembersOf(parent) is WitnessMembers.FixedArray or WitnessMembers.FixedArrayEntries) ||
                function.Parent?.SymbolOf(c)?.LibraryDeclaration is KimiDeclarationId.Array or KimiDeclarationId.Dictionary)
            {
                continue;
            }

            var receiver = Assert.Single(retention.ReferentStores.ToArray());
            Assert.DoesNotContain(retention.Writes.ToArray(), x => x.Output == receiver &&
                x.Own.Kinds.ToArray().Zip(x.All.Kinds.ToArray()).Where((_, i) => i != receiver).Any(static y => (y.First | y.Second) != RetentionKind.None));
            covered.Add($"{Path(Container(function))}: {Line(function)}");
        }

        Assert.Equal(
            [
                "ResolvedRange: public func iterateUniq(self: uniq/Self) -> RangeIterator<isize>",
                "Slice: public func iterateUniq(self: uniq/Self) -> SliceIterator<T>{source}",
                "UniqSlice: public func sliceUniq(self: uniq/Self) -> UniqSlice<T>{self}",
                "UniqSlice: public func sliceUniq<R is PositionRange>(self: uniq/Self, range: R) -> UniqSlice<T>{self}",
                "UniqSlice: public func indexUniq(self: uniq/Self, key: ref/isize) -> uniq{self}/T",
                "UniqSlice: internal func indexPositionUniq<P is Position>(self: uniq/Self, key: P) -> uniq{self}/T",
            ],
            covered);
    }

    [Theory]
    [MemberData(nameof(CompilerFunctions))]
    public void CompilerFunctionShapesAreFixed(KimiDeclarationId id, string shape)
        => Assert.Equal(shape, Shape(Library.Value.Library.GetSymbol(id)!.Declaration));

    [Theory]
    [MemberData(nameof(UnnamedCompilerFunctions))]
    public void UnnamedCompilerFunctionShapesAreFixed(string path, string shape, string target)
        => Assert.Equal(shape, Shape(LibrarySource.Declaration(LibraryOf(target).Library, path)));

    // SPEC 4.9.3, 4.9.5, 15.7, 22.2 (R8-A1a, A1b, U1): the operations that became bodies keep the headers their compiler function rows held.
    [Theory]
    [InlineData(KimiDeclarationId.Exchange, "internal func exchange<T>(target: uniq/T, value: T) -> T")]
    [InlineData(KimiDeclarationId.Swap, "internal func swap<T>(first: uniq/T, second: uniq/T) -> ()")]
    [InlineData(KimiDeclarationId.CloneWeak, "internal func cloneWeak<s/T>(value: ref/Weak<s/T>) -> Weak<s/T>\ns is rc or arc")]
    [InlineData(KimiDeclarationId.Downgrade, "internal func downgrade<s/T>(value: ref/(s/T)) -> Weak<s/T>\ns is rc or arc")]
    [InlineData(KimiDeclarationId.Upgrade, "internal func upgrade<s/T>(value: ref/Weak<s/T>) -> Option<s/T>\ns is rc or arc")]
    [InlineData(KimiDeclarationId.ArrayReserve, "public func reserve(self: uniq/Self, additional: isize)")]
    [InlineData(KimiDeclarationId.ArrayAppend, "public func append(self: uniq/Self, value: T)")]
    [InlineData(KimiDeclarationId.StorageGrowArray, "internal unsafe func growArray(handle: raw/ArrayRepr<u8>, stride: isize, minimum: isize)")]
    [InlineData(KimiDeclarationId.ArrayInsert, "internal func insertAt(self: uniq/Self, index: isize, value: T)")]
    [InlineData(KimiDeclarationId.ArrayPop, "public func pop(self: uniq/Self) -> Option<T>")]
    [InlineData(KimiDeclarationId.ArrayRemove, "internal func removeAt(self: uniq/Self, index: isize) -> T")]
    [InlineData(KimiDeclarationId.ArraySwap, "internal func swapAt(self: uniq/Self, first: isize, second: isize)")]
    [InlineData(KimiDeclarationId.ArrayClear, "public func clear(self: uniq/Self)")]
    [InlineData(KimiDeclarationId.ArrayShrinkToFit, "public func shrinkToFit(self: uniq/Self)")]
    [InlineData(KimiDeclarationId.StorageDestroyArray, "internal unsafe func destroyArray<E>(handle: raw/ArrayRepr<u8>)")]
    [InlineData(KimiDeclarationId.StorageDestroyDictionary, "internal unsafe func destroyDictionary<K, V>(handle: raw/DictionaryStorage.Handle)")]
    [InlineData(KimiDeclarationId.StorageReleaseDictionary, "internal unsafe func releaseDictionary(handle: raw/DictionaryStorage.Handle)")]
    [InlineData(KimiDeclarationId.DictionaryStorageInitialize, "unsafe func initialize(handle: raw/Handle)")]
    [InlineData(KimiDeclarationId.StorageArrayCapacity, "internal func arrayCapacity<E>(value: ref/Array<E>) -> isize")]
    [InlineData(KimiDeclarationId.DictionaryStorageCapacity, "internal func capacity<K is Equatable, V>(value: ref/Dictionary<K, V>) -> isize")]
    [InlineData(KimiDeclarationId.TextHeap, "public func heap(capacity: isize) -> HeapBuffer")]
    [InlineData(KimiDeclarationId.TextWriter, "public func writer<W is BufferWriter>(destination: uniq/W) -> Utf8Writer")] // R8-W2 b2-1.
    [InlineData(KimiDeclarationId.TextToString, "public func toString<T is Utf8Format>(value: ref/T) -> string")]
    [InlineData(KimiDeclarationId.TextTryFormat, "public func tryFormat<T is Utf8Format, length N>(\nvalue: ref/T, destination: uniq/[N of u8]\n) -> Result<Utf8Slice{destination}, BufferFull>")]
    [InlineData(KimiDeclarationId.WriteLineUtf8, "public func writeLine(text: Text.Utf8Slice)")]
    [InlineData(KimiDeclarationId.WriteLine, "public func writeLine(text: ref/string) => Console.writeLine(Text.utf8(text))")]
    [InlineData(KimiDeclarationId.ComparisonCompare, "public func compare<T is Comparable>(left: ref/T, right: ref/T) -> i32 => left.compare(right)")]
    [InlineData(KimiDeclarationId.DictionaryTryGetUniq, "public func tryGetUniq(self: uniq/Self, key: ref/K) -> Option<uniq{self}/V>")]
    public void OperationBodiesKeepTheirHeaders(KimiDeclarationId id, string header)
        => Assert.Equal(header, HeaderLines(Library.Value.Library.GetSymbol(id)!.Declaration, header));

    // SPEC 22.9.2, 22.9.3, 22.9.4 (R8-W1a, W1c): the buffer and Text operations that became bodies keep the headers their compiler
    // function rows held, found by their container's path and name, since most of them have no catalog entry; so does Storage's
    // shrinkArray (R8-A1a), which has no lang item (R8-G1 G1-6).
    [Theory]
    [InlineData("Storage", "shrinkArray", "internal unsafe func shrinkArray(handle: raw/ArrayRepr<u8>, stride: isize)")]
    [InlineData("Text.FixedBuffer", "bytes", "public func bytes(self: ref/Self) -> Slice<u8>")]
    [InlineData("Text.FixedBuffer", "text", "public func text(self: ref/Self) -> Result<Text.Utf8Slice, Text.InvalidUtf8>")]
    [InlineData("Text.FixedBuffer", "validate", "public func validate(self: uniq/Self) -> Result<(), Text.InvalidUtf8>")]
    [InlineData("Text.FixedBuffer", "clear", "public func clear(self: uniq/Self)")]
    [InlineData("Text.FixedBuffer", "reserve", "public func reserve(self: uniq/Self, minimum: isize) -> Result<WriteWindow, BufferFull>")]
    [InlineData("Text.FixedBuffer", "intoText", "public func intoText(self: owner/Self) -> Result<Text.Utf8Slice{self.source}, Text.InvalidUtf8>")]
    [InlineData("Text.HeapBuffer", "bytes", "public func bytes(self: ref/Self) -> Slice<u8>")]
    [InlineData("Text.HeapBuffer", "text", "public func text(self: ref/Self) -> Result<Text.Utf8Slice, Text.InvalidUtf8>")]
    [InlineData("Text.HeapBuffer", "validate", "public func validate(self: uniq/Self) -> Result<(), Text.InvalidUtf8>")]
    [InlineData("Text.HeapBuffer", "clear", "public func clear(self: uniq/Self)")]
    [InlineData("Text.HeapBuffer", "reserve", "public func reserve(self: uniq/Self, minimum: isize) -> Result<WriteWindow, BufferFull>")]
    [InlineData("Text.HeapBuffer", "intoString", "public func intoString(self: owner/Self) -> Result<string, Text.InvalidUtf8>")]
    [InlineData("WriteWindow", "push", "public func push(self: uniq/Self, byte: u8) -> Result<(), BufferFull>")]
    [InlineData("WriteWindow", "append", "public func append(self: uniq/Self, bytes: Slice<u8>) -> Result<(), BufferFull>")]
    [InlineData("WriteWindow", "limit", "public func limit(self: owner/Self, maximum: isize) -> Self{self.source}")]
    [InlineData("WriteWindow", "commit", "public func commit(self: owner/Self) -> isize")]
    [InlineData("Utf8Writer", "write", "public func write<T is Utf8Format>(self: uniq/Self, value: ref/T) -> Result<(), BufferFull>")]
    [InlineData("Utf8Writer", "status", "public func status(self: ref/Self) -> Result<(), BufferFull>")]
    [InlineData("Text", "fixed", "public func fixed<length N>(destination: uniq/[N of u8]) -> FixedBuffer")]
    [InlineData("Text", "utf8", "public func utf8(text: ref/string) -> Utf8Slice")]
    [InlineData("Text", "validateUtf8", "public func validateUtf8(bytes: Slice<u8>) -> Result<Utf8Slice{bytes.source}, InvalidUtf8>")]
    [InlineData("Text", "join", "public func join<s/T>(parts: Slice<s/T> ! with as separator: ref/string) -> string\ns is value or valueborrow\nT is Utf8Format")]
    [InlineData("Text.Utf8Slice", "split", "public func split(self: Self ! at as separator: ref/string) -> Array<Utf8Slice{self.source}>")]
    [InlineData("Text.Utf8Slice", "trimmed", "public func trimmed(self: Self) -> Utf8Slice{self.source}")]
    [InlineData("Text.Utf8Slice", "tryParse", "public func tryParse<T is PrimitiveInteger>(self: Self) -> Option<T>")]
    public void BufferOperationsKeepTheirHeaders(string container, string name, string header)
        => Assert.Equal(header, HeaderLines(Assert.Single(Record(container).Members.OfType<FunctionKoto>(), x => x.Name == name), header));

    // SPEC 22.1 and its formatting and arithmetic profiles: the compiler reaches these requirements by name and position.
    [Theory]
    [InlineData(KimiDeclarationId.Copy, "public contract Copy")]
    [InlineData(KimiDeclarationId.Owned, "public contract Owned")]
    [InlineData(KimiDeclarationId.Callable, "public contract Callable")]
    [InlineData(KimiDeclarationId.Sealed, "public contract Sealed")]
    [InlineData(KimiDeclarationId.ObjectPayload, "public contract ObjectPayload")]
    [InlineData(KimiDeclarationId.Transferable, "public contract Transferable")]
    [InlineData(KimiDeclarationId.PrimitiveInteger, "public contract PrimitiveInteger: Copy, Owned, Addable<Self>, Subtractable<Self>, Multipliable<Self>, Dividable<Self>, RemainderProvider<Self>\nSelf.(Addable<Self>).Output is Self\nSelf.(Subtractable<Self>).Output is Self\nSelf.(Multipliable<Self>).Output is Self\nSelf.(Dividable<Self>).Output is Self\nSelf.(RemainderProvider<Self>).Output is Self")]
    [InlineData(KimiDeclarationId.Equatable, "public contract Equatable\nfunc equals(self: ref/Self, other: ref/Self) -> bool")]
    [InlineData(KimiDeclarationId.Comparable, "public contract Comparable: Equatable\nfunc compare(self: ref/Self, other: ref/Self) -> i32")]
    [InlineData(KimiDeclarationId.Addable, "public contract Addable<Rhs>\nassociate Output\nfunc added(self: ref/Self, right: ref/Rhs) -> Self.Output")]
    [InlineData(KimiDeclarationId.Subtractable, "public contract Subtractable<Rhs>\nassociate Output\nfunc subtracted(self: ref/Self, right: ref/Rhs) -> Self.Output")]
    [InlineData(KimiDeclarationId.Multipliable, "public contract Multipliable<Rhs>\nassociate Output\nfunc multiplied(self: ref/Self, right: ref/Rhs) -> Self.Output")]
    [InlineData(KimiDeclarationId.Dividable, "public contract Dividable<Rhs>\nassociate Output\nfunc divided(self: ref/Self, right: ref/Rhs) -> Self.Output")]
    [InlineData(KimiDeclarationId.RemainderProvider, "public contract RemainderProvider<Rhs>\nassociate Output\nfunc remainder(self: ref/Self, right: ref/Rhs) -> Self.Output")]
    [InlineData(KimiDeclarationId.LeftAddable, "public contract LeftAddable<Lhs>\nassociate Output\nfunc addedFrom(left: ref/Lhs, self: ref/Self) -> Self.Output")]
    [InlineData(KimiDeclarationId.LeftSubtractable, "public contract LeftSubtractable<Lhs>\nassociate Output\nfunc subtractedFrom(left: ref/Lhs, self: ref/Self) -> Self.Output")]
    [InlineData(KimiDeclarationId.LeftMultipliable, "public contract LeftMultipliable<Lhs>\nassociate Output\nfunc multipliedFrom(left: ref/Lhs, self: ref/Self) -> Self.Output")]
    [InlineData(KimiDeclarationId.LeftDividable, "public contract LeftDividable<Lhs>\nassociate Output\nfunc dividedFrom(left: ref/Lhs, self: ref/Self) -> Self.Output")]
    [InlineData(KimiDeclarationId.LeftRemainderProvider, "public contract LeftRemainderProvider<Lhs>\nassociate Output\nfunc remainderFrom(left: ref/Lhs, self: ref/Self) -> Self.Output")]
    [InlineData(KimiDeclarationId.Negatable, "public contract Negatable\nassociate Output\nfunc negated(self: ref/Self) -> Self.Output")]
    [InlineData(KimiDeclarationId.Indexable, "public contract Indexable<Key>\nassociate Element\nfunc index(self: ref/Self, key: ref/Key) -> ref{self}/Element")]
    [InlineData(KimiDeclarationId.UniqIndexable, "public contract UniqIndexable<Key>: Indexable<Key>\nfunc indexUniq(self: uniq/Self, key: ref/Key) -> uniq{self}/Element")]
    [InlineData(KimiDeclarationId.LendingIterator, "public contract LendingIterator\nassociate LentItem{origin step} for uniq{step}/Self\nfunc next(self: uniq/Self) -> Option<Self.LentItem{self}>")]
    [InlineData(KimiDeclarationId.Iterator, "public contract Iterator: LendingIterator\nassociate Item\nassociate LendingIterator.LentItem{_} is Item")]
    [InlineData(KimiDeclarationId.Iterable, "public contract Iterable\nassociate IteratorType{origin source} is ::Kimi.LendingIterator for ref{source}/Self\nfunc iterate(self: ref/Self) -> Self.IteratorType{self}")]
    [InlineData(KimiDeclarationId.UniqIterable, "public contract UniqIterable\nassociate IteratorType{origin source} is ::Kimi.LendingIterator for uniq{source}/Self\nfunc iterateUniq(self: uniq/Self) -> Self.IteratorType{self}")]
    [InlineData(KimiDeclarationId.IntoIterable, "public contract IntoIterable\nassociate IteratorType is ::Kimi.LendingIterator\nfunc intoIterator(self: Self) -> Self.IteratorType")]
    [InlineData(KimiDeclarationId.Position, "public contract Position: Equatable, Utf8Format, Copy, Owned\neffect Utf8Format.format confined\nfunc tryResolve(self: Self, length: isize) -> Option<isize>")]
    [InlineData(KimiDeclarationId.PositionRange, "public contract PositionRange: Equatable, Utf8Format, Copy, Owned\neffect Utf8Format.format confined\nfunc tryResolve(self: Self, length: isize) -> Option<ResolvedRange>")]
    [InlineData(KimiDeclarationId.Utf8Format, "public contract Utf8Format\nfunc format(self: ref/Self, writer: uniq/Utf8Writer) -> Result<(), BufferFull>")]
    [InlineData(KimiDeclarationId.BufferWriter, "public contract BufferWriter\nfunc reserve(self: uniq/Self, minimum: isize) -> Result<WriteWindow, BufferFull>")]
    // SPEC 22.4.5: the requirements in declaration order, the order the startup check publishes and the runtime's adapters read.
    [InlineData(KimiDeclarationId.Platform, "public contract Platform: Copy\nfunc start(boot: Boot) -> Self\nfunc mapPages(self: uniq/Self, bytes: isize) -> raw/u8\nfunc releasePages(self: uniq/Self, run: raw/u8, bytes: isize) -> i64\nfunc write(self: uniq/Self, stream: i32, text: Text.Utf8Slice) -> i64\nfunc clock(self: uniq/Self) -> i64\nfunc terminate(self: uniq/Self, status: i32) -> Never")]
    public void ContractShapesAreFixed(KimiDeclarationId id, string shape)
        => Assert.Equal(shape, Shape(Assert.IsType<ContractKoto>(Library.Value.Library.GetSymbol(id)!.Declaration)));

    // SPEC 8.4.3, 8.7.4 (DECISIONS R7-M26, BU-152): Binding binds a judged intrinsic's library declaration as a Contract declaration, so
    // its shape's ancestors are the Contracts its written header names, in order, each by its declaration (PrimitiveInteger: Copy, Owned,
    // then the five binary arithmetic Contracts, each a bound reference with the argument Self); Callable has no shape.
    [Fact]
    public void JudgedIntrinsicsTakeTheirWrittenParents()
    {
        var c = Library.Value;
        foreach (var symbol in c.Library.RegisteredSymbols.ToArray().Where(static x => x.Intrinsic != IntrinsicKind.None))
        {
            Assert.Equal(IntrinsicContract.BindsDeclaration(symbol.Intrinsic), symbol.Contract is not null);
            if (symbol.Contract is { } shape)
            {
                Assert.Equal(DeclState.Done, symbol.QueryState(DeclQueryKind.Refinement, 0));
                Assert.Equal(Assert.IsType<ContractKoto>(symbol.Declaration).Bases.Select(x => x.SymbolOf(c)!.Declaration), shape.Ancestors.Select(static x => x.Declaration));
            }
        }

        var primitive = c.Library.GetSymbol(KimiDeclarationId.PrimitiveInteger)!;
        var ancestors = primitive.Contract!.Ancestors;
        Assert.Equal([c.Library.Copy, c.Library.Owned], ancestors.Take(2));
        KimiDeclarationId[] arithmetic = [KimiDeclarationId.Addable, KimiDeclarationId.Subtractable, KimiDeclarationId.Multipliable, KimiDeclarationId.Dividable, KimiDeclarationId.RemainderProvider];
        Assert.Equal(arithmetic.Select(x => c.Library.GetSymbol(x)!.Declaration), ancestors.Skip(2).Select(static x => x.Declaration));
        Assert.All(ancestors.Skip(2), x => Assert.Same(primitive.SelfSymbol, Assert.Single(x.Type!.Components).Symbol));
    }

    // IMPL 21.6 (OSF3a, OSF3b): Kimi.X86's interrupt frame and Contracts, the lang items an interrupt entry reads (InterruptEntries; the
    // frame its thunk's parameter), lie outside its `os == "none"` block, so every row's library (each row is x86-64) declares them.
    [Theory]
    [InlineData(KimiDeclarationId.InterruptFrame, "public struct InterruptFrame\nSelf is Copy\npublic let ip: u64\npublic let cs: u64\npublic let flags: u64\npublic let sp: u64\npublic let ss: u64")]
    [InlineData(KimiDeclarationId.InterruptHandler, "public contract InterruptHandler\nfunc handle(frame: ref/InterruptFrame)")]
    [InlineData(KimiDeclarationId.ErrorCodeHandler, "public contract ErrorCodeHandler\nfunc handle(frame: ref/InterruptFrame, code: u64)")]
    public void InterruptDeclarationShapesAreFixed(KimiDeclarationId id, string shape)
        => Assert.All(Libraries.Keys, target => Assert.Equal(shape, Shape(LibraryOf(target).Library.GetSymbol(id)!.Declaration)));

    // IMPL 21.6 (design C-457 C4): the none row's `#Intrinsic("InterruptEntry", m)` declarations name InterruptEntries' rows, each once,
    // and each row's Contract has its one requirement, `handle`, taking the frame and, where the row's Code holds, the error code.
    [Fact]
    public void EveryInterruptEntryMemberHasItsRow()
    {
        var c = LibraryOf("x86_64-unknown-none");
        var members = c.Library.RegisteredSymbols.ToArray().Where(static x => x.Definition.Id == IntrinsicId.InterruptEntry).ToArray();
        Assert.Equal([0, 1], members.Select(static x => InterruptEntries.Find(x.Definition.Member)).Order());
        foreach (var symbol in members)
        {
            var row = InterruptEntries.Row(InterruptEntries.Find(symbol.Definition.Member));
            var handle = c.Types.OwnRequirement(row.Contract)!;
            _ = c.Types.Signature(handle, null, -1, out var arity);
            Assert.Equal(("handle", row.Code ? 2 : 1), (handle.Name, arity));
        }
    }

    // IMPL 21.6: PlatformRows' rows are Platform's requirements in declaration order, each row's receiver whether its requirement takes
    // `self`, and each adapter's record is named by its requirement.
    [Fact]
    public void PlatformRowsArePlatformsRequirements()
    {
        var shape = Shape(Assert.IsType<ContractKoto>(Library.Value.Library.GetSymbol(KimiDeclarationId.Platform)!.Declaration));
        var requirements = shape.Split('\n').Where(static x => x.StartsWith("func ", StringComparison.Ordinal))
            .Select(static x => (x[5..x.IndexOf('(', StringComparison.Ordinal)], x.Contains("(self:", StringComparison.Ordinal)));
        Assert.Equal(requirements, PlatformRows.Rows.Select(static x => (x.Name, x.Receiver)));
        Assert.All(PlatformRows.Rows, static x => Assert.Equal("__kimi_platform_member_" + x.Name, x.Adapter.Name));
    }

    // Code generation addresses these records' stored Fields by name, in this order, and runs their drop; a record without Fields stays
    // zero-sized.
    [Theory]
    [InlineData("Storage.RefRemainder", "internal struct RefRemainder<E> {origin source}\ninternal let storage: Raw.Ref<E>{source}\ninternal var position: isize = 0\ninternal var count: isize")]
    [InlineData("Storage.UniqRemainder", "internal struct UniqRemainder<E> {origin source}\ninternal var storage: raw/E\ninternal var count: isize\ninternal let loan: Loan<uniq{source}/E>")]
    [InlineData("ArrayOwningIterator", "public struct ArrayOwningIterator<T>\nvar array: Storage.ArrayRepr<T>\nvar position: isize = 0\nvar count: isize\ndrop")]
    [InlineData("Storage.DictionaryRefRemainder", "internal struct DictionaryRefRemainder<K, V> {origin source}\ninternal let storage: raw/u8\ninternal var link: isize\ninternal var count: isize\ninternal let loan: Loan<ref{source}/(K, V)>")]
    [InlineData("Storage.DictionaryUniqRemainder", "internal struct DictionaryUniqRemainder<K, V> {origin source}\ninternal let storage: raw/u8\ninternal var link: isize\ninternal var count: isize\ninternal let loan: Loan<uniq{source}/(K, V)>")]
    [InlineData("Storage.DictionaryOwnedRemainder", "internal struct DictionaryOwnedRemainder<K, V>\ninternal var buffer: raw/(K, V)\ninternal var used: isize\ninternal var capacity: isize\ninternal var length: isize\ninternal var head: isize\ninternal var tail: isize\ninternal var free: isize\ndrop")]
    [InlineData("DictionaryStorage.Handle", "internal struct Handle\npublic var buffer: raw/u8\npublic var used: isize\npublic var capacity: isize\npublic var length: isize\npublic var head: isize\npublic var tail: isize\npublic var free: isize")]
    [InlineData("Storage.ArrayRepr", "internal struct ArrayRepr<T>\ninternal var data: raw/T\ninternal var length: isize\ninternal var capacity: isize")]
    [InlineData("Storage.SliceRepr", "internal struct SliceRepr<T>\ninternal var data: raw/T\ninternal var length: isize")]
    [InlineData("Storage.StringRepr", "internal struct StringRepr\ninternal var data: raw/u8\ninternal var length: isize\ninternal var releaseKind: u8")]
    [InlineData("Storage.InlineStorage", "internal struct InlineStorage<A>\ninternal var value: A")]
    [InlineData("Storage.FixedOwnedRemainder", "internal struct FixedOwnedRemainder<E, A>\ninternal var storage: InlineStorage<A>\ninternal var position: isize = 0\ninternal var count: isize\ndrop")]
    [InlineData("UniqSlice", "public struct UniqSlice<T> {origin source}\ninternal let storage: raw/T\ninternal let count: isize\ninternal let loan: Loan<uniq{source}/T>")]
    [InlineData("ResolvedRange", "public struct ResolvedRange\npublic let start: isize\npublic let end: isize")]
    [InlineData("FromEnd", "public struct FromEnd<T is PrimitiveInteger>\npublic let offset: T")]
    [InlineData("Range", "public struct Range<S is Position, E is Position>\npublic let start: S\npublic let end: E")]
    [InlineData("ClosedRange", "public struct ClosedRange<S is Position, E is Position>\npublic let start: S\npublic let end: E")]
    [InlineData("Start", "public struct Start")]
    [InlineData("End", "public struct End")]
    [InlineData("Loan", "public struct Loan<T>")]
    [InlineData("Wrapping", "public struct Wrapping<T is PrimitiveInteger>")]
    [InlineData("BufferFull", "public struct BufferFull")]
    [InlineData("WriteWindow", "public struct WriteWindow {origin source}\nlet state: raw/u8\nlet start: isize\npublic var written: isize\npublic var remaining: isize\nlet loan: Loan<uniq{source}/u8>")]
    [InlineData("Utf8Writer", "public struct Utf8Writer {origin target}\nlet destination: raw/u8\nlet dispatch: raw/u8\nlet kind: WriterDestination\nvar failed: bool\ninternal var hint: isize\nvar pending: raw/u8\nvar pendingLength: isize\nlet loan: Loan<uniq{target}/u8>")]
    [InlineData("Text.FixedBuffer", "public struct FixedBuffer {origin source}\nlet data: raw/u8\npublic let capacity: isize\npublic var length: isize\nvar validated: isize\nlet loan: Loan<uniq{source}/u8>")]
    [InlineData("Text.HeapBuffer", "public struct HeapBuffer\nvar data: raw/u8\npublic var capacity: isize\npublic var length: isize\nvar validated: isize\ndrop")]
    [InlineData("Text.Utf8Slice", "public struct Utf8Slice {origin source}\nlet value: Slice<u8>{source}")]
    [InlineData("Text.InvalidUtf8", "public struct InvalidUtf8")]
    // SPEC 6.3.6, 22.1: no Field initializer, so neither has a constructor; only the runtime creates a Boot (IMPL 21.6).
    [InlineData("Boot", "public struct Boot\npublic let directMapOffset: usize\npublic let regions: raw/raw/Boot.Region\npublic let regionCount: isize")]
    [InlineData("Boot.Region", "public struct Region\npublic let address: u64\npublic let length: u64\npublic let kind: u64")]
    public void RecordFieldsAreFixed(string path, string shape)
    {
        var c = Library.Value;
        var type = c.Binding.SelfType(Record(path).SymbolOf(c)!);
        var lines = new List<string> { Line(Record(path)) };
        for (var i = 0; i < AdtDef.Count(type); i++)
        {
            Assert.NotNull(AdtDef.FieldType(c.Types, type, i));
            lines.Add(Line(AdtDef.Field(type, i)));
        }

        if (AdtDef.Destructor(type) is not null)
        {
            lines.Add("drop");
        }

        Assert.Equal(shape, string.Join('\n', lines));
    }

    // SPEC 4.9.6, 15.6.6: a library Type's `drop` observes only what destroying the Type's arguments does (MirTypes.Observation), since these, all
    // the library Types with one, have no Origin of their own and state no premise on an argument, by which the body could call a member of it.
    [Theory]
    [InlineData("")]
    [InlineData("x86_64-unknown-linux-musl")]
    [InlineData("x86_64-unknown-none")]
    public void ADroppedLibraryTypeKnowsNothingOfItsArguments(string target)
    {
        var dropped = Within(LibraryOf(target).Library.Kotonoha.RootKoto).Where(static x => x.Members.Any(static m => m is FunctionKoto { IsDestructor: true })).ToArray();
        Assert.Equal(
            ["ArrayOwningIterator", "Storage.DictionaryOwnedRemainder", "Storage.FixedOwnedRemainder", "Text.HeapBuffer"],
            dropped.Select(Path).Order(StringComparer.Ordinal));
        Assert.All(dropped, static x => Assert.False(x.HasOriginHeader));
        Assert.All(dropped.SelectMany(static x => x.ConstraintNodes), static x => Assert.True(x.IsAssociatedConstraint || x.Left is IdentifierNameKoto { IdentifierName: "Self" }, x.ToString()));

        static IEnumerable<DeclarationContainerKoto> Within(DeclarationContainerKoto container) => container.NestedContainers.SelectMany(static x => Within(x).Prepend(x));
    }

    // SPEC 22.1: the compiler manages these representations, so their declarations store nothing.
    [Theory]
    [InlineData("Array")]
    [InlineData("Dictionary")]
    [InlineData("Slice")]
    [InlineData("Loan")]
    [InlineData("Wrapping")]
    public void ManagedRepresentationsStoreNothing(string path)
        => Assert.DoesNotContain(Record(path).Members, member => member is VariableKoto and not PropertyKoto { DeclarationKind: PropertyDeclarationKind.Computed or PropertyDeclarationKind.Requirement });

    // SPEC 15.2.4, 22.2.2: Transferable passes over the storage of exactly these standard Types, each a view or an iterator that holds a raw
    // pointer, an iterator through its Storage struct; what they store beside that is integers and a Loan of their own elements' borrow, so
    // the exemption hides raw pointers alone.
    [Fact]
    public void ExemptStorageHidesRawPointersAlone()
    {
        var c = Library.Value;
        var exempt = c.Library.RegisteredSymbols.ToArray().Where(static x => KimiLibraryCatalog.ExemptsRawStorage(x)).ToArray();
        Assert.Equal(
            ["ArrayIterator", "ArrayOwningIterator", "ArrayUniqIterator", "DictionaryIterator", "DictionaryOwningIterator", "DictionaryUniqIterator", "UniqSlice"],
            exempt.Select(static x => x.LibraryDeclaration.ToString()!).Order(StringComparer.Ordinal));
        foreach (var symbol in exempt)
        {
            var stored = Stored(c.Binding.SelfType(symbol)).ToArray();
            Assert.Contains(stored, static x => x.Semantics == SemanticsKind.Raw);
            Assert.All(stored, x => Assert.True(x.Semantics == SemanticsKind.Raw || x.IsInteger || x.Symbol?.LibraryDeclaration == KimiDeclarationId.Loan, $"{symbol.Name}: {x}"));
        }

        IEnumerable<BoundType> Stored(BoundType type) => Enumerable.Range(0, AdtDef.Count(type)).Select(i => AdtDef.FieldType(c.Types, type, i)!)
            .SelectMany(x => AdtDef.IsStruct(x) && x.Symbol?.LibraryDeclaration != KimiDeclarationId.Loan ? Stored(x) : [x]);
    }

    [Theory]
    [InlineData("Array<i32>", ConstraintProof.Proven)]
    [InlineData("Dictionary<i32, i32>", ConstraintProof.Proven)]
    [InlineData("Slice<i32>", ConstraintProof.Proven)]
    [InlineData("UniqSlice<i32>", ConstraintProof.Proven)]
    [InlineData("UniqSlice<rc/Shared>", ConstraintProof.Refuted)]
    [InlineData("ArrayIterator<i32>", ConstraintProof.Proven)]
    [InlineData("ArrayIterator<rc/Shared>", ConstraintProof.Refuted)]
    [InlineData("ArrayUniqIterator<i32>", ConstraintProof.Proven)]
    [InlineData("ArrayOwningIterator<i32>", ConstraintProof.Proven)]
    [InlineData("ArrayOwningIterator<rc/Shared>", ConstraintProof.Refuted)]
    [InlineData("DictionaryIterator<i32, i32>", ConstraintProof.Proven)]
    [InlineData("DictionaryUniqIterator<i32, i32>", ConstraintProof.Proven)]
    [InlineData("DictionaryOwningIterator<i32, i32>", ConstraintProof.Proven)]
    [InlineData("SliceIterator<i32>", ConstraintProof.Proven)]
    [InlineData("FixedArrayOwningIterator<i32, [3 of i32]>", ConstraintProof.Proven)]
    [InlineData("Boot", ConstraintProof.Refuted)]
    [InlineData("Text.HeapBuffer", ConstraintProof.Refuted)]
    [InlineData("Text.FixedBuffer", ConstraintProof.Refuted)]
    [InlineData("WriteWindow", ConstraintProof.Refuted)]
    [InlineData("Utf8Writer", ConstraintProof.Refuted)]
    public void TheLibrarysTypesAreTransferableByTheirStorage(string type, ConstraintProof expected)
        => Assert.Equal(expected, CompilationTestHelper.Transferable("struct Shared\n", type));

    // SPEC 15.3.5 (PLAN G3612): a shared iterator counts as storing a `Loan<ref{source}/T>` or a Slice, so it fits a shorter Origin of its elements, but not one
    // below an exclusive layer of theirs; an exclusive iterator, a `Loan<uniq{source}/T>`, fits none.
    [Theory]
    [InlineData("ArrayIterator<ref{#}/i32>", "")]
    [InlineData("SliceIterator<ref{#}/i32>", "")]
    [InlineData("DictionaryIterator<i32, ref{#}/i32>", "")]
    [InlineData("ArrayIterator<uniq{u}/ref{#}/i32>", "UnprovenOriginRelation_Kd")]
    [InlineData("ArrayUniqIterator<ref{#}/i32>", "UnprovenOriginRelation_Kd")]
    public void ASharedIteratorFitsAShorterElementOrigin(string type, string expected)
    {
        var given = type.Replace("#", "static", StringComparison.Ordinal);
        var source = $"func shorter{(type.Contains("{u}", StringComparison.Ordinal) ? " {origin u} " : string.Empty)}(it: {given}, y: ref/i32) -> {type.Replace('#', 'y')}{{it.source}} => it@move\npublic func main() => ()\n";
        Assert.Equal(expected, string.Join(' ', DiagnosticCorpus.Check(source).Diagnostics.Select(static x => x.Code)));
    }

    // SPEC 22.1: Case order is the tag (Some/Ok = 0, None/Err = 1) that lowering and the runtime construct and test; the
    // conditional Copy clause is each Type's Copy set.
    [Theory]
    [InlineData(KimiDeclarationId.Option, "public enum Option<T>\nSelf is Copy when T is Copy\nSome(T)\nNone")]
    [InlineData(KimiDeclarationId.Result, "public enum Result<T, E>\nSelf is Copy when T is Copy, E is Copy\nOk(T)\nErr(E)")]
    public void OptionAndResultCasesAreFixed(KimiDeclarationId id, string shape)
    {
        var symbol = Library.Value.Library.GetSymbol(id)!;
        var declaration = Assert.IsType<EnumKoto>(symbol.Declaration);
        Assert.Equal(shape, Shape(declaration));
        var ordinal = 0;
        foreach (var member in declaration.Members)
        {
            if (member is not SyntaxFormKoto form || HirTables.Symbol(form) is not { EnumCase: { } bound })
            {
                continue;
            }

            Assert.Same(symbol, bound.Owner);
            Assert.Equal(ordinal, bound.Ordinal);
            var payload = bound.Payload;
            var parameter = id == KimiDeclarationId.Option ? (ordinal == 0 ? 0 : -1) : ordinal;
            Assert.Equal(parameter < 0 ? 0 : 1, payload.Length);
            if (parameter >= 0)
            {
                Assert.Same(declaration.GenericParameterNodes[parameter].TypeOf(Library.Value), payload[0].TypeOf(Library.Value));
            }

            ordinal++;
        }

        Assert.Equal(2, ordinal);
    }

    // Layouts read at fixed offsets, each row by its reader: Utf8Writer's destination and dispatch by the kept runtime
    // (ErasedWriterRuntime.ll.in: __kimi_erased_reserve loads them), its hint at 16 by FunctionCodegenTest.Interpolation's Hint helper,
    // and its size and other offsets, which nothing reads at a fixed offset, are pinned because every adapter's generated size and
    // Field addresses follow them, so that a layout change is an explicit edit of this row; WriteWindow's by __kimi_erased_reserve
    // (written and remaining, in the Result's payload at byte 8); FixedBuffer's and HeapBuffer's equal Storage.BufferRepr's, as which
    // the library reads a window's state (Formatting.kimi, WriteWindow.commit, commitUtf8 and next).
    [Theory]
    [InlineData("Utf8Writer", 48, "destination", 0, "dispatch", 8, "hint", 16, "pending", 24, "pendingLength", 32, "kind", 40, "failed", 44)]
    [InlineData("Text.FixedBuffer", 32, "data", 0, "capacity", 8, "length", 16, "validated", 24)]
    [InlineData("Text.HeapBuffer", 32, "data", 0, "capacity", 8, "length", 16, "validated", 24)]
    [InlineData("WriteWindow", 32, "state", 0, "start", 8, "written", 16, "remaining", 24)]
    [InlineData("Storage.BufferRepr", 32, "data", 0, "capacity", 8, "length", 16, "validated", 24)]
    // IMPL 21.1.2, 21.6: Boot's by the runtime's boot template, which stores the loader's answers in its three Fields.
    [InlineData("Boot", 24, "directMapOffset", 0, "regions", 8, "regionCount", 16)]
    // IMPL 21.1.2, 21.6: Boot.Region's equals the loader's memory-map entry (three u64), which the loader writes and the program reads
    // through Boot.regions.
    [InlineData("Boot.Region", 24, "address", 0, "length", 8, "kind", 16)]
    public void RuntimeLayoutsAreFixed(string path, int size, params object[] offsets)
    {
        var (layout, type) = Layout(path);
        Assert.Equal(size, layout.Size);
        for (var i = 0; i < offsets.Length; i += 2)
        {
            Assert.Equal((int)offsets[i + 1], layout.FieldOffsets.Span[AdtDef.IndexOf(type, (string)offsets[i])]);
        }
    }

    // The kept runtime's routine is glue over the library's named layouts (plan Q5, B4's guard): __kimi_erased_reserve loads destination
    // and dispatch (R8-M18's lasting pair) and checks the window's written and remaining in the Result's payload at byte 8. Since R8-W2
    // b2-1 Text.writer's body stores the adapter (fail-before: __kimi_text_writer zeroed its size and stored destination, dispatch, kind).
    [Fact]
    public void RuntimeGlueMatchesTheNamedLayouts()
    {
        const string Source = """
            struct Value
                Self is Utf8Format
                public init() => ()
                public func format(self: ref/Self, writer: uniq/Utf8Writer) -> Result<(), BufferFull> => writer.write("word")
            var bytes = [4 of 0@u8]
            match Text.tryFormat(Value.init(), bytes@uniq)@move
                .Ok(let view) => Console.writeLine(view)
                .Err(_) => $abort("full")
            Console.writeLine(Text.toString(Value.init()))
            """;
        var ir = CompilationTestHelper.WriteIr(MinimalEmissionTest.Analyze(Source));
        var (writer, writerType) = Layout("Utf8Writer");
        var (window, windowType) = Layout("WriteWindow");
        int At(TypeLayout layout, BoundType type, string field) => layout.FieldOffsets.Span[AdtDef.IndexOf(type, field)];
        Assert.Equal(0, At(writer, writerType, "destination")); // Loaded at the adapter's address.
        foreach (var glue in new[]
        {
            $"  %destination = load ptr, ptr %writer, align 8\n  %functionp = getelementptr i8, ptr %writer, i64 {At(writer, writerType, "dispatch")}\n",
            $"  %writtenp = getelementptr i8, ptr %ret, i64 {8 + At(window, windowType, "written")}\n" +
                $"  %remainingp = getelementptr i8, ptr %ret, i64 {8 + At(window, windowType, "remaining")}\n",
        })
        {
            Assert.Contains(glue, ir, StringComparison.Ordinal);
        }

        // R8-W1c: the conversions are bodies, so no glue allocates a buffer or an adapter record.
        Assert.DoesNotContain("%buffer = alloca", ir, StringComparison.Ordinal);
    }

    // R8-S1 C1: a group with a wrong signature fails here, not at a use, and a new group needs its rows. The signature is the first
    // line before an expression body's `=>` (STYLE: a short single-item body). The row groups are every group but the receiver-only
    // ones, and no row names a receiver-only group (PLAN G776-b).
    [Fact]
    public void EachWitnessGroupDeclaresItsContractsRequirements()
    {
        var library = Library.Value.Library;
        Assert.Equal(Enum.GetValues<WitnessMembers>().Except(ReceiverOnlyGroups), WitnessRequirements.Select(static x => x.Group).Distinct());
        var fixedArray = Library.Value.Types.Intern(BoundTypeKind.FixedArray, null, SemanticsKind.Owner, [BoundType.I32], 2);
        foreach (var self in BoundType.Primitives.Values.Concat([fixedArray, BoundType.String, BoundType.Boolean, BoundType.Unit]))
        {
            Assert.All(Enum.GetValues<KimiDeclarationId>(), x => Assert.False(Binding.WitnessGroup(self, x) is { } row && ReceiverOnlyGroups.Contains(row.Members)));
        }

        foreach (var (group, contract, header) in WitnessRequirements)
        {
            var requirement = library.GetSymbol(contract)!.Contract!.OwnRequirement()!;
            var overloads = Declarations(library.Members(group)!, requirement.Name, true);
            Assert.Equal(header, Line(Assert.Single(overloads, static x => x is FunctionKoto { IsSpecialization: false })).Split(" => ", 2)[0]);
        }
    }

    // PositionSyntax functions construct `^x` and range syntax values (Binding.Ranges): one internal function per name.
    [Theory]
    [InlineData("fromEnd")]
    [InlineData("between")]
    [InlineData("from")]
    [InlineData("to")]
    [InlineData("all")]
    [InlineData("through")]
    [InlineData("upTo")]
    public void PositionSyntaxFunctionsAreUnique(string name)
    {
        var function = Assert.IsType<FunctionKoto>(Assert.Single(Declarations(Library.Value.Library.PositionSyntax!, name, true)));
        Assert.Equal(ModifierKind.Internal, function.Modifier);
        Assert.False(function.IsSpecialization);
        Assert.True(HasBody(function));
    }

    // A compilation without a source module, bound for a target (null: none), whose library is complete.
    private static Compilation BoundLibrary(string? target)
    {
        var c = Compilation.CreateForTest();
        Assert.True(target is null || c.Prepare(target));
        Assert.True(c.Bind().IsComplete, string.Join('\n', c.Binding.Issues));
        return c;
    }

    // The class's bound library of a target: "" the one without a target (windows-x64's selection), else the row's.
    private static Compilation LibraryOf(string target)
        => Libraries[target].Value;

    private static bool HasBody(Koto declaration)
        => declaration is FunctionKoto function && (function.Body is not null || function.ExpressionBody is not null);

    private static DeclarationContainerKoto Container(Koto declaration)
    {
        var parent = declaration.Parent;
        while (parent is not DeclarationContainerKoto)
        {
            parent = parent!.Parent;
        }

        return (DeclarationContainerKoto)parent;
    }

    private static string Path(DeclarationContainerKoto container)
        => container.IsRoot ? string.Empty : container.Parent is DeclarationContainerKoto { IsRoot: false } parent ? Path(parent) + "." + container.Name : container.Name;

    private static DeclarationContainerKoto Record(string path)
    {
        DeclarationContainerKoto container = Library.Value.Library.Kotonoha.RootKoto;
        foreach (var name in path.Split('.'))
        {
            container = Assert.Single(container.NestedContainers, x => x.Name == name);
        }

        return container;
    }

    // The same-named functions of a container, including those of its conditional conformance blocks, or its same-named
    // nested declarations, in source order (the order of catalog overload positions); an explicit specialization has no name
    // (SPEC 8.13.3), so it is none of them.
    private static List<Koto> Declarations(DeclarationContainerKoto container, string name, bool function)
    {
        var found = new List<Koto>();
        if (!function)
        {
            found.AddRange(container.NestedContainers.Where(x => x.Name == name));
            return found;
        }

        foreach (var member in container.Members)
        {
            Visit(member);
        }

        return found;

        void Visit(Koto node)
        {
            if (node is FunctionKoto { IsSpecialization: false } member && member.Name == name)
            {
                found.Add(member);
            }
            else if (node is SyntaxFormKoto { Akind: KotoKind.ConditionalConformance } conformance && conformance.Operands is [_, _, CodeBlockKoto block])
            {
                foreach (var item in block.Items)
                {
                    Visit(item);
                }
            }
        }
    }

    private static (TypeLayout Layout, BoundType Type) Layout(string path)
    {
        var type = Library.Value.Binding.SelfType(Record(path).SymbolOf(Library.Value)!);
        return (Library.Value.Layout.Of(type).Value!.Layout, type);
    }

    // The trimmed source line holding the node's start: a declaration header with its modifiers, or a Field.
    private static string Line(Koto node) => Lines(node, false)[0];

    // The header and its direct member lines, one level deeper, without comments or bodies.
    private static string Shape(Koto node) => string.Join('\n', Lines(node, true));

    // A body's pinned header (R8-W1b B2, W1c B1, W1c-2b): the declaration's first source lines, each trimmed, as many as the pin states:
    // its header, on one line or wrapped, then its clause lines (an origin relation, a constraint). The body's
    // statements follow the clauses at their depth, so the pin's own line count bounds what is read.
    private static string HeaderLines(Koto node, string header)
    {
        var text = node.CodeContext.SourceDocument!.SourceText;
        var lines = text.Split('\n').Skip(text.AsSpan(0, node.Span.Start).Count('\n')).Take(header.AsSpan().Count('\n') + 1);
        return string.Join('\n', lines.Select(static x => x.Trim()));
    }

    private static List<string> Lines(Koto node, bool members)
    {
        var text = node.CodeContext.SourceDocument!.SourceText;
        var lines = text.Split('\n');
        var index = text.AsSpan(0, node.Span.Start).Count('\n');
        var result = new List<string> { lines[index].Trim() };
        var indent = Indent(lines[index]);
        var child = -1;
        for (var i = index + 1; members && i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (line.Length == 0 || line.StartsWith("//", StringComparison.Ordinal))
            {
                continue;
            }

            var depth = Indent(lines[i]);
            if (depth <= indent)
            {
                break;
            }

            child = child < 0 ? depth : child;
            if (depth == child)
            {
                result.Add(line);
            }
        }

        return result;
    }

    private static int Indent(string line) => line.Length - line.TrimStart(' ').Length;

    private static void WithinTheSyntaxNestingLimit(Koto root)
        => Assert.InRange(SyntaxNestingTest.Depth(root), 0, SyntaxNesting.Limit);
}
