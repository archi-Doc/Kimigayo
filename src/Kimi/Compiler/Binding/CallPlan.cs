// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Owns the published shape of a selected call and its ordered operands.
// Input: Binding's selection, arguments, default declarations, and a synthesized call's creator (Prepared, Pin).
// Output: CallPlan.Of(binding, node, ordinal), read through the reader's Binding.
// The selected callee, acquisition and omitted defaults come from the same Binding decision.
// Must not resolve a call again or make consumers inspect syntax to recover its meaning.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

/// <summary>The callee a call plan selected: a named function or implementation, a Contract requirement (dispatched through the
/// conformance, SPEC 8.6.1), a virtual slot, or a callable value (whose plan uses only the value fields).</summary>
public enum CalleeKind : byte
{
    Function,
    Requirement,
    Virtual,
    Value,
}

/// <summary>An omitted default evaluated after explicit arguments, in parameter order.
/// Expression and Parameter retain the declaration environment; references to preceding
/// parameters address prepared call slots, never the caller's original variables.
/// This plan is not a certificate of default ownership or cleanup verification.</summary>
public readonly record struct BoundDefaultArgument(Koto Expression, BindingSymbol Parameter, BoundType ParameterType);

/// <summary>A call's target as its selection reads it (DECISIONS R7-M203): the function group's head, the declaring Type its creator
/// selected it in (a view's receiver Type, a formatting target's; null where lookup's tables decide it, Binding.CallDeclaringType), the
/// call's receiver (a member access's Value-side qualifier, a view's or a `for` entry's input), and <paramref name="Unrestricted"/>:
/// whether the target is fixed by a form's rule by identity and named by no use, so that access, which judges a use of a Name (SPEC 9.4),
/// does not judge it: a built-in operation's helper, which is a range function (4.6.2), a view's position function (4.7.1 item 1, position
/// normalization) or an object creation's factory (13.6.2, 22.1), and the member or requirement of the conformance that an index selects
/// (4.7.1), which the conformance requires accessible throughout its domain (8.6.3). A pinned call's explicit Type arguments and requirement
/// group are its pin's too (DECISIONS R7-M210): <paramref name="TypeArguments"/> (a range key's Type, a range form's operand
/// Types, a view's key, a factory's source, a Never write's Unit; empty for a written call, whose are its GenericsKoto's) and
/// <paramref name="Requirements"/> (a selected requirement's group at its Contract and Self; null for a written call, whose group is
/// its lookup's).</summary>
internal readonly record struct CallTarget(BindingSymbol? Symbol, BoundType? DeclaringType, Koto? Receiver, bool Unrestricted, BoundType[] TypeArguments, Binding.RequirementGroup? Requirements)
{
    /// <summary>Gets the Type of the call's prepared input (CallPlan.Prepared; DECISIONS R7-M213, R9-M37): a range key's length (isize), an
    /// interpolation's capacity (isize), buffer and writer borrows, <c>$tryWrite</c>'s writer borrow and its acquisition's Unit; null for a
    /// call without a prepared position. Its creator writes it with the pin every pass.</summary>
    internal BoundType? PreparedType { get; init; }

    /// <summary>Gets the base path from the receiver's Type to the one that declares the target (SPEC 9.6.1): a written member access's
    /// lookup's, a conformance's member's; null for the receiver's own member.</summary>
    internal BoundMemberPath? BasePath { get; init; }

    /// <summary>Gets the conformance that the call of a conformance's member rests on (SPEC 4.7.1): its Self and the bound Contract
    /// reference. The target is then that member alone (Binding.ConformanceMember), never its name's other overloads. Null for every other
    /// call; a requirement call's is its plan's (CallPlan.Rests).</summary>
    internal (BoundType Self, BindingSymbol Contract)? Rests { get; init; }
}

