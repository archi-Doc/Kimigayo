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
//   has what the call takes, by the same question; none that they lend past a shared layer alone, nor what lies in such a one; a Loan
//   counts as the borrow that it names. It gives one only at an instance that its own contract admits, proven
//   from the declaration's premises (Admitted).
// Invariants: a callable's own names (its per-call Origins, a requirement's own Type parameters, a projection of one) take what they meet as
//   their image, one name one image, and one without an image agrees with anything; a question asked before is a no; a list or a search that
//   its bound cut, and a length that no rule decides, leave the answer open.
// Must not: ask whether the body has the call's other arguments, or record.
public sealed partial class Binding
{
    // The questions that one asked layer may lead to.
    private const int GiversBound = 64;

    // Trial: an input that may hold no layer needs none; false: the wider rule.
    private static readonly bool LendingSpares = true;

    private readonly List<HandedCallable> lendingHanded = new(); // The callables of the case (HandedOf).
    private readonly List<LendingGift> lendingGifts = new(); // What they give.
    private readonly List<(HandedCallable Giver, List<HeldStep> Steps)> lendingShown = new(); // What the result of each shows, which a body may hand on (Shows).
    private readonly List<BoundType?> lendingPointees = new(); // The pointees of the raw layers that they show.
    private readonly HashSet<HeldPlace> lendingAsked = new(); // The parts that Given has asked, each with what gives it by being handed on (HeldAt.Carriers).
    private readonly HashSet<HeldPlace> lendingHad = new(); // Those that the body can supply.
    private readonly LendingImages lendingFree = new(); // For a Place of the contract, which names no callable's name: an asked name agrees with it.
    private LendingAnswer? lendingList; // What the list says where nothing on it gives a layer: No, Open (a part of it is unread), or Yes (it rests on a record). Null: not listed yet.
    private bool lendingLengths; // Whether a comparison met two lengths that no rule decides.

    private static bool Unread(HeldPlace place) => place.Kind is HeldPlaceKind.Undecided or HeldPlaceKind.Left;

    private void ForgetGivers()
    {
        this.lendingHanded.Clear();
        this.lendingGifts.Clear();
        this.lendingShown.Clear();
        this.lendingPointees.Clear();
        this.lendingAsked.Clear();
        this.lendingHad.Clear();
        this.lendingSame.Clear();
        this.lendingList = null;
    }

    // Whether a callable gives an asked layer of `output`, lent whole or handed on (Gives).
    private LendingAnswer Given(in LendingCase at, int output, in HeldPlace layer)
    {
        var answer = this.HandedOf(at);
        this.lendingLengths = false;
        this.lendingHad.Clear();
        var (gives, known) = (false, -1);
        while (!gives && known < this.lendingHad.Count)
        {
            known = this.lendingHad.Count; // A no may rest on a part that was being asked and is had since: ask again.
            this.lendingAsked.Clear();
            gives = this.Gives(at, output, layer);
        }

        return gives ? LendingAnswer.Yes : this.lendingAsked.Count > GiversBound || (answer == LendingAnswer.No && this.lendingLengths) ? LendingAnswer.Open : answer;
    }

