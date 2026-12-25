// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// What the callables that a contract hands its body give it (SPEC 15.5, 15.6.4), the last question of Binding.Lending.cs.
// Responsibility: whether a call of one gives an asked exclusive layer, and whether one hands the body a raw pointer (HandsRaw).
// Inputs: the callables of a case, listed once (HandedOf), each walked as a value is (Places) and read under its own relations
//   (OriginPremiseRule.Handed); the inputs' places.
// Output: LendingAnswer. A callable gives each exclusive layer of its result that its own contract states (Gift): any that none of its inputs
//   lends; one that they lend through no shared layer only where the body has what the call takes, by the same question; none that they lend
//   past a shared layer alone.
// Invariants: a callable's own names (its per-call Origins, a requirement's own Type parameters, a projection of one) take what they meet as
//   their image, one name one image, and one without an image agrees with anything; a question asked before is a no; a list or a search that
//   its bound cut, and a length that no rule decides, leave the answer open.
// Must not: ask whether the body can make the call otherwise (its other arguments, its clauses at the images), or record.
public sealed partial class Binding
{
    // The questions that one asked layer may lead to.
    private const int GiversBound = 64;

    private readonly List<HandedCallable> lendingHanded = new(); // The callables of the case (HandedOf).
    private readonly List<(BoundType? Type, PairCase[] Cases)> lendingSubjects = new(); // PremiseSignatures' walks' subjects, unread here.
    private readonly List<LendingGift> lendingGifts = new(); // What they give.
    private readonly List<BoundType?> lendingPointees = new(); // The pointees of the raw layers that they show.
    private readonly List<BoundType> lendingAsked = new(); // The referents that Given has asked.
    private readonly LendingImages lendingFree = new(); // For a Place of the contract, which names no callable's name: an asked name agrees with it.
    private LendingAnswer? lendingList; // What the list says where nothing on it gives a layer: No, Open (a part of it is unread), or Yes (it rests on a record). Null: not listed yet.
    private bool lendingLengths; // Whether a comparison met two lengths that no rule decides.

    private enum LendingAnswer : byte
    {
        No,
        Open,
        Yes,
    }

    private void ForgetGivers()
    {
        this.lendingHanded.Clear();
        this.lendingSubjects.Clear();
        this.lendingGifts.Clear();
        this.lendingPointees.Clear();
        this.lendingAsked.Clear();
        this.lendingSame.Clear();
        this.lendingList = null;
    }

    // Whether a callable gives an asked layer of `output`: a gift that agrees with it and lasts it, where the body has one of the borrows that
    // the call takes it from, or each is given in turn.
    private LendingAnswer Given(in LendingCase at, int output, BoundType referent, BoundOrigin own)
    {
        var answer = this.HandedOf(at);
        this.lendingLengths = false;
        this.lendingAsked.Clear();
        this.lendingAsked.Add(referent);
        for (var i = 0; i < this.lendingAsked.Count; i++)
        {
            if (i == GiversBound)
            {
                return LendingAnswer.Open;
            }

            if (i > 0 && this.LentThrough(at, output, this.lendingAsked[i], own))
            {
                return LendingAnswer.Yes;
            }

            foreach (var gift in this.lendingGifts)
            {
                var images = new LendingImages();
                if (this.FitOf(at, gift.Referent, this.lendingAsked[i], images) != LendingFit.Is || !this.Outlasts(at, this.ImageOf(gift.Own, own, images), own))
                {
                    continue;
                }

                if (gift.From.Length == 0)
                {
                    return LendingAnswer.Yes;
                }

                foreach (var taken in gift.From)
                {
                    var asked = this.ImageOf(at, taken, images);
                    if (!this.lendingAsked.Contains(asked))
                    {
                        this.lendingAsked.Add(asked);
                    }
                }
            }
        }

        return answer == LendingAnswer.No && this.lendingLengths ? LendingAnswer.Open : answer;
    }

    // SPEC 15.5 (the owner's O-1121, answer (B)): whether the contract hands its body a callable that shows a raw layer whose pointee is not
    // proven Owned. Safe code gets an exclusive borrow past a shared layer from a call alone, whose own contract is judged, and a body that
    // knows an abstract Type by its premises alone gets a raw layer to its content from a callable that they hand it.
    private LendingAnswer HandsRaw(in LendingCase at)
    {
        var (list, owner) = (this.HandedOf(at), at.Contract.Owner);
        return this.lendingPointees.Exists(x => x is null || this.ProveOwned(x, owner) != ConstraintProof.Proven) ? LendingAnswer.Yes : list == LendingAnswer.No ? LendingAnswer.No : LendingAnswer.Open;
    }

