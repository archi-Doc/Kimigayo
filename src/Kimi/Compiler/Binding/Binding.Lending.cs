// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// SPEC 15.5's one fact of a contract (LendingContract; TyCtxt.SharedLending, memoized per declaration; DECISIONS R7-M418), the rows the
// declaration check judges (Binding.Origins.SharedLending.cs).
// Responsibility: per Semantics case of the declaration, each exclusive layer of the result, or of storage the callable may write, that an
//   input lends only past a shared layer, where no input lends it otherwise and no callable that the contract hands its body gives it.
// Inputs: the declaration's own contract, what its values reach (Places, Binding.HeldPlaces.cs), its own premises, read only once a layer is
//   asked, and the callables that the contract hands its body (Binding.Lending.Givers.cs).
// Output: SharedLendingFact: its rows (LendingRow), the sites whose walk took Binding's height limit (Limits), and whether a contract with no
//   body has more cases than are judged (Beyond).
// Invariants: every case that is judged is judged by itself, in Types that hold no pair layer; no lender past a shared layer is formed for a layer that
//   an input lends through none; an undecided part rests a layer only where it could decide it (SPEC 23.1.2); it records nothing itself.
// Must not: prove a referent Owned (the check's), read a body, a pun or a raw layer that states no Origin, or read what a conformance's
//   evidence owes (15.5 judges the contract alone).
public sealed partial class Binding
{
    // The Semantics cases judged of a contract with no body.
    private const int LendingCasesBound = 1024;

    private readonly List<LendingRow> lendingRows = new(); // The rows, per computation.
    private readonly List<Koto> lendingLimits = new(); // The sites whose walk took the height limit, per computation.
    private readonly List<(Koto Held, Koto Asked)> lendingBinders = new(); // The Function Types that a comparison is inside of, by their Binders.
    private readonly HashSet<(BoundType Held, BoundType Asked)> lendingSame = new(); // The pairs that one comparison has read, a shared pair once.

    // Who asks whether a place lends a layer (Lends).
    private enum LendingSide : byte
    {
        Excuses, // An input through no shared layer, and what a callable gives: whether it lends it for sure.
        Accuses, // An input past a shared layer: whether it may.
        Takes, // A handed callable's own parameter: whether it may, in that callable's terms.
    }

    private enum LendingAnswer : byte
    {
        No,
        Open,
        Yes,
    }

    // Whether a Place's Type is the asked one: under no binding, under one that the premises leave open, or always.
    private enum LendingFit : byte
    {
        No,
        May,
        Is,
    }

    // What SPEC 15.5's questions leave out: the relations of the callables that a contract hands its body, and what a conformance's evidence owes.
    private static OriginPremiseRules LendingLeavesOut => OriginPremiseRules.Of(OriginPremiseRule.Handed).With(OriginPremiseRule.Evidence);

    // SPEC 15.5's fact of a declaration's own contract (TyCtxt.SharedLending): the contract as its callers read it (LendingContractOf), then
    // the rows (LendingRows) under its own premises.
    internal SharedLendingFact SharedLending(BindingSymbol owner, bool setter)
    {
        if (this.LendingContractOf(owner, setter) is not { } contract)
        {
            return SharedLendingFact.None;
        }

        var scope = this.ConstraintScope(contract.Owner);
        var view = new RetentionView(scope, [], ShownTypes.Own);
        OriginPremiseEnvironment? environment = null;
        try
        {
            this.retentionViews = (new(scope, [], ShownTypes.Kept), view);
            contract = contract with { Inputs = Array.ConvertAll(contract.Inputs, input => this.InView(input, view)), Result = this.InView(contract.Result, view) };
            if (contract.Callee is { } callee)
            {
                this.DeclareSignature(callee, DeclaredTarget(callee, null), contract.Inputs);
            }

            this.ResetRetention(contract.Callee, scope);
            environment = this.LendingEnvironment(contract);
            var beyond = this.LendingRows(environment, contract, scope);
            return this.lendingRows.Count == 0 && this.lendingLimits.Count == 0 && !beyond ? SharedLendingFact.None : new([.. this.lendingRows], [.. this.lendingLimits], beyond);
        }
        finally
        {
            this.EndRetention(environment);
            this.heldWalks.ForEach(static held => held.Clear()); // Between two contracts none of the lists keeps a Type: it may be of the program, or of the library's layer.
            this.lendingRows.Clear();
            this.lendingLimits.Clear();
            this.heldLeadsParts.Clear();
            this.ForgetGivers();
        }
    }

