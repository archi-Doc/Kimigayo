// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Binding.Contracts' expanding recursion and unbounded projection paths (SPEC 8.3.3; PLAN G563-C, G563; F's rulings G563C-1, G563-1 to
// G563-7): a Contract's validity over the Contracts that refer to one another, beside BuildContract's refinement cycle.
// - Responsibility: CheckExpandingRecursion decides SPEC 8.3.3's Expanding recursion and Unbounded Types along a projection path for
//   the pass's Contracts, over one pass graph of two node kinds: a Contract parameter, and an associated position (C, X), X of a subject
//   conforming to C. A parameter pass: each Contract reference in what `Self is K` supplies to Self or a projection of Self passes each
//   parameter of K to each parameter of the referenced Contract whose argument contains it, flat (weight 0) where the argument is that
//   parameter, expanding (weight 1) otherwise (F's Q3 (a): SPEC's "Among Contracts that refer to one another", linear). An identity
//   pass: a supplier's ground identity fact `Self.λ.X is T` (conjunction only, 8.2.3), and each Decomposition pair of its T(G) read the
//   same way, passes from (C, X), each Contract C of Self.λ (the supplier where λ is empty), to (C'', Y), each Contract of Self.σ in the
//   supplier's view, for each Self-rooted Self.σ.Y that 8.3.3's expansion step reaches in T (IdentityClasses.ExpansionCount: never a
//   subject): weight |σ| − |λ|, expanding unless Self.σ.Y is T itself; a ground with Self-rooted projections on both sides passes both
//   ways. A strongly connected set grows when it holds an expanding pass and a cycle of positive weight; it is decided when every pair
//   of a pass p into a node and a pass q out of it, both inside, follows: q's λ is empty, or p's σ is α·λ_q by declaration and Self.α
//   refines q's supplier in p's supplier's view. A decided growing set makes its current-pass suppliers erroneous; an undecided one is
//   a located Unsupported_Kd at each of them (removed by PLAN G563's pushdown-summary item).
// - Inputs: the pass's Contract shapes (contractShapes); each Contract's supply (ContractSupply, the one enumeration of what `Self is K`
//   supplies, SPEC 8.3.2: its ancestors and its own and inherited clauses, each a Constraint whole). SPEC 8.3.3 counts "each reference
//   ... in what `Self is K` supplies ... (an ancestor conformance or a Constraint)", so each ancestor conformance and every premise about
//   Self or a projection of Self among a supplied Constraint's operands, whatever the connective (`and`, `or`, `not`; F's G563C-6), pass
//   through every Contract reference they hold. Each supplied reference, an ancestor's or a Contract premise's, passes through one member
//   (AddReferencePasses): its own arguments and each projection's qualifier in its Type (F's G563C-9, G563C-12); a premise's subject and
//   required Type pass each projection's qualifier in them (F's G563C-8). The Contract's parameters and each reference's arguments are
//   read in the Contract's view as a proposition's are (NormalizedForm: SPEC's "normalized under K's premises", a completed projection
//   interpreted, 8.2.3; F's Q1 (a) and G563C-3: one interpretation). These forms are Complete here: the check runs after
//   Advance(AssociatedBindings), where every binding they read is admitted (G563C-5), so their Completion is not read. Each supplier's
//   ground identity facts (G: the direct facts among ConstraintEnvironment.DeclaredIdentityFacts, the grounds its identity tables walk;
//   a supplied instance repeats one along longer paths) and, where G holds one, its T(G)'s Decomposition (GroundsOf, Final here); a subject's Contracts from Enumerate's rows (FirstRows: rows, not a judgment) and
//   the refinement row (PremiseRefines). The node registry: a Contract's parameter nodes first, an associated node where a pass first
//   names it (AssociatedNode), for any Contract; a library Contract with a node is an earlier supplier (expansionEarlier), its own
//   identity passes read once, since this pass's clauses can close a cycle through them.
// - Outputs: one InvalidConstraint_Kd at each current-pass Contract that supplies a pass inside a decided growing set (DECISIONS R4-M115:
//   the 8.3.3 errors use existing codes), after admission point 3, where the arguments' normalization exists (a binding is admitted only
//   from there; F's G563C-5); else, where it supplies a pass inside an undecided growing set, one located Unsupported_Kd there, no
//   premise failed and no limit (8.3.3 cannot be decided on this graph: AGENTS' Unsupported row, F's G563-3 item 2; removed by PLAN
//   G563's pushdown-summary item). A decision whose pair loop passes PassPairLimit is Limited (the owner's O-638 b, SPEC 8.3.3 Limits): one
//   AnalysisLimit_Kd at the least of those suppliers by full name, no premise failed, no InvalidConstraint_Kd and no Unsupported_Kd. An
//   earlier supplier gets no record: its own cycles were decided in its pass (SPEC 23.1.2). Every use and
//   refiner reads the failed Contract through the failed-context read (AvailableContractPremise's InvalidDeclarationContext) and rests,
//   and ValidateConformances' publication carries it into the source states (R7-M46). The window: PrepareAssociatedBindings forms its
//   bindings before an expanding Contract fails, which only a program carrying that Contract's own record can show, so no acceptance
//   moves and the failed-context read rests every later read. Each premise that forms a pass of such a set failed in the view of the
//   Contract whose supply holds it (FailPremise), so the adapter's InvalidConstraint row relates the Contract's own clauses among them
//   (FailedPremiseClauses, F's Q2 (a)). A forming ancestor reference or Decomposition pair is no clause and is not related (PLAN G563's
//   open issue: a "reference" role). Nor is the clause of a reference under an `or` or a `not`: its forming premise is an operand, which
//   is no fact of the environment, and FailPremise fails a fact only (the same open issue).
// - Invariants: the pass graph (nodes; passes with their expanding flag, weight, λ and σ, forming premise and supplier) is call scratch
//   in pooled fields, built and emptied in one call (warm 0 B), never published: no IR form, no vocabulary entry. Linear in the supplied
//   elements, their Types' parts (each once per element: a premise's subject, required Type and reference Type, an ancestor's reference
//   Type) and the passes, and linear per argument in its parts; a qualifier nested in a qualifier's argument walks the inner parts once
//   per enclosing qualifier (quadratic in that nesting depth of one written Type, bounded by the source; F's G563C-11 N2). The strongly
//   connected sets by an iterative Tarjan walk with no depth bound. Not linear: the pair loop over a growing set, Σ in·out·|λ| (G563-7
//   C3, the hub row), bounded by PassPairLimit per decision (each pair and each Follows one unit), and one longest-path relaxation for
//   the sets holding an expanding and a shortening pass, at most Σ|S| rounds of the passes.
// - Prohibitions: no limit but PassPairLimit on the pair loop (the passes and sets themselves depend on the declarations alone); no
//   counter outside the decision (expansionWork is call scratch); no read of clause syntax (bound facts only); no
//   proof (pairs are IdentityClasses', rows Enumerate's); no second enumeration of the supply; no second growth or decidedness test; no
//   record for a net-0 lap (8.2.3's cycles are IdentityClasses'); no record at a Contract on no such set (a refiner or a user of an
//   erroneous Contract reads its failure and rests, SPEC 23.1.2).
public sealed partial class Binding
{
    // The pair loop's work limit (AnalysisBound.PassPairs; the owner's O-638 b, SPEC 8.3.3 Limits): each pass pair one decision enumerates
    // and each Follows it runs spends one unit; past it the decision is Limited (MarkGrowingSets, RecordGrowingSets). The smallest power
    // of two at least 4 times the largest decided decision measured (G563Hub32's 2,048), so the fan-out hub at n = 4 (6,912) stays
    // decided; the largest valid decision measured is 28 (the owner's O-640 (B), F's G563-21).
    internal const int PassPairLimit = 1 << 13;

