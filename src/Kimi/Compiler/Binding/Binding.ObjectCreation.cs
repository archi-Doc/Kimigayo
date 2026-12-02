// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // The creation call of a conversion bound as an object creation (BindObjectCreationCall below) of the current pass (IsCurrent); null
    // for any other conversion.
    internal InvocationKoto? CreationOf(ConversionKoto conversion)
        => this.IsCurrent(conversion) && conversion.ConversionBinding == ConversionBinding.ObjectCreation ? conversion.CreationStorage : null;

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
        var operation = ExplicitAdaptationPlan.Select(this, source, target);
        if (operation == ConversionBinding.Identity)
        {
            return this.CompleteIdentity(conversion, source, target);
        }

        if (operation == ConversionBinding.ObjectUpcast)
        {
            return this.BindObjectUpcast(conversion, scope, source, target);
        }

        var verdict = this.CheckAdaptationCase(conversion, scope, source, target, operation, []);
        if (verdict != true)
        {
            return verdict is null ? this.Fail(conversion, BindingFailure.Unsupported) : Complete(conversion, null);
        }

        return this.BindObjectCreationCall(conversion, scope, source, target);
    }

    private BoundType? BindObjectCreationCall(ConversionKoto conversion, BindingScope scope, BoundType source, BoundType target, bool selectedCase = false)
    {
        var id = ObjectFactoryId(target.Semantics);
        if (this.Library.GetSymbol(id) is not { } factory)
        {
            return this.Fail(conversion, BindingFailure.Internal);
        }

        var call = conversion.CreationStorage;
        if (call is null || !call.Span.Equals(conversion.Span))
        {
            var callee = new SyntheticKoto(conversion) { Parent = conversion };
            call = new InvocationKoto(conversion, callee, new Koto[1]);
            conversion.CreationStorage = call;
        }

        ((SyntheticKoto)call.Method!).Resolve(factory);
        var plan = call.CallStorage ??= new();
        plan.Pin = new(factory, null, null, Unrestricted: true, plan.PinnedTypes([source]), null);
        ((Koto[])call.ArgumentNodes)[0] = conversion.Left;
        this.ResetSynthetic(call);
        if (selectedCase)
        {
            // Every row already proved the exact payload and acquisition. The written operand remains symbolic;
            // checking it again against one representative row would apply that row to the other cases.
            call.BoundSymbol = this.ResolveObjectCreation(conversion, source, target, call.CallStorage ??= new()).Target;
            Complete(call, target);
        }
        else if (this.BindSynthesizedCall(conversion, call, scope) is null)
        {
            return Complete(conversion, null);
        }

        Complete(conversion.Right, target);
        conversion.ConversionBinding = ConversionBinding.ObjectCreation;
        return Complete(conversion, target);
    }
}
