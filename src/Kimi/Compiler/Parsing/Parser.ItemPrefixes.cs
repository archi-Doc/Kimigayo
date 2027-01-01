// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using Kimi.Compiler.Helper;
using Kimi.Compiler.Lexing;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

#pragma warning disable SA1202 // Parsing helpers are grouped by syntax.

// What comes before an item: attributes (SPEC 6.7), declaration modifiers (Appendix F.3.3) and the compile-time directives before it.
// Input: a reader at an item's start. Output: the pending prefix in the reader, which the item takes (TokenReader.TakeContext), and where
// its written header starts (TokenReader.HeaderPosition); whether an unavailable declaration header was recognized, which its caller skips;
// an attribute chain's nodes; and the protected-placement judgment (SPEC 9.4.1, 19.4): the Syntax-requirement record at the function's
// SignatureSpan or the binding's Name (else at the declaration), written by JudgeProtectedPlacement at its six sites (a Container, a
// Property, an accessor, a function, a named alias and the root group) once the declaration has taken its prefix; and the virtual/override admission (SPEC 6.4.1,
// 19.4): InvalidVirtualDeclaration_Kd under the Syntax requirement at the dispatch modifier, a record on complete syntax and no recovery,
// with its record's key published on the function (FunctionKoto.VirtualAdmission), written by JudgeVirtualAdmission at the two
// named-function sites (a Container's func item, ParseFunctionItem) once the body is parsed.
// Invariants: a modifier shares the line of the word that introduces its declaration, and modifiers that end their line are dropped with one
// report; a static, and an open anywhere but before struct, is reported where it is read and kept only for recovery (Judged); the prefix's
// attributes attach only to the declaration that takes the prefix, and a misplaced or rejected attribute attaches to nothing.
// Prohibitions: a directive's selection belongs to Parser.Directives; this part parses no item.
public static partial class Parser
{
    /// <summary>The words of a declaration header line (Appendix F.6), per token kind (<see cref="HeaderWords"/>).</summary>
    private enum HeaderWord : byte
    {
        /// <summary>No header word: the line is no modifier header.</summary>
        None,

        /// <summary>An access word or <c>static</c>.</summary>
        Modifier,

        /// <summary>A word that introduces a declaration.</summary>
        DeclarationIntroducer,

        /// <summary>A contextual Container word (SPEC F.3.2): the introducer of a GroupDeclaration, StructureDeclaration,
        /// EnumDeclaration or ContractDeclaration (Appendix F.6.1), or the unavailable <c>extension</c>. It introduces a declaration
        /// where <see cref="IsContainerDeclarationStart"/> holds, and on a modifier header line.</summary>
        ContainerIntroducer,

        /// <summary>A word that introduces an accessor (<c>get</c>, <c>set</c>).</summary>
        AccessorIntroducer,
    }

    /// <summary>What a header line is (<see cref="ScanHeaderModifiers"/>).</summary>
    private enum HeaderScan
    {
        /// <summary>No modifier header: its words, if any, are ordinary Names and the item reads it.</summary>
        Ordinary,

        /// <summary>A header whose modifier words (<see cref="ModifierWord"/>) are modifiers.</summary>
        Modifiers,

        /// <summary>An unavailable modifier or a function's modifier off a function was reported; the reader stands at the introducer.</summary>
        Reported,
    }

    // SPEC 6.4.1's eligibility and inherited-header rules, in check order; VirtualDeclarationRule explains each (DECISIONS BU-111).
    private enum VirtualDeclarationCause : byte
    {
        NotStructFunction,
        OwnGenericParameters,
        Receiver,
        NoBody,
        NotOpen,
        Private,
        RedeclaredConstraints,
    }

    /// <summary>Reports the pending attributes before an item whose production takes none (SPEC 6.7, Appendix F), such as a Contract
    /// item, a <c>drop</c>, an override or a Constraint; each attaches to nothing, as a misplaced attribute does, so no node holds an
    /// attribute its production does not take.</summary>
    /// <param name="reader">The token reader.</param>
    internal static void ReportPendingAttributes(ref TokenReader reader)
    {
        for (var attribute = reader.AttributeKoto; attribute is not null; attribute = attribute.AttributeChain)
        {
            reader.Unexpected(SyntaxForm.Attribute, attribute.Span);
        }

        reader.AttributeKoto = null;
    }

