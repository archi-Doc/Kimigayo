// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Owns constructed Type interning and pure Type operations, among them a built-in Core's stored content (CoreContent), an Integer
// constant's one encoding (Normalize, DECISIONS BU-133), a safe reference's stored representation (IsStoredReference) and two Types'
// storage agreement with their Origins erased (StorageMatches), a function's parameter Types under a call (Signature, whose requirement
// receiver slot reads the dispatch view TyCtxt.Dispatch.cs's RequirementImplementation through ProjectedReceiver), and the lifetime of
// TyCtxt's views (ResetViews); substitutions are
// TyCtxt.Substitutions.cs's (a Type in a Semantics case, CaseType, beside the key of its reading, CasesOf), the raw-layer views TyCtxt.Raw.cs's, the values of the interpolation terms (SPEC 22.10.5's bounds and rule L's stack limit: FormatBound, StackBound, HintBound) TyCtxt.Formatting.cs's,
// and R4-M118's chain judgment of one Origin graph, a pure function family A5 and the declaration judge read (OriginChains),
// TyCtxt.OriginChains.cs's.
// Input: immutable Type shapes and the compilation's Binding, whose facts its members read. Output: canonical Types and derived views.
// Interned identity is equality, over two levels (PLAN G949 Stage 2 U4; Binding.PassPart.Levels): the library layer's frozen level, filled
// until the library's seal, and the compilation's, filled after it; values live with the compilation and survive warm rebinds. A
// compilation-level Type's id is above L (LibraryLayer.TypeCount), from which the numbering goes on. No instance or Item states a raw Origin on
// a pair slot's argument (SPEC 8.1.1): no value Type holds one (raw-c C1b) and no kept part marks one (raw-c C1d), so Intern binds none.
// Must not resolve source expressions or let consumers duplicate Type construction: every Type but BoundType's statics is made and
// numbered here (Intern, Parameter; the dense id, DECISIONS BU-220).

using System.Runtime.CompilerServices;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

/// <summary>The Type context of a compilation (<c>Compilation.Types</c>): it interns every constructed Type and every
/// substitution, so identity is equality for both, forms the Types the MIR builder needs and applies a substitution. It lives as
/// long as its Binding and its interning is never cleared, since it holds only immutable hash-consed values; a view of a pass's
/// contracts (Retains) is discarded with that pass.</summary>
internal sealed partial class TyCtxt(Binding binding, KimiLibrary library)
{
    // The compilation's level of the interned Types (PLAN G949 Stage 2 U4): the Types interned after the library's seal; the library's
    // are LibraryLayer.Types, found first (Intern).
    private readonly Dictionary<int, List<BoundType>> types = new();

    // The compilation's level of the layer selectors (Selector), by the abstract Type that each stands for.
    private readonly Dictionary<BoundType, BindingSymbol> selectors = new();

    // CasesOf's interned lists by content: one array per distinct restricted list for this TyCtxt's lifetime.
    private readonly Dictionary<PairCase[], PairCase[]> caseLists = new(CaseListComparer.Instance);

    // Unrested's answers by a Type holding a rested part: a function of interned Types, kept as long as the interning.
    private readonly Dictionary<BoundType, BoundType> unrested = new(ReferenceEqualityComparer.Instance);

    // DECISIONS BU-220: the last id this compilation gave a Type (Intern, Parameter), numbering on from the library's L once its layer is
    // sealed (U4), so every Type of the compilation's level has an id above L.
    private int typeCount = Math.Max(BoundType.StaticCount, library.Layer.TypeCount);

    /// <summary>Gets the last id this compilation gave a Type (Binding's freeze reads it as the library's L).</summary>
    internal int TypeCount => this.typeCount;

    /// <summary>Gets a value indicating whether an application <c>s/V</c> was ever interned here (Binding.LimitSplits' gate).</summary>
    internal bool HoldsApplication { get; private set; }

    /// <summary>Gets how often an edit has discarded the views' memos (<see cref="ResetViews"/>), for a memo of MIR's that holds as long as they do.</summary>
    internal int Edits { get; private set; }

    /// <summary>Gets the Types Unrested rebuilt past its memo (TypeDagScalingTest).</summary>
    internal int UnrestedWork { get; private set; }

    // CasesOf's scratch, before interning (caseLists).
    private PairCase[] caseScratch = [];

    // SPEC 3.1.2 (DECISIONS R4-M154, r2.2): the stored content of a built-in Core Type, whose layout is hidden, the one fact such a Type
    // publishes to retention's walks (Binding.Holdings, read for the positions and the sources alike): a `string`'s value holds its text's
    // bytes, elements of Type `u8`, by value, as a fixed array holds its elements; every other Core holds none (null). Never "holds any".
    internal static BoundType? CoreContent(BoundType type) => ReferenceEquals(type, BoundType.String) ? BoundType.Primitives["u8"] : null;

