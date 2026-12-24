// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// The stated clauses of a signature (SPEC 15.3.3, 15.6.1, 15.6.4 step 3; PLAN G2869): the relations that a named function's or an accessor's
// contract gives its body and asks of each use, complete: its written clauses, its domains (StateDomains) and, once the pass has published its
// conformances' columns, the conditions of those that its Types and written projections use (StateConditions; PLAN G2242).
// - Responsibility: DeclQueryKind.Clauses, one fact per signature, formed in StateInOrder's steps. Each read of a use demands it (StatedClauses,
//   OwedClauses) wherever the use's body binds, and so does the body of a local that a declaration demands early, of the signatures around it
//   (StateAround); what nothing demanded is stated in declaration order (StateContainerClauses, BindLaterHeaders).
// - Inputs: the signature's Constraints and header, and the signatures around it, demanded first.
// - Outputs: OriginDeclaration.Relations, complete where the query is Done; what is Done before the publication takes its conditions there
//   (PublishEvidence), and a use before it owes each path's (EvidenceUse.Every).
// - Invariants: no reader has a clause list that is not complete. Where the signature is still being formed (a Constraint not bound yet, its
//   header Running or waiting for an associated Type that is not inferred, or, in a body, an input or its result without a Type), its solve
//   reads none, and what the use owes, asked after the solve, is its located limit (OwedClauses). A retention assumes none there, and a
//   conformance, which is no use, is Unknown there without a limit (CompareCallableContracts). The limit is any call or conversion of the
//   signature in the initializer of a local that one of its own clauses names, or of a local that this initializer needs in turn, unless
//   the local's written Type alone states its Origins (WrittenLocal): what the use gives the local, if anything, is known only once that
//   initializer is bound, and the list, which the use owes whatever it gives, is complete only after the local. Naming the signature owes
//   nothing. A signature states its own clauses once per pass; an override and a specialization then take their original's in place of them
//   (CompleteImplementationOrigins).
// - Must not: judge a relation; record but that limit; be asked by the signature's own formation.
public sealed partial class Binding
{
    private static bool IsNamedSignature(Koto node) => node is FunctionKoto { IsAnonymous: false } or PropertyAccessorKoto;

    // The declaration whose relations a use of `signature` reads, complete; null where it has none or they are still being formed. A Type's, an
    // enum's and a Closure's are complete with their own binding (BindTypeOriginContracts, BindClosureHeader).
    private OriginDeclaration? StatedClauses(Koto signature)
        => this.StateClauses(signature) ? this.originDeclarations.GetValueOrDefault(signature) : null;

    // SPEC 15.6.1, 23.1.1: the same for what `use`, a call or a comparison, owes: clauses still being formed are its located limit.
    private OriginDeclaration? OwedClauses(Koto signature, Koto use)
    {
        if (this.StateClauses(signature))
        {
            return this.originDeclarations.GetValueOrDefault(signature);
        }

        this.Record(use, BindingFailure.Unsupported, []);
        return null;
    }

    // Whether the clauses of `signature` are stated already, asked by the publication (PublishEvidence), where no signature's query runs; it
    // states none.
    private bool Stated(Koto signature) => HirTables.Symbol(signature) is { } symbol && !this.QueryNotStarted(symbol, DeclQueryKind.Clauses);

    // Whether the clauses of `signature` are complete, stated now where they can be.
    private bool StateClauses(Koto signature)
    {
        if (!IsNamedSignature(signature) || signature.SyntaxOwner is { Frozen: true } || HirTables.Symbol(signature) is not { } symbol)
        {
            return true;
        }

        if (this.BeginQuery(symbol, DeclQueryKind.Clauses) is var state and not DeclState.NotStarted)
        {
            return state == DeclState.Done;
        }

        // The signature's own, never the demander's: its consultation, its body and its clause's state.
        var (consultation, body) = (this.SuspendConsultation(), this.EnterBody(default));
        var (clause, later) = (this.bindingConstraintTypes, this.bindingLaterClauses);
        (this.bindingConstraintTypes, this.bindingLaterClauses) = (false, false);
        var stated = false;
        try
        {
            stated = this.StateInOrder(signature, symbol);
        }
        finally
        {
            (this.formingBody, this.bindingConstraintTypes, this.bindingLaterClauses) = (body, clause, later);
            this.ResumeConsultation(consultation);
        }

        if (stated)
        {
            this.CompleteQuery(symbol, DeclQueryKind.Clauses);
        }
        else
        {
            this.AbandonQuery(symbol, DeclQueryKind.Clauses);
        }

        return stated;
    }

