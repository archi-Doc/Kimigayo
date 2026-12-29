// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Compiler.Parsing;

/// <summary>What a word written directly after <c>@</c> is (SPEC 13.5.1, F.3.2); elsewhere, but for the Semantics names, it is an ordinary Name.</summary>
internal enum AtWordKind : byte
{
    /// <summary>No operation's word: the target is a Type.</summary>
    None,

    /// <summary><c>move</c> or <c>copy</c>: a target by itself, never a Semantics prefix.</summary>
    Acquisition,

    /// <summary><c>follow</c>: a postfix operation.</summary>
    Follow,

    /// <summary><c>wrap</c> or <c>bits</c>: an operation only directly before its Type arguments.</summary>
    TypeArguments,

    /// <summary>A built-in Semantics name: a target by itself, or before a <c>/</c> a prefix.</summary>
    Semantics,
}

/// <summary>The one classification of the words after <c>@</c>, which the grammar, Binding and hover read.</summary>
internal static class AtWords
{
    internal static AtWordKind KindOf(ReadOnlySpan<char> word) => word switch
    {
        Constants.MoveOperation or Constants.CopyOperation => AtWordKind.Acquisition,
        Constants.FollowOperation => AtWordKind.Follow,
        Constants.WrapOperation or Constants.BitsOperation => AtWordKind.TypeArguments,
        _ => SemanticsMaskHelper.TryParse(word, out SemanticsKind _) ? AtWordKind.Semantics : AtWordKind.None,
    };
}