    // DECISIONS BU-133: an Integer constant's one encoding, its Type's N-bit payload sign-extended, also for an unsigned language Type,
    // which Binding writes (a literal's fit, a folded conversion) and MirValidator checks. Width 0 is for an integer or wrapping integer
    // Type whose instance decides its width (a proven-PrimitiveInteger parameter or projection, Wrapping<T> over one; SPEC 8.7.4), and
    // for no other widthless Type: it keeps the 128-bit payload, the widest instance's, whose low N bits are each instance's.
    internal static Int128 Normalize(Int128 bits, int width) => width is > 0 and <= 64
        ? (unchecked((long)bits) << (64 - width)) >> (64 - width) : bits;

    // A safe reference (BoundType.SafeReferent) whose referent has a stored reference representation: a struct, enum, fixed array, Tuple,
    // string or Unit; a borrowed Array or Slice, a reference to its handle storage (SPEC 4.5, 4.8.1; a Slice's elements keep their own
    // source Loan); a safe layer below; an object handle or borrow; a callable; an associated projection, a pair target or a Semantics
    // application, which stands for a complete Type like a parameter, each instance checking its substitution (SPEC 8.5, 8.1.1); a Scalar
    // or a raw pointer (Binding verifies Origin obligations; inferred initializer aliases use the same representation).
    internal static bool IsStoredReference(BoundType? type) => type?.SafeReferent is { } referent &&
        (AdtDef.IsStruct(referent) || AdtDef.IsEnum(referent) || ReferenceEquals(referent, BoundType.String) || ReferenceEquals(referent, BoundType.Unit) ||
            referent.SafeReferent is not null || referent.HandleMode is not null || referent.IsObjectBorrow ||
            referent.Kind is BoundTypeKind.FixedArray or BoundTypeKind.Tuple or BoundTypeKind.Array or BoundTypeKind.Dictionary or BoundTypeKind.Slice or BoundTypeKind.Closure or
                BoundTypeKind.Function or BoundTypeKind.FunctionItem or BoundTypeKind.Parameter or BoundTypeKind.AssociatedProjection or BoundTypeKind.TargetProjection or
                BoundTypeKind.SemanticsApplication ||
            referent.IsScalar || referent.IsPointer);

    // Physical agreement of a call's formal and actual Types: Kind, Symbol, Semantics, lengths and components. Origins are erased:
    // Binding and ownership analysis verified them, and lowering never distinguishes two storages by Origin (SPEC 21.3.1).
    internal static bool StorageMatches(BoundType? formal, BoundType? actual)
    {
        if (formal is null || actual is null)
        {
            return false;
        }

        if (ReferenceEquals(formal, actual))
        {
            return true;
        }

        // Primitive Types are singletons distinguished by name only, so two different instances never share storage.
        if (formal.Kind == BoundTypeKind.Primitive || formal.Kind != actual.Kind || formal.Symbol != actual.Symbol || formal.Semantics != actual.Semantics ||
            formal.Length != actual.Length || !ReferenceEquals(formal.LengthExpression, actual.LengthExpression) ||
            !formal.LengthArguments.AsSpan().SequenceEqual(actual.LengthArguments) || formal.Components.Count != actual.Components.Count)
        {
            return false;
        }

        for (var i = 0; i < formal.Components.Count; i++)
        {
            if (!StorageMatches(formal.Components[i], actual.Components[i]))
            {
                return false;
            }
        }

        return true;
    }

    // SPEC 13.5.5, 8.15.2: the pair binder whose Semantics case decides a Type's case Type at its outer layer (its SemanticsTarget, the
    // PairBinder.Target): the original `s/T`, an application `s/U` and an adaptation family `p@s` (Binding.TryAdaptationSelector); null for
    // any other Type. MIR's one binder fact: the Semantics-case views (MirCases.Binder, so a family's call input reserves, A3 E13 (4)),
    // the validator's PairAcquire and PairLayer checks (MirBody.ProjectedType), MirTypes.IsReference (an EndBorrow ends a family's
    // borrow; A5's Borrows rows count it). Layer's PairLayer is the original's and an application's, whose one direct
    // target a follow selects.
    internal static BindingSymbol? PairBinder(BoundType? type) => type is not null && Binding.TryAdaptationSelector(type, out _) ? type.Symbol : null;

    // SPEC 3.4.3, 13.5.5: the layer selection follows implicitly at a Type, a Deref of a reference or object handle or a PairLayer of a
    // pair layer, with the Type below it and, for a PairLayer, its pair binder (PairBinder's fact); Value, below which is the Type
    // itself, for any other Type.
    internal static HirPlaceKind Layer(BoundType? type, out BoundType? below, out BindingSymbol? binder)
    {
        binder = null;
        if (type is { Kind: BoundTypeKind.Semantics, Components: [var referent], Semantics: SemanticsKind.Ref or SemanticsKind.Uniq or SemanticsKind.Obj or SemanticsKind.Rc or SemanticsKind.Arc or SemanticsKind.ObjRef or SemanticsKind.ObjUniq })
        {
            below = referent;
            return HirPlaceKind.Deref;
        }

        if (Binding.TryPairLayer(type, out _, out var target))
        {
            (below, binder) = (target, PairBinder(type));
            return HirPlaceKind.PairLayer;
        }

        below = type;
        return HirPlaceKind.Value;
    }

    // The Type of the Place below a count of a Type's layers, as the builder follows them (HirPlace.Layers).
    internal static BoundType? Below(BoundType? type, int layers)
    {
        for (; layers > 0; layers--)
        {
            _ = Layer(type, out type, out _);
        }

        return type;
    }

