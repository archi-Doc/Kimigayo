// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Kimi.Compiler.Lexing;
using Kimi.Diagnostics;

#pragma warning disable SA1401 // Fields should be private

namespace Kimi.Compiler.Parsing;

/// <summary>
/// Defines the kinds of nodes in a Koto syntax tree.
/// </summary>
public enum KotoKind : byte
{
    /// <summary>An invalid node.</summary>
    Invalid,

    // Group

    /// <summary>A contract declaration.</summary>
    Contract,

    /// <summary>An enumeration declaration.</summary>
    Enum,

    /// <summary>A namespace-like group declaration.</summary>
    Group,

    /// <summary>A structure declaration.</summary>
    Struct,

    /// <summary>A function declaration.</summary>
    Function,

    // Nullary

    /// <summary>An error-recovery node.</summary>
    Error,

    /// <summary>An alias declaration.</summary>
    Alias,

    /// <summary>A local binding declaration.</summary>
    Field,

    /// <summary>A Boolean literal.</summary>
    BoolLiteral,

    /// <summary>A Unicode scalar literal.</summary>
    CharLiteral,

    /// <summary>A numeric literal.</summary>
    NumberLiteral,

    /// <summary>A string literal.</summary>
    StringLiteral,

    /// <summary>An array literal expression.</summary>
    ArrayLiteral,

    /// <summary>A dictionary literal expression.</summary>
    DictionaryLiteral,

    /// <summary>An identifier name.</summary>
    IdentifierName,

    /// <summary>A type with ownership semantics.</summary>
    TypeSemantics,

    /// <summary>An optional Type suffix.</summary>
    OptionalType,

    /// <summary>One-layer failure propagation.</summary>
    Try,

    /// <summary>An explicit discard statement.</summary>
    Discard,

    // Unary

    /// <summary>An attribute expression.</summary>
    Attribute,

    /// <summary>A macro expression.</summary>
    Macro,

    /// <summary>A reference expression.</summary>
    Reference,

    /// <summary>A dereference expression.</summary>
    Dereference,

    /// <summary>An index measured backward from the end of a collection.</summary>
    FromEndIndex,

    /// <summary>A unary plus expression.</summary>
    PrefixPlus,

    /// <summary>A prefix increment expression.</summary>
    PrefixPlusPlus,

    /// <summary>A unary minus expression.</summary>
    PrefixMinus,

    /// <summary>A prefix decrement expression.</summary>
    PrefixMinusMinus,

    /// <summary>A postfix increment expression.</summary>
    PostfixIncrement,

    /// <summary>A postfix decrement expression.</summary>
    PostfixDecrement,

    /// <summary>A logical negation expression.</summary>
    Not,

    /// <summary>A parenthesized expression.</summary>
    Parenthesized,

    // Binary

    /// <summary>A member-access expression.</summary>
    MemberAccess,

    /// <summary>An index expression.</summary>
    Index,

    /// <summary>A multiplication expression.</summary>
    Asterisk,

    /// <summary>A conversion expression.</summary>
    Conversion,

    /// <summary>A division expression.</summary>
    Slash,

    /// <summary>A remainder expression.</summary>
    Percent,

    /// <summary>An addition expression.</summary>
    Plus,

    /// <summary>A subtraction expression.</summary>
    Minus,

    /// <summary>A left-shift expression.</summary>
    LessThanLessThan,

    /// <summary>A right-shift expression.</summary>
    GreaterThanGreaterThan,

    /// <summary>A less-than comparison.</summary>
    LessThan,

    /// <summary>A less-than-or-equal comparison.</summary>
    LessThanEquals,

    /// <summary>A greater-than comparison.</summary>
    GreaterThan,

    /// <summary>A greater-than-or-equal comparison.</summary>
    GreaterThanEquals,

    /// <summary>An <c>as</c> expression.</summary>
    As,

    /// <summary>An <c>is</c> expression.</summary>
    Is,

    /// <summary>An equality comparison.</summary>
    EqualsEquals,

    /// <summary>An inequality comparison.</summary>
    ExclamationEquals,

    /// <summary>A bitwise-and expression.</summary>
    Ampersand,

