// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Binding.TypeIdentity's classes of the Types that a declaration states (SPEC 8.2.3, 8.5.3; the entry file states the classes' contract).
public sealed partial class Binding
{
    private IdentityClasses? identityStated; // StatedClasses' own table, reused

    internal sealed partial class IdentityClasses
    {
        // The projections, at `static`, that a family's clause makes one Type at every Origin (StatedClasses); null where no family's clause is said.
        internal HashSet<BoundType>? Every { get; set; }

        // The projections that the premises make one with a Type which names an Origin or one of `stated`. An argument whose family has that Type at every Origin brings nothing (SPEC 15.6.4), and is
        // `static` here.
        internal List<BoundType> Naming(IEnumerable<BoundType> stated)
        {
            var asked = stated.Select(this.ClassOf).ToHashSet();
            var names = new Dictionary<int, bool>();
            return this.types.ToArray().Where(type => type.Kind == BoundTypeKind.AssociatedProjection && Names(this.ClassOf(type))).Select(type => this.Every is { } every ? AtFamily(type, every) : type).Distinct().ToList();

            BoundType AtFamily(BoundType type, HashSet<BoundType> every)
            {
                for (var at = type; at.Kind == BoundTypeKind.AssociatedProjection; at = at.Components[0])
                {
                    foreach (var argument in (BoundOrigin[])at.OriginArguments)
                    {
                        var other = binding.PartAtCall(type, null, argument, BoundOrigin.Static);
                        type = every.Contains(other) ? other : type;
                    }
                }

                return type;
            }

            bool Names(int root)
            {
                if (names.TryGetValue(root, out var known))
                {
                    return known;
                }

                names[root] = false; // A class met below itself is asked already.
                var shown = this.ConstructedMember(root, -1);
                var answer = asked.Contains(root) || (shown >= 0 && this.types[shown].CarriesOrigin);
                for (var k = 0; !answer && shown >= 0 && k < Arity(this.types[shown]); k++)
                {
                    answer = Names(this.ClassOf(Component(this.types[shown], k)));
                }

                return names[root] = answer;
            }
        }

        // The nodes that hold Origins, by their heads and their components' classes (HeadKey).
        internal Dictionary<int, List<BoundType>> ByHead()
        {
            var heads = new Dictionary<int, List<BoundType>>();
            foreach (var type in this.types)
            {
                if (type.CarriesOrigin)
                {
                    (CollectionsMarshal.GetValueRefOrAddDefault(heads, this.HeadKey(type), out _) ??= []).Add(type);
                }
            }

            return heads;
        }

        // Whether two Types are one but for the Origins that they name themselves: one head over the same classes.
        internal bool SameButForOwnOrigins(BoundType x, BoundType y)
            => SameHead(binding.types, x, y) && OwnOrigins(x).Count == OwnOrigins(y).Count && Enumerable.Range(0, x.Components.Count).All(i => this.ComponentClass(x.Components[i]) == this.ComponentClass(y.Components[i]));

        internal int HeadKey(BoundType type)
            => type.Components.Aggregate(HashCode.Combine(type.Kind, type.Symbol, type.Semantics), (hash, component) => HashCode.Combine(hash, this.ComponentClass(component)));
    }

    // The Origins that a Type names itself: its arguments, then its layer's.
    private static List<BoundOrigin> OwnOrigins(BoundType type)
    {
        var origins = new List<BoundOrigin>(type.OriginArguments);
        if (type.Origin is { } origin)
        {
            origins.Add(origin);
        }

        return origins;
    }

