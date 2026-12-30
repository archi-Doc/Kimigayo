// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler.Mir;

// Matches (SPEC 14.8, 15.1.6, plan 5.6.3): the Subject acquired once into its Place, then the arms in source order as a decision chain, each
// its Pattern's tests, its guard, its bindings and its body; no decision tree, no pruning by Pattern containment and no constant folding come
// before the analyses (SPEC 14.2.2), and where no arm matches is unreachable.
internal sealed partial class MirBuilder
{
    private readonly List<MirPlace> selected = []; // The Place each Pattern position of the matches being built selects, before its follows.

    // SPEC 14.8: a match, a target for a yield. The Subject and the tests' temporaries end when the match does, after the selected arm's
    // scope (SPEC 15.1.6); a link whose Pattern tests nothing and has no guard still branches, on a constant, to the next one, so that even
    // a catch-all can fail for the analyses; as a call's input, each arm's value as Result places it (input). Its plan is current and
    // settled (HasFacts' Match row): an Invalid position is a leaf, an untested link, and every other position is buildable.
    private void Match(MirPlace destination, MatchKoto match, bool input)
    {
        var plan = PatternPlan.Of(compilation.Binding, match)!;

        var scope = this.OpenScope(block: false);
        var subject = this.HoldSubject(plan.SubjectBorrow ?? plan.SubjectType, match.Expression);
        var after = this.Open(match, destination);
        var start = this.selected.Count;
        CollectionsMarshal.SetCount(this.selected, start + plan.Positions.Count);
        for (var i = 0; i < plan.Arms.Count; i++)
        {
            var arm = plan.Arms[i];
            var next = this.body.AddBlock();
            var outer = this.scope;
            var guard = arm.Syntax.Guard;
            if (!this.Pattern(plan, arm.Pattern, subject, start, next) && guard is null)
            {
                this.Pass(MirOperand.Const(this.body.Const(new(MirConstKind.Bool, BoundType.Boolean, 1))), 1, next, arm.Syntax.Pattern);
            }

            if (guard is not null)
            {
                var rejected = this.body.AddBlock();
                var accepted = this.body.AddBlock();
                this.scope = this.body.AddScope(outer, MirScopeKind.Guard, SourceRef.Of(guard));
                var test = this.Guard(guard, rejected, accepted, plan, arm.Pattern, start);
                this.Enter(rejected, test);
                this.body.Terminate(rejected, MirTerminator.Goto(next, this.Info(guard)));
                this.Enter(accepted, test);
            }

            this.scope = this.body.AddScope(outer, MirScopeKind.Lexical, SourceRef.Of(arm.Syntax.Pattern));
            var bindings = this.temporaries = this.OpenScope(block: true);
            this.Bind(plan, arm.Pattern, start);
            var value = this.TargetBody(arm.Syntax.Body, input);
            this.scope = outer;
            this.End(arm.Syntax.Body, value);
            this.Pop(bindings);
            this.current = next;
        }

        this.body.Terminate(this.current, MirTerminator.Unreachable(this.Info(match)));
        CollectionsMarshal.SetCount(this.selected, start);
        this.Close(after, scope);
    }

    // SPEC 15.1.6: the Subject acquired once into its Subject Place, held at the Type its construct gives: a match's or a for loop's
    // plan's borrow (a bare Place borrowed in place), else the Type its binding read (PatternPlan.SubjectType), which a late rest of the
    // expression leaves, as a local keeps its Type over a late-rested initializer: the value is then derived (Assign, rule W). None for a
    // Subject that failed at binding, whose Patterns are resting leaves with no access and whose guards read nothing of it (Guard).
    private MirPlace HoldSubject(BoundType? type, Koto expression)
    {
        var subject = this.Hold(type, expression, MirLocalRole.Subject);
        this.Assign(subject, expression);
        return this.Made(subject);
    }

