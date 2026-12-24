// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Closure literals (SPEC 7.7, 10.5, 10.8, 15.3.4): an anonymous function bound as a Closure value.
// - Responsibility: the literal's header against a fixed expected signature, the erasure's and an expected Type's header fit, also
//   at a candidate's open Function Type, where it holds only at an atom (ClosureExpectation restates it over the literal's binder;
//   ClosureSignatureFits, its structural part only, FailClosureHeader; a written result rebound per fixed context,
//   ClosureResultType, and formed once per binding, at its commitment or its failed fit, as every nested signature's is,
//   FormNestedResult), each binding of the written header in the scope Binding.Captures' ClosureHeaderScope gives (R7-O2 O2-H); its
//   capture entries, body and result, and the published Signature and EnvironmentType
//   (BindConcreteClosure, by FormClosure's BindClosureHeader and FormEnvironment, BindClosureBody, ClassifyReceiver and
//   PublishClosure); a waiting Closure argument at F bound under a consultation, under its written header with no header fit
//   (BindClosureArgument); the body of a literal whose call ends with
//   no selection, checked unpublished and undecided (CheckUnselectedClosure, PLAN R1e); for TryCandidate, the one Closure
//   argument whose receiver a candidate's Callable Constraint does not permit (ClosureReceiverMismatch, permitClosureReceivers,
//   PermittedClosureReceiver).
// - Inputs: the literal, its scope, an expected Type and its open parts (OpenParts), the capture sources it looks up; capture
//   formation (Binding.Captures.cs), the receiver classification (Binding.ClosureReceivers.cs) and the call-local result test
//   (Binding.ClosureResults.cs).
// - Outputs: the literal's Type (its EnvironmentType) or its failure; BoundClosure's Signature, EnvironmentType and InfersResult (its
//   Storage and Carried are Binding.Captures'; the symbol's DeclaringBody the index walk's); the Environment query (FormEnvironment);
//   a ClosureReceiverRefutation; the located InternalInvariant_Kd of each use no consumer takes.
// - Invariants: BindClosure clears the published Signature, Published, Classified and the result context (DECISIONS BU-275) before a
//   binding of an unbound body (BodyBound); the environment (Storage, Carried) is formed once in the pass (FormEnvironment, from the index
//   walk's reset, BoundClosure.ResetPass) and kept by every later binding, and is not ready before the literal's header binds an
//   omitted parameter Type or an entry's source binds (abandoned, no record); FormClosure resets the receiver facts (Shared, no
//   exclusive cause), which ClassifyReceiver classifies right after the body is bound (a relation naming a pending atom is a row, DECISIONS
//   R7-M66); PublishClosure publishes the definition on both paths, with no Signature where a parameter's or the
//   result's slot failed (BoundClosure's Access paragraph), and, in a Property header's frame, for a literal its header types before
//   any body (TypedByHeader), whose body the Property's variable binding binds with its parts (BindLeftBodies), as it binds a named
//   function there (BindNamedFunction): the two say all that such a header leaves; a header probe binds no
//   parameter, visits no body and restores the enclosing probe on exit (its header scope records the literal's written entries'
//   regions, as the binding's does, and forms no capture). A literal's body binds once per pass: a literal whose body the pass bound
//   is never bound again (BodyBound), and a later binding reads that binding's Type, or none.
// - Prohibitions: no receiver classification, capture formation or capture record here (Binding.ClosureReceivers.cs,
//   Binding.Captures.cs, Binding.CaptureDiagnostics.cs).

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

#pragma warning disable SA1402, CS1591 // Retained closure conversion and capture vocabulary.

public sealed partial class Binding
{
    // Header probes supply omitted inputs without committing parameter bindings or visiting the body. A written
    // result's elision depends on those inputs, so it is rebound for each fixed context and at commitment.
    private FunctionKoto? closureHeader;
    private BoundType? closureHeaderInputs;

    // SPEC 7.7.1: whether a parameter Type the literal omits, its expected Function Type's input, is unbound in the pass; the literal's
    // binding binds its header first (BindClosureHeader), so never there.
    private static bool AwaitsExpectedInput(FunctionKoto literal)
    {
        for (var i = 0; i < literal.Parameters.Count; i++)
        {
            if (literal.Parameters[i].Type is SyntaxFormKoto { Akind: KotoKind.InferredType } inferred && HirTables.State(inferred) == BindingState.Unvisited)
            {
                return true;
            }
        }

        return false;
    }

    // SPEC 10.5.4, 7.7.1, 14.9.2: whether the function's body was bound in this pass. A body is never retried: its transfers added their
    // result sources to that binding's result context only, and a later walk of its bound nodes adds none.
    private static bool BodyBound(FunctionKoto function)
        => (function.Body ?? function.ExpressionBody) is { } body && HirTables.State(body) != BindingState.Unvisited;

    private BoundType? ClosureResultType(FunctionKoto function, BoundType inputs, BindingScope scope)
    {
        var previous = this.closureHeader;
        var previousInputs = this.closureHeaderInputs;
        this.closureHeader = function;
        this.closureHeaderInputs = inputs;
        try
        {
            return function.ReturnType is { } result ? this.BindType(result, scope) : null;
        }
        finally
        {
            this.closureHeader = previous;
            this.closureHeaderInputs = previousInputs;
        }
    }

    // Set only while TryCandidate asks whether a rejected candidate applies once its closure argument's minimum receiver is permitted.
    private bool permitClosureReceivers;

    // SPEC 7.7.3, 8.10: a refuted candidate's closure argument whose minimum call receiver its Callable Constraint does not permit is the
    // candidate's failure only when the candidate applies once that receiver is permitted (TryCandidate); a rejected candidate then names
    // both receivers (NoApplicableOverload_Kd).
    private ClosureReceiverRefutation? PermittedClosureReceiver(in SlotSolution solution, bool waitingCallables)
    {
        if (this.ClosureReceiverMismatch(solution.Call, solution.Function, solution.Mapping) is not { } mismatch)
        {
            return null;
        }

        this.permitClosureReceivers = true;
        try
        {
            var permitted = solution.Prove(solution.Types[..CallOwnSlots(solution.Function).Count], waitingCallables);
            return permitted == ConstraintProof.Proven ? mismatch : null;
        }
        finally
        {
            this.permitClosureReceivers = false;
        }
    }

