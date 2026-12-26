// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Compiler;

// Binding.TypeIdentity's classes of the Types that a declaration states (SPEC 8.2.3, 8.5.3; the entry file states the classes' contract).
public sealed partial class Binding
{
    private IdentityClasses? identityStated; // StatedClasses' table, reused

    internal sealed partial class IdentityClasses
    {
        internal IEnumerable<BoundType> Nodes => this.types;

        // The Origins for `parameters` at which `type` is `pattern`, each part up to its class, added to those of `at`; none for one that `pattern`
        // does not name. In a node `static` stands for every Origin (StatedClasses), so any other one takes its place. A fixed Origin is not
        // compared: what the reader says at an answer holds at every Origin, so one too many says nothing false.
        internal IEnumerable<BoundOrigin?[]> Matches(BoundType pattern, BoundType type, BoundOrigin[] parameters, BoundOrigin?[] at)
        {
            if (ReferenceEquals(pattern, type))
            {
                return [at];
            }

            at = (BoundOrigin?[])at.Clone();
            var matches = SameHead(binding.types, pattern, type) && Takes(pattern.Origin, type.Origin);
            for (var i = 0; matches && i < pattern.OriginArguments.Count; i++)
            {
                matches = Takes(pattern.OriginArguments[i], type.OriginArguments[i]);
            }

            IEnumerable<BoundOrigin?[]> answers = matches ? [at] : [];
            for (var i = 0; matches && i < pattern.Components.Count; i++)
            {
                var (part, members) = (pattern.Components[i], new List<BoundType> { type.Components[i] });
                this.Members(members[0], members);
                answers = answers.SelectMany(held => members.SelectMany(member => this.Matches(part, member, parameters, held)));
            }

            return answers;

            bool Takes(BoundOrigin? named, BoundOrigin? origin)
            {
                if (named is null || origin is null || Array.IndexOf(parameters, named) is not (>= 0 and var i) || ReferenceEquals(at[i], origin))
                {
                    return true;
                }

                var held = at[i];
                at[i] = held is null or { Kind: OriginKind.Static } ? origin : held;
                return ReferenceEquals(at[i], origin) || origin.Kind == OriginKind.Static;
            }
        }
    }

    // SPEC 8.2.3, 8.3.2, 15.6.4 ("in one step or several"; PLAN G3285, G3397): the classes that the premises of `scope` give the Types
    // `stated` (each with its parts), Origins kept. Null where they are not decided, for a reader that then may not decide: a table that is not
    // final or is being built, or a supply past SupplyLimit. Its one reader is CalleeFormsOf.
    // They are the view's own (ClassesOf), but where it states a fact of a family's pattern (`T.X(o).Item is U`), which holds at every
    // application (SPEC 8.5.3; PLAN G3417): the view's table reads a family's class at one member of it, so it misses what two others make one.
    // A table of its own then states each such fact at `static`, and wherever a Type of the table is a part of the fact that names a parameter
    // (IdentityClasses.Matches), until none is new; a parameter that the part does not name is `static` there, which stands for every Origin,
    // since what holds through one that no Type names holds through it. So the facts are as many as the Types that match, never a power of the
    // Origins (PLAN G3490). Nothing is said of the pattern itself.
    private IdentityClasses? StatedClasses(BindingScope scope, HashSet<BoundType> stated)
    {
        if (this.ClassesOf(scope, out var read) is not { Limited: false } view || read != Completion.Complete)
        {
            return null;
        }

        var said = new HashSet<BoundConstraint>(ReferenceEqualityComparer.Instance);
        var patterns = new List<(BoundConstraint Fact, BoundOrigin[] Parameters, BoundType Named)>();
        var (walk, met) = (new List<BoundType>(), new HashSet<BoundType>(ReferenceEqualityComparer.Instance));
        for (var current = scope; current is not null; current = current.Parent)
        {
            for (var i = 0; current.Constraints is { } environment && i < environment.IdentityFacts.Count; i++)
            {
                var fact = environment.IdentityFacts[i];
                if (!this.AvailableConstraintFact(environment, fact, out _))
                {
                    continue;
                }

                if (!IsFamilyPattern(fact.Subject))
                {
                    said.Add(fact);
                    continue;
                }

                var parameters = Parameters(fact.Subject!);
                Begin([fact.Subject!, fact.RequiredType!]);
                var origins = Array.ConvertAll(parameters, static _ => BoundOrigin.Static);
                patterns.AddRange(walk.Where(type => !ReferenceEquals(this.SubstituteStoredOrigins(type, fact.Subject!.Symbol!.Declaration, [], new([], null, null, parameters, origins)), type)).Select(type => (fact, parameters, type)));
            }
        }

        if (patterns.Count == 0)
        {
            return view;
        }

        patterns.ForEach(pattern => Say(pattern.Fact, pattern.Parameters, new BoundOrigin?[pattern.Parameters.Length]));
        var (named, classes) = (patterns.ToLookup(static pattern => pattern.Named.Symbol), this.identityStated ??= new(this));
        for (var count = -1; count != said.Count;)
        {
            count = said.Count;
            classes.Open(scope);
            foreach (var fact in said)
            {
                classes.Premise(fact.Subject!, fact.RequiredType!, Completion.Complete);
            }

            foreach (var type in stated)
            {
                classes.Seed(type);
            }

            this.CloseTable(classes, this.identitySeeds.Count);
            Begin(classes.Nodes);
            for (var i = 0; i < walk.Count; i++)
            {
                foreach (var pattern in named[walk[i].Symbol])
                {
                    if (classes.Matches(pattern.Named, walk[i], pattern.Parameters, new BoundOrigin?[pattern.Parameters.Length]).FirstOrDefault() is { } at)
                    {
                        Say(pattern.Fact, pattern.Parameters, at); // Its Types join the walk: a chain of facts is said in one round.
                    }
                }
            }

            if (!classes.Final || said.Count > SupplyLimit)
            {
                return null;
            }
        }

        return classes;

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

        void Begin(IEnumerable<BoundType> types)
        {
            walk.Clear();
            met.Clear();
            foreach (var type in types)
            {
                Reach(type);
            }
        }

        void Reach(BoundType type)
        {
            if (type.HasAbstractPart && met.Add(type))
            {
                walk.Add(type);
                for (var i = 0; i < type.Components.Count; i++)
                {
                    Reach(type.Components[i]);
                }
            }
        }

        void Say(BoundConstraint fact, BoundOrigin[] parameters, BoundOrigin?[] at)
        {
            var origins = Array.ConvertAll(at, static origin => origin ?? BoundOrigin.Static);
            if (!Array.Exists(origins, this.NamesFamilyParameter) && this.ConstraintAt(fact, fact.Subject!.Symbol!.Declaration, [], new([], null, null, parameters, origins)) is var stated && said.Add(stated))
            {
                Reach(stated.Subject!);
                Reach(stated.RequiredType!);
            }
        }
    }
}