/// <summary>The default of parameter <paramref name="Index"/> of a function (DefaultDecl, plan 5.6.2): one template per declaration and
/// default, owned by the declaration a call selects statically, never an override or a specialization. It reads each earlier parameter
/// i as the slot its call prepared (Res PreparedParam) of the declared Type <see cref="Parameter"/>(i) and produces
/// <see cref="Parameter"/>(<paramref name="Index"/>); at a call each is <c>TyCtxt.Apply(Parameter(i), SubstOf(call)).Type</c>.</summary>
/// <param name="Function">The declaration.</param>
/// <param name="Index">The parameter's slot.</param>
internal readonly record struct DefaultDecl(FunctionKoto Function, int Index)
{
    internal Koto Expression => this.Function.Parameters[this.Index].DefaultValue!;

    internal static DefaultDecl Of(BindingSymbol parameter) => new((FunctionKoto)parameter.Scope.Owner, parameter.Slot);

    internal static DefaultDecl Of(in BoundDefaultArgument argument) => Of(argument.Parameter);

    // P_i, the declared Type of parameter i.
    internal BoundType Parameter(int i) => HirTables.TypeOf(this.Function.Parameters[i].Type)!;
}

/// <summary>The committed callee and argument mapping of one call; storage is reused when the same call is rebound.</summary>
public sealed class CallPlan
{
    private int[] mapping = [];
    private BoundType?[] typeArguments = [];
    private BoundLength?[] lengthArguments = [];
    private BoundOrigin[] origins = [];
    private int originCount;
    private BoundOrigin[] inputOrigins = [];
    private int inputOriginCount;
    private BoundArgumentOperation[] argumentOperations = [];
    private BoundDefaultArgument[] defaultArguments = [];
    private Koto? receiver; // The explicit receiver, or a value call's callee.

    public CalleeKind Kind { get; private set; }

    /// <summary>Gets the explicit receiver's acquisition, or a value call's object-callee payload acquisition (SPEC 7.3, 13.5.5).</summary>
    public BoundArgumentOperation ReceiverOperation { get; private set; }

    public ReadOnlySpan<BoundArgumentOperation> ArgumentOperations => this.argumentOperations;

    /// <summary>Gets omitted defaults in parameter declaration order, after explicit acquisitions.</summary>
    public ReadOnlySpan<BoundDefaultArgument> DefaultArguments => this.defaultArguments;

    /// <summary>Gets the selected function Symbol.</summary>
    public BindingSymbol Target { get; private set; } = null!;

    /// <summary>Gets the complete return type after substitution.</summary>
    public BoundType ReturnType { get; private set; } = null!;

    /// <summary>Gets the explicit receiver when member-call syntax supplies it.</summary>
    public Koto? Receiver => this.Kind == CalleeKind.Value ? null : this.receiver;

    /// <summary>Gets the symbolic conforming Type for a definition-bound requirement call.</summary>
    public BoundType? ConformingType { get; private set; }

    /// <summary>Gets the instantiated Type declaring a nominal member, including an inherited member's base Type.</summary>
    public BoundType? DeclaringType { get; private set; }

    /// <summary>Gets the lookup path, including for type-qualified calls that do not project a receiver.</summary>
    public BoundMemberPath? BasePath { get; private set; }

    /// <summary>Gets the committed substitutions for the function's declared Origins.</summary>
    public ReadOnlySpan<BoundOrigin> Origins => this.origins.AsSpan(0, this.originCount);

    /// <summary>Gets the committed input Origins in parameter-slot order.</summary>
    public ReadOnlySpan<BoundOrigin> InputOrigins => this.inputOrigins.AsSpan(0, this.inputOriginCount);

    /// <summary>Gets source-argument index to parameter-slot mappings.</summary>
    public ReadOnlySpan<int> ArgumentToParameter => this.mapping;

    /// <summary>Gets Type substitutions in declaration-slot order; length slots are null.</summary>
    public ReadOnlySpan<BoundType?> TypeArguments => this.typeArguments;

    /// <summary>Gets length substitutions in declaration-slot order, one per slot of <see cref="TypeArguments"/>; Type slots are null.</summary>
    public ReadOnlySpan<BoundLength?> LengthArguments => this.lengthArguments;

    /// <summary>Gets the invoked callable value of a value call.</summary>
    public Koto CalleeValue => this.Kind == CalleeKind.Value ? this.receiver! : null!;

    public BoundType CalleeType => HirTables.TypeOf(this.CalleeValue)!;