    /// <summary>Reports the pending attributes before <c>init</c> that a constructor does not take (SPEC 6.7): it takes only the
    /// implementation Attributes, whose kinds exist only in the Kimi library's own sources (<see cref="AttributeKoto.Classify"/>), so
    /// every attribute before a user constructor is reported. Each reported one attaches to nothing; the others stay pending, in
    /// their order, for the constructor.</summary>
    /// <param name="reader">The token reader.</param>
    internal static void ReportConstructorAttributes(ref TokenReader reader)
    {
        AttributeKoto? kept = null, last = null;
        for (var attribute = reader.AttributeKoto; attribute is not null;)
        {
            var next = attribute.AttributeChain;
            attribute.AttributeChain = null;
            if (!attribute.IsImplementation)
            {
                reader.Unexpected(SyntaxForm.Attribute, attribute.Span);
            }
            else if (last is null)
            {
                kept = last = attribute;
            }
            else
            {
                last = last.AttributeChain = attribute;
            }

            attribute = next;
        }

        reader.AttributeKoto = kept;
    }

    /// <summary>Rejects the pending access word before an item whose production has no Access (Appendix F; SPEC 6.1.1, 9.3), such as
    /// an opening alias, a root function other than <c>public main</c>, a local function or binding, a Contract requirement, a <c>drop</c>, a
    /// Case, an <c>associate</c>, a specialization, or a Constraint, Origin relation or effect clause. The written word is misplaced
    /// where it stands (the first one of a two-word form), once, and is dropped: nothing is recovered, so no node holds an access word
    /// its production does not take and no later check judges it. Called before the item takes the prefix.</summary>
    /// <param name="reader">The token reader.</param>
    internal static void RejectAccessWord(ref TokenReader reader)
    {
        reader.Written?.Bar(in reader);
        var access = reader.ModifierKind.ExtractAccessibilityModifiers();
        if (access != ModifierKind.NoModifier)
        {
            reader.Unexpected(SyntaxForm.Decoration, reader.AccessModifierSpan);
            reader.ModifierKind ^= access;
            reader.AccessModifierSpan = default;
        }
    }

    /// <summary>Judges a protected form (SPEC 9.4.1): protected, protected internal and private protected apply only to the members of a
    /// struct, including Containers declared directly in it. The row reads the declaration's written access and the kind of the container
    /// that declares it (<see cref="DeclarationContainerKoto.Declaring"/>), a source check (SPEC 19.4). The record names that container at
    /// the function's signature, the binding's Name or the Container's word. The access word stays and nothing is recovered, so the
    /// declaration and its uses are checked as written, in selected and excluded syntax alike. Called once the declaration has taken its
    /// prefix.</summary>
    /// <param name="declaration">A Container, function, Property, binding, named alias or accessor, which takes an access word (an inline or a requirement
    /// accessor takes none: RejectAccessorModifier).</param>
    /// <param name="host">The container whose items include the declaration.</param>
    internal static void JudgeProtectedPlacement(DeclarationKoto declaration, DeclarationContainerKoto host)
    {
        var access = (declaration switch
        {
            DeclarationContainerKoto container => container.Modifier,
            FunctionKoto function => function.Modifier,
            VariableKoto variable => variable.Modifier,
            PropertyAccessorKoto accessor => accessor.Modifier,
            AliasKoto alias => alias.Modifier,
            _ => ModifierKind.NoModifier,
        }).ExtractAccessibilityModifiers();

        if (access is not (ModifierKind.Protected or ModifierKind.ProtectedAndInternal or ModifierKind.ProtectedOrInternal))
        {
            return;
        }

        var declaring = host.Declaring switch
        {
            StructKoto => null,
            { IsRoot: true } => "the source root",
            GroupKoto group => $"{TokenKind.Group.ToText()} {group.Name}",
            EnumKoto enumeration => $"{TokenKind.Enum.ToText()} {enumeration.Name}",
            ContractKoto => throw new InvalidOperationException("A Contract item holds an access word the parser rejects (InternalInvariant; G689)."),
            _ => "a Container other than a struct",
        };
        if (declaring is null)
        {
            return;
        }

        SourceSpan? span = declaration switch
        {
            FunctionKoto { SignatureSpan.Length: > 0 } function => function.SignatureSpan,
            VariableKoto variable => variable.NameKoto.Span,
            AliasKoto alias => alias.NameSpan,
            _ => null,
        };
        declaration.ReportIn(declaration.DiagnosticCollection, DiagnosticRequirement.Syntax, DiagnosticCode.ProtectedPlacement_Kd, declaring, span: span);
    }

