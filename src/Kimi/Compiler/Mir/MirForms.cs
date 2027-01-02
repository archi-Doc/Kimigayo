// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Owns the MIR's forms (plan 5.4): the value records a body's tables hold (Places, operands, rvalues, statements, callees, terminators,
// blocks, locals, scopes, constants, projection steps, switch cases, statics, Opaque sites and failure bodies) and their constructors.
// Input: the kinds of MirVocabulary and body-local indices. Output: the values MirBody stores and its readers take from it.
// A form names its body's rows only by index (a static's root by its complement) and a run of rows by its start and count.
// Must not hold storage or decide what MirBody decides (interning, the Type of a Place) or what MirValidator checks.

#pragma warning disable SA1402 // The forms of a body belong together.

using SemanticsKind = Kimi.Compiler.Parsing.SemanticsKind;

namespace Kimi.Compiler.Mir;

/// <summary>A Place (plan 5.4): a root, a local from 0 or a static (<c>~index</c> into <see cref="MirBody.Statics"/>), and its
/// projection chain, an id in <see cref="MirBody.Projections"/> (0: none).</summary>
/// <param name="Root">The local, or the complement of the static's index.</param>
/// <param name="Projection">The interned projection chain.</param>
internal readonly record struct MirPlace(int Root, int Projection = 0)
{
    internal bool IsStatic => this.Root < 0;
}

/// <summary>An operand: a Place copied, moved or acquired as a pair binder's Semantics case decides (<see cref="Arg"/>: the binder's
/// index in <see cref="MirBody.Binders"/>; only as the operand of its own Use, <see cref="MirRvalue.Acquire"/>), or a constant
/// (<see cref="Arg"/>: its id in <see cref="MirBody.Consts"/>).</summary>
internal readonly record struct MirOperand(MirOperandKind Kind, MirPlace Place, int Arg = 0)
{
    internal static MirOperand Copy(MirPlace place) => new(MirOperandKind.Copy, place);

    internal static MirOperand Move(MirPlace place) => new(MirOperandKind.Move, place);

    internal static MirOperand PairAcquire(int binder, MirPlace place) => new(MirOperandKind.PairAcquire, place, binder);

    internal static MirOperand Const(int id) => new(MirOperandKind.Const, default, id);
}

