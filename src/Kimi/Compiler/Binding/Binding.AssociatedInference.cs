// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics.CodeAnalysis;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// AssociatedInference (SPEC 8.5.5; PLAN G172; DECISIONS R7-M105, R7-M704): the pass's inferred associated Types. This is the component's entry
// file: what discovery (.Discovery: the reads and the components), the requests (.Demand: the values) and the later checks share.
// - Responsibility: which binding is inferred (InferenceHole) and which Type still waits for one (PendingAssociatedType); the identification of
//   a requirement's implementation (IdentifyRequirement); the extraction of evidence from its declared result (ExtractAssociatedEvidence); an
//   inferred binding as its sources wrote it, for a requirement's evidence (InferredEvidence); why a binding has no Type (InferenceProblem,
//   RecordProblemReads), as facts (InferenceFacts) and as the record's text (ReportAssociatedInference); the consumers of a source that its
//   verification refused (InvalidateAssociatedEvidence); the kept batches (InferenceBatches) and their reset.
// - Inputs: the pass's conformance paths with their specifications and held clauses; the headers of the requirements and implementations;
//   8.6.3's key comparison (MatchesRequirement, ContractMatching); a head scope's identity (HeadForm; Binding.TypeIdentity); the open
//   request's run, hold and held states (.Demand); each source's verdict (IsVerified).
// - Outputs: a path's identifications (RequirementMatches); a run's evidence and the values with no Type that it read (InferenceRead); a
//   binding's problem with its source, its detail and the way to the value that excludes it (ProblemReads). A binding's Type is .Demand's.
// - Invariants: an identification made inside a request, where it may read a held answer, is never kept; a source's problem is recorded by the
//   definition's own run at publication alone, the later row of InferenceProblem over the earlier; the way to an excluded value follows the
//   held states that judged it, never the order of the Contract's requirements; a warm pass reuses the storage.
// - Prohibitions: no evidence from a body, a call or an instantiation, nor from inside a Function Type, a projection or a Semantics
//   application; no record here: the conformance's check makes it (ContractMatching); no inference to explain a failure.
public sealed partial class Binding
{
    private readonly Dictionary<BoundType, bool> pendingAssociatedTypes = new(ReferenceEqualityComparer.Instance);

    private readonly List<ProblemFact> inferenceFacts = []; // An inference hole's facts, kept across passes (InferenceFacts).

    // ReadHoles' table (DECISIONS BU-19), one query per answer. The (requirement part, source's part) pairs it read: its contract (each
    // pair read once per answer), which an answer formed inside another (a ContractType of a source) keeps in its own frame (DECISIONS
    // BU-285).
    private readonly TypeMemo<(BoundType Required, BoundType Part), byte> evidencePairs = new();

    // JoinEvidence's joins: an answer is a function of the pair and of the binding's part (`normal`), fixed in an InferredEvidence query,
    // so a kept join is the one recomputing it would give, and an answer formed inside another has its own frame.
    private readonly TypeMemo<(BoundType Left, BoundType Right), BoundType> evidenceJoins = new();

    // The pass's inference sources, each path whose consumer list (BoundConformancePath.InferenceConsumers) this pass filled, in the order
    // first filled: InvalidateAssociatedEvidence's order, and the lists ResetAssociatedInference empties.
    private readonly List<BoundConformancePath> inferenceSources = new();
    private readonly Queue<BoundConformancePath> inferenceInvalidation = new();
    private bool associatedInferenceReady;

    // The published fact "the pass's inferred bindings are stored" (PrepareAssociatedInference's, after its requests and its paths'
    // storage; ResetAssociatedInference clears it): before it, an inherited path's eligibility is never verified in the certain view
    // (CheckConformance's inherited arm; O-639 (e) A4-2).
    private bool inferredBindingsStored;

    // The scaling rows' measure: the steps 8.5.5's walks of an inferred binding took past their memos in this compilation: the
    // extraction's positions (ExtractAssociatedEvidence), a source's pairs (ReadHoles) and an evidence's joins (JoinEvidence).
    internal int InferredEvidenceWork { get; private set; }

    // A projection whose conformance is a premise's is symbolic, a complete public Type: a parameter's, and one on a struct or enum
    // subject that names no input while its Contract reference names one (NamesInputs, the fact Role reads; SPEC 6.1.4, 8.2.3: such a
    // subject's declared conformances have closed references, and Contract arguments never decompose). Any other unresolved projection
    // on a nominal declaration still needs a Type value, and so does a layer over it (BoundType.Named). This query never searches bodies or introduces a proof. KimiLibraryShapeTest
    // states with it that no projection of the library's Type syntax is pending (PLAN G949 S1-r2, rule (c)).
    internal bool PendingAssociatedType(BoundType type)
    {
        if (this.pendingAssociatedTypes.TryGetValue(type, out var pending))
        {
            return pending;
        }

        pending = type.Kind == BoundTypeKind.AssociatedProjection && type.Components[0].Symbol?.Declaration is StructKoto or EnumKoto &&
            (this.NamesInputs(type.Components[0]) || !this.NamesInputs(type.Components.Count == 2 ? type.Components[1] : null));
        for (var i = 0; !pending && type.Named(i) is { } part; i++)
        {
            pending = this.PendingAssociatedType(part);
        }

        this.pendingAssociatedTypes[type] = pending;
        return pending;
    }

    private static bool InferenceBinderInScope(Koto declaration, BindingSymbol owner)
    {
        // A formed Function Type binds its own per-call Origins; these do not escape its method.
        if (declaration is FunctionTypeKoto)
        {
            return true;
        }

        for (var current = owner.Declaration; current is not null; current = current.Parent)
        {
            if (ReferenceEquals(current, declaration))
            {
                return true;
            }
        }

        return false;
    }

    private static bool InferenceOriginInScope(BoundOrigin? origin, BindingSymbol owner, out Koto? invalid)
    {
        invalid = null;
        if (origin is null)
        {
            return true;
        }

        if (origin.Kind is OriginKind.Unbound or OriginKind.Inference || (origin.Declaration is { } declaration && !InferenceBinderInScope(declaration, owner)))
        {
            invalid = origin.Binder;
            return false;
        }

        foreach (var operand in (BoundOrigin[])origin.Operands)
        {
            if (!InferenceOriginInScope(operand, owner, out invalid))
            {
                return false;
            }
        }

        return true;
    }

    // SPEC 8.5.5 Extraction: whether the walk follows a requirement's part into an implementation's part of the same structure: same
    // nominal constructions and Tuples (corresponding arguments), fixed arrays of equal length, concrete Semantics layers of the same
    // layer; never a Function Type, a projection or a Semantics application. The walk's one structural test, read by the walk
    // (ExtractAssociatedEvidence) and by an evidence's pairing below a written part (InferredEvidence).
    private static bool ExtractionFollows(BoundType required, BoundType actual)
        => required.Kind == actual.Kind && required.Symbol == actual.Symbol && required.Semantics == actual.Semantics && required.Components.Count == actual.Components.Count &&
            required.Kind is BoundTypeKind.Constructed or BoundTypeKind.Tuple or BoundTypeKind.FixedArray or BoundTypeKind.Semantics or BoundTypeKind.Array or BoundTypeKind.Dictionary or BoundTypeKind.Slice &&
            (required.Kind != BoundTypeKind.FixedArray || (required.Length == actual.Length && ReferenceEquals(required.LengthExpression, actual.LengthExpression)));

