// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// The one enumeration of a signature part's well-formedness premises (WellFormedPremises; SPEC 8.1.1, 15.3.3, 15.3.7, 15.6.1, 15.6.4
// step 3; R7-O1 d, which replaced the six-valued visit).
// Responsibility: each relation a well-formed part assumes and each use proves: every Origin a borrow layer stores below it outlives that
// layer's Origin (a pair layer's slot in its binder's borrow cases: WellFormedLayer, StoredSlot), and each declared clause of its Types,
// substituted with the Origins of its occurrence, in the order the walk meets them. A signature part is walked as the premise is formed:
// never into a nested Function Type above a borrow layer (AddResultPremises), and below one into a held Function Type's closed signature
// (StoredSignature), in a whole-contract comparison too (EnterStored; PLAN G1337); beside an Evidence
// position's own Type, which is well formed, only where the fit replaced an Origin, below a raw Borrow's own layer, which its formation does
// not state (EndsAtAnchor), or below a layer whose Origin the fit replaced at a contravariant position, which that Type does not bound
// (NextPart). Each part takes the call's binding first, then the structure (PatternPart): a pair occurrence with a slot of its
// own (an application, an annotated original) is what the call's binding of its binder forms over its own target and slot; a slot, wherever
// the binding leaves one, is its solution, above every layer walked only beside such a Type, whose solution its contributor proves
// otherwise (R1, DECISIONS BU-99), and below a layer at every position; a projection over a constructed subject is its binding likewise
// (BoundSubject). A premise is stated in the callee pattern's own terms (Longer, Outer; none where the walk reads a slot's solution)
// and checked in the use's (Value, Substituted): no comparison meets a pattern Origin with a solution's, so a recursive call's two sets of
// Origins never meet.
// Input: the pattern part, the call's or the comparison's substitution (its binding of the pattern's pairs; default for a walk whose
// pattern is the Type at the use, in one set of terms), the Type it stands for at the use (the pattern itself or its substitution, never
// the class form of the use's view: under an identity premise that form has another shape than the pattern; PLAN G2227) and the table
// that form was read in (ClassForm's `classes`: a selected call's; none where no form was read), the argument's own Type beside it, the
// subject (WellFormedSubject, with the definition whose signature it is of, if any), the use, and the Callable comparison the walk is made in, its solve's
// bounds included, whose scope gives a pair layer's cases (RelationScope; default outside one).
// Output: WellFormedPremise items, a stored relation or a clause; the entries consume them (Binding.ResultPremises.cs): a whole-contract
// comparison proves each (Prove, Instance), a call's inference bounds by each or drops it again, and a selected call obliges each.
// Invariants: lazy: an item is formed when MoveNext reaches it, so what a consumer adds between items (a bound, an obligation) is seen
// by the holds after it, in the walk's order. A relation is held, and never an item, where it holds by itself, where the argument's
// kept Origin satisfies it, or where the result's definition proves it without its result premise (DefinitionProves), but a selected
// call's clauses (WellFormedSubject).
// One query of wellFormedParts per enumeration and one per borrow layer's stored walk, a frame above it: a pattern part met again beside
// the same argument part and substituted part is skipped (DECISIONS BU-132, R4-M164 U1e), as its first meet, complete in the query,
// gave its premises, each of which the consumers keep once; so a pattern part is walked at most once per distinct argument part beside
// it and change of its substituted part between consecutive meets of that pair, and whether that bounds a form whose argument parts
// alternate beside a shared pattern part is unshown (PLAN G387). One premise session from construction to Dispose (PLAN G778). The
// frames are Binding's scratch (wellFormedFrames), one stack per nesting level, returned at Dispose.
// An unresolved projection below a layer is one question, the one atom for what it stores (OwnedOrigin; SPEC 15.2.3; PLAN G2264), and no
// item where the whole is held (StatedWhole); but a solve's bound over one that names an unfixed or quantified Origin (FixedNodes) is asked by
// its parts (SPEC 15.2.3's forward implication), since no instance images an Origin inside an atom. Beside the
// evidence of a call's bounds or of a binding without a written Type, a projection there is the evidence's own, which is well formed: it
// fits only itself, its arguments invariant.
// Must not: judge, record, oblige or bound: a verdict and its consequence are the consumer's.
public sealed partial class Binding
{
    // The pattern parts one enumeration met, and those one borrow layer's stored walk met, each beside its argument part, with the
    // substituted part it last met that pair with (DECISIONS BU-55, BU-132, R4-M164 U1e).
    private readonly TypeMemo<(BoundType Pattern, BoundType? Argument), BoundType> wellFormedParts = new();

    // The enumerations' frame stacks: a consumer may begin another enumeration between the items of one.
    private readonly ScratchBuffers<WellFormedFrame> wellFormedFrames = new();

