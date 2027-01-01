// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

#pragma warning disable SA1402 // The walk's visitor belongs to the Type facts.

using SemanticsKind = Kimi.Compiler.Parsing.SemanticsKind;

namespace Kimi.Compiler.Mir;

/// <summary>What the destruction walk of a Type reports (<see cref="MirTypes.Destruction"/>).</summary>
internal interface IMirDestruction
{
    /// <summary>Whether the walk enters a Type it meets within its depth bound: by interned identity, so a repeating recursive Type ends
    /// where it repeats and a Type several parts share is walked once per shallower meeting (<see cref="MirDepths"/>; DECISIONS R4-M58,
    /// R4-M153's revision 3).</summary>
    /// <param name="type">The Type.</param>
    /// <param name="depth">The depth the walk meets it at.</param>
    /// <returns>Whether the walk enters it.</returns>
    bool First(BoundType type, int depth);

    /// <summary>A part of the destroyed value whose destruction runs or releases something.</summary>
    /// <param name="type">The part's Type.</param>
    /// <param name="depth">The part's depth in the walk, from which a walk of what the part owns goes on (a Sealed handle's payload).</param>
    /// <returns>Whether the walk stops.</returns>
    bool Visit(BoundType type, int depth);

    /// <summary>A part past the walk's depth bound, whose destruction the walk does not follow: the walk's own outcome, which a check
    /// resting on it records as OwnershipDepthLimit_Kd (DECISIONS R4-M153).</summary>
    /// <param name="type">The part's Type.</param>
    /// <returns>Whether the walk stops.</returns>
    bool Deep(BoundType type);
}

// The destruction walk and the facts over it: whether a value's destruction needs anything (MayNeedDrop), and whether its destruction may
// observe what it holds; and the order of a level's parts (LevelCount, LevelPart), SPEC 16.3.2's one statement.
internal static partial class MirTypes
{
    /// <summary>Gets whether a value of a Type may own what its destruction releases (SPEC 16.3), the one rule by which the builder drops
    /// an old value: its <see cref="Destruction"/> reports a part within the bound (an abstract part too: its instance decides), or a
    /// Type met past the bound is never entered within it (<see cref="MirDepths"/>, DECISIONS R4-M153), so what that part destroys is
    /// undecided and the value is dropped (fail-closed).</summary>
    /// <param name="types">The Type context, whose instances' stored Types the walk reads.</param>
    /// <param name="type">The Type.</param>
    /// <param name="cases">The view's cases, in which each entered Type is read (`[]` for a closed or stated Type).</param>
    /// <param name="entered">Scratch for the depth each Type was entered at (<see cref="MirDepths"/>), cleared first.</param>
    /// <returns>Whether drop elaboration has to consider the value.</returns>
    internal static bool MayNeedDrop(TyCtxt types, BoundType? type, ReadOnlySpan<PairCase> cases, Dictionary<BoundType, byte> entered)
    {
        entered.Clear();
        var any = new AnyPart(entered);
        return Destruction(types, type, cases, ref any) || MirDepths.StaysPast(entered);
    }

    /// <summary>Gets whether shutdown passes over a static slot of a Type (SPEC 22.4.3): its OwnedOrigins are empty (<see cref="TyCtxt.OwnsOrigin"/>,
    /// SPEC 15.2.3) and it holds plain values alone (<see cref="HoldsPlain"/>). Not <see cref="MayNeedDrop"/>: a raw pointer, a stored borrow and
    /// `[0 of string]` destroy nothing, yet shutdown finishes them.</summary>
    /// <param name="types">The Type context, whose instances' stored Types the walk reads.</param>
    /// <param name="type">The Type, closed; null for a Field Binding did not substitute, a dependent of its rejection.</param>
    /// <param name="entered">The Types met, cleared by the caller.</param>
    /// <returns>Whether shutdown passes over the slot.</returns>
    internal static bool PassesOver(TyCtxt types, BoundType? type, Dictionary<BoundType, byte> entered)
        => HoldsPlain(types, type, entered) && (type is null || type.IsScalar || !types.OwnsOrigin(type));

