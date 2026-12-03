// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Compiler;

// Responsibility: the per-query answer table of Binding's walks over a Type's parts (DECISIONS BU-19), and the query number's one step
// (NextQuery), which StructuralCompletion's query memo, the HIR publisher's publication number (DECISIONS D-986) and the prerequisite
// walks' number (R7-N5 E) advance by too.
// An interned Type is a DAG, so a walk reaches
// a shared part along many paths; each walk that uses a table answers a function of the part and of its query's fixed inputs, so it
// decides each distinct part once per query and stays linear in the distinct parts. A walk whose visit of a part also depends on a Type
// beside it keys its entry by the pair (part, beside), so it decides each distinct pair once per query and stays linear in the distinct
// pairs; a walk of the part alone keys it by the part. A key compares by its own equality, which for a Type is identity: a Type is
// interned, and a Closure Type holds its whole context (BU-19, BU-60, BU-71). A walk whose visit depends on a further input stores, as
// the value, the input the key was last met with (WellFormedPremises' substituted part, DECISIONS R4-M164 U1e): a meet is a hit only
// when the caller's comparison with it holds, and otherwise revisits the key and overwrites it.
// Inputs: the key (a part, or a part and the Type beside it) and the stamp of a live query of the table: the caller's own, or the
// enclosing query it runs in (TryGet's second stamp).
// Outputs: the answer, or the input, that query recorded for the key, if any.
// Invariants: Begin gives every query a stamp no other query of the table has, so an entry of another query, pass or edit is stale and
// never read; every query ends (End), in LIFO order per table, so a table's live stamps are a stack (Begin pushes, End pops); a query
// begun during another (a nested entry call) only evicts the outer query's entries, which it then recomputes; the table drops its Types
// when a new pass begins a query and keeps its capacity, so a warm pass allocates nothing.
// Must not carry an answer past its query, or serve two walks with different inputs under one stamp; an entry an enclosing query recorded
// (TryGet's second stamp) is one whose answer is the same in every query the enclosing one spans. A read or write under a stamp that is
// not live, an End of a query that is not the innermost live one, or an emptying Begin under a live query is a broken contract
// (InternalInvariant), without recovery.
public sealed partial class Binding
{
    // A query-stamped memo's first query number: 0 is no query, the number an absent row or entry carries.
    internal const uint FirstQuery = 1;

    private readonly TypeMemo<BoundType, BoundType?> substitutedParts = new(); // SubstituteType's images.

    private readonly TypeMemo<BoundType, BoundType?> closedParts = new(); // CloseNestedTypes' images.

    // The images of the leaf rewrites, WithoutRawOrigins, WithUnstatedOrigins, WithoutUnstated, SubstituteStoredOrigins, PublishedResult and
    // ResolveLocalResultOrigins (DECISIONS BU-58, BU-63; PLAN G492-a (ii)), RegionValuesAt, and LocalBorrowType's opening of a `let`
    // local, whose answer mints a part's regions the first time the query meets it (a function of the part within its query): none calls
    // a user of this table while it walks, so a query never begins inside another and evicts nothing live.
    private readonly TypeMemo<BoundType, BoundType?> rewrittenParts = new();

    // Viewed's images of a declared Type's parts as its function's body sees them (PLAN G935 c3-2), each keyed by its depth too: the depth
    // bound's cut makes an answer a function of the depth where a premise chain is deeper than StorageBound.
    private readonly TypeMemo<(BoundType Declared, int Depth), BoundType?> viewedParts = new();

    // The states in which a walk met a part, one bit per state (DECISIONS BU-63): the existence walks OperandContexts,
    // ContainsAssociatedProjection, TypeAccessCovers, ProveTypeLengths, HasLocalRegion, HasRegionBounds, CarrierOf, TypeHole,
    // InferenceTypeInScope, HasRuntimeTypeDependency and MentionsSlots, and the walks whose revisit only repeats what they add, CollectRequirementEdges, AddStoredPremises,
    // ClosureType's Collect, AbstractParts (a leaf recorded too), LocalBorrowType's MarkMerged (one query per opening, begun at its first
    // part met again), and AccumulateRequirements (a bit per polarity and StoragePosition), ClosureArgumentVariance's Occurrences and the
    // call positions' AddNames (a bit per polarity).
    private readonly TypeMemo<BoundType, byte> visitedParts = new();