    private static bool InferenceLengthInScope(BoundLength? length, BindingSymbol owner, out Koto? invalid)
    {
        invalid = null;
        if (length is null)
        {
            return true;
        }

        if (length.Parameter is { } parameter && !InferenceBinderInScope(parameter.Scope.Owner, owner))
        {
            invalid = parameter.Declaration;
            return false;
        }

        return InferenceLengthInScope(length.Left, owner, out invalid) && InferenceLengthInScope(length.Right, owner, out invalid);
    }

    // The function a declaration result belongs to: the result Type's function, or the function itself (InferenceFacts' site).
    private static FunctionKoto DeclaringFunction(Koto at)
    {
        for (var node = at; ; node = node.Parent!)
        {
            if (node is FunctionKoto function)
            {
                return function;
            }
        }
    }

    private void ResetAssociatedInference()
    {
        this.associatedInferenceReady = false;
        this.inferredBindingsStored = false;
        this.undecidedValues.Clear();
        this.undecidedSettled = false;
        this.completeTypeIdentities.Clear();
        this.inferenceInvalidation.Clear();
        foreach (var source in this.inferenceSources)
        {
            source.InferenceConsumers!.Clear();
        }

        this.inferenceSources.Clear();

        this.pendingAssociatedTypes.Clear();
        for (var batches = this.associatedInference.Values.In(this.pass); batches.MoveNext();)
        {
            var batch = batches.Current!;
            batch.Published = false;
            batch.Active = false;
            batch.Paths.Clear();
            batch.Holes.Clear();
            batch.Pairs.Clear();
            batch.ProblemTypes.Clear();
            foreach (var evidence in batch.Evidence.Values)
            {
                evidence.Clear();
            }
        }
    }

    private bool InferenceHole(BoundConformancePath path, BoundRequirement identity)
        => path.InheritedFrom is null && this.AssociatedParameters(identity.Symbol.Declaration).Length == 0 &&
        this.AssociatedBindingOf(path.RootPath, identity) is { Candidates.Count: 0 } &&
        this.SpecificationPart(path, identity) is null;

    // SPEC 15.3.3, 15.4.4, 23.1.2: the explicit specification of an associated identity in the conformance's declaration or its
    // conditional block that fixes its Type, or that did not bind. An identity so specified is never an inference hole, a missing
    // binding rests on the clause, or on its specified Type when that fails instead (RestOnSpecification names both), and a binding on an
    // inline cycle is reported there (SPEC 6.2, DECISIONS BU-128).
    private IsKoto? SpecificationPart(BoundConformancePath path, BoundRequirement identity)
    {
        if (this.HeldClauseNaming(path.Type, identity) is { } held)
        {
            return held.Clause; // SPEC 8.5.1 (O-639 (e) A1b): a binding held clauses may name rests on the first holding clause
        }

        var root = path.RootPath;
        if (root.Declaration.Parent is SyntaxFormKoto syntax && TryConditionalBlock(syntax, out var block))
        {
            for (var i = 0; i < block.Items.Count; i++)
            {
                if (Failed(block.Items[i]) is { } conditional)
                {
                    return conditional;
                }
            }
        }

        var container = (DeclarationContainerKoto)root.Type.Declaration;
        for (var i = 0; i < container.Members.Count; i++)
        {
            if (Failed(container.Members[i]) is { } member)
            {
                return member;
            }
        }

        return null;

        // A clause that fixes the Type (SPEC 8.5.1: conjunction elimination yields its identity atom, AssociatedIdentityType; `is i32 and
        // Copy` specifies i32), or one that did not bind and so cannot be told apart; a capability-only clause (`is Copy`) fixes nothing
        // and leaves the identity to inference. A clause specifies the binding its root path keys its identity to (JoinMembers, R7-M103).
        IsKoto? Failed(Koto item)
            => item is IsKoto { IsAssociatedConstraint: true } clause && this.AssociatedIdentity(HirTables.TypeOf(clause.Left)) is { } named &&
                this.AssociatedBindingOf(root, named) is { } binding && ReferenceEquals(binding, this.AssociatedBindingOf(root, identity)) &&
                (this.RecordedFailure(clause) != BindingRequirement.None || HirTables.State(clause) != BindingState.Resolved ||
                    HirTables.Constraint(clause) is null or { Kind: ConstraintKind.Error or ConstraintKind.Unresolved } ||
                    AssociatedIdentityType(HirTables.Constraint(clause)) is not null)
                ? clause : null;
    }

    // SPEC 8.5.5 Extraction (PLAN G1001): the one walk of an implementation's result, `actual` its normal form paired with the requirement's
    // `required`, `written` the same part as written (AsWritten). While `written` has `actual`'s shape it follows it component by component;
    // below a written part of another shape (a written projection normalized here to a structure) `written` stays that part and `anchor` the
    // requirement's part there. Each hole position reached is one evidence: the hole's normal part, with what the source wrote at the
    // position the evidence reads it from (Written) and the requirement's part there (Required: the hole itself, or the anchor's).
    // A position whose actual part is itself a projection ContractTypes rested on a reached limit's record (its rested form, read per
    // part, so a hole's independent evidence at another position stands; the owner's O-690 (a)) supplies no evidence: the hole's binding depends on the limited analysis, so its problem is the limit's (InferenceProblem.Limit,
    // that record its ProblemDetail: CheckConformance's limited arm rests the conformance's hole on it; SPEC 8.3.3 Limits, 8.5.5
    // "exhausting a limit is a resource failure", 23.1.2; O-639 (e) A4-2, DECISIONS R7-M275), never Missing or Shape.
    private void ExtractAssociatedEvidence(AssociatedInference batch, BoundConformancePath path, BoundType required, BoundType actual, BoundType written, BoundType? anchor)
    {
        if (!this.ContainsInferenceHole(batch, path, required) || !batch.Pairs.Add((required, actual, written, anchor)))
        {
            return;
        }

        this.InferredEvidenceWork++;
        var source = batch.Source!;
        if (actual.Kind == BoundTypeKind.RestedProjection)
        {
            this.RecordInferenceProblem(path, required, InferenceProblem.Limit, source, actual.Rest!);
            return;
        }

        if (this.InferenceHoleOf(path, required) is { } identity)
        {
            // SPEC 8.5.5, 15.4.3 (PLAN G3939, G3941): a part that holds a value not inferred yet is no evidence, nor is one whose omitted Origin waits for the
            // value that an input is (rule 2 or 4 gives it). One that waits for an input that holds such a value has a loan that no phase reads: a limit.
            var binding = this.AssociatedBindingOf(path.RootPath, identity)!;
            var waiting = this.PendingAssociatedType(actual) ? this.PendingPart(actual) : this.OmitsOrigin(actual) ? this.WithheldInput(source) : null;
            if (waiting?.Kind == BoundTypeKind.AssociatedProjection)
            {
                this.inferenceReads.Add(new(this.inferenceBindingIndex[binding], waiting, source, batch.ValueReads));
                batch.ValueReads = this.inferenceReads.Count - 1;
                this.RecordInferenceProblem(path, required, InferenceProblem.Dependency, source);
                return;
            }

            if (waiting is not null)
            {
                if (batch.Owner < 0)
                {
                    binding.Undecided.Add(new(path, identity, actual, source, batch.Requirement!, written, anchor ?? required));
                }

                return;
            }

            var query = this.visitedParts.Begin(this.storageVersion);
            try
            {
                if (!this.InferenceTypeInScope(actual, path.Type, query, out var invalid))
                {
                    this.RecordInferenceProblem(path, required, InferenceProblem.Scope, source, invalid);
                    return;
                }
            }
            finally
            {
                this.visitedParts.End(query);
            }

            if (!batch.Evidence.TryGetValue(identity.Symbol, out var evidence))
            {
                batch.Evidence.Add(identity.Symbol, evidence = new());
            }

            evidence.Add(new(path, identity, actual, source, batch.Requirement!, written, anchor ?? required));
            return;
        }

        actual = this.HeadForm(this.RunHead(batch, path), actual);
        if (!ExtractionFollows(required, actual))
        {
            this.RecordInferenceProblem(path, required, InferenceProblem.Shape, source);
            return;
        }

        var aligned = anchor is null && written.Kind == actual.Kind && written.Symbol == actual.Symbol && written.Components.Count == actual.Components.Count;
        for (var i = 0; i < required.Components.Count; i++)
        {
            this.ExtractAssociatedEvidence(batch, path, required.Components[i], actual.Components[i], aligned ? written.Components[i] : written, aligned ? null : anchor ?? required);
        }
    }

