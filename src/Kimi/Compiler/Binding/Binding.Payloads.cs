// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    internal static bool IsObjectSemantics(SemanticsKind kind)
        => kind is SemanticsKind.Obj or SemanticsKind.Rc or SemanticsKind.Arc or SemanticsKind.ObjRef or SemanticsKind.ObjUniq;

    // SPEC 13.5.5, 15.1.5, 9.6.1: whether an object input (every case an object form, `objects`: ObjectCases) lends its object to a
    // receiver in a mode: exclusive access needs exclusive authority along the whole path and through the receiver's own layer, a pair
    // layer's weakest case included (the authority a member write through it reads: PlaceAuthority, ExclusivelyAcquirable), and an owning
    // handle's Place is lent as SPEC lends a receiver's implicit Borrow (OwnedLending).
    private bool LendsObjectReceiver(Koto source, BindingScope scope, SemanticsMask objects, bool exclusive)
        => (!exclusive || this.ExclusivelyAcquirable(source)) &&
            ((objects & SemanticsMask.Object) == 0 || this.OwnedLending(source, scope, exclusive, false, receiver: true, fixedExpectation: false) == BindingRequirement.None);
}
