// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// The substitution of a call (SPEC 15.6.4, 10.1 step 5, 15.3.1; PLAN G457, G707).
// - Responsibility: the one value a call's signature and its callee's clauses are read under (CallSubstitution: the callee, the owner of
//   its Type slots, the occurrence of the Type declaring it, its Type and length slots' bindings, the images of its declared Origins and
//   of its per-call atoms, a requirement's or a Contract reference's conforming Self), its one builder for a callee (SubstitutionOf; a
//   selected call's from its plan), its one application (Substitute, to a Type or an Origin; a clause's is SubstituteConstraint), to a
//   Type in a substitution query of its own, which owns the height refusal, and the image of a declared Type under it (DeclaredImage).
//   The substitution core (Binding.TypeRelations: SubstitutePart, SubstituteTypeCore, SubstituteSlotOrigin, AtomImage;
//   SubstituteLength) reads the value, never its columns as separate parameters.
// - Inputs: a candidate's solution (SlotSolution.Substitution), a selected call's plan, a function reference's arguments, a witness
//   comparison's solved images; for a binder's own substitution (a container's clauses at an occurrence of its Type, SubstituteType's
//   slots), the binder's columns alone, with the conforming Type where a Contract's declaration is read for one.
// - Outputs: the Type or clause in the caller's terms; null where a slot the Type names is unbound.
// - Invariants: one application is one pass over both binders: an atom or slot takes its image under the callee, else under the
//   declaring occurrence, and no image is substituted again, so a caller's Type or Origin that names the callee's own or its declaring
//   Type's slots (a call in the callee's body, a call from another member of the same Type) is kept. Declaring is an occurrence of a
//   declaration or null (the value normalizes it). An image past the binder's slots is never read (SlotImage reads by the atom's slot),
//   so the columns are taken as given. Its interned form after selection is Subst (TyCtxt.Substitutions), column for column.
//   A conforming Self is a column of that pass (SPEC 8.4, 8.6.4; PLAN G2883, G402), and the result is only formed in its reader's scope:
//   a Self or a slot that an image names is the reader's own. Either order of two steps is wrong: the arguments first maps the Self that
//   an argument brings (`associate Elem is Mark2<Self>` in Src gives Mark2's `E is K` for Src's Self, not for its Elem), Self first maps
//   the slots that Self's image names (`V.(D<U>).N is D<Self>` in D<U> gives D's `associate M is K` for `V.(D<U>).N.(D<Self>).M`).
//   R7-M153: a substitution Binding builds for a call or a frame holds its slot owner's own columns and the empty chain; only the
//   builder from a Subst (SubstitutionOf(Subst)) sets Chain, the slot owner's TyCtxt.Chain, derived there and never passed in, so a
//   slot the slot owner does not own is read in the chain's column before the declaring occurrence, and a chain column at or past the
//   column picks none.
// - Prohibitions: no site assembles a call's substitution from parts (a second pass for the declaring Type, its own Origin columns); the
//   value holds no verdict.
// - Kept two-step reads (PLAN G457 (R1)), open there, no call's substitution and none of them a model for a new site:
//   - a pattern read before the callee's slots have images, the declaring occurrence's arguments first and the solver's images after:
//     AtCall (an end that a member's declaration writes) and PropertyCalls' Signature (an accessor's pattern, matched by
//     MatchInputOrigins before its Origins are solved); a call's and a function reference's frame seeds a method's container slots from the declaring occurrence, and a
//     requirement call's frame its Self column from the conforming Type, for inference alone (selfcall F1, PLAN G2798: FixCallSlots,
//     FrameSlot), and its substitutions read them from that occurrence and from Self, as here;
//   - a comparison of two signatures, where no call is made: the Origin step of FunctionTypes' Bound (ContractFits; its Type part is
//     the one pass, PLAN G457 (R2) its Origins), CallableContracts' Corresponding and Translate and ContractMatching's parameter read
//     (a witness's signature in the requirement's terms), OriginInheritance's BindContractType and BindContractOrigin (an inherited
//     definition's contract);
//   - an associated Type's formation under its projection (AssociatedOrigins): the projection's substitution, not a call's;
//   - PLAN G2852, a staged removal: an instance's conforming Self (SubstitutionOf(Subst) sets none), a requirement Item's and a
//     requirement's accessor's, which DeclaredImage applies after the pass (its `self`). In the pass an instance's projection of Self (a
//     library witness's `Self.LentItem{step}`) becomes `[2 of i32].LentItem{step}`, which only ContractType's Self arm normalizes here.
//     Removed in one step of the Front joint's merge of dev, or of a later unit: SubstitutionOf(Subst) sets Self = subst.Self, ItemType's
//     and the accessor's substitution Self = the conforming Type, DeclaredImage and ConformProjections drop `self`, and CallerType its
//     `with { Self = call.Self }` (PLAN G2883; the joint still
//     applies it after the pass at each; its ConformProjections, which closes such a projection by ConformanceReference, is what dev
//     lacks); gates MirEffectsTest ADefaultsCopyEntersALibraryWitnessAtItsInstance (4 rows) and RequirementFunctionItemTest, untested.
public sealed partial class Binding
{
    // SPEC 8.6.4, 8.4 (PLAN G2883): a declared Type of the requirement that `call` calls, in the terms of the code at `scope` that calls it, as
    // CallType reads a call's own: one pass, its conforming Self in it, then normalized in that scope, so a Self that the declaring reference
    // or Self's image names is that code's own Contract's, never `call`'s. Its reader: a handed requirement's signature
    // (TyCtxt.RequirementSignatures). StorageInstance reads an instance, whose images name no Contract's Self.
    internal BoundType? CallerType(BoundType type, Subst call, BindingScope scope)
        => this.DeclaredImage(type, this.SubstitutionOf(call) with { Self = call.Self }, scope);

