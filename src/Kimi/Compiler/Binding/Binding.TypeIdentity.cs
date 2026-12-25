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
//   rule (Origins: OriginDeclaration's `==`, then the outlives judgment both ways, SPEC 15.6.5; lengths: the normalized expression;
//   Function Types: quantified Origins paired by position within the pair; pair heads: the admitted set, SPEC 8.3.4, an application
//   admitting exactly `owner` being its target from its addition); cycles: the class graph's strongly connected components, its
//   edges a constructor's components and a projection's Contract arguments (SPEC 8.3.3's expansion), Cyclic only through a
//   constructor edge (R7-C2c2 c2-4b); a Type that is no node is in the class of the node it is congruent with (ClassOf), and two
//   Types of no class are one by replacement (Same); the
//   premise error an error class is (SPEC 8.2.3's table), recorded once per pass at the declaration whose premises first form it, one
//   record per error group at its last own premise clause and a supplied group at its supplier (R7-C3 C3d), by one recorder, the
//   validation step over its own reading (RecordIdentityPremiseError, e2-7 R3.2);
//   the identity proposition's Proven (IdentityProven; two complete Types by SameCompleteType, Binding.TypeIdentity.Complete, R7-C3
//   C3c); whether some body of the view can make two Types one, read over its whole premises with every Origin set aside
//   (OneButForOrigins, retention's question, which proves nothing; DECISIONS R7-M306); Proven in a head scope with no premise gate (HeadIdentityProven) with its identity atoms' reading
//   (HeadIdentityReading), both over the head's one table read (HeadClasses; O-639 (e) A1a); the class domain, where a
//   view's requests key by its classes (HasClassDomain: an identity premise or a projection fact in the chain, R7-M248); the class key the premise supply compares by (ClassKey, R7-C2c2 c2-1); and the
//   one form every Type of a class takes in a view (ClassForm, R7-C2c2 c2-4b: its own contract in Binding.TypeIdentity.Keys, its
//   readers closed to the intakes of the judgments over identical Types); the binding grounds per (node, instance) and, in an
//   inference's view, RS (the resting projection nodes, RestingPass), with the internal readers 8.9.1's unifier and the gate's Rests
//   read (ClassOf, ConstructedMember, TypeOf, RestingClass; O-639 (e) A1c, R7-M271).
// - Inputs: the view's chain of valid Constraint environments: positive identity premises and their availability (R7-C2e1's
//   Completion), its written projection facts (DirectFacts; a supplied fact seeds nothing, R7-M248) and a head scope's Types; the Origin declarations'
//   relations and completion; the pairs' admitted sets; the images ContractTypes left unresolved on a record, a reached limit's as its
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
//   table's finality) and which only ContractSolver's supply reads: no reader receives a key as a Type; such a class's Member (the
//   same scan: its constructor member as the cycle marking counts it, closed first, R7-C2c2 c2-4, c2-4b), which the atom judges take as their subject (MemberOf) and
//   IdentityRefuted reads; whether two Types are known to differ at a corresponding position (IdentityRefuted: the classes'
//   Refuted, SPEC 8.2.3's Refuted read by the one table their premise meets read, Meet; an abstract Type by proper parts, up to
//   structure; a conformance's instance in the conforming Type's terms, the required side in the scope's), which the Contract
//   judge's paths and the Callable judge's signature read before they refute (PLAN G866).
// - Invariants: the classes are a function of the premise set and the seeds and, in an inference's view, RS and the held agreements
//   read under the request's hold (union by the smaller index, states from the round that
//   joins nothing; a node a binding ground adds records its least derivation, Derive, so the closure limit reads no premise or round
//   order, R7-M248); one finality rule per class (final unless a meet rests on an Origin "no" while a declaration it read is not complete or the
//   premise environment cannot be rented); a reading reads one table, R(A) over its asked closures (e2-7 R3.1), and only a Final
//   table is kept, by SerialOf, for one publication (the base table and T(G) per view, a reading's per its key), with the first
//   proof limit its build wrote, which each read joins (W6), a table that is not being rebuilt per read: the provisional path costs
//   reads times the view's premise nodes (the reads include the premise clauses' own, so it is quadratic in the premises and linear
//   in the uses); warm 0 B (pooled tables).
// - Prohibitions: no premise is withheld, ranked or chosen by order, and no mode parameter; no judgment inside the closure but the
//   attribute domains', which read no identity, and the binding grounds' held agreements (SelectedBindings' gate: HeldAgreement under
//   the reader's hold, another scope's table; R7-M271), and an inherited rival's eligibility (HeadMatch's VerifyConformance: its held
//   entry, or its verification, whose tables are other scopes' and a re-entered build of which answers nothing, ClassesOf; O-639 (e)
//   A1e); an erroneous class proves nothing and makes its declaration's context no failed one.
public sealed partial class Binding
{
    // e2-7 (R3.1, R3.4): per view scope, the base table T(G ∪ U) (a reading with no closure, ReadingOf) and T(G) (a closure's first
    // round, ExtendedClassesOf), each with the serial it is kept for (-1: kept, not memoized) and the first proof limit its build
    // wrote (W6), rebuilt in place at its next read.
    private readonly Dictionary<BindingScope, (int Serial, IdentityClasses Classes, ICheckCause? Limit)> identityClasses = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<BindingScope, (int Serial, IdentityClasses Classes, ICheckCause? Limit)> identityGrounds = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<BindingScope> identityBuilding = new(ReferenceEqualityComparer.Instance);
    // A scope's recorded premise error, written by the validation step (RecordIdentityPremiseError, the one recorder) before its first
    // record, once per pass: whether it is the owner's failure (the owner had none before it), whether an own class reached the closure
    // limit, and the site of its first record when the owner rests on its records (R7-C3 C3d: no record at the owner and no failure of
    // its own; an own clause or the supplier, the owner's published cause, written as its identity rest, and the owner's own checks are
    // its readers), else null; and its own premise clauses holding a group record, a range of identityClauses (HoldsGroupRecord).
    private readonly Dictionary<BindingScope, (bool Own, bool Limited, Koto? Site, (int Start, int Count) Clauses)> identityRecorded = new(ReferenceEqualityComparer.Instance);
    private readonly List<(int Group, byte State)> identityGroups = new(); // OwnError's own error groups (R7-C3 C3d), a stack of ranges
    private readonly List<Koto> identityClauses = new(); // identityRecorded's clause ranges, reused between passes
    private readonly Stack<IdentityClasses> identityPool = new();
    private readonly List<IdentityClasses> identityLent = new();
    private readonly List<IdentityRow> identityRows = new(); // the readings' rows while their tables are built, a stack of ranges
    private readonly List<BoundType> identitySeeds = new(); // a reading's seeds while its table is built (AddViewSeeds), a stack of ranges

    // e2-7 (SPEC 8.2.3, 8.3.3 Limits; G1406-11 C2, G1406-16 B1, C2): the publication's closed roots (ContractSolver's CloseRoot), each
    // closed part filed by FileClosure under its view scope and the part as asked: its closure (IdentityClosure), a Limited one as a
    // Complete one (G1406-19); a part whose T(G) key is another Type is filed under its key's closure (CloseAsked, G1406-42 (2) (iii)),
    // and so is each abstract member of a newly filed key's rows (FileClosure, G1406-55 S3).
    // The readings' kept tables (ReadingOf), each under its closure set (a range of identityReadingClosures) and
    // Limited bit, with the serial it is memoized for (-1: kept, not memoized), chained per view scope from its last reading
    // (identityReadingHeads; G1406-18 N1: a key scan reads its scope's readings alone). All are forgotten at each publication and each
    // pass, capacity kept.
    private readonly Dictionary<(BindingScope Scope, BoundType Key), int> identityRoots = new();
    private readonly List<IdentityClosure> identityClosures = new();
    private readonly List<IdentityRow> identityClosed = new();
    private readonly Dictionary<BindingScope, int> identityReadingHeads = new(ReferenceEqualityComparer.Instance);
    private readonly List<(int Next, int Serial, int Start, int Count, bool Limited, IdentityClasses Classes, ICheckCause? Limit)> identityReadings = new();
    private readonly List<int> identityReadingClosures = new();
    private readonly List<int> identityAsked = new(); // ClassesOf's A(X) closures while it reads, a stack of ranges
    private readonly List<BoundType> identityParts = new(); // CloseAsked's parts of X, a stack of ranges
    private readonly List<BoundType?> identitySides = new(); // OwnClasses' X, the own premises' sides, a stack of ranges
    private readonly List<BoundConstraint> suppliedPremises = new(); // AddSuppliedPremises' worklist, the Contract premises in the order met (call scratch emptied before it returns: PLAN G949 S1-e)
    private readonly HashSet<BoundConstraint> suppliedMet = new(ReferenceEqualityComparer.Instance); // the same, each once
    private IdentityClasses? identityExtended; // R7-C2c2 c2-2: ExtendedClassesOf's one request-local table