    // The parts AddTypeClauseObligations met in one call (DECISIONS BU-19), a walk whose revisit only repeats what it adds. Its own
    // table: each clause's proof builds premise environments, whose walks are queries of visitedParts, and nothing the walk calls begins
    // a query of this one.
    private readonly TypeMemo<BoundType, byte> clauseParts = new();

    // The constructed parts OperandContexts found clear, whose query spans a capability request (R7-C6 a; Binding.ConstraintOperands'
    // ClearQuery): the one table whose query is not one walk's, its fixed inputs the declaration contexts' states during the request.
    private readonly TypeMemo<BoundType, byte> clearParts = new();

    // RetainsBorrow's false answers (PLAN G140 U3), a walk whose visit also reads the declarations on its path, but only where it cuts at
    // one already there: the value is the deepest path entry the false walk read (its path index and entry step; Entry 0 marks none), and
    // a meet is a hit while that entry is still on the path. Its own table: StoredType's substitution begins other tables' queries, never
    // this one.
    private readonly TypeMemo<BoundType, (int Index, uint Entry)> borrowParts = new();

    // The query number after a query's: the one step every query-stamped memo advances by (TypeMemo.Begin, StructuralCompletion.Clear;
    // R7-N5 B6b, the Front's C6), the HIR publisher's publication number (FormReads, DECISIONS D-986) and the prerequisite walks' number
    // (PrerequisiteVisitRows, R7-N5 E). It skips 0, the number an absent row or entry carries, restarting at FirstQuery after
    // uint.MaxValue, so a fresh query never reads an absent row as its own. A number repeats only after 2^32 - 1 steps: TypeMemo empties
    // its table there, and a working-state family's rows of an earlier pass read absent by its pass stamp (no pass asks that many
    // queries, publications or walks).
    internal static uint NextQuery(uint query) => query == uint.MaxValue ? FirstQuery : query + 1;

    private sealed class TypeMemo<TKey, T>
        where TKey : notnull
    {
        private readonly Dictionary<TKey, (uint Query, T Answer)> answers = new();
        private uint[] live = new uint[4]; // The live queries' stamps, the innermost last (Begin pushes, End pops).
        private int depth;
        private ulong pass;
        private uint query;

        // Begins a query of a Binding pass: its unique stamp, now the innermost live query. A new pass, or the number's wrap (NextQuery),
        // empties the table, which no live query may see.
        internal uint Begin(ulong pass)
        {
            this.query = pass == this.pass ? NextQuery(this.query) : FirstQuery;
            if (this.query == FirstQuery)
            {
                if (this.depth != 0)
                {
                    throw new InvalidOperationException($"A query-stamped memo was emptied under {this.depth} live queries (InternalInvariant).");
                }

                this.answers.Clear();
                this.pass = pass;
            }

            if (this.depth == this.live.Length)
            {
                Array.Resize(ref this.live, this.depth * 2);
            }

            this.live[this.depth++] = this.query;
            return this.query;
        }

        // Ends `query`, the innermost live query.
        internal void End(uint query)
        {
            if (this.depth == 0 || this.live[this.depth - 1] != query)
            {
                throw new InvalidOperationException($"A query-stamped memo's query {query} ended, which is not its innermost live query (InternalInvariant).");
            }

            this.depth--;
        }

        internal bool TryGet(TKey key, uint query, out T answer) => this.TryGet(key, query, query, out answer, out _);

        // The entry either query recorded for `key`, with the stamp it carries: a call's own, or the enclosing query it runs in
        // (Binding.ContractTypes' evidence query, DECISIONS BU-64), whose entries every query it spans reads; 0 is no enclosing query.
        internal bool TryGet(TKey key, uint query, uint enclosing, out T answer, out uint stamp)
        {
            this.RequireLive(query);
            if (enclosing != query && enclosing != 0)
            {
                this.RequireLive(enclosing);
            }

            if (this.answers.TryGetValue(key, out var entry) && (entry.Query == query || entry.Query == enclosing))
            {
                answer = entry.Answer;
                stamp = entry.Query;
                return true;
            }

            answer = default!;
            stamp = 0;
            return false;
        }

        internal void Set(TKey key, uint query, T answer)
        {
            this.RequireLive(query);
            this.answers[key] = (query, answer);
        }

        private void RequireLive(uint query)
        {
            for (var i = this.depth - 1; i >= 0; i--)
            {
                if (this.live[i] == query)
                {
                    return;
                }
            }

            throw new InvalidOperationException($"A query-stamped memo was read or written under query {query}, which is not live (InternalInvariant).");
        }
    }
}
