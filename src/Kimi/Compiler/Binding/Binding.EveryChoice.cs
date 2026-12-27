// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// SPEC 15.3.4: "The declaration proves it for all of these choices and picks none". A Constraint that quantifies an Origin is asked at a use for every choice
// of it that the declaration's relations allow there; in the declaration's own scope the same name is one unknown fixed Origin (OriginKind.ConstraintSet).
// - The atom: BoundOrigin.Every, "every choice of j at one use". One use's atoms share one EveryChoice, whose key is the declaration's relations that name a
//   quantified Origin, their other ends under the use's substitution (ChoiceAt): two uses with the same images ask one question, two others never meet.
// - Its law: those relations hold of the atom, whatever scope reads it, so they are given with its node (AddProjectionPremises), as a projection's are. No
//   other premise names it: a relation of the scope is one of the written name.
// - Its premises: a clause of the declaration that holds in the scope holds for every choice (BeyondPremises), the one comparison of such a premise with
//   the question; 8.2.3's judgment (IdentityProven) decides whether two of their Types are one.
// - Its readers: whoever reads such a clause at a use reads it at the use's choice, one object for one substitution: the proof (AskedConstraint), a premise's
//   instance in another declaration's scope (ConstraintEnvironment.AddStatement) and the expected call signature (SlotSolution.ExpectedSignature). What else
//   names the Origin, a parameter's Type or a relation that the use owes, names the one fixed Origin. The use's substitution holds the images of the
//   declaration's own Origins, as far as they are solved: a reader without them would name another choice than the rest.
// - No body names an atom: the literal that takes the expected signature has per-call Origins of its own in their place (OwnChoices).

