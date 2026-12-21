// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Owns the interpretation of MIR operations, their accesses and successor enumeration.
// Input: closed MIR kinds and indexed body records. Output: descriptor rows and MirUses walks.
// Validator and analyses share these rows; operand/effect meaning is decided once, and a view's uses report each Adapt as its case
// selects it.
// Must not add per-consumer copies of access or control-flow classification.

#pragma warning disable SA1402 // The descriptor table, its flags and the use enumeration belong together.

namespace Kimi.Compiler.Mir;

/// <summary>How a statement, rvalue, terminator, operand or projection uses a Place (plan 5.5).</summary>
[Flags]
internal enum MirAccess : ushort
{
    None = 0,
    Reads = 1 << 0, // A Copy, FakeRead, Discriminant or Len, or an index local.
    Writes = 1 << 1, // An Assign's or a returning Call's destination.
    Moves = 1 << 2, // A Move operand, or local 0 at a Return.
    Borrows = 1 << 3, // A Ref, of its MirRefKind.
    Defines = 1 << 4, // The Place is initialized afterwards.
    Kills = 1 << 5, // StorageLive and StorageDead end a local's value and Loans; EndBorrow ends the Loans a reference local holds.
    DropUse = 1 << 6, // A Drop destroys the value.
    CaseDependent = 1 << 7, // A pair binder's Semantics case decides the operation: a PairAcquire, a Place through a PairLayer, an Adapt's payload.
}

/// <summary>An effect of a location, the local facts of the effect summary (plan 5.5, SPEC 8.11.2).</summary>
[Flags]
internal enum MirEffect : ushort
{
    None = 0,
    StaticRead = 1 << 0, // A static read or shared-borrowed.
    StaticWrite = 1 << 1, // A static written, moved, destroyed or exclusively borrowed.
    StaticInit = 1 << 2, // staticEnsure: the static's first-access initialization, an edge to its StaticInit body.
    RawStaticRead = 1 << 3, // An immutable static whose value holds a raw pointer, an rc handle or a Weak of one, read.
    IntToPointer = 1 << 4,
    Environment = 1 << 5, // State outside the program.
    Abort = 1 << 6, // A failed check or an abort.
    Allocation = 1 << 7,
    Unknown = 1 << 8, // An Opaque value, caused by its site.
}

/// <summary>A row of the descriptor table: the access a kind makes, its effects, and for an intrinsic its arity (-1: the declaration
/// gives the call's shape: the validator checks the call's count against it) and the operand the builder adds beyond its declaration
/// whose value its result retains (<see cref="RetentionKind.Value"/>; -1: none; A3 E14), which the declaration's retention does not cover.
/// A kind without a row is not <see cref="Defined"/>. A column that only some rows of a family set is named at its row.</summary>
internal readonly record struct MirDescriptor(bool Defined, MirAccess Access, MirEffect Effects, sbyte Arity, sbyte Retained)
{
    /// <summary>Gets a value indicating whether an rvalue of the kind has a Place (<see cref="MirRvalue.Place"/>), which its access is to:
    /// a Ref's, Discriminant's, Len's or Storage's Place or an Adapt's payload. An Opaque's access is to its site's roots.</summary>
    internal bool HasPlace { get; init; }

    /// <summary>Gets a value indicating whether the intrinsic diverges: its Call has no target (<see cref="MirValidator"/>).</summary>
    internal bool Diverges { get; init; }
}

/// <summary>A position in a body: the statement at an index of a block, or its terminator at the index after the last statement.</summary>
internal readonly record struct MirLocation(int Block, int Index);

/// <summary>What the walks of <see cref="MirUses"/> report.</summary>
internal interface IMirUses
{
    /// <summary>An operand the location evaluates, reported before the Place it names.</summary>
    /// <param name="operand">The operand.</param>
    void Operand(in MirOperand operand);

    /// <summary>A Place the location uses, an index local of a Place included.</summary>
    /// <param name="place">The Place.</param>
    /// <param name="access">Its access, CaseDependent through a PairLayer.</param>
    /// <param name="kind">A borrow's kind.</param>
    void Place(MirPlace place, MirAccess access, MirRefKind kind);

