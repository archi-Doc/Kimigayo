// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Mir;
using static Kimi.Compiler.Backend.LlvmModuleText;

namespace Kimi.Compiler.Backend;

// The function frame of FunctionCodegen (R5 package C 3.2 I2; DECISIONS R5-M65, R5-M89, R5-M102): each local's home and layout under the
// signature ModuleCodegen gives the item, the entry block (the prologue: the homes' and the copy slots' allocas, the Value arguments'
// stores), a home's end in a checking build and the return. The argument order and the copy slots are FunctionCodegen.Arguments'. A
// platform member's body (FunctionAbi.PlatformMember) brackets its every run with the none layer's enter, the last before the entry
// block's branch, and its leave, directly above each `ret` after the result is computed (IMPL 21.6.3); a path that does not return keeps
// the flag set.
internal sealed partial class FunctionCodegen
{
    private Value run; // A platform member's run: its enter's value, which each return passes to its leave.

    // Where a local lives (I2).
    private enum Home : byte
    {
        None, // Zero-sized: no storage.
        Slot, // Its alloca, %l<local>.
        Parameter, // The pointer its caller passed, a pointer-passed argument or the result slot: its parameter of the signature.
    }

    // Lays out every local in the item's instance (I7), then gets the item's signature, which ModuleCodegen gives from the item's own body
    // (DECISIONS R5-M89); null after a record.
    private FunctionAbi? LayOut()
    {
        var locals = this.body.Locals;
        if (this.slots.Length < locals.Length)
        {
            this.slots = new Slot[Math.Max(locals.Length, 2 * this.slots.Length)];
            this.types = new BoundType[this.slots.Length];
        }

        for (var i = 0; i < locals.Length; i++)
        {
            if (this.collector.TypeOf(this.item, locals[i].Type) is not { } type)
            {
                this.Report(DiagnosticCode.InternalInvariant_Kd, locals[i].Source);
                return null;
            }

            if (this.module.Layout.Of(type).Value is not { } value)
            {
                // The collector laid out every local of an admitted item but a constructor's construction receiver, which its callers lay out
                // (DECISIONS BU-48), and a constructor whose receiver has no layout is not Generated (InstanceCollector.Generates; DECISIONS
                // R5-M149), so this is a broken contract.
                this.Report(DiagnosticCode.InternalInvariant_Kd, locals[i].Source);
                return null;
            }

            (this.types[i], this.slots[i]) = (type, new(value.Layout.Size == 0 ? Home.None : Home.Slot, -1, value));
        }

        return this.module.Signature(this.item);
    }

    // The entry block (I2): a pointer-passed argument and the result slot are their locals' homes; one aligned alloca per other local of
    // nonzero size, per copy slot and per drop flag, cleared (FunctionCodegen.Flags); each Value argument stored into
    // its local's slot; the entry's flag points (an argument's flag set). A parameter is its signature's (Prefix p, spelled by its name); a
    // Closure body's environment passes its local as its Type would (Passing).
    private void Prologue()
    {
        var (output, parameters) = (this.output, this.abi.Parameters);
        output.Write(this.abi.GetDefinition(exported: false));
        output.Write("entry:\n");
        for (var i = 0; i < parameters.Length; i++)
        {
            if (this.Passing(parameters[i]) is AbiParameterKind.OwnedSlot or AbiParameterKind.ResultSlot)
            {
                ref var slot = ref this.slots[parameters[i].Kind == AbiParameterKind.ResultSlot ? 0 : this.LocalOf(parameters[i])];
                slot = slot with { Home = Home.Parameter, Parameter = i };
            }
        }

        for (var i = 0; i < this.body.Locals.Length; i++)
        {
            if (this.slots[i] is { Home: Home.Slot, Value.Layout: var layout })
            {
                this.WriteSlot("  %l", i, layout);
            }
        }

        for (var i = 0; i < this.copyCount; i++)
        {
            this.WriteSlot("  %s", i, this.copies[i]);
        }

        this.FlagSlots();
        for (var i = 0; i < parameters.Length; i++)
        {
            if (this.Passing(parameters[i]) is AbiParameterKind.Value or AbiParameterKind.SharedReference)
            {
                var local = this.LocalOf(parameters[i]);
                this.StoreAt(new('h', local), this.slots[local].Value.Layout, this.Widen(this.slots[local].Value, new('p', i)));
            }
        }

        this.Points(new(0, -1));
        if (this.abi.PlatformMember)
        {
            this.run = this.WriteCall(RuntimeAbi.PlatformEnter, default)!.Value;
        }

        output.Write("  br label %b0\n");
    }

