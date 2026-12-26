// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Statics (R5 plan C7b, package C 3.3 and 3.7; SPEC 22.4.3, 22.4.4, 22.5.1, 22.5.2; DECISIONS R5-M106), FunctionCodegen's static slots.
// Responsibility: a static's slot and its accesses. One slot per StaticInit item, the static's storage key (the collector's item identity,
// which DECISIONS R4-M103 makes P42's static slot key): @__kimi_static<item> in the Layout of the StaticInit's result Type and its state
// @__kimi_static<item>_state, an i8 of SPEC 22.4.3's four states (StaticState), written after the StaticInit's function with the slot's
// ensure function @__kimi_static<item>_ensure (ModuleCodegen.Ensure). A Scalar's StaticInit whose block 0 holds only storage markers and
// one _0 = Use(Const), then Return (ConstantOf, package C 3.7's fold), is that constant instead: its slot starts with it, spelled as an
// operand's constant (Constant), an internal global when the static can be set, whose reads load it, and else an internal constant, never
// unnamed_addr, as each static is one Place whose address a Borrow shows (SPEC 22.4.4), with no state, ensure function or function
// (package C 3.3). A slot shutdown concerns
// (Registered; SPEC 22.4.3) has two more: its link @__kimi_static<item>_link and its finish function @__kimi_static<item>_finish
// (WriteFinish), which the module's static shutdown part (LlvmModuleText.StaticShutdown) chains and calls. A staticEnsure (the StaticEnsure
// row's Ensure writer) of a slot that is not a constant reads the state inline and, unless Initialized, calls the ensure function with the
// access's location (SPEC 22.5.1: the Place expression's start, or a caller-location body's received location, DECISIONS R5-M93). A static
// Place's root is the slot its body's staticEnsures of that static target (StaticSlots, StaticAddress).
// Inputs: the item, its body and the collector's targets (a staticEnsure's StaticInit item, InstanceCollector.Static); the Layout; the
// StaticInit's signature (ModuleCodegen.Signature) and its slot's ensure function's.
// Outputs: the slot's, state's and ensure function's definitions, a registered slot's link and finish function, or the constant slot; an
// access's state test and call; the entry's call of shutdown (WriteShutdown).
// Invariants: the ensure function runs when the access found another state than Initialized. A registered slot's first Aborts with
// KIMI_E_STATIC_SHUTDOWN once shutdown began (RuntimeAbi.StaticsOpen): the slot is Finished then, or has not started and its value would
// never be destroyed; no registered slot is Initializing there, since the startup body ended. Then it Aborts with KIMI_E_STATIC_CYCLE when
// the slot has started (state != Not started: Initializing), both at the location it received, else marks it Initializing, calls the
// StaticInit into the slot and marks it Initialized (SPEC 22.4.3), in a test build the call in the initialization phase
// (FunctionCodegen.Phases; DECISIONS R5-M137), and registers it then, so the chains hold the slots in the order they became Initialized.
// Only the finish function stores Finished, before the destruction, so an Initialized slot's accesses never read whether shutdown began. No
// address of a state is stored in memory: LLVM then knows that no store through a pointer changes a state, and moves its test out of a loop.
// A slot's value is read, written and destroyed only through the place writer, these stores and its Type's glue; a warm write allocates
// nothing.
// Must not decide which statics are generated: the StaticStorage capability row (DECISIONS R5-M82) refuses the others at check. A
// staticEnsure without a StaticInit target and two slots for one static (P42's keys) are broken contracts: InternalInvariant_Kd; the
// validator checks that a static Place's body ensures it (MirBuilder.Places' contract, G191).

using Kimi.Compiler.Mir;
using Kimi.Testing;
using static Kimi.Compiler.Backend.LlvmModuleText;

namespace Kimi.Compiler.Backend;

