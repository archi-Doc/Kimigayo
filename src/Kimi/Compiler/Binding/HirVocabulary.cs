// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Owns the closed HIR vocabularies and the canonical acquisition-to-adjustment mapping.
// Input: Binding decisions. Output: Op, Res, completion, place and adjustment values.
// Every value has one published meaning; adding a kind requires an approved vocabulary change.
// Must not introduce a consumer-specific meaning or infer missing Binding decisions.

using System.Diagnostics;
using Kimi.Compiler.Parsing;

#pragma warning disable SA1402 // The HIR column vocabularies belong together.
#pragma warning disable SA1649 // The file names the vocabulary.

namespace Kimi.Compiler;

/// <summary>What the MIR builder does with a syntax node: the Op column of <see cref="HirTables"/>. The vocabulary is closed; a
/// form no member describes keeps <see cref="Unset"/>, and the builder reports the located Unsupported. An Op is published only with
/// the facts it guarantees (<see cref="Binding.HasFacts"/>), which the builder trusts. The operations (<see cref="Binding.Operation"/>:
/// <see cref="Literal"/>, <see cref="Field"/>, <see cref="Deref"/>, <see cref="Index"/>, <see cref="Range"/>, <see cref="PrimitiveOp"/>,
/// <see cref="Logical"/>, <see cref="Borrow"/>, <see cref="Convert"/> and <see cref="RuntimeTypeTest"/>) form their value or Place
/// from Binding's selection for the node, so their Type is one of their facts; a new member states there whether it is one.</summary>
/// <remarks><see cref="Syntax"/>: not evaluated (a declaration without a buildable body, a Type, a qualifier, the callee of a selected
/// call or construction, a member name, a binder, a Pattern, which its match plan describes, the text a <c>$tryWrite</c> writes, an
/// attribute, or the inside of an Error).
/// <see cref="Body"/>: a declaration whose body or initializers Binding publishes for lowering: a function, accessor or Property whose
/// body or initializer Binding bound, and a struct whose Field initializers are a layer body of their own (DECISIONS R7-M364), to be
/// built. <see cref="Error"/>: the
/// lexer, the parser or Binding rejected the expression, or it lacks its Op's facts (an operation Binding left unresolved lacks its Type,
/// a name of a binding its Type, a match its current plan, a try its plan;
/// a form no member describes that Binding left unresolved has none); its value is
/// derived, after the parts the HIR keeps, those its form evaluates on every path through it (Binding's Keeps; DECISIONS Z16, which
/// R4-M88 and R5-M63 are cases of). The contract of derived values (DECISIONS Z16): an Error, a failed acquisition
/// (<see cref="HirAcquire.Failed"/>, at the acquired node), a write holding its undecided placement (<c>HirTables.UndecidedPlacement</c>)
/// and the declaration of a stored Property whose value the builder reads, not published <see cref="Body"/>, are the failure facts the
/// builder derives from (<see cref="Binding.FailureFact"/>); each has its causes
/// (<see cref="Binding.RestingCauses"/>), and one without, such as an Error Binding resolved without rejecting it, is a broken contract
/// the publisher lists (<see cref="HirTables.Broken"/>). A construct, a statement, a call or a name Binding left unresolved keeps its Op
/// where it has its facts, and so does a plain write Binding rejected for its value's fit after admitting its destination
/// (<c>HirTables.UndecidedPlacement</c>): its <see cref="Assign"/> places its value, which is the Error, a value Binding resolved included
/// (DECISIONS R5-M195); an update over a typed target whose route rests holds the same verdict and keeps its
/// <see cref="CompoundAssign"/>, which writes a computed value derived from that rest (DECISIONS R7-M190). <see cref="Name"/>: its Res
/// says what it reads.
/// <see cref="Group"/>: evaluates its one operand (parentheses, a label, and <c>@move</c>, <c>@copy</c> or a same-Type
/// conversion, which acquire it). <see cref="Call"/>: the calls <see cref="CallPlan.Of"/> lists. <see cref="Jump"/> and
/// <see cref="Continue"/>: the transfer to the target the node's plan row records. <see cref="For"/>, <see cref="Try"/>,
/// <see cref="Interpolation"/>, <see cref="DictionaryLiteral"/>, <see cref="Index"/>, <see cref="CompoundAssign"/> and a user
/// or view index's <see cref="Call"/>: the expansion its <see cref="ExpansionPlan"/> describes.</remarks>
internal enum HirOp : byte
{
    Unset,
    Syntax,
    Body,
    Error,
    Literal,
    Name,
    Field, // A stored Field or a tuple element of the receiver.
    Deref, // *e and e@follow.
    Index, // A built-in element or slice selection; a key it resolves is its call.
    Group,
    Call,
    PrimitiveOp, // A built-in arithmetic, bitwise, comparison or negation, or the metadata of a sequence.
    Logical, // and, or.
    Borrow, // @ref, @uniq, @objref, @objuniq, @raw.
    Convert, // A numeric, pointer, wrap, bits, object upcast or case-adaptation conversion, or one of a Never operand.
    Assign,
    CompoundAssign, // op=.
    Aggregate, // A tuple, an array or an enum Case value.
    Closure,
    RuntimeTypeTest,
    Range, // A position or range key its selection applies directly.
    Interpolation, // An interpolation or a $tryWrite with its formatting plan.
    DictionaryLiteral,
    Block,
    Let,
    If,
    Match, // A match, or a named term (SPEC 14.10.1): a bool by one Pattern, whose name its condition binds.
    Loop,
    While,
    For,
    Do, // do, unsafe.
    Jump, // return, exit, yield.
    Continue,
    Try,
    Require,
    Defer,
    Discard,
    NoInit,
    TestVerification,
}

