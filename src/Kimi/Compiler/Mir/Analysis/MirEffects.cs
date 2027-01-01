// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Owns A4 (plan 5.5; SPEC 8.11.2, 8.11.3, 8.11.4, 15.6.4; DECISIONS R4-M22): per body view the effect summary — the classes
// Environment, Unknown, Limit, Derived, Deep (R4-M153) and Static, and atoms over the definition's abstract Types (Drop(T), a call through
// a Callable input T with the signature the call selected, the first-access initialization of a slot whose key names one) — and
// the obligations Binding publishes, each judged under its rule (TyCtxt.EffectObligations; EffectRule: `confined`, SPEC 22.4.5's StaticFree).
// Input: validated bodies per MirCases view, their uses (MirUses), the blocks the runtime edges reach (MirDataflow.Begin), A2's verdicts
// and its walk of a group (MirProgram.Drops, MirDropTable.Destroyed), whether the driver has stepped a body (MirDropTable.Holds) and
// into which store (MirDropTable.LibraryHolds: the driver records a body's local facts in the store it began or continued, BeginLibrary,
// ContinueLibrary or BeginProgram, in the step that closes the body's A2 entry in A2's store of that segment), TyCtxt's
// obligations and callee facts, the Callable signature each call through a Callable value selected (SPEC 8.10, 8.11.4: a value call's
// CallPlan.DeclaredSignature, the Value callee's TypeToken; a published row's Callable input's one signature, TyCtxt.CallsSignature),
// TyCtxt.Comparison for a tuple operator's call and a comparison shim's requirement (its distinct leaves; DECISIONS R5-M166), TyCtxt.Witness
// for what a requirement on a Self that is not abstract runs (A-12, R7-P5a), TyCtxt.StaticSlot for a static's slot,
// TyCtxt.Transferable for an access to an immutable static, and the root range.
// Output: Run's result, whether its round was clean; IncompatibleContractImplementation_Kd,
// UnsatisfiedEffectBound_Kd, Unsupported_Kd and OwnershipDepthLimit_Kd through MirReport for the obligations whose subject is in the root
// range (the library's are the library check's, PLAN G951 E3), added by a clean round only; and for A5 the per-node summaries and a site's
// key row and classes per view (Keys, Field). A broken contract has one form per place (Broken): one Local meets at a call (a function
// without a body Binding gives no category, a comparison leaf with no answer) is InternalInvariant_Kd at the call through MirReport, its
// class Derived; one the solve meets throws (DECISIONS BU-102's form: the check ends as CheckFaulted_Kd), since no program reaches it,
// so the solve keeps no state to record it. Both only in a complete compilation (MirReport's rule; the solve reads
// TyCtxt.BindingComplete); in an incomplete one either is Derived with no record, resting on Binding's records.
// The solve runs in rounds (PLAN G951): Compose is the one read of a body's nodes, and a read of a body A2 does not hold (one built since the
// driver's last step, with no local facts) misses; the round goes on to its end, so it demands every body it reads, and commits nothing,
// and the driver steps and runs the next round until one is clean.
// Atoms compose through each call's substitution into the caller (an atom concrete there is resolved there; the fixed point is finite but
// for atoms that a recursion makes ever higher, which end at MirTypes.Bound), a call atom's signature with its Type; a call through an abstract input
// takes the bounds of the caller's premises with that signature (TyCtxt.CallableBounds), requirement calls on an abstract Self and virtual
// calls the bounds of the caller's own premises, a requirement on another Self what its witnesses run; one worklist with recorded
// dependencies solves
// the least fixed point; storage is pooled and reset by counts. The local facts are recorded per
// segment (PLAN G950): the library segment's nodes first, into a store of their own (Locals) kept while its library segment holds
// (BeginLibrary; ContinueLibrary appends a kept segment's newly listed bodies, PLAN G951 U2-K), then the program's, into a store cleared
// per program version (BeginProgram); each store holds its nodes' and bodies'
// entries by the node id and the ordinal themselves, and a reader takes a node's store by the library's node count (its nodes come
// first) and a body's by A2's fact (MirDropTable.LibraryHolds, PLAN G951 U2-K; no offset, no ordinal tested against LibraryCount).
// Invariants: A4's library store and A2's hold the same bodies (a driver that fills one without the other breaks Base); a warm version
// allocates nothing.
// Must not read syntax or HIR, re-derive premises, bounds or obligations, select a call's Callable signature again, report a failure
// that only an Opaque site or a callee
// Binding rejected causes (derived, R4-M10), read a body with a validator finding (Views: derived, R5-M183), or write a local fact
// in the solve (Item, AddEdge and AddKey are Local's; the solve runs a requirement by Require and keeps an atom by AddAtom).

using System.Numerics;
using Kimi.Diagnostics;
using SemanticsKind = Kimi.Compiler.Parsing.SemanticsKind;

namespace Kimi.Compiler.Mir;

