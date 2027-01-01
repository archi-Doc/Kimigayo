// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Numerics;
using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

/// <summary>What the graph of a contract is worth to its reader.</summary>
internal enum FlowState : byte
{
    /// <summary>It has every edge.</summary>
    Whole,

    /// <summary>A walk of it stopped at the depth limit: its edges are a lower bound, and its reader reports the limit; but whether a Closure's
    /// result depends on its receiver asks for the receiver's own Origin alone and no state (Binding.ReceiverIndependence).</summary>
    Deep,

    /// <summary>It has no edge that a reader may rest on: its reader reports the form as unsupported.</summary>
    Limited,
}

/// <summary>A relation of a call that lasts (SPEC 15.6): a Loan that comes to the left place later comes to the right one too.</summary>
/// <param name="LeftInput">The left place's input, or <see cref="ContractFlow.Result"/>.</param>
/// <param name="LeftPosition">The left place's position in that input.</param>
/// <param name="RightInput">The right place's input, or <see cref="ContractFlow.Result"/>.</param>
/// <param name="RightPosition">The right place's position in that input.</param>
internal readonly record struct FlowTie(short LeftInput, short LeftPosition, short RightInput, short RightPosition);

/// <summary>Two Origins at one place of two Types side by side (<see cref="Binding.Pair"/>).</summary>
/// <param name="Left">The one's Origin.</param>
/// <param name="Right">The other's.</param>
/// <param name="Variance">The place's variance: what stands at Left may come to Right where it is covariant, the reverse where it is
/// contravariant, both where it is invariant or written through.</param>
internal readonly record struct FlowPair(BoundOrigin Left, BoundOrigin Right, OriginVariance Variance);

/// <summary>A place where a contract meets the one of a callable that it hands its body.</summary>
/// <param name="Node">The node of the contract; -1 for an Origin that the callable chooses per call and no premise of its signature leads to: the body may choose it as each node to
/// which what leads there by the callable's contract leads by this one (ContractRow.AddUnseen).</param>
/// <param name="Own">The node of the callable's contract.</param>
/// <param name="Given">Whether a Loan at the node may be given to the callable there.</param>
/// <param name="Taken">Whether a Loan in the callable's contract may come to the node there.</param>
/// <param name="Through">The callable's node of an Origin that it chooses per call, by which alone they meet: a clause of the callable, and no input or result,
/// names <paramref name="Own"/>, so it counts where the callable's contract leads from the one to the other; -1 for a place of its signature.</param>
internal readonly record struct HandedPlace(short Node, short Own, bool Given, bool Taken, short Through = -1);

/// <summary>A callable that a contract hands its body, one more call whose own contract is known (SPEC 15.6.4).</summary>
/// <param name="Contract">What the declarations say of the callable's contract.</param>
/// <param name="Places">Where the two meet.</param>
/// <param name="Failed">The pairs of the callable's nodes whose relation fails at the call and passes no Loan there (SPEC 15.6.5); a relation that
/// the callable's contract has through a third node is not among them.</param>
/// <param name="By">The Type parameter whose value is called (<see cref="ContractFlow.ParameterOf"/>); 0 for any other callable.</param>
internal readonly record struct HandedCall(ContractFlow Contract, HandedPlace[] Places, (short From, short To)[] Failed, ulong By = 0);

/// <summary>A meet at which a declared Type of a contract stores a part (SPEC 15.6): no position of the whole shows it, so a Loan that enters there enters
/// each slot of the Type that the part stands at.</summary>
/// <param name="Node">The meet's node.</param>
/// <param name="Slots">The slots' nodes, two or more.</param>
internal readonly record struct StoredMeet(short Node, short[] Slots);

/// <summary>A nested callable that a body has (<see cref="ContractFlow.Named"/>).</summary>
/// <param name="Definition">The nested function, or the Closure's definition.</param>
/// <param name="Type">A Type of the Closure, as the body has it; null for a nested function.</param>
/// <param name="Environment">What that Type stands for in the Closure's body (<see cref="TyCtxt.ClosureEnvironment"/>); null for a nested function, or past a limit.</param>
internal readonly record struct NestedCallable(BindingSymbol Definition, BoundType? Type, BoundType? Environment);

/// <summary>What a contract shows of a callable (SPEC 15.6.4).</summary>
/// <param name="Nodes">The contract's nodes that its signature names.</param>
/// <param name="Takers">Where it may leave a Loan: what comes to the meet of the first nodes comes to the others; with none of the first, all of it does.</param>
/// <param name="Chosen">The Origins that its signature chooses per call and at which it may leave one.</param>
/// <param name="By">The Type parameter that it is a value of (<see cref="ContractFlow.ParameterOf"/>); 0 for any other.</param>
internal readonly record struct CallableFlow(short[] Nodes, List<(short[] Above, short[] Into)> Takers, List<BoundOrigin> Chosen, ulong By = 0);

// Owns stage 1 of a call's graph (ContractFlow; SPEC 15.6.4; PLAN G3008): which Origins of a contract outlive which by its declarations alone.
// Input: a contract instantiated by a numbered Subst (TyCtxt.Premises): its inputs and its result in one view, with the callee whose
// declarations state it (null: a Function value, whose signature is all of it), the Type instance that holds the callee, and the callables
// that it hands its body, itself among them where its call does not see what runs.
// Output: the graph; the callables whose own contract is known, as they are (TyCtxt.Handed reads them), and the nodes of each other one, a
// group; the meets at which its Types store a part, whose edges back are stage 2's (MirContracts.Enter). It asks no body and no MIR, so Binding
// may read it before one is built.
// Invariants: a node is an Origin at a position; the premises are the ones the callee's body may assume (of a nested body, those of its own
// signature and environment alone, SPEC 15.6.4, and so of a value whose body no one sees), formed by the members that call retention forms them by, in their order (Binding.Retains);
// each region that numbering leaves among the nodes is read at its value or its sources (AddRegionMeet). An Origin that only a handed callable
// names has a node besides: two of them may relate the contract's through it. So has each name that one whose contract is known has of the
// bodies around it, a node of that callable alone (NamesAround): the body that owns the names decides by it what the callable relates there. So has a
// hidden part that names an Origin which the callable chooses, at some choice of it (ChoiceOf): what the part outlives there is told by its node alone.
// A requirement's clauses are a part of its contract: the Origins that they name are nodes of it, and of one that is handed it (HandedPlace.Through). They meet
// the body that no one sees as far as the graph itself leads (ClausePlaces): no second list says which of them count.
// An edge holds in some Semantics case of the view. `static` is a node like any other (SPEC 15.6): a premise may place an Origin of the caller there.
// Must not: decide a verdict, read what a callable that is handed over may do (the graph of a call, stage 2, composes those), or relate the
// nodes of a callable that the call does not see: its signature's edges are here, what its body may do besides is the reader's.
public sealed partial class Binding
{
    private readonly List<PositionPair> placePairs = []; // PairPlaces' pairs.
    private readonly List<(BoundOrigin From, BoundOrigin To)> retentionAssumed = []; // What the evidence for the Constraints of a graph's contract leaves to the asking body (AssumedRows).
    private readonly HashSet<(int Left, int Right, OriginVariance Variance)> metCallables = []; // The parts that Pair has walked to Function parts, by Id.

    // Whether a member's own clauses name Types, by which its contract may relate an Origin that it chooses per call to one that no input and no result names.
    internal static bool StatesClauses(Subst? member) => member?.Target.Declaration is FunctionKoto { TypeConstraints.Count: > 0 };

    // Whether the Type at `at` of a list of clauses, two Types each, is the subject of a Contract reference.
    internal static bool IsSubject(IReadOnlyList<BoundType> clauses, int at) => at % 2 == 0 && at + 1 < clauses.Count && clauses[at + 1].Symbol?.Contract is not null;

    internal ContractFlow FormContract(
        FunctionKoto? callee, ReadOnlySpan<BoundType> inputs, BoundType result, Subst? types, BoundType? held, ReadOnlySpan<HandedCallable> handed, RetentionView view, ReadOnlySpan<BoundType> written, Subst? asker = null)
    {
        var atoms = new HashSet<BoundOrigin>(ReferenceEqualityComparer.Instance); // Each abstract Type's own that stands for a content that another one is the node of.
        var (index, origins, nodes, starts) = (new Dictionary<BoundOrigin, short>(ReferenceEqualityComparer.Instance), new List<BoundOrigin>(), new List<short>(), new int[inputs.Length + 2]);
        var (exclusive, exits, symbol) = (new List<(short Input, short Position, bool Many)>(), new List<bool>(), callee is null ? null : HirTables.Symbol(callee));
        var (meets, unread, unstated) = (new List<StoredMeet>(), false, false);
        var copies = this.CopiesIn(view);
        for (var i = 0; i <= inputs.Length; i++)
        {
            var type = i < inputs.Length ? inputs[i] : result;
            unread |= this.PositionsOf(type).IsShort; // SPEC 15.6: no position shows what a declaration in it keeps.
            foreach (ref readonly var place in this.Positions(type))
            {
                if (place.Exclusive)
                {
                    exclusive.Add(((short)(i < inputs.Length ? i : ContractFlow.Result), (short)(nodes.Count - starts[i]), place.Many));
                }

                exits.Add(i == inputs.Length || (place.Takes && !copies.Copied(place))); // SPEC 15.6: of a value that is Copy the callee has a copy.
                unread |= type.NamesAssociatedProjection && place.Hidden is { Kind: BoundTypeKind.AssociatedProjection, Components: [{ IsAbstract: false }, ..] }; // SPEC 8.2.3: a Type that its Self's conformance states, which no form gives here (KnownForm).
                nodes.Add(this.PlaceOrigin(place) is { } origin ? Node(origin, adds: true) : (short)-1);
            }

            starts[i + 1] = nodes.Count;
            if (exits.IndexOf(true, starts[i]) >= 0)
            {
                this.AddStoredMeets(type, origin => Node(origin, adds: true), meets);
            }
        }

        // SPEC 15.3.4, 15.6.4: an Origin that a clause of a requirement names is one of its contract, as those of its inputs and its result are.
        // What it hands on is a group in it, with the Origins to which the clauses of that lead (LinkedOrigins): no contract is asked for one that its own clauses
        // hand, which may be larger each time. The requirement itself meets its clauses by this graph (ClausePlaces); where what they hand is not known, it has no
        // Member and is a group with every Origin that they name. Any other contract asks the requirement's graph, so each such Origin is a node there.
        // So is each name that a nested callable has of the bodies around it (NamesAround), in a clause of its own alone too.
        var own = callee is { IsRequirement: true };
        var clauses = own ? Stated(this.ClauseTypes(types, view)) : [];
        var named = own ? this.ClauseOrigins(clauses) : [.. this.NamesAround(symbol)];
        named.ForEach(x => Node(x, adds: true));
        var shown = origins.Count; // A clause is a part of the contract, so what it names is one of these.
        var callables = Array.ConvertAll(handed.ToArray(), callable => this.CallableNodes(callable, Node, shown, meets, ClausesOf(callable), copies, view));
        var groups = this.AbstractNames(callee, types, written, view).ConvertAll(x => x.Select(y => Node(y, adds: true)).Distinct().ToArray());
        var related = origins.Count; // By these declarations: what those around a handed callable state of its names is no part of the contract (SPEC 15.6.4), so its own alone relates them.
        var names = Array.ConvertAll(handed.ToArray(), callable => Array.ConvertAll(this.NamesAround(callable.Row == HandedRow.Visible ? CallableCore(callable.Instance)!.Symbol : null), Name));
        var given = Array.ConvertAll(handed.ToArray(), callable => Array.ConvertAll(callable.Row == HandedRow.Visible ? this.NamesGiven(CallableCore(callable.Instance)!, view) : [], Name));
        if (unstated || origins.Count > TyCtxt.FlowBound)
        {
            return ContractFlow.PastNodes;
        }

        var flow = new ContractFlow([.. inputs, result], [.. origins], index, [.. nodes], [.. exits], starts, [.. exclusive]) { Callee = symbol, Instance = types, Shown = shown, Meets = [.. meets], Clauses = [.. clauses] };
        if (handed is [.., { Member: not null } itself] && Itself(itself))
        {
            flow.Itself = callables[^1];
        }

        if (origins.Count < 2)
        {
            return flow; // One node relates to itself alone: no premise and no callable is asked.
        }

        var known = new List<(HandedCallable Callable, CallableFlow Places)>();
        var unseen = new List<(HandedCallable Callable, CallableFlow Places)>();
        for (var i = 0; i < callables.Length; i++)
        {
            var asked = StatesClauses(handed[i].Member) || (callables[i].Chosen.Count > 0 && this.types.HandsFunctions(handed[i].Member)); // Its own contract tells what it leaves at what it chooses.
            if (callables[i].Nodes.Length >= 2 && handed[i].Row == HandedRow.Erased && (own || !asked || Callee(handed[i])))
            {
                callables[i].Takers.ForEach(taker => flow.AddUnseen(callables[i], taker.Above, taker.Into));
                unseen.Add((handed[i], callables[i]));
            }
            else if (callables[i].Nodes.Length >= 2)
            {
                known.Add((handed[i] with { Names = names[i], Given = given[i] }, callables[i]));
            }
        }

        groups.ForEach(flow.AddUnseen);
        flow.Unread = known.Count == 0 && !unseen.Exists(x => x.Places.Chosen.Count > 0) ? null : ([.. known], [.. unseen], view);
        var use = callee is null ? view.Premises!.Owner : OriginBinder(callee);
        OriginPremiseEnvironment? environment = null;
        try
        {
            this.retentionPast.AddRange(this.types.HandedSubjects);
            this.retentionViews = (callee is null ? default : new(this.ConstraintScope(callee), KeptCases(callee, types, view.Cases), ShownTypes.Kept), view);
            this.ResetRetention(callee, view.Premises);
            environment = this.RentRetention(use);
            if (callee is not null)
            {
                this.CollectOriginResolvers(environment);
            }

            var at = new List<(int Premise, short Node)>();
            for (var i = 0; i < related; i++)
            {
                at.Add((this.PremiseNode(environment, origins[i]), (short)i));
            }

            at.AddRange(atoms.Select(x => (this.PremiseNode(environment, x), (short)flow.Node(x))));

            environment.Nested = symbol is null ? types is null : this.types.IsNested(symbol);
            this.AddStoredForms(environment, inputs, result);

            // SPEC 15.3.4, 15.6.1: a nested signature's result is judged where it occurs and is no premise: it holds by the inputs', or passes nothing.
            this.OwnPremises(environment, callee, inputs, callee is null ? null : result, types?.Declaring);
            this.AddClausePremises(environment, callee is null ? types?.Target.Declaration : use, types); // A signature's too, asked as a requirement's (TyCtxt.ChosenAt).
            this.AddInstancePremises(environment, callee, types);
            if (callee is { IsRequirement: true } && types is { Self.HasAbstractPart: false, Declaring: not null })
            {
                this.AddEvidence(environment, types, OriginPremiseRule.Evidence);
            }

            if (callee is not null)
            {
                this.ExtractHeldPremises(environment, use.Parent, held);
            }

            foreach (var (from, to) in this.retentionAssumed)
            {
                if (flow.Node(from) is >= 0 and var longer && flow.Node(to) is >= 0 and var shorter && longer != shorter)
                {
                    flow.AddUnseen([(short)longer, (short)shorter], [(short)shorter], [(short)shorter]);
                }
            }

            this.AddFormPremises(environment);
            this.AddProjectionPremises(environment); // A signature's too, which no declaration's walk ends with it.
            var seen = symbol is not null && this.types.Sees(symbol, types);
            for (var edge = 0; edge < environment.Closure.EdgeCount; edge++)
            {
                // SPEC 15.2.3 (rule R, T1): what a projection that is placed at `static` stores is no Borrow at any Origin it names, so none of
                // them is placed there with it. One that has a form stores what the form does (AddFormPremises), so its reference adds nothing,
                // but where no one sees the body that runs: that may choose a Type for it with an Origin of its own, which this law alone relates to those
                // of the reference. A conformance fixes the reference; the projection's own Origin arguments it binds for every choice, so a callable may choose
                // them at each call (`t: uniq/Self.View{o}, v: ref{origin o}/i32`), and what comes at one of them may stand in the form.
                var (longer, shorter, _, _) = environment.Closure.Edge(edge);
                if (environment.Closure.Origin(shorter) is { Kind: OriginKind.Static })
                {
                    continue;
                }

                if (seen && environment.Closure.Origin(longer)?.Projection is { } atom && this.FormIn(atom, this.retentionViews.Instantiated) is not null)
                {
                    this.AddOwnedOrigins(environment, edge);
                }
                else
                {
                    this.AddOwnedPart(environment, edge);
                }
            }

            for (var node = 0; node < environment.Closure.NodeCount; node++)
            {
                this.AddRegionMeet(environment, environment.Closure.Origin(node));
            }

            // SPEC 15.6.4: a call that may leave no Loan anywhere rests on no part past the bound and on no form left undecided. What a known Self's
            // projection holds may be such a place itself, and no exit shows it (unread).
            var keeps = exits.Contains(true);
            var deep = keeps && (this.AnyCarries(this.retentionPast) || this.retentionLimit);
            flow.State = unread || (keeps && this.retentionUnsupported) ? FlowState.Limited : deep ? FlowState.Deep : FlowState.Whole;
            // SPEC 15.6.4: a clause passes a Loan as far as what it gives relates its Types; what its evidence owes beyond that is no such relation.
            flow.Links = clauses.Count > 0 ? new ulong[flow.Rows.Length] : null;
            var declared = flow.Itself is null ? null : handed[^1].Ways;
            var requirement = declared is null ? default : handed[^1];
            var called = Array.ConvertAll(flow.Origins.ToArray(), x => declared is not null && this.GivesFor(requirement, x) && !declared.Names(x));
            this.Relate(environment.Closure, at, flow, called);
            if (Array.IndexOf(called, true) >= 0)
            {
                this.Close(environment.Closure, at, default, flow.Prove);
            }

            if (flow.Links is not null)
            {
                this.Close(environment.Closure, at, OriginPremiseRules.Of(OriginPremiseRule.Evidence), flow.Link);
            }

            for (var node = 0; node < flow.Origins.Length; node++)
            {
                // SPEC 8.1.1, 15.6.4: a direct target is a part of its Type. Of an abstract one that no premise here gives a form, nothing shows which: a Loan at either may stand at the other.
                if (flow.Origins[node].OwnedType is { Kind: BoundTypeKind.TargetProjection, Stands: { } whole } && flow.Node(this.OwnedOrigin(whole)!) is >= 0 and var holder)
                {
                    flow.Relate(node, holder);
                    flow.Relate(holder, node);
                    flow.Close();
                }
            }

            flow.ClausePlaces = flow.Itself is not null && (handed.Length > 1 || clauses.Count > 0 || declared is not null) ? this.ClausePlaces(handed, callables, inputs, result, flow) : []; // What premises alone lead there ChosenAt has.
            if (this.AddHeldParts(environment, flow, asker))
            {
                flow.EndTold();
                this.Relate(environment.Closure, at, flow, called);
                flow.Close();
            }

            return flow;
        }
        finally
        {
            this.EndRetention(environment);
        }

        // The callee itself among what its contract hands its body, the last one, where the call does not see what runs (TyCtxt.HandedBy, Unseen): at the contract's own instance, which
        // has no other contract to ask. What a clause or a declared Type states has no Declared either (AddStated), but is another callable or stands at another instance.
        bool Callee(HandedCallable callable) => callable is { Declared: null, Instance: null } && (callable.Member is null || ReferenceEquals(callable.Member, this.types.Open(types)));

        // A requirement whose Self is abstract among what it hands its body.
        bool Itself(HandedCallable callable) => own && types is not { Self.HasAbstractPart: false } && Callee(callable);

        List<BoundOrigin> ClausesOf(HandedCallable callable) => Itself(callable) ? callable.Member is null ? named : []
            : own ? Stated(this.LinkedOrigins(callable, view)) : this.ClauseOrigins(Stated(this.ClauseTypes(callable.Member, view)));

        List<T> Stated<T>(List<T>? named)
        {
            unstated |= named is null;
            return named ?? [];
        }

        // A node of the one callable: what comes to a name in its hands comes to no other's, and stands at no value of the contract.
        (BoundOrigin Name, short Node) Name(BoundOrigin origin)
        {
            origins.Add(origin);
            return (origin, (short)(origins.Count - 1));
        }

        short Node(BoundOrigin origin, bool adds)
        {
            _ = !ReferenceEquals(origin, origin.Content) && atoms.Add(origin);
            origin = origin.Content;
            if (!index.TryGetValue(origin, out var node))
            {
                if (!adds)
                {
                    return -1;
                }

                index.Add(origin, node = (short)Math.Min(origins.Count, short.MaxValue));
                origins.Add(origin);
            }

            return node;
        }
    }

