// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Compiler;

// Responsibility: the per-query answer tables of Binding's walks over a Type's parts (DECISIONS BU-19, BU-285), and the query number's
// one step (NextQuery), which StructuralCompletion's query memo, the HIR publisher's publication number (DECISIONS D-986) and the
// prerequisite walks' number (R7-N5 E) advance by too.
// An interned Type is a DAG, so a walk reaches
// a shared part along many paths; each walk that uses a table answers a function of the part and of its query's fixed inputs, so it
// decides each distinct part once per query and stays linear in the distinct parts. A walk whose visit of a part also depends on a Type
// beside it keys its entry by the pair (part, beside), so it decides each distinct pair once per query and stays linear in the distinct
// pairs; a walk of the part alone keys it by the part. A key compares by its own equality, which for a Type is identity: a Type is
// interned, and a Closure Type holds its whole context (BU-19, BU-60, BU-71). A walk whose visit depends on a further input stores, as
// the value, the input the key was last met with (WellFormedPremises' substituted part, DECISIONS R4-M164 U1e): a meet is a hit only
// when the caller's comparison with it holds, and otherwise revisits the key and overwrites it.
// Inputs: the key (a part, or a part and the Type beside it) and the stamp of a live query of the table.
// Outputs: the answer, or the input, that query recorded for the key, if any.
// Invariants: Begin gives every query a stamp no other query of the table has and a frame, its nesting depth's entries; every query
// ends (End), in LIFO order per table, so a table's live stamps are a stack (Begin pushes, End pops). An entry is read and written in
// the frame of the stamp it is asked under, found from the innermost, and carries that stamp, so an entry of an earlier query at the
// depth, of another pass or of an edit is stale and never read. A query begun during another (a nested entry call) writes only its own
// frame but for contractParts' base write, so it evicts nothing: the outer query keeps each entry, the answer its table's line (its
// comment) gives, the one recomputing it would give or, for contractParts and evidencePairs, the one their contracts assign (DECISIONS
// BU-285). A new pass, or the number's wrap, empties every frame, each keeping its capacity, so a warm pass allocates nothing once a
// depth has been reached.
// Must not carry an answer past its query, or serve two walks with different inputs under one stamp. A walk reads and writes under its
// own query's stamp, with two exceptions under another live stamp: a per-use walk's read of a decided entry of the live outer per-use
// walk (Binding.ConstraintValidation.Formation's CheckTypeConstraints), and contractParts' base read and base write, in the live
// evidence query's frame (Binding.ContractTypes' ContractPart). A read or write under a stamp that is not live, an End of a query that
// is not the innermost live one, or an emptying Begin under a live query is a broken contract (InternalInvariant), without recovery.
public sealed partial class Binding
{
    // A query-stamped memo's first query number: 0 is no query, the number an absent row or entry carries.
    internal const uint FirstQuery = 1;

    private readonly TypeMemo<BoundType, BoundType?> substitutedParts = new(); // SubstituteType's images.

    private readonly TypeMemo<BoundType, BoundType?> closedParts = new(); // CloseNestedTypes' images.

    // The images of the leaf rewrites, WithoutRawOrigins, SubstituteStoredOrigins, PublishedResult, ResolveLocalResultOrigins and
    // FittedSource (DECISIONS BU-58, BU-63; PLAN G492-a (ii)), RegionValuesAt, and LocalBorrowType's opening of a `let` local, whose answer mints a
    // part's regions the first time the query meets it (a function of the part within its query).
    private readonly TypeMemo<BoundType, BoundType?> rewrittenParts = new();

    // FormOfPlace's opened parts (PartForm), each keyed by the variance it stands at too, by which its Origins are regions or the place's own.
    private readonly TypeMemo<(BoundType Part, OriginVariance At), BoundType> partForms = new();

    // PlaceCommonType's Types of two parts of a place, each pair keyed by its variance too: one met again takes the regions of its first position, so both are linear.
    private readonly TypeMemo<(BoundType Left, BoundType Right, OriginVariance At), BoundType> placeForms = new();

    // Viewed's images of a declared Type's parts as its function's body sees them (PLAN G935 c3-2), each keyed by its depth too: the depth
    // bound's cut makes an answer a function of the depth where a premise chain is deeper than StorageBound.
    private readonly TypeMemo<(BoundType Declared, int Depth), BoundType?> viewedParts = new();

    // The states in which a walk met a part, one bit per state (DECISIONS BU-63): the existence walks OperandContexts,
    // ContainsAssociatedProjection, TypeAccessCovers, ProveTypeLengths, HasLocalRegion, HasRegionBounds, CarrierOf, TypeHole,
    // InferenceTypeInScope, HasRuntimeTypeDependency and MentionsSlots, and the walks whose revisit only repeats what they add,
    // CollectSlotEdges, StoredOrigins (a bit inside a held Function Type, one outside), ClosureType's Collect, AbstractParts (a
    // leaf recorded too), LocalInputRows, LocalBorrowType's MarkMerged (one query per opening, begun at its first part met again),
    // AccumulateSlots (a bit per polarity and StoragePosition), ScanPremises, OccurrenceOf's Occurrences and the call
    // positions' AddNames (a bit per polarity), and AddTypeClauseObligations, whose clauses' proofs walk premise environments in frames
    // above its own (DECISIONS BU-19). HasRuntimeTypeDependency, MentionsSlots and AddNames begin one query per call, its inputs (the
    // call's slots or solution and target sets) fixed, and a query begun inside one writes only its own frame, so each entry such a walk
    // keeps equals the answer recomputing it would give (PLAN G140 U3).
    private readonly TypeMemo<BoundType, byte> visitedParts = new();

