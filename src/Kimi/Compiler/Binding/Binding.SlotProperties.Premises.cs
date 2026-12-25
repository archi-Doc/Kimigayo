// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// The premise scan: the occurrences a declaration's input premises add to its variance (SPEC 15.3.5, Input premises; G2213).
// Responsibility: for a Type met at polarity `p` in a declaration's frame, each common Function Type part F, at its polarity q, and a
// Closure definition's own call signature F, joins every premise that F's inputs supply to its body (InputPremises: L at q, operand by
// operand where it is a meet, R at -q, an equality's ends both ways; a Type slot as L). A nested Function Type contributes at its own
// polarity, never at F's; a result supplies none. Two premises contribute none (the owner's O-797): one that a Type argument of the
// declaration guarantees at its instance's formation (OwnLayer), and one that the solver rules prove from no premises (OriginOutlives,
// SPEC 15.3.6). A struct's virtual original counts as such an F at +1 (SPEC 15.3.5, Virtual slots; PLAN G2278): its inputs but the
// receiver, and also its result's well-formedness, its `origin` clauses and its Constraints' premises (JoinVirtualPremises).
// Inputs: the Type and its polarity; the use whose constraint scope gives a pair layer's cases (the declaration, or a Closure's literal).
// Outputs: joins through IPremiseJoin: the slot fixed point's (SchemaPremises: OriginParameter.Variance, GenericSlot.OriginVariance;
// at Virtual also the Occurrence), or one target's position (TargetPremises: a Closure Type's argument, a held slot; PremisePosition), each occurrence
// grouped as OccurrenceOf groups it (Grouped: under the meet that names the target, else the target's own group).
// Invariants: each distinct part once per polarity per query (visitedParts), and each borrow layer's premises up to the next layer that
// RelatedBelow names, so a chain of n such layers is n premises, not n of them per layer (a layer at a meet, a conditional pair or a body
// region is read in full); every join is monotone, so the fixed point terminates as before; another declaration is read only through
// PartVariance, whose edges CollectSlotEdges records.
// Must not: expand an instance's storage (a declared Type's own Function Types are its variance, never its consumer's); judge, record
// or oblige; read a Closure's call receiver (SPEC 15.3.7 checks it); or run for a written Function Type at a fit (SPEC 3.8's
// comparison).
public sealed partial class Binding
{
    // The Types the scan's input walk entered (InputPremises), emptied at each Function Type part and each virtual original.
    private readonly HashSet<(BoundType Type, BoundType? Instance)> premiseScanTypes = new();

    // Where the scan joins a premise's ends: an occurrence `origin` (an operand of L, or R whole) named by the end `by`, or a Type slot as
    // L, at a polarity (1, -1 or 0).
    private interface IPremiseJoin
    {
        void Origin(BoundOrigin origin, BoundOrigin by, int polarity);

        void Slot(BindingSymbol slot, int polarity);
    }

    // The variance of a position of `polarity` (1, -1 or 0).
    private static OriginVariance PolarityVariance(int polarity)
        => polarity == 0 ? OriginVariance.Invariant : polarity > 0 ? OriginVariance.Covariant : OriginVariance.Contravariant;

    // `longer outlives shorter`, supplied at `polarity`: one premise per operand of `longer` (SPEC 15.3.6: `(a and b) outlives c` exactly
    // when `a outlives c` and `b outlives c`; any other Origin is its own one operand), each still named by `longer`, as OccurrenceOf names
    // an operand. An operand that outlives `shorter` by the solver rules alone (OriginOutlives) contributes none, and `shorter` is an
    // occurrence where some operand is one. A meet on the right is never split (SPEC 15.3.6): `a outlives (b and c)` is weaker than both
    // of `a outlives b` and `a outlives c`, so `shorter` is one end, whole. Returns whether some operand is an occurrence.
    private static bool JoinRelation<TJoin>(BoundOrigin longer, BoundOrigin shorter, int polarity, ref TJoin join)
        where TJoin : struct, IPremiseJoin
    {
        var supplied = false;
        for (var i = 0; i < (longer.Kind == OriginKind.Intersection ? longer.Operands.Count : 1); i++)
        {
            var operand = longer.Kind == OriginKind.Intersection ? longer.Operands[i] : longer;
            if (!OriginOutlives(operand, shorter))
            {
                join.Origin(operand, longer, polarity);
                supplied = true;
            }
        }

        if (supplied)
        {
            join.Origin(shorter, shorter, -polarity);
        }

        return supplied;
    }

