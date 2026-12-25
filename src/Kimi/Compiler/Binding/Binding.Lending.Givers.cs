// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// What the callables that a contract hands its body give it (SPEC 15.5, 15.6.4), the last question of Binding.Lending.cs.
// Responsibility: whether a call of one gives an asked exclusive layer, and whether one hands the body a raw pointer (HandsRaw).
// Inputs: the callables of a case, listed once (HandedOf), each walked as a value is (Places) and read under its own relations
//   (OriginPremiseRule.Handed); the inputs' places.
// Output: LendingAnswer. A callable gives each exclusive layer of its result that its own contract states (Gifts), and so each Place in it that
//   an input of that layer's Type lends: any layer that none of its inputs lends; one that they lend through no shared layer only where the body
//   has what the call takes, by the same question; none that they lend past a shared layer alone, nor what lies in such a one. It gives one only
//   at an instance that its own contract admits, proven from the declaration's premises (Admitted).
// Invariants: a callable's own names (its per-call Origins, a requirement's own Type parameters, a projection of one) take what they meet as
//   their image, one name one image, and one without an image agrees with anything; a question asked before is a no; a list or a search that
//   its bound cut, and a length that no rule decides, leave the answer open.
// Must not: ask whether the body has the call's other arguments, or record.
public sealed partial class Binding
{
    // The questions that one asked layer may lead to.
    private const int GiversBound = 64;

    private readonly List<HandedCallable> lendingHanded = new(); // The callables of the case (HandedOf).
    private readonly List<LendingGift> lendingGifts = new(); // What they give.
    private readonly List<BoundType?> lendingPointees = new(); // The pointees of the raw layers that they show.
    private readonly List<HeldLayer> lendingAsked = new(); // The layers that Given has asked.
    private readonly LendingImages lendingFree = new(); // For a Place of the contract, which names no callable's name: an asked name agrees with it.
    private LendingAnswer? lendingList; // What the list says where nothing on it gives a layer: No, Open (a part of it is unread), or Yes (it rests on a record). Null: not listed yet.
    private bool lendingLengths; // Whether a comparison met two lengths that no rule decides.

    private void ForgetGivers()
    {
        this.lendingHanded.Clear();
        this.lendingGifts.Clear();
        this.lendingPointees.Clear();
        this.lendingAsked.Clear();
        this.lendingSame.Clear();
        this.lendingList = null;
    }

    // Whether a callable gives an asked layer of `output`: a gift that agrees with it and lasts it, at an instance that the callable's contract
    // admits, where the body has one of the borrows that the call takes it from, or each is given in turn.
    private LendingAnswer Given(in LendingCase at, int output, BoundType referent, BoundOrigin own)
    {
        var answer = this.HandedOf(at);
        this.lendingLengths = false;
        this.lendingAsked.Clear();
        this.lendingAsked.Add(new(referent, own));
        for (var i = 0; i < this.lendingAsked.Count; i++)
        {
            if (i == GiversBound)
            {
                return LendingAnswer.Open;
            }

            var asked = this.lendingAsked[i];
            if (i > 0 && this.LentThrough(at, output, asked.Referent!, asked.Own!))
            {
                return LendingAnswer.Yes;
            }

            foreach (var gift in this.lendingGifts)
            {
                var images = new LendingImages();
                if (this.Lends(at, gift.Place, asked.Referent!, LendingSide.Excuses, images) != LendingAnswer.Yes)
                {
                    continue;
                }

                if (gift.From.Count == 0 && this.Admitted(at, gift, asked.Own!, images) is ConstraintProof.Proven or ConstraintProof.Error)
                {
                    return LendingAnswer.Yes;
                }

                foreach (var taken in gift.From)
                {
                    foreach (var lasting in this.LendingEnds(at, asked.Own!))
                    {
                        var each = new LendingImages(images);
                        var next = new HeldLayer(this.ImageOf(at, taken.Referent!, each), this.ImageOf(taken.Own!, lasting, each));
                        var admitted = this.lendingAsked.Contains(next) ? ConstraintProof.Unknown : this.Admitted(at, gift, asked.Own!, each);
                        if (admitted == ConstraintProof.Error)
                        {
                            return LendingAnswer.Yes; // It rests on a record, as lendingList's.
                        }

                        if (admitted == ConstraintProof.Proven)
                        {
                            this.lendingAsked.Add(next);
                        }
                    }
                }
            }
        }

        return answer == LendingAnswer.No && this.lendingLengths ? LendingAnswer.Open : answer;
    }