    /// <summary>Gets a value call's signature after argument instantiation.</summary>
    public BoundType Signature { get; private set; } = null!;

    /// <summary>Gets a value call's signature as its callee declares it.</summary>
    public BoundType DeclaredSignature { get; private set; } = null!;

    /// <summary>Gets a value call's receiver acquisition.</summary>
    public SemanticsKind ReceiverKind { get; internal set; } = SemanticsKind.Ref;

    /// <summary>Gets the decider of a value call whose Closure receiver is by case (SPEC 7.7.3, 8.15.2; PLAN G13): the callee's Closure
    /// Type whose <c>Receiver</c> gave the call's Exclusive mode while its <c>CaseFreeReceiver</c> is Shared, so that each admitted case
    /// acquires the callee as that Type's case receiver gives it. Null for any other call: the one presence of
    /// <see cref="SharedReceiver"/>. Consumers read it through <see cref="HirTables.CaseDecider"/>.</summary>
    public BoundType? CaseDecider { get; private set; }

    /// <summary>Gets a by-case value call's Shared receiver acquisition, beside the Exclusive <see cref="ReceiverOperation"/> in
    /// <see cref="ReceiverKind"/>: the callee as a Shared call acquires it (default for an owned callee, whose take borrows it shared);
    /// default where <see cref="CaseDecider"/> is null.</summary>
    public BoundArgumentOperation SharedReceiver { get; private set; }

    // The prepared position: the position in ArgumentOperations of the argument that stands for an operand its expansion already
    // evaluated, which MIR's call builder takes from the expansion by this position (MirBuilder.Call's `prepared`) and HasFacts does not
    // require to have a Source: a key resolution's length of the receiver the selection evaluated, an update setter's computed value, whose
    // operation has no Source (it has no syntax, SPEC 13.7.1), an owning interpolation's heap, adapter and writes (0, its storage operand),
    // a $tryWrite's writes and status (0, its writer) and acquisition (1, its Unit); -1 for any other call. Binding fixes it where it
    // creates the call, with the argument list; a pinned call's prepared Type is its pin's (CallTarget.PreparedType).
    internal int Prepared { get; init; } = -1;

    // DECISIONS R7-M203: a synthesized call's target, written by its creator before the call is bound (Ranges, Views, ObjectCreation,
    // Interpolation, BindSelectedRequirement) and read as the call's input (Binding.CallTargetOf); null for a written call, whose target
    // is its lookup's. Selection never writes it.
    internal CallTarget? Pin { get; set; }

    // The Type arguments a creator pins (DECISIONS R7-M210): the last pin's array when equal by reference, so a warm pass allocates none.
    internal BoundType[] PinnedTypes(ReadOnlySpan<BoundType> types)
        => this.Pin?.TypeArguments is { } kept && kept.AsSpan().SequenceEqual(types, ReferenceEqualityComparer.Instance) ? kept : types.ToArray();

    // Selected from source syntax, never inferred again after generic substitution.
    internal bool TupleOperator { get; set; }

    internal ConversionKoto? AdaptationSource { get; set; }

    // DECISIONS BU-240 (temporary with BoundTypeKind.Open; G812 ruling 159): the selected candidate's premise was Unknown at a split's mark
    // (its trial's Unknown proof read the split, premiseReadsSplit, at a Type argument holding a mark, Binding.HoldsMark: the call is
    // below a split call's open position), written with the
    // selection (Binding.Calls): the call's obligation rests at its verdict (Binding.Check), whose record is the split call's located
    // Unsupported_Kd, and is never judged again at the published, unmarked Type. An unformed binding's premise is judged there
    // (SPEC 8.3.4: pt8p's UnprovenConstraint_Kd).
    internal bool PremiseReadsMark { get; set; }

    // SPEC 10.1, 23.1.2: a part of the call failed after the selection (Binding.OweClauses), so the plan holds the selection alone: its result
    // stands for none (Never), and a slot that only the failed part would fill has no value. The call is not Resolved, so no reader of a call's
    // plan (Binding.CallOf, Of) meets it; Final asks its clauses (Binding.SelectionOf). It holds until the call is bound again (Binding.BindCall).
    internal bool FormsNoResult { get; set; }

