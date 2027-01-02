// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // Requests nested in an environment's construction, such as a Type normalized while its premises are extracted, take the
    // next environment; a deeper nesting means the construction depends on itself and is never a negative answer.
    private const int MaxOriginPremiseDepth = 16;

    // The rules EqualOrigins' proof rests on none of: the result's premise, a Type identity's, an anchor's top reading, a local's rows, a region's
    // value, a handed relation and conformance evidence.
    private static readonly OriginPremiseRules NotOfTypes = OriginPremiseRules.Of(OriginPremiseRule.Result).With(OriginPremiseRule.Identity).With(OriginPremiseRule.Anchor)
        .With(OriginPremiseRule.LocalPlace).With(OriginPremiseRule.Value).With(OriginPremiseRule.Handed).With(OriginPremiseRule.Evidence);

    // One reusable premise environment per active proof request (PLAN G74).
    private readonly List<OriginPremiseEnvironment> originPremiseEnvironments = new();

    // PLAN G778: the premise session, open while a judge that makes many requests runs (OpenPremiseSession).
    private readonly OriginPremiseSession premiseSession = new();

    // PremisesProveStatic's published fact per signature (SourceRef.Written) and BindDeclarations run: the signature's entry with
    // `static` marks it formed, each other entry is a declaration Origin its premises prove `static`.
    private readonly HashSet<(SourceRef Signature, BoundOrigin Origin)> staticPremises = new();
    private readonly List<(BoundType Written, BoundType Form)> statedForms = new(); // PublishStatedTypes' and RewriteDeclaredTypes' scratch.
    private readonly List<BoundConstraint> rewrittenFacts = new(); // RewriteDeclaredTypes' scratch.

    // AddRegionPairs' per-case values of a region being interned (R-7), one range per interning, read by index and removed, as internings nest; reused.
    private readonly List<BoundOrigin> regionPairValues = new();

    private int originPremiseDepth;

    // The retained premise storage between requests (PLAN G74 U5): the environments, a premise session's included, their largest node
    // and edge capacity, and whether any of them, or the session, still references an Origin, a Type, a declaration or syntax.
    internal (int Environments, int Nodes, int Edges, bool Retains) OriginPremiseStorage
    {
        get
        {
            var (nodes, edges, retains) = (0, 0, this.premiseSession.Holds);
            Measure(this.originPremiseEnvironments);
            Measure(this.premiseSession.Pool);
            return (this.originPremiseEnvironments.Count + this.premiseSession.Pool.Count, nodes, edges, retains);

            void Measure(List<OriginPremiseEnvironment> environments)
            {
                foreach (var environment in environments)
                {
                    var capacity = environment.Closure.Capacity;
                    nodes = Math.Max(nodes, capacity.Nodes);
                    edges = Math.Max(edges, capacity.Edges);
                    retains |= environment.Closure.RetainsOrigins || environment.Resolved.Count != 0 || environment.Types.Count != 0 ||
                        environment.Results.Count != 0 || environment.Resolvers.Count != 0 || environment.Use is not null ||
                        environment.Comparison.Expected is not null || environment.Shorter is not null || environment.Instance is not null;
                }
            }
        }
    }

    // SPEC 15.6.5 ("the equality of two enclosing regions that are fixed Origins equal to the same candidate there"; "each region that
    // candidate reaches ... is read in turn"): the Origin whose node `origin`, a region of a body enclosing `body`, shares in a premise graph
    // of `body`, the one identity callback of OriginPremiseClosure (Node and TryNode, B's N3), by two arms in order: a raw Borrow's region
    // "remains that region" (a `var` one by FixRawRegions; dev's raw arm, which owns a row whose one value is an Anchor); else R-7's every-case
    // instance (RS-7f c2, design r6 §1, §4; PLAN G2514's rule D): a `let` region whose one entry is its value in every Semantics case
    // (LocalRegion.OneValueInEveryCase, R-6 (d)) is that value, completed, its pair in every case held as one node. Each value is read in turn
    // to its end (PLAN G2514 D): the first that is no such region (none of `body`'s own, an Origin of another kind, or one with no value or a
    // value per case), so a region reached at a step reads as it does when named directly, and one Origin is one node. Else `origin`, whose
    // per-case pairs AddRegionPairs writes. In its own body every reader reads the value in the region's place, as a judging reader reads it:
    // ResolveReceiver over CompletedOrigin (DECISIONS R4-M133), so a Borrow of an environment binding is ρ there (15.8.2). A value names only
    // regions declared (or formed by its call) before it, in its body or an enclosing one, those of its own body read through at
    // publication (ValueEntries), and a call's the region of the local whose initializer it stands in (HandOmittedBounds), whose own value
    // names the call's in other cases alone. So no step in every case returns to a region it left; a chain longer than the values
    // published (regionValues) is a cycle, a broken contract.
    internal BoundOrigin EqualRaw(BoundOrigin origin, ExecutableBody body)
    {
        for (var steps = 0; this.regionValues != 0 && origin.Kind == OriginKind.Inference && body.IsBody && !RegionIn(origin, body) &&
            this.Region(origin) is { Published: [{ Origin: var value, Cases.IsEvery: true }] } row &&
            (value.Kind == OriginKind.Anchor || row.OneValueInEveryCase); steps++)
        {
            origin = steps >= this.regionValues
                ? throw new InvalidOperationException("A region's published value reads back to a region it was read from (InternalInvariant; PLAN G2514).")
                : value.Kind == OriginKind.Anchor ? value : this.ResolveReceiver(this.CompletedOrigin(value));
        }

        return origin;
    }

    // SPEC 15.6.5 (RS-7f c2, R-7): whether `origin` is a region with a published row, a `let` local's or a call's, or one told what its declaration leads
    // to (LocalRegion.Told), whose per-case pairs or ends a premise graph writes at its interning (AddRegionPairs); the oracle interns such an enclosing region the graph does not name yet (Outlives).
    internal bool PairedRegion(BoundOrigin origin)
        => origin.Kind == OriginKind.Inference && IsLocalRegion(origin) && !VarRegion(origin) && this.Region(origin) is { } row && (!row.Published.IsEmpty || row.Told is { Count: not 0 });

    // SPEC 15.6.5, 15.3.6 (RS-7f c2, R-7; design r6 §1, §2; B's N1; M's A1 ruling): the per-case equality of a `let` region `origin` that
    // `closure` interned as `node`, at its interning, so that a pair is never late. Its value M_k (ReadInCase) is read in each case k of
    // the numbers that it differs by (ValueNumbers, which NumbersCover checks M_k against; never Table.Binders, whose own graph, PremiseCases, interns this region), and
    // equal M_k share one stamp: E is the bits of those numbers on which M_k differs, and for each case k of E, M_k is written both ways under
    // Exact(k, E) (Declaration, the relation of an enclosing declaration's established contract). A cover larger than the dependence costs
    // reads, never facts. None where M_k is the region itself (no candidate in k: a fixed Origin with no premise from it). In the region's own
    // body, none of a region published as an inclusion where the body's own bounds relate them at k (StatedByRow: the body's chains read those bounds and R5
    // turns them into the request's edges). An equality (LocalRegion.Equality: a call's region is the value that the call fixed, SPEC 15.6.4) has its pair there
    // too: a comparison reads it as that value (EqualValue), and its publication records no bound that says so. A region with one value in every case
    // shares its value's node instead (EqualRaw), so it never reaches here in a nested body. A nested body's graph then has the region outlive each end that
    // its declaration led to (LocalRegion.Told), which has no value to be equal to. Each pair touches the new node alone; the values' range of
    // regionPairValues is its own, as nested internings append after it.
    internal void AddRegionPairs(OriginPremiseClosure closure, BoundOrigin origin, int node)
    {
        if (!closure.Body.IsBody || !this.PairedRegion(origin) || this.Region(origin) is not { } row)
        {
            return;
        }

        var (values, start, numbers, k) = (this.regionPairValues, this.regionPairValues.Count, this.ValueNumbers(origin), BorrowPattern.None);
        if (!numbers.WithinCaseBound)
        {
            return; // the definition failed CheckCaseBound
        }

        Debug.Assert(this.Unseen((origin, numbers), static (b, s) => b.NumbersCover(s.origin, s.numbers)), "ValueNumbers names every number by which a published region's value differs by case (InternalInvariant; SPEC 15.6.5, 8.15.2).");

        do
        {
            values.Add(this.ReadInCase(origin, row.Body, k));
        }
        while (!(k = k.Next(numbers)).IsNone);

        var every = BorrowPattern.None;
        for (var bit = numbers; !bit.IsNone; bit = bit.Less(bit.Lowest))
        {
            for (var i = start; i < values.Count; i++, k = k.Next(numbers))
            {
                var with = k | bit.Lowest;
                every |= with.IsCase && !ReferenceEquals(values[i], values[start + CaseIndex(with, numbers)]) ? bit.Lowest : BorrowPattern.None;
            }
        }

        var own = RegionIn(origin, closure.Body);
        do
        {
            var value = values[start + CaseIndex(k, numbers)];
            if (!ReferenceEquals(value, origin) && !(own && !row.Equality && StatedByRow(row.Published, k)))
            {
                var (other, cases) = (closure.Node(value, out _), RegionCases.Exact(k, every));
                AddPremiseEdge(closure, node, other, OriginPremiseRule.Declaration, cases);
                AddPremiseEdge(closure, other, node, OriginPremiseRule.Declaration, cases);
            }
        }
        while (!(k = k.Next(every)).IsNone);

        for (var i = 0; !own && i < (row.Told?.Count ?? 0); i++)
        {
            AddPremiseEdge(closure, node, closure.Node(this.ResolveReceiver(this.CompletedOrigin(row.Told![i].Origin)), out _), OriginPremiseRule.Declaration, row.Told[i].Cases);
        }

        values.RemoveRange(start, values.Count - start);
    }

    // SPEC 15.6.5, 15.3.6: the value of `origin` in the case with the borrows `k`: rule B's read (RegionValueIn) through `body`, completed and its receivers
    // resolved. The one reading of an Origin in one case: a paired region's at its interning (R-7, through its own body), a row's end in a class (ReadCaseIn).
    internal BoundOrigin ReadInCase(BoundOrigin origin, Koto? body, BorrowPattern k)
        => this.ResolveReceiver(this.CompletedOrigin(this.RegionValueIn(origin, body, k)));

    // The place of the case `k` in the enumeration of `mask`'s cases (BorrowPattern.Next's order).
    private static int CaseIndex(BorrowPattern k, BorrowPattern mask)
    {
        var index = 0;
        for (var before = BorrowPattern.None; before != k; before = before.Next(mask))
        {
            index++;
        }

        return index;
    }

    // The one writer of the premise graph's edges, by node of `closure`: `longer` outlives `shorter` under `rule` in the Semantics cases `cases`
    // (a premise's Condition c as new(c)), which every writer states (SPEC 15.6.5: a premise holds only in the cases its source exists in; a
    // region bound's is its entry's, LocalRegionBound), but retention's edges (Binding.Retention.cs: its carrier and
    // erased-callable relations, one case-free family until PLAN G1801's fix, and AddRegionMeet's, each pattern of the view in one graph
    // until its removal condition), whose 0 is no contract claim (R7-M185 Open). The catalog's premises (AddPremise, AddStoredPremises, and AddOwnerCase, whose cases are new(None, j),
    // those where its binder j is no borrow), R-7's pairs at a paired region's interning (AddRegionPairs) and retention's relations all write through it.
    private static void AddPremiseEdge(OriginPremiseClosure closure, int longer, int shorter, OriginPremiseRule rule, RegionCases cases)
        => closure.AddEdge(longer, shorter, rule, GraphCases(cases));

    // The cases of a relation as the premise graph holds and asks them: Fixed decides, so a number that they need is none that they leave out. Two hand a set
    // that says both of one number: a relation of a binder without a number, which needs every one (PairBinder.Bit; FormationCase, RelationAt), and a
    // region's bound that was handed on to a value of other cases (HandBounds; AddBodyRelations, from its Parents or Below).
    private static RegionCases GraphCases(RegionCases cases) => RegionCases.Exact(cases.Fixed, cases.Absent);

    // SPEC 11.4, 11.5, 15.6.1: the getter whose result a computed or requirement Property's header is, reached from that header; a use
    // in the header has the getter's premises as its body does: its inputs' (R2) and its result's (R3, AssumedResult; PLAN G214).
    private static PropertyAccessorKoto? HeaderGetter(Koto node, Koto? previous)
        => node is PropertyKoto { DeclarationKind: PropertyDeclarationKind.Computed or PropertyDeclarationKind.Requirement, TypeKoto: { } header } property &&
            ReferenceEquals(header, previous) && HirTables.Symbol(property)?.Property is not null ? property.GetAccessor(PropertyAccessorKind.Get) : null;

    // Whether ExtractOriginPremises reads `node`, reached from its child `previous`: an associated requirement or application (R4), one for every Origin too, a
    // conformance or an associated specification (AddConformancePremises), a signature (R2, R3; a computed or requirement Property's header
    // reads its getter's) or a declaration whose clauses it reads (R1). A walk that starts at a specialization's Type argument starts outside the signature that this one writes (JudgedAt).
    private static bool PremiseFrame(Koto node, Koto? previous)
        => node is FunctionKoto or PropertyAccessorKoto or DeclarationContainerKoto || AssociatedHead(node) is OriginApplicationKoto ||
            (node is FunctionTypeKoto && (previous is not null || !ReferenceEquals(SpecializationArgument(node), node))) ||
            (node is IsKoto clause && (ConformingDeclaration(clause) is not null || SubjectHas(clause, OriginEntryKind.Declaration | OriginEntryKind.Unused))) || HeaderGetter(node, previous) is not null;

    // The signature whose premises a request at `node` has: the innermost function (an anonymous one included), Function Type or
    // accessor at or above it; null at the top level.
    private static Koto? PremiseSignature(Koto? node)
    {
        while (node is not null and not (FunctionKoto or FunctionTypeKoto or PropertyAccessorKoto))
        {
            node = node.Parent;
        }

        return node;
    }

    // Where a relation at `use` is judged: there, but for one at a written Function Type or a literal, which is its inputs' (ClauseObligationPart)
    // or its creation's (RelateCarriedAnchors): where that one stands, outside the premises that its own inputs and bindings give (SPEC 15.6.1);
    // and one in a nested signature's input (OutsideInputs). Where that is a specialization, the relation is its header's, at the Type argument: what starts at the function asks for the
    // body or for a parameter, which have premises that the header has not (SPEC 8.13.2; ExtractOriginPremises).
    private static Koto JudgedAt(Koto use)
    {
        var at = use is FunctionTypeKoto or FunctionKoto { IsAnonymous: true } ? use.Parent! : OutsideInputs(use);
        return at is FunctionKoto { IsSpecialization: true } ? SpecializationArgument(use) ?? at : at;
    }

    // Where `row` is judged: its use so read, but for a condition on a per-call Origin of a nested signature around the use, which must follow from the inputs
    // of the signature that quantifies the Origin (SPEC 15.3.4, 15.6.1): at the input that omits it or its Name in the header, the innermost such one.
    private static Koto JudgedAt(in BindingObligation row)
    {
        var (use, at) = (row.Use, JudgedAt(row.Use));
        Enter(row.Longer!);
        Enter(row.Shorter!);
        return at;

        void Enter(BoundOrigin end)
        {
            for (var i = 0; i < AtomCount(end); i++)
            {
                if (AtomAt(end, i) is { Kind: OriginKind.Input, Binder: { } signature } atom && IsWithin(use, signature) && (ReferenceEquals(at, signature) || !IsWithin(at, signature)))
                {
                    at = atom.InputIndex < 0 ? atom.Occurrence! : InputType(signature, atom.InputIndex)!;
                }
            }
        }
    }

    // SPEC 15.6.1 (PLAN G2995): where a relation at the written Type `site` stands: there, but for one in an input of the innermost nested
    // signature around it (a Function Type's, a literal's), outside that signature and every Function Type it is written in. Four relations
    // come from there, each owed by a projection or by what it drops: a clause of its subject, a layer inside the subject, its evidence
    // (OweEvidence) and a family application's rows (FormApplicationRows): once the projection is resolved no call can see them, so the
    // inputs do not give them; any other condition of an input is the signature's premise and forms no row. A literal's result is not left:
    // it may name the literal's own per-call Origin, whose relation only that literal's inputs prove.
    private static Koto OutsideInputs(Koto site)
    {
        var outside = site;
        for (var (node, part) = (site.Parent, site); node is not null; (node, part) = (node.Parent, node))
        {
            if (node is FunctionTypeKoto type)
            {
                if (ReferenceEquals(type.ReturnType, part) && ReferenceEquals(outside, site))
                {
                    return site;
                }

                outside = node.Parent!;
            }
            else if (node is FunctionKoto or PropertyAccessorKoto)
            {
                for (var i = 0; node is FunctionKoto { IsAnonymous: true } && i < InputCount(node); i++)
                {
                    outside = ReferenceEquals(InputType(node, i), part) ? node.Parent! : outside;
                }

                return outside;
            }
        }

        return outside;
    }

    // Whether a request is made in a Callable comparison, whose required signatures' premises it assumes (ExtractOriginPremises).
    private static bool InComparison(in CallableInstance comparison) => comparison.Expected is not null || comparison.Outer is not null;

    // R5's region for `origin` at a request whose use is `use` (the one test of the premise graph's nodes).
    private static BoundOrigin? LocalRegionOf(BoundOrigin? origin, Koto use, Koto? body)
        => origin is { Kind: OriginKind.Inference, Binder: { } owner } region && IsRegionOwner(owner) &&
            IsLocalRegion(region) && !DeclaredAt(use, owner) && ReferenceEquals(PremiseSignature(owner), body) ? region : null;

    // SPEC 15.6.1, 15.3.3, 15.3.7, 8.15.1 (owner O-789 (P)): the Type a direct fact of a declaration's own where clause names, whose
    // well-formedness is part of the declaration's public well-formedness: a Contract fact's reference Type, whose components are its
    // arguments, or a Type identity's required Type; null for any other fact. A fact under `or` or `not` is none (8.2.3). Its readers: a
    // function's premises (AddWherePremises) and a requirement's (AddRequirementPremises), each use's proof of them under its substitution
    // (RequireWhereTypes) and a conformance's of its implementation's (Owe).
    private static BoundType? WhereType(BoundConstraint fact)
        => fact is { Kind: ConstraintKind.Contract, Contract.Type: { } reference } ? reference : fact is { Kind: ConstraintKind.TypeIdentity, RequiredType: { } required } ? required : null;

    // SPEC 8.5.4, 15.6.1 (PLAN G2498, G2485): the one rule under which a premise walk enters a stated relation, a declaration's (R1), a callee's
    // (AddStatedPremises) or a Type's clause (R2, R3): one with a rule of its own (OriginRelation.Rule: a domain, a conformance's condition) under
    // that rule, whatever walk reads it, so that its readers decide by the rule alone (TieLeavesOut); any other under the walk's.
    private static OriginPremiseRule PremiseRule(OriginPremiseRule? own, OriginPremiseRule rule) => own ?? rule;

    // SPEC 15.3.6 (PLAN G74): whether the premises visible at `use` entail `longer outlives shorter`, both resolved at the use.
    // The structural instances of reflexivity, `static` and meets (I1, I2, I4) answer first. A proof never rests on an anchor's top reading in
    // its own body (OriginPremiseRule.Anchor; PLAN G2477): a raw Borrow's region is an inferred one that a use may narrow, so its length
    // proves nothing. What the body requires of it is AnswerRequired's, what the body states of it OrderedInBody's. Otherwise one environment
    // collects the catalog's premises (OriginPremiseRule) as the edges of a finite graph over the Origin expressions they name,
    // and the closure from `shorter` decides the relation in each of `cases` (OriginPremiseClosure.Entails); its
    // work is linear in the graph. The closure reaches no node by a rule of `excluded`, as an edge or as a top seed (the empty set excludes
    // none). `body` is the body the request is made in.
    private OriginEntailment EntailsOrigin(BoundOrigin longer, BoundOrigin shorter, Koto use, ExecutableBody body, in CallableInstance comparison, RegionCases cases, OriginPremiseRules excluded = default)
    {
        if (OriginOutlives(longer, shorter))
        {
            return OriginEntailment.Proven;
        }

        // SPEC 8.6.1, 8.9.2 (PLAN G3585): an associated specification holds for each path that it specifies, by what that path alone gives.
        if (!body.IsBody && comparison.Requirement.Conformance is null && this.SpecifiedPaths(use) is { } paths)
        {
            Debug.Assert(comparison.Requirement.Evidence is null, "A comparison made with evidence is a conformance's (InternalInvariant; ProvenWith).");
            var least = OriginEntailment.Proven;
            for (var i = 0; i < paths.Count && least != OriginEntailment.Unproven; i++)
            {
                least = Least(least, this.EntailsOrigin(longer, shorter, use, body, comparison with { Requirement = new(paths[i]) }, cases, excluded));
            }

            return least;
        }

        var start = this.OriginProofMetrics is null ? 0 : Stopwatch.GetTimestamp();
        var environment = this.BeginRequest(use, body, comparison, shorter, longer) ??
            throw new InvalidOperationException($"The premise environment of `{longer} outlives {shorter}` is not ready: its construction depends on itself (PLAN G74).");
        OriginEntailment entailed;
        try
        {
            var closure = environment.Closure;
            entailed = closure.Entails(closure.Node(longer, out _), closure.Node(shorter, out _), GraphCases(cases), excluded.With(OriginPremiseRule.Anchor));
            this.OriginProofMetrics?.Closure(closure, this.originPremiseDepth > 1, Stopwatch.GetTimestamp() - start);
        }
        finally
        {
            this.EndRequest(environment);
        }

        // SPEC 15.3.6, 15.6.1: in a comparison R5 depends on the request's shorter end (AddPlacePremises), so a meet there is judged
        // operand by operand: `(a and b) outlives c` needs `a outlives c` and `b outlives c`, and `x outlives a` proves
        // `x outlives (a and b)`.
        if (entailed == OriginEntailment.Proven || !InComparison(comparison))
        {
            return entailed;
        }

        if (longer.Kind == OriginKind.Intersection)
        {
            entailed = OriginEntailment.Proven;
            for (var i = 0; i < longer.Operands.Count && entailed != OriginEntailment.Unproven; i++)
            {
                entailed = Least(entailed, this.EntailsOrigin(longer.Operands[i], shorter, use, body, comparison, cases, excluded));
            }

            return entailed;
        }

        for (var i = 0; i < shorter.Operands.Count && entailed != OriginEntailment.Proven; i++)
        {
            var operand = this.EntailsOrigin(longer, shorter.Operands[i], use, body, comparison, cases, excluded);
            entailed = operand > entailed ? operand : entailed;
        }

        return entailed;
    }

    // SPEC 15.3.6 (the owner's O-788 (A); PLAN G2477): whether `longer` outlives `shorter` where `region`'s candidate orders its ends, each end as
    // it is read in the least case of `cases` (EndOutlives and the cases' readers): the premises of the region's own body prove it or, where an end names a
    // region that the body alone orders (OrderedByBody), "the body's Proven relations, with the premises, also prove the one they lead from to outlive the other",
    // read on the ways down from the longer and up into the shorter (AddBodyRelations; PLAN G2199 U3). This
    // request alone asks them: "they are no premise" (15.6.1), so the graph is cut back once it is answered, and no other request of a shared
    // environment, no comparison and no contract reads one: retention reads the candidate that the order decides (AddRegionMeet; PLAN G2495),
    // never a relation. A meet at the longer end is asked operand by operand; an end that is not such a region asks only each such region
    // that the other is or names, never a whole meet, as `y > r > k` through a region of the body would prove "a relation
    // between fixed Origins" (15.6.1). Each is a row of the body, so what the region then holds is judged against all that it outlives (A5's
    // chains). A region on the reading cycle of `variable`, `region`'s where it reads a bound as recorded (RecordedLower; -1: no such reader), stays that variable
    // there, its candidate not read, so the body alone orders it too (NamesCycle).
    private bool OrderedInBody(BoundOrigin longer, BoundOrigin shorter, BoundOrigin region, RegionCases cases, int variable = -1)
    {
        var (use, body) = (region.Binder!, region.Body);
        if (this.ProvesOriginOutlives(longer, shorter, use, body, cases))
        {
            return true;
        }

        (longer, shorter) = (this.OriginAtUse(longer, use, cases), this.OriginAtUse(shorter, use, cases));
        if (!ByBody(longer) && !ByBody(shorter))
        {
            return false;
        }

        for (var i = 0; i < longer.Operands.Count; i++)
        {
            if (!this.OrderedInBody(longer.Operands[i], shorter, region, cases, variable))
            {
                return false;
            }
        }

        if (longer.Operands.Count != 0)
        {
            return true;
        }

        var start = this.OriginProofMetrics is null ? 0 : Stopwatch.GetTimestamp();
        var environment = this.BeginRequest(use, body, default, shorter, longer) ??
            throw new InvalidOperationException($"The premise environment of `{longer} outlives {shorter}` is not ready: its construction depends on itself (PLAN G74).");
        var (closure, mark, ordered) = (environment.Closure, environment.Closure.Mark, ByBody(longer));
        try
        {
            this.AddBodyRelations(environment, body, [longer], [shorter]);
            var entailed = false;
            for (var i = 0; !entailed && i < (ordered || shorter.Operands.Count == 0 ? 1 : shorter.Operands.Count); i++)
            {
                var asked = ordered || shorter.Operands.Count == 0 ? shorter : shorter.Operands[i];
                entailed = (ordered || ByBody(asked)) &&
                    closure.Entails(closure.Node(longer, out _), closure.Node(asked, out _), cases, OriginPremiseRules.Of(OriginPremiseRule.Anchor)) == OriginEntailment.Proven;
            }

            this.OriginProofMetrics?.Closure(closure, this.originPremiseDepth > 1, Stopwatch.GetTimestamp() - start);
            return entailed;
        }
        finally
        {
            environment.Cut(mark);
            this.EndRequest(environment);
        }

        bool ByBody(BoundOrigin end) => this.OrderedByBody(end, body, cases.Fixed) || (variable >= 0 && this.NamesCycle(end, variable, this.BodyFunction(body), cases.Fixed));
    }

    // SPEC 15.2.2, 15.2.3 (PLAN G2080; DECISIONS R7-M312): whether the premises of the signature `use` is in prove the declaration Origin
    // `origin` `static` in every Semantics case (`t outlives static`, and what their closure derives). A fact of those premises,
    // published once per signature and BindDeclarations run where they are formed: one environment rented at the signature, the premises
    // a request there has (its frames outward, ExtractOriginPremises; the result premise never set aside), closed once from `static`, each
    // declaration Origin it reaches kept; where no premise of every case ends at `static` (OriginPremiseClosure.Bounded), none can be
    // proven `static`, and the fact is empty without a closure. A read makes no proof request (DECISIONS R7-M120 F-1) and a signature's
    // every read costs at most its one closure. The environment's body is the declaration frame (`default`), where every anchor is top
    // (AnchorsTopIn), as in a declaration's own requests; a body's request reads an enclosing body's anchor as fixed instead (BU-303), and
    // a signature's premises name such an anchor only in a Closure's carried binding (AddReceiverPremises; DECISIONS R7-M310). A signature
    // whose header is being bound (its Origin declaration not completed, a Closure's header) has no fact yet; a read inside the fact's own
    // formation finds the signature formed and none of its Origins yet. A read at a literal is its evaluating body's (EvaluatedAt).
    private bool PremisesProveStatic(BoundOrigin origin, Koto use)
    {
        var signature = PremiseSignature(EvaluatedAt(use));
        var key = SourceRef.Written(signature);
        if (key == default || ReferenceEquals(signature, this.closureHeader) || this.originDeclarations.GetValueOrDefault(signature!) is { Completed: false, Filed: false })
        {
            return false;
        }

        if (!this.staticPremises.Contains((key, BoundOrigin.Static)) && this.RentPremises(signature!, default) is { } environment)
        {
            var start = this.OriginProofMetrics is null ? 0 : Stopwatch.GetTimestamp();
            this.staticPremises.Add((key, BoundOrigin.Static));
            try
            {
                var closure = environment.Closure;
                this.CollectOriginResolvers(environment);
                this.ExtractOriginPremises(environment, signature);
                this.OriginProofMetrics?.Construction(closure.EdgeCount, true);
                if (!closure.TryNode(BoundOrigin.Static, out var target) || !closure.Bounded(target))
                {
                    return false;
                }

                closure.Close(target, -1, RegionCases.Every, OriginPremiseRules.Of(OriginPremiseRule.Anchor));
                this.OriginProofMetrics?.Closure(closure, this.originPremiseDepth > 1, Stopwatch.GetTimestamp() - start);
                this.OriginProofMetrics?.StaticPremise(closure);
                for (var i = 0; i < closure.LastWork.Insertions; i++)
                {
                    if (closure.Origin(closure.ReachedNode(i)) is { Kind: OriginKind.Parameter or OriginKind.Input } reached)
                    {
                        this.staticPremises.Add((key, reached));
                    }
                }
            }
            finally
            {
                this.ReturnPremises(environment);
            }
        }

        return this.staticPremises.Contains((key, origin));
    }

    // PLAN G778: the anchor of a request at `use`, below which its environment reads nothing: the child on the use's path of the
    // innermost node the environment reads (a premise frame, a scope stop, a resolving declaration, a local whose R5 the use is within,
    // the root), as a Property's header and a match arm's body read their parent by child; a generated function's block itself, whose
    // statements alone bind in their source's scope (NodeScope); the use itself when it is read or is such a statement. Requests outside a comparison whose uses share an anchor have one environment.
    private Koto PremiseAnchor(Koto use)
    {
        if (GeneratedStatement(use))
        {
            return use;
        }

        Koto? child = null;
        for (var node = use; ; child = node, node = node.Parent!)
        {
            if (node is VariableKoto or { Parent: null } || PremiseFrame(node, child) || this.ScopeStop(node, child) is not null || this.ResolvesAt(node))
            {
                return child is null || GeneratedStatement(child) ? node : child;
            }
        }
    }

    // PLAN G778: opens the premise session for a judge that makes many requests; null when one is open, which the judge then shares. The
    // opener closes what it opened (OriginPremiseSession.Close) in a finally block.
    private OriginPremiseSession? OpenPremiseSession()
    {
        if (this.premiseSession.Open)
        {
            return null;
        }

        this.premiseSession.Open = true;
        return this.premiseSession;
    }

    // The one setup of a proof request at `use` (PLAN G74, G778, G1082), its endpoints `shorter` (the closure's target) and `longer` (none
    // for the L1 lift's closure). In an open premise session at depth 0 a request reads the session's environment of its use's anchor
    // (PremiseAnchor), or in a Callable comparison of its use and comparison, built on first use and rebuilt in place after a change of
    // Origin state; reused at an unchanged one, it finds the region graph unchanged (RegionVersion), else InternalInvariant without
    // recovery (DECISIONS R7-M120 F-1). Any other request rents the next nesting level's environment (null beyond
    // MaxOriginPremiseDepth). An environment is built as its base, the premises at its use (ExtractOriginPremises) with R5 over them and no
    // request's shorter end, then takes the request's endpoints and R5 over what they add (AddPlacePremises), its construction nested at
    // depth 1 either way. EndRequest ends the request; in a comparison it restores the base, since R5 there starts from each request's own
    // shorter end (PLAN G491's (b)). The graph records `body`, the body the request is made in, and a session environment built for
    // another body is rebuilt. A request of the requirement alone (CallableInstance.RequirementAlone, read once here) takes what the
    // comparison assumes (Assume) and the law of a projection, at its build and over the nodes each request adds: no frame of the place, no
    // Constraint premise and no relation of the body (SPEC 15.6.1; PLAN G2819).
    private OriginPremiseEnvironment? BeginRequest(Koto use, ExecutableBody body, in CallableInstance comparison, BoundOrigin shorter, BoundOrigin? longer)
    {
        var alone = comparison.RequirementOnly;
        OriginPremiseEnvironment environment;
        bool built;
        if (this.premiseSession.Open && this.originPremiseDepth == 0)
        {
            var at = InComparison(comparison) ? use : this.PremiseAnchor(use);
            environment = this.premiseSession.Environment(at, comparison);
            this.originPremiseDepth++;
            built = environment.Use is null || environment.Version != this.originStateVersion || environment.Closure.Body != body;
            if (built)
            {
                environment.Clear();
                environment.Use = at;
                (environment.Version, environment.RegionVersion) = (this.originStateVersion, this.regionVersion);
                (environment.Closure.Body, environment.Closure.Regions) = (body, this);
            }
            else if (environment.RegionVersion != this.regionVersion)
            {
                throw new InvalidOperationException("The region graph moved in an open premise session without a change of Origin state (InternalInvariant; DECISIONS R7-M120 F-1).");
            }
        }
        else if (this.RentPremises(use, body) is { } rented)
        {
            (environment, built) = (rented, true);
        }
        else
        {
            return null;
        }

        var closure = environment.Closure;
        if (built)
        {
            environment.Comparison = comparison;
            this.CollectOriginResolvers(environment);
            if (alone)
            {
                this.Assume(environment, comparison);
                this.AddProjectionPremises(environment);
            }
            else
            {
                this.ExtractOriginPremises(environment, environment.Use);
                this.AddPlacePremises(environment, 0);
            }

            environment.Base = closure.Mark;
        }

        var edges = built ? 0 : closure.EdgeCount;
        environment.Shorter = shorter;
        closure.Node(shorter, out _);
        if (longer is not null)
        {
            closure.Node(longer, out _);
        }

        if (alone)
        {
            this.AddProjectionPremises(environment);
        }
        else
        {
            this.AddPlacePremises(environment, environment.Base.Nodes);
        }

        this.OriginProofMetrics?.Construction(closure.EdgeCount - edges, built);
        return environment;
    }

    // Ends a request BeginRequest began: a rented environment is returned; a session environment keeps what it holds, in a comparison
    // only its base.
    private void EndRequest(OriginPremiseEnvironment environment)
    {
        if (!environment.Shared)
        {
            this.ReturnPremises(environment);
            return;
        }

        if (InComparison(environment.Comparison))
        {
            environment.Cut(environment.Base);
        }

        environment.Shorter = null;
        this.originPremiseDepth--;
    }

    // Whether a request can rent the next nesting level's environment now (RentPremises' condition), asked before a request by a reader
    // that answers Provisional instead of failing where the construction would depend on itself (Binding.TypeIdentity's Origin attribute).
    private bool OriginPremisesAvailable => this.originPremiseDepth < MaxOriginPremiseDepth;

    // SPEC 15.6.5 (RS-6b's Binders column, M's rs-6b ruling 11.1): the binders that a comparison of `region`'s row may vary by: those that a
    // graph holds in some cases only (OriginPremiseClosure.Cases) that its requests build at their use, the region's binder in its own body, from
    // all their ends at once: the premises visible there, the Origins compared, `ends` from `start`, and R5 over them (BeginRequest); where one names an
    // Origin that the body alone orders (OrderedByBody), also the relations that do (OrderedInBody; PLAN G2477), on the ways down from and up
    // into each of `ends` (AddBodyRelations), as any of them may be either side of a comparison: the union of every request's. A request's
    // session environment may hold more nodes, which earlier requests at its anchor left; their premises cost no cover, as the premise that a
    // chain between fixed Origins rests on is in this graph with its Cases. All where no environment can be rented now.
    private BorrowPattern PremiseCases(BoundOrigin region, List<BoundOrigin> ends, int start)
    {
        if (this.PremiseGraph(region, ends, start) is not { } environment)
        {
            return BorrowPattern.All;
        }

        var cases = environment.Closure.Cases;
        this.ReturnPremises(environment);
        return cases;
    }

    // PremiseCases' graph, rented (ReturnPremises); null where no environment can be.
    private OriginPremiseEnvironment? PremiseGraph(BoundOrigin region, List<BoundOrigin> ends, int start)
    {
        if (this.RentPremises(region.Binder!, region.Body) is not { } environment)
        {
            return null;
        }

        this.CollectOriginResolvers(environment);
        this.ExtractOriginPremises(environment, environment.Use);
        var ordered = false;
        for (var i = start; i < ends.Count; i++)
        {
            environment.Closure.Node(ends[i], out _);
            ordered |= this.OrderedByBody(ends[i], region.Body, null);
        }

        if (ordered)
        {
            var asked = CollectionsMarshal.AsSpan(ends)[start..];
            this.AddBodyRelations(environment, region.Body, asked, asked);
        }

        this.AddLocalPlacePremises(environment);
        return environment;
    }

    // The environment of the next nesting level for a request at `use` in `body`, returned with ReturnPremises; null beyond
    // MaxOriginPremiseDepth, where the request's construction depends on itself and the requester fails. A session request's
    // construction starts at depth 1.
    private OriginPremiseEnvironment? RentPremises(Koto use, ExecutableBody body)
    {
        if (!this.OriginPremisesAvailable)
        {
            return null;
        }

        while (this.originPremiseEnvironments.Count <= this.originPremiseDepth)
        {
            this.originPremiseEnvironments.Add(new(shared: false));
        }

        var environment = this.originPremiseEnvironments[this.originPremiseDepth];
        this.originPremiseDepth++;
        environment.Use = use;
        (environment.Closure.Body, environment.Closure.Regions) = (body, this);
        return environment;
    }

    private void ReturnPremises(OriginPremiseEnvironment environment)
    {
        environment.Clear();
        this.originPremiseDepth--;
    }

    // The declarations whose published substitutions resolve an Origin at the use, in the order OriginAtUse applies them.
    private void CollectOriginResolvers(OriginPremiseEnvironment environment)
    {
        for (var node = environment.Use; node is not null; node = node.Parent)
        {
            if (this.originDeclarations.TryGetValue(node, out var declaration) && declaration.Resolves)
            {
                environment.Resolvers.Add(declaration);
            }

            if (this.initializerOrigins.TryGetValue(node, out var inferred) && inferred.Resolves)
            {
                environment.Resolvers.Add(inferred);
            }
        }
    }

    // Whether CollectOriginResolvers may read a declaration at `node`.
    private bool ResolvesAt(Koto node) => this.originDeclarations.ContainsKey(node) || this.initializerOrigins.ContainsKey(node);

    // SPEC 8.2.3, 15.6.1, 15.3.7 (PLAN G2863): the Types that the facts of `scope` name (WhereType), and the targets that they speak of (StatedSubject), each as the
    // declaration's contract states it (StatedType), published once for what the declaration's premises and each use's proof read (ConstraintEnvironment.Stated): a clause keeps its
    // projections as written while the premises are bound, but the Type it names is the Type each resolves to, as in a signature, whose header
    // binds after them. Run where the scope's premises and the associated Types they read are complete: for the declarations before their formations
    // (BindDeclarations), for a body's functions with their rank (BindBodyFunctionConstraints) and, by the premises supplied so far, for a use
    // before it (SupplyOwnPremises), for an override with the premises it inherits (PrepareVirtualOverridePremises). A request before it reads
    // the Type as written, whose premise is true but weaker (SPEC 15.2.3), and so does one that a resolution here makes: no form is a premise
    // of its own resolution or of another clause's, whatever their order (as rule W for a formation, AwaitsPublication), and a changed scope
    // moves the Origin state, so no environment built before is read after.
    private void PublishStatedTypes()
    {
        for (var i = 0; i < this.nodes.Count; i++)
        {
            if (this.nodes[i] is FunctionKoto or DeclarationContainerKoto or SyntaxFormKoto { Akind: KotoKind.ConditionalConformance, Parent: DeclarationContainerKoto })
            {
                this.PublishStatedTypes(this.scopes[this.nodes[i]]);
            }
        }
    }

    private void PublishStatedTypes(BindingScope scope)
    {
        if (scope.Constraints is not { HasAssociatedProjection: true } environment)
        {
            return;
        }

        var site = this.OpenQuerySite(scope.Owner);
        try
        {
            foreach (var fact in environment.Facts)
            {
                State(WhereType(fact));
                State(fact.Subject is { Stands: not null } made ? made : null);
            }

            foreach (var (written, form) in this.statedForms)
            {
                environment.State(written, form);
            }

            this.originStateVersion += this.statedForms.Count == 0 ? 0 : 1;
        }
        finally
        {
            this.statedForms.Clear();
            this.CloseQuerySite(site);
        }

        void State(BoundType? written)
        {
            if (written is not null && NamesStatedType(written) && this.StatedType(written, scope) is var form && !ReferenceEquals(form, written))
            {
                this.statedForms.Add((written, form));
            }
        }
    }

    // An Origin resolved at the environment's use: I5 resolves the substitutions of equal Origins before proof (CollectOriginResolvers' declarations; then as DeclaredAtUse). It
    // is a premise endpoint's first step (PremiseNode) and the whole reading of a row's stored end, which the row's producer read
    // (AddBodyRelations).
    private BoundOrigin ResolvedAtUse(OriginPremiseEnvironment environment, BoundOrigin origin)
    {
        for (var i = 0; i < environment.Resolvers.Count; i++)
        {
            origin = this.ResolveOrigin(origin, environment.Resolvers[i]);
        }

        return this.InitializerValue(origin, environment.Use!);
    }

    // A premise endpoint's node: the endpoint resolved at the use (ResolvedAtUse), once per endpoint; in a walk read under a held instance
    // (ExtractHeldPremises), the endpoint's image under that instance first, a projection's atom (OwnedOrigin) that of its Type's image, or
    // `static`, a premise without content, where the Type has none; then as the request's ends are read, so a premise and a request that
    // name one slot of the request's body name one node: in a Callable comparison by EqualValue, otherwise a region of that body as its
    // value (SuppliedAtUse; a nested signature's premise over a `let` region, PLAN G974, G2309). An enclosing body's region is its value
    // at the node alone, where it is that value in every case (EqualRaw; PLAN G2514). A row's stored end is no premise endpoint (AddBodyRelations).
    private int PremiseNode(OriginPremiseEnvironment environment, BoundOrigin origin)
    {
        if (environment.Instance is { Symbol: { } held } instance)
        {
            origin = origin.Projection is { } owned ? this.StoredType(owned, instance) is { } image ? this.ProjectionAtom(image) : BoundOrigin.Static
                : this.SubstituteStoredOrigin(origin, held.Declaration, (BoundOrigin[])instance.OriginArguments);
        }

        if (!environment.Resolved.TryGetValue(origin, out var resolved))
        {
            resolved = this.ResolvedAtUse(environment, origin);
            resolved = InComparison(environment.Comparison) ? this.EqualValue(resolved, environment.Use, RegionCases.Every)
                : environment.Closure.Body is { IsBody: true } body && this.RegionValueIn(resolved, this.BodyFunction(body), BorrowPattern.None) is var read &&
                    this.ReadsOneAbove(resolved, this.BodyFunction(body), read, RegionCases.Every) // RS-7f c2, R-6 (d)
                    ? this.CompletedOrigin(read)
                : resolved;
            environment.Resolved.Add(origin, resolved);
        }

        return environment.Closure.Node(resolved, out _);
    }

    // SPEC 15.2.3, 8.3.2, 8.2.3 (PLAN G2134; DECISIONS R7-M422; o757 ruling 38, O-789 (P)): the Origin premises the Constraints in scope
    // supply, the one producer of their edges, each a premise of A's declaring scope (R1). `A is K` whose Contract is Owned or implies it
    // (BoundContract.ImpliesOwned): every Origin of OwnedOrigins(A) is `static`, so A's owned atom outlives `static`. `A is K` whose Contract
    // declares or inherits an associated Type (15.2.3's second implication; owner O-830 (A); PLAN G2452): each Origin the bound reference
    // stores, its Type arguments' and its own Origin arguments, enclosing declarations' included, outlives A's atom. A Type identity
    // `A is Y` (A abstract; o757 ruling 40, design-2b-cs 1.2): OwnedOrigins(A) is OwnedOrigins(Y), so A's atom outlives the meet of what Y
    // stores, exactly per Semantics case (IdentityPremises), and each Origin Y stores outlives A's atom in its cases (AddStoredPremises);
    // both sides of a fact are read, so neither member a request names decides.
    // Each edge comes from a fact the scope supplies, never from a proof: a positive, top-level fact among the facts of each Constraint
    // scope from `from` outward, stated or supplied by ExpandScopeContractPremises (a Contract premise's own
    // premises and ancestors, an associated requirement, a Contract scope's own parent Owned). Nothing here asks the judge: a requirement
    // is not evidence for its own satisfaction (the owner's O-792, O-793), and a fact under `or`, `not` or a Semantics case is no premise. A
    // failed fact is read too: it has its own record (FailPremise). Every closure built from the environment (a request's, a body's oracle)
    // holds the edges, and an atom's node exists because a premise names it. A walk under a held instance adds none: its frames' Types are
    // the instance's arguments, whose facts are the use's own (ExtractHeldPremises).
    // SPEC 15.6.4 (o757 2c-R; PLAN G2278): `types` is the call's substitution where a retention reads a callee's own scopes (Retains,
    // RetainsErased), null where the scopes are read as written: each fact's Types are instantiated as the callee's inputs are (TyCtxt.Apply,
    // its own Origins kept), and an abstract side's atom by what its image stores (OwnedAtomNode), so the edges are the ones its body assumes.
    // Its identities are then those of the instantiated view (CalleeFormsOf: a Contract premise supplies more than its scopes list).
    // The two images of an identity are one Type there (SPEC 8.2.3; PLAN G2515), so read in the instantiated view (InView), as the
    // contract's own Types are, they have equal Origins at each same place (ConformanceArguments), which the meets of what each side stores
    // do not say: `T is (X, ref{a}/i32)` at `(Y, ref{c}/i32)` makes a and c one. The meets stay: they name the atoms of the
    // images as substituted, from which the law of an unresolved projection goes on (AddFormPremises). Equal Origins say what a position
    // may keep, never that its value is an argument's, so these equalities are of rule Associated and tie nothing (TieLeavesOut).
    private void AddConstraintPremises(OriginPremiseEnvironment environment, Koto? from, Subst? types, BindingScope? within = null)
    {
        if (from is null || environment.Instance is not null)
        {
            return;
        }

        for (var scope = within ?? this.ConstraintScope(from); scope is not null; scope = scope.Parent)
        {
            if (scope.Constraints is not { } constraints)
            {
                continue;
            }

            if (!environment.Nested || ReferenceEquals(scope.Owner, from))
            {
                this.AddContractFacts(environment, scope, from, types, OriginPremiseRule.Declaration);
            }

            for (var i = 0; types is null && i < constraints.IdentityFacts.Count; i++)
            {
                var (subject, required) = (constraints.StatedSubject(constraints.IdentityFacts[i]), constraints.Stated(constraints.IdentityFacts[i].RequiredType!));
                this.IdentityPremises(environment, subject, required, from, null);
                this.IdentityPremises(environment, required, subject, from, null);
            }
        }

        if (types is null || this.retentionViews.Instantiated is not { Callee: { } callee } view)
        {
            return;
        }

        this.retentionUnsupported |= callee.Cut;
        foreach (var (type, form) in callee.Identities)
        {
            this.IdentityPremises(environment, type, form, from, callee.Types);
            this.IdentityPremises(environment, form, type, from, callee.Types);
            if (this.Instantiated(type, callee.Types) is { } image && this.Instantiated(form, callee.Types) is { } other)
            {
                foreach (var (a, b) in ConformanceArguments(this.InView(image, view), this.InView(other, view)))
                {
                    this.AddPremise(environment, a, b, equality: true, OriginPremiseRule.Associated, RegionCases.Every);
                }
            }
        }

        foreach (var past in callee.Past)
        {
            this.retentionPast.Add((this.Instantiated(past, callee.Types), view.Cases));
        }
    }

    // The premises of the Contract facts of one Constraint scope (AddConstraintPremises), those of `Owned` under `rule`; of a callee's, as its call
    // instantiates them by `types`, also what the conformance that proves one relates (GivenEvidence; SPEC 15.6.4, 8.6.1, the owner's O-1214 (A); PLAN G2658),
    // whatever its Contract gives the callee to call. A Self without an abstract part is read where each of its Origins is bound, else in the writer's scope.
    private void AddContractFacts(OriginPremiseEnvironment environment, BindingScope scope, Koto from, Subst? types, OriginPremiseRule rule)
    {
        var constraints = scope.Constraints!;
        foreach (var fact in constraints.Facts)
        {
            if (fact is not { Kind: ConstraintKind.Contract, Subject: not null, Contract: { } contract } || HirTables.Symbol(contract.Declaration)?.Contract is not { } shape)
            {
                continue;
            }

            var subject = constraints.StatedSubject(fact);
            var reference = this.Instantiated(constraints.Stated(contract.Type!), types);
            if (types is not null && reference is not null && this.Instantiated(subject, types) is { CarriesOrigin: true } self)
            {
                var view = self.HasAbstractPart ? this.retentionViews.Instantiated.Premises! : this.EffectPremises(null);
                var given = this.GivenEvidence(self, reference, view, environment.Use, environment.Comparison) ?? [];
                this.AddDeclarationPremises(environment, CollectionsMarshal.AsSpan(given.FindAll(static x => !x.Assumed)));
                this.retentionAssumed.AddRange(given.FindAll(static x => x.Assumed).Select(static x => (x.Longer, x.Shorter)));
            }

            var bounds = shape.AssociatedTypes.Count != 0 && HasArguments(contract);
            if (!(shape.ImpliesOwned || bounds) || this.OwnedAtomNode(environment, subject, from, types) is not (>= 0 and var owned))
            {
                continue;
            }

            // SPEC 8.3.2: contradictory evidence of `Owned` is an Error where a judgment asks it, and proves nothing here.
            if (shape.ImpliesOwned && !this.Supply(this.Proposition(subject, this.Library.Owned), scope).Negative)
            {
                AddPremiseEdge(environment.Closure, owned, environment.Closure.Node(BoundOrigin.Static, out _), rule, RegionCases.Every);
            }

            if (bounds && reference is not null)
            {
                this.AddStoredPremises(environment, reference, owned, OriginPremiseRule.Associated);
            }
        }
    }

    // SPEC 15.6.1, 15.3.7, 8.15.1 (owner O-789 (P); PLAN G2479): the Types the where clause of `signature` itself names (WhereType) are well
    // formed wherever its body is judged, beside its signature's Types: the one producer of those premises, for the body as written
    // (ExtractOriginPremises, each enclosing signature's too, Input) and for a reading of its contract (AddClausePremises), where `types`
    // instantiates them as the contract's inputs are and `rule` is Associated: such a Type relates Origins, but no value of it is an input,
    // so it ties nothing (TieLeavesOut). Each use proves them substituted (RequireWhereTypes). A requirement's comparison assumes its own at
    // the bound reference (AddRequirementPremises); a container's where Types are its formation (PublishFormations).
    private void AddWherePremises(OriginPremiseEnvironment environment, Koto signature, Subst? types, OriginPremiseRule rule)
    {
        if (this.scopes.GetValueOrDefault(signature)?.Constraints is not { } clauses)
        {
            return;
        }

        foreach (var fact in clauses.DirectFacts)
        {
            if (WhereType(fact) is { } named && this.Instantiated(clauses.Stated(named), types) is { } type)
            {
                this.AddStatedTypePremises(environment, type, rule);
            }
        }
    }

    // The node of an abstract Type's owned atom as `types` instantiates it (AddConstraintPremises), OwnedOrigins of its image (SPEC 15.2.3):
    // an abstract image's own atom (the Type's where the substitution keeps it), else what the image stores met in every case, as a clause's
    // owned atom at an occurrence (OwnedMeet); -1 where the Type is no abstract Type, its image does not form, or the image stores nothing
    // (an empty owned image forms no row; o757 ruling 39.3).
    private int OwnedAtomNode(OriginPremiseEnvironment environment, BoundType type, Koto from, Subst? types)
    {
        if (!type.IsAbstractType || this.Instantiated(type, types) is not { } image)
        {
            return -1;
        }

        return this.OwnedEnd(image, from, environment.Comparison) is { } owned ? this.PremiseNode(environment, owned) : -1;
    }

    // OwnedOrigins of `type` as one end (SPEC 15.2.3): an abstract Type's own atom, else what the Type stores met in every case (StoredMeet); null where it stores nothing.
    private BoundOrigin? OwnedEnd(BoundType type, Koto use, in CallableInstance comparison)
    {
        if (this.OwnedOrigin(type) is { } owned)
        {
            return owned;
        }

        var slots = (List<(BoundOrigin Slot, BorrowPattern Case)>?)null;
        var meet = this.StoredMeet(type, use, comparison, ref slots);
        for (var i = 0; i < (slots?.Count ?? 0); i++)
        {
            meet = meet is null ? slots![i].Slot : this.Meet(meet, slots![i].Slot);
        }

        return meet;
    }

    // A fact's Type as the call's substitution instantiates it (TyCtxt.Apply; null `types`: as written), null where it does not form.
    private BoundType? Instantiated(BoundType type, Subst? types) => types is null ? type : this.types.Apply(type, types).Type;

    // A Type identity's premises from its side `side`, when abstract, to the other side `other` (AddConstraintPremises; SPEC 8.2.3, 15.2.3,
    // 8.1.2). Forward: OwnedOrigins(other) is S, what it stores in every case, plus each pair slot where its binder is a borrow; for each
    // borrow pattern B over the binders j the slots name, `atom(side) outlives` the meet of S and the slots present in B, under Exact(B, j):
    // exact in each case, so a request in every case is proven case by case (OriginPremiseClosure.Entails, A5's classes). The slots'
    // binders mix in the constraint scope of `from` (StoredMeet), so a layer, a Field and a function's own node need no rule of their own.
    // Where j has more patterns than PairBinder.CaseBound, one every-case edge meets every slot in, which only shortens the right end. Back:
    // each Origin `other` stores outlives `atom(side)`, a pair slot only in its binder's borrow cases. The edges are of rule Identity, which
    // identity's own Origin judgment (a class's compared attributes; OriginOutlivesRead) excludes, "never
    // through that identity or what depends on it" (SPEC 8.2.3; the owner's O-792, O-793); every other judgment follows them.
    // Under a call's substitution (`types`) both sides are instantiated (OwnedAtomNode, Instantiated).
    private void IdentityPremises(OriginPremiseEnvironment environment, BoundType side, BoundType other, Koto from, Subst? types)
    {
        if (this.OwnedAtomNode(environment, side, from, types) is >= 0 and var atom && this.Instantiated(other, types) is { } instance)
        {
            this.AddMeetPremises(environment, atom, instance, [], OriginPremiseRule.Identity, from);
            this.AddStoredPremises(environment, instance, atom, OriginPremiseRule.Identity);
        }
    }

    // The law of a projection's atom, SPEC 15.2.3's first implication as a premise (PLAN G2452): each node that is an unresolved projection's atom outlives the meet of what the
    // projection's subject stores and its Origin arguments, a law of the Type that rests on no fact, so a contract has it too. And SPEC 8.2.3:
    // two projections that are one Type (EqualOrigins) have one atom, so `X(a)`'s outlives `X(b)`'s and the reverse where a == b is proven
    // (PLAN G2414); each is compared with the atoms equal to it modulo Origins that the graph named before it (AddAtom). SPEC 15.6.4: a projection at some choice of a callable
    // (Binding.ChoiceOf) may be each one that differs from it there alone, so it outlives what any of them does, and nothing leads back: a Loan at
    // one of them is none of a call that may have chosen another. Two projections of one choice are judged each alone, wider than one choice for
    // both. It takes each node of the graph once, from the first one it was not applied to, the nodes it adds included, so a subject's own
    // projection is read in turn and a chain of n adds n edges, and joins each with its class in the view (AddKeyPremises). Its callers: the extraction, R5's walks
    // over the nodes that a request adds, a contract's graph (FormContract), and a body's oracle over the nodes its closures add (RelateAtoms).
    private void AddProjectionPremises(OriginPremiseEnvironment environment)
    {
        int from;
        do
        {
            from = environment.Projections;
            this.AddProjectionLaws(environment);
        }
        while (this.AddKeyPremises(environment, from));
    }

    private void AddProjectionLaws(OriginPremiseEnvironment environment)
    {
        var (closure, every) = (environment.Closure, RegionCases.Every);
        for (; environment.Projections < closure.NodeCount; environment.Projections++)
        {
            var node = environment.Projections;
            if (closure.Origin(node)?.Projection is not { } projection)
            {
                continue;
            }

            this.AddMeetPremises(environment, node, projection.Components[0], projection.OriginArguments, OriginPremiseRule.Associated, environment.Use);
            for (var atom = projection.CarriesOrigin ? environment.AddAtom(node, this.types.Erase(projection)) : -1; atom >= 0 && environment.Atoms[atom].Node != node; atom = environment.Atoms[atom].Next)
            {
                var other = environment.Atoms[atom].Node;
                var earlier = closure.Origin(other)!.Projection!;
                var (forth, back) = (this.EqualOrigins(environment, projection, earlier), this.EqualOrigins(environment, earlier, projection));
                if (forth)
                {
                    AddPremiseEdge(closure, node, other, OriginPremiseRule.Associated, every);
                }

                if (back)
                {
                    AddPremiseEdge(closure, other, node, OriginPremiseRule.Associated, every);
                }
            }
        }
    }

    // SPEC 8.2.3, 15.2.3 (Q-1767): an unresolved projection, or a target made of a Type, is one Type with the key of its class in the view whose premises the graph holds
    // (Premised; ClassKey, Origins kept), so their atoms outlive each other, however many identities stand between them. Both edges or none:
    // a written identity gave both already (IdentityPremises), so one is looked for, at the projection's end, whose incoming edges are few;
    // a key's are as many as its class has projections. They are of rule Identity, which identity's own Origin judgment sets aside. A class
    // in error has no key, and a table that is still being built or read, which asks for Origins, gives none. It takes the nodes from `from`
    // on; true where it added one.
    private bool AddKeyPremises(OriginPremiseEnvironment environment, int from)
    {
        var closure = environment.Closure;
        if (environment.Premised is not { } scope || !HasTypeIdentity(scope))
        {
            return false;
        }

        while (from < closure.NodeCount && closure.Origin(from)?.Named is null)
        {
            from++;
        }

        if (from == closure.NodeCount || this.ClassesOf(scope, out _) is not { } classes)
        {
            return false;
        }

        var count = closure.NodeCount;
        for (; from < count; from++)
        {
            if (closure.Origin(from) is { Named: not null } atom && this.KeyAtom(atom, classes) is var key &&
                this.PremiseNode(environment, key) is var other && other != from && !closure.HasEdge(other, from, OriginPremiseRule.Identity))
            {
                AddPremiseEdge(closure, from, other, OriginPremiseRule.Identity, RegionCases.Every);
                AddPremiseEdge(closure, other, from, OriginPremiseRule.Identity, RegionCases.Every);
            }
        }

        return closure.NodeCount != count;
    }

    // SPEC 8.2.3, 15.2.2 (PLAN G2414): whether each Origin of `a` is proven equal, in every case, to the one at its position in `b`, a Type equal
    // to it modulo Origins (TyCtxt.Erase). The proof rests on the declared, the input and the associated premises alone: a request that sets
    // another rule aside (NotOfTypes) would read it back through the atoms' edges, which are of rule Associated. SPEC 15.6.4: what a callable
    // chooses in `a` (BoundOrigin.IsChoice) may be each Origin of `b`, one for all its places in `a`, and what it chooses in `b` is that alone.
    private bool EqualOrigins(OriginPremiseEnvironment environment, BoundType a, BoundType b)
    {
        var chosen = (Dictionary<BoundOrigin, BoundOrigin>?)null; // What stands in `b` where a choice of `a` was met first.
        return Equal(a, b);

        bool Equal(BoundType one, BoundType other)
        {
            if (ReferenceEquals(one, other) && !Array.Exists(this.SummaryOf(one).Nodes, static origin => origin.IsChoice))
            {
                return true;
            }

            var (x, y) = (this.PartsOf(one), this.PartsOf(other));
            var equal = Proven(one.Origin, other.Origin);
            for (var i = 0; equal && i < x.Origins.Count; i++)
            {
                equal = Proven(x.Origins[i], y.Origins[i]);
            }

            for (var i = 0; equal && i < x.Types.Count; i++)
            {
                equal = Equal(x.Types[i], y.Types[i]);
            }

            return equal;
        }

        bool Proven(BoundOrigin? p, BoundOrigin? q)
        {
            if (p is { IsChoice: true } && q is not null)
            {
                if ((chosen ??= new()).TryAdd(p, q))
                {
                    return true;
                }

                p = chosen[p];
            }

            if (ReferenceEquals(p, q) || p is null || q is null || p.IsChoice || q.IsChoice)
            {
                return ReferenceEquals(p, q);
            }

            var (m, n, every) = (this.PremiseNode(environment, p), this.PremiseNode(environment, q), RegionCases.Every);
            return environment.Closure.Entails(m, n, every, NotOfTypes) == OriginEntailment.Proven && environment.Closure.Entails(n, m, every, NotOfTypes) == OriginEntailment.Proven;
        }
    }

    // `longer outlives` the meet of what `within` stores and `arguments`, exact per Semantics case: IdentityPremises' forward edges.
    private void AddMeetPremises(OriginPremiseEnvironment environment, int longer, BoundType within, IReadOnlyList<BoundOrigin> arguments, OriginPremiseRule rule, Koto from)
    {
        var slots = (List<(BoundOrigin Slot, BorrowPattern Case)>?)null;
        var stored = this.StoredMeet(within, from, environment.Comparison, ref slots);
        for (var i = 0; i < arguments.Count; i++)
        {
            stored = stored is null ? arguments[i] : this.Meet(stored, arguments[i]);
        }

        var named = BorrowPattern.None;
        for (var i = 0; i < (slots?.Count ?? 0); i++)
        {
            named |= slots![i].Case;
        }

        var (pattern, varying) = (BorrowPattern.None, named.WithinCaseBound ? named : BorrowPattern.None);
        do
        {
            var meet = stored;
            for (var i = 0; i < (slots?.Count ?? 0); i++)
            {
                if (varying.IsNone || slots![i].Case.PresentIn(pattern))
                {
                    meet = meet is null ? slots![i].Slot : this.Meet(meet, slots![i].Slot);
                }
            }

            AddPremiseEdge(environment.Closure, longer, this.PremiseNode(environment, meet ?? BoundOrigin.Static), rule, RegionCases.Exact(pattern, varying));
        }
        while (!(pattern = pattern.Next(varying)).IsNone);
    }

    // A premise in the Semantics cases `cases` (a published row's, SPEC 15.6.5).
    private void AddPremise(OriginPremiseEnvironment environment, BoundOrigin longer, BoundOrigin shorter, bool equality, OriginPremiseRule rule, RegionCases cases)
    {
        if (!cases.Absent.IsNone && !this.HoldsInScope(environment, ref cases))
        {
            return;
        }

        var a = this.PremiseNode(environment, longer);
        var b = this.PremiseNode(environment, shorter);
        AddPremiseEdge(environment.Closure, a, b, rule, cases);
        if (equality)
        {
            AddPremiseEdge(environment.Closure, b, a, rule, cases);
        }
    }

    // Whether a premise that needs the binders of `cases`' Absent to be `owner` (PairBinder.NotOwner) holds in some Semantics case of the environment's scope (SPEC 8.15.2),
    // with the numbers that tell its cases apart there: one of a Semantics that the binder does not admit in the scope is absent in every case.
    private bool HoldsInScope(OriginPremiseEnvironment environment, ref RegionCases cases)
    {
        var (binders, absent, holds) = (this.RentBinders(), cases.Absent, true);
        this.PairBinders(this.RelationScope(ref environment.At, environment.Comparison), binders);
        foreach (var binder in binders)
        {
            if (!(binder.Numbers & absent).IsNone)
            {
                var needed = binder.NotOwner(binder.Admitted);
                absent = absent.Less(binder.Numbers.Less(needed));
                holds &= binder.Admitted.Contains(SemanticsKind.Owner);
            }
        }

        cases = new(cases.Fixed, absent);
        this.ReturnBinders(binders);
        return holds;
    }

    // The catalog's context-dependent premises from `from` outward (for a request, its use; a conformance's comparison is made at the
    // conformance, so its requirement's frames are never walked: ComparedRequirement), but the contract the requests judge (the
    // literal of the comparison, CallableInstance.Literal; a definition's set-aside excludes the rule Result, DefinitionProves):
    // associated formation and requirements (R4), the inputs (R2, a Closure's call receiver among them), the Types its where clause names
    // (R2, WhereType) and result (R3) of each enclosing signature, a computed or requirement Property's header being its getter's result
    // (SPEC 11.4), and the clauses of each established enclosing declaration, that getter's among them (R1). Then the premises of the
    // comparisons the request is made in (ContractRelations' Assume) and the law of a projection. What it gives is a contract's: no fact of a
    // body (R5) is among it, as a call's retention reads it for a callee that may be the calling body itself (SPEC 15.6.4; PLAN G2477); a
    // request adds R5.
    private void ExtractOriginPremises(OriginPremiseEnvironment environment, Koto? from)
    {
        Koto? previous = null;
        var own = true; // Whether the next container frame is the use's own Type.
        for (var node = from; node is not null; previous = node, node = node.Parent)
        {
            if (!PremiseFrame(node, previous) || ReferenceEquals(node, environment.Comparison.Literal))
            {
                continue;
            }

            var requirement = IsAssociatedRequirement(node);
            if (requirement && AssociatedFormationType(node) is { } formation)
            {
                this.AddTypePremises(environment, formation, OriginPremiseRule.Associated);
            }

            this.AddConformancePremises(environment, node);
            this.AddAssociatedRequirementPremises(environment, node);
            var signature = node is FunctionKoto or FunctionTypeKoto or PropertyAccessorKoto ? node : HeaderGetter(node, previous);
            var header = signature is FunctionKoto specialized && this.specializations.TryGetValue(specialized, out var entry) ? entry : null;
            // What the header of a specialization owes is judged at a Type argument (JudgedAt), to which its own Types give nothing (SPEC 8.13.2).
            if (signature is not null && (header is null || previous is null || !IsSpecializationArgument((FunctionKoto)signature, previous)))
            {
                // A Function Type quantifies well-formed inputs just as a declaration does. Their intrinsic
                // relations are assumptions only while checking that signature, never in the enclosing body.
                for (var i = 0; i < InputCount(signature); i++)
                {
                    if (this.BoundInputType(signature, i) is { } input)
                    {
                        input = signature is FunctionTypeKoto ? this.OwedType(input, InputType(signature, i)!) : input; // A clause's, as its contract states it.
                        this.AddTypePremises(environment, input, OriginPremiseRule.Input);
                        this.AddOwnerCase(environment, input);
                    }
                }

                this.AddWherePremises(environment, signature, null, OriginPremiseRule.Input);
                if (signature is FunctionKoto { IsAnonymous: true } literal && HirTables.ClosureStorage(literal) is { } plan)
                {
                    this.AddReceiverPremises(environment, literal, plan);
                }

                // SPEC 15.3.7, 15.6.1: the result Type's well-formedness, its Types' own clauses included, is a premise of the definition
                // (Binding.ResultPremises.cs).
                if (AssumedResult(signature) is { } result)
                {
                    this.AddDefinitionResultPremises(environment, result);
                }
            }

            if (header is not null)
            {
                this.AddHeaderPremises(environment, header); // Last: a Type is entered once, and what the header has proven of its own Types stands in the body.
            }

            // Only declaration contracts are assumptions: the use's own struct or enum D adds its formation once published, in every frame of
            // D (SPEC 15.3.2, 15.3.3, 15.6.1; O-774 (A); DECISIONS R7-M422 rule W): the remaining conditions are computed from the public
            // premises before publication, and later judgments read the formation. An outer container adds its clauses alone. A local
            // relation being checked must never prove itself, and a Field's or payload's rows are its Type's formation, never an obligation
            // (PublishFormations).
            if ((signature is FunctionKoto or PropertyAccessorKoto || node is DeclarationContainerKoto || requirement) &&
                this.originDeclarations.TryGetValue(signature ?? node, out var declaration) && declaration.Completed)
            {
                this.AddDeclarationPremises(environment, declaration.Relations);
                if (node is DeclarationContainerKoto && own && declaration.FormationPublished)
                {
                    this.AddDeclarationPremises(environment, declaration.FormationRows);
                }
            }

            // The conditions of the conformances that its formation uses as evidence, the last rows of the same list (NextClause; PLAN G2242).
            if (own && (node is StructKoto or EnumKoto))
            {
                this.AddDeclarationPremises(environment, CollectionsMarshal.AsSpan(this.GivenEvidence(this.SelfType(HirTables.Symbol(node)!), node, default)));
            }

            own &= node is not DeclarationContainerKoto;
        }

        this.AddConstraintPremises(environment, from, null, environment.Comparison.Scope); // SPEC 8.8.2, 15.3.7: a conformance's, from its own scope.
        environment.Premised = environment.Instance is null && from is not null ? environment.Comparison.Scope ?? this.ConstraintScope(from) : null;
        this.Assume(environment, environment.Comparison);
        this.AddProjectionPremises(environment);
    }

    // SPEC 8.13.2 (DECISIONS Q135): the premises of a specialization, at its Type arguments, where its header proves what the conformances need that it uses (OweConditions), and in its body: beside the
    // clauses that it inherits, the well-formedness of its arguments and what the definition of its original assumes of its own signature and of the Types that its Constraints name (WhereType), read with
    // these arguments before their projections are resolved (Restated), but for what a conformance that such a Type is formed by needs. Each call of the original proves these and counts them (AddClausePremises).
    private void AddHeaderPremises(OriginPremiseEnvironment environment, Specialization header)
    {
        var original = header.Original.Declaration;
        foreach (var argument in header.Arguments)
        {
            Add(argument); // Closed: no slot of the original stands in it.
        }

        for (var i = 0; i < InputCount(original); i++)
        {
            Add(this.BoundInputType(original, i));
        }

        Add(AssumedResult(original));
        if (this.scopes.GetValueOrDefault(original)?.Constraints is { } clauses)
        {
            foreach (var fact in clauses.DirectFacts)
            {
                Add(WhereType(fact) is { } named ? clauses.Stated(named) : null);
            }
        }

        // A layer over a projection takes its Semantics from what that one resolves to (SelectorBinding), so a Type that has one is left out.
        void Add(BoundType? written)
        {
            if (written is { LayersProjection: false } && this.Substitute(written, Restated(header)) is { } type)
            {
                this.AddStatedTypePremises(environment, type, OriginPremiseRule.Input, OriginPremiseRules.Of(OriginPremiseRule.Evidence));
            }
        }
    }

    // R5, SPEC 15.6.1, 15.6.5, a request's alone (BeginRequest): the well-formedness of a borrow of a complete local Place, the body's
    // obligation, which its finite Origin proves without premises: every such Place of the use's own body among the graph's expressions adds its
    // stored Origins, including Places that those Origins introduce, so the closure applies R5 at every expression it reaches. So it serves
    // only a request of the body that declares the local, never its own declaration; a nested body or signature (a nested or anonymous
    // function's, a Function Type's) has only its own premises, the local's Origins being fixed there (SPEC 15.2.2, 15.3.4). A comparison is
    // judged from premises alone, except that a relation requiring an Origin to outlive a Borrow of a local of the body also follows from
    // every Origin stored in that local (SPEC 15.3.7, 15.6.1; PLAN G491; the owner's 「(b)にする」 and 「(a)」): so there R5 starts only from
    // the request's shorter end, through the Places its stored Origins introduce, and EntailsOrigin judges a meet operand by operand.
    // The one choice of R5's form (PLAN G1082), over the nodes from `from`: outside a comparison at every node it was not applied to
    // (AddLocalPlacePremises); in one from the request's shorter end, then J1 over the nodes from `from` (AddComparisonPlaces).
    private void AddPlacePremises(OriginPremiseEnvironment environment, int from)
    {
        if (InComparison(environment.Comparison))
        {
            this.AddComparisonPlaces(environment, from);
            return;
        }

        this.AddLocalPlacePremises(environment);
    }

    // SPEC 15.4.4, 15.6.5 (PLAN G492): a region of a local of the body is bounded by each Origin the body recorded as outliving it, a
    // stored value's or another region's, in turn, in the Semantics cases the bound exists in (its Condition; SPEC 8.15.2, 15.6.5); a
    // later store only adds bounds. The rows of `region` at `node`, a place's or a named region's (AddComparisonPlaces).
    private void AddRegionBounds(OriginPremiseEnvironment environment, BoundOrigin region, int node)
    {
        for (var bound = 0; this.LocalRegionBound(region, bound) is { } entry; bound++)
        {
            AddPremiseEdge(environment.Closure, this.PremiseNode(environment, entry.Origin), node, OriginPremiseRule.LocalPlace, entry.Cases);
        }
    }

    // R5 in a comparison from the request's shorter end (none while an environment's base is built, BeginRequest), after what the
    // comparison owes on a region of a call, then J1 over the nodes from `from`: the base's own at its build, the request's own after it.
    // Each edge of a chain through a call's region is a judged row of the body, or a premise of the contract that the comparison is made
    // under. An edge into the region is such a premise (AddRequiredPremises), which each caller of the function value proves for the same
    // Origins, such a row, or the law of the meet; an edge out of it is owed, and judged by the body. The comparison's answer is
    // conditional on that contract, and nothing else reads it. A call that owes such a premise and is not judged yet is that call's open
    // issue, with or without a region: a layer over an abstract Type in the result (PLAN G2134), and a Type slot that a nested signature
    // binds (G2225).
    private void AddComparisonPlaces(OriginPremiseEnvironment environment, int from)
    {
        var body = PremiseSignature(environment.Use);
        var closure = environment.Closure;
        var places = environment.Places;
        if (environment.Shorter is { } shorter && closure.TryNode(shorter, out var start))
        {
            closure.AddPlace(start, places);
        }

        this.AssumeOwed(environment); // What the comparison owes on a region of a call (ContractRelations).
        for (var i = 0; i < places.Count; i++)
        {
            if (this.LocalPlaceType(environment, places[i], body) is { } stored)
            {
                this.AddStoredPremises(environment, stored, places[i], OriginPremiseRule.LocalPlace);
                closure.AddLongerEnds(places[i], OriginPremiseRule.LocalPlace, places);
            }
            else if (this.LocalRegionOf(environment, places[i], body) is { } region)
            {
                this.AddRegionBounds(environment, region, places[i]);
                closure.AddLongerEnds(places[i], OriginPremiseRule.LocalPlace, places);
            }
        }

        // J1 (the owner's O-264 Q5 (a), O-286 (a)): the recorded bounds of every other region of the body that the request or the
        // comparison's premises name, and of a region among them in turn, each node and bound once (O(N + B) per request), each in its
        // Condition's cases as above; R5's start stays the request's shorter end (G491's (b): a Borrow such a bound names gets no
        // stored premises).
        for (var node = from; node < closure.NodeCount; node++)
        {
            this.AddProjectionPremises(environment);
            if (!closure.IsPlace(node) && this.LocalRegionOf(environment, node, body) is { } named)
            {
                this.AddRegionBounds(environment, named, node);
            }
        }
    }

    // R5 outside a comparison at each node from the first one it was not applied to, the nodes its stored Origins introduce included.
    private void AddLocalPlacePremises(OriginPremiseEnvironment environment)
    {
        var body = PremiseSignature(environment.Use);
        for (var closure = environment.Closure; environment.LocalPlaces < closure.NodeCount; environment.LocalPlaces++)
        {
            this.AddProjectionPremises(environment);
            if (this.LocalPlaceType(environment, environment.LocalPlaces, body) is { } stored)
            {
                this.AddStoredPremises(environment, stored, environment.LocalPlaces, OriginPremiseRule.LocalPlace);
            }
        }
    }

    // SPEC 15.3.6 ("the body's Proven relations, with the premises, also prove the one they lead from to outlive the other; they are no premise,
    // and never prove a relation between fixed Origins"), 15.6.1 ("so none proves itself or a chain between fixed Origins"), 15.6.5 (PLAN G2199
    // U3, G2477; OrderedInBody, PremiseCases): what `body` states along the ways that lead down from each Origin of `longer` and up into each
    // of `shorter`, a meet's operands each: down, from each inner node of the chains (InnerNodeIn) reached, every Origin it is recorded to
    // outlive (Below, a meet's among them), and on from each that is an inner node; up, into each one reached, every bound recorded on it
    // (Parents), and on into each that is an inner node, and into each Origin that a local Place reached stores (R5, a step of the way up: a
    // Borrow of a part of a local lies below each Origin the local stores, 15.6.5). Each as an edge in the cases of its Condition, both ends as
    // stored, which the row's producer read (SuppliedAtUse with the row; the owner's O-385 (a): one reading per stored Origin), receivers and
    // substitutions resolved (ResolvedAtUse), no region read as its value again, as a premise endpoint is (PremiseNode): it may lie inside its
    // value (O-363). R5's own edges by AddLocalPlacePremises over the nodes, BeginRequest's included. A way ends at an Origin that is no inner
    // node, a fixed one among them, so an added edge leaves a fixed Origin only on a way up and enters one only on a way down, and no path
    // joins two fixed Origins but through the request's own Origins, where it proves the request itself. One set per request: the ways start
    // at the request's Origins, never at what earlier requests left in a session environment. Each inner node is read once per way, so it ends
    // where relations lead in a circle, and it asks no candidate, so it starts no other request.
    private void AddBodyRelations(OriginPremiseEnvironment environment, ExecutableBody body, ReadOnlySpan<BoundOrigin> longer, ReadOnlySpan<BoundOrigin> shorter)
    {
        Debug.Assert(environment.Instance is null && !InComparison(environment.Comparison), "A stored end is read as stored: no instance image and no comparison's reading applies (InternalInvariant; PLAN G2309).");
        const int Down = 1, Up = 2;
        var scratch = this.RentRegionScratch();
        try
        {
            var (work, ways) = (scratch.Work, scratch.Open);
            foreach (var origin in longer)
            {
                Enter(origin, Down);
            }

            foreach (var origin in shorter)
            {
                Enter(origin, Up);
            }

            var places = PremiseSignature(environment.Use);
            for (var i = 0; i < work.Count; i++)
            {
                if (ways[i] == Up && work[i] is { Kind: OriginKind.Projection, Binder: VariableKoto } &&
                    this.LocalPlaceType(environment, StoredNode(work[i]), places) is { } stored)
                {
                    foreach (var held in new StoredOrigins(this, stored, ref environment.At, environment.Comparison))
                    {
                        if (held.Origin is { } origin)
                        {
                            Enter(origin, Up);
                        }
                    }
                }

                if (this.Region(work[i]) is not { } row)
                {
                    continue;
                }

                this.OriginProofMetrics?.CandidateStep();
                var (node, up) = (StoredNode(work[i]), ways[i] == Up);
                for (var b = 0; b < (up ? row.Parents.Count : row.BelowCount); b++)
                {
                    var other = up ? row.Parents[b].Entry : row.Below(b);
                    var origin = this.ResolveReceiver(this.CompletedOrigin(other.Origin));
                    var end = StoredNode(origin);
                    AddPremiseEdge(environment.Closure, up ? end : node, up ? node : end, OriginPremiseRule.LocalPlace, other.Cases);
                    Enter(origin, ways[i]);
                }
            }

            this.AddLocalPlacePremises(environment);
        }
        finally
        {
            this.ReturnRegionScratch(scratch);
        }

        // The node of a stored end (above).
        int StoredNode(BoundOrigin origin) => environment.Closure.Node(this.ResolvedAtUse(environment, origin), out _);

        // Each inner node that `origin` is, or a meet names, queued once for the way `way`.
        void Enter(BoundOrigin origin, int way)
        {
            for (var k = 0; k < (origin.Kind == OriginKind.Intersection ? origin.Operands.Count : 1); k++)
            {
                var atom = origin.Kind == OriginKind.Intersection ? origin.Operands[k] : origin;
                var seen = scratch.Index.GetValueOrDefault(atom);
                if (InnerNodeIn(atom, body) && (seen & way) == 0)
                {
                    scratch.Index[atom] = seen | way;
                    scratch.Work.Add(atom);
                    scratch.Open.Add(way);
                }
            }
        }
    }

    // R5's Place: the stored Type of the local that `node` borrows (a Borrow of a part of it has the local's Origin, PlaceOrigin), when it
    // is a local of the use's own body other than the one being declared, at an owning or borrow layer; otherwise null.
    private BoundType? LocalPlaceType(OriginPremiseEnvironment environment, int node, Koto? body)
        => environment.Closure.Origin(node) is { Kind: OriginKind.Projection, Binder: VariableKoto variable } &&
            this.symbols.TryGetValue(variable, out var local) && local.Type is { Semantics: SemanticsKind.Owner or SemanticsKind.Ref or SemanticsKind.Uniq } stored &&
            !IsWithin(environment.Use, variable) && ReferenceEquals(PremiseSignature(variable), body) ? stored : null;

    // R5's region: the region `node` is, when it is a slot of a body local of the use's own body (a region owner, PLAN G922) other than the
    // one being declared (the use is not within its DeclaringPart); otherwise null. A nested body or signature has no such premise: there
    // the region is a fixed Origin (SPEC 15.3.4, 15.6.5).
    private BoundOrigin? LocalRegionOf(OriginPremiseEnvironment environment, int node, Koto? body)
        => LocalRegionOf(environment.Closure.Origin(node), environment.Use, body);

    // R1: an established enclosing declaration's clauses, and its domains (PremiseRule).
    private void AddDeclarationPremises(OriginPremiseEnvironment environment, ReadOnlySpan<OriginRelation> relations)
    {
        foreach (var relation in relations)
        {
            this.AddPremise(environment, relation.Longer, relation.Shorter, relation.Equality, PremiseRule(relation.Rule, OriginPremiseRule.Declaration), relation.Cases);
        }
    }

    // SPEC 8.6.1, 8.5.4 (O-820 (B'); DECISIONS R7-M460): a conformance's verification assumes its conditions once published
    // (PublishConformanceConditions), where its clause or one of its associated specifications `node` is judged: a specification's proof of
    // 8.5.4's conditions and an application of a family that either writes (ValidateAssociatedApplications). What is judged for one path has that path's
    // column alone: a specification, for each that it specifies (EntailsOrigin), and what one path placed at it or at a clause (ProvesPlaced). What the clause itself
    // writes has the columns of its paths, its Contract's parents' too, which each use of the conformance owes. A conformance's comparison, which is made
    // at that clause, has its own path's too (AddConformingPremises): a use of `S is Parent` owes no condition of the child's bindings (SPEC 8.6.1, O-820).
    private void AddConformancePremises(OriginPremiseEnvironment environment, Koto node)
    {
        var requirement = environment.Comparison.Requirement;
        if (this.publishesConditions != true || requirement.Declared is not null || node is not IsKoto clause || ConformingDeclaration(clause) is null)
        {
            return;
        }

        foreach (var path in this.impls.InPass.Paths)
        {
            if (requirement.Conformance is { } judged ? ReferenceEquals(path, judged) : path.InheritedFrom is null && ReferenceEquals(path.Declaration, clause))
            {
                this.AddDeclarationPremises(environment, CollectionsMarshal.AsSpan(path.OriginConditions));
            }
        }
    }

    // SPEC 8.5.1, 8.8.1, 8.9.2 (PLAN G3585): the paths that the associated specification around `use` specifies, once their conditions are published: those whose Contract
    // declares the identity, by whichever reference of the conformance (PathAssociated), a parent Contract's under its own conformance alone, and in a conditional
    // conformance's block that conformance's only. A duplicate, colliding or disagreeing path (FailedPath) that published nothing is none: its record stands.
    // Null at any other place.
    private List<BoundConformancePath>? SpecifiedPaths(Koto use)
    {
        var node = this.publishesConditions == true ? use : null;
        while (node is not (null or FunctionKoto or DeclarationContainerKoto or IsKoto { IsAssociatedConstraint: true }))
        {
            node = node.Parent;
        }

        if (node is not IsKoto clause || ConformingDeclaration(clause) is not { } conforming || this.AssociatedIdentity(HirTables.TypeOf(clause.Left)) is not { } identity)
        {
            return null;
        }

        List<BoundConformancePath> paths = [];
        var block = (clause.Parent as CodeBlockKoto)?.Parent;
        foreach (var path in this.impls.InPass.Paths)
        {
            if (path.InheritedFrom is null && ReferenceEquals(path.Type.Declaration, conforming) && (block is null || ReferenceEquals(path.Declaration.Parent, block)) &&
                this.PathAssociated(path, identity) is { } own && path.Contract.Contract!.Declares(own) && path.AssociatedStorage.ContainsKey(own) &&
                (path.OriginConditions.Count != 0 || FailedPath(path) is null))
            {
                paths.Add(path);
            }
        }

        return paths.Count == 0 ? null : paths;
    }

    // SPEC 8.5.4: an associated application's inherited formation and its requirement's clauses, substituted with its
    // arguments; the requirement's own declaration is not a premise of itself. So are those of each application for every Origin on a Constraint's subject.
    private void AddAssociatedRequirementPremises(OriginPremiseEnvironment environment, Koto node)
    {
        for (var link = node is IsKoto { IsAssociatedConstraint: false } clause ? HirTables.TypeOf(clause.Left) : null; link is { Kind: BoundTypeKind.AssociatedProjection }; link = link.Components[0])
        {
            if (this.IsFamily(link))
            {
                this.AddFamilyPremises(environment, link.Symbol!.Declaration, this.AppliedFormation(link, this.ConstraintScope(node)), (BoundOrigin[])link.OriginArguments);
            }
        }

        if (AssociatedHead(node) is not OriginApplicationKoto || HirTables.Symbol(node) is not { Kind: BindingSymbolKind.AssociatedType } associated ||
            ReferenceEquals(associated.Declaration, node))
        {
            return;
        }

        this.AddFamilyPremises(environment, associated.Declaration, this.InheritedAssociatedFormation(node), this.AssociatedParameters(node));
    }

    private void AddFamilyPremises(OriginPremiseEnvironment environment, Koto family, BoundType? formation, ReadOnlySpan<BoundOrigin> arguments)
    {
        if (formation is not null)
        {
            this.AddTypePremises(environment, formation, OriginPremiseRule.Associated);
        }

        if (!this.originDeclarations.TryGetValue(family, out var requirement) || !requirement.Completed)
        {
            return;
        }

        foreach (var relation in requirement.Relations)
        {
            var a = this.SubstituteStoredOrigin(relation.Longer, family, arguments);
            var b = this.SubstituteStoredOrigin(relation.Shorter, family, arguments);
            this.AddPremise(environment, a, b, relation.Equality, OriginPremiseRule.Associated, RegionCases.Every);
        }
    }

    // SPEC 15.6.1, 15.8.2 (DECISIONS R4-M152, PLAN G270): R2 of a Closure's call receiver `R{ρ}/Env`, input 0 of its contract
    // (R4-M148): its body may assume the receiver's Type well formed. Each environment binding's Type is (AddTypePremises), and under a
    // borrowed receiver every Origin stored in one outlives ρ; under `owner/Self` the receiver is the environment by value, with no layer.
    // The bindings are the components EnvironmentType interns, read here because PublishClosure forms EnvironmentType from them only after
    // the receiver is classified and the result published. Before classification ρ is pending (DECISIONS R4-M133), so a relation naming
    // it is a row (DECISIONS R7-M66) and no edge is needed; a Borrow of a binding, `env_i`, resolves to ρ at its use (PremiseNode).
    private void AddReceiverPremises(OriginPremiseEnvironment environment, FunctionKoto literal, ClosureDef closure)
    {
        var receiver = closure.Classified && closure.Receiver != SemanticsKind.Owner
            ? this.PremiseNode(environment, this.OriginAtom(literal, OriginKind.Projection, ClosureValueSlot)) : -1;
        for (var i = 0; i < closure.Captures.Count; i++)
        {
            if (closure.Captures[i].Environment.Type is not { } binding)
            {
                continue;
            }

            this.AddEnclosedPremises(environment, binding, receiver);
        }
    }

    // SPEC 15.6.1, 15.8.2: what a Closure's environment gives, its bindings or the whole of it: it is well formed, and every Origin stored
    // in it outlives the layer it lies below (`above`, that layer's outer Origin's node; -1 for none, an environment by value). The one
    // step of a Closure body's premises (AddReceiverPremises) and of its contract's retention (AddEnvironmentPremises).
    private void AddEnclosedPremises(OriginPremiseEnvironment environment, BoundType part, int above)
    {
        this.AddTypePremises(environment, part, OriginPremiseRule.Input);
        if (above >= 0)
        {
            this.AddStoredPremises(environment, part, above, OriginPremiseRule.Input);
        }
    }

    // SPEC 15.3.4, 15.3.7, 8.1.1, 15.6.5: a well-formed input Type's premises (InputPremises: its Types' own clauses, and the Origins
    // stored below each well-formedness layer outliving that layer's Origin, a pair layer's in its binder's borrow cases) as edges under
    // `rule`, each Type entered once per environment and instance; a Type slot's item names no Origin the graph holds. A nested Function
    // Type adds none: its inputs' well-formedness is that signature's premise, proven at each call (RequireInputPremises; DECISIONS
    // R4-M137), and its result is judged where it is written (SPEC 15.3.4, 15.6.1; DECISIONS R4-M162).
    private void AddTypePremises(OriginPremiseEnvironment environment, BoundType type, OriginPremiseRule rule, OriginPremiseRules except = default)
    {
        foreach (var premise in new InputPremises(this, type, environment.Types, environment.Instance, ref environment.At, environment.Comparison, except))
        {
            if (premise.Longer is { } longer)
            {
                this.AddPremise(environment, longer, premise.Shorter, premise.Equality, PremiseRule(premise.Rule, rule), premise.Cases);
            }
        }
    }

    // Those of a Type that a definition's clauses name, none of them over a family (OverFamily).
    private void AddStatedTypePremises(OriginPremiseEnvironment environment, BoundType type, OriginPremiseRule rule, OriginPremiseRules except = default)
    {
        foreach (var premise in new InputPremises(this, type, environment.Types, environment.Instance, ref environment.At, environment.Comparison, except))
        {
            if (premise.Longer is { } longer && !this.OverFamily(longer, premise.Shorter))
            {
                this.AddPremise(environment, longer, premise.Shorter, premise.Equality, PremiseRule(premise.Rule, rule), premise.Cases);
            }
        }
    }

    // SPEC 15.4.3, 8.1.1: an input's unnamed pair Origin, the pair's own `o` or an application's input atom (BorrowCondition), is `static` in
    // each case where its binder is no borrow, as its call reads it (PairOuterImage, CallType): an edge that fixes the binder so, which a
    // closure follows only where its every case does (OriginPremiseClosure.Entails' parts, A5's classes); none where the binder
    // admits borrows alone.
    private void AddOwnerCase(OriginPremiseEnvironment environment, BoundType input)
    {
        if (this.StoredSlot(input, ref environment.At, out var slot, environment.Comparison) is { } outer && RequiredCondition(slot) is { IsNone: false } binder &&
            (outer is { Kind: OriginKind.Parameter, Slot: < 0 } || outer.BorrowCondition is not null))
        {
            AddPremiseEdge(environment.Closure, this.PremiseNode(environment, outer), environment.Closure.Node(BoundOrigin.Static, out _), OriginPremiseRule.OwnerCase, new(BorrowPattern.None, binder));
        }
    }

    // SPEC 15.3.3: a well-formed result Type's clauses (NextClause) are premises under `rule` (R3), its declaration's formation part only once
    // published (rule W, AwaitsPublication); an input's are InputPremises' (R2). It allocates nothing, so it does not read PublishedClauses.
    private void AddTypeClausePremises(OriginPremiseEnvironment environment, BoundType type, OriginPremiseRule rule)
    {
        var cursor = this.GivenClauses(type, environment.Use, environment.Comparison);
        while (this.NextClause(type, ref cursor, environment.Use, environment.Comparison, out var clause))
        {
            if (!this.AwaitsPublication(cursor))
            {
                this.AddPremise(environment, clause.Longer, clause.Shorter, clause.Equality, PremiseRule(clause.Rule, rule), clause.Cases);
            }
        }
    }

    // Rule W (O-774 (A); DECISIONS R7-M422): a declaration's formation part (its rows after its Relations) is a premise once published;
    // whether the clause NextClause last gave at `cursor` is such a row (FormationOf) still unpublished. Its readers: AddTypeClausePremises,
    // PublishedClauses, InputPremises and ClauseObligationPart, which leaves out what the Type does not give. The clauses of a requirement's part (AddDeclaredPart) are owed by each call, whenever the comparison reads them.
    private bool AwaitsPublication(in ClauseCursor cursor) => this.FormationOf(cursor) is { FormationPublished: false };

    // The clauses of `type` that NextClause gives from `cursor` on, those that await a publication left out.
    private List<OriginRelation> PublishedClauses(BoundType type, ClauseCursor cursor, Koto use, in CallableInstance comparison)
    {
        List<OriginRelation> clauses = [];
        while (this.NextClause(type, ref cursor, use, comparison, out var clause))
        {
            if (!this.AwaitsPublication(cursor))
            {
                clauses.Add(clause);
            }
        }

        return clauses;
    }

    // SPEC 15.6.1, 15.3.3 (PLAN G962 C1): a named function's definition assumes its result Type well formed (R3): every Origin stored
    // below a well-formedness layer outlives that layer's Origin (AddResultPremises), and each of its Types' own clauses holds; each call
    // proves them for its substituted result (RequireResultPremises). A conformance's comparison assumes the same of its requirement's
    // result, read at the bound reference (AddRequirementPremises); a Function Type's required signature gives its layers alone
    // (AddRequiredPremises).
    private void AddDefinitionResultPremises(OriginPremiseEnvironment environment, BoundType result)
    {
        this.AddResultPremises(environment, result);
        var query = this.visitedParts.Begin(this.storageVersion);
        try
        {
            this.ResultClausePart(environment, result, query);
        }
        finally
        {
            this.visitedParts.End(query);
        }
    }

    // The result's Types' own clauses down to a nested Function Type, whose per-call Origins cannot leave their binder (SPEC 15.3.4);
    // each distinct part once per query.
    private void ResultClausePart(OriginPremiseEnvironment environment, BoundType type, uint query)
    {
        if (!type.StoresOrigin || type.Kind == BoundTypeKind.Function)
        {
            return;
        }

        this.AddTypeClausePremises(environment, type, OriginPremiseRule.Result);
        for (var i = 0; i < type.Components.Count; i++)
        {
            if (this.FirstVisit(type.Components[i], query))
            {
                this.ResultClausePart(environment, type.Components[i], query);
            }
        }
    }

    // SPEC 15.6.1 well-formedness as a premise: every Origin stored below a well-formedness layer of the result (WellFormedLayer, as an
    // input's: a pair layer in its binder's borrow cases, SPEC 15.6.5, 8.15.2; PLAN G1945) outlives that layer's Origin, a held Function
    // Type's fixed Origins included (AddStoredPremises), which each use proves. A nested Function Type's own layers
    // add none: its inputs' well-formedness is that signature's premise and its result is judged where it occurs (SPEC 15.3.4, 15.6.1), so
    // the well-formedness inside it stays an obligation of the definition.
    private void AddResultPremises(OriginPremiseEnvironment environment, BoundType type)
    {
        if (!type.StoresOrigin || type.Kind == BoundTypeKind.Function || !environment.Results.Add((type, environment.Instance)))
        {
            return;
        }

        if (this.WellFormedLayer(type, ref environment.At, environment.Comparison) is { Target.StoresOrigin: true } layer)
        {
            this.AddStoredPremises(environment, layer.Target, this.PremiseNode(environment, layer.Outer), OriginPremiseRule.Result, layer.Condition);
        }

        if (TryPairLayer(type, out _, out var target))
        {
            this.AddResultPremises(environment, target);
            return;
        }

        for (var i = 0; i < type.Components.Count; i++)
        {
            this.AddResultPremises(environment, type.Components[i]);
        }
    }

    // Every Origin stored in `type` (OwnedOrigins, SPEC 15.2.3; StoredOrigins, a held Function Type's fixed Origins included) outlives the
    // node `shorter`, under `rule`: a result's, a local Place's and a Closure environment's walk (an input's is InputPremises').
    // `condition` is the Semantics case of the storage itself; a stored slot holds only in its binder's borrow cases (its item's Case),
    // while every other stored Origin holds in every case (SPEC 15.6.5). A revisit would add the same edges, which the closure reaches
    // anyway (DECISIONS BU-19, PLAN G309).
    private void AddStoredPremises(OriginPremiseEnvironment environment, BoundType type, int shorter, OriginPremiseRule rule, BorrowPattern condition = default)
    {
        foreach (var stored in new StoredOrigins(this, type, ref environment.At, environment.Comparison))
        {
            if (stored.Origin is { } longer)
            {
                AddPremiseEdge(environment.Closure, this.PremiseNode(environment, longer), shorter, rule, new(condition | stored.Case));
            }
        }
    }

    // The storage of one proof request: its graph and closure, the resolved endpoint of each premise Origin, the Types already
    // visited and the resolving declarations. Clear releases every reference and keeps the capacity.
    private sealed class OriginPremiseEnvironment(bool shared)
    {
        // The use the environment is built for (a request's use, or a premise session's anchor), whose constraint scope the
        // environment's pair layers find once (UseScope).
        private UseScope at;

        internal OriginPremiseClosure Closure { get; } = new();

        // Each premise endpoint resolved at the use (PremiseNode), which a truncation keeps (PLAN G1082).
        internal Dictionary<BoundOrigin, BoundOrigin> Resolved { get; } = new(ReferenceEqualityComparer.Instance);

        // The Types whose premises are entered, and the results, each once per instance the walk is read under (Instance).
        internal HashSet<(BoundType Type, BoundType? Instance)> Types { get; } = new();

        internal HashSet<(BoundType Type, BoundType? Instance)> Results { get; } = new();

        // The Type instance a walk of a held definition's enclosing declarations is read under (ExtractHeldPremises), whose declaration's
        // Origin slots stand for its Origin arguments at every premise endpoint (PremiseNode); null outside such a walk.
        internal BoundType? Instance { get; set; }

        // Whether the graph is of a nested body's contract, or of a value's whose body no one sees, to which the declarations around state nothing (SPEC 15.6.4): what the body forms of them
        // (Mir.MirContracts), or what the group of the value may do, completes it. Written by FormContract alone.
        internal bool Nested { get; set; }

        internal List<OriginDeclaration> Resolvers { get; } = new();

        internal Koto Use { get => this.at.Use; set => this.at = new(value); }

        internal ref UseScope At => ref this.at;

        // The Callable comparison the request is made in (ProvesOriginOutlives), default for any other request.
        internal CallableInstance Comparison { get; set; }

        // The request's shorter end (EntailsOrigin), where R5 starts in a comparison; null for an environment without one (a body's
        // oracle, retention).
        internal BoundOrigin? Shorter { get; set; }

        // In a comparison, R5's Places from the shorter end: its node, then the nodes its stored Origins introduce, each once.
        internal List<int> Places { get; } = new();

        // Outside a comparison, the nodes R5 was applied to, in order (AddLocalPlacePremises).
        internal int LocalPlaces { get; set; }

        // The nodes the law of a projection was applied to, in order (AddProjectionPremises).
        internal int Projections { get; set; }

        // The atoms among them of the projections that hold an Origin, in order, each linked to those equal to it modulo Origins (AddAtom).
        internal List<(int Node, BoundType Erased, int Previous, int Next)> Atoms { get; } = new();

        private readonly Dictionary<BoundType, (int First, int Last)> atomsOf = new(ReferenceEqualityComparer.Instance);

        // The scope whose Constraint premises the graph holds (ExtractOriginPremises), null for a graph of none.
        internal BindingScope? Premised { get; set; }

        // A session environment's Origin state (originStateVersion) when it was built.
        internal int Version { get; set; }

        // The region graph (RegionVersion) when it was built: a reuse at the same Origin state finds it unchanged (DECISIONS R7-M120 F-1).
        internal int RegionVersion { get; set; }

        // Whether the environment is a premise session's (OriginPremiseSession.Pool), which a request does not return.
        internal bool Shared { get; } = shared;

        // The graph built as the environment's base (BeginRequest), before any request's endpoints (PLAN G1082).
        internal (int Nodes, int Edges, int Links, int Operands, int Tops) Base { get; set; }

        // Cuts the graph back to `mark`, with R5's Places and the positions of the walks over the nodes (EndRequest, OrderedInBody). The
        // closure keeps the cases and rules of the edges cut (Truncate), which only asks more.
        internal void Cut((int Nodes, int Edges, int Links, int Operands, int Tops) mark)
        {
            this.Closure.Truncate(mark, this.Places);
            this.Places.Clear();
            (this.LocalPlaces, this.Projections) = (mark.Nodes, mark.Nodes);
            for (var last = this.Atoms.Count - 1; last >= 0 && this.Atoms[last].Node >= mark.Nodes; last--)
            {
                var (_, erased, previous, _) = this.Atoms[last];
                if (previous < 0)
                {
                    this.atomsOf.Remove(erased);
                }
                else
                {
                    this.Atoms[previous] = this.Atoms[previous] with { Next = -1 };
                    this.atomsOf[erased] = (this.atomsOf[erased].First, previous);
                }

                this.Atoms.RemoveAt(last);
            }
        }

        // Files the atom `node` of a projection behind those equal to it modulo Origins, and returns the first of them, itself where it is alone.
        internal int AddAtom(int node, BoundType erased)
        {
            var (first, previous) = this.atomsOf.TryGetValue(erased, out var known) ? known : (this.Atoms.Count, -1);
            if (previous >= 0)
            {
                this.Atoms[previous] = this.Atoms[previous] with { Next = this.Atoms.Count };
            }

            this.atomsOf[erased] = (first, this.Atoms.Count);
            this.Atoms.Add((node, erased, previous, -1));
            return first;
        }

        internal void Clear()
        {
            this.Closure.Clear();
            this.Atoms.Clear();
            this.atomsOf.Clear();
            this.Resolved.Clear();
            this.Types.Clear();
            this.Results.Clear();
            this.Resolvers.Clear();
            (this.Instance, this.Nested) = (null, false);
            this.Use = null!;
            this.Comparison = default;
            this.Shorter = null;
            this.Places.Clear();
            (this.LocalPlaces, this.Projections, this.Premised) = (0, 0, null);
            this.Base = default;
        }
    }

    // PLAN G778, G1082: a premise session, open while a judge that makes many requests runs (the declaration judge, a well-formedness
    // enumeration, an Origin inference, a whole-contract Callable comparison: ContractFits, CompareCallableContracts): its environments by
    // key, the storage they reuse, and whether it is open. An environment lives until Kept later ones are formed or the session closes,
    // never across passes, and is rebuilt when the Origin state changed; a reuse checks the region graph (BeginRequest), which a Closure's
    // classification moves (Binding.Closures.cs). No opener's request writes the other premise inputs (scopes, bound input Types, a
    // re-binding's reset of a Closure's classification, which moves nothing). The environments are the session's own scratch (PLAN G949
    // S1-e's call-scratch rule; F's ruling 187): each found by its key, the anchor (a comparison request's use) and the comparison's required
    // signature and its binder, enclosing comparisons' required signatures, requirement and literal (identity keys, the enclosing
    // ones level by level) and whether it is the requirement's alone (CallableInstance.RequirementOnly: at one use it shares every other
    // column with its full comparison; PLAN G2819), taken from Pool in order, and emptied where it gives way or at Close, which ends
    // the session. An environment is a function of its key, whichever request forms it (a comparison's requests carry its one row sink), so one
    // formed again answers as the first did; it takes the region graph as it stands, so a graph that moved without a change of Origin state is
    // found only at an environment still held. No Binding table holds them, in a program's module or the library's.
    private sealed class OriginPremiseSession
    {
        // The most environments a session holds. None in use gives way: only a request inside no other takes one (BeginRequest). The number
        // decides work and storage, never an answer: what a judge comes back to after sixteen others is formed again, for a comparison that its
        // nested ones interrupt at most once in sixteen formations, each of which reads its premises too, and for the declaration judge once
        // for each anchor (its layers' rows, then its clauses').
        private const int Kept = 16;

        // The key of each environment the session holds, in Pool's order.
        private readonly List<(Koto Anchor, BoundType? Expected, Koto? ExpectedBinder, ComparisonPremises? Outer, ComparedRequirement Requirement, FunctionKoto? Literal, bool RequirementOnly)> keys = new();

        private int formed; // The environments the session formed, one that gave way and was formed again included.

        internal List<OriginPremiseEnvironment> Pool { get; } = new();

        internal bool Open { get; set; }

        // Whether the session holds an environment (OriginPremiseStorage's Retains: only while it is open).
        internal bool Holds => this.keys.Count != 0;

        // The environment at `anchor` in `comparison`, taken from Pool where the session holds none: the earliest formed gives way past Kept.
        internal OriginPremiseEnvironment Environment(Koto anchor, in CallableInstance comparison)
        {
            for (var i = this.keys.Count - 1; i >= 0; i--)
            {
                if (ReferenceEquals(this.keys[i].Anchor, anchor) &&
                    ReferenceEquals(this.keys[i].Expected, comparison.Expected) && ReferenceEquals(this.keys[i].ExpectedBinder, comparison.ExpectedBinder) && SameRequired(this.keys[i].Outer, comparison.Outer) &&
                    this.keys[i].Requirement.Same(comparison.Requirement) &&
                    ReferenceEquals(this.keys[i].Literal, comparison.Literal) && this.keys[i].RequirementOnly == comparison.RequirementOnly)
                {
                    return this.Pool[i];
                }
            }

            var at = this.formed++ % Kept;
            if (at < this.keys.Count)
            {
                this.Pool[at].Clear();
            }
            else
            {
                this.keys.Add(default);
                if (at == this.Pool.Count)
                {
                    this.Pool.Add(new(shared: true));
                }
            }

            this.keys[at] = (anchor, comparison.Expected, comparison.ExpectedBinder, comparison.Outer, comparison.Requirement, comparison.Literal, comparison.RequirementOnly);
            return this.Pool[at];

            // Two enclosing chains are one key when their required signatures are, level by level: ExtractOriginPremises reads a chain
            // only through each level's Required and its binder, the signature's own or the requirement's, and each nested comparison builds its own chain (CallableInstance.Enclosing).
            static bool SameRequired(ComparisonPremises? a, ComparisonPremises? b)
            {
                for (; !ReferenceEquals(a, b); (a, b) = (a.Outer, b.Outer))
                {
                    if (a is null || b is null || !ReferenceEquals(a.Required, b.Required))
                    {
                        return false;
                    }
                }

                return true;
            }
        }

        internal void Close()
        {
            for (var i = 0; i < this.keys.Count; i++)
            {
                this.Pool[i].Clear();
            }

            this.keys.Clear();
            this.formed = 0;
            this.Open = false;
        }
    }
}
