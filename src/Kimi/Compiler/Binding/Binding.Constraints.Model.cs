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
// premise (ContractSupply, ClauseHeads, a Type declaration's own premises), judged as a closed declaration obligation (closedness).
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
// members (Add, AddHeadType, Fail, Reset; ArchitectureRulesTest), each counting a change in Version, which the view's serial reads (ContractSolver.ViewOf); a head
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

internal sealed class ConstraintEnvironment
{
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
    // holds as Fact under a substitution, the premise as written there (whose clauses carry its bound list, States), and the choices of what
    // that declaration quantifies which the premise holds for, at the same substitution (SPEC 15.3.4; Binding.ChoiceAt). The premise a
    // fact instantiates, as a derived fact's Origin is; they differ because an Origin is the one clause a derived fact's failure names
    // (DerivedFailure), while one direct fact can instantiate several written premises (interning makes them one) and one premise can be
    // written in several clauses. Allocated at the first Statement and kept across passes (warm Bind allocates nothing, BU-64).
    private List<(BoundConstraint Fact, Koto Owner, BoundConstraint Written, Binding.EveryChoice Choice)>? statements;

    private Dictionary<BoundType, BoundType>? stated; // Stated's forms, allocated at the first one

    internal HashSet<BoundConstraint> Facts { get; } = new(ReferenceEqualityComparer.Instance);

    internal HashSet<BoundConstraint> DirectFacts { get; } = new(ReferenceEqualityComparer.Instance);

    // A derived fact's Origin is the source declaration's clause it instantiates (R7-C3, F's C2 ruling 282: it is that premise, Failed
    // where the origin is; Binding.DerivedFailure reads it); none for a supply that instantiates no clause.
    internal List<(BoundConstraint Fact, BindingSymbol Source, IsKoto? Origin)> DerivedFacts { get; } = new();

    // e2-7 (G1406-11 C-e): the environment's Type-identity facts with both sides, in Facts' order: the identity tables' one walk of
    // an environment's facts (Binding.AddViewRows, PremiseErrorSupplier), which reads no other fact, and the Origin premises' identity
    // walk (Binding.AddConstraintPremises). Written only by Add and Reset, as Facts is, so it holds exactly Facts' identity facts.
    internal List<BoundConstraint> IdentityFacts { get; } = new();

    // e2-7 (R3.4, C-e; SPEC 8.2.3's grounds): the identity facts the declaration Declares, in IdentityFacts' order: the grounds G every
    // identity table's build walks (Binding.ClassesOver, OwnClasses), so no build scans Declares. Invariant: it is exactly IdentityFacts
    // filtered by Declares, kept so by the writers of Declares' inputs (Add: a new direct fact is appended, an existing fact made direct
    // republishes; MarkDeclared republishes; Reset clears). Cost: a republish is O(|IdentityFacts| * Declared), once per mark.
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
    // header that the Constraints bind before), each column in its order; Stated's forms leave into `forms` for the caller to state again. A Statement is
    // of another declaration's premise and an Origin of an Error, so neither changes. `facts`: scratch.
    internal void Rewrite(Binding binding, Binding.OriginDeclaration declaration, List<BoundConstraint> facts, List<(BoundType Written, BoundType Form)> forms)
    {
        if (!Each(this.Facts))
        {
            return;
        }

        _ = Each(this.DirectFacts);
        foreach (ref var derived in CollectionsMarshal.AsSpan(this.DerivedFacts))
        {
            derived.Fact = binding.RewriteConstraint(derived.Fact, declaration);
        }

        foreach (ref var failed in CollectionsMarshal.AsSpan(this.FailedPremises))
        {
            failed = binding.RewriteConstraint(failed, declaration);
        }

        this.IdentityFacts.Clear();
        foreach (var fact in this.Facts)
        {
            if (fact is { Kind: ConstraintKind.TypeIdentity, Subject: not null, RequiredType: not null })
            {
                this.IdentityFacts.Add(fact);
            }
        }

        this.PublishDeclared();
        if (this.stated is { } stated)
        {
            foreach (var (written, form) in stated)
            {
                forms.Add((written, form));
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
                set.UnionWith(facts);
            }

            facts.Clear();
            return other;
        }
    }

    // The number of changes of this environment's state.
    internal int Version { get; private set; }