    // The Contract reference whose requirement the call selected: a bound reference (Indexable<Name>) when the Contract
    // takes Type arguments, else the Contract itself. Every instance dispatches through the conformance to that reference
    // (SPEC 8.6.1). Null for calls of other functions.
    internal BindingSymbol? RequirementContract { get; set; }

    // SPEC 4.7.1, 8.6.4: the conformance the call rests on, its Self and the bound Contract reference, which its use proves at Final
    // (Binding.CheckCallObligation): a requirement call's selected reference, or the one its creator pinned a conformance's member by.
    internal (BoundType Self, BindingSymbol Contract)? Rests
        => this is { RequirementContract: { } contract, ConformingType: { } self } ? (self, contract) : this.Pin?.Rests;

    // A virtual call's semantic selection only; neither a body certificate nor a physical slot index. Target is the original slot.
    internal Binding.VirtualSlot VirtualSlot => new((FunctionKoto)this.Target.Declaration, this.VirtualSlotType!);

    internal BoundType? VirtualSlotType { get; set; }

    internal BoundType? VirtualBaseLookupType { get; set; }

    internal FunctionKoto? VirtualImplementation { get; set; }

    internal BoundType? VirtualImplementingType { get; set; }

    internal bool VirtualIsDirect => this.Receiver is BaseReferenceKoto;

    /// <summary>Gets a call of a node, the one way to reach one: an invocation's call, a macro's, an operator's, an object creation, a
    /// Property's getter and setter, an index expression's key resolution, indexer and view range, the construction of a range or
    /// <c>^</c> value, a for loop's iterator entry and step, a dictionary literal's key lookup, and the calls of a formatting plan
    /// (an interpolation's buffer and adapter, then its writes; a <c>$tryWrite</c>'s writes, then its status).</summary>
    /// <param name="binding">The reader's Binding, whose current pass's plans are read.</param>
    /// <param name="node">The node.</param>
    /// <param name="ordinal">The position of the call among the node's calls, in evaluation order.</param>
    /// <returns>The call, or null when the node has no call at that position.</returns>
    internal static CallPlan? Of(Binding binding, Koto node, int ordinal = 0)
    {
        if (HirTables.Formatting(node) is { } format)
        {
            // A $tryWrite's acquisition is no call: it only acquires the writer operand.
            var write = format.Acquisition is null ? ordinal - 2 : ordinal;
            return Plan(write < 0 ? ordinal == 0 ? format.Heap : format.Adapter : write < format.Writes.Count ? format.Writes[write]
                : write == format.Writes.Count && format.Acquisition is not null ? format.Outcome : null);
        }

        return node switch
        {
            InvocationKoto call => Nth(ordinal, Plan(call)),
            MacroKoto { Operand: InvocationKoto call } => Nth(ordinal, Plan(call)),
            ConversionKoto conversion => Nth(ordinal, Plan(binding.CreationOf(conversion))),
            IndexKoto index => Nth(ordinal, Plan(binding.ResolvedKeyCall(index)), Plan(binding.IndexerCall(index, false)), Plan(binding.IndexerCall(index, true)), Plan(binding.ViewRangeCall(index))),
            RangeKoto or FromEndIndexKoto => Nth(ordinal, Plan(binding.RangeValueCall(node))),
            MemberAccessKoto or IdentifierNameKoto => Nth(ordinal, Plan(binding.PropertyCall(node, PropertyAccessorKind.Get)), Plan(binding.PropertyCall(node, PropertyAccessorKind.Set))),
            BinaryKoto binary when HirTables.State(binary) == BindingState.Resolved =>
                Nth(ordinal, Plan(ActiveCall(HirTables.ArithmeticStorage(binary)) ?? (HirTables.ComparisonActive(binary) ? HirTables.ComparisonStorage(binary) : null))),
            UnaryKoto unary when HirTables.State(unary) == BindingState.Resolved => Nth(ordinal, Plan(ActiveCall(HirTables.ArithmeticStorage(unary)))),
            ForKoto loop when HirTables.State(loop) == BindingState.Resolved => Nth(ordinal, Plan(HirTables.EntryCall(loop)), Plan(HirTables.Iteration(loop)?.Next)),
            DictionaryLiteralKoto dictionary when ordinal == 0 && HirTables.State(dictionary) == BindingState.Resolved &&
                HirTables.TypeOf(dictionary) is { Kind: BoundTypeKind.Dictionary, Components: [var key, var value] } => binding.DictionaryStorageCall(key, value),
            _ => null,
        };

        static CallPlan? Plan(InvocationKoto? call) => call is not null && HirTables.State(call) == BindingState.Resolved ? HirTables.CallStorage(call) : null;

        static InvocationKoto? ActiveCall(BoundArithmetic? plan) => plan is { Active: true } ? plan.Call : null;

        static CallPlan? Nth(int ordinal, params ReadOnlySpan<CallPlan?> calls)
        {
            foreach (var call in calls)
            {
                if (call is not null && ordinal-- == 0)
                {
                    return call;
                }
            }

            return null;
        }
    }

