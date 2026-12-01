// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// The storage a value of a Type holds, SPEC 3.3.4's table (G416's unit S writes it; fact.md rows 1-21) one level at a time (DECISIONS
// BU-41, BU-46, BU-58, BU-91).
// Responsibility: the one reading of a held part's step, flags and stater, each row a value of Hold.
// Inputs: the Type and, for a stored part, the Type its declaration writes there and the holding instance (the keys a reader's memo holds).
// Outputs: a run appended to the caller's list, in stack order; false at Binding's Limit (a struct's or enum's storage past its limits),
// whose entries stay published: a reader with a bound of its own reads them, a fold reads false first.
// Invariants: total over the Types Binding forms (SPEC 3, 8.1.1, 8.2.3): every form has a row, and a Type with none breaks Binding's
// formation contract and throws (NoRow, InternalInvariant), never an entry, so Holdings never gives HoldStep.Unsupported (PLAN G147
// D-940); a function of (type, written, holder) only, so each reader's memo stays sound (R4-M151); O(entries); allocates nothing when
// warm. A stored raw layer's step is DeclaredStep's, the one function StoredStep's path query reads, so the per-level and per-path
// answers cannot disagree.
// Formation premise, the facts the throw rests on, each published by its owner: a `Semantics`, Slice, Array or Dictionary kind has the
// component count its kind fixes, except a library declaration's own unapplied `symbol.Type` (Indexing), which no value has (SPEC 9.7:
// BindContainerReference and BindConstructedType apply every written position's arity); a `Semantics` layer's Semantics is built in (a
// pair's Semantics parameter is a Parameter, a SemanticsApplication or a SemanticsAdaptation, rows before the switch); a nominal is an
// `owner` struct, enum, UniqSlice or Contract, except a group's Type, which only an environment is: a group qualifier's
// (BindContainerQualifier), a construction qualifier naming a group through a member access (ConstructionTargetType) and a nested
// declaration's under a group parent (SelfType). None is a value's, a stored part's, a declared signature's or a body view's Type: no Type
// position admits a group, whose symbol is a Container (Indexing; SPEC 9.2) that BindNamedType rejects, and a written
// argument list on a group meets BindConstructedType's arity check (SPEC 6.1: no own parameters).
// Must not: decide a fit, a row, a Loan or a write fact; read a call's argument, a solved Origin, the premise closure or a signature's
// scope (an output fold steps every raw layer by RawStepAt, the cap of a contract's walk, DECISIONS BU-113);
// read a raw Origin itself. No reader tests `Semantics`, `Kind`, `IsAbstract` or a layer's Origin to decide a step, a flag or a stater.

/// <summary>A held part's path kind and its access (SPEC 15.6.2, 5.2.1 condition 3, 5.7; DECISIONS BU-24, BU-113). The five values
/// a raw layer takes come first, in the order SignatureStep's join reads; the step of a stored raw layer is an over-approximation that the safe
/// analyses read and no diagnostic reads (<see cref="Binding.StepOf"/>, <see cref="Binding.StoredStep"/>,
/// <see cref="Binding.RawStepAt"/>).</summary>
internal enum HoldStep : byte
{
    /// <summary>A raw layer stating no Origin: the pointer reaches what its value carries, storage the layer does not state.</summary>
    Address,

    /// <summary>An own step past a layer: `during self` in a stored shape, an owning handle's payload, a collection's elements.</summary>
    Own,

    /// <summary>`during static`: static storage.</summary>
    Static,

    /// <summary>A shared dereference. A raw layer has read authority only: a Field's or Case payload's layer stating a slot whose Loan
    /// requirement is `ref` in every case its holder selects, a layer the walked signature declares whose Origin its declared inputs state
    /// only by shared borrows and `ref` slots, or a Type argument's layer whose Origin its binder states so.</summary>
    Shared,

    /// <summary>An exclusive dereference. At a raw layer, any other Origin: a write through the pointer may be defined.</summary>
    Exclusive,