/// <summary>What a node's selected symbol names: <see cref="HirTables.ResOf"/>, a read of the symbol.</summary>
internal enum HirRes : byte
{
    None,
    Local, // A local or a Pattern binding.
    Param,
    PreparedParam, // A parameter read in the default of a later parameter of its function: the slot its call prepared (SPEC 7.2.3).
    Capture,
    Static, // A group Property.
    Decl, // A function, Type, container, Type or length parameter, or another declaration.
    Field, // A Property of a receiver, or the storage of an accessor.
    Variant,
}

/// <summary>Whether a node's evaluation can complete normally: the Completion column of <see cref="HirTables"/>, the structural
/// completion Binding's Never rule applies (SPEC 14.10). The builder ends a block that has no runtime successor where a node
/// <see cref="Diverges"/> and gives it the check-only continuation. Set on every node whose Op the builder evaluates.</summary>
internal enum HirCompletion : byte
{
    Unset,
    Completes,
    Diverges,
}

/// <summary>How a parent takes a child it consumes: the Adjust column of <see cref="HirTables"/> (SPEC 3.5, 10.2, 15.1.5, 15.1.6), written
/// for each child an Op consumes from the operation Binding recorded, which the builder reads instead of re-deriving an acquisition or an
/// adaptation. An explicit conversion is its node's Op with its <see cref="ConversionBinding"/> (the plan row's Mode). The static members
/// are the one conversion from Binding's acquisition vocabularies.</summary>
/// <param name="Acquire">What happens to the child's own value or Place.</param>
/// <param name="Adaptation">The implicit adaptation that gives the parent another Type.</param>
/// <param name="ExclusiveMode">Whether the operation that takes the child needs exclusive capability of it: its target's mode, whatever
/// its adaptation (SPEC 4.7.1, 7.3, 10.2; DECISIONS BU-8), which <see cref="HirAdaptation.ReferenceRead"/>,
/// <see cref="HirAdaptation.BaseBorrow"/> and <see cref="HirAdaptation.PayloadProjection"/> do not state (SPEC 3.4.3, 9.6.1, 13.5.5).
/// False for a take no operation makes: a use in place forms no reference, and its consumer's use decides its capability (SPEC 3.4.3,
/// 4.7.1).</param>
internal readonly record struct HirAdjust(HirAcquire Acquire, HirAdaptation Adaptation, bool ExclusiveMode = false)
{
    /// <summary>Gets a value indicating whether this take is exclusive by its operation's target or by an exclusive borrow.</summary>
    internal bool Exclusive => this.ExclusiveMode || this.Adaptation == HirAdaptation.ExclusiveBorrow;

    /// <summary>Gets a value indicating whether this take reads its node's whole Place (SPEC 15.1.5: an acquisition and a shared borrow
    /// need Read; 13.4: an operand inspected through a shared Loan; 15.1.6: a Place Subject borrowed shared): an acquisition (Copy, Move,
    /// Reborrow, ByCase or Temporary, any adaptation) or a shared borrow <c>(None, SharedBorrow)</c>. Not an exclusive borrow, a reference
    /// read, a projection, a group's pass-through, a failed acquisition or no take. The pair also comes from a use in place, a
    /// selection's receiver carrying Binding's synthesized shared read (SPEC 3.4.3), and a value used in place is a Temporary, neither a
    /// whole-Place read: a reader that knows the use filters it by kind, as the kept record does (Binding.FormReads), and a reader of the
    /// Adjust column, which cannot, relies on its sources being taken not in place. The one predicate of a read take, for a kept operand's
    /// form use (DECISIONS D-986) and for the MIR builder's Opaque uses at a located part's column (R7 plan Z17).</summary>
    internal bool Reads => this.Acquire is HirAcquire.Copy or HirAcquire.Move or HirAcquire.Reborrow or HirAcquire.ByCase or HirAcquire.Temporary ||
        (this.Acquire == HirAcquire.None && this.Adaptation == HirAdaptation.SharedBorrow);

    // A Pattern binding (SPEC 15.1.6): Copied, transferred, or borrowed in the mode its path grants (Binding.AcquireBinding). One whose
    // Pattern Type check failed (None) failed (SPEC 23.1.2; DECISIONS BU-103).
    internal static HirAdjust Of(PatternAcquisition acquisition, PatternAccessMode access) => acquisition switch
    {
        PatternAcquisition.Copy => new(HirAcquire.Copy, HirAdaptation.None),
        PatternAcquisition.Move => new(HirAcquire.Move, HirAdaptation.None),
        PatternAcquisition.Borrow => new(HirAcquire.None, access == PatternAccessMode.Exclusive ? HirAdaptation.ExclusiveBorrow : HirAdaptation.SharedBorrow),
        PatternAcquisition.None => new(HirAcquire.Failed, HirAdaptation.None),
        _ => throw new UnreachableException(),
    };

    // A capture entry, as `let x = x` or `let x = x@op` acquires (SPEC 7.7.2).
    internal static HirAdjust Of(CaptureAcquisition acquisition) => acquisition switch
    {
        CaptureAcquisition.Copy => new(HirAcquire.Copy, HirAdaptation.None),
        CaptureAcquisition.Move => new(HirAcquire.Move, HirAdaptation.None),
        CaptureAcquisition.Reborrow => new(HirAcquire.Reborrow, HirAdaptation.None),
        CaptureAcquisition.Bare => new(HirAcquire.ByCase, HirAdaptation.None),
        _ => new(HirAcquire.None, acquisition == CaptureAcquisition.SharedSlotBorrow ? HirAdaptation.SharedBorrow : HirAdaptation.ExclusiveBorrow),
    };

    // The adaptation of a call's argument, receiver or payload operation (SPEC 7.3, 10.2), whose target gives the row its mode (the rule's
    // ChildAdjust, as a recorded read may take the adaptation's place); a Reborrow in the same mode keeps the Semantics and the referent,
    // the bare acquisition, its Origin being Binding's name, the Type the consumer expects (DECISIONS BU-27), and an explicit borrow is the
    // reference itself (SPEC 13.5.6), even the string borrow Binding records as the call's (SPEC 22.1). A value operation adapts nothing:
    // where an erasure is applied is the ErasedType column's, at the node Binding erased, which the Adjust rule reads (ChildAdjust, a
    // group's operand; SPEC 7.7.4, DECISIONS BU-83's rule E); the operation's Erasure is only the selection's quality (its ranking, the
    // ErasePart trigger), and its Source, the argument as written, may be a group around that node.
    internal static HirAdaptation Of(in BoundArgumentOperation operation) => operation.Kind switch
    {
        ArgumentOperationKind.Borrow when operation.Source is { } source && KotoHelper.UnwrapParentheses(source) is ConversionKoto borrow && HirTables.Conversion(borrow) == ConversionBinding.Borrow => HirAdaptation.None,
        ArgumentOperationKind.Value => HirAdaptation.None,
        ArgumentOperationKind.Borrow => operation.ParameterType?.Semantics is SemanticsKind.Uniq or SemanticsKind.ObjUniq ? HirAdaptation.ExclusiveBorrow : HirAdaptation.SharedBorrow,
        ArgumentOperationKind.Reborrow => operation.Adaptation == ArgumentAdaptation.SameSemanticsReborrow ? HirAdaptation.None : HirAdaptation.ReferenceRead,
        ArgumentOperationKind.BaseBorrow => HirAdaptation.BaseBorrow,
        ArgumentOperationKind.StorageProjection => HirAdaptation.StorageProjection,
        ArgumentOperationKind.PayloadProjection => HirAdaptation.PayloadProjection,
        ArgumentOperationKind.CopyRead => HirAdaptation.ReferentRead,
        _ => HirAdaptation.ReferenceRead,
    };

    // An adaptation recorded at a node's fixed expected Type or for a receiver (SPEC 3.4.3, 3.5.3, 10.2); a Reborrow in the node's own mode
    // keeps the Semantics and the referent, the bare acquisition, its Origin the recorded Type's (DECISIONS BU-27).
    internal static HirAdaptation Of(in BoundAdaptation adaptation, BoundType? type) => adaptation.Kind switch
    {
        ExpectedAdaptationKind.ReferentRead => HirAdaptation.ReferentRead,
        ExpectedAdaptationKind.SharedBorrow => HirAdaptation.SharedBorrow,
        ExpectedAdaptationKind.Reborrow when adaptation.Type.Semantics == type?.Semantics => HirAdaptation.None,
        _ => HirAdaptation.ReferenceRead,
    };
}

