// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics.CodeAnalysis;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Scopes and symbols: the scope tree and the symbol tables of its scopes.
// - Responsibility: one scope per key, created once and attached to its parent each pass (GetScope; a source document's execution
//   scope, which its top-level statements in one module share, DocumentScope); the scope kept for a node (ScopeOf) and the one it
//   binds in (NodeScope); a symbol's declaration in its scope's Type or value member table, or, for a formal parameter of the scope's
//   declaration, in its formal-parameter table of that namespace (BindingScope.Parameters), with the duplicate rule across both
//   (Declare); a Self context's Self in its Type formal-parameter table (DeclareSelf); a function parameter's symbol by its function
//   and index, declared (DeclareParameter) and read (ParameterSymbol); the `symbols` and `scopes` families' accessors (DeclaredSymbols,
//   KeptScopes), the order of any node family's rows over the modules (FamilyRows) and the kept families' values (KeptValues).
// - Inputs: the indexing walk and the declaration steps that declare a symbol. Outputs: scopes, symbols, each declaring node's
//   symbol row, Duplicate failures.
// - Invariants: scopes and symbols are kept across passes in their key's module's NodeColumns and reset by ResetPass (DECISIONS
//   BU-220): a symbol at its declaration's SyntaxId, a parameter's in the composite column at its function's id by index; a scope at its
//   node's SyntaxId, a document's execution scope in the composite column at its module root's id by document, the module the one that
//   holds the document's top-level items now (AST2), so a document whose items sit in two modules has a scope in each (the owner's
//   O-380 (a)).
// - Prohibitions: no name is resolved here (lookup is Binding.Names.cs's and Binding.Types.cs's); Declare reads a scope's tables only
//   to chain a name's symbols (Next) and apply the duplicate rule. No other file keys either family by anything but a node: a
//   parameter's symbol goes through DeclareParameter and ParameterSymbol, a document's scope through DocumentScope and ScopeOf
//   (DECISIONS BU-220's key rules).
public sealed partial class Binding
{
    internal BindingSymbol ParameterSymbol(FunctionKoto function, int index) => HirTables.Accessor(function) is { } accessor
        ? index == 0 && accessor.Receiver is not null ? accessor.SelfSymbol! : accessor.ValueSymbol!
        : DeclaredSymbols.Parameter(function, index);

    // A statement of a generated function's block, which binds in its source document's scope (ScopeOf).
    private static bool GeneratedStatement(Koto node) => node.Parent is CodeBlockKoto { Parent: FunctionKoto { IsGenerated: true } };

    // SPEC 9.3, 7.3.1, 11.3: the contextual binding `name` (a receiver `self`, a setter's `value`, a stored accessor's `storage`) active in
    // `scope`: found through its blocks and anonymous functions up to the body that has it, never outside a local named function. None where
    // `use` may not name it: a default before the receiver (SPEC 7.2.3) and a constructor's base arguments.
    private static BindingSymbol? ActiveContextual(string name, BindingScope scope, Koto use)
    {
        if (name is not ("self" or "value" or "storage"))
        {
            return null;
        }

        for (var current = scope; current is not null; current = current.Parent)
        {
            if (current.Values.TryGetValue(name, out var symbol) && (symbol.Kind == BindingSymbolKind.Storage || IsContextualBinding(symbol)))
            {
                return ParameterVisible(symbol, use) && !InBaseArguments(symbol, use) ? symbol : null;
            }

            if (current.Owner is FunctionKoto { IsAnonymous: false } or PropertyAccessorKoto or DeclarationContainerKoto)
            {
                return null;
            }
        }

        return null;
    }

    // SPEC 6.3.3: whether `use` lies in the base arguments of the constructor whose `self` the symbol is; they may not access it.
    private static bool InBaseArguments(BindingSymbol self, Koto use)
        => self.Declaration is FunctionKoto { BaseInitializer: { } initializer } && IsWithin(use, initializer);

