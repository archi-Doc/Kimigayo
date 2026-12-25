// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Owns instance identity (DECISIONS R5-M21, R5-M34, R5-M39, R5-M40, R5-M43, BU-60, R4-M180; R5 package F 4.11, K 4.1, X8, X26, X40):
// whether a definition's body is checked once and generated per closed substitution (Instantiates), the null rule of instance keys, the
// declaration whose instance the code at a scope holds, which a nested definition's instance holds and whose self a direct base call uses
// (EnclosingDeclaration), a nested definition's chain of enclosing declarations with its slots' column numbering, the one walk of that
// chain (Chain, its step NextEnclosing, moved here from Binding.CapabilityParts; R7-M153), whether a function's calls dispatch
// (Dispatches), the Origin-erased form of a Type (Erase), and the settled form of a Type and a substitution (Settled), the one identity of
// instance keys, descriptors, glue and layouts (SPEC 3.3.1, 8.13.3), in which the back end holds every Type (DECISIONS R7-M659), and a
// static's slot (StaticSlot), the one key of its storage and its initialization (SPEC 22.4.4).
// Input: a definition's BindingSymbol (a named or anonymous function, an accessor's executing function, a property) once the pass has bound
// its schemas, or for EnclosingDeclaration a scope; for Erase and Settled, an interned Type or substitution. Output: whether a definition
// instantiates and its chain, and the settled forms, kept across passes with no edit and discarded at an edit (Binding.Invalidate); an
// interned erased value, memoized like the interning.
// Erase: every Origin becomes static (a reference's or a Slice's, written or inferred, and every Origin argument), a substitution or closure
// context binds no Origin (R4-M180) and a raw layer states none (DECISIONS BU-24), while Kind, Semantics, symbols, lengths, arities, Self
// and the declaring Type are kept; idempotent; Types whose instances differ in Origins only erase to one value; a held context whose
// instance erases to its declaration's own frame erases to null (KD1 under the owner's O-560 (a), R7-P7b-2), so every erased Type is the
// one a context erased at its production gave; it only interns, never preparing storage or rewriting a value.
// Invariants: true exactly when the definition or a declaration enclosing it on its scope chain has a Type, Semantics or length slot, even an
// unused one (SPEC 6.1.3). A specialization declares no slot (SPEC 8.13.1), so one in a generic container, and every declaration nested in
// it, is generic in the container's slots, its instance key holding the container's arguments (SPEC 8.13.3). Origin slots never count.
// Settled: the erased form in which each associated projection on a closed subject is its Item, so that a projection and the Type it names
// have one key. Binding leaves such a projection where its view relates an Origin of the reference to none (one that an instance leaves
// unbound, a Function Type's quantified one). A conformance that Binding proved is found again at the key, where a condition fails only if it
// fails for every Type of the key (Binding.KeyScope): paths whose heads may meet have one Item (SPEC 8.9.2), and where paths with different
// members hold together there none is run (Binding.WitnessPath). A stored part of a settled Type names no projection: Binding completes it in the instance or
// gives none (Binding.KeptType), which Layout rejects.
// Must not: decide by syntax what a declaration's schema publishes, write any state other than its memos and the interning, prove on an
// erased value what Origins decide (Binding's proofs, which read them), or settle a Type for Binding or a MIR analysis, whose Types keep
// their Origins; a static's slot is a key, so MIR holds it settled beside the static's Type, which keeps them. A held closure's context holds
// its Type's instance with its Origins (HeldContext, O-560 (a)); its key is that context settled.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

internal sealed partial class TyCtxt
{
    // SPEC 8.15.3, IMPL 21.3.2: the bounds of a key that a valid program may enlarge for ever: the height of its Types (BoundType.Height) and
    // the count of keys of one definition. The instance collector's items and A4's slots (MirEffects.Initialize) have the same.
    internal const int KeyHeightLimit = 128;
    internal const int KeyCountLimit = 1024;

