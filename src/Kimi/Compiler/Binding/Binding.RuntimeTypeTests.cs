// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

#pragma warning disable SA1402 // Retained operation and its binder.

// Runtime Type tests and checked casts (SPEC 13.6.4, 13.6.5).
// - Responsibility: the target of either, its form and its completion; the handle that the operand of either has below its safe reference
//   layers; what a cast makes of that handle: the View it gives, its access and its Origins.
// - Inputs: the operand as bound and the target as the Type binder forms it, each omitted Origin `static` (TypePosition.TestTarget), but a Function Type's own (15.3.4).
// - Outputs: a test's BoundRuntimeTypeTest; a cast's positions in its term's PatternPlan, the borrow its name takes and its erasure evidence.
// - Invariants: a target or an operand that a Type parameter leaves undecided is the located limit, never an Error; one record for a test or cast.

/// <summary>A runtime Supports test. Types retain identity, Semantics and Origins; this is not a Loan certificate.</summary>
/// <param name="OperandType">The complete operand Type, its value-reference layers included, or Never for a non-producing operand.</param>
/// <param name="TargetType">The resolved struct Core queried against the original Dynamic Type.</param>
public readonly record struct BoundRuntimeTypeTest(BoundType OperandType, BoundType TargetType)
{
    /// <summary>Gets a value indicating whether evaluation requires shared access, without acquiring an owned operand value.</summary>
    public bool RequiresSharedAccess => true;
}

public sealed partial class Binding
{
    private static bool IsRuntimeStructCore(BoundType type)
        => type.Kind is BoundTypeKind.Nominal or BoundTypeKind.Constructed &&
            type.Semantics == SemanticsKind.Owner && type.Symbol?.Declaration is StructKoto;

    // SPEC 13.6.4, 13.6.5: whether a node is the target of a runtime Type test or of a checked cast, a named term's second operand.
    private static bool IsTestTarget(Koto node) => node.Parent switch
    {
        IsKoto { IsRuntimeTest: true } test => ReferenceEquals(test.Right, node),
        SyntaxFormKoto { Akind: KotoKind.BindingPattern } name => !ReferenceEquals(name.Operands[0], node),
        _ => false,
    };

    // SPEC 13.6.4: an object handle or an object borrow with a struct Core.
    private static bool IsStructHandle(BoundType type) => (type.HandleMode is not null || type.IsObjectBorrow) && IsRuntimeStructCore(type.Components[0]);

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

        if (!this.JudgeTestTarget(test, test.Right, target, test.Right, target, uses, applied))
        {
            return null;
        }

        // SPEC 3.8: Never fits a valid operand position, but supplies no value or Boolean exit.
        // Do not invent an object Type for it or skip the target/transfer checks above.
        if (!ReferenceEquals(operand, BoundType.Never))
        {
            // SPEC 13.6.4, 3.4.3: the handle the operand selects through safe value-reference layers, which the publisher counts
            // by the same terminal (HirPublisher.Layers).
            var handle = this.OperandTerminal(test.Left, operand);
            if (this.HasRuntimeTypeDependency(handle))
            {
                return this.RecordPending(test, BindingRequirement.Unsupported, []);
            }

            if (!IsStructHandle(handle))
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

        HirTables.WriteRuntimeTest(test, plan);
        return Complete(test, BoundType.Boolean);
    }

    // SPEC 13.6.4: whether a formed Type, written at `written` as (part of) `type`, may be the target of a test or cast, whose failure is recorded at
    // `site`; `uses` and `applied` count what was asked before `type` was formed.
    private bool JudgeTestTarget(Koto site, Koto syntax, BoundType type, Koto written, BoundType? target, int uses, int applied)
    {
        // Written annotations are invalid even when the otherwise formed target has an unsupported dependency.
        if (this.ImportedOrigin(syntax) is not null)
        {
            this.Record(site, BindingRequirement.InvalidTypeFormation, []);
            return false;
        }

        // SPEC 13.6.4: a target that is itself a Type parameter or an associated Type, by an alias too (18.2.2), is invalid; a struct Core
        // whose Type arguments depend on them is valid but not implemented.
        var associated = HirTables.Symbol(this.Expanded(written))?.Kind == BindingSymbolKind.AssociatedType;
        if (!associated && target is { IsAbstractType: false } && this.HasRuntimeTypeDependency(target))
        {
            // SPEC 23.1.2: the inputs of a withheld target are the projections it holds, judged after the bodies.
            this.RecordPending(site, BindingRequirement.Unsupported, Withheld(syntax, type) ? this.ProjectionCauses(syntax, uses, applied) : this.FailedInput(syntax) is { } input ? [input] : []);
            return false;
        }

        if (associated || target is null || !IsRuntimeStructCore(target))
        {
            // Without a target, a cast's Type is no `s/D` (BindCastTarget, SPEC 13.6.5): role 3, "target".
            this.Record(site, BindingRequirement.InvalidTypeFormation, target is null ? [new(ProblemFactKind.Related, this.FactSite(site), 3)] : []);
            return false;
        }

        // SPEC 13.6.4: the target's object form has to be formable, which an opt-out forbids.
        if (target.Symbol?.ObjectPayloadOptOut is { } renounced)
        {
            this.FailObjectPayload(site, renounced);
            return false;
        }

        return true;
    }

