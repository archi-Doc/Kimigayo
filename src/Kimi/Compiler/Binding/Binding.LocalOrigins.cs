// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// A local's omitted Origins (SPEC 15.3.6, 15.4.4): the Origins its initializer infers while it binds, and the Origins its annotation
// omits, each a region slot of the local.
// - Responsibility: ResolveInitializerOrigins closes the initializer's acquisition (initializerOrigins, whose bounds the fits record in
//   Binding.OriginProof.cs) and rewrites the initializer's Type; InferLocalOrigins matches the annotation against that Type, giving the
//   local's omitted slots regions (LocalRegionSlot, each row its slot's variance in the Type), `let` or `var` alike, whose bounds the
//   declaration records and whose `let` values FixDeclaredRegions fixes (Binding.LocalRegions.cs); once every omitted slot has its
//   region, HandOmittedBounds hands each omitted Origin's own bounds to its slot's region, their ends as the declaration resolves them.
// - Inputs: the local's declared and initializer Types, the bounds its initializer's fits recorded, and its declaration's rows (a nested
//   body's published bounds; the own relations of the Types written in its initializer, O-1041 (B), recorded by RecordOmittedOwnBound until
//   its staged removal, plan-r9 §9.1b: every Origin an initializer infers a region of the local).
// - Outputs: the replacements of the local's two Origin declarations, the local's rewritten Types and annotation nodes, the discharged
//   inference obligations of resolved Origins, and the region bounds that publish their resolutions.
// - Invariants: a local's Origins are resolved once, when its initializer is bound, before any later use reads its Type; the
//   initializer's declaration is closed (State 3) before the annotation's is matched. A local whose initializer failed or rests (no
//   Type from it) gives each Origin its Type omits the Unbound image of the region it would have instead, keyed on the local
//   (never on the occurrence, whose pending atom it would be), whose declaration's cause is then the initializer (RestPendingOn, after
//   that declaration's own completion, begun or not): every Binding reader of the image rests on it through UnboundCause (RestingPart,
//   the declaration rows), and A5's view classes it Dependent (DECISIONS R4-M118); its inference obligation stays unresolved (PLAN G2166).
// - Prohibitions: no judgment of a relation (Binding.OriginClauses.cs and the proof judge them); no region value (Binding.LocalRegions.cs
//   publishes it, and that a region has none); no message text.
public sealed partial class Binding
{
    // Origins omitted in a local initializer's own Type expressions (SPEC 15.4.4), inferred while that initializer binds. They
    // are kept apart from declared Origin contracts, which are completed before bodies bind; entries are reused across binds.
    private readonly InitializerOriginRows initializerOrigins;

    // ResolveInitializerOrigins' omitted Origins that are regions of the local where a bound stands in some cases alone, each with its region and
    // the bound its fits met, one range per resolve (read by index and removed, as runs nest); reused.
    private readonly List<(BoundOrigin Pending, BoundOrigin Region, BoundOrigin? Met)> casedOrigins = new();

    // ResolveInitializerOrigins' omitted Origins that reach only one another, each with the number of Origins it reaches, one range per resolve
    // as casedOrigins; reused, so a warm rebind allocates nothing.
    private readonly List<(BoundOrigin Variable, int Reach)> initializerCycles = new();

    // Whether `longer outlives shorter` at `site`, in the initializer of a local of `body`, is the row that ResolveInitializerOrigins leaves out:
    // `shorter` is what the initializer's Types name for an Origin that the annotation omits, its bound of every case, and `longer` is a bound of
    // it in some cases alone, in the case `borrows` one of them, which only the region that the local's own Type names has. MirOrigins' Debug
    // check asks it, no judgment. The initializer names one Origin at both, so the same pair at another place of it, one that itself writes
    // `shorter`, is answered so too.
    [Transitional("plan-r9 9.1b", Reason = "Every Origin that a local's initializer or annotation infers becomes a region slot, solved per case: the row exists then.")]
    internal bool LacksCaseRow(ExecutableBody body, BoundOrigin longer, BoundOrigin shorter, SourceRef site, BorrowPattern borrows)
    {
        var use = this.compilation.SyntaxOf(site);
        for (var node = use; node is not null; node = node.Parent)
        {
            if (node is not VariableKoto { TypeKoto: { } annotation, InitializerKoto: { } initializer } || !IsWithin(use, initializer) ||
                HirTables.Symbol(node)?.DeclaringBody != body || !this.initializerOrigins.TryGetValue(node, out var declaration) || !declaration.Resolves)
            {
                continue;
            }

            foreach (var (omitted, _) in declaration.SubstitutionPairs)
            {
                if (IsWithin(omitted.Binder!, annotation) && ReferenceEquals(this.ResolveOrigin(omitted, declaration), shorter) &&
                    this.Region(omitted)?.Parents.Exists(x => !x.Condition.IsNone && x.Condition.PresentIn(borrows) && ReferenceEquals(x.Origin, longer)) == true)
                {
                    return true;
                }
            }
        }

        return false;
    }

