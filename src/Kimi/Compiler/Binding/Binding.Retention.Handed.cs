// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Numerics;
using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// SPEC 15.6.4 ("or where a callable the instantiated contract hands the callee's body ... may retain the argument there by this section
// applied to that callable's signature, through its result or its writes"; "These rules compose through any number of such calls"; PLAN
// G2301; design-t 5.2 to 5.5). Contract:
// - Responsibility: what the callables a contract hands its body (retentionHanded, each with its record, TyCtxt.RecordOf) keep, composed
//   by their records, and the rows it gives the storages of the contract being computed (Bring), through the gate of their Whole closures.
// - Inputs: the list's entries with a record (their Declared, in the callee's kept view, beside their Signature), the contract's declared
//   inputs (SignatureInput) beside its instance's, the storages' targets and positions (Storages).
// - Outputs: rows in retentionKinds; the contract's Limit, Unsupported or a subject (retentionPast) where a record is one or is Deep.
// - Invariants: Types alone link two values: the declared ones, what the body does with them (Meets: Identical parts, a Borrow formed through
//   a part, raw to raw, an object view conservatively), and the same Types as the call binds them, what the code that the body calls may do
//   (StandingBound: CanHold, at an Origin that the value's may last); no other link by related Origins; composition is monotone, so its rounds end.
// - Prohibitions: no closure of its own over Origins (Storages' Whole closure gates it); no clause for one callable form.
public sealed partial class Binding
{
    private const int Levels = 3; // In, Below, Deep.

    // Compose's values (design-t 5.4, 13.1): the contract's inputs (Callable -1, Row null), then, per callable with a record, its result
    // (the record's Result row) and each storage its record says it may write through an argument, a bound's call receiver at parameter 0
    // among them (G2401's Rule E: SPEC 15.6.4, "including storage reached through a Closure's captures") (Own, each Reached entry), then
    // the storages these lend (LentPlaces, T3), each with its declared Type (null: the Abstract entry, which no part shows) and the row
    // that gives what it keeps in itself (none for a lent place, whose argument's links do).
    private readonly List<ComposedValue> retentionValues = new();
    private readonly List<bool[]?> retentionBars = new(); // Per value with a row and argument of its callable: whether the value's Type can hold no own value that stands one read through the argument (Bar).
    private readonly List<RetentionKind[]> retentionKeeps = new(); // Per value: what it keeps in itself, one read below and deeper (In, Below, Deep; each per input).
    private readonly List<(int Argument, int Value, int Reads, int Depth)> retentionLinks = new(); // A value at `Reads` reads is a part of an argument's Type at `Depth` (Meets).
    private readonly List<(int Callable, BoundType Declared, BoundType? Bound, bool Hidden, int Lift, RetentionKind[] Keep)> retentionArgs = new(); // Per callable and argument (a bound's receiver first, its parameter 0, whose record's input 0 lies Lift reads up), what the body may pass there; then per lent place, of one level, what may be written there (Hidden: in what the abstract Type Declared hides). Bound: the Type as the call binds it (null: the declaration states no counterpart).
    private readonly List<(int Value, BoundType Part)> retentionBehind = new(); // The values without a declared Type that stand in what an input's abstract part Part hides.
    private readonly List<(int Callable, int Start)> retentionComposed = new(); // Per callable with a record: its list index, first argument.
    private readonly Dictionary<(BoundType Type, RetentionView View, BoundType? Other), (int Start, int Count, bool Cut)> retentionPartRuns = new(); // Parts, per Type, view (beside another Type) and computation.
    private readonly List<StatedPart> retentionPartList = new();
    private readonly Dictionary<StatedPart, int> retentionPartDepths = new(); // Parts' walk: Enters' depths.
    private readonly List<BoundType> retentionSites = new(); // Sites' answer, reused.
    private RetentionKind[] retentionGates = []; // Per storage of the walk made and input: what its Whole closures let through (Gate).
    private bool retentionBinds; // Whether the composition asks the bound reading too (StandingBound): a declared Type varies by instance, in a call's view.
    private bool[] retentionOwnGates = []; // Alike: whether they reach the input's own layer, of which its own value is the source (Bring).
    private RetentionKind[] retentionBrought = []; // Bring's row, reused.

    // A part in which no Loan of the composition stands (design-t 14.2, 15.2): SPEC 15.6.4's raw sentence, a raw layer whose step is
    // Address (StepOf, the raw step's owner) carries an address, never a Loan; and a part with no Origin and no abstract part at or below
    // it (a scalar, an Origin-free aggregate), held by the owner's O-867 (A): without it, revision 2 refused valid programs dev accepts
    // (t-restart/out/r2-vs-r1.txt), each on its string-interpolation line (the library writer's record). That arm departs from 15.6's
    // Holders sentence for a composed value: it leaves only `hc-i` (with `hc2-i` and `hc-tup-i`) accepted, as dev does; `lend-i`,
    // `lendf-i`, `alias-i` and `n-lendreq-i` are PLAN G2304's and G2307's (T3), `m-v-virt-i` G2311's, and `n-hclo-i` and `ne-hand-i` are
    // closed by G2401's Rule E. Removal: PLAN G2401's held rows (M's `Loan<T>` answer, then H1 rerun). A composed value's part of this kind
    // holds nothing of the composition (Bring, Links); an input's own part is its own value (a raw source's address) and links as any part.
    internal static bool HoldsNoLoan(BoundType part) => part.IsPointer ? StepOf(part) == HoldStep.Address : !part.CarriesAnyOrigin && !part.HasAbstractPart;

    // What a value keeps after `reads` reads (design-t 5.4's read): one read moves Below to In and Deep to Below and Deep. A written
    // storage keeps one level (design-t 14.3): the storages past its layers are the record's other entries, so a read through it keeps none.
    private static RetentionKind Read(RetentionKind[] keep, int inputs, int level, int input, int reads)
        => keep.Length == Levels * inputs ? keep[(Math.Min(level + reads, 2) * inputs) + input]
            : level + reads == 0 ? keep[input] : RetentionKind.None;