/// <summary>A4, the effect summaries (plan P8, R4 shadow): <see cref="Local"/> records each body view's local facts in the segment
/// <see cref="BeginLibrary"/> or <see cref="BeginProgram"/> began, <see cref="Run"/> solves the summaries of the program version and
/// judges the obligations.</summary>
/// <param name="types">The Type context, whose effect facts Binding published.</param>
/// <param name="cases">The Semantics case views.</param>
/// <param name="flow">The dataflow, begun with the body whose views <see cref="Local"/> records: the blocks the runtime edges reach.</param>
internal sealed partial class MirEffects(TyCtxt types, MirCases cases, MirDataflow flow)
{
    /// <summary>A class of a summary: an effect that cannot be classified, which may access any key (SPEC 15.6.4).</summary>
    internal const byte Unknown = 2;

    /// <summary>A class of a summary: an access to an immutable static whose Type's Transferable proof met a component summary's limit, so
    /// whether it is an environment effect is undecided (SPEC 8.11.2; the located <c>Unsupported_Kd</c>, DECISIONS R7-M642).</summary>
    internal const byte Limit = 4;

    /// <summary>A class of a summary: an effect only an Opaque site, a callee whose definition rests on a recorded error (Binding rejected
    /// it or the parser recorded its Body missing: TyCtxt.Bodyless's Dependent), a body with a validator finding or a broken contract
    /// recorded at its call (Broken) causes, a dependent of that error (R4-M10, R5-M183).</summary>
    internal const byte Derived = 8;

    /// <summary>A class of a summary: a destroyed part past the destruction walk's bound, whose effects the walk does not follow, a slot
    /// past its bound (Initialize), or an instance past Binding's storage bound, which A4 cannot read (TyCtxt.ReadableInstance's null, as A5 reads retention's limit) (the
    /// depth limit, <c>OwnershipDepthLimit_Kd</c>; DECISIONS R4-M153).</summary>
    internal const byte Deep = 16;

    /// <summary>A class of a summary: the body may access static storage, a static Field's read, borrow, write, replacement, destruction or
    /// first-access initialization (SPEC 15.6.4), set at every <c>staticEnsure</c>, through which each such access is reached
    /// (MirBuilder.Static), and at a call that takes its effects from a <c>confined</c> bound, which may read an immutable static
    /// (Discharged).</summary>
    internal const byte Static = 32;

    /// <summary>An atom's kind: the destruction of a value of its Type; any other kind but <see cref="Requires"/> and
    /// <see cref="Initializes"/> is 1 + the receiver of a call through it.</summary>
    internal const byte Drop = 0;

    /// <summary>An atom's kind: a call through its Type with a shared borrow, as a published row's Callable input is called.</summary>
    internal const byte Shared = 1 + (int)SemanticsKind.Ref;

    /// <summary>An atom's kind: a published requirement on its Type (SPEC 4.9.6).</summary>
    internal const byte Requires = byte.MaxValue;

    /// <summary>An atom's kind: the first-access initialization of an open slot, which an instance makes another (SPEC 15.6.4, 22.4.4), its
    /// <see cref="Atom.Call"/>.</summary>
    internal const byte Initializes = byte.MaxValue - 1;

    private const byte Environment = 1; // The class of an environment effect (SPEC 8.11.2).

    private readonly HashSet<BoundType> compared = new(ReferenceEqualityComparer.Instance); // A comparison's distinct parts, Leaves' own,
    private readonly List<BoundType> parts = []; // in the order in which they are met.
    private readonly List<ComparisonNode> leaves = []; // The leaves a comparison runs (Leaves), a stack.
    private readonly List<Atom> published = []; // What published rows add (Row), a stack.
    private readonly List<MirDropStep> destroyed = []; // MirDropTable.Destroyed's steps of the Drop being read (Dropped).
    private readonly MirReach reach = new(); // The blocks a body with a case branch reaches under the view (Local).
    private readonly Locals libraryLocals = new(); // The library segment's local facts, kept while the segment holds.
    private readonly Locals programLocals = new(); // The program segment's, cleared per program version.
    private Locals writing = null!; // The segment Local records into, which a begin call names.
    private byte found; // The classes the current evaluation or local walk found.
    private (MirReport Problems, SourceRef Subject, int Body, ulong Views) site; // The call Local reads (Terminator), where Broken records.

    /// <summary>Gets the one answer of classes under a rule (DECISIONS R4-M153): the Join of their outcomes, a class that fails the rule
    /// (<see cref="Failing"/>) decided, <see cref="Limit"/> Limit and <see cref="Deep"/> Deep, for every rule. A4's obligations record
    /// by it under their row's rule, and A5's unknown-effect Loan conflict (SPEC 15.6.4) under Confined, whose classes Keys and Initializer
    /// mask, so only Unknown decides there.</summary>
    /// <param name="classes">Classes of a summary or a site.</param>
    /// <param name="rule">The rule the classes are judged under.</param>
    /// <returns>The classes' outcome.</returns>
    internal static MirOutcome Outcome(byte classes, EffectRule rule)
    {
        var decided = (classes & Failing[(int)rule]) != 0 ? MirOutcome.Decided : MirOutcome.None;
        return decided.Join((classes & Limit) != 0 ? MirOutcome.Limit : MirOutcome.None).Join((classes & Deep) != 0 ? MirOutcome.Deep : MirOutcome.None);
    }

