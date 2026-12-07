// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // A selected operator shares call acquisition and Origin solving without rewriting parents; its call is the requirement's, pinned
    // (DECISIONS R7-M210), with `receiver` its pin's receiver: a `for` entry's input (U7), none for an operator. A cached call is reused
    // only while it is this one's, by its plan: unbound (a `for` entry's, built through EntryCallee) or pinned with a requirement group,
    // and only while it fits the span and argument count.
    private InvocationKoto BindSelectedRequirement(Koto root, InvocationKoto? call, ReadOnlySpan<Koto> arguments, BoundType self, BindingSymbol contract, BindingSymbol requirement, Koto? receiver, BindingScope scope, bool tupleOperator = false)
    {
        if (call is null || (HirTables.CallStorage(call) is { } cached && cached.Pin?.Requirements is null) || !call.Span.Equals(root.Span) ||
            call.ArgumentNodes.Count != arguments.Length)
        {
            call = new(root, new Koto[arguments.Length]);
        }

        var plan = HirTables.CallStorage(call);
        if (plan is null)
        {
            HirTables.WriteCallStorage(call, plan = new());
        }

        // SPEC 8.4.1, 8.6.4: the pinned call is a requirement reference: its group, its pin's (DECISIONS R7-M210), is the requirement's
        // own chain, as GroupOf enumerates it from the head, each member tried under the bound Contract, at Self. The plan keeps the
        // group, so a warm pass allocates none.
        var group = plan.Pin?.Requirements ?? new();
        group.Begin(self);
        foreach (var member in FunctionGroup.Of(requirement))
        {
            group.Members.Add(member);
            group.Contracts.Add(contract);
        }

        arguments.CopyTo((Koto[])call.ArgumentNodes);
        HirTables.WriteState(call, BindingState.Unvisited);
        this.ClearFailure(call);
        HirTables.WriteMeaning(call, null);
        HirTables.WriteSymbol(call, null);
        plan.Pin = new(requirement, null, receiver, Unrestricted: false, [], group);
        this.BindSynthesizedCall(root, call, scope);
        if (this.CallOf(call) is not { } selected)
        {
            return call;
        }

        selected.TupleOperator = tupleOperator;
        if (!self.HasAbstractPart)
        {
            this.ProjectReceiver(selected, self, root); // SPEC 8.15: the call stays the requirement's; its witness's receiver is the base's.
        }

        return call;
    }
}