    // Whether a layer or a slot of `type` has no Origin: one that a header omits and has not formed (OmittedOrigin). Each distinct part is read once.
    private bool OmitsOrigin(BoundType type)
    {
        var query = this.visitedParts.Begin(this.storageVersion);
        var omits = Omits(type);
        this.visitedParts.End(query);
        return omits;

        bool Omits(BoundType part)
        {
            var open = !StatesOriginArguments(part) || (part.Origin is null && (IsBorrow(part.Semantics) || part.Kind == BoundTypeKind.Slice));
            for (var i = 0; i < part.Components.Count && !open; i++)
            {
                open = this.FirstVisit(part.Components[i], query) && Omits(part.Components[i]);
            }

            return open;
        }
    }

    // The input of `function` that its omitted result Origins wait for (InputLoan): the first that is a value itself, else the first withheld one.
    private BoundType? WithheldInput(FunctionKoto function)
    {
        BoundType? withheld = null;
        for (var i = 0; i < function.Parameters.Count && withheld?.Kind != BoundTypeKind.AssociatedProjection; i++)
        {
            if (this.ParameterSymbol(function, i).Type is { } type && Withheld(function.Parameters[i].Type, type))
            {
                withheld = withheld is null || type.Kind == BoundTypeKind.AssociatedProjection ? type : withheld;
            }
        }

        return withheld;
    }

    // SPEC 8.5.5 (10b) (O-639 (e) AD): an evidence part in its path's head-scope identity: a projection part is its class's constructed
    // form there (ClassForm), the part itself where the head gives none. Both extraction walks read it (ExtractAssociatedEvidence in the
    // run's head, InferredEvidence's reader in the source's), so an inferred binding's image follows the walk that found it, and SameEvidence
    // reads it for the stored representative.
    private BoundType HeadForm(BindingScope head, BoundType part)
        => part.Kind == BoundTypeKind.AssociatedProjection ? this.ClassForm(part, head, out _) : part;

    // SPEC 8.5.5, 8.6.3, 8.3.3 (PLAN G1001): an inferred binding read by a requirement's evidence is the same contract as the equal explicit
    // specification: every extraction position of every source (EvidenceSources) gives the binding's part as that source wrote it, formed in
    // this evidence (a projection whose route rests on a held obligation stays at its position, HeldPending): its written part formed, then
    // the requirement's part there paired with it down to the hole (the walk's own pairing and hole test, once per pair in this answer). A
    // position below a projection left in place gives none (pending). The image joins every position's part, identity with the binding's
    // part first (JoinEvidence), so neither the order of sources nor of positions matters; none from every position: pending.
    private BoundType? InferredEvidence(AssociatedBinding binding, AssociatedInference batch, out bool pending)
    {
        var pairs = this.evidencePairs.Begin(this.storageVersion);
        var reader = new ImageReader(this, batch, binding.Inferred!, this.evidenceJoins.Begin(this.storageVersion));
        try
        {
            foreach (var source in binding.EvidenceSources)
            {
                this.ReadHoles(ref reader, source.Path, source.Identity, source.Required, this.ContractType(source.Written, this.HeadScope(source.Path, source.Identity)), pairs);
            }
        }
        finally
        {
            this.evidenceJoins.End(reader.Joins);
            this.evidencePairs.End(pairs);
        }

        pending = reader.Image is null;
        return reader.Image;
    }

    // SPEC 8.5.5: the one walk of a requirement's part and a source's part together down to the positions of `identity`'s hole, each pair
    // read once in the answer `pairs` (evidencePairs), so a doubling Type is read as the graph it is (IMPL A.4). The reader replaces a
    // projection in the way and takes the part at a hole; true where it needs no further one.
    private bool ReadHoles<TReader>(ref TReader reader, BoundConformancePath path, BoundRequirement identity, BoundType required, BoundType part, uint pairs)
        where TReader : struct, IHoleReader
    {
        if (!reader.Enters(path, required) || this.evidencePairs.TryGet((required, part), pairs, out _))
        {
            return false;
        }

        this.evidencePairs.Set((required, part), pairs, 0);
        this.InferredEvidenceWork++;
        if (this.InferenceHoleOf(path, required) is { } hole)
        {
            return hole == identity && reader.Take(part);
        }

        if (reader.Follow(path, identity, part) is { } followed && ExtractionFollows(required, followed))
        {
            for (var i = 0; i < required.Components.Count; i++)
            {
                if (this.ReadHoles(ref reader, path, identity, required.Components[i], followed.Components[i], pairs))
                {
                    return true;
                }
            }
        }

        return false;
    }

    // SPEC 8.5.5: two positions' images of one inferred binding (`normal`, the binding) together, once per pair in an answer (`query`):
    // a part identical to the binding's is the binding's, from either side; only then a part not of the binding's shape (a projection left
    // in place) is pending as a whole, and two shaped parts join by components.
    private BoundType JoinEvidence(BoundType left, BoundType right, BoundType normal, uint query)
    {
        if (ReferenceEquals(left, normal) || ReferenceEquals(right, normal) || ReferenceEquals(left, right))
        {
            return ReferenceEquals(right, normal) ? right : left;
        }

        if (!Shaped(left) || !Shaped(right))
        {
            return Shaped(left) ? left : right;
        }

        if (this.evidenceJoins.TryGet((left, right), query, out var known))
        {
            return known;
        }

        this.InferredEvidenceWork++;
        var count = normal.Components.Count;
        var components = this.RentTypes(count);
        try
        {
            for (var i = 0; i < count; i++)
            {
                components[i] = this.JoinEvidence(left.Components[i], right.Components[i], normal.Components[i], query);
            }

            var joined = this.types.Rebuild(left, components.AsSpan(0, count), left.Origin, (BoundOrigin[])left.OriginArguments);
            this.evidenceJoins.Set((left, right), query, joined);
            return joined;
        }
        finally
        {
            this.typeScratch.Return(components, clearArray: true);
        }

        bool Shaped(BoundType part)
            => part.Kind == normal.Kind && part.Kind != BoundTypeKind.AssociatedProjection && part.Symbol == normal.Symbol && part.Components.Count == normal.Components.Count;
    }