    // A record's kinds for its input `input` (never indexed past its Kinds: CallRetention.None has none), a pair counted as Value (5.7), and
    // a Chain with the first read that it covers there (Join): composed, a Chain is what lies two reads down or more.
    private static RetentionKind Row(StorageRetention row, int input)
    {
        var kind = input < row.Kinds.Length ? row.Kinds[input] : RetentionKind.None;
        foreach (var pair in row.Pairs)
        {
            kind |= pair.Input == input ? RetentionKind.Value : RetentionKind.None;
        }

        return kind | ((kind & RetentionKind.Chain) != 0 ? RetentionKind.Content : RetentionKind.None);
    }

    // What lets a composed row into a storage (design-t 5.5): Value and Chain where the gate has Value, else the gate's own Content and Chain.
    private static RetentionKind Allowed(RetentionKind gate)
        => gate | ((gate & RetentionKind.Value) != 0 ? RetentionKind.Chain : RetentionKind.None);

    // Joins a row of what a value keeps into a row of an argument (Give's links), a vector at a time; whether it grew.
    private static bool JoinRow(Span<RetentionKind> into, ReadOnlySpan<RetentionKind> from)
    {
        var to = MemoryMarshal.AsBytes(into);
        var by = MemoryMarshal.AsBytes(from);
        var (grew, tail, i) = (Vector<byte>.Zero, 0, 0);
        for (; i + Vector<byte>.Count <= to.Length; i += Vector<byte>.Count)
        {
            var (slot, given) = (new Vector<byte>(to[i..]), new Vector<byte>(by[i..]));
            grew |= Vector.AndNot(given, slot);
            (slot | given).CopyTo(to[i..]);
        }

        for (; i < to.Length; i++)
        {
            tail |= by[i] & ~to[i];
            to[i] |= by[i];
        }

        return tail != 0 || grew != Vector<byte>.Zero;
    }

    // SPEC 15.6.4 (design-t 5.4): the least fixpoint of what the body may pass each handed callable with a record and what it gives back,
    // read by Bring. An input keeps itself (Value, a read through it Content, deeper Chain); a value linked into an argument at y reads and
    // d layers down puts what it keeps there (Read, Lift); a record's row moves an argument into the callable's result or into the
    // argument it writes (Give). A Limit or Unsupported record is the contract's; a Deep one adds its signature as a subject (N1).
    private void Compose(OriginPremiseEnvironment environment, int inputs)
    {
        this.retentionValues.Clear();
        this.retentionKeeps.Clear();
        this.retentionBars.Clear();
        this.retentionLinks.Clear();
        this.retentionFillable.Clear();
        this.retentionProven.Clear();
        this.retentionArgs.Clear();
        this.retentionComposed.Clear();
        this.retentionBehind.Clear();
        this.retentionPartRuns.Clear();
        this.retentionPartList.Clear();
        var handed = this.retentionHanded;
        for (var k = 0; k < handed.Count; k++)
        {
            if (handed[k].Record is not { } record || handed[k].Declared is not { Kind: BoundTypeKind.Function } declared)
            {
                continue;
            }

            this.retentionLimit |= record.IsLimit && !record.IsUnsupported;
            this.retentionUnsupported |= record.IsUnsupported;
            if (record.IsLimit)
            {
                continue;
            }

            if (record.IsDeep)
            {
                this.retentionPast.Add((handed[k].Signature, this.retentionViews.Instantiated.Cases));
            }

            this.retentionComposed.Add((k, this.retentionArgs.Count));
            for (var j = 0; j < TyCtxt.Inputs(declared).Length; j++)
            {
                this.retentionArgs.Add((k, TyCtxt.Inputs(declared)[j], TyCtxt.Inputs(handed[k].Signature)[j], false, j == 0 ? handed[k].ReceiverLift : 0, new RetentionKind[Levels * inputs]));
            }
        }

        if (this.retentionComposed.Count == 0)
        {
            return;
        }

        for (var i = 0; i < inputs; i++)
        {
            var keep = new RetentionKind[Levels * inputs];
            (keep[i], keep[inputs + i], keep[(2 * inputs) + i]) = (RetentionKind.Value, RetentionKind.Content, RetentionKind.Chain);
            this.AddValue(new(this.SignatureInput(i), -1, null, this.retentionArguments[i]), keep);
        }

        foreach (var (k, _) in this.retentionComposed)
        {
            var (declared, record) = (handed[k].Declared!, handed[k].Record!);
            this.AddValue(new(declared.Components[1], k, record.Result, handed[k].Signature.Components[1]), new RetentionKind[Levels * inputs]);
            foreach (var written in record.Writes)
            {
                this.WrittenValues(k, TyCtxt.Inputs(declared)[written.Output], TyCtxt.Inputs(handed[k].Signature)[written.Output], written, inputs);
            }
        }

        this.Bar();
        this.retentionBinds = this.retentionViews.Instantiated.Whose == ShownTypes.Instance &&
            (this.retentionDeclared.Exists(static type => type.VariesByInstance) || handed.Exists(static entry => entry.Declared is { VariesByInstance: true }));
        this.LentPlaces(environment, inputs);
        foreach (var (declared, _, _, bound) in this.retentionValues)
        {
            if (declared is not null && this.Parts(declared).Cut)
            {
                this.retentionPast.Add((declared, this.retentionViews.Kept.Cases)); // A value's parts past the bound: its Declared is the subject.
            }

            if (this.retentionBinds && declared is not null && this.BoundParts(declared, bound).Cut)
            {
                this.retentionPast.Add((bound ?? declared, this.retentionViews.Instantiated.Cases)); // Those of its Type as the call binds it.
            }
        }

        this.Fillable();
        this.Links(environment, inputs);
        for (var changed = true; changed;)
        {
            changed = this.Give(inputs);
        }
    }

