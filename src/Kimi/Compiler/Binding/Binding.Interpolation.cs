// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

#pragma warning disable SA1202 // The compact internal plan accompanies its public binder.

// The source tree remains intact: calls share expressions without reparenting them.
// Every write is selected by the ordinary call binder and instantiated by the
// ordinary generic storage planner, including user-defined formatters.
internal sealed class BoundFormatting(Koto root)
{
    private readonly List<FormattingKoto> nodes = new();
    private readonly List<InvocationKoto> calls = new();
    private int nextNode;
    private int nextCall;

    internal bool Active { get; set; }

    internal Koto Root { get; } = root;

    internal InvocationKoto? Acquisition { get; set; }

    // The prepared position of each call the root's binder creates (CallPlan.Evaluated): an owning interpolation's storage operand (0),
    // which its expansion gives; none (-1) for $tryWrite's, whose writer is a located node (B's 3b ruling, S-T; DECISIONS R7-M214).
    internal int Prepared { get; private set; } = -1;

    internal InvocationKoto Outcome { get; set; } = null!;

    internal InvocationKoto Heap { get; set; } = null!;

    internal InvocationKoto Adapter { get; set; } = null!;

    internal FormattingKoto Buffer { get; set; } = null!;

    internal FormattingKoto Writer { get; set; } = null!;

    internal FormattingKoto Capacity { get; set; } = null!;

    internal List<InvocationKoto> Writes { get; } = new();

    internal static BoundFormatting Begin(Koto root, int prepared)
    {
        var plan = HirTables.PlanOf(root).Formatting;
        if (plan is null)
        {
            HirTables.PlanFor(root, written: true).Formatting = plan = new(root);
        }

        plan.Active = true;
        plan.Prepared = prepared;
        plan.Acquisition = null;
        plan.Writes.Clear();
        plan.nextNode = 0;
        plan.nextCall = 0;
        return plan;
    }

    internal FormattingKoto Node(FormattingOperation operation, BoundType type)
    {
        var index = this.nextNode++;
        if (index == this.nodes.Count)
        {
            this.nodes.Add(new(this.Root, operation) { Parent = this.Root });
        }

        var node = this.nodes[index];
        if (node.Operation != operation || !node.Span.Equals(this.Root.Span))
        {
            this.nodes[index] = node = new(this.Root, operation) { Parent = this.Root };
        }

        HirTables.WriteMeaning(node, type);
        HirTables.WriteState(node, BindingState.Resolved);
        return node;
    }

