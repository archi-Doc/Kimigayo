// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Checking;

#pragma warning disable SA1402, SA1600, SA1649 // The list and its rows are one form.

// What a written Name is: it stands at a place of its own declaration (Declares), or Binding decided that it means one (Uses), or it names
// none, and why. OneOf: a function's Name that selected nothing of several; the token has an entry for each of them. Given: the language
// gives it (an array's length), no failure. Syntax: it stands for a syntax error.
internal enum NameState : byte
{
    Declares,
    Uses,
    OneOf,
    Given,
    Failed,
    Syntax,
    Limit,
}

internal enum NameKind : byte
{
    Module,
    Group,
    Struct,
    Enum,
    Contract,
    Function,
    Constructor,
    Destructor,
    Property,
    Variable,
    Parameter,
    TypeParameter,
    SemanticsParameter,
    LengthParameter,
    AssociatedType,
    Case,
    Alias,
}

// Where a Name is written. A document is its identity: its SourceDocument is another object in another unit or state.
internal readonly record struct NamePlace(SourceIdentity Document, SourceSpan Name);

// A declaration, which its places tell, in any order: a struct in parts has several, `count as n` two. Word: what the language makes at its
// owner's place (`init` of a struct that writes none, `self` of a constructor). A module's own Name has no place.
internal sealed class NameDeclaration(string module, NameKind kind, NamePlace[] places, string? word)
{
    internal string Module => module;

    internal NameKind Kind => kind;

    internal ReadOnlySpan<NamePlace> Places => places;

    internal string? Word => word;

    // Whether two units, or two states once the places of one are carried over the edits between them, mean the same declaration.
    internal bool IsSame(NameDeclaration other)
        => this.Module == other.Module && this.Word == other.Word &&
            (places.Length == 0 ? this.Kind == other.Kind && other.Places.Length == 0 : places.Any(x => other.Places.Contains(x)));
}

// Names: the declaration, by its number in WrittenNames.Declarations, or -1. Through: what an alias stands for, or a specialization's
// original. Call: the call whose callee the Name is. Node: the Name's own, or null at a declared Name without one.
internal readonly record struct WrittenName(NamePlace Place, NameState State, int Names, int Through = -1, InvocationKoto? Call = null, Koto? Node = null);

/// <summary>Owns the rule of a written use: every Name that the bound text of a program writes, with the declaration it names, each document's in
/// the order of the text. It reads Binding through <see cref="SemanticQuery"/> alone and the parser's anchors, and is formed by one walk.</summary>
/// <remarks>Not in it, so never an answer "no use": the library's own text, which no pass binds; a document that no client can name; the Name of an
/// Attribute and a word of the language, which name no declaration.</remarks>
internal sealed class WrittenNames
{
    private readonly SemanticQuery query;
    private readonly Dictionary<BindingSymbol, List<Compilation.HoverAnchor>> fragments = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<SourceDocument, SourceIdentity?> documents = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<BindingSymbol, int> numbers = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<(string Module, NamePlace First, string? Word), int> rows = [];
    private readonly List<NameDeclaration> declarations = [];
    private readonly List<WrittenName> walked = [];

