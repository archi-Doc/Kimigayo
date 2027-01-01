// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// The uses of a receiver that may be a part of a larger object (SPEC 12.7; the owner's O-977 (A), DECISIONS Q182).
// - Responsibility: in an open struct, the body of a `uniq/Self` function, setter or specialization uses the whole of `self` exclusively
//   only to reach a part of it or as a receiver (SelectsPart); any other exclusive use of the whole is one record beside the use, a
//   capture entry's at the entry.
// - Inputs: the published nodes of a Final pass (Op, Adjust and plan rows) as CheckTransfers' scan gives them; the one place-use rule
//   (UseOf) and its take of a capture entry (Take); the plan of a direct call, a Closure's published captures.
// - Outputs: WholeReceiverUse, with the Type of the struct and how the use takes the whole (WholeUse), which the adapter's Note reads.
// - Invariants: no walk and no state of its own; a use under an Error is judged once that Error is mended. A consumer that took the
//   whole by no row is a broken contract (InternalInvariant_Kd), never a valid use.
// - Must not: judge a call through the receiver (its callee keeps the same rule) or an unsafe body's raw pointer (SPEC 5.2.1).

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // How a use takes the whole of such a receiver: by a write, an argument, a result or another value; by the name of a local or a
    // Subject; by a capture entry.
    private enum WholeUse : byte
    {
        Taken,
        Named,
        Captured,
    }

    // Whether a symbol is a receiver that may be a part of a larger object: the `uniq/Self` one of an open struct (SPEC 9.6.1, 12.6).
    private static bool MayBePart(BindingSymbol symbol)
        => symbol is { Name: "self", Type: { Semantics: SemanticsKind.Uniq } type } && IsContextualBinding(symbol) &&
            EffectiveCore(type).Symbol is { } core && IsOpenStruct(core.Named.Declaration);

    // One node of the scan: a use of such a receiver by its name, or a Closure's entries.
    private void CheckReceiverUse(Koto node)
    {
        if (node is FunctionKoto { Captures: not null } literal && ClosureDef.Of(literal) is { } closure)
        {
            for (var i = 0; i < closure.Storage.Count; i++)
            {
                var capture = closure.Storage[i];
                if (MayBePart(capture.Source) && this.Take(capture.Acquired, literal, capture.Adjust) != PlaceUse.Shared)
                {
                    this.RecordWholeUse(CaptureEntryOf(literal, capture.Environment.Name)!, capture.Source, WholeUse.Captured);
                }
            }
        }
        else if (node is IdentifierNameKoto && HirTables.Op(node) == HirOp.Name && HirTables.Symbol(node) is { } symbol && MayBePart(symbol))
        {
            this.JudgeWholeUse(node, symbol);
        }
    }

    // Climbs while the parent still names the whole (a group, a label, a follow, an exclusive lend, a Move) to what takes it. An
    // exclusive lend or a Move that no selector follows is exclusive whatever takes its value; `place` is the whole below it.
    private void JudgeWholeUse(Koto node, BindingSymbol receiver)
    {
        var (whole, place) = (node, node);
        for (var lent = false; whole.Parent is { } parent && HirTables.Op(whole) != HirOp.Error && HirTables.Op(parent) != HirOp.Error; whole = parent)
        {
            if (this.SelectsPart(parent, whole))
            {
                return;
            }

            var lends = parent is ConversionKoto conversion && (HirTables.Conversion(conversion) == ConversionBinding.Transfer ||
                (HirTables.Conversion(conversion) == ConversionBinding.Borrow && this.BorrowsExclusively(conversion)));
            if (lends || IsGroup(parent) || (parent is ConversionKoto follow && HirTables.Conversion(follow) == ConversionBinding.Follow))
            {
                lent |= lends;
                place = lent ? place : parent;
                continue;
            }

            var (last, earlier) = (HirTables.AdjustOf(whole), HirTables.PlanOf(whole).Adjust);
            if (lent || this.UseOf(whole, last, earlier, parent) != PlaceUse.Shared)
            {
                this.RecordWholeUse(place, receiver, parent is VariableKoto or MatchKoto ? WholeUse.Named : WholeUse.Taken);
            }
            else if (last == default && earlier == default)
            {
                this.RecordBeside(whole, BindingRequirement.Internal, []);
            }

            return;
        }
    }

    // Whether a parent takes the whole only to reach a part of it or as a receiver (SPEC 3.4.3, 7.3.3, 7.3.4, 14.6.2): a member or element
    // access, a method, accessor or index among them, a `for`'s entry, or the `self` argument of a direct call (`Type.f(self)`). Every
    // receiver is its callee's, which keeps the same rule.
    private bool SelectsPart(Koto parent, Koto whole)
    {
        if (parent is not InvocationKoto call)
        {
            return ReferenceEquals(parent is ForKoto loop ? loop.Iterable : parent is MemberAccessKoto or IndexKoto ? Operand(parent) : null, whole);
        }

        if (this.CallOf(call) is { Target.ReceiverIndex: >= 0 and var slot } plan)
        {
            foreach (ref readonly var argument in plan.ArgumentOperations)
            {
                if (argument.ParameterIndex == slot)
                {
                    return ReferenceEquals(argument.Source, whole);
                }
            }
        }

        return false;
    }

    private void RecordWholeUse(Koto at, BindingSymbol receiver, WholeUse use)
        => this.RecordBeside(
            at,
            BindingRequirement.WholeReceiverUse,
            [new(ProblemFactKind.Reason, SourceRef.Of(at), (long)use), new(ProblemFactKind.Actual, SourceRef.Of(at), this.report.Keep(EffectiveCore(receiver.Type!)))]);

    // SPEC 12.7: the record's Note is the form that may take the whole, by how the use takes it.
    private static void ReportWholeUse(Koto at, DiagnosticCollection? store, in BindingProblem problem, WholeUse use, BoundType self)
    {
        var name = DiagnosticTypeName(self);
        at.ReportIn(
            store,
            problem.Requirement,
            problem.Code,
            note: use switch
            {
                WholeUse.Named => $"a name holds the whole only shared, as in let whole: ref/{name} = self; what is written is reached through self",
                WholeUse.Captured => "a Closure captures the whole only shared, as self@ref",
                _ => $"a function without self takes the whole object, as in func renew(target: uniq/{name}): its argument is always a complete {name}",
            },
            evidence: [use],
            related: [("declaration", self.Symbol!.Named.Declaration, "open struct")],
            condition: problem.Condition);
    }
}