    /// <summary>Judges a virtual or override declaration's admission (SPEC 6.4.1, 19.4): the first cause it breaks, in check order, read
    /// from the function's written header, body and Constraint region and from the container that declares it
    /// (<see cref="FunctionKoto.DeclaringContainer"/>: its kind and <c>open</c>). The receiver's Semantics is its written outer layer once
    /// grouping and redundant <c>owner</c> prefixes normalize away (<see cref="TypeKoto.TransparentInner"/>); its target is Binding's
    /// (SPEC 7.3.1), and an override's base clause is slot matching's (merging, SPEC 6.1.2). The function's syntax is complete, so the
    /// record makes it no recovery: each Binding check on it reports by its own inputs (SPEC 23.1.2), and the record's key, written with
    /// it (<see cref="FunctionKoto.VirtualAdmission"/>), is what its slot eligibility rests on (Binding's RestsOnSyntaxRecord); a recovered
    /// function (Syntax.SecondModifier, Syntax.OverrideHeader, Syntax.ReceiverParameter) is not judged. Called in selected and excluded
    /// syntax alike (SPEC 19.4) once the body and the Constraint region are parsed.</summary>
    /// <param name="function">A named function: a Container's func item, or a function of the execution scope or of a body.</param>
    internal static void JudgeVirtualAdmission(FunctionKoto function)
    {
        if ((!function.IsVirtual && !function.IsOverride) || function.CodeContext.RecoveryCause(function) is not null ||
            VirtualDeclarationFailure(function) is not { } cause)
        {
            return;
        }

        function.ReportIn(
            function.DiagnosticCollection,
            DiagnosticRequirement.Syntax,
            DiagnosticCode.InvalidVirtualDeclaration_Kd,
            span: function.DispatchModifierSpan,
            evidence: [cause, VirtualDeclarationRule(cause)],
            related: [("declaration", function, "the virtual or override declaration")]);
        function.VirtualAdmission = function.KeyIn(function.DiagnosticCollection, DiagnosticRequirement.Syntax); // The Report's own key (Koto.ReportIn).
    }

    // SPEC 6.4.1: the first cause a virtual or override function breaks, or null. The container's kind is the whole first cause at the two
    // sites: ParseFuncDeclaration sets IsAnonymous, IsConstructor and IsSpecialization from its form (Parser.Functions), and the sites pass
    // Requirement, Member or Function; IsDestructor is set by the drop item alone; and the Requirement form is a Contract's, whose
    // DeclaringContainer is a Contract (CreateDetached keeps the kind).
    private static VirtualDeclarationCause? VirtualDeclarationFailure(FunctionKoto function)
    {
        if (function.DeclaringContainer is not StructKoto structure)
        {
            return VirtualDeclarationCause.NotStructFunction;
        }

        if (function.GenericArguments.Count != 0)
        {
            return VirtualDeclarationCause.OwnGenericParameters;
        }

        if (ReceiverSemantics(function) is not (SemanticsKind.ObjRef or SemanticsKind.ObjUniq))
        {
            return VirtualDeclarationCause.Receiver;
        }

        if (function.Body is null && function.ExpressionBody is null && !function.MissingBody)
        {
            return VirtualDeclarationCause.NoBody;
        }

        if (function.IsVirtual)
        {
            if ((structure.Modifier & ModifierKind.Open) == 0)
            {
                return VirtualDeclarationCause.NotOpen;
            }

            if (function.Modifier.ExtractAccessibilityModifiers() is ModifierKind.NoModifier or ModifierKind.Private)
            {
                return VirtualDeclarationCause.Private;
            }
        }
        else if (function.TypeConstraints.Count != 0)
        {
            // The parser judged the rest of the override's header (Syntax.OverrideHeader, F.6.3).
            return VirtualDeclarationCause.RedeclaredConstraints;
        }

        return null;
    }