    // The classes that fail an obligation, by its rule (the one table, EffectRule's order): Confined an Environment or Unknown effect (SPEC
    // 8.11.2), StaticFree a Static or Unknown one (SPEC 22.4.5, the Tatara plan's decision 45). Derived fails neither.
    private static ReadOnlySpan<byte> Failing => [Environment | Unknown, Static | Unknown];

    // The number of nodes recorded: the library segment's, then the program's.
    private int NodeCount => this.writing.End;

    /// <summary>Begins the library segment's local facts for a new library segment (driver step 0): both segments' facts and every Field
    /// number cleared; <see cref="Local"/> records into the library's store until <see cref="BeginProgram"/>.</summary>
    internal void BeginLibrary()
    {
        this.libraryLocals.Clear(0);
        this.programLocals.Clear(0);
        this.fieldIds.Clear();
        this.writing = this.libraryLocals;
    }

    /// <summary>Continues the library segment's local facts in a later version of a kept library segment (driver step 0, PLAN G951 U2-K):
    /// the program's facts and the Field numbers it gave cleared; <see cref="Local"/> records into the library's store after its nodes,
    /// so the library's nodes stay the first, until <see cref="BeginProgram"/>.</summary>
    internal void ContinueLibrary()
    {
        this.BeginProgram();
        this.writing = this.libraryLocals;
    }

    /// <summary>Begins the program segment's local facts for a program version over the library segment's, which stay: the program's facts
    /// and the Field numbers it gave cleared; <see cref="Local"/> records into the program's store.</summary>
    internal void BeginProgram()
    {
        foreach (var field in this.programLocals.Fields)
        {
            this.fieldIds.Remove(field);
        }

        this.programLocals.Clear(this.libraryLocals.End);
        this.writing = this.programLocals;
    }

    /// <summary>Records the local facts of a body view (driver step 2, after the body's A1 and A2, the dataflow begun with the body) in the
    /// segment begun (<see cref="BeginLibrary"/>, <see cref="BeginProgram"/>): its effects and static accesses, its calls with a body as
    /// edges into the callee views their substitution selects, and the parts its Drops destroy (by A2's verdicts) and the Callable inputs
    /// it calls through as inputs of its summary; a body's views are recorded in order. In a body with a case branch only the blocks
    /// the view reaches are read (MirReach under the view): the other side's calls run in no instance of the view.</summary>
    /// <param name="program">The program.</param>
    /// <param name="body">The body, whose view is selected.</param>
    /// <param name="view">The selected view.</param>
    internal void Local(MirProgram program, MirBody body, long view)
    {
        var node = this.writing.Open(body.Ordinal, view);
        this.found = 0;
        var uses = new Uses(this, body);
        if (body.CaseSwitches > 0)
        {
            this.reach.Clear(body.Blocks.Length);
            this.reach.Walk(body, 0, checks: true, cases);
        }

        for (var block = 0; block < body.Blocks.Length; block++)
        {
            if (body.CaseSwitches > 0 && !this.reach[block])
            {
                continue;
            }

            for (var index = 0; index <= body.Blocks[block].Count; index++)
            {
                MirUses.ForEach(cases, new(block, index), ref uses);
            }

            var site = types.OpenSite(body.Blocks[block].Terminator.Source.Syntax); // PLAN G651 U2b R5 (D-C4): the terminator's node site.
            this.Terminator(program, body, block, view, body.Blocks[block].Terminator);
            types.CloseSite(site);
        }

        // SPEC 15.6.4 (the owner's O-109 (a)): a function's summary, computed once per declaration, includes every implementation
        // of its closed explicit-specialization set: whatever body a call's key selects, a call enters the declaration (SPEC 8.13.3:
        // specializations are never candidates). A specialization fixes only its own slots (SPEC 8.13.1), so it is entered at the
        // declaration's own substitution, which binds its Container's parameters to themselves: the view of the same Container case.
        for (var i = 0; body.Key is { Kind: MirBodyKind.Fn, Decl: { } declaration } && types.SpecializationAt(declaration, i) is { } implementation; i++)
        {
            if (program.Callee(new(MirCalleeKind.Fn, implementation)) is { } specialization)
            {
                this.AddEdge(specialization, types.Identity(implementation.Declaration));
            }
        }

        this.writing.Close(node, body.Ordinal, this.found);
    }