    internal WrittenNames(SemanticQuery query)
    {
        this.query = query;
        foreach (var anchor in query.Compilation.HoverAnchors)
        {
            if (anchor.Syntax is DeclarationContainerKoto or FunctionKoto or PropertyKoto or GenericParameterKoto or AliasKoto && query.SymbolOf(anchor.Syntax) is { } symbol)
            {
                (CollectionsMarshal.GetValueRefOrAddDefault(this.fragments, symbol, out _) ??= []).Add(anchor);
            }
        }

        var nodes = query.BoundNodes;
        for (var i = 0; i < nodes.Count; i++)
        {
            this.Walk(nodes[i]);
        }

        // The Names of an effect's selector are in no list of bound nodes.
        foreach (var anchor in query.Compilation.HoverAnchors)
        {
            if (anchor.Syntax is TypeSemanticsKoto { Type: null } type && InSelector(type) && !type.Kotonoha.Syntax.IsLibrary)
            {
                this.Walk(type);
            }
        }

        // Every declaration has its row, used or not, and every place of a row declares it.
        foreach (var symbol in query.Declarations)
        {
            this.Declare(symbol);
        }

        for (var i = 0; i < this.declarations.Count; i++)
        {
            if (this.declarations[i] is { Word: null } row)
            {
                foreach (var place in row.Places)
                {
                    this.walked.Add(new(place, NameState.Declares, i));
                }
            }
        }

        // A Name's node comes before the entry of its place alone. Where the two meet, the node stays, and the place tells of a Name that did not
        // resolve that it declares. Entries of one node are one answer (OneOf).
        var names = new List<WrittenName>(this.walked.Count);
        foreach (var name in this.walked.Where(static x => !x.Place.Document.IsBuiltIn).OrderBy(static x => x.Place.Document.Value, StringComparer.Ordinal).ThenBy(static x => x.Place.Name.Start))
        {
            if (names.Count == 0 || names[^1].Place != name.Place || (name.Node is { } node && ReferenceEquals(names[^1].Node, node)))
            {
                names.Add(name);
            }
            else if (names[^1].Names < 0)
            {
                names[^1] = name with { Node = names[^1].Node };
            }
        }

        this.Names = names;
        this.walked.Clear();
    }

    internal IReadOnlyList<WrittenName> Names { get; }

    internal IReadOnlyList<NameDeclaration> Declarations => this.declarations;

    // A module as a text that outlives the analysis.
    internal static string ModuleOf(Compilation compilation, Kotonoha module)
        => module.Url.Length != 0 ? module.Url : compilation.Project.FilePath ?? compilation.Project.Directory;

    // The syntax of the path that a Name or a part of it ends, with its arguments and wrappers: what Binding decides on, and an alias is kept at.
    internal static Koto Effective(Koto syntax)
    {
        while (syntax.Parent is { } parent && ((parent is GenericsKoto generic && ReferenceEquals(generic.Identifier, syntax)) ||
            (parent is MemberAccessKoto member && ReferenceEquals(member.Right, syntax)) ||
            (parent is TypeSemanticsKoto { IsTransparentWrapper: true } wrapper && ReferenceEquals(wrapper.Type, syntax)) ||
            (parent is OriginApplicationKoto application && ReferenceEquals(application.Type, syntax))))
        {
            syntax = parent;
        }

        return syntax;
    }

    // The anchors of a declaration's Name, one for each of its parts, which have one symbol.
    internal IReadOnlyList<Compilation.HoverAnchor> Fragments(BindingSymbol? symbol) => symbol is null ? [] : this.fragments.GetValueOrDefault(symbol) ?? [];

    internal NameDeclaration DeclarationOf(BindingSymbol symbol) => this.declarations[this.NumberOf(symbol)];

    private static bool Spells(SourceDocument source, SourceSpan span, string text)
        => span.End <= source.SourceText.Length && source.AsSpan().Slice(span.Start, span.Length).SequenceEqual(text);

    // Whether a Name stands in the selector of an `effect` item, whose nodes no list of bound nodes holds.
    private static bool InSelector(Koto syntax)
    {
        while (syntax.Parent is MemberAccessKoto or GenericsKoto or TypeKoto)
        {
            syntax = syntax.Parent;
        }

        return syntax.Parent is EffectBoundKoto;
    }