    // SPEC 7.7.3, 8.10: the one closure argument whose minimum call receiver the Callable Constraint of its parameter does not permit;
    // none when no argument or several do. A common Function parameter has no Callable Constraint and is never named here.
    private ClosureReceiverRefutation? ClosureReceiverMismatch(InvocationKoto call, FunctionKoto function, ReadOnlySpan<int> mapping)
    {
        ClosureReceiverRefutation? found = null;
        for (var i = 0; i < PartCount(call); i++)
        {
            var actual = BoundTypeOf(PartAt(call, i));
            var owner = actual is { Kind: BoundTypeKind.Semantics, Components.Count: 1 } ? actual.Components[0] : actual;
            var pattern = HirTables.TypeOf(function.Parameters[mapping[i]].Type);
            if (BoundClosure.Of(owner) is not { Receiver: not SemanticsKind.Ref } closure ||
                (pattern is { Kind: BoundTypeKind.Semantics, Components.Count: 1 } ? pattern.Components[0] : pattern)?.Kind != BoundTypeKind.Parameter ||
                !this.TryCallable(pattern!, this.ConstraintScope(function), out _, out var required) || CallableReceiverFits(closure.Receiver, CallableReceiverMask(required)))
            {
                continue;
            }

            if (found is not null)
            {
                return null;
            }

            found = new(mapping[i], closure.Receiver, required);
        }

        return found;
    }

    // SPEC 10.5.4, 10.8: a selected candidate's waiting anonymous function (CompleteWaitingPart; FailUnboundSlots where a slot stays
    // unbound) bound under a consultation with the fixed expected call signature S (`signature`) as its body context, not an erasure
    // target: F keeps the concrete Closure under its written header, whose fit the candidate's trial judged (InferClosureHeader at F; the
    // erasure's fit, ClosureSignatureFits, at a common Function Type) and the Callable Constraint proves after selection, so no header fit
    // runs here. A header arity other than S's is a broken contract: the trial refuses it (InferClosureHeader's count), and
    // FailUnboundSlots forms S at the candidate's own arity. With `open`, parts of S are open (OpenParts): only its other parts guide the
    // header and the body.
    private BoundType? BindClosureArgument(Koto argument, FunctionKoto closure, BindingScope scope, BoundType? signature, OpenParts open = default)
    {
        var parent = this.BeginConsultation(closure);
        var body = this.NodeScope(closure, scope);
        if (this.BeginClosureBinding(closure, body, ref signature, ref open))
        {
            if (signature is { Kind: BoundTypeKind.Function } && signature.Components[0].Components.Count != closure.Parameters.Count)
            {
                throw new InvalidOperationException("A waiting anonymous function's header has its call signature's arity (InternalInvariant).");
            }

            this.BindConcreteClosure(closure, body, signature, open);
        }

        this.EndConsultation(closure, parent);
        return this.BindNode(argument, scope);
    }

    // SPEC 10.5, 15.6.4: a fixed expected signature names its fresh per-call inputs through its own Function Type's binder; an
    // anonymous function takes them as its own inputs, so the expectation is restated over the anonymous function's binder. Inputs
    // and results written over a fixed Origin of the enclosing body stay as written.
    private BoundType ClosureExpectation(FunctionKoto function, BoundType expected)
    {
        if (expected.Kind != BoundTypeKind.Function || !expected.CarriesAnyOrigin || expected.Binder is null || ReferenceEquals(expected.Binder, function))
        {
            return expected;
        }

        return this.RestatedSignature(expected, function, 0);
    }

    // The anonymous function's header as written, with omitted parts taken from the fixed signature, is the found Type of a structural
    // mismatch (ClosureSignatureFits); a different parameter count is stated by its count.
    private BoundType? FailClosureHeader(FunctionKoto function, BoundType expected)
    {
        if (expected.Kind != BoundTypeKind.Function)
        {
            // An expectation that is no Function Type, such as a Type parameter F under Callable (SPEC 7.2.3), names the
            // anonymous function as found.
            // Transitional, R7-E5 (D-924; B's E3a-2 ruling): the Closure recorded its own located limit at its header first (a
            // parameter past the subset), so a mismatch here is that header's second record; it keeps its first failure, as a Fail does,
            // until R7-E5's per-problem inputs (PropertyBindingTest's field-Closure rows; probe g4). An entry's failure, the
            // Environment query's Error that a demand from the body recorded first, is no input of this fit: the mismatch is its own
            // record beside the entry's (SPEC 23.1.2; F's G230H-12 C-b, thdr_inf).
            if (this.RecordedFailure(function) != BindingFailure.None &&
                !(this.symbols.GetValueOrDefault(function) is { } symbol && this.QueryRecord(symbol, DeclQueryKind.Environment) is not null))
            {
                return this.Fail(function, BindingFailure.TypeMismatch);
            }

            return this.FailMismatch(function, function, new(null, MismatchForm.AnonymousFunction), expected, ComparisonFailure.Shape);
        }

        var restated = this.ClosureExpectation(function, expected);
        var inputs = restated.Components[0];
        var count = ReferenceEquals(inputs, BoundType.Unit) ? 0 : inputs.Components.Count;
        if (function.Parameters.Count != count)
        {
            var found = new MismatchSide(null, MismatchForm.AnonymousFunction, function.Parameters.Count);
            return this.FailMismatch(function, function, found, expected, ComparisonFailure.Shape);
        }

        var scope = this.ClosureHeaderScope(function);
        var types = this.RentTypes(count);
        try
        {
            for (var i = 0; i < count; i++)
            {
                var parameter = function.Parameters[i].Type is SyntaxFormKoto { Akind: KotoKind.InferredType } ? inputs.Components[i] : this.BindType(function.Parameters[i].Type, scope);
                if (parameter is null)
                {
                    return this.Fail(function, BindingFailure.TypeMismatch);
                }

                types[i] = parameter;
            }

            // The written result is formed although the fit failed: its formation reads only it and the inputs (SPEC 23.1.2).
            var result = function.ReturnType is not null ? this.FormNestedResult(this.ClosureResultType(function, inputs, scope), function.ReturnType) : restated.Components[1];
            if (result is null)
            {
                return this.Fail(function, BindingFailure.TypeMismatch);
            }

            return this.FailMismatch(function, function, this.HeaderSignature(types.AsSpan(0, count), result), expected, ComparisonFailure.Shape);
        }
        finally
        {
            this.typeScratch.Return(types, clearArray: true);
        }
    }

