// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Binding.TypeIdentity's supply at every depth (SPEC 8.3.2, 8.3.3; the entry file states the classes' contract): what one Contract premise
// supplies, and the classes that all the premises of a declaration give the Types that it states.
public sealed partial class Binding
{
    private IdentityClasses? identityStated; // StatedClasses' table, and the one that it is held against; reused
    private IdentityClasses? identityJoined;

    internal sealed partial class IdentityClasses
    {
        // Whether `wider`, a table of this one's premises and others, makes the same of `asked`, each a node of both, and of what a
        // constructed Type of their classes shows: no more of them one, and no other constructed.
        internal bool Agrees(IdentityClasses wider, IEnumerable<BoundType> asked)
        {
            var (own, walk) = (new Dictionary<int, int>(), new List<BoundType>(asked));
            for (var i = 0; i < walk.Count; i++)
            {
                var (root, other) = (this.ClassOf(walk[i]), wider.ClassOf(walk[i]));
                if (!own.TryAdd(other, root))
                {
                    if (own[other] != root)
                    {
                        return false;
                    }

                    continue;
                }

                var (shown, more) = (this.ConstructedMember(root, -1), wider.ConstructedMember(other, -1));
                if (shown < 0 != more < 0)
                {
                    return false;
                }

                for (var k = 0; shown >= 0 && k < Arity(this.types[shown]); k++)
                {
                    walk.Add(Component(this.types[shown], k));
                }
            }

            return true;
        }
    }

    // SPEC 8.3.2: what the Contract premise `premise` supplies as `scope` reads it, conjunct by conjunct, appended to `into`; the meet of the
    // Completions read. A clause that its Contract's declaration refuses (an expanding supply, SPEC 8.3.3: the premise forming the growing
    // set, FailPremise) supplies nothing, a dependent failure whose record is the Contract's.
    private Completion Supplied(BoundConstraint premise, BindingScope scope, List<BoundConstraint> into)
    {
        if (premise is not { Subject: { } holder, Contract: { Contract: { } shape } contract })
        {
            return Completion.Complete;
        }

        var available = this.AvailableContractPremise(contract, out var read);
        var supply = new ContractSupply(this, shape, holder, scope);
        while (supply.MoveNext())
        {
            if (!available || supply.Current is not { Premise: { } supplied, Clause: var clause })
            {
                continue;
            }

            if (clause is not null && HirTables.Constraint(clause) is { } origin && this.FailedClauseRead(clause, origin) is { } refused)
            {
                this.ScopeReads.Limit ??= refused; // A clause refused in its Contract's view supplies nothing: an Unknown over it rests on the Contract's record.
                continue;
            }

            AddConjuncts(into, supplied);
        }

        return Meet(read, supply.Completion);
    }