    // SPEC 18.2.2: what a target writes, with each named alias that it is replaced by what the alias stands for.
    private Koto Expanded(Koto target)
    {
        var node = UseNode(target);
        while (this.NamedAliasOf(node) is { } alias)
        {
            node = UseNode(alias.TargetSyntax);
        }

        return node;
    }

    // SPEC 13.6.5: the target `s/D` of a checked cast, judged at itself; null for a failed one.
    private BoundType? BindCastTarget(Koto written, BindingScope scope)
    {
        var (uses, applied) = (this.projectionUses.Count, this.associatedApplications.Count);

        // The outer layer has the Origin of what the cast borrows, so none is formed for it.
        if (this.BindType(written, scope, this.TypeContext(written) with { SuppressOuter = true }) is not { } target)
        {
            return null;
        }

        var core = target.HandleMode is not null || target.IsObjectBorrow ? target.Components[0] : null;
        var layer = this.Expanded(written);
        return this.JudgeTestTarget(written, written, target, layer is TypeSemanticsKoto { Type: { } inner } ? inner : layer, core, uses, applied) ? target : null;
    }

    // SPEC 13.6.5, 14.10.1: the checked cast `E as x: s/D`: the target `written` first, then `E`, as a test does. The operand is the handle that `E`
    // selects through safe reference layers, below the Some of one Option where it ends there. The cast is the upcast to `s/D` with the
    // test in place of the static proof (13.6.1): the row of the handle and `s` gives the operation, the path of the handle its access.
    // False once it failed the term.
    private bool BindCheckedCast(PatternPlan plan, SyntaxFormKoto term, Koto name, Koto written, BoundType? bound, BindingScope scope)
    {
        var expression = plan.Expression;
        if (this.BindCastTarget(written, scope) is not { } target || bound is null)
        {
            this.CompleteUntyped(term, written, expression);
            return false;
        }

        // A bare Place is tested and borrowed in place, any other operand in the Subject that holds it.
        var inPlace = this.BorrowsInPlace(expression, bound);
        plan.Mode = inPlace ? SubjectMode.Shared : SubjectMode.ByValue;
        var reach = new PatternReach(PatternAccessMode.Owned, null, OwnedPart: true);
        var matched = bound.HasAbstractPart ? this.CallableContractType(bound, this.ConstraintScope(expression)) : bound;
        var handle = this.SelectLayers(plan, matched, structural: true, scope, ref reach, out var layers);
        if (ReferenceEquals(handle.Symbol, this.Library.Option))
        {
            this.AddTest(plan, matched, handle, reach, layers, AdtDef.Case(handle, this.Library.OptionSome), end: 3);
            matched = handle.Components[0];
            handle = this.SelectLayers(plan, matched, structural: true, scope, ref reach, out layers);
        }

        this.AddTest(plan, matched, handle, reach, layers, null, plan.PositionStorage.Count + 2);
        var cast = plan.PositionStorage.Count - 1;
        if (NeverFits(bound))
        {
            // SPEC 3.8, 13.6.5: Never fits the operand and supplies no object, so the name is a local without a value, whose borrow nothing limits.
            var never = target.IsObjectBorrow ? this.types.Reference(target.Semantics, target.Components[0], BoundOrigin.Static) : target;
            this.BindPattern(name, never, scope, plan, cast, 0, reach);
            return true;
        }

        if (this.HasRuntimeTypeDependency(handle))
        {
            this.RecordPending(term, BindingRequirement.Unsupported, []);
            return false;
        }

        var given = IsStructHandle(handle) ? this.types.Reference(target.Semantics, handle.Components[0]) : null;
        if (given is null || ExplicitAdaptationPlan.Select(this, handle, given, out _) == ConversionBinding.None)
        {
            this.RecordTypeMismatch(term, expression, bound, target, ComparisonFailure.Shape);
            return false;
        }

        if (this.CheckRuntimeTestTypeConstraints(new(bound, target.Components[0]), scope, term) is not ConstraintProof.Proven and var formed)
        {
            this.RequireConstraint(term, formed, this.capabilityMode);
            return false;
        }

        if (this.CompleteTarget(term, expression, handle.Components[0], target.Components[0]) is not { } view)
        {
            return false;
        }

        if (target.HandleMode is not null)
        {
            // SPEC 13.6.1, 13.6.5: an owning `s` takes the handle itself, which a temporary or `P@move` gives and no reference layer does.
            if (inPlace || reach.Access != PatternAccessMode.Owned)
            {
                this.FailAcquisition(term, BindingRequirement.TransferRequired, expression);
                return false;
            }

            this.BindPattern(name, this.types.Reference(target.Semantics, view), scope, plan, cast, 0, reach);
            return true;
        }

        var exclusive = given.Semantics == SemanticsKind.ObjUniq;
        if (this.LendObject(plan, handle, given, reach, inPlace, scope) is not { } lent)
        {
            this.RecordWrite(term, reach.Access == PatternAccessMode.Shared ? BindingRequirement.SharedPathAccess : this.BorrowFailure(expression, exclusive), expression);
            return false;
        }

        // SPEC 13.6.1: a stored `objref` is Copied, from the operand itself as a value; any other handle lends its object.
        var copied = handle.Semantics == SemanticsKind.ObjRef;
        var path = copied ? new PatternReach(PatternAccessMode.Owned, null, OwnedPart: false)
            : new(exclusive ? PatternAccessMode.Exclusive : PatternAccessMode.Shared, lent.Origin, OwnedPart: false);
        this.BindPattern(name, copied ? this.types.Rebuild(handle, [view], handle.Origin, []) : view, scope, plan, cast, 0, path);
        if (inPlace && !(copied && cast == 0 && layers == 0))
        {
            (plan.SubjectBorrow, plan.Mode) = (lent, exclusive ? SubjectMode.Exclusive : SubjectMode.Shared);
        }

        return true;
    }

