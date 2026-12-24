// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// Owns a node's direct failure (Fail), consultation and declaration-part prerequisites, their derived failures and published diagnostic keys,
// and RestingCauses, the one cause query of a node a later phase derives a value or a check from (DECISIONS Z16); RestsOnSyntaxRecord is
// the one query of the parser's record that a node's own check of a requirement rests on (docs/dev/DIAGNOSTICS.md §4.3).
// Checks record the parts they read; publication follows those records without binding or proving them again.
// A node's rests (R7-E5 rest-0, DECISIONS R7-M152): the failed inputs a problem-less failed node rests on, each a Cause fact of its rest
// row (RestRows, a Work pass family, DECISIONS BU-220) that holds the input's Koto and its role, the rule that wrote it (RestRole: a read,
// an identity site, a part). Rest is the row's one writer and ClearRests its one removal; a rest is read on valid programs too, so the
// row numbers no node (a site is numbered only where a record is written). Each write keeps its writer's own rule (F's E5-11), the rule
// dev's range and part columns kept: a write replaces the node's rests of its role and keeps the others, and a writer that keeps the
// first part writes only to a row without one. Its readers read a rest's input state through IsUnresolvedRest and its order only by
// role (PushPrerequisites); until R7-E5 c2-con and the last c2-arm<k>, the part readers read one part, FirstRest. The row holds the running
// pass's rows by the pass stamp, and a walk's visit marks (PrerequisiteVisitRows) its walk's number too; the other storage is reused
// between passes and cleared by ResetPrerequisites with the other Binding facts.
// A consultation frame is the site of what a check reads and forms (PLAN G651 U1), in one of three forms: the walk's (BindNode,
// BindType, BindContractReference: BeginConsultation, EndConsultation); a judgment frame (BeginJudgment(use) before a validation check's proof,
// RequireConstraintInFrame or RequireCallVerdicts' EndConsultation after it), which records the use it judges; a site frame
// (BeginSite(element) around a pass element whose reads explain no outcome, ResumeConsultation after it: it keeps no reads and sets only
// the running site, runningSite (R7-E5 c4-site, D-QS); where none runs, OpenQuerySite's at a judgment's proof query or at a pass element
// that forms Types outside a proof, PLAN G651 a1, a2). A node's read rests have three writers: EndConsultation (a frame's reads),
// ConsultedFor (a check's one read inside a frame) and RecordRead (a check's one read: inside its node's unheld frame, a read of that
// frame too). The range rule (SPEC 23.1.2) holds for a frame's reads:
// a check's reads explain only a failure first written by that check, so a failure first written inside a frame, its own proof's write
// at the use included, takes the frame's reads, never a later check's one read in it (the proof's named cause, which the outcome's check
// reads: ConsultedFor); a failure the node held when the check began (an earlier check's record: a declaration's validation before the
// walk binds it, a call's obligation before its Types' frame) keeps its own inputs and gains no read, since its failure did not read
// them. Held is a snapshot taken when the check begins (BeginConsultation; ConsultedFor, which its check calls before it writes): no
// check clears its frame's node inside the frame (ClearFailure resets a node before it is bound, or re-fails one outside any frame).
// RecordRead writes its read whatever the node holds; a caller whose node an earlier check may have failed guards it (ReadForFailure).
// The continuation rule (SPEC 23.1.2, R7-N6): a construct binds each part whatever an earlier part's verdict; its own checks that read
// no failed part record beside the parts' records; a check reading a failed part, and the construct's value, rest on the first failed
// part (HasFailureCauses; the rest forms CompleteDependent, RestOnPart, RestOnSpecification, JoinOrSettle). A rest's problem names its
// part (a Cause fact), and a problem is judged by its own inputs (InputPart). Prohibited: a construct returning before its last part
// binds. IsDerived is the derived test's one place: it reads what the problem's requirement row names in the requirement table's Inputs
// column (PLAN G1141): a Stated row's inputs its check named as Cause facts (InputsOf), a Node row's node's recorded inputs, a Declared
// row's none.
// This concern preserves the existing cause order and performs no diagnostic rendering.
// A node of a module the running pass does not bind keeps its columns, the state its own pass left: the recorder writes such a node's
// state and failure in the pass's entry for it (PassPart.ForeignFailures), and every read of a node's state or failure here and in the
// publication goes through RecordedState and RecordedFailure (PLAN G949 S1-1, s11-design 3.3).
public sealed partial class Binding
{
    // SPEC 23.1.2: the operands a node consulted that did not resolve are its explicit prerequisites. They are recorded
    // when consulted (BindNode, failures of other nodes, symbol uses), never searched in the tree afterwards. The storage is
    // reused across passes, so neither resolving nodes nor a warm rebind of invalid code allocates.
    private readonly List<Koto> consulted = [];
    private readonly List<RestCause> restStore = [];
    private readonly RestRows rests;
    private readonly List<DiagnosticKey> prerequisiteKeys = [];
    private readonly PrerequisiteVisitRows prerequisiteVisits;
    private readonly Stack<Koto> prerequisitePending = new();
    private readonly Stack<Koto> derivationInputs = new();

    // The running walk's number (PrerequisiteVisitRows): a row carrying it is a node this walk visited, any other row one it did not.
    private uint prerequisiteWalk = FirstQuery;
    private int consultationStart = -1;

    // R7-E5 c4-site (D-QS): the running judgment's site, where a refusal past a limit is recorded (RunSite, RefuseProof's Reach) and whose
    // own checks are none of its readers (ChecksOwnSite): set by every opener (BeginConsultation's node, BeginJudgment's use, BeginSite's
    // site) and restored at its frame's end; none (default) while suspended.
    private QuerySite runningSite;

    // Whether the open frame's node held a failure when the frame began (BeginConsultation): the range rule's snapshot.
    private bool consultationHeld;

    // The use the open frame judges (BeginJudgment: a judgment frame, the proof's own frame), null in a walk or a site frame: the
    // constraint family's recorder names only its reads (ConstraintInputs).
    private Koto? consultationJudged;

    // The pass's change signal (ValidateConstraintEnvironments): advanced by every write of what an environment's judgment reads, in the
    // step that writes it: each Fail call, whether or not the node held a failure already (a conformance's, an identity's or an Access
    // path's Invalid is written with one); each premise failed (FailPremise, FailFacts); and an inference consumer made Invalid under
    // its source's use (InvalidateAssociatedEvidence). PublishSourceStates' state, written with no Fail at each ValidateConformances,
    // only withdraws a premise (AvailableContractPremise); the failure an Error reads (InvalidDeclarationContext) is written through Fail
    // by ValidateClosedTypeConstraints, which the rounds' condition runs before the walk (InvalidateProjectionCertificates).
    private int invalidations;

    // R7-C3 (F's C2 ruling 317 (1)): the census of the Failed state (ConstraintEnvironment's contract): every premise newly failed
    // (FailPremise) and every unproven input named (FailInput), zeroed with the pass's environments (ResetPass). While it is 0 no
    // environment a judgment reads holds either, so the per-proof readers answer "nothing failed" at once.
    private int premiseFailures;

    // The running pass's part (PassPart.DerivedIssues), which its Check writes (EnterPass).
    private List<BindingIssue> derivedIssues;

    // R7-E5 rest-0 (F's E5-10 Q2): the rule a rest was written by, a fact of the rest: the walk pushes a node's rests by it in dev's order
    // (PushPrerequisites), so they pop as the range, the identity site and the part did.
    private enum RestRole : byte
    {
        /// <summary>A check's or a frame's read: CompleteDependent, RecordRead and EndConsultation.</summary>
        Read,

        /// <summary>A declaration resting on its premise error's site, the first record's (RecordErrorGroups).</summary>
        Identity,

        /// <summary>A declaration-level check's part: AddPrerequisite, RestOnPart, AddPendingPrerequisite and the checks that name one.</summary>
        Part,
    }

    /// <summary>Gets final problems that are explained by failed prerequisites, each by its own requirement; they are reported as derived
    /// problems.</summary>
    internal IReadOnlyList<BindingIssue> DerivedIssues { get; }

    // A recovery node, an ErrorKoto or synthesized syntax kept in place of a rejected form, stands for its syntax error.
    internal static bool IsRecovery(Koto node, out DiagnosticKey cause)
    {
        if (node is ErrorKoto error)
        {
            cause = error.Cause ?? DiagnosticKey.Unresolved;
            return true;
        }

        if (node.CodeContext.RecoveryCause(node) is { } recorded)
        {
            cause = recorded;
            return true;
        }

        cause = default;
        return false;
    }

    // SPEC 23.1.2 (DIAGNOSTICS 4.3): the parser's record that a node's own check of `requirement` rests on. A recovery's syntax Error
    // (IsRecovery) rests every check of the guessed node. A verdict on complete syntax rests only the requirement that reads it: a
    // virtual or override function's admission (SPEC 6.4.1, FunctionKoto.VirtualAdmission), which slot eligibility reads. The one
    // query of that rule: ValidateVirtualDeclarations fails the slot by it, IsDerived derives the failure and PrerequisiteKeys names
    // the record.
    internal static bool RestsOnSyntaxRecord(Koto node, BindingFailure requirement, out DiagnosticKey record)
    {
        if (IsRecovery(node, out record))
        {
            return true;
        }

        if (requirement == BindingFailure.VirtualDeclaration && node is FunctionKoto { VirtualAdmission: { } admission })
        {
            record = admission;
            return true;
        }

        return false;
    }

