// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Capture formation (SPEC 7.7.2): which binding a capture entry or a use in an omitted-list Closure captures, the environment binding
// it initializes and how (CaptureAcquisition), the enclosing regions its entries name (ClosureDef.Carried, its own entries' regions;
// CarryRegions, SPEC 15.6.5, R7-O2 A1; read by Binding.CarriedIn, which admits them and reads what is carried in turn), and the
// repeated names of a written list. A literal's written header is bound only in the scope ClosureHeaderScope gives (R7-O2 O2-H), which
// records first the literal's evaluating body and the regions its written entries name, in its Carried and in each enclosing omitted
// list's that forwards the entry (ForwardsThrough, the one statement of forwarding); it forms no capture. An omitted list's own entries
// are its body's uses, recorded as each captures.
// A failed capture's facts and record belong to Binding.CaptureDiagnostics; a Closure's conversion and signature to Binding.Closures, its
// call receiver to Binding.ClosureReceivers.
// Interim (DECISIONS BU-184; Capture): a captured pair layer other than the original `s/T` whose plan Reborrows in some case where the
// bare Reborrow rule names no layer or has its limit (until PLAN G254's family limit and G254c) is a located Unsupported_Kd at a written
// entry; an omitted list's use of one reports InvalidCaptureBinding_Kd instead.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // SPEC 7.7.2, 7.3.1: the receiver `self` of an instance function, accessor, constructor or destructor, and a setter's `value`; a `self`
    // of a group's or a local named function is an ordinary parameter.
    private static bool IsContextualBinding(BindingSymbol symbol)
        => symbol.Kind == BindingSymbolKind.Parameter && symbol.Declaration switch
        {
            FunctionKoto { IsAnonymous: false } declaring => HirTables.Accessor(declaring) is { } declared ? symbol.Name == "self" || (symbol.Name == "value" && declared.Kind == PropertyAccessorKind.Set)
                : symbol.Name == "self" && (declaring.IsConstructor || declaring.IsDestructor || HirTables.Symbol(declaring) is { ReceiverIndex: >= 0 }),
            PropertyAccessorKoto accessor => symbol.Name == "self" || (symbol.Name == "value" && accessor.AccessorKind == PropertyAccessorKind.Set),
            _ => false,
        };

    // SPEC 7.7.2 (Nested Closures): a Closure whose scope is `scope` captures only what its immediately enclosing activation owns; an
    // enclosing omitted list forwards the capture of `source` (`outer`, that Closure), an explicit list or a named function does not
    // (false). `outer` is null when the immediately enclosing activation owns `source`. The one statement of forwarding: Capture forms the
    // forwarded capture, ClosureHeaderScope records its regions before a header binds.
    private static bool ForwardsThrough(BindingSymbol source, BindingScope scope, out FunctionKoto? outer)
    {
        outer = scope.Parent?.Function is { } enclosing && !ReferenceEquals(source.Scope.Function, enclosing) ? enclosing : null;
        return outer is null || (outer.IsAnonymous && outer.Captures is null);
    }

    // SPEC 7.7.2: a binding a Closure body can capture: an outer runtime local or parameter (a pattern's, a loop's, an environment's, an
    // accessor's storage among them); Types, Containers, static storage and named functions are never captures. The one kind rule of an
    // outer use (BindReference).
    private static bool IsRuntimeBinding(BindingSymbol symbol)
        => symbol.Kind is BindingSymbolKind.Local or BindingSymbolKind.Parameter or BindingSymbolKind.Storage or BindingSymbolKind.PatternCandidate or BindingSymbolKind.Capture;

    // SPEC 7.7.2: the earlier entry of a written list whose name its `i`-th entry repeats, the first such; -1 for none. The list's one
    // repeat rule: the repeats read it, and the entries' walk skips a later entry by it (it declares nothing); it reads the written
    // names only, never an entry's check.
    private static int RepeatedEntry(CaptureKoto[] captures, int i)
    {
        for (var j = 0; j < i; j++)
        {
            if (captures[j].Name == captures[i].Name)
            {
                return j;
            }
        }

        return -1;
    }

    // SPEC 7.7.2, 15.8.2, 15.6.5 (PLAN G922 U1): whether the Closure `owner` that holds a use (its ReadingBody) carries the binding `symbol`
    // the use's name selects: a use in its body names its own capture (a Capture symbol whose Declaration is `owner`; another Closure's
    // capture, named in a nested function's or a nested Closure's header, is "any other nested body"), a use in its header, which never
    // sees its environment, the outer binding a written entry of its list enters. The name limit's one test of carriage (UnmergedSelection).
    private static bool CarriesBinding(Koto? owner, BindingSymbol? symbol)
        => (symbol is { Kind: BindingSymbolKind.Capture } && ReferenceEquals(symbol.Declaration, owner)) ||
            (symbol is not null && owner is FunctionKoto { IsAnonymous: true } closure && CaptureEntryOf(closure, symbol.Name) is not null);

    // SPEC 7.7.2, 23.1.2 (PLAN G1129): each capture name that an earlier entry repeats, and each entry's name that a parameter repeats,
    // its own record at the later name with the entry it repeats named (RecordCapture), judged from the written list alone, so it stands
    // beside any other failure of the list. Whether the list repeats a name; a valid list records nothing.
    private bool RecordRepeatedCaptures(FunctionKoto function, CaptureKoto[] captures)
    {
        var repeats = false;
        for (var i = 0; i < captures.Length; i++)
        {
            if (RepeatedEntry(captures, i) is >= 0 and var earlier)
            {
                this.CaptureFacts(function, CaptureProblem.Repeat, captures[i].Span, earlier, null);
                this.RecordCapture(function, BindingRequirement.Duplicate);
                repeats = true;
                continue;
            }

            for (var p = 0; p < function.Parameters.Count; p++)
            {
                if (function.Parameters[p].InternalName == captures[i].Name)
                {
                    this.CaptureFacts(function, CaptureProblem.ParameterRepeat, function.Parameters[p].ExternalNameSpan, i, null);
                    this.RecordCapture(function, BindingRequirement.Duplicate);
                    repeats = true;
                    break;
                }
            }
        }

        return repeats;
    }

    // SPEC 15.6.5, 7.7.2, 15.4.4 (R7-O2 O2-H; the owner's O-487 (a)): the scope in which every binding of a literal's written header is
    // bound (BindClosureHeader, the header probe ClosureSignatureFits, FailClosureHeader and the call-signature evidence InferClosureHeader
    // each take it here, the one way to it), with what the header's Owned proofs read recorded first, so CarriedIn reads a complete
    // set at any of them: the literal's plan (created when absent; its evaluating body is the index walk's, DECISIONS BU-258's rule);
    // and the regions its written list's entries name, each entry's binding's Type fixed by its declaration, in the literal's
    // Carried and in that of each enclosing omitted list that forwards the entry (ForwardsThrough). It forms no environment binding: the
    // entries' and the forwarded captures' bindings, their slots and their order are Capture's, at the literal's binding
    // (CaptureEntries), which records the same regions again for nothing (CarryOrigin keeps a region once), so a probe records exactly
    // the regions of the captures the binding forms. Two exceptions reach only rejected programs (rule W): an entry CaptureEntries
    // refuses before Capture (a receiver, a helper carrier) has its regions recorded, and a literal a probe reads that is never bound (its
    // call failed) leaves an enclosing omitted list's Carried with regions it does not capture. An omitted list's own entries are its
    // body's uses, recorded as each captures (Capture).
    private BindingScope ClosureHeaderScope(FunctionKoto literal)
    {
        var scope = this.scopes[literal];
        var plan = HirTables.ClosureStorage(literal);
        if (plan is null)
        {
            HirTables.WriteClosureStorage(literal, plan = new());
        }

        foreach (var capture in literal.Captures ?? [])
        {
            if (this.Lookup(capture.Name, scope.Parent!, literal).Symbol is not { } source || this.AcquiredType(source, literal) is not { } type)
            {
                continue;
            }

            this.CarryRegions(plan, type, literal);
            for (var at = scope; ForwardsThrough(source, at, out var outer) && outer is { } enclosingLiteral && HirTables.ClosureStorage(enclosingLiteral) is { } enclosing; at = this.scopes[outer])
            {
                this.CarryRegions(enclosing, type, literal);
            }
        }

        return scope;
    }

    // The environment binding of `source` in `function`, null when it cannot hold it, or `source` itself when its Type failed. Any
    // Type is held but that of the interim row below (PLAN G254's family limit, G254c). A written entry's refusal is recorded at
    // the entry here, its one record point (R7-M150); an omitted list's use records its own (CaptureOuterUse).
    private BindingSymbol? Capture(FunctionKoto function, BindingSymbol source, BindingScope scope, CaptureKoto? entry = null)
    {
        if (entry is null && IsContextualBinding(source))
        {
            return null; // SPEC 7.7.2: contextual self and a setter's value are never captured implicitly.
        }

        // The binding the Closure captures: `source`, or the environment binding of an enclosing omitted list that forwards it; none
        // where nothing forwards it (ForwardsThrough).
        var held = !ForwardsThrough(source, scope, out var outer) ? null : outer is null ? source : this.Capture(outer, source, this.scopes[outer]);
        if (held is { Type: null, Declaration: VariableKoto variable } && this.RecordedState(variable) == BindingState.Unvisited)
        {
            this.BindVariable(variable, held.Scope); // A declaration this pass has not bound yet; a bound one without a Type failed.
        }

        if (held is not { Kind: BindingSymbolKind.Local or BindingSymbolKind.Parameter or BindingSymbolKind.Capture })
        {
            if (entry is not null)
            {
                this.Record(entry, BindingRequirement.Capture, []);
            }

            return null;
        }

        source = held;

        // SPEC 23.1.2: no environment holds a binding whose Type failed; a use of the source itself rests on its declaration.
        if (this.AcquiredType(source, function) is not { } type)
        {
            return source;
        }

        // Interim row, as before G721: a located Unsupported_Kd at a written entry, and for an omitted list a function-level Unsupported
        // that surfaces no record, so the use reports InvalidCaptureBinding_Kd (a pre-existing Language error on a valid program).
        // Removal condition: the bare Reborrow rule names an adaptation family (PLAN G254's family limit) and carries its limit
        // (PLAN G254c). A pair layer (SPEC 13.5.5) other than the original `s/T` whose complete plan (SPEC 8.14, BareAcquisition)
        // Reborrows in some admitted case where that rule names no layer (ReborrowedType null: a family, OuterOrigin having no family row)
        // or has its limit (an owner case's target beside an invariant case, which a body's use reaches through the call receiver): a
        // body's bare use of it would Reborrow there, uncontained in the call receiver. Every other such layer is captured, its uses
        // named by the rule; an incomplete plan's use has no plan (SPEC 8.14). The original (a Parameter) was captured before G721 and stays.
        if (type is { IsPairLayer: true, Kind: not BoundTypeKind.Parameter } && this.BareAcquisition(type, function, out var reborrow) == SemanticsMask.None &&
            reborrow != SemanticsMask.None && (this.ReborrowedType(type, function, BoundOrigin.Static, [], out var limit) is null || limit != ReborrowLimit.None))
        {
            if (entry is { } written)
            {
                this.RecordLocated(written, written.Span);
            }
            else
            {
                this.Record(function, BindingRequirement.Unsupported, []);
            }

            return null;
        }

        // SPEC 7.7.2, 15.1.5: `x@uniq` borrows the slot of the binding the environment holds exclusively (an inner entry's: the
        // enclosing environment binding, Nested Closures), which a let binding's slot does not grant. As `let x = x@uniq`, whose
        // refused borrow forms no Type, no environment holds it: CaptureEntries declares the entry's binding without a Type, on which
        // a value use rests (TypeSource).
        if (entry is { Operation: Constants.UniqKeyword } && !Reassignable(source))
        {
            this.CaptureFacts(entry, CaptureProblem.Entry, entry.Span, Array.IndexOf(function.Captures!, entry), source);
            this.RecordCapture(entry, BindingRequirement.InvalidAssignment);
            return null;
        }

        // SPEC 7.7.2, 8.15: an environment binding holds the source's complete Type, whatever it is, as a local would; each instance
        // lowers it at its case Type (a pair target, a projection, a Type parameter alike). The plan is created here when a use in the
        // body forms the entry before the literal binds (PLAN G230-H (i): a demand from its body, FormEnvironment).
        var plan = HirTables.ClosureStorage(function);
        if (plan is null)
        {
            HirTables.WriteClosureStorage(function, plan = new());
        }

        for (var i = 0; i < plan.Storage.Count; i++)
        {
            if (ReferenceEquals(plan.Storage[i].Source, source))
            {
                return plan.Storage[i].Environment;
            }
        }

        var index = plan.Storage.Count;
        if (index == plan.SymbolPool.Count)
        {
            plan.SymbolPool.Add(new(source.Name, BindingSymbolKind.Capture, function, scope));
        }

        var environment = plan.SymbolPool[index];
        if (environment.Name != source.Name)
        {
            environment = new(source.Name, BindingSymbolKind.Capture, function, scope);
            plan.SymbolPool[index] = environment;
        }

        environment.Type = type;
        environment.Scope = scope;
        environment.Slot = index;
        environment.MutableCapture = false;
        plan.Storage.Add(new(source, environment, type));
        this.CarryRegions(plan, type, function);
        scope.Values[source.Name] = environment;
        return environment;
    }

    // SPEC 7.7.2, 8.2.3: the Type of the value that an entry of `literal` acquires from `source`, null where the source's failed: as the
    // initializer `x` of `let x = x` has it where the literal is created, in the form that premises give a value there (ValueForm: ClassForm's
    // reader (ii), the node publisher's reading; a rested form stays as written, TyCtxt.Unrested).
    private BoundType? AcquiredType(BindingSymbol source, FunctionKoto literal)
        => source.Type is { } type ? this.types.Unrested(this.ValueForm(type, this.ConstraintScope(EvaluatedAt(literal)))) : null;

    // SPEC 15.6.5 (R7-O2 A1): the Closure's fact of the regions it carries (ClosureDef.Carried): each local region an entry's Type names
    // (the source's: an entry's binding holds it, by value or under a borrow of its slot) that the evaluating body reads as its value, a
    // region of that body or one it carries, under the Condition of the slot it stands at (SPEC 8.15.2: each case has its own complete
    // Type), numbered by the pair binders of `literal`, those of every Closure of its definition; each distinct part of the Type once
    // (DECISIONS BU-19), as a pair layer's target is in every case. The case Types of an adaptation family's binding (SemanticsAdaptation)
    // are read in every case: no program is known where one of them alone names a region. Then each carried region's back-relation, a
    // relation of its own body where the Closure body reads its value otherwise (RecordCarriedWithin; SPEC 15.6.5; PLAN G2167).
    private void CarryRegions(ClosureDef plan, BoundType type, FunctionKoto literal)
    {
        var query = this.visitedParts.Begin(this.storageVersion);
        var use = new UseScope(literal);
        try
        {
            this.CarryPart(plan, type, ref use, query);
        }
        finally
        {
            this.visitedParts.End(query);
        }

        foreach (var entry in plan.Carried)
        {
            this.RecordCarriedWithin(entry.Origin, literal);
        }

        if (plan.Carried.Count != 0 && ClosurePlan(literal) == plan && this.symbols[literal].DeclaringBody is var body && this.carriers.GetValueOrDefault(body) is var last && (last == 0 || this.carrierChain[last - 1].Literal != literal))
        {
            this.carrierChain.Add((literal, last));
            this.carriers[body] = this.carrierChain.Count;
        }
    }

    // A Type's own Origin under its slot's Condition (StoredSlot: None but for a pair layer's outer slot; none where the slot never exists), and
    // each Origin argument in every case, a declared Type's slot being a position in every case (SPEC 15.3.5). The Type of a Closure or
    // of a named nested function's value names its signature's fixed Origins (15.2.3, 15.3.4), so its signature (ClosureSignature,
    // FunctionItemSignature) is one more part; a Closure's own Origin arguments are atoms the signature names, read there at their slots. A binder with no number (PairBinder.Bit All, the case with every binder a borrow): its
    // definition is a located limit (CheckCaseBound).
    private void CarryPart(ClosureDef plan, BoundType type, ref UseScope use, uint query)
    {
        if (!type.MayNameOrigin)
        {
            return;
        }

        this.CarryOrigin(plan, this.StoredSlot(type, ref use, out var slot, default), slot);
        var (parts, signature) = (this.PartsOf(type), this.ClosureSignature(type) ?? this.FunctionItemSignature(type));
        for (var i = type.Kind == BoundTypeKind.Closure ? type.OriginArguments.Count : 0; i < parts.Origins.Count; i++)
        {
            this.CarryOrigin(plan, parts.Origins[i], BorrowPattern.None);
        }

        if (signature is not null && this.FirstVisit(signature, query))
        {
            this.CarryPart(plan, signature, ref use, query);
        }

        for (var i = 0; i < parts.Types.Count; i++)
        {
            if (this.FirstVisit(parts.Types[i], query))
            {
                this.CarryPart(plan, parts.Types[i], ref use, query);
            }
        }
    }

    // Each region slot `origin` names under `condition`, kept minimal (MergeEntry): the Closure's own entries' regions alone, with no test of
    // whether one is carried; the walk admits them, and reads what is carried in turn through their values, once no body is being bound
    // (CarriedRegions; R7-O2 A1+A2: the capture formation reads no candidate).
    private void CarryOrigin(ClosureDef plan, BoundOrigin? origin, BorrowPattern condition)
    {
        if (origin is null)
        {
            return;
        }

        if (RegionVariable(origin))
        {
            MergeEntry(null, plan.Carried, new RegionEntry(origin, new(condition)));
        }

        for (var i = 0; i < origin.Operands.Count; i++)
        {
            this.CarryOrigin(plan, origin.Operands[i], condition);
        }
    }

    // SPEC 7.7.2, 8.14: whether the written entry `i` of `function` acquires the binding of its row (CaptureEntry); a failure is its record,
    // a bare entry's with its Type, the cases its bare acquisition moves in, judged here for its Note, and the failed input it rests on.
    private bool JudgeEntry(FunctionKoto function, int i, in BoundCapture row)
    {
        var capture = function.Captures![i];
        this.failedCause = null;
        if (this.CaptureEntry(function, capture, row) is not { } failure)
        {
            return true;
        }

        var facts = this.CaptureFacts(capture, CaptureProblem.Entry, capture.Span, i, row.Source);
        facts.Add(new(ProblemFactKind.Actual, SourceRef.Of(capture), this.report.Keep(row.Acquired)));
        if (this.BareAcquisition(row.Acquired, function, out _) is not SemanticsMask.None and var moving)
        {
            facts.Add(new(ProblemFactKind.Reason, SourceRef.Of(capture), (long)moving));
        }

        this.AddCopyCause(facts);
        this.RecordCapture(capture, failure);
        return false;
    }

    // SPEC 7.7.2, 3.5.2, 8.3.3, 15.3.6 (PLAN G2297): each capture that the creation of `function`, judged once (`plan` is published), Copies is
    // judged again once every body is bound (ProduceFailures), where its Type may name an Origin (a conditional Copy may rest on Owned over a
    // region that a later line bounds) or is abstract (over a reading cut at the premises' limit, 8.3.3, a proof made while the body is
    // bound may not hold at the end, as a call's: CheckCallObligation). Its record is the creation's own: the literal's, or the entry's, of
    // which the literal's failure is derived (FailDerived); its readers are bound, so either keeps its Type (JudgeEntry, JudgeOmittedCaptures).
    private void JudgeCopiedCaptures(FunctionKoto function, ClosureDef plan)
    {
        for (var i = 0; this.RecordedFailure(function) == BindingRequirement.None && i < plan.Storage.Count; i++)
        {
            var row = plan.Storage[i];
            if (row.Environment.CaptureAcquisition is not (CaptureAcquisition.Copy or CaptureAcquisition.Bare) || row.Acquired is { MayNameOrigin: false, HasAbstractPart: false })
            {
                continue;
            }

            if (function.Captures is null)
            {
                _ = this.JudgeOmittedCaptures(function, plan); // Each of them.
                return;
            }

            if (CaptureEntryIndex(function, row.Environment.Name) is { } entry && !this.JudgeEntry(function, entry, row))
            {
                this.FailDerived(function, function.Captures[entry]);
            }
        }
    }

    // SPEC 7.7.2: each explicit entry initializes one environment binding exactly as `let x = x` or `let x = x@op` would.
    // A bare entry Copies a Copy binding and Reborrows a binding storing an exclusive reference; `x@ref` and `x@uniq`
    // borrow the outer binding's slot, adding a reference layer (an exclusive one of a writable slot, which Capture judges first).
    // A bare entry that Reborrows an enclosing Closure's environment binding `u: uniq/T during o` is contained in that Closure's call
    // receiver too, so its binding has `uniq/T during meet(o, ρ)`, a pair layer that meet on its outer-Origin slot where its plan
    // Reborrows the layer: the bare Reborrow's one rule, ReborrowedType (DECISIONS R4-M123's 7.7.2, R4-M126 P4, PLAN G254); an
    // enclosing local's or parameter's keeps its Type (BU-28).
    private BindingRequirement? CaptureEntry(FunctionKoto function, CaptureKoto capture, in BoundCapture row)
    {
        var (source, environment, type) = row;
        switch (capture.Operation)
        {
            case Constants.MoveOperation:
                environment.CaptureAcquisition = CaptureAcquisition.Move;
                return null;
            case null:
                // SPEC 8.14: by case, each case run and instance acquires as its case Type does.
                var bare = this.BareAcquire(type, function, out _);
                if (bare == HirAcquire.Move)
                {
                    return BindingRequirement.TransferRequired;
                }

                environment.CaptureAcquisition = bare == HirAcquire.Copy ? CaptureAcquisition.Copy : bare == HirAcquire.ByCase ? CaptureAcquisition.Bare : CaptureAcquisition.Reborrow;
                if (bare is HirAcquire.Reborrow or HirAcquire.ByCase && this.EnvironmentContainment(source) is { } receiver &&
                    this.ReborrowedType(type, function, receiver, [], out _) is { } reborrowed)
                {
                    environment.Type = reborrowed; // No limit: the enclosing entry's interim row held the source's (Capture).
                }

                return null;
        }

        var exclusive = capture.Operation == Constants.UniqKeyword;
        var binder = source.Declaration ?? function;
        environment.Type = this.types.Intern(BoundTypeKind.Semantics, null, exclusive ? SemanticsKind.Uniq : SemanticsKind.Ref, [type], origin: this.PlaceAtom(binder, SymbolOriginSlot(source), source, function));
        environment.CaptureAcquisition = exclusive ? CaptureAcquisition.ExclusiveSlotBorrow : CaptureAcquisition.SharedSlotBorrow;
        return null;
    }

    // SPEC 7.7.2: a use, in an omitted-list Closure, of a binding of an enclosing activation captures it as the Closure's environment
    // binding; the binding itself when its Type failed. Null when no environment holds it: the use's one record point, where its refusal
    // is recorded: a contextual binding named outside its function (never captured implicitly); an omitted list's use of a value that
    // carries the helper borrow, before the environment holds it (SPEC 16.3.1); else fact-less (a named function, an explicit list, a
    // binding Capture refuses).
    private BindingSymbol? CaptureOuterUse(Koto use, BindingSymbol symbol, BindingScope scope)
    {
        if (IsContextualBinding(symbol) && use is IdentifierNameKoto)
        {
            this.CaptureFacts(use, CaptureProblem.Contextual, use.Span, -1, symbol).Add(new(ProblemFactKind.Related, this.FactSite(symbol.Declaration), 0));
            this.RecordCapture(use, BindingRequirement.Capture);
            return null;
        }

        if (scope.Function is { IsAnonymous: true, Captures: null } closure)
        {
            if (this.HelperCarrier(closure, symbol) is { } helper)
            {
                this.RecordHelperCapture(use, use.Span, -1, symbol, helper);
                return null;
            }

            if (this.Capture(closure, symbol, this.scopes[closure]) is { } capture)
            {
                return capture;
            }
        }

        this.Record(use, BindingRequirement.Capture, []);
        return null;
    }
}
