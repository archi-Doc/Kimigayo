// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// What a value of a contract reaches that a body may lend (SPEC 15.5, 15.6.3; PLAN G2431, G2481, G2536, G2424, G2490).
// Responsibility: the one walk from a value (an input, the result, a handed callable's parameter or result) over what its Type holds: each
//   Place that a borrow of it may be formed of, each exclusive layer, and until when a borrow formed on the path may last (HeldAt).
// Inputs: Holdings, one level at a time, each Type read in the view as it enters (InView); a Closure as its body sees it (BodySees).
// Outputs: the value's places (HeldPlace), the callables that it holds and the pointees of its raw layers, each in the order met.
// Invariants: a worklist read first in, first out, so a Place at a small depth is met whatever grows beside it; each (Type, HeldAt) once per
//   value, case and outermost exclusive layer; at most PlacesBound steps through no shared layer and as many past one, and each one left then is a place that says so
//   (Left). What lies past a shared layer waits until a reader asks for it. No storage verdict is asked (HeldRun), so a part past the height limit is a place too (Undecided).
// Must not: decide a fit, a relation between two Origins, a row or a record; read a raw layer that states no Origin (O-970 (A)), a pun
//   (O-1062 (C)), or what an open View Target hides, which is Owned (15.8.1).
public sealed partial class Binding
{
    // The steps of one value in one case, for each part of its walk: through no shared layer, and past one. A Type of the library takes under 48.
    private const int PlacesBound = 1024;

    private readonly List<HeldWalk> heldWalks = new(); // The walks of a contract's case, each reused: the result, the inputs, then the handed callables' parameters and results.
    private readonly List<Hold> heldHoldings = new(); // One Type's Holdings, reused.
    private readonly Dictionary<BindingSymbol, bool> heldLeads = new(); // Leads' answer per declaration, with the retention state (ForgetRecords).
    private readonly HashSet<BindingSymbol> heldLeadsMet = new(); // Leads' walk, reused.
    private readonly HashSet<BoundType> heldLeadsParts = new(); // The Types that walk has read, a shared part once, reused.

    private enum HeldPlaceKind : byte
    {
        Shown, // A Place whose Type is stated.
        Any, // A library Loan's storage: a Place of any Type (SPEC 15.3.5).
        Possible, // What an abstract part may be or hold.
        Layer, // An exclusive layer, past a shared one too: Type its referent, Own its Origin.
        Undecided, // A part Binding did not bind or refused, whose record stands, or a pair layer that no case splits.
        Left, // A step that PlacesBound left waiting: no record stands.
    }

    // What bounds a borrow formed on a path (SPEC 15.6.3): nothing but the body that owns the storage, which lasts no Origin of the contract
    // (15.6.5); an rc or arc handle, whose payload other handles keep past the call; or a borrow layer's Origin.
    private enum HeldBound : byte
    {
        Body,
        Handle,
        Borrow,
    }

    // The steps that Places took, a test-visible work count.
    internal long PlacesWork { get; private set; }

    // Walks what `held` reaches: through no shared layer, or, where `past`, past one too.
    private void Places(HeldWalk held, RetentionView view, bool past)
    {
        if (past && !held.Past)
        {
            (held.Past, held.Bound) = (true, held.Next + PlacesBound);
            foreach (var step in held.Waiting)
            {
                this.Enter(held, step.Type is { } written ? this.InView(written, view) : null, step.At, step.Outer, step.Placed);
            }
        }

        for (; held.Next < held.Steps.Count; held.Next++)
        {
            var step = held.Steps[held.Next];
            this.PlacesWork++;
            if (held.Next < held.Bound)
            {
                this.PlacesAt(held, step, view);
            }
            else if (step.Type is null || this.Leads(step.Type))
            {
                held.Places.Add(new(HeldPlaceKind.Left, step.Type, step.At, null, step.Outer));
            }
        }
    }