    // The inference hole `type` names for `path` (SPEC 8.5.5: a missing associated Type of the definition, by its identity), or none: the
    // walk's, ContainsInferenceHole's and the evidence's one hole test.
    private BoundRequirement? InferenceHoleOf(BoundConformancePath path, BoundType type)
        => this.OwnIdentityOf(path, type) is { } identity && this.InferenceHole(path, identity) ? identity : null;

    // SPEC 8.5.1 Qualification: the identity of `path` that `type` projects from the conforming Type itself, or none (InferenceHoleOf's,
    // TypeHole's and PublishConformanceConditions' one lookup).
    private BoundRequirement? OwnIdentityOf(BoundConformancePath path, BoundType type)
        => type.Kind == BoundTypeKind.AssociatedProjection && ReferenceEquals(type.Components[0].Symbol, path.Type)
            ? this.AssociatedInPath(path.RootPath, type.Components[0], type.Symbol!, type.Components.Count == 2 ? type.Components[1] : null, path.Scope, path.Use)
            : null;

    // An existence walk, each distinct part once per query (DECISIONS BU-19): a part met again was in scope at its first meet.
    private bool InferenceTypeInScope(BoundType type, BindingSymbol owner, uint query, out Koto? invalid)
    {
        invalid = null;
        if (type.Kind is BoundTypeKind.Parameter or BoundTypeKind.TargetProjection or BoundTypeKind.SemanticsApplication &&
            type.Symbol is { } parameter && !InferenceBinderInScope(parameter.Scope.Owner, owner))
        {
            invalid = parameter.Declaration;
            return false;
        }

        if (!InferenceOriginInScope(type.Origin, owner, out invalid) || !InferenceLengthInScope(type.LengthExpression, owner, out invalid))
        {
            return false;
        }

        foreach (var origin in (BoundOrigin[])type.OriginArguments)
        {
            if (!InferenceOriginInScope(origin, owner, out invalid))
            {
                return false;
            }
        }

        foreach (var length in type.LengthArguments)
        {
            if (!InferenceLengthInScope(length, owner, out invalid))
            {
                return false;
            }
        }

        foreach (var component in (BoundType[])type.Components)
        {
            if (this.FirstVisit(component, query) && !this.InferenceTypeInScope(component, owner, query, out invalid))
            {
                return false;
            }
        }

        return true;
    }

    // The first projection on a nominal declaration that leaves `type` without a complete Type (PendingAssociatedType).
    private BoundType PendingPart(BoundType type)
    {
        for (var i = 0; type.Named(i) is { } part; i++)
        {
            if (this.PendingAssociatedType(part))
            {
                return this.PendingPart(part);
            }
        }

        return type;
    }

    private void RecordInferenceProblem(BoundConformancePath path, BoundType required, InferenceProblem problem, FunctionKoto source, Koto? detail = null)
    {
        var run = this.inferenceOpen.Run!;
        if (!run.Records || run.Waits || this.GivenUp)
        {
            return; // R7-C4: only the root's frozen run records (a held run's problems are its hold's), in its sources' order.
        }

        run.ProblemTypes.Clear();
        this.RecordInferenceProblemCore(path, required, problem, source, detail);
    }

    private bool ContainsInferenceHole(AssociatedInference batch, BoundConformancePath path, BoundType type)
    {
        var key = (path.RootPath, type);
        if (batch.Holes.TryGetValue(key, out var found))
        {
            return found;
        }

        found = this.InferenceHoleOf(path, type) is not null;
        for (var i = 0; !found && i < type.Components.Count; i++)
        {
            found = this.ContainsInferenceHole(batch, path, type.Components[i]);
        }

        batch.Holes[key] = found;
        return found;
    }

    private void RecordInferenceProblemCore(BoundConformancePath path, BoundType required, InferenceProblem problem, FunctionKoto source, Koto? detail)
    {
        if (!this.inferenceOpen.Run!.ProblemTypes.Add(required))
        {
            return;
        }

        if (this.InferenceHoleOf(path, required) is { } identity)
        {
            var binding = this.AssociatedBindingOf(path.RootPath, identity)!;
            if (problem > binding.Problem)
            {
                binding.Problem = problem;
                binding.ProblemSource = source;
                binding.ProblemDetail = detail;
            }

            return;
        }

        // This diagnostic-only walk follows the required graph, including excluded structural positions.
        foreach (var component in (BoundType[])required.Components)
        {
            this.RecordInferenceProblemCore(path, component, problem, source, detail);
        }
    }

    // SPEC 8.5.5, 23.3: for each binding of the definition that has no Type since its sources are excluded, the values on the way from it
    // (ReadsBack over its sources in `run`, the root's frozen run) and the source the way begins with.
    private void RecordProblemReads(AssociatedInference batch, AssociatedInference run)
    {
        for (var i = batch.FirstEntry; i < batch.EntryEnd; i++)
        {
            var binding = this.inferenceBindings[i].Binding;
            if (binding.Problem == InferenceProblem.Dependency && this.inferenceValues[(binding, this.inferenceEmptyHold)].State == HeldState.Missing)
            {
                var failing = this.inferenceBindingIndex[binding];
                this.problemStates.Clear();
                this.ReadsBack(run.ValueReads, failing, run.Hold, failing, binding.ProblemReads ??= new());
                binding.ProblemSource = binding.ProblemReads[0].Source;
            }

            // The source can be another path's, whose own hole has the problem (Problem): the values are this one's in either case.
            if (this.inferenceValues[(binding, this.inferenceEmptyHold)].State == HeldState.Missing)
            {
                var hole = this.inferenceBindingIndex[binding];
                var query = this.visitedParts.Begin(this.storageVersion);
                try
                {
                    for (var next = this.NextRead(run.ValueReads, hole, -1); next >= 0; next = this.NextRead(run.ValueReads, hole, next))
                    {
                        this.AddValues(this.inferenceReads[next].Value, binding.MissingReads, query);
                    }
                }
                finally
                {
                    this.visitedParts.End(query);
                }

                for (var read = binding.MissingReads.Count - 1; read >= 0; read--)
                {
                    // A value held in the frozen run is the definition's own, no evidence whatever it is (SPEC 8.5.5 Frozen premises).
                    if (this.inferenceBindingIndex.TryGetValue(binding.MissingReads[read], out var index) && this.HoldContains(run.Hold, index))
                    {
                        binding.MissingReads.RemoveAt(read);
                    }
                }
            }
        }
    }

