// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // SPEC 10.2.2, 10.7: no ordering is defined between an erasure and a direct match at one argument.
    private const string ErasureAmbiguityNote = "At one argument, one candidate erases the argument to a common Function Type and another takes it directly; these adaptations are incomparable (SPEC 10.2.2, 10.7)";

    private const string UpdateOperandNote = "The prefix operation is the operand of the update; to apply it to the old value, group the update, as in `not (x@exchange(v))` (SPEC F.9.2)";
    private const string SharedObjectAuthorityNote = "rc and arc provide shared payload access only; even a strong count of one does not grant objuniq or uniq/Self authority";

    private readonly List<ProblemFact> acquisitionFacts = []; // FailAcquisition's facts, a kept scratch (AcquisitionFacts).

    private FailedSignaturePartVisitor? failedSignaturePartVisitor;

    // The expression being bound without its expected Type because the syntax that supplies it failed.
    private (Koto Expression, Koto Cause)? missingExpectation;

    internal static DiagnosticCode OriginRelationCode(OriginRelationFact relation)
        => relation.Refuted ? DiagnosticCode.UnsatisfiedOriginRelation_Kd : DiagnosticCode.UnprovenOriginRelation_Kd;

    /// <summary>Forms the Transfer candidate of a bare Place (SPEC 23.1.3): <c>@move</c> after the Place, or <c>(*p)@move</c> around a dereference.</summary>
    /// <param name="store">The store the record goes to (Compilation.StoreOf), which locates the edits.</param>
    /// <param name="node">The reporting node, in the Place's document.</param>
    /// <param name="place">The Place.</param>
    /// <param name="judgment">The Take judgment; never refuted.</param>
    /// <returns>The candidate.</returns>
    internal static DiagnosticRepairFact[] TransferRepair(DiagnosticCollection store, Koto node, Koto place, AcquisitionJudgment judgment)
    {
        var document = node.CodeContext.SourceDocument;
        DiagnosticEditFact[] edits = place is DereferenceKoto
            ? [store.Edit(new(place.Span.Start, 0), "(", document), store.Edit(new(place.Span.End, 0), ")@move", document)]
            : [store.Edit(new(place.Span.End, 0), "@move", document)];
        var verified = judgment == AcquisitionJudgment.Verified ? RepairConditionSet.Take : RepairConditionSet.None;
        var required = RepairConditionSet.UsageLegality | (judgment == AcquisitionJudgment.Required ? RepairConditionSet.Take : RepairConditionSet.None);
        return [new(RepairKind.Transfer, [place.ToString(), TransferDestination(place)], edits, verified, required)];
    }

    // The destination a Place is acquired for, as the Transfer title names it.
    internal static string TransferDestination(Koto place)
        => Destination(place) switch
        {
            InvocationKoto { Method: { } method } when ReferenceEquals(KotoHelper.UnwrapParentheses(method), KotoHelper.UnwrapParentheses(place)) => "its call",
            InvocationKoto { Method: { } method } => method is MemberAccessKoto member ? member.Right.ToString() : method.ToString(), // A pinned call names none.
            VariableKoto variable => $"the binding {variable.NameKoto.IdentifierName}",
            ReturnKoto => "the result",
            ArrayLiteralKoto or TupleLiteralKoto or DictionaryLiteralKoto => "the element",
            _ => "its destination",
        };

    // SPEC 15.6.1, 23.1: the Reason facts and related locations of an Origin relation record, shared by every phase that reports
    // one (Binding's ReportOriginRelation, A5's through the publication's Relation row); `source` is `fit` for a fit, `declared` for a
    // relation clause and `wellFormed` for a Type occurrence. `Spans` are the related syntax without a node of its own: a shorter end
    // that is an anonymous function's call result is related at its header, from `func` through the parameter list (DIAGNOSTICS).
    internal (object[] Evidence, (string Role, Koto At, string? Label)[]? Related, (string Role, Koto In, SourceSpan Span, string? Label)[]? Spans) OriginRelationFacts(OriginRelationFact relation, string source)
    {
        // SPEC 15.6.5: a local initialized by a Borrow shows that Borrow, which is also the related location. An input's well-formedness
        // fails over an Origin that another input of the call supplied, so its Borrow is found in that call.
        var borrow = this.BorrowSource(relation.At, relation.Supplier) ??
            (relation.WellFormed && EnclosingCall(relation.At) is { } call ? this.BorrowSource(call, relation.Supplier) : null);
        // A clause of a declaration in a Type names its Type's own slots as written there, without `self.`; a Type's clause substituted at
        // a use in a body names the substituted Origins as that body does.
        var typeLevel = relation.Clause is not null && !relation.Substituted && TypeLevelClause(relation.At);
        var longer = OriginDisplay(relation.Longer, borrow, typeLevel, relation.LongerNode);
        // SPEC 15.6.1, 23.1: a shorter end that an equality fixed to another argument's Borrow shows that Borrow too.
        var shorterBorrow = relation.FixedBy is { } fixedBy && relation.Shorter.Kind is OriginKind.Projection or OriginKind.Anchor ? this.BorrowSource(fixedBy, relation.Shorter) : null;
        var shorter = OriginDisplay(relation.Shorter, shorterBorrow, typeLevel, relation.ShorterNode);
        var operation = relation.Equality ? "==" : "outlives";
        // SPEC 23.1: a borrow or omitted end is also related at its syntax.
        var longerAt = longer.Kind == "borrow" ? borrow ?? SubjectOf(relation.Longer) ?? relation.At : longer.Kind == "omitted" ? OmittedAt(relation.Longer, relation.LongerNode)
            : longer.Kind == "closure" && RoleOf(relation.Longer) == ProjectionRole.ClosureValue ? relation.Longer.Binder : null; // ρ's literal.
        var shorterAt = shorter.Kind == "omitted" ? OmittedAt(relation.Shorter, relation.ShorterNode) : shorter.Kind == "borrow" ? shorterBorrow ?? SubjectOf(relation.Shorter) : null;
        (string Role, Koto At, string? Label)[]? related = longerAt is not null && shorterAt is not null ? [("origin", longerAt, null), ("origin", shorterAt, null)]
            : longerAt is not null ? [("origin", longerAt, null)]
            : shorterAt is not null ? [("origin", shorterAt, null)]
            : null;
        if (relation.Clause is { } clause)
        {
            // SPEC 23.1: a declared relation relates its clause with the role `relation`.
            related = related is null ? [("relation", clause, null)] : [.. related, ("relation", clause, null)];
        }

        if (relation.FixedBy is { } input)
        {
            // SPEC 15.6.1: the input whose equality made a call's fresh Origin equal to a fixed one is related with the role `relation`.
            related = related is null ? [("relation", input, null)] : [.. related, ("relation", input, null)];
        }

        (string Role, Koto In, SourceSpan Span, string? Label)[]? spans = FixedByResult(relation.Shorter) && relation.Shorter.Binder is FunctionKoto closure
            ? [("origin", closure, SourceSpan.FromBounds(closure.Span.Start, Math.Max(closure.Span.Start, closure.HeaderEnd)), null)] : null;
        if (source != "fit")
        {
            // SPEC 23.1: only a fit names its destination Type; a declared relation relates its clause instead, and well-formedness
            // its Type occurrence, which is the primary location.
            return ([operation, longer, shorter, source], related, spans);
        }

        // The destination shows only the Origin at the failed position, also below another borrow layer; a borrow, omitted or closure end
        // is never written as an Origin expression.
        var end = Braced(relation.Shorter, shorterBorrow, typeLevel, relation.ShorterNode);
        var destination = relation.Destination is not { } type ? "{" + end + "}" : DiagnosticTypeName(type, shorter.Kind == "expression" ? relation.Shorter : null, end);
        return ([operation, longer, shorter, source, destination], related, spans);
    }

    private static Koto? Destination(Koto place)
    {
        var parent = place.Parent;
        while (parent is ParenthesizedKoto)
        {
            parent = parent.Parent;
        }

        return parent;
    }

    // The call whose argument or receiver `at` is.
    private static InvocationKoto? EnclosingCall(Koto at)
    {
        for (var node = at.Parent; node is not null and not (FunctionKoto or CodeBlockKoto); node = node.Parent)
        {
            if (node is InvocationKoto call)
            {
                return call;
            }
        }

        return null;
    }

    // Whether a clause's record is at a declaration in a Type, whose premises decide it, rather than in a function or accessor.
    private static bool TypeLevelClause(Koto clause)
    {
        for (var node = clause.Parent; node is not null and not DeclarationContainerKoto; node = node.Parent)
        {
            if (node is FunctionKoto or PropertyAccessorKoto)
            {
                return false;
            }
        }

        return true;
    }

    // SPEC 23.1, DIAGNOSTICS "Origin relations": the one node that shows an unnamed Origin, at which a record relates it: its Type occurrence;
    // the Subject whose Place it is of (SubjectOf); the name of the local whose region it is (IsRegionOwner); or, for an Open stand-in, the
    // node its fact names (`node`, StandInNode), else its Binder. Null for an Origin that has
    // a name.
    private static Koto? OmittedAt(BoundOrigin origin, Koto? node)
        => origin.Occurrence ?? OmittedInput(origin) ?? (origin is { Kind: OriginKind.Inference, Binder: { } binder }
            ? SubjectOf(origin) ?? binder switch
            {
                VariableKoto local => local.NameKoto,
                SyntaxFormKoto { Akind: KotoKind.BindingPattern } pattern => pattern.Operands[0], // Its own span holds the `let` too.
                _ => IsRegionOwner(binder) ? binder : node ?? binder,
            }
            : null);

    // SPEC 23.1: the input Type occurrence of a Function Type whose outer Origin is this per-call Origin; it has no name.
    private static Koto? OmittedInput(BoundOrigin origin)
        => origin is { Kind: OriginKind.Input, Occurrence: null, Binder: FunctionTypeKoto binder } && origin.InputIndex >= 0 && origin.InputIndex < InputCount(binder)
            ? WrittenInput(binder, origin.InputIndex) : null;

    // The Type of a signature's input as a record shows it: that of the one input of a Function Type without the parentheses of the list.
    private static Koto? WrittenInput(Koto owner, int index)
        => owner is FunctionTypeKoto { Parameters: ParenthesizedTypeKoto { Type: var only } } ? only : InputType(owner, index);

    private static bool SharedObjectAuthorityMismatch(BoundType actual, BoundType expected)
        => actual.HandleMode is { ExclusivePayload: false } &&
            expected is { Kind: BoundTypeKind.Semantics, Semantics: SemanticsKind.Uniq or SemanticsKind.ObjUniq, Components.Count: 1 } &&
            ReferenceEquals(actual.Components[0], expected.Components[0]);

    private static bool DifferentRangeShapes(BoundType actual, BoundType expected)
    {
        while (actual.SafeReferent is { } referent)
        {
            actual = referent;
        }

        while (expected.SafeReferent is { } referent)
        {
            expected = referent;
        }

        return actual.Symbol?.LibraryDeclaration is KimiDeclarationId.Range or KimiDeclarationId.ClosedRange or KimiDeclarationId.ResolvedRange &&
            expected.Symbol?.LibraryDeclaration is KimiDeclarationId.Range or KimiDeclarationId.ClosedRange or KimiDeclarationId.ResolvedRange && actual.Symbol != expected.Symbol;
    }

    // The words of a contract's failed member, from the nearest comparison and outermost first ("the 1st parameter's 1st parameter's
    // well-formedness"); an implementation's own input is named by its parameter at `node`, the implementation.
    private static string MemberText(Koto node, in ContractMember member)
    {
        var text = string.Empty;
        for (var depth = member.Depth - 1; depth >= 0; depth--)
        {
            var step = (byte)(member.Path >> (8 * depth));
            text += (text.Length == 0 ? "the " : "'s ") + (step == ComparisonFailure.ResultStep ? "result" : $"{Ordinal(step)} parameter");
        }

        return member.Kind switch
        {
            ComparisonFailureKind.Position => member.Part < 0 ? "the result" : $"the input '{((FunctionKoto)node).Parameters[member.Part].ExternalName}'",
            ComparisonFailureKind.Clause => member.Clause is { } clause ? $"the clause '{clause}'" : "the Origin clause",
            ComparisonFailureKind.ResultPremise => "the result's well-formedness",
            ComparisonFailureKind.WhereType => "the well-formedness of a Type its where clause names",
            ComparisonFailureKind.Loans => "what a call passes on",
            ComparisonFailureKind.WellFormedness => (text.Length == 0 ? "the " : text + "'s ") + (member.Part < 0 ? "result" : $"{Ordinal(member.Part + 1)} parameter") + "'s well-formedness",
            _ => text,
        };
    }

    // SPEC 23.1: an Origin display within a sentence.
    private static string Phrase(DiagnosticOrigin origin) => origin.Kind switch
    {
        "borrow" => "the borrow " + origin.Text,
        "omitted" => "the omitted Origin of " + origin.Text,
        "closure" => "the closure's " + origin.Text,
        _ => origin.Text,
    };

    // SPEC 8.6.3, 9.1, 23.1.2: a requirement as its conformance's record names it: its full name and a function's Type parameters and input Types,
    // since several requirements fail at one clause, overloads and those of two Contracts of one Name among them.
    private static string RequirementText(Koto requirement)
        => FullName(requirement) + (requirement is not FunctionKoto function ? null
            : (function.GenericArguments.Count == 0 ? null : "<" + string.Join(", ", function.GenericArguments.Select(static x => x is GenericParameterKoto slot ? slot.DisplayName : x.ToString())) + ">") +
                "(" + string.Join(", ", function.Parameters.Select(static x => HirTables.TypeOf(x.Type) is { } type ? DiagnosticTypeName(type) : x.InternalName)) + ")");

    // SPEC 15.6.1, 23.1: an Origin relation record at the value that supplies the longer end, with both ends as Origin
    // displays, the relation's source and the destination Type, in which only the Origin at the failed position is shown; a
    // borrow end is related at its syntax; the SPEC 15.4.3 elision Note follows an omitted result Origin.
    // SPEC 15.6.1, 23.1: the Reason names the comparison, the member, the relation and its two ends, rigid symbols of the comparison
    // displayed as the required contract writes them; an omitted end is related at the node that shows it (OmittedAt).
    private static void ReportOriginContract(Koto node, DiagnosticCollection? store, in BindingProblem problem, OriginContractFact contract)
    {
        var member = MemberText(node, contract.Member);
        if (contract.Required is { } original)
        {
            var relation = contract.Equality ? "==" : "outlives";
            node.ReportIn(
                store,
                problem.Requirement,
                problem.Code,
                evidence: ["implementation", member, relation, OriginDisplay(contract.Longer, null, node: contract.LongerNode), OriginDisplay(contract.Shorter, null, node: contract.ShorterNode)],
                related: [("requirement", original, "the original implementation contract")],
                at: contract.At,
                condition: problem.Condition);
            return;
        }

        // An erased closure's environment binding lies within its call receiver, which no Origin expression names (SPEC 15.8.2).
        var longer = ReceiverAtom(contract.Longer) ? new DiagnosticOrigin("closure", "call receiver") : OriginDisplay(contract.Longer, null, node: contract.LongerNode);
        var shorter = OriginDisplay(contract.Shorter, null, node: contract.ShorterNode);
        var longerAt = longer.Kind == "omitted" ? OmittedAt(contract.Longer, contract.LongerNode) : null;
        var shorterAt = shorter.Kind == "omitted" ? OmittedAt(contract.Shorter, contract.ShorterNode) : null;
        (string Role, Koto At, string? Label)[]? related = longerAt is not null && shorterAt is not null ? [("origin", longerAt, null), ("origin", shorterAt, null)]
            : longerAt is not null ? [("origin", longerAt, null)]
            : shorterAt is not null ? [("origin", shorterAt, null)]
            : null;
        if (longer.Kind == "closure" && contract.Longer.Binder is FunctionKoto closure)
        {
            // SPEC 7.7.4, 23.1: a common Function value cannot return a borrow of its hidden environment receiver; the closure end
            // is related at the anonymous function's header.
            var header = SourceSpan.FromBounds(closure.Span.Start, Math.Max(closure.Span.Start, closure.HeaderEnd));
            const string Note = "A common Function value cannot return a borrow of its hidden environment receiver (SPEC 7.7.4)";
            node.ReportIn(
                store,
                problem.Requirement,
                problem.Code,
                note: Note,
                evidence: ["conversion", member, contract.Equality ? "==" : "outlives", longer, shorter],
                related: related,
                relatedSpans: [("origin", closure, header, null)],
                at: contract.At,
                condition: problem.Condition);
            return;
        }

        node.ReportIn(
            store,
            problem.Requirement,
            problem.Code,
            evidence: ["conversion", member, contract.Equality ? "==" : "outlives", longer, shorter],
            related: related,
            at: contract.At,
            condition: problem.Condition);
    }

    // The capture entry that names an environment binding, when the closure has a capture list (CaptureEntryIndex).
    private static CaptureKoto? CaptureEntryOf(FunctionKoto closure, string name)
        => CaptureEntryIndex(closure, name) is { } entry ? closure.Captures![entry] : null;

    // The index of the written entry that names an environment binding; null when the closure has no such entry or no capture list.
    private static int? CaptureEntryIndex(FunctionKoto closure, string name)
    {
        if (closure.Captures is { } captures)
        {
            for (var i = 0; i < captures.Length; i++)
            {
                if (captures[i].Name == name)
                {
                    return i;
                }
            }
        }

        return null;
    }

    // SPEC 7.2.3: the preceding argument of the function whose later default holds a closure that its environment binding takes,
    // if any. The plan is read even when the closure's own conversion failed.
    private static BindingSymbol? PreparedCapture(FunctionKoto closure, string name)
    {
        if (HirTables.ClosureStorage(closure) is { } bound)
        {
            for (var i = 0; i < bound.Captures.Count; i++)
            {
                var capture = bound.Captures[i];
                if (capture.Environment.Name == name && capture.Source is { } source && InLaterDefault(closure, source))
                {
                    return source;
                }
            }
        }

        return null;
    }

    private static bool IsInvalid(Koto node) => HirTables.State(node) == BindingState.Invalid;

    // SPEC 23.1.2: whether a position's expected Type is missing because the written syntax that supplies it failed, so a check that needs
    // it rests on that failure: BindExpected's operand and a try's failure return (Binding.Try) alike.
    private static bool RestsOnSupplier(BoundType? expected, [NotNullWhen(true)] Koto? supplier)
        => expected is null && supplier is not null && HirTables.State(supplier) != BindingState.Resolved;

    // SPEC 9.7.1: a Type or container named with the wrong number of its own Type arguments, or without the Type arguments of the generic
    // container that declares it: that declaration (Related) and its declared and written counts (Count, in that order), then the
    // declaration as the count's input (Cause) where it is a recovery, such as one SyntaxNesting emptied (SPEC 23.1.2): the count reads
    // only its written parameter list, so the declaration's other failures leave it independent.
    private BoundType? RecordArity(Koto node, BindingSymbol declaration, int declared, int written)
    {
        var read = declaration.Declaration;
        var subject = SourceRef.Of(node);
        ProblemFact related = new(ProblemFactKind.Related, this.FactSite(read), 0);
        ProblemFact counted = new(ProblemFactKind.Count, subject, declared);
        ProblemFact found = new(ProblemFactKind.Count, subject, written);
        return IsRecovery(read, out _) && this.FailedInput(read) is { } input
            ? this.Record(node, BindingRequirement.InvalidTypeFormation, [related, counted, found, input])
            : this.Record(node, BindingRequirement.InvalidTypeFormation, [related, counted, found]);
    }

    private void ReportArity(Koto node, DiagnosticCollection? store, int problem, in BindingProblem record)
    {
        var facts = this.report.Facts(problem);
        node.ReportIn(store, record.Requirement, record.Code, evidence: [(int)facts[1].Value, (int)facts[2].Value], related: [("declaration", this.compilation.SyntaxOf(facts[0].Site), null)]);
    }

    // An Origin relation record of `node` under the problem's code, requirement and condition, into Core's store decision for the node.
    private void ReportOriginRelation(Koto node, DiagnosticCollection? store, in BindingProblem problem, OriginRelationFact relation, string? note)
    {
        var (evidence, related, spans) = this.OriginRelationFacts(relation, relation.Clause is not null ? "declared" : relation.WellFormed ? "wellFormed" : "fit");
        // A closure end's record at a block body is at the Borrow that supplied it.
        var at = spans is not null && relation.At is CodeBlockKoto ? this.BorrowSource(relation.At, relation.Supplier) ?? relation.At : relation.At;
        node.ReportIn(store, problem.Requirement, problem.Code, note: note, evidence: evidence, related: related, relatedSpans: spans, at: at, condition: problem.Condition);
    }

    /// <summary>Binds an expression against the Type that a written syntax supplies; when that syntax failed, a check that
    /// needs the expected Type names it as the prerequisite (SPEC 23.1.2).</summary>
    /// <remarks>Where the caller has no expected Type because the written one is at its limit (<see cref="ParameterOf"/>), that Type stands
    /// at the position and only the value cannot be judged: the value has no Type and rests on the limit (SPEC 8.3.3 Limits).</remarks>
    private BoundType? BindExpected(Koto node, BindingScope scope, BoundType? expected, Koto? supplier)
    {
        var limit = expected is null && supplier is not null && HirTables.TypeOf(supplier) is { } written ? this.RestedFit(node, written, default) : null;
        if (limit is null && !RestsOnSupplier(expected, supplier))
        {
            return this.BindNode(node, scope, expected);
        }

        var saved = this.missingExpectation;
        this.missingExpectation = (node, limit ?? supplier!);
        var type = this.BindNode(node, scope);
        this.missingExpectation = saved;
        return type is null || limit is null ? type : this.RestValue(node, limit);
    }

    // An inferred case that is the value of an expression whose expected Type failed rests on that failure.
    private Koto? MissingExpectationCause(Koto reference)
    {
        if (this.missingExpectation is not { } missing)
        {
            return null;
        }

        var value = missing.Expression;
        while (true)
        {
            value = KotoHelper.UnwrapParentheses(value);
            if (value is not CodeBlockKoto { IsExpressionBody: true, Items.Count: 1 } body)
            {
                break;
            }

            value = body.Items[0];
        }

        return ReferenceEquals(value, reference) || (value is InvocationKoto { Method: var method } && ReferenceEquals(method, reference)) ? missing.Cause : null;
    }

    /// <summary>Fails a node whose value does not have the Type its use expects, recording both Types as evidence.</summary>
    /// <param name="node">The node whose check failed.</param>
    /// <param name="at">The smallest syntax that shows the mismatch, such as the value.</param>
    /// <param name="actual">The value's Type, or a literal's form.</param>
    /// <param name="expected">The expected Type.</param>
    /// <param name="failure">The failure of the comparison that decided, or <see cref="ComparisonFailure.Shape"/> for a description.</param>
    /// <returns><see langword="null"/>.</returns>
    /// <remarks>A fit that rests (<see cref="RestedFit"/>) records nothing: the value <paramref name="at"/>, the record's place, is that
    /// record's dependent with the sources it delivers (<see cref="RestValue"/>; a late rest, rule W). The one writer of a value's fit at
    /// its expected Type, the literals' and a Case construction's included.</remarks>
    private BoundType? FailMismatch(Koto node, Koto at, MismatchSide actual, BoundType expected, in ComparisonFailure failure)
        => this.RestedFit(node, expected, failure) is { } rest ? this.RestValue(at, rest) : this.RecordMismatch(node, at, actual, expected, failure);

    // SPEC 13.5.3, 7.7.4: the mismatch of an operand with the Type its `@` target writes, an identity of Types: an explicit adaptation
    // erases no Function Item or Closure, so the record asks no erasure's outcome (RecordMismatch), its own or another use's.
    private BoundType? FailTarget(ConversionKoto conversion, BoundType source, BoundType target, in ComparisonFailure failure)
        => this.RestedFit(conversion, target, failure) is { } rest ? this.RestValue(conversion, rest) : this.RecordTypeMismatch(conversion, conversion, source, target, failure);

    // SPEC 8.3.3 Limits, 23.1.2: where a fit over a rested side lands, read by every route that judges one (FailMismatch, the selected
    // call's part, RestedPart): the value that failed rests on the limit's record, and so does every value it delivers, which MIR's
    // delivery reads; the outer first, so an inner value's rest stops below it. It reads value flow, the operands whose value the node
    // yields: DeliveredOperand's (contextual typing, a form passing its position's Type to its operand), the operand of an @move or
    // @copy, which yields its operand's value but takes no Type from its position (SPEC 12.3.1, 13.5.2; BU-9) and so is not
    // DeliveredOperand's, and a join's result-context sources (OE-416).
    private BoundType? RestValue(Koto value, Koto rest)
    {
        this.CompleteDependent(value, rest);
        if (DeliveredOperand(value) is { } operand)
        {
            this.RestValue(operand, rest);
        }
        else if (value is ConversionKoto conversion && AtWords.KindOf(TargetOperation(ConversionTargetSyntax(conversion))) == AtWordKind.Acquisition)
        {
            this.RestValue(conversion.Left, rest);
        }
        else if (DeliversResult(value) && this.resultContexts.TryGetValue(value, out var context))
        {
            for (var i = 0; i < context.Sources.Count; i++)
            {
                if (DeliveredSource(context, i) is { } source)
                {
                    this.RestValue(source, rest);
                }
            }
        }

        return null;
    }

    // SPEC 8.3.3 Limits, 23.1.2 (R1 at the value; the owner's O-690 (a); R9 per part, OE-414): the one rule of a failed fit over a limited
    // input. In a body, a failed fit whose failing part is a rested side read that side's record, so it rests on it and records nothing:
    // its walk held a rested side and failed nowhere else (`failure` none, RelationWalk.Held; also a value never fitted, whose
    // written Type is at its limit: BindExpected), or the part a description fails at, the expected Type itself, is rested in the body's view
    // (BodyForm). A walk never fails at a rested side (HeldPair holds it), so a part that failed on its own keeps its record. The record is
    // the expected's rest (RestOf). Read by every fit's record writer: FailMismatch, BindExpected and a try's error
    // fit (CheckErrorFit, whose rest is beside the try, as its record would be). A call's own parameter is RestedParameter's.
    private Koto? RestedFit(Koto node, BoundType expected, in ComparisonFailure failure)
    {
        var formed = this.formingBody.IsBody ? this.BodyForm(expected, this.ConstraintScope(node)) : null;
        return formed is not null && (FitProof(false, failure) == ConstraintProof.Unknown || formed.Kind == BoundTypeKind.RestedProjection) ? RestOf(formed) : null;
    }

    // Keep semantic identities even when their short names agree. Format only at publication, never during Binding. A fit whose
    // structural part holds failed only in its Origin part, which is an Origin relation, never a Type mismatch (SPEC 15.6.1).
    // The one record of a failed comparison, by the Kind of the failure its walk found (no reader walks it again): a condition of a
    // whole-contract comparison whose structure holds is one UnprovenOriginContract_Kd at the value (SPEC 10.7, 15.6.1); a plain Origin
    // position is a row of its body that A5 judges (R7-O1: CheckTypeUse formed it, so no record here); a Shape or a structure that
    // differs is a Type mismatch.
    // A failed comparison whose structure holds always gives its fact, so one without a fact is a broken contract (design-r2 §2, D2-N4).
    private BoundType? RecordMismatch(Koto node, Koto at, MismatchSide actual, MismatchSide expected, in ComparisonFailure failure)
    {
        // SPEC 15.2.3, 7.7.4: the Owned condition of a common Function conversion is a Constraint failure, never a Type mismatch; the
        // erasure recorded it at this value (DECISIONS BU-107), so this reader only checks that an outcome exists.
        if (expected.Type is { Kind: BoundTypeKind.Function } owner &&
            actual.Type is { Kind: BoundTypeKind.Closure or BoundTypeKind.FunctionItem } value &&
            this.FailOwnedConversion(value, owner, at, node))
        {
            return null;
        }

        // SPEC 8.2.3, 15.6.1 (F's C2 rulings 307 (2), 315): the record reads the pair its walk compared, as the walk's intake formed it
        // and published it with its facts (comparisonRoot), so identity decides the structure and an Origin difference is the Origin
        // relation's record; a failure whose facts no recording walk published is read as written.
        var (walkedActual, walkedExpected) = this.comparisonFacts is [var first, ..] && first.Same(failure) && this.comparisonRoot is (BoundType a, BoundType e)
            ? (a, e) : (actual.Type, expected.Type);
        if (TyCtxt.StorageMatches(walkedExpected, walkedActual) && failure.Kind != ComparisonFailureKind.Shape)
        {
            return failure.Kind == ComparisonFailureKind.None ? this.Record(node, BindingRequirement.Internal, [])
                : this.RecordComparisonFacts(node, at, walkedActual!, walkedExpected!, failure);
        }

        return this.RecordTypeMismatch(node, at, actual, expected, failure);
    }

    // SPEC 15.6.1, 23.1.2 (design-r2 Amendment 1): every fact of a failed comparison whose structure holds, each an Origin record of the
    // node (RecordOrigin): each Function component's failed condition is one UnprovenOriginContract_Kd at the value (ContractFact); a limit
    // is the located Unsupported_Kd. The plain positions are rows A5 judges (R7-O1), formed by the recording caller's use-site fit
    // (CheckTypeUse, FitsValueAt): a failure that is a plain position, at a node that fit left unfailed, reaches here on a path that
    // bypassed it, a broken contract, the node's Internal failure before any record. The walk's facts are read only when their first is
    // `failure` (another fit may have walked since); otherwise `failure` is the one fact.
    private BoundType? RecordComparisonFacts(Koto node, Koto at, BoundType actual, BoundType expected, in ComparisonFailure failure)
    {
        if (failure.Kind == ComparisonFailureKind.Limit)
        {
            return this.Record(node, BindingRequirement.Unsupported, []);
        }

        if (!failure.IsCondition && this.RecordedFailure(node) == BindingRequirement.None)
        {
            this.Record(node, BindingRequirement.Internal, []); // Before any RecordOrigin, so the node keeps its Internal slot.
        }

        var facts = this.comparisonFacts;
        var count = facts.Count != 0 && facts[0].Same(failure) ? facts.Count : 1;
        for (var i = 0; i < count; i++)
        {
            var fact = i == 0 ? failure : facts[i];
            if (fact.IsCondition)
            {
                this.RecordOrigin(node, new(null, this.ContractFact(at, fact, node)));
            }
        }

        return null;
    }

    /// <summary>Records a write whose target's path denies it (SPEC 3.4, 15.1.5) with the target (`Related` role 0, "target"), beside any
    /// other failure of the write (SPEC 23.1.2: the check reads the target's path, never the value or the route); an unsupported path is
    /// located only.</summary>
    /// <param name="node">The write.</param>
    /// <param name="target">The written target.</param>
    /// <returns><see langword="null"/>.</returns>
    private BoundType? FailWrite(Koto node, Koto target)
        => this.RecordWrite(node, this.AccessFailure(target, out _), target);

    private BoundType? FailObjectAuthority(Koto node, Koto target)
        => this.RecordWrite(node, BindingRequirement.SharedPathAccess, target);

    // The one recorder of a denied write (AccessFailure's code, or the object authority's): the target related; a write the implementation
    // does not support yet is the located limit (SPEC 23.1.1), at the write as before.
    private BoundType? RecordWrite(Koto node, BindingRequirement failure, Koto target)
    {
        if (failure == BindingRequirement.Unsupported)
        {
            return this.Record(node, BindingRequirement.Unsupported, []); // Located at the write, as every limit at it: one record.
        }

        return this.RecordNumbered(node, failure, [new(ProblemFactKind.Related, this.FactSite(target), 0)]);
    }

    // The facts of a bare Place's acquisition record in FailAcquisition's scratch (its one builder, AcquisitionFacts).
    private ReadOnlySpan<ProblemFact> AcquisitionRecord(Koto node, BindingRequirement failure, Koto place, bool @object)
    {
        this.acquisitionFacts.Clear();
        this.AcquisitionFacts(this.acquisitionFacts, node, failure, place, @object);
        return CollectionsMarshal.AsSpan(this.acquisitionFacts);
    }

    // The one recorder of a bare Place that needs its acquisition spelled (TransferRequired or ExclusiveBorrowRequired; SPEC 15.1.5),
    // numbered: the Place as `Related` role 0, "place"; a Reason: bit 0 whether an exclusive borrow is of an object handle, above it a
    // transfer's Take judgment (O-A1); and, for a transfer of a Place whose Type has a pair layer, a second Reason: the mask of the cases
    // its bare acquisition moves in (R7-E4 ruling 6, D1), the judgments the adapter once made at publication, made here at the failure.
    // A Move whose subject is rooted in a preceding argument of a default breaks that rule of its own (SPEC 7.2.3).
    private BoundType? FailAcquisition(Koto node, BindingRequirement failure, Koto place, bool @object = false)
    {
        var requirement = failure == BindingRequirement.TransferRequired && PreparedRoot(node) ? BindingRequirement.DefaultArgumentMove : failure;
        return this.RecordNumbered(node, requirement, this.AcquisitionRecord(node, failure, place, @object));
    }

    // The facts of a bare Place's acquisition record, appended to `facts` (FailAcquisition's scratch, or the selection's when a call's
    // selection records it through RecordSelection's one guard).
    // An implicit exclusive acquisition the lending rule denies (OwnedLending, ExclusiveAcquisitionDenial: AccessFailure's codes) records
    // its written twin's form, RecordWrite's: the Place alone, as role 0, "target" (SPEC 7.3.3); a limit (BU-15's construction receiver,
    // PLAN G762's object pair layer) is located at the Place, as RecordLocated's (SPEC 23.1.1). The denials are SharedPathAccess and
    // InvalidAssignment; any kind but a spelling, a denial or a limit is a broken contract (InternalInvariant_Kd).
    private void AcquisitionFacts(List<ProblemFact> facts, Koto node, BindingRequirement failure, Koto place, bool @object)
    {
        if (failure == BindingRequirement.Unsupported)
        {
            facts.Add(LocatedFact(node, place.Span));
            return;
        }

        var transfer = failure == BindingRequirement.TransferRequired;
        var judgment = transfer ? this.TakeJudgment(place) : AcquisitionJudgment.Verified;
        facts.Add(new(ProblemFactKind.Related, this.FactSite(place), 0));
        if (failure is BindingRequirement.SharedPathAccess or BindingRequirement.InvalidAssignment)
        {
            return;
        }

        if (failure is not (BindingRequirement.TransferRequired or BindingRequirement.ExclusiveBorrowRequired))
        {
            throw new InvalidOperationException($"An acquisition record is a spelling, a lending denial or a limit, not {failure} (InternalInvariant; R7-E4 E4a-3).");
        }

        facts.Add(new(ProblemFactKind.Reason, SourceRef.Of(node), (@object ? 1L : 0L) | ((long)judgment << 1)));
        if (transfer && this.AcquisitionCaseMask(place) is { } cases)
        {
            facts.Add(new(ProblemFactKind.Reason, SourceRef.Of(node), (long)cases));
        }
    }

    // SPEC 3.5, 15.1.5, 23.1.3: the acquisition a bare Place needs spelled, located at the Place with the candidate that writes it, from
    // the record's facts (FailAcquisition): an exclusive borrow is verified exclusively writable (LendsPlace held), a transfer's Take
    // judgment and moving cases were made at the failure.
    private void ReportAcquisition(Koto node, DiagnosticCollection? store, int index, in BindingProblem problem)
    {
        var facts = this.report.Facts(index);
        if (store is null)
        {
            return;
        }

        var (requirement, code) = (problem.Requirement, problem.Code);
        var place = this.compilation.SyntaxOf(facts[0].Site);
        var text = place.ToString();
        if (code == DiagnosticCode.ExclusiveBorrowRequired_Kd)
        {
            var spelling = (facts[1].Value & 1) != 0 ? "@objuniq" : "@uniq";
            var edit = store.Edit(new(place.Span.End, 0), spelling, node.CodeContext.SourceDocument);
            node.ReportIn(store, requirement, code, at: place, evidence: [text], repairs: [new(RepairKind.BorrowExclusively, [text, spelling], [edit], RepairConditionSet.ExclusiveAccess, RepairConditionSet.UsageLegality)], condition: problem.Condition);
            return;
        }

        // SPEC 8.15, 23.1.2 (R6-check H1): a pair-layer Place carries the cases its bare acquisition moves in, as the `case` fact. A
        // default's move of a prepared argument (SPEC 7.2.3) names no target and offers no transfer, since none is valid in a default.
        var judgment = (AcquisitionJudgment)(facts[1].Value >> 1);
        var single = false;
        var found = facts.Length > 2 ? this.CasesFound(place, (ulong)facts[2].Value, out single) : null;
        var prepared = code == DiagnosticCode.DefaultArgumentMove_Kd;
        node.ReportIn(
            store,
            requirement,
            code,
            note: CaseNote(null, found, single),
            at: place,
            evidence: CaseEvidence(code, prepared ? null : text, found),
            related: WithCaseDeclarations(null, this.namedCaseBinders, found),
            repairs: prepared || judgment == AcquisitionJudgment.Refuted ? null : TransferRepair(store, node, place, judgment),
            condition: problem.Condition);
    }

    // Reports a write failure at its target; an assignment names the target. An
    // Exclusive call of a closure (SPEC 7.7.3) borrows the callee exclusively, so the callee is the written target.
    private void ReportWrite(Koto node, DiagnosticCollection? store, Koto target, DiagnosticRequirement requirement, DiagnosticCode code, ushort condition)
    {
        var call = node is InvocationKoto invocation && ReferenceEquals(invocation.Method, target);
        var callee = HirTables.TypeOf(target) is { Kind: BoundTypeKind.Semantics, Components.Count: 1 } reference ? reference.Components[0] : HirTables.TypeOf(target);
        var objectCallee = call && ((HirTables.TypeOf(target) is { Kind: BoundTypeKind.Semantics } layer && IsObjectSemantics(layer.Semantics)) ||
            (KotoHelper.UnwrapParentheses(target) is ConversionKoto payload && HirTables.Conversion(payload) == ConversionBinding.PayloadFollow));
        var plan = ClosureDef.Of(callee);
        var consuming = call && HirTables.TypeOf(target) is { } calleeType && this.TryCallable(calleeType, this.ConstraintScope(node), out _, out var calleeReceiver) && calleeReceiver == SemanticsKind.Owner;
        var callNote = !call ? null : consuming ? objectCallee
            ? "The call is Consuming (SPEC 7.7.3): it may move values out of the callee's environment, and an object payload offers no Take (SPEC 13.5.5)"
            : "The call is Consuming (SPEC 7.7.3): it may move values out of the callee's environment, which a reference cannot supply, since a callable value is no read Type (SPEC 3.5.3, 7.3)"
            : plan is { ExclusiveReborrow: true, ExclusiveUse: { } use }
            ? $"The call is Exclusive (SPEC 7.7.3): it borrows the callee exclusively, because the callee Reborrows the captured exclusive reference {use} exclusively"
            : "The call is Exclusive (SPEC 7.7.3): it borrows the callee exclusively, because a call of the callee may change its environment, or use it or what it reaches with exclusive access";
        if (code != DiagnosticCode.InvalidAssignment_Kd)
        {
            var handle = KotoHelper.UnwrapParentheses(target) is ConversionKoto followed && HirTables.Conversion(followed) == ConversionBinding.PayloadFollow ? HirTables.TypeOf(followed.Left) : HirTables.TypeOf(target);
            var authority = handle?.HandleMode is { ExclusivePayload: false } ? SharedObjectAuthorityNote : null;
            var note = code != DiagnosticCode.SharedPathAccess_Kd ? null : objectCallee ? authority is null ? callNote : $"{callNote}. {authority}" : authority ?? this.SharedIndexNote(target);
            node.ReportIn(store, requirement, code, note: note, at: target, evidence: code == DiagnosticCode.SharedPathAccess_Kd ? [target.ToString()] : null, condition: condition);
            return;
        }

        var root = KotoHelper.UnwrapParentheses(target);
        while (root is MemberAccessKoto or IndexKoto)
        {
            root = KotoHelper.UnwrapParentheses(root is MemberAccessKoto member ? member.Left : ((IndexKoto)root).Left);
        }

        // SPEC F.9.2: a prefix operation before an update is its operand, so the update of the Place alone needs a group.
        var grouped = target is UnaryKoto prefix && this.IsBarePlace(prefix.Operand) && node.Parent is InvocationKoto { Method: TypeSemanticsKoto };
        node.ReportIn(store, requirement, code, note: grouped ? UpdateOperandNote : callNote, at: target, evidence: [target.ToString()], condition: condition);
    }

    // SPEC 4.7.1, 8.9.1: an ambiguous index key's record (RecordKeyAmbiguity), at the index expression, each conformance its selection
    // weighed related by the instance it stands for and the recorded members counted.
    private void ReportKeyAmbiguity(Koto node, DiagnosticCollection? store, int index, in BindingProblem problem)
    {
        var facts = this.report.Facts(index);
        var related = new (string Role, Koto At, string? Label)[facts.Length / 2];
        for (var i = 0; i < related.Length; i++)
        {
            related[i] = ("conformance", this.compilation.SyntaxOf(facts[2 * i].Site), DiagnosticTypeName(this.report.Value(facts[(2 * i) + 1])));
        }

        node.ReportIn(store, problem.Requirement, problem.Code, evidence: [related.Length], related: related, condition: problem.Condition);
    }

    // SPEC 4.7.1, 8.3.3: a user index publishes its element exclusively only through indexUniq. When the receiver's Type
    // lacks it, the shared layer is the element published by index, and the Note names why indexUniq is absent.
    private string? SharedIndexNote(Koto target)
    {
        if (KotoHelper.UnwrapParentheses(target) is not IndexKoto index || this.HasExclusiveIndexer(index) || !this.IsUserIndex(index) ||
            this.Library.UniqIndexable is not { } uniqIndexable)
        {
            return null;
        }

        var core = HirTables.TypeOf(index.Left);
        while (core?.SafeReferent is { } referent)
        {
            core = referent;
        }

        if (core?.Symbol is { Declaration: StructKoto or EnumKoto } owner)
        {
            // The check's fact alone (uniqIndexing): the conformance it selected, whose condition does not hold here; else the declaration's
            // UniqIndexable identities (ConformancesTo: no judgment), with the key's reference that selected none (Key, SPEC 4.7.1).
            var name = DiagnosticTypeName(core);
            var fact = this.uniqIndexing.GetValueOrDefault(index);
            if (fact.Conformance is not null)
            {
                return $"{name} conforms to UniqIndexable only under a condition that does not hold here, so its element is published by index alone, which grants Read only";
            }

            var identities = string.Empty;
            foreach (var identity in new ConformancesTo(this, core, uniqIndexable.Declaration))
            {
                identities = identities.Length == 0 ? DiagnosticTypeName(identity.Contract.Type!) : $"{identities}, {DiagnosticTypeName(identity.Contract.Type!)}";
            }

            return identities.Length == 0 ? $"{name} has no UniqIndexable conformance, so its element is published by index alone, which grants Read only" :
                fact.Key is { } key ? $"{name} conforms to {identities} but not to {DiagnosticTypeName(key)}, so its element is published by index alone, which grants Read only" :
                $"{name} conforms to {identities}, none of which is selected here, so its element is published by index alone, which grants Read only";
        }

        return core is { Kind: BoundTypeKind.Parameter } ? $"{DiagnosticTypeName(core)} is not required to be UniqIndexable here, so its element is published by index alone, which grants Read only" : null;
    }

    // SPEC 11.3: an accessor receiver has the shape of its operation. The report is located at the written receiver Type and
    // relates the Property header; the written Type is a bounded display value, as the message argument of a transfer is.
    private void ReportAccessorReceiverShape(PropertyAccessorKoto accessor, DiagnosticCollection? store, Koto written, DiagnosticRequirement requirement)
    {
        var property = (PropertyKoto)accessor.Parent!;
        var getter = accessor.AccessorKind == PropertyAccessorKind.Get;
        accessor.ReportIn(
            store,
            requirement,
            DiagnosticCode.AccessorReceiverShape_Kd,
            accessor.AccessorText,
            written.ToString(),
            at: written,
            evidence: [getter ? "ref/Self" : "uniq/Self"],
            related: [("property", property.NameKoto, $"{property.NameKoto.IdentifierName} is read through ref/Self and written through uniq/Self")]);
    }

    private void ResetPrerequisites()
    {
        this.invalidations = 0;
        this.caseBinders?.Clear();
        this.report.Clear();
        this.nameSteps.Clear();
        this.erasureOutcomes?.Clear();
        this.ResetParameterShapes();
        this.duplicateOrder.Clear();
        this.derivedUses?.Clear();
        this.restStore.Clear();
        this.derivedIssues.Clear();
        this.runningSite = default;
        this.missingExpectation = null;
    }

    // A lookup that misses a Name the language defines but the implementation does not yet provide meets an implementation
    // limit, not a missing Name (DIAGNOSTICS.md rule 3): a Property requirement whose combined identities or access path are not yet
    // supported. A declaration this implementation does not support is written `#Unsupported` and never missed (UnsupportedUses).
    private BindingRequirement MissingFailure(Koto name, BindingRequirement missing)
        => this.requirementGroups.TryGetValue(name, out var group) && group.PropertyRequirement ? BindingRequirement.Unsupported : missing;

    // The premise rows' reading of a requirement member's miss (RequirementGroup.Read), which the miss's record reads.
    private IdentityClasses? RequirementRead(Koto name)
        => this.requirementGroups.TryGetValue(name, out var group) ? group.Read : null;

    // A Name that no lookup selects, at a Type position (MissingType) or as a value member (MissingName): an inaccessible qualifier
    // explains the miss, a Limited reading of the search's rows (`read`: a requirement's or an associated Type's) is the limit's
    // (ReadIdentityLimit, SPEC 8.3.3), otherwise it is the resolver's miss (FailUnselected, with what the lookup `recorded`).
    private BoundType? FailMissing(Koto name, BindingScope scope, BindingRequirement missing, IdentityClasses? read, Koto? recorded)
        => this.ReportUnavailableQualifier(name, scope, missing) is { } qualifier ? this.CompleteDependent(name, qualifier)
            : this.ReadIdentityLimit(name, scope, read) ? null : this.FailUnselected(name, this.MissingFailure(name, missing), recorded);

    // Called only after both value and Type lookup failed. A tentative Type path must not
    // publish access errors when a valid value path exists in the other namespace.
    // Returns the inaccessible qualifier it failed, which explains the failed lookup; binds the qualifier of a member that is inaccessible,
    // missing, or of a role that the position does not take.
    private Koto? ReportUnavailableQualifier(Koto syntax, BindingScope scope, BindingRequirement missing)
    {
        if (syntax is GenericsKoto or SyntaxFormKoto { Akind: KotoKind.RootName })
        {
            return this.ReportUnavailableQualifier(ContainerPath(syntax), scope, missing);
        }

        if (syntax is not MemberAccessKoto member)
        {
            return null;
        }

        if (this.ReportUnavailableQualifier(member.Left, scope, missing) is { } inner)
        {
            return inner;
        }

        if (this.TypeName(member.Left, scope) is not { } qualifier || !this.scopes.TryGetValue(qualifier.Declaration, out var members) ||
            TypeSpelling(member.Right) is not { } name)
        {
            return null;
        }

        var first = MemberTypes(members, name);
        var accessible = first;
        while (accessible is not null && !this.Accessible(accessible, AccessScope(accessible, member, scope)))
        {
            accessible = accessible.Next;
        }

        // An inaccessible member is still the qualifier's nested declaration (SPEC 9.4), so is an accessible one that the position does not
        // take (a group where a Type stands), and a missing one selects no other role, so a qualifier no form has bound (a projection base is
        // bound by its projection) is bound in its container role, as BindContainerReference binds it for an accessible member, its own
        // failures included (SPEC 9.7.1, 23.1.2; PLAN G250, G481). Only a group or a struct declares nested Containers (SPEC 6.1's table; an
        // enum has none by 6.5.1, a Contract only requirements, associated Types and parents), so no other qualifier has that role; but where a
        // Type is missing, an enum's is formed too, since only a Case of an expression or a Pattern may leave its arguments out (SPEC 9.7).
        if (HirTables.State(member.Left) == BindingState.Unvisited &&
            (qualifier.Declaration is GroupKoto { IsRoot: false } or StructKoto || (qualifier.Declaration is EnumKoto && missing == BindingRequirement.MissingType)))
        {
            HirTables.WriteSymbol(member.Left, qualifier);
            this.BindContainerQualifier(member.Left, qualifier, scope, this.TypeContext(member.Left) with { SuppressOuter = true });
        }

        if (first is null || accessible is not null)
        {
            return null;
        }

        this.RecordAccess(member, first, null); // SPEC 9.4: every candidate is inaccessible; the first the walk met is related.
        return member;
    }

    /// <summary>Rejects an object form, creation, cast or runtime test over a Type that opts out of ObjectPayload (SPEC 8.7.3), relating the
    /// declaration that opts out, its own or an inherited base's (`Related` role 0), whose name the record shows.</summary>
    private BoundType? FailObjectPayload(Koto use, BindingSymbol renounced)
        => this.Record(use, BindingRequirement.NotObjectPayload, [new(ProblemFactKind.Related, this.FactSite(renounced.Declaration), 0)]);

    private void FailConstraint(Koto use, Koto? diagnosticCause = null)
    {
        // SPEC 8.3, 23.1.2: an invalid Constraint, with the failed input its check named (a Cause fact), else the failed part that a conformance
        // clause's requirement holds, else the part the use rests on. Later validators still see an invalid node.
        diagnosticCause ??= (use is IsKoto clause ? this.FailedRequirementPart(clause) : null) ?? this.UnresolvedPart(use);
        this.RecordConstraint(use, BindingRequirement.InvalidConstraint, diagnosticCause is null ? [] : [this.Cause(diagnosticCause)], BindingState.Invalid);
    }

    // A node's InvalidConstraint problem, or -1.
    private int ConstraintProblem(Koto node)
        => this.report.IsEmpty ? -1 : this.report.Find(SourceRef.Written(node), DiagnosticRequirement.Binding(BindingRequirement.InvalidConstraint), 0);

    // The part a node's InvalidConstraint problem names as its cause, or null.
    private Koto? ConstraintCause(Koto node)
    {
        var problem = this.ConstraintProblem(node);
        return problem >= 0 && this.report.Causes(problem) is [var cause, ..] ? this.compilation.SyntaxOf(cause.Site) : null;
    }

    // The adapter's InvalidConstraint row (F's C2 ruling 306), a direct record: a declaration's premise error relates the premises that linked it (SPEC 8.2.3), read
    // from their published Failed state (FailedPremiseClauses), never proved again.
    private void ReportConstraint(Koto node, DiagnosticCollection? store, DiagnosticRequirement requirement, DiagnosticCode code, ushort condition)
        => node.ReportIn(store, requirement, code, condition: condition, related: this.FailedPremiseClauses(node)?.ToArray());

    private Koto? ConformanceDiagnosticCause(Koto owner)
        => owner is StructKoto or EnumKoto && this.RecordedFailure(owner) == BindingRequirement.InvalidConstraint ? this.ConstraintCause(owner) : null;

    private Koto? FindConformanceDiagnosticCause(Koto owner, BoundConstraint fact)
    {
        if (fact.Kind == ConstraintKind.Error && owner is FunctionKoto function)
        {
            // A function's failed Callable clause rests on its signature's failed part (JudgeFacts' resting premise, G2196).
            for (var i = 0; i < function.TypeConstraints.Count; i++)
            {
                if (function.TypeConstraints[i] is IsKoto { Right: { } requirement } clause && ReferenceEquals(HirTables.Constraint(clause), fact) &&
                    this.ConstraintCause(KotoHelper.UnwrapParentheses(requirement)) is { } part)
                {
                    return part;
                }
            }
        }

        // Any other premise that itself holds a failed requirement, a conjunct's included, rests on the part of its clause that failed. A
        // premise that another one contradicts holds none: its record is its own (SPEC 8.2.3), whatever stands beside it.
        return fact.HasError && (this.scopes[owner].Constraints?.ClauseOf(fact) ?? this.PremiseUse(fact, this.scopes[owner])) is IsKoto stated
            ? this.FailedRequirementPart(stated) : null;
    }

    // SPEC 23.1.1, 23.1.2: the unsupported form a failed requirement holds, or rests on by the reads recorded for one of its written parts
    // (a named value's Type, FailedTypeSource). Its limit explains the failure, so neither the requirement nor the declaration it
    // constrains reports a Language error beside it.
    private Koto? UnsupportedPart(Koto requirement)
        => (this.failedSignaturePartVisitor ??= new(this)).Find(requirement, static (binding, node) => binding.UnsupportedRest(node) is not null) is { } part
            ? this.UnsupportedRest(part) : null;

    // The unsupported form a node holds or rests on through failures resting on it.
    private Koto? UnsupportedRest(Koto node) => this.RestHolding(node, static (binding, x) => binding.RecordedFailure(x) == BindingRequirement.Unsupported);

    // SPEC 8.6.3, 23.1: an implementation whose comparison with its requirement fails in an Origin condition: the member and both ends, as a contract's record shows them, and the requirement.
    private void ReportUnmetCondition(Koto node, DiagnosticCollection? store, int index, in BindingProblem problem, OriginContractFact contract)
    {
        var requirement = this.compilation.SyntaxOf(this.report.Facts(index)[0].Site);
        var (longer, shorter) = (OriginDisplay(contract.Longer, null, node: contract.LongerNode), OriginDisplay(contract.Shorter, null, node: contract.ShorterNode));
        node.ReportIn(
            store,
            problem.Requirement,
            problem.Code,
            evidence: [$"{MemberText(node, contract.Member)} requires {Phrase(longer)} {(contract.Equality ? "==" : "outlives")} {Phrase(shorter)}, which {HirTables.Symbol(requirement)!.Name} does not state", RequirementText(requirement)],
            related: [("requirement", requirement, null)],
            condition: problem.Condition);
    }

    // SPEC 23.1.2: the first part of a Callable requirement's signature that failed, whose record explains the requirement.
    private Koto? FailedSignaturePart(Koto requirement)
        => KotoHelper.UnwrapParentheses(requirement) is GenericsKoto { TypeArguments.Count: > 0 } generic ? this.ReportedPart(generic.TypeArguments[^1]) : null;

    // SPEC 8.10, 23.1.2: a call through F whose only Callable clause failed for a part of its signature rests on that clause.
    private Koto? FailedCallableClause(BoundType callee, BindingScope scope)
    {
        var owner = callee.Kind == BoundTypeKind.Semantics && callee.Components.Count == 1 ? callee.Components[0] : callee;
        if (owner.Kind != BoundTypeKind.Parameter)
        {
            return null;
        }

        for (var current = scope; current is not null; current = current.Parent)
        {
            if (current.Owner is not FunctionKoto function)
            {
                continue;
            }

            for (var i = 0; i < function.TypeConstraints.Count; i++)
            {
                if (function.TypeConstraints[i] is IsKoto { Left: { } subject, Right: { } requirement } clause && HirTables.Constraint(clause)?.Kind == ConstraintKind.Error &&
                    ReferenceEquals(HirTables.TypeOf(subject), owner) && this.ConstraintCause(KotoHelper.UnwrapParentheses(requirement)) is not null)
                {
                    return KotoHelper.UnwrapParentheses(requirement);
                }
            }
        }

        return null;
    }

    // SPEC 23.1.2: the part of a clause's requirement that failed, on which the clause's Error, and its owner's premise error by it, rests.
    private Koto? FailedRequirementPart(IsKoto clause) => HirTables.Constraint(clause) is null ? null : this.ReportedPart(clause.Right);

    // The first written part of a syntax, in source order, whose failure a reported record explains: its own, whatever failed there (a missing
    // or ambiguous Name, a wrong number of Type arguments, an unsupported form), or the one it only rests on (`A.B` on an ambiguous `A`).
    // The one test of a Constraint record's cause.
    private Koto? ReportedPart(Koto syntax)
        => (this.failedSignaturePartVisitor ??= new(this)).Find(syntax, static (binding, node) => binding.FailureReported(node));

    // The first written part of a syntax, in source order, that a test names; the test is static, so a warm Bind allocates nothing.
    private sealed class FailedSignaturePartVisitor(Binding binding) : KotoVisitor
    {
        private Koto? part;
        private Func<Binding, Koto, bool> failed = static (_, node) => IsInvalid(node);

        public override void Visit(Koto node)
        {
            if (this.part is not null)
            {
                return;
            }

            if (this.failed(binding, node))
            {
                this.part = node;
                return;
            }

            node.VisitChildren(this);
        }

        internal Koto? Find(Koto node, Func<Binding, Koto, bool> failed)
        {
            this.failed = failed;
            this.Visit(node);
            var found = this.part;
            this.part = null;
            return found;
        }
    }
}
