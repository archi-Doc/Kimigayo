// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

#pragma warning disable SA1402, CS1591 // Shared semantic vocabulary.

public enum ConstraintProof : byte
{
    Unknown,
    Proven,
    Refuted,
    Error,
}

public enum ConstraintKind : byte
{
    Error,
    TypeIdentity,
    Semantics,
    Contract,
    And,
    Or,
    Not,
    Unresolved,
    Callable,
}

// SPEC 6.1.4: the inputs a condition names (BoundConstraint.Dependence): Inputs, a generic input other than a Contract's Self, Contract
// arguments included; ContractSelf, a Contract's Self.
[Flags]
internal enum ConstraintDependence : byte
{
    None = 0,
    Inputs = 1,
    ContractSelf = 2,
}

// SPEC 6.1.4's rows of a Contract's or Type declaration's clause condition (Binding.Role), each row's readers one RoleColumn value
// (Binding.RoleColumns): a new role is a row, a new reader a column.
internal enum ConstraintRole : byte
{
    InputCondition,
    ImplementationRequirement,
    ClosedCondition,
    Conformance,
    OptOut,
    Specification,
}

// What a reader asks of a clause condition's role (Binding.RolePart): formed at a reference or occurrence (CheckConstraints), supplied as a
// premise (ContractSupply, a Type declaration's own premises), judged as a closed declaration obligation (closedness).
[Flags]
internal enum RoleColumn : byte
{
    None = 0,
    Formed = 1,
    Supplied = 2,
    Closed = 4,
}

/// <summary>An immutable, compilation-interned proposition. Types and symbols retain their binding identities.</summary>
public sealed class BoundConstraint
{
    // `projection`: whether a part of the subject, the required Type or the Contract reference's Type (its arguments) is an associated
    // projection, which Binding's walk decides (Binding.ContainsAssociatedProjection, DECISIONS BU-19): what the proof's intake
    // interprets (NormalizeProofConstraint, SPEC 8.2.3). `dependence`: the inputs those Types name (Binding.TypeInputs), joined with the
    // operands' here.
    internal BoundConstraint(ConstraintKey key, bool projection, ConstraintDependence dependence)
    {
        this.Kind = key.Kind;
        this.Subject = key.Subject;
        this.RequiredType = key.RequiredType;
        this.Contract = key.Contract;
        this.Mask = key.Mask;
        this.Left = key.Left;
        this.Right = key.Right;
        var (left, right) = key.Kind == ConstraintKind.Error ? (null, null) : (key.Left, key.Right); // An Error states nothing of its guess.
        this.HasAssociatedProjection = projection || left?.HasAssociatedProjection == true || right?.HasAssociatedProjection == true;
        this.HasUnresolved = key.Kind == ConstraintKind.Unresolved || key is { Kind: ConstraintKind.Callable, RequiredType: null } || left?.HasUnresolved == true || right?.HasUnresolved == true;
        this.HasError = key.Kind == ConstraintKind.Error || left?.HasError == true || right?.HasError == true;
        this.Dependence = dependence | (left?.Dependence ?? ConstraintDependence.None) | (right?.Dependence ?? ConstraintDependence.None);
    }

    public ConstraintKind Kind { get; }

    public BoundType? Subject { get; }

    public BoundType? RequiredType { get; }

    public BindingSymbol? Contract { get; }

    public SemanticsMask Mask { get; }

    /// <summary>Gets the first operand; an Error keeps the rejected guess it stands for, if any.</summary>
    public BoundConstraint? Left { get; }

    public BoundConstraint? Right { get; }

    /// <summary>Gets or sets the interned negation, cached because every proof queries it.</summary>
    internal BoundConstraint? Negation { get; set; }

    internal bool HasAssociatedProjection { get; }

    // SPEC 10.8: whether a part needs a slot that the use leaves unbound: an Unresolved one, or a Callable atom without its required Type, since
    // S holds such a slot. SubstituteConstraint alone forms that atom, for a clause judged at a trial: its receiver mode is judged, S is not
    // (JudgeConstraintAtom). It is no premise (AddConstraintFact) and states none (SameProofPremise).
    internal bool HasUnresolved { get; }

    // SPEC 23.1.2: whether it is or combines an Error, which its clause's binding failed: a proof's Error over it rests on that clause.
    internal bool HasError { get; }

