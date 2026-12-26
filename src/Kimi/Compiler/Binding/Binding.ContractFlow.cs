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

    /// <summary>A walk of it stopped at the depth limit: its edges are a lower bound, and its reader reports the limit.</summary>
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
internal readonly record struct HandedCall(ContractFlow Contract, HandedPlace[] Places, (short From, short To)[] Failed);

/// <summary>A meet, or a projection's owned atom, at which a declared Type of a contract stores a part (SPEC 15.6): no position of the whole shows it,
/// so a Loan that enters there enters each slot of the Type that the part stands at.</summary>
/// <param name="Node">The meet's or the atom's node.</param>
/// <param name="Slots">The slots' nodes, two or more of a meet.</param>
internal readonly record struct StoredMeet(short Node, short[] Slots);

/// <summary>What a contract shows of a callable (SPEC 15.6.4).</summary>
/// <param name="Nodes">The contract's nodes that its signature names.</param>
/// <param name="Takers">Where it may leave a Loan: what comes to the meet of the first nodes comes to the others; with none of the first, all of it does.</param>
/// <param name="Chosen">The Origins that its signature chooses per call and at which it may leave one.</param>
internal readonly record struct CallableFlow(short[] Nodes, List<(short[] Above, short[] Into)> Takers, List<BoundOrigin> Chosen);

// Owns stage 1 of a call's graph (ContractFlow; SPEC 15.6.4; PLAN G3008): which Origins of a contract outlive which by its declarations alone.
// Input: a contract instantiated by a numbered Subst (TyCtxt.Premises): its inputs and its result in one view, with the callee whose
// declarations state it (null: a Function value, whose signature is all of it), the Type instance that holds the callee, and the callables
// that it hands its body, itself among them where its call does not see what runs.
// Output: the graph; the callables whose own contract is known, as they are (TyCtxt.Handed reads them), and the nodes of each other one, a
// group; the meets at which its Types store a part, whose edges back are stage 2's (MirContracts.Enter). It asks no body and no MIR, so Binding
// may read it before one is built.
// Invariants: a node is an Origin at a position; the premises are the ones the callee's body may assume, formed by the members that call
// retention forms them by, in their order (Binding.Retains); each region that numbering leaves among the nodes is read at its value or its
// sources (AddRegionMeet). An Origin that only a handed callable names has a node besides: two of them may relate the contract's through it. So has a
// hidden part that names an Origin which the callable chooses, at some choice of it (ChoiceOf): what the part outlives there is told by its node alone.
// A requirement's clauses are a part of its contract: the Origins that they name are nodes of it, and of one that is handed it (HandedPlace.Through). They meet
// the body that no one sees as far as the graph itself leads (ClausePlaces): no second list says which of them count.
// An edge holds in some Semantics case of the view. `static` is a node like any other (SPEC 15.6): a premise may place an Origin of the caller there.
// Must not: decide a verdict, read what a callable that is handed over may do (the graph of a call, stage 2, composes those), or relate the
// nodes of a callable that the call does not see: its signature's edges are here, what its body may do besides is the reader's.
public sealed partial class Binding
{
    private readonly List<PositionPair> placePairs = []; // PairPlaces' pairs.
    private readonly HashSet<(int Left, int Right, OriginVariance Variance)> metCallables = []; // The parts that Pair has walked to Function parts, by Id.

    // Whether a member's own clauses name Types, by which its contract may relate an Origin that it chooses per call to one that no input and no result names.
    internal static bool StatesClauses(Subst? member) => member?.Target.Declaration is FunctionKoto { TypeConstraints.Count: > 0 };

    // Whether the Type at `at` of a list of clauses, two Types each, is the subject of a Contract reference.
    internal static bool IsSubject(IReadOnlyList<BoundType> clauses, int at) => at % 2 == 0 && at + 1 < clauses.Count && clauses[at + 1].Symbol?.Contract is not null;

