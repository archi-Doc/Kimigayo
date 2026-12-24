// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Path regions (SPEC 14.8.3, 15.4.4, 15.6.5; DECISIONS R8-M56, BU-273; PLAN G922 U2): a written Origin name outside a `let` local's
// body that selects a region the local's opening merged reads the region at its slot path.
// Responsibility: the selection such a name reads (UnmergedSelection): the path region (PathRegion), or the located Unsupported_Kd.
// Inputs: the selected Origin (SelectedOrigin's result), the use and the selecting symbol, and published facts only: the PatternPlan
// plan's positions (Parent, Element, Case, ImplicitFollows over MatchedType, AccessMode), the Subject acquisition (SubjectType,
// SubjectBorrow), NextPathStep and the owner's opened Type (its symbol's Type).
// Outputs: the path region `LocalRegionSlot(owner, slot, R's row)`, published once per pass with R as its value, which the publisher reads
// through (R's value, or R where it has none; ValuedRegion, in the owner's declaring body, so the atom is the body's as R is); else the
// selected Origin unchanged, or null with the located limit.
// Invariants: each step the walk names (the comments of PathRegion, PositionNode, SubjectNode and PlaceNode) composes along the
// owner's opened Type and the path ends at the selected region R, else InternalInvariant; a step it does not name gives no root
// (null). A path region copies R's value, never R's Compared bounds (safe by O-400 (b): the bounds only add premises, and the
// nested body that reads the path region gets none).
// Two paths of one owner are two slots within a pass (PathSlot: one trie for every owner, cleared in place per pass).
// Must not: open a `var` path, change a local's opening, or decide by a form's syntax what a published fact says.
public sealed partial class Binding
{
    // The root's parent in the trie (the owner's Type itself); no path slot reaches it (PathSlot's floor).
    private const int PathRoot = -1;

    // The path trie (DECISIONS R8-M56 as amended, PLAN G922 U2): (owner, parent slot, step) to the step's slot, the owner the local's
    // symbol, a step `c<i>` as i, `o` as -1 and `a<j>` as -2 - j; built at the first path read and cleared in place per pass
    // (ResetLocalRegions), never replaced.
    private Dictionary<(BindingSymbol Owner, int Parent, int Step), int>? pathSlots;

    // Interim, the owner's O-534 (a) (PLAN G922 U1/U2; DECISIONS R8-M56 as amended): a written name whose selection (SelectedOrigin's
    // result, a plain name's and a projection's alike) is or meets a region that a `let` local's opening merged (LocalRegion.Merged),
    // outside that local's body, through a binding the name's Closure does not carry (CarriesBinding), reads the region's path region
    // where the selection has a root (PathRegion), else is the located Unsupported_Kd at the name, with no Origin; any other selection
    // is `origin`. The name's body (ReadingBody) is found only at a merged region. Removed with U3, once every such name has a root.
    private BoundOrigin? UnmergedSelection(BoundOrigin origin, Koto use, BindingSymbol? symbol)
    {
        Koto? body = null;
        var merged = MergedElsewhere(origin);
        for (var i = 0; !merged && i < origin.Operands.Count; i++)
        {
            merged = MergedElsewhere(origin.Operands[i]);
        }

        if (!merged || CarriesBinding(body, symbol))
        {
            return origin;
        }

        if (this.PathRegion(origin, use, symbol, body) is { } path)
        {
            return path;
        }

        this.RecordLocated(use, use.Span);
        return null;

        bool MergedElsewhere(BoundOrigin region)
            => SlotRegion(region) && this.Region(region) is { Merged: true } row && !ReferenceEquals(row.Body, body ??= ReadingBody(use));
    }