    // SPEC 8.2.3, 8.3.2, 15.6.4 ("in one step or several"; PLAN G3285, G3397): the classes that the premises of `scope` give the Types
    // `stated` (each with its parts), Origins kept and whatever a use supplied: the declared identities and those that the declared Contract
    // premises supply at any depth. Null where they are not decided, for a reader that then may not decide: past OriginsAsideBudget, a supply
    // or a class not final, at a limit or unproven, or a table of the scope being built. `more`: premises that hold there besides, of an instance (OwnNames).
    // A Contract supplies itself again at the next link without end (`T is Node` gives `T.Next is Node`, SPEC 8.3.3), and many at many
    // places. So a premise whose Contract was said of an earlier subject is left unread, only where that is shown to give the stated Types nothing:
    // - Every row of the table is supplied, so what it joins is one: it holds nothing false.
    // - A second table also joins the subject of each premise left unread with that earlier one, whose premise was read. What a premise supplies
    //   is made of its subject and its Contract alone, so, step by step, the second table holds the whole endless supply.
    // - Where the two tables make the same of the stated Types, the supply, which lies between them, does too: nothing is missing. Else the
    //   premises are read, and it is asked again one step deeper; the second table's joins are never in the answer.
    // - It ends: a supply that is finite is read whole at the latest, and what a flat recursion says repeats, so that the joins say nothing
    //   new; what repeats nowhere meets the budget.
    private IdentityClasses? StatedClasses(BindingScope scope, HashSet<BoundType> stated, List<BoundConstraint>? more = null)
    {
        if (!this.identityBuilding.Add(scope))
        {
            return null;
        }

        var (rows, start, seeds) = (this.identityRows, this.identityRows.Count, this.identitySeeds.Count);
        try
        {
            var met = new HashSet<BoundConstraint>(ReferenceEqualityComparer.Instance);
            var first = new Dictionary<BoundType, BoundType>(ReferenceEqualityComparer.Instance); // the subject of which each Contract was said first
            var (read, unread, supplied) = (new List<BoundConstraint>(), new List<BoundConstraint>(), new List<BoundConstraint>());
            this.identitySeeds.AddRange(stated);
            for (var current = scope; current is not null; current = current.Parent)
            {
                foreach (var fact in current.Constraints?.DeclaredFacts ?? [])
                {
                    if (fact.Kind == ConstraintKind.Contract && this.AvailableConstraintFact(current.Constraints!, fact, out _))
                    {
                        Say(fact);
                    }
                }
            }

            more?.ForEach(Say);
            for (var (next, work) = (0, 0); met.Count + work <= OriginsAsideBudget;)
            {
                if (next < read.Count)
                {
                    if (this.Supplied(read[next++], scope, supplied) != Completion.Complete)
                    {
                        return null;
                    }

                    supplied.ForEach(Say);
                    supplied.Clear();
                    continue;
                }

                var classes = this.ClassesOver(this.identityStated ??= new(this), scope, rows, start, seeds);
                if (!classes.Final || classes.Worst != IdentityClasses.One)
                {
                    // No instance meets premises known to differ, and an error of the premises that has its record needs no other (SPEC 23.1.2).
                    return classes.Final && (classes.Worst >= IdentityClasses.Structure || this.IdentityRecorded(scope)) ? classes : null;
                }

                // One that is by class a premise read needs no join.
                var (own, known) = (rows.Count, read.ConvertAll(premise => Key(classes, premise)).ToHashSet());
                foreach (var premise in unread)
                {
                    if (!known.Contains(Key(classes, premise)))
                    {
                        Join(premise.Subject!, first[premise.Contract!.Type!]);
                    }
                }

                if (rows.Count == own)
                {
                    return classes;
                }

                var joined = this.ClassesOver(this.identityJoined ??= new(this), scope, rows, start, seeds);
                rows.RemoveRange(own, rows.Count - own);
                if (joined.Worst == IdentityClasses.One && classes.Agrees(joined, stated))
                {
                    return classes;
                }

                work += joined.Nodes;
                read.AddRange(unread);
                unread.Clear();
            }

            return null;

            // A supplied identity is a row; a premise whose Contract reaches an identity (HoldsIdentity) is read, or left unread.
            void Say(BoundConstraint fact)
            {
                if (!met.Add(fact))
                {
                    return;
                }

                if (fact.Kind == ConstraintKind.TypeIdentity)
                {
                    rows.Add(new(fact, null, null, null, Completion.Complete));
                }
                else if (fact is { Kind: ConstraintKind.Contract, Subject: { } subject, Contract: { Type: { } type } contract } && HirTables.Symbol(contract.Declaration)?.Contract is { HoldsIdentity: true })
                {
                    this.identitySeeds.Add(subject);
                    this.identitySeeds.Add(type);
                    (first.TryAdd(type, subject) || stated.Contains(subject) ? read : unread).Add(fact);
                }
            }

            void Join(BoundType a, BoundType b) => rows.Add(new(this.InternConstraint(new(ConstraintKind.TypeIdentity, a, b)), null, null, null, Completion.Complete));

            static (int Subject, int Contract) Key(IdentityClasses table, BoundConstraint premise) => (table.ClassOf(premise.Subject!), table.ClassOf(premise.Contract!.Type!));
        }
        finally
        {
            rows.RemoveRange(start, rows.Count - start);
            this.identitySeeds.RemoveRange(seeds, this.identitySeeds.Count - seeds);
            this.identityBuilding.Remove(scope);
        }
    }

    // Whether an identity error of a scope, or of one around it, has its record.
    private bool IdentityRecorded(BindingScope scope)
    {
        var current = scope;
        while (current is not null && !this.identityRecorded.ContainsKey(current))
        {
            current = current.Parent;
        }

        return current is not null;
    }
}
