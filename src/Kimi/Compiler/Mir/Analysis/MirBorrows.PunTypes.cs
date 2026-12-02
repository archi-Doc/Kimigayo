// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using SemanticsKind = Kimi.Compiler.Parsing.SemanticsKind;

namespace Kimi.Compiler.Mir;

// A5's pun rule, its judgement over Types (PLAN G667c; contract in MirBorrows.Puns.cs; SPEC 4.1, 4.4.2, 5.2, 5.3, 6.7.1, IMPL 21.1).
// Responsibility: what a write of a Type does at a Place of a Type and a Position. The leading chain of a Type: the Type, then the part
// the specification places at its own address, repeatedly (TyCtxt.Leading, Binding's one step: a fixed array's element, a C-layout
// struct's first Field); its grid rows: the Type and the element rows reached through element rows; its end: its last row where every
// step to it holds. One reading of a length (Sized; SPEC 4.1: a fixed array's size is N x stride; 5.2: a punned Place is
// positive-sized) serves both sides: a Place that holds no raw pointer's byte is never punned (PlaceBytes), a written Type holds a
// Scalar by it (Scalar, Within), and a length that is no constant is not established, so no pun is decided over one on either side
// (SPEC 4.4.2). One judge (Designated): the Place's own Type (off the Place's address it leaves the Place's storage), or, on, a chain
// row's: typed. Any other write is a pun only where it must overlap a raw pointer of the Place (SPEC 15.6: a write through its address
// is in it): the Place's grid rows end at a raw pointer (every byte of it is a pointer's), or, on, its chain ends at one and the
// written Type's at a Scalar (the write's first byte is a Scalar's on the pointer's first), every length on the way a constant above
// 0; an abstract written part is a Scalar there (Scalar) and no other row decides it. Else it is undecided, a pun or none as the
// layout places it (IMPL 21.1). One step rule (Step) keeps or loses a Position.
// Two walks reach a Type's inline parts, by what a missing part would cost. PlaceBytes and Scalar answer what bytes a Type has: a
// part they miss would remove a holder or a written Scalar, so they read only the stored Types a Type's own structure fixes
// (Components, AdtDef's Fields, base and Case payloads) with Sized. For PlaceBytes every other Type answers "may" (Extent.Open), a
// Closure included (its environment is the body's reading, R4-M148); for Scalar an abstract part is a binding's, a Scalar of any
// size among them (SPEC 8.15.1), and a Type that is not punnable (SPEC 5.2, TyCtxt.Punnable) holds none. Within and Scalared read
// the raw Places within a written Type (SPEC 5.2: its Fields and elements; TyCtxt.RawPlaces, the one statement), an array of no
// element cut by Within's array row (Sized); a part they miss would drop a write, so where RawPlaces answers Empty, or Undecided with
// no row published, they add the written side (O-220 (a), O-231 (a)): its by-value parts (Holdings' Inline entries: an enum's Case
// payloads, a Closure's environment, an owner layer's target), each off; no other entry writes there: an erased environment (no raw
// Place lies within a Function value, SPEC 5.2), a layer, an abstract part's own entry (Scalar's abstract row judged the part).
// Must not: test a Type's Kind or an AdtDef fact for the chain's step (TyCtxt.Leading's); read Binding's holdings for the bytes a Place
// has (they state the Loans and layers a value carries); decide SPEC 5.2's punnable set (TyCtxt.Punnable's).
internal sealed partial class MirBorrows
{
    private readonly List<Hold> punHolds = []; // Holdings' scratch (WrittenBeside, Scalared), a stack.
    private readonly List<RawPlace> punRaw = []; // RawPlaces' scratch (Within, Scalared), a stack.

    // How much of what is asked a Type holds, in rising order; a pun is decided only over Positive. For the chain's step from a row it is
    // the one reading of a length (Sized; SPEC 4.1: a fixed array's size is N x stride; 5.2: a punned Place is positive-sized), for
    // the holder and the written Type alike.
    private enum Extent : byte
    {
        // Nothing: a fixed array of a constant length 0 has no element, no byte.
        None,

        // Not established: a length that is no constant (SPEC 4.4.2: the body is checked for every binding that meets the public
        // conditions, and they may all make it 0: `N - N`, a bare `N` under ValidLength(0 - N)); for PlaceBytes, also a part whose bytes
        // the Type's own structure does not state (it may hold a byte of either kind).
        Open,

        // Surely: a constant length above 0; a first Field (SPEC 6.7.1: C layout has no zero-sized Field).
        Positive,
    }