    internal ContractFlow FormContract(
        FunctionKoto? callee, ReadOnlySpan<BoundType> inputs, BoundType result, Subst? types, BoundType? held, ReadOnlySpan<HandedCallable> handed, RetentionView view)
    {
        var (index, origins, nodes, starts) = (new Dictionary<BoundOrigin, short>(ReferenceEqualityComparer.Instance), new List<BoundOrigin>(), new List<short>(), new int[inputs.Length + 2]);
        var (exclusive, exits, symbol) = (new List<(short Input, short Position, bool Many)>(), new List<bool>(), callee is null ? null : HirTables.Symbol(callee));
        var (meets, lent, unread, unstated) = (new List<StoredMeet>(), new List<StoredMeet>(), false, false);
        for (var i = 0; i <= inputs.Length; i++)
        {
            var type = i < inputs.Length ? inputs[i] : result;
            foreach (ref readonly var place in this.Positions(type))
            {
                if (place.Exclusive)
                {
                    exclusive.Add(((short)(i < inputs.Length ? i : ContractFlow.Result), (short)(nodes.Count - starts[i]), place.Many));
                }

                exits.Add(i == inputs.Length || place.Takes);
                unread |= place.Hidden is { Kind: BoundTypeKind.AssociatedProjection, Components: [{ IsAbstract: false }, ..] }; // SPEC 8.2.3: a Type that its Self's conformance states, which no form gives here (KnownForm).
                nodes.Add(this.PlaceOrigin(place) is { } origin ? Node(origin, adds: true) : (short)-1);
            }

            starts[i + 1] = nodes.Count;
            var exit = exits.IndexOf(true, starts[i]) >= 0;
            if (exit || type.HasAbstractPart)
            {
                this.AddStoredMeets(type, origin => Node(origin, adds: true), exit ? meets : lent);
            }
        }

        // SPEC 15.3.4, 15.6.4: an Origin that a clause of a requirement names is one of its contract, as those of its inputs and its result are.
        // What it hands on is a group in it, with the Origins to which the clauses of that lead (LinkedOrigins): no contract is asked for one that its own clauses
        // hand, which may be larger each time. The requirement itself meets its clauses by this graph (ClausePlaces); where what they hand is not known, it has no
        // Member and is a group with every Origin that they name. Any other contract asks the requirement's graph, so each such Origin is a node there.
        var own = callee is { IsRequirement: true };
        var clauses = own ? Stated(this.ClauseTypes(types, view)) : [];
        var named = this.ClauseOrigins(clauses);
        named.ForEach(x => Node(x, adds: true));
        var shown = origins.Count; // A clause is a part of the contract, so what it names is one of these.
        var callables = Array.ConvertAll(handed.ToArray(), callable => this.CallableNodes(callable, Node, shown, meets, ClausesOf(callable)));
        if (unstated || origins.Count > TyCtxt.FlowBound)
        {
            return ContractFlow.PastNodes;
        }

        var flow = new ContractFlow([.. inputs, result], [.. origins], index, [.. nodes], [.. exits], starts, [.. exclusive]) { Callee = symbol, Instance = types, Shown = shown, Meets = [.. meets], Clauses = [.. clauses] };
        if (handed is [.., { Member: not null } itself] && Itself(itself))
        {
            flow.Itself = callables[^1];
            flow.ClausePlaces = handed.Length > 1 || clauses.Count > 0 ? this.ClausePlaces(itself, inputs, result, flow, view) : []; // What premises alone lead there ChosenAt has.
        }

        if (origins.Count < 2)
        {
            return flow; // One node relates to itself alone: no premise and no callable is asked.
        }

        var known = new List<HandedCallable>();
        var unseen = new List<(HandedCallable Callable, CallableFlow Places)>();
        for (var i = 0; i < callables.Length; i++)
        {
            var asked = StatesClauses(handed[i].Member) || (callables[i].Chosen.Count > 0 && this.types.HandsFunctions(handed[i].Member)); // Its own contract tells what it leaves at what it chooses.
            if (callables[i].Nodes.Length >= 2 && handed[i].Row == HandedRow.Erased && (own || !asked))
            {
                callables[i].Takers.ForEach(taker => flow.AddUnseen(callables[i], taker.Above, taker.Into));
                unseen.Add((handed[i], callables[i]));
            }
            else if (callables[i].Nodes.Length >= 2)
            {
                known.Add(handed[i]);
            }
        }

        flow.Unread = known.Count == 0 && !unseen.Exists(x => x.Places.Chosen.Count > 0) ? null : ([.. known], [.. unseen], view);
        var use = callee is null ? view.Premises!.Owner : OriginBinder(callee);
        OriginPremiseEnvironment? environment = null;
        try
        {
            this.retentionPast.AddRange(this.types.HandedSubjects);
            this.retentionUnformed = false;
            this.retentionViews = (callee is null ? default : new(this.ConstraintScope(callee), KeptCases(callee, types, view.Cases), ShownTypes.Kept), view);
            this.ResetRetention(callee, view.Premises);
            environment = this.RentRetention(use);
            if (callee is not null)
            {
                this.CollectOriginResolvers(environment);
            }

            var at = new int[origins.Count];
            for (var i = 0; i < at.Length; i++)
            {
                at[i] = this.PremiseNode(environment, origins[i]);
            }

            // SPEC 15.6: a part that a Type stores is read with the Loans of each slot that it stands at, also where a call only reads the Type (lent). A meet
            // has them by its own relations; a projection outlives its slots, which says the reverse, so the edge back is no premise.
            lent.AddRange(meets);
            foreach (var (part, slots) in lent)
            {
                for (var i = 0; i < slots.Length && origins[part].Projection is not null; i++)
                {
                    AddPremiseEdge(environment.Closure, at[slots[i]], at[part], OriginPremiseRule.Way, RegionCases.Every);
                }
            }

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

            this.AddFormPremises(environment);
            this.AddProjectionPremises(environment); // A signature's too, which no declaration's walk ends with it.
            var seen = symbol is not null && this.types.Sees(symbol, types);
            for (var edge = 0; edge < environment.Closure.EdgeCount; edge++)
            {
                // SPEC 15.2.3 (rule R, T1): what a projection that is placed at `static` stores is no Borrow at any Origin it names, so none of
                // them is placed there with it. One that has a form stores what the form does (AddFormPremises; PLAN G3355), so its reference adds nothing,
                // but where no one sees the body that runs: that may choose a Type for it with an Origin of its own, which this law alone relates to those
                // of the reference. A conformance fixes the reference; the projection's own Origin arguments it binds for every choice, so a callable may choose
                // them at each call (`t: uniq/Self.View(o), v: ref/i32 during o`), and what comes at one of them may stand in the form.
                var (longer, shorter, _, _) = environment.Closure.Edge(edge);
                if (environment.Closure.Origin(shorter) is { Kind: OriginKind.Static })
                {
                    continue;
                }

                if (seen && environment.Closure.Origin(longer)?.Projection is { } atom && !ReferenceEquals(this.InView(atom, this.retentionViews.Instantiated), atom))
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
            flow.State = unread || (keeps && (this.retentionUnsupported || this.retentionUnformed)) ? FlowState.Limited : deep ? FlowState.Deep : FlowState.Whole;
            // SPEC 15.6.4: a clause passes a Loan as far as what it gives relates its Types; what its evidence owes beyond that is no such relation.
            flow.Links = clauses.Count > 0 ? new ulong[flow.Rows.Length] : null;
            this.Relate(environment.Closure, at, flow);
            return flow;
        }
        finally
        {
            this.EndRetention(environment);
        }

        // The requirement itself among what it hands its body, the last one, where its Self is abstract (TyCtxt.HandedBy, Unseen): at the contract's own instance. What a
        // clause or a declared Type states has no Declared either (AddStated), but is another requirement or stands at another instance.
        bool Itself(HandedCallable callable) => own && types is not { Self.HasAbstractPart: false } && callable is { Declared: null, Instance: null } &&
            (callable.Member is null || ReferenceEquals(callable.Member, this.types.Open(types)));

        List<BoundOrigin> ClausesOf(HandedCallable callable) => Itself(callable) ? callable.Member is null ? named : []
            : own ? Stated(this.LinkedOrigins(callable, view)) : this.ClauseOrigins(Stated(this.ClauseTypes(callable.Member, view)));

        List<T> Stated<T>(List<T>? named)
        {
            unstated |= named is null;
            return named ?? [];
        }

        short Node(BoundOrigin origin, bool adds)
        {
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
        if (this.OwnClauses(member) is not { } clauses)
        {
            return [];
        }

        var types = new List<BoundType>();
        foreach (var fact in clauses.DirectFacts)
        {
            if (fact.Subject is { } subject && RequiredBy(fact) is { } required && !this.AddClause(clauses, subject, required, member!, view, types))
            {
                return null;
            }
        }

        return types;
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

    // SPEC 15.6: the meets and projections of a Type (StoredMeet), and of what its parts and its Closures' captures store, each Type once at its shallowest
    // depth (Enters). One without a position has none, nor has what it stores, nor has one with a single one, unless it is abstract. Past HandedBound the graph is Deep by what the same Type hands
    // (TyCtxt.HandedSubjects).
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
                if (this.PlaceOrigin(this.Positions(part)[i]) is not { } meet || (meet.Operands.Count < 2 && meet.Projection is null))
                {
                    continue;
                }

                var slots = new List<short>();
                foreach (var slot in this.StoredPositions(type, own, index, part, []).Of(i))
                {
                    if (slot >= 0 && this.PlaceOrigin(this.Positions(type)[slot]) is { Kind: not OriginKind.Static } origin && node(origin) is >= 0 and var at && !slots.Contains(at))
                    {
                        slots.Add(at);
                    }
                }

                if (slots.Count > (meet.Projection is null ? 1 : 0) && node(meet) is >= 0 and var stored && !slots.Contains(stored))
                {
                    meets.Add(new(stored, [.. slots]));
                }
            }

            Walk(part, depth);
        }

        bool Few(BoundType type) => this.Positions(type).Length < (type.HasAbstractPart ? 1 : 2);
    }