/// <summary>Writes the static slots and their accesses (R5 package C 3.7).</summary>
internal sealed partial class FunctionCodegen
{
    private static readonly TypeLayout StateLayout = Layout.Row(BoundType.Primitives["u8"]).Layout; // A slot's state, an i8.
    private static readonly Site Accessed = new(new('p', 0), new('p', 1)); // An ensure function's location, its own parameters a0 and a1.
    private int[] statics = []; // By static of the body being written, the StaticInit item its staticEnsures target, or -1.

    // SPEC 22.4.3's slot states, a state's stored values.
    private enum StaticState : byte
    {
        NotStarted,
        Initializing,
        Initialized,
        Finished, // A registered slot's alone, from the moment shutdown destroys it.
    }

    /// <summary>Writes the call of shutdown (SPEC 22.4.3) after a root's call in the function the frame began (BeginFrameFunction), in a
    /// test build in the shutdown phase (FunctionCodegen.Phases).</summary>
    internal void WriteShutdown()
    {
        this.Open(TestRuntime.Phase.Shutdown);
        _ = this.WriteCall(RuntimeAbi.StaticsShutdown, []);
        this.Close();
    }

    // The constant of a Scalar's StaticInit body whose block 0 holds only storage markers and one _0 = Use(Const), then Return (the fold),
    // its index; -1 for any other body. A slot of another Type keeps its state whatever its value, since shutdown may finish it (SPEC
    // 22.4.3: the Type decides; a string constant is one MIR constant).
    private int ConstantOf(MirBody body)
    {
        if (!this.typeContext.Settled(body.Locals[0].Type!).IsScalar)
        {
            return -1;
        }

        var block = body.Blocks[0];
        var constant = -1;
        foreach (var statement in body.Statements.Slice(block.Start, block.Count))
        {
            if (statement.Kind is MirStatementKind.StorageLive or MirStatementKind.StorageDead)
            {
                continue;
            }

            if (constant >= 0 || statement is not { Kind: MirStatementKind.Assign, Place: { Root: 0, Projection: 0 }, Rvalue.Kind: MirRvalueKind.Use } ||
                body.Operands[statement.Rvalue.Start] is not { Kind: MirOperandKind.Const } operand)
            {
                return -1;
            }

            constant = operand.Arg;
        }

        return block.Terminator.Kind == MirTerminatorKind.Return ? constant : -1;
    }

    // A StaticInit item: its constant slot when it folds, else its function, then its slot, state and ensure function.
    private void WriteStatic()
    {
        if (this.ConstantOf(this.body) is >= 0 and var constant)
        {
            this.Fold(this.body.Consts[constant]);
        }
        else if (this.Define() is { } initializer)
        {
            this.WriteStorage(initializer);
        }
    }

    // A folded StaticInit's slot, its value spelled as the operand's (Constant): a global when the static can be set, which is written
    // (SPEC 22.4.3), else a constant; never unnamed_addr, as the slot is its static's one Place (SPEC 22.4.4). Its Type is a Scalar
    // (ConstantOf), whose constant Constant writes, so a Const it writes no value of is a broken contract.
    private void Fold(in MirConst constant)
    {
        if (this.Representation(this.body.Locals[0].Type) is not { } lowering)
        {
            return; // A broken contract, recorded.
        }

        if (!this.Constant(constant, out var value) || lowering.Layout.Size == 0)
        {
            this.Report(DiagnosticCode.InternalInvariant_Kd, default);
            return;
        }

        var output = this.output;
        this.WriteValue(new('v', this.item));
        output.Write(this.body.Key.Decl!.Property!.Setter.IsPresent ? " = internal global " : " = internal constant ");
        output.Write(lowering.Layout.StorageType);
        output.Write(' ');
        this.WriteValue(value);
        output.Write(", align ");
        WriteNumber(output, lowering.Layout.Alignment);
        output.Write('\n');
    }

