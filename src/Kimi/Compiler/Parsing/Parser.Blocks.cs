// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.CompilerServices;
using Kimi.Compiler.Lexing;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

#pragma warning disable SA1202 // Parsing helpers are grouped by syntax.

// Bodies and their items (SPEC 14.2.1, Appendix F.4.1, F.4.4, F.10.1, F.11): the one item loop of every item list that names
// Directive<Item>, with its directive targets and arms (SPEC 19.4); an executable body's items and their Constraint prefix (SPEC 7.5);
// one block item's dispatch, a required indented block and a single-item body.
// Input: a reader at a body or an item; an IItemList for the enclosing list. Output: a CodeBlockKoto, or an item's node, or null when the
// item was omitted. Selected items only: excluded syntax is parsed with the same grammar into its directive's marker, and each
// list's owner adopts the markers of its directives (ParseItemList).
// Invariants: an indented body's items are regions of their own; a block ends at its last written token; an item that read nothing is
// stepped over, so the loop ends.
// Prohibitions: the forms of an item belong to their own parts and lists; the selection of a directive to Parser.Directives.
public static partial class Parser
{
    /// <summary>Parses an indentation-delimited expression block.</summary>
    /// <param name="reader">The token reader positioned at <see cref="TokenKind.StartBlock"/>.</param>
    /// <returns>The parsed block.</returns>
    public static CodeBlockKoto ParseBlock(ref TokenReader reader)
        => ParseFunctionBlock(ref reader, null);

    internal static CodeBlockKoto ParseFunctionBlock(ref TokenReader reader, FunctionKoto? function, Koto? originOwner = null)
    {
        var start = reader.CurrentTokenRange;
        if (reader.CurrentTokenKind != TokenKind.StartBlock)
        {
            reader.Expect(SyntaxForm.Body);
            return new CodeBlockKoto(ref reader, start, []);
        }

        // The items of an indented body are regions of their own (SPEC F.4.1, F.4.4), whichever construct owns the body.
        var region = reader.EnterRegion();
        var blockContext = reader.TakeContext();
        var list = new ExecutableItems(function, originOwner);
        reader.Advance(); // StartBlock
        reader.Depth++; // Its items lie one level below the block (DECISIONS BU-112).
        var end = ParseItemList(ref reader, ref list, out var markers);
        reader.Depth--;
        reader.RestoreContext(blockContext);
        reader.RestoreRegion(region);
        var block = new CodeBlockKoto(
            ref reader,
            SourceSpan.FromBounds(start.Start, Math.Max(start.End, end)),
            list.Items.ToArray());
        block.AdoptSource(markers);
        return block;
    }

    /// <summary>An item list that names <c>Directive&lt;Item&gt;</c> (SPEC F.11): its directive targets and arms keep its item category.</summary>
    internal interface IItemList
    {
        /// <summary>Gets a value indicating whether each indented list of this category needs a source item before selection (SPEC 14.2.1).</summary>
        bool RequiresItem { get; }

        /// <summary>Parses one item of this category at the reader, its prefixes consumed.</summary>
        /// <param name="reader">The token reader.</param>
        void ParseItem(ref TokenReader reader);

        /// <summary>Adds a marker in place of items: a <c>#switch</c> that selected no arm (SPEC 19.3), or the skip mark of items past
        /// the syntax nesting limit (DECISIONS BU-112).</summary>
        /// <param name="reader">The token reader.</param>
        /// <param name="marker">The marker.</param>
        void AddMarker(ref TokenReader reader, Koto marker);
    }

    /// <summary>Parses one item list after its StartBlock, through its EndBlock, as its own: its items are its own even inside excluded
    /// syntax, and its directives' markers are its owner's (SPEC 19.4).</summary>
    /// <typeparam name="TList">The item category of the list.</typeparam>
    /// <param name="reader">The token reader after the list's StartBlock.</param>
    /// <param name="list">The list.</param>
    /// <param name="markers">The markers of the list's directives that no directive of the list excludes, for its owner's source slot.</param>
    /// <returns>The end offset of the list.</returns>
    internal static int ParseItemList<TList>(ref TokenReader reader, ref TList list, out List<Koto>? markers)
        where TList : IItemList, allows ref struct
    {
        var excluding = reader.ExcludingMarker;
        var outer = reader.ListMarkers;
        reader.ExcludingMarker = null;
        reader.ListMarkers = null;
        var end = ParseItems(ref reader, ref list);
        markers = reader.ListMarkers;
        reader.ExcludingMarker = excluding;
        reader.ListMarkers = outer;
        return end;
    }