    private static NameKind KindOf(BindingSymbol symbol) => (symbol.Kind, symbol.Declaration) switch
    {
        (_, GroupKoto { IsRoot: true }) => NameKind.Module,
        (_, GroupKoto) => NameKind.Group,
        (BindingSymbolKind.TypeParameter or BindingSymbolKind.SemanticsTarget, _) => NameKind.TypeParameter,
        (BindingSymbolKind.SemanticsParameter, _) => NameKind.SemanticsParameter,
        (BindingSymbolKind.LengthParameter, _) => NameKind.LengthParameter,
        (BindingSymbolKind.Parameter, _) => NameKind.Parameter,
        (BindingSymbolKind.Local or BindingSymbolKind.PatternCandidate, _) => NameKind.Variable,
        (BindingSymbolKind.AssociatedType, _) => NameKind.AssociatedType,
        (BindingSymbolKind.EnumCase, _) => NameKind.Case,
        (BindingSymbolKind.Alias, _) => NameKind.Alias,
        (_, EnumKoto) => NameKind.Enum,
        (_, ContractKoto) => NameKind.Contract,
        (_, StructKoto) => NameKind.Struct,
        (_, FunctionKoto { IsConstructor: true }) => NameKind.Constructor,
        (_, FunctionKoto { IsDestructor: true }) => NameKind.Destructor,
        (_, FunctionKoto) => NameKind.Function,
        (BindingSymbolKind.Property or BindingSymbolKind.Storage or BindingSymbolKind.PropertyAccessor, _) => NameKind.Property,
        _ => throw new InvalidOperationException($"No kind of Name for a symbol of kind {symbol.Kind} (InternalInvariant)."),
    };

    private void Walk(Koto node)
    {
        switch (node)
        {
            case IdentifierNameKoto { IdentifierName: not "_", Parent: not AttributeKoto } name:
                this.Name(name, name.Span, name.IdentifierName, this.query.SymbolOf(name));
                break;
            case TypeSemanticsKoto { Type: null, IsNamedType: true, BareOperation: null } type:
                this.Name(type, new(type.Span.Start, type.Identifier.Length), type.Identifier, this.query.SymbolOf(type));
                break;
            case TypeSemanticsKoto { Type: not null, IsTransparentWrapper: false, SemanticsKind: SemanticsKind.Parameter, SemanticsParameter: { } binder } pair:
                this.Name(pair, new(pair.Span.Start, binder.Length), binder, this.query.SymbolOf(pair));
                break;
            case SyntaxFormKoto { Akind: KotoKind.ConstructorReference } constructor:
                // By one of two words; the base call that a constructor omits has the signature as its place.
                this.Name(constructor, constructor.Span, "init", this.query.SymbolOf(constructor));
                this.Name(constructor, constructor.Span, "base", this.query.SymbolOf(constructor));
                break;
            case PropertyAccessorKoto accessor:
                foreach (var head in new[] { (accessor.ParameterNames.Receiver, "self"), (accessor.ParameterNames.Value, "value") })
                {
                    if (this.Written(accessor, [head]) is { Length: > 0 } places)
                    {
                        this.Row(accessor, NameKind.Parameter, places, null);
                    }
                }

                break;
        }
    }

    private void Name(Koto node, SourceSpan span, string text, BindingSymbol? symbol)
    {
        if (node.CodeContext.SourceDocument is not { } source || !Spells(source, span, text) || this.DocumentOf(source) is not { } document)
        {
            return;
        }

        var place = new NamePlace(document, span);
        var path = Effective(node);
        var alias = this.query.AliasOf(path);
        var callee = path;
        while (callee.Parent is ParenthesizedKoto group && ReferenceEquals(group.Operand, callee))
        {
            callee = group;
        }

        var call = callee.Parent is InvocationKoto invocation && ReferenceEquals(invocation.Method, callee) ? invocation : null;
        if (symbol is { Kind: BindingSymbolKind.Capture } && (symbol = this.Captured(symbol)) is null)
        {
            Add(NameState.Failed, -1);
        }
        else if (alias is not null)
        {
            var (names, through) = (this.NumberOf(this.query.SymbolOf(alias)!), symbol is null ? -1 : this.NumberOf(symbol));
            Add(NameState.Uses, names, through == names ? -1 : through);
        }
        else if (symbol is null)
        {
            if (this.query.OriginOf(node) is null && !(path.Parent is IsKoto or BinaryKoto or UnaryKoto && SemanticsMaskHelper.TryParse(text, out SemanticsMask _)))
            {
                Add(this.Unnamed(path), -1);
            }
        }
        else if (symbol.Kind == BindingSymbolKind.Function && !this.Selects(path, call, ref symbol) && this.query.FunctionsAt(path) is { Count: > 1 } group)
        {
            foreach (var candidate in group)
            {
                Add(NameState.OneOf, this.NumberOf(candidate));
            }
        }
        else
        {
            var number = this.NumberOf(symbol);
            Add(this.declarations[number] is { Word: null } row && row.Places.Contains(place) ? NameState.Declares : NameState.Uses, number);
        }

        void Add(NameState state, int names, int through = -1) => this.walked.Add(new(place, state, names, through, call, node));
    }

