// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Owns a node's row facts in HirTables, read and written by meaning: the base columns' readers and writers, and the accessor and writer of
// each class-dependent plan-row slot, typed by the Koto class whose slot map below names it (R7-Y4).
// Input: a node, and for a write the value Binding decided. Output: the fact the node's row holds; a write stores the value in its row.
// Invariants: a read never gives a node an id and reads a node without one as the default row; a write gives it one (Of, PlanFor). A
// class-dependent slot (PlanRow's Plan, Second, Mode and Flag) means what its Koto class's map says, so outside HirTables it is read and
// written only through its accessor and writer here, each holding the slot and PlanFor's `written` rule once. A single-meaning field
// (PlanRow's Formatting, Folded, Adjust, DiscardedType, KeptAdjust, KeptInput and KeptCopy) needs no map and is read as
// `PlanOf(node).Field`; Formatting(node) reads the formatting plan only while it is active in this pass.
// Must not: decide a fact (Binding decides it; a writer stores it), keep a second accessor or writer for one slot, or read a slot by a
// class its map does not name.
//
// The class-dependent slots by Koto class:
// - FunctionKoto, a closure literal: Plan, its ClosureDef (ClosureStorage; ClosureDef.Of publishes it); an accessor's execution view
//   (Binding.AccessorFunction): Second, its BoundAccessor.
// - BinaryKoto, an arithmetic operator: Plan, its BoundArithmetic; a comparison: Second, its library call, and Flag, whether that call is
//   active; a write (`=` or an update): Mode, its undecided placement (UndecidedPlacement); an `=`: Flag, its HolderWrite.
// - IdentifierNameKoto and MemberAccessKoto, a name of a static with a slot per occurrence of its container: Plan, that occurrence
//   (StaticOwner). MemberAccessKoto: Mode, whether it is a direct storage access.
// - IndexKoto: Mode, its selection (Selection: 0 index, 1 indexUniq, 2 by case), whose decider Type is Plan in Mode 2 (CaseDecider).
// - ConversionKoto: Mode, its ConversionBinding; Second, an object creation's call; Plan, its explicit adaptation; Flag, its HolderWrite.
//   A Pattern's Binding (SyntaxFormKoto): Flag, its HolderWrite.
// - IsKoto: Plan, its BoundConstraint; Second, the box of its runtime test; a conformance clause: Flag, its own verdict failed
//   (ClauseFailed), read by Binding.CheckConformance's guard.
// - UnaryKoto, an arithmetic operator: Plan, its BoundArithmetic. InvocationKoto: Plan, its CallPlan; a Case construction: Flag, its
//   HolderWrite. ArrayLiteralKoto: Plan, its fill length. PropertyKoto: Flag, its HolderWrite.
// - ForKoto: Mode, its Subject mode; Second, its user protocol entry; Plan, its BoundIteration.
// - JumpKoto: Plan, its target row. DiscardKoto: Flag, whether it destroys in place. TryKoto: Plan, its TryPlan.
// - BaseReferenceKoto: Plan, its BoundMemberPath, the base clause its member's lookup starts at (Binding.BindBaseReference).

using System.Runtime.CompilerServices;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

internal partial struct HirTables
{
    internal static BindingState State(Koto node) => node.SyntaxOwner is { } table ? In(table).States[node.SyntaxId] : default;

    internal static void WriteState(Koto node, BindingState state) => Of(node).States[node.SyntaxId] = state;

    internal static object? Meaning(Koto node) => node.SyntaxOwner is { } table ? In(table).Meanings[node.SyntaxId] : null;

    // The Meanings column's one writer: the slot as a whole, a Type, an Origin or null, so a snapshot never clears one meaning through the other.
    internal static void WriteMeaning(Koto node, object? meaning) => Of(node).Meanings[node.SyntaxId] = meaning;

    // The node's resolved Type: its Meaning when that is a Type, else null (an Origin, an unresolved node).
    internal static BoundType? TypeOf(Koto node) => Meaning(node) as BoundType;

    internal static BindingSymbol? Symbol(Koto node) => node.SyntaxOwner is { } table ? In(table).Symbols[node.SyntaxId] : null;