    /// <summary>A part at the value's own address.</summary>
    Inline,

    /// <summary>A dependency with no Places and no access (SPEC 15.3.5): a Type argument.</summary>
    Loan,

    /// <summary>An environment certified at erasure, reached only through its callable.</summary>
    Erased,

    /// <summary>What a binding hides (SPEC 8.15.1).</summary>
    Abstract,

    /// <summary>OwnLayers' undecided step: a part Binding did not bind and a `during self` layer read through a U2 path (PLAN D-947);
    /// Holdings never gives it.</summary>
    Unsupported,
}

/// <summary>What the storage past a held part can hold (SPEC 15.6.4, 5.7).</summary>
internal enum HoldContent : byte
{
    /// <summary>Values of the part's Type, read on through that Type's entries.</summary>
    Its,

    /// <summary>Any value: storage a raw layer does not state, or a part Binding did not bind.</summary>
    Any,

    /// <summary>Any value whose Origins are in the holder's set.</summary>
    AnyOf,

    /// <summary>Any value of an `Owned` Type (SPEC 15.2.3).</summary>
    Owned,

    /// <summary>What the Referent Types of the borrows the layer's Origin belongs to admit (SPEC 5.7 Origins).</summary>
    Members,

    /// <summary>SPEC 15.6.4's abstract-Type sentence.</summary>
    Premised,

    /// <summary>Nothing a reader tracks.</summary>
    Nothing,
}

/// <summary>A held part's marks, each with its readers.</summary>
[Flags]
internal enum HoldFlags : byte
{
    /// <summary>No mark.</summary>
    None = 0,

    /// <summary>A raw layer states the entry: Places past it are of any Type whose bytes fit (SPEC 5.2).</summary>
    Raw = 1,

    /// <summary>An rc or arc view: no mutation through it but the destruction its final release runs (SPEC 15.6.2, 16.3.3).</summary>
    ReadOnly = 2,

    /// <summary>Elements whose number may be other than one.</summary>
    Repeated = 4,

    /// <summary>On an <see cref="HoldContent.AnyOf"/> entry: some Origin of its set may keep an exclusive Loan.</summary>
    ExclusiveOrigin = 8,

    /// <summary>With <see cref="Repeated"/>: elements of which there are none (SPEC 4.1, a constant length 0). No Place lies there, so no
    /// borrow of one is formed and nothing lies below; a view of the run is (SPEC 4.8.1: it Loans the whole array, also when empty), and a
    /// value a fill stores keeps its Loans (4.3.3).</summary>
    Empty = 16,
}

/// <summary>One part or layer a value of a Type holds: read on through <see cref="Binding.Holdings"/> with (Part, Written, Holder).</summary>
/// <param name="Part">The Type past the step; null for storage no Type states (AnyOf) and a part Binding did not bind.</param>
/// <param name="Step">The path kind and access.</param>
/// <param name="Holds">What the storage past the step can hold.</param>
/// <param name="Flags">The entry's marks.</param>
/// <param name="Written">The Type a declaration writes there.</param>
/// <param name="Holder">The instance holding the stored part.</param>
internal readonly record struct Hold(BoundType? Part, HoldStep Step, HoldContent Holds, HoldFlags Flags, BoundType? Written, BoundType? Holder)
{
    /// <summary>Gets a value indicating whether a reader of what the value holds reads on through <see cref="Part"/> as a part of the value (SPEC 3.3.4,
    /// 15.3.5): a part at its address, an own step through no raw layer (an owning handle's payload, a collection's elements) or a Type
    /// argument. Every other entry is a layer or an erased or abstract part, which each reader decides; the holding walks
    /// (MirTypes.HoldsLoans, Binding's hold walk) read this one row.</summary>
    internal bool PassesOn => this.Step is HoldStep.Inline or HoldStep.Loan || (this.Step == HoldStep.Own && (this.Flags & HoldFlags.Raw) == 0);

    /// <summary>Gets a value indicating whether the entry is a safe reference layer (SPEC 3.3.4, 13.5.6): a shared or exclusive dereference
    /// through no raw layer, whose Part is the referent, storage the value names by its Loans, not its own.</summary>
    internal bool IsReference => this.Step is HoldStep.Shared or HoldStep.Exclusive && (this.Flags & HoldFlags.Raw) == 0;
}