    // The variable that a capture holds, out through each function expression between; none where one of them published no captures.
    private BindingSymbol? Captured(BindingSymbol? symbol)
    {
        while (symbol is { Kind: BindingSymbolKind.Capture, Declaration: FunctionKoto function })
        {
            var held = symbol;
            symbol = this.query.ClosureOf(function)?.Captures.FirstOrDefault(x => ReferenceEquals(x.Environment, held)).Source;
        }

        return symbol;
    }

    // Whether the pass selected a function here, which `symbol` then is: by the call, also where a part of it failed afterwards, or by the use of a
    // function as a value. Otherwise the Name's node holds the head of its group.
    private bool Selects(Koto path, InvocationKoto? call, ref BindingSymbol symbol)
    {
        if (call is null)
        {
            return this.query.StateOf(path) == BindingState.Resolved;
        }

        if (this.query.CallOf(call) is null && this.query.SelectedBy(call) is { } selected)
        {
            symbol = selected;
            return true;
        }

        return this.query.StateOf(call) == BindingState.Resolved;
    }

    private NameState Unnamed(Koto path)
        => this.query.IsRecovery(path) ? NameState.Syntax
            : this.query.FailureOf(path) is BindingRequirement.TypeHeightLimit or BindingRequirement.AnalysisLimit or BindingRequirement.ResolutionWorkLimit ? NameState.Limit
            : this.query.StateOf(path) == BindingState.Resolved && !InSelector(path) ? NameState.Given : NameState.Failed; // A selector's nodes complete with a refused item too.

    private void Declare(BindingSymbol symbol)
    {
        // A captured variable is declared outside its function, a function expression by no Name.
        if (symbol is { Name: "_" } or { Kind: BindingSymbolKind.Capture } or { Kind: BindingSymbolKind.Function, Declaration: FunctionKoto { IsAnonymous: true } } ||
            symbol.Declaration.Kotonoha.Syntax.IsLibrary)
        {
            return;
        }

        var number = this.NumberOf(symbol);
        if (symbol is { Kind: BindingSymbolKind.SemanticsTarget, Pair: { } binder })
        {
            this.NumberOf(binder);
        }

        if (symbol is { Kind: BindingSymbolKind.Function, Declaration: FunctionKoto { IsSpecialization: true } special } &&
            this.query.SpecializationOriginal(special) is { } original && this.query.SymbolOf(original) is { } specialized)
        {
            foreach (var place in this.declarations[number].Places)
            {
                this.walked.Add(new(place, NameState.Declares, number, this.NumberOf(specialized)));
            }
        }
    }

    private SourceIdentity? DocumentOf(SourceDocument source)
    {
        if (!this.documents.TryGetValue(source, out var document))
        {
            this.documents.Add(source, document = SourceIdentity.TryFromPath(source.Path, out var identity) ? identity : null);
        }

        return document;
    }

    private int NumberOf(BindingSymbol symbol)
    {
        if (this.numbers.TryGetValue(symbol, out var number))
        {
            return number;
        }

        // `Self` names its declaration, in a Contract the Contract.
        var declared = symbol.SelfOf ?? symbol;
        var (places, word) = this.PlacesOf(declared);
        number = this.Row(declared.Declaration, KindOf(declared), places, word);
        this.numbers.Add(symbol, number);
        return number;
    }

    // The first place and the word tell a declaration, a module's own Name its module; one without a place is a row of its own.
    private int Row(Koto declaration, NameKind kind, NamePlace[] places, string? word)
    {
        var module = ModuleOf(this.query.Compilation, declaration.CodeContext.SourceModule);
        var key = (module, places.Length == 0 ? default : places[0], word);
        if (!this.rows.TryGetValue(key, out var number) || (places.Length == 0 && kind != NameKind.Module))
        {
            number = this.declarations.Count;
            this.declarations.Add(new(module, kind, places, word));
            this.rows[key] = number;
        }

        return number;
    }

