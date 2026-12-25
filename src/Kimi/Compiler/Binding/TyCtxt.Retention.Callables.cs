// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Whether a callable that a specialization states may give more than its original's statement lets it (SPEC 8.13.2; PLAN G2475).
// - Responsibility: the one test of a callable Type (a Function Type, or a view of a struct with virtual functions) at the specialization's key
//   beside the original's statement of it (Opens), by the two Types alone.
// - Why the Types decide: where the two statements differ at no part that can carry a Loan, they are one contract: what a borrow of an
//   open Type may hold is the caller's to count, as any borrow of its referent (SPEC 15.6.4; PLAN G2648 where the caller's body passes it on to
//   a handed callable). Else a function of the key's signature may give what one of the original's cannot, and the erased value does not say
//   which function it is: the located Unsupported_Kd (MirBorrows.Inputs' GivesCallable).
// - Removal condition of that limit: a unit that judges each callable where the body has it from (formed, read from an argument or a static,
//   given by a call), over a closed whitelist of those sources.
// - Prohibitions: no body read, no retention derived, no Origin judged.
internal sealed partial class TyCtxt
{
    // Whether a value of a Type is called by what the Type states.
    internal static bool StatesCallable(BoundType type) => type.Kind == BoundTypeKind.Function || VTable(type) is not null;

    // The callables that a value of a Type is called by (StatesCallable), each with its Binder: a Function Type's own signature, or each virtual
    // function's of an object view, whose declaration bound.
    internal (BoundType Signature, Koto? Binder, Subst? Types)[] Callables(BoundType type)
        => type.Kind == BoundTypeKind.Function ? [(type, type.Binder, null)]
            : [.. from member in VTable(type)?.Originals ?? [] let types = this.SlotInstance(member, type) let slot = this.SlotSignature(member, types) where slot is not null select (slot, (Koto?)member.Declaration, (Subst?)types)];

    // Whether a callable may lie in a Type where the walk of its parts (StatedParts) did not go: at the part that says only that one was left past
    // its depth, or where the original states no counterpart. HandedPast names no object view: a Type that hides one so deep is refused at every
    // call, whose own walk ends at that depth.
    internal bool LeavesCallable(in StatedPart part, BoundType type) => part.Other is null && ReferenceEquals(part.Part, type) && this.HandedPast(type);

    // `stated` null: the original states an open Type there, or none. `met`: the callables asked, whose answer is the one being found.
    internal bool Opens(BindingSymbol giver, BoundType given, BindingSymbol original, BoundType? stated, HashSet<(BoundType Given, BoundType? Stated)> met)
    {
        if (!met.Add((given, stated)))
        {
            return false;
        }

        if (VTable(given) is { } table)
        {
            return Array.Exists(table.Originals, member => this.SlotSignature(member, this.SlotInstance(member, given)) is { } slot
                && this.Opens(giver, slot, original, VTable(stated) is null ? null : this.SlotSignature(member, this.SlotInstance(member, stated!)), met));
        }

        var (inputs, theirs, opens, gives) = (Inputs(given), stated?.Kind == BoundTypeKind.Function ? Inputs(stated) : null, false, false);
        for (var m = 0; m <= inputs.Length; m++)
        {
            var (type, other) = m < inputs.Length ? (inputs[m], theirs?[m]) : (given.Components[1], theirs is null ? null : stated!.Components[1]);
            foreach (var part in this.StatedParts(giver, type, other is null ? giver : original, other ?? type, []))
            {
                var there = other is null ? null : part.Other;
                if (this.LeavesCallable(part, type) || (StatesCallable(part.Part) && this.Opens(giver, part.Part, original, there, met)))
                {
                    return true;
                }

                var carries = !Binding.HoldsNoLoan(part.Part);
                opens |= carries && (there is null || ((there.IsAbstract || there.IsPairLayer) && !ReferenceEquals(this.Erase(part.Part), this.Erase(there))));
                gives |= carries && (m == inputs.Length || (part.Reads > 0 && (part.Place & StatedPlace.Writable) != 0));
            }
        }

        return opens && gives;
    }

    private static VTableDef? VTable(BoundType? type)
        => type is { Kind: BoundTypeKind.Semantics, Components: [{ Symbol: { } target }, ..] } ? VTableDef.Of(target) : null;

    // The instance that a virtual function of an object view's View Target is read under: at the struct that declares its slot.
    private Subst SlotInstance(BindingSymbol member, BoundType view)
    {
        var declaring = view.Components[0];
        while (!ReferenceEquals(declaring.Symbol, VTableDef.Owner(member)))
        {
            declaring = AdtDef.Base(this, declaring)!;
        }

        return this.Synthesized(member, declaring, [], []);
    }

    // The signature of a virtual function in an instance (SlotInstance), the receiver first; null where its declaration did not bind, whose record
    // stands there.
    private BoundType? SlotSignature(BindingSymbol member, Subst subst)
    {
        var result = this.Signature(member, subst, CallRetention.ResultOutput, out var count);
        var inputs = new BoundType[count];
        for (var slot = 0; slot < count && result is not null; slot++)
        {
            if (this.Signature(member, subst, slot, out _) is not { } input)
            {
                return null;
            }

            inputs[slot] = input;
        }

        return result is null ? null : this.Intern(BoundTypeKind.Function, null, SemanticsKind.Owner, [count == 0 ? BoundType.Unit : this.Tuple(inputs), result]);
    }
}