    /// <summary>Gets a declaration a node's own selection calls, which a node resting on a failed target reads (SPEC 23.1.2): an
    /// invocation's selected target as presented (SPEC 22.1), a Property use's accessors, getter then setter (SPEC 11.3; the accessor
    /// declarations, not their executing functions). One row per form; a form whose selection calls a declaration adds a row.</summary>
    /// <param name="binding">The reader's Binding, whose current pass's plans are read.</param>
    /// <param name="node">The node.</param>
    /// <param name="ordinal">The position among the declarations the node calls, in evaluation order.</param>
    /// <returns>The declaration, or null when the node calls none at that position.</returns>
    internal static Koto? Called(Binding binding, Koto node, int ordinal = 0) => node switch
    {
        InvocationKoto invocation => ordinal == 0 && binding.CallOf(invocation) is { } call ? binding.Library.PresentedTarget(call.Target).Declaration : null,
        MemberAccessKoto or IdentifierNameKoto when HirTables.Symbol(node)?.Property is not null =>
            Of(binding, node, ordinal)?.Target.Declaration is FunctionKoto view && HirTables.Accessor(view)?.Declaration is { } accessor ? accessor : null,
        _ => null,
    };

    /// <summary>Gets the function that executes a custom accessor (SPEC 11.3), which its calls target: its Type is the accessor's result,
    /// and its parameters (<see cref="Parameter"/>) are the receiver <c>self</c>, then the input <c>value</c>.</summary>
    /// <param name="binding">The reader's Binding, whose executing functions are read.</param>
    /// <param name="accessor">An accessor with a body.</param>
    /// <returns>The executing function's symbol.</returns>
    internal static BindingSymbol Accessor(Binding binding, PropertyAccessorKoto accessor)
        => HirTables.Symbol(binding.AccessorFunction(Binding.Accessor(accessor)))!;

    /// <summary>Gets how a call of a function is selected (SPEC 6.4.6, 8.4): a virtual slot dispatches on its receiver's Type, a requirement
    /// to its conforming Type's witness, any other function is called directly.</summary>
    /// <param name="target">The function.</param>
    /// <returns>Virtual, Requirement or Function.</returns>
    internal static CalleeKind KindOf(BindingSymbol target) => target.Declaration switch
    {
        FunctionKoto { IsVirtual: true } => CalleeKind.Virtual,
        FunctionKoto { IsRequirement: true } => CalleeKind.Requirement,
        _ => CalleeKind.Function,
    };

    /// <summary>Gets a function's parameter as its body reads it: slot <paramref name="index"/>, an accessor's <c>self</c> and <c>value</c>
    /// included, or at -1 the receiver <c>self</c> a constructor initializes or a destructor destroys (SPEC 6.3).</summary>
    /// <param name="binding">The reader's Binding, whose parameter symbols are read.</param>
    /// <param name="function">A function, a closure or an accessor's executing function.</param>
    /// <param name="index">The parameter slot, or -1.</param>
    /// <returns>The parameter, or null at -1 of another function.</returns>
    internal static BindingSymbol? Parameter(Binding binding, BindingSymbol function, int index)
    {
        var declaration = (FunctionKoto)function.Declaration;
        return index < 0 ? binding.SpecialReceiver(declaration) : binding.ParameterSymbol(declaration, index);
    }

