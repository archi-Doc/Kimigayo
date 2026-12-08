// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// The associated-inference owner's discovery (R7-C4, PLAN G172; design Revision 2 §3.2-§3.3; the owner's O-484 (1 a)): once per pass, before
// any inferred binding is read, what each inferring definition can read and the components the inferring definitions form under it.
// - Inputs: the pass's inferring definitions (the batches with paths, PrepareAssociatedInference) and their members' Types as written: each
//   function's result and parameters, in the definition's container and in each conditional block (SPEC 8.5.5: the declared results and
//   the identification keys are a source's reads); and the premises its runs read (O-639 (e) AD-D; SPEC 8.2.3, 8.8.2: identification,
//   usability and the evidence's formation read each path's scope chain): the Constraint clauses of the definition's declaration and of
//   each enclosing declaration, each path's conditional block (its conformance clause and conditions), and the Constraint clauses of each
//   Contract of the pass their Contract atoms name that holds an identity clause, with its ancestors' (SPEC 8.3.2: a Contract premise
//   supplies them). All are read from their syntax through each use's one lookup (NamePath), never a bound header (a use whose head an
//   alias imported reads the alias's target as its qualifier: SPEC 18.2.2, the parts table's alias row), by declaration rows
//   (O-639 (e) R-H: each part walked once per pass, whoever asks); the pass's identities' paths with their bindings and heads as bound
//   (Constraint clauses, bound before discovery; O-639 (e) A1c); the pass's inherited paths and every declaration part holding a written
//   Type (DiscoverEligibility's parts table), by declaration rows (O-639 (e) A1e; SPEC 8.6.1, 8.2.3, 8.5.5; 11.6's Initializer: PLAN G1849).
// - Outputs: per batch its Heads (the definitions its written Types and premises name, at any depth), Reads (the inferring definitions
//   it can read: a projection's subject definition; for a value-dependent projection, one whose subject is itself a projection, every
//   inferring definition among the Heads of the definition that subject reads and of what that definition reads, closed: SPEC 8.5.5
//   Extraction reads the subject's value first; the agreement entries on a projected Type it names) and its projection reads by owning
//   part (MemberReads: a member; the declaration for its and its enclosing declarations' clauses and the Contracts' clauses, which every
//   run reads; a block's conditions, which usability reads for that path); the held entries of each Type's range (HeldEntry; DECISIONS
//   R7-M<c>: its agreement entries, then its reference entries, O-639 (e) A1b; "agreement entries" below means both) with their Reads;
//   the rows of the eligibility closure, their SCCs and hubs, the eligibility entries (one per inherited path whose heir's
//   name closure holds a hole or a Type with agreement entries) and the held clauses' reference entries, which read the closure through
//   one hub per SCC (O-639 (e) A1e; DECISIONS R7-M<c>); the components of the nodes, inferring definitions and entries, under Reads in
//   Tarjan's emission order (each after every component it reads), and each node's component (InferenceNode.Component).
// - Invariants: a function of the declarations, whichever order Tarjan visits; no inferred binding, normalization, identification or
//   proof is read; Reads only grows to its fixpoint; a premise read that no run takes only merges components and enlarges Reach (more
//   state keys, the same answers). A generic definition's parameter names no definition: its argument's definitions are
//   among the subject's Heads (D2-B1). A batch's Heads and reads are those of the (row, part) set it reads (its members, its scope
//   chain's and the named Contracts' clauses, its root paths' conditions), whoever walked the part first; a row's other parts give it
//   Heads only. An eligibility entry's Reach holds every hole and entry of its heir's closure (a reference entry's, of its Type's
//   closure), and a hole's every hub its closure names (an entry-less verification reads only published facts; a path's stored bindings
//   are published when the pass's requests end, so inside a request CheckConformance reads a missing one as undecided). The walks keep
//   their work on the batches' lists and this owner's stack (no host recursion per definition: a chain of 10,000 definitions is 10,000
//   steps).
// - Prohibitions: no read of an inferred value (an entry's walk substitutes, never normalizes); no state but the nodes' discovery fields
//   and the lists below, reset here each pass.
// Every batch present after PrepareAssociatedInference drops the inactive ones has paths (an active batch's paths include the one
// that made it active), so a batch found by its Type infers.
// - The binding a written projection or a requirement's Type names is decided by identity, directly or through the definition's one
//   published equality (NamesBinding; C4 rulings 13 (1), 17 B1): the source list and Reach's edges read the same fact, never a spelled
//   name. The validator (ValidateInferenceRead) makes a read outside Reach a broken contract (InternalInvariant_Kd), never a count.
public sealed partial class Binding
{
    // The nodes of the pass in Tarjan's emission order (each component after every component it reads).
    private readonly List<InferenceNode> inferenceComponents = new();

    // Discovery's work list (an SCC's nodes in DiscoverEligibility, Tarjan's stack, then the Reach walk's), kept with its capacity across
    // passes.
    private readonly List<InferenceNode> inferenceWork = new();

    private readonly Stack<InferenceNode> inferenceTarjan = new();

    // The Contracts one batch's premise walk reaches (DiscoverPremises), each once, in the order reached: its work list (a batch reaches
    // few), cleared per batch, capacity kept.
    private readonly List<BoundContract> inferenceContracts = new();

    // Names by declaration (O-639 (e) R-H; DECISIONS R7-C4's discovery line): a declaration's row is its parts, each walked once per pass
    // whoever asks (Part, kept by the scope it is walked in: a function's own, a conditional block's, the declaration's own): a function
    // member's header and a conditional block's conformance clause and conditions (read by their definition's batch and its row) and a
    // declaration's or a Contract's Constraint clauses (read by every batch it encloses or whose premises name it). A part holds, in walk
    // order, the definitions it names (Heads: structs, enums and Contracts), its projection reads on inferring definitions and agreement
    // entries (WrittenRead, Member the part) and the Contracts its Contract atoms name with their ancestors (a premise's supply), as
    // ranges of the three arenas. Made in discovery, before the first request; cleared each pass, capacities kept.
    private readonly Dictionary<BindingScope, DeclarationPart> declarationParts = new(ReferenceEqualityComparer.Instance);

    private readonly List<BindingSymbol> declarationHeads = new();

    private readonly List<WrittenRead> declarationReads = new();

    private readonly List<BoundContract> declarationContracts = new();

    // The rows of the eligibility closure (O-639 (e) A1e; design §2.5 items 1-6): per declaration of the pass the closure reached (RowOf),
    // the rows its parts' Heads name (WalkRow: an edge range of declarationRowEdges), its SCC under them (ConnectGraph, emission order) and
    // per SCC its rows (a range of declarationSccRows), whether it or an SCC it names holds a hole or an agreement entry (Hole), its hub
    // (its first eligibility entry, else its first reference entry) and its Cover (the hubs a hole or an agreement entry there reads, a
    // range of declarationCovers). Made in discovery, before the first request; cleared each pass, capacities kept.
    private readonly Dictionary<BindingSymbol, int> declarationRows = new(ReferenceEqualityComparer.Instance);

    private readonly List<BindingSymbol> declarationRowSymbols = new();

    private readonly List<(int Start, int Count)> declarationRowRanges = new();

    private readonly List<int> declarationRowEdges = new();

    private readonly List<int> declarationSccRows = new();

    private readonly List<DeclarationScc> declarationSccs = new();

    private readonly List<HeldEntry> declarationCovers = new();

    // Per binding of the component under request, by its entry (DiscoverValues; C4 ruling 11): its sources and its direct reads (canonical
    // entries) in two arenas, the strongly connected components of the bindings under those reads (Tarjan's state per entry), and each such
    // component's Reach as sorted entries in an arena, made at its first need. Request-local, capacity kept.
    private readonly List<(BoundConformancePath Path, BoundRequirement Requirement)> inferenceValueSources = new();

    private readonly List<int> inferenceEdges = new();

    private readonly List<(int Start, int Count)> inferenceValueSourceRanges = new();

    private readonly List<(int Start, int Count)> inferenceValueEdgeRanges = new();

    private readonly List<int> inferenceValueIndex = new();

    private readonly List<int> inferenceValueLow = new();

    private readonly List<int> inferenceValueScc = new();

    private readonly List<int> inferenceValueVisit = new();

    private readonly List<(int Entry, int Cursor)> inferenceValueWork = new();

    private readonly List<int> inferenceValueStack = new();

    private readonly List<int> inferenceReachArena = new();

    private readonly List<(int Start, int Count)> inferenceReachOf = new();

    // The published equalities one NamesIdentity walk has read.
    private readonly List<AssociatedBinding> inferenceEqualities = new();

    // The pass's held entries (O-639 (e) A1c §3.4), made first in discovery and reused in place (heldEntryCount in use); each by value, a
    // pair in both orders (HeldEntryOf); each Type's entries as one range (the entries a projection on it reads).
    private readonly List<HeldEntry> heldEntries = new();

    private readonly Dictionary<HeldFactKey, HeldEntry> heldEntryIndex = new();

    private readonly Dictionary<BindingSymbol, (int Start, int Count)> heldEntriesOf = new(ReferenceEqualityComparer.Instance);

    private int heldEntryCount;

    private int inferenceVisit;

    // The stamp of the walk that fills one reader's reads (a batch's sink, an entry's pair walk: its Reads; DiscoverValues: an entry's
    // edges): a read is taken once by its mark (a node's Visit; an entry's inferenceValueVisit slot), WalkFromHub's form, never a scan. Each
    // such walk starts on an empty list and runs no other stamp user. InferenceReadWork counts the checks.
    private int inferenceReadVisit;