    /// <summary>A bitwise-exclusive-or expression.</summary>
    Caret,

    /// <summary>A bitwise-or expression.</summary>
    Bar,

    /// <summary>A logical-and expression.</summary>
    And,

    /// <summary>A logical-or expression.</summary>
    Or,

    /// <summary>An assignment expression.</summary>
    Equals,

    /// <summary>An addition-assignment expression.</summary>
    PlusEquals,

    /// <summary>A subtraction-assignment expression.</summary>
    MinusEquals,

    /// <summary>A multiplication-assignment expression.</summary>
    AsteriskEquals,

    /// <summary>A division-assignment expression.</summary>
    SlashEquals,

    /// <summary>A remainder-assignment expression.</summary>
    PercentEquals,

    /// <summary>A bitwise-and-assignment expression.</summary>
    AmpersandEquals,

    /// <summary>A bitwise-exclusive-or-assignment expression.</summary>
    CaretEquals,

    /// <summary>A bitwise-or-assignment expression.</summary>
    BarEquals,

    /// <summary>A left-shift-assignment expression.</summary>
    LessThanLessThanEquals,

    /// <summary>A right-shift-assignment expression.</summary>
    GreaterThanGreaterThanEquals,

    // Misc

    /// <summary>An invocation expression.</summary>
    Invocation,

    /// <summary>A generic name.</summary>
    Generics,

    /// <summary>A half-open or inclusive range expression.</summary>
    Range,

    /// <summary>An indentation-delimited expression block.</summary>
    CodeBlock,

    /// <summary>An <c>if</c> expression.</summary>
    If,

    /// <summary>An invalid compile-time <c>#switch</c> group retained for recovery.</summary>
    CompileTimeSwitch,

    /// <summary>A <c>match</c> expression.</summary>
    Match,

    /// <summary>A <c>while</c> expression.</summary>
    While,

    /// <summary>A <c>return</c> expression.</summary>
    Return,

    /// <summary>A <c>exit</c> expression.</summary>
    Exit,

    /// <summary>A <c>continue</c> expression.</summary>
    Continue,

    // Types

    /// <summary>A tuple type.</summary>
    TupleType,

    /// <summary>A function type.</summary>
    FunctionType,

    /// <summary>A <c>for</c> expression.</summary>
    For,

    /// <summary>An unconditional <c>loop</c> expression.</summary>
    Loop,

    /// <summary>A <c>yield</c> expression.</summary>
    Yield,

    /// <summary>A Property declaration.</summary>
    Property,

    /// <summary>A Property accessor declaration.</summary>
    PropertyAccessor,

    /// <summary>A labeled Block or Loop.</summary>
    Labeled,

    /// <summary>The Unit value ().</summary>
    UnitLiteral,

    /// <summary>A string containing embedded expressions.</summary>
    InterpolatedString,

    /// <summary>A tuple value expression.</summary>
    TupleLiteral,

    /// <summary>An unsafe statement with a scoped body.</summary>
    UnsafeBlock,

    /// <summary>A deferred cleanup statement with a scoped body.</summary>
    DeferredBlock,

    /// <summary>A contextually typed raw-pointer null literal.</summary>
    NullLiteral,

    /// <summary>A parenthesized type, distinct from a one-element tuple.</summary>
    ParenthesizedType,

    /// <summary>A fixed-array type.</summary>
    FixedArrayType,

    /// <summary>A function length parameter.</summary>
    LengthParameter,

    /// <summary>A root-qualified name.</summary>
    RootName,

    /// <summary>An inferred enum Case expression.</summary>
    InferredCase,

    /// <summary>An enum Case declaration.</summary>
    EnumCase,
    ConditionalConformance,

    /// <summary>A binding Pattern.</summary>
    BindingPattern,

    /// <summary>A Case Pattern.</summary>
    CasePattern,

    /// <summary>A Tuple Pattern.</summary>
    TuplePattern,

    /// <summary>A requirement statement.</summary>
    Require,

    /// <summary>An associated-Type declaration.</summary>
    AssociatedType,

    /// <summary>A dedicated constructor suffix.</summary>
    ConstructorReference,

