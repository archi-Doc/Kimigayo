// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

#pragma warning disable SA1402 // Retained operation and its binder.

/// <summary>A runtime Supports test. Types retain identity, Semantics and Origins; this is not a Loan certificate.</summary>
/// <param name="OperandType">The complete operand Type, including Never for a non-producing operand.</param>
/// <param name="TargetType">The resolved struct Core queried against the original Dynamic Type.</param>
public readonly record struct BoundRuntimeTypeTest(BoundType OperandType, BoundType TargetType)
{
    /// <summary>Gets a value indicating whether evaluation requires shared access, without acquiring an owned operand value.</summary>
    public bool RequiresSharedAccess => true;

    internal BoundType? SharedType { get; init; }
}

public sealed partial class Binding
{
    private static bool IsRuntimeStructCore(BoundType type)
        => type.Kind is BoundTypeKind.Nominal or BoundTypeKind.Constructed &&
            type.Semantics == SemanticsKind.Owner && type.Symbol?.Declaration is StructKoto;

    // Whether a part of a runtime test's Type is a Type parameter, a pair target, a Semantics application, an associated projection or
    // a length expression (SPEC 13.6.4), each distinct part visited once in one query of visitedParts (DECISIONS BU-19, BU-55).
    private bool HasRuntimeTypeDependency(BoundType type)
    {
        var query = this.visitedParts.Begin(this.storageVersion);
        try
        {
            return this.RuntimeTypeDependency(type, query);
        }
        finally
        {
            this.visitedParts.End(query);
        }
    }

    private bool RuntimeTypeDependency(BoundType type, uint query)
    {
        if (type.Kind is BoundTypeKind.Parameter or BoundTypeKind.TargetProjection or BoundTypeKind.SemanticsApplication or BoundTypeKind.AssociatedProjection ||
            type.LengthExpression is not null)
        {
            return true;
        }

        for (var i = 0; i < type.Components.Count; i++)
        {
            if (this.FirstVisit(type.Components[i], query) && this.RuntimeTypeDependency(type.Components[i], query))
            {
                return true;
            }
        }

        return false;
    }

    private BoundType? BindRuntimeTypeTest(IsKoto test, BindingScope scope)
    {
        Debug.Assert(test.IsRuntimeTest && HirTables.Constraint(test) is null);
        var operand = this.BindNode(test.Left, scope);
        // Use ordinary Type binding, including aliases, argument access and invalidation.
        // There is no expected Type from the operand and no fallback to a Requirement Test.
        var (uses, applied) = (this.projectionUses.Count, this.associatedApplications.Count);
        var target = this.BindType(test.Right, scope);
        if (operand is null || target is null)
        {
            return this.CompleteUntyped(test, test.Left, test.Right);
        }

        // Written annotations are invalid even when the otherwise formed target has an unsupported dependency.
        if (this.ImportedOrigin(test.Right) is not null)
        {
            return this.Record(test, BindingRequirement.InvalidTypeFormation, []);
        }

        // SPEC 13.6.4: a target that is itself a Type parameter or an associated Type is invalid; a struct Core whose Type
        // arguments depend on them is valid but not implemented.
        var associated = HirTables.Symbol(test.Right)?.Kind == BindingSymbolKind.AssociatedType;
        if (!associated && !target.IsAbstractType && this.HasRuntimeTypeDependency(target))
        {
            // SPEC 23.1.2: the inputs of a withheld target are the projections it holds, judged after the bodies.
            return this.RecordPending(test, BindingRequirement.Unsupported, Withheld(test.Right, target) ? this.ProjectionCauses(test.Right, uses, applied) : this.FailedInput(test.Right) is { } input ? [input] : []);
        }

        if (associated || !IsRuntimeStructCore(target))
        {
            return this.Record(test, BindingRequirement.InvalidTypeFormation, []);
        }

        // SPEC 13.6.4: refinement would give the operand an object form of the target, which an opt-out forbids.
        if (target.Symbol?.ObjectPayloadOptOut is { } renounced)
        {
            return this.FailObjectPayload(test, renounced);
        }

        // SPEC 3.8: Never fits a valid operand position, but supplies no value or Boolean exit.
        // Do not invent an object Type for it or skip the target/transfer checks above.
        if (!ReferenceEquals(operand, BoundType.Never))
        {
            if (this.HasRuntimeTypeDependency(operand))
            {
                return this.RecordPending(test, BindingRequirement.Unsupported, []);
            }

            if (operand.Kind != BoundTypeKind.Semantics ||
                operand.Semantics is not (SemanticsKind.Obj or SemanticsKind.Rc or SemanticsKind.Arc or SemanticsKind.ObjRef or SemanticsKind.ObjUniq) ||
                !IsRuntimeStructCore(operand.Components[0]))
            {
                return this.Record(test, BindingRequirement.TypeMismatch, []);
            }
        }

        var plan = new BoundRuntimeTypeTest(operand, target);
        var proof = this.CheckRuntimeTestTypeConstraints(plan, scope, test);
        if (proof != ConstraintProof.Proven)
        {
            this.RequireConstraint(test, proof, this.capabilityMode);
            return null;
        }

        // SPEC 15.6.3: the shared view of a borrowed operand is contained in the operand and the layers reaching it; of a handle, its Place's.
        var origin = ReferenceEquals(operand, BoundType.Never) ? null : operand.Origin is null ? this.PlaceOrigin(test.Left) : this.ReferentOrigin(test.Left, operand);
        var runtimeTest = plan with
        {
            SharedType = ReferenceEquals(operand, BoundType.Never) ? null :
                this.types.Intern(BoundTypeKind.Semantics, null, SemanticsKind.ObjRef, [operand.Components[0]], origin: origin),
        };
        HirTables.WriteRuntimeTest(test, runtimeTest);
        return Complete(test, BoundType.Boolean);
    }

    private ConstraintProof CheckRuntimeTestTypeConstraints(BoundRuntimeTypeTest test, BindingScope scope, QuerySite site)
        => CombineProof(this.CheckTypeConstraints(test.OperandType, scope, site), this.CheckTypeConstraints(test.TargetType, scope, site), true);
}