    // One bound of an Origin a local's initializer omits (SPEC 15.4.4), met with its earlier bounds that take part (CandidateMeet).
    private void MeetInitializerBound(OriginDeclaration pending, BoundOrigin variable, BoundOrigin bound, Koto use, BorrowPattern condition)
    {
        var some = condition & this.EveryBorrow(variable.Binder!);
        if (!some.IsNone)
        {
            this.RecordBound(bound, variable, use, some, variable.Body, false); // a bound of some Semantics cases alone: never met into the one Origin
            return;
        }

        var replacements = pending.Forming.Replacements;
        replacements[variable] = replacements.TryGetValue(variable, out var previous) ? this.CandidateMeet(previous, bound, variable.Binder!) : bound;
        this.originStateVersion++;
    }

    // SPEC 15.4.4 ("set names in an initializer's written Type expressions belong to the local declaration"): an Origin that a local's initializer
    // omits, named after the declaration, is what the declaration resolved it to.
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

    // Whether `origin` is an Origin that `local`'s open initializer infers (OpenInitializer) at `use`, a variable no call opened.
    private bool InitializerInfers(BoundOrigin origin, Koto use, VariableKoto local)
        => origin is { Kind: OriginKind.Inference, Open: false } && ReferenceEquals(this.OpenInitializer(origin, use), local);

