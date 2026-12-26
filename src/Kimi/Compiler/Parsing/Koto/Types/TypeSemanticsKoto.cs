// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Lexing;
using Kimi.Diagnostics;

namespace Kimi.Compiler.Parsing;

/// <summary>
/// Represents one semantics layer and its Origin, retaining the complete inner type.
/// </summary>
public sealed class TypeSemanticsKoto : TypeKoto
{
    /// <inheritdoc/>
    public override KotoKind Akind => KotoKind.TypeSemantics;

    /// <inheritdoc/>
    internal override int TypeComponentCount => this.Type is null ? 0 : 1;

    /// <inheritdoc/>
    internal override Koto TypeComponent(int index) => this.Type!;

    private SemanticsKind semanticsKind;

    /// <inheritdoc/>
    public override SemanticsKind SemanticsKind
        => this.isTransparentWrapper && this.Type is TypeKoto type ? type.SemanticsKind : this.semanticsKind;

    // A simple type stores its name here; a compound type stores its custom semantics parameter.
    // The two never coexist, so one slot keeps the node small.
    private string? nameOrSemanticsParameter;

    /// <inheritdoc/>
    public override string? SemanticsParameter
        => this.isTransparentWrapper && this.Type is TypeKoto type ? type.SemanticsParameter : this.Type is null || this.isConversionOperation ? null : this.nameOrSemanticsParameter;

    /// <summary>Gets the conversion operation <c>wrap</c> or <c>bits</c>, whose word and Type arguments as written <see cref="Type"/> holds (a
    /// <see cref="GenericsKoto"/>; SPEC 13.5.4, F.9.4), or null.</summary>
    public string? ConversionOperation => this.isConversionOperation ? this.nameOrSemanticsParameter : null;

    internal string? HoverOperation => this.ConversionOperation ?? (this.Type is null
        ? this.Identifier is "ref" or "uniq" or "obj" or "rc" or "arc" or "objref" or "objuniq" or "move" or "copy" or "follow" or "raw" ? this.Identifier : null
        : !this.isTransparentWrapper && this.SemanticsKind is not (SemanticsKind.Owner or SemanticsKind.Parameter) ? this.SemanticsKind.ToText() : null);

    private bool isConversionOperation;

    private TokenKind coreTypeToken;

    /// <summary>
    /// Gets the complete inner type, including any nested semantics and Origins.
    /// </summary>
    public Koto? Type { get; private set; }

    /// <summary>Gets the Origins written on this layer or Type name, or null, as on most Types.</summary>
    public OriginEntries? OriginEntries { get; private set; }

    /// <inheritdoc/>
    public override string? OriginName => (this.OriginExpression as IdentifierNameKoto)?.IdentifierName;

    private bool isTransparentWrapper;

    /// <summary>Gets the value of the first entry, where it names no slot.</summary>
    public Koto? OriginExpression => this.OriginEntries is { Items: [{ Slot: null } entry, ..] } ? entry.Value : null;

    /// <summary>Gets the leaf identifier; this alone does not identify the complete layered type.</summary>
    public override string Identifier
        => this.Type is TypeKoto simpleType
            ? simpleType.Identifier
            : this.Type is not null
            ? string.Empty
            : this.coreTypeToken.IsPrimitiveType()
            ? this.coreTypeToken.ToText()
            : this.nameOrSemanticsParameter ?? string.Empty;

    /// <summary>Gets a value indicating whether this layer writes any Origin annotation.</summary>
    internal bool HasOrigin => this.OriginEntries is not null;

    /// <summary>Gets a value indicating whether the Origin is written after <c>during</c>, thus after the body and its <c>?</c>, not in braces.</summary>
    internal bool WritesDuring => this.OriginEntries is { Items: [{ Kind: OriginEntryKind.Name }] };

    /// <summary>Gets the name of the first Origin that the list declares, or null.</summary>
    internal string? DeclaredOrigin
    {
        get
        {
            foreach (var entry in this.OriginEntries?.Items ?? [])
            {
                if (entry is { Kind: OriginEntryKind.Declaration, Value: IdentifierNameKoto name })
                {
                    return name.IdentifierName;
                }
            }

            return null;
        }
    }

    internal SourceSpan BorrowOriginSpan => this.OriginEntries?.Span ?? default;

    internal bool IsTransparentWrapper => this.isTransparentWrapper;

    /// <summary>Gets a value indicating whether this node is a named Type written directly, simple, qualified or generic, so that a
    /// trailing <c>during</c> binds the only slot of its schema (SPEC §15.3.1).</summary>
    internal bool IsNamedType => this.Type is null ? !this.coreTypeToken.IsPrimitiveType() : this.isTransparentWrapper && this.Type is not TypeKoto;

    /// <summary>Initializes a new instance of the <see cref="TypeSemanticsKoto"/> class for a simple named or primitive type with owner semantics.</summary>
    /// <param name="reader">The token reader.</param>
    /// <param name="typeToken">The type name token.</param>
    internal TypeSemanticsKoto(ref TokenReader reader, Token typeToken)
        : base(ref reader, typeToken.Span)
    {
        this.coreTypeToken = typeToken.Kind;
        this.semanticsKind = SemanticsKind.Owner;

        if (!this.coreTypeToken.IsPrimitiveType())
        {
            this.nameOrSemanticsParameter = reader.GetIdentifier(typeToken);
        }

        reader.Hover(this, typeToken.Span);
    }

