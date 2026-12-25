// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// The parts a capability judgment decomposes a Type into (SPEC 15.2.3, 7.7.4, 3.2.1; DECISIONS R7-M595, BU-73).
// - Responsibility: JudgedByDeclaration, whether a judgment reads a Type's declaration or its parts; the two questions a callable is asked,
//   each with one owner: ErasureSubject, what its value holds (SPEC 7.7.4's environment: its captures), and OwnedForm, what
//   OwnedOrigins collects of its own Type (SPEC 15.2.3: its captures with their complete Types and its call signature as instantiated),
//   an Item's signature read from its declaration (ItemForm); JudgedForm, which form a judgment over parts reads (IntrinsicContract's
//   row); EnvironmentTuple, the one form of Type and Origin parts as a Type.
// - Inputs: complete Types: a judgment's subject, an erasure's callable; an Item's declared header and the clauses its declaration bound.
// - Outputs: interned Types whose components, and a Tuple's Origin arguments, are the parts to judge; OwnedForm's null where a call
//   signature is not readable (its header did not bind, or its instance does not form: TyCtxt.ReadableInstance), which each reader answers
//   with BU-22's located limit: at the definition (StructuralCapability), at the stored Type (the component summaries' walk).
// - Invariants: no bound or inherited argument of a callable is a part, only the Types its signature names (SPEC 15.2.3); a Closure's capture i
//   is part i of both forms; an environment Tuple is the only Tuple with Origin arguments, a capability subject and never a value's Type.
// - Prohibitions: no judgment here (StructuralCapability and the component summaries' walk judge the parts); no second decomposition of
//   a callable.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // What each captured Closure holds (ErasureSubject), found once a pass: a Closure captured twice at each of n levels has 2^n paths.
    private readonly Dictionary<BoundType, BoundType> heldByCaptured = new(ReferenceEqualityComparer.Instance);

    // Whether a capability judgment reads a Type's declaration (a struct, enum or other container) rather than its parts (SPEC 4.5: a
    // collection by its element Types, whatever its Symbol).
    private static bool JudgedByDeclaration(BoundType type)
        => type.Kind is not (BoundTypeKind.Array or BoundTypeKind.Dictionary) && type.Symbol?.Declaration is DeclarationContainerKoto;

    // Type parts and Origin parts as one Type (SPEC 7.7.4, 15.2.3): a Tuple of its Type parts whose Origin arguments are its Origin parts.
    // Invariant: it is the only producer of a Tuple with Origin arguments (TyCtxt.Tuple gives none), and that Tuple is a capability subject (a
    // callable's own form, a signature's projection), never a value's Type. A new producer must not reach StructuralCapability.
    private BoundType EnvironmentTuple(ReadOnlySpan<BoundType> types, ReadOnlySpan<BoundOrigin> origins)
        => this.types.Intern(BoundTypeKind.Tuple, null, SemanticsKind.Owner, types, originArguments: origins);

    // SPEC 7.7.4 (DECISIONS R7-M595): what a callable's value holds, an erasure's one subject: a Closure's captures as a Tuple, capture i its
    // component i, where a captured Function Item or common Function value holds nothing (its own environment was Owned at its erasure) and a
    // captured Closure holds what its own captures do; Unit for a callable that holds nothing (a scalar capture is nothing that Owned
    // asks), which no work needs to judge. No argument and no Origin that a call signature or the body names is a part: the required
    // Function Type states the signature.
    private BoundType ErasureSubject(BoundType callable)
    {
        if (callable.Kind != BoundTypeKind.Closure)
        {
            return callable.Kind == BoundTypeKind.FunctionItem ? BoundType.Unit : callable;
        }

        if (this.heldByCaptured.TryGetValue(callable, out var found))
        {
            return found;
        }

        var held = this.RentTypes(callable.Components.Count);
        try
        {
            var holds = false;
            for (var i = 0; i < callable.Components.Count; i++)
            {
                var capture = callable.Components[i];
                held[i] = capture.Kind == BoundTypeKind.Function ? BoundType.Unit : this.ErasureSubject(capture);
                holds |= held[i] is { Kind: not BoundTypeKind.Primitive } or { Semantics: not SemanticsKind.Owner };
            }

            var subject = holds ? this.types.Tuple(held.AsSpan(0, callable.Components.Count)) : BoundType.Unit;
            this.heldByCaptured.Add(callable, subject);
            return subject;
        }
        finally
        {
            this.typeScratch.Return(held, clearArray: true);
        }
    }

    // The Type whose components a judgment of `row` reads where no declaration judges `type`: its own form where the judgment asks Origins
    // (Owned; SPEC 15.2.3), else `type` itself, a Closure by its captures (Copy, SPEC 3.2.1; Transferable, 15.2.4), which a Function Item
    // has none of. Null where a signature is not readable. A judgment in a selection's `view`, where a `static` is no answer (StaticOrigin),
    // reads what a signature closes as BoundOrigin.Closed.
    private BoundType? JudgedForm(BoundType type, in IntrinsicContract row, bool view = false)
        => row.StaticOrigins ? this.OwnedForm(type, view ? BoundOrigin.Closed : BoundOrigin.Static) : type.Kind == BoundTypeKind.FunctionItem ? BoundType.Unit : type;

    // SPEC 15.2.3 (DECISIONS R7-M595, BU-73): the Type whose parts OwnedOrigins(`type`) collects, for the Owned proof and every walk of
    // it: a common Function Type is its call signature with its own per-call Origins closed to `closed` (ClosedSignature: `static` for a
    // proof, BoundOrigin.Closed for what a layer stores, StoredSignature), a Closure its captures, then its closed signature, a Function
    // Item its closed signature (ItemForm); every other Type is itself. Null where a signature is not readable.
    private BoundType? OwnedForm(BoundType type, BoundOrigin closed)
    {
        if (type.Kind == BoundTypeKind.FunctionItem)
        {
            return this.ItemForm(type, closed);
        }

        if (type.Kind != BoundTypeKind.Closure)
        {
            return type.Kind == BoundTypeKind.Function && type.Binder is { } binder ? this.ClosedSignature(type, binder, closed) : type;
        }

        if (this.ClosureSignature(type) is not { } signature)
        {
            return null;
        }

        var count = type.Components.Count;
        var parts = this.RentTypes(count + 1);
        try
        {
            for (var i = 0; i < count; i++)
            {
                parts[i] = type.Components[i];
            }

            parts[count] = this.ClosedSignature(signature, type.Symbol!.Declaration, closed);
            return this.types.Tuple(parts.AsSpan(0, count + 1));
        }
        finally
        {
            this.typeScratch.Return(parts, clearArray: true);
        }
    }

    // SPEC 15.2.3, 15.3.4, 6.1.3 (DECISIONS R7-M595): a Function Item's call signature as OwnedOrigins collects it: its declared input and result
    // Types and the Origins its own relation clauses name (a condition with a rule of its own is none, OriginRelation.Rule), as an
    // environment Tuple. The Origins that the signature itself quantifies are closed to `closed` before the Item's arguments are
    // substituted, since an argument may name the same atoms as fixed Origins (the Item formed in its own body): those its declaration
    // binds, its named and per-call ones and its Constraints' sets', and those of the Containers it is a member of where the Item
    // carries no occurrence of them (ItemDeclaringType; a requirement's reference carries its Contract's). A nested Function Type keeps its own,
    // which its reader closes.
    private BoundType? ItemForm(BoundType item, BoundOrigin closed)
    {
        var function = (FunctionKoto)item.Symbol!.Declaration;
        if (item.Symbol.Type is not { } result)
        {
            return null;
        }

        var clauses = this.originDeclarations.TryGetValue(function, out var origins) ? origins!.Relations : default;
        var parameters = this.RentTypes(function.Parameters.Count);
        var named = this.originScratch.Rent(2 * clauses.Length);
        try
        {
            for (var i = 0; i < function.Parameters.Count; i++)
            {
                if (this.ParameterOf(new(function), i) is not { } parameter)
                {
                    return null;
                }

                parameters[i] = parameter;
            }

            var count = 0;
            foreach (var clause in clauses)
            {
                if (clause.Rule is null)
                {
                    (named[count], named[count + 1]) = (clause.Longer, clause.Shorter);
                    count += 2;
                }
            }

            var signature = this.types.Intern(BoundTypeKind.Function, null, SemanticsKind.Owner, [function.Parameters.Count == 0 ? BoundType.Unit : this.types.Tuple(parameters.AsSpan(0, function.Parameters.Count)), result]);
            var declared = this.EnvironmentTuple([signature], named.AsSpan(0, count));
            return this.ItemType(this.ClosedDeclaration(declared, function, closed, !function.IsRequirement && ItemDeclaringType(item, function) is null), item, function);
        }
        finally
        {
            this.originScratch.Return(named, clearArray: true);
            this.typeScratch.Return(parameters, clearArray: true);
        }
    }

    // ItemForm's closing: `declared` with each Origin that `function`'s signature quantifies as `closed`; `open`: its Containers' too.
    private BoundType ClosedDeclaration(BoundType declared, FunctionKoto function, BoundOrigin closed, bool open)
    {
        var summary = this.SummaryOf(declared);
        var bound = summary.Nodes.Length + summary.RawNodes.Length;
        if (bound == 0)
        {
            return declared;
        }

        var own = this.originScratch.Rent(bound);
        var images = this.originScratch.Rent(bound);
        try
        {
            var body = EnclosingBody(function);
            var count = Collect(summary.RawNodes, Collect(summary.Nodes, 0));
            images.AsSpan(0, count).Fill(closed);
            return count == 0 ? declared
                : this.SubstituteSignature(declared, function, new PerCallImages([], null, null, own.AsSpan(0, count), images.AsSpan(0, count)));

            int Collect(BoundOrigin[] nodes, int count)
            {
                foreach (var atom in nodes)
                {
                    if (atom is { Kind: not (OriginKind.Static or OriginKind.Intersection), Binder: not FunctionTypeKoto, Declaration: { } declaration } &&
                        (IsWithin(declaration, function) || (open && declaration is DeclarationContainerKoto && IsWithin(function, declaration) && (body is null || !IsWithin(body, declaration)))))
                    {
                        own[count++] = atom;
                    }
                }

                return count;
            }
        }
        finally
        {
            this.originScratch.Return(images, clearArray: true);
            this.originScratch.Return(own, clearArray: true);
        }
    }
}