    // SPEC 23.1: a Type as diagnostics spell it, which the MIR dump writes.
    internal static string Name(BoundType type) => Binding.DiagnosticTypeName(type);

    // SPEC 23.1: a length as diagnostics spell it, which the MIR dump writes.
    internal static string Name(BoundLength length) => Binding.DiagnosticLengthName(length);

    // SPEC 8.14, 13.5.3: the operation an explicit adaptation from a complete Type to a complete Type is, Binding's one selection, by which
    // the MIR's case views resolve a case adaptation.
    internal ConversionBinding Adaptation(BoundType source, BoundType target, bool shorthand)
        => ExplicitAdaptationPlan.Select(binding, source, target, out _, shorthand);

    // SPEC 8.2, 8.4: a Type in a definition's body as its premises make it (S for E under `E is S`, T.Element under `T.Element is i32`), as
    // Binding compares Types there: the one premising (Binding.CallableContractType), which Binding.OperandTerminal applies too.
    internal BoundType Premised(BindingSymbol definition, BoundType type)
        => binding.CallableContractType(type, binding.ConstraintScope(definition.Declaration));

    // SPEC 7.3, 6.3.2: a function's parameter Type at a slot as it declares it (an accessor's self and value included), or at -1 the Type
    // its call gives (a constructor's: its object), under a call's substitution, by the substitution alone (Apply: its storage unread);
    // null past its parameters or where the substitution does not form it; a requirement's receiver whose witness is inherited, its
    // witness's (ProjectedReceiver). The MIR validator checks calls and bodies by it; the MIR builder, code generation and the instance
    // collector's property-witness agreement read it.
    internal BoundType? Signature(BindingSymbol function, Subst? subst, int slot, out int count)
    {
        var declaration = (FunctionKoto)function.Declaration;
        count = declaration.Parameters.Count;
        var type = slot >= count ? null : slot >= 0 ? CallPlan.Parameter(binding, function, slot)!.Type : declaration.IsConstructor ? AdtDef.ReceiverType(binding, declaration) : function.Type;
        if (type is null || subst is null)
        {
            return type;
        }

        return slot >= 0 && slot == function.ReceiverIndex && this.ProjectedReceiver(function, subst) is { } projected ? projected : this.Apply(type, subst).Type;
    }

    // SPEC 8.6.2, 9.6.1: a requirement call on a Self with no abstract part makes its witness's call (RequirementImplementation), so where
    // the witness is inherited (its BasePath) its receiver is a shared borrow of the base that declares it, of the requirement receiver's
    // Origin (the core's Refused leaves only a `ref` receiver there): Signature's receiver slot, and the Type a default copy's receiver is
    // projected to (MirBuilder.Inline), as Binding's ProjectReceiver projects a selected call's; null for any other call.
    internal BoundType? ProjectedReceiver(BindingSymbol function, Subst subst)
    {
        if (function.ReceiverIndex < 0 || this.RequirementImplementation(function, subst) is not { BasePath: not null, Subst.Declaring: { } declaring })
        {
            return null;
        }

        return CallPlan.Parameter(binding, function, function.ReceiverIndex)?.Type is { } declared && this.Apply(declared, subst).Type is { } receiver
            ? this.Reference(SemanticsKind.Ref, declaring, receiver.Origin) : null;
    }

    // SPEC 15.6.4, 5.2.1 Calls, 8.2.3 (PLAN G823): a called function's parameter key: the root key of `input` (the slot's instantiated Type
    // as the caller reads it) on the path of the Type the function's declaration writes at `slot` (Signature without the substitution), so
    // that OwnLayers there, and at every key it gives past it, marks as Hidden each part whose declared
    // counterpart, in the function's view (its identity classes at every part, Binding.TypeIdentity), is an abstract Type of the function's
    // own declaration (a Type parameter, or a pair target or projection rooted at one). Shown: a part an identity premise gives a form
    // (`S.Item is raw/u8` inside `HA<S>`), an enclosing Type's parameter, which the receiver's instance completes (DECISIONS BU-50); a Type
    // the declaration and the input write with different constructors ends the path there, shown (named limit: a pair layer's owner case,
    // `s/U` read as U itself). Must not decide what a hidden layer reaches (A5's).
    internal PlaceKey ParameterKey(BindingSymbol function, int slot, BoundType input)
        => PlaceKey.Root(input) with { Signature = this.Signature(function, null, slot, out _) };

    // SPEC 15.8.2, 7.7.3 (DECISIONS R4-M148; PLAN G941): a Closure call's receiver key: the root key of its contract's call receiver input
    // (input 0, HasReceiverInput) as Retains forms it, `R{ρ}/Env` (Binding.ClosureReceiver over ClosureReceiverIn; Env by value under
    // `owner/Self`), so that OwnLayers at the key past its borrow lists the environment bindings; a Callable-bounded value's, its own
    // (BoundedReceiver).
    // `callee` has that input (MirBorrows' Receiver); a callee without it is a broken contract (InternalInvariant_Kd).
    internal PlaceKey ReceiverKey(BoundType callee)
        => Closure(callee) is { } closure
            ? PlaceKey.Root(binding.ClosureReceiver((FunctionKoto)closure.Symbol!.Declaration!, this.ClosureReceiverIn(closure), closure))
            : PlaceKey.Root(this.BoundedReceiver(callee) ?? throw new InvalidOperationException($"{Binding.DiagnosticTypeName(callee)} has no call receiver input (InternalInvariant)."));

