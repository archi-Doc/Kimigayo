// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // A selected operator shares call acquisition and Origin solving without rewriting parents; its call is the requirement's.
    private InvocationKoto BindSelectedRequirement(Koto root, InvocationKoto? call, ReadOnlySpan<Koto> arguments, BoundType self, BindingSymbol contract, BindingSymbol requirement, BindingScope scope, bool tupleOperator = false)
    {
        if (call is null || !call.Span.Equals(root.Span) || call.ArgumentNodes.Count != arguments.Length)
        {
            var target = new RequirementCalleeKoto(root) { Parent = root };
            call = new(root, target, new Koto[arguments.Length]);
        }

        var callee = (RequirementCalleeKoto)call.Method!;
        var plan = callee.RequirementStorage ??= new();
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

        callee.BoundSymbol = requirement;
        callee.BoundType = requirement.Type;
        callee.BindingState = BindingState.Resolved;
        this.ClearFailure(callee);
        arguments.CopyTo((Koto[])call.ArgumentNodes);
        call.BindingState = BindingState.Unvisited;
        this.ClearFailure(call);
        call.BoundMeaning = null;
        call.BoundSymbol = null;
        call.CallStorage = plan;
        plan.Pin = new(requirement, null, callee.Receiver, Unrestricted: false, [], group); // U7's receiver: a `for` entry's input.
        this.BindSynthesizedCall(root, call, scope);
        if (this.CallOf(call) is not { } selected)
        {
            return call;
        }

        callee.RequirementStorage = selected;
        selected.TupleOperator = tupleOperator;
        if (!self.HasAbstractPart)
        {
            this.ProjectReceiver(selected, self, root); // SPEC 8.15: the call stays the requirement's; its witness's receiver is the base's.
        }

        return call;
    }
}
