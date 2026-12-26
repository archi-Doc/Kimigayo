// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Owns an item's targets (R5 package K 4.3, K 4.5 rows 1-3 and 5-13, K 4.7, K 4.8; DECISIONS R5-M102, R5-M111): a body item's template
// replayed under its representative (Replay), in a body with a case branch at the sites of the blocks the item's view reaches (MirReach
// under the view), each site's edge row in the item's instance: for a call, a Drop or a statement of the item's
// body, the row its form selects (a Fn callee's implementation or bodyless row, a Requirement callee's witness, a Value callee's body, an
// intrinsic's target column, a dropped value's glue; a case adaptation's creation, an aggregate's, a function item constant's or an
// erasure's) and its target under the item's representative; a Virtual call has none (X5: its receiver's VTable holds the entries); after
// an owner Value call's body, the operand's glue where its callee borrows its environment (Rest, SPEC 8.10); a type-driven item's targets
// from its representative Type by its kind's row (Expand).
// Input: an admitted item; a body item's template (InstanceCollector.Templates.cs); TyCtxt (Answered, Implementation, Witness,
// OwnRequirement); the intrinsic rows; InterruptEntries, an interrupt entry's member variant (its thunk item's, Entry).
// Output: the item's targets in the checked set, each with its site and runtime bit: a site's admitted target item (none for a site
// without one or a refused edge), a Drop's glue of each part its group destroys (DropTargets) and an owner Value call's second target
// (Rest); a type-driven item's at the default site; on the way the site's by-value uses take their layout verdict (K 4.8) and an operation
// whose Types depend on slots its capability check (K 4.7).
// Invariants: one target per site, except a Drop's, one per part its group destroys in DropGlue.Destroyed's order, the order code
// generation writes them in (PLAN G641), and the operand's glue at a borrowing callee's owner Value call, after its body (DECISIONS
// R5-M102: a departure from package C 3.2 I8); a composed substitution's formation is read at the site (Formed), never its storage; a kind
// without a row is a fault;
// a default template's call has the template's body, read unchecked (the validator's program pass guarantees it, MirValidator.Program,
// G191).
// Must not: resolve a callable value's body or a bodyless callee's row (InstanceCollector.Callees.cs) or a requirement's witness
// (InstanceCollector.Witnesses.cs) itself.

using Kimi.Compiler.Mir;

namespace Kimi.Compiler.Backend;

internal sealed partial class InstanceCollector
{
    // What a Value callee calls: its operand's Type below a reference, a Closure being called through a borrow in its call's mode (SPEC
    // 7.7.3).
    private static BoundType? Callable(MirBody body, in MirOperand operand)
    {
        _ = TyCtxt.Layer(OperandType(body, operand), out var callable, out _);
        return callable;
    }

    // An operand's Type: its constant's or its Place's, none for a derived temp of no Type an rvalue reads (PLAN G1073; rule W: it has no
    // instance, layout need or capability to judge).
    private static BoundType? OperandType(MirBody body, in MirOperand operand)
        => operand.Kind == MirOperandKind.Const ? body.Consts[operand.Arg].Type : body.TypeOf(operand.Place);

