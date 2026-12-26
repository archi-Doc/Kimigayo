// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Numerics;
using System.Runtime.InteropServices;
using Kimi.Compiler.Mir;

namespace Kimi.Compiler.Backend;

// The module frame of ModuleCodegen (R5 package C 3.3, IMPL 21.4.2): the output form around the output roots, and the complete module
// through LlvmModuleText in the old generator's order: the header with the pooled constants, the runtime, the external declarations, the
// zero-sized symbol, the overflow declarations (the 128-bit ones after them), the memory declarations, the erased writer's kept runtime,
// the float formatting part, the 128-bit integer formatting part (R8-S2b2) and the Dictionary helpers, the storage byte primitives, the
// machine instruction routines (InstructionRows), the buffered definitions, the entry, the object runtime and the footer. The external
// declarations, the imports a definition calls (Import, DECISIONS R5-M89), the zero-sized symbol, the 128-bit overflow declarations
// (DECISIONS R5-M143), the memory declarations, the erased writer's kept runtime (R8-W1b), the float formatting part (R8-S2c), the
// 128-bit integer formatting part (R8-S2b2), the storage byte primitives (the nullable Alloc and the byte copy; DECISIONS R5-M92,
// R5-M145), the static shutdown part (LlvmModuleText.StaticShutdown), each machine instruction routine (Instruction) and the object
// runtime (DECISIONS R5-M110) are written only when a definition requested them (Request; package C 3.2's requests, DECISIONS R5-M87), the Dictionary helpers (ModuleCodegen.Dictionaries) before every
// definition (PD8). The entry calls its root through FunctionCodegen's one call writer (PD3): an
// Application's its startup root, a test build's each test root in catalog order inside the test runtime's entry (TestRuntime.WriteEntry;
// DECISIONS R5-M136), whose runtime is the template's test variant followed by the test runtime's routines (TestRuntime.Text, with the
// memory declarations it calls). After its root's call each entry runs shutdown (SPEC 22.4.3) where the module holds a slot it
// concerns (Shutdown): a test build's within the case, whose body is its startup body.
internal sealed partial class ModuleCodegen
{
    /// <summary>The zero-sized symbol, the home of every zero-sized local: one 16-aligned address (IMPL 21.1.3: a borrow of a zero-sized
    /// value holds a nonnull address aligned for it; package C row 10).</summary>
    internal const string ZeroSized = "__kimi_zero_sized";

    private const string ZeroSizedDefinition = "@" + ZeroSized + " = private unnamed_addr constant [1 x i8] zeroinitializer, align 16\n";

    private readonly List<FunctionAbi> cases = []; // A test build's test roots' signatures, in catalog order (Start), kept across Writes.
    private readonly Action<TextWriter, int> caseCall; // The test entry's call of a case's root, through the one call writer, then of
    // shutdown (in the entry, whose signature, void () without parameters, is RuntimeAbi.Start's: one function, begun once, Assemble).
    private readonly StringWriter helperText = new(System.Globalization.CultureInfo.InvariantCulture); // The helpers of the latest Write.
    private Needs needs; // The module parts the definitions of the latest Write requested.
    private ulong instructions; // The InstructionRows rows the definitions of the latest Write requested, one bit per row.

    /// <summary>The module parts a definition requests, which the frame writes only when requested.</summary>
    [Flags]
    internal enum Needs : ushort
    {
        /// <summary>None.</summary>
        None = 0,

        /// <summary>The memory intrinsics' declarations (LlvmModuleText.MemoryDeclarations), for a copy of a value in memory.</summary>
        Memory = 1,

        /// <summary>The zero-sized symbol's definition, for a zero-sized local's home.</summary>
        ZeroSized = 2,

        /// <summary>The storage byte primitives' definitions, the nullable Alloc and the byte copy (LlvmModuleText.TryAllocate, then
        /// LlvmModuleText.TransferBytes, as the old generator wrote them), for a Requested row's call (DECISIONS R5-M92, R5-M145).</summary>
        StorageBytes = 4,

        /// <summary>The object runtime (ObjectRuntime.WriteRuntime), for a descriptor, a clone or a runtime Type test (DECISIONS R5-M110).</summary>
        Objects = 8,

        /// <summary>The float formatting part (LlvmModuleText.FormatFloatRuntime: the FormatFloat routine and Ryu), for a FormatFloat call
        /// (its row's Requests; R8-S2c).</summary>
        FormatFloat = 16,

        /// <summary>The erased writer's kept runtime (LlvmModuleText.ErasedWriterRuntime: the reserve through an adapter's dispatch
        /// word), for an ErasedReserve call (its row's Requests).</summary>
        ErasedWriter = 32,

        /// <summary>The static shutdown part (LlvmModuleText.StaticShutdown), for a slot shutdown concerns (FunctionCodegen.Statics'
        /// Registered; SPEC 22.4.3), and its call in the module's entry, if any (Shutdown).</summary>
        Statics = 64,

        /// <summary>The 128-bit overflow intrinsics' declarations (LlvmModuleText.WideOverflowDeclarations), for a checked 128-bit operation
        /// (DECISIONS R5-M143).</summary>
        WideOverflow = 128,