    private BindingScope GetScope(Koto node, BindingScope? parent) => this.KeptScope(ref KeptScopes.Slot(node), node, parent);

    // A document's execution scope (SPEC 6.1.1) in the module whose generated function holds the statement now (AST2): that body owns
    // it, its first top-level statement there creates it.
    private BindingScope DocumentScope(SourceDocument document, BindingScope parent, Koto owner)
        => this.KeptScope(ref KeptScopes.DocumentSlot(owner.Kotonoha.RootKoto, document), owner, parent);

    // The kept slot is read and written first: a later column write may carve a page and move the arena it points into. A scope of a
    // constrained declaration, one with a Constraint region of its own (SPEC 8.2.1, 7.5, 8.8.1), is formed for its premises
    // (BindingScope.Declaration).
    private BindingScope KeptScope(ref BindingScope? kept, Koto owner, BindingScope? parent)
    {
        var scope = kept ??= owner is FunctionKoto { IsAnonymous: false } or PropertyAccessorKoto or DeclarationContainerKoto or
            SyntaxFormKoto { Akind: KotoKind.ConditionalConformance } ? new(owner, owner) : new(owner);
        scope.Parent = parent;
        scope.Function = scope.Owner is FunctionKoto function ? function : parent?.Function;
        scope.Body = this.indexBody;
        return scope;
    }

    // The scope a node opens, else for a top-level statement (a node directly in its module's generated function) its document's in
    // that module.
    private BindingScope? ScopeOf(Koto node) => this.scopes.GetValueOrDefault(node) ??
        (GeneratedStatement(node) && node.CodeContext.SourceDocument is { } document ? KeptScopes.Document(node.Parent!.Kotonoha.RootKoto, document) : null);

    private BindingScope NodeScope(Koto node, BindingScope fallback) => this.ScopeOf(node) ?? fallback;

    // The scope `current`, reached from its child `child`, gives the nodes below it (ConstraintScope): a match arm's body has its
    // pattern's (SPEC 14.8.2), a computed or requirement Property's header its getter's (HeaderGetter), any other node the scope it
    // binds in (ScopeOf: its own, a top-level statement its document's, SPEC 6.1.1); null when it gives none.
    private BindingScope? ScopeStop(Koto current, Koto? child)
        => (current is MatchKoto match && child is not null ? this.ArmScope(match, child) : null) ??
            (HeaderGetter(current, child) is { } getter ? this.scopes.GetValueOrDefault(getter) : null) ?? this.ScopeOf(current);

    private BindingSymbol Declare(Koto key, string name, BindingSymbolKind kind, Koto node, BindingScope scope)
        => this.DeclareKept(ref DeclaredSymbols.Slot(key), name, kind, node, scope);

    // SPEC 6.1.5, 9.1, 9.5: a Self context declares its Self beside its formal parameters, so the stage walk finds it as it finds them; a
    // group declares none, so the walk reaches the nearest outer one. A Contract's is its Self Type parameter; a struct's or enum's names
    // the declaration with all its bindings (Kind Type, its Type set with the schema, BindSchemas), made once. Declared after the
    // declaration's parameters (the indexing walk's Self entry), whose provisional slots count the table.
    private void DeclareSelf(BindingSymbol declaration, BindingScope scope)
    {
        var self = declaration.IsContract ? this.ContractSelfType(declaration).Symbol! :
            declaration.SelfSymbol ??= new("Self", BindingSymbolKind.Type, declaration.Declaration, scope) { SelfOf = declaration };
        self.Scope = scope;
        scope.AddParameters().Types["Self"] = self;
    }

    private void DeclareParameter(FunctionKoto function, int index, BindingScope scope)
        => this.DeclareKept(ref DeclaredSymbols.ParameterSlot(function, index), function.Parameters[index].InternalName, BindingSymbolKind.Parameter, function, scope).Slot = index;

