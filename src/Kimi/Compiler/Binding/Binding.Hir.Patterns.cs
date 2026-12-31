// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// The Adjust column's rule (Binding.Hir.Adjust) for a match, a named term or a for (SPEC 15.1.6): how its Subject is acquired or borrowed in place, and how
// each Pattern binding its plan borrows or acquires designates its Place; given to AdjustChildren's record of the uses.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // SPEC 15.1.6: a Subject is acquired as written, but a bare Place is borrowed in place: its stored exclusive reference Reborrowed (the
    // borrow keeps the stored Semantics and referent, its Origin Binding's name, DECISIONS BU-27), a stored exclusive reference reached
    // through a shared layer read as one shared reference, and any other Place borrowed in its mode; the stored Type is the plan's
    // Subject Type (PatternPlan.SubjectType), which a late rest of the Subject leaves.
    private static void Subject<T>(Koto subject, PatternPlan? plan, ref T uses)
        where T : IHirUses
    {
        if (plan?.SubjectBorrow is not { } borrow)
        {
            uses.Use(subject);
            return;
        }

        var mode = borrow.Semantics is SemanticsKind.Uniq or SemanticsKind.ObjUniq ? HirAdaptation.ExclusiveBorrow
            : plan.SubjectType is { Kind: BoundTypeKind.Semantics, Semantics: SemanticsKind.Uniq or SemanticsKind.ObjUniq } ? HirAdaptation.ReferenceRead : HirAdaptation.SharedBorrow;
        var reborrow = plan.SubjectType is { Kind: BoundTypeKind.Semantics, Components: [var stored] } own &&
            borrow is { Kind: BoundTypeKind.Semantics, Components: [var lent] } && own.Semantics == borrow.Semantics && ReferenceEquals(lent, stored);
        uses.FixAdjust(subject, reborrow ? new(HirAcquire.Reborrow, HirAdaptation.None) : new(HirAcquire.None, mode));
    }

    // A Pattern binding its plan borrows, below a reference layer, designates the payload of its Case position or an element of its Tuple
    // position (SPEC 15.1.6), followed by the pair layer its plan selects (SPEC 13.5.5, DECISIONS BU-14); a binding of the whole Subject
    // acquires it, and the name of a checked cast designates the object of the handle that its position tests (SPEC 13.6.5).
    private static void Bindings<T>(PatternPlan? plan, ref T uses)
        where T : IHirUses
    {
        for (var i = 0; plan is { IsCurrent: true } && i < plan.Positions.Count; i++)
        {
            if (plan.Positions[i] is { Kind: BoundPatternKind.Binding } position && HirAdjust.Of(position.Acquisition, position.AccessMode) is var adjust)
            {
                var place = adjust.Acquire != HirAcquire.None || position.Parent < 0 ? HirPlaceKind.Unset : plan.Positions[position.Parent].Kind switch
                {
                    BoundPatternKind.Case => HirPlaceKind.Downcast,
                    BoundPatternKind.Cast => HirPlaceKind.Deref,
                    _ => HirPlaceKind.Field,
                };
                uses.FixAdjust(position.Source, adjust, new(place, (ushort)position.ImplicitFollows));
            }
        }
    }
}