    // The Origin at a position: the one that stands there, or the owned atom of the abstract part; null where the Type names none.
    internal BoundOrigin? PlaceOrigin(in OriginPlace place) => place.Origin ?? (place.Hidden is { } hidden ? this.OwnedOrigin(hidden) : null);

    // The Origin that a contract shows for one of the signature of a callable that it hands its body (SPEC 15.6.4): the same one, but for a hidden part
    // that names Origins which each call of the callable chooses, by `binder` or `inner`, the part at some choice (AtChoice).
    internal BoundOrigin ChoiceOf(BoundOrigin origin, Koto? binder, Koto? inner)
        => origin.OwnedType is { } hidden ? this.OwnedOrigin(this.AtChoice(hidden, this.SummaryOf(hidden).Nodes, binder, inner))! : origin;

    // Whether an Origin of a handed callable's signature or clauses stands there for its member's own Type parameters alone: OwnParameter has one for it, and the declared signature
    // names it nowhere else (WithFixed).
    internal bool Quantifies(in HandedCallable callable, BoundOrigin origin) => callable.Fixed?.ContainsKey(origin) != true && this.OwnParameter(callable.Member, origin) is not null;

    // SPEC 15.6.4: a requirement that its own contract hands, with the Origins that its declared signature names otherwise than by an own Type parameter, as the call's instance has them in
    // `view` (HandedCallable.Fixed). They are fixed whatever the call gives: `x.put<X.(Hd).H>(..)` gives a Type that `t: uniq/Self.(Hd).H` names too, and in the instance the two are one. Each
    // with whether it takes a Loan: false for one that the call gives for a parameter as well, where no place that the signature names besides takes any. The names of one Function part are
    // related by their places in it, as the comparison of a value's own Type with the asked one passes Loans (SPEC 15.3.7), and those of one clause all with each other: own parameters, each
    // with its projections, at the places of the Type that the call gives, and fixed Origins. A place of a Function part leads where it is contravariant or invariant, and takes where it is
    // covariant, or invariant and not past a shared layer alone; one of an abstract Type is invariant unless the Type is proven Copy (CopyFacts.Exclusive). `static` takes nothing. A fixed
    // Origin takes where it leads, in one step or several, to an own parameter that stands outside the Function parts where something may be kept or given back. Nothing of the requirement is
    // the call's where a Type of the signature or of a clause is past a limit or does not substitute: it has no Member then.
    internal HandedCallable WithFixed(HandedCallable itself, RetentionView view)
    {
        var (named, reaching, member) = (new Dictionary<BoundOrigin, bool>(ReferenceEqualityComparer.Instance), new HashSet<BoundOrigin>(ReferenceEqualityComparer.Instance), itself.Member!);
        var parameters = this.types.AsDeclared(member.Target, null, null); // The parameters alone: no Self and no Contract argument that a caller wrote by them.
        var declared = this.types.AsDeclared(itself);
        var functions = this.types.HandedCallables(declared.Signature, out var past);
        if (!past.IsEmpty || this.ClauseSteps(declared, view) is not { } clauses)
        {
            return itself with { Member = null };
        }

        var (parts, copies) = (clauses.ConvertAll(static x => (Leaders: x, Takers: x)), new TyCtxt.CopyFacts(this, view.Premises!));
        for (var f = 0; f < functions.Length; f++)
        {
            parts.Add(([], []));
            if (!Read(functions[f], false, f == 0 ? null : []))
            {
                return itself with { Member = null };
            }
        }

        for (var count = -1; count != reaching.Count;)
        {
            count = reaching.Count;
            foreach (var (leaders, takers) in parts)
            {
                if (takers.Exists(x => x.Kind != OriginKind.Static && reaching.Contains(x)))
                {
                    reaching.UnionWith(leaders);
                }
            }
        }

        foreach (var at in reaching)
        {
            if (named.ContainsKey(at))
            {
                named[at] = true;
            }
        }

        return itself with { Fixed = named };

        // The names of a Function into the last part, and of each inside it, whose inputs and result change sides where it is an input (`turned`): each once a side (`walked`). The
        // declared signature itself (`walked` null) is no part. Whether each of its Types is within the limit and substitutes.
        bool Read(BoundType function, bool turned, HashSet<(BoundType, bool)>? walked)
        {
            if (function.Kind != BoundTypeKind.Function || walked?.Add((function, turned)) == false)
            {
                return true;
            }

            var inputs = TyCtxt.Inputs(function);
            for (var i = 0; i <= inputs.Length; i++)
            {
                var (type, result) = (i < inputs.Length ? inputs[i] : function.Components[1], i == inputs.Length);
                if (this.PastPositionLimit(type))
                {
                    return false;
                }

                foreach (ref readonly var place in this.Positions(type))
                {
                    if (this.PlaceOrigin(place) is not { } origin)
                    {
                        continue;
                    }

                    var given = place.Hidden is { } hidden && this.Instantiated(hidden, member) is { } part ? this.InView(part, view) : null;
                    if (place.Origin is null && (given is null || this.PastPositionLimit(given)))
                    {
                        return false;
                    }

                    var (own, keeps, above) = (this.OwnParameter(parameters, origin), walked is null && Keeps(place, result), given is null ? default : place);
                    foreach (var at in own is not null ? [] : given is null ? [this.InstanceOrigin(origin, member)] : this.CallableOrigins(given))
                    {
                        named[at] = keeps || named.GetValueOrDefault(at) || this.OwnParameter(member, at) is null;
                    }

                    foreach (ref readonly var at in given is null ? [place] : this.Positions(given))
                    {
                        if (this.PlaceOrigin(at) is not { } stands)
                        {
                            continue;
                        }

                        var name = own ?? (given is null ? this.InstanceOrigin(origin, member) : stands);
                        var exclusive = above.ExclusiveLayers > 0 || copies.Exclusive(at);
                        var gives = result ^ turned ^ (above.Variance == OriginVariance.Contravariant) ^ (at.Variance == OriginVariance.Contravariant);
                        if (keeps && own is not null)
                        {
                            reaching.Add(own);
                        }

                        parts[^1].Leaders.AddRange(walked is not null && (exclusive || !gives) ? [name] : []);
                        parts[^1].Takers.AddRange(walked is not null && (gives || (exclusive && !above.PastShared && (above.ExclusiveLayers > 0 || !at.PastShared))) ? [name] : []);
                    }
                }

                foreach (var inside in walked is null ? [] : this.types.HandedCallables(type, out _))
                {
                    if (!Read(inside, result == turned, walked))
                    {
                        return false;
                    }
                }
            }

            return true;
        }
    }