    private static Extent Sized(BoundType row)
    {
        if (row.Kind != BoundTypeKind.FixedArray || row is { LengthExpression: null, Length: > 0 })
        {
            return Extent.Positive;
        }

        return row.LengthExpression is null ? Extent.None : Extent.Open;
    }

    private static Extent Most(Extent a, Extent b) => a > b ? a : b;

    // PlaceBytes' join: each answer's most.
    private static (Extent Pointer, Extent Fixed) Most((Extent Pointer, Extent Fixed) a, (Extent Pointer, Extent Fixed) b)
        => (Most(a.Pointer, b.Pointer), Most(a.Fixed, b.Fixed));

    // How much of a Scalar a punnable Type holds inline (A5's own fact; SPEC 5.2's punnable set is TyCtxt.Punnable's): a Scalar surely, and
    // so an abstract part, a binding's (SPEC 8.15.1: every binding, a Scalar of any size among them), judged as one at its Position
    // (Designated); an array its element's, by its own extent at most (Sized); a Tuple its components' most where it is punnable
    // (TyCtxt.Punnable: every component is, decided once per Type, so a write reads it by one lookup per Tuple level). None for a raw
    // pointer and for any Type that is not punnable.
    private Extent Scalar(BoundType type)
    {
        if (type.IsScalar || type.IsAbstract)
        {
            return Extent.Positive;
        }

        switch (type.Kind)
        {
            case BoundTypeKind.Semantics when type.Semantics == SemanticsKind.Owner && type.Components.Count > 0:
                return this.Scalar(type.Components[0]);
            case BoundTypeKind.FixedArray:
                var scalar = this.Scalar(type.Components[0]);
                return scalar < Sized(type) ? scalar : Sized(type);
            case BoundTypeKind.Tuple:
                var most = Extent.None;

                // By index: a foreach over the interface would allocate an enumerator per call.
                for (var i = 0; i < type.Components.Count; i++)
                {
                    most = Most(most, this.Scalar(type.Components[i]));
                }

                return most != Extent.None && types.Punnable(type) ? most : Extent.None;
            default:
                return Extent.None;
        }
    }

    // The bytes a Place of a Type holds inline, by the Type's own structure and the one reading of a length (Sized): the bytes a Place
    // has (SPEC 4.1, 5.2), which is not what its value carries: Binding's holdings state the Loans and layers carried, and an array of
    // no element keeps its element's (SPEC 4.3.3: `[0 of v]` keeps v's Loans), so RawInline is true of a Place with no byte. One walk,
    // two answers per stored part. Pointer, how much of a raw pointer's byte: a punned write's target, read on with the provenance
    // written there. Fixed, how much of a byte that a punned write may not change (SPEC 5.2: its innermost Initialized Place has no
    // punnable Type; none can have been written by a raw pointer, 5.5), over which a raw pointer read reaches storage the body does
    // not own (SPEC 15.6 Holders, example punnedRef; MirBorrows.Reach's Punned) though nothing is written or read on there (the
    // owner's O-223 (B')).
    // A Scalar: neither (punnable; an `owner` Scalar's byte is Scalared's). Unit and a Function Item: neither (size 0, IMPL 21.1: a
    // Place of no byte reads nothing, the planning session's reading 2). A raw pointer: Pointer surely. A safe reference or an object
    // handle (`ref`, `uniq`, `objref`, `objuniq`: MirTypes.IsBorrow; `obj`, `rc`, `arc`: BoundType.HandleMode): Fixed surely.
    // A fixed array has its element's, by its own extent at most; a Tuple, a struct (its Fields and its base, AdtDef) and an enum
    // (its Cases' payloads) their parts' most, an enum also its own bytes (punning changes no Case), which it may have (Open). Open
    // for both (it may have one: Binding's layer fact stands, nothing establishes the byte): any other Type (an abstract part, a
    // Closure, a Slice, a Function value), a part Binding did not bind and a declaration on an inline cycle (an error at its container).
    private (Extent Pointer, Extent Fixed) PlaceBytes(BoundType type)
    {
        if (type.IsScalar || ReferenceEquals(type, BoundType.Unit) || type.Kind == BoundTypeKind.FunctionItem)
        {
            return default;
        }

        if (type.Kind == BoundTypeKind.Semantics && (MirTypes.IsBorrow(type.Semantics) || type.HandleMode is not null))
        {
            return (Extent.None, Extent.Positive);
        }

        var most = default((Extent Pointer, Extent Fixed));
        var full = (Extent.Positive, Extent.Positive);
        var open = (Extent.Open, Extent.Open);
        if (type.Kind is BoundTypeKind.FixedArray or BoundTypeKind.Tuple)
        {
            // By index: a foreach over the interface would allocate an enumerator per call.
            for (var i = 0; most != full && i < type.Components.Count; i++)
            {
                most = Most(most, this.PlaceBytes(cases.Type(type.Components[i])));
            }

            var sized = Sized(type);
            return (most.Pointer < sized ? most.Pointer : sized, most.Fixed < sized ? most.Fixed : sized);
        }

        if (!(AdtDef.IsStruct(type) || AdtDef.IsEnum(type)) || type.Symbol!.Adt is not { InlineCycle: false })
        {
            return type is { IsPointer: true } ? (Extent.Positive, Extent.None) : open;
        }

        for (var i = 0; most != full && i < AdtDef.Count(type); i++)
        {
            most = Most(most, AdtDef.FieldType(types, type, i) is { } field ? this.PlaceBytes(cases.Type(field)) : open);
        }

        var payloads = AdtDef.CaseTypes(types, type);
        for (var i = 0; most != full && payloads is not null && i < payloads.Length; i++)
        {
            most = Most(most, payloads[i] is { } payload ? this.PlaceBytes(cases.Type(payload)) : open);
        }

        most = most != full && AdtDef.Base(types, type) is { } parent ? Most(most, this.PlaceBytes(cases.Type(parent))) : most;
        return AdtDef.IsEnum(type) ? Most(most, (Extent.None, Extent.Open)) : most;
    }

