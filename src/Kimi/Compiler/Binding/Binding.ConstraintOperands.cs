// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Owns the facts of a constraint's operand Types: whether a part of an operand names a declaration whose context failed (Invalid) or is not
// yet resolved (Unresolved), which a proof reads before it judges the proposition (JudgeConstraintAtom, the capability requests),
// whether a part is an associated projection (an interned constraint's HasAssociatedProjection), and the parameters and projections
// occurring in the operand Types (AbstractParts, the arithmetic direction check's seeds). Each walk visits a distinct part once per
// query (DECISIONS BU-19). Reads binding states and their retained part causes; never binds or reports.
public sealed partial class Binding
{
    // OperandContexts' answer: a part names a declaration in a failed context, one not yet resolved.
    private const int InvalidContext = 1;
    private const int UnresolvedContext = 2;

    // The running capability request's query of clearParts and the change signal at its begin (ClearQuery); a query of 0: no request.
    private (uint Query, int Signal) clearRequest;

    /// <summary>Gets the parts OperandContexts decided in this compilation, which the scaling rows read.</summary>
    internal int OperandContextWork { get; private set; }

    private static bool UnresolvedTypeDeclarationContext(Koto declaration)
    {
        for (Koto? node = declaration; node is not null; node = node.Parent)
        {
            if ((node is StructKoto or EnumKoto or ContractKoto && HirTables.State(node) == BindingState.Unresolved) ||
                (node is ContractKoto contract && HirTables.Symbol(contract) is { Contract.HasUnresolvedParents: true }))
            {
                return true;
            }
        }

        return false;
    }

    // Whether a walk's query of `table` meets a part for the first time in a state, one bit: a walk whose effect at a part depends on a
    // small state as well keeps the visits of each state apart. A leaf is cheaper to answer again than to record.
    private static bool FirstVisit(TypeMemo<BoundType, byte> table, BoundType part, uint query, byte state)
    {
        if (part.Components.Count == 0)
        {
            return true;
        }

        table.TryGet(part, query, out var met);
        if ((met & state) != 0)
        {
            return false;
        }

        table.Set(part, query, (byte)(met | state));
        return true;
    }

    private bool InvalidDeclarationContext(Koto declaration)
        => this.InvalidDeclarationContextCause(declaration) is not null;

    // The nearest enclosing declaration (or conditional conformance) that failed; a member's check in that context rests on it.
    // An independent failure can keep the signature valid; a failed declaration part still rejects that context.
    private Koto? InvalidDeclarationContextCause(Koto declaration)
        => this.FailedDeclarationContext(declaration) is { } context ? this.ReadFailedDeclaration(context) : null;

    // SPEC 23.1.2, 8.3.3: the read by which a check consults a failed declaration (or conditional conformance) that its outcome rests
    // on: the check rests on the node its failure is recorded at, whose record explains the check's outcome (IsDerived), so a check
    // reading it keeps no record of its own. A limit's record at the declaration is no failed context (RefusedAt, KeepsPremiseErrorContext:
    // a judgment reading the cut analysis refuses itself; O-639 (e) OE-200). A check that names the failed node as its cause directly
    // (CompleteDependent with the struct, FailDerived through InvalidOperandContext, VerifyConformance's failedCause, InvalidEnvironment)
    // records it in that channel, and the raw-state readers of PLAN G1026 record no cause yet.
    private Koto? ReadFailedDeclaration(Koto declaration)
    {
        var cause = this.InvalidDeclarationCause(declaration);
        if (cause is not null)
        {
            this.Consulted(cause);
            if (this.Combined)
            {
                this.ErrorFrom(cause);
            }
        }

        return cause;
    }

    // That nearest failed declaration (or conditional conformance) itself, which is Invalid (InvalidDeclarationCause).
    private Koto? FailedDeclarationContext(Koto declaration)
    {
        for (Koto? node = declaration; node is not null; node = node.Parent)
        {
            if ((node is DeclarationKoto or SyntaxFormKoto { Akind: KotoKind.ConditionalConformance }) && this.InvalidDeclarationCause(node) is not null)
            {
                return node;
            }
        }

        return null;
    }

    // The failure of the first declaration a node's own selection calls (CallPlan.Called) that failed or lies in a failed context, or
    // the declaration itself when it is left unresolved on a failure of its own (an accessor resting on a missing part).
    private Koto? InvalidCalledDeclaration(Koto node)
    {
        for (var i = 0; CallPlan.Called(this, node, i) is { } called; i++)
        {
            if ((this.InvalidDeclarationContextCause(called) ?? (HirTables.State(called) == BindingState.Unresolved && this.HasFailureCauses(called) ? called : null)) is { } cause)
            {
                return cause;
            }
        }

        return null;
    }