    // An Origin that a callee declares, as a call's Subst gives it.
    internal BoundOrigin InstanceOrigin(BoundOrigin origin, Subst subst) => this.Substitute(origin, this.SubstitutionOf(subst));

    // The meet of two or more Origins that a Type stores: what an abstract subject's own atom is where the Type stands for it (OwnedAtomNode).
    internal BoundOrigin? WholeMeet(BoundType type)
    {
        var slots = (List<(BoundOrigin Slot, BorrowPattern Case)>?)null;
        var meet = this.StoredMeet(type, this.Library.Kotonoha.RootKoto, default, ref slots);
        slots?.ForEach(x => meet = meet is null ? x.Slot : this.Meet(meet, x.Slot));
        return meet is { Operands.Count: > 1 } ? meet : null;
    }

    private static bool Chosen(BoundOrigin? origin, Koto? binder, Koto? inner) => NamesPerCall(origin, binder) || NamesPerCall(origin, inner);

    // Whether what a callable is given at a position of its signature may come out of a call of it there: by the result, or by what it may write in an input.
    private static bool Leaves(in OriginPlace place, bool result) => place.Held && (result || place.Written);

    // Whether a callable that may keep what it is given has a place there, too.
    private static bool Keeps(in OriginPlace place, bool result) => Leaves(place, result) || (place.Held && !place.PastShared);