/// <summary>An rvalue. Its operands are <see cref="Count"/> entries of <see cref="MirBody.Operands"/> from <see cref="Start"/>;
/// <see cref="Op"/> is a Ref's or Storage's <see cref="MirRefKind"/>, an operator's <see cref="MirBinaryOp"/> or <see cref="MirUnaryOp"/>,
/// a Cast's <see cref="MirCastKind"/>, an aggregate's <see cref="MirAggregateKind"/>, an Adapt's <see cref="AdaptShorthand"/> and
/// <see cref="AdaptInput"/> bits, or a Use's 0 but for a PairAcquire, which is always the whole rvalue of an Assign to a local and whose
/// Use holds the <see cref="MirRefKind"/> of the Reborrow its exclusive case makes (Uniq, TwoPhaseUniq for an invocation's input; design
/// A3 E13 (4)); <see cref="Arg"/> is an Adt aggregate's Case ordinal or an Opaque's site; <see cref="Place"/> is a Ref's, Discriminant's,
/// Len's or Storage's Place or an Adapt's payload, the kinds whose row has <see cref="MirDescriptor.HasPlace"/>; <see cref="Type"/> is a
/// Ref's reference Type, a Storage's raw pointer Type, a Cast's or an Adapt's target Type or an aggregate's or Opaque's Type.</summary>
internal readonly record struct MirRvalue(
    MirRvalueKind Kind,
    byte Op = 0,
    MirPlace Place = default,
    int Start = 0,
    int Count = 0,
    int Arg = 0,
    BoundType? Type = null,
    bool Proven = false)
{
    /// <summary>An Adapt's bit for the Semantics shorthand (SPEC 8.14).</summary>
    internal const byte AdaptShorthand = 1;

    /// <summary>An Adapt's bit for an invocation's input, whose exclusive borrow is two-phase (SPEC 15.6.7).</summary>
    internal const byte AdaptInput = 2;

    internal static MirRvalue Use(int operand) => new(MirRvalueKind.Use, Start: operand, Count: 1);

    // A PairAcquire's Use, with the borrow its exclusive case makes.
    internal static MirRvalue Acquire(int operand, MirRefKind kind) => new(MirRvalueKind.Use, (byte)kind, Start: operand, Count: 1);

    internal static MirRvalue Ref(MirRefKind kind, MirPlace place, BoundType? type) => new(MirRvalueKind.Ref, (byte)kind, place, Type: type);

    // The two operands from the first.
    internal static MirRvalue Binary(MirBinaryOp op, int operands, bool proven) => new(
        MirRvalueKind.BinaryOp,
        (byte)op,
        Start: operands,
        Count: 2,
        Proven: proven);

    internal static MirRvalue Unary(MirUnaryOp op, int operand, bool proven) => new(MirRvalueKind.UnaryOp, (byte)op, Start: operand, Count: 1, Proven: proven);

    internal static MirRvalue Cast(MirCastKind kind, int operand, BoundType type) => new(MirRvalueKind.Cast, (byte)kind, Start: operand, Count: 1, Type: type);

    internal static MirRvalue Aggregate(MirAggregateKind kind, int start, int count, BoundType type, int ordinal = 0) => new(
        MirRvalueKind.Aggregate,
        (byte)kind,
        default,
        start,
        count,
        ordinal,
        type);

    internal static MirRvalue Discriminant(MirPlace place) => new(MirRvalueKind.Discriminant, Place: place);

    internal static MirRvalue Len(MirPlace place) => new(MirRvalueKind.Len, Place: place);

    // SPEC 4.8.1, 8.15.3 (O-92 (a)): the address of the first element of a fixed array, an Array or a Slice Place, or of a raw pointer Place,
    // whose elements start at its value (SPEC 5.3; Storage.viewStart's form), of the raw pointer Type to its element; its access is a raw
    // borrow of the Place, as `&raw P[i]`'s is.
    internal static MirRvalue Storage(MirPlace place, BoundType type) => new(MirRvalueKind.Storage, (byte)MirRefKind.Raw, place, Type: type);

    // SPEC 4.8.1, 8.15.3 (G597): a keyed Storage, of a key selection whose key's start is open in the body (MirTypes.StartsAtStorage), which
    // each instance decides: from the first, the start position, an isize, and the token of the key's Type; the first element's address
    // where the instance's key starts at the storage, else that address displaced by the start (the element's stride, LayoutNeeds).
    internal static MirRvalue Storage(MirPlace place, BoundType type, int operands)
        => new(MirRvalueKind.Storage, (byte)MirRefKind.Raw, place, operands, 2, Type: type);

    internal static MirRvalue Opaque(BoundType? type, int site) => new(MirRvalueKind.Opaque, Arg: site, Type: type);

    // From the first, the operand acquired by value and the token of Binding's source Type; the payload is the Place one implicit layer
    // below the operand's, which an object borrow borrows; its Op flags (AdaptShorthand, AdaptInput).
    internal static MirRvalue Adapt(int operands, MirPlace payload, BoundType target, byte flags) => new(
        MirRvalueKind.Adapt,
        flags,
        payload,
        operands,
        2,
        Type: target);
}

/// <summary>A statement: an Assign of its rvalue to its Place, or StorageLive, StorageDead, Deliver, FakeRead or EndBorrow of its Place.</summary>
internal readonly record struct MirStatement(MirStatementKind Kind, MirPlace Place, MirRvalue Rvalue, SourceInfo Source)
{
    internal static MirStatement Assign(MirPlace place, MirRvalue rvalue, SourceInfo source) => new(MirStatementKind.Assign, place, rvalue, source);

    internal static MirStatement Of(MirStatementKind kind, MirPlace place, SourceInfo source) => new(kind, place, default, source);
}