    /// <summary>Effects of the location.</summary>
    /// <param name="effects">The effects.</param>
    /// <param name="site">The Opaque site of an Unknown effect, the static's index in <see cref="MirBody.Statics"/> of a static
    /// effect, else -1.</param>
    void Effect(MirEffect effects, int site);
}

/// <summary>The descriptor table (plan 5.4): one row per statement, rvalue, aggregate, terminator, operand, projection and intrinsic kind. The analyses
/// enumerate operands and effects through it (<see cref="MirUses"/>), and <see cref="MirValidator"/> rejects a kind without a row.</summary>
internal static class MirDescriptors
{
    internal static MirDescriptor Of(MirStatementKind kind) => kind switch
    {
        MirStatementKind.Assign => Row(MirAccess.Writes | MirAccess.Defines, effects: MirEffect.None),
        MirStatementKind.StorageLive => Row(MirAccess.Kills, effects: MirEffect.None),
        MirStatementKind.StorageDead => Row(MirAccess.Kills, effects: MirEffect.None),
        MirStatementKind.EndBorrow => Row(MirAccess.Kills, effects: MirEffect.None),
        MirStatementKind.FakeRead => Row(MirAccess.Reads, effects: MirEffect.None),
        _ => default,
    };

    // The access to the rvalue's Place where its kind has one (HasPlace): a Ref's, Discriminant's, Len's or Storage's, or an Adapt's
    // payload; an Opaque's is to its site's uses, each undecided, which the replaced syntax may have read, written or borrowed. An operator
    // or a checked Cast aborts unless Proven; an Adapt may create an object, whose allocation may Abort (SPEC 22.5.1); an aggregate's
    // effects are its kind's row's.
    internal static MirDescriptor Of(MirRvalueKind kind) => kind switch
    {
        MirRvalueKind.Use => Row(MirAccess.None, effects: MirEffect.None),
        MirRvalueKind.Aggregate => Row(MirAccess.None, effects: MirEffect.None),
        MirRvalueKind.Ref => Row(MirAccess.Borrows, effects: MirEffect.None) with { HasPlace = true },
        MirRvalueKind.BinaryOp => Row(MirAccess.None, MirEffect.Abort),
        MirRvalueKind.UnaryOp => Row(MirAccess.None, MirEffect.Abort),
        MirRvalueKind.Cast => Row(MirAccess.None, MirEffect.Abort),
        MirRvalueKind.Discriminant => Row(MirAccess.Reads, effects: MirEffect.None) with { HasPlace = true },
        MirRvalueKind.Len => Row(MirAccess.Reads, effects: MirEffect.None) with { HasPlace = true },
        MirRvalueKind.Storage => Row(MirAccess.Borrows, effects: MirEffect.None) with { HasPlace = true }, // A raw borrow; no bounds check, no abort.
        MirRvalueKind.Opaque => Row(MirAccess.Reads | MirAccess.Writes | MirAccess.Borrows, MirEffect.Unknown),
        MirRvalueKind.Adapt => Row(MirAccess.CaseDependent, MirEffect.Allocation | MirEffect.Abort) with { HasPlace = true },
        _ => default,
    };

    // The effects of an aggregate of at least one operand, by its kind (DECISIONS R5-M129): an Array's buffer allocated for its elements,
    // which may Abort (SPEC 4.9.5, 22.5.1); every other aggregate is placed in the Place's own storage.
    internal static MirDescriptor Of(MirAggregateKind kind) => kind switch
    {
        MirAggregateKind.Tuple => Row(MirAccess.None, effects: MirEffect.None),
        MirAggregateKind.Adt => Row(MirAccess.None, effects: MirEffect.None),
        MirAggregateKind.FixedArray => Row(MirAccess.None, effects: MirEffect.None),
        MirAggregateKind.Closure => Row(MirAccess.None, effects: MirEffect.None),
        MirAggregateKind.Fill => Row(MirAccess.None, effects: MirEffect.None),
        MirAggregateKind.Array => Row(MirAccess.None, MirEffect.Allocation | MirEffect.Abort),
        _ => default,
    };