    /// <summary>Gets what destroying a value of a Type may observe of the Origins and Loans it holds (SPEC 15.6.6, 16.3.3), as the walks'
    /// answer (<see cref="MirOutcome"/>): its <see cref="Destruction"/> reaches a struct that declares a drop, which observes all it reaches
    /// (a library Type's observes what destroying its Type arguments does, SPEC 4.9.6), a Function value, whose destruction is unknown, or
    /// an owning handle whose payload is not proven Sealed, or is and observes, since any rc or arc release may be final (decided, where
    /// the walk stops); an abstract part not proven Copy, whose instance decides (Limit, DECISIONS R4-M147); and a part past the walk's
    /// bound (Deep, DECISIONS R4-M153). The answer is the Join of its parts' (the walk goes on past Limit and Deep), so it is the same in
    /// every order of the parts: decided whatever an unknown part is, and Limit beside a part past the bound. A payload is walked below its
    /// handle: a recursive Type ends, exactly where it repeats and at the walk's bound where it grows.</summary>
    /// <param name="type">The Type.</param>
    /// <param name="cases">The view's cases, in which each entered Type is read.</param>
    /// <param name="types">The Type context, whose Copy and Sealed proofs Binding publishes.</param>
    /// <param name="definition">The definition whose premises prove Copy and Sealed.</param>
    /// <param name="entered">Scratch for the depth each Type was entered at (<see cref="MirDepths"/>), cleared first.</param>
    /// <returns>What the destruction may observe.</returns>
    internal static MirOutcome Observation(
        BoundType? type, ReadOnlySpan<PairCase> cases, TyCtxt types, BindingSymbol? definition, Dictionary<BoundType, byte> entered)
    {
        entered.Clear();
        var observer = new Observer(types, definition, entered, cases);
        Destruction(types, type, cases, ref observer);
        return observer.Answer;
    }

    /// <summary>Walks what destroying a value of a Type does (SPEC 16.3), the one walk of its inline storage that drop elaboration and the
    /// effect summaries share. It reports each part that runs or releases something: an abstract Type (its instance decides), an owning
    /// handle, a Function value (its environment), a string, an Array or a Dictionary, a struct that declares a drop (whose destructor body
    /// alone destroys its parts, R4-M6b), and as Deep a part past depth 32 (Bound); it walks on into the components
    /// of a Tuple, fixed array, Closure, Array or Dictionary, a struct's Fields and base and an enum's Case payloads (<see cref="Parts"/>: a
    /// fixed array of constant length 0 has none, SPEC 4.1, so it destroys nothing whatever its element is), and past a library Type's
    /// `drop` into its Type arguments (<see cref="LibraryDrop"/>); a Field or Case Binding
    /// did not substitute (null; <see cref="AdtDef.CaseTypes"/>) destroys nothing, a dependent of Binding's rejection. References, raw
    /// pointers, Slices, scalars and an InlineStorage, whose owner destroys its contents (<see cref="AdtDef.IsInlineStorage"/>), release
    /// nothing. Within the bound the visitor decides whether it enters a Type (<see cref="IMirDestruction.First"/>): once per shallower
    /// meeting (<see cref="MirDepths"/>, at most once per depth), so the walk is linear in the distinct Types it meets,
    /// and a growing Type, new at each level, still ends at the bound.</summary>
    /// <typeparam name="TVisitor">The visitor's struct type.</typeparam>
    /// <param name="types">The Type context, whose instances' stored Types the walk reads.</param>
    /// <param name="type">The Type, read in `cases` (<see cref="TyCtxt.CaseType"/>) as each Type the walk enters is.</param>
    /// <param name="cases">The view's cases (`[]` for a closed or stated Type).</param>
    /// <param name="visitor">The visitor.</param>
    /// <param name="depth">The walk's depth.</param>
    /// <returns>Whether the visitor stopped the walk.</returns>
    internal static bool Destruction<TVisitor>(TyCtxt types, BoundType? type, ReadOnlySpan<PairCase> cases, ref TVisitor visitor, int depth = 0)
        where TVisitor : struct, IMirDestruction, allows ref struct
    {
        if (type is null)
        {
            return false;
        }

        type = types.CaseType(type, cases);

        if (depth > Bound)
        {
            return visitor.Deep(type);
        }

        if (!visitor.First(type, depth))
        {
            return false;
        }

        if (type.IsAbstract || type.Kind == BoundTypeKind.Function)
        {
            return visitor.Visit(type, depth);
        }

        if (type.Kind == BoundTypeKind.Semantics)
        {
            return type.Semantics is SemanticsKind.Obj or SemanticsKind.Rc or SemanticsKind.Arc && visitor.Visit(type, depth);
        }

        var destructor = AdtDef.Destructor(type) is not null;
        if ((Collection(type) || ReferenceEquals(type, BoundType.String) || destructor) && visitor.Visit(type, depth))
        {
            return true;
        }

        return (!destructor || LibraryDrop(type)) && !AdtDef.IsInlineStorage(type) && Parts(types, type, cases, ref visitor, depth);
    }

