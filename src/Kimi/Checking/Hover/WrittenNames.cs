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
    Origin,
    Label,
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
// original. Call: the call whose callee the Name is. Node: the Name's own, or null where it has none.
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
    private readonly List<(Koto Declaration, BindingSymbol? Symbol)> sources = [];
    private readonly List<WrittenName> walked = [];

    // The Names that no node of their own holds, where the parser anchored them: by the place of the syntax, an argument for its label; in a later header by
    // the parameter, or for an Origin by the container.
    private readonly Dictionary<(SourceDocument Source, SourceSpan Syntax, Compilation.HoverToken Role), SourceSpan> tokens = [];
    private readonly Dictionary<(BindingSymbol Of, string Name), List<NamePlace>> later = [];

    // The written Origins' Names, which are read once every row that declares one is there.
    private readonly List<IdentifierNameKoto> origins = [];

    internal WrittenNames(SemanticQuery query)
    {
        this.query = query;
        foreach (var anchor in query.Compilation.HoverAnchors)
        {
            if (anchor.Role == Compilation.HoverToken.Later)
            {
                if (this.DocumentOf(anchor.Source) is { } document && query.SymbolOf(anchor.Syntax) is { } of)
                {
                    var key = (of, anchor.Source.SourceText.Substring(anchor.Token.Start, anchor.Token.Length));
                    (CollectionsMarshal.GetValueRefOrAddDefault(this.later, key, out _) ??= []).Add(new(document, anchor.Token));
                }
            }
            else if (anchor.Role == Compilation.HoverToken.Label || anchor.Syntax is CaptureKoto or LabeledKoto or JumpKoto)
            {
                this.tokens[(anchor.Source, anchor.Syntax.Span, anchor.Role)] = anchor.Token;
            }
            else if (anchor.Syntax is DeclarationContainerKoto or FunctionKoto or PropertyKoto or GenericParameterKoto or AliasKoto && query.SymbolOf(anchor.Syntax) is { } symbol)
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

        foreach (var name in this.origins)
        {
            this.Origin(name);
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
        // resolve that it declares. Of several functions each has its entry (OneOf).
        var names = new List<WrittenName>(this.walked.Count);
        foreach (var name in this.walked.Where(static x => !x.Place.Document.IsBuiltIn).OrderBy(static x => x.Place.Document.Value, StringComparer.Ordinal).ThenBy(static x => x.Place.Name.Start))
        {
            if (names.Count == 0 || names[^1].Place != name.Place || (name.State == NameState.OneOf && names[^1].State == NameState.OneOf))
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

    // The Name at the end of a path.
    internal static Koto? NameOf(Koto? syntax) => syntax switch
    {
        IdentifierNameKoto or TypeSemanticsKoto { Type: null } or SyntaxFormKoto { Akind: KotoKind.ConstructorReference } => syntax,
        MemberAccessKoto member => NameOf(member.Right),
        GenericsKoto { Identifier: var identifier } => NameOf(identifier),
        _ => null,
    };

    // What a row stands for, as long as the analysis is there.
    internal (Koto Declaration, BindingSymbol? Symbol) SourceOf(int number) => this.sources[number];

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

    private static OriginEntries? EntriesOf(Koto node) => node switch
    {
        TypeSemanticsKoto type => type.OriginEntries,
        OriginApplicationKoto application => application.OriginEntries,
        FunctionKoto function => function.OriginHeader,
        FunctionTypeKoto function => function.OriginHeader,
        PropertyAccessorKoto accessor => accessor.OriginHeader,
        _ => null,
    };

    private void Walk(Koto node)
    {
        foreach (var entry in EntriesOf(node)?.Items ?? [])
        {
            if (entry is { Kind: OriginEntryKind.Declaration, Value: IdentifierNameKoto { IdentifierName: not "_" } declared })
            {
                this.Row(declared, NameKind.Origin, this.Written(declared, [(declared.Span, declared.IdentifierName)]));
            }

            if (entry.Slot is { } slot)
            {
                this.Slot(node, new(entry.Span.Start, slot.Length), slot);
            }
        }

        switch (node)
        {
            case BaseReferenceKoto reference:
                this.Name(reference, reference.Span, "base", this.query.SymbolOf(reference));
                break;
            case FunctionTypeKoto { InputNames: { } inputs } function:
                foreach (var input in inputs)
                {
                    this.Row(function, NameKind.Origin, this.Written(function, [(input.Span, input.Name ?? string.Empty)]));
                }

                break;
            case InvocationKoto call:
                for (var i = 0; i < call.ArgumentNodes.Count; i++)
                {
                    if (call.GetArgumentLabel(i) is { } label && this.TokenOf(call.ArgumentNodes[i], Compilation.HoverToken.Label) is { } token)
                    {
                        this.Label(call, token, label);
                    }
                }

                break;
            case CaptureKoto { Parent: FunctionKoto owner } capture when this.TokenOf(capture) is { } token:
                this.Use(capture, token, this.Captured(this.query.ClosureOf(owner)?.Captures.FirstOrDefault(x => x.Environment.Name == capture.Name).Source) is { } source ? this.NumberOf(source) : -1);
                break;
            case LabeledKoto labeled when this.TokenOf(labeled) is { } token:
                this.Row(labeled, NameKind.Label, this.Written(labeled, [(token, labeled.Label)]));
                break;
            case JumpKoto jump when this.TokenOf(jump) is { } token:
                var construct = this.query.JumpTargetOf(jump)?.Parent as LabeledKoto;
                this.Use(jump, token, construct is not null && this.TokenOf(construct) is { } place ? this.Row(construct, NameKind.Label, this.Written(construct, [(place, construct.Label)])) : -1);
                break;
            case IdentifierNameKoto { IdentifierName: not "_", Parent: not AttributeKoto } name:
                this.Name(name, name.Span, name.IdentifierName, this.query.SymbolOf(name));
                break;
            case TypeSemanticsKoto { Type: null, IsNamedType: true, BareOperation: null, Parent: not GenericsKoto { Parent: TypeSemanticsKoto { ConversionOperation: not null } } } type:
                this.Name(type, new(type.Span.Start, type.Identifier.Length), type.Identifier, this.query.SymbolOf(type));
                break;
            case TypeSemanticsKoto { Type: not null, IsTransparentWrapper: false, SemanticsKind: SemanticsKind.Parameter, SemanticsParameter: { } binder } pair:
                this.Name(pair, new(pair.Span.Start, binder.Length), binder, this.query.SymbolOf(pair));
                break;
            case SyntaxFormKoto { Akind: KotoKind.ConstructorReference } constructor:
                // The base call that a constructor omits has the signature as its place.
                this.Name(constructor, constructor.Span, constructor.Word, this.query.SymbolOf(constructor));
                break;
            case PropertyAccessorKoto accessor:
                var property = accessor.Parent is { } parent ? this.query.SymbolOf(parent)?.Property : null;
                var bound = accessor.AccessorKind == PropertyAccessorKind.Get ? property?.Getter : property?.Setter;
                this.Head(accessor, accessor.ParameterNames.Receiver, "self", bound?.SelfSymbol);
                this.Head(accessor, accessor.ParameterNames.Value, "value", bound?.ValueSymbol);
                break;
        }
    }

    // A parameter that the head of an accessor writes.
    private void Head(PropertyAccessorKoto accessor, SourceSpan name, string word, BindingSymbol? symbol)
    {
        var number = this.Row(accessor, NameKind.Parameter, this.Written(accessor, [(name, word)]));
        if (number >= 0)
        {
            this.sources[number] = (accessor, symbol);
        }
    }

    private SourceSpan? TokenOf(Koto syntax, Compilation.HoverToken role = Compilation.HoverToken.Own)
        => syntax.CodeContext.SourceDocument is { } source && this.tokens.TryGetValue((source, syntax.Span, role), out var token) ? token : null;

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
        var functions = symbol is { Kind: BindingSymbolKind.Function } ? this.Functions(path, call, symbol) : [];
        if (symbol is { Kind: BindingSymbolKind.Capture } && (symbol = this.Captured(symbol)) is null)
        {
            Add(NameState.Failed, -1);
        }
        else if (alias is not null)
        {
            var (names, through) = (this.NumberOf(this.query.SymbolOf(alias)!), symbol is null || functions.Count > 1 ? -1 : this.NumberOf(functions.Count == 1 ? functions[0] : symbol));
            Add(NameState.Uses, names, through == names ? -1 : through);
        }
        else if (symbol is null)
        {
            if (node is IdentifierNameKoto name && this.query.OriginOf(name) is not null)
            {
                this.origins.Add(name);
            }
            else if (!(path.Parent is IsKoto or BinaryKoto or UnaryKoto && SemanticsMaskHelper.TryParse(text, out SemanticsMask _)))
            {
                Add(this.Unnamed(path), -1);
            }
        }
        else if (functions.Count > 1)
        {
            foreach (var candidate in functions)
            {
                Add(NameState.OneOf, this.NumberOf(candidate));
            }
        }
        else
        {
            var number = this.NumberOf(functions.Count == 1 ? functions[0] : symbol);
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

    // The functions that a Name stands for, whose node has `head`: the one that the pass selected, by the call, also where a part of it failed afterwards, or by
    // the use of a function as a value; else those of its group, of which `head` is one.
    private IReadOnlyList<BindingSymbol> Functions(Koto path, InvocationKoto? call, BindingSymbol head)
        => call is not null && this.query.CallOf(call) is null && this.query.SelectedBy(call) is { } selected ? [selected]
            : this.query.StateOf(call ?? path) != BindingState.Resolved && this.query.FunctionsAt(path) is { Count: > 0 } group ? group : [head];

    // A Name that stands in `node` and has no node of its own: a use of the declaration `names`, or of none that Binding found.
    private void Use(Koto node, SourceSpan token, int names)
    {
        if (node.CodeContext.SourceDocument is { } source && this.DocumentOf(source) is { } document)
        {
            this.walked.Add(new(new(document, token), names < 0 ? NameState.Failed : NameState.Uses, names));
        }
    }

    // SPEC 7.2.2: a label names a parameter of the function that the call selected, by its external Name, or of each that could be meant.
    private void Label(InvocationKoto call, SourceSpan token, string label)
    {
        var named = new List<int>();
        var path = call.Method;
        while (path is ParenthesizedKoto group)
        {
            path = group.Operand;
        }

        if (NameOf(path) is { } callee && this.query.SymbolOf(callee) is { Kind: BindingSymbolKind.Function } head)
        {
            foreach (var candidate in this.Functions(Effective(callee), call, head))
            {
                if (candidate.Declaration is FunctionKoto function && function.Parameters.FirstOrDefault(x => x.ExternalName == label) is { } parameter)
                {
                    named.Add(this.Row(function, NameKind.Parameter, this.Places(function, parameter)));
                }
            }
        }

        if (named.Count < 2)
        {
            this.Use(call, token, named.Count == 0 ? -1 : named[0]);
        }
        else if (call.CodeContext.SourceDocument is { } source && this.DocumentOf(source) is { } document)
        {
            this.walked.AddRange(named.Select(x => new WrittenName(new(document, token), NameState.OneOf, x)));
        }
    }

    // SPEC 15.3.1: a slot in braces after a Type's Name is an Origin that the Type declares.
    private void Slot(Koto type, SourceSpan token, string slot)
    {
        var declaration = (this.query.SymbolOf(type) ?? this.query.TypeOf(type)?.Symbol)?.Declaration;
        var origin = declaration is null ? null : this.query.SymbolOf(declaration)?.Schema?.Origins.FirstOrDefault(x => x.Name == slot);
        this.Use(type, token, origin is null ? -1 : this.OriginRow(declaration!, origin.Span, slot));
    }

    private void Origin(IdentifierNameKoto name)
    {
        if (name.IdentifierName == "static" || this.Written(name, [(name.Span, name.IdentifierName)]) is not [var place])
        {
            return;
        }

        // At the place that declares it the Name is its own.
        var number = this.rows.TryGetValue((ModuleOf(this.query.Compilation, name.CodeContext.SourceModule), place, null), out var own) ? own
            : this.query.OriginNameOf(name) is { } found ? this.OriginRow(found.At, found.Name, name.IdentifierName) : -1;
        this.walked.Add(new(place, number < 0 ? NameState.Failed : this.declarations[number].Places.Contains(place) ? NameState.Declares : NameState.Uses, number, Node: name));
    }

    private int OriginRow(Koto declaration, SourceSpan span, string name)
        => this.Row(declaration, NameKind.Origin, this.AndLater(this.Written(declaration, [(span, name)]), declaration, name));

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
        foreach (var origin in symbol.Declaration is DeclarationContainerKoto ? symbol.Schema?.Origins ?? [] : [])
        {
            this.OriginRow(symbol.Declaration, origin.Span, origin.Name);
        }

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

        // `Self` names its declaration, in a Contract the Contract; a guard's candidate is the pattern's variable.
        var declared = symbol.SelfOf ?? (symbol.Kind == BindingSymbolKind.PatternCandidate ? this.query.SymbolOf(symbol.Declaration) : null) ?? symbol;
        var (places, word) = this.PlacesOf(declared);
        number = this.Row(declared.Declaration, KindOf(declared), places, word);
        this.sources[number] = (declared.Declaration, declared);
        this.numbers.Add(symbol, number);
        return number;
    }

    // A declaration that no symbol has: its place tells it, and without one it is none.
    private int Row(Koto declaration, NameKind kind, NamePlace[] places) => places.Length == 0 ? -1 : this.Row(declaration, kind, places, null);

    // The first place and the word tell a declaration, a module's own Name its module; one without a place is a row of its own.
    private int Row(Koto declaration, NameKind kind, NamePlace[] places, string? word)
    {
        var module = ModuleOf(this.query.Compilation, declaration.CodeContext.SourceModule);
        var key = (module, places.Length == 0 ? default : places[0], word);
        if (!this.rows.TryGetValue(key, out var number) || (places.Length == 0 && kind != NameKind.Module))
        {
            number = this.declarations.Count;
            this.declarations.Add(new(module, kind, places, word));
            this.sources.Add((declaration, null));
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
                return (uint)symbol.Slot < (uint)function.Parameters.Count
                    ? (this.Places(function, function.Parameters[symbol.Slot]), null)
                    : (this.Written(this.query.SymbolOf(function)), symbol.Name);
            case PropertyAccessorKoto accessor when symbol.Kind == BindingSymbolKind.Parameter:
                // Without a head it is made at the accessor's own word.
                return this.Written(accessor, [(symbol.Name == "self" ? accessor.ParameterNames.Receiver : accessor.ParameterNames.Value, symbol.Name)]) is { Length: > 0 } head ? (head, null)
                    : (this.Written(accessor), symbol.Name);
            case PropertyAccessorKoto accessor:
                return (this.Written(accessor), accessor.AccessorText);
            case GenericParameterKoto { SemanticsParameter: { } binder } generic when symbol.Kind == BindingSymbolKind.SemanticsParameter:
                return (this.AndLater(this.Written(generic, [(new(generic.Span.Start, binder.Length), binder)]), generic, binder), null);
            case GenericParameterKoto generic:
                return (this.AndLater(this.Written(symbol), generic, generic.Identifier), null);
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

    private NamePlace[] Places(FunctionKoto function, FunctionParameterKoto parameter)
        => this.Written(function, [(parameter.InternalNameSpan, parameter.InternalName), (parameter.ExternalNameSpan, parameter.ExternalName)]);

    // SPEC 6.1.2: with the places of the later headers of a container in parts.
    private NamePlace[] AndLater(NamePlace[] places, Koto of, string name)
        => this.query.SymbolOf(of) is { } symbol && this.later.TryGetValue((symbol, name), out var more) ? [.. places, .. more] : places;

    // An accessor has no Name: its word stands for it.
    private NamePlace[] Written(PropertyAccessorKoto accessor)
        => this.Written(accessor, [(new(accessor.CodeContext.SourceDocument?.SourceText.IndexOf(accessor.AccessorText, accessor.Span.Start, StringComparison.Ordinal) ?? 0, accessor.AccessorText.Length), accessor.AccessorText)]);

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