    // SPEC 15.4.4, 15.3.6: `local`'s initializer has acquired every bound. An Origin its initializer omits whose bounds reach no Origin
    // but its own variables (none, or a cycle among them) has no candidate and is a local region of `local` (DECISIONS R4-M112), a `let`
    // one fixed so here (PublishRegionValue); each
    // resolved Origin's inference obligation is discharged, and the resolutions are published as region bounds, kept as their producers
    // read them at their uses (a fit's bound, a reference's binding; the owner's O-385 (a): never read again here). `slot` is the local's
    // next region slot (BindVariableCore). A body inside the initializer bounds an Origin by its rows over it, read first: each with what
    // that body, by now bound and classified, publishes of its longer end (PublishedBound; SPEC 15.8.2; PLAN G2269). A row of the declaring
    // body that is a layer's well-formedness or a declared Type's published condition over an Origin the initializer infers is an own relation
    // of the local (the owner's O-1041 (B)), recorded on that Origin, never met (RecordOmittedOwnBound). `begin` is the obligations' count
    // before the local's declaration bound: a set Type written in the initializer is bound with the declaration's sets (SPEC 15.4.4), before
    // the initializer, and forms its published conditions there.
    private BoundType ResolveInitializerOrigins(BoundType type, OriginDeclaration declaration, VariableKoto local, BindingScope scope, int begin, ref int slot)
    {
        for (var i = begin; i < this.obligations.Count; i++)
        {
            if (this.obligations[i] is not { Kind: BindingObligationKind.OriginOutlives, Longer: { } longer, Shorter: { } shorter, Body.IsBody: true } row)
            {
                continue;
            }

            if (row.Body != shorter.Body && this.InitializerInfers(shorter, row.Use, local) && this.PublishedBound(longer, row.Body, shorter) is { } published)
            {
                this.MeetInitializerBound(declaration, shorter, published, row.Use, row.Condition);
            }
            else if (OwnRelationForm(row))
            {
                this.RecordOmittedOwnBound(row, local);
            }
        }

        // An Origin that is a region of the local takes it before any is solved, so that the order of solving decides nothing. One whose bound
        // stands in some cases alone or is an own relation of the local, which joins only the candidate its other bounds give (RecordOmittedOwnBound;
        // its staged removal, plan-r9 §9.1b, makes every such Origin a region), and a `var` local's, is never the one Origin its bounds meet in: its
        // region's bounds are handed on (SPEC 15.3.6, 15.6.5: "a slot of an unannotated `var` local's Type"). One whose bounds lead to no other is a
        // region too, and so is a cycle that reaches nothing, which stands in another's meet as an Origin without a bound does: of those that lead
        // to each other, the one that leads to the fewest is first, on a cycle that leads to none of the rest, whose region all that lead to it then
        // reach.
        var (cased, first) = (this.casedOrigins, this.casedOrigins.Count);
        var (cycles, firstCycle) = (this.initializerCycles, this.initializerCycles.Count);
        for (var i = this.obligations.Count - 1; i >= 0; i--)
        {
            if (this.obligations[i] is not { Kind: BindingObligationKind.OriginInference, Longer: { } pending } inference ||
                !ReferenceEquals(this.OpenInitializer(pending, inference.Use), local))
            {
                continue;
            }

            var within = IsWithin(pending.Binder!, local.InitializerKoto!);
            if ((this.Region(pending) is { Parents: var parents } && parents.Exists(static x => !x.Condition.IsNone || x.Own)) || (within && IsMutableDeclaration(local)))
            {
                // An annotation's slot: InferLocalOrigins takes the region, FixDeclaredRegions closes it; the bound its fits met is read before the region
                // replaces it.
                var met = declaration.Substitution(pending);
                cased.Add((pending, this.TakeInitializerRegion(type, declaration, local, pending, slot--), met));
            }
            else if (within && this.BoundLeaves(pending, declaration.Substitution(pending), declaration).Count == 0)
            {
                if (this.regionVisited.Count == 1)
                {
                    this.PublishRegionValue(this.TakeInitializerRegion(type, declaration, local, pending, slot--), default(BoundOrigin), local);
                }
                else
                {
                    cycles.Add((pending, this.regionVisited.Count));
                }
            }
        }

        CollectionsMarshal.AsSpan(cycles)[firstCycle..].Sort(static (x, y) => x.Reach.CompareTo(y.Reach));
        for (var c = firstCycle; c < cycles.Count; c++)
        {
            if (this.BoundLeaves(cycles[c].Variable, declaration.Substitution(cycles[c].Variable), declaration).Count == 0)
            {
                this.PublishRegionValue(this.TakeInitializerRegion(type, declaration, local, cycles[c].Variable, slot--), default(BoundOrigin), local);
            }
        }

        cycles.RemoveRange(firstCycle, cycles.Count - firstCycle);

        // A region's met bound is what it leads to once every region is taken, as an Origin's solved bound is: each other region is itself there, and
        // the region never is.
        for (var c = first; c < cased.Count; c++)
        {
            if (cased[c] is (var pending, _, { } met) && this.BoundLeaves(pending, met, declaration) is { Count: not 0 } leaves)
            {
                this.RecordBound(leaves.Count == 1 ? leaves[0] : this.MeetOf(CollectionsMarshal.AsSpan(leaves)), pending, local, BorrowPattern.None, pending.Body, false);
            }
        }

        for (var i = this.obligations.Count - 1; i >= 0; i--)
        {
            var obligation = this.obligations[i];
            if (obligation is not { Kind: BindingObligationKind.OriginInference, Longer: { } pending })
            {
                continue;
            }

            if (this.BoundLeaves(pending, declaration.Substitution(pending), declaration) is { Count: not 0 } leaves)
            {
                declaration.Forming.Replacements[pending] = leaves.Count == 1 ? leaves[0] : this.MeetOf(CollectionsMarshal.AsSpan(leaves));
            }
            else if (!declaration.Forming.Replacements.ContainsKey(pending))
            {
                continue;
            }

            this.obligationSet.Remove(new(obligation));
            this.obligations.RemoveAt(i);
        }

        declaration.Forming.Scope = scope;
        declaration.Forming.State = 3;
        this.originStateVersion++;
        foreach (var replacement in declaration.Forming.Replacements)
        {
            this.RecordRegionBound(this.ResolveOrigin(replacement.Value, declaration), replacement.Key, local, BorrowPattern.None, this.formingBody, false);
        }

        var start = this.pendingCloses.Count;
        for (var c = first; c < cased.Count; c++)
        {
            var (pending, region, _) = cased[c];
            this.HandOmittedBounds(declaration, pending, region, IsWithin(pending.Binder!, local.InitializerKoto!));
            if (IsWithin(pending.Binder!, local.InitializerKoto!) && !IsMutableDeclaration(local))
            {
                this.AddPendingMember(new(region, this.obligations.Count, this.formingBody, null, null, null, null));
            }
        }

        cased.RemoveRange(first, cased.Count - first);
        if (this.pendingCloses.Count > start)
        {
            this.ClosePending(start);
        }

        return this.RewriteOrigins(type, declaration);
    }