    // SPEC 6.1.4: the inputs it names, published once at insertion (Binding.InternConstraint), which the role reads (Binding.Role).
    internal ConstraintDependence Dependence { get; }

    // SPEC 6.1.4: whether it reads an input other than a Contract's Self, Contract arguments included: a Type declaration's premise
    // (BindConstraint's `input`) and an override header's kept fact (VirtualOverrides) read it, and the role's input condition.
    internal bool ReadsInput => (this.Dependence & ConstraintDependence.Inputs) != 0;
}

// Do not recursively hash a proposition DAG; operands are compared by interned identity.
internal readonly struct ConstraintKey(ConstraintKind kind, BoundType? subject = null, BoundType? requiredType = null, BindingSymbol? contract = null, SemanticsMask mask = default, BoundConstraint? left = null, BoundConstraint? right = null) : IEquatable<ConstraintKey>
{
    internal ConstraintKind Kind { get; } = kind;

    internal BoundType? Subject { get; } = subject;

    internal BoundType? RequiredType { get; } = requiredType;

    internal BindingSymbol? Contract { get; } = contract;

    internal SemanticsMask Mask { get; } = mask;

    internal BoundConstraint? Left { get; } = left;

    internal BoundConstraint? Right { get; } = right;

    public bool Equals(ConstraintKey other) => this.Kind == other.Kind && this.Mask == other.Mask && ReferenceEquals(this.Subject, other.Subject) && ReferenceEquals(this.RequiredType, other.RequiredType) && ReferenceEquals(this.Contract, other.Contract) && ReferenceEquals(this.Left, other.Left) && ReferenceEquals(this.Right, other.Right);

    public override bool Equals(object? obj) => obj is ConstraintKey other && this.Equals(other);

    public override int GetHashCode() => HashCode.Combine(this.Kind, this.Mask, Identity(this.Subject), Identity(this.RequiredType), Identity(this.Contract), Identity(this.Left), Identity(this.Right));

    // The key a constraint was interned by (its parts, as BoundConstraint's constructor copies them): the one statement of a constraint's
    // key, which the interner's frozen-level test reads (Binding.FormNegation; PLAN G949 Stage 2 U4).
    internal static ConstraintKey Of(BoundConstraint constraint)
        => new(constraint.Kind, constraint.Subject, constraint.RequiredType, constraint.Contract, constraint.Mask, constraint.Left, constraint.Right);

    private static int Identity(object? value) => value is null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(value);
}

// A scope's premises. Its state (the three fact sets, the two flags they set, Failed and the head Types) is written only by its own
// members (Add, Supply, AddHeadType, Fail, Rewrite, Reset; ArchitectureRulesTest), each counting a change in Version, which the view's serial reads (ContractSolver.ViewOf); a head
// scope's premise error (HeadError) only by FailHead and Reset, with no Version change; the mark of
// the declaration's own supply (Declared) only by MarkDeclared and Reset, and the declared identity facts (DeclaredIdentityFacts) only by Add,
// MarkDeclared and Reset; the recorded Statements only by AddStatement and Reset, with
// no Version change, AddStatement's callers being the two writers that hold another declaration's premise under a substitution
// (ArchitectureRulesTest): InheritVirtualConstraints (an override's inherited premises) and CompatibleRequirement (a requirement's
// premises at Self). The other copying writers need none: a Contract's supply and inherited conformance premises copy no bounded clause
// (CallablePosition), and the agreement and collision scopes are read by no bound reader; an override's header view
// (PrepareVirtualHeaderPremises) binds only its Types, so no bound is read there (a reader added there is a located Unsupported_Kd,
// never a header Statement). An Invalid
// environment is the node whose failure made it Invalid (Failed; PLAN G651 U1): each writer fails that node in the same step and names
// it here; the first one is kept. Its failed premises' cause is what a proof that consults one rests on (PremiseFailure,
// the one proof read), so a use's record names it and is derived.
// R7-C3 (B1'): what a proof that reads a failed premise rests on: the declaration whose record the premise's failure is; also a failed
// Copy opt-in's clause, read by the engine's NominalCopy (R7-C6 a, F's C8 ruling 25: CopyDeclaration.Failed); and the failed definition
// an Owned judgment with no analyzed case rests on (Binding.NoCaseCause; PLAN G1667 (2)).
internal sealed class PremiseFailure(Koto owner) : ICheckCause
{
    public Koto Use { get; } = owner;