    // The scaling rows' measures: the nodes the identity classes added in this compilation, ClassKey's steps, the class members
    // its Representative scanned and the pairs Same compared, the kept readings ReadingOf's key scan compared, and the supplied
    // premises AddSuppliedPremises read.
    internal int IdentityClassWork { get; private set; }

    internal long IdentityKeyWork { get; private set; }

    internal long IdentityReadingWork { get; private set; }

    internal long IdentitySupplyWork { get; private set; }

    // A row of an identity table (ClassesOver; SPEC 8.2.3's grounds): the identity premise `Fact` and its Source, which its availability
    // is read by. A fact of a view's chain names its environment (Environment: read there, as every premise is, AvailableConstraintFact);
    // a clause instance a request's walk recorded names the Contract supplying it and the clause it instantiates, as a DerivedFacts entry
    // names its source (Source, Origin; Environment null) and is read with its Availability: Provisional while its walk runs (a derived
    // availability, R7-M27), its closure's Completion once filed (FileClosure: a Complete closure's rows keep a reading's table Final);
    // a closure's pair row (FileClosure, G1406-16 B1) names nothing and is read with its closure's Completion. Internal as ViewIndex is
    // (a T(G) entry keeps a closure's whole walk's rows, ViewIndex.Walks, e2-7 (ii)).
    internal readonly record struct IdentityRow(BoundConstraint Fact, ConstraintEnvironment? Environment, BindingSymbol? Source, IsKoto? Origin, Completion Availability);

    // A closed part's closure (FileClosure; G1406-11 C2, G1406-16 B1, C2): its final key; its pair row `part is Key` (an index of
    // identityClosed) when the part is not the key, else -1; its rows E (a range of identityClosed, the key's); what its closure spent of
    // its one budget from the part (G1406-19: its rounds and re-rootings, a filed key's included); whether it is Limited; and the serial
    // it is kept for, -1 if not kept (E27-BOUND (P), G1406-30: its walk read only what is final in the publication, CloseRoot's
    // WalkComplete, and so did its key's; read by Keeps alone, ForgetUnkeptClosures); and the first proof limit its CloseRoot frame
    // wrote (W6: its tables' builds and walks, its key's closure joined), its key's when it wrote none, which each read joins
    // (CloseAsked), as the asker that closed it did.
    private readonly record struct IdentityClosure(BoundType Key, int Pair, int Start, int Count, int Spent, bool Limited, int Serial, ICheckCause? Limit);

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

    // The one keep rule of what was formed under `serial` (R7-M20): kept while the scope's view is the one the serial names (-1 names
    // none). Its readers: a table built for a reading, kept only when Final and the serial is unchanged across its build (C-b, R3.1); a
    // filing, by the serial it is kept for (IdentityClosure, ForgetUnkeptClosures).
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

    // A publication starts (ContractSolver's ForgetKeptTables): every memoized table is rebuilt in place at its view's next read.
    private void ForgetIdentityClasses()
    {
        foreach (var scope in this.identityClasses.Keys)
        {
            CollectionsMarshal.GetValueRefOrNullRef(this.identityClasses, scope).Serial = -1;
        }

        foreach (var scope in this.identityGrounds.Keys)
        {
            CollectionsMarshal.GetValueRefOrNullRef(this.identityGrounds, scope).Serial = -1;
        }

        this.ForgetUnkeptClosures(); // E27-BOUND (P)
    }

    // The publication's closed roots and readings' tables are forgotten (G1406-11 C2: a closure is filed for one publication), capacity
    // kept.
    private void ForgetClosures()
    {
        this.identityRoots.Clear();
        this.identityClosures.Clear();
        this.identityClosed.Clear();
        this.identityReadingHeads.Clear();
        this.identityReadings.Clear();
        this.identityReadingClosures.Clear();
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
        this.identityGrounds.Clear();
        this.ForgetClosures();
        this.identityRecorded.Clear();
        this.identityClauses.Clear();
    }

    // e2-7 (SPEC 8.2.3, 8.3.3 Limits; R3.1, G1406-16 C1): the table a reading of the Types `asked` (its X) reads in the view `scope`,
    // and its Completion: R(A) (ReadingOf), A the closures of X's dependent abstract parts, closed at the request boundary (no request
    // open, no walk, no table build: CloseAsked, ContractSolver's CloseRoot). Inside a request, a walk or a build A is empty, so the
    // reading is the base table T(G ∪ U): it reads no closure another reader filed. Its Limited bit is the reading's own limit (a closure
    // of A past the bound, or an asked part ContractTypes answered past the limit, CloseAsked), read by its judge alone (ReadIdentityLimit).
    // A re-entered build answers nothing (Provisional).
    private IdentityClasses? ClassesOf(BindingScope scope, ReadOnlySpan<BoundType?> asked, out Completion completion)
        => this.ClassesOf(scope, asked, cut: false, out completion);

    // The reading of a request whose walk was cut (LinkRowLimit; FirstRows): ClassesOf's with the Limited bit, whatever its closures.
    private IdentityClasses? CutClasses(BindingScope scope, ReadOnlySpan<BoundType?> asked) => this.ClassesOf(scope, asked, cut: true, out _);

    private IdentityClasses? ClassesOf(BindingScope scope, ReadOnlySpan<BoundType?> asked, bool cut, out Completion completion)
    {
        var (start, serial) = (this.identityAsked.Count, SerialOf(scope));
        try
        {
            var limited = this.enumerateDepth == 0 && this.enumerateWalking == 0 && this.identityBuilding.Count == 0 && this.CloseAsked(scope, serial, asked, start);
            return this.ReadingOf(scope, serial, start, limited || cut, out completion);
        }
        finally
        {
            this.identityAsked.RemoveRange(start, this.identityAsked.Count - start);
        }
    }

    // A(X)'s closures (G1406-11 C2; R3.1): each dependent abstract part of the asked Types (AddAbstractParts), read from the
    // publication's filing or, at its first ask, its key's in T(G) (GroundsOf, G1406-42 (2) (iii)): a part is a member of its key's
    // class in G, so it reads the key's closure, closed under `serial` if the key has none (ContractSolver's CloseRoot, which files it),
    // and is filed under it with no pair row (`part is key` is G's own identity, which every reading's table joins). Appended to
    // identityAsked from `start`, each once, are those holding rows of a reading (a later round's pair row or E, G1406-16 B1); a closure
    // with neither (a prefix closure) gives the reading its Limited bit alone. Returns whether one is Limited. An image answered unresolved
    // past PremiseClosureLimit is a failed input resting on the limit's refusal instead (its rested form, IdentityPremiseErrorRead; O-639
    // (e) A4-2, DECISIONS R7-M275).
    private bool CloseAsked(BindingScope scope, int serial, ReadOnlySpan<BoundType?> asked, int start)
    {
        var parts = this.identityParts.Count;
        foreach (var type in asked)
        {
            this.AddAbstractParts(type, parts);
        }

        var limited = false;
        for (var p = parts; p < this.identityParts.Count; p++)
        {
            var part = this.identityParts[p];
            if (!part.IsAbstractType)
            {
                continue; // a composite the walk met (AddAbstractParts), no part of A(X)
            }

            if (!this.identityRoots.TryGetValue((scope, part), out var closure))
            {
                var key = this.ClassKey(part, this.GroundsOf(scope, serial) ?? throw new InvalidOperationException("T(G) re-entered at the request boundary (InternalInvariant; e2-7)."));
                closure = this.identityRoots.TryGetValue((scope, key), out var keyed) ? keyed : this.CloseRoot(scope, serial, key);
                this.identityRoots[(scope, part)] = closure;
            }

            var filed = this.identityClosures[closure];
            this.ScopeReads.Limit ??= filed.Limit; // W6: the limit its closure wrote (a fresh closure's frame joined it already)
            limited |= filed.Limited;
            if ((filed.Pair >= 0 || filed.Count != 0) && this.identityAsked.IndexOf(closure, start, this.identityAsked.Count - start) < 0)
            {
                this.identityAsked.Add(closure);
            }
        }

        this.identityParts.RemoveRange(parts, this.identityParts.Count - parts);
        return limited;
    }