public sealed partial class Binding
{
    // SPEC 8.15.2: a run's entries read in a view, the one place an entry is (HeldRun, StoredRun, TyCtxt.Holdings): each entry of `into`
    // from `start` on has its Part, Written and Holder read by CaseType in `cases`, so a reader reads a part of a formed instance in the
    // case where it reaches it; the identity on the empty view.
    internal void CaseEntries(List<Hold> into, int start, ReadOnlySpan<PairCase> cases)
    {
        for (var i = start; !cases.IsEmpty && i < into.Count; i++)
        {
            var entry = into[i];
            into[i] = entry with
            {
                Part = entry.Part is { } part ? this.CaseType(part, cases) : null,
                Written = entry.Written is { } written ? this.CaseType(written, cases) : null,
                Holder = entry.Holder is { } holder ? this.CaseType(holder, cases) : null,
            };
        }
    }

    // SPEC 3.3.4: what a value of a Type holds, one level: its entries appended to `into`, stated by the Type or, for a stored part, by the
    // declaration writing it there. False at Binding's Limit.
    internal bool Holdings(BoundType? type, BoundType? written, BoundType? holder, List<Hold> into)
    {
        if (type is null)
        {
            into.Add(new(null, HoldStep.Inline, HoldContent.Any, HoldFlags.None, written, holder)); // A part Binding did not bind (BU-36).
            return true;
        }

        if (TryPairLayer(type, out _, out var target))
        {
            this.PairHoldings(type, target, into);
            return true;
        }

        if (type.IsAbstract)
        {
            into.Add(new(type, HoldStep.Abstract, HoldContent.Premised, HoldFlags.None, written, holder));
            return true;
        }

        switch (type.Kind)
        {
            case BoundTypeKind.Semantics when type is { IsPointer: true, Components: [var pointee] }:
                this.RawHoldings(type, pointee, written, holder, into);
                return true;
            case BoundTypeKind.Semantics when type.Components is [var referent]:
                Layer(type.Semantics, referent, HoldFlags.None, holder, into);
                return true;
            case BoundTypeKind.Tuple:
                InlineParts(type, written, holder, HoldFlags.None, into);
                return true;
            case BoundTypeKind.FixedArray:
                var count = type switch
                {
                    { LengthExpression: null, Length: 1 } => HoldFlags.None,
                    { LengthExpression: null, Length: 0 } => HoldFlags.Repeated | HoldFlags.Empty, // SPEC 4.1: no element.
                    _ => HoldFlags.Repeated,
                };
                InlineParts(type, written, holder, count, into);
                return true;
            case BoundTypeKind.Closure:
                InlineParts(type, null, null, HoldFlags.None, into); // A function of the given Type; a fold asks with the body's environment.
                return true;
            case BoundTypeKind.Function:
                into.Add(new(null, HoldStep.Erased, HoldContent.Nothing, HoldFlags.None, null, null)); // Owned at U5 (G416 D6).
                return true;
            case BoundTypeKind.Slice when type.Components is [var elements]:
                Layer(SemanticsKind.Ref, elements, HoldFlags.Repeated, null, into);
                return true;
            case BoundTypeKind.Array when type.Components is [var element]:
                into.Add(new(element, HoldStep.Own, HoldContent.Its, HoldFlags.Repeated, null, holder));
                return true;
            case BoundTypeKind.Dictionary when type.Components is [var key, var value]:
                into.Add(new(this.types.Tuple([key, value]), HoldStep.Own, HoldContent.Its, HoldFlags.Repeated, null, holder));
                return true;
            case BoundTypeKind.Primitive when TyCtxt.CoreContent(type) is { } content:
                into.Add(new(content, HoldStep.Own, HoldContent.Its, HoldFlags.Repeated, null, holder));
                return true;
            case BoundTypeKind.Primitive or BoundTypeKind.Range or BoundTypeKind.FunctionItem:
                return true;
            case BoundTypeKind.Nominal or BoundTypeKind.Constructed:
                return this.NominalHoldings(type, holder, into);
            default:
                throw NoRow(type);
        }
    }