    public void Rest()
    {
    }
}

// SPEC 8.3.2: one row of a scope's supply: `Fact`, which the premise `From` gives. `From` is a fact of the same scope or, in a Contract's own scope,
// its `Self is C`, which stands there without being one. `Origin`: the clause of From's Contract that the row instantiates (R7-C3, F's C2 ruling 282: the
// row is that premise, Failed where the clause is; Binding.RefusedSupply); none for what a declaration gives by itself, an ancestor or an arithmetic premise.
internal readonly record struct DerivedFact(BoundConstraint Fact, BoundConstraint From, IsKoto? Origin);

internal sealed class ConstraintEnvironment
{
    private readonly Dictionary<BoundConstraint, (int First, int Last)> rowsOf = new(ReferenceEqualityComparer.Instance); // a fact's rows (FirstRow, NextRow)
    private readonly List<int> nextRows = new(); // the next row of the same fact, by row; -1: none
    private PremiseFailure? premiseFailure; // R7-C3 B1': FailedPremise's cause, made once

    // SPEC 8.2.3, 23.1.2: a failed direct fact's origin, the clause whose own check failed it, as DerivedFacts' Origin is a derived
    // fact's clause; ClauseOf, which reads both, says what the declaration's own record rests on (JudgeFacts, AddHeadPremises). Beside
    // the fact, since an Error constraint is interned: one BoundConstraint stands for every failed clause and cannot carry its clause.
    // Written only at an Error fact's binding (Add); never by FailPremise (a premise's owner judgment, or a part's failure whose clause
    // stays Resolved, so it names no record). Keyed by the fact in this environment: of two failed clauses that share one Error the first
    // is kept, and each clause has its own record. Allocated at the first entry (rejected programs only); Reset clears it and keeps its
    // capacity.
    private List<(BoundConstraint Fact, IsKoto Origin)>? origins;

    // SPEC 6.4.2 step 3, 8.11.4: the Statements recorded for direct facts, a set: the declaration stating a premise this environment
    // holds as Fact under a substitution, and the premise as written there (whose clauses carry its bound list, States). The premise a
    // fact instantiates, as a derived fact's Origin is; they differ because an Origin is the one clause a derived fact's failure names
    // (DerivedFailure), while one direct fact can instantiate several written premises (interning makes them one) and one premise can be
    // written in several clauses. Allocated at the first Statement and kept across passes (warm Bind allocates nothing, BU-64).
    private List<(BoundConstraint Fact, Koto Owner, BoundConstraint Written)>? statements;

    private Dictionary<BoundType, BoundType>? stated; // Stated's forms, allocated at the first one

    internal HashSet<BoundConstraint> Facts { get; } = new(ReferenceEqualityComparer.Instance);

    internal HashSet<BoundConstraint> DirectFacts { get; } = new(ReferenceEqualityComparer.Instance);

    // SPEC 8.3.2: what the scope's Contract premises supply, at any depth, in the order of its one former (Binding.ExpandScopeContractPremises), whose
    // work list it is. A fact can have several rows, linked by FirstRow and NextRow.
    internal List<DerivedFact> DerivedFacts { get; } = new();

    // Where that supply was cut at its limit (Binding.PremiseLimit): this scope or the Contract's whose record it rests on. What misses a premise here
    // rests on that record (Binding.ReadIdentityLimit).
    internal BindingScope? Cut { get; private set; }

    // SPEC 8.3.3 Limits: the premises that hold here and in no enclosing scope, each once and a conjunction by its parts: what the former counts.
    internal int Premises { get; set; }

    // What the supply was last formed from (Binding.SupplyOpenScopes): the clauses of Contracts bound then, and this scope's written facts.
    internal (int ContractClauses, int Facts) SuppliedAt { get; set; } = (-1, 0);

    // e2-7 (G1406-11 C-e): the environment's Type-identity facts with both sides, in Facts' order: the identity tables' one walk of
    // an environment's facts (Binding.AddViewRows, PremiseErrorSupplier), which reads no other fact, and the Origin premises' identity
    // walk (Binding.AddConstraintPremises). Written only by Add, Supply, Rewrite and Reset, as Facts is, so it holds exactly Facts' identity facts.
    internal List<BoundConstraint> IdentityFacts { get; } = new();