    // The Types that a member's own clauses name, as `member` instantiates them, in `view` and in the clauses' order: the subject and the required Type, the
    // Contract reference or the Callable bound's signature of each that requires a Type; null where one does not substitute: the contract is then a located limit
    // (ContractFlow.PastNodes). A clause whose subject did not bind has its record and states nothing.
    internal List<BoundType>? ClauseTypes(Subst? member, RetentionView view)
    {
        var types = new List<BoundType>();
        foreach (var (_, subject, required) in this.StatedClauses(member?.Target))
        {
            if (this.Instantiated(subject, member) is not { } given || this.Instantiated(required, member) is not { } asked)
            {
                return null;
            }

            types.AddRange([this.InView(given, view), this.InView(asked, view)]);
        }

        return types;
    }

    // SPEC 15.6.4: the Types that a callable which a contract hands its body names in its signature or in its clauses, in the terms of the scope that hands it. An identity that names no Type
    // parameter of the callable's own is one of the premises there: it names nothing besides.
    internal IEnumerable<BoundType> NamedTypes(HandedCallable callable)
    {
        var clauses = this.StatedClauses(callable.Member?.Target).ConvertAll(x => (x.Kind, Types: (BoundType?[])[this.types.Apply(x.Subject, callable.Member!).Type, this.types.Apply(x.Required, callable.Member!).Type]));
        return clauses.Where(x => x.Kind != ConstraintKind.TypeIdentity || Array.Exists(x.Types, Own)).SelectMany(static x => x.Types).OfType<BoundType>().Prepend(callable.Signature);

        bool Own(BoundType? type) => type is not null && this.IdentityOrigins(type).Exists(x => this.OwnParameters(callable.Member, x) is not null);
    }

    // SPEC 8.2.3, 8.3.2: the Types that the clauses of `scope` and of the scopes around it name, as each contract states them: every subject, each Type that a
    // clause requires. A Type that an identity alone bounds is one of them (`Z.(C).A.(D).B is T`: T has what D gives B), where the walk of the bounds begins
    // (HandedSignatures).
    internal BoundType[] NamedTypes(BindingScope scope)
    {
        var named = new List<BoundType>();
        for (var current = scope; current is not null; current = current.Parent)
        {
            foreach (var fact in current.Constraints?.DirectFacts ?? [])
            {
                named.AddRange(((BoundType?[])[fact.Subject, RequiredBy(fact)]).OfType<BoundType>().Select(current.Constraints!.Stated));
            }
        }

        return [.. named];
    }

    // The one walk of two Types side by side (SPEC 15.6.4): the Origins at each same place, a hidden part's owned atom among them, and those of
    // the signatures of the Function parts at a same place, which no position shows. Two parts of unequal shape, one of which a premise gives a
    // form that the other does not have, meet everywhere, and nothing beside them does.
    internal void Pair(BoundType left, BoundType right, OriginVariance variance, List<FlowPair> pairs)
    {
        this.metCallables.Clear();
        this.PairPlaces(left, right, variance, pairs);
    }

    // SPEC 15.6: the meets of a Type (StoredMeet), and of what its parts and its Closures' captures store, each Type once at its shallowest depth (Enters). One
    // without two positions has none, nor has what it stores. A projection that a Type stores is no meet: the Type has positions of its own for it (DeclarationSchema.Kept). Past
    // HandedBound the graph is Deep by what the same Type hands (TyCtxt.HandedSubjects).
    internal void AddStoredMeets(BoundType whole, Func<BoundOrigin, short> node, List<StoredMeet> meets)
    {
        if (Few(whole))
        {
            return;
        }

        var walked = new Dictionary<BoundType, int>(ReferenceEqualityComparer.Instance);
        Walk(whole, 0);

        void Walk(BoundType type, int depth)
        {
            if (Few(type) || !Enters(ref CollectionsMarshal.GetValueRefOrAddDefault(walked, type, out var met), ref met, depth, TyCtxt.HandedBound))
            {
                return;
            }

            var below = type.Kind == BoundTypeKind.Closure ? 0 : depth + 1;
            for (var i = 0; i < type.Components.Count; i++)
            {
                Walk(type.Components[i], below);
            }

            var cases = AdtDef.CaseTypes(this.types, type);
            for (var i = 0; i < (cases?.Length ?? AdtDef.Count(type)); i++)
            {
                Part(type, cases is null ? OwnPart.Field : OwnPart.Case, i, below);
            }

            Part(type, OwnPart.Base, 1, below);
        }

        void Part(BoundType type, OwnPart own, int index, int depth)
        {
            if (this.OwnPartOf(type, own, index) is not { } part)
            {
                return;
            }

            for (var i = 0; i < this.Positions(part).Length; i++)
            {
                if (this.PlaceOrigin(this.Positions(part)[i]) is not { Operands.Count: > 1 } meet)
                {
                    continue;
                }

                var slots = new List<short>();
                foreach (var slot in this.StoredPositions(type, own, index, part, []).Of(i))
                {
                    if (slot >= 0 && this.PlaceOrigin(this.Positions(type)[slot]) is { Kind: not OriginKind.Static } origin && node(origin) is >= 0 and var filled && !slots.Contains(filled))
                    {
                        slots.Add(filled);
                    }
                }

                if (slots.Count > 1 && node(meet) is >= 0 and var at && !slots.Contains(at))
                {
                    meets.Add(new(at, [.. slots]));
                }
            }

            Walk(part, depth);
        }

        bool Few(BoundType type) => this.Positions(type).Length < 2;
    }

    // The Origin at a position: the one that stands there, or the owned atom of the abstract part; null where the Type names none.
    internal BoundOrigin? PlaceOrigin(in OriginPlace place) => place.Origin ?? (place.Hidden is { } hidden ? this.OwnedOrigin(hidden) : null);

    // The Origin that a contract shows for one of the signature of a callable that it hands its body (SPEC 15.6.4): the same one, but for a hidden part
    // that names Origins which each call of the callable chooses, by `binder` or `inner`, the part at some choice (AtChoice).
    internal BoundOrigin ChoiceOf(BoundOrigin origin, Koto? binder, Koto? inner)
        => origin.OwnedType is { } hidden ? this.OwnedOrigin(this.AtChoice(hidden, this.SummaryOf(hidden).Nodes, binder, inner))! : origin;

    // Whether an Origin of a handed callable's signature or clauses stands there for its member's own Type parameters alone: a call gives it for one, and the declared signature names it
    // nowhere else (DeclaredWays.Fixed).
    internal bool Quantifies(in HandedCallable callable, BoundOrigin origin) => callable.Ways?.Fixed.ContainsKey(origin) != true && this.GivesFor(callable, origin);