    // A header's Function Type: its parameter Types (none: Unit) and its result.
    private BoundType HeaderSignature(ReadOnlySpan<BoundType> parameters, BoundType result)
        => this.types.Intern(BoundTypeKind.Function, null, SemanticsKind.Owner, [parameters.IsEmpty ? BoundType.Unit : this.types.Tuple(parameters), result]);

    // SPEC 10.5.4, 15.6.1 (design-r2 Amendment 3): the written header against a fixed signature, by its structural part only (Origins
    // treated as equal): a Function Type of its arity whose written parameter and result Types agree in structure. Their Origins are the
    // conversion's, judged once by erasure (SPEC 7.7.4, ErasesToFunction) after the closure binds under its written header, and never
    // select a candidate. SPEC 10.8 (Binding.OpenSlots' rule): at a candidate's open Type it holds only at an atom: a written part whose
    // expected part holds one is compared by the relation walk's structural fit (FitsStructuralPart, whose atom arm holds against any part
    // while every other sub-part is compared; 10.7's `Pi <: Ai` and `R <: Q`), any other by storage.
    private bool ClosureSignatureFits(FunctionKoto function, BoundType expected, OpenParts open = default)
    {
        if (expected.Kind != BoundTypeKind.Function)
        {
            return false;
        }

        expected = this.ClosureExpectation(function, expected);

        var inputs = expected.Components[0];
        var count = ReferenceEquals(inputs, BoundType.Unit) ? 0 : inputs.Components.Count;
        if (function.Parameters.Count != count)
        {
            return false;
        }

        var scope = this.ClosureHeaderScope(function);
        for (var i = 0; i < count; i++)
        {
            if (function.Parameters[i].Type is SyntaxFormKoto { Akind: KotoKind.InferredType } || open.Input(i))
            {
                continue; // SPEC 10.5: an omitted parameter Type takes the fixed expected input; an open one was judged case by case.
            }

            var type = this.BindType(function.Parameters[i].Type, scope);
            if (!(inputs.Components[i].ContainsOpenSlot ? type is not null && this.FitsStructuralPart(inputs.Components[i], type) : TyCtxt.StorageMatches(inputs.Components[i], type)))
            {
                return false;
            }
        }

        if (open.Result || function.ReturnType is null)
        {
            return true;
        }

        var result = this.ClosureResultType(function, inputs, scope);
        return expected.Components[1].ContainsOpenSlot ? result is not null && this.FitsStructuralPart(result, expected.Components[1]) : TyCtxt.StorageMatches(expected.Components[1], result);
    }

    private BoundType? BindClosure(FunctionKoto function, BindingScope scope, BoundType? expected, OpenParts open = default)
    {
        if (!this.BeginClosureBinding(function, scope, ref expected, ref open))
        {
            return HirTables.TypeOf(function); // SPEC 10.5.4, 23.1.2: bound once per pass; a later binding reads that binding's outcome.
        }

        if (expected is not null && !this.ClosureSignatureFits(function, expected, open))
        {
            // SPEC 10.5, 23.1.2: the written header disagrees with the fixed signature; the omitted parameter Types that
            // signature would have supplied rest on this failure.
            for (var i = 0; i < function.Parameters.Count; i++)
            {
                if (function.Parameters[i].Type is SyntaxFormKoto { Akind: KotoKind.InferredType } inferred)
                {
                    this.CompleteDependent(inferred, function);
                }
            }

            return this.FailClosureHeader(function, expected);
        }

        // A fixed signature supplies header inference, never a different capture or ownership model. The ordinary
        // expected-Type adaptation erases the resulting concrete value only after its body and receiver are known.
        return this.BindConcreteClosure(function, scope, expected, open);
    }

    // The start of a literal's binding at `expected` (SPEC 10.5.4, 8.11.1; DECISIONS BU-240, BU-275): false where the pass bound its body
    // (BodyBound), whose binding a later one reads; else the expected signature's open parts read from its marks, its effect items judged
    // and a previous binding's published facts cleared.
    private bool BeginClosureBinding(FunctionKoto function, BindingScope scope, ref BoundType? expected, ref OpenParts open)
    {
        if (BodyBound(function))
        {
            return false;
        }

        if (expected is { ContainsOpen: true })
        {
            // DECISIONS BU-240 (temporary with BoundTypeKind.Open): the expected signature's parts a split binding decides are open, read
            // once from its marks (OpenParts.Of) and then removed.
            open = OpenParts.Of(expected, open);
            expected = this.Unmarked(expected);
        }

        // SPEC 8.11.1: a literal's effect items are judged as every function's are (BindEffectBound), on every path; a literal
        // declares no bound.
        for (var i = 0; i < function.EffectBounds.Count; i++)
        {
            this.BindNode(function.EffectBounds[i], scope);
        }

        if (HirTables.ClosureStorage(function) is { } previous)
        {
            previous.Signature = null;
            previous.Published = false; // BoundClosure.Of is this binding's definition, set once it is published.
            previous.Classified = false; // And its receiver facts this binding's, once it has classified them.
            this.resultContexts.Remove(function); // And its result context this binding's: one its body opens, or none (InfersUnit).
        }

        return true;
    }