    // The Types of `type` with an abstract part (each once, appended to identityParts from `start`), among them its dependent abstract
    // parts (a parameter or projection at any part, BoundType.IsAbstractType). It keeps no query state (a linear test over the Types
    // met, a few), so a reading inside another walk's part query (visitedParts) leaves that query intact.
    private void AddAbstractParts(BoundType? type, int start)
    {
        if (type is not { HasAbstractPart: true } || this.identityParts.IndexOf(type, start, this.identityParts.Count - start) >= 0)
        {
            return;
        }

        this.identityParts.Add(type); // every Type met once, so a shared component is walked once; CloseAsked closes the abstract ones
        for (var i = 0; i < type.Components.Count; i++)
        {
            this.AddAbstractParts(type.Components[i], start);
        }
    }

    // Files a closed root for the publication (CloseRoot's one writer of the filing; G1406-11 C2, G1406-16 B1, C2) and returns the
    // closure of `entry`, closed to `key` by the open request (its last round: enumerateIdentities' rows, enumerateClasses' table,
    // enumerateCompletion) after spending `spent` of its one budget (G1406-19), kept for `serial` (-1: not kept; CloseRoot gives the
    // reading's serial where its walk read only what is final in the publication, IdentityClosure), with the first proof limit its
    // CloseRoot frame wrote (ScopeReads.Limit there: CloseRoot sets the enclosing proof's aside until both its filings are made, W6;
    // FileClosure has no caller outside a CloseRoot frame). A restart onto a filed key reads that filing, so the entry spends what the
    // key spent as well and holds the key's limit where its own frame wrote none. An entry other than its key past
    // PremiseClosureLimit is filed alone, Limited, with no rows, and its key is not filed: the key's own closure has its own budget, so
    // what is filed is a function of (entry, G) whichever reader closes first (SPEC 8.3.3). Otherwise the key, unless filed, is filed
    // with E, its last round's rows with a side in a class of Dec(key) in that round's table (IdentityClasses.Deciding, R7-C2c3 Dec;
    // R3.1: a prefix closure's E is empty), and its spending (an unfiled key is the entry itself: CloseRoot closes a key other than its
    // root first), Limited past the budget, and each abstract member of E's rows that join the key's class, not yet filed, is filed
    // under it (G1406-55 S3: a member reads its key's closure; a row E keeps for another class of Dec(key) files nothing); a Limited
    // closure is filed for the publication as a Complete one is (G1406-19). Row (5) at the key walks the projection members of Dec(key)
    // in `goals` (CloseRoot's T(G); IdentityClasses.DecidingProjections), so a key on their chains closes as they do: each other link of
    // their chains that is abstract, not yet filed, a key of T(G) in the key's part (IdentityClasses.SamePart: the same rows bound)
    // and its own key in the last round's table is filed with the key's closure under its own key, with its own S3 (R7-C2c3 k32fix:
    // one walk and one budget per component, part and view scope). An entry other than the key is filed with the key's rows and
    // the pair row `entry is key`, read with the request's Completion: the link its re-rootings rest on, which the restart's cleared rows
    // held (SPEC 8.3.3: the identities obtained before it are kept).
    private int FileClosure(BindingScope scope, BoundType entry, BoundType key, int spent, int serial, Completion completion, IdentityClasses? goals)
    {
        this.scopeAnswers++;
        var known = this.identityRoots.TryGetValue((scope, key), out var closure);
        spent += known ? this.identityClosures[closure].Spent : 0;
        var limit = this.ScopeReads.Limit ?? (known ? this.identityClosures[closure].Limit : null);
        if (spent > PremiseClosureLimit && !ReferenceEquals(entry, key))
        {
            return File(entry, new(entry, -1, 0, 0, spent, true, serial, limit));
        }

        if (!known)
        {
            var start = this.identityClosed.Count;
            var last = this.enumerateClasses;
            last?.Deciding(key);
            foreach (var row in this.enumerateIdentities)
            {
                // R7-C2c3 Dec (C2C3-11 item 2, C2C3-17, amending C2C3-6 item 2): E is the rows with a side whose class is in Dec(key) in
                // the last round's table, the classes that decide the key's class, so whichever Type is the key, the rows that join it by
                // replacement or Decomposition are kept.
                if (last is not null && (last.Decided(row.Fact.Subject!) || last.Decided(row.Fact.RequiredType!)))
                {
                    this.identityClosed.Add(row with { Availability = this.enumerateCompletion });
                }
            }

            closure = File(key, new(key, -1, start, this.identityClosed.Count - start, spent, spent > PremiseClosureLimit, serial, limit));
            FileMembers(closure, last);
            var (members, on) = (this.enumerateMates.Count, false);
            goals?.DecidingProjections(key, this.enumerateMates); // goals is a round's table, so the last round's is set (ExtendRound)
            for (var m = members; m < this.enumerateMates.Count && !on; m++)
            {
                for (var link = this.enumerateMates[m]; !on; link = link.Components[0])
                {
                    on = ReferenceEquals(link, key);
                    if (link.Kind != BoundTypeKind.AssociatedProjection)
                    {
                        break;
                    }
                }
            }

            for (var m = members; on && m < this.enumerateMates.Count; m++)
            {
                for (var link = this.enumerateMates[m]; ; link = link.Components[0])
                {
                    if (link.IsAbstractType && !this.identityRoots.ContainsKey((scope, link)) && goals!.SamePart(link, key) &&
                        ReferenceEquals(this.ClassKey(link, goals), link) && ReferenceEquals(this.ClassKey(link, last!), link))
                    {
                        FileMembers(File(link, this.identityClosures[closure] with { Key = link }), last);
                    }

                    if (link.Kind != BoundTypeKind.AssociatedProjection)
                    {
                        break;
                    }
                }
            }

            this.enumerateMates.RemoveRange(members, this.enumerateMates.Count - members);
        }

        if (ReferenceEquals(entry, key))
        {
            return closure;
        }

        var filed = this.identityClosures[closure];
        this.identityClosed.Add(new(this.InternConstraint(new(ConstraintKind.TypeIdentity, entry, filed.Key)), null, null, null, completion));
        return File(entry, filed with { Pair = this.identityClosed.Count - 1, Spent = spent, Serial = Math.Min(filed.Serial, serial), Limit = limit }); // kept when both are

        int File(BoundType part, IdentityClosure filing)
        {
            this.identityClosures.Add(filing);
            return this.identityRoots[(scope, part)] = this.identityClosures.Count - 1;
        }

        // G1406-55 S3 (G1406-49 (4)): each abstract member of the filed key's rows E that join its class in the last round's table is
        // filed under its closure, as CloseAsked files a part read through its T(G) key, so a later entry at a member reads this
        // closure and closes its class no second time; a row E keeps for another class of Dec(key) files nothing (its sides have their
        // own keys).
        void FileMembers(int at, IdentityClasses? last)
        {
            var (own, start, count) = (this.identityClosures[at].Key, this.identityClosures[at].Start, this.identityClosures[at].Count);
            for (var i = start; i < start + count; i++)
            {
                var fact = this.identityClosed[i].Fact;
                if (!last!.Joins(fact.Subject!, own) && !last.Joins(fact.RequiredType!, own))
                {
                    continue;
                }

                if (fact.Subject is { IsAbstractType: true } subject)
                {
                    this.identityRoots.TryAdd((scope, subject), at);
                }

                if (fact.RequiredType is { IsAbstractType: true } required)
                {
                    this.identityRoots.TryAdd((scope, required), at);
                }
            }
        }
    }