    // SPEC 15.6.4 ("whatever the callee's body, or a callable it is handed, may write there, that argument's storage may hold"; "These rules
    // compose through any number of such calls"; the owner's O-838 (A)), 15.5 (T3, design 3.1; PLAN G2484): each storage that a result or a
    // written storage of a callable with a record lends (LentStorages) is a lent place, an argument that takes what may be written there: a
    // value that meets the storage's declared Type or a part it holds by value (Links, at no layer: past an exclusive layer lies that
    // layer's own lent place, past a shared one nothing is written), or, in what an abstract part hides, what stands behind that Type
    // (retentionBehind: a writer's Abstract entry, another lent place). What it keeps stands in each storage that an input kept by the row
    // lends, by that storage's own declared Type, as a lender may give the place another one (a `ref/G` place in a `ref/i32` storage), or
    // behind its abstract Type; and, as an Abstract entry, where a storage's part is hidden, the gate picking the lending input's storage by
    // AddErasedSignature's lent relation (LendRelations). A callable that the body cannot call (CanCall) lends nothing.
    private void LentPlaces(OriginPremiseEnvironment environment, int inputs)
    {
        for (int x = inputs, given = this.retentionValues.Count; x < given; x++)
        {
            if (this.retentionValues[x] is not { Declared: { } value, Callable: var k, Row: { } row } || !this.CanCall(environment, k, inputs))
            {
                continue;
            }

            foreach (var (lent, bound, hidden) in this.LentStorages(value, this.retentionValues[x].Stored))
            {
                var (keep, place) = (new RetentionKind[inputs], this.retentionValues.Count);
                this.retentionArgs.Add((k, lent, bound, hidden, 0, keep));
                this.AddValue(new(null, k, null, null), keep);
                var parameters = TyCtxt.Inputs(this.retentionHanded[k].Declared!);
                for (var a = 0; a < parameters.Length; a++)
                {
                    foreach (var (storage, stored, behind) in Row(row, a) == RetentionKind.None ? [] : this.LentStorages(parameters[a], TyCtxt.Inputs(this.retentionHanded[k].Signature)[a]))
                    {
                        if (behind)
                        {
                            this.retentionBehind.Add((place, storage));
                        }
                        else
                        {
                            this.AddValue(new(storage, k, null, stored), keep);
                        }
                    }
                }
            }
        }
    }

    // SPEC 15.6.4 ("from which the callee's body may form that input"): whether the body can form each argument of callable `k`, without
    // which it never calls it: a borrow layer of a fixed Origin (one neither top, IsTop, nor `k`'s own per-call Origin, which a local has) only
    // from a part of an input, or of an argument or result of another callable, that may be one (Standing, StandingBound); any other value it
    // may build.
    private bool CanCall(OriginPremiseEnvironment environment, int k, int inputs)
    {
        var (declared, signature, binder) = (TyCtxt.Inputs(this.retentionHanded[k].Declared!), TyCtxt.Inputs(this.retentionHanded[k].Signature), this.retentionHanded[k].Binder);
        for (var j = 0; j < declared.Length; j++)
        {
            for (var (type, bound) = (declared[j], (BoundType?)signature[j]); this.BorrowReferent(type, out var origin, out _) is { } referent;
                (type, bound) = (referent, bound is null ? null : this.BorrowReferent(bound, out _, out _)))
            {
                if (origin is not null && !IsTop(origin) && !NamesPerCall(origin, binder) && !Held(type, bound))
                {
                    return false;
                }
            }
        }

        return true;

        bool Held(BoundType layer, BoundType? bound)
        {
            var held = false;
            for (var i = 0; !held && i < inputs; i++)
            {
                held = this.SignatureInput(i) is not { } input || Shows(new(input, -1, null, this.retentionArguments[i]));
            }

            for (var h = 0; !held && h < this.retentionHanded.Count; h++)
            {
                if (h != k && this.retentionHanded[h] is { Declared: { Kind: BoundTypeKind.Function } other, Signature: var instance })
                {
                    held = Shows(new(other.Components[1], h, null, instance.Components[1]));
                    for (var i = 0; !held && i < TyCtxt.Inputs(other).Length; i++)
                    {
                        held = Shows(new(TyCtxt.Inputs(other)[i], h, null, TyCtxt.Inputs(instance)[i]));
                    }
                }
            }

            return held;

            bool Shows(ComposedValue value) => this.Standing(value, layer) != 0 || this.StandingBound(environment, value, new(bound ?? layer, 0, layer, StatedPlace.None, Lends: false), null) != 0;
        }
    }

    // The storages that a value of the declared Type `type` lends: the referent of each exclusive borrow in it that no shared layer or
    // ReadOnly payload encloses (SPEC 15.6.3), and what each abstract part there hides (Hidden), named by the abstract Type; each beside
    // itself as the call binds it (`bound`, the value's; null where the two Types do not pair).
    private List<(BoundType Storage, BoundType? Bound, bool Hidden)> LentStorages(BoundType type, BoundType? bound)
    {
        var storages = new List<(BoundType Storage, BoundType? Bound, bool Hidden)>();
        var (from, count, _) = this.Parts(type, this.retentionViews.Kept, bound, this.retentionViews.Instantiated);
        for (var p = from; p < from + count; p++)
        {
            var (part, _, instance, _, lends) = this.retentionPartList[p];
            if (lends && Abstract(part))
            {
                storages.Add((part, instance, true));
            }
            else if (lends && this.BorrowReferent(part, out _, out var exclusive) is { } referent && exclusive)
            {
                storages.Add((referent, instance is null ? null : this.BorrowReferent(instance, out _, out _), false));
            }
        }

        return storages;
    }

    // Clears what Compose kept for the computation (EndRetention): no Type stays past it.
    private void EndCompose()
    {
        this.retentionValues.Clear();
        this.retentionKeeps.Clear();
        this.retentionBars.Clear();
        this.retentionLinks.Clear();
        this.retentionFillable.Clear();
        this.retentionProven.Clear();
        this.retentionArgs.Clear();
        this.retentionComposed.Clear();
        this.retentionBehind.Clear();
        this.retentionPartRuns.Clear();
        this.retentionPartList.Clear();
        this.retentionPartDepths.Clear();
        this.retentionSites.Clear();
    }

    private void AddValue(ComposedValue value, RetentionKind[] keep)
    {
        this.retentionValues.Add(value);
        this.retentionKeeps.Add(keep);
    }