    private (NamePlace[] Places, string? Word) PlacesOf(BindingSymbol symbol)
    {
        switch (symbol.Declaration)
        {
            case FunctionKoto function when symbol.Kind == BindingSymbolKind.Parameter:
                // Its function declares a parameter at its slot (Binding.DeclareParameter). A constructor's `self` has none.
                return (uint)symbol.Slot < (uint)function.Parameters.Count && function.Parameters[symbol.Slot] is { } parameter
                    ? (this.Written(function, [(parameter.InternalNameSpan, symbol.Name), (parameter.ExternalNameSpan, parameter.ExternalName)]), null)
                    : (this.Written(this.query.SymbolOf(function)), symbol.Name);
            case PropertyAccessorKoto accessor when symbol.Kind == BindingSymbolKind.Parameter:
                // Without a head it is made at the accessor's own word.
                return this.Written(accessor, [(symbol.Name == "self" ? accessor.ParameterNames.Receiver : accessor.ParameterNames.Value, symbol.Name)]) is { Length: > 0 } head ? (head, null)
                    : (this.Written(accessor, [(new(accessor.CodeContext.SourceDocument?.SourceText.IndexOf(accessor.AccessorText, accessor.Span.Start, StringComparison.Ordinal) ?? 0, accessor.AccessorText.Length), accessor.AccessorText)]), symbol.Name);
            case GenericParameterKoto { SemanticsParameter: { } binder } generic when symbol.Kind == BindingSymbolKind.SemanticsParameter:
                return (this.Written(generic, [(new(generic.Span.Start, binder.Length), binder)]), null);
            case LengthParameterKoto length:
                return (this.Written(length, [(new(length.Span.End - length.Identifier.Length, length.Identifier.Length), length.Identifier)]), null);
            case VariableKoto { NameKoto: var name } variable:
                return (this.Written(variable, [(name.Span, name.IdentifierName)]), symbol.Kind == BindingSymbolKind.Storage ? "storage" : null);
            case IdentifierNameKoto name:
                return (this.Written(name, [(name.Span, name.IdentifierName)]), null);
            case SyntaxFormKoto { Akind: KotoKind.BindingPattern or KotoKind.AssociatedType or KotoKind.EnumCase, Operands: [var first, ..] } form:
                return (this.Written(form, [First(first)]), null);
            case IsKoto { IsAssociatedConstraint: true } item:
                return (this.Written(item, [First(item.Left)]), null);
            case FunctionKoto { IsImplicitConstructor: true, Parent: { } owner }:
                return (this.Written(this.query.SymbolOf(owner)), "init");
            default:
                return this.Written(symbol) is { Length: > 0 } places ? (places, null) : ([], symbol.Declaration is GroupKoto { IsRoot: true } ? null : symbol.Name);
        }

        static (SourceSpan Span, string Text) First(Koto form) => form switch
        {
            IdentifierNameKoto name => (name.Span, name.IdentifierName),
            OriginApplicationKoto application => First(application.Type),
            TypeSemanticsKoto { Type: { } type } => First(type),
            TypeSemanticsKoto type => (new(type.Span.Start, type.Identifier.Length), type.Identifier),
            SyntaxFormKoto { Operands: [var first, ..] } => First(first),
            _ => default, // A recovery, which declares no Name.
        };
    }

    private NamePlace[] Written(BindingSymbol? symbol)
        => [.. this.Fragments(symbol).Where(x => this.DocumentOf(x.Source) is not null).Select(x => new NamePlace(this.DocumentOf(x.Source)!.Value, x.Token))];

    // The given Names that the declaration's text spells, each once.
    private NamePlace[] Written(Koto declaration, ReadOnlySpan<(SourceSpan Span, string Text)> names)
    {
        var places = new List<NamePlace>(names.Length);
        foreach (var (span, text) in names)
        {
            if (span.Length != 0 && declaration.CodeContext.SourceDocument is { } source && Spells(source, span, text) && this.DocumentOf(source) is { } document && !places.Contains(new(document, span)))
            {
                places.Add(new(document, span));
            }
        }

        return [.. places];
    }
}