    // SPEC 13.6.5 Target completion: the View that a cast of a handle over `core` gives, `target` as formed (TypePosition.TestTarget): `core` or the
    // base of it that the target names has the bindings that `core` gives there, its erasure judged (15.8.1); any other target keeps its
    // own, with which it is Owned, as the payload of an object that has it is. Null once it failed the term.
    private BoundType? CompleteTarget(SyntaxFormKoto term, Koto operand, BoundType core, BoundType target)
    {
        var known = this.NamedBase(core, target, out var invalid);
        if (invalid is not null)
        {
            return this.CompleteUntyped(term, invalid);
        }

        return known is null || this.RequireObjectErasure(term, operand, core, known) ? known ?? target : null;
    }

    // SPEC 13.6.1, 13.6.5, 3.4.3: the borrow `given`, an object borrow without its Origin, of the object whose handle a cast's path reaches; null
    // where the path does not lend it so. A handle that may stand in the operand's own storage is lent as `@objref` or `@objuniq` lends it;
    // one below reference layers exclusively only where every layer, and the operand's own path, is exclusive.
    private BoundType? LendObject(PatternPlan plan, BoundType handle, BoundType given, in PatternReach reach, bool inPlace, BindingScope scope)
    {
        var expression = plan.Expression;
        BoundType? own = null;
        if ((reach.OwnedPart && !this.AdaptObjectBorrow(expression, given, handle, scope, true, out own, out _, out _)) ||
            (given.Semantics == SemanticsKind.ObjUniq && (reach.Access == PatternAccessMode.Shared || (inPlace && this.ReachedThroughShared(expression)))))
        {
            return null;
        }

        // The Origin that the layers and an object borrow reach: past exclusive ones alone, the operand's path contains it too (15.6.3).
        var copied = handle.Semantics == SemanticsKind.ObjRef;
        var origin = handle.IsObjectBorrow ? this.MeetLayer(reach.Origin, handle.Origin, shared: copied) : reach.Origin;
        origin = inPlace && !copied && reach.Access != PatternAccessMode.Shared ? this.PathReborrowOrigin(expression, origin) : origin;
        return this.types.Reference(given.Semantics, given.Components[0], origin ?? own!.Origin);
    }

    private ConstraintProof CheckRuntimeTestTypeConstraints(BoundRuntimeTypeTest test, BindingScope scope, QuerySite site)
        => CombineProof(this.CheckTypeConstraints(test.OperandType, scope, site), this.CheckTypeConstraints(test.TargetType, scope, site), true);
}
