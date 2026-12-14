// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// The one enumeration of a signature part's well-formedness premises (WellFormedPremises; SPEC 8.1.1, 15.3.3, 15.3.7, 15.6.1, 15.6.4
// step 3; R7-O1 d, which replaced the six-valued visit).
// Responsibility: each relation a well-formed part assumes and each use proves: every Origin a borrow layer stores below it outlives that
// layer's Origin (a pair layer's slot in its binder's borrow cases: WellFormedLayer, StoredSlot), and, for every subject but a named
// function's result, each declared clause of its Types, substituted with the Origins of its occurrence, in the order the walk meets them. A
// signature part is walked as the premise is formed: never into a nested Function Type (AddResultPremises; below a borrow layer too, but
// for a body's inferred Type, EnterStored); beside an Evidence position's own Type, which is well formed, only where the fit replaced an
// Origin, or below a raw Borrow's own layer, which its formation does not state (EndsAtAnchor). Each part takes the call's binding
// first, then the structure (PatternPart): a pair occurrence with a slot of its own (an application, an annotated original) is what the
// call's binding of its binder forms over its own target and slot; a slot, wherever the binding leaves one, is its solution, above
// every layer walked only beside such a Type, whose solution its contributor proves otherwise (R1, DECISIONS BU-99), and below a
// layer at every position. A premise is stated in the callee pattern's own terms (Longer, Outer; none where the walk reads a slot's
// solution) and checked in the use's (Value, Substituted): no comparison meets a pattern Origin with a solution's, so a recursive call's
// two sets of Origins never meet.
// Input: the pattern part, the call's substitution (its binding of the pattern's pairs; default for a walk without one, in one set of
// terms where the pattern is the Type at the use: a whole-contract comparison's NamedResult passes a callee pattern, PLAN G2107), the
// Type it stands for at the use (the pattern itself or its substitution), the argument's own Type beside it, the subject
// (WellFormedSubject, with the named function for a result), the use, and the Callable comparison whose scope gives a pair layer's cases
// (RelationScope; default outside one).
// Output: WellFormedPremise items, a stored relation or a clause; the entries consume them (Binding.ResultPremises.cs): a whole-contract
// comparison proves each (Prove, Instance), a call's inference bounds by each or drops it again, and a selected call obliges each.
// Invariants: lazy: an item is formed when MoveNext reaches it, so what a consumer adds between items (a bound, an obligation) is seen
// by the holds after it, in the walk's order. A relation is held, and never an item, where it holds by itself, where the argument's
// kept Origin satisfies it, or where the named function's definition proves it without its result premise (resultPremiseExcluded).
// One query of wellFormedParts per enumeration and one per borrow layer's stored walk, a frame above it: a pattern part met again beside
// the same argument part and substituted part is skipped (DECISIONS BU-132, R4-M164 U1e), as its first meet, complete in the query,
// gave its premises, each of which the consumers keep once; so a pattern part is walked at most once per distinct argument part beside
// it and change of its substituted part between consecutive meets of that pair, and whether that bounds a form whose argument parts
// alternate beside a shared pattern part is unshown (PLAN G387). One premise session from construction to Dispose (PLAN G778). The
// frames are Binding's scratch (wellFormedFrames), one stack per nesting level, returned at Dispose.
// Must not: judge, record, oblige or bound: a verdict and its consequence are the consumer's.
public sealed partial class Binding
{
    // The pattern parts one enumeration met, and those one borrow layer's stored walk met, each beside its argument part, with the
    // substituted part it last met that pair with (DECISIONS BU-55, BU-132, R4-M164 U1e).
    private readonly TypeMemo<(BoundType Pattern, BoundType? Argument), BoundType> wellFormedParts = new();

    // The enumerations' frame stacks: a consumer may begin another enumeration between the items of one.
    private readonly ScratchBuffers<WellFormedFrame> wellFormedFrames = new();

    // The definition (Definition) whose result premise is set aside while a use asks whether it proves a relation from its other premises.
    private Koto? resultPremiseExcluded;

