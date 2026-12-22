// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics.CodeAnalysis;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// A local's omitted Origins (SPEC 15.3.6, 15.4.4): the Origins its initializer infers while it binds, and the Origins its annotation
// omits, each a region slot of the local.
// - Responsibility: ResolveInitializerOrigins closes the initializer's acquisition (initializerOrigins, whose bounds the fits record on
//   each Origin's record, never met, in Binding.OriginProof.cs), making every Origin the initializer infers a region slot of the local
//   (TakeInitializerRegion, the one formation), and rewrites the initializer's Type; InferLocalOrigins matches the annotation against that
//   Type, giving the local's other omitted slots regions (LocalRegionSlot, each row its slot's variance in the Type). The regions of both,
//   `let` or `var` alike, take the bounds the declaration records, and FixDeclaredRegions fixes a `let` local's in one close
//   (Binding.LocalRegions.cs); once every omitted slot has its region, HandOmittedBounds hands each omitted Origin's own bounds to its
//   slot's region, their ends as the declaration resolves them.
// - Inputs: the local's declared and initializer Types, the bounds its initializer's fits recorded, and its declaration's rows (a nested
//   body's published bounds; the own relations of the Types written in its initializer, O-1041 (B), which the one row writer records on
//   its regions).
// - Outputs: the replacements of the local's two Origin declarations, the local's rewritten Types and annotation nodes, the discharged
//   inference obligations of resolved Origins, and the region bounds that publish their resolutions.
// - Invariants: a local's Origins are resolved once, when its initializer is bound, before any later use reads its Type; the
//   initializer's declaration is closed (State 3) before the annotation's is matched. A local whose initializer failed or rests (no
//   Type from it) gives each Origin its Type omits the Unbound image of the region it would have instead, keyed on the local
//   (never on the occurrence, whose pending atom it would be), whose declaration's cause is then the initializer (RestPendingOn, after
//   that declaration's own completion, begun or not): every Binding reader of the image rests on it through UnboundCause (RestingPart,
//   the declaration rows), and A5's view classes it Dependent (DECISIONS R4-M118); its inference obligation stays unresolved (PLAN G2166).
// - Prohibitions: no judgment of a relation (Binding.OriginClauses.cs and the proof judge them); no region value or meet of bounds
//   (Binding.LocalRegions.cs publishes a region's value, and that it has none); no message text.
public sealed partial class Binding
{
    // Origins omitted in a local initializer's own Type expressions (SPEC 15.4.4), inferred while that initializer binds. They
    // are kept apart from declared Origin contracts, which are completed before bodies bind; entries are reused across binds.
    private readonly InitializerOriginRows initializerOrigins;

    // WrittenTypes' walk, made once.
    private WrittenTypeWalk? writtenTypeWalk;

    // SPEC 15.4.4, 15.3.6: `bound`, formed at `use`, as a bound of `variable`, an Origin a local's initializer infers: recorded on its record,
    // never met, with `condition` clipped to the case of its binders (EveryBorrow); the close hands it to the Origin's region (HandOmittedBounds),
    // where the declaration's one solver reads it by its row.
    private void RecordInitializerBound(BoundOrigin variable, BoundOrigin bound, Koto use, BorrowPattern condition)
        => this.RecordBound(bound, variable, use, condition & this.EveryBorrow(variable.Binder!), variable.Body, false);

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

