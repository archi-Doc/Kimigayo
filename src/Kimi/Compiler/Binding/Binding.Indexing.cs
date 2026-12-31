// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// Indexing (Index, IndexLibrary, IndexWalk): the walk over the pass's source modules and the embedded library after ResetPass, before
// any header, Type or expression is bound.
// - Responsibility: one iterative pre-order walk over the child slots (IndexWalk, over IndexStack's entries). It reaches each node in
//   a slot of the trees it walks (the source roots; the library's root containers Binding binds (IntrinsicContract.BindsDeclaration:
//   all but Callable's) and root members; each module's own configured paths, IndexConfiguredPaths, a required path's row being the
//   library's, walked in the library pass) once per holding slot, in one context (IndexEntryKind), and resets it once before the first
//   write to it in the pass (ResetEntry: at its entry, or, for an attribute of a leading chain, at its chain owner's entry, since the
//   declaration's row judges the Attributes that attach to it, SPEC 6.7).
//   In the Index and Pattern contexts a node's scopes are created and its symbols declared (containers,
//   functions, parameters, locals, generic and length parameters (in their scope's formal-parameter table, BindingScope.Parameters),
//   each struct's, enum's and Contract's Self (DeclareSelf), enum cases, pattern bindings and guard candidates); a test function
//   the build does not include is resolved without indexing its signature or body, which the ExcludedTest context walks for their
//   Layout and misplaced Test attributes only; a valid one is still declared and its Attributes indexed, so its declaration is judged
//   in every build (SPEC 6.7.2, 18.6), and access keeps it from every product candidate set. A node no context indexes (an effect item's
//   selector and Name, SPEC 8.11.1, but its selector's written Type arguments, SPEC 9.7, which the Selector context indexes; a handled
//   attribute's operand) has only its row reset (ResetOnly, Selector). A capture entry, which its literal judges (SPEC 7.7.2), is
//   listed with nothing indexed under it. The steps keep each action after the subtree it follows: a loop binding's declaration after
//   its entry, a Self context's Self after its declaration's subtree (so its parameters' provisional slots do not count it), an arm's
//   candidates after its Pattern's subtree, a match's arms after its Expression's.
// - Inputs: the numbered source trees and the restored library (Library.Restore); the scopes and symbols kept across passes.
// - Outputs: the pass's nodes, pattern nodes, aliases, scopes and symbols, and the failures recorded in this file: Duplicate (Declare,
//   a repeated Semantics parameter), InvalidTypeFormation (a second self parameter, a property with neither storage nor getter),
//   InvalidTestDefinition and InvalidLayoutAttribute (IndexInvalidTestAttribute, IndexLayoutAttribute), with the attributes' targets
//   invalidated (InvalidateAttributeTarget).
// - Invariants: the walk's depth is its stack's, not the host's; the stack is one array kept across passes, never re-entered, and
//   emptied when a walk ends, a faulted one included, so no edited-away tree stays reachable and a faulted Bind faults no later one.
// - Prohibitions: no name is resolved and no written Type, header or expression is bound here; no row resets a node (ResetEntry does).
public sealed partial class Binding
{
    private readonly IndexStack indexStack = new();

    // The executable body the walk is in (SPEC 15.3.4; Binding.ExecutableBodies.cs), with the value Binding enters it with: a function's
    // own body (FunctionBody: a module's top-level statements' included), a default template's (f, i), an accessor body (AccessorBody) or
    // a Property's initializer (InitializerBody); none in a Type's declaration. Entered where a body begins (EnterIndexBody) and restored
    // by a Body step after its subtree. IndexNode records it as a local's declaring body, DeclareFunction as a named function's, KeptScope as a scope's (BindingScope.Body).
    private ExecutableBody indexBody;

    // An entry of the walk: a context, in which a node's row runs (Index; Pattern, a match arm's or a named term's Pattern and its subtree:
    // pattern nodes and their locals; ExcludedTest, an excluded test's subtree; ResetOnly, rows reset and nothing indexed; Selector, an effect
    // item's syntax, reset with only its written Type arguments indexed, IsSelectorArgument), or a step a row places after a subtree
    // (Declare, a loop binding's declaration; Self, a Self context's Self; Candidates, an arm's guard candidates; Arms, a match's arms).
    private enum IndexEntryKind : byte
    {
        Index,
        Pattern,
        ExcludedTest,
        ResetOnly,
        Selector,
        Declare,
        Self,
        Candidates,
        Arms,
        Body,
    }

    // SPEC 9.7, 8.11.1, 15.3.1: whether a node of an effect item's syntax is a Type argument of a written argument list or an Origin that a segment
    // writes, which is indexed and judged as at any other Type (read by the indexer and EffectSyntaxCompleter).
    private static bool IsSelectorArgument(Koto node) => (node.Parent is GenericsKoto generic && !ReferenceEquals(node, generic.Identifier)) || IsSegmentOrigin(node);

