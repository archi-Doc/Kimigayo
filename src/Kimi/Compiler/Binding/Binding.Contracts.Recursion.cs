// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// Binding.Contracts' recursive Contracts (SPEC 8.3.3; PLAN G2978, DECISIONS R7-M583): a Contract whose supply requires a conformance to
// itself again, an error at its declaration, beside BuildContract's cycle of parents.
// - Responsibility: CheckRecursiveContracts, one decision over the pass's Contract declarations. An edge K -> D says that `T is K`
//   supplies a conformance of some Type to D's declaration (SPEC 8.3.2): D is an ancestor of K, or a Constraint that a clause of K
//   supplies names D. K is recursive when it lies on a cycle of edges.
// - Inputs: the pass's Contract shapes (contractShapes), each one's Ancestors and own clauses' bound Constraints: the supplied part
//   (RolePart; a closed condition is an obligation of the declaration, SPEC 6.1.4) split at `and` (AddConjuncts), so what stays under
//   `or` or `not` is no edge, and `not not C` is bound as C (SPEC 8.3.1). The subject and every Type argument are not read. A Constraint
//   of a function requirement or of a declaration around the Contract is none of its clauses. A Contract of an earlier pass names none of
//   this one, so it is no node.
// - Outputs: one CyclicBinding_Kd at each recursive Contract, related to the Constraints that form its cycle: its own first, then the
//   others of its set, at most as many as a record shows; the Contracts in the order in which their premises are formed, each behind those
//   that it names (closedContracts, read by ExpandContractPremises); and each Constraint that forms a cycle, refused (recursiveClauses): it supplies
//   nothing, and what misses it rests on its Contract's record (FailedClauseRead). Every other use rests on the failed declaration
//   (AvailableContractPremise), as on a Contract with a failed parent, unless another error of its premises keeps the declaration's
//   context (KeepsPremiseErrorContext).
// - Invariants: asked once per BindConstraints, after every Contract clause is bound and before a declaration's premises are supplied
//   (ExpandContractPremises). Every cycle of edges holds a refused Constraint, so a supply read through FailedClauseRead (Supplied, a
//   scope's supply, a clause list) is finite, whether its Contract's context is kept or not.
//   The declarations alone decide: no limit, no proof and no normalized Type. Linear in the ancestors and the Constraints; the walk is
//   iterative, with no depth. A refused parent is no ancestor, so a cycle of edges holds a Constraint. Call scratch in pooled fields,
//   emptied on every exit (warm 0 B).
// - Prohibitions: no read of clause syntax; no record at a Contract on no cycle (a refiner or a user rests, SPEC 23.1.2); no second
//   enumeration of what a clause supplies.
public sealed partial class Binding
{
    private readonly Dictionary<BindingSymbol, int> recursionNodes = new(ReferenceEqualityComparer.Instance); // a Contract declaration's index in contractShapes

    // The edges in the order of From; Clause is the Constraint's, null for an ancestor's.
    private readonly List<(int From, int To, IsKoto? Clause)> recursionEdges = new();
    private readonly List<int> recursionFirst = new(); // each node's first edge, and the count last
    private readonly List<int> recursionOrder = new();
    private readonly List<int> recursionLow = new();
    private readonly List<int> recursionSet = new(); // each node's strongly connected set, named by its root node
    private readonly List<int> recursionOpen = new();
    private readonly List<(int Node, int At)> recursionStack = new();

    // The Constraints inside each set, a ring in the order of recursionEdges: by root node its last edge, and by edge the next one.
    private readonly List<int> recursionLast = new();
    private readonly List<int> recursionNext = new();
    private readonly List<ProblemFact> recursionFacts = new(); // the running record's related Constraints

    // The pass's clauses that form a cycle, by source, each with what a reader of it rests on (its Contract's record). Written by
    // FailRecursive, read by FailedClauseRead alone, emptied with the pass's environments (ResetPass).
    private readonly Dictionary<SourceRef, PremiseFailure> recursiveClauses = new();

    // The pass's Contract declarations as the walk closes them, so each behind those that its premises name; none until CheckRecursiveContracts asked.
    private readonly List<Koto> closedContracts = new();

