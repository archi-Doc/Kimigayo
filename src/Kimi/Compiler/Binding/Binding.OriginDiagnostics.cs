// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Origin failure explanations (SPEC 5.7, 10.6, 15.3.2, 15.4.3, 23.1): the parts of an Origin failure's record beyond the
// typed facts its check records.
// - Responsibility: the records of a per-call slot (ReportPerCallSlot), a per-call Origin (ReportPerCallOrigin), an undeclared
//   storage Origin name (ReportUndeclaredStorageOrigin over Binding.Storage's StorageType, TypeNameSpan), a result that must write its
//   Origin (ReportUnwrittenOrigin), an absent slot (ReportAbsentSlot), a name barred to a named nested function (ReportBarredOrigin) and a
//   Name that a signature declares (ReportHeaderName, with its repair, WithoutHeaderName or IntoHeader), each a ReportProblem row; the omitted-result Note
//   (OmittedResultNote); an Origin relation record's end displays (OriginDisplay, OriginWords, PlaceName, SlotProjection, OriginIncludes), the atom that
//   supplied a row's record's end (RowSupplier) and the Borrow that supplies an end (BorrowSource, LocalBorrow), which the records of
//   Binding.Diagnostics.cs and A5's through the publication's Relation row show and relate.
// - Inputs: the failing node and the facts its check recorded in BindingReport (R7-E4 E4c: Related by role, Instance, Reasons and
//   Expected by position), the result contexts, the bound syntax and its published schemas.
// - Outputs: the records with their Notes, evidence and related locations; the Borrow node.
// - Invariants: a fact is recorded where its check fails; everything else runs only while a failure's record is formed. A record
//   whose facts break its recorder's shape is InternalInvariant_Kd.
// - Prohibitions: no inference, proof or judgment re-run to explain a failure; no failure decided here.

