// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    private readonly MatchRows matches;

    // A match keeps its plan object across rebinds, so a retained plan never starts describing another match while its own syntax
    // is still selected; a removed match's plan leaves with its row at renumbering, and a live match the pass did not index drops its
    // plan (PruneMatchPlans).
    private readonly MatchPlanRows matchPlans;
    private readonly IndexedPatternRows indexedPatterns;
    private readonly List<PatternWarning> patternWarnings = new();
    private readonly List<BoundType?> payloadReads = new(); // BindPattern's Case payload Types, null where not read: a stack of runs.
    private PatternMarker? patternMarker;

    /// <summary>Gets warnings without changing Binding validity.</summary>
    public IReadOnlyList<PatternWarning> PatternWarnings => this.patternWarnings;

    /// <summary>Gets the current positional Pattern and coverage plan, including Invalid/Pending results.</summary>
    /// <param name="construct">The selected syntax of the construct that owns the plan, such as a match.</param>
    /// <param name="plan">The current plan, or null if the syntax was replaced.</param>
    /// <returns>Whether the current Binding pass indexed this construct.</returns>
    public bool TryGetMatch(Koto construct, out PatternPlan? plan) => this.matches.TryGetValue(construct, out plan);

    // A pattern's syntax node no check typed has the Unit Type (PatternMarker's rule; also the Case Name a member step settles).
    private static void CompletePatternSyntax(Koto node) => Complete(node, BoundType.Unit);

    // SPEC 14.8.1: what the structural positions of a match over `subject` take apart: they selected every safe reference layer and qualifying pair layer.
    private static BoundType BelowSubjectLayers(BoundType subject)
    {
        while (true)
        {
            if (subject.SafeReferent is { } referent)
            {
                subject = referent;
            }
            else if (TryPairLayer(subject, out _, out var target))
            {
                subject = target;
            }
            else
            {
                return subject;
            }
        }
    }

    // SPEC 14.8.4: the one table of covered domains, for the Patterns that unguarded arms write at one position: the Subject, or the one payload
    // element of a Case, at any depth, whose Case Pattern is `within`. `type` is the position's Type past the layers that a structural Pattern
    // selects there; `patterns` are the Patterns' indexes, sorted here by Case. What arms write at the elements of a Tuple, or of a Case with
    // several, is never combined. The answer names the first lack in declaration order.
    private static MatchCoverage Cover(ReadOnlySpan<BoundPattern> positions, BoundType type, Span<long> patterns, Koto? within)
    {
        var values = 0; // The bool values that appear, a bit each.
        foreach (ref var pattern in patterns)
        {
            ref readonly var position = ref positions[(int)pattern];
            if (position.WholePosition)
            {
                return new(MatchCoverageState.Exhaustive);
            }

            values |= position.Literal.Kind == PatternLiteralKind.Boolean ? 1 << (int)position.Literal.Bits : 0;
            pattern |= (long)(position.Case?.Ordinal ?? 0) << 32;
        }

        if (type.Symbol?.Declaration is not EnumKoto enumeration || HirTables.Symbol(enumeration) is not { Adt.Cases: { Length: > 0 } cases })
        {
            return values == 3 ? new(MatchCoverageState.Exhaustive) :
                new(MatchCoverageState.NonExhaustive, ReferenceEquals(type, BoundType.Boolean) ? MatchCoverageReason.BooleanValuesRequired : MatchCoverageReason.CatchAllRequired, Within: within);
        }

        patterns.Sort();
        for (var i = 0; i < cases.Length; i++)
        {
            var count = 0;
            var whole = false; // An arm has a whole-position Pattern at every payload element.
            for (; count < patterns.Length && patterns[count] >> 32 == i; count++)
            {
                var element = (int)patterns[count] + 1;
                var end = positions[element - 1].End;
                patterns[count] = element; // The first element's Pattern, which is judged below where it is the only one.
                while (element < end && positions[element].WholePosition)
                {
                    element = positions[element].End;
                }

                whole |= element == end;
            }

            if (count == 0)
            {
                return new(MatchCoverageState.NonExhaustive, MatchCoverageReason.MissingCase, i, within);
            }

            if (!whole)
            {
                var first = (int)patterns[0];
                var lack = cases[i]!.Payload.Length == 1 ? Cover(positions, positions[first].SelectedType!, patterns[..count], positions[first - 1].Source) : new(MatchCoverageState.NonExhaustive);
                if (lack.State != MatchCoverageState.Exhaustive)
                {
                    return lack.Requirement == MatchCoverageReason.CatchAllRequired ? new(MatchCoverageState.NonExhaustive, MatchCoverageReason.WholePayloadRequired, i, within) : lack;
                }
            }

            patterns = patterns[count..];
        }

        return new(MatchCoverageState.Exhaustive);
    }

    private void ResetMatches()
    {
        // The pass counter already left the last pass's matches stale, so every kept plan is reset: the last pass's, the same objects, and
        // a pass's that threw before PruneMatchPlans; Reset(null) sets fixed values, so the extra resets change nothing.
        foreach (var plan in this.matchPlans.Values.In(this.pass))
        {
            plan!.Reset(null);
        }

        // The pattern nodes and guards the pass's previous run indexed, which its prune steps compare with this run's.
        for (var rows = this.indexedPatterns.Values.In(this.pass); rows.MoveNext();)
        {
            if (rows.Current.Guard)
            {
                this.pass.Part.PreviousCandidateScopes.Add(rows.Node);
            }

            if (rows.Current.Pattern)
            {
                this.pass.Part.PreviousPatternNodes.Add(rows.Node);
            }
        }

        this.indexedPatterns.Empty();
        this.patternWarnings.Clear();
    }

    private void PruneCandidateScopes()
    {
        foreach (var guard in this.pass.Part.PreviousCandidateScopes)
        {
            if (!this.indexedPatterns[guard].Guard)
            {
                this.scopes.Remove(guard);
            }
        }

        this.pass.Part.PreviousCandidateScopes.Clear();
    }

    private void PrunePatternScopes()
    {
        foreach (var node in this.pass.Part.PreviousPatternNodes)
        {
            if (this.indexedPatterns[node] is (false, false))
            {
                this.scopes.Remove(node);
                this.symbols.Remove(node);
            }
        }

        this.pass.Part.PreviousPatternNodes.Clear();
    }

    // `construct` owns the plan (PatternPlan.Owner) and `subject` is its Subject's expression.
    private void IndexMatch(Koto construct, Koto subject)
    {
        if (!this.matchPlans.TryGetValue(construct, out var plan))
        {
            plan = new();
            this.matchPlans.Add(construct, plan);
        }

        plan.Reset(subject);
        this.matches.Add(construct, plan);
    }

    // A live match of the pass's modules that the pass did not index drops its plan (no corpus program or Binding test has one: PLAN
    // G949 S1-r2's N3); a removed match's plan already left with its row at renumbering.
    private void PruneMatchPlans()
    {
        for (var plans = this.matchPlans.Values.In(this.pass); plans.MoveNext();)
        {
            if (!this.matches.ContainsKey(plans.Node))
            {
                this.matchPlans.Remove(plans.Node);
            }
        }
    }

    // A pattern left unbound rests on the failure that left it so (PatternMarker): the failed Subject `failure`, when there is one, the
    // payload Pattern of its Case whose Type was not read (BindPattern's Case leaf), or the failed declared Type of its Case's payload
    // (BindPattern's unread payload Pattern). `scope` is the one BindPattern binds it in.
    private void MarkPatternTree(Koto pattern, Koto? failure, BindingScope scope)
        => (this.patternMarker ??= new(this)).Mark(pattern, failure, scope);

    // SPEC 23.1.2: a pattern node no position bound, or no position holds (BindPattern's Case leaf), rests on the failure above it; one
    // that failed on its own keeps that failure and its record. A binding it declares, for the body or as a guard candidate, has no
    // Type, as a local rests on a failed initializer, so a use of it rests on this declaration (CompleteUntyped); its name, if bound,
    // rests with it.
    private void RestOnFailure(Koto node, Koto failure)
    {
        if (node is SyntaxFormKoto { Akind: KotoKind.BindingPattern } binding && HirTables.Symbol(binding) is { } symbol)
        {
            symbol.Type = null;
            if (this.symbols.TryGetValue(binding.Operands[0], out var candidate) && candidate.Kind == BindingSymbolKind.PatternCandidate)
            {
                candidate.Type = null;
            }

            if (HirTables.State(binding.Operands[0]) == BindingState.Resolved)
            {
                this.CompleteDependent(binding.Operands[0], binding);
            }
        }

        if (!this.FailureReported(node))
        {
            this.CompleteDependent(node, failure);
        }
    }

    private BoundType? BindMatch(MatchKoto match, BindingScope scope, BoundType? expected)
    {
        // An Unresolved match is bound again, such as when a use rebinds the declaration it initializes: the plan is this binding's.
        var plan = this.matches[match];
        plan.Reset(match.Expression);
        var subject = plan.SubjectType = this.BindNode(match.Expression, scope);
        subject = this.AcquireSubject(match, match.Expression, subject, out var borrow, out var mode);
        plan.SubjectBorrow = borrow;
        plan.Mode = mode;

        // SPEC 8.6.3, 23.1.2 (PLAN G1278, G1321): the Subject Type is carried from the Subject, never formed by the match, so its formation
        // is judged at its site (a written occurrence, or a call's own proof) and the plan reads that verdict once, at its root position
        // (the first arm's Pattern), with no record. A refuted or unproven one is the coverage's prerequisite (plan.Invalid), never the
        // arms': every position keeps its kind and test and every binding its part's Type (SPEC 15.1.6).
        if (subject is not null && match.Arms.Count != 0)
        {
            this.ReadSubjectTypeVerdict(plan, KotoHelper.UnwrapParentheses(match.Arms[0].Pattern), subject, scope);
        }

        var resultContext = this.BeginResult(match, scope, expected, deferEvidence: true);
        for (var i = 0; i < match.Arms.Count; i++)
        {
            // SPEC 23.1.2: a failed Subject is the prerequisite of an arm's positions and bindings, never of its guard or body.
            var arm = match.Arms[i];
            if (subject is not null)
            {
                // SPEC 15.1.6: the Subject Place of a ByValue Subject is owned by the match; a bare Place's is a borrow of it.
                var reach = new PatternReach(PatternAccessMode.Owned, null, OwnedPart: plan.Mode == SubjectMode.ByValue);
                plan.ArmStorage.Add(new(arm, this.BindPattern(arm.Pattern, subject, scope, plan, -1, 0, reach)));
            }
            else
            {
                // Its Pattern is a resting leaf, which matched no Type: it selects nothing, and its bindings rest on the Subject.
                plan.ArmStorage.Add(new(arm, plan.PositionStorage.Count));
                plan.PositionStorage.Add(new(arm.Pattern, null, BoundPatternKind.Invalid, -1, 0, plan.PositionStorage.Count + 1));
            }

            this.MarkPatternTree(arm.Pattern, subject is null ? match.Expression : null, scope);
        }

        this.FormBindingTypes(plan, match, match.Expression, this.BorrowsInPlace(match.Expression, subject) ? null : subject);
        this.AcquireReferenceBindings(plan); // Before the guards and bodies, which state the bindings' atoms.

        // A written array shape binds the arms' elements for its holes (SPEC 4.3.1, InferArrayResult), so the Pattern bindings must have their
        // Subject Types before it.
        if (resultContext.Target is null)
        {
            this.BeginSources(match, scope, resultContext);
        }

        this.CalculateMatchCoverage(plan, subject);

        var required = IsResultRequiringSelection(match);
        for (var i = 0; i < match.Arms.Count; i++)
        {
            var arm = match.Arms[i];
            if (arm.Guard is { } guard && this.BindNode(guard, this.scopes[guard], BoundType.Boolean) is { } guardType &&
                !this.FitsType(guardType, BoundType.Boolean))
            {
                this.RecordTypeMismatch(guard, guard, guardType, BoundType.Boolean, ComparisonFailure.Shape); // SPEC 14.8.3: a guard is one bool expression.
                plan.Invalid = true;
            }

            this.BindNode(arm.Body, this.scopes[arm.Pattern], required ? resultContext.Target : null);
        }

        // SPEC 14.8.4, 14.9.2, 23.1.2: the match's own requirements are its coverage and its result join, as an if's, a do's and a loop's
        // are their joins (FinishResult; PublishVerdict withholds the Type of one that is not exhaustive). A failed Subject, a failed Pattern
        // position, a failed guard and a failed arm body are those parts' own failures, each with its record or resting on one: the join
        // reads the arm bodies and the expected Type, never the Subject or the Patterns, and a failed body is one failed source of it.
        return this.FinishResult(match, resultContext);
    }

    // SPEC 14.10.1: a named term, `E as x` or `E as x: T`: its plan has the positions that its test reads and the name's Binding below them, and no
    // arm, so no coverage. One that fails names nothing: its name rests on it.
    private BoundType? BindNamedTerm(SyntaxFormKoto term, BindingScope scope)
    {
        var (expression, name) = (term.Operands[0], term.Operands[1]);
        var plan = this.matches[term];
        plan.Reset(expression);
        var bound = plan.SubjectType = this.BindNode(expression, scope);
        plan.MovedPlace = KotoHelper.UnwrapParentheses(expression) is ConversionKoto transfer && HirTables.Conversion(transfer) == ConversionBinding.Transfer &&
            this.IsBarePlace(transfer.Left) ? transfer.Left : null;
        if (name is not SyntaxFormKoto binding)
        {
            return this.CompleteUntyped(term, name); // Cut at the syntax nesting limit (IMPL A.4): which of the two the term is, is not known.
        }

        if (!(binding.Operands is [_, var target] ? this.BindCheckedCast(plan, term, name, target, bound, scope) : this.BindOptionTerm(plan, term, name, bound, scope)))
        {
            this.MarkPatternTree(name, term, scope);
            return null;
        }

        this.FormBindingTypes(plan, term, expression, this.BorrowsInPlace(expression, bound) ? null : bound);
        this.AcquireReferenceBindings(plan); // Before the later terms and the Body, which state the name's atoms.
        return Complete(term, BoundType.Boolean);
    }

    // SPEC 14.10.1: `E as x` holds where `E`, an Option also behind safe references, is Some, and binds the payload as the arm `.Some(let x)`
    // of `match E` does, by its Subject, layers, positions and acquisition.
    private bool BindOptionTerm(PatternPlan plan, SyntaxFormKoto term, Koto name, BoundType? bound, BindingScope scope)
    {
        var expression = plan.Expression;
        var subject = this.AcquireSubject(term, expression, bound, out var borrow, out var mode);
        (plan.SubjectBorrow, plan.Mode) = (borrow, mode);
        if (subject is null)
        {
            this.CompleteUntyped(term, expression);
            return false;
        }

        var reach = new PatternReach(PatternAccessMode.Owned, null, OwnedPart: mode == SubjectMode.ByValue);
        var option = this.SelectLayers(plan, subject, structural: true, scope, ref reach, out var layers);
        if (!ReferenceEquals(option.Symbol, this.Library.Option))
        {
            this.RecordTypeMismatch(term, expression, bound!, new(null, MismatchForm.Option), ComparisonFailure.Shape);
            return false;
        }

        this.AddTest(plan, subject, option, reach, layers, AdtDef.Case(option, this.Library.OptionSome), end: 2);
        this.BindPattern(name, option.Components[0], scope, plan, 0, 0, reach);
        return true;
    }

    // A position that a named term tests: the Some of an Option, or the handle of a checked cast. The test of a Place that the term moves from
    // reads it where the Move does, so a failure of both is one record.
    private void AddTest(PatternPlan plan, BoundType matched, BoundType selected, in PatternReach reach, int layers, BoundEnumCase? some, int end)
        => plan.PositionStorage.Add(new(
            plan.MovedPlace ?? plan.Owner,
            matched,
            some is null ? BoundPatternKind.Cast : BoundPatternKind.Case,
            plan.PositionStorage.Count - 1,
            0,
            end,
            Case: some,
            AccessMode: reach.Access,
            ImplicitFollows: layers,
            OwnedPart: reach.OwnedPart,
            SelectedType: selected,
            Dependency: reach.Origin));

    // SPEC 15.1.6 subject rule: the Subject mode is the access that the Subject Place grants to its first layer that
    // is not a safe reference. Reference layers that are all uniq/objuniq give Exclusive, and a ref/objref layer, or a
    // shared layer on the path of a bare Place, bounds the mode to Shared; a qualifying pair layer (LayerBelow) gives the weakest
    // mode of its admitted cases, Shared when ref is admitted (SPEC 13.5.5). A bare Place (borrowed in place) is Shared,
    // and any other acquisition, including @move and a temporary, yields an owned ByValue Subject.
    private SubjectMode SubjectModeOf(Koto expression, BoundType? type)
    {
        var bare = this.IsBarePlace(expression);
        if (type is not { Kind: BoundTypeKind.Semantics, Semantics: SemanticsKind.Ref or SemanticsKind.Uniq or SemanticsKind.ObjRef or SemanticsKind.ObjUniq, Components.Count: 1 })
        {
            return bare ? SubjectMode.Shared : SubjectMode.ByValue;
        }

        if (bare && this.ReachedThroughShared(expression))
        {
            return SubjectMode.Shared;
        }

        BindingScope? scope = null;
        for (var layer = type; layer is not null;)
        {
            if (layer is { Kind: BoundTypeKind.Semantics, Semantics: SemanticsKind.Ref or SemanticsKind.ObjRef, Components.Count: 1 } ||
                (TryPairLayer(layer, out _, out _) && ((this.FollowablePair(layer, scope ??= this.ConstraintScope(expression), out _) ?? SemanticsMask.None) & SemanticsMask.Ref) != 0))
            {
                return SubjectMode.Shared;
            }

            layer = layer is { Kind: BoundTypeKind.Semantics, Semantics: SemanticsKind.ObjUniq, Components: [var view] } ? view
                : TryPairLayer(layer, out _, out _) || layer.Semantics == SemanticsKind.Uniq ? this.LayerBelow(layer, scope ??= this.ConstraintScope(expression)) : null;
        }

        return SubjectMode.Exclusive;
    }

    // SPEC 15.1.6 subject rule: the Subject is acquired as written, except that a bare Place is borrowed in place: a
    // stored uniq/objuniq reference is Reborrowed exclusively, a stored ref/objref reference is Copied, and any other
    // stored value is shared-borrowed. `borrow` is the Borrow the acquisition forms (none for a Copy), at the Origin of what contains
    // it; the Subject Place, a body slot of `construct`, owns that Borrow's region (SubjectRegion), so the Type returned, the Subject
    // Place's, is the Subject reference at the region, which its Pattern readers and a `for`'s entry call read.
    private BoundType? AcquireSubject(Koto construct, Koto expression, BoundType? type, out BoundType? borrow, out SubjectMode mode)
    {
        borrow = null;
        mode = this.SubjectModeOf(expression, type);
        if (!this.BorrowsInPlace(expression, type))
        {
            return type;
        }

        if (mode == SubjectMode.Exclusive)
        {
            // SPEC 15.1.6, 15.6.3: the stored exclusive reference's Reborrow, contained in it and in the layers reaching the Subject.
            borrow = this.types.Reference(type!.Semantics, type.Components[0], this.ReferentOrigin(expression, type));
        }
        else if (this.PairSubject(expression, type, this.ConstraintScope(expression)) is { } followed)
        {
            // SPEC 15.1.6: a bare pair-layer Place is followed like a borrow value in the weakest admitted mode, as for `for`.
            mode = followed.Semantics == SemanticsKind.Uniq ? SubjectMode.Exclusive : SubjectMode.Shared;
            borrow = followed;
        }
        else if (type!.Semantics is SemanticsKind.Uniq or SemanticsKind.ObjUniq)
        {
            // SPEC 15.1.6, 15.6.2: a stored exclusive reference reached through a shared layer is shared-Reborrowed.
            var semantics = type.Semantics == SemanticsKind.Uniq ? SemanticsKind.Ref : SemanticsKind.ObjRef;
            borrow = this.types.Intern(BoundTypeKind.Semantics, null, semantics, [type.Components[0]], origin: this.ReferentOrigin(expression, type));
        }
        else if (type.Semantics is SemanticsKind.Owner or SemanticsKind.Obj or SemanticsKind.Rc or SemanticsKind.Arc)
        {
            borrow = this.types.Intern(BoundTypeKind.Semantics, null, SemanticsKind.Ref, [type], origin: this.PlaceOrigin(expression));
        }

        return this.SubjectRegion(construct, expression, borrow ?? type!);
    }

    // SPEC 15.1.6: a Subject is borrowed in place where it is a bare Place of a Type (a failed or Never Subject is acquired as written).
    private bool BorrowsInPlace(Koto expression, BoundType? type)
        => type is not null && !ReferenceEquals(type, BoundType.Never) && this.IsBarePlace(expression);

    // SPEC 15.1.6, 15.6.3, 15.6.5 (DECISIONS R8-M56): the Subject Place is a body slot holding the Borrow its acquisition forms, so the
    // Borrow's Origin is the Place's region (ValuedRegion), published with the Origin the acquisition names (the Copied reference's, the
    // Reborrow's or the shared borrow's) as its value, as a `let` local's region is: the body reads the value, a nested signature the
    // region. Only the outer layer is rebuilt; a Subject with no outer Origin owns no region.
    private BoundType SubjectRegion(Koto construct, Koto expression, BoundType subject)
    {
        if (subject is not { Kind: BoundTypeKind.Semantics, Origin: { } value })
        {
            return subject;
        }

        var region = this.ValuedRegion(construct, -1, RegionRow.Of(OriginVariance.Covariant), value, expression);
        return this.types.Rebuild(subject, (BoundType[])subject.Components, region, (BoundOrigin[])subject.OriginArguments);
    }

    private int BindPattern(Koto syntax, BoundType matched, BindingScope outer, PatternPlan plan, int parent, int element, PatternReach reach)
    {
        if (syntax is ParenthesizedKoto grouping)
        {
            var grouped = this.BindPattern(grouping.Operand, matched, outer, plan, parent, element, reach);
            Complete(grouping, matched);
            return grouped;
        }

        var index = plan.PositionStorage.Count;
        plan.PositionStorage.Add(new(syntax, matched, BoundPatternKind.Invalid, parent, element, index + 1));
        var position = plan.PositionStorage[index];
        if (HirTables.State(syntax) == BindingState.Invalid)
        {
            // A position that failed before the plan, such as a repeated binding name, is a part the match consulted.
            plan.Invalid = true;
        }

        // SPEC 14.8.1: a Wildcard (and a grouping, bound as its operand) selects nothing.
        var wildcard = syntax is IdentifierNameKoto { IdentifierName: "_" };
        var structural = !wildcard && syntax is not SyntaxFormKoto { Akind: KotoKind.BindingPattern };
        var layers = 0;
        var type = wildcard ? matched : this.SelectLayers(plan, matched, structural, outer, ref reach, out layers);

        if (structural && type.Semantics != SemanticsKind.Owner)
        {
            plan.Invalid = true;
            this.Record(syntax, BindingRequirement.InvalidPattern, []);
            return index;
        }

        switch (syntax)
        {
            case IdentifierNameKoto { IdentifierName: "_" }:
                position = position with { Kind = BoundPatternKind.Wildcard, WholePosition = true };
                break;
            case SyntaxFormKoto { Akind: KotoKind.BindingPattern } binding when HirTables.Symbol(binding) is { } symbol:
                // SPEC 15.1.6: a whole-Subject binding of a reference-valued Subject copies that reference and never selects the
                // internal slot. Exclusive access to an owned part of the Subject lends the Subject Place itself, which a getter result
                // cannot lend exclusively (SPEC 15.1.5, 11.5): the binding is an error, never a shared binding. Its Type and its guard
                // candidate's are formed from the position once the match's Patterns are bound (FormBindingTypes).
                symbol.BindsReference = reach.Access != PatternAccessMode.Owned || (parent < 0 && plan.Mode != SubjectMode.ByValue);
                if (reach is { Access: PatternAccessMode.Exclusive, OwnedPart: true } && IsGetterResult(plan.Expression))
                {
                    this.Record(binding, BindingRequirement.InvalidAssignment, []);
                }

                HirTables.WriteSymbol(binding.Operands[0], symbol);
                Complete(binding.Operands[0], matched);
                position = position with { Kind = BoundPatternKind.Binding, BodySymbol = symbol, WholePosition = true };
                if (this.symbols.TryGetValue(binding.Operands[0], out var candidate) && candidate.Kind == BindingSymbolKind.PatternCandidate)
                {
                    position = position with { CandidateSymbol = candidate };
                }

                break;
            case UnitLiteralKoto when ReferenceEquals(type, BoundType.Unit):
                position = position with { Kind = BoundPatternKind.Unit, WholePosition = true };
                break;
            case SyntaxFormKoto { Akind: KotoKind.TuplePattern } tuple when type.Kind == BoundTypeKind.Tuple && tuple.Operands.Length == type.Components.Count:
                position = position with { Kind = BoundPatternKind.Tuple, WholePosition = true };
                for (var i = 0; i < tuple.Operands.Length; i++)
                {
                    var child = this.BindPattern(tuple.Operands[i], type.Components[i], outer, plan, index, i, reach);
                    position = position with { WholePosition = position.WholePosition && plan.PositionStorage[child].WholePosition };
                }

                break;
            case SyntaxFormKoto { Akind: KotoKind.CasePattern } enumeration when type.Symbol?.Declaration is EnumKoto && type.Kind is BoundTypeKind.Nominal or BoundTypeKind.Constructed:
                var selected = this.ResolvePatternCase(enumeration.Operands[0], type, outer);
                var children = enumeration.Operands.Length == 2 ? ((SyntaxFormKoto)enumeration.Operands[1]).Operands : default;
                if (selected is null || HirTables.State(selected.Symbol.Declaration) == BindingState.Invalid || HirTables.State(selected.Owner.Declaration) == BindingState.Invalid ||
                    selected.Payload.Length != children.Length || (selected.Payload.Length == 0) != (enumeration.Operands.Length == 1))
                {
                    break;
                }

                HirTables.WriteSymbol(syntax, selected.Symbol);

                // SPEC 6.5.2, 14.8.1: every payload's Type is read at the position first (payloadReads: a nested Case's run lies above its
                // parent's), then each read payload's Pattern is bound against it, making
                // its own checks.
                var first = this.payloadReads.Count;
                Koto? unread = null;
                for (var i = 0; i < children.Length; i++)
                {
                    var payload = this.PartTypeIn(selected.Payload[i], type, outer);
                    this.payloadReads.Add(payload);
                    if (payload is null)
                    {
                        plan.Invalid = true;
                        this.MarkPatternTree(children[i], selected.Payload[i], outer); // SPEC 23.1.2 (R7-N6, G52): its declared Type failed, there or in this instance (KeptType).
                        unread ??= children[i];
                    }
                }

                for (var i = 0; i < children.Length; i++)
                {
                    if (this.payloadReads[first + i] is { } payload)
                    {
                        this.BindPattern(children[i], payload, outer, plan, index, i, reach);
                    }
                }

                this.payloadReads.RemoveRange(first, children.Length);
                if (unread is null)
                {
                    position = position with { Kind = BoundPatternKind.Case, Case = selected };
                    break;
                }

                // SPEC 14.8.1, 23.1.2: a Case position selects its Case's payload layout, so it stands only where every payload's Type is
                // read; else it stays the Invalid leaf opened above, which records nothing of its own. The positions the read payloads'
                // Patterns formed leave it, each resting on the first unread payload Pattern unless it failed on its own (RestOnFailure),
                // and the Case Pattern with what no position bound rests on it too (PatternMarker).
                for (var i = index + 1; i < plan.PositionStorage.Count; i++)
                {
                    this.RestOnFailure(plan.PositionStorage[i].Source, unread);
                }

                plan.PositionStorage.RemoveRange(index + 1, plan.PositionStorage.Count - index - 1);
                this.MarkPatternTree(syntax, unread, outer);
                return index;
            default:
                if (this.TryPatternLiteral(syntax, type, outer, out var literal))
                {
                    position = position with { Kind = BoundPatternKind.Literal, Literal = literal };
                }

                break;
        }

        position = position with
        {
            End = plan.PositionStorage.Count,
            AccessMode = reach.Access,
            ImplicitFollows = layers,
            OwnedPart = reach.OwnedPart,
            SelectedType = type,
            Dependency = reach.Origin,
        };
        plan.PositionStorage[index] = position;
        if (position.Kind == BoundPatternKind.Invalid)
        {
            plan.Invalid = true;
            this.Record(syntax, BindingRequirement.InvalidPattern, []);
        }
        else
        {
            Complete(syntax, matched);
        }

        return index;
    }

    private BoundEnumCase? ResolvePatternCase(Koto reference, BoundType expected, BindingScope scope)
    {
        if (reference is SyntaxFormKoto { Akind: KotoKind.InferredCase } inferred)
        {
            return this.InferredCase(inferred, scope, expected)?.EnumCase;
        }

        if (reference is not MemberAccessKoto member || TypeSpelling(member.Right) is not { } name)
        {
            return null;
        }

        var qualifier = member.Left;
        var definition = this.CaseQualifier(member, scope);
        if (definition is null || !ReferenceEquals(definition.Named, expected.Symbol))
        {
            return null;
        }

        var qualified = this.EnumQualifierType(qualifier, definition, scope, expected);
        if (qualified is null || qualified.Components.Count != expected.Components.Count)
        {
            return null;
        }

        // SPEC 14.8.1, 6.5.2 item 3, 15.4.2: the qualifier's Origin slots, and each Origin that a written argument omits, are the matched Type's.
        var written = this.WithOrigins(qualified, expected.Origin, (BoundOrigin[])expected.OriginArguments);
        qualified = Complete(qualifier, this.TakeOmissions(written, expected, reference));
        this.FormWrittenClauses(qualified, qualifier);
        for (var i = 0; i < qualified.Components.Count; i++)
        {
            // SPEC 6.5.2 item 3, 8.2.3: a written argument equals the matched Type's where the two are one Type at the match.
            if (!this.IdentityProven(qualified.Components[i], expected.Components[i], scope, out _))
            {
                return null;
            }
        }

        this.RelateOmissions(qualified, written, reference);
        var selection = this.LookupMember(expected, name, scope, LookupRole.EnumCase);
        if (selection.Member is not { } symbol)
        {
            return null;
        }

        // SPEC 9.6, 14.8.1: the Case is the member access's selection, published by PublishPath's MemberAccess step (the Type side, the
        // enum qualifier). The step settles the Name, so PatternMarker, which types every pattern node no check typed, would not reach
        // it: the pattern types its Case Name first, by the marker's own rule.
        CompletePatternSyntax(member.Right);
        this.PublishMemberAccess(member, symbol, definition, LookupRole.Qualifier, selection);
        return symbol.EnumCase;
    }

    // SPEC 6.5.2 item 1, 9.7, 14.8.1: the enum a qualified Case Pattern's qualifier names by its path alone (its row, SPEC 9.6, as its
    // path walk publishes it), or null. It is the entry of the qualifier's requirements that read no matched Type (R7-M145): the rest
    // of PLAN G267 A2, decided through the matched Type today (ResolvePatternCase, BindPattern), extends it. A resting Case Pattern
    // reads it too (PatternMarker). F.10.3 makes a qualified Pattern Name a Case reference, so its omitted list is 9.7 ¶2's (`Omitted`).
    private BindingSymbol? CaseQualifier(MemberAccessKoto member, BindingScope scope)
        => this.TypeName(member.Left, scope, Omitted) is { Named.Declaration: EnumKoto } definition ? definition : null;

    private bool TryPatternLiteral(Koto syntax, BoundType type, BindingScope scope, out PatternLiteral literal)
    {
        literal = default;
        // A number or a negated number; TryDictionaryLiteralKey unwraps a key's unary + before this.
        var negative = syntax.Akind == KotoKind.PrefixMinus;
        if ((negative ? ((UnaryKoto)syntax).Operand : syntax) is NumberLiteralKoto number)
        {
            if (!this.TryIntegerLiteral(number, negative, type, scope, out var bits))
            {
                return false;
            }

            literal = new(PatternLiteralKind.Integer, bits);
            Complete(number, type);
            return true;
        }

        switch (syntax)
        {
            case BoolLiteralKoto boolean when ReferenceEquals(type, BoundType.Boolean):
                literal = new(PatternLiteralKind.Boolean, boolean.Value ? 1 : 0);
                return true;
            case CharLiteralKoto { Value: { } scalar } when ReferenceEquals(type, BoundType.Char):
                literal = new(PatternLiteralKind.Character, scalar.Value);
                return true;
            case StringLiteralKoto text when ReferenceEquals(type, BoundType.String):
                literal = new(PatternLiteralKind.String, Text: text.Literal);
                return true;
            default:
                return false;
        }
    }

    // The plan's one reading of its Subject Type's formation verdict, at its root position `syntax` (BindMatch; its recheck,
    // CompletePatternAcquisitions). The Subject carries that Type (PLAN G1278), so a refuted or unproven one records nothing here: its
    // record is at the Type's formation site; the plan is Invalid. Invariant: but for one that waits for the regions of the body
    // (AwaitsRegions), which fails no plan, this proof is never less decided than the judgment that records the Type's formation, a written
    // site's in the same or an enclosing declaration, whose premises the match's scope includes, or, for a call result (its site is in the
    // callee), the call's own proof at the call; so an Invalid plan's unproven root rests on an Unknown recorded at Final there.
    private bool ReadSubjectTypeVerdict(PatternPlan plan, Koto syntax, BoundType type, BindingScope scope)
    {
        var proof = this.CheckTypeConstraints(type, scope, syntax);
        var failed = proof != ConstraintProof.Proven && !this.AwaitsRegions(proof, BelowSubjectLayers(type)); // A layer states no clause; that of a Subject borrowed in place is the match's own.
        plan.Invalid |= failed;
        return !failed;
    }

    private void CompletePatternAcquisitions()
    {
        this.PatternContainmentWork = 0;
        // D2b-d's d8 order: the source modules by ordinal, then the library, each by ascending id (the walk's order on a cold compile).
        foreach (var row in this.matches.Values.In(this.pass))
        {
            // The root's verdict read again after late declaration/constraint validation, including discards (BindMatch's reading, once); a
            // resting root matched no Type. A refuted or unproven one, here or at BindMatch, leaves each arm's root-level Binding, which
            // reads the Subject Type, unacquired (one reached through a reference layer keeps BindMatch's Borrow, AcquireReferenceBindings);
            // a position below selects a part, acquired without a proof (AcquireBinding).
            var plan = row!;
            var failed = plan.PositionStorage.Count != 0 && plan.PositionStorage[0].MatchedType is { } subject &&
                !this.ReadSubjectTypeVerdict(plan, plan.PositionStorage[0].Source, subject, this.ConstraintScope(plan.Owner));
            if (failed)
            {
                plan.Coverage = new(MatchCoverageState.Invalid);
            }

            for (var i = 0; i < plan.PositionStorage.Count; i++)
            {
                if (plan.PositionStorage[i] is { Kind: BoundPatternKind.Binding } position && !(failed && position.Parent < 0))
                {
                    this.AcquireBinding(plan, i);
                }
            }

            if (plan.Coverage.State == MatchCoverageState.NonExhaustive)
            {
                // SPEC 14.8.4: the reason a match lacks as a Reason, its Case's declaration index plus one packed above its byte (0 for
                // none; R7-E3 E3c-2), and the Case Pattern whose payload element lacks it as a Related fact, none at the Subject. B1 none:
                // this runs once, after the positions' checks, which fail positions, never the match.
                var coverage = plan.Coverage;
                var reason = new ProblemFact(ProblemFactKind.Reason, SourceRef.Of(plan.Owner), (long)coverage.Requirement | ((long)(coverage.CaseIndex + 1) << 8));
                this.Record(plan.Owner, BindingRequirement.NonExhaustiveMatch, coverage.Within is { } within ? [reason, new(ProblemFactKind.Related, SourceRef.Of(within), 0)] : [reason]);
            }

            // Publish coverage warnings only after all Pattern Type checks have completed.
            if (plan.Coverage.State is MatchCoverageState.Exhaustive or MatchCoverageState.NonExhaustive)
            {
                this.WarnContainedPatterns(plan);
            }
        }
    }

    // SPEC 15.1.6, 3.5.2: the one acquisition rule of a Pattern binding, a match arm's or a for loop's item (SPEC 14.6.2;
    // CompleteIterationAcquisitions): a binding reached through a reference layer borrows its Place; a part of an owned Subject or
    // iteration item (OwnedPart: `match o@move`, a temporary Subject, every loop item) is transferred with its responsibility ("Payload
    // Copy capability changes no binding Type"), so it Moves and no Copy is asked (R7-C6 a, F's C8 ruling 24: a query is asked only
    // where a judgment needs its answer). The one binding left with Owned access, a whole-Subject binding of a Subject borrowed in place
    // or of a reference-typed temporary, has a reference layer's Type, whose Copy its Semantics decides (SPEC 3.5.2): Copied for `ref/`,
    // `objref/` and raw, Moved (the Reborrow) for `uniq/` and `objuniq/`; its plan's Subject Type passed ReadSubjectTypeVerdict's
    // recheck, so any other verdict there is a broken contract (F's C8 ruling 27, amending R4-M179). A part left with Owned access is the
    // name of a checked cast over a stored `objref`, Copied by its Semantics whatever its View (SPEC 13.6.1). Its plan stays buildable and its
    // coverage stays the Patterns' (Invalid means a located Pattern or guard failure, or a Subject Type refuted or unproven at its
    // formation site; SPEC 14.8.4, 23.1.2).
    private void AcquireBinding(PatternPlan plan, int index)
    {
        var position = plan.PositionStorage[index];
        var acquisition = position.AccessMode != PatternAccessMode.Owned ? PatternAcquisition.Borrow
            : position.OwnedPart ? PatternAcquisition.Move
            : position.Parent >= 0 ? PatternAcquisition.Copy
            : this.ProveCopy(position.MatchedType!, position.Source) switch
            {
                ConstraintProof.Proven => PatternAcquisition.Copy,
                ConstraintProof.Refuted => PatternAcquisition.Move,
                var other => throw new InvalidOperationException($"A whole-Subject binding's reference layer has a {other} Copy proof (F's C8 ruling 27)."),
            };
        plan.PositionStorage[index] = position with { Acquisition = acquisition };
    }

    // SPEC 14.8.2, 14.8.3, 15.1.6: the one step that forms a construct's Pattern binding Types, run once its Patterns are bound (BindMatch,
    // BindIteration): each standing Binding position's local takes BindingTypeOf of the part its layer step selected and the reach it
    // published (SelectedType, AccessMode, Dependency), and its guard candidate a shared reference to the Place the binding takes during
    // the guard alone, whatever the mode, the Copy capability and the Subject's own Origin, both read through the held value's opening.
    // A binding a Case leaf rested has no standing position (RestOnFailure), so it takes no Type and stores nothing.
    // The opening, SPEC 15.1.6, 14.8.3, 15.3.6 (O-735 (A): "A variable of that declaration, the local's or one that its initializer or
    // Subject forms, is no bound in another's candidate when its own bounds ... reach nothing"), 14.8.2; PLAN G1974: a `let`-bound part of
    // the value a Pattern takes apart. `held` is the Type of the value `construct` holds (a match Subject acquired as written, a for item),
    // whose variables `subject` forms; null for a Subject borrowed in place, which forms only its Borrow's region (SubjectRegion). Each open
    // variable of it (a call's region, a stand-in) that a standing `let` binding or immutable for slot stores, by its selected part or its
    // dependency, is one region of `construct` at every position, valued at it (ValuedRegion: PublishRegionValue and Reaches fix it, with no
    // candidate where it reaches nothing, and no later bound gives one), at its first row in `held`, slot -2 on (slot -1 is an in-place
    // Borrow's). The fit of `held` to its opened Type records each region's bound from the value (CheckTypeUse), as LocalBorrowType's does for
    // a local (PLAN G3008). Any other Origin stays, a variable only reassignable locals store included (14.8.2, 14.6.1; R7-M305: their bounds
    // are the body's to complete), and a for slot `_`, which binds nothing (SPEC 15.1.6's `_` row, 14.6.1), stores nothing. Where a `let`
    // binding stands, `held` is stated well formed as a local's Type (FormInferredType, R7-M310). The positions keep the Types their layer
    // step selected, before the opening.
    // Linear in distinct parts; never a region per position (identical parts merge, R8-M56) or per binding (two bindings of one variable
    // would differ, 14.8.3).
    private void FormBindingTypes(PatternPlan plan, Koto construct, Koto subject, BoundType? held)
    {
        var opening = new HeldOpening(this, construct, subject);
        var declares = false;
        if (held is not null)
        {
            var visit = this.visitedParts.Begin(this.storageVersion);
            try
            {
                for (var i = 0; i < plan.PositionStorage.Count; i++)
                {
                    if (plan.PositionStorage[i] is { BodySymbol: not null, Source: var source } position && !IsMutableDeclaration(source) &&
                        source is not IdentifierNameKoto { IdentifierName: "_" })
                    {
                        declares = true;
                        opening.Store(position.Dependency);
                        opening.Store(position.SelectedType!, visit);
                    }
                }
            }
            finally
            {
                this.visitedParts.End(visit);
            }
        }

        opening.Begin();
        try
        {
            if (declares)
            {
                var opened = this.FormInferredType(opening.Part(held!, OriginVariance.Covariant), construct, subject);
                _ = !opening.Opened || this.CheckTypeUse(held!, opened, subject, OriginVariance.Covariant, out _);
            }

            for (var i = 0; i < plan.PositionStorage.Count; i++)
            {
                if (plan.PositionStorage[i] is not { BodySymbol: { } symbol } position)
                {
                    continue;
                }

                var selected = opening.Part(position.SelectedType!, OriginVariance.Covariant);
                var dependency = position.Dependency is { } reached ? opening.Origin(reached, OriginVariance.Covariant) : null;
                var shared = position.AccessMode == PatternAccessMode.Shared;
                var borrow = position.Parent >= 0 && plan.PositionStorage[position.Parent].Kind == BoundPatternKind.Cast
                    ? shared ? SemanticsKind.ObjRef : SemanticsKind.ObjUniq // The object below the handle.
                    : shared ? SemanticsKind.Ref : SemanticsKind.Uniq;
                symbol.Type = this.BindingTypeOf(selected, new(position.AccessMode, dependency, position.OwnedPart), borrow, position.Source);
                if (position.CandidateSymbol is { } candidate)
                {
                    var candidateOrigin = this.OriginAtom(CandidateOriginBinder(candidate), OriginKind.Projection, candidate.Slot);
                    var whole = position.Parent < 0 && position.MatchedType?.SafeReferent is { } matchedReferent ? opening.Part(matchedReferent, OriginVariance.Covariant) : null;
                    candidate.Type = this.types.Intern(BoundTypeKind.Semantics, null, SemanticsKind.Ref, [whole ?? selected], origin: candidateOrigin);
                }
            }
        }
        finally
        {
            opening.End();
        }
    }

    // SPEC 15.1.6: a binding reached with shared or exclusive access borrows the Place its step selected, which its access alone decides
    // (AcquireBinding reads no Copy proof for it): it is acquired where its plan's Patterns are bound. Check acquires every binding again,
    // the owned ones by AcquireBinding's rule.
    private void AcquireReferenceBindings(PatternPlan plan)
    {
        for (var i = 0; i < plan.PositionStorage.Count; i++)
        {
            if (plan.PositionStorage[i] is { Kind: BoundPatternKind.Binding, AccessMode: not PatternAccessMode.Owned })
            {
                this.AcquireBinding(plan, i);
            }
        }
    }

    private void CalculateMatchCoverage(PatternPlan plan, BoundType? subject)
    {
        // A failed Subject leaves the coverage Pending; an Invalid plan's is Invalid.
        if (subject is null || plan.Invalid)
        {
            plan.Coverage = new(plan.Invalid ? MatchCoverageState.Invalid : MatchCoverageState.Pending);
            return;
        }

        foreach (var arm in plan.ArmStorage)
        {
            if (arm.Syntax.Guard is null)
            {
                plan.UnguardedPatterns.Add(arm.Pattern);
            }
        }

        plan.Coverage = Cover(CollectionsMarshal.AsSpan(plan.PositionStorage), BelowSubjectLayers(subject), CollectionsMarshal.AsSpan(plan.UnguardedPatterns), null);
    }

    // Completes what BindPattern left unvisited: Unit, or resting on the nearest failure above it, a failed position or the failure it
    // starts from, the failed Subject, a Case leaf's unread payload Pattern or, at that Pattern itself, its payload's failed declared
    // Type (RestOnFailure). SPEC 23.1.2 (R7-M145): a qualified Case Pattern resting there whose qualifier names no enum (CaseQualifier,
    // which reads no matched Type) failed on its own: it keeps the record a bound position gives it, and its parts rest on it. Under
    // such a failure the plan is already Invalid or its Subject failed, so the marker leaves the plan.
    private sealed class PatternMarker(Binding binding) : KotoVisitor
    {
        private Koto? failure;
        private BindingScope? scope;

        // Restores what it set: CaseQualifier is the walk's one call out (a path walk, which may query a declaration).
        public void Mark(Koto pattern, Koto? failure, BindingScope scope)
        {
            var (outerFailure, outerScope) = (this.failure, this.scope);
            (this.failure, this.scope) = (failure, scope);
            this.Visit(pattern);
            (this.failure, this.scope) = (outerFailure, outerScope);
        }

        public override void Visit(Koto node)
        {
            var outer = this.failure;
            if (HirTables.State(node) == BindingState.Unvisited)
            {
                if (outer is null)
                {
                    CompletePatternSyntax(node);
                }
                else if (node is SyntaxFormKoto { Akind: KotoKind.CasePattern } pattern && pattern.Operands[0] is MemberAccessKoto member &&
                    binding.CaseQualifier(member, this.scope!) is null)
                {
                    binding.Record(node, BindingRequirement.InvalidPattern, []);
                    this.failure = node;
                }
                else
                {
                    binding.RestOnFailure(node, outer);
                }
            }
            else if (binding.RecordedFailure(node) != BindingRequirement.None)
            {
                this.failure = node;
            }

            node.VisitChildren(this);
            this.failure = outer;
        }
    }

    /// <summary>The `matches` family's one accessor (DECISIONS BU-220): a pass family, the plan of each match the pass indexed (the plan
    /// matchPlans keeps for it), in the match's module's NodeColumns at its SyntaxId; absent after a pass until the column's first write.
    /// Its members keep the names its readers use.</summary>
    private readonly struct MatchRows(Binding binding)
    {
        internal FamilyRows<PatternPlan?> Values => new(binding, static (table, b) => HirTables.In(table).Families.Matches.Enumerate(b));

        internal PatternPlan this[Koto construct] => this.TryGetValue(construct, out var plan) ? plan : throw new KeyNotFoundException($"`{construct}` was not indexed in this pass.");

        internal void Add(Koto construct, PatternPlan plan)
        {
            ref var row = ref HirTables.Of(construct).Families.Matches.Ref(construct.SyntaxId, binding);
            row = row is null ? plan : throw new ArgumentException($"`{construct}` was already indexed in this pass.", nameof(construct));
        }

        internal bool ContainsKey(Koto construct) => this.TryGetValue(construct, out _);

        internal bool TryGetValue(Koto construct, [NotNullWhen(true)] out PatternPlan? plan)
            => (plan = construct.SyntaxOwner is { } table ? HirTables.In(table).Families.Matches.Get(construct.SyntaxId, binding) : null) is not null;
    }

    /// <summary>The `matchPlans` family's one accessor (DECISIONS BU-220): a kept family, the plan object a match keeps across rebinds (each
    /// pass resets it, ResetMatches, and a match the pass did not index drops it, PruneMatchPlans), in the match's module's
    /// NodeColumns at its SyntaxId. Its members keep the names its readers use.</summary>
    private readonly struct MatchPlanRows(Binding binding)
    {
        internal FamilyRows<PatternPlan?> Values => new(binding, static (table, _) => HirTables.In(table).Families.MatchPlans.Enumerate());

        internal void Add(Koto construct, PatternPlan plan)
        {
            ref var row = ref HirTables.Of(construct).Families.MatchPlans.Ref(construct.SyntaxId);
            row = row is null ? plan : throw new ArgumentException($"`{construct}` already keeps a plan.", nameof(construct));
        }

        internal void Remove(Koto construct) => HirTables.Of(construct).Families.MatchPlans.Ref(construct.SyntaxId) = null;

        internal bool TryGetValue(Koto construct, [NotNullWhen(true)] out PatternPlan? plan)
            => (plan = construct.SyntaxOwner is { } table ? HirTables.In(table).Families.MatchPlans.Get(construct.SyntaxId) : null) is not null;
    }

    /// <summary>The pattern nodes' and guard scopes' one accessor (DECISIONS BU-220): a kept family, whether the latest run of a node's pass
    /// indexed it as a pattern node (the index walk's Pattern context) or a guard scope, the scope of a condition that names a term included
    /// (PushCondition), a `(Pattern, Guard)` row in the node's module's
    /// NodeColumns at its SyntaxId (the two sets the pass's part held, one row by the key's two slots). The pass's reset copies its
    /// modules' rows into the part's previous-run lists, which its prune steps compare with the new run's, and empties them
    /// (ResetMatches); so a pass prunes against its own previous run and never removes a scope another pass indexed.</summary>
    private readonly struct IndexedPatternRows(Binding binding)
    {
        internal FamilyRows<(bool Pattern, bool Guard)> Values => new(binding, static (table, _) => HirTables.In(table).Families.IndexedPatterns.Enumerate());

        internal (bool Pattern, bool Guard) this[Koto node] => node.SyntaxOwner is { } table ? HirTables.In(table).Families.IndexedPatterns.Get(node.SyntaxId) : default;

        internal void AddPattern(Koto node) => HirTables.Of(node).Families.IndexedPatterns.Ref(node.SyntaxId).Pattern = true;

        internal void AddGuard(Koto guard) => HirTables.Of(guard).Families.IndexedPatterns.Ref(guard.SyntaxId).Guard = true;

        // Over the running pass's modules.
        internal void Empty()
        {
            for (var i = 0; i < binding.pass.Count; i++)
            {
                HirTables.In(binding.pass[i].Syntax).Families.IndexedPatterns.Empty();
            }
        }
    }

    // HeldOpening's Origin of each atom of a meet, at the meet's row.
    private readonly ref struct HeldOperandImage(ref HeldOpening opening, OriginVariance row) : IOriginImage
    {
        private readonly ref HeldOpening opening = ref opening;

        public BoundOrigin Of(BoundOrigin atom) => this.opening.Origin(atom, row);
    }

    // FormBindingTypes' opening of a held value: the open variables the standing `let` positions store (Store; none: the identity), each
    // one region of `construct`, slot -2 on, valued at the variable; each distinct part rebuilt once (Query, its rewrittenParts query); an
    // intersection's operands each so, met again; any other Origin unchanged.
    private struct HeldOpening(Binding binding, Koto construct, Koto subject) : IPartRewrite
    {
        private HashSet<BoundOrigin>? variables; // Allocated at the first stored variable.
        private Dictionary<BoundOrigin, BoundOrigin>? regions; // Allocated at the first region.
        private uint query;
        private int slot = -2;

        internal readonly bool Opened => this.regions is not null; // Whether a region stands for a variable.

        public BoundOrigin Origin(BoundOrigin origin, OriginVariance row, int place = -1)
        {
            if (this.variables is null)
            {
                return origin;
            }

            if (origin.Kind == OriginKind.Intersection)
            {
                var operands = new HeldOperandImage(ref this, row);
                return binding.MeetImage(origin, ref operands, out _);
            }

            if (!this.variables.Contains(origin))
            {
                return origin;
            }

            this.regions ??= new(ReferenceEqualityComparer.Instance);
            if (!this.regions.TryGetValue(origin, out var region))
            {
                this.regions[origin] = region = binding.ValuedRegion(construct, this.slot--, RegionRow.Of(row), origin, subject);
            }

            return region;
        }

        public BoundType Part(BoundType current, OriginVariance variance, in PartSite at = default)
        {
            if (this.variables is null || KeepsOrigins(current))
            {
                return current;
            }

            if (!binding.rewrittenParts.TryGet(current, this.query, out var held))
            {
                held = binding.RebuildEachPart(current, variance, ref this);
                binding.rewrittenParts.Set(current, this.query, held);
            }

            return held!;
        }

        // The variables a `let` binding stores: its dependency's and its selected part's open ones, each distinct part once (`visit`).
        internal void Store(BoundOrigin? origin)
        {
            if (origin?.Kind == OriginKind.Intersection)
            {
                for (var i = 0; i < origin.Operands.Count; i++)
                {
                    this.Store(origin.Operands[i]);
                }
            }
            else if (origin is { Open: true })
            {
                (this.variables ??= new(ReferenceEqualityComparer.Instance)).Add(origin);
            }
        }

        internal void Store(BoundType part, uint visit)
        {
            if (KeepsOrigins(part))
            {
                return;
            }

            this.Store(part.Origin);
            var parts = binding.PartsOf(part);
            for (var i = 0; i < parts.Origins.Count; i++)
            {
                this.Store(parts.Origins[i]);
            }

            for (var i = 0; i < parts.Types.Count; i++)
            {
                if (binding.FirstVisit(parts.Types[i], visit))
                {
                    this.Store(parts.Types[i], visit);
                }
            }
        }

        // The rewrittenParts query of the regions' rebuilt parts, where a variable is stored.
        internal void Begin() => this.query = this.variables is null ? 0 : binding.rewrittenParts.Begin(binding.storageVersion);

        internal readonly void End()
        {
            if (this.query != 0)
            {
                binding.rewrittenParts.End(this.query);
            }
        }

        // A Function, Function Item or Type Parameter part is a contract and keeps its own Origins.
        private static bool KeepsOrigins(BoundType part)
            => !part.CarriesOrigin || part.Kind is BoundTypeKind.Function or BoundTypeKind.FunctionItem or BoundTypeKind.Parameter;
    }
}
