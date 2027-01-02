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
//   body (Binding.ValueCalls' P9, B1), and a fixed Origin as FixedResultOrigin's where no call gives it a meaning (PLAN G4188); FormBodyRows,
//   what a literal's body asks of an Origin that the local declaration or the call around the literal still infers, as a row of the body around (PublishedBound).
// - Inputs: the result Type with its own body's regions resolved (ResolveLocalResultOrigins), the classified receiver, the Closure's body and
//   its result context's sources.
// - Outputs: the published Type; the literal's one Origin parameter, which each call solves, where the fixed Origin is a per-call Origin by
//   the per-call table (PerCallRows: the one variance of its positions in that Type and the facts of the regions it stands for), else none
//   (FunctionKoto.Origins; SolvedResultOrigins); the fits' rows and records, through the binding-time fit (FitsValueAt; its Origin positions
//   are rows A5 judges, R7-O1).
// - Invariants: an admissible source stays, so its fit holds by the meet law; a region of the Closure's body is no source itself, and the
//   fit of a value whose Type names it relates it to the published Origin (FittedPart; SPEC 15.8.2, 15.6.5; DECISIONS R7-M311);
//   the published Type names no region of the body, in a Function Type part either, whose own per-call inputs no rule here reads (PLAN G1971
//   (1)): a body around the Closure relates no region of it. A source with no Origin is never fitted.
// - Prohibitions: no record but a fit's; no judgment of a relation outside a fit; no second resolution of local regions.