    // The access to a Call's destination, the dropped Place or local 0 at a Return; a SwitchInt's operand and a Call's arguments have their
    // operand rows, and a Call's effects are its intrinsic's or its callee's summary.
    internal static MirDescriptor Of(MirTerminatorKind kind) => kind switch
    {
        MirTerminatorKind.Goto => Row(MirAccess.None, effects: MirEffect.None),
        MirTerminatorKind.SwitchInt => Row(MirAccess.None, effects: MirEffect.None),
        MirTerminatorKind.CaseSwitch => Row(MirAccess.None, effects: MirEffect.None),
        MirTerminatorKind.Unreachable => Row(MirAccess.None, effects: MirEffect.None),
        MirTerminatorKind.Call => Row(MirAccess.Writes | MirAccess.Defines, effects: MirEffect.None),
        MirTerminatorKind.Drop => Row(MirAccess.DropUse, effects: MirEffect.None),
        MirTerminatorKind.Return => Row(MirAccess.Moves, effects: MirEffect.None),
        _ => default,
    };

    internal static MirDescriptor Of(MirOperandKind kind) => kind switch
    {
        MirOperandKind.Copy => Row(MirAccess.Reads, effects: MirEffect.None),
        MirOperandKind.Move => Row(MirAccess.Moves, effects: MirEffect.None),
        MirOperandKind.PairAcquire => Row(MirAccess.Reads | MirAccess.CaseDependent, effects: MirEffect.None),
        MirOperandKind.Const => Row(MirAccess.None, effects: MirEffect.None),
        _ => default,
    };

    // Index reads its local and aborts out of bounds; PairLayer makes the use case-dependent.
    internal static MirDescriptor Of(MirProjectionKind kind) => kind switch
    {
        MirProjectionKind.Deref => Row(MirAccess.None, effects: MirEffect.None),
        MirProjectionKind.Field => Row(MirAccess.None, effects: MirEffect.None),
        MirProjectionKind.Base => Row(MirAccess.None, effects: MirEffect.None),
        MirProjectionKind.ConstIndex => Row(MirAccess.None, effects: MirEffect.None),
        MirProjectionKind.Downcast => Row(MirAccess.None, effects: MirEffect.None),
        MirProjectionKind.Index => Row(MirAccess.Reads, MirEffect.Abort),
        MirProjectionKind.PairLayer => Row(MirAccess.CaseDependent, effects: MirEffect.None),
        _ => default,
    };