/// <summary>What happens to a consumed child's own value or Place (SPEC 3.5, 15.1.5).</summary>
internal enum HirAcquire : byte
{
    Unset, // No consumer takes the node: the column's default (DECISIONS BU-103).
    None, // Used in place: a target, a projected, followed or borrowed Place, the Place its adaptation reads, or a group's operand.
    Copy,
    Move,
    Reborrow, // The exclusive reference a Place stores, Reborrowed in its own mode, of the Type its consumer expects (DECISIONS BU-27).
    ByCase, // As each Semantics case's Type acquires: a pair layer's Copy or Reborrow (SPEC 8.14).
    Temporary, // A value, not a Place, taken as it is.
    Failed, // A consumed Place or a Pattern binding whose acquisition failed (no Type, a failed Pattern Type check, or a Move resting on an
    // Error Copy proof): its consumer takes a value derived from that failure (SPEC 23.1.2; DECISIONS BU-103).
}

/// <summary>The Place a node designates: the PlaceShape column of <see cref="HirTables"/> (SPEC 3.4.3, 3.5, 13.5.5), set on every node
/// the builder evaluates and on a Pattern binding its plan borrows. The builder forms a MIR Place from the Kind, the node's Res and its
/// direct children, then follows <paramref name="Layers"/> layers of the node's own Type (<see cref="TyCtxt.Layer"/>: a reference or object
/// handle layer as a Deref, a pair layer as a PairLayer) that its consumer follows implicitly before it projects or borrows the node.</summary>
/// <param name="Kind">The form of the node's Place.</param>
/// <param name="Layers">The layers its consumer follows: of a stored Field's, a Tuple element's, a sequence metadata's or a built-in
/// element's receiver down to the projected value, the pair layers Binding follows at a receiver or Subject (SPEC 7.3, 15.1.6), and the safe
/// value-reference layers of a runtime Type test's operand down to its handle (SPEC 13.6.4). The count is exact: a Type has at most
/// H = 8,192 layers (IMPL A.4's Type height), so it fits.</param>
internal readonly record struct HirPlace(HirPlaceKind Kind, ushort Layers);

