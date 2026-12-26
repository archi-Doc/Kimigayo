// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// A conformance's Origin conditions (SPEC 8.6.1, 8.8.2, 8.9.2, 15.6.1, 15.6.4 step 3; the owner's O-820 (B'), O-829 (D), O-831 (B); PLAN
// G2242).
// - Responsibility: each declared path publishes the Origin relations that its associated-Type bindings and its bound reference, read at
//   its Type, need to be well formed and that its Type's premises do not prove, the conditions of the conformances that the formation of
//   those Types uses as evidence included, the one writer of the column BoundConformancePath.OriginConditions (PublishConformanceConditions;
//   O-833 (A)); a struct's or enum's formation publishes those of its stored Types the same way, the one writer of
//   OriginDeclaration.FormationEvidence (PublishEvidence; SPEC 15.6.1, O-826 (A)); a signature states those of its own Types among its clauses
//   (StateEvidence) once the columns are published and its other clauses are stated: at the publication, or as the last step of its statement
//   after it (StateConditions; Binding.OriginDeclarations.Stated), which its body assumes and every use of it owes; the conditions of the
//   conformances that any other Type's formation uses as evidence are the last rows of the one list of its clauses (NextClause): what a
//   well-formed Type gives (GivenEvidence) and what a use owes (OwedEvidence); a path's conditions at a Type (PathConditions) and the
//   supplied premises (SupplyPremises), one level, which select and prove nothing (G2389, O-860 (A)); and whoever proves `T is C` in a body
//   by a declared conformance owes its conditions, substituted, at that use (OweEvidence), as rows of the body, which A5 judges; and
//   each condition that hands a callable to a body behind such a use, whatever holds it (the member, a Container around it, a path, its Type, its
//   Contract), supplies there what that callable may store by its contract (Supply, AddHandedBy; SPEC 15.6.4, 15.8.2, PLAN G3093, G3188).
//   Which declared conformances lead to such a condition is published once a pass, beside the columns (PublishLeading).
// - Inputs: the pass's paths with their bindings; the use's atom as its proof read it (ConformanceInput) and the proof's own answers, the
//   selected conformance and each path's conditions, which are asked again and never carried; for what leads to a callable, every declared path's
//   conditions as written (WrittenConditions) and its bindings.
// - Outputs: the two columns and a signature's clauses, relations in their declaration's terms, and the rows (FormBodyRelation) with the
//   conformance's clause related; and the supplies of a body's use (RecordContractSupply). Their reader may rely on this: each relation by which a body
//   behind the use may store, by a callable that any condition of the use's evidence hands on, stands there, or the use is a located limit (undecidedUses).
// - Invariants: the conditions take no part in selection, applicability or a slot's solution: they are owed after the call's solve, and one
//   can bound a local region alone. A subject that a premise of the scope proves owes nothing: whoever gave the premise did. What an atom
//   supplies to the callee (ContractSupply: its ancestors, SPEC 8.8.3; `contract Use<E>` with `E is K`, `associate Elem is K`) is owed as an
//   atom of its own. A pass that publishes no condition walks no conformance (publishesConditions): what a callee's own clauses hand on is
//   read alone. A supply is no row: it owes nothing and is no premise. Of the paths that serve one member it holds what each of them gives (Common). What is owed before the pass publishes is
//   held and owed at the publication, never dropped but by a selection query's rollback, as its rows would be (EndSelectionQuery); only
//   BindDeclarations holds one, and it ends with none held. No reader takes a condition from beside the lists, and what is given is owed: the paths of a
//   conformance are chosen once (O-829 (D)), by the declaration that publishes or states the result, whose uses owe it and choose nothing,
//   and else where the Type is formed. So a conformance of several paths has three readings (EvidenceUse): owed, each path's in the
//   Semantics cases in which no path is free (Owing); Given, by a Type that no declaration states (a Function Type's input), what every available path proves
//   (one that is Refuted there is none, Unavailable); Every, by a use of a definition whose choice is not published yet, each path's. A condition is a premise under its own rule
//   (OriginPremiseRule.Evidence): it chooses no path (Remains) and no identity, and no applicability reads it.
// - No Contract is named where a value is Copied (Binding.ConformanceConditions.Copies), and no resolved Type shows what a projection written in
//   a declaration uses (Binding.ConformanceConditions.Projections).
//   What a family's binding and clauses use is read at its specification too (Binding.ConformanceConditions.Families).
// - Temporary, until PLAN G2242's later parts: what a conformance's bodies use owes nothing.
// - Must not: record or fail; decide by a declaration's kind what a use is (the sites call it).
public sealed partial class Binding
{
    // The conditions that one use reads for what they supply (Supply): a use that rests on more is a limit (undecidedUses).
    private const int SupplyLimit = 1 << 12;

    // SPEC 8.6.1, 8.3.3 (PLAN G2242, G2426): what a body owed before its pass published the columns, each an atom (Constraint), a Type that it
    // formed (Formed) or a Closure whose header it bound (neither: StateEvidence), with its use and body: the constant initializer of a
    // static that a header's length names binds with that header (MayBeConstant), and a qualifier written in it forms a Type
    // (S<ref/i32 during static>.D.m), which the publication's own inputs may demand (a witness's header that PrepareAssociatedInference or
    // VerifyConformances reads), so no place of the publication precedes every such body. Owed at the publication, in its own body, as every
    // other.
    private readonly List<(BoundConstraint? Constraint, BoundType? Formed, EvidenceUse At, ExecutableBody Body)> earlyEvidence = new();

    // The Types whose formation's evidence the pass publishes (PublishEvidence): each part of a path's bindings and bound reference, with the
    // path, and of the Types at a struct's or enum's formation roots, with that declaration, and the use it is read at; with Proven, not the
    // part's formation but that atom, which the path's verification proves (AddCopyParts, AddImplementationParts); with Inputs, the part of a nested
    // signature's result, whose inputs give what they give (PublishedTypes); with Relation, not the part's formation but that relation of such a result,
    // which the inputs may give by their evidence.
    private readonly List<(BoundConformancePath? Path, Koto Owner, Koto Use, BoundType Part, BoundConstraint? Proven, BoundType? Inputs, OriginRelation? Relation)> evidenceParts = new();

    // What a conformance publishes for of the Type being read, what the walk of it has yet to read, and what it read: for each part its last inputs, each with
    // the place before it of those read earlier, counted from 1 (PublishedTypes).
    private readonly List<(BoundType Type, BoundType? Inputs)> publishedTypes = new();
    private readonly Dictionary<(BoundType Type, bool Result), int> publishedParts = [];
    private readonly List<(BoundType? Inputs, int Earlier)> publishedInputs = new();
    private readonly PriorityQueue<(BoundType Type, BoundType? Inputs, bool Result), (int Inputs, int Order)> openParts = new();

    // The parts of the Type being read whose formation may use a conformance (EvidencedParts).
    private readonly List<BoundType> evidencedParts = new();

    // The bindings that the Types of the path being published name, each once under the inputs that a request there assumes (WithInputs), so a circle
    // through a subject or a nested result ends (PublishConformanceConditions).
    private readonly List<(BoundRequirement Associated, BoundType? Inputs)> namedBindings = new();

    // The projections whose subjects name a projection, met before any premise of the pass's paths, each with the inputs that its request assumes
    // (PublishConformanceConditions).
    private readonly List<(BoundConformancePath Path, BoundType Projection, BoundType? Inputs)> restingSubjects = new();

    // The uses whose open paths leave different conditions, so that which one is owed is not known (AddEvidenceRows), and those that rest on more conditions than Supply reads
    // (SupplyLimit): each a limit (ProduceFailures).
    private readonly List<Koto> undecidedUses = new();

    // SPEC 15.6.4 (PLAN G3188): what leads to a callable (PublishLeading): each declared conformance whose evidence does, by its Type's declaration and by none, for a subject that names no
    // declaration, and its Contract's (LeadingKey); and, with no Type, each associated Type that some declared path binds to a Type that names a callable, so that a projection of it may.
    private readonly HashSet<(BindingSymbol? Type, BindingSymbol Of)> leading = [];

    // The keys that what is being read asked of `leading` and that are not there (IsLeading): only while PublishLeading reads.
    private List<(BindingSymbol? Type, BindingSymbol Of)>? askedKeys;

    // The conditions being read as they are written (WrittenConditions): reused.
    private readonly List<BoundConstraint> writtenConditions = [];

    // Whether a Type's given conditions are being read (GivenEvidence): a proof that forms its Contract references rests on none of them.
    private bool readsGiven;

    // How often a Type's given conditions were asked: what they are is of that moment (readsGiven, the publication, the regions so far), so a position
    // formed over them is not kept (SlotOf).
    private int givenReads;

    // The rows of each atom of the use being read, as its proof reads it, with what they rest on: an atom that two of them rest on is walked once. An
    // atom being walked has none yet, and rests on itself. Met: the atoms being walked that this one's walk met again (evidenceMet). Givers: evidenceGivers.
    private Dictionary<(BoundType Type, BindingSymbol Contract), (List<OriginRelation>? Rows, HashSet<EvidenceRest> Awaits, HashSet<int> Met, HashSet<Giver> Givers)> evidenceRows = new();

    // SPEC 15.6.4, 15.8.2 (PLAN G3093, G3151, G3188): the conditions that the evidence being read rests on and that a body which its use reaches may assume, each
    // one that leads to a callable (Leads), whose own evidence is read once for the use (Supply).
    private HashSet<Giver> evidenceGivers = [];

    // SPEC 8.3.3: what the rows being read rest on that is not known yet: atoms being walked, columns that do not stand, and that of the path being verified.
    private HashSet<EvidenceRest> evidenceAwaits = [];

    // SPEC 8.3.3: the depths of the atoms being walked that what is being read met again, whether its rows rest on them or a path was left out for them.
    private HashSet<int> evidenceMet = [];

    // SPEC 8.3.3, 15.3.5: the columns that do not stand yet: none but while PublishColumns runs.
    private HashSet<EvidenceRest> evidenceForming = [];

    // SPEC 8.3.3: of those, the path whose verification is held pending while its circle is read, and each that has no way left without it: no evidence.
    private HashSet<EvidenceRest> evidenceHeld = [];

    // Whether some path of the pass publishes a condition, or leads to a callable (PublishLeading), by which its use supplies; null until the pass
    // publishes (HoldConformanceConditions). The library's publish none and none of them names a callable (KimiLibraryShapeTest), so a pass that reads its frozen paths misses none.
    private bool? publishesConditions;

    // Whether BindDeclarations runs, from its start (HoldConformanceConditions) to its end (EndConformanceConditions): the only time an owe
    // may be held (publishesConditions null).
    private bool holdsEvidence;

    private int evidencePaths;

    /// <summary>Gets the paths whose conditions were read, at a Type (PathConditions) or for what leads to a callable (PublishLeading), in the latest pass, read by the scaling tests.</summary>
    internal int EvidencePathWork => this.evidencePaths;

    // Whether `path` names a callable by itself, in a binding or in what it rests on: asked while nothing leads to one, where PublishLeading has nothing to start from without it. Internal
    // for KimiLibraryShapeTest.
    internal bool NamesCallable(BoundConformancePath path)
    {
        foreach (var (_, binding) in path.AssociatedStorage)
        {
            if (this.NamesFunction(binding))
            {
                return true;
            }
        }

        return this.Leads(path);
    }

    // The clauses, as written, of the Container `declaration` and of those around it, added to `conditions`.
    private static void AddClausesAround(List<BoundConstraint> conditions, Koto? declaration)
    {
        for (var container = declaration as DeclarationContainerKoto; container is { IsRoot: false }; container = container.Parent as DeclarationContainerKoto)
        {
            for (var i = 0; i < container.ConstraintNodes.Count; i++)
            {
                AddWritten(conditions, container.ConstraintNodes[i]);
            }
        }
    }

    private static void AddWritten(List<BoundConstraint> conditions, IsKoto? written)
    {
        if (written is not null && HirTables.Constraint(written) is { } condition)
        {
            conditions.Add(condition);
        }
    }

    // The key of a declared conformance in `leading`; a subject that names no declaration has none.
    private static (BindingSymbol? Type, BindingSymbol Of) LeadingKey(BindingSymbol? type, BindingSymbol contract)
        => (type?.Declaration is DeclarationContainerKoto declaration ? HirTables.Symbol(declaration) : null, HirTables.Symbol(contract.Declaration)!);