    // SPEC 14.8.1: whether a node inside a Pattern is no Pattern syntax but a Type or an expression as at any other position: the Type
    // that a named term casts to (13.6.5), or a length in a Type (4.2).
    private static bool LeavesPattern(Koto node) => IsTestTarget(node) || (node.Parent is FixedArrayTypeKoto array && ReferenceEquals(node, array.Length));

    private static bool IsSegmentOrigin(Koto node) => node.Parent is TypeSemanticsKoto segment && IsBracedSegment(segment) && !ReferenceEquals(node, segment.Type);

    // The walk's one reset step: a node's row is reset before the first write to it in the pass. An entry resets its node and the
    // node's leading attribute chain, which its row may write (an excluded test's markers, a nested function's marker); an attribute
    // of a leading chain (its Parent's chain is it) was reset at its chain owner's entry. A parameter's chain is a function's slot:
    // its head resets itself and the rest of that chain.
    private static void ResetEntry(Koto node)
    {
        if (ReferenceEquals(node.Parent?.AttributeChain, node))
        {
            return;
        }

        ResetRow(node);
        for (var attribute = node.AttributeChain; attribute is not null; attribute = attribute.AttributeChain)
        {
            ResetRow(attribute);
        }
    }

    // A node's per-pass fields: its HIR row, its comparison, arithmetic and formatting plans' activity, its conversion binding, a
    // clause's constraint and runtime test, and a Closure literal's plan (ClosureDef.ResetPass).
    private static void ResetRow(Koto node)
    {
        HirTables.Reset(node);
        if (node is FunctionKoto { IsAnonymous: true } literal && HirTables.ClosureStorage(literal) is { } plan)
        {
            plan.ResetPass();
        }

        if (node is BinaryKoto binary)
        {
            if (Parser.IsComparison(binary.Akind))
            {
                HirTables.WriteComparisonActive(binary, active: false);
            }

            if (HirTables.ArithmeticStorage(binary) is { } arithmetic)
            {
                arithmetic.Active = false;
            }
        }

        if (node is UnaryKoto unary && HirTables.ArithmeticStorage(unary) is { } unaryArithmetic)
        {
            unaryArithmetic.Active = false;
        }

        if (HirTables.PlanOf(node).Formatting is { } formatting)
        {
            formatting.Active = false;
        }

        if (node is ConversionKoto conversion)
        {
            HirTables.WriteConversion(conversion, ConversionBinding.None);
        }

        if (node is IsKoto clause)
        {
            HirTables.WriteConstraint(clause, null);
            HirTables.WriteRuntimeTest(clause, null);
        }
    }

    private static void ResetAccessor(BoundAccessor accessor, PropertyAccessorKoto? declaration, bool present)
    {
        accessor.Declaration = declaration;
        if (accessor.SignatureSymbol is { } signature && !ReferenceEquals(signature.Declaration, declaration))
        {
            accessor.SignatureSymbol = null;
        }

        accessor.IsPresent = present;
        accessor.Receiver = accessor.Input = null;
        if (accessor.SelfSymbol is { } self)
        {
            self.Type = null;
        }

        if (accessor.ValueSymbol is { } value)
        {
            value.Type = null;
        }
    }

    // The indexer resets every semantic field of the pass's modules before any header or expression is evaluated: its source trees and
    // their module references, then, when it binds the library, the library's.
    private void Index()
    {
        foreach (var module in this.pass.Sources)
        {
            var scope = this.GetScope(module.RootKoto, null);
            this.IndexWalk(new(module.RootKoto, scope, IndexEntryKind.Index));
            this.IndexConfiguredPaths(module, scope);
        }

        this.IndexModuleReferences();
        if (this.pass.Library is { } library)
        {
            this.IndexLibrary(library);
        }
    }

    // Restores and indexes the embedded Kimi library.
    private void IndexLibrary(Kotonoha library)
    {
        this.Library.Restore();
        this.scopes[library.RootKoto] = this.Library.Scope;
        var libraryRoot = library.RootKoto;
        for (var i = 0; i < libraryRoot.NestedContainers.Count; i++)
        {
            var declaration = libraryRoot.NestedContainers[i];
            if (HirTables.Symbol(declaration) is not { } symbol || IntrinsicContract.BindsDeclaration(symbol.Intrinsic))
            {
                this.IndexWalk(new(declaration, this.Library.Scope, IndexEntryKind.Index));
            }
        }

        for (var i = 0; i < libraryRoot.Members.Count; i++)
        {
            this.IndexWalk(new(libraryRoot.Members[i], this.Library.Scope, IndexEntryKind.Index));
        }

        this.IndexConfiguredPaths(library, this.Library.Scope);
    }