    // SPEC 4.9.6: the Type below a callee's parameter under the call's substitution, what a published row runs on or destroys (A4's; A5 asks it
    // whether there is one and for the layer, MirBorrows.Deliveries), as the calling body states it: its reader takes its case where it reads one
    // (Process). `layer` is the one that the operation declares (TyCtxt.Layer): Value at a by-value parameter, whose destroyed part is the argument
    // itself, whatever layers the argument's Type has (a key `ref/K` given by value is no `K`). The instance is as every reader reads one
    // (TyCtxt.ReadableInstance, DECISIONS R4-M139), Rejected storage included; null where it is past Binding's storage bound (a storage Limit
    // verdict, or a formation that does not complete), which A4 reads as Deep (Item, Process; R4-M153).
    internal BoundType? Below(BindingSymbol callee, Subst? subst, int slot, out HirPlaceKind layer)
    {
        layer = TyCtxt.Layer(types.Signature(callee, null, slot, out _), out var below, out _);
        return below is null || subst is null ? below : types.ReadableInstance(below, subst);
    }

    // SPEC 8.11.2: the class of a call of a function without a MIR body, by Binding's category of it (TyCtxt.Bodyless): an intrinsic's
    // from MIR's own row of it (MirDescriptors: an environment effect where the row has one, else its inputs alone), a shim's its
    // inputs, an import's an environment effect, a dependent's Derived; none for Unclassified, a broken contract (BodylessKind: every
    // other declaration with a Body disposition has a MIR body, built on demand while the program's demands are open, PLAN G951).
    private static byte? Class(BindingSymbol function) => TyCtxt.Bodyless(function) switch
    {
        BodylessKind.Intrinsic => (MirDescriptors.Of(function.Definition.Id).Effects & MirEffect.Environment) != 0 ? Environment : (byte)0,
        BodylessKind.Shim => 0,
        BodylessKind.Import => Environment,
        BodylessKind.Dependent => Derived,
        _ => null,
    };

    // SPEC 8.11.3 (X2), 8.11.4, 22.4.5 ¶2 (T's rulings 134, 136): the class of a call the caller's premises may discharge by an effect
    // bound (TyCtxt.DispatchBounds, CallableBounds), every discharge site's: Unknown without the bound; with it, none for a closed
    // Contract's requirement (SPEC 8.7.5), else Static, since a `confined` bound gives no environment effect (8.11.3 item 2) but for ¶2
    // may read an immutable static, as a `confined` implementation may (8.11.2). Where a call without the bound stays an atom, composed
    // at the callers, only the bound's case is read.
    private static byte Discharged(bool bound, BindingSymbol? callee)
        => bound switch
        {
            false => Unknown,
            _ when callee is not null && TyCtxt.ClosedRequirement(callee) => (byte)0,
            _ => Static,
        };

    // SPEC 8.11.2 (DECISIONS R7-M642): the class an access to an immutable static adds, through a layer of its value too: none where its Type
    // is proven Transferable at the read's own occurrence, as the body states it, under the reading definition's premises (its initializer's effects
    // enter by its slot; the proof judges a pair layer once for its cases, 8.15.2), Limit where the proof met a limit, Derived where Binding failed the Type, else Environment, a Type without the proof.
    private byte ImmutableAccess(BindingSymbol? reader, BoundType? type) => types.Transferable(reader, type, out var limited) switch
    {
        ConstraintProof.Proven => 0,
        _ when limited => Limit,
        ConstraintProof.Error => Derived,
        _ => Environment,
    };

