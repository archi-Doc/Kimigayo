// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// Place authority, raw concern (SPEC 5.2, 5.2.2, 5.7; design-final §4): what a raw Place is, its root (IsRawRoot) and the walks from a
// Place to that root (IsRawPlace: a Take without state tracking; IsRawRooted: a borrow, an address and place-ness), which the Place
// classification, the conversions, the unsafe-context rule and the HIR publisher read; and the layers a path dereferences (Dereferences),
// which retention's Place keys read.
// Each walks syntax only, every step to a strict descendant, so it has no bound of its own: a published tree's depth is at most
// SyntaxNesting.Limit + 2 (IMPL A.4; G144-25: the generated function and its Body), and no count of steps or selections changes its
// answer (D-932).
public sealed partial class Binding
{
    private long rawWalkSteps;

    // The steps IsRawPlace and IsRawRooted have taken, never reset (a scaling row's work count, as PathFoldWork).
    internal long RawWalkWork => this.rawWalkSteps;

    // SPEC 5, 5.2, 5.3: the root of a raw Place's path, `*p` or `p[n]` (the node itself, already unwrapped), the one test of it: the raw
    // walks (IsRawPlace, IsRawRooted), the Place classification (IsBarePlace, LendsPlace, PlaceOrigin, PlaceOriginSource, TakeJudgment),
    // its path step (NextPathStep, which PathFold reads) and the unsafe-context rule (RequiresUnsafe) read it.
    private static bool IsRawRoot(Koto source)
        => source is DereferenceKoto || (source is IndexKoto index && HirTables.TypeOf(index.Left) is { IsPointer: true });

    // SPEC 5.2, 4.7.1, 15.1.5: a raw Place, the Place a Take moves without state tracking: *p, p[n], and each part of one the raw
    // storage holds itself (TyCtxt.RawPart: a stored Field, a Tuple element, a fixed-array element at an integer or from-end position).
    // An Array, view, Dictionary or user element, and a part past a stored reference, is a referent, never a raw Place. MIR's move paths
    // read the same TyCtxt.RawPart per step (MirMoveData.Resolve).
    private bool IsRawPlace(Koto source)
    {
        for (source = KotoHelper.UnwrapParentheses(source); !IsRawRoot(source); source = KotoHelper.UnwrapParentheses(source))
        {
            this.rawWalkSteps++;
            if (source is not BinaryKoto element || !this.IsSyntax(element) || !TyCtxt.RawPart(HirTables.TypeOf(element.Left)) ||
                (element is IndexKoto && KotoHelper.UnwrapParentheses(element.Right) is var key &&
                    (key is RangeKoto || (key is not FromEndIndexKoto && HirTables.TypeOf(element.Right) is not { IsInteger: true }))))
            {
                return false;
            }

            source = element.Left;
        }

        return true;
    }

    // SPEC 5.2.2, 4.7.1: a Place rooted at a raw Place: *p or p[n], or a Place reached from one by built-in steps (IsSyntax): a stored
    // Field, a Tuple element and a built-in (no user indexer's) element at an integer position, an Array's included (its receiver is the
    // raw Place's part). A range or from-end position ends it, so a from-end raw Place (IsRawPlace) is not rooted here; and so does a
    // Slice or a reference stored in the raw storage: a part past one is reached through a borrow, whose Origin contains its borrow's
    // (SPEC 15.6.3, 15.6.5), which the Place classification gives. A rooted Place's borrow is a fresh anchor (BorrowRawPlace), its
    // address and its place-ness the raw Place's; only IsRawPlace's Places offer Take.
    private bool IsRawRooted(Koto source)
    {
        for (source = KotoHelper.UnwrapParentheses(source); !IsRawRoot(source); source = KotoHelper.UnwrapParentheses(source))
        {
            this.rawWalkSteps++;
            if (source is not BinaryKoto element || !this.IsRootedStep(element))
            {
                return false;
            }

            source = element.Left;
        }

        return true;
    }

    // One step of IsRawRooted: a built-in selection (IsSyntax) at no range or from-end position, an integer one for an element, past no
    // stored borrow of its owner.
    private bool IsRootedStep(BinaryKoto element)
        => this.IsSyntax(element) && !this.ReachesByBorrow(HirTables.TypeOf(element.Left)) &&
            (element is not IndexKoto || (KotoHelper.UnwrapParentheses(element.Right) is not (RangeKoto or FromEndIndexKoto) &&
                HirTables.TypeOf(element.Right) is { IsInteger: true }));

    // SPEC 15.6.3, 15.6.5: whether a part selected from a value of the stored Type `owner` is reached through a borrow in every case, so
    // that its own borrow is contained in that one's Origin: `owner`, or a Type below its own layers (BelowLayer), is a Slice or has borrow
    // Semantics (HasBorrowSemantics). It reads the stored Type, not the AccessType: an in-place read of an owned element is no borrow on the
    // path. ElementAccess's BorrowsAt (ReachesThroughBorrow's step) answers another question, whether an owned root holds a selected Place
    // (SPEC 4.7.1, 4.8.2): it reads the receiver's AccessType, a recorded shared access included, by its outer layer alone
    // (TyCtxt.IsStoredReference, object cases). A pair layer that admits an owner and a borrow reaches by a borrow in some case only;
    // its per-case reading is open (PLAN G672).
    private bool ReachesByBorrow(BoundType? owner)
        => owner is not null && (owner.Kind == BoundTypeKind.Slice || this.HasBorrowSemantics(owner) || this.ReachesByBorrow(BelowLayer(owner)));

    // SPEC 5.7 Reading a Field, Typed paths (C-189): whether a step past a value of `prefix` dereferences: a raw, borrow or pair layer, a
    // Slice or a UniqSlice; false where the path goes on past the value (an owning handle's payload, a collection's element); null for a
    // pair layer that admits a case which is no borrow (U2).
    private bool? Dereferences(BoundType prefix)
        => prefix.Kind == BoundTypeKind.Slice || prefix.IsPointer || prefix.Symbol?.LibraryDeclaration == KimiDeclarationId.UniqSlice || this.HasBorrowSemantics(prefix) ? true
            : TryPairLayer(prefix, out _, out _) ? null : false;

    // SPEC 5.7, 6.3.4, 16.3.1 (DECISIONS BU-23): the Origin of a constructor's or destructor's receiver `self`, its Place's atom.
    private BoundOrigin ReceiverOrigin(BindingSymbol receiver) => this.OriginAtom(receiver.Declaration, OriginKind.Projection, ReceiverSlot);
}