    // The kept slot is read and written first: a later column write may carve a page and move the arena it points into.
    private BindingSymbol DeclareKept(ref BindingSymbol? kept, string name, BindingSymbolKind kind, Koto node, BindingScope scope)
    {
        var symbol = kept ??= new(name, kind, node, scope);
        symbol.Scope = scope;
        // A pending synthesized constructor is declared in its structure but joins the `init` group only once it exists (SPEC 6.3.6).
        if ((name == "_" && node.Parent is ForKoto) || (kind == BindingSymbolKind.Function && node is FunctionKoto { IsOverride: true }) ||
            node is FunctionKoto { IsImplicitConstructor: true, Parent: StructKoto { ImplicitConstructorPending: true } })
        {
            HirTables.WriteSymbol(node, symbol);
            return symbol;
        }

        // SPEC 9.2, 9.1, 4.4.1: a kind's namespace, and whether it is a formal parameter of the scope's declaration (BindingScope.Parameters).
        var values = kind is not (BindingSymbolKind.Container or BindingSymbolKind.Type or BindingSymbolKind.AssociatedType or BindingSymbolKind.TypeParameter or
            BindingSymbolKind.SemanticsTarget or BindingSymbolKind.SemanticsParameter or BindingSymbolKind.Alias);
        var parameter = kind is BindingSymbolKind.TypeParameter or BindingSymbolKind.SemanticsTarget or BindingSymbolKind.SemanticsParameter or BindingSymbolKind.LengthParameter;
        var members = values ? scope.Values : scope.Types;
        var declared = parameter ? scope.AddParameters() : scope.Parameters;
        var parameters = !values ? declared?.Types : parameter ? declared!.AddValues() : declared?.Values;
        var table = parameter ? parameters! : members;
        if (table.TryGetValue(name, out var previous))
        {
            symbol.Next = previous;
        }

        // SPEC 9.1, 9.7.3: a Name repeats in one namespace and scope only as a function group or a Type of another arity, and a formal
        // parameter conflicts with a declaration of its namespace: a namespace's member and parameter tables are one space for this rule. Each
        // earlier declaration that this one cannot repeat is a pair; a function's search ends at the group that it joins.
        var repeats = false;
        for (var earlier = previous ?? (parameter ? members : parameters)?.GetValueOrDefault(name);
            earlier is not null && (kind != BindingSymbolKind.Function || earlier.Kind != BindingSymbolKind.Function); earlier = earlier.Next)
        {
            if (kind != BindingSymbolKind.Type || !DistinctTypeArities(node, earlier))
            {
                this.FailDuplicate(node, earlier.Declaration);
                repeats = true;
            }
        }

        if (!repeats && values && ActiveContextual(name, scope, node) is { } active)
        {
            this.RecordRedeclared(node, name, kind, active); // SPEC 9.3: no block or anonymous function redeclares a contextual binding.
        }

        table[name] = symbol;
        HirTables.WriteSymbol(node, symbol);
        return symbol;
    }

    /// <summary>A node family's present rows over a module set in G949 D2b-d's d8 order: the source modules by ordinal, then the library,
    /// each module's by ascending id. The set is the compilation's every module (the accessor's Values, for readers outside a pass), or a
    /// pass's (In: a step reads its own pass's rows, PLAN G949 S1-r2). The column's rows come from its selector, which takes the module's
    /// table and the Binding (a stamped column's current rows, StampedColumn.Enumerate), so no enumeration allocates.</summary>
    /// <typeparam name="TRow">The family's row.</typeparam>
    internal struct FamilyRows<TRow>(Binding binding, Func<SyntaxTable, Binding, PagedColumn<TRow>.Enumerator> column)
    {
        private BindingPass modules = binding.Modules;
        private int module = -1;
        private SyntaxTable? table;
        private PagedColumn<TRow>.Enumerator rows;

        public readonly TRow Current => this.rows.Current;

        // The current row's module ordinal (the library's last) and id: the key of d8's order.
        internal readonly (int Module, int Id) Key => (this.module, this.rows.Id);