    // Whether a raw pointer read punned over a Place of a Type has no provenance (SPEC 5.2, 5.5; 15.6 Holders, example punnedRef: "when
    // any byte it is read from lies in a part of an `owner` Scalar Type or is a byte that a punned write may not change"), the one
    // statement both readers of a punned read take: None where no byte of the Place is an `owner` Scalar's (Scalared) or one a punned
    // write may not change (PlaceBytes' Fixed), so the punned pointer has the provenance written there (5.2); Positive, surely, where
    // the Place holds no raw pointer's byte (PlaceBytes' Pointer) and surely such a byte; else Open, may: the Place holds both kinds, or
    // its structure does not state its bytes, and which bytes a read covers is the layout's (IMPL 21.1). The call walk reads "not None"
    // (MirBorrows.Reach's Unowned: a call composes, SPEC 15.6.4).
    private Extent NoProvenance(BoundType place)
    {
        var bytes = this.PlaceBytes(place);
        var lacking = bytes.Fixed == Extent.Positive || this.Scalared(place) ? Extent.Positive : bytes.Fixed;
        if (lacking == Extent.None)
        {
            return Extent.None;
        }

        return bytes.Pointer == Extent.None && lacking == Extent.Positive ? Extent.Positive : Extent.Open;
    }

    // The leading chain's one step under the case view (TyCtxt.Leading, Binding's): the part the specification places at the address of
    // a value of the row's Type, `element` whether it is a fixed array's element (SPEC 4.1: element i at offset i * stride), else a
    // C-layout struct's first Field (IMPL 21.1.2); null where it places none. A row has no path of its own (a Place's case Type, a
    // written or stride Type, a part of one), so it steps as a root's key: the step is a function of the Type. It reads no length:
    // Sized does.
    private BoundType? Lead(BoundType row, out bool element)
        => types.Leading(PlaceKey.Root(row), cases.View, out element).Type is { } part ? cases.Type(part) : null;

    // The chain's next row; `grid`: through an element step only.
    private BoundType? Next(BoundType row, bool grid) => this.Lead(row, out var element) is { } part && (element || !grid) ? part : null;

    // Whether `type` is a row of the leading chain of `place`: the Type itself, then the part at its own address, repeatedly. `grid`:
    // element rows only, the rows whose stride keeps a displaced pointer on addresses where the chain starts (SPEC 5.3).
    private bool Leads(BoundType place, BoundType type, bool grid)
    {
        for (var row = place; row is not null; row = this.Next(row, grid))
        {
            if (types.SameStructure(row, type))
            {
                return true;
            }
        }

        return false;
    }

    // The chain's end: its last row (`grid`: of its grid rows), what is at the first byte of a value of the Type (grid: at every element
    // start of it, and nothing else in it), where every step to it is established to hold (Sized: Positive); else nothing (null):
    // through an array of a length that is no constant (or of no element) the judge decides no pun.
    private BoundType? End(BoundType type, bool grid)
    {
        while (this.Next(type, grid) is { } next)
        {
            if (Sized(type) != Extent.Positive)
            {
                return null;
            }

            type = next;
        }

        return type;
    }

