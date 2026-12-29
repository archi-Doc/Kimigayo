// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // A temporary limit, not a rule: the C-layout structs, one in the other by value, that CExchangeable judges on one path (SPEC 22.6).
    // A deeper one is not judged, the import's located Unsupported_Kd. It ends the walk over generic structs that hold one another at
    // two Type arguments, 2^n Types; it goes when the walk judges each declaration once.
    private const int CLayoutFieldBound = 32;

    // IMPL 21.2's one final symbol table: each external symbol's first import's providing library, the reserved supply it names (Module
    // null), else its defining Kotonoha and logical name (SPEC 22.6, IMPL 20.4), and the first known physical signature (ImportAbi).
    private readonly Dictionary<string, (string? Signature, Kotonoha? Module, string Library)> importSymbols = new(StringComparer.Ordinal);
    private readonly List<string?> importSignatures = new();

    // The running pass's import declarations: its part (PassPart, EnterPass).
    private List<BindingSymbol> importDeclarations;

    /// <summary>Gets the import declarations of the latest Bind (SPEC 22.6), the program part's then the library layer's (the composed view): the receiverless function of each <c>#LibraryImport</c>
    /// declaration, whose signature Binding checks as an import's (ImportAbi) beside the declaration's other requirements, in source order,
    /// whatever its verdict; <see cref="LibraryImports"/> are the valid ones. One on a function with a receiver is none here, though
    /// <c>DirectCallOnly</c>, which reads the Attribute, still holds it to direct calls.</summary>
    internal IReadOnlyList<BindingSymbol> ImportDeclarations { get; }

    private static Koto? AttributeTarget(AttributeKoto attribute)
    {
        var target = attribute.Parent;
        while (target is AttributeKoto)
        {
            target = target.Parent;
        }

        return target;
    }

    // SPEC 22.6: string, dynamic collections (SPEC 4.9), object handles (obj, rc, arc; an object borrow is none), function and Closure
    // values, and a borrow of one have no C counterpart. What lies behind a borrow of a borrow is a pointer (CExchangeable).
    private static bool HasNoCCounterpart(BoundType type)
    {
        type = type.SafeReferent ?? type;
        return ReferenceEquals(type, BoundType.String) || type.HandleMode is not null ||
            type.Kind is BoundTypeKind.Array or BoundTypeKind.Dictionary or BoundTypeKind.Function or BoundTypeKind.Closure or BoundTypeKind.FunctionItem;
    }

    // SPEC 22.6: a fixed-width integer Core or f32/f64 by width (i8/u8 share '1'); '?' for any other Type, a wrapping integer included.
    private static char ScalarCode(BoundType type)
        => type.Kind != BoundTypeKind.Primitive ? '?' : type.Name switch
        {
            "i8" or "u8" => '1',
            "i16" or "u16" => '2',
            "i32" or "u32" => '4',
            "i64" or "u64" => '8',
            "f32" => 'f',
            "f64" => 'd',
            _ => '?',
        };

    // A rejected selected attribute is the declaration's failed prerequisite, not another failed requirement (RestOnPart).
    // These markers cannot resolve within this pass; removing or replacing them rebuilds the cause on the next Bind.
    private void InvalidateAttributeTarget(AttributeKoto attribute)
    {
        if (AttributeTarget(attribute) is { } target)
        {
            this.RestOnPart(target, attribute);
        }
    }

    private void IndexLayoutAttribute(AttributeKoto attribute)
    {
        this.ClearFailure(attribute);
        HirTables.WriteState(attribute, BindingState.Unvisited);
        HirTables.WriteMeaning(attribute, null);
        this.nodes.Add(attribute);
        var target = AttributeTarget(attribute);

        if (target is not StructKoto || attribute.LayoutMode is null)
        {
            this.Record(attribute, BindingRequirement.InvalidLayoutAttribute, []);
            this.InvalidateAttributeTarget(attribute);
        }
        else
        {
            Complete(attribute, BoundType.Unit);
        }
    }

    // SPEC 6.7, F.3 (G892): an attribute no kind's row takes (IndexAttribute's fall-through: AttributeKind.Unknown, and #LibraryImport off a
    // function) is an error at its Name, which is no expression: nothing is looked up, so a declaration of the same Name is never consulted.
    // The record is the resolver's plain miss (FailUnselected's), so a use without such a declaration keeps its record. Each argument is an
    // expression of its own, bound for its own failures (SPEC 23.1.2); the attribute rests on the Name's record.
    private BoundType? BindUnreadAttribute(AttributeKoto attribute, BindingScope scope)
    {
        var arguments = attribute.Arguments;
        for (var i = 0; i < arguments.Count; i++)
        {
            this.BindNode(arguments[i], scope);
        }

        var name = attribute.NameSite;
        this.RecordPending(name, BindingRequirement.MissingName, []);
        return this.CompleteDependent(attribute, name);
    }

    // SPEC 22.6: validate each selected import declaration and its defining module's
    // native requirement (SPEC 20.4) without reading native files.
    private void ValidateLibraryImports()
    {
        string? target = null;
        var row = TargetProfile.Find(this.compilation.TargetTriple.Value); // The selected row, or none (a target without a row).
        var symbols = this.importSymbols;
        symbols.Clear();

        // The composed compilation's one table (IMPL 21.2): the frozen library's imports first, so a program's import carries the record;
        // empty in the library pass, whose part ResetPass cleared.
        foreach (var import in this.Library.Layer.Part.Imports)
        {
            var (module, library) = Provider(import.Library, import.Decl.Declaration.CodeContext.Kotonoha);
            symbols.TryAdd(import.Symbol, (import.Signature, module, library));
        }

        var ordinal = 0;
        for (var i = 0; i < this.nodes.Count; i++)
        {
            if (this.nodes[i] is not AttributeKoto { Kind: AttributeKind.LibraryImport } attribute ||
                AttributeTarget(attribute) is not FunctionKoto function)
            {
                continue;
            }

            // SPEC 22.6, 23.1.2 (DECISIONS R7-M150): each row of the table below is its own condition, a fact-less record, its ordinal
            // among the failed ones its condition, as ImportAbi numbers its Types (DIAGNOSTICS 4.3); the shape row stands for
            // IsImportShape's requirements together, a grouping SPEC 23.1.2 allows. The rows reading the function (the body and the
            // shape) and its signature are judged once per declaration, at the #LibraryImport FindAttribute gives (the last written);
            // each Attribute keeps its own rows (one import, the two arguments, the name, the symbol) and its native requirement. The
            // name and the symbol (a reserved external name is none, IMPL 21.2) are read through the two arguments' row, so they rest
            // on it. Each check below reads its own parts only: the native requirement the name, a reserved supply's catalog the name
            // and the symbol, and the signature the receiverless function (IsImportShape's symbol).
            var declares = function.FindAttribute(AttributeKind.LibraryImport) == attribute;
            var import = HirTables.Symbol(function) is { ReceiverIndex: < 0 } receiverless ? receiverless : null;
            var call = attribute.Operand is InvocationKoto { ArgumentNodes.Count: 2 } invocation ? invocation : null;
            var name = ImportName(call, 0);
            var symbol = ImportName(call, 1) is { } external && !IsReservedExternalName(external) ? external : null;
            ReadOnlySpan<bool> holds =
            [
                !declares || (function.Body is null && function.ExpressionBody is null),
                !declares || (import is not null && IsImportShape(function, import)),
                !RepeatedImport(function),
                call is not null,
                call is null || name is not null,
                call is null || symbol is not null,
            ];
            ushort failed = 0;
            foreach (var held in holds)
            {
                if (!held)
                {
                    this.RecordAtOrdinal(attribute, BindingRequirement.InvalidLibraryImport, [], failed++);
                }
            }

            // IMPL 20.4/21.4.7: a reserved supply is any target row's supply of the name, with its fixed kind; an import of a symbol no
            // row's supply of that name provides is an error on every target, and one only another row's supply provides is the selected
            // row's Unsupported (below; SPEC 22 ¶1: validity is target-independent, an Unsupported report may depend on the target). Any
            // other library's Kind is the defining module's requirement's, after self-targeted supply expansion (IMPL 20.4), and decides
            // dllimport generation.
            string? kind = null;
            var reserved = TargetProfile.ReservedSupply(name);
            if (reserved is not null)
            {
                kind = reserved.Kind;
                if (symbol is not null && !TargetProfile.Provides(reserved.Name, symbol))
                {
                    this.Record(attribute, BindingRequirement.UnavailableReservedImport, []);
                }
            }
            else if (name is not null)
            {
                target ??= this.compilation.TargetTriple.ToString();
                var configuration = this.compilation.Configuration(attribute.CodeContext.Kotonoha);
                var requirement = configuration is not null && configuration.NativeRequirements.TryGetValue(target, out var requirements) ? requirements.GetValueOrDefault(name) : null;
                var supply = configuration is not null && configuration.NativeLibraries.TryGetValue(target, out var supplies) ? supplies.GetValueOrDefault(name) : null;
                if (requirement is null && supply is null)
                {
                    this.Record(attribute, BindingRequirement.MissingNativeRequirement, []);
                }
                else
                {
                    kind = requirement?.Kind ?? supply?.Kind;
                }
            }

            string? signature = null;
            if (declares && import is not null)
            {
                this.importDeclarations.Add(import); // An import: its signature is checked, its by-value Types layout uses (R5-M150).
                signature = this.ImportAbi(attribute, function, import, ordinal++);
            }

            // A declaration failing a requirement is no import of the final symbol table, its runtime symbol, its limits or
            // LibraryImports, which read the declaration as a whole (SPEC 22.6, IMPL 21.2).
            if (import is null || name is null || symbol is null || failed != 0)
            {
                continue;
            }

            var identity = Provider(name, attribute.CodeContext.Kotonoha);
            if (signature is not null)
            {
                // IMPL 21.2, 21.4.7: a runtime's own import declarations share the same final symbol table; an import joins one only
                // through the declaring row's supply providing its symbol (its one providing library: a row's supplies' symbol sets are
                // disjoint) with an equal physical Type, and never a declaration carrying an inexpressible ABI attribute. Judged against
                // every row's declarations, so the error is target-independent (SPEC 22 ¶1; the Tatara plan's G1 (i)). The provider is a
                // reserved supply's name, which no program library carries (IMPL 20.4), so the identities compare as the names would.
                if (TargetProfile.TryGetRuntimeDeclaration(symbol, out var declared, out var provider) && (declared != signature || identity != (null, provider)))
                {
                    this.Record(attribute, BindingRequirement.ConflictingRuntimeSymbol, []);
                }
            }

            // IMPL 21.2: one final symbol table; the imports of one symbol agree in their physical signature and their providing library,
            // two independent records (SPEC 23.1.2). Every import joins: a signature is compared only when both are known (an unknown one
            // has its own record), the providing library always (it reads neither the requirement nor the Types).
            ref var entry = ref CollectionsMarshal.GetValueRefOrAddDefault(symbols, symbol, out var known);
            if (!known)
            {
                entry = (signature, identity.Module, identity.Library);
            }
            else
            {
                if (signature is not null && entry.Signature is not null && entry.Signature != signature)
                {
                    this.Record(attribute, BindingRequirement.ConflictingImportSignature, []);
                }

                entry.Signature ??= signature;
                if ((entry.Module, entry.Library) != identity)
                {
                    this.Record(attribute, BindingRequirement.ConflictingImportSupply, []);
                }
            }

            // The import's limits, the located Unsupported_Kd, after its own checks, so a failure above stays its record (DECISIONS BU-92):
            // a dependency module's supplies are not linked yet, but the reserved ones, which the compiler links for every module (IMPL
            // 20.4); the selected row links neither another row's reserved supply or symbol nor a kind outside its Kinds (IMPL 20.4, 21.2;
            // SPEC 22 ¶1). A target without a row is never built, so it reports neither. A later import's conflict above replaces its
            // limit, the edge's and the row's alike (T's ruling 1a, BU-92).
            if (HirTables.State(attribute) != BindingState.Invalid &&
                ((reserved is null && !ReferenceEquals(attribute.CodeContext.Kotonoha, this.compilation.Kotonoha)) ||
                (row is not null && !RowLinks(row, reserved, symbol, kind))))
            {
                this.Record(attribute, BindingRequirement.Unsupported, []);
            }

            // A failure above already made the attribute Invalid; Complete keeps that state.
            Complete(attribute, BoundType.Unit);
            if (HirTables.State(attribute) == BindingState.Resolved && signature is not null && kind is not null)
            {
                this.libraryImports.Add(new(import, name, symbol, kind, signature));
            }
        }

        // IMPL 21.2's providing library (SPEC 22.6, IMPL 20.4): a reserved supply by name, every Kotonoha's and every row's; any other
        // library its defining Kotonoha's logical name. Kotonoha has no == overload: tuple equality compares the module by reference.
        static (Kotonoha? Module, string Library) Provider(string library, Kotonoha kotonoha)
            => (TargetProfile.ReservedSupply(library) is null ? kotonoha : null, library);

        // SPEC 22.6: a direct group or receiverless struct type function (the receiverless symbol) without
        // generic/Origin parameters, specializations or argument defaults.
        static bool IsImportShape(FunctionKoto function, BindingSymbol symbol)
        {
            // Safe or unsafe; borrow annotations introduce the import's own signature Origins (SPEC 22.6).
            if (symbol.Scope.Owner is not (GroupKoto or StructKoto) || function.GenericArguments.Count != 0 || function.IsAnonymous)
            {
                return false;
            }

            for (var p = 0; p < function.Parameters.Count; p++)
            {
                if (function.Parameters[p].DefaultValue is not null)
                {
                    return false;
                }
            }

            // Enclosing generic/Origin parameters would parameterize the import as well.
            for (var container = symbol.Scope.Owner as DeclarationContainerKoto; container is not null; container = container.Parent as DeclarationContainerKoto)
            {
                if (container.GenericParameterNodes.Count != 0 || container.OriginNames.Count != 0)
                {
                    return false;
                }
            }

            return true;
        }

        // SPEC 22.6: one declaration selects one external symbol, so a repeated import is invalid.
        static bool RepeatedImport(FunctionKoto function)
        {
            var imports = 0;
            for (var attribute = function.AttributeChain; attribute is not null; attribute = attribute.AttributeChain)
            {
                if (attribute.Kind == AttributeKind.LibraryImport && ++imports > 1)
                {
                    return true;
                }
            }

            return false;
        }

        // Whether the selected row links an import: a reserved supply's symbol through the row's own supply of that name, and the
        // import's kind among the row's Kinds (an unresolved kind has its own diagnostic).
        static bool RowLinks(TargetProfile row, TargetSupply? reserved, string symbol, string? kind)
            => (reserved is null || (row.Supply(reserved.Name) is { } own && Array.IndexOf(own.Symbols, symbol) >= 0)) &&
                (kind is null || Array.IndexOf(row.Kinds, kind) >= 0);

        // IMPL 21.2 reserves the compiler's and LLVM's external names and the table's on every target (ReservedSymbols: every row's
        // float marker and backend supply's catalog, the memory functions and the C entry), so the names and the supplies cannot drift
        // apart and the error is target-independent (SPEC 22 ¶1).
        static bool IsReservedExternalName(string symbol)
            => symbol.StartsWith("__kimi_", StringComparison.Ordinal) || symbol.StartsWith("llvm.", StringComparison.Ordinal) ||
                Array.IndexOf(TargetProfile.ReservedSymbols, symbol) >= 0;

        // SPEC 22.6: an argument of the two is a nonempty, unlabeled, NUL-free string literal; none when the operand has no two.
        static string? ImportName(InvocationKoto? call, int index)
            => call?.ArgumentNodes[index] is StringLiteralKoto { Literal: { Length: > 0 } value } && call.GetArgumentLabel(index) is null &&
                !value.Contains('\0') ? value : null;
    }

    // SPEC 22.6: the signature is one physical code per result and parameter (PhysicalCode), Unit only as the result; it is null
    // when a Type failed to bind or its decision rests on a failed struct or a generic parameter, each having its own diagnostic, and
    // when a Type has no C counterpart or is outside the table. It reads the receiverless function's Types only, beside the
    // declaration's other requirements (SPEC 23.1.2). Each Type without a C counterpart is an error of its own, its ordinal among them
    // its condition (SPEC 23.1.2, DIAGNOSTICS 4.3), and a Type outside the table makes the import Unsupported beside them, located at
    // the first such Type.
    private string? ImportAbi(AttributeKoto attribute, FunctionKoto function, BindingSymbol import, int ordinal)
    {
        if (ordinal == this.importSignatures.Count)
        {
            this.importSignatures.Add(null);
        }

        var count = function.Parameters.Count + 1;
        Span<char> codes = count <= 64 ? stackalloc char[count] : new char[count];
        var complete = true;
        ushort invalid = 0;
        Koto? unsupported = null;
        for (var i = 1; i <= count; i++)
        {
            var p = i % count; // Source order: the parameters, then the result, whose code comes first.
            if ((p == 0 ? import.Type : this.ParameterSymbol(function, p - 1).Type) is not { } type)
            {
                complete = false;
            }
            else if ((codes[p] = p == 0 && ReferenceEquals(type, BoundType.Unit) ? 'v' : this.PhysicalCode(type)) == '\0')
            {
                this.RecordAtOrdinal(attribute, BindingRequirement.InvalidImportSignature, [], invalid++);
                complete = false;
            }
            else
            {
                complete &= codes[p] != '!';
                unsupported ??= codes[p] == '?' ? (p == 0 ? function.ReturnType! : function.Parameters[p - 1].Type) : null;
            }
        }

        if (unsupported is not null)
        {
            this.RecordLocated(attribute, unsupported.Span);
            return null;
        }

        string? signature = null;
        if (complete)
        {
            var cached = this.importSignatures[ordinal];
            signature = codes.SequenceEqual(cached.AsSpan()) ? cached : new string(codes);
        }

        return this.importSignatures[ordinal] = signature;
    }

    // SPEC 22.6: one decision per parameter or result Type. A Type of the table is its physical code: a scalar (ScalarCode), and a raw
    // pointer or a ref/uniq borrow of a C-exchangeable referent is 'p'. A Type without a C counterpart is '\0', an error; a borrow whose
    // decision rests on a failed struct, and a generic parameter of the declaration's environment or a borrow of one, is '!': an import is
    // never generic (22.6), so the parameter rests on the declaration's reported shape requirement. Any other Type is '?', Unsupported:
    // bool, char, isize/usize, i128/u128, wrapping integers, Never, Unit as a parameter, Tuples, enums (the nonnull Option of a borrow is
    // not laid out yet), Slices, structs and fixed arrays by value, object borrows and borrows of other referents.
    private char PhysicalCode(BoundType type)
        => type.IsPointer ? 'p' :
            HasNoCCounterpart(type) ? '\0' :
            type.SafeReferent is { } referent ?
                this.CExchangeable(referent) switch { true => 'p', false => '?', null => '!' } :
            type.Kind == BoundTypeKind.Parameter ? '!' :
            ScalarCode(type);

    // SPEC 22.6: whether the referent of a parameter's or result's borrow is C-exchangeable: a fixed-width integer Core, f32 or f64, a data
    // pointer (raw/T, ref/T or uniq/T, whatever T is), a positive-length fixed array of eligible elements or an owned C-layout struct
    // (AdtDef.IsCLayout) with eligible prepared Fields. Null when the decision rests on a struct whose declaration or Field Type already
    // failed, which has its own diagnostic, or on a generic parameter (PhysicalCode's '!'). The nonnull Option representation of a borrow
    // is not yet laid out, so Option<ref/T> is not admitted. A struct is judged again only on a longer path than before (visitedParts, one
    // query for the referent), so a shared one costs no second walk and the order of the Fields does not move the limit CLayoutFieldBound.
    private bool? CExchangeable(BoundType referent)
    {
        var query = this.visitedParts.Begin(this.storageVersion);
        var decision = this.CExchangeable(referent, 0, query);
        this.visitedParts.End(query);
        return decision;
    }

    private bool? CExchangeable(BoundType type, byte fields, uint query)
    {
        this.termWalks++;
        if (type.Kind == BoundTypeKind.Primitive)
        {
            return ScalarCode(type) != '?';
        }

        if (type.Kind == BoundTypeKind.Parameter)
        {
            return null;
        }

        if (type.IsPointer || type.SafeReferent is not null)
        {
            return true;
        }

        if (type is { Kind: BoundTypeKind.FixedArray, Semantics: SemanticsKind.Owner, Length: > 0, Components: [var element] })
        {
            return this.CExchangeable(element, fields, query);
        }

        if (type.Semantics != SemanticsKind.Owner || type.Symbol is not { } symbol)
        {
            return false;
        }

        if (this.RecordedFailure(symbol.Declaration) != BindingRequirement.None || this.InvalidDeclarationCause(symbol.Declaration) is not null)
        {
            return null;
        }

        if (symbol.Adt is not { IsCLayout: true } shape || fields == CLayoutFieldBound)
        {
            return false;
        }

        if (this.visitedParts.TryGet(type, query, out var judged) && judged >= fields)
        {
            return true; // Any other answer has ended the walk.
        }

        this.visitedParts.Set(type, query, fields);
        for (var i = 0; i < shape.Types.Count; i++)
        {
            if ((this.StoredType(shape.Types[i], type) is { } field ? this.CExchangeable(field, (byte)(fields + 1), query) : null) is not true and var decision)
            {
                return decision;
            }
        }

        return true;
    }

    // SPEC 6.7.1: the Attribute's own errors (its mode, fragments and storage fragment) and the published declaration facts: IsCLayout for
    // a valid C selection whose layout is available at the declaration, CLayoutUnavailable for one on an open, derived or empty struct,
    // which Layout judges CLayout at each by-value use (SPEC 8.15.3; DECISIONS R4-M134 Q8: no declaration error). A split struct has no
    // failure of its own: it rests on the Field whose SplitCLayoutStorage record is the split's (rule W, SPEC 23.1.2; PLAN G1141).
    private void ValidateLayoutFragments()
    {
        for (var i = 0; i < this.nodes.Count; i++)
        {
            if (this.nodes[i] is not StructKoto container)
            {
                continue;
            }

            string? mode = null;
            AttributeKoto? latestSpecification = null;
            var previousFragment = -1;
            var valid = true;
            for (var attribute = container.AttributeChain; attribute is not null; attribute = attribute.AttributeChain)
            {
                if (attribute.Kind != AttributeKind.Layout)
                {
                    continue;
                }

                if (previousFragment == attribute.FragmentOrdinal)
                {
                    this.Record(attribute, BindingRequirement.InvalidLayoutAttribute, []);
                }

                if (HirTables.State(attribute) == BindingState.Invalid)
                {
                    this.InvalidateAttributeTarget(attribute);
                    valid = false;
                }

                previousFragment = attribute.FragmentOrdinal;
                if (attribute.LayoutMode is { } explicitMode)
                {
                    if (mode is not null && mode != explicitMode)
                    {
                        this.Record(latestSpecification!, BindingRequirement.ConflictingLayout, []);
                        this.InvalidateAttributeTarget(latestSpecification!);
                        valid = false;
                    }
                    else if (mode is null)
                    {
                        mode = explicitMode;
                        latestSpecification = attribute;
                    }
                }
            }

            var storageFragment = -1;
            var instanceFields = 0;
            for (var m = 0; mode == "C" && m < container.Members.Count; m++)
            {
                if (container.Members[m] is PropertyKoto field && IsStoredVariable(field))
                {
                    if (storageFragment >= 0 && storageFragment != field.FragmentOrdinal)
                    {
                        this.Record(field, BindingRequirement.SplitCLayoutStorage, []);
                        this.RestOnPart(container, field);
                        valid = false;
                    }

                    storageFragment = field.FragmentOrdinal;
                    instanceFields += (field.Modifier & ModifierKind.Static) == 0 ? 1 : 0;
                }
            }

            // The published facts, written for every struct in every pass; PrepareStorage reuses a shape created here on a first pass.
            var selected = mode == "C" && valid;
            var unavailable = selected && ((container.Modifier & ModifierKind.Open) != 0 || container.BaseClause is not null || instanceFields == 0);
            var adt = HirTables.Symbol(container)!.Adt ??= new();
            adt.IsCLayout = selected && !unavailable;
            adt.CLayoutUnavailable = unavailable;
        }
    }
}
