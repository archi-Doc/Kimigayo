// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// A local's omitted Origins (SPEC 15.3.6, 15.4.4): the Origins its initializer infers while it binds, and the Origins its annotation
// omits, each a region slot of the local.
// - Responsibility: ResolveInitializerOrigins closes the initializer's acquisition (initializerOrigins, whose bounds the fits record on
//   each Origin's record, never met, in Binding.OriginProof.cs), making every Origin the initializer infers a region slot of the local
//   (TakeInitializerRegion, the one formation), and rewrites the initializer's Type; InferLocalOrigins matches the annotation against that
//   Type, giving the local's other omitted slots regions (LocalRegionSlot, each row its slot's variance in the Type). The regions of both,
//   `let` or `var` alike, take the bounds the declaration records; once both declarations are resolved, HandOmittedBounds hands every
//   omitted Origin's own bounds to its region, the one hand-over, before FixDeclaredRegions fixes a `let` local's regions in one close
//   (Binding.LocalRegions.cs). What an Origin that a Type in the declaration omits is once they have closed: OmittedRegion.
// - Inputs: the local's declared and initializer Types (its declared one alone without an initializer: each slot is then a region that its assignments bound), the bounds its initializer's fits recorded, and its declaration's rows (a nested
//   body's published bounds; those over an Origin that the declaration replaced, which the one row writer records again on both ends).
// - Outputs: the replacements of the local's two Origin declarations, the local's rewritten Types and annotation nodes, the discharged
//   inference obligations of resolved Origins, the region bounds that publish their resolutions, and the rows of other regions
//   that name an omitted Origin, each such end rewritten in place to the Origin's region (HandOmittedBounds).
// - Invariants: a local's Origins are resolved once, at its declaration, when its initializer, if any, is bound, before any later use reads its Type; the
//   initializer's declaration is closed (State 3) before the annotation's is matched. A local whose initializer failed or rests (no
//   Type from it) gives each Origin its Type omits the Unbound image of the region it would have instead, keyed on the local
//   (never on the occurrence, whose pending atom it would be), whose declaration's cause is then the initializer (RestPendingOn, after
//   that declaration's own completion, begun or not): every Binding reader of the image rests on it through UnboundCause (RestingPart,
//   the declaration rows), and A5's view classes it Dependent (DECISIONS R4-M118); its inference obligation stays unresolved (PLAN G2166).
//   An Origin of a written Type that failed inside an initializer that keeps a Type (a join's other source gives it) rests on that Type
//   in the same way (RestingSlot).
// - Prohibitions: no judgment of a relation (Binding.OriginClauses.cs and the proof judge them); no region value or meet of bounds
//   (Binding.LocalRegions.cs publishes a region's value, and that it has none); no message text.
public sealed partial class Binding
{
    // Origins omitted in a local initializer's own Type expressions (SPEC 15.4.4), inferred while that initializer binds. They
    // are kept apart from declared Origin contracts, which are completed before bodies bind; entries are reused across binds.
    private readonly InitializerOriginRows initializerOrigins;

    // The regions whose published value names an Origin that an open initializer infers (ValueNamesOmitted): added by KeepValue, taken by the hand-over
    // of the local that resolves it (HandOmittedBounds).
    private readonly List<BoundOrigin> omittedValues = new();

    // PlaceInitializerOrigins' walk, made once.
    private WrittenTypeWalk? writtenTypeWalk;

    // SPEC 15.4.4, 15.8.2: the Origin of a body around it that `row`, a fit of a nested body, has at its shorter end; null for any other row.
    private static BoundOrigin? InnerBoundEnd(in BindingObligation row)
        => row is { Kind: BindingObligationKind.OriginOutlives, OnlyChecks: false, Longer: not null, Shorter: { } shorter, Body.IsBody: true } && row.Body != shorter.Body ? shorter : null;

