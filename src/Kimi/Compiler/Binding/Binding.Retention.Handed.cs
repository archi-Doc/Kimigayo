// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// SPEC 15.6.4 ("or where a callable the instantiated contract hands the callee's body ... may retain the argument there by this section
// applied to that callable's signature, through its result or its writes"; "These rules compose through any number of such calls"; PLAN
// G2301; design-t 5.2 to 5.5). Contract:
// - Responsibility: what the callables a contract hands its body (retentionHanded, each with its record, TyCtxt.RecordOf) keep, composed
//   by their records, and the rows it gives the storages of the contract being computed (Bring), through the gate of their Whole closures.
// - Inputs: the list's entries with a record (their Declared, in the callee's kept view), the contract's declared inputs (SignatureInput),
//   the storages' targets and positions (Storages).
// - Outputs: rows in retentionKinds; the contract's Limit, Unsupported or a subject (retentionPast) where a record is one or is Deep.
// - Invariants: the declared Types alone link two values (Meets: Identical parts, a Borrow formed through a part, raw to raw, an object
//   view conservatively); no link by related Origins; composition is monotone, so its rounds end.
// - Prohibitions: no closure of its own over Origins (Storages' Whole closure gates it); no clause for one callable form.
public sealed partial class Binding
{
    private const int Levels = 3; // In, Below, Deep.

    // Compose's values (design-t 5.4, 13.1): the contract's inputs (Callable -1, Row null), then, per callable with a record, its result
    // (the record's Result row) and each storage its record says it may write through an argument, a bound's call receiver at parameter 0
    // among them (G2401's Rule E: SPEC 15.6.4, "including storage reached through a Closure's captures") (Own, each Reached entry), and,
    // after the fixpoint, a lent place per exclusive layer of its result (LentPlaces, T3), each with its declared Type (null: the Abstract
    // entry, which no part shows) and the row that gives what it keeps in itself (none for a lent place).
    private readonly List<(BoundType? Declared, int Callable, StorageRetention? Row)> retentionValues = new();
    private readonly List<RetentionKind[]> retentionKeeps = new(); // Per value: what it keeps in itself, one read below and deeper (In, Below, Deep; each per input).
    private readonly List<(int Callable, int Argument, int Value, int Reads, int Depth)> retentionLinks = new(); // A value at `Reads` reads is a part of an argument's Type at `Depth` (Meets).
    private readonly List<RetentionKind[]> retentionArgs = new(); // Per callable and argument (a bound's receiver first, its parameter 0): what the body may pass there.
    private readonly List<(int Callable, int Start)> retentionComposed = new(); // Per callable with a record: its list index, first argument.
    private readonly Dictionary<(BoundType Type, BoundType? Other), (int Start, int Count, bool Cut)> retentionPartRuns = new(); // Parts, per Type (beside another) and computation.
    private readonly List<StatedPart> retentionPartList = new();
    private readonly Dictionary<StatedPart, int> retentionPartDepths = new(); // Parts' walk: Enters' depths.
    private readonly List<BoundType> retentionSites = new(); // Sites' answer, reused.
    private RetentionKind[] retentionGates = []; // Per storage of the walk made and input: what its Whole closures let through (Gate).
    private RetentionKind[] retentionBrought = []; // Bring's row, reused.

    // What a value keeps after `reads` reads (design-t 5.4's read): one read moves Below to In and Deep to Below and Deep. A written
    // storage keeps one level (design-t 14.3): the storages past its layers are the record's other entries, so a read through it keeps none.
    private static RetentionKind Read(RetentionKind[] keep, int inputs, int level, int input, int reads)
        => keep.Length == Levels * inputs ? keep[(Math.Min(level + reads, 2) * inputs) + input]
            : level + reads == 0 ? keep[input] : RetentionKind.None;

    // A part in which no Loan of the composition stands (design-t 14.2, 15.2): SPEC 15.6.4's raw sentence, a raw layer whose step is
    // Address (StepOf, the raw step's owner) carries an address, never a Loan; and a part with no Origin and no abstract part at or below
    // it (a scalar, an Origin-free aggregate), held by the owner's O-867 (A): without it, revision 2 refused valid programs dev accepts
    // (t-restart/out/r2-vs-r1.txt), each on its string-interpolation line (the library writer's record). That arm departs from 15.6's
    // Holders sentence for a composed value: it leaves only `hc-i` (with `hc2-i` and `hc-tup-i`) accepted, as dev does; `lend-i`,
    // `lendf-i`, `alias-i` and `n-lendreq-i` are PLAN G2304's and G2307's (T3), `m-v-virt-i` G2311's, and `n-hclo-i` and `ne-hand-i` are
    // closed by G2401's Rule E. Removal: PLAN G2401's held rows (M's `Loan<T>` answer, then H1 rerun). A composed value's part of this kind
    // holds nothing of the composition (Bring, Links); an input's own part is its own value (a raw source's address) and links as any part.
    internal static bool HoldsNoLoan(BoundType part) => part.IsPointer ? StepOf(part) == HoldStep.Address : !part.CarriesAnyOrigin && !part.HasAbstractPart;