    // SPEC 8.11.2, 8.11.3, 8.11.4: what a terminator adds. A published operation adds its row through the call's substitution, never
    // its body (SPEC 4.9.6); a call of another function with a body enters its declaration's summary at the call's substitution (SPEC
    // 15.6.4: its specializations included, Local), one without a body is what Binding classifies (TyCtxt.Bodyless). A tuple operator's call runs its parts'
    // comparisons (Compared). A requirement call that selects a built-in
    // target or whose Self is not abstract (an inline default copy's instance, SPEC 7.2.3) runs what its Self's witnesses run under the
    // Contract reference the call recorded (Require); one on an abstract Self or a dynamic virtual call has the bounds of the caller's
    // premises (X2; Discharged) and may destroy what it is given by value (rule 1); a call through a value calls its Callable input;
    // staticEnsure is an access to static storage (Static) and its slot's first-access initialization (Initialize); a Drop destroys
    // what A2's verdicts leave (Dropped).
    private void Terminator(MirProgram program, MirBody body, int block, long view, in MirTerminator terminator)
    {
        var callee = terminator.Callee;
        if (terminator.Kind == MirTerminatorKind.Drop)
        {
            this.Dropped(program, body, block, view, cases.TypeOf(terminator.Place));
            return;
        }

        if (terminator.Kind != MirTerminatorKind.Call)
        {
            return;
        }

        this.site = (program.Problems, body.Subject(terminator.Source), body.Ordinal, 1UL << (int)view);
        if (callee.Kind == MirCalleeKind.Fn)
        {
            this.Function(program, callee);
        }
        else if (callee is { Kind: MirCalleeKind.Requirement, Arg: not 0 })
        {
            this.Compared(program, body, TyCtxt.Contract(callee.Symbol!), callee.Subst!);
        }
        else if (callee is { Kind: MirCalleeKind.Requirement, Subst: { Self: { } self } subst } &&
            (callee.Symbol!.Definition.Kind != DispositionKind.Body || this.Known(self, callee.Symbol)))
        {
            // Binding's built-in target for its Self, or what a closed Self's witnesses run under the call's Contract reference at the call's
            // own Types and lengths (SPEC 8.6.3): the item keeps the call's substitution without the Origins A4 never reads (InView), its Self and its
            // reference as the body states them: the premises name them so, and a case need not have a witness (`rc/Note` under `U is s/Note`).
            this.Item(new(self, Requires, callee.Symbol, callee.Contract, types.InView(subst, self, subst.Declaring)));
        }
        else if (callee.Kind is MirCalleeKind.Requirement or MirCalleeKind.Virtual)
        {
            var subject = callee.Kind == MirCalleeKind.Requirement ? callee.Subst?.Self : null;
            this.found |= Discharged(types.DispatchBounds(body.Key.Decl, callee.Symbol!, subject, callee.Contract) == true, callee.Symbol);
            this.Given(body, terminator);
        }
        else if (callee.Kind == MirCalleeKind.Value)
        {
            var type = cases.TypeOf(terminator.Operand);
            _ = TyCtxt.Layer(cases.Stated(terminator.Operand), out var callable, out _);
            var signature = body.Consts[callee.Arg].Type; // The signature the call selected (MirCallee), as Binding states it.
            this.Item(new(callable, (byte)(1 + (int)(type.SafeReferent is not null ? type.Semantics : SemanticsKind.Owner)), null, Signature: signature));
            if (callable is { IsAbstract: true })
            {
                this.Given(body, terminator);
            }
        }
        else if (callee.Arg == (int)IntrinsicId.StaticEnsure)
        {
            this.found |= Static;
            this.writing.Add(new Atom(null, Initializes, null, Call: body.Statics[(int)body.Consts[body.Operands[terminator.Start].Arg].Bits].Slot));
        }
        else if (callee.Arg == (int)IntrinsicId.DestroyValues)
        {
            this.Item(new(cases.Type(callee.Subst!.Types[0]!), Drop, null)); // SPEC 4.9.7: the values of its Type argument.
        }
    }

    private void Function(MirProgram program, in MirCallee call)
    {
        var symbol = call.Symbol!;
        var subst = call.Subst;
        if (call.Arg == 0 && types.Published(symbol) is { } row)
        {
            var start = this.Row(symbol, subst, row);
            for (var i = start; i < this.published.Count; i++)
            {
                this.Item(this.published[i]);
            }

            this.published.RemoveRange(start, this.published.Count - start);
            return;
        }

        if (program.Callee(call) is { } target)
        {
            this.AddEdge(target, subst); // SPEC 15.6.4: the declaration, its specializations included (Local); a default is the original's (SPEC 8.13).
            return;
        }

        // A function without a body: a published row's, else Binding's category of it, none a broken contract at the call.
        if (types.Published(symbol) is null && Class(symbol) is null)
        {
            this.found |= this.Broken();
            return;
        }

        this.Enter(null, subst, symbol);
    }

    // SPEC 4.9.6: what a published operation's row adds at a call, pushed on `published` from the returned start for the caller to record (Function) or
    // to run (Enter): the requirement it runs, what it destroys and the calls of its Callable input, through a shared borrow of the actual argument
    // with its one signature (8.11.4; TyCtxt.CallsSignature) at the call's substitution, as Binding states it (its destruction is a Destroys slot). An
    // instance past Binding's storage bound has no Type (Below), which both read as Deep.
    private int Row(BindingSymbol symbol, Subst? subst, in (BindingSymbol? Runs, int On, int Destroys, int Calls) row)
    {
        var start = this.published.Count;
        if (row.Runs is { } requirement)
        {
            this.published.Add(new(this.Below(symbol, subst, row.On, out _), Requires, requirement, TyCtxt.Contract(requirement)));
        }

        for (var destroys = row.Destroys; destroys != 0; destroys &= destroys - 1)
        {
            this.published.Add(new(this.Below(symbol, subst, BitOperations.TrailingZeroCount(destroys), out _), Drop, null));
        }

        if (row.Calls >= 0)
        {
            var declared = types.CallsSignature(symbol, row.Calls);
            var signature = subst is null ? declared : types.ReadableInstance(declared, subst);
            this.published.Add(new(signature is null ? null : this.Below(symbol, subst, row.Calls, out _), Shared, null, Signature: signature));
        }

        return start;
    }