    // The steps of a signature's clauses, each reading those before it: the signatures around it, its own premises, its header with its written
    // clauses, its domains, its conformances' conditions. False at the first whose input is still being formed, in a body an input or a result
    // without a Type included, whose domain would be missing (HeaderTyped). The answer for the signatures around is not read: where a clause of
    // theirs is not bound yet, what binds early in its body assumes less, never more, and the Types published by it are published again with the rank.
    private bool StateInOrder(Koto signature, BindingSymbol symbol)
    {
        this.StateAround(signature);
        if (signature is FunctionKoto function && !this.SupplyOwnPremises(function))
        {
            return false;
        }

        var header = signature is PropertyAccessorKoto accessor ? Accessor(accessor).Property.Symbol : symbol;
        this.BindHeader(header);
        if (this.QueryNotStarted(header, DeclQueryKind.Signature) ||
            (this.HeaderRunningOrFailed(header) && this.QueryRecord(header, DeclQueryKind.Signature) is null))
        {
            return false;
        }

        // Only a body gives a header a Type later (HeaderTyped's Temporary case). A Container's header without one has failed at that
        // annotation, whose record its uses read (SPEC 23.1.2): its list is what the rest of the header states.
        if (signature is FunctionKoto typed && !this.HeaderTyped(typed, symbol) && BodyFunction(typed))
        {
            return false;
        }

        this.StateDomains(signature);
        this.StateConditions(signature);
        return true;
    }

    // States the clauses of the signatures around `node`, the outermost first, so what binds there early assumes all of them.
    private void StateAround(Koto node)
    {
        var around = node.Parent;
        while (around is not null && !IsNamedSignature(around))
        {
            around = around.Parent;
        }

        if (around is not null)
        {
            _ = this.StateClauses(around);
        }
    }

    // The Container ranks' signatures, in declaration order.
    private void StateContainerClauses()
    {
        for (var i = 0; i < this.nodes.Count; i++)
        {
            if (IsNamedSignature(this.nodes[i]) && InRanks(HirTables.Symbol(this.nodes[i]), DeclarationRank, InferredRank))
            {
                _ = this.StateClauses(this.nodes[i]);
            }
        }
    }

    // SPEC 8.3.2, 8.3.3 (PLAN G2437): expands a body's function's own Contract premises, once its Constraints are bound and before any use
    // supplies one, supplies what its header held (SupplyHeld), then publishes the Types that they name (PublishStatedTypes, PLAN G2863) by
    // the premises supplied so far, for the uses before its rank publishes them all. False while a Constraint is not bound yet.
    private bool SupplyOwnPremises(FunctionKoto function)
    {
        var scope = this.scopes[function];
        if (!this.AwaitsSupply(scope))
        {
            return true;
        }

        for (var i = 0; i < function.TypeConstraints.Count; i++)
        {
            var clause = (IsKoto)function.TypeConstraints[i];
            if (!IsRecovery(clause, out _) && HirTables.Constraint(clause) is null && this.RecordedFailure(clause) == BindingFailure.None)
            {
                return false;
            }
        }

        (this.bindingConstraintTypes, this.bindingLaterClauses) = (true, true); // The expansion is a clause's step (SupplyUse, ClausesOpen).
        this.ExpandScopeContractPremises(scope);
        (this.bindingConstraintTypes, this.bindingLaterClauses) = (false, false);
        (scope.Constraints ??= new()).MarkSupplied();
        this.SupplyHeld(scope);
        this.PublishStatedTypes(scope);
        return true;
    }
}