    // A record's kinds for its input `input` (never indexed past its Kinds: CallRetention.None has none), a pair counted as Value (5.7).
    private static RetentionKind Row(StorageRetention row, int input)
    {
        var kind = input < row.Kinds.Length ? row.Kinds[input] : RetentionKind.None;
        foreach (var pair in row.Pairs)
        {
            kind |= pair.Input == input ? RetentionKind.Value : RetentionKind.None;
        }

        return kind;
    }

    // What lets a composed row into a storage (design-t 5.5): Value and Chain where the gate has Value, Content where it has Content.
    private static RetentionKind Allowed(RetentionKind gate)
        => ((gate & RetentionKind.Value) != 0 ? RetentionKind.Value | RetentionKind.Chain : RetentionKind.None) | (gate & RetentionKind.Content);

    // SPEC 15.6.4 (design-t 5.4): the least fixpoint of what the body may pass each handed callable with a record and what it gives back,
    // read by Bring. An input keeps itself (Value, a read through it Content, deeper Chain); a value linked into an argument at y reads and
    // d layers down puts what it keeps there (Read, Lift); a record's row moves an argument into the callable's result or into the
    // argument it writes (Give). A Limit or Unsupported record is the contract's; a Deep one adds its signature as a subject (N1).
    private void Compose(int inputs)
    {
        this.retentionValues.Clear();
        this.retentionKeeps.Clear();
        this.retentionLinks.Clear();
        this.retentionArgs.Clear();
        this.retentionComposed.Clear();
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
                this.retentionArgs.Add(new RetentionKind[Levels * inputs]);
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
            this.AddValue(this.SignatureInput(i), -1, null, keep);
        }

        foreach (var (k, _) in this.retentionComposed)
        {
            var (declared, record) = (handed[k].Declared!, handed[k].Record!);
            this.AddValue(declared.Components[1], k, record.Result, new RetentionKind[Levels * inputs]);
            foreach (var written in record.Writes)
            {
                this.WrittenValues(k, TyCtxt.Inputs(declared)[written.Output], TyCtxt.Inputs(handed[k].Signature)[written.Output], written, inputs);
            }
        }

        foreach (var (declared, _, _) in this.retentionValues)
        {
            if (declared is not null && this.Parts(declared).Cut)
            {
                this.retentionPast.Add((declared, this.retentionViews.Kept.Cases)); // A value's parts past the bound: its Declared is the subject.
            }
        }

        this.Links(inputs);
        for (var changed = true; changed;)
        {
            changed = false;
            foreach (var (k, start) in this.retentionComposed)
            {
                changed |= this.Give(k, start, inputs);
            }
        }