    /// <summary>Gets the Binding causes of a node that a later phase checks: none when Binding resolved it or recorded no cause.</summary>
    /// <param name="node">The node.</param>
    /// <returns>The check keys, or <see langword="null"/>.</returns>
    internal DiagnosticKey[]? FailureCauses(Koto node) => this.HasFailureCauses(node) ? this.CauseKeys(node) : null;

    /// <summary>Gets the causes a check resting on a node rests on (docs/dev/DIAGNOSTICS.md §4.3), the one cause query of the nodes the
    /// HIR publisher's contract names (<see cref="FailureFact"/>; DECISIONS Z16), by the one rule RestingSource states.</summary>
    /// <param name="node">The node, such as one of GuessedCompletionNodes or a failure fact.</param>
    /// <returns>The causes, or null at a node nothing rejected and Binding recorded no cause for.</returns>
    internal DiagnosticKey[]? RestingCauses(Koto node)
        => !this.RestingSource(node, out var failed, out var own) ? null : failed is not null ? this.CauseKeys(failed) : [own];

    /// <summary>Gets whether a check resting on a node rests on causes (<see cref="RestingCauses"/> is not null), without forming them:
    /// the HIR publisher's contract check, which a warm publish runs without allocating.</summary>
    /// <param name="node">The node.</param>
    /// <returns>Whether it rests on causes.</returns>
    internal bool HasRestingCauses(Koto node) => this.RestingSource(node, out _, out _);

    /// <summary>Gets whether Binding recorded a cause for a node it did not resolve: the node is a recovery, failed, rests on an
    /// unresolved prerequisite (a dependent, SPEC 23.1.2), its identity site included (a declaration resting on its premise error's site).</summary>
    /// <param name="node">The node.</param>
    /// <returns>Whether a check that reads the node rests on a Binding cause.</returns>
    internal bool HasFailureCauses(Koto node)
        => this.RecordedState(node) != BindingState.Resolved &&
            (IsRecovery(node, out _) || this.RecordedFailure(node) != BindingFailure.None || this.HasUnresolvedPrerequisite(node));

    // SPEC 23.1.2 (PLAN G1073): the declaration part that gives a slot its Type, where Binding records that Type's failure: a
    // parameter's written Type, an accessor parameter's annotation or Property Type; a definition's result: an accessor's executing
    // function's written result, else its Property's Type or the Property, a function's or Closure's written result Type, else the
    // function; a Property's (a static's or Field's), a local's or a Pattern's declaration; a capture's, its written entry (R7-M150);
    // null for any other binding. A use or a written capture entry of a binding without a Type rests on it (ConsultTypeSource: not for a
    // variable, a Property included).
    private static Koto? TypeSource(BindingSymbol symbol)
    {
        if (symbol is { Kind: BindingSymbolKind.Parameter, Declaration: FunctionKoto function, Slot: var slot } && (uint)slot < (uint)function.Parameters.Count)
        {
            return function.Parameters[slot].Type;
        }

        if (symbol is { Kind: BindingSymbolKind.Parameter, Declaration: PropertyAccessorKoto accessorSyntax })
        {
            var accessor = Accessor(accessorSyntax);
            var annotation = ReferenceEquals(symbol, accessor.SelfSymbol) ? accessorSyntax.ReceiverType : accessorSyntax.ValueType;
            return annotation ?? accessor.Property.Declaration.TypeKoto ?? accessor.Property.Declaration;
        }

        if (symbol is { Kind: BindingSymbolKind.Function, Declaration: FunctionKoto definition })
        {
            return HirTables.Accessor(definition)?.Declaration is PropertyAccessorKoto executed
                ? executed.ReturnType ?? Accessor(executed).Property.Declaration.TypeKoto ?? Accessor(executed).Property.Declaration
                : definition.ReturnType ?? definition;
        }

        if (symbol is { Kind: BindingSymbolKind.Capture, Declaration: FunctionKoto literal })
        {
            return CaptureEntryOf(literal, symbol.Name); // None for an omitted list's capture.
        }

        return symbol.Kind is BindingSymbolKind.Local or BindingSymbolKind.PatternCandidate or BindingSymbolKind.Property ? symbol.Declaration : null;
    }

    // A record of a reached implementation limit: its code's category is Resource (SPEC 23.1.1).
    private static bool IsResource(DiagnosticCode code) => DiagnosticEntries.TryGet(code, out var entry) && entry.Category == DiagnosticCategory.Resource;

    // SPEC 23.1.2: the first part of a call or literal (as FirstFailedPart's) at which the parser recovered: how many parts were written is
    // then not known, so a check that reads their count rests on that part.
    private static Koto? GuessedPart(Koto whole)
    {
        var call = whole as InvocationKoto;
        var count = call is null ? LiteralPartCount(whole) : PartCount(call);
        for (var i = 0; i < count; i++)
        {
            if ((call is null ? LiteralPart(whole, i, out _) : PartAt(call, i).Node) is { } part && IsRecovery(part, out _))
            {
                return part;
            }
        }

        return null;
    }

    // SPEC 14.7, 14.8, 23.1.2: the node that the parser supplied for an absent part of an `if` or `match` of which nothing that decides its
    // Type is written: its first condition or its subject, else its first body where it has no written one. The whole form is then the
    // parser's guess, so a check that reads its Type rests on that node. Null where the head and some body are written, whatever failed in
    // them or behind them (a node that the parser only recovered at is written), and for any other node.
    private static Koto? GuessedInput(Koto form)
    {
        var (choice, match) = (form as IfKoto, form as MatchKoto);
        if (Supplied(choice?.Branches[0].Condition ?? match?.Expression) is { } absent)
        {
            return absent;
        }

        Koto? first = null;
        for (var i = (choice?.Branches.Count ?? match?.Arms.Count ?? 0) - 1; i >= 0; i--)
        {
            first = Supplied(choice?.Branches[i].Body ?? match!.Arms[i].Body);
            if (first is null)
            {
                return null;
            }
        }

        return choice?.ElseBody is { } last && Supplied(last) is null ? null : first;

        // An Error node, for an absent expression, or the recorded empty block, for an absent block (ParseRequiredBlock).
        static Koto? Supplied(Koto? part)
        {
            var node = part is CodeBlockKoto { IsExpressionBody: true } body ? body.Items[0] : part;
            return node is ErrorKoto || (node is CodeBlockKoto && IsRecovery(node, out _)) ? node : null;
        }
    }

    // SPEC 10.1, 23.1.2: what the one argument that a candidate did not take was guessed over (GuessedInput), null for a written one, for
    // several, of which a written one may misfit by itself, and where no argument's Type decided: the argument list does not fit the
    // candidate, or its receiver was refused before any argument was read.
    private static Koto? GuessedArgument(in CallEvaluation evaluation, int candidate)
    {
        ref readonly var row = ref evaluation.Evaluated[candidate];
        var operations = evaluation.OperationsOf(candidate);
        var mapping = evaluation.MappingOf(candidate);
        if (!row.ArgumentMap.Valid || (row.Symbol!.ReceiverIndex is >= 0 and var slot && !operations[^1].Made && !mapping.Contains(slot)))
        {
            return null;
        }

        Koto? refused = null;
        for (var i = 0; i < mapping.Length; i++)
        {
            if (!operations[i].Made)
            {
                if (refused is not null)
                {
                    return null;
                }

                refused = PartAt(evaluation.Call, i).Node;
            }
        }

        return refused is null ? null : GuessedInput(PartCore(refused));
    }

    // A walk's keys as published (PrerequisiteKeys, DerivedKeys): the unresolved mark when it named none. The walk reuses its storage,
    // which this clears; only the published array is allocated.
    private static DiagnosticKey[] Published(List<DiagnosticKey> keys)
    {
        DiagnosticKey[] result = keys.Count == 0 ? [DiagnosticKey.Unresolved] : [.. keys];
        keys.Clear();
        return result;
    }

    // PLAN G1073, the failed-slot fact: a slot is stated when it has its Type or Binding recorded a cause at its TypeSource (its record
    // reported or resting on a reported one), so a published slot of no Type is the failed slot. The HIR publisher's slot rows read it
    // (HasFacts, SlotsStated); a node with a slot neither typed nor failed is Broken. One direction only: a Closure whose written result
    // failed keeps an inferred Type until PLAN D-848.
    private bool Stated(BindingSymbol slot) => slot.Type is not null || (TypeSource(slot) is { } source && this.HasFailureCauses(source));