/// <summary>The form of a node's Place (SPEC 3.4, 3.5); the closed projection kinds the MIR builder starts from. The HIR publisher alone
/// publishes it (Binding.Hir): on an evaluated node, from its Op (KindOf); on a Pattern binding its match or for plan borrows
/// (Binding.Hir.Patterns). A kind other than <see cref="Unset"/> or <see cref="Value"/> sits only on a <see cref="HirOp.Name"/>,
/// <see cref="HirOp.Field"/>, <see cref="HirOp.Index"/> or <see cref="HirOp.Deref"/>, on a <see cref="HirOp.Call"/> (its
/// <see cref="CallResult"/>), on a <see cref="HirOp.Group"/> of one (a parenthesized Place, its operand's), or on that Pattern binding,
/// published <see cref="HirOp.Syntax"/> (a <see cref="Downcast"/>, a <see cref="Field"/> or, of a checked cast's name, a
/// <see cref="Deref"/>). The publisher lists any other node as broken
/// (<see cref="HirTables.Broken"/>; DECISIONS BU-310).</summary>
internal enum HirPlaceKind : byte
{
    Unset,
    Value, // Not a Place: a value its consumer takes as it is, or holds in a temporary where it needs a Place.
    Local, // A local, a parameter, a prepared parameter or a capture, as its Res says.
    Static,
    Field, // A stored Field or a Tuple element of its receiver, an accessor's storage of its implicit self, or a Tuple position.
    Deref, // The referent *p or p@follow selects through a reference, a pointer or an object handle.
    PairLayer, // The target p@follow selects through a pair layer (SPEC 13.5.5).
    Index, // An element at a runtime position or key.
    ConstIndex, // A fixed-array element at a literal position in range (SPEC 15.1.3).
    Downcast, // The payload of a Case position.
    CallResult, // The referent of the reference that a subscript's selected index or indexUniq call returns (SPEC 4.7.1).
}

/// <summary>The implicit adaptation of a consumed child (SPEC 10.2); the child keeps its own Type.</summary>
internal enum HirAdaptation : byte
{
    None,
    ReferentRead, // The Scalar the reference layers end in is read (SPEC 3.5.3).
    ReferenceRead, // One reference, in its row's mode, to the referent the layers reach (SPEC 3.4.3, 10.2); in place, the layers followed.
    SharedBorrow,
    ExclusiveBorrow,
    BaseBorrow, // A borrow, in its row's mode, of the base a projected receiver's path selects (SPEC 7.3, 9.6.1).
    PayloadProjection, // A borrow, in its row's mode, of an object handle's payload (SPEC 13.5.5).
    StorageProjection, // The receiver's base that declares the selected stored Field, in place: no reference, so no mode (SPEC 9.6.1).
    Erasure, // A closure or function item erased to its Function Type (SPEC 10.2).
}