    private BoundType? BindConcreteClosure(FunctionKoto function, BindingScope scope, BoundType? expected, OpenParts open)
    {
        expected = expected is null ? null : this.ClosureExpectation(function, expected);
        if (this.FormClosure(function, expected, open) == DeclState.NotStarted)
        {
            return null; // A pending entry source it rests on (SPEC 23.1.2).
        }

        var plan = HirTables.ClosureStorage(function)!;
        if (this.TypedByHeader(function, scope, plan, open) is { } property)
        {
            // Typing the Property needs this Type, not the body, which its variable binding binds with its parts (BindLeftBodies).
            (property.LeftBodies ??= []).Add((function, expected));
            return this.PublishClosure(function, plan, expected, open);
        }

        return this.BindClosureChecks(function, scope, plan, expected, open);
    }

    // The literal before its body: its reset receiver facts, its header against `expected` (restated over its binder, or null) and its
    // environment; the Environment query's state.
    private DeclState FormClosure(FunctionKoto function, BoundType? expected, OpenParts open)
    {
        var plan = HirTables.ClosureStorage(function);
        if (plan is null)
        {
            HirTables.WriteClosureStorage(function, plan = new());
        }

        plan.Walk.Clear();
        plan.WalkVersion = -1;
        plan.Receiver = plan.CaseFreeReceiver = SemanticsKind.Ref;
        plan.ExclusiveUse = null;
        plan.ExclusiveReborrow = false;
        var symbol = this.symbols[function];
        // The declaration identity distinguishes environments with identical storage.
        plan.EnvironmentType = this.types.Intern(BoundTypeKind.Closure, symbol, SemanticsKind.Owner, []);
        this.BindClosureHeader(function, expected, open, plan);
        return this.FormEnvironment(function);
    }

    // The body and what reads it: the receiver's classification, the result's sources and the omitted captures (SPEC 7.7.3, 15.8.2).
    private BoundType? BindClosureChecks(FunctionKoto function, BindingScope scope, BoundClosure plan, BoundType? expected, OpenParts open)
    {
        this.BindClosureBody(function, scope);
        this.ClassifyReceiver(function, plan);
        return this.PublishClosure(function, plan, expected, open);
    }

    // SPEC 7.7.3: the receiver is classified from the bound body on every path that bound it, a failed result or parameter included;
    // classification reads neither the signature nor the environment Type. A use of a pair-layer capture that no consumer takes is a
    // broken contract, a located InternalInvariant_Kd (DECISIONS R7-M53; it was R4-M145's net). No relation waits for the classification:
    // one naming a pending atom is a row, which A5 judges (SPEC 15.8.2; DECISIONS R7-M66).
    private void ClassifyReceiver(FunctionKoto function, BoundClosure plan)
    {
        var effects = this.closureEffects ??= new(this);
        effects.Classify(function, plan);

        // The Closure's receiver atoms now read by its receiver (the receiver resolution's Closure row, ResolveReceiver), so a reading
        // cached from them before is stale: the one invalidation point of the region graph's sources, solutions, carried walks and
        // ValueIn's memo (PLAN G922 envr R1.2).
        this.regionVersion++;
        this.OriginProofMetrics?.ClassifyMove();
        foreach (var use in effects.Unlisted)
        {
            this.Fail(use, BindingFailure.Internal);
        }
    }

    // The header (SPEC 10.5): each parameter, the result a written annotation or the expectation fixes, the Origin declaration over them,
    // in the literal's header scope (ClosureHeaderScope, which also states its evaluating body). An omitted parameter Type at an open
    // input takes the expected input in the header, and the body reads it as resting (OpenParts).
    private void BindClosureHeader(FunctionKoto function, BoundType? expected, OpenParts open, BoundClosure plan)
    {
        var scope = this.ClosureHeaderScope(function);
        var symbol = this.symbols[function];
        var originDeclaration = this.BeginOriginDeclaration(function, scope);
        for (var i = 0; i < function.Parameters.Count; i++)
        {
            this.ParameterSymbol(function, i).Type = expected is not null && function.Parameters[i].Type is SyntaxFormKoto { Akind: KotoKind.InferredType } inferred
                ? Complete(inferred, expected.Components[0].Components[i]) : this.BindType(function.Parameters[i].Type, scope);
        }

        symbol.Type = function.ReturnType is { } annotation
            ? expected is null ? this.BindType(annotation, scope) : this.ClosureResultType(function, expected.Components[0], scope)
            : open.Result ? null : expected?.Components[1];
        plan.InfersResult = symbol.Type is null; // SPEC 10.5.4: the body's context is the one this fixes, never its inferred result.
        this.CompleteOriginDeclaration(originDeclaration);
        for (var i = 0; i < function.Parameters.Count; i++)
        {
            this.ParameterSymbol(function, i).Type = open.Input(i) && function.Parameters[i].Type is SyntaxFormKoto { Akind: KotoKind.InferredType }
                ? null : HirTables.TypeOf(function.Parameters[i].Type);
            if (this.ParameterSymbol(function, i).Type is { } input)
            {
                this.AddTypeClauseObligations(input, function, NestedInput); // SPEC 15.6.1: what its applied associated Types need counts as outside the literal.
            }
        }

        // Formed once the header's inputs and Origin declaration are complete: its proof reads the signature's own inputs.
        symbol.Type = this.FormNestedResult(symbol.Type, function.ReturnType);
        this.StateEvidence(function);
    }