    // The one step rule (SPEC 4.1, 5.3; IMPL 21.1.2, 21.1.3): whether a step keeps a Position on the leading chain of `place`: a
    // displacement of a pointer of Type `of`, or an element step of a raw Place of Type `of` (a fixed array), where the stride's Type is
    // a grid row of `place`; component 0 (`field` 0) of the part Leading places at the address of `of`: a C-layout struct's first Field
    // (MIR's Field 0), or a nonnull Option's Some payload, its Downcast and Field read as one step from the Option (Selected; the Option's
    // one Case with a component); no other step (`field` -1: none of a Field, a Downcast alone).
    private bool Step(BoundType place, BoundType of, int field)
    {
        var part = this.Lead(of, out var element);
        if (element)
        {
            return this.Leads(place, part!, grid: true);
        }

        return of is { IsPointer: true, Components: [var to] }
            ? this.Leads(place, cases.Type(to), grid: true) : field == 0 && part is not null;
    }

    // Whether a Type designates a Place of Type `place` at a Position (`on`: where the Place's leading chain starts): the Place's own
    // Type, or, on, a row of its chain (SPEC 5.2, 4.1). The judge's typed arm (Designated), which W's first step reads at the input's
    // pointee or referent too (MirBorrows.Reach).
    private bool Designates(BoundType place, BoundType type, bool on)
        => types.SameStructure(place, type) || (on && this.Leads(place, type, grid: false));

    // The one designation judge (SPEC 5.2, 5.2.1 condition 1, 5.3, 4.1; IMPL 21.1): what a write of Type `write`, punnable and holding a
    // Scalar, does at a Place of Type `place`, `on` whether its address is one where the Place's leading chain starts. The Place's own
    // Type (off the Place's address it leaves the Place's storage, undefined), or, on, a chain row's: typed. Else a pun only where the
    // write must overlap a raw pointer of the Place, which holds a byte (Holder): every byte of the Place is a pointer's (its grid rows
    // end at a raw pointer), or the write's first byte is a Scalar's on a pointer's first (on, the Place's chain ends at a raw pointer and
    // the written Type's at a Scalar), every length on the way a constant above 0 and the written Type surely holding a Scalar
    // (Extent.Positive; an abstract part is a Scalar of a binding's size, Scalar, so it is a pun only where these rows establish the
    // overlap, the owner's O-205 (a)). Else undecided: the layout, or a length that is no constant, decides what it covers.
    private PunWrite Designated(BoundType place, BoundType write, bool on)
    {
        if (this.Designates(place, write, on))
        {
            return PunWrite.Typed;
        }

        if (this.Scalar(write) != Extent.Positive)
        {
            return PunWrite.Undecided;
        }

        // On, at the chain's end: the written Type's first byte is a Scalar's.
        var first = on && Pointer(this.End(place, grid: false)) && this.End(write, grid: false) is { Kind: not BoundTypeKind.Tuple } led &&
            this.Scalar(led) == Extent.Positive;
        return first || Pointer(this.End(place, grid: true)) ? PunWrite.Pun : PunWrite.Undecided;

        static bool Pointer(BoundType? row) => row is { IsPointer: true };
    }

    // What a write of a raw Place of Type `type` at Position `on`, or of a raw Place within it (SPEC 5.2: its Fields and elements are raw
    // Places of their own Types), does at a Place of Type `place`: nothing where the Place designates it; else each punnable Type holding
    // a Scalar there, at its Position (Step; a part of a Type with no decided layout is off).
    private PunWrite Within(BoundType place, BoundType type, bool on)
    {
        if (on && this.Leads(place, type, grid: false))
        {
            return PunWrite.Typed;
        }

        var result = this.Scalar(type) != Extent.None ? this.Designated(place, type, on) : PunWrite.Typed;
        if (result == PunWrite.Pun)
        {
            return result;
        }

        // The raw Places within (TyCtxt.RawPlaces), each at its Position: a lead row at the Type's (Step), every other row off. By the
        // written array's extent: its elements at their Positions; of a length that is no constant, their writes are no decided pun; of
        // no element, no raw Place within. Listed: the rows. Empty: the written side (WrittenBeside). Undecided (O-231 (a)): today's
        // written parts, the rows Binding's storage states where any is published (a struct, Tuple or fixed array at a Limit or with an
        // unbound part), else the written side; never nothing written.
        var start = this.punRaw.Count;
        var answer = types.RawPlaces(PlaceKey.Root(type), cases.View, this.punRaw);
        if (answer == RawPlacesAnswer.Empty || (answer == RawPlacesAnswer.Undecided && this.punRaw.Count == start))
        {
            return this.WrittenBeside(place, type, result);
        }

        for (var i = start; result != PunWrite.Pun && i < this.punRaw.Count; i++)
        {
            if (this.punRaw[i] is not { Key.Type: { } row } raw)
            {
                continue;
            }

            var part = cases.Type(row);
            if (!raw.Element)
            {
                result = Worse(result, this.Within(place, part, on && raw.Lead));
            }
            else
            {
                result = Sized(type) switch
                {
                    Extent.Positive => Worse(result, this.Within(place, part, on && this.Step(place, type, -1))),
                    Extent.Open => this.Within(place, part, on: false) == PunWrite.Typed ? result : Worse(result, PunWrite.Undecided),
                    _ => result,
                };
            }
        }

        this.punRaw.RemoveRange(start, this.punRaw.Count - start);
        return result;
    }