    internal static PathEnd LookupOf(Koto node) => node.SyntaxOwner is { } table ? In(table).Lookups[node.SyntaxId] : default;

    // The Symbols column's one writer and its contract (R7-N1e2-1R): a use whose published lookup selected keeps its selection
    // (Binding.NamePath), so a later write must be equal; and no node's entry is a bound Contract reference, which is a use's Type
    // (Binding.CompleteQualifier, SPEC 8.6.1, 9.7.1). Another meaning is written where it belongs, never over a selection.
    internal static void WriteSymbol(Koto node, BindingSymbol? symbol)
    {
        ref var hir = ref Of(node);
        if ((hir.Lookups[node.SyntaxId] == PathEnd.Selected && !ReferenceEquals(hir.Symbols[node.SyntaxId], symbol)) ||
            (symbol is { Declaration: ContractKoto, Type: { } bound } && !ReferenceEquals(bound.Symbol, symbol)))
        {
            throw new InvalidOperationException($"`{node}` held {hir.Symbols[node.SyntaxId]}, then was written {symbol} (InternalInvariant; R7-N1e2-1R).");
        }

        hir.Symbols[node.SyntaxId] = symbol;
    }

    internal static BoundType? ErasedType(Koto node) => node.SyntaxOwner is { } table ? In(table).ErasedTypes[node.SyntaxId] : null;

    internal static void WriteErasedType(Koto node, BoundType? type) => Of(node).ErasedTypes[node.SyntaxId] = type;

    // The formatting plan active in this pass, null when the node has none or an earlier pass's (ResetRow clears Active).
    internal static BoundFormatting? Formatting(Koto node) => PlanOf(node).Formatting is { Active: true } plan ? plan : null;

    internal static ClosureDef? ClosureStorage(FunctionKoto literal) => PlanOf(literal).Plan as ClosureDef;

    internal static void WriteClosureStorage(FunctionKoto literal, ClosureDef? plan) => PlanFor(literal, plan is not null).Plan = plan;

    // The view is outside the tree, so no pass resets its row; a renumbering keeps it with its plan row (SyntaxTable.Number).
    internal static BoundAccessor? Accessor(FunctionKoto view) => PlanOf(view).Second as BoundAccessor;

    internal static void WriteAccessor(FunctionKoto view, BoundAccessor accessor) => PlanFor(view, written: true).Second = accessor;

    internal static BoundArithmetic? ArithmeticStorage(BinaryKoto operation) => PlanOf(operation).Plan as BoundArithmetic;

    internal static void WriteArithmeticStorage(BinaryKoto operation, BoundArithmetic? plan) => PlanFor(operation, plan is not null).Plan = plan;

    internal static BoundArithmetic? ArithmeticStorage(UnaryKoto operation) => PlanOf(operation).Plan as BoundArithmetic;

    internal static void WriteArithmeticStorage(UnaryKoto operation, BoundArithmetic? plan) => PlanFor(operation, plan is not null).Plan = plan;

    internal static InvocationKoto? ComparisonStorage(BinaryKoto comparison) => PlanOf(comparison).Second as InvocationKoto;

    internal static void WriteComparisonStorage(BinaryKoto comparison, InvocationKoto? call) => PlanFor(comparison, call is not null).Second = call;

    internal static bool ComparisonActive(BinaryKoto comparison) => Parser.IsComparison(comparison.Akind) && PlanOf(comparison).Flag;

    // The writer takes its reader's class guard: ComparisonActive on another operator's Flag (an `=`'s HolderWrite) is a broken contract.
    internal static void WriteComparisonActive(BinaryKoto comparison, bool active)
        => PlanFor(Parser.IsComparison(comparison.Akind) ? comparison : throw new InvalidOperationException($"`{comparison}` is no comparison (InternalInvariant; R7-M195)."), active).Flag = active;

    internal static bool IsDirectStorage(MemberAccessKoto access) => PlanOf(access).Mode != 0;