    // The nodes: (K, null) is K's first parameter node, registered first; (C, X) an associated position of any Contract (AssociatedNode).
    private readonly Dictionary<(BindingSymbol Contract, BindingSymbol? Associated), int> expansionNodes = new();
    private readonly List<BoundContract> expansionEarlier = new(); // earlier-pass suppliers: supplier contractShapes.Count + i
    private readonly HashSet<BindingSymbol> expansionRead = new(ReferenceEqualityComparer.Instance); // every supplier, by its Contract's Symbol
    private readonly List<BoundType> expansionForms = new(); // the running Contract's parameters, formed in its view
    private readonly HashSet<BoundType> expansionParts = new(ReferenceEqualityComparer.Instance); // one argument's parts walked

    // One supplied element's Types' parts walked. Its one writer is AddQualifierPasses; it is emptied once after each supplied element,
    // by AddPremisePasses after a premise and AddContractPasses after an ancestor (and by CheckExpandingRecursion on every exit).
    private readonly HashSet<BoundType> expansionTypeParts = new(ReferenceEqualityComparer.Instance);

    private readonly List<(BoundType A, BoundType B)> expansionPairs = new(); // a supplier's T(G) Decomposition, copied before its passes
    private readonly List<int> expansionFrom = new(); // the running ground's From nodes

