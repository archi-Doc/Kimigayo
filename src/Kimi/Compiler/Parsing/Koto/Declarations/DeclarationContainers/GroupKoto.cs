// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.CompilerServices;
using Kimi.Compiler;
using Kimi.Compiler.Lexing;
using Kimi.Diagnostics;

namespace Kimi.Compiler.Parsing;

/// <summary>
/// Represents a static group. The root syntax tree is also represented by this type so it can
/// share member parsing and qualified <c>rootgroup A.B</c> expansion with ordinary groups.
/// </summary>
public sealed class GroupKoto : DeclarationContainerKoto
{
    /// <inheritdoc/>
    public override KotoKind Akind => KotoKind.Group;

    /// <inheritdoc/>
    public override TokenKind TokenKind => TokenKind.Group;

    /// <inheritdoc/>
    public override bool IsInstantiable => false;

    /// <inheritdoc/>
    public override bool HasStaticMembersOnly => true;

    /// <summary>Initializes a new instance of the <see cref="GroupKoto"/> class.</summary>
    /// <param name="reader">The token reader.</param>
    /// <param name="range">The declaration source span.</param>
    public GroupKoto(ref TokenReader reader, SourceSpan range)
        : base(ref reader, range)
    {
    }

    internal GroupKoto(CodeContext codeContext, TokenContext state, SourceSpan range)
        : base(codeContext, state, range)
    {
    }

    /// <inheritdoc/>
    public override void Parse(ref TokenReader reader)
    {
        if (ReferenceEquals(this, this.Kotonoha.RootKoto))
        {
            this.ParseRoot(ref reader);
        }
        else
        {
            this.ParseMembers(ref reader, parseDeclarationContainers: true);
        }
    }

    protected override void ForEachChildSlot(ref ChildSlots slots)
    {
        base.ForEachChildSlot(ref slots);
        if (ReferenceEquals(this, this.Kotonoha.RootKoto))
        {
            slots.Fixed(this.Kotonoha.GeneratedFunction);
        }
    }