    // The one rule of what a check resting on a node rests on (RestingCauses; docs/dev/DIAGNOSTICS.md §4.3): a supplied body's syntax
    // Error, else the node's own Binding causes (failed: the node, whose CauseKeys they are), else the unresolved mark for an expression
    // the guess rule counts as unresolved. A node rejected without such a cause (Binding.Rejected) rests on its own record: a failure
    // Binding recorded at it, a recovery's syntax Error, a malformed char literal's lexical Error (CharLiteralKoto.Cause), an admitted
    // misfit's value on its write's fit failure (failed: the write, MisfitWrite). A Place Binding resolved whose acquisition failed, its
    // Move resting on an Error Copy proof (HirAcquire.Failed, DECISIONS BU-103), rests on the unresolved mark: Binding records that
    // proof's failure at the Type's declaration, not at the use (DECISIONS Z16). The row reads a resolved node's Failed, which of
    // BU-103's three kinds only the Error Copy proof gives (no Type leaves a node unresolved; a failed Pattern Type check rests on its
    // Pattern's record); a fourth kind revisits it. False at a node nothing rejected and Binding recorded no cause for.
    private bool RestingSource(Koto node, out Koto? failed, out DiagnosticKey own)
    {
        (failed, own) = (null, DiagnosticKey.Unresolved);
        if (SuppliedCause(node) is { } supplied)
        {
            own = supplied;
            return true;
        }

        if (this.HasFailureCauses(node) || this.RecordedFailure(node) != BindingFailure.None)
        {
            failed = node;
            return true;
        }

        if (IsRecovery(node, out var recovered))
        {
            own = recovered;
            return true;
        }

        if (node is CharLiteralKoto { Value: null } literal)
        {
            own = literal.Cause ?? DiagnosticKey.Unresolved;
            return true;
        }

        failed = MisfitWrite(node) is { } write && this.HasFailureCauses(write) ? write : null;
        return failed is not null || IsUnresolvedGuess(node) ||
            (this.RecordedState(node) == BindingState.Resolved && (HirTables.AdjustOf(node).Acquire == HirAcquire.Failed || HirTables.PlanOf(node).Adjust.Acquire == HirAcquire.Failed));
    }

    private bool IsUnresolvedPrerequisite(Koto node)
        => this.RecordedState(node) != BindingState.Resolved || IsRecovery(node, out _);

    // The recorder's two readers: a node the running pass has an entry for (ForeignEntry) reads the entry, any other node its columns, so
    // a node of another module that the pass never wrote reads the state its own pass left (for a library node, the library's final state).
    private BindingState RecordedState(Koto node)
        => this.IndexOfForeign(node) is var i and >= 0 ? this.foreignFailures[i].State : HirTables.State(node);

    private BindingFailure RecordedFailure(Koto node)
        => this.IndexOfForeign(node) is var i and >= 0 ? this.foreignFailures[i].Failure : node.BindingFailure;

    // The recorder's two writers, the readers' counterparts: a node of a module the running pass does not bind takes the value in its
    // entry, never in its columns; any other node in its column.
    private void SetRecordedState(Koto node, BindingState state)
    {
        if (this.pass.Binds(node.SyntaxOwner))
        {
            HirTables.WriteState(node, state);
        }
        else
        {
            this.ForeignEntry(node).State = state;
        }
    }

    private void SetRecordedFailure(Koto node, BindingFailure failure)
    {
        if (this.pass.Binds(node.SyntaxOwner))
        {
            node.BindingFailure = failure;
        }
        else
        {
            this.ForeignEntry(node).Failure = failure;
        }
    }

    // A node's pass fact, stored by the recorder's one decision (DECISIONS G949 S1 as R7-N5 B4 and E amend it): the fact a failure
    // carries (a failure-fact family's row, such as `effectBoundRejections`' cause), a node's rest row (RestRows, which a rest with no
    // failure carries too) and a walk's visit mark (PrerequisiteVisitRows). A node
    // of a module the running pass binds keeps it in its module's column at its SyntaxId, any other node in the part's foreign columns at
    // its entry's index (PassPart.ForeignFacts), the row its entry names; its readers read it as RecordedFailure reads the failure, so
    // no caller chooses a store. A node of another module without the pass's entry reads its own module's column: a frozen library's
    // Work column is released (NodeColumns.Freeze), so it reads none, which is the answer the program pass gave before the columns. No
    // EnsurePassNode refuses it, since these readers are asked of library nodes (ContractMatching's HasFailureCauses of a library
    // declaration, Stated's TypeSource of a library symbol, a library cause a walk reaches).
    private T RecordedFact<T>(Koto node, FactFamily<T> family)
        => this.IndexOfForeign(node) is var i and >= 0 ? family(ref this.pass.Part.ForeignFacts).Get(i, this)
            : node.SyntaxOwner is { } table ? family(ref HirTables.In(table).Families).Get(node.SyntaxId, this) : default!;

    private void SetRecordedFact<T>(Koto node, FactFamily<T> family, T fact) => this.RecordedSlot(node, family) = fact;

    // The writers' one store decision, SetRecordedFact's: a node's row for a write, in its module's column when the running pass binds
    // the module, else in the part's foreign columns at its entry, which the pass's first write to the node makes. A step that reads a
    // row and then writes it (a walk's visit mark, PrerequisiteVisitRows.Add) takes the slot once; the slot is used before the family's
    // next write (PagedColumn's Ref).
    private ref T RecordedSlot<T>(Koto node, FactFamily<T> family)
    {
        if (this.pass.Binds(node.SyntaxOwner))
        {
            return ref family(ref HirTables.Of(node).Families).Ref(node.SyntaxId, this);
        }

        this.ForeignEntry(node);
        var row = this.IndexOfForeign(node);
        ref var facts = ref this.pass.Part.ForeignFacts;
        facts.Resize(this.foreignFailures.Count);
        return ref family(ref facts).Ref(row, this);
    }

    // A foreign node's entry, listed at the pass's first write to it with its columns as they stood (State and Before the state its own
    // pass counted): a node a check cleared (ClearFailure) and fails again keeps its one entry with that first state (review-s1r1b N2),
    // so a node enters the list once per pass.
    private ref (Koto Node, BindingState Before, BindingState State, BindingFailure Failure) ForeignEntry(Koto node)
    {
        var i = this.IndexOfForeign(node);
        if (i < 0)
        {
            i = this.foreignFailures.Count;
            this.foreignFailures.Add((node, HirTables.State(node), HirTables.State(node), node.BindingFailure));
        }

        return ref CollectionsMarshal.AsSpan(this.foreignFailures)[i];
    }

    // The running pass's entry of a node, or -1: linear in the list, which no program fills today, and at once while the pass has no
    // entry (every read and write of the recorder asks it first, the walks' per node).
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int IndexOfForeign(Koto node)
    {
        if (this.foreignFailures.Count == 0)
        {
            return -1;
        }

        for (var i = 0; i < this.foreignFailures.Count; i++)
        {
            if (ReferenceEquals(this.foreignFailures[i].Node, node))
            {
                return i;
            }
        }

        return -1;
    }

    // R7-C3 (F's C2 rulings 272-273): the premises of a declaration whose own judgment failed it (an invalid conditional or block) fail
    // with it, each through the one writer.
    private void FailFacts(BindingScope scope, Koto owner)
    {
        if (scope.Constraints is not { } environment)
        {
            return;
        }

        foreach (var fact in environment.Facts)
        {
            this.FailPremise(environment, fact, owner);
        }
    }

    // R7-C3 (B1'): a premise failed alone (ConstraintEnvironment.FailPremise), counted in the change signal and in the Failed state's
    // census when it newly failed: the environment's judgments read the remainder. True when it newly failed.
    private bool FailPremise(ConstraintEnvironment environment, BoundConstraint fact, Koto owner)
    {
        if (!environment.FailPremise(fact, owner))
        {
            return false;
        }

        this.premiseFailures++;
        this.Invalidated();
        return true;
    }

    // The change signal's one writer: Fail, FailPremise, FailFacts and an evidence record made Invalid with no failure of its own call it.
    private void Invalidated() => this.invalidations++;

    // The recorder: records the failure it is given and decides none (a miss's qualification is the resolver's, FailUnselected).
    private BoundType? Fail(Koto node, BindingFailure failure, bool unresolved = false)
    {
        this.Invalidated();

        // A node failed while another was being checked, such as a qualifier resolved without BindNode: the checked node consulted it.
        if (this.consultationStart >= 0 && !this.ChecksOwnSite(node))
        {
            this.consulted.Add(node);
        }

        if (this.RecordedFailure(node) != BindingFailure.None)
        {
            return null;
        }

        // A failure at a node of a module the running pass does not bind (PLAN G949, DECISIONS BU-220's pass driver) is the pass's entry
        // for it (the recorder's writers), which CountStates gives its record and count; its columns keep its own pass's state.
        if (unresolved)
        {
            this.MarkUnresolved(node);
        }
        else
        {
            this.SetRecordedState(node, BindingState.Invalid);
        }

        this.SetRecordedFailure(node, failure);
        return null;
    }

    // An invalid node with a failed part remains rejected while another check is pending; ordinary retries remain pending.
    private void MarkUnresolved(Koto node)
    {
        if (this.RecordedState(node) != BindingState.Invalid || this.UnresolvedPart(node) is null)
        {
            this.SetRecordedState(node, BindingState.Unresolved);
        }
    }

    private Koto? UnresolvedPart(Koto node)
        => this.FirstRest(node) is { } part && this.IsUnresolvedPrerequisite(part) ? part : null;

    // SPEC 23.1.2 rule W (R7-N6, F's N6-4): the node's part when it is an input of the issue's problem (Problem -1: a problem-less slot).
    // The part is an input of every problem at the node, except where a problem there names it as its own Cause (NamesPart); it is then
    // that problem's input alone.
    private Koto? InputPart(Koto node, in BindingIssue issue)
    {
        if (this.FirstRest(node) is not { } part)
        {
            return null;
        }

        for (var i = this.report.Count == 0 ? -1 : this.report.First(SourceRef.Written(node)); i >= 0; i = this.report.Next(i))
        {
            if (this.NamesPart(i, part))
            {
                return i == issue.Problem ? part : null;
            }
        }

        return part;
    }