    // Lambda and Sigma are Self.λ and Self.σ (null for a parameter pass); Supplier is the index of the Contract whose supply or ground
    // adds the pass (expansionSupplier: contractShapes', then expansionEarlier's).
    private readonly List<(int From, int To, bool Expanding, int Weight, BoundType? Lambda, BoundType? Sigma, BoundConstraint? Premise, int Supplier)> expansionPasses = new();
    private readonly List<int> expansionFirst = new(); // each node's first pass (expansionPasses sorted by From), and the count last
    private readonly List<int> expansionOrder = new();
    private readonly List<int> expansionLow = new();
    private readonly List<int> expansionComponent = new(); // each node's strongly connected set, named by its root node
    private readonly List<int> expansionPotential = new(); // each node's longest path so far (the relaxation)

    // By root node, the set's bits: 1 an expanding pass inside, 2 a lengthening one, 4 a shortening one, 8 a positive cycle (the
    // relaxation), 16 a pair that does not follow (undecided).
    private readonly List<byte> expansionSets = new();
    private readonly List<byte> expansionRecords = new(); // by current-pass supplier: 2 a decided growing set, 1 an undecided one
    private readonly List<int> expansionOpen = new();
    private readonly List<(int Node, int At)> expansionStack = new();
    private int expansionNodeCount;
    private int expansionSupplier;
    private int expansionWork; // the pair loop's spent units (PassPairLimit)

    // The length of a projection path rooted at `self` (Self.σ.Y has |σ| + 1), else 0.
    private static int PathLength(BoundType type, BoundType self)
    {
        var length = 0;
        for (; type.Kind == BoundTypeKind.AssociatedProjection; type = type.Components[0])
        {
            length++;
        }

        return ReferenceEquals(type, self) ? length : 0;
    }

    // SPEC 8.3.3's Expanding recursion and Unbounded Types over the pass's Contracts (the contract above), once per BindConstraints, after
    // every Contract clause is bound, every Contract view expanded (ExpandContractPremises) and the associated bindings admitted (point 3).
    private void CheckExpandingRecursion()
    {
        try
        {
            for (var c = 0; c < this.contractShapes.Count; c++)
            {
                var symbol = this.contractShapes[c].Symbol;
                this.expansionRead.Add(symbol);
                if (symbol.Schema is { GenericSlots.Count: > 0 } schema)
                {
                    this.expansionNodes[(symbol, null)] = this.expansionNodeCount;
                    this.expansionNodeCount += schema.GenericSlots.Count;
                }
            }

            // Every supplier: the pass's Contracts, then each earlier pass's Contract a node names (AssociatedNode appends it, so the
            // bound grows while the loop runs).
            for (var s = 0; s < this.contractShapes.Count + this.expansionEarlier.Count; s++)
            {
                this.expansionSupplier = s;
                if (s < this.contractShapes.Count)
                {
                    this.AddContractPasses(this.contractShapes[s]);
                }

                this.AddIdentityPasses(this.Supplier(s));
            }

            if (this.expansionNodeCount == 0)
            {
                return;
            }

            this.MarkGrowingSets();
            this.RecordGrowingSets();
        }
        finally
        {
            // Call scratch, emptied on every exit, as RecursiveContracts' search is.
            this.expansionNodes.Clear();
            this.expansionEarlier.Clear();
            this.expansionRead.Clear();
            this.expansionForms.Clear();
            this.expansionParts.Clear();
            this.expansionTypeParts.Clear();
            this.expansionPairs.Clear();
            this.expansionFrom.Clear();
            this.expansionPasses.Clear();
            this.expansionFirst.Clear();
            this.expansionOrder.Clear();
            this.expansionLow.Clear();
            this.expansionComponent.Clear();
            this.expansionPotential.Clear();
            this.expansionSets.Clear();
            this.expansionRecords.Clear();
            this.expansionOpen.Clear();
            this.expansionStack.Clear();
            this.expansionNodeCount = 0;
            this.expansionWork = 0;
        }
    }

    private BoundContract Supplier(int supplier)
        => supplier < this.contractShapes.Count ? this.contractShapes[supplier] : this.expansionEarlier[supplier - this.contractShapes.Count];