    // The intrinsic table's rows (plan 5.8): arguments as the library declares them, then those the builder adds: Fail's SPEC 22.5.2
    // code as a string constant and RawSlice's backing (DECISIONS R4-M40), which its result retains (A3 E14, R4-M63). Effects: its
    // lowering's (IntrinsicRows), Abort where that may Abort with a SPEC 22.5.2 code, an allocation's included (the Array aggregate's,
    // R5-M129); a destruction's are A4's (DestroyValues), and a test routine's harness failure (exit 125) is no Abort.
    internal static MirDescriptor Of(IntrinsicId id) => id switch
    {
        IntrinsicId.RawAllocate => Intrinsic(MirEffect.Allocation | MirEffect.Abort, 1), // A negative count, the byte size, the allocation.
        IntrinsicId.RawRelease => Intrinsic(MirEffect.Allocation | MirEffect.Abort, 1), // A failed free (KIMI_E_FREE).
        IntrinsicId.TryAllocateBytes => Intrinsic(MirEffect.Allocation, 1), // Null wherever Alloc would Abort.
        IntrinsicId.MakeObj => Intrinsic(MirEffect.Allocation | MirEffect.Abort, 1),
        IntrinsicId.MakeRc => Intrinsic(MirEffect.Allocation | MirEffect.Abort, 1),
        IntrinsicId.MakeArc => Intrinsic(MirEffect.Allocation | MirEffect.Abort, 1),
        IntrinsicId.RawInitialize => Intrinsic(MirEffect.None, 2),
        IntrinsicId.VolatileRead => Intrinsic(MirEffect.None, 1), // Raw accesses through its arguments (SPEC 8.11.2), as RawInitialize's.
        IntrinsicId.VolatileWrite => Intrinsic(MirEffect.None, 2),
        IntrinsicId.RawSlice => Intrinsic(MirEffect.None, 3) with { Retained = 2 }, // The storage, the length and the backing (DECISIONS R4-M40).
        IntrinsicId.MoveBytes => Intrinsic(MirEffect.None, 3),
        IntrinsicId.Stride => Intrinsic(MirEffect.None, 0),
        IntrinsicId.ReserveDispatch => Intrinsic(MirEffect.None, 0), // The code address of its Type argument's reserve witness.
        IntrinsicId.Clone => Intrinsic(MirEffect.Abort, 1), // A count at its maximum (KIMI_E_REF_COUNT).
        IntrinsicId.TypeTest => Intrinsic(MirEffect.None, 2), // The payload's shared view and the target Type's token (SPEC 13.6.4).
        IntrinsicId.DestroyValues => Intrinsic(MirEffect.None, 2), // The storage and the count; A4 reads its destruction (MirEffects).
        // The bits, the width flag and the destination, the one operand written, through its `uniq` borrow (R8-S2c).
        IntrinsicId.FormatFloat => Intrinsic(MirEffect.None, 3),
        IntrinsicId.ErasedReserve => Intrinsic(MirEffect.None, 2), // The adapter and the minimum; A4 reads the kind's Inputs.
        // The value and the destination, the one operand written, through its `uniq` borrow (R8-S2b2); the routine neither allocates nor
        // Aborts.
        IntrinsicId.FormatInteger128 => Intrinsic(MirEffect.None, 2),
        IntrinsicId.Abort => Intrinsic(MirEffect.Abort, 1) with { Diverges = true },
        IntrinsicId.Fail => Intrinsic(MirEffect.Abort, 1) with { Diverges = true },
        IntrinsicId.TestRequireAbort => Intrinsic(MirEffect.Abort, 2) with { Diverges = true }, // The issue and the site's location.
        IntrinsicId.WriteStdout => Intrinsic(MirEffect.Environment | MirEffect.Abort, 2), // The bytes and their length (R8-W1c-3); KIMI_E_STDOUT.
        IntrinsicId.TestMessage => Intrinsic(MirEffect.Environment, 2), // The issue and a shared view of the message.
        IntrinsicId.TestRecordValue => Intrinsic(MirEffect.Environment, 2), // The side and the Scalar value (F8b).
        IntrinsicId.TestObserve => Intrinsic(MirEffect.Environment, 2), // The condition and the site's id (plan 5.6.7).
        IntrinsicId.TestTempDirectory => Intrinsic(MirEffect.Environment | MirEffect.Allocation, 0), // The path's copy on the heap.
        IntrinsicId.MonotonicClock => Intrinsic(MirEffect.Environment, 0), // A platform read, no Abort: Time.readCounter raises clockFailure.
        // Every row accesses processor state (IMPL 21.6; SPEC 8.11.2); the declaration gives the call's shape.
        IntrinsicId.Instruction => Intrinsic(MirEffect.Environment, -1),
        // Returns a code address and runs nothing, as ReserveDispatch's; the declaration gives the call's shape.
        IntrinsicId.InterruptEntry => Intrinsic(MirEffect.None, -1),
        IntrinsicId.StaticEnsure => Intrinsic(MirEffect.StaticInit | MirEffect.Abort, 1), // The static's slot (plan 5.6.6).
        _ => default,
    };

    /// <summary>Gets whether an access a walk reports is an Opaque site's undecided use's (G191 N1, DECISIONS Z17): only the Opaque row's
    /// access carries Reads with Writes, so the predicate is that row's access, which the validator's rules and A5's accesses read.</summary>
    /// <param name="access">The access <see cref="MirUses"/> reports.</param>
    /// <returns>Whether it is an Opaque site's undecided use's.</returns>
    internal static bool IsUndecided(MirAccess access) => (access & (MirAccess.Reads | MirAccess.Writes)) == (MirAccess.Reads | MirAccess.Writes);

    /// <summary>Gets the Place a reader judges an access at (DECISIONS Z17): an undecided use's root, since it stands for whatever its
    /// replaced syntax may access within that root (R4-M10), and any other access's own Place. A1 alone reads an undecided use at its
    /// Place, which asks only whether the part is usable; a reader that judges a write, a borrow or a layer reads
    /// this.</summary>
    /// <param name="place">The Place <see cref="MirUses"/> reports.</param>
    /// <param name="access">Its access.</param>
    /// <returns>The Place judged.</returns>
    internal static MirPlace Judged(MirPlace place, MirAccess access) => IsUndecided(access) ? new(place.Root) : place;

