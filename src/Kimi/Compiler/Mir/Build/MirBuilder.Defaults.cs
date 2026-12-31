// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler.Mir;

// Default templates (plan 5.6.2, SPEC 7.2.3). Each default of a declaration is one template body, built and validated like any generic body
// of its function (Body): its parameters p_i: ref/P_i reference the slots a call prepared for the earlier parameters, and its result is the
// parameter's value. A call that omits defaults acquires its explicit arguments into pending slots in source order, then evaluates each
// omitted default in parameter order into its slot: a copy of its template's MIR folded once under the call's substitution, in a scope
// Inlined at the call that records no interpretation context; or, where the template reaches itself through the defaults its calls omit (a
// component of the omission graph, found once by Tarjan's algorithm), a call of the template.
internal sealed partial class MirBuilder
{
    private readonly Dictionary<DefaultDecl, int> visited = new(); // Each default's node in the omission graph.
    private readonly List<Omission> omissions = []; // The nodes in visit order.
    private readonly List<int> component = []; // The nodes whose component is open (Tarjan's stack).
    private readonly List<DefaultDecl> edges = []; // The defaults omitted in the defaults being visited, innermost last.
    private ulong prepared; // The prepared parameters the template being built reads (bit i: p_i; past 64, all).
    private int libraryOmissions; // The library segment's nodes, the prefix of omissions (Build).
    private Edges? walker;

    // The omission graph of the kept library segment, for a new program version: the program's nodes, which follow the library's, removed.
    private void ClearProgramOmissions()
    {
        for (var node = this.libraryOmissions; node < this.omissions.Count; node++)
        {
            this.visited.Remove(this.omissions[node].Decl);
        }

        this.omissions.RemoveRange(this.libraryOmissions, this.omissions.Count - this.libraryOmissions);
    }

    // Tarjan's algorithm over the omission graph: a default, then each default a call in it omits. A component is built where it closes,
    // after every component it reaches, so a copy finds its template built; a default in a component of more nodes than one, or omitted
    // in itself, is recursive.
    private int Visit(DefaultDecl decl)
    {
        var (index, start) = (this.omissions.Count, this.edges.Count);
        this.visited.Add(decl, index);
        this.omissions.Add(new(decl, index));
        this.component.Add(index);
        (this.walker ??= new(this, compilation.Binding)).Visit(decl.Expression);
        for (int i = start, end = this.edges.Count; i < end; i++)
        {
            int low;
            if (this.visited.TryGetValue(this.edges[i], out var next))
            {
                low = this.omissions[next].Open ? next : index;
            }
            else
            {
                low = this.omissions[this.Visit(this.edges[i])].Low;
            }

            ref var node = ref CollectionsMarshal.AsSpan(this.omissions)[index];
            (node.Low, node.Recursive) = (Math.Min(node.Low, low), node.Recursive || this.edges[i] == decl);
        }

        this.edges.RemoveRange(start, this.edges.Count - start);
        if (this.omissions[index].Low == index)
        {
            var first = this.component.LastIndexOf(index);
            for (var i = first; i < this.component.Count; i++)
            {
                ref var member = ref CollectionsMarshal.AsSpan(this.omissions)[this.component[i]];
                (member.Open, member.Recursive) = (false, member.Recursive || this.component.Count - first > 1);
            }

            for (var i = first; i < this.component.Count; i++)
            {
                this.Template(this.component[i]);
            }

            this.component.RemoveRange(first, this.component.Count - first);
        }

        return index;
    }

    // A default's template, MirDefKey(function, DefaultTemplate, index); one with an Opaque value or a finding failed. A default the publisher
    // did not evaluate, of an unresolved function such as one beyond the case bound, has none: its omitting calls take an Opaque value.
    private void Template(int index)
    {
        var decl = this.omissions[index].Decl;
        if (HirTables.Symbol(decl.Function) is { } function && decl.Parameter(decl.Index) is { } type && HirTables.Op(decl.Expression) != HirOp.Syntax)
        {
            this.Body(new(function, MirBodyKind.DefaultTemplate, decl.Index), decl.Function, function, type, decl.Expression);
            ref var node = ref CollectionsMarshal.AsSpan(this.omissions)[index];
            (node.Body, node.Failed, node.Reads) = (this.body, this.body.HasOpaque || this.body.HasFinding, this.prepared);
        }
    }

    // SPEC 7.2.3: the pending slot of an explicit argument of a call that omits defaults, of its parameter's Type, which takes the argument
    // (Pending) where its acquisition did not form it there, its value made there (SPEC 3.6, 16.2.1; DECISIONS R4-M129).
    private MirPlace Slot(BoundType? type, Koto node) => this.Hold(type ?? TypeOf(node), node, MirLocalRole.PendingSlot);

    private MirOperand Pending(MirPlace slot, in MirOperand operand, Koto node)
    {
        this.Use(slot, operand, node);
        return MirOperand.Move(this.Made(slot));
    }

