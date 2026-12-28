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
    // What a row of knownBases says of its Type, a struct's base's or an alias's target's.
    internal enum KnownBase : byte
    {
        Named, // Read by its name in every run; the Type is the last run's, an alias's every earlier run's, only to be compared (Moved).
        Known, // A base learned at a run's end, read by the next.
        Corrected, // A base known, and corrected since; an alias that a run missed or gave another target, its Type null.
    }

    private readonly KnownBaseRows knownBases;
    private readonly List<(BoundType Type, BindingSymbol Evidence, BindingScope Scope, Koto Use)> heldSupplies = new(); // SupplyUse, SupplyHeld.
    private bool clausesBindable;

    private bool bindingLaterClauses; // BindBodyFunctionConstraints or SupplyOwnPremises runs, outside a signature stated meanwhile (StateClauses).

    // Whether a scope's clauses are still being bound, so that a premise bound later may still reach an admitted set, a layer or an object
    // form: before clausesBindable, or while a body's functions' bind after it (PLAN G2437), but for what a body forms. No such clause enters
    // a body: a named function names no Origin of a local or of a Closure around it (SPEC 15.3.4).
    private bool ClausesOpen => !this.clausesBindable || (this.bindingLaterClauses && !this.formingBody.IsBody);

    private BindingMode? knownMode;
    private bool answerCounted; // An alias's answer has counted (NoteAnswer); kept with knownBases.
    private int baseSteps;

    /// <summary>Gets the steps the walks over BaseLayers took in the latest pass, read by the scaling tests.</summary>
    internal int BaseLayerWork => this.baseSteps;

    // A Bind starts from the known bases only where a completed Bind of this mode left them: it repeats that Bind's last run.
    private void StartRuns(BindingMode mode)
    {
        if (this.knownMode != mode || !this.knownBases.Any)
        {
            this.knownBases.Empty();
            this.answerCounted = false;
        }

        this.knownMode = null;
    }

    private BindingSymbol? DirectBase(StructKoto structure)
    {
        if (structure.BaseClause is not { } clause)
        {
            return null;
        }

        if (HirTables.TypeOf(clause) is { } type)
        {
            return type.Symbol;
        }

        var open = this.resolvingTypes.Contains(clause);
        if (open && this.RunsIn(clause))
        {
            return null;
        }

        if (this.knownBases.GetValueOrDefault(structure) is { } known)
        {
            return (open || !this.clausesBindable ? known : this.BindBase(structure, clause))?.Symbol;
        }

        var symbol = HirTables.Symbol(structure)!;
        var shape = symbol.Adt ??= new();
        switch (this.BeginQuery(symbol, DeclQueryKind.DirectBase))
        {
            case DeclState.Done:
                return shape.DirectBase;
            case DeclState.Running when !this.RunsIn(clause):
                this.FailQuery(symbol, DeclQueryKind.DirectBase);
                return null;
            case DeclState.Running or DeclState.Error:
                return null;
        }

        var frame = this.BeginSite(clause);
        shape.DirectBase = this.ProbePath(clause, this.scopes[structure], UseRow(clause), 0).Symbol;
        this.EndSite(frame);
        if (this.QueryRecord(symbol, DeclQueryKind.DirectBase) is null && shape.DirectBase?.Declaration is not StructKoto)
        {
            this.FailQuery(symbol, DeclQueryKind.DirectBase);
        }

        this.CompleteQuery(symbol, DeclQueryKind.DirectBase);
        return this.QueryRecord(symbol, DeclQueryKind.DirectBase) is null ? shape.DirectBase : null;
    }

    // Whether the running site lies in a base clause: what is asked now is asked by the clause's own names (SPEC 9.5).
    private bool RunsIn(Koto clause) => this.runningSite.Node is { } site && IsWithin(site, clause);

    // A base clause's Type: bound; bound here from clausesBindable on; before, known, or bound where it names its struct by itself. Null: too
    // early, or failed. A clause under binding answers as before clausesBindable, else it is the cycle that BindType reports (SPEC 9.5).
    private BoundType? BaseType(StructKoto structure, Koto clause)
    {
        if (HirTables.TypeOf(clause) is { } bound)
        {
            return bound;
        }

        var open = this.resolvingTypes.Contains(clause);
        if (!open && this.clausesBindable)
        {
            return this.BindBase(structure, clause);
        }

        var scope = this.scopes[structure];
        return this.DirectBase(structure) is not null ? this.knownBases.GetValueOrDefault(structure) ?? this.BindType(clause, scope) : open ? this.BindType(clause, scope) : null;
    }

    // SPEC 8.3.3 Limits, 23.1.2 (PLAN G3554): whether the base `type` of `structure` is itself a value that a limit left open. What it declares
    // is not known, so a member lookup is pending there and a constructor's selection has no base, as at a clause without a Type. A base
    // that only names such a value declares what its own declaration does.
    private bool OpenBase(StructKoto structure, BoundType type) => this.ContractType(type, this.scopes[structure]).Kind == BoundTypeKind.RestedProjection;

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

    // True when the declarations run again: this run read a base before its clause's Type could answer (DirectBase's Error), or by a known
    // Type that its clause's binding now corrects, once for a base. Once an alias's answer has counted, no base moves, whatever its clause:
    // Named rows show it, kept where another run follows and the program has an alias.
    private bool LearnBases()
    {
        var again = false;
        for (var i = 0; i < this.nodes.Count; i++)
        {
            if (this.nodes[i] is not StructKoto structure || NamedBase(structure) is not { } type)
            {
                continue;
            }

            var state = this.knownBases.Row(structure).State;
            var moved = this.knownBases.Moved(structure, type);
            var next = state != KnownBase.Named ? KnownBase.Corrected
                : this.QueryRecord(HirTables.Symbol(structure)!, DeclQueryKind.DirectBase) is null ? KnownBase.Named : KnownBase.Known;
            if (!moved && next != KnownBase.Known)
            {
                continue;
            }

            if (moved && (state == KnownBase.Corrected || this.answerCounted))
            {
                this.RecordPending(structure.BaseClause!, BindingRequirement.Unsupported, []); // Pending: of an Invalid clause storage holds no base (Substitute), and names still read its Type.
                continue;
            }

            this.knownBases[structure] = (type, next);
            again |= next != KnownBase.Named;
        }

        if (again)
        {
            this.writtenParts.Clear(); // A part read in this run may hold a base that moves (Binding.AsWritten).
            this.programParts.Clear();
            foreach (var alias in this.aliases)
            {
                var target = this.AliasTarget(alias) is null ? null : HirTables.TypeOf(alias);
                this.knownBases[alias] = target is null || this.knownBases.Moved(alias, target) ? (null, KnownBase.Corrected) : (target, KnownBase.Named);
            }

            for (var i = 0; this.aliases.Count > 0 && i < this.nodes.Count; i++)
            {
                if (this.nodes[i] is StructKoto structure && this.knownBases.Row(structure).Type is null && NamedBase(structure) is { } type)
                {
                    this.knownBases[structure] = (type, KnownBase.Named);
                }
            }
        }

        return again;

        // The struct's Type that the run's binding of its base clause gave.
        static BoundType? NamedBase(StructKoto structure) => structure.BaseClause is { } clause && HirTables.TypeOf(clause) is { Symbol.Declaration: StructKoto } type ? type : null;
    }

    // An alias answers a lookup, one of several choices too. No row, before the first run's end and for a library's alias: it does not count.
    private void NoteAnswer(in AliasImport import) => this.answerCounted |= import.Declaration is { } alias && this.knownBases.Moved(alias, HirTables.TypeOf(alias));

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

    /// <summary>The `knownBases` family's one accessor (DECISIONS BU-220): a kept family, the Type of a struct's base clause that a run
    /// read too early, learned at the run's end (LearnBases), and, beside such a base, those only compared (a plain clause's, an alias's target),
    /// each with its state (KnownBase), in its module's NodeColumns at the struct's or alias's SyntaxId and kept for the runs after
    /// it and the later Binds of the source and mode; emptied over the latest pass's modules by a Bind that does not start from it (StartRuns)
    /// and by an edit (Invalidate). Its members keep the names its readers use.</summary>
    private readonly struct KnownBaseRows(Binding binding)
    {
        // Whether the latest pass's modules hold a known base: any other row stands only beside one (LearnBases).
        internal bool Any => new FamilyRows<(BoundType? Type, KnownBase State)>(binding, static (table, _) => HirTables.In(table).Families.KnownBases.Enumerate()).In(binding.pass).MoveNext();

        internal (BoundType? Type, KnownBase State) this[Koto node]
        {
            set => HirTables.Of(node).Families.KnownBases.Ref(node.SyntaxId) = value;
        }

        internal BoundType? GetValueOrDefault(StructKoto structure) => this.Row(structure) is { State: not KnownBase.Named } row ? row.Type : null;

        // Absent: (null, Named).
        internal (BoundType? Type, KnownBase State) Row(Koto node) => node.SyntaxOwner is { } table ? HirTables.In(table).Families.KnownBases.Get(node.SyntaxId) : default;

        // Whether the node has a row of another Type than this run's.
        internal bool Moved(Koto node, BoundType? type) => this.Row(node) is not (null, KnownBase.Named) and var row && !ReferenceEquals(row.Type, type);

        internal void Empty()
        {
            for (var i = 0; i < binding.pass.Count; i++)
            {
                HirTables.In(binding.pass[i].Syntax).Families.KnownBases.Empty();
            }
        }
    }
}