    // SPEC 14.8.3, 15.1.6, 15.3.4, 15.6.5: the region `region` (R) read at the slot path of the part `use` selects, π·σ: π the binding's
    // position path to the owner (BindingNode), σ the selection in the binding's Type, a plain name's `o` and a projection's peeled
    // layers then `a<j>` (a Slice's `o`). Null (no root) where R is a meet, a Closure body lies between the use's body and R's (its
    // carriage is U3's), or a step has no root.
    private BoundOrigin? PathRegion(BoundOrigin region, Koto use, BindingSymbol? symbol, Koto? body)
    {
        if (region.Kind == OriginKind.Intersection || this.Region(region) is not { } row || symbol?.Type is not { } bound)
        {
            return null;
        }

        for (var current = body; !ReferenceEquals(current, row.Body); current = ReadingBody(current))
        {
            if (current is null or FunctionKoto { IsAnonymous: true })
            {
                return null;
            }
        }

        var owner = region.Binder!;
        var node = this.BindingNode(symbol, owner);
        var step = -1;
        if (use is MemberAccessKoto { Right: IdentifierNameKoto target })
        {
            var peeled = (BoundType?)bound;
            var slot = ProjectedSlot(ref peeled, target.IdentifierName);
            for (var layer = bound; node is not null && !ReferenceEquals(layer, peeled); layer = layer.Components[0])
            {
                node = this.Child(node, 0);
            }

            step = peeled!.Kind == BoundTypeKind.Slice ? -1 : -2 - slot;
        }

        if (node is not { Above: 0 } at)
        {
            return null;
        }

        if (!ReferenceEquals(step == -1 ? at.Type.Origin : at.Type.OriginArguments[-2 - step], region))
        {
            throw new InvalidOperationException("A named path step missed the merged region it composes to (InternalInvariant; PLAN G922 U2).");
        }

        var count = this.pathSlots?.Count ?? 0;
        var path = this.PathSlot(at.Owner, at.Slot, step);
        if (this.pathSlots!.Count == count)
        {
            return this.OriginAtom(owner, OriginKind.Inference, path);
        }

        var saved = this.EnterBody(this.FormingBodyOf(owner));
        try
        {
            return this.ValuedRegion(owner, path, row.Row, region, ((VariableKoto)owner).InitializerKoto!); // R, which the publisher reads through (its value, or R where it has none)
        }
        finally
        {
            this.formingBody = saved;
        }
    }

    // The node of a Pattern binding's Type: its position's, with a by-reference binding's own layer above it (BU-269). A binding of
    // a `for` decomposition has no root: its positions are over a call's result, not over the acquired Subject.
    private PathNode? BindingNode(BindingSymbol symbol, Koto owner)
    {
        var plan = symbol.Declaration.Parent is { } parent ? PatternPlanOf(this, parent) : null;
        for (var i = 0; plan is not null && i < plan.Positions.Count; i++)
        {
            if (ReferenceEquals(plan.Positions[i].BodySymbol, symbol))
            {
                var node = this.PositionNode(plan, i, owner);
                return plan.Positions[i].AccessMode == PatternAccessMode.Owned || node is not { } at ? node : at with { Above = at.Above + 1 };
            }
        }

        return null;

        static PatternPlan? PatternPlanOf(Binding binding, Koto node)
        {
            for (var current = node; current is not null; current = current.Parent)
            {
                if (current is MatchKoto match)
                {
                    return PatternPlan.Of(binding, match);
                }

                if (current is ForKoto)
                {
                    return null;
                }
            }

            return null;
        }
    }

    // The node a plan position selects: its parent's element (a Tuple element i is `c<i>`; a Case payload whose declared Type is the
    // enum's Type parameter k is `c<k>`, any other payload no root), the root's the Subject's, then each implicit follow over a safe
    // layer of its matched Type `c0` (a pair layer: no root).
    private PathNode? PositionNode(PatternPlan plan, int index, Koto owner)
    {
        var position = plan.Positions[index];
        PathNode? node;
        if (position.Parent < 0)
        {
            node = this.SubjectNode(plan, owner);
        }
        else
        {
            var parent = plan.Positions[position.Parent];
            node = this.PositionNode(plan, position.Parent, owner);
            node = parent.Kind == BoundPatternKind.Tuple ? this.Child(node, position.Element)
                : parent.Kind == BoundPatternKind.Case && node is { Above: 0 } at ? this.Child(node, PayloadSlot(at.Type, parent.Case!, position.Element))
                : null;
        }

        var layer = position.MatchedType;
        for (var i = 0; node is not null && i < position.ImplicitFollows; i++)
        {
            node = layer?.SafeReferent is not null ? this.Child(node, 0) : null;
            layer = layer?.SafeReferent;
        }

        return node;
    }