    private long inferenceReadChecks;

    // The component's canonical entries (ConnectValues), so a Reach of that many covers it.
    private int inferenceCanonicalCount;

    private void AddOnce(List<InferenceNode> reads, InferenceNode read)
    {
        this.inferenceReadChecks++;
        if (read.Visit != this.inferenceReadVisit)
        {
            read.Visit = this.inferenceReadVisit;
            reads.Add(read);
        }
    }

    private void DiscoverInferenceComponents()
    {
        this.inferenceComponents.Clear();
        this.declarationParts.Clear();
        this.declarationHeads.Clear();
        this.declarationReads.Clear();
        this.declarationContracts.Clear();
        this.DiscoverAgreements(); // before the batches' walks, which read the entries
        var agreements = this.heldEntryCount;
        for (var batches = this.associatedInference.Values.In(this.pass); batches.MoveNext();)
        {
            if (batches.Current is { } batch && batch.Paths.Count > 0)
            {
                batch.Heads.Clear();
                batch.Reads.Clear();
                this.inferenceReadVisit = ++this.inferenceVisit;
                batch.Dependent.Clear();
                batch.MemberReads.Clear();
                batch.Index = -1;
                batch.Component = -1;
                var container = (DeclarationContainerKoto)batch.Type.Declaration;
                for (var i = 0; i < container.Members.Count; i++)
                {
                    this.TakeMember(batch, container.Members[i]);
                }

                this.TakePremises(batch, container);
            }
        }

        for (var e = 0; e < agreements; e++)
        {
            this.DiscoverEntryReads(e);
        }

        this.DiscoverEligibility(agreements); // its entries after the agreement ranges, before the fixpoint (B2 (7))

        // A value-dependent projection reads every inferring definition among the Heads its subject's definition can name, and what that
        // definition reads, to the fixpoint (Reads only grows; the inferring definitions are finite).
        for (var changed = true; changed;)
        {
            changed = false;
            for (var batches = this.associatedInference.Values.In(this.pass); batches.MoveNext();)
            {
                if (batches.Current is { } batch && batch.Paths.Count > 0)
                {
                    for (var i = 0; i < batch.Dependent.Count; i++)
                    {
                        changed |= this.AddHeadReads(batch, batch.Dependent[i]);
                    }
                }
            }
        }

        var counter = 0;
        for (var batches = this.associatedInference.Values.In(this.pass); batches.MoveNext();)
        {
            if (batches.Current is { } batch && batch.Paths.Count > 0 && batch.Index < 0)
            {
                this.ConnectInference(batch, ref counter);
            }
        }

        for (var e = 0; e < this.heldEntryCount; e++)
        {
            if (this.heldEntries[e].Index < 0)
            {
                this.ConnectInference(this.heldEntries[e], ref counter);
            }
        }
    }

    // SPEC 8.9.2 as revised, 8.3.3 Finality (O-639 (e) A1c §3.4; DECISIONS R7-M<c>): an agreement entry for each pair of one identity's direct
    // paths and associated requirement not stored as one object (OneObject; a binding not stored yet is not), also in a pass with no
    // inferring definition. Until A2 a pair with an inherited path has none (it agrees only as one object: HeldAgreement), until A3 none
    // across references.
    private void DiscoverAgreements()
    {
        this.heldEntryCount = 0;
        this.heldEntryIndex.Clear();
        this.heldEntriesOf.Clear();
        foreach (var identities in this.impls.InPass.ByType)
        {
            var start = this.heldEntryCount;
            foreach (var identity in identities)
            {
                var paths = this.impls.PathsOf(identity);
                for (var i = 0; i < paths.Count; i++)
                {
                    for (var j = 0; j < i && paths[i].InheritedFrom is null; j++)
                    {
                        foreach (var key in paths[i].Contract.Contract!.AssociatedStorage)
                        {
                            if (paths[j].InheritedFrom is null && !OneObject(paths[i], paths[j], key))
                            {
                                this.AddHeldEntry(HeldFactKey.Agreement(paths[i], paths[j], key), paths[i].Use);
                            }
                        }
                    }
                }
            }

            this.DiscoverReferences(identities[0].Type);
            if (this.heldEntryCount > start)
            {
                this.heldEntriesOf[this.heldEntries[start].Type] = (start, this.heldEntryCount - start);
            }
        }
    }

    // SPEC 8.5.1 Qualification, 8.3.3 Finality (O-639 (e) A1b; DECISIONS R7-M<c>): a reference entry for each two references of a held
    // clause of `type` that specifies (an identity atom), whose relation reads the Type head (ReadsTypeHead); one entry per pair, its use
    // the first such clause; in the Type's range after its agreements, so a projection on the Type reads them (Answers).
    private void DiscoverReferences(BindingSymbol type)
    {
        var scope = this.scopes[type.Declaration];
        for (var c = 0; c < scope.HeldClauseCount; c++)
        {
            var held = scope.HeldClauses![c];
            if (held.Atom is null)
            {
                continue; // a clause that specifies nothing has no entries: its judgment after completion reads the relation directly
            }

            for (var i = 0; i < held.References.Count; i++)
            {
                for (var j = 0; j < i; j++)
                {
                    var fact = HeldFactKey.Reference(type, held.References[i], held.References[j]);
                    if (ReadsTypeHead(held.References[i], held.References[j]) && this.HeldEntryOf(fact) is null)
                    {
                        this.AddHeldEntry(fact, held.Clause);
                    }
                }
            }
        }
    }

    private void AddHeldEntry(in HeldFactKey fact, Koto use)
    {
        if (this.heldEntryCount == this.heldEntries.Count)
        {
            this.heldEntries.Add(new());
        }

        var entry = this.heldEntries[this.heldEntryCount++];
        (entry.Fact, entry.Use) = (fact, use);
        (entry.Index, entry.Component, entry.RequestIndex, entry.Published, entry.Answer) = (-1, -1, -1, false, ConstraintProof.Unknown);
        entry.LimitUse = null;
        entry.Reads.Clear();
        this.heldEntryIndex[fact] = entry;
        this.heldEntryIndex[fact.Reversed] = entry; // a pair is one entry in either order
    }

    // The pass's entry of `fact`, or none, by value (the gate's lookup, HeldAgreement; an eligibility's, read by CheckConformance's arm,
    // ProvenWitnesses, EligibilityUnpublished and HoldsInferenceLimit; its entry in the open request has RequestIndex >= 0).
    private HeldEntry? HeldEntryOf(in HeldFactKey fact) => this.heldEntryIndex.TryGetValue(fact, out var entry) ? entry : null;

    // Whether an inherited path's eligibility is not final (O-639 (e) A1e; Excluded's `pending`): before this pass's discovery made its
    // entries (as HeldAgreement's readiness), or its entry unpublished (held in its request, or before its component ran). An entry-less
    // path's verification reads only published facts, so its answer is final.
    private bool EligibilityUnpublished(BoundConformancePath path)
        => !this.associatedInferenceReady || this.HeldEntryOf(HeldFactKey.Eligibility(path)) is { Published: false };

    // A range entry's Reads (O-639 (e) A1c; DECISIONS R7-M<c>): what the Types its judge compares and its head holds name: an agreement's,
    // every key's binding of both paths as a head Type (WrittenBinding; an inferred binding reads its definition) and both heads'
    // premises; a reference's (O-639 (e) A1b), none here: its Type's name closure's, through its SCC's hub (DiscoverEligibility). One walk
    // per pair: a later key's entry of the same pair (adjacent) copies the first's Reads. The walk substitutes, never normalizes, and
    // reads no inferred binding. An eligibility entry never reaches it (its Reads are DiscoverEligibility's, after the ranges).
    private void DiscoverEntryReads(int e)
    {
        var entry = this.heldEntries[e];
        if (e > 0 && this.heldEntries[e - 1].Fact.Pair == entry.Fact.Pair)
        {
            entry.Reads.AddRange(this.heldEntries[e - 1].Reads);
            return;
        }

        this.inferenceReadVisit = ++this.inferenceVisit;
        if (entry.Fact.Kind == HeldKind.Agreement)
        {
            for (var side = 0; side < 2; side++)
            {
                var path = side == 0 ? entry.Fact.Path! : entry.Fact.Other!;
                foreach (var key in path.Contract.Contract!.AssociatedStorage)
                {
                    this.AddBindingReads(entry, path, key);
                }

                foreach (var fact in this.HeadScope(path.Scope).Constraints!.DirectFacts)
                {
                    this.AddFactReads(entry, fact);
                }
            }
        }
    }

    // A path's binding of `key` as a head Type reads: as written, what it names; a held clause's (O-639 (e) A1b), its Type's reference
    // entries (also its agreement entries on `key`, this entry included: a self-read and one merged component, an over-approximation Tarjan
    // holds, costing states); an inferred one, its definition.
    private void AddBindingReads(HeldEntry entry, BoundConformancePath path, BoundRequirement key)
    {
        if (this.WrittenBinding(path, key) is { } written)
        {
            this.AddNamedReads(entry, written);
        }
        else if (this.HeldClauseNaming(path.Type, key) is not null)
        {
            this.AddEntriesOn(entry, path.Type, key.Symbol);
        }
        else if (this.InferenceHole(path, key) && this.InferringDefinition(path.Type) is { } hole)
        {
            this.AddOnce(entry.Reads, hole);
        }
    }