    // A broken contract Local meets at the call it reads (the class header's one form with a site; DECISIONS R4-M148's path, as A5's
    // MirBorrows.Reports' Internal): InternalInvariant_Kd at the call in its view under Ownership.Internal; Derived, so every obligation
    // over it is its dependent and records nothing (SPEC 23.1.2: the other bodies' failures stay reported).
    private byte Broken()
    {
        var requirement = DiagnosticRequirement.Ownership(OwnershipRequirement.Internal);
        _ = this.site.Problems.Add(new(DiagnosticCode.InternalInvariant_Kd, requirement, this.site.Subject, this.site.Body, this.site.Views));
        return Derived;
    }

    // SPEC 13.4, 8.11.3 (DECISIONS R5-M166): a tuple operator's call runs its Self's comparison under source operators (the validator
    // checked it composes; the builder's root) at the call's entry (Leaves): a Witness leaf its witness (Function), a Requirement leaf on
    // a part that is not abstract the requirement on it (a local input, Require, as the Terminator's closed Self makes one) and a None
    // leaf, no answer, a broken contract at the call (Broken; the collector records it as InternalInvariant_Kd at the item), never a
    // silent empty summary.
    private void Compared(MirProgram program, MirBody body, BindingSymbol contract, Subst call)
    {
        var start = this.Leaves(call.Self!, contract, operators: true, body.Key.Decl, call);
        for (var i = start; i < this.leaves.Count; i++)
        {
            var leaf = this.leaves[i];
            if (leaf.Kind == ComparisonKind.None)
            {
                this.found |= this.Broken();
            }
            else if (leaf.Kind == ComparisonKind.Requirement)
            {
                this.Item(new(leaf.Type, Requires, leaf.Target, contract));
            }
            else
            {
                this.Function(program, new(MirCalleeKind.Fn, leaf.Target, leaf.Subst));
            }
        }

        this.leaves.RemoveRange(start, this.leaves.Count - start);
    }

    // SPEC 13.4, 8.11.3, 4.9.6, 8.6.1 (DECISIONS R5-M166, R7-P5a): the one per-leaf rule of a comparison's run, a tuple operator's call's
    // (Compared) and a comparison shim's requirement's (Shim), once per distinct part of the Self as the body states it. An abstract part on
    // which the premises of `definition` declare the requirement's bound runs under it, whatever it is composed of (`U is s/T`, `U is Fixed`);
    // a pair layer that forwards runs its target's in every case (MirCases.Forwarded), a composite (TyCtxt.IsComposite) its parts'. Any other
    // is a leaf, a pair layer that forwards nothing too: a Builtin one runs nothing; an abstract one without the bound runs the requirement on
    // that part at the whole comparison's entry: for a call the body writes (`call` given) it is Unknown (X2: no known concrete callee; its
    // operands are shared borrows, so it destroys nothing), decided here. The others are pushed on
    // `leaves` from the returned start for the caller to run in its place's form: a Witness leaf its witness at its instance, a None leaf,
    // no answer, a broken contract (Broken at Local's call, Unsited in the solve), and any other Requirement leaf that requirement (Require:
    // a part that is not abstract, `Box<A>`, runs what its witness runs under the premises, 8.6.1, as a Self with an abstract part does; an
    // abstract part of a row's or an atom's an atom for the callers). The parts are collected before any is run, since a part's requirement
    // may compose another shim's.
    private int Leaves(BoundType self, BindingSymbol contract, bool operators, BindingSymbol? definition, Subst? call)
    {
        var start = this.leaves.Count;
        var requirement = contract.Contract!.OwnRequirement()!;
        this.compared.Clear();
        this.parts.Clear();
        this.Meet(self);
        for (var i = 0; i < this.parts.Count; i++)
        {
            var part = this.parts[i];
            if (part.IsAbstract && types.DispatchBounds(definition, requirement, part, contract) == true)
            {
                this.found |= Discharged(bound: true, requirement);
            }
            else if (cases.Forwarded(part, requirement) is { } target)
            {
                this.Meet(target);
            }
            else if (TyCtxt.IsComposite(part))
            {
                for (var c = 0; c < part.Components.Count; c++)
                {
                    this.Meet(part.Components[c]);
                }
            }
            else if (part.IsAbstract && call is not null)
            {
                this.found |= Discharged(bound: false, requirement);
            }
            else if (types.Comparison(contract, part, operators) is { Kind: not ComparisonKind.Builtin } leaf)
            {
                this.leaves.Add(leaf);
            }
        }

        return start;
    }

    private void Meet(BoundType part)
    {
        if (this.compared.Add(part))
        {
            this.parts.Add(part);
        }
    }