    // A module's configured default aliases (SPEC 18.2.3; F's rulings N1-4 (2), N1-9 (1), N1-13 B2 and C2): each opening alias its
    // configuration declares, which lives for the Compilation in its configuration document with its path's node, is walked with its
    // module's trees, the library's in the library pass, so its rows are reset by the one reset step, it is an alias of the pass (its
    // AliasKoto row) and its records are the pass's like any node's. A row of another module, a required path's (the library's row,
    // Compilation.DefaultAliases; the owner's O-511 (a)), is that module's node, walked and evaluated in its own pass: no pass writes it.
    private void IndexConfiguredPaths(Kotonoha module, BindingScope scope)
    {
        foreach (var row in this.compilation.DefaultAliases(module))
        {
            if (ReferenceEquals(row.Alias.CodeContext.Kotonoha, module))
            {
                this.IndexWalk(new(row.Alias, scope, IndexEntryKind.Index));
            }
        }
    }

    // Walks the trees below one entry to their end, an entry at a time in the order the rows push them.
    private void IndexWalk(IndexEntry first)
    {
        var stack = this.indexStack;
        if (stack.Count != 0)
        {
            throw new InvalidOperationException("The indexer's walk is entered while it walks (InternalInvariant; R7-D2 c).");
        }

        try
        {
            this.indexBody = default;
            stack.Push(first);
            while (stack.Count != 0)
            {
                var entry = stack.Pop();
                switch (entry.Kind)
                {
                    case IndexEntryKind.Declare:
                        var name = (IdentifierNameKoto)entry.Node;
                        this.Declare(name, name.IdentifierName, BindingSymbolKind.Local, name, entry.Scope);
                        break;
                    case IndexEntryKind.Self:
                        this.DeclareSelf(HirTables.Symbol(entry.Node)!, entry.Scope);
                        break;
                    case IndexEntryKind.Candidates:
                        this.IndexArmCandidates((MatchKoto)entry.Node, entry.Arm, entry.Scope);
                        break;
                    case IndexEntryKind.Arms:
                        this.PushArms((MatchKoto)entry.Node, entry.Scope);
                        break;
                    case IndexEntryKind.Body:
                        this.indexBody = entry.Body;
                        break;
                    default:
                        ResetEntry(entry.Node);
                        this.IndexNode(entry.Node, entry.Scope, entry.Kind);
                        break;
                }
            }
        }
        finally
        {
            stack.Clear();
        }
    }

