// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// SPEC 15.3.4: "The declaration proves it for all of these choices and picks none". A Constraint that quantifies an Origin is asked at a use for every choice
// of it that the declaration's relations allow there; in the declaration's own scope the same name is one unknown fixed Origin (OriginKind.ConstraintSet).
// - The atom: BoundOrigin.Every, "every choice of j at one use". One use's atoms share one EveryChoice, whose key is the declaration's relations that name a
//   quantified Origin, their other ends under the use's substitution (ChoiceAt): two uses with the same images ask one question, two others never meet.
// - Its law: those relations hold of the atom, whatever scope reads it, so they are given with its node (AddProjectionPremises), as a projection's are. No
//   other premise names it: a relation of the scope is one of the written name.
// - Its premises: a clause of the declaration that holds in the scope holds for every choice (BeyondPremises), the one comparison of such a premise with
//   the question; 8.2.3's judgment (IdentityProven) decides whether two of their Types are one.

using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    private readonly Dictionary<int, List<EveryChoice>> everyChoices = new(); // interned by the key, as a meet is by its operands (originExpressions)
    private readonly List<OriginRelation> allowedRelations = new(); // ChoiceAt's scratch

    // The atoms of one question (the file's header): the Origins that `declaration` quantifies in its Constraints, each at every choice that `relations`
    // allows, which name them by the atoms of the declaration's unrelated choice (Relations empty).
    internal sealed class EveryChoice(Koto declaration, OriginRelation[] relations)
    {
        private readonly List<BoundOrigin> atoms = new(1);

        internal Koto Declaration { get; } = declaration;

        internal OriginRelation[] Relations { get; } = relations;

        // The atom of the quantified Origin that `origin` names, the written name's own or another choice's.
        internal BoundOrigin Of(BoundOrigin origin)
        {
            foreach (var atom in this.atoms)
            {
                if (ReferenceEquals(atom.Binder, origin.Binder) && atom.Slot == origin.Slot && atom.Name == origin.Name)
                {
                    return atom;
                }
            }

            var created = new BoundOrigin(OriginKind.ConstraintSet, origin.Binder, origin.Slot, origin.Name) { Every = this };
            this.atoms.Add(created);
            return created;
        }
    }

    // The unrelated choice's atoms in a relation of `every` as its own.
    private readonly struct ChoiceImage(EveryChoice every) : IOriginImage
    {
        public BoundOrigin Of(BoundOrigin atom)
            => atom.Every is { Relations.Length: 0 } bare && ReferenceEquals(bare.Declaration, every.Declaration) ? every.Of(atom) : atom;
    }

    // Whether `origin` is one that a Constraint of `declaration` quantifies, as the declaration's own scope reads it.
    private static bool Quantified(BoundOrigin origin, Koto declaration)
        => origin is { Kind: OriginKind.ConstraintSet, Every: null } && !FixedByResult(origin) && ReferenceEquals(OriginOwner(origin.Binder!), declaration);

    private static bool NamesQuantified(BoundOrigin origin, Koto declaration)
    {
        for (var i = 0; i < origin.Operands.Count; i++)
        {
            if (Quantified(origin.Operands[i], declaration))
            {
                return true;
            }
        }

        return Quantified(origin, declaration);
    }

    private bool NamesQuantified(BoundType? type, Koto declaration)
    {
        foreach (var origin in type is null ? [] : this.SummaryOf(type).Nodes)
        {
            if (NamesQuantified(origin, declaration))
            {
                return true;
            }
        }

        return false;
    }

    private bool NamesQuantified(BoundConstraint? constraint, Koto declaration)
        => constraint is not null && (this.NamesQuantified(constraint.Subject, declaration) || this.NamesQuantified(constraint.RequiredType, declaration) ||
            this.NamesQuantified(constraint.Contract?.Type, declaration) || this.NamesQuantified(constraint.Left, declaration) || this.NamesQuantified(constraint.Right, declaration));

    // Every choice of what `declaration` quantifies where its other Origins are what `substitution` makes them.
    private EveryChoice ChoiceAt(Koto declaration, in CallSubstitution substitution)
    {
        var bare = this.Choice(declaration, []);
        if (!this.originDeclarations.TryGetValue(declaration, out var declared))
        {
            return bare;
        }

        this.allowedRelations.Clear();
        foreach (var relation in declared.Relations)
        {
            if (NamesQuantified(relation.Longer, declaration) || NamesQuantified(relation.Shorter, declaration))
            {
                var at = substitution with { Every = bare };
                this.allowedRelations.Add(relation with { Longer = this.SubstituteSlotOrigin(relation.Longer, at), Shorter = this.SubstituteSlotOrigin(relation.Shorter, at) });
            }
        }

        return this.Choice(declaration, CollectionsMarshal.AsSpan(this.allowedRelations));
    }

    private EveryChoice Choice(Koto declaration, ReadOnlySpan<OriginRelation> relations)
    {
        var key = default(HashCode);
        key.Add(declaration);
        foreach (var relation in relations)
        {
            key.Add(relation);
        }

        ref var bucket = ref CollectionsMarshal.GetValueRefOrAddDefault(this.everyChoices, key.ToHashCode(), out _);
        foreach (var known in bucket ??= new(1))
        {
            if (ReferenceEquals(known.Declaration, declaration) && relations.SequenceEqual(known.Relations))
            {
                return known;
            }
        }

        var created = new EveryChoice(declaration, relations.ToArray());
        bucket.Add(created);
        return created;
    }

    // The law of an atom of `every` (the file's header).
    private void AddChoicePremises(OriginPremiseEnvironment environment, EveryChoice every)
    {
        var image = new ChoiceImage(every);
        foreach (var relation in every.Relations)
        {
            this.AddPremise(environment, this.MeetImage(relation.Longer, ref image, out _), this.MeetImage(relation.Shorter, ref image, out _), relation.Equality, PremiseRule(relation.Rule, OriginPremiseRule.Declaration), relation.Cases);
        }
    }

    // The Constraint `bound` of `clause` as a use in `scope` has to prove it, normalized there: under the use's substitution, each Origin that the clause's
    // declaration quantifies at every choice. Null where the premises leave nothing to prove (BeyondPremises). The one maker for each list that a use proves.
    private BoundConstraint? AskedConstraint(IsKoto clause, BoundConstraint bound, in CallSubstitution substitution, BindingScope scope, bool incomplete = false)
    {
        if (OriginOwner(clause) is not { } declaration || !this.NamesQuantified(bound, declaration))
        {
            return this.ContractConstraint(this.SubstituteConstraint(bound, substitution, incomplete), scope, null);
        }

        var every = this.ChoiceAt(declaration, substitution);
        return this.BeyondPremises(this.SubstituteConstraint(bound, substitution with { Every = every }, incomplete), clause, every, scope) is { } asked ? this.ContractConstraint(asked, scope, null) : null;
    }

    // What `asked` leaves to prove in `scope`: a conjunct that is there a premise of the same declaration, its own clause or one that a Contract or an
    // overridden member supplies, holds for every choice that its relations allow. A Constraint of another declaration that names such an Origin says it of one
    // choice alone.
    private BoundConstraint? BeyondPremises(BoundConstraint asked, IsKoto clause, EveryChoice every, BindingScope scope)
    {
        if (asked.Kind == ConstraintKind.And)
        {
            var (left, right) = (this.BeyondPremises(asked.Left!, clause, every, scope), this.BeyondPremises(asked.Right!, clause, every, scope));
            return left is null || right is null ? left ?? right : this.InternConstraint(new(ConstraintKind.And, left: left, right: right));
        }

        for (var current = scope; current is not null; current = current.Parent)
        {
            if (current.Constraints is not { } environment)
            {
                continue;
            }

            foreach (var fact in environment.Facts)
            {
                if (fact.Kind == asked.Kind && environment.StatedBy(fact, current.Owner, every.Declaration, OriginOwner) && this.NamesQuantified(fact, every.Declaration) &&
                    this.OneConstraint(this.SubstituteConstraint(fact, new CallSubstitution(clause, default) { SlotOwner = clause, Every = every }), asked, scope) &&
                    this.Allows(clause, every, scope) && this.AvailableConstraintFact(environment, fact, out _))
                {
                    return null;
                }
            }
        }

        return asked;
    }

    // Whether the premise of `clause`, for every choice that its declaration's relations allow as they stand there, covers each that `every` stands for.
    private bool Allows(IsKoto clause, EveryChoice every, BindingScope scope)
    {
        var stated = this.ChoiceAt(every.Declaration, new CallSubstitution(clause, default) { SlotOwner = clause });
        if (ReferenceEquals(stated, every))
        {
            return true;
        }

        var (image, provisional) = (new ChoiceImage(every), false);
        foreach (var relation in stated.Relations)
        {
            var (longer, shorter) = (this.MeetImage(relation.Longer, ref image, out _), this.MeetImage(relation.Shorter, ref image, out _));
            if (!this.OriginOutlivesAt(longer, shorter, scope.Owner, ref provisional) || (relation.Equality && !this.OriginOutlivesAt(shorter, longer, scope.Owner, ref provisional)))
            {
                return false;
            }
        }

        return true;
    }

    // SPEC 8.2.3, 8.3.1: whether two Constraints say one thing in `scope`: of one kind, their Types one there (IdentityProven). An identity premise is what makes
    // its own subject the other side, so two identities have one subject only where its parts are one: without it `S.(Get).Item` and `T.(Get).Item`, both `U`
    // by a premise of their own, would each be proven by the other's.
    private bool OneConstraint(BoundConstraint a, BoundConstraint b, BindingScope scope)
    {
        if (ReferenceEquals(a, b))
        {
            return true;
        }

        return a.Kind == b.Kind && a.Mask == b.Mask && One(a.Contract?.Type, b.Contract?.Type) && ReferenceEquals(a.Contract?.Declaration, b.Contract?.Declaration) &&
            One(a.RequiredType, b.RequiredType) && (a.Kind == ConstraintKind.TypeIdentity ? OneSubject(a.Subject!, b.Subject!) : One(a.Subject, b.Subject)) &&
            (a.Left is null ? b.Left is null : b.Left is not null && this.OneConstraint(a.Left, b.Left, scope)) &&
            (a.Right is null ? b.Right is null : b.Right is not null && this.OneConstraint(a.Right, b.Right, scope));

        bool One(BoundType? x, BoundType? y)
            => x is null ? y is null : y is not null && this.IdentityProven(this.ContractType(x, scope), this.ContractType(y, scope), scope, out _);

        bool OneSubject(BoundType x, BoundType y)
        {
            if (x.Kind != BoundTypeKind.AssociatedProjection || y.Kind != BoundTypeKind.AssociatedProjection)
            {
                return One(x, y);
            }

            if (!ReferenceEquals(x.Symbol, y.Symbol) || x.Components.Count != y.Components.Count || x.OriginArguments.Count != y.OriginArguments.Count)
            {
                return false;
            }

            var (one, provisional) = (true, false);
            for (var i = 0; one && i < x.Components.Count; i++)
            {
                one = One(x.Components[i], y.Components[i]);
            }

            for (var i = 0; one && i < x.OriginArguments.Count; i++)
            {
                one = this.OriginOutlivesAt(x.OriginArguments[i], y.OriginArguments[i], scope.Owner, ref provisional) && this.OriginOutlivesAt(y.OriginArguments[i], x.OriginArguments[i], scope.Owner, ref provisional);
            }

            return one;
        }
    }
}