    // Whose well-formedness premises an enumeration reads: an input's, which no other premise of the definition replaces (its Types' own
    // clauses included); the result a definition assumes (AssumesResult) in a whole-contract comparison, whose definition may prove each
    // relation without the premise; a selected call's result, the same, but with every clause of its Types, which are the call's where
    // they are relations of the body (RequireClause), whatever premise the definition proves one from; a part that a requirement writes, as its
    // conformance's comparison assumes it (AddDeclaredPart): what each call owes for it, as an input's; the Type that a body's binding
    // takes without a written one, or a Closure carries (FormInferredType, RelateCarriedAnchors), as pattern and Type alike; or a Type in
    // its callee's own terms, whose relations bound that call's solve: in a recursive call those are the body's terms too, so a premise at
    // the use says nothing of them (NextStored).
    private enum WellFormedSubject : byte
    {
        Input,
        NamedResult,
        CallResult,
        Requirement,
        InferredType,
        Bounds,
    }

    // SPEC 13.5.5 (PLAN G2134): two pair layers are shaped alike whatever their representation (TryPairLayer: the original or its
    // annotated occurrence, an application), and so are two other Types of one kind and arity; the walk reads their parts (Part).
    private static bool Shaped(BoundType pattern, BoundType type)
        => TryPairLayer(pattern, out _, out _) ? TryPairLayer(type, out _, out _)
            : !TryPairLayer(type, out _, out _) && pattern.Kind == type.Kind && pattern.Components.Count == type.Components.Count;

    private static bool SameLayer(BoundType actual, BoundType result) => Shaped(actual, result) && actual.OriginArguments.Count == result.OriginArguments.Count;

    // Whether a query of an enumeration meets a pattern part beside these parts for the first time; a Type at the use that is a leaf, or
    // stores no Origin, is cheaper to walk again than to record.
    private static bool FirstMet(TypeMemo<(BoundType Pattern, BoundType? Argument), BoundType> parts, BoundType pattern, BoundType result, BoundType? actual, uint query)
    {
        if (result.Components.Count == 0 || !result.StoresOrigin)
        {
            return true;
        }

        if (parts.TryGet((pattern, actual), query, out var met) && ReferenceEquals(met, result))
        {
            return false;
        }

        parts.Set((pattern, actual), query, result);
        return true;
    }

    // A well-formedness premise: a relation a borrow layer stores, `Longer outlives Outer` in the pattern (none where the walk reads a
    // slot's solution) and `Value outlives Substituted` at the use, required in the Semantics cases Condition (None for every case), stored
    // in Type; or a declared clause of Type (Clause), its ends in the same two pairs of terms, an equality where Equality.
    private readonly record struct WellFormedPremise(
        BoundOrigin? Longer, BoundOrigin? Outer, BoundOrigin Value, BoundOrigin Substituted, BorrowPattern Condition, BoundType Type, Koto? Clause, bool Equality)
    {
        internal BoundType? Projection { get; init; } // The bound projection the stored end was read in (WellFormedFrame.Projection).

        internal OriginPremiseRule? Rule { get; init; } // The clause's own (OriginRelation.Rule).

        internal BindingSymbol? Layer { get; init; } // The clause's own, or the pair whose own layer stores the relation (OriginRelation.Layer).

        // The stored end in the callee's terms, or null: an end read without a pattern end is the callee's where the bound projection names it
        // (Names). Only a call's solve asks (CallBound), whose binding still holds the callee's Origin; the walk itself names none,
        // since its rows after the solve would skip a pattern end that the definition proves, though it is the caller's in a recursive call.
        internal BoundOrigin? Stored => this.Longer ?? (this.Projection is { } projection && Names(projection, this.Value) ? this.Value : null);

        // SPEC 8.2.3, 15.2.3 (PLAN G2227): whether a bound projection, or a projection its subject goes through, names `end` or an operand of it as
        // an Origin argument, itself or in an argument that is a meet: the callee's own Origin, which the projection's binding holds until the
        // call's solve substitutes it. Every other Origin of the binding is its subject's, so the caller's.
        internal static bool Names(BoundType type, BoundOrigin end) => type is { Kind: BoundTypeKind.AssociatedProjection, Components: [var subject, ..] } &&
            (Names(subject, end) || type.OriginArguments.Any(x => ContainsOrigin(x, end) || end.Operands.Any(y => ContainsOrigin(x, y))));
    }

    // A part of an enumeration's walk: a pattern part as the walk reads it (PatternPart; none inside a slot's solution) beside its Type at
    // the use and the argument part beside them, above a borrow layer or below one (Stored), with the step it resumes at and, above a
    // layer, the next of the clauses its Type adds (NextClause), and the same clause of the pattern part (PatternClauses).
    private record struct WellFormedFrame(BoundType? Pattern, BoundType Type, BoundType? Argument, bool Stored)
    {
        internal ClauseCursor Clauses;

        internal ClauseCursor PatternClauses;

        internal BoundType? Projection { get; init; } // The pattern's projection whose binding the part lies in (BoundSubject), or null.

        internal bool Signature { get; init; } // Below a layer, whether the part lies in a held Function Type's signature.

        internal OriginVariance Variance { get; init; } // Above a layer, beside an argument part, the part's polarity (SPEC 15.3.5).

