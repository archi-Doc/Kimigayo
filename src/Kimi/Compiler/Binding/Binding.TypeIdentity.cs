// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// Binding.TypeIdentity: SPEC 8.2.3's Type identity of a scope's view, the one identity judge (R7-C3a).
// - Responsibility: a view's identity classes (Binding.TypeIdentity.Classes): every available identity premise applied and the Types
//   of the chain's written projection facts and a head scope's Types (ConstraintEnvironment.HeadTypes; O-639 (e) A1a r1.5) seeded as
//   nodes (chain roots that join nothing, AddViewSeeds; R7-M248), closed
//   under decomposition and congruence (a node keyed by its head, compared attributes and components' class ids); a class's state One,
//   Unsupported, Unproven, Structure, Cyclic or Conflict from its constructed members' meets, each compared attribute decided by its domain's own
//   rule (Origins: OriginDeclaration's substitutions, then the outlives judgment both ways, SPEC 15.6.5; lengths: the normalized expression;
//   Function Types: quantified Origins paired by position within the pair; pair heads: the admitted set, SPEC 8.3.4, an application
//   admitting exactly `owner` being its target from its addition, and a Function Type its form over a binder of its shape, Spelled); cycles: the class graph's strongly connected components, its
//   edges a constructor's components and a projection's Contract arguments (SPEC 8.3.3's expansion), an error only through a
//   constructor edge (R7-C2c2 c2-4b): Cyclic over components alone, else no state but the premise error Unbounded, where no choice of members ends the expansion; a Type that is no node is in the class of the node it is congruent with (ClassOf), and two
//   Types of no class are one by replacement (Same); the
//   premise error an error class is (SPEC 8.2.3's table), recorded once per pass at the declaration whose premises first form it, one
//   record per error group at its last own premise clause and a supplied group at its supplier (R7-C3 C3d), by one recorder, the
//   validation step over its own reading (RecordIdentityPremiseError, e2-7 R3.2);
//   the identity proposition's Proven (IdentityProven; two complete Types by SameCompleteType, Binding.TypeIdentity.Complete, R7-C3
//   C3c); whether some body of the view can make two Types one, read over its whole premises with every Origin set aside
//   (OneButForOrigins, retention's question, which proves nothing; DECISIONS R7-M306); whether two Types of one structure agree in their
//   per-call Origins, the free ones aside (OneButForFreeOrigins, the Type relation's question; PLAN G3474); Proven in a head scope with no premise gate (HeadIdentityProven) with its identity atoms' reading
//   (HeadIdentityReading), both over the head's one table read (HeadClasses; O-639 (e) A1a); the class domain, where a
//   view's requests key by its classes (HasClassDomain: an identity premise or a projection fact in the chain, R7-M248); the class key the premise supply compares by (ClassKey, R7-C2c2 c2-1); and the
//   one form every Type of a class takes in a view (ClassForm, R7-C2c2 c2-4b: its own contract in Binding.TypeIdentity.Keys, its
//   readers closed to the intakes of the judgments over identical Types); the binding grounds per (node, instance) and, in an
//   inference's view, RS (the resting projection nodes, RestingPass), with the internal readers 8.9.1's unifier and the gate's Rests
//   read (ClassOf, ConstructedMember, TypeOf, RestingClass; O-639 (e) A1c, R7-M271).
// - Inputs: the view's chain of valid Constraint environments: positive identity premises and their availability (R7-C2e1's
//   Completion), its written projection facts (DirectFacts; a supplied fact seeds nothing, R7-M248, but for the subject of a Semantics fact) and a head scope's Types; the Origin declarations'
//   relations and completion; the pairs' admitted sets, which read the view's Semantics facts by this very table as it stands (SemanticsClasses), so a pair
//   that they leave owner alone is a ground of its rounds (IdentityClasses.PairGrounds; PLAN G4070); the images ContractTypes left unresolved on a record, a reached limit's as its
//   rested projection (BoundTypeKind.RestedProjection), a Language record's in its column (contractRests), which IdentityPremiseErrorRead
//   reads as a failed input (ContractRestRead; O-639 (e) A2, A4-2; the owner's O-690 (a) and O-691 (a); DECISIONS R7-M271, R7-M275).
// - Outputs: per view and pass, the classes (ClassesOf) and their Completion (DECISIONS R7-M20's W7); Proven; the premise error; the
//   own premise clauses holding its group records (HoldsGroupRecord), whose declaration's frame is their own check: its failures and
//   reads of them are no prerequisites (ChecksOwnSite, read by VerifyConformance's conformance use alike), though
//   its proofs read the error as their limit while its records stand at its clauses or its supplier (IdentityPremiseErrorRead); for a
//   declaration resting on its records, their site (its identity rest, R7-E5 rest-0, the cause queries' one answer for it): a declaration
//   rests on its own premise error only through that site, and only until it has a record of its own (R7-C3 C3d, F's rulings C3d-R1,
//   C3d-R2; IsUnresolvedRest); a
//   Type's key in a table (ClassKey: a parameter's or projection's class's least parameter or projection by a total structural order,
//   Representative, or the Type over its components' keys; c2-4: a constructed member keys to its class's Representative, so
//   every member's premise rows are the class's, joined with the Member's closed world by polarity), which relates only what Proven relates (a class in state One with complete meets, whatever the
//   table's finality) and which ContractSolver's supply and the premise graph (AddKeyPremises) alone read: no reader receives a key as a Type; such a class's Member (the
//   same scan: its constructor member as the cycle marking counts it, closed first, R7-C2c2 c2-4, c2-4b), which the atom judges take as their subject (MemberOf) and
//   IdentityRefuted reads; whether two Types are known to differ at a corresponding position (IdentityRefuted: the classes'
//   Refuted, SPEC 8.2.3's Refuted read by the one table their premise meets read, Meet; an abstract Type by proper parts, up to
//   structure; a conformance's instance in the conforming Type's terms, the required side in the scope's), which the Contract
//   judge's paths and the Callable judge's signature read before they refute (PLAN G866).
// - Invariants: the classes are a function of the premise set and the seeds and, in an inference's view, RS and the held agreements
//   read under the request's hold (union by the smaller index, states from the round that
//   joins nothing; a node a binding ground adds records its least derivation, Derive, so the closure limit reads no premise or round
//   order, R7-M248); one finality rule per class (final unless a meet rests on an Origin "no" while a declaration it read is not complete or the
//   premise environment cannot be rented); a view has one table, whatever is asked of it (ClassesOf), and only a Final
//   table is kept, by SerialOf, for one publication, with the first
//   proof limit its build wrote, which each read joins (W6), a table that is not being rebuilt per read: the provisional path costs
//   reads times the view's premise nodes (the reads include the premise clauses' own, so it is quadratic in the premises and linear
//   in the uses); warm 0 B (pooled tables).
// - Prohibitions: no premise is withheld, ranked or chosen by order, and no mode parameter; no judgment inside the closure but the
//   attribute domains', which read no identity (an Origin's premises that ask for the table in hand get none: ReadingOf), and the binding grounds' held agreements (SelectedBindings' gate: HeldAgreement under
//   the reader's hold, another scope's table; R7-M271), and an inherited rival's eligibility (HeadMatch's VerifyConformance: its held
//   entry, or its verification, whose tables are other scopes' and a re-entered build of which answers nothing, ClassesOf; O-639 (e)
//   A1e); an erroneous class proves nothing and makes its declaration's context no failed one.
public sealed partial class Binding
{
    // Per view scope and Limited bit (HeadClasses), its table with the serial it is kept for (-1: kept, not memoized) and the first proof limit its build
    // wrote (W6), rebuilt in place at its next read (ReadingOf).
    private readonly Dictionary<(BindingScope Scope, bool Limited), (int Serial, IdentityClasses Classes, ICheckCause? Limit)> identityClasses = new();
    private readonly HashSet<BindingScope> identityBuilding = new(ReferenceEqualityComparer.Instance);
    // A scope's recorded premise error, written by the validation step (RecordIdentityPremiseError, the one recorder of the classes' errors)
    // and by JudgeContractSelves (a Contract that the Type its Self is does not meet) before the first record, once per pass: whether it is
    // the owner's failure (the owner had none before it), whether an own class reached the closure limit, and the site of its first record
    // when the owner rests on its records (R7-C3 C3d: no record at the owner and no failure of its own; an own clause or the supplier, the
    // owner's published cause, written as its identity rest, and the owner's own checks are its readers), else null; and its own premise
    // clauses holding a group record, a range of identityClauses (HoldsGroupRecord).
    private readonly Dictionary<BindingScope, (bool Own, bool Limited, Koto? Site, (int Start, int Count) Clauses)> identityRecorded = new(ReferenceEqualityComparer.Instance);
    private readonly List<(int Group, byte State)> identityGroups = new(); // OwnError's own error groups (R7-C3 C3d), a stack of ranges
    private readonly List<Koto> identityClauses = new(); // identityRecorded's clause ranges, reused between passes
    private readonly Stack<IdentityClasses> identityPool = new();
    private readonly List<IdentityClasses> identityLent = new();
    private readonly List<IdentityRow> identityRows = new(); // the readings' rows while their tables are built, a stack of ranges
    private readonly List<BoundType> identitySeeds = new(); // a reading's seeds while its table is built (AddViewSeeds), a stack of ranges

