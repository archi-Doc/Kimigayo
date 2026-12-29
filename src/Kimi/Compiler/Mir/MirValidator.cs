// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Owns structural and Type validation of producer-owned MIR in every configuration.
// Input: MIR bodies, their program and published Type facts. Output: located invariant findings, and each body's verdict
// (MirBody.HasFinding: whether a finding is located in it), which only the validator writes (DECISIONS R5-M183).
// Every IR invariant is checked here; a broken producer contract is InternalInvariant_Kd.
// Must not repair broken IR, recover silently or leave consumers to revalidate it; no consumer reads a body with a finding.

#pragma warning disable SA1402 // The validator's rules and findings belong to it.

namespace Kimi.Compiler.Mir;

/// <summary>The rule a validator finding breaks.</summary>
internal enum MirViolation : byte
{
    UnknownKind, // A statement, rvalue, terminator, operand, projection, callee, intrinsic, local or borrow kind without a row.
    NoBlocks,
    Unterminated,
    StatementRange,
    TargetRange, // A successor, case range, check target, MustNotComplete block or guessed-site range out of range; a MustNotComplete end with a
    // check or not Unreachable.
    CheckTarget, // A check target on a terminator other than Goto, a Call without a target and Unreachable.
    Unreachable, // A block that neither runtime nor check edges reach from the entry.
    Entry, // An edge into a region, the body or an Inlined scope's locations, elsewhere than its first location, or from it into that block.
    Diverged, // A read, move or borrow, where runtime edges reach, of a Temp whose only writes are diverging Calls' destinations (G131).
    NeverWrite, // A Temp of Type Never written by other than an unadapted Copy or Move of a Never Place, an Opaque value or a diverging Call.
    Local, // Local 0 is not the Return local, an Arg local does not directly follow it, or a Result local is no Temp of local 0's Type
    // or is read other than by the whole Move into _0 that delivers it (R4-M132); _0 or an Arg of no Type other than exactly where
    // Binding failed its signature slot, a receiver of no Type, a slot of no Type accessed other than whole as no reader judges its Type
    // (PLAN G1073), or a Field step of no Type other than written (PLAN G1184).
    Scope, // A scope that its outer scope does not precede, or a source outside the scopes.
    StorageLocal, // StorageLive of a Place other than a Var or Temp local, or StorageDead of one other than a Var, Temp or Arg local.
    EndBorrowLocal, // EndBorrow of a Place other than a reference local.
    Place, // A root or a projection chain out of range.
    Projection, // A projection its base Type does not admit, or a chain out of order.
    Const, // A constant id out of range, or an Integer constant Holds rejects: of a Type outside its family or not a value of it (G620, G644);
    // or a Length constant not of isize, of a closed term or of a slot or Type parameter outside the body's generic scope (SPEC 4.4.1).
    Binder, // A PairAcquire of a binder out of range or other than its Place's pair layer, or a case count outside 1 to PairBinder.CaseBound.
    OperandRange,
    Arity, // An rvalue's or a Call's operands disagree with its kind, its Type or its callee.
    Callee, // A Fn, Requirement or Virtual callee without its function, a Value one without its signature, a misdeclared or diverging intrinsic;
    // over the program, a default template's call or a created Closure without its body (G191).
    Discriminant, // A Discriminant of a Place that is not an enum.
    Len, // A Len of a Place that is not a sequence.
    Opaque, // An Opaque site or root out of range, or Opaque sites without an Opaque value.
    Type, // An rvalue, an aggregate's operand, a call's argument or result, or _0 at a Return that disagrees with the Type it goes to; a
    // testRecordValue's value other than a Scalar.
    Operation, // An operator's, a Cast's, a SwitchInt's or an Adapt's operand, a Ref's Type or an Adapt's case operation, that its kind does not admit;
    // an exclusive borrow of a raw Place whose Type names its raw anchor in the shared mode (SPEC 5.2.2);
    // a PairAcquire other than the operand of a Use assigned to a local's whole Place with the Uniq or TwoPhaseUniq it marks (A3 E13 (4)), a
    // marked Use of another operand, a function item constant other than the operand of an Assign's Use, the collector's site (G154), a
    // constant record other than an input of a Fn call that keeps nothing of it (ConstantRecords), or a Copy, other than a case site's
    // operand, of a Type that is Copy under no premise (BU-88); a Places attribute other than on a Fn
    // Call each of whose operands is a Move of a whole Temp, the first the construction's exclusive borrow formed in its block (PLAN G442).
    Unpublished, // A Copy of a Type that premises decide and no node of the body Copies (TyCtxt.Copied; BU-88): Binding decided no such Copy, or its
    // view misses the source. Not a case site's operand, nor one of a built-in integer operation or in an inline default copy.
    StaticSlot, // A staticEnsure's operand other than an Integer constant indexing the body's statics, which MirProgram.StaticInit decodes (F10),
    // or, over the program, its static without a StaticInit body (G191); or a static's slot without its container's occurrence, or with
    // another's (Tables; SPEC 22.4.4).
    Unensured, // A static root of a Place a location accesses, other than an Opaque site's, that no staticEnsure of the body names, or, where a
    // runtime edge reaches the access, that a staticEnsure does not precede on every runtime path from the entry (G191 rule (3)).
    SharedPath, // A projected Place written, destroyed in place or acquired exclusively (a Ref Uniq or TwoPhaseUniq, a PairAcquire in its
    // binder's exclusive case, an Adapt's exclusive borrow under a view) past a shared layer (MirTypes.IsSharedLayer) after its last raw
    // Deref; a default template's slot step is the slot itself, and an inline default copy is its template's check (W1 rule 1).
}

