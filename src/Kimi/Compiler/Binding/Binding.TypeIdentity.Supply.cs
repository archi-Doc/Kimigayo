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
        // The Origins that the nodes' families are applied at, each as often as it stands there.
        internal IEnumerable<BoundOrigin> AppliedOrigins => this.types.Where(static type => type.Kind == BoundTypeKind.AssociatedProjection).SelectMany(static type => type.OriginArguments);

        // The projections that the premises make one with a Type which names one of `stated`, for each class and each root of a chain one.
        internal List<BoundType> Naming(IEnumerable<BoundType> stated)
        {
            var asked = stated.Select(this.ClassOf).ToHashSet();
            var (names, met, found) = (new Dictionary<int, bool>(), new HashSet<(int Class, BoundType Root)>(), new List<BoundType>());
            foreach (var type in this.types.ToArray())
            {
                if (type.Kind == BoundTypeKind.AssociatedProjection && Names(this.ClassOf(type)) && met.Add((this.ClassOf(type), Chain(type).Root)))
                {
                    found.Add(type);
                }
            }

            return found;

            bool Names(int root)
            {
                if (names.TryGetValue(root, out var known))
                {
                    return known;
                }

                names[root] = false; // A class met below itself is asked already.
                var (shown, answer) = (this.ConstructedMember(root, -1), asked.Contains(root));
                for (var k = 0; !answer && shown >= 0 && k < Arity(this.types[shown]); k++)
                {
                    answer = Names(this.ClassOf(Component(this.types[shown], k)));
                }

                return names[root] = answer;
            }
        }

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

    // The Type at the root of a subject's chain of projections, and the number of its links.
    private static (BoundType Root, int Links) Chain(BoundType subject)
    {
        var links = 0;
        for (; subject.Kind == BoundTypeKind.AssociatedProjection; links++)
        {
            subject = subject.Components[0];
        }

        return (subject, links);
    }

    // SPEC 8.3.2: what the Contract premise `premise` supplies as `scope` reads it, conjunct by conjunct, appended to `into`; the Completion of its
    // Contract's read. A clause that its Contract's declaration refuses (one that forms a cycle, SPEC 8.3.3: FailRecursive; a failed premise,
    // FailPremise) supplies nothing, a dependent failure whose record is the Contract's.
    private Completion Supplied(BoundConstraint premise, BindingScope scope, List<BoundConstraint> into)
    {
        if (premise is not { Subject: { } holder, Contract: { Contract: { } shape } contract })
        {
            return Completion.Complete;
        }

        var available = this.AvailableContractPremise(contract, out var read);
        foreach (var (_, _, supplied, clause) in new ContractSupply(this, shape, holder, scope))
        {
            if (!available || supplied is null)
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

        return read;
    }

    // SPEC 8.2.3, 8.3.2, 15.6.4 ("in one step or several"; PLAN G3285, G3397): the classes that the premises of `scope` give the Types
    // `stated` (each with its parts), Origins kept and whatever a use supplied: the declared identities and those that the declared Contract
    // premises supply at any depth. Null where they are not decided, for a reader that then may not decide: past OriginsAsideBudget, a supply
    // or a class not final, at a limit or unproven, or a table of the scope being built. Its one reader is CalleeFormsOf.
    // No Contract supplies itself again (SPEC 8.3.3), but a supply can be wide: one Contract at many places, each with all that it supplies.
    // So a subject whose Contracts were said before is left unread, only where that is shown to give the stated Types nothing:
    // - Every row of the table is supplied, so what it joins is one: it holds nothing false.
    // - A second table also joins each subject left unread with a partner, one of whose premises was read for each of its own (Partner). What
    //   a premise supplies is made of its subject and its Contract alone, so, step by step, the second table holds the whole supply,
    //   whichever partner each has.
    // - Where the two tables make the same of the stated Types, the supply, which lies between them, does too: nothing is missing. Else the
    //   shallowest subjects joined are read, and it is asked again; the second table's joins are never in the answer.
    // - A fact of a family's pattern (`T.X{o} is C`) holds at every application (SPEC 8.5.3; PLAN G3417). It is said at every Origin that an
    //   application in the table names, and at `static`, which stands for all others: what holds through one of those holds through it. So no
    //   application has to be matched with a pattern, and nothing is said of the pattern itself.
    // - It ends: a supply is finite and is read whole at the latest; one that is too wide meets the budget.
    private IdentityClasses? StatedClasses(BindingScope scope, HashSet<BoundType> stated)
    {
        if (!this.identityBuilding.Add(scope))
        {
            return null;
        }

        var (rows, start, seeds) = (this.identityRows, this.identityRows.Count, this.identitySeeds.Count);
        try
        {
            var (met, said, open) = (new HashSet<BoundConstraint>(ReferenceEqualityComparer.Instance), new HashSet<(BoundType Root, Koto Contract)>(), new HashSet<BoundType>(ReferenceEqualityComparer.Instance));
            var premises = new Dictionary<BoundType, List<BoundConstraint>>(ReferenceEqualityComparer.Instance); // what was said of each subject
            var (read, supplied, joins) = (new List<BoundConstraint>(), new List<BoundConstraint>(), new List<BoundType>());
            var (patterns, origins) = (new List<BoundConstraint>(), new List<BoundOrigin> { BoundOrigin.Static });
            this.identitySeeds.AddRange(stated);
            for (var current = scope; current is not null; current = current.Parent)
            {
                if (current.Constraints is not { } environment)
                {
                    continue;
                }

                foreach (var fact in environment.DirectFacts)
                {
                    SayDeclared(environment, fact);
                }

                foreach (var row in environment.DerivedFacts)
                {
                    if (environment.Holds(row.From))
                    {
                        SayDeclared(environment, row.Fact); // What it supplies in turn is said from it (Supplied).
                    }
                }
            }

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
                    return classes.Final && (classes.Worst >= IdentityClasses.Structure || Recorded()) ? classes : null;
                }

                work += classes.Nodes;
                if (patterns.Count != 0 && classes.AppliedOrigins.Where(origin => !this.NamesFamilyParameter(origin)).Except(origins).ToList() is { Count: > 0 } named)
                {
                    origins.AddRange(named);
                    patterns.ForEach(fact => Apply(fact, new BoundOrigin[fact.Subject!.OriginArguments.Count], 0));
                    continue;
                }

                var (own, known, first) = (rows.Count, new HashSet<(int Subject, int Contract)>(), new Dictionary<(BoundType Root, int Contract), BoundType>());
                foreach (var premise in read)
                {
                    var contract = classes.ClassOf(premise.Contract!.Type!);
                    known.Add((classes.ClassOf(premise.Subject!), contract));
                    first.TryAdd((Chain(premise.Subject!).Root, contract), premise.Subject!);
                }

                joins.Clear();
                var alone = new List<BoundType>();
                foreach (var subject in premises.Keys)
                {
                    if (open.Contains(subject))
                    {
                        continue;
                    }

                    var partner = Partner(subject);
                    if (partner is null)
                    {
                        alone.Add(subject);
                    }
                    else if (!ReferenceEquals(partner, subject))
                    {
                        joins.Add(subject);
                        Row(this.InternConstraint(new(ConstraintKind.TypeIdentity, subject, partner)));
                    }
                }

                if (alone.Count == 0)
                {
                    if (joins.Count == 0)
                    {
                        return classes;
                    }

                    var joined = this.ClassesOver(this.identityJoined ??= new(this), scope, rows, start, seeds);
                    work += joined.Nodes;
                    if (joined.Worst == IdentityClasses.One && classes.Agrees(joined, stated))
                    {
                        return classes;
                    }

                    var shallowest = joins.Min(static subject => Chain(subject).Links);
                    alone.AddRange(joins.Where(subject => Chain(subject).Links == shallowest));
                }

                rows.RemoveRange(own, rows.Count - own);
                alone.ForEach(Open);

                // `subject` itself, where premises were read of its class that are by class all that is said of it; else the first subject below the
                // same root with its first Contract, where it is one: below another root it would make two Types one that nothing relates. Null:
                // `subject` has to be read.
                BoundType? Partner(BoundType subject)
                    => Holds(subject, subject) ? subject :
                        first.TryGetValue((Chain(subject).Root, classes.ClassOf(premises[subject][0].Contract!.Type!)), out var other) && Holds(other, subject) ? other : null;

                bool Holds(BoundType link, BoundType subject)
                    => premises[subject].TrueForAll(premise => known.Contains((classes.ClassOf(link), classes.ClassOf(premise.Contract!.Type!))));
            }

            return null;

            // Every fact said was read whole (Supplied's Completion, above), so a row is final.
            void Row(BoundConstraint fact) => rows.Add(new(fact, null, null, null, Completion.Complete));

            // A fact that `environment` Declares, where it is available.
            void SayDeclared(ConstraintEnvironment environment, BoundConstraint fact)
            {
                if (Identifies(fact) && this.AvailableConstraintFact(environment, fact, out _))
                {
                    Say(fact);
                }
            }

            // Says a fact of a family's pattern at `origins`, for each of its parameters from `next` on.
            void Apply(BoundConstraint fact, BoundOrigin[] at, int next)
            {
                if (next == at.Length)
                {
                    var family = fact.Subject!;
                    Say(this.ConstraintAt(fact, family.Symbol!.Declaration, [], new([], null, null, (BoundOrigin[])family.OriginArguments, at)));
                    return;
                }

                for (var i = 0; i < origins.Count && met.Count <= OriginsAsideBudget; i++)
                {
                    at[next] = origins[i];
                    Apply(fact, at, next + 1);
                }
            }

            // A supplied identity is a row. A subject is read, with every premise said of it, where it is stated or is the first below its root to
            // have one of their Contracts' declarations; else it waits for the tables. A fact of a family's pattern is said at its applications (Apply).
            void Say(BoundConstraint fact)
            {
                if (!Identifies(fact) || !met.Add(fact))
                {
                    return;
                }

                if (fact.Subject is { } family && IsFamilyLink(family))
                {
                    patterns.Add(fact);
                    Apply(fact, new BoundOrigin[family.OriginArguments.Count], 0);
                    return;
                }

                if (fact.Kind == ConstraintKind.TypeIdentity)
                {
                    Row(fact);
                }
                else if (fact is { Subject: { } subject, Contract: { Type: { } type } contract })
                {
                    this.identitySeeds.Add(subject);
                    this.identitySeeds.Add(type);
                    if (!premises.TryGetValue(subject, out var own))
                    {
                        premises.Add(subject, own = []);
                    }

                    own.Add(fact);
                    if (open.Contains(subject))
                    {
                        read.Add(fact);
                    }
                    else if (said.Add((Chain(subject).Root, contract.Declaration)) || stated.Contains(subject))
                    {
                        Open(subject);
                    }
                }
            }

            // Whether a fact is an identity or a premise whose Contract reaches one (HoldsIdentity); no other is said.
            static bool Identifies(BoundConstraint fact)
                => fact is { Kind: ConstraintKind.TypeIdentity, Subject: not null, RequiredType: not null } ||
                    (fact is { Kind: ConstraintKind.Contract, Subject: not null, Contract: { Type: not null } contract } && HirTables.Symbol(contract.Declaration)?.Contract is { HoldsIdentity: true });

            void Open(BoundType subject)
            {
                open.Add(subject);
                read.AddRange(premises[subject]);
            }

            bool Recorded()
            {
                var current = scope;
                while (current is not null && !this.identityRecorded.ContainsKey(current))
                {
                    current = current.Parent;
                }

                return current is not null;
            }
        }
        finally
        {
            rows.RemoveRange(start, rows.Count - start);
            this.identitySeeds.RemoveRange(seeds, this.identitySeeds.Count - seeds);
            this.identityBuilding.Remove(scope);
        }
    }
}