    // Each family's rows state the columns every row of the family has: a kind's its access and effects, an intrinsic's its effects and
    // arity (it accesses no Place itself: its arguments have their operand rows). A column only some rows set (HasPlace, Diverges,
    // Retained) is named at its row, so a new column adds no parameter.
    private static MirDescriptor Row(MirAccess access, MirEffect effects) => new(Defined: true, access, effects, Arity: -1, Retained: -1);

    private static MirDescriptor Intrinsic(MirEffect effects, sbyte arity) => new(Defined: true, MirAccess.None, effects, arity, Retained: -1);
}

/// <summary>The one enumeration of what a location reads, writes, moves, borrows, defines, kills and destroys, and of its effects, by the
/// descriptor rows, of a body or, under a Semantics case view (<see cref="MirCases"/>), with each Adapt as its case selects it; the
/// validator and the analyses share it, and a struct visitor makes it allocate nothing.</summary>
internal static class MirUses
{
    /// <summary>Reports the operands, Places and effects of a location: a statement's rvalue before its Place, a terminator's operands
    /// before its destination, which a diverging Call does not write. An Adapt reports its operands, its acquired Place and its payload as
    /// case-dependent, and the allocation of an object it may create.</summary>
    /// <typeparam name="TVisitor">The visitor's struct type.</typeparam>
    /// <param name="body">The body.</param>
    /// <param name="location">The location.</param>
    /// <param name="visitor">The visitor.</param>
    internal static void ForEach<TVisitor>(MirBody body, MirLocation location, ref TVisitor visitor)
        where TVisitor : struct, IMirUses => Walk(body, null, location, ref visitor);

    /// <summary>Reports a location of the selected body as the other overload does, under the selected view: an Adapt as the rvalue its case
    /// selects (<see cref="MirCases.Adapt"/>), an object creation with its allocation.</summary>
    /// <typeparam name="TVisitor">The visitor's struct type.</typeparam>
    /// <param name="view">The Semantics case views, a view of the body selected.</param>
    /// <param name="location">The location.</param>
    /// <param name="visitor">The visitor.</param>
    internal static void ForEach<TVisitor>(MirCases view, MirLocation location, ref TVisitor visitor)
        where TVisitor : struct, IMirUses => Walk(view.Body, view, location, ref visitor);

    /// <summary>Gets the number of runtime successors of a terminator; <see cref="Successor"/> gives each, and at -1 its CheckTarget, the
    /// successor only the checks reach.</summary>
    /// <param name="terminator">The terminator.</param>
    /// <returns>The number of runtime successors.</returns>
    internal static int Successors(in MirTerminator terminator) => terminator.Kind switch
    {
        MirTerminatorKind.Goto or MirTerminatorKind.Drop => 1,
        MirTerminatorKind.Call => terminator.Target >= 0 ? 1 : 0,
        MirTerminatorKind.SwitchInt or MirTerminatorKind.CaseSwitch => terminator.Count + 1,
        _ => 0,
    };

    /// <summary>Gets a successor of a terminator: at -1 its CheckTarget (-1: none), else a runtime successor, a SwitchInt's case targets in
    /// order, then its otherwise target, a CaseSwitch's exclusive side, then its shared side.</summary>
    /// <param name="body">The body.</param>
    /// <param name="terminator">The terminator.</param>
    /// <param name="index">The successor's index from -1, below <see cref="Successors"/>.</param>
    /// <param name="view">The view the edge is taken under, a view of the body selected, or null for none: a CaseSwitch has the one
    /// edge to the side the view selects (<see cref="MirCases.Branch"/>), every other terminator the same edges in every view.</param>
    /// <returns>The successor block; -1 for none.</returns>
    internal static int Successor(MirBody body, in MirTerminator terminator, int index, MirCases? view = null)
    {
        if (index < 0)
        {
            return terminator.CheckTarget;
        }

        if (terminator.Kind == MirTerminatorKind.CaseSwitch && view is not null && index != (view.Branch(terminator) ? 0 : 1))
        {
            return -1;
        }

        return terminator.Kind is MirTerminatorKind.SwitchInt or MirTerminatorKind.CaseSwitch && index < terminator.Count
            ? body.Cases[terminator.Start + index].Target : terminator.Target;
    }

