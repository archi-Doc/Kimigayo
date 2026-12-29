// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Lexing;
using Kimi.Diagnostics;

namespace Kimi.Compiler.Parsing;

/// <summary>
/// Represents a function or method invocation expression.
/// </summary>
/// <remarks>
/// Contract (DECISIONS R7-M210): <see cref="Method"/> is the written callee's syntax, and it is null for a pinned call, a call
/// Binding makes with its target fixed on its plan's pin by its creator (R7-M210 lists the creators), whose callee has no syntax, but not
/// for an operation such as <c>P@exchange(v)</c>, a written call whose callee is the word and whose target is pinned too. Method
/// is never a test of pinned-ness. A reader that needs a callee, its Type arguments, its group or its kind reads the call's target
/// (CallTarget); a reader of a written-callee fact (its name, its publication, its import environment, a record's site, its text) reads
/// it only when present; a reader that only written or unpinned calls reach asserts it, and a pinned call there is a broken contract.
/// Any other compiler-made call keeps the callee it is built with. WriteTo prints a pinned call's arguments only, and an operation as
/// written: its first argument is the operand with the word.
/// </remarks>
public sealed class InvocationKoto : ApplicationKoto
{
    internal InvocationKoto(Koto root, Koto method, IReadOnlyList<Koto> arguments)
        : base(root, method, arguments)
    {
    }

    // A pinned call (the contract above): its creator writes its target on its plan before the call is bound.
    internal InvocationKoto(Koto root, IReadOnlyList<Koto> arguments)
        : base(root, null, arguments)
    {
    }

    /// <inheritdoc/>
    public override KotoKind Akind => KotoKind.Invocation;

    /// <summary>Gets the written callee, or null for a pinned call (the contract above).</summary>
    public Koto? Method => this.Target;

    // Allocated only when at least one argument is labeled.
    private string?[]? argumentLabels;

    /// <summary>Gets the argument labels in argument order. A positional argument has a null label. A call without a label forms its
    /// list on each read and stores none (PLAN G1072: no compiler reader, and a read never writes a frozen node).</summary>
    public IReadOnlyList<string?> ArgumentLabels
        => this.argumentLabels ?? new string?[this.ArgumentNodes.Count];

    /// <summary>Initializes a new instance of the <see cref="InvocationKoto"/> class.</summary>
    /// <param name="reader">The token reader.</param>
    /// <param name="range">The complete source span.</param>
    /// <param name="method">The expression being invoked.</param>
    /// <param name="arguments">The invocation arguments.</param>
    /// <param name="argumentLabels">The argument labels in argument order, or <see langword="null"/> when no argument is labeled.</param>
    public InvocationKoto(
        ref TokenReader reader,
        SourceSpan range,
        Koto method,
        IReadOnlyList<Koto>? arguments,
        string?[]? argumentLabels = null)
        : base(ref reader, range, method, arguments)
    {
        if (argumentLabels is not null && argumentLabels.Length != (arguments?.Count ?? 0))
        {
            throw new ArgumentException("The number of argument labels must match the number of arguments.", nameof(argumentLabels));
        }

        this.argumentLabels = argumentLabels;
    }

    /// <summary>Initializes a new instance of the <see cref="InvocationKoto"/> class.</summary>
    /// <param name="reader">The token reader.</param>
    /// <param name="method">The expression being invoked.</param>
    /// <param name="arguments">The invocation arguments.</param>
    /// <param name="argumentLabels">The argument labels in argument order, or <see langword="null"/> when no argument is labeled.</param>
    public InvocationKoto(
        ref TokenReader reader,
        Koto method,
        IReadOnlyList<Koto>? arguments,
        string?[]? argumentLabels = null)
        : this(
            ref reader,
            SourceSpan.FromBounds(
                method.Span.Start,
                Math.Max(method.Span.End, arguments is not { Count: > 0 } ? 0 : arguments[^1].Span.End)),
            method,
            arguments,
            argumentLabels)
    {
    }

    /// <summary>Gets the label of an argument, or <see langword="null"/> for a positional argument.</summary>
    /// <param name="index">The argument index.</param>
    /// <returns>The label, or <see langword="null"/>.</returns>
    public string? GetArgumentLabel(int index)
        => this.argumentLabels?[index];

    /// <inheritdoc/>
    public override void WriteTo(ref IndentedStringBuilder builder)
    {
        if (this.Method is TypeSemanticsKoto)
        {
            this.ArgumentNodes[0].WriteTo(ref builder);
            if (this.ArgumentNodes is [_, var value])
            {
                builder.Append(Constants.OpenParenthesisChar);
                value.WriteTo(ref builder);
                builder.Append(Constants.CloseParenthesisChar);
            }

            return;
        }

        this.Method?.WriteTo(ref builder); // A pinned call's callee has no text.
        this.WriteArgumentsTo(ref builder, Constants.OpenParenthesisChar, Constants.CloseParenthesisChar, this.argumentLabels);
    }
}
