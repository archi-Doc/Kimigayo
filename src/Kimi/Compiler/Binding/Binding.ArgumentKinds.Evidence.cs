// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // The scratch of a typed position's adapted part Types (SlotSolution.InferAdaptedParts), its one user: nothing reached from AdaptPart
    // (FixedPattern.Of, AdaptInput) runs an evidence walk, so no InferAdaptedParts re-enters between its Add calls and SelectCommonType.
    private readonly List<BoundType> adaptedPartTypes = new();

    // SPEC 10.5.1 bullet 2 (PLAN G1266): the parts of the positions whose Type is that of own Types of OwnTypeSteps' call step, as the late
    // walk met them, each with its position's pattern, its argument (SlotSolution.Reading), its position there (`Place`) and whether the
    // pattern was open when their stage began: the argument's reading gathers them, InferGathered infers each position once after every
    // literal (OwnTypeSteps' order), and the solve removes them at its end, as `wholes`.
    private readonly List<(BoundType Pattern, Koto Part, int Argument, int Place, bool Open)> ownTypes = new();

    // SPEC 10.5.1, 10.3, 15.6.4 step 3 (DECISIONS R4-M164): what a filled slot's position contributes to its selected call, which
    // decides where the call proves the position's instantiated parameter Type well formed (RequireInputPremises). At a Signature
    // position whose pattern is a slot, the slot's solution is its contributor's (the premise visits stop there; DECISIONS BU-99); at an
    // Evidence position the visits go on over the solution, judged where the fit replaced an Origin.
    private enum Contribution : byte
    {
        // An independently typable part, well formed where it was formed (SPEC 15.6.1): judged only where the fit replaced an Origin.
        Evidence,

        // A position whose Type the callee's instantiated parameter Type gives, such as a default: every position is judged.
        Signature,
    }

    // SPEC 10.8 (PLAN G492-a (ii)): an argument part's Type as its call reads it, once per call: its evidence and the operation the
    // selected call forms from it (FitArgument, the completion), so the operation's later readers (BU-99's replaced test, step 5's
    // formation proof, MIR) read the Origins the solve read; a `let` region of the part's body is read as its value (RegionValuesAt).
    private BoundType? ArgumentTypeAt(in ArgumentPart part) => BoundTypeOf(part) is { } type ? this.RegionValuesAt(type, part.Location) : null;

    // SPEC 10.8, 10.5.4, 3.8: the bound Type of its own that a part, at its core, gives the variables of its position's `pattern` (InferPosition): none for
    // an aggregate, which gives its parts', a part of Type Never, and an anonymous function at a Function Type, which gives its header's.
    private BoundType? OwnTypeAt(in ArgumentPart core, BoundType pattern)
        => BoundTypeOf(core) is { } own && !NeverFits(own) && this.KindOf(core) is var kind && kind != PartKind.Aggregate &&
            (kind != PartKind.Function || pattern.Kind != BoundTypeKind.Function) ? own : null;

    // SPEC 15.6.1, 15.6.4 step 3, 10.5.1 (PLAN G2044, G2094, G2095): what a part proves of its input's premises by its own Type, which its
    // completion keeps, the one rule every premise reader of an argument reads (RequireInputPremises' callers). A part whose Type it formed
    // itself is well formed where it was formed, so the call proves only what the fit replaced (Evidence): a typed part, by its producer's
    // record (RecordPart, which its completion keeps, unlike KindOf), and a control-flow part (one position with a Type of its own, read
    // only where its root has no child rows: R4', DECISIONS BU-104; a join whose results are positions is judged by its leaves). A literal
    // (its form, IsLiteralForm, or its record: control flow whose sources are literals) takes its position's Type, also where it
    // materializes a temporary (SPEC 10.2 row 2: the temporary stores its position's Type U, below its own Place Origin), an aggregate
    // (ClassifyPart) contributes by its child positions (G216 (a) U2.2 U2, ComposePositionRows; `[]` has none), and a part recorded as
    // waiting (Case, Call, Function, Reference) has its callee's Type: each proves nothing (Signature). A part of Type Never fits its
    // position (NeverFits) without being an instance of its Type, so it proves nothing either (DECISIONS R7-M599). A receiver is Evidence;
    // a default is a Signature position.
    private Contribution OwnContribution(Koto part)
    {
        var core = KotoHelper.UnwrapParentheses(part);
        return ClassifyPart(core) == PartKind.Aggregate || IsLiteralForm(core) || (BoundTypeOf(core) is { } own && NeverFits(own)) ? Contribution.Signature : this.RecordedPart(core).Kind switch
        {
            PartKind.Typed or PartKind.Aggregate or PartKind.Join => Contribution.Evidence,
            _ => Contribution.Signature,
        };
    }

    // SPEC 10.5.2, 10.8: slot `slot` of `binder`, bound to `actual`, as a callable: S, the one call signature that its Callable Constraints
    // give, and the known call signature of `actual` in `scope`. A concrete Type that is no callable has none, and S is not asked for it.
    // `read`: the premises that a miss was read in (TryCallable), S's where `required` is null, else those of `actual`.
    private bool TryCallableSlot(Koto binder, int slot, BoundType actual, BindingScope scope, out BoundType? required, out BoundType known, out IdentityClasses? read)
    {
        (required, known, read) = (null, null!, null);
        if (CallableCore(actual) is { IsAbstract: false, Kind: not (BoundTypeKind.Function or BoundTypeKind.FunctionItem or BoundTypeKind.Closure) } ||
            SlotSymbol(binder, slot).WholeType is not { Kind: BoundTypeKind.Parameter } callable)
        {
            return false;
        }

        required = this.TryCallable(callable, this.ConstraintScope(binder), out var stated, out _, out _, out read) ? stated : null;
        return required is not null && this.TryCallable(actual, scope, out known, out _, out _, out read);
    }

    // SPEC 10.8: the argument whose Type binds slot `slot` of a call, the first whose parameter names it; one past the arguments, as the
    // receiver's operation stands, where none does. HolderAt is its place, the call where none does.
    private int HolderOf(in FnSig signature, ReadOnlySpan<int> mapping, int slot)
    {
        var (i, one) = (0, this.RentSlotSet(CallSlotCount(signature.Binder)));
        one.Add(slot);
        while (i < mapping.Length && !(mapping[i] >= 0 && this.ParameterOf(signature, mapping[i]) is { } parameter && this.MentionsSlots(parameter, CallSlotOwner(signature.Binder), one)))
        {
            i++;
        }

        this.ReturnSlotSet(one);
        return i;
    }

    private Koto HolderAt(InvocationKoto call, in FnSig signature, ReadOnlySpan<int> mapping, BindingSymbol slot)
        => FrameSlot(CallSlotOwner(signature.Binder), slot) is >= 0 and var g && this.HolderOf(signature, mapping, g) is var i && i < mapping.Length ? PartAt(call, i).Location : call;

    // SPEC 10.8, 10.5.1: the evidence walk of a candidate's solution, by each argument part's kind at its position. A typed part is
    // evidence through the common adaptation (SPEC 10.2) and, at a Function pattern, its known call signature; a Never-typed part is
    // none. A Literal part is evidence only through the default applied to the selected candidate (SPEC 10.2.1). A waiting part is none,
    // except the parameter and result Types an anonymous function's header writes (SPEC 10.5.4). A Tuple or array literal is evidence by
    // its parts at their positions, and at a bare slot only when every part is; a mixed range by its range typing (SPEC 4.6.2). The early
    // pass takes typed parts and written headers; the late pass, after the expected result, the defaults and range typing. Each
    // argument's contribution to the call (Contribution) is this walk's fact, written to its root row (PositionRow, Contribute).
    private ref partial struct SlotSolution : ISolveSources
    {
        readonly SlotFrame ISolveSources.Frame => this.Frame;

        readonly int ISolveSources.Stages => 5;

        // SPEC 10.8, 10.1 steps 3 and 4: the sources of a solve of m slots and n arguments, in stages (SettleSources): the known call signature of
        // the Type bound to slot g (g) and the typed parts and headers of argument i (m + i), one stage; in the late step its literals and the
        // parts that await their position (m + n + i), a stage, and the nested calls' own Types that their reading gathers (m + 2n + i), the
        // next (SPEC 10.5.1 bullet 2). Then the literals and joins that slots take whole, which an argument's reading opens; then the expected
        // result, which fills only what the others leave unbound.
        public readonly int First(int stage)
            => stage == 0 ? 0 : CallSlotCount(this.Binder) + (Math.Min(stage, 3) * this.Mapping.Length) + Math.Max(stage - 3, 0);

        public bool Read(Binding binding, int source, int began, ref SlotSet open)
        {
            if (this.ArgumentOf(source, out var stage) is >= 0 and var i)
            {
                this.Frame = this.Frame with { Since = stage == 0 ? 0 : began + 1 };
                var read = stage == 2 ? this.InferGathered(i) : this.InferArgument(i, late: stage == 1, ref open);
                this.Frame = this.Frame with { Since = 0 };
                return read;
            }

            if (source < this.First(1))
            {
                return this.InferCallableSignature(source, ref open);
            }

            if (source == this.First(3))
            {
                // An argument that stays open records its wholes at each reading: their misfit is reported once.
                var reported = this.WholesMisfit;
                this.WholesMisfit |= !this.BindWholes();
                return reported || !this.WholesMisfit;
            }

            this.InferExpectedResult();
            return true;
        }

        // The argument that `source` reads and the stage it is read in (First); -1 where it reads none.
        internal readonly int ArgumentOf(int source, out int stage)
        {
            var slots = CallSlotCount(this.Binder);
            (stage, var i) = source < slots || source >= this.First(3) ? (-1, -1) : Math.DivRem(source - slots, this.Mapping.Length);
            return i;
        }

        // Opens the arguments' sources of a stage (First), but for the arguments that `closed` names and for one that has no parameter, or whose
        // parameter Type failed to bind (a wildcard, rule W; TryCandidate reads it at the verdict). What the callee's clauses say of a source is told with it.
        // The first stage reads each slot too: the known call signature of its Type.
        internal readonly void OpenArguments(ref SlotSet open, int stage, in SlotSet closed = default)
        {
            for (var g = 0; stage == 0 && g < CallSlotCount(this.Binder); g++)
            {
                open.Add(g);
            }

            var first = this.First(stage + 1) - this.Mapping.Length;
            for (var i = 0; i < this.Mapping.Length; i++)
            {
                if (!closed.Contains(i) && this.Mapping[i] >= 0 && this.Binding.ParameterOf(this.Signature, this.Mapping[i]) is { } pattern)
                {
                    open.Add(first + i);
                    this.Binding.TellHeads(pattern, this.SlotOwner, this.Frame);
                }
            }
        }

        // F1 (R4-M164): each argument's root row after the late evidence pass (SolveLate): its parameter's Type as the
        // callee writes it (its instance at the solution is formed where the row is read: CollectPositionPremises) and its part's own contribution (OwnContribution), a
        // function of the part, so every run of the candidate writes the same contribution (DECISIONS BU-99). A literal's temporary is a
        // checked argument's fit, as a waiting part's (SPEC 10.8 Solving; PLAN G2789, the owner's O-1038 (B)). A Case construction's row
        // is the same rule (FnSig(BoundEnumCase)).
        internal readonly void Contribute()
        {
            for (var i = 0; i < this.Mapping.Length; i++)
            {
                var part = PartAt(this.Call, i);
                this.Rows[i] = new(i, -1, 0, part, this.Binding.ParameterOf(this.Signature, this.Mapping[i]), null, this.Binding.OwnContribution(part));
            }
        }

        // The Type of a parameter as this candidate reads it: the declaring occurrence's Origins substituted (its Type arguments are the
        // frame's fixed slots, a requirement's Self its Self column, PLAN G2798), in the callee's terms: the caller's terms are reached only
        // after the one pass (Type, FrameType; selfcall SF-18).
        internal readonly BoundType Pattern(BoundType pattern) => this.Binding.CallMemberPattern(pattern, this.DeclaringType);

        // SPEC 10.8: one argument part's evidence for the slots of the pattern at its position (Pattern), in the early or the late pass.
        internal bool InferArgument(BoundType pattern, in ArgumentPart part, bool late)
        {
            var start = this.Binding.OpenPlace(part);
            var inferred = this.InferPosition(pattern, start, late);
            this.Binding.ClosePosition(start);
            return inferred;
        }

        // SPEC 10.8, 10.5.1: one reading of argument i, which opens the wholes and the own Types that it finds; the own Types of its last reading
        // are gathered anew.
        internal bool InferArgument(int i, bool late, ref SlotSet open)
        {
            var (wholes, ownTypes) = (this.Binding.wholes, this.Binding.ownTypes);
            for (var p = ownTypes.Count - 1; late && p >= this.OwnTypesFrom; p--)
            {
                if (ownTypes[p].Argument == i)
                {
                    ownTypes.RemoveAt(p);
                }
            }

            var before = (wholes.Count, ownTypes.Count);
            this.Reading = i;
            var inferred = this.InferArgument(this.Pattern(this.Binding.ParameterOf(this.Signature, this.Mapping[i])!), PartAt(this.Call, i), late);
            if (wholes.Count != before.Item1)
            {
                open.Add(this.First(3));
            }

            if (ownTypes.Count != before.Item2)
            {
                open.Add(this.First(2) + i);
                this.Gathered = true;
            }

            return inferred;
        }

        // SPEC 10.8: an argument's (or the receiver's) Type as evidence for the slots of its parameter's declared Type.
        internal bool InferInput(BoundType pattern, BoundType actual, in ArgumentPart source, BoundMemberPath? path = null, bool receiver = false)
            => this.Pattern(pattern) is { } member && this.InferAdapted(member, actual, source, path, receiver);

        // SPEC 10.5.4: the parameter and result Types an anonymous function's header writes are evidence for the slots of the call signature
        // of its position's pattern, where it has one. SPEC 10.8, 15.3.5 (G147 ruling 52): each is a binding at its position's polarity in
        // the signature, as matching the signature whole composes it (ComponentPolarity): a written parameter Type at the parameters' (-1, a
        // lower bound), the result at 1. The parts of S the solve closes are judged after the last source (WrittenHeaders), those of a
        // common Function Type by the erasure's own fit (ClosureSignatureFits, FitArgument).
        internal bool InferClosureHeader(BoundType pattern, FunctionKoto literal)
        {
            var binding = this.Binding;
            if (!binding.TryCallable(pattern, binding.ConstraintScope(this.Binder), out var signature, out _))
            {
                return true;
            }

            if (this.Pattern(signature) is not { } memberSignature)
            {
                return false;
            }

            var parameterTypes = memberSignature.Components[0];
            var count = ReferenceEquals(parameterTypes, BoundType.Unit) ? 0 : parameterTypes.Components.Count;
            var headerScope = binding.ClosureHeaderScope(literal);
            var header = new SignatureEvidence(literal, literal, literal);
            var fits = literal.Parameters.Count == count;
            for (var i = 0; i < Math.Min(count, literal.Parameters.Count); i++)
            {
                var written = literal.Parameters[i].Type;
                fits &= written is SyntaxFormKoto { Akind: KotoKind.InferredType } ||
                    (binding.BindType(written, headerScope) is { } actual && this.InferHeaderInput(memberSignature, i, actual, header));
            }

            var returns = literal.ReturnType is null || (binding.BindType(literal.ReturnType, headerScope) is { } result &&
                binding.Infer(RequiredResult(result, memberSignature.Components[1]), result, this.Solve, this.Frame, lengths: true, structural: true, evidence: header));
            return returns && fits;
        }

        // SPEC 10.8: the Type bound to slot F, `g`, whatever binds it, also supplies its known call signature, of each Type that binds it where
        // their Origins differ. This is evidence alongside ordinary inputs, before expected results and literal defaults, once F is bound. An
        // anonymous function that is itself the argument, or a part of a literal that is, is none, completed or not (7.7.1, 10.5.4); its
        // written header is handled separately. The signature's own per-call Origins are the call's evidence variables (OpenKnownOrigins,
        // CollectSignaturePremises). A call signature missed over a Limited reading gives the call's unbound-slot record its limit
        // (FailUnboundSlots; G1406-65 12a (ii), G1406-72), each side's first: CallableRead the known call signature, in the call's scope;
        // RequiredRead S, in the callee's (SPEC 10.5.2, G1406-68). False is a misfit, which its holder's operation keeps.
        internal bool InferCallableSignature(int g, ref SlotSet open)
        {
            var (binding, node) = (this.Binding, this.Frame.BindsDistinctTypes(g) && !this.FixedSlot(g) ? this.Frame.Bindings(g) : null);
            if (this.Types[g] is not { } bound)
            {
                open.Add(g);
                return true;
            }

            do
            {
                var actual = node?.Type ?? bound;
                node = node?.Next;
                if (!binding.TryCallableSlot(this.Binder, g, actual, this.Scope, out var required, out var known, out var read))
                {
                    read = read is { Limited: true } ? read : null;
                    _ = required is null ? (this.Row.RequiredRead ??= read) : (this.Row.CallableRead ??= read);
                    return true;
                }

                if (SignatureOwner(actual) is FunctionKoto { IsAnonymous: true } closure && ReferenceEquals(WholeOf(closure).Parent, this.Call))
                {
                    return true;
                }

                // What the candidate requires, read before the match, since the known signature must not shape the requirement it is measured against.
                var (pattern, (i, place, source)) = (this.Pattern(required!), this.HolderOf(g));
                required = this.Type(pattern) ?? FixedPattern.Of(binding, pattern, this.Fixed, default).Type;
                var evidence = new SignatureEvidence(CalleeBinder(actual, known), source, place);
                var met = this.Frame.OpenLayers;
                if (!binding.Infer(binding.CompatibleSignature(known, pattern), known, this.Solve, this.Frame, lengths: true, structural: true, evidence: evidence))
                {
                    this.Operations[i] = new(place, known, required, ArgumentOperationKind.Value, ArgumentAdaptation.Exact);
                    return false;
                }

                if (this.Frame.OpenLayers == met)
                {
                    // SPEC 10.8 ("Bounds obtained through its instantiation"), 15.3.6: each position that names a variable of the instantiation bounds it, one without a slot too
                    // (R7-M419). One that names other Origins alone gives no bound, for a clause is no argument: it "must fit as 10.7 requires" (OriginInference.AtClause).
                    var opened = binding.OpenKnownOrigins(known, evidence.Binder, source, this.Frame.Node);
                    if (this.Instantiates(opened))
                    {
                        var inference = this.EvidenceInference();
                        inference.AtClause = true;
                        binding.CollectOnce(pattern!, opened, inference, this.Frame.Node, known: evidence.Binder ?? evidence.Source);
                        inference.AtClause = false;
                    }

                    this.CollectSignaturePremises(actual, opened, evidence);
                }
            }
            while (node is not null);

            return true;
        }

        // SPEC 10.1 step 4, 10.8 ("only when no evidence binds it"), 10.2.2 item 2 ("never changes an established Type"), 15.6.1, R7-M442: one
        // reading of the expected result: its structure fills the slots still unbound, and a misfit is kept (ResultMisfits). A binder that
        // another source fixed is no source of the expected result: its layers are formed before the walk (FormedApplication), so the walk
        // compares (IsSource) only the binders the result itself fills. The slots it fills are published in Filled and in the frame
        // (SetExpectedType; SPEC 10.5.1, 7.4.4). After a misfit it reads no more.
        internal void InferExpectedResult()
        {
            if (this.ResultMisfits)
            {
                return;
            }

            var (binding, count) = (this.Binding, CallSlotCount(this.Binder));
            for (var g = 0; g < count; g++)
            {
                if (this.Types[g] is null)
                {
                    this.Filled.Add(g);
                }
            }

            this.ResultMisfits = !binding.Infer(binding.FormedApplication(this.ResultPattern!, this.SlotOwner, this.Frame), this.Expected!, this.Solve, this.Frame, inferOrigins: true, lengths: true);
            for (var g = 0; g < count; g++)
            {
                if (this.Types[g] is not { } given)
                {
                    this.Filled.Remove(g);
                }
                else if (this.Filled.Contains(g))
                {
                    this.Frame.SetExpectedType(g, given);
                }
            }
        }

        // SPEC 10.8 (Unbound slots): whether S's closed parts refute the known signature of the Type bound to a slot F (ClosedPartsRefuted)
        // while S, F's call signature, keeps a slot unbound, so that F's Constraint judges its receiver mode alone (JudgeConstraintAtom).
        // An abstract Type's signature is its premises': no known difference (8.3.2, 8.10), so it refutes nothing and the candidate stays
        // (10.1).
        internal readonly bool OpenSignatureRefuted()
        {
            for (var g = 0; g < CallSlotCount(this.Binder); g++)
            {
                if (this.Types[g] is { } actual && CallableCore(actual) is { IsAbstractType: false } &&
                    this.Binding.TryCallableSlot(this.Binder, g, actual, this.Scope, out var stated, out var known, out _) &&
                    this.Pattern(stated!) is var required && this.IsOpen(required) && this.ClosedPartsRefuted(required, null, known))
                {
                    var (i, place, _) = this.HolderOf(g);
                    this.Operations[i] = new(place, known, FixedPattern.Of(this.Binding, required, this.Fixed, default).Type, ArgumentOperationKind.Value, ArgumentAdaptation.Exact);
                    return true;
                }
            }

            return false;
        }

        // The holder of slot `g` (Binding.HolderOf) and its place, and the occurrence that the known signature of the slot's Type is in the
        // call's evidence (EvidenceVariable): the argument where the slot is its position, else the slot, since one holder may bind several.
        internal readonly (int Index, Koto Place, Koto Occurrence) HolderOf(int g)
        {
            var (slot, i) = (SlotSymbol(this.Binder, g), this.Binding.HolderOf(this.Signature, this.Mapping, g));
            var place = i < this.Mapping.Length ? PartAt(this.Call, i).Location : this.Call;
            return (i, place, i < this.Mapping.Length && ReferenceEquals(this.CallableSlot(this.Binding.ParameterOf(this.Signature, this.Mapping[i])!)?.Symbol, slot) ? place : slot.Declaration);
        }

        // S, the call signature of a slot F, in the solution's terms; null where F has none.
        internal readonly BoundType? CallSignature(BoundType slot)
            => this.Binding.TryCallable(slot, this.Binding.ConstraintScope(this.Binder), out var stated, out _) ? this.Pattern(stated) : null;

        // The refutation of a known call signature at S (SPEC 10.8, 10.7, 8.2.3), an argument's own or the parts `literal`'s header writes,
        // read after the last source, so that no argument's place decides it: whether its arity, or its parts, each beside the part of S the
        // solve has closed there, form a signature Refuted against those parts (CallableSignatureRefuted; a part omitted or open is not
        // compared, such a result Unit on both sides). An Unknown records no limit: the Callable judge reads its own on the bound Closure.
        internal readonly bool ClosedPartsRefuted(BoundType required, FunctionKoto? literal, BoundType? signature)
        {
            var binding = this.Binding;
            var inputs = required.Components[0].Components;
            var count = inputs.Count;
            if ((literal?.Parameters.Count ?? signature!.Components[0].Components.Count) != count)
            {
                return true;
            }

            var scope = literal is null ? this.Scope : binding.ClosureHeaderScope(literal);
            var parts = binding.RentTypes(2 * count);
            try
            {
                var compared = 0;
                var result = literal is null ? signature!.Components[1] : literal.ReturnType is { } returned ? binding.BindType(returned, scope) : null;
                var closedResult = result is null ? null : this.Type(required.Components[1]);
                var differs = closedResult is not null && !TyCtxt.StorageMatches(closedResult, result);
                for (var i = 0; i < count; i++)
                {
                    var part = literal is null ? signature!.Components[0].Components[i]
                        : literal.Parameters[i].Type is SyntaxFormKoto { Akind: KotoKind.InferredType } ? null : binding.BindType(literal.Parameters[i].Type, scope);
                    if (part is { } known && this.Type(inputs[i]) is { } closed)
                    {
                        differs |= !TyCtxt.StorageMatches(closed, known);
                        (parts[compared], parts[count + compared]) = (known, closed);
                        compared++;
                    }
                }

                return differs && binding.CallableSignatureRefuted(
                    binding.HeaderSignature(parts.AsSpan(0, compared), closedResult is null ? BoundType.Unit : result!),
                    binding.HeaderSignature(parts.AsSpan(count, compared), closedResult ?? BoundType.Unit),
                    this.Scope,
                    out _);
            }
            finally
            {
                binding.typeScratch.Return(parts, clearArray: true);
            }
        }

        // SPEC 15.3.7, 15.6.4 step 3, 10.8 (O-854 (I)): a known call signature compared at a parameter or at a Callable bound (InferFrom,
        // InferCallableSignature) is instantiated with the call's evidence variables (OpenKnownOrigins); its own Types are well formed
        // (its definition premise, the use's obligation), so their premises bound those variables as a call's inputs' do (q <= p for
        // `-> ref{q}/(ref{p}/..)`), each read as the declaration of the Item `callee` writes it, as at the Item's own call
        // (WrittenItemPart). None where the instantiation changes nothing (Instantiates).
        internal void CollectSignaturePremises(BoundType callee, BoundType instantiated, SignatureEvidence? known)
        {
            if (instantiated.Kind != BoundTypeKind.Function || !this.Instantiates(instantiated))
            {
                return;
            }

            var binding = this.Binding;
            var inference = this.EvidenceInference();
            var pairs = binding.ItemSubstitution(callee);
            var inputs = instantiated.Components[0].Components;
            for (var i = 0; i <= inputs.Count; i++)
            {
                var type = i < inputs.Count ? inputs[i] : instantiated.Components[1];
                binding.CollectInputPremises(binding.WrittenItemPart(known?.Binder, pairs, i) ?? type, type, null, inference, this.Frame.Node, pairs, known);
            }
        }

        // Whether a known signature that OpenKnownOrigins returned was instantiated by this call: its Origin summary names one of the call's
        // slot variables up to its last evidence variable (EvidenceVariableCount; none minted, none named). An argument's own Type never names
        // a slot variable of the call it is passed to, so this is "the instantiation changed the signature" without comparing Types.
        internal bool Instantiates(BoundType instantiated)
            => this.Binding.EvidenceVariableCount(this.Frame.Node) > 0 && this.Binding.NamesSlotVariable(instantiated, this.EvidenceInference());

        // The call's inference with its evidence variables counted as slot variables (OpenSlotVariables counts them again).
        internal OriginInference EvidenceInference()
        {
            var inference = this.BeginInference();
            inference.SlotVariableCount = Math.Max(inference.SlotVariableCount, this.Binding.EvidenceVariableCount(this.Frame.Node));
            return inference;
        }

        // SPEC 10.8, 4.3.1 Places (PLAN G1421): the place of a position whose first part is `first` in the call's evidence, its variables the call's solve's
        // (PlaceEvidence), which is begun where no evidence has begun it; KeepPlace keeps it so once the place's Type is formed, if the place has a variable.
        internal readonly PlaceSite EvidencePlace(Koto first) => new(first, first, 0, this.OriginInference ?? this.Binding.BeginOriginInference(this.KeptInference()));

        internal void KeepPlace(PlaceSite place) => this.OriginInference ??= place.Solve is { SlotVariableCount: > 0 } solve ? solve : null;

        // SPEC 10.5.1, 10.2.1: before its default applies, a Literal fits a position that holds an unbound slot only by the slot-free
        // structure its default would have; it binds no slot, and it is no evidence, so it meets the position as its default will
        // (FittedPattern of the Literal part: every pair layer whose binder evidence fixed formed; the owner's O-294 (b)). `met` is
        // that pattern, whose outer layer decides the operation the position is ranked by (SPEC 10.2.2's Literal row; PLAN G915).
        // Where the default has nothing to bind (DefaultBindsAt) its shape is not checked: the Literal fits the layer's target once
        // the binder is fixed.
        internal readonly bool FitsLiteralShape(BoundType pattern, BoundType shape, Koto literal, out BoundType? met)
        {
            var binding = this.Binding;
            met = null;
            if (this.Pattern(pattern) is not { } memberPattern)
            {
                return false;
            }

            var trial = binding.infer.Snapshot();
            var formedSlots = binding.RentSlotSet(CallSlotCount(this.SlotOwner)); // FittedPattern's formed layers; no FixedPattern is made here.
            try
            {
                met = binding.FittedPattern(memberPattern, this.SlotOwner, this.Frame, literal, ref formedSlots);
                return this.DefaultBindsAt(memberPattern, out var layer, out var fixedTarget)
                    ? binding.Infer(ShapeTarget(binding.LiteralInputType(met), shape), shape, this.Solve, this.Frame)
                    : layer!.Kind == BoundTypeKind.SemanticsApplication || binding.FitsLiteralPart(literal, binding.LiteralInputType(fixedTarget!), this.Scope);
            }
            finally
            {
                binding.infer.Rollback(trial);
                binding.ReturnSlotSet(formedSlots);
            }
        }

        // SPEC 10.2.1, 10.5.1 (the owner's O-341 (a), O-408 (a)): after selection, one step of OwnTypeSteps: each part of `row` at a
        // position that holds a slot still unsolved takes its own Type (OwnType: a Literal its default, SPEC 12.3, and 4.6.2 rule 3 for a
        // literal-only range boundary; a waiting nested call its resolution), recorded for the candidate's checks to run once more. Each
        // part that its default does not fit is bound at it for its own record (SPEC 23.1.2), and one of them is returned; `applied`
        // tells whether any own Type applied.
        internal readonly Koto? DefaultArguments(OwnTypeRow row, out bool applied)
        {
            var (unsolved, wholes) = (this.Binding.RentSlotSet(CallSlotCount(this.Binder)), this.Binding.wholes.Count);
            try
            {
                this.Binding.UnsolvedSlots(this.Call, this.Signature, this.Types, this.Lengths, this.Mapping, ref unsolved);
                applied = false;
                Koto? misfit = null;
                for (var i = 0; i < this.Mapping.Length; i++)
                {
                    var pattern = this.Binding.ParameterOf(this.Signature, this.Mapping[i])!;
                    misfit = this.DefaultPart(PartAt(this.Call, i), pattern, unsolved, row, ref applied) ?? misfit;
                }

                return this.DefaultWholes(wholes, unsolved, row, ref applied) ?? misfit;
            }
            finally
            {
                this.Binding.wholes.RemoveRange(wholes, this.Binding.wholes.Count - wholes);
                this.Binding.ReturnSlotSet(unsolved);
            }
        }

        // SPEC 10.5.1 bullet 2, 10.2.2 item 1 (PLAN G1266, the owner's O-408 (a)): the own Types gathered from argument i (ownTypes;
        // OwnTypeSteps' order), each position's once: evidence at the patterns that were open when the stage began, so that those of one
        // slot must agree whatever the order of the arguments (Infer), none being checked at another's.
        internal bool InferGathered(int i)
        {
            var (binding, rows, inferred) = (this.Binding, this.Binding.ownTypes, true);
            for (var p = this.OwnTypesFrom; this.Gathered && p < rows.Count; p++)
            {
                rows[p] = rows[p] with { Open = this.IsOpen(rows[p].Pattern) };
            }

            this.Gathered = false;
            for (var p = this.OwnTypesFrom; inferred && p < rows.Count;)
            {
                var (pattern, _, argument, place, open) = rows[p];
                var start = binding.positionParts.Count;
                for (; p < rows.Count && rows[p].Argument == argument && rows[p].Place == place; p++)
                {
                    binding.positionParts.Add(rows[p].Part);
                }

                inferred = argument != i || this.InferOwnTypes(pattern, start, open);
                binding.ClosePosition(start);
            }

            return inferred;
        }

        // SPEC 3.1.1 (the owner's O-737 (A)): an integer literal fits Wrapping<U> for every integer U, so its default's integer shape meets
        // a Wrapping layer's argument (FitsLiteralShape): at Wrapping<T> with T unbound it holds, beside an overload of an integer Type
        // too, where it is ambiguous ("A literal argument that fits overloads for both is ambiguous"); any other shape meets the layer.
        // IntegerAtWrapping decides that case, an integer shape at a Wrapping layer (InferLiteral reads it too: the owner's O-739 (A)).
        private static BoundType ShapeTarget(BoundType input, BoundType shape)
            => IntegerAtWrapping(input, shape) ? input.Components[0] : input;

        private static bool IntegerAtWrapping(BoundType input, BoundType shape)
            => shape.IsInteger && input is { Kind: BoundTypeKind.Constructed, Components: [_] } && input.Symbol?.LibraryDeclaration == KimiDeclarationId.Wrapping;

        // SPEC 14.9.2 (PLAN G924 rule B, R8): the value a part at a position of several parts is: a join's source's is the join's, the
        // outermost result target of the part, never the source's own; any other part's is its own.
        private static Koto PositionValue(Koto part)
        {
            while (ResultTarget(part) is { } target)
            {
                part = target;
            }

            return part;
        }

        // SPEC 7.7.1, 10.8: the Type `written` of a header's input `i`, at its pattern in `signature`. An Origin that it omits is the one that stands there: the
        // evidence variable of its place, whose bound AddOriginBound reads both ways, here at an Origin of the callee and at one of a slot once that is opened
        // (OpenSlotVariables). One that `signature` quantifies bounds nothing. So the layers that the header writes over the place bound that Origin.
        private bool InferHeaderInput(BoundType signature, int i, BoundType written, SignatureEvidence header)
        {
            var (binding, call, pattern, polarity) = (this.Binding, this.Frame.Node, signature.Components[0].Components[i], this.Binding.ComponentPolarity(signature, 0, 1, default));
            var place = header with { Source = ((FunctionKoto)header.Source).Parameters[i].Type };
            var opened = binding.OpenKnownOrigins(written, place.Binder, place.Source, call);
            if (!ReferenceEquals(opened, written) && this.OriginPattern(pattern) is { } formed)
            {
                var inference = this.EvidenceInference();
                var enclosing = inference.Quantifiers.Enter(signature, signature);
                binding.CollectOriginInference(formed, opened, inference, call, polarity);
                inference.Quantifiers.Leave(enclosing);
                binding.CollectInputPremises(null, opened, null, inference, call, default, null);
            }

            return binding.Infer(pattern, written, this.Solve, this.Frame, lengths: true, structural: true, evidence: place, polarity: polarity);
        }

        // One position of own Types, from `start` on: its one part's (InferOwnType), or its parts' common Type and then the literals beside
        // them at it.
        private bool InferOwnTypes(BoundType pattern, int start, bool open)
        {
            var (binding, typed) = (this.Binding, false);
            var end = binding.positionParts.Count;
            if (end - start == 1)
            {
                return !open || this.InferOwnType(pattern, Core(binding.positionParts[start]).Node!);
            }

            _ = binding.PositionKind(start, end, out var type, ref typed, out _);
            return (!open || this.InferAdaptedParts(pattern, type, start, end)) && (this.IsOpen(pattern) || this.InferBeside(pattern, start, end));
        }

        // Gathers the own Types of the position [start, end) (ownTypes).
        private readonly void Gather(BoundType pattern, int start, int end)
        {
            var binding = this.Binding;
            var place = binding.ownTypes.Count;
            for (var i = start; i < end; i++)
            {
                binding.ownTypes.Add((pattern, binding.positionParts[i].Node!, this.Reading, place, false));
            }
        }

        // SPEC 10.8: the evidence of the parts at a position (Binding.ArgumentKinds.Positions.cs) for the slots of its pattern.
        private bool InferPosition(BoundType pattern, int start, bool late)
        {
            var binding = this.Binding;
            var end = binding.positionParts.Count;
            if (end - start != 1)
            {
                return this.InferParts(pattern, start, end, late);
            }

            var part = binding.positionParts[start];
            var core = Core(part);
            var kind = binding.KindOf(core);
            if (kind == PartKind.Function && core.Node! is FunctionKoto closure)
            {
                return late || this.InferAnonymous(pattern, part, closure);
            }

            switch (kind)
            {
                case PartKind.Aggregate:
                    return this.InferComposite(pattern, start, end, late);
                case PartKind.Literal:
                    return this.InferLiteral(pattern, core.Node!, late);
                case PartKind.Typed when binding.DefaultOf(core) is not null:
                    if (late)
                    {
                        this.Gather(pattern, start, end); // SPEC 10.5.1 bullet 2: after every literal's default (InferGathered).
                    }

                    return true;
                default:
                    if (binding.OwnTypeAt(core, pattern) is not { } own)
                    {
                        return true;
                    }

                    var actual = binding.RegionValuesAt(own, core.Location);

                    // SPEC 14.9.2 step 3: a part that awaits its position is evidence as a Literal's default is, only for slots no other
                    // evidence binds, in the late pass.
                    return binding.AwaitsPosition(core)
                        ? !late || !this.IsOpen(pattern) ||
                            this.InferAdapted(pattern, actual, part)
                        : late || this.InferAdapted(pattern, actual, part);
            }
        }

        // An anonymous function: once bound, its Type at any pattern but a Function Type (where its signature meets the pattern after
        // selection); always the Types its header writes, at a pattern with a call signature (InferClosureHeader).
        private bool InferAnonymous(BoundType pattern, in ArgumentPart part, FunctionKoto closure)
            => (this.Binding.OwnTypeAt(closure, pattern) is not { } actual || this.InferAdapted(pattern, actual, part)) &&
                this.InferClosureHeader(pattern, closure);

        // SPEC 10.8, 10.2: a Type at the pattern of its position, through the common adaptation.
        private bool InferAdapted(BoundType pattern, BoundType actual, in ArgumentPart source, BoundMemberPath? path = null, bool receiver = false)
            => this.AdaptPart(pattern, actual, source, path, receiver) is { } adapted &&
                this.InferFrom(pattern, adapted, new(source, this.Binding.WasDeferred(source)));

        // SPEC 10.2.2 step 1, 10.8, 6.5.2 step 2: one argument part's Type adapted at its pattern (AdaptationPattern); a Type slot that
        // evidence binds stays a slot, so no argument's adaptation follows another's Type binding. Null where it does not adapt.
        private readonly BoundType? AdaptPart(BoundType pattern, BoundType actual, in ArgumentPart source, BoundMemberPath? path = null, bool receiver = false)
        {
            if (this.AwaitsLayer(pattern))
            {
                return actual;
            }

            return this.Binding.AdaptInput(
                source, this.AdaptationPattern(pattern, source), actual, this.View, path, this.DeclaringType, out var adapted, out _, out _, receiver: receiver, deferAcquisition: true)
                ? adapted : null;
        }

        // SPEC 10.8, 10.2: whether the outermost layer of a part's position is an application that is formed only once another source fixes its
        // binder (no exact source, IsExactSource, which fixes it itself). A part adapts at the formed layer alone, which may lend what no
        // layer would acquire, so until then it keeps its own Type and gives no evidence (Infer), and its source is read again.
        private readonly bool AwaitsLayer(BoundType pattern)
            => pattern is { Kind: BoundTypeKind.SemanticsApplication, Symbol: { } pair } && FrameSlot(this.SlotOwner, pair.Root) >= 0 &&
                this.Binding.LayerBinding(pair, this.SlotOwner, this.Frame) is null && !IsExactSource(pattern, this.SlotOwner, this.Frame);

        // SPEC 10.2, 10.8, 6.5.2 step 2: the pattern a part adapts at: under the bindings fixed before any evidence (FixedPattern), with each
        // structured application of its outer layers formed under the binder its sources fixed (FittedPattern; the owner's O-283 (a)), and
        // every pair layer so for a Literal, which is no evidence (SPEC 10.5.1; the owner's O-294 (b)). With no slot open it is a part of the call (InView).
        private readonly FixedPattern AdaptationPattern(BoundType pattern, ArgumentPart? source)
        {
            var formed = this.Binding.RentSlotSet(CallSlotCount(this.SlotOwner));
            try
            {
                var given = FixedPattern.Of(this.Binding, this.Binding.FittedPattern(pattern, this.SlotOwner, this.Frame, source, ref formed), this.Fixed, formed);
                return given.NamesOpenSlot ? given : FixedPattern.Open(this.InView(given.Type)!);
            }
            finally
            {
                this.Binding.ReturnSlotSet(formed);
            }
        }

        // SPEC 10.5.1, 14.9.2 step 2, 10.2 (DECISIONS BU-43 as amended by G729): a typed position of several parts, or a Call one whose
        // typed parts have no common Type below a slot the candidate does not fix (InferParts), is one control-flow argument whose
        // sources are its parts. Each typed part (those PositionType takes; a part awaiting its call has no supplied Type, so none is
        // deferred) adapts at the pattern as an argument part does (AdaptPart), and the adapted parts' common Type (SelectCommonType,
        // 14.9.2 step 2) is evidence once (InferFrom): a borrow's Origin is the region covering every part's Loan, and an Origin in which
        // the parts differ at a contravariant position is a variable of the call's solve (PlaceEvidence). Where they have no
        // common Type, there is none, and the candidate is inapplicable (SPEC 10.5.1 ¶2). At a `ref` over an open slot, a reference part
        // whose position's Type `meet` (PositionType; null where it has none) is a read Type below its layers adapts at the reference to
        // that Type, as it does where the candidate fixes it (SPEC 10.2, one shared reference through layers; 10.2.2 item 1; PLAN G3387).
        // At a slot the candidate does not fix (NamesOpenSlot), which takes the position's Type whole, a literal beside them makes it the
        // read Type their references reach (BesideLiterals, as PositionType forms it; SPEC 4.3.1, 10.5.1: `consume([n, 1])` binds
        // `T = i32`; PLAN G858's call form, G2551); a fixed slot, an explicit Type argument or the receiver's, keeps its Type and each part
        // is fitted to it (10.8, 10.5.1 ¶2).
        private bool InferAdaptedParts(BoundType pattern, BoundType? meet, int start, int end)
        {
            var binding = this.Binding;
            if (this.AwaitsLayer(pattern))
            {
                this.Frame.MeetOpenLayer(); // The parts may have a common Type only at the formed layer.
                return true;
            }

            var adapted = binding.adaptedPartTypes;
            adapted.Clear();
            var literal = false;
            var read = meet is { SafeReferent: null } && this.AdaptationPattern(pattern, null) is { NamesOpenSlot: true, Type.Semantics: SemanticsKind.Ref }
                ? binding.types.Reference(SemanticsKind.Ref, meet, null) : null;
            for (var i = start; i < end; i++)
            {
                var part = binding.positionParts[i].Node!;
                literal |= IsUnfittedLiteral(part);
                if (binding.TypedPositionPart(part) is { } actual)
                {
                    if (this.AdaptPart(read is not null && actual.SafeReferent is not null ? read : pattern, actual, part) is not { } type)
                    {
                        adapted.Clear();
                        return false;
                    }

                    adapted.Add(type);
                }
            }

            var (scope, place) = (binding.ConstraintScope(binding.positionParts[start].Location), this.EvidencePlace(binding.positionParts[start].Node!));
            var common = binding.SelectCommonType(adapted, scope, place, out _);
            this.KeepPlace(place);
            adapted.Clear();
            common = literal && pattern.Kind == BoundTypeKind.Parameter && binding.NamesOpenSlot(pattern, this.Fixed, default)
                ? binding.BesideLiterals(common, scope, place.Site) : common;
            return common is not null && this.InferFrom(pattern, common, new(null, Relations: false));
        }

        // SPEC 10.8: the evidence of an adapted Type at the pattern of its position. `part` carries the facts the adapted part gives: its
        // node, whose known call signature binds a Function pattern (none for a position of several parts), and whether it is a nested
        // call checked against this candidate, which supplies relations for checking, never outer slot evidence.
        private bool InferFrom(BoundType pattern, BoundType actual, PartEvidence part)
        {
            var binding = this.Binding;
            var binder = this.Binder;
            var callee = actual;
            actual = binding.SignatureAtFunction(this.AdaptationPattern(pattern, part.Part).Type, actual);

            // SPEC 8.1.2, 10.8: Origins are matched at the formed pattern only (OriginPattern); Infer forms the pattern itself.
            var matched = this.OriginPattern(pattern);
            var formed = matched ?? binding.FormedApplication(pattern, this.SlotOwner, this.Frame);
            var known = part.Part is { } source && formed.Kind == BoundTypeKind.Function && actual.Kind == BoundTypeKind.Function
                ? new SignatureEvidence(CalleeBinder(callee, actual), source.Node!, source.Node!) : (SignatureEvidence?)null;
            var quantifier = known is { } evidence ? evidence.Binder ?? evidence.Source : null; // The argument itself binds nothing.
            if (matched is not null)
            {
                binding.MatchInputOrigins(matched, actual, binder, this.Origins, this.Inputs, quantifier);
                var instantiated = known is { } occurrence ? binding.OpenKnownOrigins(actual, occurrence.Binder, occurrence.Source, this.Frame.Node) : actual;
                if (actual.CarriesOrigin && (matched.CarriesOrigin || (known is not null && this.Instantiates(instantiated))))
                {
                    // SPEC 10.8 (O-854 (I)), 10.7, 15.3.6: the known signature's per-call Origins are instantiated in this comparison as the
                    // call's evidence variables (OpenKnownOrigins, the slot bindings' one form), so every position of the comparison, a
                    // part without a slot (fit by 10.7) included, bounds them at its polarity under the ordinary rules; the slots read them
                    // only as bounds (BecomesSlotVariable). They are slot variables of the call (OpenSlotVariables), counted here.
                    binding.CollectOnce(matched, instantiated, this.EvidenceInference(), this.Frame.Node, known: quantifier);
                    this.CollectSignaturePremises(callee, instantiated, known);
                }
            }

            // SPEC 10.8, 10.7, 3.8: an erasure is matched as its fit relates it (ErasureSignatureFits), at the pattern's own Function Type (BelowLayers),
            // never at `formed`, whose caller's terms Infer would form again (FormedApplication); a value of a common Function Type by subtyping,
            // its result Never a Type like any other.
            pattern = binding.SubstituteStoredOrigins(IsErasure(callee, formed) ? binding.CompatibleSignature(actual, BelowLayers(pattern)) : pattern, binder, this.Origins.Slice(0, this.OriginCount), this.InputSpan());
            if (part.Relations)
            {
                return true;
            }

            var structural = formed.Kind == BoundTypeKind.Function;
            return binding.Infer(
                pattern,
                actual,
                this.Solve,
                this.Frame,
                inferOrigins: true,
                lengths: true,
                structural: structural,
                evidence: known,
                relateLater: true);
        }

        // SPEC 10.5.1 (the owner, 2026-10-26; O-408 (a)), 14.9.2: a join's position of several parts is evidence once, by its kind: a
        // Typed one by its typed parts each adapted at the pattern (InferAdaptedParts), in the early pass, and so a Call one whose typed
        // parts have no common Type (U1.6g (a): `typed`) where the pattern names a slot the candidate does not fix (NamesOpenSlot):
        // their meet, not each part's Type, is the evidence there, so parts that do not meet make the candidate inapplicable
        // (SPEC 10.5.1 ¶2, 4.3.1; PLAN G1841), while at a pattern the candidate fixes
        // the fit fits each part, so each bounds the pattern's Origins (SPEC 15.3.6) and none decides the candidate here. Either one also evidences the places of the aggregate parts beside its typed parts, walked at the
        // value's expected Type as an Aggregate position's (4.3.1 Places): a whole at a bare slot (WholeEvidence), else evidence at each
        // child place, which meets the typed parts' binding of its slots without adaptation (10.8), a fixed one fitted after the solve.
        // Typed parts that took their own Types (TypedAlone) are no evidence before the late pass, which gathers the position (Gather), as
        // a lone one (SPEC 10.5.1 bullet 2), but for one that a slot takes whole (BindWholes).
        // In the late pass each literal beside a Typed one's typed parts is fitted to the complete Type they bound, which its own Type
        // never shapes (10.5.1 ¶2), and its temporary there (the join's, PositionValue) bounds the call's per-call Origin as a lone
        // literal's does (InferLiteral; SPEC 10.2 row 2, 3.6, 15.6.4: `fx([n, 1])` at `Array<ref{a}/i32>`; PLAN G2551o), and
        // so each literal at its aggregate parts' places, walked as in the early pass (`fxx([m, [1]])`).
        // A Literal one by its first literal's default in the late pass, as a Call one whose literals took their defaults (they bind
        // first, DefaultParts); an Aggregate one by its child positions, and so a Call one with no typed part where no part failed, at
        // its value's expected Type (SPEC 10.5.1: a literal source beside a waiting one is classified by its parts; PLAN G2551); any
        // other Call one and one Never in every source none.
        private bool InferParts(BoundType pattern, int start, int end, bool late)
        {
            var binding = this.Binding;
            var typed = false;
            switch (binding.PositionKind(start, end, out var type, ref typed, out var failed))
            {
                case PartKind.Aggregate:
                    return this.InferComposite(pattern, start, end, late);
                case PartKind.Literal:
                    return this.InferLiteral(pattern, binding.FirstLiteral(start, end) ?? throw new InvalidOperationException("A Literal position holds a literal (InternalInvariant)."), late);
                case PartKind.Typed when type is not null && binding.TypedAlone(start, end):
                    var plain = binding.PartsShape(start, end) is null;
                    if (late && (plain || binding.ExpectedTypeOf(pattern).Kind != BoundTypeKind.Parameter))
                    {
                        this.Gather(pattern, start, end);
                        return true;
                    }

                    return plain || this.InferComposite(binding.ExpectedTypeOf(pattern), start, end, late);
                case PartKind.Typed when type is not null && !late:
                case PartKind.Call when typed && !late && binding.NamesOpenSlot(pattern, this.Fixed, default):
                    return this.InferAdaptedParts(pattern, type, start, end) && this.InferUntyped(pattern, start, end);
                case PartKind.Call when typed && !late:
                    for (var i = start; i < end; i++)
                    {
                        if (binding.TypedPositionPart(binding.positionParts[i].Node!) is { } actual && this.AdaptPart(pattern, actual, binding.positionParts[i]) is { } adapted)
                        {
                            _ = this.InferFrom(pattern, adapted, new(null, Relations: false));
                        }
                    }

                    return binding.PartsShape(start, end) is null || this.InferComposite(binding.ExpectedTypeOf(pattern), start, end, late);
                case PartKind.Typed when type is not null && !this.IsOpen(pattern):
                    return this.InferBeside(pattern, start, end);
                case PartKind.Call when binding.FirstLiteral(start, end) is { } literal && binding.DefaultOf(literal) is not null:
                    return this.InferMixedRanges(pattern, start, end, late) && this.InferLiteral(pattern, literal, late);
                case PartKind.Call when !typed && !failed && binding.PartsShape(start, end) is not null:
                    return this.InferComposite(binding.ExpectedTypeOf(pattern), start, end, late);
                case PartKind.Call when !failed:
                    return this.InferMixedRanges(pattern, start, end, late);
                default:
                    return true;
            }
        }

        // SPEC 10.5.1 ¶2, 10.2.2 item 1, 4.3.1 Places: the aggregate parts beside the typed parts of a position, whose meet the pattern has taken
        // (InferAdaptedParts), at the value's expected Type. At a layer the typed parts may be borrows, no parts of the place below it: there they
        // stand by the slot's binding alone.
        private bool InferUntyped(BoundType pattern, int start, int end)
        {
            var binding = this.Binding;
            if (binding.PartsShape(start, end) is null)
            {
                return true;
            }

            var own = binding.positionParts.Count;
            for (var i = start; i < end; i++)
            {
                if (pattern.Kind is not (BoundTypeKind.Semantics or BoundTypeKind.SemanticsApplication) || binding.TypedPositionPart(binding.positionParts[i].Node!) is null)
                {
                    binding.positionParts.Add(binding.positionParts[i]);
                }
            }

            var inferred = this.InferComposite(binding.ExpectedTypeOf(pattern), own, binding.positionParts.Count, late: false);
            binding.ClosePosition(own);
            return inferred;
        }

        // The late pass of the literals and aggregate parts beside the typed parts of a position, at the complete Type that they bound.
        private bool InferBeside(BoundType pattern, int start, int end)
        {
            var binding = this.Binding;
            for (var i = start; i < end; i++)
            {
                if (IsUnfittedLiteral(binding.positionParts[i].Node!))
                {
                    _ = this.InferLiteral(pattern, PositionValue(binding.positionParts[i].Node!), late: true);
                }
            }

            return binding.PartsShape(start, end) is null || this.InferComposite(binding.ExpectedTypeOf(pattern), start, end, late: true);
        }

        // SPEC 4.6.2, 10.5.1: of the waiting parts of a position each mixed range is evidence as it is as a direct argument.
        private bool InferMixedRanges(BoundType pattern, int start, int end, bool late)
        {
            var fits = true;
            for (var i = start; i < end; i++)
            {
                fits &= this.Binding.MixedRangeOf(i) is null || this.InferComposite(this.Binding.ExpectedTypeOf(pattern), i, i + 1, late);
            }

            return fits;
        }

        // SPEC 10.2.1, 10.8 (the owner's O-343 (a), O-347 (a)): whether a Literal's default has anything to bind at `pattern`. A Literal
        // is no evidence, and its default binds only slots no evidence binds: along the outer layers, a pair layer whose target holds no
        // slot left unbound (a closed leaf, or a Type slot another input bound) gives it no Type to bind, whatever fixes the binder and
        // whenever, so the Literal fits that target once the binder is fixed (SPEC 12.3), in any argument order and beside an expected
        // result; `layer` is that layer and `target` its fixed target. The pair's original whose target evidence fixed (SlotFrame.Targets)
        // is such a layer ("Where the target of the original .. is already fixed, a literal there fits that target"), and so is the bare
        // target, `layer` itself then. The original of an open target, and a layer over a slot still open, are where the default binds
        // (the binder owner when nothing else fixes it). Read by the shape check before selection (FitsLiteralShape) and by the late
        // pass (InferLiteral).
        private readonly bool DefaultBindsAt(BoundType pattern, out BoundType? layer, out BoundType? target)
        {
            while (pattern is { Kind: BoundTypeKind.Semantics or BoundTypeKind.SemanticsApplication, Components: [var inner] })
            {
                if (pattern.Kind == BoundTypeKind.SemanticsApplication &&
                    this.FrameType(inner) is { } fixedTarget)
                {
                    (layer, target) = (pattern, fixedTarget);
                    return false;
                }

                pattern = inner;
            }

            target = this.FrameType(OriginalTarget(pattern) ?? pattern);
            layer = target is null ? null : pattern;
            return target is null;
        }

        // SPEC 10.2.1: a Literal is evidence only through its default, applied to the selected candidate, for slots no other evidence binds;
        // at a fixed `ref/U` it is a borrowed temporary (InferTemporary). SPEC 10.8, 12.3.1 (PLAN G1266; the owner's O-343 (a), O-408 (a)):
        // at an exact source (IsExactSource) whose target is fixed, its own Type is that target, an owner Type, so it is the exact source
        // of a binder that no source has fixed yet (Selector: neither a binding nor selector evidence) and binds it to owner (IsSource).
        private bool InferLiteral(BoundType pattern, Koto literal, bool late)
        {
            if (!late)
            {
                return true;
            }

            var binding = this.Binding;
            var fixedType = this.FrameType(pattern);
            BoundType? layer = null;
            BoundType? target = null;
            if (fixedType is null && this.DefaultBindsAt(pattern, out layer, out target))
            {
                // SPEC 3.1.1, 10.5.1 (the owner's O-739 (A)): no default is a wrapping Type, so an integer literal binds nothing at an open
                // Wrapping layer (IntegerAtWrapping), in any argument order: the checks run once more meet it there once another source binds it.
                return (binding.DefaultOf(literal) is { } own && IntegerAtWrapping(binding.LiteralInputType(pattern), own)) || this.InferOwnType(pattern, literal);
            }

            if (layer is { Kind: BoundTypeKind.Parameter })
            {
                // SPEC 10.8: a literal at the original whose target is fixed has that target there as an open one has its default (InferOwnType):
                // the pair is the layer that the binder's sources form, an owner one where none has fixed it.
                return this.InferAdapted(pattern, target!, literal);
            }

            if (layer is { Kind: BoundTypeKind.SemanticsApplication, Symbol: { } selector } && IsExactSource(layer, this.SlotOwner, this.Frame) &&
                FrameSlot(this.SlotOwner, selector.Root) is >= 0 and var slot && Selector(this.Frame, slot) is null)
            {
                _ = binding.IsSource(this.Frame, slot, target!, layer.Components[0]); // No source to compare with: it fixes the binder.
            }

            // Nothing for the default to bind: a temporary borrowed under a binder already fixed `ref` (by evidence or the expected result;
            // a literal's own Type fixes owner) supplies its Origin, at the complete Type or at the formed layer.
            _ = this.MaterializeAt(pattern, fixedType ?? this.AdaptationPattern(pattern, literal).Type, literal);
            return true;
        }

        // SPEC 10.2.1 (O-341 (a)): a part's own Type after selection (DefaultOf: a literal's default, a nested call's resolution) is
        // evidence, in the late pass, for slots no other evidence binds; a nested call's is no relation-only input then.
        private bool InferOwnType(BoundType pattern, Koto part)
            => this.Binding.DefaultOf(part) is not { } own ||
                (this.AdaptPart(pattern, own, part) is { } adapted && this.InferFrom(pattern, adapted, new(part, false)));

        // SPEC 10.2 row 2, 15.3.6: a temporary borrowed at `ref{a}/U` (a Literal fitted at U, a Tuple or array literal or a mixed range)
        // supplies its Place Origin as an input of `a`, at the root and at every nested position: matched (MatchInputOrigin) and a bound of
        // the call's Origin solve, as a typed input's Origin is (InferAdapted). Every `ref` layer a parameter writes has an Origin (SPEC 15.3
        // input completion), so a pattern that names none is a slot's (a bare slot or a pair original), whose solved Type gave U: there the
        // temporary's fit bounds the slot's solution as a checked argument's does (SPEC 10.8 Solving; PLAN G2789, the owner's O-1038 (B)),
        // through its row (OwnContribution: a literal waits), over which J2 opens the solution's variable (CollectPositionNames), as for `idr(1)`.
        private void InferTemporary(BoundType pattern, Koto part)
        {
            if (pattern.Origin is not { } origin)
            {
                return;
            }

            var binding = this.Binding;
            var place = binding.PlaceOrigin(part, PlaceUse.Shared);
            binding.MatchInputOrigin(origin, place, this.Binder, this.Origins, this.Inputs);
            this.Binding.AddInputBound(this.BeginInference(), origin, place);
        }

        // SPEC 10.2 row 2, 3.6: the Type a part stands at, where `at` is the pattern or the slot's solved Type: at a `ref/U` the part is its
        // owner temporary U, borrowed at `pattern` (InferTemporary); anywhere else `at` itself.
        private BoundType MaterializeAt(BoundType pattern, BoundType at, Koto owner)
        {
            if (this.Binding.Materialization(owner, at, this.Scope) is not { } temporary)
            {
                return at;
            }

            this.InferTemporary(pattern, owner);
            return temporary;
        }

        // SPEC 10.8, 4.3.1, 4.6.2: a Tuple or array literal or a mixed range, part by part at their places (EvidencePlaces: an array's
        // one element place; PLAN G1841, G978); at a bare slot, a pair's original and `s/V` the whole, recorded for WholeEvidence (BindWholes). A composite at
        // `ref/T` borrows its temporary, whose Origin binds the input's: it gives no evidence at the borrow, and it is an owner value at
        // any T. A join position of aggregates goes by their child positions likewise (SPEC 10.5.1, 14.9.2), and its temporary is the
        // join's (PositionValue).
        private bool InferComposite(BoundType pattern, int start, int end, bool late)
        {
            var binding = this.Binding;
            var part = binding.positionParts[start].Node!;
            var owner = PositionValue(part);
            pattern = this.MaterializeAt(pattern, pattern, owner);

            var source = KotoHelper.UnwrapParentheses(part);

            var taker = pattern.Kind == BoundTypeKind.SemanticsApplication ? pattern.Components[0] : pattern; // At `s/V` the slot V takes it (SPEC 10.8, Semantics).
            if (source is RangeKoto mixed && IsMixedRange(mixed) && taker.Kind != BoundTypeKind.Parameter)
            {
                return this.InferMixedRange(pattern, mixed, late);
            }

            if (taker.Kind == BoundTypeKind.Parameter)
            {
                // SPEC 10.5.1, 10.8 Solving (WholeEvidence): a whole at a slot no fixed binding solves is gathered with the slot's
                // other wholes and evidence and bound once, at the pass's end (BindWholes); an earlier argument's binding never shapes it.
                // SPEC 4.3.1 Places, 10.1 step 4, 10.8: a slot the expected result filled (Filled) takes no whole, and in the late pass
                // only a slot that steps 3 and 4 left unbound (Left) takes its literals whole; a slot they bound gives the parts their
                // expected Type, as a fixed binding does.
                var fixedType = FixedPattern.Of(binding, taker, this.Fixed, default).Type;
                var solved = ReferenceEquals(fixedType, taker) ? this.FrameType(taker) : fixedType;
                var open = OwnSlot(taker, this.SlotOwner) is >= 0 and var slot && !this.FixedSlot(slot) &&
                    (solved is null || (!this.Filled.Contains(slot) && (!late || this.Left.Contains(slot))));
                if (open)
                {
                    for (var i = start; i < end; i++)
                    {
                        var whole = PositionValue(binding.positionParts[i].Node!);
                        if (i == start || !ReferenceEquals(binding.wholes[^1].Part, whole))
                        {
                            binding.wholes.Add((pattern, whole));
                        }
                    }
                }

                if (open || pattern.Kind == BoundTypeKind.SemanticsApplication)
                {
                    return true;
                }

                pattern = this.MaterializeAt(pattern, solved!, owner); // G2789: at the slot's solved Type, as at a pattern (SPEC 10.2 row 2).
            }

            var fits = true;
            for (var i = start; i < end; i++)
            {
                // Each array literal or fill at the position, whatever its order, as each part of an element place is (SPEC 10.5.1).
                fits &= KotoHelper.UnwrapParentheses(binding.positionParts[i].Node!) is not ArrayLiteralKoto array ||
                    this.InferArrayLength(pattern, array);
            }

            for (var i = 0; i < binding.EvidencePlaces(start, end); i++)
            {
                var child = binding.positionParts.Count;
                var element = binding.AddEvidencePlace(start, end, i, pattern);
                fits &= element is null || this.InferPosition(element, child, late);
                binding.ClosePosition(child);
                if (element is null)
                {
                    break; // A pattern of another shape (ExpectedChild, alike at every place) is no evidence: probing reports it once the target is fixed.
                }
            }

            return fits;
        }

        // An array literal's length binds the function's length slot of a fixed-array pattern.
        private readonly bool InferArrayLength(BoundType pattern, ArrayLiteralKoto array)
        {
            if (pattern.Kind != BoundTypeKind.FixedArray || pattern.LengthExpression is not { Parameter: { } parameter } ||
                !ReferenceEquals(parameter.Scope.Owner, this.Binder))
            {
                return true;
            }

            var length = array.FillLength is null ? this.Binding.InternLength(LengthOperation.Constant, array.Elements.Count) : HirTables.FillCount(array);
            if (length is null || (this.Lengths[parameter.Slot] is { } previous && !ReferenceEquals(previous, length)))
            {
                return false;
            }

            this.Frame.SetLength(parameter.Slot, length);
            return true;
        }

        // SPEC 4.6.2: a mixed range's typed boundary is evidence first; after all other evidence, a literal-only boundary whose S or E
        // is still unknown takes the other boundary's integer Type, else i32 (rules 2 and 3).
        private readonly bool InferMixedRange(BoundType pattern, RangeKoto mixed, bool late)
        {
            var binding = this.Binding;
            if (!binding.IsRangeShape(mixed, pattern))
            {
                return true; // Probing reports a shape mismatch once the target is fixed.
            }

            var startLiteral = mixed.Start is { } first && IsLiteralOnlyPosition(first);
            var endLiteral = mixed.End is { } last && IsLiteralOnlyPosition(last);
            if ((mixed.Start is not null && !startLiteral && !this.InferBoundary(pattern.Components[0], mixed.Start)) ||
                (mixed.End is not null && !endLiteral && !this.InferBoundary(pattern.Components[1], mixed.End)))
            {
                return false;
            }

            return (!startLiteral ||
                this.InferLiteralBoundary(pattern.Components[0], mixed.Start!, binding.IndependentRangeBoundary(mixed.End, binding.EndType), late)) &&
                (!endLiteral ||
                this.InferLiteralBoundary(pattern.Components[1], mixed.End!, binding.IndependentRangeBoundary(mixed.Start, binding.StartType), late));
        }

        // SPEC 4.6.2, 3.5.3: a typed range boundary contributes the read Type it supplies; a boundary is never waiting.
        private readonly bool InferBoundary(BoundType pattern, Koto boundary)
        {
            var binding = this.Binding;
            var source = KotoHelper.UnwrapParentheses(boundary);
            if (this.Binding.ArgumentTypeAt(source) is not { } actual || ReferenceEquals(actual, BoundType.Never))
            {
                return true; // SPEC 10.8: a Never-typed boundary is no evidence.
            }

            actual = KotoHelper.UnwrapParentheses(source.Parent!) is RangeKoto && binding.ReadTypeReferent(actual, source) is { } read ? read : actual;
            if (this.OriginPattern(pattern) is { } formed)
            {
                binding.MatchInputOrigins(formed, actual, this.Binder, this.Origins, this.Inputs); // As InferAdapted.
            }

            pattern = binding.SubstituteStoredOrigins(pattern, this.Binder, this.Origins.Slice(0, this.OriginCount), this.InputSpan());
            return binding.Infer(pattern, actual, this.Solve, this.Frame, inferOrigins: true, lengths: true);
        }

        // SPEC 8.1.2, 10.8: the pattern an input's Origins are matched at: formed (FormedApplication), or null while it still holds an
        // open application, which withholds them until the source is read again (MeetOpenLayer), also of a nested call that supplies
        // relations alone. InferAdapted, InferParts and range boundaries read it.
        private readonly BoundType? OriginPattern(BoundType pattern)
        {
            if (!this.Binding.HasOpenApplication(pattern, this.SlotOwner, this.Frame))
            {
                return this.Binding.FormedApplication(pattern, this.SlotOwner, this.Frame);
            }

            this.Frame.MeetOpenLayer();
            return null;
        }

        // SPEC 4.6.2: in the late pass, a literal-only boundary whose S or E no other evidence fixed takes the other boundary's integer
        // Type (rule 2), or its default once DefaultArguments applied it to the selected candidate.
        private readonly bool InferLiteralBoundary(BoundType pattern, Koto boundary, BoundType? other, bool late)
            => !late || !this.IsOpen(pattern) ||
                (this.Binding.DefaultOf(boundary) ?? this.Binding.RangeTyping(boundary, other)) is not { } type ||
                this.Binding.Infer(pattern, type, this.Solve, this.Frame, lengths: true);

        // The own Types of a part's leaves of `kind` at the positions that hold an unsolved slot: the part itself, the elements of a
        // Tuple or array literal (a whole a slot takes recorded for DefaultWholes) and the literal-only boundary of a mixed range.
        private readonly Koto? DefaultPart(in ArgumentPart part, BoundType pattern, SlotSet unsolved, OwnTypeRow row, ref bool applied)
        {
            var start = this.Binding.OpenPosition(part);
            var misfit = this.DefaultPosition(start, pattern, unsolved, row, ref applied);
            this.Binding.ClosePosition(start);
            return misfit;
        }

        // `row` is OwnTypeSteps' row, a filter of the parts that take their own Types now (TakesOwnType); the rows are of two kinds (a
        // literal's default, then a waiting nested call's own Type; O-408 (a)), so the single-part case below names both.
        private readonly Koto? DefaultPosition(int start, BoundType pattern, SlotSet unsolved, OwnTypeRow row, ref bool applied)
        {
            var binding = this.Binding;
            var end = binding.positionParts.Count;
            if (!this.Binding.MentionsSlots(pattern, this.SlotOwner, unsolved))
            {
                return null;
            }

            if (binding.LiteralInputType(pattern) is not { Kind: BoundTypeKind.Parameter } slot || binding.PartsShape(start, end) is null)
            {
                return this.DefaultPlace(start, pattern, unsolved, row, ref applied);
            }

            for (var i = start; i < end; i++)
            {
                binding.wholes.Add((slot, binding.positionParts[i].Node!));
            }

            return null;
        }

        // SPEC 4.3.1 Places, 10.5.1: the own Types of the parts of the literals that a slot takes whole, which the walk recorded from `mark` on:
        // their places are one, from every argument together (as BindWholes meets them, but for a whole that holds a part of Type Never, whose
        // other parts take theirs too).
        private readonly Koto? DefaultWholes(int mark, SlotSet unsolved, OwnTypeRow row, ref bool applied)
        {
            var binding = this.Binding;
            Koto? misfit = null;
            for (var place = binding.positionParts.Count; binding.OpenWhole(mark) is { } slot; binding.ClosePosition(place))
            {
                misfit = this.DefaultPlace(place, slot, unsolved, row, ref applied) ?? misfit;
            }

            return misfit;
        }

        // The own Types of the parts of one place, at `pattern` or within the whole that its slot takes.
        private readonly Koto? DefaultPlace(int start, BoundType pattern, SlotSet unsolved, OwnTypeRow row, ref bool applied)
        {
            var binding = this.Binding;
            var end = binding.positionParts.Count;
            if (end - start != 1)
            {
                return this.DefaultParts(start, pattern, unsolved, row, ref applied);
            }

            var source = Core(binding.positionParts[start]);
            var own = binding.KindOf(source);
            if (own is PartKind.Literal or PartKind.Call)
            {
                return binding.TakesOwnType(source.Node!, row) ? this.Default(source.Node!, binding.OwnType(source.Node!, this.Scope), ref applied) : null;
            }

            if (binding.MixedRangeOf(start) is { } range)
            {
                return row.Kind == PartKind.Literal ? this.DefaultRange(range, pattern, unsolved, ref applied) : null;
            }

            return this.DefaultChildren(start, end, pattern, unsolved, row, ref applied);
        }

        // SPEC 4.6.2: a mixed range's literal-only boundary is a Literal part; the other one is typed (a range with a waiting one is a Call).
        private readonly Koto? DefaultRange(RangeKoto range, BoundType pattern, SlotSet unsolved, ref bool applied)
        {
            var ranged = pattern is { Kind: BoundTypeKind.Constructed, Components.Count: 2 };
            var misfit = this.DefaultBoundary(range.Start, range.End, ranged ? pattern.Components[0] : pattern, this.Binding.EndType, unsolved, ref applied);
            return this.DefaultBoundary(
                range.End, range.Start, ranged ? pattern.Components[1] : pattern, this.Binding.StartType, unsolved, ref applied) ?? misfit;
        }

        // SPEC 14.9.2 step 3, 4.3.1 Places, 10.5.1, 10.2.1 (the owner, 2026-10-26; O-341 (a), O-408 (a)): the parts of one place have one
        // Type, and those that give it (ownTypeParts, which its formation gathers) take their own Types, each in its row: a literal the
        // default that the place takes, which it must fit (its own record otherwise), a waiting nested call its own Type (OwnType). They
        // bind the slots at the place, step 2 meeting them (PlaceType, InferParts), and every other part is checked at what they bound. No
        // part gives beside a typed one. Where the places of its aggregate parts give, they go one by one and first, since the place may
        // have its Type then; where it has none and no part of its own gives one, each waiting call takes its own in the last row, its own
        // check (SPEC 23.1.2). A mixed range's literal-only boundaries take theirs at any place.
        private readonly Koto? DefaultParts(int start, BoundType pattern, SlotSet unsolved, OwnTypeRow row, ref bool applied)
        {
            var binding = this.Binding;
            Koto? misfit = null;
            for (var i = start; row.Kind == PartKind.Literal && i < binding.positionParts.Count; i++)
            {
                misfit = binding.MixedRangeOf(i) is { } range ? this.DefaultRange(range, pattern, unsolved, ref applied) ?? misfit : misfit;
            }

            var own = binding.ownTypeParts.Count;
            var typed = binding.FormAlone(start, this.Scope, this.Call) is not null;
            var below = binding.ownTypeParts.Count == own ? !typed : binding.ownTypeParts[own].Place != start;
            if (below && binding.PartsShape(start, binding.positionParts.Count) is not null)
            {
                misfit = this.DefaultChildren(start, binding.positionParts.Count, pattern, unsolved, row, ref applied) ?? misfit;
                if (!typed)
                {
                    binding.CloseOwnTypes(own);
                    typed = binding.FormAlone(start, this.Scope, this.Call) is not null;
                }
            }

            var given = typed;
            for (var i = own; i < binding.ownTypeParts.Count; i++)
            {
                var (part, type, place) = binding.ownTypeParts[i];
                given |= place == start;
                if (place == start && binding.TakesOwnType(part, row))
                {
                    misfit = this.Default(part, row.Kind == PartKind.Literal ? type : binding.OwnType(part, this.Scope), ref applied) ?? misfit;
                }
            }

            for (var i = start; !given && row is { Kind: PartKind.Call, Defaults: false } && i < binding.positionParts.Count; i++)
            {
                if (binding.TakesOwnType(binding.positionParts[i].Node!, row))
                {
                    misfit = this.Default(binding.positionParts[i].Node!, binding.OwnType(binding.positionParts[i].Node!, this.Scope), ref applied) ?? misfit;
                }
            }

            binding.CloseOwnTypes(own);
            return misfit;
        }

        private readonly Koto? DefaultChildren(int start, int end, BoundType pattern, SlotSet unsolved, OwnTypeRow row, ref bool applied)
        {
            var binding = this.Binding;
            Koto? misfit = null;
            for (var i = 0; i < binding.EvidencePlaces(start, end); i++)
            {
                var child = binding.positionParts.Count;
                misfit = (binding.AddEvidencePlace(start, end, i, pattern) is { } element
                    ? this.DefaultPosition(child, element, unsolved, row, ref applied)
                    : this.DefaultPlace(child, pattern, unsolved, row, ref applied)) ?? misfit; // Within the slot's whole.
                binding.ClosePosition(child);
            }

            return misfit;
        }

        // SPEC 4.6.2: a literal-only boundary still unbound takes the other boundary's integer Type, else i32 (rules 2 and 3).
        private readonly Koto? DefaultBoundary(Koto? boundary, Koto? other, BoundType pattern, BoundType omitted, SlotSet unsolved, ref bool applied)
        {
            if (boundary is null || !IsLiteralOnlyPosition(boundary) || HirTables.TypeOf(boundary) is not null || !this.Binding.MentionsSlots(pattern, this.SlotOwner, unsolved))
            {
                return null;
            }

            var binding = this.Binding;
            return this.Default(boundary, binding.OtherBoundaryType(boundary, binding.IndependentRangeBoundary(other, omitted)), ref applied);
        }

        // SPEC 10.2.1 (O-341 (a)): records the own Type a part takes after selection (OwnType) in its Default column, keeping its kind (a
        // Literal does not await its call: RecordPart's row). Each literal its default does not fit, of a control-flow Literal its literal
        // and not the flow (AddLiterals), is bound at it for its own record, on which the call rests (one of them is returned); a nested
        // call is already resolved. A part without an own Type takes none: one whose own binding failed
        // (a failed resolution, a failed name beside a waiting part) keeps its own record and is no misfit, the slots at its position
        // resting on it (SPEC 23.1.2; FailUnboundSlots, RestSlots).
        private readonly Koto? Default(Koto part, BoundType? type, ref bool applied)
        {
            var binding = this.Binding;
            if (type is null)
            {
                return null;
            }

            var kind = binding.KindOf(part) == PartKind.Literal ? PartKind.Literal : PartKind.Call;
            ref var record = ref binding.RecordPart(part, kind);
            record = record with { Default = type };
            applied = true;
            if (kind == PartKind.Call)
            {
                return null;
            }

            Koto? misfit = null;
            var start = binding.AddLiterals(part);
            for (var i = start; i < binding.positionParts.Count; i++)
            {
                if (binding.positionParts[i].Node! is var literal && !binding.FitsInputLiteral(literal, type, this.Scope))
                {
                    binding.RequireType(literal, this.Scope, type);
                    misfit = literal;
                }
            }

            binding.ClosePosition(start);
            return misfit;
        }
    }

    // SPEC 7.7.4, 10.5: a Function Item or a concrete Closure meets a common Function Type pattern through its call signature as its
    // value reads it (ClosureSignature, DECISIONS R4-M159: the definition's names regions of its maker's body), as
    // evidence; the conversion itself is judged by applicability (ErasureSignatureFits) and once the call is selected
    // (ErasesToFunction). Any other Type, or any Type at another pattern, as it is.
    private BoundType SignatureAtFunction(BoundType pattern, BoundType actual)
        => pattern.Kind != BoundTypeKind.Function ? actual : this.ClosureSignature(actual) ?? this.FunctionItemSignature(actual) ?? actual;

    // What an adapted Type's evidence reads of the part it comes from (SlotSolution.InferFrom): the node whose known call signature binds
    // a Function pattern (none for a position of several parts) and whether it only supplies relations (a nested call checked against
    // the candidate, WasDeferred).
    private readonly record struct PartEvidence(ArgumentPart? Part, bool Relations);
}