    // SPEC 15.4.4, 15.3.6: `bound`, formed at `use`, as a bound of `variable`, an Origin that a local's declaration infers: recorded on its record,
    // never met, with `condition` clipped to the case of its binders (PairMask); HandOmittedBounds hands it to the Origin's region once both
    // of the local's declarations are resolved, where the declaration's one solver reads it by its row. A bound that the graph takes moves the Origin
    // state too: its row may be one that stands already, which moves nothing (PLAN G3371).
    private void RecordInitializerBound(BoundOrigin variable, BoundOrigin bound, Koto use, BorrowPattern condition, bool own)
    {
        var version = this.regionVersion;
        this.RecordBound(bound, variable, use, condition & this.PairMask(variable), variable.Body, own);
        this.originStateVersion += this.regionVersion - version;
    }

    // SPEC 15.4.4 ("an Origin that it omits ... is a region of the local"): an Origin that a local's initializer omits, named after the
    // declaration, is what the declaration resolved it to.
    private BoundOrigin InitializerSlot(BoundOrigin origin)
    {
        for (var node = origin is { Kind: OriginKind.Inference } && !IsLocalRegion(origin) ? origin.Binder : null; node is not null; node = node.Parent)
        {
            if (node is VariableKoto { InitializerKoto: { } initializer } && IsWithin(origin.Binder!, initializer) && this.initializerOrigins.TryGetValue(node, out var declaration) && declaration.Resolves)
            {
                return this.ResolveOrigin(origin, declaration);
            }
        }

        return origin;
    }

    // SPEC 15.4.4, 15.6.5: what a use after the declaration reads where it names such an Origin, itself or a meet's operand: that region as every use of the local reads it, its value
    // where it has one (RegionValueAtUse), in a Callable comparison too: a literal's body was judged with the region equal to its candidate, so its contract is that of the value.
    private BoundOrigin InitializerValue(BoundOrigin origin, Koto use)
    {
        if (origin.Kind == OriginKind.Intersection)
        {
            var image = new InitializerValueImage(this, use);
            return this.MeetImage(origin, ref image, out _);
        }

        var slot = this.InitializerSlot(origin);
        return ReferenceEquals(slot, origin) ? origin : this.RegionValueAtUse(slot, use, RegionCases.Every);
    }

    private readonly struct InitializerValueImage(Binding binding, Koto use) : IOriginImage
    {
        public BoundOrigin Of(BoundOrigin atom) => binding.InitializerValue(atom, use);
    }

    // SPEC 15.4.4: what `origin` is where a Type written in a local's declaration omits it: a region of the local where it is an Origin of the local's own Type. One of the annotation or of a Type
    // argument is resolved with the declaration (DeclaredAtUse). One of the Type that a construction names (DeclaringSlotRegion; a Case has no Origin of its own) or that the expected Type alone gives
    // (IsSlotVariable; SPEC 15.3.6) is a region of that call, which outlives the local's region alone, beside a join's meet that names itself.
    private BoundOrigin OmittedRegion(BoundOrigin origin)
    {
        if (origin.Kind == OriginKind.Intersection)
        {
            var image = new OmittedRegionImage(this);
            return this.MeetImage(origin, ref image, out _);
        }

        if (origin is not { Kind: OriginKind.Inference, Binder: { } written })
        {
            return origin;
        }

        if (!IsLocalRegion(origin))
        {
            return this.DeclaredAtUse(origin, written);
        }

        if (!IsDeclaringSlot(origin) && !IsSlotVariable(origin) && !(IsCallRegion(origin) && this.enumConstructions.TryGetValue(written, out _)))
        {
            return origin;
        }

        BoundOrigin? slot = null;
        for (var i = 0; this.Region(origin) is { } row && i < row.BelowCount; i++)
        {
            var end = row.Below(i).Origin;
            if (end.Operands.Contains(origin))
            {
                continue;
            }

            if (!SlotRegion(end) || (slot is not null && !ReferenceEquals(slot, end)))
            {
                return origin;
            }

            slot = end;
        }

        return slot ?? origin;
    }