    // SPEC 15.5's asked layer: an exclusive one at any depth of what the call gives or may store, whose referent its form does not already make Owned.
    private static bool Asked(in HeldPlace place)
        => place is { Kind: HeldPlaceKind.Layer, At.Stored: true, Own: not null, Type: { } referent } && (referent.CarriesAnyOrigin || referent.HasAbstractPart);

    // Whether no binding makes an abstract part a known one: in the case `owner`, a pair's Target is the whole argument, whose outer Semantics is
    // owner, so no borrow, handle or raw pointer (SPEC 8.1.2, 15.5: in each admitted Semantics case).
    private static bool OwnerTarget(in LendingCase at, BoundType open, BoundType known)
        => known.Kind == BoundTypeKind.Semantics && open is { IsAbstract: true, Symbol: { Kind: BindingSymbolKind.SemanticsTarget } target } &&
            PairCase.Of(at.View.Cases, target) is { Semantics: SemanticsKind.Owner };

    // The contract as its callers read it, with no Subst: a function's (an accessor's with a body is its executing function's), a Closure
    // literal's over its Value signature, its call receiver (`R/Env during`, ClosureReceiver; Env by value where R is Owner) at input 0, and
    // an accessor requirement's, its receiver and its input. Null where a signature did not form, whose record stands, and where no Type of
    // the contract names an Origin or an abstract part: each referent is Owned by its form then, and a Closure's receiver Origin, a row of the
    // module's atom column, is formed for no question (G622, R7-M19).
    private LendingContract? LendingContractOf(BindingSymbol owner, bool setter)
    {
        if (owner.Property is { } property)
        {
            var accessor = setter ? property.Setter : property.Getter;
            BoundType[] taken = (accessor.Receiver, accessor.Input) switch
            {
                ({ } receiver, { } input) => [receiver, input],
                ({ } receiver, null) => [receiver],
                (null, { } input) => [input],
                _ => [],
            };
            return accessor is { IsPresent: true, Result: { } given } && Asks([.. taken, given]) ? new(accessor.Binder, null, taken, given, accessor.Binder, null, null, Bodyless: true) : null;
        }

        var callee = (FunctionKoto)owner.Declaration;
        var binder = OriginBinder(callee);
        if (!callee.IsAnonymous)
        {
            return this.types.Instances(owner, null, out var inputs) is { } result && Asks([.. inputs, result]) ? new(callee, callee, inputs, result, binder, binder.Parent, null, callee is { Body: null, ExpressionBody: null }) : null;
        }

        if (HirTables.TypeOf(callee) is not { Kind: BoundTypeKind.Closure } closure || ClosureDef.Of(closure)?.Signature is null)
        {
            return null;
        }

        var signature = this.ClosureDefinitionSignature(closure)!;
        return Asks([closure, signature]) ? new(callee, callee, [this.ClosureReceiver(callee, this.types.ClosureReceiverIn(closure), closure), .. TyCtxt.Inputs(signature)], signature.Components[1], binder, binder.Parent, TyCtxt.HeldType(closure), Bodyless: false) : null;

        static bool Asks(ReadOnlySpan<BoundType> types)
        {
            var asks = false;
            foreach (var type in types)
            {
                asks |= type.CarriesAnyOrigin || type.HasAbstractPart;
            }

            return asks;
        }
    }

    // The rows of a contract, case by case, where some layer is not lent in every case (LentInEveryCase); its answer: whether it has more cases
    // than are judged. A declaration with a body rests on its CaseLimit record past the bound of its body's cases (CheckCaseBound), which one with
    // no body does not have.
    private bool LendingRows(OriginPremiseEnvironment environment, in LendingContract contract, BindingScope scope)
    {
        var (count, premised) = (this.CaseCount(contract.Owner), false);
        if ((count > PairBinder.CaseBound && !contract.Bodyless) ||
            (count > 1 && this.LentInEveryCase(new(environment, contract, new(scope, [], ShownTypes.Own), RegionCases.Every, LendingLeavesOut), ref premised)))
        {
            return false;
        }

        if (count > LendingCasesBound)
        {
            return true;
        }

        var each = this.Cases(contract.Owner, LendingCasesBound);
        try
        {
            while (each.MoveNext())
            {
                var at = new LendingCase(environment, contract, new(scope, this.types.InternCases(each.Current), ShownTypes.Own), each.Cases, LendingLeavesOut);
                if (!this.LendingRowsIn(at, ref premised))
                {
                    this.lendingRows.Clear(); // A premise read took a Limit, whose record stands.
                    return false;
                }
            }
        }
        finally
        {
            each.Dispose();
        }

        return false;
    }