    // SPEC 15.6.4, 15.8.2 (PLAN G3188): whether `constraint` may hand a callable to the body that assumes it, whatever the place in it: a Callable one its subject, any other a value
    // of a Type that it names, in the arguments of a Contract reference or at a side of an identity. The subject of a Contract is given by nothing: its own evidence says what it
    // hands on. A conjunction hands on what each operand does. Asked of a condition as written too, where only a use knows which Type a projection is (`T.F is V.F`): what it hands
    // on is read of the reduced condition (AddHandedBy).
    private bool NamesCallable(BoundConstraint? constraint) => constraint switch
    {
        { Kind: ConstraintKind.And } => this.NamesCallable(constraint.Left) || this.NamesCallable(constraint.Right),
        { Kind: ConstraintKind.Callable } => this.NamesFunction(constraint.RequiredType),
        { Kind: ConstraintKind.TypeIdentity } => this.NamesFunction(constraint.Subject) || this.NamesFunction(constraint.RequiredType),
        { Kind: ConstraintKind.Contract } => this.NamesFunction(constraint.Contract!.Type),
        _ => false,
    };

    // Whether what `key` names leads to a callable; what does not is noted for PublishLeading.
    private bool IsLeading((BindingSymbol? Type, BindingSymbol Of) key)
    {
        var leads = this.leading.Contains(key);
        if (!leads)
        {
            this.askedKeys?.Add(key);
        }

        return leads;
    }

    // Whether a Function Type stands in `type`, or a projection of an associated Type that some path binds to one (leading). One whose inputs and result can store no
    // Origin (`() -> ()`) lets a callable keep nothing (MayStore), so it does not count. Each distinct part once.
    private bool NamesFunction(BoundType? type)
    {
        var query = this.visitedParts.Begin(this.storageVersion);
        var names = type is not null && Part(type);
        this.visitedParts.End(query);
        return names;

        bool Part(BoundType part)
        {
            var names = part is { Kind: BoundTypeKind.Function, StoresOrigin: true } ||
                (part is { Kind: BoundTypeKind.AssociatedProjection, Symbol: { } associated } && this.IsLeading((null, associated)));
            for (var i = 0; !names && i < part.Components.Count; i++)
            {
                names = part.Components[i] is { StoresOrigin: true } inner && this.FirstVisit(inner, query) && Part(inner);
            }

            return names;
        }
    }

    // The same of a member's clauses and of the conditions of the block that holds it (MemberAtoms).
    private bool NamesCallable(BindingSymbol member)
    {
        var named = false;
        for (var i = 0; !named && member.Declaration is FunctionKoto { TypeConstraints: var clauses } && i < clauses.Count; i++)
        {
            named = clauses[i] is IsKoto clause && this.NamesCallable(HirTables.Constraint(clause));
        }

        for (var i = 0; !named && member.ConditionalDeclaration?.Operands[1] is SyntaxFormKoto premises && i < premises.Operands.Length; i++)
        {
            named = this.NamesCallable(HirTables.Constraint((IsKoto)premises.Operands[i]));
        }

        return named;
    }

    // The conditions, as written, that `path` rests on by itself: its own, the clauses of its Type and of its Contract, and those of the Containers around either; until the next reading.
    private List<BoundConstraint> WrittenConditions(BoundConformancePath path)
    {
        this.writtenConditions.Clear();
        AddClausesAround(this.writtenConditions, path.Type.Declaration);
        AddClausesAround(this.writtenConditions, path.Contract.Declaration.Parent);
        for (var i = 0; i < path.Premises?.Operands.Length; i++)
        {
            AddWritten(this.writtenConditions, (IsKoto)path.Premises.Operands[i]);
        }

        foreach (var clause in path.Contract.Contract!.ClauseStorage)
        {
            AddWritten(this.writtenConditions, clause);
        }

        return this.writtenConditions;
    }

    // Whether a clause of the Containers of a member called may lead to a callable: before the publication any may.
    private bool ContainersLead(DeclarationContainerKoto container)
    {
        this.writtenConditions.Clear();
        AddClausesAround(this.writtenConditions, container);
        return this.writtenConditions.Count != 0 && (this.publishesConditions is null || this.leading.Count != 0 || this.Leads(this.writtenConditions));
    }

    // Whether a use reads `condition` for what it supplies: it hands on a callable itself, or the evidence for it leads to one.
    private bool Leads(BoundConstraint condition) => this.NamesCallable(condition) || condition switch
    {
        { Kind: ConstraintKind.And, Left: { } left, Right: { } right } => this.Leads(left) || this.Leads(right),
        { Kind: ConstraintKind.Contract, Subject: { } subject, Contract: { } contract } => this.IsLeading(LeadingKey(subject.Symbol, contract)),
        _ => false,
    };

    // The same of any of `conditions`; a loop, since every pass asks it of each path.
    private bool Leads(List<BoundConstraint> conditions)
    {
        foreach (var condition in conditions)
        {
            if (this.Leads(condition))
            {
                return true;
            }
        }

        return false;
    }

    // The same of what `path` rests on: a condition of its own (WrittenConditions), its Type's conformance to an ancestor of its Contract, by whose reference it may name the callable
    // itself (SPEC 8.8.3), or that of the base that it is inherited from.
    private bool Leads(BoundConformancePath path)
    {
        foreach (var ancestor in path.Contract.Contract!.AncestorStorage)
        {
            if (this.NamesFunction(ancestor.Type) || this.IsLeading(LeadingKey(path.Type, ancestor)))
            {
                return true;
            }
        }

        return this.Leads(this.WrittenConditions(path)) || (path.InheritedFrom is { } source && this.IsLeading(LeadingKey(source.Type, source.Contract)));
    }

    // Where the conditions of a conformance are read: as what a use owes there, or (Given) as what a Type that is well formed there gives. Every: a
    // use of a definition whose own choice of the paths is not known yet, which owes each path's. Comparison: the Callable comparison that it is read in,
    // whose scope is then Scope and numbers its Semantics cases, and whose premises are the use's too (SPEC 15.3.7); default outside one. Verified: the path
    // being verified, no evidence for itself at any Origins or Types (SPEC 8.3.3). Late: a use in a body after the publication, whose Constraint may still
    // be proven where a region of the body closes: it owes what an open path leaves (AddEvidenceRows). Stated: what it owes is a row that a Type only
    // states (BindingObligation.Stated), also where it is held for the publication. Supplies: a body's use of what the evidence is for, not a Type's formation, so
    // what the evidence lets a body assume supplies there (Supply).
    private readonly record struct EvidenceUse(
        BindingScope Scope, Koto Use, CallableInstance Comparison = default, bool Given = false, bool Every = false, EvidenceRest Verified = default, bool Late = false, bool Stated = false, bool Supplies = false);

    // What evidence may rest on: the column of the declared `Path`, that of the formation of the Type `Formed`, the atom being walked at `Depth`, or
    // (Undecided) which of several open paths a late use has, or how much a use supplies.
    // Not that of a conformance: one path at one Type rests on nothing where another, or another Type's, rests on much (SPEC 8.6.1, 8.9.2).
    private readonly record struct EvidenceRest(BoundConformancePath? Path = null, BindingSymbol? Formed = null, int? Depth = null, bool Undecided = false);

    // SPEC 15.6.4 ("what these paths bring counts only where each of them proves it"): a condition whose callables a body may take (Atom), or what the paths that
    // hold of one conformance rest on, each path's by itself (Ways).
    private readonly record struct Giver(BoundConstraint? Atom, List<HashSet<Giver>>? Ways = null);

    // Each row once: the parts that a Type shares give theirs at every level.
    private static void Join(List<OriginRelation> rows, List<OriginRelation> more)
    {
        foreach (var row in more)
        {
            if (!rows.Contains(row))
            {
                rows.Add(row);
            }
        }
    }

    // SPEC 8.9.2, 15.3.5: what a use owes of `ways`, what each path leaves: a relation of one path in the Semantics cases in which every other
    // path leaves one; a path that leaves none in a case frees that case, unless it rests on a column that does not stand.
    private static List<OriginRelation> Owing(List<(List<OriginRelation> Rows, HashSet<EvidenceRest> Awaits, HashSet<Giver> Givers)> ways)
        => [.. ways.SelectMany((way, i) => ways.Where((other, j) => j != i && other.Awaits.Count == 0).Aggregate(way.Rows, static (rows, other) =>
            [.. rows.SelectMany(x => other.Rows.Select(y => x with { Cases = x.Cases.And(y.Cases) }))
                .Where(static x => x.Cases.Fixed == BorrowPattern.All || !x.Cases.IsEmpty).Distinct()])).Distinct()];

    // Whether `origin` names nothing but `static` and what `owner` or a container enclosing it declares (Declares).
    private static bool OfType(BoundOrigin origin, Koto owner) => origin.Kind switch
    {
        OriginKind.Static => true,
        OriginKind.Parameter => Declares(owner, origin),
        OriginKind.Intersection => origin.Operands.All(x => OfType(x, owner)),
        _ => false,
    };

    // SPEC 15.6.1 "A definition may assume that ... the Types its Constraints name ... are well-formed": whether the Type at `use` is one that a
    // function's where clause writes (O-789 (P)), which each call proves (RequireWhereTypes), so that its formation owes nothing there. A
    // parameter's and a result's Type is no root of the declaration judge (DeclarationTypeRoot); a declaration's own Self owes what its
    // premises prove (ExtractOriginPremises).
    private static bool AssumesFormation(Koto use)
    {
        var clause = use.Parent;
        while (clause is ParenthesizedKoto or BinaryKoto { Akind: KotoKind.And })
        {
            clause = clause.Parent; // SPEC 8.3.2: a conjunction states both.
        }

        return clause is IsKoto { Parent: FunctionKoto };
    }

    // The signature whose request assumes `inputs`, a Tuple's elements, well-formed with those that `around` assumes: a signature's own inputs and
    // those of the signatures around it, a set in one order, so that equal premises are one interned Type.
    private BoundType WithInputs(BoundType inputs, BoundType? around)
        => this.types.Intern(BoundTypeKind.Function, null, SemanticsKind.Owner, [this.types.Tuple([.. (around?.Components[0].Components ?? []).Union(inputs.Components).OrderBy(static x => x.Id)]), BoundType.Unit]);

    // SPEC 8.6.1, 15.3.4: what a conformance publishes for of `type`, which stands in the nested signatures whose inputs `around` holds: the Type and the
    // result of each nested signature in it, at any depth, which counts like any other part, since no user of the conformance sees where it is written.
    // What the inputs of the signatures around a result give is their own premise, so no condition of the conformance; so each is read for those inputs, the
    // fewest first, and not again for more, which only give more, and no order of the parts decides. The one walk for a Type's relations
    // (PublishConformanceConditions) and evidence (AddEvidenceParts), and for what a call inferred (RequireSlotSolutions). Its list is the pass's.
    private List<(BoundType Type, BoundType? Inputs)> PublishedTypes(BoundType type, BoundType? around)
    {
        this.publishedTypes.Clear();
        this.publishedParts.Clear();
        this.publishedInputs.Clear();
        var order = 0;
        Open(type, around, true);
        while (this.openParts.TryDequeue(out var open, out _))
        {
            if (open.Result && open.Type.StoresOrigin && First(open.Type, open.Inputs, true))
            {
                this.publishedTypes.Add((open.Type, open.Inputs));
            }

            Read(open.Type, open.Inputs);
        }

        return this.publishedTypes;

        void Open(BoundType part, BoundType? inputs, bool result) => this.openParts.Enqueue((part, inputs, result), (inputs?.Components[0].Components.Count ?? 0, order++));

        bool First(BoundType part, BoundType? inputs, bool result)
        {
            ref var last = ref CollectionsMarshal.GetValueRefOrAddDefault(this.publishedParts, (part, result), out _);
            for (var i = last; i != 0; i = this.publishedInputs[i - 1].Earlier)
            {
                if (this.publishedInputs[i - 1].Inputs is not { } fewer || (inputs is not null && !fewer.Components[0].Components.Except(inputs.Components[0].Components).Any()))
                {
                    return false;
                }
            }

            this.publishedInputs.Add((inputs, last));
            last = this.publishedInputs.Count;
            return true;
        }

        void Read(BoundType part, BoundType? inputs)
        {
            if (!part.StoresOrigin || !First(part, inputs, false))
            {
                return;
            }

            if (part.Kind != BoundTypeKind.Function)
            {
                for (var i = 0; i < part.Components.Count; i++)
                {
                    Read(part.Components[i], inputs);
                }

                return;
            }

            var (parameters, result) = (part.Components[0], part.Components[1]);
            var inner = parameters.StoresOrigin ? this.WithInputs(parameters, inputs) : inputs;
            Open(parameters, inner, false);
            Open(result, inner, true);
        }
    }

