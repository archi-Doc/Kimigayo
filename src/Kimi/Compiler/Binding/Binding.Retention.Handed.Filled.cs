// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Where a contract shows no value that can fill a place (PLAN G2648, part 1; DECISIONS R7-M<g2648>). Temporary: the owner's answer to part 2
// removes this file with its calls, and every place that a callee declares as a borrow is then asked as the call binds it.
// Responsibility: which places ask the bound reading (Links, Bring: Unfilled). At a place that a shown value fills, the body may hand on that value and
//   do no harm, so the bound reading there has a price in ordinary programs; at one that none fills, a body that hands something on there hands on
//   what only the code behind it can have formed.
// Inputs: Compose's values and callables; the declared Origins under the callee's own premises.
// Output: yes where no shown value is proven to fill the place. A value fills it only where it meets it by what its Type shows (Fills), its Origin
//   outlives the place's, and it is a part of an input, or what a callable gives whose own arguments are filled (Fillable, the least fixpoint
//   from the inputs); at a per-call Origin, which the body chooses, a callable gives what lasts as long as what fills its arguments.
// Must not: take a may-answer for a proof, since a place wrongly filled drops a Loan.
public sealed partial class Binding
{
    private readonly HashSet<(int Callable, BoundOrigin? At)> retentionFillable = new(); // Fillable's answer: the callables of the list whose arguments are filled, those at their per-call Origins at At (null: at any).
    private BoundType? retentionDeclaring; // The Type instance that states the callee, whose Origin slots its declared Types name (Retains), null for none.

    // Whether the bound reading is asked at a place, a part as the call binds it beside its declared counterpart (Other), of the callable whose
    // per-call Origins `binder` binds (null: a position of the contract's): the callee declares a borrow there (a place open by value takes its own
    // open part alone, SPEC 8.13.2) that no shown value fills.
    private bool Unfilled(OriginPremiseEnvironment environment, in StatedPart place, Koto? binder)
        => (place.Place & StatedPlace.Inside) == 0 && (place.Other ?? place.Part) is var asked &&
            this.BorrowReferent(this.PlaceBorrow(asked), out var origin, out _) is not null && !this.Filled(environment, asked, NamesPerCall(origin, binder) ? null : origin);

    // Whether a shown value fills a declared place at Origin `at` (null: at any, a place open by value or at a per-call Origin).
    private bool Filled(OriginPremiseEnvironment environment, BoundType place, BoundOrigin? at)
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
                var part = this.retentionPartList[p].Part;
                _ = this.BorrowReferent(part, out var own, out _);
                var chosen = callable >= 0 && NamesPerCall(own, this.retentionHanded[callable].Binder);
                if ((callable < 0 || (!HoldsNoLoan(part) && this.retentionFillable.Contains((callable, chosen ? at : null)))) &&
                    this.Fills(part, place) && (chosen || at is null || own is null || this.Proven(environment, own, at)))
                {
                    return true;
                }
            }
        }

        return false;
    }

    // Whether a part meets a place by what its Type shows: past a borrow whose referent has an open part, which may hold any (Holds), a shown part of
    // the referent is the place's.
    private bool Fills(BoundType part, BoundType place)
    {
        if (!this.Meets(part, place))
        {
            return false;
        }

        if (this.BorrowReferent(part, out _, out _) is not { HasAbstractPart: true } referent || this.Identical(part, place, this.retentionViews.Kept))
        {
            return true;
        }

        var asked = this.BorrowReferent(this.PlaceBorrow(place), out _, out _);
        var (from, count, _) = this.Parts(referent);
        return asked is not null && this.retentionPartList.FindIndex(from, count, shown => shown.Reads == 0 && this.Identical(shown.Part, asked, this.retentionViews.Kept)) >= 0;
    }

    // Which callables are filled (retentionFillable), at each Origin at which the contract or a callable that it hands declares a borrow: each argument
    // open by value and each that is a borrow, at its own Origin or, for a per-call one, at that one. Any other the body may build, and a borrow at
    // `static` or at no Origin (a bound's receiver) it has.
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
                foreach (var at in origins)
                {
                    changed |= !this.retentionFillable.Contains((k, at)) && Array.TrueForAll(TyCtxt.Inputs(this.retentionHanded[k].Declared!), p => Given(p, k, at)) && this.retentionFillable.Add((k, at));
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

        bool Given(BoundType parameter, int k, BoundOrigin? at)
            => Abstract(parameter) ? this.Filled(environment, parameter, null)
                : this.BorrowReferent(parameter, out var origin, out _) is null || origin is null or { Kind: OriginKind.Static } ||
                    this.Filled(environment, parameter, NamesPerCall(origin, this.retentionHanded[k].Binder) ? at : origin);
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