    private readonly List<BoundType> identityParts = new(); // AddAbstractParts' Types, a stack of ranges

    // The scaling rows' measures: the nodes the identity classes added in this compilation, ClassKey's steps, the class members
    // its Representative scanned and the pairs Same compared.
    internal int IdentityClassWork { get; private set; }

    internal long IdentityKeyWork { get; private set; }

    // A row of an identity table (ClassesOver; SPEC 8.2.3's grounds): the identity premise `Fact`. A fact of a view's chain names its environment
    // (Environment: read there, as every premise is, AvailableConstraintFact); one that StatedClasses says stands and names none.
    private readonly record struct IdentityRow(BoundConstraint Fact, ConstraintEnvironment? Environment);

    // SPEC 8.2.3: whether a Type-identity premise of any subject is available in `scope` or an enclosing scope (HasTypeIdentity).
    internal static bool HasTypeIdentity(BindingScope scope)
    {
        for (var current = scope; current is not null; current = current.Parent)
        {
            if (current.Constraints is { HasTypeIdentity: true })
            {
                return true;
            }
        }

        return false;
    }

    // R7-M248 (SPEC 8.2.3): the class domain, where a view's requests key by identity classes: an identity premise or a projection fact
    // (a fact with an associated projection in a part, BoundConstraint.HasAssociatedProjection) in the view's chain. RequestClasses reads
    // it, and Supply's consult from O-639 (e) U5 (design-b3 §2.2 (2)).
    private static bool HasClassDomain(BindingScope scope)
    {
        for (var current = scope; current is not null; current = current.Parent)
        {
            if (current.Constraints is { HasTypeIdentity: true } or { HasAssociatedProjection: true })
            {
                return true;
            }
        }

        return false;
    }

    // SPEC 8.3.3 Limits: the scope whose record a view that holds a cut supply rests on (ConstraintEnvironment.Cut), or none.
    private static BindingScope? CutAt(BindingScope scope)
    {
        var current = scope;
        while (current is { Constraints: null or { Cut: null } })
        {
            current = current.Parent;
        }

        return current?.Constraints!.Cut;
    }

    // SPEC 10.1: what an identity in `scope` compares of an Origin before any relation is asked: itself; in a selection's view one and the
    // same for each that no Function Type quantifies. The one member that says which Origins are one there: OriginsAgree and the classes'
    // congruence ask it.
    private static BoundOrigin? OriginKey(BoundOrigin? origin, BindingScope scope)
        => scope.ReadsNoOrigin && origin is { IsPerCall: false } ? BoundOrigin.Static : origin;

    // The one keep rule of what was formed under `serial` (R7-M20): kept while the scope's view is the one the serial names (-1 names
    // none): a table built for a reading is kept only when Final and the serial is unchanged across its build (C-b, R3.1).
    private static bool Keeps(BindingScope scope, int serial) => SerialOf(scope) == serial;

    // SPEC 8.2.3, 8.3.3 Limits, 23.1.2 (the owner's O-690 (a); DECISIONS R7-M275): the record of the first rested projection in `type`
    // (BoundTypeKind.RestedProjection, its Rest: a reached limit's record), components in order; none where it holds none
    // (BoundType.ContainsRested, read first). The form's reading per Type: the node publisher (BindAndAdaptNode) and the any-rest reading
    // (ContractRestRead); its reading per part is the part's own kind (R9's HeldSide, the request's extraction, the capability judge).
    private static Koto? RestOf(BoundType? type)
    {
        if (type is not { ContainsRested: true })
        {
            return null;
        }

        if (type.Kind == BoundTypeKind.RestedProjection)
        {
            return type.Rest;
        }

        foreach (var component in (BoundType[])type.Components)
        {
            if (RestOf(component) is { } rest)
            {
                return rest;
            }
        }

        return null;
    }

    // SPEC 15.6.5, DECISIONS R8-M56 (PLAN G2790 A): the body that holds `scope`, at which its identity table reads its Origins, one per table
    // (a function of the scope): a function's own scope, named or anonymous, its Body or ExpressionBody (as JudgedAt reads it; never the
    // function, whose BodyOwner is the body around it), and an owner inside a body that owner; none for a declaration's frame (a Type, a
    // Contract, a bodyless function, a conditional conformance, a clause of a declaration), which reads the declarations alone, a Type
    // declared in a body included (a nested signature reads the region itself, SPEC 15.3.4).
    private static Koto? ScopeBody(BindingScope scope)
    {
        if (scope.Owner is FunctionKoto function)
        {
            return (Koto?)function.Body ?? function.ExpressionBody;
        }

        for (var (child, node) = (scope.Owner, scope.Owner.Parent); child is not DeclarationKoto && node is not null; (child, node) = (node, node.Parent))
        {
            if (node is FunctionKoto holder)
            {
                return ReferenceEquals(child, holder.Body) || ReferenceEquals(child, holder.ExpressionBody) ? scope.Owner : null;
            }
        }

        return null;
    }

    // Whether the view holds a Semantics fact that is `asked`.
    private static bool StatesSemantics(BindingScope scope, Func<BoundConstraint, BoundType, bool> asked)
    {
        for (var current = scope; current is not null; current = current.Parent)
        {
            for (var i = 0; current.Constraints is { } environment && i < environment.SemanticsFacts.Count; i++)
            {
                if (asked(environment.SemanticsFacts[i], SemanticsSubject(environment.SemanticsFacts[i])!))
                {
                    return true;
                }
            }
        }

        return false;
    }

    // A publication starts (ContractSolver's ForgetKeptTables): every memoized table is rebuilt in place at its view's next read.
    private void ForgetIdentityClasses()
    {
        foreach (var key in this.identityClasses.Keys)
        {
            CollectionsMarshal.GetValueRefOrNullRef(this.identityClasses, key).Serial = -1;
        }
    }

    // The pass's tables go back to the pool (ResetCapabilities); each keeps its capacity.
    private void ResetIdentityClasses()
    {
        foreach (var classes in this.identityLent)
        {
            this.identityPool.Push(classes);
        }

        this.identityLent.Clear();
        this.identityClasses.Clear();
        this.identityRecorded.Clear();
        this.identityClauses.Clear();
    }

    // SPEC 8.2.3, 8.3.2, 8.3.3 Limits: the table of the view `scope` and its Completion: the classes of its chain's identity facts, which hold what the
    // Contract premises supply at every depth (ExpandScopeContractPremises), so nothing that is asked changes it. It is Limited where a scope of the view is
    // cut (CutAt), which its judge alone reads (ReadIdentityLimit). A re-entered build answers nothing (Provisional).
    private IdentityClasses? ClassesOf(BindingScope scope, out Completion completion) => this.ReadingOf(scope, false, out completion);

    // SPEC 8.2.3, 8.3.4: the classes by which a Semantics fact of the view speaks of another Type than its own (SpeaksOf): none where no fact can. A table
    // that asks (InUse), the view's or its head's cut one, is read as it stands: its rounds ask again (IdentityClasses.PairGrounds).
    private IdentityClasses? SemanticsClasses(BindingScope scope)
        => !HasClassDomain(scope) || !StatesSemantics(scope, SpeaksByClass) ? null
            : this.identityClasses.GetValueOrDefault((scope, true)).Classes is { InUse: true } cut ? cut
            : this.identityClasses.GetValueOrDefault((scope, false)).Classes is { } held && (held.InUse || this.identityBuilding.Contains(scope)) ? held
            : this.ClassesOf(scope, out _);

    // W4: the Completion of what a pair layer's set makes of it in `scope` (OwnerTarget, WithoutOwnerLayer): that of the classes that the set is read by.
    private Completion SetCompletion(BoundType layer, BindingScope scope)
        => !layer.IsPairLayer || this.SemanticsClasses(scope) is not { } classes ? Completion.Complete
            : this.identityBuilding.Contains(scope) ? Completion.Provisional : classes.Completion;