    // Whether a nested layer's own premises and the relation of its Origin `nested` to the outer layer's Origin `outer` (`supplied`: it is
    // a premise of its own) join every occurrence that the outer layer's premises over the nested layer's stored Origins join. For a
    // stored `x`, `x outlives nested` gives x and `nested outlives outer` gives `outer`, the two ends of `x outlives outer`. So it needs
    // `nested outlives outer` to be supplied or the two to be one Origin: `static`, or an operand of the meet `outer`, gives no
    // occurrence of `outer`. A pair's own Origin (a slot below 0) is no such layer: it gives the pair's target no premise (OwnLayer), which
    // the outer layer does; a body region, whose slot is below 0 too, is read in full. For a target's position alone (the fixed point does
    // not read the naming end) two more things hold: a meet `nested` is refused, since its operands' occurrences are named by it and those
    // of the layers below by others; and an `x` that names `nested` as an operand loses that one occurrence under its meet, which no reader
    // of the position tells apart: the target's own group is there beside it, invariant (the layer's place and this premise) and
    // unconditional (SkipNestedLayer takes no conditional layer).
    private static bool RelatedBelow(BoundOrigin nested, BoundOrigin outer, bool supplied)
        => (supplied || ReferenceEquals(nested, outer)) && nested is { Kind: not OriginKind.Intersection, Slot: >= 0 };

    // The fixed point's join of `type`'s premises, met at `polarity` and `position` in `work`'s declaration; whether it changed the schema.
    private bool AccumulatePremises(BoundType type, SlotPropertyWork work, int polarity, StoragePosition position)
    {
        var join = new SchemaPremises(this, work.Schema, position);
        this.ScanPremises(type, polarity, work.Owner, ref join);
        return join.Changed;
    }

    // SPEC 15.3.5, Virtual slots (the owner's O-839 (A); PLAN G2278): the premises a virtual original's body is given, joined at +1 and
    // Virtual as a stored Function Type's (SchemaPremises): its inputs' but the receiver's and its result's well-formedness (InputPremises;
    // SPEC 15.6.1: a definition assumes its result well formed), its `origin` clauses (JoinRelation, an equality both ways) and the
    // premises its Constraints give (JoinConstraintPremises). Each input and the result as the original's scope reads it (StoredForm), each
    // Type entered once (premiseScanTypes, emptied once per original as PremisePart empties it per Function Type). Whether a join changed
    // the schema.
    private bool JoinVirtualPremises(FunctionKoto original, DeclarationSchema schema)
    {
        var join = new SchemaPremises(this, schema, StoragePosition.Virtual);
        var (scope, signature) = (this.scopes[original], new FnSig(original));
        this.premiseScanTypes.Clear();
        for (var i = 0; i < original.Parameters.Count; i++)
        {
            if (i != signature.ReceiverIndex && this.ParameterOf(signature, i) is { } input)
            {
                this.JoinInputPremises(this.StoredForm(input, scope), 1, original, ref join);
            }
        }

        if (original.ReturnType is { } returnType && HirTables.TypeOf(returnType) is { } result)
        {
            this.JoinInputPremises(this.StoredForm(result, scope), 1, original, ref join);
        }

        if (this.originDeclarations.GetValueOrDefault(original) is { } declaration)
        {
            foreach (var relation in declaration.Relations)
            {
                JoinRelation(relation.Longer, relation.Shorter, 1, ref join);
                if (relation.Equality)
                {
                    JoinRelation(relation.Shorter, relation.Longer, 1, ref join);
                }
            }
        }

        // Its own Constraints: its struct's and its conditional Block's (SPEC 6.4.3) name no Origin that a call chooses.
        this.JoinConstraintPremises(scope.Constraints, original, ref join);
        return join.Changed;
    }

    // SPEC 15.3.5, Virtual slots; 15.2.3, 8.2.3 (PLAN G2278, G3447): what the premises that the facts of `environment` give a body
    // (ConstraintPremises) join. Only a premise by which an Origin that a call chooses outlives something counts, and only its shorter end does
    // (JoinShorter): an object seen through a view was certified Owned when it was upcast (SPEC 15.8.1), so there every Origin of the slot's own
    // declaration, and of an argument of its Type parameters, is `static`, and a premise about those alone holds however short the view states
    // them; a call proves the others at the view's. An Origin that outlives an operand of a Contract premise's shorter end by the solver rules
    // alone (HoldsAbove) bounds nothing; an identity relates its sides place by place (SPEC 8.2.3), so no operand of it holds by itself.
    private void JoinConstraintPremises(ConstraintEnvironment? environment, FunctionKoto original, ref SchemaPremises join)
    {
        if (environment is null)
        {
            return;
        }

        var at = new UseScope(original);
        foreach (var premise in new ConstraintPremises(environment))
        {
            if (premise.Shorter is { } shorter && this.BoundsCall(premise, shorter, original, ref at))
            {
                foreach (var item in new StoredOrigins(this, shorter, ref at, default))
                {
                    this.JoinShorter(item, ref join, ref at);
                }
            }
        }
    }