    // SPEC 14.8.3: guard candidates borrow the selected Places among the condition's temporaries, and the guard-local Origin of each ends
    // at their cleanup on every path (an EndBorrow before its StorageDead). Keep the Subject protected until then, then read the arm's
    // Place where it has a Type (Typed: a failed Subject's has none, and its resting Pattern reads nothing) and branch while the bool's
    // storage remains live for Enter in each successor.
    private MirPlace Guard(Koto condition, int whenFalse, int whenTrue, PatternPlan plan, int pattern, int start)
    {
        var tested = this.OpenScope(block: false);
        var test = this.Hold(BoundType.Boolean, condition);
        var temporaries = this.OpenScope(block: false);
        for (var i = pattern; i < plan.Positions[pattern].End; i++)
        {
            if (plan.Positions[i] is { CandidateSymbol: { Type: { } type } candidate, Source: var source })
            {
                var reference = this.Temp(type, source, MirLocalRole.GuardCandidate, candidate.Name);
                this.Register(Cleanup.EndBorrow, reference.Root, null, temporaries);
                this.Set(reference, this.Ref(this.selected[start + i], type, input: false, source), source);
                this.locals[candidate] = reference.Root;
            }
        }

        this.Assign(test, condition);
        this.CloseScope(temporaries);
        this.Made(test);
        if (this.Typed(this.selected[start + pattern]))
        {
            this.body.Push(this.current, MirStatement.Of(MirStatementKind.FakeRead, this.selected[start + pattern], this.Info(condition)));
        }

        this.Branch(test, condition, whenFalse, whenTrue);
        this.CloseScope(tested, clean: false);
        return test;
    }

    // A part of a Place as the same part of another Place of its Type.
    private MirPlace Within(MirPlace part, MirPlace whole, MirPlace other)
    {
        if (part == whole)
        {
            return other;
        }

        var step = this.body.Projections[part.Projection];
        return this.body.Project(compilation.Types, this.Within(part with { Projection = step.Prefix }, whole, other), step.Kind, step.Arg, step.Position);
    }

    // SPEC 14.8.1: a position's tests on the Place it selects, after its implicit follows: a Literal's comparison of the value (a string's
    // inspected through a shared borrow, SPEC 13.4), a Case's discriminant, then its payloads or a Tuple's elements, outside inward and left
    // to right; a mismatch goes on to the next arm. Whether it tested anything.
    private bool Pattern(PatternPlan plan, int index, MirPlace place, int start, int next)
    {
        var position = plan.Positions[index];
        var tested = false;
        this.selected[start + index] = place;
        place = this.FollowLayers(place, position.ImplicitFollows);
        if (position.Kind == BoundPatternKind.Literal)
        {
            this.LiteralTest(position, place, next);
            tested = true;
        }
        else if (position is { Kind: BoundPatternKind.Case, Case.Ordinal: var ordinal })
        {
            this.CaseTest(place, ordinal, next, position.Source);
            (place, tested) = (this.body.Project(compilation.Types, place, MirProjectionKind.Downcast, ordinal), true);
        }
        else if (position.Kind == BoundPatternKind.Cast)
        {
            this.CastTest(place, (SyntaxFormKoto)plan.Positions[index + 1].Source, next, position.Source);
            this.selected[start + index + 1] = place; // The name takes the object of this handle.
            return true;
        }

        for (var child = index + 1; child < position.End; child = plan.Positions[child].End)
        {
            tested |= this.Pattern(plan, child, this.body.Project(compilation.Types, place, MirProjectionKind.Field, plan.Positions[child].Element), start, next);
        }

        return tested;
    }

    // SPEC 14.8.1, 13.4: a Literal position's test, the comparison of the value its Place holds with the literal's (a string's inspected
    // through a shared borrow, by the witness an operator calls: no Temporary arises, a Pattern being no expression); a mismatch goes on to
    // the next arm.
    private void LiteralTest(in BoundPattern position, MirPlace place, int next)
    {
        var literal = position.Literal;
        var value = this.Hold(BoundType.Boolean, position.Source);
        var operand = MirOperand.Copy(place);
        if (literal.Kind == PatternLiteralKind.String)
        {
            operand = this.Borrow(SemanticsKind.Ref, place, position.Source);
        }

        var start = this.arguments.Count;
        this.arguments.Add(operand);
        this.arguments.Add(
            MirOperand.Const(
            this.body.Const(
            literal.Kind switch
        {
            PatternLiteralKind.String => new(MirConstKind.String, BoundType.String, Value: literal.Text),
            PatternLiteralKind.Boolean => new(MirConstKind.Bool, BoundType.Boolean, literal.Bits),
            _ => new(MirConstKind.Integer, this.body.TypeOf(place)!, literal.Bits),
        })));
        // The position is both operands' node: the literal has none, and Binding's pattern layer selection already stood the Place at its
        // terminal as far as its MIR Type shows (a layer an identity premise gives is walked by the query and Viewed), and a Place is never
        // the Never value that would read the right one.
        if (this.Witnessed(MirBinaryOp.Eq, start, position.Source, position.Source) is { } comparison)
        {
            this.Compared(value, comparison, MirBinaryOp.Eq, start, position.Source);
        }
        else
        {
            this.Set(value, MirRvalue.Binary(MirBinaryOp.Eq, this.Flush(start), proven: true), position.Source);
        }

        this.Pass(MirOperand.Copy(this.Made(value)), 1, next, position.Source);
    }

