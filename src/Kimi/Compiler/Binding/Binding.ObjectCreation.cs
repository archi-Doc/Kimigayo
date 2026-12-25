// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // The creation call of a conversion bound as an object creation (BindObjectCreationCall below) of the current pass (IsCurrent); null
    // for any other conversion.
    internal InvocationKoto? CreationOf(ConversionKoto conversion)
        => this.IsCurrent(conversion) && HirTables.Conversion(conversion) == ConversionBinding.ObjectCreation ? HirTables.CreationStorage(conversion) : null;

    private static KimiDeclarationId ObjectFactoryId(SemanticsKind mode)
        => mode switch
        {
            SemanticsKind.Obj => KimiDeclarationId.MakeObj,
            SemanticsKind.Rc => KimiDeclarationId.MakeRc,
            _ => KimiDeclarationId.MakeArc,
        };

    // SPEC 13.6.2: inference finishes before the common creation/identity/upcast table.
    // The retained intrinsic call reuses acquisition, Loans, effects, cleanup and generation.
    private BoundType? BindObjectAdaptation(ConversionKoto conversion, BindingScope scope, BoundType source, BoundType target)
    {
        Complete(conversion.Right, target);
        var (from, to) = this.InOneForm(source, target, scope);
        var operation = ExplicitAdaptationPlan.Select(this, from, to, out var failure);
        if (operation == ConversionBinding.Identity)
        {
            return this.CompleteIdentity(conversion, source, target);
        }

        if (operation == ConversionBinding.None)
        {
            this.FailMismatch(conversion, conversion, source, target, failure); // The identity walk's failure (OE-417), as CheckAdaptationCase's None.
            return this.CompleteUntyped(conversion);
        }

        if (operation == ConversionBinding.ObjectUpcast)
        {
            return this.BindObjectUpcast(conversion, scope, source, target);
        }

        var verdict = this.CheckAdaptationCase(conversion, scope, source, target, operation, []);
        if (verdict != true)
        {
            return verdict is null ? this.Record(conversion, BindingRequirement.Unsupported, []) : this.CompleteUntyped(conversion);
        }

        return this.BindObjectCreationCall(conversion, scope, source, target);
    }

    private BoundType? BindObjectCreationCall(ConversionKoto conversion, BindingScope scope, BoundType source, BoundType target, bool selectedCase = false)
    {
        var id = ObjectFactoryId(target.Semantics);
        if (this.Library.GetSymbol(id) is not { } factory)
        {
            return this.Record(conversion, BindingRequirement.Internal, []);
        }

        var call = HirTables.CreationStorage(conversion);
        if (call is null || !call.Span.Equals(conversion.Span))
        {
            call = new InvocationKoto(conversion, new Koto[1]);
            HirTables.WriteCreationStorage(conversion, call);
        }

        var plan = HirTables.CallStorage(call);
        if (plan is null)
        {
            HirTables.WriteCallStorage(call, plan = new());
        }

        plan.Pin = new(factory, null, null, Unrestricted: true, plan.PinnedTypes([source]), null);
        ((Koto[])call.ArgumentNodes)[0] = conversion.Left;
        this.ResetSynthetic(call);
        if (selectedCase)
        {
            // Every row already proved the exact payload and acquisition. The written operand remains symbolic;
            // checking it again against one representative row would apply that row to the other cases.
            HirTables.WriteSymbol(call, this.ResolveObjectCreation(conversion, source, target, plan).Target);
            Complete(call, target);
        }
        else if (this.BindSynthesizedCall(conversion, call, scope) is null)
        {
            return this.CompleteUntyped(conversion, call);
        }

        Complete(conversion.Right, target);
        HirTables.WriteConversion(conversion, ConversionBinding.ObjectCreation);
        return Complete(conversion, target);
    }
}
