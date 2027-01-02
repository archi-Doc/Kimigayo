// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Owns what a call's contract is asked in (SPEC 15.6.4, 15.2.3; PLAN G3008): the numbering of a Type's positions by placeholders, so that an
// answer is one per place, not one per Origin that stands there; the doors to what the declarations say of a contract so numbered (Premises,
// formed by Binding.FormContract) with their memo; what a contract hands its body (Handed), each callable with its own graph, and the atoms of
// what such a callable chooses (Choice); and the one question whether a Loan can stand at a hidden position.
// Input: an interned Type and its positions (TyCtxt.Positions); a call's Subst or a callee's Type, the definition that asks and its Semantics
// case. Output: the same Type with a placeholder at each position; the graph, one per callee, numbered Subst, premise scope, case and retention
// state (RetentionKey), so a Loan's Origin is in no key; a proof's answer.
// Invariants: Numbered(type, first) has type's positions, in their order; position i has, at each place where it stands, the placeholder `first + i`,
// one atom per number in this compilation, or `static` where type has it, or the hidden part itself. A placeholder is an Origin of the kind Input
// without a binder: no region, not rigid, not at the top, fixed in every body, of no declaration. One for a region that its body reads as `static`
// (Binding.ReadsStatic) is of the kind Static, an atom of its own as every other: which path of a conformance a call has may rest on that alone (8.9.2; PLAN G2658). A Closure's captures are places of its Type like any
// other (Binding.Positions). Its own graph reads them as its definition states them (ClosureEnvironment), in the Origins that its signature names,
// where only the Type arguments of the instance that closed it are numbered.
// A handed callable's graph is asked for by its reader alone, one level at a time (Handed): an instance that hands a larger one has no last graph, so its reader ends the walk.
// Must not: decide a relation, or give a placeholder to a reader that relates the Origins of a body: a row or a record never names one.
internal sealed partial class TyCtxt
{
    /// <summary>The most positions a contract's graph is asked over: its rows grow with the square. A Type past it is not numbered.</summary>
    internal const int FlowBound = 1024;

    private readonly Dictionary<(BoundType Type, int First), BoundType> numbered = new();
    private readonly List<BoundOrigin> placeholders = new();
    private readonly List<BoundOrigin> staticPlaceholders = new(); // Those of the positions that the body reads as `static` (Binding.ReadsStatic).
    private readonly List<BoundOrigin> choices = [BoundOrigin.Static]; // By number, from 1: `static` itself is none.
    private readonly Dictionary<BoundType, List<(int[] At, BoundType Part)>> numberedParts = new(ReferenceEqualityComparer.Instance); // One Numbered's, by the numbers there.
    private readonly List<FlowPair> contractPairs = new(); // Meet's scratch.

    // Stage 1's graphs (Premises), with the lifetime of the retentions beside it (ResetRetentions) and their key, so one that a read forms
    // while a body binds (Binding.ReceiverIndependence) is kept apart from the whole-body one that A5 reads; and each Subst's numbered one (null: past
    // FlowBound) with the Origin that the Subst has behind each number.
    private readonly Dictionary<RetentionKey, ContractFlow> contracts = new();
    private readonly Dictionary<Subst, (Subst? Numbered, List<BoundOrigin?>? Behind)> numberedInstances = new(ReferenceEqualityComparer.Instance);

    // What a body knows of its names in a view (AddGiven), with the lifetime of the graphs.
    private readonly Dictionary<(ExecutableBody Body, Binding.RetentionView View), List<(BoundOrigin From, BoundOrigin To, BoundOrigin With)>> given = new();

    // Per declared Type's scope, and per conformance path's, the callables that its Constraints state, in the Type's own terms (null: one of them does not substitute).
    private readonly Dictionary<BindingScope, Binding.HandedCallable[]?> statedCallables = new(ReferenceEqualityComparer.Instance);

    /// <summary>Gets a Type with a placeholder at each of its positions: the same shape, whose positions are told apart by their Origins.</summary>
    /// <param name="type">A Type after Bind.</param>
    /// <param name="first">The number of its first position.</param>
    /// <returns>The numbered Type; the Type itself where it has no position, or one past <see cref="FlowBound"/>.</returns>
    internal BoundType Numbered(BoundType type, int first = 0)
    {
        var count = this.Positions(type).Length;
        if (count == 0 || first + count > FlowBound)
        {
            return type;
        }

        if (!this.numbered.TryGetValue((type, first), out var result))
        {
            result = this.Number(type, Enumerable.Range(first, count).ToArray());
            this.numberedParts.Clear();
            this.numbered.Add((type, first), result);
        }

        return result;
    }

    // The atom of a position by its number, `atStatic` or not, and of a place of a Type's general form (Binding.GeneralForm). The slot of one at `static` is the complement of its number: a positive one is a choice's (BoundOrigin.IsChoice).
    internal BoundOrigin Placeholder(int number, bool atStatic)
        => atStatic ? Atom(this.staticPlaceholders, static n => new(OriginKind.Static, slot: ~n, name: $"#{n}"), number) : Atom(this.placeholders, static n => new(OriginKind.Input, slot: n, name: $"#{n}"), number);

    /// <summary>Gets whether a Loan that ends can stand at a hidden position (SPEC 15.2.3, 15.3.4): not where the abstract part is proven Owned
    /// under the premises of the definition that asks, which a block of it may state and the declared Type does not.</summary>
    /// <param name="hidden">The abstract part.</param>
    /// <param name="definition">The definition whose body asks; null for a module's top-level statements.</param>
    /// <returns>Whether one can.</returns>
    internal bool Carries(BoundType hidden, BindingSymbol? definition) => this.Carries(hidden, binding.EffectPremises(definition), null);

    /// <summary>Gets the same of a part of a contract's graph, which a call has at Origins of its own body: a Constraint there names those, none a number of the graph's.</summary>
    /// <param name="hidden">The part, as the graph names it.</param>
    /// <param name="premises">The premises of the body that asks.</param>
    /// <param name="subst">What the call gives the contract; null for a part that is the asking body's own.</param>
    /// <returns>Whether one can.</returns>
    internal bool Carries(BoundType hidden, BindingScope premises, Subst? subst)
        => binding.ProveOwned(binding.PartAtCall(hidden, subst), premises, Binding.QuerySite.AfterPass) != ConstraintProof.Proven;