    // How a parameter passes its local: by its kind; a Closure body's environment pointer (Abi's [environment], SPEC 7.7.3; DECISIONS
    // R5-M102) as Abi.Of passes an argument of its local's Type: an owned environment, a slot Type, by pointer, used in place; a borrowed one
    // by value, stored; a zero-sized one has no local storage (Environment: neither).
    private AbiParameterKind Passing(in AbiParameter parameter)
    {
        if (parameter.Kind != AbiParameterKind.Environment || this.slots[1].Home == Home.None)
        {
            return parameter.Kind;
        }

        return Abi.Kind(Abi.Convention.Internal, this.types[1]);
    }

    // A local's StorageDead (SPEC 16): in a checking build (ModuleCodegen.PoisonsDeadStorage) its whole home holds LlvmModuleText.DeadLocal
    // from here on, an alloca's or a pointer-passed argument's, whose storage the callee owns from the call on (SPEC 3.5; DECISIONS
    // R5-M89). Nothing for a zero-sized local, or for a receiver (MirLocalRole.Receiver), whose storage another body makes and ends (SPEC
    // 6.3.4, 16.3.1); nothing in any other build.
    private void EndStorage(int local)
    {
        var slot = this.slots[local];
        if (!this.module.PoisonsDeadStorage || slot.Home == Home.None || this.body.Locals[local].Role == MirLocalRole.Receiver)
        {
            return;
        }

        var output = this.output;
        output.Write("  call void @llvm.memset.p0.i64(ptr ");
        this.WriteValue(new('h', local));
        output.Write(", i8 " + DeadLocal + ", i64 ");
        WriteNumber(output, slot.Value.Layout.Size);
        output.Write(", i1 true)\n");
    }

    // An aligned alloca of the entry block (I2).
    private void WriteSlot(string prefix, int number, TypeLayout layout)
    {
        var output = this.output;
        output.Write(prefix);
        WriteNumber(output, number);
        output.Write(" = alloca ");
        output.Write(layout.StorageType);
        output.Write(", align ");
        WriteNumber(output, layout.Alignment);
        output.Write('\n');
    }

    // Return (IMPL 21.3.1): void for a zero-sized result or a result slot, else local 0's value in its computation representation; the
    // block's window closed before it (FunctionCodegen.Phases); a platform member's leave directly above the `ret`, after the value.
    private void Return()
    {
        this.Close();
        var lowering = this.slots[0].Value;
        var none = this.abi.ResultSlot || this.slots[0].Home == Home.None;
        var value = none ? default : this.Narrow(lowering, this.Load(0));
        if (this.abi.PlatformMember)
        {
            _ = this.WriteCall(RuntimeAbi.PlatformLeave, [this.run]);
        }

        if (none)
        {
            this.output.Write("  ret void\n");
            return;
        }

        this.output.Write("  ret ");
        this.output.Write(lowering.ComputationType);
        this.output.Write(' ');
        this.WriteValue(value);
        this.output.Write('\n');
    }

    // A local's home and representation: a Parameter home's parameter (-1 for another home).
    private readonly record struct Slot(Home Home, int Parameter, ValueLowering Value);
}