    // DeclQueryKind.Environment (SPEC 7.7.1, 7.7.2, 15.3.4; PLAN G230-H (i), F's G230H-6): what a literal's body reads of its literal,
    // formed once in the pass by its binding (after its header) or by a demand from its body that comes first (a local of the body bound
    // before the literal, BindVariable through BodyEnvironment): its evaluating body's own environment where that body is a Closure's,
    // its written parameter Types as its header binds them (a probe may have bound one already), and its written entries
    // (CaptureEntries, the plan created at the header scope), formed before the expected input is read, as each entry's Type needs
    // only its own source (F's G230H-11 C-1), so a header in the body names an entry's environment binding on every program. Not ready
    // (abandoned: nothing recorded, asked again later), one criterion (F's G230H-6, G230H-10 C1): the environment cannot form before
    // what it reads binds. An omitted parameter Type, which only the literal's expected Function Type gives (SPEC 7.7.1), is unbound
    // until the literal's binding binds its header; an evaluating body's environment that is not ready waits the same way; and an
    // entry's source that is pending (unbound in the pass, a retry with no recorded failure, or one resting on another's reported
    // record, whose record the literal's then derives: rule W) leaves the literal resting on it, the formed entries kept; pending decides
    // only where no entry failed, no name repeats and the enclosing literal's environment did not fail. Error: the literal rests on its
    // first failed entry, else on its failed enclosing literal, and its binding binds the body (R7-M150). Every later reader reads the
    // formed entries, so none is formed or recorded twice; a re-entry (Running) reads the entries formed so far.
    private DeclState FormEnvironment(FunctionKoto literal)
    {
        var symbol = this.symbols[literal];
        var state = this.BeginQuery(symbol, DeclQueryKind.Environment);
        if (state != DeclState.NotStarted)
        {
            return state;
        }

        var saved = this.EnterBody(symbol.DeclaringBody); // The header and captures are the evaluating body's (R4-M101 E1).
        try
        {
            // Only a not-ready enclosing environment returns first; an Error one is the entries' other cause (CaptureEntries).
            var outer = this.BodyEnvironment(symbol.DeclaringBody, out var enclosing);
            if (outer == DeclState.NotStarted)
            {
                this.AbandonQuery(symbol, DeclQueryKind.Environment);
                return DeclState.NotStarted;
            }

            var scope = this.ClosureHeaderScope(literal);
            for (var i = 0; i < literal.Parameters.Count; i++)
            {
                var written = literal.Parameters[i].Type;
                if (written is SyntaxFormKoto { Akind: KotoKind.InferredType })
                {
                    continue; // Bound by the literal's header (AwaitsExpectedInput).
                }

                var parameter = this.ParameterSymbol(literal, i);
                parameter.Type = HirTables.State(written) == BindingState.Unvisited ? this.BindType(written, scope) : HirTables.TypeOf(written);
                if (parameter.Type is { } type)
                {
                    this.LocalInputRows(type, literal); // SPEC 15.3.4, 15.3.5: the evaluating body's, every pass.
                }
            }

            // The entries before the expected input (F's G230H-11 C-1): each entry's Type reads only its own source, never a parameter.
            var entries = this.CaptureEntries(literal, scope, outer == DeclState.Error ? enclosing : null);
            entries = entries == DeclState.Done && AwaitsExpectedInput(literal) ? DeclState.NotStarted : entries;
            if (entries == DeclState.NotStarted)
            {
                this.AbandonQuery(symbol, DeclQueryKind.Environment);
            }
            else if (entries == DeclState.Error)
            {
                this.FailQuery(symbol, DeclQueryKind.Environment);
            }
            else
            {
                this.CompleteQuery(symbol, DeclQueryKind.Environment);
            }

            return entries;
        }
        finally
        {
            this.formingBody = saved;
        }
    }

    // The Environment query's answer for the literal whose body `body` is, and that literal (FormEnvironment, demanded here); Done, with
    // no literal, for any other body.
    private DeclState BodyEnvironment(ExecutableBody body, out FunctionKoto? literal)
    {
        literal = body.Definition?.Declaration is FunctionKoto { IsAnonymous: true } function ? function : null;
        return literal is null ? DeclState.Done : this.FormEnvironment(literal);
    }

    // SPEC 7.7.1, F's G230H-6, G230H-8 (1) and G230H-11 C-2: whether a function's header (`owner`) may be bound ahead of the environment
    // of the literal one of whose own scopes `scope` is (its header scope or a body scope, the published scope Function), an environment
    // the demand cannot form before its evaluating construct binds: that literal, another than the owner, whose Environment query has not
    // started. FindOriginCandidate demands it (FormEnvironment), and the header is ahead where it stays not ready; this read demands
    // nothing (OriginTargetOf's). A named function's scope, a ready literal's and the owner's own are never ahead (SPEC 9.3, 15.3.4).
    private bool EnvironmentPending(Koto? owner, BindingScope scope)
        => owner is FunctionKoto && scope.Function is { IsAnonymous: true } literal && !ReferenceEquals(literal, owner) &&
            this.QueryNotStarted(this.symbols[literal], DeclQueryKind.Environment);