    // SPEC 8.2.3, 8.3.2, 15.6.4 ("in one step or several"; PLAN G3285, G3397): the classes that the premises of `scope` give the Types
    // `stated` (each with its parts), Origins kept. Null where they are not decided, for a reader that then may not decide: a table that is Limited,
    // not final or being built, or a class at a limit or unproven that has no record. Its one reader is CalleeFormsOf.
    // They are the view's own (ClassesOf), whose list is whole. But a fact that names the Origin parameters of a family (`T.X{o} is U`) holds at every
    // Origin (SPEC 8.5.3; PLAN G3417), and the view reads a family's class at one member of it, so it can miss what two others make one. Where the
    // list holds such a fact, a table over the list and `stated` says it instead at `static`, which stands for every Origin that no Type names, and at the
    // Origins of each Type of the table that is a part of the fact but for them, until none is new; it says nothing of the pattern itself. So the facts said
    // are as many as the Types that match, never a power of the Origins (PLAN G3490). A fact can write a Type that it matches again (`X{o, p} is X{p, o}`):
    // what is said is bounded by PremiseLimit, past which nothing is decided.
    private IdentityClasses? StatedClasses(BindingScope scope, HashSet<BoundType> stated)
    {
        if (this.ClassesOf(scope, out _) is not { Limited: false } classes || !this.identityBuilding.TryAdd(scope, this.openObligations.Count))
        {
            return null;
        }

        var (rows, start, seeds) = (this.identityRows, this.identityRows.Count, this.identitySeeds.Count);
        var (said, patterns) = (new HashSet<BoundConstraint>(ReferenceEqualityComparer.Instance), new List<(BoundConstraint Fact, List<BoundType> Parts)>());
        var every = new HashSet<BoundType>(ReferenceEqualityComparer.Instance);
        try
        {
            for (var current = scope; classes is { Final: true, Worst: IdentityClasses.One } && current is not null; current = current.Parent)
            {
                foreach (var fact in current.Constraints?.IdentityFacts ?? [])
                {
                    if (this.FamilyParts(fact) is not { Count: > 0 } parts)
                    {
                        rows.Add(new(fact, current.Constraints));
                    }
                    else if (this.AvailableConstraintFact(current.Constraints!, fact, out _))
                    {
                        Say(fact, parts);
                    }
                }
            }

            if (patterns.Count != 0)
            {
                this.AddViewSeeds(scope);
                this.identitySeeds.AddRange(stated);
            }

            for (var count = 0; count != said.Count && said.Count <= PremiseLimit && classes is { Final: true, Worst: IdentityClasses.One };)
            {
                count = said.Count;
                classes = this.ClassesOver(this.identityStated ??= new(this), scope, rows, start, seeds);
                classes.Every = every;
                var nodes = classes.ByHead();
                for (var p = 0; p < patterns.Count; p++)
                {
                    foreach (var part in patterns[p].Parts)
                    {
                        foreach (var type in nodes.GetValueOrDefault(classes.HeadKey(part)) ?? [])
                        {
                            if (said.Count <= PremiseLimit && classes.SameButForOwnOrigins(part, type))
                            {
                                At(patterns[p].Fact, OwnOrigins(part), OwnOrigins(type));
                            }
                        }
                    }
                }
            }

            // No instance meets premises known to differ, and an error of the premises that has its record needs no other (SPEC 23.1.2).
            return classes.Final && said.Count <= PremiseLimit && (classes.Worst is IdentityClasses.One or >= IdentityClasses.Structure || Recorded()) ? classes : null;
        }
        finally
        {
            rows.RemoveRange(start, rows.Count - start);
            this.identitySeeds.RemoveRange(seeds, this.identitySeeds.Count - seeds);
            this.identityBuilding.Remove(scope);
        }

        void Say(BoundConstraint fact, List<BoundType> parts)
        {
            if (!said.Add(fact))
            {
                return;
            }

            if (parts.Count == 0)
            {
                rows.Add(new(fact, null));
                return;
            }

            patterns.Add((fact, parts));
            var named = parts.SelectMany(OwnOrigins).SelectMany(static origin => origin.Kind == OriginKind.Intersection ? origin.Operands : [origin]).ToList();
            At(fact, named, named.ConvertAll(static _ => BoundOrigin.Static));
        }

        // Says `fact` with `origins` for the family's parameters among `named`, position by position; one that a second position gives too keeps its first.
        void At(BoundConstraint fact, List<BoundOrigin> named, List<BoundOrigin> origins)
        {
            var first = this.familyParameters.Count;
            for (var i = 0; i < named.Count; i++)
            {
                if (named[i].Kind == OriginKind.Parameter && this.NamesFamilyParameter(named[i]) && !this.NamesFamilyParameter(origins[i]))
                {
                    this.familyParameters.Add(named[i]);
                    this.familyOrigins.Add(origins[i]);
                }
            }

            var stated = this.familyParameters.Count == first ? fact : this.ConstraintAt(fact, this.familyParameters[first].Binder!, [], this.FamilyImages(first));
            this.LeaveFamily(first);
            if (ReferenceEquals(stated.RequiredType, fact.RequiredType) && origins.TrueForAll(static x => x.Kind == OriginKind.Static))
            {
                every.Add(stated.Subject!);
            }

            Say(stated, this.FamilyParts(stated));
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

    // The parts of an identity's two Types that name an Origin parameter of a family themselves, each once: none for a fact that holds as it stands.
    private List<BoundType> FamilyParts(BoundConstraint fact)
    {
        var (parts, met) = (new List<BoundType>(), new HashSet<BoundType>(ReferenceEqualityComparer.Instance));
        Walk(fact.Subject!);
        Walk(fact.RequiredType!);
        return parts;

        void Walk(BoundType type)
        {
            if (!type.CarriesOrigin || !met.Add(type))
            {
                return;
            }

            if (OwnOrigins(type).Exists(this.NamesFamilyParameter))
            {
                parts.Add(type);
            }

            for (var i = 0; i < type.Components.Count; i++)
            {
                Walk(type.Components[i]);
            }
        }
    }
}