    // Until when a borrow that a callable takes may be asked to last where the layer does not say: as the asked layer, or as one that an input lends.
    private BoundOrigin[] LendingEnds(LendingCase at, BoundOrigin own)
        => [own, .. from held in this.heldWalks[1..(at.Contract.Inputs.Length + 1)] from place in held.Places where place is { Kind: HeldPlaceKind.Layer, At.Shared: false, Own: not null } select place.Own];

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
        var listed = this.PremiseSignatures(owner, at.View.Premises!, [.. at.Contract.Inputs, at.Contract.Result], this.lendingHanded, [], at.View.Cases, static (types, requirement, self, reference) => types.HandedRequirement(requirement, self, reference));
        var list = listed ? LendingAnswer.No : LendingAnswer.Open;
        if (list == LendingAnswer.Open && this.retentionContracts.Any(x => x.Contract.Contract!.Requirements.Any(y => y.Symbol.Property is null && !this.types.SignatureFormed(y.Symbol))))
        {
            list = LendingAnswer.Yes; // A requirement whose signature did not form has its record.
        }

        this.lendingHanded.RemoveAll(x => ReferenceEquals(x.Binder, owner));
        for (var input = 1; input < walks; input++)
        {
            this.HandedBy(this.heldWalks[input], owner, []);
        }

        for (var i = 0; i < this.lendingHanded.Count; i++)
        {
            if (i == PlacesBound)
            {
                list = LendingAnswer.Open; // One whose result hands another without end.
                break;
            }

            var giver = this.lendingHanded[i];
            var inputs = giver.Inputs;
            this.AddHandedPremises(at.Environment, giver, Array.ConvertAll(inputs, input => this.InView(input, whole))); // Each with its cases, as the contract's own inputs'.
            for (var input = 0; input < inputs.Length; input++)
            {
                this.CallableValue(at, walks + input, inputs[input], stored: false);
            }

            this.HandedBy(this.CallableValue(at, walks + inputs.Length, giver.Signature.Components[1], stored: true), owner, giver.Chain);
            if (!this.Gifts(at with { LeavesOut = OriginPremiseRules.Of(OriginPremiseRule.Evidence) }, giver, walks, walks + inputs.Length) && list == LendingAnswer.No)
            {
                list = LendingAnswer.Open;
            }
        }

