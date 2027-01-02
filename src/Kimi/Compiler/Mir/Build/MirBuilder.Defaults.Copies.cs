// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics.CodeAnalysis;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler.Mir;

// Default copies (plan 5.6.2, SPEC 7.2.3): where a call omits a default whose template is not recursive, did not fail and instantiates
// under the call's substitution (Defaults), its value is a copy of the template's MIR in the calling body, folded once under that
// substitution. Each statement and terminator of a copy is its template's, folded: at its template's location, in the copy's scopes under
// the one Inlined at the call; its case decides a PairAcquire's rvalue again (ByCase), its folded key a keyed view's form (First) and the
// Self it closes an inherited witness's receiver (TyCtxt.ProjectedReceiver). Only the pending slots and the prologue's
// borrows (Defaults) are the caller's. Whether the substitution instantiates the copy is decided before it is written, so none is written in part.
internal sealed partial class MirBuilder
{
    private readonly List<int> folded = []; // A copy's scopes, locals and blocks in this body.
    private readonly Dictionary<BoundType, BoundType> instances = []; // Each Type a copy folds, in the call's instance (Instantiates).
    private readonly Dictionary<Subst, Subst> compositions = []; // Each callee substitution and static slot a copy holds, composed (Instantiates).

    // SPEC 7.2.3, 23.1.1 (DECISIONS R4-M127; PLAN G396 (3)): whether the call's substitution forms a copy of the template, decided before
    // any of it is written: each Type Inline folds (a local's other than the result's and the parameters', a constant's, an rvalue's, a
    // static's), each Length constant's term (TyCtxt.InstanceLength), each callee's substitution and each static's slot (settled again: the instance may
    // name Origins, SPEC 22.4.4), in the call's instance as the written call forms it
    // (the collector's formation, R7-M54: TyCtxt.Apply's Type, TyCtxt.Compose's Subst, whatever the instance's storage verdict, Rejected or
    // past Binding's storage bound), each kept for Inline, which folds by them. A Type's and a callee substitution's formation is
    // TyCtxt.Answered's (PLAN G651 U2b R1, K1): after Binding's run a Type past IMPL A.4's height is the formation's HeightLimit, which the
    // innermost site records (AnswerSite) and Defaults rests on; a Length constant's term is a bare TyCtxt.InstanceLength read, whose null
    // is the copy's Incomplete. The first failing read gives the cause, in this order: locals, each constant's Type then its term,
    // rvalues, callee substitutions, each static's slot then its Type; locals come before constants since the terms' dominance
    // (TyCtxt.InterpolationHint) needs the write's
    // borrow formed before its term (PLAN G651 U2c). Incomplete is BU-36's contract substitution or a length that does not complete (no
    // reproducer), which Defaults reads as the collector does (R5-M151).
    private TyCtxt.Formation Instantiates(MirBody template, Subst subst)
    {
        this.instances.Clear();
        this.compositions.Clear();
        foreach (ref readonly var local in template.Locals)
        {
            if (local.Kind is not (MirLocalKind.Return or MirLocalKind.Arg) && this.Instance(local.Type, subst) is var cause && cause != TyCtxt.Formation.Formed)
            {
                return cause;
            }
        }

        foreach (ref readonly var constant in template.Consts)
        {
            if (this.Instance(constant.Type, subst) is var cause && cause != TyCtxt.Formation.Formed)
            {
                return cause;
            }

            if (constant is { Kind: MirConstKind.Length, Value: BoundLength length } && compilation.Types.InstanceLength(length, subst) is null)
            {
                return TyCtxt.Formation.Incomplete;
            }
        }

        foreach (ref readonly var statement in template.Statements)
        {
            if (statement.Kind == MirStatementKind.Assign && statement.Rvalue.Type is { } type && this.Instance(type, subst) is var cause &&
                cause != TyCtxt.Formation.Formed)
            {
                return cause;
            }
        }

        foreach (ref readonly var block in template.Blocks)
        {
            if (block.Terminator.Callee.Subst is { } inner && !this.compositions.ContainsKey(inner))
            {
                var (composed, cause) = compilation.Types.Answered(inner, subst);
                if (composed is null)
                {
                    return cause;
                }

                this.compositions.Add(inner, composed);
            }

            if (this.Instance(block.Terminator.Callee.Solved, subst) is var solved && solved != TyCtxt.Formation.Formed)
            {
                return solved;
            }
        }

        foreach (ref readonly var entry in template.Statics)
        {
            var (composed, cause) = compilation.Types.Answered(entry.Slot, subst);
            if (composed is null)
            {
                return cause;
            }

            this.compositions[entry.Slot] = compilation.Types.Settled(composed);
            if (this.Instance(entry.Type, subst) is var formation && formation != TyCtxt.Formation.Formed)
            {
                return formation;
            }
        }

        return TyCtxt.Formation.Formed;
    }