    // SPEC 6.4.1, 7.3.1: the receiver's written Semantics, or null without a receiver. The receiver is the last parameter named self, as
    // Binding's ReceiverIndex is. Its Semantics is the outer layer once grouping and redundant owner prefixes normalize away (SPEC 3.3.2);
    // the shorthand is ref/Self, and any other written Type is an owner Type.
    private static SemanticsKind? ReceiverSemantics(FunctionKoto function)
    {
        Koto? type = null;
        var parameters = function.Parameters;
        for (var i = 0; i < parameters.Count; i++)
        {
            if (parameters[i].InternalName == "self")
            {
                type = parameters[i].Type;
            }
        }

        while (type is not null && TypeKoto.TransparentInner(type) is { } inner)
        {
            type = inner;
        }

        return type switch
        {
            null => null,
            SyntaxFormKoto { Akind: KotoKind.InferredType } => SemanticsKind.Ref,
            TypeKoto written => written.SemanticsKind,
            _ => SemanticsKind.Owner,
        };
    }

    // SPEC 6.4.1: the rule a cause breaks, the record's Label; each rule fits DiagnosticLimits.ValueLength, so none is elided.
    private static string VirtualDeclarationRule(VirtualDeclarationCause cause) => cause switch
    {
        VirtualDeclarationCause.NotStructFunction => "virtual and override require a direct struct instance function",
        VirtualDeclarationCause.OwnGenericParameters => "a virtual slot has no own generic parameters; enclosing Type parameters remain allowed",
        VirtualDeclarationCause.Receiver => "the receiver must be objref/Self or objuniq/Self; bare self means ref/Self",
        VirtualDeclarationCause.NoBody => "a virtual or override function requires a body",
        VirtualDeclarationCause.NotOpen => "an original virtual slot requires an open struct",
        VirtualDeclarationCause.Private => "an original virtual slot cannot be private; omitted accessibility is private",
        VirtualDeclarationCause.RedeclaredConstraints => "an override inherits constraints; do not redeclare them",
        _ => throw new UnreachableException(),
    };

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ModifierKind GetAccessibilityModifier(TokenKind tokenKind)
        => tokenKind switch
        {
            TokenKind.Public => ModifierKind.Public,
            TokenKind.Protected => ModifierKind.Protected,
            TokenKind.Private => ModifierKind.Private,
            TokenKind.Internal => ModifierKind.Internal,
            _ => ModifierKind.NoModifier,
        };

    /// <summary>Gets the modifiers a declaration check judges: each 'static', and an 'open' anywhere but directly before 'struct', is
    /// reported where it is read and kept only for recovery (SPEC 6.1, 6.2.2), so no declaration check reports it again.</summary>
    /// <param name="kind">The written modifiers.</param>
    /// <returns>The modifiers other than static and open.</returns>
    internal static ModifierKind Judged(this ModifierKind kind)
        => kind & ~(ModifierKind.Static | ModifierKind.Open);

    /// <summary>Gets the access part of a modifier set, its low four bits (public through private protected).</summary>
    /// <param name="kind">The modifier set.</param>
    /// <returns>The access modifiers.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static ModifierKind ExtractAccessibilityModifiers(this ModifierKind kind)
        => kind & (ModifierKind)15;