    /// <summary>An omitted anonymous parameter type.</summary>
    InferredType,

    /// <summary>A generic Type parameter or pair.</summary>
    GenericParameter,

    /// <summary>A do expression.</summary>
    Do,

    /// <summary>A standalone expect/require verification.</summary>
    TestVerification,

    /// <summary>A declaration-attached Origin relation.</summary>
    OriginRelation,

    /// <summary>An associated-Type Origin application.</summary>
    OriginApplication,

    /// <summary>A requirement effect bound: an effect clause or an effect specification.</summary>
    EffectBound,

    /// <summary>A declaration directive skipping initial Scalar-array stores.</summary>
    NoInit,

    /// <summary>The lexical receiver marker of a direct base call; it has no value.</summary>
    BaseReference,

    /// <summary>A capture entry of an anonymous function's capture list.</summary>
    CaptureEntry,

    /// <summary>The upper-bound sentinel for node kinds.</summary>
    Omega,
}

/// <summary>
/// Provides the base representation of a Koto syntax-tree node.
/// </summary>
/// <remarks>
/// Attachment establishes the current module and diagnostic target; source documents and spans retain provenance.
/// Concrete nodes walk their children through <see cref="VisitChildren"/>, the one walk.
/// </remarks>
public abstract partial class Koto
{
    /// <summary>The size required for a table indexed by <see cref="KotoKind"/>.</summary>
    public const int MaxKind = (int)KotoKind.Omega;

    #region FieldAndProperty

    /// <summary>Gets the concrete node kind.</summary>
    public abstract KotoKind Akind { get; }

    /// <summary>Gets the attributes attached to this node.</summary>
    public AttributeKoto? AttributeChain { get; internal set; }

    /// <summary>Gets a value indicating whether this node is the tree root.</summary>
    [MemberNotNullWhen(false, nameof(Parent))]
    public bool IsRoot => this.Parent is null;

    /// <summary>Gets the current source unit that owns this node.</summary>
    public Kotonoha Kotonoha => this.CodeContext.Kotonoha;

    /// <summary>Gets a value indicating whether the node is a top-level declaration.</summary>
    public virtual bool IsToplevel => false;

    /// <summary>Gets the number of Type positions this node holds, as searched before binding (SPEC F.5): the Type kinds and a
    /// PathSuffix's qualifier publish them once. It over-approximates what BindTypeStructure binds as Types: a GenericsKoto publishes
    /// its head and its length arguments too (a GenericArgument's kind is the slot's), a RootName its path and a PathSuffix its
    /// qualifier; no Origin argument is one.</summary>
    internal virtual int TypeComponentCount => 0;

    /// <summary>Gets one of the Type components (<see cref="TypeComponentCount"/>).</summary>
    /// <param name="index">The component's index.</param>
    /// <returns>The component.</returns>
    internal virtual Koto TypeComponent(int index) => throw new ArgumentOutOfRangeException(nameof(index));

    #endregion

    /// <summary>Initializes a new instance of the <see cref="Koto"/> class.</summary>
    /// <param name="reader">The token reader.</param>
    /// <param name="range">The node span.</param>
    public Koto(ref TokenReader reader, SourceSpan range)
    {
        this.codeContext = reader.CodeContext;
        this.Span = range;
    }

    internal Koto(CodeContext codeContext, SourceSpan range)
    {
        this.codeContext = codeContext;
        this.Span = range;
    }

    /// <summary>Returns the source text of this node.</summary>
    /// <returns>The source text.</returns>
    public override string ToString()
    {
        var builder = default(IndentedStringBuilder);
        try
        {
            this.WriteTo(ref builder);
            return builder.ToString();
        }
        finally
        {
            builder.Dispose();
        }
    }

    /// <summary>Writes this node as source text.</summary>
    /// <param name="builder">The destination builder.</param>
    public virtual void WriteTo(ref IndentedStringBuilder builder)
    {
        this.WriteAttributeChainTo(ref builder, KotoWriteOptions.AppendSpace);
        builder.Append("Koto");
    }

