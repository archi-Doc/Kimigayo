// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// What a value of a contract reaches that a body may lend (SPEC 15.5, 15.6.3; PLAN G2431, G2481, G2536, G2424, G2490).
// Responsibility: the one walk from a value (an input, the result, a handed callable's parameter or result) over what its Type holds: each
//   Place that a borrow of it may be formed of, each exclusive layer, and until when a borrow formed on the path may last (HeldAt).
// Inputs: Holdings, one level at a time, each Type read in the view as it enters (InView); a Closure as its body sees it (BodySees).
// Outputs: the value's places (HeldPlace), the callables that it holds and the pointees of its raw layers, each in the order met.
// Invariants: a worklist read first in, first out, so a Place at a small depth is met whatever grows beside it; each (Type, HeldAt) once per
//   value and case; at most PlacesBound steps through no shared layer and as many past one, and each one left then is a place that says so
//   (Left). What lies past a shared layer, but for an asked part, waits until a reader asks for it. No storage verdict is asked (HeldRun), so
//   a part past the height limit is a place too (Undecided).
// Must not: decide a fit, a relation between two Origins, a row or a record; read a raw layer that states no Origin (O-970 (A)), a pun
//   (O-1062 (C)), or a Type for what an open View Target hides (15.8.1): that is one place without one (Hidden).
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
        Any, // What a library Loan past a shared layer stands for: a Place of any Type (SPEC 15.5). Type: the Loan's argument.
        Possible, // What an abstract part may be or hold.
        Hidden, // What a View Target that is not Sealed may hide, past a shared layer. Type: the Target.
        Layer, // An exclusive layer, past a shared one too: Type its referent, Own its Origin.
        Undecided, // A part Binding did not bind or refused, whose record stands, or a pair layer that no case splits.
        Left, // A step that PlacesBound left waiting: no record stands.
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
                this.Enter(held, step.Type is { } written ? this.InView(written, view) : null, step.At, step.Placed);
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
                held.Places.Add(new(HeldPlaceKind.Left, step.Type, step.At, null));
            }
        }
    }

    // One step: the Place that it is, then what each entry of its Type gives. A shared borrow bounds what lies past it anew; an exclusive one
    // past a shared layer bounds a path only where no borrow has.
    private void PlacesAt(HeldWalk held, in HeldStep step, RetentionView view)
    {
        var at = step.At;
        if (step is { Placed: true, Type: { } } && (!at.Shared || at.Raw))
        {
            held.Places.Add(new(HeldPlaceKind.Shown, step.Type, at, null)); // Past a shared layer a part held by value is no Place of this check (O-1059).
        }

        if (step.Type is not { } type || (held.Split && TryPairLayer(type, out _, out _)) || this.BodySees(type) is not { } sees)
        {
            held.Places.Add(new(HeldPlaceKind.Undecided, step.Type, at, null));
            return;
        }

        at = at with { Cased = at.Cased || TryPairLayer(type, out _, out _) };
        if (at.Givers is null && TyCtxt.StatesCallable(type))
        {
            held.Callables.Add(type);
        }

        // What a shared layer of the Type shares (HeldAt.Sharing): a borrow its referent and until when, a handle itself, which is copied.
        HeldLayer shares = this.BorrowReferent(type, out var own, out _) is { } referent ? new(referent, own) : new(type, null);
        foreach (var (signature, binder, types) in at.Stored && TyCtxt.StatesCallable(type) ? this.types.Callables(type) : [])
        {
            // An asked callable's result, a shared call's too, for its layers alone: a callable shows no Place; and each parameter, of which it may
            // write storage as the declaration may of an input. A View's callables are its Target's, past the View's own layer.
            var (callable, around) = type.Kind == BoundTypeKind.Function ? (type, at.Sharing) : (type.Components[0], (type.Semantics.ToMask() & InvariantTargets) != 0 ? at.Sharing : shares);
            var asked = new AskedCallable(new(signature, signature, binder, null, types, null), callable, around, -1);
            this.EnterAsked(held, this.InView(signature.Components[1], view), at.Givers ?? [], asked);
            var inputs = TyCtxt.Inputs(signature);
            for (var i = 0; i < inputs.Length; i++)
            {
                this.EnterAsked(held, this.InView(inputs[i], view), at.Givers ?? [], asked with { Parameter = i });
            }
        }

        var start = this.heldHoldings.Count;
        _ = this.Holdings(sees, null, null, this.heldHoldings);
        for (var i = start; i < this.heldHoldings.Count; i++)
        {
            var entry = this.heldHoldings[i];
            var raw = (entry.Flags & HoldFlags.Raw) != 0;
            var waits = !held.Past && !at.Stored && (entry.Step == HoldStep.Shared || (entry.Step == HoldStep.Own && !raw && (entry.Flags & HoldFlags.ReadOnly) != 0));
            var part = entry.Part is { } written && !waits ? this.InView(written, view) : entry.Part;
            switch (entry.Step)
            {
                case HoldStep.Shared:
                    this.EnterReferent(held, entry.Holds, part, default(HeldAt) with { Origin = own, Shared = true, Stored = at.Stored, Cased = at.Cased, Givers = at.Givers, Sharing = at.Stored ? shares : null });
                    break;
                case HoldStep.Exclusive when !raw: // The raw case of a pair that no case splits is an Address.
                    held.Places.Add(new(HeldPlaceKind.Layer, part, at, own));
                    var past = at.Shared ? at with { Origin = at.Origin ?? own } : at with { Layer = new(part, own), Outer = at.Outer ?? new(part, own), Origin = null, Shared = false, Stored = !held.Handed };
                    if (part is not null && ReceiverClosure(own, part) is { } literal)
                    {
                        this.EnterReceiver(held, literal, part, past, view);
                    }
                    else
                    {
                        this.EnterReferent(held, entry.Holds, part, past);
                    }

                    break;
                case HoldStep.Own when raw:
                    if (i == start)
                    {
                        // An owning raw layer's pointee alone, not what else its holder's Types admit (O-1062 (C)).
                        held.Pointees.Add(part);
                        this.Enter(held, part, at with { Raw = true }, placed: true);

                        // SPEC 15.5: its storage has Places of bytes too, whose Types are Owned but for a Slice<u8>: with no Origin, one at any (FitOf).
                        held.Places.Add(new(HeldPlaceKind.Shown, this.types.Intern(BoundTypeKind.Slice, null, SemanticsKind.Owner, [BoundType.U8]), at with { Raw = true }, null));
                    }

                    break;
                case HoldStep.Own when (entry.Flags & HoldFlags.ReadOnly) != 0:
                    this.EnterReferent(held, entry.Holds, part, default(HeldAt) with { Origin = at.Bound, Shared = true, Stored = at.Stored, Cased = at.Cased, Givers = at.Givers, Sharing = at.Stored ? shares : null });
                    break;
                case HoldStep.Own:
                    this.EnterReferent(held, entry.Holds, part, at);
                    break;
                case HoldStep.Exclusive or HoldStep.Address:
                    held.Pointees.Add(part);
                    break;
                case HoldStep.Inline:
                    if ((entry.Flags & HoldFlags.Empty) == 0)
                    {
                        this.Enter(held, part, at, placed: true);
                    }

                    break;
                case HoldStep.Loan:
                    if (entry.Holds == HoldContent.Owned && part is not null && at.Shared)
                    {
                        // SPEC 15.5: for as long as the path to the Loan and the borrow that it names last.
                        held.Places.Add(new(HeldPlaceKind.Any, part, part.Origin is { } named ? at with { Origin = at.Origin is { } bound ? this.Meet(bound, named) : named } : at, null));
                    }

                    if (entry.Holds == HoldContent.Owned || type.Symbol?.LibraryDeclaration == KimiDeclarationId.Weak)
                    {
                        this.Enter(held, part, at, placed: false); // SPEC 15.3.5: it counts as a stored argument, of which it has no Place.
                    }

                    break;
                case HoldStep.Abstract:
                    held.Places.Add(new(HeldPlaceKind.Possible, part, at, null));
                    break;
                case HoldStep.Erased:
                    break; // A Function Type shows no Place.
                default:
                    throw new InvalidOperationException($"`{type}` gave a held entry of step {entry.Step} (InternalInvariant).");
            }
        }

        this.heldHoldings.RemoveRange(start, this.heldHoldings.Count - start);
    }

    // What an asked callable gives or takes, once: a Type that fewer of the path's callables gave is asked with fewer of their parameters already,
    // if each parameter that holds it here and is one of theirs holds it there.
    private void EnterAsked(HeldWalk held, BoundType type, AskedCallable[] path, AskedCallable last)
    {
        var givers = Array.IndexOf(path, last) < 0 ? [.. path, last] : path;
        var at = default(HeldAt) with { Shared = last.Parameter < 0, Stored = last.Parameter < 0, Givers = givers };
        if (!held.Steps.Exists(x => x.At.Givers is { } met && x == new HeldStep(type, at with { Givers = met }, Placed: false) && Array.TrueForAll(met, y => Array.IndexOf(givers, y) >= 0) &&
            Array.TrueForAll(givers, y => y.Parameter < 0 || !Array.Exists(met, z => z.Giver == y.Giver) || Array.Exists(met, z => z.Giver == y.Giver && z.Parameter == y.Parameter))))
        {
            this.Enter(held, type, at, placed: false);
        }
    }

    // A Closure's call receiver as its body sees it (SPEC 15.8.2): each binding of the environment, of which a call may write a `var` one alone.
    private void EnterReceiver(HeldWalk held, FunctionKoto literal, BoundType closure, in HeldAt at, RetentionView view)
    {
        var (captures, bindings) = (ClosureDef.Of(literal)!.Captures, this.BodySees(closure));
        for (var i = 0; i < (bindings?.Components.Count ?? 0); i++)
        {
            this.Enter(held, this.InView(bindings!.Components[i], view), at with { Stored = at.Stored && captures[i].Environment.MutableCapture }, placed: true);
        }

        if (bindings is null)
        {
            this.Enter(held, null, at, placed: true);
        }
    }

    // What a borrow or a handle refers to: the stated Type's Places and, past a shared layer, what a View Target that is not Sealed hides (Hold.Holds).
    private void EnterReferent(HeldWalk held, HoldContent holds, BoundType? target, in HeldAt at)
    {
        if (holds == HoldContent.Owned && target is not null && at is { Shared: true, Givers: null } && this.Leads(target))
        {
            held.Places.Add(new(HeldPlaceKind.Hidden, target, at, null));
        }

        this.Enter(held, target, at, placed: true);
    }

    // A step of `held`, once. One past a shared layer that is not asked (Stored) waits, its Type as written, until a reader asks for it (Places
    // forms it then), and one of the contract's own values enters only where what it shows can count (Leads). One that a callable takes there is no question.
    private void Enter(HeldWalk held, BoundType? type, in HeldAt at, bool placed)
    {
        var (step, waits) = (new HeldStep(type, at, placed), at.Shared && !at.Stored && !held.Past);
        if ((!at.Shared || at.Stored || at.Givers is null) && (!at.Shared || held.Handed || type is null || this.Leads(type)) && (waits || held.Met.Add(step)))
        {
            (waits ? held.Waiting : held.Steps).Add(step);
        }
    }

    // Whether what a Type shows past a shared layer can count (SPEC 15.5): it states an Origin or an abstract part, or a declaration that it
    // names stores, at any depth, a library Loan, an associated Type, a callable or an owning raw layer (its bytes, PlacesAt). What any other
    // Type shows is built from written Types with no Origin but `static`: each such Place's Type is Owned, and no asked layer's. It walks
    // declarations, not instances, so it ends, and each part of a Type once: one that doubles at each level holds few.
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
            known = (entry.Step == HoldStep.Own && (entry.Flags & HoldFlags.Raw) != 0) || (entry.Written is { } written && this.NamesLeading(written)) || (entry.Part is { } part && this.NamesLeading(part)); // An associated Type is one as written.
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

    // Value `index` of the case, with nothing walked, rooted at `type`: `stored`, whether a call may write it (the result); `handed`, whether it
    // is a handed callable's; `split`, whether the view gives each pair layer its case.
    private HeldWalk Rooted(int index, BoundType type, bool stored, bool handed, bool split)
    {
        while (this.heldWalks.Count <= index)
        {
            this.heldWalks.Add(new());
        }

        var held = this.heldWalks[index];
        held.Begin(handed, split);
        this.Enter(held, type, default(HeldAt) with { Stored = stored }, placed: false); // A root's own Place is the body's.
        return held;
    }

    // The path to a place. Shared: past a shared layer. Raw: behind an owning raw layer met after the last shared one. Stored: a part, at any
    // depth, of the result or of what the call may write, where SPEC 15.5 asks each layer. Givers: in what a callable there gives or takes,
    // which lends the contract nothing, the path's callables, each once: what they take may lend a layer, and what they state holds there.
    // Cased: below a pair layer that no case splits, so in some of its cases alone. Sharing: on an asked path, what its last shared layer
    // after its last callable shares: the referent and until when, or with no Origin a handle.
    // Layer, Outer: the last and the outermost exclusive layer of a path through no shared one. Origin: past one, that of the borrow that bounds it.
    // Bound: how long a borrow formed there may last (SPEC 15.6.3): `exchange` hands the last layer out (15.7), so for its own Origin, the
    // longest of the path by well-formedness. Null: a Place of the body, which lasts no Origin of the contract (15.6.5), or, past a shared layer,
    // the payload of an rc or arc handle, which other handles keep past the call.
    private readonly record struct HeldAt(HeldLayer? Layer, HeldLayer? Outer, BoundOrigin? Origin, bool Shared, bool Raw, bool Stored, bool Cased, AskedCallable[]? Givers, HeldLayer? Sharing)
    {
        internal BoundOrigin? Bound => this.Shared ? this.Origin : this.Layer?.Own;

        // SPEC 15.5: what gives an asked part by being handed on, any one of them: what the last shared layer before the part, or before a
        // callable of the path, shares, and each such callable.
        internal HeldLayer[] Carriers => [.. new[] { this.Sharing }.Concat((this.Givers ?? []).SelectMany(static x => new[] { x.Around, new HeldLayer(x.Callable, null) })).OfType<HeldLayer>()];

        // The path's callables, each once.
        internal HandedCallable[] Callables => [.. (this.Givers ?? []).Select(static x => x.Giver).Distinct()];
    }

    // A callable of an asked path: the value that is called (a View's Target), what the last shared layer before it shares, and which of its
    // parameters has the storage that holds the part (-1: its result does).
    private readonly record struct AskedCallable(HandedCallable Giver, BoundType Callable, HeldLayer? Around, int Parameter);

    private readonly record struct HeldPlace(HeldPlaceKind Kind, BoundType? Type, HeldAt At, BoundOrigin? Own);

    // Placed: the step is itself a Place (not a root, nor a Type argument).
    private readonly record struct HeldStep(BoundType? Type, HeldAt At, bool Placed);

    // An exclusive layer: its referent and its Origin, null where Binding did not bind them. Two of one Type and Origin are one.
    private readonly record struct HeldLayer(BoundType? Referent, BoundOrigin? Own);

    // One value's walk (Places): its steps, those past a shared layer until a reader asks for them (Waiting), and what it met.
    private sealed class HeldWalk
    {
        internal List<HeldStep> Steps { get; } = new();

        internal List<HeldStep> Waiting { get; } = new();

        internal HashSet<HeldStep> Met { get; } = new();

        internal List<HeldPlace> Places { get; } = new();

        internal List<BoundType> Callables { get; } = new();

        internal List<BoundType?> Pointees { get; } = new();

        internal int Next { get; set; }

        internal int Bound { get; set; }

        internal bool Past { get; set; }

        internal bool Handed { get; private set; }

        internal bool Split { get; private set; }

        internal void Begin(bool handed, bool split)
        {
            (this.Next, this.Bound, this.Past, this.Handed, this.Split) = (0, PlacesBound, false, handed, split);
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
