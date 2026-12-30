// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // A selected operator shares call acquisition and Origin solving without rewriting parents; its call is the requirement's, pinned
    // (DECISIONS R7-M210), with `receiver` its pin's receiver: a `for` entry's input (U7), none for an operator. A cached call is reused
    // only while it is this one's, by its plan: unbound (a `for` entry's, built through EntryCallee) or pinned with a requirement group,
    // and only while it fits the span and argument count. `written`: the conformance to `contract` that the declaration of `self` writes and
    // whose requirement an operator calls, null for any other call. The operand is the receiver of that call, so the call opens the Origins of `self` as a
    // method's does (SPEC 13.3.4, 15.6.4 step 1; OpenOccurrence), where the counterpart, its reference at the opened Type, names one of them, or where the member that
    // the conformance maps the requirement to would open them by its name (NamesOccurrence).
    private InvocationKoto BindSelectedRequirement(Koto root, InvocationKoto? call, ReadOnlySpan<Koto> arguments, BoundType self, BindingSymbol contract, BoundConformance? written, BindingSymbol requirement, Koto? receiver, BindingScope scope, bool tupleOperator = false)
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

        // A cached call has no answer of the last pass from here on: its Type would make a region of it complete (CallRegionComplete) while its receiver opens.
        HirTables.WriteState(call, BindingState.Unvisited);
        HirTables.WriteMeaning(call, null);
        HirTables.WriteSymbol(call, null);
        var occurrence = self;
        if (written is not null && this.OpenOccurrence(self, call, OriginVariance.Covariant, null, written) is var opened && this.ReferenceAt(written.Contract, opened, opened) is { } reference &&
            (!ReferenceEquals(reference, contract) || (this.ConformanceMember(written, requirement, self, scope, root, out _).Member is { } mapped && this.NamesOccurrence(mapped))))
        {
            (occurrence, contract) = (opened, reference);
        }

        // SPEC 8.4.1, 8.6.4: the pinned call is a requirement reference: its group, its pin's (DECISIONS R7-M210), is the requirement's
        // own chain, as GroupOf enumerates it from the head, each member tried under the bound Contract, at Self. The plan keeps the
        // group, so a warm pass allocates none.
        var group = plan.Pin?.Requirements ?? new();
        group.Begin(occurrence);
        foreach (var member in FunctionGroup.Of(requirement))
        {
            group.Members.Add(member);
            group.Contracts.Add(contract);
        }

        arguments.CopyTo((Koto[])call.ArgumentNodes);
        this.ClearFailure(call);
        plan.Pin = new(requirement, null, receiver, Unrestricted: false, [], group);
        this.BindSynthesizedCall(root, call, scope);
        if (this.CallOf(call) is not { } selected)
        {
            return call;
        }

        selected.TupleOperator = tupleOperator;
        if (!self.HasAbstractPart)
        {
            this.ProjectReceiver(selected, occurrence, self, root); // SPEC 8.15: the call stays the requirement's; its witness's receiver is the base's.
        }

        return call;
    }
}