/// <summary>What a Call calls: a Fn, Requirement or Virtual callee's function under its Subst (a Fn one's default template, plan 5.6.2, as
/// its index plus 1 in <see cref="Arg"/>; a Virtual one's slot by the slot's function; a Requirement's dispatching Contract reference in
/// <see cref="Contract"/>, null for its requirement's own Contract; a Requirement's <see cref="ComparisonMode"/> in <see cref="Arg"/>, 0 but
/// for a tuple operator's call, DECISIONS R5-M166) or an Intrinsic's <see cref="IntrinsicId"/> in <see cref="Arg"/>, its
/// <see cref="Symbol"/> the library declaration of the compiler function it serves, under its Subst, whose parameters its first operands
/// pass (those the builder adds follow them, MirDescriptors), or null for one without a library declaration, whose result holds no Loan
/// (A3 E14, DECISIONS R4-M63); a Value callee is the terminator's operand, the Callable signature its callee declares the TypeToken
/// constant at <see cref="Arg"/> (DECISIONS R4-M41; CallPlan.DeclaredSignature: for an abstract callee the signature the call selected
/// among its Callable premises, whose bounds A4 reads, SPEC 8.11.4). Where that signature names an associated Type's application, which only the
/// Origins that the call solved make a Type with a form (SPEC 15.3.6), <see cref="Solved"/> is the signature at those (CallPlan.Signature), as the
/// Subst of any other callee has them.</summary>
internal readonly record struct MirCallee(MirCalleeKind Kind, BindingSymbol? Symbol = null, Subst? Subst = null, int Arg = 0, BindingSymbol? Contract = null, BoundType? Solved = null)
{
    internal static MirCallee Intrinsic(IntrinsicId id, BindingSymbol? declaration = null, Subst? subst = null)
        => new(MirCalleeKind.Intrinsic, declaration, subst, (int)id);

    // SPEC 7.3: a call passes its callee's parameters receiver first (the self parameter at its written slot), then the others in slot order:
    // the slot an argument position passes, and its inverse.
    internal static int Slot(BindingSymbol function, int position)
    {
        if (function.ReceiverIndex is var receiver && (receiver < 0 || position > receiver))
        {
            return position;
        }

        return position == 0 ? receiver : position - 1;
    }

    internal static int Position(BindingSymbol? function, int slot)
    {
        if ((function?.ReceiverIndex ?? -1) is var receiver && (receiver < 0 || slot > receiver))
        {
            return slot;
        }

        return slot == receiver ? 0 : slot + 1;
    }
}