    // One step: the Place that it is, then what each entry of its Type gives. An exclusive borrow bounds a path only where no borrow has; a
    // shared one bounds what lies past it anew.
    private void PlacesAt(HeldWalk held, in HeldStep step, RetentionView view)
    {
        var at = step.At;
        if (step is { Placed: true, Type: { } } && (!at.Shared || at.Raw))
        {
            held.Places.Add(new(HeldPlaceKind.Shown, step.Type, at, null, step.Outer)); // Past a shared layer a part held by value is no Place of this check (O-1059).
        }

        if (step.Type is not { } type || (held.Split && TryPairLayer(type, out _, out _)) || this.BodySees(type) is not { } sees)
        {
            held.Places.Add(new(HeldPlaceKind.Undecided, step.Type, at, null, step.Outer));
            return;
        }

        at = at with { Cased = at.Cased || TryPairLayer(type, out _, out _) };
        if (TyCtxt.StatesCallable(type))
        {
            held.Callables.Add(type);
        }

        _ = this.BorrowReferent(type, out var own, out _);
        var start = this.heldHoldings.Count;
        _ = this.Holdings(sees, null, null, this.heldHoldings);
        for (var i = start; i < this.heldHoldings.Count; i++)
        {
            var entry = this.heldHoldings[i];
            var raw = (entry.Flags & HoldFlags.Raw) != 0;
            var waits = !held.Past && (entry.Step == HoldStep.Shared || (entry.Step == HoldStep.Own && !raw && (entry.Flags & HoldFlags.ReadOnly) != 0));
            var part = entry.Part is { } written && !waits ? this.InView(written, view) : entry.Part;
            switch (entry.Step)
            {
                case HoldStep.Shared:
                    this.Enter(held, part, new(HeldBound.Borrow, own, Shared: true, Raw: false, Stored: false, at.Cased), step.Outer, placed: true);
                    break;
                case HoldStep.Exclusive when !raw: // The raw case of a pair that no case splits is an Address.
                    held.Places.Add(new(HeldPlaceKind.Layer, part, at, own, step.Outer));
                    var outer = step.Outer < 0 ? held.Places.Count - 1 : step.Outer;
                    var past = (at.Bound == HeldBound.Borrow ? at with { Whole = at.Shared ? null : own } : at with { Bound = HeldBound.Borrow, Origin = own }) with { Stored = !at.Shared };
                    if (part is not null && ReceiverClosure(own, part) is { } literal)
                    {
                        this.EnterReceiver(held, literal, part, past, outer, view);
                    }
                    else
                    {
                        this.Enter(held, part, past, outer, placed: true);
                    }

                    break;
                case HoldStep.Own when raw:
                    if (i == start)
                    {
                        // An owning raw layer's pointee alone, not what else its holder's Types admit (O-1062 (C)).
                        held.Pointees.Add(part);
                        this.Enter(held, part, at with { Raw = true }, step.Outer, placed: true);
                    }

                    break;
                case HoldStep.Own when (entry.Flags & HoldFlags.ReadOnly) != 0:
                    this.Enter(held, part, new(at.Bound == HeldBound.Body ? HeldBound.Handle : at.Bound, at.Longest, Shared: true, Raw: false, Stored: false, at.Cased), step.Outer, placed: true);
                    break;
                case HoldStep.Own:
                    this.Enter(held, part, at, step.Outer, placed: true);
                    break;
                case HoldStep.Exclusive or HoldStep.Address:
                    held.Pointees.Add(part);
                    break;
                case HoldStep.Inline:
                    if ((entry.Flags & HoldFlags.Empty) == 0)
                    {
                        this.Enter(held, part, at, step.Outer, placed: true);
                    }

                    break;
                case HoldStep.Loan:
                    if (entry.Holds == HoldContent.Owned)
                    {
                        held.Places.Add(new(HeldPlaceKind.Any, null, at, null, step.Outer));
                    }

                    if (entry.Holds == HoldContent.Owned || type.Symbol?.LibraryDeclaration == KimiDeclarationId.Weak)
                    {
                        this.Enter(held, part, at, step.Outer, placed: false); // SPEC 15.3.5: it holds its argument's dependencies and has no Place of it.
                    }

                    break;
                case HoldStep.Abstract:
                    held.Places.Add(new(HeldPlaceKind.Possible, part, at, null, step.Outer));
                    break;
                case HoldStep.Erased:
                    break; // A Function Type shows no Place.
                default:
                    throw new InvalidOperationException($"`{type}` gave a held entry of step {entry.Step} (InternalInvariant).");
            }
        }

        this.heldHoldings.RemoveRange(start, this.heldHoldings.Count - start);
    }

    // A Closure's call receiver as its body sees it (SPEC 15.8.2): each binding of the environment, of which a call may write a `var` one alone.
    private void EnterReceiver(HeldWalk held, FunctionKoto literal, BoundType closure, in HeldAt at, int outer, RetentionView view)
    {
        var (captures, bindings) = (ClosureDef.Of(literal)!.Captures, this.BodySees(closure));
        for (var i = 0; i < (bindings?.Components.Count ?? 0); i++)
        {
            this.Enter(held, this.InView(bindings!.Components[i], view), at with { Stored = at.Stored && captures[i].Environment.MutableCapture }, outer, placed: true);
        }

        if (bindings is null)
        {
            this.Enter(held, null, at, outer, placed: true);
        }
    }

    // A step of `held`, once. One past a shared layer waits, its Type as written, until a reader asks for it (Places forms it then), and an
    // input's enters only where what it shows can count (Leads).
    private void Enter(HeldWalk held, BoundType? type, in HeldAt at, int outer, bool placed)
    {
        var waits = at.Shared && !held.Past;
        if ((at.Shared && held.Input && type is not null && !this.Leads(type)) || (!waits && !held.Met.Add((type, at, outer, placed))))
        {
            return;
        }

        (waits ? held.Waiting : held.Steps).Add(new(type, at, outer, placed));
    }