    // Whether every part of `type` has its Origin slots' images, each distinct part read once (a query of visitedParts). One with a slot left
    // open (an omitted Origin that a construction or an annotation binds later, SPEC 10.8, 15.4.4) owes nothing: its atoms are owed where it
    // is bound (StatesClauses' rule for its clauses). A call's written Type argument leaves none open: an Origin that it omits is an inference
    // variable, whose rows it owes where it is written (FormWrittenClauses).
    private bool SlotsBound(BoundType type)
    {
        var query = this.visitedParts.Begin(this.storageVersion);
        var bound = Bound(type);
        this.visitedParts.End(query);
        return bound;

        bool Bound(BoundType part)
        {
            var origins = OccurrenceOrigins(part, [BoundOrigin.Static]);
            var all = origins.Length == (part.Symbol?.Schema?.Origins.Count ?? origins.Length) && !origins.Contains(null!);
            for (var i = 0; all && i < part.Components.Count; i++)
            {
                all = !FirstVisit(this.visitedParts, part.Components[i], query, 1) || Bound(part.Components[i]);
            }

            return all;
        }
    }

    // The pass's columns are not yet published (BindDeclarations' start): an owe is held until they are.
    private void HoldConformanceConditions()
    {
        this.publishesConditions = null;
        this.holdsEvidence = true;
        this.earlyEvidence.Clear();
        this.boundInBody.Clear();
        this.writtenProjections.Clear();
    }

    // BindDeclarations' end (SPEC 8.6.1): the pass has published its columns and owed every atom it held; else a held owe would be owed
    // nowhere.
    private void EndConformanceConditions()
    {
        this.holdsEvidence = false;
        if (this.publishesConditions is null || this.earlyEvidence.Count != 0)
        {
            throw new InvalidOperationException($"A pass's declarations ended with {this.earlyEvidence.Count} owed atoms held and its conformances' conditions {(this.publishesConditions is null ? "unpublished" : "published")} (InternalInvariant; PLAN G2242).");
        }
    }

    // SPEC 15.3.3, 8.6.1 (O-820 (B'), O-833 (A); DECISIONS R7-M460): the column of every declared path of the pass, once its Types and
    // premises are formed and before any body that the publication does not depend on; an owe before it (earlyEvidence) is owed here, in its
    // body. A path's column is the well-formedness of each of its bindings, as each clause that fixes it writes it and as formed, and of its
    // bound reference read at the conforming Type (ReferenceOf; its Containers' clauses with it), the subjects of the projections in them and
    // the bindings of the same conformance that those projections name included, so a path to an ancestor holds what the child's
    // specification writes for a binding that the ancestor's names, and nothing else of the child's. It takes them in every Semantics case,
    // its own rows alone (FormationRow over the conforming declaration, as a formation's; a family's are its specification's, SPEC 8.5.4, and
    // one over a projection without evidence rests on that projection's record), less those its declaration's premises prove. Its declaration
    // walk formed the same rows at their roots and left them (MoveFormationRows). An inherited path's, at the heir's base clause (Use), is what its
    // reference and its Contract's clauses need at `Self := D` (SPEC 8.6.2); its bindings are its base's, so a use owes its declared path's column, at
    // the declared Self, beside it (PathConditions).
    private void PublishConformanceConditions()
    {
        if (this.publishesConditions is not null)
        {
            throw new InvalidOperationException("A pass published its conformances' conditions twice (InternalInvariant; PLAN G2242).");
        }

        var publishes = false; // Assigned after the walk, so an owe during it is held as any before it.
        var supplies = false; // Whether some path names a callable by itself.
        var related = false; // Whether a formed subject can have a row: a Type of some path has a premise, or names a projection of the library's.
        this.evidenceParts.Clear();
        this.leading.Clear();
        foreach (var path in this.impls.InPass.Paths)
        {
            path.OriginConditions.Clear();
            if (path.Invalid)
            {
                continue;
            }

            supplies = supplies || this.NamesCallable(path);
            foreach (var associated in path.Contract.Contract!.AssociatedStorage)
            {
                // The binding as written (NameBinding), whose applications of a family need its clauses (SPEC 8.5.4), and as formed, so that one fixed
                // to a projection (`associate P.V is I`, a Contract's or a specification's) is the Type it stands for too.
                if (path.InheritedFrom is null && path.AssociatedStorage.ContainsKey(associated) && this.FormedBinding(path, associated) is { } type)
                {
                    NameBinding(associated, null);
                    PublishWellFormed(path, this.SpecifiedBinding(path, associated, type));
                }
            }

            // As its comparisons read it (AddConformingPremises): a refinement's reference names the conforming Type by the Contract's Self.
            var reference = this.ReferenceOf(path.Contract, path.Type);
            PublishWellFormed(path, reference);
            PublishWellFormed(path, this.ContractType(reference, path.Scope));
            PublishNamed(path);
        }

        // A formed subject has a row only where the Type as written has a premise over the projection in it, or where a binding it stands for
        // has one, which that binding's path published above, or the library's pass, for a projection of a library Contract. So a pass that
        // meets neither forms none: each asks the gate again (GateCalls), once a level of a doubling binding.
        for (var i = 0; related && i < this.restingSubjects.Count; i++)
        {
            var (path, projection, inputs) = this.restingSubjects[i];
            PublishSubject(path, projection, inputs);
            PublishNamed(path);
        }

        this.restingSubjects.Clear();
        if (supplies)
        {
            this.PublishLeading();
            publishes = true;
        }

        if (publishes)
        {
            this.PublishEvidence();
        }

        this.publishesConditions = publishes;
        if (!publishes)
        {
            this.boundInBody.Clear();
            this.writtenProjections.Clear();
        }
        else
        {
            this.originStateVersion++; // From here what is published is a premise (GivenEvidence), of the published fact too (PremisesProveStatic).
            this.staticPremises.Clear();
            this.ComputeSlotProperties(); // SPEC 15.3.5, Input premises: a stored signature's inputs give them too, before any body reads a variance.
            this.ProvePlaced();
        }

        for (var i = 0; publishes && i < this.earlyEvidence.Count; i++)
        {
            var (constraint, formed, at, body) = this.earlyEvidence[i];
            var saved = this.EnterBody(body);
            try
            {
                this.OweHeld(constraint, formed, at);
            }
            finally
            {
                this.formingBody = saved;
            }
        }

        this.earlyEvidence.Clear();

        // The relations that `type` needs, a Type for which `path` publishes, which stands in the nested signatures whose inputs `around` holds.
        void PublishWellFormed(BoundConformancePath path, BoundType type, BoundType? around = null)
        {
            if (type.StoresOrigin)
            {
                foreach (var (part, inputs) in this.PublishedTypes(type, around))
                {
                    PublishType(path, part, inputs);
                }
            }
        }

        void PublishType(BoundConformancePath path, BoundType type, BoundType? inputs)
        {
            // SPEC 15.3.4, 8.5.4 (PLAN G2498): a nested signature's inputs too, whose calls cannot see the domain once the binding is resolved.
            this.domains.Clear();
            this.outsideProjections.Clear();
            var query = this.visitedParts.Begin(this.storageVersion);
            this.AddDomains(type, Outside, path.Use, query);
            this.visitedParts.End(query);

            // SPEC 8.6.1 (PLAN G3020): a projection's subject is a written Type of the same place, which the resolved Type no longer names; one of
            // the conforming Type names a binding, which is written elsewhere.
            PublishParts(path, type, inputs);
            foreach (var projection in this.outsideProjections)
            {
                PublishParts(path, projection.Components[0], inputs);
                related |= projection.Symbol!.Declaration.Kotonoha.Syntax.IsLibrary;
                if (related || !projection.Components[0].NamesAssociatedProjection)
                {
                    PublishSubject(path, projection, inputs);
                }
                else
                {
                    this.restingSubjects.Add((path, projection, inputs));
                }
            }

            foreach (var domain in this.domains)
            {
                Publish(path, domain.Longer, domain.Shorter, domain.Cases.Fixed, inputs);
                if (domain.Equality)
                {
                    Publish(path, domain.Shorter, domain.Longer, domain.Cases.Fixed, inputs);
                }
            }
        }

        void PublishSubject(BoundConformancePath path, BoundType projection, BoundType? inputs)
        {
            var formed = this.ContractType(projection.Components[0], path.Scope);
            PublishParts(path, formed, inputs);
            if (ReferenceEquals(formed, this.ConformanceSelf(path)) && this.OwnIdentityOf(path, projection) is { } named)
            {
                NameBinding(named, inputs);
            }
        }

        void PublishNamed(BoundConformancePath path)
        {
            var root = path.RootPath;
            for (var i = 0; i < this.namedBindings.Count; i++)
            {
                var (associated, inputs) = this.namedBindings[i];
                foreach (var candidate in CollectionsMarshal.AsSpan(this.AssociatedBindingOf(root, associated)?.Candidates))
                {
                    var written = this.ContractType(candidate, root.Scope, this.ConformanceSelf(root), normalize: false);
                    PublishWellFormed(path, this.SpecifiedBinding(root, associated, written), inputs);
                }
            }

            this.namedBindings.Clear();
        }

        void NameBinding(BoundRequirement associated, BoundType? inputs)
        {
            if (!this.namedBindings.Contains((associated, inputs)))
            {
                this.namedBindings.Add((associated, inputs));
            }
        }

        void PublishParts(BoundConformancePath path, BoundType type, BoundType? inputs)
        {
            foreach (var premise in new WellFormedPremises(this, type, default, type, null, WellFormedSubject.InferredType, null, path.Use, default))
            {
                Publish(path, premise.Value, premise.Substituted, premise.Cases.Fixed, inputs, premise.Layer);
                if (premise.Equality)
                {
                    Publish(path, premise.Substituted, premise.Value, premise.Cases.Fixed, inputs, premise.Layer);
                }
            }

            this.AddEvidencedParts(path, path.Type.Declaration!, path.Use, type, inputs);
        }

        // A condition on a per-call Origin of a nested signature, which no use names, is proven where it is written. What evidence the inputs around a nested
        // result give is not published yet, so PartRows judges what their relations leave.
        void Publish(BoundConformancePath path, BoundOrigin longer, BoundOrigin shorter, BorrowPattern condition, BoundType? inputs, BindingSymbol? layer = null)
        {
            related = true;
            var row = new OriginRelation(longer, shorter, false, path.Use, new(condition), OriginPremiseRule.Evidence, Layer: layer);
            if (FormationRow(longer, shorter, path.Type.Declaration!) is true && !QuantifiedBy(longer, path.Use) && !QuantifiedBy(shorter, path.Use) && !path.OriginConditions.Contains(row) &&
                !this.ProvesOriginOutlives(longer, shorter, path.Use, default, new CallableInstance(inputs, null, null), new(condition)))
            {
                if (inputs is null)
                {
                    path.OriginConditions.Add(row);
                }
                else
                {
                    this.evidenceParts.Add((path, path.Type.Declaration!, path.Use, inputs, null, inputs, row));
                }

                publishes = true;
            }
        }
    }