    internal InvocationKoto Call(Binding binding, BindingSymbol target, ReadOnlySpan<Koto> arguments, BoundType? declaringType, bool never)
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
            HirTables.WriteCallStorage(call, plan = new() { Evaluated = this.Prepared }); // A root's kind fixes its calls' roles.
        }

        plan.Pin = new(target, declaringType, null, Unrestricted: false, plan.PinnedTypes(never ? [BoundType.Unit] : []), null); // SPEC 22.10.4: a Never write's Unit.
        arguments.CopyTo((Koto[])call.ArgumentNodes);
        call.BindingState = BindingState.Unvisited;
        binding.ClearFailure(call);
        HirTables.WriteMeaning(call, null);
        call.BoundSymbol = null;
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
            return this.Fail(syntax, BindingFailure.Internal); // The parser reports any other operand as a recovery.
        }

        var actual = this.BindNode(source.ArgumentNodes[0], scope);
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
            return this.Fail(syntax, BindingFailure.TypeMismatch);
        }

        var plan = BoundFormatting.Begin(syntax, prepared: -1);
        var dummy = plan.Node(FormattingOperation.Storage, BoundType.Unit);
        plan.Acquisition = this.FormattingCall(syntax, KimiDeclarationId.WriterWrite, [source.ArgumentNodes[0], dummy], scope, writerType);
        if (this.CallOf(plan.Acquisition) is not { } acquired)
        {
            plan.Active = false;
            return Complete(syntax, null);
        }

        plan.Writer = plan.Node(FormattingOperation.Storage, this.PreparedBorrowType(source.ArgumentNodes[0], acquired.ArgumentOperations[0].ParameterType!));
        var valid = true;
        if (source.ArgumentNodes[1] is InterpolatedStringKoto text)
        {
            for (var i = 0; i < text.Segments.Length; i++)
            {
                this.BindNode(text.Segments[i], scope);
                if (text.Segments[i].Literal.Length != 0)
                {
                    valid &= this.FormattingWrite(plan, text.Segments[i], scope, writerType);
                }

                if (i < text.Expressions.Length)
                {
                    valid &= this.FormattingWrite(plan, text.Expressions[i], scope, writerType);
                }
            }

            Complete(text, BoundType.String);
        }
        else
        {
            valid &= this.FormattingWrite(plan, source.ArgumentNodes[1], scope, writerType);
        }

        plan.Outcome = this.FormattingCall(syntax, KimiDeclarationId.WriterStatus, [plan.Writer], scope, writerType);
        Complete(source.Method!, BoundType.Unit); // The written $tryWrite.
        Complete(source, plan.Outcome.BoundType);
        return Complete(syntax, valid ? plan.Outcome.BoundType : null);
    }

    private BoundType? BindInterpolation(InterpolatedStringKoto syntax, BindingScope scope)
    {
        var plan = BoundFormatting.Begin(syntax, prepared: 0);
        plan.Capacity = plan.Node(FormattingOperation.Capacity, BoundType.ISize);
        plan.Heap = this.FormattingCall(syntax, KimiDeclarationId.TextHeap, [plan.Capacity], scope);
        if (plan.Heap.BoundType is not { } bufferType)
        {
            return Complete(syntax, null);
        }

        var bufferBorrow = this.types.Intern(BoundTypeKind.Semantics, null, SemanticsKind.Uniq, [bufferType], origin: this.OriginAtom(plan.Heap, OriginKind.Projection, 0));
        plan.Buffer = plan.Node(FormattingOperation.Storage, bufferBorrow);
        plan.Adapter = this.FormattingCall(syntax, KimiDeclarationId.TextWriter, [plan.Buffer], scope);
        if (plan.Adapter.BoundType is not { } writerType)
        {
            return Complete(syntax, null);
        }

        var writerBorrow = this.types.Intern(BoundTypeKind.Semantics, null, SemanticsKind.Uniq, [writerType], origin: this.OriginAtom(plan.Adapter, OriginKind.Projection, 0));
        plan.Writer = plan.Node(FormattingOperation.Storage, writerBorrow);
        var valid = true;
        for (var i = 0; i < syntax.Segments.Length; i++)
        {
            this.BindNode(syntax.Segments[i], scope);
            if (syntax.Segments[i].Literal.Length != 0)
            {
                valid &= this.FormattingWrite(plan, syntax.Segments[i], scope, writerType);
            }

            if (i < syntax.Expressions.Length)
            {
                valid &= this.FormattingWrite(plan, syntax.Expressions[i], scope, writerType);
            }
        }

        return Complete(syntax, valid ? BoundType.String : null);
    }

    private bool FormattingWrite(BoundFormatting plan, Koto value, BindingScope scope, BoundType writerType)
    {
        var call = this.FormattingCall(plan.Root, KimiDeclarationId.WriterWrite, [plan.Writer, value], scope, writerType);
        plan.Writes.Add(call);
        return this.CallOf(call) is not null;
    }

    private InvocationKoto FormattingCall(Koto root, KimiDeclarationId identity, ReadOnlySpan<Koto> arguments, BindingScope scope, BoundType? declaringType = null)
    {
        var target = this.Library.GetSymbol(identity)!;
        // Never needs only an acquisition check; no formatter can run for it.
        var never = identity == KimiDeclarationId.WriterWrite && arguments.Length == 2 && !IsUnfittedLiteral(arguments[1]) &&
            ReferenceEquals(this.BindNode(arguments[1], scope), BoundType.Never);
        var call = HirTables.Formatting(root)!.Call(this, target, arguments, declaringType, never);
        this.BindSynthesizedCall(root, call, scope);
        return call;
    }
}