    // A problem names the node's part as its own Cause (a rest's record: RestOnCause's, a conformance's): the part, or the clause whose
    // Right it is (the part's one mover, SettleSpecificationLinks in Binding.AssociatedInference, moves a specification rest's part from
    // the clause to its Right).
    private bool NamesPart(int problem, Koto part)
    {
        foreach (var cause in this.report.Causes(problem))
        {
            if (this.compilation.SyntaxOf(cause.Site) is { } named && (ReferenceEquals(named, part) || (named is IsKoto { Right: var specified } && ReferenceEquals(specified, part))))
            {
                return true;
            }
        }

        return false;
    }

    // A dependent takes Complete's state for no Type; a node of a module the pass does not bind takes it in its entry and keeps its
    // columns, its Type's included. SPEC 23.1.2 (D-823): a node that rests after the Places built on it were bound (a late rest, such as
    // Check's on a called declaration validation failed) takes them with it: each enclosing group, and each Place whose path's next step
    // (NextPathStep) is the node, rests on it, so no Resolved Place stands over an untyped node (the HIR's compound Place has a Place
    // root). The Places are found before any Type is cleared, since a step's form reads its operand's Type. A walk that ends at a Subject
    // its match or `for` borrows in place (IsBorrowedSubject, SPEC 15.1.6) rests nothing above the node: that Subject
    // Place, and each part of it, is the construct's, which keeps the Type its binding read (BoundMatch.SubjectType). A Subject held by
    // value (a `try`'s operand, a temporary) is consumed as an initializer is, so the Places built on the node inside it rest. While
    // binding, a node's consumers are not bound yet, so the walk stops at once.
    private BoundType? CompleteDependent(Koto node, Koto cause)
    {
        this.RecordRead(node, cause);
        if (this.pass.Binds(node.SyntaxOwner))
        {
            var top = node;
            while (top.Parent is { } parent && HirTables.State(parent) == BindingState.Resolved && this.BuiltOn(parent, top))
            {
                top = parent;
            }

            if (this.IsBorrowedSubject(top))
            {
                top = node;
            }

            WriteCompletion(node, null);
            for (var place = node; !ReferenceEquals(place, top); place = place.Parent!)
            {
                this.RecordRead(place.Parent!, place);
                WriteCompletion(place.Parent!, null);
            }

            return null;
        }

        ref var entry = ref this.ForeignEntry(node);
        entry.State = CompletedState(entry.State, null);
        return null;
    }

    // SPEC 23.1.2 (rule W; R7-E5 c4-node): a node's end without a Type, from what its check read: `reads` in their order, then the parts
    // of a call or a composite literal, which every check of it reads and no caller names. A node rests on the first read that failed
    // (FailedRead; RestInput), whether it fails or waits; one whose reads all hold waits for what a later step decides, names none and
    // keeps the rest it has; a node that holds a failure, is a recovery or rests on a failure already keeps it (FailureReported: one
    // verdict per node) and names nothing here. Complete takes a Type, CompleteDependent the one failed input its caller found.
    private BoundType? CompleteUntyped(Koto node, params ReadOnlySpan<Koto?> reads)
    {
        if (!this.FailureReported(node))
        {
            Koto? failed = null;
            for (var i = 0; failed is null && i < reads.Length; i++)
            {
                failed = this.FailedRead(reads[i]);
            }

            if ((failed ?? this.FirstFailedPart(node)) is { } input)
            {
                return this.CompleteDependent(node, this.RestInput(input));
            }
        }

        WriteCompletion(node, null);
        return null;
    }

    // SPEC 23.1.2: whether a check that read `read` read a failed input: a node with a cause Binding recorded (HasFailureCauses), or a part
    // its own decider failed, typed or not (PartFailed).
    private bool ReadFailed(Koto read) => this.HasFailureCauses(read) || this.PartFailed(read);

    // The failed input that a read gives its reader: the read itself, or the first failed part of one that no check has bound yet: a literal
    // of a call that ended before it (PrepareComposite), a Case that waits with its payloads prepared (AwaitsCallAtResult). One that a
    // check has bound has named its own.
    private Koto? FailedRead(Koto? read)
        => read is null ? null : this.ReadFailed(read) ? read : PartCore(read) is var core && HirTables.State(core) == BindingState.Unvisited ? this.FirstFailedPart(core) : null;

    // The first failed part of a call (its positions, PartAt) or of a Tuple, array or Dictionary literal (LiteralPart), in source order,
    // a fill's length last; null for any other node.
    private Koto? FirstFailedPart(Koto whole)
    {
        var call = whole as InvocationKoto;
        var count = call is null ? LiteralPartCount(whole) : PartCount(call);
        for (var i = 0; i < count; i++)
        {
            if (this.FailedRead(call is null ? LiteralPart(whole, i, out _) : PartAt(call, i).Node) is { } failed)
            {
                return failed;
            }
        }

        return whole is ArrayLiteralKoto { FillLength: { } length } ? this.FailedRead(length) : null;
    }

    // Whether `parent` is a group around `place` or a Place whose path's next step is `place` (NextPathStep, the one enumeration of a
    // path's forms).
    private bool BuiltOn(Koto parent, Koto place)
        => IsGroup(parent) || (this.NextPathStep(parent, out var next) is not (PathStep.Root or PathStep.Candidate or PathStep.Receiver) && ReferenceEquals(next, place));

    // Whether a match or `for` takes `node` as its Subject (SPEC 15.1.6), as its consumer takes it (Grouped,
    // R4-M145), and holds it by borrow, in place: by its plan's mode for a match (BoundMatch.Of, as HIR's Subject rule reads it; a loop
    // step's synthetic match has none, its decomposition holding `next()`'s item by value), by the loop's own (HirTables.Mode) for a `for`.
    // CompleteDependent's walk stops short of it; since the walk climbs only groups and Place steps (BuiltOn), a mode other than ByValue
    // is a Subject Place borrowed in place.
    private bool IsBorrowedSubject(Koto node)
    {
        var taken = Grouped(node);
        return taken.Parent switch
        {
            MatchKoto match => ReferenceEquals(taken, match.Expression) && BoundMatch.Of(this, match) is { Mode: not SubjectMode.ByValue },
            ForKoto loop => ReferenceEquals(taken, loop.Iterable) && HirTables.Mode(loop) != SubjectMode.ByValue,
            _ => false,
        };
    }

    private (int Start, QuerySite Site, bool Held, Koto? Judged) BeginConsultation(Koto node)
    {
        var parent = this.BeginSite(node);
        (this.consultationStart, this.consultationHeld) = (this.consulted.Count, this.RecordedFailure(node) != BindingFailure.None);
        return parent;
    }

    // SPEC 23.1.2 (G1141-B5a): a judgment frame at `use` (the contract's second form), opened before a validation check's proof whose
    // outcome RequireConstraintInFrame (RequireCallVerdicts: RequireClauses) records at `use`, so the frame records the use it judges.
    private (int Start, QuerySite Site, bool Held, Koto? Judged) BeginJudgment(Koto use)
    {
        var parent = this.BeginConsultation(use);
        this.consultationJudged = use;
        return parent;
    }

    // SPEC 23.1.2: a check's one read (CompleteDependent's cause and each Place it rests, RestOnRepeatedSet's set, a failed base rule's
    // part) replaces its node's read rests. Inside the node's own node or judgment frame (a site frame keeps no reads), unless the frame is
    // held, it is also a read of that frame, taken
    // unfiltered (the readers filter at publication): the frame's end replaces the reads with the frame's, which hold it. The rest is
    // written in either case, for the readers inside the frame (a temporary's rest in BindAndAdaptNode, a conformance's use in
    // CheckConformance).
    private void RecordRead(Koto node, Koto read)
    {
        if (this.consultationStart >= 0 && ReferenceEquals(node, this.runningSite.Node) && !this.consultationHeld)
        {
            this.consulted.Add(read);
        }

        this.Rest(node, RestRole.Read, read);
    }

    // SPEC 23.1.2 (G651 a2-1; DECISIONS BU-112): the part a failure that a check writes at `node` read (a base rule's part, the
    // container a lookup searched, the declaration whose arity a use writes) is the node's one read (RecordRead) when it was left
    // unresolved or kept as a recovery, so publication derives the failure from that part's record (RestsOnRecoveryOrLimit),
    // and a miss names it (FailUnselected). A node an earlier check failed keeps that check's record and gains no read: its failure did not read this one.
    private void ReadForFailure(Koto node, Koto? read)
    {
        if (read is not null && this.RecordedFailure(node) == BindingFailure.None && this.IsUnresolvedPrerequisite(read))
        {
            this.RecordRead(node, read);
        }
    }

    // SPEC 23.1.2: a check's one read inside the open frame, taken before the check writes its record at `node` (RequireConstraint's
    // named cause, its outcome's read, after the proof): it joins the frame's reads by the range rule, none for a node that holds a failure.
    private void ConsultedFor(Koto node, Koto read)
    {
        if (this.RecordedFailure(node) == BindingFailure.None)
        {
            this.Consulted(read);
        }
    }