    // Per definition, whether it instantiates; its scope chain and the schemas on it change only at an edit.
    private readonly Dictionary<BindingSymbol, bool> instances = new();

    // Per definition, its chain (Chain); like instances, it changes only at an edit.
    private readonly Dictionary<BindingSymbol, EnclosingChain> chains = new();

    // Per Type and per substitution, the erased form, its own erasure included; erasure is structural, so like the interning they stay.
    private readonly Dictionary<BoundType, BoundType> erasedTypes = new();
    private readonly Dictionary<Subst, Subst> erasedSubsts = new();

    // Per erased Type and per substitution, the settled form; null for one that holds a projection without an Item, asked again at each
    // site. A conformance states its Item until an edit.
    private readonly Dictionary<BoundType, (BoundType Type, int Query)> settledTypes = new(); // Query: the one that alone reads it; 0, until an edit.
    private readonly Dictionary<Subst, Subst> settledSubsts = new();
    private int settling; // The Types whose parts Settled is settling now.
    private int settledQuery = 1; // The running query of Settled, or the next.
    private int unsettled; // How often Settled left a projection on a closed subject, or read a Type that keeps one.
    private BoundOrigin[] statics = []; // Every entry is BoundOrigin.Static.

    // SPEC 6.1.3, 9.7.1, 22.4.4: whether a container's occurrence is an instance, which a definition in it holds and a member's name selects
    // it in: a struct's or an enum's, and a group's or a Contract's with generic slots, its own or inherited. Origins alone make none.
    internal static bool HasInstance(BindingSymbol declaration)
        => declaration.Declaration is StructKoto or EnumKoto || declaration is { Declaration: DeclarationContainerKoto, Schema.GenericSlots.Count: > 0 };

    // SPEC 6.1.3, 8.15.1: whether a body keyed by the definition is generated per closed substitution of its own and its enclosing
    // declarations' slots rather than once.
    internal bool Instantiates(BindingSymbol definition)
    {
        if (!this.instances.TryGetValue(definition, out var result))
        {
            result = Walk(definition);
            this.instances.Add(definition, result);
        }

        return result;
    }

    // R4-M51: discarded with the source analysis at an edit.
    internal void ResetInstances()
    {
        this.instances.Clear();
        this.chains.Clear();
    }

    // SPEC 3.3.1, 8.13.3: the Type with every Origin static, interned.
    internal BoundType Erase(BoundType type)
    {
        if (!this.erasedTypes.TryGetValue(type, out var erased))
        {
            erased = this.EraseParts(type);
            this.erasedTypes.Add(type, erased);
            this.erasedTypes.TryAdd(erased, erased);
        }

        return erased;
    }

    // The scaling rows' measure: the Types whose parts Settled settled past its memo.
    internal int SettledWork { get; private set; }

    // SPEC 8.2.3, 8.13.3 (DECISIONS R7-M659): the Type erased, each associated projection in it on a closed subject its Item
    // (Binding.DeclaredItem), settled itself. One that names no Type stays, for its declaration's record or a height's at the reading site,
    // and the collector refuses it in an instance (InstanceCollector.Open); an Item that names itself (SPEC 8.3.3) ends there too. A Type that
    // keeps one is kept for its query alone, the outermost call: once for the parts that share it, and again at each site, which records its cause.
    internal BoundType Settled(BoundType type)
    {
        var erased = this.Erase(type);
        if (erased is { HasAbstractPart: false, ContainsNested: false })
        {
            return erased; // No projection, no length over one (BoundLength.HasAbstractPart), no closure context that may hold one.
        }

        if (this.settledTypes.TryGetValue(erased, out var known) && (known.Query == 0 || known.Query == this.settledQuery))
        {
            this.unsettled += known.Query == 0 ? 0 : 1;
            return known.Type;
        }

        this.settledTypes[erased] = (erased, 0); // What an Item that names the Type again reads.
        this.settling++;
        var before = this.unsettled;
        var settled = this.SettleParts(erased);
        this.settledTypes[erased] = (settled, before == this.unsettled ? 0 : this.settledQuery);
        if (--this.settling == 0)
        {
            this.settledQuery++;
        }

        return settled;
    }