    // The facts that are no identity and file no row of a subject (Binding.RowAtom), in Facts' order: what Binding.Supply reads fact by fact.
    internal List<BoundConstraint> UnfiledFacts { get; } = new();

    // e2-7 (R3.4, C-e; SPEC 8.2.3's grounds): the identity facts the declaration Declares, in IdentityFacts' order: the grounds G every
    // identity table's build walks (Binding.ClassesOver), so no build scans Declares. Invariant: it is exactly IdentityFacts
    // filtered by Declares, kept so by the writers of Declares' inputs (Add: a new direct fact is appended, an existing fact made direct
    // republishes; MarkDeclared republishes; Reset clears). Cost: a republish is O(|IdentityFacts|), once per mark.
    internal List<BoundConstraint> DeclaredIdentityFacts { get; } = new();

    // R7-C2c2 c2-4b (DECISIONS R4.13): the first Declared of DerivedFacts are the declaration's own supply (Declares).
    internal int Declared { get; private set; }

    // Whether a body's function's own premises are expanded in the pass (Binding.SupplyOwnPremises, the one caller of MarkSupplied).
    internal bool Supplied { get; private set; }

    // R7-C3 (SPEC 8.2.3, 23.1.2; F's C2 rulings 272-273): the premises whose own judgment is Error (FailPremise), their state Failed in
    // the evidence; and what a proof that consults one rests on (PremiseFailure, Use = the declaration that holds the record).
    // Its census (F's C2 ruling 317 (1)): Binding counts each write of this state and of UnprovenInputs in premiseFailures (its
    // FailPremise, the one caller of FailPremise, FailFacts included; FailInput, the one caller of NameUnprovenInput), and each clause
    // that it refuses as a cycle's (FailRecursive: Binding's own table, no state of an environment), and zeroes the count where
    // ResetPass resets the pass's environments, so the per-proof readers answer "nothing failed" at once on 0. Sound
    // because no environment a pass reads holds this state without a write counted in that pass: the pass's environments are reset
    // with the count, a mid-pass Reset only leaves it high, and the frozen library's hold none (each failure has its record, and
    // FreezeLibrary refuses a library with records and throws if the census is not 0). A new writer of this state counts it there:
    // ArchitectureRulesTest's row "Writers of the Failed state" pins the two callers (F's C2 ruling 318).
    internal List<BoundConstraint>? FailedPremises { get; private set; } // allocated at the first failed premise

    // R7-C3 (F's C2 ruling 255): the declaration's own unproven projection inputs (NameUnprovenInput): no premise fails, and a proof that
    // reads one (Binding.UnprovenInputRead) rests on PremiseFailure.
    internal List<(BoundType Subject, BindingSymbol Contract)>? UnprovenInputs { get; private set; } // allocated at the first one

    // The cause is made once per environment and kept across passes (warm Bind allocates nothing, BU-64); it is the environment's
    // answer only while a premise of this pass has failed or an input of it is named.
    internal PremiseFailure? FailedPremise => this.FailedPremises is { Count: > 0 } || this.UnprovenInputs is { Count: > 0 } ? this.premiseFailure : null;

    internal bool HasAssociatedProjection { get; private set; }

    // SPEC 8.2.3 as revised (4) ("its bindings are Types of it"), 8.9.2 (14b) (O-639 (e) A1a r1.5; DECISIONS R7-M272): a head scope's
    // Types that its premises need not name, seeded as nodes of every reading of its view (Binding.AddViewSeeds; R7-M248's seeds), so a
    // projection among them grounds through SelectedBindings. Written only by the head builders (AddHeadType: JointHeadScope, SeedBindings,
    // TypeHeadScope); null in every other environment; Reset clears it, and each write or clear counts in Version, so the view's serial
    // (ContractSolver) names them. Kept across passes (warm 0 B).
    internal List<BoundType>? HeadTypes { get; private set; }

    // SPEC 8.8.2, 8.3.2 (O-639 (e) A2; DECISIONS R7-M271): a head scope's premise error, its state Error: the first clause of the head's
    // chain whose binding failed (an Error fact's origin, ClauseOf), which no atom carries. Written only by the head builders (FailHead,
    // Binding.AddHeadPremises: HeadScope's chain, JointHeadScope's overlap); null in every other environment; Reset clears it. No Version
    // change: no view-keyed table reads it (HeadMatch reads it on the head scope, refilled at its first read in a pass).
    internal IsKoto? HeadError { get; private set; }