    // Whether the longer end of `premise` names an Origin that a call of `original` chooses, itself or as an operand of a meet, and that the
    // premise bounds (JoinConstraintPremises).
    private bool BoundsCall(in ConstraintPremise premise, BoundType shorter, FunctionKoto original, ref UseScope at)
    {
        foreach (var item in new StoredOrigins(this, premise.Longer, ref at, default))
        {
            for (var i = 0; item.Origin is { } origin && i < (origin.Kind == OriginKind.Intersection ? origin.Operands.Count : 1); i++)
            {
                var operand = origin.Kind == OriginKind.Intersection ? origin.Operands[i] : origin;
                if (this.ChosenByCall(operand, original, ref at) && (premise.Identity || !this.HoldsAbove(operand, shorter, ref at)))
                {
                    return true;
                }
            }
        }

        return false;
    }

    // Whether `origin` names a per-call Origin of `original` (NamesPerCall), an unresolved projection's atom through a part of it (AtomParts).
    private bool ChosenByCall(BoundOrigin origin, FunctionKoto original, ref UseScope at)
    {
        if (origin.Projection is not { } projection)
        {
            return NamesPerCall(origin, original);
        }

        foreach (var part in new AtomParts(this, projection, ref at))
        {
            if (part.Origin is { } named && this.ChosenByCall(named, original, ref at))
            {
                return true;
            }
        }

        return false;
    }

    // An item of a premise's shorter end: an Origin at -1; a Type slot at 0, since OwnedOrigins reads the Origins of its argument whatever their
    // variance there, so that neither variance of the slot keeps a view from shortening one; an unresolved projection's atom as each part
    // whose Origins it outlives the meet of (AtomParts; SPEC 15.2.3), so a view that shortens a part shortens the atom.
    private void JoinShorter(in StoredOrigin item, ref SchemaPremises join, ref UseScope at)
    {
        if (item.Origin is not { } origin)
        {
            join.Slot(item.Type.Symbol!.Root, 0);
        }
        else if (origin.Projection is not { } projection)
        {
            join.Origin(origin, origin, -1);
        }
        else
        {
            foreach (var part in new AtomParts(this, projection, ref at))
            {
                this.JoinShorter(part, ref join, ref at);
            }
        }
    }

    // Whether `origin outlives meet(OwnedOrigins(shorter))` holds by the solver rules alone (SPEC 15.3.6): it outlives one operand.
    private bool HoldsAbove(BoundOrigin origin, BoundType shorter, ref UseScope at)
    {
        foreach (var item in new StoredOrigins(this, shorter, ref at, default))
        {
            if (item.Origin is { } operand && OriginOutlives(origin, operand))
            {
                return true;
            }
        }

        return false;
    }

    // The position the premises of `signature` (a Closure's call signature, met covariantly) give the Origin `atom` or the Type slot
    // `slot` (SlotOf), which they join into OccurrenceOf's; no occurrence where they name neither.
    private RegionPosition PremisePosition(BoundType signature, BoundOrigin? atom, BindingSymbol? slot, Koto use)
    {
        var join = new TargetPremises(atom, slot);
        this.ScanPremises(signature, 1, use, ref join);
        return join.Position;
    }

    private void ScanPremises<TJoin>(BoundType type, int polarity, Koto use, ref TJoin join)
        where TJoin : struct, IPremiseJoin
    {
        var query = this.visitedParts.Begin(this.storageVersion);
        try
        {
            this.PremisePart(type, polarity, use, ref join, query);
        }
        finally
        {
            this.visitedParts.End(query);
        }
    }

    // A part met at `polarity`: a Function Type's input premises at that polarity, then its parts at theirs (PartVariance, as the slot
    // fixed point composes them). A Closure's call signature is not entered: its slots' positions hold its premises (SlotOf), and a
    // declaration stores no Closure (SPEC 11.6).
    private void PremisePart<TJoin>(BoundType type, int polarity, Koto use, ref TJoin join, uint query)
        where TJoin : struct, IPremiseJoin
    {
        if (!type.CarriesOriginOrSlot)
        {
            return;
        }

        if (type is { Kind: BoundTypeKind.Function, Components: [var inputs, _] })
        {
            this.premiseScanTypes.Clear();
            for (var i = 0; i < inputs.Components.Count; i++)
            {
                this.JoinInputPremises(inputs.Components[i], polarity, use, ref join);
            }
        }

        var parts = this.PartsOf(type);
        for (var i = 0; i < parts.Types.Count; i++)
        {
            var variance = this.PartVariance(type, i, this, null, default);
            if (variance == OriginVariance.Unused)
            {
                continue;
            }

            var sign = ComposePolarity(polarity, variance);
            if (this.FirstVisit(parts.Types[i], query, (byte)(1 << (sign + 1))))
            {
                this.PremisePart(parts.Types[i], sign, use, ref join, query);
            }
        }
    }