    /// <summary>Fills every field of this node that a reader fills on its first read (PLAN G1072; DECISIONS R8-M55: after the seal no
    /// compilation writes a frozen library object). The library pass's end calls it on every library node
    /// (<see cref="SyntaxTable.CompleteLazyFields"/>), so a frozen node holds no lazily filled field; a node type with such a field
    /// overrides it, and a new one joins it there. A field only a method fills is completed by the same override (FunctionKoto's
    /// parameter index, which FindParameter forms for a signature of more than its scanned parameters); the census row
    /// (KimiLibraryShapeTest.AReaderAfterTheFreezeFillsNoLazyField) reads properties only, so it calls no such method, which no library
    /// signature reaches today (none has more than 8 parameters).</summary>
    internal virtual void CompleteLazyFields()
    {
    }

    /// <summary>Gets the current semantic binding state; this does not certify descendants.</summary>
    [Transitional("R7", Reason = "Semantic forwarding into HIR columns; R7 removes syntax-owned semantic access (DECISIONS R5-M9).")]
    public BindingState BindingState
    {
        get => HirTables.State(this);
        internal set => HirTables.WriteState(this, value);
    }

    /// <summary>Gets the resolved complete type, or null while unavailable.</summary>
    [Transitional("R7", Reason = "Semantic forwarding into HIR columns; R7 removes syntax-owned semantic access (DECISIONS R5-M9).")]
    public BoundType? BoundType
    {
        get => HirTables.TypeOf(this);
        internal set => HirTables.WriteMeaning(this, value);
    }

    /// <summary>Gets the resolved Origin when this syntax occurs in the Origin namespace.</summary>
    [Transitional("R7", Reason = "Semantic forwarding into HIR columns; R7 removes syntax-owned semantic access (DECISIONS R5-M9).")]
    public BoundOrigin? BoundOrigin
    {
        get => HirTables.Meaning(this) as BoundOrigin;
        internal set => HirTables.WriteMeaning(this, value);
    }

    /// <summary>Gets the selected symbol, or null before selection.</summary>
    [Transitional("R7", Reason = "Semantic forwarding into HIR columns; R7 removes syntax-owned semantic access (DECISIONS R5-M9).")]
    public BindingSymbol? BoundSymbol
    {
        get => HirTables.Symbol(this);
        internal set => HirTables.WriteSymbol(this, value);
    }

    [Transitional("R7", Reason = "Semantic forwarding into HIR columns; R7 removes syntax-owned semantic access (DECISIONS R5-M9).")]
    internal BoundType? ErasedFunctionType
    {
        get => HirTables.ErasedType(this);
        set => HirTables.WriteErasedType(this, value);
    }

    [Transitional("R7", Reason = "Semantic forwarding into HIR columns; R7 removes syntax-owned semantic access (DECISIONS R5-M9).")]
    internal BoundFormatting? FormattingStorage
    {
        get => HirTables.PlanOf(this).Formatting;
        set => HirTables.PlanFor(this, value is not null).Formatting = value;
    }

    [Transitional("R7", Reason = "Semantic forwarding into HIR columns; R7 removes syntax-owned semantic access (DECISIONS R5-M9).")]
    internal BoundFormatting? Formatting => this.FormattingStorage is { Active: true } plan ? plan : null;

    [Transitional("R7", Reason = "Semantic forwarding into HIR columns; R7 removes syntax-owned semantic access (DECISIONS R5-M9).")]
    internal BindingFailure BindingFailure
    {
        get => HirTables.Failure(this);
        set => HirTables.Of(this).Failures[this.SyntaxId] = value;
    }

    /// <summary>Gets or sets the shared Type/Origin slot as a whole, so snapshots never clear one meaning through the other.</summary>
    [Transitional("R7", Reason = "Semantic forwarding into HIR columns; R7 removes syntax-owned semantic access (DECISIONS R5-M9).")]
    internal object? BoundMeaning
    {
        get => HirTables.Meaning(this);
        set => HirTables.WriteMeaning(this, value);
    }

    /// <summary>Visits attributes and concrete child storage without creating iterators.</summary>
    /// <param name="visitor">The reusable visitor.</param>
    public void VisitChildren(KotoVisitor visitor)
    {
        var slots = new ChildSlots(visitor);
        this.ForEachSlot(ref slots);
    }