    // SPEC 8.2.3, 15.6.1 (PLAN G2863): the Type that a fact names (Binding.WhereType), `written`, as the declaration's contract states it
    // (Binding.StatedType): what the declaration's premises, its own rows and each use's proof of them read. The Type as written before the
    // publication, whose premises are true but weaker (SPEC 15.2.3: the atom of the projection), and where nothing is resolved. Written by
    // Binding.PublishStatedTypes, for the Types it changes, and once more by the header's completion (Rewrite); Reset clears it and keeps its capacity.
    internal BoundType Stated(BoundType written) => this.StatedForm(written) ?? written;

    // Stated's published form, or null where the publication formed none.
    internal BoundType? StatedForm(BoundType written) => this.stated?.GetValueOrDefault(written);

    internal void State(BoundType written, BoundType form) => (this.stated ??= new())[written] = form;

    // SPEC 15.3.3, 15.3.4: the facts with the Origins that `declaration` gives (Binding.RewriteDeclaredTypes, the one caller, at the completion of the
    // header that the Constraints bind before), each column in its order, the supply's rows and their links among them: the list of the rewritten premises. Stated's
    // forms leave into `forms` for the caller to state again. A Statement is of another declaration's premise and an Origin of an Error, so neither
    // changes. `facts`: scratch.
    internal void Rewrite(Binding binding, Binding.OriginDeclaration declaration, List<BoundConstraint> facts, List<(BoundType Written, BoundType Form)> forms)
    {
        if (!Each(this.Facts))
        {
            return;
        }

        var written = this.DirectFacts.Count;
        _ = Each(this.DirectFacts);
        this.SuppliedAt = this.SuppliedAt with { Facts = this.SuppliedAt.Facts + this.DirectFacts.Count - written };
        this.rowsOf.Clear();
        for (var i = 0; i < this.DerivedFacts.Count; i++)
        {
            var row = this.DerivedFacts[i];
            this.DerivedFacts[i] = row with { Fact = binding.RewriteConstraint(row.Fact, declaration), From = binding.RewriteConstraint(row.From, declaration) };
            this.LinkRow(i);
        }

        foreach (ref var failed in CollectionsMarshal.AsSpan(this.FailedPremises))
        {
            failed = binding.RewriteConstraint(failed, declaration);
        }

        this.FileFacts();
        this.PublishDeclared();
        if (this.stated is { } stated)
        {
            foreach (var (type, form) in stated)
            {
                forms.Add((type, form));
            }

            stated.Clear();
        }

        this.Version++;

        bool Each(HashSet<BoundConstraint> set)
        {
            var other = false;
            foreach (var fact in set)
            {
                facts.Add(binding.RewriteConstraint(fact, declaration));
                other |= !ReferenceEquals(facts[^1], fact);
            }

            if (other)
            {
                set.Clear();
                foreach (var fact in facts)
                {
                    _ = set.Add(fact); // UnionWith would allocate the list's enumerator.
                }
            }

            facts.Clear();
            return other;
        }
    }

    // The number of changes of this environment's state.
    internal int Version { get; private set; }

    // Adds `fact` itself (not an And's parts), as written. An Error fact's writer names the failed node (Fail); `origin` is the clause whose binding
    // failed it (origins).
    internal void Add(BoundConstraint fact, IsKoto? origin)
    {
        if (origin is not null)
        {
            this.NoteOrigin(fact, origin);
        }

        var written = this.DirectFacts.Add(fact);
        if (this.Facts.Add(fact))
        {
            this.File(fact);
            if (fact is { Kind: ConstraintKind.TypeIdentity, Subject: not null, RequiredType: not null })
            {
                this.DeclaredIdentityFacts.Add(fact); // direct, so declared, and last in IdentityFacts
            }
        }
        else if (written && fact is { Kind: ConstraintKind.TypeIdentity, Subject: not null, RequiredType: not null })
        {
            this.PublishDeclared(); // a supplied fact made direct is now declared, at its place in IdentityFacts
        }

        this.Version += written ? 1 : 0;
    }