    // Whether an input lends each layer that some case asks through no shared layer whatever the case is: at a place below no pair layer, by
    // relations of every case. No case is judged then, nor where a premise read took a Limit.
    private bool LentInEveryCase(in LendingCase at, ref bool premised)
    {
        var shares = this.Shares(at, split: false);
        for (var output = CallRetention.ResultOutput; shares && output < at.Contract.Inputs.Length; output++)
        {
            foreach (var place in this.heldWalks[output + 1].Places)
            {
                if (Asked(place) && !premised && !(premised = this.LendingPremises(at.Environment, at.Contract)))
                {
                    return true;
                }

                if (place is { Kind: HeldPlaceKind.Left, At.Stored: true } || (Asked(place) && !this.LentThrough(at, output, place)))
                {
                    return false;
                }
            }
        }

        return true;
    }

    // A contract's value in a case, walked through no shared layer.
    private HeldWalk LendingValue(in LendingCase at, int output, bool split)
    {
        var type = this.CaseType(output < 0 ? at.Contract.Result : at.Contract.Inputs[output], at.View.Cases); // Formed already (SharedLending).
        this.LendingPlaces(at, output, this.Rooted(output + 1, type, stored: output < 0, handed: false, split), past: false);
        return this.heldWalks[output + 1];
    }

    // Places under the value's own site, so a part past Binding's height limit is recorded at the Type as written, and its site kept.
    private void LendingPlaces(in LendingCase at, int output, HeldWalk held, bool past)
    {
        var site = this.OpenRetentionSite(at.Contract.Callee, output);
        var (written, refused) = this.RunningLimit();
        this.Places(held, at.View, past);
        var refuses = written is not null && !refused && this.RecordedFailure(written) == BindingRequirement.TypeHeightLimit; // This walk took the limit.
        if (refuses && !this.lendingLimits.Contains(written!))
        {
            this.lendingLimits.Add(written!);
        }

        this.Restore(site);
    }

    // Walks a case's values through no shared layer; whether an input shows a value past one, or the walk's bound left a step of it. Without that
    // no layer has a row, whatever the result holds, which is not walked then: a chain of heirs, each with its `init`, forms no Type of its
    // results. `split`: the view gives each pair layer its case.
    private bool Shares(in LendingCase at, bool split)
    {
        var shares = false;
        for (var input = 0; input < at.Contract.Inputs.Length; input++)
        {
            var held = this.LendingValue(at, input, split);
            shares |= held.Waiting.Count > 0 || held.Steps.Exists(static x => x.At is { Shared: true, Givers: null }) || held.Places.Exists(static x => x.Kind == HeldPlaceKind.Left);
        }

        if (shares)
        {
            _ = this.LendingValue(at, CallRetention.ResultOutput, split);
        }

        return shares;
    }

    // One case's rows: each asked layer's; for a value whose layers the walk's bound left unmet, one that asks without end, its first row or,
    // where it has none, the limit's. The premises enter once, at the first asked layer of any case; false where they took a Limit.
    private bool LendingRowsIn(in LendingCase at, ref bool premised)
    {
        var inputs = at.Contract.Inputs.Length;
        this.ForgetGivers();
        if (!this.Shares(at, split: true))
        {
            return true;
        }

        for (var output = CallRetention.ResultOutput; output < inputs; output++)
        {
            var (places, count) = (this.heldWalks[output + 1].Places, this.lendingRows.Count);
            var unmet = places.Exists(static x => x is { Kind: HeldPlaceKind.Left, At.Stored: true });
            for (var p = 0; p < places.Count && !(unmet && this.lendingRows.Count > count); p++)
            {
                if (!Asked(places[p]))
                {
                    continue;
                }

                if (!premised && !(premised = this.LendingPremises(at.Environment, at.Contract)))
                {
                    return false;
                }

                this.LendingRowOf(at, output, places[p]);
            }

            if (unmet && this.lendingRows.Count == count)
            {
                this.LendingPast(at);
            }

            for (var input = 0; unmet && input < inputs && this.lendingRows.Count == count; input++)
            {
                if (input != output && this.heldWalks[input + 1].Places.Exists(static x => x.At is { Shared: true, Givers: null } || x.Kind == HeldPlaceKind.Left))
                {
                    this.lendingRows.Add(new(output, null, output, Limit: true));
                }
            }
        }

        return true;
    }