    // SPEC 15.3.2, 15.3.5, 15.6.1, 8.6.1 (O-826 (A), O-829 (D); DECISIONS R7-M460): the Origin conditions of the conformances that a
    // formation uses as evidence, published in its declaration's terms: a struct's or enum's (OriginDeclaration.FormationEvidence), those of
    // the Types at its formation roots, and a declared path's (its column), those of its bindings and bound reference. Each is the least set
    // that holds its Types' own (FormationEvidence) at every occurrence in it: one fixed point over the declarations, never over instances,
    // which ends as a formation's does (Holds), since a set is of relations over one declaration's Origins. The evidence is chosen here, by
    // the declaration's own premises, and no later occurrence chooses it again (O-829, gap 1). Then the rows over a family's own Origins, which
    // are its specification's (ProvePlaced; SPEC 8.5.4). Last, each named signature's (StateEvidence), which no other declaration reads.
    private void PublishEvidence()
    {
        foreach (var node in this.nodes)
        {
            if (node is not null && HirTables.TypeOf(node) is { } type && FormationOwner(node) is (var owner, false) && this.DeclarationTypeRoot(node))
            {
                this.AddEvidenceParts(null, owner, node, this.OwedType(type, node)); // Its projections are parts of their own (AddProjectionParts).
            }
        }

        this.AddCopyParts();
        this.AddClauseParts();
        this.AddImplementationParts();
        this.AddProjectionParts();
        var saved = this.EnterBody(ExecutableBody.Declarations);
        try
        {
            this.PublishColumns();
            foreach (var node in this.nodes)
            {
                if (IsNamedSignature(node) && this.Stated(node))
                {
                    this.StateEvidence(node); // Any other states its own with its clauses (StateConditions).
                }
            }

            this.StateProjections(null);
        }
        finally
        {
            this.formingBody = saved;
        }

        // SPEC 15.6.1: a use of a conformance forms its Type, so what that Type's own formation publishes holds there already. The rows that the
        // path's own Types need stay, since its clause and its specifications assume them (AddConformancePremises).
        foreach (var path in this.impls.InPass.Paths)
        {
            if (path.OriginConditions.Count != 0)
            {
                path.OriginConditions.RemoveAll(row => !ReferenceEquals(row.Syntax, path.Use) && HoldsEqual(this.FormingEvidence(path.Type.Declaration!, true), row.Longer, row.Shorter, row.Equality, row.Cases, layer: row.Layer));
            }
        }
    }

    // SPEC 8.3.3, 8.6.1, 15.3.5 (PLAN G3021): a column (EvidenceRest) stands when all on which its parts rest stand; until then a path that rests on it
    // frees nothing (AddEvidenceRows). When no more do, the smallest set that wait only for each other is a circle: its paths stand, each as read with its
    // own verification held pending (ReadHeld); a circle of formations alone, which are no verification, grows from no row until nothing changes. No order
    // of the declarations decides.
    private void PublishColumns()
    {
        // A path's bound reference, as written and as formed, and its Contract's clauses ask one atom, whose walk may be as long as the program's
        // conformances, so the parts of one use are read together (PartRows).
        var parts = this.evidenceParts.GroupBy(static x => (x.Path, x.Owner, x.Use, x.Inputs)).GroupBy(static x => new EvidenceRest(x.Key.Path, x.Key.Path is null ? HirTables.Symbol(x.Key.Owner) : null))
            .ToDictionary(static x => x.Key, static x => x.Select(static y => y.ToList()).ToList());
        Dictionary<EvidenceRest, HashSet<EvidenceRest>> awaits = [];
        HashSet<EvidenceRest> grown = []; // Those that grow together.
        this.evidenceForming = [.. parts.Keys];
        Settle(parts.Keys.Where(Read).ToHashSet());
        while (this.evidenceForming.Count != 0)
        {
            var circle = Reached(this.evidenceForming.First());
            while (circle.Reverse().Select(Reached).FirstOrDefault(x => x.Count < circle.Count) is { } smaller)
            {
                circle = smaller;
            }

            var paths = circle.Where(static x => x.Path is not null).ToHashSet();
            foreach (var (path, own, placed) in paths.Select(x => ReadHeld(x, circle)).ToList())
            {
                path.OriginConditions.AddRange(own);
                path.PlacedConditions = placed;
            }

            circle = paths.Count != 0 ? paths : Grow(circle);
            this.evidenceForming.ExceptWith(circle);
            Settle(circle);
        }

        // SPEC 8.3.3, 8.9.2: what `held` of `circle` owes where its verification is held pending: another column that has no way left is held too
        // (evidenceHeld), one that waits for nothing stands, and frees where it owes nothing. The rest grow together: a circle of its own frees nothing, and
        // takes nothing away that rests on what is held (AddEvidenceRows). Every column is left as it was.
        (BoundConformancePath Path, List<OriginRelation> Own, List<(Koto At, OriginRelation Row)>? Placed) ReadHeld(EvidenceRest held, HashSet<EvidenceRest> circle)
        {
            var (forming, first, counts) = (this.evidenceForming, awaits, circle.ToDictionary(static x => x, x => Column(x).Count));
            (this.evidenceForming, this.evidenceHeld, awaits) = ([.. circle], [held], new(first));
            Settle([held]);
            Grow([.. this.evidenceForming]);
            List<OriginRelation> own = [.. Column(held).Skip(counts[held])];
            foreach (var (column, count) in counts)
            {
                Column(column).RemoveRange(count, Column(column).Count - count);
            }

            (this.evidenceForming, this.evidenceHeld, awaits) = (forming, [], first);
            return (held.Path!, own, held.Path!.PlacedConditions);
        }

        HashSet<EvidenceRest> Grow(HashSet<EvidenceRest> columns)
        {
            grown = columns;
            Settle(columns.Where(Read).ToHashSet());
            grown = [];
            return columns;
        }

        // Reads what waits for one of `settled`, those that stand, are held or grew, until no more is.
        void Settle(HashSet<EvidenceRest> settled)
        {
            while (settled.Count != 0)
            {
                settled = this.evidenceForming.Where(x => (grown.Count == 0 ? !this.evidenceHeld.Contains(x) : grown.Contains(x)) && settled.Overlaps(awaits[x]) && Read(x)).ToHashSet();
            }
        }

        // Publishes what `column` owes at each use that rests on none that does not stand, and where it grows at every use. Whether it now stands or is
        // held, or grew. While a path is held, one of whose rows another place has yet to prove waits for itself: its verification may fail there.
        bool Read(EvidenceRest column)
        {
            var (rests, grew) = (awaits[column] = [], false);
            List<(Koto At, OriginRelation Row)> placed = [];
            foreach (var read in parts[column])
            {
                var (path, owner, use, _, _, inputs, _) = read[0];
                this.evidenceAwaits = [];
                var at = this.PartUse(path, use, inputs);
                var own = this.PartRows(at, read, placed);
                grew |= (this.evidenceAwaits.Count == 0 || grown.Contains(column)) && this.PublishRows(path, owner, at, own);
                rests.UnionWith(this.evidenceAwaits);
            }

            column.Path?.PlacedConditions = placed;
            rests.UnionWith(this.evidenceHeld.Count != 0 && placed.Count != 0 ? [column] : []);
            return grown.Contains(column) ? grew :
                rests.Count == 0 ? this.evidenceForming.Remove(column) : rests.Overlaps(this.evidenceHeld) && this.evidenceHeld.Add(column);
        }

        List<OriginRelation> Column(EvidenceRest column) => column.Path?.OriginConditions ?? this.FormingEvidence(parts[column][0][0].Owner, true);

        // `column` and all that it waits for, the farthest last.
        HashSet<EvidenceRest> Reached(EvidenceRest column)
        {
            var (reached, open) = (new HashSet<EvidenceRest> { column }, new List<EvidenceRest> { column });
            for (var i = 0; i < open.Count; i++)
            {
                open.AddRange(awaits[open[i]].Where(reached.Add));
            }

            return reached;
        }
    }

    // Publishes for `path`, or else `owner`, those of `found` (PartRows) that it does not hold yet. Whether it added a row.
    private bool PublishRows(BoundConformancePath? path, Koto owner, in EvidenceUse at, List<OriginRelation> found)
    {
        var rows = path?.OriginConditions ?? this.FormingEvidence(owner, owner is DeclarationContainerKoto);
        var count = rows.Count;
        foreach (var row in found)
        {
            if (!this.Implied(rows, row, at.Use))
            {
                rows.Add(row);
            }
        }

        return rows.Count != count;
    }

    // Whether `rows`, a formation's or what a Type gives, hold `row` at `use`.
    private bool Implied(List<OriginRelation> rows, in OriginRelation row, Koto use)
        => HoldsEqual(rows, row.Longer, row.Shorter, row.Equality, row.Cases, domain: false, row.Layer) ||
            this.Holds(rows, row.Longer, row.Shorter, new(BindingObligationKind.OriginOutlives, use, default, Longer: row.Longer, Shorter: row.Shorter) { Cases = new(row.Cases.Fixed) }, row.Layer);

    // What the formation of each of `parts`, all of one use (evidenceParts), owes at `at`, or else the evidence for what it is Proven by, by one walk
    // (EvidenceOf), each end as it is read there: the rows of their owner, and into `placed`, each with the place that proves it, a container's that are not its own (FormationRow), each operand of a longer meet by itself where
    // one of them is not: of what an implementation uses, each row that names any but the Type's Origins (OfType), at its requirement; one over a
    // family's Origins at its specification, which no other reading places, or a fixed family's. A row over a projection without evidence is neither, nor is
    // one of a nested result (PublishedTypes) that the inputs of the signatures around it give, or that names a per-call Origin of theirs.
    private List<OriginRelation> PartRows(
        in EvidenceUse at, List<(BoundConformancePath? Path, Koto Owner, Koto Use, BoundType Part, BoundConstraint? Proven, BoundType? Inputs, OriginRelation? Relation)> parts, List<(Koto At, OriginRelation Row)> placed)
    {
        var (owner, use, comparison) = (parts[0].Owner, at.Use, at.Comparison);
        var requirement = comparison.Requirement.Binder;
        List<OriginRelation>? given = null;
        if (requirement is null && comparison.Expected is { } around)
        {
            given = [];
            foreach (var input in this.EvidencedParts(around.Components[0], use))
            {
                Join(given, this.FormationEvidence(input, at with { Given = true }));
            }

            given.RemoveAll(static x => x.Cases.Fixed == BorrowPattern.All); // Given in no case (RequiredCondition).
        }

        List<BoundConstraint> atoms = [];
        List<BoundType> formed = []; // Of `parts` nothing is read once the walk has begun: a proof may state another signature, whose parts take the list (StateEvidence).
        List<OriginRelation> relations = [];
        foreach (var (_, _, _, part, proven, _, relation) in parts)
        {
            if (relation is { } row)
            {
                relations.Add(row);
            }
            else if (proven is null)
            {
                formed.Add(part);
                this.AddFormationAtoms(atoms, part);
            }
            else
            {
                atoms.Add(proven);
            }
        }

        var evidence = this.EvidenceOf(atoms, at);
        foreach (var part in formed)
        {
            this.AddStatedEvidence(evidence, part, at);
        }

        evidence.AddRange(relations);
        List<OriginRelation> rows = [];
        foreach (var row in evidence)
        {
            if (given is null || !(this.Implied(given, row, use) || GivenWith(comparison, row)))
            {
                Place(row with { Longer = this.OriginAtUse(row.Longer, use, new(row.Cases.Fixed)), Shorter = this.OriginAtUse(row.Shorter, use, new(row.Cases.Fixed)) });
            }
        }

        return rows;

        // Whether the premises of `inputs` prove `row` by steps of what is `given`, which is no premise before the publication ends.
        bool GivenWith(CallableInstance inputs, OriginRelation row)
        {
            var cases = Required(row.Cases);
            List<BoundOrigin> reached = [row.Longer];
            for (var i = 0; i < reached.Count && !row.Equality; i++)
            {
                if (Proves(row.Shorter))
                {
                    return true;
                }

                reached.AddRange(given.Where(x => (x.Cases.Fixed.IsNone || x.Cases.Fixed == cases.Fixed) && (x.Cases.Absent.IsNone || x.Cases.Absent == cases.Absent) &&
                    !reached.Contains(x.Shorter) && Proves(x.Longer)).Select(static x => x.Shorter).ToList());

                bool Proves(BoundOrigin shorter) => this.ProvesOriginOutlives(reached[i], shorter, use, default, inputs, cases);
            }

            return false;
        }

        void Place(in OriginRelation row)
        {
            if ((UnboundAtom(row.Longer) ?? UnboundAtom(row.Shorter)) is not null)
            {
                return;
            }

            var perCall = requirement is null && (QuantifiedBy(row.Longer, use) || QuantifiedBy(row.Shorter, use));
            bool? its = owner is not DeclarationContainerKoto ? true : perCall ? false :
                requirement is not null && !(OfType(row.Longer, owner) && OfType(row.Shorter, owner)) ? false :
                DeclarationAtom(row.Longer) && DeclarationAtom(row.Shorter) ? FormationRow(row.Longer, row.Shorter, owner) : null;
            if (its == false && row.Longer.Kind == OriginKind.Intersection)
            {
                for (var i = 0; i < row.Longer.Operands.Count; i++)
                {
                    Place(row with { Longer = row.Longer.Operands[i] });
                }
            }
            else if (its == true)
            {
                rows.Add(requirement is null ? row : row with { Cases = this.CasesAt(Required(row.Cases), use) });
            }
            else if (its == false && !perCall && (requirement is not null || SpecifiedFamilyAt(use) is not null || (FixedFamily(row.Longer) ?? FixedFamily(row.Shorter)) is not null))
            {
                placed.Add((requirement ?? use, row));
            }
        }
    }

