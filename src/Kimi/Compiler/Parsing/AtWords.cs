// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Compiler.Parsing;

/// <summary>What a word directly after <c>@</c> is (SPEC 13.5.1, F.3.2); <see cref="AtWords.KindOf"/> lists the words.</summary>
internal enum AtWordKind : byte
{
    /// <summary>The target is a Type.</summary>
    None,

    /// <summary>A target by itself, never a Semantics prefix.</summary>
    Acquisition,

    /// <summary>A postfix operation.</summary>
    Follow,

    /// <summary>An operation only directly before its Type arguments.</summary>
    TypeArguments,

    /// <summary>A built-in Semantics name: a target by itself, or before a <c>/</c> a prefix.</summary>
    Semantics,

    /// <summary>A call with the handle, borrowed shared.</summary>
    Handle,

    /// <summary>A call with the Place, borrowed exclusively, and one Expression in parentheses.</summary>
    Update,
}

/// <summary>The one classification of the words after <c>@</c>, which the grammar, Binding and hover read.</summary>
internal static class AtWords
{
    internal static AtWordKind KindOf(ReadOnlySpan<char> word) => word switch
    {
        Constants.MoveOperation or Constants.CopyOperation => AtWordKind.Acquisition,
        Constants.FollowOperation => AtWordKind.Follow,
        Constants.WrapOperation or Constants.BitsOperation => AtWordKind.TypeArguments,
        Constants.CloneOperation or Constants.DowngradeOperation or Constants.UpgradeOperation => AtWordKind.Handle,
        Constants.ExchangeOperation or Constants.SwapOperation => AtWordKind.Update,
        _ => SemanticsMaskHelper.TryParse(word, out SemanticsKind _) ? AtWordKind.Semantics : AtWordKind.None,
    };

    /// <summary>The Semantics that a word gives its operand: its own, or the borrow that its call takes; null for any other word.</summary>
    internal static SemanticsKind? SemanticsOf(ReadOnlySpan<char> word) => KindOf(word) switch
    {
        AtWordKind.Handle => SemanticsKind.Ref,
        AtWordKind.Update => SemanticsKind.Uniq,
        _ => SemanticsMaskHelper.TryParse(word, out SemanticsKind semantics) ? semantics : null,
    };
}