    // Adds to `values` the value that `type` names, and those that its parts name: `Id<D.(C).X>.(R).Y` rests on Id's binding and on D's.
    private void AddValues(BoundType type, List<AssociatedBinding> values, uint query)
    {
        if (!this.FirstVisit(type, query))
        {
            return;
        }

        if (type.Kind == BoundTypeKind.AssociatedProjection && type.Components[0].Symbol is not null)
        {
            var start = this.SourcesRead(type);
            for (var s = start; s < this.bindingSources.Count; s++)
            {
                if (this.AssociatedBindingOf(this.bindingSources[s].Path.RootPath, this.bindingSources[s].Key) is { } value)
                {
                    values.Add(value);
                }
            }

            this.bindingSources.RemoveRange(start, this.bindingSources.Count - start);
        }

        for (var i = 0; type.Named(i) is { } part; i++)
        {
            this.AddValues(part, values, query);
        }
    }

    // SPEC 8.5.5, 8.3.3 Limits, 23.1.2 (PLAN G3554): whether what a withheld `type` waits for is still unknown: the pass has not stored its values, or left one
    // that the Type rests on undecided or at a limit (UndecidedRead), or the Type holds none and is withheld for the input that it names. Otherwise its values
    // have failed, and what reads it is decided without it. The one answer for a result that omits (InputLoan) or names (FindOriginCandidate) an input's Origin.
    private bool AwaitsValue(BoundType type)
    {
        if (!this.inferredBindingsStored || !this.PendingAssociatedType(type))
        {
            return true;
        }

        this.heldValues.Clear();
        var query = this.visitedParts.Begin(this.storageVersion);
        try
        {
            this.AddValues(type, this.heldValues, query);
        }
        finally
        {
            this.visitedParts.End(query);
        }

        return this.UndecidedRead(this.heldValues) is not null;
    }

    // Whether a value with no Type that a source of the hole reads (`reads`, `hole`: a run's or a state's) leads back to a value of
    // the definition of `failing`, the hole the way begins at (its hold index), by way of the values of other definitions, each through the
    // held state it was read from (HeldAnswer.Reads): those states were evaluated under the same holds, so nothing is inferred here and each
    // state is asked once. Appends that way to `way`, each value with its role (InferenceFacts); where no source leads back, the first
    // one's, by declaration, as far as its values have reads of their own.
    private bool ReadsBack(int reads, int hole, int hold, int failing, List<(BoundType Read, FunctionKoto Source, AssociatedBinding? Binding, byte Role)> way)
    {
        var start = way.Count;
        var first = this.NextRead(reads, hole, -1);
        for (var next = first; next >= 0; next = this.NextRead(reads, hole, next))
        {
            var read = this.inferenceReads[next];
            var binding = this.BindingRead(read.Value);
            var index = binding is not null && this.inferenceBindingIndex.TryGetValue(binding, out var entry) ? entry : -1; // -1: another request's
            var held = index >= 0 && this.HoldContains(hold, index);
            var back = held && ReferenceEquals(this.inferenceBindings[index].Batch, this.inferenceBindings[failing].Batch);
            var from = way.Count;
            if (back || !held)
            {
                // A held value of another definition, a cycle of theirs, is on the way already.
                way.Add((read.Value, read.Source, binding, (byte)(!back ? 4 : index == failing ? 6 : 5)));
            }

            if (index >= 0 && !held)
            {
                var met = this.HoldMeet(hold, index);
                back = this.problemStates.Add((binding!, met)) && this.inferenceValues.TryGetValue((binding!, met), out var answer) &&
                    this.ReadsBack(answer.Reads, index, this.HoldWith(met, index, this.inferenceBindings[index].Batch), failing, way);
            }

            if (back)
            {
                way.RemoveRange(start, from - start);
                return true;
            }

            if (next != first)
            {
                way.RemoveRange(from, way.Count - from);
            }
        }

        return false;
    }

    // The hole's read after `last` in the list `reads` (-1: the first; -1: no more), by its source's declaration, then in the order read:
    // never by the order of the Contract's requirements, in which a run collects.
    private int NextRead(int reads, int hole, int last)
    {
        var next = -1;
        for (var r = reads; r >= 0; r = this.inferenceReads[r].Next)
        {
            if (this.inferenceReads[r].Hole == hole && (last < 0 || Follows(r, last)) && (next < 0 || Follows(next, r)))
            {
                next = r;
            }
        }

        return next;

        bool Follows(int x, int y)
            => SourceRef.Order(SourceRef.Of(this.inferenceReads[x].Source), SourceRef.Of(this.inferenceReads[y].Source)) is not 0 and var order ? order > 0 : x > y;
    }

    // The binding that a projection on a nominal Type names (OwnIdentityOf), an inherited path's through its sources (BindingSources), the
    // open request's where it has one; null where no conformance gives one.
    private AssociatedBinding? BindingRead(BoundType projection)
    {
        AssociatedBinding? named = null;
        var start = this.SourcesRead(projection);
        for (var s = start; s < this.bindingSources.Count; s++)
        {
            if (this.AssociatedBindingOf(this.bindingSources[s].Path.RootPath, this.bindingSources[s].Key) is { } binding && (named is null || this.inferenceBindingIndex.ContainsKey(binding)))
            {
                named = binding;
            }
        }

        this.bindingSources.RemoveRange(start, this.bindingSources.Count - start);
        return named;
    }

    // Adds the binding of each path that a projection on a nominal Type names (BindingSources) and returns where they start: the caller
    // removes them.
    private int SourcesRead(BoundType projection)
    {
        var start = this.bindingSources.Count;
        foreach (var conformance in this.ConformancesOf(projection.Components[0].Symbol!) ?? [])
        {
            foreach (var path in this.impls.PathsOf(conformance))
            {
                if (this.OwnIdentityOf(path, projection) is { } identity)
                {
                    this.BindingSources(path, identity);
                }
            }
        }

        return start;
    }

    private void InvalidateAssociatedEvidence()
    {
        foreach (var source in this.inferenceSources)
        {
            if (!source.IsVerified)
            {
                this.inferenceInvalidation.Enqueue(source);
            }
        }

        while (this.inferenceInvalidation.TryDequeue(out var source))
        {
            if (source.InferenceConsumers is not { } consumers)
            {
                continue;
            }

            foreach (var consumer in consumers)
            {
                if (consumer.IsVerified)
                {
                    consumer.IsVerified = false;
                    consumer.Invalid = true;
                    consumer.Overridden();
                    this.Invalidated(); // Under its source's own use it fails no node (the rounds' change signal).
                    consumer.Identity.IsVerified = false;
                    if (!ReferenceEquals(consumer.Use, source.Use))
                    {
                        // SPEC 8.5.5, 23.1.2 (rule W, R7-M61; R7-E5 c2-decl): the consumer's use rests on its invalidated source's use, the
                        // evidence it read; it records nothing of its own.
                        this.RestOnPart(consumer.Use, source.Use);
                    }

                    this.inferenceInvalidation.Enqueue(consumer);
                }
            }
        }
    }

