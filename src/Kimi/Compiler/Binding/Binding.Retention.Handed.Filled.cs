// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Where a contract shows no value that can fill a place (PLAN G2648, part 1; DECISIONS R7-M480). Temporary: the owner's answer to part 2
// removes this file with its calls, and every place that a callee declares as a borrow is then asked as the call binds it.
// Responsibility: which places ask the bound reading (Links, Bring: Unfilled). At a place that a shown value fills, the body may hand on that value and
//   do no harm, so the bound reading there has a price in ordinary programs; at one that none fills, a body that hands something on there hands on
//   what only the code behind it can have formed.
// Inputs: Compose's values and callables; the declared Origins under the callee's own premises.
// Output: yes where no shown value is proven to fill the place. A value fills it only where SPEC forms the place's from what its Type
//   shows (Fills), its Origin outlives the place's (Proven), and it is a part of an input, or of what a callable gives that the contract hands over
//   and whose arguments the body can form (Fillable, the least fixpoint from the inputs); at a per-call Origin, which the body chooses, a callable
//   gives what lasts as long as what fills its arguments. Whether the body may name a shown part (a private Field) is not asked.
// Must not: take a may-answer for a proof, since a place wrongly filled drops a Loan.
public sealed partial class Binding
{
    private readonly HashSet<(int Callable, BoundOrigin? At)> retentionFillable = new(); // Fillable's answer: the callables of the list whose arguments are filled, those at their per-call Origins at At (null: at any).
    private BoundType? retentionDeclaring; // The Type instance that states the callee, whose Origin slots its declared Types name (Retains), null for none.

    // Whether the bound reading is asked at a place, a part as the call binds it beside its declared counterpart (Other), of the callable whose
    // per-call Origins `binder` binds (null: a position of the result, the one storage that shows no old value): the callee declares a borrow there (a place open by value takes its own
    // open part alone, SPEC 8.13.2) that no shown value fills.
    private bool Unfilled(OriginPremiseEnvironment environment, in StatedPart place, Koto? binder)
        => (place.Place & StatedPlace.Inside) == 0 && (place.Other ?? place.Part) is var asked &&
            this.BorrowReferent(this.PlaceBorrow(asked), out var origin, out _) is not null && !this.Filled(environment, asked, NamesPerCall(origin, binder) ? null : origin);

    // Whether a shown value fills a declared place at Origin `at` (null: at any, a place open by value or at a per-call Origin).
    private bool Filled(OriginPremiseEnvironment environment, BoundType place, BoundOrigin? at)
        => this.Reaches(at, (part, chosen) => this.Fills(part, place) &&
            (chosen || at is null || this.BorrowReferent(part.Part, out var own, out _) is null || own is null || this.Proven(environment, own, at)));

    // Whether the body has a value of a Type, by value or behind a borrow, an exclusive access to it with nothing shared above it.
    private bool Has(BoundType type, bool exclusive) => this.Reaches(null, (part, _) => (part.Lends || !exclusive) && this.Identical(part.Part, type, this.retentionViews.Kept));

    // Whether a part that the contract shows its body passes a test: one of an input, or of what a filled callable gives, at `at` where its Origin is a
    // per-call one that the body chooses (`chosen`).
    private bool Reaches(BoundOrigin? at, Func<StatedPart, bool, bool> test)
    {
        foreach (var (declared, callable, row, _) in this.retentionValues)
        {
            if (declared is null || (callable >= 0 && row is null))
            {
                continue; // The Abstract entry, or what a lent place takes.
            }

            var (from, count, _) = this.Parts(declared);
            for (var p = from; p < from + count; p++)
            {
                var part = this.retentionPartList[p];
                _ = this.BorrowReferent(part.Part, out var own, out _);
                var chosen = callable >= 0 && NamesPerCall(own, this.retentionHanded[callable].Binder);
                if ((callable < 0 || this.retentionFillable.Contains((callable, chosen ? at : null))) && test(part, chosen))
                {
                    return true;
                }
            }
        }

        return false;
    }