    /// <summary>Consumes attributes, modifiers, and the compile-time directives before a declaration.</summary>
    /// <param name="reader">The token reader.</param>
    /// <param name="stopAtCaseGroupBoundary">Whether invalid Case Group items must leave the next arm or list end for its owner.</param>
    /// <returns>Whether an unavailable declaration header was recognized and needs recovery; otherwise the reader stands at the item, past
    /// the source's end, at the line boundary after modifiers that were skipped with their body, which are an item of their own, or, under
    /// <paramref name="stopAtCaseGroupBoundary"/>, at the Case Group boundary
    /// (<see cref="IsCaseGroupBoundary"/>) with the prefix dropped.</returns>
    private static bool ConsumeAttributeAndModifier(ref TokenReader reader, bool stopAtCaseGroupBoundary)
    {
        reader.ClearContext();

        var inspectHeader = true;
        var modifiers = false;
        var openSpan = default(SourceSpan);
        while (reader.CanRead)
        {
            if (stopAtCaseGroupBoundary && IsCaseGroupBoundary(ref reader))
            {
                // A misplaced prefix cannot own an arm. Its placement already failed; do not invent a missing target or
                // reinterpret this valid arm as an orphan #case while source-checking the preceding invalid segment.
                reader.ClearContext();
                return false;
            }

            if (inspectHeader)
            {
                // A line of the prefix, or what follows a `#` form, may start the header: the item's is the last one (Appendix F.6).
                reader.HeaderPosition = reader.Position;
                var header = ScanHeaderModifiers(ref reader, HeaderWord.DeclarationIntroducer);
                if (header == HeaderScan.Reported)
                {
                    return true;
                }

                modifiers = header == HeaderScan.Modifiers;
            }

            inspectHeader = false;
            var tokenKind = reader.CurrentTokenKind;
            if (modifiers && tokenKind is TokenKind.Identifier or TokenKind.Unsafe)
            {
                var flag = ModifierWord(reader.GetSpan(reader.CurrentToken));
                if (flag != ModifierKind.NoModifier)
                {
                    if (flag == ModifierKind.Open)
                    {
                        openSpan = reader.CurrentTokenRange;
                    }

                    if ((flag & (ModifierKind.Virtual | ModifierKind.Override)) != 0 && reader.DispatchModifierSpan == default)
                    {
                        reader.DispatchModifierSpan = reader.CurrentTokenRange;
                    }

                    // F.3.3: the word that writes a second function modifier, which the function header reports.
                    if ((flag & FunctionModifiers) != 0 && (reader.ModifierKind & ~flag & FunctionModifiers) != 0 &&
                        reader.SecondModifierSpan == default)
                    {
                        reader.SecondModifierSpan = reader.CurrentTokenRange;
                    }

                    ReadModifierFlag(ref reader, flag);
                    continue;
                }
            }

            switch (tokenKind)
            {
                case TokenKind.Separator:
                    inspectHeader = true;
                    if (EndModifierLine(ref reader))
                    {
                        continue;
                    }

                    return false;

                case TokenKind.Static when !IsOriginRelationStart(ref reader):
                    // static is not a declaration modifier; each is reported here and kept only for recovery (SPEC 6.1), so
                    // neither a repetition nor a declaration check reports it again (Judged).
                    reader.Unexpected(SyntaxForm.StaticModifier);
                    reader.ModifierKind |= ModifierKind.Static;
                    reader.Advance();
                    continue;

                case TokenKind.Public:
                case TokenKind.Protected:
                case TokenKind.Private:
                case TokenKind.Internal:
                    ReadAccessibilityModifier(ref reader, GetAccessibilityModifier(tokenKind));
                    continue;

                case TokenKind.Sharp:
                    inspectHeader = true;
                    if (ConsumeSharpPrefix(ref reader))
                    {
                        continue;
                    }

                    return false;

                default:
                    if (tokenKind == TokenKind.EndBlock)
                    {
                        ReportDanglingHeader(ref reader);
                    }
                    else if (reader.ModifierKind.HasFlag(ModifierKind.Open) && (tokenKind != TokenKind.Struct || reader.PreviousEnd != openSpan.End))
                    {
                        // open applies only to structures and immediately precedes struct (SPEC 6.2.2, F.6). It is reported here
                        // only, so the declaration's own checks do not judge it again (Judged).
                        reader.Unexpected(SyntaxForm.OpenModifier, openSpan);
                    }

                    return false;
            }
        }

        ReportDanglingHeader(ref reader);
        return false;
    }

    /// <summary>Ends a line of the item prefix. Modifiers share the line of the word that introduces their declaration (Appendix F.6), so
    /// modifiers that end their line introduce nothing: the declaration is missing after them and they are dropped, while attributes before
    /// them still precede the next declaration. A static, already reported, is no modifier that needs one. An indented body after them
    /// would be the missing declaration's, so it is skipped with the header, as after a header that fails (OmitDeclaration).</summary>
    /// <param name="reader">The token reader at the line's Separator.</param>
    /// <returns><see langword="false"/> when a body was skipped: the item ends with it; otherwise the prefix continues.</returns>
    private static bool EndModifierLine(ref TokenReader reader)
    {
        if (reader.ModifierKind != ModifierKind.NoModifier)
        {
            if ((reader.ModifierKind & ~ModifierKind.Static) != ModifierKind.NoModifier)
            {
                var cause = reader.Expect(SyntaxForm.Declaration);
                if (reader.TrySkipSeparatorsTo(TokenKind.StartBlock))
                {
                    OmitDeclaration(ref reader, cause);
                    return false;
                }
            }

            reader.ModifierKind = ModifierKind.NoModifier;
            reader.DispatchModifierSpan = default;
            reader.AccessModifierSpan = default;
            reader.SecondModifierSpan = default;
        }

        reader.Advance();
        return true;
    }