    // SPEC 15.6.1, 8.6.1 (PLAN G2242, G2588, G2869): the last step of a signature's clauses (StateInOrder) stated after the publication (a
    // document-local rank's, in order or on demand): what its Types and its written projections use, by its own premises, complete by
    // then, before any use reads its clauses. The publication does it for each signature stated before it (PublishEvidence).
    private void StateConditions(Koto signature)
    {
        if (this.publishesConditions == true)
        {
            var saved = this.EnterBody(ExecutableBody.Declarations);
            this.StateEvidence(signature);
            this.StateProjections(signature);
            this.formingBody = saved;
        }
    }

    // SPEC 15.6.1 "A definition may assume that the Types of its signature ... are well-formed", 8.6.1 "A declaration that publishes these
    // obligations publishes their conjunction", 8.9.2 (O-829 (D); B's ruling of 12-19): what the conformances that the Types of `signature` use as
    // evidence need (its inputs, the result it assumes, the Types its where clause names), the paths chosen once, by its own premises, as clauses
    // of its own beside its domains (StateDomains): its body assumes them, and a call, a Function Item's or a Closure's, a comparison and a
    // reading of its contract owe or take them substituted, as every clause. A named signature's after the pass's columns (StateConditions); a Closure's, of its
    // inputs, with its header, held until the publication.
    private void StateEvidence(Koto signature)
    {
        if (signature is FunctionKoto { IsAnonymous: true })
        {
            if (this.publishesConditions is null)
            {
                this.HoldEvidence(null, null, new(this.ConstraintScope(signature), signature));
            }

            if (this.publishesConditions != true)
            {
                return;
            }
        }

        this.evidenceParts.Clear();
        for (var i = 0; i < InputCount(signature); i++)
        {
            this.AddEvidenceParts(null, signature, signature, this.BoundInputType(signature, i));
        }

        this.AddEvidenceParts(null, signature, signature, AssumedResult(signature));
        if (this.scopes.GetValueOrDefault(signature)?.Constraints is { } clauses)
        {
            foreach (var fact in clauses.DirectFacts)
            {
                if (WhereType(fact) is { } named)
                {
                    this.AddEvidenceParts(null, signature, signature, clauses.Stated(named)); // Each use proves them (RequireWhereTypes).
                }
            }
        }

        this.AddInheritedParts(signature);
        this.StateParts();
    }

    // SPEC 8.13.2: those of the Constraints that a specialization inherits, at its arguments. Its header writes none.
    private void AddInheritedParts(Koto signature)
    {
        if (signature is FunctionKoto function && this.specializations.TryGetValue(function, out var entry))
        {
            foreach (var atom in this.MemberAtoms(entry.Original, new(entry.Original.Declaration, entry.Arguments, entry.Lengths), null, this.ConstraintScope(function)))
            {
                this.evidenceParts.Add((null, function, function, BoundType.Unit, atom, null, null));
            }
        }
    }

    // States what the parts of a signature, all of one use, use (evidenceParts) among its clauses.
    private void StateParts()
    {
        if (this.evidenceParts.Count != 0)
        {
            var (_, owner, use, _, _, _, _) = this.evidenceParts[0];
            var at = this.PartUse(null, use, null);
            if (this.PublishRows(null, owner, at, this.PartRows(at, this.evidenceParts, [])))
            {
                this.originStateVersion++; // A premise environment is versioned by the declarations' state.
            }
        }
    }

    // Where `owner` publishes its evidence: a container in its own `column` (PublishEvidence), a signature among its clauses (StateEvidence), those of
    // its written projections in its column too (StateProjections).
    private List<OriginRelation> FormingEvidence(Koto owner, bool column)
        => this.FormationDeclaration(owner).Forming is var forming && column ? forming.FormationEvidence : forming.Relations;

    // The parts of `type`, a Type whose formation's evidence `path` or else `owner` publishes, written or inferred at `use` (evidenceParts), but
    // where the definition there assumes it (AssumesFormation); for a path, those of each nested result too (PublishedTypes).
    private void AddEvidenceParts(BoundConformancePath? path, Koto owner, Koto use, BoundType? type)
    {
        if (type is not { StoresOrigin: true } || AssumesFormation(use))
        {
            return;
        }

        if (path is null)
        {
            this.AddEvidencedParts(null, owner, use, type, null);
            return;
        }

        foreach (var (whole, inputs) in this.PublishedTypes(type, null))
        {
            this.AddEvidencedParts(path, owner, use, whole, inputs);
        }
    }

    // Those of `whole` alone, which stands in the nested signatures whose inputs `inputs` holds.
    private void AddEvidencedParts(BoundConformancePath? path, Koto owner, Koto use, BoundType whole, BoundType? inputs)
    {
        if (whole.StoresOrigin)
        {
            foreach (var part in this.EvidencedParts(whole, use))
            {
                this.evidenceParts.Add((path, owner, use, part, null, inputs, null));
            }
        }
    }

    // The parts of `type` at `use` whose formation may use a conformance.
    private List<BoundType> EvidencedParts(BoundType type, Koto use)
    {
        this.evidencedParts.Clear();
        foreach (var part in new WellFormedPremises(this, type, default, type, null, WellFormedSubject.InferredType, null, use, default).Parts)
        {
            if (part.StoresOrigin && part.Symbol?.Declaration is DeclarationContainerKoto && this.SlotsBound(part))
            {
                this.evidencedParts.Add(part);
            }
        }

        return this.evidencedParts;
    }

    // The atoms that a use of `member` proves (MemberAtomWalk), at its declaring Type.
    private MemberAtomWalk MemberAtoms(BindingSymbol member, in CallSubstitution substitution, BoundType? declaringType, BindingScope scope)
        => new(this, member, substitution, declaringType, scope);

    private void OweMemberEvidence(BindingSymbol member, in CallSubstitution substitution, BoundType? declaringType, BindingScope scope, Koto use)
    {
        // Where no path publishes a condition, a use owes and supplies nothing but by one that hands on a callable, of the member's own.
        if (this.publishesConditions != false || this.NamesCallable(member))
        {
            foreach (var atom in this.MemberAtoms(member, substitution, declaringType, scope))
            {
                this.OweEvidence(atom, scope, use);
            }
        }

        // SPEC 15.6.4 ("the relations of the declarations around the callee"; PLAN G3188): its body assumes the clauses of its Containers too. The formation of `declaringType` owes
        // their evidence; whoever calls into it supplies what they hand on.
        if (this.formingBody.IsBody && declaringType?.Symbol?.Declaration is DeclarationContainerKoto container && this.ContainersLead(container))
        {
            foreach (var clause in this.LeadingClauses(declaringType, scope))
            {
                this.UsedEvidence(clause, scope, use);
            }
        }
    }

    private BoundConstraint Proposition(BoundType type, BindingSymbol contract) => this.InternConstraint(new(ConstraintKind.Contract, type, contract: contract));

    // Those of the conformance that proves `type is contract`.
    private void OweEvidence(BoundType type, BindingSymbol contract, BindingScope scope, Koto use)
    {
        if (this.publishesConditions != false && !type.OriginArguments.Contains(null!))
        {
            this.OweEvidence(this.Proposition(type, contract), scope, use);
        }
    }

    // The clauses of `type` that a well-formed Type gives and those that its use owes at `use` (NextClause): the declared ones, which a Type with a slot
    // left open owes where it is bound (StatesClauses), and the conditions of the conformances that its formation uses as evidence.
    private ClauseCursor GivenClauses(BoundType type, Koto use, in CallableInstance comparison) => ClausesOf(type) with { Evidence = this.GivenEvidence(type, use, comparison) };

    private ClauseCursor OwedClauses(BoundType type, Koto use, bool stated) => (this.StatesClauses(type) ? ClausesOf(type) : default) with { Evidence = this.OwedEvidence(type, use, default, stated: stated) };

    // SPEC 15.6.1, 15.3.5, 8.6.1 (DECISIONS R7-M460; PLAN G2242): those that a well-formed `type` gives at `use` once the pass publishes them, so that
    // no publication rests on another's order (15.6.1, "Conditions of a conformance path"). What it asks of a path (Unavailable) judges
    // nothing and rests on no given evidence (readsGiven), so a premise environment under construction may read it.
    private List<OriginRelation>? GivenEvidence(BoundType type, Koto use, in CallableInstance comparison)
    {
        if (this.publishesConditions == false || !this.UsesEvidence(type))
        {
            return null;
        }

        this.givenReads++;
        if (this.publishesConditions is null || this.readsGiven)
        {
            return null;
        }

        this.readsGiven = true;
        try
        {
            return this.FormationEvidence(type, new(this.RelationScope(use, comparison)!, use, comparison, Given: true));
        }
        finally
        {
            this.readsGiven = false;
        }
    }

    // SPEC 8.6.1, 8.6.3 (PLAN G2676): those of the conformances that prove what a use of `requirement` proves beside its own conformance
    // (MemberAtoms), read at the bound reference: no part of the column, since each call through the Contract owes them (OweMemberEvidence), so
    // the comparison assumes them, and the requirement's record holds them (AddEvidence).
    private List<OriginRelation>? GivenEvidence(BindingSymbol requirement, in CallSubstitution substitution, BindingScope scope, Koto use, in CallableInstance comparison)
    {
        if (this.publishesConditions != true || this.readsGiven)
        {
            return null;
        }

        this.readsGiven = true;
        try
        {
            return this.EvidenceOf([.. this.MemberAtoms(requirement, substitution, null, scope)], new(scope, use, comparison, Given: true));
        }
        finally
        {
            this.readsGiven = false;
        }
    }

    // SPEC 15.6.4 step 3, 15.3.6, 10.8 (M's ruling of 12-19; O-831 (B)): those that bound a solve at `use`, in the terms of `pattern`, a part that
    // `definition` writes: what that definition states of it (StateEvidence), else what a well-formed Type gives (GivenEvidence); a condition on
    // a Type argument's Origins bounds none. Each holds in the Semantics cases that the call's binding `pairs` selects (BoundingCase).
    private List<OriginRelation>? BoundingEvidence(BoundType pattern, Koto? definition, in CallSubstitution pairs, Koto use, in CallableInstance comparison)
    {
        var signature = definition is FunctionKoto function ? OriginBinder(function) : definition;
        var rows = signature is FunctionKoto { IsAnonymous: false } or PropertyAccessorKoto or DeclarationContainerKoto // Numbered where `pairs` binds them.
            ? this.publishesConditions == true && this.UsesEvidence(pattern) ? this.FormationEvidence(pattern, new(this.ConstraintScope(signature), signature)) : null
            : this.GivenEvidence(pattern, use, comparison);
        if (rows is null)
        {
            return null;
        }

        var bounds = new List<OriginRelation>(rows.Count);
        foreach (var row in rows)
        {
            if (!BoundsNone(row.Longer, row.Shorter) && this.BoundingCase(row, pairs, use, comparison) is { } cases)
            {
                bounds.Add(row with { Cases = cases });
            }
        }

        return bounds;
    }

    // SPEC 15.6.4 step 3, 8.15.2: the Semantics cases, in the binders of `use`, in which a condition that a callee states over its own binders bounds
    // the solve of a call under its binding `pairs`: those in which the call then owes it (RelationAt); null where the binding selects none.
    // Without a binding (a comparison's inputs) the condition is read at its own signature.
    private RegionCases? BoundingCase(in OriginRelation row, CallSubstitution pairs, Koto use, in CallableInstance comparison)
        => pairs.Binder is null ? row.Cases : this.FormationCase(ref pairs, row, use, comparison);

    // SPEC 15.6.1, 15.3.2, 8.6.1 (the owner's O-826 (A); DECISIONS R7-M460): those that a use of `type` at `use` owes, as every use of a
    // conformance does; none for a Type that the definition there assumes, and none at a formation root of a declaration or at a conformance's
    // clause, which the publication reads (PublishEvidence). Before the publication they are held for it; `every`: a definition's part, whose choice of the paths
    // is published there too (StateEvidence), so the early use owes each path's. A row that the premises there prove in its own cases is none (HoldsInItsCases).
    private List<OriginRelation>? OwedEvidence(BoundType type, Koto use, in CallableInstance comparison, bool every = false, bool stated = false)
    {
        if (this.publishesConditions == false || !this.UsesEvidence(type) || AssumesFormation(use))
        {
            return null;
        }

        if (this.publishesConditions is null)
        {
            if (FormationOwner(use) is null && !(use is IsKoto clause && ConformingDeclaration(clause) is not null))
            {
                this.HoldEvidence(null, type, new(this.RelationScope(use, comparison)!, use, comparison, Every: every, Stated: stated));
            }

            return null;
        }

        List<OriginRelation> owed = [];
        foreach (var row in this.OwingRows(type, null, new(this.RelationScope(use, comparison)!, use, comparison, Every: every, Late: this.formingBody.IsBody)))
        {
            if (!this.HoldsInItsCases(row, use, comparison))
            {
                owed.Add(row);
            }
        }

        return owed;
    }