    // Adds one row of the supply (DerivedFact), its fact no And. What one premise gives comes together, so a row that the supply holds, but for one
    // that another clause gives between, is the last of its fact's.
    internal void Supply(DerivedFact row)
    {
        if (this.rowsOf.TryGetValue(row.Fact, out var rows) && this.DerivedFacts[rows.Last] == row)
        {
            return;
        }

        this.DerivedFacts.Add(row);
        this.nextRows.Add(-1);
        this.LinkRow(this.DerivedFacts.Count - 1);
        if (this.Facts.Add(row.Fact))
        {
            this.File(row.Fact);
        }

        this.Version++;
    }

    // The supply goes, to be formed anew (Binding.ExpandScopeContractPremises): the scope holds its written facts alone.
    internal void ClearSupply()
    {
        if (this.DerivedFacts.Count == 0 && this.Cut is null)
        {
            return;
        }

        this.ClearRows();
        this.Facts.Clear();
        foreach (var fact in this.DirectFacts)
        {
            _ = this.Facts.Add(fact);
        }

        this.FileFacts();
        this.Declared = 0;
        this.PublishDeclared();
        this.Version++;
    }

    // The rows of `fact` in DerivedFacts: its first, and the one behind a row; -1: none.
    internal int FirstRow(BoundConstraint fact) => this.rowsOf.TryGetValue(fact, out var rows) ? rows.First : -1;

    internal int NextRow(int row) => this.nextRows[row];

    // Whether the scope holds `fact` without a supply: written, or a Contract's own `Self is C`.
    internal bool Holds(BoundConstraint fact) => this.DirectFacts.Contains(fact) || !this.Facts.Contains(fact);

    // SPEC 8.2.3: whether the declaration obtains `fact` directly: it is written, or a premise that the scope holds without a supply gives it, by any
    // of its rows (while clauses bind, the row of a later clause can stand behind a deeper one). What JudgeFacts judges, ValidateAssociatedOverlapAgreement
    // pairs and CalleeFormsOf names.
    internal bool Obtains(BoundConstraint fact)
    {
        var obtained = this.DirectFacts.Contains(fact);
        for (var row = this.FirstRow(fact); !obtained && row >= 0 && row < this.Declared; row = this.NextRow(row))
        {
            obtained = this.Holds(this.DerivedFacts[row].From);
        }

        return obtained;
    }

    // A Type of this head scope (HeadTypes); one with no abstract part grounds nothing and is not kept.
    internal void AddHeadType(BoundType type)
    {
        if (type.HasAbstractPart)
        {
            (this.HeadTypes ??= new()).Add(type);
            this.Version++;
        }
    }

    // A failed premise of this head scope's chain (HeadError): the first is kept.
    internal void FailHead(IsKoto clause) => this.HeadError ??= clause;

    // The supply ended at its limit, whose record is `at`'s (Binding.ExpandScopeContractPremises). A cut scope is read as one that may hold an identity,
    // so each table of its views is Limited (Binding.ClassesOver).
    internal void MarkCut(BindingScope at)
    {
        (this.Cut, this.HasTypeIdentity) = (at, true);
        this.Version++;
    }

    // The declaration's own supply ends here (ExpandScopeContractPremises' end), and its declared identity facts are published
    // (DeclaredIdentityFacts). No Version change: no view-keyed table reads the mark.
    internal void MarkDeclared()
    {
        this.Declared = this.DerivedFacts.Count;
        this.PublishDeclared();
    }

    internal void MarkSupplied() => this.Supplied = true;

    /// <summary>Records a Statement of a direct fact (SPEC 6.4.2 step 3): `owner` writes the premise this environment holds as `fact`.
    /// Once: an equal Statement is already in the set. No Version change: no view-keyed table reads one, as with MarkDeclared.</summary>
    /// <param name="fact">The fact as this environment holds it.</param>
    /// <param name="owner">The declaration stating the premise.</param>
    /// <param name="written">The premise as that declaration writes it.</param>
    internal void AddStatement(BoundConstraint fact, Koto owner, BoundConstraint written)
    {
        if (this.statements?.Contains((fact, owner, written)) != true)
        {
            (this.statements ??= new()).Add((fact, owner, written));
        }
    }