/// <summary>A terminator. <see cref="Target"/> is a Goto's, Drop's or Call's successor (-1: the Call diverges), a SwitchInt's
/// otherwise, whose value-target pairs are <see cref="Count"/> entries of <see cref="MirBody.Cases"/> from <see cref="Start"/>, as a
/// Call's arguments are of <see cref="MirBody.Operands"/>, or a CaseSwitch's shared side, whose one entry is its exclusive side.
/// <see cref="Operand"/> is a SwitchInt's operand, a CaseSwitch's decider (a TypeToken constant) or a Value callee,
/// <see cref="Place"/> a Call's destination or the dropped Place, <see cref="CheckTarget"/> the block the checks alone go on to after a
/// Never form of SPEC 14.10.3, a stop, which nothing else has (-1: none), and <see cref="Places"/> whether a Call is a construction's insertion, not a call of the program: each operand a Move of
/// a whole temp it transfers into the construction, the first the construction's exclusive borrow, formed in the Call's block
/// (<see cref="MirBody.Construction"/>; a Dictionary literal entry's placeEntry; PLAN G442), and its one input
/// (<see cref="MirUses.Inputs"/>). <see cref="Offset"/> is a Drop's location in its source's document where that is a written
/// declaration's start, not its syntax's (a parameter destroyed at its function's exit, SPEC 22.5.1), else -1. A new block's terminator
/// is a Goto without a target until it is terminated.</summary>
internal readonly record struct MirTerminator(
    MirTerminatorKind Kind,
    SourceInfo Source,
    int Target = -1,
    int CheckTarget = -1,
    MirOperand Operand = default,
    MirPlace Place = default,
    int Start = 0,
    int Count = 0,
    MirCallee Callee = default,
    bool Places = false,
    int Offset = -1)
{
    internal static MirTerminator Goto(int target, SourceInfo source, int check = -1) => new(MirTerminatorKind.Goto, source, target, check);

    internal static MirTerminator SwitchInt(MirOperand operand, int start, int count, int otherwise, SourceInfo source) =>
        new(MirTerminatorKind.SwitchInt, source, otherwise, Operand: operand, Start: start, Count: count);

    internal static MirTerminator CaseSwitch(MirOperand decider, int exclusive, int shared, SourceInfo source) =>
        new(MirTerminatorKind.CaseSwitch, source, shared, Operand: decider, Start: exclusive, Count: 1); // exclusive: its Cases entry.

    internal static MirTerminator Call(
        MirCallee callee,
        int start,
        int count,
        MirPlace destination,
        int target,
        SourceInfo source)
        => new(MirTerminatorKind.Call, source, target, Place: destination, Start: start, Count: count, Callee: callee);

    internal static MirTerminator Drop(MirPlace place, int target, SourceInfo source, int offset = -1)
        => new(MirTerminatorKind.Drop, source, target, Place: place, Offset: offset);

    internal static MirTerminator Return(SourceInfo source) => new(MirTerminatorKind.Return, source);

    internal static MirTerminator Unreachable(SourceInfo source, int check = -1) => new(MirTerminatorKind.Unreachable, source, CheckTarget: check);
}

/// <summary>A basic block: <see cref="Count"/> statements of <see cref="MirBody.Statements"/> from <see cref="Start"/>, then its terminator.</summary>
internal record struct MirBlock(int Start, int Count, MirTerminator Terminator);

/// <summary>A local: local 0 is the Return local, the Arg locals follow it (the receiver first), then Var, Temp and DropFlag locals. Its
/// Type is none (MIR's unknown Type, which agrees with any, MirTypes.Agree) exactly for a slot whose Type Binding failed with a reported
/// record (its symbol's Type: a result, a parameter, a local, a binding; PLAN G1073) and for a temp holding a value of no Type derived from
/// one; MirValidator bounds where such a local is accessed, and the analyses find nothing to judge in it (SPEC 23.1.2, rule W). A temp that a call
/// takes at the Function Type that it asks for has the argument's own Type as <see cref="Given"/>, also where the two are one: of what it erases (7.7.4), or a Function value's (15.6.4).</summary>
internal readonly record struct MirLocal(
    BoundType? Type,
    MirLocalKind Kind,
    SourceInfo Source,
    bool Mutable = false,
    string? Name = null,
    MirLocalRole Role = MirLocalRole.None,
    BoundType? Given = null);

/// <summary>A scope of the body; scope 0 is the body's own, and the scope a scope is in (<see cref="Outer"/>) precedes it. An Inlined scope's source
/// is its call.</summary>
internal readonly record struct MirScope(int Outer, MirScopeKind Kind, SourceRef Source);