    // The steps of the walks over the Contracts in this compilation, one for each edge and each Contract (TypeDagScalingTest's measure).
    internal long RecursionWork { get; private set; }

    private void CheckRecursiveContracts()
    {
        try
        {
            for (var node = 0; node < this.contractShapes.Count; node++)
            {
                this.recursionNodes.Add(this.contractShapes[node].Symbol, node);
            }

            for (var node = 0; node < this.contractShapes.Count; node++)
            {
                this.recursionFirst.Add(this.recursionEdges.Count);
                this.recursionOrder.Add(-1);
                this.recursionLow.Add(0);
                this.recursionSet.Add(-1);
                this.recursionLast.Add(-1);
                this.AddRecursionEdges(node);
            }

            this.recursionFirst.Add(this.recursionEdges.Count);
            var visits = 0;
            for (var node = 0; node < this.contractShapes.Count; node++)
            {
                if (this.recursionOrder[node] < 0)
                {
                    this.WalkContracts(node, ref visits);
                }
            }

            this.RecordRecursiveContracts();
        }
        finally
        {
            this.recursionNodes.Clear();
            this.recursionEdges.Clear();
            this.recursionFirst.Clear();
            this.recursionOrder.Clear();
            this.recursionLow.Clear();
            this.recursionSet.Clear();
            this.recursionOpen.Clear();
            this.recursionStack.Clear();
            this.recursionLast.Clear();
            this.recursionNext.Clear();
            this.recursionFacts.Clear();
        }
    }

    // What `Self is K` supplies in one step: each ancestor, and each Constraint of K's own clauses (an ancestor's are its own edges).
    private void AddRecursionEdges(int node)
    {
        var shape = this.contractShapes[node];
        for (var i = 0; i < shape.Ancestors.Count; i++)
        {
            this.AddRecursionEdge(node, shape.Ancestors[i], null);
        }

        for (var i = 0; i < shape.ClauseStorage.Count; i++)
        {
            var clause = shape.ClauseStorage[i];
            if (HirTables.Constraint(clause) is not { } constraint || this.RolePart(clause, constraint, RoleColumn.Supplied) is not { } supplied)
            {
                continue;
            }

            var first = this.conjuncts.Count;
            AddConjuncts(this.conjuncts, supplied);
            for (var c = first; c < this.conjuncts.Count; c++)
            {
                if (this.conjuncts[c] is { Kind: ConstraintKind.Contract, Contract: { } reference })
                {
                    this.AddRecursionEdge(node, reference, clause);
                }
            }

            this.conjuncts.RemoveRange(first, this.conjuncts.Count - first);
        }
    }

    private void AddRecursionEdge(int node, BindingSymbol reference, IsKoto? clause)
    {
        if (HirTables.Symbol(reference.Declaration) is { } declaration && this.recursionNodes.TryGetValue(declaration, out var to))
        {
            this.recursionEdges.Add((node, to, clause));
        }
    }

    // An iterative Tarjan walk from `start` (as IdentityClasses.MarkCycles): a node's set closes when its low link is its own order.
    private void WalkContracts(int start, ref int visits)
    {
        this.EnterContract(start, ref visits);
        while (this.recursionStack.Count != 0)
        {
            this.RecursionWork++;
            var (node, at) = this.recursionStack[^1];
            if (at < this.recursionFirst[node + 1])
            {
                this.recursionStack[^1] = (node, at + 1);
                var target = this.recursionEdges[at].To;
                if (this.recursionOrder[target] < 0)
                {
                    this.EnterContract(target, ref visits);
                }
                else if (this.recursionSet[target] < 0)
                {
                    this.recursionLow[node] = Math.Min(this.recursionLow[node], this.recursionOrder[target]);
                }

                continue;
            }

            this.recursionStack.RemoveAt(this.recursionStack.Count - 1);

            // A root closes its set: each member is popped off the open stack (the iterator clause pops the member just named) until the
            // root itself, which the open stack holds lowest of the set, is popped last.
            for (var member = -1; this.recursionLow[node] == this.recursionOrder[node] && member != node; this.recursionOpen.RemoveAt(this.recursionOpen.Count - 1))
            {
                member = this.recursionOpen[^1];
                this.recursionSet[member] = node;
                this.closedContracts.Add(this.contractShapes[member].Symbol.Declaration);
            }

            if (this.recursionStack.Count != 0)
            {
                var up = this.recursionStack[^1].Node;
                this.recursionLow[up] = Math.Min(this.recursionLow[up], this.recursionLow[node]);
            }
        }
    }