    // The callables that a contract hands its body in a case, listed once: its premises' Callable bounds and requirements, what its inputs hold,
    // past a shared layer too, and what the result of one of them holds; each with its relations entered, its gifts and its pointees. Never the
    // judged declaration.
    private LendingAnswer HandedOf(in LendingCase at)
    {
        if (this.lendingList is { } known)
        {
            return known;
        }

        var (owner, walks, whole) = (at.Contract.Owner, at.Contract.Inputs.Length + 1, new RetentionView(at.View.Premises, [], ShownTypes.Own));
        var listed = this.PremiseSignatures(owner, at.View.Premises!, [.. at.Contract.Inputs, at.Contract.Result], this.lendingHanded, this.lendingSubjects, at.View.Cases, static (types, requirement, self, reference) => types.HandedRequirement(requirement, self, reference));
        var list = listed ? LendingAnswer.No : LendingAnswer.Open;
        if (list == LendingAnswer.Open && this.retentionContracts.Any(x => x.Contract.Contract!.Requirements.Any(y => y.Symbol.Property is null && !this.types.SignatureFormed(y.Symbol))))
        {
            list = LendingAnswer.Yes; // A requirement whose signature did not form has its record.
        }

        this.lendingHanded.RemoveAll(x => ReferenceEquals(x.Binder, owner));
        for (var input = 1; input < walks; input++)
        {
            this.HandedBy(this.heldWalks[input], owner);
        }

        for (var i = 0; i < this.lendingHanded.Count; i++)
        {
            if (i == PlacesBound)
            {
                list = LendingAnswer.Open; // One whose result hands another without end.
                break;
            }

            var (signature, binder, instance) = (this.lendingHanded[i].Signature, this.lendingHanded[i].Binder, this.lendingHanded[i].Member);
            if (binder is not null)
            {
                this.AddWherePremises(at.Environment, binder, instance, OriginPremiseRule.Handed);
                this.AddStatedPremises(at.Environment, binder, SubstitutionOf(binder, instance?.Declaring, instance is null ? default : instance.Types, instance is null ? default : instance.Lengths), OriginPremiseRule.Handed);
            }

            var inputs = TyCtxt.Inputs(signature).ToArray();
            for (var input = 0; input < inputs.Length; input++)
            {
                this.AddTypePremises(at.Environment, this.InView(inputs[input], whole), OriginPremiseRule.Handed); // Each with its cases, as the contract's own inputs'.
                this.CallableValue(at, walks + input, inputs[input], stored: false);
            }

            this.HandedBy(this.CallableValue(at, walks + inputs.Length, signature.Components[1], stored: true), owner);
            if (!this.Gifts(at with { LeavesOut = OriginPremiseRules.Of(OriginPremiseRule.Evidence) }, walks, walks + inputs.Length) && list == LendingAnswer.No)
            {
                list = LendingAnswer.Open;
            }
        }

        this.lendingList = list;
        return list;
    }

    // The callables that a value holds.
    private void HandedBy(HeldWalk held, Koto owner)
    {
        foreach (var callable in held.Callables)
        {
            foreach (var (signature, binder, types) in this.types.Callables(callable))
            {
                if (!ReferenceEquals(binder, owner) && !this.lendingHanded.Exists(x => ReferenceEquals(x.Signature, signature) && ReferenceEquals(x.Binder, binder)))
                {
                    this.lendingHanded.Add(new(signature, signature, binder, null, types, null));
                }
            }
        }
    }

    // A callable's parameter or result, walked past its shared layers too.
    private HeldWalk CallableValue(in LendingCase at, int index, BoundType type, bool stored)
    {
        var held = this.Rooted(index, this.InView(type, at.View), stored, input: false, split: true);
        this.Places(held, at.View, past: true);
        this.lendingPointees.AddRange(held.Pointees);
        return held;
    }