    /// <summary>Gets whether a Type is a library one that declares a `drop`, which is not user-defined (SPEC 15.6.6): all it does with user
    /// values is to destroy those of the Type's arguments (SPEC 4.9.6), which its Fields hold behind raw pointers. So the
    /// <see cref="Destruction"/> walk goes on into the arguments, and its visitors take the `drop` itself for no user-defined body.</summary>
    /// <param name="type">The Type.</param>
    /// <returns>Whether it is one.</returns>
    internal static bool LibraryDrop(BoundType type) => AdtDef.Destructor(type) is { Kotonoha.Syntax.IsLibrary: true };

    /// <summary>Gets the payload an owning handle's destruction walks on (SPEC 16.3.3): its View Target where Binding proves it Sealed,
    /// whose own destruction runs; otherwise null, an erased destruction, whatever the View Target is: an abstract one too, proven Copy or
    /// not, since a more-derived Type opts into Copy on its own (DECISIONS R4-M170). The one classification of a handle's payload that A4's
    /// effect summaries and A5's destructions read.</summary>
    /// <remarks>The object of an rc or arc handle may be of another runtime identity than its View Target (<see cref="BoundType.IdentityVaries"/>), and
    /// its drop may then call another member of a requirement. The two have one set of effects because A4 gives a requirement call on an abstract Self
    /// unknown effects, whatever the member is (SPEC 8.11.3); a summary that composes the member asks IdentityVaries first, as DropGlue.Parts does.</remarks>
    /// <param name="handle">The owning handle's Type.</param>
    /// <param name="types">The Type context, whose Sealed proofs Binding publishes.</param>
    /// <param name="definition">The definition whose premises prove Sealed.</param>
    /// <returns>The payload the walk goes on into, or null.</returns>
    internal static BoundType? SealedPayload(BoundType handle, TyCtxt types, BindingSymbol? definition)
        => types.Sealed(definition, handle.Components[0]) ? handle.Components[0] : null;

    /// <summary>Walks the parts a value of a Type destroys after its own release (SPEC 16.3.2): a Tuple's, fixed array's (none at a constant
    /// length 0, SPEC 4.1; its element at a symbolic length), Closure's, Array's or Dictionary's components, a library `drop`'s Type
    /// arguments (<see cref="LibraryDrop"/>), a struct's Fields and base and an enum's Case payloads, each by <see cref="Destruction"/> one
    /// level deeper. <see cref="Destruction"/> walks them past every part but a struct that declares a user-defined drop, whose destructor
    /// body destroys them (R4-M6b); a visitor that composes the drops a destruction runs walks them there itself.</summary>
    /// <typeparam name="TVisitor">The visitor's struct type.</typeparam>
    /// <param name="types">The Type context, whose instances' stored Types the walk reads.</param>
    /// <param name="type">The Type, a case Type in `cases`.</param>
    /// <param name="cases">The view's cases, in which each part is read (<see cref="Destruction"/>).</param>
    /// <param name="visitor">The visitor.</param>
    /// <param name="depth">The Type's depth in the walk.</param>
    /// <returns>Whether the visitor stopped the walk.</returns>
    internal static bool Parts<TVisitor>(TyCtxt types, BoundType type, ReadOnlySpan<PairCase> cases, ref TVisitor visitor, int depth)
        where TVisitor : struct, IMirDestruction, allows ref struct
    {
        // A collection's or a library `drop`'s elements or a Tuple's, fixed array's or Closure's inline components, else an enum's Case payloads; a
        // fixed array of constant length 0 has none (SPEC 4.1: it destroys nothing), one of a symbolic length its element (its length may be other than 0).
        var parts = type switch
        {
            { Kind: BoundTypeKind.FixedArray, LengthExpression: null, Length: 0 } => [],
            _ when Collection(type) || LibraryDrop(type) || type.Kind is BoundTypeKind.Tuple or BoundTypeKind.FixedArray or BoundTypeKind.Closure
                => (IReadOnlyList<BoundType?>)type.Components,
            _ => AdtDef.CaseTypes(types, type) ?? [],
        };
        for (var i = 0; i < parts.Count; i++)
        {
            if (Destruction(types, parts[i], cases, ref visitor, depth + 1))
            {
                return true;
            }
        }

        for (var i = 0; AdtDef.IsStruct(type) && i < AdtDef.Count(type); i++)
        {
            if (Destruction(types, AdtDef.FieldType(types, type, i), cases, ref visitor, depth + 1))
            {
                return true;
            }
        }

        return AdtDef.Base(types, type) is { } parent && Destruction(types, parent, cases, ref visitor, depth + 1);
    }