    /// <summary>Gets the number of parameters a function's signature declares, an accessor's <c>self</c> and <c>value</c> included
    /// (SPEC 7.3): the one count a call's coverage (<see cref="Covers"/>) and a body's parameters read. The function's declaration is a
    /// <see cref="FunctionKoto"/> (a closure and an accessor's executing function are too); a declaration of another kind is a broken
    /// contract, whose failure is the cast's <see cref="InvalidCastException"/>.</summary>
    /// <param name="function">A function, a closure or an accessor's executing function.</param>
    /// <returns>The count.</returns>
    internal static int Arity(BindingSymbol function) => ((FunctionKoto)function.Declaration).Parameters.Count;

    /// <summary>Gets the number of parameters the call passes: its function's (<see cref="Arity(BindingSymbol)"/>), or a value call's
    /// signature's.</summary>
    /// <returns>The count.</returns>
    internal int Arity() => this.Kind == CalleeKind.Value ? this.Signature.Components[0].Components.Count : Arity(this.Target);

    /// <summary>Gets whether the call's operations, omitted defaults and receiver cover its parameters (SPEC 7.3), a receiver only where
    /// its function takes one (a value call has none): the one coverage rule, which HasFacts states for a call the builder builds as it
    /// is and the builder's call assembly checks.</summary>
    /// <returns>Whether they cover them.</returns>
    internal bool Covers()
    {
        var receiver = this.Kind != CalleeKind.Value && this.Receiver is not null;
        return this.ArgumentOperations.Length + this.DefaultArguments.Length + (receiver ? 1 : 0) == this.Arity() && (!receiver || this.Target.ReceiverIndex >= 0);
    }

    internal void SetReceiverProjection(BoundArgumentOperation operation, BoundMemberPath path)
    {
        this.BasePath = path;
        if (this.Receiver is not null)
        {
            this.ReceiverOperation = operation;
            return;
        }

        for (var i = 0; i < this.argumentOperations.Length; i++)
        {
            if (this.argumentOperations[i].ParameterIndex == operation.ParameterIndex)
            {
                this.argumentOperations[i] = operation;
                return;
            }
        }

        throw new InvalidOperationException("A receiver projection requires an acquired receiver argument.");
    }

    // Pooled body-local calls release semantic/source references while retaining their reusable array shapes.
    internal void Clear()
    {
        this.Kind = default;
        this.AdaptationSource = null;
        this.Target = null!;
        this.ReturnType = null!;
        this.receiver = null;
        this.ConformingType = null;
        this.DeclaringType = null;
        this.BasePath = null;
        this.ReceiverOperation = default;
        this.SetCaseReceiver(null, default);
        this.TupleOperator = false;
        this.PremiseReadsMark = false;
        this.FormsNoResult = false;
        this.RequirementContract = null;
        this.VirtualSlotType = null;
        this.VirtualBaseLookupType = null;
        this.VirtualImplementation = null;
        this.VirtualImplementingType = null;
        Array.Clear(this.typeArguments);
        Array.Clear(this.lengthArguments);
        Array.Clear(this.origins, 0, this.originCount);
        Array.Clear(this.inputOrigins, 0, this.inputOriginCount);
        Array.Clear(this.argumentOperations);
        Array.Clear(this.defaultArguments);
        this.originCount = 0;
        this.inputOriginCount = 0;
    }

