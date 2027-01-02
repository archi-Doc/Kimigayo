// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Checking;

#pragma warning disable SA1402 // The list of written Names and its records are one unit.
#pragma warning disable SA1600

// What a written Name is: it stands at a place of its own declaration (Declares), or Binding decided that it means one (Uses), or it names
// none, and why. OneOf: a function's Name that selected nothing of several; the token has an entry for each of them. Given: the language
// gives it (an array's length), no failure. Failed: Binding looked and found nothing, or a failure before it kept Binding from looking, which the state
// does not part. Syntax: it stands for a syntax error. Limit: of a question alone (HoverBuilder.Ask), whose answer passes a limit.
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

// Where a Name is written. A document is its identity: its SourceDocument is another object in another unit or state.
internal readonly record struct NamePlace(SourceIdentity Document, SourceSpan Name);

// A declaration, which its places tell, in any order: a struct in parts has several, `count as n` two. Word: what the language makes at its
// owner's place (`init` of a struct that writes none, `self` of a constructor). A module's own Name has no place and no word.
internal sealed record NameDeclaration(string Module, NamePlace[] Places, string? Word)
{
    // Whether two units, or two states once the places of one are carried over the edits between them, mean the same declaration.
    internal bool IsSame(NameDeclaration other)
        => this.Module == other.Module && this.Word == other.Word && (this.Places.Length == 0 ? other.Places.Length == 0 : this.Places.Any(other.Places.Contains));
}

// Names: the declaration, by its number in WrittenNames.Declarations, or -1. Through: what an alias stands for, or a specialization's
// original. Node: the Name's own, or null where it has none.
internal readonly record struct WrittenName(NamePlace Place, NameState State, int Names = -1, int Through = -1, Koto? Node = null)
{
    // Whether it is the callee of a call, `f(..)`, `v.m(..)` or `(f)(..)`.
    internal bool IsCallee => this.Node is { } node && WrittenNames.CallOf(WrittenNames.Effective(node)) is not null;
}