        /// <summary>The 128-bit integer formatting part (LlvmModuleText.FormatInteger128Runtime: the FormatInteger128 routine and its
        /// division by ten), for a FormatInteger128 call (its row's Requests; R8-S2b2).</summary>
        FormatInteger128 = 256,
    }

    /// <summary>Gets the symbol the latest written module's start defines, its entry (IMPL 21.4.2, 21.5.2; the generation result's
    /// Entry, the Tatara plan's B7b7): main on the C path, else the row's entry symbol, a test build's included; null for a Library.
    /// Decided once, by the start the frame writes; no reader re-derives it from the libraries.</summary>
    internal string? Entry { get; private set; }

    /// <summary>Requests a module part for the module being written.</summary>
    /// <param name="need">The part.</param>
    internal void Request(Needs need) => this.needs |= need;

    /// <summary>Requests a member's machine instruction routine for the module being written (InstructionRows).</summary>
    /// <param name="member">The member a declaration's disposition names, if any.</param>
    /// <returns>The row's routine, or null when the member names no row.</returns>
    internal FunctionAbi? Instruction(string? member)
    {
        var index = InstructionRows.Find(member);
        if (index < 0)
        {
            return null;
        }

        this.instructions |= 1UL << index;
        return InstructionRows.Row(index).Routine;
    }

    // The complete module around the buffered definitions, in the row's frame, an Application's entry calling its startup root.
    private void Assemble(TextWriter output, FunctionAbi? start)
    {
        var frame = LlvmModuleText.Frame(this.row);
        var testRuntime = this.IsTestBuild ? Testing.TestRuntime.Text : null; // A test build's routines.
        LlvmModuleText.WriteHeader(output, frame, this.constants);
        LlvmModuleText.WriteRuntime(output, frame, testRuntime, this.PoisonsDeadStorage);
        LlvmModuleText.WriteExternals(output, frame, CollectionsMarshal.AsSpan(this.externals), testRuntime);
        if ((this.needs & Needs.ZeroSized) != 0)
        {
            output.Write(ZeroSizedDefinition);
        }

        output.Write(LlvmModuleText.OverflowDeclarations);
        if ((this.needs & Needs.WideOverflow) != 0)
        {
            output.Write(LlvmModuleText.WideOverflowDeclarations);
        }

        if ((this.needs & Needs.Memory) != 0)
        {
            output.Write(LlvmModuleText.MemoryDeclarations);
        }

        if ((this.needs & Needs.ErasedWriter) != 0)
        {
            output.Write(LlvmModuleText.ErasedWriterRuntime);
        }

        if ((this.needs & Needs.FormatFloat) != 0)
        {
            output.Write(LlvmModuleText.FormatFloatRuntime);
        }

        if ((this.needs & Needs.FormatInteger128) != 0)
        {
            output.Write(LlvmModuleText.FormatInteger128Runtime);
        }

        output.Write(this.helperText.GetStringBuilder());

        if ((this.needs & Needs.StorageBytes) != 0)
        {
            output.Write(LlvmModuleText.TryAllocate);
            output.Write(LlvmModuleText.TransferBytes);
        }

        if ((this.needs & Needs.Statics) != 0)
        {
            output.Write(LlvmModuleText.StaticShutdown);
        }

        this.WriteInstructions(output);
        output.Write(this.functions.GetStringBuilder());
        output.Write(this.platformText.GetStringBuilder()); // The platform part (ModuleCodegen.Platform), empty on a hosted row.
        this.Entry = null;
        if (start is not null)
        {
            this.Entry = this.WriteStart(output, frame, start);
        }
        else if (this.IsTestBuild)
        {
            this.bodies.BeginFrameFunction(output, RuntimeAbi.Start);
            Testing.TestRuntime.WriteEntry(output, this.Tests, this.row.EntrySymbol, this.caseCall);
            this.Entry = this.row.EntrySymbol;
        }

        if ((this.needs & Needs.Objects) != 0)
        {
            ObjectRuntime.WriteRuntime(output);
        }

        output.Write(frame.Footer);
    }

