// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics.CodeAnalysis;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Join formation (SPEC 14.9.2, 10.5.1, 10.5.4; DECISIONS BU-43, BU-87, BU-220, R7-M182, R7-M189): the one owner of what a join, one
// constraint `Join(J; S1..Sn)` at a result target, knows before it decides.
// - Responsibility: (1) a result target's context (ResultContext) with its one outcome (JoinOutcome), rented in the pass by its cursor
//   (RentResult) and reset (Clear), kept at the target (ResultContextRows); (2) J before the sources bind (Target, SPEC 14.9.2 step
//   1), written by its one writer SetTarget: the expectation the join begins with (BeginResult), a written array shape's Type (4.3.1,
//   InferArrayResult) and the one its Waiting join's position decides (DecideWaiting); step 2's is decided once, over the bound sources
//   (DecideResult), and is never Target; (3) what a Waiting join awaits (Awaiting,
//   DECISIONS BU-87): published with the outcome by its one writer Wait and republished, innermost first, by PublishAwaiting, which
//   each binder of its held parts calls right after it binds them (the call's completion after its take, taken or failed; a Case
//   construction's completion; BindWaitedSources after step 3) and no query calls; every reader reads it as AwaitsFor does
//   (AwaitingOf); (4) the tries whose failure return waits for an anonymous function's inferred result (FailureReturns, SPEC 17.3),
//   listed by Binding.Try and checked by it once the result is decided (CheckFailureReturns); (5) a context's sources and what their
//   syntax forms give it (SPEC 14.9.1): each source as it is bound (AddSource), and those of a subtree no join collects
//   (AddUncollectedSources).
// - Inputs: the expectation a join begins with; its sources as they are bound; their syntax forms (SourceFormOf, and the form walk of
//   Binding.ResultSurvey for uncollected ones); the held-part walk (AddHeldParts) and each held join's sources (SourcesAwait).
// - Outputs: the context every reader of a result target takes in its pass; Target, which readers test or bind the join's sources and
//   bodies at, and which step 4 checks each source against (DecideResult, BindWaitedSources); the Awaiting fact, which every reader of a
//   Waiting join reads (AwaitsFor); the outcome and its cause and conflict kind, which every enclosing join and call reads; and whether
//   the target acquires its sources by value (AcquiresByValue: one value by its sources' forms, SPEC 14.9.2 step 3, or a given owner
//   Target, step 1), which CheckTransfers' S4 reads in the pass.
// - Invariants: the decided J is the node's BoundType, never Target; a context is rented once per target in a pass and lives until the
//   next pass's reset (Pass), a Closure's being its latest binding's; a Waiting join's Awaiting is what its sources awaited when Wait
//   or PublishAwaiting last wrote it. The conflict kind (ConflictKind, R7-M182) is folded by Conflict (JoinFailure) and reset by Clear,
//   Wait and DecideWaiting. No Type of a source exists before the source is bound. An outcome is its decider's, reached over the join's
//   bound sources, and no join rests on one that is withdrawn since: so a Cause leads through verdicts made before it to a failed part or
//   a Conflict, never in a cycle (RestInput).
// - Prohibitions: no join decision here: the verdict writers (Conflict, RestOn, DecideRest, Withhold) are members whose callers
//   decide (DecideResult and PublishVerdict in Binding.ControlFlow.cs; AwaitsByParts, DecideWaiting and BindWaitedSources in
//   Binding.ResultPropagation.cs; JudgeOwn in Binding.ResultPropagation.Parts.cs); no republication from a query walk.
public sealed partial class Binding
{
    private readonly ResultContextRows resultContexts;

    private readonly List<ResultContext> resultPool = new();
    private int resultCursor;

    // What a join awaits its position for, as every reader reads it (AwaitsFor's result-target arm; DECISIONS BU-87, R7-M189): the fact
    // published while it is Waiting, else what its sources await (SourcesAwait); None without a context in this pass.
    internal Awaiting AwaitingOf(Koto join) => this.resultContexts.TryGetValue(join, out var context)
        ? context.Outcome == JoinOutcome.Waiting ? context.Awaiting : this.SourcesAwait(context)
        : Awaiting.None;

    // SPEC 3.6, 4.3.1 Places, 14.9.2 steps 2-3: what a source's syntax form gives its join: an untyped literal, an owner value of a literal
    // form, a whole. The one reading for a bound join (AddSource) and for the form walk of an unbound one (Binding.ResultSurvey).
    private static (bool Literal, bool Value, bool Whole) SourceFormOf(Koto core)
        => (IsUnfittedLiteral(core), IsAggregateArgument(core), LiteralPartCount(core) >= 0);