    /// <summary>Gets whether `owner`'s premise `written` is a Statement of `fact` here (SPEC 8.11.4: its clauses carry the fact's bound
    /// list, the union over its Statements): the in-place one, the scope's owner writing the fact itself, or a recorded one.</summary>
    /// <param name="fact">A fact of this environment.</param>
    /// <param name="scopeOwner">The owner of the scope holding this environment.</param>
    /// <param name="owner">A clause's declaration.</param>
    /// <param name="written">The clause's premise as written.</param>
    /// <returns>Whether the clause states the fact.</returns>
    internal bool States(BoundConstraint fact, Koto scopeOwner, Koto owner, BoundConstraint written)
        => (ReferenceEquals(owner, scopeOwner) && ReferenceEquals(written, fact)) || this.Recorded(fact, owner, written);

    /// <summary>Gets a value indicating whether a premise of this environment failed (R7-C3, F's C2 rulings 272-273): its one state, read
    /// by the one consult (Binding.AvailableConstraintFact).</summary>
    /// <param name="fact">The premise.</param>
    /// <returns>Whether it failed.</returns>
    internal bool IsFailed(BoundConstraint fact) => this.FailedPremises is { } failed && failed.Contains(fact);

    /// <summary>Fails a premise whose own judgment is Error, whatever the cause (R7-C3, F's C2 rulings 272-273): it stays in the
    /// environment with the state Failed, the environment stays valid, and a proof that consults it rests on its declaration's record.</summary>
    /// <param name="fact">The failed premise.</param>
    /// <param name="owner">The declaration whose record it is.</param>
    /// <returns>Whether the premise newly failed (the failed set only grows, so the premise failures reach a fixpoint).</returns>
    internal bool FailPremise(BoundConstraint fact, Koto owner)
    {
        if (!this.Facts.Contains(fact) || this.IsFailed(fact))
        {
            return false;
        }

        (this.FailedPremises ??= new()).Add(fact);
        _ = this.Cause(owner);
        this.Version++;
        return true;
    }

    /// <summary>Names an unproven projection input of the declaration (F's C2 ruling 255): its own requirement, whose record is the
    /// declaration's; no premise fails, the declaration keeps its context, and a proof that reads the input rests on that record. No
    /// Version change: no view-keyed table reads the names (the judge's intake reads them, Binding.UnprovenInputRead), as with
    /// MarkDeclared.</summary>
    /// <param name="subject">The input's subject.</param>
    /// <param name="contract">The input's Contract.</param>
    /// <param name="owner">The declaration whose record it is.</param>
    internal void NameUnprovenInput(BoundType subject, BindingSymbol contract, Koto owner)
    {
        foreach (var (named, namedContract) in this.UnprovenInputs ??= new())
        {
            if (ReferenceEquals(named, subject) && ReferenceEquals(namedContract, contract))
            {
                return;
            }
        }

        this.UnprovenInputs.Add((subject, contract));
        _ = this.Cause(owner);
    }

    /// <summary>The cause a proof that reads one of this environment's failures rests on (PremiseFailure): its failed premises, its
    /// named inputs and its identity premise error (Binding.IdentityPremiseErrorRead; F's C2 ruling 276 (4)). Made once and kept across
    /// passes (warm Bind allocates nothing, BU-64); not state: no view-keyed table reads it.</summary>
    /// <param name="owner">The declaration whose record it is.</param>
    /// <returns>The environment's one cause.</returns>
    internal PremiseFailure Cause(Koto owner) => this.premiseFailure ??= new(owner);

    /// <summary>The clause `fact` is the condition of (SPEC 23.1.2, G1418 r7): the clause whose binding failed it (origins), else the
    /// clause its first derived entry instantiates (DerivedFacts' Origin: a Contract's supply of its clause); null for neither.</summary>
    /// <param name="fact">A fact of this environment.</param>
    /// <returns>The clause, or null.</returns>
    internal IsKoto? ClauseOf(BoundConstraint fact)
    {
        if (this.OriginOf(fact) is { } origin)
        {
            return origin;
        }

        return this.FirstRow(fact) is >= 0 and var row ? this.DerivedFacts[row].Origin : null;
    }

    /// <summary>Gets a value indicating whether the grounds can hold an identity (SPEC 8.2.3; G1406-17, e2-7 R3.5 form (ii)): a
    /// fact is a Type-identity premise `X is U` of any subject, a ground of the identity relation and the identity classes' input
    /// (Binding.TypeIdentity), or a Contract premise whose Contract holds an identity clause (BoundContract.HoldsIdentity), which its
    /// supply gives, or the supply is Cut.</summary>
    internal bool HasTypeIdentity { get; private set; }