    // SPEC 16.3.1, 15.6.4 (DECISIONS BU-47): a destruction's receiver key, the root key of its destruction receiver (DestructionReceiver:
    // `uniq/P` without an Origin, its retention's input 0); nothing there is Hidden. A function of the part.
    internal PlaceKey DestructionReceiverKey(BoundType part) => PlaceKey.Root(this.DestructionReceiver(part));

    // SPEC 16.3.3 (DECISIONS R4-M52, BU-47, BU-297): an erased destruction's receiver key, DestructionReceiverKey marked with its part
    // (PlaceKey.ErasedPart): OwnLayers past its borrow lists P first, one Abstract part, Kept Erase(P). Allocates nothing warm.
    internal PlaceKey ErasedReceiverKey(BoundType part) => this.DestructionReceiverKey(part) with { ErasedPart = part };

    // SPEC 8.15: the complete Type a Type takes in one Semantics case (Binding.CaseType): each pair layer of a binder the cases name the
    // Type of its Semantics over its direct target, other Types' components mapped by the case, a Struct's or Enum's pair-slot component
    // kept as formed; the MIR's case views give every Type by it.
    internal BoundType CaseType(BoundType type, ReadOnlySpan<PairCase> cases) => binding.CaseType(type, cases);

    // SPEC 8.15.2 (DECISIONS R4-M246, R4-M140, R7-M208): the key of a reading in a view, the view's cases of the pair binders the
    // reading depends on, in that order, binders the view does not resolve left out: those `type` mentions (BoundType.PairLayerBinders),
    // or, for a Type containing a nested definition (BoundType.ContainsNested, BU-222), every binder of the view, since its parts are
    // read as the nested body sees them (ClosureEnvironment, R4-M148), which may name any binder of its frame. Interned for this
    // TyCtxt's lifetime, so two results are equal exactly when they are the same array; [] (the shared empty array) for a Type without
    // a pair layer or nested definition, or an empty view. A memo over a case Type keys `(Type, CasesOf(Type, view))` by reference; the
    // array is never a Type, so nothing prepares, substitutes or reads it as one. No allocation on a hit or a miss after a list's first
    // occurrence. Permanent: the canonical key.
    internal PairCase[] CasesOf(BoundType type, ReadOnlySpan<PairCase> cases)
        => cases.IsEmpty || !(type.ContainsPairLayer || type.ContainsNested) ? [] : this.InternCases(this.Restrict(type, cases, 0));

    // The same key over a Value call (Retains' `held`): the binders the callee and its signature read, each once, the callee's first
    // (a callee containing a nested definition, BU-222: the whole view), so one case's answer never serves another.
    internal PairCase[] CasesOf(BoundType callee, BoundType signature, ReadOnlySpan<PairCase> cases)
        => cases.IsEmpty ? [] : this.InternCases(this.Restrict(signature, cases, this.Restrict(callee, cases, 0)));

    // The same key over a call's substitution (Retains): the binders its Self, declaring Type and Types read, each once; a call's
    // instance reads every view binder through them, so two calls with the same Subst and key read the same instance Types.
    internal PairCase[] CasesOf(Subst call, ReadOnlySpan<PairCase> cases)
    {
        if (cases.IsEmpty)
        {
            return [];
        }

        var count = this.Restrict(call.Declaring, cases, this.Restrict(call.Self, cases, 0));
        foreach (var type in call.Types)
        {
            count = this.Restrict(type, cases, count);
        }

        return this.InternCases(count);
    }

    // The same key over a Place key (A5's key path, MirBorrows.Key): the binders its Type, Written and Holder read.
    internal PairCase[] CasesOf(in PlaceKey key, ReadOnlySpan<PairCase> cases)
        => cases.IsEmpty ? [] : this.InternCases(this.Restrict(key.Holder, cases, this.Restrict(key.Written, cases, this.Restrict(key.Type, cases, 0))));

    // A Type parameter's own Type, which no interning shares: a generic parameter's whole Type and a pair parameter's target
    // projection (Binding.Indexing), a Contract's Self (Binding.ContractSelfType), a made selector's target projection (Selector); each is
    // made once and kept on its symbol.
    internal BoundType Parameter(string name, BoundTypeKind kind, BindingSymbol symbol) => new(++this.typeCount, name, kind, symbol);