    // A copy's keyed view (SPEC 8.15.3; PLAN G597), or Storage.viewStart's (Form): its key, in the call's instance, decides its form
    // again (First), so a closed one is unkeyed; the displaced form's temp is the copy's, at the view's location and live for its two
    // statements.
    private void Refirst(in MirStatement view, in MirOperand start, BoundType key)
    {
        var starts = MirTypes.StartsAtStorage(key);
        if (starts != false)
        {
            this.First(this.current, view, start, starts, key, view.Place);
            return;
        }

        var through = new MirPlace(this.body.AddLocal(compilation.Types, new(view.Rvalue.Type!, MirLocalKind.Temp, view.Source with { StatementStart = false })));
        this.body.Push(this.current, MirStatement.Of(MirStatementKind.StorageLive, through, this.body.Locals[through.Root].Source));
        this.First(this.current, view, start, starts, key, through);
        this.body.Push(this.current, MirStatement.Of(MirStatementKind.StorageDead, through, view.Source with { StatementStart = false }));
    }

    // A Type of a copy in the call's instance (Instantiates), each once; a local of no Type (a slot Binding failed, PLAN G1073) has none
    // and folds to itself (FoldType).
    private TyCtxt.Formation Instance(BoundType? type, Subst subst)
    {
        if (type is null || this.instances.ContainsKey(type))
        {
            return TyCtxt.Formation.Formed;
        }

        var (instance, cause) = compilation.Types.Answered(type, subst);
        if (instance is null)
        {
            return cause;
        }

        this.instances.Add(type, instance);
        return TyCtxt.Formation.Formed;
    }

    // A copy's location, in the copy's scope (Frame).
    private SourceInfo FoldInfo(in SourceInfo info) => info with { Scope = this.folded[info.Scope] };

    // A copy's Type in the call's instance (Instantiates); a copy without a substitution keeps its template's, and none stays none.
    [return: NotNullIfNotNull(nameof(type))]
    private BoundType? FoldType(BoundType? type, Subst? subst) => subst is null || type is null ? type : this.instances[type];

    // Plan 5.6.2: a copy's frame, where each scope, local and block of its template is in this body (folded, in that order, each in its
    // template's order: Inline reads a local at the scope count, a block after the locals): its scopes in a scope Inlined at the call,
    // its locals after this body's (its result the slot, its parameters the borrows from at; a Result temp, delivered into the slot, is
    // no result of this body: it keeps no role, DECISIONS R4-M132), its entry block the current one (the builder targets no entry block).
    private void Frame(MirBody template, Subst? subst, int at, MirPlace slot, Koto node)
    {
        var map = this.folded;
        map.Clear();
        foreach (ref readonly var scope in template.Scopes)
        {
            map.Add(
                map.Count == 0 ? this.body.AddScope(this.scope, MirScopeKind.Inlined, SourceRef.Of(node)) : this.body.AddScope(
                map[scope.Outer],
                scope.Kind,
                scope.Source));
        }

        for (var i = 0; i < template.Locals.Length; i++)
        {
            var local = template.Locals[i];
            int mapped;
            if (i == 0)
            {
                mapped = slot.Root;
            }
            else if (local.Kind == MirLocalKind.Arg)
            {
                mapped = this.arguments[at + i - 1].Place.Root;
            }
            else
            {
                var role = local.Role == MirLocalRole.Result ? MirLocalRole.None : local.Role;
                mapped = this.body.AddLocal(compilation.Types, local with { Type = this.FoldType(local.Type, subst), Given = null, Source = this.FoldInfo(local.Source), Role = role });
            }

            map.Add(mapped);
        }

        for (var i = 0; i < template.Blocks.Length; i++)
        {
            map.Add(i == 0 ? this.current : this.body.AddBlock());
        }
    }

