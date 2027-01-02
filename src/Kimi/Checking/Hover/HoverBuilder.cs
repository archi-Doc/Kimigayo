// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text;
using Kimi.Compiler;
using Kimi.Compiler.Helper;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Kimi.Documentation;

namespace Kimi.Checking;

#pragma warning disable SA1204 // Keep the one-shot projection in execution order.

// This builder is local to optional post-check projection. Its dictionaries and all compiler references die together.
// It reads Binding only through SemanticQuery (docs/dev/COMPILER_ARCHITECTURE.md).
internal sealed partial class HoverBuilder(SemanticQuery query)
{
    private readonly Dictionary<Koto, HoverDeclaration> declarations = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Koto, HoverInfo?> descriptions = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Koto, List<DocumentationComment>> comments = new(ReferenceEqualityComparer.Instance);
    private readonly WrittenNames written = new(query);
    private readonly Dictionary<Kotonoha, HoverPlacement> placements = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<(BoundType Type, BindingScope Scope), ConstraintProof> copies = new();
    private readonly Dictionary<BoundType, HoverDeclaration> builtinTypes = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<BoundType, string> typeNames = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, HoverKey> identities = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<(HoverDeclaration Declaration, BoundType Type, ConstraintProof Copy), HoverInfo> typeDescriptions = new();
    private readonly Dictionary<SourceDocument, Dictionary<SourceSpan, Candidate>> documents = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<string> syntaxErrorSources = new(SourceIdentity.PathComparer);
    private readonly HashSet<string> documentationErrorSources = new(SourceIdentity.PathComparer);
    private readonly List<EffectHover> legacyEffects = [];
    private readonly Dictionary<(string Operation, bool Full), HoverInfo> operations = new();
    private HoverBudget budget = new(maximumWork: 4 * HoverLimits.Work);

    internal WrittenNames Written => this.written;

    internal static HoverSnapshot Create(Compilation compilation) => AtSite(compilation, () => Open(compilation.Semantics).Build());

    /// <summary>The builder of a checked program, kept with its analysis for questions about one Name each (<see cref="Ask(WrittenName)"/>).</summary>
    /// <param name="compilation">The checked program.</param>
    /// <returns>The builder.</returns>
    internal static HoverBuilder Open(Compilation compilation) => AtSite(compilation, () =>
    {
        var builder = Open(compilation.Semantics);
        _ = builder.written.Names; // They are formed here, at the site, since only a question asks for them.
        return builder;
    });

    // What a written Name means, with Hover's facts, or null and why. Each question has its own limits, so that one that passes them takes no other answer away.
    internal (NameState State, HoverInfo? Info) Ask(WrittenName name) => this.Answer(name.State, () => this.Meaning(name));

    // The same of a declaration by its number, also of one that no Name declares, such as the `init` of a struct that writes none.
    internal (NameState State, HoverInfo? Info) Ask(int declaration) => this.Answer(NameState.Declares, () => this.Declared(declaration, null));

    private static HoverBuilder Open(SemanticQuery query)
    {
        if (query.Compilation.HoverFailure is { } failure)
        {
            throw new InvalidOperationException(failure);
        }

        var builder = new HoverBuilder(query);
        builder.ReadDocuments();
        return builder;
    }

    // A written callee shows its call, but one in a group itself; any other Name the path that it ends.
    private static Koto SyntaxOf(Koto name)
        => WrittenNames.Effective(name) is var path && WrittenNames.CallOf(path) is { } call && ReferenceEquals(call.Method, path) ? call : path;

    private static T AtSite<T>(Compilation compilation, Func<T> read)
    {
        // PLAN G651 U2b R5 (C-R3): the one editor entry to Binding's after-pass readers is a body site whose marks are dropped (a query
        // follows publication, SPEC 23.4).
        var site = compilation.Types.OpenBodySite(default);
        try
        {
            return read();
        }
        finally
        {
            _ = compilation.Types.CloseBodySite(site);
        }
    }