    // A substitution with its bindings settled: its Types, Self, declaring Type and its lengths' value Types, no Origin bound (R4-M180); a
    // callee's as a body writes it (InstanceCollector.Edge), whether or not it instantiates.
    internal Subst Settled(Subst subst)
    {
        if (!this.settledSubsts.TryGetValue(subst, out var settled))
        {
            var before = this.unsettled;
            var types = subst.Types.Length == 0 ? [] : new BoundType?[subst.Types.Length];
            var lengths = types.Length == 0 ? [] : new BoundLength?[types.Length];
            for (var i = 0; i < types.Length; i++)
            {
                types[i] = subst.Types[i] is { } type ? this.Settled(type) : null;
                lengths[i] = subst.Lengths[i] is { } length ? this.Settled(length) : null;
            }

            var self = subst.Self is { } conforming ? this.Settled(conforming) : null;
            var declaring = subst.Declaring is { } owner ? this.Settled(owner) : null;
            settled = this.Intern(subst.Target, self, declaring, types, lengths, [], []);
            if (before == this.unsettled)
            {
                this.settledSubsts.Add(subst, settled);
                this.settledSubsts.TryAdd(settled, settled);
            }
        }

        return settled;
    }

    // A length, an interpolation term over its settled value Types.
    internal BoundLength Settled(BoundLength length) => length.Values is { } values ? this.Refold(length, this.Settled(values)) : length;

    // SPEC 8.13.3 (DECISIONS R7-M659): a Type that a body writes, in its item's instance (null: a closed item): settled before the
    // substitution, which so selects by no Origin that the instance leaves unbound, and after it, for the projections that it closed; a
    // formation, as Answered.
    internal (BoundType? Type, Formation Cause) Settled(BoundType type, Subst? instance)
    {
        var formation = binding.OpenFormation();
        var (formed, cause) = instance is null ? (type, Formation.Formed) : this.Apply(this.Settled(type), instance);
        return this.Answer(formation, formed is null ? null : this.Settled(formed), cause);
    }

    // As a Type: the substitution of a callee that a body writes, in its item's instance.
    internal (Subst? Subst, Formation Cause) Settled(Subst subst, Subst? instance)
    {
        var formation = binding.OpenFormation();
        var (formed, cause) = instance is null ? (subst, Formation.Formed) : this.Compose(this.Settled(subst), instance);
        return this.Answer(formation, formed is null ? null : this.Settled(formed), cause);
    }

    // SPEC 6.1.3, 6.3.3 (DECISIONS BU-60): the nearest declaration enclosing a scope that has an instance, whose instance an instance of the
    // code there holds, through anonymous functions and blocks: a named function, the definition its body is keyed by; in a custom
    // accessor's body the accessor's executing function (SPEC 11.3); for code in a container outside every body (a Field's or a static's
    // initializer, which every constructor runs under the Type's premises) the container, the declaring Type; null in a module's root.
    // Lexical self and the lexical declaring struct of a direct base call are a function's answer (SPEC 6.4.4; an instance accessor's body
    // is a derived instance body, DECISIONS BU-53); a Type has neither.
    internal BindingSymbol? EnclosingDeclaration(BindingScope? scope)
    {
        for (; scope is not null; scope = scope.Parent)
        {
            switch (scope.Owner)
            {
                case FunctionKoto { IsAnonymous: false } function:
                    return HirTables.Symbol(function);
                case PropertyAccessorKoto accessor:
                    return CallPlan.Accessor(binding, accessor);
                case DeclarationContainerKoto container:
                    return HirTables.Symbol(container);
            }
        }

        return null;
    }

