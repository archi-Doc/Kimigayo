// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;
using System.Text;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler.Mir;

// Expansions (plan 5.3): the forms whose calls ExpansionPlan and CallPlan.Of name and whose other steps the intrinsic table serves: for
// loops, compound assignments and the Dictionary literal (keyed and range selections: MirBuilder.Selections.cs; an Array literal is an
// aggregate, MirBuilder.Values.cs). Each evaluates an operand once; a later step reads the Place it was located at (Located) or the value
// it gave (a call's given argument).
internal sealed partial class MirBuilder
{
    // The Places the expansions being built located, innermost last.
    private readonly List<(Koto Node, MirPlace Place)> located = [];

    // The Type a call takes a node as: its receiver's or argument's adapted Type, else its parameter's.
    private static BoundType? Input(CallPlan call, Koto node)
    {
        if (ReferenceEquals(call.Receiver, node))
        {
            return call.ReceiverOperation.AdaptedType ?? call.ReceiverOperation.ParameterType;
        }

        foreach (ref readonly var argument in call.ArgumentOperations)
        {
            if (ReferenceEquals(argument.Source, node))
            {
                return argument.AdaptedType ?? argument.ParameterType;
            }
        }

        return null;
    }

    // SPEC 11.3, 4.7.1 step 3 (DECISIONS R4-M109, R4-M145): a node that one of two calls takes as the HIR publishes that call's input: by
    // the node's plan-row Adjust where the two calls' takes differ, else by its column's, at the Type the call takes it as (Input), a
    // call's input. An update's getter and a selection by case's index (MirBuilder.Cases) take their receiver so.
    private MirOperand Taken(CallPlan call, Koto node)
    {
        var adjust = HirTables.PlanOf(node).Adjust;
        return this.Operand(node, adjust == default ? HirTables.AdjustOf(node) : adjust, Input(call, node), input: true);
    }

    // SPEC 14.6.2: the Subject acquired by the entry call into the iterator once, then each next() result decomposed as its plan's Some/None
    // match: Some binds the item for the body, None completes the loop with Unit. The body end and a continue clean the iteration up and call
    // next() again; an exit or a transfer out cleans it up, then the iterator and the Subject. A Subject borrowed in place is first held
    // in its Subject Place as a match's is (SPEC 15.1.6), the entry's input, its receiver.
    private void For(MirPlace destination, ForKoto loop)
    {
        var plan = BoundMatch.Of(compilation.Binding, loop)!;
        var entry = CallPlan.Of(compilation.Binding, loop)!;
        var step = CallPlan.Of(compilation.Binding, loop, 1)!;
        var input = entry.Receiver!;
        if (ReferenceEquals(input, HirTables.Iteration(loop)!.Subject))
        {
            this.locals[HirTables.Symbol(input)!] = this.HoldSubject(plan.SubjectBorrow ?? plan.SubjectType, loop.Iterable).Root;
        }

        var iterator = this.Hold(entry.ReturnType, loop);
        this.Call(iterator, entry, loop, first: null, prepared: null);
        this.locals[HirTables.Symbol(step.Receiver!)!] = this.Made(iterator).Root;
        var head = this.body.AddBlock();
        this.body.Terminate(this.current, MirTerminator.Goto(head, this.Info(loop)));
        var after = this.Open(loop, destination, head);
        var start = this.selected.Count;
        var none = this.body.AddBlock();
        var tail = this.body.AddBlock();
        this.current = head;
        var iteration = this.OpenScope(block: false);
        var subject = this.Hold(step.ReturnType, loop, MirLocalRole.Subject);
        this.Call(subject, step, loop, first: null, prepared: null);
        this.Made(subject);
        CollectionsMarshal.SetCount(this.selected, start + plan.Positions.Count);
        this.Pattern(plan, plan.Arms[0].Pattern, subject, start, none);
        this.Iteration(loop, plan, start);
        this.current = none;
        this.Pattern(plan, plan.Arms[1].Pattern, subject, start, tail);
        this.Unit(destination, loop);
        this.Joins(MirTerminator.Goto(this.Exit(this.targets[^1].At.Depth, after), this.Info(loop)));
        this.body.Terminate(tail, MirTerminator.Unreachable(this.Info(loop)));
        CollectionsMarshal.SetCount(this.selected, start);
        this.CloseScope(iteration, clean: false);
        this.Close(after);
    }

