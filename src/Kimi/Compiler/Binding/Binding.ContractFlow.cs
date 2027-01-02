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
internal readonly record struct HandedPlace(short Node, short Own, bool Given, bool Taken)
{
    /// <summary>Gets a value indicating whether the two meet at a name, one Origin in both (<see cref="Mir.MirContracts"/>): a relation goes both ways there, also where nothing is taken.</summary>
    internal bool IsName { get; init; }
}

/// <summary>A callable that a contract hands its body, one more call whose own contract is known (SPEC 15.6.4).</summary>
/// <param name="Contract">What the declarations say of the callable's contract.</param>
/// <param name="Places">Where the two meet.</param>
/// <param name="Failed">The pairs of the callable's nodes whose relation fails at the call and passes no Loan there (SPEC 15.6.5); a relation that
/// the callable's contract has through a third node is not among them.</param>
/// <param name="By">The Type parameter whose value is called (<see cref="ContractFlow.ParameterOf"/>); 0 for any other callable.</param>
/// <param name="Names">In a nested body, for each node of the contract the node of the name that the call gives it, at which it is asked, or -1 (<see cref="Mir.MirFormed"/>); null for any other call.</param>
internal readonly record struct HandedCall(ContractFlow Contract, HandedPlace[] Places, (short From, short To)[] Failed, ulong By = 0, short[]? Names = null);

/// <summary>A meet at which a declared Type of a contract stores a part (SPEC 15.6): no position of the whole shows it, so a Loan that enters there enters
/// each slot of the Type that the part stands at.</summary>
/// <param name="Node">The meet's node.</param>
/// <param name="Slots">The slots' nodes, two or more.</param>
internal readonly record struct StoredMeet(short Node, short[] Slots);

