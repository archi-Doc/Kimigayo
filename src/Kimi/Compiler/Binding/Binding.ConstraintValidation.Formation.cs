// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// A Type's formation in a scope (SPEC 8.3, 15.6.1; DECISIONS BU-19, BU-55, R4-M163, PLAN G464), a part of constraint validation.
// - Responsibility: the per-use walk over one per-part step, and a callee's declared signature's verdict. The step (BeginTypeFormation,
//   EndTypeFormation) judges a part's declaration context, its Origin clauses and a constructed part's clauses with every enclosing
//   container's under its arguments. The per-use walk (CheckTypeConstraints) judges an instantiated Type, entering every component but
//   a Function Type's, at any depth (SPEC 15.6.1, 15.3.4: a nested signature). The declared signature's verdict (FormSignature, kept by
//   SignatureVerdictOf as the declaration query SignatureVerdict; R7-C2 b3) judges nothing of its own: it meets its written parts'
//   occurrence judgments (JudgeOccurrence), their declaration contexts (OperandContexts) and the rows no occurrence judges yet
//   (DeclaredRows). An instance's evidence (InstanceFormation, SPEC 8.6.3) reads the step alone: its declaration's Constraints at its
//   arguments.
// - Inputs: a Type and the scope whose premises apply; the declaration contexts, Origin declarations and constraint clauses bound so far.
// - Outputs: the proof, combined as P < U < L < R < E, with the cause it rests on read into the enclosing proof scope; in the per-use
//   walk, also the clause fact at the part's verdict, handed on as a clause list hands its own (LeaveClause; PLAN G354 (2)).
// - Invariants: the step runs in this order: the declaration context, the Origin clauses, the walk's components, the clauses; the walk
//   then closes the part's proof scope; each distinct part with components is decided once per query; a per-use walk call made while
//   a per-use walk of the same scope runs (a conformance's instance formation inside a part's clauses) first reads a part that walk
//   has decided on settled verdicts alone (no dependence on an open obligation, EndAnswer, no provisional read, ProvisionalReads, and
//   no part read that was not), which holds at the call's deeper obligation, and stores nothing in that walk's query, so the walk is
//   linear in the distinct parts however deep its instances nest, and an answer formed while an obligation or a capability request is
//   pending is never read past it. A cached part and a computed one leave the same facts.
// - Prohibitions: no record and no failure is written here; a nested signature's result is judged where it is written
//   (FormNestedResult, R4-M162) and its inputs at its calls (RequireInputPremises, R4-M137), never by the walk or the verdict; the
//   verdict re-judges no clause an occurrence's judgment publishes.
public sealed partial class Binding
{
    // CheckTypeConstraints' proofs of a Type's parts in one query, each with the cause it rests on (DECISIONS BU-55), the clause fact it
    // hands on (G354 (2)) and whether its computation read only settled verdicts (a nested per-use call's condition): its proof
    // depends on no obligation open before it began (EndAnswer, R1.1: a decided proof holds whatever the obligation settles to), and
    // neither ProvisionalReads nor unsettledReads grew over it. Settled goes with ProvisionalReads (removal: R7-C2e2 e2-5b, the answer's
    // Completion).
    private readonly TypeMemo<BoundType, (ConstraintProof Proof, ICheckCause? Cause, CallableUnknown? Fact, ClauseFact? Clause, bool Settled)> formedParts = new();

    // The walks the SignatureVerdict row ran in this pass.
    private int signatureWalks;

    /// <summary>Gets the walks the SignatureVerdict row ran in the latest pass, which a scaling check reads.</summary>
    internal int SignatureWalkWork => this.signatureWalks;

    // The innermost per-use walk running: its scope and query (no scope outside every per-use walk).
    private (BindingScope? Scope, uint Query) openFormation;

    // The reads of a part not decided on settled verdicts, and FailedPart's reads of an occurrence judgment with no verdict yet (held, or
    // Unresolved): a computation that read one rests on a provisional verdict through it. A FailedPart read inside a per-use walk also
    // leaves that walk's part unsettled, which only forms it again (conservative). Temporary with Settled and ProvisionalReads;
    // removal: R7-C2e2 e2-5b (a part's Completion meets its parts').
    private int unsettledReads;

