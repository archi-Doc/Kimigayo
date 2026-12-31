// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Lexing;
using Kimi.Diagnostics;

namespace Kimi.Compiler.Parsing;

/// <summary>Identifies a Property accessor kind.</summary>
public enum PropertyAccessorKind : byte
{
    /// <summary>A getter.</summary>
    Get,

    /// <summary>A setter.</summary>
    Set,
}

/// <summary>The inputs an accessor's execution view takes (SPEC 11.3): its receiver <c>self</c>, then its input <c>value</c>.</summary>
[Flags]
internal enum AccessorInputs : byte
{
    /// <summary>Neither.</summary>
    None = 0,

    /// <summary>The receiver <c>self</c>.</summary>
    Receiver = 1,

    /// <summary>The input <c>value</c>.</summary>
    Input = 2,
}

/// <summary>Represents a Property accessor declaration.</summary>
public sealed class PropertyAccessorKoto : DeclarationKoto, IOriginClauseOwner
{
    List<OriginRelationKoto>? IOriginClauseOwner.OriginClauses { get; set; }

    /// <inheritdoc/>
    public override KotoKind Akind => KotoKind.PropertyAccessor;

    /// <summary>Gets the Origin header that the signature writes before its inputs, or null, as on most accessors (SPEC 15.3.4).</summary>
    public OriginEntries? OriginHeader { get; private set; }

    /// <summary>
    /// Gets the Origin parameters of the accessor's signature (SPEC 15.3.4). The parser never writes them; Binding supplies the names
    /// that the signature declares, in its header or in its Types.
    /// </summary>
    public IReadOnlyList<string> Origins { get; internal set; } = [];

    /// <summary>Gets the accessor access restriction.</summary>
    public ModifierKind Modifier { get; private set; }

    /// <summary>Gets the accessor kind.</summary>
    public PropertyAccessorKind AccessorKind { get; private set; }

    /// <summary>Gets the custom accessor body, or <see langword="null"/> for a bodyless accessor.</summary>
    public Koto? Body { get; private set; }

    /// <summary>Gets the Type the accessor results in, the place of a record of its result: its Property's Type for a getter
    /// (SPEC 11.3, 11.4), <see langword="null"/> for a setter, which results in Unit. It is no child of the accessor.</summary>
    public Koto? ResultType => this.AccessorKind == PropertyAccessorKind.Get ? (this.Parent as PropertyKoto)?.TypeKoto : null;

    /// <summary>Gets the explicit self parameter Type, or null when omitted. Instance accessors then use their default receiver.</summary>
    public Koto? ReceiverType { get; private set; }

    /// <summary>Gets the setter value parameter Type.</summary>
    public Koto? ValueType { get; private set; }

    /// <summary>Gets a value indicating whether parentheses explicitly declare an accessor signature.</summary>
    public bool HasExplicitSignature { get; }

    /// <summary>Gets a value indicating whether the accessor has no custom body.</summary>
    public bool IsBodyless => this.Body is null;

    /// <summary>Gets the source keyword for this accessor.</summary>
    public string AccessorText => this.AccessorKind == PropertyAccessorKind.Get ? TokenKind.Get.ToText() : TokenKind.Set.ToText();

    internal (SourceSpan Receiver, SourceSpan Value) ParameterNames { get; init; }

    /// <summary>Initializes a new instance of the <see cref="PropertyAccessorKoto"/> class.</summary>
    /// <param name="reader">The token reader.</param>
    /// <param name="range">The complete accessor span.</param>
    /// <param name="modifier">The accessor access restriction.</param>
    /// <param name="accessorKind">The accessor kind.</param>
    /// <param name="body">The custom body, if present.</param>
    /// <param name="hasExplicitSignature">Whether a parameter list was written.</param>
    /// <param name="receiverType">The explicit self Type, if present.</param>
    /// <param name="valueType">The setter input Type, if present.</param>
    public PropertyAccessorKoto(
        ref TokenReader reader,
        SourceSpan range,
        ModifierKind modifier,
        PropertyAccessorKind accessorKind,
        Koto? body,
        bool hasExplicitSignature = false,
        Koto? receiverType = null,
        Koto? valueType = null)
        : base(ref reader, range)
    {
        this.Modifier = modifier;
        this.AccessorKind = accessorKind;
        this.Body = body;
        this.HasExplicitSignature = hasExplicitSignature;
        this.ReceiverType = receiverType;
        this.ValueType = valueType;
        this.Adopt(receiverType);
        this.Adopt(valueType);
        this.Adopt(body);
    }

    /// <inheritdoc/>
    public override void WriteTo(ref IndentedStringBuilder builder)
        => this.WriteDeclarationTo(ref builder, headerOnly: false);

    /// <summary>Writes the accessor contract without its body.</summary>
    /// <param name="builder">The output.</param>
    internal void WriteHeaderTo(ref IndentedStringBuilder builder)
        => this.WriteDeclarationTo(ref builder, headerOnly: true);

    internal void SetBody(Koto? body)
    {
        this.Body = body;
        this.Adopt(body);
        this.Span = SourceSpan.FromBounds(this.Span.Start, Math.Max(this.Span.End, body?.Span.End ?? 0));
    }

    internal void SetOriginHeader(OriginEntries? header)
    {
        this.OriginHeader = header;
        header?.AttachTo(this);
    }

    protected override void ForEachChildSlot(ref ChildSlots slots)
    {
        this.OriginHeader?.Walk(ref slots);
        this.ReceiverType = slots.Slot(this.ReceiverType);
        this.ValueType = slots.Slot(this.ValueType);
        this.Body = slots.Slot(this.Body);
    }

    private void WriteDeclarationTo(ref IndentedStringBuilder builder, bool headerOnly)
    {
        this.Modifier.WriteTo(ref builder, KotoWriteOptions.AppendSpace);
        builder.Append(this.AccessorText);
        this.OriginHeader?.WriteHeaderTo(ref builder);

        if (this.HasExplicitSignature)
        {
            builder.Append('(');
            if (this.ReceiverType is { } receiverType)
            {
                builder.Append("self: ");
                receiverType.WriteTo(ref builder);
            }

            if (this.ValueType is { } valueType)
            {
                if (this.ReceiverType is not null)
                {
                    builder.AppendCommaAndSpace();
                }

                builder.Append("value: ");
                valueType.WriteTo(ref builder);
            }

            builder.Append(')');
        }

        if (OriginClauses.Get(this).Count != 0)
        {
            builder.AppendLine();
            builder.IncrementIndent();
            OriginClauses.Write(this, ref builder, false);
            if (!headerOnly)
            {
                this.Body?.WriteTo(ref builder);
            }

            builder.DecrementIndent();
        }
        else if (!headerOnly && this.Body is CodeBlockKoto block)
        {
            block.WriteIndentedTo(ref builder);
        }
        else if (!headerOnly && this.Body is not null)
        {
            builder.Append(" => ");
            this.Body.WriteTo(ref builder);
        }
    }
}