    // A callee's substitution, the one builder: its slots' owner is CallSlotOwner's and its declaring Type the occurrence it is found in.
    private static CallSubstitution SubstitutionOf(
        Koto binder,
        BoundType? declaring,
        ReadOnlySpan<BoundType?> types,
        ReadOnlySpan<BoundLength?> lengths,
        ReadOnlySpan<BoundOrigin> origins = default,
        ReadOnlySpan<BoundOrigin> inputs = default,
        Koto? call = null)
        => new(binder, types, lengths, origins) { Images = new(inputs, null, null, call: call), Declaring = declaring };

    // A function reference's substitution (SPEC 10.5, 15.3.7): its slots and its declaring occurrence; its call Origins stay open until a fit or a
    // call of the value solves them.
    private static CallSubstitution ReferenceSubstitution(FunctionKoto function, BoundType? declaring, ReadOnlySpan<BoundType?> types, ReadOnlySpan<BoundLength?> lengths)
        => SubstitutionOf(function, declaring, types, lengths) with { OpensCallOrigins = true };

    // A selected call's substitution, from its plan's columns (a requirement call's conforming Type its Self).
    private static CallSubstitution SubstitutionOf(FunctionKoto function, CallPlan call)
        => SubstitutionOf(function, call.DeclaringType, call.TypeArguments, call.LengthArguments, call.Origins, call.InputOrigins) with { Self = call.ConformingType };

    // The substitution of `type`'s own declaration at its occurrence: its Type arguments and its Origins (OccurrenceOrigins, whose one Origin
    // of a Borrow's `single` holds), no call's.
    private static CallSubstitution OccurrenceOf(BoundType type, Span<BoundOrigin> single)
    {
        var declaration = type.Symbol!.Declaration;
        return new(declaration, (BoundType[])type.Components, default, OccurrenceOrigins(type, single)) { SlotOwner = declaration };
    }

