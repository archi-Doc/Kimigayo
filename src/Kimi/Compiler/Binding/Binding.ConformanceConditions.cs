// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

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
//   Contract), supplies there what that callable may store by its contract (Supply, AddHandedBy; SPEC 15.6.4, 15.8.2, PLAN G3093, G3188), and a Callable
//   one leaves its relations over the body's regions as rows of that body, by which its proof holds (CallableRows, LeftToBody; SPEC 15.6.1);
//   an identity's or a Contract reference's arguments leave theirs, which only check, for the clause lists of that body (OwePlaces, NotOwed; SPEC 8.2.3).
//   Which declared conformances lead to such a condition is published once a pass, beside the columns (PublishLeading); and what a conformance
//   relates in a call that knows it: what its scope proves, published or not, between different Origins of its Type (GivenEvidence, PlacedRows; SPEC 15.6.4, the
//   owner's O-1258 (A)).
// - Inputs: the pass's paths with their bindings; the use's atom as its proof read it (ConformanceInput) and the proof's own answers, the
//   selected conformance and each path's conditions, which are asked again and never carried; for what leads to a callable, every declared path's
//   conditions as written (WrittenConditions) and its bindings.
// - Outputs: the two columns and a signature's clauses, relations in their declaration's terms, and the rows (FormBodyRelation) with the
//   conformance's clause related; and the supplies of a body's use (RecordContractSupply). Their reader may rely on this: each relation by which a body
//   behind the use may store, by a callable that any condition of the use's evidence hands on, stands there, or the use is a located limit (unreadSupplies).
// - Invariants: the conditions take no part in selection, applicability or a slot's solution: they are owed after the call's solve, and one
//   can bound a local region alone. A subject that a premise of the scope proves owes nothing: whoever gave the premise did. What an atom's
//   ancestors need is in the column of its path (ParentPaths; SPEC 8.8.3), and what else it supplies to the callee (ContractSupply: `contract Use<E>` with
//   `E is K`, `associate Elem is K`) is owed as an atom of its own. A pass that publishes no condition walks no conformance (publishesConditions): what a callee's own clauses hand on is
//   read alone. What a use supplies is read by itself, after what it owes (Supply). A supply is no row: it owes nothing and is no premise. Of the paths of one conformance it holds what each of them
//   gives (HandedOn). What is owed before the pass publishes is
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
    // The conditions that one use reads for what they supply (Supply), and the height of a Type that one of them is of: a use that rests on more, as a finite program that forks at every level may, or on a taller
    // one, as one whose Types grow for ever, is a limit (unreadSupplies).
    private const int SupplyLimit = 1 << 15;
    private const int SupplyHeight = 1 << 8;

    // SPEC 8.6.1, 8.3.3 (PLAN G2242, G2426): what a body owed before its pass published the columns, each an atom (Constraint), a Type that it
    // formed (Formed) or a Closure whose header it bound (neither: StateEvidence), with its use and body: the constant initializer of a
    // static that a header's length names binds with that header (MayBeConstant), and a qualifier written in it forms a Type
    // (S<ref{static}/i32>.D.m), which the publication's own inputs may demand (a witness's header that PrepareAssociatedInference or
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

    private readonly List<BoundConstraint> formationAtoms = new(); // FormationAtoms

    // What the call that opens its receiver may not choose apart from it (UnprovenRegions): each region with a proposition that names it and is not proven, `At` the row's place; what KeepUnproven asks again;
    // and the receiver's Origin at each region that stays kept. All of one opening, which a proof does not enter again: emptied at its end (OpenOccurrence).
    private readonly List<(BoundOrigin Region, int At, BoundConstraint Proposition)> unprovenRows = new();
    private readonly List<BoundConstraint> keptPropositions = new();
    private readonly Dictionary<BoundOrigin, BoundOrigin> keptOrigins = new(ReferenceEqualityComparer.Instance);

    // The bindings that the Types of the path being published name, each once under the inputs that a request there assumes (WithInputs), so a circle
    // through a subject or a nested result ends (PublishConformanceConditions).
    private readonly List<(BoundRequirement Associated, BoundType? Inputs)> namedBindings = new();

    // The projections whose subjects name a projection, met before any premise of the pass's paths, each with the inputs that its request assumes
    // (PublishConformanceConditions).
    private readonly List<(BoundConformancePath Path, BoundType Projection, BoundType? Inputs)> restingSubjects = new();

    // The uses whose paths leave different conditions by what the regions of the body decide (AddEvidenceRows), and those that owe a Callable of one of several ways (AddWays): what each owes is judged once they are known (JudgeOpenUses).
    private readonly List<(BoundType? Formed, BoundConstraint? Constraint, EvidenceUse At, List<OriginRelation> Owed)> undecidedUses = new();

    // SPEC 8.6.2, 8.9.2 (PLAN G3127): the inherited paths that their verification does not prove once all that they rest on stands (PublishColumns): no way from then on (StandsAtItsType).
    private readonly HashSet<BoundConformancePath> refusedWays = [];

    // The uses that rest on more conditions than Supply reads (SupplyLimit, SupplyHeight), or on one of several references that only the Final check tells apart (AddEvidenceRows): each a limit (JudgeOpenUses).
    private readonly List<Koto> unreadSupplies = new();

    // SPEC 15.6.4 (PLAN G3188): what leads to a callable (PublishLeading): each declared conformance whose evidence does, by its Type's declaration and by none, for a subject that names no
    // declaration, and its Contract's (LeadingKey); and, with no Type, each associated Type that some declared path binds to a Type that names a callable, so that a projection of it may.
    private readonly HashSet<(BindingSymbol? Type, BindingSymbol Of)> leading = [];

    // The conditions being read as they are written (WrittenConditions): reused.
    private readonly List<BoundConstraint> writtenConditions = [];

    // Storage of FormCallable, empty between its calls.
    private readonly List<OriginRelation> statedCallableRows = [];

    // The keys that what is being read asked of `leading` and that are not there (IsLeading): only while PublishLeading reads.
    private List<(BindingSymbol? Type, BindingSymbol Of)>? askedKeys;

    // Whether a Type's given conditions are being read (GivenEvidence): a proof that forms its Contract references rests on none of them.
    private bool readsGiven;

    // The call that asks what is proven of the Type which it opens for its receiver, as it opens it (UnprovenRegions) and once its row is selected (SlotSolution.Prove), null outside those questions: a Callable over
    // its regions alone (OverDeclaringSlots) holds there by its structural part, since its Origin part is what the call's own rows judge (JudgeConstraintAtom). Such an answer is of that question alone, so none is kept (ReadBodyBinding).
    private Koto? openingCall;

    // How often a Type's given conditions were asked: what they are is of that moment (readsGiven, the publication, the regions so far), so a position
    // formed over them is not kept (SlotOf).
    private int givenReads;

    // What the open paths of the use being read may leave (AddEvidenceRows).
    private List<OriginRelation> openRows = [];

    // The rows of each atom of the use being read, as its proof reads it, with what they rest on: an atom that two of them rest on is walked once. An
    // atom being walked has none yet, and rests on itself. Met: the atoms being walked that this one's walk met again (evidenceMet). Givers: evidenceGivers.
    private Dictionary<(BoundType Type, BindingSymbol Contract), (List<OriginRelation>? Rows, HashSet<EvidenceRest> Awaits, HashSet<int> Met, HashSet<Giver> Givers)> evidenceRows = new();

    // The walks in progress (EvidenceOf). Each asks at every conformance that it meets whether its paths hold, which rests on all below, so its proofs are kept (KeepsProofs).
    private int evidenceWalks;

    // SPEC 8.3.3: the declared conformances whose clauses a use follows, each with the depth of its atom and its Type's height. One that is met again there at a taller Type is read
    // by its paths alone, since a walk that followed its clauses too need not end; at no taller one it is followed, as those Types are finitely many.
    private Dictionary<BoundConformance, (int Depth, int Height)> evidenceSupplies = new();

    // SPEC 15.6.4, 15.8.2 (PLAN G3093, G3151, G3188): the conditions that the evidence being read rests on and that a body which its use reaches may assume, each
    // one that leads to a callable (Leads), whose own evidence is read once for the use (Supply).
    private HashSet<Giver> evidenceGivers = [];

    // SPEC 8.3.3: what the rows being read rest on that is not known yet: atoms being walked, columns that do not stand, and that of the path being verified.
    private HashSet<EvidenceRest> evidenceAwaits = [];

    // SPEC 8.3.3: the depths of the atoms being walked that what is being read met again, whether its rows rest on them or a path was left out for them.
    private HashSet<int> evidenceMet = [];

    // SPEC 8.3.3, 15.3.5: the columns that do not stand yet: none but while PublishColumns runs.
    private HashSet<EvidenceRest> evidenceForming = [];

    // SPEC 8.3.3: how many rows each column of the circle being read owes whichever ways hold (PublishColumns): those alone does a Type of it give (Standing).
    // Empty until they are known: of ways that wait a column then owes what each gives (Owed), and of what an input that waits may give nothing (PartRows).
    private Dictionary<EvidenceRest, int> evidenceStood = [];

    // Whether some path of the pass publishes a condition, or leads to a callable (PublishLeading), by which its use supplies; null until the pass
    // publishes (HoldConformanceConditions). The library's publish none and none of them names a callable (KimiLibraryShapeTest), so a pass that reads its frozen paths misses none.
    private bool? publishesConditions;

    // Whether BindDeclarations runs, from its start (HoldConformanceConditions) to its end (EndConformanceConditions): the only time an owe
    // may be held (publishesConditions null).
    private bool holdsEvidence;

    private int evidencePaths;

    /// <summary>Gets the paths whose conditions were read, at a Type (PathConditions) or for what leads to a callable (PublishLeading), in the latest pass, read by the scaling tests.</summary>
    internal int EvidencePathWork => this.evidencePaths;

    // Whether `path` has a use read what it rests on, by a condition or by a binding that names a callable: asked while nothing leads to one, where PublishLeading has nothing to start from
    // without it. Internal for KimiLibraryShapeTest.
    internal bool NamesCallable(BoundConformancePath path)
    {
        foreach (var (_, binding) in path.AssociatedStorage)
        {
            if (this.NamesFunction(binding))
            {
                return true;
            }
        }

        foreach (var condition in this.WrittenConditions(path))
        {
            if (this.NamesCallable(condition))
            {
                return true;
            }
        }

        return this.Leads(path);
    }

    // `type` with a number at each position of it with its places apart (PlacesApart, bound to `declaration`), the first behind those that `behind` has; it takes what `type` has at each. An
    // Origin that stands at no position, behind a raw layer or in a signature, is `type`'s own. Past FlowBound the reader numbers nothing (TyCtxt.NumberedInstance).
    internal BoundType Apart(BoundType type, Koto declaration, List<BoundOrigin?> behind)
    {
        var (apart, first) = (new PlacesApart(this, declaration), behind.Count);
        var made = apart.Part(type, default);
        foreach (var place in this.Positions(made))
        {
            behind.Add(place.Origin is { } atom ? apart.Of(atom) : null);
        }

        return behind.Count > TyCtxt.FlowBound ? type : new PlacesAgain(this, apart).Part(this.types.Numbered(made, first), default);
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

    // Whether anything of a callable is to be read of `constraint` at a use: a Callable condition is one of its conjuncts or alternatives, or it names a Function Type, in the arguments of a Contract reference or at
    // a side of an identity. What it hands on to a body is another question, which Leads answers. The subject of a Contract is given by nothing: its own evidence says what it hands on.
    private bool NamesCallable(BoundConstraint? constraint) => constraint switch
    {
        { Kind: ConstraintKind.Callable } => true,
        { Kind: ConstraintKind.And or ConstraintKind.Or } => this.NamesCallable(constraint.Left) || this.NamesCallable(constraint.Right),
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

    // Whether a Function Type stands in `type`, or a projection of an associated Type that some path binds to one (leading). One that names no
    // Origin from outside and no abstract Type (`() -> ()`, `(ref/i32) -> ()`) relates nothing there: it lets a callable keep nothing, and each call chooses the rest. Each distinct part once.
    private bool NamesFunction(BoundType? type)
    {
        var query = this.visitedParts.Begin(this.storageVersion);
        var names = type is not null && Part(type);
        this.visitedParts.End(query);
        return names;

        bool Part(BoundType part)
        {
            var names = (part is { Kind: BoundTypeKind.Function, StoresOrigin: true } && (part.HasAbstractPart || Array.Exists(this.SummaryOf(part).Nodes, static x => !x.IsPerCall))) ||
                (part is { Kind: BoundTypeKind.AssociatedProjection, Symbol: { } associated } && this.IsLeading((null, associated)));
            for (var i = 0; !names && i < part.Components.Count; i++)
            {
                names = part.Components[i] is { StoresOrigin: true } inner && this.FirstVisit(inner, query) && Part(inner);
            }

            return names;
        }
    }

    // Whether a use may leave relations of `constraint` to its body: what a Callable needs (CallableRows), or an identity or a Contract's arguments that are one of its conjuncts (OwePlaces).
    private bool RelatesOrigins(BoundConstraint? constraint)
        => this.NamesCallable(constraint) || constraint is { Kind: ConstraintKind.TypeIdentity } || (constraint is { Kind: ConstraintKind.Contract, Contract: { } contract } && HasArguments(contract)) ||
            (constraint is { Kind: ConstraintKind.And } && (this.RelatesOrigins(constraint.Left) || this.RelatesOrigins(constraint.Right)));

    // RelatesOrigins of a member's clauses and of the conditions of the block that holds it (MemberAtoms).
    private bool RelatesOrigins(BindingSymbol member)
    {
        var named = false;
        for (var i = 0; !named && member.Declaration is FunctionKoto { TypeConstraints: var clauses } && i < clauses.Count; i++)
        {
            named = clauses[i] is IsKoto clause && this.RelatesOrigins(HirTables.Constraint(clause));
        }

        for (var i = 0; !named && member.ConditionalDeclaration?.Operands[1] is SyntaxFormKoto premises && i < premises.Operands.Length; i++)
        {
            named = this.RelatesOrigins(HirTables.Constraint((IsKoto)premises.Operands[i]));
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

    // SPEC 15.6.4, 15.8.2 (PLAN G3188): whether `condition` hands a callable to a body that assumes it, by itself or by its evidence, so that a use reads it for its supply (Supply); whether a use owes or reads anything
    // of it at all, NamesCallable answers. A conjunction hands on what each operand does, an `or` nothing: a body can prove neither operand (SPEC 8.3.2: no case analysis). Asked of a condition as written too, where
    // only a use knows which Type a projection is (`T.F is V.F`): what it hands on is read of the reduced condition (AddHandedBy).
    private bool Leads(BoundConstraint condition) => condition switch
    {
        { Kind: ConstraintKind.And, Left: { } left, Right: { } right } => this.Leads(left) || this.Leads(right),
        { Kind: ConstraintKind.Callable } => this.NamesFunction(condition.RequiredType),
        { Kind: ConstraintKind.Contract, Subject: { } subject, Contract: { } contract } when this.IsLeading(LeadingKey(subject.Symbol, contract)) => true,
        { Kind: ConstraintKind.Contract or ConstraintKind.TypeIdentity } => this.NamesCallable(condition),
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
    // states (BindingObligation.Stated), also where it is held for the publication. Supplies: a body's use of what the evidence is for, or a Type that it forms (LeaveFormation), so a
    // Callable condition that it rests on leaves its rows (CallableRows), and what the evidence lets a body assume supplies there (Supply), but for a formation. Hands: the reading for that supply, which owes nothing; a use by a clause
    // of the Containers around a callee, which the formation of its Type owes, is one alone. Available: Given, by the paths available there: in a verification (Verified) the conditions that a use would
    // owe (TakenEvidence), else what each of them gives (GivenEvidence, Assumed); without it, what each path gives that a use may take (ByEach).
    // Closed: the body of a use that the Final check judges, whose regions have closed and which is entered no more (JudgeOpenUses).
    // PassesLoans: the reader does, so what the scope of a conformance proves relates the places of the reference that the evidence was asked by too (PlacedRows).
    // TypeStands: the clause of a Type that is formed or used (LeaveFormation), whose conditions are owed apart (OwedEvidence), so what is owed here is what a Callable needs alone (OwingRows). It supplies nothing (SPEC 15.8.2).
    private readonly record struct EvidenceUse(
        BindingScope Scope, Koto Use, CallableInstance Comparison = default, bool Given = false, bool Every = false, EvidenceRest Verified = default, bool Late = false, bool Stated = false, bool Supplies = false, bool Hands = false, bool Available = false, ExecutableBody Closed = default, bool PassesLoans = false, bool TypeStands = false)
    {
        internal bool ByEach => this.Given && !this.Available;

        // What the reader takes as given, so of several ways what each gives, and of a circle what it owes whichever hold (Standing).
        internal bool Assumed => this.ByEach || (this.Given && this.Verified == default);
    }

    // What evidence may rest on: the column of the declared `Path`, that of the formation of the Type `Formed`, the atom being walked at `Depth`, or
    // (Undecided) which of several open paths a late use has.
    // Not that of a conformance: one path at one Type rests on nothing where another, or another Type's, rests on much (SPEC 8.6.1, 8.9.2).
    private readonly record struct EvidenceRest(BoundConformancePath? Path = null, BindingSymbol? Formed = null, int? Depth = null, bool Undecided = false);

    // SPEC 15.6.4 ("what these paths bring counts only where each of them proves it"): a condition whose callables a body may take (Atom), or what the paths that
    // hold of one conformance rest on, each path's by itself (Ways).
    private readonly record struct Giver(BoundConstraint? Atom, List<HashSet<Giver>>? Ways = null);

    // Each row once: the parts that a Type shares give theirs at every level.
    private static void Join(List<OriginRelation> rows, List<OriginRelation> more)
    {
        if (more.Count != 0)
        {
            HashSet<OriginRelation> known = [.. rows];
            rows.AddRange(more.Where(known.Add));
        }
    }

    // SPEC 15.6.4 ("what these paths bring counts only where each of them proves it"): what the paths of one conformance hand on: what each does of several that hold, and all that any may
    // where none holds yet, as which of them does the Final check knows. One that rests on the evidence itself is none (SPEC 8.3.3), if another is left. Rests: on that, or on what is open.
    private static IEnumerable<Giver> HandedOn(List<(HashSet<Giver> Givers, bool Rests)> paths)
    {
        var alone = paths.FindAll(static x => !x.Rests);
        return alone.Count <= 1 ? (alone.Count == 1 ? alone : paths).SelectMany(static x => x.Givers) :
            alone.TrueForAll(static x => x.Givers.Count != 0) ? [new(null, alone.ConvertAll(static x => x.Givers))] : [];
    }

    // SPEC 8.9.2, 15.3.5: what a use owes of `ways`, what each path leaves: a relation of one path in the Semantics cases in which every other
    // path leaves one; a path that leaves none in a case frees that case, unless it rests on a column that does not stand (Settled).
    private static List<OriginRelation> Owing(List<(List<OriginRelation> Rows, HashSet<EvidenceRest> Awaits, HashSet<BoundConstraint>? Open)> ways)
        => [.. ways.SelectMany((way, i) => ways.Where((other, j) => j != i && Settled(other.Awaits)).Aggregate(way.Rows, static (rows, other) =>
            [.. rows.SelectMany(x => other.Rows.Select(y => x with { Cases = x.Cases.And(y.Cases) }))
                .Where(static x => x.Cases.Fixed == BorrowPattern.All || !x.Cases.IsEmpty).Distinct()])).Distinct()];

    // The relation of a body that `row`, a condition of the evidence at `use`, is there.
    private static BindingObligation EvidenceRow(OriginRelation row, Koto use)
        => new(BindingObligationKind.OriginOutlives, use, BindingDeadline.BodyOrigins, null, row.Longer, row.Shorter, Clause: row.Compared && ReferenceEquals(row.Syntax, use) ? null : row.Syntax, WellFormed: row.WellFormed)
        {
            Cases = row.Compared ? row.Cases : Required(row.Cases), OnOpenPath = row.OnOpenPath, Compared = row.Compared,
        };

    // Whether what rests on `awaits` is as it will be: of open paths (Undecided) a late use has what it owes however they end.
    private static bool Settled(HashSet<EvidenceRest> awaits) => awaits.All(static x => x.Undecided);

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

    // SPEC 15.6.4, what a call passes on: where a condition is proven by a premise of the asking body, for a Type of it is abstract, each name of the two may lead to each other one, which that body decides
    // at the call (OriginRelation.Assumed).
    private static List<OriginRelation> AssumedRows(List<BoundOrigin> names, Koto use)
        => [.. names.SelectMany(x => names.FindAll(y => !ReferenceEquals(x, y)).ConvertAll(y => AssumedRow(x, y, use)))];

    private static OriginRelation AssumedRow(BoundOrigin from, BoundOrigin to, Koto use) => new(from, to, false, use, RegionCases.Every, OriginPremiseRule.Evidence) { Assumed = true };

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
    // variable, whose rows it owes where it is written (FormWrittenClauses). The Origins of a Function Item's own declaration are quantified there (SPEC 15.3.4), no slots.
    private bool SlotsBound(BoundType type)
    {
        var query = this.visitedParts.Begin(this.storageVersion);
        var bound = Bound(type);
        this.visitedParts.End(query);
        return bound;

        bool Bound(BoundType part)
        {
            var origins = OccurrenceOrigins(part, [BoundOrigin.Static]);
            var all = (part.Kind == BoundTypeKind.FunctionItem || origins.Length == (part.Symbol?.Schema?.Origins.Count ?? origins.Length)) && !origins.Contains(null!);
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
        this.refusedWays.Clear();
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
            var reference = this.ReferenceOf(path);
            PublishWellFormed(path, reference);
            PublishWellFormed(path, this.ContractType(reference, path.Scope));
            PublishNamed(path);
        }

        // SPEC 8.6.1: what its Contract writes in a Constraint too, at the conforming Type: a projection there, which the Constraint names only resolved.
        // One whose application failed (an Origin of its family that nothing declares, ApplyFamily) formed no Type: its record stands at the use.
        foreach (var projection in this.writtenProjections)
        {
            if (projection.Signature is not null || ProjectionDeclarationOwner(projection.Use) is not ContractKoto contract || HirTables.TypeOf(((MemberAccessKoto)projection.Use).Right) is not { } written)
            {
                continue;
            }

            foreach (var path in this.impls.InPass.Paths)
            {
                if (!path.Invalid && path.InheritedFrom is null && ReferenceEquals(path.Contract.Declaration, contract))
                {
                    PublishWellFormed(path, this.ContractType(written, path.Scope, this.ConformanceSelf(path), normalize: false));
                    PublishNamed(path);
                }
            }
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
            this.PublishFor(true);
            this.ComputeSlotProperties(); // SPEC 15.3.5, Input premises: a stored signature's inputs give them too, before any body reads a variance.
            this.ProvePlaced();
            this.SettlePublishedConformances(); // Before the atoms held are owed, which read its verdicts (StandsAtItsType).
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
        // SPEC 8.6.1, 8.6.3: a path that its first verification leaves open may rest on what its own column gives (AwaitsConditions). It is evidence while the columns are read: a declared one is
        // required once they stand, an heir is judged by its own (Unproven).
        for (var i = 0; i < this.impls.InPass.Paths.Count; i++)
        {
            var path = this.impls.InPass.Paths[i];
            if (path.InProgram && this.VerifyAtItsUse(path) == ConstraintProof.Unknown)
            {
                path.IsVerified = true;
            }
        }

        foreach (var node in this.nodes)
        {
            if (node is not null && HirTables.TypeOf(node) is { } type && FormationOwner(node) is (var owner, false) && this.DeclarationTypeRoot(node))
            {
                this.AddEvidenceParts(null, owner, node, this.OwedType(type, node)); // Its projections are parts of their own (AddProjectionParts).
            }
        }

        this.AddCopyParts();
        this.AddClauseParts();
        this.AddProjectionParts();
        this.AddImplementationParts(); // Last: a comparison assumes what the others publish (PublishColumns).
        var saved = this.EnterBody(ExecutableBody.Declarations);
        try
        {
            this.PublishColumns([.. this.evidenceParts]);
            _ = this.StateSignatures(this.nodes);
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
    // frees nothing (Owed). When no more do, the smallest set that wait only for each other is a circle: it grows from the rows that it has until nothing changes, and stands with what its inherited paths
    // fail by (Unproven). No order of the declarations decides.
    private void PublishColumns(List<(BoundConformancePath? Path, Koto Owner, Koto Use, BoundType Part, BoundConstraint? Proven, BoundType? Inputs, OriginRelation? Relation)> evidence)
    {
        // A path's bound reference, as written and as formed, and its Contract's clauses ask one atom, whose walk may be as long as the program's
        // conformances, so the parts of one use are read together (PartRows).
        var parts = evidence.GroupBy(static x => (x.Path, x.Owner, x.Use, x.Inputs)).GroupBy(static x => new EvidenceRest(x.Key.Path, x.Key.Path is null ? HirTables.Symbol(x.Key.Owner) : null))
            .ToDictionary(static x => x.Key, static x => x.Select(static y => y.ToList()).ToList());
        foreach (var path in this.impls.InPass.Paths)
        {
            if (path.Contract.Contract!.Ancestors.Count != 0 || path.InheritedFrom is not null)
            {
                parts.TryAdd(new(path), []); // It rests on others, whether it has a part of its own or none (ParentPaths; an inherited one on its sources).
            }
        }

        Dictionary<EvidenceRest, HashSet<EvidenceRest>> awaits = [];
        var (grown, taking) = (new HashSet<EvidenceRest>(), true); // Those that grow together, and whether what their implementations take is read.
        this.evidenceForming = [.. parts.Keys];
        Settle(parts.Keys.OrderBy(static x => x.Path?.Contract.Contract!.Ancestors.Count ?? int.MaxValue).Where(Read).ToHashSet()); // Parents first, so that a chain of Contracts is read once.
        while (this.evidenceForming.Count != 0)
        {
            var circle = Reached(this.evidenceForming.First());
            while (circle.Reverse().Select(Reached).FirstOrDefault(x => x.Count < circle.Count) is { } smaller)
            {
                circle = smaller;
            }

            // SPEC 8.3.3: the least sets of the circle: its rows only grow, since a way that leads back frees nothing (Owed). First what it owes whichever ways hold, last what its implementations take.
            var stood = Counts(circle);
            Grow(circle, false);
            this.evidenceStood = Counts(circle);
            Grow(circle, false);
            Grow(circle, true);
            this.evidenceStood = [];
            var closed = circle.All(x => awaits[x].IsSubsetOf(circle)); // Else a column outside it, asked only by what the circle gave, stands first, or with it.
            var unproven = closed ? this.Unproven(circle) : [];
            var failed = unproven.Where(static x => x.Value != ConstraintProof.Unknown).Count(x => this.refusedWays.Add(x.Key)) != 0;
            if (closed && !failed)
            {
                this.refusedWays.UnionWith(unproven.Keys);
                this.evidenceForming.ExceptWith(circle);
                Settle(circle);
                continue;
            }

            foreach (var (column, count) in stood)
            {
                Column(column).RemoveRange(count, Column(column).Count - count);
            }

            if (failed)
            {
                Reopen(unproven); // An heir that fails by what it owes in any case is no way, so the circle is read again without it.
                Settle(circle.Where(Read).ToHashSet());
            }
        }

        void Grow(HashSet<EvidenceRest> columns, bool all)
        {
            (grown, taking) = (columns, all);
            Settle(columns.Where(Read).ToHashSet());
            (grown, taking) = ([], true);
        }

        // Reads what waits for one of `settled`, those that stand or grew, until no more is.
        void Settle(HashSet<EvidenceRest> settled)
        {
            while (settled.Count != 0)
            {
                settled = this.evidenceForming.Where(x => (grown.Count == 0 || grown.Contains(x)) && settled.Overlaps(awaits[x]) && Read(x)).ToHashSet();
            }
        }

        // Publishes what `column` owes at each use that rests on none that does not stand, and where it grows at every use, what its implementations take once the rest has grown. Whether it now stands, or grew.
        bool Read(EvidenceRest column)
        {
            var (grows, grew) = (grown.Contains(column), false);
            var rests = awaits[column] = grows ? awaits[column] : [];
            List<(Koto At, OriginRelation Row)> placed = [];
            column.Path?.PlacedConditions = placed;
            foreach (var parent in column.Path is { } child ? this.ParentPaths(child) : [])
            {
                // Its rows are over the same Type and stand at the same clause, so they are read as they are.
                var stands = !this.evidenceForming.Contains(new(parent));
                grew |= (stands || grows) && this.PublishRows(column.Path, parent.Type.Declaration!, new(parent.Scope, parent.Use), parent.OriginConditions);
                rests.UnionWith(stands ? [] : [new(parent)]);
            }

            for (var i = 0; column.Path is { } heir && i < heir.InheritedSourceCount; i++)
            {
                rests.UnionWith(this.evidenceForming.Contains(new(heir.InheritedSource(i))) ? [new(heir.InheritedSource(i))] : []); // SPEC 8.6.2: it holds only where its source does.
            }

            List<OriginRelation> taken = []; // By its implementations: published last, once the column stands or grows, so that no requirement sees another's.
            foreach (var read in parts[column])
            {
                var (path, owner, use, _, _, inputs, _) = read[0];
                this.evidenceAwaits = [];
                var at = this.PartUse(path, use, inputs);
                var takes = at.Comparison.Requirement.Binder is not null;
                var own = takes && !taking ? [] : this.PartRows(at, read, placed);
                taken.AddRange(takes ? own : []);
                grew |= !takes && (this.evidenceAwaits.Count == 0 || grows) && this.PublishRows(path, owner, at, own);
                rests.UnionWith(this.evidenceAwaits);
            }

            grew |= taken.Count != 0 && (rests.Count == 0 || grows) && this.PublishRows(column.Path, column.Path!.Type.Declaration!, new(column.Path.Scope, column.Path.Use), taken);
            if (grows || rests.Count != 0)
            {
                return grows && grew;
            }

            this.evidenceAwaits = [];
            var unproven = this.Unproven([column]);
            if (this.evidenceAwaits.Count != 0)
            {
                rests.UnionWith(this.evidenceAwaits); // SPEC 8.6.2: whether it holds waits for others, by a premise that owes nothing, as a denial does.
                Reopen(unproven);
                return false;
            }

            this.evidenceForming.Remove(column);
            this.refusedWays.UnionWith(unproven.Keys);
            return true;
        }

        // Each of `heirs` that is not refused is a way still, until it is judged again.
        void Reopen(Dictionary<BoundConformancePath, ConstraintProof> heirs) => heirs.Keys.Where(x => !this.refusedWays.Contains(x)).ToList().ForEach(static x => x.IsVerified = true);

        Dictionary<EvidenceRest, int> Counts(HashSet<EvidenceRest> columns) => columns.ToDictionary(static x => x, x => Column(x).Count);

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

    // SPEC 8.6.2, 8.8.2, 8.9.2 (PLAN G3127): the inherited paths of `columns`, which stand together, that their verification does not prove by the columns as they are, each judged by those proven before
    // it, and its answer: Unknown where it fails only by what a way that leads back brought (OriginRelation.Counted), which is owed all the same (SPEC 8.3.3).
    private Dictionary<BoundConformancePath, ConstraintProof> Unproven(HashSet<EvidenceRest> columns)
    {
        var heirs = columns.Select(static x => x.Path).OfType<BoundConformancePath>().Where(static x => x.InheritedFrom is not null).ToDictionary(static x => x, static _ => ConstraintProof.Unknown);
        if (heirs.Count == 0)
        {
            return heirs;
        }

        // What the Types of the signatures that they compare use is a premise of the comparison too.
        var stated = this.StateSignatures(heirs.Keys.SelectMany(static x => x.InheritedFrom!.WitnessStorage).SelectMany(static x => new[] { x.Requirement.Declaration, x.Implementation.Declaration }).Distinct().ToList());
        var saved = this.EnterBody(default);
        this.PublishFor(true);
        this.ClearCapabilityResults();
        foreach (var heir in heirs.Keys)
        {
            heir.IsVerified = false;
        }

        for (var proven = true; proven;)
        {
            proven = false;
            foreach (var heir in heirs.Keys.ToList())
            {
                proven |= (heirs[heir] = this.VerifyAtItsUse(heir)) == ConstraintProof.Proven && heirs.Remove(heir);
            }
        }

        this.PublishFor(null);
        this.ClearCapabilityResults();
        stated.ForEach(static x => x.Rows.RemoveRange(x.Count, x.Rows.Count - x.Count));
        this.formingBody = saved;
        return heirs;
    }

    // What each named signature of `nodes` states of its Types' evidence (StateEvidence) by the columns as they are, and how many rows it had before. Any other states its
    // own with its clauses (StateConditions).
    private List<(List<OriginRelation> Rows, int Count)> StateSignatures(List<Koto> nodes)
    {
        List<(List<OriginRelation> Rows, int Count)> stated = [];
        foreach (var node in nodes)
        {
            if (IsNamedSignature(node) && this.Stated(node))
            {
                var rows = this.FormingEvidence(node, false);
                stated.Add((rows, rows.Count));
                this.StateEvidence(node);
            }
        }

        return stated;
    }

    // What the pass publishes is a premise from here on (GivenEvidence), of the published fact too (PremisesProveStatic), or is none yet.
    private void PublishFor(bool? publishes)
    {
        this.publishesConditions = publishes;
        this.originStateVersion++;
        this.staticPremises.Clear();
    }

    // SPEC 8.6.1, 8.8.3: the parents' paths that the verification of `path` rests on, for each ancestor of its reference the path of the same clause, which
    // the registrar made, never one of a clause that names the ancestor. Its column holds theirs, so whoever reads the child, a use, a clause, a definition or a
    // key, reads all its parents by one list, whatever their order. A judged intrinsic has no column: each use reads its atom (SupplyPremises). A
    // path that its verification refuses rests on none.
    private List<BoundConformancePath> ParentPaths(BoundConformancePath path)
        => path.Invalid || this.HeightRefused(path) || this.InvalidDeclarationContext(path.Type.Declaration!) ? [] : [.. path.Contract.Contract!.Ancestors
            .Where(static x => !IntrinsicContract.Of(x.Intrinsic).Judged).Select(x => this.impls.Path(path.Type, x, path.Declaration, path.RootContract))];

    // Publishes for `path`, or else `owner`, those of `found` (PartRows, or a parent's column) that it does not hold yet. Whether it added a row.
    private bool PublishRows(BoundConformancePath? path, Koto owner, in EvidenceUse at, List<OriginRelation> found)
    {
        var rows = path?.OriginConditions ?? this.FormingEvidence(owner, owner is DeclarationContainerKoto);
        var count = rows.Count;
        foreach (var row in found)
        {
            if (!this.Implied(row.Counted || !rows.Exists(static x => x.Counted) ? rows : rows.FindAll(static x => !x.Counted), row, at.Use))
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

    // Whether the premises of `comparison` prove `row` at `use` with `evidence`, which is no premise before the publication ends.
    private bool ProvenWith(PremiseEvidence evidence, in OriginRelation row, Koto use, in CallableInstance comparison)
    {
        var (with, cases) = (comparison with { Requirement = comparison.Requirement with { Evidence = evidence } }, Required(row.Cases));
        return this.ProvesOriginOutlives(row.Longer, row.Shorter, use, this.formingBody, with, cases) &&
            (!row.Equality || this.ProvesOriginOutlives(row.Shorter, row.Longer, use, this.formingBody, with, cases));
    }

    // What the formation of each of `parts`, all of one use (evidenceParts), owes at `at`, or else the evidence for what it is Proven by, by one walk
    // (EvidenceOf), each end as it is read there: the rows of their owner, and into `placed`, each with the place that proves it, a container's that are not its own (FormationRow), each operand of a longer meet by itself where
    // one of them is not: of what an implementation uses, each row that names any but the Type's Origins (OfType), at its requirement; one over a
    // family's Origins at its specification, which no other reading places, or a fixed family's. A row over a projection without evidence is neither, nor is
    // one of a nested result (PublishedTypes) that the inputs of the signatures around it give, or that names a per-call Origin of theirs, nor, of a signature, one over a family (OverFamily).
    private List<OriginRelation> PartRows(
        in EvidenceUse at, List<(BoundConformancePath? Path, Koto Owner, Koto Use, BoundType Part, BoundConstraint? Proven, BoundType? Inputs, OriginRelation? Relation)> parts, List<(Koto At, OriginRelation Row)> placed)
    {
        var (owner, use, comparison) = (parts[0].Owner, at.Use, at.Comparison);
        var requirement = comparison.Requirement.Binder;
        var given = requirement is null && comparison.Expected is { } around ? this.InputEvidence(around.Components[0], at) : null;
        var grows = given is not null && this.evidenceStood.Count == 0 && this.evidenceAwaits.Overlaps(this.evidenceForming); // Inputs that wait take away more as their circle grows.
        List<BoundConstraint> atoms = [];
        List<BoundType> formed = []; // Of `parts` nothing is read once the walk has begun: a proof may state another signature, whose parts take the list (StateEvidence).
        List<OriginRelation> relations = [];
        foreach (var (_, _, _, part, proven, _, relation) in parts)
        {
            if (relation is { } row)
            {
                relations.Add(row);
            }
            else if (proven is not null)
            {
                atoms.Add(proven);
            }
            else if (requirement is null)
            {
                formed.Add(part);
                atoms.AddRange(this.FormationAtoms(part));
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
            if (given is null || !(this.Implied(given.Rows, row, use) || this.ProvenWith(given, row, use, comparison)))
            {
                Place(row with { Longer = this.OriginAtUse(row.Longer, use, new(row.Cases.Fixed)), Shorter = this.OriginAtUse(row.Shorter, use, new(row.Cases.Fixed)) });
            }
        }

        if (requirement is not null)
        {
            this.TakenEvidence(at).ForEach(x => Place(x)); // What is placed is asked too.
        }

        return grows ? [] : rows;

        void Place(in OriginRelation row)
        {
            if ((UnboundAtom(row.Longer) ?? UnboundAtom(row.Shorter)) is not null)
            {
                return;
            }

            var perCall = requirement is null && (QuantifiedBy(row.Longer, null) || QuantifiedBy(row.Shorter, null));
            bool? its = perCall ? false : owner is not DeclarationContainerKoto ? !this.OverFamily(row.Longer, row.Shorter) :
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
        if (this.publishesConditions == true && signature is not FunctionKoto { IsSpecialization: true })
        {
            var saved = this.EnterBody(ExecutableBody.Declarations);
            this.StateEvidence(signature);
            this.StateProjections(signature);
            this.formingBody = saved;
        }
    }

    // SPEC 8.13.2 (DECISIONS Q135): what the conformances need that the Types of a specialization's header and its inherited Constraints use is no premise there. The callers of the original
    // read that one's contract alone, whose Type arguments may hide it, so the header owes it as a use, at its Type arguments (ExtractOriginPremises), and states nothing.
    private void OweConditions(FunctionKoto header)
    {
        if (this.publishesConditions != true)
        {
            return;
        }

        var saved = this.EnterBody(ExecutableBody.Declarations);
        var (entry, scope) = (this.specializations[header], this.ConstraintScope(header));
        var use = header.GenericArguments[0]; // One for all; a record stands at the one that it is about (OwedAt).
        this.originStateVersion++; // From here on the header has its original, by which its premises are read.
        this.AddSignatureParts(header, use);
        foreach (var argument in entry.Arguments)
        {
            this.AddEvidenceParts(null, header, use, argument);
        }

        this.OweParts();
        this.OweMemberEvidence(entry.Original, Restated(entry), null, scope, use);
        this.StateProjections(header);
        this.formingBody = saved;
    }

    // SPEC 15.6.1 "A definition may assume that the Types of its signature ... are well-formed", 8.6.1 "A declaration that publishes these
    // obligations publishes their conjunction", 8.9.2 (O-829 (D); B's ruling of 12-19): what the conformances that the Types of `signature` use as
    // evidence need (its inputs, the result it assumes, for a constructor the Type it constructs, the Types its where clause names), the paths chosen once, by its own premises, as clauses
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

        this.AddSignatureParts(signature, signature);
        this.StateParts();
    }

    // What `signature` will state so (StateEvidence, StateProjections), read while the columns are.
    private List<OriginRelation> SignatureEvidence(Koto signature)
    {
        this.AddSignatureParts(signature, signature);
        foreach (var projection in this.writtenProjections.Where(x => ReferenceEquals(x.Signature, signature) && StatesPremise(x)).ToList())
        {
            this.AddProjectionParts(projection, null, signature, signature);
        }

        return this.evidenceParts.Count == 0 ? [] : this.PartRows(this.PartUse(null, signature, null), [.. this.evidenceParts], []);
    }

    private void AddSignatureParts(Koto signature, Koto use)
    {
        this.evidenceParts.Clear();
        for (var i = 0; i < InputCount(signature); i++)
        {
            this.AddEvidenceParts(null, signature, use, this.BoundInputType(signature, i));
        }

        this.AddEvidenceParts(null, signature, use, signature is FunctionKoto { IsConstructor: true } constructor ? this.ResultPattern(constructor) : AssumedResult(signature));
        if (this.scopes.GetValueOrDefault(signature)?.Constraints is { } clauses)
        {
            foreach (var fact in clauses.DirectFacts)
            {
                if (WhereType(fact) is { } named)
                {
                    this.AddEvidenceParts(null, signature, use, clauses.Stated(named)); // Each use proves them (RequireWhereTypes).
                }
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

    // What the parts of one use (evidenceParts), which no contract states, use there: owed at once after the publication, held for it before.
    private void OweParts()
    {
        foreach (var (_, _, use, part, proven, _, _) in this.evidenceParts.ToArray()) // An owe may state another signature, whose parts take the list (StateEvidence).
        {
            var at = new EvidenceUse(this.ConstraintScope(use), use);
            if (this.publishesConditions is null)
            {
                this.HoldEvidence(proven, proven is null ? part : null, at);
            }
            else
            {
                this.OweHeld(proven, proven is null ? part : null, at);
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
        foreach (var part in new WellFormedPremises(this, type, default, type, null, WellFormedSubject.Types, null, use, default).Parts)
        {
            if (part.StoresOrigin && part.Symbol?.Declaration is DeclarationContainerKoto && this.SlotsBound(part))
            {
                this.evidencedParts.Add(part);
            }
        }

        return this.evidencedParts;
    }

    // What forming each part of `type` proves (AddFormationAtoms), in a list of the caller's until the next call.
    private List<BoundConstraint> FormationAtoms(BoundType type, Koto use)
    {
        this.formationAtoms.Clear();
        foreach (var part in this.EvidencedParts(type, use))
        {
            this.AddFormationAtoms(this.formationAtoms, part);
        }

        return this.formationAtoms;
    }

    // SPEC 8.3.2, 8.6.1, 15.6.4 step 1: the propositions that `call` proves of `type`, the Type that it opened for its receiver (OpenOccurrence), in a list of the caller's until the next call: those of the
    // formation of the parts of `type`, of `member` with its block, and the premises of the paths of `conformance`, whose requirement an operator calls. An Origin relation is a row of the call and none of them.
    private List<BoundConstraint> OpenedPropositions(BoundType type, Koto call, BindingSymbol? member, BoundConformance? conformance)
    {
        var (at, atoms) = (new EvidenceUse(this.RelationScope(call, default)!, call, Given: true), this.FormationAtoms(type, call));
        if (member is not null)
        {
            foreach (var atom in this.MemberAtoms(member, OccurrenceOf(type, [BoundOrigin.Static]), type, at.Scope))
            {
                atoms.Add(atom);
            }
        }

        for (var i = 0; conformance is not null && i < this.impls.PathsOf(conformance).Count; i++)
        {
            if (this.impls.PathsOf(conformance)[i] is var path && (path.Premises is not null || path.InheritedFrom is not null))
            {
                if (this.PathConditions(path, type, at) is { } conditions)
                {
                    atoms.AddRange(conditions.Premises);
                }
            }
        }

        return atoms;
    }

    // SPEC 8.3.2, 8.6.1, 15.6.4 step 1 (the owner's O-1285): the regions of `call` that it may not choose apart from its receiver: each that one of `propositions` names which is not Proven, as rows
    // of unprovenRows after those there; the number of them. It is asked before the call relates or gives a region (OpensFreely), so what is Proven holds for every choice of them, and nothing is said of how. The Origin part
    // of a Callable is given here (openingCall) and judged with the call's own rows, as every proposition is once more (RequireCallVerdicts).
    private int UnprovenRegions(List<BoundConstraint> propositions, Koto call)
    {
        if (propositions.Count == 0)
        {
            return 0;
        }

        // A question of its own: it publishes nothing and leaves what the judgment in progress read as it is (BeginSelectionQuery), and a limit that it reaches is held as a trial's is.
        var (scope, start) = (this.RelationScope(call, default)!, this.unprovenRows.Count);
        var (query, reads, unbounded, enclosing) = (this.BeginSelectionQuery(), this.ScopeReads, this.readsUnboundedRegion, this.openingCall);
        this.candidateTrials++;
        this.openingCall = call;
        try
        {
            foreach (var proposition in propositions)
            {
                var asked = this.ContractConstraint(proposition, scope, self: null);
                if (this.ProveConstraint(asked, scope, QuerySite.Nested) != ConstraintProof.Proven)
                {
                    AddNamed(asked, proposition);
                }
            }

            return this.unprovenRows.Count - start;
        }
        finally
        {
            this.candidateTrials--;
            this.EndSelectionQuery(query);
            (this.ScopeReads, this.readsUnboundedRegion, this.openingCall) = (reads, unbounded, enclosing);
        }

        void AddNamed(BoundConstraint atom, BoundConstraint proposition)
        {
            foreach (var operand in (ReadOnlySpan<BoundConstraint?>)[atom.Left, atom.Right])
            {
                if (operand is not null)
                {
                    AddNamed(operand, proposition);
                }
            }

            foreach (var named in (ReadOnlySpan<BoundType?>)[atom.Subject, atom.RequiredType, atom.Contract?.Type])
            {
                foreach (var origin in this.NamedOrigins(named))
                {
                    if (origin.Kind == OriginKind.Inference && ReferenceEquals(origin.Binder, call))
                    {
                        this.unprovenRows.Add((origin, this.unprovenRows.Count, proposition));
                    }
                }
            }
        }
    }

    // The atoms that a use of `member` proves (MemberAtomWalk), at its declaring Type.
    private MemberAtomWalk MemberAtoms(BindingSymbol member, in CallSubstitution substitution, BoundType? declaringType, BindingScope scope)
        => new(this, member, substitution, declaringType, scope);

    private void OweMemberEvidence(BindingSymbol member, in CallSubstitution substitution, BoundType? declaringType, BindingScope scope, Koto use)
    {
        // Where no path publishes a condition, a use owes and supplies nothing but by one of the member's own that relates Origins or hands on a callable.
        if (this.publishesConditions != false || this.RelatesOrigins(member))
        {
            foreach (var atom in this.MemberAtoms(member, substitution, declaringType, scope))
            {
                this.OweEvidence(atom, scope, use);
            }

            // A constructor's Constraints are those of the Type that it constructs.
            if (member.Declaration is FunctionKoto { IsConstructor: true })
            {
                foreach (var atom in new FormationAtomWalk(this, declaringType!))
                {
                    this.OweEvidence(this.ContractConstraint(atom, scope, null), scope, use);
                }
            }
        }

        // SPEC 15.6.4 ("the relations of the declarations around the callee"; PLAN G3188): its body assumes the clauses of its Containers too. The formation of `declaringType` owes
        // their evidence; whoever calls into it supplies what they hand on.
        if (this.formingBody.IsBody && declaringType?.Symbol?.Declaration is DeclarationContainerKoto container && this.ContainersLead(container))
        {
            foreach (var clause in new FormationAtomWalk(this, declaringType))
            {
                if (this.MayLead(clause))
                {
                    this.TakeEvidence(this.ContractConstraint(clause, scope, null), new(scope, use, Hands: true));
                }
            }
        }
    }

    // Whether `type` names, at any depth, an Origin whose recorded relations are followed (FollowedKind).
    private bool NamesRegion(BoundType type) => Array.Exists(this.SummaryOf(type).Nodes, FollowedKind);

    // SPEC 15.6.4 step 3, 10.8 (the owner's O-983; DECISIONS R7-M390): the conditions of the conformances that the formation of `occurrence`, the Type whose member `call` selected, uses, where the call opened that Type
    // for its receiver (OpenOccurrence), and what a Callable condition of a path or of an `or` needs (CallableRows). They bound no Origin of a Type argument, so the call owes them against its fixed solution, as those of its
    // own clauses. A Type that keeps the receiver's Origins owes no condition, since whoever formed it did, but its clauses at those Origins (LeaveFormation), which the call proves again (StepFiveConjunction).
    private void OweOccurrence(BoundType? occurrence, Koto call)
    {
        if (occurrence is null || !this.NamesRegion(occurrence))
        {
            return;
        }

        if (this.publishesConditions != false && this.HasOpenOriginOf(occurrence, call))
        {
            var at = new EvidenceUse(this.RelationScope(call, default)!, call, Supplies: this.formingBody.IsBody);
            foreach (var part in (BoundType[])[.. this.EvidencedParts(occurrence, call)])
            {
                this.FormEvidence(this.OwedEvidence(part, at) ?? [], call, stated: false);
            }
        }
        else
        {
            this.LeaveFormations(occurrence, call);
        }
    }

    // SPEC 15.6.4 step 3, 15.6.1, 15.3.6: what the clauses of `occurrence`, the Type that `call` opened for its receiver, relate (CallableRows, OwePlaces): relations between the call's regions, which bound
    // them, so they are formed before the call fixes its regions. What a path's condition or one alternative of an `or` needs bounds none (OweOccurrence), and the selected member's own are owed with its other conditions (OweMemberEvidence).
    private void BoundOccurrence(BoundType? occurrence, BindingScope scope, Koto call)
    {
        if (occurrence is null || !this.HasOpenOriginOf(occurrence, call))
        {
            return;
        }

        var at = new EvidenceUse(scope, OutsideInputs(call), Supplies: this.formingBody.IsBody);
        foreach (var atom in this.FormationAtoms(occurrence, call))
        {
            var clause = this.ContractConstraint(atom, scope, self: null);
            this.OwePlaces(clause, at);
            this.FormCallable(clause, at);
        }
    }

    // SPEC 15.6.4 step 3 (the owner's O-1201): of the conditions of the conformance `self is contract`, by which `call` calls its requirement at the Type that it opened
    // (OpenOccurrence), those that bound an own slot of that Type. It is an Origin of the callee's signature there, as in a method's, whose clauses state them
    // (StateEvidence), so they are rows of the call before it fixes its regions. The call owes every condition against its fixed solution (OweEvidence).
    private void BoundOwnSlots(BoundType self, BindingSymbol contract, BindingScope scope, Koto call)
    {
        if (this.publishesConditions == true && this.HasOpenOriginOf(self, call))
        {
            var rows = this.EvidenceOf([this.Proposition(self, contract)], new(scope, OutsideInputs(call), Late: this.formingBody.IsBody));
            for (var i = rows.Count - 1; i >= 0; i--)
            {
                if (!HoldsOpenFrom(rows[i].Shorter, call) || OpenedInArgument(rows[i].Shorter, self, call))
                {
                    rows.RemoveAt(i);
                }
            }

            this.FormEvidence(rows, call, stated: false);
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
    // left open owes where it is bound (StatesClauses), and the conditions of the conformances that its formation uses as evidence. A constructor's
    // call (not `stated`) owes these as any call: what its signature states, with its clauses (StateEvidence), and those of its Constraints (OweMemberEvidence).
    // But for the rule Evidence, only what its declaration publishes of itself is among the latter, not what the conformances need by which its arguments are formed (AddHeaderPremises).
    private ClauseCursor GivenClauses(BoundType type, Koto use, in CallableInstance comparison, OriginPremiseRules except = default)
        => ClausesOf(type) with { Evidence = except.Contains(OriginPremiseRule.Evidence) ? this.PublishedEvidence(type, use, comparison) : this.GivenEvidence(type, use, comparison) };

    private List<OriginRelation> PublishedEvidence(BoundType type, Koto use, in CallableInstance comparison)
    {
        List<OriginRelation> rows = [];
        if (type is { StoresOrigin: true, Symbol.Declaration: DeclarationContainerKoto })
        {
            this.AddStatedEvidence(rows, type, new(this.RelationScope(use, comparison)!, use, comparison, Given: true));
        }

        return rows;
    }

    private ClauseCursor OwedClauses(BoundType type, Koto use, bool stated)
    {
        if (type.FormsClause && !this.NamesOpenSlot(type))
        {
            this.LeaveFormation(type, use); // Else the declaration does, once it has fixed the slot (BindVariable).
        }

        return (this.StatesClauses(type) ? ClausesOf(type) : default) with { Evidence = stated ? this.OwedEvidence(type, new(this.RelationScope(use, default)!, use, Stated: true)) : null };
    }

    // SPEC 8.2.3, 15.3.6, 15.6.1: a body that forms `type` at `use`, or uses a member of it, owes its clauses as a call owes its own: what each needs over a region of the body is a row of that body
    // (TakeEvidence), by which its proof holds (NotOwed, LeftToBody).
    private void LeaveFormation(BoundType type, Koto use)
    {
        if (type is not { FormsClause: true, Symbol.Declaration: DeclarationContainerKoto } || !this.formingBody.IsBody || !this.SlotsBound(type) || AssumesFormation(use))
        {
            return;
        }

        var scope = this.RelationScope(use, default)!;
        foreach (var clause in new FormationAtomWalk(this, type))
        {
            if (this.RelatesOrigins(clause) || this.MayLead(clause))
            {
                this.TakeEvidence(this.ContractConstraint(clause, scope, null), new(scope, use, TypeStands: true));
            }
        }
    }

    // LeaveFormation of each part of a Type that a call gives, a binding takes or a use finds. No walk of its relations (FormResultPremises, FormInferredType) meets each part: one leaves out what a slot of
    // the callee's result stands for, the other a Type that relates no Origin itself.
    private void LeaveFormations(BoundType type, Koto use)
    {
        if (type.FormsClause && this.formingBody.IsBody)
        {
            foreach (var part in new WellFormedPremises(this, type, default, type, null, WellFormedSubject.Types, null, use, default).Parts)
            {
                this.LeaveFormation(part, use);
            }
        }
    }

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
    // the comparison assumes them, and the requirement's record holds them (AddEvidence). An `or` that the requirement states supplies neither operand (8.3.2), so it gives
    // the implementation nothing, as it gives a body nothing: the record, which holds nothing of one (OwnWay), has all that the comparison assumed (PLAN G3644).
    private List<OriginRelation>? GivenEvidence(BindingSymbol requirement, in CallSubstitution substitution, BindingScope scope, Koto use, in CallableInstance comparison)
    {
        if (this.publishesConditions != true || this.readsGiven)
        {
            return null;
        }

        this.readsGiven = true;
        try
        {
            List<BoundConstraint> atoms = [];
            foreach (var clause in this.MemberAtoms(requirement, substitution, null, scope))
            {
                AddConjuncts(atoms, clause);
            }

            return this.EvidenceOf(atoms.FindAll(static x => x.Kind is not (ConstraintKind.And or ConstraintKind.Or)), new(scope, use, comparison, Given: true));
        }
        finally
        {
            this.readsGiven = false;
        }
    }

    // SPEC 15.6.4, 8.9.2 (the owner's O-1214 (A), O-1258 (A); PLAN G2658, G3501): those of the conformance that proves a callee's Constraint `self is asked`, as its call
    // instantiates it: by the paths that hold at `scope`, which the use that proved it chose from, or, where only its body knows them, by each that it may have chosen. It is
    // proven at the reference that the conformance states and asked at the call's own, at whose places what the conformance's scope proves relates too (PlacedRows). Nothing
    // that only a Type argument of the call joins is among them: `T is Pair<A, B>` at a `Same<V>` that is `Pair<V, V>`, two places at one V, relates neither A nor B.
    // Each relation is one of the conformance's Type, so one that stores no Origin gives none.
    private List<OriginRelation>? GivenEvidence(BoundType self, BoundType asked, BindingScope scope, Koto use, in CallableInstance comparison)
    {
        if (this.publishesConditions is null || this.readsGiven || !self.StoresOrigin)
        {
            return null;
        }

        this.readsGiven = true;
        try
        {
            var view = this.retentionViews.Instantiated;
            asked = this.Seen(asked, view);
            var holds = this.ProveConstraint(Atom(this.KnownConformance(self, asked, view)?.Reference ?? asked), scope, QuerySite.AfterPass) == ConstraintProof.Proven;
            return this.EvidenceOf([Atom(asked)], new(scope, use, comparison, Given: true, Available: holds, PassesLoans: true))?.FindAll(static x => x.Shorter.Kind != OriginKind.Static);
        }
        finally
        {
            this.readsGiven = false;
        }

        BoundConstraint Atom(BoundType reference) => this.Proposition(self, this.BoundContractReference(reference));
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
    // clause, which the publication reads (PublishEvidence). Before the publication they are held for it; Every: a definition's part, whose choice of the paths
    // is published there too (StateEvidence), so the early use owes each path's. A row that the premises there prove in its own cases is none (HoldsInItsCases).
    private List<OriginRelation>? OwedEvidence(BoundType type, in EvidenceUse at)
    {
        if (this.publishesConditions == false || !this.UsesEvidence(type) || AssumesFormation(at.Use))
        {
            return null;
        }

        if (this.publishesConditions is null)
        {
            if (FormationOwner(at.Use) is null && !(at.Use is IsKoto clause && ConformingDeclaration(clause) is not null))
            {
                this.HoldEvidence(null, type, at);
            }

            return null;
        }

        List<OriginRelation> owed = [];
        foreach (var row in this.OwingRows(type, null, at with { Late = this.formingBody.IsBody }))
        {
            if (!this.HoldsInItsCases(row, at.Use, at.Comparison))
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
        var rows = this.EvidenceOf(this.FormationAtoms(formed), at);
        this.AddStatedEvidence(rows, formed, at);
        return rows;
    }

    // SPEC 15.3.4, 15.6.1, 8.6.1: what `inputs`, a Tuple of those of nested signatures (WithInputs), give a part that stands inside these signatures and is read at `at` while the columns form: the evidence that forming each
    // of their Types uses, what each way gives (EvidenceUse.ByEach). It is their own premise, so no condition of the conformance: of what a nested result uses (PartRows) and of what an implementation takes (Take).
    // A column that does not stand is waited for, as for any evidence. The parts are copied: a proof may read another signature, whose parts take the list (SignatureEvidence).
    private PremiseEvidence InputEvidence(BoundType inputs, in EvidenceUse at)
    {
        var given = new PremiseEvidence([]);
        foreach (var input in this.EvidencedParts(inputs, at.Use).ToList())
        {
            Join(given.Rows, this.FormationEvidence(input, at with { Given = true }));
        }

        given.Rows.RemoveAll(static x => x.Cases.Fixed == BorrowPattern.All); // Given in no case (RequiredCondition).
        return given;
    }

    // The atoms that forming `formed` proves: the clauses of its Containers.
    private List<BoundConstraint> FormationAtoms(BoundType formed)
    {
        List<BoundConstraint> atoms = [];
        this.AddFormationAtoms(atoms, formed);
        return atoms;
    }

    private void AddFormationAtoms(List<BoundConstraint> atoms, BoundType formed)
    {
        foreach (var atom in new FormationAtomWalk(this, formed))
        {
            atoms.Add(atom);
        }
    }

    // Whether a use reads the clause `atom` of a formed Type for what it supplies: before the publication any may lead to a callable.
    private bool MayLead(BoundConstraint atom) => this.publishesConditions is null || this.Leads(atom);

    // What the formation of `formed` proves, which the bodies of its declaration assume, and which may lead to a callable, as `scope` reads it.
    private List<BoundConstraint> LeadingClauses(BoundType formed, BindingScope scope)
    {
        var clauses = this.FormationAtoms(formed);
        clauses.RemoveAll(x => !this.MayLead(x));
        return clauses.ConvertAll(x => this.ContractConstraint(x, scope, null));
    }

    // Of the reading of a supply, those of `formed` (evidenceGivers).
    private void GiveClauses(BoundType formed, in EvidenceUse at)
    {
        if (at.Hands)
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
            foreach (var row in this.RelationsAt(formed, this.Standing(new(Formed: formed.Symbol), stated.FormationEvidence, at), at))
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
            this.TakeEvidence(constraint, at);
        }
        else if (formed is not null)
        {
            this.FormEvidence(this.OwedEvidence(formed, at) ?? [], at.Use, at.Stated);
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

    private void OweEvidence(BoundConstraint constraint, BindingScope scope, Koto use, in CallableInstance comparison = default)
        => this.TakeEvidence(constraint, new(scope, use, comparison));

    // Of a use by `constraint`, what it owes and what its evidence hands on. Before the publication it is held, but for what `constraint` itself owes and hands on: that rests
    // on no column, and the publication may follow the reading of its regions.
    private void TakeEvidence(BoundConstraint constraint, in EvidenceUse taken)
    {
        var at = taken with { Use = OutsideInputs(taken.Use), Late = this.formingBody.IsBody, Supplies = this.formingBody.IsBody && !taken.Hands };
        if (at.Supplies)
        {
            this.OwePlaces(constraint, at);
        }

        if (this.publishesConditions == true || (this.publishesConditions == false && constraint.Kind != ConstraintKind.Callable && this.NamesCallable(constraint)))
        {
            this.FormEvidence(this.OwingRows(null, constraint, at), taken.Use, at.TypeStands);
            return;
        }

        if (this.publishesConditions is null)
        {
            this.HoldEvidence(constraint, null, taken);
        }

        this.FormCallable(constraint, at);
    }

    // What `constraint` alone asks of a use in a body and hands on there, whatever publishes: the rows of a Callable condition (CallableRows), formed at once, and its supply (AddHandedBy).
    private void FormCallable(BoundConstraint constraint, in EvidenceUse at)
    {
        if (at.Supplies)
        {
            this.FormEvidence(this.CallableRows(constraint, at, this.statedCallableRows), at.Use, at.TypeStands);
            this.statedCallableRows.Clear();
        }

        if (!at.TypeStands)
        {
            var start = this.comparisonRows.Count;
            this.AddHandedBy(constraint, at);
            this.RecordHanded(start);
        }
    }

    // The rows that a use owes of the formation of `formed`, or else of the evidence for `constraint`. One whose paths leave different ones by what is open, or that owes a Callable of one of several, is kept for
    // the Final check (undecidedUses), but for a trial's, which owes nothing; what a relation of any of them may supply (SPEC 15.8.2) it supplies here, since the Type
    // that a nested body publishes reads it (RecordSupply).
    private List<OriginRelation> OwingRows(BoundType? formed, BoundConstraint? constraint, in EvidenceUse at)
    {
        var (enclosing, open) = (this.evidenceAwaits, this.openRows);
        (this.evidenceAwaits, this.openRows) = ([], []);
        var rows = formed is null ? this.EvidenceOf([constraint!], at) : this.FormationEvidence(formed, at);
        var undecided = this.evidenceAwaits.Remove(new(Undecided: true)) && !at.TypeStands;
        rows = at.TypeStands ? rows.FindAll(static x => x.Compared) : rows;
        if (this.RecordsFacts && (undecided || rows.Exists(static x => x is { Compared: true, OnOpenPath: true })))
        {
            this.undecidedUses.Add((formed, constraint, at with { Late = false, Supplies = false, Closed = this.formingBody }, rows));
            for (var i = 0; undecided && i < this.openRows.Count && !at.Stated; i++)
            {
                this.FormBodyRelation(EvidenceRow(this.openRows[i], at.Use) with { SupplyOnly = true });
            }
        }

        enclosing.UnionWith(this.evidenceAwaits);
        (this.evidenceAwaits, this.openRows) = (enclosing, open);
        return rows;
    }

    // SPEC 8.9.2, 15.2.3 (PLAN G3923, G3921): whether a use whose regions have closed, which owes `owed` of the formation of `formed` or else of `constraint`, has a way by a Callable that does not hold there, while without
    // that way its evidence is proven and all that it owes holds; null where no row fails. Which way a region's candidate has to serve is chosen before one is known to hold, so such a use is at a limit; otherwise the rows that fail are the body's judge's.
    private bool? RestsOnAnother(BoundType? formed, BoundConstraint? constraint, in EvidenceUse at, List<OriginRelation> owed)
    {
        var (use, scope) = (at.Use, at.Scope);
        var failed = owed.FindAll(row => !Holds(row));
        if (failed.Count == 0 || failed.Exists(static row => row is not { Compared: true, OnOpenPath: true }))
        {
            return failed.Count == 0 ? null : false;
        }

        var left = failed.ConvertAll(row => this.Stamped(EvidenceRow(row, use))).ConvertAll(static row => (row.Body, row.Longer!, row.Shorter!, row.Cases)).Distinct()
            .Where(this.callableRows.ContainsKey).Select(key => (Key: key, Row: this.callableRows[key])).ToList();
        left.ForEach(x => this.callableRows.Remove(x.Key));
        var stands = this.Open((formed is null ? [constraint!] : this.FormationAtoms(formed)).ConvertAll(atom => this.ContractConstraint(atom, scope, self: null)), at).Count == 0 &&
            this.OwingRows(formed, constraint, at).TrueForAll(Holds);
        left.ForEach(x => this.callableRows.Add(x.Key, x.Row));
        return stands;

        // As the body's judge reads it: a closed region at the shorter end is its candidate (SPEC 15.6.5).
        bool Holds(OriginRelation row) => Outlives(row.Longer, row.Shorter, row.Cases) && (!row.Equality || Outlives(row.Shorter, row.Longer, row.Cases));

        bool Outlives(BoundOrigin longer, BoundOrigin shorter, RegionCases cases) => this.JudgeOriginObligation(
            new(BindingObligationKind.OriginOutlives, use, BindingDeadline.BodyOrigins, null, longer, this.PresentMeet(this.LocalRegionSources(shorter), this.RegionBody(shorter), cases.Fixed) ?? shorter) { Body = this.formingBody, Cases = cases }, out _) == OriginJudgment.Proven;
    }

    // The rows of `atoms`, each once: one walk, apart from one in progress whose proof formed a Type or compared a callable.
    private List<OriginRelation> EvidenceOf(List<BoundConstraint> atoms, in EvidenceUse at)
    {
        Debug.Assert(at.Scope is not { ReadsNoOrigin: true }, "Evidence is owed and assumed at the use's Origins: the selected candidate has left the view (LeaveView; InternalInvariant).");
        List<OriginRelation> rows = [];
        if (atoms.Count == 0)
        {
            return rows;
        }

        var enclosing = (this.evidenceRows, this.evidenceSupplies, this.evidenceGivers, this.evidenceAwaits);
        (this.evidenceRows, this.evidenceSupplies, this.evidenceGivers, this.evidenceAwaits) = (new(), new(), [], []);
        this.evidenceWalks++;
        try
        {
            if (!at.Hands)
            {
                this.JoinEvidence(rows, atoms, at);
            }

            if (at.Hands || (at.Supplies && !at.TypeStands))
            {
                this.Supply(atoms, at with { Supplies = false, Hands = true });
            }

            return rows;
        }
        finally
        {
            this.evidenceWalks--;
            this.EndProofs();
            enclosing.evidenceAwaits.UnionWith(this.evidenceAwaits.Where(x => x.Undecided || this.evidenceForming.Contains(x)));
            (this.evidenceRows, this.evidenceSupplies, this.evidenceGivers, this.evidenceAwaits) = enclosing;
        }
    }

    private void JoinEvidence(List<OriginRelation> rows, List<BoundConstraint> atoms, in EvidenceUse at)
    {
        foreach (var atom in atoms)
        {
            Join(rows, this.EvidenceRows(this.ContractConstraint(atom, at.Scope, self: null), at));
        }
    }

    private void FormEvidence(List<OriginRelation> rows, Koto use, bool stated)
    {
        foreach (var row in rows)
        {
            var formed = EvidenceRow(row, use) with { Stated = stated };
            if (!row.Compared)
            {
                this.FormBodyRelation(formed);
                continue;
            }

            this.AddObligation(formed);
            formed = this.Stamped(formed);
            this.callableRows[(formed.Body, formed.Longer!, formed.Shorter!, formed.Cases)] = new(formed);
        }
    }

    // A conjunction has both operands' rows, a disjunction what its alternatives leave (AlternativeRows); an identity has none, a Callable one leaves its own rows where the use supplies (CallableRows), and a
    // negation has none here: that of a conjunction of negations is an `or` whose rows nobody owes yet (PLAN G3637). Of a premise that passes Loans, what it relates by itself too (OwnRows).
    private List<OriginRelation> EvidenceRows(BoundConstraint constraint, in EvidenceUse at)
    {
        if (at.Hands && constraint.Kind is ConstraintKind.Callable or ConstraintKind.TypeIdentity or ConstraintKind.Contract && this.NamesCallable(constraint))
        {
            this.evidenceGivers.Add(new(constraint));
        }

        return constraint switch
        {
            { Kind: ConstraintKind.Callable } when at.Supplies => this.CallableRows(constraint, at, []),
            { Kind: ConstraintKind.And, Left: { } left, Right: { } right } => [.. this.EvidenceRows(left, at), .. this.EvidenceRows(right, at)],
            { Kind: ConstraintKind.Or } when !at.Hands => this.AlternativeRows(constraint, at),
            { Kind: ConstraintKind.Contract, Subject: { } subject, Contract: { } contract } when at.PassesLoans => [.. this.OwnRows(constraint, at), .. this.EvidenceRows(subject, contract, at)],
            { Kind: ConstraintKind.Contract, Subject: { } subject, Contract: { } contract } => this.EvidenceRows(subject, contract, at),
            _ => at.PassesLoans ? this.OwnRows(constraint, at) : [],
        };
    }

    // SPEC 15.6.4, 8.2.3, 15.2.3 (the owner's O-1258 (A); PLAN G3135): what one premise that passes Loans, no `and` or `or`, relates by itself beside its evidence: an identity makes the Origins
    // at each same place one, and what is Owned stores Origins that outlive `static`.
    private List<OriginRelation> OwnRows(BoundConstraint constraint, in EvidenceUse at)
    {
        var (rows, use) = (new List<OriginRelation>(), at.Use);
        if (constraint.Subject is { } subject && RequiredBy(constraint) is { } required)
        {
            rows.AddRange(this.AbstractNames(constraint.Kind, subject, required, this.retentionViews.Instantiated).SelectMany(x => AssumedRows(x, use)));
        }

        rows.AddRange(constraint switch
        {
            { Kind: ConstraintKind.And, Left: { } left, Right: { } right } => [.. this.OwnRows(left, at), .. this.OwnRows(right, at)],
            { Kind: ConstraintKind.Contract, Contract.Contract.ImpliesOwned: true } => this.OwnedRows(constraint.Subject!, at),
            { Kind: ConstraintKind.TypeIdentity } => this.IdentityRows(constraint.Subject!, constraint.RequiredType!, use),
            { Kind: ConstraintKind.Callable } => this.AssumedRows(constraint, use),
            _ => [], // A Contract has its evidence besides (EvidenceRows). An `or` and a `not` supply no body anything (SPEC 8.3.2), and of a pair's binder a condition tells the case, whose Origins are names of the pair.
        });
        return rows;
    }

    private List<OriginRelation> IdentityRows(BoundType subject, BoundType required, Koto use)
        => subject.IsAbstractType || required.IsAbstractType ? AssumedRows(this.PremiseNames(subject, required, identity: true), use) : ConformanceArguments(this.Seen(subject, this.retentionViews.Instantiated), this.Seen(required, this.retentionViews.Instantiated))
            .ConvertAll(x => new OriginRelation(x.Reference, x.Conformance, true, use, RegionCases.Every, OriginPremiseRule.Evidence));

    // Each Origin that `subject` stores, in the signature of a callable too, but for those that a call chooses.
    private List<OriginRelation> OwnedRows(BoundType subject, in EvidenceUse at)
    {
        List<OriginRelation> rows = [];
        var scope = new UseScope(at.Use);
        foreach (var stored in new StoredOrigins(this, subject, ref scope, at.Comparison))
        {
            if (stored is { Origin: { Kind: not OriginKind.Static, IsPerCall: false } origin })
            {
                rows.Add(new(origin, BoundOrigin.Static, false, at.Use, RegionCases.Every, OriginPremiseRule.Evidence));
            }
        }

        return rows;
    }

    // SPEC 8.3.2, 8.6.1, 8.9.2 (PLAN G3160): the operands of an `or` are the ways to it as the paths of a conformance are (PathsLeave, AddWays), each with what its own evidence
    // leaves: each that is Proven at `at`, which a question that passes Loans asks at the places set apart, at a late use an Unknown one too, which is open; of what each way gives (EvidenceUse.ByEach) each that is not Refuted there, an
    // Unknown one included, by a question that judges nothing, as a path's (Unavailable). One without a relation frees the others, or gives nothing. A premise that states the `or` is one to a use, which its caller has made (Supply).
    private List<OriginRelation> AlternativeRows(BoundConstraint constraint, in EvidenceUse at)
    {
        var (rows, awaits) = (new List<OriginRelation>(), this.evidenceAwaits);
        List<(List<OriginRelation> Rows, HashSet<EvidenceRest> Awaits, HashSet<BoundConstraint>? Open)> ways = [];
        List<BoundConstraint> alternatives = [constraint];
        for (var i = 0; i < alternatives.Count; i++)
        {
            if (alternatives[i] is { Kind: ConstraintKind.Or, Left: { } left, Right: { } right } or)
            {
                if (!at.Given && this.Supply(this.NormalizeProofConstraint(or, at.Scope, out _), at.Scope).Positive)
                {
                    ways.Add(([], [], null));
                }
                else
                {
                    alternatives.AddRange([left, right]);
                }
            }
            else
            {
                var judging = this.JudgingFacts;
                this.evidenceAwaits = [];
                var proof = this.ProveConstraint(alternatives[i], at.Scope, at.ByEach ? QuerySite.Nested : at.Use);
                if (at.ByEach)
                {
                    this.JudgingFacts = judging;
                }

                var leadsBack = this.evidenceAwaits.Count != 0; // Through a denial too, which is Refuted while its circle counts for proven: it frees nothing (Owed).
                if (proof == ConstraintProof.Proven || leadsBack || (at.ByEach && proof != ConstraintProof.Refuted) || (at.Late && proof == ConstraintProof.Unknown))
                {
                    ways.Add((this.EvidenceRows(alternatives[i], at), this.evidenceAwaits, at.ByEach || leadsBack || proof == ConstraintProof.Proven ? null : [alternatives[i]]));
                }
            }
        }

        this.evidenceAwaits = awaits;
        this.AddWays(rows, ways, open: false, at);
        return rows;
    }

    // SPEC 15.6.1: what a use in a body needs for a Callable condition, of a conjunction each such operand, whose subject's comparison with the required signature is read once more with a sink:
    // where it holds, each relation that it leaves over a region of the body. Formed (FormEvidence), it is a row of the body, which A5 judges, and the condition's proof reads it so (callableRows).
    // What the condition supplies is AddHandedBy's answer.
    private List<OriginRelation> CallableRows(BoundConstraint constraint, in EvidenceUse at, List<OriginRelation> rows)
    {
        if (constraint is { Kind: ConstraintKind.And, Left: { } left, Right: { } right })
        {
            return this.CallableRows(right, at, this.CallableRows(left, at, rows));
        }

        var start = this.comparisonRows.Count;
        var holds = this.LeavesCallable(constraint, at.Scope, at.Use);
        for (var i = start; holds && i < this.comparisonRows.Count; i++)
        {
            var row = this.comparisonRows[i];
            if (!row.SupplyOnly)
            {
                rows.Add(new(row.Longer!, row.Shorter!, false, row.Clause ?? at.Use, row.Cases) { Compared = true, WellFormed = row.WellFormed });
            }
        }

        this.DropComparisonRows(start);
        return rows;
    }

    // SPEC 15.8.2 ("a callable that either calls, hands on or converts may supply, a callable by its contract"), 15.6.4: what a body that assumes `condition` may store by it
    // alone, each relation as it is read at the use. Of a Callable one, all that the comparison of its subject with the required signature relates, since the body may call the subject: a row of the use's
    // body too, which it proves no more than that row's own supply does (AddObligation). Of any other, what each Function Type that it names relates (AddHanded): the body has a value of it from whoever proves
    // the condition.
    private void AddHandedBy(BoundConstraint condition, in EvidenceUse at)
    {
        var use = at.Use;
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
        else if (condition.Kind == ConstraintKind.Callable)
        {
            _ = this.LeavesCallable(condition, at.Scope, use);
        }
    }

    // SPEC 15.6.1: the comparison of the Callable condition `constraint` at a use in the body being formed: whether it holds, each relation over a region of that body that it
    // leaves to it (LeavesBodyRows) and what it supplies appended to comparisonRows. The use that owes the condition forms them (CallableRows); its proof, which forms none,
    // asks whether the use did (LeftToBody). An abstract callable is compared by the one signature that the premises of `scope` state of it, where its
    // receiver serves (SPEC 8.10); none is read for a condition without an Origin. One that names no such region and supplies nothing is not asked: its proof stands alone.
    private bool LeavesCallable(BoundConstraint constraint, BindingScope scope, Koto use)
    {
        if (constraint is not { Kind: ConstraintKind.Callable, Subject: { } held, RequiredType: { } required } || !this.formingBody.IsBody)
        {
            return false;
        }

        var subject = this.MemberOf(held, scope, out _, out _);
        var receiver = MinimumReceiver(subject);
        if (subject.IsAbstractType
            ? !required.CarriesOrigin || !this.TryCallable(subject, scope, out subject, out receiver, out var several, out _) || several || !CallableReceiverFits(receiver, constraint.Mask)
            : subject.Kind is not (BoundTypeKind.Function or BoundTypeKind.FunctionItem or BoundTypeKind.Closure))
        {
            return false;
        }

        return (this.NamesRegion(subject) || this.NamesRegion(required) || this.Supplies(required, this.comparisonRows, receiver)) &&
            (subject.Kind == BoundTypeKind.Function ? new RelationWalk(this, this, use, OriginPart.Judged).Compare(new(subject), this.ContractComparison(required, use, this.comparisonRows, receiver))
                : this.DefinitionContractFits(subject, required, use, this.comparisonRows).Proof == ConstraintProof.Proven);
    }

    // Whether the Callable condition `constraint`, not proven from the premises of `scope`, holds in its body by the rows that a use of it left there (CallableRows): each
    // relation that its comparison leaves is one that still stands, so that A5 judges it.
    private bool LeftToBody(BoundConstraint constraint, BindingScope scope)
    {
        if (this.callableRows.Count == 0 || scope.Body is not { IsBody: true } body)
        {
            return false;
        }

        var (start, saved) = (this.comparisonRows.Count, this.EnterBody(body));
        try
        {
            var holds = this.LeavesCallable(constraint, scope, JudgedAt(scope));
            for (var i = start; holds && i < this.comparisonRows.Count; i++)
            {
                var row = this.Stamped(this.comparisonRows[i]);
                holds = row.SupplyOnly || (this.callableRows.TryGetValue((row.Body, row.Longer!, row.Shorter!, row.Cases), out var left) && this.obligationSet.Contains(left));
            }

            return holds;
        }
        finally
        {
            this.DropComparisonRows(start);
            this.formingBody = saved;
        }
    }

    // SPEC 8.2.3, 15.3.6: what a use in a body, or a Type that it forms, owes by an identity or by the arguments of a Contract reference, of a conjunction each such operand: where it holds, each relation over a region of the
    // body that it needs is a row of the body that only checks (BindingObligation.OnlyChecks), which A5 judges, and which proves that condition in the body (owedRows). No way of an `or` or of a path owes one.
    private void OwePlaces(BoundConstraint constraint, in EvidenceUse at)
    {
        if (constraint is { Kind: ConstraintKind.And, Left: { } left, Right: { } right })
        {
            this.OwePlaces(left, at);
            this.OwePlaces(right, at);
            return;
        }

        if (constraint.Kind is not (ConstraintKind.TypeIdentity or ConstraintKind.Contract))
        {
            return;
        }

        Debug.Assert(at.Scope.Body == this.formingBody, "A clause is owed in the body that its scope stands in, where its proof looks for the rows (NotOwed; InternalInvariant; PLAN G4031).");
        constraint = this.NormalizeProofConstraint(constraint, at.Scope, out _);
        var (start, first) = (this.comparisonRows.Count, this.owedKeys.Count);
        var holds = this.LeavesPlaces(constraint, at.Scope, at.Use);
        for (var i = start; holds && i < this.comparisonRows.Count; i++)
        {
            this.AddObligation(this.comparisonRows[i]);
            this.owedKeys.Add(new(this.Stamped(this.comparisonRows[i])));
        }

        if (this.owedKeys.Count > first && !this.LeftInBody(constraint, this.formingBody))
        {
            this.owedRows[(this.formingBody, constraint)] = (first, this.owedKeys.Count - first);
        }

        this.DropComparisonRows(start);
    }

    // Whether the condition `constraint` holds at a use in the body being formed, each relation over a region of that body that it needs appended to comparisonRows: an identity's two Types; and the
    // arguments of a Contract reference, against those of the one conformance that states it but for Origins (KnownConformance: of several references none is selected, 8.2.3), whose own conditions the
    // proof of that reference judges as they stand.
    private bool LeavesPlaces(BoundConstraint constraint, BindingScope scope, Koto use) => this.formingBody.IsBody && constraint switch
    {
        { Kind: ConstraintKind.TypeIdentity, Subject: { } one, RequiredType: { CarriesOrigin: true } other } => this.PlacesAgree(one, other, scope, use),
        { Kind: ConstraintKind.Contract, Subject: { } subject, Contract.Type: { CarriesOrigin: true } asked } => this.KnownConformance(this.OwnerTarget(subject, scope), asked, default) is var (_, stated) &&
            this.PlacesAgree(asked, stated, scope, use) && this.ProveConstraint(this.Proposition(subject, this.BoundContractReference(stated)), scope, QuerySite.Nested) == ConstraintProof.Proven,
        _ => false,
    };

    // SPEC 8.2.3, 15.3.6: whether two Types are one but for the Origins at their places, each of which outlives the other, operand by operand of the longer end and never of the shorter one: by
    // the premises, or by a row of the body where an end, as the use reads it, is or holds a region of the body. Two finite Origins and two raw Borrows agree by the premises alone (DECISIONS Q72).
    private bool PlacesAgree(BoundType one, BoundType other, BindingScope scope, Koto use)
    {
        var (places, met, body) = (this.identityPlaces, this.identityMet, ScopeBody(scope));
        places.Clear();
        met.Clear();
        var holds = ReferenceEquals(this.types.Erase(one), this.types.Erase(other)) && this.OneButForFreeOrigins(one, other, scope) && ConformanceArguments(places, met, one, other);
        for (var i = 0; holds && i < places.Count; i++)
        {
            holds = Leaves(places[i].Reference, places[i].Conformance) && Leaves(places[i].Conformance, places[i].Reference);
        }

        return holds;

        bool Leaves(BoundOrigin longer, BoundOrigin shorter)
        {
            var (holds, unused) = (true, false);
            for (var i = 0; holds && i < AtomCount(longer); i++)
            {
                var atom = AtomAt(longer, i);
                var (from, to) = (this.IdentityEnd(atom, scope.Owner, body, ref unused), this.IdentityEnd(shorter, scope.Owner, body, ref unused));
                if (!this.OriginOutlivesRead(from, to, scope.Owner, ref unused))
                {
                    holds = (InferredIn(from, this.formingBody) || InferredIn(to, this.formingBody)) && this.ClassedIn(atom, this.formingBody) && this.ClassedIn(shorter, this.formingBody) &&
                        !this.CasedAtCall(atom) && !this.CasedAtCall(shorter);
                    this.comparisonRows.Add(new(BindingObligationKind.OriginOutlives, use, BindingDeadline.BodyOrigins, null, atom, shorter) { Cases = RegionCases.Every, OnlyChecks = true });
                }
            }

            return holds;
        }
    }

    // SPEC 8.2.3: what the rows of `body` do not prove of `clause`, asked whole in `scope`, of a conjunction each such operand; null where they prove all. They prove their Constraint and no other's.
    private BoundConstraint? NotOwed(BoundConstraint clause, BindingScope scope, in ExecutableBody body)
    {
        if (body.IsBody && clause is { Kind: ConstraintKind.And, Left: { } left, Right: { } right })
        {
            var (one, other) = (this.NotOwed(left, scope, body), this.NotOwed(right, scope, body));
            return one is null ? other : other is null ? one : this.InternConstraint(new(ConstraintKind.And, left: one, right: other));
        }

        return body.IsBody && this.LeftInBody(this.NormalizeProofConstraint(clause, scope, out _), body) ? null : clause;
    }

    // Whether the rows that the identity or the Contract reference `constraint`, as its proof normalizes it, left in `body` (OwePlaces) all stand still, so that A5 judges them. One may be dropped later, so
    // no answer that rests on them is kept (ReadBodyBinding).
    private bool LeftInBody(BoundConstraint constraint, in ExecutableBody body)
    {
        if (!this.owedRows.TryGetValue((body, constraint), out var left))
        {
            return false;
        }

        foreach (var key in CollectionsMarshal.AsSpan(this.owedKeys).Slice(left.Start, left.Count))
        {
            if (!this.obligationSet.Contains(key))
            {
                return false;
            }
        }

        this.ReadBodyBinding();
        return true;
    }

    // The rows of the evidence of `type is contract` at `at` (AddEvidenceRows), each once. An atom met again while it is walked gives none: what it
    // owes is that walk's, and all that was read with it met again (evidenceMet) is kept for that walk alone.
    private List<OriginRelation> EvidenceRows(BoundType type, BindingSymbol contract, in EvidenceUse at)
    {
        if (at.Given)
        {
            // A given reference keeps all its possible paths, on the same owner target as the proof (SPEC 8.2.3, 15.6.4).
            type = this.OwnerTarget(type, at.Scope);
        }
        else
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

    // By its premise none; by a composed built-in row its parts'; by a declared conformance what the reference supplies, and by the paths of
    // every one that gives it (WaysTo) SPEC 8.9.2's (O-829 (D)): each available path's conditions, its own and those of the evidence for its `when` premises, less the ones that
    // the use's premises prove, joined by the Semantics cases (Owing). No order, trial or comparison of two paths decides. A path that rests on the
    // evidence that it is to give, or on the path being verified, is none (SPEC 8.3.3), and one that rests on a column that does not stand
    // frees nothing (PublishColumns). What a well-formed Type gives (EvidenceUse.Given) where no definition states it (StateEvidence), as a Function
    // Type's input does not, is what every use that formed it owed, also where a premise proves it, since whoever gave the premise owed it: what the
    // conditions of every available path of every conformance that may name the reference prove (Common, WaysTo), since a use may have chosen any; a path that is
    // Refuted there is none (Unavailable). For what a use owes, a way that waits for a column may be left out, since the use then owes more; for what a Type gives it may not: it counts with the rows that it has so far, in a circle with those
    // that are owed whichever ways hold (Standing). So it is for a use until those are known (evidenceStood): a way that is none in the end, or owes more, leaves no less.
    // A path that rests on the evidence itself is none for either (SPEC 8.3.3).
    // SPEC 8.8.2, 8.9.2, 15.2.3, 15.6.1 (PLAN G2794, G2658): a late use whose Constraint is Unknown, by an Origin of the reference or a premise over a region that has not
    // closed, is judged by the Final check. A path whose conditions are Unknown is open. Those that hold wherever one does, by their open conditions, are the available
    // ones there (8.9.2): the Proven ones, and with an open one each that needs no more. The use owes here what each such set leaves, for that it owes however the open
    // paths end; the rest bounds nothing, as it may never be owed, and is judged at the Final check (JudgeOpenUses). Where that check refuses a use without a Proven
    // path, the use owes nothing (BindingObligation.OnOpenPath).
    private void AddEvidenceRows(List<OriginRelation> rows, int depth, BoundType type, BindingSymbol contract, in EvidenceUse at)
    {
        if (contract.Contract is not { } shape || this.DeclarationFailed(contract.Declaration) || (!at.Given && this.Supply(this.Proposition(type, contract), at.Scope).Positive))
        {
            return;
        }

        if (contract.Intrinsic == IntrinsicKind.Copy && !JudgedByDeclaration(type))
        {
            this.AddCopyRows(rows, type, contract, at);
            return;
        }

        if ((at.Given ? ImplTable.Builtin(type, contract) : this.BuiltinConformance(type, contract, at.Scope, at.Use, out _)).Kind == ImplTable.BuiltinKind.Composed)
        {
            for (var i = 0; i < PartCount(type); i++)
            {
                Join(rows, this.EvidenceRows(Part(type, i), contract, at));
            }

            return;
        }

        var selected = type.Symbol is null || at.Given ? null : this.SelectConformance(type, contract.Type!, at.Scope, at.Use, out _);
        var open = selected is null && at.Late;
        var view = at.PassesLoans ? this.retentionViews.Instantiated : default;
        var asked = this.Seen(contract.Type!, view);
        List<(BoundConformance Identity, BoundType Reference)> known = [];
        if (type.Symbol is not null && (open || at.Given))
        {
            var one = this.KnownConformance(type, asked, view, known);
            selected = at.Given ? known.FirstOrDefault().Identity : one?.Identity; // Given, what each of several gives (WaysTo).
            if (open && selected is null && known.Count != 0)
            {
                this.evidenceAwaits.Add(new(Undecided: true)); // Which of several references it is, the Final check knows; what it hands on is not worked out here.
                if (at.Hands && this.RecordsFacts)
                {
                    this.unreadSupplies.Add(at.Use);
                }
            }
        }

        if (selected is not { Invalid: false } identity)
        {
            // No declared conformance: a Type that no declaration states, a per-call callable, whose comparison is its proof, or a Type parameter's atom that
            // PrimitiveInteger or a Wrapping supplies (SPEC 8.7.4, ProveConformance).
            rows.AddRange(at.PassesLoans && type.IsAbstractType ? AssumedRows(this.PremiseNames(type, asked, identity: false), at.Use) : []);
            return;
        }

        // What the reference's own clauses need is in each path's column (AddClauseParts), so a Given reading follows a judged ancestor alone, and so does one for what a use supplies, which
        // reads what they hand on each by itself (Supply). A use follows them too: a column holds less where one of its ways waited for a verification. What it reads without them
        // (evidenceSupplies) it reads again elsewhere (evidenceMet).
        var enclosing = this.evidenceSupplies.GetValueOrDefault(identity, (Depth: int.MaxValue, Height: int.MaxValue));
        var follows = !at.Given && !at.Hands;
        if (follows && type.Height > enclosing.Height)
        {
            follows = false;
            this.evidenceMet.Add(enclosing.Depth);
        }

        if (follows)
        {
            this.evidenceSupplies[identity] = (depth, type.Height);
        }

        List<BoundConstraint> assumed = [];
        foreach (var (premise, ancestor, formed) in new SupplyPremises(this, shape, type, at.Scope))
        {
            if (!formed && (ancestor || follows))
            {
                Join(rows, this.EvidenceRows(premise, at));
            }
            else if (at.Hands && this.Leads(premise))
            {
                this.evidenceGivers.Add(new(premise));
            }
            else if (follows)
            {
                assumed.Add(premise);
            }

            Join(rows, at.PassesLoans ? this.OwnRows(premise, at) : []); // No column has it: it is no condition.
        }

        if (at.Supplies && follows)
        {
            // SPEC 15.6.1, 15.8.2 (PLAN G3093, G3151): the bodies of the conformance assume what forming its reference and its Type proves. The rows of that evidence, and what they wait for, are
            // the formation's and the column's, not this use's, but for a Callable's, since the Type that a slot of the call stands for leaves none by itself (RequireSlotSolutions); an atom met again stays met (evidenceMet).
            assumed.AddRange(this.FormationAtoms(type));
            (var waits, this.evidenceAwaits) = (this.evidenceAwaits, []);
            foreach (var atom in assumed)
            {
                Join(rows, this.EvidenceRows(this.ContractConstraint(atom, at.Scope, self: null), at).FindAll(static x => x.Compared));
            }

            this.evidenceAwaits = waits;
        }

        this.evidenceSupplies[identity] = enclosing;
        this.GiveClauses(contract.Type!, at);

        var awaits = this.evidenceAwaits;
        var members = this.WaysTo(type, contract.Type!, known, at);
        var ways = this.PathsLeave(members, type, asked, at);
        if (ways.Count == 0 && at.Closed.IsBody && !members.Exists(member => this.impls.PathsOf(member).Any(static path => FailedPath(path) is not null)))
        {
            this.RecordPending(this.VerdictUse(at.Use), BindingRequirement.Internal, []); // The Final check accepted the use by one of them.
        }

        this.evidenceAwaits = awaits;
        this.AddWays(rows, ways, open, at);
    }

    // SPEC 8.9.2: adds to `rows`, those of one atom or of one `or`, what `ways`, the paths to it or its alternatives, leave to the reader of `at`, and what that rests on; where
    // all are open, or the atom is (`open`), each row is marked (AddEvidenceRows). What a Callable condition needs (CallableRows) is no condition that its way leaves but what makes
    // the way available: the use owes it, each way's, unless a way is Proven that needs nothing, with nothing left open (Undecided: no row of a Callable is formed any more when that is judged, JudgeOpenUses). One of several ways is marked too: the use may rest on another (RestsOnAnother).
    private void AddWays(List<OriginRelation> rows, List<(List<OriginRelation> Rows, HashSet<EvidenceRest> Awaits, HashSet<BoundConstraint>? Open)> ways, bool open, in EvidenceUse at)
    {
        var reader = at;
        if (!ways.Exists(static way => way is { Rows.Count: 0, Awaits.Count: 0, Open: null }))
        {
            ways.ForEach(way => Join(rows, way.Rows.FindAll(static x => x.Compared).ConvertAll(x => x with { OnOpenPath = x.OnOpenPath || ways.Count > 1 })));
        }

        ways = ways.ConvertAll(static way => way with { Rows = way.Rows.FindAll(static x => !x.Compared) });
        if (ways.TrueForAll(static way => way.Open is null))
        {
            var (left, rests) = this.Owed(ways, at);
            Join(rows, left);
            this.evidenceAwaits.UnionWith(rests);
        }
        else
        {
            open |= ways.TrueForAll(static way => way.Open is not null);
            var owed = ways.Select(static way => way.Open ?? []).Distinct(HashSet<BoundConstraint>.CreateSetComparer()).ToList()
                .ConvertAll(held => this.Owed(ways.FindAll(way => way.Open is null || way.Open.IsSubsetOf(held)), reader));
            var relations = owed.ConvertAll(x => x.Rows.Select(row => row with { Syntax = reader.Use }).ToHashSet());
            Join(this.openRows, [.. ways.SelectMany(static way => way.Rows)]);
            Join(rows, owed[0].Rows.FindAll(row => relations.TrueForAll(x => x.Contains(row with { Syntax = reader.Use }))));
            this.evidenceAwaits.UnionWith(relations.TrueForAll(x => x.SetEquals(relations[0])) && owed.TrueForAll(x => x.Awaits.SetEquals(owed[0].Awaits)) ? owed[0].Awaits : [new(Undecided: true)]);
        }

        for (var i = 0; open && i < rows.Count; i++)
        {
            rows[i] = rows[i] with { OnOpenPath = !rows[i].Compared || rows[i].OnOpenPath };
        }
    }

    // SPEC 15.8.2, 15.6.4 (PLAN G3093, G3151, G3188): what the evidence of a body's use supplies there, all that a body which it reaches may store: what each condition that it rests on
    // hands on (AddHandedBy), and of the paths of one conformance only what each gives (HandedOn, Common): a least fixed point over the conditions, each read once. A use
    // that rests on more than it reads (SupplyLimit, SupplyHeight) is a located limit.
    private void Supply(List<BoundConstraint> atoms, in EvidenceUse at)
    {
        HashSet<Giver> givers = [];
        foreach (var atom in atoms)
        {
            if (this.Leads(atom))
            {
                givers.Add(new(this.ContractConstraint(atom, at.Scope, null)));
            }
        }

        if (givers.Count == 0)
        {
            return;
        }

        this.evidenceRows = new(); // What the use owes is read, and its walk followed clauses that this one reads by themselves.
        Dictionary<Giver, (List<OriginRelation> Rows, HashSet<Giver> Rests)> read = [];
        var (awaits, use) = (this.evidenceAwaits, at.Use); // What its rows wait for is each formation's.
        for (var open = new Queue<Giver>(givers); open.TryDequeue(out var giver);)
        {
            if (read.ContainsKey(giver))
            {
                continue;
            }

            if (read.Count == SupplyLimit || giver.Atom?.Subject is { Height: > SupplyHeight })
            {
                if (this.RecordsFacts)
                {
                    this.unreadSupplies.Add(use);
                }

                break;
            }

            (this.evidenceAwaits, this.evidenceGivers) = ([], []);
            giver.Ways?.ForEach(this.evidenceGivers.UnionWith);
            List<OriginRelation> handed = [];
            if (giver.Atom is { } condition)
            {
                this.EvidenceRows(condition, at);
                var start = this.comparisonRows.Count;
                this.AddHandedBy(condition, at);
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

    // SPEC 8.9.2: what `ways`, paths that hold together, leave to the reader of `at`, and what that rests on. A way that rests on the evidence itself is none, if another is left (SPEC 8.3.3). But in what a
    // column publishes, one that waits for a column, so leads back where that is in its circle, counts with its rows and frees nothing (Owing), and is waited for even where another way is free.
    // What such ways leave is marked (Counted).
    private (List<OriginRelation> Rows, HashSet<EvidenceRest> Awaits) Owed(List<(List<OriginRelation> Rows, HashSet<EvidenceRest> Awaits, HashSet<BoundConstraint>? Open)> ways, in EvidenceUse at)
    {
        var reader = at;
        var circle = !at.Assumed && ways.Exists(way => way.Awaits.Overlaps(this.evidenceForming));
        var each = at.Assumed || (circle && this.evidenceStood.Count == 0); // What is owed whichever way was chosen.
        var alone = circle && !each ? ways : ways.FindAll(way => !way.Awaits.Any(x => x.Depth is not null || (!reader.Assumed && x == reader.Verified)));
        var left = alone.Count == 0 ? ways : alone;
        List<OriginRelation> owed =
            left.Count < 2 ? [.. left.SelectMany(static way => way.Rows)] :
            each ? left.Exists(static way => way.Rows.Count == 0) ? [] : this.Common(left.ConvertAll(static way => way.Rows), at.Use) :
            at.Every ? [.. left.SelectMany(static way => way.Rows)] : Owing(left);
        return (circle && !each ? owed.ConvertAll(static x => x with { Counted = true }) : owed,
            !circle && left.Exists(static way => way is { Rows.Count: 0, Awaits.Count: 0 }) ? [] : (circle ? ways : left).SelectMany(static way => way.Awaits).Where(x => alone.Count == 0 || x.Depth is null).ToHashSet());
    }

    // SPEC 8.6.1, 8.9.2, 15.6.1 (PLAN G2658, G3186): the conformances whose paths are the ways to `type is reference`: for a use, and for what is available in a verification
    // (Available), each that names it there (NamesReference); for what a definition assumes each that may (MayNameReference), since where a narrower Type or a premise makes it
    // one, a use takes it; and each of `known`, which the words of the Type's declaration name, but for Origins.
    private List<BoundConformance> WaysTo(BoundType type, BoundType reference, List<(BoundConformance Identity, BoundType Reference)> known, in EvidenceUse at)
    {
        var members = known.ConvertAll(static x => x.Identity);
        foreach (var member in new ConformancesTo(this, type, reference.Symbol!.Declaration))
        {
            if (!members.Contains(member) && (at.ByEach ? this.MayNameReference(member.Contract.Type!, type, reference, at.Scope, out _) :
                this.NamesReference(member.Contract.Type!, type, reference, at.Scope, at.Use)))
            {
                members.Add(member);
            }
        }

        return members;
    }

    // What each path of `members` that a reader of `at` may have at `type` leaves, what that rests on, and which of its conditions are open: one whose conditions are Proven, at a
    // late use one that has open ones; of what each way gives (EvidenceUse.ByEach), each that a use may have. The paths of each of `members` hand on by themselves (HandedOn).
    private List<(List<OriginRelation> Rows, HashSet<EvidenceRest> Awaits, HashSet<BoundConstraint>? Open)> PathsLeave(List<BoundConformance> members, BoundType type, BoundType asked, in EvidenceUse at)
    {
        List<(List<OriginRelation> Rows, HashSet<EvidenceRest> Awaits, HashSet<BoundConstraint>? Open)> ways = [];
        var givers = this.evidenceGivers;
        foreach (var member in members)
        {
            List<(HashSet<Giver> Givers, bool Rests)> handed = [];
            foreach (var path in this.impls.PathsOf(member))
            {
                if (FailedPath(path) is not null || (at.ByEach ? this.Unavailable(path, type, at.Scope) : !this.StandsAtItsType(path)))
                {
                    continue;
                }

                (this.evidenceAwaits, var asks) = ([], this.evidenceAwaits);
                var proof = at.ByEach ? ConstraintProof.Proven : this.ProveConformanceConditions(path, type, at.Scope, at.Use);
                var open = at.Late && proof == ConstraintProof.Unknown && this.OpenConditions(path, type, at) is { Count: not 0 } conditions ? conditions : null;
                if (proof != ConstraintProof.Proven && open is null)
                {
                    asks.UnionWith(this.evidenceAwaits);
                    this.evidenceAwaits = asks;
                    continue;
                }

                this.evidenceGivers = [];
                var rows = at.PassesLoans ? this.PlacedRows(member, path, type, asked, at) : this.PathRows(path, type, at);
                ways.Add((rows, this.evidenceAwaits, open));
                handed.Add((this.evidenceGivers, open is not null || this.evidenceAwaits.Any(static x => x.Depth is not null)));
                this.evidenceAwaits = asks;
            }

            givers.UnionWith(HandedOn(handed));
        }

        return ways;
    }

    // SPEC 8.3.2, 8.8.2: the conditions of a path at `type` that nothing at `at` proves yet, each operand of a conjunction by itself.
    private HashSet<BoundConstraint> OpenConditions(BoundConformancePath path, BoundType type, in EvidenceUse at) => this.Open(this.PathConditions(path, type, at)?.Premises ?? [], at);

    // Those of `conditions`, a list of the caller's own, that nothing at `at` proves yet, each operand of a conjunction by itself.
    private HashSet<BoundConstraint> Open(List<BoundConstraint> conditions, in EvidenceUse at)
    {
        HashSet<BoundConstraint> open = [];
        for (var i = 0; i < conditions.Count; i++)
        {
            if (conditions[i] is { Kind: ConstraintKind.And, Left: { } left, Right: { } right })
            {
                conditions.AddRange([left, right]);
            }
            else if (this.ProveConstraint(conditions[i], at.Scope, at.Use) != ConstraintProof.Proven)
            {
                open.Add(conditions[i]);
            }
        }

        return open;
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
        var assumed = ways.Exists(static way => way.Exists(static x => x.Assumed));
        Join(common, [.. each.Select(x => ways[0][0] with { Longer = x.Longer, Shorter = x.Shorter, Equality = false, Cases = RegionCases.Every, Layer = null, Assumed = assumed })]);
        return common;
    }

    // SPEC 15.6.4 (the owner's O-1214 (A), O-1258 (A); PLAN G3471, G3501; Q-1672): what the rows that hold on `path` of `member` at its Type, its scope's and the path's, relate at the
    // places of `asked`: what stands at the longer end or above it with what stands at the shorter one or below it. Both are read at `type` with its places apart (PlacesApart), and what
    // `type` has at a place is put in last: no two places that only `type` makes one are related. What the conformance writes with one name, in two arguments or in an argument and the
    // subject, is related, and what it writes with two as the scope relates these two.
    // `static` at a shorter end is each other Origin of the Type and the reference: the first Origin over it outlives each, and each other one over it outlives the first; it is an end itself
    // only for an argument that the conformance has at `static`. An abstract Type's atom is what the caller's premises make of the Type (FormEndImage), as in the reference (StatedReference).
    private List<OriginRelation> PlacedRows(BoundConformance member, BoundConformancePath path, BoundType type, BoundType asked, in EvidenceUse at)
    {
        var (view, apart) = (this.retentionViews.Instantiated, new PlacesApart(this, type.Symbol!.Declaration));
        var form = new FormEndImage(this, view, at);
        var self = apart.Part(type, default);
        if (apart.Places.Count > TyCtxt.FlowBound)
        {
            this.retentionUnsupported = true;
            return [];
        }

        (var awaits, this.evidenceAwaits) = (this.evidenceAwaits, []);
        var scope = this.ScopeRows(self, at);
        this.evidenceAwaits = awaits; // The scope holds on the path, whatever its evidence waits for.
        List<OriginRelation> rows = [];
        foreach (var row in (List<OriginRelation>)[.. scope, .. this.PathRows(path, self, at)])
        {
            var (longer, shorter) = (this.MeetImage(row.Longer, ref form, out _), this.MeetImage(row.Shorter, ref form, out _));
            rows.Add(row with { Longer = longer, Shorter = shorter, Equality = false });
            if (row.Equality)
            {
                rows.Add(row with { Longer = shorter, Shorter = longer, Equality = false });
            }
        }

        // SPEC 15.6.4: what the conformance writes with one name, in the reference and in its Type, is one place to another.
        var (stated, parts) = (new List<FlowPair>(), this.StatedReference(member, self, view)!.Components);
        for (var i = 0; i < parts.Count; i++)
        {
            this.Pair(this.Apart(asked.Components[i]), this.Apart(parts[i]), OriginVariance.Invariant, stated);
        }

        rows.RemoveAll(static x => x.Longer.Kind == OriginKind.Static);
        if (rows.Find(static x => x.Shorter.Kind == OriginKind.Static) is { Longer: { } first } top)
        {
            rows.AddRange(rows.FindAll(static x => x.Shorter.Kind == OriginKind.Static).ConvertAll(x => x with { Shorter = first }));
            rows.AddRange(stated.Select(static x => x.Right).Concat(apart.Places.Select(static x => x.Atom)).Distinct().Select(x => top with { Shorter = x }));
        }

        var placed = new HashSet<OriginRelation>();
        foreach (var row in rows)
        {
            Pass(row with { Longer = this.MeetImage(row.Longer, ref apart, out _), Shorter = this.MeetImage(row.Shorter, ref apart, out _) });
        }

        foreach (var (here, there, _) in stated)
        {
            var held = this.MeetImage(there, ref apart, out _);
            Pass(new(here, held, false, at.Use, RegionCases.Every, OriginPremiseRule.Evidence));
            Pass(new(held, here, false, at.Use, RegionCases.Every, OriginPremiseRule.Evidence));
        }

        return [.. placed];

        void Pass(OriginRelation row) => _ = row is { Longer.Kind: OriginKind.Static } || ReferenceEquals(row.Longer, row.Shorter) || placed.Add(row);
    }

    // What AssumedRows says of the names of two Types, of a Callable condition, which hands a body its subject: what the signature and the subject name may come to each place where a callable that a contract hands its body may leave a Loan
    // (CallableNodes), and so for each Function part of the signature.
    private List<OriginRelation> AssumedRows(BoundConstraint callable, Koto use)
    {
        var (names, rows, view) = (new List<BoundOrigin>(), new List<OriginRelation>(), this.retentionViews.Instantiated);
        List<HandedCallable> handed = [this.HandedCallableOf(callable.Subject!, callable.RequiredType!, callable.Mask)];
        this.DeclaredPart(handed[0].Signature, handed, this.retentionPast, view);
        foreach (var one in handed)
        {
            var places = this.CallableNodes(one, Node, 0, [], this.CopiesIn(view), view);
            rows.AddRange(places.Takers.SelectMany(static x => x.Into).Distinct().SelectMany(to => places.Nodes.Where(x => x != to).Select(from => AssumedRow(names[from], names[to], use))));
        }

        return rows;

        short Node(BoundOrigin origin, bool adds)
        {
            if (!names.Contains(origin.Content) && adds)
            {
                names.Add(origin.Content);
            }

            return (short)names.IndexOf(origin.Content);
        }
    }

    // SPEC 15.6.4, 8.6.1: what the declaration of `type` proves there: its Origin relations, its base's and its published formation's among them (NextClause), and what the
    // evidence for each of its Constraints relates, as TypeClauses has them for a record's key.
    private List<OriginRelation> ScopeRows(BoundType type, in EvidenceUse at)
    {
        var rows = this.PublishedClauses(type, ClausesOf(type), at.Use, at.Comparison);
        this.JoinEvidence(rows, this.FormationAtoms(type), at);
        this.AddStatedEvidence(rows, type, at);
        return rows;
    }

    // An end with each abstract Type's atom as the caller's premises read the Type: what its form stores, met (OwnedEnd).
    private readonly struct FormEndImage(Binding binding, RetentionView view, EvidenceUse at) : IOriginImage
    {
        public BoundOrigin Of(BoundOrigin atom) => atom.OwnedType is { } type ? binding.OwnedEnd(binding.Seen(type, view), at.Use, at.Comparison) ?? atom : atom;
    }

    // A Type with a fixed Origin of `declaration` at each place (Part), and of each the Origin that the Type has there (Of). One at `static` stays, as no Loan stands there, and so
    // does one that a call of a part chooses. A Type that names one part twice at each level has more places than its reading is worth: past FlowBound the rest stays.
    // PlacedRows is then Unsupported and reads nothing further. Apart asks by the positions, which are fewer (a callable's signature and a raw layer have none):
    // between the two it numbers the rest as it stands, two places at one Origin as one, so the call relates more than it should, never less.
    // A part in which no place stands is read once; any other makes new places wherever it stands.
    private struct PlacesApart(Binding binding, Koto declaration) : IPartRewrite, IOriginImage
    {
        internal readonly List<(BoundOrigin Held, BoundOrigin Atom)> Places = [];
        private readonly HashSet<BoundType> without = [];

        public readonly BoundOrigin Origin(BoundOrigin origin, OriginVariance row, int place = -1)
        {
            if (origin.Kind == OriginKind.Static || origin.IsPerCall || binding.ReadsStatic(origin))
            {
                return origin;
            }

            var atom = binding.OriginAtom(declaration, OriginKind.ConstraintSet, this.Places.Count);
            this.Places.Add((origin, atom));
            return atom;
        }

        public BoundType Part(BoundType part, OriginVariance row, in PartSite at = default)
        {
            if (!part.CarriesOrigin || this.Places.Count > TyCtxt.FlowBound || this.without.Contains(part))
            {
                return part;
            }

            var (count, made) = (this.Places.Count, binding.RebuildEachPart(part, row, ref this));
            _ = this.Places.Count == count && this.without.Add(part);
            return made;
        }

        public readonly BoundOrigin Of(BoundOrigin atom)
        {
            if (atom.OwnedType is { CarriesOrigin: true } type)
            {
                var again = new PlacesAgain(binding, this);
                return binding.OwnedOrigin(again.Part(type, default))!;
            }

            return atom.Kind == OriginKind.ConstraintSet && ReferenceEquals(atom.Binder, declaration) ? this.Places[atom.Slot].Held : atom;
        }
    }

    // An abstract Type, `X.Item{o}`, with what stood at its places before PlacesApart, each part made once.
    private struct PlacesAgain(Binding binding, PlacesApart apart) : IPartRewrite
    {
        private readonly Dictionary<BoundType, BoundType> made = [];

        public readonly BoundOrigin Origin(BoundOrigin origin, OriginVariance row, int place = -1) => apart.Of(origin);

        public BoundType Part(BoundType part, OriginVariance row, in PartSite at = default)
            => !part.CarriesOrigin ? part : this.made.TryGetValue(part, out var again) ? again : this.made[part] = binding.RebuildEachPart(part, row, ref this);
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
            rows.RemoveAll(x => !x.Compared && !this.Remains(x, use));
        }

        return rows;
    }

    // O-829 (D) point 2: nothing is left of a relation between fixed Origins that the premises established at the use prove in its Semantics cases, nor of one that
    // holds in every body and constrains none of its regions: `static` outlives every Origin and a fixed Origin each Borrow of a local
    // (SPEC 15.6.5). Any other relation of the body is left, whatever the body has related its regions to so far, and so is one that only the
    // evidence of the definition's own Types gives (OriginPremiseRule.Evidence): the body's judge reads that premise, the choice of a path does not.
    private bool Remains(in OriginRelation row, in EvidenceUse at)
    {
        var (use, cases, body) = (at.Use, Required(row.Cases), at.Closed.IsBody ? at.Closed : this.formingBody);
        var (longer, shorter) = (this.RegionValueAtUse(row.Longer, use, new(cases.Fixed)), this.RegionValueAtUse(row.Shorter, use, new(cases.Fixed)));
        return !HeldAlone(longer, shorter) && longer.Kind != OriginKind.Static && !(FixedIn(longer, body) && BodyLocalIn(shorter, body)) &&
            (ConstrainsRegions(longer, shorter, body) || !this.ProvesOriginOutlives(row.Longer, row.Shorter, use, body, at.Comparison, cases, OriginPremiseRules.Of(OriginPremiseRule.Evidence)));
    }

    // SPEC 15.6.5: whether a row of cases where some binder is `owner` (RegionCases.Absent) holds at `use` by the premises there, the evidence of
    // the definition's own Types among them: they prove it in those cases, so a use owes nothing of it in any. A relation of the body (ConstrainsRegions)
    // is never decided so: it is the body's row whatever the premises give (FormBodyRelation). Asked where a row is about to be owed; the choice of a path leaves that evidence out (Remains).
    // A comparison made with evidence takes what that alone proves (Take).
    private bool HoldsInItsCases(OriginRelation row, Koto use, CallableInstance comparison)
    {
        if (comparison.Requirement.Evidence is not null)
        {
            this.Take(row, use, comparison);
            return true;
        }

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
        var rows = this.RelationsAt(declared.Type, this.Standing(new(declared.Path), CollectionsMarshal.AsSpan(declared.Path.OriginConditions), at), at);
        if (path.InheritedFrom is not null)
        {
            Join(rows, this.RelationsAt(type, this.Standing(new(path), CollectionsMarshal.AsSpan(path.OriginConditions), at), at));
        }

        return rows;
    }

    // SPEC 8.3.3: of a column's rows those that a reader at `at` may take. What a Type gives is fixed before its circle grows (evidenceStood), so
    // that what the circle's paths owe only grows, in whatever order they are read; what a use owes counts them all.
    private ReadOnlySpan<OriginRelation> Standing(EvidenceRest column, ReadOnlySpan<OriginRelation> rows, in EvidenceUse at)
        => at.Assumed && this.evidenceStood.TryGetValue(column, out var count) ? rows[..count] : rows;

    // The images of relations published over `type`'s declaration at its occurrence `at` (RelationAt, its Semantics cases there).
    private List<OriginRelation> RelationsAt(BoundType type, ReadOnlySpan<OriginRelation> relations, in EvidenceUse at)
    {
        List<OriginRelation> rows = [];
        foreach (var row in new RelationImages(this, OccurrenceOf(type, [BoundOrigin.Static]), relations, at.Use, at.Comparison))
        {
            rows.Add(row with { Counted = row.Counted && !at.Given && this.evidenceForming.Count != 0 }); // Only a column asks it.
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
    // (`Elem(step) is K`) holds for every `step`, so the conformance's verification proves it (SPEC 8.5.4; AddClauseParts). Formed: an ancestor
    // (ParentPaths) or a clause that forming the reference proves (RolePart; FormationAtoms), whose rows are in the column of each path to it, so no use owes
    // them (AddEvidenceRows): temporary, until that column holds every clause of the Contract and no use owes one. It selects and proves nothing.
    private ref struct SupplyPremises(Binding binding, BoundContract shape, BoundType self, BindingScope scope)
    {
        private ContractSupply supply = new(binding, shape, self, scope);

        public (BoundConstraint Atom, bool Ancestor, bool Formed) Current { get; private set; }

        public readonly SupplyPremises GetEnumerator() => this;

        public bool MoveNext()
        {
            while (this.supply.MoveNext())
            {
                var (ancestor, inherited, premise, clause) = this.supply.Current;
                if (premise is null ? ancestor >= 0 : clause is not null && AssociatedHead(clause) is not OriginApplicationKoto)
                {
                    var atom = premise ?? binding.InternConstraint(new(ConstraintKind.Contract, self, contract: inherited.Symbol));
                    var formed = clause is null ? !IntrinsicContract.Of(inherited.Symbol.Intrinsic).Judged :
                        HirTables.Constraint(clause) is { } stated && ReferenceEquals(binding.RolePart(clause, stated, RoleColumn.Formed), stated);
                    this.Current = (binding.ContractConstraint(atom, scope, null), premise is null, formed);
                    return true;
                }
            }

            return false;
        }
    }

    // What forming `formed` proves: each clause of its declaration and of the Containers around it that forms, at it. A walk and no list, so that a use of a member allocates nothing.
    private ref struct FormationAtomWalk(Binding binding, BoundType formed)
    {
        private DeclarationContainerKoto? container = (DeclarationContainerKoto?)formed.Symbol!.Declaration;
        private int clause;

        public BoundConstraint Current { get; private set; } = null!;

        public readonly FormationAtomWalk GetEnumerator() => this;

        public bool MoveNext()
        {
            for (; this.container is { IsRoot: false } holder; this.container = holder.Parent as DeclarationContainerKoto, this.clause = 0)
            {
                while (this.clause < holder.ConstraintNodes.Count)
                {
                    var clause = holder.ConstraintNodes[this.clause++];
                    if (HirTables.Constraint(clause) is { } condition && binding.RolePart(clause, condition, RoleColumn.Formed) is { } part)
                    {
                        this.Current = binding.StoredConstraint(part, formed);
                        return true;
                    }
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
