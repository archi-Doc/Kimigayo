// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // SPEC 13.6.2, 13.6.3, 15.7: the Library function that an operation's word calls and its Type argument, for a target or a handle of
    // Type `operand`; null where `operand` is no handle that the word takes.
    private static (KimiDeclarationId Function, BoundType Argument)? OperationFunction(string word, BoundType operand)
    {
        var weak = operand is { Symbol.LibraryDeclaration: KimiDeclarationId.Weak, Components: [var held] } ? held : null;
        return word switch
        {
            Constants.ExchangeOperation => (KimiDeclarationId.Exchange, operand),
            Constants.SwapOperation => (KimiDeclarationId.Swap, operand),
            Constants.CloneOperation when weak is not null => (KimiDeclarationId.CloneWeak, weak),
            Constants.UpgradeOperation when weak is not null => (KimiDeclarationId.Upgrade, weak),
            Constants.CloneOperation or Constants.DowngradeOperation when operand.HandleMode is { ExclusivePayload: false } || TryPairLayer(operand, out _, out _)
                => (word == Constants.CloneOperation ? KimiDeclarationId.Clone : KimiDeclarationId.Downgrade, operand),
            _ => null,
        };
    }

    // SPEC 13.6.2, 15.7: what an operation asks of its operand beyond the borrow of its word (BindConversion): a destination, as `=`
    // does, or a handle, taken at the fixed Type ref/H below the operand's ref and uniq layers. True where that decides the conversion.
    private bool BindOperationOperand(ConversionKoto conversion, string word, BoundType type, BindingScope scope, out BoundType? result)
    {
        result = null;
        var kind = AtWords.KindOf(word);
        if (kind == AtWordKind.Update && !this.DesignatesDestination(conversion.Left))
        {
            this.FailWrite(conversion, conversion.Left);
            return true;
        }

        if (kind != AtWordKind.Handle)
        {
            return false;
        }

        var handle = ComparisonReferent(type, out var layers);
        var taken = OperationFunction(word, handle) is not null;
        if (taken && layers == 0)
        {
            return false;
        }

        var adapted = !taken ? type
            : this.ExpectedAdaptation(conversion.Left, type, this.types.Reference(SemanticsKind.Ref, handle, type.Origin), this.ConstraintScope(conversion.Left));
        if (adapted is null)
        {
            this.CompleteUntyped(conversion, conversion.Left);
        }
        else if (!taken || adapted.Semantics != SemanticsKind.Ref || !ReferenceEquals(adapted.SafeReferent, handle))
        {
            this.RecordFirst(conversion, BindingRequirement.TypeMismatch);
        }
        else
        {
            Complete(conversion.Right, adapted);
            HirTables.WriteConversion(conversion, ConversionBinding.Identity);
            result = Complete(conversion, adapted);
        }

        return true;
    }

    // SPEC 13.6.2, 13.6.3, 15.7: an operation that calls a Library function (Parser.ParseOperationCall). Its first argument, the operand's
    // borrow, decides the function and the Type argument, with its Origins as they stand, so each binding pins them again before the call
    // is bound as any other. A Never operand has no Type to pin: the call infers it.
    private BoundType? BindAtOperation(InvocationKoto call, string word, BindingScope scope, BoundType? expected)
    {
        var plan = HirTables.CallStorage(call);
        if (plan is null)
        {
            HirTables.WriteCallStorage(call, plan = new());
        }

        if (this.BindIndependentArgument(call.ArgumentNodes[0], scope) is not { } borrow)
        {
            plan.Pin = null;
            return this.CompleteUnselected(call, scope, this.CompleteUntyped(call, call.ArgumentNodes[0]));
        }

        var (id, argument) = OperationFunction(word, borrow.SafeReferent ?? borrow) ?? (KimiDeclarationId.Clone, borrow);
        var function = this.Library.GetSymbol(id);
        plan.Pin = new(function, null, null, Unrestricted: true, plan.PinnedTypes(borrow.SafeReferent is null ? [] : [argument]), null);
        HirTables.WriteSymbol(call.Method!, function);
        HirTables.WriteState(call.Method!, BindingState.Resolved);
        return this.BindCall(call, scope, expected);
    }
}