    // A node's row in its context; the children it pushes take their context from it.
    private void IndexNode(Koto node, BindingScope scope, IndexEntryKind context)
    {
        var stack = this.indexStack;
        if (context == IndexEntryKind.ResetOnly)
        {
            stack.PushChildren(node, scope, IndexEntryKind.ResetOnly, IndexEntryKind.ResetOnly);
            return;
        }

        // An effect item's syntax (SPEC 8.11.1) is reset and not indexed, except that a Type argument of a written argument list is a
        // Type position whatever its head (SPEC 9.7, 23.1.2) and is indexed, and so is a segment that writes Origins, with its list
        // (PrepareOriginDeclarations).
        if (context == IndexEntryKind.Selector)
        {
            if (IsSelectorArgument(node))
            {
                this.IndexNode(node, scope, IndexEntryKind.Index);
                return;
            }

            if (IsBracedSegment(node))
            {
                this.nodes.Add(node);
            }

            stack.PushChildren(node, scope, IndexEntryKind.ResetOnly, IndexEntryKind.Selector);
            return;
        }

        if (context == IndexEntryKind.ExcludedTest)
        {
            this.IndexExcludedTestNode(node, scope);
            return;
        }

        if (node.Parent is CodeBlockKoto { Parent: FunctionKoto { IsGenerated: true } } && node.CodeContext.SourceDocument is { } source)
        {
            scope = this.DocumentScope(source, this.ModuleScope(node), node.Parent); // SPEC 6.1.1: a root node's, included or not.
        }

        if (node is FunctionKoto test && TestDefinition.Marker(test) is { } marker && !TestDefinition.IsIncluded(this.compilation, test))
        {
            this.IndexExcludedTest(test, marker, scope);
            return;
        }

        if (node is AttributeKoto attribute && this.IndexAttribute(attribute))
        {
            stack.PushChildren(attribute, scope, context, IndexEntryKind.ResetOnly);
            return;
        }

        if (node is EffectBoundKoto)
        {
            // SPEC 8.11.1: the selector and Name of an effect item designate a Contract and its requirement; they are
            // resolved with the item, never as expressions, so they are reset here without being indexed (Selector).
            this.nodes.Add(node);
            stack.PushChildren(node, scope, IndexEntryKind.ResetOnly, IndexEntryKind.Selector);
            return;
        }

        this.nodes.Add(node);
        if (this.ExpressionBody(node) is { IsBody: true } own)
        {
            this.EnterIndexBody(node, scope, own);
            scope = node is FunctionKoto or CodeBlockKoto ? scope : this.GetScope(node, scope); // These open one of their own below.
        }

        if (context == IndexEntryKind.Pattern && !LeavesPattern(node))
        {
            this.indexedPatterns.AddPattern(node);
            if (node is SyntaxFormKoto { Akind: KotoKind.BindingPattern } pattern && pattern.Operands[0] is IdentifierNameKoto name)
            {
                if (this.symbols.TryGetValue(pattern, out var existing) && existing.Name != name.IdentifierName)
                {
                    this.symbols.Remove(pattern);
                }

                this.Declare(pattern, name.IdentifierName, BindingSymbolKind.Local, pattern, scope);
            }

            stack.PushChildren(node, scope, IndexEntryKind.Pattern, IndexEntryKind.Pattern);
            return;
        }

        switch (node)
        {
            case IsKoto or SyntaxFormKoto when AssociatedHead(node) is OriginApplicationKoto:
                this.EnterIndexBody(node, scope, default); // A declaration's clause.
                scope = this.GetScope(node, scope);
                break;
            case ForKoto iteration:
                var iterationStart = stack.Count;
                stack.Push(new(iteration.Iterable, scope, IndexEntryKind.Index));
                var body = this.GetScope(iteration.Body, scope);
                for (var i = 0; i < iteration.Bindings.Count; i++)
                {
                    // A loop's binding name is a node of the pass as a pattern's binding is: visited (its rows reset, then
                    // declared), so the summary counts its state and publishes its failure, such as a repeated name's (SPEC 6.1,
                    // 23.1.2), which no other walk reaches.
                    stack.Push(new(iteration.Bindings[i], body, IndexEntryKind.Index));
                    stack.Push(new(iteration.Bindings[i], body, IndexEntryKind.Declare));
                }

                stack.Push(new(iteration.Body, body, IndexEntryKind.Index));
                stack.Reverse(iterationStart);
                return;
            case IfKoto conditional:
                var branchStart = stack.Count;
                for (var i = 0; i < conditional.Branches.Count; i++)
                {
                    this.PushCondition(conditional.Branches[i].Condition, conditional.Branches[i].Body, scope);
                }

                if (conditional.ElseBody is { } elseBody)
                {
                    stack.Push(new(elseBody, scope, IndexEntryKind.Index));
                }

                stack.Reverse(branchStart);
                return;
            case WhileKoto loop:
                var loopStart = stack.Count;
                this.PushCondition(loop.Condition, loop.Body, scope);
                stack.Reverse(loopStart);
                return;
            case SyntaxFormKoto { Akind: KotoKind.NamedTerm } term:
                this.IndexMatch(term, term.Operands[0]);

                // One misplaced outside every condition, such as another language's cast `x as T`, names nothing.
                stack.Push(new(term.Operands[1], scope, KotoHelper.ConditionOwner(term) is null ? IndexEntryKind.ResetOnly : IndexEntryKind.Pattern));
                stack.Push(new(term.Operands[0], scope, IndexEntryKind.Index)); // Popped first.
                return;
            case MatchKoto match:
                this.IndexMatch(match, match.Expression);
                var matchStart = stack.Count;
                stack.Push(new(match.Expression, scope, IndexEntryKind.Index));
                stack.Push(new(match, scope, IndexEntryKind.Arms));
                stack.Reverse(matchStart);
                return;
            case SyntaxFormKoto { Akind: KotoKind.EnumCase, Parent: EnumKoto } enumeration when TryEnumPayload(enumeration, out _) && enumeration.Operands[0] is IdentifierNameKoto caseName:
                var caseSymbol = this.Declare(node, caseName.IdentifierName, BindingSymbolKind.EnumCase, node, scope);
                caseSymbol.EnumCase ??= new(caseSymbol, HirTables.Symbol(scope.Owner)!);
                caseSymbol.EnumCase.Owner = HirTables.Symbol(scope.Owner)!;
                break;
            case SyntaxFormKoto { Akind: KotoKind.ConditionalConformance, Parent: DeclarationContainerKoto }:
                scope = this.GetScope(node, scope);
                scope.ConformancePath = null;
                break;
            case DeclarationContainerKoto container:
                this.EnterIndexBody(node, scope, default); // A member of a Type declared in a body is no nested function of it.
                if (!container.IsRoot)
                {
                    var kind = container is GroupKoto ? BindingSymbolKind.Container : BindingSymbolKind.Type;
                    var symbol = this.Declare(node, container.Name, kind, node, scope);
                    if (kind == BindingSymbolKind.Type)
                    {
                        symbol.Type ??= this.types.Intern(BoundTypeKind.Nominal, symbol, SemanticsKind.Owner, []);
                    }

                    // The declared symbol carries the Kimi catalog identity (SPEC 22.1).
                    (container as StructKoto)?.PrepareImplicitConstructor(KimiLibraryCatalog.ManagesRepresentation(symbol));
                }

                scope = container.IsRoot ? this.ModuleScope(node) : this.GetScope(node, scope);
                if (container is not GroupKoto)
                {
                    stack.Push(new(node, scope, IndexEntryKind.Self)); // Below the children: popped after the declaration's subtree.
                }

                break;
            case FunctionKoto function:
                function.PrepareBaseInitializer();
                if (function.IsAnonymous)
                {
                    if (!this.symbols.TryGetValue(function, out var closureSymbol))
                    {
                        closureSymbol = new(string.Empty, BindingSymbolKind.Function, function, scope);
                        DeclaredSymbols.Add(function, closureSymbol);
                    }

                    closureSymbol.Scope = scope;
                    // SPEC 15.3.4, 7.7.2 (DECISIONS BU-258's rule; PLAN G230-H (i)): a Closure's evaluating body is the body the walk
                    // reaches it in, as a named function's declaring body is, so a demand from its body before it binds reads it.
                    closureSymbol.DeclaringBody = this.indexBody;
                }

                if (!function.IsGenerated && !function.IsAnonymous)
                {
                    this.DeclareFunction(function, scope);
                }

                this.EnterIndexBody(node, scope, FunctionBody(function, this.symbols.GetValueOrDefault(function)));

                scope = this.GetScope(node, scope);
                for (var i = 0; i < function.Parameters.Count; i++)
                {
                    this.DeclareParameter(function, i, scope);
                }

                HirTables.WriteSymbol(node, this.symbols.GetValueOrDefault(node));
                this.IndexSpecialReceiver(function, scope);
                break;
            case PropertyAccessorKoto accessor:
                scope = this.GetScope(node, scope);
                this.IndexAccessor(accessor, scope);
                this.EnterIndexBody(node, scope, scope.Body = AccessorBody(accessor));
                break;
            case CodeBlockKoto:
                if (node.Parent is ForKoto || node.Parent is SyntaxFormKoto { Akind: KotoKind.ConditionalConformance } ||
                    (node.Parent is MatchKoto or IfKoto or WhileKoto && ReferenceEquals(scope.Owner.Parent, node.Parent)))
                {
                    this.scopes[node] = scope;
                }
                else if (node.Parent is not FunctionKoto)
                {
                    scope = this.GetScope(node, scope);
                }
                else
                {
                    this.scopes[node] = scope;
                }

                break;
            case VariableKoto variable:
                var declarationScope = node is PropertyKoto && scope.Owner is SyntaxFormKoto { Akind: KotoKind.ConditionalConformance } ? scope.Parent! : scope;
                var variableSymbol = this.Declare(node, variable.NameKoto.IdentifierName, node is PropertyKoto ? BindingSymbolKind.Property : BindingSymbolKind.Local, node, declarationScope);
                variableSymbol.ConditionalDeclaration = ReferenceEquals(declarationScope, scope) ? null : (SyntaxFormKoto)scope.Owner;
                variableSymbol.DeclaringBody = this.indexBody; // SPEC 15.3.4: a local's declaring body (FormingBodyOf); none for a Property.
                if (node is PropertyKoto property)
                {
                    var bound = variableSymbol.Property ??= new(variableSymbol);
                    bound.IsVerified = false;
                    var getter = property.GetAccessor(PropertyAccessorKind.Get);
                    ResetAccessor(bound.Getter, getter, bound.IsStored || getter is not null);
                    ResetAccessor(bound.Setter, property.GetAccessor(PropertyAccessorKind.Set), property.DeclarationKind == PropertyDeclarationKind.Var || property.GetAccessor(PropertyAccessorKind.Set) is not null);
                    if (!bound.IsStored && getter is null)
                    {
                        this.Record(property, BindingRequirement.InvalidTypeFormation, []);
                    }
                }

                break;
            case GenericParameterKoto parameter:
                var typeSymbol = this.Declare(node, parameter.Identifier, parameter.SemanticsParameter is null ? BindingSymbolKind.TypeParameter : BindingSymbolKind.SemanticsTarget, node, scope);
                typeSymbol.Slot = scope.Parameters!.Types.Count - 1;
                typeSymbol.WholeType ??= this.types.Parameter(parameter.Identifier, BoundTypeKind.Parameter, typeSymbol);
                typeSymbol.Type ??= parameter.SemanticsParameter is null ? typeSymbol.WholeType : this.types.Parameter(parameter.Identifier, BoundTypeKind.TargetProjection, typeSymbol);
                if (parameter.SemanticsParameter is not null)
                {
                    // The Semantics symbol is the kept target symbol's Pair (its listed slot, DECISIONS BU-220), made once.
                    var semanticsSymbol = typeSymbol.Pair ?? new(parameter.SemanticsParameter, BindingSymbolKind.SemanticsParameter, node, scope);
                    semanticsSymbol.Scope = scope;
                    semanticsSymbol.Pair = typeSymbol;
                    typeSymbol.Pair = semanticsSymbol;
                    this.PairOuterOrigin(typeSymbol); // SPEC 8.1.1: the binder's outer Origin, interned with its binder (PLAN G949 S1-e).
                    if (!scope.Parameters!.Types.TryAdd(parameter.SemanticsParameter, semanticsSymbol))
                    {
                        this.RecordNumbered(node, BindingRequirement.Duplicate, []); // SPEC 9.1: one namespace per declaration.
                    }
                }

                break;
            case LengthParameterKoto parameter:
                this.Declare(node, parameter.Identifier, BindingSymbolKind.LengthParameter, node, scope).Type = BoundType.ISize;
                break;
            case AliasKoto alias:
                this.aliases.Add(alias);
                if (alias.Name is { } aliasName)
                {
                    this.Declare(node, aliasName, BindingSymbolKind.Alias, node, scope); // SPEC 9.1: a Type-namespace kind of its own.
                }

                break;
        }

        stack.PushChildren(node, scope, IndexEntryKind.Index, IndexEntryKind.Index);
    }