    // SPEC 14.9.2 steps 1 and 3: whether a result target acquires its sources by value (ResultContext.AcquiresByValue), read in its pass
    // whatever its outcome (CheckTransfers' S4); false without a context in this pass.
    private bool AcquiresByValue(Koto target) => this.resultContexts.TryGetValue(target, out var context) && context.AcquiresByValue;

    // SPEC 14.9.1: the one writer of a context's sources: a source a result target collects, with the Type it supplied, and, where the
    // join takes forms (TakesForms), what its form gives the join (SourceFormOf); for a selection, `do` or `loop`, what its context holds,
    // written as it collected (PLAN G368 (1)); one with no context in this pass is a recovery, bound without its meaning (DIAGNOSTICS
    // §4.3): its form gives nothing here, its sources having reached their joins before it bound (AddUncollectedSources). A literal is
    // still unbound here: it waits for step 2.
    private void AddSource(ResultContext context, Koto? node, BoundType? type)
    {
        context.Sources.Add(type);
        context.SourceNodes.Add(node);
        if (node is not null && context.TakesForms)
        {
            var core = PartCore(node);
            context.AddForms(DeliversResult(core) && this.resultContexts.TryGetValue(core, out var nested) ? nested.Forms : SourceFormOf(core));
        }
    }

    // SPEC 14.9.1, 14.9.2 steps 2-3: what the sources in a subtree no join collects give the joins they belong to: a Pending plan's arms,
    // which are not bound (BindMatch), and a recovery, bound without its meaning, whose selection has no context and whose literals take
    // their own Types (BindNodeCore). They are sources whether bound or not: the walk reads them before any of them binds (SurveyWithin),
    // for the subtree's own context and each enclosing target's that takes forms, up to its function (no transfer goes past it). They add
    // no Type and no node to Sources: an uncollected source takes no part in a decision.
    private void AddUncollectedSources(Koto node, BindingScope scope)
    {
        for (var target = node; target is not null; target = target.Parent)
        {
            if (this.resultContexts.TryGetValue(target, out var context) && context.TakesForms)
            {
                context.AddForms(this.SurveyWithin(node, target, scope).Forms);
            }

            if (target is FunctionKoto)
            {
                return;
            }
        }
    }

    // Rents a cleared context by the pass-local cursor, not by the map size: rebinding a target that is already mapped must not hand
    // the next target a context that is still in use.
    private ResultContext RentResult()
    {
        if (this.resultCursor == this.resultPool.Count)
        {
            this.resultPool.Add(new());
        }

        var context = this.resultPool[this.resultCursor++];
        context.Clear();
        return context;
    }

    // DECISIONS BU-87, R7-M189: publishes again what each Waiting join a part holds awaits (ResultContext.Wait), innermost first, through
    // the held-part walk (AddHeldParts) and a held join's waited sources. Each binder of held parts calls it right after it binds them
    // (CompleteAtSelectedParameters, the Case construction's take, BindWaitedSources after step 3); no query does.
    private void PublishAwaiting(Koto part)
    {
        var start = this.AddHeldParts(part);
        var end = this.heldParts.Count;
        for (var i = start; i < end; i++)
        {
            if (this.WaitingResult(this.heldParts[i]) is not { } context)
            {
                continue;
            }

            for (var s = 0; s < context.Sources.Count; s++)
            {
                if (context.Sources[s] is null && context.SourceNodes[s] is { } source)
                {
                    this.PublishAwaiting(source);
                }
            }

            context.Wait(this.SourcesAwait(context));
        }

        this.CloseHeldParts(start);
    }

    // A join's outcome (SPEC 14.9.2, 23.1.2; DECISIONS BU-43): undecided while it collects its sources and forms its Type; waiting for
    // its position's Type (an outer join's, its call's); failed by a conflict it found (Conflict, its own record) or resting on a failed
    // part or on the join it waited for (Dependent, no record, typed where a source supplied a candidate: DecideResult); or
    // decided (bound, or pending on a source that waits for its call).
    internal enum JoinOutcome : byte
    {
        Undecided,
        Waiting,
        Conflict,
        Dependent,
        Decided,
    }