using System.Diagnostics;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // The slot of a literal's call result atom (CallResultOrigin), beside its fixed Origin's (FixedResultOrigin, 0): two parts of a result are two Origins
    // (SPEC 15.8.2), so what keeps one of them fixed says nothing of another.
    internal const int CallResultSlot = 1;

    // SPEC 23.1: the display of every Origin of a Closure's inferred result that no written Origin names.
    private const string CallResultName = "call result";

    // SPEC 15.8.2, 15.6.4 step 1, 15.3.5 (PLAN G1982, G2772): the one Origin parameter of a literal, which writes none, whose inferred result
    // names its fixed Origin X as a per-call Origin (PerCallRows), so each call of the Closure reads X as this parameter and solves it in its
    // one solve (BindValueCall): by the expected result, else a region of the call. A Closure that is handed on is not called by its Type's
    // reader, which keeps X.
    private static readonly List<string> SolvedResultOrigins = [CallResultName];

    // Whether `origin` is a literal's call result atom, which each call of the Closure images (CallAtoms.Result).
    private static bool IsCallResult(BoundOrigin origin) => FixedByResult(origin) && origin.Slot == CallResultSlot;

    // Whether `origin` is a fixed Origin of a literal's result to which each call of the Closure gives a meaning: the one it solves (SolvedResultOrigins), or
    // the one it images.
    private static bool SolvedAtCalls(BoundOrigin origin)
        => IsCallResult(origin) || (FixedByResult(origin) && origin.Slot == 0 && ((FunctionKoto)origin.Binder!).Origins.Count != 0);

    // SPEC 15.8.2, 15.6.5: the inferred result a classified Closure publishes for `inferred`, with the regions of its body resolved
    // (ResolveLocalResultOrigins) and read with what a Closure that carries them needs (BindCarried), as is each returned value's Type for its fit
    // (FitResultSources), read with the arguments that the inputs of `inferred` bring (ArgumentOrigin); each Origin by PublishedOrigin, at every position, a Function
    // Type part's too, whose own per-call inputs stay (no source and no region of the body). A part's result depends on the part alone, so
    // each distinct part is rewritten once per call (rewrittenParts; DECISIONS BU-19, PLAN G309).
    private BoundType PublishedResult(FunctionKoto function, ExecutableBody body, BoundType inferred)
    {
        using var carried = this.BindCarried(function, body);
        var resolved = this.ResolveLocalResultOrigins(inferred, body, inferred);
        this.fittedSources.Clear();
        foreach (var source in this.resultContexts.TryGetValue(function, out var context) ? context.Sources : [])
        {
            this.fittedSources.Add(source is { CarriesOrigin: true } ? this.FittedSource(source, body, inferred) : null);
        }

        var (type, query) = (resolved, this.rewrittenParts.Begin(this.storageVersion));
        try
        {
            type = this.PublishedParts(function, body, type, query);
        }
        finally
        {
            this.rewrittenParts.End(query);
        }

        var row = PerCallRows[(int)this.OccurrenceOf(type, this.FixedResultOrigin(function), null).Every.Types.One];
        function.SetOrigins(row is { } refused && (refused == default || !refused.Meets(this.StandingBounds(resolved, body))) ? SolvedResultOrigins : null);
        return type;
    }

    // SPEC 15.8.2 (the owner's O-1024 (B), O-1028 (B)), 15.6.4 step 1 (PLAN G2772; DECISIONS R7-M529): the per-call table. By the one variance of
    // X's positions in the published Type (RegionPosition.Types: places of the Type, not premise sides), the bounds of a region X stands for
    // (BoundsOf) that keep X from being a per-call Origin, which each call solves: none at a covariant position (`C{X}` is a `C{c}`
    // there for every c); an upper bound, or a lower one that leads to a fixed or finite Origin (LowersLead), at a contravariant one (O-1028 (B);
    // where only finite Origins, which count for nothing there, bound the region, the refusal is temporary, until PLAN G2769's chain read); a source or such a
    // lower bound at an invariant one (15.8.2: "no source, from which the body's relations lead to no fixed or finite Origin"). The source column
    // reads LocalRegionSources, where a well-formedness upper bound that reaches a fixed Origin is a source until PLAN G2769's fits-only source
    // (that remainder is G2769's: its change of the column removes it); the fixed lower end is PLAN G1982 (1)'s. Positions of several variances
    // have no row: X stays fixed there (R7-M466's temporary row, PLAN G1982 (1)). Indexed by OriginVariance; Unused (X not named) has none.
    private static readonly RegionBounds?[] PerCallRows =
    [
        null, // Unused
        default(RegionBounds), // Covariant
        new(Upper: true, Source: true, Lower: true), // Contravariant
        new(Upper: false, Source: true, Lower: true), // Invariant
    ];

    // The facts of the regions of `body` that `type`, the result as resolved, names (BoundsOf, joined): the regions AdmissibleSources publishes
    // as the literal's fixed Origin.
    private RegionBounds StandingBounds(BoundType type, ExecutableBody body)
    {
        var bounds = default(RegionBounds);
        if (!type.CarriesOrigin)
        {
            return bounds;
        }

        var parts = this.PartsOf(type);
        bounds = type.Origin is { } outer ? Of(outer, bounds) : bounds;
        for (var i = 0; i < parts.Origins.Count; i++)
        {
            bounds = Of(parts.Origins[i], bounds);
        }

        for (var i = 0; i < parts.Types.Count; i++)
        {
            bounds = bounds.With(this.StandingBounds(parts.Types[i], body));
        }

        return bounds;

        RegionBounds Of(BoundOrigin origin, RegionBounds into)
        {
            for (var i = 0; i < Math.Max(origin.Operands.Count, 1); i++)
            {
                var operand = origin.Kind == OriginKind.Intersection ? origin.Operands[i] : origin;
                into = RegionIn(operand, body) ? into.With(this.BoundsOf(operand)) : into;
            }

            return into;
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
        if (!type.CarriesOrigin)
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
    // A call solves it where the per-call table says it is a per-call Origin (PerCallRows: covariant positions alone; contravariant ones alone
    // over regions with no upper bound, invariant ones alone over regions with no source, each with no lower bound that leads to a fixed or finite
    // Origin). It stands for every caller where a fixed Origin leads to a region it stands for at a contravariant position (15.8.2: only
    // `static` outlives it). Temporary in any other result, each remainder with one owner: PLAN G2769 (its chain read and fits-only source) for a
    // contravariant region whose upper bounds lead from no fixed Origin (an invariant region whose only source is a well-formedness
    // bound is published as that source, HeldValue); PLAN G1982 (1) for positions of several variances, where each call solves the region too (15.8.2), and an invariant region with a fixed
    // lower end, which it is (15.3.6). What a callee writes through a Closure that such a result gives is
    // lost at its caller, so no argument but one at `static` may reach it (removal: PLAN G1982, once both PLAN G2433, a Closure's own storage,
    // and PLAN G2664 have landed).
    private BoundOrigin FixedResultOrigin(FunctionKoto function) => this.OriginAtom(function, OriginKind.ConstraintSet, 0, CallResultName);

    // One published position (R4-M126 P8, R7-M277): the meet of its admissible sources and, where it names a region of the body that kept no
    // source, the fixed Origin that stands for it.
    private BoundOrigin PublishedOrigin(FunctionKoto function, ExecutableBody body, BoundOrigin origin)
        => this.AdmissibleSources(function, body, origin, this.FixedResultOrigin(function))!;

    // The meet of the admissible operands of `origin` at a published position, an Unbound one as it is; the call result atom
    // when one was left out and the kept ones are no judged end (none remains, or an Unbound one does, which A5 passes through: R4-M118);
    // where a region of the body kept no source, `valueless` stands for it. With no `valueless` (PublishedBound) nothing stands for either: null when no
    // other operand is left. A source the body formed is left out (FormedIn: a Borrow of a local, of a parameter's own storage, of a temporary or of a
    // consumed environment binding, or a raw anchor): the published Origin is a fixed Origin outside the body (SPEC 15.8.2), so the left-out
    // source is Refuted at the returned value whatever an Unbound operand's value is (SPEC 23.1.2), but for two of a valid result: a raw Borrow, "no source at
    // its own Origin", and at a contravariant position a local's, which "counts for nothing" (15.8.2).
    // A raw anchor is an inner node of the body's chains (SPEC 15.6.5; PLAN G1997), so the sources above it are the position's (AnchorSources).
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

        return omitted && (kept is null || unbound) ? (valueless is null ? null : this.CallResultOrigin(function))
            : !region || valueless is null ? kept
            : kept is null ? valueless : this.Meet(kept, valueless);
    }

    // SPEC 15.8.2, 15.4.4, 15.3.4, 8.10 (PLAN G2269, G4317): what `row`, a fit that a literal's body made to its shorter end `omitted`, an Origin that the body
    // being bound around the literal still infers (FormBodyRows), gives that Origin: the admissible sources of its longer end `bound` in each
    // literal from `body` outward, and of them those that the body being bound classes; null with none (an Origin with no bound has no
    // candidate, never an invented `static`, SPEC 15.4.4). What the body proves to outlive `omitted` by its own premises, whatever value that takes, is no
    // bound: `omitted` itself, what the well-formedness of the literal's inputs relates to it, and `static`, as a callee's relation that holds
    // unconditionally gives none (SPEC 15.3.6, 7.7.1; PLAN G4210). The receiver Origin of a Closure is one only
    // where that Closure's body is the body being bound or encloses it: a literal's own ρ reaches that body through its Type (RootOf), but
    // no result that leaves its call depends on it. What is left out stays in the fit's row, which `body` judges. The regions of a body are
    // read at a position of a Type (ResolveLocalResultOrigins), so the bound is read as the Origin of `ref/()`, a covariant one.
    private BoundOrigin? PublishedBound(in BindingObligation row)
    {
        var (bound, body, omitted) = (row.Longer!, row.Body, row.Shorter!);
        for (; body != this.formingBody && body.Definition?.Declaration is FunctionKoto { IsAnonymous: true } literal; body = EvaluatingBody(body))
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
            if (this.OneIn(operand, this.formingBody) && !this.ProvesOriginOutlives(operand, omitted, row.Use, row.Body, row.Cases))
            {
                named = named is null ? operand : this.Meet(named, operand);
            }
        }

        return named;
    }

    // SPEC 15.6.5 ("Where the nested body stands in the local declaration or the call that infers the region, an Origin that the relation requires to outlive the region .. bounds the
    // region"), 15.8.2 (PLAN G2269, G4317, G4388): each relation that the body of `literal`, by now bound and classified, and the bodies in it formed, from the obligation `begin` on, over an Origin
    // that the body around the literal still infers (InfersAround) is that body's too, used at the literal, with what each publishes of its longer end (PublishedBound). It bounds the Origin and is
    // a row: that body's chains lead on from it, while the nested body's own row, which reads the region as its value, holds wherever they lead. Where that value fails both, they are one failure,
    // at the place of the nested body's relation (Site).
    private void FormBodyRows(FunctionKoto literal, int begin)
    {
        for (var (i, end) = (begin, this.obligations.Count); i < end; i++)
        {
            if (this.obligations[i] is not { Kind: BindingObligationKind.OriginOutlives, OnlyChecks: false, Longer: not null, Shorter: { } named, Body.IsBody: true } row || row.Body == this.formingBody)
            {
                continue;
            }

            var shorter = this.SuppliedAtUse(named, row); // A relation on a region of the nested body is one on the Origin that the region is read as there (SPEC 15.6.5).
            if (!this.InfersAround(shorter, literal) || this.PublishedBound(row with { Shorter = shorter }) is not { } published)
            {
                continue;
            }

            if (this.OpenInitializer(shorter, literal) is { } local)
            {
                this.InitializerDeclaration(local);
            }

            if (shorter is { Kind: OriginKind.Inference, Open: false })
            {
                this.RecordInitializerBound(shorter, published, literal, row.Cases.Fixed, row.Own); // At once: a declared region's row may wait for the region's close (NamesOpenSlot).
            }

            this.AddObligation(new(BindingObligationKind.OriginOutlives, literal, BindingDeadline.BodyOrigins, null, published, shorter, Site: row.Site ?? row.Use) { Cases = row.Cases, Own = row.Own });
        }
    }

    // Whether the local declaration or the call of the body being bound in which `literal` stands still infers `origin`, or an operand of the meet that it is: an Origin that the initializer
    // omits (OpenInitializer), a slot of a local without one, whose assignments count as it (Initializes), or a region of the call, which its completion fixes (FixCallRegions).
    private bool InfersAround(BoundOrigin origin, FunctionKoto literal)
    {
        for (var i = 0; i < AtomCount(origin); i++)
        {
            if (AtomAt(origin, i) is { Kind: OriginKind.Inference, Binder: { } binder } atom && atom.Body == this.formingBody &&
                (atom.Open ? IsWithin(literal, binder) && this.Region(atom) is not { FixedBy: not RegionFixing.None }
                    : this.OpenInitializer(atom, literal) is not null || Initializes(literal, binder)))
            {
                return true;
            }
        }

        return false;
    }

    // SPEC 15.6.5, 15.8.2: `origin` with each raw anchor that `body` formed read as the meet of the sources that the body's relations
    // put above it (SourcesInCase), as the published position reads it, the anchor itself where they put none. What the body itself puts above a
    // meet alone is no source of its operands: the value's fit asks it (DECISIONS R7-M312); what a nested body supplies there is one (R7-M605).
    private BoundOrigin AnchorSources(BoundOrigin origin, ExecutableBody body)
    {
        if (origin.Kind != OriginKind.Intersection)
        {
            return origin.Kind == OriginKind.Anchor && FormedIn(origin, body) && this.SourcesInCase(origin, null, body) is { } sources ? sources : origin;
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
    // formed with the published result, before the first fit (fittedSources). The fits ask their relations and bound no region of the body, whose relations
    // are complete (completedBody; RecordLocalRegionBound; PLAN G1971).
    private void FitResultSources(FunctionKoto function, ExecutableBody body, BoundType published)
    {
        if (!this.resultContexts.TryGetValue(function, out var context))
        {
            return;
        }

        var (saved, completed) = (this.EnterBody(body), this.completedBody);
        this.completedBody = body;
        try
        {
            // SPEC 15.8.2: "every source of the region must outlive it, one supplied at a meet that meet", also one that a nested body supplies. Asked of a
            // meet's operand at another position, it is not asked of the meet, which that relation proves. One asked of a position that is the located limit too
            // rests on that failure (23.1.2): whether it is supplied beside that position's Origin is what the limit leaves open.
            HashSet<BoundOrigin>? resting = null;
            foreach (var (supply, value) in this.unnamedSupplies)
            {
                if (this.Rests(value))
                {
                    (resting ??= new()).Add(supply.Origin);
                }
            }

            foreach (var (supply, value) in this.unnamedSupplies)
            {
                var asked = resting?.Contains(supply.Origin) is true;
                for (var i = 0; !asked && i < value.Operands.Count; i++)
                {
                    asked = this.unnamedSupplies.Contains((supply, value.Operands[i]));
                }

                if (asked)
                {
                    continue;
                }

                this.FormBodyRelation(new(
                    BindingObligationKind.OriginOutlives, context.SourceNodes.Find(static node => node is not null)!, BindingDeadline.BodyOrigins, null, supply.Origin, this.PublishedOrigin(function, body, value)) { Cases = new(supply.Cases.Fixed) });
            }

            Debug.Assert(this.fittedSources.Count == context.Sources.Count, "The sources are read with the result that they are fitted to (PublishedResult; InternalInvariant).");
            for (var i = 0; i < this.fittedSources.Count; i++)
            {
                if (this.fittedSources[i] is { } actual && context.SourceNodes[i] is { } node && !this.FitsValueAt(actual, published, node, out var failure))
                {
                    this.FailMismatch(node.Parent is JumpKoto jump ? jump : node, node, actual, published, failure);
                }
            }
        }
        finally
        {
            (this.formingBody, this.completedBody) = (saved, completed);
        }
    }

    // SPEC 15.8.2, 15.3.6, 8.15.2: the weakest cases of `position`, an Origin argument of `part`, a part of a returned value's Type, where the fit asks the published Origin to
    // outlive a region of the body: that Origin is the region's value in the cases that have an occurrence of the position (PositionValue), so in those it is asked, and in a case where
    // the declared Type names nothing there it is no value of the region. Null for any other relation: the slot's one variance asks it in every case (AddRows).
    private PositionCases? PublishedCases(BoundType part, in RelationPosition position)
        => position.Index >= 0 && this.formingBody.IsBody && this.formingBody == this.completedBody && FirstRegionIn(position.Equality ? position.Longer : position.Shorter, this.formingBody) is not null
            ? this.WeakestCases(this.OriginArgumentOccurrence(part, position.Index).Every.Pairs, SlotScope.In(this.formingBody)) : null;

    // SPEC 15.8.2, 15.6.5 (DECISIONS R7-M311): a returned value's Type as its fit reads it: as written, so that each region of the body it
    // names is itself related to the published Origin, and the body's chains and meets ask there what they ask of an annotated result.
    // Only a concrete Closure's Origin argument is the meet of itself and its reading (ResolveLocalResultOrigins): it is published at its
    // signature's keys (a meet's value where a meet names the region, R7-M265, R7-M276), which need not outlive the region where an input
    // alone names it; the region still outlives the published Origin where the argument has any other occurrence. The regions are read with
    // the arguments of `inferred`, the body's inferred result (ArgumentOrigin).
    private BoundType FittedSource(BoundType source, ExecutableBody body, BoundType inferred)
    {
        var read = this.ResolveLocalResultOrigins(source, body, inferred);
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

    // SPEC 15.8.2, 5.2.2: a Closure's call result atom: a published position that only what the body formed supplies. A raw Borrow is "no source", and at a
    // contravariant position a finite Origin "counts for nothing" (the owner's O-1430), so it is "one per-call Origin, a fresh region at each call": each call images
    // it as its own call result region (SPEC 15.6.4; Binding.ValueCalls, CallResultRegion), and the `closure` display is `call result`. At a covariant or an
    // invariant position a Borrow of the body's own storage is Refuted against it at the returned value, A5's record. A body that hands the Closure on calls nothing, so the Type it infers from the result names the atom itself: a
    // fixed Origin with no premise there, as in every body (FixedByResult; PLAN G4188).
    private BoundOrigin CallResultOrigin(FunctionKoto function) => this.OriginAtom(function, OriginKind.ConstraintSet, CallResultSlot, CallResultName);
}