    // SPEC 14.6.1: one iteration, the item's bindings by the plan in a scope of their own, then the body, whose end goes to the next
    // iteration through the iteration's cleanup.
    private void Iteration(ForKoto loop, BoundMatch plan, int start)
    {
        var outer = this.scope;
        this.scope = this.body.AddScope(outer, MirScopeKind.Lexical, SourceRef.Of(loop));
        var bindings = this.OpenScope(block: true);
        this.Bind(plan, plan.Arms[0].Pattern, start);
        this.Iterate(loop.Body);
        this.CloseScope(bindings, clean: false);
        this.scope = outer;
    }

    // SPEC 13.7.2, 11.3: the right operand secured, then the target located once, its old value read, the result computed and written back
    // once. Reading and writing are selected independently: a Property's custom getter (First) and setter (Second, taking the result as its
    // Evaluated argument) are called on its receiver, located once, and a standard accessor reads or writes its storage, as a Place target is
    // read and written in place. The old value is read by a built-in operation, or by a user arithmetic call (CallPlan.Of) with the secured
    // operand, whose result replaces it. Writeback protection: a destination written in place is reserved once located and read and written
    // through that reservation, which the write activates; a setter's receiver is reserved once located, as the setter takes it (its
    // TwoPhaseUniq), and taken by the setter, whose call activates it, while the getter and the standard get read the receiver beside it, a
    // shared access whose Loans must end before that activation (a getter result's dependency is met there, SPEC 13.7.2). A compound
    // assignment gives Unit; an increment or decrement its old value (postfix) or its result (prefix), SPEC 13.2, the Property not read again.
    private void Update(MirPlace destination, Koto node)
    {
        var (target, right) = node is BinaryKoto update ? (update.Left, update.Right) : (((UnaryKoto)node).Operand, null);
        var plan = ExpansionPlan.Of(compilation.Binding, node)!.Value;
        var arithmetic = CallPlan.Of(compilation.Binding, node);
        var derived = HirTables.UndecidedPlacement(node);
        var mark = this.located.Count;
        var value = right is null ? default : this.Secure(this.Operand(right, expected: null), right);
        // A Property's accessors take its receiver, located once; a static Property's have none. Binding designates the Property through
        // the target's parentheses (a parenthesized Place is its operand's, SPEC 3.4).
        var accessor = plan.First ?? plan.Second;
        var property = KotoHelper.UnwrapParentheses(target);
        var storage = accessor is null ? this.Place(target) : default;
        var receiver = accessor is null || HirTables.ResOf(property) == HirRes.Static ? null : (property as MemberAccessKoto)?.Left;
        if (receiver is not null)
        {
            this.located.Add((receiver, this.Place(receiver)));
        }

        // SPEC 13.7.2: a setter's receiver reserved where it is located, as the setter takes it.
        var reservation = receiver is null || plan.Second is null ? default : this.Operand(receiver, Input(plan.Second, receiver), input: true);

        if (accessor is not null && (plan.First is null || plan.Second is null))
        {
            storage = this.Storage(HirTables.Symbol(property)!, receiver is null ? null : this.located[mark].Place, property);
        }

        if (plan.Second is null)
        {
            storage = this.Writeback(storage, node);
        }

        var read = plan.First is null ? storage : this.Hold(plan.First.ReturnType, target);
        if (right is null)
        {
            value = MirOperand.Const(this.body.Const(new(MirConstKind.Integer, this.body.TypeOf(read)!, 1))); // One of the old value's Type.
        }

        if (plan.First is { } getter)
        {
            // A receiver both accessors take is taken by each as the HIR publishes: the setter by the column's Adjust, the getter by the
            // receiver's plan-row Adjust where the two differ (SPEC 11.3: shared), else by the column's (DECISIONS R4-M109).
            var given = plan.Second is null ? null : receiver;
            this.Call(read, getter, target, null, null, (given, given is null ? default : this.Taken(getter, given)));
            this.Made(read);
        }

        var postfix = node.Akind is KotoKind.PostfixIncrement or KotoKind.PostfixDecrement;
        if (postfix)
        {
            this.Use(destination, MirOperand.Copy(read), node);
        }

        // The result is held apart from the storage where a call computes it, a setter takes it or it is derived: where derived, at the
        // Type the write takes (a setter's Evaluated input, else the storage's), else the call's or the old value's.
        var held = !derived ? arithmetic?.ReturnType ?? this.body.TypeOf(read)
            : plan.Second is { } set ? set.ArgumentOperations[set.Evaluated].AdaptedType ?? set.ArgumentOperations[set.Evaluated].ParameterType : this.body.TypeOf(storage);
        var result = plan.Second is null && arithmetic is null && !derived ? storage : this.Hold(held, node);
        if (derived)
        {
            // SPEC 13.7.2 step 3, 23.1.2 (DECISIONS R5-M195, R7-M190): an update whose route rests over a typed target (its undecided
            // placement) computes no value Binding decided, so its result is the gate's derived value, whose site names the old value and
            // the secured operand where that is not a constant: the route's take of it is undecided (R4-M232), so the site consumes the
            // secured temp, which needs no drop of its own. Steps 1, 2 and 4 are built as for a decided result.
            this.ClearUses();
            this.SiteUse(read);
            if (value.Kind != MirOperandKind.Const)
            {
                this.SiteUse(value.Place);
            }

            this.Derived(node, result, Completes(node));
        }
        else if (arithmetic is not null)
        {
            this.located.Add((target, read));
            this.Call(result, arithmetic, node, null, null, (right, value));
        }
        else
        {
            KotoKind kind;
            if (right is null)
            {
                kind = node.Akind is KotoKind.PrefixPlusPlus or KotoKind.PostfixIncrement ? KotoKind.Plus : KotoKind.Minus;
            }
            else
            {
                kind = KotoHelper.CompoundOperation(node.Akind);
            }

            var op = BinaryOp(kind)!.Value;
            var operands = this.body.AddOperand(MirOperand.Copy(read));
            this.body.AddOperand(value);
            this.Set(result, MirRvalue.Binary(op, operands, this.Proven(op, this.body.TypeOf(read)!, value)), node);
        }

        if (result != storage)
        {
            this.Made(result);
        }

        if (right is null && !postfix)
        {
            this.Use(destination, MirOperand.Copy(result), node);
        }

        if (plan.Second is { } setter)
        {
            var unit = right is null ? this.Hold(BoundType.Unit, node) : destination;
            this.Call(unit, setter, node, null, MirOperand.Move(result), (receiver, reservation));
            if (unit != destination)
            {
                this.Made(unit);
            }
        }
        else if (result != storage)
        {
            this.Overwrite(storage, result, node);
        }

        if (right is not null && plan.Second is null)
        {
            this.Unit(destination, node);
        }

        CollectionsMarshal.SetCount(this.located, mark);
    }