    // SPEC 7.7.2, 23.1.2 (R7-M150; BU-265): the written list's entries, each judged once at its node: its own record there; a rest on
    // its source where that source's TypeSource is Invalid; no judgment where the source is pending (no Type, not Invalid). Error where
    // the list repeats a name (its records at the literal), an entry failed, or `enclosing` (the enclosing literal, through whose
    // environment an inner entry acquires, SPEC 7.7.2) failed its Environment query: the literal rests on the first failed entry, else
    // on `enclosing`, and each entry not formed declares its binding without a Type, on which a value use of its name rests, a pending
    // one resting on the literal's cause. Else NotStarted, nothing recorded, the literal resting on the first pending source; else Done.
    // Each entry's source is demanded first (QueryValueType), so the entry is judged on its source's declared Type.
    private DeclState CaptureEntries(FunctionKoto function, BindingScope scope, FunctionKoto? enclosing)
    {
        var captures = function.Captures ?? []; // An omitted list has no entry; under a failed enclosing literal it rests on it.

        // SPEC 7.7.2, 23.1.2: a repeated capture name and a collision with a parameter are recorded from the written list, beside the
        // other entries' records.
        var repeats = this.RecordRepeatedCaptures(function, captures);
        Koto? failed = null;
        Koto? pending = null;
        for (var i = 0; i < captures.Length; i++)
        {
            var capture = captures[i];
            if (repeats && RepeatedEntry(captures, i) >= 0)
            {
                continue; // The later entry of a repeated name declares nothing, so the list binds only the entry it repeats.
            }

            if (this.Lookup(capture.Name, scope.Parent!, function).Symbol is not { } source)
            {
                this.Record(capture, BindingFailure.Capture, []); // An unresolved name, without facts.
                failed ??= capture;
                continue;
            }

            this.QueryValueType(source);
            if (Receiver(source) is not null)
            {
                // SPEC 7.7.2, 6.3, 16.3: an explicit capture obeys the construction and destruction restrictions, under
                // which self is reached only through its Fields (Receiver).
                this.CaptureFacts(capture, CaptureProblem.Receiver, capture.Span, i, source);
                this.RecordCapture(capture, BindingFailure.Capture);
                failed ??= capture;
                continue;
            }

            if (this.HelperCarrier(function, source) is { } helper)
            {
                this.RecordHelperCapture(capture, capture.Span, i, source, helper); // SPEC 16.3.1: nor its helper borrow.
                failed ??= capture;
                continue;
            }

            if (this.Capture(function, source, scope, capture) is not { } environment)
            {
                failed ??= capture; // Capture recorded its refusal at the entry.
                continue;
            }

            // SPEC 23.1.2: no environment holds a source whose Type failed (QueryValueType demanded it above), so Capture returned the
            // source itself. The entry rests on the source's TypeSource (never null for what Capture returns: a Local or a Parameter)
            // where that recorded a failure; a pending source is not judged (F's G230H-10 C1).
            if (source.Type is null)
            {
                var cause = TypeSource(source)!;
                if (this.RecordedState(cause) == BindingState.Invalid)
                {
                    this.CompleteDependent(capture, cause);
                    failed ??= capture;
                }
                else
                {
                    pending ??= cause;
                }

                continue;
            }

            // SPEC 7.7.2 (Nested Closures): the entry acquires the binding its environment holds, Capture's Storage row: its source,
            // or the environment binding of an enclosing omitted list that forwards it, whatever the lookup found first. The row is
            // `Storage[environment.Slot]` only because Capture returned a row's Environment: it returns the held binding itself only
            // where its Type failed, and that Type is the lookup's (an enclosing omitted list declares its environment binding with
            // its source's Type, Capture's `source.Type is { } type`), so the test above has left that case and `held.Type` is set.
            var held = HirTables.ClosureStorage(function)!.Storage[environment.Slot].Source;
            environment.MutableCapture = capture.IsMutable;
            if (!this.JudgeEntry(function, i, held, environment))
            {
                failed ??= capture;
                continue;
            }

            Complete(capture, BoundType.Unit); // A formed entry completes as syntax (Check's listing).
        }

        // An Error enclosing literal fails a list no entry failed, before a pending source can leave it resting.
        var rest = failed ?? enclosing;
        if (!repeats && rest is null)
        {
            if (pending is null)
            {
                return DeclState.Done;
            }

            this.CompleteDependent(function, pending);
            return DeclState.NotStarted;
        }

        // Each entry whose name `scope` does not bind (failed or pending; a later repeat declares nothing) declares its binding without a
        // Type, on which a value use of its name rests (TypeSource); a pending one rests on `rest`, else on the literal's own records.
        for (var i = 0; i < captures.Length; i++)
        {
            var capture = captures[i];
            if ((repeats && RepeatedEntry(captures, i) >= 0) || scope.Values.ContainsKey(capture.Name))
            {
                continue;
            }

            scope.Values[capture.Name] = new(capture.Name, BindingSymbolKind.Capture, function, scope);
            if (this.RecordedState(capture) == BindingState.Unvisited)
            {
                this.CompleteDependent(capture, rest ?? function);
            }
        }

        if (rest is not null)
        {
            this.CompleteDependent(function, rest);
        }

        return DeclState.Error;
    }

    // SPEC 11.6, 3.2.1, 7.7.1, 7.7.2, 10.5.4 (G812 rulings 174, 176): typing a Property's initializer needs a literal's Type, not its body,
    // where the header fixes that Type and the call receiver checks in the header read without the body: its signature (a written or
    // expected result, no input a split leaves open) and an empty environment (a written empty list, or no runtime binding visible at it
    // between it and the Property, CanCapture), whose receiver is Shared whatever the body does (SPEC 7.7.3). A capturing literal keeps its body
    // in the frame: its receiver comes from the body (G812 ruling 179). While that Property's header is computed or failed
    // (HeaderRunningOrFailed), such a literal of its initializer is published with its Type and no body (BoundProperty.LeftBodies): the
    // Property, or null.
    private BoundProperty? TypedByHeader(FunctionKoto function, BindingScope scope, BoundClosure plan, OpenParts open)
    {
        if (plan.InfersResult || open.Inputs != 0 || function.Captures is { Length: > 0 } || this.InitializerHeader(function) is not { } property)
        {
            return null;
        }

        var declaration = this.DeclarationScope(property);
        for (var enclosing = scope.Parent; function.Captures is null && !ReferenceEquals(enclosing, declaration); enclosing = enclosing.Parent)
        {
            if (enclosing is null || this.CanCapture(enclosing, function))
            {
                return null;
            }
        }

        return property.Property;
    }

    // SPEC 10.5, 11.6: a named function's result is written or Unit, so nothing but its header can type a Property, and a use demands that
    // header itself: in an initializer whose Property's header is computed or failed (InitializerHeader) the declaration is left whole
    // (BoundProperty.LeftBodies), its Constraints among it (they bind after the formations, DECISIONS R7-M432). It is Unit until then, so
    // that a second binding of the initializer does not meet it again.
    private BoundType? BindNamedFunction(FunctionKoto function, BindingScope scope)
    {
        if (this.InitializerHeader(function)?.Property is not { } property)
        {
            return this.BindFunction(function, scope);
        }

        (property.LeftBodies ??= []).Add((function, null));
        return Complete(function, BoundType.Unit);
    }