    // SPEC 8.4.3: what a requirement's declaration writes, at the bound Contract reference `reference` of a conformance and its conforming
    // Type `self`: the Contract's parameters and its containers' are the reference's arguments, and its Self the conforming Type, in one
    // pass, so neither maps a part of the other.
    private static CallSubstitution RequirementAt(BoundType reference, BoundType self)
        => SubstitutionOf(reference.Symbol!.Declaration, reference, default, default) with { Self = self };

    // R7-M153: an interned substitution's, the one builder from a Subst (StorageInstance, InstanceLength, CallerType): its target owns the slots, its
    // Origin binder (an accessor's) the Origins and inputs, and its target's chain (TyCtxt.Chain) numbers the columns past its own.
    private CallSubstitution SubstitutionOf(Subst subst)
    {
        var binder = subst.Binder;
        return new(binder is FunctionKoto function ? OriginBinder(function) : binder, subst.Types, subst.Lengths, subst.Origins)
        {
            SlotOwner = binder,
            Images = subst.Inputs,
            Declaring = subst.Declaring,
            Chain = this.types.Chain(subst.Target),
        };
    }

    // SPEC 10.5, 15.3.7: the same for the reference that formed the Function Item bound by `item` (the static one above).
    private CallSubstitution ReferenceSubstitution(Subst item) => this.SubstitutionOf(item) with { OpensCallOrigins = true };

    // SPEC 7.3, 10.5: the binding of the Function Item that `callee`, a callable value's Type, designates (TyCtxt.SubstOfItem); none for any other callable.
    private CallSubstitution ItemSubstitution(BoundType? callee)
        => CallableCore(callee) is { } item && this.types.SubstOfItem(item) is { } bound ? this.SubstitutionOf(bound) : default;

    // The image of a declared Type, its one maker (a call's part, CallType and SlotSolution.FrameType; a Type that a where clause names,
    // RequireWhereTypes; a handed requirement's part, CallerType; a conformance's requirement, RequirementPart; an instance's Type,
    // StorageInstance; an Item's signature, ItemType; an accessor's, BindPropertyCall): `declared` under its substitution, in one pass,
    // then normalized in `reader`; null where it does not substitute. `reader` has no default: it is the scope of the use that wrote the
    // arguments, or, where the maker has no use (StorageInstance, ItemType), the module's, which states no premise (no program tells the
    // two apart yet: an argument is in normal form in its use's scope). Its terms (SPEC 8.2.3, 8.6.4, 8.15.1; PLAN G2602, G2607):
    // (a) A premise of a scope (an identity, a conformance, the Semantics that a pair `s/T` admits) is asked only of a Type written in
    //     that scope's terms: a declared Type in its declaration's scope, before the substitution, as its formation has read it; its image
    //     in the scope that wrote the arguments (TyCtxt.InstanceScope names it for a contract's instance), never in its binder's. Both can
    //     spell one interned `T`, so no later reader tells them apart.
    // (b) A substitution (the arguments, the declaring Type, a Contract reference, the conforming Self) is applied once, to the declared
    //     Type, by the maker of the image; no reading applies one, and no scope names one. `self` is a conforming Type applied after the
    //     pass, where the substitution does not hold it yet (PLAN G2852, above).
    private BoundType? DeclaredImage(BoundType declared, in CallSubstitution substitution, BindingScope reader, BoundType? self = null)
        => this.Substitute(declared, substitution) is { } image ? this.ContractType(image, reader, self) : null;

    // SPEC 8.1.2: what forms the layers of `selector` under a substitution: its slot's Type argument, or, for a made selector, the image of the Type
    // that it stands for, read in `reader`; null where the substitution binds neither.
    private BoundType? LayerBinding(BindingSymbol selector, in CallSubstitution substitution, BindingScope reader)
    {
        var slot = substitution.Slot(selector.Root, out var column);
        return selector.Selected is not { } selected ? (uint)slot < (uint)column.Length ? column[slot] : null
            : this.SelectedImage(selected, substitution, reader) is var image && (slot >= 0 || !ReferenceEquals(image, selected)) ? image : null;
    }

