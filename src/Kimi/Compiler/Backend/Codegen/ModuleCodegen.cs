// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// ModuleCodegen (R5 plan C0b1, K11, C3a, C5b, C9b, package C 3.3 and 3.9, design 2 2.3 and 2.12; DECISIONS R5-M65, R5-M77, R5-M89, R5-M104),
// one per Compilation.
// Responsibility: one module of a program version from its checked set: every Generated item in admission order, a body item written by
// FunctionCodegen as __kimi_f<item> under its signature (Abi.Of, internal convention), which this owner gives from the item's own body,
// and for a platform witness its mark (Abi.Flags.PlatformMember, from the Write's witnesses), to its definition and every call
// (Signature), a called #LibraryImport function's C signature under the row's C convention and its
// declaration (Import), the native libraries the module requires, the library and Kind of every validated #LibraryImport, called or not,
// one per library, then the row's C runtime when any is required (Libraries; SPEC 22.6: resolved when the program is built; moved here
// from the toolchain's publication, R9-B1; IMPL 21.5.2), the output form around the output roots (IMPL 21.4.2, 21.5.2: an Application's
// start calls its startup root and exits with 0, through main on the C path, a Library has no entry, a
// test build's is the test runtime's, which runs the case the runner selects, each test root called in catalog order; DECISIONS R5-M136;
// on a row whose program supplies its platform, IMPL 21.6, the platform storage and one adapter per Platform requirement over its
// witness, the roots after the startup body, or the adapters' declarations without a platform) and
// the module frame through LlvmModuleText in the old generator's order (header with the pooled constants, runtime, the called imports'
// declarations, overflow declarations, the requested machine instruction routines (InstructionRows), functions, entry, footer); a row
// per item kind and output form: DropGlue
// (__kimi_drop<item>, written by FunctionCodegen by its Type's row, DropGlue.Row: a string's (R5-M78), a struct's, Tuple's, enum's or fixed
// array's (R5-M95), a Closure environment's (R5-M102), an erased function's (R5-M104), an owning handle's (R5-M112), an Array's (R5-M121), a
// Dictionary's (R5-M124)),
// ClosureErasure and ItemAdapter (__kimi_erase<item>, its entry under its target Function Type's erased signature, its table and its
// heap environment's release, written by FunctionCodegen; R5-M108), the Builtin shims
// (__kimi_builtin<item>, a comparison's or an arithmetic operation's function under its requirement's signature,
// Shim, written by FunctionCodegen.Shims; R5-M126), the property witnesses (__kimi_witness<item>, a standard property witness's
// function under its key's signature, Shim, written by FunctionCodegen.Shims; R5-M141), K8's ObjectDescriptor items (the module's runtime
// identities, a descriptor's constants, payload destructor and factory through ObjectRuntime, ModuleCodegen.Objects; R5-M110), VTable
// items, whose text is their descriptors' virtual tables (R5-M114), and InterruptEntry items (__kimi_f<item>, the x86_intrcc thunk of an
// interrupt entry under its variant's signature, Thunk, written by FunctionCodegen.Entries; IMPL 21.6).
// Inputs: the program the generation gate passed (validated, analyzed and accepted); the instance collector's checked set, marked from the
// output roots the generation entry gives (K package 4.10), TypeOf and location rule (K package 4.9); the compilation's Layout and runtime
// location texts (Compilation.Locations); the startup selection; the test catalog, a test build's cases, identity and verification site
// numbers (Compilation.Tests, discovered for the version; DECISIONS R5-M136); Binding's validated #LibraryImport declarations
// (Binding.LibraryImports), whose called ones it declares and whose libraries it requires; the compilation's target row (TargetProfile),
// whose module frame (LlvmModuleText.Frame) every Write writes: a constructor input, as the Layout is the target's, since the generator
// is made after the Binding and Prepare refuses after parsing and after the Binding, so one generator sees one triple; whether the module
// is a checking build, which overwrites dead storage (PoisonsDeadStorage), the compilation's, handed over before each Write.
// Output: the complete module written to the caller's writer with what it states for its link (Externals, Libraries, RuntimeImports,
// Entry; R9-B1), which are
// the module's only after a Write that returned true, until the next Write: a failed Write leaves nothing readable (Externals holds its
// partial list, Libraries the previous module's), since the generation entry publishes them only for a written module
// (Compilation.Generated) and a read there without one is a broken contract; or nothing and the Records of why: InternalInvariant_Kd at a broken input
// contract, an inexact body reaching FunctionCodegen.Write among them (DECISIONS R5-M96, R5-M185); no record only for a broken contract
// without a subject (an Application's startup that is no generated root, or an Application without a platform on a row whose program
// supplies its platform), which the caller records. The caller publishes each record keyed by its location (DECISIONS R5-M65). The entry's
// call and each adapter's go through FunctionCodegen's one call writer (DECISIONS R5-M89).
// Invariants: generation runs over every item, so every gap is recorded (SPEC 23.1.2), and the buffered text is discarded when any
// record was made; deterministic (admission order, item-indexed names); each item's and unnamed signature is reused while Abi.Matches holds
// and every buffer is kept, so a warm module allocates nothing; a request naming an item outside Generated (Requested: its Signature, Glue,
// Ensure, Shim, Adapter, Thunk, Factory or Row) is a broken contract, InternalInvariant_Kd at the item's site.
// Must not decide acceptance (the gate) or what is generated (the generation entry's mark), read syntax or HIR, write a
// partial module, use LINQ, Supports* or catch-alls, or do file I/O but through the caller's writer (it reads embedded templates), whose
// I/O exceptions are therefore the output's (DECISIONS R5-M169); a broken contract it throws is the command's fault.
// Files: the items and the records (this file); the body, glue, Builtin, ensure and virtual slot signatures and the signature caches
// (ModuleCodegen.Signatures.cs), the called imports' C signatures and declarations and the required libraries (ModuleCodegen.Imports.cs),
// the common Function values' entries (ModuleCodegen.Erasures.cs), the interrupt entries' signatures (ModuleCodegen.Entries.cs), the
// object descriptors with their virtual tables (ModuleCodegen.Objects.cs), and the Dictionary rows' routines and helpers
// (ModuleCodegen.Dictionaries.cs); the module frame and the output form (ModuleCodegen.Frame.cs), and its platform part: the storage, the
// adapters and their declarations and the witnesses (ModuleCodegen.Platform.cs).