    // SPEC 22.4.3: the glue of the item's slot when shutdown concerns it (the slot is registered), else -1: the one place that asks. Shutdown
    // passes over a slot exactly when OwnedOrigins(T) of its Type T is empty and T is a Scalar, Unit, Never or a Function Item Type, or a
    // struct, enum, Tuple, fixed array or concrete Closure without a `drop` whose bases, stored Fields, payloads, components, elements and
    // captures are all of such Types. Of the Types InstanceCollector.CheckStatic accepts, a Scalar and one with destruction work, that is the
    // Type with no glue, so the StaticInit's glue target answers (InstanceCollector.Replay: its first, before every site). A Type that
    // shutdown concerns without destruction work (a stored borrow, a raw pointer, `[0 of string]`) comes with its row there and is asked
    // here (PLAN P42, S-3).
    private int Registered() => this.collector.Set.Targets(this.item) is [{ At.Index: < 0 } glue, ..] ? glue.Item : -1;

    // A StaticInit item's slot, zero until initialized, its state, Not started, and its ensure function (SPEC 22.4.3; the Invariants above):
    // a registered slot's test of shutdown, the state test and the cycle's Abort at the location received, through LlvmScalarText's failure
    // block, then the StaticInit's call into the slot (its result slot, or its value stored) between the Initializing and Initialized
    // stores, and a registered slot's registration in its phase, `var` slots' (one that can be set, SPEC 11.1) or `let` slots'.
    private void WriteStorage(FunctionAbi initializer)
    {
        var output = this.output;
        var item = this.item;
        var lowering = this.slots[0].Value;
        var glue = this.Registered();
        this.WriteGlobal(new('v', item), lowering.Layout, "zeroinitializer");
        this.WriteGlobal(new('w', item), StateLayout, "0");
        (this.abi, this.next, this.window) = (this.module.Ensure(item), 0, -1);
        output.Write(this.abi.GetDefinition(exported: false));
        output.Write("entry:\n");
        if (glue >= 0)
        {
            _ = this.WriteCall(RuntimeAbi.StaticsOpen, [Accessed.Text, Accessed.Length]);
        }

        var state = this.LoadAt(new('w', item), StateLayout);
        var id = this.next++;
        Name(output, "  %started", id);
        output.Write(" = icmp ne i8 ");
        this.WriteValue(state);
        output.Write(", ");
        WriteNumber(output, (int)StaticState.NotStarted);
        output.Write('\n');
        LlvmScalarText.WriteFailure(output, "%started", AbortReasons.StaticCycle, this.Failure(id, Accessed, stackalloc char[3 * SpellingLength]));
        this.StoreAt(new('w', item), StateLayout, new('\0', (int)StaticState.Initializing));
        this.Open(TestRuntime.Phase.Initialization);
        if (this.WriteCall(initializer, initializer.ResultSlot ? [new Value('v', item)] : []) is { } result)
        {
            this.Put(new('v', item), this.types[0], lowering, this.Widen(lowering, result));
        }

        this.Close();
        this.StoreAt(new('w', item), StateLayout, new('\0', (int)StaticState.Initialized));
        if (glue >= 0)
        {
            _ = this.WriteCall(RuntimeAbi.StaticsRegister, [new('k', item), new('\0', this.body.Key.Decl!.Property!.Setter.IsPresent ? 0 : 1)]);
        }

        output.Write("  ret void\n}\n");
        if (glue >= 0)
        {
            this.WriteFinish(glue);
        }
    }

    // SPEC 22.4.3: a registered slot's link, the next of its chain and the function that finishes it, and that function: the slot marked
    // Finished, then its value destroyed in place by its Type's glue, whose failures report the static's `let` or `var` (SPEC 22.5.1).
    private void WriteFinish(int glue)
    {
        if (!this.Location(default, out var declaration))
        {
            return; // Recorded.
        }

        this.module.Request(ModuleCodegen.Needs.Statics);
        var output = this.output;
        this.WriteValue(new('k', this.item));
        output.Write(" = internal global { ptr, ptr } { ptr null, ptr ");
        this.WriteValue(new('z', this.item));
        output.Write(" }, align 8\ndefine internal void ");
        this.WriteValue(new('z', this.item));
        output.Write("() #0 {\nentry:\n");
        this.StoreAt(new('w', this.item), StateLayout, new('\0', (int)StaticState.Finished));
        this.Destroy(this.module.Glue(glue), new('v', this.item), declaration);
        output.Write("  ret void\n}\n");
    }