    internal static void WriteIsDirectStorage(MemberAccessKoto access, bool direct) => PlanFor(access, direct).Mode = direct ? (byte)1 : (byte)0;

    // A user index's selection, its row's Mode (Binding.SelectionMode): 0 index, 1 indexUniq, 2 by case.
    internal static byte Selection(IndexKoto index) => PlanOf(index).Mode;

    // The HIR publisher's write of a user index's selection, with the decider Type of a selection by case (CaseDecider), else null.
    internal static void WriteSelection(IndexKoto index, byte mode, BoundType? decider)
    {
        ref var row = ref PlanFor(index, mode != 0);
        (row.Mode, row.Plan) = (mode, decider);
    }

    /// <summary>Gets the decider of a node whose acquisition is by case, through which consumers read either stored decider (the HIR
    /// publisher, which writes the index's row and walks an invocation's calls, and HasFacts read the stored members); null for any other
    /// node.
    /// <list type="bullet">
    /// <item>A published user index whose selection is by case (SPEC 4.7.1 step 3, 8.14, 13.5.5; R7 plan Z23): its plan row's Mode 2,
    /// which the HIR publisher writes where the element's use needs exclusive capability only in the admitted cases where a standing take
    /// Reborrows and <c>indexUniq</c> is bound, with the Type of the Place whose take is by case (the element's, or a Field's or Tuple
    /// element's below it) in the row's Plan. In each admitted case the selection is <c>indexUniq</c> where that Type's case Type is an
    /// exclusive reference or object view (the case in which the take Reborrows) and <c>index</c> otherwise; the index's ExpansionPlan
    /// names both calls, and both calls' inputs are published, a receiver's two takes in its two rows (DECISIONS R4-M145). A selection that
    /// is one call in every case (Mode 0 <c>index</c>, Mode 1 <c>indexUniq</c>) has none; no reader reads Mode 2 otherwise.</item>
    /// <item>A value call whose Closure receiver is by case (SPEC 7.7.3, 8.15.2; PLAN G13): its CallPlan's
    /// <see cref="CallPlan.CaseDecider"/>, the callee's Closure Type. In each admitted case the call acquires the callee exclusively
    /// (<see cref="CallPlan.ReceiverOperation"/>, the column's take) where that Type's case receiver is Exclusive and shared
    /// (<see cref="CallPlan.SharedReceiver"/>, the plan row's take) otherwise. No invocation Mode is written.</item>
    /// </list></summary>
    /// <param name="binding">The reader's Binding, whose current pass's calls are read (<see cref="CallPlan.Of"/>).</param>
    /// <param name="node">An index expression or an invocation.</param>
    /// <returns>The decider, or null.</returns>
    internal static BoundType? CaseDecider(Binding binding, Koto node) => node switch
    {
        IndexKoto => PlanOf(node) is { Mode: 2, Plan: BoundType decider } ? decider : null,
        InvocationKoto => CallPlan.Of(binding, node)?.CaseDecider,
        _ => null,
    };

    /// <summary>Gets whether a write admitted over a typed target places a value Binding did not decide (SPEC 13.7.1, 23.1.2; DECISIONS
    /// R5-M195): its plan row's Mode, which Binding writes where BindBinary's one destination check admitted the write
    /// (Binding.SetUndecidedPlacement), read with the write's final facts (Binding.Undecided), so a failure recorded after its binding is
    /// read too. Such an <c>=</c> keeps its write and places its Right, published as the Error (Binding.MisfitWrite); such an update
    /// (SPEC 13.7.2; DECISIONS R7-M190) keeps its CompoundAssign and places a computed value derived from its rest (MirBuilder.Update).
    /// Either is a failure fact (Binding.FailureFact).</summary>
    /// <param name="binding">The reader's Binding, whose current pass's failures are read (<see cref="Binding.RecordedFailure"/>).</param>
    /// <param name="node">A node.</param>
    /// <returns>Whether it is such a write.</returns>
    internal static bool UndecidedPlacement(Binding binding, Koto node)
        => node is BinaryKoto { Akind: >= KotoKind.Equals and <= KotoKind.GreaterThanGreaterThanEquals } write && PlanOf(node).Mode != 0 &&
            binding.Undecided(write);