using System.Globalization;
using Kimi.Compiler.Mir;

namespace Kimi.Compiler.Backend;

/// <summary>Writes the LLVM module of a program version's checked set (R5 package C 3.3).</summary>
internal sealed partial class ModuleCodegen
{
    private readonly StringWriter functions = new(CultureInfo.InvariantCulture); // The definitions, buffered until the module is complete.
    private readonly LlvmConstantPool constants = new();
    private readonly HashSet<Problem> reported = new();
    private readonly FunctionCodegen bodies;
    private readonly TyCtxt types; // Its erasure and Copy proofs, which the object descriptors read (ModuleCodegen.Objects), and a
    // specialization's original, whose ABI its body keeps (Signature).
    private readonly IReadOnlyList<LibraryImport> imports; // Binding's validated #LibraryImport declarations (F2b).
    private readonly TargetProfile row; // The compilation's target row, whose module frame every Write writes (Assemble).
    private readonly List<ExternalFunction> externals = []; // The imports the latest Write's definitions call, one per symbol (Import).
    private int writes; // The number of Writes.
    private CheckedSet set = null!; // The checked set of the latest Write.
    private MirProgram program = null!; // The program of the latest Write.
    private InstanceCollector collector = null!; // The collector of the latest Write.

    /// <summary>Initializes a new instance of the <see cref="ModuleCodegen"/> class.</summary>
    /// <param name="layout">The layout of the compilation's Types.</param>
    /// <param name="locations">The compilation's runtime location texts.</param>
    /// <param name="types">The compilation's Type context, which FunctionCodegen's case views read.</param>
    /// <param name="imports">Binding's validated <c>#LibraryImport</c> declarations, kept current across its passes.</param>
    /// <param name="tests">The compilation's test catalog, which a test build's discovery fills.</param>
    /// <param name="row">The compilation's target row, a row of the target table, whose module frame every Write writes.</param>
    internal ModuleCodegen(Layout layout, SourceLocationTable locations, TyCtxt types, IReadOnlyList<LibraryImport> imports, Testing.TestCatalog tests, TargetProfile row)
    {
        (this.Layout, this.Locations, this.types, this.imports, this.Tests, this.row) = (layout, locations, types, imports, tests, row);
        this.importConvention = ImportConvention(row);
        this.bodies = new(this, types);
        this.caseCall = (output, index) =>
        {
            this.bodies.BeginFrameFunction(output, RuntimeAbi.Start);
            _ = this.bodies.WriteEntryCall(this.cases[index], default);
        };
    }

    /// <summary>Gets the layout of the compilation's Types.</summary>
    internal Layout Layout { get; }

    /// <summary>Gets the runtime location texts (SPEC 22.5.1) a runtime routine receives.</summary>
    internal SourceLocationTable Locations { get; }