    // A Contract's node at an associated declaration, registered at its first name; a Contract no supplier has read yet (an earlier
    // pass's: the pass's own are read from the start) becomes an earlier supplier. `contract` is a declaration's shape.
    private int AssociatedNode(BoundContract contract, BindingSymbol associated)
    {
        if (!this.expansionNodes.TryGetValue((contract.Symbol, associated), out var node))
        {
            this.expansionNodes.Add((contract.Symbol, associated), node = this.expansionNodeCount++);
            if (this.expansionRead.Add(contract.Symbol))
            {
                this.expansionEarlier.Add(contract);
            }
        }

        return node;
    }

    // The passes from a Contract's parameters (its own reference's components, SelfType's, in its view): each ancestor of its supply
    // (its reference, AddReferencePasses, formed by no premise), and each premise about Self or a projection of Self among a supplied
    // Constraint's operands (AddPremisePasses).
    private void AddContractPasses(BoundContract shape)
    {
        if (shape.Symbol.Schema is not { GenericSlots.Count: > 0 })
        {
            return;
        }

        var parameters = this.SelfType(shape.Symbol).Components;
        var scope = this.scopes[shape.Symbol.Declaration];
        var self = this.ContractSelfType(shape.Symbol);
        var from = this.expansionNodes[(shape.Symbol, null)];
        for (var i = 0; i < parameters.Count; i++)
        {
            this.expansionForms.Add(this.NormalizedForm(parameters[i], scope, out _));
        }

        foreach (var (ancestor, declaration, premise, _) in new ContractSupply(this, shape, self, scope))
        {
            if (premise is not null)
            {
                this.AddPremisePasses(premise, self, scope, from);
            }
            else if (ancestor >= 0)
            {
                this.AddReferencePasses(declaration.Symbol, scope, from, null);
                this.expansionTypeParts.Clear();
            }
        }

        this.expansionForms.Clear();
    }

    // A supplied premise, a Constraint SPEC 8.3.3 counts whole: "each reference ... in what `Self is K` supplies ... (an ancestor
    // conformance or a Constraint)" (F's G563C-6, G563C-8, G563C-9). A premise about Self or a projection of Self (its subject or its
    // required Type, OfSearchSelf) passes through every Contract reference in it: a Contract premise's reference (AddReferencePasses: its
    // arguments and the qualifiers in its Type, as `Mark<Self.(Tree).Child.(R).W.(HasY<Wrap<A>>).Y>`), and each projection's qualifier
    // in its subject and its required Type (AddQualifierPasses: `... is Self.(Tree).Child.(R).W.(HasY<Wrap<A>>).Y`). One naming no Self
    // is a reference input condition, not a supply (SPEC 6.1.4), and passes nothing. Every operand (Left, and Right
    // where present) is walked whatever the connective: `and`, `or` and `not` alike, since the Disjunction and Negation rows decide proof
    // results, not what is supplied.
    private void AddPremisePasses(BoundConstraint premise, BoundType self, BindingScope scope, int from)
    {
        var required = premise.RequiredType;
        if (premise.Subject is { } subject && (OfSearchSelf(subject, self) || (required is not null && OfSearchSelf(required, self))))
        {
            if (premise is { Kind: ConstraintKind.Contract, Contract: { } reference })
            {
                this.AddReferencePasses(reference, scope, from, premise);
            }

            this.AddQualifierPasses(subject, scope, from, premise);
            this.AddQualifierPasses(required, scope, from, premise);
            this.expansionTypeParts.Clear();
        }

        if (premise.Left is { } left)
        {
            this.AddPremisePasses(left, self, scope, from);
        }

        if (premise.Right is { } right)
        {
            this.AddPremisePasses(right, self, scope, from);
        }
    }