    // The inferring definitions and entries `type` names (its projections at any depth: the subject's batch, the subject Type's entries on
    // the key).
    private void AddNamedReads(HeldEntry entry, BoundType type)
    {
        if (type.Kind == BoundTypeKind.AssociatedProjection && type.Components[0].Symbol is { } subject)
        {
            if (this.InferringDefinition(subject) is { } batch)
            {
                this.AddOnce(entry.Reads, batch);
            }

            if (type.Symbol is { } associated)
            {
                this.AddEntriesOn(entry, subject, associated);
            }
        }

        for (var i = 0; i < type.Components.Count; i++)
        {
            this.AddNamedReads(entry, type.Components[i]);
        }
    }

    // The entries of `type`'s range a projection naming `associated` reads (HeldFactKey.Answers).
    private void AddEntriesOn(HeldEntry entry, BindingSymbol type, BindingSymbol associated)
    {
        if (this.heldEntriesOf.TryGetValue(type, out var range))
        {
            for (var e = range.Start; e < range.Start + range.Count; e++)
            {
                if (this.heldEntries[e].Fact.Answers(associated))
                {
                    this.AddOnce(entry.Reads, this.heldEntries[e]);
                }
            }
        }
    }

    // A head premise's Types (an identity or Semantics atom's subject and Type; a connective's operands).
    private void AddFactReads(HeldEntry entry, BoundConstraint fact)
    {
        if (fact.Subject is { } subject)
        {
            this.AddNamedReads(entry, subject);
        }

        if (fact.RequiredType is { } required)
        {
            this.AddNamedReads(entry, required);
        }

        if (fact.Left is { } left)
        {
            this.AddFactReads(entry, left);
        }

        if (fact.Right is { } right)
        {
            this.AddFactReads(entry, right);
        }
    }

    // SPEC 8.6.1, 8.2.3, 8.5.5 (O-639 (e) A1e; DECISIONS R7-C4's discovery line, R7-M<c>): the eligibility entries and their Reads, after
    // the agreements', and the reference entries' Reads. Every Type an inherited path's verification reads is built from declarations in
    // its heir's name closure (the rows its parts name, closed), so a path whose heir's closure holds a hole of the pass or a Type with
    // agreement entries gets an entry, outside heldEntriesOf; a held clause's reference entry's judge builds its Types from its own Type's
    // closure the same way, so it reads that closure too. An SCC with a hub (its first eligibility entry, else its first reference entry)
    // is read through it: its other entries, holes and agreement entries read the hub and the hub reads each, and the hub reads, by one
    // walk stopping at SCCs with a hub (read through that hub), the holes and agreement entries of the SCCs it names; a hole or an
    // agreement entry of an SCC without a hub reads that SCC's Cover (the hubs its closure names through SCCs without one). Only in a pass
    // with an inherited path and a hole or an agreement entry, or with a reference entry; rows from the heirs, the holes and the
    // agreements' Types (a reference entry's Type in every such pass).
    private void DiscoverEligibility(int agreements)
    {
        this.declarationRows.Clear();
        this.declarationRowSymbols.Clear();
        this.declarationRowRanges.Clear();
        this.declarationRowEdges.Clear();
        this.declarationSccRows.Clear();
        this.declarationSccs.Clear();
        this.declarationCovers.Clear();
        var (paths, inherited, holes, references) = (this.impls.InPass.Paths, false, agreements > 0, false);
        for (var p = 0; p < paths.Count; p++)
        {
            if (paths[p].InheritedFrom is not null)
            {
                inherited = true;
                this.RowOf(paths[p].Type);
            }
        }

        for (var batches = this.associatedInference.Values.In(this.pass); inherited && batches.MoveNext();)
        {
            if (batches.Current is { } batch && batch.Paths.Count > 0)
            {
                holes = true;
                this.RowOf(batch.Type);
            }
        }

        // A range entry's Type is a row where an inherited path's verification may read it; a held clause's reference entry reads its own
        // Type's name closure.
        for (var e = 0; e < agreements; e++)
        {
            references |= this.heldEntries[e].Fact.Kind == HeldKind.Reference;
            if (inherited || this.heldEntries[e].Fact.Kind == HeldKind.Reference)
            {
                this.RowOf(this.heldEntries[e].Type);
            }
        }

        if (!(inherited && holes) && !references)
        {
            return;
        }

        for (var r = 0; r < this.declarationRowSymbols.Count; r++)
        {
            this.WalkRow(r); // may make rows, walked in turn
        }

        // The rows' SCCs (item 2), each emitted after those it names, and each SCC's rows as one range.
        var (rows, scc, counter, sccs) = (this.declarationRowSymbols.Count, this.inferenceValueScc, 0, 0);
        this.ResetGraph(rows);
        for (var root = 0; root < rows; root++)
        {
            if (this.inferenceValueIndex[root] < 0)
            {
                this.ConnectGraph(root, this.declarationRowRanges, this.declarationRowEdges, ref counter, ref sccs);
            }
        }

        for (var s = 0; s < sccs; s++)
        {
            this.declarationSccs.Add(default);
        }

        for (var r = 0; r < rows; r++)
        {
            this.declarationSccs[scc[r]] = this.declarationSccs[scc[r]] with { RowCount = this.declarationSccs[scc[r]].RowCount + 1 };
            this.declarationSccRows.Add(-1);
        }

        for (int s = 0, start = 0; s < sccs; s++)
        {
            var count = this.declarationSccs[s].RowCount;
            this.declarationSccs[s] = new(start, 0, false, null, 0, 0);
            start += count;
        }

        for (var r = 0; r < rows; r++)
        {
            var x = this.declarationSccs[scc[r]];
            this.declarationSccRows[x.Rows + x.RowCount] = r;
            this.declarationSccs[scc[r]] = x with { RowCount = x.RowCount + 1 };
        }

        // Hole (item 2, S1 (a)): a member is a hole of the pass or a Type with agreement entries, or an SCC it names has Hole.
        for (var s = 0; s < sccs; s++)
        {
            var x = this.declarationSccs[s];
            var hole = false;
            for (var i = x.Rows; i < x.Rows + x.RowCount && !hole; i++)
            {
                var row = this.declarationSccRows[i];
                hole = this.InferringDefinition(this.declarationRowSymbols[row]) is not null || this.heldEntriesOf.ContainsKey(this.declarationRowSymbols[row]);
                var (edges, count) = this.declarationRowRanges[row];
                for (var k = edges; k < edges + count && !hole; k++)
                {
                    hole = this.declarationSccs[scc[this.declarationRowEdges[k]]].Hole;
                }
            }

            this.declarationSccs[s] = x with { Hole = hole };
        }

        // Entries (item 3), each SCC's first its hub.
        for (var p = 0; p < paths.Count; p++)
        {
            if (paths[p].InheritedFrom is not null && this.declarationRows.TryGetValue(paths[p].Type, out var heir) && scc[heir] is var s &&
                this.declarationSccs[s] is { Hole: true } x)
            {
                this.AddHeldEntry(HeldFactKey.Eligibility(paths[p]), paths[p].Use);
                if (x.Hub is null)
                {
                    this.declarationSccs[s] = x with { Hub = this.heldEntries[this.heldEntryCount - 1] };
                }
            }
        }

        // SPEC 8.2.3 Projections, 8.5.1 (O-639 (e) A1b; DECISIONS R7-M<c>): a reference entry's judge builds Types from its Type's
        // declarations as an inherited path's verification does from its heir's (the head premises' Types, a binding a named declaration
        // writes or infers), so it is an entry of its row's SCC (Hole: its Type has range entries): an SCC with no eligibility hub has its
        // first reference entry as its hub.
        for (var e = 0; references && e < agreements; e++)
        {
            if (this.heldEntries[e] is { Fact.Kind: HeldKind.Reference } entry && scc[this.declarationRows[entry.Type]] is var s &&
                this.declarationSccs[s] is { Hub: null } x)
            {
                this.declarationSccs[s] = x with { Hub = entry };
            }
        }

        if (this.heldEntryCount == agreements && !references)
        {
            return;
        }

        // Covers (item 4), in emission order: the SCC's hub, else the Covers of the SCCs it names, each hub once.
        for (var s = 0; s < sccs; s++)
        {
            var x = this.declarationSccs[s];
            if (!x.Hole)
            {
                continue;
            }

            var covers = this.declarationCovers.Count;
            if (x.Hub is { } hub)
            {
                this.declarationCovers.Add(hub);
            }
            else
            {
                this.AddNamedCovers(x);
            }

            this.declarationSccs[s] = x with { Covers = covers, CoverCount = this.declarationCovers.Count - covers };
        }

        // Reads (item 5): each hole and agreement entry reads its SCC's Cover; each hub walks from its SCC (WalkFromHub: it reads its
        // SCC's holes and agreement entries); each entry and its hub read each other.
        for (var s = 0; s < sccs; s++)
        {
            if (this.declarationSccs[s] is { Hole: true } x)
            {
                this.ReadCover(x);
                if (x.Hub is { } hub)
                {
                    this.WalkFromHub(s, hub);
                }
            }
        }

        for (var e = agreements; e < this.heldEntryCount; e++)
        {
            var (entry, hub) = (this.heldEntries[e], this.declarationSccs[scc[this.declarationRows[this.heldEntries[e].Type]]].Hub!);
            if (!ReferenceEquals(entry, hub))
            {
                // An eligibility entry's Reads are empty here; its hub's hold no eligibility entry of its own SCC.
                entry.Reads.Add(hub);
                hub.Reads.Add(entry);
            }
        }
    }