    // A Type with no row: a broken formation contract (the header's premise), never an entry.
    private static InvalidOperationException NoRow(BoundType type)
        => new($"`{type}` has no Holdings row (InternalInvariant; PLAN G147 D-940).");

    // SPEC 8.1.1, 3.3.1: a layer's entry by its Semantics (a pair layer's case by the same table), the reference and view partition.
    // An object view of an abstract or open Target adds the remainder at U5 (G416 §0).
    private static void Layer(SemanticsKind semantics, BoundType target, HoldFlags flags, BoundType? holder, List<Hold> into)
    {
        var (step, marks) = semantics switch
        {
            SemanticsKind.Owner => (HoldStep.Inline, HoldFlags.None),
            SemanticsKind.Ref or SemanticsKind.ObjRef => (HoldStep.Shared, HoldFlags.None),
            SemanticsKind.Uniq or SemanticsKind.ObjUniq => (HoldStep.Exclusive, HoldFlags.None),
            SemanticsKind.Obj => (HoldStep.Own, HoldFlags.None),
            SemanticsKind.Rc or SemanticsKind.Arc => (HoldStep.Own, HoldFlags.ReadOnly),
            SemanticsKind.Raw => (HoldStep.Exclusive, HoldFlags.Raw), // A pair's raw case, unstepped until U3b: not Holds' Members.
            _ => throw new InvalidOperationException($"Semantics {semantics} has no layer row (InternalInvariant; PLAN G147 D-940)."),
        };
        into.Add(new(target, step, HoldContent.Its, marks | flags, null, holder));
    }

    // A Tuple's components, a fixed array's element, a Closure's environment bindings: each at the value's own address, by the Type the
    // declaration writes at its inline position.
    private static void InlineParts(BoundType value, BoundType? written, BoundType? holder, HoldFlags flags, List<Hold> into)
    {
        for (var i = 0; i < value.Components.Count; i++)
        {
            into.Add(new(value.Components[i], HoldStep.Inline, HoldContent.Its, flags, InlinePart(written, i), holder));
        }
    }

    // The one enumeration of what a `during self` layer's AnyOf entry admits (row 13): any value of the holder's Origin arguments, U4 widening
    // it to every Origin of its Type. Each fold reads this, never the arguments.
    private static IReadOnlyList<BoundOrigin> AnyOfOrigins(BoundType holder) => holder.OriginArguments;

    // A nominal Type's Type arguments (row 3b, SPEC 15.3.5: a dependency, no Places).
    private static void TypeArguments(BoundType type, BoundType? holder, List<Hold> into)
    {
        for (var i = 0; i < type.Components.Count; i++)
        {
            into.Add(new(type.Components[i], HoldStep.Loan, HoldContent.Its, HoldFlags.None, null, holder));
        }
    }

    // SPEC 8.1.1: a pair layer holds one entry per admitted case.
    private void PairHoldings(BoundType type, BoundType target, List<Hold> into)
    {
        var admitted = this.LayerAdmitted(type);
        foreach (var semantics in PairCases)
        {
            if ((admitted & semantics.ToMask()) != 0)
            {
                Layer(semantics, target, HoldFlags.None, null, into);
            }
        }
    }