    /// <summary>Gets what the declarations say of a call's contract (<see cref="ContractFlow"/>): a direct call's, or a function's own where
    /// it has no Subst. A requirement at a Self that is known is read as the function that its call runs (SPEC 8.15).</summary>
    /// <param name="function">The callee, which the Subst targets.</param>
    /// <param name="subst">The call's Subst; null for none.</param>
    /// <param name="owner">The definition whose body asks; null for a module's top-level statements.</param>
    /// <param name="view">The Semantics case it is read in.</param>
    /// <param name="given">The callable that the call gives each input of a Function Type, a Tuple with Unit for every other input; null for none.</param>
    /// <returns>The graph, over the callee's Origins and the placeholders of the Subst's positions.</returns>
    internal ContractFlow Premises(BindingSymbol function, Subst? subst, BindingSymbol? owner, ReadOnlySpan<PairCase> view, BoundType? given = null)
        => this.RunContract(function, subst, null, binding.EffectPremises(owner), view, given);

    /// <summary>Gets what the declarations say of the contract of a callable value (<see cref="ContractFlow"/>): a Closure's, whose call
    /// receiver is input 0; an Item's, its function's; a Function value's or a bounded value's, its signature's, whose own Origins are the
    /// nodes.</summary>
    /// <param name="callee">The callee's Type, with the layer that the call acquires it in.</param>
    /// <param name="signature">The signature that the call names.</param>
    /// <param name="owner">The definition whose body asks; null for a module's top-level statements.</param>
    /// <param name="view">The Semantics case it is read in.</param>
    /// <returns>The graph.</returns>
    internal ContractFlow Premises(BoundType callee, BoundType signature, BindingSymbol? owner, ReadOnlySpan<PairCase> view)
        => this.ValueContract(callee, signature, binding.EffectPremises(owner), view);

    /// <summary>Adds what a body knows of the names that it is given (SPEC 15.6.4): each that its declaration lets outlive another, and, as one, those of each thing that may bring code which the body does not see, for whoever
    /// calls may know them as one: an abstract Type or a Function Type in the Type of a parameter, or a premise (Binding.AbstractNames, HandedBy). Its result is not given to it.</summary>
    /// <param name="definition">The definition whose body asks, which is nested in no other.</param>
    /// <param name="body">Its body.</param>
    /// <param name="cases">The Semantics case it is read in.</param>
    /// <param name="pairs">What receives them: a Loan at the first may come to the second where the third leads there.</param>
    internal void AddGiven(BindingSymbol definition, ExecutableBody body, ReadOnlySpan<PairCase> cases, List<(BoundOrigin From, BoundOrigin To, BoundOrigin With)> pairs)
    {
        if (definition.Declaration is not FunctionKoto declaration)
        {
            return; // An initializer is given no value, so no Loan stands at a name of its scopes.
        }

        var view = new Binding.RetentionView(binding.ConstraintScope(declaration), this.CasesOf((Subst?)null, cases));
        if (!this.given.TryGetValue((body, view), out var known))
        {
            this.given.Add((body, view), known = []);
            this.FormGiven(definition, declaration, body, view, known);
        }

        pairs.AddRange(known);
    }

    /// <summary>Gets the callables that a contract hands its body whose own contract is known, each with what its declarations say of it: a
    /// Closure and an Item. The others are groups (<see cref="ContractFlow.StatedUnseen"/>).</summary>
    /// <param name="flow">The contract's graph.</param>
    /// <returns>The calls that its body may make of them; one through which two of its nodes cannot meet is left out.</returns>
    internal ReadOnlySpan<HandedCall> Handed(ContractFlow flow)
    {
        if (flow.Unread is var (callables, unseen, view))
        {
            var handed = new HandedCall[callables.Length]; // No lambda: it would cost every later question.
            for (var i = 0; i < handed.Length; i++)
            {
                handed[i] = this.CallOf(flow, callables[i].Callable, callables[i].Places, view);
            }

            (flow.Handed, flow.Unread) = (handed, null);
            foreach (var (callable, places) in unseen)
            {
                foreach (var origin in places.Chosen)
                {
                    var (above, into) = this.ChosenAt(flow, callable, origin, view);
                    flow.AddUnseen(places, above, into);
                    places.Takers.Add((above, into));
                }
            }
        }

        return flow.Handed;
    }

    /// <summary>Gets the Origins at each same place of two Types side by side (<see cref="Binding.Pair"/>).</summary>
    /// <param name="left">The one Type.</param>
    /// <param name="right">The other.</param>
    /// <param name="variance">The variance of the place that both stand at.</param>
    /// <param name="pairs">What receives them, emptied first.</param>
    internal void Pair(BoundType left, BoundType right, OriginVariance variance, List<FlowPair> pairs)
    {
        pairs.Clear();
        binding.Pair(left, right, variance, pairs);
    }

    /// <summary>Adds where a Type of one who calls a contract meets the contract's: an operand's its input's, the destination's its result's.</summary>
    /// <param name="type">The caller's Type.</param>
    /// <param name="own">The contract's.</param>
    /// <param name="variance">Covariant for what the call is given, contravariant for what it gives.</param>
    /// <param name="contract">The contract's graph.</param>
    /// <param name="node">The caller's node of an Origin, or -1.</param>
    /// <param name="places">What receives the places.</param>
    internal void Meet(BoundType type, BoundType own, OriginVariance variance, ContractFlow contract, Func<BoundOrigin, short> node, List<HandedPlace> places)
    {
        this.Pair(type, own, variance, this.contractPairs);
        foreach (var (left, right, at) in this.contractPairs)
        {
            if (node(left) is >= 0 and var from && contract.Node(right) is >= 0 and var to)
            {
                places.Add(new(from, (short)to, at != OriginVariance.Contravariant, at != OriginVariance.Covariant));
            }
        }

        this.contractPairs.Clear(); // No scratch holds an Origin of another layer (KimiLibraryShapeTest).
    }

    /// <summary>Gets the Origin at a position of a Type, an abstract part's owned atom among them (<see cref="Binding.PlaceOrigin(in OriginPlace)"/>).</summary>
    /// <param name="place">The position.</param>
    /// <returns>The Origin, or null where the Type names none.</returns>
    internal BoundOrigin? PlaceOrigin(in OriginPlace place) => binding.PlaceOrigin(place);