    // SPEC 23.1.2: a frame's reads replace its node's read rests when the node did not resolve, by the range rule (none for a node held
    // when the frame began, whose frame is dropped). Until c4-node (R7-E5), the named exception of the frames' implicit reads: the reads
    // are written as Fail and Consulted collected them, in their order.
    private void EndConsultation(Koto node, (int Start, QuerySite Site, bool Held, Koto? Judged) parent)
    {
        var from = this.consultationStart;
        var reads = this.consulted.Count - from;
        if (reads != 0 && !this.consultationHeld && HirTables.State(node) != BindingState.Resolved)
        {
            this.Rest(node, RestRole.Read, CollectionsMarshal.AsSpan(this.consulted).Slice(from, reads));
        }

        this.DropConsultation(parent);
    }

    // Closes a node or judgment frame whose reads explain no outcome of its node (a proof that answered no Error, a walk that stops before
    // binding): nothing becomes its prerequisite. A frame's one end (EndConsultation's too): its reads leave the collector, and the
    // enclosing frame is open again.
    private void DropConsultation((int Start, QuerySite Site, bool Held, Koto? Judged) parent)
    {
        this.consulted.RemoveRange(this.consultationStart, this.consulted.Count - this.consultationStart);
        (this.consultationStart, this.runningSite, this.consultationHeld, this.consultationJudged) = parent;
    }

    // R7-E5 c4-site (D-QS; PLAN G651 a2, BU-161): a site frame at `site` around a pass element whose reads explain no outcome of it (a
    // header's or a base clause's premises, a source state, an override's premises, an obligation's answer, an environment's arithmetic
    // directions, an unselected literal's body): what it forms past the height limit is refused at `site`, and it keeps no reads, whatever
    // frame the demander holds. ResumeConsultation closes it. Every opener's base: it saves the
    // running frame's state, and BeginConsultation opens a read log on it.
    private (int Start, QuerySite Site, bool Held, Koto? Judged) BeginSite(QuerySite site)
    {
        var parent = (this.consultationStart, this.runningSite, this.consultationHeld, this.consultationJudged);
        (this.consultationStart, this.runningSite, this.consultationHeld, this.consultationJudged) = (-1, site, false, null);
        return parent;
    }

    // R7-C6 a (PLAN G651 a1; BU-161's third form): the site frame of a judgment's proof query (a QuerySite at a node) asked during the pass
    // where no site runs, opened by the proof channel's outermost scope (BeginProof) and closed at its close (EndProof); it keeps no reads
    // (BeginSite); null where it opens none: inside a frame the frame is the site, Nested and AfterPass name no node, and
    // after the pass no node is failed (Binding.TypeHeight, RefuseProof). PLAN G651 a2 (F2): also the frame of a pass step's element that
    // forms Types outside a proof, opened by the member or step element that forms them at the node its record names and closed after them.
    private (int Start, QuerySite Site, bool Held, Koto? Judged)? OpenQuerySite(QuerySite site)
        => this.producing && this.runningSite.Node is null && site.Node is not null ? this.BeginSite(site) : null;

    // Closes the frame OpenQuerySite opened, if any.
    private void CloseQuerySite((int Start, QuerySite Site, bool Held, Koto? Judged)? parent)
    {
        if (parent is { } opened)
        {
            this.ResumeConsultation(opened);
        }
    }

    // SPEC 23.1.2: a check whose result the node being checked does not read runs with no frame open, so nothing it fails becomes that
    // node's prerequisite: a header that a set Type demands is its declaration's (BindType), a part an unselected call binds on its
    // own is read by no check of that call (CompleteUnselected; DECISIONS U4b), and the binding result of a declaration that a container
    // or a Property contains is read by no verdict of it (BindContainedDeclarations, BindVariableCore; DECISIONS G52-1). It suspends the
    // running site too: a refusal in it has no site. ResumeConsultation reopens the frame.
    private (int Start, QuerySite Site, bool Held, Koto? Judged) SuspendConsultation() => this.BeginSite(default);

    // Closes a stretch that keeps no reads, and only such a stretch (BeginSite's, OpenQuerySite's and SuspendConsultation's): the enclosing
    // frame runs again. A node or judgment frame closes by EndConsultation or DropConsultation, which remove its reads.
    private void ResumeConsultation((int Start, QuerySite Site, bool Held, Koto? Judged) parent)
        => (this.consultationStart, this.runningSite, this.consultationHeld, this.consultationJudged) = parent;

    // R7-C3 C3-1b (F's C2 rulings 289-290; SPEC 8.2.3, 23.1.2), R7-E5 c1: whether the open consultation is `site`'s own check. A
    // failure's own checks are its sites, never its readers: the one rule for a named unproven input (UnprovenInputRead) and an identity
    // premise error (IdentityPremiseErrorRead); a failure (Fail) or a read (Consulted) of the frame's own node, or of its own premise
    // clause holding its error group's record (HoldsGroupRecord, R7-C3 C3d), is no prerequisite of it. A conformance's verification asks
    // it of the conformance's use (VerifyConformance's `!ChecksOwnSite(conformance.Use)`, Binding.ContractMatching): where JudgeFacts
    // proves an own group clause's conformance (`T is K`) in the declaration's frame, that frame answers as the clause's own frame does,
    // so the conformance does not read the failed premises of its scope chain (F's ruling C3d-R2).
    private bool ChecksOwnSite(Koto site)
        => ReferenceEquals(site, this.runningSite.Node) || (this.runningSite.Node is { } node && this.HoldsGroupRecord(node, site));

    /// <summary>Records that the node being bound read the result of another node; one that did not resolve becomes a prerequisite, but for
    /// a part that waits for the call reading it (SPEC 10.5.1), which depends on that call instead.</summary>
    /// <param name="dependency">The node whose result was read.</param>
    private void Consulted(Koto dependency)
    {
        if (this.consultationStart >= 0 && this.RecordedState(dependency) != BindingState.Resolved && !this.ChecksOwnSite(dependency) &&
            !this.IsCheckedCall(dependency))
        {
            this.consulted.Add(dependency);
        }
    }

    // SPEC 23.1.2: a use of a symbol without a Type consults its TypeSource; a Pattern's or loop's binding rests on the failure that
    // left it Type-less (RestOnFailure, BindIteration). A local's declaration is consulted where the use binds it (BindVariable).
    private void ConsultTypeSource(BindingSymbol symbol)
    {
        if (symbol.Declaration is not VariableKoto && TypeSource(symbol) is { } part)
        {
            this.Consulted(part);
        }
    }

    // SPEC 23.1.2 (PLAN G1141): whether the problem judged (CollectProblem: the slot's or a further one's) is derived, by what its
    // requirement's Inputs column names (DiagnosticRequirements.Inputs): a Node row's node's recorded inputs (RestsOnNodeInputs) or its
    // missing-information cause (MissingInformationCause, R7-M62); a Stated row's own inputs (RestsOnStatedInputs); a Declared row's
    // none, since its check compares only what declarations declare (their names, normalized signatures, conformance targets or
    // specialization arguments), never what the node's own binding consulted, so it is never derived.
    private bool IsDerived(Koto node, in BindingIssue issue) => DiagnosticRequirements.Inputs(issue.Failure) switch
    {
        RequirementInputs.Node => this.RestsOnNodeInputs(node, issue) || this.MissingInformationCause(issue) is not null,
        RequirementInputs.Stated => this.RestsOnStatedInputs(node, issue),
        RequirementInputs.Declared => false,
        _ => throw new InvalidOperationException("A Binding requirement without Inputs (InternalInvariant; the requirement table's load anomaly)."),
    };

    // A Node row's derived test. A node whose own requirement rests on the parser's record (RestsOnSyntaxRecord: a recovery, or a verdict
    // that requirement reads) derives from it, and so does every failure of a check that consulted a recovery node, directly or through
    // unresolved operands: the parser's guess explains what the check combined (DIAGNOSTICS.md §4.3). A failure explained by the Origin
    // rule, or any other definite failure, is direct.
    // A constraint proof that a declaration-level check found failing because a part it read failed, such as the invalid
    // declaration context of a Property (AddPrerequisite), is a consequence of that part. A Type mismatch over a Type in an erroneous
    // identity class rests on the premise error recorded at the declaration (SPEC 8.2.3: never again at uses). The issue is the problem
    // judged: its requirement, its record's code, and its own inputs, the node's part only where it is that problem's input (InputPart),
    // read once for every row.
    [Transitional("R7", Reason = "The Node rows' derived test, until the last Node row of the requirement table turns Stated (R7-E5 c2-rw; PLAN G1141).")]
    private bool RestsOnNodeInputs(Koto node, in BindingIssue issue)
    {
        var part = this.InputPart(node, issue);
        return RestsOnSyntaxRecord(node, issue.Failure, out _) || this.RestsOnRecoveryOrLimit(node, part, issue.Code) ||
            (part is not null && (this.RecordedState(part) == BindingState.Invalid || this.HasFailureCauses(part))); // InvalidConstraint is the last Node row.
    }

    // SPEC 8.2.3, 8.3.3 (Limits), 23.1.2 (rule W): whether a mismatch rests on `part`, the failed input that its Types hold
    // (IdentityPremiseErrorRead): a declaration that keeps its context over its premise error, a recovery or a reached limit. A failed
    // specification decides no head: `S<ZBad.(ZC).X>` is no string whatever `X` is.
    private bool RestsMismatch(Koto part)
        => this.KeepsPremiseErrorContext(part) || this.RestHolding(part, static (binding, cause) => IsRecovery(cause, out _) || binding.HoldsLimit(cause)) is not null;