    // Whose well-formedness premises an enumeration reads: an input's, which no other premise of the definition replaces (its Types' own
    // clauses included); a named function's result, which its definition may prove without the premise; a selected call's result,
    // those premises and its Types' own clauses, which are the call's where they are relations of the body (RequireClause); or the Type that
    // a body's binding takes without a written one, or a Closure carries (FormInferredType, RelateCarriedAnchors), as pattern and Type alike.
    private enum WellFormedSubject : byte
    {
        Input,
        NamedResult,
        CallResult,
        InferredType,
    }

    // SPEC 13.5.5 (PLAN G2134): two pair layers are shaped alike whatever their representation (TryPairLayer: the original or its
    // annotated occurrence, an application), and so are two other Types of one kind and arity; the walk reads their parts (Part).
    private static bool Shaped(BoundType pattern, BoundType type)
        => TryPairLayer(pattern, out _, out _) ? TryPairLayer(type, out _, out _)
            : !TryPairLayer(type, out _, out _) && pattern.Kind == type.Kind && pattern.Components.Count == type.Components.Count;

    private static bool SameLayer(BoundType actual, BoundType result) => Shaped(actual, result) && actual.OriginArguments.Count == result.OriginArguments.Count;

    // Whether a query of an enumeration meets a pattern part beside these parts for the first time; a leaf, or a part that stores no
    // Origin, is cheaper to walk again than to record.
    private static bool FirstMet(TypeMemo<(BoundType Pattern, BoundType? Argument), BoundType> parts, BoundType pattern, BoundType result, BoundType? actual, uint query)
    {
        if (pattern.Components.Count == 0 || !pattern.StoresOrigin)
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
        BoundOrigin? Longer, BoundOrigin? Outer, BoundOrigin Value, BoundOrigin Substituted, BorrowPattern Condition, BoundType Type, Koto? Clause, bool Equality);

    // A part of an enumeration's walk: a pattern part as the walk reads it (PatternPart; none inside a slot's solution) beside its Type at
    // the use and the argument part beside them, above a borrow layer or below one (Stored), with the step it resumes at and, above a
    // layer, the next of the clauses its Type adds (NextClause), and the same clause of the pattern part (PatternClauses).
    private record struct WellFormedFrame(BoundType? Pattern, BoundType Type, BoundType? Argument, bool Stored)
    {
        internal (Koto? Declaration, int Next, int Slot) Clauses;

        internal (Koto? Declaration, int Next, int Slot) PatternClauses;

        internal bool Signature { get; init; } // Below a layer, whether the part lies in a held Function Type's signature.

        internal int Step { get; set; }
    }