    // One Contract reference the supply holds, an ancestor conformance's or a Contract premise's, with the premise that forms it (none for
    // an ancestor: a base, not a clause; F's G563C-12): its own arguments, formed in the supplying Contract's view (each argument position
    // of the referenced Contract receives the parameters its argument contains; a Contract of no node here, another pass's, lies on no
    // cycle of this pass), and each projection's qualifier in its Type, whose components are those arguments (AddQualifierPasses:
    // `Mark<A.(R2).W.(HasY<A.(R2).V>).Y>`, an ancestor's or a premise's alike).
    private void AddReferencePasses(BindingSymbol reference, BindingScope scope, int from, BoundConstraint? premise)
    {
        // The reference's declaration symbol (a bound reference's Type's head, or the declaration's own symbol) keys its nodes. Only a
        // Contract of the pass with parameters has nodes; any other (a library's, one without parameters and maybe without the schema
        // ContractReferenceType's SelfType needs) receives no pass, so the test comes before the reference's Type is formed. Its
        // qualifiers are walked either way (a declaration's own symbol has only its parameters as arguments, so none).
        if (this.expansionNodes.TryGetValue((IsBoundContractReference(reference) ? reference.Type!.Symbol! : reference, null), out var to))
        {
            this.AddReferencePasses(this.ContractReferenceType(reference), to, scope, from, premise);
        }

        this.AddQualifierPasses(reference.Type, scope, from, premise);
    }

    // A reference's Type (ContractReferenceType's, or a projection's qualifier, the same representation: ProjectionContract) to the
    // Contract whose first node is `to`, its arguments normalized in the supplying Contract's view.
    private void AddReferencePasses(BoundType reference, int to, BindingScope scope, int from, BoundConstraint? premise)
    {
        var formed = this.NormalizedForm(reference, scope, out _);
        for (var j = 0; j < formed.Components.Count; j++)
        {
            this.AddArgumentPasses(formed.Components[j], formed.Components[j], from, to + j, premise);
            this.expansionParts.Clear();
        }
    }

    // A Type a supplied element holds (none where it holds none), each part once per element (expansionTypeParts: AddReferencePasses
    // empties expansionParts per argument): a projection names its Contract reference (SPEC 8.6.1; ProjectionContract's, its second
    // component), so a projection whose qualifier is a Contract with nodes is a reference the element holds, and passes as
    // AddReferencePasses' reference does.
    private void AddQualifierPasses(BoundType? part, BindingScope scope, int from, BoundConstraint? premise)
    {
        if (part is not { HasAbstractPart: true } || !this.expansionTypeParts.Add(part))
        {
            return;
        }

        if (part is { Kind: BoundTypeKind.AssociatedProjection, Components: [_, { Symbol: { } contract } reference] } &&
            this.expansionNodes.TryGetValue((contract, null), out var to))
        {
            this.AddReferencePasses(reference, to, scope, from, premise);
        }

        for (var i = 0; i < part.Components.Count; i++)
        {
            this.AddQualifierPasses(part.Components[i], scope, from, premise);
        }
    }

    // An argument's parts, each once (Types are shared), through every component (a projection's subject and its Contract's arguments
    // too: SPEC 8.3.3's "contains"): a part that is a parameter's form passes that parameter to `to`, flat where it is the argument itself.
    private void AddArgumentPasses(BoundType part, BoundType argument, int from, int to, BoundConstraint? premise)
    {
        if (!part.HasAbstractPart || !this.expansionParts.Add(part))
        {
            return;
        }

        for (var i = 0; i < this.expansionForms.Count; i++)
        {
            if (ReferenceEquals(part, this.expansionForms[i]))
            {
                var expanding = !ReferenceEquals(part, argument);
                this.expansionPasses.Add((from + i, to, expanding, expanding ? 1 : 0, null, null, premise, this.expansionSupplier));
            }
        }

        for (var i = 0; i < part.Components.Count; i++)
        {
            this.AddArgumentPasses(part.Components[i], argument, from, to, premise);
        }
    }

    // A supplier's identity passes: each of its ground identity facts (G: the direct ones among DeclaredIdentityFacts; a supplied
    // instance, the supply of `Self.Next is K` at Self.Next, repeats a fact along longer paths, and its pairs would not follow), then,
    // where G holds one, each Decomposition pair of its T(G) (IdentityClasses.Decomposition, copied first: a table read may reopen the
    // table), which forms no premise. A judged intrinsic Contract has no expansion: a refinement parent without members (SPEC 8.4.3;
    // IntrinsicContract.Judged) states no Constraint. Every other supplier has its scope.
    private void AddIdentityPasses(BoundContract shape)
    {
        if (IntrinsicContract.Of(shape.Symbol.Intrinsic).Judged)
        {
            return;
        }

        var scope = this.scopes[shape.Symbol.Declaration];
        if (scope.Constraints is not { DeclaredIdentityFacts.Count: > 0 } environment)
        {
            return;
        }

        var self = this.ContractSelfType(shape.Symbol);
        var grounded = false;
        for (var f = 0; f < environment.DeclaredIdentityFacts.Count; f++)
        {
            if (environment.DeclaredIdentityFacts[f] is var fact && environment.DirectFacts.Contains(fact))
            {
                grounded = true;
                this.AddGroundPasses(fact.Subject!, fact.RequiredType!, shape, self, scope, fact);
            }
        }

        if (!grounded)
        {
            return;
        }

        if (this.GroundsOf(scope, SerialOf(scope)) is not { Final: true } grounds)
        {
            throw new InvalidOperationException("A supplier's T(G) is not final at CheckExpandingRecursion (InternalInvariant; G563).");
        }

        this.expansionPairs.AddRange(grounds.Decomposition);
        for (var i = 0; i < this.expansionPairs.Count; i++)
        {
            this.AddGroundPasses(this.expansionPairs[i].A, this.expansionPairs[i].B, shape, self, scope, null);
        }

        this.expansionPairs.Clear();
    }