    // An attribute's row: true when its operand is no expression to bind (a Test marker, Layout, a function's LibraryImport, an
    // implementation Attribute), so the walk resets the operand only and walks the leading chain in the attribute's context.
    private bool IndexAttribute(AttributeKoto attribute)
    {
        if (attribute.Kind == AttributeKind.Test)
        {
            if (TestDefinition.MarkedFunction(attribute) is { } testOwner && TestDefinition.IsValidSyntax(testOwner))
            {
                if (TestDefinition.IsIncluded(this.compilation, testOwner))
                {
                    HirTables.WriteMeaning(attribute, BoundType.Unit); // An excluded test's marker keeps its reset row.
                    HirTables.WriteState(attribute, BindingState.Resolved);
                }
            }
            else
            {
                this.IndexInvalidTestAttribute(attribute);
                this.InvalidateAttributeTarget(attribute);
            }

            return true;
        }

        if (attribute.Kind == AttributeKind.Layout)
        {
            this.IndexLayoutAttribute(attribute);
            return true;
        }

        if (attribute.Kind == AttributeKind.LibraryImport && AttributeTarget(attribute) is FunctionKoto)
        {
            // SPEC 22.6: the operand names a library and symbol; it is validated, never evaluated.
            this.ClearFailure(attribute);
            HirTables.WriteState(attribute, BindingState.Unvisited);
            HirTables.WriteMeaning(attribute, null);
            this.nodes.Add(attribute);
            return true;
        }

        if (attribute.IsImplementation)
        {
            // IMPL 21.3.4: an implementation Attribute states a fact about its declaration, which the Kimi library's registration
            // owns; its operand is a Name or a code, never an expression to bind. The kinds exist only in the library's sources.
            HirTables.WriteMeaning(attribute, BoundType.Unit);
            HirTables.WriteState(attribute, BindingState.Resolved);
            return true;
        }

        // The fall-through: an attribute no row above takes (an unknown one; a LibraryImport off a function) keeps its operand indexed for its
        // arguments, and BindUnreadAttribute records its Name without lookup (SPEC 6.7, F.3).
        this.InvalidateAttributeTarget(attribute);
        return false;
    }