    private readonly struct OmittedRegionImage(Binding binding) : IOriginImage
    {
        public BoundOrigin Of(BoundOrigin atom) => binding.OmittedRegion(atom);
    }

    // Whether `origin` is an Origin that `local`'s open initializer infers (OpenInitializer) at `use`, a variable no call opened.
    private bool InitializerInfers(BoundOrigin origin, Koto use, VariableKoto local)
        => origin is { Kind: OriginKind.Inference, Open: false } && ReferenceEquals(this.OpenInitializer(origin, use), local);

    // SPEC 15.4.4: whether `origin`, or an operand of the meet that it is, is a Name of an annotation whose initializer is open, a local input from the declaration
    // on (DeclaredRegion): what a comparison requires of it bounds it, as every later relation does, where another Origin of the annotation takes its declaration's fit.
    private bool OpensAsLocalInput(BoundOrigin origin, Koto use)
    {
        for (var i = 0; i < origin.Operands.Count; i++)
        {
            if (this.OpensAsLocalInput(origin.Operands[i], use))
            {
                return true;
            }
        }

        return this.OpenInitializer(origin, use) is not null && NamedInInput(origin.Binder!) && this.Declares(origin.Binder!);
    }

    // Whether an open initializer, whichever local's, infers `origin`, an Origin written in it (OpenInitializer at its own binder): it still gives it bounds.
    private bool InitializerForms(BoundOrigin origin)
        => origin is { Kind: OriginKind.Inference, Open: false, Binder: { } binder } && this.OpenInitializer(origin, binder) is not null;

    // Whether `type`, `local`'s, names an Origin, a meet's operand included, that a resolved declaration of `local` replaced. An assertion asks it at
    // every local, so it captures nothing: a warm bind allocates nothing in Debug either.
    private bool NamesReplacedOrigin(BoundType type, VariableKoto local)
    {
        foreach (var origin in this.SummaryOf(type).Nodes)
        {
            if ((this.initializerOrigins.TryGetValue(local, out var inferred) && inferred.Resolves && inferred.Substitution(origin) is not null) ||
                (this.originDeclarations.TryGetValue(local, out var declared) && declared.Resolves && declared.Substitution(origin) is not null))
            {
                return true;
            }
        }

        return false;
    }

    // SPEC 15.4.4, 15.3.6, 15.6.5: `local`'s initializer has acquired every bound. Every Origin it infers, an annotation's atom that it fits
    // included, is a region slot of `local` from here on (TakeInitializerRegion), `let` or `var` alike, whose value LocalRegions fixes: a `let`
    // local's at its declaration with the annotation's slots (FixDeclaredRegions' one close), a `var` local's at its body's end. Each such Origin's
    // inference obligation is discharged, its resolution published as a region bound (kept as its producers read it at their uses: a fit's
    // bound, a reference's binding; the owner's O-385 (a): never read again here). The bounds recorded on it stay on its record until both
    // of the local's declarations are resolved (HandOmittedBounds); the declaration's rows over them join them at its block
    // (RecordReplacedRows). `slot` is the local's next region slot (BindVariableCore). A body inside the initializer bounds an Origin by its rows
    // over it, read first: each with what that body, by now bound and classified, publishes of its longer end (PublishedBound; SPEC 15.8.2;
    // PLAN G2269); but an input of the local's Function Type, fixed for every call, takes no bound of such a body (OpensAsLocalInput; 15.6.5: PLAN G2841 for the others). `begin` is the obligations' count before the local's declaration bound: a set Type written in the initializer is bound
    // with the declaration's sets (SPEC 15.4.4), before the initializer, and forms its published conditions there.
    private BoundType ResolveInitializerOrigins(BoundType type, OriginDeclaration declaration, VariableKoto local, BindingScope scope, int begin, ref int slot)
    {
        for (var i = begin; i < this.obligations.Count; i++)
        {
            var row = this.obligations[i];
            if (InnerBoundEnd(row) is { } omitted && this.InitializerInfers(omitted, row.Use, local) && !this.OpensAsLocalInput(omitted, row.Use))
            {
                this.RecordInnerBound(row, omitted);
            }
        }

        // Every Origin is a region before any bound is handed, so that each end resolves to its region and no order decides anything.
        List<Koto>? failed = null;
        for (var i = this.obligations.Count - 1; i >= 0; i--)
        {
            if (this.obligations[i] is not { Kind: BindingObligationKind.OriginInference, Longer: { } pending } inference ||
                !ReferenceEquals(this.OpenInitializer(pending, inference.Use), local))
            {
                continue;
            }

            this.TakeInitializerRegion(failed ??= this.PlaceInitializerOrigins(type, local), declaration, local, pending, slot--);
            Debug.Assert(ReferenceEquals(this.originRowsType, type), "The local's rows are read before the next RowsOf, a call's included (InternalInvariant).");
            this.obligationSet.Remove(new(inference));
            this.obligations.RemoveAt(i);
        }

        declaration.Forming.Scope = scope;
        declaration.Forming.State = 3;
        this.originStateVersion++;
        // SPEC 15.3.6 ("a meet that then names the variable itself is none"): each replaced Origin is bounded by its region, never the region
        // by the Origin, which is the region itself. The bound publishes the solved initializer alias: call plans keep their original atoms,
        // while every stored value must reach the same checked source through them. An alias contributes no independent finite Loan anchor.
        foreach (var replacement in declaration.Forming.Replacements)
        {
            this.RecordBound(this.ResolveOrigin(replacement.Value, declaration), replacement.Key, local, BorrowPattern.None, this.formingBody, false);
        }

        return this.RewriteOrigins(type, declaration);
    }