    // SPEC 8.6.4: an inference hole's problem: its reason (Reason, an InferenceProblem row), the associated Type's declaration (Related,
    // role 0) with the identity's Contract instance (Instance), the declaration result it read (role 1), the undetermined input or the
    // binder outside the conformance scope (role 2) and another declaration result (role 3); then each value on the way from an
    // excluded source (ProblemReads), as its projection (Instance) at the declaration result that reads the next one, the last at its own,
    // else at the associated Type: a value of another definition (role 4), the current definition's value reached (role 5) or the hole
    // itself (role 6). The list is kept, and starts empty for each hole, so a warm pass allocates none and no earlier hole's facts stay in
    // front.
    private ReadOnlySpan<ProblemFact> InferenceFacts(BoundRequirement identity, AssociatedBinding binding)
    {
        var facts = this.inferenceFacts;
        facts.Clear();
        var at = this.FactSite(identity.Symbol.Declaration);
        facts.Add(new(ProblemFactKind.Reason, at, (long)binding.Problem));
        facts.Add(new(ProblemFactKind.Related, at, 0));
        facts.Add(new(ProblemFactKind.Instance, at, this.report.Keep(identity.Contract.Type!)));
        var source = binding.ProblemSource ?? binding.InferenceSource;
        if (source is not null)
        {
            facts.Add(new(ProblemFactKind.Related, this.FactSite(source.ReturnType ?? source), 1));
        }

        if (binding.ProblemDetail is { } detail)
        {
            facts.Add(new(ProblemFactKind.Related, this.FactSite(detail), 2));
        }

        if (binding.InferenceSource is { } first && !ReferenceEquals(first, source))
        {
            facts.Add(new(ProblemFactKind.Related, this.FactSite(first.ReturnType ?? first), 3));
        }

        for (var i = 0; binding.Problem == InferenceProblem.Dependency && i < binding.ProblemReads!.Count; i++)
        {
            var (read, _, value, role) = binding.ProblemReads[i];
            var result = i + 1 < binding.ProblemReads.Count ? binding.ProblemReads[i + 1].Source : value?.InferenceSource ?? value?.ProblemSource;
            var place = this.FactSite(result?.ReturnType ?? result ?? read.Symbol!.Declaration);
            facts.Add(new(ProblemFactKind.Related, place, role));
            facts.Add(new(ProblemFactKind.Instance, place, this.report.Keep(read)));
        }

        return System.Runtime.InteropServices.CollectionsMarshal.AsSpan(facts);
    }

    // An inference hole's record from its facts: the associated Type's identity and the reason as evidence, its related locations by role
    // (an excluded source's reason names the last value on the way: the definition's own, or one the way does not lead on from).
    private void ReportAssociatedInference(Koto use, Kimi.Diagnostics.DiagnosticCollection? store, int index, in BindingProblem problem)
    {
        var facts = this.report.Facts(index);
        var kind = (InferenceProblem)facts[0].Value;
        var reason = kind switch
        {
            InferenceProblem.Input => "the implementation input key depends on an undetermined associated Type",
            InferenceProblem.Shape => "the declared results have no permitted structural correspondence",
            InferenceProblem.Scope => "the declared result contains a Type, length or Origin binder outside the conformance scope",
            InferenceProblem.Dependency => facts[^2].Value switch
            {
                6 => "the declared result depends on the value it would determine",
                5 => $"the declared result depends on {ValueText(facts, facts.Length - 1)}, a value inferred for the same definition",
                _ => $"the declared result depends on {ValueText(facts, facts.Length - 1)}, which has no Type here",
            },
            InferenceProblem.Conflict => "declaration results supply conflicting complete Types",
            _ => "no eligible declaration result determines this associated Type",
        };
        var declaration = this.compilation.SyntaxOf(facts[1].Site);
        var name = this.AssociatedIdentityText(facts[2], declaration);
        var shown = 1;
        for (var f = 3; f < facts.Length; f++)
        {
            shown += facts[f].Kind == ProblemFactKind.Related ? 1 : 0;
        }

        var related = new (string Role, Koto At, string? Label)[shown];
        related[0] = ("associated", declaration, name);
        for (int f = 3, r = 1; f < facts.Length; f++)
        {
            if (facts[f].Kind != ProblemFactKind.Related)
            {
                continue; // A Cause (a limit rest's part) is a Binding cause, never shown (the ConstraintCause row).
            }

            var at = this.compilation.SyntaxOf(facts[f].Site);
            related[r++] = facts[f].Value switch
            {
                1 => ("result", at, "declared result of " + DeclaringFunction(at).Name),
                2 => (kind == InferenceProblem.Input ? "input" : "binder", at, kind == InferenceProblem.Input ? "undetermined input Type" : "binder outside the conformance scope"),
                3 => ("result", at, "other declaration result"),
                _ => ("value", at, ValueText(facts, f + 1)),
            };
        }

        use.ReportIn(store, problem.Requirement, problem.Code, evidence: [name, reason], related: related, condition: problem.Condition);

        string ValueText(ReadOnlySpan<ProblemFact> facts, int instance) => DiagnosticTypeName(this.report.Value(facts[instance]));
    }

    // The pass's identification of a requirement in a path, kept on the path (BoundConformancePath.RequirementMatches) until the pass
    // ends; a pending one is identified again, and so is an ambiguous one, whose pairs are known only later (ValidateSignatures). R7-C4 (C4 ruling 19 P1): a request's runs read the kept one too, made before the request
    // (BindHeads) where a binding of the component reads pending, so a kept identification read no held answer and is a function
    // of (path, requirement) for every state; one made inside a request may read a held answer (Provisional) and is never kept, nor is
    // one whose key reads a held part (Unknown, R7-C2e2 e2-5b: it rests on the obligations open where it is made).
    private RequirementMatch IdentifyRequirement(BoundConformancePath path, BoundRequirement identity)
    {
        var identified = path.RequirementMatches ??= new();
        if (MatchIndex(identified, identity) is var known and >= 0 && identified[known].Match.State is not (RequirementMatchState.Pending or RequirementMatchState.Failed or RequirementMatchState.Ambiguous))
        {
            return identified[known].Match;
        }

        var self = this.ConformanceSelf(path);
        var selection = this.RequirementCandidates(path, identity, self);
        var requirement = (FunctionKoto)identity.Symbol.Declaration;
        BindingSymbol? selected = null;
        var matches = 0;
        var repeats = 0; // Of them, the later ones of a pair (SPEC 9.1).
        FunctionKoto? duplicate = null;
        var pending = selection.Pending;
        var unknown = false;
        var failed = false;
        for (var candidate = selection.Member; candidate is not null; candidate = candidate.Next)
        {
            if (candidate.Declaration is not FunctionKoto implementation || !this.Accessible(candidate, path.Scope, receiverType: self))
            {
                continue;
            }

            this.BindHeader(candidate);
            var match = this.MatchesRequirement(requirement, implementation, self, path, selection, out var held);
            pending |= match == ConstraintProof.Unknown && !held;
            unknown |= held;
            failed |= match == ConstraintProof.Error;
            if (match == ConstraintProof.Proven)
            {
                matches++;
                selected = candidate;
                (repeats, duplicate) = this.RepeatsAnother(implementation) ? (repeats + 1, implementation) : (repeats, duplicate);
            }
        }

        var ambiguous = selection.Ambiguous || matches - repeats > 1;
        if (!ambiguous && matches > 1)
        {
            this.ErrorFrom(duplicate!); // SPEC 9.1, 23.1.2: what the Duplicate alone makes ambiguous rests on it.
        }

        var state = ambiguous ? RequirementMatchState.Ambiguous : matches > 1 ? RequirementMatchState.Failed : pending ? RequirementMatchState.Pending
            : unknown ? RequirementMatchState.Unknown : failed ? RequirementMatchState.Failed : selected is null ? RequirementMatchState.Missing : RequirementMatchState.Unique;
        var result = new RequirementMatch(state, selected, selection);
        if (this.inferenceRequest >= 0 || state == RequirementMatchState.Unknown)
        {
            return result;
        }

        if (MatchIndex(identified, identity) is var index and >= 0)
        {
            identified[index] = (identity, result); // The identification above may have stored one for the same requirement.
        }
        else
        {
            identified.Add((identity, result));
        }

        return result;

        static int MatchIndex(List<(BoundRequirement Requirement, RequirementMatch Match)> list, BoundRequirement identity)
        {
            for (var i = 0; i < list.Count; i++)
            {
                if (list[i].Requirement == identity)
                {
                    return i;
                }
            }

            return -1;
        }
    }