    // A hubless SCC's Cover (item 4): the hubs of the Covers of the SCCs it names, each once (a visit stamp), onto declarationCovers.
    private void AddNamedCovers(DeclarationScc x)
    {
        var visit = ++this.inferenceVisit;
        for (var i = x.Rows; i < x.Rows + x.RowCount; i++)
        {
            var (edges, count) = this.declarationRowRanges[this.declarationSccRows[i]];
            for (var k = edges; k < edges + count; k++)
            {
                var named = this.declarationSccs[this.inferenceValueScc[this.declarationRowEdges[k]]];
                for (var c = named.Covers; c < named.Covers + named.CoverCount; c++)
                {
                    if (this.declarationCovers[c].Visit != visit)
                    {
                        this.declarationCovers[c].Visit = visit;
                        this.declarationCovers.Add(this.declarationCovers[c]);
                    }
                }
            }
        }
    }

    // The holes and agreement entries of an SCC's rows (item 5's nodes), in row order, on the work list.
    private List<InferenceNode> SccNodes(DeclarationScc x)
    {
        var nodes = this.inferenceWork;
        nodes.Clear();
        for (var i = x.Rows; i < x.Rows + x.RowCount; i++)
        {
            var symbol = this.declarationRowSymbols[this.declarationSccRows[i]];
            if (this.InferringDefinition(symbol) is { } batch)
            {
                nodes.Add(batch);
            }

            if (this.heldEntriesOf.TryGetValue(symbol, out var range))
            {
                for (var e = range.Start; e < range.Start + range.Count; e++)
                {
                    nodes.Add(this.heldEntries[e]);
                }
            }
        }

        return nodes;
    }

    // Each hole and agreement entry of an SCC with Hole reads the SCC's Cover (a hole's every run reads it: a read of the declaration part).
    private void ReadCover(DeclarationScc x)
    {
        var nodes = this.SccNodes(x);
        for (var i = 0; i < nodes.Count; i++)
        {
            var node = nodes[i];
            for (var c = x.Covers; c < x.Covers + x.CoverCount; c++)
            {
                var hub = this.declarationCovers[c];
                if (!node.Reads.Contains(hub))
                {
                    node.Reads.Add(hub);
                    if (node is AssociatedInference batch)
                    {
                        batch.MemberReads.Add(new(batch.Type.Declaration, hub, null, false));
                    }
                }
            }
        }
    }

    // The hub's one walk from its SCC over the SCCs it names (an eligibility hub's or a reference hub's), with a visit stamp: the hub reads
    // the holes and agreement entries of its SCC and of each SCC without a hub it passes, each added once (an SCC is entered once and its
    // nodes are distinct; a reference hub already reads itself through its Cover); an SCC with a hub is read through that hub and not
    // passed; an SCC without Hole names none.
    private void WalkFromHub(int start, HeldEntry hub)
    {
        var (scc, visit, work) = (this.inferenceValueScc, this.inferenceValueVisit, this.inferenceValueStack);
        while (visit.Count < this.declarationSccs.Count)
        {
            visit.Add(0);
        }

        var stamp = ++this.inferenceVisit;
        visit[start] = stamp;
        Enter(start);
        while (work.Count > 0)
        {
            var x = this.declarationSccs[work[^1]];
            work.RemoveAt(work.Count - 1);
            for (var i = x.Rows; i < x.Rows + x.RowCount; i++)
            {
                var (edges, count) = this.declarationRowRanges[this.declarationSccRows[i]];
                for (var k = edges; k < edges + count; k++)
                {
                    var t = scc[this.declarationRowEdges[k]];
                    if (visit[t] == stamp || this.declarationSccs[t] is not { Hole: true } named)
                    {
                        continue;
                    }

                    visit[t] = stamp;
                    if (named.Hub is { } other)
                    {
                        hub.Reads.Add(other); // each named SCC once, each its own hub
                        continue;
                    }

                    Enter(t);
                }
            }
        }

        void Enter(int t)
        {
            var nodes = this.SccNodes(this.declarationSccs[t]);
            for (var j = 0; j < nodes.Count; j++)
            {
                if (!ReferenceEquals(nodes[j], hub))
                {
                    hub.Reads.Add(nodes[j]);
                }
            }

            work.Add(t);
        }
    }

    // The row of `symbol` (a struct, enum or Contract the pass binds: the walk stops at an earlier pass's declarations, which name none of
    // this pass's), made at its first need and walked once (WalkRow, in DiscoverEligibility's loop); -1 for none.
    private int RowOf(BindingSymbol symbol)
    {
        if (this.declarationRows.TryGetValue(symbol, out var row))
        {
            return row;
        }

        if (symbol.Declaration is not (StructKoto or EnumKoto or ContractKoto) || !this.pass.Binds(symbol.Declaration.SyntaxOwner))
        {
            return -1;
        }

        row = this.declarationRowSymbols.Count;
        this.declarationRows.Add(symbol, row);
        this.declarationRowSymbols.Add(symbol);
        this.declarationRowRanges.Add((0, 0));
        return row;
    }

    // A row's parts (design §2.5's table; Appendix F.6-F.7; a missed part is one row of this walk, never a case): the declaration's
    // Constraint clauses, its nearest enclosing declaration with a row (whose clauses are its premises), its base clause, an is-form
    // associated declaration's formation Type, its Contract parents, and its members (WalkRowMember); each Head an edge to its row. A
    // part a batch reads is that part (Part); the others give Heads only (no run reads them as a source's, 8.5.5), so their walk's reads
    // are no batch's.
    private void WalkRow(int row)
    {
        var declaration = (DeclarationContainerKoto)this.declarationRowSymbols[row].Declaration;
        var scope = this.scopes[declaration];
        var start = this.declarationRowEdges.Count;
        var clauses = this.Part(declaration, scope);
        this.AddRowEdges(clauses.Heads, clauses.HeadCount);
        for (var up = scope.Parent; up is not null; up = up.Parent)
        {
            // The nearest enclosing declaration with a row (a group has none, SPEC 6.1.5): its clauses are premises in this scope chain.
            if (up.Owner.BoundSymbol is { } enclosing && this.RowOf(enclosing) is >= 0 and var outer)
            {
                this.declarationRowEdges.Add(outer);
                break;
            }
        }

        var heads = this.declarationHeads.Count;
        if (declaration is StructKoto { BaseClause: { } clause })
        {
            this.DiscoverWritten(declaration, clause, scope, false);
        }

        for (var i = 0; i < declaration.ConstraintNodes.Count; i++)
        {
            // An is-form associated declaration's formation Type (SPEC 8.5.4), no part a batch reads (DiscoverClause): Heads only.
            if (declaration.ConstraintNodes[i] is { FormationType: { } formation } associated)
            {
                this.DiscoverWritten(declaration, formation, this.NodeScope(associated, scope), false);
            }
        }

        this.AddRowEdges(heads, this.declarationHeads.Count - heads);
        for (var i = 0; this.declarationRowSymbols[row].Contract is { } contract && i < contract.Ancestors.Count; i++)
        {
            // A Contract's parents, closed, as its registration bound them (SPEC 8.4.3): a bound reference `C<E>` is C's row and the rows
            // of the definitions its Type arguments name (ContractParentList's written Types); one row per declaration.
            var ancestor = contract.Ancestors[i];
            if (IsBoundContractReference(ancestor))
            {
                this.AddTypeRows(ancestor.Type!);
            }
            else if (this.RowOf(ancestor) is >= 0 and var parent)
            {
                this.declarationRowEdges.Add(parent);
            }
        }

        for (var i = 0; i < declaration.Members.Count; i++)
        {
            this.WalkRowMember(declaration, declaration.Members[i], scope);
        }

        this.declarationRowRanges[row] = (start, this.declarationRowEdges.Count - start);
    }

    // A member's parts: a function's header (Part) and leading Constraint clauses; a Field's or Property's written Type (an un-annotated
    // stored Property's Initializer is no part: no request reads the Type it gives, PLAN G1849); an enum case's payload Types; an
    // associated Type's formation Type; a specification (with its formation Type); a conditional conformance's clause and conditions
    // (Part), and its block's items (a directive's selected items are its owner's items, SPEC 19.4).
    private void WalkRowMember(DeclarationContainerKoto declaration, Koto member, BindingScope scope)
    {
        var heads = this.declarationHeads.Count;
        switch (member)
        {
            case FunctionKoto function when this.scopes.TryGetValue(function, out var own):
                var header = this.Part(function, own);
                this.AddRowEdges(header.Heads, header.HeadCount);
                heads = this.declarationHeads.Count;
                for (var i = 0; i < function.TypeConstraints.Count; i++)
                {
                    if (function.TypeConstraints[i] is IsKoto clause)
                    {
                        this.DiscoverClause(function, clause, own);
                    }
                }

                break;
            case VariableKoto variable:
                this.DiscoverWritten(declaration, variable.TypeKoto, scope, false);
                break;
            case SyntaxFormKoto { Akind: KotoKind.EnumCase } when TryEnumPayload(member, out var payload):
                for (var i = 0; i < payload.Operands.Length; i++)
                {
                    this.DiscoverWritten(declaration, payload.Operands[i], scope, false);
                }

                break;
            case SyntaxFormKoto { Akind: KotoKind.AssociatedType, Operands.Length: 2 } associated:
                this.DiscoverWritten(declaration, associated.Operands[1], scope, false);
                break;
            case IsKoto clause:
                this.DiscoverClause(declaration, clause, scope);
                if (clause.FormationType is { } formation)
                {
                    this.DiscoverWritten(declaration, formation, this.NodeScope(clause, scope), false);
                }

                break;
            case SyntaxFormKoto { Akind: KotoKind.ConditionalConformance, Parent: DeclarationContainerKoto } conditional:
                if (conditional.Operands[1] is SyntaxFormKoto premises)
                {
                    var conditions = this.Part(premises, this.scopes[conditional]);
                    this.AddRowEdges(conditions.Heads, conditions.HeadCount);
                }

                for (var i = 0; TryConditionalBlock(conditional, out var block) && i < block.Items.Count; i++)
                {
                    this.WalkRowMember(declaration, block.Items[i], this.scopes[conditional]);
                }

                return;
        }

        this.AddRowEdges(heads, this.declarationHeads.Count - heads);
    }