    /// <summary>Initializes a new instance of the <see cref="TypeSemanticsKoto"/> class for a synthesized bare operation target such as <c>move</c>.</summary>
    /// <param name="reader">The token reader.</param>
    /// <param name="range">The source span of the generating syntax.</param>
    /// <param name="operation">The operation target name.</param>
    internal TypeSemanticsKoto(ref TokenReader reader, SourceSpan range, string operation)
        : base(ref reader, range)
    {
        this.coreTypeToken = TokenKind.Identifier;
        this.semanticsKind = SemanticsKind.Owner;
        this.nameOrSemanticsParameter = operation;
    }

    /// <summary>Initializes a new instance of the <see cref="TypeSemanticsKoto"/> class for the conversion operations <c>@wrap&lt;U&gt;</c> and <c>@bits&lt;U&gt;</c> (SPEC 13.5.4).</summary>
    /// <param name="reader">The token reader.</param>
    /// <param name="range">The source span of the operation and its Type arguments.</param>
    /// <param name="operation">The operation name, <c>wrap</c> or <c>bits</c>.</param>
    /// <param name="typeArguments">The operation word and its Type arguments as written (F.9.4's TypeArguments; Binding judges their number).</param>
    internal TypeSemanticsKoto(ref TokenReader reader, SourceSpan range, string operation, GenericsKoto typeArguments)
        : base(ref reader, range)
    {
        this.coreTypeToken = TokenKind.Identifier;
        this.semanticsKind = SemanticsKind.Owner;
        this.nameOrSemanticsParameter = operation;
        this.Type = typeArguments;
        this.isConversionOperation = true;
        typeArguments.Parent = this;
    }

    /// <summary>Initializes a new instance of the <see cref="TypeSemanticsKoto"/> class for a compound type with explicit semantics.</summary>
    /// <param name="reader">The token reader.</param>
    /// <param name="range">The complete source span.</param>
    /// <param name="type">The type to which the semantics applies.</param>
    /// <param name="semanticsKind">The ownership semantics.</param>
    /// <param name="semanticsParameter">The custom semantics parameter, if present.</param>
    internal TypeSemanticsKoto(
        ref TokenReader reader,
        SourceSpan range,
        Koto type,
        SemanticsKind semanticsKind,
        string? semanticsParameter)
        : base(ref reader, range)
    {
        this.semanticsKind = semanticsKind;
        this.nameOrSemanticsParameter = semanticsParameter;
        this.Type = type;
        type.Parent = this;
    }

    /// <summary>Initializes a new instance of the <see cref="TypeSemanticsKoto"/> class as a transparent wrapper that only carries an origin or a compound type.</summary>
    /// <param name="reader">The token reader.</param>
    /// <param name="range">The complete source span.</param>
    /// <param name="type">The wrapped type.</param>
    internal TypeSemanticsKoto(ref TokenReader reader, SourceSpan range, Koto type)
        : base(ref reader, range)
    {
        this.semanticsKind = SemanticsKind.Owner;
        this.Type = type;
        this.isTransparentWrapper = true;
        type.Parent = this;
    }

    /// <inheritdoc/>
    public override void WriteTo(ref IndentedStringBuilder builder)
        => this.WriteTypeTo(ref builder, writeBorrowOrigin: true);

    internal void WriteTypeTo(ref IndentedStringBuilder builder, bool writeBorrowOrigin)
    {
        this.WriteAttributeChainTo(ref builder, KotoWriteOptions.AppendSpace);

        if (this.isConversionOperation)
        {
            this.Type!.WriteTo(ref builder); // The GenericsKoto writes the operation word and its Type arguments.
            return;
        }

        if (this.Type is not null)
        {
            if (!this.isTransparentWrapper)
            {
                builder.Append(this.SemanticsKind == SemanticsKind.Parameter ? this.SemanticsParameter : this.SemanticsKind.ToText());
                this.WriteBracesTo(ref builder);
                builder.Append(Constants.SlashChar);
            }

            var needsParentheses = !this.isTransparentWrapper && (this.Type is FunctionTypeKoto or OptionalTypeKoto ||
                this.Type is TypeSemanticsKoto { Type: not null, IsTransparentWrapper: false, WritesDuring: true });
            if (needsParentheses)
            {
                builder.Append('(');
            }

            this.Type.WriteTo(ref builder);
            if (needsParentheses)
            {
                builder.Append(')');
            }
        }
        else
        {
            builder.Append(this.Identifier);
        }

        if (this.Type is null || this.isTransparentWrapper)
        {
            this.WriteBracesTo(ref builder);
        }

        if (writeBorrowOrigin)
        {
            this.WriteOriginTo(ref builder);
        }
    }

    /// <summary>Sets the Origins written on this layer or Type name; its span takes in what was written.</summary>
    /// <param name="origins">The Origins.</param>
    internal void SetOrigins(OriginEntries origins)
    {
        this.OriginEntries = origins;
        origins.AttachTo(this);
        this.Span = SourceSpan.FromBounds(this.Span.Start, Math.Max(this.Span.End, origins.Span.End));
    }

    /// <summary>Writes the Origin after <c>during</c>; nothing where none is.</summary>
    /// <param name="builder">The text.</param>
    internal void WriteOriginTo(ref IndentedStringBuilder builder)
    {
        if (!this.WritesDuring)
        {
            return;
        }

        var intersection = this.OriginExpression is BinaryKoto { Akind: KotoKind.And };
        builder.Append(intersection ? " during (" : " during ");
        this.OriginExpression!.WriteTo(ref builder);
        if (intersection)
        {
            builder.Append(')');
        }
    }

    protected override void ForEachChildSlot(ref ChildSlots slots)
    {
        this.Type = slots.Slot(this.Type);
        this.OriginEntries?.Walk(ref slots);
    }

    private void WriteBracesTo(ref IndentedStringBuilder builder)
    {
        if (!this.WritesDuring)
        {
            this.OriginEntries?.WriteTo(ref builder, '{', '}');
        }
    }
}