    // The Type that a clause requires: a Contract reference (WhereType), the other side of an identity, or a Callable bound's signature.
    private static BoundType? RequiredBy(BoundConstraint fact) => fact.Kind == ConstraintKind.Callable ? fact.RequiredType : WhereType(fact);

    // The Origin of a member's own Type parameter that an Origin stands for: one in a Type that a call gives for a parameter; or that of a projection's subject, for
    // what a call gives for a parameter decides each projection of it too (`I.(Gen).Item`). Null for any other, and for one in the member's Self or its Contract's
    // arguments, where it is fixed. The signature may name `static` itself.
    private BoundOrigin? OwnParameter(Subst? member, BoundOrigin origin)
    {
        if (member is not { Types.IsEmpty: false } || origin.Kind == OriginKind.Static || StandsIn(member.Self) || StandsIn(member.Declaring))
        {
            return null;
        }

        foreach (var given in member.Types)
        {
            if (StandsIn(given))
            {
                return origin;
            }
        }

        return origin.Projection is { Components: [var subject, ..] } && this.OwnedOrigin(subject) is { } root ? this.OwnParameter(member, root) : null;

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

    // The closure of the edges between the nodes `at`, into the graph's rows; and that of the premises alone, where an edge is none.
    private void Relate(OriginPremiseClosure closure, int[] at, ContractFlow flow)
    {
        var way = OriginPremiseRules.Of(OriginPremiseRule.Way);
        Close(default, flow.Relate);
        if (closure.HasEdges(way))
        {
            Close(way, flow.Prove);
        }

        if (flow.Links is not null)
        {
            Close(OriginPremiseRules.Of(OriginPremiseRule.Evidence), flow.Link);
        }

        void Close(OriginPremiseRules excluded, Action<int, int> relate)
        {
            for (var to = 0; to < at.Length; to++)
            {
                closure.Close(at[to], -1, new(BorrowPattern.All), excluded);
                this.OriginProofMetrics?.ContractClosure();
                for (var from = 0; from < at.Length; from++)
                {
                    if (closure.Reached(at[from]))
                    {
                        relate(from, to);
                    }
                }
            }
        }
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

        void Add(BoundType part)
        {
            foreach (ref readonly var place in this.Positions(part))
            {
                if (this.PlaceOrigin(place) is { } origin)
                {
                    origins.Add(origin);
                }
            }
        }
    }

    // SPEC 15.6.4, a body that the call does not see: the nodes of a callable's whole signature, the signatures inside it included, without the
    // Origins that it quantifies itself: those that it chooses per call, and those of what a call gives for a member's own Type parameters (Quantifies). An
    // Origin of it that is no node becomes one; an abstract part that names a per-call Origin does at some choice (ChoiceOf), unless the contract's own
    // Types name that very part, one of its first `shown` nodes: it is the callable's. What the body gives the callable may have a part at a meet too.
    // Takers: where a Loan may be left. SPEC 15.6: the environment of a Function Type is Owned (7.7.4), so its signature is no place of its own, and what
    // it takes comes out again only by its result or by what it may write; what a callable inside the signature gives goes to the function called and is
    // neither. Any other callable may keep what it is given, but nothing past a shared layer, nor in a Function value: no storage has what its signature
    // alone names (OriginPlace.Held). At a meet that a Type stores a part at it takes where it does at a slot of the meet, for the part stands where the
    // slots do; the slot may be such a meet itself, of the part around it. A signature past the position limit shows no place, so each node takes what any has.
    // `clauses`: the Origins that its own clauses name (ClauseOrigins, LinkedOrigins), at which it has nodes and takes, since a clause may make one of them the
    // Origin that a call chooses.
    private CallableFlow CallableNodes(HandedCallable callable, Func<BoundOrigin, bool, short> node, int shown, List<StoredMeet> meets, List<BoundOrigin> clauses)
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
                var type = i < inputs.Length ? inputs[i] : function.Components[1];
                var (first, ends) = (meets.Count, new List<short>());
                past |= !inner && this.PastPositionLimit(type);
                foreach (ref readonly var place in this.Positions(type))
                {
                    if (this.PlaceOrigin(place) is not { } origin || this.Quantifies(callable, origin))
                    {
                        continue;
                    }

                    var at = Stated(origin);
                    var leaves = !inner && Leaves(place, i == inputs.Length);
                    var taken = (leaves || (keeps && !inner && Keeps(place, i == inputs.Length))) && callable.Fixed?.GetValueOrDefault(origin, true) != false;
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
                takers.AddRange(callable.Fixed?.GetValueOrDefault(origin, true) != false ? [([at], [at])] : []);
            }
        }