        this.LentPlaces(inputs);
    }

    // SPEC 15.6.4 ("where the result of such a callable, or a part of it, may be an exclusive borrow formed within an input's storage,
    // that storage keeps whatever the body or a handed callable may write there", O-838 (A)), 15.3.5 (T3, design 3.1): per callable with
    // a record and each exclusive layer of its result's Declared Type (Parts; an abstract referent included), the lent place: an Abstract
    // entry (Declared null, no row) keeping what each value keeps at every part of it that stands in the layer's referent (StandsIn; a
    // composed value's part that holds no Loan aside, as Links): the body's writes and a handed writer's alike. Bring places it where a storage's
    // part is hidden, and the gate picks the lending input's storage by AddErasedSignature's lent relation (LendRelations). Nothing reads a
    // lent place but Bring, so it is computed once, after the fixpoint, over the values before it; a bare abstract result part has none
    // (the body cannot write into what it hides), only the relation.
    private void LentPlaces(int inputs)
    {
        var count = this.retentionValues.Count;
        foreach (var (k, _) in this.retentionComposed)
        {
            var (from, parts, _) = this.Parts(this.retentionHanded[k].Declared!.Components[1]);
            for (var q = from; q < from + parts; q++)
            {
                if (this.BorrowReferent(this.retentionPartList[q].Part, out _, out var exclusive) is not { } referent || !exclusive)
                {
                    continue;
                }

                var keep = new RetentionKind[inputs];
                for (var x = 0; x < count; x++)
                {
                    if (this.retentionValues[x].Declared is not { } value)
                    {
                        continue;
                    }

                    var (start, size, _) = this.Parts(value);
                    for (var p = start; p < start + size; p++)
                    {
                        var (part, reads, _, _) = this.retentionPartList[p];
                        if ((x >= inputs && HoldsNoLoan(part)) || !this.StandsIn(part, referent))
                        {
                            continue;
                        }

                        for (var i = 0; i < inputs; i++)
                        {
                            keep[i] |= Read(this.retentionKeeps[x], inputs, 0, i, reads);
                        }
                    }
                }

                this.AddValue(null, k, null, keep);
            }
        }
    }

    // SPEC 15.6.4 ("that storage keeps whatever the body or a handed callable may write there"; T3 c1b, C-2's attacker): the one meet of a
    // lent place: whether a value's part may stand in the storage whose Type is `referent`: it meets the referent or a part the referent
    // holds by value (Meets over the referent's own Parts walk at reads 0: a Field, a base's Field, a Tuple element, an Option or Enum
    // payload, an element), into which the body may write it or build a value around it. A part past a layer is another storage: past an
    // exclusive one, that layer's own lent place; past a shared one, none.
    private bool StandsIn(BoundType part, BoundType referent)
    {
        var (from, count, _) = this.Parts(referent);
        for (var r = from; r < from + count; r++)
        {
            if (this.retentionPartList[r].Reads == 0 && this.Meets(part, this.retentionPartList[r].Part))
            {
                return true;
            }
        }

        return false;
    }

    // Clears what Compose kept for the computation (EndRetention): no Type stays past it.
    private void EndCompose()
    {
        this.retentionValues.Clear();
        this.retentionKeeps.Clear();
        this.retentionLinks.Clear();
        this.retentionArgs.Clear();
        this.retentionComposed.Clear();
        this.retentionPartRuns.Clear();
        this.retentionPartList.Clear();
        this.retentionPartDepths.Clear();
        this.retentionSites.Clear();
    }

    private void AddValue(BoundType? declared, int callable, StorageRetention? row, RetentionKind[] keep)
    {
        this.retentionValues.Add((declared, callable, row));
        this.retentionKeeps.Add(keep);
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
                this.AddValue(null, k, row, new RetentionKind[inputs]);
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
                this.AddValue(site, k, row, new RetentionKind[inputs]);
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
                if (this.Fits(stored, this.retentionPartList[p].Part))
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

            if (layer && this.Fits(stored, instance))
            {
                this.retentionSites.Add(part);
            }

            this.Sites(part, instance, stored, abstracts, depth + 1);
        }

        this.retentionHeld.RemoveRange(theirs.Start, theirs.End - theirs.Start);
        this.retentionHeld.RemoveRange(mine.Start, mine.End - mine.Start);
    }

    // The links of every value into every argument of a callable with a record (Meets over their Parts), once per computation; a bound's
    // call receiver is its parameter 0 (Hand): `f: uniq/F` meets `uniq/F` at no layer, a value holding F meets its F one layer down; then
    // at its record's input 0 (RecordOf's lift).
    private void Links(int inputs)
    {
        foreach (var (k, start) in this.retentionComposed)
        {
            var (parameters, lift) = (TyCtxt.Inputs(this.retentionHanded[k].Declared!), this.retentionHanded[k].ReceiverLift);
            for (var a = 0; a < parameters.Length; a++)
            {
                var argument = start + a;
                for (var x = 0; x < this.retentionValues.Count; x++)
                {
                    if (this.retentionValues[x].Declared is not { } value)
                    {
                        continue;
                    }

                    var (from, count, _) = this.Parts(value);
                    var (to, places, _) = this.Parts(parameters[a]);
                    for (var p = from; p < from + count; p++)
                    {
                        if (x >= inputs && HoldsNoLoan(this.retentionPartList[p].Part))
                        {
                            continue; // A composed value's address part holds nothing of the composition (14.2).
                        }

                        for (var q = to; q < to + places; q++)
                        {
                            if (this.Meets(this.retentionPartList[p].Part, this.retentionPartList[q].Part))
                            {
                                this.retentionLinks.Add((k, argument, x, this.retentionPartList[p].Reads, this.retentionPartList[q].Reads + (a == 0 ? lift : 0)));
                            }
                        }
                    }
                }
            }
        }
    }

    // One round for callable k (design-t 5.4): its arguments from their links, then its result and the arguments it writes from its
    // record's rows; whether a value grew.
    private bool Give(int k, int start, int inputs)
    {
        var record = this.retentionHanded[k].Record!;
        var count = TyCtxt.Inputs(this.retentionHanded[k].Declared!).Length;
        foreach (var (callable, argument, value, reads, depth) in this.retentionLinks)
        {
            if (callable != k)
            {
                continue;
            }

            var (arg, keep) = (this.retentionArgs[argument], this.retentionKeeps[value]);
            for (var i = 0; i < inputs; i++)
            {
                for (var level = 0; level < Levels; level++)
                {
                    // Lift: d layers down puts In at level d, the rest below it.
                    arg[(Math.Min(level + depth, 2) * inputs) + i] |= Read(keep, inputs, level, i, reads);
                }
            }
        }

        var changed = false;
        for (var x = inputs; x < this.retentionValues.Count; x++)
        {
            if (this.retentionValues[x] is { Callable: var callable, Row: { } row } && callable == k)
            {
                changed |= this.GiveInto(this.retentionKeeps[x], row, start, count, inputs);
            }
        }

        return changed;
    }

    // Joins what a record's row gives (Value: an argument and a read of it; Content: a read; Chain: two) into a value in itself; what lies
    // below it is its own Parts' (13.1); whether it grew.
    private bool GiveInto(RetentionKind[] into, StorageRetention row, int start, int count, int inputs)
    {
        var changed = false;
        for (var r = 0; r < count; r++)
        {
            var kind = Row(row, r);
            if (kind == RetentionKind.None)
            {
                continue;
            }

            var arg = this.retentionArgs[start + r];
            for (var i = 0; i < inputs; i++)
            {
                for (var level = 0; level < into.Length / inputs; level++)
                {
                    var given = ((kind & RetentionKind.Value) != 0 ? Read(arg, inputs, level, i, 0) | Read(arg, inputs, level, i, 1) : RetentionKind.None) |
                        ((kind & RetentionKind.Content) != 0 ? Read(arg, inputs, level, i, 1) : RetentionKind.None) |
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
    // second), nothing past a raw layer stating no Origin. `Cut`: the walk left a part past StorageBound; its reader names the subject.
    // Keyed by the Type alone (M's C5): Sites reads an instance's Types in the instantiated view, every other reader a declared Type in
    // the kept one.
    private (int Start, int Count, bool Cut) Parts(BoundType declared) => this.Parts(declared, this.retentionViews.Kept);

    // Beside another Type (`other`, read in `others`: the same part as another declaration states it), each part comes with its counterpart
    // there, as Sites pairs two forms of one Type: the entries of one index; below a part the other side leaves open, the open part itself
    // (StatedPlace.Inside), and where the two forms do not pair, none (TyCtxt.StatedParts, SPEC 8.13.2).
    private (int Start, int Count, bool Cut) Parts(BoundType declared, RetentionView view, BoundType? other = null, RetentionView others = default)
    {
        if (this.retentionPartRuns.TryGetValue((declared, other), out var known))
        {
            return known;
        }

        this.retentionPartDepths.Clear();
        var start = this.retentionPartList.Count;
        Walk(new(declared, 0, other, other is null ? StatedPlace.None : StatedPlace.Writable), 0);
        known = (start, this.retentionPartList.Count - start, Past(this.retentionPartDepths, StorageBound));
        this.retentionPartRuns.Add((declared, other), known);
        return known;

        void Walk(StatedPart at, int depth)
        {
            var (type, reads, beside, place) = at;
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
                    Walk(new(part, this.HeldByValue(type, entry) ? reads : Math.Min(reads + 1, 2), counterpart, below), depth + 1);
                }
            }

            this.retentionHeld.RemoveRange(theirs.Start, theirs.End - theirs.Start);
            this.retentionHeld.RemoveRange(run.Start, run.End - run.Start);
        }
    }

    // SPEC 15.6.4 (design-t 5.3): whether a value of Type `value` may stand at a place of Type `place`, by the declared Types alone: one
    // Type (Identical); a Borrow formed through the value's borrow layer (BorrowsFrom: an exclusive place never through a shared layer); raw
    // to raw; or (C1) an object view place (`objref`, `objuniq`) formed from any value that names an Origin, conservatively. A handle place
    // (`obj`, `rc`, `arc`) meets by case 1 only: a body forms a view from a handle or borrow, never a handle from a view or borrow (design-t
    // 5.3 (3), M's ruling; attack's s5-rcbx-hr). An abstract part, and a borrow of one, meets only by the first: the body cannot turn an
    // opaque value into another Type.
    private bool Meets(BoundType value, BoundType place)
    {
        if (this.Identical(value, place, this.retentionViews.Kept))
        {
            return true;
        }

        if (value.IsAbstract || place.IsAbstract)
        {
            return false;
        }

        if (value.IsPointer && place.IsPointer)
        {
            return true;
        }

        if (this.BorrowReferent(place, out _, out _) is not null && this.BorrowReferent(value, out _, out var lends) is { } referent)
        {
            return !Abstract(referent) && this.BorrowsFrom(place, referent, !lends, this.retentionViews.Kept); // An opaque referent lends only itself (Identical).
        }

        return place is { Kind: BoundTypeKind.Semantics, Semantics: SemanticsKind.ObjRef or SemanticsKind.ObjUniq } &&
            value.CarriesAnyOrigin;
    }

    // Each storage's gate (design-t 5.5): input i has Value where the Whole closure from one of its targets or positions reaches a source of
    // i, Content where it reaches an occurrence of i; Gate adds the undecided sources' kinds.
    private void Gates(OriginPremiseEnvironment environment, (int[] First, int[] Next, int[] SourceFirst, int[] SourceNext, int[] Marks) links)
    {
        var inputs = this.retentionArguments.Count;
        var gates = Reused(ref this.retentionGates, this.storageTypes.Count * inputs);
        Array.Clear(gates, 0, this.storageTypes.Count * inputs);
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

            foreach (var reached in this.Closure(environment, node, default))
            {
                for (var atom = reached < links.First.Length ? links.First[reached] : -1; atom >= 0; atom = links.Next[atom])
                {
                    gates[(storage * inputs) + this.retentionAtoms[atom].Input] |= this.retentionAtoms[atom].Kind is null ? RetentionKind.None : RetentionKind.Content;
                }

                for (var source = reached < links.SourceFirst.Length ? links.SourceFirst[reached] : -1; source >= 0; source = links.SourceNext[source])
                {
                    gates[(storage * inputs) + this.retentionSources[source].Input] |= RetentionKind.Value;
                }
            }
        }
    }

    // SPEC 15.6.4 (design-t 5.5, 13.1): what the composed values give a position of storage `storage` whose declared Type is `place`, each
    // value linked to it with no layer between, and at an abstract or Type-less one (null: past a reference a kept binding hides, or the
    // Abstract storage) what an Abstract entry keeps, through the storage's gate; `excluded`, the storage's own exclusion (R's), none. Its row, reused, which the caller
    // joins (Storages; HiddenKinds under the bound Type's reads); none where nothing is composed.
    private ReadOnlySpan<RetentionKind> Bring(int storage, BoundType? place, int excluded)
    {
        var inputs = this.retentionArguments.Count;
        var brought = Reused(ref this.retentionBrought, inputs);
        Array.Clear(brought, 0, inputs);
        if (this.retentionComposed.Count == 0)
        {
            return brought.AsSpan(0, inputs);
        }

        var hides = place is null || storage == AbstractStorage || Abstract(place);
        for (var x = inputs; x < this.retentionValues.Count; x++)
        {
            var (declared, _, _) = this.retentionValues[x];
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

            var (from, count, _) = this.Parts(declared);
            for (var p = from; p < from + count; p++)
            {
                if (!HoldsNoLoan(this.retentionPartList[p].Part) && this.Meets(this.retentionPartList[p].Part, place))
                {
                    for (var i = 0; i < inputs; i++)
                    {
                        brought[i] |= Read(keep, inputs, 0, i, this.retentionPartList[p].Reads);
                    }
                }
            }
        }

        var kinds = this.retentionKinds[storage];
        for (var i = 0; i < inputs; i++)
        {
            var gate = this.retentionGates[(storage * inputs) + i];
            var undecided = this.retentionUndecided[i].Raw | this.retentionUndecided[i].Free;
            gate |= !this.retentionArguments[i].CarriesAnyOrigin || this.MayRetain(kinds, storage, i) ? undecided : RetentionKind.None;
            brought[i] = i == excluded ? RetentionKind.None : brought[i] & Allowed(gate);
        }

        return brought.AsSpan(0, inputs);
    }
}