    /// <summary>Gets whether a Type is a Scalar, Unit, Never or a Function Item Type, or a struct, enum, Tuple, fixed array (of any length) or
    /// Closure without a drop whose bases, Fields, payloads, components, elements and captures all are such Types (SPEC 22.4.3), whatever their
    /// depth: each is stored inline, so the walk ends.</summary>
    /// <param name="types">The Type context, whose instances' stored Types the walk reads.</param>
    /// <param name="type">The Type, closed; null for a Field Binding did not substitute, a dependent of its rejection.</param>
    /// <param name="entered">The Types met, cleared by the caller.</param>
    /// <returns>Whether the Type is one.</returns>
    private static bool HoldsPlain(TyCtxt types, BoundType? type, Dictionary<BoundType, byte> entered)
    {
        if (type is null || type.IsScalar || !entered.TryAdd(type, 0))
        {
            return true;
        }

        if (AdtDef.IsInlineStorage(type) || AdtDef.Destructor(type) is not null)
        {
            return false;
        }

        var parts = type.Kind is BoundTypeKind.Tuple or BoundTypeKind.FixedArray or BoundTypeKind.Closure
            ? (IReadOnlyList<BoundType?>)type.Components : AdtDef.CaseTypes(types, type);
        if (parts is null && !AdtDef.IsStruct(type))
        {
            return type.Kind == BoundTypeKind.FunctionItem || ReferenceEquals(type, BoundType.Unit) || ReferenceEquals(type, BoundType.Never);
        }

        for (var i = 0; i < parts?.Count; i++)
        {
            if (!HoldsPlain(types, parts[i], entered))
            {
                return false;
            }
        }

        for (var i = 0; AdtDef.IsStruct(type) && i < AdtDef.Count(type); i++)
        {
            if (!HoldsPlain(types, AdtDef.FieldType(types, type, i), entered))
            {
                return false;
            }
        }

        return HoldsPlain(types, AdtDef.Base(types, type), entered);
    }

    // An Array or a Dictionary: a collection, whose elements live in managed storage (the drop glue's DropGlueRow.Collection).
    private static bool Collection(BoundType type) => type.Kind is BoundTypeKind.Array or BoundTypeKind.Dictionary;

    // MayNeedDrop's visitor: any reported part decides, where the walk stops; a part past the bound is noted (MirDepths), Deep only where
    // its Type is never entered within the bound.
    private readonly struct AnyPart(Dictionary<BoundType, byte> entered) : IMirDestruction
    {
        public bool First(BoundType type, int depth) => MirDepths.Enter(entered, type, depth);

        public bool Visit(BoundType type, int depth) => true;

        public bool Deep(BoundType type)
        {
            MirDepths.Meet(entered, type);
            return false;
        }
    }