    // R4-M6a: what a Drop destroys in the view, by A2's verdict group (MirDropTable: what a group destroys). One only the checks reach runs
    // no destructor, whatever its group (drop elaboration and the destructor rule apply to runtime paths only, SPEC 14.10.3 as R4-M6a reads
    // it), though the check-only statements' own effects count; a runtime Drop without a row (a body over the analyses' arena limit,
    // R4-M15a) destroys its Place's case Type.
    private void Dropped(MirProgram program, MirBody body, int block, long view, BoundType type)
    {
        if (!flow.Runtime(block))
        {
            return;
        }

        var group = program.Drops.Group(body.Ordinal, block, view);
        if (group < 0)
        {
            this.Item(new(type, Drop, null));
            return;
        }

        // Each part the group destroys whole (MirDropTable.Destroyed: a Keep or Flag row's, a part's without a row, a fixed array's
        // run of elements). The items are a set: the walk's order and an array's several Runs of one element Type read alike. An Open
        // level has no drop of its own, an Elide row no step.
        program.Drops.Destroyed(types, body.Ordinal, group, type, cases.View, this.destroyed);
        foreach (var step in this.destroyed)
        {
            if (step.Kind is MirDropStepKind.Whole or MirDropStepKind.Run)
            {
                this.Item(new(step.Type, Drop, null));
            }
        }

        this.destroyed.Clear();
    }

    // SPEC 8.11.3 rule 1: a call the caller's premises bound may destroy each value moved into it.
    private void Given(MirBody body, in MirTerminator terminator)
    {
        foreach (var operand in body.Operands.Slice(terminator.Start, terminator.Count))
        {
            if (operand.Kind == MirOperandKind.Move)
            {
                this.Item(new(cases.TypeOf(operand), Drop, null));
            }
        }
    }

    private void Item(in Atom atom)
    {
        if (atom.Type is null)
        {
            this.found |= Deep; // A published row's parameter past Binding's storage bound (Below).
            return;
        }

        this.writing.Add(atom);
    }

    private void AddEdge(MirBody callee, Subst? subst) => this.writing.Add(new Edge(callee.Ordinal, this.Views(callee, subst), subst));

    // The store of a node's local facts: the library segment's below its node count (R8-L1 M-B1).
    private Locals Of(int node) => node < this.libraryLocals.End ? this.libraryLocals : this.programLocals;

    // Where a node's local facts begin in its store: the previous node's ends there, none for a segment's first node.
    private NodeFacts Start(Locals store, int node) => node == 0 || node == this.libraryLocals.End ? default : store[node - 1];

    // The first node of a body of the last Run's program: its store's, the library's where A2's library store holds the body
    // (MirDropTable.LibraryHolds, the one fact; the driver's library step wrote both).
    private int Base(int body) => (this.program.Drops.LibraryHolds(body) ? this.libraryLocals : this.programLocals).Base(body);

    // The views of a body a call, a destruction or an obligation enters that its substitution selects; none for a body with a finding,
    // which no consumer reads (R5-M183): what rests on it is that finding's dependent (Derived, R4-M10).
    private ulong Views(MirBody body, Subst? subst)
    {
        if (body.HasFinding)
        {
            this.found |= Derived;
            return 0;
        }

        return cases.Views(body, subst);
    }

    /// <summary>An atom of a summary or a local input: a Type and a kind (<see cref="Drop"/>, 1 + a call's receiver,
    /// <see cref="Requires"/> with its requirement and the Contract reference its call recorded, or <see cref="Initializes"/>).</summary>
    /// <param name="Type">The Type; null for an unsited input, a published row's parameter past Binding's storage bound (Below), and
    /// for a slot's initialization. Any other stored atom is sited (Item checks it), so its readers read it as non-null.</param>
    /// <param name="Kind">The kind.</param>
    /// <param name="Requirement">The requirement of a <see cref="Requires"/> atom.</param>
    /// <param name="Contract">The Contract reference the requirement's call recorded (<see cref="MirCallee.Contract"/>; a published row's
    /// requirement's own).</param>
    /// <param name="Call">The call's substitution in the view for a local input whose Self is not abstract (<see cref="TyCtxt.InView"/>): its
    /// Self, the Type, its Contract reference (<see cref="Subst.Declaring"/>) and the requirement's own Types and lengths, at which its
    /// witness runs; null for a summary's atom, whose abstract Self names no conformance, and for a published row's requirement, which has
    /// no own slot. For an <see cref="Initializes"/> atom, its slot (<see cref="TyCtxt.StaticSlot"/>).</param>
    /// <param name="Signature">The signature of a call through its Type (a kind 1 + a receiver; SPEC 8.11.4): the one the call selected
    /// (<see cref="MirCallee"/>'s TypeToken) or a published row's Callable input's (<see cref="TyCtxt.CallsSignature"/>), whose premises'
    /// bounds the call uses on an abstract Type; null for any other kind.</param>
    internal readonly record struct Atom(BoundType? Type, byte Kind, BindingSymbol? Requirement, BindingSymbol? Contract = null, Subst? Call = null, BoundType? Signature = null);