    // An item's targets: a body item's template replayed under its representative, the target of each site that resolves and is admitted;
    // a type-driven item's from its representative Type.
    private void Replay(MirProgram program, int item)
    {
        var set = this.Set;
        if (set.Items[item].BodyOrdinal < 0)
        {
            this.Expand(program, item);
            return;
        }

        var body = program.Body(set.Items[item].BodyOrdinal); // Held by A2's table (Round), so built and templated before the run.
        this.LayOutLocals(item, body);
        this.LayOutNeeds(item, body);
        // A body with a case branch: the blocks the item's view reaches (MirCases.Branch's side), whose sites alone are admitted.
        if (body.CaseSwitches > 0)
        {
            _ = this.cases.Select(body, set.Items[item].View);
            this.reach.Clear(body.Blocks.Length);
            this.reach.Walk(body, 0, checks: true, this.cases);
            this.cases.Deselect();
        }

        // SPEC 22.4.3: shutdown destroys a static's value in its slot, so the StaticInit's first target, before every site of its body, is the
        // glue a local of that Type has (none for a Type with nothing to destroy). Its instance is checked with the item, which a static has
        // with its declaration, used or not, and in a generic container for each key that an ensure reaches; it is generated with the slot.
        if (body.Key.Kind == MirBodyKind.StaticInit && this.Subject(item, body, default) is var declaration &&
            this.In(item, declaration, body.Locals[0].Type) is { } stored && this.GlueOf(item, declaration, stored) is >= 0 and var glue)
        {
            set.Target(item, new(glue, new(0, -1), Runtime: true));
        }

        foreach (var site in this.TemplatesOf(body.Ordinal).Sites(body.Ordinal))
        {
            this.Work++;
            var (at, runtime) = site;
            if (body.CaseSwitches > 0 && !this.reach[at.Block])
            {
                continue;
            }

            var block = body.Blocks[at.Block];
            var target = at.Index == block.Count
                ? this.Edge(program, item, body, site, block.Terminator)
                : this.Edge(program, item, body, body.Statements[block.Start + at.Index]);
            if (target >= 0)
            {
                set.Target(item, new(target, at, runtime));
            }

            var rest = at.Index == block.Count ? this.Rest(program, item, body, block.Terminator, target) : -1;
            if (rest >= 0)
            {
                set.Target(item, new(rest, at, runtime));
            }
        }
    }

    // K 4.3: a type-driven item's targets, from its representative Type, each at the default site, by its kind's row: a ClosureErasure's
    // body and its environment's glue; an ItemAdapter's body; a shim's (InstanceCollector.Witnesses.cs); a DropGlue's direct parts
    // (InstanceCollector.Glue.cs); an object item's (InstanceCollector.Objects.cs); an Import's none; an interrupt entry's the witness of
    // its variant's Contract's `handle` on its handler (InterruptEntries; IMPL 21.6). A kind without a row is a fault.
    private void Expand(MirProgram program, int item)
    {
        var key = this.Set.Items[item].Key;
        var type = this.Set.Items[item].RepresentativeType!;
        var site = this.Set.Items[item].Site;
        switch (key.Kind)
        {
            case MonoKind.Builtin or MonoKind.PropertyWitness:
                this.Shim(program, item, site, key, type);
                return;
            case MonoKind.ClosureErasure or MonoKind.ItemAdapter:
                this.Target(item, this.Callee(program, item, site, type));
                this.Target(item, key.Kind == MonoKind.ClosureErasure ? this.Glue(item, site, type) : -1);
                return;
            case MonoKind.DropGlue:
                this.DestructionTargets(program, item, site, type);
                return;
            case MonoKind.ObjectDescriptor or MonoKind.VTable:
                this.Object(program, item, site, key.Kind, type);
                return;
            case MonoKind.Import:
                return; // SPEC 22.6: a foreign function calls nothing the program generates.
            case MonoKind.InterruptEntry:
                this.Target(item, this.Runs(program, item, site, this.types.OwnRequirement(InterruptEntries.Row(key.Variant).Contract)!, type));
                return;
            default:
                throw new InvalidOperationException($"The mono item kind {key.Kind} has no target row.");
        }
    }

    // A type-driven item's target at the default site, which runs whenever the item does.
    private void Target(int item, int target)
    {
        if (target >= 0)
        {
            this.Set.Target(item, new(target, default, Runtime: true));
        }
    }