    // SPEC 15.6.4: a requirement that its own contract hands, with what its declared signature relates between its names whatever the call gives (DeclaredWays): `x.put<X.(Hd).H>(..)` gives a
    // Type that `t: uniq/Self.(Hd).H` names too, and in the instance the two are one. An identity makes a projection and the Type that it states one name, in both ways, and moves nothing. The
    // unseen body was written for `Self` and the arguments of the reference, so what they hold comes to each projection of theirs, and to each Type parameter of the requirement's own that an
    // identity ties to them; of one that each call chooses it knows the callables alone that the clauses hand (`handed`), so that parameter and its projections meet by one call of such a
    // callable, from what it is given to what it gives. A Function part of an input passes Loans as the comparison of a value's own Type with the asked one does (SPEC 15.3.7), and a Type each
    // of its names on with the Origins that are written in it (SPEC 15.3.4). A callable in the result relates none here (SPEC 7.7.4). `named` shows a Type of the declaration in the names,
    // `view` what the call gives. Nothing of the requirement is the call's where a Type of the signature or of a clause is past a limit or does not substitute: it has no Member then.
    internal HandedCallable WithWays(HandedCallable itself, HandedCallable declared, HandedCallable[]? handed, RetentionView named, RetentionView view)
    {
        var (ways, member, formed, one) = (new DeclaredWays(), itself.Member!, handed is not null, new HashSet<BoundType>(ReferenceEqualityComparer.Instance));
        var known = new HashSet<BoundOrigin>(ReferenceEqualityComparer.Instance); // The names that stand in what the body was written for, own Type parameters by an identity among them.
        var projections = new List<(BoundOrigin[] Subject, BoundOrigin[] Arguments, BoundOrigin[] Names)>();
        var forms = new Dictionary<BoundType, BoundType>(ReferenceEqualityComparer.Instance);
        var parameters = this.types.AsDeclared(member.Target, null, null); // The parameters alone: no Self and no Contract argument that a caller wrote by them.
        var copies = this.CopiesIn(view);
        var functions = this.types.HandedCallables(declared.Signature, out var past);
        if (!past.IsEmpty || !formed || this.ClauseTypes(declared.Member, view) is not { } clauses)
        {
            return itself with { Member = null };
        }

        foreach (var type in member.Types)
        {
            ways.Given.UnionWith(this.PlaceOrigins(type is null ? null : this.InView(type, view)));
        }

        itself = itself with { Ways = ways };
        Whole(member.Declaring);
        ways.Stated.UnionWith(this.ClauseOrigins(clauses).Where(x => !Own(x)));
        List<(BoundType Type, BoundType Form)> said = named.Callee is { } callee ? [.. callee.Supplied, .. callee.Identities] : [];
        foreach (var (type, form) in said)
        {
            if (this.Instantiated(type, declared.Member) is { } side && this.Instantiated(form, declared.Member) is { } other)
            {
                forms[side] = other; // The form in the declaration's scope is the last (CalleeFormsOf).
            }
        }

        foreach (var (side, other) in forms)
        {
            One(side);
            One(other);
            if (!side.IsAbstractType)
            {
                Same(this.InView(side, view), this.InView(other, named));
            }
        }

        for (var f = 0; f < functions.Length; f++)
        {
            var inputs = TyCtxt.Inputs(functions[f]);
            for (var i = 0; i <= inputs.Length; i++)
            {
                Name(i < inputs.Length ? inputs[i] : functions[f].Components[1], f == 0, i == inputs.Length);
            }
        }

        foreach (var callable in handed!)
        {
            Function(callable.Signature, callable);
        }

        // SPEC 8.2.3, 15.6.4 ("in one step or several"): the body knows each projection of a subject that it knows.
        while (projections.FindIndex(x => Array.TrueForAll(x.Subject, y => !Own(y) || known.Contains(y))) is >= 0 and var next)
        {
            var (subject, arguments, names) = projections[next];
            ways.Relate([.. subject, .. arguments], names);
            ways.Relate(names, arguments);
            known.UnionWith(names);
            projections.RemoveAt(next);
        }

        // What the call gives for a part that the body knows, as the caller's premises show it, is no choice of the call, wherever the part stands: an argument of the reference, a part of one, or
        // an own parameter that an identity makes one.
        foreach (var part in one)
        {
            var (origin, form) = (this.OwnedOrigin(part)!, Formed(part));
            if (known.IsSupersetOf(this.IdentityOrigins(form).Select(Key)) && (Own(origin) ? Given(part) : this.InView(part, view)) is { } shown)
            {
                List<BoundOrigin> given = this.IdentityOrigins(shown);
                ways.Relate([Key(origin), .. given], [Key(origin), .. given]);
                Same(shown, form);
                ways.Stated.UnionWith(given);
            }
        }

        return formed ? itself : itself with { Member = null, Ways = null };

        bool Own(BoundOrigin origin) => this.OwnParameters(parameters, origin) is not null;

        // The name of an Origin: a projection of a parameter has one whatever Origins it names, for a call may choose them.
        BoundOrigin Key(BoundOrigin origin) => origin.Projection is { } projection && Own(origin) ? this.OwnedOrigin(this.types.Erase(projection)) ?? origin : origin;

        // An abstract part of the declaration, in which each parameter of its own stands for itself, as its identity states it, not as a known subject shows it.
        BoundType Formed(BoundType type)
        {
            var form = this.Instantiated(type, declared.Member);
            formed &= form is not null;
            return this.InView(form is null ? type : forms.GetValueOrDefault(form, form), named);
        }

        // Two Types that are one: what stands at each same place has one name.
        void Same(BoundType left, BoundType right)
        {
            var pairs = new List<FlowPair>();
            this.Pair(this.Apart(left), this.Apart(right), OriginVariance.Invariant, pairs);
            foreach (var pair in pairs)
            {
                ways.Relate([Key(pair.Left)], [Key(pair.Right)]);
                ways.Relate([Key(pair.Right)], [Key(pair.Left)]);
            }
        }

        // The outermost Function parts of a Type of the declaration, those of the forms of its parts among them.
        List<BoundType> Functions(BoundType type)
        {
            var functions = this.types.OuterFunctions(type);
            foreach (var place in this.Positions(type).ToArray())
            {
                functions.AddRange(place.Hidden is { } hidden ? this.types.OuterFunctions(Formed(hidden)) : []);
            }

            return functions;
        }

        // SPEC 8.2.3: an identity makes each abstract Type that a clause or the signature of a callable names one with its form. SPEC 15.6.4: the body was written for `Self` and the arguments
        // of the reference, so it knows each projection of those: a Loan comes there from the subject without a callable.
        void One(BoundType type)
        {
            foreach (var origin in this.Instantiated(type, declared.Member) is { } raw ? this.IdentityOrigins(raw) : [])
            {
                if (origin.OwnedType is not { } part || !one.Add(part))
                {
                    continue;
                }

                var (form, name) = (Formed(part), Key(origin));
                var names = this.IdentityOrigins(form).ConvertAll(Key);
                known.UnionWith(Own(origin) ? [] : names);
                if (form.IsAbstractType && !names.Contains(name))
                {
                    ways.Relate([.. names], [name]);
                    ways.Relate([name], [.. names]);
                    ways.Aliases.Add(name);
                }
                else if (origin.Projection is not null)
                {
                    ways.Relate([.. names], [.. names]); // SPEC 15.6.4: two parts of a Type that is an unresolved projection are related over it.
                }

                if (origin.Projection is { Components: [var subject, ..] } projection)
                {
                    One(subject);
                    projections.Add((
                        [.. this.PlaceOrigins(Formed(subject)).Select(Key), .. this.OwnedOrigin(subject) is { } atom && !Own(atom) ? [atom] : (BoundOrigin[])[]],
                        [.. projection.OriginArguments.Select(x => this.InstanceOrigin(x, member))],
                        [name, .. names]));
                }

                One(form);
            }
        }

        // The names of a Type of the signature: which are fixed and take at their own place, what the call gives for a parameter, and, of an input of the requirement (`itself`), its Function parts.
        void Name(BoundType type, bool own, bool result)
        {
            var written = new List<BoundOrigin>();
            One(type);
            foreach (var (origin, place) in Places(type))
            {
                var hidden = place.Hidden;
                if (Given(hidden) is var given && formed)
                {
                    var keeps = own && Keeps(place, result) && (result || !copies.Copied(place with { Hidden = given }));
                    if (Own(origin))
                    {
                        var pairs = new List<FlowPair>(); // Of a part, what stands at each same place; of a pair layer's own Origin, which has no part, what the whole Type has there.
                        var form = hidden is not null ? Formed(hidden) : this.Instantiated(type, declared.Member) ?? type;
                        List<BoundOrigin> names = hidden is null ? [origin] : this.PlaceOrigins(form);
                        names.ForEach(x => ways.Bring(Key(x), keeps, []));
                        if (own && Given(hidden ?? type) is { } there)
                        {
                            this.Pair(there, form, OriginVariance.Covariant, pairs);
                        }

                        pairs.FindAll(x => names.Contains(x.Right)).ForEach(x => ways.Bring(Key(x.Right), keeps, [x.Left]));
                        continue;
                    }

                    var at = given is null ? [this.InstanceOrigin(origin, member)] : this.CallableOrigins(given);
                    at.ForEach(x => ways.Fixed[x] = keeps || ways.Fixed.GetValueOrDefault(x) || !this.GivesFor(itself, x));
                    Whole(given);
                    written.AddRange(given is null ? at : []);
                }
            }

            if (own && formed)
            {
                ways.Relate([.. Standing(type).ConvertAll(static x => x.Name)], [.. written]);
                (result ? [] : Functions(type)).ForEach(x => Function(x, null));
            }
        }

        // The callables that a Type which is no parameter's own may hold: what they do no signature here says.
        void Whole(BoundType? given)
        {
            if (given is not null && this.HandsFunction(given))
            {
                var names = this.CallableOrigins(given);
                ways.Relate([.. names], [.. names]);
            }
        }

        // One Function part with those inside it, or the signature of a callable that a clause hands (`handed`), a parameter of whose own passes on what it takes (Passed). A name takes nothing
        // at an input's place past a shared layer alone, on the whole way through what the call gives, unless it stands in the result or in the signature of a callable inside too: the callable
        // can give nothing there.
        void Function(BoundType function, HandedCallable? handed)
        {
            var (leaders, takers, late, seen, walked) = (new HashSet<BoundOrigin>(), new HashSet<BoundOrigin>(), new HashSet<BoundOrigin>(), new HashSet<BoundOrigin>(), new HashSet<(BoundType, bool, bool)>());
            this.types.HandedCallables(function, out var past);
            formed &= past.IsEmpty;
            Read(function, turned: false, inner: false);
            late.IntersectWith(seen);
            takers.UnionWith(late);
            if (handed is { } callable)
            {
                var steps = this.ClauseSteps(callable, named);
                formed &= steps is not null;
                leaders = Passed(leaders, callable, steps ?? []);
                takers = Passed(takers, callable, steps ?? []);
                ways.Stated.UnionWith(leaders.Union(takers).Where(x => !Own(x)));
            }

            ways.Relate([.. leaders], [.. takers]);

            // A place leads where it is contravariant or invariant, and takes where it is covariant or invariant; the inputs and the result of a callable that is an input change sides
            // (`turned`). One of an abstract Type is invariant unless the Type is proven Copy (CopyFacts.Exclusive). Past a shared layer alone nobody writes, so a result leads nothing back from storage there; the signature of a function there still does.
            void Read(BoundType part, bool turned, bool inner)
            {
                var inputs = TyCtxt.Inputs(part);
                for (var i = 0; i <= inputs.Length && formed && (i > 0 || walked.Add((part, turned, inner))); i++)
                {
                    var (type, result) = (i < inputs.Length ? inputs[i] : part.Components[1], i == inputs.Length);
                    One(type);
                    foreach (var (name, above, at) in Standing(type))
                    {
                        var shared = !inner && (above.PastShared || (above.ExclusiveLayers == 0 && at.PastShared));
                        var exclusive = above.ExclusiveLayers > 0 || copies.Exclusive(at);
                        var gives = result ^ turned ^ (above.Variance == OriginVariance.Contravariant) ^ (at.Variance == OriginVariance.Contravariant);
                        _ = (!gives || (exclusive && !(result && shared))) && leaders.Add(name);
                        _ = (exclusive || gives) && (shared && !result ? late : takers).Add(name);
                        _ = (result || inner) && seen.Add(name);
                    }

                    Functions(type).ForEach(x => Read(x, turned == result, inner: true));
                }
            }
        }

        // Names of a callable that a clause hands, without those that a call of it chooses, each with what its clauses say of it.
        HashSet<BoundOrigin> Passed(HashSet<BoundOrigin> names, HandedCallable callable, List<List<BoundOrigin>> steps)
        {
            names.UnionWith(this.WithOwn(callable, [.. names]));
            for (var count = -1; count != names.Count;)
            {
                count = names.Count;
                foreach (var step in steps)
                {
                    if (step.Exists(x => Chosen(x) && names.Contains(x)))
                    {
                        names.UnionWith(step.ConvertAll(Key));
                    }
                }
            }

            names.RemoveWhere(x => Chosen(x) && x.OwnedType is null);
            names.RemoveWhere(x => this.OwnParameters(callable.Member, x) is not null);
            names.UnionWith(names.Where(Chosen).Select(x => this.ChoiceOf(x, callable.Binder, callable.Signature.Binder)).ToArray()); // Such a part at some choice, as the contract shows it.
            return names;

            bool Chosen(BoundOrigin x) => this.OwnParameters(callable.Member, x) is not null || this.Chooses(x, callable.Binder, callable.Signature.Binder);
        }

        // Each place of a Type of the declaration with the Origin there.
        List<(BoundOrigin Origin, OriginPlace Place)> Places(BoundType type)
        {
            var places = new List<(BoundOrigin, OriginPlace)>();
            foreach (var place in this.Positions(type).ToArray())
            {
                if (this.PlaceOrigin(place) is { } origin)
                {
                    places.Add((origin, place));
                }
            }

            formed &= !this.PastPositionLimit(type);
            return places;
        }

        // Each name that stands in a Type of the declaration, at each place of what the call gives for it, with the place that the Type has above it.
        List<(BoundOrigin Name, OriginPlace Above, OriginPlace At)> Standing(BoundType type)
        {
            var names = new List<(BoundOrigin, OriginPlace, OriginPlace)>();
            Places(type).ForEach(x => Stand(x.Origin, x.Place));
            return names;

            void Stand(BoundOrigin origin, OriginPlace place)
            {
                if (origin.OwnedType is not { } hidden)
                {
                    names.Add((Own(origin) ? origin : this.InstanceOrigin(origin, member), default, place));
                    return;
                }

                var form = Formed(hidden);
                foreach (var at in this.Positions(form).ToArray())
                {
                    if (this.PlaceOrigin(at) is not { } name)
                    {
                        continue;
                    }

                    foreach (var its in at.Hidden is { } own && Own(name) && Given(own) is { } given ? this.Positions(given).ToArray() : [at])
                    {
                        names.Add((Key(name), place, form.IsAbstractType ? its : at));
                    }
                }
            }
        }

        // What the call gives for an abstract part; null for none.
        BoundType? Given(BoundType? hidden)
        {
            var given = hidden is not null && this.Instantiated(hidden, member) is { } part ? this.InView(part, view) : null;
            formed &= hidden is null || (given is not null && !this.PastPositionLimit(given));
            return given;
        }
    }

    // An Origin that a callee declares, as a call's Subst gives it.
    internal BoundOrigin InstanceOrigin(BoundOrigin origin, Subst subst) => this.Substitute(origin, this.SubstitutionOf(subst));

    // A part of a contract's graph with the Origins that a call has at its numbers and for the callee's own (TyCtxt.OriginBehind; null: none), and with `to` for `from`.
    internal BoundType PartAtCall(BoundType part, Subst? subst, BoundOrigin? from = null, BoundOrigin? to = null)
    {
        var image = new CallImage(this, subst, from, to);
        return image.Part(part, OriginVariance.Covariant);
    }

    // SPEC 15.6.4: whether the asking body proves a projection one Type whatever Origin stands for an argument of its own or of its subject, as where a Contract says so for a whole family (`associate
    // Out{origin o} is SinkOf<T>`): none of that Type is this argument's. `part` has `static` there from then on, which brings nothing. Asked with a number that no Type of a contract has:
    // no premise makes that one with an Origin, so two that are not of one class as their family gives them are two, and no proof is asked for each part of a large contract.
    internal bool Opens(ref BoundType part, BindingScope premises, Subst? asker)
    {
        var (open, whole) = (false, (BoundType?)null);
        var classes = HasTypeIdentity(premises) ? this.ClassesOf(premises, out _) : null;
        for (var at = part; classes is not null && at.Kind == BoundTypeKind.AssociatedProjection; at = at.Components[0])
        {
            for (var i = 0; i < at.OriginArguments.Count; i++)
            {
                if (at.OriginArguments[i] is { Kind: not OriginKind.Static } argument)
                {
                    whole ??= this.PartAtCall(part, asker);
                    var other = this.PartAtCall(part, asker, argument, this.types.Placeholder(TyCtxt.FlowBound + 1, atStatic: false));
                    if (classes.OneClass(classes.Applied(other), classes.Applied(whole)) && this.IdentityProven(other, whole, premises, out _))
                    {
                        (part, open) = (this.PartAtCall(part, null, argument, BoundOrigin.Static), true);
                    }
                }
            }
        }

        return open;
    }