    // SPEC 23.1.2: whether a declaration is failed for the check reading it: Invalid, but not the declaration whose own validation step
    // runs, whatever that step recorded against it (validationStep: a self-read is no failed input). Every read of a declaration's
    // failure in a proof goes through it. Its readers (F's C2 ruling 328): InvalidDeclarationCause, the context's owner, which a leaf
    // capability's Type reads (Capabilities' ObjectPayload and Sealed: a declaration whose own failure is its premise error keeps its
    // context, SPEC 8.2.3, so k2n's own `Self is ObjectPayload` is judged); and the raw failure where a proof uses another declaration:
    // a conformance's Contract (ConformanceEvidence, ResolveConformance; uses of a failed Contract rest on its record, RecursiveContractTest's
    // `Missing is Copy` rows) and a called implementation or accessor (ProjectedReceiverProof; uses of a failed declaration rest).
    private bool DeclarationFailed(Koto declaration)
        => HirTables.State(declaration) == BindingState.Invalid && !ReferenceEquals(declaration, this.validationStep);

    private Koto? InvalidDeclarationCause(Koto declaration)
    {
        if (!this.DeclarationFailed(declaration))
        {
            return null;
        }

        return this.UnresolvedPart(declaration) ?? (KeepsSignature(declaration) || this.KeepsPremiseErrorContext(declaration) || this.RefusedAt(declaration) ? null : declaration);
    }

    // The declaration contexts a Type's parts name: whether one is in a failed context and whether one is not yet resolved, each distinct
    // part decided once per query (DECISIONS BU-19), and once per capability request for a part found clear (ClearQuery).
    private (bool Invalid, bool Unresolved) OperandContexts(BoundType type)
    {
        var query = this.visitedParts.Begin(this.storageVersion);
        try
        {
            var found = this.OperandContexts(type, query, this.ClearQuery());
            return ((found & InvalidContext) != 0, (found & UnresolvedContext) != 0);
        }
        finally
        {
            this.visitedParts.End(query);
        }
    }

    // R7-C6 a (DECISIONS BU-19 as amended): one query of clearParts spans a capability request, from the outermost request's first
    // evaluation to its settle (BeginClearParts, EndClearParts), so a chain of works whose Types share their parts walks each part once,
    // not once per work. Its fixed inputs are the declaration contexts' states, which change during a request only through the change
    // signal's writer (Invalidated: Fail, FailPremise), so a moved signal begins a new query; the request binds no declaration (the
    // engine runs after declarations are bound, capabilitiesReady) and runs inside one validation step (validationStep). Only a clear
    // answer is kept, so a failed context is read, and consulted (ReadFailedDeclaration), at every query as before. Outside a request
    // the query is 0: no part is kept. A request begun inside another ends both queries (the outer one walks on without the memo).
    private uint ClearQuery()
    {
        if (this.clearRequest.Query != 0 && this.clearRequest.Signal != this.invalidations)
        {
            this.BeginClearParts();
        }

        return this.clearRequest.Query;
    }

    // The request's query, its live one ended first: a moved signal's, or an enclosing request's (both end, as above).
    private void BeginClearParts()
    {
        this.EndClearParts();
        this.clearRequest = (this.clearParts.Begin(this.storageVersion), this.invalidations);
    }

    private void EndClearParts()
    {
        if (this.clearRequest.Query != 0)
        {
            this.clearParts.End(this.clearRequest.Query);
        }

        this.clearRequest = default;
    }

    // An atom's operand contexts: its subject's and required Type's, and its Contract's own declaration.
    private (bool Invalid, bool Unresolved) OperandContexts(BoundConstraint proposition)
    {
        var subject = proposition.Subject is { } type ? this.OperandContexts(type) : default;
        var required = proposition.RequiredType is { } requiredType ? this.OperandContexts(requiredType) : default;
        var contract = proposition.Contract?.Declaration;
        return (subject.Invalid || required.Invalid || (contract is not null && this.InvalidDeclarationContext(contract)),
            subject.Unresolved || required.Unresolved || (contract is not null && UnresolvedTypeDeclarationContext(contract)));
    }

    // Whether a requirement clause rests on a failed context: its Contract's, a required Type's or a nested clause's.
    private bool InvalidConstraintRequirement(BoundConstraint constraint)
        => (constraint.Contract is { } contract && this.InvalidDeclarationContext(contract.Declaration)) ||
        (constraint.RequiredType is { } required && this.OperandContexts(required).Invalid) ||
        (constraint.Left is { } left && this.InvalidConstraintRequirement(left)) ||
        (constraint.Right is { } right && this.InvalidConstraintRequirement(right));

    // Whether a part of a Type is an associated projection (BoundConstraint.HasAssociatedProjection), each distinct part visited once; a
    // projection is abstract, so a part without an abstract part has none.
    private bool ContainsAssociatedProjection(BoundType? type)
    {
        if (type is not { HasAbstractPart: true })
        {
            return false;
        }

        var query = this.visitedParts.Begin(this.storageVersion);
        try
        {
            return this.ProjectionPart(type, query);
        }
        finally
        {
            this.visitedParts.End(query);
        }
    }