    /// <summary>Gets the number of a terminator's inputs, the operands a Call takes as an invocation takes its receiver and arguments
    /// (SPEC 15.6.7; <see cref="Input"/> gives each): an invocation's Value callee operand, then its arguments; a construction's
    /// insertion's (<see cref="MirTerminator.Places"/>) one, its first operand, the construction's exclusive borrow, as the temps it
    /// transfers are values (no reservation passes through aggregate storage; a malformed one without operands has none, which the
    /// validator's Placed reports); none for a terminator but a Call.</summary>
    /// <param name="terminator">The terminator.</param>
    /// <returns>The number of its inputs.</returns>
    internal static int Inputs(in MirTerminator terminator) => terminator switch
    {
        { Kind: not MirTerminatorKind.Call } => 0,
        { Places: true } => Math.Min(terminator.Count, 1),
        { Callee.Kind: MirCalleeKind.Value } => terminator.Count + 1,
        _ => terminator.Count,
    };

    /// <summary>Gets an input of a Call: a Value callee's operand first, then its operands in order.</summary>
    /// <param name="body">The body.</param>
    /// <param name="call">The Call.</param>
    /// <param name="index">The input's index, below <see cref="Inputs"/>.</param>
    /// <returns>The operand.</returns>
    internal static MirOperand Input(MirBody body, in MirTerminator call, int index)
    {
        var argument = call.Callee.Kind == MirCalleeKind.Value ? index - 1 : index;
        return argument < 0 ? call.Operand : body.Operands[call.Start + argument];
    }

    private static void Walk<TVisitor>(MirBody body, MirCases? view, MirLocation location, ref TVisitor visitor)
        where TVisitor : struct, IMirUses
    {
        ref readonly var block = ref body.Blocks[location.Block];
        if (location.Index < block.Count)
        {
            ref readonly var statement = ref body.Statements[block.Start + location.Index];
            if (statement.Kind == MirStatementKind.Assign)
            {
                Rvalue(body, view, statement.Rvalue, ref visitor);
            }

            Place(body, statement.Place, MirDescriptors.Of(statement.Kind).Access, default, ref visitor);
            return;
        }

        var terminator = block.Terminator;
        var access = MirDescriptors.Of(terminator.Kind).Access;
        if (terminator.Kind == MirTerminatorKind.SwitchInt || (terminator.Kind == MirTerminatorKind.Call && terminator.Callee.Kind == MirCalleeKind.Value))
        {
            Operand(body, terminator.Operand, MirAccess.None, ref visitor);
        }

        if (terminator.Kind == MirTerminatorKind.Call)
        {
            Operands(body, terminator.Start, terminator.Count, MirAccess.None, ref visitor);
            if (terminator.Callee.Kind == MirCalleeKind.Intrinsic)
            {
                Effect(MirDescriptors.Of((IntrinsicId)terminator.Callee.Arg).Effects, -1, ref visitor);
            }
        }

        if ((terminator.Kind == MirTerminatorKind.Call && terminator.Target >= 0) || terminator.Kind == MirTerminatorKind.Drop)
        {
            Place(body, terminator.Place, access, default, ref visitor);
        }
        else if (terminator.Kind == MirTerminatorKind.Return)
        {
            Place(body, new(0), access, default, ref visitor);
        }
    }