    private (NameState State, HoverInfo? Info) Answer(NameState state, Func<HoverInfo?> read)
    {
        this.budget = new(maximumWork: 4 * HoverLimits.Work);
        try
        {
            return (state, AtSite(query.Compilation, read));
        }
        catch (Exception ex) when (HoverLimits.OptionalHoverFailure(ex))
        {
            return (NameState.Limit, null);
        }
    }

    private void ReadDocuments()
    {
        var compilation = query.Compilation;
        foreach (var failedSource in compilation.DocumentationFailureSources)
        {
            this.documentationErrorSources.Add(failedSource.Path);
        }

        foreach (var source in compilation.Kotonoha.SourceDocuments)
        {
            if (!source.Path.StartsWith(SourceIdentity.BuiltInPrefix, StringComparison.Ordinal) &&
                (!source.IsTestOnly || compilation.IsTestBuild))
            {
                this.documents.TryAdd(source, []);
            }
        }

        var (sources, library) = compilation.BoundModules;
        foreach (var module in sources.Append(library))
        {
            foreach (var source in module.SourceDocuments)
            {
                if (compilation.Diagnostics.HasSyntaxErrors(source))
                {
                    this.syntaxErrorSources.Add(source.Path);
                }

                if (compilation.HasDocumentationFailure(source))
                {
                    this.documentationErrorSources.Add(source.Path);
                }
            }

            foreach (var source in module.DocumentationSources)
            {
                try
                {
                    if (compilation.HasDocumentationFailure(source.Source))
                    {
                        this.documentationErrorSources.Add(source.Source.Path);
                        continue;
                    }

                    foreach (var comment in source.Comments)
                    {
                        if (comment.IsSelected && comment.Declaration is { } declaration)
                        {
                            declaration = this.Canonical(declaration);
                            if (!this.comments.TryGetValue(declaration, out var list))
                            {
                                this.comments.Add(declaration, list = []);
                            }

                            list.Add(comment);
                        }
                    }
                }
                catch (Exception ex) when (HoverLimits.OptionalHoverFailure(ex))
                {
                    compilation.RecordDocumentationFailure(source.Source, ex.Message);
                    this.documentationErrorSources.Add(source.Source.Path);
                }
            }
        }
    }

    private HoverSnapshot Build()
    {
        // Explicit parser positions own their tokens. References supply names; selected direct calls augment those names.
        foreach (var anchor in query.Compilation.HoverAnchors)
        {
            // An associated Type is described at its Name's own node.
            if (anchor.Role == Compilation.HoverToken.Own && anchor.Syntax is not (IsKoto or SyntaxFormKoto { Akind: KotoKind.AssociatedType }))
            {
                this.Add(anchor.Source, anchor.Token, WrittenNames.Effective(anchor.Syntax), anchor.Syntax is ConversionKoto ? 4 : 2);
            }
        }

        this.IndexVariables();

        var nodes = query.BoundNodes;
        for (var i = 0; i < nodes.Count; i++)
        {
            // A Name owns no token of the parser's but a callee's and an expression's. Here Hover is silent where a question has an answer: at `base`, and where the
            // Name's syntax alone says nothing (Meaning instead of Describe would speak).
            if (WrittenNames.TokenOf(nodes[i]) is { } name && SyntaxOf(nodes[i]) is var syntax && (syntax is InvocationKoto || nodes[i] is IdentifierNameKoto and not BaseReferenceKoto))
            {
                this.Add(name.Source, name.Span, syntax, syntax is InvocationKoto ? 3 : 1);
            }
        }

        var result = new Dictionary<SourceIdentity, HoverDocument>(this.documents.Count);
        foreach (var document in this.documents)
        {
            var entries = new List<HoverEntry>(document.Value.Count);
            foreach (var candidate in document.Value)
            {
                if (candidate.Value.Info is { } info)
                {
                    entries.Add(new(candidate.Key, info));
                }
            }

            entries.Sort(static (a, b) => a.Span.Start.CompareTo(b.Span.Start));
            // Parser tokens cannot overlap. A conflicting projection is unavailable, never guessed by search order.
            for (var i = entries.Count - 1; i > 0; i--)
            {
                if (entries[i - 1].Span.End > entries[i].Span.Start)
                {
                    entries.RemoveAt(i);
                    entries.RemoveAt(i - 1);
                    i--;
                }
            }

            // A document no client can name (a path with NUL, an in-memory source) has no hover.
            if (SourceIdentity.TryFromPath(document.Key.Path, out var identity))
            {
                result.Add(identity, new(document.Key, entries.ToArray()));
            }
        }

        return new(this.legacyEffects.ToArray()) { Documents = result };
    }

