// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// The storage a value of a Type holds, SPEC 3.3.4's table (G416's unit S writes it; fact.md rows 1-21) one level at a time (DECISIONS
// BU-41, BU-58, BU-91).
// Responsibility: the one reading of a held part's step, flags and stater, each row a value of Hold.
// Inputs: the Type (the key a reader's memo holds).
// Outputs: a run appended to the caller's list, in stack order; true where the run is a struct's or enum's stored parts, whose storage
// verdict (PrepareTypeStorage, DECISIONS BU-12, BU-36) a reader that stops at Binding's Limit asks itself (Binding.Retention.Storage.cs,
// HeldRun): Holdings computes no verdict (PLAN G1854: each verdict walk interns up to 256 Types).
// Invariants: total over the Types Binding forms (SPEC 3, 8.1.1, 8.2.3): every form has a row, and a Type with none breaks Binding's
// formation contract and throws (NoRow, InternalInvariant), never an entry (PLAN G147 D-940); a function of the Type
// only, so each reader's memo stays sound (R4-M151); O(entries); allocates nothing when warm.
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
// scope. No reader tests `Semantics`, `Kind`, `IsAbstract` or a layer's Origin to decide a step, a flag or a
// stater.

/// <summary>A held part's path kind and its access (SPEC 15.6.2; DECISIONS BU-113).</summary>
internal enum HoldStep : byte
{
    /// <summary>A raw layer, which states no Origin (SPEC 5.7): the pointer reaches storage that the Type does not show.</summary>
    Address,

    /// <summary>An own step past a layer: an owning handle's payload, a collection's elements.</summary>
    Own,

    /// <summary>A shared dereference.</summary>
    Shared,

    /// <summary>An exclusive dereference.</summary>
    Exclusive,

    /// <summary>A part at the value's own address.</summary>
    Inline,

    /// <summary>A dependency with no Places and no access (SPEC 15.3.5): a Type argument.</summary>
    Loan,

    /// <summary>An environment certified at erasure, reached only through its callable.</summary>
    Erased,

    /// <summary>What a binding hides (SPEC 8.15.1).</summary>
    Abstract,
}

/// <summary>What the storage past a held part can hold (SPEC 15.6.4, 5.7).</summary>
internal enum HoldContent : byte
{
    /// <summary>Values of the part's Type, read on through that Type's entries.</summary>
    Its,

    /// <summary>Any value: a part Binding did not bind.</summary>
    Any,

    /// <summary>Values of the part's Type, read on as Its, and beside them any value of an `Owned` Type (SPEC 15.2.3): the object behind a
    /// view that does not show it whole (3.3.1). What is hidden there has no Origin but `static` (15.8.1), so it holds no Loan and no
    /// exclusive reference, and no argument is kept in it (15.6.4): only a borrow formed within the object's storage reads it. At the
    /// argument of a library Loan, beside its borrow's referent the storage that the holder reaches by raw pointers, whose Places no Type
    /// shows (15.3.5): only a borrow formed there reads it.</summary>
    Owned,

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

    /// <summary>With <see cref="Repeated"/>: elements of which there are none (SPEC 4.1, a constant length 0). No Place lies there, so no
    /// borrow of one is formed and nothing lies below; a view of the run is (SPEC 4.8.1: it Loans the whole array, also when empty), and a
    /// value a fill stores keeps its Loans (4.3.3).</summary>
    Empty = 8,
}

/// <summary>One part or layer a value of a Type holds: read on through <see cref="Binding.Holdings"/> with Part.</summary>
/// <param name="Part">The Type past the step; null for a part Binding did not bind.</param>
/// <param name="Step">The path kind and access.</param>
/// <param name="Holds">What the storage past the step can hold.</param>
/// <param name="Flags">The entry's marks.</param>
internal readonly record struct Hold(BoundType? Part, HoldStep Step, HoldContent Holds, HoldFlags Flags)
{
    /// <summary>Gets a value indicating whether a reader of what the value holds reads on through <see cref="Part"/> as a part of the value (SPEC 3.3.4,
    /// 15.3.5): a part at its address, an own step (an owning handle's payload, a collection's elements) or a Type
    /// argument. Every other entry is a layer or an erased or abstract part, which each reader decides.</summary>
    internal bool PassesOn => this.Step is HoldStep.Inline or HoldStep.Loan or HoldStep.Own;

    /// <summary>Gets a value indicating whether the entry is a safe reference layer (SPEC 3.3.4, 13.5.6): a shared or exclusive dereference
    /// through no raw layer, whose Part is the referent, storage the value names by its Loans, not its own.</summary>
    internal bool IsReference => this.Step is HoldStep.Shared or HoldStep.Exclusive && (this.Flags & HoldFlags.Raw) == 0;

    /// <summary>Gets the Type whose Places are all that lies past the entry, so that a borrow formed there is of one of them; null where the storage may
    /// have Places that no Type shows (<see cref="HoldContent.Owned"/>: an object whose View Target is not Sealed, a library Loan's argument), so that a
    /// borrow of any Type may be formed there, in either mode (SPEC 3.3.1, 15.6.4). The one answer to what stands behind a layer: every fit of a
    /// contract's composition reads it for a borrow formed past one, never the layer's own Type. A specialization's check (Converts) does not
    /// yet, and refuses what an open struct's view may lend.</summary>
    internal BoundType? Shown => this.Holds == HoldContent.Owned ? null : this.Part;
}