    // `variable`, which `local`'s initializer omits, is the region `slot` of `local`: the one formation of an omitted Origin as a region of the local,
    // whether its bounds are handed on (a bound of some cases alone, a `var` local's) or it is a `let` local's without a bound that leads to another
    // Origin, which its caller fixes with no candidate (PublishRegionValue).
    private BoundOrigin TakeInitializerRegion(BoundType type, OriginDeclaration declaration, VariableKoto local, BoundOrigin variable, int slot)
    {
        var region = this.LocalRegionSlot(local, slot, this.RowOf(type, variable));
        declaration.Forming.Replacements[variable] = region;
        return region;
    }

    // SPEC 15.3.6 ("Variables connected by a cycle of `outlives` relations are equal and solved as one"; a bound that names the variable itself is
    // none): the Origins that the bounds of `variable`, which an initializer omits, lead to through the other Origins that it omits, none of which is
    // among them, each once; none where it has no bound or its bounds lead to no other Origin. `static` only where it is alone, as in a meet. Their
    // meet is the variable's bound, so ResolveOrigin ends at it, where a substitution that led back to its variable had no end (PLAN G2654). An
    // omitted Origin without a bound is among them, though 15.3.6 makes it no bound here: CandidateMeet's question, which its region alone answers.
    // `bound` is the variable's own, its substitution, or the bound its fits met where it has taken a region. Each Origin is read once; the list is
    // regionWork.
    private List<BoundOrigin> BoundLeaves(BoundOrigin variable, BoundOrigin? bound, OriginDeclaration declaration)
    {
        var (work, leaves) = (this.regionWork, 0);
        work.Clear();
        this.regionVisited.Clear();
        this.regionVisited.Add(variable);
        work.Add(variable);
        for (var i = 0; i < work.Count; i++)
        {
            if ((i == 0 ? bound : declaration.Substitution(work[i])) is { } next)
            {
                for (var k = 0; k < (next.Kind == OriginKind.Intersection ? next.Operands.Count : 1); k++)
                {
                    var atom = next.Kind == OriginKind.Intersection ? next.Operands[k] : next;
                    if (this.regionVisited.Add(atom))
                    {
                        work.Add(atom);
                    }
                }
            }
            else if (i != 0)
            {
                work[leaves++] = work[i]; // Below i: the variable at 0 is no leaf.
            }
        }

        work.RemoveRange(leaves, work.Count - leaves);
        if (leaves > 1)
        {
            work.Remove(BoundOrigin.Static);
        }

        return work;
    }

