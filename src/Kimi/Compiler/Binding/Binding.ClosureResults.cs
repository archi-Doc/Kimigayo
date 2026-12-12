// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// A Closure's inferred result as its signature publishes it (SPEC 15.8.2, 15.6.1, 15.6.5, 23.1; DECISIONS R4-M126 P8, R4-M152).
// - Responsibility: PublishedResult, the inferred result once the Closure is classified: each Origin position the meet of its admissible
//   sources, its receiver resolved (`env_i -> ρ` under a borrowed receiver, `ρ -> static` under `owner/Self`, ResolveReceiver), a
//   source the body formed left out (FormedIn: a local, a parameter's own storage, a temporary, an environment binding the call consumes,
//   a raw anchor, whose own recorded sources are the position's too), an Unbound source as it is, the Closure's call result atom where a
//   source was left out and the kept ones are no judged end (none remains, or an Unbound one does: R7-M277), and static where the
//   position has no source; FitResultSources, each returned value fitted to it in the Closure's body, so a left-out source is
//   Refuted at the returned value, A5's record (R7-O1); CallResultOrigin, that call result atom, a per-call Origin which each call
//   instantiates as its own call result region in the calling body (Binding.ValueCalls' P9, B1).
// - Inputs: the result Type with its own body's regions resolved (ResolveLocalResultOrigins), the classified receiver, the Closure's body and
//   its result context's sources.
// - Outputs: the published Type; the fits' rows and records, through the binding-time fit (FitsValueAt; its Origin positions are rows
//   A5 judges, R7-O1).
// - Invariants: an admissible source stays, so its fit holds by the meet law; a region of the Closure's body with no source is no source;
//   a Function Type component keeps its own per-call Origins; a source with no Origin is never fitted.
// - Prohibitions: no record but a fit's; no judgment of a relation outside a fit; no second resolution of local regions.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // SPEC 15.8.2, 15.6.5: the inferred result a classified Closure publishes, each Origin by PublishedOrigin; a Function Type component
    // keeps its own per-call Origins. A part's result depends on the part alone, so each distinct part is rewritten once per call
    // (rewrittenParts; DECISIONS BU-19, PLAN G309).
    private BoundType PublishedResult(FunctionKoto function, ExecutableBody body, BoundType type)
    {
        var query = this.rewrittenParts.Begin(this.storageVersion);
        try
        {
            return this.PublishedParts(function, body, type, query);
        }
        finally
        {
            this.rewrittenParts.End(query);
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

    // One published position (R4-M126 P8, R7-M277): the meet of the admissible operands, an Unbound one as it is; the call result atom
    // when one was left out and the kept ones are no judged end (none remains, or an Unbound one does, which A5 passes through: R4-M118);
    // static when there is no source. A source the body formed is left out (FormedIn: a Borrow of a local, of a parameter's own storage,
    // of a temporary or of a consumed environment binding, or a raw anchor): the published Origin is a fixed Origin outside the body
    // (SPEC 15.8.2), so the left-out source is Refuted at the returned value whatever an Unbound operand's value is (SPEC 23.1.2). A raw
    // anchor is an inner node of the body's chains (SPEC 15.6.5; PLAN G1997), so the sources above it are the position's (AnchorSources).
    private BoundOrigin PublishedOrigin(FunctionKoto function, ExecutableBody body, BoundOrigin origin)
    {
        origin = this.AnchorSources(this.ResolveReceiver(this.CompletedOrigin(origin)), body);
        if (origin.Kind == OriginKind.Static)
        {
            return origin;
        }

        var kept = BoundOrigin.Static;
        var any = false;
        var omitted = false;
        var unbound = false;
        var count = origin.Kind == OriginKind.Intersection ? origin.Operands.Count : 1;
        for (var i = 0; i < count; i++)
        {
            var operand = origin.Kind == OriginKind.Intersection ? origin.Operands[i] : origin;
            if (RegionIn(operand, body))
            {
                continue; // A region of the Closure's body that kept no source.
            }

            if (FormedIn(operand, body))
            {
                omitted = true;
                continue;
            }

            unbound |= operand.Kind == OriginKind.Unbound;
            kept = any ? this.Meet(kept, operand) : operand;
            any = true;
        }

        if (any && !(omitted && unbound))
        {
            return kept;
        }

        return omitted ? this.CallResultOrigin(function) : BoundOrigin.Static;
    }

    // SPEC 15.6.5, 15.8.2: `origin` with each raw anchor that `body` formed read as the meet of the sources that the body's relations put
    // above it, itself among them (SourcesValue). A source above a meet alone is none of its operands': the value's fit asks it.
    private BoundOrigin AnchorSources(BoundOrigin origin, ExecutableBody body)
    {
        if (origin.Kind != OriginKind.Intersection)
        {
            return origin.Kind == OriginKind.Anchor && FormedIn(origin, body) && this.SourcesValue(origin, ulong.MaxValue) is { } sources ? sources : origin;
        }

        var meet = BoundOrigin.Static;
        for (var i = 0; i < origin.Operands.Count; i++)
        {
            meet = this.Meet(meet, this.AnchorSources(origin.Operands[i], body));
        }

        return meet;
    }

    // SPEC 15.8.2, 15.6.1, 23.1 (DECISIONS R4-M126 P8, OQ-F7-2 (a)): each returned value of the Closure's result context, its local
    // regions resolved as the published result's are, fitted to the published result in the Closure's body, as an annotated result's
    // return is fitted; a failure is recorded at the returned value: the `return` statement, or an expression body.
    private void FitResultSources(FunctionKoto function, ExecutableBody body, BoundType published)
    {
        if (!this.resultContexts.TryGetValue(function, out var context))
        {
            return;
        }

        var saved = this.EnterBody(body);
        try
        {
            for (var i = 0; i < context.Sources.Count; i++)
            {
                if (context.Sources[i] is not { CarriesAnyOrigin: true } source || context.SourceNodes[i] is not { } node)
                {
                    continue;
                }

                var resolved = this.ResolveLocalResultOrigins(source, body);
                if (!this.FitsValueAt(resolved, published, node, node, out var failure))
                {
                    this.FailMismatch(node.Parent is JumpKoto jump ? jump : node, node, resolved, published, failure);
                }
            }
        }
        finally
        {
            this.formingBody = saved;
        }
    }

    // SPEC 15.8.2, 23.1: a Closure's call result atom: a published position no admissible source supplies, whose Refuted relation A5
    // judges at the returned value; each call images it as its own call result region (SPEC 15.8.2, 15.6.4; Binding.ValueCalls,
    // CallResultRegion), and the `closure` display is `call result`.
    private BoundOrigin CallResultOrigin(FunctionKoto function) => this.OriginAtom(function, OriginKind.Projection, CallResultSlot);
}