public sealed partial class Binding
{
    // SPEC 8.15.2: a run's entries read in a view, the one place an entry is (HeldRun, StoredRun): each entry of `into`
    // from `start` on has its Part read by CaseType in `cases`, so a reader reads a part of a formed instance in the
    // case where it reaches it; the identity on the empty view.
    internal void CaseEntries(List<Hold> into, int start, ReadOnlySpan<PairCase> cases)
    {
        for (var i = start; !cases.IsEmpty && i < into.Count; i++)
        {
            into[i] = into[i] with { Part = into[i].Part is { } part ? this.CaseType(part, cases) : null };
        }
    }

    // SPEC 3.3.4: what a value of a Type holds, one level: its entries appended to `into`. True where they are a
    // struct's or enum's stored parts (StoredHoldings), the Types a storage verdict concerns.
    internal bool Holdings(BoundType? type, List<Hold> into)
    {
        if (type is null)
        {
            into.Add(new(null, HoldStep.Inline, HoldContent.Any, HoldFlags.None)); // A part Binding did not bind (BU-36).
            return false;
        }

        if (TryPairLayer(type, out _, out var target))
        {
            this.PairHoldings(type, target, into);
            return false;
        }

        if (type.IsAbstract)
        {
            into.Add(new(type, HoldStep.Abstract, HoldContent.Premised, HoldFlags.None));
            return false;
        }

        switch (type.Kind)
        {
            case BoundTypeKind.Semantics when type is { IsPointer: true, Components: [var pointee] }:
                into.Add(new(pointee, HoldStep.Address, HoldContent.Its, HoldFlags.Raw)); // The pointee, whoever wrote the layer (SPEC 5.7, 15.6.4: it adds no reach).
                return false;
            case BoundTypeKind.Semantics when type.Components is [var referent]:
                Layer(type.Semantics, referent, HoldFlags.None, into);
                return false;
            case BoundTypeKind.Tuple:
                InlineParts(type, HoldFlags.None, into);
                return false;
            case BoundTypeKind.FixedArray:
                var count = type switch
                {
                    { LengthExpression: null, Length: 1 } => HoldFlags.None,
                    { LengthExpression: null, Length: 0 } => HoldFlags.Repeated | HoldFlags.Empty, // SPEC 4.1: no element.
                    _ => HoldFlags.Repeated,
                };
                InlineParts(type, count, into);
                return false;
            case BoundTypeKind.Closure:
                InlineParts(type, HoldFlags.None, into); // A function of the given Type; a fold asks with the body's environment.
                return false;
            case BoundTypeKind.Function:
                into.Add(new(null, HoldStep.Erased, HoldContent.Nothing, HoldFlags.None)); // Owned at U5 (G416 D6).
                return false;
            case BoundTypeKind.Slice when type.Components is [var elements]:
                Layer(SemanticsKind.Ref, elements, HoldFlags.Repeated, into);
                return false;
            case BoundTypeKind.Array when type.Components is [var element]:
                into.Add(new(element, HoldStep.Own, HoldContent.Its, HoldFlags.Repeated));
                return false;
            case BoundTypeKind.Dictionary when type.Components is [var key, var value]:
                into.Add(new(this.types.Tuple([key, value]), HoldStep.Own, HoldContent.Its, HoldFlags.Repeated));
                return false;
            case BoundTypeKind.Primitive when TyCtxt.CoreContent(type) is { } content:
                into.Add(new(content, HoldStep.Own, HoldContent.Its, HoldFlags.Repeated));
                return false;
            case BoundTypeKind.Primitive or BoundTypeKind.Range or BoundTypeKind.FunctionItem:
                return false;
            case BoundTypeKind.Nominal or BoundTypeKind.Constructed:
                return this.NominalHoldings(type, into);
            default:
                throw NoRow(type);
        }
    }