        this.lendingList = list;
        return list;
    }

    // What a callable's own contract states, and those of the callables whose results hand it: their Origin clauses, and that the Types their where
    // clauses name and `inputs`, their parameters' Types, are well formed. Its body assumes them (HandedOf), an instance of it proves them (Admitted).
    private void AddHandedPremises(OriginPremiseEnvironment environment, in HandedCallable callable, BoundType[] inputs)
    {
        foreach (var giver in callable.Chain)
        {
            if (giver.Binder is { } binder)
            {
                this.AddWherePremises(environment, binder, giver.Member, OriginPremiseRule.Handed);
                this.AddStatedPremises(environment, binder, SubstitutionOf(binder, giver.Member) with { Self = giver.Member?.Self }, OriginPremiseRule.Handed);
            }
        }

        foreach (var input in inputs)
        {
            this.AddTypePremises(environment, input, OriginPremiseRule.Handed);
        }
    }

    // SPEC 15.5, 15.6.4: whether the contract of a gift's callable, and of each whose result hands it, admits a call at the images whose layer
    // lasts `own`, by the judges that a call asks, proven from the premises of the declaration: its Constraint Clauses, and each relation that
    // it states (AddHandedPremises) or that the evidence for a clause owes. What a name without an image stands for is the call's to choose, and
    // whether the body has such an argument is unasked (the owner's O-1204, answer (A)): a clause that names one is, and a relation holds where
    // the ends that the name lies between are related.
    // Error: a clause failed, and its record stands.
    private ConstraintProof Admitted(in LendingCase at, in LendingGift gift, BoundOrigin own, LendingImages images)
    {
        var (scope, use, owed) = (at.View.Premises!, at.Contract.Binder, new List<OriginRelation>());
        foreach (var giver in gift.Giver.Chain)
        {
            if (giver is not { Binder: FunctionKoto { TypeConstraints: { } clauses } binder, Member: { } member })
            {
                continue;
            }

            for (var i = 0; i < clauses.Count; i++)
            {
                if (HirTables.Constraint((IsKoto)clauses[i]) is not { } stated)
                {
                    return ConstraintProof.Error;
                }

                images.Chosen = false;
                var image = this.ContractConstraint(this.ImageOf(at, this.SubstituteConstraint(stated, SubstitutionOf(binder, member) with { Self = member.Self }), images), scope, null);
                if (images.Chosen)
                {
                    continue;
                }

                if (this.Prove(image, at.Contract.Owner) is not ConstraintProof.Proven and var proof)
                {
                    return proof;
                }

                owed.AddRange(this.EvidenceOf([image], new(scope, use)));
            }
        }

        foreach (var (part, image) in images.Parts)
        {
            var rewrite = new LendingImage(this, images, null);
            if (part.Kind == BoundTypeKind.AssociatedProjection && this.InView(this.RebuildEachPart(part, OriginVariance.Invariant, ref rewrite), at.View) is var made &&
                !this.HandedName(made) && this.FitOf(at, made, image, null) != LendingFit.Is)
            {
                return ConstraintProof.Unknown; // A projection and its subject met apart.
            }
        }

        var inputs = gift.Giver.Inputs;
        for (var i = 0; i < inputs.Length; i++)
        {
            inputs[i] = this.ImageOf(at, inputs[i], images);
        }

        var environment = this.RentRetention(use);
        try
        {
            this.AddHandedPremises(environment, gift.Giver, inputs);
            this.AddDeclarationPremises(environment, CollectionsMarshal.AsSpan(owed));
            this.AddPremise(environment, gift.Place.At.Bound!, own, false, OriginPremiseRule.Handed, RegionCases.Every);
            return this.Holds(at with { LeavesOut = OriginPremiseRules.Of(OriginPremiseRule.Handed) }, environment.Closure, images) ? ConstraintProof.Proven : ConstraintProof.Unknown;
        }
        finally
        {
            this.ReturnPremises(environment);
        }
    }

    // Whether each relation of a callable's contract holds between the images of its ends.
    private bool Holds(in LendingCase at, OriginPremiseClosure stated, LendingImages images)
    {
        for (var node = 0; node < stated.NodeCount; node++)
        {
            if (this.EndImage(at, stated.Origin(node), images) is not { } shorter)
            {
                continue;
            }

            _ = stated.Close(node, -1, at.Cases);
            for (var i = 0; i < stated.LastWork.Insertions; i++)
            {
                if (this.EndImage(at, stated.Origin(stated.ReachedNode(i)), images) is { } longer && !this.Outlasts(at, longer, shorter))
                {
                    return false;
                }
            }
        }

        return true;
    }

    // The image of an end of a callable's relation (LendingEnd); null: it names one that has none.
    private BoundOrigin? EndImage(in LendingCase at, BoundOrigin? end, LendingImages images)
    {
        var image = new LendingEnd(this, at, images);
        return end is null || (this.MeetImage(end, ref image, out var none) is var read && none) ? null : read;
    }

    // The callables that a value holds; each answers for the contracts of `carried` too, the callables whose results hold it, on every level.
    private void HandedBy(HeldWalk held, Koto owner, HandedCallable[] carried)
    {
        foreach (var callable in held.Callables)
        {
            foreach (var (signature, binder, types) in this.types.Callables(callable))
            {
                if (!ReferenceEquals(binder, owner) && !this.lendingHanded.Exists(x => ReferenceEquals(x.Signature, signature) && ReferenceEquals(x.Binder, binder) && !x.Carried.Except(carried).Any()))
                {
                    this.lendingHanded.Add(new(signature, signature, binder, null, types, null) { Carried = carried });
                }
            }
        }
    }

    // A callable's parameter or result, walked past its shared layers too.
    private HeldWalk CallableValue(in LendingCase at, int index, BoundType type, bool stored)
    {
        var held = this.Rooted(index, this.InView(type, at.View), stored, handed: true, split: true);
        this.Places(held, at.View, past: true);
        this.lendingPointees.AddRange(held.Pointees);
        return held;
    }

    // The gifts of the callable whose inputs are the walks from `first` and whose result is the walk `result`: each Place that the result shows
    // in an exclusive layer that the callable gives, a Loan's only where it gives each that the Loan's argument states at any depth and the
    // argument was read whole. It gives a layer that lies in no other, or in a given one, where no input lends it, or one does through no
    // shared layer. With a gift, the outermost exclusive layers through which an input lends the first of those layers that one lends. Whether
    // each gift is decided: each part was read, as far as it could decide a layer, and the same ones lend each layer of a Loan that one lends.
    private bool Gifts(in LendingCase at, in HandedCallable giver, int first, int result)
    {
        var read = !this.heldWalks[result].Places.Exists(static x => x.Kind is HeldPlaceKind.Undecided or HeldPlaceKind.Left);
        var (asked, given) = (new HashSet<HeldLayer>(), new List<(HeldLayer? Layer, HashSet<HeldLayer> From)> { (null, []) });
        for (var i = 0; i < given.Count; i++)
        {
            foreach (var part in this.heldWalks[result].Places)
            {
                if (part.At.Shared || part.At.Layer != given[i].Layer || (part.Kind == HeldPlaceKind.Layer ? !asked.Add(new(part.Type, part.Own)) : i == 0))
                {
                    continue;
                }

                var (gives, differ, from) = (true, false, given[i].From);
                foreach (var layer in part.Kind == HeldPlaceKind.Layer ? [part] : part.Kind == HeldPlaceKind.Any ? this.CallableValue(at, result + 1, part.Type!, stored: true).Places : [])
                {
                    if (layer is not { Kind: HeldPlaceKind.Layer, Type: { } referent, Own: { } own })
                    {
                        gives &= layer.Kind is HeldPlaceKind.Shown or HeldPlaceKind.Any or HeldPlaceKind.Possible;
                        continue;
                    }

                    var (sources, past, open) = (new HashSet<HeldLayer>(), false, false);
                    for (var input = first; input < result; input++)
                    {
                        foreach (var place in this.heldWalks[input].Places)
                        {
                            open |= place.Kind is HeldPlaceKind.Undecided or HeldPlaceKind.Left;
                            if (this.PathLasts(at, place.At, own) && this.Lends(at, place, referent, LendingSide.Takes, null) != LendingAnswer.No)
                            {
                                past |= place.At.Shared;
                                if (place.At is { Shared: false, Outer: { Referent: not null, Own: not null } taken })
                                {
                                    sources.Add(taken);
                                }
                            }
                        }
                    }

                    read &= sources.Count > 0 || !open;
                    gives &= sources.Count > 0 || !(past || open);
                    differ |= given[i].From.Count == 0 && from.Count > 0 && sources.Count > 0 && !from.SetEquals(sources);
                    from = from.Count > 0 ? from : sources;
                }

                read &= !(gives && differ);
                gives &= !differ;
                if (gives && part.Kind == HeldPlaceKind.Layer)
                {
                    given.Add((new(part.Type, part.Own), from));
                }
                else if (gives)
                {
                    this.lendingGifts.Add(new(giver, part, from));
                }
            }
        }

        return read;
    }

    // Whether a Type is a name of a listed callable: a requirement's own Type parameter, or an abstract Type that names one.
    private bool HandedName(BoundType type) => this.lendingHanded.Exists(x => this.NamesOwn(type, x.Binder));

    // Whether a Type is a Type parameter of `binder` itself, or an abstract Type that names one.
    private bool NamesOwn(BoundType type, Koto? binder)
        => type.IsAbstract && binder is FunctionKoto { GenericArguments: { Count: > 0 } own } function && this.MentionsSlots(type, function, this.AllSlots(own.Count));

    // Whether an Origin is a per-call Origin of a listed callable, or a meet of one.
    private bool HandedName(BoundOrigin origin) => this.lendingHanded.Exists(x => NamesPerCall(origin, x.Binder));

    // A Type as its names' images make it; a name without one stays.
    private BoundType ImageOf(in LendingCase at, BoundType type, LendingImages images)
    {
        images.Made.Clear();
        return this.InView(new LendingImage(this, images, null).Part(type, OriginVariance.Invariant), at.View);
    }

    // A Constraint so.
    private BoundConstraint ImageOf(in LendingCase at, BoundConstraint constraint, LendingImages images) => constraint switch
    {
        { Kind: ConstraintKind.Not, Left: { } operand } => this.NegateConstraint(this.ImageOf(at, operand, images)),
        { Left: { } left, Right: { } right } => this.InternConstraint(new(constraint.Kind, left: this.ImageOf(at, left, images), right: this.ImageOf(at, right, images))),
        { Subject: { } subject } => this.InternConstraint(new(
            constraint.Kind,
            this.ImageOf(at, subject, images),
            constraint.RequiredType is { } required ? this.ImageOf(at, required, images) : null,
            constraint.Contract is { Type: { } reference } ? this.BoundContractReference(this.ImageOf(at, reference, images)) : constraint.Contract,
            constraint.Mask)),
        _ => constraint,
    };

    // An Origin as its names' images make it; a name without one takes `free`, or stays (null).
    private BoundOrigin ImageOf(BoundOrigin origin, BoundOrigin? free, LendingImages images)
        => new LendingImage(this, images, free).Origin(origin, OriginVariance.Invariant);

    // A place that a callable gives, and the exclusive borrows of which any one lends it to the call (none: it needs no borrow of the body's).
    private readonly record struct LendingGift(HandedCallable Giver, HeldPlace Place, HashSet<HeldLayer> From);

    // What the names of callables stand for in one comparison (Parts, Origins), and the parts that ImageOf has made (Made).
    private sealed class LendingImages(LendingImages? from = null)
    {
        internal Dictionary<BoundType, BoundType> Parts { get; } = from is null ? new() : new(from.Parts);

        internal Dictionary<BoundOrigin, BoundOrigin> Origins { get; } = from is null ? new() : new(from.Origins);

        internal Dictionary<BoundType, BoundType> Made { get; } = new();

        internal bool Chosen { get; set; } // Whether ImageOf met a name without an image.
    }

    // The image of EndImage: an abstract Type's atom by what its image stores (none: `static`).
    private readonly struct LendingEnd(Binding binding, LendingCase at, LendingImages images) : IOriginImage
    {
        public BoundOrigin? Of(BoundOrigin atom)
        {
            if (atom.OwnedType is { } owned)
            {
                return binding.ImageOf(at, owned, images) is var type && binding.HandedName(type) ? null : binding.StoredMeet(type, at.Contract.Binder, default) ?? BoundOrigin.Static;
            }

            return binding.ImageOf(atom, null, images) is var image && binding.HandedName(image) ? null : image;
        }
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
        {
            if (images.Origins.TryGetValue(atom, out var known) || !binding.HandedName(atom))
            {
                return known ?? atom;
            }

            images.Chosen |= free is null;
            return free is null ? atom : images.Origins[atom] = free;
        }

        public BoundType Part(BoundType part, OriginVariance row, in PartSite at = default)
        {
            if (images.Parts.TryGetValue(part, out var known) || images.Made.TryGetValue(part, out known))
            {
                return known;
            }

            if (part.IsAbstract && part.Components.Count == 0)
            {
                images.Chosen |= binding.HandedName(part);
                return TryPairLayer(part, out var pair, out var target) && images.Parts.TryGetValue(target, out var met) ? binding.ApplySemantics(pair, met, part.Origin) ?? part : part; // `s/V` where V alone met what it stands for.
            }

            var image = this;
            return images.Made[part] = part.HasAbstractPart || part.CarriesAnyOrigin ? binding.RebuildEachPart(part, row, ref image) : part;
        }
    }
}