    // SPEC 15.4.4, 15.8.2 (PLAN G2269): a body inside the declaration that gives `origin` its bounds, an initializer or an assignment that counts as one, bounds it by
    // `row` (InnerBoundEnd) with what that body, by now bound and classified, publishes of the longer end (PublishedBound).
    private void RecordInnerBound(in BindingObligation row, BoundOrigin origin)
    {
        if (this.PublishedBound(row) is { } published)
        {
            this.RecordInitializerBound(origin, published, row.Use, row.Cases.Fixed, row.Own);
        }
    }

    // SPEC 15.3.6, 15.4.4: the rows of a local's declaration from `begin` on, of its declaring body, that were formed over an Origin that the
    // declaration then replaced with a region of the local, recorded again over that region through the one row writer
    // (RecordLocalRegionBound), which gives both ends their bound: at its formation the row bounded no other end, so without this
    // `var y: Option<C{b}> = .Some(x@move)` leads from `b` to no region of x; a layer's or a declared Type's relation is an own relation of the
    // local there (OwnRelation; the owner's O-1041 (B)). Read once both of its declarations are resolved (an annotation's set that the
    // initializer names included, InferLocalOrigins) and before the declaration fixes its regions (BindVariableCore's declaration block).
    private void RecordReplacedRows(int begin)
    {
        for (var i = begin; i < this.obligations.Count; i++)
        {
            if (this.obligations[i] is not { Kind: BindingObligationKind.OriginOutlives, Longer: { } longer, Shorter: { } shorter, Body.IsBody: true } row ||
                row.Body != this.formingBody)
            {
                continue;
            }

            var taken = row with { Longer = this.DeclaredAtUse(longer, row.Use), Shorter = this.DeclaredAtUse(shorter, row.Use) };
            if (!ReferenceEquals(taken.Longer, longer) || !ReferenceEquals(taken.Shorter, shorter))
            {
                this.RecordLocalRegionBound(taken);
            }
        }
    }