    // Plan 5.6.2: a copy of a template's MIR in this body, folded once under the call's substitution, which instantiates it (Instantiates),
    // in its frame (Frame), its returns going on after it; each Type applied and each callee's substitution composed (TyCtxt.Compose),
    // each Place projected again, so that a pair layer the substitution decides is its case's layer and a case-dependent acquisition its
    // case's (ByCase), each static and constant added again (a Length's term in the instance, of LengthOperand's form: a constant's value,
    // as its Type, is the instance's), and a Drop the instance's Type does not need left out. No MustNotComplete
    // row is copied: a copy's verdict is its template's, which A3 judges once (SPEC 7.2.3). Three forms are decided again in the copy, each
    // by its owner: a PairAcquire's rvalue by its case (Reacquired; ByCase), a keyed view by its folded key (Refirst; First) and the
    // receiver of a Requirement callee whose Self the copy closes by its witness (TyCtxt.ProjectedReceiver; Ref). A fourth would be an
    // open family, to close in one representation.
    private void Inline(MirBody template, Subst? subst, int at, MirPlace slot, Koto node)
    {
        var map = this.folded;
        var after = this.body.AddBlock();
        this.Frame(template, subst, at, slot, node);
        var locals = template.Scopes.Length;
        var blocks = locals + template.Locals.Length;
        for (var b = 0; b < template.Blocks.Length; b++)
        {
            var block = template.Blocks[b];
            var start = this.arguments.Count;
            this.current = map[blocks + b];
            foreach (ref readonly var statement in template.Statements.Slice(block.Start, block.Count))
            {
                var copy = statement with { Place = FoldPlace(statement.Place), Source = this.FoldInfo(statement.Source) };
                if (statement.Rvalue is { Kind: MirRvalueKind.Storage, Count: not 0 } keyed)
                {
                    var view = copy with { Rvalue = MirRvalue.Storage(FoldPlace(keyed.Place), this.FoldType(keyed.Type!, subst)) };
                    var key = this.FoldType(template.Consts[template.Operands[keyed.Start + 1].Arg].Type, subst);
                    this.Refirst(view, FoldOperand(template.Operands[keyed.Start]), key);
                    continue;
                }

                if (statement.Kind == MirStatementKind.Assign)
                {
                    var acquires = statement.Rvalue is { Kind: MirRvalueKind.Use, Op: not 0 }; // A PairAcquire's Use is marked (R4-M66).
                    copy = copy with { Rvalue = acquires ? Reacquired(statement.Rvalue) : FoldRvalue(statement.Rvalue) };
                }

                this.body.Push(this.current, copy);
            }

            var terminator = block.Terminator;
            var call = terminator.Kind == MirTerminatorKind.Call;
            var switches = terminator.Kind is MirTerminatorKind.SwitchInt or MirTerminatorKind.CaseSwitch; // A CaseSwitch's decider folds as a constant.
            var operand = switches || terminator.Callee.Kind == MirCalleeKind.Value ? FoldOperand(terminator.Operand) : default;
            for (var i = 0; call && i < terminator.Count; i++)
            {
                var argument = template.Operands[terminator.Start + i]; // staticEnsure's operand is a static's index in its body.
                this.arguments.Add(
                    terminator.Callee is { Kind: MirCalleeKind.Intrinsic, Arg: (int)IntrinsicId.StaticEnsure }
                    ? MirOperand.Const(
                        this.body.Const(
                        new(
                        MirConstKind.Integer,
                        BoundType.ISize,
                        ~FoldPlace(new(~(int)template.Consts[argument.Arg].Bits)).Root))) : FoldOperand(argument));
            }

            var (outer, ends) = (this.scope, -1);
            if (call && terminator.Callee is { Kind: MirCalleeKind.Requirement, Symbol: { } requirement, Subst: { Self.HasAbstractPart: true } open } &&
                subst is not null && compilation.Types.ProjectedReceiver(requirement, this.compositions[open]) is { } projected)
            {
                // SPEC 8.6.2, 9.6.1: the Self the copy closes makes the witness's call, so an inherited witness's receiver, operand 0, is
                // the borrow of its base (TyCtxt.ProjectedReceiver), formed by the one borrow rule (Ref, Lent) as a selected call's is. It
                // forms no Loan of its own (SPEC 15.6.3). Its temporaries stand in the copy, a region that is entered at its first location
                // alone (MirViolation.Entry), and end where the call goes on.
                var source = this.FoldInfo(terminator.Source) with { StatementStart = false };
                (this.scope, ends) = (source.Scope, this.OpenScope(block: false));
                var receiver = this.Temp(projected, node);
                this.body.Push(this.current, MirStatement.Assign(receiver, this.Ref(this.arguments[start].Place, projected, input: true, node), source));
                this.arguments[start] = MirOperand.Move(receiver);
            }

            var first = call ? this.Flush(start) : this.body.Cases.Length;
            for (var i = 0; switches && i < terminator.Count; i++)
            {
                this.body.AddCase(template.Cases[terminator.Start + i].Value, Target(template.Cases[terminator.Start + i].Target));
            }

            var place = call || terminator.Kind == MirTerminatorKind.Drop ? FoldPlace(terminator.Place) : default;
            var callee = terminator.Callee with
            {
                Subst = terminator.Callee.Subst is { } inner && subst is not null ? this.compositions[inner] : terminator.Callee.Subst,
            };
            if (callee.Kind == MirCalleeKind.Value)
            {
                callee = callee with { Arg = FoldOperand(MirOperand.Const(callee.Arg)).Arg, Solved = this.FoldType(callee.Solved, subst) }; // Its signature, a constant (C8).
            }

            var copied = terminator with
            {
                Source = this.FoldInfo(terminator.Source), Target = Target(terminator.Target), CheckTarget = Target(terminator.CheckTarget),
                Operand = operand, Start = first, Place = place, Callee = callee,
            };
            // The copy keeps a Drop where its instance's Type may need one (MayNeedDrop, the rule every Drop is built by).
            var kept = terminator.Kind != MirTerminatorKind.Drop || this.MayNeedDrop(this.body.TypeOf(place));
            var continuation = copied;
            if (terminator.Kind == MirTerminatorKind.Return)
            {
                continuation = MirTerminator.Goto(after, copied.Source);
            }
            else if (!kept)
            {
                continuation = MirTerminator.Goto(copied.Target, copied.Source);
            }
            else if (ends >= 0)
            {
                var next = this.body.AddBlock();
                this.body.Terminate(this.current, copied with { Target = copied.Target < 0 ? -1 : next, CheckTarget = copied.CheckTarget < 0 ? -1 : next });
                (this.current, continuation) = (next, MirTerminator.Goto(Math.Max(copied.Target, copied.CheckTarget), copied.Source));
                this.CloseScope(ends);
                this.scope = outer;
            }

            this.body.Terminate(this.current, continuation);
        }

        this.current = after;
        this.arguments.RemoveRange(at, this.arguments.Count - at);

        int Target(int block) => block < 0 ? block : map[blocks + block];

        MirPlace FoldPlace(MirPlace place)
        {
            if (place is { Projection: 0, IsStatic: true })
            {
                var entry = template.Statics[~place.Root];
                return this.body.Static(
                    compilation.Types,
                    subst is null ? entry : entry with { Slot = this.compositions[entry.Slot], Type = this.FoldType(entry.Type, subst) });
            }

            if (place.Projection == 0)
            {
                return new(map[locals + place.Root]);
            }

            var row = template.Projections[place.Projection];
            var prefix = FoldPlace(place with { Projection = row.Prefix });
            return row.Kind switch
            {
                MirProjectionKind.PairLayer => TyCtxt.Layer(this.body.TypeOf(prefix), out _, out _) is var kind and not HirPlaceKind.Value
                    ? this.Layer(prefix, kind) : prefix,
                MirProjectionKind.Index => this.body.Project(compilation.Types, prefix, row.Kind, map[locals + row.Arg], row.Position),
                _ => this.body.Project(compilation.Types, prefix, row.Kind, row.Arg),
            };
        }

        // A constant in the call's instance: its Type, and a Length's term, of LengthOperand's form there (SPEC 4.4.1). A call without a
        // substitution copies a Length unchanged, as FoldType keeps its Type: its callee has no slot of its own, so the term names only an
        // enclosing slot the caller shares.
        MirOperand FoldOperand(in MirOperand operand) => operand.Kind switch
        {
            not MirOperandKind.Const => operand with { Place = FoldPlace(operand.Place) },
            _ when template.Consts[operand.Arg] is { Kind: MirConstKind.Length, Value: BoundLength length } && subst is not null
                => this.LengthOperand(compilation.Types.InstanceLength(length, subst)!),
            _ => MirOperand.Const(this.body.Const(template.Consts[operand.Arg] with { Type = this.FoldType(template.Consts[operand.Arg].Type, subst) })),
        };

        // A template that did not fail has no Opaque value.
        MirRvalue FoldRvalue(in MirRvalue rvalue)
        {
            var start = this.arguments.Count;
            for (var i = 0; i < rvalue.Count; i++)
            {
                this.arguments.Add(FoldOperand(template.Operands[rvalue.Start + i]));
            }

            var place = MirDescriptors.Of(rvalue.Kind).HasPlace ? FoldPlace(rvalue.Place) : default;
            return rvalue with { Place = place, Start = this.Flush(start), Type = rvalue.Type is { } type ? this.FoldType(type, subst) : null };
        }

        // A PairAcquire, acquired again as the instance's case decides it (ByCase), by the borrow its marker names; or Copied (R4-M66).
        MirRvalue Reacquired(in MirRvalue acquire)
        {
            var place = FoldPlace(template.Operands[acquire.Start].Place);
            return this.ByCase(place, this.body.TypeOf(place), acquire.Op == (byte)MirRefKind.TwoPhaseUniq, node)
                ?? MirRvalue.Use(this.body.AddOperand(MirOperand.Copy(place)));
        }
    }
}