    private void ParseRoot(ref TokenReader reader)
    {
        ConsumeBlockStart(ref reader);
        var list = new RootItems(this);
        reader.Depth++; // The root's items lie at depth 1 (DECISIONS BU-112).
        Parser.ParseItemList(ref reader, ref list, out var markers);
        reader.Depth--;
        this.AdoptSource(markers);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void ParseRootItem(ref TokenReader reader, ref RootParseState state)
    {
        var token = reader.CurrentToken;
        var tokenKind = token.Kind;
        if (tokenKind == TokenKind.Alias)
        {
            // An alias takes no modifier or attribute (SPEC F.6.1 AliasDeclaration): the prefix's attributes are reported and attach to
            // nothing, its access word is rejected, and the prefix is taken before its target is read, so nothing lands there.
            Parser.ReportPendingAttributes(ref reader);
            Parser.RejectAccessWord(ref reader);
            _ = reader.TakeContext();
            reader.Advance();
            string? aliasName = null;
            var name = reader.CurrentToken;
            var separator = default(Token);
            if (name.Kind.IsIdentifierOrContextualKeyword() && reader.PeekKind(1) is TokenKind.Equals or TokenKind.EqualsGreaterThan)
            {
                aliasName = reader.GetIdentifier(reader.Read());
                separator = reader.Read();
            }

            // SPEC F.6.1: every target is a ContainerReference, read by the Type production whether it is bound or plain.
            var targetStart = reader.CurrentTokenRange.Start;
            reader.TryConsume(TokenKind.ColonColon);
            var targetSyntax = Parser.ParseType(ref reader, Parser.TypeContext.AnnotatedType);
            var failed = targetSyntax is ErrorKoto || reader.CodeContext.RecoveryCause(targetSyntax) is not null;
            var failure = reader.Diagnostic.LastError;
            if (separator.Kind == TokenKind.EqualsGreaterThan)
            {
                // The former arrow is reported once and the alias is read as written; '=' takes its place only before a target on its line.
                var repairs = !failed && reader.SameLine(name.Span.End, targetStart) ? reader.ReplaceToken(separator.Span, TokenKind.Equals.ToText()) : null;
                reader.Unexpected(SyntaxForm.NamingArrow, separator.Span, repairs);
            }

            if (failed)
            {
                // A target whose Name failed declares no alias; the declaration is skipped with what it would attach.
                Parser.OmitDeclaration(ref reader, failure);
                return;
            }

            // The line ends after the target; an indented block under it is one record, skipped whole.
            reader.ExpectLineEnd();
            if (reader.TrySkipSeparatorsTo(TokenKind.StartBlock))
            {
                reader.ExpectLineEnd();
            }

            if (state.HasNonAliasDeclaration)
            {
                reader.Diagnostic.Add(token.Span, DiagnosticCode.TopLevelKeywordAfterCode_Kd);
            }
            else
            {
                this.AddLast(new AliasKoto(ref reader, targetSyntax, aliasName, token.Span));
            }

            return;
        }

        state.HasNonAliasDeclaration = true;
        if (tokenKind == TokenKind.RootGroup)
        {
            reader.Advance();
            var name = KotoHelper.ValidateAndGetNamespace(ref reader);
            if (name.IsEmpty)
            {
                // A root group whose Name failed merges with no other; it is skipped with its body.
                Parser.OmitDeclaration(ref reader, reader.Diagnostic.LastError);
                return;
            }

            var context = reader.TakeContext();
            var groupKoto = this.GetOrAddDeclarationContainer(name, TokenKind.Group, context, token.Span, codeContext: reader.CodeContext);
            reader.Document(groupKoto, reader.PreviousSyntaxEnd, context.AttributeKoto);
            if (groupKoto.AddHeader(TokenKind.Group, context.ModifierKind, null, null, context.AttributeKoto))
            {
                Parser.JudgeProtectedPlacement(groupKoto, (DeclarationContainerKoto)groupKoto.Parent!);
            }

            if (reader.CurrentTokenKind == TokenKind.StartBlock)
            {
                groupKoto.Parse(ref reader);
            }

            return;
        }

        if (this.TryParseDeclarationContainer(ref reader, token))
        {
            return;
        }

        if (Parser.IsEffectStart(ref reader, specification: false))
        {
            Parser.ParseBodyEffect(ref reader, null); // The top-level body has no leading region (SPEC 7.5).
            return;
        }

        // A root function declaration and a root specialization are the root's own items (SPEC 6.1.1, 8.13.1, F.6.1); every other item
        // is the execution scope's, where no executable body takes a specialization (Parser.TryParseStatementItem).
        var oldPosition = reader.Position;
        Koto? item;
        if (Parser.IsSpecializationStart(ref reader))
        {
            item = Parser.ParseSpecialization(ref reader);
        }
        else if (Parser.IsFunctionDefinitionStart(ref reader))
        {
            // Only `public main` takes an access word among the root's functions (SPEC 6.1.1, 22.4); the Name is compared as written.
            if (!(reader.ModifierKind.ExtractAccessibilityModifiers() == ModifierKind.Public && reader.GetSpan(reader.PeekToken(1)) is "main"))
            {
                Parser.RejectAccessWord(ref reader);
            }

            item = Parser.ParseFunctionItem(ref reader);
        }
        else
        {
            item = Parser.ParseBlockItem(ref reader);
        }

        reader.ExpectLineEnd();

        if (item is not null)
        {
            // Excluded syntax contributes no root item; its directive's marker keeps it (SPEC 19.4).
            if (reader.ExcludingMarker is { } marker)
            {
                marker.AddSource(item);
            }
            else
            {
                this.Kotonoha.AddGeneratedFunctionItem(reader.CodeContext, item);
            }
        }

        if (reader.Position == oldPosition)
        {
            reader.Advance();
        }
    }

    /// <summary>The SourceDocument root items (SPEC F.6.1): directive targets and arms keep the root item grammar, aliases and
    /// <c>rootgroup</c> included (SPEC 6.1.1, 19.1); excluded syntax goes to its <see cref="DeclarationContainerKoto.ExcludedOwner{TContainer}"/>
    /// and contributes no root item (SPEC 19.4).</summary>
    /// <param name="root">The root group.</param>
    private struct RootItems(GroupKoto root) : Parser.IItemList
    {
        private ExcludedOwner<GroupKoto> owner = new(root);

        private RootParseState state;

        public readonly bool RequiresItem => false;

        public void ParseItem(ref TokenReader reader)
        {
            this.owner.Of(ref reader).ParseRootItem(ref reader, ref this.state);
            this.owner.Release(ref reader);
        }

        // A #switch is an item only in selected syntax (Parser.CompileTimeSwitchArms.Unselected), so it goes to the root.
        public readonly void AddMarker(ref TokenReader reader, Koto marker)
            => this.owner.Container.Kotonoha.AddGeneratedFunctionItem(reader.CodeContext, marker);
    }

    /// <summary>The source-order state of SourceDocument root items (SPEC 18.2.1, 19.4).</summary>
    private struct RootParseState
    {
        /// <summary>Whether an ordinary declaration or executable item precedes, so a later alias is misplaced.</summary>
        public bool HasNonAliasDeclaration;
    }
}