    /// <summary>Gets the test catalog: a test build's cases and identity, and the numbers of its verification sites (TestCatalog.SiteOf).</summary>
    internal Testing.TestCatalog Tests { get; }

    /// <summary>Gets a value indicating whether the latest <see cref="Write"/> writes a test build, whose runtime is the test runtime and
    /// whose code reports its phases (FunctionCodegen.Phases).</summary>
    internal bool IsTestBuild { get; private set; }

    /// <summary>Gets or sets a value indicating whether a <see cref="Write"/> writes a checking build, whose code overwrites storage when it
    /// ends (FunctionCodegen.Frame, LlvmModuleText.Poison): the compilation's, which hands it over before each Write.</summary>
    internal bool PoisonsDeadStorage { get; set; }

    /// <summary>Gets the module's private UTF-8 constants, which the header defines.</summary>
    internal LlvmConstantPool Constants => this.constants;

    /// <summary>Gets the records of the latest <see cref="Write"/>, one per code and subject.</summary>
    internal List<Problem> Records { get; } = [];

    /// <summary>Writes the module of a program version, or records why not.</summary>
    /// <param name="program">The program the generation gate passed.</param>
    /// <param name="collector">The collector of its checked set, marked from the output roots.</param>
    /// <param name="startup">The startup selection.</param>
    /// <param name="roots">The output roots: an Application's startup item, a test build's tests or a Library's roots.</param>
    /// <param name="output">The caller's writer, written only when the module is complete.</param>
    /// <returns>Whether the module was written.</returns>
    internal bool Write(MirProgram program, InstanceCollector collector, in StartupResult startup, ReadOnlySpan<int> roots, TextWriter output)
    {
        this.Records.Clear();
        this.reported.Clear();
        this.needs = Needs.None;
        this.instructions = 0;
        this.constants.Clear();
        this.functions.GetStringBuilder().Clear();
        this.helperText.GetStringBuilder().Clear();
        this.externals.Clear();
        (this.set, this.program, this.collector, this.writes) = (collector.Set, program, collector, this.writes + 1);
        this.Prune();
        this.IsTestBuild = startup.Kind == StartupKind.Test;
        this.Witnesses(startup, roots);
        this.Number();
        for (var item = 0; item < this.set.Items.Length; item++)
        {
            if (this.set.IsGenerated(item))
            {
                this.Item(program, collector, item);
            }
        }

        if (!this.Start(program, collector, startup, roots, out var start) || this.Records.Count != 0)
        {
            return false;
        }

        this.Require();
        this.Assemble(output, start);
        this.DeclareRuntime();
        return true;
    }

    /// <summary>Records a broken input contract at its subject, once per code and subject.</summary>
    /// <param name="code">The code, InternalInvariant_Kd.</param>
    /// <param name="subject">The located subject.</param>
    internal void Report(DiagnosticCode code, SourceRef subject)
    {
        if (this.reported.Add(new(code, subject)))
        {
            this.Records.Add(new(code, subject));
        }
    }

    // An item by its kind's row: a body item, a glue, an adapter and an interrupt entry's thunk through FunctionCodegen, a Builtin or
    // PropertyWitness shim, a descriptor through ObjectRuntime, a VTable as its descriptor's table, an Import as its callers' declaration;
    // MonoKind has no other member.
    private void Item(MirProgram program, InstanceCollector collector, int item)
    {
        var entry = collector.Set.Items[item];
        switch (entry.Key.Kind)
        {
            case MonoKind.Body:
                this.bodies.Write(program, collector, item, this.functions);
                return;
            case MonoKind.DropGlue:
                this.bodies.WriteGlue(collector, item, this.functions);
                return;
            case MonoKind.ClosureErasure or MonoKind.ItemAdapter:
                this.bodies.WriteAdapter(collector, item, this.functions);
                return;
            case MonoKind.InterruptEntry:
                this.bodies.WriteThunk(collector, item, this.functions); // Its thunk (FunctionCodegen.Entries; IMPL 21.6).
                return;
            case MonoKind.Builtin or MonoKind.PropertyWitness:
                this.bodies.WriteShim(collector, item, this.functions); // Its shim's function (FunctionCodegen.Shims; R5-M126, R5-M141).
                return;
            case MonoKind.ObjectDescriptor:
                this.Descriptor(item);
                return;
            case MonoKind.VTable:
                return; // Its text is its descriptor's virtual table (ModuleCodegen.Objects' Table; R5-M114).
            case MonoKind.Import:
                return; // Its text is the declaration its first call requests (ModuleCodegen.Import; R5-M89).
            default:
                throw new InvalidOperationException($"The mono item kind {entry.Key.Kind} has no code generation row.");
        }
    }
}
