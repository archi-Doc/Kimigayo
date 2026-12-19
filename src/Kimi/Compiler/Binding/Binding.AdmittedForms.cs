// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Compiler;

// Whether a binding that the premises admit makes two Types one (SPEC 15.6.4, 8.15.1; the owner's O-968 Q1 (a), O-981 (1); PLAN G2615).
// Responsibility: Fits' question in a view whose abstract Types are no declaration's own (ShownTypes.Instance): each stands for one binding, which the
//   code behind the call may know (an explicit specialization, an override, a callable that either makes).
// Inputs: two Types as the view reads them, so an identity premise stands in them already; the closed Contract proven of an abstract Type in the
//   view's premises (a member's or a conformance block's beside its Type's), or in its declaration's where the view has none.
// Output: yes where SPEC 8.9.1's unifier exists (MayUnify) and no place holds two Types that no binding makes one (FormsApart).
// Invariants: each place is judged alone, so a no is certain and a yes may err (more is kept, never less).
// Must not: narrow by another premise. Under `K is Equatable` K may be an i32 (SPEC 8.7.5's keyOf); under `K is Owned` it may be a borrow, whose
//   Origin may be `static`, written, proven or solved later (DECISIONS R7-M470).
public sealed partial class Binding
{
    private readonly Dictionary<(BoundType A, BoundType B, BindingScope? Premises), bool> retentionApart = new(); // FormsApart's answers, a shared part's once, emptied at a computation's end (EndRetention, CallMayCarry).

    private bool MayBeOne(BoundType a, BoundType b, BindingScope? premises) => this.MayUnify(a, b) && !this.FormsApart(a, b, premises);

    // Whether two Types that MayUnify are one at no admitted binding: where an abstract Type meets a known one, where a closed Contract excludes it;
    // else at some part.
    private bool FormsApart(BoundType a, BoundType b, BindingScope? premises)
    {
        if (!a.VariesByInstance && !b.VariesByInstance)
        {
            return false;
        }

        if (!this.retentionApart.TryGetValue((a, b, premises), out var apart))
        {
            this.retentionApart[(a, b, premises)] = apart =
                a.IsAbstract ? !b.IsAbstract && this.Excludes(a, b, premises)
                : b.IsAbstract ? this.Excludes(b, a, premises)
                : Enumerable.Range(0, a.Components.Count).Any(i => this.FormsApart(a.Components[i], b.Components[i], premises));
        }

        return apart;
    }

    // Whether the closed Contract proven of an abstract Type excludes a known one, which does not conform to it (SPEC 8.7.5). At an erased callee one
    // that admits `u8` excludes none: the `ref/u8` that its implementation gives may view the bytes of any storage (5.2.2, 15.6.4; the owner's O-972
    // (A1)). PLAN G562, which counts a view of bytes at every callee, ends this clause.
    private bool Excludes(BoundType open, BoundType known, BindingScope? premises)
    {
        var scope = premises ?? (open.AtomRoot ?? open).Symbol!.Scope;
        return open.IsAbstractType && this.ProvenClosedContract(open, scope, QuerySite.Nested) is { } closed &&
            this.ClosedContractProof(known, closed, scope, QuerySite.Nested) == ConstraintProof.Refuted &&
            !(this.retentionErased && this.ClosedContractProof(BoundType.U8, closed, scope, QuerySite.Nested) == ConstraintProof.Proven);
    }
}