    // SPEC 11.6: the Property whose initializer holds the function, in no other named function's body, while that Property's header is
    // computed or failed (HeaderRunningOrFailed), else null.
    private BindingSymbol? InitializerHeader(FunctionKoto function)
        => Definition(function) is PropertyKoto { InitializerKoto: { } initializer } definition && IsWithin(function, initializer) &&
            this.symbols[definition] is { Property: not null } property && this.HeaderRunningOrFailed(property) ? property : null;

    // SPEC 10.5.4, 23.1.2 (G812 ruling 174): what a Property's header left (a literal's body, TypedByHeader; a named function,
    // BindNamedFunction), bound by its variable binding with its parts, outside its frame (DECISIONS G52-1): its header is complete, so
    // each body is checked against its written signature and reads formed headers; its records are its own, as when the header bound it.
    // A named function has its own node frame, as its dispatch gives it (BindNode).
    private void BindLeftBodies(BoundProperty property)
    {
        if (property.LeftBodies is not { Count: > 0 } left)
        {
            return;
        }

        for (var i = 0; i < left.Count; i++)
        {
            var (function, expected) = left[i];
            if (BodyBound(function))
            {
                continue; // Met again while unresolved or failed, and bound: a body binds once per pass.
            }

            if (function.IsAnonymous)
            {
                this.BindClosureChecks(function, this.scopes[function], HirTables.ClosureStorage(function)!, expected, default);
                continue;
            }

            var frame = this.BeginConsultation(function);
            this.BindFunction(function, this.scopes[function]);
            this.EndConsultation(function, frame);
        }

        left.Clear();
    }

    // SPEC 10.5.4, 23.1.2 (PLAN R1e; DECISIONS BU-224): the body of a literal whose call ends with no selection (CompleteUnselectedPart's
    // function leaf, `call` the innermost call whose argument it is) is checked once in the pass, so its own failures are reported beside
    // the call's record.
    // - Inputs: the literal, the call and the scope; the body's per-pass state (Unvisited: not yet checked in the pass).
    // - Outputs: the body's records; the literal's omitted parameter Types resting on `call` (MarkOmittedHeaders) on every exit.
    // - Invariants: nothing the call's next try reads is written at the literal (its Type, state, failure or prerequisite range, its
    //   part record): the check runs in a site frame at the literal, which keeps no reads (BeginSite), and a literal's FinishResult,
    //   which decides its result, is the selected binding's alone (BindClosureBody). It starts from the pass's reset (BoundClosure.ResetPass)
    //   and FormClosure's receiver reset; it leaves the literal Classified with an undecided result context, which no later binding in the
    //   pass replaces (BodyBound) and the next pass's reset clears (BoundClosure.ResetPass; the result contexts are per pass). A literal
    //   of a Property's initializer whose header is running or failed (InitializerHeader, TypedByHeader's Property condition) and a literal
    //   with written entries (they record at the literal) are skipped.
    // - Prohibitions: no expectation, result decision, Signature or publication (FinishResult, TypedByHeader, PublishClosure, Complete).
    //   The one exception: under an omitted list, a use whose capture Binding.Captures' interim rows refuse fails the literal (PLAN R1e (6)).
    private void CheckUnselectedClosure(FunctionKoto closure, InvocationKoto call, BindingScope scope)
    {
        var body = closure.Body ?? closure.ExpressionBody;
        if (BodyBound(closure))
        {
            return; // SPEC 10.5.4: a body is never retried; this pass checked it.
        }

        var parent = this.BeginSite(closure);
        try
        {
            if (body is null || this.InitializerHeader(closure) is not null || closure.Captures is { Length: > 0 } ||
                this.FormClosure(closure, null, default) is DeclState.Error or DeclState.NotStarted)
            {
                return;
            }

            var saved = this.EnterBody(new(this.symbols[closure]));
            try
            {
                _ = this.BindBodyIn(closure, body, this.NodeScope(closure, scope)); // Undecided: the selected check decides (BindClosureBody).
            }
            finally
            {
                this.LeaveBody(saved);
            }

            this.ClassifyReceiver(closure, HirTables.ClosureStorage(closure)!);
        }
        finally
        {
            this.ResumeConsultation(parent);
            this.MarkOmittedHeaders(closure, call);
        }
    }

    // The body and its result (SPEC 14.9, 15.3.4): the selected binding's check, the one that decides a literal's inferred result and
    // then checks the failure returns that waited for it (CheckFailureReturns).
    private void BindClosureBody(FunctionKoto function, BindingScope scope)
    {
        var symbol = this.symbols[function];
        if ((function.Body ?? function.ExpressionBody) is { } body)
        {
            var saved = this.EnterBody(new(symbol)); // The body and its result are the Closure's own.
            try
            {
                if (this.BindBodyIn(function, body, scope) is { } context)
                {
                    symbol.Type = this.FinishResult(function, context);
                    this.CheckFailureReturns(function, context);
                }
            }
            finally
            {
                this.LeaveBody(saved);
            }
        }
    }

    // The body, in the body's frame its caller opened: against the written result, or, for an inferred one, under the result context
    // it opens and returns undecided (its caller decides it, FinishResult); null for a written result.
    private ResultContext? BindBodyIn(FunctionKoto function, Koto body, BindingScope scope)
    {
        if (this.symbols[function].Type is { } result)
        {
            this.RequireType(body, scope, function.Body is null ? result : null); // A single-item body has the written result.
            return null;
        }

        // SPEC 14.9, 14.9.2: the function owns its result context; nested functions and defer bodies keep their own boundaries. It joins
        // the return operands with the single-item body's value, which waits for the join's Type as an if branch does, or with the
        // indented body's structural end Unit.
        var context = this.BeginResult(function, scope, null);
        this.BindNode(body, scope);
        return context;
    }