    // SPEC 15.6.4 (what a read through an argument carries stands "where it can hold, their Origins set aside, a value that such a read
    // gives, a part that value holds by value or a borrow formed through it"): a record's Content joins every read through an argument, so
    // per value and argument this says whether what stands one read through it can be, or lend, a part of the value's Type (Gives). Where it
    // cannot (true), an input's own value there gives what a read through it carries (GiveInto): a borrow that a callable puts in its output
    // slot is no content of the storage it refers to. The instance's Types decide, compared as the callable's record is (Fits: its
    // implementation sees each abstract part, BU-66), and only where the declared parameter, by whose reads the composition counts, hides
    // nothing down to that read (what an abstract part hides may stand deeper).
    private void Bar()
    {
        foreach (var (_, k, row, stored) in this.retentionValues)
        {
            var bars = row is null || stored is null ? null : new bool[TyCtxt.Inputs(this.retentionHanded[k].Signature).Length];
            for (var r = 0; r < (bars?.Length ?? 0); r++)
            {
                var lift = r == 0 ? this.retentionHanded[k].ReceiverLift : 0;
                bars![r] = !Shown(TyCtxt.Inputs(this.retentionHanded[k].Declared!)[r], this.retentionViews.Kept, lift, null) &&
                    !Shown(TyCtxt.Inputs(this.retentionHanded[k].Signature)[r], this.retentionViews.Instantiated, lift, stored);
            }

            this.retentionBars.Add(bars);
        }

        // Whether a parameter's part down to one read hides its Type (`into` null), or one at that read gives `into`.
        bool Shown(BoundType parameter, RetentionView view, int lift, BoundType? into)
        {
            var (from, count, found) = this.Parts(parameter, view);
            for (var p = from; !found && p < from + count; p++)
            {
                var (part, reads, _, _, _) = this.retentionPartList[p];
                found = into is null ? reads + lift <= 1 && part.IsAbstract : reads + lift == 1 && this.Gives(part, into);
            }

            return found;
        }
    }

    // Whether a value of Type `part` can stand in a value of Type `into`, or lend it a borrow (CanHold, the question of the contract's own
    // rows, asked of the sources that `part` shows): a part held by value itself, a layer held by value or an exclusive one below only such
    // layers (SPEC 15.6.3) the borrows formed through it. A part other than a borrow whose own Origins name Loans that it carries itself
    // (an iterator over raw storage), and a callable, whose captures its Type does not show, give any.
    private bool Gives(BoundType part, BoundType into)
    {
        var (from, count, given) = this.Parts(part, this.retentionViews.Instantiated);
        for (var p = from; !given && p < from + count; p++)
        {
            var (held, reads, _, _, lends) = this.retentionPartList[p];
            var taken = this.Taken(this.retentionPartList[p]);
            given = (reads == 0 && taken.Through is null && (held.Kind is BoundTypeKind.Function or BoundTypeKind.Closure || NamedByOwnOrigins(held))) ||
                this.CanHold(into, taken with { Own = reads == 0 ? taken.Own : null, Through = lends && (reads == 0 || !taken.Shared) ? taken.Through : null });
        }

        return given;
    }

    // A part of a value, in the instance's Types, as the source that reading it gives (CanHold's): the part itself and, where it is a borrow
    // layer, what is formed through it. Past a shared layer (SPEC 15.6.2, 15.6.3) an exclusive borrow is no value to take, and what is formed
    // through it is shared.
    private RetentionSource Taken(in StatedPart part)
    {
        var layer = this.BorrowLayer(part.Part, this.retentionViews.Instantiated, out var exclusive);
        var shared = !exclusive || !part.Lends;
        return new(-1, 0, exclusive && shared && part.Reads > 0 && layer is not null ? null : part.Part, layer, null, default, shared);
    }

    // SPEC 15.6.4, "through its writes" (design-t 13.1): the storages a handed callable's record says it may write through its parameter
    // `declared` (`signature` instantiated), each a value: Own at the parts where the record's Own lies (its OwnTypes) and each Reached
    // entry at the parts whose counterpart in the Signature has the entry's Type, both by Sites (one inside the instance of an abstract
    // part sits at that part, also one the instance holds past a reference, so it never reaches what the part hides: PLAN G2409, route 13,
    // with G2395's Place-wise design); the Abstract entry with no part. An entry found nowhere is a broken contract: the record was
    // computed over that Signature.
    private void WrittenValues(int k, BoundType declared, BoundType signature, OutputRetention written, int inputs)
    {
        var owns = written.OwnTypes.Length;
        for (var e = -owns; e < written.Reached.Length; e++)
        {
            var (stored, row) = e < 0 ? (written.OwnTypes[owns + e], written.Own) : written.Reached[e];
            if (stored is null)
            {
                foreach (var (part, _, hidden) in this.LentStorages(declared, signature))
                {
                    if (hidden)
                    {
                        this.retentionBehind.Add((this.retentionValues.Count, part));
                    }
                }

                this.AddValue(new(null, k, row, null), new RetentionKind[inputs]);
                continue;
            }

            var (sites, abstracts) = (this.retentionSites, new List<BoundType>());
            sites.Clear();
            this.Sites(declared, signature, stored, abstracts, 0);
            if (sites.Count + abstracts.Count == 0)
            {
                throw new InvalidOperationException($"A written storage of {TyCtxt.Name(stored)} has no part in {TyCtxt.Name(declared)} (InternalInvariant).");
            }

            sites.AddRange(abstracts);
            foreach (var site in sites.ToArray())
            {
                this.AddValue(new(site, k, row, stored), new RetentionKind[inputs]);
            }
        }
    }