    // The declaration whose instance a definition's instance holds (SPEC 6.1.3, 9.3): that of the scope declaring it; null for a member or a
    // top-level declaration, a definition other than a Closure that a container declares, whose own substitution is its instance. The
    // instance collector requires a nested definition's substitution to carry it, and a Closure takes it as its context (InstanceContext).
    internal BindingSymbol? EnclosingDeclaration(BindingSymbol definition)
        => definition.Scope.Owner is DeclarationContainerKoto && definition.Declaration is not FunctionKoto { IsAnonymous: true }
            ? null : this.EnclosingDeclaration(definition.Scope);

    // SPEC 6.1.3, 9.7.3 (R7-M153): a definition's chain of enclosing declarations, the one walk its readers read (Binding.InheritedArguments,
    // CallSubstitution's one pass): EnclosingDeclaration(definition), then each NextEnclosing, innermost first, up to and including the
    // first Container; empty for a member or a top-level declaration. Its numbering of columns: the definition's own slots, then each
    // function or accessor level's (Schema.GenericSlots; an accessor or a specialization adds none); a Container's slots have no column
    // (its occurrence, a substitution's Declaring, holds them).
    internal EnclosingChain Chain(BindingSymbol definition)
    {
        if (!this.chains.TryGetValue(definition, out var chain))
        {
            chain = EnclosingChain.Empty;
            if (this.EnclosingDeclaration(definition) is { } first)
            {
                var levels = new List<BindingSymbol>();
                for (var level = first; level is not null; level = this.NextEnclosing(level))
                {
                    levels.Add(level);
                }

                chain = new(definition.Schema?.GenericSlots.Count ?? 0, [.. levels]);
            }

            this.chains.Add(definition, chain);
        }

        return chain;
    }

    // SPEC 6.4.6, 8.4: whether a call of a function dispatches (CallPlan.KindOf), a requirement to the witness of its conforming Type and a
    // virtual slot to the override its receiver's Type selects, so that no one body is the target of the function's Item (K6 and K8 resolve
    // them).
    internal bool Dispatches(BindingSymbol function) => CallPlan.KindOf(function) != CalleeKind.Function;

    // K package KD1, KD2: the key of an instance, the settled substitution of a binder that instantiates; null for one that does not, whose
    // bodies are keyed without a substitution.
    internal Subst? Key(Subst subst) => this.Instantiates(subst.Target) ? this.Settled(subst) : null;

    // SPEC 22.4.4: the slot of a static that a name selects in an occurrence of its container (HirTables.StaticOwner): the Field, and the
    // occurrence settled where the Field has a slot per occurrence, so two names have one slot exactly where they agree in every Type
    // argument that a runtime identity tells apart. A static with one slot has no occurrence.
    internal Subst StaticSlot(BindingSymbol field, BoundType? container)
        => this.Settled(this.Intern(field, null, this.Instantiates(field) ? container : null, [], [], [], []));

    // SPEC 22.4.4, 8.2.3: a static's Type in the occurrence of its container that a name selects its slot in, as a stored part's under an
    // instance (Binding.StoredType), with the occurrence's Origins; its declared Type where it has one slot. Null where Binding failed it.
    internal BoundType? StaticType(BindingSymbol field, BoundType? container)
        => container is null ? field.Type : binding.StoredType(field.Declaration, container);

    // Whether a Type's own Origin erases: a reference's or a Slice's, written or inferred, or any written one.
    private static bool HasOwnOrigin(BoundType type) => type.Origin is not null || type.Kind == BoundTypeKind.Slice ||
        (type.Kind == BoundTypeKind.Semantics && type.Semantics is SemanticsKind.Ref or SemanticsKind.Uniq or SemanticsKind.ObjRef or SemanticsKind.ObjUniq);