    // The node of a match's Subject (SPEC 15.1.6): `P@copy` or `P@move` of a bare Place P is P's Type; a bare Place borrowed in place is
    // P's, its Borrow's own layer above it where the Borrow is a shared borrow of P's Type (the Owner, Obj, Rc and Arc arm; BU-270),
    // and P's own where it Reborrows or Copies P's stored layer (SubjectRegion re-Originates it); a pair-layer Place and any other value
    // Subject have no root (a call's result positions are its own, SPEC 10.8).
    private PathNode? SubjectNode(PatternPlan plan, Koto owner)
    {
        var expression = KotoHelper.UnwrapParentheses(plan.Syntax.Expression);
        if (plan.SubjectType is not { } subject)
        {
            return null;
        }

        if (this.IsBarePlace(expression))
        {
            var node = TryPairLayer(subject, out _, out _) ? null : this.PlaceNode(expression, owner);
            return plan.SubjectBorrow is { } borrow && ReferenceEquals(borrow.Components[0], subject) && node is { } at ? at with { Above = at.Above + 1 } : node;
        }

        return expression is ConversionKoto conversion && HirTables.Conversion(conversion) is ConversionBinding.Identity or ConversionBinding.Transfer &&
            this.IsBarePlace(conversion.Left) && ReferenceEquals(HirTables.TypeOf(KotoHelper.UnwrapParentheses(conversion.Left)), subject)
            ? this.PlaceNode(conversion.Left, owner) : null;
    }

    // The node of a Place, one NextPathStep at a time to its root: the owner itself, or a Pattern binding (its position path again); a
    // Member of a receiver that is no layer, a Tuple element i `c<i>` and a Field whose declared Type is its receiver's Type parameter k
    // `c<k>`; a Follow over a safe layer `c0`. Every other step and root has no root.
    private PathNode? PlaceNode(Koto place, Koto owner)
    {
        place = KotoHelper.UnwrapParentheses(place);
        var step = this.NextPathStep(place, out var next);
        if (step == PathStep.Root)
        {
            return HirTables.Symbol(place) is not { } symbol ? null
                : ReferenceEquals(symbol.Declaration, owner) && symbol.Type is { } type ? new PathNode(symbol, PathRoot, type, 0)
                : symbol.Declaration is SyntaxFormKoto { Akind: KotoKind.BindingPattern } ? this.BindingNode(symbol, owner) : null;
        }

        if (step == PathStep.Follow && place is ConversionKoto followed && HirTables.Conversion(followed) == ConversionBinding.Follow)
        {
            return this.PlaceNode(next, owner) is { } at && (at.Above > 0 || at.Type.SafeReferent is not null) ? this.Child(at, 0) : null;
        }

        if (step != PathStep.Member || this.PlaceNode(next, owner) is not { Above: 0 } receiver || receiver.Type.Kind == BoundTypeKind.Semantics)
        {
            return null;
        }

        return receiver.Type.Kind == BoundTypeKind.Tuple ? this.Child(receiver, this.InlinePosition(step, place) ?? -1)
            : HirTables.Symbol(place)?.Type is { Kind: BoundTypeKind.Parameter, Symbol: { } parameter } && receiver.Type.Symbol is { } declaring
                ? this.Child(receiver, ContainerSlot(declaring.Declaration, parameter)) : null;
    }

    // Step `c<i>` from a node: across a layer above the owner's Type (only `c0`, a follow, crosses it), else into component i of the
    // owner's Type there, its slot minted (PathSlot); i < 0 has no root, and a named step past the Type's components is InternalInvariant.
    private PathNode? Child(PathNode? node, int i)
    {
        if (node is not { } at || i < 0)
        {
            return null;
        }

        if (at.Above > 0)
        {
            return i == 0 ? at with { Above = at.Above - 1 } : null;
        }

        return i < at.Type.Components.Count ? new PathNode(at.Owner, this.PathSlot(at.Owner, at.Slot, i), at.Type.Components[i], 0)
            : throw new InvalidOperationException("A named path step has no component in the owner's Type (InternalInvariant; PLAN G922 U2).");
    }

    // The slot of `step` below `parent` in `owner`'s trie: minted at `int.MinValue + count`, below every opening slot (they count down
    // from -1) and never the root's parent PathRoot (a Dictionary holds fewer than 2^31 - 2^20 entries); one owner's paths are distinct.
    private int PathSlot(BindingSymbol owner, int parent, int step)
    {
        this.pathSlots ??= new();
        if (!this.pathSlots.TryGetValue((owner, parent, step), out var slot))
        {
            slot = int.MinValue + this.pathSlots.Count;
            this.pathSlots.Add((owner, parent, step), slot);
        }

        return slot;
    }

    // A node of a path: the owner (the local's symbol), its slot in the owner's trie (PathRoot at the owner), the owner's opened Type
    // there, and the layers of the Type at hand that lie above it (a by-reference binding's own layer, a Subject's own Borrow), which a
    // follow crosses with no step.
    private readonly record struct PathNode(BindingSymbol Owner, int Slot, BoundType Type, int Above);
}