    /// <summary>Consumes a <c>#</c> form of the item prefix: a compile-time directive prefix (Appendix F.11) or an attribute (F.6.1).</summary>
    /// <param name="reader">The token reader at <c>#</c>.</param>
    /// <returns><see langword="false"/> when a <c>#switch</c> starts: it is the item itself; otherwise the prefix continues.</returns>
    private static bool ConsumeSharpPrefix(ref TokenReader reader)
    {
        if (reader.ModifierKind != ModifierKind.NoModifier)
        {
            if (reader.PeekKind(1) is not (TokenKind.If or TokenKind.Switch or TokenKind.Case))
            {
                // Attributes precede a declaration's modifiers (Appendix F.6): one after them is misplaced, and it is kept for the
                // declaration as that Error's recovery.
                reader.ReportMisplacedAttributes();
                return true;
            }

            // A directive is an item of its own (Appendix F.11): the modifiers before it introduce nothing.
            if ((reader.ModifierKind & ~ModifierKind.Static) != ModifierKind.NoModifier)
            {
                reader.Expect(SyntaxForm.Declaration);
            }

            reader.ModifierKind = ModifierKind.NoModifier;
            reader.DispatchModifierSpan = default;
            reader.AccessModifierSpan = default;
            reader.SecondModifierSpan = default;
        }

        if (reader.PeekKind(1) == TokenKind.If)
        {
            ParseCompileTimeIfPrefix(ref reader);
            reader.HasCompileTimeIfPrefix = true;
            return true;
        }

        if (reader.PeekKind(1) == TokenKind.Switch)
        {
            return false;
        }

        if (reader.PeekKind(1) == TokenKind.Case)
        {
            // Its Condition is validated and its body is parsed as excluded syntax (SPEC 19.4).
            reader.HasCompileTimeIfPrefix |= ParseOrphanCompileTimeCase(ref reader);
            return true;
        }

        reader.AttributeKoto = ParseAttributeKoto(ref reader, reader.AttributeKoto);
        return true;
    }

    // Attributes, modifiers or a compile-time prefix at the end of a body or of the source introduce no declaration (SPEC 6.7): the
    // declaration is missing after them, and the pending header is dropped.
    private static void ReportDanglingHeader(ref TokenReader reader)
    {
        if (reader.HasCompileTimeIfPrefix || reader.AttributeKoto is not null || reader.ModifierKind != ModifierKind.NoModifier)
        {
            reader.Expect(SyntaxForm.Declaration);
            reader.ClearContext();
        }
    }

    private static void ReadModifierFlag(ref TokenReader reader, ModifierKind flag)
    {
        if (reader.ModifierKind.HasFlag(flag))
        {
            reader.AddDiagnostic(DiagnosticCode.DuplicateModifier_Kd, reader.GetSpan(reader.CurrentToken).ToString());
        }

        reader.ModifierKind |= flag;
        reader.Advance();
    }

    private static void ReadAccessibilityModifier(ref TokenReader reader, ModifierKind kind)
    {
        var acc = reader.ModifierKind.ExtractAccessibilityModifiers();
        if (acc == default)
        {
            // F.3.3: the access specification precedes the modifier. An access word after unsafe, virtual or override is misplaced where
            // it stands and kept, so the declaration has the access it wrote; open's order is OpenModifier's, and static is no modifier.
            if ((reader.ModifierKind & FunctionModifiers) != 0)
            {
                reader.Unexpected(SyntaxForm.AccessAfterModifier);
            }

            reader.ModifierKind |= kind;
            reader.AccessModifierSpan = reader.CurrentTokenRange;
        }
        else if ((acc == ModifierKind.Protected && kind == ModifierKind.Internal) || (acc == ModifierKind.Private && kind == ModifierKind.Protected))
        {
            reader.ModifierKind = (reader.ModifierKind ^ acc) |
                (acc == ModifierKind.Protected ? ModifierKind.ProtectedOrInternal : ModifierKind.ProtectedAndInternal);
        }
        else if (acc == kind)
        {
            reader.AddDiagnostic(DiagnosticCode.DuplicateModifier_Kd, kind.ToText());
        }
        else
        {
            reader.AddDiagnostic(DiagnosticCode.MultipleAccessibilityModifiers_Kd);
        }

        reader.Advance();
    }