    internal void Reset()
    {
        if (this.Facts.Count != 0 || this.HeadTypes is { Count: > 0 })
        {
            this.Version++;
        }

        this.Facts.Clear();
        this.DirectFacts.Clear();
        this.ClearRows();
        (this.SuppliedAt, this.Premises) = ((-1, 0), 0);
        this.FileFacts();
        this.DeclaredIdentityFacts.Clear();
        this.HeadTypes?.Clear();
        this.HeadError = null;
        this.statements?.Clear();
        this.Declared = 0;
        this.Supplied = false;
        this.FailedPremises?.Clear();
        this.UnprovenInputs?.Clear();
        this.origins?.Clear();
        this.stated?.Clear();
    }

    // R7-C2c2 c2-4b (DECISIONS R4.13): whether `fact` is a ground of the declaration's closure, the one fact a closure's round table reads
    // (ExtendedClassesOf): written, or of the declaration's own supply; never of a use's alone. Temporary: goes with the supply of a use (Q-1666).
    private bool Declares(BoundConstraint fact) => this.DirectFacts.Contains(fact) || (this.FirstRow(fact) is >= 0 and var row && row < this.Declared);

    // Rebuilds DeclaredIdentityFacts from IdentityFacts and Declares, in IdentityFacts' order (the writers' one rebuild).
    private void PublishDeclared()
    {
        this.DeclaredIdentityFacts.Clear();
        foreach (var fact in this.IdentityFacts)
        {
            if (this.Declares(fact))
            {
                this.DeclaredIdentityFacts.Add(fact);
            }
        }
    }

    // What a fact of Facts gives beside its row: the facts read by kind, and what the grounds can hold.
    private void File(BoundConstraint fact)
    {
        this.HasAssociatedProjection |= fact.HasAssociatedProjection;
        this.HasTypeIdentity |= fact is { Kind: ConstraintKind.TypeIdentity, RequiredType: not null } ||
            (fact is { Kind: ConstraintKind.Contract, Contract.Declaration: { } declaration } && HirTables.Symbol(declaration) is { Contract.HoldsIdentity: true });
        if (fact is { Kind: ConstraintKind.TypeIdentity, Subject: not null, RequiredType: not null })
        {
            this.IdentityFacts.Add(fact);
        }
        else if (fact.Kind != ConstraintKind.TypeIdentity && Binding.RowAtom(fact) is null)
        {
            this.UnfiledFacts.Add(fact);
        }
    }

    // Files every fact anew, in Facts' order.
    private void FileFacts()
    {
        this.IdentityFacts.Clear();
        this.UnfiledFacts.Clear();
        this.HasAssociatedProjection = false;
        this.HasTypeIdentity = this.Cut is not null;
        foreach (var fact in this.Facts)
        {
            this.File(fact);
        }
    }

    // Links the row at `row`, the last linked so far, behind the others of its fact.
    private void LinkRow(int row)
    {
        ref var rows = ref CollectionsMarshal.GetValueRefOrAddDefault(this.rowsOf, this.DerivedFacts[row].Fact, out var met);
        if (met)
        {
            this.nextRows[rows.Last] = row;
        }

        (rows, this.nextRows[row]) = ((met ? rows.First : row, row), -1);
    }

    private void ClearRows()
    {
        this.DerivedFacts.Clear();
        this.rowsOf.Clear();
        this.nextRows.Clear();
        this.Cut = null;
    }

    private void NoteOrigin(BoundConstraint fact, IsKoto origin)
    {
        if (this.OriginOf(fact) is null)
        {
            (this.origins ??= new()).Add((fact, origin));
        }
    }

    private IsKoto? OriginOf(BoundConstraint fact)
    {
        if (this.origins is { } noted)
        {
            foreach (var (written, origin) in noted)
            {
                if (ReferenceEquals(written, fact))
                {
                    return origin;
                }
            }
        }

        return null;
    }

    private bool Recorded(BoundConstraint fact, Koto owner, BoundConstraint written)
    {
        for (var i = 0; this.statements is { } list && i < list.Count; i++)
        {
            if (ReferenceEquals(list[i].Fact, fact) && ReferenceEquals(list[i].Owner, owner) && ReferenceEquals(list[i].Written, written))
            {
                return true;
            }
        }

        return false;
    }
}
