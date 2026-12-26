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
/// <param name="One">The node of the only part of its signature that names an Origin which each call of it chooses; -1 with none or several.</param>
internal readonly record struct CallableFlow(short[] Nodes, List<(short[] Above, short[] Into)> Takers, List<BoundOrigin> Chosen, short One);

/// <summary>A part of a contract that a callable's part at some choice may be (SPEC 15.6.4), each list a bit for each node.</summary>
/// <param name="Given">What stands in it.</param>
/// <param name="Left">Itself, where it is a node, and where a Loan at a place of its form comes to (Binding.FormPlaces).</param>
internal sealed record ChosenPart(ulong[] Given, ulong[] Left);

// Owns stage 1 of a call's graph (ContractFlow; SPEC 15.6.4; PLAN G3008): which Origins of a contract outlive which by its declarations alone.
// Input: a contract instantiated by a numbered Subst (TyCtxt.Premises): its inputs and its result in one view, with the callee whose
// declarations state it (null: a Function value, whose signature is all of it, or an erased destruction, whose inputs are the destroyed projection and the
// formation Type that its family states, TyCtxt.Destroyed), the Type instance that holds the callee, and the callables
// that it hands its body, itself among them where its call does not see what runs.
// Output: the graph; the callables whose own contract is known, as they are (TyCtxt.Handed reads them), and the nodes of each other one, a
// group; the meets at which its Types store a part, whose edges back are stage 2's (MirContracts.Enter). It asks no body and no MIR, so Binding
// may read it before one is built.
// Invariants: a node is an Origin at a position; the premises are the ones the callee's body may assume, formed by the members that call
// retention forms them by, in their order (Binding.Retains); each region that numbering leaves among the nodes is read at its value or its
// sources (AddRegionMeet). An Origin that only a handed callable names has a node besides: two of them may relate the contract's through it. So has a
// hidden part that names an Origin which the callable chooses, at some choice of it (ChoiceOf): what the part outlives there is told by its node alone, and
// what the body may give the callable there by the parts that it may be (ContractFlow.Givers), which no edge says.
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
        FunctionKoto? callee, ReadOnlySpan<BoundType> inputs, BoundType result, Subst? types, BoundType? held, ReadOnlySpan<HandedCallable> handed, BoundType? unformed, RetentionView view)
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
        handed = Array.ConvertAll(handed.ToArray(), callable => callable with { Quantified = Stated(this.FormQuantified(callable, view), QuantifiedOrigins.None) });
        var own = callee is { IsRequirement: true };
        var clauses = own ? Stated(this.ClauseTypes(types, view), []) : [];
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
            flow.ClausePlaces = handed.Length > 1 || clauses.Count > 0 ? this.ClausePlaces(itself, inputs, result, flow) : []; // What premises alone lead there ChosenAt has.
        }

        if (origins.Count < 2)
        {
            return flow; // One node relates to itself alone: no premise and no callable is asked.
        }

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

                if (seen && environment.Closure.Origin(longer)?.Projection is { } atom && this.GivenForm(atom, this.retentionViews.Instantiated) is not null)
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
            var parts = new Dictionary<int, ChosenPart>();
            environment.Choices.ForEach(x => parts.TryAdd(x.One, new(new ulong[flow.Words], new ulong[flow.Words])));
            this.Relate(environment.Closure, at, flow, this.FormPlaces(environment, parts));
            this.ChooseParts(environment, at, flow, parts);
            this.Hand(flow, handed, callables, unformed, view);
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
            : own ? Stated(this.LinkedOrigins(callable, view), []) : this.ClauseOrigins(Stated(this.ClauseTypes(callable.Member, view), []));

        T Stated<T>(T? stated, T none)
            where T : class
        {
            unstated |= stated is null;
            return stated ?? none;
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

    // A part at another choice than its own: `static` in the place of each Origin that it shows (ShownOrigins); the part itself where it shows none.
    internal BoundType AtStatic(BoundType part)
    {
        var shown = this.ShownOrigins(part).ToArray();
        return shown.Length == 0 ? part : this.SubstituteSignature(part, part.Symbol!.Declaration, new([], null, null, shown, Array.ConvertAll(shown, static _ => BoundOrigin.Static)));
    }

    // The parts `counts` that a requirement's signature or Constraints, a Contract reference among them, name and that a premise of the view gives a form which
    // may relate Origins: one that states an Origin, `static` too, or has an abstract part, wherever it stands: two identical Types have identical parts (SPEC
    // 8.2.3), also where no value of them holds a Loan (behind a raw layer, in a callable's signature). A premise that names the part at another Origin counts,
    // for a call's instance has numbers, which no premise names, and the call may choose what a premise does. What the family states is no premise (OneAtEach).
    // Null where a Constraint has no image.
    // The premises' identities are read beside the view's forms for the numbers alone; they form nothing here. A Callable Constraint (`F is Callable<..>`) is
    // not read: a body that proves it is handed that fact as a callable of its own (HandedSignatures), whose signature names those Types. Today the depth
    // limit stands before a body that is handed F itself: the unit that ends it runs `md1 me1 me3 ke2` (the programs of G3499's reader) and a helper with
    // `f: ref/F` again.
    internal BoundType[]? PartsGivenForm(Subst member, BoundType signature, RetentionView view, Func<BoundType, bool> counts)
    {
        var own = this.ConstraintScope(member.Target.Declaration);
        var stated = (own.Constraints?.Facts ?? []).Where(static x => x is { Kind: ConstraintKind.Contract, Contract.Type: not null });
        var references = stated.SelectMany(x => new[] { this.Instantiated(x.Subject!, member), this.Instantiated(x.Contract!.Type!, member) }).ToArray();
        if (this.Identities(own, member) is not { } identities || Array.Exists(references, static x => x is null))
        {
            return null;
        }

        var given = new HashSet<BoundType>(ReferenceEqualityComparer.Instance); // Erased: the parts of what a premise as written makes one with a Type that may relate Origins.
        for (var scope = view.Premises; scope is not null; scope = scope.Parent)
        {
            foreach (var (left, right) in this.Identities(scope, null)!)
            {
                Give(left, right);
                Give(right, left);
            }
        }

        var parts = this.TiedParts([signature, .. identities.SelectMany(static x => new[] { x.Left, x.Right }), .. references!]);
        parts.RemoveWhere(x => !x.IsAbstractType || !counts(x) || !(given.Contains(this.types.Erase(x)) || (this.GivenForm(x, view) is { } form && Relates(form) && !this.OneAtEach(x, view))));
        return [.. parts];

        void Give(BoundType one, BoundType other)
        {
            if (Relates(this.InView(other, view)))
            {
                given.UnionWith(this.TiedParts([one]).Select(this.types.Erase));
            }
        }

        static bool Relates(BoundType form) => form.HasAbstractPart || form.CarriesAnyOrigin;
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

    // The Type that a clause requires: a Contract reference (WhereType), the other side of an identity, or a Callable bound's signature.
    private static BoundType? RequiredBy(BoundConstraint fact) => fact.Kind == ConstraintKind.Callable ? fact.RequiredType : WhereType(fact);

    // The parts with an abstract part by which an identity may tie `types` to others, themselves among them, each once: identity goes by all of a Type's parts
    // (SPEC 8.2.3; PartsOf), not by its places alone (PlaceOrigins). None inside an abstract Type, which a Constraint names whole: a form of `T` is none of
    // `T.Item`, which has its own.
    private HashSet<BoundType> TiedParts(ReadOnlySpan<BoundType> types)
    {
        var tied = new HashSet<BoundType>(ReferenceEqualityComparer.Instance);
        foreach (var type in types)
        {
            Walk(type);
        }

        return tied;

        void Walk(BoundType type)
        {
            if (!type.HasAbstractPart || !tied.Add(type) || type.IsAbstractType)
            {
                return;
            }

            var parts = this.PartsOf(type);
            for (var i = 0; i < parts.Types.Count; i++)
            {
                Walk(parts.Types[i]);
            }
        }
    }

    // What of a Type an identity ties (SPEC 8.2.3): the Origins that it names, but for those that a callable's signature in it quantifies, which are its own, and
    // those that stand in it unwritten, the owned atom of an abstract part and the outer Origin `o` of a pair's own layer.
    private List<BoundOrigin> StatedOrigins(BoundType? type)
        => type is null ? [] : [.. this.NamedOrigins(type).ToArray().Concat(this.TiedParts([type]).Select(x => this.OwnedOrigin(x) ?? this.OuterOrigin(x)).OfType<BoundOrigin>()).Where(static x => !x.IsPerCall)];

    // The two sides of each identity that a Constraint scope states or is supplied (SPEC 8.2.3), the one reading of them for what a callable that no one sees may
    // use: a requirement's own, in the terms of `instance` (its signature names them too), and with none a premise's, as written. Null where a side has no
    // image: an identity that is not formed may relate anything, and no reader may take it for one that is not there.
    private List<(BoundType Left, BoundType Right)>? Identities(BindingScope scope, Subst? instance)
    {
        var identities = new List<(BoundType Left, BoundType Right)>();
        foreach (var fact in scope.Constraints?.IdentityFacts ?? [])
        {
            if (this.Instantiated(fact.Subject!, instance) is not { } left || this.Instantiated(fact.RequiredType!, instance) is not { } right)
            {
                return null;
            }

            identities.Add((left, right));
        }

        return identities;
    }

    // The closure of the edges between the nodes `at`, into the graph's rows, with where each place of `left` leads (FormPlaces); and that of the premises
    // alone, where an edge is none.
    private void Relate(OriginPremiseClosure closure, int[] at, ContractFlow flow, (ChosenPart Part, int Place)[] left)
    {
        var way = OriginPremiseRules.Of(OriginPremiseRule.Way);
        Close(default, flow.Relate, left);
        if (closure.HasEdges(way))
        {
            Close(way, flow.Prove, []);
        }

        if (flow.Links is not null)
        {
            Close(OriginPremiseRules.Of(OriginPremiseRule.Evidence), flow.Link, []);
        }

        void Close(OriginPremiseRules excluded, Action<int, int> relate, (ChosenPart Part, int Place)[] left)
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

                foreach (var (part, place) in left)
                {
                    part.Left[to >> 6] |= closure.Reached(place) ? 1UL << to : 0UL;
                }
            }
        }
    }

    // SPEC 15.6.4, 15.6, 8.2.3: for each part at some choice of a callable, a node of the graph, the places of each other Type that the premises make one with a
    // part which it may be (AddProjectionPremises): its form, and each projection of that form. Such a part counts as that Type written out, so what the
    // callable leaves at it, it leaves at each place of them, but none at `static` or at an Origin that the premises prove equal to it (no callable's way is a
    // proof), where the choice is `static` too and nobody writes over what was lent (SPEC 15.2.3). The identity is no edge: it relates none of their Origins, and none of a part that no callable gives.
    private (ChosenPart Part, int Place)[] FormPlaces(OriginPremiseEnvironment environment, Dictionary<int, ChosenPart> parts)
    {
        if (parts.Count == 0)
        {
            return [];
        }

        var (closure, left) = (environment.Closure, new HashSet<(ChosenPart Part, int Place)>());
        var alike = new Dictionary<BoundType, List<int>>(ReferenceEqualityComparer.Instance); // By their form, the projections of the graph.
        for (var node = 0; node < closure.NodeCount; node++)
        {
            if (closure.Origin(node)?.Projection is { } part)
            {
                (CollectionsMarshal.GetValueRefOrAddDefault(alike, this.GivenForm(part, this.retentionViews.Instantiated) ?? part, out _) ??= []).Add(node);
            }
        }

        foreach (var (one, chosen) in parts)
        {
            var part = closure.Origin(one)!.Projection!;
            var form = this.GivenForm(part, this.retentionViews.Instantiated);
            Leave(chosen, form);
            foreach (var other in alike[form ?? part])
            {
                Leave(chosen, other == one ? null : closure.Origin(other)!.Projection);
            }
        }

        closure.Close(this.PremiseNode(environment, BoundOrigin.Static), -1, RegionCases.Every, OriginPremiseRules.Of(OriginPremiseRule.Way));
        return [.. left.Where(x => !closure.Reached(x.Place))];

        void Leave(ChosenPart chosen, BoundType? type)
        {
            foreach (var origin in this.PlaceOrigins(type))
            {
                this.OriginProofMetrics?.FormedPlace();
                left.Add((chosen, this.PremiseNode(environment, origin)));
            }
        }
    }

    // SPEC 15.6.4: the parts that a callable's part at some choice may be (AddProjectionPremises), as the graph's nodes, after Relate, whose closures it
    // ends. Where a premise alone names such a part, which then is no node, what stands in it is each node that leads there by any edge, a way too: an
    // identity gives it a form with those Origins.
    private void ChooseParts(OriginPremiseEnvironment environment, int[] at, ContractFlow flow, Dictionary<int, ChosenPart> parts)
    {
        foreach (var (part, chosen) in parts)
        {
            var named = Array.IndexOf(at, part) >= 0;
            if (!named)
            {
                environment.Closure.Close(part, -1, new(BorrowPattern.All));
                this.OriginProofMetrics?.ContractClosure();
            }

            for (var node = 0; node < at.Length; node++)
            {
                chosen.Given[node >> 6] |= (named ? at[node] == part : environment.Closure.Reached(at[node])) ? 1UL << node : 0UL;
                chosen.Left[node >> 6] |= at[node] == part ? 1UL << node : 0UL;
            }
        }

        foreach (var (some, one) in environment.Choices)
        {
            if (Array.IndexOf(at, some) is >= 0 and var node)
            {
                flow.Choose(node, parts[one]);
            }
        }
    }

    // The callables that a contract hands its body, as its graph has them: those whose own contract is known, and of each other one its group: the nodes at which
    // the body may give it a Loan, but for those where a requirement holds for each choice (HeldForEach), and where it may leave one.
    private void Hand(ContractFlow flow, ReadOnlySpan<HandedCallable> handed, CallableFlow[] callables, BoundType? unformed, RetentionView view)
    {
        var (known, unseen) = (new List<HandedCallable>(), new List<(HandedCallable Callable, CallableFlow Places)>());
        var stated = new Dictionary<BoundType, HashSet<BoundType>>(ReferenceEqualityComparer.Instance); // Of the whole contract: each asked once.
        var requires = flow.Callee?.Declaration is FunctionKoto { IsRequirement: true };
        var shown = unformed is null ? [] : this.PartsGivenForm(flow.Instance!, unformed, this.retentionViews.Instantiated, x => !this.NamedOrigins(x).IsEmpty);
        for (var i = 0; i < callables.Length; i++)
        {
            var own = callables[i];
            var places = own with { Nodes = flow.Givers(own.Nodes) };
            var asked = StatesClauses(handed[i].Member) || (own.Chosen.Count > 0 && this.types.HandsFunctions(handed[i].Member)); // Its own contract tells what it leaves at what it chooses.
            if (places.Nodes.Length >= 2 && handed[i].Row == HandedRow.Erased && (requires || !asked))
            {
                if (handed[i].Member is { Self.Kind: BoundTypeKind.AssociatedProjection } member && HeldForEach(member) is { Count: > 0 } held && !Formed(handed[i].Formed, member, held))
                {
                    places = places with { Nodes = Array.FindAll(places.Nodes, x => !held.Contains(flow.Origins[x])) };
                }

                flow.Itself = ReferenceEquals(own.Takers, flow.Itself?.Takers) ? places : flow.Itself;
                if (own.One < 0)
                {
                    places.Takers.ForEach(taker => flow.AddUnseen(places, taker.Above, flow.Takers(taker.Into)));
                }
                else
                {
                    // One call has one choice: what it is given at one part it leaves there alone.
                    own.Takers.ForEach(taker => flow.AddUnseen(own with { Nodes = Array.FindAll(own.Nodes, x => Array.IndexOf(places.Nodes, x) >= 0) }, taker.Above, taker.Into));
                    foreach (var part in flow.Parts(own.One))
                    {
                        var given = own with { Nodes = Array.FindAll(flow.At(own.Nodes, own.One, part.Given), x => Array.IndexOf(places.Nodes, x) >= 0) };
                        own.Takers.ForEach(taker => flow.AddUnseen(given, taker.Above, flow.At(taker.Into, own.One, part.Left)));
                    }
                }

                unseen.Add((handed[i], places));
            }
            else if (places.Nodes.Length >= 2)
            {
                known.Add(handed[i]);
            }
        }

        flow.Unread = known.Count == 0 && !unseen.Exists(x => x.Places.Chosen.Count > 0) ? null : ([.. known], [.. unseen], view);

        // SPEC 15.6.4: whether a premise gives a part that names one of the Origins `held` and that the requirement names a form which may relate Origins
        // (PartsGivenForm): the caller's, where the callee itself names such a part too, for the caller sees what that holds; or that of the body which has the
        // callable in its hands (HandedCallable.Formed), of which the caller knows what the family states.
        bool Formed(BoundType? own, Subst member, HashSet<BoundOrigin> held)
        {
            var requirement = this.types.AsDeclared(member.Target, member.Self!, member.Declaring);
            return shown is null || own?.Components.Any(x => Names(x) && !this.OneAtEach(x, this.retentionViews.Instantiated)) == true
                || (Array.Exists(shown, Names) && (this.types.StatedSignature(requirement) is not { } signature || this.PartsGivenForm(requirement, signature, this.retentionViews.Instantiated, Names) is not { Length: 0 }));

            bool Names(BoundType part) => this.NamedOrigins(part).ToArray().Any(held.Contains);
        }

        // SPEC 15.6.4, 8.5.4: the Origins that the unresolved projection which a requirement's Self is shows (ShownOrigins) and for each choice of which the
        // requirement holds. From that projection inward to the one whose argument the Origin is, the family's own declaration states the Contract reference,
        // which names it nowhere, so every implementation proves the reference for every choice; neither the subject nor the reference of that one names it. Not
        // where a premise gives a part that the requirement names a form which may relate Origins (Formed): what is one Type at this choice alone may stand there.
        HashSet<BoundOrigin> HeldForEach(Subst member)
        {
            var (held, named) = (new HashSet<BoundOrigin>(ReferenceEqualityComparer.Instance), new HashSet<BoundOrigin>(ReferenceEqualityComparer.Instance));
            for (var (part, contract) = (member.Self, member.Declaring); part is { Kind: BoundTypeKind.AssociatedProjection } && contract is not null; (part, contract) = (part.Components[0], part.Components[1]))
            {
                ref var references = ref CollectionsMarshal.GetValueRefOrAddDefault(stated, part, out _);
                if (!(references ??= this.StatedReferences(part, view.Premises!)).Contains(contract))
                {
                    break;
                }

                named.UnionWith(this.NamedOrigins(contract).ToArray());
                var inner = (HashSet<BoundOrigin>)[.. this.NamedOrigins(part.Components[0]), .. this.NamedOrigins(part.Components[1])];
                held.UnionWith(part.OriginArguments.Where(x => !named.Contains(x) && !inner.Contains(x)));
                named.UnionWith(part.OriginArguments);
            }

            return held;
        }
    }

    // Whether what a view reads a part as is what the family of the part states, one Type at each choice, `static` too: not where that names an Origin which the
    // part shows (`Self.H(a)`), for a premise may give that a form at one, nor where the part shows none, whose form a premise alone gives. An Origin that the
    // family's reference alone names is no choice.
    private bool OneAtEach(BoundType part, RetentionView view)
        => this.ShownOrigins(part).ToArray().Any(static x => x.Kind != OriginKind.Static) && ReferenceEquals(this.InView(this.AtStatic(part), view), this.InView(part, view));

    // The Contract references that the declaration of the family which an unresolved projection is of states of it, read at the projection.
    private HashSet<BoundType> StatedReferences(BoundType projection, BindingScope premises)
    {
        this.OriginProofMetrics?.FamilyReading();
        var references = new HashSet<BoundType>(ReferenceEqualityComparer.Instance);
        for (var scope = this.ConstraintScope(projection.Symbol!.Declaration); scope is not null; scope = scope.Parent)
        {
            foreach (var fact in scope.Constraints?.Facts ?? [])
            {
                if (fact is { Kind: ConstraintKind.Contract, Contract.Type: { } stated } && this.FactStates(fact, projection.Symbol.Type!, out _))
                {
                    references.Add(this.AtApplication(stated, projection, premises));
                }
            }
        }

        return references;
    }

    // Pair by the places that the two Types share (PairPositions): a position of either may be with several of the other. Two Types that are not one form at
    // their root meet both ways.
    private void PairPlaces(BoundType left, BoundType right, OriginVariance variance, List<FlowPair> pairs)
    {
        this.placePairs.Clear();
        var alike = this.PairPositions(left, right, behind: false, this.placePairs);
        foreach (var (given, taken) in this.placePairs)
        {
            var (a, b) = (this.Positions(left)[given], this.Positions(right)[taken]);
            if (this.PlaceOrigin(a) is { } from && this.PlaceOrigin(b) is { } to)
            {
                pairs.Add(new(from, to, !alike || a.Exclusive || b.Exclusive ? OriginVariance.Invariant : ComposeVariance(variance, a.Variance)));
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
        var origins = this.PlaceOrigins(type);
        foreach (var callable in this.types.HandedCallables(type, out _))
        {
            if (callable.Kind == BoundTypeKind.Function)
            {
                origins.AddRange([.. TyCtxt.Inputs(callable).SelectMany(this.PlaceOrigins), .. this.PlaceOrigins(callable.Components[1])]);
            }
        }

        return origins;
    }

    // SPEC 15.6.4, a body that the call does not see: the nodes of a callable's whole signature, the signatures inside it included, without the
    // Origins that it quantifies itself: those that it chooses per call, and those of what a call gives for a member's own Type parameters (QuantifiedOrigins). An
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
        var (one, several) = (((BoundOrigin? Part, short Node))(null, -1), false); // The part, as the signature names it, that names an Origin which a call chooses.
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
                    if (this.PlaceOrigin(place) is not { } origin || callable.Quantified.Own.Contains(origin))
                    {
                        continue;
                    }

                    var at = Stated(origin);
                    if (origin.OwnedType is not null && this.Chooses(origin, callable.Binder, function.Binder))
                    {
                        several |= one.Part is { } part && !ReferenceEquals(part, origin);
                        one = (origin, at);
                    }

                    var leaves = !inner && Leaves(place, i == inputs.Length);
                    var taken = leaves || (keeps && !inner && place.Held && !place.PastShared);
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
            several |= origin.OwnedType is not null && this.Chooses(origin, callable.Binder, null);
            if (!callable.Quantified.Own.Contains(origin) && !Chosen(origin, callable.Binder, null) && Shown(origin, null) is var at && !nodes.Contains(at))
            {
                nodes.Add(at);
                takers.Add(([at], [at]));
            }
        }

        takers.AddRange(past ? [([], [.. nodes])] : []);
        return new([.. nodes], takers, chosen, past || several ? (short)-1 : one.Node);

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
    private HandedPlace[] ClausePlaces(HandedCallable itself, ReadOnlySpan<BoundType> inputs, BoundType result, ContractFlow flow)
    {
        var chosen = new Dictionary<short, (bool Given, bool Taken)>();
        for (var i = 0; i <= inputs.Length; i++)
        {
            foreach (ref readonly var place in this.Positions(i < inputs.Length ? inputs[i] : result))
            {
                if (this.PlaceOrigin(place) is { } origin && Free(origin) && flow.Node(origin) is >= 0 and var node)
                {
                    var known = chosen.GetValueOrDefault((short)node);
                    chosen[(short)node] = (known.Given || place.Exclusive || i < inputs.Length, known.Taken || place.Takes || Leaves(place, i == inputs.Length));
                }
            }
        }

        var leading = Enumerable.Range(0, flow.Origins.Length).Where(x => flow.Origins[x] is { Kind: not OriginKind.Static } origin && !Aside(origin)).Select(static x => (short)x);
        return [.. leading.SelectMany(x => chosen.Where(u => u.Key != x).Select(u => new HandedPlace(x, x, u.Value.Given, u.Value.Taken, u.Key)))];

        // A projection that names an Origin which the call chooses is no choice itself, for its Type may name others: the call gives and takes there, and what comes there leads on.
        bool Free(BoundOrigin origin) => Aside(origin) || this.Chooses(origin, itself.Binder, null);

        // What the call chooses itself: an Origin of the signature, one that it gives for an own Type parameter, and a projection below either.
        bool Aside(BoundOrigin origin) => !itself.Quantified.Given.Contains(origin) && (Chosen(origin, itself.Binder, null) || itself.Quantified.Own.Contains(origin) ||
            (origin.Projection is { Components: [var subject, ..] } && this.OwnedOrigin(subject) is { } root && Aside(root)));
    }

    // SPEC 15.6.4 ("does not quantify itself"), 8.2.3: the Origins of a callable's signature that each call of it chooses by its own Type parameters, and those that none does (QuantifiedOrigins).
    // The call's own stand there for those parameters alone: in a Type that a call gives for one of them, or in the parameter where no call has chosen (TyCtxt.Open), not in its Self or its
    // Contract's arguments, nor in what an identity of the member's Constraints makes one with a part that another declaration has, directly or through a further one. Two identical Types have
    // identical parts, so an identity ties its two sides part by part, and what stands beside a part that is another's is the call's still (`S is (Self.H, Q)`). A projection below a parameter
    // is the call's as the parameter is. The signature may name `static` itself. Only what the member states is read, never what a call's arguments alone make one. Null where an identity has
    // no image: it may tie any. `view`: the one that the signature is read in.
    private QuantifiedOrigins? FormQuantified(HandedCallable callable, RetentionView view)
    {
        if (callable.Member is not { } member)
        {
            return QuantifiedOrigins.None;
        }

        var scope = this.ConstraintScope(member.Target.Declaration);
        if (this.Identities(scope, member) is not { } identities)
        {
            return null;
        }

        if (member.Types.IsEmpty && identities.Count == 0)
        {
            return QuantifiedOrigins.None;
        }

        var given = new HashSet<BoundOrigin>(ReferenceEqualityComparer.Instance) { BoundOrigin.Static }; // What no call of the member chooses.
        given.UnionWith([.. this.PlaceOrigins(member.Self), .. this.PlaceOrigins(member.Declaring)]);
        var ties = new List<(List<BoundOrigin> Here, List<BoundOrigin> With)>(); // What is here is given where something of the other is.
        var walked = new HashSet<(int Left, int Right)>();
        identities.ForEach(x => Tie(x.Left, x.Right));
        foreach (var part in this.TiedParts([.. this.Identities(scope, null)!.SelectMany(static x => new[] { x.Left, x.Right })]))
        {
            var (stated, root) = (part.IsAbstract ? Stated(this.Instantiated(part, member)!) : [], part.AtomRoot);
            if (root is not null && ReferenceEquals((this.OwnedOrigin(root) ?? this.OuterOrigin(root))?.Declaration, member.Target.Declaration))
            {
                ties.AddRange(part.Kind is BoundTypeKind.AssociatedProjection or BoundTypeKind.RestedProjection ? [(stated, Stated(this.Instantiated(root, member)!))] : []);
            }
            else if (!stated.TrueForAll(Array.ConvertAll(this.NamedOrigins(part).ToArray(), x => x.IsOwned ? null : this.InstanceOrigin(x, member)).Contains))
            {
                given.UnionWith(stated); // A known family has there only what the call gives for the Origins that the part names.
            }
        }

        for (var count = -1; count != given.Count;)
        {
            count = given.Count;
            ties.FindAll(x => x.With.Exists(given.Contains)).ForEach(x => given.UnionWith(x.Here));
        }

        var own = new HashSet<BoundOrigin>(member.Types.ToArray().SelectMany(this.PlaceOrigins), ReferenceEqualityComparer.Instance);
        own.ExceptWith(given);
        given.RemoveWhere(x => this.Chooses(x, callable.Binder, null)); // A projection at an Origin of the signature, which each call has at its own.
        return new(own, given);

        // Down the two sides together in the view: each slot of a layer with its counterpart, and where a side ends, all that both have. A hidden Type goes with what
        // the view reads it as.
        void Tie(BoundType left, BoundType right)
        {
            if (!walked.Add((left.Id, right.Id)))
            {
                return;
            }

            var (one, other) = (this.InView(left, view), this.InView(right, view));
            var ends = one.IsAbstract || other.IsAbstract || one.Components.Count != other.Components.Count;
            ties.AddRange((ends ? [[.. Stated(left), .. Stated(right)]] : Slots(one).Zip(Slots(other), Pair)).Select(static x => (x, x)));
            ties.AddRange(new[] { (Hidden: left, Form: one), (Hidden: right, Form: other) }.Where(static x => x.Hidden.IsAbstract).Select(x => (this.StatedOrigins(x.Hidden), this.StatedOrigins(x.Form))));
            for (var i = 0; !ends && i < one.Components.Count; i++)
            {
                Tie((left.IsAbstract ? one : left).Components[i], (right.IsAbstract ? other : right).Components[i]);
            }
        }

        static IEnumerable<BoundOrigin?> Slots(BoundType type) => type.OriginArguments.Append(type.Origin);

        static List<BoundOrigin> Pair(BoundOrigin? one, BoundOrigin? other) => [.. new[] { one, other }.OfType<BoundOrigin>().Where(static x => !x.IsPerCall)];

        List<BoundOrigin> Stated(BoundType type) => [.. this.StatedOrigins(type), .. this.StatedOrigins(this.InView(type, view))];
    }

    // SPEC 15.6.4: the Origins to which the clauses of a callable that a requirement hands lead from one of its signature that a call of it chooses, or gives for a Type
    // parameter of its own, in one step or several. Each clause is a step between the Origins that it names: what it hands in turn, which may be larger each time, is
    // not asked. Null where a Type of one does not substitute.
    private List<BoundOrigin>? LinkedOrigins(HandedCallable callable, RetentionView view)
    {
        if (this.ClauseTypes(callable.Member, view) is not { } clauses)
        {
            return null;
        }

        var signature = this.CallableOrigins(callable.Signature).FindAll(callable.Quantified.Own.Contains);
        var (linked, steps) = (new List<BoundOrigin>(), new List<List<BoundOrigin>>());
        for (var i = 0; i < clauses.Count; i += 2)
        {
            steps.Add(this.ClauseOrigins(clauses.GetRange(i, 2)));
        }

        for (var count = -1; count != linked.Count;)
        {
            count = linked.Count;
            foreach (var step in steps)
            {
                if (step.Exists(x => linked.Contains(x) || this.Chooses(x, callable.Binder, null) || signature.Contains(x)))
                {
                    linked.AddRange(step.Except(linked).ToArray());
                }
            }
        }

        return linked;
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

    // The form that the premises of a view give an abstract part of a Type (InView), another Type than it (SPEC 8.2.3); null for none.
    private BoundType? GivenForm(BoundType part, RetentionView view) => this.InView(part, view) is var form && !ReferenceEquals(form, part) ? form : null;

    // Where a Type may hold a Loan: the Origin at each place, the owned atom of an abstract part among them (PlaceOrigin).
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

            var form = this.GivenForm(part, this.retentionViews.Instantiated);
            if (form is not null)
            {
                this.retentionStoredParts.Add(part);
                this.PlaceOrigins(form).ForEach(origin => this.PremiseNode(environment, origin));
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
    private readonly Dictionary<BoundOrigin, short> index;
    private readonly short[] nodes;
    private readonly bool[] exits;
    private readonly int[] starts;
    private readonly int words;
    private readonly ulong[] ways; // Rows.
    private readonly (short Input, short Position, bool Many)[] exclusive;
    private readonly List<ulong> unseen = new(); // StatedUnseen.
    private Dictionary<int, List<ChosenPart>>? parts; // Choose's, none where no part may be another.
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

    /// <summary>Says that a hidden part at some choice of a callable (SPEC 15.6.4) may be a part of the contract.</summary>
    /// <param name="some">The node of the part at some choice.</param>
    /// <param name="part">The part.</param>
    internal void Choose(int some, ChosenPart part)
    {
        ref var parts = ref CollectionsMarshal.GetValueRefOrAddDefault(this.parts ??= [], some, out _);
        (parts ??= []).Add(part);
    }

    /// <summary>Gets the parts that a hidden part at some choice may be (<see cref="Choose"/>).</summary>
    /// <param name="some">Its node.</param>
    /// <returns>Them.</returns>
    internal ReadOnlySpan<ChosenPart> Parts(int some) => CollectionsMarshal.AsSpan(this.parts?.GetValueOrDefault(some));

    /// <summary>Gets the nodes at which a callable may be given a Loan: those that its signature names, and each one that may stand there (<see cref="Choose"/>).</summary>
    /// <param name="nodes">The nodes that its signature names.</param>
    /// <returns>Them, then the others in order.</returns>
    internal short[] Givers(short[] nodes) => this.With(nodes, static x => x.Given);

    /// <summary>Gets the nodes to which a Loan comes that a callable leaves at others: those, and each one that a form of them brings.</summary>
    /// <param name="nodes">The nodes at which it leaves one.</param>
    /// <returns>Them, then the others in order.</returns>
    internal short[] Takers(short[] nodes) => this.With(nodes, static x => x.Left);

    /// <summary>Gets a callable's nodes at one choice.</summary>
    /// <param name="nodes">The nodes.</param>
    /// <param name="some">The one of its part at some choice.</param>
    /// <param name="bits">What is there at this choice.</param>
    /// <returns>The nodes, with these in the place of that one.</returns>
    internal short[] At(short[] nodes, short some, ulong[] bits)
        => Array.IndexOf(nodes, some) < 0 ? nodes : [.. nodes.Where(x => x != some), .. this.NodesOf(bits)];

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

    private short[] With(short[] nodes, Func<ChosenPart, ulong[]> of)
    {
        if (this.parts is null)
        {
            return nodes;
        }

        var ones = new ulong[this.words];
        foreach (var node in nodes)
        {
            foreach (var part in this.Parts(node))
            {
                for (var word = 0; word < this.words; word++)
                {
                    ones[word] |= of(part)[word];
                }
            }
        }

        Array.ForEach(nodes, node => ones[node >> 6] &= ~(1UL << node));
        return [.. nodes, .. this.NodesOf(ones)];
    }

    // The nodes that have a bit, in order.
    private short[] NodesOf(ulong[] bits) => [.. Enumerable.Range(0, this.origins.Length).Where(x => (bits[x >> 6] & (1UL << x)) != 0).Select(static x => (short)x)];
}
