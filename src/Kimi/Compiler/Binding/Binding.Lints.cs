// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Owns the HIR lints (ARCH target pipeline P2-P5s; DECISIONS PD31, R5-M31): Binding's checks that never fail a node, one row
// per code in the lint table below, judged once per Final pass by one walk of the pass's modules' evaluated syntax, the pass's last
// step (RunPass; the library pass's records refuse its freeze); and the one guess rule of completion checks (GuessedCompletion).
// Input: the Final pass's bound tree and facts: Types and adaptations, call plans, Copy proofs, InfersUnit, structural
// completion (ResultStructure), FailureCauses and the parser's recoveries.
// Output: the pass's lint records (node, row, completion root), cleared by ResetPass and published by ReportDiagnostics at a
// Final pass as Binding records: requirement Binding with BindingRequirement.None and the row as condition, so a lint never shares
// a check key with Binding's own warnings (condition 0). A row that reads Binding's result at a node Binding failed, or rests
// on syntax a recovery guessed, records nothing when its code is a warning and is derived from those causes when it is an Error.
// GuessedCompletionNodes, the guess rule's nodes for the MIR builder's require rows (DECISIONS R5-M186), whose causes are
// RestingCauses' (Binding.Diagnostics.Prerequisites).
// LintErrorRecords lists the Error records, derived ones included, as a lasting fact whose readers are tests only (DECISIONS R5-M189).
// Invariants: never fails a node; at one node the discard rows keep only the first (SPEC 17.5's priority); a warm rebind
// allocates nothing (duplicates are resolved by sorting at report time, never by a Koto-keyed set).
// Must not re-run inference or a proof to explain a record, or record from a Provisional pass.