    // Every input walked past its shared layers too.
    private void LendingPast(in LendingCase at)
    {
        for (var input = 0; input < at.Contract.Inputs.Length; input++)
        {
            this.LendingPlaces(at, input, this.heldWalks[input + 1], past: true);
        }
    }

    // SPEC 15.5 for one asked layer of `output`: one that is lent through no shared layer (LentThrough) has no row, and nothing past one is formed
    // then; else the first input that lends it past one is its row. A part that decides nothing rests it. A step that the
    // walk's bound left waiting may hide either, a shared layer behind it too, so it makes the row a limit's: no unread part answers. A layer
    // that a callable gives, which the contract hands its body, is no row (Given). In the result of a callable that the contract gives, what the
    // path's callables state holds beside the declaration's own premises: in an environment of that layer's own.
    private void LendingRowOf(in LendingCase at, int output, in HeldPlace asked)
    {
        if (this.LentThrough(at, output, asked))
        {
            return;
        }

        this.LendingPast(at);
        if (asked.At.Givers is null)
        {
            if (asked.At.Sharing is null || !this.LentThrough(at, output, asked))
            {
                this.LendingRowPast(at, output, asked);
            }

            return;
        }

        var callables = asked.At.Callables;
        _ = this.HandedOf(at); // Listed by the declaration's premises alone.
        this.retentionEnvironments.Clear();
        var (environment, whole) = (this.LendingEnvironment(at.Contract), new RetentionView(at.View.Premises, [], ShownTypes.Own));
        try
        {
            this.AddCallablePremises(environment, callables, [.. callables.SelectMany(static x => x.Inputs).Select(x => this.InView(x, whole))], OriginPremiseRule.Input);
            _ = this.LendingPremises(environment, at.Contract);
            var inside = at with { Environment = environment };
            if (!this.LentThrough(inside, output, asked))
            {
                this.LendingRowPast(inside, output, asked);
            }
        }
        finally
        {
            this.ReturnPremises(environment);
        }
    }

    // LendingRowOf of a layer that no input lends through no shared layer, every input walked past its shared ones.
    private void LendingRowPast(in LendingCase at, int output, in HeldPlace asked)
    {
        var (referent, own) = (asked.Type!, asked.Own!);
        var (rests, limit, lender, left) = (false, false, -1, -1);
        for (var input = 0; lender < 0 && input < at.Contract.Inputs.Length; input++)
        {
            for (var p = 0; lender < 0 && input != output && p < this.heldWalks[input + 1].Places.Count; p++)
            {
                var place = this.heldWalks[input + 1].Places[p];
                left = left < 0 && place.Kind == HeldPlaceKind.Left ? input : left;
                if (place is { At: { Shared: true, Givers: null }, Kind: not (HeldPlaceKind.Layer or HeldPlaceKind.Left) } && this.PathLasts(at, place.At, own))
                {
                    rests |= place.Kind == HeldPlaceKind.Undecided;
                    var answer = this.Lends(at, place, referent, LendingSide.Accuses, null);
                    (lender, limit) = (answer == LendingAnswer.No ? -1 : input, answer == LendingAnswer.Open);
                }
            }
        }

        if (lender < 0 && (rests || left < 0))
        {
            return;
        }

        var (given, carriers) = (this.Given(at, output, asked), asked.At.Carriers);
        for (var i = 0; given != LendingAnswer.Yes && i < this.lendingShown.Count; i++)
        {
            given = this.lendingShown[i].Giver.Holder != output && this.Shows(at, this.lendingShown[i].Steps, carriers, this.lendingShown[i].Giver) ? LendingAnswer.Yes : given;
        }

        if (given != LendingAnswer.Yes)
        {
            this.lendingRows.Add(new(output, referent, lender < 0 ? left : lender, limit || lender < 0 || given == LendingAnswer.Open || this.LeftUnshared(at)));
        }
    }