/// <summary>A validator finding: its rule and the syntax of its statement, terminator or local, else the body's. The build reports it
/// as <c>InternalInvariant_Kd</c>.</summary>
/// <param name="Rule">The rule.</param>
/// <param name="Subject">The syntax.</param>
internal readonly record struct MirFinding(MirViolation Rule, SourceRef Subject);

/// <summary>The one structural verifier of MIR (plan 14-5): a body's structure, locals, projections against their base Types, operands
/// (a Copy's Type Copy by Binding's published decisions, but a case site's, DECISIONS BU-88), rvalues and arities, the Types values flow between
/// (<see cref="MirTypes.Agree"/>, modulo Origins), each Adapt under every Semantics case view (<see cref="MirCases"/>), the blocks that
/// read a Temp only diverging Calls write (G131), where each region, the body or a default's copy, is
/// entered (DECISIONS R5-M90), the statics its Places access, each ensured before it on every runtime path (G191), and the shared layers
/// a write, an in-place destruction or an exclusive acquisition passes (W1 rule 1); and over a program, the initializer each
/// staticEnsure names and the body each default template's call and each created Closure names (G191), before any analysis reads it.
/// It keeps its scratch, so a warm run allocates nothing.</summary>
/// <remarks>An intrinsic's operands are checked by its row's arity (its declaration's parameters come first, a fact of the table,
/// MirValidatorTest), staticEnsure's also as its static's slot (DECISIONS R5-M71) and testRecordValue's recorded value as a Scalar, a Value
/// callee's against its Type's signature where that Type is a Function Type, else by its declared signature's arity only. An owning interpolation's
/// hint is a store of its writer's Field, an Assign checked by its Type. A write, an in-place destruction or an exclusive acquisition passes
/// no shared layer; a Move is A1's (DECISIONS R5-M123, R5-M139).</remarks>
/// <param name="types">The Type context of the bodies, which interns their case Types.</param>
internal sealed partial class MirValidator(TyCtxt types)
{
    private readonly MirCases cases = new(types);
    private readonly List<(MirRvalue Site, SourceInfo Source, int Block)> caseSites = []; // The body's case sites, its Adapts and PairAcquire Uses (Views).
    private readonly MirReach reach = new();
    private byte[] writes = []; // Per local, its writes' kinds.
    private ulong[] blockViews = []; // In a body with a case branch, per block the views whose walk reaches it (Views).

    /// <summary>Validates a body and sets its verdict (<see cref="MirBody.HasFinding"/>): whether it added a finding.</summary>
    /// <param name="body">The body.</param>
    /// <param name="findings">The caller's list the findings are added to.</param>
    internal void Validate(MirBody body, List<MirFinding> findings)
    {
        var count = findings.Count;
        if (MirCases.Count(body) is < 1 or > PairBinder.CaseBound)
        {
            findings.Add(new(MirViolation.Binder, body.Source)); // Binding publishes no part of a definition beyond the bound or with no case.
            body.HasFinding = findings.Count > count;
            return; // Nor are its views resolved.
        }

        if (this.writes.Length < body.Locals.Length)
        {
            this.writes = new byte[Math.Max(body.Locals.Length, this.writes.Length * 2)];
        }

        Array.Clear(this.writes, 0, body.Locals.Length);
        this.caseSites.Clear();
        this.accesses.Clear();
        var checker = new Checker(body, findings, this.Unknown(body), this.Ensured(body), this.accesses, this.caseSites, this.writes, types);
        if (!checker.Tables())
        {
            body.HasFinding = findings.Count > count;
            return; // A chain or site out of order or range cannot be walked.
        }

        var blocks = body.Blocks;
        var walked = blocks.Length > 0;
        if (!walked)
        {
            checker.Report(MirViolation.NoBlocks);
        }

        for (var block = 0; block < blocks.Length; block++)
        {
            walked &= checker.Block(block);
        }

        checker.Finish();
        var reached = walked && body.CaseSwitches > 0 ? this.BlockViews(body) : null; // Successors in range only.
        checker.Views(this.cases, reached);
        if (walked)
        {
            checker.Receivers(this.cases, reached);
            this.Diverged(body, findings);
            this.Reach(body, findings);
            this.Unensured(body, findings);
        }

        if (walked && !checker.Unscoped)
        {
            this.Entries(body, findings); // It walks the scope table and each location's scope.
        }

        body.HasFinding = findings.Count > count;
    }