    // SPEC 8.1.2: the image of the Type `selected` that a made selector stands for, the one that its Self's declaration states (KnownForm) first, read in `reader`.
    private BoundType? SelectedImage(BoundType selected, in CallSubstitution substitution, BindingScope reader)
        => this.Substitute(selected, substitution) is { } image ? this.ContractType(this.KnownForm(image), reader) : null;

    // One outermost application is one query of the substitution table, the value fixed, so a part shared within the Type is substituted
    // once (DECISIONS BU-19).
    private BoundType? Substitute(BoundType type, in CallSubstitution substitution)
    {
        var query = this.substitutedParts.Begin(this.storageVersion);
        try
        {
            var result = this.SubstitutePart(type, substitution, query);
            return OverHeight(result) ? this.RefuseHeight(substitution.Binder) : result; // IMPL A.4: no Type higher than the limit is formed.
        }
        finally
        {
            this.substitutedParts.End(query);
        }
    }

    // An Origin of the callee's declared relations (SPEC 15.6.4 step 3) under the substitution, in the same one pass.
    private BoundOrigin Substitute(BoundOrigin origin, in CallSubstitution substitution)
        => this.SubstituteSlotOrigin(origin, substitution with { Relates = true });

    private readonly ref struct CallSubstitution
    {
        private readonly BoundType? declaring;

        // A binder's own substitution: no Type declares it and no call gives per-call images.
        internal CallSubstitution(Koto binder, ReadOnlySpan<BoundType?> types, ReadOnlySpan<BoundLength?> lengths = default, ReadOnlySpan<BoundOrigin> origins = default)
        {
            this.Binder = binder;
            this.SlotOwner = CallSlotOwner(binder);
            this.Types = types;
            this.Lengths = lengths;
            this.Origins = origins;
            this.Chain = EnclosingChain.Empty;
        }

        // The binder of the Origins and the per-call atoms: the callee, or an accessor's binder.
        internal Koto Binder { get; }

        // The owner of the Type and length slots: CallSlotOwner's, or the binder a slots-only substitution names (SubstituteType).
        internal Koto SlotOwner { get; init; }

        internal ReadOnlySpan<BoundType?> Types { get; init; }

        internal ReadOnlySpan<BoundLength?> Lengths { get; }

        internal ReadOnlySpan<BoundOrigin> Origins { get; }

        // The images of the binder's per-call atoms: its inputs, at a value call of a Closure its reserved atoms, and those that failed.
        internal PerCallImages Images { get; init; }

        // R7-M153: the slot owner's chain, whose columns follow its own; set by SubstitutionOf(Subst) alone (a length term's slots copy it).
        internal EnclosingChain Chain { get; init; }

        // The occurrence of the Type declaring the callee, the second binder; null for a binder's own substitution and for a Type that
        // is no occurrence of a declaration (no Symbol), which has no slots.
        internal BoundType? Declaring
        {
            get => this.declaring;
            init => this.declaring = value?.Symbol is null ? null : value;
        }

        // SPEC 8.4, 8.6.4, 18.2.1 (PLAN G2798): a requirement call's conforming Type (its solve's and its plan's), which its callee's
        // declared Types write as Self, applied in the same one pass: its image is in the caller's terms, so no slot of either binder maps
        // it. Where a Name selects the requirement with no subject Type (an opened Contract's member), its trial's fixed slots carry Self's
        // own parameter (FixedSlots.Self), which maps Self to itself, as null does. At a Contract reference (StoredType; SPEC 8.4) too: the
        // declaration's Self can name its own slots, and the reference's arguments another Contract's Self, the context's (DECISIONS
        // R4-M166), so neither maps a part of the other. Null for every other substitution.
        internal BoundType? Self { get; init; }

        // SPEC 8.1.1, 10.8 (PLAN G2793): a candidate trial's selector evidence per frame slot (SlotFrame.Selectors), a pair binder a source
        // fixed while its slot is unbound; empty in every other substitution. Read by SubstituteConstraint alone (Selector).
        internal ReadOnlySpan<BoundType?> Selectors { get; init; }

        // SPEC 10.5, 15.3.7: whether the binder's call Origins are open, as in a function reference (ReferenceSubstitution), whose value takes them at each fit
        // and each call: a clause that names one (NamesCallOrigin) says nothing yet but where its structure refutes it.
        internal bool OpensCallOrigins { get; init; }

        // Whether an end of a declared relation is read, no Type (PairOuterImage).
        internal bool Relates { get; init; }

        // SPEC 10.8: whether the column is a candidate's frame, in which a declaring container's slots and a requirement's Self follow the owner's
        // own (FrameSlot).
        internal bool Framed { get; init; }

        // SPEC 8.1.1, 10.8: the Types a candidate trial's evidence gave the bare targets of pairs still unbound, per frame slot
        // (SlotFrame.Targets); empty in every other substitution (SlotSolution.FrameType sets it, SubstituteTypeCore reads it).
        internal ReadOnlySpan<BoundType?> Targets { get; init; }

        // The Type kept at the bare target `target` of a pair no evidence has bound; null for any other Type and where none is kept.
        internal BoundType? Target(BoundType target)
            => target is { Kind: BoundTypeKind.TargetProjection, Symbol: { } symbol } && FrameSlot(this.SlotOwner, symbol.Root) is >= 0 and var slot &&
                slot < this.Targets.Length ? this.Targets[slot] : null;

        // Whether the slot owner's column binds the slot.
        internal bool OwnsSlot(int slot) => (uint)slot < (uint)this.Types.Length;

        // The selector evidence of the pair whose original is `pair`, or null where its slot has none (Selectors).
        internal BoundType? Selector(BoundType pair)
            => pair is { Kind: BoundTypeKind.Parameter, Symbol: { } symbol } && FrameSlot(this.SlotOwner, symbol) is >= 0 and var slot &&
                slot < this.Selectors.Length ? this.Selectors[slot] : null;

        // The slot owner's column index of a slot: its own (ContainerSlot), else, only where it owns none, its chain's (ChainSlot).
        internal int ColumnSlot(BindingSymbol parameter)
            => ContainerSlot(this.SlotOwner, parameter) is var own and >= 0 ? own : this.Framed ? FrameSlot(this.SlotOwner, parameter) : this.ChainSlot(parameter, this.Types.Length);

        // R7-M153: a slot's column in the slot owner's chain, picked only below the column's length `columns`; -1 for none.
        internal int ChainSlot(BindingSymbol parameter, int columns) => this.Chain.Index(parameter) is var at && (uint)at < (uint)columns ? at : -1;

        // The slot a Type's symbol names and the column binding it: the slot owner's own or chain column (ColumnSlot), else the declaring
        // occurrence's (the one pass over both binders), which a pair's `o` reads too (PairOuterImage; R7-M153). A constructor's slots are
        // its structure's: a column without them (a plan keeps the callee's own) leaves them to the declaring occurrence. -1 for no symbol
        // and for a symbol neither binder owns.
        internal int Slot(BindingSymbol? parameter, out ReadOnlySpan<BoundType?> column)
        {
            column = this.Types;
            var slot = parameter is null ? -1 : this.ColumnSlot(parameter);
            if (parameter is null || this.OwnsSlot(slot) || this.declaring is null || ContainerSlot(this.declaring.Symbol!.Declaration, parameter) is not (>= 0 and var outer))
            {
                return slot;
            }

            column = (BoundType[])this.declaring.Components;
            return outer;
        }
    }
}