    /// <summary>The `resultContexts` family's one accessor (DECISIONS BU-220): a working-state family, the context a result target's
    /// binding rents for it (BeginResult) and every reader takes inside the same pass, kept in the target's module's NodeColumns at its
    /// SyntaxId (null for none); the library's rows are released at its freeze (NodeColumns.Freeze), so a library node reads none after
    /// the library pass, as each later pass's reset left it; a Closure's is its latest binding's (Remove). Its members keep the names its
    /// readers use.</summary>
    private readonly struct ResultContextRows(Binding binding)
    {
        internal ResultContext this[Koto target]
        {
            get => this.TryGetValue(target, out var context) ? context : throw new KeyNotFoundException($"`{target}` has no result context in this pass.");
            set => HirTables.Of(target).Families.ResultContexts.Ref(target.SyntaxId, binding) = value;
        }

        internal bool ContainsKey(Koto target) => this.TryGetValue(target, out _);

        // A Closure's rebinding drops its previous binding's context (BindClosure), so a reader takes the latest binding's or none.
        internal void Remove(Koto target)
        {
            if (this.ContainsKey(target))
            {
                HirTables.Of(target).Families.ResultContexts.Ref(target.SyntaxId, binding) = null;
            }
        }

        internal bool TryGetValue(Koto target, [NotNullWhen(true)] out ResultContext? context)
            => (context = target.SyntaxOwner is { } table ? HirTables.In(table).Families.ResultContexts.Get(target.SyntaxId, binding) : null) is not null;
    }

    internal sealed class ResultContext
    {
        internal Koto? ArrayShape { get; set; }

        internal BoundType? ArrayElement { get; set; }

        internal BoundType? ArrayDefault { get; set; }

        internal Koto? ArrayFailure { get; set; }

        // J known before the sources bind (SPEC 14.9.2 step 1); the decided J is the node's BoundType.
        internal BoundType? Target { get; private set; }

        // Whether no declaration, construct rule or caller's expected Type fixed the result, so Binding infers it.
        internal bool Inferred { get; set; }

        // Written with SourceNodes by AddSource alone; a source's Type there is replaced as its join decides (BindWaitedSources, DecideWaiting).
        internal List<BoundType?> Sources { get; } = new();

        // Each source's node beside its Type: the body or transfer operand that supplies it, or null for a structural Unit.
        internal List<Koto?> SourceNodes { get; } = new();

        internal bool Pending { get; set; }

        // Whether the target collects its sources as they are bound, so that a literal source waits for its Type (SPEC 14.9.2 step 3).
        internal bool Collecting { get; set; }

        // The join's one outcome (DECISIONS BU-43), written once where it becomes true and read by every enclosing join and call, and
        // what a Dependent one rests on: its failed part, or the join it waited for.
        internal JoinOutcome Outcome { get; set; }

        // The kind of the join's own conflict (SPEC 14.9.2 step 2, 15.6.1; R7-P7b-2 STOP 8 §2.1): its comparisons' failures by one rank
        // (JoinFailure), written with a Conflict outcome (Conflict) and None wherever the outcome leaves it (Clear, Wait, DecideWaiting).
        internal ComparisonFailureKind ConflictKind { get; set; }

        internal Koto? Cause { get; set; }

        // What a Waiting join awaits its position for (SPEC 14.9.2 step 3; DECISIONS BU-87): published with the outcome (Wait) from its
        // sources as they are then, and again by each binder of its held parts (PublishAwaiting); every reader of a Waiting join's
        // waiting reads it (AwaitingOf).
        internal Awaiting Awaiting { get; private set; }

        // SPEC 17.3 Inference: the tries whose failure return goes to this anonymous function while its result is inferred. Such a return
        // supplies no candidate, so it is no source; it is checked against the decided result (Binding.Try's CheckFailureReturns). Null
        // for none.
        internal List<TryKoto>? FailureReturns { get; set; }

        // Whether a source is an untyped literal, at any depth of nested control flow (AddForms, which writes the next two as well).
        internal bool HasLiteral { get; set; }

        // Whether a source is an owner value of a literal form (SPEC 3.6, 14.9.2; PLAN G924 rule B): a Tuple, array, fill, mixed range or
        // Dictionary literal, at any depth of nested control flow; an untyped literal is HasLiteral's.
        internal bool HasValue { get; set; }

        // SPEC 14.9.2 step 3, 3.4.1: whether the target is one value, a literal or an owner value of a literal form among its sources at any
        // depth (HasLiteral or HasValue), so that each source is acquired by value (Materialization's join row; AcquiresByValue).
        internal bool OneValue => IsOneValue(this.HasLiteral, this.HasValue);