    /// <summary>Gets each Origin that a Type names at any depth.</summary>
    /// <param name="type">The Type; null for none.</param>
    /// <returns>The Origins, each once, a meet and its operands among them.</returns>
    internal ReadOnlySpan<BoundOrigin> NamedOrigins(BoundType? type) => binding.NamedOrigins(type);

    /// <summary>Gets the names of a Type as a body has them (<see cref="Binding.StatedNames"/>): those at which a Loan may stand there.</summary>
    /// <param name="type">The Type.</param>
    /// <param name="definition">The definition whose body asks; null for a module's top-level statements.</param>
    /// <param name="body">Its body.</param>
    /// <returns>The Origins that it writes, a projection's atom among them, and the content of each Type parameter in it.</returns>
    internal IEnumerable<BoundOrigin> NamesIn(BoundType type, BindingSymbol? definition, ExecutableBody body) => binding.StatedNames(type).Where(x => this.IsNameIn(x, definition, body));

    /// <summary>Adds the meets at which a Type and what it holds store a part (<see cref="Binding.AddStoredMeets"/>).</summary>
    /// <param name="type">The Type.</param>
    /// <param name="node">The node of an Origin, or -1.</param>
    /// <param name="meets">What receives them.</param>
    internal void StoredMeets(BoundType type, Func<BoundOrigin, short> node, List<StoredMeet> meets) => binding.AddStoredMeets(type, node, meets);

    /// <summary>Gets where an Origin that a contract's body names stands in the contract: at its own node, or, for an abstract part of the
    /// definition, at each place of what the contract's instance has there.</summary>
    /// <param name="flow">The contract's graph.</param>
    /// <param name="origin">The Origin, as the body names it.</param>
    /// <returns>The nodes; none where the contract does not show it.</returns>
    internal List<short> NodesOf(ContractFlow flow, BoundOrigin origin)
    {
        var nodes = new List<short>();
        if (flow.Node(origin) is >= 0 and var own)
        {
            nodes.Add((short)own);
        }
        else if (origin.OwnedType is { } hidden && flow.Instance is { } instance && this.Apply(hidden, instance).Type is { } part)
        {
            foreach (ref readonly var place in this.Positions(part))
            {
                if (binding.PlaceOrigin(place) is { } atom && flow.Node(atom) is >= 0 and var node)
                {
                    nodes.Add((short)node);
                }
            }
        }

        return nodes;
    }

    /// <summary>Gets what the nodes of a call's contract stand for at the call (<see cref="OriginBehind"/>): the Closure whose positions its
    /// placeholders count, or the Subst whose values they count, which maps the callee's own Origins too.</summary>
    /// <param name="function">The callee; null for a value.</param>
    /// <param name="subst">The call's Subst.</param>
    /// <param name="value">The Type of a callee that is a value, else null.</param>
    /// <param name="cases">The Semantics case that the call is read in.</param>
    /// <returns>Both, as the graph of the function that runs was asked for.</returns>
    internal (BoundType? Closure, Subst? Subst) BehindContract(BindingSymbol? function, Subst? subst, BoundType? value, ReadOnlySpan<PairCase> cases)
    {
        if (value is not null && Binding.CallableCore(value) is { Kind: BoundTypeKind.FunctionItem, Symbol: { } itself } item)
        {
            (function, subst) = (itself, this.SubstOfItem(item));
        }
        else if (value is not null && Closure(value) is { } closure)
        {
            return (closure, null);
        }

        subst = subst is null ? null : this.HeldCase(subst, cases);
        if (function is not null && subst is not null && this.RequirementImplementation(function, subst) is { Kind: RequirementTargetKind.Body } runs)
        {
            subst = runs.Subst;
        }

        return (null, subst);
    }

    /// <summary>Gets the Origin of the calling body that a node of a contract stands for.</summary>
    /// <param name="origin">The node's Origin, no meet.</param>
    /// <param name="behind">What the call gives the contract (<see cref="BehindContract"/>); of a destroyed part, the Type of its Place as what the placeholders count.</param>
    /// <returns>The Origin; null for a hidden part.</returns>
    internal BoundOrigin? OriginBehind(BoundOrigin origin, in (BoundType? Closure, Subst? Subst) behind)
    {
        if (origin.OwnedType is not null)
        {
            return null;
        }

        var atStatic = origin.Kind == OriginKind.Static;
        var number = atStatic ? ~origin.Slot : origin.Slot;
        if (number < 0 || number >= (atStatic ? this.staticPlaceholders : this.placeholders).Count || !ReferenceEquals(this.Placeholder(number, atStatic), origin))
        {
            return behind.Subst is { } subst ? binding.InstanceOrigin(origin, subst) : origin;
        }

        if (behind.Subst is null && this.Positions(behind.Closure) is var places && number < places.Length)
        {
            return places[number].Origin;
        }

        return this.NumberedInstance(behind.Subst, out var given) && number < given.Behind?.Count ? given.Behind[number]
            : throw new InvalidOperationException($"No value of the call has the position {origin.Slot} (InternalInvariant).");
    }

    /// <summary>Gets the Origins of the calling body that a function item's own Type gives its function, one for each number (<see cref="OriginBehind"/>).</summary>
    /// <param name="callable">The item's Type; any other gives none here.</param>
    /// <param name="cases">The Semantics case that the call is read in.</param>
    /// <returns>The Origins, null for a hidden part.</returns>
    internal List<BoundOrigin?> GivenByItem(BoundType callable, ReadOnlySpan<PairCase> cases)
        => this.NumberedInstance(this.BehindContract(null, null, callable, cases).Subst, out var given) ? given.Behind ?? [] : [];

    /// <summary>Gets what stands in a part of a callable's signature for an Origin that each call of it chooses (<see cref="BoundOrigin.IsChoice"/>).</summary>
    /// <param name="number">The number of that Origin in the part, from 1.</param>
    /// <returns>Its atom.</returns>
    internal BoundOrigin Choice(int number) => Atom(this.choices, static n => new(OriginKind.Static, slot: n, name: $"some{n}"), number);