    // SPEC 15.3.6, 15.4.4: `variable`, which `local`'s initializer infers, is the region `slot` of `local`: the one formation of such an Origin
    // as a region of the local, its row every position the declaration places it at (PlaceInitializerOrigins; the annotation's are joined where
    // InferLocalOrigins takes the region). One whose written Type is among `failed` has no row to take and rests on that Type (SPEC 23.1.2).
    private void TakeInitializerRegion(List<Koto> failed, OriginDeclaration declaration, VariableKoto local, BoundOrigin variable, int slot)
    {
        Koto? part = null;
        foreach (var type in failed)
        {
            part ??= IsWithin(variable.Binder!, type) ? type : null;
        }

        declaration.Forming.Replacements[variable] = part is null ? this.DeclaredRegion(local, slot, this.originRows.GetValueOrDefault(variable), variable) : this.RestingSlot(local, slot, part);
    }

    // SPEC 15.3.6, 15.4.4: the region `slot` of `local`, with its row, that `variable`, an Origin its declaration leaves open, becomes: an
    // Origin its initializer infers, a slot its annotation omits or one an equality fixes (FixedRegion). The one formation of such a region,
    // which publishes whether a declared Name stands for it (LocalRegion.Named), and whether that Name stands in an input (BoundOrigin.IsLocalInput).
    private BoundOrigin DeclaredRegion(Koto local, int slot, RegionRow row, BoundOrigin variable)
    {
        var named = this.Declares(variable.Binder!);
        var region = this.LocalRegionSlot(local, named && NamedInInput(variable.Binder!) ? BoundOrigin.LocalInputSlot(slot) : slot, row);
        this.Region(region)!.Named = named;
        return region;
    }

    // SPEC 23.1.2 (PLAN G2166; DECISIONS R4-M118): the Unbound image of the region `slot` that `local` would have, resting on `part`, which failed
    // or rests and so gave none: the one way in which an Origin of a local rests. The cause stands in the local's own Origin declaration, where
    // UnboundCause reads it, whichever of its two declarations takes the image.
    private BoundOrigin RestingSlot(VariableKoto local, int slot, Koto part)
    {
        RestPendingOn(this.OriginDeclarationFor(local), part);
        return this.OriginAtom(local, OriginKind.Unbound, slot);
    }

    // SPEC 15.3.6 ("the declaration ... that introduces it places it"), 15.4.4 ("an Origin that it omits ... is a region of the local"): the
    // rows (originRows) of the Origins that `local`'s declaration places in the local's Type `type` and in the outermost Type expressions
    // written in its initializer that the position rule binds at the local (DeclarationContext: a construction's or a Case's qualifier, a
    // literal's written Type, a call's Type argument; none of a nested signature), each position in the cases that have it, each Type walked
    // once. Returns the written ones with no bound Type, which place nothing, in one reused list.
    private List<Koto> PlaceInitializerOrigins(BoundType type, VariableKoto local)
    {
        _ = this.RowsOf(type, SlotScope.In(this.formingBody));
        var walk = this.writtenTypeWalk ??= new(this);
        walk.Failed.Clear();
        walk.Local = local;
        walk.Visit(local.InitializerKoto!);
        walk.Local = null;
        return walk.Failed;
    }