    // By its syntax, as Hover shows it; a variable where it is declared, one of several functions, and what Hover has no words for by the declaration.
    private HoverInfo? Meaning(WrittenName name)
    {
        var byDeclaration = name.State == NameState.OneOf ||
            (name.State == NameState.Declares && this.written.SourceOf(name.Names).Symbol is { Kind: BindingSymbolKind.Local or BindingSymbolKind.Parameter });
        var syntax = name.Node is { } node && !byDeclaration ? SyntaxOf(node) : null;
        return (syntax is null ? null : this.Described(syntax)) ?? (name.Names < 0 ? null : this.Declared(name.Names, syntax));
    }

    private HoverInfo? Described(Koto syntax)
    {
        if (!this.descriptions.TryGetValue(syntax, out var info))
        {
            info = this.Describe(syntax);
            this.descriptions.Add(syntax, info);
        }

        return info;
    }

    // A declaration by itself. What Hover has no words for has its kind, its Name or header, its places, and its Type where it has one: a variable's at `use`, since a
    // captured one is a reference in the body of its closure, and a pattern's one in its guard.
    private HoverInfo Declared(int number, Koto? use)
    {
        var row = this.written.Declarations[number];
        var (declaration, symbol) = this.written.SourceOf(number);
        var isVariable = symbol is { Kind: BindingSymbolKind.Local or BindingSymbolKind.Parameter };
        var type = (isVariable && use is not null ? query.TypeOf(use) : null) ?? symbol?.Type;
        if (isVariable && type is not null && this.Variable(symbol!, type, use ?? declaration) is { } variable)
        {
            return variable;
        }

        var name = row.Word ?? (row.Places is [var place, ..] ? declaration.CodeContext.SourceDocument!.SourceText.Substring(place.Name.Start, place.Name.Length) : row.Module);
        (string Kind, string Header)? words = symbol switch
        {
            null => declaration switch
            {
                LabeledKoto => ("Label", "label " + name),
                FunctionKoto { OriginHeader: var header } when header is null || row.Places[0].Name.Start > header.Span.End => ("Parameter", name),
                _ => ("Origin", "origin " + name),
            },
            { Declaration: GroupKoto group } => group.IsRoot ? ("Module", "module " + name) : ("Group", Header(group)),
            { Kind: BindingSymbolKind.Local or BindingSymbolKind.Parameter } => (symbol.Kind == BindingSymbolKind.Local ? "Variable" : "Parameter", type is null ? name : name + ": " + this.TypeName(type)),
            { Kind: BindingSymbolKind.SemanticsParameter } => ("Semantics parameter", Header(declaration)),
            { Kind: BindingSymbolKind.LengthParameter } => ("Length parameter", Header(declaration)),
            { Kind: BindingSymbolKind.EnumCase } => ("Case", Header(declaration)),
            _ => null,
        };
        if (words is not { } said)
        {
            return this.Described(declaration) ?? new([this.Declaration(declaration)]);
        }

        HoverDeclaration declared = new(said.Kind, this.Owner(declaration), said.Header, [.. row.Places.Select(x => new HoverOrigin(row.Module, x.Document.Value, x.Name))], []);
        return type is null ? new([declared]) : new([declared], this.TypeName(type), this.Copy(type, declaration), this.Semantics(type), TypeIdentity: this.TypeIdentity(type));
    }

    private Koto Canonical(Koto declaration)
        => declaration is StructKoto && query.SymbolOf(declaration) is { } symbol ? symbol.Declaration : declaration;

    private static bool IsDeclaration(Koto node)
        => node is StructKoto or EnumKoto or ContractKoto or PropertyKoto or GenericParameterKoto or AliasKoto { Name: not null } or FunctionKoto { IsAnonymous: false };