    // An internal global of the module, zero-initialized: a slot or its state.
    private void WriteGlobal(Value global, TypeLayout layout, string zero)
    {
        var output = this.output;
        this.WriteValue(global);
        output.Write(" = internal global ");
        output.Write(layout.StorageType);
        output.Write(' ');
        output.Write(zero);
        output.Write(", align ");
        WriteNumber(output, layout.Alignment);
        output.Write('\n');
    }

    // The StaticInit item of each static entry of the body being written, a slot at a Type (MirStatic), which its staticEnsures target (K
    // package 4.5 row 7), read from the item's targets at those sites; two items for one entry are a broken contract.
    private void StaticSlots()
    {
        var count = this.body.Statics.Length;
        if (count == 0)
        {
            return;
        }

        if (this.statics.Length < count)
        {
            this.statics = new int[Math.Max(count, 2 * this.statics.Length)];
        }

        this.statics.AsSpan(0, count).Fill(-1);
        foreach (var target in this.collector.Set.Targets(this.item))
        {
            var block = this.body.Blocks[target.At.Block];
            if (target.At.Index != block.Count ||
                block.Terminator is not { Kind: MirTerminatorKind.Call, Callee: { Kind: MirCalleeKind.Intrinsic, Arg: (int)IntrinsicId.StaticEnsure } } call)
            {
                continue;
            }

            ref var slot = ref this.statics[(int)this.body.Consts[this.body.Operands[call.Start].Arg].Bits];
            if (slot >= 0 && slot != target.Item)
            {
                this.Report(DiagnosticCode.InternalInvariant_Kd, call.Source);
            }

            slot = target.Item;
        }
    }

    // A static Place's root: its slot (StaticSlots), which a staticEnsure of the body targets (the validator's G191, Ensure's target).
    private Value StaticAddress(int index) => new('v', this.statics[index]);

    // SPEC 22.4.3: a staticEnsure, its target the static's StaticInit item (InstanceCollector.Static): nothing for a folded slot; else, after
    // the call's flag points, the slot's state read, the access proceeding when it is Initialized and otherwise after the ensure function,
    // given the access's location (SPEC 22.5.1); its Unit result has no storage.
    private void Ensure(in MirTerminator call, int target)
    {
        if (target < 0 || this.collector.Set.Items[target] is not { Key.Kind: MonoKind.Body } entry)
        {
            this.Report(DiagnosticCode.InternalInvariant_Kd, call.Source); // The collector targets every staticEnsure of a checked program.
            return;
        }

        if (this.ConstantOf(this.program.Body(entry.BodyOrdinal)) >= 0)
        {
            this.Finish(call, null);
            return;
        }

        if (!this.Location(call.Source, out var site))
        {
            return; // Recorded.
        }

        this.Completed();
        var output = this.output;
        var state = this.LoadAt(new('w', target), StateLayout);
        var ready = new Value('t', this.next++);
        output.Write("  ");
        this.WriteValue(ready);
        output.Write(" = icmp eq i8 ");
        this.WriteValue(state);
        output.Write(", ");
        WriteNumber(output, (int)StaticState.Initialized);
        output.Write("\n  br i1 ");
        this.WriteValue(ready);
        output.Write(", ");
        this.WriteLabel(call.Target);
        Name(output, ", label %ensure", (int)ready.Number);
        Name(output, "\nensure", (int)ready.Number);
        output.Write(":\n");
        _ = this.WriteCall(this.module.Ensure(target), [site.Text, site.Length]);
        output.Write("  br ");
        this.WriteLabel(call.Target);
        output.Write('\n');
    }
}
