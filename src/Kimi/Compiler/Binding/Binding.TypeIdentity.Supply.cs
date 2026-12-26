// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Compiler;

// Binding.TypeIdentity's classes of the Types that a declaration states (SPEC 8.2.3, 8.5.3; the entry file states the classes' contract).
public sealed partial class Binding
{
    // An implementation limit (F's ruling 10; DECISIONS R7-M306): the identities that StatedClasses may say of a scope's families' patterns.
    internal const int OriginsAsideBudget = 1 << 12;

    private IdentityClasses? identityStated; // StatedClasses' table, reused

    internal sealed partial class IdentityClasses
    {
        // The Origins that the nodes' families are applied at, each as often as it stands there.
        internal IEnumerable<BoundOrigin> AppliedOrigins => this.types.Where(static type => type.Kind == BoundTypeKind.AssociatedProjection).SelectMany(static type => type.OriginArguments);
    }

    // SPEC 8.2.3, 8.3.2, 15.6.4 ("in one step or several"; PLAN G3285, G3397): the classes that the premises of `scope` give the Types
    // `stated` (each with its parts), Origins kept and whatever a use supplied: the identities that the declarations write and those that
    // their premises supply. Null where they are not decided, for a reader that then may not decide: past OriginsAsideBudget or a supply's
    // limit, a premise or a class not final or unproven, or a table of the scope being built. Its one reader is CalleeFormsOf.
    // A fact of a family's pattern (`T.X(o).Item is U`) holds at every application (SPEC 8.5.3; PLAN G3417). It is said at every Origin that
    // an application in the table names, and at `static`, which stands for all others: what holds through one of those holds through it. So no
    // application has to be matched with a pattern, and nothing is said of the pattern itself.
    private IdentityClasses? StatedClasses(BindingScope scope, HashSet<BoundType> stated)
    {
        if (!this.identityBuilding.Add(scope))
        {
            return null;
        }

        var seeds = this.identitySeeds.Count;
        try
        {
            var (said, patterns) = (new HashSet<BoundConstraint>(ReferenceEqualityComparer.Instance), new List<(BoundConstraint Fact, BoundOrigin[] Parameters)>());
            var origins = new List<BoundOrigin> { BoundOrigin.Static };
            this.identitySeeds.AddRange(stated);
            for (var current = scope; current is not null; current = current.Parent)
            {
                if (current.Constraints is not { } environment)
                {
                    continue;
                }

                if (environment.Cut)
                {
                    return null;
                }

                foreach (var fact in environment.IdentityFacts)
                {
                    if (!environment.Declares(fact) || !this.AvailableConstraintFact(environment, fact, out var read))
                    {
                        continue;
                    }

                    if (read != Completion.Complete)
                    {
                        return null;
                    }

                    if (IsFamilyPattern(fact.Subject))
                    {
                        patterns.Add((fact, Parameters(fact.Subject!)));
                    }
                    else
                    {
                        said.Add(fact);
                    }
                }
            }

            while (true)
            {
                patterns.ForEach(pattern => Say(pattern.Fact, pattern.Parameters, new BoundOrigin[pattern.Parameters.Length], 0));
                if (patterns.Count != 0 && said.Count > OriginsAsideBudget)
                {
                    return null;
                }

                var classes = this.identityStated ??= new(this);
                classes.Open(scope);
                foreach (var fact in said)
                {
                    classes.Premise(fact.Subject!, fact.RequiredType!, Completion.Complete);
                }

                this.CloseTable(classes, seeds);
                if (!classes.Final || classes.Worst != IdentityClasses.One)
                {
                    // No instance meets premises known to differ, and an error of the premises that has its record needs no other (SPEC 23.1.2).
                    return classes.Final && (classes.Worst >= IdentityClasses.Structure || Recorded()) ? classes : null;
                }

                var named = patterns.Count == 0 ? [] : classes.AppliedOrigins.Where(origin => !this.NamesFamilyParameter(origin)).Except(origins).ToList();
                if (named.Count == 0)
                {
                    return classes;
                }

                origins.AddRange(named);
            }

            // The parameters of a pattern's families (IsFamilyLink).
            static BoundOrigin[] Parameters(BoundType subject)
            {
                var parameters = new List<BoundOrigin>();
                for (; subject.Kind == BoundTypeKind.AssociatedProjection; subject = subject.Components[0])
                {
                    parameters.AddRange(IsFamilyLink(subject) ? subject.OriginArguments : []);
                }

                return [.. parameters];
            }

            // Says a pattern's fact at `origins`, for each of its parameters from `next` on.
            void Say(BoundConstraint fact, BoundOrigin[] parameters, BoundOrigin[] at, int next)
            {
                if (next == at.Length)
                {
                    said.Add(this.ConstraintAt(fact, fact.Subject!.Symbol!.Declaration, [], new([], null, null, parameters, at)));
                    return;
                }

                for (var i = 0; i < origins.Count && said.Count <= OriginsAsideBudget; i++)
                {
                    at[next] = origins[i];
                    Say(fact, parameters, at, next + 1);
                }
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
            this.identitySeeds.RemoveRange(seeds, this.identitySeeds.Count - seeds);
            this.identityBuilding.Remove(scope);
        }
    }
}
