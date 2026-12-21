// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    private static bool IsObjectSemantics(SemanticsKind kind)
        => kind is SemanticsKind.Obj or SemanticsKind.Rc or SemanticsKind.Arc or SemanticsKind.ObjRef or SemanticsKind.ObjUniq;

    private bool TryPayloadProjection(Koto source, BoundType pattern, BoundType actual, BindingScope scope, out BoundType result)
    {
        result = actual;
        var objects = this.ObjectCases(actual, scope, out var view); // Every case an object form of `view` (a pair layer's included).
        if (objects == SemanticsMask.None ||
            pattern.SafeReferent is not { } referent ||
            !ReferenceEquals(view, referent))
        {
            return false;
        }

        if (this.ProveSealed(view, scope, source) != ConstraintProof.Proven || !this.LendsObjectReceiver(source, scope, objects, pattern.Semantics == SemanticsKind.Uniq))
        {
            return false;
        }

        result = this.BorrowType(pattern.Semantics, view, this.BorrowRegion(new(source, IsExclusive(pattern.Semantics)), this.PlaceOrigin(source)));
        return true;
    }

    // SPEC 13.5.5, 15.1.5, 9.6.1: whether an object input (every case an object form, `objects`: ObjectCases) lends its object to a
    // receiver in a mode: exclusive access needs exclusive authority along the whole path and through the receiver's own layer, a pair
    // layer's weakest case included (the authority a member write through it reads: PlaceAuthority, ExclusivelyAcquirable), and an owning
    // handle's Place is lent as SPEC lends a receiver's implicit Borrow (OwnedLending, BorrowablePlace). TryPayloadProjection's and
    // AdaptInput's object receiver row's.
    private bool LendsObjectReceiver(Koto source, BindingScope scope, SemanticsMask objects, bool exclusive)
        => (!exclusive || this.ExclusivelyAcquirable(source)) &&
            ((objects & SemanticsMask.Object) == 0 || this.OwnedLending(source, scope, exclusive, false, receiver: true, fixedExpectation: false) == BindingFailure.None);
}