    // Whether an asked layer has no row whatever lies past a shared one: an input lends it through no shared layer, or shows there, on a path that
    // lasts it, a part that decides nothing. In a callable's result, or in what it writes, its parameters lend as the inputs do, and one that is a
    // callable which takes nothing that lends lends what it gives. The layer may be one that a callable takes, with names of its own (Given).
    // Nothing is written through a shared layer, so the body may hand on what it was given (Shows): what an input, such a parameter or the result
    // of a callable that the contract hands it (LendingRowPast) shows needs no lender. For a layer in its own target storage, an input, or a
    // parameter of a callable on the path (`held`), hands on nothing, and lends only through no shared layer and for no longer than each borrow on
    // the path lasts, the outermost by well-formedness; nor does a callable count there that only it holds (HandedCallable.Holder; SPEC 15.5). This
    // is read once the inputs are walked past their shared layers (LendingRowOf).
    private bool LentThrough(in LendingCase at, int output, in HeldPlace asked)
    {
        var (own, carriers, inputs, takes, held) = (asked.Own!, asked.At.Carriers, at.Contract.Inputs.Length, new List<BoundType>(), new List<int> { output });
        foreach (var callable in asked.At.Callables)
        {
            held.AddRange(from x in asked.At.Givers! where x.Giver == callable && x.Parameter >= 0 select inputs + takes.Count + x.Parameter);
            takes.AddRange(callable.Inputs);
        }

        for (var input = 0; input < inputs + takes.Count; input++)
        {
            var holds = held.Contains(input);
            if (input >= inputs)
            {
                var taken = this.Rooted(inputs + 1, this.InView(takes[input - inputs], at.View), stored: false, handed: true, split: true);
                this.Places(taken, at.View, past: true);
                takes.AddRange(from type in taken.Callables from x in this.types.Callables(type) where !holds && !Array.Exists(TyCtxt.Inputs(x.Signature), this.Leads) select x.Signature.Components[1]);
            }

            var walk = this.heldWalks[Math.Min(input, inputs) + 1];
            if (!holds && this.Shows(at, walk.Steps, carriers, null))
            {
                return true;
            }

            foreach (var place in walk.Places)
            {
                if (place.At is { Shared: false, Cased: false, Givers: null } && (place.Kind == HeldPlaceKind.Undecided || this.Lends(at, place, asked.Type!, LendingSide.Excuses, this.lendingFree) == LendingAnswer.Yes) &&
                    this.PathLasts(at, holds ? place.At with { Layer = place.At.Outer } : place.At, own))
                {
                    return true;
                }
            }
        }

        return false;
    }