    internal static void WriteUndecidedPlacement(BinaryKoto write, bool undecided) => PlanFor(write, undecided).Mode = undecided ? (byte)1 : (byte)0;

    /// <summary>Gets whether a write puts a pointer in an owning raw layer, or an exclusive borrow lends its Place (SPEC 5.7 Writing a Field;
    /// DECISIONS R7-M195): the plan row's Flag of an <c>=</c>, a Case construction, a Field declaration, a conversion or a Pattern's Binding,
    /// which Binding writes at each binding of the form, false, and at each judgment, true or false (Binding.JudgeHolderWrite,
    /// Binding.JudgeHolderBorrow), and the unsafe-context rule reads (Binding.RequiresUnsafe).</summary>
    /// <param name="node">A node.</param>
    /// <returns>Whether it is such a write or borrow.</returns>
    internal static bool HolderWrite(Koto node) => IsHolderWriteClass(node) && PlanOf(node).Flag;

    // The writer takes its reader's class guard: HolderWrite on any other class is a broken contract.
    internal static void WriteHolderWrite(Koto write, bool value)
        => PlanFor(IsHolderWriteClass(write) ? write : throw new InvalidOperationException($"`{write}` holds no HolderWrite (InternalInvariant; R7-M195)."), value).Flag = value;

    /// <summary>Gets a conversion's kind, which its row's Mode holds (DECISIONS R5-M193).</summary>
    /// <param name="conversion">The conversion.</param>
    /// <returns>Its kind, None before Binding selected one.</returns>
    internal static ConversionBinding Conversion(ConversionKoto conversion) => (ConversionBinding)PlanOf(conversion).Mode;

    internal static void WriteConversion(ConversionKoto conversion, ConversionBinding kind) => PlanFor(conversion, kind != ConversionBinding.None).Mode = (byte)kind;

    internal static InvocationKoto? CreationStorage(ConversionKoto conversion) => PlanOf(conversion).Second as InvocationKoto;

    internal static void WriteCreationStorage(ConversionKoto conversion, InvocationKoto? call) => PlanFor(conversion, call is not null).Second = call;

    internal static ExplicitAdaptationPlan? AdaptationStorage(ConversionKoto conversion) => PlanOf(conversion).Plan as ExplicitAdaptationPlan;

    internal static void WriteAdaptationStorage(ConversionKoto conversion, ExplicitAdaptationPlan? plan) => PlanFor(conversion, plan is not null).Plan = plan;

    internal static BoundConstraint? Constraint(IsKoto test) => PlanOf(test).Plan as BoundConstraint;

    internal static void WriteConstraint(IsKoto test, BoundConstraint? constraint) => PlanFor(test, constraint is not null).Plan = constraint;

    // SPEC 8.6, 23.1.2 (G1141-B2): a conformance clause's own verdict failed in this pass, written only where the clause's own record is
    // and cleared at the clause's registration (Binding.RegisterConformances, RegisterConditionalConformance); the plan row outlives the pass.
    internal static bool ClauseFailed(IsKoto clause) => PlanOf(clause).Flag;

    internal static void WriteClauseFailed(IsKoto clause, bool failed) => PlanFor(clause, failed).Flag = failed;

    internal static BoundRuntimeTypeTest? RuntimeTest(IsKoto test) => (PlanOf(test).Second as StrongBox<BoundRuntimeTypeTest?>)?.Value;

    internal static void WriteRuntimeTest(IsKoto test, BoundRuntimeTypeTest? runtimeTest)
    {
        // The test is a value; one box per node keeps rebinding free of allocation.
        ref var row = ref PlanFor(test, runtimeTest is not null);
        if (row.Second is StrongBox<BoundRuntimeTypeTest?> box)
        {
            box.Value = runtimeTest;
        }
        else if (runtimeTest is not null)
        {
            row.Second = new StrongBox<BoundRuntimeTypeTest?>(runtimeTest);
        }
    }

    internal static BoundLength? FillCount(ArrayLiteralKoto literal) => PlanOf(literal).Plan as BoundLength;