    // The Types of `type` with an abstract part (each once, appended to identityParts from `start`), among them its dependent abstract
    // parts (a parameter or projection at any part, BoundType.IsAbstractType). It keeps no query state (a linear test over the Types
    // met, a few), so a reading inside another walk's part query (visitedParts) leaves that query intact.
    private void AddAbstractParts(BoundType? type, int start)
    {
        if (type is not { HasAbstractPart: true } || this.identityParts.IndexOf(type, start, this.identityParts.Count - start) >= 0)
        {
            return;
        }

        this.identityParts.Add(type); // every Type met once, so a shared component is walked once
        for (var i = 0; i < type.Components.Count; i++)
        {
            this.AddAbstractParts(type.Components[i], start);
        }
    }

    // The one keep step of a view's table (ClassesOver), marked Limited also where `limited` is set, a table of its own (HeadClasses). It is
    // rebuilt in place at its next read unless a build is nested in another (a reader may hold it), and memoized only when Final and the serial is
    // unchanged across its build (Keeps). A re-entered build answers nothing (Provisional), and so does a table that is not memoized and is asked for by
    // its own reader: a meet asks for an Origin, whose premises read the view's classes (AddKeyPremises).
    private IdentityClasses? ReadingOf(BindingScope scope, bool limited, out Completion completion)
    {
        var serial = SerialOf(scope);
        var kept = this.identityClasses.GetValueOrDefault((scope, limited));
        if (kept.Classes is { } held && kept.Serial == serial)
        {
            this.ScopeReads.Limit ??= kept.Limit; // W6: the limit its build wrote
            completion = held.Completion;
            return held;
        }

        completion = Completion.Provisional;
        if (kept.Classes is { Reading: true } || !this.identityBuilding.Add(scope))
        {
            return null;
        }

        var (rows, seeds) = (this.identityRows.Count, this.identitySeeds.Count);
        try
        {
            var classes = kept.Classes is { } reused && this.identityBuilding.Count == 1 ? reused : this.RentClasses();
            var outer = this.SetAsideLimit(); // The build's own first limit is the table's (W6).
            this.AddViewRows(scope);
            this.AddViewSeeds(scope);
            this.identityClasses[(scope, limited)] = (-1, classes, null); // What its own rounds ask of a pair is read in it (SemanticsClasses).
            this.ClassesOver(classes, scope, this.identityRows, rows, seeds);
            if (limited || CutAt(scope) is not null)
            {
                classes.MarkLimited();
            }

            var limit = this.TakeOwnLimit(outer);
            completion = classes.Completion;
            this.identityClasses[(scope, limited)] = (classes.Final && Keeps(scope, serial) ? serial : -1, classes, limit); // -1: kept, not memoized
            return classes;
        }
        finally
        {
            this.identityRows.RemoveRange(rows, this.identityRows.Count - rows);
            this.identitySeeds.RemoveRange(seeds, this.identitySeeds.Count - seeds);
            this.identityBuilding.Remove(scope);
        }
    }

    // A table from the pool, lent for the pass (ResetIdentityClasses returns it).
    private IdentityClasses RentClasses()
    {
        var classes = this.identityPool.Count != 0 ? this.identityPool.Pop() : new IdentityClasses(this);
        this.identityLent.Add(classes);
        return classes;
    }

    // The identity limit (SPEC 8.3.3, 23.1.1; DECISIONS R7-M38, BU-22; G1406-64). Owner: Binding.TypeIdentity, over Proofs' RefuseProof.
    // Input: the reading a judgment's own answer read (the IdentityClasses of IdentityRead, FirstRows, PremiseRows or
    // SearchAssociatedUse.Classes), Limited where a scope of the view is cut (CutAt), whose declaration's refusal it then is, or a head's table is (HeadClasses).
    // Output: false, and nothing, unless the reading is Limited; then true, and the declaration's one refusal reached at `node`
    // (RefuseProof; `node` rests on it where the refusal's node is another, rule W).
    // Callers: a judgment's record writer, where its own answer is Refuted, Unknown or a miss (none, several), before its decided record,
    // which it then omits (RecordTypeMismatch's form); in the proof channel the judge itself with no node, whose answer joins as L and
    // settles as R7-M38 says; a requirement's own judge outside a proof (ContractAgreement's KeyRefused, O-639 (e) OE-189) with no node and
    // no frame open, so the refusal settles at once at the declaration as that requirement's record, which keeps its context (RefusedAt),
    // and the requirement's record writers rest their nodes by the first form where their answer reads it.
    // Invariants: one refusal a declaration and limit, recorded once and only while the pass produces; a Proven answer read beside a
    // Limited reading stands, and past a head's bound nothing is recorded for it; a cut scope's declaration has its record already, whatever its uses
    // read (ExpandScopeContractPremises), so here a node only comes to rest on that record. Prohibited: a reader or search step
    // refusing (FirstRows, PremiseRows, TryCallable, RequirementMember, FindAssociated), except ContractTypeCore's Member arm and ProjectionSpecification's route
    // over a closed table whose own-selection read passed PremiseClosureLimit (RefuseProof at the query's or reading scope; the owner's
    // O-652 (a); the route since O-639 (e) A4-2); a choice between valid alternatives
    // refusing (its later verdict refuses); a Language record beside the refusal for the same answer. ArchitectureRulesTest's "Callers
    // of the identity limit" lists every caller.
    private bool ReadIdentityLimit(Koto? node, BindingScope scope, IdentityClasses? classes)
    {
        if (classes is not { Limited: true })
        {
            return false;
        }

        if (this.RefuseProof(CutAt(scope) ?? scope, BindingRequirement.AnalysisLimit) is { } refused && node is not null && !ReferenceEquals(refused, node))
        {
            this.RestOnPart(node, refused);
        }

        return true;
    }

    // The one identity table builder (SPEC 8.2.3): `classes` opened for `scope`, its premises the `rows` from `start` in their order, which Members' index
    // order and the premise error's groups read (IdentityRow: a view's are AddViewRows'), then the reading's seeds (identitySeeds from `seeds`), nodes that
    // join nothing (R7-M248), then closed; its nodes are counted in IdentityClassWork.
    // The caller holds the re-entry guard (identityBuilding) and owns the table.
    private IdentityClasses ClassesOver(IdentityClasses classes, BindingScope scope, List<IdentityRow> rows, int start, int seeds)
    {
        classes.Open(scope);

        // A nested build reads its own range past these rows and removes it before it returns, so the index stays this table's.
        for (var r = start; r < rows.Count; r++)
        {
            if (rows[r].Environment is { } environment)
            {
                this.ApplyIdentityPremise(classes, environment, rows[r].Fact);
            }
            else
            {
                classes.Premise(rows[r].Fact.Subject!, rows[r].Fact.RequiredType!, Completion.Complete);
            }
        }

        // R7-M248: the reading's seeds (AddViewSeeds) after every premise row, nodes that join nothing; a nested build reads and removes
        // its own range past these before it returns, as with rows.
        for (var s = seeds; s < this.identitySeeds.Count; s++)
        {
            classes.Seed(this.identitySeeds[s]);
        }

        classes.Close();
        this.IdentityClassWork += classes.Work;
        return classes;
    }

    // A view's rows (ClassesOf): each TypeIdentity fact of its chain, in the chain's order (innermost scope first, each environment in
    // its order), read in its environment, so the view's table holds every available
    // identity premise of its chain in that order (ApplyIdentityPremise). Appended to identityRows; the caller removes its range.
    // Its availability is the fact's, read where it is applied (e2-7 fact (e)).
    private void AddViewRows(BindingScope scope)
    {
        for (var current = scope; current is not null; current = current.Parent)
        {
            if (current.Constraints is not { } environment)
            {
                continue;
            }

            foreach (var fact in environment.IdentityFacts)
            {
                this.identityRows.Add(new(fact, environment));
            }
        }
    }