        takers.AddRange(past ? [([], [.. nodes])] : []);
        return new([.. nodes], takers, chosen);

        short Shown(BoundOrigin origin, Koto? inner)
            => node(origin, false) is >= 0 and var own && own < shown ? own : node(this.ChoiceOf(origin, callable.Binder, inner), true);
    }

    // What a member's own clauses state; null where it has none, or none of them bound.
    private ConstraintEnvironment? OwnClauses(Subst? member) => StatesClauses(member) ? this.scopes.GetValueOrDefault(member!.Target.Declaration)?.Constraints : null;

    // The two Types of a clause as `member` instantiates them, in `view`, into `types`; whether both substitute.
    private bool AddClause(ConstraintEnvironment clauses, BoundType subject, BoundType required, Subst member, RetentionView view, List<BoundType> types)
    {
        foreach (var named in (ReadOnlySpan<BoundType>)[subject, required])
        {
            if (this.Instantiated(clauses.Stated(named), member) is not { } type)
            {
                return false;
            }

            types.Add(this.InView(type, view));
        }

        return true;
    }

    // The Origins of the Types that a member's clauses name (ClauseTypes), each once, those of a Callable bound's signature among them (CallableOrigins). SPEC 15.2.3: a
    // Contract reference may relate what its subject stores as a whole, so the meet of a known subject's Origins is one of them (WholeMeet).
    private List<BoundOrigin> ClauseOrigins(List<BoundType> clauses)
    {
        var origins = new List<BoundOrigin>();
        for (var i = 0; i < clauses.Count; i++)
        {
            var type = clauses[i];
            origins.AddRange(this.CallableOrigins(type).Except(origins).ToArray());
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
    // premise or by a callable that the contract hands it, whether or not a clause names that Origin (PLAN G3517, G3518). No Loan rests at the one that leads.
    private HandedPlace[] ClausePlaces(HandedCallable itself, ReadOnlySpan<BoundType> inputs, BoundType result, ContractFlow flow, RetentionView view)
    {
        var chosen = new Dictionary<short, (bool Given, bool Taken)>();
        for (var i = 0; i <= inputs.Length; i++)
        {
            foreach (ref readonly var place in this.Positions(i < inputs.Length ? inputs[i] : result))
            {
                // A Type that the call gives for a parameter has what the clauses bring there, also where the signature names it besides.
                if (this.PlaceOrigin(place) is { } origin && (this.Chooses(origin, itself.Binder, null) || this.OwnParameter(itself.Member, origin) is not null) && flow.Node(origin) is >= 0 and var node)
                {
                    var known = chosen.GetValueOrDefault((short)node);
                    chosen[(short)node] = (known.Given || place.Exclusive || i < inputs.Length, known.Taken || place.Takes || Leaves(place, i == inputs.Length));
                }
            }
        }

        if (chosen.Count == 0)
        {
            return [];
        }

        // What its clauses name and lead to whatever a call gives (`F is Self.(Hd).H`) is fixed, also where a call gives that very Type for a Type parameter: it leads.
        // Not seen yet (PLAN G3575): an identity that a clause's Contract supplies, and one of a requirement that is handed on.
        var declared = itself.Member is { Types.IsEmpty: false } ? this.types.AsDeclared(itself) : itself;
        var linked = this.LinkedOrigins(declared, view); // Null: not known, so each one leads.
        var leading = Enumerable.Range(0, flow.Origins.Length).Where(x => flow.Origins[x] is { Kind: not OriginKind.Static } origin && !this.Chooses(origin, itself.Binder, null) && !this.Quantifies(linked?.Contains(origin) == false ? itself : declared, origin));
        return [.. leading.SelectMany(x => chosen.Where(u => u.Key != x || linked?.Contains(flow.Origins[x]) != false).Select(u => new HandedPlace((short)x, (short)x, u.Value.Given, u.Value.Taken, u.Key)))];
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

    // Origins of a callable that a requirement hands, with each Type parameter of its own that one of them stands for.
    private List<BoundOrigin> WithOwn(HandedCallable callable, List<BoundOrigin> origins)
        => [.. origins, .. origins.Select(x => this.OwnParameter(callable.Member, x)).OfType<BoundOrigin>().Except(origins)];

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
        this.StoredHoldings(type, null, this.retentionHeld);
        for (var i = start; i < this.retentionHeld.Count; i++)
        {
            if (this.retentionHeld[i] is not { Step: not HoldStep.Loan, Part: { HasAbstractPart: true } part })
            {
                continue;
            }

            var form = this.InView(part, this.retentionViews.Instantiated);
            if (!ReferenceEquals(form, part))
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

            this.AddStoredForm(environment, form, depth + 1);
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
    private readonly Dictionary<BoundOrigin, short> index;
    private readonly short[] nodes;
    private readonly bool[] exits;
    private readonly int[] starts;
    private readonly int words;
    private readonly ulong[] ways; // Rows.
    private readonly (short Input, short Position, bool Many)[] exclusive;
    private readonly List<ulong> unseen = new(); // StatedUnseen.
    private ulong[] proofs; // Proven's rows: `ways` where every edge is a premise.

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

    /// <summary>Gets, for each node, those at which a Loan at it may stand by the declarations alone: what it is proven to outlive, and what a Type stores at it
    /// (<see cref="OriginPremiseRule.Way"/>).</summary>
    internal ReadOnlySpan<ulong> Rows => this.ways;

    /// <summary>Gets the number of words that an entry of <see cref="StatedUnseen"/> has, three times a bit for each node.</summary>
    internal int GroupWords => 3 * this.words;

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
    internal (Binding.HandedCallable[] Known, (Binding.HandedCallable Callable, CallableFlow Places)[] Unseen, Binding.RetentionView View)? Unread { get; set; }

    /// <summary>Gets or sets the same, once asked for.</summary>
    internal HandedCall[] Handed { get; set; } = [];

    /// <summary>Gets the Subst the contract is read under, whose arguments stand for the abstract parts that its body names; null for none.</summary>
    internal Subst? Instance { get; init; }

    /// <summary>Gets the nested definitions that a body names, of the graph of what that body forms (<see cref="Mir.MirFormed"/>); none of a contract.</summary>
    internal BindingSymbol[] Named { get; init; } = [];

    /// <summary>Gets the Types that the requirement's own clauses name, in the terms of the nodes (<see cref="Binding.ClauseTypes"/>); none of any other contract.</summary>
    internal BoundType[] Clauses { get; init; } = [];

    /// <summary>Gets or sets what a requirement itself, whose body no one sees, shows by its signature; null for one whose clauses hand what is not known, and for any other contract.
    /// It is no entry of <see cref="StatedUnseen"/>: what its body does leads nothing to where a callable takes it (ContractRow.AddClauses).</summary>
    internal CallableFlow? Itself { get; set; }

    /// <summary>Gets or sets where its clauses meet that body, each by an Origin that a call of it chooses (<see cref="HandedPlace.Through"/>).</summary>
    internal HandedPlace[] ClausePlaces { get; set; } = [];

    /// <summary>Gets the number of nodes that the contract's own Types show, the first ones; each other one is of an Origin that only a handed callable names.</summary>
    internal int Shown { get; init; }

    /// <summary>Gets the meets at which its Types store a part.</summary>
    internal StoredMeet[] Meets { get; init; } = [];

    /// <summary>Gets or sets what the graph is worth.</summary>
    internal FlowState State { get; set; }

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
            while (word < group.Length && (word / words == 1 ? group[word] == has[word] : (group[word] & ~has[word]) == 0))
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

    /// <summary>Gets the Type of an input, or the result's; none for a graph without nodes that is past a limit.</summary>
    /// <param name="input">The input, or <see cref="Result"/>.</param>
    /// <returns>The Type, in the terms of the nodes.</returns>
    internal BoundType Type(int input) => this.types[this.Run(input)];

    /// <summary>Gets an Origin's node.</summary>
    /// <param name="origin">The Origin.</param>
    /// <returns>The node, or -1.</returns>
    internal int Node(BoundOrigin origin) => this.index.TryGetValue(origin, out var node) ? node : -1;

    /// <summary>Gets whether the contract's own Types show an Origin (<see cref="Shown"/>).</summary>
    /// <param name="origin">The Origin.</param>
    /// <returns>Whether one of them does.</returns>
    internal bool Shows(BoundOrigin origin) => this.index.TryGetValue(origin, out var node) && node < this.Shown;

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
    /// write through the input reaches (<see cref="OriginPlace.Takes"/>). What the callee's operation or body stores is not asked: an Array's `append`
    /// makes its value's Origins the elements', so the value has their Loans too.</summary>
    /// <param name="input">The input, or <see cref="Result"/>.</param>
    /// <param name="position">The position in its Type.</param>
    /// <returns>Whether it may.</returns>
    internal bool Exit(int input, int position) => this.exits[this.starts[this.Run(input)] + position];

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

    /// <summary>Says that one node outlives another, of a graph with an edge that is no premise: every such pair is said so then, a node and itself too.</summary>
    /// <param name="from">The node that outlives.</param>
    /// <param name="to">The node outlived.</param>
    internal void Prove(int from, int to)
    {
        this.proofs = ReferenceEquals(this.proofs, this.ways) ? new ulong[this.ways.Length] : this.proofs;
        this.proofs[(from * this.words) + (to >> 6)] |= 1UL << to;
    }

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
            this.AddUnseen(callable.Nodes, above, into);
        }
    }

    /// <summary>Gets an entry of <see cref="StatedUnseen"/>.</summary>
    /// <param name="nodes">Its group.</param>
    /// <param name="above">The nodes to whose meet a Loan must come.</param>
    /// <param name="into">The nodes that it comes to then.</param>
    /// <returns>The entry.</returns>
    internal ulong[] GroupOf(ReadOnlySpan<short> nodes, ReadOnlySpan<short> above, ReadOnlySpan<short> into)
    {
        var group = new ulong[this.GroupWords];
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