    // The requested machine instruction routines (InstructionRows), each once in row order: its routine's definition (`alwaysinline`,
    // Abi.Flags.Inline), whose entry block calls its template under its constraints and the one suffix (InstructionRows.Clobbers) over its
    // operands, the parameters after its result slot, if any, then returns the asm's result (InstructionRow.Result), or, for a routine
    // with a result slot, stores it there in one store and returns void.
    private void WriteInstructions(TextWriter output)
    {
        for (var set = this.instructions; set != 0; set &= set - 1)
        {
            var row = InstructionRows.Row(BitOperations.TrailingZeroCount(set));
            var routine = row.Routine;
            var first = routine.ResultSlot ? 1 : 0;
            output.Write(routine.GetDefinition(exported: false));
            output.Write("entry:\n");
            output.Write(row.Result != "void" ? "  %r = call " : "  call ");
            output.Write(row.Result);
            output.Write(" asm sideeffect \"");
            output.Write(row.Template);
            output.Write("\", \"");
            output.Write(row.Constraints);
            output.Write(row.Constraints.Length == 0 ? string.Empty : ",");
            output.Write(InstructionRows.Clobbers);
            output.Write("\"(");
            for (var i = first; i < routine.Parameters.Length; i++)
            {
                output.Write(i == first ? string.Empty : ", ");
                output.Write(routine.Parameters[i].Type);
                output.Write(" %");
                output.Write(routine.Parameters[i].Name);
            }

            output.Write(")\n");
            if (routine.ResultSlot)
            {
                output.Write("  store ");
                output.Write(row.Result);
                output.Write(" %r, ptr %");
                output.Write(routine.Parameters[0].Name);
                output.Write('\n');
            }

            output.Write("  ret ");
            output.Write(routine.Result);
            output.Write(routine.Result != "void" ? " %r\n}\n" : "\n}\n");
        }
    }

    // The start (IMPL 21.4.2, 21.5.2): on the C path, a module whose Libraries hold its row's C runtime (Require), main, which the C
    // runtime's startup calls after initializing the C library and whose 0 its exit returns, running the C library's exit handlers;
    // otherwise the row's layer's start form, its module asm defining the entry, if any, then its start routine (the entry itself,
    // exported, or the body the asm calls, internal), which exits with 0. Either calls the layer's routines before the startup body (the
    // frame's StartCalls), then the startup body, which takes no parameter (Binding's startup check), then shutdown (Shutdown). Returns the
    // entry the start defines (Entry).
    private string WriteStart(TextWriter output, LlvmModuleText.ModuleFrame frame, FunctionAbi startup)
    {
        var main = this.row.CRuntime is { } runtime && this.Requires(runtime);
        var routine = main ? RuntimeAbi.Main : frame.Layer.Start;
        if (!main)
        {
            output.Write(frame.Layer.StartAssembly);
        }

        output.Write(routine.GetDefinition(exported: main || frame.Layer.Start.Name == this.row.EntrySymbol));

        output.Write("entry:\n");
        output.Write(frame.StartCalls);
        this.bodies.BeginFrameFunction(output, routine);
        _ = this.bodies.WriteEntryCall(startup, default);
        this.Shutdown();
        if (main)
        {
            output.Write("  ret i32 0\n}\n");
            return RuntimeAbi.Main.Name;
        }

        output.Write("  call void @");
        output.Write(RuntimeAbi.Exit.Name);
        output.Write("(i32 0)\n  unreachable\n}\n");
        return this.row.EntrySymbol;
    }

    // SPEC 22.4.3: the call of shutdown after the startup body's, or a test case's, in the entry the frame is writing, where the module
    // holds a slot shutdown concerns.
    private void Shutdown()
    {
        if ((this.needs & Needs.Statics) != 0)
        {
            this.bodies.WriteShutdown();
        }
    }

    // The output form (IMPL 21.4.2) around the output roots: an Application's entry calls its startup root; a Library has none; a test
    // build's is the test runtime's entry, which calls each test root, in the catalog's case order as the generation entry gives the roots,
    // under its signature: a Test body takes no parameter and returns Unit, so another signature is a broken contract at the root's subject.
    // On a row whose program supplies its platform, the platform part (ModuleCodegen.Platform): an Application's roots are its startup
    // body, then its witnesses' in PlatformRows' order (positional, as OutputRoots gives them), over which it defines the adapters
    // (PlatformAdapters); a Library has none and declares them (PlatformDeclarations). False for an Application whose startup root has no
    // signature while nothing explains it: a broken contract without a subject.
    private bool Start(MirProgram program, InstanceCollector collector, in StartupResult startup, ReadOnlySpan<int> roots, out FunctionAbi? entry)
    {
        entry = null;
        this.platformText.GetStringBuilder().Clear();
        if (this.IsTestBuild)
        {
            this.cases.Clear();
            foreach (var root in roots)
            {
                var signature = this.Signature(root); // Null after its record.
                if (signature is { Result: "void", Parameters.Length: 0 })
                {
                    this.cases.Add(signature);
                }
                else if (signature is not null)
                {
                    this.Report(DiagnosticCode.InternalInvariant_Kd, collector.Subject(root, program.Body(this.set.Items[root].BodyOrdinal), default));
                }
            }

            this.Request(Needs.Memory); // The test runtime copies the temporary directory's text (llvm.memcpy).
            return true;
        }

        if (startup.OutputKind == OutputKind.Library)
        {
            this.PlatformDeclarations();
            return true;
        }

        // On a row whose program supplies its platform, the adapters call the witnesses' items (Witnesses: roots 1 to 6, in PlatformRows'
        // order); an Application there without a platform (Binding's startup check refuses it) is a broken contract without a subject.
        if (this.row.ProgramPlatform && startup.Platform is null)
        {
            return false;
        }

        entry = roots[0] < this.signatures.Length ? this.signatures[roots[0]] : null;
        this.PlatformAdapters();
        return entry is not null || this.Records.Count != 0;
    }
}