    // SPEC 23.1.2, 8.3.3 (Limits): a check whose evidence read, directly or through failures resting on it, a recovery node or a node
    // holding a reached implementation limit (HoldsLimit) derives every outcome, Unproven, Invalid or any other, from that record and
    // adds none; a refusal at its own site stays its own record: a problem whose own code is Resource is never derived from a limit,
    // and a Language problem beside a limit at one node is judged by its own inputs (the problem's code, not its node's first failure;
    // for the slot's issue the two are one), the judged node's part only where it is that problem's input (`part`, InputPart). The one
    // place of the rule; the walk reuses the prerequisite storage of PrerequisiteKeys; both run only at publication, and the walk also
    // by the constraint family's recorder, for a failing record's frame reads, seeding the walk with the read (ConstraintInputs).
    private bool RestsOnRecoveryOrLimit(Koto node, Koto? part, DiagnosticCode code)
        => this.PushPrerequisites(node, part, this.prerequisitePending) && this.ReachesRecoveryOrLimit(node, code);

    // The walk of RestsOnRecoveryOrLimit from the causes pending in prerequisitePending (a node's prerequisites, or a constraint-family
    // record's frame read, ConstraintInputs), which it empties: whether one of them, or a failure resting on one, is a recovery or holds a
    // reached limit (a limit only for a `code` that is not Resource); `node`, the record judged, is never walked back to.
    private bool ReachesRecoveryOrLimit(Koto node, DiagnosticCode code)
    {
        var pending = this.prerequisitePending;
        var visits = this.prerequisiteVisits;
        visits.Add(node);
        var found = false;
        var limit = !IsResource(code);
        while (pending.TryPop(out var cause))
        {
            if (!visits.Add(cause))
            {
                continue;
            }

            if (IsRecovery(cause, out _) || (limit && this.HoldsLimit(cause)))
            {
                found = true;
                pending.Clear();
                break;
            }

            this.PushPrerequisites(cause, this.UnresolvedPart(cause), pending);
        }

        visits.Clear();
        return found;
    }

    /// <summary>Records that a declaration-level check read a part outside a consultation frame; the part explains the node's failure when it did not resolve.
    /// The record belongs to the pass, like every other prerequisite.</summary>
    /// <param name="node">The checked node.</param>
    /// <param name="part">The part it read.</param>
    private void AddPrerequisite(Koto node, Koto part)
    {
        // A recovery part explains the failure even when a Type was formed for it (a length slot binds as isize).
        if (IsRecovery(part, out _) || (this.RecordedState(part) != BindingState.Resolved && this.FirstRest(node) is null))
        {
            this.Rest(node, RestRole.Part, part);
        }
    }

    // SPEC 23.1.2 (rule W): an owner whose check read a failed part and fails only because of it is Invalid resting on that part, with no
    // failure of its own, so it is derived and records nothing. That holds only where the part's own record publishes: an attribute's
    // target on its rejected attribute (InvalidateAttributeTarget), whose record is direct, since an attribute carries no frame or part
    // another check writes, a layer of a written Type that forms its operand's Type (a wrapper, parentheses, `owner/`) on the Type
    // node it is (RestLayersOnType, R7-V1c), whose record ValidateConstraintUses writes at that node, a check whose answer reads a
    // Limited reading (its writer's node, ReadIdentityLimit; e2-7, G1406-18 C1) on the node of its declaration's refusal, whose record
    // RefuseProof writes (SPEC 8.3.3: reported once), a Place a call's selection names as its absent spelling (RecordNoneApplicable) on
    // that call, whose record, located at the Place, is that Place's acquisition's (SPEC 15.1.5: reported once), a split C-layout struct
    // on its split Field (ValidateLayoutFragments, G1141-in B1), whose SplitCLayoutStorage record publishes direct where the Field rests
    // on nothing else (q1a, q1e), a declaration row with an Unbound end on the failed part that left its atom unbound (UnboundCause,
    // JudgeDeclarationRows; R7-E5 c2-con-3), on whose record, or the record it rests on (a failed Field Type's component's), the use
    // rests, a specialization's header verdict over its placement Error, a failed Type argument or a failed restated input (RestsOn,
    // PrepareSpecializations; R7-E5 c2-con-3b), whose part's record publishes (the parser's placement record, or the part's own or the
    // record it rests on), and an invalidated inference consumer's use on its source's use (InvalidateAssociatedEvidence; R7-E5
    // c2-decl), whose UnprovenConstraint or inference record publishes. The state change is a change signal (Invalidated; before the
    // pass's first environment walk it moves none).
    private void RestOnPart(Koto owner, Koto part)
    {
        this.Invalidated();
        this.SetRecordedState(owner, BindingState.Invalid);
        this.AddPrerequisite(owner, part);
    }

    /// <summary>Records a part that a later check of the pass judges, such as a projection use, whose conformance is checked after the
    /// bodies (DECISIONS BU-61): the first part is kept whatever its state now, and UnresolvedPart reads its state at publication.</summary>
    /// <param name="node">The failed node.</param>
    /// <param name="part">The part its failure rests on when that part fails.</param>
    private void AddPendingPrerequisite(Koto node, Koto part)
    {
        if (this.FirstRest(node) is null)
        {
            this.Rest(node, RestRole.Part, part);
        }
    }

    // A node whose failure is a reached implementation limit: its record's category is Resource (SPEC 23.1.1).
    private bool ResourceFailed(Koto node)
        => this.RecordedFailure(node) is var failure && failure != BindingFailure.None && IsResource(this.SlotCode(failure, this.SlotProblem(node)));

    // SPEC 8.3.3 (Limits), 23.1.1: an input holds a reached implementation limit when one of its problems is Resource, whatever its
    // first record (F's ruling 339, the review's B1). The limit half's one input test (RestsOnRecoveryOrLimit), read only at publication
    // and by the constraint family's recorder, for a failing record's frame reads, seeding the walk with the read (ConstraintInputs); a
    // valid program has no problem and pays the count's test alone.
    private bool HoldsLimit(Koto node)
    {
        for (var i = this.report.Count == 0 ? -1 : this.report.First(SourceRef.Written(node)); i >= 0; i = this.report.Next(i))
        {
            if (IsResource(this.report.Problem(i).Code))
            {
                return true;
            }
        }

        return false;
    }

    // SPEC 8.3.3 Limits, 23.1.2 (O-639 (e) A4-2; DECISIONS R7-M275): whether `node` holds a reached implementation limit (HoldsLimit) or
    // rests on one through failures resting on it: the limit half of RestsOnRecoveryOrLimit's walk (a recovery is no limit), over the same
    // prerequisite storage, which it leaves empty. Read where a verdict that is a limit's dependent is no failure of its own: an inherited
    // path's limited eligibility (LimitedEligibility) and a declaration's projection input (DeclarationInputProof).
    private bool RestsOnLimit(Koto node) => this.RestHolding(node, static (binding, cause) => binding.HoldsLimit(cause)) is not null;

    // The first node that `holds` names: `node`, else one it rests on through failures resting on it.
    private Koto? RestHolding(Koto node, Func<Binding, Koto, bool> holds)
    {
        if (holds(this, node))
        {
            return node;
        }

        var pending = this.prerequisitePending;
        if (!this.PushPrerequisites(node, this.UnresolvedPart(node), pending))
        {
            return null;
        }

        var visits = this.prerequisiteVisits;
        visits.Add(node);
        Koto? found = null;
        while (pending.TryPop(out var cause))
        {
            if (!visits.Add(cause))
            {
                continue;
            }

            if (holds(this, cause))
            {
                found = cause;
                pending.Clear();
                break;
            }

            this.PushPrerequisites(cause, this.UnresolvedPart(cause), pending);
        }

        visits.Clear();
        return found;
    }

    // A consulted operand can resolve after it was consulted, such as a callee completed by overload selection; only
    // operands still unresolved when Binding ends are prerequisites. The part is read as FirstRest, the other rests by IsUnresolvedRest.
    private bool HasUnresolvedPrerequisite(Koto node)
    {
        if (this.UnresolvedPart(node) is not null)
        {
            return true;
        }

        var (start, count) = this.rests[node];
        for (var i = start; i < start + count; i++)
        {
            if (this.restStore[i] is { Role: not RestRole.Part } rest && this.IsUnresolvedRest(node, rest))
            {
                return true;
            }
        }

        return false;
    }

    // R7-C3 C3d (F's C2/C3 ruling 331 (B); R7-E5 E5-10 Q3): whether a rest's input is still unresolved, the one reader of a rest's input
    // state. An identity rest holds only while its declaration has no failure of its own: a declaration that records one later (another
    // check's) has that record as its cause, whose derivation reads its own inputs (IsDerived), not the site. The context reader
    // (InvalidDeclarationCause) reads no rest, so the declaration keeps its context (KeepsPremiseErrorContext).
    private bool IsUnresolvedRest(Koto node, RestCause rest)
        => (rest.Role != RestRole.Identity || this.RecordedFailure(node) == BindingFailure.None) && this.IsUnresolvedPrerequisite(rest.Input);