        // SPEC 14.9.2 steps 1 and 3, 10.2, 3.5: whether the target acquires each source by value: it is one value (OneValue, known where
        // step 1 gave no Target), or step 1 gave it an owner Target (OwnerResult; a one-value selection at a given ref/U is bound at
        // U by Materialization), so a bare Non-Copy Place source moves whatever the join's verdict (CheckTransfers' S4).
        internal bool AcquiresByValue => this.OneValue || (!this.Inferred && this.Target is { } given && OwnerResult(given));

        // Whether the join holds a whole (SPEC 4.3.1 Places, 14.9.2 step 2): a Tuple, array, fill or Dictionary literal source, directly
        // or through a nested selection, `do` or `loop` (a mixed range is none). DecideResult forms such a join at its root (AwaitsByParts).
        internal bool Whole { get; set; }

        // Whether the join holds a typed part (G368 (1)): a collected source supplied a candidate (ResultCandidates, its one writer), a
        // nested join's own among them.
        internal bool HasTyped { get; set; }

        // Whether the join takes what its sources' forms give it: Binding infers its result, and no written array shape gave it its Type
        // (SPEC 4.3.1; until R7-I2 e2).
        internal bool TakesForms => this.Inferred && this.ArrayShape is null;

        // What its sources' forms gave the join, which an enclosing join takes from it as its source (AddSource).
        internal (bool Literal, bool Value, bool Whole) Forms => (this.HasLiteral, this.HasValue, this.Whole);

        // The one rule of one value (OneValue), for a bound join and for an unbound one's walk (ResultSurvey.OneValue).
        internal static bool IsOneValue(bool literal, bool value) => literal || value;

        // The one writer of HasLiteral, HasValue and Whole (Clear aside): what a source gives a join that takes forms, a bound one's
        // (AddSource) and those of a subtree no join collects (AddUncollectedSources).
        internal void AddForms((bool Literal, bool Value, bool Whole) forms)
        {
            this.HasLiteral |= forms.Literal;
            this.HasValue |= forms.Value;
            this.Whole |= forms.Whole;
        }

        internal void Clear()
        {
            this.HasLiteral = this.HasValue = this.Whole = this.HasTyped = false;
            this.SetTarget(null);
            this.Inferred = true;
            this.Pending = this.Collecting = false;
            this.Outcome = JoinOutcome.Undecided;
            this.ConflictKind = ComparisonFailureKind.None;
            this.Awaiting = Awaiting.None;
            this.Cause = null;
            this.Sources.Clear();
            this.SourceNodes.Clear();
            this.FailureReturns?.Clear();
            this.ArrayShape = null;
            this.ArrayElement = this.ArrayDefault = null;
            this.ArrayFailure = null;
        }

        // The one writer of Target (DECISIONS R7-M189): the expectation the join begins with, a written array shape's Type and the one its
        // Waiting join's position decides.
        internal void SetTarget(BoundType? target) => this.Target = target;

        // The one writer of Waiting (DECISIONS BU-87): the join waits for its position or its call, awaiting what its sources await
        // (SourcesAwait), each held join's own fact already published.
        internal void Wait(Awaiting awaiting)
        {
            this.Outcome = JoinOutcome.Waiting;
            this.ConflictKind = ComparisonFailureKind.None;
            this.Awaiting = awaiting;
        }

        // The join publishes no Type and no rest (SPEC 14.8.4, 23.1.2: a match that is not exhaustive, PublishVerdict): undecided for its readers.
        internal void Withhold() => this.Outcome = JoinOutcome.Undecided;

        // Records the join's own conflict, whose record it writes, with its kind (SPEC 14.9.2 step 2, JoinFailure); it prevails over a
        // dependence (RestOn).
        internal void Conflict(ComparisonFailureKind kind)
        {
            this.Outcome = JoinOutcome.Conflict;
            this.ConflictKind = JoinFailure(this.ConflictKind, kind);
        }

        // Records the first failure the join did not find and will rest on (SPEC 23.1.2), unless it found a conflict. U1.6h: a failed source
        // takes no part in its join's kind, so recording it decides nothing; the join rests on it at its verdict (DecideRest).
        internal void RestOn(Koto cause)
        {
            if (this.Outcome != JoinOutcome.Conflict)
            {
                this.Cause ??= cause;
            }
        }

        // U1.6h: the verdict, the one writer of Dependent: when the join decides, it rests on its recorded cause unless it found a conflict.
        internal void DecideRest()
        {
            if (this.Outcome != JoinOutcome.Conflict && this.Cause is not null)
            {
                this.Outcome = JoinOutcome.Dependent;
            }
        }
    }
}