    // The meet of two or more Origins that a Type stores: what an abstract subject's own atom is where the Type stands for it (OwnedAtomNode).
    internal BoundOrigin? WholeMeet(BoundType type)
    {
        var slots = (List<(BoundOrigin Slot, BorrowPattern Case)>?)null;
        var meet = this.StoredMeet(type, this.Library.Kotonoha.RootKoto, default, ref slots);
        slots?.ForEach(x => meet = meet is null ? x.Slot : this.Meet(meet, x.Slot));
        return meet is { Operands.Count: > 1 } ? meet : null;
    }

    // SPEC 8.2.3: a Type as an identity takes it apart: `raw/A` is `raw/B` exactly where A is B, so each raw layer in it is what it points to, though no value has a place behind one
    // (Positions). An abstract part stays whole.
    internal BoundType Apart(BoundType type)
    {
        var apart = new Dictionary<BoundType, BoundType>(ReferenceEqualityComparer.Instance);
        return Of(type);

        BoundType Of(BoundType part)
        {
            if (!apart.TryGetValue(part, out var form))
            {
                form = part.IsAbstractType || part.Components.Count == 0 ? part
                    : part.IsPointer ? Of(part.Components[0])
                    : this.types.Rebuild(part, [.. part.Components.Select(Of)], part.Origin, [.. part.OriginArguments]);
                apart.Add(part, form);
            }

            return form;
        }
    }

    // SPEC 15.6.4: the members that a contract hands its body, once more at each choice of the Origins that each call of one chooses at which an identity of the contract (`view`) proves a projection
    // that its signature, a clause of it or a Type stored in one of its Types names another Type: with the chosen Origins everywhere in it, and no longer as quantified. One choice is read alone, so
    // each projection is asked once, one that a choice made among them. A callable value quantifies no Origin that a projection names (SPEC 15.3.4).
    internal List<HandedCallable> AtChoices(List<HandedCallable> handed, RetentionView view)
    {
        var (proven, more) = (this.ProvenProjections(view), new List<HandedCallable>());
        foreach (var callable in proven.Count == 0 ? [] : handed)
        {
            var (read, asked) = (new List<HandedCallable> { callable }, new HashSet<BoundType>(ReferenceEqualityComparer.Instance));
            for (var i = 0; callable.Member is not null && i < read.Count; i++)
            {
                foreach (var part in this.NamedProjections(read[i], view))
                {
                    foreach (var one in asked.Add(part) && proven.TryGetValue(this.types.Erase(part), out var alike) ? alike : [])
                    {
                        if (Choice(part, one, callable.Binder) is { Count: > 0 } chosen)
                        {
                            read.Add(this.AtChoice(read[i], chosen, view));
                        }
                    }
                }
            }

            more.AddRange(read[1..]);
        }

        return more;
    }

    // What each call chooses for the Origins of `part` that `binder` quantifies, that it be `one`, which differs from it in Origins alone; null where another Origin is unlike too.
    private static Dictionary<BoundOrigin, BoundOrigin>? Choice(BoundType part, BoundType one, Koto? binder)
    {
        var (chosen, met) = (new Dictionary<BoundOrigin, BoundOrigin>(ReferenceEqualityComparer.Instance), new HashSet<(BoundType, BoundType)>());
        return Fits(part, one) ? chosen : null;

        bool Fits(BoundType from, BoundType to)
        {
            var fits = from.Origin is null || Fit(from.Origin, to.Origin!);
            for (var i = 0; fits && i < from.OriginArguments.Count; i++)
            {
                fits = Fit(from.OriginArguments[i], to.OriginArguments[i]);
            }

            for (var i = 0; fits && i < from.Components.Count; i++)
            {
                fits = !met.Add((from.Components[i], to.Components[i])) || Fits(from.Components[i], to.Components[i]);
            }

            return fits;
        }

        bool Fit(BoundOrigin from, BoundOrigin to) => ReferenceEquals(from, to) || (from.Operands.Count > 0 ? from.Operands.All(x => Fit(x, to))
            : NamesPerCall(from, binder) && (chosen.TryAdd(from, to) || ReferenceEquals(chosen[from], to)));
    }

    private static bool Chosen(BoundOrigin? origin, Koto? binder, Koto? inner) => NamesPerCall(origin, binder) || NamesPerCall(origin, inner);

    // The Origins that no call chooses; no hidden part and not `static`.
    private static BoundOrigin[] Unchosen(IEnumerable<BoundOrigin?> names, IEnumerable<Koto?> binders)
    {
        return [.. names.OfType<BoundOrigin>().Where(x => x is { OwnedType: null, Kind: not OriginKind.Static } && !Chosen(x))];

        bool Chosen(BoundOrigin origin) => (origin.Binder is { } binder && binders.Contains(binder)) || origin.Operands.Any(Chosen);
    }

    // Whether what a callable is given at a position of its signature may come out of a call of it there: by the result, or by what it may write in an input.
    private static bool Leaves(in OriginPlace place, bool result) => place.Held && (result || place.Written);

    // Whether a callable that may keep what it is given has a place there, too.
    private static bool Keeps(in OriginPlace place, bool result) => Leaves(place, result) || (place.Held && !place.PastShared);

    // The Type that a clause requires: a Contract reference (WhereType), the other side of an identity, or a Callable bound's signature.
    private static BoundType? RequiredBy(BoundConstraint fact) => fact.Kind == ConstraintKind.Callable ? fact.RequiredType : WhereType(fact);

    // Whether a call of a handed callable gives an Origin for a Type parameter of its member: OwnParameters has one for it, or an identity of the caller gives the Type a form with it.
    private bool GivesFor(in HandedCallable callable, BoundOrigin origin) => callable.Ways?.Given.Contains(origin) == true || this.OwnParameters(callable.Member, origin) is not null;

    // What the premises of a contract's view prove Copy, without Origins (TyCtxt.Copies): this file's one question at that door.
    private TyCtxt.CopyFacts CopiesIn(RetentionView view) => this.types.Copies(view.Premises!.SelectionView);

    // The Origins of a member's own Type parameters that an Origin stands for: itself, in a Type that a call gives for a parameter; or those of a projection's subject, for
    // what a call gives for a parameter decides each projection of it too (`I.(Gen).Item`), and each of a Type that such parameters alone make up (`Pair<A, B>.(Gen).Item`). Null for any
    // other, and for one in the member's Self or its Contract's arguments, where it is fixed. The signature may name `static` itself.
    private List<BoundOrigin>? OwnParameters(Subst? member, BoundOrigin origin)
    {
        if (member is not { Types.IsEmpty: false } || origin.Kind == OriginKind.Static || StandsIn(member.Self) || StandsIn(member.Declaring))
        {
            return null;
        }

        foreach (var given in member.Types)
        {
            if (StandsIn(given))
            {
                return [origin];
            }
        }

        if (origin.Projection is not { Components: [var subject, ..] })
        {
            return null;
        }

        var parts = (this.OwnedOrigin(subject) is { } root ? [root] : this.IdentityOrigins(subject)).ConvertAll(x => this.OwnParameters(member, x));
        return parts.Count == 0 || parts.Contains(null) ? null : [.. parts.SelectMany(static x => x!)];

        bool StandsIn(BoundType? type)
        {
            foreach (ref readonly var place in this.Positions(type))
            {
                if (ReferenceEquals(this.PlaceOrigin(place), origin))
                {
                    return true;
                }
            }

            return false;
        }
    }

    // The closure of the edges between the nodes `at`, into the graph's rows.
    // SPEC 15.6.4: what an identity proves of a Type that a call gives for a parameter (`called`), or 15.2.3 of what a reference stores, moves nothing there: a value goes
    // from the one to the other as the declared signature relates the two (ClausePlaces).
    private void Relate(OriginPremiseClosure closure, List<(int Premise, short Node)> at, ContractFlow flow, bool[] called)
    {
        this.Close(closure, at, default, (from, to) => flow.Relate(from, called[from] || called[to] ? from : to));
        flow.Close(); // One content is the node of several atoms.
        if (Array.IndexOf(called, true) >= 0)
        {
            this.Close(closure, at, OriginPremiseRules.Of(OriginPremiseRule.Identity).With(OriginPremiseRule.Associated), flow.Relate);
        }
    }

    private void Close(OriginPremiseClosure closure, List<(int Premise, short Node)> at, OriginPremiseRules excluded, Action<int, int> relate)
    {
        foreach (var (premise, to) in at)
        {
            closure.Close(premise, -1, new(BorrowPattern.All), excluded);
            foreach (var (longer, from) in at)
            {
                if (closure.Reached(longer))
                {
                    relate(from, to);
                }
            }
        }
    }

    // SPEC 15.6.4, what a call passes on (the third case): the names that may hold a borrow of one another where nothing shows what an abstract Type is: those of each one in the callee's Types as the
    // call instantiates them (`written`), with those of the form that the premises of the asking body give it; and those of each Constraint of the callee that a premise of that body proves, for its
    // subject is abstract at the call, a requirement's `Self is C<..>` among them. Which of them lead to which the asking body decides at each call (MirOrigins.Reaches).
    private List<List<BoundOrigin>> AbstractNames(FunctionKoto? callee, Subst? types, ReadOnlySpan<BoundType> written, RetentionView view)
    {
        var groups = new List<List<BoundOrigin>>();
        foreach (var type in written)
        {
            foreach (var place in this.Positions(type).ToArray())
            {
                if (place.Hidden is { } hidden)
                {
                    var every = this.AtEvery(hidden);
                    Add(this.PremiseNames(ReferenceEquals(this.InView(every, view), every) ? hidden : every, this.InView(hidden, view), identity: true));
                }
            }
        }

        if (callee is { IsRequirement: true } && types is { Self: { IsAbstractType: true } self, Declaring: { } reference })
        {
            Add(this.PremiseNames(self, reference, identity: false));
        }

        var nested = callee is not null && this.types.IsNested(HirTables.Symbol(callee)!);
        for (var scope = callee is null ? null : this.ConstraintScope(callee); scope is not null && (!nested || ReferenceEquals(scope.Owner, callee)); scope = scope.Parent)
        {
            foreach (var fact in scope.Constraints?.Facts ?? [])
            {
                if (fact.Kind is ConstraintKind.Contract or ConstraintKind.TypeIdentity && RequiredBy(fact) is { } required &&
                    this.Instantiated(scope.Constraints!.StatedSubject(fact), types) is { } subject && this.Instantiated(scope.Constraints.Stated(required), types) is { } asked &&
                    (subject.IsAbstractType || (fact.Kind == ConstraintKind.TypeIdentity && asked.IsAbstractType)))
                {
                    Add(this.PremiseNames(subject, asked, fact.Kind == ConstraintKind.TypeIdentity));
                }
            }
        }

        return groups;

        void Add(List<BoundOrigin> names)
        {
            if (names.Count > 1)
            {
                groups.Add(names);
            }
        }
    }

    // The names of a premise, `one is other`. SPEC 8.2.1: an identity with a Type that has no Origin and no abstract part holds for every Origin argument of a projection, so it names none.
    private List<BoundOrigin> PremiseNames(BoundType one, BoundType other, bool identity)
    {
        return [.. this.NamesOf(Stated(one, other)).Union(this.NamesOf(Stated(other, one)))];

        BoundType Stated(BoundType side, BoundType with) => identity && with is { HasAbstractPart: false, CarriesOrigin: false } ? this.AtEvery(side) : side;
    }

    // A projection with each family in its chain at the family's own parameters, which a premise for every Origin gives a form (IsFamilyPattern).
    private BoundType AtEvery(BoundType type)
    {
        var every = type;
        for (var link = type; link.Kind == BoundTypeKind.AssociatedProjection; link = link.Components[0])
        {
            if (link.OriginArguments.Count > 0 && !this.IsFamily(link))
            {
                every = this.SubstituteStoredOrigins(every, link.Symbol!.Declaration, [], new PerCallImages([], null, null, (BoundOrigin[])link.OriginArguments, this.AssociatedParameters(link.Symbol.Declaration).ToArray()));
            }
        }

        return every;
    }

    // SPEC 15.6.4, the names of a Type: the Origins that it writes, in the signatures of its Function parts and behind a raw layer too, and the content of each Type parameter in it; of an
    // unresolved projection also those of its Contract reference. No name is what each use chooses, a family's parameter or `static`.
    private IEnumerable<BoundOrigin> NamesOf(BoundType type)
        => this.IdentityOrigins(type).SelectMany(x => x.Projection is { } projection ? [x.Content, .. this.NamesOf(projection.Components[1])] : (BoundOrigin[])[x.Content])
            .Where(x => x is { IsPerCall: false, Kind: not OriginKind.Static } && !this.NamesFamilyParameter(x));