    /// <summary>Gets the modifier a word writes on a modifier header (SPEC F.3.3), the one table of these words; all but the reserved
    /// <c>unsafe</c> are ordinary Names on any other line; <c>abstract</c>, which is unavailable, writes none (<see cref="ScanHeaderModifiers"/>).</summary>
    /// <param name="word">The word.</param>
    /// <returns>The modifier, or <see cref="ModifierKind.NoModifier"/>.</returns>
    private static ModifierKind ModifierWord(ReadOnlySpan<char> word) => word switch
    {
        "open" => ModifierKind.Open,
        "virtual" => ModifierKind.Virtual,
        "override" => ModifierKind.Override,
        Constants.UnsafeKeyword => ModifierKind.Unsafe,
        _ => ModifierKind.NoModifier,
    };

    /// <summary>Scans a header line for modifier words before its introducer (SPEC F.3.3): a word among <c>unsafe</c>, <c>virtual</c>,
    /// <c>override</c>, <c>abstract</c> and <c>open</c> is a modifier only when access words, <c>static</c> and such words alone follow
    /// it on the same line before an introducer; elsewhere <c>unsafe</c> starts an expression (SPEC F.10.2) and the others are ordinary
    /// Names, in calls and declaration Names too. The
    /// reader is not advanced unless the header is reported.</summary>
    /// <param name="reader">The token reader at the start of the header.</param>
    /// <param name="introducer">The introducers the header admits: a declaration's or an accessor's.</param>
    /// <returns>What the line is; for <see cref="HeaderScan.Reported"/> the reader stands at the introducer.</returns>
    private static HeaderScan ScanHeaderModifiers(ref TokenReader reader, HeaderWord introducer)
    {
        var unavailable = default(Token);
        var function = default(Token);
        var previousEnd = reader.CurrentTokenRange.Start;
        for (var offset = 0; offset < reader.Remaining; offset++)
        {
            var token = reader.PeekToken(offset);
            if (!reader.SameLine(previousEnd, token.Span.Start))
            {
                return HeaderScan.Ordinary;
            }

            previousEnd = token.Span.End;
            if (token.Kind is TokenKind.Identifier or TokenKind.Unsafe)
            {
                var text = reader.GetSpan(token);
                if (text is "abstract")
                {
                    if (unavailable.Kind == TokenKind.Invalid)
                    {
                        unavailable = token;
                    }

                    continue;
                }

                var flag = ModifierWord(text);
                if (flag != ModifierKind.NoModifier)
                {
                    // An accessor declares nothing (F.3.3): `unsafe` before it is the accessor list's unexpected Name.
                    if ((flag & FunctionModifiers) != 0 && function.Kind == TokenKind.Invalid &&
                        (flag != ModifierKind.Unsafe || introducer == HeaderWord.DeclarationIntroducer))
                    {
                        function = token;
                    }

                    continue;
                }

                // A specialization's `specialize` precedes `func`, which no accessor list admits.
                if (text is "specialize" && reader.PeekKind(offset + 1) == TokenKind.Func)
                {
                    continue;
                }
            }

            var word = HeaderWords[(byte)token.Kind];
            if (word == HeaderWord.Modifier)
            {
                continue;
            }

            // On a header line a Container word is a declaration introducer, whatever follows it (SPEC F.3.3).
            if (word != introducer && (word != HeaderWord.ContainerIntroducer || introducer != HeaderWord.DeclarationIntroducer))
            {
                return HeaderScan.Ordinary;
            }

            if (unavailable.Kind != TokenKind.Invalid)
            {
                reader.Diagnostic.Add(unavailable.Span, DiagnosticCode.UnavailableFeature_Kd, reader.GetSpan(unavailable).ToString());
            }
            else if (token.Kind != TokenKind.Func && function.Kind != TokenKind.Invalid)
            {
                reader.Unexpected(SyntaxForm.VirtualModifier, function.Span);
            }
            else
            {
                return HeaderScan.Modifiers;
            }

            reader.Advance(offset);
            return HeaderScan.Reported;
        }

        return HeaderScan.Ordinary;
    }

