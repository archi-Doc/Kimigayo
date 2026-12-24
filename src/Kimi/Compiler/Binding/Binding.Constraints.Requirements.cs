// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// SPEC 8.2.2, 8.2.3: a Constraint clause's requirement, bound against its subject (BindConstraint's other half).
// Input: the requirement syntax (`and`, `or`, `not`, groups, a Contract, a Callable requirement, a complete Type or a Semantics), the
// subject's Type or none, and the clause's scope. Output: the interned proposition; a failed atom records InvalidConstraint at itself.
// Prohibitions: the subject is judged by BindConstraint, never here.
public sealed partial class Binding
{
    [Transitional("R7", Reason = "Its cause-less Error Fail keeps the node's first failure, which may be BindType's record of the complete Type at this node, until R7-E5 b2's InvalidConstraint family records the requirement's own problem (Binding.Diagnostics.Report's fact-less InvalidConstraint arm).")]
    private BoundConstraint BindRequirement(Koto node, BoundType? subject, bool semantics, BindingScope scope)
    {
        BoundConstraint result;
        Koto? cause = null;
        switch (node)
        {
            case ParenthesizedKoto parentheses:
                result = this.BindRequirement(parentheses.Operand, subject, semantics, scope);
                if (result.Kind == ConstraintKind.Error && !IsRecovery(node, out _))
                {
                    // A group is the requirement it wraps: it rests on its operand, whose bind recorded the failure or rests itself (rule W).
                    this.CompleteDependent(node, parentheses.Operand);
                    return result;
                }

                break;
            case UnaryKoto { Akind: KotoKind.Not } not:
                result = this.NegateConstraint(this.BindRequirement(not.Operand, subject, semantics, scope));
                break;
            case BinaryKoto { Akind: KotoKind.And or KotoKind.Or } binary:
                var left = this.BindRequirement(binary.Left, subject, semantics, scope);
                var right = this.BindRequirement(binary.Right, subject, semantics, scope);
                result = this.InternConstraint(new(binary.Akind == KotoKind.And ? ConstraintKind.And : ConstraintKind.Or, left: left, right: right));
                break;
            default:
                if (subject is null)
                {
                    result = this.InternConstraint(new(ConstraintKind.Error));
                }
                else if (semantics)
                {
                    var name = node is IdentifierNameKoto identifier ? identifier.IdentifierName : node is TypeSemanticsKoto { Type: null } typeName ? typeName.Identifier : string.Empty;
                    result = SemanticsMaskHelper.TryParse(name, out SemanticsMask mask)
                        ? this.InternConstraint(new(ConstraintKind.Semantics, subject, mask: mask))
                        : this.InternConstraint(new(ConstraintKind.Error));
                }
                else
                {
                    // One lookup serves both readings, a Contract and a complete Type, in its position's row: Requirement, or a
                    // conditional conformance's Contract Reference (SPEC 9.2, 8.8; no group, no stage 4).
                    var requirement = this.NamePath(node, scope);
                    var target = requirement.Symbol;
                    if (target is { IsContract: true })
                    {
                        if (target.Intrinsic == IntrinsicKind.Callable)
                        {
                            result = this.BindCallableRequirement(node, subject, scope, target);
                            if (result.Kind == ConstraintKind.Error && this.FailedSignaturePart(node) is { } part)
                            {
                                cause = part; // SPEC 23.1.2: a Callable signature that failed for a part of its own syntax rests on that part.
                            }

                            break;
                        }

                        var bound = this.BindContractReference(node, target, scope);
                        if (bound is null && !this.PendingReference(node, target, scope))
                        {
                            return this.InternConstraint(new(ConstraintKind.Error)); // The reference holds its failure (BindContractReference).
                        }

                        // A reference that formed nothing for a missing name, a Type argument's (`C<M>`, SPEC 8.6.1, 9.7.1), is pending
                        // (PendingReference) as a complete Type's is below.
                        result = bound is null ? this.InternConstraint(new(ConstraintKind.Unresolved))
                            : bound.Intrinsic == IntrinsicKind.Callable ? this.InternConstraint(new(ConstraintKind.Error))
                            : this.InternConstraint(new(ConstraintKind.Contract, subject, contract: bound));
                    }
                    else
                    {
                        // A complete Type (SPEC 8.2), formed from the requirement's own lookup (BindNamedType).
                        var type = this.BindType(node, scope);
                        result = type is null ? this.InternConstraint(new(this.HasUnresolvedConstraintSyntax(node) ? ConstraintKind.Unresolved : ConstraintKind.Error)) : this.InternConstraint(new(ConstraintKind.TypeIdentity, subject, type));
                    }
                }

                break;
        }

        if (IsRecovery(node, out _) && KotoHelper.UnwrapParentheses(node).Akind is KotoKind.And or KotoKind.Or or KotoKind.Not)
        {
            // The parser's guess of a rejected form: its operands were checked on their own, above, and its combination is not
            // (DIAGNOSTICS.md §4.3). The Error keeps the guess for what it names (InaccessibleConstraint).
            result = this.InternConstraint(new(ConstraintKind.Error, left: result));
            this.Fail(node, BindingFailure.InvalidConstraint);
        }
        else if (result.Kind == ConstraintKind.Error)
        {
            // SPEC 23.1.2: a transparent wrapper is the requirement it wraps, so the failure rests on that node; one that failed already
            // keeps its own record, whatever wraps it. A failure whose check named the part it rests on records that cause; the cause-less
            // Fail keeps the node's first failure, which may be the node's own earlier verdict (BindType's record of the complete Type above,
            // at this node), until R7-E5's per-problem inputs (Transitional on BindRequirement, E2-5's O2). One with no failure that rests on
            // a reported record (`S<Missing>`, BindType's rest) keeps that rest and adds none (rule W); the clause reads it, as at a Fail.
            cause ??= this.UnsupportedPart(node);
            var failed = UnwrapTransparentType(node)!;
            if (cause is not null)
            {
                this.RecordConstraint(failed, ConstraintProof.Error, [new(ProblemFactKind.Cause, this.FactSite(cause), -1)], BindingState.Invalid);
            }
            else if (this.OnlyRests(failed))
            {
                this.Consulted(failed);
            }
            else
            {
                this.Fail(failed, BindingFailure.InvalidConstraint);
            }
        }
        else if (result.HasUnresolved && HirTables.State(node) != BindingState.Invalid)
        {
            HirTables.WriteState(node, BindingState.Unresolved);
        }
        else if (HirTables.TypeOf(node) is null)
        {
            Complete(node, BoundType.Boolean);
        }

        return result;
    }
}
