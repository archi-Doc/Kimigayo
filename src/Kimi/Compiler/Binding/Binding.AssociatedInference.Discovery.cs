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
//   supplies them). All are read from their syntax through each use's one lookup (NamePath), never a bound header, by declaration rows
//   (O-639 (e) R-H: each part walked once per pass, whoever asks); the pass's identities' paths with their bindings and heads as bound
//   (Constraint clauses, bound before discovery; O-639 (e) A1c).
// - Outputs: per batch its Heads (the definitions its written Types and premises name, at any depth), Reads (the inferring definitions
//   it can read: a projection's subject definition; for a value-dependent projection, one whose subject is itself a projection, every
//   inferring definition among the Heads of the definition that subject reads and of what that definition reads, closed: SPEC 8.5.5
//   Extraction reads the subject's value first; the agreement entries on a projected Type it names) and its projection reads by owning
//   part (MemberReads: a member; the declaration for its and its enclosing declarations' clauses and the Contracts' clauses, which every
//   run reads; a block's conditions, which usability reads for that path); the agreement entries (HeldEntry; DECISIONS R7-M<c>) with
//   their Reads; the components of the nodes, inferring definitions and entries, under Reads in Tarjan's emission order (each after every
//   component it reads), and each node's component (InferenceNode.Component).
// - Invariants: a function of the declarations, whichever order Tarjan visits; no inferred binding, normalization, identification or
//   proof is read; Reads only grows to its fixpoint; a premise read that no run takes only merges components and enlarges Reach (more
//   state keys, the same answers). A generic definition's parameter names no definition: its argument's definitions are
//   among the subject's Heads (D2-B1). A batch's Heads and reads are those of the (row, part) set it reads (its members, its scope
//   chain's and the named Contracts' clauses, its root paths' conditions), whoever walked the part first. The walks keep their work on
//   the batches' lists and this owner's stack (no host recursion per definition: a chain of 10,000 definitions is 10,000 steps).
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

    // Discovery's work stack (Tarjan's stack, then the Reach walk's), kept with its capacity across passes.
    private readonly List<InferenceNode> inferenceWork = new();

    private readonly Stack<InferenceNode> inferenceTarjan = new();

    // The Contracts one batch's premise walk reaches (DiscoverPremises), each once, in the order reached: its work list (a batch reaches
    // few), cleared per batch, capacity kept.
    private readonly List<BoundContract> inferenceContracts = new();

    // Names by declaration (O-639 (e) R-H; DECISIONS R7-C4's discovery line): a declaration's row is its parts, each walked once per pass
    // whoever asks (DiscoverPart): a function member's header and a conditional block's conformance clause and conditions (read by their
    // definition's batch alone) and a declaration's or a Contract's Constraint clauses (read by every batch it encloses or whose premises
    // name it: kept by the scope they are walked in, the declaration's own, ClausePart). A part holds, in walk order, the definitions it
    // names (Heads: structs, enums and Contracts), its projection reads on inferring definitions and agreement entries (WrittenRead,
    // Member the part) and the Contracts its Contract atoms name with their ancestors (a premise's supply), as ranges of the three
    // arenas. Made in discovery, before the first request; cleared each pass, capacities kept.
    private readonly Dictionary<BindingScope, DeclarationPart> declarationClauses = new(ReferenceEqualityComparer.Instance);

    private readonly List<BindingSymbol> declarationHeads = new();

    private readonly List<WrittenRead> declarationReads = new();

    private readonly List<BoundContract> declarationContracts = new();

    // Per binding of the component under request, by its entry (DiscoverValues; C4 ruling 11): its sources and its direct reads (canonical
    // entries) in two arenas, the strongly connected components of the bindings under those reads (Tarjan's state per entry), and each such
    // component's Reach as sorted entries in an arena, made at its first need. Request-local, capacity kept.
    private readonly List<(BoundConformancePath Path, BoundRequirement Requirement)> inferenceValueSources = new();

    private readonly List<int> inferenceEdges = new();

    private readonly List<(int Sources, int SourceCount, int Edges, int EdgeCount)> inferenceValueFacts = new();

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

    private readonly Dictionary<(HeldKind Kind, BoundConformancePath Path, BoundConformancePath? Other, BoundRequirement Key), HeldEntry> heldEntryIndex = new();

    private readonly Dictionary<BindingSymbol, (int Start, int Count)> heldEntriesOf = new(ReferenceEqualityComparer.Instance);

    private int heldEntryCount;

    private int inferenceVisit;

    // The component's canonical entries (ConnectValues), so a Reach of that many covers it.
    private int inferenceCanonicalCount;

    private static void AddOnce<T>(List<T> list, T item)
        where T : InferenceNode
    {
        if (!list.Contains(item))
        {
            list.Add(item);
        }
    }

    private void DiscoverInferenceComponents()
    {
        this.inferenceComponents.Clear();
        this.declarationClauses.Clear();
        this.declarationHeads.Clear();
        this.declarationReads.Clear();
        this.declarationContracts.Clear();
        this.DiscoverAgreements(); // before the batches' walks, which read the entries
        for (var batches = this.associatedInference.Values.In(this.pass); batches.MoveNext();)
        {
            if (batches.Current is { } batch && batch.Paths.Count > 0)
            {
                batch.Heads.Clear();
                batch.Reads.Clear();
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

        for (var e = 0; e < this.heldEntryCount; e++)
        {
            this.DiscoverEntryReads(e);
        }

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
                                this.AddHeldEntry(HeldKind.Agreement, paths[i], paths[j], key);
                            }
                        }
                    }
                }
            }

            if (this.heldEntryCount > start)
            {
                this.heldEntriesOf[this.heldEntries[start].Type] = (start, this.heldEntryCount - start);
            }
        }
    }

    private void AddHeldEntry(HeldKind kind, BoundConformancePath path, BoundConformancePath? other, BoundRequirement key)
    {
        if (this.heldEntryCount == this.heldEntries.Count)
        {
            this.heldEntries.Add(new());
        }

        var entry = this.heldEntries[this.heldEntryCount++];
        (entry.Kind, entry.Path, entry.Other, entry.Key) = (kind, path, other, key);
        (entry.Index, entry.Component, entry.RequestIndex, entry.Published, entry.Answer) = (-1, -1, -1, false, ConstraintProof.Unknown);
        entry.LimitUse = null;
        entry.Reads.Clear();
        this.heldEntryIndex[(kind, path, other, key)] = entry;
        if (other is not null)
        {
            this.heldEntryIndex[(kind, other, path, key)] = entry; // a pair is one entry in either order
        }
    }

    // The pass's entry of `kind` on (`path`, `other`, `key`), or none (the gate's lookup, HeldAgreement).
    private HeldEntry? HeldEntryOf(HeldKind kind, BoundConformancePath path, BoundConformancePath? other, BoundRequirement key)
        => this.heldEntryIndex.TryGetValue((kind, path, other, key), out var entry) ? entry : null;

    // An agreement entry's Reads (A1c §3.4, batch-align §3): what the Types its judge compares and its joint head holds name: every key's
    // binding of both paths as a head Type (WrittenBinding; an inferred binding reads its definition) and both heads' premises. One walk
    // per pair: a later key's entry of the same pair (adjacent) copies the first's Reads. The walk substitutes, never normalizes, and reads
    // no inferred binding.
    private void DiscoverEntryReads(int e)
    {
        var entry = this.heldEntries[e];
        if (e > 0 && this.heldEntries[e - 1] is var previous && ReferenceEquals(previous.Path, entry.Path) && ReferenceEquals(previous.Other, entry.Other))
        {
            entry.Reads.AddRange(previous.Reads);
            return;
        }

        for (var side = 0; side < 2; side++)
        {
            var path = side == 0 ? entry.Path : entry.Other!;
            foreach (var key in path.Contract.Contract!.AssociatedStorage)
            {
                if (this.WrittenBinding(path, key) is { } written)
                {
                    this.AddNamedReads(entry, written);
                }
                else if (this.InferenceHole(path, key) && this.InferringDefinition(path.Type) is { } hole)
                {
                    AddOnce(entry.Reads, hole);
                }
            }

            foreach (var fact in this.HeadScope(path.Scope).Constraints!.DirectFacts)
            {
                this.AddFactReads(entry, fact);
            }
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
                AddOnce(entry.Reads, batch);
            }

            if (this.heldEntriesOf.TryGetValue(subject, out var range))
            {
                for (var e = range.Start; e < range.Start + range.Count; e++)
                {
                    if (ReferenceEquals(this.heldEntries[e].Key.Symbol, type.Symbol))
                    {
                        AddOnce(entry.Reads, this.heldEntries[e]);
                    }
                }
            }
        }

        for (var i = 0; i < type.Components.Count; i++)
        {
            this.AddNamedReads(entry, type.Components[i]);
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

    // The sink's member parts (R-H): each function member's header, the conditional blocks' items included, in the container's order.
    private void TakeMember(AssociatedInference batch, Koto member)
    {
        switch (member)
        {
            case FunctionKoto function when this.scopes.TryGetValue(function, out var scope):
                this.TakePart(batch, function, this.DiscoverPart(function, scope));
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
                this.TakePart(batch, declaration, this.ClausePart(owner, scope));
            }
        }

        for (var p = 0; p < batch.Paths.Count; p++)
        {
            if (batch.Paths[p] is { Premises: { Parent: SyntaxFormKoto conditional } premises } path && ReferenceEquals(path, path.RootPath))
            {
                this.TakePart(batch, premises, this.DiscoverPart(premises, this.scopes[conditional]));
            }
        }

        for (var c = 0; c < this.inferenceContracts.Count; c++)
        {
            var contract = (ContractKoto)this.inferenceContracts[c].Symbol.Declaration;
            this.TakePart(batch, declaration, this.ClausePart(contract, this.scopes[contract]));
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
                AddOnce(batch.Reads, read.Read);
                if (read.Dependent)
                {
                    AddOnce(batch.Dependent, (AssociatedInference)read.Read);
                }
            }
        }

        for (var c = part.Contracts; c < part.Contracts + part.ContractCount; c++)
        {
            this.AddPremiseContract(this.declarationContracts[c]);
        }
    }

    // A declaration's or a Contract's Constraint clauses (DiscoverPart), walked at their first need in the pass, in `scope`.
    private DeclarationPart ClausePart(DeclarationContainerKoto declaration, BindingScope scope)
    {
        if (!this.declarationClauses.TryGetValue(scope, out var part))
        {
            part = this.DiscoverPart(declaration, scope);
            this.declarationClauses.Add(scope, part);
        }

        return part;
    }

    // A part of a declaration's row (Names by declaration), walked into one range of each arena, in `scope` (the part's own: a
    // function's, a declaration's, a conditional block's): a function member's header, its result and parameters (SPEC 8.5.5: the
    // declared results; the identification keys are a source's reads); a block's conformance clause and conditions, as
    // BindConditionalDeclarations binds them (the clause in the container's scope, the conditions in the block's); a declaration's or a
    // Contract's Constraint clauses.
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
    // uses the Type binder looks up, in its order (a path, then a projection's receiver). Each projection on an inferring definition is the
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
                        if (associated is null || ReferenceEquals(this.heldEntries[e].Key.Symbol, associated))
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

            // A nested Type's qualifiers write Types of their own (`Outer<E.(EC).W>.Inner`), each bound by BindContainerReference: their
            // generic arguments are the path's reads.
            for (var qualifier = use is MemberAccessKoto nested ? UseNode(nested.Left) : null; qualifier is not null;
                qualifier = qualifier is MemberAccessKoto outer ? UseNode(outer.Left) : null)
            {
                for (var i = 0; qualifier is GenericsKoto written && i < written.TypeArguments.Count; i++)
                {
                    this.DiscoverWritten(source, written.TypeArguments[i], scope, subject);
                }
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
    // 8.5.2), by the binder's one search (SearchAssociated, recording nothing, its site the projection as in the binder's own search of it)
    // over the Type's conformances; a `.(C)` qualifier is not looked up (discovery's one lookup of a use is NamePath's), so a name two of its
    // Contracts declare is ambiguous here. None when the name is ambiguous or names none: the read then reads every binding (or entry) of
    // the Type (Reach over-approximates; it never misses).
    private BindingSymbol? ProjectedAssociated(BindingSymbol type, MemberAccessKoto projection, BindingScope scope)
        => TypeSpelling(projection.Right) is { } name &&
            this.SearchAssociated(this.SelfType(type), scope, name, null, projection) is { Alternative: null, Found: { } found } ? found : null;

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
        this.inferenceValueFacts.Clear();
        this.inferenceReachArena.Clear();
        this.inferenceReachOf.Clear();
        for (var e = 0; e < this.InferenceEntryCount; e++)
        {
            var (sources, edges) = (this.inferenceValueSources.Count, this.inferenceEdges.Count);
            if (e >= entries.Count)
            {
                this.AddReadEdges(this.inferenceHeld[e - entries.Count], edges, component);
            }
            else if (this.inferenceBindingIndex[entries[e].Binding] == e)
            {
                this.DiscoverSources(entries[e], edges, component);
            }

            this.inferenceValueFacts.Add((sources, this.inferenceValueSources.Count - sources, edges, this.inferenceEdges.Count - edges));
        }

        this.ConnectValues();
    }

    private void DiscoverSources(InferenceEntry entry, int edges, int component)
    {
        var batch = entry.Batch;
        this.AddPartReads(batch, batch.Type.Declaration, edges, component);
        this.AddPartReads(batch, entry.Path.Premises, edges, component);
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
                    this.AddCandidateReads(batch, path, identity, edges, component);
                    source = true;
                }
            }

            if (source)
            {
                this.AddPartReads(batch, path.Premises, edges, component);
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
    private void AddCandidateReads(AssociatedInference batch, BoundConformancePath path, BoundRequirement requirement, int edges, int component)
    {
        var self = this.ConformanceSelf(path);
        for (var candidate = this.RequirementCandidates(path, requirement, self).Member; candidate is not null; candidate = candidate.Next)
        {
            this.AddPartReads(batch, candidate.Declaration, edges, component);
        }
    }

    // The reads `batch`'s written Types make in the owning part `part` (MemberReads: a member, the declaration, a block's conditions).
    private void AddPartReads(AssociatedInference batch, Koto? part, int edges, int component)
    {
        for (var r = 0; r < batch.MemberReads.Count; r++)
        {
            if (ReferenceEquals(batch.MemberReads[r].Member, part))
            {
                this.AddValueReads(batch.MemberReads[r], edges, component);
            }
        }
    }

    private void AddValueReads(WrittenRead read, int edges, int component)
    {
        if (read.Read is HeldEntry held)
        {
            this.AddHeldEdge(held, edges); // never value-dependent
            return;
        }

        var batch = (AssociatedInference)read.Read;
        if (!read.Dependent)
        {
            this.AddValueEdges(batch, read.Associated, edges, component);
            return;
        }

        this.AddValueEdges(batch, null, edges, component);
        for (var i = 0; i < batch.Heads.Count; i++)
        {
            if (this.associatedInference.TryGetValue(batch.Heads[i], out var head))
            {
                this.AddValueEdges(head, null, edges, component);
            }
        }

        this.AddReadEdges(batch, edges, component);
    }

    // A node's direct reads in the request (O-639 (e) A1c; a value-dependent read's batch and a held entry alike): every binding of each
    // batch it reads (Reach over-approximates), each entry of the request it reads.
    private void AddReadEdges(InferenceNode node, int edges, int component)
    {
        foreach (var read in node.Reads)
        {
            if (read is AssociatedInference batch)
            {
                this.AddValueEdges(batch, null, edges, component);
            }
            else
            {
                this.AddHeldEdge((HeldEntry)read, edges);
            }
        }
    }

    private void AddHeldEdge(HeldEntry entry, int edges)
    {
        if (entry.RequestIndex >= 0 && this.inferenceEdges.IndexOf(entry.RequestIndex, edges) < 0)
        {
            this.inferenceEdges.Add(entry.RequestIndex);
        }
    }

    // The bindings of `batch` the associated Type `associated` names (NamesBinding; every one for none) in the component under request,
    // as canonical entries, once each.
    private void AddValueEdges(AssociatedInference batch, BindingSymbol? associated, int edges, int component)
    {
        for (var x = batch.FirstEntry; batch.Component == component && x < batch.EntryEnd; x++)
        {
            var entry = this.inferenceBindings[x];
            var canonical = this.inferenceBindingIndex[entry.Binding];
            this.inferenceEqualities.Clear();
            if ((associated is null || this.NamesBinding(entry.Path, associated, entry.Identity.Symbol)) && this.inferenceEdges.IndexOf(canonical, edges) < 0)
            {
                this.inferenceEdges.Add(canonical);
            }
        }
    }

    // Tarjan's algorithm over the canonical entries under their direct reads, iterative on the work list; the binding components are
    // numbered in emission order (each after every one it reads).
    private void ConnectValues()
    {
        var (index, low, scc) = (this.inferenceValueIndex, this.inferenceValueLow, this.inferenceValueScc);
        index.Clear();
        low.Clear();
        scc.Clear();
        for (var e = 0; e < this.InferenceEntryCount; e++)
        {
            index.Add(-1);
            low.Add(-1);
            scc.Add(-1);
        }

        var (work, stack) = (this.inferenceValueWork, this.inferenceValueStack);
        var counter = 0;
        for (var root = 0; root < this.InferenceEntryCount; root++)
        {
            if (index[root] >= 0 || !this.Canonical(root))
            {
                continue;
            }

            Enter(root, ref counter);
            while (work.Count > 0)
            {
                var (e, cursor) = work[^1];
                var facts = this.inferenceValueFacts[e];
                if (cursor < facts.EdgeCount)
                {
                    work[^1] = (e, cursor + 1);
                    var x = this.inferenceEdges[facts.Edges + cursor];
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
                    var id = this.inferenceReachOf.Count;
                    this.inferenceReachOf.Add((-1, 0));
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
        }

        this.inferenceCanonicalCount = counter;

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
            var facts = this.inferenceValueFacts[e];
            for (var i = 0; i < facts.EdgeCount; i++)
            {
                var x = this.inferenceEdges[facts.Edges + i];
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
        var (sources, count) = (this.inferenceValueFacts[owner].Sources, this.inferenceValueFacts[owner].SourceCount);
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
    // is a broken contract of the key or of the components' order: InternalInvariant_Kd, never a count.
    private void ValidateInferenceRead(InferenceNode read, int index)
    {
        if (this.inferenceOpen.Node is not { } reader)
        {
            return;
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
}