    // The rows of the definitions a bound Type names at any depth, read as bound (no normalization, as AddNamedReads).
    private void AddTypeRows(BoundType type)
    {
        if (type.Symbol?.Named is { } named && this.RowOf(named) is >= 0 and var row)
        {
            this.declarationRowEdges.Add(row);
        }

        for (var i = 0; i < type.Components.Count; i++)
        {
            this.AddTypeRows(type.Components[i]);
        }
    }

    // An edge to the row of each Head in a range of declarationHeads (the rows of definitions the pass binds).
    private void AddRowEdges(int heads, int count)
    {
        for (var h = heads; h < heads + count; h++)
        {
            if (this.RowOf(this.declarationHeads[h]) is >= 0 and var row)
            {
                this.declarationRowEdges.Add(row);
            }
        }
    }

    // The sink's member parts (R-H): each function member's header, the conditional blocks' items included, in the container's order.
    private void TakeMember(AssociatedInference batch, Koto member)
    {
        switch (member)
        {
            case FunctionKoto function when this.scopes.TryGetValue(function, out var scope):
                this.TakePart(batch, function, this.Part(function, scope));
                break;
            case SyntaxFormKoto syntax when TryConditionalBlock(syntax, out var block):
                for (var i = 0; i < block.Items.Count; i++)
                {
                    this.TakeMember(batch, block.Items[i]);
                }

                break;
        }
    }

    // SPEC 8.2.3, 8.8.2, 8.3.2 (O-639 (e) AD-D): the premises the batch's runs read, as written. The Constraint clauses of the
    // definition's declaration and of each enclosing declaration (the scope chain every path's scope extends), read by every run: owned
    // by the declaration. Each path's conditional block, its conformance clause and conditions (an inherited path's its base's), read by
    // usability for that path: owned by the conditions, once per root path. Then the Constraint clauses of each Contract those name
    // (inferenceContracts), read by every run through the Contract premise's supply: owned by the declaration.
    private void TakePremises(AssociatedInference batch, DeclarationContainerKoto declaration)
    {
        this.inferenceContracts.Clear();
        for (var scope = this.scopes[declaration]; scope is not null; scope = scope.Parent)
        {
            if (scope.Owner is DeclarationContainerKoto owner)
            {
                this.TakePart(batch, declaration, this.Part(owner, scope));
            }
        }

        for (var p = 0; p < batch.Paths.Count; p++)
        {
            if (batch.Paths[p] is { Premises: { Parent: SyntaxFormKoto conditional } premises } path && ReferenceEquals(path, path.RootPath))
            {
                this.TakePart(batch, premises, this.Part(premises, this.scopes[conditional]));
            }
        }

        for (var c = 0; c < this.inferenceContracts.Count; c++)
        {
            var contract = (ContractKoto)this.inferenceContracts[c].Symbol.Declaration;
            this.TakePart(batch, declaration, this.Part(contract, this.scopes[contract]));
        }
    }

    // The sink (R-H; design-a1e §2.5 "One walk", C3 (a)): a part's names into the batch's four sets as the part's walk wrote them, its
    // reads keyed by `key` (the part itself, or the batch's declaration for the clauses every run reads). A read joins the batch's Reads
    // and Dependent only when it is not the batch itself (relative to the asker, never to the row's owner), its MemberReads always (a
    // binding's Reach reads the definition's own); a premise's Contract joins inferenceContracts (AddPremiseContract).
    private void TakePart(AssociatedInference batch, Koto key, DeclarationPart part)
    {
        for (var h = part.Heads; h < part.Heads + part.HeadCount; h++)
        {
            this.AddHead(batch, this.declarationHeads[h]);
        }

        for (var r = part.Reads; r < part.Reads + part.ReadCount; r++)
        {
            var read = this.declarationReads[r];
            batch.MemberReads.Add(read with { Member = key });
            if (!ReferenceEquals(read.Read, batch))
            {
                this.AddOnce(batch.Reads, read.Read);

                // Dependent shares Reads' items, so it keeps its scan; it holds value-dependent reads only.
                if (read.Dependent && !batch.Dependent.Contains((AssociatedInference)read.Read))
                {
                    batch.Dependent.Add((AssociatedInference)read.Read);
                }
            }
        }

        for (var c = part.Contracts; c < part.Contracts + part.ContractCount; c++)
        {
            this.AddPremiseContract(this.declarationContracts[c]);
        }
    }

    // A part (DiscoverPart), walked at its first need in the pass, in `scope` (its own: one part per scope), whoever asks: a batch's sink
    // or a row (WalkRow).
    private DeclarationPart Part(Koto part, BindingScope scope)
    {
        if (!this.declarationParts.TryGetValue(scope, out var found))
        {
            found = this.DiscoverPart(part, scope);
            this.declarationParts.Add(scope, found);
        }

        return found;
    }

    // A part of a declaration's row (Names by declaration), walked into one range of each arena, in `scope` (the part's own: a
    // function's, a declaration's, a conditional conformance's): a function member's header, its result and parameters (SPEC 8.5.5: the
    // declared results; the identification keys are a source's reads); a member conditional conformance's clause and conditions, as
    // BindConditionalDeclarations binds them (the clause in the container's scope, the conditions in the conformance's); a declaration's or
    // a Contract's Constraint clauses.
    private DeclarationPart DiscoverPart(Koto part, BindingScope scope)
    {
        var (heads, reads, contracts) = (this.declarationHeads.Count, this.declarationReads.Count, this.declarationContracts.Count);
        switch (part)
        {
            case FunctionKoto function:
                if (function.ReturnType is { } result)
                {
                    this.DiscoverWritten(function, result, scope, false);
                }

                for (var i = 0; i < function.Parameters.Count; i++)
                {
                    this.DiscoverWritten(function, function.Parameters[i].Type, scope, false);
                }

                break;
            case SyntaxFormKoto { Parent: SyntaxFormKoto conditional } premises:
                this.DiscoverClause(premises, (IsKoto)conditional.Operands[0], this.scopes[conditional.Parent!]);
                for (var i = 0; i < premises.Operands.Length; i++)
                {
                    if (premises.Operands[i] is IsKoto condition)
                    {
                        this.DiscoverClause(premises, condition, scope);
                    }
                }

                break;
            default:
                var clauses = ((DeclarationContainerKoto)part).ConstraintNodes;
                for (var i = 0; i < clauses.Count; i++)
                {
                    this.DiscoverClause(part, clauses[i], scope);
                }

                break;
        }

        var (headCount, readCount) = (this.declarationHeads.Count - heads, this.declarationReads.Count - reads);
        return new(heads, headCount, reads, readCount, contracts, this.declarationContracts.Count - contracts);
    }

    // A Constraint clause's Types as the binder looks them up (BindConstraint in `scope`): its subject and each atom of its requirement
    // under `and`, `or`, `not` and groups (BindRequirement's); a Semantics atom writes no Type, and a recovery clause binds none. A
    // Contract atom's Contract, with its ancestors, is the part's premise Contract when its declaration holds an identity clause
    // (BoundContract.HoldsIdentity; SPEC 8.3.2: a Contract premise supplies that clause, which the runs read).
    private void DiscoverClause(Koto owner, IsKoto clause, BindingScope scope)
    {
        if (IsRecovery(clause, out _))
        {
            return;
        }

        scope = this.NodeScope(clause, scope);
        if (this.DiscoverWritten(owner, clause.Left, scope, false) is not { Kind: BindingSymbolKind.SemanticsParameter })
        {
            this.DiscoverRequirement(owner, clause.Right, scope);
        }
    }

    private void DiscoverRequirement(Koto owner, Koto requirement, BindingScope scope)
    {
        switch (requirement)
        {
            case ParenthesizedKoto group:
                this.DiscoverRequirement(owner, group.Operand, scope);
                break;
            case UnaryKoto { Akind: KotoKind.Not } not:
                this.DiscoverRequirement(owner, not.Operand, scope);
                break;
            case BinaryKoto { Akind: KotoKind.And or KotoKind.Or } binary:
                this.DiscoverRequirement(owner, binary.Left, scope);
                this.DiscoverRequirement(owner, binary.Right, scope);
                break;
            default:
                if (this.DiscoverWritten(owner, requirement, scope, false)?.Declaration.BoundSymbol?.Contract is { HoldsIdentity: true } contract)
                {
                    this.declarationContracts.Add(contract);
                    for (var i = 0; i < contract.Ancestors.Count; i++)
                    {
                        if (contract.Ancestors[i].Declaration.BoundSymbol?.Contract is { HoldsIdentity: true } ancestor)
                        {
                            this.declarationContracts.Add(ancestor);
                        }
                    }
                }

                break;
        }
    }

    // A Contract an earlier pass declares (the frozen library) names none of this pass's definitions, so its clauses are not walked.
    private void AddPremiseContract(BoundContract contract)
    {
        if (this.pass.Binds(contract.Symbol.Declaration.SyntaxOwner) && !this.inferenceContracts.Contains(contract))
        {
            this.inferenceContracts.Add(contract);
        }
    }