    // SPEC 14.8.1, 22.10.1: the one test of a Place's case, a Case position's or a call's Result's (Ok, case 0): its discriminant in a temp
    // made where it is read, so that its StorageLive, write and read lie in one block (A1 numbers it chain-local); building goes on in a new
    // block where it is the ordinal, else at next.
    private void CaseTest(MirPlace place, long ordinal, int next, Koto node)
    {
        var discriminant = this.Temp(BoundType.ISize, node);
        this.Set(discriminant, MirRvalue.Discriminant(place), node);
        this.Pass(MirOperand.Copy(discriminant), ordinal, next, node);
    }

    // SPEC 13.6.5: a checked cast's test, the runtime Type test of the handle for the target that its name is written with; the Never value has no
    // object, so its way on is for the checks alone, to both sides.
    private void CastTest(MirPlace handle, SyntaxFormKoto name, int next, Koto node)
    {
        if (this.IsNever(handle))
        {
            this.Pass(MirOperand.Const(this.body.Const(new(MirConstKind.Bool, BoundType.Boolean, 1))), 1, next, node);
            return;
        }

        this.Pass(MirOperand.Copy(this.TypeTest(handle, TypeOf(name.Operands[1]).Components[0], node)), 1, next, node);
    }

    // A test's branch: on in a new block where the value is the expected one, else to the next arm.
    private void Pass(in MirOperand value, long expected, int next, Koto source)
    {
        var pass = this.body.AddBlock();
        this.body.Terminate(this.current, MirTerminator.SwitchInt(value, this.body.AddCase(expected, pass), 1, next, this.Info(source)));
        this.current = pass;
    }

    // SPEC 15.1.6: the selected arm's body locals, left to right, from the Places its binding positions selected, each as its Adjust
    // acquires it: Copied, moved, by case, or borrowed in the mode its path grants; a for loop's are its iteration bindings (SPEC 14.6.1).
    // The name of a checked cast takes the object of the handle that its position tested (Tested, SPEC 13.6.5).
    // A failed one (Failed: a binding a failed late recheck left unacquired; BU-251's Invalid leaf aside) takes a value derived from that
    // failure, as Operand gives (BU-103, BU-110, R4-M179): no acquisition is lowered, and the match rests on that record.
    private void Bind(PatternPlan plan, int pattern, int start)
    {
        for (var i = pattern; i < plan.Positions[pattern].End; i++)
        {
            if (plan.Positions[i] is { BodySymbol: { } symbol, Source: var binding })
            {
                var adjust = HirTables.AdjustOf(binding);
                var local = this.Local(symbol, binding);
                var place = this.selected[start + i];
                MirOperand value;
                if (adjust.Acquire == HirAcquire.Failed)
                {
                    value = MirOperand.Move(this.Opaque(binding, symbol.Type));
                }
                else if (plan.Positions[i].Parent >= 0 && plan.Positions[plan.Positions[i].Parent] is { Kind: BoundPatternKind.Cast, Source: var term })
                {
                    value = this.Tested(adjust, place, symbol.Type!, term, new(local));
                }
                else
                {
                    value = this.Acquire(adjust, place, symbol.Type, input: false, binding, new(local));
                }

                this.Use(new(local), value, binding);
                this.locals[symbol] = local;
            }
        }
    }
}