    // A ground `a is b`: a side that is a Self-rooted projection Self.λ.X passes to what the other side reaches; with both such sides the
    // ground passes both ways, with neither nothing.
    private void AddGroundPasses(BoundType a, BoundType b, BoundContract shape, BoundType self, BindingScope scope, BoundConstraint? premise)
    {
        if (PathLength(a, self) > 0)
        {
            this.AddPathPasses(a, b, shape, self, scope, premise);
        }

        if (PathLength(b, self) > 0)
        {
            this.AddPathPasses(b, a, shape, self, scope, premise);
        }
    }

    // `subject is type`, subject = Self.λ.X: from (C, X), each Contract C of Self.λ (the supplier where λ is empty).
    private void AddPathPasses(BoundType subject, BoundType type, BoundContract shape, BoundType self, BindingScope scope, BoundConstraint? premise)
    {
        if (subject.Components[0] is { Kind: BoundTypeKind.AssociatedProjection } lambda)
        {
            var start = this.premiseRows.Count;
            this.FirstRows(lambda, scope, this.premiseRows);
            for (var r = start; r < this.premiseRows.Count; r++)
            {
                if (this.premiseRows[r].Symbol is { IsContract: true, Declaration.BoundSymbol.Contract: { } contract })
                {
                    this.expansionFrom.Add(this.AssociatedNode(contract, subject.Symbol!));
                }
            }

            this.premiseRows.RemoveRange(start, this.premiseRows.Count - start);
        }
        else
        {
            this.expansionFrom.Add(this.AssociatedNode(shape, subject.Symbol!));
        }

        this.AddReachedPasses(type, type, subject, self, scope, premise);
        this.expansionFrom.Clear();
    }

    // Each Self-rooted Self.σ.Y the expansion step reaches in `type` (IdentityClasses.ExpansionCount and ExpansionPart: a constructor's
    // components and a projection's Contract arguments, never a subject) passes from each From node to (C'', Y), each Contract C'' of
    // Self.σ in the view: weight |σ| − |λ|, expanding unless it is `type` itself.
    private void AddReachedPasses(BoundType part, BoundType type, BoundType subject, BoundType self, BindingScope scope, BoundConstraint? premise)
    {
        if (!part.HasAbstractPart)
        {
            return;
        }

        if (PathLength(part, self) is > 0 and var length)
        {
            var start = this.premiseRows.Count;
            this.FirstRows(part.Components[0], scope, this.premiseRows);
            for (var r = start; r < this.premiseRows.Count; r++)
            {
                if (this.premiseRows[r].Symbol is { IsContract: true, Declaration.BoundSymbol.Contract: { } contract })
                {
                    var to = this.AssociatedNode(contract, part.Symbol!);
                    for (var i = 0; i < this.expansionFrom.Count; i++)
                    {
                        this.expansionPasses.Add((this.expansionFrom[i], to, !ReferenceEquals(part, type), length - PathLength(subject, self), subject.Components[0], part.Components[0], premise, this.expansionSupplier));
                    }
                }
            }

            this.premiseRows.RemoveRange(start, this.premiseRows.Count - start);
        }

        for (var i = 0; i < IdentityClasses.ExpansionCount(part); i++)
        {
            this.AddReachedPasses(IdentityClasses.ExpansionPart(part, i), type, subject, self, scope, premise);
        }
    }