    // The declared parts (retentionSites) past an exclusive or raw layer of `declared` whose counterpart in `signature`, the declared side
    // read in the instance's case (Selected) and each walked in its reading's view (FormRun), is the storage Type `stored` (Origins
    // erased), and the abstract parts met whose instance holds a part of that Type (`abstracts`); through parts held by value and such
    // layers, within StorageBound.
    private void Sites(BoundType declared, BoundType signature, BoundType stored, List<BoundType> abstracts, int depth)
    {
        declared = this.Selected(declared, signature);
        if (Abstract(declared))
        {
            var (from, count, _) = this.Parts(signature, this.retentionViews.Instantiated);
            for (var p = from; p < from + count; p++)
            {
                if (this.Fits(stored, this.retentionPartList[p].Part, this.retentionViews.Kept))
                {
                    abstracts.Add(declared);
                    break;
                }
            }

            return;
        }

        if (depth > StorageBound)
        {
            return;
        }

        var mine = this.FormRun(declared, this.retentionViews.Kept, out _);
        var theirs = this.FormRun(signature, this.retentionViews.Instantiated, out _);
        for (var i = 0; mine.End - mine.Start == theirs.End - theirs.Start && i < mine.End - mine.Start; i++)
        {
            var (entry, counterpart) = (this.retentionHeld[mine.Start + i], this.retentionHeld[theirs.Start + i]);
            var layer = entry.Step == HoldStep.Exclusive || ((entry.Flags & HoldFlags.Raw) != 0 && entry.Step != HoldStep.Address);
            if (entry.Part is not { } part || counterpart.Part is not { } instance || !(layer || this.HeldByValue(declared, entry)))
            {
                continue;
            }

            if (layer && this.Fits(stored, instance, this.retentionViews.Kept))
            {
                this.retentionSites.Add(part);
            }

            this.Sites(part, instance, stored, abstracts, depth + 1);
        }

        this.retentionHeld.RemoveRange(theirs.Start, theirs.End - theirs.Start);
        this.retentionHeld.RemoveRange(mine.Start, mine.End - mine.Start);
    }

    // The links of every value into every argument of a callable with a record (Standing over the argument's Parts, and StandingBound over them
    // as the call binds them, where no shown value fills the place: Unfilled), once per computation; a bound's call receiver is its parameter 0
    // (Hand): `f: uniq/F` meets `uniq/F` at no layer, a value holding F meets its F one layer down; then at its record's input 0 (RecordOf's
    // lift).
    private void Links(OriginPremiseEnvironment environment, int inputs)
    {
        for (var a = 0; a < this.retentionArgs.Count; a++)
        {
            var (k, declared, bound, hidden, lift, taken) = this.retentionArgs[a];
            foreach (var (x, part) in this.retentionBehind)
            {
                if (hidden && this.Identical(part, declared, this.retentionViews.Kept))
                {
                    this.retentionLinks.Add((a, x, 0, 0));
                }
            }

            var (from, count, _) = hidden ? default : this.Parts(declared);
            for (var q = from; q < from + count; q++)
            {
                var (place, above, _, _, _) = this.retentionPartList[q];
                for (var x = 0; (above + lift == 0 || taken.Length > inputs) && x < this.retentionValues.Count; x++)
                {
                    this.Link(a, x, this.Standing(this.retentionValues[x], place), above + lift);
                }
            }

            (from, count, _) = hidden || !this.retentionBinds ? default : this.BoundParts(declared, bound);
            for (var q = from; q < from + count; q++)
            {
                var place = this.retentionPartList[q];
                var asked = (place.Reads + lift == 0 || taken.Length > inputs) && this.Unfilled(place, this.retentionHanded[k].Binder);
                for (var x = 0; asked && x < this.retentionValues.Count; x++)
                {
                    this.Link(a, x, this.StandingBound(environment, this.retentionValues[x], place, this.retentionHanded[k].Binder), place.Reads + lift);
                }
            }
        }
    }

    // The links of one value into one argument at `depth`, one per read of `reads` (Standing).
    private void Link(int argument, int value, int reads, int depth)
    {
        for (var read = 0; read < Levels; read++)
        {
            if ((reads >> read & 1) != 0)
            {
                this.retentionLinks.Add((argument, value, read, depth));
            }
        }
    }

    // The reads, a bit for each that Parts counts (0 to 2, Levels), at which a value has a part that may stand at a place, by their
    // declared Types (Meets): the one question of an argument (Links), of a position (Bring) and of whether the body can form an argument
    // (CanCall). A composed value's part in which no Loan of the composition stands gives none (HoldsNoLoan, 14.2), nor does the Abstract
    // entry, which shows no part; an input's own part is its own value.
    private int Standing(in ComposedValue value, BoundType place)
    {
        var (from, count, _) = value.Declared is { } declared ? this.Parts(declared) : default;
        var reads = 0;
        for (var p = from; p < from + count; p++)
        {
            var part = this.retentionPartList[p];
            if ((reads >> part.Reads & 1) == 0 && !(value.Callable >= 0 && HoldsNoLoan(part.Part)) && this.Meets(part.Part, place))
            {
                reads |= 1 << part.Reads;
            }
        }

        return reads;
    }

    // SPEC 15.6.4 ("applied to that callable's instantiated signature"; DECISIONS R7-M480): the same at a place that the callee declares as a
    // borrow, by the Types as this call binds them (`place`: the bound part beside the declared one, Other). The body is checked once and does with
    // its Types what Standing says, but a function that it calls may have a specialization that knows an open part (SPEC 8.13.2, the owner's
    // O-926 (K), O-981 (1)), so the place can hold what a result of that Type at that Origin could: each part of the value as what reading it
    // gives (Taken, CanHold). A part of an input lasts the place's Origin by the body's own premises as this call binds them, no relation of a
    // callable that it is handed (Lasts): the header of such a function states no more than the body can prove. What a callable gives
    // lasts as long as what it takes (Give), and a per-call Origin, which `binder` binds (null: none), the body chooses. Where neither declared Type
    // varies by instance the two readings are one and Standing answered.
    private int StandingBound(OriginPremiseEnvironment environment, in ComposedValue value, in StatedPart place, Koto? binder)
    {
        var reads = 0;
        var open = place.Other is not { VariesByInstance: false };
        var (from, count, _) = this.retentionBinds && value.Declared is { } declared && (open || declared.VariesByInstance) ? this.BoundParts(declared, value.Stored) : default;
        _ = this.BorrowReferent(this.PlaceBorrow(place.Part), out var origin, out _);
        var (marks, stamp) = (Reused(ref this.retentionWholeMarks, environment.Closure.NodeCount + 1), (int?)null);
        for (var p = from; p < from + count; p++)
        {
            var part = this.retentionPartList[p];
            if ((reads >> part.Reads & 1) == 0 && (open || part.Other is not { VariesByInstance: false }) && !HoldsNoLoan(part.Part) &&
                this.CanHold(place.Part, this.Taken(part)) &&
                (origin is null || value.Callable >= 0 || NamesPerCall(origin, binder) || this.Lasts(environment, part.Part, marks, stamp ??= this.Mark(environment, this.PremiseNode(environment, origin), OriginPremiseRules.Of(OriginPremiseRule.Handed), marks))))
            {
                reads |= 1 << part.Reads;
            }
        }

        return reads;
    }