    // Whether an input of a member has a Function part, by which its contract may relate Origins that no premise does, as by a clause.
    internal bool HandsFunctions(Subst? member)
        => member is { Target.Declaration: FunctionKoto } && Array.Exists(this.Declared(member.Target)[..^1], type => !this.HandedCallables(type, out _).IsEmpty);

    // SPEC 15.6.4, 8.6.4: a member with clauses, or with a Function part, that a contract hands its body, whose own Type parameters no call has given: each call chooses them,
    // so each stands for itself, and a clause or a part that names one is read.
    internal Subst? Open(Subst? member)
    {
        return member is { Types.IsEmpty: true, Target.Schema.GenericSlots.Count: > 0 } && (Binding.StatesClauses(member) || this.HandsFunctions(member))
            ? this.AsDeclared(member.Target, member.Self, member.Declaring) : member;
    }

    // Whether an Origin is a name of a body at which a Loan may stand.
    private bool IsNameIn(BoundOrigin name, BindingSymbol? definition, ExecutableBody body)
        => name.Kind != OriginKind.Static && !this.IsCalleeOrigin(name, null, body) && (name.OwnedType is not { } hidden || this.Carries(hidden, definition));

    // The atom of a number: one per compilation, so two Types numbered alike are one Type.
    private static BoundOrigin Atom(List<BoundOrigin> atoms, Func<int, BoundOrigin> create, int number)
    {
        while (atoms.Count <= number)
        {
            atoms.Add(create(atoms.Count));
        }

        return atoms[number];
    }

    // The scope of a declaration's own Constraints without those around it: `scope` is its ConstraintScope, that of a declaration around it where it states none.
    private static BindingScope OwnScope(BindingScope scope, Koto declaration)
        => new(scope.Owner, scope.Declaration) { Constraints = ReferenceEquals(scope.Owner, declaration) ? scope.Constraints : null };

    private void FormGiven(BindingSymbol definition, FunctionKoto declaration, ExecutableBody body, Binding.RetentionView view, List<(BoundOrigin From, BoundOrigin To, BoundOrigin With)> pairs)
    {
        var flow = this.Premises(definition, null, definition, view.Cases);
        for (var from = 0; from < flow.Origins.Length; from++)
        {
            for (var to = 0; to < flow.Origins.Length; to++)
            {
                if (from != to && flow.Has(flow.Rows, from, to) && Known(flow.Origins[from]) && Known(flow.Origins[to]))
                {
                    pairs.Add((flow.Origins[from], flow.Origins[to], flow.Origins[to]));
                }
            }
        }

        this.retentionBounds.Clear();
        this.retentionSubjects.Clear();
        if (this.Instances(definition, null, out var inputs) is null ||
            !binding.HandedSignatures(this.StatedScope(definition), inputs, [], this.retentionBounds, this.retentionSubjects, Binding.KeptCases(declaration, null, view.Cases)))
        {
            return; // A signature that did not form, or is past a limit: its own record stands, or whoever calls has the limit's.
        }

        var groups = binding.AbstractNames(declaration, null, inputs, view);
        groups.AddRange(this.HandedBy(this.InputsInView(inputs, view), BoundType.Unit, null, null, view).Where(static x => x.Row != Binding.HandedRow.Visible).Select(x => binding.NamesOf(x.Signature).Concat(x.Instance is { } value ? binding.NamesOf(value) : []).Distinct().ToList()));
        foreach (var group in groups)
        {
            _ = group.RemoveAll(x => !Known(x));
            for (var i = 0; group.Count > 1 && i < group.Count; i++)
            {
                var next = group[(i + 1) % group.Count];
                pairs.Add((group[i], next, next));
            }
        }

        bool Known(BoundOrigin name) => this.IsNameIn(name, definition, body);
    }

    // SPEC 15.6.4: a callable that a call gives, whose own contract is known, as one more call that the body makes: a Loan goes into it where the signature asked for
    // (the bound's) takes one, through it as its own contract leads, and out of it only where the signature asked for lets any
    // callable leave one (`shown`, Binding.CallableNodes).
    private HandedCall CallOf(ContractFlow flow, Binding.HandedCallable callable, CallableFlow shown, Binding.RetentionView view)
    {
        var own = this.ValueContract(callable.Instance!, Binding.CallableCore(callable.Instance) is { Kind: BoundTypeKind.Function } its ? its : callable.Signature, view.Premises!, view.Cases);
        if (own.Origins.IsEmpty)
        {
            return new(own, [], []);
        }

        var places = new List<HandedPlace>();
        var chosen = new List<BoundOrigin>(); // By number after the contract's nodes.
        var inputs = Inputs(callable.Signature);
        for (var (i, first) = (0, inputs.Length - own.Inputs); i < own.Inputs; i++)
        {
            // An Item has no call receiver, which the signature of a bound has at 0 (RecordOf); a Closure's is in the layer of its own body.
            var there = i > 0 || callable.Instance is not { } value || Closure(value) is null ? inputs[i + first]
                : own.Type(0) is { Kind: BoundTypeKind.Semantics } layer ? this.Reference(layer.Semantics, value) : value;
            this.Meet(there, own.Type(i), OriginVariance.Covariant, own, Stated, places);
        }

        this.Meet(callable.Signature.Components[1], own.Type(ContractFlow.Result), OriginVariance.Contravariant, own, Stated, places);
        places = places.ConvertAll(x => x with { Taken = x.Taken && Takes(x.Node) });

        // The body decides by these what a callable does that this one's own contract hands it; without such a one the places above say all that it relates.
        var given = own is { StatedUnseen.IsEmpty: true, Unread: null, Handed.Length: 0 } ? [] : new List<(BoundOrigin Name, short Node)>(callable.Given ?? []);
        var behind = given.Count > 0 ? this.BehindContract(null, null, callable.Instance, view.Cases) : default;
        for (var i = 0; i < own.Origins.Length && given.Count > 0; i++)
        {
            var origin = own.Origins[i];
            var name = own.Node(origin) != i ? null : behind.Subst is null || origin.Operands.Count > 0 ? origin : this.OriginBehind(origin, behind);
            if (given.FindIndex(x => ReferenceEquals(x.Name, name)) is >= 0 and var met)
            {
                places.Add(new(given[met].Node, (short)i, Given: true, Taken: true));
                given.RemoveAt(met);
            }
        }

        this.TakeChosen(flow, callable, chosen, places, view);
        return new(own, [.. places], []);

        bool Takes(short node) => node < flow.Origins.Length ? shown.Takers.Exists(x => Array.IndexOf(x.Into, node) >= 0) : shown.Chosen.Contains(chosen[node - flow.Origins.Length]);

        short Stated(BoundOrigin origin)
        {
            if (!Binding.NamesPerCall(origin, callable.Binder))
            {
                return this.NodeOf(flow, callable, origin);
            }

            chosen.Add(origin);
            return (short)(flow.Origins.Length + chosen.Count - 1);
        }
    }