    /// <summary>Reports a syntax problem at this node's span.</summary>
    /// <param name="code">The diagnostic code.</param>
    /// <param name="obj">The first optional diagnostic argument.</param>
    /// <param name="obj2">The second optional diagnostic argument.</param>
    /// <param name="note">A Note formed from the facts.</param>
    public void AddDiagnostic(DiagnosticCode code, object? obj = null, object? obj2 = null, string? note = null)
        => this.DiagnosticCollection?.Add(this.Span, code, obj, obj2, this.CodeContext.SourceDocument, note);

    /// <summary>Reports a syntax problem at a part of this node, such as the content of a literal without its delimiters.</summary>
    /// <param name="at">The part of this node's source that the problem concerns.</param>
    /// <param name="code">The diagnostic code.</param>
    /// <param name="obj">The optional diagnostic argument.</param>
    internal void AddDiagnostic(SourceSpan at, DiagnosticCode code, object? obj = null)
        => this.DiagnosticCollection?.Add(at, code, obj, null, this.CodeContext.SourceDocument);

    /// <summary>Gets the key of a check of this node.</summary>
    /// <param name="requirement">The requirement.</param>
    /// <param name="condition">The condition within the requirement.</param>
    /// <returns>The key, or the unresolved mark when the node records nowhere.</returns>
    internal DiagnosticKey KeyOf(DiagnosticRequirement requirement, ushort condition = 0)
        => this.KeyIn(this.DiagnosticCollection, requirement, condition);

    /// <summary>Gets the key of a check of this node as a given store records it (PLAN G949 Stage 2 U3-3): <see cref="KeyOf"/>'s key in the
    /// store a compilation decides for the node (a library node's record is the reading compilation's, Compilation.StoreOf).</summary>
    /// <param name="store">The collection the node's records go to, or <see langword="null"/> when they go nowhere.</param>
    /// <param name="requirement">The requirement.</param>
    /// <param name="condition">The condition within the requirement.</param>
    /// <returns>The key, or the unresolved mark when the node records nowhere.</returns>
    internal DiagnosticKey KeyIn(DiagnosticCollection? store, DiagnosticRequirement requirement, ushort condition = 0)
        => store is { } diagnostics ? diagnostics.KeyOf(this, this.Span, this.CodeContext.SourceDocument, requirement, condition) : DiagnosticKey.Unresolved;

    /// <summary>Reports a directly established problem of this node.</summary>
    /// <param name="requirement">The requirement that failed.</param>
    /// <param name="code">The code.</param>
    /// <param name="first">The first message argument.</param>
    /// <param name="second">The second message argument.</param>
    /// <param name="note">A Note formed from the facts.</param>
    /// <param name="at">The smallest syntax that shows the failed condition, when it is not this node; this node stays the subject.</param>
    /// <param name="evidence">The code's evidence facts, all of them or none.</param>
    /// <param name="related">Syntax related to the problem, with its role and label.</param>
    /// <param name="condition">The condition within the requirement that distinguishes independent problems of this node, such as its arguments.</param>
    /// <param name="span">The part of the located syntax that has no node of its own, such as one capture entry; the location's document is kept.</param>
    /// <param name="relatedSpans">Related syntax without a node of its own, such as an Origin header, in the document of the given node.</param>
    /// <param name="repairs">The repair candidates the report offers (SPEC 23.1.3), with edits located by <see cref="Edit"/>.</param>
    internal void Report(DiagnosticRequirement requirement, DiagnosticCode code, object? first = null, object? second = null, string? note = null, Koto? at = null, object?[]? evidence = null, (string Role, Koto At, string? Label)[]? related = null, ushort condition = 0, SourceSpan? span = null, (string Role, Koto In, SourceSpan Span, string? Label)[]? relatedSpans = null, DiagnosticRepairFact[]? repairs = null)
        => this.ReportIn(this.DiagnosticCollection, requirement, code, first, second, note, at, evidence, related, condition, span, relatedSpans, repairs);