    // SPEC 8.3.3 (DECISIONS BU-120's S1-r2 line; R7-C2 b3): before the gate (contractHeadersReady, set by ValidateConformances),
    // ResolveConformance answers Unknown for every conformance, so no answer judged then is a verdict: a signature's is formed and not
    // kept (SignatureVerdictOf), and an occurrence's Unknown is held (JudgeOccurrence). Temporary with unsettledReads;
    // removal: R7-C2e2 e2-5b (a declaration state that carries its Completion).
    private bool VerdictsNotReady => !this.contractHeadersReady;

    // SPEC 8.15.1 (PLAN G375, R7-C2 b3): a callee's declared signature's verdict, read through SignatureVerdictOf: its proof; the parts
    // whose own written Type is the failed occurrence (RefutedParts, as bits: its input i at bit i, its result at the parameter count;
    // none unless Refuted); and the written Type node of its first part (the result, then the inputs) whose proof is not Proven.
    internal readonly record struct SignatureVerdict(ConstraintProof Proof, ulong RefutedParts, Koto? FailedPart);

    // Whether part `part` is in a set RefutedSignatureParts gave; a part past bit 63 is in none, so it is compared as written.
    private static bool RefutedPart(ulong parts, int part) => (uint)part < 64 && (parts & (1UL << part)) != 0;

    // The container whose clauses a constructed part's formation judges under its arguments, or null.
    private static DeclarationContainerKoto? FormedContainer(BoundType type)
        => type is { Kind: BoundTypeKind.Constructed or BoundTypeKind.Dictionary, Symbol.Declaration: DeclarationContainerKoto container } &&
            (type.Kind != BoundTypeKind.Dictionary || type.Components.Count != 0) ? container : null;

    // The per-use walk over an instantiated Type. A part's proof and the cause it rests on depend on the part alone in one query (its
    // scope fixed), so each distinct part is proven once (FormedPart). A call made while a per-use walk of the same scope runs (a
    // part's clause proving a conformance, whose evidence rests on the instance's formation: InstanceFormation) reads a part that walk
    // has decided, so a nested instance is not formed again per enclosing level. It runs inside a clause's proof, at a deeper obligation
    // than the walk's, so it reads only a part decided on settled verdicts (an assumption or a re-entry read holds only at the depth it
    // was read at), and it stores nothing in that walk's query: what it computes there may rest on provisional verdicts and is decided in
    // a query of its own, which ends with it.
    private ConstraintProof CheckTypeConstraints(BoundType type, BindingScope scope, QuerySite site)
    {
        if (ReferenceEquals(this.openFormation.Scope, scope) && this.formedParts.TryGet(type, this.openFormation.Query, out var decided) && decided.Settled)
        {
            this.BeginProof(site);
            return this.ReadPart(decided);
        }

        var outer = this.openFormation;
        var query = this.formedParts.Begin(this.storageVersion);
        this.openFormation = (scope, query);
        try
        {
            return this.CheckTypeConstraints(type, scope, query, site);
        }
        finally
        {
            this.formedParts.End(query);
            this.openFormation = outer;
        }
    }

    private ConstraintProof CheckTypeConstraints(BoundType type, BindingScope scope, uint query, QuerySite site)
    {
        if (this.BeginTypeFormation(type, scope, site) is not { } proof)
        {
            return ConstraintProof.Error;
        }

        // SPEC 15.6.1, 15.3.4 (PLAN G464): a Function Type is a nested signature, whose inputs are its premises, proven at its calls
        // (RequireInputPremises), and whose result is formed where it is written (FormNestedResult, R4-M162); no use forms either.
        for (var i = 0; type.Kind != BoundTypeKind.Function && i < type.Components.Count; i++)
        {
            proof = CombineProof(proof, this.FormedPart(type.Components[i], scope, query), true);
        }

        // G354 (2): a Type's formation is one judgment, which hands its clause lists' fact at its verdict on to its enclosing scope.
        proof = this.EndTypeFormation(type, scope, proof);
        var clause = this.ProofClause(proof);
        var verdict = this.EndProof(proof);
        this.LeaveClause(clause, proof);
        return verdict;
    }

