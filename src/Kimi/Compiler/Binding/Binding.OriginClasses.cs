// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// SPEC 15.6.5's classes of an Origin in a body B, as Binding's judge and the C1-F4 view read them: fixed by the contract (FixedOrigin), fixed
// in B (FixedIn), a region B judges through its sources (RegionIn), an enclosing body's region B reads as its value (CarriedIn, from
// the capture formation's fact, in turn through the regions' values; a region variable, a local input as a slot, PLAN G1756), an Origin
// B judges through the sources the region graph records (SourcesIn) or may bound (BoundableIn), a finite Origin local to B (BodyLocalIn),
// an Origin the view of B classes (ClassedIn), a local region the view classes in B, B's own or an enclosing body's (HasLocalRegionIn),
// an atom B formed (FormedIn), which a Closure's
// inferred result leaves out (SPEC 15.8.2), whether an Origin's anchors outlive every Origin in B (AnchorsTopIn: an anchor of B does,
// and elsewhere it is a fixed Origin with no premise; SPEC 15.6.5's raw sentence,
// 5.2.2), a relation that takes part in region inference
// (ConstrainsRegions, RegionChain), a Refuted relation (RefutesOriginRelation), a pending atom (PendingAtom) and a call's region still
// forming (FormingCallRegion: the view's row 6 marks it for the nested-body limit). They share one rule, the
// view's row 6 (EnclosingAtom; 2a0-D section 3, DECISIONS R4-M101 E5, BU-28): in a Closure body the Origins of its captures, atoms an
// enclosing body formed, are fixed; in a Closure k's body and the bodies nested in it, that row also fixes k's receiver Origin ρ (SPEC
// 15.6.5: a receiver Origin), and until k is classified ρ and k's environment atoms are pending, neither fixed nor finite (DECISIONS
// R4-M126 P5); in the declaration judge's frame (ExecutableBody.Declarations) every body's atoms are, an enclosing body's Origin a
// declaration names being a fixed Origin of it (SPEC 15.3.4; DECISIONS BU-89); in a named function's body, through its declaring body
// (BindingSymbol.DeclaringBody; a root function's is its module's top-level statements), the atoms of the bodies that declare it are
// fixed with no premise. The view's row 5 (OwnCallAtom), B's own call receiver and call result, is another such shared rule, and RunsIn, whether
// the Closure of such an atom is B or encloses it.
// - Inputs: an Origin as the caller has it at its use, and the body that formed the relation (an obligation's Body, or the forming body
//   while binding; no body after binding); the formation context (BoundOrigin.Body, BindingSymbol.DeclaringBody, Binding.ExecutableBodies.cs)
//   and whether a Closure is classified (ClosureDef.Classified).
// - Outputs: the class, read by the judge (Binding.OriginProof.cs, Binding.LocalRegions.cs), the row former (FormBodyRelation,
//   Binding.Obligations.cs), the declaration judge's records (Binding.OriginClauses.cs), the view (Binding.OriginRows.Atoms.cs,
//   ClassifyAtom; its oracle, Binding.OriginRows.Oracle.cs), a local's region Types (Binding.LocalRegions.Types.cs), a Closure's
//   inferred result (Binding.ClosureResults.cs) and Owned's static check (Binding.OwnedConversions.cs); a receiver atom (ReceiverAtom)
//   also by a Callable Constraint's record (Binding.CallableProofs.cs, ReportCallableConstraint), an Origin contract record
//   (Binding.Diagnostics.cs, ReportOriginContract) and a value call's receiver dependence (Binding.ValueCalls.cs, HasEnvironmentOrigin).
//   A raw anchor's modes (AnchorModes) are read by an adaptation's fit (FitsResult) and MirValidator's check of them (LendsRawShared).
//   The walk's regions (CarriedWalk) are read by the view's ValueBinders (Binding.OriginRows.cs; RS-6b).
// - Invariants: AnchorsTopIn reads only the atom's Body.
//   Each class is decided here once, by one predicate that every reader shares; only SourcesIn, CarriedIn, CarriedWalk and
//   FormingCallRegion read state, the region graph's (FormingCallRegion its row's mark, LocalRegion.FixedBy, read once no
//   body is being bound), and the capture formation's with the regions' values (RegionValue),
//   CarriedIn's walk formed once per Closure
//   per region-graph version once no body is being bound (ClosureDef.Walk, its one memo), and while a body is bound its admission over
//   the own entries alone (AdmittedEntry, shared with the walk); the set of the cases that carry a region is formed and read here alone,
//   each reader asking its own cases of it (PatternsIn); a pending atom is tested before any other class.
// - Prohibitions: no proof, judgment or record, and no state but the walk's memo and its pooled path list; no class derived from syntax;
//   no walk while a body is being bound (a carried candidate is complete only once its body is bound, RegionBounded).