/// <summary>A constant; interned, so equal constants share one id.</summary>
internal readonly record struct MirConst(MirConstKind Kind, BoundType Type, Int128 Bits = default, object? Value = null)
{
    /// <summary>Gets a Location constant's site, the SourceRef its bits hold as <c>Module &lt;&lt; 32 | Id</c>.</summary>
    internal SourceRef Site => new((ushort)(this.Bits >> 32), (int)(this.Bits & uint.MaxValue));

    /// <summary>Gets a value indicating whether this is a string constant at a shared reference, a comparison's literal, whose value is a
    /// constant record's address: its Type tells it from a string constant at the string Type, which has no value of its own. It is an input
    /// only, of a Call that keeps nothing of it (MirValidator).</summary>
    internal bool IsRecord => this.Kind == MirConstKind.String && this.Type.Semantics == SemanticsKind.Ref;
}

/// <summary>An interned projection step: its <see cref="Prefix"/>, the chain it extends (0: the root), its kind and argument (a Field index,
/// a base depth, an index local, a constant position, a Case ordinal or a pair binder's index), the Type it selects
/// (null when its base does not admit it) and, for an Index of a fixed array, its key's constant index (SPEC 15.1.3, in range or not, as
/// Binding publishes it; the constant Place comparison reads, SPEC 15.6.2), else -1.
/// Chains are independent of their roots, so equal prefixes share ids.</summary>
internal readonly record struct MirProjection(int Prefix, MirProjectionKind Kind, int Arg, BoundType? Type, int Position);

internal readonly record struct MirSwitchCase(long Value, int Target);

/// <summary>A static the body's Places root at: its slot (<see cref="TyCtxt.StaticSlot"/>), which its storage and its initialization are keyed
/// by, its Type in the occurrence a name selects the slot in, with that occurrence's Origins, so one slot has an entry per Type (none where
/// Binding failed it, as a <see cref="MirLocal"/>'s) and whether it is mutable. Whether its Type is Transferable is
/// <see cref="TyCtxt.Transferable"/>'s answer, never kept here.</summary>
internal readonly record struct MirStatic(Subst Slot, BoundType? Type, bool Mutable)
{
    /// <summary>Gets the static.</summary>
    internal BindingSymbol Symbol => this.Slot.Target;

    /// <summary>Gets the index of the body's first entry of the same static, which <see cref="MirBody.Static"/> sets: every slot of one static
    /// is one root of Loans and effects (SPEC 15.6.2, 15.6.4; <see cref="MirBody.FieldRoot"/>).</summary>
    internal int Field { get; init; }
}

/// <summary>The site of an Opaque value: the syntax it replaces and the uses of that syntax, <see cref="Count"/> Places of
/// <see cref="MirBody.OpaqueUses"/> from <see cref="Start"/> (plan 5.4), each undecided (DECISIONS Z17): reported with the Opaque row's
/// access (<see cref="MirDescriptors.IsUndecided"/>), which only A1 judges at the Place and every other reader at its root
/// (<see cref="MirDescriptors.Judged"/>). The first <see cref="Kept"/> (at most <see cref="Count"/>) are an Error node's kept parts'
/// Places, which the site takes as the invocation it replaces takes its inputs, so A5 activates the reservations they hold (DECISIONS
/// Z17c, SPEC 15.6.7); 0 for every other site (a default's, which runs during the reservation, a derived value's, a jump's). The next
/// <see cref="Enclosing"/> (after the kept ones) are enclosing parts: the replaced form designates a Place strictly within each, so A1
/// checks its construction, not its value; every reader but A1 reads every use alike.</summary>
internal readonly record struct MirOpaque(SourceRef Source, int Start, int Count, int Kept, int Enclosing);

/// <summary>A failure body that must not complete (SPEC 14.11): entered at <see cref="Entry"/>, its end <see cref="End"/> an
/// Unreachable block without a check target that no runtime path from <see cref="Entry"/> may reach; <see cref="Subject"/> the failure
/// body; the nodes Binding guessed its completion rests on (Binding.GuessedCompletionNodes), <see cref="Count"/> entries of
/// <see cref="MirBody.GuessedSites"/> from <see cref="Start"/> (DECISIONS R5-M186).</summary>
internal readonly record struct MirMustNotComplete(int Entry, int End, SourceRef Subject, int Start, int Count);