    // The contexts in a part's subtree (InvalidContext, UnresolvedContext): a leaf decided at each meet, a constructed part once per query
    // (its answer kept beside the visit bit in visitedParts) and, inside a capability request, a clear one once per request (clearParts).
    private int OperandContexts(BoundType type, uint query, uint clear)
    {
        var constructed = type.Components.Count != 0;
        if (constructed && clear != 0 && this.clearParts.TryGet(type, clear, out _))
        {
            return 0;
        }

        this.OperandContextWork++;
        var found = 0;
        if (type.Symbol is { } symbol)
        {
            found = (this.InvalidDeclarationContext(symbol.Declaration) ? InvalidContext : 0) |
                (UnresolvedTypeDeclarationContext(symbol.Declaration) ? UnresolvedContext : 0);
        }

        for (var i = 0; i < type.Components.Count; i++)
        {
            var part = type.Components[i];
            if (part.Components.Count == 0)
            {
                found |= this.OperandContexts(part, query, clear);
            }
            else if (this.visitedParts.TryGet(part, query, out var met))
            {
                found |= met >> 1;
            }
            else
            {
                var inner = this.OperandContexts(part, query, clear);
                this.visitedParts.Set(part, query, (byte)(1 | (inner << 1)));
                found |= inner;
            }
        }

        if (constructed && found == 0 && clear != 0)
        {
            this.clearParts.Set(type, clear, 1);
        }

        return found;
    }

    // The Invalid node a check that could not judge a Type rests on (DECISIONS BU-75): the failed context of the first part that names one,
    // its cause when that is Invalid, else the failed declaration; each distinct part visited once (DECISIONS BU-19).
    private Koto? InvalidOperandContext(BoundType type)
    {
        var query = this.visitedParts.Begin(this.storageVersion);
        try
        {
            return this.InvalidOperandContext(type, query);
        }
        finally
        {
            this.visitedParts.End(query);
        }
    }

    private Koto? InvalidOperandContext(BoundType type, uint query)
    {
        if (type.Symbol is { } symbol && this.FailedDeclarationContext(symbol.Declaration) is { } context)
        {
            return this.InvalidDeclarationCause(context) is { } cause && HirTables.State(cause) == BindingState.Invalid ? cause : context;
        }

        for (var i = 0; i < type.Components.Count; i++)
        {
            if (this.FirstVisit(type.Components[i], query) && this.InvalidOperandContext(type.Components[i], query) is { } inner)
            {
                return inner;
            }
        }

        return null;
    }

    // The parameters and projections (BoundType.IsAbstractType: a Semantics binder, the whole `s/T`, has no Contract row) occurring in a
    // constraint's operand Types, appended to `into`: in its subject, its required Type and its Contract's arguments, at every part (a
    // constructed Type's components, a projection's subject and Contract arguments), and in an And's, Or's or Not's operands. One query
    // may span several constraints; each distinct part is met once in it, a leaf too (the list is the walk's answer, so a leaf is
    // recorded rather than answered again).
    private void AbstractParts(BoundConstraint constraint, uint query, List<BoundType> into)
    {
        this.AbstractParts(constraint.Subject, query, into);
        this.AbstractParts(constraint.RequiredType, query, into);
        this.AbstractParts(constraint.Contract?.Type, query, into);
        if (constraint.Left is { } left)
        {
            this.AbstractParts(left, query, into);
        }

        if (constraint.Right is { } right)
        {
            this.AbstractParts(right, query, into);
        }
    }

    private void AbstractParts(BoundType? type, uint query, List<BoundType> into)
    {
        if (type is not { HasAbstractPart: true } || this.visitedParts.TryGet(type, query, out _))
        {
            return;
        }

        this.visitedParts.Set(type, query, 1);
        if (type.IsAbstractType)
        {
            into.Add(type);
        }

        for (var i = 0; i < type.Components.Count; i++)
        {
            this.AbstractParts(type.Components[i], query, into);
        }
    }

    private bool ProjectionPart(BoundType type, uint query)
    {
        if (type.Kind == BoundTypeKind.AssociatedProjection)
        {
            return true;
        }

        for (var i = 0; i < type.Components.Count; i++)
        {
            var part = type.Components[i];
            if (part.HasAbstractPart && this.FirstVisit(part, query) && this.ProjectionPart(part, query))
            {
                return true;
            }
        }

        return false;
    }

    // Whether an existence walk's query of visitedParts meets a part for the first time.
    private bool FirstVisit(BoundType part, uint query) => FirstVisit(this.visitedParts, part, query, 1);

    // The same in a state, one bit of visitedParts.
    private bool FirstVisit(BoundType part, uint query, byte state) => FirstVisit(this.visitedParts, part, query, state);
}