    // SPEC 15.6.4, 15.3.7: the places at Origins that the asked signature chooses per call, numbered after the contract's nodes: what is left there comes to
    // each node that the body may choose (ChosenAt; with none above, what the callable's own row leads there tells it: HandedPlace.Node), and what is given there
    // leads on by the signature's own premises alone, which the contract has.
    private void TakeChosen(ContractFlow flow, in Binding.HandedCallable callable, List<BoundOrigin> chosen, List<HandedPlace> places, Binding.RetentionView view)
    {
        var count = flow.Origins.Length;
        var gives = places.Exists(x => x.Given && x.Node < count);
        for (var i = places.Count - 1; i >= 0; i--)
        {
            var place = places[i];
            if (place.Node >= count)
            {
                places.RemoveAt(i);
                short[] into = !gives || !place.Taken ? [] : this.ChosenAt(flow, callable, chosen[place.Node - count], view).Into is { Length: > 0 } nodes ? nodes : [-1];
                foreach (var node in into)
                {
                    places.Add(new(node, place.Own, Given: false, Taken: true));
                }
            }
        }
    }

    // SPEC 15.6.4, 15.3.7: what a callable leaves at an Origin that its signature chooses per call. Its contract was compared with the signature for every
    // choice, so a Loan comes there only from what outlives the meet of all that the signature has above it (Above, the contract's nodes; with none,
    // nothing does), and goes on to each node that the body may choose there, one that all of these outlive (Into: the first ones, which stand for all,
    // since the rows are closed); a hidden part is none, for a place of it holds a value of its own Type alone. A hidden part that names an Origin which
    // the signature chooses stands above at some choice (NodeOf). The contract that the callable is itself has a node for the Origin. A signature that chooses more Origins than a graph has
    // nodes (FlowBound) has none, while the contract is whole without them: with none given above, every node may be chosen and has every Loan.
    private (short[] Above, short[] Into) ChosenAt(ContractFlow flow, in Binding.HandedCallable callable, BoundOrigin origin, Binding.RetentionView view)
    {
        var signature = callable.Signature;
        var itself = flow.Shows(origin);
        var asked = itself ? flow : this.ValueContract(signature, signature, view.Premises!, view.Cases);
        var (at, above) = (asked.Node(origin), new List<short>());
        var whole = at >= 0 && asked.State == FlowState.Whole;
        for (var x = 0; whole && x < asked.Shown; x++)
        {
            var from = asked.Origins[x];
            var own = Binding.NamesPerCall(from, callable.Binder) || Binding.NamesPerCall(from, signature.Binder);
            if (!own && asked.Proven(x, at) && this.NodeOf(flow, callable, from) is var node)
            {
                above.Add(node >= 0 ? node : throw new InvalidOperationException($"`{from.Name}` of a handed signature has no node in its contract (InternalInvariant)."));
            }
        }

        if (whole && (itself || above.Count == 0))
        {
            return ([.. above], above.Count == 0 ? [] : [(short)at]);
        }

        var open = Enumerable.Range(0, flow.Origins.Length).Where(x => flow.Origins[x].OwnedType is null && above.TrueForAll(y => flow.Proven(y, x))).ToArray();
        return ([.. above], [.. open.Where(x => !Array.Exists(open, y => y != x && flow.Proven(y, x) && (y < x || !flow.Proven(x, y)))).Select(static x => (short)x)]);
    }

    // The node by which a contract shows an Origin of a callable's signature, one that no call of it chooses (Binding.ChoiceOf); -1 for none.
    private short NodeOf(ContractFlow flow, in Binding.HandedCallable callable, BoundOrigin origin)
        => (short)flow.Node(flow.Shows(origin) ? origin : binding.ChoiceOf(origin, callable.Binder, callable.Signature.Binder));

    // The graph of a callable value under the premises its Types are read in (Premises, RecordOf's rule for one that is handed over).
    private ContractFlow ValueContract(BoundType callee, BoundType signature, BindingScope premises, ReadOnlySpan<PairCase> view)
    {
        if (Binding.CallableCore(callee) is { Kind: BoundTypeKind.FunctionItem, Symbol: { } function } item)
        {
            return this.RunContract(function, this.SubstOfItem(item), HeldType(item), premises, view);
        }

        if (Closure(callee) is { } closure)
        {
            return this.Positions(closure).Length > FlowBound ? ContractFlow.PastNodes : this.ClosurePremises(this.Numbered(closure), premises, view);
        }

        var bounded = this.BoundedReceiver(callee);
        var key = this.ContractKey(null, signature, null, new(premises, this.CasesOf(callee, signature, view)), bounded: bounded);
        if (!this.contracts.TryGetValue(key, out var flow))
        {
            var inputs = this.InputsInView(bounded is null ? Inputs(signature) : [bounded, .. Inputs(signature)], key.View);
            var result = binding.InView(signature.Components[1], key.View);
            this.retentionBounds.Clear();
            this.retentionSubjects.Clear();
            flow = binding.FormContract(null, inputs, result, null, null, this.HandedBy(inputs, result, null, this.Unseen(inputs, result, signature.Binder, bounded is null ? signature : null), key.View), key.View, [.. Inputs(signature), signature.Components[1]]);
            this.contracts.Add(key, flow);
        }

        return flow;
    }

    // The graph of the function that a call runs in a view: the witness of a requirement at a Self that is known (SPEC 8.15).
    private ContractFlow RunContract(BindingSymbol callee, Subst? subst, BoundType? held, BindingScope premises, ReadOnlySpan<PairCase> cases, BoundType? given = null)
    {
        subst = subst is null ? null : this.HeldCase(subst, cases);
        return subst is not null && this.RequirementImplementation(callee, subst) is { Kind: RequirementTargetKind.Body } runs
            ? this.Contract(runs.Target!, runs.Subst, held, premises, cases, given) : this.Contract(callee, subst, held, premises, cases, given);
    }