    // SPEC 15.3.6, 15.4.4: every Origin the local's Type omits is a region slot of `owner`, `let` or `var` alike (Bind), numbered after the
    // initializer's: one the initializer's Type matches, whose bound the declaration's one fit records (CheckTypeUse), and one that no
    // fit binds, bound only to itself or no longer reached by the declared Type (a projection base's slot that the projection's
    // normalization drops), which has no bound from the initializer (DECISIONS R4-M112 (c)). The declaration fixes their values
    // (FixDeclaredRegions). `slot` is the local's next region slot (BindVariableCore). The bounds that a fit within the initializer recorded on
    // an omitted slot through its expected Type (an `if`'s branch or an enum Case's payload takes the local's Type as its expected one; a
    // construction's clause and its call's solution, DECISIONS R7-M318), which no walk from the slot's region reaches, are handed to that
    // region after this (HandOmittedBounds), each end read as the declarations resolve it: a sibling slot such a bound names is that slot's
    // region, never the omitted Origin, which no reader resolves.
    // `actual` is the input the rule reads, not a mode: a local without an initializer gives `declared` itself; with none (the initializer failed or rests), each omitted slot is the Unbound image
    // of its region, resting on the initializer, and its inference stays unresolved (IsVerifiedOriginObligation) with no record (IsUnjudged).
    private BoundType InferLocalOrigins(BoundType declared, BoundType? actual, VariableKoto owner, BindingScope scope, int slot)
    {
        OriginDeclaration? declaration = null;
        Dictionary<BoundOrigin, RegionRow>? rows = null; // `declared`'s, read at the first slot
        if (actual is not null && declared.CarriesOrigin && actual.CarriesOrigin)
        {
            Match(declared, actual);
        }

        // OmittedOrigin creates the local's declaration with the first Origin its Type omits.
        if (declaration is null && !this.originDeclarations.ContainsKey(owner))
        {
            return declared;
        }

        for (var i = this.obligations.Count - 1; i >= 0; i--)
        {
            var obligation = this.obligations[i];
            if (obligation is not { Kind: BindingObligationKind.OriginInference, Longer: { } pending })
            {
                continue;
            }

            if (declaration?.Forming.Replacements.ContainsKey(pending) != true)
            {
                if (!IsWithin(pending.Binder!, owner.TypeKoto!))
                {
                    continue;
                }

                Bind(pending);
            }

            if (actual is not null)
            {
                this.obligationSet.Remove(new(obligation));
                this.obligations.RemoveAt(i);
            }
        }

        if (declaration is null)
        {
            return declared;
        }

        declaration.Forming.Scope = scope;
        declaration.Forming.State = 3;
        this.originStateVersion++;
        var visitor = this.originRewriteVisitor ??= new(this);
        visitor.Declaration = declaration;
        visitor.Visit(owner.TypeKoto!);
        visitor.Declaration = null;
        return this.RewriteOrigins(declared, declaration);

        // The omitted slots the initializer's Type matches, position by position as RelationWalk pairs them.
        void Match(BoundType pattern, BoundType value)
        {
            if (pattern.Kind != value.Kind || pattern.Semantics != value.Semantics || !ReferenceEquals(pattern.Symbol, value.Symbol))
            {
                return;
            }

            if (pattern.Origin is { } p && value.Origin is not null)
            {
                Bind(p);
            }

            var (patternParts, valueParts) = (this.PartsOf(pattern), this.PartsOf(value));
            for (var i = 0; i < Math.Min(patternParts.Origins.Count, valueParts.Origins.Count); i++)
            {
                Bind(patternParts.Origins[i]);
            }

            for (var i = 0; i < Math.Min(patternParts.Types.Count, valueParts.Types.Count); i++)
            {
                Match(patternParts.Types[i], valueParts.Types[i]);
            }
        }

        // An omitted slot's region, its row the slot's positions in the local's Type (read by one walk for every slot, RowsOf), its bounds
        // handed after this (HandOmittedBounds); a slot matched again, or fixed by an equality (FixedRegion), keeps its region. An array hole's
        // element Type may hold a meet of such Origins (its elements' common Type, SPEC 4.3.1): each operand is one.
        void Bind(BoundOrigin pending)
        {
            for (var i = 0; i < pending.Operands.Count; i++)
            {
                Bind(pending.Operands[i]);
            }

            if (pending.Kind == OriginKind.Inference && !IsLocalRegion(pending))
            {
                declaration ??= this.OriginDeclarationFor(owner);
                if (!declaration.Forming.Replacements.TryGetValue(pending, out var previous) || !IsLocalRegion(previous))
                {
                    // The initializer's region of the same Origin, where it made one of this local (ResolveInitializerOrigins), or the image that
                    // rests there, is taken whole: its declaration is completed by now, so its resolution is read as any reader's (Substitution).
                    var taken = actual is not null && this.initializerOrigins.TryGetValue(owner, out var initializer) &&
                        initializer.Substitution(pending) is { } made && ReferenceEquals(made.Binder, owner) ? made : null;
                    var row = actual is null ? default : (rows ??= this.RowsOf(declared, SlotScope.In(this.formingBody))).GetValueOrDefault(pending);
                    Debug.Assert(rows is null || ReferenceEquals(this.originRowsType, declared), "The declaration's rows are read before the next RowsOf (InternalInvariant).");
                    declaration.Forming.Replacements[pending] = taken ?? (actual is null ? this.RestingSlot(owner, slot--, owner.InitializerKoto!) : this.DeclaredRegion(owner, slot--, row, pending));
                    if (taken is not null && SlotRegion(taken))
                    {
                        this.JoinRow(taken, row);
                    }

                    this.originStateVersion++;
                }
            }
        }
    }