    // K 4.5 rows 1-3, 5-10: a Fn callee's body under the site's substitution composed with the item's representative
    // (TyCtxt.Compose, whose declaring Type is the site's own, so a nested function's call carries its enclosing instance only as Admit
    // checks; a default template's, the original's, SPEC 8.13.2; else the implementation the composed key selects, SPEC 8.13.3), or for a
    // callee without a body the witness its published row runs; a Requirement callee's witness under the composed substitution
    // (InstanceCollector.Witnesses.cs), a tuple operator's its comparison item (Compared); the body a Value callee's Closure or function
    // item runs; an intrinsic's target where its row names one (an erased writer's reserve witness, a staticEnsure's StaticInit, a
    // creation's payload descriptor, a DestroyValues' glue, an interrupt entry's thunk item of its handler in its InterruptEntries
    // variant) and a Drop's targets, the glue of what its group destroys (DropTargets), none for a part in a receiver's own storage (never
    // past a Deref) without a layout (Received: no use; its body is checked only); an
    // intrinsic's Type arguments uses where its row's need says so (K 4.8, IntrinsicRow.Need). The admitted item, or -1 for a callee without
    // a body or row or a refused edge, and for a Drop, whose targets are added at its site (the template's, its location and runtime bit).
    private int Edge(MirProgram program, int item, MirBody body, in (MirLocation At, bool Runtime) site, in MirTerminator call)
    {
        var callee = call.Callee;
        var subject = this.Subject(item, body, call.Source);
        if (call.Kind == MirTerminatorKind.Drop)
        {
            if (this.In(item, subject, body.TypeOf(call.Place)!) is { } closed &&
                !(Received(body, call.Place) && this.layout.Of(closed).Outcome != Layout.Outcome.Ok))
            {
                this.DropTargets(program, item, subject, body, site, closed);
            }

            return -1;
        }

        if (callee.Kind == MirCalleeKind.Value)
        {
            return Callable(body, call.Operand) is { } callable && this.In(item, subject, callable) is { } closed
                ? this.Callee(program, item, subject, closed) : -1;
        }

        if (callee.Kind == MirCalleeKind.Intrinsic)
        {
            var row = IntrinsicRows.Of((IntrinsicId)callee.Arg);
            if (row.Need == LayoutNeed.TypeArguments)
            {
                this.LaysOutArguments(item, subject, callee.Subst!);
            }

            return row.Target == IntrinsicTarget.StaticInit
                ? this.Static(program, item, body, subject, call)
                : this.Intrinsic(program, item, subject, callee.Symbol!.Definition, this.In(item, subject, callee.Subst!.Types[0]!));
        }

        var (subst, cause) = callee.Subst is { } written ? this.types.Settled(written, this.Set.Items[item].Representative) : (null, TyCtxt.Formation.Formed);
        if (!this.Formed(cause, item, body.Subject(call.Source), subject))
        {
            return -1;
        }

        if (callee.Kind == MirCalleeKind.Requirement)
        {
            var target = this.types.Witness(callee.Symbol!, callee.Contract, subst!, null);
            if (!this.Formed(target.Cause, item, body.Subject(call.Source), subject))
            {
                return -1;
            }

            return callee.Arg == 0 ? this.Called(program, item, subject, callee.Symbol!, target) : this.Compared(item, subject, callee, target);
        }

        if (callee.Arg > 0)
        {
            return this.Admit(item, subject, program.Callee(callee)!, subst);
        }

        return this.Implementation(program, item, subject, callee.Symbol!, subst);
    }

    // SPEC 8.10 (DECISIONS R5-M102): an owner Callable call, its operand by value, of a callee that borrows its environment (a Closure body
    // whose environment, its Arg local 1, is a reference in its instance, or a common Function value, whose entries borrow) destroys the
    // operand after the call: the operand Type's glue (GlueOf, when the Type may need a drop) is the call's next target, after its body.
    // -1 for any other site.
    private int Rest(MirProgram program, int item, MirBody body, in MirTerminator call, int target)
    {
        if (call is not { Kind: MirTerminatorKind.Call, Callee.Kind: MirCalleeKind.Value } ||
            this.TypeOf(item, OperandType(body, call.Operand)) is not { } operand || TyCtxt.Layer(operand, out _, out _) != HirPlaceKind.Value)
        {
            return -1;
        }

        var borrows = operand.Kind == BoundTypeKind.Function || (operand.Kind == BoundTypeKind.Closure && target >= 0 &&
            this.TypeOf(target, program.Body(this.Set.Items[target].BodyOrdinal).Locals[1].Type) is { } environment &&
            TyCtxt.Layer(environment, out _, out _) != HirPlaceKind.Value);
        return borrows ? this.GlueOf(item, this.Subject(item, body, call.Source), operand) : -1;
    }