    // Whether the definition, or a declaration its scope chain passes, has a slot.
    private static bool Walk(BindingSymbol definition)
    {
        BindingSymbol? declaration = definition;
        for (var scope = definition.Scope; ; scope = scope.Parent)
        {
            if (declaration?.Schema is { GenericSlots.Count: > 0 })
            {
                return true;
            }

            if (scope is null)
            {
                return false;
            }

            // A scope's owner contributes the slots of the declaration it is, never those of a symbol it names (a Pattern's Type).
            declaration = HirTables.Symbol(scope.Owner) is { } owner && ReferenceEquals(owner.Declaration, scope.Owner) ? owner : null;
        }
    }

    // The next declaration on a nested definition's chain of enclosing declarations: none above a Container, whose identity holds its outer
    // Containers' slots.
    private BindingSymbol? NextEnclosing(BindingSymbol declaration)
        => declaration.Declaration is DeclarationContainerKoto ? null : this.EnclosingDeclaration(declaration.Scope);

    // A Type with its parts erased; a closure context's binder instantiates, so the context erases to its erased bindings, and a held
    // context whose instance erases to the own frame's erases to null (KD1, O-560 (a)): the erased form a context erased at production had.
    private BoundType EraseParts(BoundType type)
    {
        if (type.Components.Count + type.OriginArguments.Count == 0 && type.InstanceContext is null && !HasOwnOrigin(type))
        {
            return type;
        }

        var components = type.Components.Count == 0 ? [] : new BoundType[type.Components.Count];
        for (var i = 0; i < components.Length; i++)
        {
            components[i] = this.Erase(type.Components[i]);
        }

        var context = type.InstanceContext is not { } closing ? null : this.HeldInstance(type) is { } held && ReferenceEquals(this.Erase(held), this.Erase(binding.SelfType(this.EnclosingDeclaration(type.Symbol!)!))) ? null : this.EraseBindings(closing);
        return this.Erased(type, components, type.LengthExpression, context);
    }

    // The erased Type of `type`'s head with these parts: its components, its length term, folded where it is constant, and its closure context.
    private BoundType Erased(BoundType type, BoundType[] components, BoundLength? term, Subst? context)
    {
        var folded = term is { IsConstant: true };
        return this.Intern(
            type.Kind,
            type.Symbol,
            type.Semantics,
            components,
            folded ? term!.Value : type.Length,
            HasOwnOrigin(type) ? BoundOrigin.Static : null,
            this.Statics(type.OriginArguments.Count),
            folded ? null : term,
            context,
            type.LengthArguments);
    }

    // An erased Type with its parts settled (Settled) and, an associated projection, its Item. One without a part is itself: a Type parameter's
    // Type is its declaration's alone (Parameter), by which premises are found, and no interning gives it again.
    private BoundType SettleParts(BoundType erased)
    {
        if (erased is { Components.Count: 0, LengthExpression: null, InstanceContext: null })
        {
            return erased;
        }

        this.SettledWork++;
        var components = erased.Components.Count == 0 ? [] : new BoundType[erased.Components.Count];
        for (var i = 0; i < components.Length; i++)
        {
            components[i] = this.Settled(erased.Components[i]);
        }

        var term = erased.LengthExpression is { } length ? this.Settled(length) : null;
        var settled = this.Erased(erased, components, term, erased.InstanceContext is { } context ? this.Settled(context) : null);
        if (settled.Kind != BoundTypeKind.AssociatedProjection || Array.Exists(components, static x => x.HasAbstractPart))
        {
            return settled;
        }

        if (binding.DeclaredItem(settled) is { } item)
        {
            return this.Settled(item);
        }

        this.unsettled++;
        return settled;
    }