    // SPEC 7.2.3: the omitted defaults of a call, each into a pending slot of its parameter's Type in parameter order, from shared borrows
    // of the earlier parameters' slots (a copy, of those its template reads): a copy of its template, a call of a recursive template
    // (every slot, its arguments), or an Opaque value reading those slots where its template failed (no record), the body budget refuses
    // the copy (Refuses: the call's Resource record) or the call's substitution does not form it (Instantiates, decided before a copy is
    // written: a height refusal, which the innermost site records (PLAN G651 U2b R1), no record of its own, as a failed template's; Incomplete,
    // a broken contract at the call (Invariant; PLAN G651 U2c); over storage Binding rejected or past its storage bound the copy is
    // built, as the written call is, DECISIONS R4-M139, PLAN G396 (3)). A default that does not complete reaches no later default and no
    // callee at run time (SPEC 15.6.7); building goes on for the checks.
    private void Defaults(CallPlan call, BindingSymbol function, Subst? subst, int start, Koto node)
    {
        foreach (ref readonly var omitted in call.DefaultArguments)
        {
            var decl = DefaultDecl.Of(omitted);
            var slot = this.Hold(omitted.ParameterType, node, MirLocalRole.PendingSlot, omitted.Parameter.Name);
            var template = this.visited.TryGetValue(decl, out var index) ? this.omissions[index] : default;
            var limit = template is { Body: { } copy, Recursive: false } && this.Refuses(copy.Statements.Length, node);
            var formation = !limit && template is { Body: { } made, Recursive: false, Failed: false } && subst is not null
                ? this.Instantiates(made, subst) : TyCtxt.Formation.Formed;
            var at = this.arguments.Count;
            var completes = Completes(decl.Expression);
            if (!template.Recursive && (template.Body is null || template.Failed || limit || formation != TyCtxt.Formation.Formed))
            {
                this.ClearUses();
                for (var i = 0; i < decl.Index; i++)
                {
                    this.SiteUse(new(this.arguments[start + MirCallee.Position(function, i)].Place.Root));
                }

                if (formation == TyCtxt.Formation.Incomplete)
                {
                    this.Invariant(node, slot, completes);
                }
                else
                {
                    this.Derived(node, slot, completes);
                }
            }
            else
            {
                for (var i = 0; i < decl.Index; i++)
                {
                    var read = template.Recursive || (template.Reads & (1UL << Math.Min(i, 63))) != 0;
                    this.arguments.Add(read ? this.Borrow(SemanticsKind.Ref, this.arguments[start + MirCallee.Position(function, i)].Place, node) : default);
                }

                if (template.Recursive)
                {
                    this.Invoke(slot, new(MirCalleeKind.Fn, HirTables.Symbol(decl.Function), subst, decl.Index + 1), at, node, !completes);
                }
                else
                {
                    this.Inline(template.Body!, subst, at, slot, node);
                }
            }

            this.arguments[start + MirCallee.Position(function, decl.Index)] = MirOperand.Move(this.Made(slot));
            this.Give(MirOperand.Move(slot), decl.Expression, subst);
        }
    }

    // SPEC 15.6.4: the callable that a call's argument, or the default of one that it omits, gives by its own Type, where the temp that the call takes has the Function Type asked for (MirLocal.Given).
    private void Give(in MirOperand argument, Koto? node, Subst? subst)
    {
        if (node is not null && argument is { Kind: MirOperandKind.Move, Place: { Projection: 0, Root: >= 0 and var temp } } && this.body.Locals[temp].Kind == MirLocalKind.Temp &&
            Binding.CallableCore(this.TypeOf(argument)) is { Kind: BoundTypeKind.Function } && KnownType(node) is { } own)
        {
            this.body.Give(temp, subst is null ? own : compilation.Types.Apply(own, subst).Type);
        }
    }

    // A node of the omission graph: its default, Tarjan's low link, whether its component is open, whether it is recursive, and its
    // template, whether that failed and the prepared parameters it reads.
    private record struct Omission(
        DefaultDecl Decl,
        int Low,
        bool Open = true,
        bool Recursive = false,
        MirBody? Body = null,
        bool Failed = false,
        ulong Reads = 0);

    // The defaults the calls a default's template builds omit, appended to the edges: none at a node whose call the builder does not build,
    // one the HIR publishes as Syntax (a part replaced, such as the body of a closure Binding failed to define, or covered; its evaluated
    // parts lie below it), Error or Unset (an Opaque value); a closure definition's body is a body of its own (DECISIONS R5-M79).
    private sealed class Edges(MirBuilder builder, Binding binding) : KotoVisitor
    {
        public override void Visit(Koto node)
        {
            for (var i = 0; HirTables.Op(node) is not (HirOp.Syntax or HirOp.Error or HirOp.Unset) && CallPlan.Of(binding, node, i) is { } call; i++)
            {
                foreach (ref readonly var omitted in call.DefaultArguments)
                {
                    builder.edges.Add(DefaultDecl.Of(omitted));
                }
            }

            if (node is not FunctionKoto function || ClosureDef.Of(function) is null)
            {
                node.VisitChildren(this);
            }
        }
    }
}
