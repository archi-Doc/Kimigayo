// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    private readonly List<Koto> objectErasureAliases = new();

    // One base-view operation's proof, or an immutable alias's: at a conversion or an alias it speaks of that node's own value, at a call of
    // the call's receiver, never of its result.
    internal readonly record struct ObjectErasureEvidence(BoundType Source, BoundType Target, FunctionKoto? Entry);

    private readonly ObjectErasureRows objectErasures;

    // Evidence belongs to this operation and source snapshot, never to every value of Source.
    internal bool TryGetObjectErasure(Koto use, out ObjectErasureEvidence evidence)
    {
        evidence = default;
        return this.IsCurrent(use) && this.objectErasures.TryGetValue(use, out evidence);
    }

    // SPEC 3.4.3: a field access lends the handle's payload in the access mode already checked by Binding.
    internal BoundType ObjectView(Koto source, BoundType handle, bool exclusive = false)
        => this.types.Reference(exclusive ? SemanticsKind.ObjUniq : SemanticsKind.ObjRef, handle.Components[0], this.PlaceOrigin(source));

    // SPEC 15.8.1: erasing a payload behind a view needs its complete data Type Owned. An Owned proof that read a region with no answer yet
    // (ValueIn's deferral fact, while a body is bound) is the erasure's obligation (BindingObligationKind.Owned), judged once the body is
    // bound (JudgeErasedOwned, the one deferral path; the owner's O-481 (b), R7-O2 A1+A2's D2): the view's evidence stands until then. So is
    // one proven over a payload that names an Origin, whose bounds may grow until then (ErasesToFunction; PLAN G2297).
    private bool RequireObjectErasure(Koto use, Koto operand, BoundType source, BoundType target)
    {
        if (this.SameStructuralPart(source, target))
        {
            return true;
        }

        var inherited = this.InheritsObjectErasure(operand, source, out var entry);
        if (entry is not null && this.RecordedFailure(entry) != BindingRequirement.None)
        {
            this.CompleteDependent(use, entry);
            return false;
        }

        var held = this.readsUnboundedRegion;
        this.readsUnboundedRegion = false;
        var proof = inherited ? ConstraintProof.Proven : this.ProveOwned(source, use);
        var deferred = this.formingBody.IsBody && (proof == ConstraintProof.Unknown ? this.readsUnboundedRegion : !inherited && source.MayNameOrigin);
        this.readsUnboundedRegion = held;
        if (proof == ConstraintProof.Proven || deferred)
        {
            this.objectErasures[use] = new(source, target, entry);
            if (deferred)
            {
                this.AddObligation(new(BindingObligationKind.Owned, use, BindingDeadline.BodyOrigins, source));
            }

            return true;
        }

        // SPEC 15.2.3: the record keeps the proposition `source is Owned` (its Constraint fact), whose subject and Contract it shows.
        this.RequireConstraint(use, proof, this.capabilityMode, proposition: this.InternConstraint(new(ConstraintKind.Contract, source, contract: this.Library.Owned)));
        return false;
    }

    // SPEC 6.4: an override's self arrived through the original slot's erased View.
    // Its immutable receiver binding, local aliases and immutable captures preserve that evidence; another
    // parameter of the same Type does not. Original virtual entries have no such premise.
    private bool InheritsObjectErasure(Koto operand, BoundType source, out FunctionKoto? entry)
    {
        var mark = this.objectErasureAliases.Count;
        try
        {
            if (!this.FindObjectErasure(operand, source, out entry))
            {
                return false;
            }

            // Each proven immutable alias is a reusable fact for this binding pass, not an Owned Type premise.
            for (var i = mark; i < this.objectErasureAliases.Count; i++)
            {
                this.objectErasures[this.objectErasureAliases[i]] = new(source, source, entry);
            }

            return true;
        }
        finally
        {
            this.objectErasureAliases.RemoveRange(mark, this.objectErasureAliases.Count - mark);
        }
    }

    // SPEC 6.4.5, 15.8.1: evidence is carried on by what hands the same object on, a conversion and an immutable alias, whose rows speak of
    // their own value; any other operand, such as a call, whose result may be another object, ends the walk.
    private bool FindObjectErasure(Koto operand, BoundType source, out FunctionKoto? entry)
    {
        entry = null;
        operand = KotoHelper.UnwrapParentheses(operand);
        for (var depth = 0; HirTables.TypeOf(operand) is { IsObjectBorrow: true } && depth <= this.nodes.Count; depth++)
        {
            if (operand is ConversionKoto && this.TryGetObjectErasure(operand, out var inherited) && ReferenceEquals(source, inherited.Target))
            {
                entry = inherited.Entry;
                return true;
            }

            if (operand is IdentifierNameKoto aliased && HirTables.Symbol(aliased) is { } value && this.ImmutableObjectAlias(value, out var initializer) is { } alias &&
                HirTables.TypeOf(initializer!) is { IsObjectBorrow: true })
            {
                if (this.TryGetObjectErasure(alias, out var cached) && ReferenceEquals(source, cached.Target))
                {
                    entry = cached.Entry;
                    return true;
                }

                this.objectErasureAliases.Add(alias);
                operand = KotoHelper.UnwrapParentheses(initializer!);
            }
            else if (operand is ConversionKoto conversion && HirTables.Conversion(conversion) is ConversionBinding.Identity or ConversionBinding.Transfer or ConversionBinding.Borrow or ConversionBinding.ObjectUpcast &&
                HirTables.TypeOf(conversion.Left) is { IsObjectBorrow: true })
            {
                operand = KotoHelper.UnwrapParentheses(conversion.Left);
            }
            else
            {
                break;
            }
        }

        if (operand is not IdentifierNameKoto identifier || HirTables.Symbol(identifier) is not { Kind: BindingSymbolKind.Parameter or BindingSymbolKind.Capture } receiver ||
            receiver.MutableCapture)
        {
            return false;
        }

        // SPEC 6.4.5: lexical self as a direct base call takes it (TyCtxt.EnclosingDeclaration, DECISIONS BU-53); an accessor is never an override.
        var scope = this.ConstraintScope(operand);
        if (this.types.EnclosingDeclaration(scope) is { Declaration: FunctionKoto { IsOverride: true } lexical } &&
            this.virtualOverrides.TryGetValue(lexical, out var implementation) && ReferenceEquals(source, implementation.ImplementingType) &&
            ReferenceEquals(receiver, this.BaseReceiver(scope.Function, lexical)))
        {
            entry = lexical;
            return true;
        }

        return false;
    }

    // The immutable name of another name's object, and what gives it that object: a `let` and its initializer, or a checked cast and its operand
    // (SPEC 13.6.5), whose evidence is the cast's own.
    private Koto? ImmutableObjectAlias(BindingSymbol value, out Koto? initializer)
    {
        for (var depth = 0; depth <= this.nodes.Count && !value.MutableCapture; depth++)
        {
            initializer = value switch
            {
                { Kind: BindingSymbolKind.Local, Declaration: VariableKoto { VariableKind: VariableKind.Let } local } => local.InitializerKoto,
                { Kind: BindingSymbolKind.Local, Declaration.Parent: SyntaxFormKoto { Akind: KotoKind.NamedTerm } cast } => cast.Operands[0],
                _ => null,
            };
            if (initializer is not null)
            {
                return value.Declaration is VariableKoto ? value.Declaration : value.Declaration.Parent;
            }

            if (value is not { Kind: BindingSymbolKind.Capture, Declaration: FunctionKoto declaration } || HirTables.ClosureStorage(declaration) is not { } closure)
            {
                break;
            }

            BindingSymbol? source = null;
            for (var i = 0; i < closure.Captures.Count; i++)
            {
                if (ReferenceEquals(closure.Captures[i].Environment, value))
                {
                    source = closure.Captures[i].Source;
                    break;
                }
            }

            if (source is null)
            {
                break;
            }

            value = source;
        }

        initializer = null;
        return null;
    }

    // SPEC 13.6.1, 13.6.5: the View Target `core` or the base of it that a target names, as `core` has it; null where the target names none, or
    // where a declaration on the way to it is `invalid`.
    private BoundType? NamedBase(BoundType core, BoundType target, out Koto? invalid)
    {
        invalid = null;
        for (var parent = core; parent is not null; parent = AdtDef.Base(this.types, parent))
        {
            if (parent.Symbol is { } symbol && HirTables.State(symbol.Declaration) == BindingState.Invalid)
            {
                invalid = symbol.Declaration;
                return null;
            }

            if (this.SameStructuralPart(parent, target))
            {
                return parent;
            }
        }

        return null;
    }

    // SPEC 13.6.2: an object upcast: its Types (ObjectUpcastFits), then the handle it moves or the object it borrows (ObjectUpcastResult).
    private BoundType? BindObjectUpcast(ConversionKoto conversion, BindingScope scope, BoundType actual, BoundType target)
        => this.ObjectUpcastFits(conversion, conversion.Left, actual, target) ? this.ObjectUpcastResult(conversion, scope, actual, target) : null;

    // Whether the target's View Target is a base of the operand's object Type that fits the target and whose erasure holds, a requirement
    // of `use`; false once a failure is recorded or depends on an invalid declaration.
    private bool ObjectUpcastFits(Koto use, Koto operand, BoundType actual, BoundType target)
    {
        var core = actual.Components[0];
        if (this.NamedBase(core, target.Components[0], out var invalid) is not { } parent)
        {
            _ = invalid is null ? this.FailMismatch(use, use, actual, target, ComparisonFailure.Shape) : this.CompleteUntyped(use, invalid);
            return false;
        }

        // SPEC 13.6.1, 15.8.1, 23.1.2: the matched base under the target's layer fits the target, and the payload's erasure
        // holds; both are judged, their inputs independent.
        var fits = this.FitsResult(ConversionBinding.ObjectUpcast, parent, target, operand, out var failure);
        if (!fits)
        {
            this.FailMismatch(use, use, actual, target, failure);
        }

        return this.RequireObjectErasure(use, operand, core, target.Components[0]) && fits;
    }

    // An upcast whose Types fit: the handle a Place gives up, or the object it borrows, named by BorrowFailure when the Place does not lend.
    private BoundType? ObjectUpcastResult(ConversionKoto conversion, BindingScope scope, BoundType actual, BoundType target)
    {
        BoundType result;
        if (target.HandleMode is not null)
        {
            if (this.IsBarePlace(conversion.Left) && this.ProveCopy(actual, this.ConstraintScope(conversion), conversion) is not ConstraintProof.Proven and var copyProof)
            {
                return this.ProofRestsOnLimit(conversion, copyProof) ? null : this.FailAcquisition(conversion, BindingRequirement.TransferRequired, conversion.Left);
            }

            result = target;
        }
        else
        {
            if (!this.AdaptObjectBorrow(conversion.Left, target, actual, scope, true, out var borrowed, out _, out _))
            {
                return this.RecordWrite(conversion, this.BorrowFailure(conversion.Left, target.Semantics == SemanticsKind.ObjUniq), conversion.Left);
            }

            result = this.types.Intern(BoundTypeKind.Semantics, null, target.Semantics, [target.Components[0]], origin: borrowed.Origin);
            if (target.Origin is not null)
            {
                if (!this.CheckTypeUse(result, target, conversion, OriginVariance.Covariant, out var failure))
                {
                    return failure.IsCondition ? this.RecordMismatch(conversion, conversion, result, target, failure)
                        : this.Record(conversion, BindingRequirement.InvalidAssignment, []);
                }

                result = target;
            }
        }

        Complete(conversion.Right, result);
        HirTables.WriteConversion(conversion, ConversionBinding.ObjectUpcast);
        return Complete(conversion, result);
    }

    /// <summary>The `objectErasures` family's one accessor (DECISIONS BU-220): a pass family, an operation's or an immutable alias's
    /// erased-view evidence kept in its node's module's NodeColumns at its SyntaxId; absent after a pass until the column's first write.
    /// Its members keep the names its readers use.</summary>
    private readonly struct ObjectErasureRows(Binding binding)
    {
        internal ObjectErasureEvidence this[Koto use]
        {
            set => HirTables.Of(use).Families.ObjectErasures.Ref(use.SyntaxId, binding) = value;
        }

        // A present row's Source is a Type, so the column's default, an absent row, has none.
        internal bool TryGetValue(Koto use, out ObjectErasureEvidence evidence)
            => (evidence = use.SyntaxOwner is { } table ? HirTables.In(table).Families.ObjectErasures.Get(use.SyntaxId, binding) : default).Source is not null;
    }
}