    // The step's opening: a part whose declaration context failed is Error with no component entered (null); otherwise its proof scope
    // opens with its unresolved declaration context and its Origin clauses; `site` is the walk's (a part's: Nested).
    private ConstraintProof? BeginTypeFormation(BoundType type, BindingScope scope, QuerySite site)
    {
        if (type.Symbol is { } symbol && this.InvalidDeclarationContext(symbol.Declaration))
        {
            return null;
        }

        this.BeginProof(site);
        var proof = type.Symbol is { } declaration && UnresolvedTypeDeclarationContext(declaration.Declaration) ?
            ConstraintProof.Unknown : ConstraintProof.Proven;

        // A temporary second judge of a declaration's written Type, beside the declaration judge's roots (ValidateOriginRelations): a
        // pass-level validator forming it in its container's or an accessor's scope (a base, a Property Type's or an enum Case's
        // projection, an accessor's circular proof of its Field's Type). Removal condition: R7-E5 or G491 D1's owner decision, whichever
        // comes first; this part then judges only a Type with no written occurrence (PLAN G1459).
        return CombineProof(proof, this.CheckTypeOriginRelations(type, scope.Owner), true);
    }

    // The step's closing judgment, after the walk's components: a constructed part's clauses and every enclosing container's under its
    // arguments; the walk then closes the part's proof scope.
    private ConstraintProof EndTypeFormation(BoundType type, BindingScope scope, ConstraintProof proof)
        => FormedContainer(type) is { } container ? this.ContainerClauses(type, container, scope, proof) : proof;

    // The clauses of `from` and of every container enclosing it, under constructed part `type`'s arguments (its container's substitution).
    private ConstraintProof ContainerClauses(BoundType type, DeclarationContainerKoto from, BindingScope scope, ConstraintProof proof)
    {
        var container = (DeclarationContainerKoto)type.Symbol!.Declaration;
        for (var parent = from; parent is not null && !parent.IsRoot; parent = parent.Parent as DeclarationContainerKoto)
        {
            proof = CombineProof(proof, this.CheckConstraints(parent.ConstraintNodes, new CallSubstitution(container, (BoundType[])type.Components, origins: (BoundOrigin[])type.OriginArguments), scope, QuerySite.Nested), true);
        }

        return proof;
    }

    // A component's formation (CheckTypeConstraints), each distinct one with components proven once per query: its proof and the cause it
    // rests on are read again into its own proof scope (ReadVerdict) where it recurs, as EndProof reads a recomputation; a leaf is cheaper
    // to prove again than to record.
    private ConstraintProof FormedPart(BoundType part, BindingScope scope, uint query)
    {
        if (part.Components.Count == 0)
        {
            return this.CheckTypeConstraints(part, scope, query, QuerySite.Nested);
        }

        this.BeginProof(QuerySite.Nested);
        if (!this.formedParts.TryGet(part, query, out var known))
        {
            var (mark, reads) = (this.BeginAnswer(), this.ProvisionalReads + this.unsettledReads);
            var proof = this.CheckTypeConstraints(part, scope, query, QuerySite.Nested);
            var settled = !this.EndAnswer(mark, proof) && this.ProvisionalReads + this.unsettledReads == reads;
            known = (proof, this.ProofCause(proof), this.ProofFact(proof), this.ProofClause(proof), settled);
            this.formedParts.Set(part, query, known);
        }

        return this.ReadPart(known);
    }

    // A decided part read into the proof scope its reader opened: a cached formation and a computed one leave the same facts.
    private ConstraintProof ReadPart(in (ConstraintProof Proof, ICheckCause? Cause, CallableUnknown? Fact, ClauseFact? Clause, bool Settled) known)
    {
        this.unsettledReads += known.Settled ? 0 : 1;
        var verdict = this.EndProof(this.ReadVerdict(known.Proof, known.Cause, known.Fact));
        this.LeaveClause(known.Clause, known.Proof);
        return verdict;
    }