    // The checks of one body: tables first, then each location before MirUses walks it, and the visitor's checks of what it reports; it
    // records each local's writes.
    // R7 plan Z23 (SPEC 8.14): per block of a body with a case branch, the views whose walk from the entry, every edge followed, reaches
    // it (MirReach under the view): one walk per view, so a case site is checked in the views that reach it at a cost linear in the body.
    private ulong[] BlockViews(MirBody body)
    {
        if (this.blockViews.Length < body.Blocks.Length)
        {
            this.blockViews = new ulong[Math.Max(body.Blocks.Length, this.blockViews.Length * 2)];
        }

        Array.Clear(this.blockViews, 0, body.Blocks.Length);
        for (var view = 0L; view < MirCases.Count(body); view++)
        {
            _ = this.cases.Select(body, view);
            this.reach.Clear(body.Blocks.Length);
            this.reach.Walk(body, 0, checks: true, this.cases);
            for (var block = 0; block < body.Blocks.Length; block++)
            {
                this.blockViews[block] |= this.reach[block] ? 1UL << (int)view : 0;
            }
        }

        return this.blockViews;
    }

    private partial struct Checker(
        MirBody body,
        List<MirFinding> findings,
        bool[] unknown,
        bool[] ensured,
        List<(int Block, int Slot, SourceInfo Source)> accesses,
        List<(MirRvalue Site, SourceInfo Source, int Block)> caseSites,
        byte[] writes,
        TyCtxt types) : IMirUses
    {
        private readonly TyCtxt.CopyFacts copied = types.Copied(body.Source); // What the body's nodes Copy (BU-88).
        private SourceInfo at;
        private int atBlock; // The block of the location walked, which a static access records (MirValidator.Statics).
        private int opaqueValues;
        private bool acquires; // Whether the operands walked are a marked Use's assigned to a local's whole Place, a PairAcquire's one position.
        private bool used; // Whether the operands walked are an Assign's Use's, a function item constant's one position.
        private bool calling; // Whether they are a Call's, whose constant records it checks itself (ConstantRecords).
        private bool delivering; // Whether they are a Move's into _0's whole Place, a Result local's one read (MirValidator.Tables).
        private bool placing; // Whether they are a Use's into a destination of no Type, a write's value in transit placed (MirValidator.Tables' Bounded).
        private bool handing; // Whether they are such a Use's into a whole temp or a Field step, a transfer's result in transit (MirValidator.Tables' Bounded).
        private bool returning; // Whether they are a Return's, _0's one Move (MirValidator.Tables' Bounded).
        private bool propagating; // Whether they are an rvalue's that takes its Type from them (Propagates; MirValidator.Tables' Bounded).
        private bool byCase; // Whether they are a case site's, which its views acquire (Views), exempt from the Copy rule (BU-88).
        private bool operates; // Whether they are a BinaryOp's or a Cast's, whose abstract Type is a PrimitiveInteger's by the shape (MirTypes.Operates).

        // Gets a value indicating whether the scope table or a location's scope cannot be walked, a Scope finding; only Entries needs them.
        internal bool Unscoped { get; private set; }

        // An Opaque value exactly when the body has Opaque sites.
        internal void Finish()
        {
            this.at = default;
            if (body.HasOpaque != this.opaqueValues > 0)
            {
                this.Report(MirViolation.Opaque);
            }
        }

        internal readonly void Report(MirViolation rule) => findings.Add(new(rule, body.Subject(this.at)));

        // Whether a range of a table lies within it.
        private static bool InRange(int start, int count, int length) => start >= 0 && count >= 0 && start <= length - count;

        // False when the source lies outside the scopes.
        private bool At(in SourceInfo source)
        {
            this.at = source;
            if ((uint)source.Scope >= (uint)body.Scopes.Length)
            {
                this.Report(MirViolation.Scope);
                return false;
            }

            return true;
        }
    }
}