        internal bool Covered { get; init; } // Above a layer, whether the argument part's own well-formedness covers the Type's declared relations (TypeClauses).

        internal int Step { get; set; }

        internal int Operand { get; set; } // The next operand of the meet that the step reads by operands (Premise).
    }

    // A walk's parts (WellFormedPremises.Parts) as a `foreach`.
    private ref struct FormedParts(WellFormedPremises walk)
    {
        private WellFormedPremises walk = walk;
        private BoundType part = null!;

        public readonly BoundType Current => this.part;

        public readonly FormedParts GetEnumerator() => this;

        public bool MoveNext() => this.walk.NextFormed(out this.part);

        public readonly void Dispose() => this.walk.Dispose();
    }

    private ref struct WellFormedPremises
    {
        private readonly Binding binding;
        private readonly WellFormedSubject subject;
        private readonly Koto? definition;
        private readonly Koto use;
        private readonly CallableInstance comparison;
        private readonly CallSubstitution pairs;
        private readonly IdentityClasses? classes;
        private readonly OriginPremiseSession? session;
        private readonly uint query;
        private WellFormedFrame[] frames;
        private int depth;

        // The borrow layer whose stored walk runs: its Origin in the pattern and at the use, the cases it exists in, the pair it is the own layer of, its query.
        private (BoundOrigin? Outer, BoundOrigin Substituted, BorrowPattern Condition, BindingSymbol? Pair, uint Query) layer;

        internal WellFormedPremises(
            Binding binding, BoundType pattern, in CallSubstitution pairs, BoundType type, IdentityClasses? classes, BoundType? argument, WellFormedSubject subject, Koto? definition, Koto use, in CallableInstance comparison)
        {
            this.binding = binding;
            this.subject = subject;
            this.definition = definition;
            this.use = use;
            this.comparison = comparison;
            this.pairs = pairs;
            this.classes = classes;
            this.session = binding.OpenPremiseSession();
            this.query = binding.wellFormedParts.Begin(binding.storageVersion);
            this.frames = binding.wellFormedFrames.Rent(16);
            this.EnterPart(pattern, type, argument, OriginVariance.Covariant, projection: null);
        }

        public WellFormedPremise Current { readonly get; private set; }

        internal readonly WellFormedSubject Subject => this.subject;

        internal readonly Koto? Definition => this.definition;

        // SPEC 15.6.1, 15.6.4 step 3: the walk read for the Types it meets in place of their relations: each part but one of a
        // held Function Type's signature, whose inputs are that signature's premises and whose result is judged where it occurs (15.3.4).
        internal readonly FormedParts Parts => new(this);

        // Whether the argument's Type is the evidence itself (a call's bounds, a body's inferred Type), not a Type the use's fit relates:
        // it keeps no premise (NextStored), holds a projection's atom by its place (StatedWhole) and spares no clause (TypeClauses).
        private readonly bool ArgumentIsEvidence => this.subject is WellFormedSubject.Bounds or WellFormedSubject.InferredType;

        public readonly WellFormedPremises GetEnumerator() => this;

        public bool MoveNext()
        {
            while (this.depth > 0)
            {
                ref var frame = ref this.frames[this.depth - 1];
                if (frame.Stored ? this.NextStored(ref frame) : this.NextPart(ref frame))
                {
                    return true;
                }
            }

            return false;
        }

        // Ends the enumeration's queries: its last layer's, if any, then its own.
        public readonly void Dispose()
        {
            if (this.layer.Query != 0)
            {
                this.binding.wellFormedParts.End(this.layer.Query);
            }

            this.binding.wellFormedParts.End(this.query);
            this.binding.wellFormedFrames.Return(this.frames, clearArray: true);
            this.session?.Close();
        }

        // The next of Parts. A walk gives its parts or its relations (MoveNext), never both.
        internal bool NextFormed(out BoundType part)
        {
            while (this.depth > 0)
            {
                ref var frame = ref this.frames[this.depth - 1];
                var step = frame.Step++;
                if (step != 0)
                {
                    this.EnterComponent(ref frame, step - 1);
                }
                else if (!frame.Signature)
                {
                    part = frame.Type;
                    return true;
                }
            }

            part = null!;
            return false;
        }

        // Whether `argument` has `type`'s Origin arguments, which alone its declared relations and its containers' clauses read (NextClause).
        private static bool SameOriginArguments(BoundType type, BoundType? argument)
        {
            if (argument is null)
            {
                return false;
            }

            Span<BoundOrigin> one = [BoundOrigin.Static];
            Span<BoundOrigin> other = [BoundOrigin.Static];
            var origins = OccurrenceOrigins(type, one);
            var arguments = OccurrenceOrigins(argument, other);
            for (var i = 0; i < origins.Length; i++)
            {
                if (!ReferenceEquals(origins[i], arguments[i]))
                {
                    return false;
                }
            }

            return true;
        }

        // SPEC 8.1.2: a pair occurrence with an outer-Origin slot of its own: an application `s/U`, or the original annotated `s/T during b`
        // (one Annotation rule for both); the original `s/T` is the pair's binding itself.
        private static bool OwnSlot(BoundType? pattern)
            => pattern is { Kind: BoundTypeKind.SemanticsApplication } or { Kind: BoundTypeKind.Parameter, Origin: not null, Symbol.Kind: BindingSymbolKind.SemanticsTarget };

        // A Type slot that a substitution replaces: a Type parameter, an original `s/T` or a pair target `T`.
        private static bool IsSlot(BoundType? pattern)
            => pattern is { Kind: BoundTypeKind.TargetProjection } || (pattern is { Kind: BoundTypeKind.Parameter } && !OwnSlot(pattern));

        // The parts a stored walk enters (PartCount), and those of an unresolved projection that NextStored asks by its parts: its subject
        // and its Contract reference (SPEC 15.2.3).
        private static int StoredParts(BoundType shape) => shape.Kind == BoundTypeKind.AssociatedProjection ? shape.Components.Count : PartCount(shape);

        // SPEC 8.1.2, 15.6.4 step 3 (PLAN G2094, G2130): a pattern part beside its Type at the use `type`, as the walk reads it, in the callee
        // pattern's own terms: the call's binding first, then the structure. A pair occurrence with a slot of its own (OwnSlot) whose binder
        // the call binds is the Type that binding forms over the occurrence's own target (TryPairLayer: U, or the pair's T) and slot
        // (ApplySemantics: a layer of its Semantics, an application of a caller's pair, a family case by case, or the occurrence itself where
        // s is left to s), never the frame Type; an owner binding gives the target, formed in turn. Then a slot (`slot`; IsSlot), wherever
        // the binding leaves one, is its solution: no pattern Origin in a walk with a substitution (null), the Type at the use in one
        // without (its pattern is that Type). OwnSlot reads the occurrence's own representation (SPEC 8.1.2's annotation), never what the
        // binding formed, which is read from the binding alone. `projection`: the bound projection that the part lies in, the part's own included.
        private readonly BoundType? PatternPart(BoundType? pattern, BoundType type, ref BoundType? projection, out bool slot)
        {
            while (OwnSlot(pattern) && TryPairLayer(pattern, out _, out var target) && this.pairs.Binder is not null &&
                this.pairs.Slot(pattern!.Symbol, out var column, out _) is var index && (uint)index < (uint)column.Length && column[index] is { } whole)
            {
                pattern = this.binding.ApplySemantics(whole, target, pattern.Origin, this.binding.RelationScope(this.use, this.comparison)) ?? pattern;
                if (!ReferenceEquals(pattern, target))
                {
                    break;
                }
            }

            var bound = this.BoundSubject(pattern) is not null && type.Kind is not (BoundTypeKind.AssociatedProjection or BoundTypeKind.RestedProjection);
            projection = bound ? pattern : projection;
            slot = bound || IsSlot(pattern);
            return !slot ? pattern : this.pairs.Binder is null ? type : null;
        }

        // SPEC 8.2.3 (PLAN G2227): the subject of an associated projection `pattern`, the root of a chain, as the call's binding makes it, where
        // that is a constructed Type or identical with one in the table the Type at the use was formed in (`classes`: its identity class's
        // Member there, read without closing the subject again): then the projection is its binding there, the Type formed at its position,
        // unless that is itself a projection, which has nothing to read. Over an abstract subject (null) the instance keeps the projection,
        // and the walk asks its atom (SPEC 15.2.3; StatedWhole); nothing is asked of the Contract solver here.
        private readonly BoundType? BoundSubject(BoundType? pattern)
            => pattern is not { Kind: BoundTypeKind.AssociatedProjection, Components: [var subject, ..] } || this.pairs.Binder is null ? null
                : subject.Kind == BoundTypeKind.AssociatedProjection ? this.BoundSubject(subject)
                : this.binding.Substitute(subject, this.pairs) is { } bound &&
                    (bound.IsAbstract ? this.binding.MemberOf(bound, this.classes) : bound) is { IsAbstract: false } constructed ? constructed : null;

        // A part above a borrow layer, as the walk meets it. A slot of the pattern (after the call's binding: PatternPart) is its
        // contributor's beside no argument, and beside an Evidence position's own Type the walk goes on over the slot's solution,
        // below a part that writes no Origin itself too (`Sink<T>`; PLAN G2228); a Type that stores no Origin, a nested Function Type and a
        // Type of another shape add nothing, and an argument of another shape covers every position.
        private void EnterPart(BoundType? pattern, BoundType type, BoundType? argument, OriginVariance variance, BoundType? projection)
        {
            this.binding.OriginProofMetrics?.WellFormedPart();
            pattern = this.PatternPart(pattern, type, ref projection, out var slot);
            var shape = pattern ?? type;
            if ((slot && (argument is null || this.ArgumentIsEvidence)) || !type.StoresOrigin || shape.Kind == BoundTypeKind.Function || !Shaped(shape, type))
            {
                return;
            }

            if (argument is not null && !SameLayer(argument, type))
            {
                argument = null;
            }

            // SPEC 8.5.4 (PLAN G2498): the domain of a projection that a declaration's pattern writes is that declaration's own relation
            // (StateDomains), which its use owes with its clauses; a solve reads it in both.
            var stated = pattern is { Kind: BoundTypeKind.AssociatedProjection } && this.pairs.Binder is not null && this.subject != WellFormedSubject.Bounds;
            var clauses = this.TypeClauses(pattern, type, argument, stated, out var covered);
            this.Push(new(pattern, type, argument, Stored: false) { Projection = projection, Clauses = clauses, PatternClauses = clauses.Declaration is null || pattern is null ? default : ClausesOf(pattern), Variance = variance, Covered = covered });
        }

        // A part below a borrow layer: a layer stores every Origin its stored Type holds, a slot's solution included (SPEC 8.1.1, 15.3.7;
        // DECISIONS BU-99). A pair layer of the pattern stores what its formation stores (PatternPart), any other layer only beside the same
        // shape. A held Function Type stores its fixed Origins, never its per-call ones (SPEC 15.2.3, 15.3.4): its Type, its pattern part and
        // the argument part beside them are read as StoredSignature gives them (DECISIONS BU-73's one reading, StoredOrigins' too), so each
        // use proves the part its definition assumes (SPEC 15.6.1, 15.6.4 step 3; PLAN G269 (C)), a whole-contract comparison too, over its
        // solution of the implementation's call Origins (SPEC 15.3.7; the owner's O-802 (A); PLAN G1337).
        private void EnterStored(BoundType? pattern, BoundType type, BoundType? argument, bool signature, BoundType? projection)
        {
            this.binding.OriginProofMetrics?.WellFormedPart();
            var held = type.Kind == BoundTypeKind.Function;
            type = this.binding.StoredSignature(type);
            pattern = this.PatternPart(pattern, type, ref projection, out _) is { } part ? this.binding.StoredSignature(part) : null;
            var shape = pattern ?? type;
            if (!type.StoresOrigin || !Shaped(shape, type))
            {
                return;
            }

            argument = argument is null ? null : this.binding.StoredSignature(argument);
            if (argument is not null && !SameLayer(argument, type))
            {
                argument = null;
            }

            this.Push(new(pattern, type, argument, Stored: true) { Projection = projection, Signature = signature || held });
        }

        // The clauses a part's Type adds (SPEC 15.3.3, 15.6.1; NextClause), less those the argument part's own well-formedness covers: beside
        // the same Origin arguments (SameOriginArguments; `covered`), its declared relations and its containers' clauses, and its rows that
        // read its Type arguments (ReadsTypeArguments; NextPart asks FormationOf) only beside the same Type, its Type arguments included
        // (O-866 (A)): `Rf<ref/i32 during a>{z}` owes `a outlives z` beside `Rf<ref/i32 during static>{z}`. The conditions of the conformances that its
        // formation uses read its Type arguments too (Evidence). `stated`: its declaration states the rest (a projection's domain).
        private readonly ClauseCursor TypeClauses(BoundType? pattern, BoundType type, BoundType? argument, bool stated, out bool covered)
        {
            covered = !this.ArgumentIsEvidence && SameOriginArguments(type, argument);
            if (covered && ReferenceEquals(type, argument))
            {
                return default;
            }

            var clauses = stated || !this.binding.StatesClauses(type) || (covered && !this.binding.ReadsTypeArguments(type)) ? default : ClausesOf(type);
            return clauses with { Evidence = this.Evidence(pattern, type) };
        }

        // SPEC 15.6.1, 15.6.4 step 3, 8.6.1 (DECISIONS R7-M460; PLAN G2242): the conditions of the conformances that the part's formation uses as
        // evidence, the last of its Type's clauses (NextClause): what the use owes; for the bounds of a solve what the pattern gives, in the
        // callee's terms, since a condition on a Type argument's Origins bounds none of its Origins (O-831 (B)). Those of a part that the
        // definition writes are its clauses (StateEvidence), owed with its others and chosen by no use again; a slot's solution is the use's.
        // Before the pass publishes them, a declaration's comparison owes none: a conformance is verified again after the bodies
        // (ValidateConformances).
        private readonly List<OriginRelation>? Evidence(BoundType? pattern, BoundType type)
        {
            if (this.subject == WellFormedSubject.Bounds)
            {
                return pattern is null ? null : this.binding.BoundingEvidence(pattern, this.definition ?? this.pairs.Binder, this.pairs, this.use, this.comparison);
            }

            if (this.subject == WellFormedSubject.Requirement)
            {
                return null; // Its declaration states them, and the comparison takes them with its other clauses (AddStatedPremises).
            }

            var (stated, published) = (pattern is not null && this.definition is not null, this.binding.publishesConditions is not null);
            return (published ? stated : InComparison(this.comparison) && !this.binding.formingBody.IsBody) ? null : this.binding.OwedEvidence(type, this.use, this.comparison, stated);
        }

        // One step of a part above a borrow layer: its Type's next clause, in the pattern part's terms (the same clause of the pattern
        // part; none inside a slot's solution) and the use's, unless a comparison's definition proves it without its result premise, then
        // the stored walk of the layer it forms at the use, then its components; whether the step formed an item. The layer is the one the
        // substituted part forms (WellFormedLayer), its pair layer's slot in the borrow cases its binder has in the enumeration's relation
        // (its comparison's scope, else the use's: RelationScope).
        // What an argument stores below a raw Borrow's own layer is no evidence, whatever layer the parameter has: nobody stated that it
        // outlives the anchor (EndsAtAnchor), so the call states what its parameter needs. The same holds of a comparison's required input
        // over an anchor, whose relations the comparison then proves. At a contravariant position (SPEC 15.3.5) the fit makes the
        // substituted layer's Origin outlive the argument's, so what the argument stores is evidence only where the two are one Origin
        // (PLAN G2228).
        private bool NextPart(ref WellFormedFrame frame)
        {
            var pattern = frame.Pattern;
            if (this.binding.NextClause(frame.Type, ref frame.Clauses, this.use, this.comparison, out var clause))
            {
                if (clause.Rule == OriginPremiseRule.Evidence)
                {
                    // No premise of the definition proves it for the use (SPEC 15.6.1); as a bound it is the callee's, as a layer's relation is.
                    this.Current = this.subject == WellFormedSubject.Bounds
                        ? new(clause.Longer, clause.Shorter, clause.Longer, clause.Shorter, clause.Condition, frame.Type, null, clause.Equality) { Rule = clause.Rule, Layer = clause.Layer }
                        : new(null, null, clause.Longer, clause.Shorter, this.Case(clause.Condition), frame.Type, clause.Syntax, clause.Equality) { Rule = clause.Rule, Layer = clause.Layer };
                    return true;
                }

                if (frame.Covered && this.binding.FormationOf(frame.Clauses) is null)
                {
                    return false; // A declared relation that the argument part's own well-formedness covers (TypeClauses).
                }

                // The pattern part's same row: one declaration, one position (a formation row the use selects no case of is skipped at
                // both, since the pattern's argument for its binder is the use's own or what the call's binding replaces).
                var own = (OriginRelation?)null;
                if (pattern is not null && frame.PatternClauses.Declaration is not null)
                {
                    // A pair-slot clause's counterpart is the pattern part's row (S6): its longer end holds the owned atom whose image at
                    // the use the slot is an operand of, so its consumer reads the use's end (CallBound's HoldsOwnedAtom arm).
                    // The pattern's binders and projections are the callee's, so its row is read under the callee's premises (SPEC 8.2.3),
                    // never under those of the use, where another premise may hold of the same name.
                    frame.PatternClauses = new(frame.Clauses.Declaration, frame.Clauses.Next - 1, 0);
                    own = this.binding.NextClause(pattern, ref frame.PatternClauses, this.definition ?? this.pairs.Binder ?? this.use, default, out var stated) && frame.PatternClauses.Next == frame.Clauses.Next ? stated
                        : throw new InvalidOperationException($"The pattern `{pattern}` does not state the clause of `{frame.Type}` at its position (InternalInvariant; O-757).");
                }

                if (this.subject == WellFormedSubject.NamedResult && own is { } relation && this.DefinitionProves(relation.Longer, relation.Shorter, BorrowPattern.None) &&
                    (!relation.Equality || this.DefinitionProves(relation.Shorter, relation.Longer, BorrowPattern.None)))
                {
                    return false;
                }

                this.Current = new(own?.Longer, own?.Shorter, clause.Longer, clause.Shorter, this.Case(clause.Condition), frame.Type, clause.Syntax, clause.Equality) { Layer = clause.Layer };
                return true;
            }

            var shape = pattern ?? frame.Type;
            var step = frame.Step++;
            if (step == 0)
            {
                var at = new UseScope(this.use);
                if (PartCount(shape) != 0 && this.binding.OuterOrigin(shape) is not null && this.binding.WellFormedLayer(frame.Type, ref at, this.comparison) is { } formed)
                {
                    if (this.layer.Query != 0)
                    {
                        this.binding.wellFormedParts.End(this.layer.Query); // The previous layer's stored walk has ended.
                    }

                    var outer = pattern is null ? null : this.binding.OuterOrigin(pattern);
                    this.layer = (outer, formed.Outer, this.Case(formed.Condition), OwnLayer(frame.Type), this.binding.wellFormedParts.Begin(this.binding.storageVersion));
                    var evidence = frame.Argument;
                    if (evidence is not null && this.binding.OuterOrigin(evidence) is { } own &&
                        (this.binding.EndsAtAnchor(own, this.use) || (frame.Variance == OriginVariance.Contravariant && !this.SameAtUse(own, formed.Outer, this.layer.Condition))))
                    {
                        evidence = null;
                    }

                    this.EnterStored(pattern is null ? null : Part(pattern, 0), formed.Target, evidence is null ? null : Part(evidence, 0), signature: false, frame.Projection); // The frame moves.
                }

                return false;
            }

            this.EnterComponent(ref frame, step - 1);
            return false;
        }

        // The part `i` of a part above a borrow layer, or the part's end after the last.
        private void EnterComponent(ref WellFormedFrame frame, int i)
        {
            var pattern = frame.Pattern;
            var shape = pattern ?? frame.Type;
            if (i >= PartCount(shape))
            {
                this.depth--;
                return;
            }

            var argument = frame.Argument is null ? null : Part(frame.Argument, i);
            var type = Part(frame.Type, i);
            if (FirstMet(this.binding.wellFormedParts, Part(shape, i), type, argument, this.query))
            {
                var variance = argument is null ? default : ComposeVariance(frame.Variance, ComponentVariance(frame.Type, i, this.binding, this.use, this.comparison));
                this.EnterPart(pattern is null ? null : Part(pattern, i), type, argument, variance, frame.Projection); // The frame moves.
            }
        }

        // One step of a part below a borrow layer: the Origin it stores itself, then its Origin arguments and its components (EnterStored
        // entered only a part shaped as its Type); whether the step formed an item. A pair layer's slot, the implicit `o` of an original
        // `s/T` included, is stored only in its binder's borrow cases; at a use it is the slot its substitution stores: a borrow's Origin, a
        // caller's pair slot in that pair's borrow cases, and none for a value binding, which leaves the relation vacuous (SPEC 8.1.1, 8.1.2,
        // 15.6.5). An inferred Type's part that is a layer in every case ends the walk below it: its own walk (NextPart) relates what it
        // stores to it, so a chain of n borrows has one relation per layer, not n of them.
        private bool NextStored(ref WellFormedFrame frame)
        {
            var pattern = frame.Pattern;
            var type = frame.Type;
            var shape = pattern ?? type;
            var argument = frame.Argument;
            var kept = this.ArgumentIsEvidence ? null : argument;
            var arguments = Math.Min(shape.OriginArguments.Count, type.OriginArguments.Count);
            var step = frame.Step++;
            if (step == 0)
            {
                var at = new UseScope(this.use);
                if (this.subject == WellFormedSubject.InferredType && !frame.Signature && this.binding.WellFormedLayer(type, ref at, this.comparison) is { Condition.IsNone: true })
                {
                    this.depth--;
                }

                return this.binding.OuterOrigin(shape) is { } origin && this.binding.StoredSlot(type, ref at, out var slot, this.comparison) is { } value &&
                    this.Premise(ref frame, pattern is null ? null : origin, value, kept is null ? null : this.binding.OuterOrigin(kept), this.Case(slot));
            }

            if (step == 1)
            {
                // SPEC 15.2.3, 15.6.1, 15.6.4 (PLAN G2134, G2863): an abstract Type's owned atom, stored in every case, is asked wherever
                // the walk reads the Type: in the pattern, in a slot's solution, in a bound projection's binding (Projection says only
                // which of its Origins are the callee's) and in a held callable signature's part (15.2.3: OwnedOrigins(U) of an abstract
                // Type U in a Function Type is one of its fixed Origins). The one exception is a body's inferred Type, which takes the
                // atom step only beside no evidence: the expression that formed its initializer relates the atom (a call's result
                // obligation, a premise, a finite Borrow, a Field read under its holder's published well-formedness), but a raw Borrow
                // states nothing (NextPart drops that evidence: EndsAtAnchor), nor does a value that the binding's Type is not read from (a
                // Pattern binding, a for slot, a Closure's carried binding; PLAN G2439). An unresolved projection is one question, its
                // atom, asked where the whole is not held (StatedWhole, whose Premise formed the item then), in a bound of a solve
                // (Bounds) too, whose instance images the atom through its projection (PLAN G2414).
                var asked = this.subject != WellFormedSubject.InferredType || argument is null;
                if (type.Kind == BoundTypeKind.AssociatedProjection)
                {
                    this.depth--;
                    return asked && !this.StatedWhole(ref frame, pattern, type, argument);
                }

                return asked && this.binding.OwnedOrigin(type) is { } owned &&
                    this.Premise(ref frame, pattern is null ? null : this.binding.OwnedOrigin(pattern), owned, kept is null ? null : this.binding.OwnedOrigin(kept), BorrowPattern.None);
            }

            if (step - 1 <= arguments)
            {
                return this.Premise(ref frame, pattern?.OriginArguments[step - 2], type.OriginArguments[step - 2], kept?.OriginArguments[step - 2], BorrowPattern.None);
            }

            var i = step - arguments - 2;
            if (i < StoredParts(shape))
            {
                var child = argument is null ? null : Part(argument, i);
                var part = Part(type, i);
                if (FirstMet(this.binding.wellFormedParts, Part(shape, i), part, child, this.layer.Query))
                {
                    this.EnterStored(pattern is null ? null : Part(pattern, i), part, child, frame.Signature, frame.Projection); // The frame moves.
                }

                return false;
            }

            this.depth--;
            return false;
        }

        // Forms the premise that `longer`, stored in the Type of `frame`, outlives the layer's Origin (`value`, the layer's at the use),
        // unless it is held: it holds by itself; `kept`, the argument's Origin at the same position, satisfies it (SameAtUse), since the
        // argument's Type is well formed and the fit, judged on its own, makes its outer Origin outlive the substituted one (NextPart gives
        // no `kept` where it does not); or the result's definition proves it without its result premise. A meet that a bound projection
        // forms of its own Origin argument and its subject's Origin is read operand by operand, the step once for each: it outlives the layer's
        // Origin where each operand does (SPEC 15.2.2), and each is the callee's or the caller's (WellFormedPremise.Stored).
        private bool Premise(ref WellFormedFrame frame, BoundOrigin? longer, BoundOrigin value, BoundOrigin? kept, BorrowPattern condition)
        {
            if (longer is null && kept is null && value.Operands.Count != 0 && frame.Projection is { } projection && WellFormedPremise.Names(projection, value))
            {
                var operands = value.Operands;
                value = operands[frame.Operand++];
                (frame.Step, frame.Operand) = frame.Operand < operands.Count ? (frame.Step - 1, frame.Operand) : (frame.Step, 0);
            }

            condition |= this.layer.Condition;
            if ((longer is not null && this.layer.Outer is { } outer && HeldAlone(longer, outer)) || HeldAlone(value, this.layer.Substituted) ||
                (kept is not null && this.SameAtUse(value, kept, condition)) ||
                (longer is not null && this.layer.Outer is { } shorter && this.DefinitionProves(longer, shorter, condition)))
            {
                return false;
            }

            this.Current = new(longer, this.layer.Outer, value, this.layer.Substituted, condition, frame.Type, null, Equality: false) { Projection = frame.Projection, Layer = this.layer.Pair };
            return true;
        }

        // SPEC 15.2.3 (PLAN G2264): whether the relation of the atom of the projection `type` (OwnedOrigin) holds at the layer, as a premise
        // does: kept by the argument's projection, proven by the result's definition, or proven by the premises where the use is judged
        // (JudgedAt: a Closure's creation never by what its own body assumes of the binding it carries), but for bounds and
        // in a comparison, whose instance judges the item. Evidence holds by its place (ArgumentIsEvidence). Where it does not hold, the atom's
        // item is Current (Premise).
        private bool StatedWhole(ref WellFormedFrame frame, BoundType? pattern, BoundType type, BoundType? argument)
        {
            var owned = this.binding.OwnedOrigin(type)!;
            return (argument is not null && this.ArgumentIsEvidence) ||
                !this.Premise(ref frame, pattern is null ? null : this.binding.OwnedOrigin(pattern), owned, argument is null ? null : this.binding.OwnedOrigin(argument), BorrowPattern.None) ||
                (this.subject != WellFormedSubject.Bounds && !InComparison(this.comparison) &&
                this.binding.ProvesOriginOutlives(owned, this.layer.Substituted, JudgedAt(this.use), this.binding.formingBody, this.layer.Condition));
        }

        // The Semantics cases of an item: those in which a use owes it (RequiredCondition), but the raw Condition of a part that a requirement writes,
        // which the comparison reads as a premise (AddDeclaredPart).
        private readonly BorrowPattern Case(BorrowPattern? condition)
            => this.subject == WellFormedSubject.Requirement ? condition ?? BorrowPattern.None : RequiredCondition(condition);

        // Whether two Origins are one as the fit reads them at the use (OriginAtUse: a `let` region of the use's body as its value; PLAN
        // G492-a (ii)).
        private readonly bool SameAtUse(BoundOrigin a, BoundOrigin b, BorrowPattern condition)
            => ReferenceEquals(this.binding.OriginAtUse(a, this.use, this.comparison, condition), this.binding.OriginAtUse(b, this.use, this.comparison, condition));

        // Whether a result's definition proves the relation, in its own terms, without the rule Result (SPEC 15.6.1: no premise proves
        // itself; RR-1 c2 design 5 point 2): its own result premise and an enclosing function's, whose row is then owed at the use inside
        // that function. A Closure's result is no premise: nothing is set aside.
        private readonly bool DefinitionProves(BoundOrigin longer, BoundOrigin shorter, BorrowPattern condition)
            => this.subject != WellFormedSubject.Input && this.definition is { } definition && this.binding.ProvesOriginOutlives(
                longer, shorter, definition, this.binding.formingBody, default(CallableInstance), condition, AssumesResult(definition) ? OriginPremiseRules.Of(OriginPremiseRule.Result) : default);

        private void Push(in WellFormedFrame frame)
        {
            if (this.depth == this.frames.Length)
            {
                // The top of the scratch: every enumeration a consumer began between items has returned its frames.
                var frames = this.frames;
                this.binding.wellFormedFrames.Return(frames);
                this.frames = this.binding.wellFormedFrames.Rent(2 * frames.Length);
                frames.AsSpan(0, this.depth).CopyTo(this.frames);
            }

            this.frames[this.depth++] = frame;
        }
    }
}