/// <summary>A nested callable that a body has (<see cref="ContractFlow.Named"/>).</summary>
/// <param name="Definition">The nested function, or the Closure's definition.</param>
/// <param name="Type">A Type of the Closure, as the body has it; null for a nested function.</param>
/// <param name="Environment">What that Type stands for in the Closure's body (<see cref="TyCtxt.ClosureEnvironment"/>); null for a nested function, or past a limit.</param>
/// <param name="Holder">The local whose Type has it, of a graph of what a body forms; 0 for none.</param>
internal readonly record struct NestedCallable(BindingSymbol Definition, BoundType? Type, BoundType? Environment, int Holder = 0);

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
// names has a node besides: two of them may relate the contract's through it, and so may two of a Type argument that no input and no result has. So has each name of the calling body that a given callable's own Type
// writes, a node of that callable alone (NamesGiven): what it is given there may stand at another Origin that the signature asked for has. So has a
// hidden part that names an Origin which the callable chooses, at some choice of it (ChoiceOf): what the part outlives there is told by its node alone.
// A name that a nested callable has of the bodies around it has none: the callable's own row says by number what is asked at it (HandedCall.Names).
// The names of an abstract Type, its content and its Origins, are a group (AbstractNames): no requirement of a Contract is read for it.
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

    internal ContractFlow FormContract(
        FunctionKoto? callee, ReadOnlySpan<BoundType> inputs, BoundType result, Subst? types, BoundType? held, ReadOnlySpan<HandedCallable> handed, RetentionView view, ReadOnlySpan<BoundType> written)
    {
        var atoms = new HashSet<BoundOrigin>(ReferenceEqualityComparer.Instance); // Each abstract Type's own that stands for a content that another one is the node of.
        var (index, origins, nodes, starts) = (new Dictionary<(BoundOrigin Origin, int Holder), short>(), new List<BoundOrigin>(), new List<short>(), new int[inputs.Length + 2]);
        var (exclusive, exits, symbol) = (new List<(short Input, short Position, bool Many)>(), new List<bool>(), callee is null ? null : HirTables.Symbol(callee));
        var (meets, unread) = (new List<StoredMeet>(), false);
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
                nodes.Add(place.Origin is { } outer ? Atom(outer, adds: true) : this.PlaceOrigin(place) is { } origin ? Node(origin, adds: true) : (short)-1);
            }

            starts[i + 1] = nodes.Count;
            if (exits.IndexOf(true, starts[i]) >= 0)
            {
                this.AddStoredMeets(type, origin => Node(origin, adds: true), meets);
            }
        }

        // SPEC 15.6.4: each name of a body around that a nested callable's own clauses give its Types or relate is one of its contract: what stands at one stands at the other by them alone.
        (callee is not null && this.types.IsNested(symbol!) ? this.NamedInClauses(callee, symbol!, view) : []).ForEach(x => Node(x, adds: true));
        var shown = origins.Count;
        var callables = Array.ConvertAll(handed.ToArray(), callable => this.CallableNodes(callable, Node, shown, meets, copies, view));
        var groups = this.AbstractNames(callee, types, written, view).ConvertAll(x => x.Select(y => Node(y, adds: true)).Distinct().ToArray());
        written.ToArray().SelectMany(this.NamesOf).ToList().ForEach(x => Node(x, adds: true)); // In a Type argument alone too: the proof of `T is Fresh<X>` relates what T has to what `x: X` has.
        var related = origins.Count; // By these declarations: what those around a handed callable state of its names is no part of the contract (SPEC 15.6.4), so its own alone relates them.
        var given = Array.ConvertAll(handed.ToArray(), callable => Array.ConvertAll(callable.Row == HandedRow.Visible ? this.NamesGiven(CallableCore(callable.Instance)!, view) : [], Name));
        if (origins.Count > TyCtxt.FlowBound)
        {
            return ContractFlow.PastNodes;
        }

        var flow = new ContractFlow([.. inputs, result], [.. origins], index, [.. nodes], [.. exits], starts, [.. exclusive]) { Callee = symbol, Instance = types, Shown = shown, Meets = [.. meets] };
        if (origins.Count < 2)
        {
            return flow; // One node relates to itself alone: no premise and no callable is asked.
        }

        var known = new List<(HandedCallable Callable, CallableFlow Places)>();
        var unseen = new List<(HandedCallable Callable, CallableFlow Places)>();
        for (var i = 0; i < callables.Length; i++)
        {
            if (callables[i].Nodes.Length >= 2 && handed[i].Row == HandedRow.Erased)
            {
                callables[i].Takers.ForEach(taker => flow.AddUnseen(callables[i], taker.Above, taker.Into));
                unseen.Add((handed[i], callables[i]));
            }
            else if (callables[i].Nodes.Length >= 2)
            {
                known.Add((handed[i] with { Given = given[i] }, callables[i]));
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
            var end = this.PremiseNode(environment, BoundOrigin.Static);

            environment.Nested = symbol is null || this.types.IsNested(symbol);
            this.AddStoredForms(environment, inputs, result);

            // SPEC 15.3.4, 15.6.1: a nested signature's result is judged where it occurs and is no premise: it holds by the inputs', or passes nothing.
            this.OwnPremises(environment, callee, inputs, callee is null ? null : result, types?.Declaring);
            this.AddClausePremises(environment, callee is null ? null : use, types);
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
            for (var edge = 0; edge < environment.Closure.EdgeCount; edge++)
            {
                // SPEC 15.2.3 (rule R, T1): what a projection that is placed at `static` stores is no Borrow at any Origin it names, so none of them is placed there with it.
                if (environment.Closure.Origin(environment.Closure.Edge(edge).Shorter) is not { Kind: OriginKind.Static })
                {
                    this.AddOwnedPart(environment, edge);
                }
            }

            ReadRegions(0);
            var before = environment.Closure.NodeCount;
            this.AddProjectionNames(environment, [.. inputs, result], view);
            ReadRegions(before);

            // SPEC 15.6.4: a call that may leave no Loan anywhere rests on no part past the bound and on no form left undecided. What a known Self's
            // projection holds may be such a place itself, and no exit shows it (unread).
            var keeps = exits.Contains(true);
            var deep = keeps && (this.AnyCarries(this.retentionPast) || this.retentionLimit);
            flow.State = unread || (keeps && this.retentionUnsupported) ? FlowState.Limited : deep ? FlowState.Deep : FlowState.Whole;
            environment.Closure.Close(end, -1, new(BorrowPattern.All), default);
            at.RemoveAll(x => environment.Closure.Origin(x.Premise) is { } atom && atoms.Contains(atom) && environment.Closure.Reached(x.Premise)); // What is Owned has no content (SPEC 15.6.4): it gives that of its root nothing.
            this.Relate(environment.Closure, at, flow);
            return flow;
        }
        finally
        {
            this.EndRetention(environment);
        }

        // SPEC 15.6.4, 15.6.5: that a nested body reads a region and its candidate as one is a premise of that body; what it brings from the one to the other it forms (Mir.MirFormed).
        void ReadRegions(int from)
        {
            for (var node = from; node < environment.Closure.NodeCount && (symbol is null || !this.types.IsNested(symbol)); node++)
            {
                this.AddRegionMeet(environment, environment.Closure.Origin(node));
            }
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
            return Atom(origin.Content, adds);
        }

        // A projection's atom that stands as an Origin is no content: it may be each Origin that the projection names (AddProjectionNames).
        short Atom(BoundOrigin origin, bool adds)
        {
            if (!index.TryGetValue((origin, 0), out var node))
            {
                if (!adds)
                {
                    return -1;
                }

                index.Add((origin, 0), node = (short)Math.Min(origins.Count, short.MaxValue));
                origins.Add(origin);
            }

            return node;
        }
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

    // An Origin that a callee declares, as a call's Subst gives it.
    internal BoundOrigin InstanceOrigin(BoundOrigin origin, Subst subst) => this.Substitute(origin, this.SubstitutionOf(subst));

    // A part of a contract's graph with the Origins that a call has at its numbers and for the callee's own (TyCtxt.OriginBehind; null: none).
    internal BoundType PartAtCall(BoundType part, Subst? subst)
    {
        var image = new CallImage(this, subst);
        return image.Part(part, OriginVariance.Covariant);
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

    // SPEC 15.6.4, what a call passes on (the third case): the names that may hold a borrow of one another where nothing shows what an abstract Type is: those of each one in the callee's Types as the
    // call instantiates them (`written`: its inputs, its result and each Type argument; and what its Constraints name), with those of the form that the premises of the asking body give it; and those of each Constraint of the callee that a premise of that body proves, for its
    // subject is abstract at the call, `Self is C<..>` of a requirement whose body the call does not see among them. Which of them lead to which the asking body decides at each call (MirOrigins.Reaches).
    internal List<List<BoundOrigin>> AbstractNames(FunctionKoto? callee, Subst? types, ReadOnlySpan<BoundType> written, RetentionView view)
    {
        var groups = new List<List<BoundOrigin>>();
        foreach (var type in written)
        {
            groups.AddRange(this.AbstractNames(type, view));
        }

        if (callee is { IsRequirement: true } && types is { Self: { HasAbstractPart: true } self, Declaring: { } reference })
        {
            Add(this.PremiseNames(self, reference, identity: false));
        }

        var nested = callee is not null && this.types.IsNested(HirTables.Symbol(callee)!);
        for (var scope = callee is null ? null : this.ConstraintScope(callee); scope is not null && (!nested || ReferenceEquals(scope.Owner, callee)); scope = scope.Parent)
        {
            foreach (var fact in scope.Constraints?.Facts ?? [])
            {
                if (RequiredBy(fact) is not { } required || Form(scope.Constraints!.StatedSubject(fact)) is not { } subject || Form(scope.Constraints.Stated(required)) is not { } asked)
                {
                    continue;
                }

                groups.AddRange(this.AbstractNames(fact.Kind, subject, asked, view));
                if (fact.Kind != ConstraintKind.Callable && (subject.IsAbstractType || (fact.Kind == ConstraintKind.TypeIdentity && asked.IsAbstractType)))
                {
                    Add(this.PremiseNames(subject, asked, fact.Kind == ConstraintKind.TypeIdentity));
                }
            }
        }

        return groups;

        // A known Self's projection in the form that it has in the signature (InView).
        BoundType? Form(BoundType type) => this.Instantiated(type, types) is { } form ? this.KnownForm(form, view.Premises!) : null;

        void Add(List<BoundOrigin> names)
        {
            if (names.Count > 1)
            {
                groups.Add(names);
            }
        }
    }

    // SPEC 15.6.4, the names of a Type: the Origins that it writes, in the signatures of its Function parts and behind a raw layer too, and the content of each Type parameter in it; of an
    // unresolved projection also those of its Contract reference. No name is what each use chooses, a family's parameter or `static`.
    internal IEnumerable<BoundOrigin> NamesOf(BoundType type)
        => this.StatedNames(type).SelectMany(x => x.Projection is { } projection ? this.NamesOf(projection) : [x.Content])
            .Where(x => x is { IsPerCall: false, Kind: not OriginKind.Static } && !this.NamesFamilyParameter(x));

    // The same as the Type states them: another projection in it, also as the atom that stands at an Origin of it (PairOuterImage), is one of them and has its own. And with what is no name to whoever
    // uses the Type: in the body of a Closure what a call of it chooses stands for one Origin.
    internal IEnumerable<BoundOrigin> StatedNames(BoundType type)
        => this.IdentityOrigins(type).SelectMany(x => !ReferenceEquals(x.OwnedType, type) ? [x] : x.Projection is { } projection ? [x.Content, .. this.StatedNames(projection.Components[1])] : (BoundOrigin[])[x.Content]);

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

    // The closure of the edges between the nodes `at`, into the graph's rows. One content is the node of several atoms.
    private void Relate(OriginPremiseClosure closure, List<(int Premise, short Node)> at, ContractFlow flow)
    {
        foreach (var (premise, to) in at)
        {
            closure.Close(premise, -1, new(BorrowPattern.All), default);
            foreach (var (longer, from) in at)
            {
                if (closure.Reached(longer))
                {
                    flow.Relate(from, to);
                }
            }
        }

        flow.Close();
    }

    // The groups of the abstract Types that stand in a Type: the names of each, with those of the form that the premises of the asking body give it. A projection at a known Self is the Type that its
    // declaration states (KnownForm), no abstract one.
    private List<List<BoundOrigin>> AbstractNames(BoundType type, RetentionView view)
    {
        var groups = new List<List<BoundOrigin>>();
        foreach (var place in this.Positions(this.KnownForm(type, view.Premises!)).ToArray())
        {
            if (place.Hidden is { } hidden)
            {
                var every = this.AtEvery(hidden);
                groups.Add(this.PremiseNames(ReferenceEquals(this.InView(every, view), every) ? hidden : every, this.InView(hidden, view), identity: true));
            }
        }

        return groups.FindAll(static x => x.Count > 1);
    }

    // The same of the Types that a condition names: a Contract reference and a signature stand for no value, their parts do.
    private List<List<BoundOrigin>> AbstractNames(ConstraintKind kind, BoundType subject, BoundType required, RetentionView view)
        => ((BoundType[])[subject, .. kind == ConstraintKind.TypeIdentity ? [required] : (BoundType[])required.Components]).SelectMany(x => this.AbstractNames(x, view)).ToList();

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

    // SPEC 15.6.4, 15.2.3: an unresolved projection has the names of its Origin arguments and of its Contract reference beside its content: where it outlives an Origin, each of them does.
    // And each of them may be the outer Origin that it has where it is a borrow, which a pair names (PairOuterImage; PLAN G4115): what stands at one may stand there.
    private void AddProjectionNames(OriginPremiseEnvironment environment, BoundType[] stated, RetentionView view)
    {
        var (closure, edges) = (environment.Closure, environment.Closure.EdgeCount);
        foreach (var type in stated)
        {
            foreach (var place in this.Positions(type).ToArray())
            {
                foreach (var name in place.Origin?.Projection is { } projection ? this.PremiseNames(projection, this.InView(projection, view), identity: true) : [])
                {
                    AddPremiseEdge(closure, this.PremiseNode(environment, name), this.PremiseNode(environment, place.Origin!), OriginPremiseRule.Associated, RegionCases.Every);
                }
            }
        }

        for (var edge = 0; edge < edges; edge++)
        {
            var (_, shorter, rule, cases) = closure.Edge(edge);
            for (var link = closure.Origin(shorter) is { Kind: OriginKind.Static } ? null : this.StoredProjection(environment, edge); link is { Kind: BoundTypeKind.AssociatedProjection }; link = link.Components[0])
            {
                foreach (var name in (BoundOrigin[])[.. link.OriginArguments, .. this.NamesOf(link.Components[1])])
                {
                    AddPremiseEdge(closure, this.PremiseNode(environment, name), shorter, rule, new(cases.Fixed));
                }
            }
        }
    }

    private struct CallImage(Binding binding, Subst? subst) : IPartRewrite
    {
        public readonly BoundOrigin Origin(BoundOrigin origin, OriginVariance row, int place = -1)
            => subst is null || origin.Operands.Count > 0 ? origin : binding.types.OriginBehind(origin, (null, subst)) ?? origin;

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
    // and what a function item gives its function, each place's own. What the signature asked for has there may be another Origin, which outlives it. A Closure's stand in its Type, or by number in its row (Numbers).
    private BoundOrigin[] NamesGiven(BoundType callable, RetentionView view)
        => callable.Kind == BoundTypeKind.Function ? Unchosen(this.CallableOrigins(this.InView(callable, view)).Distinct(), this.Binders([callable])) : Unchosen(this.types.GivenByItem(callable, view.Cases), []);

    // SPEC 15.6.4: the names of the bodies around a nested callable that its own clauses have.
    private List<BoundOrigin> NamedInClauses(FunctionKoto function, BindingSymbol definition, RetentionView view)
    {
        var types = this.StatedClauses(definition).SelectMany(static x => new[] { x.Subject, x.Required });
        var relations = this.StatedClauses(function) is { } stated ? stated.Relations.ToArray() : [];
        return [.. types.SelectMany(x => this.IdentityOrigins(this.InView(x, view))).Concat(relations.SelectMany(static x => new[] { x.Longer, x.Shorter }))
            .Where(x => x.OwnedType is null && this.types.IsAround(x, definition))];
    }

    // What binds the Origins that a call of a Function part of the Types chooses.
    private IEnumerable<Koto?> Binders(BoundType[] types) => types.SelectMany(type => this.types.HandedCallables(type, out _).ToArray()).Select(static x => x.Binder);

    // SPEC 15.6.4, a body that the call does not see: the nodes of a callable's whole signature, the signatures inside it included, without the
    // Origins that it quantifies itself: those that it chooses per call. An
    // Origin of it that is no node becomes one; an abstract part that names a per-call Origin does at some choice (ChoiceOf), unless the contract's own
    // Types name that very part, one of its first `shown` nodes: it is the callable's. What the body gives the callable may have a part at a meet too.
    // Takers: where a Loan may be left. SPEC 15.6: the environment of a Function Type is Owned (7.7.4), so its signature is no place of its own, and what
    // it takes comes out again only by its result or by what it may write; what a callable inside the signature gives goes to the function called and is
    // neither. Any other callable may keep what it is given, but nothing past a shared layer, nor in a Function value: no storage has what its signature
    // alone names (OriginPlace.Held). Of a value that is Copy it is given a copy (`copies`), whose hidden part comes back to no one. At a meet that a Type
    // stores a part at it takes where it does at a slot of the meet, for the part stands where the slots do; the slot may be such a meet itself, of the part
    // around it. A signature past the position limit shows no place, so each node takes what any has.
    private CallableFlow CallableNodes(HandedCallable callable, Func<BoundOrigin, bool, short> node, int shown, List<StoredMeet> meets, TyCtxt.CopyFacts copies, RetentionView view)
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
                    var at = Stated(origin);
                    var kept = !inner && (i == inputs.Length || !copies.Copied(place));
                    var leaves = kept && Leaves(place, i == inputs.Length);
                    var taken = leaves || (keeps && kept && Keeps(place, i == inputs.Length));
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

        takers.AddRange(past ? [([], [.. nodes])] : []);
        return new([.. nodes], takers, chosen, ContractFlow.ParameterOf(callable.Instance));

        short Shown(BoundOrigin origin, Koto? inner)
            => node(origin, false) is >= 0 and var own && own < shown ? own : node(this.ChoiceOf(origin, callable.Binder, inner), true);
    }

    // The kind and the two Types of each clause of a member's own that requires one, as its declaration states them, and of each identity that the Contract of one supplies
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
    private readonly Dictionary<(BoundOrigin Origin, int Holder), short> index;
    private readonly short[] nodes;
    private readonly bool[] exits;
    private readonly int[] starts;
    private readonly int words;
    private readonly (short Input, short Position, bool Many)[] exclusive;
    private readonly List<ulong> unseen = new(); // StatedUnseen.
    private readonly ulong[] ways; // Rows.
    private ulong[] proofs; // Proven's rows: `ways` where every premise moves a Loan.

    /// <summary>Initializes a new instance of the <see cref="ContractFlow"/> class, whose nodes relate to none but themselves.</summary>
    /// <param name="types">The Type of each input, then the result's.</param>
    /// <param name="origins">Each node's Origin.</param>
    /// <param name="index">Each Origin's node, by its holder in the graph of what a body forms (<see cref="Mir.MirFormed"/>), 0 for what a name means.</param>
    /// <param name="nodes">The node at each position of the inputs, then of the result; -1 for none.</param>
    /// <param name="exits">Whether the call may leave a Loan there, for each of them.</param>
    /// <param name="starts">Where each input's positions begin, the result's last, and their number.</param>
    /// <param name="exclusive">The exclusive positions, the inputs' first, in order, and whether each stands more than once (<see cref="OriginPlace.Many"/>).</param>
    internal ContractFlow(
        BoundType[] types, BoundOrigin[] origins, Dictionary<(BoundOrigin Origin, int Holder), short> index, short[] nodes, bool[] exits, int[] starts, (short Input, short Position, bool Many)[] exclusive)
    {
        (this.types, this.origins, this.index, this.nodes, this.exits, this.starts, this.exclusive) = (types, origins, index, nodes, exits, starts, exclusive);
        this.words = (origins.Length + 63) >> 6;
        this.ways = this.proofs = new ulong[this.words * origins.Length];
        for (var node = 0; node < origins.Length; node++)
        {
            this.Relate(node, node);
        }
    }

    /// <summary>Gets each node's Origin: a placeholder, an Origin of the callee, or an abstract part's owned atom.</summary>
    internal ReadOnlySpan<BoundOrigin> Origins => this.origins;

    /// <summary>Gets the number of inputs.</summary>
    internal int Inputs => Math.Max(this.starts.Length - 2, 0);

    /// <summary>Gets, for each node, those at which a Loan at it may stand by the declarations alone.</summary>
    internal ReadOnlySpan<ulong> Rows => this.ways;

    /// <summary>Gets the number of words that an entry of <see cref="StatedUnseen"/> has, three times a bit for each node, whose it is (<see cref="ParameterOf"/>), and the name
    /// that its group is asked at (<see cref="HandedCall.Names"/>), 0 where it is asked at its own members.</summary>
    internal int GroupWords => (3 * this.words) + 2;

    /// <summary>Gets the number of words that a row of <see cref="Rows"/> has, a bit for each node.</summary>
    internal int Words => this.words;

    /// <summary>Gets what the callables may do that the contract hands its body, or the callee itself, whose own contract no one knows here (SPEC 15.6.4): entries,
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

    /// <summary>Gets for each node of a name that a body around has the number of that name (<see cref="Mir.MirFormed.Names"/>), 0 for any other, of the graph of what a body forms.</summary>
    internal int[] Numbers { get; init; } = [];

    /// <summary>Gets the nodes of which the first outlives the second by what the nested body relates whose graph this is (<see cref="Mir.MirFormed"/>; SPEC 15.6.5), which moves no Loan; none of a contract.</summary>
    internal (short From, short To)[] Relations { get; init; } = [];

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

    /// <summary>Gets whether a Type parameter is a nested definition's own.</summary>
    /// <param name="former">The definition; null for none.</param>
    /// <param name="by">The parameter (<see cref="ParameterOf"/>).</param>
    /// <returns>Whether it is.</returns>
    internal static bool IsOwn(BindingSymbol? former, ulong by) => by > 0 && former?.Schema?.GenericSlots.Any(x => ParameterOf(x.Symbol.Type) == by) == true;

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
            while (word < group.Length && (word / words is 1 or >= 3 ? group[word] == has[word] : (group[word] & ~has[word]) == 0))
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
    internal bool Tells(ulong by) => !IsOwn(this.Former, by);

    /// <summary>Gets the Type of an input, or the result's; none for a graph without nodes that is past a limit.</summary>
    /// <param name="input">The input, or <see cref="Result"/>.</param>
    /// <returns>The Type, in the terms of the nodes.</returns>
    internal BoundType Type(int input) => this.types[this.Run(input)];

    /// <summary>Gets an Origin's node.</summary>
    /// <param name="origin">The Origin.</param>
    /// <param name="holder">Whose it is, in the graph of what a body forms; 0 for what the name means.</param>
    /// <returns>The node, or -1.</returns>
    internal int Node(BoundOrigin origin, int holder = 0) => this.index.TryGetValue((origin.Content, holder), out var node) ? node : -1;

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

    /// <summary>Gets whether a node is a value's that the body alone has, so that no one who asks has a place for it (<see cref="Mir.MirFormed"/>); of a contract a hidden part that its Types do not show.</summary>
    /// <param name="node">The node.</param>
    /// <returns>Whether it is.</returns>
    internal bool IsInner(int node) => this.Former is null ? node >= this.Shown && this.origins[node].OwnedType is not null : this.Node(this.origins[node]) != node;

    /// <summary>Gets whether the declarations prove that one node outlives another; each does itself. A Loan at the first may then stand at the second, which
    /// is not all that <see cref="Rows"/> say.</summary>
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

    /// <summary>Says that one node outlives another, of a graph with a premise that moves nothing: every such pair is said so then, a node and itself too.</summary>
    /// <param name="from">The node that outlives.</param>
    /// <param name="to">The node outlived.</param>
    internal void Prove(int from, int to)
    {
        this.proofs = ReferenceEquals(this.proofs, this.ways) ? new ulong[this.ways.Length] : this.proofs;
        this.proofs[(from * this.words) + (to >> 6)] |= 1UL << to;
    }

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

    /// <summary>Adds what a callable may do whose own contract is not known (<see cref="StatedUnseen"/>), where each node of its group takes what leads to it.</summary>
    /// <param name="nodes">Its group.</param>
    internal void AddUnseen(short[] nodes) => Array.ForEach(nodes, node => this.AddUnseen(nodes, [node], [node]));

    /// <summary>Adds what a callable may do whose own contract is not known (<see cref="StatedUnseen"/>).</summary>
    /// <param name="nodes">Its group.</param>
    /// <param name="above">The nodes to whose meet a Loan must come.</param>
    /// <param name="into">The nodes that it comes to then.</param>
    internal void AddUnseen(ReadOnlySpan<short> nodes, ReadOnlySpan<short> above, ReadOnlySpan<short> into) => AddGroup(this.unseen, this.GroupOf(nodes, above, into));

    /// <summary>Adds what a callable may do by one of its takers (<see cref="StatedUnseen"/>).</summary>
    /// <param name="callable">The callable.</param>
    /// <param name="above">The nodes to whose meet a Loan must come.</param>
    /// <param name="into">The nodes that it comes to then.</param>
    internal void AddUnseen(in CallableFlow callable, ReadOnlySpan<short> above, ReadOnlySpan<short> into)
        => AddGroup(this.unseen, this.GroupOf(callable.Nodes, above, into, callable.By));

    /// <summary>Gets an entry of <see cref="StatedUnseen"/>.</summary>
    /// <param name="nodes">Its group.</param>
    /// <param name="above">The nodes to whose meet a Loan must come.</param>
    /// <param name="into">The nodes that it comes to then.</param>
    /// <param name="by">Whose it is (<see cref="ParameterOf"/>).</param>
    /// <returns>The entry.</returns>
    internal ulong[] GroupOf(ReadOnlySpan<short> nodes, ReadOnlySpan<short> above, ReadOnlySpan<short> into, ulong by = 0)
    {
        var group = new ulong[this.GroupWords];
        group[^2] = by;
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