using System.Text;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // DECISIONS R4-M133 (R7-O1 F-H1-3): the supplier of a row's record's longer end `resolved`: of the row's longer end as formed,
    // supplied at the record's site (SuppliedAtUse), the part whose receiver resolution holds `resolved`, a meet's first such operand; or
    // `resolved` itself when no part does (the record's end is another row's, or a reversed `==` row's shorter end).
    internal BoundOrigin RowSupplier(BoundOrigin formed, BoundOrigin resolved, Koto at) => this.SuppliedPart(this.SuppliedAtUse(formed, at, RegionCases.Every), resolved) ?? resolved;

    // The Name of a struct or enum in its first declaration line, the related location of a Type without a header.
    private static SourceSpan TypeNameSpan(DeclarationContainerKoto type)
    {
        if (type.CodeContext.SourceDocument is not { } document || (uint)type.Span.Start >= (uint)document.SourceText.Length)
        {
            return type.Span;
        }

        // The declaration's span may stop at its keyword; its first line holds the Name.
        var text = document.AsSpan()[type.Span.Start..];
        var lineEnd = text.IndexOfAny('\r', '\n');
        text = lineEnd < 0 ? text : text[..lineEnd];
        var keyword = text.IndexOf(type is EnumKoto ? "enum " : "struct ", StringComparison.Ordinal);
        var offset = keyword < 0 ? -1 : text[keyword..].IndexOf(type.Name, StringComparison.Ordinal);
        return offset < 0 ? type.Span : new(type.Span.Start + keyword + offset, type.Name.Length);
    }

    // SPEC 15.3.4: the Name that says an Origin of a signature: its header's, or that of the input whose own Origin it is; null for one that no Name says.
    private static string? NameOf(BoundOrigin origin)
        => origin is { Kind: OriginKind.Parameter, Binder: FunctionKoto or PropertyAccessorKoto, Occurrence: null } ? origin.Name
            : origin is not { Kind: OriginKind.Input, Binder: { } binder } ? null
            : origin.InputIndex < 0 ? (origin.Occurrence as IdentifierNameKoto)?.IdentifierName
            : origin.Occurrence is null && origin.InputIndex < InputCount(binder) && InputName(binder, origin.InputIndex) is { Length: > 0 } name ? name : null;

    // SPEC 15.2.1: the omitted slot `slot` of an input's Type, written directly or under one borrow layer, is the projection
    // `p.slot`, a named function's as an anonymous one's and a Function Type's (SPEC 15.4.2); one of a specialization's Type argument, which no
    // input need show (SPEC 8.13.2), is shown as one of its Type; any other omitted slot has no name.
    private static string? SlotProjection(Koto occurrence, int slot)
    {
        var owner = occurrence.Parent;
        while (owner is not (null or FunctionKoto or FunctionTypeKoto))
        {
            owner = owner.Parent;
        }

        if (owner is null || HirTables.TypeOf(occurrence)?.Symbol?.Schema?.Origins is not { } slots || (uint)slot >= (uint)slots.Count)
        {
            return null;
        }

        for (var i = 0; i < InputCount(owner); i++)
        {
            if (WrittenInput(owner, i) is var type && (ReferenceEquals(type, occurrence) || (type is TypeSemanticsKoto { Type: { } target } && ReferenceEquals(target, occurrence))))
            {
                return InputName(owner, i) is { Length: > 0 } name ? name + "." + slots[slot].Name : null;
            }
        }

        return SpecializedBy(occurrence) is null ? null : HirTables.TypeOf(occurrence)!.Symbol!.Name + "." + slots[slot].Name;
    }

    // SPEC 15.1.6, 23.1: the Subject whose in-place Borrow is a Subject Place's region (AcquireSubject, a match's, a named term's or a
    // loop's; its owner's declaring part), else null; the region is shown by the Subject's text and related at it.
    private static Koto? SubjectOf(BoundOrigin origin)
        => origin is { Kind: OriginKind.Inference, Binder: MatchKoto or ForKoto or SyntaxFormKoto { Akind: KotoKind.NamedTerm } } ? KotoHelper.UnwrapParentheses(DeclaringPart(origin.Binder)!) : null;

    // An Origin that a relation record names: its row; one without a row is a broken contract (PLAN G239).
    private static DiagnosticOrigin OriginDisplay(BoundOrigin origin, Koto? value, bool typeLevel = false, Koto? node = null)
        => OriginWords(origin, value, typeLevel, node) ?? throw new InvalidOperationException($"A record names an Origin of kind {origin.Kind} that no display row shows (InternalInvariant; PLAN G239).");

    // SPEC 23.1: an Origin by its display kind and string, one row per kind of Origin a record names, null for any other (PLAN G239): an
    // Origin expression for static, a parameter or receiver, a slot (a parameter's projection, SlotProjection) or a meet; the source
    // text of a Borrow, or its Place (PlaceName), for a body-local finite Origin; the Type occurrence of an omitted slot, the local of a
    // region and the node of an Open stand-in, the one its fact names where the check failed (`node`: an evidence variable's occurrence;
    // PLAN G2342), else its Binder. A declaration is shown by its Name and any other syntax by its first line (Words): no line break.
    private static DiagnosticOrigin? OriginWords(BoundOrigin origin, Koto? value, bool typeLevel, Koto? node)
    {
        switch (origin.Kind)
        {
            case OriginKind.Static:
                return new("expression", "static");
            case OriginKind.Intersection:
                // A body-local operand shows the Borrow that supplies it, never the text of its binder.
                var parts = new string[origin.Operands.Count];
                for (var i = 0; i < parts.Length; i++)
                {
                    var borrow = value is not null ? KotoHelper.UnwrapParentheses(value) as ConversionKoto : null;
                    var supplied = borrow is not null && HirTables.TypeOf(borrow) is { Origin: { } borrowed } && HirTables.Conversion(borrow) == ConversionBinding.Borrow &&
                        OriginIncludes(borrowed, origin.Operands[i]) ? value : null;
                    parts[i] = OriginDisplay(origin.Operands[i], supplied, typeLevel).Text;
                }

                return new("expression", "(" + string.Join(" and ", parts) + ")");
            case OriginKind.Parameter when origin.Occurrence is GenericParameterKoto declaration:
                return Words("omitted", declaration); // SPEC 8.1.1, 23.1: the outer Origin `o` of a pair binder.
            case OriginKind.Parameter:
                return new("expression", origin.Binder is DeclarationContainerKoto && !typeLevel ? "self." + origin.Name : origin.Name);
            case OriginKind.ConstraintSet when FixedByResult(origin):
                return new("closure", origin.Name); // SPEC 15.8.2: an Origin of a Closure's inferred result.
            case OriginKind.ConstraintSet when origin.Binder is IdentifierNameKoto:
                return new("expression", origin.Name); // SPEC 15.3.4: the name that a conformance clause declares.
            case OriginKind.Inference when origin.Occurrence is null && SubjectOf(origin) is { } subject:
                // SPEC 15.1.6: a Subject Place's region (slot -1) by the Borrow of its Subject; a variable its held Subject forms (FormBindingTypes)
                // as the Subject's omitted Origin.
                return Words(origin.Slot == -1 ? "borrow" : "omitted", subject);
            case OriginKind.Inference when origin is { Occurrence: null, Binder: { } local } && IsRegionOwner(local):
                return new("omitted", LocalName(local)); // A local's region (LocalRegionSlot), as a Closure body names it.
            case OriginKind.Input when NameOf(origin) is { } name:
                return new("expression", name);
            case OriginKind.Input or OriginKind.Inference when OmittedAt(origin, node) is { } occurrence:
                return SlotProjection(occurrence, origin.Kind == OriginKind.Input ? origin.TargetSlot : origin.Slot) is { } projection
                    ? new("expression", projection) : Words("omitted", occurrence);
            case OriginKind.Projection when origin is { Binder: FunctionKoto { IsAnonymous: true }, Slot: ClosureValueSlot } && value is null: // ρ, unless a Borrow supplies it.
                return new("closure", "call receiver");
            case OriginKind.Projection or OriginKind.Anchor:
                // The Borrow that supplies it by its text, explicit or an implicit Borrow's argument; without one, the Place: by its Name, and a
                // temporary by its text. OriginAtom gives every Projection and Anchor its binder.
                return value is not null ? Words("borrow", KotoHelper.UnwrapParentheses(value))
                    : PlaceName(origin) is { } place ? new("borrow", place) : Words("borrow", origin.Binder!);
            default:
                return null;
        }

        // A line that ends with an opening parenthesis, as the unparser writes one around a body, says nothing alone: the next one is joined to it.
        static DiagnosticOrigin Words(string kind, Koto syntax)
        {
            var lines = (syntax is GenericParameterKoto slot ? slot.DisplayName : syntax.ToString()!).ReplaceLineEndings("\n").Split('\n'); // A literal keeps the source's own line ends.
            var (text, next) = (lines[0], 1);
            for (; next < lines.Length && text.EndsWith('('); next++)
            {
                text += lines[next].TrimStart();
            }

            return new(kind, next < lines.Length ? text + DiagnosticText.Elision : text);
        }
    }

    // SPEC 23.1, 15.6.5: the Name of the Place that a Projection's binder declares, by the slot's role (RoleOf): a constructor's or destructor's
    // receiver (and its helper borrow), an input, an environment binding, or a local or a Property; null for a temporary.
    private static string? PlaceName(BoundOrigin origin) => RoleOf(origin) switch
    {
        ProjectionRole.Receiver or ProjectionRole.Helper => "self",
        ProjectionRole.Parameter => InputName(origin.Binder!, origin.Slot),
        ProjectionRole.Environment => HirTables.ClosureStorage((FunctionKoto)origin.Binder!)!.Storage[EnvironmentSlot(origin.Slot)].Source.Name, // EnvironmentSlot is its own inverse.
        _ => ReferenceEquals(DeclaringPart(origin.Binder!), origin.Binder) ? LocalName(origin.Binder!) : null,
    };

    // The Name of a local, a Pattern binding or a for slot. A VariableKoto's is its NameKoto's: its symbol, keyed by the declaration, keeps its
    // first name when an edit replaces the NameKoto (Indexing redeclares only a renamed Pattern binding, and a for slot's name is its own key).
    private static string LocalName(Koto local) => local is VariableKoto declared ? declared.NameKoto.IdentifierName : HirTables.Symbol(local)!.Name;

    // Whether `atom` is `whole` or one of the operands of its meet, at any depth.
    private static bool OriginIncludes(BoundOrigin whole, BoundOrigin atom)
    {
        if (ReferenceEquals(whole, atom))
        {
            return true;
        }

        for (var i = 0; i < whole.Operands.Count; i++)
        {
            if (OriginIncludes(whole.Operands[i], atom))
            {
                return true;
            }
        }

        return false;
    }

    // SPEC 15.3.2: a storage name that no declaration of any role matches is reported once, at the name. The Reason says that own
    // slots are declared only in the header; the header,
    // or the Type name without one, is the related location. `{self}` is explained by the storage rule of SPEC 11.6 instead.
    private static void ReportUndeclaredStorageOrigin(IdentifierNameKoto use, DeclarationContainerKoto type, DiagnosticCollection? store, in BindingProblem problem)
    {
        var (requirement, code, condition, name) = (problem.Requirement, problem.Code, problem.Condition, use.IdentifierName);
        if (name == "self")
        {
            const string SelfNote = "A stored value cannot borrow from the value that stores it: self creates no self-borrowing storage contract (SPEC 11.6)";
            use.ReportIn(store, requirement, code, note: SelfNote, evidence: ["self is not a storage Origin"], condition: condition);
            return;
        }

        var slots = type.OriginNames;
        var note = $"{name} is declared neither in the header of {type.Name} nor as a visible enclosing Origin; a Type declares its own Origin slots only in its header (SPEC 15.3.2)";
        var related = slots is OriginNameList { HeaderSpan.Length: > 0 } written
            ? ("header", (Koto)type, written.HeaderSpan, "the Origin header")
            : ("type", type, TypeNameSpan(type), "the Type, which writes no Origin header");
        use.ReportIn(store, requirement, code, note: note, evidence: [$"{name} is not a declared Origin slot"], condition: condition, relatedSpans: [related]);
    }

    // SPEC 15.3.2: a projection of a slot that its Type does not declare, once per projection at the slot name, relating the
    // Type's header and listing the declared slots, read from the related declaration (BindOrigin's record, role 1). BindOrigin records
    // only at a `value.slot` projection of a Type with a schema, so another node or declaration is a broken contract.
    private static void ReportAbsentSlot(Koto node, DiagnosticCollection? store, in BindingProblem problem, Koto typeDeclaration)
    {
        var (requirement, code) = (problem.Requirement, problem.Code);
        if (node is not MemberAccessKoto { Right: IdentifierNameKoto slot } || HirTables.Symbol(typeDeclaration) is not { Schema: { } schema } symbol)
        {
            node.ReportIn(store, DiagnosticRequirement.Binding(BindingRequirement.Internal), DiagnosticCode.InternalInvariant_Kd, condition: problem.Condition);
            return;
        }

        var declared = string.Empty;
        for (var i = 0; i < schema.Origins.Count; i++)
        {
            declared = declared.Length == 0 ? schema.Origins[i].Name : $"{declared}, {schema.Origins[i].Name}";
        }

        var note = declared.Length == 0 ? $"{symbol.Name} declares no Origin slot" : $"The Origin slots of {symbol.Name} are {declared}";
        (string Role, Koto In, SourceSpan Span, string? Label)[]? related = symbol.Declaration is DeclarationContainerKoto declaration
            ? [declaration.OriginNames is OriginNameList { HeaderSpan.Length: > 0 } written ? ("header", declaration, written.HeaderSpan, "the Origin header") : ("type", declaration, TypeNameSpan(declaration), "the Type, which writes no Origin header")]
            : null;
        node.ReportIn(store, requirement, code, note: note, at: slot, evidence: [$"{symbol.Name} has no Origin slot {slot.IdentifierName}"], condition: problem.Condition, relatedSpans: related);
    }

    // SPEC 15.4.3 rule 2, 23.1.3: a result that omits its Origin where `signature`'s inputs lend several (LendsOneOrigin's record, its facts for each lender), at the
    // omitted layer or Type name. A candidate writes each lent Origin that has a name and, where all have one and none is it already, their meet; a Type of
    // several slots gets none. Each ends this record: what the body gives is a requirement of its own. The Note says what a choice promises, and how an input
    // without a name takes one.
    private static void ReportUnwrittenOrigin(Koto slot, DiagnosticCollection? store, in BindingProblem problem, Koto signature, ReadOnlySpan<ProblemFact> facts)
    {
        if (store is null)
        {
            return;
        }

        var (lenders, related) = (new string[facts.Length], new (string Role, Koto In, SourceSpan Span, string? Label)[facts.Length]);
        var (origins, unnamed, notes) = (new List<string>(), new List<(string Input, Koto Type, string Way)>(), new List<string>());
        var (every, least) = (true, false);
        for (var i = 0; i < facts.Length; i++)
        {
            var input = (int)(facts[i].Value >> 3);
            var (name, type) = (InputName(signature, input), InputType(signature, input)!);
            var start = signature is FunctionKoto function ? function.Parameters[input].InternalNameSpan : name.Length == 0 ? type.Span : ((FunctionTypeKoto)signature).InputNames![input].Span;
            lenders[i] = name.Length == 0 ? $"input {input + 1}" : name;
            related[i] = ("parameter", signature, SourceSpan.FromBounds(start.Start, Math.Max(start.End, type.Span.End)), null);
            least |= (facts[i].Value & 2) != 0;

            // What the input's own braces write, else its Name (SPEC 15.2.1), which a Function Type's may lack (15.3.4); an input `s/T` without braces has none (8.1.1).
            var pair = (facts[i].Value & 4) != 0;
            if ((UseNode(type) is TypeSemanticsKoto { Type: not null, OriginExpression: { } written } ? written.ToString() : pair ? string.Empty : name) is { Length: > 0 } origin)
            {
                origins.Add(origin);
                if (notes.Count == 0 && origin != "static")
                {
                    notes.Add($"{{{origin}}} promises a value that lives as long as {lenders[i]}");
                }
            }
            else
            {
                every = false;
                if (!pair)
                {
                    unnamed.Add((lenders[i], type, $"a Name, as in name: {type},"));
                }
                else if ((facts[i].Value & 1) != 0 && type is TypeSemanticsKoto { SemanticsParameter: { } semantics })
                {
                    unnamed.Add((lenders[i], type, type.ToString().Insert(semantics.Length, "{q}") + " with {origin q} in the header"));
                }
            }
        }

        var meet = every && !least ? $"{{{string.Join(" and ", origins.Where(x => x != "static"))}}}" : null;
        if (meet is not null)
        {
            notes.Add($"{meet} promises the {(facts.Length == 2 ? "shorter of the two" : "shortest of them")}");
        }

        if (unnamed is [var first, ..])
        {
            var several = unnamed.Count > 1;
            notes.Add($"{string.Join(" and ", unnamed.Select(static x => $"{x.Input}: {x.Type}"))} name{(several ? string.Empty : "s")} no Origin; {first.Way} gives {(several ? first.Input : "it")} one");
        }

        DiagnosticRepairFact[]? repairs = null;
        if (BracesAt(slot) is var at and >= 0)
        {
            var document = slot.CodeContext.SourceDocument;
            var exclusive = slot is TypeSemanticsKoto layer && IsExclusive(layer.SemanticsKind); // SPEC 15.2.3: such a layer takes no `static`.
            repairs = [.. origins.Where(x => !exclusive || x != "static").Select(x => $"{{{x}}}").Concat(meet is null ? [] : [meet])
                .Select(x => new DiagnosticRepairFact(RepairKind.InsertToken, [x], [store.Edit(new(at, 0), x, document)], RepairConditionSet.None))];
        }

        var note = notes.Count == 0 ? null : string.Join("; ", notes) + " (SPEC 15.4.3)";
        slot.ReportIn(store, problem.Requirement, problem.Code, note: note, evidence: [$"{string.Join(", ", lenders[..^1])} and {lenders[^1]} can each lend to this result"], condition: problem.Condition, relatedSpans: related, repairs: repairs);
    }

    // SPEC 15.3.1: where the braces of an omitted layer or Type name stand: behind its Semantics word, or behind the segment of its path whose declaration has the
    // one slot; -1 for a Type of several slots, each of which is written by itself (15.4.1).
    private static int BracesAt(Koto slot)
    {
        if (slot is TypeSemanticsKoto { Type: not null, IsTransparentWrapper: false } layer)
        {
            return layer.Span.Start + (layer.SemanticsParameter ?? layer.SemanticsKind.ToText()).Length;
        }

        if (HirTables.Symbol(UseNode(slot))?.Schema?.Origins.Count != 1)
        {
            return -1;
        }

        var name = slot;
        while (ContainerPath(name) is MemberAccessKoto path && HirTables.Symbol(UseNode(name))?.Declaration is DeclarationContainerKoto { OriginNames.Count: 0 })
        {
            name = path.Left;
        }

        return name.Span.End;
    }

    // SPEC 23.1.3, 15.3.4: a Name declared in the braces of an input or a result, moved into the header of its callable (SignatureAround), which may have it already: the
    // Origin and each use of it stay. Where an input's Name or an omission says it too, the header's own record follows, with its repair. None in a Function Type outside
    // every callable's signature, where no header keeps the meaning, and where a comment stands between `origin` and the Name.
    private static DiagnosticRepairFact[]? IntoHeader(DiagnosticCollection store, IdentifierNameKoto name)
    {
        var (place, entries) = ((TypeSemanticsKoto)name.Parent!, ((TypeSemanticsKoto)name.Parent!).OriginEntries!);
        var start = entries.Items[EntryOf(entries, name)].Span.Start;
        if (name.CodeContext.SourceDocument is not { SourceText: var source } document || SignatureAround(place) is not { } signature || source.AsSpan(start, name.Span.Start - start).Contains('/'))
        {
            return null;
        }

        var (from, end, word) = (place.Span.Start, Math.Max(place.Span.End, place.BorrowOriginSpan.End), source.LastIndexOf("origin", name.Span.Start, StringComparison.Ordinal));
        List<DiagnosticEditFact> edits = [store.Edit(SourceSpan.FromBounds(word, name.Span.Start), string.Empty, document)];
        if (HeaderOf(signature) is not { } header)
        {
            if (InputsStart(signature, source) is not (> 0 and var at))
            {
                return null;
            }

            edits.Add(store.Edit(new(at, 0), $"{(char.IsWhiteSpace(source[at - 1]) ? string.Empty : " ")}{{origin {name.IdentifierName}}} ", document));
        }
        else if (HeaderName(header, name.IdentifierName) is null)
        {
            edits.Add(store.Edit(new(header.Items[^1].Span.End, 0), $", origin {name.IdentifierName}", document));
        }

        return [new(RepairKind.ReplaceToken, [source[from..end], source[from..word] + source[name.Span.Start..end]], [.. edits], RepairConditionSet.None)];
    }

    // Where the inputs of a callable without a header begin, or -1 where a comment may stand between them and the first Type.
    private static int InputsStart(Koto signature, string source)
    {
        var first = Enumerable.Range(0, InputCount(signature)).Select(i => InputType(signature, i)).FirstOrDefault(static x => x is not null) ?? ResultType(signature)!;
        var at = source.LastIndexOf('(', first.Span.Start - 1);
        return at < 0 || source.AsSpan(at, first.Span.Start - at).Contains('/') ? -1 : at;
    }

    // SPEC 15.3.4: a name in a named nested function whose candidate is a local's or a Closure's (FindOriginCandidate's record: role 2 or 3), with
    // the declaration it finds related, at its part where the record has a Span fact.
    private void ReportBarredOrigin(Koto use, DiagnosticCollection? store, int index, in BindingProblem problem, ProblemFact found)
    {
        var at = this.compilation.SyntaxOf(found.Site);
        use.ReportIn(
            store,
            problem.Requirement,
            problem.Code,
            evidence: [$"a named nested function names no Origin of a {(found.Value == 2 ? "local" : "Closure")} around it"],
            condition: problem.Condition,
            relatedSpans: [("declaration", at, this.LocatedPart(index) ?? DuplicateSpan(at), null)]);
    }

    // SPEC 15.3.4, 8.13.2: a Name of a callable's Origin header that its signature does not need or may not declare there (HeaderFault), with the one place in
    // the inputs that says the same related. An input of a Function Type may have no Name yet (`input` is empty).
    private void ReportHeaderName(IdentifierNameKoto name, DiagnosticCollection? store, int index, in BindingProblem problem, HeaderFault fault)
    {
        var place = this.FactOf(index, ProblemFactKind.Related) is { } at ? (TypeSemanticsKoto)this.compilation.SyntaxOf(at.Site) : null;
        var input = place is null ? string.Empty : InputName(name.Parent!, (int)this.FactOf(index, ProblemFactKind.Count)!.Value.Value);
        var said = place is null || IsLayer(place) ? input : $"{input}.{place.OriginEntries!.Items[EntryOf(place.OriginEntries, name)].Slot ?? OwnOrigins(place)[0]}";
        var reason = fault switch
        {
            HeaderFault.Unplaced => $"{name.IdentifierName} stands in no input and not in the result",
            HeaderFault.Named when input.Length == 0 => "a Name of its one input says this Origin: give the input a Name",
            HeaderFault.Named => $"the Name {input} says this Origin: {{{said}}}",
            HeaderFault.Omitted => "an omitted Origin is new for each call too",
            HeaderFault.Inherited => "the original declares the Origins",
            HeaderFault.Misplaced => "a signature declares its Origins in the header before its inputs",
            _ => throw new InvalidOperationException("A header's Name has no fault (InternalInvariant)."),
        };
        var repairs = store is null || (fault == HeaderFault.Named && input.Length == 0) ? null
            : fault == HeaderFault.Misplaced ? IntoHeader(store, name) : place is null ? null : this.WithoutHeaderName(store, name, place, input, said);
        name.ReportIn(
            store,
            problem.Requirement,
            problem.Code,
            evidence: [reason],
            condition: problem.Condition,
            relatedSpans: place is null ? null : [("origin", place, place.BorrowOriginSpan, null)],
            repairs: repairs);
    }

    // SPEC 23.1.3, 15.3.4: the one text that says the same without a header's Name: the input omits the Origin at `place`, and each other use is `said`.
    // None where the Name `input` is another's at a use, or where another header may name the Origin: an override's, a specialization's.
    private DiagnosticRepairFact[]? WithoutHeaderName(DiagnosticCollection store, IdentifierNameKoto name, TypeSemanticsKoto place, string input, string said)
    {
        var (signature, entries) = (name.Parent!, place.OriginEntries!);
        if (name.CodeContext.SourceDocument is not { SourceText: var source } document || signature is FunctionKoto { IsVirtual: true } ||
            (HirTables.Symbol(signature) is { } symbol && this.Specializations(symbol) is not null) || (this.originUseWalk ??= new()).Find(name.IdentifierName, signature) is not { } uses)
        {
            return null;
        }

        var (header, braces) = (Without(HeaderOf(signature)!, name), Without(entries, name));
        if (HeaderOf(signature)!.Items.Length == 1)
        {
            // The white space around the header goes with it, but for what stands before a nested signature's.
            var start = signature is FunctionTypeKoto or FunctionKoto { IsAnonymous: true } ? header.Start : source.AsSpan(0, header.Start).TrimEnd().Length;
            header = SourceSpan.FromBounds(start, source.Length - source.AsSpan(header.End).TrimStart().Length);
        }

        List<DiagnosticEditFact> edits = [store.Edit(header, string.Empty, document), store.Edit(braces, string.Empty, document)];
        foreach (var use in uses)
        {
            if (ReferenceEquals(use, KotoHelper.UnwrapParentheses(entries.Items[EntryOf(entries, name)].Value)) || !this.FindsHeader(name.IdentifierName, use, signature))
            {
                continue;
            }

            if (this.OriginTargetOf(input, use, this.ConstraintScope(use)) is not { Kind: OriginTargetKind.Input } found || !ReferenceEquals(found.Signature ?? found.Scope!.Owner, signature))
            {
                return null;
            }

            edits.Add(store.Edit(use.Span, said, document));
        }

        var (from, end) = (place.Span.Start, Math.Max(place.Span.End, place.BorrowOriginSpan.End));
        return [new(RepairKind.ReplaceToken, [source[from..end], source[from..braces.Start] + source[braces.End..end]], [.. edits], RepairConditionSet.None)];

        // What a list loses with one of its entries: the entry and a comma, or the whole list with its only one.
        static SourceSpan Without(OriginEntries list, IdentifierNameKoto name)
            => (EntryOf(list, name), list.Items) switch
            {
                (_, [_]) => list.Span,
                (var i, var items) when i + 1 < items.Length => SourceSpan.FromBounds(items[i].Span.Start, items[i + 1].Span.Start),
                (var i, var items) => SourceSpan.FromBounds(items[i - 1].Span.End, items[i].Span.End),
            };
    }

    // The part of RowSupplier's `supplied` whose receiver resolution (ResolveReceiver, the step after SuppliedAtUse; DECISIONS R4-M133)
    // holds `resolved`, or null.
    private BoundOrigin? SuppliedPart(BoundOrigin supplied, BoundOrigin resolved)
    {
        for (var i = 0; i < supplied.Operands.Count; i++)
        {
            if (this.SuppliedPart(supplied.Operands[i], resolved) is { } found)
            {
                return found;
            }
        }

        return OriginIncludes(this.ResolveReceiver(supplied), resolved) ? supplied : null;
    }

    // The Borrow that supplies a record's end, by the atom `supplier` the failing check recorded for it: the value itself, the Borrow
    // initializing the local it names, or the first Borrow inside the value or its root local's initializer, explicit or a call's
    // implicit Borrow of an argument. For a meet, it is the Borrow of its first body-local operand, which the meet's display shows (SPEC
    // 23.1). A local region's source is found through the bound that brought it in, by that bound's parent as written; a `let` region
    // that the value's own body reads as its value is that value, no region (RegionValueAtUse).
    private Koto? BorrowSource(Koto value, BoundOrigin supplier)
    {
        var unwrapped = KotoHelper.UnwrapParentheses(value);
        if (HirTables.TypeOf(unwrapped)?.Origin is { } written && this.RegionValueAtUse(written, unwrapped, RegionCases.Every) is var region && IsLocalRegion(region) &&
            this.LocalRegionSourceUse(region, supplier) is { } bound && !ReferenceEquals(bound.Value, value))
        {
            return this.BorrowSource(bound.Value, bound.Parent);
        }

        if (unwrapped is ConversionKoto borrowValue && HirTables.Conversion(borrowValue) == ConversionBinding.Borrow)
        {
            // SPEC 23.1: at an inner position of a Borrow, such as the stored `local@ref` of `y@uniq` after `var y = local@ref`, the
            // failing Origin is not the Borrow's own: it is found through the borrowed Place.
            if (HirTables.TypeOf(borrowValue)?.Origin is not { } own || this.Supplies(borrowValue, own, supplier))
            {
                return unwrapped;
            }
        }

        if (supplier.Kind == OriginKind.Intersection)
        {
            for (var i = 0; i < supplier.Operands.Count; i++)
            {
                if (supplier.Operands[i].Kind is OriginKind.Projection or OriginKind.Anchor && this.BorrowSource(value, supplier.Operands[i]) is { } operand)
                {
                    return operand;
                }
            }

            return null;
        }

        var assigned = supplier.Kind == OriginKind.Projection &&
            unwrapped is IdentifierNameKoto identifier && HirTables.Symbol(identifier) is { Kind: BindingSymbolKind.Local, Declaration: VariableKoto { InitializerKoto: { } initializer } }
            ? KotoHelper.UnwrapParentheses(initializer) : null;
        if (assigned is ConversionKoto source && HirTables.TypeOf(source) is { Origin: { } held } && HirTables.Conversion(source) == ConversionBinding.Borrow && this.Supplies(source, held, supplier))
        {
            return source;
        }

        // A value that contains the Borrow, such as a call or Tuple over it, names that Borrow; so does the initializer of the local
        // whose Place the value reads or moves, such as `h0@move` or `h0.item` after `let h0 = H.init(a@ref)`.
        if (supplier.Kind is not (OriginKind.Projection or OriginKind.Anchor))
        {
            return null;
        }

        return this.LocalBorrow(value, supplier) ?? (RootLocal(unwrapped) is { InitializerKoto: { } rootValue } ? this.LocalBorrow(rootValue, supplier) : null);

        static VariableKoto? RootLocal(Koto value)
        {
            while (true)
            {
                switch (value)
                {
                    case ConversionKoto transfer when HirTables.Conversion(transfer) is ConversionBinding.Transfer or ConversionBinding.Borrow:
                        value = KotoHelper.UnwrapParentheses(transfer.Left);
                        continue;
                    case MemberAccessKoto access:
                        value = KotoHelper.UnwrapParentheses(access.Left);
                        continue;
                    case IdentifierNameKoto name when HirTables.Symbol(name) is { Kind: BindingSymbolKind.Local, Declaration: VariableKoto local }:
                        return local;
                    default:
                        return null;
                }
            }
        }
    }

    // The first Borrow in a value whose Origin supplies `supplier`, which the record names and relates (BorrowSource).
    private Koto? LocalBorrow(Koto value, BoundOrigin supplier)
    {
        var finder = new LocalBorrowFinder(this, supplier);
        finder.Visit(value);
        return finder.Found;
    }

    // Whether a Borrow at `at` whose Origin is `borrowed` supplies a record's end that the failing check recorded as `supplier`, before
    // the receiver resolution (OriginRelationFact.Supplier): one holds the other, by identity, the Borrow's Origin read at `at` as every
    // reader at a use reads it, a `let` region of its own body as its value (RegionValueAtUse; SPEC 15.3.6, 15.4.4); BorrowSource's one
    // comparison (R4-M133).
    private bool Supplies(Koto at, BoundOrigin borrowed, BoundOrigin supplier)
    {
        borrowed = this.RegionValueAtUse(borrowed, at, RegionCases.Every);
        return OriginIncludes(borrowed, supplier) || OriginIncludes(supplier, borrowed);
    }

    // SPEC 15.4.3, 15.6.1: an Origin relation record whose omitted result Origin defaulted to static because the only matching borrow
    // sits inside an Option input explains that boundary in the Note (ReportOriginRecord, its one caller). Run only while publishing.
    private string? OmittedResultNote(Koto node)
    {
        var returned = node as ReturnKoto ?? node.Parent as ReturnKoto;
        var function = (returned is not null && KotoHelper.TransfersControl(returned, out var target) ? target : node.Parent) as FunctionKoto;
        var syntax = function?.ReturnType;
        while (syntax is ParenthesizedTypeKoto group)
        {
            syntax = group.Type;
        }

        if (syntax is not TypeSemanticsKoto { HasOrigin: false } || function is null || HirTables.Symbol(function)?.Type is not
            { Origin.Kind: OriginKind.Static, Components.Count: 1 } expected)
        {
            return null;
        }

        var excluded = this.IsExcludedInputOrigin((returned?.Expression is { } returnedValue ? HirTables.TypeOf(returnedValue) : null) ?? HirTables.TypeOf(node), expected, function);
        if (!excluded && this.resultContexts.TryGetValue(node, out var context))
        {
            foreach (var source in context.Sources)
            {
                if (this.IsExcludedInputOrigin(source, expected, function))
                {
                    excluded = true;
                    break;
                }
            }
        }

        return excluded ? "The omitted result Origin is static: an Origin inside an Option input is not an elision candidate (SPEC 15.4.3)" : null;
    }

    private bool IsExcludedInputOrigin(BoundType? actual, BoundType expected, FunctionKoto function)
    {
        if (actual is not { Origin.Kind: not OriginKind.Static, Components.Count: 1 } ||
            actual.Semantics != expected.Semantics || !IsBorrow(actual.Semantics) ||
            !ReferenceEquals(actual.Components[0], expected.Components[0]))
        {
            return false;
        }

        for (var i = 0; i < function.Parameters.Count; i++)
        {
            if (this.ParameterOf(new FnSig(function), i) is { } input && input.Symbol == this.Library.Option && this.MentionsOrigin(input, actual.Origin))
            {
                return true;
            }
        }

        return false;
    }

    // SPEC 10.6, 15.3.6: a reference slot that only per-call Origins of the fixed expected call signature S would satisfy, at the
    // reference. The Reason names the slot and the parameters of S, the Note shows S, the declaration and the written parameters of S
    // are related. No candidate is offered.
    private void ReportPerCallSlot(Koto use, DiagnosticCollection? store, int index, in BindingProblem problem)
    {
        var facts = this.report.Facts(index);
        var (requirement, code) = (problem.Requirement, problem.Code);
        if (facts is not [_, { Kind: ProblemFactKind.Reason }, { Kind: ProblemFactKind.Reason }, { Kind: ProblemFactKind.Expected }] || this.compilation.SyntaxOf(facts[0].Site) is not FunctionKoto declaration)
        {
            use.ReportIn(store, DiagnosticRequirement.Binding(BindingRequirement.Internal), DiagnosticCode.InternalInvariant_Kd, condition: problem.Condition);
            return;
        }

        var (parameters, signature) = ((ulong)facts[2].Value, this.report.Value(facts[3]));
        var slot = declaration.GenericArguments[(int)facts[1].Value].Identifier;
        var inputs = signature.Components[0].Components;
        var count = System.Numerics.BitOperations.PopCount(parameters);
        var related = new (string Role, Koto At, string? Label)[count + 1];
        related[0] = ("declaration", declaration, null);
        var relatedCount = 1;
        var builder = default(IndentedStringBuilder);
        try
        {
            // The ordinals of the parameters, as "1st" or "1st and 2nd", and each with its Type for the Note.
            var shown = 0;
            for (var i = 0; i < inputs.Count && i < 64; i++)
            {
                if ((parameters & (1UL << i)) == 0)
                {
                    continue;
                }

                builder.Append(shown == 0 ? string.Empty : shown == count - 1 ? " and " : ", ");
                builder.Append(Ordinal(i + 1));
                shown++;
                if (OmittedInput(inputs[i].Origin!) is { } written)
                {
                    related[relatedCount++] = ("parameter", written, null);
                }
            }

            var ordinals = builder.ToString();
            builder.Clear();
            shown = 0;
            for (var i = 0; i < inputs.Count && i < 64; i++)
            {
                if ((parameters & (1UL << i)) != 0)
                {
                    builder.Append(shown == 0 ? string.Empty : shown == count - 1 ? " and " : ", ");
                    builder.Append(Ordinal(i + 1));
                    builder.Append(" parameter ");
                    builder.Append(DiagnosticText.Bound(DiagnosticTypeName(inputs[i]), 48).Text);
                    shown++;
                }
            }

            var shownParameters = builder.ToString();
            var note = $"The fixed expected call signature {DiagnosticText.Bound(DiagnosticTypeName(signature)).Text} binds the Origin{(count == 1 ? string.Empty : "s")} of its " +
                $"{shownParameters} at each call, and a per-call Origin never becomes part of a bound Type argument (SPEC 10.5, 15.3.6)";
            var evidence = count == 1 ? $"only the {ordinals} parameter's per-call Origin would satisfy Type parameter '{slot}'"
                : $"only the per-call Origins of the {ordinals} parameters would satisfy Type parameter '{slot}'";
            use.ReportIn(store, requirement, code, note: note, evidence: [evidence], related: related.AsSpan(0, relatedCount).ToArray(), condition: problem.Condition);
        }
        finally
        {
            builder.Dispose();
        }
    }

    // SPEC 15.3.6, 10.8: a selected call whose slot only the argument's own per-call Origin would satisfy, at the call (FailPerCallOrigin's
    // record: the argument, role 1, then the selected declaration, role 2, with the Type parameter's ordinal, or neither). The evidence
    // names the argument and the slot, and the argument is related.
    private void ReportPerCallOrigin(Koto call, DiagnosticCollection? store, int index, in BindingProblem problem)
    {
        var facts = this.report.Facts(index);
        var argument = this.compilation.SyntaxOf(facts[0].Site);
        var slot = facts is [_, { Kind: ProblemFactKind.Related } selected, { Kind: ProblemFactKind.Reason } ordinal] && this.compilation.SyntaxOf(selected.Site) is FunctionKoto declaration
            ? declaration.GenericArguments[(int)ordinal.Value].Identifier : "the Type argument";
        call.ReportIn(store, problem.Requirement, problem.Code, evidence: [$"only a per-call Origin of {argument} would satisfy {slot}"], related: [("argument", argument, null)], condition: problem.Condition);
    }

    // The first Borrow in a value whose Origin supplies an atom (LocalBorrow), in source order: an explicit Borrow, or a call's implicit
    // Borrow of an argument (SPEC 15.6.1: `take(local)`), found as that argument. A call's plan is read as this pass recorded it, also at
    // a value its own record failed afterwards, where CallOf reads none.
    private sealed class LocalBorrowFinder(Binding binding, BoundOrigin supplier) : KotoVisitor
    {
        internal Koto? Found { get; private set; }

        public override void Visit(Koto node)
        {
            if (this.Found is not null)
            {
                return;
            }

            if (node is ConversionKoto borrow && HirTables.TypeOf(borrow) is { Origin: { } borrowed } && HirTables.Conversion(borrow) == ConversionBinding.Borrow && binding.Supplies(node, borrowed, supplier))
            {
                this.Found = node;
                return;
            }

            if (node is InvocationKoto invocation && HirTables.CallStorage(invocation) is { } call)
            {
                foreach (var operation in call.ArgumentOperations)
                {
                    if (operation is { Kind: ArgumentOperationKind.Borrow, Source: { } argument, AdaptedType.Origin: { } implicitOrigin } &&
                        binding.Supplies(argument, implicitOrigin, supplier))
                    {
                        this.Found = argument;
                        return;
                    }
                }
            }

            node.VisitChildren(this);
        }
    }
}