    // Adds `fact` itself (not an And's parts), direct, or derived from `source`'s premise, the instance of its clause `origin`; an
    // Error fact's writer names the failed node (Fail), and a direct one's `origin` is the clause whose binding failed it (origins).
    internal void Add(BoundConstraint fact, BindingSymbol? source, IsKoto? origin)
    {
        var availability = source is null ? this.DirectFacts.Add(fact) : !this.DerivedFrom(fact, source);
        if (source is not null && availability)
        {
            this.DerivedFacts.Add((fact, source, origin));
        }
        else if (source is null && origin is not null)
        {
            this.NoteOrigin(fact, origin);
        }

        var added = this.Facts.Add(fact);
        if (added)
        {
            this.HasAssociatedProjection |= fact.HasAssociatedProjection;
            this.HasTypeIdentity |= fact is { Kind: ConstraintKind.TypeIdentity, RequiredType: not null } ||
                (fact is { Kind: ConstraintKind.Contract, Contract.Declaration: { } declaration } && HirTables.Symbol(declaration) is { Contract.HoldsIdentity: true });
            if (fact is { Kind: ConstraintKind.TypeIdentity, Subject: not null, RequiredType: not null })
            {
                this.IdentityFacts.Add(fact);
                if (source is null)
                {
                    this.DeclaredIdentityFacts.Add(fact); // direct, so declared, and last in IdentityFacts
                }
            }
        }
        else if (source is null && availability && fact is { Kind: ConstraintKind.TypeIdentity, Subject: not null, RequiredType: not null })
        {
            this.PublishDeclared(); // a supplied fact made direct is now declared, at its place in IdentityFacts
        }

        if (added || availability)
        {
            this.Version++;
        }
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
    /// <param name="choice">Every choice of what `owner` quantifies at the instance.</param>
    internal void AddStatement(BoundConstraint fact, Koto owner, BoundConstraint written, Binding.EveryChoice choice)
    {
        if (this.statements?.Contains((fact, owner, written, choice)) != true)
        {
            (this.statements ??= new()).Add((fact, owner, written, choice));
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

    /// <summary>Gets the choices (SPEC 15.3.4) that a premise of `owner` holds for where this environment holds it as `fact`: one for each Statement.</summary>
    /// <param name="fact">A fact of this environment.</param>
    /// <param name="owner">The declaration asked about.</param>
    /// <returns>The choices.</returns>
    internal IEnumerable<Binding.EveryChoice> StatedChoices(BoundConstraint fact, Koto owner)
    {
        for (var i = 0; i < (this.statements?.Count ?? 0); i++)
        {
            if (this.statements![i] is var statement && ReferenceEquals(statement.Fact, fact) && ReferenceEquals(statement.Owner, owner))
            {
                yield return statement.Choice;
            }
        }
    }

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

        foreach (var (derived, _, clause) in this.DerivedFacts)
        {
            if (ReferenceEquals(derived, fact))
            {
                return clause;
            }
        }

        return null;
    }

    /// <summary>Gets or sets a value indicating whether the grounds can hold an identity (SPEC 8.2.3; G1406-17, e2-7 R3.5 form (ii)): a
    /// fact is a Type-identity premise `X is U` of any subject, a ground of the identity relation and the identity classes' input
    /// (Binding.TypeIdentity), or a Contract premise whose Contract holds an identity clause (BoundContract.HoldsIdentity), which a
    /// closure supplies.</summary>
    internal bool HasTypeIdentity { get; set; }

    internal void Reset()
    {
        if (this.Facts.Count != 0 || this.HeadTypes is { Count: > 0 })
        {
            this.Version++;
        }

        this.Facts.Clear();
        this.DirectFacts.Clear();
        this.DerivedFacts.Clear();
        this.IdentityFacts.Clear();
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
        this.HasAssociatedProjection = false;
        this.HasTypeIdentity = false;
    }

    // R7-C2c2 c2-4b (DECISIONS R4.13; SPEC 8.3.3 Limits, "the closure of a declaration's premises"): whether `fact` is a ground of
    // the declaration's closure, the one fact a closure's round table reads (ExtendedClassesOf): written, or derived by the
    // declaration's own supply of its written Contract premises; never a use's supply alone. Invariant: the declaration's expansion
    // (ExpandContractPremises) runs before any use supply (Binding.AssociatedTypes holds its supply while bindingConstraintTypes, and a
    // body's function's until its own premises are expanded, SupplyUse; Binding.ContractCalls' is body time), so every derived fact
    // written after the mark is a use's (the syntax-triggered supply). Known exception (read, not measured): an
    // override's implementation premises are expanded again after its signature is bound (PrepareVirtualOverridePremises), so there the
    // mark also covers that signature's use supply. Temporary: the phase of repairs removes that supply (R7-M44, O-1167), after which every derived fact is
    // the declaration's and this split goes. Cost: a linear scan of the declared derived facts, asked only by PublishDeclared (RP8's spm rows measure it).
    private bool Declares(BoundConstraint fact)
    {
        if (this.DirectFacts.Contains(fact))
        {
            return true;
        }

        for (var i = 0; i < this.Declared; i++)
        {
            if (ReferenceEquals(this.DerivedFacts[i].Fact, fact))
            {
                return true;
            }
        }

        return false;
    }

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

    private bool DerivedFrom(BoundConstraint fact, BindingSymbol source)
    {
        for (var i = 0; i < this.DerivedFacts.Count; i++)
        {
            if (ReferenceEquals(this.DerivedFacts[i].Fact, fact) && ReferenceEquals(this.DerivedFacts[i].Source, source))
            {
                return true;
            }
        }

        return false;
    }
}