    // The parts of a declared Type as the call binds it (null: no counterpart, so the declared Type, open as it stands), each beside its
    // declared counterpart.
    private (int Start, int Count, bool Cut) BoundParts(BoundType declared, BoundType? bound)
        => this.Parts(bound ?? declared, this.retentionViews.Instantiated, declared, this.retentionViews.Kept);

    // One round (design-t 5.4): each argument from its links, then each callable's result and the arguments it writes from its record's
    // rows; whether a value grew. The order within a round leaves the least fixpoint unchanged (every step is a monotone join).
    private bool Give(int inputs)
    {
        var changed = false;
        foreach (var (argument, value, reads, depth) in this.retentionLinks)
        {
            var (arg, keep) = (this.retentionArgs[argument].Keep, this.retentionKeeps[value]);
            for (var level = 0; level * inputs < arg.Length && (keep.Length > inputs || level + reads == 0); level++)
            {
                // Lift: d layers down puts In at level d, the rest below it (Read's levels, one row at a time).
                changed |= JoinRow(arg.AsSpan(Math.Min(level + depth, 2) * inputs, inputs), keep.AsSpan(Math.Min(level + reads, 2) * inputs, inputs));
            }
        }

        foreach (var (k, start) in this.retentionComposed)
        {
            var count = TyCtxt.Inputs(this.retentionHanded[k].Declared!).Length;
            for (var x = inputs; x < this.retentionValues.Count; x++)
            {
                if (this.retentionValues[x] is { Callable: var callable, Row: { } row } && callable == k)
                {
                    changed |= this.GiveInto(this.retentionKeeps[x], row, this.retentionBars[x], start, count, inputs);
                }
            }
        }

        return changed;
    }

    // Joins what a record's row gives (Value: an argument and a read of it; Content: a read; Chain: two) into a value in itself, an own
    // value that stands one read through a barred argument (Bar) as what is read through it; what lies below it is its own Parts' (13.1);
    // whether it grew.
    private bool GiveInto(RetentionKind[] into, StorageRetention row, bool[]? bars, int start, int count, int inputs)
    {
        var changed = false;
        for (var r = 0; r < count; r++)
        {
            var kind = Row(row, r);
            if (kind == RetentionKind.None)
            {
                continue;
            }

            var arg = this.retentionArgs[start + r].Keep;
            for (var i = 0; i < inputs; i++)
            {
                for (var level = 0; level < into.Length / inputs; level++)
                {
                    var below = Read(arg, inputs, level, i, 1);
                    below = level > 0 || bars is null || !bars[r] ? below
                        : Read(arg, inputs, 0, i, 2) | ((below & RetentionKind.Value) != 0 ? (below & ~RetentionKind.Value) | RetentionKind.Content : below);
                    var given = ((kind & RetentionKind.Value) != 0 ? Read(arg, inputs, level, i, 0) | below : RetentionKind.None) |
                        ((kind & RetentionKind.Content) != 0 ? below : RetentionKind.None) |
                        ((kind & RetentionKind.Chain) != 0 ? Read(arg, inputs, level, i, 2) : RetentionKind.None);
                    ref var slot = ref into[(level * inputs) + i];
                    changed |= (given & ~slot) != 0;
                    slot |= given;
                }
            }
        }

        return changed;
    }

    // The parts of a declared Type in the callee's kept view (design-t 5.2, 13.4), the one walker of a Type's parts by reads (Hidden's,
    // Compose's): each (part, reads) once, entered at the shallowest depth it is met at (Enters, the bounded walks' rule, PLAN G571): none at
    // the Type itself, a part held by value at its holder's, one more past a borrow or a raw layer stating an Origin (Chain's level from the
    // second), nothing past a raw layer stating no Origin; `Lends`: no shared layer or ReadOnly payload lies above it. `Cut`: the walk left
    // a part past StorageBound; its reader names the subject.
    // Keyed by the Type and the view: Sites reads an instance's Types in the instantiated view, every other reader a declared Type in the
    // kept one, and one Type may be both (a callee's own `H<X>` at a caller that shares X), with other forms in each (FormRun).
    private (int Start, int Count, bool Cut) Parts(BoundType declared) => this.Parts(declared, this.retentionViews.Kept);

