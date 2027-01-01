// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Owns A5's Loan stratum (SPEC 15.6 to 15.8, 7.2.3, 8.13.2; PLAN G3008; DECISIONS R4-M57, R4-M66) per body and Semantics case view: a Loan stands at
// the positions that it entered, a value takes those at the positions of its own Type, and a call moves one along the graph of its contract alone.
// Input: a validated body, its dataflow (MirDataflow, begun) and move paths (MirMoveData, built), the selected view (MirCases); the value flows of
// its locations (MirFlows); what a contract allows (MirContracts); what A2's groups destroy (MirProgram.Drops); published rows (TyCtxt.Published);
// A4's key rows of the program version (MirEffects.Keys); the Origin stratum that judged the body (MirOrigins: Causes, Refutes, IsFixed, Reaches).
// Output: each Loan conflict at its access, its activation or a Call's or Drop's effects, with its code and facts, one that only Refuted relations
// lead to with these as its Causes; Unsupported_Kd where no rule classifies a form; OwnershipDepthLimit_Kd where a verdict rests on a part past a
// walk's bound (R4-M153); OwnershipStorageLimit_Kd past the byte limit; InternalInvariant_Kd at a Value call whose declared signature does not
// number its operands (G136); and Work, the steps it took.
// State: before each location a set of Loans and markers (MirLoanSets) for each slot. Slot 0 is E, the storage that the caller sees.
// Its parts, each with its rules in its own file's contract:
// - where a Loan can stand: MirBorrows.Reaching (the positions and their slots), Webs (a local that several whole stores fill), Lists (the slots
//   that an exclusive position leads to), Relations (where a Loan goes on to while a relation lasts);
// - what a location does with them: Solve (the view's loop), Loans (what it issues), Deliveries and Contracts (the graph of each body that runs
//   there, a CallFlow), Carrying (the transfer), Endings (what a destruction in place ends), Inputs (the markers of a specialization's inputs);
// - what a check meets: Liveness (which parts are live), Parts (what a part's bit stands for), Readings (the slots of a holder), Accesses, Activations and Effects (what the location
//   does to a Place), CheckSets and Candidates (the Loans met), Checks (whether two conflict), Defaults (a default template's own rules), Locations
//   (the driver of these);
// - what is recorded: Causes (rule W), Witnesses and Reports.
// Invariants: of a set's elements only a Loan conflicts and only a Loan, with its indirect marker, ends. There is one Loan per non-raw Ref and per
// PairAcquire that the view makes a Reborrow, whose Place passes no shared borrow Deref; a raw Place's is its fresh anchor's, which no access reaches
// (SPEC 5.2.2, R4-M156). An access is compared by Place prefix, syntactically.
// Must not: read syntax or HIR, judge an Origin, decide what a callee may do with a Loan (MirContracts), intern a projection, or copy the body per view.

namespace Kimi.Compiler.Mir;

/// <summary>A5's Loan stratum (design A3; its problems decide acceptance, DECISIONS R5-M185): <see cref="Run"/> checks a body under the
/// selected view.</summary>
/// <param name="types">The Type context, whose retention and published rows calls read.</param>
/// <param name="flow">The dataflow, begun with the body.</param>
/// <param name="moves">The move paths, built for the body.</param>
/// <param name="cases">The Semantics case views, a view of the body selected.</param>
/// <param name="effects">A4, whose last run's key rows the effect rule reads.</param>
/// <param name="init">A1, which says where a part that a Drop observes may be (MirBorrows.Liveness).</param>
internal sealed partial class MirBorrows(TyCtxt types, MirDataflow flow, MirMoveData moves, MirCases cases, MirEffects effects, MirInit init)
{
    private const int Escaped = 0; // E's slot and spot: the storage that the caller sees.
    private const int Markers = 0; // The element of local 0's marker: local L's is Markers + L, which its role decides (Marker).

    private readonly MirLoanSets sets = new();
    private MirBody body = null!;
    private MirProgram program = null!;
    private MirOrigins origins = null!; // The Origin stratum that judged the body, whose causes and classes rule W reads.
    private long view;
    private ulong views;
    private int loanBase; // The element of Loan 0: after the per-local markers and Loose (MirBorrows.Inputs).
    private int carried; // The marked inputs, whose own slots are those after E (MirBorrows.Inputs); 0 in a body without a specialization bound.

    /// <summary>What a local's marker, element <see cref="Markers"/> plus the local, is: the role table of the per-local markers (R4-M70),
    /// by the local's role (<see cref="MarkerOf"/>).</summary>
    private enum Marker : byte
    {
        None,
        Guard, // A guard candidate H's γ_H (E7): on the Loans issued into H; at H's EndBorrow a value that keeps it escapes (err(ended)).
        Input, // A marked input's (MirBorrows.Inputs): at each of its positions at the entry, carried as any element; checked at its outputs.
    }

    /// <summary>Gets the work of the runs (A3 6.2): the pre-pass's walks, transfers, both problems' slot joins, the holders of each point
    /// that ends Loans, each check's bit scan, the entries and taken values it lists and walks, stored values and seeds, the set elements its
    /// loops and the set operations scanned (MirLoanSets.Scanned), the checks' stamps it clears, candidates compared and set bytes
    /// made.</summary>
    internal long Work { get; private set; }

    /// <summary>Gets the element bytes of the Loan sets the runs made (MirLoanSets.Bytes, A3 6.2's ν), which Work also counts.</summary>
    internal long Bytes { get; private set; }

    // The role table of the per-local markers (R4-M70): local L's marker by L's role; every rule reads a marker's kind here, so a later
    // kind adds a row.
    private Marker MarkerOf(int local) => this.body.Locals[local].Role switch
    {
        MirLocalRole.GuardCandidate => Marker.Guard,
        _ when this.carried > 0 && this.inputOf[local] >= 0 => Marker.Input,
        _ => Marker.None,
    };

    // A location's index: a statement's in the body, a terminator's after every statement.
    private int Location(int block, int index)
    {
        ref readonly var data = ref this.body.Blocks[block];
        return index < data.Count ? data.Start + index : this.body.Statements.Length + block;
    }

    // A root's key: a local, or a static after the locals, one for all its slots (MirBody.FieldRoot).
    private int Key(int root)
    {
        var field = this.body.FieldRoot(root);
        return field >= 0 ? field : this.body.Locals.Length + ~field;
    }
}