    /// <summary>Parses the items of one indented list after its StartBlock, through its EndBlock: the one item loop of every list that
    /// names <c>Directive&lt;Item&gt;</c> (SPEC F.6, F.10.1, F.11).</summary>
    /// <typeparam name="TList">The item category of the list.</typeparam>
    /// <param name="reader">The token reader after the list's StartBlock.</param>
    /// <param name="list">The list, shared by its directive targets and arms.</param>
    /// <param name="stopAtCaseGroupBoundary">Whether Case Group recovery must leave its next arm or end unconsumed
    /// (<see cref="IsCaseGroupBoundary"/>).</param>
    /// <returns>The end offset of the list.</returns>
    /// <remarks>
    /// Directive targets and arms are parsed by this same loop (SPEC 19.4): a selected one adds its items to the list; excluded
    /// syntax is parsed with the same grammar and recovery into its directive's marker (<see cref="TokenReader.ExcludingMarker"/>).
    /// </remarks>
    internal static int ParseItems<TList>(ref TokenReader reader, ref TList list, bool stopAtCaseGroupBoundary = false)
        where TList : IItemList, allows ref struct
    {
        var hasSourceItem = false;
        while (reader.CanRead)
        {
            reader.SkipSeparators();
            if (!reader.CanRead)
            {
                break;
            }

            if (reader.CurrentTokenKind == TokenKind.EndBlock)
            {
                if (stopAtCaseGroupBoundary)
                {
                    return reader.PreviousSyntaxEnd;
                }

                if (!hasSourceItem && list.RequiresItem)
                {
                    reader.Expect(SyntaxForm.Body);
                }

                // The block ends at its last written token. The EndBlock stands at the next dedented line, after the
                // blank and comment lines and that line's indentation, none of which belongs to the block.
                var end = reader.PreviousSyntaxEnd;
                reader.Advance();
                return end;
            }

            if (reader.PastLimit)
            {
                // Past L an item is read without nodes (DECISIONS BU-112); inside excluded syntax its mark is the excluding marker's
                // part, as any excluded item is (SPEC 19.4).
                hasSourceItem = true;
                var mark = reader.SkipPastLimit();
                if (reader.ExcludingMarker is { } marker)
                {
                    marker.AddSource(mark);
                }
                else
                {
                    list.AddMarker(ref reader, mark);
                }

                continue;
            }

            var unavailableDeclaration = ConsumeAttributeAndModifier(ref reader, stopAtCaseGroupBoundary);
            if (unavailableDeclaration)
            {
                hasSourceItem = true;
                SkipUnavailableDeclaration(ref reader);
                continue;
            }

            // The prefix ended the list: at the source's end, or at the Case Group boundary its owner consumes.
            if (!reader.CanRead || (stopAtCaseGroupBoundary && IsCaseGroupBoundary(ref reader)))
            {
                break;
            }

            if (reader.CurrentTokenKind == TokenKind.EndBlock)
            {
                continue; // A header left before the EndBlock was reported with it.
            }

            // Source items count before selection; a directive counts with its required syntax (SPEC 14.2.1).
            hasSourceItem = true;
            if (reader.IsExcluded)
            {
                var region = BeginExcludedRegion(ref reader);
                ParseDirectiveOrItem(ref reader, ref list);
                EndExcludedRegion(ref reader, region);
            }
            else if (reader.HasCompileTimeIfPrefix || IsCompileTimeSwitchStart(ref reader))
            {
                ParseDirectiveOrItem(ref reader, ref list);
            }
            else
            {
                list.ParseItem(ref reader);
            }
        }

        // The tokenizer closes every block at the end of the source; the loop ends here only after the block's EndBlock.
        return reader.PreviousSyntaxEnd;
    }