    /// <summary>Parses an attribute expression and puts it before the attributes read so far.</summary>
    /// <param name="reader">The token reader.</param>
    /// <param name="previous">The attributes read before it, last first.</param>
    /// <param name="beforeList">Whether the attribute is misplaced where the grammar expects <c>(</c>, such as before a parameter
    /// list. SPEC 6.7 sets no adjacency rule for the argument list, so there the attribute takes a list only when another
    /// <c>(</c> follows it: the last list is the one the grammar expects, as in <c>func f #Test () => ()</c>.</param>
    /// <returns>The attributes with the parsed one first, or <paramref name="previous"/> after an error: a malformed attribute
    /// attaches to nothing.</returns>
    public static AttributeKoto? ParseAttributeKoto(ref TokenReader reader, AttributeKoto? previous, bool beforeList = false)
    {
        reader.TryRead(out var attributeToken);

        var nameToken = reader.CurrentToken;
        var wellFormed = nameToken.Kind.IsIdentifierOrContextualKeyword() && IdentifierHelper.IsUppercase(reader.GetSpan(nameToken));
        if (!wellFormed && nameToken.Kind.IsKeyword())
        {
            if (nameToken.Kind is TokenKind.If or TokenKind.Switch or TokenKind.Case)
            {
                // A directive selects whole items (SPEC 19.1), so here it selects nothing: it is one problem, its Condition is read
                // and set aside, and what follows it is parsed in place.
                reader.Unexpected(SyntaxForm.CompileTimeDirective, SourceSpan.FromBounds(attributeToken.Span.Start, nameToken.Span.End));
                reader.Advance();
                if (nameToken.Kind != TokenKind.Switch && !reader.TryConsume(TokenKind.Underscore) && !IsExpressionBoundary(ref reader))
                {
                    _ = ParseRequiredCompileTimeCondition(ref reader);
                }
            }
            else
            {
                // A reserved word is no attribute Name, and the construct it would start is not read: `#match` or `#for` is one
                // problem at the word, and what follows it on the line is parsed in place. An indented body after a word that ends
                // its line would be that construct's, so it is skipped with it.
                reader.Expect(SyntaxForm.AttributeName);
                reader.Advance();
                if (reader.CurrentTokenKind == TokenKind.Separator && reader.TrySkipSeparatorsTo(TokenKind.StartBlock))
                {
                    reader.SkipCurrentBlock();
                }
            }

            return previous;
        }

        if (!wellFormed)
        {
            reader.Expect(SyntaxForm.AttributeName);
        }

        var operand = ParsePrimaryExpression(ref reader);
        if (reader.CurrentTokenKind is TokenKind.Dot or TokenKind.LessThan or TokenKind.OpenBracket)
        {
            reader.Unexpected(SyntaxForm.AttributeSuffix);
            wellFormed = false;
        }

        while ((!beforeList || reader.CurrentTokenKind != TokenKind.OpenParenthesis || IsListFollowedByList(ref reader)) &&
            TryParsePostfixExpression(ref reader, ref operand))
        {
        }

        // F.6.1: an Attribute is its Name and at most one argument list. Any other suffix is misplaced, as one directly after the Name is, and the
        // attribute attaches to nothing, so a kept attribute's operand is a Name or one call of it, the shape AttributeKoto's Name and Arguments read.
        if (wellFormed && operand is not (IdentifierNameKoto or InvocationKoto { Method: IdentifierNameKoto }))
        {
            reader.Unexpected(SyntaxForm.AttributeSuffix, operand.Span);
            wellFormed = false;
        }

        if (!wellFormed)
        {
            // A malformed attribute attaches to nothing: its syntax Error explains it, and the declaration it precedes is checked on its own.
            return previous;
        }

        var attributeKoto = new AttributeKoto(
            ref reader,
            SourceSpan.FromBounds(attributeToken.Span.Start, Math.Max(attributeToken.Span.End, operand.Span.End)),
            operand);
        attributeKoto.SetAttributeChain(previous);
        reader.CodeContext.Documentation?.Suppress(attributeKoto.Span);
        return attributeKoto;
    }

    // Whether the parenthesized list at the current token is directly followed by another one. Every list is closed: the
    // tokenizer supplies a missing closer.
    private static bool IsListFollowedByList(ref TokenReader reader)
    {
        var depth = 0;
        for (var offset = 0; ; offset++)
        {
            switch (reader.PeekKind(offset))
            {
                case TokenKind.OpenParenthesis:
                    depth++;
                    break;
                case TokenKind.CloseParenthesis:
                    if (--depth == 0)
                    {
                        return reader.PeekKind(offset + 1) == TokenKind.OpenParenthesis;
                    }

                    break;
                case TokenKind.Invalid:
                    return false;
            }
        }
    }
}
