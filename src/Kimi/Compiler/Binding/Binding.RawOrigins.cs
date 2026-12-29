// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Compiler;

// Raw Origins (SPEC 5.7, 5.2.1 condition 3; DECISIONS BU-24, R4-M105): the Origin a raw layer states (BoundType.RawOrigin), the owning
// mark (`{own}`) or none. It marks the layer's position, not a value's Origin, so no fit relates two raw layers' Origins; it grants
// no access and decides no access error (the owner, 2026-10-22: no access through a raw pointer is a compile-time error; condition 3
// bounds it at run time).
// - Responsibility: the written raw Origin in every position, the owning mark or InvalidOrigin (WrittenRawOrigin); the step of a raw
//   layer (StepOf: Own at the owning mark, else Address, which the hold walk reads), which retention and A5 read; what a `raw{own}`
//   layer admits past it (SelfAdmitted); a `raw{own}` layer read and written as `raw/T` (ReadHolder); whether a write puts a pointer
//   in a `raw{own}` layer (WritesHolder, the unsafe-context write rule's one judgment, which JudgeHolderWrite records at a write
//   expression and the standard `set` bridge reads; R7-M195) or an exclusive borrow lends its Place
//   (JudgeHolderBorrow); and a Type with every raw layer's Origin dropped (WithoutRawOrigins): AdtDef's view of an instance's
//   stored Types (Instance, design-final §15; its kept parts keep them, DECISIONS BU-41); the old analysis's view at its Type
//   intake (the D5 exception, the owner's Q-O3, DECISIONS BU-24) went with that analysis at R6-check H10b.
// - Inputs: bound Types; the stored Field that a member access selects.
// - Outputs: raw Origins, steps, a write's and a borrow's judgment and its HolderWrite.
// - Invariants: Holder only in declared Field and payload Types, which every read replaces, and in an instance's kept parts, whose
//   readers read a raw layer by its step only (TyCtxt.StoredParts, DECISIONS BU-41), never in AdtDef's stored Types, so no relation,
//   premise, obligation or row names Holder (design-final §13 A2). A formed raw Origin is the Origin it is formed with; every step is
//   total, Own or Address, and only retention and the TyCtxt views read one, after Binding's last pass.
// - Files: this one (the Types without raw Origins); .Steps.cs (a raw layer's step, SelfAdmitted, a declaration's inline written Type);
//   .Written.cs (the written form); .Holder.cs (`raw{own}` layers read and written at a Place, a write's and a borrow's judgment).
// - Prohibitions: no region, Loan or retention facts, no Place walk, no access verdict, no message text.
public sealed partial class Binding
{
    // A Type with every raw layer's Origin dropped: AdtDef's view of an instance's stored Types (Instance; design-final §15; DECISIONS
    // BU-41). A part's result depends on the part alone, so each distinct part is erased once per call (DECISIONS BU-19, BU-58).
    internal BoundType? WithoutRawOrigins(BoundType? type)
    {
        if (type is null || !type.CarriesRawOrigin)
        {
            return type;
        }

        var query = this.rewrittenParts.Begin(this.storageVersion);
        try
        {
            return this.ErasedParts(type, query);
        }
        finally
        {
            this.rewrittenParts.End(query);
        }
    }

    // A component's result (WithoutRawOrigins), each distinct one carrying a raw Origin, so with components, erased once per query.
    private BoundType ErasedPart(BoundType part, uint query)
    {
        if (!part.CarriesRawOrigin)
        {
            return part;
        }

        if (!this.rewrittenParts.TryGet(part, query, out var result))
        {
            result = this.ErasedParts(part, query);
            this.rewrittenParts.Set(part, query, result);
        }

        return result!;
    }

    // A part carrying a raw Origin, its components erased first (WithoutRawOrigins).
    private BoundType ErasedParts(BoundType type, uint query)
    {
        var components = this.RentTypes(type.Components.Count);
        try
        {
            for (var i = 0; i < type.Components.Count; i++)
            {
                components[i] = this.ErasedPart(type.Components[i], query);
            }

            var parts = components.AsSpan(0, type.Components.Count);
            return type.IsPointer
                ? this.types.Pointer(parts[0]) : this.types.Rebuild(type, parts, type.Origin, (BoundOrigin[])type.OriginArguments);
        }
        finally
        {
            this.typeScratch.Return(components, clearArray: true);
        }
    }
}