    // SignatureVerdict's one accessor (R7-C2 b3; PLAN G375): a callee's declared signature's verdict (FormSignature), at a call's
    // candidate evaluation and a function reference, the declaration query DeclQueryKind.SignatureVerdict, one answer in the pass. The
    // keep, its output's one writer: Proven is Done with no row; a Refuted or Error answer fails the query, its verdict kept in
    // NodeColumns.SignatureVerdicts at the function's SyntaxId, so a re-read returns the same verdict and its readers rest on its
    // FailedPart; an Unknown is abandoned and formed again at the next demand. A demand before the gate (VerdictsNotReady; DECISIONS
    // BU-120's line, PLAN G949 S1-r2) forms the signature without entering the row, so no Running state is set and no Done is read
    // before the gate, for every subject, and it counts as a walk.
    private SignatureVerdict SignatureVerdictOf(FunctionKoto function, QuerySite site)
    {
        var symbol = this.VerdictsNotReady ? null : function.BoundSymbol!;
        switch (symbol is null ? DeclState.NotStarted : this.BeginQuery(symbol, DeclQueryKind.SignatureVerdict))
        {
            case DeclState.Done:
                this.BeginProof(site); // A kept answer and a computed one leave the same facts: outside every scope, the frame drops untaken ones.
                return new(this.EndProof(ConstraintProof.Proven), 0, null);
            case DeclState.Error:
                var kept = HirTables.Of(function).Families.SignatureVerdicts.Get(function.SyntaxId, this);
                if (kept.Proof is not (ConstraintProof.Refuted or ConstraintProof.Error))
                {
                    throw new InvalidOperationException("A failed SignatureVerdict keeps its verdict while its state reads Error (InternalInvariant; R7-C2 b3).");
                }

                this.BeginProof(site); // As Done's.
                return kept with { Proof = this.EndProof(kept.Proof) };
            case DeclState.Running:
                return new(ConstraintProof.Unknown, 0, null); // SPEC 8.3.3: a revisited obligation supplies no evidence.
        }

        // A frozen library verdict (PLAN G949 S1-1; G949 ruling 187 (c)) is read, never written: Done answered above, and one the freeze
        // left not Done is final too, so its use forms the signature in its own scope (PLAN G375's per-use form) and completes nothing.
        this.signatureWalks++;
        var verdict = this.FormSignature(function, site);
        if (symbol is null || symbol.QueriesFrozen)
        {
            return verdict;
        }

        switch (verdict.Proof)
        {
            case ConstraintProof.Proven:
                this.CompleteQuery(symbol, DeclQueryKind.SignatureVerdict);
                break;
            case ConstraintProof.Refuted or ConstraintProof.Error:
                this.FailQuery(symbol, DeclQueryKind.SignatureVerdict);
                HirTables.Of(function).Families.SignatureVerdicts.Ref(function.SyntaxId, this) = verdict;
                break;
            case ConstraintProof.Unknown:
                this.AbandonQuery(symbol, DeclQueryKind.SignatureVerdict);
                break;
        }

        return verdict;
    }

    // PLAN G949 S1-e: every library function's SignatureVerdict, formed by the last declaration step, after the gate (contractHeadersReady,
    // set by ValidateConformances), each in its own proof frame as a call's trial forms it (Solution). A Proven one is kept (Done), so a
    // program's use reads it and computes nothing; any other answer is kept or abandoned, as at a use. The library's are all Proven in a
    // Final pass (KimiLibraryShapeTest), so the library keeps no failed verdict. An accessor's execution function, made by the step before, is no node here and is not formed.
    private void FormLibrarySignatures()
    {
        var library = this.Library.Kotonoha;
        for (var i = 0; i < this.nodes.Count; i++)
        {
            if (this.nodes[i] is FunctionKoto function && ReferenceEquals(function.CodeContext?.Kotonoha, library) &&
                function.BoundSymbol is { Kind: BindingSymbolKind.Function } symbol && ReferenceEquals(symbol.Declaration, function))
            {
                this.BeginProof(function);
                this.EndProof(this.SignatureVerdictOf(function, QuerySite.Nested).Proof);
            }
        }
    }

