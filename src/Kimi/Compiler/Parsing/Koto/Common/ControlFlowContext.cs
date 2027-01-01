// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

/// <summary>Determines syntactic transfer targets and contexts independently of type inference and reachability.</summary>
public static partial class KotoHelper
{
    /// <summary>Gets whether a node transfers control, and the lexical target it resolves to without inspecting operand types or
    /// reachability (SPEC 14.5.2): a jump's, or a try's, whose failure return is a `return` at its position, with that return's target
    /// and restrictions (SPEC 17.3).</summary>
    /// <param name="node">An attached node.</param>
    /// <param name="target">The target; null if lookup is blocked or the named target has the wrong kind, and for a node that does not
    /// transfer.</param>
    /// <returns>Whether the node is a jump or a try.</returns>
    public static bool TransfersControl(Koto node, out Koto? target)
    {
        target = null;
        var jump = node as JumpKoto;
        if (jump is null && node is not TryKoto)
        {
            return false;
        }

        Koto child = node;
        for (var parent = child.Parent; parent is not null; child = parent, parent = parent.Parent)
        {
            if (parent is DeferredBlockKoto deferred && child == deferred.Body)
            {
                target = node is ExitKoto { Label: null } ? deferred : null;
                return true;
            }

            if (IsFunctionBody(parent, child))
            {
                target = node is ReturnKoto or TryKoto && parent is not FunctionKoto { IsGenerated: true } ? parent : null;
                return true;
            }

            if (parent is FunctionKoto function && IsParameterDefault(function, child))
            {
                return true; // Defaults cannot transfer into the declaration's enclosing execution.
            }

            if (jump is not null && parent is LabeledKoto labeled && child == labeled.Target && jump.Label == labeled.Label &&
                IsInsideLabeledBody(jump, labeled))
            {
                target = jump switch
                {
                    ExitKoto when labeled.Target is ForKoto or WhileKoto or LoopKoto or DoKoto => labeled.Target,
                    YieldKoto when labeled.Target is IfKoto or MatchKoto => labeled.Target,
                    ContinueKoto when labeled.Target is ForKoto or WhileKoto or LoopKoto => labeled.Target,
                    _ => null,
                };
                return true;
            }

            if (jump is ExitKoto { Label: null } or ContinueKoto { Label: null } &&
                (IsIterationBody(parent, child) || (jump is ExitKoto && IsDoBody(parent, child))))
            {
                target = parent;
                return true;
            }

            if (jump is YieldKoto { Label: null } && IsSelectionBody(parent, child))
            {
                target = parent;
                return true;
            }
        }

        return true;
    }

    /// <summary>Tests lexical unsafe permission without inheriting it across function bodies.</summary>
    /// <param name="node">The operation to inspect.</param>
    /// <returns>Whether an enclosing Unsafe Block grants permission.</returns>
    public static bool IsUnsafeContext(Koto node)
    {
        Koto child = node;
        for (var parent = child.Parent; parent is not null; child = parent, parent = parent.Parent)
        {
            if (IsFunctionBody(parent, child))
            {
                return false;
            }

            if (parent is UnsafeBlockKoto)
            {
                return true;
            }
        }

        return false;
    }

    internal static bool IsInsideLabeledBody(Koto node, LabeledKoto labeled)
    {
        Koto child = node;
        for (var parent = child.Parent; parent is not null && parent != labeled; child = parent, parent = parent.Parent)
        {
            if (parent == labeled.Target)
            {
                return IsIterationBody(parent, child) || IsSelectionBody(parent, child) || IsDoBody(parent, child);
            }
        }

        return false;
    }

    /// <summary>Gets the innermost verification message between a node and its target, which no transfer may leave (SPEC 17.6.3).</summary>
    /// <param name="node">An attached node.</param>
    /// <param name="target">The construct around the node that it transfers to; null where the lookup finds none.</param>
    /// <returns>The message left, or null when the target is inside every message around the node.</returns>
    internal static Koto? LeftMessage(Koto node, Koto? target)
    {
        var child = node;
        for (var parent = child.Parent; parent is not null && child != target; child = parent, parent = parent.Parent)
        {
            if (parent is TestVerificationKoto verification && child == verification.Message)
            {
                return child;
            }
        }

        return null;
    }

    internal static Koto UnwrapParentheses(Koto node)
    {
        while (node is ParenthesizedKoto parentheses)
        {
            node = parentheses.Operand;
        }

        return node;
    }

    // SPEC 14.10.1: the construct whose condition holds a named term, by itself or, misplaced, under an `or`, a `not` or parentheses
    // (NamesTerm's search from the other end); null for a term misplaced anywhere else, a value that names nothing.
    internal static Koto? ConditionOwner(Koto term)
    {
        while (term.Parent is BinaryKoto { Akind: KotoKind.And or KotoKind.Or } or UnaryKoto { Akind: KotoKind.Not } or ParenthesizedKoto)
        {
            term = term.Parent;
        }

        return term.Parent switch
        {
            IfKoto or WhileKoto => term.Parent, // Their Bodies are blocks, which no term is.
            RequireKoto require when ReferenceEquals(term, require.Condition) => require,
            _ => null,
        };
    }

    // SPEC 14.10.1: whether a condition names a term, one that an `or`, a `not` or parentheses misplace included.
    internal static bool NamesTerm(Koto condition)
    {
        while (true)
        {
            switch (UnwrapParentheses(condition))
            {
                case SyntaxFormKoto { Akind: KotoKind.NamedTerm }:
                    return true;
                case UnaryKoto { Akind: KotoKind.Not } not:
                    condition = not.Operand;
                    break;
                case BinaryKoto { Akind: KotoKind.And or KotoKind.Or } logical when !NamesTerm(logical.Right):
                    condition = logical.Left;
                    break;
                case BinaryKoto { Akind: KotoKind.And or KotoKind.Or }:
                    return true;
                default:
                    return false;
            }
        }
    }

    internal static bool IsBodyExpression(Koto body) => body is ExpressionKoto and not CodeBlockKoto or FunctionKoto { IsAnonymous: true };

    // SPEC 14.7, 14.8: whether the child is a branch's or an arm's Body of its parent, the part the selection attached it as.
    internal static bool IsSelectionBody(Koto parent, Koto child)
        => child.SelectionRole == SelectionRole.Body && ReferenceEquals(child.Parent, parent);

    internal static bool IsParameterDefault(FunctionKoto function, Koto expression)
    {
        for (var i = 0; i < function.Parameters.Count; i++)
        {
            if (ReferenceEquals(function.Parameters[i].DefaultValue, expression))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsFunctionBody(Koto parent, Koto child)
        => (parent is FunctionKoto function && (child == function.Body || child == function.ExpressionBody)) ||
            (parent is PropertyAccessorKoto accessor && child == accessor.Body);

    private static bool IsDoBody(Koto parent, Koto child) => parent is DoKoto scoped && child == scoped.Body;

    private static bool IsIterationBody(Koto parent, Koto child) => parent switch
    {
        ForKoto f => child == f.Body,
        WhileKoto w => child == w.Body,
        LoopKoto l => child == l.Body,
        _ => false,
    };
}