    // SPEC 15.3.6, 15.4.4: every Origin the local's Type omits is a region slot of `owner`, `let` or `var` alike (Bind), numbered after the
    // initializer's: one the initializer's Type matches, whose bound the declaration's one fit records (CheckTypeUse), and one that no
    // fit binds, bound only to itself or no longer reached by the declared Type (a projection base's slot that the projection's
    // normalization drops), which has no bound from the initializer (DECISIONS R4-M112 (c)). The declaration fixes their values
    // (FixDeclaredRegions). `slot` is the local's next region slot (BindVariableCore). The bounds that a fit within the initializer recorded on
    // an omitted slot through its expected Type (an `if`'s branch or an enum Case's payload takes the local's Type as its expected one; a
    // construction's clause and its call's solution, DECISIONS R7-M318), which no walk from the slot's region reaches, are handed to that
    // region once every omitted slot has one, each end read as the declaration resolves it (ResolveOrigin, as a row's end is read at its
    // use, DeclaredAtUse): a sibling slot such a bound names is that slot's region, never the omitted Origin, which no reader resolves.
    // `actual` is the input the rule reads, not a mode: with none (the initializer failed or rests), each omitted slot is the Unbound image
    // of its region, resting on the initializer, and its inference stays unresolved (IsVerifiedOriginObligation) with no record (IsUnjudged).
    private BoundType InferLocalOrigins(BoundType declared, BoundType? actual, VariableKoto owner, BindingScope scope, int slot)
    {
        OriginDeclaration? declaration = null;
        var first = slot; // the first slot Bind gives a region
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

        if (actual is null)
        {
            RestPendingOn(declaration, owner.InitializerKoto!);
        }

        declaration.Forming.Scope = scope;
        declaration.Forming.State = 3;
        this.originStateVersion++;
        this.HandOmittedBounds(declaration, owner, first, slot);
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

        // An omitted slot's region, its row the slot's positions in the local's Type (RowOf), its bounds handed once every slot has one
        // (above); a slot matched again, or fixed by an equality (FixedRegion), keeps its region.
        void Bind(BoundOrigin pending)
        {
            if (pending.Kind == OriginKind.Inference && !IsLocalRegion(pending))
            {
                declaration ??= this.OriginDeclarationFor(owner);
                if (!declaration.Forming.Replacements.TryGetValue(pending, out var previous) || !IsLocalRegion(previous))
                {
                    // The initializer's region of the same Origin, where it made one of this local (ResolveInitializerOrigins), is taken whole: its
                    // declaration is completed by now, so its resolution is read as any reader's (Substitution).
                    var taken = actual is not null && this.initializerOrigins.TryGetValue(owner, out var initializer) &&
                        initializer.Substitution(pending) is { } made && SlotRegion(made) && ReferenceEquals(made.Binder, owner) ? made : null;
                    declaration.Forming.Replacements[pending] = taken ?? (actual is null ? this.OriginAtom(owner, OriginKind.Unbound, slot--)
                        : this.LocalRegionSlot(owner, slot--, this.RowOf(declared, pending)));
                    if (taken is not null)
                    {
                        this.JoinRow(taken, this.RowOf(declared, pending));
                        this.HandOmittedBounds(declaration, pending, taken, true);
                    }

                    this.originStateVersion++;
                }
            }
        }
    }

    // InferLocalOrigins' hand-over, once every omitted slot of `declaration` has its region: an omitted slot that Bind gave a region (a
    // slot of `owner` from `first` down to above `next`) and that has bounds of its own has each bound's end read as the declaration
    // resolves it (ResolveOrigin), then hands them to that region (HandBounds); no reader asks an omitted Origin's own bounds after this.
    private void HandOmittedBounds(OriginDeclaration declaration, VariableKoto owner, int first, int next)
    {
        foreach (var (pending, region) in declaration.SubstitutionPairs)
        {
            if (!SlotRegion(region) || !ReferenceEquals(region.Binder, owner) || region.Slot > first || region.Slot <= next)
            {
                continue;
            }

            this.HandOmittedBounds(declaration, pending, region, true);
        }
    }

    private void HandOmittedBounds(OriginDeclaration declaration, BoundOrigin pending, BoundOrigin region, bool hand)
    {
        if (this.Region(pending) is { } record)
        {
            for (var i = 0; i < record.BelowCount; i++)
            {
                var (targets, at) = i < record.Targets.Count ? (record.Targets, i) : (record.MeetTargets!, i - record.Targets.Count);
                targets[at] = targets[at] with { Origin = this.ResolveOrigin(targets[at].Origin, declaration) };
            }

            for (var i = 0; i < record.Parents.Count; i++)
            {
                record.Parents[i] = record.Parents[i] with { Origin = this.ResolveOrigin(record.Parents[i].Origin, declaration) };
            }

            if (hand)
            {
                this.HandBounds(pending, record, new RegionEntry(region, BorrowPattern.None));
            }
        }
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
}