    // R7-M248 (SPEC 8.2.3: identity holds "inside any Type (a projection's subject and Contract arguments included)"): each written fact
    // of the view's chain (DirectFacts) with an associated projection that is no identity premise gives the Types its table seeds
    // (IdentityClasses.SeedTypes), after every premise row (ClassesOver). A supplied fact is no seed: a Contract's clause, bound or
    // refinement instantiated at a premise, whose Types the rows walk reaches from that premise (row (2)); a Type only a supply forms is
    // O-639 (e) U5's. A seed reads no premise verdict (SPEC 8.3.3: whether a limit is reached never depends on the order of checks; the
    // validation step reads this table before it judges the facts) and no availability (a seed asserts nothing). Each environment then
    // gives its head Types (ConstraintEnvironment.HeadTypes, O-639 (e) A1a r1.5: a joint head scope's or a Type head's, written by their builders,
    // JointHeadScope and TypeHeadScope).
    // Appended to identitySeeds; the caller removes its range.
    private void AddViewSeeds(BindingScope scope)
    {
        for (var current = scope; current is not null; current = current.Parent)
        {
            if (current.Constraints is not { } environment)
            {
                continue;
            }

            if (environment.HasAssociatedProjection)
            {
                foreach (var fact in environment.DirectFacts)
                {
                    if (fact is { HasAssociatedProjection: true, Kind: not ConstraintKind.TypeIdentity })
                    {
                        IdentityClasses.SeedTypes(fact, this.identitySeeds);
                    }
                }
            }

            foreach (var fact in environment.SemanticsFacts)
            {
                if (SemanticsSubject(fact) is { IsPairLayer: false, HasAbstractPart: true } subject)
                {
                    this.identitySeeds.Add(subject); // SPEC 8.3.4: it speaks of each pair of its class, supplied too (SpeaksOf).
                }
            }

            if (environment.HeadTypes is { } types)
            {
                this.identitySeeds.AddRange(types);
            }
        }
    }

    // One identity premise of an environment into a table: an available one joins its sides.
    private void ApplyIdentityPremise(IdentityClasses classes, ConstraintEnvironment environment, BoundConstraint fact)
    {
        if (fact is not { Subject: { } subject, RequiredType: { } required })
        {
            return;
        }

        if (this.AvailableConstraintFact(environment, fact, out var availability))
        {
            classes.Premise(subject, required, availability);
        }
        else
        {
            // An unavailable premise is read with its read's Completion (W6): Provisional where a derived one a Pending source may
            // still supply (the classes may grow), so the table is not Final (W7): not memoized, and the view's requests keep no entry
            // or rows (RowsRequest). A read that consulted a failure (a failed premise, its derived failure, a failed source) is
            // final: its limit is the table's (ClassesOf), joined at each read.
            classes.Read(availability);
        }
    }

    // G1406-58/-59/-60/-62 (SPEC 8.2.3, 8.3.3; G1406-26 D1): the reading for the limit of an identity answer for `a` and `b`, refused
    // where it is Limited (ReadIdentityLimit): `classes`, the table the answer read in the view (ClassesOf over both), or none (null)
    // where the answer rests on no cut: no table; two identical Types (Proven); known heads that differ (IdentityClasses.Distinct,
    // Refuted); a written form `a` (null) at a known head (IdentityClasses.Known), whose check read the head and its arity alone; and an
    // answer resting on a premise error (IdentityPremiseErrorRead: the error, not the limit). Its readers are the judges (IdentityProven,
    // IdentityRefuted), whose verdicts read the table itself, and the mismatch writer (RecordTypeMismatch).
    private IdentityClasses? IdentityRead(BindingScope scope, BoundType? a, BoundType b, IdentityClasses? classes)
        => classes is null || (a is null ? IdentityClasses.Known(b) : this.SameCompleteType(a, b) || IdentityClasses.Distinct(this.types, a, b)) ||
            this.IdentityPremiseErrorRead(scope, a, b) is not null ? null : classes;

    // SPEC 8.2.3: `a is b` holds in the view when the two are one complete Type, or the classes of its reading make them one (Verdict's
    // Proven); a provisional class, or one whose state is an error, proves nothing. The reading is RequestClasses': over a and b where the view's chain can
    // hold an identity; elsewhere no premise joins two Types, so only two that differ in Origins alone (one erased Type) can be one, each
    // pair of Origins proven equal (15.6.5, OriginsAgree), and the base table answers. `read` is the answer's reading for the limit
    // (IdentityRead): a judge that leaves the judgment unproven passes it to ReadIdentityLimit (G1406-11 C-a). It never refuses, so a
    // branch that reads it records nothing of its own (C3). Each region of the scope's body with a value is read as it, as OriginsAgree reads one.
    private bool IdentityProven(BoundType a, BoundType b, BindingScope scope, out IdentityClasses? read)
    {
        read = null;
        (a, b) = (this.RegionValuesAt(a, JudgedAt(scope)), this.RegionValuesAt(b, JudgedAt(scope)));
        return this.SameCompleteType(a, b) ||
            ((HasTypeIdentity(scope) || ReferenceEquals(this.types.Erase(a), this.types.Erase(b))) &&
            this.ClassesOf(scope, out _) is { } classes && this.ClassesProven(a, b, scope, classes, out read));
    }

    // SPEC 15.6.4 ("Storage of an abstract Type can hold such a value only where the premises make it one"; DECISIONS R7-M306): whether
    // some body of the view's declaration can make `a` and `b` one Type, their Origins set aside: one class of the view's whole premises
    // (IdentityClasses.OriginsAside). A body may go through any spelling of its scope, so no reading chosen by the two Types answers no. A
    // view whose table is being built answers true ("an unproven absence of retention never permits access"); a Limited table's true is
    // never read (PremiseClassesOf). It proves nothing and records nothing. Its readers are Identical and InForm (Binding.Retention.Rows.cs).
    private bool OneButForOrigins(BoundType a, BoundType b, BindingScope scope)
        => HasTypeIdentity(scope) && (this.PremiseClassesOf(a, b, scope) is not { } classes || classes.Same(this.types.Erase(a), this.types.Erase(b)));

    // The same question as a proof (PLAN G2648, part 1): one Type as written, their Origins set aside, or one class of the view's whole premises;
    // a table being built or Limited proves nothing. Its one reader is One (Binding.Retention.Handed.Filled.cs) and leaves with it.
    private bool ProvenButForOrigins(BoundType a, BoundType b, BindingScope scope)
        => this.SameCompleteType(this.types.Erase(a), this.types.Erase(b)) ||
            (HasTypeIdentity(scope) && this.PremiseClassesOf(a, b, scope) is { } classes && classes.Same(this.types.Erase(a), this.types.Erase(b)));

    // SPEC 15.3.5, Virtual slots (PLAN G3474): whether two Types of one structure are shown to be one whatever their free Origins, those that no
    // Function Type in them quantifies: their quantification structures agree (8.2.3's Function row). Where neither has a per-call Origin there is
    // nothing to compare, and no table is asked; one with a table being built is not shown. Its one reader is the Type relation (RelationWalk).
    private bool OneButForFreeOrigins(BoundType a, BoundType b, BindingScope scope)
        => (!this.HoldsQuantified(a) && !this.HoldsQuantified(b)) || this.ClassesOf(scope, out _)?.SameButForFreeOrigins(a, b) == true;

    // Whether a Function Type in it quantifies an Origin; a rigid atom, which stands for one while two Types are compared, is none.
    private bool HoldsQuantified(BoundType type) => Array.Exists(this.SummaryOf(type).Nodes, static x => x is { Kind: not OriginKind.Intersection, IsRigid: false, IsPerCall: true });

    // The constructed forms, Origins erased, that a body of the view can give a value of a declared Type in the same classes, appended to
    // `into`; none where the classes answer every pair (OneButForOrigins). Its one reader is FormRun (Binding.Retention.Storage.cs).
    private void PremiseForms(BoundType type, BindingScope scope, List<BoundType> into)
    {
        if (type.IsAbstractType && HasTypeIdentity(scope) && this.PremiseClassesOf(type, type, scope) is { } classes)
        {
            var root = classes.ClassOf(this.types.Erase(type));
            for (var m = root < 0 ? -1 : classes.ConstructedMember(root, -1); m >= 0; m = classes.ConstructedMember(root, m))
            {
                into.Add(classes.TypeOf(m));
            }
        }
    }

    // The view's whole premises, Origins set aside (IdentityClasses.OriginsAside over the base reading, which asks no closure), holding
    // `a` and `b`; none while a table of the view is being built. A limit never decides retention (F's ruling 10; AGENTS Diagnostics): a
    // Limited table (a binding ground cut) gives none and makes the retention computation reading it
    // Unsupported (retentionUnsupported: a located Unsupported_Kd at its call, CallRetention.Unsupported), the one reader of Limited.
    private IdentityClasses? PremiseClassesOf(BoundType a, BoundType b, BindingScope scope)
    {
        if (this.ClassesOf(scope, out _) is not { } view || !this.identityBuilding.Add(scope))
        {
            return null;
        }

        try
        {
            var classes = view.OriginsAside(this.types.Erase(a), this.types.Erase(b));
            this.retentionUnsupported |= classes.Limited;
            return classes.Limited ? null : classes;
        }
        finally
        {
            this.identityBuilding.Remove(scope);
        }
    }

