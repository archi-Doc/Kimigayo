// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    private readonly List<BoundType> resultTypes = new();
    private readonly List<Koto?> resultValues = new(); // The source node of each of resultTypes (ResultCandidates), null for a formed Type.
    private StructuralCompletion? resultStructure;

    /// <summary>Gets the terminal Scalar of a chain of safe value-reference layers (SPEC 3.5.3).</summary>
    /// <param name="type">The source Type.</param>
    /// <returns>The terminal Scalar Type, or null when the chain does not end in a Scalar.</returns>
    internal static BoundType? ScalarReferent(BoundType? type)
    {
        if (type?.SafeReferent is null)
        {
            return null;
        }

        var terminal = ComparisonReferent(type);
        return terminal.IsScalar ? terminal : null;
    }

    /// <summary>Gets the result a function's or accessor's Block body must deliver: the written result, else the bound contract; Unit
    /// for a discarded body and a setter (SPEC 7.1, 11.3).</summary>
    /// <param name="boundary">The function or accessor.</param>
    /// <returns>The result Type, or null while Binding has not resolved it.</returns>
    internal static BoundType? DeclaredResult(Koto boundary) => boundary switch
    {
        FunctionKoto { ReturnType: { } written } when HirTables.State(written) == BindingState.Resolved => HirTables.TypeOf(written),
        FunctionKoto function => DiscardsFunctionBody(function) ? BoundType.Unit : HirTables.Symbol(function)?.Type,
        PropertyAccessorKoto { AccessorKind: PropertyAccessorKind.Set } => BoundType.Unit,
        PropertyAccessorKoto { ReturnType: { } written } when HirTables.State(written) == BindingState.Resolved => HirTables.TypeOf(written),
        PropertyAccessorKoto { Parent: PropertyKoto property } when HirTables.State(property) == BindingState.Resolved => HirTables.TypeOf(property),
        PropertyAccessorKoto accessor => (accessor.ReturnType is { } returnType ? HirTables.TypeOf(returnType) : null) ?? HirTables.TypeOf(accessor),
        _ => null,
    };

    // SPEC 14.9.2 step 2, 15.6.1 (R7-P7b-2 STOP 8 N4): the failure of several comparisons, independent of their order: Shape over any
    // other kind, Limit under every one (a total order; equal ranks by enum value).
    internal static ComparisonFailureKind JoinFailure(ComparisonFailureKind a, ComparisonFailureKind b)
        => (FailureRank(a), a).CompareTo((FailureRank(b), b)) >= 0 ? a : b;

    /// <summary>Selects the result Type that every supplied Type fits, independently of source order (SPEC 14.9.2).</summary>
    /// <param name="types">The non-Never source Types, a scratch list formed in place.</param>
    /// <param name="scope">The join's view, which forms the sources and supplies read-Type Constraints.</param>
    /// <param name="site">The place, at the site of the judgment that needs the answer (PlaceSite).</param>
    /// <param name="failure">The join's failure where no single supplied Type accepts all sources, else None (SPEC 14.9.2 step 2,
    /// 15.6.1): Shape where a source's structural part differs from the first source's, else the kind of the walk over them.</param>
    /// <returns>The common Type, or null when none is supplied or the sources conflict.</returns>
    internal BoundType? SelectCommonType(List<BoundType> types, BindingScope scope, PlaceSite site, out ComparisonFailureKind failure)
    {
        failure = ComparisonFailureKind.None;
        var same = true; // SPEC 13.5.5: the common Type keeps the pair layers that every source writes; sources of two forms meet as read (ReadLayers).
        for (var i = 1; same && i < types.Count; i++)
        {
            same = this.SameLayers(types[0], types[i]);
        }

        for (var i = 0; i < types.Count; i++)
        {
            types[i] = this.ClassForm(same ? types[i] : this.ReadLayers(types[i], scope), scope, out _); // SPEC 8.2.3, 14.9.2 step 2: the sources meet in their classes' form in the join's view ((ii); PLAN G1226)
        }

        // SPEC 14.9.2 step 2, 15.3.6, 15.8.2 (PLAN G2267): where a source names an Origin without a candidate, which fits every Origin and is
        // fitted by none, the common Type's Origins are their candidates over every source (PlaceCommonType), so the first Type that all fit
        // stands only where that fold forms none (a contravariant difference); an anonymous function's result alike (the function is the part).
        var (accepted, folds) = ((BoundType?)null, types.Count > 1 && this.NamesCandidateless(types));
        for (var i = 0; i < types.Count && accepted is null; i++)
        {
            var candidate = types[i];
            var fitsAll = true;
            for (var j = 0; j < types.Count && fitsAll; j++)
            {
                fitsAll = this.IsSubtype(types[j], candidate);
            }

            if (fitsAll && !folds)
            {
                return candidate;
            }

            accepted = fitsAll ? candidate : null;
        }

        // SPEC 3.5.3, 14.9.2: sources that differ only in safe reference layers over one read Type unify to that Type,
        // and each reference source is value-read. Sources with the same layers keep the borrow rule below.
        if (accepted is null && this.ReadTypeUnification(types, scope, site.Site) is { } scalar)
        {
            return scalar;
        }

        // SPEC 14.9.2 step 2, 4.3.1 Places (PLAN G758, G443's Origins half for sources that differ in Origins alone): their common Type
        // meets the Origins as a place's variables (PlaceCommonType, PLAN G1379), a pair layer's slot included, and joins differing raw
        // Origins unstated: each source's fit to it forms its relations with that source's premises; a contravariant difference is Limit,
        // the located Unsupported_Kd, at nobody's place alone (PlaceCandidate). This does not search common bases or change variance. The failure (R7-P7b-2 STOP 8 §1) is Shape
        // exactly where a source's structural part differs from the first source's (SPEC 15.6.1, SameStructuralPart, symmetric, so
        // independent of order); otherwise the one of the walk over them.
        types.RemoveAll(static type => ReferenceEquals(type, BoundType.Never));
        var difference = default(ComparisonFailure);
        var common = types.Count == 0 ? null : this.PlaceCommonType(CollectionsMarshal.AsSpan(types), site, out difference);
        if (common is null && accepted is null)
        {
            // No common base is searched; unrelated sources require an annotation.
            failure = difference.Kind;
            foreach (var type in types)
            {
                failure = this.SameStructuralPart(types[0], type) ? failure : ComparisonFailureKind.Shape;
            }
        }

        return common ?? accepted;
    }

    /// <summary>Gets whether Binding inferred Unit for a result target that no declaration, construct rule or expected Type
    /// fixed (SPEC 17.5.2): its result context's Inferred, for every target (DECISIONS BU-275). A Closure has one only where its latest
    /// binding bound its body with no fixed result (BindClosureBody; BindClosure removes a previous binding's).</summary>
    /// <param name="target">A function, do or selection.</param>
    /// <returns>Whether the target's final result is that inferred Unit: a function's is its signature's result, not its value.</returns>
    internal bool InfersUnit(Koto target)
        => this.resultContexts.TryGetValue(target, out var context) && context.Inferred && HirTables.State(target) == BindingState.Resolved &&
            ReferenceEquals(target is FunctionKoto function ? HirTables.Symbol(function)?.Type : HirTables.TypeOf(target), BoundType.Unit);

    // JoinFailure's rank (SPEC 14.9.2 step 2): Shape, the structural part (15.6.1), is the only Type mismatch and outranks every kind.
    private static int FailureRank(ComparisonFailureKind kind) => kind switch
    {
        ComparisonFailureKind.None => 0,
        ComparisonFailureKind.Limit => 1,
        ComparisonFailureKind.Shape => 3,
        _ => 2,
    };

    // SPEC 14.5.2, 14.9.1 (DECISIONS BU-101): the construct a transfer goes to (TransferTarget), which the jump binding writes
    // to the jump's target row. A null row is a jump the HIR lints record as invalid (rows 9-10), or the verification whose message it
    // leaves: it supplies no result source and its operand has no expected Type, and no transfer is built from it.
    private static Koto? BindTransferTarget(JumpKoto jump)
    {
        var target = TransferTarget(jump);
        HirTables.WriteJumpTarget(jump, target);
        return target;
    }

    // SPEC 12.3.1, 14.9.2: the position fixes every source's Target Result Type, even with omitted Origins; their fits collect
    // the bounds resolved by LocalOrigins. A discard position and while/for fix Unit.
    private static BoundType? ResultExpectation(Koto target, BoundType? expected)
    {
        if ((target is not FunctionKoto && !IsValueContext(target)) || target is WhileKoto or ForKoto)
        {
            return BoundType.Unit;
        }

        return expected;
    }

    // SPEC 14.5.2, 14.9.2 step 1, 17.3: the Type a transfer's operand is checked against when it binds: a function's fixed result, an
    // accessor's, Unit at an iteration or a deferred block, else its target's result context's Target; null while an anonymous function's
    // or a join's result is inferred. The JumpKoto binding and a try's failure return (Binding.Try) read it, as
    // the body's view forms it (BodyForm, SPEC 8.2.3): a published result keeps its projection as written.
    private BoundType? ResultTypeOf(Koto? target, ResultContext? context, BindingScope scope)
    {
        var result = target switch
        {
            FunctionKoto f => this.symbols.GetValueOrDefault(f)?.Type,
            PropertyAccessorKoto a => Accessor(a).Result,
            ForKoto or WhileKoto or DeferredBlockKoto => BoundType.Unit,
            _ => context?.Target,
        };
        return result is null ? null : this.BodyForm(result, scope);
    }

    // SPEC 14.9.2 step 2, 15.6.1: the record of a join that forms no Type, by its failure's kind (JoinFailure): the Limit, a contravariant
    // difference at nobody's place (PlaceCandidate), is the located Unsupported_Kd, any other kind a Type mismatch. A guessed form's rests on what it was guessed over (GuessedInput).
    private BoundType? FailJoin(Koto at, ComparisonFailureKind kind)
        => this.Record(
            at,
            kind == ComparisonFailureKind.Limit ? BindingRequirement.Unsupported : BindingRequirement.TypeMismatch,
            GuessedInput(at) is { } guess ? [this.Cause(guess)] : []);

    // SPEC 10.5.1, 14.9.2 steps 1-3, 4.3 (DECISIONS BU-43, BU-78, R7-M212, R7-M221; F's ruling 46): whether a join that is no conflict
    // waits for the Type a later decider fixes: a typed one holding a failed source, under its call's argument probe; or one whose
    // results hold a part awaiting its classification (AwaitsCall, of any kind: ArgFlow ruling 190, R7-M212), which is checked and
    // completed at step 1's Type or at the step-2 Type of the tree it is flattened into, never at its own typed sources' alone. The
    // probe's own join waits for its call (ClassifiedByCall, which records it first); a nested one for its result target where that
    // target decides later (DecidesLater: its call, or an enclosing join that collects without a Target Result Type), which reads its
    // typed parts. A collecting literal's root is such a decider: it reads its parts (FormPlaces, SPEC 4.3.1).
    private bool WaitsForItsCall(Koto node, ResultContext context, bool awaiting)
        => context.HasTyped && context.Cause is not null ? (this.ClassifiedByCall(node, context) || (this.UnderArgumentProbe(node) && this.DecidedLater(node)))
            : awaiting && this.HoldsPartAwaitingCall(node) && (this.ClassifiedByCall(node, context) || this.DecidedLater(node, context));

    // SPEC 14.9.2: result sources whose reference layers over one read Type differ in number or kind unify to that Type;
    // sources with the same layers keep the ordinary common-borrow rule.
    private BoundType? ReadTypeUnification(List<BoundType> types, BindingScope scope, QuerySite site)
    {
        BoundType? scalar = null;
        var differ = false;
        for (var i = 0; i < types.Count; i++)
        {
            var terminal = types[i];
            var first = types[0];
            while (terminal.SafeReferent is { } referent)
            {
                differ |= first is not { Kind: BoundTypeKind.Semantics, Components.Count: 1 } || first.Semantics != terminal.Semantics;
                terminal = referent;
                first = first is { Kind: BoundTypeKind.Semantics, Components.Count: 1 } ? first.Components[0] : first;
            }

            differ |= first.SafeReferent is not null;
            if ((scalar is not null && !ReferenceEquals(scalar, terminal)) ||
                (!terminal.IsScalar && !this.IsReadType(terminal, scope, site)))
            {
                return null;
            }

            scalar = terminal;
        }

        return differ ? scalar : null;
    }

    // SPEC 3.5.3, 14.9.2 step 2: beside literal sources, the typed sources' common Type `common` ending in a read Type through safe
    // reference layers gives that read Type: the literals are literals of it and the reference sources supply it by a value read. Every
    // formation with literal sources reads it: a join's own sources at step 2 (DecideResult) and a position's parts (PositionType).
    private BoundType? BesideLiterals(BoundType? common, BindingScope scope, QuerySite site)
        => common is not null && this.ReadTypeReferent(common, scope, site) is { } terminal ? terminal : common;

    private ResultContext BeginResult(Koto target, BindingScope scope, BoundType? expected, bool deferEvidence = false)
    {
        expected = ResultExpectation(target, expected);
        var context = this.RentResult();
        context.Position = this.ValuePosition(target, expected);
        context.SetTarget(context.Position is null ? expected : null);
        context.Inferred = expected is null;
        this.resultContexts[target] = context;
        if (context.Target is null && !deferEvidence)
        {
            this.BeginSources(target, scope, context);
        }

        return context;
    }

    private void AddBodyResult(Koto body, ResultContext context, StructuralCompletion structural)
    {
        var item = body is CodeBlockKoto { IsExpressionBody: true } block ? block.Items[0] : body;
        if (KotoHelper.IsBodyExpression(item) && IsValueContext(item))
        {
            this.AddSource(context, body, this.SuppliedType(item));
        }
        else if (structural.CanComplete(body))
        {
            // DIAGNOSTICS §4.4, SPEC 23.1.2: the completion of a body the parser supplied is a guess: it is no Unit result, for an inferred
            // Target Result Type or a known one, and the join rests on that body.
            var guess = IsRecovery(body, out _);
            this.AddSource(context, null, guess ? null : BoundType.Unit);
            if (guess)
            {
                context.RestOn(body);
            }
        }
    }

    // SPEC 7.1, 14.9.3 (DECISIONS PD32): the structural end of a function's or accessor's Block body supplies Unit, which a declared
    // result other than Unit cannot take, so a body that can complete there is HIR lint row 12 at the body. The Final walk asks once
    // per function and accessor, with its structural completion.
    private void EndArrival(Koto owner, StructuralCompletion structural)
    {
        var body = owner switch { FunctionKoto function => function.Body, PropertyAccessorKoto accessor => accessor.Body, _ => null };
        if (body is CodeBlockKoto && DeclaredResult(owner) is { } result && !ReferenceEquals(result, BoundType.Unit) && structural.CanComplete(body))
        {
            this.lints.Add((body, LintRow.FunctionFallthrough, null));
        }
    }

    // The one structural completion of result and body checks, cleared for a new query. Its Never evidence is the bound Type.
    private StructuralCompletion ResultStructure()
    {
        var structural = this.resultStructure ??= new(this, null, static (ref NodeColumns columns) => ref columns.ResultCompletions);
        structural.Clear();
        return structural;
    }

    private BoundType? FinishResult(Koto node, ResultContext context)
    {
        if (context.ArrayFailure is { } failedEvidence)
        {
            // The bodies have still been checked for independent errors. Their join needs the shape evidence that failed.
            context.RestOn(failedEvidence);
            return this.PublishVerdict(node, context, null);
        }

        this.CollectResults(node, context);
        if (context.Position is not { } position)
        {
            return this.DecideResult(node, context);
        }

        if (!context.Inferred)
        {
            return this.DecideWaiting(node, context, position);
        }

        // SPEC 14.9.2 step 3: "directly or through a nested selection, `do` or `loop`": a source of such a join is decided with it.
        context.Wait();
        return this.CompleteUntyped(node, context);
    }

    // SPEC 14.9.1: ends a result target's collection with the sources its transfers did not add: each body's value, and the Unit of a
    // structural end.
    private void CollectResults(Koto node, ResultContext context)
    {
        var structural = this.ResultStructure();
        switch (node)
        {
            case FunctionKoto function:
                this.AddBodyResult((function.Body ?? function.ExpressionBody)!, context, structural);
                break;
            case IfKoto conditional:
                for (var i = 0; i < conditional.Branches.Count; i++)
                {
                    this.AddBodyResult(conditional.Branches[i].Body, context, structural);
                }

                if (conditional.ElseBody is { } other)
                {
                    this.AddBodyResult(other, context, structural);
                }

                break;
            case MatchKoto match:
                for (var i = 0; i < match.Arms.Count; i++)
                {
                    this.AddBodyResult(match.Arms[i].Body, context, structural);
                }

                break;
            case DoKoto scoped:
                this.AddBodyResult(scoped.Body, context, structural);
                break;
        }

        if (node is IfKoto { ElseBody: null } ||
            (node is WhileKoto loop && structural.CanComplete(loop.Condition)) ||
            (node is ForKoto iteration && structural.CanComplete(iteration.Iterable)))
        {
            this.AddSource(context, null, BoundType.Unit);
        }

        context.Collecting = false;
    }

    // SPEC 14.9.2: the Target Result Type of the collected sources, each source checked against it, and the Expression Type.
    private BoundType? DecideResult(Koto node, ResultContext context)
    {
        var (types, values) = (this.resultTypes, this.resultValues);
        types.Clear();
        values.Clear();
        var awaiting = this.ResultCandidates(context, types, values);
        // SPEC 14.9.2 step 2, 4.3.1 Places: a join none of whose sources supplies a candidate, one that holds a whole (Whole), or one whose
        // waiting nested joins hold a typed part (HoldsTypedJoin: its own typed sources are then not all of its tree's), is formed at its
        // root over its flattened parts (AwaitsByParts), a nested one waiting for that root or its call.
        if (context.Target is null && awaiting && (types.Count == 0 || context.Whole || this.HoldsTypedJoin(context)) && this.AwaitsByParts(node, context, types))
        {
            return this.CompleteUntyped(node, context); // SPEC 14.9.2: nested results propagate the same way; its position decides its Type.
        }

        var suppliedValue = types.Count > 0 || awaiting;
        var common = context.Target;
        if (common is not null && types.Count > 0 && HasArrayLengthHole(common))
        {
            common = this.CompleteArrayExpectation(common, types[0]);
        }

        BoundType? failed = null;
        var failure = default(ComparisonFailure);
        var conflict = ComparisonFailureKind.None;
        if (common is null)
        {
            // SPEC 14.9.2 step 2 (R7-M212): the typed sources' common Type, beside literal sources the read Type it ends in, as every
            // formation with literal sources reads it (BesideLiterals).
            var scope = this.ConstraintScope(node);
            common = this.SelectCommonType(types, scope, PlaceAt(node), out conflict);
            common = context.HasLiteral ? this.BesideLiterals(common, scope, node) : common;
        }
        else
        {
            // SPEC 15.6.1, 14.9: each result source fits the expected Type, its Origin positions rows of the body that A5 judges at the
            // source's value, the value that supplies the fit's longer end (the use-site fit; R7-O1; H11b D5), a structural Unit at the
            // join; the first that does not fit otherwise is the explained one. A region on either side leaves rows, a regional target its
            // source edges too.
            for (var i = 0; i < types.Count; i++)
            {
                ComparisonFailure fit;
                var value = values[i] ?? node;
                if (!this.FitsValueAt(types[i], common, value, out fit))
                {
                    context.Conflict(fit.Kind);
                    if (failed is null)
                    {
                        (failed, failure) = (types[i], fit);
                    }
                }
            }
        }

        // SPEC 10.5.1, 23.1.2: a typed join fixes no complete Type without its call when its typed parts have no common Type (U1.6g
        // (a)) or, holding a typed part (HasTyped), it holds a failed source (G368 (1), DECISIONS BU-78 as amended), or its results hold
        // a part awaiting its call (AwaitsCall; R7-M212); under its call's argument probe it waits: its call classifies it and binds it
        // at the selected candidate's Type, and a nested one waits for a result target that decides later (DecidesLater).
        if (conflict != ComparisonFailureKind.None ? this.ConflictWaits(node) : this.WaitsForItsCall(node, context, awaiting))
        {
            context.Wait();

            // SPEC 23.1.2: until its call decides it, a join that holds a failed source rests on that source's cause, a typed nested one's too.
            return this.CompleteUntyped(node, context);
        }

        if (conflict != ComparisonFailureKind.None)
        {
            context.Conflict(conflict);
        }
        else if (awaiting && context.Target is null && context.Position is null && common is not null && IsBareAcquisitionPosition(node) && this.OneValueAt(node, common))
        {
            // SPEC 14.9.2 step 3: the Target Result Type that step 2 found is as a declared one of a position that acquires the join: one
            // value of it, decided as at a declared Type and adapted so (BindAndAdaptNode, FoundPosition). A consumer with an operation of
            // its own on the join (an operand, `@ref`) has no such position: HIR keeps one operation for one node.
            return this.DecideWaiting(node, context, common);
        }

        // SPEC 14.9.2 steps 3 and 4: each source that awaits its position takes the Target Result Type, by its late Type (no Never
        // fitting); step 2's Type, which the join forms after its sources were bound at none, is formed over the waited ones too (BindWaited),
        // and every bound source takes it as well, by its late adaptation (a reference source value-read, 3.5.3; R7-M212).
        if ((awaiting || context.Target is null) && common is not null)
        {
            common = this.BindWaited(node, context, common);
            if (this.FitSources(node, context, common) is { } misfit)
            {
                context.Conflict(ComparisonFailureKind.Shape);
                failed ??= misfit;
            }
        }

        types.Clear();
        values.Clear();
        if (failed is not null && common is not null)
        {
            return this.FailMismatch(node, node, failed, common, failure); // A Conflict by a source's misfit, which explains it.
        }

        context.DecideRest();
        BoundType? type = null; // None while a source waits for its call (Pending).
        if (context.Outcome == JoinOutcome.Dependent)
        {
            // SPEC 14.9.2, 23.1.2 (DECISIONS BU-79): a Dependent join keeps its Outcome and has no record; where a source supplied a
            // candidate and none pends, it completes with its formed Type, which its consumers check, unless that Type holds an open mark
            // (BU-240) or would make it a Never value (IsNeverValue: the Expression Type is Never only when every source is, which its
            // failed part is not known to be); otherwise it rests on its cause.
            type = suppliedValue && common is { ContainsOpen: false } && !this.IsNeverValue(node, common) && !context.Pending ? common : null;
        }
        else if (context.Outcome != JoinOutcome.Conflict && !context.Pending)
        {
            context.Outcome = JoinOutcome.Decided;
            var completion = node is FunctionKoto function ? (function.Body ?? function.ExpressionBody)! : node;
            type = !suppliedValue && !this.ResultStructure().CanComplete(completion) ? BoundType.Never : common;
        }

        return this.PublishVerdict(node, context, type);
    }

    // SPEC 14.9.2, 23.1.2: publishes a join's verdict at its node: its own conflict's record, else the Type it formed (`type`), else its rest
    // on its cause (RestOn), or no Type while it has none (Pending). SPEC 14.8.4: a match that is not exhaustive has judged its result
    // sources as any join does and publishes no Type, an enclosing join reading it as a source with none yet (Pending), and no rest: a join
    // that rests has its sources bound again at its position's Type (DecideWaiting), and these were judged at the Type of their own join.
    // Its own conflict is not withheld: the coverage reads the Patterns and the join the sources, two independent failures at one node.
    private BoundType? PublishVerdict(Koto node, ResultContext context, BoundType? type)
    {
        if (context.Outcome == JoinOutcome.Conflict)
        {
            return this.FailJoin(node, context.ConflictKind);
        }

        if (node is MatchKoto match && PatternPlan.Of(this, match) is { Coverage.State: MatchCoverageState.NonExhaustive })
        {
            context.Withhold();
            return this.CompleteUntyped(node);
        }

        return this.EndPlace(node, type) is { } formed ? Complete(node, formed) : this.CompleteUntyped(node, context);
    }

    // SPEC 23.1.2 (rule W): a result target's end without a Type: it rests on its cause, else on its first failed source. A join's cause
    // replaces the source that it waited for before (DecideWaiting); a function that rests already, as on its capture, keeps that rest.
    private BoundType? CompleteUntyped(Koto node, ResultContext context)
        => context.Cause is { } cause && !(node is FunctionKoto && this.FailureReported(node)) ? this.CompleteDependent(node, cause)
            : this.CompleteUntyped(node, CollectionsMarshal.AsSpan(context.SourceNodes));
}
