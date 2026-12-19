// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// A Closure's inferred result as its signature publishes it (SPEC 15.8.2, 15.6.1, 15.6.5, 23.1; DECISIONS R4-M126 P8, R4-M152).
// - Responsibility: PublishedResult, the inferred result once the Closure is classified: each Origin position the meet of its admissible
//   sources, its receiver resolved (`env_i -> ρ` under a borrowed receiver, `ρ -> static` under `owner/Self`, ResolveReceiver), a
//   source the body formed left out (FormedIn: a local, a parameter's own storage, a temporary, an environment binding the call consumes,
//   a raw anchor, whose own recorded sources are the position's too), an Unbound source as it is, the Closure's call result where a
//   source was left out and the kept ones are no judged end (none remains, or an Unbound one does: R7-M277), and a region of the body
//   without a value by the variance of its occurrences in the published Type (NameResultRegions; PLAN G1982): an Origin parameter of the
//   signature, which each call solves (OriginKind.Parameter, its binder the literal), its strongest fixed lower end where it is invariant and
//   has one, or, contravariant alone or with no such end among several, a fixed Origin with no premise; FitResultSources, each returned
//   value fitted to it in the Closure's body, so a left-out source is Refuted at the returned value, A5's record (R7-O1); CallResultOrigin,
//   the call result, the parameter of a position whose source was left out; PublishedBound, what a literal inside a local's initializer
//   gives an Origin that the initializer omits.
// - Inputs: the result Type with its own body's regions resolved (ResolveLocalResultOrigins), the classified receiver, the Closure's body and
//   its result context's sources.
// - Outputs: the published Type; the parameters it declares (FunctionKoto.Origins, BoundClosure.ResultRegions); the fits' rows and records,
//   through the binding-time fit (FitsValueAt; its Origin positions are rows A5 judges, R7-O1).
// - Invariants: an admissible source stays, so its fit holds by the meet law; a region of the Closure's body is no source itself, publishes
//   one Origin at every position that names it, and the fit of a value whose Type names it relates it to that Origin (FittedPart; SPEC
//   15.8.2, 15.6.5; DECISIONS R7-M311); `static` is published only as a source's value; a Function Type component keeps its Origins, its own
//   per-call ones and, still, a region of the body inside it (PLAN G1982's Function Type piece); a source with no Origin is never fitted.
// - Prohibitions: no record but a fit's; no judgment of a relation outside a fit; no second resolution of local regions.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // The literal whose inferred result PublishedResult is publishing, which alone declares its call result's parameter (CallResultOrigin).
    private FunctionKoto? publishingResult;

    // SPEC 15.8.2, 23.1 (PLAN G1982): whether a Closure's inferred result declares `origin`: a parameter of its signature (a literal writes no
    // Origin name of its own, so it has no other), its fixed Origin with no premise (FixedResultOrigin) or the call result atom.
    private static bool DeclaredByResult(BoundOrigin origin)
        => origin is { Kind: OriginKind.Parameter or OriginKind.ConstraintSet, Binder: FunctionKoto { IsAnonymous: true } } ||
            RoleOf(origin) == ProjectionRole.CallResult;

    // SPEC 15.8.2, 15.6.5: the inferred result a classified Closure publishes, each Origin by PublishedOrigin, once it is decided what the
    // result publishes for each region of the body (NameResultRegions, GroupResultParameters). A part's result depends on the part alone, so
    // each distinct part is rewritten once per call (rewrittenParts; DECISIONS BU-19, PLAN G309).
    private BoundType PublishedResult(FunctionKoto function, ExecutableBody body, BoundType type)
    {
        var plan = HirTables.ClosureStorage(function)!;
        plan.ResetResult();
        function.SetOrigins(plan.ResultOrigins);
        var query = this.visitedParts.Begin(this.storageVersion);
        try
        {
            this.NameResultRegions(function, plan, body, type, type, query);
        }
        finally
        {
            this.visitedParts.End(query);
        }

        this.GroupResultParameters(plan);
        var saved = this.publishingResult;
        this.publishingResult = function;
        query = this.rewrittenParts.Begin(this.storageVersion);
        try
        {
            return this.PublishedParts(function, body, type, query);
        }
        finally
        {
            this.rewrittenParts.End(query);
            this.publishingResult = saved;
        }
    }

    // SPEC 15.8.2, 15.3.6, 15.3.5 (PLAN G1982): each region of the body that a position of `type`, a part of the published Type `root`, names,
    // whole or as a meet's operand, as the position reads it (ResultReading), in first-occurrence order, with what the result publishes for
    // it at every position, by the variance of its occurrences in the whole Type (OccurrenceVariance):
    // - contravariant alone: the fixed Origin with no premise (FixedResultOrigin);
    // - invariant: its strongest lower end where that is fixed (15.3.6's invariant row, read from its lower bounds; PublishedLowerEnd), else that
    //   Origin. Temporary for a region with no fixed or finite lower end, which is the next row's: until PLAN G2664 lands, what a callee writes
    //   through such a value is lost at its caller, so no argument but one at `static` may reach it (removal: PLAN G1982);
    // - covariant: an Origin parameter of the signature, which each call solves.
    // The fixed Origin with no premise that another Closure's result published, named by a value of this one, stays itself, and is as much
    // an Origin of this inferred result (15.8.2; BoundClosure.Fixes).
    // It visits the parts that PublishedParts publishes, each distinct one once per query.
    private void NameResultRegions(FunctionKoto function, BoundClosure plan, ExecutableBody body, BoundType root, BoundType type, uint query)
    {
        if (!type.CarriesAnyOrigin || type.Kind == BoundTypeKind.Function || !this.FirstVisit(type, query))
        {
            return;
        }

        var parts = this.PartsOf(type);
        for (var i = type.Origin is null ? 0 : -1; i < parts.Origins.Count; i++)
        {
            var named = i < 0 ? type.Origin! : parts.Origins[i];
            for (var o = 0; o < Math.Max(named.Operands.Count, 1); o++)
            {
                Name(named.Kind == OriginKind.Intersection ? named.Operands[o] : named);
            }
        }

        for (var i = 0; i < parts.Types.Count; i++)
        {
            this.NameResultRegions(function, plan, body, root, parts.Types[i], query);
        }

        void Name(BoundOrigin node)
        {
            var read = this.ResultReading(node, body);
            for (var i = 0; i < Math.Max(read.Operands.Count, 1); i++)
            {
                var region = read.Kind == OriginKind.Intersection ? read.Operands[i] : read;
                if (plan.ResultIndex(region) >= 0)
                {
                    continue;
                }

                if (region is { Kind: OriginKind.ConstraintSet, Binder: FunctionKoto { IsAnonymous: true } })
                {
                    plan.ResultRegions.Add(new(region, region, -1));
                }
                else if (RegionIn(region, body))
                {
                    plan.ResultRegions.Add(this.OccurrenceVariance(root, node, null, this) switch
                    {
                        OriginVariance.Contravariant => new(region, this.FixedResultOrigin(function), -1),
                        OriginVariance.Invariant => new(region, this.PublishedLowerEnd(region, body) ?? this.FixedResultOrigin(function), -1),
                        _ => new(region, null, plan.ResultRegions.Count),
                    });
                }
            }
        }
    }

    // SPEC 15.8.2, 15.3.6 (PLAN G1982): the slots of the result's parameters, dense in first-occurrence order; until here each region's is its
    // own index. Regions that the body's recorded bounds relate to each other (a declared `origin a outlives b` between two calls' regions)
    // share one, so that the body's chain between them names one fixed Origin.
    private void GroupResultParameters(BoundClosure plan)
    {
        var regions = plan.ResultRegions;
        for (var i = 0; i < regions.Count; i++)
        {
            var row = regions[i].Slot < 0 ? null : this.Region(regions[i].Region);
            for (var p = 0; row is not null && p < row.Parents.Count; p++)
            {
                Join(i, row.Parents[p].Origin);
            }

            for (var t = 0; row is not null && t < row.BelowCount; t++)
            {
                Join(i, row.Below(t).Origin);
            }
        }

        for (var i = 0; i < regions.Count; i++)
        {
            if (regions[i].Slot == i)
            {
                Rename(i, plan.DeclareResultOrigin()); // at most `i`, so no later region's own index
            }
        }

        void Join(int i, BoundOrigin bound)
        {
            for (var k = 0; k < (bound.Kind == OriginKind.Intersection ? bound.Operands.Count : 1); k++)
            {
                var j = plan.ResultIndex(bound.Kind == OriginKind.Intersection ? bound.Operands[k] : bound);
                if (j >= 0 && regions[j].Slot >= 0)
                {
                    Rename(Math.Max(regions[i].Slot, regions[j].Slot), Math.Min(regions[i].Slot, regions[j].Slot));
                }
            }
        }

        void Rename(int slot, int to)
        {
            for (var i = 0; slot != to && i < regions.Count; i++)
            {
                regions[i] = regions[i].Slot == slot ? regions[i] with { Slot = to } : regions[i];
            }
        }
    }

    // What the literal's result publishes for `region`, a region of its body or the call result atom (NameResultRegions, CallResultOrigin); null
    // for one that its positions do not name.
    private BoundOrigin? ResultOrigin(FunctionKoto function, BoundOrigin region)
        => HirTables.ClosureStorage(function) is not { } plan || plan.ResultIndex(region) is not (>= 0 and var i) ? null
            : plan.ResultRegions[i].Fixed ?? this.OriginAtom(function, OriginKind.Parameter, plan.ResultRegions[i].Slot, BoundClosure.CallResult);

    // `origin` as a published position reads it: completed, its receivers resolved and its raw anchors read as their sources (AnchorSources).
    private BoundOrigin ResultReading(BoundOrigin origin, ExecutableBody body) => this.AnchorSources(this.ResolveReceiver(this.CompletedOrigin(origin)), body);

    // A component's result (PublishedResult); a leaf is cheaper to rewrite again than to record.
    private BoundType PublishedPart(FunctionKoto function, ExecutableBody body, BoundType part, uint query)
    {
        if (part.Components.Count == 0)
        {
            return this.PublishedParts(function, body, part, query);
        }

        if (!this.rewrittenParts.TryGet(part, query, out var result))
        {
            result = this.PublishedParts(function, body, part, query);
            this.rewrittenParts.Set(part, query, result);
        }

        return result!;
    }

    private BoundType PublishedParts(FunctionKoto function, ExecutableBody body, BoundType type, uint query)
    {
        if (!type.CarriesAnyOrigin || type.Kind == BoundTypeKind.Function)
        {
            return type;
        }

        var parts = this.PartsOf(type);
        var components = this.RentTypes(parts.Types.Count);
        var arguments = this.originScratch.Rent(parts.Origins.Count);
        try
        {
            var changed = false;
            for (var i = 0; i < parts.Types.Count; i++)
            {
                components[i] = this.PublishedPart(function, body, parts.Types[i], query);
                changed |= !ReferenceEquals(components[i], parts.Types[i]);
            }

            for (var i = 0; i < parts.Origins.Count; i++)
            {
                arguments[i] = this.PublishedOrigin(function, body, parts.Origins[i]);
                changed |= !ReferenceEquals(arguments[i], parts.Origins[i]);
            }

            var origin = type.Origin is { } outer ? this.PublishedOrigin(function, body, outer) : null;
            changed |= !ReferenceEquals(origin, type.Origin);
            return changed ? this.RebuildParts(type, this.types.Rebuild(type, components.AsSpan(0, type.Components.Count), origin, arguments.AsSpan(0, type.OriginArguments.Count)), components.AsSpan(0, parts.Types.Count), arguments.AsSpan(0, parts.Origins.Count)) : type;
        }
        finally
        {
            this.typeScratch.Return(components, clearArray: true);
            this.originScratch.Return(arguments, clearArray: true);
        }
    }

    // SPEC 15.8.2 ("If it has no candidate, proving that an argument's Origin outlives each of those lower bounds does not establish that it
    // outlives the region itself"), 15.3.6 ("never replaced by `static`", which 15.2.3's Owned would prove): what the literal's result publishes
    // for a region of its body without a candidate, a fixed Origin outside the body with no premise: the literal's one atom of the kind that no
    // caller substitutes and nothing relates (OriginKind.ConstraintSet).
    private BoundOrigin FixedResultOrigin(FunctionKoto function) => this.OriginAtom(function, OriginKind.ConstraintSet, 0, BoundClosure.CallResult);

    // One published position (R4-M126 P8, R7-M277): the meet of its admissible sources.
    private BoundOrigin PublishedOrigin(FunctionKoto function, ExecutableBody body, BoundOrigin origin)
        => this.AdmissibleSources(function, body, origin) ??
            throw new InvalidOperationException("A published position names a region of the body that its result does not (InternalInvariant; PLAN G1982).");

    // The meet of the admissible operands of `origin` at a published position, an Unbound one as it is; the call result atom
    // when one was left out and the kept ones are no judged end (none remains, or an Unbound one does, which A5 passes through: R4-M118);
    // null when there is none (PublishedBound, over a region that the literal's result does not name). A source the body formed is left out
    // (FormedIn: a Borrow of a local, of a parameter's own storage, of a temporary or of a consumed environment binding, or a raw anchor):
    // the published Origin is a fixed Origin outside the body (SPEC 15.8.2), so the left-out source is Refuted at the returned value
    // whatever an Unbound operand's value is (SPEC 23.1.2). A raw anchor is an inner node of the body's chains (SPEC 15.6.5; PLAN G1997), so
    // the sources above it are the position's (AnchorSources).
    private BoundOrigin? AdmissibleSources(FunctionKoto function, ExecutableBody body, BoundOrigin origin)
    {
        origin = this.ResultReading(origin, body);
        BoundOrigin? kept = null;
        var omitted = false;
        var unbound = false;
        var count = origin.Kind == OriginKind.Intersection ? origin.Operands.Count : 1;
        for (var i = 0; i < count; i++)
        {
            var operand = origin.Kind == OriginKind.Intersection ? origin.Operands[i] : origin;
            if (RegionIn(operand, body))
            {
                // A region of the Closure's body that kept no source, as the result publishes it; the value's fit relates it (FittedPart).
                if (this.ResultOrigin(function, operand) is not { } published)
                {
                    continue;
                }

                operand = published;
            }
            else if (FormedIn(operand, body))
            {
                omitted = true;
                continue;
            }

            unbound |= operand.Kind == OriginKind.Unbound;
            kept = kept is null ? operand : this.Meet(kept, operand);
        }

        return omitted && (kept is null || unbound) ? this.CallResultOrigin(function) : kept;
    }

    // SPEC 15.8.2, 15.4.4, 15.3.4, 8.10 (PLAN G2269): what `bound`, the longer end of a fit that `body`, a literal's inside a local's
    // initializer, made to `omitted`, an Origin that the initializer omits, gives that Origin: the admissible sources of `bound` in each
    // literal from `body` outward, and of them those that the body of `omitted` classes and no literal's result declares; null with none
    // (an Origin with no bound has no candidate, never an invented `static`, SPEC 15.4.4). `omitted` is no bound of itself. The receiver
    // Origin of a Closure is one only where that Closure's body is the body of `omitted` or encloses it: a literal's own ρ reaches that body
    // through its Type (RootOf), but no result that leaves its call depends on it. What is left out stays in the fit's row, which `body` judges. The regions of a body are
    // read at a position of a Type (ResolveLocalResultOrigins), so the bound is read as the Origin of `ref/()`, a covariant one.
    private BoundOrigin? PublishedBound(BoundOrigin bound, ExecutableBody body, BoundOrigin omitted)
    {
        for (; body != omitted.Body && body.Definition?.Declaration is FunctionKoto { IsAnonymous: true } literal; body = EvaluatingBody(body))
        {
            var resolved = this.ResolveLocalResultOrigins(this.types.Reference(SemanticsKind.Ref, BoundType.Unit, bound), body);
            if (this.AdmissibleSources(literal, body, resolved.Origin!) is not { } sources)
            {
                return null;
            }

            bound = sources;
        }

        BoundOrigin? named = null;
        for (var i = 0; i < Math.Max(bound.Operands.Count, 1); i++)
        {
            var operand = bound.Kind == OriginKind.Intersection ? bound.Operands[i] : bound;
            if (!ReferenceEquals(operand, omitted) && !DeclaredByResult(operand) && this.ClassedIn(operand, omitted.Body) && (RoleOf(operand) != ProjectionRole.ClosureValue || Receives(operand, omitted.Body)))
            {
                named = named is null ? operand : this.Meet(named, operand);
            }
        }

        return named;

        static bool Receives(BoundOrigin receiver, ExecutableBody at) => at.IsBody && (DeclaredBy(receiver, at) || Receives(receiver, EvaluatingBody(at)));
    }

    // SPEC 15.6.5, 15.8.2: `origin` with each raw anchor that `body` formed read as the meet of the sources that the body's relations
    // put above it, itself among them (SourcesValue), as the published position reads it. A source above a meet alone is none of its operands': the
    // value's fit asks it (DECISIONS R7-M312).
    private BoundOrigin AnchorSources(BoundOrigin origin, ExecutableBody body)
    {
        if (origin.Kind != OriginKind.Intersection)
        {
            return origin.Kind == OriginKind.Anchor && FormedIn(origin, body) && this.SourcesValue(origin, BorrowPattern.All) is { } sources ? sources : origin;
        }

        var image = new AnchorSourcesImage(this, body);
        return this.MeetImage(origin, ref image, out _);
    }

    private readonly struct AnchorSourcesImage(Binding binding, ExecutableBody body) : IOriginImage
    {
        public BoundOrigin Of(BoundOrigin atom) => binding.AnchorSources(atom, body);
    }

    // SPEC 15.8.2, 15.6.1, 23.1 (DECISIONS R4-M126 P8, OQ-F7-2 (a)): each returned value of the Closure's result context, its local
    // regions as its Type names them (FittedSource), fitted to the published result in the Closure's body, as an annotated result's
    // return is fitted; a failure is recorded at the returned value: the `return` statement, or an expression body. Every value's Type is
    // formed before the first fit, whose rows bound the body's regions. A region published as the fixed Origin with no premise asks nothing of
    // its value (15.8.2: its lower bounds are no requirement): what a caller proves holds for every Origin there, so for `static`, which
    // outlives each of those regions and their lower ends, and the fit reads it as that.
    private void FitResultSources(FunctionKoto function, ExecutableBody body, BoundType published)
    {
        if (!this.resultContexts.TryGetValue(function, out var context))
        {
            return;
        }

        published = this.SubstituteStoredOrigins(published, function, [], new PerCallImages([], null, null, [this.FixedResultOrigin(function)], [BoundOrigin.Static]));
        var saved = this.EnterBody(body);
        var actuals = this.typeScratch.Rent(context.Sources.Count);
        try
        {
            for (var i = 0; i < context.Sources.Count; i++)
            {
                if (context.Sources[i] is { CarriesAnyOrigin: true } source)
                {
                    actuals[i] = this.FittedSource(source, body);
                }
            }

            for (var i = 0; i < context.Sources.Count; i++)
            {
                if (actuals[i] is { } actual && context.SourceNodes[i] is { } node && !this.FitsValueAt(actual, published, node, out var failure))
                {
                    this.FailMismatch(node.Parent is JumpKoto jump ? jump : node, node, actual, published, failure);
                }
            }
        }
        finally
        {
            this.typeScratch.Return(actuals, clearArray: true);
            this.formingBody = saved;
        }
    }

    // SPEC 15.8.2, 15.6.5 (DECISIONS R7-M311): a returned value's Type as its fit reads it: as written, so that each region of the body it
    // names is itself related to the published Origin, and the body's chains and meets ask there what they ask of an annotated result.
    // Only a concrete Closure's Origin argument is the meet of itself and its reading (ResolveLocalResultOrigins): it is published at its
    // signature's keys (a meet's value where a meet names the region, R7-M265, R7-M276), which need not outlive the region where an input
    // alone names it; the region still outlives the published Origin where the argument has any other occurrence.
    private BoundType FittedSource(BoundType source, ExecutableBody body)
    {
        var read = this.ResolveLocalResultOrigins(source, body);
        var query = this.rewrittenParts.Begin(this.storageVersion);
        try
        {
            return this.FittedPart(source, read, query);
        }
        finally
        {
            this.rewrittenParts.End(query);
        }
    }

    // A part of the value's Type and the same part read; a part that names no region of the body is its own reading.
    private BoundType FittedPart(BoundType part, BoundType read, uint query)
    {
        if (ReferenceEquals(part, read))
        {
            return part;
        }

        if (this.rewrittenParts.TryGet(part, query, out var fitted))
        {
            return fitted!;
        }

        var (parts, readParts) = (this.PartsOf(part), this.PartsOf(read));
        var components = this.RentTypes(parts.Types.Count);
        var arguments = this.originScratch.Rent(parts.Origins.Count);
        try
        {
            for (var i = 0; i < parts.Types.Count; i++)
            {
                components[i] = this.FittedPart(parts.Types[i], readParts.Types[i], query);
            }

            for (var i = 0; i < parts.Origins.Count; i++)
            {
                arguments[i] = part.Kind == BoundTypeKind.Closure ? this.Meet(parts.Origins[i], readParts.Origins[i]) : parts.Origins[i];
            }

            fitted = this.RebuildParts(part, this.types.Rebuild(part, components.AsSpan(0, part.Components.Count), part.Origin, arguments.AsSpan(0, part.OriginArguments.Count)), components.AsSpan(0, parts.Types.Count), arguments.AsSpan(0, parts.Origins.Count));
        }
        finally
        {
            this.typeScratch.Return(components, clearArray: true);
            this.originScratch.Return(arguments, clearArray: true);
        }

        this.rewrittenParts.Set(part, query, fitted);
        return fitted;
    }

    // SPEC 15.8.2, 23.1: the Origin of a published position that no admissible source supplies, whose Refuted relation A5 judges at the
    // returned value: the parameter that the literal's result declares for its call result atom during its publication (ResultOrigin), the
    // atom itself where it declares none (PublishedBound).
    private BoundOrigin CallResultOrigin(FunctionKoto function)
    {
        var atom = this.OriginAtom(function, OriginKind.Projection, CallResultSlot);
        if (ReferenceEquals(this.publishingResult, function) && HirTables.ClosureStorage(function) is { } plan && plan.ResultIndex(atom) < 0)
        {
            plan.ResultRegions.Add(new(atom, null, plan.DeclareResultOrigin()));
        }

        return this.ResultOrigin(function, atom) ?? atom;
    }
}