    private BindingSymbol? ReferenceSymbol(Koto syntax) => syntax switch
    {
        TypeSemanticsKoto { IsTransparentWrapper: true, Type: { } inner } => this.ReferenceSymbol(inner) ?? query.SymbolOf(syntax),
        OriginApplicationKoto application => this.ReferenceSymbol(application.Type) ?? query.SymbolOf(syntax),
        GenericsKoto { Identifier: var identifier } => query.SymbolOf(syntax) ?? this.ReferenceSymbol(identifier),
        _ => query.SymbolOf(syntax),
    };

    private void Add(SourceDocument source, SourceSpan span, Koto syntax, int priority)
    {
        this.budget.Charge();
        if (!this.documents.TryGetValue(source, out var entries) || span.Length == 0 || span.End > source.SourceText.Length)
        {
            return;
        }

        if (entries.TryGetValue(span, out var existing))
        {
            if (existing.Priority > priority || ReferenceEquals(existing.Syntax, syntax))
            {
                return;
            }

            if (existing.Priority == priority)
            {
                entries[span] = new(syntax, null, priority);
                return;
            }
        }

        entries[span] = new(syntax, this.Described(syntax), priority);
    }

    private HoverInfo? Describe(Koto syntax)
    {
        if (syntax is ConversionKoto { Right: TypeSemanticsKoto { HoverOperation: { } operation } target } && !query.IsRecovery(target))
        {
            var full = target.Type is not null;
            if (!this.operations.TryGetValue((operation, full), out var operationInfo))
            {
                var header = "@" + operation + (target.ConversionOperation is not null ? "<U>" : full ? "/T" : string.Empty);
                operationInfo = new([new("Operation", string.Empty, header, [], [], Facts: new(HoverExplanations.Operation(operation, full)))], TypeIdentity: new("operation;" + header, []));
                this.operations.Add((operation, full), operationInfo);
            }

            return operationInfo;
        }

        if (query.IsRecovery(syntax) || (query.StateOf(syntax) != BindingState.Resolved && !IsDeclaration(syntax)))
        {
            return null;
        }

        var symbol = this.ReferenceSymbol(syntax);
        if (syntax is InvocationKoto invocation)
        {
            return this.VariableCall(invocation, this.Call(invocation));
        }

        if (symbol is { Kind: BindingSymbolKind.Local or BindingSymbolKind.Parameter, Type: { } variableType })
        {
            return this.Variable(symbol, query.TypeOf(syntax) ?? variableType, syntax);
        }

        if ((syntax as AliasKoto ?? query.AliasOf(syntax)) is { } alias)
        {
            var written = this.Declaration(alias);
            return query.AliasTypeOf(alias, syntax) is { } completed ? this.TypeDescription(written, completed, syntax) : new([written]);
        }

        var declaration = IsDeclaration(syntax) ? syntax : symbol?.Declaration;
        if (symbol?.Kind == BindingSymbolKind.AssociatedType && syntax.Parent is IsKoto { IsAssociatedConstraint: true } specification &&
            ReferenceEquals(specification.Left, syntax))
        {
            declaration = specification;
        }

        if (declaration is ContractKoto)
        {
            // A written Self in a Contract selects the Contract's Self Type parameter (SPEC 9.1), shown as its Contract (SelfOf).
            return (symbol?.SelfOf ?? symbol)?.Contract is not null ? new([this.Declaration(declaration)]) : null;
        }

        if (symbol?.Kind is BindingSymbolKind.Function or BindingSymbolKind.Property)
        {
            if (syntax is FunctionKoto { IsOverride: true } implementation && query.TryGetVirtualOverride(implementation, out var entry))
            {
                return new([this.Declaration(implementation), this.Declaration(entry.Slot.Original)], TypeIdentity: this.TypeIdentity(symbol.Type));
            }

            if (syntax is not FunctionKoto && declaration is FunctionKoto function)
            {
                declaration = query.SpecializationOriginal(function) ?? function;
            }

            return symbol.Type is not null && declaration is not null
                ? new(
                    [this.Declaration(declaration)],
                    Call: query.TypeOf(syntax) is { Kind: BoundTypeKind.FunctionItem } item && declaration is FunctionKoto { IsVirtual: true } slot ? this.VirtualItem(null, item, slot) : null,
                    TypeIdentity: this.TypeIdentity(query.TypeOf(syntax) ?? symbol.Type)) : null;
        }

        if (symbol is not null && symbol.Kind is not (BindingSymbolKind.Type or BindingSymbolKind.TypeParameter or BindingSymbolKind.SemanticsTarget or BindingSymbolKind.AssociatedType) &&
            !(symbol.Kind == BindingSymbolKind.SemanticsParameter && syntax is TypeSemanticsKoto { Type: not null }))
        {
            return null;
        }

        var isType = syntax is TypeKoto or GenericsKoto or OriginApplicationKoto ||
            symbol?.Kind is BindingSymbolKind.Type or BindingSymbolKind.TypeParameter or BindingSymbolKind.SemanticsTarget or BindingSymbolKind.AssociatedType;
        if (!isType || symbol?.Kind == BindingSymbolKind.LengthParameter ||
            (symbol?.Kind == BindingSymbolKind.SemanticsParameter && syntax is not TypeSemanticsKoto { Type: not null }) ||
            query.TypeOf(syntax) is not { } type)
        {
            return null;
        }

        if (symbol is null && syntax is TypeSemanticsKoto { Type: null, Identifier: not "Self" } simple &&
            (type.Kind != BoundTypeKind.Primitive || simple.Identifier != type.Name))
        {
            return null;
        }

        if (syntax is StructKoto or EnumKoto && symbol is not null)
        {
            type = query.SelfType(symbol);
        }

        if (declaration is not (StructKoto or EnumKoto or GenericParameterKoto) && symbol?.Kind != BindingSymbolKind.AssociatedType)
        {
            declaration = type.Symbol?.Declaration;
        }

        var declared = declaration is null || (declaration is not (StructKoto or EnumKoto or GenericParameterKoto) && symbol?.Kind != BindingSymbolKind.AssociatedType)
            ? this.Builtin(type)
            : this.Declaration(declaration);
        return this.TypeDescription(declared, type, syntax);
    }