    // The gifts of the callable whose parameters are the walks from `first` and whose result is the walk `result`: each exclusive layer that the
    // result shows through no shared layer, with the outermost exclusive layers through which a parameter lends it; none where one lends it
    // past a shared layer alone. Whether each part of them was read, as far as it could decide a layer.
    private bool Gifts(in LendingCase at, int first, int result)
    {
        var read = true;
        foreach (var layer in this.heldWalks[result].Places)
        {
            if (layer is not { Kind: HeldPlaceKind.Layer, At.Shared: false, Type: { } referent, Own: { } own })
            {
                read &= layer.Kind is not (HeldPlaceKind.Undecided or HeldPlaceKind.Left);
                continue;
            }

            var (from, past, open) = (new List<BoundType>(), false, false);
            for (var input = first; input < result; input++)
            {
                var places = this.heldWalks[input].Places;
                foreach (var place in places)
                {
                    open |= place.Kind is HeldPlaceKind.Undecided or HeldPlaceKind.Left;
                    if (!this.Lends(at, place, referent, own))
                    {
                        continue;
                    }

                    past |= place.At.Shared;
                    if (!place.At.Shared && (place.Outer < 0 ? place : places[place.Outer]).Type is { } taken && !from.Contains(taken))
                    {
                        from.Add(taken);
                    }
                }
            }

            if (from.Count > 0 || !(past || open))
            {
                this.lendingGifts.Add(new(referent, own, [.. from]));
            }

            read &= from.Count > 0 || !open;
        }

        return read;
    }

    // Whether a callable's parameter may lend a layer of its result, in the callable's own terms, where what an abstract part holds is the
    // caller's to fix.
    private bool Lends(in LendingCase at, in HeldPlace place, BoundType referent, BoundOrigin own) => place.Kind switch
    {
        HeldPlaceKind.Shown => this.PathLasts(at, place.At, own) && this.MayLend(at, place.Type!, referent),
        HeldPlaceKind.Any or HeldPlaceKind.Possible => this.PathLasts(at, place.At, own),
        HeldPlaceKind.Layer => place is { At.Shared: false, Type: { } held, Own: { } layer } && this.Outlasts(at, layer, own) && this.MayLend(at, held, referent),
        HeldPlaceKind.Undecided or HeldPlaceKind.Left => false,
        _ => throw new InvalidOperationException($"No lending row for {place.Kind} (InternalInvariant)."),
    };

    // Whether a Type is a name of a listed callable: a requirement's own Type parameter, or an abstract Type that names one.
    private bool HandedName(BoundType type)
        => type.IsAbstract && this.lendingHanded.Exists(x => x.Binder is FunctionKoto { GenericArguments: { Count: > 0 } own } binder && this.MentionsSlots(type, binder, this.AllSlots(own.Count)));

    // Whether an Origin is a per-call Origin of a listed callable, or a meet of one.
    private bool HandedName(BoundOrigin origin) => this.lendingHanded.Exists(x => NamesPerCall(origin, x.Binder));

    // A Type as its names' images make it; a name without one stays.
    private BoundType ImageOf(in LendingCase at, BoundType type, LendingImages images)
    {
        images.Made.Clear();
        return this.InView(new LendingImage(this, images, null).Part(type, OriginVariance.Invariant), at.View);
    }

    // An Origin as its names' images make it; a name without one takes `free`.
    private BoundOrigin ImageOf(BoundOrigin origin, BoundOrigin free, LendingImages images)
        => new LendingImage(this, images, free).Origin(origin, OriginVariance.Invariant);

    // A callable's exclusive layer: its referent, its Origin, and the referents of the exclusive borrows of which any one lends it to the call
    // (none: it needs no borrow of the body's).
    private readonly record struct LendingGift(BoundType Referent, BoundOrigin Own, BoundType[] From);

    // What the names of callables stand for in one comparison (Parts, Origins), and the parts that ImageOf has made (Made).
    private sealed class LendingImages
    {
        internal Dictionary<BoundType, BoundType> Parts { get; } = new();

        internal Dictionary<BoundOrigin, BoundOrigin> Origins { get; } = new();

        internal Dictionary<BoundType, BoundType> Made { get; } = new();
    }

    // The rewrite of ImageOf.
    private readonly struct LendingImage(Binding binding, LendingImages images, BoundOrigin? free) : IPartRewrite, IOriginImage
    {
        public BoundOrigin Origin(BoundOrigin origin, OriginVariance row, int place = -1)
        {
            var image = this;
            return binding.MeetImage(origin, ref image, out _);
        }

        public BoundOrigin? Of(BoundOrigin atom)
            => images.Origins.TryGetValue(atom, out var known) ? known : free is not null && binding.HandedName(atom) ? images.Origins[atom] = free : atom;

        public BoundType Part(BoundType part, OriginVariance row, in PartSite at = default)
        {
            if (images.Parts.TryGetValue(part, out var known) || images.Made.TryGetValue(part, out known))
            {
                return known;
            }

            var image = this;
            return images.Made[part] = part.Kind == BoundTypeKind.Parameter ? part : binding.RebuildEachPart(part, row, ref image);
        }
    }
}