    // The written side beyond the raw Places (O-220 (a)): a whole-value write of a Type with no raw Place within (an enum's Case payload,
    // a Closure's environment, an owner layer's target) writes its by-value parts' bytes (Holdings' Inline entries), each off.
    private PunWrite WrittenBeside(BoundType place, BoundType type, PunWrite result)
    {
        var start = this.punHolds.Count;
        _ = types.Holdings(type, null, null, cases.View, this.punHolds);
        for (var i = start; result != PunWrite.Pun && i < this.punHolds.Count; i++)
        {
            if (this.punHolds[i] is { Step: HoldStep.Inline, Part: { } part })
            {
                result = Worse(result, this.Within(place, cases.Type(part), on: false));
            }
        }

        this.punHolds.RemoveRange(start, this.punHolds.Count - start);
        return result;
    }

    // The raw pointer rows of a raw Place of key `at`, appended to `into`: the raw Place itself and each raw Place within it that is of
    // a raw pointer Type (SPEC 5.2: its Fields and elements, transitively; TyCtxt.RawPlaces, each row's key read again, so a part's
    // written Type and holder stay): where a punned read through a raw layer of that pointee takes a pointer from the bytes, each row
    // a layer of its own, read at its own key (W's first step, MirBorrows.Reach). An enum's payload is no raw Place of it and a
    // Function value has none within (Empty: the owner's O-223 (B')), an array of no element has none (Sized), and a part with no
    // published row (Undecided: an abstract part) may be one, so it is a row, read at its own key.
    private void RawPointers(PlaceKey at, List<PlaceKey> into)
    {
        var type = cases.Type(at.Type!);
        var start = this.punRaw.Count;
        if (type is { IsPointer: true } ||
            (types.RawPlaces(at, cases.View, this.punRaw) == RawPlacesAnswer.Undecided && this.punRaw.Count == start))
        {
            into.Add(at);
            return;
        }

        for (var i = start; i < this.punRaw.Count; i++)
        {
            if (this.punRaw[i] is { Key: { Type: not null } row, Element: var element } && (!element || Sized(type) != Extent.None))
            {
                this.RawPointers(row, into);
            }
        }

        this.punRaw.RemoveRange(start, this.punRaw.Count - start);
    }

    // Whether a raw Place of a Type, or one within it, has a punnable Type holding a Scalar; an array of no element has none within
    // (Sized, as Within's array row and RawPointers read it: SPEC 5.2, a punned Place is positive-sized).
    private bool Scalared(BoundType type)
    {
        if (this.Scalar(type) != Extent.None)
        {
            return true;
        }

        // The raw Places within, read by Within's three classes: Listed or Undecided with published rows, the rows; else the written side.
        var found = false;
        var start = this.punRaw.Count;
        var answer = types.RawPlaces(PlaceKey.Root(type), cases.View, this.punRaw);
        if (answer == RawPlacesAnswer.Listed || (answer == RawPlacesAnswer.Undecided && this.punRaw.Count > start))
        {
            for (var i = start; !found && i < this.punRaw.Count; i++)
            {
                found = this.punRaw[i] is { Key.Type: { } row, Element: var element } && (!element || Sized(type) != Extent.None) &&
                    this.Scalared(cases.Type(row));
            }

            this.punRaw.RemoveRange(start, this.punRaw.Count - start);
            return found;
        }

        // The written side beyond the raw Places (WrittenBeside's parts).
        var held = this.punHolds.Count;
        _ = types.Holdings(type, null, null, cases.View, this.punHolds);
        for (var i = held; !found && i < this.punHolds.Count; i++)
        {
            found = this.punHolds[i] is { Step: HoldStep.Inline, Part: { } part } && this.Scalared(cases.Type(part));
        }

        this.punHolds.RemoveRange(held, this.punHolds.Count - held);
        return found;
    }
}