/// <summary>Owns the rule of a written use: every Name that the bound text of a program writes, with the declaration it names, each document's in
/// the order of the text. It reads Binding through <see cref="SemanticQuery"/> alone and the parser's anchors.</summary>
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

    // In a later header of a container in parts: by the parameter, or for an Origin by the container.
    private readonly Dictionary<(BindingSymbol Of, string Name), List<NamePlace>> later = [];

    // The Names that no node of their own holds, where the parser anchored them: by the place of the syntax, an argument for its label.
    private readonly Dictionary<(SourceDocument Source, SourceSpan Syntax, Compilation.HoverToken Role), SourceSpan> tokens = [];

    private List<WrittenName>? names;

    internal WrittenNames(SemanticQuery query)
    {
        this.query = query;
        foreach (var anchor in query.Compilation.HoverAnchors)
        {
            if (anchor.Role == Compilation.HoverToken.Own)
            {
                this.Fragment(anchor);
            }
            else if (anchor.Role == Compilation.HoverToken.Later && this.DocumentOf(anchor.Source) is { } document && query.SymbolOf(anchor.Syntax) is { } of)
            {
                var key = (of, anchor.Source.SourceText.Substring(anchor.Token.Start, anchor.Token.Length));
                (CollectionsMarshal.GetValueRefOrAddDefault(this.later, key, out _) ??= []).Add(new(document, anchor.Token));
            }
        }
    }

    /// <summary>Gets every Name, formed by one walk when it is first asked for: Hover's index reads the places of declarations alone.</summary>
    internal IReadOnlyList<WrittenName> Names => this.names ??= this.Read();

    // Complete once the Names are read.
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

    // The call of which a path is the callee, also in a group.
    internal static InvocationKoto? CallOf(Koto path)
    {
        while (path.Parent is ParenthesizedKoto)
        {
            path = path.Parent;
        }

        return path.Parent is InvocationKoto call && ReferenceEquals(call.Method, path) ? call : null;
    }

    // The Name at the end of a path.
    internal static Koto? NameOf(Koto? syntax) => syntax switch
    {
        IdentifierNameKoto or TypeSemanticsKoto { Type: null } or SyntaxFormKoto { Akind: KotoKind.ConstructorReference } => syntax,
        MemberAccessKoto member => NameOf(member.Right),
        GenericsKoto { Identifier: var identifier } => NameOf(identifier),
        _ => null,
    };

    // The Name that a node is, where the text at its place spells it: a synthesized node's does not, and the base call that a constructor omits has the
    // signature as its place.
    internal static (SourceDocument Source, SourceSpan Span, string Text)? TokenOf(Koto node)
    {
        (SourceSpan Span, string Text) name = node switch
        {
            BaseReferenceKoto => (node.Span, "base"),
            IdentifierNameKoto { IdentifierName: not "_", Parent: not AttributeKoto } identifier => (node.Span, identifier.IdentifierName),
            TypeSemanticsKoto { Type: null, IsNamedType: true, Identifier: not "_" } type when !IsOperation(type) => (new(node.Span.Start, type.Identifier.Length), type.Identifier),
            TypeSemanticsKoto { Type: not null, IsTransparentWrapper: false, SemanticsKind: SemanticsKind.Parameter, SemanticsParameter: { } binder } => (new(node.Span.Start, binder.Length), binder),
            SyntaxFormKoto { Akind: KotoKind.ConstructorReference } constructor => (node.Span, constructor.Word),
            _ => default,
        };
        return node.CodeContext.SourceDocument is { } source && Spells(source, name.Span, name.Text) ? (source, name.Span, name.Text) : null;
    }

    // What a row stands for, as long as the analysis is there.
    internal (Koto Declaration, BindingSymbol? Symbol) SourceOf(int number) => this.sources[number];

    // The anchors of a declaration's Name, one for each of its parts.
    internal IReadOnlyList<Compilation.HoverAnchor> Fragments(BindingSymbol? symbol) => symbol is null ? [] : this.fragments.GetValueOrDefault(symbol) ?? [];

    internal NameDeclaration DeclarationOf(BindingSymbol symbol) => this.declarations[this.NumberOf(symbol)];

    // Where the Name of what a symbol stands for is written, or the word that it is made of at its owner's place.
    internal (NamePlace[] Places, string? Word) PlacesOf(BindingSymbol symbol)
    {
        switch (symbol.Declaration)
        {
            case FunctionKoto function when symbol.Kind == BindingSymbolKind.Parameter:
                // Its function declares a parameter at its slot (Binding.DeclareParameter). A constructor's `self` has none.
                return (uint)symbol.Slot < (uint)function.Parameters.Count ? (this.Places(function, function.Parameters[symbol.Slot]), null) : (this.Written(this.query.SymbolOf(function)), symbol.Name);
            case PropertyAccessorKoto accessor:
                // It has no Name, so its word stands for it, and for its `self` and `value` where it writes no head.
                var head = symbol.Kind != BindingSymbolKind.Parameter ? [] : this.Written(accessor, symbol.Name == "self" ? accessor.ParameterNames.Receiver : accessor.ParameterNames.Value, symbol.Name);
                var start = accessor.CodeContext.SourceDocument?.SourceText.IndexOf(accessor.AccessorText, accessor.Span.Start, StringComparison.Ordinal) ?? 0;
                return head.Length != 0 ? (head, null) : (this.Written(accessor, new(start, accessor.AccessorText.Length), accessor.AccessorText), symbol.Name);
            case GenericParameterKoto { SemanticsParameter: { } binder } generic when symbol.Kind == BindingSymbolKind.SemanticsParameter:
                return (this.AndLater(this.Written(generic, new(generic.Span.Start, binder.Length), binder), generic, binder), null);
            case GenericParameterKoto generic:
                return (this.AndLater(this.Written(symbol), generic, generic.Identifier), null);
            case LengthParameterKoto length:
                return (this.Written(length, new(length.Span.End - length.Identifier.Length, length.Identifier.Length), length.Identifier), null);
            case VariableKoto { NameKoto: var name } variable:
                return (this.Written(variable, name.Span, name.IdentifierName), symbol.Kind == BindingSymbolKind.Storage ? symbol.Name : null);
            case IdentifierNameKoto name:
                return (this.Written(name, name.Span, name.IdentifierName), null);
            case SyntaxFormKoto { Akind: KotoKind.BindingPattern, Operands: [IdentifierNameKoto name, ..] }:
                return (this.Written(name, name.Span, name.IdentifierName), null);
            case FunctionKoto { IsImplicitConstructor: true, Parent: { } owner }:
                return (this.Written(this.query.SymbolOf(owner)), symbol.Name);
            default:
                var places = this.Written(symbol);
                return (places, places.Length != 0 || symbol.Declaration is GroupKoto { IsRoot: true } ? null : symbol.Name);
        }
    }

    private static bool Spells(SourceDocument source, SourceSpan span, string? text)
        => span.Length != 0 && span.End <= source.SourceText.Length && source.AsSpan().Slice(span.Start, span.Length).SequenceEqual(text);

    // Whether a word stands behind `@` as the operation, `x@move`, `x@swap(y)`, `x@wrap<T>`: a Type may be named like one.
    private static bool IsOperation(TypeSemanticsKoto word)
        => word.Parent is ConversionKoto or InvocationKoto ? word.BareOperation is not null
            : word.Parent is GenericsKoto { Parent: TypeSemanticsKoto { ConversionOperation: not null } } conversion && ReferenceEquals(conversion.Identifier, word);

    private static bool InSelector(Koto? syntax)
    {
        while (syntax is not (null or EffectBoundKoto))
        {
            syntax = syntax.Parent;
        }

        return syntax is not null;
    }

    // Whether a path stands at the right of an `is`, through `and`, `or`, `not` and groups alone: what is spelled like a word of the Semantics is that
    // word there (SPEC F.3.2).
    private static bool IsRequired(Koto path)
    {
        while (path.Parent is ParenthesizedKoto or UnaryKoto { Akind: KotoKind.Not } or BinaryKoto { Akind: KotoKind.And or KotoKind.Or })
        {
            path = path.Parent;
        }

        return path.Parent is IsKoto { Right: var right } && ReferenceEquals(right, path);
    }

    private OriginEntries? EntriesOf(Koto node) => node switch
    {
        TypeSemanticsKoto type => type.OriginEntries,
        OriginApplicationKoto application => application.OriginEntries,
        _ => this.query.HeaderOf(node),
    };

    // A place of a declaration's Name, which ends what the parser anchored: `rootgroup A.B` (SPEC 6.1.1) writes that of the group around it too.
    private void Fragment(Compilation.HoverAnchor anchor)
    {
        if (this.query.SymbolOf(anchor.Syntax) is not { } symbol || !ReferenceEquals(symbol.Declaration, anchor.Syntax) || anchor.Token.Length < symbol.Name.Length)
        {
            return;
        }

        var name = new SourceSpan(anchor.Token.End - symbol.Name.Length, symbol.Name.Length);
        if (Spells(anchor.Source, name, symbol.Name))
        {
            (CollectionsMarshal.GetValueRefOrAddDefault(this.fragments, symbol, out _) ??= new(1)).Add(anchor with { Token = name });
        }

        if (name.Start != anchor.Token.Start && anchor.Syntax is GroupKoto { Parent: { } around })
        {
            var path = anchor.Source.AsSpan()[anchor.Token.Start..name.Start].TrimEnd(" .");
            this.Fragment(anchor with { Syntax = around, Token = new(anchor.Token.Start, path.Length) });
        }
    }

    private List<WrittenName> Read()
    {
        foreach (var anchor in this.query.Compilation.HoverAnchors)
        {
            if (anchor.Role == Compilation.HoverToken.Label || anchor.Syntax is CaptureKoto or LabeledKoto or JumpKoto)
            {
                this.tokens[(anchor.Source, anchor.Syntax.Span, anchor.Role)] = anchor.Token;
            }
        }

        var nodes = this.query.BoundNodes;
        for (var i = 0; i < nodes.Count; i++)
        {
            this.Walk(nodes[i]);
        }

        // Every declaration has its row, used or not, and every place of a row declares it.
        foreach (var symbol in this.query.Declarations)
        {
            this.Declare(symbol);
        }

        // A later header's Name that is not the first header's declares nothing, and what stands at a place of a row is dropped below.
        this.walked.AddRange(this.later.Values.SelectMany(static x => x).Select(static x => new WrittenName(x, NameState.Failed)));

        for (var i = 0; i < this.declarations.Count; i++)
        {
            if (this.declarations[i] is { Word: null } row)
            {
                this.walked.AddRange(row.Places.Select(x => new WrittenName(x, NameState.Declares, i)));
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

        this.walked.Clear();
        return names;
    }

    private void Walk(Koto node)
    {
        // A word behind `$` is the compiler's, what is written in its call is not.
        if (TokenOf(node) is { } name && (CallOf(node) ?? node).Parent is not MacroKoto && this.DocumentOf(name.Source) is { } document)
        {
            this.Name(node, new(document, name.Span), name.Text);
        }

        foreach (var entry in this.EntriesOf(node)?.Items ?? [])
        {
            if (entry is { Kind: OriginEntryKind.Declaration, Value: IdentifierNameKoto { IdentifierName: not "_" } declared })
            {
                this.Row(declared, this.Written(declared, declared.Span, declared.IdentifierName));
            }

            if (entry.Slot is { } slot)
            {
                // SPEC 15.3.1: a slot in braces after a Type's Name is an Origin that the Type declares.
                var type = (this.query.SymbolOf(node) ?? this.query.TypeOf(node)?.Symbol)?.Declaration is { } declaration ? this.query.SymbolOf(declaration) : null;
                var at = type is null ? -1 : this.query.OriginSlotOf(type, slot);
                this.Use(node, new(entry.Span.Start, slot.Length), slot, at < 0 ? -1 : this.OriginRow(type!.Declaration, type.Schema!.Origins[at].Span, slot));
            }
        }

        switch (node)
        {
            case FunctionTypeKoto { InputNames: { } inputs }:
                foreach (var input in inputs)
                {
                    this.Row(node, this.Written(node, input.Span, input.Name));
                }

                break;
            case InvocationKoto call:
                for (var i = 0; i < call.ArgumentNodes.Count; i++)
                {
                    if (call.GetArgumentLabel(i) is { } label && this.TokenOf(call.ArgumentNodes[i], Compilation.HoverToken.Label) is { } at)
                    {
                        this.Use(call, at, label, this.Labeled(call, label));
                    }
                }

                break;
            case CaptureKoto { Parent: FunctionKoto owner } capture when this.TokenOf(capture) is { } at:
                var source = this.Captured(this.query.CapturesOf(owner).FirstOrDefault(x => x.Environment.Name == capture.Name).Source);
                this.Use(capture, at, capture.Name, source is null ? -1 : this.NumberOf(source));
                break;
            case LabeledKoto labeled:
                this.LabelRow(labeled);
                break;
            case EffectBoundKoto effect:
                effect.VisitChildren(new SelectorNames(this)); // Of a selector the list of bound nodes has the Type arguments alone.
                break;
            case JumpKoto { Label: { } label } jump when this.TokenOf(jump) is { } at:
                this.Use(jump, at, label, this.LabelRow(this.query.JumpTargetOf(jump)?.Parent as LabeledKoto));
                break;
            case PropertyAccessorKoto accessor when accessor.Parent is { } parent && this.query.SymbolOf(parent)?.Property is { } property:
                // The parameters that its head writes are no declarations of the list below.
                var bound = accessor.AccessorKind == PropertyAccessorKind.Get ? property.Getter : property.Setter;
                foreach (var symbol in (BindingSymbol?[])[bound.SelfSymbol, bound.ValueSymbol])
                {
                    _ = symbol is null ? -1 : this.NumberOf(symbol);
                }

                break;
        }
    }

    private SourceSpan? TokenOf(Koto syntax, Compilation.HoverToken role = Compilation.HoverToken.Own)
        => syntax.CodeContext.SourceDocument is { } source && this.tokens.TryGetValue((source, syntax.Span, role), out var token) ? token : null;

    private void Name(Koto node, NamePlace place, string text)
    {
        var (path, symbol) = (Effective(node), this.query.SymbolOf(node));
        IReadOnlyList<BindingSymbol> means = symbol switch
        {
            null => [],
            { Kind: BindingSymbolKind.Capture } => this.Captured(symbol) is { } source ? [source] : [],
            { Kind: BindingSymbolKind.Function } => this.Functions(path, symbol),
            _ => [symbol],
        };
        int[] numbers = [.. means.Select(this.NumberOf)];
        if (this.query.AliasOf(path) is { } alias)
        {
            var (names, through) = (this.NumberOf(this.query.SymbolOf(alias)!), numbers is [var only] ? only : -1);
            this.walked.Add(new(place, NameState.Uses, names, through == names ? -1 : through, node));
        }
        else if (symbol is not null)
        {
            this.Add(place, node, numbers);
        }
        else if (node is IdentifierNameKoto name && this.query.OriginOf(name) is not null)
        {
            if (text != "static")
            {
                this.Add(place, node, this.query.OriginNameOf(name) is { } found ? this.OriginRow(found.At, found.Name, text) : -1);
            }
        }
        else if (this.Unnamed(path) is var state && !(SemanticsMaskHelper.TryParse(text, out SemanticsMask _) && (state == NameState.Given || IsRequired(path))))
        {
            this.walked.Add(new(place, state, Node: node));
        }
    }

    private NameState Unnamed(Koto path)
        => this.query.IsRecovery(path) ? NameState.Syntax
            : this.query.StateOf(path) == BindingState.Resolved && !InSelector(path) ? NameState.Given : NameState.Failed; // A selector's nodes complete with a refused item too.

    // The variable that a capture holds, out through each function expression between.
    private BindingSymbol? Captured(BindingSymbol? symbol)
    {
        while (symbol is { Kind: BindingSymbolKind.Capture, Declaration: FunctionKoto function })
        {
            var held = symbol;
            symbol = this.query.CapturesOf(function).FirstOrDefault(x => ReferenceEquals(x.Environment, held)).Source;
        }

        return symbol;
    }

    // The functions that a Name stands for, whose node has `head`: the one that the pass selected, by the call, also where a part of it failed afterwards, or by
    // the use of a function as a value; else those of its group, of which `head` is one.
    private IReadOnlyList<BindingSymbol> Functions(Koto path, BindingSymbol head)
    {
        var call = CallOf(path);
        return call is not null && this.query.CallOf(call) is null && this.query.SelectedBy(call) is { } selected ? [selected]
            : this.query.StateOf(call ?? path) != BindingState.Resolved && this.query.FunctionsAt(path) is { Count: > 0 } group ? group : [head];
    }

    // SPEC 7.2.2: a label names a parameter of the function that the call selected, by its external Name, or of each that could be meant.
    private int[] Labeled(InvocationKoto call, string label)
    {
        var path = call.Method;
        while (path is ParenthesizedKoto group)
        {
            path = group.Operand;
        }

        return NameOf(path) is not { } callee || this.query.SymbolOf(callee) is not { Kind: BindingSymbolKind.Function } head ? []
            : [.. from candidate in this.Functions(Effective(callee), head)
                  let function = candidate.Declaration as FunctionKoto
                  let parameter = function?.Parameters.FirstOrDefault(x => x.ExternalName == label)
                  where parameter is not null
                  select this.Row(function, this.Places(function, parameter))];
    }

    // A Name that stands in `node` and has no node of its own.
    private void Use(Koto node, SourceSpan token, string text, params ReadOnlySpan<int> means)
    {
        foreach (var place in this.Written(node, token, text))
        {
            this.Add(place, null, means);
        }
    }

    // An entry for each declaration that the Name at a place can mean; of none, that it failed.
    private void Add(NamePlace place, Koto? node, params ReadOnlySpan<int> means)
    {
        if (means is [] or [< 0])
        {
            this.walked.Add(new(place, NameState.Failed, Node: node));
            return;
        }

        foreach (var number in means)
        {
            var declares = this.declarations[number] is { Word: null } row && row.Places.Contains(place);
            this.walked.Add(new(place, means.Length > 1 ? NameState.OneOf : declares ? NameState.Declares : NameState.Uses, number, Node: node));
        }
    }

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
            var through = this.NumberOf(specialized);
            this.walked.AddRange(this.declarations[number].Places.Select(x => new WrittenName(x, NameState.Declares, number, through)));
        }
    }

    private SourceIdentity? DocumentOf(SourceDocument source)
        => this.documents.TryGetValue(source, out var document) ? document : this.documents[source] = SourceIdentity.TryFromPath(source.Path, out var identity) ? identity : null;

    private int NumberOf(BindingSymbol symbol)
    {
        if (!this.numbers.TryGetValue(symbol, out var number))
        {
            // `Self` names its declaration, in a Contract the Contract; a guard's candidate is the pattern's variable.
            var declared = symbol.SelfOf ?? (symbol.Kind == BindingSymbolKind.PatternCandidate ? this.query.SymbolOf(symbol.Declaration) : null) ?? symbol;
            var (places, word) = this.PlacesOf(declared);
            this.numbers.Add(symbol, number = this.Row(declared.Declaration, places, word, declared));
        }

        return number;
    }

    private int LabelRow(LabeledKoto? labeled)
        => labeled is not null && this.TokenOf(labeled) is { } token ? this.Row(labeled, this.Written(labeled, token, labeled.Label)) : -1;

    private int OriginRow(Koto declaration, SourceSpan span, string name)
        => this.Row(declaration, this.AndLater(this.Written(declaration, span, name), declaration, name));

    // The first place and the word tell a declaration, a module's own Name its module; a word without a place is a row of its own. What no symbol
    // has (an Origin, a label) is told by its place, and without one it is none.
    private int Row(Koto declaration, NamePlace[] places, string? word = null, BindingSymbol? symbol = null)
    {
        if (places.Length == 0 && symbol is null)
        {
            return -1;
        }

        var key = (ModuleOf(this.query.Compilation, declaration.CodeContext.SourceModule), places.FirstOrDefault(), word);
        if ((places.Length == 0 && word is not null) || !this.rows.TryGetValue(key, out var number))
        {
            number = this.rows[key] = this.declarations.Count;
            this.declarations.Add(new(key.Item1, places, word));
            this.sources.Add((declaration, symbol));
        }
        else if (symbol is not null)
        {
            this.sources[number] = (declaration, symbol);
        }

        return number;
    }

    private NamePlace[] Places(FunctionKoto function, FunctionParameterKoto parameter)
    {
        var name = this.Written(function, parameter.InternalNameSpan, parameter.InternalName);
        return parameter.ExternalNameSpan == parameter.InternalNameSpan ? name : [.. name, .. this.Written(function, parameter.ExternalNameSpan, parameter.ExternalName)];
    }

    // SPEC 6.1.2: with the places of the later headers of a container in parts.
    private NamePlace[] AndLater(NamePlace[] places, Koto of, string name)
        => this.query.SymbolOf(of) is { } symbol && this.later.TryGetValue((symbol, name), out var more) ? [.. places, .. more] : places;

    private NamePlace[] Written(BindingSymbol? symbol)
        => [.. this.Fragments(symbol).Where(x => this.DocumentOf(x.Source) is not null).Select(x => new NamePlace(this.DocumentOf(x.Source)!.Value, x.Token))];

    // The place of a Name that the text spells there, or none.
    private NamePlace[] Written(Koto node, SourceSpan span, string? text)
        => node.CodeContext.SourceDocument is { } source && Spells(source, span, text) && this.DocumentOf(source) is { } document ? [new(document, span)] : [];

    private sealed class SelectorNames(WrittenNames names) : KotoVisitor
    {
        public override void Visit(Koto node)
        {
            names.Walk(node);
            node.VisitChildren(this);
        }
    }
}