    // The strongly connected sets of the passes, each named by its root node, and each set's bits (expansionSets): its inside passes'
    // kinds (a pass inside a set lies on a cycle), the relaxation's positive cycle, and whether a growing set is decided.
    private void MarkGrowingSets()
    {
        var nodes = this.expansionNodeCount;
        this.expansionPasses.Sort(static (x, y) => x.From.CompareTo(y.From));
        for (int n = 0, at = 0; n <= nodes; n++)
        {
            while (at < this.expansionPasses.Count && this.expansionPasses[at].From < n)
            {
                at++;
            }

            this.expansionFirst.Add(at);
            this.expansionOrder.Add(-1);
            this.expansionLow.Add(0);
            this.expansionComponent.Add(-1);
            this.expansionPotential.Add(0);
            this.expansionSets.Add(0);
        }

        var visits = 0;
        for (var start = 0; start < nodes; start++)
        {
            if (this.expansionOrder[start] < 0)
            {
                this.WalkPasses(start, ref visits);
            }
        }

        foreach (var (from, to, expanding, weight, _, _, _, _) in this.expansionPasses)
        {
            var root = this.expansionComponent[from];
            if (root == this.expansionComponent[to])
            {
                this.expansionSets[root] |= (byte)((expanding ? 1 : 0) | (weight > 0 ? 2 : 0) | (weight < 0 ? 4 : 0));
            }
        }

        this.RelaxSets();

        // The one pair loop: a growing set is undecided where a pass inside it into a node meets a pass out of that node it does not
        // follow (a parameter pass, Sigma null, always follows). Each pair it enumerates and each Follows it runs (a row scan in
        // PremiseRefines) spend one unit of PassPairLimit; past it the loop stops and the decision is Limited (RecordGrowingSets).
        for (var i = 0; i < this.expansionPasses.Count; i++)
        {
            var (from, to, _, _, _, sigma, _, _) = this.expansionPasses[i];
            var root = this.expansionComponent[from];
            if (sigma is null || root != this.expansionComponent[to] || !this.Grows(root))
            {
                continue;
            }

            for (var j = this.expansionFirst[to]; (this.expansionSets[root] & 16) == 0 && j < this.expansionFirst[to + 1]; j++)
            {
                var inside = this.expansionComponent[this.expansionPasses[j].To] == root;
                this.expansionWork += inside ? 2 : 1;
                if (this.expansionWork > PassPairLimit)
                {
                    return;
                }

                if (inside && !this.Follows(i, j))
                {
                    this.expansionSets[root] |= 16;
                }
            }
        }
    }

    // One longest-path relaxation (Bellman-Ford) over the passes inside the sets holding an expanding and a shortening pass: a set with a
    // positive cycle still relaxes in the last of Σ|S| rounds (at least its size); one without stops by round |S| − 1.
    private void RelaxSets()
    {
        var rounds = 0;
        for (var n = 0; n < this.expansionNodeCount; n++)
        {
            rounds += (this.expansionSets[this.expansionComponent[n]] & 5) == 5 ? 1 : 0;
        }

        var relaxed = true;
        for (var round = 1; relaxed && round <= rounds; round++)
        {
            relaxed = false;
            foreach (var (from, to, _, weight, _, _, _, _) in this.expansionPasses)
            {
                var root = this.expansionComponent[from];
                if (root == this.expansionComponent[to] && (this.expansionSets[root] & 5) == 5 && this.expansionPotential[from] + weight > this.expansionPotential[to])
                {
                    this.expansionPotential[to] = this.expansionPotential[from] + weight;
                    this.expansionSets[root] |= (byte)(round == rounds ? 8 : 0);
                    relaxed = true;
                }
            }
        }
    }

    // SPEC 8.3.3: a set grows when it holds an expanding pass and a positive cycle: a lengthening pass where it holds no shortening one,
    // else the relaxation's mark.
    private bool Grows(int root)
    {
        var set = this.expansionSets[root];
        return (set & 1) != 0 && ((set & 4) != 0 ? (set & 8) != 0 : (set & 2) != 0);
    }

    // Whether a walk may take pass q after pass p (p's To is q's From): q's λ is empty, or p's σ ends in q's λ by declaration and Self.α,
    // the rest of p's σ, refines q's supplier in p's supplier's view (PremiseRefines: SPEC 8.3.2's refinement row).
    private bool Follows(int p, int q)
    {
        var (sigma, supplier) = (this.expansionPasses[p].Sigma!, this.expansionPasses[p].Supplier);
        var lambda = this.expansionPasses[q].Lambda!;
        if (lambda.Kind != BoundTypeKind.AssociatedProjection)
        {
            return true;
        }

        for (; lambda.Kind == BoundTypeKind.AssociatedProjection; lambda = lambda.Components[0], sigma = sigma.Components[0])
        {
            if (sigma.Kind != BoundTypeKind.AssociatedProjection || !ReferenceEquals(sigma.Symbol, lambda.Symbol))
            {
                return false;
            }
        }

        return this.PremiseRefines(sigma, this.Supplier(this.expansionPasses[q].Supplier).Symbol, this.scopes[this.Supplier(supplier).Symbol.Declaration]);
    }

