// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// BaseLayers (DECISIONS Q49 (c)): a struct's base chain by declaration. SPEC 6.2.2: a struct names at most one direct base, which the names of
// its clause's path alone select.
// - Responsibility: a base found, the declaration that its clause names (DirectBase, DeclQueryKind.DirectBase); a base formed, its clause's
//   Type on demand (BaseType); the one walk of the found declarations (BaseWalk, BaseChain).
// - Found: the clause's path evaluated in the struct's scope at its position (InBaseHead): the first name without any base layer or access that
//   a derivation gives (Accessible's `underived`), each later one a direct member whatever its access (AddTypeCandidates), no projection and no
//   inherited member (ResolveMember). It reads no base, alias Type, argument or length, so its query is never asked while it runs.
// - Formed: by BindType, which judges the rest: the access of the later names (AddTypeCandidates), the arguments and the Constraints. What fails there
//   never changes which declaration the base is.
// - A clause's own names, its arguments' too, resolve without its struct's layers (SPEC 9.5): asked at a site in a clause that is being
//   bound, that struct's chain ends there. Another declaration's names, bound meanwhile, read them.
// - Ends: a chain is a function of the declarations, so it is periodic and BaseWalk ends it; a clause that names no struct ends it.
// - clausesBindable and ClausesOpen, with bindingLaterClauses, and their readers stay (RetainLayerOutlives' deferredLayers,
//   PairSlotCondition's assertion, PairSlotCases' Unsettled, the early object forms, the InheritedConformances accessors and
//   AlsoAssociated's early read; DECISIONS R7-M348, R7-M640, PLAN G2437).
// - Prohibited: a guard, depth bound or visited set in a reader; a judgment of a base here (ValidateBaseDeclaration owns them).
public sealed partial class Binding
{
    private readonly List<(BoundType Type, BindingSymbol Evidence, BindingScope Scope, Koto Use)> heldSupplies = new(); // SupplyUse, SupplyHeld.
    private bool clausesBindable;
    private bool bindingLaterClauses; // BindBodyFunctionConstraints or SupplyOwnPremises runs, outside what they demand (StateClauses, BindVariable).

    // Whether a scope's clauses are still being bound, so that a premise bound later may still reach an admitted set, a layer or an object
    // form: before clausesBindable, or while a body's functions' bind after it (PLAN G2437), but for what a body forms (a
    // literal's environment behind a local that a length in such a clause reads, SPEC 9.6).
    private bool ClausesOpen => !this.clausesBindable || (this.bindingLaterClauses && !this.formingBody.IsBody);

    private int baseSteps;

    /// <summary>Gets the steps the walks over BaseLayers took in the latest pass, read by the scaling tests.</summary>
    internal int BaseLayerWork => this.baseSteps;

    // A base found (SPEC 6.2.2): the struct that the clause's names alone select; null where they select none.
    private BindingSymbol? DirectBase(StructKoto structure)
    {
        if (structure.BaseClause is not { } clause || (this.resolvingTypes.Contains(clause) && this.RunsIn(clause)))
        {
            return null;
        }

        var symbol = HirTables.Symbol(structure)!;
        var shape = symbol.Adt ??= new();
        var state = this.BeginQuery(symbol, DeclQueryKind.DirectBase);
        Debug.Assert(state != DeclState.Running, "A base clause's path asks no base.");
        if (state == DeclState.NotStarted)
        {
            var frame = this.BeginSite(clause);
            shape.DirectBase = this.ProbePath(clause, this.scopes[structure], UseRow(clause), 0).Symbol is { Declaration: StructKoto } found ? found : null;
            this.EndSite(frame);
            this.CompleteQuery(symbol, DeclQueryKind.DirectBase);
        }

        return shape.DirectBase;
    }

    // Whether the running site lies in a base clause: what is asked now is asked by the clause's own names (SPEC 9.5).
    private bool RunsIn(Koto clause) => this.runningSite.Node is { } site && IsWithin(site, clause);

    // A base formed: its clause's Type, on demand. A clause under binding is the cycle that BindType reports (SPEC 9.5).
    private BoundType? BaseType(StructKoto structure, Koto clause)
        => HirTables.TypeOf(clause) ?? (this.resolvingTypes.Contains(clause) ? this.BindType(clause, this.scopes[structure]) : this.BindBase(structure, clause));

    // Binds a base clause on demand: it is its declaration's, never the demander's prerequisite.
    private BoundType? BindBase(StructKoto structure, Koto clause)
    {
        var outer = this.SuspendSite();
        try
        {
            return this.BindType(clause, this.scopes[structure]);
        }
        finally
        {
            this.EndSite(outer);
        }
    }

    private BaseChain BaseLayers(StructKoto structure) => new(this, HirTables.Symbol(structure)!);

    // Brent's test over a walk of declarations: no memory beyond a mark, a cycle found within about three times the walk's distinct steps.
    private struct BaseWalk
    {
        private BindingSymbol mark;
        private int steps;
        private int lap;

        internal BaseWalk(BindingSymbol start) => (this.mark, this.lap) = (start, 1);

        internal bool Repeats(BindingSymbol next)
        {
            if (ReferenceEquals(next, this.mark))
            {
                return true;
            }

            if (++this.steps == this.lap)
            {
                (this.mark, this.steps, this.lap) = (next, 0, this.lap * 2);
            }

            return false;
        }
    }

    // The declarations above a struct, nearest first; a non-struct, a clause that names no struct and a repeat end it.
    private struct BaseChain
    {
        private readonly Binding binding;
        private BaseWalk walk;

        internal BaseChain(Binding binding, BindingSymbol start) => (this.binding, this.Current, this.walk) = (binding, start, new(start));

        public BindingSymbol Current { get; private set; }

        public readonly BaseChain GetEnumerator() => this;

        public bool MoveNext()
        {
            this.binding.baseSteps++;
            if (this.Current.Declaration is not StructKoto structure || this.binding.DirectBase(structure) is not { } next || this.walk.Repeats(next))
            {
                return false;
            }

            this.Current = next;
            return true;
        }
    }
}