    // SPEC 5.7, 5.2: what a raw layer reaches, by its step (DeclaredStep): `self` the pointee and, by the holder's Origin arguments, any
    // value of them, else its Type arguments (SelfAdmitted); `static` the pointee; any other Origin what the borrows it belongs to admit;
    // none the pointee, or, where a declaration wrote the layer at any depth of a kept part (TyCtxt.RawStated, BU-46), storage it does not
    // state.
    private void RawHoldings(BoundType layer, BoundType pointee, BoundType? written, BoundType? holder, List<Hold> into)
    {
        switch (this.DeclaredStep(layer, written, holder))
        {
            case HoldStep.Own:
                into.Add(new(pointee, HoldStep.Own, HoldContent.Its, HoldFlags.Raw, null, null));
                if (SelfAdmitted(holder, out var arguments))
                {
                    into.Add(new(null, HoldStep.Own, HoldContent.AnyOf, HoldFlags.Raw | HoldFlags.ExclusiveOrigin, null, holder));
                }

                for (var i = 0; i < arguments.Count; i++)
                {
                    into.Add(new(arguments[i], HoldStep.Own, HoldContent.Its, HoldFlags.Raw, null, null));
                }

                break;
            case HoldStep.Static:
                into.Add(new(pointee, HoldStep.Static, HoldContent.Its, HoldFlags.Raw, null, null));
                break;
            case HoldStep.Address:
                into.Add(new(pointee, HoldStep.Address, TyCtxt.RawStated(layer) ? HoldContent.Any : HoldContent.Its, HoldFlags.Raw, null, null));
                break;
            case var step:
                into.Add(new(pointee, step, HoldContent.Members, HoldFlags.Raw, null, null));
                break;
        }
    }

    // A nominal Type: a UniqSlice as a view; a struct or enum; a Contract, which only a projection's components name, by its Type arguments.
    private bool NominalHoldings(BoundType type, BoundType? holder, List<Hold> into)
    {
        if (type is { Symbol.LibraryDeclaration: KimiDeclarationId.UniqSlice, Components: [var elements], OriginArguments: [_] })
        {
            Layer(SemanticsKind.Uniq, elements, HoldFlags.Repeated, null, into);
            return true;
        }

        if (AdtDef.IsStruct(type) || AdtDef.IsEnum(type))
        {
            return this.StoredHoldings(type, holder, into);
        }

        if (type.Symbol?.Declaration is ContractKoto)
        {
            TypeArguments(type, holder, into);
            return true;
        }

        throw NoRow(type);
    }

    // A struct's or enum's Type arguments, base, Fields and every substituted Case's payloads, in the instance's kept parts, each holding
    // through the Type its declaration writes there.
    private bool StoredHoldings(BoundType type, BoundType? holder, List<Hold> into)
    {
        var readable = this.Readable(type, this.PrepareTypeStorage(type));
        TypeArguments(type, holder, into);
        var stored = this.Instance(type);
        var adt = type.Symbol!.Adt!;
        if (stored.PartsBase is { } parent)
        {
            into.Add(new(parent, HoldStep.Inline, HoldContent.Its, HoldFlags.None, null, null));
        }

        for (var i = 0; AdtDef.IsStruct(type) && i < adt.Fields.Length; i++)
        {
            Stored(stored.Parts[i], WrittenType(adt.Fields[i]), type, into);
        }

        for (var i = 0; AdtDef.IsEnum(type) && i < stored.Parts.Length; i++)
        {
            for (var j = 0; stored.Parts[i] is { } payloads && adt.Cases[i] is { } selected && j < selected.Payload.Length; j++)
            {
                Stored(payloads.Components[j], WrittenType(selected.Payload[j]), type, into);
            }
        }

        return readable;

        static void Stored(BoundType? part, BoundType? written, BoundType holder, List<Hold> into)
            => into.Add(new(part, HoldStep.Inline, part is null ? HoldContent.Any : HoldContent.Its, HoldFlags.None, written, holder));
    }
}