    // A Type by its parts, one instance per parts. `origin` is the layer's stated Origin, whose role the Semantics decides: a raw layer's raw
    // Origin (BoundType.RawOrigin; Pointer and Rebuild write it), any other layer's Origin (DECISIONS BU-24).
    internal BoundType Intern(BoundTypeKind kind, BindingSymbol? symbol, SemanticsKind semantics, ReadOnlySpan<BoundType> components, long length = 0, BoundOrigin? origin = null, ReadOnlySpan<BoundOrigin> originArguments = default, BoundLength? lengthExpression = null, Subst? instanceContext = null, ReadOnlySpan<BoundLength?> lengthArguments = default, Koto? binder = null, Koto? rest = null)
    {
        // SPEC 8.10: a Function Type keeps its per-call binder only while it quantifies one of its direct inputs, so equal Types
        // intern to one instance whichever path formed them.
        if (binder is not null && !(kind == BoundTypeKind.Function && components.Length == 2 && QuantifiesInput(components[0], binder)))
        {
            binder = null;
        }

        this.HoldsApplication |= kind == BoundTypeKind.SemanticsApplication;
        if (kind == BoundTypeKind.SemanticsAdaptation && components.Length > 0)
        {
            var same = true;
            for (var i = 1; i < components.Length; i++)
            {
                same &= ReferenceEquals(components[0], components[i]);
            }

            if (same)
            {
                return components[0];
            }
        }

        // SPEC 3.1.3, 22.1: the Kimi declaration `Never` is the compiler-intrinsic uninhabited Type, never represented as the
        // declared struct: every written form that lookup resolves to the declaration forms this one instance.
        if (symbol?.LibraryDeclaration == KimiDeclarationId.Never)
        {
            return BoundType.Never;
        }

        // SPEC 3.1.1: Wrapping<T> over an integer Type is the interned wrapping Scalar of that Type, identified by Core
        // and never represented as the declared struct; over a Type parameter it stays constructed until substitution.
        if (symbol?.LibraryDeclaration == KimiDeclarationId.Wrapping && components.Length == 1 && components[0].IsInteger &&
            semantics == SemanticsKind.Owner && origin is null && originArguments.Length == 0)
        {
            return BoundType.WrappingOf(components[0]);
        }

        // SPEC 4.5: Array<T> is the compiler-managed owning dynamic sequence behind the library declaration.
        if (kind == BoundTypeKind.Array || (symbol is not null && ReferenceEquals(symbol.Declaration, library.DynamicArray.Declaration)))
        {
            kind = BoundTypeKind.Array;
            symbol = HirTables.Symbol(library.DynamicArray.Declaration) ?? library.DynamicArray;
        }

        if (symbol?.LibraryDeclaration == KimiDeclarationId.Dictionary)
        {
            kind = BoundTypeKind.Dictionary;
        }

        if (kind == BoundTypeKind.Slice || (symbol is not null && ReferenceEquals(symbol.Declaration, library.Slice.Declaration)))
        {
            kind = BoundTypeKind.Slice;
            symbol = HirTables.Symbol(library.Slice.Declaration) ?? library.Slice;
            if (originArguments.Length == 1)
            {
                origin ??= originArguments[0];
                originArguments = default;
            }
        }

        var hash = default(HashCode);
        hash.Add(kind);
        hash.Add(instanceContext is null ? 0 : RuntimeHelpers.GetHashCode(instanceContext));
        hash.Add(binder is null ? 0 : RuntimeHelpers.GetHashCode(binder));
        hash.Add(rest is null ? 0 : RuntimeHelpers.GetHashCode(rest));
        hash.Add(symbol is null ? 0 : RuntimeHelpers.GetHashCode(symbol));
        hash.Add(semantics);
        hash.Add(length);
        hash.Add(lengthExpression is null ? 0 : RuntimeHelpers.GetHashCode(lengthExpression));
        foreach (var argument in lengthArguments)
        {
            hash.Add(argument is null ? 0 : RuntimeHelpers.GetHashCode(argument));
        }

        hash.Add(origin is null ? 0 : RuntimeHelpers.GetHashCode(origin));
        for (var i = 0; i < originArguments.Length; i++)
        {
            hash.Add(RuntimeHelpers.GetHashCode(originArguments[i]));
        }

        for (var i = 0; i < components.Length; i++)
        {
            hash.Add(RuntimeHelpers.GetHashCode(components[i]));
        }

        // The one find over the two levels (Binding.PassPart.Levels; PLAN G949 Stage 2 U4): content in no level is inserted at the open
        // one, so equal content is one Type in both levels.
        var key = hash.ToHashCode();
        var levels = Binding.PassPart.Interned(library, library.Layer.Types, this.types);
        foreach (var level in levels)
        {
            if (!level.TryGetValue(key, out var bucket))
            {
                continue;
            }

            for (var i = 0; i < bucket.Count; i++)
            {
                var type = bucket[i];
                if (type.Kind != kind || type.Symbol != symbol || !ReferenceEquals(type.InstanceContext, instanceContext) || !ReferenceEquals(type.Binder, binder) || !ReferenceEquals(type.Rest, rest) || type.Semantics != semantics || type.Length != length || !ReferenceEquals(type.LengthExpression, lengthExpression) || !lengthArguments.SequenceEqual(type.LengthArguments) || type.Components.Count != components.Length || !ReferenceEquals(type.Origin ?? type.RawOrigin, origin) || type.OriginArguments.Count != originArguments.Length)
                {
                    continue;
                }

                var equal = true;
                for (var j = 0; j < components.Length; j++)
                {
                    equal &= ReferenceEquals(type.Components[j], components[j]);
                }

                for (var j = 0; j < originArguments.Length; j++)
                {
                    equal &= ReferenceEquals(type.OriginArguments[j], originArguments[j]);
                }

                if (equal)
                {
                    return type;
                }
            }
        }

        // R7-P7b-3: a Closure's or Item's own frame (OwnFrame) before the open level is read, since SelfType may intern D's own Type.
        var frame = this.OwnFrame(kind, symbol, instanceContext);
        var open = levels.Open;
        if (!open.TryGetValue(key, out var into))
        {
            open.Add(key, into = new(1));
        }

        var created = new BoundType(++this.typeCount, symbol?.Name ?? kind.ToString(), kind, symbol, semantics, components.ToArray(), length, origin, originArguments.ToArray(), lengthExpression, lengthArguments.ToArray(), instanceContext, binder, frame, rest);
        into.Add(created);
        return created;

        static bool QuantifiesInput(BoundType inputs, Koto binder)
        {
            for (var i = 0; i < inputs.Components.Count; i++)
            {
                if (inputs.Components[i].Origin is { Kind: OriginKind.Input, Occurrence: null } origin && ReferenceEquals(origin.Binder, binder) && origin.Slot == i)
                {
                    return true;
                }
            }

            return false;
        }
    }