    // A substitution with its bindings erased, a closure context's: its Types, Self and declaring Type erased, no Origin bound, lengths kept.
    private Subst EraseBindings(Subst subst)
    {
        if (!this.erasedSubsts.TryGetValue(subst, out var erased))
        {
            var types = subst.Types.Length == 0 ? [] : new BoundType?[subst.Types.Length];
            for (var i = 0; i < types.Length; i++)
            {
                types[i] = subst.Types[i] is { } type ? this.Erase(type) : null;
            }

            var self = subst.Self is { } conforming ? this.Erase(conforming) : null;
            var declaring = subst.Declaring is { } owner ? this.Erase(owner) : null;
            erased = this.Intern(subst.Target, self, declaring, types, subst.Lengths, [], []);
            this.erasedSubsts.Add(subst, erased);
            this.erasedSubsts.TryAdd(erased, erased);
        }

        return erased;
    }

    // Count static Origins, from one array that only grows.
    private ReadOnlySpan<BoundOrigin> Statics(int count)
    {
        if (this.statics.Length < count)
        {
            this.statics = new BoundOrigin[Math.Max(count, this.statics.Length * 2)];
            Array.Fill(this.statics, BoundOrigin.Static);
        }

        return this.statics.AsSpan(0, count);
    }
}

/// <summary>A definition's chain of enclosing declarations and its column numbering (<see cref="TyCtxt.Chain"/>; R7-M153): an instance of
/// the definition holds its own slots, then each function or accessor level's, innermost first, <see cref="Width"/> columns in all; the
/// Container's occurrence is its declaring Type.</summary>
internal sealed class EnclosingChain
{
    /// <summary>The chain of a member or a top-level declaration: no level, no holder and width 0.</summary>
    internal static readonly EnclosingChain Empty = new(0, []);

    private readonly BindingSymbol[] levels;

    // Per level, the column its slots start at; -1 for a Container.
    private readonly int[] bases;

    internal EnclosingChain(int own, BindingSymbol[] levels)
    {
        this.levels = levels;
        this.bases = levels.Length == 0 ? [] : new int[levels.Length];
        for (var i = 0; i < levels.Length; i++)
        {
            var container = levels[i].Declaration is DeclarationContainerKoto;
            this.bases[i] = container ? -1 : own;
            own += container ? 0 : levels[i].Schema?.GenericSlots.Count ?? 0;
        }

        this.Width = levels.Length == 0 ? 0 : own;
    }

    /// <summary>Gets the enclosing declarations, innermost first, up to and including the first Container.</summary>
    internal ReadOnlySpan<BindingSymbol> Levels => this.levels;

    /// <summary>Gets the declaration whose instance the definition's instance holds (the first level); null for no level.</summary>
    internal BindingSymbol? Holder => this.levels.Length == 0 ? null : this.levels[0];

    /// <summary>Gets the Container the chain ends at, whose occurrence an instance holds as its declaring Type; null for none.</summary>
    internal BindingSymbol? Container => this.levels.Length != 0 && this.levels[^1].Declaration is DeclarationContainerKoto ? this.levels[^1] : null;

    /// <summary>Gets the columns of an instance of the definition: its own slots and every function or accessor level's; 0 for no level.</summary>
    internal int Width { get; }

    /// <summary>Gets the column a function or accessor level's slots start at.</summary>
    /// <param name="holder">A level's declaration.</param>
    /// <returns>The column, or -1 for a Container or a declaration that is no level.</returns>
    internal int Base(BindingSymbol holder) => this.BaseOf(holder.Declaration);

    /// <summary>Gets the column of a slot of a function or accessor level of the chain.</summary>
    /// <param name="parameter">A slot's symbol.</param>
    /// <returns>The column, or -1 for a slot no such level declares (a Container's included).</returns>
    internal int Index(BindingSymbol parameter) => this.BaseOf(parameter.Scope.Owner) is >= 0 and var at ? at + parameter.Slot : -1;

    private int BaseOf(Koto declaration)
    {
        for (var i = 0; i < this.levels.Length; i++)
        {
            if (ReferenceEquals(this.levels[i].Declaration, declaration))
            {
                return this.bases[i];
            }
        }

        return -1;
    }
}