        // The current row's node: its module's node at the row's id.
        internal readonly Koto Node => this.table!.Nodes[this.rows.Id]!;

        public readonly FamilyRows<TRow> GetEnumerator() => this;

        // The current module's next row, else the next module's first.
        public bool MoveNext()
        {
            while (this.module < 0 || this.module >= this.modules.Count || !this.rows.MoveNext())
            {
                if (++this.module >= this.modules.Count)
                {
                    return false;
                }

                this.table = this.modules[this.module].Syntax;
                this.rows = column(this.table, binding);
            }

            return true;
        }

        // The same rows over a pass's modules, in the same order.
        internal readonly FamilyRows<TRow> In(BindingPass pass) => this with { modules = pass };
    }

    /// <summary>A kept family's values in d8's order (DECISIONS BU-220): each id's value in the family's column, then the values of the
    /// list its composite column holds at that id (a function's parameters' symbols, a module root's document scopes).</summary>
    /// <typeparam name="T">The family's value.</typeparam>
    /// <typeparam name="TPart">An element of the composite column's lists.</typeparam>
    internal struct KeptValues<T, TPart>(FamilyRows<T?> values, FamilyRows<TPart[]?> lists, Func<TPart, T?> part)
        where T : class
    {
        private bool started;
        private bool value;
        private bool list;
        private TPart[]? parts;
        private int index;

        public T Current { readonly get; private set; } = null!;

        public readonly KeptValues<T, TPart> GetEnumerator() => this;

        public bool MoveNext()
        {
            if (!this.started)
            {
                (this.started, this.value, this.list) = (true, values.MoveNext(), lists.MoveNext());
            }

            while (true)
            {
                if (this.parts is { } parts && this.index < parts.Length)
                {
                    if (part(parts[this.index++]) is { } item)
                    {
                        this.Current = item;
                        return true;
                    }
                }
                else if (this.value && (!this.list || values.Key.CompareTo(lists.Key) <= 0))
                {
                    (this.Current, this.parts) = (values.Current!, null);
                    this.value = values.MoveNext();
                    return true;
                }
                else if (this.list)
                {
                    (this.parts, this.index) = (lists.Current, 0);
                    this.list = lists.MoveNext();
                }
                else
                {
                    return false;
                }
            }
        }

        // The same values over a pass's modules, in the same order.
        internal readonly KeptValues<T, TPart> In(BindingPass pass) => new(values.In(pass), lists.In(pass), part);
    }

    /// <summary>The `symbols` family's one accessor (DECISIONS BU-220): a symbol is kept in its declaration's module, the node's
    /// <see cref="Koto.SyntaxOwner"/>, at the node's SyntaxId; a function's parameters in the composite column Parameters at the function's
    /// id, by index. Its members keep the names its readers use.</summary>
    internal readonly struct DeclaredSymbols(Binding binding)
    {
        /// <summary>Gets every kept symbol in <see cref="KeptValues{T, TPart}"/>' order: a declaration's symbol, then its parameters'.</summary>
        internal KeptValues<BindingSymbol, BindingSymbol?> Values
            => new(new(binding, static (table, _) => HirTables.In(table).Families.Symbols.Enumerate()), new(binding, static (table, _) => HirTables.In(table).Families.Parameters.Enumerate()), static x => x);

        internal BindingSymbol this[Koto node] => this.GetValueOrDefault(node) ?? throw new KeyNotFoundException($"No symbol is declared at `{node}`.");

        internal static ref BindingSymbol? Slot(Koto node) => ref HirTables.Of(node).Families.Symbols.Ref(node.SyntaxId);

        internal static ref BindingSymbol? ParameterSlot(FunctionKoto function, int index)
        {
            ref var parameters = ref HirTables.Of(function).Families.Parameters.Ref(function.SyntaxId);
            if (parameters is null || parameters.Length < function.Parameters.Count)
            {
                Array.Resize(ref parameters, function.Parameters.Count);
            }

            return ref parameters[index];
        }

        internal static void Add(Koto node, BindingSymbol symbol)
        {
            ref var kept = ref Slot(node);
            kept = kept is null ? symbol : throw new ArgumentException($"A symbol is already declared at `{node}`.", nameof(node));
        }

        internal static BindingSymbol Parameter(FunctionKoto function, int index)
            => (function.SyntaxOwner is { } table && HirTables.In(table).Families.Parameters.Get(function.SyntaxId) is { } parameters && index < parameters.Length ? parameters[index] : null)
                ?? throw new KeyNotFoundException($"No symbol is declared for parameter {index} of `{function}`.");

        internal BindingSymbol? GetValueOrDefault(Koto node) => node.SyntaxOwner is { } table ? HirTables.In(table).Families.Symbols.Get(node.SyntaxId) : null;

        internal bool TryGetValue(Koto node, [NotNullWhen(true)] out BindingSymbol? symbol) => (symbol = this.GetValueOrDefault(node)) is not null;

        internal void Remove(Koto node)
        {
            if (this.GetValueOrDefault(node) is not null)
            {
                Slot(node) = null;
            }
        }
    }