    // SPEC 3.4: the reference of a Semantics kind (ref, uniq, objref, objuniq) to a referent; a null Origin is the ownership analysis's to infer.
    internal BoundType Reference(SemanticsKind semantics, BoundType referent, BoundOrigin? origin = null) => this.Intern(BoundTypeKind.Semantics, null, semantics, [referent], origin: origin);

    // SPEC 5.2, 5.7: the raw pointer to a pointee, stating `rawOrigin` (null: unstated).
    internal BoundType Pointer(BoundType referent, BoundOrigin? rawOrigin = null)
        => this.Intern(BoundTypeKind.Semantics, null, SemanticsKind.Raw, [referent], origin: rawOrigin);

    // SPEC 8.1.1, 8.1.2: the binding a pair slot holds for a Type argument, which the slot's original `s/T` denotes and from which `s/U`
    // is formed: a raw layer states no Origin in a pair (`raw{o}/T` fits by dropping it); any other argument is itself, its
    // components' Origins kept.
    internal BoundType PairBinding(BoundType whole)
        => whole is { IsPointer: true, RawOrigin: not null } ? this.Pointer(whole.Components[0]) : whole;

    // SPEC 8.1.2, 8.2.3 (PLAN G886): the selector of an abstract binding `whole`, the symbol that every layer formed under it names: a pair
    // layer's own Symbol (its pair, or the selector that it names already); an abstract Type's is made here, one per Type over both levels.
    // It has a pair binder's shape: WholeType is the Type, Type its direct target; it has no slot, since what binds the Type binds it.
    // The Type is taken without its Origins: an occurrence's annotation is its own slot's (AnnotatedOriginal), and no Origin decides an outer
    // Semantics, so the layers over `T.Lent{a}` and `T.Lent{b}`, which copy neither, share a head.
    internal BindingSymbol Selector(BoundType whole)
    {
        if (whole.IsPairLayer)
        {
            return whole.Symbol!;
        }

        whole = this.Unrested(whole);
        var selected = whole.Kind == BoundTypeKind.Parameter ? whole.Symbol!.WholeType! : whole.Kind == BoundTypeKind.TargetProjection ? whole.Symbol!.Type! : this.Erase(whole);
        var root = selected.AtomRoot?.Symbol!.Root;
        var levels = Binding.PassPart.Interned(library, library.Layer.Selectors, this.selectors);
        if (Binding.PassPart.Find(levels, selected, out var selector) is null)
        {
            selector = new(selected.Name, BindingSymbolKind.TypeParameter, root?.Declaration ?? selected.Symbol!.Scope.Owner!, (root ?? selected.Symbol!).Scope)
            {
                Selected = selected,
                SelfOf = selected.Kind == BoundTypeKind.Parameter ? root!.SelfOf : null,
                Slot = -1,
                WholeType = selected,
            };
            selector.Type = this.Parameter(selected.Name, BoundTypeKind.TargetProjection, selector);
            levels.Open.Add(selected, selector);
        }

        return selector!;
    }

    // SPEC 8.1.1: the direct target of an abstract binding, its selector's. An instance can make the binding an owner Type, its own target, so a
    // target holds the Origins that the binding holds below its outer slot (`T.Lent{a}`; BoundType.Targeted), of which the selector names none.
    internal BoundType TargetOf(BoundType whole)
    {
        whole = this.Unrested(whole);
        var selector = this.Selector(whole);
        whole = whole.Origin is null ? whole : this.Rebuild(whole, (BoundType[])whole.Components, null, (BoundOrigin[])whole.OriginArguments);
        return whole.CarriesAnyOrigin ? this.Intern(BoundTypeKind.TargetProjection, selector, SemanticsKind.Owner, [whole]) : selector.Type!;
    }