    // K 4.5 rows 6, 8 and 9 (DECISIONS R5-M74): the target an intrinsic's row names, for its call or for an Item of its function, from its
    // declaration's disposition (its row, IntrinsicRows, and a family's member) and the substitution's Type argument in the item's
    // instance (the one operand form the rows read; its layout need, IntrinsicRow.Need, is its caller's, LaysOutArguments): a
    // reserveDispatch's reserve witness on its Writer (SPEC 22.10.1), a creation's payload descriptor (Descriptor), a DestroyValues'
    // element glue, an interrupt entry's thunk of its handler (Entry). -1 for a row without a target or a Type not formed, whose cause the
    // caller read (In), and for an entry's member without an InterruptEntries row, whose InternalInvariant_Kd Entry records at the call; a
    // staticEnsure's initializer is its call's operand row (Static), so it never reaches here.
    private int Intrinsic(MirProgram program, int item, SourceRef subject, in IntrinsicDisposition disposition, BoundType? argument)
    {
        if (argument is null)
        {
            return -1;
        }

        var row = IntrinsicRows.Of(disposition.Id);
        return row.Target switch
        {
            IntrinsicTarget.None => -1,

            IntrinsicTarget.Witness => this.Runs(program, item, subject, this.types.OwnRequirement(KimiDeclarationId.BufferWriter)!, argument),
            IntrinsicTarget.Descriptor => this.Descriptor(item, subject, argument),
            IntrinsicTarget.Glue => this.GlueOf(item, subject, argument),
            IntrinsicTarget.Entry => this.Entry(item, subject, disposition.Member, argument),
            _ => throw new InvalidOperationException($"The intrinsic target {row.Target} has no Type argument row."),
        };
    }

    // IMPL 21.6 (design C-457 C4): an interrupt entry's target, the thunk of its handler Type in its member's variant (InterruptEntries),
    // admitted as the descriptor is (Descriptor); a member without a row is a library defect, the located InternalInvariant_Kd at the call.
    private int Entry(int item, SourceRef subject, string? member, BoundType handler)
    {
        var variant = InterruptEntries.Find(member);
        if (variant < 0)
        {
            this.Report(DiagnosticCode.InternalInvariant_Kd, subject);
            return -1;
        }

        return this.AdmitType(item, subject, new(MonoKind.InterruptEntry, default, null, null, (byte)variant, null), handler, null);
    }

    // K 4.5 row 8 (DECISIONS R5-M74, R5-M111): a creation's target, its payload's object descriptor, admitted with the payload's layout
    // verdict (InstanceCollector.Objects.cs): a creation intrinsic's, an Item of its function's, a case adaptation's that creates.
    private int Descriptor(int item, SourceRef subject, BoundType payload)
        => this.AdmitType(item, subject, new(MonoKind.ObjectDescriptor, default, null, null, 0, null), payload, null);

    // SPEC 13.6.2, 8.14 (DECISIONS R5-M111): an Adapt whose operation in the item's instance (MirCases.Operation between its source
    // token's Type, MirCases.AdaptSource, and its target, each closed in the instance, as MirCases.Adapt reads them under a view) creates
    // an object targets its payload's descriptor, as every creation does; any other operation none.
    private int Adaptation(int item, SourceRef subject, MirBody body, in MirRvalue adapt)
    {
        if (this.In(item, subject, MirCases.AdaptSource(body, adapt)) is not { } source ||
            this.In(item, subject, adapt.Type!) is not { } target)
        {
            return -1;
        }

        return MirCases.Operation(this.types, source, target, adapt) == ConversionBinding.ObjectCreation
            ? this.Descriptor(item, subject, target.Components[0])
            : -1;
    }

    // K 4.8, SPEC 8.15.3 (PLAN G597): a keyed Storage, a key selection's whose key's start is open in the body, reads its element's stride
    // where its key, in the item's instance, does not start at the storage (LayoutNeeds): a use of the element there, and none in an
    // instance whose key starts at the storage. A key still open in the instance is a broken contract (Report: after a failed Binding its
    // dependent, without a record; DECISIONS R5-M155).
    private void Keyed(int item, SourceRef subject, MirBody body, in MirRvalue storage)
    {
        if (this.In(item, subject, OperandType(body, body.Operands[storage.Start + 1])) is not { } key)
        {
            return;
        }

        if (LayoutNeeds.Of(key) is not { } need)
        {
            this.Report(DiagnosticCode.InternalInvariant_Kd, subject);
        }
        else if (need != LayoutNeed.None && this.In(item, subject, LayoutNeeds.TypeOf(body, storage)) is { } element)
        {
            _ = this.LaysOut(item, subject, element);
        }
    }