    // The completed Type of `syntax` below the declaration that names it.
    private HoverInfo TypeDescription(HoverDeclaration declared, BoundType type, Koto syntax)
    {
        var copy = this.Copy(type, syntax);
        if (!this.typeDescriptions.TryGetValue((declared, type, copy), out var info))
        {
            info = new([declared], this.TypeName(type), copy, this.Semantics(type), TypeIdentity: this.TypeIdentity(type));
            this.typeDescriptions.Add((declared, type, copy), info);
        }

        return info;
    }

    private HoverDeclaration Builtin(BoundType type)
    {
        if (!this.builtinTypes.TryGetValue(type, out var declaration))
        {
            declaration = new("Built-in type", string.Empty, this.TypeName(type), [], []);
            this.builtinTypes.Add(type, declaration);
        }

        return declaration;
    }

    private HoverDeclaration Declaration(Koto syntax)
    {
        syntax = this.Canonical(syntax);
        if (this.declarations.TryGetValue(syntax, out var result))
        {
            return result;
        }

        var kind = syntax switch
        {
            ContractKoto => "Contract",
            StructKoto or EnumKoto => "Type",
            PropertyKoto => "Property",
            FunctionKoto => "Function",
            GenericParameterKoto => "Type parameter",
            AliasKoto => "Alias",
            _ => "Associated type",
        };
        var owner = this.Owner(syntax);
        var source = syntax.CodeContext.SourceDocument;
        var generated = syntax is FunctionKoto { IsGenerated: true } or FunctionKoto { IsImplicitConstructor: true };
        var origins = generated ? [] : IsDeclaration(syntax) && this.written.Fragments(query.SymbolOf(syntax)) is { Count: > 0 } fragments
            ? fragments.Select(x => this.Origin(x.Syntax.CodeContext.SourceModule, x.Source, x.Token)).ToArray()
            : source is null ? [] : new HoverOrigin[] { this.Origin(syntax.CodeContext.SourceModule, source, syntax.Span) };
        Array.Sort(origins, static (a, b) =>
        {
            var result = string.CompareOrdinal(a.Project, b.Project);
            if (result == 0)
            {
                result = string.CompareOrdinal(a.Source, b.Source);
            }

            return result != 0 ? result : a.Name.Start.CompareTo(b.Name.Start);
        });
        var documentation = this.Documentation(syntax, out var projectionFailed);
        var deferred = source is not null && query.Compilation.Diagnostics.HasSyntaxErrors(source);
        var documentationFailed = projectionFailed || (source is not null && query.Compilation.HasDocumentationFailure(source));
        foreach (var origin in origins)
        {
            deferred |= this.syntaxErrorSources.Contains(origin.Source);
            documentationFailed |= this.documentationErrorSources.Contains(origin.Source);
        }

        var header = Header(syntax);
        if (syntax is GenericParameterKoto parameter && parameter.Parent is { } parent)
        {
            var parentDeclaration = this.Declaration(parent);
            result = new(kind, owner, header, origins, parentDeclaration.Documentation, parentDeclaration.DocumentationNotice, parameter.Identifier, this.Details(syntax));
        }
        else
        {
            var notice = documentationFailed ? (deferred ? "Documentation deferred: syntax errors\nDocumentation unavailable: collection failure" : "Documentation unavailable: collection failure") : deferred ? "Documentation deferred: syntax errors" : null;
            result = new(kind, owner, header, origins, documentation, notice, Facts: this.Details(syntax), ImplementationNote: syntax is FunctionKoto { IsSpecialization: true });
        }

        var role = syntax switch
        {
            FunctionKoto { IsVirtual: true } => HoverRole.Virtual,
            FunctionKoto { IsOverride: true } => HoverRole.Override,
            { Parent: ContractKoto } and not ContractKoto => HoverRole.Requirement,
            _ => HoverRole.None,
        };
        result = result with { Identity = this.DeclarationIdentity(syntax), Role = role };
        this.declarations.Add(syntax, result);
        return result;
    }