    // The result, the Signature and the EnvironmentType, once the receiver is classified, and what the published result's fit and the omitted
    // captures judge (SPEC 15.8.2, 7.7.2).
    private BoundType? PublishClosure(FunctionKoto function, BoundClosure plan, BoundType? expected, OpenParts open)
    {
        var symbol = this.symbols[function];

        // DECISIONS BU-240 (G812 rulings 134, 158, 172): the body read an open input's parameter as resting (BindClosureHeader); once it is
        // bound, the parameter's slot takes the header's Type, the canonical case's, as the split's completion gives a marked node its
        // Type with its state unchanged: its uses still rest, nothing is judged again, and the Signature below is formed from typed
        // slots (PLAN G1073, G1110).
        for (var i = 0; i < function.Parameters.Count; i++)
        {
            if (open.Input(i) && function.Parameters[i].Type is SyntaxFormKoto { Akind: KotoKind.InferredType } inferred)
            {
                this.ParameterSymbol(function, i).Type = HirTables.TypeOf(inferred);
                this.StateEvidence(function); // As its header states those of its other inputs.
            }
        }

        // SPEC 15.8.2 (DECISIONS R4-M126 P8, R4-M152): an inferred result is published once the receiver is classified.
        var publishes = symbol.Type is not null && function.ReturnType is null && (expected is null || open.Result);
        function.SetOrigins(null); // The literal writes none; PublishedResult states the one its result's calls solve.
        var closureBody = new ExecutableBody(symbol);
        var inferredResult = symbol.Type;
        if (publishes)
        {
            symbol.Type = this.PublishedResult(function, closureBody, this.ResolveLocalResultOrigins(inferredResult!, closureBody, inferredResult));
        }

        // SPEC 23.1.2 (PLAN G1110, DECISIONS R5-M63 (1) as amended): a parameter or result slot that failed (the failed-slot fact) leaves the
        // Signature null and the creation failed; the definition is still published (Published) with its final EnvironmentType, its
        // Origin arguments from the typed header parts only (a failed part names no atom).
        var failed = symbol.Type is null;
        Koto? slot = null;
        var buffer = this.typeScratch.Rent(Math.Max(function.Parameters.Count + 1, plan.Storage.Count));
        try
        {
            var typed = 0;
            for (var i = 0; i < function.Parameters.Count; i++)
            {
                if (new FnSig(function).Input(i) is { } input)
                {
                    buffer[typed++] = input;
                }
                else
                {
                    failed = true;
                    slot ??= function.Parameters[i].Type;
                }
            }

            BoundType header;
            if (!failed)
            {
                var inputs = function.Parameters.Count == 0 ? BoundType.Unit : this.types.Tuple(((BoundType[])(object)buffer).AsSpan(0, function.Parameters.Count));
                plan.Signature = this.types.Intern(BoundTypeKind.Function, null, SemanticsKind.Owner, [inputs, symbol.Type!]);
                header = plan.Signature;
            }
            else
            {
                if (symbol.Type is { } result)
                {
                    buffer[typed++] = result;
                }

                header = typed == 0 ? BoundType.Unit : this.types.Tuple(((BoundType[])(object)buffer).AsSpan(0, typed));
            }

            for (var i = 0; i < plan.Storage.Count; i++)
            {
                buffer[i] = plan.Storage[i].Environment.Type!;
            }

            plan.EnvironmentType = this.ClosureType(symbol, function, header, ((BoundType[])(object)buffer).AsSpan(0, plan.Storage.Count));
        }
        finally
        {
            this.typeScratch.Return(buffer, clearArray: true);
        }

        plan.Published = true;
        // SPEC 23.1.2 (rule W): the result's sources and the omitted captures are judged on both paths; a returned value read from a
        // failed slot has no Type and rests (FitResultSources skips it), any other source is fitted.
        if (publishes)
        {
            this.FitResultSources(function, closureBody, symbol.Type!, inferredResult!); // A returned value over the call's own storage is Refuted where it returns.
        }

        this.RelateCarriedAnchors(plan, function);
        var refused = this.JudgeOmittedCaptures(function, plan);
        // SPEC 7.7.2, 23.1.2 (R7-M150): a literal whose creation failed has no Type, so its readers rest on it: a failed slot, an entry of its
        // written list (the Environment query's answer; it rests on that cause) or a capture its omitted list cannot Copy (its own record).
        return failed || refused || this.FormEnvironment(function) == DeclState.Error ? this.CompleteUntyped(function, slot, function.ReturnType, this.resultContexts.TryGetValue(function, out var context) ? context.Cause : null) : Complete(function, plan.EnvironmentType);
    }

    // SPEC 10.5, 10.8, 23.1.2: the parts of an anonymous function's fixed expected signature that guide nothing: the result, inferred
    // from the body (SPEC 10.8: a result Type the call leaves open, FailUnboundSlots), and the inputs (bit i) a split layer decides case
    // by case (DECISIONS BU-240 with rule W, temporary with it; G812 ruling 134). At an open input an omitted parameter Type takes the
    // expected input in the published header, while the body reads the parameter as resting, so each check that reads it rests on the
    // split (O-332 (a)); a written one is not compared, its fit having been judged in each case.
    private readonly record struct OpenParts(bool Result, ulong Inputs)
    {
        internal bool Input(int i) => i < 64 && (this.Inputs & (1UL << i)) != 0;

        // DECISIONS BU-240: `open` with the parts of `expected` that hold a mark: an input or the result, or every part where the whole is
        // marked (a signature a split binding decides as a whole).
        internal static OpenParts Of(BoundType expected, OpenParts open)
        {
            if (expected is not { Kind: BoundTypeKind.Function, Components: [var inputs, var result] })
            {
                return new(true, ulong.MaxValue);
            }

            var bits = open.Inputs;
            for (var i = 0; i < Math.Min(inputs.Components.Count, 64); i++)
            {
                bits |= inputs.Components[i].ContainsOpen ? 1UL << i : 0;
            }

            return new(open.Result || result.ContainsOpen, bits);
        }
    }
}