    // Whether the formation of `type` may use a conformance as evidence: it stores an Origin, its slots are bound, and its declaration or one
    // enclosing it states a Constraint, or its declaration publishes (before the publication: may publish) evidence.
    private bool UsesEvidence(BoundType type)
    {
        if (!type.StoresOrigin || type.Symbol?.Declaration is not DeclarationContainerKoto declaration)
        {
            return false;
        }

        var uses = (this.publishesConditions is null && type.Symbol.LibraryDeclaration is null) || (this.originDeclarations.TryGetValue(declaration, out var stated) && stated.FormationEvidence.Length != 0);
        for (var container = declaration; !uses && container is { IsRoot: false }; container = container.Parent as DeclarationContainerKoto)
        {
            uses = container.ConstraintNodes.Count != 0;
        }

        return uses && this.SlotsBound(type);
    }

    // SPEC 8.6.1, 15.3.7 (PLAN G2242): whether a conformance's comparison, refuted, rests on conditions that the pass has not published: a Type of
    // its required signature or the conforming Type may use evidence. The conformance is verified again after the publication
    // (SettlePublishedConformances, each read of it before that), so the refusal is none yet.
    private bool AwaitsConditions(in CallableInstance comparison)
    {
        if (this.publishesConditions is not null)
        {
            return false;
        }

        var query = this.visitedParts.Begin(this.storageVersion);
        var awaits = Uses(this.SelfType(comparison.Requirement.Conformance!.Type)) || Uses(comparison.Expected!);
        this.visitedParts.End(query);
        return awaits;

        bool Uses(BoundType type)
        {
            var uses = this.UsesEvidence(type);
            for (var i = 0; !uses && i < type.Components.Count; i++)
            {
                uses = this.FirstVisit(type.Components[i], query) && Uses(type.Components[i]);
            }

            return uses;
        }
    }

    // SPEC 15.6.1, 15.3.2, 8.2.3: the Origin conditions of the conformances that the formation of `formed` uses for its Constraints, at an
    // occurrence: those that prove the Constraints of its declaration and of each container enclosing it, at its arguments (as
    // EndTypeFormation proves them), and those its declaration publishes (OriginDeclaration.FormationEvidence); what a use owes is less what
    // the premises there prove.
    private List<OriginRelation> FormationEvidence(BoundType formed, in EvidenceUse at)
    {
        List<BoundConstraint> atoms = [];
        this.AddFormationAtoms(atoms, formed);
        var rows = this.EvidenceOf(atoms, at);
        this.AddStatedEvidence(rows, formed, at);
        return rows;
    }

    // The atoms that forming `formed` proves: the clauses of its Containers.
    private void AddFormationAtoms(List<BoundConstraint> atoms, BoundType formed)
    {
        for (var container = (DeclarationContainerKoto?)formed.Symbol!.Declaration; container is { IsRoot: false }; container = container.Parent as DeclarationContainerKoto)
        {
            for (var i = 0; i < container.ConstraintNodes.Count; i++)
            {
                var clause = container.ConstraintNodes[i];
                if (HirTables.Constraint(clause) is { } condition && this.RolePart(clause, condition, RoleColumn.Formed) is { } part)
                {
                    atoms.Add(this.StoredConstraint(part, formed));
                }
            }
        }
    }

    // What the formation of `formed` proves, which the bodies of its declaration assume, and which may lead to a callable, as `scope` reads it: before the publication any may.
    private List<BoundConstraint> LeadingClauses(BoundType formed, BindingScope scope)
    {
        List<BoundConstraint> clauses = [];
        this.AddFormationAtoms(clauses, formed);
        clauses.RemoveAll(x => this.publishesConditions is not null && !this.Leads(x));
        return clauses.ConvertAll(x => this.ContractConstraint(x, scope, null));
    }

    // Of a use that supplies, those of `formed` (evidenceGivers).
    private void GiveClauses(BoundType formed, in EvidenceUse at)
    {
        if (at.Supplies)
        {
            this.evidenceGivers.UnionWith(this.LeadingClauses(formed, at.Scope).Select(static x => new Giver(x)));
        }
    }

    // Adds to `rows` what the declaration of `formed` publishes of its own formation (OriginDeclaration.FormationEvidence), at `formed`.
    private void AddStatedEvidence(List<OriginRelation> rows, BoundType formed, in EvidenceUse at)
    {
        this.evidenceAwaits.UnionWith(this.evidenceForming.Contains(new(Formed: formed.Symbol)) ? [new(Formed: formed.Symbol)] : []);
        if (this.originDeclarations.TryGetValue(formed.Symbol!.Declaration, out var stated))
        {
            foreach (var row in this.RelationsAt(formed, stated.FormationEvidence, at))
            {
                if ((at.Given || this.Remains(row, at)) && !rows.Contains(row))
                {
                    rows.Add(row);
                }
            }
        }
    }

    // What an owe held for the publication owes (HoldEvidence) once the pass's columns are published: at the publication, or at once after it.
    private void OweHeld(BoundConstraint? constraint, BoundType? formed, in EvidenceUse at)
    {
        if (constraint is not null)
        {
            this.OweEvidence(constraint, at.Scope, at.Use);
        }
        else if (formed is not null)
        {
            this.FormEvidence(this.OwedEvidence(formed, at.Use, at.Comparison, at.Every) ?? [], at.Use, at.Stated);
        }
        else
        {
            this.StateEvidence((FunctionKoto)at.Use);
        }
    }

    private void HoldEvidence(BoundConstraint? constraint, BoundType? formed, in EvidenceUse at)
    {
        Debug.Assert(!this.querying, "A selection query holds no owe (querying; InternalInvariant; PLAN G2945).");
        if (!this.holdsEvidence)
        {
            throw new InvalidOperationException($"An owe at `{at.Use}` met no publication of its pass (InternalInvariant; PLAN G2242).");
        }

        this.earlyEvidence.Add((constraint, formed, at, this.formingBody));
    }

    private void OweEvidence(BoundConstraint constraint, BindingScope scope, Koto use)
    {
        if (this.UsedEvidence(constraint, scope, use) is { } owed)
        {
            this.FormEvidence(owed, use, stated: false);
        }
    }

    // What a use of `constraint` owes, once it has supplied what its evidence hands on. Before the publication it is held, but for what `constraint` itself hands on: that rests
    // on no column, and the publication may follow the reading of its regions.
    private List<OriginRelation>? UsedEvidence(BoundConstraint constraint, BindingScope scope, Koto use)
    {
        EvidenceUse at = new(scope, OutsideInputs(use), Late: this.formingBody.IsBody, Supplies: this.formingBody.IsBody);
        if (this.publishesConditions == true)
        {
            return this.OwingRows(null, constraint, at);
        }

        if (this.publishesConditions is null)
        {
            this.HoldEvidence(constraint, null, new(scope, use));
        }

        var start = this.comparisonRows.Count;
        this.AddHandedBy(constraint, at);
        this.RecordHanded(start);
        return null;
    }

    // The rows that a use owes of the formation of `formed`, or else of the evidence for `constraint`. One whose open paths leave different ones is kept for
    // the Final check (undecidedUses), but for a trial's, which owes nothing.
    private List<OriginRelation> OwingRows(BoundType? formed, BoundConstraint? constraint, in EvidenceUse at)
    {
        var enclosing = this.evidenceAwaits;
        this.evidenceAwaits = [];
        var rows = formed is null ? this.EvidenceOf([constraint!], at) : this.FormationEvidence(formed, at);
        if (this.evidenceAwaits.Remove(new(Undecided: true)) && this.RecordsFacts)
        {
            this.undecidedUses.Add(at.Use);
        }

        enclosing.UnionWith(this.evidenceAwaits);
        this.evidenceAwaits = enclosing;
        return rows;
    }

    // The rows of `atoms`, each once: one walk, apart from one in progress whose proof formed a Type or compared a callable.
    private List<OriginRelation> EvidenceOf(List<BoundConstraint> atoms, in EvidenceUse at)
    {
        List<OriginRelation> rows = [];
        if (atoms.Count == 0)
        {
            return rows;
        }

        var enclosing = (this.evidenceRows, this.evidenceGivers, this.evidenceAwaits);
        (this.evidenceRows, this.evidenceGivers, this.evidenceAwaits) = (new(), [], []);
        try
        {
            foreach (var atom in atoms)
            {
                Join(rows, this.EvidenceRows(this.ContractConstraint(atom, at.Scope, self: null), at));
            }

            if (at.Supplies)
            {
                this.Supply(at);
            }

            return rows;
        }
        finally
        {
            enclosing.evidenceAwaits.UnionWith(this.evidenceAwaits.Where(x => x.Undecided || this.evidenceForming.Contains(x)));
            (this.evidenceRows, this.evidenceGivers, this.evidenceAwaits) = enclosing;
        }
    }

    private void FormEvidence(List<OriginRelation> rows, Koto use, bool stated)
    {
        foreach (var row in rows)
        {
            this.FormBodyRelation(new(BindingObligationKind.OriginOutlives, use, BindingDeadline.BodyOrigins, null, row.Longer, row.Shorter, Clause: row.Syntax) { Cases = Required(row.Cases), OnOpenPath = row.OnOpenPath, Stated = stated });
        }
    }

    // A conjunction owes both operands' rows; a disjunction, a negation and an identity give nothing that a conformance's binding names; one that
    // hands on a callable supplies where the use does.
    private List<OriginRelation> EvidenceRows(BoundConstraint constraint, in EvidenceUse at)
    {
        if (at.Supplies && constraint.Kind != ConstraintKind.And && this.NamesCallable(constraint))
        {
            this.evidenceGivers.Add(new(constraint));
        }

        return constraint switch
        {
            { Kind: ConstraintKind.And, Left: { } left, Right: { } right } => [.. this.EvidenceRows(left, at), .. this.EvidenceRows(right, at)],
            { Kind: ConstraintKind.Contract, Subject: { } subject, Contract: { } contract } => this.EvidenceRows(subject, contract, at),
            _ => [],
        };
    }

    // SPEC 15.8.2 ("a callable that either calls, hands on or converts may supply, a callable by its contract"), 15.6.4: what a body that assumes `condition` may store by it
    // alone, each relation as it is read at the use. Of a Callable one, all that the comparison of its subject with the required signature relates, since the body may call the subject: the
    // proof judged that comparison without a row sink, once for every use, so it is asked again with one, for its relations alone, each proven. Of any other, what each Function
    // Type that it names relates (Handed): the body has a value of it from whoever proves the condition.
    private void AddHandedBy(BoundConstraint condition, in EvidenceUse at)
    {
        var (rows, use) = (this.comparisonRows, at.Use);
        if (condition is { Kind: ConstraintKind.And, Left: { } left, Right: { } right })
        {
            this.AddHandedBy(left, at);
            this.AddHandedBy(right, at);
        }
        else if (condition.Kind == ConstraintKind.Contract)
        {
            this.AddHanded(condition.Contract!.Type, use);
        }
        else if (condition.Kind == ConstraintKind.TypeIdentity)
        {
            this.AddHanded(condition.Subject, use);
            this.AddHanded(condition.RequiredType, use);
        }
        else if (condition is { Kind: ConstraintKind.Callable, RequiredType: { } required } &&
            this.MemberOf(condition.Subject!, at.Scope, out _, out _) is { Kind: BoundTypeKind.Function or BoundTypeKind.FunctionItem or BoundTypeKind.Closure } subject &&
            this.Supplies(required, rows, subject))
        {
            if (subject.Kind == BoundTypeKind.Function)
            {
                new RelationWalk(this, this, use, OriginPart.Judged).Compare(new(subject), this.ContractComparison(required, rows));
            }
            else
            {
                this.DefinitionContractFits(subject, required, use, rows);
            }
        }
    }