    internal void Set(Binding binding, BindingSymbol target, BoundType result, Koto? receiver, ReadOnlySpan<int> mapping, ReadOnlySpan<BoundType?> typeArguments, BoundType? conformingType = null, BoundType? declaringType = null, ReadOnlySpan<BoundOrigin> origins = default, ReadOnlySpan<BoundOrigin> inputOrigins = default, ReadOnlySpan<BoundArgumentOperation> operations = default, BoundArgumentOperation receiverOperation = default, BoundMemberPath? basePath = null, ReadOnlySpan<BoundDefaultArgument> defaults = default, ReadOnlySpan<BoundLength?> lengthArguments = default)
    {
        this.Kind = KindOf(target);
        this.AdaptationSource = null;
        this.Target = target;
        this.ReturnType = result;
        this.receiver = receiver;
        this.ConformingType = conformingType;
        this.TupleOperator = false;
        this.PremiseReadsMark = false;
        this.FormsNoResult = false;
        this.RequirementContract = null;
        this.DeclaringType = declaringType;
        this.BasePath = basePath;
        this.ReceiverOperation = receiverOperation;
        this.SetCaseReceiver(null, default);
        this.SetOperations(operations);
        if (this.defaultArguments.Length != defaults.Length)
        {
            this.defaultArguments = defaults.IsEmpty ? [] : new BoundDefaultArgument[defaults.Length];
        }

        defaults.CopyTo(this.defaultArguments);
        this.SetCallOrigins(origins, inputOrigins);
        if (this.mapping.Length != mapping.Length)
        {
            this.mapping = new int[mapping.Length];
        }

        mapping.CopyTo(this.mapping);
        if (this.typeArguments.Length != typeArguments.Length)
        {
            this.typeArguments = new BoundType[typeArguments.Length];
            this.lengthArguments = new BoundLength?[typeArguments.Length];
        }

        // SPEC 8.13.3: the plan holds one length entry per slot, the selection key's form. The lengths are empty (the target has no
        // length slot) or one per slot of the Type arguments.
        System.Diagnostics.Debug.Assert(lengthArguments.IsEmpty || lengthArguments.Length == typeArguments.Length);
        typeArguments.CopyTo(this.typeArguments);
        Array.Clear(this.lengthArguments);
        lengthArguments.CopyTo(this.lengthArguments);
        if (target.Declaration is FunctionKoto { IsVirtual: true } original)
        {
            binding.SelectVirtualCall(this, original); // The virtual fields are read only for this kind.
        }
    }

    internal void SetValue(Koto callee, BoundType signature, ReadOnlySpan<BoundArgumentOperation> arguments, BoundType declaredSignature, in BoundArgumentOperation receiverOperation, SemanticsKind receiverKind)
    {
        this.Kind = CalleeKind.Value;
        this.receiver = callee;
        this.ReceiverOperation = receiverOperation;
        this.Signature = signature;
        this.DeclaredSignature = declaredSignature;
        this.ReturnType = signature.Components[1];
        this.ConformingType = null;
        this.ReceiverKind = receiverKind;
        this.SetCaseReceiver(null, default);
        this.SetOperations(arguments);
    }

    // The call's solution of its callee's call Origins (SPEC 15.6.4), a value call's of a Function Item too: its clauses that name one read it at Final.
    internal void SetCallOrigins(ReadOnlySpan<BoundOrigin> origins, ReadOnlySpan<BoundOrigin> inputOrigins)
    {
        if (this.origins.Length < origins.Length)
        {
            this.origins = new BoundOrigin[origins.Length];
        }
        else if (this.originCount > origins.Length)
        {
            Array.Clear(this.origins, origins.Length, this.originCount - origins.Length);
        }

        if (this.inputOrigins.Length < inputOrigins.Length)
        {
            this.inputOrigins = new BoundOrigin[inputOrigins.Length];
        }
        else if (this.inputOriginCount > inputOrigins.Length)
        {
            Array.Clear(this.inputOrigins, inputOrigins.Length, this.inputOriginCount - inputOrigins.Length);
        }

        this.originCount = origins.Length;
        this.inputOriginCount = inputOrigins.Length;
        origins.CopyTo(this.origins);
        inputOrigins.CopyTo(this.inputOrigins);
    }

    // A value call's by-case receiver (CaseDecider, SharedReceiver), written together by BindValueCall after SetValue, which resets them as
    // Set and Clear do: the storage is reused on a rebind, so a call rebound as a case-free or a named one keeps neither.
    internal void SetCaseReceiver(BoundType? decider, in BoundArgumentOperation shared)
    {
        this.CaseDecider = decider;
        this.SharedReceiver = shared;
    }

    private void SetOperations(ReadOnlySpan<BoundArgumentOperation> operations)
    {
        if (this.argumentOperations.Length != operations.Length)
        {
            this.argumentOperations = new BoundArgumentOperation[operations.Length];
        }

        operations.CopyTo(this.argumentOperations);
    }
}