    // SPEC 13.7.2: an update's located destination reserved by a two-phase exclusive borrow, made where it is located, and the Place
    // through it, which the update reads and writes; the write activates it.
    private MirPlace Writeback(MirPlace destination, Koto node)
    {
        var reference = this.Reference(SemanticsKind.Uniq, destination);
        var reservation = this.Temp(reference, node);
        this.Set(reservation, this.Ref(destination, reference, input: true), node);
        return this.body.Project(compilation.Types, reservation, MirProjectionKind.Deref, 0);
    }

    // A check's comparison into a bool: building goes on where it holds, else at the failure.
    private void Compare(MirPlace test, MirBinaryOp op, in MirOperand left, in MirOperand right, int fail, Koto node)
    {
        var operands = this.body.AddOperand(left);
        this.body.AddOperand(right);
        this.Set(test, MirRvalue.Binary(op, operands, proven: true), node);
        this.Pass(MirOperand.Copy(test), 1, fail, node);
    }

    // SPEC 12.4.3: a dictionary literal: the empty Dictionary, then each entry in source order: its key evaluated once and retained, from
    // the second entry on looked up among the entries inserted (Absent; before the first no key is inserted, so it has no lookup and makes
    // no equality call), then the value evaluated and the pair placed (one call of the placeEntry body over the literal's exclusive borrow,
    // marked Places: the literal's insertion, not a call of the program; PLAN G442, the owner's O-97 (a)),
    // every step of the entry's insertion located at its key, where a failure inside it reports (SPEC 22.5.1; DECISIONS R5-M144). The
    // empty Dictionary is a part made before the entries, in a temp of its own that an interrupted entry's exit destroys, and moved to the
    // destination after the last entry, where the literal's value is created (SPEC 3.6, 16.2.1; DECISIONS R4-M129).
    private void Dictionary(MirPlace destination, DictionaryLiteralKoto dictionary)
    {
        var type = TypeOf(dictionary);
        var place = compilation.Library.GetSymbol(KimiDeclarationId.DictionaryStoragePlaceEntry)!;
        var subst = compilation.Types.Synthesized(place, null, [type.Components[0], type.Components[1]], []);
        var built = this.Temp(type, dictionary);
        this.Set(built, MirRvalue.Aggregate(MirAggregateKind.FixedArray, this.body.Operands.Length, 0, type), dictionary);
        for (var i = 0; i < dictionary.Entries.Count; i++)
        {
            var entry = dictionary.Entries[i];
            var key = this.Hold(type.Components[0], entry.Key);
            var value = this.Hold(type.Components[1], entry.Value);
            this.Assign(key, entry.Key);
            this.Made(key);
            if (i > 0)
            {
                this.Absent(dictionary, built, key, entry.Key);
            }

            this.Assign(value, entry.Value);
            this.Made(value);
            var start = this.arguments.Count;
            this.arguments.Add(this.Borrow(SemanticsKind.Uniq, built, entry.Key));
            this.arguments.Add(MirOperand.Move(key));
            this.arguments.Add(MirOperand.Move(value));
            var call = this.current;
            this.Invoke(this.Temp(BoundType.Unit, entry.Key), new(MirCalleeKind.Fn, place, subst), start, entry.Key);
            this.body.Terminate(call, this.body.Blocks[call].Terminator with { Places = true }); // The literal's insertion (PLAN G442).
        }

        this.Use(destination, MirOperand.Move(built), dictionary);
    }

    // SPEC 12.4.3: a dictionary literal entry's key looked up among the entries inserted (the literal's plan's findEntry call), a duplicate
    // failing with KIMI_E_DUPLICATE_KEY before the value is evaluated, located at the key.
    private void Absent(DictionaryLiteralKoto dictionary, MirPlace built, MirPlace key, Koto node)
    {
        var find = CallPlan.Of(compilation.Binding, dictionary)!;
        var link = this.Hold(BoundType.ISize, node);
        var test = this.Hold(BoundType.Boolean, node);
        var fail = this.body.AddBlock();
        var start = this.arguments.Count;
        this.arguments.Add(this.Borrow(SemanticsKind.Ref, built, node));
        this.arguments.Add(this.Borrow(SemanticsKind.Ref, key, node));
        this.Invoke(link, new(MirCalleeKind.Fn, find.Target, compilation.Types.SubstOf(find)), start, node);
        this.Made(link);
        var zero = MirOperand.Const(this.body.Const(new(MirConstKind.Integer, BoundType.ISize)));
        this.Compare(test, MirBinaryOp.Eq, MirOperand.Copy(link), zero, fail, node);
        this.Made(test);
        this.Fail(fail, "KIMI_E_DUPLICATE_KEY", node);
    }
}