    // The constructed parts OperandContexts found clear, whose query spans a capability request (R7-C6 a; Binding.ConstraintOperands'
    // ClearQuery): the one table whose query is not one walk's, its fixed inputs the declaration contexts' states during the request.
    private readonly TypeMemo<BoundType, byte> clearParts = new();

    // RetainsBorrow's false answers (PLAN G140 U3), a walk whose visit also reads the declarations on its path, but only where it cuts at
    // one already there: the value is the deepest path entry the false walk read (its path index and entry step; Entry 0 marks none), and
    // a meet is a hit while that entry is still on the path. Its own table: StoredType's substitution begins other tables' queries, never
    // this one, so its one query per Property is never nested, and each entry, read while its path entry is live, equals the answer
    // recomputing it would give.
    private readonly TypeMemo<BoundType, (int Index, uint Entry)> borrowParts = new();

    // The query number after a query's: the one step every query-stamped memo advances by (TypeMemo.Begin, StructuralCompletion.Clear;
    // R7-N5 B6b, the Front's C6), the HIR publisher's publication number (FormReads, DECISIONS D-986) and the prerequisite walks' number
    // (PrerequisiteVisitRows, R7-N5 E). It skips 0, the number an absent row or entry carries, restarting at FirstQuery after
    // uint.MaxValue, so a fresh query never reads an absent row as its own. A number repeats only after 2^32 - 1 steps: TypeMemo empties
    // its frames there, and a working-state family's rows of an earlier pass read absent by its pass stamp (no pass asks that many
    // queries, publications or walks).
    internal static uint NextQuery(uint query) => query == uint.MaxValue ? FirstQuery : query + 1;

    private sealed class TypeMemo<TKey, T>
        where TKey : notnull
    {
        // The frames by nesting depth, the innermost live one at depth - 1: its query's stamp and its depth's entries, which keep their
        // capacity past the queries that wrote them (each entry carries its writer's stamp).
        private (uint Query, Dictionary<TKey, (uint Query, T Answer)>? Entries)[] frames = new (uint Query, Dictionary<TKey, (uint Query, T Answer)>? Entries)[4];
        private int depth;
        private ulong pass;
        private uint query;

        // Begins a query of a Binding pass: its unique stamp, now the innermost live query, and its frame. A new pass, or the number's
        // wrap (NextQuery), empties every frame, which no live query may see.
        internal uint Begin(ulong pass)
        {
            this.query = pass == this.pass ? NextQuery(this.query) : FirstQuery;
            if (this.query == FirstQuery)
            {
                if (this.depth != 0)
                {
                    throw new InvalidOperationException($"A query-stamped memo was emptied under {this.depth} live queries (InternalInvariant).");
                }

                foreach (var frame in this.frames)
                {
                    frame.Entries?.Clear();
                }

                this.pass = pass;
            }

            if (this.depth == this.frames.Length)
            {
                Array.Resize(ref this.frames, this.depth * 2);
            }

            ref var top = ref this.frames[this.depth++];
            top.Query = this.query;
            top.Entries ??= new();
            return this.query;
        }

        // Ends `query`, the innermost live query.
        internal void End(uint query)
        {
            if (this.depth == 0 || this.frames[this.depth - 1].Query != query)
            {
                throw new InvalidOperationException($"A query-stamped memo's query {query} ended, which is not its innermost live query (InternalInvariant).");
            }

            this.depth--;
        }

        internal bool TryGet(TKey key, uint query, out T answer)
        {
            if (this.Frame(query).TryGetValue(key, out var entry) && entry.Query == query)
            {
                answer = entry.Answer;
                return true;
            }

            answer = default!;
            return false;
        }

        // The base read (contractParts', Binding.ContractTypes): the entry the live query `enclosing` (0 is none) recorded for `key` in its
        // frame, read first, else the one `query` recorded in its own, with the stamp of the frame that held it.
        internal bool TryGet(TKey key, uint query, uint enclosing, out T answer, out uint stamp)
        {
            var own = this.Frame(query);
            if (enclosing != 0 && enclosing != query && this.Frame(enclosing).TryGetValue(key, out var entry) && entry.Query == enclosing)
            {
                (answer, stamp) = (entry.Answer, enclosing);
                return true;
            }

            if (own.TryGetValue(key, out entry) && entry.Query == query)
            {
                (answer, stamp) = (entry.Answer, query);
                return true;
            }

            (answer, stamp) = (default!, 0);
            return false;
        }

        internal void Set(TKey key, uint query, T answer) => this.Frame(query)[key] = (query, answer);

        // The entries of live query `query`'s frame, found from the innermost.
        private Dictionary<TKey, (uint Query, T Answer)> Frame(uint query)
        {
            for (var i = this.depth - 1; i >= 0; i--)
            {
                if (this.frames[i].Query == query)
                {
                    return this.frames[i].Entries!;
                }
            }

            throw new InvalidOperationException($"A query-stamped memo was read or written under query {query}, which is not live (InternalInvariant).");
        }
    }
}
