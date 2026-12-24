// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

#pragma warning disable SA1202 // The compact internal plan accompanies its public binder.

// The source tree remains intact: calls share expressions without reparenting them.
// Every write is selected by the ordinary call binder and instantiated by the
// ordinary generic storage planner, including user-defined formatters.
internal sealed class BoundFormatting(Koto root)
{
    private readonly List<InvocationKoto> calls = new();
    private int nextCall;

    internal bool Active { get; set; }

    internal Koto Root { get; } = root;

    internal InvocationKoto? Acquisition { get; set; }

    internal InvocationKoto Outcome { get; set; } = null!;

    internal InvocationKoto Heap { get; set; } = null!;

    internal InvocationKoto Adapter { get; set; } = null!;

    internal List<InvocationKoto> Writes { get; } = new();

    internal static BoundFormatting Begin(Koto root)
    {
        var plan = HirTables.PlanOf(root).Formatting;
        if (plan is null)
        {
            HirTables.PlanFor(root, written: true).Formatting = plan = new(root);
        }

        plan.Active = true;
        plan.Acquisition = null;
        plan.Writes.Clear();
        plan.nextCall = 0;
        return plan;
    }

    // A call of the root's binder, one per index in the root's order (the root's kind and the call's index fix its prepared position):
    // its written operands and its prepared input at `prepared` (CallPlan.Prepared, fixed with the call: an owning interpolation's
    // storage, a $tryWrite's writer, 0; its acquisition's Unit, 1), whose Type its pin carries (CallTarget.PreparedType), written every
    // pass with the pin, as its Type arguments are (a Never write's Unit, SPEC 22.10.4; DECISIONS R7-M210, R7-M213, R9-M37).
    internal InvocationKoto Call(Binding binding, BindingSymbol target, ReadOnlySpan<Koto> arguments, int prepared, BoundType preparedType, ReadOnlySpan<BoundType> typeArguments, BoundType? declaringType)
    {
        var index = this.nextCall++;
        if (index == this.calls.Count)
        {
            this.calls.Add(Create(arguments.Length));
        }

        var call = this.calls[index];
        if (call.ArgumentNodes.Count != arguments.Length || !call.Span.Equals(this.Root.Span))
        {
            this.calls[index] = call = Create(arguments.Length);
        }

        var plan = HirTables.CallStorage(call);
        if (plan is null)
        {
            HirTables.WriteCallStorage(call, plan = new() { Prepared = prepared });
        }

        plan.Pin = new(target, declaringType, null, Unrestricted: false, plan.PinnedTypes(typeArguments), null) { PreparedType = preparedType };
        arguments.CopyTo((Koto[])call.ArgumentNodes);
        HirTables.WriteState(call, BindingState.Unvisited);
        binding.ClearFailure(call);
        HirTables.WriteMeaning(call, null);
        HirTables.WriteSymbol(call, null);
        HirTables.WriteErasedType(call, null);
        return call;

        InvocationKoto Create(int count) => new(this.Root, new Koto[count]); // A pinned call (DECISIONS R7-M210).
    }
}

public sealed partial class Binding
{
    private BoundType? BindTryWrite(UnaryKoto syntax, BindingScope scope)
    {
        if (syntax.Operand is not InvocationKoto { ArgumentNodes.Count: 2 } source ||
            source.GetArgumentLabel(0) is not null || source.GetArgumentLabel(1) is not null ||
            source.ArgumentNodes[1] is not (StringLiteralKoto or InterpolatedStringKoto))
        {
            return this.Record(syntax, BindingRequirement.Internal, []); // The parser reports any other operand as a recovery.
        }

        var destination = source.ArgumentNodes[0];
        var actual = this.BindNode(destination, scope);
        var writerType = actual is { Semantics: not SemanticsKind.Owner, Components.Count: 1 } ? actual.Components[0] : actual;
        if (ReferenceEquals(actual, BoundType.Never))
        {
            // SPEC 3.8, 10.8, 15.3.6, 22.10.4 (PLAN G410): a Never operand fits `uniq/Utf8Writer` and supplies no Origin, so each Origin
            // argument of its writer is a region of this call (CallRegion), never static; the declaration's own atoms are universal
            // in Utf8Writer only, not in this body. Interned from rented scratch, as SelfType forms a declaration's Type, so a warm
            // rebind allocates nothing.
            var declared = this.Library.GetSymbol(KimiDeclarationId.Utf8Writer)!;
            var count = declared.Schema!.Origins.Count;
            var regions = this.originScratch.Rent(count);
            for (var i = 0; i < count; i++)
            {
                regions[i] = this.CallRegion(syntax, i);
            }

            writerType = this.types.Rebuild(declared.Type!, [], null, regions.AsSpan(0, count));
            this.originScratch.Return(regions, clearArray: true);
        }

        if (writerType?.Symbol?.LibraryDeclaration != KimiDeclarationId.Utf8Writer)
        {
            return this.Record(syntax, BindingRequirement.TypeMismatch, this.FailedInput(destination) is { } input ? [input] : []);
        }

        var plan = BoundFormatting.Begin(syntax);
        plan.Acquisition = this.FormattingCall(syntax, KimiDeclarationId.WriterWrite, [source.ArgumentNodes[0]], 1, BoundType.Unit, [], scope, writerType);
        if (this.CallOf(plan.Acquisition) is not { } acquired)
        {
            plan.Active = false;
            return this.CompleteUntyped(syntax, plan.Acquisition);
        }

        var writer = this.PreparedBorrowType(source.ArgumentNodes[0], acquired.ArgumentOperations[0].ParameterType!);
        var valid = true;
        if (source.ArgumentNodes[1] is InterpolatedStringKoto text)
        {
            for (var i = 0; i < text.Segments.Length; i++)
            {
                this.BindNode(text.Segments[i], scope);
                if (text.Segments[i].Literal.Length != 0)
                {
                    valid &= this.FormattingWrite(plan, text.Segments[i], scope, writerType, writer);
                }

                if (i < text.Expressions.Length)
                {
                    valid &= this.FormattingWrite(plan, text.Expressions[i], scope, writerType, writer);
                }
            }

            Complete(text, BoundType.String);
        }
        else
        {
            valid &= this.FormattingWrite(plan, source.ArgumentNodes[1], scope, writerType, writer);
        }

        plan.Outcome = this.FormattingCall(syntax, KimiDeclarationId.WriterStatus, [], 0, writer, [], scope, writerType);
        Complete(source.Method!, BoundType.Unit); // The written $tryWrite.
        _ = HirTables.TypeOf(plan.Outcome) is { } status ? Complete(source, status) : this.CompleteUntyped(source, plan.Outcome);
        return valid && HirTables.TypeOf(source) is { } outcome ? Complete(syntax, outcome) : this.CompleteUntyped(syntax, this.FailedWrite(plan), plan.Outcome);
    }