    private ref struct WellFormedPremises
    {
        private readonly Binding binding;
        private readonly WellFormedSubject subject;
        private readonly FunctionKoto? named;
        private readonly Koto use;
        private readonly CallableInstance comparison;
        private readonly CallSubstitution pairs;
        private readonly OriginPremiseSession? session;
        private readonly uint query;
        private WellFormedFrame[] frames;
        private int depth;

        // The borrow layer whose stored walk runs: its Origin in the pattern and at the use, the cases it exists in, its query.
        private (BoundOrigin? Outer, BoundOrigin Substituted, BorrowPattern Condition, uint Query) layer;

        internal WellFormedPremises(
            Binding binding, BoundType pattern, in CallSubstitution pairs, BoundType type, BoundType? argument, WellFormedSubject subject, FunctionKoto? named, Koto use, in CallableInstance comparison)
        {
            this.binding = binding;
            this.subject = subject;
            this.named = named;
            this.use = use;
            this.comparison = comparison;
            this.pairs = pairs;
            this.session = binding.OpenPremiseSession();
            this.query = binding.wellFormedParts.Begin(binding.storageVersion);
            this.frames = binding.wellFormedFrames.Rent(16);
            this.EnterPart(pattern, type, argument);
        }

        public WellFormedPremise Current { readonly get; private set; }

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

        // SPEC 8.1.2, 15.6.4 step 3 (PLAN G2094, G2130): a pattern part beside its Type at the use `type`, as the walk reads it, in the callee
        // pattern's own terms: the call's binding first, then the structure. A pair occurrence with a slot of its own (OwnSlot) whose binder
        // the call binds is the Type that binding forms over the occurrence's own target (TryPairLayer: U, or the pair's T) and slot
        // (ApplySemantics: a layer of its Semantics, an application of a caller's pair, a family case by case, or the occurrence itself where
        // s is left to s), never the frame Type; an owner binding gives the target, formed in turn. Then a slot (`slot`: every Type slot the
        // substitution replaces, a Type parameter, an original `s/T` and a pair target `T`), wherever the binding leaves one, is its
        // solution: no pattern Origin in a call's walk (null), the Type at the use in a walk without a substitution (one set of terms only
        // where the pattern is that Type: a whole-contract comparison's NamedResult reads a use Origin there, PLAN G2107). OwnSlot
        // reads the occurrence's own representation (SPEC 8.1.2's annotation), never what the binding formed, which is read from the
        // binding alone.
        private readonly BoundType? PatternPart(BoundType? pattern, BoundType type, out bool slot)
        {
            while (OwnSlot(pattern) && TryPairLayer(pattern, out _, out var target) && this.pairs.Binder is not null &&
                this.pairs.Slot(pattern!.Symbol, out var column, out _) is var index && (uint)index < (uint)column.Length && column[index] is { } whole)
            {
                if (whole.Semantics != SemanticsKind.Owner || this.binding.IsAbstractBinding(whole))
                {
                    pattern = this.binding.ApplySemantics(whole, target, pattern.Origin) ?? pattern;
                    break;
                }

                pattern = target;
            }

            slot = pattern is { Kind: BoundTypeKind.TargetProjection } || (pattern is { Kind: BoundTypeKind.Parameter } && !OwnSlot(pattern));
            return !slot ? pattern : this.pairs.Binder is null ? type : null;
        }

        // A part above a borrow layer, as the walk meets it. A slot of the pattern (after the call's binding: PatternPart) is its
        // contributor's beside no argument, and beside an Evidence position's own Type the walk goes on over the slot's solution; a part
        // that stores no Origin, a nested Function Type and a Type of another shape add nothing, and an argument of another shape covers
        // every position.
        private void EnterPart(BoundType? pattern, BoundType type, BoundType? argument)
        {
            this.binding.OriginProofMetrics?.WellFormedPart();
            pattern = this.PatternPart(pattern, type, out var slot);
            var shape = pattern ?? type;
            if ((slot && argument is null) || !shape.StoresOrigin || shape.Kind == BoundTypeKind.Function || !Shaped(shape, type))
            {
                return;
            }

            if (argument is not null && !SameLayer(argument, type))
            {
                argument = null;
            }

            var clauses = this.TypeClauses(type, argument);
            this.Push(new(pattern, type, argument, Stored: false) { Clauses = clauses, PatternClauses = clauses.Declaration is null || pattern is null ? default : ClausesOf(pattern) });
        }

        // A part below a borrow layer: a layer stores every Origin its stored Type holds, a slot's solution included (SPEC 8.1.1, 15.3.7;
        // DECISIONS BU-99). A pair layer of the pattern stores what its formation stores (PatternPart), any other layer only beside the same
        // shape. A held Function Type adds none here, although its fixed Origins are stored (SPEC 15.2.3; StoredSignature, which the
        // definition's premises and the judged relations read): reading StoredSignature here forms a use's input well-formedness
        // obligation over it inside a whole-contract comparison, which the comparison does not discharge over the implementation's
        // solvable call Origins (SPEC 15.3.7), rejecting valid conversions (TypeBindingTest.PerCallBinders l1v, e1v, b1v; SPEC 10.7).
        // Until the comparison solves such an obligation (PLAN's O3-B2 issue, F's rulings O3-15, O3-24), a call's instantiated result does
        // not oblige a held Function Type's fixed Origins either (SPEC 15.6.4 step 3), so the definition proves them without that part of
        // its result premise (OriginPremiseRule.HeldResult) or is the located limit (OriginDischarge.HeldResult; ResultPremiseTest call_bad).
        // A body's inferred Type is in no comparison, so its held signature is read (StoredSignature), as a written Type's is.
        private void EnterStored(BoundType? pattern, BoundType type, BoundType? argument, bool signature)
        {
            this.binding.OriginProofMetrics?.WellFormedPart();
            var inferred = this.subject == WellFormedSubject.InferredType;
            type = inferred ? this.binding.StoredSignature(type) : type;
            pattern = inferred ? type : this.PatternPart(pattern, type, out _);
            var shape = pattern ?? type;
            if (!type.StoresOrigin || (shape.Kind == BoundTypeKind.Function && !inferred) || !Shaped(shape, type))
            {
                return;
            }

            if (argument is not null && !SameLayer(argument, type))
            {
                argument = null;
            }

            this.Push(new(pattern, type, argument, Stored: true) { Signature = signature || type.Kind == BoundTypeKind.Function });
        }

        // The clauses a part's Type adds (SPEC 15.3.3; NextClause): an input's or a selected call's result's, with Origin arguments other
        // than the argument's own Type's, whose well-formedness covers them.
        private readonly (Koto? Declaration, int Next, int Slot) TypeClauses(BoundType type, BoundType? argument)
            => this.subject == WellFormedSubject.NamedResult || !this.binding.StatesClauses(type) || SameOriginArguments(type, argument) ? default : ClausesOf(type);

        // One step of a part above a borrow layer: its Type's next clause, in the pattern part's terms (the same clause of the pattern
        // part; none inside a slot's solution) and the use's, then the stored walk of the layer it forms at the use, then its components;
        // whether the step formed an item. The layer is the one the substituted part forms (WellFormedLayer), its pair layer's
        // slot in the borrow cases its binder has in the enumeration's relation (its comparison's scope, else the use's: RelationScope).
        // What an argument stores below a raw Borrow's own layer is no evidence, whatever layer the parameter has: nobody stated that it
        // outlives the anchor (EndsAtAnchor), so the call states what its parameter needs. The same holds of a comparison's required input
        // over an anchor, whose relations the comparison then proves.
        private bool NextPart(ref WellFormedFrame frame)
        {
            var pattern = frame.Pattern;
            if (this.binding.NextClause(frame.Type, ref frame.Clauses, this.use, out var clause))
            {
                // The pattern part's same row: one declaration, one position (a formation row the use selects no case of is skipped at
                // both, since the pattern's argument for its binder is the use's own or what the call's binding replaces).
                var own = (OriginRelation?)null;
                if (pattern is not null && frame.PatternClauses.Declaration is not null)
                {
                    // A pair-slot clause's counterpart is the pattern part's row (S6): its longer end holds the owned atom whose image at
                    // the use the slot is an operand of, so its consumer reads the use's end (CallBound's HoldsOwnedAtom arm).
                    frame.PatternClauses = (frame.Clauses.Declaration, frame.Clauses.Next - 1, 0);
                    own = this.binding.NextClause(pattern, ref frame.PatternClauses, this.use, out var stated) && frame.PatternClauses.Next == frame.Clauses.Next ? stated
                        : throw new InvalidOperationException($"The pattern `{pattern}` does not state the clause of `{frame.Type}` at its position (InternalInvariant; O-757).");
                }

                this.Current = new(own?.Longer, own?.Shorter, clause.Longer, clause.Shorter, clause.Condition, frame.Type, clause.Syntax, clause.Equality);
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
                    this.layer = (outer, formed.Outer, RequiredCondition(formed.Condition), this.binding.wellFormedParts.Begin(this.binding.storageVersion));
                    var evidence = frame.Argument;
                    if (evidence is not null && this.binding.OuterOrigin(evidence) is { } own && this.binding.EndsAtAnchor(own, this.use))
                    {
                        evidence = null;
                    }

                    this.EnterStored(pattern is null ? null : Part(pattern, 0), formed.Target, evidence is null ? null : Part(evidence, 0), signature: false); // The frame moves.
                }

                return false;
            }

            var i = step - 1;
            if (i < PartCount(shape))
            {
                var argument = frame.Argument is null ? null : Part(frame.Argument, i);
                var type = Part(frame.Type, i);
                if (FirstMet(this.binding.wellFormedParts, Part(shape, i), type, argument, this.query))
                {
                    this.EnterPart(pattern is null ? null : Part(pattern, i), type, argument); // The frame moves.
                }

                return false;
            }

            this.depth--;
            return false;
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
                    this.Premise(pattern is null ? null : origin, type, value, argument is null ? null : this.binding.OuterOrigin(argument), RequiredCondition(slot));
            }