    private static void Rvalue<TVisitor>(MirBody body, MirCases? view, in MirRvalue rvalue, ref TVisitor visitor)
        where TVisitor : struct, IMirUses
    {
        if (view is not null && rvalue.Kind == MirRvalueKind.Adapt)
        {
            Rvalue(body, null, view.Adapt(rvalue, out var operation), ref visitor);
            Effect(operation == ConversionBinding.ObjectCreation ? MirDescriptors.Of(rvalue.Kind).Effects : MirEffect.None, -1, ref visitor);
            return;
        }

        var row = MirDescriptors.Of(rvalue.Kind);
        Operands(body, rvalue.Start, rvalue.Count, row.Access & MirAccess.CaseDependent, ref visitor);
        if (row.HasPlace)
        {
            if (rvalue.Kind == MirRvalueKind.Adapt)
            {
                visitor.Place(rvalue.Place, row.Access, default); // The operand reported the index locals and the static effect of the payload's root.
            }
            else
            {
                Place(body, rvalue.Place, row.Access, (MirRefKind)rvalue.Op, ref visitor);
            }
        }

        switch (rvalue.Kind)
        {
            case MirRvalueKind.Aggregate when rvalue.Count > 0: // `[]` allocates nothing (SPEC 4.9.5).
                Effect(MirDescriptors.Of((MirAggregateKind)rvalue.Op).Effects, -1, ref visitor);
                break;
            case MirRvalueKind.BinaryOp or MirRvalueKind.UnaryOp when !rvalue.Proven:
                Effect(row.Effects, -1, ref visitor);
                break;
            case MirRvalueKind.Cast:
                Effect(
                    (MirCastKind)rvalue.Op switch
                {
                    MirCastKind.IntToPointer => MirEffect.IntToPointer,
                    MirCastKind.Integer or MirCastKind.Floating or MirCastKind.Numeric when !rvalue.Proven => row.Effects,
                    _ => MirEffect.None,
                },
                    -1,
                    ref visitor);
                break;
            case MirRvalueKind.Opaque:
                Effect(row.Effects, rvalue.Arg, ref visitor);
                var site = body.OpaqueSites[rvalue.Arg];
                // Each use at its own Place, undecided (DECISIONS Z17); a projected Place's index locals are reported with the Index row's
                // Reads, outside MirDescriptors.Judged, and a PairLayer step adds CaseDependent, so MirMoveData marks the body
                // view-dependent, as for any Place.
                foreach (var use in body.OpaqueUses.Slice(site.Start, site.Count))
                {
                    Place(body, use, row.Access, default, ref visitor);
                }

                break;
            case MirRvalueKind.Adapt:
                Effect(row.Effects, -1, ref visitor);
                break;
        }
    }

    // The operands, their Places' accesses with the case dependence of the rvalue that evaluates them (an Adapt's).
    private static void Operands<TVisitor>(MirBody body, int start, int count, MirAccess dependence, ref TVisitor visitor)
        where TVisitor : struct, IMirUses
    {
        for (var i = start; i < start + count; i++)
        {
            Operand(body, body.Operands[i], dependence, ref visitor);
        }
    }

    private static void Operand<TVisitor>(MirBody body, in MirOperand operand, MirAccess dependence, ref TVisitor visitor)
        where TVisitor : struct, IMirUses
    {
        visitor.Operand(operand);
        if (operand.Kind != MirOperandKind.Const)
        {
            Place(body, operand.Place, MirDescriptors.Of(operand.Kind).Access | dependence, default, ref visitor);
        }
    }

    // The Place, after the index locals of its chain; a chain id out of range ends the walk, which the validator reports.
    private static void Place<TVisitor>(MirBody body, MirPlace place, MirAccess access, MirRefKind kind, ref TVisitor visitor)
        where TVisitor : struct, IMirUses
    {
        var projections = body.Projections;
        for (var id = place.Projection; id > 0 && id < projections.Length; id = projections[id].Prefix)
        {
            var row = MirDescriptors.Of(projections[id].Kind);
            access |= row.Access & MirAccess.CaseDependent;
            if (projections[id].Kind == MirProjectionKind.Index)
            {
                visitor.Place(new(projections[id].Arg), row.Access, default);
                Effect(row.Effects, -1, ref visitor);
            }
        }

        visitor.Place(place, access, kind);
        if (place.IsStatic && ~place.Root < body.Statics.Length)
        {
            ref readonly var entry = ref body.Statics[~place.Root];
            var writes = (access & (MirAccess.Writes | MirAccess.Moves | MirAccess.DropUse | MirAccess.Kills)) != 0 ||
                ((access & MirAccess.Borrows) != 0 && kind is MirRefKind.Uniq or MirRefKind.TwoPhaseUniq);
            MirEffect effect;
            if (writes)
            {
                effect = MirEffect.StaticWrite;
            }
            else
            {
                effect = entry.RawHolding && !entry.Mutable ? MirEffect.StaticRead | MirEffect.RawStaticRead : MirEffect.StaticRead;
            }

            Effect(effect, ~place.Root, ref visitor);
        }
    }

    private static void Effect<TVisitor>(MirEffect effects, int site, ref TVisitor visitor)
        where TVisitor : struct, IMirUses
    {
        if (effects != MirEffect.None)
        {
            visitor.Effect(effects, site);
        }
    }
}