    // Whether the steps of a value show one that gives an asked part by being handed on (HeldAt.Carriers): a Place that lasts for a borrow of it,
    // which the payload of a handle held by value does not; a handle anywhere; a callable, which nothing copies, through no shared layer.
    // `giver`: the callable whose result the value is, at an instance that its contract admits.
    private bool Shows(in LendingCase at, List<HeldStep> steps, HeldLayer[] carriers, HandedCallable? giver)
    {
        foreach (var carrier in carriers)
        {
            foreach (var step in steps)
            {
                if (carrier is { Referent: { } shared, Own: var until } && step is { Type: { } shown, At: { Cased: false, Givers: null } path } &&
                    (until is null ? !path.Shared || shared.Kind == BoundTypeKind.Semantics : path.Bound is not null))
                {
                    var images = giver is null ? null : new LendingImages();
                    if (this.HandsOn(at, shown, shared, images) &&
                        (giver is { } callable ? this.Admitted(at, callable, path.Bound, until, images!) is ConstraintProof.Proven or ConstraintProof.Error : until is null || this.Outlasts(at, path.Bound!, until)))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    // Whether a value of one Type gives one of another as an argument gives its parameter (SPEC 15.6.1): the fit is the one walk that a selected
    // call's is (JudgeCallFit), and each Origin relation of it is asked of this contract's premises; a Function part is a whole contract, compared
    // by the same walk. `images`: those of the callable's names that the shown Type states, for which alone FitOf is asked here.
    private bool HandsOn(in LendingCase at, BoundType shown, BoundType asked, LendingImages? images)
    {
        if (images is not null)
        {
            _ = this.FitOf(at, shown, asked, images);
            shown = this.ImageOf(at, shown, images);
        }

        var (facts, parts, positions) = (this.comparisonFacts, this.relationParts, this.relationPositions);
        var (fact, part, position) = (facts.Count, parts.Count, positions.Count);
        var fits = new RelationWalk(this, this, at.Contract.Owner, facts, parts, positions, OriginPart.Everywhere).Fits(shown, asked);
        for (var i = position; fits && i < positions.Count; i++)
        {
            var (longer, shorter) = (positions[i].Longer, positions[i].Shorter);
            (longer, shorter) = images is null ? (longer, shorter) : (this.ImageOf(longer, shorter, images), this.ImageOf(shorter, longer, images));
            fits = this.Outlasts(at, longer, shorter) && (!positions[i].Equality || this.Outlasts(at, shorter, longer));
        }

        for (var i = part; fits && i < parts.Count; i++)
        {
            fits = parts[i].Actual.Kind != BoundTypeKind.Function || new RelationWalk(this, this, at.Contract.Owner, OriginPart.Contract).Fits(parts[i].Actual, parts[i].Expected, parts[i].Variance);
        }

        facts.RemoveRange(fact, facts.Count - fact);
        parts.RemoveRange(part, parts.Count - part);
        positions.RemoveRange(position, positions.Count - position);
        return fits;
    }

    // Whether the walk's bound left a step of some input through no shared layer waiting: it might excuse any layer.
    private bool LeftUnshared(in LendingCase at)
        => this.heldWalks[1..(at.Contract.Inputs.Length + 1)].Exists(static held => held.Places.Exists(static x => x is { Kind: HeldPlaceKind.Left, At: { Shared: false, Givers: null } }));

    // SPEC 15.5's one table: whether a place that a value reaches lends a layer of `referent`, for the side that asks; for how long is
    // PathLasts'. An exclusive layer lends what it refers to, which has its own place, so the layer itself has no row; a part that nothing
    // read has none either, and each reader rests on it or takes the limit. What an abstract part holds a body does not know; that of a contract
    // with no body does, but for the contract's own Type parameters, which its caller fixes and no conformance does, and past a shared layer of
    // its Self alone (O-1112, question 3); there it lends too where the contract hands the body a callable that shows a raw layer (O-1121; Open:
    // that list was cut). In a callable's parameter it is the caller's to fix. What a View Target that is not Sealed hides lends as an abstract
    // part does there (O-1268), and never excuses. `images`: FitOf's.
    private LendingAnswer Lends(in LendingCase at, in HeldPlace place, BoundType referent, LendingSide side, LendingImages? images)
    {
        switch (place.Kind)
        {
            case HeldPlaceKind.Layer or HeldPlaceKind.Undecided or HeldPlaceKind.Left:
                return LendingAnswer.No;
            case HeldPlaceKind.Any:
                return LendingAnswer.Yes;
            case HeldPlaceKind.Shown:
                return (side == LendingSide.Excuses ? this.FitOf(at, place.Type!, referent, images) == LendingFit.Is : this.MayLend(at, place.Type!, referent)) ? LendingAnswer.Yes : LendingAnswer.No;
            case HeldPlaceKind.Possible:
                return side == LendingSide.Takes || (at.Contract.Bodyless && (side == LendingSide.Excuses ? !this.NamesOwn(place.Type!, at.Contract.Callee) : IsContractSelf(place.Type))) ? LendingAnswer.Yes : side == LendingSide.Accuses ? this.HandsRaw(at) : LendingAnswer.No;
            case HeldPlaceKind.Hidden:
                return side == LendingSide.Accuses ? this.HandsRaw(at) : LendingAnswer.No;
            default:
                throw new InvalidOperationException($"No lending row for {place.Kind} (InternalInvariant).");
        }
    }

    // Whether a Place of a Type may be lent for a layer of `referent`: one that only a binding makes the asked Type (MayBeOne) is not where it is
    // Owned, as the referent is too under that binding.
    private bool MayLend(in LendingCase at, BoundType held, BoundType referent)
        => this.FitOf(at, held, referent, null) is var fit && (fit == LendingFit.Is || (fit == LendingFit.May && this.MayBeOne(held, referent, at.View.Premises) && this.ProveOwned(held, at.Contract.Owner) != ConstraintProof.Proven));

    // Whether a borrow formed on a path may last an Origin of the contract (HeldAt.Bound).
    private bool PathLasts(in LendingCase at, in HeldAt path, BoundOrigin own) => path.Bound is { } bound ? this.Outlasts(at, bound, own) : path.Shared;

    private bool Outlasts(in LendingCase at, BoundOrigin longer, BoundOrigin shorter)
    {
        if (ReferenceEquals(longer, shorter))
        {
            return true;
        }

        var (a, b) = (this.PremiseNode(at.Environment, longer), this.PremiseNode(at.Environment, shorter));
        this.AddProjectionPremises(at.Environment); // The law of a projection that only an end names.
        return at.Environment.Closure.Entails(a, b, at.Cases, at.LeavesOut) == OriginEntailment.Proven;
    }

    // Whether a held Type is the asked one, both as the case's view reads them, their Origins equal by the premises (SameOrigin): always; under a
    // binding alone, where an abstract part meets another Type, or two lengths no rule decides; or never. `images`: what the names of callables
    // on the held side stand for, filled as they are met, one of the asked side agreeing with anything (Binding.Lending.Givers.cs); null: no
    // name is one, each side read as its own contract states it.
    private LendingFit FitOf(in LendingCase at, BoundType held, BoundType asked, LendingImages? images)
    {
        this.lendingSame.Clear();
        return this.PartFit(at, held, asked, images);
    }

    // FitOf of one pair of parts: the least fit of what they hold. A per-call Origin belongs to its Function Type alone (SPEC 15.3.4), so it is
    // the one of the same input of the other's. A pair read once is not read again.
    private LendingFit PartFit(in LendingCase at, BoundType held, BoundType asked, LendingImages? images)
    {
        if (images is not null && this.HandedName(asked))
        {
            return TryPairLayer(asked, out _, out var some) && this.DirectTarget(held) is { } own ? this.PartFit(at, own, some, images) : LendingFit.Is;
        }

        if (images is not null && this.HandedName(held))
        {
            var image = this.ImageOf(at, held, images);
            if (!this.HandedName(image))
            {
                return this.PartFit(at, image, asked, new());
            }

            images.Parts.TryAdd(held, asked);
            return TryPairLayer(held, out _, out var target) && this.DirectTarget(asked) is { } direct ? this.PartFit(at, target, direct, images) : LendingFit.Is;
        }

        if ((ReferenceEquals(held, asked) && images is null) || !this.lendingSame.Add((held, asked)))
        {
            return LendingFit.Is;
        }

        if ((held.IsAbstract || asked.IsAbstract) && !ReferenceEquals(this.types.Erase(held), this.types.Erase(asked)))
        {
            return OwnerTarget(at, held, asked) || OwnerTarget(at, asked, held) ? LendingFit.No : LendingFit.May;
        }

        if (!IdentityClasses.SameHead(this.types, held, asked))
        {
            return LendingFit.No;
        }

        var decided = LengthsAgree(held, asked) == ConstraintProof.Proven;
        this.lendingLengths |= !decided;
        var binders = this.lendingBinders.Count;
        if (held.Binder is { } mine && asked.Binder is { } theirs)
        {
            this.lendingBinders.Add((mine, theirs));
        }

        var (left, right) = (this.PartsOf(held), this.PartsOf(asked));
        var same = held.Origin is not { } p || asked.Origin is not { } q || this.SameOrigin(at, p, q, images);
        for (var i = 0; same && i < left.Origins.Count; i++)
        {
            same = this.SameOrigin(at, left.Origins[i], right.Origins[i], images);
        }

        var fit = !same ? LendingFit.No : decided ? LendingFit.Is : LendingFit.May;
        for (var i = 0; fit != LendingFit.No && i < left.Types.Count; i++)
        {
            fit = (LendingFit)Math.Min((byte)fit, (byte)this.PartFit(at, left.Types[i], right.Types[i], images));
        }

        this.lendingBinders.RemoveRange(binders, this.lendingBinders.Count - binders);
        return fit == LendingFit.No && held.IsAbstract ? LendingFit.May : fit; // A binding may make two instances of one projection one Type, whatever their parts are.
    }

    // Whether two Origins at one place are equal by the premises, a name of the held side read at its image, else at the asked Origin.
    private bool SameOrigin(in LendingCase at, BoundOrigin p, BoundOrigin q, LendingImages? images)
    {
        foreach (var (mine, theirs) in this.lendingBinders)
        {
            if (NamesPerCall(p, mine))
            {
                var same = p.Operands.Count == q.Operands.Count && (p.Operands.Count != 0 || (ReferenceEquals(q.Binder, theirs) && p.InputIndex == q.InputIndex));
                for (var i = 0; same && i < p.Operands.Count; i++)
                {
                    same = this.SameOrigin(at, p.Operands[i], q.Operands[i], images);
                }

                return same;
            }
        }

        if (images is not null && this.HandedName(q))
        {
            return true;
        }

        p = images is null ? p : this.ImageOf(p, q, images);
        return this.Outlasts(at, p, q) && this.Outlasts(at, q, p);
    }

    private OriginPremiseEnvironment LendingEnvironment(in LendingContract contract)
    {
        var environment = this.RentRetention(contract.Binder);
        if (contract.Callee is not null)
        {
            this.CollectOriginResolvers(environment);
        }

        return environment;
    }

    // The declaration's own premises (SPEC 15.6.3 "lies within", proven from 15.6.1 and its clauses), entered once at a contract's first asked
    // layer: each input's well-formedness and the result's (OwnPremises), its clauses (AddClausePremises), the enclosing declarations'
    // (ExtractHeldPremises), the projections' edges (AddOwnedParts) and each local region a node names at its value (AddRegionMeet); false
    // where a premise read took a Limit.
    private bool LendingPremises(OriginPremiseEnvironment environment, in LendingContract contract)
    {
        this.OwnPremises(environment, contract.Callee, contract.Inputs, contract.Result, null);
        this.AddClausePremises(environment, contract.Binder, null);
        this.AddConstraintPremises(environment, contract.Binder, null);
        if (this.retentionLimit)
        {
            return false;
        }

        this.ExtractHeldPremises(environment, contract.Enclosing, contract.Held);
        this.AddOwnedParts(environment);
        for (var node = 0; node < environment.Closure.NodeCount; node++)
        {
            this.AddRegionMeet(environment, environment.Closure.Origin(node));
        }

        return true;
    }

    // The running site a retention step opened (OpenRetentionSite: the input's written Type during the check, else the check's query site),
    // and whether it had taken Binding's height limit before the step.
    private (Koto? At, bool Refused) RunningLimit()
        => this.runningSite.Node is { } at ? (at, this.RecordedFailure(at) == BindingRequirement.TypeHeightLimit) : (null, false);

    /// <summary>A row of SPEC 15.5's fact, of one Semantics case: an exclusive layer of the result (Output -1) or of storage that input Output
    /// may write, by its referent (null: layers that the walk's bound left unmet), and the first input that lends it only past a shared layer.
    /// Limit: the bound left the answer open.</summary>
    internal readonly record struct LendingRow(int Output, BoundType? Referent, int Input, bool Limit);

    /// <summary>SPEC 15.5's fact of one contract (TyCtxt.SharedLending). Immutable.</summary>
    internal sealed class SharedLendingFact(LendingRow[] rows, Koto[] limits, bool beyond)
    {
        /// <summary>No row, no limit.</summary>
        internal static readonly SharedLendingFact None = new([], [], false);

        /// <summary>Gets the rows, by case.</summary>
        internal LendingRow[] Rows { get; } = rows;

        /// <summary>Gets the sites whose walk took the height limit, which the declaration check fails again on a memo hit, so a warm pass
        /// keeps the record (an equal problem is the one kept).</summary>
        internal Koto[] Limits { get; } = limits;

        /// <summary>Gets a value indicating whether a contract with no body has more Semantics cases than are judged, and may ask a layer.</summary>
        internal bool Beyond { get; } = beyond;
    }

    // A contract as its callers read it (LendingContractOf): the declaration judged, the callee whose signature its inputs and result are and
    // whose input sites the reads open (null for an accessor requirement), the Binder its clauses are stated at, the declaration its enclosing
    // declarations' walk starts from (null: none), the instance it is read under (ExtractHeldPremises), and whether it has no body (a
    // requirement, a foreign import).
    private readonly record struct LendingContract(Koto Owner, FunctionKoto? Callee, BoundType[] Inputs, BoundType Result, Koto Binder, Koto? Enclosing, BoundType? Held, bool Bodyless);

    // One Semantics case of a contract: the view that its Types are read in, the cases a relation is asked in and what it leaves
    // out: a question inside a handed callable reads that callable's relations (Gifts).
    private readonly record struct LendingCase(OriginPremiseEnvironment Environment, LendingContract Contract, RetentionView View, RegionCases Cases, OriginPremiseRules LeavesOut);
}