    // An iterative Tarjan walk from `start` (as IdentityClasses.MarkCycles): a node's sets close when its low link is its own order.
    private void WalkPasses(int start, ref int visits)
    {
        this.EnterPassNode(start, ref visits);
        while (this.expansionStack.Count != 0)
        {
            var (node, at) = this.expansionStack[^1];
            if (at < this.expansionFirst[node + 1])
            {
                this.expansionStack[^1] = (node, at + 1);
                var target = this.expansionPasses[at].To;
                if (this.expansionOrder[target] < 0)
                {
                    this.EnterPassNode(target, ref visits);
                }
                else if (this.expansionComponent[target] < 0)
                {
                    this.expansionLow[node] = Math.Min(this.expansionLow[node], this.expansionOrder[target]);
                }

                continue;
            }

            this.expansionStack.RemoveAt(this.expansionStack.Count - 1);

            // A root closes its set: each member is popped off the open stack (the iterator clause pops the member just named) until the
            // root itself, which the open stack holds lowest of the set, is popped last.
            for (var member = -1; this.expansionLow[node] == this.expansionOrder[node] && member != node; this.expansionOpen.RemoveAt(this.expansionOpen.Count - 1))
            {
                member = this.expansionOpen[^1];
                this.expansionComponent[member] = node;
            }

            if (this.expansionStack.Count != 0)
            {
                var up = this.expansionStack[^1].Node;
                this.expansionLow[up] = Math.Min(this.expansionLow[up], this.expansionLow[node]);
            }
        }
    }

    private void EnterPassNode(int node, ref int visits)
    {
        this.expansionOrder[node] = this.expansionLow[node] = visits++;
        this.expansionOpen.Add(node);
        this.expansionStack.Add((node, this.expansionFirst[node]));
    }

    // Over the passes inside growing sets, by current-pass supplier (an earlier supplier's own cycles were decided in its pass, SPEC
    // 23.1.2): a decided set's forming premises fail in the supplier's view, and each supplier of one has its record, once; a supplier
    // of undecided sets only has one located Unsupported_Kd. A Limited decision (PassPairLimit spent) fails no premise and has one
    // AnalysisLimit_Kd, at the least of those suppliers by full name, so the record does not depend on the order of checks (SPEC 8.3.3
    // Limits and Finality).
    private void RecordGrowingSets()
    {
        for (var c = 0; c < this.contractShapes.Count; c++)
        {
            this.expansionRecords.Add(0);
        }

        var limited = this.expansionWork > PassPairLimit;
        foreach (var (from, to, _, _, _, _, premise, supplier) in this.expansionPasses)
        {
            var root = this.expansionComponent[from];
            if (supplier >= this.contractShapes.Count || root != this.expansionComponent[to] || !this.Grows(root))
            {
                continue;
            }

            var decided = (this.expansionSets[root] & 16) == 0;
            var owner = this.contractShapes[supplier].Symbol.Declaration;
            this.expansionRecords[supplier] = Math.Max(this.expansionRecords[supplier], decided ? (byte)2 : (byte)1);
            if (!limited && decided && premise is not null && this.scopes[owner].Constraints is { } environment)
            {
                this.FailPremise(environment, premise, owner);
            }
        }

        Koto? least = null;
        for (var c = 0; c < this.contractShapes.Count; c++)
        {
            var declaration = this.contractShapes[c].Symbol.Declaration;
            if (this.expansionRecords[c] == 0)
            {
                continue;
            }
            else if (!limited)
            {
                this.Record(declaration, this.expansionRecords[c] == 2 ? BindingFailure.InvalidConstraint : BindingFailure.Unsupported, []);
            }
            else if (least is null || PrecedesByFullName(declaration, least))
            {
                least = declaration;
            }
        }

        if (least is not null)
        {
            this.Record(least, BindingFailure.AnalysisLimit, [new(ProblemFactKind.Reason, this.FactSite(least), (long)AnalysisBound.PassPairs)]);
        }
    }
}