    // The rows of the evidence of `type is contract` at `at` (AddEvidenceRows), each once. An atom met again while it is walked gives none: what it
    // owes is that walk's, and all that was read with it met again (evidenceMet) is kept for that walk alone.
    private List<OriginRelation> EvidenceRows(BoundType type, BindingSymbol contract, in EvidenceUse at)
    {
        if (!at.Given)
        {
            this.ConformanceInput(ref type, ref contract, at.Scope);
        }

        if (this.evidenceRows.TryGetValue((type, contract), out var known))
        {
            this.evidenceAwaits.UnionWith(known.Awaits);
            this.evidenceMet.UnionWith(known.Met);
            this.evidenceGivers.UnionWith(known.Givers);
            return known.Rows ?? [];
        }

        var depth = this.evidenceRows.Count;
        this.evidenceRows.Add((type, contract), (null, [new(Depth: depth)], [depth], []));
        var (rows, awaits, met, givers, enclosing) =
            (new List<OriginRelation>(), new HashSet<EvidenceRest>(), new HashSet<int>(), new HashSet<Giver>(), (this.evidenceAwaits, this.evidenceMet, this.evidenceGivers));
        (this.evidenceAwaits, this.evidenceMet, this.evidenceGivers) = (awaits, met, givers);
        this.AddEvidenceRows(rows, depth, type, contract, at);
        awaits.Remove(new(Depth: depth));
        if (met.Remove(depth))
        {
            foreach (var (atom, memo) in this.evidenceRows)
            {
                if (memo.Met.Contains(depth))
                {
                    this.evidenceRows.Remove(atom);
                }
            }
        }

        this.evidenceRows[(type, contract)] = (rows, awaits, met, givers);
        enclosing.evidenceAwaits.UnionWith(awaits);
        enclosing.evidenceMet.UnionWith(met);
        enclosing.evidenceGivers.UnionWith(givers);
        (this.evidenceAwaits, this.evidenceMet, this.evidenceGivers) = enclosing;
        return rows;
    }

    // By its premise none; by a composed built-in row its parts'; by a declared conformance what the reference supplies, and its paths' by
    // SPEC 8.9.2 (O-829 (D)): each available path's conditions, its own and those of the evidence for its `when` premises, less the ones that
    // the use's premises prove, joined by the Semantics cases (Owing). No order, trial or comparison of two paths decides. A path that rests on the
    // evidence that it is to give, or on the path being verified, is none (SPEC 8.3.3), and one that rests on a column that does not stand
    // frees nothing (PublishColumns). What a well-formed Type gives (EvidenceUse.Given) where no definition states it (StateEvidence), as a Function
    // Type's input does not, is what every use that formed it owed, also where a premise proves it, since whoever gave the premise owed it: what the
    // conditions of every available path prove (Common), since a use may have chosen any; a path that is Refuted there is none (Unavailable).
    // SPEC 8.8.2, 8.9.2, 15.2.3 (PLAN G2794): a late use whose Constraint is Unknown, by an Origin of the reference or a premise over a region that has not
    // closed, is judged by the Final check, and owes here what its proof there will need. A path whose conditions are Unknown is open; where none is Proven,
    // the use owes what the open ones leave, if they leave the same, and else its choice is undecided. Where the Final check refuses the use, it owes nothing
    // of an open path (BindingObligation.OnOpenPath).
    private void AddEvidenceRows(List<OriginRelation> rows, int depth, BoundType type, BindingSymbol contract, in EvidenceUse at)
    {
        if (contract.Contract is not { } shape || this.DeclarationFailed(contract.Declaration) || (!at.Given && this.PremiseRefines(type, contract, at.Scope)))
        {
            return;
        }

        if (contract.Intrinsic == IntrinsicKind.Copy && !JudgedByDeclaration(type))
        {
            this.AddCopyRows(rows, type, contract, at);
            return;
        }

        if ((at.Given ? ImplTable.Builtin(type, contract) : this.BuiltinConformance(type, contract, at.Scope, at.Use)).Kind == ImplTable.BuiltinKind.Composed)
        {
            for (var i = 0; i < type.Components.Count; i++)
            {
                Join(rows, this.EvidenceRows(type.Components[i], contract, at));
            }

            return;
        }

        var selected = type.Symbol is null || at.Given ? null : this.SelectConformance(type, contract.Type!, at.Scope, at.Use, out _);
        var open = selected is null && at.Late;
        if (type.Symbol is not null && (open || at.Given))
        {
            selected = this.KnownConformance(type, contract.Type!, out var known)?.Identity;
            if (open && selected is null && known.Count != 0)
            {
                this.evidenceAwaits.Add(new(Undecided: true)); // Which of several references it is, the Final check knows.
            }
        }

        if (selected is not { Invalid: false } identity)
        {
            // No declared conformance: a Type that no declaration states, a per-call callable, whose comparison is its proof, or a Type parameter's atom that
            // PrimitiveInteger or a Wrapping supplies (SPEC 8.7.4, ProveConformance).
            return;
        }

        foreach (var (premise, ancestor) in new SupplyPremises(this, shape, type, at.Scope))
        {
            if (ancestor)
            {
                Join(rows, this.EvidenceRows(premise, at));
            }
            else if (at.Supplies && this.Leads(premise))
            {
                this.evidenceGivers.Add(new(premise));
            }
        }

        this.GiveClauses(contract.Type!, at);
        var (awaits, givers, verified) = (this.evidenceAwaits, this.evidenceGivers, at.Verified);
        var ways = this.PathsLeave(identity, type, ConstraintProof.Proven, at);
        if (ways.Count == 0 && at.Late)
        {
            (open, ways) = (true, this.PathsLeave(identity, type, ConstraintProof.Unknown, at));
            givers.UnionWith(ways.SelectMany(static way => way.Givers)); // Which of them holds, the Final check knows.
            if (ways.Exists(way => !way.Awaits.SetEquals(ways[0].Awaits) || !Relations(way.Rows).SetEquals(Relations(ways[0].Rows))))
            {
                ways.Clear();
                awaits.Add(new(Undecided: true));
            }

            ways.RemoveRange(Math.Min(ways.Count, 1), Math.Max(ways.Count - 1, 0));
        }

        var alone = ways.FindAll(way => !way.Awaits.Any(x => x.Depth is not null || x == verified || this.evidenceHeld.Contains(x)));
        var owed = alone switch
        {
            // Where no path stands alone, what the walk in progress lacks is still owed; so it is where one waits, which may have no other evidence.
            _ when !alone.Exists(static way => way.Awaits.Count == 0) => at.Given ? [] : [.. ways.SelectMany(static way => way.Rows)],
            [var only] => only.Rows,
            _ when at.Every => [.. alone.SelectMany(static way => way.Rows)],
            _ when at.Given && alone.TrueForAll(static way => way.Rows.Count > 0) => this.Common(alone.ConvertAll(static way => way.Rows), at.Use),
            _ => Owing(alone), // Given, what a use that chose the path without a row owed: nothing, but in the cases in which each path leaves one.
        };
        Join(rows, owed);
        awaits.UnionWith(alone.Exists(static way => way is { Rows.Count: 0, Awaits.Count: 0 }) ? [] : (alone.Count != 0 ? alone : ways).SelectMany(static way => way.Awaits));
        (this.evidenceAwaits, this.evidenceGivers) = (awaits, givers);
        if (alone.Count <= 1)
        {
            givers.UnionWith((alone.Count != 0 ? alone : ways).SelectMany(static way => way.Givers));
        }
        else if (alone.TrueForAll(static way => way.Givers.Count != 0))
        {
            givers.Add(new(null, alone.ConvertAll(static way => way.Givers)));
        }

        for (var i = 0; open && i < rows.Count; i++)
        {
            rows[i] = rows[i] with { OnOpenPath = true };
        }

        static HashSet<OriginRelation> Relations(List<OriginRelation> rows) => rows.Select(x => x with { Syntax = rows[0].Syntax }).ToHashSet();
    }

    // SPEC 15.8.2, 15.6.4 (PLAN G3093, G3151, G3188): what the evidence of a body's use supplies there, all that a body which it reaches may store: what each condition that it rests on
    // hands on (AddHandedBy), and of the paths that one member serves only what each gives (Common): a least fixed point over the conditions, each read once. It reads
    // SupplyLimit conditions at most: a use that rests on more, as one whose Types grow for ever or a finite one that forks at every level, is a located limit.
    private void Supply(in EvidenceUse at)
    {
        Dictionary<Giver, (List<OriginRelation> Rows, HashSet<Giver> Rests)> read = [];
        var (awaits, givers, use) = (this.evidenceAwaits, this.evidenceGivers, at.Use); // What its rows wait for is each formation's.
        for (var open = new Queue<Giver>(givers); open.TryDequeue(out var giver);)
        {
            if (read.ContainsKey(giver))
            {
                continue;
            }

            if (read.Count == SupplyLimit)
            {
                awaits.Add(new(Undecided: true));
                break;
            }

            (this.evidenceAwaits, this.evidenceGivers) = ([], []);
            giver.Ways?.ForEach(this.evidenceGivers.UnionWith);
            List<OriginRelation> handed = [];
            if (giver.Atom is { } atom)
            {
                this.EvidenceRows(atom, at);
                var start = this.comparisonRows.Count;
                this.AddHandedBy(atom, at);
                for (var i = start; i < this.comparisonRows.Count; i++)
                {
                    var row = this.comparisonRows[i];
                    handed.Add(new(this.SuppliedAtUse(row.Longer!, row), this.SuppliedAtUse(row.Shorter!, row), row.Equality, use, row.Cases));
                }

                this.DropComparisonRows(start);
            }

            read.Add(giver, (handed, this.evidenceGivers));
            foreach (var next in this.evidenceGivers)
            {
                open.Enqueue(next);
            }
        }

        this.evidenceAwaits = awaits;
        KeyValuePair<Giver, (List<OriginRelation> Rows, HashSet<Giver> Rests)>[] last = [.. read.Reverse()]; // What a condition rests on is read after it.
        for (var grew = true; grew;)
        {
            grew = false;
            foreach (var (giver, (rows, rests)) in last)
            {
                var count = rows.Count;
                Join(rows, giver.Ways is { } ways ? InEach(ways.ConvertAll(Handed)) : Handed(rests));
                grew |= rows.Count != count;
            }
        }

        foreach (var row in Handed(givers))
        {
            this.RecordContractSupply(this.Stamped(new(BindingObligationKind.OriginOutlives, use, BindingDeadline.BodyOrigins, null, row.Longer, row.Shorter, Equality: row.Equality) { Cases = row.Cases, Compared = true, SupplyOnly = true }));
        }

        List<OriginRelation> InEach(List<List<OriginRelation>> ways) => ways.TrueForAll(static x => x.Count != 0) ? this.Common(ways, use) : [];

        List<OriginRelation> Handed(HashSet<Giver> by)
        {
            List<OriginRelation> relations = [];
            foreach (var giver in by)
            {
                Join(relations, read.GetValueOrDefault(giver).Rows ?? []);
            }

            return relations;
        }
    }

    // SPEC 15.6.4, 8.3.3 (PLAN G3188): what leads to a callable (leading), one least fixed point over the declarations, the frozen library's too, in which no argument takes part. So a use
    // reads for its supply only what may supply (Supply), and Types that grow in what does not are never read. One key that leads is enough for whatever asked it, so each path is read
    // once: what does not lead yet waits under each key that it asked, and leads with the first of them.
    private void PublishLeading()
    {
        Dictionary<(BindingSymbol? Type, BindingSymbol Of), List<(BindingSymbol? Type, BindingSymbol Of)>> waiting = [];
        Stack<(BindingSymbol? Type, BindingSymbol Of)> found = [];
        List<(BindingSymbol? Type, BindingSymbol Of)> asked = this.askedKeys = [];
        foreach (var path in this.impls.Paths)
        {
            this.evidencePaths++;
            foreach (var (associated, binding) in path.AssociatedStorage)
            {
                Publish((null, associated.Symbol), this.NamesFunction(binding));
            }

            if (!path.Invalid)
            {
                Publish(LeadingKey(path.Type, path.Contract), this.Leads(path));
            }
        }

        this.askedKeys = null;

        void Publish((BindingSymbol? Type, BindingSymbol Of) read, bool leads)
        {
            asked.ForEach(x => (CollectionsMarshal.GetValueRefOrAddDefault(waiting, x, out _) ??= []).Add(read));
            asked.Clear();
            if (leads)
            {
                found.Push(read);
            }

            while (found.TryPop(out var key))
            {
                if (this.leading.Add(key))
                {
                    found.Push((null, key.Of)); // Met again, it ends here.
                    waiting.GetValueOrDefault(key)?.ForEach(found.Push);
                }
            }
        }
    }