    // A member's or a premise's Type syntax as written, walked with the binder's one lookup of each use (NamePath, published on the use as
    // the Type binder's first call of it publishes it): discovery runs before the members' headers are bound (the batches bind them,
    // IdentifyRequirement), and binding a header here would complete a pending one before `associatedInferenceReady` (BindFunctionHeader)
    // or, after it, read an inferred binding. Every named definition is a Head of the part `source`; a projection reads its receiver's
    // definition; one inside another projection's receiver (`subject`: `S.(EC).W.(FC).U`, `Option<S.(EC).W>.(FC).U`) makes the reader
    // value-dependent on it. The walk takes the Type forms' own Type parts (a length or an Origin argument is no Type) and looks up only the
    // uses the Type binder looks up, in its order (a path, then a projection's receiver); a path whose head an alias imported walks the
    // alias's target as its qualifier (the binder's environment, ImportedContainer). Each projection on an inferring definition is the
    // part's read (WrittenRead, Member `source`; the definition's own included: a binding's Reach reads it), with the associated Type it
    // names (ProjectedAssociated). Writes the part's arenas only (the sink, TakePart, fills the batches). Returns the definition a name,
    // generic or path use selects (a projection's receiver), or none.
    private BindingSymbol? DiscoverWritten(Koto source, Koto? syntax, BindingScope scope, bool subject)
    {
        var use = syntax is null ? null : UseNode(syntax);
        if (use is MemberAccessKoto { Right: not ParenthesizedTypeKoto } or GenericsKoto || (use is not null && TypeSpelling(use) is not null))
        {
            var path = this.NamePath(use!, scope);
            if (use is MemberAccessKoto member && path.End == PathEnd.Projection)
            {
                var receiver = member.Left is MemberAccessKoto { Right: ParenthesizedTypeKoto } qualified ? qualified.Left : member.Left;
                var receiverType = this.DiscoverWritten(source, receiver, scope, true);
                if (this.InferringDefinition(receiverType) is { } read)
                {
                    this.declarationReads.Add(new(source, read, this.ProjectedAssociated(receiverType!, member, scope), subject));
                }

                // SPEC 8.9.2, 8.3.3 Finality (O-639 (e) A1c): the gate grounding this projection reads the receiver Type's agreement
                // entries on the projected associated Type (every entry of the Type when the name finds none); never value-dependent (an
                // entry's Reads are its own).
                if (receiverType is not null && this.heldEntriesOf.TryGetValue(receiverType, out var range))
                {
                    var associated = this.ProjectedAssociated(receiverType, member, scope);
                    for (var e = range.Start; e < range.Start + range.Count; e++)
                    {
                        if (this.heldEntries[e].Fact.Answers(associated))
                        {
                            this.declarationReads.Add(new(source, this.heldEntries[e], associated, false));
                        }
                    }
                }

                // The qualifier's Contract use writes Types of its own (`S.(K<E.(EC).V>).Out`, SPEC 8.6.1): its arguments select the
                // conformance the projection reads, so they are the source's reads.
                if (member.Left is MemberAccessKoto { Right: ParenthesizedTypeKoto contract } && WrittenReference(contract) is { } written &&
                    ContractApplication(UnwrapTransparentType(written)!) is { } arguments)
                {
                    for (var i = 0; i < arguments.TypeArguments.Count; i++)
                    {
                        this.DiscoverWritten(source, arguments.TypeArguments[i], scope, subject);
                    }
                }

                return null;
            }

            // The definition the use names (SPEC 6.1.5, 9.1): a written `Self` selects the declaration's Self symbol, which names it (Named).
            var named = path.Symbol?.Named;
            if (named is { Declaration: StructKoto or EnumKoto or ContractKoto })
            {
                this.declarationHeads.Add(named);
            }

            for (var i = 0; use is GenericsKoto generic && i < generic.TypeArguments.Count; i++)
            {
                this.DiscoverWritten(source, generic.TypeArguments[i], scope, subject);
            }

            // A nested Type's qualifiers write Types of their own (`Outer<E.(EC).W>.Inner`, `Outer<E.(EC).W>.Inner<U>`), each bound by
            // BindContainerReference from its ContainerPath's left: their generic arguments are the path's reads. The last one is the path's
            // head (the use itself when it has none).
            var head = use!;
            for (var qualifier = ContainerPath(use!) is MemberAccessKoto nested ? UseNode(nested.Left) : null; qualifier is not null;
                qualifier = ContainerPath(qualifier) is MemberAccessKoto outer ? UseNode(outer.Left) : null)
            {
                head = qualifier;
                for (var i = 0; qualifier is GenericsKoto written && i < written.TypeArguments.Count; i++)
                {
                    this.DiscoverWritten(source, written.TypeArguments[i], scope, subject);
                }
            }

            // SPEC 18.2.2 (the parts table's alias row; O-639 (e) A1b): an alias fixes its target's declaration and argument bindings, so a
            // head an alias opened or named (its import, published on the head's name where the target binds arguments) has the target,
            // as written and resolved from the alias's Compilation root, as its qualifier. Its definitions and Type arguments are the path's,
            // as a written qualifier's are. A target names no alias (18.2.1), so this walk reaches no further alias.
            if (this.ImportedContainer(head).Declaration is { } alias)
            {
                this.DiscoverWritten(source, alias.TargetSyntax, this.ModuleScope(alias), subject);
            }

            return named;
        }

        switch (use)
        {
            case TupleTypeKoto tuple:
                for (var i = 0; i < tuple.ElementNodes.Count; i++)
                {
                    this.DiscoverWritten(source, tuple.ElementNodes[i], scope, subject);
                }

                break;
            case FunctionTypeKoto function:
                this.DiscoverWritten(source, function.Parameters, scope, subject);
                this.DiscoverWritten(source, function.ReturnType, scope, subject);
                break;
            case OptionalTypeKoto optional:
                this.DiscoverWritten(source, optional.Type, scope, subject);
                break;
            case FixedArrayTypeKoto array:
                this.DiscoverWritten(source, array.ElementType, scope, subject);
                break;
            case OriginApplicationKoto application:
                this.DiscoverWritten(source, application.Type, scope, subject);
                break;
            case TypeSemanticsKoto { Type: { } layer }:
                this.DiscoverWritten(source, layer, scope, subject);
                break;
        }

        return null;
    }

    // The associated Type a written projection on the Type `type` (an inferring definition, or a Type with agreement entries) names (SPEC
    // 8.5.2), by the binder's one use search (SearchAssociatedUse, recording nothing, its site the projection as in the binder's own search
    // of it) over the Type's conformances; a `.(C)` qualifier is not looked up (discovery's one lookup of a use is NamePath's), so a name two
    // of its Contracts declare is ambiguous here. None when the name is ambiguous or names none: the read then reads every binding (or
    // entry) of the Type (Reach over-approximates; it never misses).
    private BindingSymbol? ProjectedAssociated(BindingSymbol type, MemberAccessKoto projection, BindingScope scope)
        => TypeSpelling(projection.Right) is { } name &&
            this.SearchAssociatedUse(this.SelfType(type), scope, name, null, projection) is { Alternative: null, Found: { } found } ? found : null;

    // A batch's Heads are the structs and enums of the (row, part) set it reads (the value-dependent rule's input: AddHeadReads).
    private void AddHead(AssociatedInference batch, BindingSymbol symbol)
    {
        if (symbol is { Declaration: StructKoto or EnumKoto } && !batch.Heads.Contains(symbol))
        {
            batch.Heads.Add(symbol);
        }
    }

    // The inferring definition a Type name selects, or none.
    private AssociatedInference? InferringDefinition(BindingSymbol? symbol)
        => symbol is { Declaration: StructKoto or EnumKoto } && this.associatedInference.TryGetValue(symbol, out var batch) && batch.Paths.Count > 0 ? batch : null;

    // Adds to `batch`'s Reads the inferring definitions among `source`'s Heads and Reads; whether any was new.
    private bool AddHeadReads(AssociatedInference batch, AssociatedInference source)
    {
        var added = false;
        for (var i = 0; i < source.Heads.Count; i++)
        {
            if (this.associatedInference.TryGetValue(source.Heads[i], out var head) && !ReferenceEquals(head, batch) &&
                !batch.Reads.Contains(head))
            {
                batch.Reads.Add(head);
                added = true;
            }
        }

        for (var i = 0; i < source.Reads.Count; i++)
        {
            if (!ReferenceEquals(source.Reads[i], batch) && !batch.Reads.Contains(source.Reads[i]))
            {
                batch.Reads.Add(source.Reads[i]);
                added = true;
            }
        }

        if (!ReferenceEquals(source, batch) && !batch.Reads.Contains(source))
        {
            batch.Reads.Add(source);
            added = true;
        }

        return added;
    }

    // Tarjan's algorithm over the nodes under Reads, iterative on this owner's work list (a node's Cursor is its next read); a component
    // is emitted after every component it reads.
    private void ConnectInference(InferenceNode root, ref int counter)
    {
        var stack = this.inferenceWork;
        stack.Clear();
        var tarjan = this.inferenceTarjan;
        Enter(root, ref counter);
        while (stack.Count > 0)
        {
            var node = stack[^1];
            if (node.Cursor < node.Reads.Count)
            {
                var read = node.Reads[node.Cursor++];
                if (read.Index < 0)
                {
                    Enter(read, ref counter);
                }
                else if (read.OnStack)
                {
                    node.Low = Math.Min(node.Low, read.Index);
                }

                continue;
            }

            stack.RemoveAt(stack.Count - 1);
            if (stack.Count > 0)
            {
                stack[^1].Low = Math.Min(stack[^1].Low, node.Low);
            }

            if (node.Low == node.Index)
            {
                var component = this.inferenceComponents.Count == 0 ? 0 : this.inferenceComponents[^1].Component + 1;
                InferenceNode member;
                do
                {
                    member = tarjan.Pop();
                    member.OnStack = false;
                    member.Component = component;
                    this.inferenceComponents.Add(member);
                }
                while (!ReferenceEquals(member, node));
            }
        }

        void Enter(InferenceNode entered, ref int next)
        {
            entered.Index = entered.Low = next++;
            entered.Cursor = 0;
            entered.OnStack = true;
            tarjan.Push(entered);
            stack.Add(entered);
        }
    }