    internal static void WriteFillCount(ArrayLiteralKoto literal, BoundLength? length) => PlanFor(literal, length is not null).Plan = length;

    internal static SubjectMode Mode(ForKoto loop) => (SubjectMode)PlanOf(loop).Mode;

    internal static void WriteMode(ForKoto loop, SubjectMode mode) => PlanFor(loop, mode != SubjectMode.Shared).Mode = (byte)mode;

    internal static InvocationKoto? EntryCall(ForKoto loop) => PlanOf(loop).Second as InvocationKoto;

    internal static void WriteEntryCall(ForKoto loop, InvocationKoto? entry) => PlanFor(loop, entry is not null).Second = entry;

    internal static BoundIteration? Iteration(ForKoto loop) => PlanOf(loop).Plan as BoundIteration;

    internal static void WriteIteration(ForKoto loop, BoundIteration? plan) => PlanFor(loop, plan is not null).Plan = plan;

    internal static CallPlan? CallStorage(InvocationKoto call) => PlanOf(call).Plan as CallPlan;

    internal static void WriteCallStorage(InvocationKoto call, CallPlan? plan) => PlanFor(call, plan is not null).Plan = plan;

    // The construct a jump goes to, its target row (Binding.BindTransferTarget; DECISIONS BU-101): null where the jump is invalid.
    internal static Koto? JumpTarget(JumpKoto jump) => PlanOf(jump).Plan as Koto;

    internal static void WriteJumpTarget(JumpKoto jump, Koto? target) => PlanFor(jump, target is not null).Plan = target;

    // A try's plan (Binding.BindTry, SPEC 17.3): reused across rebinds, so a warm Bind allocates none.
    internal static TryPlan? TryPlanOf(TryKoto attempt) => PlanOf(attempt).Plan as TryPlan;

    internal static void WriteTryPlan(TryKoto attempt, TryPlan plan) => PlanFor(attempt, written: true).Plan = plan;

    /// <summary>Gets whether an explicit discard destroys its operand's Place in place, transferring nothing (SPEC 14.2.4, 5.2.3): its
    /// operand is a Transfer whose Take OffersTake allowed through its raw branch (Binding.IsRawPlace; Binding.DestroysInPlace),
    /// the discard's plan row Flag.</summary>
    /// <param name="discard">The explicit discard.</param>
    /// <returns>Whether it destroys in place, transferring nothing.</returns>
    internal static bool DestroysInPlace(DiscardKoto discard) => PlanOf(discard).Flag;

    internal static void WriteDestroysInPlace(DiscardKoto discard, bool inPlace) => PlanFor(discard, inPlace).Flag = inPlace;

    /// <summary>Gets the occurrence of the container that a static's name selects its slot in (SPEC 22.4.4), with its Origins, at a name of
    /// the static or an accessor's storage of it: the group at its enclosing Type arguments.</summary>
    /// <param name="name">The name.</param>
    /// <returns>The occurrence; null for a static with one slot (<see cref="TyCtxt.Instantiates"/>), another name and one Binding gave no
    /// container.</returns>
    internal static BoundType? StaticOwner(Koto name) => name is IdentifierNameKoto or MemberAccessKoto ? PlanOf(name).Plan as BoundType : null;

    internal static void WriteStaticOwner(Koto name, BoundType? owner) => PlanFor(name, owner is not null).Plan = owner;

    internal static BoundMemberPath? BasePath(BaseReferenceKoto reference) => PlanOf(reference).Plan as BoundMemberPath;

    internal static void WriteBasePath(BaseReferenceKoto reference, BoundMemberPath? path) => PlanFor(reference, path is not null).Plan = path;

    // The classes whose plan row's Flag the slot map names HolderWrite: an `=`, an invocation (a Case construction), a Field, a
    // conversion and a Pattern's Binding.
    private static bool IsHolderWriteClass(Koto node)
        => node is BinaryKoto { Akind: KotoKind.Equals } or InvocationKoto or PropertyKoto or ConversionKoto or SyntaxFormKoto { Akind: KotoKind.BindingPattern };
}