            if (step == 1)
            {
                // SPEC 15.2.3, 15.6.1 (PLAN G2134): an abstract Type's owned atom, stored in every case. A body's inferred Type takes no
                // atom step: the expression that formed it relates its atom (a call's result obligation, a premise, a finite Borrow, a
                // Field read under its holder's published well-formedness), and its walk would state that relation twice. A held
                // callable signature's part stores none (SPEC 15.2.3: a callable signature alone stores only its fixed Origins).
                return this.subject != WellFormedSubject.InferredType && !frame.Signature && this.binding.OwnedOrigin(type) is { } owned &&
                    this.Premise(pattern is null ? null : this.binding.OwnedOrigin(pattern), type, owned, argument is null ? null : this.binding.OwnedOrigin(argument), BorrowPattern.None);
            }

            if (step - 1 <= arguments)
            {
                return this.Premise(pattern?.OriginArguments[step - 2], type, type.OriginArguments[step - 2], argument?.OriginArguments[step - 2], BorrowPattern.None);
            }

            var i = step - arguments - 2;
            if (i < PartCount(shape))
            {
                var child = argument is null ? null : Part(argument, i);
                var part = Part(type, i);
                if (FirstMet(this.binding.wellFormedParts, Part(shape, i), part, child, this.layer.Query))
                {
                    this.EnterStored(pattern is null ? null : Part(pattern, i), part, child, frame.Signature); // The frame moves.
                }

                return false;
            }