    // A declared callee's graph under its Subst numbered (NumberedInstance), `held` the Type instance that holds an Item. The key's Signature is
    // that instance, or what a direct call gives (`taken`). What a requirement at an abstract Self runs, its call does not see; its
    // graph is its own declaration's as every other callee's, a virtual and an open key's among them (Binding.AbstractNames).
    private ContractFlow Contract(BindingSymbol callee, Subst? subst, BoundType? held, BindingScope premises, ReadOnlySpan<PairCase> cases, BoundType? taken = null)
    {
        if (!this.NumberedInstance(subst, out var numbered))
        {
            return ContractFlow.PastNodes;
        }

        var types = numbered.Numbered;
        var scope = taken is { HasAbstractPart: true } ? premises : this.InstanceScope(types, callee.Declaration, premises);
        var key = this.ContractKey(callee, held ?? taken, types, new(scope, this.CasesOf(types, cases, taken)));
        if (!this.contracts.TryGetValue(key, out var flow))
        {
            flow = ContractFlow.PastStorage;
            var declaration = (FunctionKoto)callee.Declaration;
            if (this.Instances(callee, types, out var inputs) is { } result)
            {
                this.retentionBounds.Clear();
                this.retentionSubjects.Clear();
                var given = this.RunsUnseen(callee, types) ? null : taken;
                var declared = this.Declared(callee);
                var stated = binding.HandedSignatures(this.StatedScope(callee), given is null ? declared : [], given is null ? [] : declared, this.retentionBounds, this.retentionSubjects, Binding.KeptCases(declaration, types, key.View.Cases));
                var view = this.InstanceView(declaration, declaration.IsDestructor ? [AdtDef.ReceiverType(binding, declaration)!] : this.Declared(callee), types, key.View);
                if (stated && this.HandedInstances(types, view))
                {
                    BoundType[] written = [.. inputs, result, .. types?.BoundTypes ?? []];
                    (inputs, result) = (this.InputsInView(inputs, view), binding.InView(result, view));
                    if (declaration.IsRequirement && types is { Self.HasAbstractPart: false, Declaring: not null })
                    {
                        this.AddRunning(types, view);
                    }

                    var handed = this.HandedBy(inputs, result, this.IsNested(callee) ? null : types?.Declaring, null, view, given);
                    flow = binding.FormContract(declaration, inputs, result, types, held, handed, view, written);
                }
            }

            this.contracts.Add(key, flow);
        }

        return flow;
    }

    // The scope of the Constraints that a contract states: those around the callee too, but of a nested body its own alone (SPEC 15.6.4).
    private BindingScope StatedScope(BindingSymbol callee)
        => binding.ConstraintScope(callee.Declaration) is var scope && this.IsNested(callee) ? OwnScope(scope, callee.Declaration) : scope;

    // A numbered Closure's graph: its definition's signature and environment under the context, its call receiver at input 0.
    private ContractFlow ClosurePremises(BoundType closure, BindingScope premises, ReadOnlySpan<PairCase> cases)
    {
        var (definition, instance, receiver) = ((FunctionKoto)closure.Symbol!.Declaration!, closure.InstanceContext, this.ClosureReceiverIn(closure));
        var key = this.ContractKey(null, closure, instance, new(this.InstanceScope(instance, definition, premises), this.CasesOf(closure, cases)), closure.Symbol, receiver);
        if (!this.contracts.TryGetValue(key, out var flow))
        {
            flow = ContractFlow.PastStorage;
            if (this.SignatureFormed(closure.Symbol!) && binding.ClosureDefinitionSignature(closure) is { } signature &&
                this.ClosureEnvironment(closure) is { } environment &&
                binding.HandedSignatures(this.StatedScope(closure.Symbol!), this.Declared(closure.Symbol!), [], this.retentionBounds, this.retentionSubjects, Binding.KeptCases(definition, instance, key.View.Cases)))
            {
                var view = this.InstanceView(definition, [.. this.Declared(closure.Symbol!), .. this.DefinitionEnvironment(definition)], instance, key.View);
                if (this.HandedInstances(instance, view))
                {
                    var (inputs, result) = (this.InputsInView([binding.ClosureReceiver(definition, receiver, environment), .. Inputs(signature)], view), binding.InView(signature.Components[1], view));
                    flow = binding.FormContract(definition, inputs, result, instance, HeldType(closure), this.HandedBy(inputs, result, null, null, view), view, [.. Inputs(signature), signature.Components[1]]);
                }
            }

            this.contracts.Add(key, flow);
        }

        return flow;
    }

    // The list of what a contract hands its body, each with the reading that its row takes: what Binding.HandedSignatures found, instantiated
    // (retentionBounds), the Function parts of the instance's Types (InstanceParts), what the declared Types among them state of their own
    // arguments (AddStated), and a Function value itself, whose call does not see what runs (Unseen). `given`: the callable that the call gives an input of a Function Type (Premises), which stands in the list for that
    // input's own part, as one that a Callable bound names does (SPEC 15.6.4): it does what its own signature says, met by the one asked for, and a call of it may give what that shows (InstanceParts).
    private Binding.HandedCallable[] HandedBy(ReadOnlySpan<BoundType> asked, BoundType result, BoundType? declaring, Binding.HandedCallable? callee, Binding.RetentionView view, BoundType? given = null)
    {
        var handed = this.retentionBounds;
        BoundType[] inputs = [.. asked];
        for (var i = 0; i < given?.Components.Count && i < inputs.Length; i++)
        {
            if (given.Components[i] is { Kind: not BoundTypeKind.Primitive } value && Binding.CallableCore(inputs[i]) is { Kind: BoundTypeKind.Function } signature)
            {
                handed.Add(new(null, signature, signature.Binder, value, null, null));
                inputs[i] = BoundType.Unit;
            }
        }

        BoundType[] types = [.. inputs, result, .. declaring is null ? [] : (BoundType[])[declaring], .. handed.ConvertAll(static x => x.Signature)];
        this.InstanceParts(inputs, result, declaring, view);
        foreach (var part in this.Bounded(types, view))
        {
            this.AddStated(part, binding.ConstraintScope(part.Symbol!.Declaration), view);

            // SPEC 15.6.4, 16.3: that a value of a Type argument can be destroyed is a Constraint of each callee, proven by the declaration of each Type whose `drop` that runs. One that states the Type itself assumes what the `drop` does.
            if (Drops(part) && !ReferenceEquals(part, declaring))
            {
                var drop = AdtDef.DestructorSymbol(part)!;
                this.AddBound(this.Unseen([this.DestructionReceiver(part)], BoundType.Unit, drop.Declaration, this.Intern(BoundTypeKind.FunctionItem, drop, SemanticsKind.Owner, [part])));
            }
        }

        List<Binding.HandedCallable> read = [.. handed.Select(x => x with { Row = this.RowOf(x) })];
        if (callee is { } itself)
        {
            read.Add(itself); // Erased: a Function value's own part is not met by its Type once more (RowOf).
        }

        return [.. read];
    }