    // A test function the build does not include: product lookup and analysis never visit its signature names or body, which the
    // ExcludedTest context walks.
    private void IndexExcludedTest(FunctionKoto test, AttributeKoto marker, BindingScope scope)
    {
        HirTables.WriteMeaning(test, BoundType.Unit);
        HirTables.WriteState(test, BindingState.Resolved);
        var attributes = IndexEntryKind.ExcludedTest;
        if (!TestDefinition.IsValidSyntax(test))
        {
            // Its signature has names to bind, so it stays undeclared: its declaration's own records appear only in a Test
            // build (PLAN G660's records-only part).
            this.IndexInvalidTestAttribute(marker);
            this.InvalidateAttributeTarget(marker);
        }
        else
        {
            // A valid definition's header holds no name to bind: its declaration is declared and judged like any function's
            // (kind conflicts, signatures, inherited Names, virtual eligibility, protected placement); access keeps it from every
            // product candidate set.
            this.DeclareFunction(test, scope);
            this.GetScope(test, scope);
            this.nodes.Add(test);
            attributes = IndexEntryKind.Index; // SPEC 6.7, 6.7.2: its Attributes are judged with its declaration, in every build.
        }

        this.indexStack.PushChildren(test, scope, attributes, IndexEntryKind.ExcludedTest);
    }