    private HoverDocumentation[] Documentation(Koto syntax, out bool failed)
    {
        failed = false;
        try
        {
            if (!this.comments.TryGetValue(syntax, out var selected))
            {
                return [];
            }

            var documentation = new List<HoverDocumentation>(selected.Count);
            var parameters = query.SymbolOf(syntax) is null ? [] : DocumentationMarkdown.Parameters(syntax);
            foreach (var comment in selected)
            {
                if (query.Compilation.HasDocumentationFailure(comment.Source))
                {
                    failed = true;
                    continue;
                }

                var location = comment.Owner;
                documentation.Add(new(comment.Source, comment.Span, comment.Indent, this.Project(syntax.CodeContext.SourceModule), location.LogicalName, location.ModId, location.AdditionOrder, comment.DeclarationSpan, parameters, this.Placement(syntax.CodeContext.SourceModule)));
            }

            documentation.Sort(static (a, b) =>
            {
                var result = string.CompareOrdinal(a.Project, b.Project);
                if (result == 0)
                {
                    result = (a.ModId is not null).CompareTo(b.ModId is not null);
                }

                if (result == 0)
                {
                    result = UnicodeNameHelper.ScalarOrder.Compare(a.ModId ?? a.LogicalName, b.ModId ?? b.LogicalName);
                }

                if (result == 0)
                {
                    result = a.AdditionOrder.CompareTo(b.AdditionOrder);
                }

                return result != 0 ? result : a.DeclarationSpan.Start.CompareTo(b.DeclarationSpan.Start);
            });
            return documentation.ToArray();
        }
        catch (Exception ex) when (HoverLimits.OptionalHoverFailure(ex))
        {
            query.Compilation.RecordDocumentationFailure(syntax.CodeContext.SourceDocument, ex.Message, invalidateSource: false);
            failed = true;
            return [];
        }
    }

    // A document's project and name are its own module's, the module it came from (CodeContext.SourceModule), which a cross-module
    // move keeps; a split declaration's fragment keeps its own document.
    private string Project(Kotonoha module)
        => WrittenNames.ModuleOf(query.Compilation, module);

    private HoverOrigin Origin(Kotonoha module, SourceDocument source, SourceSpan span)
        => new(this.Project(module), source.Path, span, module.HoverSourceName(source));