    // A Type with no row: a broken formation contract (the header's premise), never an entry.
    private static InvalidOperationException NoRow(BoundType type)
        => new($"`{type}` has no Holdings row (InternalInvariant; PLAN G147 D-940).");

    // SPEC 8.1.1, 3.3.1: a layer's entry by its Semantics (a pair layer's case by the same table), the reference and view partition.
    // Behind an object layer an open struct may be the base of a derived object (3.3.1: only a Sealed View Target proves the payload
    // complete; 6.4.5), so the entry holds Owned; what an abstract Target hides is its own entry's (Premised).
    private static void Layer(SemanticsKind semantics, BoundType target, HoldFlags flags, List<Hold> into)
    {
        var (step, marks) = semantics switch
        {
            SemanticsKind.Owner => (HoldStep.Inline, HoldFlags.None),
            SemanticsKind.Ref or SemanticsKind.ObjRef => (HoldStep.Shared, HoldFlags.None),
            SemanticsKind.Uniq or SemanticsKind.ObjUniq => (HoldStep.Exclusive, HoldFlags.None),
            SemanticsKind.Obj => (HoldStep.Own, HoldFlags.None),
            SemanticsKind.Rc or SemanticsKind.Arc => (HoldStep.Own, HoldFlags.ReadOnly),
            SemanticsKind.Raw => (HoldStep.Exclusive, HoldFlags.Raw), // A pair's raw case, unstepped until PLAN G416 U3b: no dereference.
            _ => throw new InvalidOperationException($"Semantics {semantics} has no layer row (InternalInvariant; PLAN G147 D-940)."),
        };
        var derived = (semantics.ToMask() & (SemanticsMask.Object | SemanticsMask.ObjectBorrow)) != 0 && target.Symbol?.Declaration is { } core && IsOpenStruct(core);
        into.Add(new(target, step, derived ? HoldContent.Owned : HoldContent.Its, marks | flags));
    }

    // A Tuple's components, a fixed array's element, a Closure's environment bindings: each at the value's own address.
    private static void InlineParts(BoundType value, HoldFlags flags, List<Hold> into)
    {
        for (var i = 0; i < value.Components.Count; i++)
        {
            into.Add(new(value.Components[i], HoldStep.Inline, HoldContent.Its, flags));
        }
    }

    // A nominal Type's Type arguments (row 3b, SPEC 15.3.5: a dependency, no Places). A library Loan's argument also stands for storage whose
    // Places no Type shows (SPEC 15.3.5, 15.6.4; PLAN G2594): HoldContent.Owned. A view has a layer's row (NominalHoldings), not
    // its Loan's: its Type shows its Places, its elements.
    private static void TypeArguments(BoundType type, List<Hold> into)
    {
        var holds = type.Symbol?.LibraryDeclaration == KimiDeclarationId.Loan ? HoldContent.Owned : HoldContent.Its;
        for (var i = 0; i < type.Components.Count; i++)
        {
            into.Add(new(type.Components[i], HoldStep.Loan, holds, HoldFlags.None));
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
                Layer(semantics, target, HoldFlags.None, into);
            }
        }
    }

    // A nominal Type: a UniqSlice as a view; a struct or enum; a Contract, which only a projection's components name, by its Type arguments.
    private bool NominalHoldings(BoundType type, List<Hold> into)
    {
        if (type is { Symbol.LibraryDeclaration: KimiDeclarationId.UniqSlice, Components: [var elements], OriginArguments: [_] })
        {
            Layer(SemanticsKind.Uniq, elements, HoldFlags.Repeated, into);
            return false;
        }

        if (AdtDef.IsStruct(type) || AdtDef.IsEnum(type))
        {
            this.StoredHoldings(type, into);
            return true;
        }

        if (type.Symbol?.Declaration is ContractKoto)
        {
            TypeArguments(type, into);
            return false;
        }

        throw NoRow(type);
    }

    // A struct's or enum's Type arguments, base, Fields and every substituted Case's payloads, in the instance's stored Types.
    private void StoredHoldings(BoundType type, List<Hold> into)
    {
        TypeArguments(type, into);
        var stored = this.Instance(type);
        if (stored.Base is { } parent)
        {
            Stored(parent, into);
        }

        foreach (var field in stored.Fields)
        {
            Stored(field, into);
        }

        foreach (var payload in stored.Cases)
        {
            for (var i = 0; i < payload?.Components.Count; i++)
            {
                Stored(payload.Components[i], into);
            }
        }

        static void Stored(BoundType? part, List<Hold> into) => into.Add(new(part, HoldStep.Inline, part is null ? HoldContent.Any : HoldContent.Its, HoldFlags.None));
    }
}
