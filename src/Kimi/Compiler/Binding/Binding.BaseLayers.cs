// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// BaseLayers (R7-N2d, R7-D2 d3; DECISIONS Q38, the owner's O-1166 (A)): a struct's base chain by declaration. SPEC 6.2.2: a struct names at
// most one direct base.
// - Responsibility: the one reading of a base clause, as the declaration it names (DirectBase, DeclQueryKind.DirectBase) and as its Type
//   (BaseType), the one walk of the declarations, and the runs that settle them (LearnBases).
// - Inputs: the struct's declaration; its clause's Type, else its known Type (knownBases), else the clause's name evaluated in the struct's
//   scope, role NoContainer. A known Type answers only while its clause cannot be bound yet (before clausesBindable) or is being bound;
//   from clausesBindable on a demand binds the clause (BindBase), so the answer is the run's own.
// - Outputs: the declaration that Type or name gives; the name's is AdtDef.DirectBase, which BindType's read of the same name repeats, so a
//   layer and its clause's Type cannot disagree.
// - A clause's own names resolve without its struct's layers (SPEC 9.5): asked at a site in the clause, while it is evaluated or bound, the
//   chain ends there. Another declaration's names, bound meanwhile, read them.
// - Unsure: a clause whose name gives no struct (a projection: its Type needs the program's conformances, premises and inference) and one
//   that its own evaluation reaches again from another declaration end the chain, and the query is Error.
// - Runs: the run that stands read every base as it is, so no name's answer follows the declarations' order. A clause left Error whose
//   binding gives a struct is learned (LearnBases, after ValidateBaseDeclarations) and the declarations run again, reading it from their
//   start. Each run learns a base or corrects a known one, each base once, so the runs end, at most (bases learned) + (bases corrected) + 1
//   of them: two for a program whose lines name no base through another, n + 1 for a chain of n in which each line's Name is found in the
//   base before it. A known base that moves after its correction is a located limit, Unsupported_Kd at its clause: one that depends on
//   itself, or whose line names bases that different runs corrected. So is any that moves once an alias's answer has counted, one
//   that a plain clause names too (KnownBase.Named). A run's inputs are the bases and, through them, the aliases' targets: an answer to a
//   lookup of the declarations counts if its alias's target is not the one that every earlier run gave, a miss being another (NoteAnswer).
//   That target may rest on the base that moves, and opening the alias must leave the answer (SPEC 9.5; the owner's O-1171 (A)). If none has
//   counted, the run that stands has no answer from an alias that moved. A later Bind of the source and mode unchanged (knownMode, set as a
//   Bind completes) starts from the last run's bases, runs once and reports what it reported. An edit empties them (Invalidate).
// - Ends: a chain follows values final in the run, each a function of the declaration, so it is periodic and BaseWalk ends it; a parameter
//   or a projection through one is no struct and ends it. A recursion among a name's evaluation, Accessible and LookupMember passes
//   DirectBase, Running at most once per struct on the stack, or BindType, resolvingTypes at most once per syntax.
// - clausesBindable and ClausesOpen, with bindingLaterClauses, and their readers stay (RetainLayerOutlives' deferredLayers,
//   PairSlotCondition's assertion, PairSlotCases' Unsettled, the early object forms, the InheritedConformances accessors and
//   AlsoAssociated's early read; DECISIONS R7-M348, R7-M640, PLAN G2437).
// - Prohibited: a guard, depth bound or visited set in a reader; a judgment of a base here (ValidateBaseDeclaration owns them).
public sealed partial class Binding
{
    private readonly List<(BoundType Type, BindingSymbol Evidence, BindingScope Scope, Koto Use)> heldSupplies = new(); // SupplyUse, SupplyHeld.
    private bool clausesBindable;

    private bool bindingLaterClauses; // BindBodyFunctionConstraints runs, outside a local that its clauses demand (BindVariable).

    // Whether a scope's clauses are still being bound, so that a premise bound later may still reach an admitted set, a layer or an object
    // form: before clausesBindable, or while a body's functions' bind after it (PLAN G2437), but for what a body forms (a literal's
    // environment that such a clause demands).
    private bool ClausesOpen => !this.clausesBindable || (this.bindingLaterClauses && !this.formingBody.IsBody);

    private int baseSteps;

    /// <summary>Gets the steps the walks over BaseLayers took in the latest pass, read by the scaling tests.</summary>
    internal int BaseLayerWork => this.baseSteps;

    // A base found (SPEC 6.2.2): the struct that the clause's names alone select, whatever its Type or its access gives. It reads no base.
    private BindingSymbol? DirectBase(StructKoto structure)
    {
        if (structure.BaseClause is not { } clause || (this.resolvingTypes.Contains(clause) && this.RunsIn(clause)))
        {
            return null;
        }

        var symbol = HirTables.Symbol(structure)!;
        var shape = symbol.Adt ??= new();
        if (this.BeginQuery(symbol, DeclQueryKind.DirectBase) is var state && state is DeclState.Done or DeclState.Error)
        {
            return state == DeclState.Done ? shape.DirectBase : null;
        }

        var frame = this.BeginSite(clause);
        shape.DirectBase = this.ProbePath(clause, this.scopes[structure], UseRow(clause), 0).Symbol is { Declaration: StructKoto } found ? found : null;
        this.EndSite(frame);
        if (shape.DirectBase is null)
        {
            this.FailQuery(symbol, DeclQueryKind.DirectBase);
        }

        this.CompleteQuery(symbol, DeclQueryKind.DirectBase);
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

    // The declarations above a struct, nearest first; a non-struct, a base neither bound, known nor named and a repeat
    // end it.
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