    // The verdict of `classes`, its caller's table over `a` and `b` in `scope` (ClassesOf), on `a is b`: Same (a class in state One);
    // where they leave it unproven, the premise error's read and the reading for the limit (IdentityRead). Each caller answers a
    // re-entered build itself (IdentityProven: nothing; HeadIdentityProven: InternalInvariant, HeadClasses).
    private bool ClassesProven(BoundType a, BoundType b, BindingScope scope, IdentityClasses classes, out IdentityClasses? read)
    {
        read = null;
        if (classes.Same(a, b, leaves: false, out _, out var rests))
        {
            return true;
        }

        if (rests is not null)
        {
            this.ScopeReads.Limit ??= this.ConstraintScope(rests).FailedCause(rests); // SPEC 23.1.2: one Type but for an Origin that failed
            return false;
        }

        this.ReadIdentityPremiseError(scope, a, b);
        read = this.IdentityRead(scope, a, b, classes);
        return false;
    }

    // SPEC 8.2.3 (revised (4): a head scope's Types; grounds), 8.5.5, 8.9.2 (14b) (O-639 (e) A1a; DECISIONS R7-M272): `a is b` in a head
    // scope (HeadScope, JointHeadScope), the Types as stored (written): one complete Type, or one class of the head scope's classes, whose
    // nodes are its premises' Types and its Types (r1.5: ConstraintEnvironment.HeadTypes; a joint head's are the pair's bindings and its
    // connective atoms' Types), and whose grounds are its identity premises, the bindings SelectedBindings gives its projection nodes and,
    // through its Owner, D's Origin clauses. No premise gate: a head's Types are not normalized, so a selected binding or an Origin
    // relation joins two Types in a head with no identity premise; the table is read only where the two are not one complete Type. `read`
    // is the answer's reading for the limit: AssociatedTypesAgree's record writer passes it to ReadIdentityLimit; SameEvidence answers
    // Unknown over a Limited one, which DecideAtLimit decides as the component's InferenceStates record (PLAN G1887). Readers:
    // ContractAgreement's AssociatedTypesAgree and AssociatedInference's SameEvidence (O-639 (e) AD); its verdict over a caller's table,
    // ClassesProven, also ContractAgreement's ReferencesRelate (O-639 (e) A1b).
    private bool HeadIdentityProven(BoundType a, BoundType b, BindingScope head, out IdentityClasses? read)
    {
        read = null;
        return this.SameCompleteType(a, b) || this.ClassesProven(a, b, head, this.HeadClasses(head), out read);
    }

    // The table a head scope's reading reads: ClassesOf, where a reading makes no node (r1.5): the compared Types are nodes because they are the head's Types (HeadTypes, seeded in
    // every reading of the view), so their projection nodes ground. A head scope has no validation step, so no declaration records a
    // class its table cuts at the closure limit and no reading rests on one (IdentityPremiseErrorRead): such a table (Cut) is read as the
    // head's Limited reading, ReadingOf's key with the Limited bit (SPEC 8.3.3 Limits; OE-114 item 2, OE-117 item 3 (5)): a
    // table of its own, so the base reading the view's other readers share (ContractSolver's RowsRequest in AD's per-(path, key) heads) is never
    // marked. So an answer left unproven over it is the declaration's refusal
    // (ReadIdentityLimit: AssociatedTypesAgree's Unknown, the pair's Error) or SameEvidence's Unknown (DecideAtLimit's InferenceStates
    // record at the component's least use, PLAN G1887), an atom reads Refuted there only where known heads differ
    // (ClassesRefuted), and Proven answers and Conflict classes stand: the pair is compared, or the limit recorded. A re-entered build is a
    // broken contract, never an answer: a build reaches no read of its own head scope: a nested evaluation reads another entry's (A1c's
    // per-(pair, key) scopes; A1b's, AD's per C3, C4). Readers: HeadIdentityProven, HeadIdentityReading, ContractAgreement's HeadsNeverMeet
    // and ReferencesRelate.
    private IdentityClasses HeadClasses(BindingScope head)
    {
        var classes = this.ClassesOf(head, out _);
        if (classes is { Cut: true, Limited: false })
        {
            classes = this.ReadingOf(head, limited: true, out _);
        }

        return classes ?? throw new InvalidOperationException("A head scope's table re-entered its own build (InternalInvariant; O-639 (e)).");
    }

    // SPEC 8.3.2 (Concrete judgment, Exact assumption), 8.2.3 (O-639 (e) A1a): the identity atom `x is u` of a head premise read in
    // `head`: Proven where the two are one (one complete Type, or Same in the table over both, HeadClasses), Refuted where that table
    // refutes them (ClassesRefuted, IdentityRefuted's rule), else Unknown. No head in Conflict reaches it: HeadsNeverMeet exits on that
    // base table first, and asking makes no node in a head. Reader: ContractAgreement's HeadReading, which combines the connectives over
    // such atoms.
    private ConstraintProof HeadIdentityReading(BoundType x, BoundType u, BindingScope head)
    {
        if (this.SameCompleteType(x, u))
        {
            return ConstraintProof.Proven;
        }

        var classes = this.HeadClasses(head);
        return classes.Same(x, u) ? ConstraintProof.Proven : this.ClassesRefuted(classes, x, u) ? ConstraintProof.Refuted : ConstraintProof.Unknown;
    }

    // SPEC 8.2.3 (Refuted), 8.3.2 ("absence of proof is not enough"; "Unbound Types ... are never negative results"): whether two
    // Types are known to differ at a corresponding position in the view, both in the scope's terms (a conformance's instance reads its
    // declaration's Self as the conforming Type already, ConformanceInstance, so a Self it carries from the scope stays the scope's, SPEC
    // 8.4, 8.6.1), completed projections first (ContractType); the view's classes judge it by their one table (Refuted). A judge
    // refutes two Types' agreement only so; a pair with no known difference that it cannot prove is Unknown (the Contract judge's
    // paths, the Callable judge's signature), and so is any pair while the view's table is being built, and any pair at a Limited root
    // (SPEC 8.3.3: no Refuted rests on the limited analysis; G1406-11 N1) unless known heads differ (IdentityClasses.Distinct: the
    // answer reads no closure, G1406-26 D1): its judge left Unknown reads the limit of `read`, the answer's reading for the limit
    // (IdentityRead, ReadIdentityLimit; G1406-62: none under a premise error too, which the verdict does not read).
    private bool IdentityRefuted(BoundType a, BoundType b, BindingScope scope, out IdentityClasses? read)
    {
        var (left, right) = (this.ContractType(a, scope), this.ContractType(b, scope));
        var classes = this.ClassesOf(scope, out _);
        read = this.IdentityRead(scope, left, right, classes);
        return classes is not null && this.ClassesRefuted(classes, left, right);
    }

    // The verdict of `classes`, a table over `a` and `b`, that the two are known to differ (IdentityClasses.Refuted), at a Limited reading
    // only where known heads differ (IdentityClasses.Distinct: the answer reads no closure; SPEC 8.3.3, G1406-26 D1). The one copy of
    // that rule; its readers are IdentityRefuted and HeadIdentityReading.
    private bool ClassesRefuted(IdentityClasses classes, BoundType a, BoundType b)
        => (!classes.Limited || IdentityClasses.Distinct(this.types, a, b)) && classes.Refuted(a, b);

    // SPEC 8.2.3 ("an abstract Type ... takes the form its binding, a completed projection or its admitted set fixes"): the members of a
    // Type's identity class in the view, appended to `into`; none without a premise or where the class is erroneous or provisional. The
    // declared counterpart's reader (Binding.Retention.Declared's View, PLAN G823), which chooses no premise: a class's constructed members are one.
    private void IdentityMembers(BoundType type, BindingScope scope, List<BoundType> into)
    {
        if (HasTypeIdentity(scope) && this.ClassesOf(scope, out _) is { } classes)
        {
            classes.Members(type, into);
        }
    }