    // Whether the body can give a place what reading a shown part gives, by what both Types show and a rule of SPEC that forms the one from the other: a
    // whitelist, since no clause of Meets is a proof. A place that is no borrow takes its own Type, which the body owns there or may Copy (SPEC 3.5). A
    // borrow takes its own Type or one formed through it (13.5.5, 13.5.6, 4.8.1): `ref` and `uniq` a part that the referent shows, a whole object only
    // where it is Sealed; a view its own object, that of a handle there, or a base of either (13.6.1); a slice its own run, or one there. An exclusive
    // layer counts only where the body owns it, since what is formed through one behind a layer lasts that layer alone, and an exclusive place needs
    // one with nothing shared between.
    private bool Fills(in StatedPart part, BoundType place)
    {
        var (value, reads, _, _, lends) = part;
        var (owned, layer) = (reads == 0 && lends, this.PlaceBorrow(place));
        var (asked, referent) = (this.BorrowReferent(layer, out _, out var exclusive), this.BorrowReferent(value, out _, out var writes));
        if (this.Identical(value, place, this.retentionViews.Kept))
        {
            return owned || (asked is null ? value.IsAbstract && this.CopyPart(value) : !writes && !exclusive);
        }

        if (asked is null || referent is null || (writes && !owned) || (exclusive && !writes))
        {
            return false;
        }

        var shown = this.Parts(referent);
        if (layer.Kind != BoundTypeKind.Semantics)
        {
            return value.Kind != BoundTypeKind.Semantics ? Asked(referent) : Shown(Run);
        }

        var whole = (value.IsObjectBorrow && Object(referent)) || Shown(Handle);
        return layer.IsObjectBorrow ? whole : Shown(Asked) && (!whole || this.ProveSealed(asked, this.retentionWriter!, QuerySite.Nested) == ConstraintProof.Proven);

        bool Asked(BoundType type) => this.Identical(type, asked, this.retentionViews.Kept);

        bool Run(BoundType type) => (TyCtxt.CoreContent(type) ?? (type.Kind is BoundTypeKind.Array or BoundTypeKind.FixedArray ? type.Components[0] : null)) is { } element && Asked(element);

        bool Handle(BoundType type) => type is { HandleMode: not null, Components: [var held] } && (!exclusive || type.Semantics == SemanticsKind.Obj) && Object(held);

        bool Object(BoundType held) => Asked(held) || (asked.Symbol is { } target && this.DerivesFrom(held.Symbol, target) && Shown(Asked));

        bool Shown(Predicate<BoundType> test)
            => this.retentionPartList.FindIndex(shown.Start, shown.Count, at => at.Reads == 0 && (at.Lends || !exclusive) && test(at.Part)) >= 0;
    }

    // Which callables are filled (retentionFillable), at each Origin at which the contract or a callable that it hands declares a borrow: each that the
    // contract hands over, not one that only another takes (HandedOver), where each part that its arguments hold by value is given.
    private void Fillable(OriginPremiseEnvironment environment)
    {
        if (!this.retentionBinds)
        {
            return;
        }

        var origins = new List<BoundOrigin?> { null };
        this.retentionArgs.ForEach(arg => Origins(arg.Declared, this.retentionHanded[arg.Callable].Binder));
        this.retentionDeclared.ForEach(type => Origins(type, null));
        for (var changed = true; changed;)
        {
            changed = false;
            foreach (var (k, _) in this.retentionComposed)
            {
                var entry = this.retentionHanded[k];
                foreach (var at in origins)
                {
                    changed |= !this.retentionFillable.Contains((k, at)) && HandedOver(entry) &&
                        Array.TrueForAll(TyCtxt.Inputs(entry.Declared!), input => Given(input, entry.Binder, at)) && this.retentionFillable.Add((k, at));
                }
            }
        }

        void Origins(BoundType type, Koto? binder)
        {
            var (from, count, _) = this.Parts(type);
            for (var p = from; p < from + count; p++)
            {
                if (this.BorrowReferent(this.PlaceBorrow(this.retentionPartList[p].Part), out var origin, out _) is not null && !NamesPerCall(origin, binder) && !origins.Contains(origin))
                {
                    origins.Add(origin);
                }
            }
        }

        // A Function part, whose value is of its signature's own Type, has to show; a member and a bound's value are what their receivers say.
        bool HandedOver(in HandedCallable entry)
            => entry.Instance is not { } value || !this.Identical(value, entry.Signature, this.retentionViews.Instantiated) || this.Has(entry.Declared!, false);

        // Whether the body has what it needs to form an argument: every open part and every borrow that the argument holds by value. A borrow is given at
        // its own Origin, for a per-call one at `at`; one at `static` the body may form, and one at no Origin, a bound's receiver, is of a value that it
        // has. What is neither, a scalar, an address, a callable, a holder of given parts, it makes.
        bool Given(BoundType parameter, Koto? binder, BoundOrigin? at)
        {
            var (from, count, _) = this.Parts(parameter);
            for (var p = from; p < from + count; p++)
            {
                var (part, reads, _, _, _) = this.retentionPartList[p];
                var given = reads > 0 || (this.BorrowReferent(part, out var origin, out var exclusive) is { } referent
                    ? origin is { Kind: OriginKind.Static } || (origin is null ? this.Has(referent, exclusive) : this.Filled(environment, part, NamesPerCall(origin, binder) ? at : origin))
                    : !part.IsAbstract || this.Filled(environment, part, null));
                if (!given)
                {
                    return false;
                }
            }

            return true;
        }
    }

    // Whether the callee's own premises prove that one declared Origin outlives another, no relation of a callable that it is handed among them
    // (OriginPremiseRule.Handed).
    private bool Proven(OriginPremiseEnvironment environment, BoundOrigin longer, BoundOrigin shorter)
    {
        if (ReferenceEquals(longer, shorter))
        {
            return true;
        }

        environment.Instance = this.retentionDeclaring;
        var (from, to) = (this.PremiseNode(environment, longer), this.PremiseNode(environment, shorter));
        environment.Instance = null;
        var marks = Reused(ref this.retentionWholeMarks, environment.Closure.NodeCount + 1);
        return environment.Closure.Outlives(from, marks, this.Mark(environment, to, OriginPremiseRules.Of(OriginPremiseRule.Handed), marks));
    }
}