    private void EnterContract(int node, ref int visits)
    {
        this.recursionOrder[node] = this.recursionLow[node] = visits++;
        this.recursionOpen.Add(node);
        this.recursionStack.Add((node, this.recursionFirst[node]));
    }

    // One record at each Contract with an edge inside its set. Two Contracts of one set are two failures (SPEC 23.1.2), and so is a cycle
    // of parents at the same declaration (BuildContract's record), which takes another key (RecordNumbered).
    private void RecordRecursiveContracts()
    {
        for (var at = 0; at < this.recursionEdges.Count; at++)
        {
            var (from, to, clause) = this.recursionEdges[at];
            var root = this.recursionSet[from];
            this.recursionNext.Add(at);
            if (clause is null || root != this.recursionSet[to])
            {
                continue;
            }

            if (this.recursionLast[root] is >= 0 and var last)
            {
                if (ReferenceEquals(this.recursionEdges[last].Clause, clause))
                {
                    continue; // one clause names two Contracts of the set (`T is A and B`): one Constraint
                }

                (this.recursionNext[at], this.recursionNext[last]) = (this.recursionNext[last], at);
            }

            this.recursionLast[root] = at;
            this.FailRecursive(this.contractShapes[from].Symbol.Declaration, clause);
        }

        for (var node = 0; node < this.contractShapes.Count; node++)
        {
            var (recursive, own) = (false, -1);
            for (var at = this.recursionFirst[node]; own < 0 && at < this.recursionFirst[node + 1]; at++)
            {
                if (this.recursionSet[this.recursionEdges[at].To] == this.recursionSet[node])
                {
                    recursive = true;
                    own = this.recursionEdges[at].Clause is null ? -1 : at;
                }
            }

            if (!recursive)
            {
                continue;
            }

            var first = own >= 0 ? own : this.recursionNext[this.recursionLast[this.recursionSet[node]]];
            var next = first;
            do
            {
                this.recursionFacts.Add(new(ProblemFactKind.Related, this.FactSite(this.recursionEdges[next].Clause!), 0));
                next = this.recursionNext[next];
            }
            while (next != first && this.recursionFacts.Count < DiagnosticLimits.Related);

            this.RecordNumbered(this.contractShapes[node].Symbol.Declaration, BindingRequirement.Cycle, CollectionsMarshal.AsSpan(this.recursionFacts));
            this.recursionFacts.Clear();
        }
    }

    // Refuses a clause of `contract` that forms a cycle, and counts it in the Failed state's census. No premise of the Contract's
    // environment fails (FailPremise): that would keep the refused Contract's context for each of its uses. A Contract that states no
    // premise (`Q is D<Option<U>>`, a closed subject) has no environment yet, and its cause is kept there.
    private void FailRecursive(Koto contract, IsKoto clause)
    {
        this.recursiveClauses.Add(this.FactSite(clause), (this.scopes[contract].Constraints ??= new()).Cause(contract));
        this.premiseFailures++;
    }

    // The adapter's row of a recursive Contract's record (ReportProblem): the Constraints of its facts, and what the code's message does
    // not say of a Contract.
    private void ReportRecursiveContract(Koto contract, DiagnosticCollection? store, int index, in BindingProblem problem)
    {
        var facts = this.report.Facts(index);
        var related = new (string Role, Koto At, string? Label)[facts.Length];
        for (var i = 0; i < facts.Length; i++)
        {
            related[i] = ("premise", this.compilation.SyntaxOf(facts[i].Site), "a Constraint that forms the cycle");
        }

        contract.ReportIn(
            store,
            problem.Requirement,
            problem.Code,
            note: "the Contract is recursive: a conformance to it requires another conformance to it, so no concrete Type can be proven to conform",
            related: related,
            condition: problem.Condition);
    }
}