    // The one hand-over of the bounds recorded on the Origins that `owner`'s initializer infers and its annotation omits, once both of its
    // declarations are resolved: each end read as they resolve it (DeclaredAtUse, as a row's end is read at its use), then handed to the
    // Origin's region (HandBounds); no reader asks an omitted Origin's own bounds after this. The row at each of those other ends, a meet's at
    // each of its operands (LocalRegion.MeetTargets), names the omitted Origin too, and is rewritten so: the candidate of a `var` that a branch borrows at the annotation's Type reads the slot there.
    // So is each value published within the initializer, a call's or a declaration's, which names it by its own name (omittedValues; SPEC 15.6.4 step 3): a nested body reads the value alone.
    private void HandOmittedBounds(VariableKoto owner)
    {
        this.initializerOrigins.TryGetValue(owner, out var initializer);
        Hand(initializer, null);
        Hand(this.originDeclarations.GetValueOrDefault(owner), initializer);

        for (var i = this.omittedValues.Count - 1; i >= 0; i--)
        {
            HandValue(this.omittedValues[i]);
            if (!this.ValueNamesOmitted(this.omittedValues[i]))
            {
                this.omittedValues.RemoveAt(i);
            }
        }

        void Hand(OriginDeclaration? declaration, OriginDeclaration? handed)
        {
            if (declaration is not { Resolves: true })
            {
                return;
            }

            foreach (var (pending, region) in declaration.SubstitutionPairs)
            {
                if (!SlotRegion(region) || !ReferenceEquals(region.Binder, owner) || this.Region(region) is { FixedByEquality: true } ||
                    handed?.Substitution(pending) is not null || this.Region(pending) is not { } record)
                {
                    continue;
                }

                Read(record);
                for (var i = 0; i < record.BelowCount; i++)
                {
                    ReadAt(record.Below(i).Origin);
                }

                for (var i = 0; i < record.Parents.Count; i++)
                {
                    ReadAt(record.Parents[i].Origin);
                }

                this.regionVersion++;
                this.HandBounds(pending, record, new RegionEntry(region));
            }
        }

        // The value published for `region`, each entry's Origin as the two declarations resolve it.
        void HandValue(BoundOrigin region)
        {
            var (row, entries, start) = (this.Region(region)!, this.valueAtoms, this.valueAtoms.Count);
            var (givesNothing, unsettled) = (row.GivesNothing, row.Unsettled);
            foreach (var entry in row.Published)
            {
                this.MeetEntry(entries, start, entry with { Origin = this.DeclaredAtUse(entry.Origin, owner) }, row.Body);
            }

            ReadOnlySpan<RegionEntry> published = CollectionsMarshal.AsSpan(entries)[start..];
            row.Publish(published, this.MovingCases(region, row, this.EveryEntry(published)!));
            (row.GivesNothing, row.Unsettled) = (givesNothing, unsettled);
            this.regionVersion++;
            entries.RemoveRange(start, entries.Count - start);
        }

        // The row at `end`, or at each operand of a meet.
        void ReadAt(BoundOrigin end)
        {
            Read(this.Region(end));
            for (var i = 0; i < end.Operands.Count; i++)
            {
                ReadAt(end.Operands[i]);
            }
        }

        // Each bound of `row`, its other end as the two declarations resolve it.
        void Read(LocalRegion? row)
        {
            for (var i = 0; i < row?.BelowCount; i++)
            {
                var (targets, at) = i < row.Targets.Count ? (row.Targets, i) : (row.MeetTargets!, i - row.Targets.Count);
                targets[at] = targets[at] with { Origin = this.DeclaredAtUse(targets[at].Origin, owner) };
            }

            for (var i = 0; i < row?.Parents.Count; i++)
            {
                row.Parents[i] = row.Parents[i] with { Origin = this.DeclaredAtUse(row.Parents[i].Origin, owner) };
            }

            for (var i = 0; i < row?.MeetParents?.Count; i++)
            {
                var bound = row.MeetParents[i];
                row.MeetParents[i] = bound with { Origin = this.DeclaredAtUse(bound.Origin, owner), Beside = bound.Beside is null ? null : this.DeclaredAtUse(bound.Beside, owner) };
            }
        }
    }