    // A call of a body: the callee's ordinal, the views its substitution selects under the caller's view and the substitution: the call's;
    // the identity (TyCtxt.Identity) for the callee's own Types read in the
    // caller's view (a specialization of the caller's declaration, Local).
    private readonly record struct Edge(int Body, ulong Views, Subst? Subst);

    // A node's entry in its store: its body (an ordinal), the classes of its local facts and the ends of its local inputs, calls and keys in
    // the store.
    private readonly record struct NodeFacts(int Owner, byte Classes, int Items, int Edges, int Keys);

    // A segment's local facts in record order (PLAN G950, the Back's C-378 (1)(a)), data only, so the library segment's are kept while the
    // segment holds: its nodes' entries by node id and its bodies' first nodes by ordinal, each the id or ordinal itself (the
    // program's after the library's, no offset), its nodes' local inputs, calls and keys, and the Fields it numbered (BeginProgram
    // removes the program's numbers).
    private sealed class Locals
    {
        private Atom[] items = [];
        private Edge[] edges = [];
        private int[] keys = [];
        private NodeFacts[] nodes = []; // By node id, its nodes from its first.
        private int[] bases = []; // By body ordinal, the first node of each of its bodies: a node is a body view.

        // The node id after its last node.
        internal int End { get; private set; }

        internal int ItemCount { get; private set; }

        internal int EdgeCount { get; private set; }

        internal int KeyCount { get; private set; }

        internal List<BindingSymbol> Fields { get; } = [];

        internal ReadOnlySpan<Atom> Items => this.items.AsSpan(0, this.ItemCount);

        internal ReadOnlySpan<Edge> Edges => this.edges.AsSpan(0, this.EdgeCount);

        internal ReadOnlySpan<int> Keys => this.keys.AsSpan(0, this.KeyCount);

        // A node's entry.
        internal NodeFacts this[int node] => this.nodes[node];

        // The first node of one of its bodies.
        internal int Base(int body) => this.bases[body];

        // Opens the next node, a body's view: its id, the body's first node for view 0.
        internal int Open(int body, long view)
        {
            var node = this.End++;
            MirDataflow.Grow(ref this.nodes, this.End);
            MirDataflow.Grow(ref this.bases, body + 1);
            if (view == 0)
            {
                this.bases[body] = node;
            }

            return node;
        }

        // Closes a node with its body and its local classes: its inputs, calls and keys are those added since it was opened.
        internal void Close(int node, int body, byte classes)
            => this.nodes[node] = new(body, classes, this.ItemCount, this.EdgeCount, this.KeyCount);

        internal void Add(in Atom item)
        {
            MirDataflow.Grow(ref this.items, this.ItemCount + 1);
            this.items[this.ItemCount++] = item;
        }

        internal void Add(in Edge edge)
        {
            MirDataflow.Grow(ref this.edges, this.EdgeCount + 1);
            this.edges[this.EdgeCount++] = edge;
        }

        internal void AddKey(int key)
        {
            MirDataflow.Grow(ref this.keys, this.KeyCount + 1);
            this.keys[this.KeyCount++] = key;
        }

        // Drops the inputs and calls added past the given counts (a site's, which are not a node's).
        internal void Truncate(int items, int edges) => (this.ItemCount, this.EdgeCount) = (items, edges);

        // Removes its facts, keeping the storage: its next node has the id first.
        internal void Clear(int first)
        {
            this.End = first;
            this.ItemCount = this.EdgeCount = this.KeyCount = 0;
            this.Fields.Clear();
        }
    }

    // The local facts of a location: an environment effect (an access to a mutable static, Console output, an integer made a pointer, a
    // access to an immutable static that is not Transferable) or an Opaque site's unknown effect, a dependent of the error that made it (R4-M10).
    private readonly struct Uses(MirEffects owner, MirBody body) : IMirUses
    {
        public void Operand(in MirOperand operand)
        {
        }

        public void Place(MirPlace place, MirAccess access, MirRefKind kind)
        {
            // An Opaque site's undecided use of an immutable static is a dependent of that site's error (DECISIONS Z17).
            if (place.IsStatic && body.Statics[~place.Root] is var entry && (entry.Mutable || !MirDescriptors.IsUndecided(access)))
            {
                owner.found |= entry.Mutable ? Environment : owner.ImmutableAccess(body.Key.Decl, entry.Type);
            }
        }

        public void Effect(MirEffect effects, int site)
        {
            owner.found |= (effects & (MirEffect.Environment | MirEffect.IntToPointer)) != 0 ? Environment : (byte)0;
            owner.found |= (effects & MirEffect.Unknown) != 0 ? Derived : (byte)0;
            if ((effects & (MirEffect.StaticRead | MirEffect.StaticWrite)) != 0 && body.Statics[site].Mutable)
            {
                owner.AddKey(body.Statics[site].Symbol, (effects & MirEffect.StaticWrite) != 0);
            }
        }
    }
}