    // The callee of a contract as one that it hands its body: its whole signature, whose per-call Origins `binder` binds; `value`: the Function Type that the
    // call shows for it, null for a value of an abstract Type.
    private Binding.HandedCallable Unseen(BoundType[] inputs, BoundType result, Koto? binder, BoundType? value)
        => new(null, this.Intern(BoundTypeKind.Function, null, SemanticsKind.Owner, [inputs.Length == 0 ? BoundType.Unit : this.Tuple(inputs), result]), binder, value, null, null);

    // The declared Types that the Types hold at any depth, each once, by the forms that the view gives: of a Closure what it captured, as its own Type names it, which its destruction destroys (SPEC 16.3).
    // Past FlowBound Types the list of the functions is a subject (HandedFunctions), so nothing is decided by this one.
    private HashSet<BoundType> Bounded(BoundType[] types, Binding.RetentionView view)
    {
        var (bounded, met, held) = (new HashSet<BoundType>(ReferenceEqualityComparer.Instance), new HashSet<BoundType>(ReferenceEqualityComparer.Instance), new Queue<BoundType>(types));
        while (met.Count <= FlowBound && held.TryDequeue(out var type))
        {
            if (!met.Add(type))
            {
                continue;
            }

            _ = this.HandedCallables(type, out _);
            var parts = this.handedCallables[type];
            bounded.UnionWith(parts.Bounded);
            Array.ForEach(parts.Callables, x => Array.ForEach(x.Kind == BoundTypeKind.Closure ? (BoundType[])x.Components : [], held.Enqueue));
            Array.ForEach(Array.FindAll(Array.ConvertAll(parts.Hidden, x => binding.InView(x, view)), x => binding.Readable(x, binding.PrepareTypeStorage(x))), held.Enqueue);
        }

        return bounded;
    }

    // SPEC 15.6.4 (rule R, the law of a Type): what a declared Type's own Constraints state of its arguments, a body that is given a value of it
    // may do through the Type's members and its destruction: its Callable bounds at those arguments. `scope`: the
    // Type's own, or that of a path of its conformance.
    private void AddStated(BoundType type, BindingScope scope, Binding.RetentionView view)
    {
        if (!this.Positions(type).IsEmpty)
        {
            this.StatedIn(type, scope, view)?.ForEach(this.AddBound);
        }
    }

    private void AddBound(Binding.HandedCallable handed)
    {
        if (!this.retentionBounds.Exists(x => x with { Declared = null } == handed))
        {
            this.retentionBounds.Add(handed);
        }
    }

    // What `scope` states, at the arguments that the Type has; null where one of them does not substitute: then the Type is a subject.
    private List<Binding.HandedCallable>? StatedIn(BoundType type, BindingScope scope, Binding.RetentionView view)
    {
        var instance = this.Intern(type.Symbol!, null, null, (BoundType[])type.Components, type.LengthArguments, type.OriginArguments.ToArray(), []);
        var handed = this.Stated(type.Symbol!.Declaration, scope) is { } stated ? Array.ConvertAll(stated, x => this.HandedInstance(x, instance, view)) : [null];
        if (Array.Exists(handed, static x => x is null))
        {
            this.retentionSubjects.Add((type, view.Cases));
            return null;
        }

        return [.. handed.Select(static x => x!.Value with { Declared = null })];
    }

    // The callables that the premises of `scope` state (HandedSignatures), once per scope: a declared Type's, a path's of its conformance, or a
    // callee's own, without those around it, whose Types its view asks for (InstanceView). The walk begins with the Types that
    // the clauses name, for all three: a Type may have a bound by an identity alone, of which no fact speaks (SPEC 8.2.3). It begins with what a declared Type
    // stores too, its base, Fields and payloads: a law of a family (SPEC 8.5.3) is a bound of the value that stands there (SPEC 15.6.4, "in a value that holds it").
    private Binding.HandedCallable[]? Stated(Koto declaration, BindingScope scope)
    {
        if (declaration is FunctionKoto && !ReferenceEquals(scope.Owner, declaration))
        {
            return []; // The scope is that of a declaration around it: it states nothing itself.
        }

        if (!this.statedCallables.TryGetValue(scope, out var stated))
        {
            var found = new List<Binding.HandedCallable>();
            var premises = declaration is FunctionKoto ? OwnScope(scope, declaration) : scope;
            var stored = HirTables.Symbol(declaration)?.Adt?.Types.Select(HirTables.TypeOf).OfType<BoundType>() ?? [];
            stated = binding.HandedSignatures(premises, [], [.. binding.NamedTypes(premises), .. stored], found, [], []) ? [.. found] : null;
            this.statedCallables.Add(scope, stated);
        }

        return stated;
    }

    // SPEC 15.6.4, 8.8.2: what runs for a requirement at a known Self was checked in the scope of its conformance, whose premises the requirement does not
    // state: the callables of the Type's Constraints and of the conditions of its paths. One member serves every path (8.9.2) and is bound once, so what a
    // condition states counts only where every path states a callable.
    private void AddRunning(Subst requirement, Binding.RetentionView view)
    {
        foreach (var paths in binding.EvidencePaths(requirement))
        {
            var byPath = new List<List<Binding.HandedCallable>?>(); // Null: not known, past the height limit or where one does not substitute.
            foreach (var path in paths)
            {
                if (path.Type is { } type)
                {
                    this.AddStated(type, binding.ConstraintScope(type.Symbol!.Declaration), view);
                    byPath.Add(this.StatedIn(type, path.Scope, view));
                }
                else
                {
                    this.retentionSubjects.Add((requirement.Self!, view.Cases));
                    byPath.Add(null);
                }
            }

            if (byPath.TrueForAll(static x => x is not { Count: 0 }))
            {
                byPath.ForEach(stated => stated?.ForEach(this.AddBound));
            }
        }
    }