    // What each path of `identity` whose conditions are `judged` at `type` leaves, and what that rests on; of a Given reading, each that is available there.
    private List<(List<OriginRelation> Rows, HashSet<EvidenceRest> Awaits, HashSet<Giver> Givers)> PathsLeave(BoundConformance identity, BoundType type, ConstraintProof judged, in EvidenceUse at)
    {
        List<(List<OriginRelation> Rows, HashSet<EvidenceRest> Awaits, HashSet<Giver> Givers)> ways = [];
        foreach (var path in this.impls.PathsOf(identity))
        {
            if (FailedPath(path) is not null || (at.Given ? this.Unavailable(path, type, at.Scope) : this.ProveConformanceConditions(path, type, at.Scope, at.Use) != judged))
            {
                continue;
            }

            (this.evidenceAwaits, this.evidenceGivers) = ([], []);
            ways.Add((this.PathRows(path, type, at), this.evidenceAwaits, this.evidenceGivers));
        }

        return ways;
    }

    // What each of `ways`, the conditions of each path, gives by itself: a relation that all have, in the Semantics cases of all, and one that
    // each proves in every case, through others too (ProvenByEach, as a record's evidence reads its paths). One that a path proves only through
    // others and only in some cases is left out, and so is one that no case of all has: the reader assumes less. Each end is read as a comparison reads it at `use`
    // (ComparedAtUse): two slots of an annotation that equalities make one Origin are one.
    private List<OriginRelation> Common(List<List<OriginRelation>> ways, Koto use)
    {
        ways = ways.ConvertAll(way => way.ConvertAll(x => x with { Longer = this.ComparedAtUse(x.Longer, use, new(x.Cases.Fixed)), Shorter = this.ComparedAtUse(x.Shorter, use, new(x.Cases.Fixed)) }));
        var common = ways[0];
        for (var i = 1; i < ways.Count; i++)
        {
            var way = ways[i];
            common = [.. common.SelectMany(x => way.Where(y => x == y with { Syntax = x.Syntax, Cases = x.Cases })
                .Select(y => x with { Cases = x.Cases.And(y.Cases) })).Where(static x => !x.Cases.IsEmpty).Distinct()];
        }

        var each = this.ProvenByEach(ways.ConvertAll(static way => way.Where(static x => x.Cases.IsEvery)
            .SelectMany(static x => x.Equality ? new[] { (x.Longer, x.Shorter), (x.Shorter, x.Longer) } : [(x.Longer, x.Shorter)]).ToList()));
        Join(common, [.. each.Select(x => ways[0][0] with { Longer = x.Longer, Shorter = x.Shorter, Equality = false, Cases = RegionCases.Every, Layer = null })]);
        return common;
    }

    // The conditions of one path at `type` (PathConditions; the proof of the path's conditions formed its declared Self) and of the evidence
    // for its `when` premises, for a use's owe those that its premises do not prove.
    private List<OriginRelation> PathRows(BoundConformancePath path, BoundType type, in EvidenceUse at)
    {
        List<OriginRelation> rows = [];
        if (this.PathConditions(path, type, at) is not (var own, var premises, var declared))
        {
            return rows;
        }

        foreach (var column in path.InheritedFrom is null ? [new(path)] : (ReadOnlySpan<EvidenceRest>)[new(path), new(path.DeclaredPath)])
        {
            this.evidenceAwaits.UnionWith(this.evidenceForming.Contains(column) || column == at.Verified ? [column] : []);
        }

        this.GiveClauses(declared, at); // SPEC 15.6.4: the bodies of the conformance assume the clauses of the Type that declares it, and of its heir's.
        if (path.InheritedFrom is not null)
        {
            this.GiveClauses(type, at);
        }

        Join(rows, own);
        foreach (var premise in premises)
        {
            Join(rows, this.EvidenceRows(premise, at));
        }

        if (!at.Given)
        {
            var use = at;
            rows.RemoveAll(x => !this.Remains(x, use));
        }

        return rows;
    }

    // O-829 (D) point 2: nothing is left of a relation between fixed Origins that the premises established at the use prove in its Semantics cases, nor of one that
    // holds in every body and constrains none of its regions: `static` outlives every Origin and a fixed Origin each Borrow of a local
    // (SPEC 15.6.5). Any other relation of the body is left, whatever the body has related its regions to so far, and so is one that only the
    // evidence of the definition's own Types gives (OriginPremiseRule.Evidence): the body's judge reads that premise, the choice of a path does not.
    private bool Remains(in OriginRelation row, in EvidenceUse at)
    {
        var (use, cases, body) = (at.Use, Required(row.Cases), this.formingBody);
        var (longer, shorter) = (this.RegionValueAtUse(row.Longer, use, new(cases.Fixed)), this.RegionValueAtUse(row.Shorter, use, new(cases.Fixed)));
        return !HeldAlone(longer, shorter) && longer.Kind != OriginKind.Static && !(FixedIn(longer, body) && BodyLocalIn(shorter, body)) &&
            (ConstrainsRegions(longer, shorter, body) || !this.ProvesOriginOutlives(row.Longer, row.Shorter, use, body, at.Comparison, cases, OriginPremiseRules.Of(OriginPremiseRule.Evidence)));
    }

    // SPEC 15.6.5: whether a row of cases where some binder is `owner` (RegionCases.Absent) holds at `use` by the premises there, the evidence of
    // the definition's own Types among them: they prove it in those cases, so a use owes nothing of it in any. A relation of the body (ConstrainsRegions)
    // is never decided so: it is the body's row whatever the premises give (FormBodyRelation). Asked where a row is about to be owed; the choice of a path leaves that evidence out (Remains).
    private bool HoldsInItsCases(OriginRelation row, Koto use, CallableInstance comparison)
    {
        var body = this.formingBody;
        return !row.Cases.Absent.IsNone && !ConstrainsRegions(this.RegionValueAtUse(row.Longer, use, RegionCases.Every), this.RegionValueAtUse(row.Shorter, use, RegionCases.Every), body) &&
            Proves(row.Longer, row.Shorter) && (!row.Equality || Proves(row.Shorter, row.Longer));

        bool Proves(BoundOrigin longer, BoundOrigin shorter)
            => this.AnswerOriginOutlives(longer, shorter, use, body, comparison, Required(row.Cases), default) == OriginEntailment.Proven;
    }

    // SPEC 15.6.1, "Conditions of a conformance path", one level: the path read at its declared path and Self (DeclaredPathAt), its own
    // conditions there as a Type's formation is read at its occurrence (RelationAt, its Semantics cases at `place`), each with its clause, and
    // its `when` premises as atoms, which the scope there only forms; null where the declared Self does not form. An inherited path's own conditions, at `type`,
    // stand beside its declared path's. It selects and proves nothing.
    private (List<OriginRelation> Rows, List<BoundConstraint> Premises, BoundType Declared)? PathConditions(BoundConformancePath path, BoundType type, in EvidenceUse place)
    {
        if (this.DeclaredPathAt(path, type) is not (var declared, var at))
        {
            return null;
        }

        this.evidencePaths++;
        List<BoundConstraint> premises = [];
        for (var i = 0; i < declared.Premises?.Operands.Length; i++)
        {
            if (this.SubstitutedPremise((IsKoto)declared.Premises.Operands[i], at, place.Scope) is { } premise)
            {
                premises.Add(premise);
            }
        }

        return (this.ColumnsAt(path, type, (declared, at), place), premises, at);
    }

    // The columns of `path` at `type`, read at `at`: its declared path's at the declared Self, `declared`, and beside it an inherited path's own (SPEC 8.8.2).
    private List<OriginRelation> ColumnsAt(BoundConformancePath path, BoundType type, (BoundConformancePath Path, BoundType Type) declared, in EvidenceUse at)
    {
        var rows = this.RelationsAt(declared.Type, CollectionsMarshal.AsSpan(declared.Path.OriginConditions), at);
        if (path.InheritedFrom is not null)
        {
            Join(rows, this.RelationsAt(type, CollectionsMarshal.AsSpan(path.OriginConditions), at));
        }

        return rows;
    }

    // The images of relations published over `type`'s declaration at its occurrence `at` (RelationAt, its Semantics cases there).
    private List<OriginRelation> RelationsAt(BoundType type, ReadOnlySpan<OriginRelation> relations, in EvidenceUse at)
    {
        List<OriginRelation> rows = [];
        foreach (var row in new RelationImages(this, OccurrenceOf(type, [BoundOrigin.Static]), relations, at.Use, at.Comparison))
        {
            rows.Add(row);
        }

        return rows;
    }

    // SPEC 8.8.2: a path at `type` read as the path that declares it: an inherited path as its declared path at the declared Self
    // (BoundConformancePath.DeclaredPath), or, where the generic Self was refused, the instance's formed one base clause at a time; any other
    // as itself. Null where a Type does not form (one past the limit is refused here). The one walk from a path to the path that declares
    // it, each step counted (InheritedPremiseWork).
    private (BoundConformancePath Path, BoundType Type)? DeclaredPathAt(BoundConformancePath path, BoundType type)
    {
        for (; path.InheritedFrom is { } source; path = path.DeclaredSelf is null ? source : path.DeclaredPath!)
        {
            this.inheritedPremiseSteps++;
            if (this.StoredType(path.DeclaredSelf ?? path.InheritedBase!, type) is not { } formed)
            {
                return null;
            }

            type = formed;
        }

        return (path, type);
    }

    // SPEC 8.6.1, 8.8.3, 8.3.2: the ancestors of `self is shape`'s reference (what uses `self is shape` may use each) and the premises that it
    // supplies (ContractSupply), each an atom at `self` that `scope` only forms, when reached, and whether it is an ancestor's. A clause on a family
    // (`Elem(step) is K`) holds for every `step`, so the conformance's verification proves it (SPEC 8.5.4). What a clause's evidence owes is in the column of
    // each path to the reference (AddClauseParts), so a use follows a clause for what it supplies alone (AddEvidenceRows). It selects and proves nothing.
    private ref struct SupplyPremises(Binding binding, BoundContract shape, BoundType self, BindingScope scope)
    {
        private ContractSupply supply = new(binding, shape, self, scope);

        public (BoundConstraint Atom, bool Ancestor) Current { get; private set; }

        public readonly SupplyPremises GetEnumerator() => this;

        public bool MoveNext()
        {
            while (this.supply.MoveNext())
            {
                var (ancestor, inherited, premise, clause) = this.supply.Current;
                if (premise is null ? ancestor >= 0 : clause is not null && AssociatedHead(clause) is not OriginApplicationKoto)
                {
                    var atom = premise ?? binding.InternConstraint(new(ConstraintKind.Contract, self, contract: inherited.Symbol));
                    this.Current = (binding.ContractConstraint(atom, scope, null), premise is null);
                    return true;
                }
            }

            return false;
        }
    }

    // The atoms that a use of `member` proves, as `scope` reads them: a function's clauses under `substitution`, and the conditions of the block that
    // holds it at its declaring Type (SPEC 8.8.2): a call's, or an implementation's in the premises of its requirement. A walk and no list, so that a use
    // allocates nothing.
    private ref struct MemberAtomWalk(Binding binding, BindingSymbol member, CallSubstitution substitution, BoundType? declaringType, BindingScope scope)
    {
        private readonly CallSubstitution substitution = substitution;
        private int clause;
        private int premise;

        public BoundConstraint Current { get; private set; } = null!;

        public readonly MemberAtomWalk GetEnumerator() => this;

        public bool MoveNext()
        {
            while (member.Declaration is FunctionKoto { TypeConstraints: var clauses } && this.clause < clauses.Count)
            {
                if (clauses[this.clause++] is IsKoto clause && HirTables.Constraint(clause) is { } constraint)
                {
                    this.Current = binding.ContractConstraint(binding.SubstituteConstraint(constraint, this.substitution), scope, null);
                    return true;
                }
            }

            while (declaringType is not null && member.ConditionalDeclaration?.Operands[1] is SyntaxFormKoto premises && this.premise < premises.Operands.Length)
            {
                if (binding.SubstitutedPremise((IsKoto)premises.Operands[this.premise++], declaringType, scope) is { } atom)
                {
                    this.Current = atom;
                    return true;
                }
            }

            return false;
        }
    }
}