    // E27-BOUND (P): a publication starts, or the document-local writers end (BindDocumentLocalDeclarations: a header's or an effect
    // selector's supply moved its scope's view; G2588): the readings are forgotten, and every filing but one kept for the view its scope still
    // denotes (Keeps, as for tables): such a closure read only what is final in the publication and is a function of (root, G) for an
    // unchanged G, so the publication cannot change it. A kept filing's rows stay in identityClosed. Each other filing is removed as it
    // is met (Dictionary.Remove keeps the enumeration valid), so the step allocates nothing.
    private void ForgetUnkeptClosures()
    {
        this.identityReadingHeads.Clear();
        this.identityReadings.Clear();
        this.identityReadingClosures.Clear();
        foreach (var (key, closure) in this.identityRoots)
        {
            if (!Keeps(key.Scope, this.identityClosures[closure].Serial))
            {
                this.identityRoots.Remove(key);
            }
        }
    }

    // e2-7 (R3.1; G1406-16 B1), the one keep step of a reading's table: R(A) = ClassesOver(G ∪ U ∪ the rows of A's closures, each pair
    // row and E), A the closures appended to identityAsked from `start` (CloseAsked), marked Limited when `limited` (a closure of A is).
    // A head's cut table is read with the Limited bit (HeadClasses). It is keyed by (`serial`, A, the Limited bit), a function of (G, A,
    // U), so the order of readers changes no reading; the key with no closure and the bit clear is the base table T(G ∪ U), one per view
    // scope. The key is scanned among the scope's readings alone
    // (identityReadingHeads' chain; G1406-18 N1). Each key's table is rebuilt in place at its next read unless a build is nested in
    // another (a reader may hold it), and memoized only when Final and the serial is unchanged across its build (Keeps). A re-entered
    // build answers nothing (Provisional).
    private IdentityClasses? ReadingOf(BindingScope scope, int serial, int start, bool limited, out Completion completion)
    {
        var count = this.identityAsked.Count - start;
        var based = count == 0 && !limited;
        var kept = based ? this.identityClasses.GetValueOrDefault(scope) : default;
        var at = -1; // the key's entry in identityReadings
        for (var k = based ? -1 : this.identityReadingHeads.GetValueOrDefault(scope, -1); at < 0 && k >= 0; k = this.identityReadings[k].Next)
        {
            var reading = this.identityReadings[k];
            this.IdentityReadingWork++;
            if (reading.Count == count && reading.Limited == limited && this.SameClosures(reading.Start, start, count))
            {
                (at, kept) = (k, (reading.Serial, reading.Classes, reading.Limit));
            }
        }

        if (kept.Classes is { } held && kept.Serial == serial)
        {
            this.ScopeReads.Limit ??= kept.Limit; // W6: the limit its build wrote
            completion = held.Completion;
            return held;
        }

        completion = Completion.Provisional;
        if (!this.identityBuilding.Add(scope))
        {
            return null;
        }

        var (rows, seeds) = (this.identityRows.Count, this.identitySeeds.Count);
        try
        {
            var classes = kept.Classes is { } reused && this.identityBuilding.Count == 1 ? reused : this.RentClasses();
            var outer = this.SetAsideLimit(); // The build's own first limit is the table's (W6).
            var cuts = this.LinkCuts;
            this.AddViewRows(scope);
            for (var a = start; a < this.identityAsked.Count; a++)
            {
                var closure = this.identityClosures[this.identityAsked[a]];
                if (closure.Pair >= 0)
                {
                    this.identityRows.Add(this.identityClosed[closure.Pair]);
                }

                this.identityRows.AddRange(CollectionsMarshal.AsSpan(this.identityClosed).Slice(closure.Start, closure.Count));
            }

            this.AddViewSeeds(scope);
            this.ClassesOver(classes, scope, this.identityRows, rows, seeds);
            if (limited)
            {
                classes.MarkLimited();
            }

            var limit = this.TakeOwnLimit(outer);
            completion = classes.Completion;
            var memo = classes.Final && Keeps(scope, serial) && this.LinkCuts == cuts ? serial : -1; // -1: kept, not memoized
            if (based)
            {
                this.identityClasses[scope] = (memo, classes, limit);
            }
            else if (at >= 0)
            {
                var reading = this.identityReadings[at];
                this.identityReadings[at] = (reading.Next, memo, reading.Start, count, limited, classes, limit);
            }
            else
            {
                this.identityReadings.Add((this.identityReadingHeads.GetValueOrDefault(scope, -1), memo, this.identityReadingClosures.Count, count, limited, classes, limit));
                this.identityReadingHeads[scope] = this.identityReadings.Count - 1;
                this.identityReadingClosures.AddRange(CollectionsMarshal.AsSpan(this.identityAsked).Slice(start, count));
            }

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

    // Whether a kept reading's closure set (identityReadingClosures from `kept`) is the asked one (identityAsked from `asked`), both
    // `count` long.
    private bool SameClosures(int kept, int asked, int count)
    {
        for (var i = 0; i < count; i++)
        {
            if (this.identityAsked.IndexOf(this.identityReadingClosures[kept + i], asked, count) < 0)
            {
                return false;
            }
        }

        return true;
    }

    // The identity limit (SPEC 8.3.3, 23.1.1; DECISIONS R7-M38, BU-22; G1406-64). Owner: Binding.TypeIdentity, over Proofs' RefuseProof.
    // Input: the reading a judgment's own answer read (the IdentityClasses of IdentityRead, FirstRows, PremiseRows or
    // SearchAssociatedUse.Classes), Limited also where an asked part is an image ContractTypes' closed read left unresolved past
    // PremiseClosureLimit (CloseAsked; its refusal the same one) or the walk behind the rows was cut (LinkRowLimit, CutClasses).
    // Output: false, and nothing, unless the reading is Limited; then true, and the declaration's one refusal reached at `node`
    // (RefuseProof; `node` rests on it where the refusal's node is another, rule W).
    // Callers: a judgment's record writer, where its own answer is Refuted, Unknown or a miss (none, several), before its decided record,
    // which it then omits (RecordTypeMismatch's form); in the proof channel the judge itself with no node, whose answer joins as L and
    // settles as R7-M38 says; a requirement's own judge outside a proof (ContractAgreement's KeyRefused, O-639 (e) OE-189) with no node and
    // no frame open, so the refusal settles at once at the declaration as that requirement's record, which keeps its context (RefusedAt),
    // and the requirement's record writers rest their nodes by the first form where their answer reads it.
    // Invariants: one refusal a declaration and limit, recorded once and only while the pass produces; a Proven answer read beside a
    // Limited reading stands, and past the round bound nothing is recorded for it; past LinkRowLimit the walk itself has recorded the
    // limit, whatever its reader answers (RefuseCut), so here a node only comes to rest on that record. Prohibited: a reader or search step
    // refusing (FirstRows, PremiseRows, TryCallable, RequirementMember, FindAssociated), except the walk below them that is cut, the
    // retention verdict's one, HandedSignatures' in-pass refusal over a Limited reading (G1406-65 11b; the contract carries the cut as a part
    // past the bound, G1406-70), and ContractTypeCore's Member arm and ProjectionSpecification's route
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

        if (this.RefuseProof(scope, BindingRequirement.AnalysisLimit) is { } refused && node is not null && !ReferenceEquals(refused, node))
        {
            this.RestOnPart(node, refused);
        }

        return true;
    }

    // R7-C2c2 c2-2, e2-7 R3.4: a closure's round table, the declaration's classes with the identity rows its walks recorded (SPEC 8.2.3's
    // grounds include the Constraints `T is C` supplies at every depth): ClassesOver those rows. A round with rows builds one reused
    // request-local table, never memoized; its rows are Provisional (a derived availability), so nothing keyed by it is kept, and at
    // R7-C2e2 e2-1's merge what it keys stays the request's. The first round, with no rows, reads T(G) (GroundsOf). Its keys follow the
    // table's rule: a constructed member keys to itself (Representative). R7-C2c2 c2-4b (DECISIONS R4.13, R7-M44): its premises are the
    // declaration's grounds alone (ClassesOver's, ConstraintEnvironment.DeclaredIdentityFacts), never a use's supply, so a closure is a
    // function of the declaration's premises and its own rows (SPEC 8.3.3 Limits).
    private IdentityClasses? ExtendedClassesOf(BindingScope scope, int serial, List<IdentityRow> rows)
    {
        if (rows.Count == 0)
        {
            return this.GroundsOf(scope, serial);
        }

        if (!this.identityBuilding.Add(scope))
        {
            return null;
        }

        try
        {
            return this.ClassesOver(this.identityExtended ??= new IdentityClasses(this), scope, rows, 0, this.identitySeeds.Count);
        }
        finally
        {
            this.identityBuilding.Remove(scope);
        }
    }

    // e2-7 R3.4: T(G), the table of the declaration's grounds alone (ClassesOver with no row), kept per view scope and `serial` (Keeps)
    // with the first proof limit its build wrote, which each read joins (W6), so a closure builds no table of the grounds alone. A
    // re-entered build answers nothing.
    private IdentityClasses? GroundsOf(BindingScope scope, int serial)
    {
        var kept = this.identityGrounds.GetValueOrDefault(scope);
        if (kept.Classes is { } held && kept.Serial == serial)
        {
            this.ScopeReads.Limit ??= kept.Limit;
            return held;
        }

        if (!this.identityBuilding.Add(scope))
        {
            return null;
        }

        try
        {
            var (outer, cuts) = (this.SetAsideLimit(), this.LinkCuts);
            var classes = this.ClassesOver(kept.Classes is { } reused && this.identityBuilding.Count == 1 ? reused : this.RentClasses(), scope, this.identityRows, this.identityRows.Count, this.identitySeeds.Count);
            var limit = this.TakeOwnLimit(outer);
            this.identityGrounds[scope] = (classes.Final && Keeps(scope, serial) && this.LinkCuts == cuts ? serial : -1, classes, limit);
            return classes;
        }
        finally
        {
            this.identityBuilding.Remove(scope);
        }
    }

    // The one identity table builder (SPEC 8.2.3; e2-7's T(G ∪ rows)): `classes` opened for `scope`, its premises the declaration's
    // grounds (each declared identity fact of the chain, ConstraintEnvironment.DeclaredIdentityFacts; no other fact is walked: C-e) and
    // `rows` from `start`, each read by its Source (IdentityRow), then the reading's seeds (identitySeeds from `seeds`), then closed; its
    // nodes are counted in IdentityClassWork. Input invariant: rows that are identity facts of the chain come first and are all of them,
    // in the chain's order (innermost scope first, each environment in its order), as AddViewRows gives them (a view's seeds,
    // AddViewSeeds, follow every premise row: R7-M248); then the grounds are among those rows, and are not walked again. So a ground
    // is applied once, and a table is built in its premises' order, which Members' index order and the premise error's groups read.
    // The caller holds the re-entry guard (identityBuilding) and owns the table; no mode: what a table holds beyond the grounds is its
    // rows and its seeds.
    private IdentityClasses ClassesOver(IdentityClasses classes, BindingScope scope, List<IdentityRow> rows, int start, int seeds)
    {
        classes.Open(scope);
        var grounds = start == rows.Count || rows[start].Environment is null ? scope : null; // the chain's facts as rows hold the grounds
        for (var current = grounds; current is not null; current = current.Parent)
        {
            if (current.Constraints is not { } environment)
            {
                continue;
            }

            foreach (var fact in environment.DeclaredIdentityFacts)
            {
                this.ApplyIdentityPremise(classes, environment, fact);
            }
        }

        // A nested build reads its own range past these rows and removes it before it returns, so the index stays this table's.
        for (var r = start; r < rows.Count; r++)
        {
            if (rows[r].Environment is { } environment)
            {
                this.ApplyIdentityPremise(classes, environment, rows[r].Fact);
            }
            else
            {
                classes.Premise(rows[r].Fact.Subject!, rows[r].Fact.RequiredType!, rows[r].Availability);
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
    // its order), read in its environment: the declaration's grounds and a use's supply alike, so the view's table holds every available
    // identity premise of its chain in that order (ApplyIdentityPremise). Appended to identityRows; the caller removes its range. A row
    // with an Environment gives no Availability of its own (e2-7 fact (e)): its availability is the fact's, read where it is applied.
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
                this.identityRows.Add(new(fact, environment, null, null, default));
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
    // Proven); an erroneous or provisional class proves nothing. The reading is RequestClasses': over a and b where the view's chain can
    // hold an identity; elsewhere no premise joins two Types, so only two that differ in Origins alone (one erased Type) can be one, each
    // pair of Origins proven equal (15.6.5, OriginsAgree), and the base table answers. `read` is the answer's reading for the limit
    // (IdentityRead): a judge that leaves the judgment unproven passes it to ReadIdentityLimit (G1406-11 C-a). It never refuses, so a
    // branch that reads it records nothing of its own (C3). Each region of the scope's body with a value is read as it, as OriginsAgree reads one.
    private bool IdentityProven(BoundType a, BoundType b, BindingScope scope, out IdentityClasses? read)
    {
        read = null;
        (a, b) = (this.RegionValuesAt(a, JudgedAt(scope)), this.RegionValuesAt(b, JudgedAt(scope)));
        return this.SameCompleteType(a, b) ||
            (HasTypeIdentity(scope) is var premised && (premised || ReferenceEquals(this.types.Erase(a), this.types.Erase(b))) &&
            this.ClassesOf(scope, premised ? [a, b] : [], out _) is { } classes && this.ClassesProven(a, b, scope, classes, out read));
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
    // Limited table (past OriginsAsideBudget, or a binding ground cut) gives none and makes the retention computation reading it
    // Unsupported (retentionUnsupported: a located Unsupported_Kd at its call, CallRetention.Unsupported), the one reader of Limited.
    private IdentityClasses? PremiseClassesOf(BoundType a, BoundType b, BindingScope scope)
    {
        if (this.ClassesOf(scope, [], out _) is not { } view || !this.identityBuilding.Add(scope))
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

    // SPEC 8.2.3, 8.3.2, 15.6.4 (PLAN G3285, G3397): the classes that the premises of `scope` give the Types `stated` (each with its parts),
    // whatever a use supplied: the declared identities and those that the declared Contract premises supply at any depth, Origins kept.
    // A supplied subject that is no part of a stated Type is read no further where the same premise stands at an earlier link of its chain
    // (a flat recursion repeats, SPEC 8.3.3): what it supplies is supplied there, moved. Only an identity of a Type that is itself stated
    // to hold a Contract can join the two levels otherwise; then each such link is read as that earlier one, which may hold too much and
    // never too little. Null, for a reader that then may not decide, where a supply is past OriginsAsideBudget, a class of it is in error
    // or at a limit, or a table of the scope is being built. Its one reader is CalleeFormsOf.
    private IdentityClasses? StatedClasses(BindingScope scope, HashSet<BoundType> stated)
    {
        if (!this.identityBuilding.Add(scope))
        {
            return null;
        }

        var (rows, start) = (this.identityRows, this.identityRows.Count);
        try
        {
            var (premises, met, holders) = (new List<BoundConstraint>(), new HashSet<(BoundType, BoundType)>(), new HashSet<BoundType>(ReferenceEqualityComparer.Instance));
            var repeated = new List<(BoundType Later, BoundType Earlier)>();
            for (var current = scope; current is not null; current = current.Parent)
            {
                foreach (var fact in current.Constraints?.DeclaredFacts() ?? [])
                {
                    if (fact.Kind == ConstraintKind.Contract && this.AvailableConstraintFact(current.Constraints!, fact, out _))
                    {
                        Hold(fact);
                    }
                }
            }

            for (var i = 0; i < premises.Count; i++)
            {
                if (premises.Count + rows.Count - start > OriginsAsideBudget)
                {
                    return null;
                }

                if (premises[i].Contract is not { Contract: { } shape } contract || !this.AvailableContractPremise(contract, out _))
                {
                    continue;
                }

                var supply = new ContractSupply(this, shape, premises[i].Subject!, scope);
                while (supply.MoveNext())
                {
                    if (supply.Current is not { Premise: { } premise } item || (item.Clause is { } clause && HirTables.Constraint(clause) is { } origin && this.FailedClauseRead(clause, origin) is not null))
                    {
                        continue;
                    }

                    var first = this.conjuncts.Count;
                    AddConjuncts(this.conjuncts, premise);
                    for (var c = first; c < this.conjuncts.Count; c++)
                    {
                        if (this.conjuncts[c] is { Kind: ConstraintKind.TypeIdentity, RequiredType: not null } identity)
                        {
                            rows.Add(new(identity, null, null, null, Completion.Complete));
                        }
                        else if (this.conjuncts[c].Kind == ConstraintKind.Contract)
                        {
                            Hold(this.conjuncts[c]);
                        }
                    }

                    this.conjuncts.RemoveRange(first, this.conjuncts.Count - first);
                }
            }

            if (repeated.Count != 0 && (Joins(rows, start) || JoinsDeclared()))
            {
                foreach (var (later, earlier) in repeated)
                {
                    rows.Add(new(this.InternConstraint(new(ConstraintKind.TypeIdentity, later, earlier)), null, null, null, Completion.Complete));
                }
            }

            var classes = this.ClassesOver(new IdentityClasses(this), scope, rows, start, this.identitySeeds.Count);
            return classes.Worst == IdentityClasses.One ? classes : null;

            void Hold(BoundConstraint premise)
            {
                var (subject, contract) = (premise.Subject!, premise.Contract!.Type!);
                if (!met.Add((subject, contract)))
                {
                    return;
                }

                for (var link = subject; link is not null && holders.Add(link);)
                {
                    link = link.Kind == BoundTypeKind.AssociatedProjection ? link.Components[0] : null;
                }

                for (var later = subject; !stated.Contains(subject) && later.Kind == BoundTypeKind.AssociatedProjection; later = later.Components[0])
                {
                    for (var earlier = later.Components[0]; earlier.Kind == BoundTypeKind.AssociatedProjection; earlier = earlier.Components[0])
                    {
                        if (ReferenceEquals(earlier.Symbol, later.Symbol) && met.Contains((this.Exchanged(subject, later, earlier), this.Exchanged(contract, later, earlier))))
                        {
                            repeated.Add((later, earlier));
                            return;
                        }
                    }
                }

                premises.Add(premise);
            }

            bool Joins(List<IdentityRow> identities, int from)
            {
                for (var i = from; i < identities.Count; i++)
                {
                    if (holders.Contains(identities[i].Fact.Subject!) || holders.Contains(identities[i].Fact.RequiredType!))
                    {
                        return true;
                    }
                }

                return false;
            }

            bool JoinsDeclared()
            {
                for (var current = scope; current is not null; current = current.Parent)
                {
                    foreach (var fact in current.Constraints?.DeclaredIdentityFacts ?? [])
                    {
                        if (holders.Contains(fact.Subject!) || holders.Contains(fact.RequiredType!))
                        {
                            return true;
                        }
                    }
                }

                return false;
            }
        }
        finally
        {
            rows.RemoveRange(start, rows.Count - start);
            this.identityBuilding.Remove(scope);
        }
    }

    // `type` with `to` for each part that is `from` (StatedClasses' links of one chain).
    private BoundType Exchanged(BoundType type, BoundType from, BoundType to)
    {
        var parts = new ExchangeRewrite(this, from, to);
        return parts.Part(type, OriginVariance.Covariant);
    }

    private readonly struct ExchangeRewrite(Binding binding, BoundType from, BoundType to) : IPartRewrite
    {
        public BoundOrigin Origin(BoundOrigin origin, OriginVariance variance, int place = -1) => origin;

        public BoundType Part(BoundType part, OriginVariance variance, in PartSite at = default)
        {
            var parts = this;
            return ReferenceEquals(part, from) ? to : part.NamesAssociatedProjection ? binding.RebuildEachPart(part, OriginVariance.Covariant, ref parts) : part;
        }
    }

    // An implementation limit (F's ruling 10; DECISIONS R7-M306): the size of OriginsAside's table, its nodes and the supplied premises
    // read, past which AddSuppliedPremises stops and the table is Limited; fixed, so one reading's cost has one bound whatever the supply's
    // shape: a reading cut at it costs no more than about one read whole below it (TypeDagScalingTest.ASupplyPastTheBudgetIsReadToItOnce).
    // Sized so a finite supply that fans out is read whole to eight levels, 2^8 premises from eight Contracts (fan6-v and fan7-v with a
    // level to spare; nine levels are past it: artifacts/units/g1985/c10/fan<d>), the review's chains and wide supplies far below it; a
    // clause refused at its Contract's declaration (an expanding supply) is not read.
    internal const int OriginsAsideBudget = 1 << 12;

    // SPEC 8.3.2: each identity that a Contract premise of the view's chain supplies, directly or through the Contract premises so
    // supplied, as a premise of `into`: a worklist over ContractSupply, each Contract premise once. A supplied holder whose associate
    // already stands on its own chain (a recursive supply: `T.(C).Next.(C).Next`) is joined with that earlier projection and read as it:
    // what the Contract supplies at one it supplies at the other, so the worklist ends and the classes hold every deeper identity (and
    // join the levels past the first, the price). A clause its Contract's declaration refuses (an expanding supply, SPEC 8.3.3: the
    // premise forming the growing set, FailPremise) supplies nothing, a dependent failure whose record is the Contract's. False past
    // OriginsAsideBudget. Each supply's Completion is the table's.
    private bool AddSuppliedPremises(BindingScope scope, IdentityClasses into)
    {
        for (var current = scope; current is not null; current = current.Parent)
        {
            if (current.Constraints is not { } environment)
            {
                continue;
            }

            foreach (var fact in environment.Facts)
            {
                if (fact.Kind == ConstraintKind.Contract && this.AvailableConstraintFact(environment, fact, out _) && this.suppliedMet.Add(fact))
                {
                    this.suppliedPremises.Add(fact);
                }
            }
        }

        var i = 0;
        for (; i < this.suppliedPremises.Count && into.Nodes + i <= OriginsAsideBudget; i++)
        {
            if (this.suppliedPremises[i] is not { Subject: { } holder, Contract: { Contract: { } shape } contract })
            {
                continue;
            }

            var available = this.AvailableContractPremise(contract, out var read);
            into.Read(read);
            var supply = new ContractSupply(this, shape, holder, scope);
            while (supply.MoveNext())
            {
                var (_, _, premise, clause) = supply.Current;
                if (!available || premise is not { } item)
                {
                    continue;
                }

                if (clause is not null && HirTables.Constraint(clause) is { } origin && this.FailedClauseRead(clause, origin) is { } refused)
                {
                    this.ScopeReads.Limit ??= refused; // A clause refused in its Contract's view supplies nothing: an Unknown over it rests on the Contract's record.
                    continue;
                }

                var first = this.conjuncts.Count;
                AddConjuncts(this.conjuncts, item);
                for (var c = first; c < this.conjuncts.Count; c++)
                {
                    var conjunct = this.conjuncts[c];
                    if (conjunct is { Kind: ConstraintKind.TypeIdentity, Subject: { } subject, RequiredType: { } required })
                    {
                        into.Premise(this.types.Erase(subject), this.types.Erase(required), read);
                    }
                    else if (conjunct is { Kind: ConstraintKind.Contract, Subject: { } supplied })
                    {
                        if (EarlierOnChain(supplied) is { } earlier)
                        {
                            into.Premise(this.types.Erase(supplied), this.types.Erase(earlier), read);
                            conjunct = this.InternConstraint(new(ConstraintKind.Contract, earlier, contract: conjunct.Contract));
                        }

                        if (this.suppliedMet.Add(conjunct))
                        {
                            this.suppliedPremises.Add(conjunct);
                        }
                    }
                }

                this.conjuncts.RemoveRange(first, this.conjuncts.Count - first);
            }

            into.Read(supply.Completion);
        }

        var whole = i == this.suppliedPremises.Count;
        this.IdentitySupplyWork += i;
        this.suppliedPremises.Clear();
        this.suppliedMet.Clear();
        return whole;

        // The nearest projection of `type`'s associated Type on its own subject's chain, else none.
        static BoundType? EarlierOnChain(BoundType type)
        {
            for (var link = type; link.Kind == BoundTypeKind.AssociatedProjection; link = link.Components[0])
            {
                if (!ReferenceEquals(link, type) && ReferenceEquals(link.Symbol, type.Symbol))
                {
                    return link;
                }
            }

            return null;
        }
    }

    // The verdict of `classes`, its caller's table over `a` and `b` in `scope` (ClassesOf), on `a is b`: Same (a class in state One);
    // where they leave it unproven, the premise error's read and the reading for the limit (IdentityRead). Each caller answers a
    // re-entered build itself (IdentityProven: nothing; HeadIdentityProven: InternalInvariant, HeadClasses).
    private bool ClassesProven(BoundType a, BoundType b, BindingScope scope, IdentityClasses classes, out IdentityClasses? read)
    {
        read = null;
        if (classes.Same(a, b))
        {
            return true;
        }

        this.ReadIdentityPremiseError(scope, a, b);
        read = this.IdentityRead(scope, a, b, classes);
        return false;
    }

    // SPEC 8.2.3 (revised (4): a head scope's Types; grounds), 8.5.5, 8.9.2 (14b) (O-639 (e) A1a; DECISIONS R7-M272): `a is b` in a head
    // scope (HeadScope, JointHeadScope), the Types as stored (written): one complete Type, or one class of the head scope's classes, whose
    // nodes are its premises' Types and its Types (r1.5: ConstraintEnvironment.HeadTypes; a joint head's are the pair's bindings and its
    // connective atoms' Types), and whose grounds are its identity premises, the bindings SelectedBindings gives its projection nodes and,
    // through its Owner, D's `origin` relations. No premise gate: a head's Types are not normalized, so a selected binding or an Origin
    // relation joins two Types in a head with no identity premise; the table is read only where the two are not one complete Type. `read`
    // is the answer's reading for the limit: AssociatedTypesAgree's record writer passes it to ReadIdentityLimit; SameEvidence answers
    // Unknown over a Limited one, which DecideAtLimit decides as the component's InferenceStates record (PLAN G1887). Readers:
    // ContractAgreement's AssociatedTypesAgree and AssociatedInference's SameEvidence (O-639 (e) AD); its verdict over a caller's table,
    // ClassesProven, also ContractAgreement's ReferencesRelate (O-639 (e) A1b).
    private bool HeadIdentityProven(BoundType a, BoundType b, BindingScope head, out IdentityClasses? read)
    {
        read = null;
        return this.SameCompleteType(a, b) || this.ClassesProven(a, b, head, this.HeadClasses(head, [a, b]), out read);
    }

    // The table a head scope's reading reads: ClassesOf over `asked` (a comparison's two Types, an identity atom's two Types, or none for
    // the base table); asking makes no node (r1.5): the asked Types are nodes because they are the head's Types (HeadTypes, seeded in
    // every reading of the view), so their projection nodes ground. A head scope has no validation step, so no declaration records a
    // class its table cuts at the closure limit and no reading rests on one (IdentityPremiseErrorRead): such a table (Cut) is read as the
    // head's Limited reading, ReadingOf's key with no closure and the Limited bit (SPEC 8.3.3 Limits; OE-114 item 2, OE-117 item 3 (5)): a
    // table of its own, so the base reading the view's other readers share (ContractSolver's RowsRequest in AD's per-(path, key) heads) is never
    // marked. So an answer left unproven over it is the declaration's refusal
    // (ReadIdentityLimit: AssociatedTypesAgree's Unknown, the pair's Error) or SameEvidence's Unknown (DecideAtLimit's InferenceStates
    // record at the component's least use, PLAN G1887), an atom reads Refuted there only where known heads differ
    // (ClassesRefuted), and Proven answers and Conflict classes stand: the pair is compared, or the limit recorded. A re-entered build is a
    // broken contract, never an answer: a build reaches no read of its own head scope: a nested evaluation reads another entry's (A1c's
    // per-(pair, key) scopes; A1b's, AD's per C3, C4). Readers: HeadIdentityProven, HeadIdentityReading, ContractAgreement's HeadsNeverMeet
    // and ReferencesRelate.
    private IdentityClasses HeadClasses(BindingScope head, ReadOnlySpan<BoundType?> asked)
    {
        var classes = this.ClassesOf(head, asked, out _);
        if (classes is { Cut: true, Limited: false })
        {
            classes = this.ReadingOf(head, SerialOf(head), this.identityAsked.Count, limited: true, out _); // A = ∅ in a head (no Contract premise)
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

        var classes = this.HeadClasses(head, [x, u]);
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
        var classes = this.ClassesOf(scope, [left, right], out _);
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
    // key walk's reader (Binding.Retention.PlaceKeys' View, PLAN G823), which chooses no premise: a class's constructed members are one.
    private void IdentityMembers(BoundType type, BindingScope scope, List<BoundType> into)
    {
        if (HasTypeIdentity(scope) && this.ClassesOf(scope, [type], out _) is { } classes)
        {
            classes.Members(type, into);
        }
    }

    // e2-7 (G1406-11's C1, R3.2; SPEC 8.2.3): a scope's step reading, the table its validation step records from: ClassesOf over X_s,
    // the sides of every identity fact the scope Declares (its written premises and the eager supply of its own Contract premises,
    // ConstraintEnvironment.DeclaredIdentityFacts), so their roots close at the step, and R(A(X_s)) is the table the recorder
    // (RecordIdentityPremiseError), its parent comparison and the record readers (IdentityPremiseErrorRead, HoldsClause) read. A scope with
    // no environment reads with no X. The sides are a range of identitySides, removed before it returns.
    private IdentityClasses? OwnClasses(BindingScope scope)
    {
        var start = this.identitySides.Count;
        for (var f = 0; scope.Constraints is { } environment && f < environment.DeclaredIdentityFacts.Count; f++)
        {
            this.identitySides.Add(environment.DeclaredIdentityFacts[f].Subject);
            this.identitySides.Add(environment.DeclaredIdentityFacts[f].RequiredType);
        }

        try
        {
            return this.ClassesOf(scope, CollectionsMarshal.AsSpan(this.identitySides)[start..], out _);
        }
        finally
        {
            this.identitySides.RemoveRange(start, this.identitySides.Count - start);
        }
    }

    // SPEC 8.2.3's premise errors at the validation step: a scope's own final error classes are recorded once per pass, from the evidence
    // available there, as that step's own proofs are; the environment stays valid (its facts stay evidence, and an erroneous class
    // publishes no member). R7-C3 C3d (PLAN G830, G797): one record per own error group (a cycle's component is one), at the last own
    // premise clause with a Type in it (SPEC 8.2.3's example marks that clause); a group no own clause reaches is the supplying
    // declaration's where its own classes hold the supplied clauses erroneous (a Contract for what its Constraints alone cause, reported
    // there, never again at a use), else the owner's. In the Final pass an own error class still waiting for its Origin declarations is
    // the located limit (an Origin attribute the judge could not decide), and a limit (Unsupported, the closure limit) stays the owner's
    // record, as before. e2-7 R3.2: the one recorder of a scope's premise error, once per pass, from its step reading (OwnClasses), whose
    // kinds, worst state, sites and numbering are that one table's; its own error groups are those the parent's step reading does not
    // hold (OwnError over OwnClasses(parent): a group the parent records is never recorded again in the child, SPEC 8.2.3). No closure
    // records: a group any reading forms in the scope has a side the scope Declares, so its class is in the step's table (R3.2's proof,
    // with the closures' pair rows, G1406-16 B1); a group formed only past a Limited closure's bound is the residual STATUS names, its
    // reader refusing.
    private bool RecordIdentityPremiseError(BindingScope scope, BindingMode mode)
    {
        if (scope.Constraints is not { HasTypeIdentity: true } environment || this.identityRecorded.ContainsKey(scope) ||
            this.OwnClasses(scope) is not { Worst: not IdentityClasses.One } own)
        {
            return false;
        }

        var start = this.identityGroups.Count;
        try
        {
            var (worst, waiting, limited) = own.OwnError(scope.Parent is { } parent ? this.OwnClasses(parent) : null, this.identityGroups);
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
        foreach (var (derived, source, origin) in environment.DerivedFacts)
        {
            if (!ReferenceEquals(derived, fact))
            {
                continue;
            }

            if (origin is not { Parent: { } declaration } || HirTables.Constraint(origin) is not { } clause ||
                (this.HoldsClause(scope, source.Declaration, clause) ? source.Declaration : this.HoldsClause(scope, declaration, clause) ? declaration : null) is not { } holder)
            {
                return null;
            }

            held ??= holder;
        }

        return held;
    }

    // Whether a declaration outside `scope`'s chain holds a clause erroneous in its own classes: its step reading (OwnClasses, e2-7 R3.2),
    // the table its own records come from (rule W).
    private bool HoldsClause(BindingScope scope, Koto declaration, BoundConstraint clause)
    {
        if (!this.scopes.TryGetValue(declaration, out var source))
        {
            return false;
        }

        for (var current = scope; current is not null; current = current.Parent)
        {
            if (ReferenceEquals(current, source))
            {
                return false;
            }
        }

        return this.OwnClasses(source) is { } classes && (classes.Holds(clause.Subject) || classes.Holds(clause.RequiredType));
    }

    // SPEC 8.2.3, 23.1.2: a declaration whose own failure is its premise error keeps its context, as a shape violation keeps its signature:
    // the error is reported once, at it, and its other checks are judged as in a valid view.
    // R7-C3 (B1'): any failed premise is this context's case: an identity premise error recorded at the declaration (identityRecorded),
    // or a premise whose proof failed and left the evidence (FailPremise), both its own record; and SPEC 13.3.4's direction contradiction
    // as its owner's own record (a premise error by 8.2.3's site, x41n's Reading 1), whose pair of clause instances fails no premise (F's C2
    // ruling 324).
    private bool KeepsPremiseErrorContext(Koto declaration)
        => this.scopes.TryGetValue(declaration, out var scope) && scope.Constraints is { } environment &&
            ((this.identityRecorded.TryGetValue(scope, out var recorded) && recorded.Own) ||
                ReferenceEquals(environment.FailedPremise?.Use, declaration) || this.RecordedFailure(declaration) == BindingRequirement.ArithmeticDirection);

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
    // e2-7 R3.2 (rule W): the producer's classes are its step reading (OwnClasses), the table its records come from, so a node rests on a
    // premise error only where a step recorded its group; a class in error only in the reader's own Limited reading refuses there.
    private PremiseFailure? IdentityPremiseErrorRead(BindingScope scope, BoundType? a, BoundType? b)
    {
        BindingScope? producer = null;
        for (var current = scope; current is not null && this.identityRecorded.Count != 0; current = current.Parent)
        {
            // The producer's own checks (its frame) are the error's sites where it records at the owner, never its readers
            // (ChecksOwnSite); with its records at its clauses or its supplier (R7-C3 C3d) they read it as any check does.
            if (this.identityRecorded.TryGetValue(current, out var recorded) && recorded.Own && (recorded.Site is not null || !this.ChecksOwnSite(current.Owner)) &&
                this.OwnClasses(current) is { } classes && (classes.Holds(a) || classes.Holds(b)))
            {
                producer = current;
            }
        }

        return producer?.Constraints!.Cause(producer.Owner) ?? this.ContractRestRead(scope, a, b);
    }

    // SPEC 8.8.2, 8.3.2, 8.3.3 Limits, 23.1.2 (O-639 (e) A2, A4-2; the owner's O-690 (a) and O-691 (a); DECISIONS R7-M271, R7-M275):
    // the failed input a judgment over `a` and `b` reads where a part of either rests on a record ContractTypes left it
    // unresolved on: the first rested projection's record (RestOf: a reached limit's), else the first part's entry in `scope`
    // (contractRests: a Language record); its cause, whose record the judgment rests on; none for none. Its readers:
    // IdentityPremiseErrorRead and J1's judgment (ProveProposition, its proof's limit).
    private PremiseFailure? ContractRestRead(BindingScope scope, BoundType? a, BoundType? b)
    {
        if ((RestOf(a) ?? RestOf(b)) is { } rest)
        {
            return this.ConstraintScope(rest).FailedCause(rest);
        }

        if (this.contractRests.Count == 0)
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
    // published value (its candidate, the Origin its declaration or an attached equality fixes, a call-fixed region read in turn), after the
    // receiver resolution; in a declaration's frame the declarations alone (DeclaredAtUse). A `var` region, a region with no value and a
    // region a nested body only names stay as they are. A read that took a value (OriginAtUse differs from SlotAtUse, the region kept)
    // leaves the table and the walk not Complete, as an availability read that is not final in the publication does (the class header's
    // Kept rows): the value is of a body still being bound, as every identity request in a body is made while it binds, so neither the
    // table (ReadingOf) nor what the walk forms (KeepRows, CloseRoot) is kept, and tables reset per pass, so none outlives a value change.
    private bool OriginsAgree(BoundOrigin? a, BoundOrigin? b, IdentityClasses classes, ref bool provisional)
    {
        var (scope, valued) = (classes.Scope!, false);
        if (a is not null && b is not null && !ReferenceEquals(a, b))
        {
            var body = ScopeBody(scope);
            (a, b) = (this.IdentityEnd(a, scope.Owner, body, ref valued), this.IdentityEnd(b, scope.Owner, body, ref valued));
        }

        if (valued)
        {
            classes.Read(Completion.Provisional);
            this.WalkAvailable(true, Completion.Provisional);
        }

        return this.OriginOutlivesRead(a, b, scope.Owner, ref provisional) && this.OriginOutlivesRead(b, a, scope.Owner, ref provisional);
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

    // The path head's `origin` relation (AssociatedTypes.Specification's HeadConditions; O-639 (e) A2): one way of the judgment in a
    // declaration's frame, its ends read through the declarations at `owner` (DeclaredAtUse: chains, meets and projections resolved).
    private bool OriginOutlivesAt(BoundOrigin? longer, BoundOrigin? shorter, Koto owner, ref bool provisional)
        => longer is null || shorter is null || ReferenceEquals(longer, shorter) ? ReferenceEquals(longer, shorter)
            : this.OriginOutlivesRead(this.DeclaredAtUse(longer, owner), this.DeclaredAtUse(shorter, owner), owner, ref provisional);

    // One way of OriginsAgree over ends already read (O-639 (e) A2; an `origin longer outlives shorter` relation is this half alone): the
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
            if (this.originDeclarations.TryGetValue(current, out var declaration) && !declaration.Completed)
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