    private HoverPlacement Placement(Kotonoha module)
    {
        if (module.Syntax.IsLibrary)
        {
            return HoverPlacement.Unsupported;
        }

        if (!this.placements.TryGetValue(module, out var placement))
        {
            var files = new SortedDictionary<string, string?>(StringComparer.Ordinal);
            foreach (var source in module.DocumentationSources)
            {
                if (source.LogicalName is { } logical && Path.IsPathFullyQualified(source.Source.Path))
                {
                    if (files.TryGetValue(logical, out var existing) && !SourceIdentity.PathComparer.Equals(existing, source.Source.Path))
                    {
                        files[logical] = null; // Conflicting placement is unsupported, not an arrival-order choice.
                    }
                    else
                    {
                        files.TryAdd(logical, source.Source.Path);
                    }
                }
            }

            var root = module.Base;
            placement = new(Path.IsPathFullyQualified(root) ? root : null, files.ToArray());
            this.placements.Add(module, placement);
        }

        return placement;
    }

    private string Owner(Koto syntax)
    {
        var names = new List<string>();
        for (var parent = syntax.Parent; parent is not null; parent = parent.Parent)
        {
            if (query.SymbolOf(parent) is { Name.Length: > 0 } symbol && parent is not FunctionKoto { IsGenerated: true } && !symbol.Name.StartsWith('$'))
            {
                names.Add(symbol.Name);
            }
        }

        names.Reverse();
        if (syntax.Kotonoha.Name.Length != 0 && (names.Count == 0 || names[0] != syntax.Kotonoha.Name))
        {
            names.Insert(0, syntax.Kotonoha.Name);
        }

        return string.Join('.', names);
    }

    private HoverCall Selected(CallPlan call, Koto syntax)
    {
        var arguments = new string[call.TypeArguments.Length];
        for (var i = 0; i < arguments.Length; i++)
        {
            arguments[i] = call.TypeArguments[i] is { } type ? this.TypeName(type) : call.LengthArguments[i] is { } length ? query.LengthName(length, this.budget) : string.Empty;
        }

        return new(this.TypeName(call.ReturnType), arguments, this.Dispatch(call, syntax));
    }

    private string TypeName(BoundType type)
    {
        if (!this.typeNames.TryGetValue(type, out var name))
        {
            name = query.TypeName(type);
            this.budget.Charge(name.Length);
            this.typeNames.Add(type, name);
        }

        return name;
    }

    // Identity is a DAG, not an expanded serialization: nested/repeated Types and Origin expressions share children.
    // Each key's local strings are length-prefixed and tagged, and every binder uses stable source facts.
    private HoverKey TypeIdentity(BoundType? type)
    {
        using var guard = this.budget.Enter();
        if (type is null)
        {
            return HoverKey.Missing;
        }

        if (this.identities.TryGetValue(type, out var result))
        {
            return result;
        }

        var text = new StringBuilder("type;");
        text.Append((int)type.Kind).Append(',').Append((int)type.Semantics).Append(',').Append(type.Length).Append(';');
        AppendKey(text, type.Name);
        text.Append(type.Components.Count).Append(',').Append(type.OriginArguments.Count).Append(',').Append(type.LengthArguments.Length).Append(';');
        var parts = new HoverKey[4 + type.Components.Count + type.OriginArguments.Count + type.LengthArguments.Length];
        parts[0] = this.SymbolIdentity(type.Symbol);
        parts[1] = this.OriginIdentity(type.Origin);
        parts[2] = this.LengthIdentity(type.LengthExpression);
        // Hidden storage still depends on the complete static context, even when the public signature is unchanged.
        parts[3] = type.InstanceContext is { } context ? this.SubstIdentity(context) : HoverKey.Missing;
        var index = 4;
        foreach (var component in type.Components)
        {
            parts[index++] = this.TypeIdentity(component);
        }

        foreach (var argument in type.OriginArguments)
        {
            parts[index++] = this.OriginIdentity(argument);
        }

        foreach (var argument in type.LengthArguments)
        {
            parts[index++] = this.LengthIdentity(argument);
        }

        result = new(text.ToString(), parts);
        this.identities.Add(type, result);
        return result;
    }