    // An identification's state, by precedence Ambiguous > Pending > Unknown > Failed > Missing or Unique: Pending where a candidate's key is
    // not decided yet (8.5.5: an associated Type not inferred yet), Unknown where it reads a held part (SPEC 8.6.3, 8.3.3 Finality; R7-C2e2
    // e2-5b): no evidence, never kept, no inference problem, read as Pending by the conformance's check. Failed where a candidate's key names
    // a failed input, or a Duplicate alone makes two of them match (SPEC 23.1.2): the check's Error, whose cause each reader's own identification joins, so it is made again as Pending is.
    internal enum RequirementMatchState : byte
    {
        Unique,
        Missing,
        Ambiguous,
        Pending,
        Unknown,
        Failed,
    }

    internal enum InferenceProblem : byte
    {
        None,
        Shape,
        Input,

        // SPEC 8.5.5: a source's result reads a value that has no Type with the definition's values held: an excluded one, one that reads
        // the hole itself (a cycle), or one its own definition leaves undetermined (AssociatedBinding.ProblemReads).
        Dependency,
        Scope,
        Conflict,
        Missing,
        Ambiguous,

        // Past OQ2's items (SPEC 8.3.3 Limits): ProblemDetail is the node holding the record the binding rests on: the conformance use
        // holding the component's one record (DecideAtLimit), or a reached limit's record an extraction position's actual part rests on
        // (ExtractAssociatedEvidence; O-639 (e) A4-2).
        Limit,

        // The implementation's limit (PLAN G3554): the binding has evidence that the inference could not judge (AssociatedBinding.Undecided,
        // SettleUndecided). ProblemDetail is the conformance use holding the record, as Limit's, for it and each binding that rests on it.
        Undecided,
    }

    // SPEC 8.5.5 Identification: a requirement's candidates, the members of the conforming Self its name selects; the one lookup
    // identification and discovery's reads read (C4 ruling 17 B1).
    private MemberSelection RequirementCandidates(BoundConformancePath path, BoundRequirement identity, BoundType self)
        => this.LookupMember(self, identity.Symbol.Name, path.Scope, LookupRole.Value, self);

    // A projection a written Type makes on an inferring definition (Discovery), by its owning part (Member: a member, the definition's
    // declaration for its premises, a conditional block's conditions): the definition, the associated Type it names (none: every binding
    // of the definition), and whether it is the subject of another projection (value-dependent: `E.(EC).W.(FC).U`); or, keyed by the
    // declaration, the batch's SCC's reader (a stateless node or an eligibility entry, Associated null, not value-dependent; O-639 (e)
    // Reach r2.0 F1).
    internal readonly record struct WrittenRead(Koto Member, InferenceNode Read, BindingSymbol? Associated, bool Dependent);

    internal readonly record struct RequirementMatch(RequirementMatchState State, BindingSymbol? Member, MemberSelection Selection);

    // A value with no Type that a source of a hole reads at one extraction position (ExtractAssociatedEvidence): the hole's hold index, the
    // value's projection, the source and the run's read before it (-1: none).
    internal readonly record struct InferenceRead(int Hole, BoundType Value, FunctionKoto Source, int Next);

    // An inference source, one extraction position (ExtractAssociatedEvidence): the hole's normal part (Type) of Source's result, what Source
    // wrote at the position the evidence reads it from (Written: at the hole, or the written part of another shape the hole lies in) and
    // the requirement's part there (Required).
    internal readonly record struct AssociatedEvidence(BoundConformancePath Path, BoundRequirement Identity, BoundType Type, FunctionKoto Source, BindingSymbol Requirement, BoundType Written, BoundType Required);

    // The `associatedInference` family's one accessor (DECISIONS BU-220): a conforming Type's batch is kept in its Type's declaration's
    // module at the declaration's SyntaxId (SPEC 8.6.1: a conformance is declared in its Type's declaration, ImplTable's store rule),
    // across passes: ResetAssociatedInference resets each in place, and PrepareAssociatedInference drops one no inference hole needs.
    internal readonly struct InferenceBatches(Binding binding)
    {
        // Every kept batch in G949 D2b-d's d8 order: the source modules by ordinal, then the library, each by ascending id.
        internal FamilyRows<AssociatedInference?> Values => new(binding, static (table, _) => HirTables.In(table).Families.AssociatedInference.Enumerate());

        // The slots the family's columns hold over the compilation's modules (AssociatedMetrics' retained storage).
        internal int Capacity
        {
            get
            {
                var capacity = Slots(binding.Library.Kotonoha.Syntax);
                foreach (var module in binding.compilation.SourceModules)
                {
                    capacity += Slots(module.Syntax);
                }

                return capacity;

                static int Slots(SyntaxTable table) => HirTables.In(table).Families.AssociatedInference.Used + HirTables.In(table).Families.AssociatedInference.Free;
            }
        }

        // A conforming Type's batch, made at its first need.
        internal static AssociatedInference Batch(BindingSymbol type)
            => Own(HirTables.Of(type.Declaration).Families.AssociatedInference.Ref(type.Declaration.SyntaxId) ??= new(type), type)!;

        // An enumerated batch's row: present, so the write carves nothing.
        internal static void Remove(AssociatedInference batch) => HirTables.Of(batch.Type.Declaration).Families.AssociatedInference.Ref(batch.Type.Declaration.SyntaxId) = null;

        internal bool TryGetValue(BindingSymbol type, [NotNullWhen(true)] out AssociatedInference? batch)
            => (batch = Own(type.Declaration.SyntaxOwner is { } table ? HirTables.In(table).Families.AssociatedInference.Get(type.Declaration.SyntaxId) : null, type)) is not null;

        // A declaration's row is its Type symbol's, the one a path names (a container's symbol row): any other symbol of the declaration
        // reaching it is a broken contract (DECISIONS BU-220's symbol rule).
        private static AssociatedInference? Own(AssociatedInference? batch, BindingSymbol type)
            => batch is null || ReferenceEquals(batch.Type, type) ? batch
                : throw new InvalidOperationException($"`{type.Name}` reads the inference batch of `{batch.Type.Name}` (InternalInvariant; DECISIONS BU-220).");
    }