    // The same Type with these components, Origin and Origin arguments, every other part kept, a raw layer's Origin included: the one form
    // of a rebuild that keeps a Type's shape (DECISIONS BU-24). A raw layer takes no `origin` (its role's getter gives none).
    internal BoundType Rebuild(BoundType type, ReadOnlySpan<BoundType> components, BoundOrigin? origin, ReadOnlySpan<BoundOrigin> originArguments)
        => this.Intern(
            type.Kind,
            type.Symbol,
            type.Semantics,
            components,
            type.Length,
            origin ?? type.RawOrigin,
            originArguments,
            type.LengthExpression,
            type.InstanceContext,
            type.LengthArguments,
            type.Binder,
            type.Rest);

    internal BoundType Tuple(ReadOnlySpan<BoundType> elements) => this.Intern(BoundTypeKind.Tuple, null, SemanticsKind.Owner, elements);

    // DECISIONS BU-240 (temporary with BoundTypeKind.Open): the canonical case's Type `formed` marked open, with its outer Semantics and
    // Origin (a raw layer's stays in the formed Type alone), so a Function Type whose input it is keeps its per-call binder.
    internal BoundType Open(BoundType formed) => this.Intern(BoundTypeKind.Open, null, formed.Semantics, [formed], origin: formed.Origin);

    // PLAN G924 AF-3b v3-A (Binding.OpenSlots): the open atom of Type slot `slot` of the candidate at owner level `level`, one per pair.
    internal BoundType OpenSlot(BindingSymbol slot, int level) => this.Intern(BoundTypeKind.OpenSlot, slot, SemanticsKind.Owner, [], level);

    // SPEC 8.2.3, 8.3.3 Limits (the owner's O-690 (a); DECISIONS R7-M275): the rested form of `projection`, unresolved on the record
    // `rest` (BoundTypeKind.RestedProjection), one per pair. Its one caller is Binding.ContractTypeCore, at the point its query leaves the
    // projection resting; never formed from source. The projection is taken as published (Unrested), an argument of it that rests included, so a form holds none.
    internal BoundType Rested(BoundType projection, Koto rest) => this.Intern(BoundTypeKind.RestedProjection, projection.Symbol, SemanticsKind.Owner, [this.Unrested(projection)], rest: rest);

    // SPEC 8.2.3, 23.1.2 (the owner's O-690 (a); DECISIONS R7-M275): `type` as it is published, each rested projection in it replaced by
    // the projection it stands for (its one component, which is never a form), `type` itself where it holds none (ContainsRested, O(1)).
    // A rested projection lives only between ContractType's answer and that query's consumer: its four publishers read it through here
    // (Binding's NormalizedProjection, the node publisher BindNode, ResolveAssociated's kept evidence and InstantiatedContract), as the owned
    // atom is (Binding.OwnedOrigin), and the HIR publisher's Broken check is the one validator that no published Type holds one.
    // Each Type holding a rested part is rebuilt once (unrested, counted by UnrestedWork), so a DAG is walked once per distinct part.
    internal BoundType Unrested(BoundType type)
    {
        if (!type.ContainsRested)
        {
            return type;
        }

        if (type.Kind == BoundTypeKind.RestedProjection)
        {
            return type.Components[0];
        }

        if (this.unrested.TryGetValue(type, out var bare))
        {
            return bare;
        }

        this.UnrestedWork++;
        var components = new BoundType[type.Components.Count];
        for (var i = 0; i < components.Length; i++)
        {
            components[i] = this.Unrested(type.Components[i]);
        }

        bare = this.Rebuild(type, components, type.Origin, (BoundOrigin[])type.OriginArguments);
        this.unrested[type] = bare;
        return bare;
    }

    // PLAN G924 AF-3b v3-A (Binding.OpenSlots): the length atom of length slot `slot` of the candidate at owner level `level`.
    internal BoundLength OpenSlotLength(BindingSymbol slot, int level) => binding.InternLength(LengthOperation.OpenSlot, level, openSlot: slot);

    // SPEC 22.10.5 and rule L (StackLimit): the interpolation-bound term of a direct interpolation with these value Types
    // (a Tuple) and literal bytes, its stack region's size: the constant StackBound decides, else the term (Term), which a
    // substitution folds again (Refold). R8-W2 a2's builder forms it.
    internal BoundLength InterpolationBound(BoundType values, long literal) => this.Term(LengthOperation.InterpolationBound, values, literal);

    // SPEC 22.10.5 (R8-W2 c2t): the interpolation-hint term of an owning interpolation's write position with the later value Types (a
    // Tuple) and the later literal bytes, the bytes its adapter's later writes may still reserve: the constant HintBound
    // decides, else the term (Term), which a substitution folds again (Refold). R8-W2 c2b's builder forms it; until then nothing does.
    // Both terms' dominance (PLAN G651 U2c): their Values Tuple is exactly as high as the ref/V each written value passes to its write
    // (BU-71), and that ref/V is formed first, so no instance of a term passes IMPL A.4's height where its values' did not: a default's
    // copy forms every non-Arg local, the write's borrow among them, before its Length constants (MirBuilder.Instantiates' loop order),
    // and the instance collector forms an item's locals before code generation reads a length (InstanceCollector.LengthOf). Both read
    // the term bare (TyCtxt.InstanceLength, no formation); were it broken the outcome is loud with no further code: after the run the
    // copy's refusal marks the omitting call (TypeHeightLimit_Kd) and its null makes the copy Incomplete, InternalInvariant_Kd there in a
    // complete compilation; code generation meets G651 U2b's no-owner throw (R13.1) or LengthConstant's InternalInvariant_Kd.
    internal BoundLength InterpolationHint(BoundType values, long literal) => this.Term(LengthOperation.InterpolationHint, values, literal);