    // Whether what a Type shows past a shared layer can count (SPEC 15.5): it states an Origin or an abstract part, or a declaration that it
    // names stores, at any depth, a library Loan, an associated Type or a callable. What any other Type shows is built from written Types
    // with no Origin but `static`: each such Place's Type is Owned, and no asked layer's. It walks declarations, not instances, so it ends,
    // and each part of a Type once: one that doubles at each level holds few.
    private bool Leads(BoundType type)
    {
        this.heldLeadsMet.Clear();
        this.heldLeadsParts.Clear();
        return type.CarriesAnyOrigin || type.HasAbstractPart || this.NamesLeading(type);
    }

    private bool NamesLeading(BoundType type)
    {
        if (!this.heldLeadsParts.Add(type))
        {
            return false; // Read, or being read: a yes ends the walk.
        }

        if (type.Kind == BoundTypeKind.AssociatedProjection || type.Symbol?.LibraryDeclaration == KimiDeclarationId.Loan || TyCtxt.StatesCallable(type) ||
            ((AdtDef.IsStruct(type) || AdtDef.IsEnum(type)) && this.StoresLeading(type.Symbol!)))
        {
            return true;
        }

        var names = false;
        for (var i = 0; !names && i < type.Components.Count; i++)
        {
            names = this.NamesLeading(type.Components[i]);
        }

        return names;
    }

    // NamesLeading of what a declaration stores. A no is every declaration's that the walk met, since nothing stopped it.
    private bool StoresLeading(BindingSymbol declaration)
    {
        if (this.heldLeads.TryGetValue(declaration, out var known) || !this.heldLeadsMet.Add(declaration))
        {
            return known;
        }

        var (start, root) = (this.heldHoldings.Count, this.heldLeadsMet.Count == 1);
        _ = this.Holdings(this.SelfType(declaration), null, null, this.heldHoldings);
        var end = this.heldHoldings.Count;
        for (var i = start; !known && i < end; i++)
        {
            var entry = this.heldHoldings[i];
            known = (entry.Written is { } written && this.NamesLeading(written)) || (entry.Part is { } part && this.NamesLeading(part)); // An associated Type is one as written.
        }

        this.heldHoldings.RemoveRange(start, end - start);
        if (known)
        {
            this.heldLeads[declaration] = true;
        }
        else if (root)
        {
            foreach (var met in this.heldLeadsMet)
            {
                this.heldLeads[met] = false;
            }
        }

        return known;
    }

    // Value `index` of the case, with nothing walked, rooted at `type`: `stored`, whether a call may write it (the result); `input`, whether it
    // is an input's; `split`, whether the view gives each pair layer its case.
    private HeldWalk Rooted(int index, BoundType type, bool stored, bool input, bool split)
    {
        while (this.heldWalks.Count <= index)
        {
            this.heldWalks.Add(new());
        }

        var held = this.heldWalks[index];
        held.Begin(input, split);
        this.Enter(held, type, new(HeldBound.Body, null, Shared: false, Raw: false, stored, Cased: false), -1, placed: false); // A root's own Place is the body's.
        return held;
    }

    // The path to a place. Shared: past a shared layer. Raw: behind an owning raw layer met after the last shared one. Stored: the call may
    // store a value there (the result; below an exclusive layer). Cased: below a pair layer that no case splits, so in some of its cases alone.
    // Whole: the own Origin of the last exclusive layer of the path, below another and past no shared one: `exchange` hands that layer out
    // (SPEC 15.7), so what it refers to may be lent for so long, the longest of the path by well-formedness.
    private readonly record struct HeldAt(HeldBound Bound, BoundOrigin? Origin, bool Shared, bool Raw, bool Stored, bool Cased, BoundOrigin? Whole = null)
    {
        internal BoundOrigin? Longest => this.Whole ?? this.Origin;
    }

    // Outer: the outermost exclusive layer of the path, by its number in Places; -1 where there is none.
    private readonly record struct HeldPlace(HeldPlaceKind Kind, BoundType? Type, HeldAt At, BoundOrigin? Own, int Outer);

    // Placed: the step is itself a Place (not a root, nor a Type argument). Outer: as its places'.
    private readonly record struct HeldStep(BoundType? Type, HeldAt At, int Outer, bool Placed);

    // One value's walk (Places): its steps, those past a shared layer until a reader asks for them (Waiting), and what it met.
    private sealed class HeldWalk
    {
        internal List<HeldStep> Steps { get; } = new();

        internal List<HeldStep> Waiting { get; } = new();

        internal HashSet<(BoundType? Type, HeldAt At, int Outer, bool Placed)> Met { get; } = new();

        internal List<HeldPlace> Places { get; } = new();

        internal List<BoundType> Callables { get; } = new();

        internal List<BoundType?> Pointees { get; } = new();

        internal int Next { get; set; }

        internal int Bound { get; set; }

        internal bool Past { get; set; }

        internal bool Input { get; private set; }

        internal bool Split { get; private set; }

        internal void Begin(bool input, bool split)
        {
            (this.Next, this.Bound, this.Past, this.Input, this.Split) = (0, PlacesBound, false, input, split);
            this.Clear();
        }

        internal void Clear()
        {
            this.Steps.Clear();
            this.Waiting.Clear();
            this.Met.Clear();
            this.Places.Clear();
            this.Callables.Clear();
            this.Pointees.Clear();
        }
    }
}