    // Observation's visitor: the Join of the reported parts' outcomes, a part that may observe decided (the walk stops), an abstract part
    // not proven Copy Limit, after which the walk goes on, since another part may decide, and Deep where a part past the walk's depth
    // bound has a Type the walk never enters within it (MirDepths). A string's, a collection's or a library `drop`'s own release observes
    // nothing; its elements are parts of their own. A Sealed handle's payload is walked on in the walk's `cases`.
    private ref struct Observer(TyCtxt types, BindingSymbol? definition, Dictionary<BoundType, byte> entered, ReadOnlySpan<PairCase> cases)
        : IMirDestruction
    {
        private readonly ReadOnlySpan<PairCase> cases = cases; // A ref-like parameter is read through a field (CS9110).
        private MirLibraryDepth library; // A part past the bound below a library `drop` observes.

        internal readonly MirOutcome Answer => this.Outcome.Join(MirDepths.StaysPast(entered) ? MirOutcome.Deep : MirOutcome.None);

        private MirOutcome Outcome { get; set; }

        public bool First(BoundType type, int depth)
        {
            this.library.Meet(type, depth);
            return MirDepths.Enter(entered, type, depth);
        }

        public bool Visit(BoundType type, int depth)
        {
            if (type.IsAbstract)
            {
                this.Outcome = this.Outcome.Join(types.Copies(definition).Copy(type) ? MirOutcome.None : MirOutcome.Limit);
                return false;
            }

            if (type.Kind == BoundTypeKind.Function || (AdtDef.Destructor(type) is not null && !LibraryDrop(type)))
            {
                return this.Decide();
            }

            return type.Kind == BoundTypeKind.Semantics &&
                (SealedPayload(type, types, definition) is { } payload ? Destruction(types, payload, this.cases, ref this, depth + 1) : this.Decide());
        }

        public bool Deep(BoundType type)
        {
            if (this.library.Below)
            {
                return this.Decide();
            }

            MirDepths.Meet(entered, type);
            return false;
        }

        // A part known to observe: the decided answer, the Join's top, where the walk stops.
        private bool Decide()
        {
            this.Outcome = this.Outcome.Join(MirOutcome.Decided);
            return true;
        }
    }

    /// <summary>Gets the number of direct parts of a Type that move paths name, the parts of one level of what destroying a value of
    /// the Type destroys part by part (SPEC 16.3.2): a Tuple's elements, a Closure's captures, a fixed array's elements, an enum's Case
    /// payloads, a struct's Fields and its direct base; none for any other Type. A Type fact: no body, row or verdict is read.</summary>
    /// <param name="types">The Type context, whose instances' stored Types the walk reads.</param>
    /// <param name="type">The Type.</param>
    /// <returns>The number of parts, the ranks of <see cref="LevelPart"/>.</returns>
    internal static long LevelCount(TyCtxt types, BoundType type) => type switch
    {
        { Kind: BoundTypeKind.Tuple or BoundTypeKind.Closure } => type.Components.Count,
        { Kind: BoundTypeKind.FixedArray, LengthExpression: null } => type.Length,
        _ when AdtDef.CaseTypes(types, type) is { } payloads => payloads.Length,
        _ => AdtDef.Count(type) + (AdtDef.Base(types, type) is null ? 0 : 1),
    };

    /// <summary>SPEC 16.3.2, the one statement of a level's order: the direct part of a Type destroyed at a rank (0 first), as the
    /// move-path step that names it: a Tuple's elements and a Closure's captures from the last; a fixed array's elements from the
    /// last; an enum's Case payloads by ordinal (one is live); a struct's Fields in reverse declaration order, then its direct base.
    /// Every reader of the order reads it here: A2's walk of a group and of a level no row governs (MirDropTable.Destroyed, Level,
    /// which A4 and the Backend's drop glue read) and a destructor body's Field cleanup (MirBuilder.FieldCleanup).</summary>
    /// <param name="types">The Type context, whose instances' stored Types the walk reads.</param>
    /// <param name="type">The Type.</param>
    /// <param name="rank">The rank, below <see cref="LevelCount"/>.</param>
    /// <returns>The step and its argument (MirBody.SelectsPart gives the part's Type).</returns>
    internal static (MirProjectionKind Step, long Arg) LevelPart(TyCtxt types, BoundType type, long rank) => type switch
    {
        { Kind: BoundTypeKind.Tuple or BoundTypeKind.Closure } => (MirProjectionKind.Field, type.Components.Count - 1 - rank),
        { Kind: BoundTypeKind.FixedArray, LengthExpression: null } => (MirProjectionKind.ConstIndex, type.Length - 1 - rank),
        _ when AdtDef.CaseTypes(types, type) is not null => (MirProjectionKind.Downcast, rank),
        _ when rank < AdtDef.Count(type) => (MirProjectionKind.Field, AdtDef.Count(type) - 1 - rank),
        _ when rank == AdtDef.Count(type) && AdtDef.Base(types, type) is not null => (MirProjectionKind.Base, 1),
        _ => throw new InvalidOperationException($"A level has no part at rank {rank} (InternalInvariant)."),
    };
}