    // An interpolation term over its value Types' image, as a substitution or an instance makes them (Binding.SubstituteLength,
    // Binding.InstanceLength): the term of its own operation and literal bytes, folded again.
    internal BoundLength Refold(BoundLength term, BoundType values) => this.Term(term.Operation, values, term.Value);

    // SPEC 4.4.1: a length slot's term, the value its Name reads (MirConstKind.Length), as Binding binds the slot in a length.
    internal BoundLength SlotLength(BindingSymbol slot) => binding.InternLength(LengthOperation.Parameter, parameter: slot);

    // R4-M51: every view's memos, which hold across passes with no edit (retentions, instance classes, requirement targets, Copy facts),
    // discarded together at an edit (Binding.Invalidate; DECISIONS R5-M61, BU-88).
    internal void ResetViews()
    {
        this.Edits++;
        this.ResetRetentions();
        this.ResetInstances();
        this.ResetDispatch();
        this.copies.Clear();
        this.topLevelCopies = null;
        this.copied.Clear();
    }

    // The one fold and interning of an interpolation term: the constant its operation's formatting rule (TyCtxt.Formatting.cs) gives,
    // else the term over the erased value Types (so Erase keeps it, keyed by them). Only the two term rows carry value Types.
    private BoundLength Term(LengthOperation operation, BoundType values, long literal)
    {
        var folded = operation switch
        {
            LengthOperation.InterpolationBound => StackBound(values, literal),
            LengthOperation.InterpolationHint => HintBound(values, literal),
            _ => throw new ArgumentOutOfRangeException(nameof(operation)),
        };
        return folded >= 0 ? binding.InternLength(LengthOperation.Constant, folded) : binding.InternLength(operation, literal, values: this.Erase(values));
    }

    // Appends to caseScratch's first `count` entries the view's case of each binder `type` reads that the view resolves and the list
    // does not hold yet; the new count. A Type containing a nested definition (BoundType.ContainsNested, DECISIONS BU-222) reads every
    // binder of the view: its Closure parts' environments and nested Items' inherited arguments are read as the body sees them
    // (ClosureEnvironment, R4-M148), which may name any binder of its frame (DECISIONS R7-M208). Any other Type reads the binders it
    // mentions (PairLayerBinders).
    private int Restrict(BoundType? type, ReadOnlySpan<PairCase> cases, int count)
    {
        var nested = type is { ContainsNested: true };
        var mentioned = type is null || nested ? [] : type.PairLayerBinders;
        for (var i = 0; i < (nested ? cases.Length : mentioned.Length); i++)
        {
            var binder = nested ? cases[i].Target : mentioned[i];
            if (PairCase.Of(cases, binder) is { } at && PairCase.Of(this.caseScratch.AsSpan(0, count), binder) is null)
            {
                if (count == this.caseScratch.Length)
                {
                    Array.Resize(ref this.caseScratch, Math.Max(4, count * 2));
                }

                this.caseScratch[count++] = at;
            }
        }

        return count;
    }

    // caseScratch's first `count` entries as the interned list (caseLists).
    private PairCase[] InternCases(int count)
    {
        if (count == 0)
        {
            return [];
        }

        var lookup = this.caseLists.GetAlternateLookup<ReadOnlySpan<PairCase>>();
        if (lookup.TryGetValue(this.caseScratch.AsSpan(0, count), out var known))
        {
            return known;
        }

        var list = this.caseScratch.AsSpan(0, count).ToArray();
        this.caseLists.Add(list, list);
        return list;
    }

    // CasesOf's content comparer: the same binders, by reference, with the same Semantics and target, in order; a span looks up without a copy.
    private sealed class CaseListComparer : IEqualityComparer<PairCase[]>, IAlternateEqualityComparer<ReadOnlySpan<PairCase>, PairCase[]>
    {
        internal static readonly CaseListComparer Instance = new();

        public bool Equals(PairCase[]? x, PairCase[]? y) => x is not null && y is not null && Same(x, y);

        public int GetHashCode(PairCase[] obj) => Hash(obj);

        public bool Equals(ReadOnlySpan<PairCase> alternate, PairCase[] other) => Same(alternate, other);

        public int GetHashCode(ReadOnlySpan<PairCase> alternate) => Hash(alternate);

        public PairCase[] Create(ReadOnlySpan<PairCase> alternate) => alternate.ToArray();

        private static bool Same(ReadOnlySpan<PairCase> x, ReadOnlySpan<PairCase> y) => x.SequenceEqual(y);

        private static int Hash(ReadOnlySpan<PairCase> list)
        {
            var hash = default(HashCode);
            foreach (var entry in list)
            {
                hash.Add(RuntimeHelpers.GetHashCode(entry.Target));
                hash.Add(entry.Semantics);
            }

            return hash.ToHashCode();
        }
    }
}
