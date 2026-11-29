// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Raw Origins (SPEC 5.7, 5.2.1 condition 3; DECISIONS BU-24, R4-M105): the Origin a raw layer states, BoundType.RawOrigin. It states which
// storage a pointer reaches and where a call may store through it; it grants no access and decides no access error (the owner,
// 2026-10-22: no access through a raw pointer is a compile-time error; condition 3 bounds it at run time).
// - Responsibility: the written raw Origin in every position, the atom its name binds (WrittenRawOrigin), judged once after the last
//   requirement fixed point (InvalidRawOrigin, from ValidateOriginRequirements: a slot Phantom in a case its Type selects, also through
//   a written projection; an atom no borrow holds; a pair input admitting a non-borrow case); the step of a raw layer (StepOf, by its
//   Origin's kind; DeclaredStep over StoredLayer, a Field's or Case payload's layer in the instance's kept part, in the cases that
//   instance selects, which StoredStep and the hold walk read; RawStepAt, a layer a contract's walk meets by its position,
//   over SignatureStep, the walked signature's declared layer, and BinderStep, an Origin where it is bound; DECISIONS BU-113), which
//   retention and A5 read, and the borrows its Origin belongs to, at one arm by the layer's position (within a scope, RawMembers, which
//   InvalidRawOrigin also reads; or where the Origin is bound, AtomMembers, through retention's BinderReading and A5's StoredMembers),
//   each slot keeper walked once, a keeper cycle that changes its Type arguments, an Origin kind without a row or a raw layer's region
//   slot an unanswered one (CallRetention.Limit, A5's OwnershipDepthLimit_Kd at the call, R4-M153), never a silent stop; the named
//   limits a layer's Origin's limit marks give (Marks, one reader of Binding.AtomMarks; LimitsDeclared, LimitsBinder: A5's false,
//   retention's binder reading with no members); the Origin a `during self` layer is read with at a Place (ReadHolder); a layer's
//   OwnedOrigins member (OwnedOrigin); the relations with an unstated end (UnstatedRelation, rulings S4); the allowlist of a `during self`
//   layer's Place reached through no dereference (JudgeHolderPlace, OQ-R1 (a)), which with ReadHolder reads one decision, whether a
//   constructor's or drop's receiver holds the layer (ReceiverHolds); the borrows keeping a declared slot (Keepers, D15);
//   and a Type with every raw layer's Origin dropped (WithoutRawOrigins): AdtDef's view of an instance's stored Types (Instance,
//   design-final §15; its kept parts keep them, DECISIONS BU-41); the old analysis's view at its Type intake (the D5 exception, the
//   owner's Q-O3, DECISIONS BU-24) went with that analysis at R6-check H10b.
// - Inputs: bound Types; a declaration's schema and keepers after the requirement fixed point; a signature's input Types; PathOrigin.
// - Outputs: raw Origins, steps, member borrows, relation verdicts and the OriginRelation failure facts of the allowlist.
// - Invariants: Holder only in declared Field and payload Types, which every read replaces, and in an instance's kept parts, whose
//   readers read a raw layer by its step only (TyCtxt.StoredParts, DECISIONS BU-41), never in AdtDef's stored Types; Unstated in
//   relations and their records and, marking a layer its declaration writes without `during`, on raw layers of an instance's kept parts
//   (Binding.WithUnstatedOrigins, the one producer, DECISIONS BU-46), whose readers read it by its step and TyCtxt.RawStated, never in
//   any other Type (MirValidator's Local row checks a MIR local's), so no premise, obligation or row names Holder or Unstated
//   (design-final §13 A2). A formed raw Origin is the Origin it is formed with; every step is total and never Shared by default, and only
//   retention and the TyCtxt views read one, after Binding's last pass.
// - Files: this one (relations, claim fits, the Types without raw Origins); .Steps.cs (a raw layer's step and its readers); .Written.cs (the written
//   forms and their judgment); .Holder.cs (`during self` layers read and written at a Place); .Keepers.cs (member borrows and slot keepers);
//   .Borrows.cs (the borrows each body Borrow atom belongs to, formed with each Borrow, and the published claims' marks).
// - Prohibitions: no region, Loan or retention facts beyond the member borrows, no Place walk of its own (PathOrigin is PlaceAuthority's),
//   no access verdict, no message text.
public sealed partial class Binding
{
    // The member borrows a step or a retention walk is reading (RawMembers), in stack order: each reader truncates to where it started.
    private readonly List<RawMember> rawMembers = new();

    // SPEC 5.4, 5.7: whether a conversion stating `claimed` is a fit: the premises prove that its operand's Origin, none for an
    // unstated pointer or an address, outlives the claimed one.
    internal bool ClaimFits(ConversionKoto claim, BoundOrigin claimed)
        => this.ProvesOriginOutlives(claim.Left.BoundType?.RawOrigin ?? BoundOrigin.Unstated, claimed, claim);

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

    // SPEC 15.2.3, 5.7: a layer's member of OwnedOrigins: its Origin, or its raw Origin other than `self`.
    private static BoundOrigin? OwnedOrigin(BoundType type) => type.Origin ?? (type.RawOrigin is { Kind: not OriginKind.Holder } raw ? raw : null);

    // SPEC 5.7 (rulings S4): a raw layer without `during` counts as stating an Origin every Origin outlives: `x outlives Unstated`
    // holds and `Unstated outlives x`, x another Origin, is Refuted; null for a relation without an Unstated end.
    private static bool? UnstatedRelation(BoundOrigin longer, BoundOrigin shorter) => (longer.Kind, shorter.Kind) switch
    {
        (_, OriginKind.Unstated) => true,
        (OriginKind.Unstated, _) => false,
        _ => null,
    };

    // Whether two Types are one Type but for the Origins their raw layers state, which a contract compares by subtyping (SPEC 15.3.7).
    private bool SameExceptRawOrigins(BoundType a, BoundType b)
    {
        if (ReferenceEquals(a, b))
        {
            return true;
        }

        if (a.IsPointer ? !b.IsPointer : !this.types.SameExceptOrigins(a, b) || !ReferenceEquals(a.Origin, b.Origin))
        {
            return false;
        }

        var (left, right) = (this.PartsOf(a), this.PartsOf(b));
        for (var i = 0; !a.IsPointer && i < left.Origins.Count; i++)
        {
            if (!ReferenceEquals(left.Origins[i], right.Origins[i]))
            {
                return false;
            }
        }

        for (var i = 0; i < left.Types.Count; i++)
        {
            if (!this.SameExceptRawOrigins(left.Types[i], right.Types[i]))
            {
                return false;
            }
        }

        return true;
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

    // SPEC 5.6, 5.7 (D14): the raw Origin the argument of a callee's Within parameter (KimiLibraryCatalog.Within) states before its fit to
    // the parameter, with that argument; null when the callee has no such parameter or the argument states none.
    private BoundOrigin? StatedWithin(FunctionKoto selected, ReadOnlySpan<BoundArgumentOperation> operations, out Koto argument)
    {
        argument = null!;
        var within = KimiLibraryCatalog.Within(selected.BoundSymbol);
        for (var i = 0; i < operations.Length && within >= 0; i++)
        {
            if (operations[i] is { ParameterIndex: var parameter, Source: { } source, AdaptedType.RawOrigin: { } stated } && parameter == within)
            {
                argument = source;
                return stated;
            }
        }

        return null;
    }
}