    private static void ParseDirectiveOrItem<TList>(ref TokenReader reader, ref TList list)
        where TList : IItemList, allows ref struct
    {
        if (IsCompileTimeSwitchStart(ref reader))
        {
            var arms = CompileTimeSwitchArms.Begin(ref reader);
            while (arms.TryNext(ref reader, out var arm))
            {
                if (arm.Kind == CompileTimeSwitchArmKind.InvalidItems)
                {
                    var invalid = BeginInvalidSwitchItems(ref reader, arms.Marker);
                    ParseItems(ref reader, ref list, stopAtCaseGroupBoundary: true);
                    EndInvalidSwitchItems(ref reader, invalid);
                }
                else if (arm.Kind == CompileTimeSwitchArmKind.Selected)
                {
                    reader.Advance(); // StartBlock
                    ParseItems(ref reader, ref list);
                }
                else
                {
                    var region = BeginExcludedRegion(ref reader, arms.Marker, arm.Header, arm.Header.Start);
                    reader.Advance(); // StartBlock
                    ParseItems(ref reader, ref list);
                    EndExcludedRegion(ref reader, region);
                }
            }

            if (arms.Unselected(ref reader) is { } unselected)
            {
                list.AddMarker(ref reader, unselected);
            }

            return;
        }

        if (reader.HasCompileTimeIfPrefix && reader.CurrentTokenKind == TokenKind.StartBlock)
        {
            RejectDirectiveBlockAttributes(ref reader);
            reader.Advance(); // StartBlock
            ParseItems(ref reader, ref list);
            return;
        }

        list.ParseItem(ref reader);
    }