    // SPEC 8.2.3's premise errors at the validation step: a scope's own final error classes are recorded once per pass, from the evidence
    // available there, as that step's own proofs are; the environment stays valid (its facts stay evidence, and an erroneous class
    // publishes no member). R7-C3 C3d (PLAN G830, G797): one record per own error group (a cycle's component is one), at the last own
    // premise clause with a Type in it (SPEC 8.2.3's example marks that clause); a group no own clause reaches is the supplying
    // declaration's where its own classes hold the supplied clauses erroneous (a Contract for what its Constraints alone cause, reported
    // there, never again at a use), else the owner's. In the Final pass an own error class still waiting for its Origin declarations is
    // the located limit (an Origin attribute the judge could not decide), and a limit (Unsupported, the closure limit) stays the owner's
    // record, as before. e2-7 R3.2: the one recorder of a scope's premise error, once per pass, from its step reading (ClassesOf), whose
    // kinds, worst state, sites and numbering are that one table's; its own error groups are those the parent's step reading does not
    // hold (OwnError over the parent's: a group the parent records is never recorded again in the child, SPEC 8.2.3). No closure
    // records: a group any reading forms in the scope has a side the scope Declares, so its class is in the step's table (R3.2's proof,
    // with the closures' pair rows, G1406-16 B1); a group formed only past a Limited closure's bound is the residual STATUS names, its
    // reader refusing.
    private bool RecordIdentityPremiseError(BindingScope scope, BindingMode mode)
    {
        if (scope.Constraints is not { HasTypeIdentity: true } environment || this.identityRecorded.ContainsKey(scope) ||
            this.ClassesOf(scope, out _) is not { Worst: not IdentityClasses.One } own)
        {
            return false;
        }

        var start = this.identityGroups.Count;
        try
        {
            var (worst, waiting, limited) = own.OwnError(scope.Parent is { } parent ? this.ClassesOf(parent, out _) : null, this.identityGroups);
            var failure = worst switch
            {
                IdentityClasses.One when waiting && mode == BindingMode.Final => BindingRequirement.Unsupported,
                IdentityClasses.One => BindingRequirement.None,
                IdentityClasses.Unproven => BindingRequirement.UnprovenConstraint,
                IdentityClasses.Unsupported => BindingRequirement.Unsupported,
                IdentityClasses.Limit => BindingRequirement.AnalysisLimit, // R7-C2c2 c2-4: the binding grounds' closure limit (SPEC 8.3.3)
                _ => BindingRequirement.InvalidConstraint,
            };

            if (failure == BindingRequirement.None)
            {
                return false;
            }

            var owned = this.RecordedFailure(scope.Owner) == BindingRequirement.None;
            var clauses = this.identityClauses.Count;
            this.identityRecorded.Add(scope, (owned, limited, null, (clauses, 0)));
            if (failure is BindingRequirement.AnalysisLimit or BindingRequirement.Unsupported)
            {
                this.RecordNumbered(scope.Owner, failure, []); // a problem of its own where the owner's first failure is another check's (SPEC 23.1.2)
                return true;
            }

            this.RecordErrorGroups(scope, environment, own, start);
            return true;
        }
        finally
        {
            this.identityGroups.RemoveRange(start, this.identityGroups.Count - start);
        }
    }

    // R7-C3 C3d (PLAN G830, G797; SPEC 8.2.3, 23.1.2): the step's own error groups (identityGroups past `start`, OwnError's over `own`,
    // the step reading), recorded after the scope's entry. Each group in an error state is its own problem beside any failure of its
    // site: at the last own premise clause reaching it (PremiseErrorClause), else at its supplier where the supplier holds it erroneous
    // (PremiseErrorSupplier: the supplier's own record stands, none here), else at the owner; RecordNumbered numbers the records at one
    // site. A group in a limit state beside a worse one stays behind the worst. Each clause site is published in the entry's clause range
    // before its record, which AddProblem may read in an open frame (HoldsGroupRecord).
    private void RecordErrorGroups(BindingScope scope, ConstraintEnvironment environment, IdentityClasses own, int start)
    {
        var (owned, limited, _, (clauses, _)) = this.identityRecorded[scope];
        Koto? first = null;
        var atOwner = false;
        for (var i = start; i < this.identityGroups.Count; i++)
        {
            var (group, state) = this.identityGroups[i];
            if (state < IdentityClasses.Unproven)
            {
                continue;
            }

            Koto? site = this.PremiseErrorClause(scope, environment, own, group);
            if (site is null && this.PremiseErrorSupplier(scope, own, group) is { } supplier)
            {
                first ??= supplier;
                continue;
            }

            if (site is not null)
            {
                this.identityClauses.Add(site);
                this.identityRecorded[scope] = (owned, limited, null, (clauses, this.identityClauses.Count - clauses));
            }

            site ??= scope.Owner;
            first ??= site;
            atOwner |= ReferenceEquals(site, scope.Owner);
            // F's C2/C3 rulings 332, 333 (SPEC 8.3.4, 23.1.2, rule W): a group whose meets read a binder's emptied admitted set (PairHead's
            // 8.3.4 Error) read that failed input, so its record rests on the Error's, which the validation step's proof records after
            // this one at the owner of the environment emptying the set (JudgeFacts), read at publication (IsDerived). A group that reads
            // no emptied set is a problem of its own at its site, also where a dependent one stands there (PLAN G1400).
            var emptier = own.EmptiedPair(group) is { } whole ? this.EmptyingOwner(scope, whole) : null;
            this.RecordNumbered(site, state == IdentityClasses.Unproven ? BindingRequirement.UnprovenConstraint : BindingRequirement.InvalidConstraint, emptier is null || ReferenceEquals(emptier, site) ? [] : [this.Cause(emptier)]);
            if (emptier is not null && !ReferenceEquals(emptier, site))
            {
                this.AddPendingPrerequisite(site, emptier);
            }
        }

        // F's C2/C3 ruling 331 (B): an owner with no failure and no record of its own is Invalid with no failure and no part, and it rests
        // on the first record's site (its identity rest, R7-E5 rest-0), which the cause queries read while the declaration has no failure
        // of its own and the site is not resolved (IsUnresolvedRest): a use whose proof rests on the declaration stays dependent (SPEC
        // 8.2.3: never again at uses), and the context reader reads no rest, so the owner keeps its context. A record at the owner is its
        // own cause: no site.
        var rest = owned && !atOwner ? first : null;
        this.identityRecorded[scope] = (owned, limited, rest, (clauses, this.identityClauses.Count - clauses));
        if (rest is not null)
        {
            this.SetRecordedState(scope.Owner, BindingState.Invalid);
            this.Rest(scope.Owner, RestRole.Identity, rest);
        }
    }

    // R7-C3 C3d (F's ruling C3d-R1 (A)): whether `clause` is an own premise clause of `declaration` holding a record of its scope's error
    // group (identityRecorded's clause range), so the declaration's frame is that record's own check (ChecksOwnSite), as it is where the
    // record stands at the declaration.
    private bool HoldsGroupRecord(Koto declaration, Koto clause)
    {
        if (this.identityRecorded.Count == 0 || !this.scopes.TryGetValue(declaration, out var scope) || !this.identityRecorded.TryGetValue(scope, out var recorded))
        {
            return false;
        }

        var (start, count) = recorded.Clauses;
        return this.identityClauses.IndexOf(clause, start, count) >= 0;
    }

    // R7-C3 C3d (PLAN G830): an own error group's clause, the last of the owner's premise clauses (its own facts) with a Type in the group.
    private IsKoto? PremiseErrorClause(BindingScope scope, ConstraintEnvironment environment, IdentityClasses own, int group)
    {
        IsKoto? site = null;
        var clauses = scope.Owner is FunctionKoto function ? function.TypeConstraints : scope.Owner is DeclarationContainerKoto container ? container.ConstraintNodes : [];
        for (var i = 0; i < clauses.Count; i++)
        {
            if (clauses[i] is IsKoto clause && HirTables.Constraint(clause) is { } premise && Reaches(premise))
            {
                site = clause;
            }
        }

        return site;

        // A clause's own fact (an And's parts) with its subject, required Type or bound Contract reference reaching the group.
        bool Reaches(BoundConstraint fact)
            => fact.Kind == ConstraintKind.And ? Reaches(fact.Left!) || Reaches(fact.Right!)
            : environment.DirectFacts.Contains(fact) && (own.InGroup(fact.Subject, group) || own.InGroup(fact.RequiredType, group) || own.InGroup(fact.Contract?.Type, group));
    }

    // R7-C3 C3d (PLAN G797; SPEC 8.2.3: "a Contract for what its Constraints alone cause ... never again at uses"): the declaration whose
    // record an own error group no own clause reaches is, when every available identity fact of the view with a Type in the group is a
    // supply's instance of a clause that a declaration outside the view's chain (the supplier, or the clause's own declaration) holds
    // erroneous in its own classes; else none, and the record is the owner's: a direct fact, or a supply its source holds valid (an
    // error its arguments here form), keeps it here.
    private Koto? PremiseErrorSupplier(BindingScope scope, IdentityClasses own, int group)
    {
        Koto? supplier = null;
        for (var current = scope; current is not null; current = current.Parent)
        {
            if (current.Constraints is not { } environment)
            {
                continue;
            }

            foreach (var fact in environment.IdentityFacts)
            {
                if (!(own.InGroup(fact.Subject, group) || own.InGroup(fact.RequiredType, group)))
                {
                    continue;
                }

                if (environment.DirectFacts.Contains(fact) || this.HeldAtSource(scope, environment, fact) is not { } held)
                {
                    return null;
                }

                supplier ??= held;
            }
        }

        return supplier;
    }