    // Per binding of a component, before its request (the owner's O-484 (1 a); C4 ruling 11; BindBeforeRequest has bound the requirement
    // headers): its sources, the function requirements of the definition's paths whose required Type names the binding (SPEC 8.5.5
    // Extraction: a source is a requirement's identified implementation; NamesBinding), and its direct reads, the component's bindings
    // its sources' candidates' written Types name (the candidates identification looks up, RequirementCandidates) and the premises its runs
    // read name (O-639 (e) AD-D: the declaration's, and the conditions of its own path and of each source path, which usability reads; each
    // read's binding by NamesBinding; a value-dependent read reads every binding of the definitions its subject's definition can name, as
    // Reads does); then
    // the bindings' components (Tarjan, iterative), each after those it reads. Reach(v) is v's binding component and every one it reads
    // (ValueReaches). A requirement whose header is not bound names every binding.
    private void DiscoverValues(int component)
    {
        var entries = this.inferenceBindings;
        this.inferenceValueSources.Clear();
        this.inferenceEdges.Clear();
        this.inferenceValueSourceRanges.Clear();
        this.inferenceValueEdgeRanges.Clear();
        this.inferenceReachArena.Clear();
        this.inferenceReachOf.Clear();
        while (this.inferenceValueVisit.Count < this.InferenceEntryCount)
        {
            this.inferenceValueVisit.Add(0);
        }

        for (var e = 0; e < this.InferenceEntryCount; e++)
        {
            this.inferenceReadVisit = ++this.inferenceVisit;
            var (sources, edges) = (this.inferenceValueSources.Count, this.inferenceEdges.Count);
            if (e >= entries.Count)
            {
                this.AddReadEdges(this.inferenceHeld[e - entries.Count], component);
            }
            else if (this.inferenceBindingIndex[entries[e].Binding] == e)
            {
                this.DiscoverSources(entries[e], component);
            }

            this.inferenceValueSourceRanges.Add((sources, this.inferenceValueSources.Count - sources));
            this.inferenceValueEdgeRanges.Add((edges, this.inferenceEdges.Count - edges));
        }

        this.ConnectValues();
    }

    private void DiscoverSources(InferenceEntry entry, int component)
    {
        var batch = entry.Batch;
        this.AddPartReads(batch, batch.Type.Declaration, component);
        this.AddPartReads(batch, entry.Path.Premises, component);
        for (var p = 0; p < batch.Paths.Count; p++)
        {
            var path = batch.Paths[p];
            if (path.InheritedFrom is not null)
            {
                continue;
            }

            var source = false;
            foreach (var identity in path.Contract.Contract!.RequirementStorage)
            {
                if (!path.Contract.Contract!.Declares(identity) || identity.Symbol.Declaration is not FunctionKoto requirement)
                {
                    continue;
                }

                this.inferenceEqualities.Clear();
                if (requirement.BoundSymbol?.Type is not { } required || this.NamesIdentity(path.RootPath, required, entry.Identity.Symbol))
                {
                    this.inferenceValueSources.Add((path, identity));
                    this.AddCandidateReads(batch, path, identity, component);
                    source = true;
                }
            }

            if (source)
            {
                this.AddPartReads(batch, path.Premises, component);
            }
        }
    }

    // Whether `type` names the associated Type `associated` (SPEC 8.5.5 Extraction: a position of the binding in a source's required Type),
    // by identity, directly or through the definition's published equalities (C4 ruling 13 (1)): a projection on another associated Type of
    // the root path names what that Type's binding is specified as, its Candidates (PrepareAssociatedBindings, the one published equality:
    // Iterator's `associate LendingIterator.LentItem(step) is Item` gives LendingIterator's `next` as Item's source). Each equality is read
    // once (inferenceEqualities, cleared by the caller), so a cycle of specifications ends.
    private bool NamesIdentity(BoundConformancePath root, BoundType type, BindingSymbol associated)
    {
        if (type.Kind == BoundTypeKind.AssociatedProjection && type.Symbol is { } symbol && this.NamesBinding(root, symbol, associated))
        {
            return true;
        }

        for (var i = 0; i < type.Components.Count; i++)
        {
            if (this.NamesIdentity(root, type.Components[i], associated))
            {
                return true;
            }
        }

        return false;
    }

    // Whether the associated Type `projected` names the binding of `associated` on `root` (the one member for "the binding a written
    // projection names", C4 ruling 17 B1): itself, or what root's binding of `projected` is specified as (its Candidates, the one published
    // equality: a contract's `associate B is A` or a definition's `associate K.B is Self.(K).A` gives B as A), read by NamesIdentity.
    private bool NamesBinding(BoundConformancePath root, BindingSymbol projected, BindingSymbol associated)
    {
        if (ReferenceEquals(projected, associated))
        {
            return true;
        }

        for (var i = 0; root.AssociatedBindings is { } bindings && i < bindings.Count; i++)
        {
            var binding = bindings[i].Binding;
            if (!ReferenceEquals(bindings[i].Associated.Symbol, projected) || this.inferenceEqualities.Contains(binding))
            {
                continue;
            }

            this.inferenceEqualities.Add(binding);
            for (var c = 0; c < binding.Candidates.Count; c++)
            {
                if (this.NamesIdentity(root, binding.Candidates[c], associated))
                {
                    return true;
                }
            }
        }

        return false;
    }

    // The reads of a source's candidates: the members of `batch` identification looks up for the requirement (RequirementCandidates).
    private void AddCandidateReads(AssociatedInference batch, BoundConformancePath path, BoundRequirement requirement, int component)
    {
        var self = this.ConformanceSelf(path);
        for (var candidate = this.RequirementCandidates(path, requirement, self).Member; candidate is not null; candidate = candidate.Next)
        {
            this.AddPartReads(batch, candidate.Declaration, component);
        }
    }

    // The reads `batch`'s written Types make in the owning part `part` (MemberReads: a member, the declaration, a block's conditions).
    private void AddPartReads(AssociatedInference batch, Koto? part, int component)
    {
        for (var r = 0; r < batch.MemberReads.Count; r++)
        {
            if (ReferenceEquals(batch.MemberReads[r].Member, part))
            {
                this.AddValueReads(batch.MemberReads[r], component);
            }
        }
    }

    private void AddValueReads(WrittenRead read, int component)
    {
        if (read.Read is HeldEntry held)
        {
            this.AddHeldEdge(held); // never value-dependent
            return;
        }

        var batch = (AssociatedInference)read.Read;
        if (!read.Dependent)
        {
            this.AddValueEdges(batch, read.Associated, component);
            return;
        }

        this.AddValueEdges(batch, null, component);
        for (var i = 0; i < batch.Heads.Count; i++)
        {
            if (this.associatedInference.TryGetValue(batch.Heads[i], out var head))
            {
                this.AddValueEdges(head, null, component);
            }
        }

        this.AddReadEdges(batch, component);
    }

    // A node's direct reads in the request (O-639 (e) A1c; a value-dependent read's batch and a held entry alike): every binding of each
    // batch it reads (Reach over-approximates), each entry of the request it reads.
    private void AddReadEdges(InferenceNode node, int component)
    {
        foreach (var read in node.Reads)
        {
            if (read is AssociatedInference batch)
            {
                this.AddValueEdges(batch, null, component);
            }
            else
            {
                this.AddHeldEdge((HeldEntry)read);
            }
        }
    }

    private void AddHeldEdge(HeldEntry entry)
    {
        if (entry.RequestIndex >= 0)
        {
            this.AddEdge(entry.RequestIndex);
        }
    }

    // An edge to the hold-space entry `x`, once per reading entry (inferenceReadVisit on inferenceValueVisit).
    private void AddEdge(int x)
    {
        this.inferenceReadChecks++;
        if (this.inferenceValueVisit[x] != this.inferenceReadVisit)
        {
            this.inferenceValueVisit[x] = this.inferenceReadVisit;
            this.inferenceEdges.Add(x);
        }
    }

    // The bindings of `batch` the associated Type `associated` names (NamesBinding; every one for none) in the component under request,
    // as canonical entries, once each.
    private void AddValueEdges(AssociatedInference batch, BindingSymbol? associated, int component)
    {
        for (var x = batch.FirstEntry; batch.Component == component && x < batch.EntryEnd; x++)
        {
            var entry = this.inferenceBindings[x];
            var canonical = this.inferenceBindingIndex[entry.Binding];
            this.inferenceEqualities.Clear();
            if (associated is null || this.NamesBinding(entry.Path, associated, entry.Identity.Symbol))
            {
                this.AddEdge(canonical);
            }
        }
    }

    // Tarjan's algorithm over the canonical entries under their direct reads; the binding components are numbered in emission order
    // (each after every one it reads), each with its Reach slot.
    private void ConnectValues()
    {
        this.ResetGraph(this.InferenceEntryCount);
        var (counter, sccs) = (0, 0);
        for (var root = 0; root < this.InferenceEntryCount; root++)
        {
            if (this.inferenceValueIndex[root] < 0 && this.Canonical(root))
            {
                this.ConnectGraph(root, this.inferenceValueEdgeRanges, this.inferenceEdges, ref counter, ref sccs);
            }
        }

        this.inferenceCanonicalCount = counter;
        for (var i = 0; i < sccs; i++)
        {
            this.inferenceReachOf.Add((-1, 0));
        }
    }