    // Beside another Type (`other`, read in `others`: the same part as another declaration states it), each part comes with its counterpart
    // there, as Sites pairs two forms of one Type: the entries of one index; below a part the other side leaves open, the open part itself
    // (StatedPlace.Inside), and where the two forms do not pair, none (TyCtxt.StatedParts, SPEC 8.13.2).
    private (int Start, int Count, bool Cut) Parts(BoundType declared, RetentionView view, BoundType? other = null, RetentionView others = default)
    {
        if (this.retentionPartRuns.TryGetValue((declared, view, other), out var known))
        {
            return known;
        }

        this.retentionPartDepths.Clear();
        var start = this.retentionPartList.Count;
        Walk(new(declared, 0, other, other is null ? StatedPlace.None : StatedPlace.Writable, Lends: true), 0);
        known = (start, this.retentionPartList.Count - start, Past(this.retentionPartDepths, StorageBound));
        this.retentionPartRuns.Add((declared, view, other), known);
        return known;

        void Walk(StatedPart at, int depth)
        {
            var (type, reads, beside, place, lends) = at;
            ref var shallowest = ref CollectionsMarshal.GetValueRefOrAddDefault(this.retentionPartDepths, at, out var met);
            var listed = met && shallowest <= StorageBound;
            if (!Enters(ref shallowest, ref met, depth, StorageBound))
            {
                return; // Entered at this depth or shallower: what lies below it is listed there.
            }

            if (!listed)
            {
                this.retentionPartList.Add(at);
            }

            var run = this.FormRun(type, view, out var complete);
            this.retentionLimit |= !complete;
            var open = beside is { IsAbstract: true };
            var cases = BitOperations.PopCount((uint)this.LayerAdmitted(type)) > 1;
            var borrow = cases && this.BorrowReferent(type, out _, out _) is not null;
            var theirs = beside is null || open || type.IsAbstract ? default : this.FormRun(beside, others, out _);
            for (var i = run.Start; i < run.End; i++)
            {
                var entry = this.retentionHeld[i];
                var layer = ((entry.Flags & HoldFlags.Raw) != 0 && entry.Step != HoldStep.Address) || entry.Step is HoldStep.Shared or HoldStep.Exclusive;
                if (entry.Part is { } part && (this.HeldByValue(type, entry) || layer))
                {
                    var counterpart = open ? beside : theirs.End - theirs.Start == run.End - run.Start ? this.retentionHeld[theirs.Start + i - run.Start].Part : null;
                    var writable = layer ? entry.Step == HoldStep.Exclusive : (entry.Flags & HoldFlags.ReadOnly) == 0;
                    var below = beside is null ? StatedPlace.None : (writable ? place & StatedPlace.Writable : StatedPlace.None) | (open ? StatedPlace.Inside : StatedPlace.None);
                    below |= cases && !(borrow && entry.Step == HoldStep.Shared) ? StatedPlace.Cased : place & StatedPlace.Cased;
                    Walk(new(part, this.HeldByValue(type, entry) ? reads : Math.Min(reads + 1, 2), counterpart, below, lends && entry.Step != HoldStep.Shared && (entry.Flags & HoldFlags.ReadOnly) == 0), depth + 1);
                }
            }

            this.retentionHeld.RemoveRange(theirs.Start, theirs.End - theirs.Start);
            this.retentionHeld.RemoveRange(run.Start, run.End - run.Start);
        }
    }

    // SPEC 15.6.4 (design-t 5.3): whether a value of Type `value` may stand at a place of Type `place`, by the declared Types alone: one
    // Type (Identical); a Borrow formed through the value's borrow layer, of what that layer's entry shows, as CanHold asks for the
    // contract's own result (BorrowsFrom of Hold.Shown: any Type behind a view of an open struct, SPEC 3.3.1; past a shared layer an exclusive
    // place only of storage whose Places no Type shows); raw to raw; or (C1) an object view place (`objref`, `objuniq`) formed from any value that names
    // an Origin, conservatively. A handle place (`obj`, `rc`, `arc`) meets by case 1 only: a body forms a view from a handle or borrow,
    // never a handle from a view or borrow (design-t 5.3 (3), M's ruling; attack's s5-rcbx-hr). The body cannot turn an opaque value into
    // another Type: an abstract part meets only by the first, and a borrow of one lends a borrow of that one Type alone (PLAN G2620); what a
    // function that the body calls makes of either is StandingBound's (PLAN G2648). A pair place is the borrow that any of its admitted cases is (PlaceBorrow), a pair value one only where each is. No
    // Origin is read here: the result's rows read it.
    private bool Meets(BoundType value, BoundType place)
    {
        if (this.Identical(value, place, this.retentionViews.Kept))
        {
            return true;
        }

        var borrow = this.PlaceBorrow(place);
        if (this.BorrowReferent(borrow, out _, out var exclusive) is { } asked && this.BorrowReferent(value, out _, out var lends) is { } referent)
        {
            return Abstract(referent) ? (lends || !exclusive) && this.Identical(referent, asked, this.retentionViews.Kept)
                : this.BorrowsFrom(borrow, this.BorrowLayer(value, this.retentionViews.Kept, out _)?.Shown, !lends, this.retentionViews.Kept);
        }

        if (value.IsAbstract || place.IsAbstract)
        {
            return false;
        }

        if (value.IsPointer && place.IsPointer)
        {
            return true;
        }

        return place is { Kind: BoundTypeKind.Semantics, Semantics: SemanticsKind.ObjRef or SemanticsKind.ObjUniq } &&
            value.CarriesAnyOrigin;
    }

    // The borrow that a place may be (Meets). A pair place is a shared borrow where any admitted case is one, else an exclusive one (SPEC
    // 15.6.2: a shared layer lends no exclusive borrow), and an object view where any admitted borrow is one, whose object may be a derived
    // one (Referent's reading of a pair layer). Any other place, and a pair with no borrow case, is as it stands. A pair value is a borrow
    // only where each admitted case is (BorrowReferent).
    private BoundType PlaceBorrow(BoundType place)
    {
        var borrows = this.LayerAdmitted(place) & SemanticsMask.Borrow;
        if (borrows == SemanticsMask.None || !TryPairLayer(place, out _, out var target))
        {
            return place;
        }

        var view = (borrows & (SemanticsMask.ObjRef | SemanticsMask.ObjUniq)) != 0;
        var semantics = (borrows & (SemanticsMask.Ref | SemanticsMask.ObjRef)) != 0
            ? view ? SemanticsKind.ObjRef : SemanticsKind.Ref
            : view ? SemanticsKind.ObjUniq : SemanticsKind.Uniq;
        return this.Form(semantics, target, this.OuterOrigin(place));
    }