    // SPEC 15.2.3, 15.6.4 (PLAN G4178, G4259): the body that runs may be a requirement's implementation or a specialization, or call one, and that knows what a projection is: a Borrow that its
    // subject holds. So wherever the projection outlives an Origin, a Loan of its subject and of its arguments comes there (rule Held), by an identity that the contract states as by any
    // other relation: it tells which Type the projection is, and not which of its Origins are one. Two things take a Loan away: that the body that asks proves the projection Owned
    // (TyCtxt.Carries; `asker`: the call's Subst, null in the graph that every call of the shape shares), and for an argument's that it proves it one Type whatever that is (Opens). Whether an edge was added. No declaration states any of this, so it comes last, for a
    // caller alone (ContractFlow.EndTold). One whose subject, the identities applied, declares the conformance is no such projection: it is
    // what the conformance states (KnownForm).
    private bool AddHeldParts(OriginPremiseEnvironment environment, ContractFlow flow, Subst? asker)
    {
        var (closure, edges, nodes) = (environment.Closure, environment.Closure.EdgeCount, environment.Closure.NodeCount);
        var due = new Stack<(BoundType Part, BoundType Open, int Shorter, OriginPremiseRule Rule, BorrowPattern Cases)>(); // `Open`: the part without the arguments that bring nothing.
        var (met, held) = (new HashSet<(BoundType Part, BoundType Open, int Shorter, OriginPremiseRule Rule, BorrowPattern Cases)>(), new Dictionary<(BoundType Part, BoundType Open), BoundType?>()); // Each part asked once.
        for (var edge = 0; edge < edges; edge++)
        {
            var (_, shorter, rule, cases) = closure.Edge(edge);
            if (closure.Origin(shorter) is not { Kind: OriginKind.Static } && this.StoredProjection(environment, edge) is { } projection)
            {
                due.Push((projection, projection, shorter, rule, cases.Fixed));
            }
        }

        while (due.TryPop(out var next))
        {
            var (part, given, shorter, rule, cases) = next;
            if (!met.Add(next))
            {
                continue;
            }

            if (!held.TryGetValue((part, given), out var open))
            {
                open = this.KnownForm(OfForm(part)).NamesAssociatedProjection && this.types.Carries(part, this.retentionWriter!, asker) ? given : null;
                if (open is not null)
                {
                    this.Opens(ref open, this.retentionWriter!, asker);
                }

                held.Add((part, given), open);
            }

            for (var i = 0; i < open?.OriginArguments.Count; i++)
            {
                AddPremiseEdge(closure, this.PremiseNode(environment, open.OriginArguments[i]), shorter, rule, new(cases));
            }

            if (open is not null)
            {
                Bring(open.Components[1], open.Components[1], shorter, rule, cases);
                Bring(part.Components[0], open.Components[0], shorter, OriginPremiseRule.Held, cases);
            }
        }

        for (var node = nodes; node < closure.NodeCount; node++)
        {
            this.AddRegionMeet(environment, closure.Origin(node));
        }

        flow.Held = [.. held.Values.OfType<BoundType>().Distinct()];
        return closure.EdgeCount > edges;

        // What a part stores. Its own atom goes with an argument that brings nothing, whose Loans an unseen body may put there too; each other argument has a position of its own. A Loan that
        // stands at that atom alone, a name that the list was given through its `uniq`, goes with it, where SPEC 15.6.4 frees the argument only: harm that stays (PLAN, `desk1-i`).
        void Bring(BoundType type, BoundType open, int shorter, OriginPremiseRule rule, BorrowPattern cases)
        {
            foreach (var stored in new StoredOrigins(this, type, ref environment.At, environment.Comparison))
            {
                if (stored.Origin is { } longer && this.PremiseNode(environment, longer) is var node && node != shorter)
                {
                    if (!stored.Direct || IsWhole(type, open))
                    {
                        AddPremiseEdge(closure, node, shorter, rule, new(cases | stored.Case));
                    }

                    if (longer.Projection is { } projection && !Array.Exists(this.SummaryOf(projection).Nodes, static x => x.IsChoice))
                    {
                        due.Push((projection, stored.Direct ? open : projection, shorter, rule, cases | stored.Case));
                    }
                }
            }
        }

        static bool IsWhole(BoundType part, BoundType open)
        {
            for (; part.Kind == BoundTypeKind.AssociatedProjection; (part, open) = (part.Components[0], open.Components[0]))
            {
                for (var i = 0; i < part.OriginArguments.Count; i++)
                {
                    if (!ReferenceEquals(part.OriginArguments[i], open.OriginArguments[i]))
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        // The same projection of its subject's form.
        BoundType OfForm(BoundType projection) => this.types.Intern(
            BoundTypeKind.AssociatedProjection, projection.Symbol, projection.Semantics, [this.InView(projection.Components[0], this.retentionViews.Instantiated), projection.Components[1]], originArguments: (BoundOrigin[])projection.OriginArguments);
    }

    private struct CallImage(Binding binding, Subst? subst, BoundOrigin? from, BoundOrigin? to) : IPartRewrite
    {
        public readonly BoundOrigin Origin(BoundOrigin origin, OriginVariance row, int place = -1)
            => ReferenceEquals(origin, from) ? to! : subst is null || origin.Operands.Count > 0 ? origin : binding.types.OriginBehind(origin, (null, subst)) ?? origin;

        public BoundType Part(BoundType part, OriginVariance row, in PartSite at = default) => part.CarriesOrigin ? binding.RebuildEachPart(part, row, ref this) : part;
    }

    // Pair by the places that the two Types share (PairPositions): a position of either may be with several of the other.
    private void PairPlaces(BoundType left, BoundType right, OriginVariance variance, List<FlowPair> pairs)
    {
        this.placePairs.Clear();
        var agree = this.PairPositions(left, right, behind: false, this.placePairs);
        foreach (var (given, taken) in this.placePairs)
        {
            var (a, b) = (this.Positions(left)[given], this.Positions(right)[taken]);
            if (this.PlaceOrigin(a) is { } from && this.PlaceOrigin(b) is { } to)
            {
                pairs.Add(new(from, to, a.Exclusive || b.Exclusive || !agree ? OriginVariance.Invariant : ComposeVariance(variance, a.Variance)));
            }
        }

        this.PairCallables(left, right, variance, pairs);
    }

    // Pair's walk to the Function parts, each two at one variance once, which stand in a Type as its components do; a declared Type's own are at its
    // arguments' positions.
    private void PairCallables(BoundType left, BoundType right, OriginVariance variance, List<FlowPair> pairs)
    {
        if ((!this.HandsFunction(left) && !this.HandsFunction(right)) || !this.metCallables.Add((left.Id, right.Id, variance)))
        {
            return;
        }

        if (left.Kind == BoundTypeKind.Closure && right.Kind == BoundTypeKind.Closure && this.types.ClosureEnvironment(left) is { } own && this.types.ClosureEnvironment(right) is { } its)
        {
            (left, right) = (own, its);
        }

        if (left.Kind == BoundTypeKind.Function && right.Kind == BoundTypeKind.Function && TyCtxt.Inputs(left).Length == TyCtxt.Inputs(right).Length)
        {
            for (var i = 0; i < TyCtxt.Inputs(left).Length; i++)
            {
                this.PairPlaces(TyCtxt.Inputs(left)[i], TyCtxt.Inputs(right)[i], ComposeVariance(variance, OriginVariance.Contravariant), pairs);
            }

            this.PairPlaces(left.Components[1], right.Components[1], variance, pairs);
        }
        else if (left.Kind == right.Kind && ReferenceEquals(left.Symbol, right.Symbol) && left.Components.Count == right.Components.Count)
        {
            for (var i = 0; i < left.Components.Count; i++)
            {
                this.PairCallables(left.Components[i], right.Components[i], ComposeVariance(variance, this.PartVariance(left, i, this, null, default)), pairs);
            }
        }
        else
        {
            foreach (var from in this.CallableOrigins(left))
            {
                foreach (var to in this.CallableOrigins(right))
                {
                    pairs.Add(new(from, to, OriginVariance.Invariant));
                }
            }
        }
    }

    // Whether a Type has a Function part (TyCtxt.HandedCallables).
    private bool HandsFunction(BoundType type)
    {
        foreach (var callable in this.types.HandedCallables(type, out _))
        {
            if (callable.Kind == BoundTypeKind.Function)
            {
                return true;
            }
        }

        return false;
    }

    // Every Origin of a Type and of the signatures of its Function parts.
    private List<BoundOrigin> CallableOrigins(BoundType type)
    {
        var origins = new List<BoundOrigin>();
        Add(type);
        foreach (var callable in this.types.HandedCallables(type, out _))
        {
            if (callable.Kind == BoundTypeKind.Function)
            {
                Array.ForEach(TyCtxt.Inputs(callable), Add);
                Add(callable.Components[1]);
            }
        }

        return origins;

        void Add(BoundType part) => origins.AddRange(this.PlaceOrigins(part));
    }

    // The Origins of a Type that a clause names, an identity or any other, as one that is taken apart (Apart): a raw layer's target and the signatures of its Function parts among them.
    private List<BoundOrigin> IdentityOrigins(BoundType type) => this.CallableOrigins(this.Apart(type));

    // The Origin at each position of a Type; none for null.
    private List<BoundOrigin> PlaceOrigins(BoundType? type)
    {
        var origins = new List<BoundOrigin>();
        foreach (ref readonly var place in this.Positions(type))
        {
            if (this.PlaceOrigin(place) is { } origin)
            {
                origins.Add(origin);
            }
        }

        return origins;
    }

    // SPEC 15.6.4: the names of the calling body that the Type of a given callable has for its own contract: those that a Function value's signature writes, each once, for it is one Origin there,
    // and what a function item gives its function, each place's own. What the signature asked for has there may be another Origin, which outlives it. A Closure's stand in its Type, or around it (NamesAround).
    private BoundOrigin[] NamesGiven(BoundType callable, RetentionView view)
        => callable.Kind == BoundTypeKind.Function ? Unchosen(this.CallableOrigins(this.InView(callable, view)).Distinct(), this.Binders([callable])) : Unchosen(this.types.GivenByItem(callable, view.Cases), []);

    // SPEC 15.6.5: the names that a nested function or a Closure has of the bodies around it, none for any other: the Origins that its declaration has, in its signature and in its own clauses, and
    // that no call of it chooses. What a use gives for a Type parameter is the use's; an Origin of a capture, or one that a Closure's Type has as its argument, stands in the Type of each value.
    private BoundOrigin[] NamesAround(BindingSymbol? definition)
    {
        if (definition?.Declaration is not FunctionKoto function || !this.types.IsNested(definition) || !this.types.SignatureFormed(definition))
        {
            return [];
        }

        var view = new RetentionView(this.ConstraintScope(function), []);
        var clauses = this.StatedClauses(definition).SelectMany(static x => new[] { x.Subject, x.Required });
        BoundType[] types = [.. this.types.Declared(definition).Concat(clauses).Select(type => this.InView(type, view))];
        var relations = this.StatedClauses(function) is { } stated ? stated.Relations.ToArray() : [];
        var names = types.SelectMany(this.IdentityOrigins).Concat(relations.SelectMany(static x => new[] { x.Longer, x.Shorter })).Except(ClosureDef.Of(function)?.EnvironmentType!.OriginArguments ?? []);
        return Unchosen(names, [function, .. this.Binders(types)]);
    }

    // What binds the Origins that a call of a Function part of the Types chooses.
    private IEnumerable<Koto?> Binders(BoundType[] types) => types.SelectMany(type => this.types.HandedCallables(type, out _).ToArray()).Select(static x => x.Binder);

    // SPEC 15.6.4, a body that the call does not see: the nodes of a callable's whole signature, the signatures inside it included, without the
    // Origins that it quantifies itself: those that it chooses per call, and those of what a call gives for a member's own Type parameters (Quantifies). An
    // Origin of it that is no node becomes one; an abstract part that names a per-call Origin does at some choice (ChoiceOf), unless the contract's own
    // Types name that very part, one of its first `shown` nodes: it is the callable's. What the body gives the callable may have a part at a meet too.
    // Takers: where a Loan may be left. SPEC 15.6: the environment of a Function Type is Owned (7.7.4), so its signature is no place of its own, and what
    // it takes comes out again only by its result or by what it may write; what a callable inside the signature gives goes to the function called and is
    // neither. Any other callable may keep what it is given, but nothing past a shared layer, nor in a Function value: no storage has what its signature
    // alone names (OriginPlace.Held). Of a value that is Copy it is given a copy (`copies`), whose hidden part comes back to no one. At a meet that a Type
    // stores a part at it takes where it does at a slot of the meet, for the part stands where the slots do; the slot may be such a meet itself, of the part
    // around it. A signature past the position limit shows no place, so each node takes what any has.
    // `clauses`: the Origins that its own clauses name (ClauseOrigins, LinkedOrigins), at which it has nodes and takes, since a clause may make one of them the
    // Origin that a call chooses.
    private CallableFlow CallableNodes(HandedCallable callable, Func<BoundOrigin, bool, short> node, int shown, List<StoredMeet> meets, List<BoundOrigin> clauses, TyCtxt.CopyFacts copies, RetentionView view)
    {
        var (nodes, takers, chosen, past) = (new List<short>(), new List<(short[] Above, short[] Into)>(), new List<BoundOrigin>(), false);
        var keeps = callable.Instance is not { Kind: BoundTypeKind.Function };
        var functions = this.types.HandedCallables(callable.Signature, out _);
        for (var f = 0; f < functions.Length; f++)
        {
            var (function, inner) = (functions[f], f > 0); // The signature itself is the first.
            if (function.Kind != BoundTypeKind.Function)
            {
                continue;
            }

            var inputs = TyCtxt.Inputs(function);
            for (var i = 0; i <= inputs.Length; i++)
            {
                var type = this.InView(i < inputs.Length ? inputs[i] : function.Components[1], view); // A Field's callable is written as its declaration states it.
                var (first, ends) = (meets.Count, new List<short>());
                past |= !inner && this.PastPositionLimit(type);
                foreach (var (origin, place) in this.PlacesIn(type, view))
                {
                    if (this.Quantifies(callable, origin))
                    {
                        continue;
                    }

                    var at = Stated(origin);
                    var kept = !inner && (i == inputs.Length || !copies.Copied(place));
                    var leaves = kept && Leaves(place, i == inputs.Length);
                    var taken = (leaves || (keeps && kept && Keeps(place, i == inputs.Length))) && callable.Ways?.Fixed.GetValueOrDefault(origin, true) != false;
                    if (at < 0 && leaves && !chosen.Contains(origin))
                    {
                        chosen.Add(origin);
                    }

                    if (at >= 0 && !nodes.Contains(at))
                    {
                        nodes.Add(at);
                    }

                    if (at >= 0 && taken && !ends.Contains(at))
                    {
                        ends.Add(at);
                    }
                }

                this.AddStoredMeets(type, Stated, meets);
                var stored = meets[first..];
                takers.AddRange(ends.Select(static x => (new[] { x }, new[] { x })));
                for (var end = 0; end < ends.Count; end++)
                {
                    ends.AddRange(stored.Where(x => x.Slots.Contains(ends[end])).Select(static x => x.Node).Except(ends).ToArray());
                }

                takers.AddRange(stored.Where(x => Array.Exists(x.Slots, ends.Contains)).Select(static x => (x.Slots, new[] { x.Node })));
            }

            short Stated(BoundOrigin origin) => Chosen(origin, callable.Binder, function.Binder) ? (short)-1 : Shown(origin, function.Binder);
        }

        foreach (var origin in clauses)
        {
            if (!this.Quantifies(callable, origin) && !Chosen(origin, callable.Binder, null) && Shown(origin, null) is var at && !nodes.Contains(at))
            {
                nodes.Add(at);
                takers.Add(([at], [at]));
            }
        }

        takers.AddRange(past ? [([], [.. nodes])] : []);
        return new([.. nodes], takers, chosen, ContractFlow.ParameterOf(callable.Instance));

        short Shown(BoundOrigin origin, Koto? inner)
            => node(origin, false) is >= 0 and var own && own < shown ? own : node(this.ChoiceOf(origin, callable.Binder, inner), true);
    }

    // The kind and the two Types of each clause of a member's own that requires one, as its declaration states them (ClauseTypes), and of each identity that the Contract of one supplies
    // (SPEC 8.3.2); none where it has none, or none of them bound.
    private List<(ConstraintKind Kind, BoundType Subject, BoundType Required)> StatedClauses(BindingSymbol? member)
    {
        var stated = new List<(ConstraintKind, BoundType, BoundType)>();
        var clauses = member?.Declaration is FunctionKoto { TypeConstraints.Count: > 0 } function ? this.scopes.GetValueOrDefault(function)?.Constraints : null;
        foreach (var fact in clauses?.DirectFacts.Union(clauses.IdentityFacts.Where(clauses.Obtains)).ToArray() ?? [])
        {
            if (fact.Subject is { } subject && RequiredBy(fact) is { } required)
            {
                stated.Add((fact.Kind, clauses!.Stated(subject), clauses.Stated(required)));
            }
        }

        return stated;
    }

    // The Origins of the Types that a member's clauses name (ClauseTypes), each once, those of a Callable bound's signature among them (CallableOrigins). SPEC 15.2.3: a
    // Contract reference may relate what its subject stores as a whole, so the meet of a known subject's Origins is one of them (WholeMeet).
    private List<BoundOrigin> ClauseOrigins(List<BoundType> clauses)
    {
        var origins = new List<BoundOrigin>();
        for (var i = 0; i < clauses.Count; i++)
        {
            var type = clauses[i];
            origins.AddRange(this.IdentityOrigins(type).Except(origins).ToArray());
            if (IsSubject(clauses, i) && this.WholeMeet(type) is { } meet && !origins.Contains(meet))
            {
                origins.Add(meet);
            }
        }

        return origins;
    }

    // SPEC 15.6.4: how a requirement meets the body that no one sees besides its signature: by each Origin that a call of it chooses, a Type parameter of its own and
    // a projection of one among them (HandedPlace.Through), as far as its graph leads. What comes at the chosen one is given to the body at each Origin to which it
    // leads. Where the requirement gives its result or may write, the body leaves at the chosen one each Loan that it can bring to an Origin which leads there, by a
    // premise or by a callable that the contract hands it, whether or not a clause names that Origin. No Loan rests at the one that leads.
    //
    // A name that is fixed whatever the call gives (`F is Self.(Hd).H`), also where a call gives that very Type for a Type parameter, meets it there only as the declared signature relates the
    // two (DeclaredWays): a pair that only what the call gives brings there counts nowhere. The rows have what the ways lead to beside the premises.
    private HandedPlace[] ClausePlaces(ReadOnlySpan<HandedCallable> handed, CallableFlow[] callables, ReadOnlySpan<BoundType> inputs, BoundType result, ContractFlow flow)
    {
        var (itself, places, chosen) = (handed[^1], new List<HandedPlace>(), new Dictionary<short, (bool Given, bool Taken)>());
        for (var i = 0; i <= inputs.Length; i++)
        {
            foreach (ref readonly var place in this.Positions(i < inputs.Length ? inputs[i] : result))
            {
                // A Type that the call gives for a parameter has what the clauses bring there, also where the signature names it besides.
                if (this.PlaceOrigin(place) is { } origin && (this.Chooses(origin, itself.Binder, null) || this.GivesFor(itself, origin)) && flow.Node(origin) is >= 0 and var node)
                {
                    var known = chosen.GetValueOrDefault((short)node);
                    chosen[(short)node] = (known.Given || place.Exclusive || i < inputs.Length, known.Taken || place.Takes || Leaves(place, i == inputs.Length));
                }
            }
        }

        var nodes = Enumerable.Range(0, chosen.Count == 0 ? 0 : flow.Origins.Length).Select(static x => (short)x).Where(Leads).ToArray();
        var names = chosen.Keys.ToDictionary(static u => u, u => (List<(BoundOrigin Name, bool Kept)>)[.. itself.Ways?.Bringing(flow.Origins[u]) ?? [], .. this.Chooses(flow.Origins[u], itself.Binder, null) ? [(flow.Origins[u], true)] : (List<(BoundOrigin, bool)>)[]]);
        if (itself.Ways is { } declared)
        {
            // SPEC 15.6.4: each Origin that the signature, its Constraints or the reference has there and that the signature does not quantify outlives each other such Origin.
            var known = Array.ConvertAll(nodes, x => flow.Origins[x]);
            declared.Relate([.. known.Where(x => !this.Chooses(x, itself.Binder, null))], [.. known]);
            this.AddGraph(declared, handed, callables, flow, [.. nodes.Union(chosen.Keys.Where(x => this.Chooses(flow.Origins[x], itself.Binder, null)))], names);
        }

        // Where a Loan that the requirement is given may stay: at a place of its signature that is not past a shared layer. What a clause alone names is given it and passes it on, and keeps none.
        var takers = callables[^1].Takers.SelectMany(static x => x.Into).ToHashSet();
        foreach (var (u, (given, taken)) in chosen)
        {
            foreach (var x in nodes)
            {
                var (gives, takes) = itself.Ways is not { } ways ? (x != u, x != u) : (names[u].Exists(n => ways.From(n.Name).Contains(flow.Origins[x])), names[u].Exists(n => n.Kept && ways.From(flow.Origins[x]).Contains(n.Name)));
                places.Add(new(x, x, given && gives, taken && takes, u));
                if (given && gives && takers.Contains(x) && itself.Ways is not null)
                {
                    flow.Relate(u, x);
                }
            }

            foreach (var (other, (_, takes)) in given ? chosen : [])
            {
                var one = flow.Proven(u, other) && flow.Proven(other, u); // One place of what the call gives: an identity, or the caller's premises, make the two equal.
                if (takes && other != u && itself.Ways is { } ways && names[other].Exists(to => to.Kept && names[u].Exists(from => ways.Leads(from.Name, to.Name, one))))
                {
                    flow.Relate(u, other);
                }
            }
        }

        flow.Close();
        return [.. places.Where(static x => x.Given || x.Taken)];

        // Whether an Origin stands there whatever a call chooses and gives, also a part of a fixed subject whose name alone has one that a call chooses: the body brings there what it has
        // (SPEC 15.2.3). No premise leads from the part to another Origin; a callable that has it past no shared layer, or that gives something, does (ContractRow.Gives).
        bool Leads(short x) => flow.Origins[x] is { Kind: not OriginKind.Static } origin && !Chosen(origin, itself.Binder, null) && (itself.Ways?.Names(origin) == true || !this.Quantifies(itself, origin));
    }

    // Adds to what a declared signature relates what the graph of its contract does between the nodes `at`, which no parameter of its own alone brings: by the premises, and by each callable
    // that is handed but for a Function part and a clause's own signature, which the declared ones say (WithWays).
    private void AddGraph(DeclaredWays ways, ReadOnlySpan<HandedCallable> handed, CallableFlow[] callables, ContractFlow flow, short[] at, Dictionary<short, List<(BoundOrigin Name, bool Kept)>> names)
    {
        foreach (var from in at)
        {
            // Where a call chooses or gives a node the rows leave out what moves nothing (Relate), and elsewhere the links, which leave out what evidence owes.
            ways.Relate([flow.Origins[from]], [.. Origins(Array.FindAll(at, to => to != from && flow.Has(flow.Links is { } links && !names.ContainsKey(from) && !names.ContainsKey(to) ? links : flow.Rows, from, to)))]);
        }

        for (var i = ways.Handed; i < handed.Length - 1; i++)
        {
            if (handed[i].Instance is not { Kind: BoundTypeKind.Function })
            {
                ways.Relate([.. Origins(callables[i].Nodes)], [.. Origins(callables[i].Takers.SelectMany(static x => x.Into))]);
            }
        }

        List<BoundOrigin> Origins(IEnumerable<short> nodes)
            => [.. nodes.SelectMany(x => (BoundOrigin[])[.. at.Contains(x) ? [flow.Origins[x]] : (BoundOrigin[])[], .. names.GetValueOrDefault(x)?.Select(static n => n.Name) ?? []])];
    }

    // SPEC 15.6.4: the Origins to which the clauses of a callable that a requirement hands lead from one of its signature that a call of it chooses, or gives for a Type
    // parameter of its own, in one step or several. Each clause is a step between the Origins that it names, and a parameter of its own is one with each projection
    // of it: what names the one names the others. What it hands in turn, which may be larger each time, is not asked. Null where a Type of one does not substitute.
    private List<BoundOrigin>? LinkedOrigins(HandedCallable callable, RetentionView view)
    {
        if (this.ClauseSteps(callable, view) is not { } steps)
        {
            return null;
        }

        var (linked, signature) = (new List<BoundOrigin>(), this.WithOwn(callable, this.CallableOrigins(callable.Signature)));
        for (var count = -1; count != linked.Count;)
        {
            count = linked.Count;
            foreach (var step in steps)
            {
                if (step.Exists(x => linked.Contains(x) || this.Chooses(x, callable.Binder, null) || (this.Quantifies(callable, x) && signature.Contains(x))))
                {
                    linked.AddRange(step.Except(linked).ToArray());
                }
            }
        }

        return linked;
    }

    // The Origins that each clause of a callable that a requirement hands names, in the clauses' order. Null where a Type of one does not substitute.
    private List<List<BoundOrigin>>? ClauseSteps(HandedCallable callable, RetentionView view)
        => this.ClauseTypes(callable.Member, view)?.Chunk(2).Select(x => this.WithOwn(callable, this.ClauseOrigins([.. x]))).ToList();

    // Origins of a callable that a requirement hands, with the Type parameters of its own that each of them stands for.
    private List<BoundOrigin> WithOwn(HandedCallable callable, List<BoundOrigin> origins)
        => [.. origins, .. origins.SelectMany(x => this.OwnParameters(callable.Member, x) ?? []).Except(origins)];

    // SPEC 15.6: whether a callable gives a value at an Origin that each call of it chooses. What a callable inside its signature gives goes to the function
    // called and is none. A signature past the position limit is read as one that does.
    private bool Gives(BoundType signature, Koto? binder)
    {
        var inputs = TyCtxt.Inputs(signature);
        for (var i = 0; i <= inputs.Length; i++)
        {
            var type = i < inputs.Length ? inputs[i] : signature.Components[1];
            if (this.PastPositionLimit(type))
            {
                return true;
            }

            foreach (ref readonly var place in this.Positions(type))
            {
                if (Leaves(place, i == inputs.Length) && this.PlaceOrigin(place) is { } origin && this.Chooses(origin, binder, signature.Binder))
                {
                    return true;
                }
            }
        }

        return false;
    }

    // Whether each call of a callable chooses an Origin of its signature: one that `binder` or the Function Type `inner` binds, or an abstract part that names one.
    private bool Chooses(BoundOrigin origin, Koto? binder, Koto? inner)
        => origin.OwnedType is { } hidden ? this.ChoosesIn(hidden, binder, inner) : Chosen(origin, binder, inner);

    private bool ChoosesIn(BoundType hidden, Koto? binder, Koto? inner)
    {
        foreach (var origin in this.SummaryOf(hidden).Nodes)
        {
            if (Chosen(origin, binder, inner))
            {
                return true;
            }
        }

        return false;
    }

    // SPEC 15.6.4: a part with a choice (TyCtxt.Choice) in the place of each Origin that names one which a call chooses, at any depth: a projection of a
    // projection names those of its subject too. Its number is its place among those that the whole part names (`named`), so one Origin has one there.
    private BoundType AtChoice(BoundType part, BoundOrigin[] named, Koto? binder, Koto? inner)
    {
        return this.ChoosesIn(part, binder, inner)
            ? this.types.Rebuild(part, [.. part.Components.Select(x => this.AtChoice(x, named, binder, inner))], At(part.Origin), [.. part.OriginArguments.Select(x => At(x)!)]) : part;

        BoundOrigin? At(BoundOrigin? origin) => Chosen(origin, binder, inner) ? this.types.Choice(Array.IndexOf(named, origin) + 1) : origin;
    }

    // A handed member with the Origins `chosen` for some that each call of it chooses, beside those that a choice before gave it.
    private HandedCallable AtChoice(HandedCallable callable, Dictionary<BoundOrigin, BoundOrigin> chosen, RetentionView view)
    {
        var member = callable.Member!;
        var (origins, inputs) = (Column(member.Origins, OriginKind.Parameter), Column(member.Inputs, OriginKind.Input));
        return callable with { Signature = this.InView(this.SubstituteSignature(callable.Signature, callable.Binder!, inputs, origins), view), Member = this.types.At(member, origins, inputs) };

        BoundOrigin[] Column(ReadOnlySpan<BoundOrigin> given, OriginKind kind)
        {
            var column = new BoundOrigin[Math.Max(given.Length, chosen.Keys.Where(x => x.Kind == kind).Select(static x => x.Slot + 1).Append(0).Max())];
            for (var i = 0; i < column.Length; i++)
            {
                var own = this.OriginAtom(callable.Binder!, kind, i);
                column[i] = chosen.GetValueOrDefault(own, i < given.Length ? given[i] : own);
            }

            return column;
        }
    }

    // The associated projections that the identities of a contract name, as its view shows them, each once, by their Types without Origins (AtChoices).
    private Dictionary<BoundType, HashSet<BoundType>> ProvenProjections(RetentionView view)
    {
        var proven = new Dictionary<BoundType, HashSet<BoundType>>(ReferenceEqualityComparer.Instance);
        foreach (var (type, _) in view.Callee?.Identities ?? [])
        {
            if (type.Kind == BoundTypeKind.AssociatedProjection && this.Instantiated(type, view.Callee!.Types) is { Kind: BoundTypeKind.AssociatedProjection } image)
            {
                image = this.types.Rebuild(image, [.. image.Components.Select(x => this.InView(x, view))], image.Origin, [.. image.OriginArguments]);
                (proven.TryGetValue(this.types.Erase(image), out var alike) ? alike : proven[this.types.Erase(image)] = new(ReferenceEqualityComparer.Instance)).Add(image);
            }
        }

        return proven;
    }

    // The associated projections that a handed callable's signature or a clause of it names, those that its Types store and those of each callable that they hand among them, each once.
    private List<BoundType> NamedProjections(HandedCallable callable, RetentionView view)
    {
        var (named, read) = (new List<BoundType>(), new HashSet<BoundType>(ReferenceEqualityComparer.Instance));
        List<BoundType> types = [callable.Signature, .. this.ClauseTypes(callable.Member, view) ?? []];
        foreach (var type in types.ToArray())
        {
            foreach (var function in this.types.HandedCallables(type, out _))
            {
                types.AddRange(function.Kind == BoundTypeKind.Function ? [.. TyCtxt.Inputs(function), function.Components[1]] : []);
            }
        }

        foreach (var type in types)
        {
            Walk(type);
            foreach (ref readonly var place in this.PastPositionLimit(type) ? [] : this.Positions(type))
            {
                Walk(place.Hidden);
            }
        }

        return named;

        void Walk(BoundType? type)
        {
            if (type is null || !read.Add(type))
            {
                return;
            }

            if (type.Kind == BoundTypeKind.AssociatedProjection)
            {
                named.Add(type);
            }

            for (var i = 0; type.Named(i) is { } part; i++)
            {
                Walk(part);
            }
        }
    }

    // Each place of a Type with the Origin there. SPEC 8.2.3, 15.6.4: what the Type stores at a projection is the Type that an identity of the view makes it, as a part that a signature shows is: what
    // stands in that form stands at the place too.
    private List<(BoundOrigin Origin, OriginPlace Place)> PlacesIn(BoundType type, RetentionView view)
    {
        var places = new List<(BoundOrigin, OriginPlace)>();
        foreach (var place in this.Positions(type).ToArray())
        {
            if (this.PlaceOrigin(place) is { } origin)
            {
                places.Add((origin, place));
                places.AddRange(this.PlaceOrigins(place.Hidden is { } part ? this.FormIn(part, view) : null).Select(x => (x, place)));
            }
        }

        return places;
    }

    // The Type that a view gives an abstract part; null where the part stays itself.
    private BoundType? FormIn(BoundType part, RetentionView view) => this.InView(part, view) is var form && ReferenceEquals(form, part) ? null : form;

    // SPEC 8.2.3, 15.2.3 (PLAN G2447): the stored parts of the contract's Types that the view gives a form, for AddFormPremises, with the node of
    // each position of the form: no position of the whole shows an Origin that only the form of a part names.
    private void AddStoredForms(OriginPremiseEnvironment environment, ReadOnlySpan<BoundType> inputs, BoundType result)
    {
        if (!GivesForms(this.retentionViews.Instantiated))
        {
            return;
        }

        this.retentionReached.Clear();
        foreach (var input in inputs)
        {
            this.AddStoredForm(environment, input, 0);
        }

        this.AddStoredForm(environment, result, 0);
    }

    // AddStoredForms' walk: each part of a Type once, those that a declared Type stores besides, to StorageBound of them in a row.
    private void AddStoredForm(OriginPremiseEnvironment environment, BoundType type, int depth)
    {
        if (type.Kind == BoundTypeKind.Closure)
        {
            type = this.ClosureEnvironment(type);
        }

        if (!type.HasAbstractPart || IsCallable(type) || !this.retentionReached.Add(type))
        {
            return;
        }

        for (var i = 0; i < type.Components.Count; i++)
        {
            this.AddStoredForm(environment, type.Components[i], depth);
        }

        if (!AdtDef.IsStruct(type) && !AdtDef.IsEnum(type))
        {
            return;
        }

        if (depth == StorageBound)
        {
            this.retentionPast.Add((type, this.retentionViews.Instantiated.Cases));
            return;
        }

        var start = this.retentionHeld.Count;
        this.StoredHoldings(type, this.retentionHeld);
        for (var i = start; i < this.retentionHeld.Count; i++)
        {
            if (this.retentionHeld[i] is not { Step: not HoldStep.Loan, Part: { HasAbstractPart: true } part })
            {
                continue;
            }

            var form = this.FormIn(part, this.retentionViews.Instantiated);
            if (form is not null)
            {
                this.retentionStoredParts.Add(part);
                foreach (ref readonly var place in this.Positions(form))
                {
                    if (this.PlaceOrigin(place) is { } origin)
                    {
                        this.PremiseNode(environment, origin);
                    }
                }
            }

            this.AddStoredForm(environment, form ?? part, depth + 1);
        }

        this.retentionHeld.RemoveRange(start, this.retentionHeld.Count - start);
    }
}

/// <summary>What the declared signature of a requirement relates between its names, whatever a call gives (SPEC 15.6.4; <see cref="Binding.WithWays"/>). A name is a Type parameter of its
/// own or a projection of one, by the owned atom of the form that the identities give it; an Origin that each call chooses; or any other, which is fixed, as the call's instance has it.</summary>
internal sealed class DeclaredWays
{
    private readonly Dictionary<BoundOrigin, (bool Kept, HashSet<BoundOrigin> At)> own = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<BoundOrigin, List<int>> leading = new(ReferenceEqualityComparer.Instance); // The parts that each name leads in, by number.
    private readonly List<BoundOrigin[]> takers = new(); // Each part's.
    private readonly Dictionary<BoundOrigin, HashSet<BoundOrigin>> reached = new(ReferenceEqualityComparer.Instance); // From's answers.

    /// <summary>Gets the fixed names of the signature, each with whether it takes a Loan at a place of its own: false for one that the call gives for a parameter as well, where no such place
    /// takes any.</summary>
    internal Dictionary<BoundOrigin, bool> Fixed { get; } = new(ReferenceEqualityComparer.Instance);

    /// <summary>Gets the names that the clauses state, and what the call gives at those that an identity makes a part of a Type of the contract.</summary>
    internal HashSet<BoundOrigin> Stated { get; } = new(ReferenceEqualityComparer.Instance);

    /// <summary>Gets the Origins that stand in what the call gives for the Type parameters, in the caller's view: a form that an identity gives there is no name of the signature.</summary>
    internal HashSet<BoundOrigin> Given { get; } = new(ReferenceEqualityComparer.Instance);

    /// <summary>Gets the names that an identity makes one with another name, by which everything else is written.</summary>
    internal HashSet<BoundOrigin> Aliases { get; } = new(ReferenceEqualityComparer.Instance);

    /// <summary>Gets or sets the number of the callables that the clauses state, the first ones of those that the contract hands.</summary>
    internal int Handed { get; set; }

    /// <summary>Gets whether an Origin of the instance is a name of the signature or of a clause by itself.</summary>
    /// <param name="origin">The Origin.</param>
    /// <returns>Whether it is.</returns>
    internal bool Names(BoundOrigin origin) => this.Fixed.ContainsKey(origin) || this.Stated.Contains(origin);

    /// <summary>Adds what a call gives for a Type parameter at a place outside the Function parts.</summary>
    /// <param name="parameter">The parameter's name.</param>
    /// <param name="kept">Whether something may be kept or given back there.</param>
    /// <param name="at">The Origins that stand there.</param>
    internal void Bring(BoundOrigin parameter, bool kept, List<BoundOrigin> at)
    {
        var known = this.own.GetValueOrDefault(parameter, (false, new(ReferenceEqualityComparer.Instance)));
        known.At.UnionWith(at);
        this.own[parameter] = (known.Kept || kept, known.At);
    }

    /// <summary>Gets the parameters for which a call gives a Type with an Origin.</summary>
    /// <param name="origin">The Origin.</param>
    /// <returns>Their names, each with whether something may be kept or given back at the parameter.</returns>
    internal List<(BoundOrigin Name, bool Kept)> Bringing(BoundOrigin origin) => [.. this.own.Where(x => x.Value.At.Contains(origin)).Select(static x => (x.Key, x.Value.Kept))];

    /// <summary>Adds a part of the signature, or of the contract's graph: a Loan at each of the one names may come to each of the others.</summary>
    /// <param name="leaders">The names that lead.</param>
    /// <param name="takers">Those that take; `static` takes nothing.</param>
    internal void Relate(ReadOnlySpan<BoundOrigin> leaders, ReadOnlySpan<BoundOrigin> takers)
    {
        foreach (var leader in takers.IsEmpty ? [] : leaders)
        {
            (this.leading.TryGetValue(leader, out var parts) ? parts : this.leading[leader] = []).Add(this.takers.Count);
        }

        this.takers.Add(Array.FindAll(takers.ToArray(), static x => x.Kind != OriginKind.Static));
    }

    /// <summary>Gets whether a Loan at one place of a name may come to another place of a name. A value of an own Type parameter moves whole, each place to the same one, so to another place of the
    /// same name it comes by way of a different name alone.</summary>
    /// <param name="from">The name that has the Loan.</param>
    /// <param name="to">The other name, or the same one.</param>
    /// <param name="one">Whether the two are proven to be one place of what the call gives.</param>
    /// <returns>Whether it may.</returns>
    internal bool Leads(BoundOrigin from, BoundOrigin to, bool one)
        => one || !ReferenceEquals(from, to) ? this.From(from).Contains(to) : this.From(from).Any(x => !ReferenceEquals(x, from) && !this.Aliases.Contains(x) && this.From(x).Contains(from));

    /// <summary>Gets the names that a Loan at one may come to, in one part or by several; asked once every part is there.</summary>
    /// <param name="name">The name.</param>
    /// <returns>The names, itself among them.</returns>
    internal HashSet<BoundOrigin> From(BoundOrigin name)
    {
        if (!this.reached.TryGetValue(name, out var names))
        {
            this.reached.Add(name, names = new(ReferenceEqualityComparer.Instance) { name });
            var (open, read) = (new Queue<BoundOrigin>([name]), new HashSet<int>());
            while (open.TryDequeue(out var at))
            {
                foreach (var part in this.leading.GetValueOrDefault(at, []).FindAll(read.Add))
                {
                    Array.ForEach(Array.FindAll(this.takers[part], names.Add), open.Enqueue);
                }
            }
        }

        return names;
    }
}

/// <summary>What the declarations alone say of a call's contract (SPEC 15.6.4, stage 1 of a call's graph; PLAN G3008): its nodes, the Origins
/// at the positions of its inputs and its result, `static` among them, which of them outlives which (<see cref="Proven"/>), and where a Loan at the one
/// may stand at the other after the call, there and by what the Types store (<see cref="Rows"/>).</summary>
internal sealed class ContractFlow
{
    /// <summary>The result, beside the inputs.</summary>
    internal const int Result = -1;

    /// <summary>The graph of a contract whose signature did not form, or is past a storage limit: it has no node.</summary>
    internal static readonly ContractFlow PastStorage = new([], [], new(), [], [], [], []) { State = FlowState.Deep };

    /// <summary>The graph of a contract with more than <see cref="TyCtxt.FlowBound"/> nodes: it has none of them.</summary>
    internal static readonly ContractFlow PastNodes = new([], [], new(), [], [], [], []) { State = FlowState.Limited };

    /// <summary>The graph of a callee without a declaration, which relates nothing: it has no node.</summary>
    internal static readonly ContractFlow None = new([], [], new(), [], [], [], []);

    private readonly BoundType[] types;
    private readonly BoundOrigin[] origins;
    private readonly Dictionary<BoundOrigin, short> index;
    private readonly short[] nodes;
    private readonly bool[] exits;
    private readonly int[] starts;
    private readonly int words;
    private readonly ulong[] told; // Told.
    private readonly (short Input, short Position, bool Many)[] exclusive;
    private readonly List<ulong> unseen = new(); // StatedUnseen.
    private ulong[] proofs; // Proven's rows: `told` where every premise moves a Loan.
    private ulong[] ways; // Rows: `told` where a caller has nothing more to fear.

    /// <summary>Initializes a new instance of the <see cref="ContractFlow"/> class, whose nodes relate to none but themselves.</summary>
    /// <param name="types">The Type of each input, then the result's.</param>
    /// <param name="origins">Each node's Origin.</param>
    /// <param name="index">Each Origin's node.</param>
    /// <param name="nodes">The node at each position of the inputs, then of the result; -1 for none.</param>
    /// <param name="exits">Whether the call may leave a Loan there, for each of them.</param>
    /// <param name="starts">Where each input's positions begin, the result's last, and their number.</param>
    /// <param name="exclusive">The exclusive positions, the inputs' first, in order, and whether each stands more than once (<see cref="OriginPlace.Many"/>).</param>
    internal ContractFlow(
        BoundType[] types, BoundOrigin[] origins, Dictionary<BoundOrigin, short> index, short[] nodes, bool[] exits, int[] starts, (short Input, short Position, bool Many)[] exclusive)
    {
        (this.types, this.origins, this.index, this.nodes, this.exits, this.starts, this.exclusive) = (types, origins, index, nodes, exits, starts, exclusive);
        this.words = (origins.Length + 63) >> 6;
        this.ways = this.told = this.proofs = new ulong[this.words * origins.Length];
        for (var node = 0; node < origins.Length; node++)
        {
            this.Relate(node, node);
        }
    }

    /// <summary>Gets each node's Origin: a placeholder, an Origin of the callee, or an abstract part's owned atom.</summary>
    internal ReadOnlySpan<BoundOrigin> Origins => this.origins;

    /// <summary>Gets the number of inputs.</summary>
    internal int Inputs => Math.Max(this.starts.Length - 2, 0);

    /// <summary>Gets, for each node, those at which a Loan at it may stand by the declarations alone, as a caller must fear it: <see cref="Told"/> and what goes beyond that.</summary>
    internal ReadOnlySpan<ulong> Rows => this.ways;

    /// <summary>Gets the rows that the contract tells an implementation (SPEC 8.6.3): what every caller of it is told, whatever the caller knows besides.</summary>
    internal ReadOnlySpan<ulong> Told => this.told;

    /// <summary>Gets the number of words that an entry of <see cref="StatedUnseen"/> has, three times a bit for each node, and whose it is (<see cref="ParameterOf"/>).</summary>
    internal int GroupWords => (3 * this.words) + 1;

    /// <summary>Gets the number of words that a row of <see cref="Rows"/> has, a bit for each node.</summary>
    internal int Words => this.words;

    /// <summary>Gets what the callables may do that the contract hands its body, or the callee itself but for <see cref="Itself"/>, whose own contract no one knows here (SPEC 15.6.4): entries,
    /// each the nodes of one, its group; the nodes to whose meet a Loan must come, none where these are not known; and the nodes that it comes to then. Which
    /// of the group lead to the meet is decided per call.</summary>
    internal ReadOnlySpan<ulong> StatedUnseen => CollectionsMarshal.AsSpan(this.unseen);

    /// <summary>Gets the function, or the Closure's definition, whose contract it is; null for a Function value's.</summary>
    internal BindingSymbol? Callee { get; init; }

    /// <summary>Gets or sets the callables that the contract hands its body, as its Types name them, those whose own contract is known apart, with the
    /// reading they are in, until they are asked for (<see cref="TyCtxt.Handed(ContractFlow)"/>).</summary>
    internal ((Binding.HandedCallable Callable, CallableFlow Places)[] Known, (Binding.HandedCallable Callable, CallableFlow Places)[] Unseen, Binding.RetentionView View)? Unread { get; set; }

    /// <summary>Gets or sets the same, once asked for.</summary>
    internal HandedCall[] Handed { get; set; } = [];

    /// <summary>Gets the Subst the contract is read under, whose arguments stand for the abstract parts that its body names; null for none.</summary>
    internal Subst? Instance { get; init; }

    /// <summary>Gets the nested definition whose body forms the graph (<see cref="Mir.MirFormed"/>); null for a contract.</summary>
    internal BindingSymbol? Former { get; init; }

    /// <summary>Gets the nested callables that a body has, of the graph of what that body forms (<see cref="Mir.MirFormed"/>); none of a contract.</summary>
    internal NestedCallable[] Named { get; init; } = [];

    /// <summary>Gets the Types that the requirement's own clauses name, in the terms of the nodes (<see cref="Binding.ClauseTypes"/>); none of any other contract.</summary>
    internal BoundType[] Clauses { get; init; } = [];

    /// <summary>Gets or sets what a requirement itself, whose body no one sees, shows by its signature; null for one whose clauses hand what is not known, and for any other contract.
    /// It is no entry of <see cref="StatedUnseen"/>: what its body does leads nothing to where a callable takes it (<see cref="AddItself"/>).</summary>
    internal CallableFlow? Itself { get; set; }

    /// <summary>Gets or sets where its clauses meet that body, each by an Origin that a call of it chooses (<see cref="HandedPlace.Through"/>).</summary>
    internal HandedPlace[] ClausePlaces { get; set; } = [];

    /// <summary>Gets the number of nodes that the contract's own Types show, the first ones; each other one is of an Origin that only a handed callable names.</summary>
    internal int Shown { get; init; }

    /// <summary>Gets the meets at which its Types store a part.</summary>
    internal StoredMeet[] Meets { get; init; } = [];

    /// <summary>Gets or sets what the graph is worth.</summary>
    internal FlowState State { get; set; }

    /// <summary>Gets the number by which an entry of <see cref="StatedUnseen"/> says that a value of a Type parameter does it (<see cref="Tells"/>).</summary>
    /// <param name="callable">The Type of the callable, with the layers that it is called through.</param>
    /// <returns>The number; 0 for any other Type.</returns>
    internal static ulong ParameterOf(BoundType? callable) => Binding.CallableCore(callable) is { Kind: BoundTypeKind.Parameter } parameter ? (ulong)parameter.Id + 1 : 0;

    /// <summary>Adds an entry to a list of them (<see cref="StatedUnseen"/>), unless it brings no node to another, or one of the list says as much.</summary>
    /// <param name="groups">The entries, one after another.</param>
    /// <param name="group">The entry.</param>
    /// <returns>Whether it was added.</returns>
    internal static bool AddGroup(List<ulong> groups, ReadOnlySpan<ulong> group)
    {
        var words = group.Length / 3;
        var (from, to, all) = (0, 0, 0);
        for (var word = 0; word < words; word++)
        {
            from += BitOperations.PopCount(group[word]);
            to += BitOperations.PopCount(group[(2 * words) + word]);
            all += BitOperations.PopCount(group[word] | group[(2 * words) + word]);
        }

        if (from == 0 || to == 0 || all < 2)
        {
            return false;
        }

        for (var start = 0; start < groups.Count; start += group.Length)
        {
            var has = CollectionsMarshal.AsSpan(groups).Slice(start, group.Length);
            var word = 0;
            while (word < group.Length && (word / words is 1 or 3 ? group[word] == has[word] : (group[word] & ~has[word]) == 0))
            {
                word++;
            }

            if (word == group.Length)
            {
                return false;
            }
        }

        groups.AddRange(group);
        return true;
    }

    /// <summary>Closes the rows of a graph: what one node leads to, each that leads to it does.</summary>
    /// <param name="rows">The rows, one after another, a bit for each node.</param>
    /// <param name="count">The number of nodes.</param>
    internal static void Close(Span<ulong> rows, int count)
    {
        var words = (count + 63) >> 6;
        for (var by = 0; by < count; by++)
        {
            var word = by >> 6;
            var bit = 1UL << by;
            var through = rows.Slice(by * words, words);
            for (var from = 0; from < count; from++)
            {
                if (from != by && (rows[(from * words) + word] & bit) != 0)
                {
                    var row = rows.Slice(from * words, words);
                    for (var i = 0; i < words; i++)
                    {
                        row[i] |= through[i];
                    }
                }
            }
        }
    }

    /// <summary>Gets whether an entry of what a nested body forms counts for its readers: not where a value of the definition's own Type parameter does it, for the definition's contract hands its body
    /// that callable, and says what it does with the one that each use gives (SPEC 15.6.4).</summary>
    /// <param name="by">Whose the entry is (<see cref="ParameterOf"/>).</param>
    /// <returns>Whether it does.</returns>
    internal bool Tells(ulong by) => by == 0 || this.Former?.Schema?.GenericSlots.Any(x => ParameterOf(x.Symbol.Type) == by) != true;

    /// <summary>Gets the Type of an input, or the result's; none for a graph without nodes that is past a limit.</summary>
    /// <param name="input">The input, or <see cref="Result"/>.</param>
    /// <returns>The Type, in the terms of the nodes.</returns>
    internal BoundType Type(int input) => this.types[this.Run(input)];

    /// <summary>Gets an Origin's node.</summary>
    /// <param name="origin">The Origin.</param>
    /// <returns>The node, or -1.</returns>
    internal int Node(BoundOrigin origin) => this.index.TryGetValue(origin.Content, out var node) ? node : -1;

    /// <summary>Gets whether the contract's own Types show an Origin (<see cref="Shown"/>).</summary>
    /// <param name="origin">The Origin.</param>
    /// <returns>Whether one of them does.</returns>
    internal bool Shows(BoundOrigin origin) => this.Node(origin) is >= 0 and var node && node < this.Shown;

    /// <summary>Gets the node at each position of an input's Type or the result's, in <see cref="Binding.Positions"/>' order.</summary>
    /// <param name="input">The input, a Closure's or a bounded value's call receiver the first; <see cref="Result"/> for the result.</param>
    /// <returns>The nodes; -1 where the Type names no Origin, so that no Loan stands there. None for a graph without
    /// nodes (<see cref="PastStorage"/>, <see cref="PastNodes"/>), whose <see cref="State"/> its reader asks first.</returns>
    internal ReadOnlySpan<short> Nodes(int input)
    {
        if (this.starts.Length == 0)
        {
            return [];
        }

        var run = this.Run(input);
        return this.nodes.AsSpan(this.starts[run]..this.starts[run + 1]);
    }

    /// <summary>Gets whether a call may leave a Loan at a position (SPEC 15.6.4): each one of the result, and of an input an exclusive one that a
    /// write through the input reaches (<see cref="OriginPlace.Takes"/>), but for a hidden part that is Copy in a value that the callee has a copy of
    /// (<see cref="TyCtxt.CopyFacts.Copied"/>). What the callee's operation or body stores is not asked: an Array's `append`
    /// makes its value's Origins the elements', so the value has their Loans too.</summary>
    /// <param name="input">The input, or <see cref="Result"/>.</param>
    /// <param name="position">The position in its Type.</param>
    /// <returns>Whether it may.</returns>
    internal bool Exit(int input, int position) => this.exits[this.starts[this.Run(input)] + position];

    /// <summary>Gets whether a call may bring a Loan to a node. A named Origin gets what the relations of the call lead there, past a shared layer too (SPEC 15.6.4), and the body that owns it decides; a hidden part
    /// only what the call may leave in a value of it: at one of its positions (<see cref="Exit"/>), or, where the Types of the contract do not show it, by its name.</summary>
    /// <param name="node">The node.</param>
    /// <returns>Whether it may.</returns>
    internal bool Leaves(int node)
    {
        var stands = false;
        for (var i = 0; i < this.nodes.Length; i++)
        {
            if (this.nodes[i] == node && this.exits[i])
            {
                return true;
            }

            stands |= this.nodes[i] == node;
        }

        return !stands || this.Origins[node].OwnedType is null;
    }

    /// <summary>Gets whether the declarations, or the relations of the nested body that forms the graph, prove that one node outlives another; each does itself. A Loan at the first may then stand at
    /// the second by the declarations, which is not all that <see cref="Rows"/> say; by a nested body's relations alone it does not.</summary>
    /// <param name="from">The node that outlives.</param>
    /// <param name="to">The node outlived.</param>
    /// <returns>Whether they do.</returns>
    internal bool Proven(int from, int to) => this.Has(this.proofs, from, to);

    /// <summary>Gets whether an edge is one that a stored meet gives back to a slot of it (<see cref="Meets"/>).</summary>
    /// <param name="from">The node it begins at.</param>
    /// <param name="to">The node it ends at.</param>
    /// <returns>Whether it is.</returns>
    internal bool GivesBack(int from, int to)
    {
        var back = false;
        foreach (var meet in this.Meets)
        {
            back |= meet.Node == from && Array.IndexOf(meet.Slots, (short)to) >= 0;
        }

        return back;
    }

    /// <summary>Gets whether a graph's rows have an edge.</summary>
    /// <param name="rows">The rows, in the form of <see cref="Rows"/>.</param>
    /// <param name="from">The node it begins at.</param>
    /// <param name="to">The node it ends at.</param>
    /// <returns>Whether they have it.</returns>
    internal bool Has(ReadOnlySpan<ulong> rows, int from, int to) => (rows[(from * this.words) + (to >> 6)] & (1UL << to)) != 0;

    /// <summary>Relates one node to another: a Loan at it may stand at the other, and it outlives the other, unless <see cref="Prove"/> says what does.</summary>
    /// <param name="from">The node with the Loan.</param>
    /// <param name="to">The other node.</param>
    internal void Relate(int from, int to) => this.ways[(from * this.words) + (to >> 6)] |= 1UL << to;

    /// <summary>Closes <see cref="Rows"/> over what was related since the premises were.</summary>
    internal void Close() => Close(this.ways, this.origins.Length);

    /// <summary>Gets rows with what the entries of a list lead to, whatever a call decides of them (<see cref="StatedUnseen"/>), closed.</summary>
    /// <param name="rows">The rows, in the form of <see cref="Rows"/>, which stay as they are.</param>
    /// <param name="groups">The entries, one after another.</param>
    /// <returns>The rows with them.</returns>
    internal ulong[] Closed(ReadOnlySpan<ulong> rows, ReadOnlySpan<ulong> groups)
    {
        var closed = rows.ToArray();
        for (var start = 0; start < groups.Length; start += this.GroupWords)
        {
            for (var node = 0; node < this.origins.Length; node++)
            {
                for (var i = 0; (groups[start + (node >> 6)] & (1UL << node)) != 0 && i < this.words; i++)
                {
                    closed[(node * this.words) + i] |= groups[start + (2 * this.words) + i];
                }
            }
        }

        Close(closed, this.origins.Length);
        return closed;
    }

    /// <summary>Says that one node outlives another, of a graph with a premise that moves nothing: every such pair is said so then, a node and itself too.</summary>
    /// <param name="from">The node that outlives.</param>
    /// <param name="to">The node outlived.</param>
    internal void Prove(int from, int to)
    {
        this.proofs = ReferenceEquals(this.proofs, this.told) ? new ulong[this.told.Length] : this.proofs;
        this.proofs[(from * this.words) + (to >> 6)] |= 1UL << to;
    }

    /// <summary>Gets or sets the projections by which a caller fears more than <see cref="Told"/>, as the graph names them: a call whose body proves one of them Owned has a graph without it.</summary>
    internal BoundType[] Held { get; set; } = [];

    /// <summary>Ends what the contract tells an implementation (<see cref="Told"/>), and with it what is proven: what is related from here on is what a caller must fear beyond that,
    /// in <see cref="Rows"/> alone.</summary>
    internal void EndTold() => this.ways = [.. this.told];

    /// <summary>Gets or sets the rows by which a clause leads from one node to another (<see cref="HandedPlace.Through"/>): those of the declarations without
    /// what evidence owes; null for a contract whose clauses name no Type.</summary>
    internal ulong[]? Links { get; set; }

    /// <summary>Relates one node to another in <see cref="Links"/>.</summary>
    /// <param name="from">The node that outlives.</param>
    /// <param name="to">The node outlived.</param>
    internal void Link(int from, int to) => this.Links![(from * this.words) + (to >> 6)] |= 1UL << to;

    /// <summary>Adds what a callable may do whose own contract is not known (<see cref="StatedUnseen"/>), where each node of its group takes what leads to it.</summary>
    /// <param name="nodes">Its group.</param>
    internal void AddUnseen(short[] nodes) => Array.ForEach(nodes, node => this.AddUnseen(nodes, [node], [node]));

    /// <summary>Adds what a callable may do whose own contract is not known (<see cref="StatedUnseen"/>).</summary>
    /// <param name="nodes">Its group.</param>
    /// <param name="above">The nodes to whose meet a Loan must come.</param>
    /// <param name="into">The nodes that it comes to then.</param>
    internal void AddUnseen(ReadOnlySpan<short> nodes, ReadOnlySpan<short> above, ReadOnlySpan<short> into) => AddGroup(this.unseen, this.GroupOf(nodes, above, into));

    /// <summary>Adds what a callable may do by one of its takers (<see cref="StatedUnseen"/>), the requirement itself left out (<see cref="Itself"/>).</summary>
    /// <param name="callable">The callable.</param>
    /// <param name="above">The nodes to whose meet a Loan must come.</param>
    /// <param name="into">The nodes that it comes to then.</param>
    internal void AddUnseen(in CallableFlow callable, ReadOnlySpan<short> above, ReadOnlySpan<short> into)
    {
        if (!ReferenceEquals(callable.Takers, this.Itself?.Takers))
        {
            AddGroup(this.unseen, this.GroupOf(callable.Nodes, above, into, callable.By));
        }
    }

    /// <summary>Adds what a requirement itself may do, whose body no one sees (<see cref="Itself"/>): it takes what its signature gives it and what comes from there to where its clauses meet the
    /// body, and leaves at each Origin that a call chooses what it can bring to where one leads to it (<see cref="ClausePlaces"/>).</summary>
    /// <param name="groups">What receives it, in the form of <see cref="StatedUnseen"/>.</param>
    /// <param name="links">Whether a clause leads from the one node to the other.</param>
    /// <returns>Whether an entry was added.</returns>
    internal bool AddItself(List<ulong> groups, Func<int, int, bool> links)
    {
        var changed = false;
        if (this.Itself is { } own)
        {
            var nodes = own.Nodes.Union(this.ClausePlaces.Where(x => x.Given && links(x.Through, x.Own)).Select(static x => x.Node)).ToArray();
            foreach (var (above, into) in own.Takers.Concat(this.ClausePlaces.Where(x => x.Taken && links(x.Own, x.Through)).Select(static x => (new[] { x.Node }, new[] { x.Through }))).ToArray())
            {
                changed |= AddGroup(groups, this.GroupOf(nodes, above, into));
            }
        }

        return changed;
    }

    /// <summary>Gets an entry of <see cref="StatedUnseen"/>.</summary>
    /// <param name="nodes">Its group.</param>
    /// <param name="above">The nodes to whose meet a Loan must come.</param>
    /// <param name="into">The nodes that it comes to then.</param>
    /// <param name="by">Whose it is (<see cref="ParameterOf"/>).</param>
    /// <returns>The entry.</returns>
    internal ulong[] GroupOf(ReadOnlySpan<short> nodes, ReadOnlySpan<short> above, ReadOnlySpan<short> into, ulong by = 0)
    {
        var group = new ulong[this.GroupWords];
        group[^1] = by;
        Fill(nodes, group);
        Fill(above, group.AsSpan(this.words));
        Fill(into, group.AsSpan(2 * this.words));
        return group;

        static void Fill(ReadOnlySpan<short> nodes, Span<ulong> bits)
        {
            foreach (var node in nodes)
            {
                bits[node >> 6] |= 1UL << node;
            }
        }
    }

    /// <summary>Finds the relations of a call that last (SPEC 15.6): each edge of its graph from one exclusive position of an input or of the result
    /// to another one that is an exit (<see cref="Exit"/>): what stands at the first goes there at the call, and what enters it later goes there too.
    /// Two places that it makes equal are a pair each way, and a position that stands at two places
    /// (<see cref="OriginPlace.Many"/>) is a pair with itself. At a covariant position the call has a value or a Borrow of its own, so nothing
    /// lasts there.</summary>
    /// <param name="rows">Where a Loan may go by the whole graph, closed, in the form of <see cref="Rows"/>.</param>
    /// <param name="ties">What receives the pairs, each once.</param>
    internal void Tie(ReadOnlySpan<ulong> rows, List<FlowTie> ties)
    {
        foreach (var (input, position, many) in this.exclusive)
        {
            foreach (var (other, at, _) in this.exclusive)
            {
                if (this.Exit(other, at) && (many || (input, position) != (other, at)) && this.Nodes(input)[position] is >= 0 and var from && this.Nodes(other)[at] is >= 0 and var to && this.Has(rows, from, to))
                {
                    ties.Add(new(input, position, other, at));
                }
            }
        }
    }

    private int Run(int input) => input < 0 ? this.Inputs : input;
}