    /// <summary>The items of an executable body (SPEC F.10.1): excluded syntax extends its Constraint prefix and goes to its directive's marker.</summary>
    /// <param name="function">The function whose body this is, if any.</param>
    /// <param name="originOwner">The declaration that owns leading Origin relations, if not the function.</param>
    private ref struct ExecutableItems(FunctionKoto? function, Koto? originOwner) : IItemList
    {
        public TemporaryKotoList Items;

        private ExecutableItemState state = new(function, originOwner);

        public readonly bool RequiresItem => true;

        public void ParseItem(ref TokenReader reader)
            => ParseExecutableItem(ref reader, ref this.Items, ref this.state);

        public void AddMarker(ref TokenReader reader, Koto marker)
            => this.Items.Add(marker);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void ParseExecutableItem(ref TokenReader reader, ref TemporaryKotoList items, ref ExecutableItemState state)
    {
        // Excluded syntax is parsed like selected syntax but registers nothing with the enclosing declarations: its parts go to the
        // marker of its directive (SPEC 19.4).
        var function = state.Function;
        if (IsOriginRelationStart(ref reader))
        {
            ReportPendingAttributes(ref reader);
            RejectAccessWord(ref reader);
            var relation = ParseOriginRelation(ref reader);
            if ((function ?? state.OriginOwner) is { } owner && !state.SeenExecutableItem && function is not { IsAnonymous: true } and not { IsDestructor: true } and not { IsSpecialization: true })
            {
                if (reader.ExcludingMarker is { } marker)
                {
                    marker.AddSource(relation);
                }
                else
                {
                    OriginClauses.Add(owner, relation);
                }
            }
            else
            {
                relation.Unexpected(SyntaxForm.OriginClause);
            }

            return;
        }

        if (IsEffectStart(ref reader, specification: false))
        {
            ParseBodyEffect(ref reader, state.SeenExecutableItem ? null : function);
            return;
        }

        // SPEC 7.5: every function, constructor, destructor and accessor body begins with its leading region, whatever the declaration's
        // generic parameters: an unparenthesized item that derives ConstraintClause is a Constraint there, never an expression statement,
        // and Binding judges its subject; after the region only one whose subject is rooted in a generic parameter is (a misplaced one).
        // A subject alone (a Name path, Self or a primitive) is read where it starts; any other is the expression parser's operand,
        // decided at its `is` by its shape (IsAssociatedTypeReference), so the one parse of the shared prefix serves both readings.
        var body = function is not null || state.OriginOwner is PropertyAccessorKoto;
        var rooted = body && IsRootedInGenericParameter(ref reader, function);
        if (body && (HasSimpleConstraintSubject(ref reader) || (reader.CurrentTokenKind.IsPrimitiveType() && reader.PeekKind(1) == TokenKind.Is)) &&
            (!state.SeenExecutableItem || rooted))
        {
            ReportPendingAttributes(ref reader);
            RejectAccessWord(ref reader);
            var misplaced = MisplacedConstraint(ref reader, state, function, reader.CurrentTokenRange);
            AddBodyConstraint(ref reader, function, ParseTypeConstraint(ref reader), misplaced);
            return;
        }

        var oldPosition = reader.Position;
        var broken = false;
        Koto? item;
        if (!body)
        {
            item = ParseBlockItem(ref reader);
        }
        else if (!TryParseStatementItem(ref reader, out item))
        {
            var start = reader.CurrentTokenRange;
            var lastError = reader.Diagnostic.LastError;
            var originEnd = state.SeenExecutableItem ? 0 : SkipOriginExpression(ref reader);
            var operand = ParseExpression(ref reader, ComparisonBindingPower + 1);
            if (KindAfterOrigins(ref reader, 0) == TokenKind.Is && (!state.SeenExecutableItem || rooted) && IsAssociatedTypeReference(operand))
            {
                var subject = ParseTypeOrigin(ref reader, operand); // AssociatedTypeReference := .. OriginBraces? (SPEC F.6.2).
                var misplaced = MisplacedConstraint(ref reader, state, function, start);
                AddBodyConstraint(ref reader, function, FinishConstraint(ref reader, subject, lastError, finishLine: true), misplaced);
                return;
            }

            item = ContinueExpression(ref reader, operand, 0);
            broken = originEnd != 0 && reader.Position == oldPosition + originEnd && reader.CurrentTokenKind.IsIdentifierOrContextualKeyword();
            if (broken)
            {
                // SPEC F.10.1: no item has a Name behind its expression. In the leading region (7.5) an OriginExpression alone before that
                // Name is a broken clause: what the line was is not known, so an Error stands for it, its Names are not judged and the region
                // goes on. Any other item is a statement, which keeps its tree. Excluded syntax registers no recovery (SPEC 19.4).
                reader.ExpectLineEnd();
                item = reader.NewErrorKoto();
                if (!reader.InExcludedSyntax)
                {
                    reader.CodeContext.RecordRecovery(item, reader.Diagnostic.LastError!.Value);
                }
            }
        }

        state.SeenExecutableItem |= !broken;
        if (item is not null)
        {
            if (reader.ExcludingMarker is { } marker)
            {
                marker.AddSource(item);
            }
            else
            {
                items.Add(item);
            }
        }

        if (reader.CurrentTokenKind is not (TokenKind.Separator or TokenKind.EndBlock))
        {
            reader.ExpectLineEnd();
        }

        if (reader.Position == oldPosition)
        {
            reader.Advance();
        }
    }

    // SPEC 7.5: a Constraint after the leading region, or in a destructor's or an accessor's body, which takes none, is misplaced.
    private static DiagnosticKey? MisplacedConstraint(ref TokenReader reader, in ExecutableItemState state, FunctionKoto? function, SourceSpan subject)
        => state.SeenExecutableItem || function is not { IsDestructor: false } ? reader.Unexpected(SyntaxForm.ConstraintPrefix, subject) : null;

    // The prefix stays a Constraint of the function (SPEC 7.5); a misplaced one is a recovery, so Binding's own judgement of it is derived.
    // Excluded syntax registers no recovery, and its directive's marker keeps the Constraint (SPEC 19.4).
    private static void AddBodyConstraint(ref TokenReader reader, FunctionKoto? function, IsKoto constraint, DiagnosticKey? misplaced)
    {
        if (function is not { IsDestructor: false })
        {
            return;
        }

        if (reader.ExcludingMarker is { } marker)
        {
            marker.AddSource(constraint);
            return;
        }

        function.AddTypeConstraint(constraint);
        if (misplaced is { } cause && !reader.InExcludedSyntax)
        {
            reader.CodeContext.RecordRecovery(constraint, cause);
        }
    }

    /// <summary>
    /// Gets whether a Container keyword at the current token declares a Container. The contextual keyword is a Name (SPEC F.3)
    /// where an expression continues after it, through an operator, a member access, a call or an index, and where its line ends
    /// without an indented body; anything else, its Name or a token no expression takes there, makes it a declaration.
    /// </summary>
    /// <param name="reader">The token reader.</param>
    /// <returns><see langword="true"/> for a Container declaration.</returns>
    internal static bool IsContainerDeclarationStart(ref TokenReader reader)
    {
        if (HeaderWords[(byte)reader.CurrentTokenKind] != HeaderWord.ContainerIntroducer)
        {
            return false;
        }

        var next = reader.PeekKind(1);
        return next switch
        {
            TokenKind.Separator => reader.PeekKind(2) == TokenKind.StartBlock,
            TokenKind.EndBlock => false,
            _ => InfixLeftBindingPower[(byte)next] == 0 && !IsPostfixOperator[(byte)next],
        };
    }

    /// <summary>Whether an alias declaration starts here (SPEC F.6.1): <c>alias</c> before a Name or <c>::</c>, which no expression
    /// and no Case has there.</summary>
    /// <param name="reader">The token reader.</param>
    /// <returns><see langword="true"/> at an alias declaration.</returns>
    internal static bool IsAliasStart(ref TokenReader reader)
        => reader.CurrentTokenKind == TokenKind.Alias && (reader.PeekKind(1).IsIdentifierOrContextualKeyword() || reader.PeekKind(1) == TokenKind.ColonColon);

    /// <summary>Whether <c>alias Name = Target</c> starts here, in its form or in the one with the former arrow.</summary>
    /// <param name="reader">The token reader.</param>
    /// <returns><see langword="true"/> at a named alias.</returns>
    internal static bool IsNamedAliasStart(ref TokenReader reader)
        => IsAliasStart(ref reader) && reader.PeekKind(2) is TokenKind.Equals or TokenKind.EqualsGreaterThan;

    // Whether a declaration follows an executable item's modifiers: the header table's introducers (Appendix F.6.1), a Container
    // word and `func` only where their declaration starts, and a SpecializationDeclaration's `specialize func` (F.6.3).
    // `rootgroup` is answered apart from the table, as before R9-F6-10, though SPEC F.3.2 makes it a declaration introducer: its arm
    // goes with the placement record of a misplaced `rootgroup` (PLAN G803).
    private static bool IntroducesDeclaration(ref TokenReader reader)
        => reader.CurrentTokenKind switch
        {
            TokenKind.Func => IsFunctionDefinitionStart(ref reader),
            TokenKind.RootGroup => false,
            var kind => HeaderWords[(byte)kind] switch
            {
                HeaderWord.ContainerIntroducer => IsContainerDeclarationStart(ref reader),
                HeaderWord.DeclarationIntroducer => true,
                _ => IsSpecializationStart(ref reader),
            },
        };

    /// <summary>Whether a SpecializationDeclaration starts here (SPEC F.6.3): the contextual keyword <c>specialize</c> before <c>func</c>.</summary>
    /// <param name="reader">The token reader.</param>
    /// <returns><see langword="true"/> at a specialization.</returns>
    internal static bool IsSpecializationStart(ref TokenReader reader)
        => reader.IsCurrentIdentifier("specialize") && reader.PeekKind(1) == TokenKind.Func;

    /// <summary>Parses a specialization in an item list that takes none (SPEC 8.13.1, F.6: an executable body or a Contract): it is
    /// reported at its introducer, <c>specialize func</c>, parsed whole, so its header's and body's own records stay (SPEC 8.13.2;
    /// DECISIONS BU-149's specialization row), and kept in its list with its placement Error (<see cref="FunctionKoto.Placement"/>),
    /// on which the checks that need its declaration scope rest; Binding matches it to no target.</summary>
    /// <param name="reader">The token reader at the specialization (<see cref="IsSpecializationStart"/>).</param>
    /// <returns>The specialization, or <see langword="null"/> when its header failed.</returns>
    internal static FunctionKoto? ParseMisplacedSpecialization(ref TokenReader reader)
    {
        var introducer = SourceSpan.FromBounds(reader.CurrentToken.Span.Start, reader.PeekToken(1).Span.End);
        var cause = reader.Unexpected(SyntaxForm.SpecializationDeclaration, introducer);
        var function = ParseSpecialization(ref reader);
        if (function is not null)
        {
            function.Placement = new ErrorKoto(reader.CodeContext, introducer) { Cause = cause };
        }

        return function;
    }

    /// <summary>Whether a named function definition starts here (Appendix F.6.1 FunctionDeclaration, F.10 LocalFunction): <c>func</c>
    /// before a Name. <c>func</c> before a parameter or generic parameter list is an anonymous function, an expression (SPEC 9.4).</summary>
    /// <param name="reader">The token reader.</param>
    /// <returns><see langword="true"/> at a named function definition.</returns>
    internal static bool IsFunctionDefinitionStart(ref TokenReader reader)
        => reader.CurrentTokenKind == TokenKind.Func && reader.PeekKind(1) is not (TokenKind.OpenParenthesis or TokenKind.OpenBracket);

    /// <summary>Parses a named function definition of the execution scope or of a body, with its Body.</summary>
    /// <param name="reader">The token reader at <c>func</c> (<see cref="IsFunctionDefinitionStart"/>).</param>
    /// <returns>The function, or <see langword="null"/> when its header failed.</returns>
    internal static FunctionKoto? ParseFunctionItem(ref TokenReader reader)
    {
        reader.Advance();
        var function = ParseFuncDeclaration(ref reader, FunctionForm.Function);
        if (function is null)
        {
            return null;
        }

        ParseNamedFunctionBody(ref reader, function);
        JudgeVirtualAdmission(function);
        return function;
    }

    internal static Koto? ParseBlockItem(ref TokenReader reader)
        => TryParseStatementItem(ref reader, out var item) ? item : ParseExpression(ref reader);

    // SPEC F.10.1: an executable item that is no expression statement (a declaration, a statement, a discard, a test verification,
    // a skipped modifier line): true with the item, or null for a line skipped as one; false where the item is an expression, which
    // the caller parses.
    private static bool TryParseStatementItem(ref TokenReader reader, out Koto? item)
    {
        item = null;
        if (reader.ModifierKind != ModifierKind.NoModifier && !IntroducesDeclaration(ref reader))
        {
            // Modifiers introduce a declaration; the line and the body it would have introduced are skipped as one.
            var cause = reader.Expect(SyntaxForm.Declaration);
            if (!reader.InExcludedSyntax)
            {
                // Excluded syntax records no omission for the selected program (SPEC 19.4).
                reader.CodeContext.Kotonoha.RecordOmission(cause);
            }

            SkipDeclarationLine(ref reader);
            return true;
        }

        if (reader.AttributeKoto is { } attribute && !IsFunctionDefinitionStart(ref reader))
        {
            // Only a named function among executable items takes attributes (SPEC 6.7, F.10); a misplaced one attaches to nothing,
            // so the item it precedes is checked on its own.
            reader.Unexpected(SyntaxForm.Attribute, attribute.Span);
            reader.AttributeKoto = null;
        }

        if (reader.CurrentTokenKind == TokenKind.Underscore && reader.PeekKind(1) == TokenKind.Equals)
        {
            var discardToken = reader.Read();
            reader.Advance();
            var value = ParseRequiredExpression(ref reader);
            item = new DiscardKoto(ref reader, SourceSpan.FromBounds(discardToken.Span.Start, Math.Max(discardToken.Span.End, value.Span.End)), value);
            return true;
        }

        if (reader.CurrentTokenKind == TokenKind.Dollar && reader.PeekKind(1) is TokenKind.Identifier or TokenKind.Require)
        {
            var probe = reader;
            var start = probe.Read();
            var require = probe.CurrentTokenKind == TokenKind.Require;
            if (require || probe.IsCurrentIdentifier("expect"))
            {
                reader = probe;
                reader.Advance();
                if (!reader.TryConsume(TokenKind.OpenParenthesis))
                {
                    reader.Expect(SyntaxForm.OpenParenthesis);
                    item = reader.NewErrorKoto();
                    return true;
                }

                var arguments = ParseArgumentList(ref reader, out var labels);
                var trailing = reader.PeekKind(-1) == TokenKind.Comma;
                var closed = reader.TryConsume(TokenKind.CloseParenthesis);
                DiagnosticKey? malformed = null;

                // "(" Expression ("," "message" ":" Expression)? ")" (SPEC F.10.1): an unlabeled condition and an optional message.
                var wellFormed = closed && !trailing && arguments.Length switch
                {
                    1 => labels is null or [] or [null, ..],
                    2 => labels is [null, "message", ..],
                    _ => false,
                };
                if (!wellFormed)
                {
                    malformed = reader.Unexpected(SyntaxForm.TestVerificationArguments, start.Span);
                }

                // A malformed list keeps its condition; a second argument stands as a recovery, so no message check repeats the Error.
                var message = arguments.Length > 1 ? (malformed is { } cause ? new ErrorKoto(ref reader, arguments[1].Span) { Cause = cause } : arguments[1]) : null;
                item = new TestVerificationKoto(ref reader, SourceSpan.FromBounds(start.Span.Start, reader.PreviousSyntaxEnd), require, arguments.Length > 0 ? arguments[0] : reader.NewErrorKoto(), message);
                return true;
            }
        }

        if (IsSpecializationStart(ref reader))
        {
            // A specialization belongs to the source root or a Container (SPEC 8.13.1, F.6.1; the root reads its own,
            // GroupKoto.ParseRootItem); no executable body takes one (F.6.3, F.10.1).
            item = ParseMisplacedSpecialization(ref reader);
            return true;
        }

        if (reader.CurrentTokenKind == TokenKind.Require)
        {
            item = ParseRequire(ref reader);
            return true;
        }

        if (IsBlockStatementStart(ref reader))
        {
            item = ParseBlockStatement(ref reader);
            return true;
        }

        var token = reader.CurrentToken;
        if (IsContainerDeclarationStart(ref reader))
        {
            // No Container nests in an executable block (SPEC 6.1.1); the declaration is skipped with its body.
            OmitDeclaration(ref reader, reader.Unexpected(token.Kind == TokenKind.Extension ? SyntaxForm.ExtensionDeclaration : SyntaxForm.ContainerDeclaration, token.Span));
            return true;
        }

        if (IsAliasStart(ref reader))
        {
            OmitDeclaration(ref reader, reader.Unexpected(SyntaxForm.AliasDeclaration, token.Span)); // No executable body takes an alias (SPEC F.6.1).
            return true;
        }

        switch (token.Kind)
        {
            case TokenKind.Let:
            case TokenKind.Var:
                reader.Advance();
                item = ParseField(ref reader, token);
                return true;

            case TokenKind.Func:
                if (!IsFunctionDefinitionStart(ref reader))
                {
                    return false;
                }

                // A local function takes no access word (SPEC 9.3, F.10 LocalFunction).
                RejectAccessWord(ref reader);
                item = ParseFunctionItem(ref reader);
                return true;

            default:
                return false;
        }
    }

    // unsafe is contextual: it introduces a statement only before a Body (or an obsolete body colon/missing body
    // at statement start). A following operator, call, index, or member access keeps it an ordinary Name (SPEC F.3).
    private static bool IsBlockStatementStart(ref TokenReader reader, bool expressionPosition = false)
        => reader.CurrentTokenKind == TokenKind.Defer ||
            (reader.IsCurrentIdentifier(Constants.UnsafeKeyword) &&
                (reader.PeekKind(1) is TokenKind.EqualsGreaterThan or TokenKind.StartBlock ||
                    (!expressionPosition && reader.PeekKind(1) == TokenKind.Colon) ||
                    (reader.PeekKind(1) == TokenKind.Separator && reader.PeekKind(2) == TokenKind.StartBlock) ||
                    (!expressionPosition && reader.PeekKind(1) is TokenKind.Separator or TokenKind.EndBlock or TokenKind.Invalid)));

    private static BlockStatementKoto ParseBlockStatement(ref TokenReader reader)
    {
        var isUnsafe = reader.IsCurrentIdentifier(Constants.UnsafeKeyword);
        var header = reader.Read();
        var context = reader.TakeContext();
        var body = ParseRequiredBody(ref reader);
        reader.RestoreContext(context);
        var span = SourceSpan.FromBounds(header.Span.Start, Math.Max(header.Span.End, body.Span.End));
        return isUnsafe
            ? new UnsafeBlockKoto(ref reader, span, body, body.IsExpressionBody)
            : new DeferredBlockKoto(ref reader, span, body, body.IsExpressionBody);
    }

    // The required indented body after a construct's header, parsed as its owning function's block when it has one (a function expression's).
    internal static CodeBlockKoto ParseRequiredBlock(ref TokenReader reader, FunctionKoto? function = null)
    {
        // Inside a single-item body, every construct with a Body in the same region, an anonymous function included, uses one
        // (SPEC F.4.4); the indented body is still parsed.
        if (reader.SingleBodyRegion)
        {
            reader.Expect(SyntaxForm.ArrowBody);
        }

        if (reader.TrySkipSeparatorsTo(TokenKind.StartBlock))
        {
            return ParseFunctionBlock(ref reader, function);
        }

        // A token left on the header's line, before the indented body that follows, is where the header's line should end, as
        // after a function header; the body is still the header's.
        if (reader.IndentedBodyFollows())
        {
            reader.Expect(SyntaxForm.LineEnd);
            reader.SkipHeaderLine();
            return ParseFunctionBlock(ref reader, function);
        }

        // An empty body is supplied where the body is missing. It is a recovery: a check that reads its Type or its normal
        // completion reads the parser's guess and rests on the Error (DIAGNOSTICS.md §4.3). The rest of the header's line goes
        // with it, so an aligned else on the next line still continues the header.
        var cause = reader.Expect(SyntaxForm.Body);
        var supplied = new CodeBlockKoto(ref reader, new SourceSpan(reader.PreviousSyntaxEnd, 0), []);
        reader.CodeContext.RecordRecovery(supplied, cause);
        reader.SkipHeaderLine();
        return supplied;
    }

    internal static CodeBlockKoto ParseRequiredBody(ref TokenReader reader, bool ifBody = false)
    {
        if (reader.CurrentTokenKind != TokenKind.EqualsGreaterThan)
        {
            return ParseRequiredBlock(ref reader);
        }

        var expression = ParseSingleBodyItem(ref reader, ifBody);
        return new CodeBlockKoto(ref reader, expression.Span, [expression]) { IsExpressionBody = true };
    }

    internal static Koto ParseSingleBodyItem(ref TokenReader reader, bool ifBody = false)
    {
        var headerEnd = reader.PreviousEnd;
        var arrow = reader.Read();
        if (!reader.SameLine(headerEnd, arrow.Span.Start) || !reader.SameLine(arrow.Span.End, reader.CurrentTokenRange.Start) || IsExpressionBoundary(ref reader))
        {
            // The expression body belongs on the header's line, right after its arrow. The Error expression is supplied for the
            // missing body, a recovery like the empty block of a missing indented body.
            var cause = reader.Expect(SyntaxForm.Expression);
            var supplied = reader.NewErrorKoto();
            reader.CodeContext.RecordRecovery(supplied, cause);
            return supplied;
        }

        var region = reader.EnterSingleBody(ifBody);
        reader.Depth++; // The item lies one level below its body or function (DECISIONS BU-112).
        try
        {
            if (reader.PastLimit)
            {
                return reader.SkipExpressionPastLimit();
            }

            if (reader.CurrentTokenKind == TokenKind.Dollar ||
                (reader.CurrentTokenKind == TokenKind.Underscore && reader.PeekKind(1) == TokenKind.Equals))
            {
                return ParseBlockItem(ref reader) ?? reader.NewErrorKoto();
            }

            if (reader.CurrentTokenKind == TokenKind.Require)
            {
                return ParseRequire(ref reader);
            }

            if (IsEffectStart(ref reader, specification: false))
            {
                // A single item is an expression or a statement and has no leading region (SPEC F.10.1, 7.5), so an effect item
                // there is misplaced in every body; the body holds the Error it rests on, as a missing body does.
                var misplaced = ParseBodyEffect(ref reader, null);
                var supplied = reader.NewErrorKoto();
                if (misplaced is { } cause)
                {
                    reader.CodeContext.RecordRecovery(supplied, cause);
                }

                return supplied;
            }

            return IsBlockStatementStart(ref reader) ? ParseBlockStatement(ref reader) : ParseRequiredExpression(ref reader);
        }
        finally
        {
            reader.Depth--;
            reader.RestoreRegion(region);
        }
    }
}
