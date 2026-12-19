// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Owns instance identity (DECISIONS R5-M21, R5-M34, R5-M39, R5-M40, R5-M43, BU-60, R4-M180; R5 package F 4.11, K 4.1, X8, X26, X40):
// whether a definition's body is checked once and generated per closed substitution (Instantiates), the null rule of instance keys, the
// declaration whose instance the code at a scope holds, which a nested definition's instance holds and whose self a direct base call uses
// (EnclosingDeclaration), a nested definition's chain of enclosing declarations with its slots' column numbering, the one walk of that
// chain (Chain, its step NextEnclosing, moved here from Binding.CapabilityParts; R7-M153), whether a function's calls dispatch
// (Dispatches), and the Origin-erased form of a Type and a substitution (Erase), the one identity of instance keys, descriptors, glue and
// layouts (SPEC 3.3.1, 8.13.3).
// Input: a definition's BindingSymbol (a named or anonymous function, an accessor's executing function, a property) once the pass has bound
// its schemas, or for EnclosingDeclaration a scope; for Erase, an interned Type or substitution. Output: whether a definition instantiates
// and its chain, kept across passes with no edit and discarded at an edit (Binding.Invalidate); an interned erased value, memoized like the
// interning.
// Erase: every Origin becomes static (a reference's or a Slice's, written or inferred, and every Origin argument), a substitution or closure
// context binds no Origin (R4-M180) and a raw layer states none (DECISIONS BU-24), while Kind, Semantics, symbols, lengths, arities, Self
// and the declaring Type are kept; idempotent; Types whose instances differ in Origins only erase to one value; a held context whose
// instance erases to its declaration's own frame erases to null (KD1 under the owner's O-560 (a), R7-P7b-2), so every erased Type is the
// one a context erased at its production gave; it only interns, never preparing storage or rewriting a value.
// Invariants: true exactly when the definition or a declaration enclosing it on its scope chain has a Type, Semantics or length slot, even an
// unused one (SPEC 6.1.3). A specialization declares no slot (SPEC 8.13.1), so one in a generic container, and every declaration nested in
// it, is generic in the container's slots, its instance key holding the container's arguments (SPEC 8.13.3). Origin slots never count.
// AtStatic: the instance of a Type or a substitution at static Origins (Binding.AtStatic), on which an instance's questions are asked.
// Two maps, since each keeps what the other must drop: Erase is the key, so it drops a Function Type's quantifier and a raw layer's mark,
// which tell no layout or body apart; AtStatic is the Type that a question reads, so it keeps both, which are parts of the Type's identity
// (SPEC 8.10, 5.2). Erase(AtStatic(T)) is Erase(T).
// Must not: decide by syntax what a declaration's schema publishes, write any state other than its memos and the interning, or prove
// anything on an erased value (a proof reads a Function Type's quantifier). A held closure's context holds its Type's instance with its
// Origins (HeldContext, O-560 (a)); its key is that context erased.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

internal sealed partial class TyCtxt
{
    // Per definition, whether it instantiates; its scope chain and the schemas on it change only at an edit.
    private readonly Dictionary<BindingSymbol, bool> instances = new();

    // Per definition, its chain (Chain); like instances, it changes only at an edit.
    private readonly Dictionary<BindingSymbol, EnclosingChain> chains = new();

    // Per Type and per substitution, the erased form, its own erasure included; erasure is structural, so like the interning they stay.
    private readonly Dictionary<BoundType, BoundType> erasedTypes = new();
    private readonly Dictionary<Subst, Subst> erasedSubsts = new();
    private readonly Dictionary<Subst, Subst> staticSubsts = new();
    private BoundOrigin[] statics = []; // Every entry is BoundOrigin.Static.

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

    // SPEC 8.3.3, 8.15.3: the Type at which every Origin is static (Binding.AtStatic), the instance collector's one form of the instances
    // that differ in Origins alone, and the substitution of such Types, which binds no Origin: a Type at static names none of a binder's.
    internal BoundType AtStatic(BoundType type) => binding.AtStatic(type);

    internal Subst AtStatic(Subst subst)
    {
        if (!this.staticSubsts.TryGetValue(subst, out var image))
        {
            var types = new BoundType?[subst.Types.Length];
            for (var i = 0; i < types.Length; i++)
            {
                types[i] = subst.Types[i] is { } type ? this.AtStatic(type) : null;
            }

            image = this.Intern(subst.Target, subst.Self is { } self ? this.AtStatic(self) : null, subst.Declaring is { } owner ? this.AtStatic(owner) : null, types, subst.Lengths, [], []);
            this.staticSubsts.Add(subst, image);
        }

        return image;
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

    // K package KD1, KD2: the erased substitution of a binder that instantiates; null for one that does not, whose bodies are keyed without
    // a substitution.
    internal Subst? Erase(Subst subst) => this.Instantiates(subst.Target) ? this.EraseBindings(subst) : null;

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
        return this.Intern(
            type.Kind,
            type.Symbol,
            type.Semantics,
            components,
            type.Length,
            HasOwnOrigin(type) ? BoundOrigin.Static : null,
            this.Statics(type.OriginArguments.Count),
            type.LengthExpression,
            context,
            type.LengthArguments);
    }

    // A substitution with its bindings erased: its Types, Self and declaring Type erased, no Origin bound, lengths kept.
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