    /// <summary>Reports a directly established problem of this node into a given store (PLAN G949 Stage 2 U3-3; the owner's O-425 (a), the
    /// parameter exception of COMPILER_ARCHITECTURE: <see cref="Report"/>'s twelve parameters and the store): the store a compilation
    /// decides for the node (Compilation.StoreOf: a library node's record is the reading compilation's, never the shared library's), so a
    /// library subject's record keeps every fact a program subject's has. <see cref="Report"/> is this call with the node's own
    /// collection.</summary>
    /// <param name="store">The collection the record goes to, or <see langword="null"/> when the node records nowhere.</param>
    /// <param name="requirement">The requirement that failed.</param>
    /// <param name="code">The code.</param>
    /// <param name="first">The first message argument.</param>
    /// <param name="second">The second message argument.</param>
    /// <param name="note">A Note formed from the facts.</param>
    /// <param name="at">The smallest syntax that shows the failed condition, when it is not this node; this node stays the subject.</param>
    /// <param name="evidence">The code's evidence facts, all of them or none.</param>
    /// <param name="related">Syntax related to the problem, with its role and label.</param>
    /// <param name="condition">The condition within the requirement that distinguishes independent problems of this node.</param>
    /// <param name="span">The part of the located syntax that has no node of its own; the location's document is kept.</param>
    /// <param name="relatedSpans">Related syntax without a node of its own, in the document of the given node.</param>
    /// <param name="repairs">The repair candidates the report offers (SPEC 23.1.3).</param>
    internal void ReportIn(DiagnosticCollection? store, DiagnosticRequirement requirement, DiagnosticCode code, object? first = null, object? second = null, string? note = null, Koto? at = null, object?[]? evidence = null, (string Role, Koto At, string? Label)[]? related = null, ushort condition = 0, SourceSpan? span = null, (string Role, Koto In, SourceSpan Span, string? Label)[]? relatedSpans = null, DiagnosticRepairFact[]? repairs = null)
    {
        if (store is not { } collection)
        {
            return;
        }

        DiagnosticRelatedFact[]? locations = null;
        var count = (related?.Length ?? 0) + (relatedSpans?.Length ?? 0);
        if (count != 0)
        {
            locations = new DiagnosticRelatedFact[count];
            var next = 0;
            for (var i = 0; related is not null && i < related.Length; i++)
            {
                locations[next++] = collection.Relate(related[i].Role, related[i].At.Span, related[i].At.CodeContext.SourceDocument, related[i].Label);
            }

            for (var i = 0; relatedSpans is not null && i < relatedSpans.Length; i++)
            {
                locations[next++] = collection.Relate(relatedSpans[i].Role, relatedSpans[i].Span, relatedSpans[i].In.CodeContext.SourceDocument, relatedSpans[i].Label);
            }
        }

        // A span narrows the location within the located node's document, such as one capture entry of a closure.
        collection.Report(requirement.Partition, this.KeyIn(collection, requirement, condition), span ?? (at ?? this).Span, code, first, second, note, null, (at ?? this).CodeContext.SourceDocument, evidence, locations, repairs);
    }

    /// <summary>Locates one edit of a repair candidate in this node's document (SPEC 23.1.3).</summary>
    /// <param name="span">The replaced span; an empty span is an insertion point.</param>
    /// <param name="text">The replacement text; empty for a deletion.</param>
    /// <returns>The edit, or the default value when the node records nowhere.</returns>
    internal DiagnosticEditFact Edit(SourceSpan span, string text)
        => this.DiagnosticCollection is { } collection ? collection.Edit(span, text, this.CodeContext.SourceDocument) : default;

    /// <summary>Reports that a requirement of this node cannot be decided because its prerequisites failed (SPEC 23.1.2).</summary>
    /// <param name="requirement">The requirement left undecided.</param>
    /// <param name="prerequisites">The check keys of the unmet prerequisites; the unresolved mark when unknown.</param>
    /// <param name="condition">The condition within the requirement, as <see cref="Report"/> takes it.</param>
    internal void ReportDerived(DiagnosticRequirement requirement, DiagnosticKey[] prerequisites, ushort condition = 0)
        => this.ReportDerivedIn(this.DiagnosticCollection, requirement, prerequisites, condition);

