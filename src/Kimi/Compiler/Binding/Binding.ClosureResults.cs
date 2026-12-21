// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// A Closure's inferred result as its signature publishes it (SPEC 15.8.2, 15.6.1, 15.6.5, 23.1; DECISIONS R4-M126 P8, R4-M152).
// - Responsibility: PublishedResult, the inferred result once the Closure is classified: each Origin position the meet of its admissible
//   sources, its receiver resolved (`env_i -> ρ` under a borrowed receiver, `ρ -> static` under `owner/Self`, ResolveReceiver), a
//   source the body formed left out (FormedIn: a local, a parameter's own storage, a temporary, an environment binding the call consumes,
//   a raw anchor, whose own recorded sources are the position's too), an Unbound source as it is, the Closure's call result atom where a
//   source was left out and the kept ones are no judged end (none remains, or an Unbound one does: R7-M277), and a region of the body
//   without a value as a fixed Origin with no premise, never `static` (FixedResultOrigin; PLAN G1982); FitResultSources, each returned
//   value fitted to it in the Closure's body, so a left-out source is Refuted at the returned value, A5's record (R7-O1);
//   CallResultOrigin, that call result atom, a per-call Origin which each call instantiates as its own call result region in the calling
//   body (Binding.ValueCalls' P9, B1); PublishedBound, what a literal inside a local's initializer gives an Origin that the initializer omits.
// - Inputs: the result Type with its own body's regions resolved (ResolveLocalResultOrigins), the classified receiver, the Closure's body and
//   its result context's sources.
// - Outputs: the published Type; the literal's one Origin parameter, which each call solves, where that Type names the fixed Origin at
//   covariant positions alone, else none (FunctionKoto.Origins; SolvedResultOrigins); the fits' rows and records, through the binding-time fit
//   (FitsValueAt; its Origin positions are rows A5 judges, R7-O1).
// - Invariants: an admissible source stays, so its fit holds by the meet law; a region of the Closure's body is no source itself, and the
//   fit of a value whose Type names it relates it to the published Origin (FittedPart; SPEC 15.8.2, 15.6.5; DECISIONS R7-M311);
//   a Function Type component keeps its own per-call Origins; a source with no Origin is never fitted.
// - Prohibitions: no record but a fit's; no judgment of a relation outside a fit; no second resolution of local regions.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // SPEC 23.1: the display of every Origin of a Closure's inferred result that no written Origin names.
    private const string CallResultName = "call result";

    // SPEC 15.8.2, 15.6.4 step 1, 15.3.5 (PLAN G1982): the one Origin parameter of a literal, which writes none, whose inferred result names
    // its fixed Origin X at covariant positions alone (FixedResultOrigin). `C during X` is a `C during c` there for every c, and no store passes
    // such a position, so each call of the Closure reads X as this parameter and solves it in its one solve (BindValueCall): by the expected
    // result, else a region of the call. A Closure that is handed on is not called by its Type's reader, which keeps X.
    private static readonly List<string> SolvedResultOrigins = [CallResultName];

    // SPEC 15.8.2, 15.6.5: the inferred result a classified Closure publishes, each Origin by PublishedOrigin; a Function Type component
    // keeps its own per-call Origins. A part's result depends on the part alone, so each distinct part is rewritten once per call
    // (rewrittenParts; DECISIONS BU-19, PLAN G309).
    private BoundType PublishedResult(FunctionKoto function, ExecutableBody body, BoundType type)
    {
        var (resolved, query) = (type, this.rewrittenParts.Begin(this.storageVersion));
        try
        {
            type = this.PublishedParts(function, body, type, query);
        }
        finally
        {
            this.rewrittenParts.End(query);
        }

        // PROTOTYPE (PLAN G2772 P-a; SPEC 15.8.2 joined text, the owner's O-1028 (B)): at positions that are contravariant alone, X is solved where
        // each region it stands for has no bound at all (no source, no lower bound, nothing leads to it), a per-call Origin there too.
        function.SetOrigins(this.OccurrenceVariance(type, this.FixedResultOrigin(function), null, this) switch
        {
            OriginVariance.Covariant => SolvedResultOrigins,
            OriginVariance.Contravariant when this.StandingUnbounded(resolved, body, upper: true) => SolvedResultOrigins,
            OriginVariance.Invariant when this.InvariantAlone(type, this.FixedResultOrigin(function), OriginVariance.Covariant) && this.StandingUnbounded(resolved, body, upper: false) => SolvedResultOrigins, // PROBE P6
            _ => null,
        });
        return type;
    }

    // PROTOTYPE (PLAN G2772 P-b; SPEC 15.3.5): whether every occurrence of `x` in `type` is at an invariant position by itself, read per
    // position before any join: a Closure Type's argument and a held slot through their signature's occurrences of the slot's atom, each
    // composed with the argument's polarity, never at the joined variance OriginArgumentOccurrence gives them (cov + contra is not one
    // variance). Positions are the Types' own: an input's well-formedness premise is no position a value passes. A declared Type's slot is
    // its own fixed point (SPEC 15.3.5: never by expanding the instance).
    private bool InvariantAlone(BoundType type, BoundOrigin x, OriginVariance polarity)
    {
        if (!type.CarriesAnyOrigin)
        {
            return true;
        }

        var parts = this.PartsOf(type);
        if (type.Origin is { } outer && NamesX(outer) && ComposeVariance(polarity, OriginVariance.Covariant) != OriginVariance.Invariant)
        {
            return false;
        }

        for (var i = 0; i < parts.Origins.Count; i++)
        {
            if (NamesX(parts.Origins[i]) && !this.ArgumentInvariantAlone(type, i, polarity))
            {
                return false;
            }
        }

        for (var i = 0; i < parts.Types.Count; i++)
        {
            if (!this.InvariantAlone(parts.Types[i], x, ComposeVariance(polarity, this.PartVariance(type, i, this, null, default))))
            {
                return false;
            }
        }

        return true;

        bool NamesX(BoundOrigin origin) => ReferenceEquals(origin, x) || (origin.Kind == OriginKind.Intersection && origin.Operands.Contains(x));
    }

    // InvariantAlone's argument `index` of `type` at `polarity`.
    private bool ArgumentInvariantAlone(BoundType type, int index, OriginVariance polarity)
    {
        var closure = BoundClosure.Of(type);
        if (index < type.OriginArguments.Count && type.Kind != BoundTypeKind.Closure)
        {
            return ComposeVariance(polarity, this.OriginArgumentOccurrence(type, index, this).At) == OriginVariance.Invariant;
        }

        if (closure is not { Signature: { } signature })
        {
            return false;
        }

        BoundOrigin atom;
        if (index < type.OriginArguments.Count)
        {
            if (closure.EnvironmentType is not { } definition || index >= definition.OriginArguments.Count)
            {
                return false;
            }

            atom = definition.OriginArguments[index];
        }
        else
        {
            var slot = index - type.OriginArguments.Count;
            if (type.Symbol is not { } symbol || this.types.EnclosingDeclaration(symbol) is not { Kind: BindingSymbolKind.Type } declaration ||
                this.SelfType(declaration) is not { } self || slot >= self.OriginArguments.Count)
            {
                return false;
            }

            atom = self.OriginArguments[slot];
        }

        return this.InvariantAlone(signature, atom, polarity);
    }

    // PROTOTYPE (PLAN G2772 P-a): whether each region of the body that `type` names, outside a Function Type part, has no recorded bound at all.
    private bool StandingUnbounded(BoundType type, ExecutableBody body, bool upper)
    {
        if (!type.CarriesAnyOrigin || type.Kind == BoundTypeKind.Function)
        {
            return true;
        }

        var parts = this.PartsOf(type);
        if (type.Origin is { } outer && !Unbounded(outer))
        {
            return false;
        }

        for (var i = 0; i < parts.Origins.Count; i++)
        {
            if (!Unbounded(parts.Origins[i]))
            {
                return false;
            }
        }

        for (var i = 0; i < parts.Types.Count; i++)
        {
            if (!this.StandingUnbounded(parts.Types[i], body, upper))
            {
                return false;
            }
        }

        return true;

        bool Unbounded(BoundOrigin origin)
        {
            for (var i = 0; i < Math.Max(origin.Operands.Count, 1); i++)
            {
                var operand = origin.Kind == OriginKind.Intersection ? origin.Operands[i] : origin;
                if (RegionIn(operand, body) && this.Region(operand) is { } region && ((upper && region.Parents.Count != 0) || region.BelowCount != 0))
                {
                    return false;
                }
            }

            return true;
        }
    }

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
    // for a region of its body without a value (PLAN G1982): a fixed Origin outside the body with no premise, the literal's one atom of the kind
    // that no caller substitutes (OriginKind.ConstraintSet; FixedByResult states what it outlives).
    // A call solves it where every position is covariant (SolvedResultOrigins), and it stands for every caller where every one is
    // contravariant. Temporary in any other result: there each call solves the region too (15.8.2), or it is its strongest lower end, where that
    // is fixed outside the body (15.3.6, the invariant row). What a callee writes through a Closure that such a result gives is lost at its
    // caller, so no argument but one at `static` may reach it (removal: PLAN G1982, once both PLAN G2433, a Closure's own storage, and PLAN G2664
    // have landed).
    private BoundOrigin FixedResultOrigin(FunctionKoto function) => this.OriginAtom(function, OriginKind.ConstraintSet, 0, CallResultName);

    // One published position (R4-M126 P8, R7-M277): the meet of its admissible sources and, where it names a region of the body that kept no
    // source, the fixed Origin that stands for it.
    private BoundOrigin PublishedOrigin(FunctionKoto function, ExecutableBody body, BoundOrigin origin)
        => this.AdmissibleSources(function, body, origin, this.FixedResultOrigin(function))!;

    // The meet of the admissible operands of `origin` at a published position, an Unbound one as it is; the call result atom
    // when one was left out and the kept ones are no judged end (none remains, or an Unbound one does, which A5 passes through: R4-M118);
    // where a region of the body kept no source, `valueless` stands for it, or with none (PublishedBound) nothing does: null when no other
    // operand is left. A source the body formed is left out (FormedIn: a Borrow of a local, of a parameter's own storage, of a temporary or of a
    // consumed environment binding, or a raw anchor): the published Origin is a fixed Origin outside the body (SPEC 15.8.2), so the left-out
    // source is Refuted at the returned value whatever an Unbound operand's value is (SPEC 23.1.2). A raw anchor is an inner node of the body's
    // chains (SPEC 15.6.5; PLAN G1997), so the sources above it are the position's (AnchorSources).
    private BoundOrigin? AdmissibleSources(FunctionKoto function, ExecutableBody body, BoundOrigin origin, BoundOrigin? valueless = null)
    {
        origin = this.AnchorSources(this.ResolveReceiver(this.CompletedOrigin(origin)), body);
        BoundOrigin? kept = null;
        var omitted = false;
        var unbound = false;
        var region = false;
        var count = origin.Kind == OriginKind.Intersection ? origin.Operands.Count : 1;
        for (var i = 0; i < count; i++)
        {
            var operand = origin.Kind == OriginKind.Intersection ? origin.Operands[i] : origin;
            if (RegionIn(operand, body))
            {
                region = true; // A region of the Closure's body that kept no source: the value's fit relates it (FittedPart).
                continue;
            }

            if (FormedIn(operand, body))
            {
                omitted = true;
                continue;
            }

            unbound |= operand.Kind == OriginKind.Unbound;
            kept = kept is null ? operand : this.Meet(kept, operand);
        }

        return omitted && (kept is null || unbound) ? this.CallResultOrigin(function) : !region || valueless is null ? kept
            : kept is null ? valueless : this.Meet(kept, valueless);
    }

    // SPEC 15.8.2, 15.4.4, 15.3.4, 8.10 (PLAN G2269): what `bound`, the longer end of a fit that `body`, a literal's inside a local's
    // initializer, made to `omitted`, an Origin that the initializer omits, gives that Origin: the admissible sources of `bound` in each
    // literal from `body` outward, and of them those that the body of `omitted` classes; null with none (an Origin with no bound has no
    // candidate, never an invented `static`, SPEC 15.4.4). `omitted` is no bound of itself. The receiver Origin of a Closure is one only
    // where that Closure's body is the body of `omitted` or encloses it: a literal's own ρ reaches that body through its Type (RootOf), but
    // no result that leaves its call depends on it. What is left out stays in the fit's row, which `body` judges. The regions of a body are
    // read at a position of a Type (ResolveLocalResultOrigins), so the bound is read as the Origin of `ref/()`, a covariant one.
    private BoundOrigin? PublishedBound(BoundOrigin bound, ExecutableBody body, BoundOrigin omitted)
    {
        for (; body != omitted.Body && body.Definition?.Declaration is FunctionKoto { IsAnonymous: true } literal; body = EvaluatingBody(body))
        {
            var resolved = this.ResolveLocalResultOrigins(this.types.Reference(SemanticsKind.Ref, BoundType.Unit, bound), body, null);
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
            if (!ReferenceEquals(operand, omitted) && this.ClassedIn(operand, omitted.Body) && (RoleOf(operand) != ProjectionRole.ClosureValue || Receives(operand, omitted.Body)))
            {
                named = named is null ? operand : this.Meet(named, operand);
            }
        }

        return named;

        static bool Receives(BoundOrigin receiver, ExecutableBody at) => at.IsBody && (DeclaredBy(receiver, at) || Receives(receiver, EvaluatingBody(at)));
    }

    // SPEC 15.6.5, 15.8.2: `origin` with each raw anchor that `body` formed read as the meet of the sources that the body's relations
    // put above it (SourcesInCase), as the published position reads it, the anchor itself where they put none. A source above a meet alone is none
    // of its operands': the value's fit asks it (DECISIONS R7-M312).
    private BoundOrigin AnchorSources(BoundOrigin origin, ExecutableBody body)
    {
        if (origin.Kind != OriginKind.Intersection)
        {
            return origin.Kind == OriginKind.Anchor && FormedIn(origin, body) && this.SourcesInCase(origin, BorrowPattern.All, body) is { } sources ? sources : origin;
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
    // formed before the first fit, whose rows bound the body's regions. `inferred` is the result as inferred, before publication: its inputs
    // bring the arguments that each value's regions are read with (ArgumentOrigin).
    private void FitResultSources(FunctionKoto function, ExecutableBody body, BoundType published, BoundType inferred)
    {
        if (!this.resultContexts.TryGetValue(function, out var context))
        {
            return;
        }

        var saved = this.EnterBody(body);
        var actuals = this.typeScratch.Rent(context.Sources.Count);
        try
        {
            for (var i = 0; i < context.Sources.Count; i++)
            {
                if (context.Sources[i] is { CarriesAnyOrigin: true } source)
                {
                    actuals[i] = this.FittedSource(source, body, inferred, function.Origins.Count != 0 ? this.FixedResultOrigin(function) : null);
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
    // alone names it; the region still outlives the published Origin where the argument has any other occurrence. The regions are read with
    // the arguments of `inferred`, the body's inferred result (ArgumentOrigin).
    private BoundType FittedSource(BoundType source, ExecutableBody body, BoundType inferred, BoundOrigin? perCall)
    {
        var read = this.ResolveLocalResultOrigins(source, body, inferred);
        var query = this.rewrittenParts.Begin(this.storageVersion);
        try
        {
            return this.FittedPart(source, read, body, perCall, query);
        }
        finally
        {
            this.rewrittenParts.End(query);
        }
    }

    // A part of the value's Type and the same part read; a part that names no region of the body is its own reading.
    // PROTOTYPE (PLAN G2772, R7-M311 amendment; SPEC 15.8.2 "a fixed Origin with no premise for the body", "each result source is judged
    // against it"): a region of the body that the published position takes as its per-call Origin (it reads as itself: no source) is
    // fitted as that Origin, so none of the forming body's relations of the region is asked of it, where each call solves it (`perCall`:
    // SolvedResultOrigins). Where the fixed Origin stands for every caller (null; R7-M466's rows), the fit as written is what proves that the
    // value holds with it at `static`.
    private BoundType FittedPart(BoundType part, BoundType read, ExecutableBody body, BoundOrigin? perCall, uint query)
    {
        if (!part.CarriesAnyOrigin || (ReferenceEquals(part, read) && part.Kind == BoundTypeKind.Function))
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
                components[i] = this.FittedPart(parts.Types[i], readParts.Types[i], body, perCall, query);
            }

            for (var i = 0; i < parts.Origins.Count; i++)
            {
                arguments[i] = perCall is not null && PerCallIn(parts.Origins[i], readParts.Origins[i], body) ? perCall
                    : part.Kind == BoundTypeKind.Closure ? this.Meet(parts.Origins[i], readParts.Origins[i]) : parts.Origins[i];
            }

            var origin = perCall is not null && part.Origin is { } written && read.Origin is { } reading && PerCallIn(written, reading, body) ? perCall : part.Origin;
            fitted = this.RebuildParts(part, this.types.Rebuild(part, components.AsSpan(0, part.Components.Count), origin, arguments.AsSpan(0, part.OriginArguments.Count)), components.AsSpan(0, parts.Types.Count), arguments.AsSpan(0, parts.Origins.Count));
        }
        finally
        {
            this.typeScratch.Return(components, clearArray: true);
            this.originScratch.Return(arguments, clearArray: true);
        }

        this.rewrittenParts.Set(part, query, fitted);
        return fitted;

        static bool PerCallIn(BoundOrigin written, BoundOrigin reading, ExecutableBody body) => RegionIn(written, body) && ReferenceEquals(written, reading);
    }

    // SPEC 15.8.2, 23.1: a Closure's call result atom: a published position no admissible source supplies, whose Refuted relation A5
    // judges at the returned value; each call images it as its own call result region (SPEC 15.8.2, 15.6.4; Binding.ValueCalls,
    // CallResultRegion), and the `closure` display is `call result`.
    private BoundOrigin CallResultOrigin(FunctionKoto function) => this.OriginAtom(function, OriginKind.Projection, CallResultSlot);
}