    // Each storage's gate (design-t 5.5): input i has Value where the Whole closure from one of its targets or positions reaches a source of i
    // whose whole path lasts it (Fitted) or the call's solved Origins still decide (Conjunction), and Content where the path ends before. Storages
    // asks both of its direct rows too, but under another closure and with CanHold, and keeps the pairs: the loops share those members alone.
    // Content and Chain where it reaches an occurrence of i that states an Origin: what a read through i carries, "or in turn through a borrow so
    // read" (SPEC 15.6.4); one that stands for an abstract Type's own value, its carrier or its owned atom (StatesOrigins), Content alone, as that
    // Type's own Origins are fixed outside the body, where nothing ends their Loans, and where the call fixes the Type its Origins are stated.
    // Gate adds the undecided sources' kinds. retentionOwnGates: whether a source of i so
    // reached is of i's own value, not one formed through it.
    private void Gates(OriginPremiseEnvironment environment, (int[] First, int[] Next, int[] SourceFirst, int[] SourceNext, int[] Marks) links)
    {
        var inputs = this.retentionArguments.Count;
        var gates = Reused(ref this.retentionGates, this.storageTypes.Count * inputs);
        Array.Clear(gates, 0, this.storageTypes.Count * inputs);
        var owns = Reused(ref this.retentionOwnGates, this.storageTypes.Count * inputs);
        Array.Clear(owns, 0, this.storageTypes.Count * inputs);
        foreach (var (storage, node, _, _, _) in this.storageTargets)
        {
            Reach(storage, node);
        }

        foreach (var (storage, node, _, _, _, _, _) in this.storagePositions)
        {
            Reach(storage, node);
        }

        void Reach(int storage, int node)
        {
            if (node < 0)
            {
                return;
            }

            var (stamp, position) = (this.Mark(environment, node, default, links.Marks), this.Instantiated(environment, node));
            foreach (var reached in this.Closure(environment, node, default))
            {
                for (var atom = reached < links.First.Length ? links.First[reached] : -1; atom >= 0; atom = links.Next[atom])
                {
                    var occurrence = this.retentionAtoms[atom];
                    gates[(storage * inputs) + occurrence.Input] |= occurrence.Kind is null ? RetentionKind.None
                        : RetentionKind.Content | (occurrence.Origin is { OwnedType: null } ? RetentionKind.Chain : RetentionKind.None);
                }

                for (var source = reached < links.SourceFirst.Length ? links.SourceFirst[reached] : -1; source >= 0; source = links.SourceNext[source])
                {
                    var found = this.retentionSources[source];
                    var lasts = this.Fitted(environment, found, links.Marks, stamp);
                    if (!lasts && position is not null)
                    {
                        var (start, count) = this.Conjunction(environment, found, links.Marks, stamp, position);
                        this.retentionConjuncts.RemoveRange(start, count);
                        lasts = count > 0;
                    }

                    gates[(storage * inputs) + found.Input] |= lasts ? RetentionKind.Value : RetentionKind.Content;
                    owns[(storage * inputs) + found.Input] |= found.Own is not null;
                }
            }
        }
    }

    // SPEC 15.6.4 (design-t 5.5, 13.1): what the composed values give a position of storage `storage` whose declared Type is `place` (`bound`, as
    // the call binds it), each value linked to it with no layer between, and at an abstract or Type-less one (null: past a reference a kept binding hides, or the
    // Abstract storage) what an Abstract entry keeps, through the storage's gate; `excluded`, the storage's own exclusion (R's), none, and
    // input `output`, whose root storage it is, its own value only where the Whole closure reaches its own layer (retentionOwnGates): these
    // Types, Origins erased, do not tell a pointer into its own pointee (an adapter's `Loan<uniq/u8>` Field, SPEC 22.9). Its row, reused, which the caller
    // joins (Storages; HiddenKinds under the bound Type's reads); none where nothing is composed.
    private ReadOnlySpan<RetentionKind> Bring(OriginPremiseEnvironment environment, int storage, BoundType? place, BoundType? bound, int excluded, int output)
    {
        var inputs = this.retentionArguments.Count;
        var brought = Reused(ref this.retentionBrought, inputs);
        Array.Clear(brought, 0, inputs);
        if (this.retentionComposed.Count == 0)
        {
            return brought.AsSpan(0, inputs);
        }

        var hides = place is null || storage == AbstractStorage || Abstract(place);
        var position = hides ? default : new StatedPart(bound ?? place!, 0, place, StatedPlace.None, Lends: false);
        var asked = this.retentionBinds && !hides && output == CallRetention.ResultOutput && this.Unfilled(position, null); // A written storage's old value fills it.
        for (var x = inputs; x < this.retentionValues.Count; x++)
        {
            var declared = this.retentionValues[x].Declared;
            var keep = this.retentionKeeps[x];
            if (declared is null)
            {
                for (var i = 0; hides && i < inputs; i++)
                {
                    brought[i] |= keep[i]; // The Abstract entry: at an abstract or Type-less position (13.1).
                }

                continue;
            }

            if (place is null || storage == AbstractStorage)
            {
                continue;
            }

            var reads = this.Standing(this.retentionValues[x], place) | (asked ? this.StandingBound(environment, this.retentionValues[x], position, null) : 0);
            for (var read = 0; read < Levels; read++)
            {
                for (var i = 0; (reads >> read & 1) != 0 && i < inputs; i++)
                {
                    brought[i] |= Read(keep, inputs, 0, i, read);
                }
            }
        }

        var kinds = this.retentionKinds[storage];
        for (var i = 0; i < inputs; i++)
        {
            var gate = this.retentionGates[(storage * inputs) + i];
            var undecided = this.retentionUndecided[i].Raw | this.retentionUndecided[i].Free;
            gate |= !this.retentionArguments[i].CarriesAnyOrigin || this.MayRetain(kinds, storage, i) ? undecided : RetentionKind.None;
            var pointee = i == output && storage == OwnStorage && !this.retentionOwnGates[(storage * inputs) + i];
            brought[i] = i == excluded ? RetentionKind.None : brought[i] & Allowed(gate) & (pointee ? ~RetentionKind.Value : ~RetentionKind.None);
        }

        return brought.AsSpan(0, inputs);
    }

    // One of Compose's values: an input (Callable -1), or what callable Callable gives or lends. Declared: its declared Type (null: the Abstract
    // entry, which no part shows); Row: what gives what it keeps in itself (null: an input, or a lent place, whose argument's links do);
    // Stored: its Type as the call binds it, a written storage's the one that the row gives (null: the Abstract entry, or no counterpart).
    private readonly record struct ComposedValue(BoundType? Declared, int Callable, StorageRetention? Row, BoundType? Stored);
}