    // The declaration that holds each supply of `fact` erroneous (the first), or none when one supply's does not.
    private Koto? HeldAtSource(BindingScope scope, ConstraintEnvironment environment, BoundConstraint fact)
    {
        Koto? held = null;
        for (var row = environment.FirstRow(fact); row >= 0; row = environment.NextRow(row))
        {
            if (this.HeldAlong(scope, environment, row, fact, new(ReferenceEqualityComparer.Instance)) is not { } holder)
            {
                return null;
            }

            held ??= holder;
        }

        return held;
    }

    // The first Contract up the premises that the supply `row` of `fact` comes from (each once, `met`), itself or an ancestor of it, that is outside
    // `scope`'s chain and holds, in an erroneous class of its step reading (ClassesOf, e2-7 R3.2: the table its own records come from, rule W), an
    // identity whose instance at that premise is `fact`.
    private Koto? HeldAlong(BindingScope scope, ConstraintEnvironment environment, int row, BoundConstraint fact, HashSet<BoundConstraint> met)
    {
        var premise = environment.DerivedFacts[row].From;
        if (!met.Add(premise))
        {
            return null;
        }

        var (subject, reference) = (premise.Subject!, premise.Contract!);
        for (var a = -1; a < reference.Contract!.Ancestors.Count; a++)
        {
            var contract = a < 0 ? reference : this.InstantiatedContract(reference.Contract.Ancestors[a], scope, subject, false, reference);
            if (!this.scopes.TryGetValue(contract.Declaration, out var source) || Encloses(source) || this.ClassesOf(source, out _) is not { } classes)
            {
                continue;
            }

            foreach (var own in source.Constraints?.IdentityFacts ?? [])
            {
                if ((classes.Holds(own.Subject) || classes.Holds(own.RequiredType)) &&
                    ReferenceEquals(this.ContractConstraint(this.ClauseOver(own, subject), scope, subject, false, contract), fact))
                {
                    return contract.Declaration;
                }
            }
        }

        Koto? held = null;
        for (var up = environment.FirstRow(premise); up >= 0 && held is null; up = environment.NextRow(up))
        {
            held = this.HeldAlong(scope, environment, up, fact, met);
        }

        return held;

        bool Encloses(BindingScope source)
        {
            var current = scope;
            while (current is not null && !ReferenceEquals(current, source))
            {
                current = current.Parent;
            }

            return current is not null;
        }
    }

    // SPEC 8.2.3, 23.1.2: a declaration whose own failure is its premise error keeps its context, as a shape violation keeps its signature:
    // the error is reported once, at it, and its other checks are judged as in a valid view.
    // R7-C3 (B1'): any failed premise is this context's case: an identity premise error recorded at the declaration (identityRecorded),
    // or a premise whose proof failed and left the evidence (FailPremise), both its own record; SPEC 13.3.4's direction contradiction
    // as its owner's own record (a premise error by 8.2.3's site, x41n's Reading 1), whose pair of clause instances fails no premise (F's C2
    // ruling 324); and a Contract's cycle (Cycle), of its links (SPEC 8.3.3) or its parents (8.4.3), whose record stands before any premise is judged, so its
    // context has one answer in the whole pass and no Type of a use changes with it.
    private bool KeepsPremiseErrorContext(Koto declaration)
        => this.scopes.TryGetValue(declaration, out var scope) && scope.Constraints is { } environment &&
            ((this.identityRecorded.TryGetValue(scope, out var recorded) && recorded.Own) ||
                ReferenceEquals(environment.FailedPremise?.Use, declaration) || this.RecordedFailure(declaration) is BindingRequirement.ArithmeticDirection or BindingRequirement.Cycle);

    // SPEC 8.3.3 Limits: whether a declaration's premise closure (its own premises or an enclosing declaration's) reached the limit,
    // whatever its first failure: a class past it is cut, so a judgment through it depends on the limited analysis. Binding.CaseLimits'
    // PartsVerified reads it until a cut class gives Binding's typing no member (the PLAN open issue on cut classes), which removes the read.
    private bool PremiseClosureLimited(Koto declaration)
    {
        for (var scope = this.scopes.GetValueOrDefault(declaration); scope is not null; scope = scope.Parent)
        {
            if (this.identityRecorded.TryGetValue(scope, out var recorded) && recorded.Limited)
            {
                return true;
            }
        }

        return false;
    }

    // R7-C3 (F's C2 ruling 276 (4); SPEC 8.2.3, 23.1.2): the class table's erroneous state is the identity premise error's one
    // representation (dev's producer channel, ruling 245 (ii)). A check that reads Types with a part in a final erroneous class of its
    // view reads that failed input, as the one consult (AvailableConstraintFact) reads a failed premise: the record of the outermost
    // scope whose own classes hold it (the producer) is its cause. A proof's read is its limit (an answer the valid facts leave open
    // rests on it, EndProof); a mismatch's record rests on it (RecordTypeMismatch). Nothing is read without a recorded identity error.
    // e2-7 R3.2 (rule W): the producer's classes are its step reading (ClassesOf), the table its records come from, so a node rests on a
    // premise error only where a step recorded its group; a class in error only in the reader's own Limited reading refuses there.
    private PremiseFailure? IdentityPremiseErrorRead(BindingScope scope, BoundType? a, BoundType? b)
    {
        BindingScope? producer = null;
        for (var current = scope; current is not null && this.identityRecorded.Count != 0; current = current.Parent)
        {
            // The producer's own checks (its frame) are the error's sites where it records at the owner, never its readers
            // (ChecksOwnSite); with its records at its clauses or its supplier (R7-C3 C3d) they read it as any check does.
            if (this.identityRecorded.TryGetValue(current, out var recorded) && recorded.Own && (recorded.Site is not null || !this.ChecksOwnSite(current.Owner)) &&
                this.ClassesOf(current, out _) is { } classes && (classes.Holds(a) || classes.Holds(b)))
            {
                producer = current;
            }
        }

        return producer?.Constraints!.Cause(producer.Owner) ?? this.ContractRestRead(scope, a, b);
    }

    // SPEC 8.8.2, 8.3.2, 8.3.3 Limits, 23.1.2 (O-639 (e) A2, A4-2; the owner's O-690 (a) and O-691 (a); DECISIONS R7-M271, R7-M275):
    // the failed input a judgment over `a` and `b` reads where a part of either rests on a record ContractTypes left it
    // unresolved on: the first rested projection's record (RestOf: a reached limit's), else the first part's entry in `scope`
    // (contractRests: a Language record; none without a scope); its cause, whose record the judgment rests on; none for none. Its readers:
    // IdentityPremiseErrorRead, J1's judgment (ProveProposition, its proof's limit) and a comparison's side (HeldSide).
    private PremiseFailure? ContractRestRead(BindingScope? scope, BoundType? a, BoundType? b)
    {
        if ((RestOf(a) ?? RestOf(b)) is { } rest)
        {
            return this.ConstraintScope(rest).FailedCause(rest);
        }

        if (scope is null || this.contractRests.Count == 0)
        {
            return null;
        }

        var parts = this.identityParts.Count;
        this.AddAbstractParts(a, parts);
        this.AddAbstractParts(b, parts);
        PremiseFailure? cause = null;
        for (var p = parts; cause is null && p < this.identityParts.Count; p++)
        {
            cause = this.contractRests.GetValueOrDefault((this.identityParts[p], scope));
        }

        this.identityParts.RemoveRange(parts, this.identityParts.Count - parts);
        return cause;
    }

    // SPEC 8.2.3 ("never again at uses"), 23.1.2: whether two applications of one associated Type read a class whose premise error is recorded: no
    // equivalent says which of their Origins answer each other, so what these owe rests on that record.
    private bool OriginsRest(BoundType a, BoundType b, QuerySite site)
        => this.identityRecorded.Count != 0 && a.Kind == BoundTypeKind.AssociatedProjection && ReferenceEquals(a.Symbol, b.Symbol) && site.Node is { } at &&
            this.IdentityPremiseErrorRead(this.ConstraintScope(at), a, b) is not null;