            this.depth--;
            return false;
        }

        // Forms the premise that `longer`, stored in `type`, outlives the layer's Origin (`value`, the layer's at the use), unless it is
        // held: it holds by itself; `kept`, the argument's Origin at the same position, satisfies it, since the argument's Type is well
        // formed and the fit, judged on its own, makes its outer Origin outlive the substituted one (the two compared as the fit reads
        // them at the use: OriginAtUse, a `let` region of the use's body as its value; PLAN G492-a (ii)); or the named function's
        // definition proves it without its result premise.
        private bool Premise(BoundOrigin? longer, BoundType type, BoundOrigin value, BoundOrigin? kept, BorrowPattern condition)
        {
            condition |= this.layer.Condition;
            if ((longer is not null && this.layer.Outer is { } outer && HeldAlone(longer, outer)) || HeldAlone(value, this.layer.Substituted) ||
                (kept is not null && ReferenceEquals(this.binding.OriginAtUse(value, this.use, this.comparison, condition), this.binding.OriginAtUse(kept, this.use, this.comparison, condition))) ||
                (longer is not null && this.DefinitionProves(longer, condition)))
            {
                return false;
            }

            this.Current = new(longer, this.layer.Outer, value, this.layer.Substituted, condition, type, null, Equality: false);
            return true;
        }

        private readonly bool DefinitionProves(BoundOrigin longer, BorrowPattern condition)
        {
            if (this.named is not { } function || this.layer.Outer is not { } outer)
            {
                return false;
            }

            var definition = CalleeDefinition(function);
            var excluded = this.binding.resultPremiseExcluded;
            this.binding.resultPremiseExcluded = definition;
            try
            {
                return this.binding.ProvesOriginOutlives(longer, outer, definition, this.binding.formingBody, condition);
            }
            finally
            {
                this.binding.resultPremiseExcluded = excluded;
            }
        }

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