using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    private readonly Dictionary<int, List<EveryChoice>> everyChoices = new(); // interned by the key, as a meet is by its operands (originExpressions)
    private readonly List<OriginRelation> allowedRelations = new(); // ChoiceAt's scratch
    private readonly Dictionary<BoundOrigin, BoundOrigin> ownChoices = new(ReferenceEqualityComparer.Instance); // OwnChoices' scratch

    // The atoms of one question (the file's header): the Origins that `declaration` quantifies in its Constraints, each at every choice that `relations`
    // allows, which name them by the atoms of the declaration's unrelated choice (Relations empty).
    internal sealed class EveryChoice(Koto declaration, OriginRelation[] relations)
    {
        private readonly List<BoundOrigin> atoms = new(1);

        internal Koto Declaration { get; } = declaration;

        internal OriginRelation[] Relations { get; } = relations;

        // The declaration's premises at this choice (HeldAt).
        internal Dictionary<BoundConstraint, BoundConstraint> Held { get; } = new(ReferenceEqualityComparer.Instance);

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

    // The first such Origin that `origin`, a meet read by its operands, names; null for none.
    private static BoundOrigin? QuantifiedIn(BoundOrigin origin, Koto declaration)
    {
        for (var i = 0; i < origin.Operands.Count; i++)
        {
            if (Quantified(origin.Operands[i], declaration))
            {
                return origin.Operands[i];
            }
        }

        return Quantified(origin, declaration) ? origin : null;
    }

    // What `every`'s declaration writes, at its choices and otherwise as written: `clause`, a node inside it, binds no slot and no Origin.
    private static CallSubstitution AtChoice(EveryChoice every, Koto clause) => new(clause, default) { Every = every };

    // `type`, of a clause on a slot of `declaration`, at every choice of what the declaration quantifies at a use under `substitution`.
    private BoundType? AtChoice(BoundType type, Koto declaration, in CallSubstitution substitution)
    {
        foreach (var origin in this.SummaryOf(type).Nodes)
        {
            if (QuantifiedIn(origin, declaration) is { } quantified)
            {
                return this.Substitute(type, AtChoice(this.ChoiceAt(declaration, substitution), quantified.Binder!));
            }
        }

        return type;
    }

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
            if ((QuantifiedIn(relation.Longer, declaration) ?? QuantifiedIn(relation.Shorter, declaration)) is not null)
            {
                var at = substitution with { Every = bare };
                this.allowedRelations.Add(relation with { Longer = this.SubstituteSlotOrigin(relation.Longer, at), Shorter = this.SubstituteSlotOrigin(relation.Shorter, at) });
            }
        }

        return this.Choice(declaration, CollectionsMarshal.AsSpan(this.allowedRelations));
    }

    // SPEC 7.7.1, 15.8.2: the expected signature as the header of `literal` takes it from a clause that quantifies an Origin. Each such Origin is a per-call
    // Origin of the literal's own, as its per-call inputs are (ClosureExpectation), so no body names a question's atom. No relation of the clause is a premise
    // of the body: a result Type that the literal omits is guided by the expected Type's form alone (ResultForm), so its Origins are what the body gives,
    // stated as the ones asked there where the fit of its values is to answer (OpenParts.Asked; StatedResult), and the proof of the Constraint, which has the
    // relations, compares.
    private BoundType OwnChoices(FunctionKoto literal, BoundType signature, ref OpenParts open)
    {
        var symbol = this.symbols[literal];
        symbol.AggregateInputOrigins?.Clear();
        this.ownChoices.Clear();
        foreach (var choice in this.SummaryOf(signature).Nodes)
        {
            if (choice.Every is not null)
            {
                var owned = symbol.AggregateInputOrigins ??= new();
                owned.Add(this.OriginAtom(literal, OriginKind.Input, InputCount(literal) + owned.Count, choice.Name));
                this.ownChoices.Add(choice, owned[^1]);
            }
        }

        if (this.ownChoices.Count == 0)
        {
            return signature;
        }

        signature = this.Substitute(signature, new CallSubstitution(literal, default) { Owned = this.ownChoices })!;
        if (literal.ReturnType is not null || !signature.Components[1].RelatesOrigin)
        {
            return signature;
        }

        open = open with { Asked = signature.Components[1] };
        var saved = this.EnterBody(new(symbol));
        var query = this.partForms.Begin(this.storageVersion);
        try
        {
            var form = new ResultForm(this, literal, query);
            return this.types.Rebuild(signature, [signature.Components[0], form.Part(signature.Components[1], OriginVariance.Covariant)], signature.Origin, []);
        }
        finally
        {
            this.partForms.End(query);
            this.LeaveBody(saved);
        }
    }

    // OwnChoices' opening of the expected result: each Origin position takes the next region of the literal's body.
    private struct ResultForm(Binding binding, FunctionKoto literal, uint query) : IPartRewrite
    {
        private int next;

        public BoundOrigin Origin(BoundOrigin origin, OriginVariance row, int place = -1)
        {
            var region = binding.AnnotatedOuterRegion(literal, this.next++);
            binding.JoinRow(region, RegionRow.Of(row));
            return region;
        }

        public BoundType Part(BoundType current, OriginVariance variance, in PartSite at = default) => binding.OpenPartOnce(current, variance, query, ref this);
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
        var plain = this.SubstituteConstraint(bound, substitution, incomplete);
        if (OriginOwner(clause) is not { } declaration ||
            ReferenceEquals(plain, this.SubstituteConstraint(bound, substitution with { Every = this.Choice(declaration, []) }, incomplete)))
        {
            return this.ContractConstraint(plain, scope, null); // it names no Origin that the declaration quantifies
        }

        var every = this.ChoiceAt(declaration, substitution);
        return this.BeyondPremises(this.SubstituteConstraint(bound, substitution with { Every = every }, incomplete), clause, every, scope);
    }

    // What `asked` leaves to prove in `scope`, normalized there: a conjunct that is there a premise of the same declaration, its own clause or one that an
    // overridden member or a requirement supplies, holds for every choice that its relations allow. A Constraint of another declaration that names such an
    // Origin says it of one choice alone. The premise that is the question itself is looked for first: 8.2.3's judgment is asked only where there is none.
    private BoundConstraint? BeyondPremises(BoundConstraint asked, IsKoto clause, EveryChoice every, BindingScope scope)
    {
        if (asked.Kind == ConstraintKind.And)
        {
            var (left, right) = (this.BeyondPremises(asked.Left!, clause, every, scope), this.BeyondPremises(asked.Right!, clause, every, scope));
            return left is null || right is null ? left ?? right : this.InternConstraint(new(ConstraintKind.And, left: left, right: right));
        }

        var normal = this.ContractConstraint(asked, scope, null);
        return this.IsPremise(clause, every, scope, held => ReferenceEquals(held, asked) || ReferenceEquals(held, normal)) ||
            this.IsPremise(clause, every, scope, held => this.OneConstraint(held, asked, normal, scope)) ? null : normal;
    }

    // Whether a premise that the declaration of `clause` states and `scope` holds is, at `every`, one that `asked` accepts.
    private bool IsPremise(IsKoto clause, EveryChoice every, BindingScope scope, Func<BoundConstraint, bool> asked)
    {
        for (var current = scope; current is not null; current = current.Parent)
        {
            if (current.Constraints is not { } environment)
            {
                continue;
            }

            foreach (var fact in environment.Facts)
            {
                if (this.HeldAt(fact, clause, every) is var held && !ReferenceEquals(held, fact) && asked(held) && this.Covers(environment, current.Owner, fact, clause, every, scope) &&
                    this.AvailableConstraintFact(environment, fact, out _))
                {
                    return true;
                }
            }
        }

        return false;
    }

    // `fact` at `every`, made once; itself where it names no Origin that the declaration quantifies.
    private BoundConstraint HeldAt(BoundConstraint fact, IsKoto clause, EveryChoice every)
        => every.Held.TryGetValue(fact, out var held) ? held : every.Held[fact] = this.SubstituteConstraint(fact, AtChoice(every, clause));

    // Whether `fact`, held in `owner`'s scope, is a premise of `every`'s declaration there and holds for each choice that `every` stands for: its own clause
    // where the declaration's Origins are its own, a Contract's clause, which owns what it quantifies and states no relation, where the Contract supplies it,
    // an instance in another scope at the choice that its Statement keeps. A fact with none of them is no such premise.
    private bool Covers(ConstraintEnvironment environment, Koto owner, BoundConstraint fact, IsKoto clause, EveryChoice every, BindingScope scope)
        => (((ReferenceEquals(owner, every.Declaration) && environment.DirectFacts.Contains(fact)) ||
                environment.DerivedFacts.Exists(x => ReferenceEquals(x.Fact, fact) && x.Origin is { } origin && ReferenceEquals(OriginOwner(origin), every.Declaration))) &&
                this.Allows(this.ChoiceAt(every.Declaration, new CallSubstitution(clause, default)), every, scope)) ||
            environment.StatedChoices(fact, every.Declaration).Any(stated => this.Allows(stated, every, scope));

    // Whether each choice that `every` stands for is one of `stated`: the relations of `stated` hold of `every`'s atoms.
    private bool Allows(EveryChoice stated, EveryChoice every, BindingScope scope)
    {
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

    // SPEC 8.2.3, 8.3.1: whether `premise` and `asked`, whose form in `scope` is `normal`, say one thing there: of one kind, their Types one (IdentityProven).
    // An identity premise is what makes its own subject the other side, so a projection that it is about is no other Type's: the asked subject, read through
    // the bindings of its conformances, has to be that projection still, part by part. Without it `S.(Get).Item` and `T.(Get).Item`, both `U` by a premise of
    // their own, would each be proven by the other's, and a subject whose binding ends at `U` by either. This is the safe half of "one without the premise",
    // not that rule: a projection that an identity of its own names another is asked for in vain, and a parameter's identity has no guard. Neither costs a
    // use: no Type is every choice of an Origin that no relation pins, and one that a relation pins is one Type.
    private bool OneConstraint(BoundConstraint premise, BoundConstraint asked, BoundConstraint normal, BindingScope scope)
    {
        return premise.Kind == asked.Kind && premise.Mask == asked.Mask && ReferenceEquals(premise.Contract?.Declaration, asked.Contract?.Declaration) &&
            (premise.Kind == ConstraintKind.TypeIdentity ? OneSubject(premise.Subject!, normal.Subject!) : One(premise.Subject, normal.Subject)) &&
            One(premise.Contract?.Type, normal.Contract?.Type) && One(premise.RequiredType, normal.RequiredType) &&
            OnePart(premise.Left, asked.Left) && OnePart(premise.Right, asked.Right);

        bool OnePart(BoundConstraint? x, BoundConstraint? y)
            => x is null ? y is null : y is not null && this.OneConstraint(x, y, this.ContractConstraint(y, scope, null), scope);

        bool One(BoundType? x, BoundType? y)
            => x is null ? y is null : y is not null && this.IdentityProven(this.ContractType(x, scope), y, scope, out _);

        bool OneSubject(BoundType x, BoundType y)
        {
            if (x.Kind != BoundTypeKind.AssociatedProjection && asked.Subject!.Kind != BoundTypeKind.AssociatedProjection)
            {
                return One(x, y);
            }

            if (y.Kind != BoundTypeKind.AssociatedProjection || this.ContractType(x, scope) is not { Kind: BoundTypeKind.AssociatedProjection } own || !ReferenceEquals(own.Symbol, y.Symbol) ||
                own.Components.Count != y.Components.Count || own.OriginArguments.Count != y.OriginArguments.Count)
            {
                return false;
            }

            var (one, provisional) = (true, false);
            for (var i = 0; one && i < own.Components.Count; i++)
            {
                one = One(own.Components[i], y.Components[i]);
            }

            for (var i = 0; one && i < own.OriginArguments.Count; i++)
            {
                one = this.OriginOutlivesAt(own.OriginArguments[i], y.OriginArguments[i], scope.Owner, ref provisional) &&
                    this.OriginOutlivesAt(y.OriginArguments[i], own.OriginArguments[i], scope.Owner, ref provisional);
            }

            return one;
        }
    }
}