    // The graph walk's state for `count` nodes, none reached (ConnectGraph).
    private void ResetGraph(int count)
    {
        var (index, low, scc) = (this.inferenceValueIndex, this.inferenceValueLow, this.inferenceValueScc);
        index.Clear();
        low.Clear();
        scc.Clear();
        for (var e = 0; e < count; e++)
        {
            index.Add(-1);
            low.Add(-1);
            scc.Add(-1);
        }
    }

    // Tarjan's algorithm from `root` over a graph in arenas (node n's edges: `edges` in `ranges[n]`), iterative on the work list, on the
    // scratch lists ResetGraph sets (index, low, and each node's SCC, -1 until reached); each SCC is numbered in emission order (each
    // after every one it reads), `sccs` counting them. The one Tarjan of the bindings (ConnectValues) and of the declaration rows
    // (DiscoverEligibility; O-639 (e) A1e, design §2.5 item 2); ConnectInference is the nodes'.
    private void ConnectGraph(int root, List<(int Start, int Count)> ranges, List<int> edges, ref int counter, ref int sccs)
    {
        var (index, low, scc) = (this.inferenceValueIndex, this.inferenceValueLow, this.inferenceValueScc);
        var (work, stack) = (this.inferenceValueWork, this.inferenceValueStack);
        Enter(root, ref counter);
        while (work.Count > 0)
        {
            var (e, cursor) = work[^1];
            var range = ranges[e];
            if (cursor < range.Count)
            {
                work[^1] = (e, cursor + 1);
                var x = edges[range.Start + cursor];
                if (index[x] < 0)
                {
                    Enter(x, ref counter);
                }
                else if (scc[x] == -2)
                {
                    low[e] = Math.Min(low[e], index[x]);
                }

                continue;
            }

            work.RemoveAt(work.Count - 1);
            if (work.Count > 0)
            {
                low[work[^1].Entry] = Math.Min(low[work[^1].Entry], low[e]);
            }

            if (low[e] == index[e])
            {
                var id = sccs++;
                int member;
                do
                {
                    member = stack[^1];
                    stack.RemoveAt(stack.Count - 1);
                    scc[member] = id;
                }
                while (member != e);
            }
        }

        void Enter(int entry, ref int next)
        {
            index[entry] = low[entry] = next++;
            scc[entry] = -2; // on Tarjan's stack
            stack.Add(entry);
            work.Add((entry, 0));
        }
    }

    // Whether the binding `to` (a canonical entry) is in `from`'s Reach: the same binding component, or one it reads (an earlier one, by
    // Tarjan's emission order), from the reading component's Reach made at its first need.
    private bool ValueReaches(int from, int to)
    {
        var (a, b) = (this.inferenceValueScc[from], this.inferenceValueScc[to]);
        if (a == b)
        {
            return true;
        }

        var (start, count) = b > a ? (0, 0) : this.ReachOf(a);
        return count > 0 && this.inferenceReachArena.BinarySearch(start, count, to, null) >= 0;
    }

    // Whether `index`'s Reach is every binding of the component (one binding component, as a ring's, or one reading all the others):
    // a hold's meet with it is the hold (HoldMeet).
    private bool ReachCoversComponent(int index)
        => this.inferenceReachOf.Count == 1 || this.ReachOf(this.inferenceValueScc[index]).Count == this.inferenceCanonicalCount;

    // Whether `index`'s Reach holds another entry of the component, a binding or a held entry (design §3.4: its value reads the component;
    // DecideAtLimit). The arena holds canonical entries only.
    private bool ReachesAnotherEntry(int index)
    {
        if (this.inferenceReachOf.Count == 1)
        {
            return this.inferenceCanonicalCount > 1;
        }

        var (start, count) = this.ReachOf(this.inferenceValueScc[index]);
        for (var i = start; i < start + count; i++)
        {
            if (this.inferenceReachArena[i] != index)
            {
                return true;
            }
        }

        return false;
    }

    // The binding component `a`'s Reach as sorted entries in the arena, made at its first need.
    private (int Start, int Count) ReachOf(int a)
    {
        var (start, count) = this.inferenceReachOf[a];
        if (start >= 0)
        {
            return (start, count);
        }

        var (arena, work, visit) = (this.inferenceReachArena, this.inferenceValueStack, this.inferenceValueVisit);
        while (visit.Count < this.InferenceEntryCount)
        {
            visit.Add(0);
        }

        var stamp = ++this.inferenceVisit;
        start = arena.Count;
        for (var e = 0; e < this.InferenceEntryCount; e++)
        {
            if (this.inferenceValueScc[e] == a)
            {
                visit[e] = stamp;
                work.Add(e);
            }
        }

        while (work.Count > 0)
        {
            var e = work[^1];
            work.RemoveAt(work.Count - 1);
            arena.Add(e);
            var range = this.inferenceValueEdgeRanges[e];
            for (var i = 0; i < range.Count; i++)
            {
                var x = this.inferenceEdges[range.Start + i];
                if (visit[x] != stamp)
                {
                    visit[x] = stamp;
                    work.Add(x);
                }
            }
        }

        count = arena.Count - start;
        arena.Sort(start, count, null);
        this.inferenceReachOf[a] = (start, count);
        return (start, count);
    }

    // Whether `owner`'s sources include the requirement `requirement` on `path` (the own run's filter, the definition run's validator).
    private bool SourceOf(int owner, BoundConformancePath path, BindingSymbol requirement)
    {
        var (sources, count) = this.inferenceValueSourceRanges[owner];
        for (var i = sources; i < sources + count; i++)
        {
            if (ReferenceEquals(this.inferenceValueSources[i].Path, path) && ReferenceEquals(this.inferenceValueSources[i].Requirement.Symbol, requirement))
            {
                return true;
            }
        }

        return false;
    }

    // The validator (design §3.2; C4 ruling 17 B1; O-639 (e) A1c), the one site of every read inside an open evaluation (inferenceOpen):
    // a read lies within its reader's Reach as discovery found it. In the request's hold space (`index`, the read's entry), the reader's
    // entry reads its Reach, or what its own additions hold (C4 ruling 14: itself, or in the run of its definition's bindings, Frozen
    // being the run itself, a binding of its definition; such a read answers pending whatever the outer hold, so the state's key keeps it
    // out); a definition's run (publication) reads under the definition's hold. Elsewhere the read is a node the reader's Reads reach (an
    // earlier component, published). Outside every evaluation nothing is checked (a certain read: published, or held, W7). A read outside
    // is a broken contract of the key or of the components' order: InternalInvariant_Kd, never a count. O-639 (e) A1e: inside an
    // inherited verification with no eligibility entry in the open request (certainEligibility), a read of the open component (a binding
    // or a held entry) is a missed entry (the name closure failed): loud in every evaluation, the reader's own included.
    private void ValidateInferenceRead(InferenceNode read, int index)
    {
        if (this.inferenceOpen.Node is not { } reader)
        {
            return;
        }

        if (this.certainEligibility > 0 && this.inferenceRequest >= 0 && read.Component == this.inferenceRequest)
        {
            throw new InvalidOperationException($"An inherited path verified without an eligibility entry reads `{read.Type.Name}` in its request (InternalInvariant; O-639 (e) A1e).");
        }

        var owner = this.inferenceOpen.Owner;
        var within = index >= 0 && this.inferenceRequest >= 0
            ? owner < 0 || index == owner || this.ValueReaches(owner, index) ||
                (this.collectingAssociated is { } run && ReferenceEquals(run.Frozen, run) && ReferenceEquals(read, reader) && index < this.inferenceBindings.Count)
            : ReferenceEquals(read, reader) || this.Reaches(reader, read);
        if (!within)
        {
            throw new InvalidOperationException($"A read of `{read.Type.Name}` by `{reader.Type.Name}` lies outside its reader's Reach (InternalInvariant; R7-C4).");
        }
    }

    // Whether `to` is in `from`'s Reach: Reads closed transitively, walked on the work list with a visit stamp (no allocation).
    private bool Reaches(InferenceNode from, InferenceNode to)
    {
        var visit = ++this.inferenceVisit;
        var work = this.inferenceWork;
        work.Clear();
        work.Add(from);
        from.Visit = visit;
        while (work.Count > 0)
        {
            var node = work[^1];
            work.RemoveAt(work.Count - 1);
            for (var i = 0; i < node.Reads.Count; i++)
            {
                var read = node.Reads[i];
                if (ReferenceEquals(read, to))
                {
                    return true;
                }

                if (read.Visit != visit)
                {
                    read.Visit = visit;
                    work.Add(read);
                }
            }
        }

        return false;
    }

    // A part of a declaration's row (DiscoverPart): its ranges of the Heads, reads and premise-Contract arenas.
    internal readonly record struct DeclarationPart(int Heads, int HeadCount, int Reads, int ReadCount, int Contracts, int ContractCount);

    // An SCC of the eligibility closure's rows (DiscoverEligibility): its rows (a range of declarationSccRows), whether it or an SCC it
    // names holds a hole or an agreement entry (Hole), its hub (its first entry: an eligibility entry, else a reference entry) and its
    // Cover (a range of declarationCovers).
    internal readonly record struct DeclarationScc(int Rows, int RowCount, bool Hole, HeldEntry? Hub, int Covers, int CoverCount);
}