    /// <summary>Gets the check keys that explain why a node did not resolve: its own failure, or what it rests on.</summary>
    /// <param name="node">The unresolved node.</param>
    /// <returns>The keys; the unresolved mark when no cause was recorded.</returns>
    private DiagnosticKey[] CauseKeys(Koto node)
        => !IsRecovery(node, out _) && this.RecordedFailure(node) is var failure && failure != BindingFailure.None ? [node.KeyOf(DiagnosticRequirement.Binding(failure))] : this.PrerequisiteKeys(node, this.RecordedFailure(node), this.UnresolvedPart(node));

    /// <summary>Gets the check keys a derived failure of a requirement rests on: the parser's record it rests on
    /// (<see cref="RestsOnSyntaxRecord"/>), else what its prerequisites name; a skipped prerequisite contributes its own prerequisites.</summary>
    /// <param name="node">The derived node.</param>
    /// <param name="requirement">The requirement whose failure is derived.</param>
    /// <param name="part">Its part as an input of the record keyed (InputPart), or of its verdict (UnresolvedPart).</param>
    /// <returns>The keys; the unresolved mark when no cause was recorded.</returns>
    private DiagnosticKey[] PrerequisiteKeys(Koto node, BindingFailure requirement, Koto? part)
        => RestsOnSyntaxRecord(node, requirement, out var own) ? [own] : Published(this.AddPrerequisiteKeys(node, part));

    // SPEC 23.1.2, 10.5.1 (AGENTS Diagnostics; PLAN G924, ruling 115 B2; G812 rulings 163-164): whether an input's own record, or the
    // record it rests on, is reported (ReportedRecord). The one test of dependence on an input: EndAwait and a split call's completion
    // (CompleteOnSplit) read it of a part, and a record's derivation (InputsReported) of each of its inputs; nothing is allocated.
    private bool FailureReported(Koto node) => this.ReportedRecord(node) is not null;

    // Whether a node has no failure of its own and rests on a reported record (FailureReported): a reader of it rests on it (rule W).
    private bool OnlyRests(Koto node) => this.RecordedFailure(node) == BindingFailure.None && this.FailureReported(node);

    // The node whose record explains an input's failure: the input, a recovery or holding its own record, else the first such node
    // its prerequisites reach, directly or through failures resting on them (the records PrerequisiteKeys names); null for an input
    // that reaches only parts without a record, which rests on what is not decided yet.
    private Koto? ReportedRecord(Koto node)
        => this.RestHolding(node, static (binding, cause) => IsRecovery(cause, out _) || binding.RecordedFailure(cause) != BindingFailure.None);

    // PLAN G1141 (G1141-in): a Stated row's derived test, the one place of its rule (AGENTS Diagnostics over the problem's own inputs,
    // whatever its failure): derived when its subject rests on the parser's record its requirement reads (RestsOnSyntaxRecord), or when
    // one of its inputs (InputsOf) has its own record, or the record it rests on, reported (FailureReported: a recovery's, a limit's or
    // any other).
    private bool RestsOnStatedInputs(Koto node, in BindingIssue issue)
    {
        if (RestsOnSyntaxRecord(node, issue.Failure, out _))
        {
            return true;
        }

        this.InputsOf(issue.Node, issue.Problem, this.derivationInputs);
        return this.InputsReported(node, issue.Problem);
    }

    // Whether an input pending in derivationInputs, which this empties, has its own record, or the record it rests on, reported: a
    // recovery's, one recorded before `problem`, or a later one that names no input. A later one that names inputs is asked for them: one
    // that failed by reading `node`, the record judged, is none of its inputs, so a cycle's first record stands and the others rest on it.
    // Later ones whose inputs never come back to `node` failed apart from it, and one of them is reported (their cycle's first).
    private bool InputsReported(Koto node, int problem)
    {
        var inputs = this.derivationInputs;
        var visits = this.prerequisiteVisits;
        visits.Add(node);
        var reported = false;
        var (later, returns) = (false, false);
        while (inputs.TryPop(out var input))
        {
            if (!visits.Add(input))
            {
                returns |= ReferenceEquals(input, node);
                continue;
            }

            var failed = this.RecordedFailure(input) != BindingFailure.None;
            var own = failed ? this.SlotProblem(input) : -1;
            if (IsRecovery(input, out _) || (failed && (own < problem || this.report.Causes(own).IsEmpty)))
            {
                reported = true;
                inputs.Clear();
            }
            else if (failed)
            {
                later = true;
                this.InputsOf(input, own, inputs);
            }
            else
            {
                this.PushPrerequisites(input, this.UnresolvedPart(input), inputs);
            }
        }

        visits.Clear();
        return reported || (later && !returns);
    }

    // PLAN G1141 (G1141-in): a Stated problem's inputs, pushed so that they pop in fact order: the nodes its check named as Cause facts,
    // each a failed node it read, never its own node. Read for Stated rows only: a Node row's Cause may explain its record rather than
    // be its input (R7-M62), and a Declared row's, Duplicate's later, is read by the render alone.
    private void InputsOf(Koto node, int problem, Stack<Koto> inputs)
    {
        ReadOnlySpan<ProblemFact> causes = problem < 0 ? [] : this.report.Causes(problem);
        for (var i = causes.Length - 1; i >= 0; i--)
        {
            if (this.compilation.SyntaxOf(causes[i].Site) is { } input && !ReferenceEquals(input, node))
            {
                inputs.Push(input);
            }
        }
    }

    // The keys a derived problem rests on (ReportDerived), by its requirement's Inputs as IsDerived reads them: a Stated problem's
    // subject's syntax record, else its inputs' (InputsOf); a Node problem's node's (PrerequisiteKeys over InputPart), or, where only its
    // missing-information cause derives it (R7-M62), that cause's own key, or those of the records it only rests on.
    private DiagnosticKey[] DerivedKeys(in BindingIssue issue)
    {
        if (DiagnosticRequirements.Inputs(issue.Failure) != RequirementInputs.Stated)
        {
            if (this.MissingInformationCause(issue) is not { } cause || this.RestsOnNodeInputs(issue.Node, issue))
            {
                return this.PrerequisiteKeys(issue.Node, issue.Failure, this.InputPart(issue.Node, issue));
            }

            this.prerequisitePending.Push(cause);
            return Published(this.AddPendingKeys(issue.Node));
        }

        if (RestsOnSyntaxRecord(issue.Node, issue.Failure, out var own))
        {
            return [own];
        }

        this.InputsOf(issue.Node, issue.Problem, this.prerequisitePending);
        return Published(this.AddPendingKeys(issue.Node));
    }

    // The walk of PrerequisiteKeys into its reused list, which the caller clears.
    private List<DiagnosticKey> AddPrerequisiteKeys(Koto node, Koto? part)
    {
        this.PushPrerequisites(node, part, this.prerequisitePending);
        return this.AddPendingKeys(node);
    }

    // The walk from the causes pending in prerequisitePending (a node's prerequisites, or a Stated problem's inputs) into its reused list,
    // which the caller clears.
    private List<DiagnosticKey> AddPendingKeys(Koto node)
    {
        var keys = this.prerequisiteKeys;
        var visits = this.prerequisiteVisits;
        var pending = this.prerequisitePending;
        visits.Add(node);
        while (pending.TryPop(out var cause))
        {
            if (!visits.Add(cause))
            {
                continue;
            }

            var key = IsRecovery(cause, out var syntax) ? syntax
                : this.RecordedFailure(cause) is var failure && failure != BindingFailure.None ? cause.KeyIn(this.compilation.StoreOf(cause), DiagnosticRequirement.Binding(failure))
                : this.PushPrerequisites(cause, this.UnresolvedPart(cause), pending) || !this.IsUnresolvedPrerequisite(cause) ? (DiagnosticKey?)null
                : DiagnosticKey.Unresolved; // A named input that did not fail explains nothing.
            if (key is { } found && !keys.Contains(found))
            {
                keys.Add(found);
            }
        }

        visits.Clear();
        return keys;
    }

    // A node's causes in a walk: its part when unresolved (`part`: the judged record's input, InputPart, or the node's own part for every
    // other node, UnresolvedPart), then its unresolved rests by role in dev's order (F's E5-10 Q2): its premise error's site (a declaration
    // resting on its records) and its reads, each role's in reverse, so they pop reads first in row order, then the site, then the part.
    private bool PushPrerequisites(Koto node, Koto? part, Stack<Koto> pending)
    {
        var count = pending.Count;
        if (part is not null && this.IsUnresolvedPrerequisite(part))
        {
            pending.Push(part);
        }

        var (start, size) = this.rests[node];
        this.PushRests(node, start, size, RestRole.Identity, pending);
        this.PushRests(node, start, size, RestRole.Read, pending);
        return pending.Count != count;
    }

    private void PushRests(Koto node, int start, int count, RestRole role, Stack<Koto> pending)
    {
        for (var i = start + count - 1; i >= start; i--)
        {
            if (this.restStore[i] is var rest && rest.Role == role && this.IsUnresolvedRest(node, rest))
            {
                pending.Push(rest.Input);
            }
        }
    }