    /// <summary>Reports that a requirement of this node cannot be decided because its prerequisites failed, into a given store (PLAN G949
    /// Stage 2 U3-3; <see cref="ReportIn"/>'s store): <see cref="ReportDerived"/> is this call with the node's own collection.</summary>
    /// <param name="store">The collection the record goes to, or <see langword="null"/> when the node records nowhere.</param>
    /// <param name="requirement">The requirement left undecided.</param>
    /// <param name="prerequisites">The check keys of the unmet prerequisites; the unresolved mark when unknown.</param>
    /// <param name="condition">The condition within the requirement, as <see cref="Report"/> takes it.</param>
    internal void ReportDerivedIn(DiagnosticCollection? store, DiagnosticRequirement requirement, DiagnosticKey[] prerequisites, ushort condition = 0)
        => store?.Report(
            requirement.Partition,
            this.KeyIn(store, requirement, condition),
            this.Span,
            DiagnosticCode.PrerequisiteUnavailable_Kd,
            null,
            null,
            null,
            prerequisites,
            this.CodeContext.SourceDocument);

    /// <summary>Reports that this node is a form of syntax not permitted where it stands (docs/dev/DIAGNOSTICS.md §4.4). The caller
    /// records the node as a recovery when its later checks depend on the misplaced syntax; independent checks stay direct.</summary>
    /// <param name="form">The misplaced form.</param>
    /// <returns>The key of the Error, or <see langword="null"/> when the node reports nowhere.</returns>
    internal DiagnosticKey? Unexpected(SyntaxForm form)
        => this.DiagnosticCollection?.ReportSyntax(this.Span, DiagnosticCode.MisplacedSyntax_Kd, form, null, this.CodeContext.SourceDocument);

    /// <summary>Reports that a form is expected where this node stands; the node's first source line is what was found. The caller decides whether the node is a recovery.</summary>
    /// <param name="form">The expected form.</param>
    /// <returns>The key of the Error, or <see langword="null"/> when the node reports nowhere.</returns>
    internal DiagnosticKey? Expected(SyntaxForm form)
    {
        if (this.DiagnosticCollection is not { } diagnostics)
        {
            return null;
        }

        var found = this.CodeContext.SourceDocument is { } document ? document.AsSpan().Slice(this.Span.Start, this.Span.Length) : default;
        var lineEnd = found.IndexOfAny('\r', '\n');
        return diagnostics.ReportSyntax(this.Span, DiagnosticCode.ExpectedSyntax_Kd, form, (lineEnd < 0 ? found : found[..lineEnd]).ToString(), this.CodeContext.SourceDocument);
    }

    /// <summary>Walks the record keys the concrete node holds, beside its child slots (<see cref="ForEachChildSlot"/>): each row is
    /// <c>this.Key = keys.Key(this.Key)</c>, or a held off-tree node's own rows. The recovery a context records is the walk's row.</summary>
    /// <param name="keys">The walk.</param>
    internal virtual void ForEachRecordKey(ref RecordKeys keys)
    {
    }

    /// <summary>Writes the attribute chain, if any, followed by the requested trailing text.</summary>
    /// <param name="builder">The destination builder.</param>
    /// <param name="options">The trailing text option.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    protected void WriteAttributeChainTo(ref IndentedStringBuilder builder, KotoWriteOptions options)
    {
        if (this.AttributeChain is not null)
        {
            Parser.UnparseAttribute(this.AttributeChain, ref builder, options);
        }
    }

    /// <summary>Walks the child slots the concrete node owns in source order; the attribute chain and Origin clauses are walked before them.</summary>
    /// <param name="slots">The walk.</param>
    protected virtual void ForEachChildSlot(ref ChildSlots slots)
    {
    }

    // The attribute chain, the Origin clauses, then the node's own slots. A replacement walks only the last two (ReplaceChild).
    private void ForEachSlot(ref ChildSlots slots)
    {
        slots.Slot(this.AttributeChain);
        slots.List(OriginClauses.Get(this));
        this.ForEachChildSlot(ref slots);
    }
}