    // SPEC 8.15.1 para 2 (PLAN G375, R7-C2 b3): a callee's declared signature's verdict in its own scope, the meet of its written parts
    // (the result, then the inputs). Its FailedPart is the first failed node a part reads; its RefutedParts, a Refuted verdict's parts
    // whose own root occurrence's judgment is Refuted.
    private SignatureVerdict FormSignature(FunctionKoto function, QuerySite site)
    {
        // The callee's own declaration check, not part of typing a header that calls it (SPEC 11.6, 15.3.5): its requests walk nothing.
        var inferring = this.inferringHeader;
        this.inferringHeader = false;
        var scope = this.scopes[function];
        var verdict = this.SignaturePart(new(ConstraintProof.Proven, 0, null), function.ReturnType, function.BoundSymbol?.Type, function.Parameters.Count, scope, site);
        for (var i = 0; i < function.Parameters.Count; i++)
        {
            // A parameter that parse recovery left with no Type (FunctionKoto) forms no part: its syntax record stands alone.
            if (function.Parameters[i].Type is { } written)
            {
                verdict = this.SignaturePart(verdict, written, written.BoundType, i, scope, site);
            }
        }

        this.inferringHeader = inferring;
        return verdict.Proof == ConstraintProof.Refuted ? verdict : verdict with { RefutedParts = 0 };
    }

    // `verdict` met with written part `written` (its Type `type`, none: Unknown; bit `part`), the meet of three rows (DECISIONS R4-M163:
    // none enters a Function Type part, a nested signature):
    // - R1, its written occurrences' judgments (FailedDeclaredPart, its occurrence's row: FailedJudgment; the part's bit when its root's
    //   own judgment is Refuted), a read with no verdict yet (unsettledReads) Unknown;
    // - R2, its parts' declaration contexts (OperandContexts): a failed one Error, resting on its record (InvalidOperandContext), one not
    //   yet resolved Unknown;
    // - the rows no occurrence judges yet (DeclaredRows).
    private SignatureVerdict SignaturePart(SignatureVerdict verdict, Koto? written, BoundType? type, int part, BindingScope scope, QuerySite site)
    {
        var (judged, failed) = (ConstraintProof.Proven, (Koto?)null);
        if (written is not null)
        {
            var reads = this.unsettledReads;
            failed = this.FailedDeclaredPart(written);
            judged = failed is not null ? this.FailedJudgment(failed, written) : this.unsettledReads != reads ? ConstraintProof.Unknown : ConstraintProof.Proven;
        }

        var (formed, inherited) = (ConstraintProof.Unknown, ConstraintProof.Proven);
        if (type is not null)
        {
            this.BeginProof(site);
            var (invalid, unresolved) = this.OperandContexts(type);
            failed ??= invalid ? this.InvalidOperandContext(type) : null;
            (var rows, inherited) = this.DeclaredRows(type, scope);
            formed = this.EndProof(invalid ? ConstraintProof.Error : CombineProof(unresolved ? ConstraintProof.Unknown : ConstraintProof.Proven, rows, true));
        }

        var proof = CombineProof(judged, formed, true);
        var refuted = written is not null && (this.judgedOccurrences[written] is { Proof: ConstraintProof.Refuted } || inherited == ConstraintProof.Refuted) && (uint)part < 64 ? 1UL << part : 0;
        return new(CombineProof(verdict.Proof, proof, true), verdict.RefutedParts | refuted, verdict.FailedPart ?? (proof == ConstraintProof.Proven ? null : failed));
    }

    // R1's walk over written part `type` (DECISIONS R4-M163): FailedPart's walk (FailedNode at each written Type node), entering no
    // Function Type at any depth, the root included.
    private Koto? FailedDeclaredPart(Koto type)
    {
        if (type.BoundType is { Kind: BoundTypeKind.Function })
        {
            return null;
        }

        if (this.FailedNode(type) is { } own)
        {
            return own;
        }

        for (var i = 0; i < type.TypeComponentCount; i++)
        {
            if (type.TypeComponent(i) is var component && IsWrittenType(component) && this.FailedDeclaredPart(component) is { } failed)
            {
                return failed;
            }
        }

        return null;
    }