    // SPEC 23.1.2 (R7-E5 rest-0, F's E5-11): the rest row's one writer: `node`'s rests by the rule `role` names become `inputs`, except
    // `node` itself (rule W: a node's own cause is its own record, never its rest; the rule's one copy), in their
    // order, and its other rests stay, as dev's range and part columns were written: a range write (RecordRead, EndConsultation) replaces
    // the reads, a part write the part, and ClearRests takes the reads off. The row is written at the store's end, as dev's range was (the
    // store is the pass's, reused between passes, ResetPrerequisites). The caller writes the node's state as it did over dev's range and
    // part (Complete's for a dependent, Invalid for an owner over a part, RecordErrorGroups' for an identity site).
    private void Rest(Koto node, RestRole role, params ReadOnlySpan<Koto> inputs)
    {
        var (start, count) = this.rests[node];
        var row = this.restStore.Count;
        for (var i = start; i < start + count; i++)
        {
            if (this.restStore[i].Role != role)
            {
                this.restStore.Add(this.restStore[i]);
            }
        }

        foreach (var input in inputs)
        {
            if (!ReferenceEquals(input, node))
            {
                this.restStore.Add(new(input, role));
            }
        }

        this.rests[node] = (row, this.restStore.Count - row);
    }

    // Whether a node has a rest of `role`: a temporary's rest on a read in BindAndAdaptNode, a conformance's use resting on its part or
    // its proof's reads (VerifyConformance).
    private bool HasRest(Koto node, RestRole role)
    {
        var (start, count) = this.rests[node];
        for (var i = start; i < start + count; i++)
        {
            if (this.restStore[i].Role == role)
            {
                return true;
            }
        }

        return false;
    }

    // The part dev's part column held (r3's first-failed-input reading): a row holds at most one, since a part write replaces it (Rest)
    // and a writer that keeps the first part writes only to a row without one (AddPrerequisite, AddPendingPrerequisite, SettleDerivedUses).
    // InputPart (IsDerived's part arms and a record's keys), FailConstraint's part read, UnresolvedPart and the part writers' own tests read it.
    [Transitional("R7", Reason = "The part readers' one part, until R7-E5's part arms go (arms 1 and 5 at the sites c2-con's S8 clears and the others in their PLAN row's unit, arms 2-4 in the last c2-arm<k> or its PLAN row's unit); FailConstraint's part read and the other part readers go with the last of them (E5-15 item 4).")]
    private Koto? FirstRest(Koto node)
    {
        var (start, count) = this.rests[node];
        for (var i = start + count - 1; i >= start; i--)
        {
            if (this.restStore[i].Role == RestRole.Part)
            {
                return this.restStore[i].Input;
            }
        }

        return null;
    }

    // The first failed read a node rests on, null for none: a miss's, the failed declaration its lookup searched (PublishUse, SelectMember,
    // FindAssociated). A read that ended well is no input of a miss, also where a later check fails it: a Struct has no `nope` whatever its
    // Type arguments are.
    private Koto? FirstRead(Koto node)
    {
        var (start, count) = this.rests[node];
        for (var i = start; i < start + count; i++)
        {
            if (this.restStore[i].Role == RestRole.Read && this.IsUnresolvedPrerequisite(this.restStore[i].Input))
            {
                return this.restStore[i].Input;
            }
        }

        return null;
    }

    // A step that fails a use again (VerifyEarlyReads, VerifyEarlyProjections) takes its earlier reads off, as dev's range removal did; its
    // other rests stay. Writes only over a present row, so a node without rests numbers no node, carves no page and makes no foreign entry.
    private void ClearRests(Koto node)
    {
        if (this.rests[node].Count != 0)
        {
            this.Rest(node, RestRole.Read);
        }
    }

    /// <summary>PLAN G651 a1 (R7-C6 a, F's C8 rulings 9 and 13): where a proof query is asked from, an input of every proof entry and
    /// every proof opener (BeginProof's callers at nesting 0), so a query that names no site does not compile: the node of the judgment
    /// that needs the answer (a Koto converts to it: the node whose validity, acquisition or published plan reads the verdict); Nested,
    /// no frame of its own: a scope inside a running proof or capability work (a connective's operand, a clause of a clause list, a
    /// work's read), a query SubstituteType's family asks while it forms a Type, or a publication whose checks open their own site
    /// frames, whose site is the open frame's; AfterPass, a query after Binding's pass (MIR, R7-M38's after-pass rule, PLAN G651 U2).
    /// Nested and AfterPass are one value, a query that opens no frame of its own; their two names are the census's reading.
    /// SubstituteType's family takes no site: its refusal reads the running site (runningSite), the site's one carrier (BU-134, BU-161);
    /// during the pass the outermost BeginProof opens a site frame at a judgment's node where none is open (OpenQuerySite).</summary>
    internal readonly struct QuerySite
    {
        private QuerySite(Koto node) => this.Node = node;

        /// <summary>Gets a scope nested in a running proof or capability work.</summary>
        internal static QuerySite Nested => default;

        /// <summary>Gets a query after Binding's pass.</summary>
        internal static QuerySite AfterPass => default;

        /// <summary>Gets the judgment's node; null for Nested and AfterPass.</summary>
        internal Koto? Node { get; }

        /// <summary>Gets the node whose second question, once every body is bound, this judgment owes; null for a judgment asked once.</summary>
        internal Koto? Owed { get; private init; }

        /// <summary>The judgment at a node.</summary>
        /// <param name="node">The node whose judgment needs the answer.</param>
        /// <returns>The site at the node.</returns>
        public static implicit operator QuerySite(Koto node) => new(node);

        /// <summary>SPEC 8.3.3, 15.3.6 (PLAN G2331): the judgment at a node that hands over what it owes, and so alone may take an answer by the
        /// bounds a `var` region has so far (SolvedStatic). `owed` is judged again once every body is bound: a selection's use, by its winner's
        /// obligation (CheckCallObligation, JudgeErasedOwned) and each clause that dropped a candidate (OweRefutations); an erased
        /// callable (JudgeErasedOwned); an operator, by its requirement's call; a conditional Property, by its accessor's; a Place or a capture that is Copied, by its acquisition (CheckTransfers, JudgeCopiedCaptures).</summary>
        /// <param name="node">The node whose judgment needs the answer.</param>
        /// <param name="owed">The node judged again.</param>
        /// <returns>The site at the node.</returns>
        internal static QuerySite Owing(Koto node, Koto owed) => new(node) { Owed = owed };
    }

    // R7-E5 rest-0 (F's E5-10 Q1, Q2): a rest, one Cause fact of a node's rest row: the input the node rests on, as its Koto (dev's range
    // stored it so; a FactSite is formed only where a record is written, ProblemFact's own conversion, so a Work pass of a valid program
    // numbers no node and writes no frozen table), and its role (RestRole).
    private readonly struct RestCause(Koto input, RestRole role)
    {
        internal Koto Input { get; } = input;

        internal RestRole Role { get; } = role;
    }

    // R7-N5 E (DECISIONS BU-220 as R7-N5 B2a-2 and B4 amend it; R7-E5 rest-0 re-types it): the Prerequisites family's one accessor, a
    // node's rest row in restStore (Count 0: none). Work: the running pass's dependence store, read by its checks and its publication only,
    // released at the freeze (on dev the program pass's ResetPass emptied the library pass's rows before any reader ran). The recorder
    // decides the store (RecordedFact, SetRecordedFact), so a node of a module the running pass does not bind, which CompleteDependent
    // rests, keeps its row in the pass's foreign columns at its entry, never in a frozen table. Rest writes it and ClearRests removes it.
    private readonly struct RestRows(Binding binding)
    {
        internal static ref StampedColumn<(int Start, int Count), PassCounter> Family(ref NodeColumns columns) => ref columns.Prerequisites;

        internal (int Start, int Count) this[Koto node]
        {
            get => binding.RecordedFact(node, Family);
            set => binding.SetRecordedFact(node, Family, value);
        }
    }

    // R7-N5 E: the PrerequisiteVisits family's one accessor, the two publication walks' visited set (RestsOnRecoveryOrLimit's
    // ReachesRecoveryOrLimit, also run by the constraint family's recorder for a failing record's frame reads, ConstraintInputs;
    // AddPrerequisiteKeys), a walk's scratch: written and read only inside one walk, empty again at its end. Work (DECISIONS BU-220 as
    // R7-N5 B6b and D-986 amend it): a row carries the walk's number (prerequisiteWalk), a row of another walk absent, so Clear is the
    // number's advance (NextQuery), never a walk over the rows; released at the freeze. Stored by the recorder's decision, as
    // RestRows. Premise: a walk meets a node of a module the pass does not bind only where the pass made its entry (a cause it
    // failed or rested), so a mark is that entry's row; the whole suite counts no mark that made an entry (R7-N5 E's probe, C2). A mark
    // at such a node without an entry would make its entry with the node's own state and failure, which CountStates counts with
    // Before equal to State and CollectIssue skips (no failure): count-neutral, and every read through it the node's own.
    private readonly struct PrerequisiteVisitRows(Binding binding)
    {
        internal static ref StampedColumn<uint, PassCounter> Family(ref NodeColumns columns) => ref columns.PrerequisiteVisits;

        // HashSet.Add's answer: false when this walk visited the node already. One slot of the recorder's (RecordedSlot) is read and
        // written, so a visit makes one store decision, as HashSet.Add made one hash lookup.
        internal bool Add(Koto node)
        {
            ref var mark = ref binding.RecordedSlot(node, Family);
            if (mark == binding.prerequisiteWalk)
            {
                return false;
            }

            mark = binding.prerequisiteWalk;
            return true;
        }

        // Ends the walk: the next walk's number makes every row this one wrote absent.
        internal void Clear() => binding.prerequisiteWalk = NextQuery(binding.prerequisiteWalk);
    }
}
