// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Checking;

internal sealed partial class HoverBuilder
{
    private HoverKey VirtualIdentity(CallPlan call)
        => call.Kind != CalleeKind.Virtual ? HoverKey.Missing : new(
            call.VirtualIsDirect ? "direct base" : "dynamic slot",
            [this.BinderIdentity(call.VirtualSlot.Original), this.TypeIdentity(call.VirtualSlot.DeclaringType),
            this.TypeIdentity(call.VirtualBaseLookupType), this.BinderIdentity(call.VirtualImplementation), this.TypeIdentity(call.VirtualImplementingType)]);

    private HoverDispatch? Dispatch(CallPlan call, Koto syntax)
    {
        if (call.Kind != CalleeKind.Virtual)
        {
            return null;
        }

        var erased = query.TryGetObjectErasure(syntax, out var erasure)
            ? this.TypeName(erasure.Source) + " -> " + this.TypeName(erasure.Target) + (erasure.Entry is null ? " (Owned proven)" : " (inherited override-entry evidence)") : null;
        return new(
            this.TypeName(call.VirtualSlot.DeclaringType) + "." + call.VirtualSlot.Original.Name,
            call.VirtualIsDirect,
            call.VirtualBaseLookupType is { } lookup ? this.TypeName(lookup) : null,
            call is { VirtualImplementation: { } implementation, VirtualImplementingType: { } implementing } ? this.TypeName(implementing) + "." + implementation.Name : null,
            call.ReceiverOperation is { SourceType: { } source, ParameterType: { } target } receiver ? new(this.TypeName(source), this.TypeName(target), receiver.ObjectCompatibility.ToString()) : null,
            erased);
    }

    // A virtual function as a value, or a call of one (`result`).
    private HoverCall VirtualItem(BoundType? result, BoundType item, FunctionKoto original)
        => new(
            result is null ? null : this.TypeName(result),
            [],
            new((query.ItemDeclaringType(item, original) is { } declaring ? this.TypeName(declaring) : this.Owner(original)) + "." + original.Name));

    private HoverSlot Slot(FunctionKoto function)
    {
        var name = function.IsVirtual ? this.Qualified(function)
            : query.TryGetVirtualOverride(function, out var implementation) ? this.TypeName(implementation.Slot.DeclaringType) + "." + implementation.Slot.Original.Name : null;

        // Ownership completion is the latest analysis's MIR verdict on the body; hover runs no analysis (DECISIONS R5-M185).
        var judged = query.SymbolOf(function) is { } symbol && query.Compilation.JudgedWithoutProblem(symbol);
        return new(
            !function.IsVirtual,
            name,
            query.FailureOf(function) != BindingRequirement.None ? "rejected" : query.IsCurrent(function) ? "completed" : "pending",
            judged ? "completed" : "pending");
    }
}