    private BoundType? BindInterpolation(InterpolatedStringKoto syntax, BindingScope scope)
    {
        var plan = BoundFormatting.Begin(syntax);
        plan.Heap = this.FormattingCall(syntax, KimiDeclarationId.TextHeap, [], 0, BoundType.ISize, [], scope);
        if (HirTables.TypeOf(plan.Heap) is not { } bufferType)
        {
            return this.CompleteUntyped(syntax, plan.Heap);
        }

        var bufferBorrow = this.types.Intern(BoundTypeKind.Semantics, null, SemanticsKind.Uniq, [bufferType], origin: this.OriginAtom(plan.Heap, OriginKind.Projection, 0));
        plan.Adapter = this.FormattingCall(syntax, KimiDeclarationId.TextWriter, [], 0, bufferBorrow, [], scope);
        if (HirTables.TypeOf(plan.Adapter) is not { } writerType)
        {
            return this.CompleteUntyped(syntax, plan.Adapter);
        }

        var writerBorrow = this.types.Intern(BoundTypeKind.Semantics, null, SemanticsKind.Uniq, [writerType], origin: this.OriginAtom(plan.Adapter, OriginKind.Projection, 0));
        var valid = true;
        for (var i = 0; i < syntax.Segments.Length; i++)
        {
            this.BindNode(syntax.Segments[i], scope);
            if (syntax.Segments[i].Literal.Length != 0)
            {
                valid &= this.FormattingWrite(plan, syntax.Segments[i], scope, writerType, writerBorrow);
            }

            if (i < syntax.Expressions.Length)
            {
                valid &= this.FormattingWrite(plan, syntax.Expressions[i], scope, writerType, writerBorrow);
            }
        }

        return valid ? Complete(syntax, BoundType.String) : this.CompleteUntyped(syntax, this.FailedWrite(plan));
    }

    // The first write of the plan that bound no call, which the formatting rests on (SPEC 23.1.2).
    private Koto? FailedWrite(BoundFormatting plan)
    {
        foreach (var write in plan.Writes)
        {
            if (this.ReadFailed(write))
            {
                return write;
            }
        }

        return null;
    }

    // A write of a value through the writer, the call's prepared input (`writer`, its Type).
    private bool FormattingWrite(BoundFormatting plan, Koto value, BindingScope scope, BoundType writerType, BoundType writer)
    {
        // A Never value needs only an acquisition check; no formatter can run for it (SPEC 22.10.4: its write takes Unit).
        var never = !IsUnfittedLiteral(value) && ReferenceEquals(this.BindNode(value, scope), BoundType.Never);
        var call = this.FormattingCall(plan.Root, KimiDeclarationId.WriterWrite, [value], 0, writer, never ? [BoundType.Unit] : [], scope, writerType);
        plan.Writes.Add(call);
        return this.CallOf(call) is not null;
    }

    private InvocationKoto FormattingCall(Koto root, KimiDeclarationId identity, ReadOnlySpan<Koto> arguments, int prepared, BoundType preparedType, ReadOnlySpan<BoundType> typeArguments, BindingScope scope, BoundType? declaringType = null)
    {
        var target = this.Library.GetSymbol(identity)!;
        var call = HirTables.Formatting(root)!.Call(this, target, arguments, prepared, preparedType, typeArguments, declaringType);
        this.BindSynthesizedCall(root, call, scope);
        return call;
    }
}