    /// <summary>The `scopes` family's one accessor (DECISIONS BU-220): a scope is kept in its key node's module at the node's SyntaxId,
    /// a document's execution scope in the composite column Documents at its module root's id, by document. Its members keep the names
    /// its readers use.</summary>
    internal readonly struct KeptScopes(Binding binding)
    {
        /// <summary>Gets every kept scope in <see cref="KeptValues{T, TPart}"/>' order: a node's scope, then a module root's document scopes.</summary>
        internal KeptValues<BindingScope, (SourceDocument Document, BindingScope? Scope)> Values
            => new(new(binding, static (table, _) => HirTables.In(table).Families.Scopes.Enumerate()), new(binding, static (table, _) => HirTables.In(table).Families.Documents.Enumerate()), static x => x.Scope);

        internal BindingScope this[Koto node]
        {
            get => this.GetValueOrDefault(node) ?? throw new KeyNotFoundException($"No scope is kept at `{node}`.");
            set => Slot(node) = value;
        }

        internal static ref BindingScope? Slot(Koto node) => ref HirTables.Of(node).Families.Scopes.Ref(node.SyntaxId);

        internal static ref BindingScope? DocumentSlot(Koto root, SourceDocument document)
        {
            ref var documents = ref HirTables.Of(root).Families.Documents.Ref(root.SyntaxId);
            var i = IndexOf(documents, document);
            if (i < 0)
            {
                i = documents?.Length ?? 0;
                Array.Resize(ref documents, i + 1);
                documents[i].Document = document;
            }

            return ref documents![i].Scope;
        }

        internal static BindingScope? Document(Koto root, SourceDocument document)
            => root.SyntaxOwner is { } table && HirTables.In(table).Families.Documents.Get(root.SyntaxId) is { } documents && IndexOf(documents, document) is var i and >= 0
                ? documents[i].Scope : null;

        internal static BindingScope? Node(Koto node) => node.SyntaxOwner is { } table ? HirTables.In(table).Families.Scopes.Get(node.SyntaxId) : null;

        internal BindingScope? GetValueOrDefault(Koto node) => Node(node);

        internal bool TryGetValue(Koto node, [NotNullWhen(true)] out BindingScope? scope) => (scope = this.GetValueOrDefault(node)) is not null;

        internal bool ContainsKey(Koto node) => this.GetValueOrDefault(node) is not null;

        internal void Remove(Koto node)
        {
            if (this.GetValueOrDefault(node) is not null)
            {
                Slot(node) = null;
            }
        }

        private static int IndexOf((SourceDocument Document, BindingScope? Scope)[]? documents, SourceDocument document)
        {
            for (var i = 0; documents is not null && i < documents.Length; i++)
            {
                if (ReferenceEquals(documents[i].Document, document))
                {
                    return i;
                }
            }

            return -1;
        }
    }
}