    // A judgment's read of an erroneous class or failed input (IdentityPremiseErrorRead) is its proof's limit.
    private void ReadIdentityPremiseError(BindingScope scope, BoundType a, BoundType? b = null)
    {
        if ((this.identityRecorded.Count != 0 || this.contractRests.Count != 0 || a.ContainsRested || b is { ContainsRested: true }) && this.IdentityPremiseErrorRead(scope, a, b) is { } failure)
        {
            this.ScopeReads.Limit ??= failure;
        }
    }

    // SPEC 8.2.3's Origin attribute, decided by the Origins' owner: the outlives judgment both ways (OriginOutlivesRead), so agreement is
    // defined by the one-way rule, never a second copy of it, over ends read once at the table's scope (SPEC 15.6.5; DECISIONS R8-M56; PLAN
    // G2790 A): at the body that holds it (ScopeBody) each end is the Origin at that use (OriginAtUse), a `let` region of the body its
    // published value (its candidate, the Origin its declaration fixes, a call-fixed region read in turn), after the
    // receiver resolution; in a declaration's frame the declarations alone (DeclaredAtUse). A `var` region, a region with no value and a
    // region a nested body only names stay as they are. A read that took a value (OriginAtUse differs from SlotAtUse, the region kept)
    // leaves the table not Complete, as an availability read that is not final in the
    // publication does (ContractSolver's header, Kept rows): the value is of a body still being bound, as every identity request in a body
    // is made while it binds, so it is not kept as final (ReadingOf), and tables reset per pass, so none outlives a value
    // change. The rows of a look-up rest on such a read through their table alone (it asks no judgment), which is then not Final,
    // so they are not kept (RowsRequest).
    // In a body an Origin fixed around it (FixedAround) also outlives each end that is finite there (15.6.5: it "contains every point of the
    // body"; EndOutlives' rule), so it leaves a meet beside such an operand (15.2.2): `(e and s)` is s for a Borrow s of a local.
    private bool OriginsAgree(BoundOrigin? a, BoundOrigin? b, IdentityClasses classes, ref bool provisional)
    {
        var (scope, valued, judged) = (classes.Scope!, false, default(ExecutableBody));
        if (ReferenceEquals(OriginKey(a, scope), OriginKey(b, scope)))
        {
            return true;
        }

        if (a is not null && b is not null)
        {
            var body = ScopeBody(scope);
            (a, b) = (this.IdentityEnd(a, scope.Owner, body, ref valued), this.IdentityEnd(b, scope.Owner, body, ref valued));
            judged = body is null ? default : this.JudgedBody(scope);
        }

        if (valued)
        {
            classes.Read(Completion.Provisional);
            this.WalkAvailable(true, Completion.Provisional);
        }

        return Outlives(a, b, ref provisional) && Outlives(b, a, ref provisional);

        bool Outlives(BoundOrigin? longer, BoundOrigin? shorter, ref bool provisional)
        {
            var rests = false;
            var holds = this.OriginOutlivesRead(longer, shorter, scope.Owner, ref rests);
            if (!holds && judged.IsBody && longer is not null && shorter is not null && this.EndsIn(shorter, judged))
            {
                holds = true;
                for (var i = 0; holds && i < AtomCount(longer); i++)
                {
                    holds = this.FixedAround(AtomAt(longer, i), judged) || this.OriginOutlivesRead(AtomAt(longer, i), shorter, scope.Owner, ref rests);
                }
            }

            provisional |= !holds && rests;
            return holds;
        }
    }

    // SPEC 15.6.5, 15.4.4: whether `origin` ends in `body` in every Semantics case: it is finite there or a meet with a finite operand
    // (BodyLocalIn), or a region of the body that the bounds recorded so far lead to one, as a later bound only shortens it.
    private bool EndsIn(BoundOrigin origin, ExecutableBody body)
    {
        var (scratch, ends) = (this.RentRegionScratch(), false);
        scratch.Work.Add(origin);
        for (var i = 0; !ends && i < scratch.Work.Count; i++)
        {
            ends = BodyLocalIn(scratch.Work[i], body);
            for (var j = 0; !ends && j < AtomCount(scratch.Work[i]); j++)
            {
                var atom = AtomAt(scratch.Work[i], j);
                for (var k = 0; RegionIn(atom, body) && (k != 0 || scratch.Index.TryAdd(atom, 0)) && this.LocalRegionBound(atom, k) is { } bound; k++)
                {
                    if (bound.Cases == RegionCases.Every)
                    {
                        scratch.Work.Add(bound.Origin);
                    }
                }
            }
        }

        this.ReturnRegionScratch(scratch);
        return ends;
    }

    // An end of OriginsAgree as its scope reads it: OriginAtUse at `body`, else DeclaredAtUse at `owner`; `valued` is set where a value
    // was read (regionValues: none published, none read).
    private BoundOrigin IdentityEnd(BoundOrigin end, Koto owner, Koto? body, ref bool valued)
    {
        if (body is null)
        {
            return this.DeclaredAtUse(end, owner);
        }

        var read = this.OriginAtUse(end, body, RegionCases.Every);
        valued |= this.regionValues != 0 && !ReferenceEquals(read, this.SlotAtUse(end, body));
        return read;
    }

    // What a declaration's own scope proves of its Origins (SummaryCapability; O-639 (e) A2): one way of the judgment in a
    // declaration's frame, its ends read through the declarations at `owner` (DeclaredAtUse: chains, meets and projections resolved).
    private bool OriginOutlivesAt(BoundOrigin? longer, BoundOrigin? shorter, Koto owner, ref bool provisional)
        => longer is null || shorter is null || ReferenceEquals(longer, shorter) ? ReferenceEquals(longer, shorter)
            : this.OriginOutlivesRead(this.DeclaredAtUse(longer, owner), this.DeclaredAtUse(shorter, owner), owner, ref provisional);

    // One way of OriginsAgree over ends already read (O-639 (e) A2; an Origin clause `longer outlives shorter` is this half alone): the
    // outlives judgment (EntailsOrigin, SPEC 15.6.5's reachability over the declaration's premises) at `owner`. It records no relation (SPEC
    // 8.2.3: decomposition creates none), and no proof rests on a raw anchor's top reading (EntailsOrigin) or on what a body states of the
    // anchor (OrderedInBody), which no solver rule of 15.3.6 gives (15.6.5; 15.2.3's example; the owner's O-851 (B)): two distinct raw
    // Borrows never agree, nor one with `static` (PLAN G2377, G2477). Nor on any identity's own Origin image (OriginPremiseRule.Identity: SPEC
    // 8.2.3 "never through that identity or what depends on it"; IdentityPremises), nor on what conformance evidence needs
    // (OriginPremiseRule.Evidence: SPEC 8.6.1, these conditions take no part in identity or path selection). A "no" is final once the
    // declarations around `owner` are complete, the premise environment can be rented and no read end names a region with no answer yet
    // (NoAnswerYet); a "yes" only grows with the premises.
    private bool OriginOutlivesRead(BoundOrigin? longer, BoundOrigin? shorter, Koto owner, ref bool provisional)
    {
        if (ReferenceEquals(longer, shorter))
        {
            return true;
        }

        if (longer is null || shorter is null)
        {
            return false;
        }

        if (!this.OriginPremisesAvailable)
        {
            provisional = true; // The premise environment would depend on itself (PLAN G74): no answer yet.
            return false;
        }

        var holds = this.EntailsOrigin(longer, shorter, owner, this.formingBody, default, RegionCases.Every, OriginPremiseRules.Of(OriginPremiseRule.Identity).With(OriginPremiseRule.Evidence)) == OriginEntailment.Proven;
        provisional |= !holds && (this.Incomplete(owner) || this.NoAnswerIn(longer) || this.NoAnswerIn(shorter));
        return holds;
    }

    // Whether an Origin declaration around `node` is not complete yet.
    private bool Incomplete(Koto node)
    {
        for (Koto? current = node; current is not null; current = current.Parent)
        {
            if (this.originDeclarations.TryGetValue(current, out var declaration) && declaration is { Completed: false, Filed: false })
            {
                return true;
            }
        }

        return false;
    }

    // Whether `origin`, itself or a meet's operand, has no answer yet (NoAnswerYet).
    private bool NoAnswerIn(BoundOrigin origin)
    {
        if (origin.Kind != OriginKind.Intersection)
        {
            return this.NoAnswerYet(origin);
        }

        for (var i = 0; i < origin.Operands.Count; i++)
        {
            if (this.NoAnswerYet(origin.Operands[i]))
            {
                return true;
            }
        }

        return false;
    }
}