    // K 4.5 rows 8 and 11-13, K 4.7 and K 4.8, in the item's instance: a case adaptation that creates an object its payload's descriptor
    // (Adaptation; DECISIONS R5-M111); an aggregate's Type a by-value use, a Closure environment's also its body, a Dictionary from none's
    // the body of the DictionaryStorage function the Dictionary runtime declares for construction, initialize (Declared; DECISIONS R5-M124),
    // a nonempty Array literal's growArray's (Declared);
    // a function item constant's body (as row 5); an erasure's ClosureErasure or ItemAdapter item, keyed by the erased Closure or Item Type
    // and the erased target Function Type, the Cast's, whose inputs and result are by-value uses at the erasure (its entry takes and gives
    // them; a Never-result source fits Function Types of other results, SPEC 10.7), a target that does not lay out dropping the edge
    // (DECISIONS R5-M108); an operation whose Types depend on slots checked against the capability table (no target); a keyed Storage's
    // element a use where its key displaces (Keyed; no target).
    private int Edge(MirProgram program, int item, MirBody body, in MirStatement statement)
    {
        var rvalue = statement.Rvalue;
        var subject = this.Subject(item, body, statement.Source);
        if (rvalue.Kind == MirRvalueKind.BinaryOp || rvalue is { Kind: MirRvalueKind.Cast, Op: not (byte)MirCastKind.Erasure })
        {
            this.CheckOperation(item, subject, body, rvalue);
            if (rvalue.Kind == MirRvalueKind.BinaryOp &&
                LayoutNeeds.Of((MirBinaryOp)rvalue.Op, OperandType(body, body.Operands[rvalue.Start])) != LayoutNeed.None &&
                this.In(item, subject, LayoutNeeds.TypeOf(body, rvalue)) is { } needed)
            {
                _ = this.LaysOut(item, subject, needed); // K 4.8 (DECISIONS R5-M149): a raw pointer's displacement reads its pointee's stride.
            }

            return -1;
        }

        if (rvalue.Kind == MirRvalueKind.Storage)
        {
            this.Keyed(item, subject, body, rvalue);
            return -1;
        }

        if (rvalue.Kind == MirRvalueKind.Adapt)
        {
            return this.Adaptation(item, subject, body, rvalue);
        }

        var aggregate = rvalue.Kind == MirRvalueKind.Aggregate;
        if (this.In(item, subject, aggregate ? rvalue.Type! : OperandType(body, body.Operands[rvalue.Start])) is not { } closed)
        {
            return -1;
        }

        if (aggregate)
        {
            _ = this.LaysOut(item, subject, closed);
            return (MirAggregateKind)rvalue.Op switch
            {
                MirAggregateKind.Closure => this.Callee(program, item, subject, closed),
                _ when closed.Kind == BoundTypeKind.Dictionary =>
                    this.Declared(program, item, subject, this.types.Declaration(KimiDeclarationId.DictionaryStorageInitialize)!, null),
                MirAggregateKind.Array when rvalue.Count > 0 =>
                    this.Declared(program, item, subject, this.types.Declaration(KimiDeclarationId.StorageGrowArray)!, null),
                _ => -1,
            };
        }

        if (rvalue.Kind != MirRvalueKind.Cast)
        {
            return this.Callee(program, item, subject, closed);
        }

        var adapter = closed.Kind == BoundTypeKind.Closure ? MonoKind.ClosureErasure : MonoKind.ItemAdapter;
        return this.In(item, subject, rvalue.Type!) is { } function && this.LaysOutSignature(item, subject, function)
            ? this.AdmitType(item, subject, new(adapter, default, null, null, 0, function), closed, null) : -1;
    }
}