    private HoverKey CallIdentity(CallPlan call)
    {
        var text = FormattableString.Invariant($"call;{call.TypeArguments.Length},{call.Origins.Length},{call.InputOrigins.Length}");
        var parts = new HoverKey[6 + call.TypeArguments.Length + call.LengthArguments.Length + call.Origins.Length + call.InputOrigins.Length];
        parts[0] = this.TypeIdentity(call.ReturnType);
        parts[1] = this.TypeIdentity(call.DeclaringType);
        parts[2] = this.TypeIdentity(call.ConformingType);
        parts[3] = this.SymbolIdentity(call.RequirementContract);
        parts[4] = this.TypeIdentity(call.RequirementContract?.Type);
        parts[5] = this.VirtualIdentity(call);
        var index = 6;
        foreach (var type in call.TypeArguments)
        {
            parts[index++] = this.TypeIdentity(type);
        }

        foreach (var length in call.LengthArguments)
        {
            parts[index++] = this.LengthIdentity(length);
        }

        foreach (var origin in call.Origins)
        {
            parts[index++] = this.OriginIdentity(origin);
        }

        foreach (var origin in call.InputOrigins)
        {
            parts[index++] = this.OriginIdentity(origin);
        }

        return new(text, parts);
    }

    private HoverKey BinderIdentity(Koto? binder)
    {
        if (binder is null)
        {
            return HoverKey.Missing;
        }

        if (!this.identities.TryGetValue(binder, out var result))
        {
            var text = new StringBuilder("binder;");
            AppendKey(text, this.Project(binder.CodeContext.SourceModule));
            AppendKey(text, binder.CodeContext.SourceDocument?.Path ?? string.Empty);
            text.Append((int)binder.Akind).Append(',').Append(binder.Span.Start).Append(',').Append(binder.Span.Length);
            result = new(text.ToString(), []);
            this.identities.Add(binder, result);
        }

        return result;
    }

    private HoverKey SymbolIdentity(BindingSymbol? symbol)
    {
        if (symbol is null)
        {
            return HoverKey.Missing;
        }

        if (!this.identities.TryGetValue(symbol, out var result))
        {
            var text = new StringBuilder("symbol;");
            AppendKey(text, symbol.Name);
            text.Append((int)symbol.Kind).Append(',').Append(symbol.Slot);
            result = new(text.ToString(), [this.BinderIdentity(symbol.Declaration)]);
            this.identities.Add(symbol, result);
        }

        return result;
    }

    private HoverKey OriginIdentity(BoundOrigin? origin)
    {
        using var guard = this.budget.Enter();
        if (origin is null)
        {
            return HoverKey.Missing;
        }

        if (!this.identities.TryGetValue(origin, out var result))
        {
            var text = new StringBuilder("origin;");
            text.Append((int)origin.Kind).Append(',').Append(origin.Slot).Append(',').Append(origin.InputIndex).Append(';');
            AppendKey(text, origin.Name);
            var parts = new HoverKey[2 + origin.Operands.Count];
            parts[0] = this.BinderIdentity(origin.Binder);
            parts[1] = this.BinderIdentity(origin.Occurrence);
            for (var i = 0; i < origin.Operands.Count; i++)
            {
                parts[i + 2] = this.OriginIdentity(origin.Operands[i]);
            }

            result = new(text.ToString(), parts);
            this.identities.Add(origin, result);
        }

        return result;
    }

    private HoverKey LengthIdentity(BoundLength? length)
    {
        using var guard = this.budget.Enter();
        if (length is null)
        {
            return HoverKey.Missing;
        }

        if (!this.identities.TryGetValue(length, out var result))
        {
            result = new(
                FormattableString.Invariant($"length;{(int)length.Operation},{length.Value}"),
                [this.SymbolIdentity(length.Parameter), this.LengthIdentity(length.Left), this.LengthIdentity(length.Right)]);
            this.identities.Add(length, result);
        }

        return result;
    }

    private static void AppendKey(StringBuilder text, string value) => text.Append(value.Length).Append(':').Append(value);

    private readonly record struct Candidate(Koto Syntax, HoverInfo? Info, int Priority);
}