    // SPEC 15.5: a callable gives a layer that its result shows, lent whole (its gifts) or handed on (what it shows), at an instance that its contract
    // admits, where the body can supply what its own inputs lend or show of that layer: from an input, or from a callable by the same question.
    private bool Gives(in LendingCase at, int output, HeldPlace asked)
    {
        if (this.lendingAsked.Count > GiversBound || !this.lendingAsked.Add(asked))
        {
            return false;
        }

        foreach (var gift in this.lendingGifts)
        {
            var images = new LendingImages();
            if (gift.Giver.Holder == output || this.Lends(at, gift.Place, asked.Type!, LendingSide.Excuses, images) != LendingAnswer.Yes)
            {
                continue;
            }

            if (gift.From.Count == 0 && this.Admitted(at, gift.Giver, gift.Place.At.Bound, asked.Own, images) is ConstraintProof.Proven or ConstraintProof.Error &&
                this.Taken(at, output, gift.Giver, gift.Place.At.Bound, asked, new(null, asked.Own), images))
            {
                return true;
            }

            foreach (var taken in gift.From)
            {
                foreach (var lasting in this.LendingEnds(at, asked.Own!))
                {
                    var each = new LendingImages(images);
                    var next = new HeldPlace(HeldPlaceKind.Layer, this.ImageOf(at, taken.Referent!, each), default(HeldAt) with { Givers = asked.At.Givers }, this.ImageOf(taken.Own!, lasting, each));
                    var admitted = this.lendingAsked.Contains(next) && !this.lendingHad.Contains(next) ? ConstraintProof.Unknown : this.Admitted(at, gift.Giver, gift.Place.At.Bound, asked.Own, each);
                    if (admitted == ConstraintProof.Error || (admitted == ConstraintProof.Proven && this.Supplied(at, output, next)))
                    {
                        return true; // Error: it rests on a record, as lendingList's.
                    }
                }
            }
        }

        foreach (var (giver, steps) in this.lendingShown)
        {
            foreach (var carrier in giver.Holder == output ? [] : asked.At.Carriers)
            {
                foreach (var step in steps)
                {
                    var images = new LendingImages();
                    if (Carries(step, carrier) && this.HandsOn(at, step.Type!, carrier.Referent!, images) &&
                        this.Admitted(at, giver, step.At.Bound, carrier.Own, images) is ConstraintProof.Proven or ConstraintProof.Error && this.Taken(at, output, giver, step.At.Bound, asked, carrier, images))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    private bool Supplied(in LendingCase at, int output, HeldPlace asked) => this.lendingHad.Contains(asked) || ((this.LentThrough(at, output, asked) || this.Gives(at, output, asked)) && this.lendingHad.Add(asked));

    // Whether the body can supply each input of a callable that lends or shows the asked layer too, for as long as the part `shown` of its result
    // that gives it (`carrier`: what it hands on, and until when): from an input or a callable that gives one of the values through which that input does.
    private bool Taken(in LendingCase at, int output, HandedCallable giver, BoundOrigin? shown, HeldPlace asked, HeldLayer carrier, LendingImages images)
    {
        var until = carrier.Own;
        if (shown is not null && until is not null && this.HandedName(shown))
        {
            images.Origins.TryAdd(shown, until);
        }

        foreach (var input in giver.Inputs)
        {
            var (sources, types) = (new HashSet<HeldPlace>(), new List<BoundType> { this.ImageOf(at, input, images) });
            for (var i = 0; i < types.Count; i++)
            {
                if (this.Spared(types[i]))
                {
                    continue;
                }

                var walk = this.Rooted(at.Contract.Inputs.Length + 1, types[i], stored: false, handed: true, split: true);
                this.Places(walk, at.View, past: true);
                types.AddRange(from type in walk.Callables from x in this.types.Callables(type) where !Array.Exists(TyCtxt.Inputs(x.Signature), this.Leads) select x.Signature.Components[1]);
                if (this.Shows(at, walk.Steps, [carrier]))
                {
                    sources.Add(asked with { At = default(HeldAt) with { Givers = asked.At.Givers, Sharing = carrier } });
                }

                foreach (var place in walk.Places)
                {
                    var shows = place is { Kind: HeldPlaceKind.Layer, Type: { } referent, Own: { } layer } && this.FitOf(at, referent, asked.Type!, null) == LendingFit.Is && this.Outlasts(at, layer, asked.Own!);
                    if ((shows || (place.Kind is HeldPlaceKind.Shown or HeldPlaceKind.Any && this.Lends(at, place, asked.Type!, LendingSide.Excuses, null) == LendingAnswer.Yes)) &&
                        (until is null || (place.At.Bound ?? place.Own) is not { } bound || this.Outlasts(at, bound, until) || this.Outlasts(at, bound, shown!)))
                    {
                        var outer = place.At.Outer ?? new(place.Type, place.Own);
                        sources.Add(place.At.Shared
                            ? asked with { At = default(HeldAt) with { Givers = asked.At.Givers, Sharing = place.At.Sharing } }
                            : new(HeldPlaceKind.Layer, outer.Referent, default(HeldAt) with { Givers = asked.At.Givers }, outer.Own));
                    }
                }
            }

            var supplied = sources.Count == 0;
            foreach (var source in sources)
            {
                supplied = supplied || this.Supplied(at, output, source);
            }

            if (!supplied)
            {
                return false;
            }
        }

        return true;
    }

    // Trial: whether an input of a callable may hold no layer: an empty Array or Slice, a case that holds none, whatever each part of it may hold,
    // and, for one call, a borrow of such a value.
    private bool Spared(BoundType type) => LendingSpares && (type.Kind == BoundTypeKind.Array || type.Symbol?.LibraryDeclaration is KimiDeclarationId.Slice or KimiDeclarationId.UniqSlice ||
        (AdtDef.CaseTypes(this.types, type) is { } cases && Array.Exists(cases, this.Free)) ||
        (AdtDef.IsStruct(type) && Enumerable.Range(0, AdtDef.Count(type)).All(i => this.Free(AdtDef.FieldType(this.types, type, i))) && (AdtDef.Base(this.types, type) is not { } root || this.Free(root))) ||
        (type.Kind == BoundTypeKind.Tuple && type.Components.All(this.Free)) ||
        (this.BorrowReferent(type, out var own, out _) is { } referent && own is not null && this.HandedName(own) && this.Free(referent)));

    private bool Free(BoundType? type) => type is not null && (!this.Leads(type) || this.Spared(type));

    // Until when a borrow that a callable takes may be asked to last where the layer does not say: as the asked layer, or as one that an input lends.
    private BoundOrigin[] LendingEnds(LendingCase at, BoundOrigin own)
        => [own, .. from held in this.heldWalks[1..(at.Contract.Inputs.Length + 1)] from place in held.Places where place is { Kind: HeldPlaceKind.Layer, At: { Shared: false, Givers: null }, Own: not null } select place.Own];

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
            this.HandedBy(this.heldWalks[input], owner, [], this.heldWalks[input].Places.Exists(static x => Asked(x)) ? input - 1 : null);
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
            this.AddCallablePremises(at.Environment, giver.Chain, Array.ConvertAll(inputs, input => this.InView(input, whole)), OriginPremiseRule.Handed); // Each with its cases, as the contract's own inputs'.
            for (var input = 0; input < inputs.Length; input++)
            {
                this.CallableValue(at, walks + input, inputs[input]);
            }

            var result = this.CallableValue(at, walks + inputs.Length, giver.Signature.Components[1]);
            this.lendingShown.Add((giver, [.. result.Steps]));
            this.HandedBy(result, owner, giver.Member is null && !Array.Exists(TyCtxt.Inputs(giver.Signature), this.Leads) ? giver.Carried : giver.Chain, giver.Holder); // One that states nothing and takes nothing that lends answers for nothing.
            if (!this.Gifts(at with { LeavesOut = OriginPremiseRules.Of(OriginPremiseRule.Evidence) }, giver, walks, walks + inputs.Length) && list == LendingAnswer.No)
            {
                list = LendingAnswer.Open;
            }
        }

        this.lendingList = list;
        return list;
    }

    // What the contracts of callables state, one and those whose results hand it, under `rule`: their Origin clauses, and that the Types their where
    // clauses name and `inputs`, their parameters' Types, are well formed. A body assumes them (HandedOf, LendingRowOf), an instance proves them
    // (Admitted).
    private void AddCallablePremises(OriginPremiseEnvironment environment, HandedCallable[] chain, BoundType[] inputs, OriginPremiseRule rule)
    {
        foreach (var giver in chain)
        {
            if (giver.Binder is { } binder)
            {
                this.AddWherePremises(environment, binder, giver.Member, rule);
                this.AddStatedPremises(environment, binder, SubstitutionOf(binder, giver.Member) with { Self = giver.Member?.Self }, rule);
            }
        }

        foreach (var input in inputs)
        {
            this.AddTypePremises(environment, input, rule);
        }
    }

    // SPEC 15.5, 15.6.4: whether the contract of a callable, and of each whose result hands it, admits a call at the images whose result shows a
    // part that lasts `own` (null: the part is copied or moved), `bound` its path's, by the judges that a call asks, proven from the premises
    // of the declaration: its Constraint Clauses, and each relation that it states (AddCallablePremises) or that the evidence for a clause owes.
    // What a name without an image stands for is the call's to choose, and whether the body has such an argument is unasked (the owner's
    // O-1204, answer (A)): a clause that names one is, and a relation holds where the ends that the name lies between are related.
    // Error: a clause failed, and its record stands.
    private ConstraintProof Admitted(in LendingCase at, in HandedCallable callable, BoundOrigin? bound, BoundOrigin? own, LendingImages images)
    {
        var (scope, use, owed) = (at.View.Premises!, at.Contract.Binder, new List<OriginRelation>());
        foreach (var giver in callable.Chain)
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

        var inputs = callable.Inputs;
        for (var i = 0; i < inputs.Length; i++)
        {
            inputs[i] = this.ImageOf(at, inputs[i], images);
        }

        var environment = this.RentRetention(use);
        try
        {
            this.AddCallablePremises(environment, callable.Chain, inputs, OriginPremiseRule.Handed);
            this.AddDeclarationPremises(environment, CollectionsMarshal.AsSpan(owed));
            if (own is not null)
            {
                this.AddPremise(environment, bound!, own, false, OriginPremiseRule.Handed, RegionCases.Every);
            }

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
    private void HandedBy(HeldWalk held, Koto owner, HandedCallable[] carried, int? holder)
    {
        foreach (var callable in held.Callables)
        {
            foreach (var (signature, binder, types) in this.types.Callables(callable))
            {
                if (!ReferenceEquals(binder, owner) && !this.lendingHanded.Exists(x => ReferenceEquals(x.Signature, signature) && ReferenceEquals(x.Binder, binder) && (x.Holder is null || x.Holder == holder) && !x.Carried.Except(carried).Any()))
                {
                    this.lendingHanded.Add(new(signature, signature, binder, null, types, null) { Carried = carried, Holder = holder });
                }
            }
        }
    }

    // A callable's parameter or result, walked past its shared layers too.
    private HeldWalk CallableValue(in LendingCase at, int index, BoundType type)
    {
        var held = this.Rooted(index, this.InView(type, at.View), stored: false, handed: true, split: true);
        this.Places(held, at.View, past: true);
        this.lendingPointees.AddRange(held.Pointees);
        return held;
    }

    // The gifts of the callable whose inputs are the walks from `first` and whose result is the walk `result`: each Place that the result shows in an
    // exclusive layer that the callable gives. Each layer answers for itself: one that lies in no other, or in a given one, is given where no input
    // lends it, or one does through no shared layer. With a gift, the outermost exclusive layers through which an input lends the first of its layers
    // that one lends. Whether each part was read, as far as it could decide a layer.
    private bool Gifts(LendingCase at, HandedCallable giver, int first, int result)
    {
        var lent = this.heldWalks[first..result].Where((_, i) => !this.Spared(this.InView(giver.Inputs[i], at.View))).SelectMany(static x => x.Places).ToArray();
        var (read, open) = (!this.heldWalks[result].Places.Exists(Unread), Array.Exists(lent, Unread));
        var (asked, given) = (new HashSet<HeldLayer>(), new List<(HeldLayer? Layer, HashSet<HeldLayer> From)> { (null, []) });
        for (var i = 0; i < given.Count; i++)
        {
            foreach (var part in this.heldWalks[result].Places)
            {
                if (part.At.Layer != given[i].Layer || (part.Kind == HeldPlaceKind.Layer ? part.At.Shared || !asked.Add(new(part.Type, part.Own)) : part.At.Shared || i == 0))
                {
                    continue;
                }

                if (part is not { Kind: HeldPlaceKind.Layer, Type: { } referent, Own: { } own })
                {
                    this.lendingGifts.Add(new(giver, part, given[i].From)); // An unbound layer lends nothing.
                    continue;
                }

                var lenders = Array.FindAll(lent, x => this.PathLasts(at, x.At, own) && this.Lends(at, x, referent, LendingSide.Takes, null) != LendingAnswer.No);
                var sources = (from x in lenders where x is { At: { Shared: false, Outer: { Referent: not null, Own: not null } } } select x.At.Outer!.Value).ToHashSet();
                read &= sources.Count > 0 || !open;
                if (sources.Count > 0 || !(open || Array.Exists(lenders, static x => x.At.Shared)))
                {
                    given.Add((new(referent, own), given[i].From.Count > 0 ? given[i].From : sources));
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