    // SPEC 15.4.4, 15.3.6, 15.6.5: `local`'s initializer has acquired every bound. Every Origin it infers, an annotation's atom that it fits
    // included, is a region slot of `local` from here on (TakeInitializerRegion), `let` or `var` alike, whose value LocalRegions fixes: a `let`
    // local's at its declaration with the annotation's slots (FixDeclaredRegions' one close), a `var` local's at its body's end. Each such Origin's
    // inference obligation is discharged, its resolution published as a region bound (kept as its producers read it at their uses: a fit's
    // bound, a reference's binding; the owner's O-385 (a): never read again here), and the bounds recorded on it handed to its region
    // (HandOmittedBounds), each end as the declaration resolves it; the own relations among the declaration's rows join them at its block
    // (RecordOwnRows). `slot` is the local's next region slot (BindVariableCore). A body inside the initializer bounds an Origin by its rows
    // over it, read first: each with what that body, by now bound and classified, publishes of its longer end (PublishedBound; SPEC 15.8.2;
    // PLAN G2269). `begin` is the obligations' count before the local's declaration bound: a set Type written in the initializer is bound
    // with the declaration's sets (SPEC 15.4.4), before the initializer, and forms its published conditions there.
    private BoundType ResolveInitializerOrigins(BoundType type, OriginDeclaration declaration, VariableKoto local, BindingScope scope, int begin, ref int slot)
    {
        for (var i = begin; i < this.obligations.Count; i++)
        {
            if (this.obligations[i] is { Kind: BindingObligationKind.OriginOutlives, Longer: { } longer, Shorter: { } shorter, Body.IsBody: true } row &&
                row.Body != shorter.Body && this.InitializerInfers(shorter, row.Use, local) && this.PublishedBound(longer, row.Body, shorter) is { } published)
            {
                this.RecordInitializerBound(shorter, published, row.Use, row.Condition);
            }
        }

        // Every Origin is a region before any bound is handed, so that each end resolves to its region and no order decides anything.
        List<(Koto Syntax, BoundType? Type)>? written = null;
        for (var i = this.obligations.Count - 1; i >= 0; i--)
        {
            if (this.obligations[i] is not { Kind: BindingObligationKind.OriginInference, Longer: { } pending } inference ||
                !ReferenceEquals(this.OpenInitializer(pending, inference.Use), local))
            {
                continue;
            }

            this.TakeInitializerRegion(type, written ??= this.WrittenTypes(local, scope), declaration, local, pending, slot--);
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

        // An annotation's atom keeps its bounds until InferLocalOrigins takes its region whole and hands them.
        foreach (var (pending, region) in declaration.SubstitutionPairs)
        {
            this.HandOmittedBounds(declaration, pending, region, IsWithin(pending.Binder!, local.InitializerKoto!));
        }

        return this.RewriteOrigins(type, declaration);
    }

    // SPEC 15.3.6, 15.4.4 (the owner's O-1041 (B)): the rows of `local`'s declaration from `begin` on, of its declaring body, that have an own
    // relation's form (a layer's well-formedness, a declared Type's published condition) and name, as their use now reads them, a slot region
    // of `local`, recorded again through the one row writer (RecordLocalRegionBound), which reads them as own relations of the local
    // (OwnRelation): formed before those regions existed, they recorded no bound on the Origins they name. Read once both of its declarations
    // are resolved (an annotation's set that the initializer names included, InferLocalOrigins) and before the declaration fixes its
    // regions (BindVariableCore's declaration block).
    private void RecordOwnRows(VariableKoto local, int begin)
    {
        for (var i = begin; i < this.obligations.Count; i++)
        {
            if (this.obligations[i] is not { Kind: BindingObligationKind.OriginOutlives, Longer: { } longer, Shorter: { } shorter, Body.IsBody: true } row ||
                !OwnRelationForm(row) || row.Body != this.formingBody)
            {
                continue;
            }

            var taken = row with { Longer = this.SuppliedAtUse(longer, row), Shorter = this.SuppliedAtUse(shorter, row) };
            if (SlotOf(taken.Longer!) || SlotOf(taken.Shorter!))
            {
                this.RecordLocalRegionBound(taken);
            }
        }

        // Whether `end` is or has as an operand a slot region of `local`.
        bool SlotOf(BoundOrigin end)
        {
            for (var k = 0; k < (end.Kind == OriginKind.Intersection ? end.Operands.Count : 1); k++)
            {
                var atom = end.Kind == OriginKind.Intersection ? end.Operands[k] : end;
                if (SlotRegion(atom) && ReferenceEquals(atom.Binder, local))
                {
                    return true;
                }
            }

            return false;
        }
    }

    // SPEC 15.3.6 ("the declaration ... that introduces it places it"), 15.4.4: `variable`, which `local`'s initializer infers, is the region
    // `slot` of `local`: the one formation of such an Origin as a region of the local. Its row holds every position the declaration places it
    // at, each in the cases that have it: its positions in the local's Type `type`, joined in one pass with those in each Type expression
    // written in the initializer (`written`, WrittenTypes; the annotation's are joined where InferLocalOrigins takes the region). An Origin of a
    // written Type with no bound Type has no row to take.
    private void TakeInitializerRegion(BoundType type, List<(Koto Syntax, BoundType? Type)> written, OriginDeclaration declaration, VariableKoto local, BoundOrigin variable, int slot)
    {
        var region = this.LocalRegionSlot(local, slot, this.RowOf(type, variable));
        for (var i = 0; i < written.Count; i++)
        {
            if (written[i].Type is { } typed)
            {
                this.JoinRow(region, this.RowOf(typed, variable));
            }
            else if (IsWithin(variable.Binder!, written[i].Syntax))
            {
                throw new InvalidOperationException($"`{variable}` is taken from the written Type `{written[i].Syntax}` with no bound Type (InternalInvariant; SPEC 15.3.6).");
            }
        }

        declaration.Forming.Replacements[variable] = region;
    }

    // SPEC 15.4.4 ("set names in an initializer's written Type expressions belong to the local declaration"): the outermost Type expressions
    // written in `local`'s initializer that the position rule binds at the local (DeclarationContext: a construction's or a Case's
    // qualifier, a literal's written Type, a call's Type argument; none of a nested signature), each with its bound Type, collected once per
    // declaration into one reused list.
    private List<(Koto Syntax, BoundType? Type)> WrittenTypes(VariableKoto local, BindingScope scope)
    {
        var walk = this.writtenTypeWalk ??= new(this);
        walk.Types.Clear();
        (walk.Local, walk.Scope) = (local, scope);
        walk.Visit(local.InitializerKoto!);
        (walk.Local, walk.Scope) = (null, null);
        return walk.Types;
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

    // WrittenTypes' walk: a written Type is the outermost one where it is the local's (its components are its own), and holds none of the
    // local's where it is another declaration's.
    private sealed class WrittenTypeWalk(Binding binding) : KotoVisitor
    {
        internal List<(Koto Syntax, BoundType? Type)> Types { get; } = [];

        internal VariableKoto? Local { get; set; }

        internal BindingScope? Scope { get; set; }

        public override void Visit(Koto node)
        {
            if (!IsWrittenType(node))
            {
                node.VisitChildren(this);
            }
            else if (binding.DeclarationContext(node, this.Scope!) is { Position: TypePosition.Local } context && ReferenceEquals(context.Owner, this.Local))
            {
                this.Types.Add((node, HirTables.TypeOf(node)));
            }
        }
    }
}