using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // CarriedRegions' path (PathRegions), one range per walk from its start, as walks nest (AdmittedEntry, a region's value); reused.
    private readonly List<BoundOrigin> walkPath = new();

    // The regions that a Constraint proof takes, each with the case it is taken in (Take; read and emptied at Final's end, MarkTaken).
    private readonly List<(BoundOrigin Region, BorrowPattern Varying, BorrowPattern Borrows)> taken = new();

    // The C1-F4 view's row 6 (2a0-D section 3): an atom of a body that B's evaluation reaches, B's Closure's evaluating body and so on
    // outward, by the body that formed it or its slot's role (RootOf); in the declaration judge's frame, any body's atom (BU-89).
    internal static bool EnclosingAtom(BoundOrigin atom, ExecutableBody body)
    {
        if (body == ExecutableBody.Declarations)
        {
            return atom.Body.IsBody;
        }

        var role = RoleOf(atom);
        for (var outer = EvaluatingBody(body); outer.IsBody; outer = EvaluatingBody(outer))
        {
            if (RootOf(atom, role, outer))
            {
                return true;
            }
        }

        return false;
    }

    // The C1-F4 view's row 5 (2a0-D section 3; DECISIONS R4-M152): B's own call receiver ρ, once it is not pending, and B's call result:
    // a Closure body's receiver Origin and the call result its published result may name.
    internal static bool OwnCallAtom(BoundOrigin atom, ExecutableBody body)
        => RoleOf(atom) is ProjectionRole.ClosureValue or ProjectionRole.CallResult && DeclaredBy(atom, body) && !PendingAtom(atom);

    // Whether the Closure whose call receiver or call result `atom` is has `body` as its body or encloses it: where the atom is one Origin of
    // `body`, not one that each call of the Closure's value there gives a meaning (its ρ reaches the literal's body through its Type, RootOf).
    internal static bool RunsIn(BoundOrigin atom, ExecutableBody body) => body.IsBody && (DeclaredBy(atom, body) || RunsIn(atom, EvaluatingBody(body)));

    // SPEC 15.6.5: an Origin fixed by the contract: a signature, parameter or receiver Origin, a projection of one, static, or a meet of them.
    internal static bool FixedOrigin(BoundOrigin origin)
    {
        if (origin.Kind == OriginKind.Intersection)
        {
            for (var i = 0; i < origin.Operands.Count; i++)
            {
                if (!FixedOrigin(origin.Operands[i]))
                {
                    return false;
                }
            }

            return true;
        }

        return origin.Kind is OriginKind.Static or OriginKind.Parameter or OriginKind.Input or OriginKind.ConstraintSet;
    }

    // SPEC 15.6.5: an Origin fixed in `body`: by the contract, as `body`'s own call receiver or call result (the view's row 5), or as an
    // enclosing body's atom (a Closure's captures, its receiver Origin ρ and call result in nested bodies) once it is not pending; a meet
    // when each operand is.
    internal static bool FixedIn(BoundOrigin origin, ExecutableBody body)
    {
        if (origin.Kind == OriginKind.Intersection)
        {
            for (var i = 0; i < origin.Operands.Count; i++)
            {
                if (!FixedIn(origin.Operands[i], body))
                {
                    return false;
                }
            }

            return true;
        }

        return FixedOrigin(origin) || OwnCallAtom(origin, body) || (EnclosingAtom(origin, body) && !PendingAtom(origin));
    }

    // SPEC 15.8.2, 15.6.5 (DECISIONS R4-M126 P5): a Closure's receiver Origin ρ or an environment binding's own atom while the Closure
    // is not classified: its receiver mode, by which they read (the receiver resolution, ResolveReceiver), is not known yet, so it is
    // neither fixed nor finite and a relation naming it is a row like any other (ConstrainsRegions; DECISIONS R7-M66).
    internal static bool PendingAtom(BoundOrigin atom)
        => ReceiverAtom(atom) && atom.Binder is Parsing.FunctionKoto binder && HirTables.ClosureStorage(binder) is { Classified: false };

    // SPEC 15.8.2 (DECISIONS R4-M126 P2): an atom of a Closure's call receiver, the Closure value ρ or an environment binding's atom (its
    // own, or a Borrow's of it), which the receiver resolution reads (ResolveReceiver, the step after SuppliedAtUse; DECISIONS R4-M133)
    // and a contract record shows as the closure's call receiver.
    internal static bool ReceiverAtom(BoundOrigin atom)
        => atom is { Kind: OriginKind.Projection, Binder: Parsing.FunctionKoto { IsAnonymous: true } } &&
            RoleOf(atom) is ProjectionRole.ClosureValue or ProjectionRole.Environment;

    // SPEC 15.3.6, 15.6.5: a local region that `body` judges through its sources; an enclosing body's region is fixed in it.
    internal static bool RegionIn(BoundOrigin origin, ExecutableBody body) => IsLocalRegion(origin) && !EnclosingAtom(origin, body);

    // SPEC 15.6.5: whether a relation in `body` takes part in region inference: an end, as the caller has it, not fixed in `body` (finite,
    // an inferred region, a pending atom, or Unbound, whose chains A5 judges through it, R4-M118) or a region at either end (RegionChain);
    // it is a row whatever the premises answer, and any other relation is between fixed Origins, decided by the premises alone (SPEC
    // 15.6.1).
    internal static bool ConstrainsRegions(BoundOrigin longer, BoundOrigin shorter, ExecutableBody body)
        => !FixedIn(longer, body) || !FixedIn(shorter, body) || RegionChain(longer, shorter, body);

    // SPEC 15.3.6, 15.6.1 (the owner's O-655 (a)), 15.6.5: a relation in `body` with a local region of `body` or of an enclosing body at
    // either end, or as a meet's operand there (HasLocalRegionIn), the latter fixed there: the region's value is known only once every
    // body is bound, so A5 alone reads it (UniversalRelations: a region `body` carries equals its value) and Binding leaves a row; the
    // judge answers Unknown for it (JudgeOriginAtoms). A nested body's region is none (the view's row 9).
    internal static bool RegionChain(BoundOrigin longer, BoundOrigin shorter, ExecutableBody body)
        => body.IsBody && (HasLocalRegionIn(longer, body) || HasLocalRegionIn(shorter, body));

    // SPEC 15.6.1: whether a relation is Refuted in `body`: its longer end is a finite Origin local to it and its shorter end fixed in it.
    internal static bool RefutesOriginRelation(BoundOrigin longer, BoundOrigin shorter, ExecutableBody body)
        => (BodyLocalIn(longer, body) || (longer.Exclusive && FormedIn(longer, body))) && FixedIn(shorter, body);

    // SPEC 15.8.2, 15.3.6, 15.3.5 (PLAN G1982): whether `origin` is the fixed Origin with no premise that a Closure's inferred result publishes
    // for a region of its body (FixedResultOrigin; the kind's other producer binds a Type). The body holds with it at `static`, so what a value
    // names through it holds there too: it outlives every Origin, as `static` does (IsTop), and no Origin but `static` is proven to outlive it.
    // It is never `static` itself: Owned of a value that names it is never proven (NeverStatic).
    internal static bool FixedByResult(BoundOrigin origin) => origin is { Kind: OriginKind.ConstraintSet, Binder: Parsing.FunctionKoto { IsAnonymous: true } };

    // SPEC 15.6.4 (PLAN G3471): whether `origin` is a place of a Type read apart (PlacesApart), bound to a declaration. No record names one: a display inside that reading
    // (OwnedOrigin's name) shows where the declaration stands.
    internal static bool IsPlaceApart(BoundOrigin origin) => origin is { Kind: OriginKind.ConstraintSet, Binder: Parsing.DeclarationKoto } && !FixedByResult(origin);

    // SPEC 15.3.6's solver rule for `static` (OriginPremiseRule.Top): whether `origin` outlives every Origin wherever it is read: `static`, or a
    // Closure result's fixed Origin (FixedByResult). No Loan is held at either, so the retention's walks ask this too.
    internal static bool IsTop(BoundOrigin origin) => origin.Kind == OriginKind.Static || FixedByResult(origin);

    // SPEC 15.6.5's raw sentence, 5.2.2: whether each anchor `origin` is or meets outlives every Origin in `body`, an exclusive borrow's
    // every one not at `static` (OriginPremiseClosure.AtStatic): an anchor `body` formed
    // does (RootOf's own-body row), and so does every anchor where no body is named; in a body that carries it, an anchor is a fixed Origin
    // with no premise (no pointer on its path states an Origin, RawAnchor).
    internal static bool AnchorsTopIn(BoundOrigin origin, ExecutableBody body)
    {
        if (origin.Kind == OriginKind.Anchor)
        {
            return !body.IsBody || RootOf(origin, ProjectionRole.None, body);
        }

        for (var i = 0; i < origin.Operands.Count; i++)
        {
            if (!AnchorsTopIn(origin.Operands[i], body))
            {
                return false;
            }
        }

        return true;
    }

    // SPEC 5.2.2, 15.2.3: the modes of the borrows whose raw anchors `origin` is or meets, of those `body` formed (BoundOrigin.Exclusive).
    internal static (bool Shared, bool Exclusive) AnchorModes(BoundOrigin origin, ExecutableBody body)
    {
        if (origin.Kind == OriginKind.Anchor)
        {
            return origin.Body != body ? default : (!origin.Exclusive, origin.Exclusive);
        }

        var modes = default((bool Shared, bool Exclusive));
        for (var i = 0; i < origin.Operands.Count; i++)
        {
            var operand = AnchorModes(origin.Operands[i], body);
            modes = (modes.Shared || operand.Shared, modes.Exclusive || operand.Exclusive);
        }

        return modes;
    }

    // SPEC 15.6.5, 10.8 (Solving), 15.3.4: whether a relation formed in `body`, `source outlives target`, bounds `target` in the region
    // graph: a local region or a Borrow's Origin of `body`, unless it is an enclosing body's atom, fixed in `body`, and a meet. A meet
    // holding an enclosing body's atom and no operand that `body` may bound, such as an enclosing call's solution `(E and region)`,
    // belongs to the body whose call owns the meet, the innermost that roots an operand: a fit formed in `body` bounds it as a binding
    // does where that body classes the longer end (ClassedIn; the waiting part's fit, DECISIONS BU-223 D1c), and a longer end naming
    // `body`'s own atoms, its per-call Origin or a region of it, is `body`'s row (15.3.4: inner per-call Origins cannot escape their
    // binder; DECISIONS BU-28; PLAN G2352). An operand rooted further out is fixed there and takes no bound.
    internal bool BoundableIn(BoundOrigin source, BoundOrigin target, ExecutableBody body)
    {
        if (target.Kind != OriginKind.Intersection)
        {
            return (IsLocalRegion(target) || target.Kind is OriginKind.Projection or OriginKind.Anchor) && !EnclosingAtom(target, body);
        }

        for (var i = 0; i < target.Operands.Count; i++)
        {
            if (this.BoundableIn(source, target.Operands[i], body))
            {
                return true;
            }
        }

        for (var outer = EvaluatingBody(body); outer.IsBody; outer = EvaluatingBody(outer))
        {
            for (var i = 0; i < target.Operands.Count; i++)
            {
                if (RootOf(target.Operands[i], RoleOf(target.Operands[i]), outer))
                {
                    return this.ClassedIn(source, outer);
                }
            }
        }

        return true;
    }

    // SPEC 15.6.5: an Origin that `body` judges through the sources the region graph records for it; an enclosing body's atom, fixed in
    // `body`, is never followed.
    internal bool SourcesIn(BoundOrigin origin, ExecutableBody body) => this.HasRegionBounds(origin) && !EnclosingAtom(origin, body);

    // The C1-F4 view's classes (2a0-D section 3's precedence; DECISIONS R4-M101 E5, BU-102; board C-400: a row's every end is one A5 judges
    // in the body): whether the view of `body` gives `origin` a class: static, a Constraint set or an Unbound end (Dependent, R4-M118); a
    // declaration atom of `body`'s contract (row 1: not ForeignDeclarationAtom); a meet whose every operand is classed; any other atom
    // formed in a body (E5) that is a pending ρ, `body`'s own call atom (row 5), its root (RootOf) or an enclosing body's atom (row 6).
    // Never another declaration's atom (row 1) or another body's root (row 9), an environment binding's of a Closure inside `body` among
    // them, pending or not, which no relation of `body` names. ClassifyAtom classes exactly these (and, in a constructor's slice, its
    // layer's roots); LeavesBodyRows leaves a row only over them, operand by operand, and an Origin that a local's initializer omits takes
    // no other bound (BoundedInitializer; PLAN G2269).
    internal bool ClassedIn(BoundOrigin origin, ExecutableBody body)
    {
        switch (origin.Kind)
        {
            case OriginKind.Static or OriginKind.ConstraintSet or OriginKind.Unbound:
                return true;
            case OriginKind.Parameter or OriginKind.Input:
                return !this.ForeignDeclarationAtom(origin, body);
            case OriginKind.Intersection:
                for (var i = 0; i < origin.Operands.Count; i++)
                {
                    if (!this.ClassedIn(origin.Operands[i], body))
                    {
                        return false;
                    }
                }

                return true;
        }

        var role = RoleOf(origin);
        return (role is not (ProjectionRole.None or ProjectionRole.Place) || origin.Body.IsBody) &&
            ((role == ProjectionRole.ClosureValue && PendingAtom(origin)) || OwnCallAtom(origin, body) || RootOf(origin, role, body) || EnclosingAtom(origin, body));
    }

    // SPEC 15.3.3, 15.3.4: whether `origin` is one that a conformance clause outside `body`'s contract declares and that a relation there puts above another. The
    // solve of a call takes it as a bound of that other (CollectDeclaredRelations), though the relation bounds nothing at a use, so a value that meets it is shorter than what
    // the use gives, and a relation that fails at it alone, at the longer end, is not decided (ComparedAtRegion; A5's located limit). Temporary: goes when no use reads such a
    // relation as a bound (the owner's O-1298).
    internal bool BoundByQuantified(BoundOrigin origin, ExecutableBody body)
    {
        if (origin is not { Kind: OriginKind.ConstraintSet, Binder: Parsing.IdentifierNameKoto name } || OriginOwner(name) is not { } owner || this.InContract(owner, body) ||
            !this.originDeclarations.TryGetValue(owner, out var declared))
        {
            return false;
        }

        foreach (var relation in declared.Relations)
        {
            if (ContainsOrigin(relation.Longer, origin))
            {
                return true;
            }
        }

        return false;
    }

    // SPEC 15.3.6, 15.4.4, 15.6.5's Closure sentence (PLAN G450, G1544, G936): whether `origin` is, or has as a meet operand, a call's
    // region still forming, whose bounds the waiting part gives after selection: in a nested body only its own body's rows decide a
    // relation over it (the view's row 6, EnclosingUnread; A5's nested-body limit). A value that names it is read as recorded, with
    // it as an Origin without a premise (CarriedRegions, PathRegions, CandidateEntries, the body's oracle; PLAN G2678): what such a value
    // outlives holds whatever the region becomes. A call region that a `let` declaration or its call fixed (LocalRegion.FixedBy)
    // is not one, whatever bounds it records: a Closure body that carries it reads it through the sources of its recorded bounds, and a
    // failing chain there is its own record. Nor is a call's slot variable (IsSlotVariable, PLAN G2342): its solve is complete, so one it
    // left without a value is 15.3.6's local region, an inferred region of the body that no waiting part bounds after selection (15.6.5;
    // join-captured). Read once no body is being
    // bound, when every bound of the pass is recorded. A call fixes its regions in RecordOpenings and FixCallRegions (PLAN G1862).
    internal bool FormingCallRegion(BoundOrigin origin)
    {
        if (origin.Kind == OriginKind.Intersection)
        {
            for (var i = 0; i < origin.Operands.Count; i++)
            {
                if (this.FormingCallRegion(origin.Operands[i]))
                {
                    return true;
                }
            }

            return false;
        }

        return IsCallRegion(origin) && !IsSlotVariable(origin) && this.Region(origin) is not { FixedBy: not RegionFixing.None };
    }

    // SPEC 15.3.6 ("No candidate"), 15.6.5: whether `origin`, or an operand of it, is a `let` region with a value in some other case and none
    // in the case whose borrows are `borrows`, where the lower bounds of its row that stand there are regions: they share a reading cycle with
    // it (CaseStrongest), and what its row forms from two such ends is not published (one is: RecordedLower), so it stands there as itself and a failing
    // relation over it is not decided (A5's located limit). A fixed bound, a region of a body around its own among them (RegionIn), shares no cycle: with one
    // that gives nothing the row forms nothing.
    // Temporary: goes when what a row forms from more than one such end is published too (PLAN G3055, ReadInCase).
    internal bool StandsUnread(BoundOrigin origin, BorrowPattern borrows)
    {
        for (var k = 0; k < origin.Operands.Count; k++)
        {
            if (this.StandsUnread(origin.Operands[k], borrows))
            {
                return true;
            }
        }

        if (!SlotRegion(origin) || this.Region(origin) is not { Published.IsEmpty: false } region)
        {
            return false;
        }

        foreach (var entry in region.Published)
        {
            if (this.EntryIn(entry, region.Body, borrows))
            {
                return false;
            }
        }

        var stands = false;
        foreach (var bound in region.Targets)
        {
            if (this.EntryIn(bound, region.Body, borrows))
            {
                stands = InCycle(bound.Origin);
                for (var k = 0; k < bound.Origin.Operands.Count; k++)
                {
                    stands |= InCycle(bound.Origin.Operands[k]);
                }

                if (!stands)
                {
                    return false;
                }
            }
        }

        return stands;

        bool InCycle(BoundOrigin lower) => SlotRegion(lower) && RegionIn(lower, origin.Body);
    }

    // SPEC 15.6.5 (its Closure sentence and last clause; DECISIONS R7-O2 A1), 7.7.2, 8.15.2, 15.3.6 (O-466 (b); D-993's bullet: a region
    // reached through a carried region's candidate is read in turn): the cases in which the body of `function`, a Closure, carries `region`,
    // a local region of an enclosing body, which it reads there as its value (RegionValue; none while it has no answer yet, RegionBounded):
    // a set of the borrow patterns of `varying` (PatternsIn's bits), the binders its definition's cases vary (VaryingBinders; none where
    // that definition has no analyzed case: one case with every binder a borrow), 0 where no case carries it. The one test of
    // carried regions, read once no body is being bound (Final, A5; the owner's O-471 (a)): the Closure's walk (CarriedRegions), formed once
    // per region-graph version (ClosureDef.Walk, WalkVersion; D3: one walk).
    // While a body is bound no walk is read, so no reader sees a set formed from incomplete candidates: an own entry's region answers when
    // the walk's admission admits it (AdmittedEntry: in turn through the evaluating Closures' own entries, each recorded before its header,
    // R7-O2 O2-H, the owner's O-487 (a)), which reads no candidate; its `let` value is complete at its declaration (SPEC 15.4.4) and its
    // `var` candidate has no answer yet. A region reached in turn through a candidate waits for the walk. A Closure that captures no
    // binding naming the region carries nothing, though it is evaluated in one that does, and a region a nested signature only names is
    // not carried by that name: either stays a fixed Origin with no premise (SPEC 15.3.4). Readers: the view's row 6 Value, the body's
    // oracle, StaticOrigin (ValueIn; a Closure's header and body, O-443 (a)) and the walk's admission.
    internal ulong CarriedIn(BoundOrigin region, Parsing.Koto? function, out BorrowPattern varying)
    {
        (varying, var cases) = (BorrowPattern.None, 0UL);
        if (!RegionVariable(region) || ClosurePlan(function) is not { } plan)
        {
            return 0;
        }

        if (this.formingBody.IsBody)
        {
            foreach (var entry in plan.Carried)
            {
                if (ReferenceEquals(entry.Origin, region))
                {
                    varying = this.VaryingBinders(function!) ?? BorrowPattern.None;
                    cases |= PatternsIn(varying, new(entry.Cases.Fixed));
                }
            }

            return cases == 0 ? 0 : cases & this.AdmittedEntry(this.symbols[function!].DeclaringBody, region, varying);
        }

        var walk = this.CarriedRegions(plan, function!);
        varying = plan.WalkVarying;
        foreach (var carried in walk)
        {
            cases |= ReferenceEquals(carried.Region, region) ? carried.Cases : 0;
        }

        return cases;
    }

    // The first region of `body` that `origin` names (RegionIn): itself, or a meet's first such operand; null with none.
    private static BoundOrigin? FirstRegionIn(BoundOrigin origin, ExecutableBody body)
    {
        for (var i = 0; i < AtomCount(origin); i++)
        {
            if (RegionIn(AtomAt(origin, i), body))
            {
                return AtomAt(origin, i);
            }
        }

        return null;
    }

    // SPEC 15.8.2: whether `body` formed `atom`, a Borrow's or a raw anchor: an enclosing body's atom is fixed in it, a pending atom
    // neither.
    private static bool FormedIn(BoundOrigin atom, ExecutableBody body)
        => atom.Kind is OriginKind.Projection or OriginKind.Anchor && !EnclosingAtom(atom, body) && !PendingAtom(atom);

    // SPEC 15.6.5: a finite Origin local to `body`, a Borrow's, whose bound is the body, or a meet with one. The judge splits a meet before it
    // asks (JudgeOriginRelation; LocalRegionSources holds operands, never a meet), so a meet here hides no other operand's failure. An
    // enclosing body's Borrow is fixed in it, a pending atom neither. No raw Borrow's anchor is one (PLAN G2477): an exclusive one's bound
    // excludes `static` alone, so a fixed Origin is not known to outlive it (RefutesOriginRelation names it itself).
    private static bool BodyLocalIn(BoundOrigin origin, ExecutableBody body)
    {
        if (origin.Kind == OriginKind.Projection)
        {
            return FormedIn(origin, body);
        }

        for (var i = 0; i < origin.Operands.Count; i++)
        {
            if (BodyLocalIn(origin.Operands[i], body))
            {
                return true;
            }
        }

        return false;
    }

    // SPEC 15.3.4, 15.6.1, 15.6.5 (RegionChain's end): whether `origin` is, or has as a meet operand, a pending atom or a local region
    // (IsLocalRegion: a local's or binding's region, a body inference variable, a call's open region) that the view classes in `body` as
    // its root by its forming body (BoundOrigin.Body) or as an enclosing body's atom (row 6): HasLocalRegion's set on the atoms of `body`
    // and of the bodies enclosing it. A nested body's region is another body's root there (row 9), which no relation of `body` names
    // (SPEC 15.3.4: inner per-call Origins cannot escape their binder).
    private static bool HasLocalRegionIn(BoundOrigin origin, ExecutableBody body)
    {
        if (PendingAtom(origin) || (IsLocalRegion(origin) && (RootOf(origin, ProjectionRole.None, body) || EnclosingAtom(origin, body))))
        {
            return true;
        }

        for (var i = 0; i < origin.Operands.Count; i++)
        {
            if (HasLocalRegionIn(origin.Operands[i], body))
            {
                return true;
            }
        }

        return false;
    }

    // The same without a pending atom, which is the Origin of a Borrow, finite once the Closure is classified, or of its receiver (SPEC 8.2.3: "an inferred region .. that is no Borrow's own Origin").
    private static bool InferredIn(BoundOrigin origin, ExecutableBody body)
    {
        var inferred = false;
        for (var i = 0; !inferred && i < AtomCount(origin); i++)
        {
            inferred = AtomAt(origin, i) is var atom && !PendingAtom(atom) && HasLocalRegionIn(atom, body);
        }

        return inferred;
    }

    // The capture plan of `function` where it is a Closure (its literal's), the walk's owner; null for any other body.
    private static ClosureDef? ClosurePlan(Parsing.Koto? function)
        => function is Parsing.FunctionKoto { IsAnonymous: true } literal ? HirTables.ClosureStorage(literal) : null;

    // Joins `cases` into the set of the cases that carry `region` in a walk being formed. A region that gains a case moves to the end, so
    // that the walk's loop, at `at`, reads its value for that case too.
    private static void Carry(List<(BoundOrigin Region, ulong Cases)> carried, BoundOrigin region, ulong cases, ref int at)
    {
        for (var i = 0; i < carried.Count; i++)
        {
            if (ReferenceEquals(carried[i].Region, region))
            {
                if ((cases & ~carried[i].Cases) == 0)
                {
                    return;
                }

                cases |= carried[i].Cases;
                carried.RemoveAt(i);
                at -= i <= at ? 1 : 0;
                break;
            }
        }

        if (cases != 0)
        {
            carried.Add((region, cases));
        }
    }

    // RS-6b (`ValueBinders`' row-6 half, OriginRows): the walk CarriedIn reads, exactly the regions r with CarriedIn(r, function) != 0, each a
    // region variable with a nonempty case set (CarryOrigin, CarriedRegions and PathRegions carry region variables alone, Carry stores no
    // empty set); none for a body that is no Closure's. Read once no body is being bound (no walk is read while one is: CarriedIn reads the
    // admission there), the span valid until the region-graph version moves.
    private ReadOnlySpan<(BoundOrigin Region, ulong Cases)> CarriedWalk(Parsing.Koto? function)
    {
        Debug.Assert(!this.formingBody.IsBody, "No walk is read while a body is being bound (RS-6b: ValueBinders reads a formed slice).");
        return ClosurePlan(function) is { } plan ? CollectionsMarshal.AsSpan(this.CarriedRegions(plan, function!)) : [];
    }

    // SPEC 15.6.5: whether `body`, while it is bound, carries a region that `origin` is or meets, or may yet: one that an own entry carries
    // (CarriedIn), or one that a value or a bound recorded so far leads to from there, in the one direction the region's candidate is formed in,
    // which Final's walk may read in turn (CarriedRegions). That direction is its own row's (ReadsLowerBounds; an own relation is no bound for it, 15.3.6): its body is still being bound, so
    // CaseLowers has no answer for it and it is one variable with no other yet (RegionBounded, ReadThrough). Any other region of a body around it
    // is fixed there with no premise; a capture or a bound that a later statement adds is not seen, nor that every upper bound lies on the
    // region's own cycle, so such a valid program keeps the Constraint's record (PLAN G2397).
    private bool MayCarryRegion(BoundOrigin origin, ExecutableBody body)
    {
        var function = body.Definition?.Declaration;
        var work = this.regionWork;
        work.Clear();
        this.regionVisited.Clear();
        foreach (var entry in ClosurePlan(function)?.Carried ?? [])
        {
            if (this.CarriedIn(entry.Origin, function, out _) != 0)
            {
                work.Add(entry.Origin);
            }
        }

        for (var at = 0; at < work.Count; at++)
        {
            var region = work[at];
            if (!this.regionVisited.Add(region))
            {
                continue;
            }

            if (ReferenceEquals(region, origin) || origin.Operands.Contains(region))
            {
                return true;
            }

            work.AddRange(region.Operands);
            if (this.Region(region) is not { } row)
            {
                continue;
            }

            foreach (var value in row.Published)
            {
                work.Add(value.Origin);
            }

            var lowers = ReadsLowerBounds(row.Row.At(BorrowPattern.All), row.Parents.Exists(static x => !x.Own));
            for (var i = 0; i < (lowers ? row.BelowCount : row.Parents.Count); i++)
            {
                work.Add(this.ResolveReceiver(this.CompletedOrigin(lowers ? row.Below(i).Origin : row.Parents[i].Origin)));
            }
        }

        return false;
    }

    // SPEC 15.6.5 (the binding captured in the region's own body or in a Closure body that carries the region in turn): the cases, patterns
    // of `varying`, in which the walk admits `region`, a region an own entry of a Closure names whose evaluating body is `evaluating`: every
    // case where its body is the evaluating body, else those in which the evaluating body's Closure carries it (CarriedIn of that Closure,
    // of the same definition and so the same patterns: while a body is bound its own admission, at Final its walk).
    // The walk's answer is a superset of the while-bound one, so a while-bound "carried" is never withdrawn at Final.
    private ulong AdmittedEntry(ExecutableBody evaluating, BoundOrigin region, BorrowPattern varying)
    {
        this.OriginProofMetrics?.CarriedAdmission();
        return region.Body == evaluating ? PatternsIn(varying, RegionCases.Every) : this.CarriedIn(region, evaluating.Definition?.Declaration, out _);
    }

    // CarriedIn's walk, the plan's Walk, formed where the region-graph version moved since it was (WalkVersion, cleared first), read only
    // once no body is being bound: each region its Closure's
    // own entries name (ClosureDef.Carried, the capture formation's fact) that the walk admits (AdmittedEntry), at read time, when every
    // candidate it reads is complete; then, in turn, each region slot named by the value of one (RegionValue); each region once, with
    // the cases that carry it. Each borrow pattern is its own walk
    // (SPEC 8.15.2, 8.1.2), its requests the pattern alone, as StaticOrigin's are: the regions own entries name there, under
    // their Conditions, then those that are one variable with each there, those that its candidate in that case names and those on the path to
    // it (PathRegions, each case variable once in a pattern; the owner's O-730 (A)); a lower row's candidate is replaced above a case, and an exact row's value differs above it (RS-7f c2, R-2), so a
    // walk's cases are no up-set: each value is read over the pattern's own case (Exact(borrows, varying): the varying binders outside
    // its borrows no borrow).
    private List<(BoundOrigin Region, ulong Cases)> CarriedRegions(ClosureDef plan, Parsing.Koto function)
    {
        if (plan.WalkVersion == this.regionVersion)
        {
            return plan.Walk;
        }

        var (carried, varying) = (plan.Walk, this.VaryingBinders(function) ?? BorrowPattern.None);
        carried.Clear();
        plan.WalkVarying = varying;
        this.CarryEntries(plan, function, varying, carried);
        this.CarryInTurn(varying, carried);
        plan.WalkVersion = this.regionVersion;
        this.OriginProofMetrics?.CarriedWalk();
        return carried;
    }

    // The walk's start: each region that the own entries of `function`'s Closure name and that is admitted, joined to `carried`.
    private void CarryEntries(ClosureDef plan, Parsing.Koto function, BorrowPattern varying, List<(BoundOrigin Region, ulong Cases)> carried)
    {
        var (evaluating, at) = (this.symbols[function].DeclaringBody, -1);
        foreach (var entry in plan.Carried)
        {
            Carry(carried, entry.Origin, PatternsIn(varying, new(entry.Cases.Fixed)) & this.AdmittedEntry(evaluating, entry.Origin, varying), ref at);
        }
    }

    // The walk's rest: what each region of `carried` names in turn, joined to it; of one Closure (CarriedRegions) or of all that a body forms (BindCarried).
    private void CarryInTurn(BorrowPattern varying, List<(BoundOrigin Region, ulong Cases)> carried)
    {
        var (borrows, pattern, path, start, scratch) = (BorrowPattern.None, 1UL, this.walkPath, this.walkPath.Count, this.RentRegionScratch());
        try
        {
            do
            {
                for (var at = 0; at < carried.Count; at++)
                {
                    var (region, cases) = carried[at];
                    if ((cases & pattern) == 0)
                    {
                        continue;
                    }

                    path.RemoveRange(start, path.Count - start);
                    this.ReadWith(region, varying, borrows, scratch.Reads, path);
                    for (var i = start; i < path.Count; i++)
                    {
                        if (RegionVariable(path[i]))
                        {
                            Carry(carried, path[i], pattern, ref at);
                        }
                    }
                }

                pattern <<= 1;
            }
            while (!(borrows = borrows.Next(varying)).IsNone);
        }
        finally
        {
            this.ReturnRegionScratch(scratch);
        }

        path.RemoveRange(start, path.Count - start);
    }

    // SPEC 15.6.5, 8.15.2: what is read with `region` where it is read as its value in the case whose borrows are `borrows` of `varying`, appended to `into`:
    // each operand of that value, then the regions that are one variable with it there and those on the path to its candidate (PathRegions). The one step
    // of a Closure's walk (CarriedRegions) and of a proof's (MarkTaken). A region in `asked` is one variable with one read before: the same is read with it.
    private void ReadWith(BoundOrigin region, BorrowPattern varying, BorrowPattern borrows, HashSet<RegionEntry> asked, List<BoundOrigin> into)
    {
        var there = varying.IsNone ? BorrowPattern.All : borrows;
        if (asked.Contains(new(region, new(there))))
        {
            return;
        }

        // SPEC 15.3.6 ("No candidate"): a region without a candidate in the case (HasCandidate) is read as what its upper bounds form as recorded, and what that names is
        // read with it; one solved from its lower bounds is not read as a region without a candidate, so nothing is read in turn from it.
        var (value, _, lowers) = this.Table.Request(region, RegionCases.Exact(borrows, varying));
        value = value is not null && lowers && this.ReadsVarPath(region, this.Region(region)) && !this.HasCandidate(region, there, lowers) ? null : value;
        for (var i = 0; value is not null && i < (value.Kind == OriginKind.Intersection ? value.Operands.Count : 1); i++)
        {
            into.Add(value.Kind == OriginKind.Intersection ? value.Operands[i] : value);
        }

        this.PathRegions(region, there, lowers, asked, into);
    }
}