    // R1's Proof of a failed part (d3 Q-2): the judgment of the occurrence FailedPart failed at, the first standing row that is not Proven
    // from its node (the occurrence's Type node or the part that node rests on) up to the part's root `written`, where the outermost
    // layer of an occurrence holds its row (JudgedOccurrence); none, as at a node with no BoundType, is Unknown.
    private ConstraintProof FailedJudgment(Koto failed, Koto written)
    {
        ConstraintProof? found = null;
        for (Koto? node = failed; node is not null; node = node.Parent)
        {
            found ??= this.judgedOccurrences[node] is { Proof: not ConstraintProof.Proven and var proof } ? (ConstraintProof?)proof : null;
            if (ReferenceEquals(node, written))
            {
                return found ?? ConstraintProof.Unknown;
            }
        }

        return ConstraintProof.Unknown;
    }

    // The rows of a signature part's Type that no occurrence's judgment publishes yet, at every part but a Function Type's components
    // (R4-M163), each distinct part once (DECISIONS BU-19): its declared Origin relations (R3, BeginTypeFormation's temporary second
    // judge, Proven or Unknown, so it alone fails nothing; removal: R7-E5 or G491 D1's owner decision, with that judge), and the clauses
    // of the containers enclosing a constructed part's own under its arguments (an inherited path, SPEC 9.7.1: `Derived.Node` is
    // `Base<string>.Node`, whose qualifier `Derived` is no occurrence of `Base<string>`). Its Inherited is the root's own container row,
    // a row of the part's own written Type (RefutedParts).
    private (ConstraintProof Proof, ConstraintProof Inherited) DeclaredRows(BoundType type, BindingScope scope)
    {
        var query = this.visitedParts.Begin(this.storageVersion);
        try
        {
            return (this.DeclaredRows(type, scope, query, out var inherited), inherited);
        }
        finally
        {
            this.visitedParts.End(query);
        }
    }

    private ConstraintProof DeclaredRows(BoundType type, BindingScope scope, uint query, out ConstraintProof inherited)
    {
        var proof = this.CheckTypeOriginRelations(type, scope.Owner) == ConstraintProof.Proven ? ConstraintProof.Proven : ConstraintProof.Unknown;
        inherited = FormedContainer(type) is { Parent: DeclarationContainerKoto enclosing } ? this.ContainerClauses(type, enclosing, scope, ConstraintProof.Proven) : ConstraintProof.Proven;
        proof = CombineProof(proof, inherited, true);
        for (var i = 0; type.Kind != BoundTypeKind.Function && i < type.Components.Count; i++)
        {
            if (this.FirstVisit(type.Components[i], query))
            {
                proof = CombineProof(proof, this.DeclaredRows(type.Components[i], scope, query, out _), true);
            }
        }

        return proof;
    }

    // SPEC 23.1.2 (DECISIONS Q13 rule W): the parts of a callee's declared signature whose own written Type is the failed occurrence
    // (SignatureVerdict.RefutedParts). Only a reader that reads the verdict itself takes them as the wildcards of its comparison against
    // a required Function Type (a function-group reference: ContractFits, InferReferenceSlots); every other comparison takes none. An
    // Error verdict gives none: an Error part that misfits leaves the candidate inapplicable, and its record is as without the rule. The
    // question is no proof: it runs in a scope of its own, opening no site frame (Nested), whose reads, an Error's cause among them, it
    // drops; a Proven verdict is the kept query, so a valid callee walks nothing.
    private ulong RefutedSignatureParts(FunctionKoto function)
    {
        this.BeginProof(QuerySite.Nested);
        var parts = this.SignatureVerdictOf(function, QuerySite.Nested).RefutedParts;
        this.EndProof(ConstraintProof.Proven);
        return parts;
    }
}