    // The ExcludedTest context's row: a Layout attribute's wrong target, whose operand is reset only, a misplaced Test marker and the
    // marker of a nested function that cannot be a test definition (SPEC 6.7.2).
    private void IndexExcludedTestNode(Koto node, BindingScope scope)
    {
        if (node is AttributeKoto { Kind: AttributeKind.Layout } layout)
        {
            this.IndexLayoutAttribute(layout);
            this.indexStack.PushChildren(layout, scope, IndexEntryKind.ExcludedTest, IndexEntryKind.ResetOnly);
            return;
        }

        var marker = node is FunctionKoto function && !TestDefinition.IsValidSyntax(function) ? TestDefinition.Marker(function) : null;
        if (node is AttributeKoto { Kind: AttributeKind.Test } attribute &&
            TestDefinition.MarkedFunction(attribute) is null)
        {
            marker = attribute;
        }

        if (marker is not null)
        {
            this.IndexInvalidTestAttribute(marker);
        }

        this.indexStack.PushChildren(node, scope, IndexEntryKind.ExcludedTest, IndexEntryKind.ExcludedTest);
    }

    // A condition and the Body that it opens. SPEC 14.10.1: the names of a condition are visible in its later terms and in that Body alone, so
    // a condition that names a term has a scope, which the Body shares, as a match arm's Pattern has.
    private void PushCondition(Koto condition, CodeBlockKoto body, BindingScope scope)
    {
        if (KotoHelper.NamesTerm(condition))
        {
            scope = this.GetScope(condition, scope);
            this.indexedPatterns.AddGuard(condition);
        }

        this.indexStack.Push(new(condition, scope, IndexEntryKind.Index));
        this.indexStack.Push(new(body, scope, IndexEntryKind.Index));
    }

    // A match's arms, in order: per arm its Pattern (Pattern context, the arm's scope), its candidates step (in the guard's scope when it
    // has a Guard), its Guard and its Body (the arm's scope).
    private void PushArms(MatchKoto match, BindingScope outer)
    {
        var stack = this.indexStack;
        var start = stack.Count;
        for (var i = 0; i < match.Arms.Count; i++)
        {
            var arm = match.Arms[i];
            var armScope = this.GetScope(arm.Pattern, outer);
            stack.Push(new(arm.Pattern, armScope, IndexEntryKind.Pattern));
            if (arm.Guard is { } guard)
            {
                var guardScope = this.GetScope(guard, outer);
                stack.Push(new(match, guardScope, IndexEntryKind.Candidates, i));
                stack.Push(new(guard, guardScope, IndexEntryKind.Index));
            }
            else
            {
                stack.Push(new(match, armScope, IndexEntryKind.Candidates, i));
            }

            stack.Push(new(arm.Body, armScope, IndexEntryKind.Index));
        }

        stack.Reverse(start);
    }

    // An arm's guard candidates, after its Pattern's subtree, whose binding patterns' Declare set the form's symbol row: a guarded
    // arm's are declared in the guard's scope (its IndexedPatterns guard row), an unguarded arm's are dropped.
    private void IndexArmCandidates(MatchKoto match, int arm, BindingScope scope)
    {
        var guard = match.Arms[arm].Guard;
        if (guard is not null)
        {
            this.indexedPatterns.AddGuard(guard);
        }

        this.IndexCandidates(match.Arms[arm].Pattern, guard is not null, scope);
    }

    private void IndexCandidates(Koto syntax, bool guarded, BindingScope scope)
    {
        syntax = KotoHelper.UnwrapParentheses(syntax);
        if (syntax is not SyntaxFormKoto form)
        {
            return;
        }

        if (form.Akind == KotoKind.BindingPattern && form.Operands[0] is IdentifierNameKoto name)
        {
            if (!guarded)
            {
                this.symbols.Remove(name);
                return;
            }

            if (this.symbols.TryGetValue(name, out var candidate) && candidate.Name != name.IdentifierName)
            {
                this.symbols.Remove(name);
            }

            var bodySymbol = HirTables.Symbol(form);
            this.Declare(name, name.IdentifierName, BindingSymbolKind.PatternCandidate, form, scope);
            HirTables.WriteSymbol(form, bodySymbol);
            return;
        }

        foreach (var operand in form.Operands)
        {
            this.IndexCandidates(operand, guarded, scope);
        }
    }