    // Discovery's graph (Binding.AssociatedInference.Discovery; O-639 (e) A1c): a node is an inferring definition (AssociatedInference), a
    // held fact (HeldEntry) or a stateless node (ClosureNode, HeldClause: Reads only, no state; O-639 (e) Reach r2.0); the nodes it can
    // read, its Tarjan state and its component, set again each pass.
    internal abstract class InferenceNode
    {
        internal abstract BindingSymbol Type { get; }

        internal List<InferenceNode> Reads { get; } = new();

        // The declared conformances of its SCC's definitions that infer nothing, where it is the SCC's reader: its component's runs, and
        // later ones, may prove them, so their requirements' heads are bound before its request, as an inferring definition's are, when
        // every value that they name outside it is published.
        internal List<BoundConformancePath> Asked { get; } = new();

        internal int Index { get; set; }

        internal int Low { get; set; }

        internal int Cursor { get; set; }

        internal int Visit { get; set; }

        internal bool OnStack { get; set; }

        internal int Component { get; set; } = -1;

        // Its vertex in the open request's value graph (DiscoverValues): a held entry's hold-space index (RunComponent), a stateless node's
        // index after the hold space; else -1. A batch's vertices are its bindings' (FirstEntry..EntryEnd).
        internal int RequestIndex { get; set; } = -1;
    }

    internal sealed class AssociatedInference(BindingSymbol type) : InferenceNode
    {
        internal override BindingSymbol Type { get; } = type;

        // Whether its component's request has ended: its bindings are published (Complete). R7-C4: no batch is open; availability is
        // the request's (Binding.AssociatedInference.Demand), never a batch state.
        internal bool Published { get; set; }

        internal bool Active { get; set; }

        internal List<BoundConformancePath> Paths { get; } = new();

        internal Dictionary<BindingSymbol, List<AssociatedEvidence>> Evidence { get; } = new(ReferenceEqualityComparer.Instance);

        internal Dictionary<(BoundConformancePath Path, BoundType Type), bool> Holes { get; } = new();

        // The walk's visited positions (ExtractAssociatedEvidence): what each record keeps but the hole's normal part, the anchor included.
        internal HashSet<(BoundType Required, BoundType Actual, BoundType Written, BoundType? Anchor)> Pairs { get; } = new();

        // The implementation whose result the extraction in progress walks (AssociatedEvidence.Source).
        internal FunctionKoto? Source { get; set; }

        // The requirement whose identified implementation Source is (AssociatedEvidence.Requirement: a source is a path's requirement).
        internal BindingSymbol? Requirement { get; set; }

        internal HashSet<BoundType> ProblemTypes { get; } = new(ReferenceEqualityComparer.Instance);

        // Each projection on an inferring definition its members' written Types and its premises make, per owning part (Discovery: a
        // binding's reads are its sources' candidates' and the premises its runs read), and its SCC's reader keyed by its declaration (O-639
        // (e) Reach r2.0 F1), and, while its component's request is open, its bindings' range in the request's entries.
        internal List<WrittenRead> MemberReads { get; } = new();

        internal int FirstEntry { get; set; }

        internal int EntryEnd { get; set; }

        // A run (R7-C4, Binding.AssociatedInference.Demand): the hold it collects under, whether it records the problems (the root's
        // frozen run), each hole's usable positions with their normal Types; the batch's pool of runs, rented per request.
        internal int Hold { get; set; }

        internal bool Records { get; set; }

        // The binding whose own run this is (its sources only; C4 ruling 11), or -1 for the definition's run; the definition's run of
        // the same hold with the definition's bindings held, which normalizes the requirements' Types (itself for a definition's run).
        internal int Owner { get; set; } = -1;

        internal AssociatedInference? Frozen { get; set; }

        // The run's last read of a value with no Type under its hold, the head of its list (Binding's inferenceReads), or -1.
        internal int ValueReads { get; set; } = -1;

        // Whether a source that the run has left read a state with no answer (NextSource).
        internal bool Waits { get; set; }

        internal Dictionary<AssociatedBinding, List<(AssociatedEvidence Source, BoundType Type)>> Usable { get; } = new(ReferenceEqualityComparer.Instance);

        internal List<AssociatedInference> RunPool { get; } = new();

        internal int RunsRented { get; private set; }

        // A run of this batch, from its pool (kept across passes, at most InferenceRunsKept runs), empty; given back by ReturnRun in the
        // reverse order of renting (C4 ruling 15 (a)).
        internal AssociatedInference RentRun()
        {
            if (this.RunsRented == this.RunPool.Count)
            {
                this.RunPool.Add(new AssociatedInference(this.Type));
            }

            var run = this.RunPool[this.RunsRented++];
            run.Holes.Clear();
            run.Pairs.Clear();
            run.ProblemTypes.Clear();
            run.Source = null;
            run.Requirement = null;
            run.ValueReads = -1;
            run.Waits = false;
            run.Component = this.Component;
            foreach (var evidence in run.Evidence.Values)
            {
                evidence.Clear();
            }

            foreach (var usable in run.Usable.Values)
            {
                usable.Clear();
            }

            return run;
        }

        // The state or publication a run serves is answered (C4 ruling 15 (a)): the run goes back to the pool, then the frozen run it
        // read when that is another; each is the last rented.
        internal void ReturnRun(AssociatedInference run)
        {
            for (var next = run; next is not null;)
            {
                if (this.RunsRented == 0 || !ReferenceEquals(this.RunPool[this.RunsRented - 1], next))
                {
                    throw new InvalidOperationException("A run is returned out of its renting order (InternalInvariant; R7-C4).");
                }

                this.RunsRented--;
                var frozen = next.Frozen;
                next.Frozen = null;
                next = ReferenceEquals(frozen, next) ? null : frozen;
            }
        }

        // The request's end (C4 ruling 15 (d)): the pool keeps at most InferenceRunsKept runs for the next pass.
        internal void KeepRuns()
        {
            this.RunsRented = 0;
            if (this.RunPool.Count > InferenceRunsKept)
            {
                this.RunPool.RemoveRange(InferenceRunsKept, this.RunPool.Count - InferenceRunsKept);
            }
        }
    }

    // How ReadHoles reads a source: whether it enters a requirement's part, which holds no hole otherwise; what stands for a projection in
    // the way, or none where nothing is known below it; and the part at a hole, true where the reader needs no further one.
    private interface IHoleReader
    {
        bool Enters(BoundConformancePath path, BoundType required);

        BoundType? Follow(BoundConformancePath path, BoundRequirement identity, BoundType part);

        bool Take(BoundType part);
    }

    // InferredEvidence's reader: the source as formed, each part in its head's form, and the parts at the holes joined into the image.
    private struct ImageReader(Binding binding, AssociatedInference batch, BoundType normal, uint joins) : IHoleReader
    {
        internal BoundType? Image { get; private set; }

        internal readonly uint Joins => joins;

        public readonly bool Enters(BoundConformancePath path, BoundType required) => binding.ContainsInferenceHole(batch, path, required);

        public readonly BoundType? Follow(BoundConformancePath path, BoundRequirement identity, BoundType part)
            => binding.HeadForm(binding.HeadScope(path, identity), part);

        public bool Take(BoundType part)
        {
            this.Image = this.Image is { } image ? binding.JoinEvidence(image, part, normal, joins) : part;
            return false;
        }
    }
}