    // A Subst whose values are numbered one after another, its Types, its Self and its declaring Type, without its Origins: those stay the
    // callee's own. Two values that a premise relates are related by it, not by a number, and so are two places of one of these Types, which are
    // numbered apart also where the call has one Origin for both (Binding.Apart; 15.6.4; PLAN G3471). The Type instance that holds a nested definition stays,
    // as a Closure's does (NumberContext): it is of the frames around the definition, whose regions relate its Origins. False past FlowBound.
    private bool NumberedInstance(Subst? subst, out (Subst? Numbered, List<BoundOrigin?>? Behind) result)
    {
        result = default;
        if (subst is null || this.numberedInstances.TryGetValue(subst, out result))
        {
            return subst is null || result.Numbered is not null;
        }

        List<BoundOrigin?> behind = [];
        var types = new BoundType[subst.Types.Length];
        for (var i = 0; i < types.Length; i++)
        {
            types[i] = Apart(subst.Types[i])!;
        }

        var (self, declaring) = (Apart(subst.Self), this.EnclosingDeclaration(subst.Target) is null ? Apart(subst.Declaring) : subst.Declaring);
        result = (behind.Count > FlowBound ? null : this.Intern(subst.Target, self, declaring, types, subst.Lengths, [], []), behind);
        this.numberedInstances.Add(subst, result);
        return result.Numbered is not null;

        BoundType? Apart(BoundType? type) => type is null ? null : binding.Apart(type, subst.Target.Declaration, behind);
    }

    // The Type part by part, `at` the number of each of its positions: the numbers of a component's are those of the positions that they stand for
    // (ComponentPositions), so two places that are one position have one number. A part that stands at the same numbers again is made once. A
    // Closure's Origin arguments are what its signature names, no places of the value.
    private BoundType Number(BoundType type, ReadOnlySpan<int> at)
    {
        var hidden = type.IsAbstract && !type.IsPairLayer;
        if (at.IsEmpty || (hidden && Binding.NamedArguments(type) == 0))
        {
            return type;
        }

        ref var slot = ref CollectionsMarshal.GetValueRefOrAddDefault(this.numberedParts, type, out _);
        var made = slot ??= [];
        foreach (var (numbers, part) in made)
        {
            if (at.SequenceEqual(numbers))
            {
                return part;
            }
        }

        var closure = type.Kind == BoundTypeKind.Closure;
        var (origin, own) = (type.Origin, hidden ? 1 : 0); // The abstract part's own place is the first.
        if (!hidden && Binding.HasOwnPosition(type))
        {
            origin = this.Place(binding.OuterOrigin(type), at[this.OwnPosition(type, own++)]);
        }

        var origins = (BoundOrigin[])[.. type.OriginArguments];
        for (var i = 0; i < origins.Length && !closure; i++)
        {
            origins[i] = this.Place(origins[i], at[this.OwnPosition(type, own++)]);
        }

        // An abstract part's components are its subject and its Contract reference, no parts of its value: they hold no position, but what the subject names stands at the part's own.
        var components = (BoundType[])[.. type.Components];
        if (hidden && Binding.NamedArguments(type) > origins.Length)
        {
            var numbers = new int[this.Positions(components[0]).Length];
            for (var i = Binding.NamedArguments(components[0]); i > 0; i--)
            {
                numbers[this.OwnPosition(components[0], i)] = at[this.OwnPosition(type, origins.Length + i)];
            }

            components[0] = this.Number(components[0], numbers);
        }

        for (var i = 0; i < components.Length && !hidden; i++)
        {
            var map = this.ComponentPositions(type, i);
            var numbers = new int[map.Count];
            for (var p = 0; p < numbers.Length; p++)
            {
                numbers[p] = at[map.Of(p)[0]];
            }

            components[i] = this.Number(components[i], numbers);
        }

        var result = this.Rebuild(closure ? this.NumberContext(type, at) : type, components, origin, origins);
        made.Add((at.ToArray(), result));
        return result;
    }

    // A Closure under the numbered Type arguments of the function's instance that closed it, which its captures' Types name: an Origin of an argument
    // has the number of the position at which the captures have it. An argument with an Origin that no capture has stays as it is, and so does a
    // Type's instance (HeldType), which no capture names.
    private BoundType NumberContext(BoundType closure, ReadOnlySpan<int> at)
    {
        if (closure.InstanceContext is not { } context || HeldType(closure) is not null)
        {
            return closure;
        }

        var types = context.Types.ToArray();
        for (var i = 0; i < types.Length; i++)
        {
            var places = this.Positions(types[i]);
            var numbers = new int[places.Length];
            var shown = true;
            for (var p = 0; shown && p < places.Length; p++)
            {
                if (places[p].Origin is { Kind: not OriginKind.Static } origin)
                {
                    var held = this.HeldAt(closure, origin);
                    shown = held >= 0;
                    numbers[p] = shown ? at[held] : 0;
                }
            }

            types[i] = shown && types[i] is { } type ? this.Number(type, numbers) : types[i];
        }

        return binding.WithContext(closure, this.Intern(context.Target, context.Self, context.Declaring, types, context.Lengths, context.Origins, context.Inputs));
    }

    // The first position of a Closure's captures with an Origin, or -1.
    private int HeldAt(BoundType closure, BoundOrigin origin)
    {
        var places = this.Positions(closure);
        for (var i = 0; i < places.Length; i++)
        {
            if (ReferenceEquals(places[i].Origin, origin))
            {
                return i;
            }
        }

        return -1;
    }

    private BoundOrigin Place(BoundOrigin? origin, int number) => origin is { Kind: OriginKind.Static } ? origin : this.Placeholder(number, origin is not null && binding.ReadsStatic(origin));
}