    // A named function's symbol in its member scope, an excluded test's included (G660): the declaration is judged in every build.
    private void DeclareFunction(FunctionKoto function, BindingScope scope)
    {
        var memberScope = scope.Owner is SyntaxFormKoto { Akind: KotoKind.ConditionalConformance } ? scope.Parent! : scope;
        var conditional = scope.Owner as SyntaxFormKoto;
        var symbol = this.Declare(function, function.Name, BindingSymbolKind.Function, function, memberScope);
        symbol.ConditionalDeclaration = conditional is { Akind: KotoKind.ConditionalConformance } ? conditional : null;
        // SPEC 15.3.4, 6.1.1, 11.3 (DECISIONS BU-258): a named function's declaring body is the body the walk declares it in, a module's
        // top-level statements and an accessor body included; none for a Type's member.
        symbol.DeclaringBody = this.indexBody;
        // The members of the fixed array and the integer Position witness are receiver functions of internal
        // Kimi groups (SPEC 22.1, 4.6.1, PLAN G32).
        if (memberScope.Owner is StructKoto or EnumKoto or ContractKoto || this.Library.IsBuiltinMemberGroup(memberScope.Owner))
        {
            for (var p = 0; p < function.Parameters.Count; p++)
            {
                if (function.Parameters[p].InternalName == "self")
                {
                    if (symbol.ReceiverIndex >= 0)
                    {
                        this.RecordNumbered(function, BindingRequirement.InvalidTypeFormation, []);
                    }

                    symbol.ReceiverIndex = p;
                }
            }
        }
    }

    // The body that the expression `node` is by itself: a parameter's default (its template), or a Property's initializer; no body for any other node.
    private ExecutableBody ExpressionBody(Koto node) => node.Parent switch
    {
        FunctionKoto { IsGenerated: false } template when DefaultIndex(node, template, out _) is >= 0 and var index => new(this.symbols[template], index),
        PropertyKoto property when ReferenceEquals(property.InitializerKoto, node) => InitializerBody(this.symbols[property]),
        _ => default,
    };

    // Enters `body` for `node`'s subtree: a Body step pushed below its children restores the body the walk was in.
    private void EnterIndexBody(Koto node, BindingScope scope, ExecutableBody body)
    {
        this.indexStack.Push(new(node, scope, IndexEntryKind.Body) { Body = this.indexBody });
        this.indexBody = body;
    }

    private readonly record struct IndexEntry(Koto Node, BindingScope Scope, IndexEntryKind Kind, int Arm = 0)
    {
        // A Body step's body to restore (EnterIndexBody); the default value for every other entry.
        internal ExecutableBody Body { get; init; }
    }

    // The walk's pending entries: one array, grown by doubling and kept across passes, so a warm Bind allocates nothing. As a visitor
    // it pushes the children Koto.VisitChildren walks, which PushChildren gives their scope and context and reverses, so they pop in
    // slot order.
    private sealed class IndexStack : KotoVisitor
    {
        private IndexEntry[] entries = [];

        internal int Count { get; private set; }

        public override void Visit(Koto node) => this.Push(new(node, null!, IndexEntryKind.Index));

        internal void Push(IndexEntry entry)
        {
            if (this.Count == this.entries.Length)
            {
                Array.Resize(ref this.entries, Math.Max(16, this.Count * 2));
            }

            this.entries[this.Count++] = entry;
        }

        internal IndexEntry Pop()
        {
            var entry = this.entries[--this.Count];
            this.entries[this.Count] = default;
            return entry;
        }

        // A node's children: its leading chain, its first slot (Koto.ForEachSlot), in `chain`; its other slots in `slots`.
        internal void PushChildren(Koto node, BindingScope scope, IndexEntryKind chain, IndexEntryKind slots)
        {
            var start = this.Count;
            node.VisitChildren(this);
            for (var i = start; i < this.Count; i++)
            {
                this.entries[i] = new(this.entries[i].Node, scope, i == start && node.AttributeChain is not null ? chain : slots);
            }

            this.Reverse(start);
        }

        // The entries pushed since `start` reversed, so the first pushed pops first.
        internal void Reverse(int start) => Array.Reverse(this.entries, start, this.Count - start);

        internal void Clear()
        {
            Array.Clear(this.entries, 0, this.Count);
            this.Count = 0;
        }
    }
}
