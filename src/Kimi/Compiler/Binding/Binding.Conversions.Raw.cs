// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// The conversions of raw pointers and raw Places (SPEC 5.2.2, 5.4, 5.5): pointer casts, Typed Null Formation, the @raw address and
// a borrow of a raw Place.
// Inputs: the operand and target Types and the operand's Place.
// Outputs: the conversion's Type and binding kind.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // SPEC 5.4: the expected Type of a pointer cast's input: an integer literal is first fitted to usize, and null@raw/U is Typed Null
    // Formation, a null of the target Type (SPEC 5.1); none for any other input or target.
    private static BoundType? PointerInput(BoundType? target, bool literal, Koto operand)
        => target is not { IsPointer: true } ? null : literal ? BoundType.USize : operand is NullLiteralKoto ? target : null;

    // SPEC 5.4: P@raw is the address of the written slot. It performs the checks of an immediately ending @ref and converts the
    // borrowed address, which keeps no Loan. The operation's borrow is recorded on the operator. SPEC 5.7 (S1-h44): the pointer states no
    // Origin.
    private BoundType? BindAddress(ConversionKoto conversion, BindingScope scope)
    {
        var stored = this.BindNode(conversion.Left, scope);
        if (stored is null)
        {
            return Complete(conversion, null);
        }

        if (this.IsNeverValue(conversion.Left, stored))
        {
            HirTables.WriteConversion(conversion, ConversionBinding.Abrupt);
            return Complete(conversion, stored);
        }

        BoundType borrowed;
        if (this.IsRawRooted(conversion.Left))
        {
            // SPEC 5.4, 5.2.2: the address of a raw Place or a part of one borrows that Place as a fresh anchor.
            borrowed = this.types.Intern(BoundTypeKind.Semantics, null, SemanticsKind.Ref, [stored], origin: BoundOrigin.Static);
        }
        else if (!BorrowsWrittenSlot(stored) ||
            !this.AdaptInput(conversion.Left, FixedPattern.Open(this.types.Intern(BoundTypeKind.Semantics, null, SemanticsKind.Ref, [stored])), stored, scope, null, null, out borrowed, out _, out _, explicitBorrow: true))
        {
            return this.RecordWrite(conversion, this.BorrowFailure(conversion.Left, scope, exclusive: false), conversion.Left);
        }

        Complete(conversion.Right, borrowed);
        HirTables.WriteConversion(conversion, ConversionBinding.Address);
        return Complete(conversion, this.types.Pointer(stored, null));
    }

    // SPEC 5.4, 5.5: a pointer converts to another pointer Type or usize, and usize to a pointer, by the adaptation table's Pointer row
    // (ExplicitAdaptationPlan.PointerOperation, CheckAdaptationCase). SPEC 5.7 (S1-h44): no operand states a raw Origin, so the result is
    // the target.
    private BoundType? CompletePointerConversion(ConversionKoto conversion, BindingScope scope, BoundType source, BoundType target)
    {
        // SPEC 5.4: a Copy keeps the operand's Origins; a reinterpretation keeps the target omissions for inference (13.5.1); PLAN G203 (4).
        if (source.IsPointer && target.IsPointer && HoldsTargetOmission(target.Components[0], conversion))
        {
            switch (this.NamesOperand(target.Components[0], source.Components[0], conversion))
            {
                case null:
                    return this.RecordLocated(conversion, conversion.Right.Span);
                case true:
                    // A Copy (SPEC 5.4): the operand's pointee under the target's raw Origin (TyCtxt.Rebuild, BU-24).
                    target = this.types.Rebuild(target, [source.Components[0]], null, []);
                    break;
            }
        }

        var operation = ExplicitAdaptationPlan.PointerOperation(source, target);
        if (operation == ConversionBinding.None)
        {
            return this.RecordTypeMismatch(conversion, conversion, source, target, ComparisonFailure.Shape);
        }

        switch (this.CheckAdaptationCase(conversion, scope, source, target, operation, []))
        {
            case null:
                throw new InvalidOperationException("A pointer conversion forms no Borrow (InternalInvariant).");
            case false:
                return Complete(conversion, null);
        }

        HirTables.WriteConversion(conversion, operation);
        return Complete(conversion, target);
    }

    // SPEC 5.2.2: a borrow of a raw Place recovers no owner or Loan. Its Origin is RawAnchor's, which fits every destination, a
    // result included, an exclusive borrow's every one but `static` (SPEC 15.2.3), while its Loan is checked under the anchor. An
    // exclusive borrow is denied only by a safe shared layer inside the pointee: no raw Origin denies an access (SPEC 5.7).
    private BoundType? BorrowRawPlace(ConversionKoto conversion, SemanticsKind semantics, BoundType referent)
    {
        if (semantics == SemanticsKind.Uniq && this.ReachedThroughShared(conversion.Left))
        {
            return this.RecordWrite(conversion, this.AccessFailure(conversion.Left, out _), conversion.Left);
        }

        var borrowed = this.BorrowType(semantics, referent, this.RawAnchor(conversion, conversion.Left));
        Complete(conversion.Right, borrowed);
        HirTables.WriteConversion(conversion, ConversionBinding.Borrow);
        return Complete(conversion, borrowed);
    }

    // SPEC 5.2.2, 5.7: the Origin of a borrow, written at `at` or implicit (PlaceOrigin), of `place`, a Place rooted at a raw Place: a
    // fresh anchor (BorrowRawPlace), within the Origin a pointer it is reached through states.
    private BoundOrigin RawAnchor(Koto at, Koto place)
    {
        var within = this.PathOrigin(place) is { Dereferences: true, Origin: { } stated } ? stated : null;
        var anchor = this.OriginAtom(at, OriginKind.Anchor, 0, "anchor", within: within);
        return within is null ? anchor : this.Meet(anchor, within);
    }
}