    // A value published for `region`, a call's or a local's declared within the initializer: counted (regionValues), and kept for the hand-over where it names an omitted Origin.
    private void KeepValue(BoundOrigin region)
    {
        this.regionValues++;
        if (this.ValueNamesOmitted(region))
        {
            this.omittedValues.Add(region);
        }
    }

    // SPEC 15.3.6, 15.4.4, 15.6.4: whether the value published for `region` names an Origin that an initializer still infers.
    private bool ValueNamesOmitted(BoundOrigin region)
    {
        foreach (var entry in this.Region(region)!.Published)
        {
            if (this.NamesOmitted(entry.Origin))
            {
                return true;
            }
        }

        return false;
    }

    // SPEC 15.3.6, 15.4.4: whether `origin` is, or has as a meet operand, an Origin that an initializer still infers (InitializerForms).
    private bool NamesOmitted(BoundOrigin origin)
    {
        var named = this.InitializerForms(origin);
        for (var i = 0; !named && i < origin.Operands.Count; i++)
        {
            named = this.InitializerForms(origin.Operands[i]);
        }

        return named;
    }

    /// <summary>The `initializerOrigins` family's one accessor (DECISIONS BU-220): a kept family, the Origins a local's initializer omits
    /// (SPEC 15.4.4), made once and reset in place by each pass (PrepareOriginDeclarations), kept in its key node's module's NodeColumns at
    /// its SyntaxId. Its members keep the names its readers use.</summary>
    private readonly struct InitializerOriginRows(Binding binding)
    {
        internal FamilyRows<OriginDeclaration?> Values => new(binding, static (table, _) => HirTables.In(table).Families.InitializerOrigins.Enumerate());

        internal void Add(Koto node, OriginDeclaration value)
        {
            ref var row = ref HirTables.Of(node).Families.InitializerOrigins.Ref(node.SyntaxId);
            row = row is null ? value : throw new ArgumentException($"`initializerOrigins` already holds a row at `{node}`.", nameof(node));
        }

        internal bool ContainsKey(Koto node) => this.TryGetValue(node, out _);

        internal bool TryGetValue(Koto node, [NotNullWhen(true)] out OriginDeclaration? value)
            => (value = node.SyntaxOwner is { } table ? HirTables.In(table).Families.InitializerOrigins.Get(node.SyntaxId) : null) is not null;
    }

    // PlaceInitializerOrigins' walk: a written Type is the outermost one where it is the local's (its components are its own), and holds none
    // of the local's where it is another declaration's.
    private sealed class WrittenTypeWalk(Binding binding) : KotoVisitor
    {
        internal List<Koto> Failed { get; } = [];

        internal VariableKoto? Local { get; set; }

        public override void Visit(Koto node)
        {
            if (!IsWrittenType(node))
            {
                node.VisitChildren(this);
            }
            else if (binding.DeclarationContext(node) is not { Position: TypePosition.Local } context || !ReferenceEquals(context.Owner, this.Local))
            {
                return;
            }
            else if (HirTables.TypeOf(node) is { } type)
            {
                binding.AddRows(type, SlotScope.In(binding.formingBody));
            }
            else
            {
                this.Failed.Add(node);
            }
        }
    }
}