    // One input's premises (InputPremises) joined at the polarity `polarity` of its Function Type: a relation as JoinRelation reads it, an
    // equality as both directions, a Type slot as L; a Type argument's own layer (OwnLayer) contributes none.
    private void JoinInputPremises<TJoin>(BoundType input, int polarity, Koto use, ref TJoin join)
        where TJoin : struct, IPremiseJoin
    {
        var at = new UseScope(use);
        var premises = new InputPremises(this, input, this.premiseScanTypes, null, ref at, default);
        try
        {
            while (premises.MoveNext())
            {
                this.OriginProofMetrics?.ScannedPremise();
                var premise = premises.Current;
                if (premise.Slot is { } slot)
                {
                    if (!this.OwnLayer(slot, premise.Shorter))
                    {
                        join.Slot(slot.Symbol!.Root, polarity);
                        join.Origin(premise.Shorter, premise.Shorter, -polarity);
                    }

                    continue;
                }

                var supplied = JoinRelation(premise.Longer!, premise.Shorter, polarity, ref join);
                if (premise.Equality)
                {
                    JoinRelation(premise.Shorter, premise.Longer!, polarity, ref join);
                }
                else if (RelatedBelow(premise.Longer!, premise.Shorter, supplied))
                {
                    premises.SkipNestedLayer();
                }
            }
        }
        finally
        {
            premises.Dispose();
        }
    }

    // SPEC 15.3.5, Input premises (the owner's O-797 (1)): whether a Type slot's premise is one its argument guarantees at the instance's
    // formation: the layer of its original pair (`s/T`), whose target and outer Origin are both the argument's, so its premise is the
    // argument's own well-formedness. Every other premise naming the slot is the input's (`OwnedOrigins(T) outlives` a per-call Origin,
    // another slot, or an annotated pair's own Origin).
    private bool OwnLayer(BoundType slot, BoundOrigin shorter)
        => slot.Symbol is { Kind: BindingSymbolKind.SemanticsTarget } target && ReferenceEquals(shorter, this.PairOuterOrigin(target));

    // The slot fixed point's join at the position the declaration holds the premises' Function Type: an Origin end into each Origin slot
    // it names (AccumulateOrigin's variance arm: no use, no signature reach), a Type slot into its GenericSlot's variance, a Phantom slot
    // at Virtual into none (JoinsAt); whether a join changed the schema (Changed). An end is an occurrence only at Virtual, in every case
    // (no pair layer): a virtual's clause or Constraint can name a slot its signature does not (SPEC 15.3.5, Virtual slots; PLAN G2278),
    // while a stored Function Type's premises name Origins of its inputs, whose occurrences its own walk joined.
    private struct SchemaPremises(Binding binding, DeclarationSchema schema, StoragePosition position) : IPremiseJoin
    {
        internal bool Changed;

        public void Origin(BoundOrigin origin, BoundOrigin by, int polarity)
            => binding.AccumulateOrigin(origin, schema, polarity, default, position == StoragePosition.Virtual ? new(true, default) : default, position, ref this.Changed);

        public void Slot(BindingSymbol slot, int polarity)
        {
            for (var i = 0; i < schema.GenericSlots.Count; i++)
            {
                var generic = schema.GenericSlots[i];
                if (ReferenceEquals(generic.Symbol, slot) && JoinsAt(position, generic.Phantom) && JoinVariance(generic.OriginVariance, PolarityVariance(polarity)) is var joined && joined != generic.OriginVariance)
                {
                    generic.OriginVariance = joined;
                    this.Changed = true;
                }
            }
        }
    }

    // One target's join: the premises' occurrences of the Origin `atom`, grouped as OccurrenceOf groups an occurrence (Grouped: under
    // the meet `by` that names it as an operand, else its own group), or of the Type slot `target`, in its own group (Position).
    private struct TargetPremises(BoundOrigin? atom, BindingSymbol? target) : IPremiseJoin
    {
        internal RegionPosition Position = new(OriginVariance.Unused, default);

        public void Origin(BoundOrigin origin, BoundOrigin by, int polarity)
        {
            if (atom is not null && ContainsOrigin(origin, atom))
            {
                this.Position = Grouped(this.Position, by, atom, PolarityVariance(polarity), default);
            }
        }

        public void Slot(BindingSymbol slot, int polarity)
        {
            if (ReferenceEquals(slot, target))
            {
                this.Position = this.Position.Join(PolarityVariance(polarity), default);
            }
        }
    }
}