using System.Runtime.InteropServices;
using Kimi.Compiler.Lexing;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // The lint table (SPEC 17.5, 14.9.3, 22.10.4, 14.3, 14.5.2, 14.4, 7.1): each row's code, whether the row reads Binding's result at
    // its node (Derived) and which syntax it reads that a recovery may have guessed (Guess). A row's number is its records'
    // condition; rows 1-4 are the discard checks in SPEC 17.5's priority order.
    private static readonly (DiagnosticCode Code, bool Derived, LintGuess Guess)[] LintTable =
    [
        default,
        (DiagnosticCode.DiscardedTail_Kd, Derived: true, LintGuess.Completion),
        (DiagnosticCode.DiscardedResult_Kd, Derived: true, LintGuess.None),
        (DiagnosticCode.UnusedTrySuccess_Kd, Derived: true, LintGuess.None),
        (DiagnosticCode.DiscardedValue_Kd, Derived: true, LintGuess.None),
        (DiagnosticCode.OwningWriteArgument_Kd, Derived: true, LintGuess.None),
        (DiagnosticCode.StaticWhileTrue_Kd, Derived: false, LintGuess.None),
        (DiagnosticCode.UnsafeBlockRequired_Kd, Derived: false, LintGuess.None),
        (DiagnosticCode.UnnecessaryUnsafeBlock_Kd, Derived: true, LintGuess.None),
        (DiagnosticCode.InvalidJumpTarget_Kd, Derived: false, LintGuess.Target),
        (DiagnosticCode.DiscardedTransferTarget_Kd, Derived: false, LintGuess.Target),
        (DiagnosticCode.OverlappingLabel_Kd, Derived: false, LintGuess.Target),
        (DiagnosticCode.FunctionFallthrough_Kd, Derived: false, LintGuess.Completion),
    ];

    private readonly List<(Koto Node, LintRow Row, Koto? Root)> lints = new();
    private LintWalk? lintWalk;

    // Created at the first guess query after a recovery or in an incomplete pass: completion that assumes guessed nodes never
    // complete, the guessed nodes it met and their causes.
    private StructuralCompletion? guessedCompletion;
    private List<Koto>? guessNodes;
    private List<DiagnosticKey>? guessCauses;

    // The rows of the lint table.
    private enum LintRow : byte
    {
        None,
        DiscardedTail,
        DiscardedResult,
        UnusedTrySuccess,
        DiscardedValue,
        OwningWriteArgument,
        StaticWhileTrue,
        UnsafeBlockRequired,
        UnnecessaryUnsafeBlock,
        InvalidJumpTarget,
        DiscardedTransferTarget,
        OverlappingLabel,
        FunctionFallthrough,
    }

    // The syntax a row reads that a recovery may have guessed: a normal completion (GuessedCompletion), or a transfer's or label's
    // target syntax, which only a guessed label or a label recovered over its target makes rest on the recovery.
    private enum LintGuess : byte
    {
        None,
        Completion,
        Target,
    }

    /// <summary>Gets the pass's HIR lint records of Error severity, derived ones included, in walk order before <c>ReportDiagnostics</c>
    /// sorts them; with <c>Issues</c>, Binding's Error records before finalization. Readers: tests only (the test MIR side and R5-M32's
    /// derived-record test); no compiler path reads it, publication reads the lint list itself.</summary>
    internal IEnumerable<(Koto Node, DiagnosticCode Code)> LintErrorRecords
        => this.lints.Where(static x => IsError(x.Row)).Select(static x => (x.Node, LintTable[(int)x.Row].Code));

    /// <summary>Gets the latest lint walk's completion work (StructuralCompletion.Work), which a scaling check reads: each node once per
    /// walk.</summary>
    internal long LintCompletionWork => this.lintWalk?.CompletionWork ?? 0;

    /// <summary>Gets the guess queries' completion work (StructuralCompletion.Work) since the first, which a scaling check reads.</summary>
    internal long GuessCompletionWork => this.guessedCompletion?.Work ?? 0;

    /// <summary>Gets the nodes a completion check rests on when the syntax from a node up to a root completes normally only through
    /// nodes whose completion StructuralCompletion cannot know from what it reads: a body the parser supplied for a missing one
    /// (docs/dev/DIAGNOSTICS.md §4.4), or an evaluated expression Binding did not resolve and gave no Type, its Never evidence. A
    /// form composed from its parts is judged by them whatever Binding's verdict on it, so written syntax reaching the same
    /// completion keeps the check direct. Its work is the
    /// structural walk over the node's evaluation, so a caller asks only where the syntax can complete. The span is Binding's
    /// scratch, valid until the next guess query, so a caller copies it at once.</summary>
    /// <param name="node">The checked syntax.</param>
    /// <param name="root">The syntax whose completion, down to the node, decided the check: the node itself, or a discarded
    /// tail's descent root.</param>
    /// <returns>The nodes in walk order, or empty when the check does not rest on a guess.</returns>
    internal ReadOnlySpan<Koto> GuessedCompletionNodes(Koto node, Koto root)
    {
        // A check rests on no guess when the node's own pass is complete and its syntax recovered nothing: the running pass, or for a
        // frozen library node the library's pass, which is complete and without recoveries. So no walk composes a frozen node
        // (StructuralCompletion's invariant; KimiLibraryShapeTest.TheGuessRuleAnswersNoneAtAFrozenNode).
        if (!node.CodeContext.HasRecoveries && (node.SyntaxOwner is { Frozen: true } || this.Result.IsComplete))
        {
            return default;
        }

        var structural = this.ResultStructure();
        var guessed = this.guessedCompletion ??= new(this, this.RecordGuess, static (ref NodeColumns columns) => ref columns.GuessedCompletions);
        var nodes = this.guessNodes ??= new();
        guessed.Clear();
        nodes.Clear();
        var rests = false;
        for (Koto? part = node; part is not null && !rests; part = part == root ? null : part.Parent)
        {
            rests = structural.CanComplete(part) && !guessed.CanComplete(part);
        }

        return rests ? CollectionsMarshal.AsSpan(nodes) : default;
    }

    /// <summary>Gets the causes a completion check rests on: those of its GuessedCompletionNodes in walk order.</summary>
    /// <param name="node">The checked syntax.</param>
    /// <param name="root">The syntax whose completion, down to the node, decided the check.</param>
    /// <returns>The causes, or null when the check does not rest on a guess.</returns>
    internal DiagnosticKey[]? GuessedCompletion(Koto node, Koto root)
    {
        var nodes = this.GuessedCompletionNodes(node, root);
        if (nodes.IsEmpty)
        {
            return null;
        }

        var causes = this.guessCauses ??= new();
        causes.Clear();
        foreach (var guessed in nodes)
        {
            causes.AddRange(this.RestingCauses(guessed)!); // Never null on the guess rule's domain.
        }

        return [.. causes];
    }

    // An item of a block, a require failure body or a match arm's body.
    private static bool IsBodyItem(Koto node) => node.Parent switch
    {
        CodeBlockKoto => true,
        RequireKoto require => require.ElseBody == node,
        MatchKoto match => KotoHelper.IsSelectionBody(match, node),
        _ => false,
    };

    // What the parser supplied and recorded as a recovery, the empty block of a missing indented body or the Error of an item, of a missing
    // body or a broken clause: its syntax Error; otherwise null, as at an operand's Error or an item's without a recorded recovery.
    private static DiagnosticKey? SuppliedCause(Koto node)
        => node is CodeBlockKoto || (node is ErrorKoto && IsBodyItem(node)) ? node.CodeContext.RecoveryCause(node) : null;

    // An evaluated expression whose Never evidence Binding did not establish: not resolved and without a Type, Invalid or Unresolved
    // alike, neither an Error nor a recovery (DECISIONS R5-M186, amended by G47). A block is composed from its items, which only a
    // supplied one stands for (SuppliedCause); a typed node's Type is its evidence.
    private static bool IsUnresolvedGuess(Koto node)
        => HirTables.State(node) != BindingState.Resolved && HirTables.TypeOf(node) is null && node is ExpressionKoto and not (ErrorKoto or CodeBlockKoto) &&
            node.CodeContext.RecoveryCause(node) is null;

    // A node whose completion the composition cannot read, assumed not to complete: a supplied body or an unresolved expression.
    private static bool IsGuess(Koto node) => SuppliedCause(node) is not null || IsUnresolvedGuess(node);

    // A Type whose value a discard loses: neither Unit nor Never.
    private static bool HasValue(BoundType? type) => type is not null && !ReferenceEquals(type, BoundType.Unit) && !ReferenceEquals(type, BoundType.Never);

    // SPEC 17.5.3: a name of a local or a parameter, whose read has no effect.
    private static bool IsStableName(Koto node)
        => KotoHelper.UnwrapParentheses(node) is IdentifierNameKoto name && HirTables.Symbol(name) is { Kind: BindingSymbolKind.Local or BindingSymbolKind.Parameter };

    // SPEC 17.5.2: an iteration's value comes from its exits, never from a tail it discards.
    private static bool IsIteration(Koto node) => node is LoopKoto or ForKoto or WhileKoto;

    // SPEC 17.3: `try` propagates a Result's error only to a function whose result is a Result of the same error Type.
    private static bool FailureTargetFits(Koto node)
    {
        if (HirTables.TypeOf(node) is not { Kind: BoundTypeKind.Constructed, Components.Count: 2 } result ||
            result.Symbol?.LibraryDeclaration != KimiDeclarationId.Result)
        {
            return false;
        }

        for (var parent = node.Parent; parent is not null; parent = parent.Parent)
        {
            if (parent is FunctionKoto function)
            {
                return HirTables.Symbol(function)?.Type is { Kind: BoundTypeKind.Constructed, Components.Count: 2 } target &&
                    target.Symbol?.LibraryDeclaration == KimiDeclarationId.Result &&
                    (ReferenceEquals(target.Components[1], result.Components[1]) || Equals(target.Components[1], result.Components[1]));
            }

            if (parent is PropertyAccessorKoto or DeferredBlockKoto)
            {
                return false;
            }
        }

        return false;
    }

    // Whether a row's code is an Error.
    private static bool IsError(LintRow row) => DiagnosticEntries.TryGet(LintTable[(int)row].Code, out var entry) && entry.Severity == DiagnosticSeverity.Error;

    // A direct record's message argument, primary location and repairs (SPEC 23.1.3): a discard's, and an unused Unsafe Block's, which
    // is located at its keyword (SPEC 14.3).
    private static (object? Argument, SourceSpan? Span, DiagnosticRepairFact[]? Repairs) LintFacts(Koto node, LintRow row, DiagnosticCollection? store) => row switch
    {
        LintRow.DiscardedResult or LintRow.UnusedTrySuccess => (null, null, DiscardRepairs(node, row, store)),
        LintRow.UnnecessaryUnsafeBlock => (null, new SourceSpan(node.Span.Start, Constants.UnsafeKeyword.Length), RemoveUnsafeRepairs((UnsafeBlockKoto)node, store)),
        // A try's failure return is a `return` (SPEC 17.3).
        LintRow.InvalidJumpTarget or LintRow.DiscardedTransferTarget => ((node as JumpKoto)?.Keyword ?? TokenKind.Return.ToText(), null, null),
        LintRow.OverlappingLabel => (((LabeledKoto)node).Label, null, null),
        _ => default,
    };

    // SPEC 17.5.1, 23.1.3: a discarded Result or try success value that is a direct item of an indented body offers `_ = ` before it
    // and, for a Result whose error Type the enclosing function's failure return target takes (SPEC 17.3), `_ = try ` first; `_ =`
    // puts the expression in Value Context (SPEC 14.2.4) and changes no scope, so no condition is relevant.
    private static DiagnosticRepairFact[]? DiscardRepairs(Koto node, LintRow row, DiagnosticCollection? store)
    {
        if (store is null || node.Parent is not CodeBlockKoto { IsExpressionBody: false })
        {
            return null;
        }

        var start = new SourceSpan(node.Span.Start, 0);
        var discard = new DiagnosticRepairFact(RepairKind.ExplicitDiscard, null, [store.Edit(start, "_ = ", node.CodeContext.SourceDocument)], RepairConditionSet.None);
        return row == LintRow.DiscardedResult && FailureTargetFits(node)
            ? [new(RepairKind.PropagateFailure, null, [store.Edit(start, "_ = try ", node.CodeContext.SourceDocument)], RepairConditionSet.None), discard]
            : [discard];
    }

    // SPEC 14.3, 23.1.3: removing an unused Unsafe Block keeps its statements' meaning only when its Body, an independent scope (SPEC
    // 14.2.1), declares no Name and registers no defer (Structure); a statement of an indented body whose lines allow the edit offers it.
    private static DiagnosticRepairFact[]? RemoveUnsafeRepairs(UnsafeBlockKoto block, DiagnosticCollection? store)
    {
        if (store is null || block.Parent is not CodeBlockKoto { IsExpressionBody: false })
        {
            return null;
        }

        for (var i = 0; !block.Body.IsExpressionBody && i < block.Body.Items.Count; i++)
        {
            if (block.Body.Items[i] is FieldKoto or FunctionKoto or DeferredBlockKoto or DeclarationContainerKoto)
            {
                return null;
            }
        }

        return RemoveUnsafeEdits(block, store) is { } edits ? [new(RepairKind.RemoveUnsafe, null, edits, RepairConditionSet.Structure)] : null;
    }

    // The edits that remove an Unsafe Block statement from an indented body: delete `unsafe => ` before an inline Body on the same
    // line, or delete the unsafe line and one indentation level of every line of an indented Body. No candidate when the unsafe line
    // holds other text, a Body line lacks a full level of space indentation, or a string literal spans lines (its content would change).
    private static DiagnosticEditFact[]? RemoveUnsafeEdits(UnsafeBlockKoto block, DiagnosticCollection store)
    {
        if (block.CodeContext.SourceDocument is not { } document)
        {
            return null;
        }

        var text = document.SourceText.AsSpan();
        var body = block.Body;
        var keywordEnd = block.Span.Start + Constants.UnsafeKeyword.Length;
        var line = document.GetPosition(block.Span.Start).Line;
        var lineStart = document.LineStarts[line];
        if (!text[lineStart..block.Span.Start].IsWhiteSpace())
        {
            return null;
        }

        if (body.IsExpressionBody)
        {
            var bodyStart = body.Span.Start;
            return document.GetPosition(bodyStart).Line == line && text[keywordEnd..bodyStart].Trim().SequenceEqual("=>")
                ? [store.Edit(SourceSpan.FromBounds(block.Span.Start, bodyStart), string.Empty, document)] : null;
        }

        var lineEnd = lineStart + document.GetLineSpan(line).Length;
        var lastLine = document.GetPosition(Math.Max(body.Span.Start, body.Span.End - 1)).Line;
        if (!text[keywordEnd..lineEnd].IsWhiteSpace() || lastLine <= line || line + 1 >= document.LineCount || SpansLines(body, document))
        {
            return null;
        }

        var edits = new List<DiagnosticEditFact>(lastLine - line + 1)
        {
            store.Edit(SourceSpan.FromBounds(lineStart, document.LineStarts[line + 1]), string.Empty, document),
        };
        for (var current = line + 1; current <= lastLine; current++)
        {
            var content = document.GetLineSpan(current);
            if (content.IsWhiteSpace())
            {
                continue;
            }

            if (content.Length < Constants.IndentationSpaces || content[..Constants.IndentationSpaces].ContainsAnyExcept(' '))
            {
                return null;
            }

            edits.Add(store.Edit(new(document.LineStarts[current], Constants.IndentationSpaces), string.Empty, document));
        }

        return edits.ToArray();
    }

    // Whether a string literal inside the node spans lines; dedenting its continuation lines would change its content.
    private static bool SpansLines(Koto node, SourceDocument document)
    {
        var finder = new MultiLineLiteralFinder(document);
        finder.Visit(node);
        return finder.Found;
    }

    // SPEC 14.4: whether an enclosing label of the same function has the label's name and holds the label in its body.
    private static bool Overlaps(LabeledKoto label)
    {
        for (var parent = label.Parent; parent is not (null or FunctionKoto or PropertyAccessorKoto); parent = parent.Parent)
        {
            if (parent is LabeledKoto outer && outer.Label == label.Label && KotoHelper.IsInsideLabeledBody(label, outer))
            {
                return true;
            }
        }

        return false;
    }

    // One node's records in sequence, a discarded tail's innermost root first; the comparison is total, so the order is stable.
    private static int CompareLints((Koto Node, LintRow Row, Koto? Root) x, (Koto Node, LintRow Row, Koto? Root) y)
    {
        var order = x.Node.SyntaxOwner!.Module.CompareTo(y.Node.SyntaxOwner!.Module);
        if (order == 0)
        {
            order = x.Node.SyntaxId.CompareTo(y.Node.SyntaxId);
        }

        if (order == 0)
        {
            order = ((byte)x.Row).CompareTo((byte)y.Row);
        }

        return order != 0 ? order : (y.Root?.SyntaxId ?? 0).CompareTo(x.Root?.SyntaxId ?? 0);
    }

    // SPEC 5, 4.3.4, 5.7, 7.6: whether an operation needs an unsafe context: forming a raw Place (IsRawRoot), pointer
    // arithmetic, noinit, a write that puts a pointer in a Field or a payload or an exclusive borrow of such a Place (WritesOrLendsPointer,
    // LendsPointer), or one of the node's calls whose selected target is an unsafe function (the requirement is checked after selection); null
    // while Binding has not resolved an expression, whose need is then unknown.
    private bool? RequiresUnsafe(Koto node)
    {
        if (HirTables.State(node) != BindingState.Resolved)
        {
            return node is ExpressionKoto or NoInitKoto ? null : false;
        }

        if (node is NoInitKoto || IsRawRoot(node) || this.WritesOrLendsPointer(node) ||
            (node is BinaryKoto { Akind: KotoKind.Plus or KotoKind.Minus or KotoKind.PlusEquals or KotoKind.MinusEquals } arithmetic &&
            HirTables.TypeOf(arithmetic.Left) is { IsPointer: true }))
        {
            return true;
        }

        for (var i = 0; CallPlan.Of(this, node, i) is { } call; i++)
        {
            if (this.LendsPointer(call) ||
                (call.Kind != CalleeKind.Value && call.Target.Declaration is FunctionKoto { Modifier: var modifier } && (modifier & ModifierKind.Unsafe) != 0))
            {
                return true;
            }
        }

        return false;
    }

    // The last step of a Final pass (RunPass): one walk of each module of the running pass, the library pass's included.
    private void WalkLints()
    {
        var walk = this.lintWalk ??= new(this);
        walk.Begin();
        var site = this.OpenBodySite(default); // PLAN G651 U2b R5: the lint walk's after-run site, its marks dropped (lints precede MIR).
        try
        {
            for (var i = 0; i < this.pass.Count; i++)
            {
                walk.Visit(this.pass[i].RootKoto);
            }
        }
        finally
        {
            _ = this.CloseBodySite(site);
        }
    }

    // Publishes the pass's records: of one node's discard rows only the first, and of a row recorded twice the innermost root's.
    private void ReportLints()
    {
        this.lints.Sort(CompareLints);
        var requirement = DiagnosticRequirement.Binding(BindingRequirement.None);
        for (var i = 0; i < this.lints.Count; i++)
        {
            var (node, row, root) = this.lints[i];
            if (i > 0 && this.lints[i - 1].Node == node && (this.lints[i - 1].Row == row || row <= LintRow.DiscardedValue))
            {
                continue;
            }

            var (code, derived, guess) = LintTable[(int)row];
            var causes = derived ? this.FailureCauses(node) : null;
            causes ??= guess switch
            {
                LintGuess.Completion => this.GuessedCompletion(node, root ?? node),
                LintGuess.Target when node is LabeledKoto or JumpKoto { Label: "" } && node.CodeContext.RecoveryCause(node) is { } syntax => [syntax],
                _ => null,
            };
            var store = this.compilation.StoreOf(node); // Core's store decision (PLAN G1083): never the node's own collection.
            if (causes is null)
            {
                var (argument, span, repairs) = LintFacts(node, row, store);
                node.ReportIn(store, requirement, code, argument, condition: (ushort)row, span: span, repairs: repairs);
            }
            else if (IsError(row))
            {
                node.ReportDerivedIn(store, requirement, causes, (ushort)row);
            }
        }
    }

    // The guess walk's predicate: records each guessed node it meets.
    private bool RecordGuess(Koto node)
    {
        var guess = IsGuess(node);
        if (guess)
        {
            this.guessNodes!.Add(node);
        }

        return guess;
    }

    // SPEC 10.2, 14.9.2 step 2: the Type a resolved expression supplies, its one adaptation's, else the one it supplies before its operation
    // is taken (BareType); null while Binding has not resolved it.
    private BoundType? SuppliedType(Koto node)
    {
        if (HirTables.State(node) != BindingState.Resolved)
        {
            return null;
        }

        return this.adaptations.TryGetValue(node, out var adaptation) ? adaptation.Type : this.BareType(node, HirTables.TypeOf(node));
    }

    // The rows judged at one evaluated node: while true (SPEC 14.9.3), an owning write argument (SPEC 17.5, 22.10.4), a transfer's
    // target (SPEC 14.5.2: none, or an unlabeled transfer whose selection or do discards its result; one that leaves a verification's
    // message is that verification's record, BindVerification), a label overlapping an enclosing one (SPEC 14.4) and the discard rows of
    // an expression in Discard Context (SPEC 14.2.4), recorded at the expression inside its parentheses.
    private void LintNode(Koto node)
    {
        if (node is WhileKoto loop && KotoHelper.UnwrapParentheses(loop.Condition) is BoolLiteralKoto { Value: true })
        {
            this.lints.Add((node, LintRow.StaticWhileTrue, null));
        }
        else if (KotoHelper.TransfersControl(node, out var target) && (target is null || DiscardsTransfer(node, target)))
        {
            this.lints.Add((node, target is null ? LintRow.InvalidJumpTarget : LintRow.DiscardedTransferTarget, null));
        }
        else if (node is LabeledKoto label && Overlaps(label))
        {
            this.lints.Add((node, LintRow.OverlappingLabel, null));
        }
        else if (node is InvocationKoto call && CallPlan.Of(this, call) is { Target.LibraryDeclaration: KimiDeclarationId.WriterWrite } write)
        {
            for (var i = 0; i < call.ArgumentNodes.Count; i++)
            {
                if (write.ArgumentToParameter[i] == 1 && call.ArgumentNodes[i] is InterpolatedStringKoto literal)
                {
                    this.lints.Add((literal, LintRow.OwningWriteArgument, null));
                }
            }
        }

        if (node is ExpressionKoto && node.Parent is not ParenthesizedKoto && !IsValueContext(node))
        {
            var value = KotoHelper.UnwrapParentheses(node);
            var row = this.DiscardRow(value);
            if (row != LintRow.None)
            {
                this.lints.Add((value, row, null));
            }
        }
    }

    // SPEC 17.5.1, 17.5.3: a discarded Kimi Result, a try success value that is neither Unit nor Never, or an effect-free value.
    private LintRow DiscardRow(Koto value)
    {
        if (HirTables.State(value) == BindingState.Resolved && HirTables.TypeOf(value) is { Kind: BoundTypeKind.Constructed } type && type.Symbol == this.Library.Result)
        {
            return LintRow.DiscardedResult;
        }

        if (value is TryKoto && HasValue(this.SuppliedType(value)))
        {
            return LintRow.UnusedTrySuccess;
        }

        return this.IsEffectFree(value) ? LintRow.DiscardedValue : LintRow.None;
    }

    // SPEC 17.5.3: a value built only from literals and stable names of a Scalar Type, `!` and built-in comparisons, a runtime Type
    // test of a stable name, Tuples, and Case constructions whose Type is proven Copy, so their destruction is not observable.
    private bool IsEffectFree(Koto node)
    {
        node = KotoHelper.UnwrapParentheses(node);
        if (node is IsKoto { IsRuntimeTest: true } test)
        {
            return HirTables.State(test) == BindingState.Resolved && HirTables.RuntimeTest(test) is not null && IsStableName(test.Left);
        }

        if (node is TupleLiteralKoto tuple)
        {
            return this.AreEffectFree(tuple.Elements);
        }

        if (this.TryGetEnumConstruction(node, out _))
        {
            return HirTables.State(node) == BindingState.Resolved && HirTables.TypeOf(node) is { } type && this.ProveCopy(type, node) == ConstraintProof.Proven &&
                (node is not InvocationKoto call || this.AreEffectFree(call.ArgumentNodes));
        }

        return this.SuppliedType(node) is { IsScalar: true } && node switch
        {
            NumberLiteralKoto or BoolLiteralKoto or CharLiteralKoto => true,
            IdentifierNameKoto => IsStableName(node),
            UnaryKoto { Akind: KotoKind.Not } unary => this.IsEffectFree(unary.Operand),
            BinaryKoto comparison when Parser.IsComparison(comparison.Akind) =>
                this.IsEffectFree(comparison.Left) && this.IsEffectFree(comparison.Right),
            _ => false,
        };
    }

    private bool AreEffectFree(IReadOnlyList<Koto> operands)
    {
        for (var i = 0; i < operands.Count; i++)
        {
            if (!this.IsEffectFree(operands[i]))
            {
                return false;
            }
        }

        return true;
    }

    // SPEC 17.5.2: a do, an Unsafe Block or a selection whose Unit result Binding inferred, rather than a declaration, a construct rule or an expected
    // Type fixing it, records a non-Unit tail it discards, with the root of the descent.
    private void LintTail(Koto node, StructuralCompletion structural)
    {
        if (node is BlockExpressionKoto or IfKoto or MatchKoto && this.InfersUnit(node))
        {
            var root = node is BlockExpressionKoto scoped ? scoped.Body : node;
            this.LintUnitTail(root, root, structural);
        }
    }

    // Descends from the root through grouping, labels and the bodies of if, match, do and unsafe that complete normally.
    private void LintUnitTail(Koto body, Koto root, StructuralCompletion structural)
    {
        if (!structural.CanComplete(body))
        {
            return;
        }

        switch (KotoHelper.UnwrapParentheses(body))
        {
            case CodeBlockKoto block:
                if (block.Items.Count > 0)
                {
                    this.LintUnitTail(block.Items[^1], root, structural);
                }

                break;
            case LabeledKoto label:
                this.LintUnitTail(label.Target, root, structural);
                break;
            case BlockExpressionKoto scoped:
                this.LintUnitTail(scoped.Body, root, structural);
                break;
            case IfKoto conditional:
                for (var i = 0; i < conditional.Branches.Count; i++)
                {
                    this.LintUnitTail(conditional.Branches[i].Body, root, structural);
                }

                if (conditional.ElseBody is { } other)
                {
                    this.LintUnitTail(other, root, structural);
                }

                break;
            case MatchKoto match:
                for (var i = 0; i < match.Arms.Count; i++)
                {
                    this.LintUnitTail(match.Arms[i].Body, root, structural);
                }

                break;
            case var tail when tail is ExpressionKoto and not (UnitLiteralKoto or JumpKoto) && !IsIteration(tail) && HasValue(this.SuppliedType(tail)):
                this.lints.Add((tail, LintRow.DiscardedTail, root));
                break;
        }
    }

    // The walk of one module's evaluated syntax in source order: Types, attributes, Origin clauses and effect items are not
    // evaluated, nor are a function's signature and a for loop's bindings. An excluded test is not linted, nor is a function part
    // (a default, the base initializer or the body) holding a #switch that selected no arm (SPEC 19.3).
    private sealed class LintWalk(Binding binding) : KotoVisitor
    {
        // Binding's structural completion with its Never evidence, cleared once per walk: the descents of discarded tails and the
        // end arrivals compose each node's completion once.
        private readonly StructuralCompletion completion = new(binding, null, static (ref NodeColumns columns) => ref columns.LintCompletions);

        // Whether the function part being walked holds a #switch that selected no arm.
        private bool unselected;

        // The structural completion's work before this walk.
        private long workBefore;

        // SPEC 14.3: whether an operation in the innermost Unsafe Block being walked used its permission, and whether one whose need
        // is unknown, such as an unresolved operation, may have.
        private bool unsafeUsed;
        private bool unsafeUncertain;

        internal long CompletionWork => this.completion.Work - this.workBefore;

        public override void Visit(Koto node)
        {
            switch (node)
            {
                case TypeKoto or AttributeKoto or OriginRelationKoto or EffectBoundKoto or CaptureKoto:
                    return;
                case CompileTimeSwitchKoto:
                    this.unselected = true;
                    return;
                case FunctionKoto function:
                    this.VisitFunction(function);
                    return;
                case PropertyAccessorKoto accessor:
                    this.VisitBody(accessor, accessor.Body);
                    return;
                case UnsafeBlockKoto block:
                    this.VisitUnsafe(block);
                    return;
                case ForKoto loop:
                    this.LintUnsafe(loop);
                    binding.LintNode(loop);
                    this.Visit(loop.Iterable);
                    this.Visit(loop.Body);
                    return;
            }

            this.LintUnsafe(node);
            binding.LintNode(node);
            node.VisitChildren(this);
            binding.LintTail(node, this.completion);
        }

        internal void Begin()
        {
            this.completion.Clear();
            this.workBefore = this.completion.Work;
        }

        // SPEC 5, 7.6, 14.3: an operation that needs an unsafe context outside one records row 7; inside one, it uses the innermost
        // Unsafe Block's permission, which an operation whose need is unknown may also use.
        private void LintUnsafe(Koto node)
        {
            switch (binding.RequiresUnsafe(node))
            {
                case true when !KotoHelper.IsUnsafeContext(node):
                    binding.lints.Add((node, LintRow.UnsafeBlockRequired, null));
                    break;
                case true:
                    this.unsafeUsed = true;
                    break;
                case null:
                    this.unsafeUncertain = true;
                    break;
            }
        }

        // SPEC 14.3: a block whose permission no operation of its Body used, nor may have used, nor a Field's write that stands in it (SPEC
        // 5.7), records row 8; an unknown need also counts for the enclosing block.
        private void VisitUnsafe(UnsafeBlockKoto block)
        {
            var (used, uncertain) = (this.unsafeUsed, this.unsafeUncertain);
            (this.unsafeUsed, this.unsafeUncertain) = (false, false);
            binding.LintNode(block);
            this.Visit(block.Body);
            binding.LintTail(block, this.completion);
            if (!this.unsafeUsed && !this.unsafeUncertain && !binding.WritesOrLendsPointer(block))
            {
                binding.lints.Add((block, LintRow.UnnecessaryUnsafeBlock, null));
            }

            (this.unsafeUsed, this.unsafeUncertain) = (used, uncertain || this.unsafeUncertain);
        }

        private void VisitFunction(FunctionKoto function)
        {
            if (TestDefinition.Marker(function) is not null && !TestDefinition.IsIncluded(binding.compilation, function))
            {
                return;
            }

            for (var i = 0; i < function.Parameters.Count; i++)
            {
                this.VisitPart(function.Parameters[i].DefaultValue);
            }

            this.VisitPart(function.BaseInitializer);
            this.VisitBody(function, (Koto?)function.Body ?? function.ExpressionBody);
        }

        // A body, then its end arrival (SPEC 7.1), unless the body holds a #switch that selected no arm.
        private void VisitBody(Koto owner, Koto? body)
        {
            if (this.VisitPart(body))
            {
                if (owner is FunctionKoto { Body: { } block } && binding.InfersUnit(owner))
                {
                    binding.LintUnitTail(block, block, this.completion);
                }

                binding.EndArrival(owner, this.completion);
            }
        }

        // A function part: its records are dropped when it holds a #switch that selected no arm. Returns whether it was linted.
        private bool VisitPart(Koto? part)
        {
            if (part is null)
            {
                return false;
            }

            var start = binding.lints.Count;
            var outer = this.unselected;
            this.unselected = false;
            this.Visit(part);
            if (this.unselected)
            {
                binding.lints.RemoveRange(start, binding.lints.Count - start);
            }

            var linted = !this.unselected;
            this.unselected = outer;
            return linted;
        }
    }

    // Finds a string literal that spans lines.
    private sealed class MultiLineLiteralFinder(SourceDocument document) : KotoVisitor
    {
        public bool Found { get; private set; }

        public override void Visit(Koto node)
        {
            if (this.Found)
            {
                return;
            }

            if (node is StringLiteralKoto or InterpolatedStringKoto && document.SourceText.AsSpan(node.Span.Start, node.Span.Length).Contains('\n'))
            {
                this.Found = true;
                return;
            }

            base.Visit(node);
        }
    }
}
