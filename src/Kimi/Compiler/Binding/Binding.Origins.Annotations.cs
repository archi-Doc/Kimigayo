// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// The Origin of a layer in a Type annotation (SPEC 15.3.1, 15.4.2, 15.4.4): its Type position (TypeContext), a written Origin
// (BindOrigin, BindOriginName, through the candidate a name resolves to: OriginCandidate) or an omitted one (OmittedOrigin), and a
// binder's inputs, whose atoms the omitted Origins of its signature are. A result slot's default (SPEC 15.4.3 rule 4) whose inputs'
// Owned read a region with no answer while a body is bound is judged at Final (R7-O2 O2-F: ProveDefaultOwned, the slot's
// DeferredDefaults row and its obligation, JudgeDeferredDefault). Until then the slot's provisional Origin is its default's meet with
// its own pending atom (the atom PendingOrigin forms; the atom alone over `static`: Provisional), which every reader names and a call
// images operand by operand as any result's; Final proves the atom, which reads as `static` at the intakes every Origin passes
// (CompletedOrigin: DeclaredAtUse and SuppliedAtUse, RegionValue, the C1-F4 view's InternAtom, the Hover printer), so the slot reads as
// its default, or refutes it, and the atom stays Unbound resting on the failed slot (UnboundCause's path b) while the meet's other
// operands are judged (rule W). A header's, bound before a capability answers, is judged where they first answer (JudgeHeaderDefaults), before
// a check compares the header: its row has no atom, so the slot reads as its default. The row also has the signature that must write the slot
// where its inputs lend several Origins (SPEC 15.4.3 rule 2), which only the whole signature answers (LendsOneOrigin). Before Final, DeferredIn and DeferredAtomIn are the one reading of "names an uncompleted deferred atom"
// (a comparison's row, LeavesBodyRows; an erasure's deferral).
// Must not: publish an Origin without the pending atom for a slot that a body deferred before Final, or complete a refuted atom.
public sealed partial class Binding
{
    private readonly DeferredDefaultRows deferredDefaults;

    // The deferred defaults Final proved this pass (CompletedOrigin's gate: no reading changes while it is 0).
    private int completedDefaults;

    // What a name's lookup finds (OriginTargetOf), one kind per arm of FindOriginCandidate.
    private enum OriginTargetKind : byte
    {
        None,
        Duplicate,
        Barred,
        Declared,
        Scalar,
        Input,
        Value,
    }

    // SPEC 15.4.4 (R7-O2 O2-F): `origin` with each deferred slot's atom that Final proved read as `static`, the identity of a meet (so a
    // slot's provisional meet reads as its default), a meet operand by operand; an atom not proven, and any other Origin, as it is. The
    // one completion reading: every reader of an Origin after the slot's resolution passes through it (DeclaredAtUse, SuppliedAtUse,
    // RegionValue, InternAtom, HoverTypeName, SemanticQuery.OriginOf).
    // It is a step before the receiver resolution (DECISIONS R4-M133): a Closure's environment Borrow stays its own atom here, which a
    // record's Supplier and the displays read; a reader that judges reads ResolveReceiver over it (Binding.OriginProof.cs).
    internal BoundOrigin CompletedOrigin(BoundOrigin origin)
    {
        if (this.completedDefaults == 0)
        {
            return origin;
        }

        if (origin.Kind == OriginKind.Unbound)
        {
            return this.DeferredAtom(origin) is { Proven: true } ? BoundOrigin.Static : origin;
        }

        if (origin.Kind != OriginKind.Intersection)
        {
            return origin;
        }

        var image = new CompletedImage(this);
        return this.MeetImage(origin, ref image, out _);
    }

    // For a reader after the pass (SemanticQuery): the Name that declares what a written Origin's Name finds, with the syntax whose text has it: what its own lookup finds
    // (OriginTargetOf), and behind a dot the slot in the Type of what stands before it (ProjectedSlot). Null for a parameter's and a local's Name outside a
    // Function Type, whose symbol the node keeps, and where the lookup finds none.
    internal (Koto At, SourceSpan Name)? OriginNameOf(IdentifierNameKoto name)
    {
        var scope = this.ConstraintScope(name);
        if (name.Parent is MemberAccessKoto { Left: IdentifierNameKoto input, Right: var right } && ReferenceEquals(right, name))
        {
            var type = HirTables.Symbol(input)?.Type ??
                (this.OriginTargetOf(input.IdentifierName, input, scope) is { Kind: OriginTargetKind.Input, Signature: { } around, Input: var at } ? this.BoundInputType(around, at) : null);
            return this.ProjectedSlot(ref type, name.IdentifierName, scope) is >= 0 and var slot ? (type!.Symbol!.Declaration, type.Symbol.Schema!.Origins[slot].Span) : null;
        }

        var target = this.OriginTargetOf(name.IdentifierName, name, scope);
        return target.Declared is { } declared ? (declared, declared.Span)
            : target is { Kind: OriginTargetKind.Input, Signature: FunctionTypeKoto { InputNames: { } inputs } signature } ? (signature, inputs[target.Input].Span)
            : target.Kind == OriginTargetKind.Scalar ? this.DeclaredOriginName(target.Signature ?? target.Scope!.Owner, name.IdentifierName) : null;
    }

    private readonly struct CompletedImage(Binding binding) : IOriginImage
    {
        public BoundOrigin Of(BoundOrigin atom) => binding.CompletedOrigin(atom);
    }

    private static int InputCount(Koto owner) => owner is FunctionKoto f ? f.Parameters.Count : owner is PropertyAccessorKoto ? 2 : owner is FunctionTypeKoto t ? t.Parameters is TupleTypeKoto tuple ? tuple.ElementNodes.Count : 1 : 0;

    // The Origins of a signature's inputs, its atoms at 0 up in the interner's row: each input's own, then those below an input's outer layer (InnerInput).
    private static int InputOriginCount(Koto owner) => InputCount(owner) + OriginAtomRows.InnerInputs(owner).Length;

    private static Koto? InputType(Koto owner, int index) => owner is FunctionKoto f ? f.Parameters[index].Type : owner is PropertyAccessorKoto a ? index == 0 ? a.ReceiverType : a.ValueType : owner is FunctionTypeKoto t ? t.Parameters is TupleTypeKoto tuple ? tuple.ElementNodes[index] : t.Parameters : null;

    private static Koto? ResultType(Koto owner) => owner is FunctionKoto f ? f.ReturnType : (owner as FunctionTypeKoto)?.ReturnType;

    // SPEC 15.3.4: the Origin header that a callable signature writes, or null: the one reader of where a signature writes one.
    private static OriginEntries? HeaderOf(Koto owner) => owner switch { FunctionKoto f => f.OriginHeader, FunctionTypeKoto t => t.OriginHeader, PropertyAccessorKoto a => a.OriginHeader, _ => null };

    // The Name of a signature's input; empty for one of a Function Type without a Name.
    private static string InputName(Koto owner, int index) => owner switch
    {
        FunctionKoto f => f.Parameters[index].InternalName,
        FunctionTypeKoto t => t.InputNames?[index].Name ?? string.Empty,
        _ => index == 0 ? "self" : "value",
    };

    // The input of a signature that has the Name `name`, the first of two; -1 where none has it.
    private static int InputNamed(Koto owner, string name)
    {
        var count = owner is FunctionTypeKoto { InputNames: null } ? 0 : InputCount(owner);
        for (var i = 0; i < count; i++)
        {
            if (InputName(owner, i) == name)
            {
                return i;
            }
        }

        return -1;
    }

    // The safe-borrow layer that a written Type begins with, or null: grouping and `owner/` are no layer (SPEC 15.3.4), and what a pair's is, its Type says (SPEC 8.2.3).
    private static TypeSemanticsKoto? WrittenBorrow(Koto written)
    {
        while (TypeKoto.TransparentInner(written) is { } inner)
        {
            written = inner;
        }

        return written is TypeSemanticsKoto { SemanticsParameter: null } layer && IsBorrow(layer.SemanticsKind) ? layer : null;
    }

    // SPEC 8.13.1: whether a node is one of a `specialize func` header's Type arguments.
    private static bool IsSpecializationArgument(FunctionKoto function, Koto node)
    {
        for (var i = 0; function.IsSpecialization && i < function.GenericArguments.Count; i++)
        {
            if (ReferenceEquals(function.GenericArguments[i], node))
            {
                return true;
            }
        }

        return false;
    }

    // The `specialize func` in whose header's Type arguments a node lies (the nearest enclosing function), or null.
    private static FunctionKoto? SpecializedBy(Koto node)
    {
        for (var current = node; current.Parent is { } parent; current = parent)
        {
            if (parent is FunctionKoto function)
            {
                return IsSpecializationArgument(function, current) ? function : null;
            }
        }

        return null;
    }

    // The conversion whose target holds `syntax`: Type syntax holds no conversion, so it is the first conversion above, reached from its Right.
    private static ConversionKoto? AdaptationTargetOf(Koto syntax)
    {
        for (var current = syntax; current.Parent is { } parent; current = parent)
        {
            if (parent is ConversionKoto conversion)
            {
                return ReferenceEquals(conversion.Right, current) ? conversion : null;
            }
        }

        return null;
    }

    // SPEC 15.3.1 (OriginAtom := Name ("." Name)? | "static" | "(" OriginExpression ")"; OriginExpression := OriginAtom ("and" OriginAtom)*):
    // the parts of a written Origin node, the one decomposition that its binder (BindOrigin), OriginDeclarations' discovery and OriginUseWalk read. A
    // name reads itself; a projection `input.slot` reads its input's name (`first`: the input, `target`: the slot); a parenthesis has one operand
    // (`first`) and a meet two (`first`, `second`); any other node has none of them.
    private static string? OriginParts(Koto syntax, out Koto? first, out Koto? second, out IdentifierNameKoto? target)
    {
        (first, second, target) = (null, null, null);
        switch (syntax)
        {
            case IdentifierNameKoto name:
                return name.IdentifierName;
            case MemberAccessKoto { Left: IdentifierNameKoto input, Right: IdentifierNameKoto slot }:
                (first, target) = (input, slot);
                return input.IdentifierName;
            case ParenthesizedKoto parentheses:
                first = parentheses.Operand;
                return null;
            case BinaryKoto { Akind: KotoKind.And } meet:
                (first, second) = (meet.Left, meet.Right);
                return null;
            default:
                return null;
        }
    }

    // SPEC 15.3.6 ("the declaration, call, contract comparison or other expression that introduces it"; PLAN G2771): the expression a body
    // Type parameterizes or qualifies. Its path climbs the Type positions that hold it (TypeComponent: a Type argument, a generic head, a
    // qualifier) and groupings; the call whose callee that path is (a call, a construction, a Case construction) introduces it, else the
    // path's top does (a Case reference, a read through a qualifier, a function reference; a test's or a conversion's target itself).
    private static Koto IntroducingExpression(Koto type)
    {
        var path = type;
        while (path.Parent is { } parent && (parent is ParenthesizedKoto { Operand: var grouped } ? ReferenceEquals(grouped, path) : HoldsTypeComponent(parent, path)))
        {
            path = parent;
        }

        return path.Parent is InvocationKoto call && ReferenceEquals(call.Method, path) ? call : path;

        static bool HoldsTypeComponent(Koto parent, Koto child)
        {
            for (var i = 0; i < parent.TypeComponentCount; i++)
            {
                if (ReferenceEquals(parent.TypeComponent(i), child))
                {
                    return true;
                }
            }

            return false;
        }
    }

    // The slot of the Origin that a symbol's schema declares as `name`, or -1.
    private static int OriginSlotOf(BindingSymbol? symbol, string name)
    {
        for (var i = 0; symbol?.Schema is { } schema && i < schema.Origins.Count; i++)
        {
            if (schema.Origins[i].Name == name)
            {
                return i;
            }
        }

        return -1;
    }

    // SPEC 15.3.4: the slot a projection's name selects in the Type of its value past that Type's borrow layers (`type` becomes that
    // Type); -1 when the Type declares none.
    private int ProjectedSlot(ref BoundType? type, string name, BindingScope scope)
    {
        while ((type = this.LayerOf(type, scope)) is { Kind: BoundTypeKind.Semantics } && IsBorrow(type.Semantics))
        {
            type = type.Components[0];
        }

        return OriginSlotOf(type?.Symbol, name);
    }

    // SPEC 15.3.1: the Origin a written name selects in its candidate's Type: a projection's (`use` a member access) declared slot past
    // the Type's borrow layers (`type` becomes that Type; `slot` -1 when it declares none), a name's borrow layer's own Origin.
    private BoundOrigin? SelectedOrigin(Koto use, ref BoundType? type, BindingScope scope, out int slot)
    {
        if (use is not MemberAccessKoto { Right: IdentifierNameKoto target })
        {
            slot = -1;
            type = this.LayerOf(type, scope);
            return type is { Origin: { } origin } && IsBorrow(type.Semantics) ? origin : null;
        }

        slot = this.ProjectedSlot(ref type, target.IdentifierName, scope);
        return slot < 0 ? null : QualifierSlot(type!, slot);
    }

    // SPEC 15.3.4, 13.5.5: a Type whose outer layer a Name may reach: an `s/U` as its head, never the original, whose Origin has no name.
    private BoundType? LayerOf(BoundType? type, BindingScope scope) => type is { Kind: BoundTypeKind.SemanticsApplication } ? this.WithHead(type, scope) : type;

    // SPEC 15.4.2 row 1: `owner`'s own Origin for a place that its input `input` omits below its outer layer: slot `slot` of the Type at `use` (-1: a layer's).
    private BoundOrigin InnerInput(Koto owner, int input, Koto use, int slot)
    {
        foreach (var atom in OriginAtomRows.InnerInputs(owner))
        {
            if (ReferenceEquals(atom!.Occurrence, use) && atom.TargetSlot == slot)
            {
                return atom;
            }
        }

        return this.OriginAtom(owner, OriginKind.Input, InputOriginCount(owner), at: (input, use, slot));
    }

    // SPEC 15.3.4: the per-call Origin that the header of a nested signature declares as `name`: as an inner input's, but at no input, and its place is the Name.
    private BoundOrigin HeaderOrigin(Koto signature, IdentifierNameKoto name) => this.InnerInput(signature, -1, name, 0);

    private BoundType? BoundInputType(Koto owner, int index)
        => ReferenceEquals(owner, this.closureHeader) && InputType(owner, index) is SyntaxFormKoto { Akind: KotoKind.InferredType }
            ? this.closureHeaderInputs!.Components[index]
            : owner is PropertyAccessorKoto accessor ? index == 0 ? Accessor(accessor).Receiver : Accessor(accessor).Input : InputType(owner, index) is { } inputType ? HirTables.TypeOf(inputType) : null;

    private TypeBindingContext TypeContext(Koto syntax)
    {
        // SPEC 15.4.2, 13.5.1: a conversion target in an Explicit, Expression, InstanceStorage or StaticStorage declaration row (a static
        // initializer's target takes the operand's Origins, but an object target's omission, which is the row's located limit (PLAN G203))
        // reads Given; Local (R4-M112, SPEC 15.4.4), Result and Parameter keep their rows.
        var row = this.DeclarationContext(syntax);
        return row.Position is TypePosition.Explicit or TypePosition.Expression or TypePosition.InstanceStorage or TypePosition.StaticStorage && AdaptationTargetOf(syntax) is { } conversion
            ? new(TypePosition.Given, conversion) : row;
    }

    // The one decision of a Type's declaration row (SPEC 15.4.2). A Type in a Pattern, which only a Case reference writes (SPEC F.10.3), is Given
    // the matched Type (SPEC 6.5.2), wherever its match stands. A Type reached from a function's or an accessor's body, outside a local and a
    // Pattern, is in an expression of the body: Expression, owned by the expression that introduces it (PLAN G2771); every other child of a
    // function, its clauses included (DECISIONS BU-100), is Explicit. A Property's row is static or instance storage by the Property (IsStatic),
    // whatever scope of its initializer asks. Beside the row it answers whether the Type stands in an expression (InExpression): a length argument
    // is a function's (SPEC 4.4), so it always does.
    private TypeBindingContext DeclarationContext(Koto syntax)
    {
        for (var current = syntax; current.Parent is { } parent; current = parent)
        {
            if (IsTestTarget(current))
            {
                return new(TypePosition.TestTarget, parent); // Wherever the test or cast stands, a local's initializer included; what it omits asks for no InExpression.
            }

            if (parent is FixedArrayTypeKoto array && ReferenceEquals(array.Length, current))
            {
                return this.DeclarationContext(parent) with { InExpression = true };
            }

            if (parent is FunctionTypeKoto signature)
            {
                for (var i = 0; !ReferenceEquals(signature.ReturnType, current) && i < InputCount(signature); i++)
                {
                    if (IsWithin(syntax, InputType(signature, i)!))
                    {
                        return new(TypePosition.Parameter, signature, i, true);
                    }
                }

                return new(TypePosition.Result, signature); // SPEC 15.3.4: a nested signature's own rows (BindFunctionType).
            }

            if (parent is SyntaxFormKoto { Akind: KotoKind.CasePattern } pattern && ReferenceEquals(pattern.Operands[0], current))
            {
                return new(TypePosition.Given, current);
            }

            if (parent is PropertyAccessorKoto accessor)
            {
                if (ReferenceEquals(accessor.Body, current))
                {
                    return new(TypePosition.Expression, IntroducingExpression(syntax), InExpression: true);
                }

                return ReferenceEquals(accessor.ReceiverType, current) || ReferenceEquals(accessor.ValueType, current)
                    ? new(TypePosition.Parameter, accessor, ReferenceEquals(accessor.ReceiverType, current) ? 0 : 1, true)
                    : new(TypePosition.Explicit, accessor);
            }

            if (parent is FunctionKoto function)
            {
                if (ReferenceEquals(function.ReturnType, current))
                {
                    return new(TypePosition.Result, function);
                }

                var expression = ReferenceEquals(function.BaseInitializer, current);
                for (var i = 0; i < function.Parameters.Count; i++)
                {
                    if (ReferenceEquals(function.Parameters[i].Type, current))
                    {
                        return new(TypePosition.Parameter, function, i, true);
                    }

                    expression |= ReferenceEquals(function.Parameters[i].DefaultValue, current);
                }

                if (ReferenceEquals(function.Body, current) || ReferenceEquals(function.ExpressionBody, current))
                {
                    return new(TypePosition.Expression, IntroducingExpression(syntax), InExpression: true);
                }

                // SPEC 8.13.2, 15.4.2 ("Accessor or specialization: the inherited contract first"): a specialization's Type argument
                // is the original's T, whose Origins each call supplies: an omitted aggregate slot is the header's universal input
                // Origin, which the restated contract then inherits (CompleteImplementationOrigins); none is written
                // (PrepareSpecializations' Unwritten). It is no parameter: InputIndex stays -1.
                return IsSpecializationArgument(function, current) ? new(TypePosition.Parameter, function, -1) : new(TypePosition.Explicit, function, InExpression: expression);
            }

            if (parent is VariableKoto variable)
            {
                if (variable is PropertyKoto { DeclarationKind: PropertyDeclarationKind.Computed or PropertyDeclarationKind.Requirement } property && property.GetAccessor(PropertyAccessorKind.Get) is { } getter)
                {
                    return new(TypePosition.Result, getter);
                }

                return variable is PropertyKoto
                    ? new(IsStatic(this.symbols[variable]) ? TypePosition.StaticStorage : TypePosition.InstanceStorage, variable, InExpression: ReferenceEquals(variable.InitializerKoto, current))
                    : new(TypePosition.Local, variable);
            }
        }

        return new(TypePosition.Explicit, syntax);
    }

    // SPEC 15.3.3, 15.6.1 (PLAN G2134): a Type of a declaration's storage or specification outside every signature, body, local, formation
    // root and Function Type (FormationEnd: a Type a Constraint names at a Contract's declaration or in a `when` condition, which the
    // declaration assumes and its users prove, SPEC 8.4.3, 8.5.3, 8.5.4, 8.6.1, 8.8.1, 6.1.4), where an abstract Type's owned atom forms no
    // declaration row (CollectDeclarationRows). A nested signature's result counts so in a Contract's own Type, whose conditions each conformance
    // publishes (SPEC 8.6.1; PublishedTypes), and is else judged where it is written (SPEC 15.3.4).
    private bool StoredTypeSite(Koto syntax)
    {
        var end = this.ConstraintScope(syntax).Owner is ContractKoto ? WrittenRoot(syntax) : FormationEnd(syntax);
        return end.Parent is not FunctionTypeKoto && FormationRoot(end) is null &&
            this.TypeContext(end) is { Position: TypePosition.InstanceStorage } or { Position: TypePosition.Explicit, Owner: not (FunctionKoto or PropertyAccessorKoto) };
    }

    // `resting` is what the name's Origin rests on, which BindOrigin completes the node on: its failed Type source (FailedTypeSource) or a header
    // without its inherited names (UnboundOrigin).
    private BoundOrigin? BindOriginName(string name, Koto use, BindingScope scope, out Koto? resting)
    {
        resting = null;
        if (name == "static")
        {
            return BoundOrigin.Static;
        }

        if (this.OriginCandidate(name, use, scope, out var scalar, out var carrier, out var refused) is not { } candidate)
        {
            return null; // SPEC 15.3.4, 23.1.2: the lookup failed the use (its own record); the Origin reads that failed input.
        }

        if (candidate)
        {
            if (refused is not null)
            {
                this.RestOnRefusedOrigins(use, refused);
                return null;
            }

            if (scalar is not null)
            {
                return scalar;
            }

            if (this.SelectedOrigin(use, ref carrier, scope, out _) is { } origin)
            {
                return this.UnmergedSelection(origin, use, HirTables.Symbol(use));
            }

            if (HirTables.Symbol(use) is { Slot: ReceiverSlot } receiver)
            {
                return this.ReceiverOrigin(receiver); // SPEC 5.7, 15.2.1: in a constructor or drop, `self` is the receiver's Origin.
            }

            resting = this.FailedTypeSource(use, carrier);
            if (resting is null)
            {
                this.Record(use, BindingRequirement.InvalidOrigin, []);
            }

            return null;
        }

        return this.UnboundOrigin(name, use, scope, out resting);
    }

    // SPEC 15.3.1, 23.1.2: a written Origin expression. A parenthesis or meet whose operand did not resolve has no Origin for that
    // reason alone and rests on the operand (CompleteDependent), which reports the cause; only a failure of its own is its record. It binds
    // as the slot it names (SlotAtUse): a `let` region's value is read at each use (PLAN G492-a (ii); Binding.LocalRegions.cs's contract).
    // A node bound again (in a local's annotation or an associated application's list) is decided again: the earlier attempt's failure leaves
    // first, so the node keeps this attempt's outcome alone and a Resolved node no failure (Binding.Problems' invariant). Only this binder's
    // own checks record at a written Origin node while it can be bound again.
    private BoundOrigin? BindOrigin(Koto syntax, BindingScope scope)
    {
        if (this.RecordedFailure(syntax) != BindingRequirement.None)
        {
            this.ClearFailure(syntax);
        }

        if (IsRecovery(syntax, out _))
        {
            this.Record(syntax, BindingRequirement.InvalidOrigin, []);
            return null;
        }

        BoundOrigin? result = null;
        Koto? failedOperand = null;
        var read = OriginParts(syntax, out var first, out var second, out var target);
        if (target is null && read is not null)
        {
            result = this.BindOriginName(read, syntax, scope, out failedOperand);
        }
        else if (second is not null)
        {
            var left = this.BindOrigin(first!, scope);
            var right = this.BindOrigin(second, scope);
            failedOperand = FailedOperand(first!) ?? FailedOperand(second);
            if (left is not null && right is not null)
            {
                result = this.Meet(left, right);
            }
        }
        else if (target is null && first is not null)
        {
            result = this.BindOrigin(first, scope);
            failedOperand = FailedOperand(first);
        }
        else if (target is not null && first is { } input)
        {
            var found = this.OriginCandidate(read!, syntax, scope, out _, out var type, out var refused);
            if (found is true)
            {
                failedOperand = this.FailedTypeSource(input, type);
                result = this.SelectedOrigin(syntax, ref type, scope, out var slot);
                var schema = type?.Symbol?.Schema;
                var declared = slot >= 0;
                if (refused is not null)
                {
                    this.RestOnRefusedOrigins(syntax, refused);
                    result = null;
                }
                else if (result is not null)
                {
                    // The limit decides before the writes, so a rejected projection leaves no Origin on its target.
                    result = this.UnmergedSelection(result, syntax, HirTables.Symbol(input));
                    if (result is not null)
                    {
                        HirTables.WriteState(target, BindingState.Resolved);
                        HirTables.WriteState(input, BindingState.Resolved);
                        HirTables.WriteMeaning(target, result);
                    }
                }
                else if (failedOperand is null)
                {
                    // SPEC 15.2.1, 15.3.2: the projection's own failure: a slot the Type does not declare, with the Type's declaration
                    // related (role 1, "header" or "type"), a Type without slots, a scalar Origin (`a.z`), which has no Type, or a value
                    // without a Type whose source has no record to rest on (FailedTypeSource).
                    this.Record(syntax, BindingRequirement.InvalidOrigin, type?.Symbol is { Schema: not null } symbol ? [new(ProblemFactKind.Related, this.FactSite(symbol.Declaration!), 1)] : []);
                }
            }
            else if (found is false)
            {
                this.Record(syntax, BindingRequirement.InvalidOrigin, []); // SPEC 15.3.4: `input` names no Origin, value or set.
            }
        }
        else
        {
            // The parser builds no other form (ParseOriginAtom); an ErrorKoto is a recovery, answered above.
            throw new InvalidOperationException("A written Origin has none of SPEC 15.3.1's forms (InternalInvariant).");
        }

        if (result is not null && this.StillInferred(result, syntax))
        {
            this.RecordLocated(syntax, syntax.Span);
            return null;
        }

        if (result is not null)
        {
            result = this.SlotAtUse(this.InitializerSlot(result), syntax);
            if (!ReferenceEquals(this.RestingPart(result), syntax))
            {
                HirTables.WriteState(syntax, BindingState.Resolved); // The name of an Origin that stays open keeps its record (OmittedOrigin).
            }

            HirTables.WriteMeaning(syntax, result);
        }

        if (result is null || !OriginVisible(result, syntax))
        {
            // SPEC 23.1.2 (rule W): a failed operand's record, or that of a named value's failed Type source, is the cause. Without one, a
            // null result has the outcome its branch left at this node, and an Origin that is not visible here is the node's own failure.
            if (failedOperand is not null)
            {
                this.CompleteDependent(syntax, failedOperand);
            }
            else if (result is not null)
            {
                this.Record(syntax, BindingRequirement.InvalidOrigin, []);
            }
        }

        return result;

        Koto? FailedOperand(Koto operand) => this.IsUnresolvedPrerequisite(operand) ? operand : null;
    }

    // SPEC 15.3.6, 15.4.4: whether `origin`, or an operand of it, is a variable that a local's declaration still infers while `use` stands outside that
    // local: in another local, which its initializer demanded by a use of a function whose header has a length that reads that one ahead (SPEC 9.6).
    // Only the inferring local's Type gets its solution (InferLocalOrigins), so the name has no Origin yet: a located limit. A slot that rests on a
    // failed part names no Origin at all.
    private bool StillInferred(BoundOrigin origin, Koto use)
    {
        for (var i = 0; i < origin.Operands.Count; i++)
        {
            if (this.StillInferred(origin.Operands[i], use))
            {
                return true;
            }
        }

        return (origin.Kind == OriginKind.Inference || (origin.Kind == OriginKind.Unbound && this.UnboundCause(origin) is null)) && !IsLocalRegion(origin) &&
            origin.Binder is { } binder && AnnotatedLocal(binder) is { } local && !IsWithin(use, local);
    }

    // SPEC 23.1.2 (PLAN G2165): a written Origin's name or projection that reads a value is a use of it. Where the value has no Type
    // (`carrier`, OriginCandidate's), the Origin reads the part that gives it one, TypeSource (a parameter's written Type, a capture's
    // written entry, a local's declaration), and rests (BindOrigin's CompleteDependent) on the record that part's failure is, its own or
    // the one it rests on (ReportedRecord, the test of dependence on an input). Otherwise it keeps its own record, as a value whose Type has no
    // borrow Origin does (SPEC 15.2.1). Its two callers name it, so the record rests on the part whatever the name's lookup read (PLAN G2190: a
    // capture's reads nothing).
    private Koto? FailedTypeSource(Koto name, BoundType? carrier)
        => carrier is null && HirTables.Symbol(name) is { } value && TypeSource(value) is { } source ? this.ReportedRecord(source) : null;

    // True when the name has an Origin-context candidate (its Origin, carrier or set in the outputs), false when it has none, and null when
    // the lookup itself failed the use: a same-scope conflict between value and Origin roles, its DuplicateBinding_Kd, or a name that a named
    // nested function may not use (Barred), its InvalidOriginBinding_Kd (SPEC 15.3.4).
    // A declared Name without an Origin yields one that is not known (UnknownOrigin), or the node that failed as `refused` (RestOnRefusedOrigins), which binds nothing.
    // SPEC 15.3.4, 15.4.4: a name of a local, its value or its set, outside that local's own declaration reads the local's declared Type, so it demands
    // the declaration as a value use does (QueryValueType). It is the first to ask only in a local that the length of a named function's header reads
    // ahead of its statement (SPEC 9.6; PLAN G3688). A local's own declaration reads its declared Type as it forms and is
    // never demanded from inside it (SPEC 9.3). A written entry selects its environment binding, whose Type its entry fixes (SPEC 7.7.2): a
    // literal's body binds behind its environment (BindConcreteClosure).
    private bool? OriginCandidate(string name, Koto use, BindingScope scope, out BoundOrigin? scalar, out BoundType? carrier, out Koto? refused)
    {
        // What a name in a body's function's clause demands (a set, a parameter) is its own declaration's, no clause's Type, so it binds outside the
        // clause's state (PLAN G2437).
        var clause = this.bindingConstraintTypes;
        this.bindingConstraintTypes &= !this.clausesBindable;
        var found = this.FindOriginCandidate(name, use, scope, out scalar, out carrier, out refused);
        this.bindingConstraintTypes = clause;
        return found;
    }

    private bool? FindOriginCandidate(string name, Koto use, BindingScope scope, out BoundOrigin? scalar, out BoundType? carrier, out Koto? refused)
    {
        scalar = null;
        carrier = null;
        refused = null;
        var target = this.OriginTargetOf(name, use, scope);
        var current = target.Scope!;
        var nameNode = use is MemberAccessKoto member ? member.Left : use;
        if (target.Declared is { } declared)
        {
            // What declares the name forms first, which also refuses a name that hides another (BeginOriginDeclaration).
            if (this.RefusalOf(declared) is null)
            {
                if (target.Symbol is { } local)
                {
                    this.QueryValueType(local);
                }
                else
                {
                    this.FormDeclarationOf(OriginOwner(declared)!, current);
                }
            }

            scalar = this.UnknownOrigin(declared);
            refused = scalar is not null ? null : this.RefusalOf(declared) ?? this.FailedAnnotation(declared);
            if (scalar is not null || refused is not null)
            {
                return true; // The name has its record.
            }
        }

        if (target.Kind == OriginTargetKind.Duplicate)
        {
            this.Record(use, BindingRequirement.Duplicate, []);
            return null;
        }

        if (target.Barred is var (at, part, role))
        {
            ProblemFact found = new(ProblemFactKind.Related, this.FactSite(at), role);
            this.Record(use, BindingRequirement.InvalidOrigin, part is { } span ? [found, LocatedFact(at, span)] : [found]);
            return null;
        }

        if (target.Kind == OriginTargetKind.Declared)
        {
            scalar = this.DeclaredOrigin(target.Declared!, current);
            return true;
        }

        if (target.Kind == OriginTargetKind.Scalar)
        {
            // The Origin that the declaration's completion put in its place (RewriteDeclaredTypes).
            scalar = this.originDeclarations.GetValueOrDefault(current.Owner) is { Completed: true } completed ? this.ResolveOrigin(target.Scalar!, completed) : target.Scalar;
            return true;
        }

        if (target.Kind == OriginTargetKind.Input)
        {
            if (target.Symbol is { } parameter)
            {
                HirTables.WriteSymbol(nameNode, parameter);
            }

            var signature = target.Signature ?? current.Owner;
            var (syntax, waiting) = (InputType(signature, target.Input), this.withheldTypes);
            carrier = this.BoundInputType(signature, target.Input);
            if (carrier is null && syntax is not null)
            {
                // SPEC 15.3.4: the bare Name reaches the borrow layer that the input writes, whatever stands below it, so a clause does not ask for the Type: it may stand before what says that Type, a
                // conformance or another clause (SPEC 7.5). A written Origin is bound here once: its node keeps the answer. Where it has none, or the layer names itself, the Type has the record.
                if (this.ClausesOpen && use is not MemberAccessKoto && WrittenBorrow(syntax) is { } layer && this.resolvingTypes.Add(syntax))
                {
                    scalar = layer.OriginEntries?.Items[0] is not { } entry ? this.OmittedOrigin(syntax, current, this.TypeContext(syntax), IsExclusive(layer.SemanticsKind), -1)
                        : HirTables.State(entry.Value) == BindingState.Unvisited ? this.WrittenOrigin(entry, current)
                        : HirTables.State(entry.Value) == BindingState.Resolved ? HirTables.Meaning(entry.Value) as BoundOrigin : null;
                    this.resolvingTypes.Remove(syntax);
                    if (scalar is not null)
                    {
                        return true;
                    }
                }

                carrier = this.BindType(syntax, current);
                if (this.bindingConstraintTypes && carrier?.NamesAssociatedProjection == true)
                {
                    this.Unbind(syntax); // SPEC 8.5.5 (PLAN G3943): a clause keeps its projections as written and reads this Type for its Origin alone; the header, which gives them their values, binds it.
                }
            }

            if (Withheld(syntax, carrier) && !this.AwaitsValue(carrier!))
            {
                this.withheldTypes = waiting; // The input's value has failed, so the node that names it does not wait (BindType).
            }

            refused = carrier is null && target.Signature is not null ? syntax : null; // An input of a Function Type has no symbol to rest on (FailedTypeSource).
            return true;
        }

        if (target.Kind == OriginTargetKind.Value)
        {
            var symbol = target.Symbol!;
            HirTables.WriteSymbol(nameNode, symbol);
            if (!ReferenceEquals(symbol.Declaration, OriginOwner(use)) && !this.WrittenLocal(symbol))
            {
                this.QueryValueType(symbol);
            }

            carrier = symbol.Type ?? (symbol.Declaration is VariableKoto { TypeKoto: { } written } ? this.WrittenLocalType(written, symbol.Scope) : null);
            return true; // An unsuitable nearest candidate never falls through.
        }

        return false;
    }

    // SPEC 15.3.4, 15.4.4 (PLAN G2869): whether a local's written Type states each of its Origins: it is no array annotation
    // (InferArrayAnnotation) and it omits and declares none, so the initializer gives it nothing and a name of the local reads the Type alone.
    // Such a name is asked before the local has its Type only behind a length of a named function's header, which reads a later local ahead (SPEC 9.6),
    // also while the local's own initializer calls that function. This binds the written Type, since only its binding tells an omitted Origin
    // (OmittedOrigin's atom at a part of the annotation: the local's row in originDeclarations is kept across passes, so it tells none).
    private bool WrittenLocal(BindingSymbol local)
    {
        if (local is not { Kind: BindingSymbolKind.Local, Type: null, Declaration: FieldKoto { TypeKoto: { } annotation } variable } ||
            ArrayShapeSyntax(annotation) is FixedArrayTypeKoto)
        {
            return false;
        }

        this.StateAround(variable); // As BindVariable's demand.
        return this.WrittenLocalType(annotation, local.Scope) is { } written && !Omits(this.SummaryOf(written).Nodes, annotation);

        static bool Omits(BoundOrigin[] origins, Koto annotation)
        {
            foreach (var origin in origins)
            {
                if (origin is { Kind: OriginKind.Inference, Open: false, Binder: { } use } && IsWithin(use, annotation))
                {
                    return true;
                }
            }

            return false;
        }
    }

    // FindOriginCandidate's lookup, which demands and writes nothing: the candidate a name finds and the scope it finds it in, by OriginCandidate's
    // rule. A Name of a Function Type around the use (Signature); else a name that the use's own Origin owner declares; else, from the innermost scope out: a candidate that a named function between it and
    // the use may not name (Barred), a same-scope conflict (Duplicate), a scalar Origin, a declared name (Symbol: the local that a local's one
    // demands), an input of the scope's owner (Symbol: the scope's binding of the name), or a visible local, parameter or capture; else none. While a root
    // specialization awaits its inherited names, the lookup ends at its scope: they are nearer than a local around it (SPEC 8.13.2). Around a member's
    // header stand no locals, and a slot of the Type around, which an inherited name may hide in the second binding, is read in the first one as well.
    private OriginTarget OriginTargetOf(string name, Koto use, BindingScope scope)
    {
        var owner = OriginOwner(use);
        for (var node = use.Parent; node is not null && !ReferenceEquals(node, owner); node = node.Parent)
        {
            // SPEC 15.3.4: the Function Types around the use, from the inside; each is searched as a scope is, its header before its inputs' Names.
            if (node is not FunctionTypeKoto signature)
            {
                continue;
            }

            if (HeaderOf(signature) is { } header && HeaderName(header, name) is { } declared)
            {
                // One that repeats or hides another declares nothing; one that the signature does not need is an Error that still declares.
                return this.RecordedFailure(declared) != BindingRequirement.Duplicate ? new(OriginTargetKind.Scalar, scope, Scalar: this.HeaderOrigin(signature, declared), Signature: signature)
                    : new(OriginTargetKind.Declared, scope, declared);
            }

            if (InputNamed(signature, name) is >= 0 and var input)
            {
                return new(OriginTargetKind.Input, scope, Input: input, Signature: signature);
            }
        }

        if (owner is not null && !ReferenceEquals(owner, scope.Owner) &&
            this.originDeclarations.GetValueOrDefault(owner)?.DeclaredAt(name) is { } own && Sees(owner))
        {
            return new(OriginTargetKind.Declared, scope, own);
        }

        var outside = false; // Whether a named function lies between the use and the scope (SPEC 15.3.4).
        for (var current = scope; current is not null; outside |= current.Owner is FunctionKoto { IsAnonymous: false }, current = this.AwaitsNames(current) && HeaderRank(HirTables.Symbol(current.Owner)!) == RootRank ? null : current.Parent)
        {
            // SPEC 15.8.2: a literal's own header never sees its environment bindings (VisibleAt), and a named function in its body none at all: whether
            // they are formed yet decides no name (15.3.4).
            var visibleValue = current.Values.TryGetValue(name, out var competing) &&
                competing.Kind is BindingSymbolKind.Local or BindingSymbolKind.Parameter or BindingSymbolKind.Capture &&
                !(outside && competing.Kind == BindingSymbolKind.Capture) && this.VisibleAt(competing, use);
            var origin = current.Origins?.GetValueOrDefault(name);
            var declared = this.originDeclarations.GetValueOrDefault(current.Owner)?.DeclaredAt(name);
            if ((origin is not null || declared is not null) && !IsWithin(use, current.Owner))
            {
                // SPEC 15.3.4: what a declaration declares is visible inside it alone. An accessor's scope also binds its Property's Type, which
                // sees the receiver there (SPEC 11.4) and no Origin of the accessor.
                (origin, declared) = (null, null);
            }

            // SPEC 15.3.4: a signature's names come before what the same declaration declares elsewhere, and that before what a local's annotation declares
            // in its block.
            Koto? demanded = null;
            if (declared is null && current.DeclaredOrigins?.TryGetValue(name, out var local) == true && OriginOwner(local) is { } declarer && Sees(declarer))
            {
                (declared, demanded) = (local, ReferenceEquals(declarer, owner) ? null : declarer);
            }

            // SPEC 15.3.4: a named nested function names no Origin of a local around it (role 2: the local, or a name that its annotation declares) and
            // none of a Closure around it (role 3: a written entry, a parameter, a name of the header). The candidate ends the lookup and demands
            // nothing, so an entry is read from the list, formed or not; what an omitted list captures is none (visibleValue).
            if (outside)
            {
                var literal = current.Owner is FunctionKoto { IsAnonymous: true } closure ? closure : null;
                (Koto At, SourceSpan? Part, int Role)? barred = literal is not null && CaptureEntryOf(literal, name) is { } entry ? (entry, null, 3)
                    : demanded is not null ? (declared!, null, 2)
                    : visibleValue && competing!.Kind == BindingSymbolKind.Local ? (competing.Declaration, null, 2)
                    : literal is null ? null
                    : declared is not null ? (declared, null, 3)
                    : origin is not null ? (HeaderName(HeaderOf(literal)!, name)!, null, 3)
                    : visibleValue ? (literal, literal.Parameters[competing!.Slot].InternalNameSpan, 3) : null;
                if (barred is not null)
                {
                    return new(OriginTargetKind.Barred, current, Barred: barred);
                }
            }

            // A refused name rests on its record alone, whatever value of the scope it would clash with.
            var declaring = demanded is null ? null : HirTables.Symbol(demanded);
            if (visibleValue && (origin is not null || (declared is not null && this.RefusalOf(declared) is null)))
            {
                return new(OriginTargetKind.Duplicate, current, declared, declaring);
            }

            if (origin is not null)
            {
                return new(OriginTargetKind.Scalar, current, Scalar: origin);
            }

            if (declared is not null)
            {
                return new(OriginTargetKind.Declared, current, declared, declaring);
            }

            // SPEC 7.2.3 with 15.3.4 (the owner's D-1236 (A)): a parameter the position may not name, a later one in its function's
            // default, is no candidate, as for a value (ParameterVisible).
            if (competing is not null && !ParameterVisible(competing, use))
            {
                continue;
            }

            if (InputNamed(current.Owner, name) is >= 0 and var at)
            {
                return new(OriginTargetKind.Input, current, Symbol: current.Values.GetValueOrDefault(name), Input: at);
            }

            if (visibleValue)
            {
                return new(OriginTargetKind.Value, current, Symbol: competing);
            }
        }

        return new(OriginTargetKind.None);

        // SPEC 15.3.4, 9.3: whether the use sees what the annotation of `local` declares: in its Type and the following scope, not in its
        // initializer. Every other owner's names are visible throughout it.
        bool Sees(Koto local) => !ReferenceEquals(local, owner) ? local.Span.End <= use.Span.Start : local is not VariableKoto { InitializerKoto: { } initializer } || !IsWithin(use, initializer);
    }

    // The Name of an Origin that `owner` declares as `name`: a slot of its schema, a header's of a nested signature, an associated Type's parameter; what a
    // specialization or an override inherits is the original's (SPEC 8.13.2).
    private (Koto At, SourceSpan Name)? DeclaredOriginName(Koto owner, string name)
    {
        if (HirTables.Symbol(owner) is var symbol && OriginSlotOf(symbol, name) is >= 0 and var slot)
        {
            return (owner, symbol!.Schema!.Origins[slot].Span);
        }

        if (owner is FunctionKoto { InheritsContract: true } header)
        {
            return (header.IsOverride ? this.TryGetVirtualOverride(header, out var inherited) ? inherited.Slot.Original : null : this.GetSpecializationOriginal(header)) is { } original
                ? this.DeclaredOriginName(original, name) : null;
        }

        return (HeaderOf(owner) ?? (AssociatedHead(owner) as OriginApplicationKoto)?.OriginEntries) is { } entries && HeaderName(entries, name) is { } declared ? (declared, declared.Span) : null;
    }

    // What the inputs of a signature lend to a layer or slot that its result omits (InputLoan): Origin, null for none; Every, whether an input lends in
    // every case; Several, whether two lend Origins that are not one object. Not known yet: Waits, for an input's Type that holds a value not inferred yet
    // (SPEC 8.5.5); Unsettled, for a pair layer's cases.
    private readonly record struct Loan(BoundOrigin? Origin, bool Every, bool Several = false, bool Waits = false, bool Unsettled = false);

    // SPEC 15.4.3: a borrowed receiver's outer Origin alone, whatever the other inputs borrow (rule 1), else the direct borrowed inputs' (rule 2), each input
    // read as formed so far. A withheld one whose outer layer is known and no borrow lends nothing, whatever the value is; any other is waited for. A
    // slot (`slot`) that no input lends to in every case needs each input Owned (rule 4), which only its whole Type says. A failed input lends nothing, one
    // whose value failed (AwaitsValue) included (SPEC 23.1.2). The Type of one that an anonymous function omits is its expected signature's and on no syntax
    // (BoundInputType).
    private Loan InputLoan(TypeBindingContext context, Koto use, bool slot, BindingSymbol? borrowCondition)
    {
        var owner = context.Owner;
        if (HirTables.Symbol(owner) is { ReceiverIndex: >= 0 and var receiver } && this.BoundInputType(owner, receiver) is { Origin: { } lent } self && IsBorrow(self.Semantics))
        {
            return new(lent, true);
        }

        BoundOrigin? meet = null;
        var (every, several, waits, open, unsettled) = (false, false, false, false, false);
        for (var i = 0; i < InputCount(owner); i++)
        {
            var syntax = InputType(owner, i);
            if ((this.BoundInputType(owner, i) ?? (owner is FunctionKoto function ? this.ParameterSymbol(function, i).Type : context.Inputs?.Components[i])) is not { } type)
            {
                continue;
            }

            if (Withheld(syntax, type) && syntax is not SyntaxFormKoto { Akind: KotoKind.InferredType })
            {
                var awaited = this.AwaitsValue(type);
                open |= awaited;
                waits |= awaited && (type.Kind == BoundTypeKind.AssociatedProjection || IsBorrow(type.Semantics) || TryPairLayer(type, out _, out _));
            }
            else if (this.DirectBorrowSlot(type, use, out var cases) is { } input)
            {
                several |= meet is not null && !ReferenceEquals(meet, input);
                meet = meet is null ? input : this.Meet(meet, input);
                every |= cases == SlotPresence.Every || (borrowCondition is not null && ReferenceEquals(type.Symbol, borrowCondition));
            }
            else
            {
                unsettled |= cases == SlotPresence.Unsettled;
            }
        }

        return new(meet, every, several, waits || (open && slot && !every), unsettled);
    }

    // SPEC 15.4.3 rule 2, 8.1.2, 15.6.5: a direct borrowed input's outer Origin and the cases it is stored in, by
    // PairCases.PairSlotCases (a borrow's in every case; a pair layer's, the original's o included, in its binder's borrow cases, which
    // needs no number), or null for any other input, a layer stored in no case and one whose cases are Unsettled.
    private BoundOrigin? DirectBorrowSlot(BoundType type, Koto use, out SlotPresence cases)
    {
        var at = new UseScope(use);
        cases = IsBorrow(type.Semantics) || TryPairLayer(type, out _, out _) ? this.PairSlotCases(type, ref at, default) : SlotPresence.Never;
        return cases is SlotPresence.Every or SlotPresence.Some ? this.OuterOrigin(type) : null;
    }

    private BoundOrigin? OmittedOrigin(Koto use, BindingScope scope, TypeBindingContext context, bool exclusive, int aggregateSlot, BindingSymbol? borrowCondition = null)
    {
        if (context.Position == TypePosition.TestTarget)
        {
            return BoundOrigin.Static;
        }

        var loan = context.Position == TypePosition.Result ? this.InputLoan(context, use, aggregateSlot >= 0, borrowCondition) : default;
        if (loan.Waits)
        {
            this.withheldTypes++; // The node waits with the input (BindType).
            return null; // Before a pending slot is filed: the declaration may close while its result waits (BindFunctionHeader).
        }

        if (this.PendingOrigin(use, scope, context, exclusive, aggregateSlot, borrowCondition) is { } pending)
        {
            return pending;
        }

        if (context.Position == TypePosition.StaticStorage && !exclusive)
        {
            // SPEC 15.4.2: after explicit relations, shared layers and aggregate slots default to static.
            // Owned and the static-source rules remain separate obligations.
            return BoundOrigin.Static;
        }

        if (context.Position == TypePosition.Parameter && context.Direct)
        {
            var origin = this.OriginAtom(context.Owner, OriginKind.Input, context.Slot);
            origin.BorrowCondition = null;
            return origin;
        }

        if (context.Position == TypePosition.Parameter)
        {
            return this.InnerInput(context.Owner, context.Slot, use, aggregateSlot);
        }

        if (context.Position == TypePosition.Local && context.Owner is VariableKoto { InitializerKoto: { } initializer } local)
        {
            var origin = this.OriginAtom(use, OriginKind.Inference, aggregateSlot);
            this.AddObligation(new(BindingObligationKind.OriginInference, use, BindingDeadline.BodyOrigins, Longer: origin));

            // The declaration that resolves the Origin (DECISIONS R4-M112): the initializer's when the initializer is bound
            // (ResolveInitializerOrigins), the local's when its Type is fixed (InferLocalOrigins).
            _ = IsWithin(use, initializer) ? this.InitializerDeclaration(local) : this.OriginDeclarationFor(local);
            return origin;
        }

        if (context.Position == TypePosition.Result)
        {
            if (this.deferredDefaults[use] is not null)
            {
                this.deferredDefaults[use] = null; // This resolution is the slot's last so far (ProveDefaultOwned).
            }

            if (loan.Unsettled)
            {
                // DECISIONS R7-M372, R7-M640 (kept): an input whose cases clause binding has not settled (PairSlotCases) leaves
                // the default unknown: a located limit, as a specialization argument's below.
                this.Record(use, BindingRequirement.Unsupported, []);
                return null;
            }

            if (loan.Origin is { } meet)
            {
                if (!loan.Every && exclusive)
                {
                    this.Record(use, BindingRequirement.MissingOrigin, []);
                    return null;
                }

                if (!loan.Every && aggregateSlot >= 0 && OwnedWithoutConditionalBorrows() is not ConstraintProof.Proven and var unowned)
                {
                    return this.MissingOrigin(use, unowned);
                }

                // SPEC 15.4.3 rule 2: a signature that states its own contract writes which of several Origins its result has. A specialization and an override
                // take the original's result (8.13.2; IsTypeArguments for a Function Type of theirs); the target of a test or a cast writes no Origin (13.6.4).
                if (loan.Several && context.Owner is not FunctionKoto { InheritsContract: true } && !IsTestTarget(WrittenRoot(context.Owner)))
                {
                    this.DeferDefault(use, null).Signature = context.Owner;
                }

                return Provisional(meet);
            }

            if (SpecializedBy(context.Owner) is not null)
            {
                // SPEC 8.13.2, 15.4.2 (PLAN G863): a Function Type result in a specialization's Type argument that no input of its own
                // gives is the call's T-Origin, not a default (the key excludes Origins): a located limit until the Type argument has a
                // TypePosition of its own (PLAN G863's remainder), which TypeContext decides once instead of this syntax walk (SpecializedBy).
                this.Record(use, BindingRequirement.Unsupported, []);
                return null;
            }

            if (!exclusive)
            {
                return aggregateSlot >= 0 && OwnedWithoutConditionalBorrows() is not ConstraintProof.Proven and var proof
                    ? this.MissingOrigin(use, proof) : Provisional(BoundOrigin.Static);
            }
        }

        if (context.CallQualifier)
        {
            // SPEC 15.4.4: the call infers the slot; Member reports the qualifier when Binding cannot (RejectedOriginQualifier).
            return this.OriginAtom(use, OriginKind.Inference, aggregateSlot);
        }

        if (context.Position == TypePosition.Explicit && InConformanceClause(use) && this.Declares(use))
        {
            // SPEC 15.3.4: an Origin that a conformance clause declares and no relation fixes: the conformance is declared for every choice of it, and in its
            // Type or block it is one fixed Origin that no caller substitutes.
            this.hiddenOrigins ??= new(this);
            return this.OriginAtom(use, OriginKind.ConstraintSet, aggregateSlot, ((IdentifierNameKoto)use).IdentifierName);
        }

        if (context.Position == TypePosition.Given)
        {
            // SPEC 6.5.2, 13.5.1, 15.4.2, 15.3.6, 8.14: an open stand-in of the body for an Origin that the row's owner supplies: the matched
            // Type's, which ResolvePatternCase takes; a conversion's operation's, which BindCaseAdaptation selects with; or the operand's, which
            // NamesOperand's table takes (the typed borrow and the general path) or the pointer step does; that step leaves it inferred at
            // another pointee Type (SPEC 5.4). An object target's is not supported yet (PLAN G203 (1)).
            if (SuppliesOrigin(use, aggregateSlot, context.Owner))
            {
                return this.OpenOrigin(use, aggregateSlot);
            }

            _ = this.Record(use, BindingRequirement.Unsupported, []);
            return null;
        }

        // Explicit, and Expression until PLAN G2771 c2 gives a body expression's Type the Origins its expression infers. A slot beside written braces has
        // its rule in an expression, inferred (SPEC 15.4.4; temporary: PLAN G2771); so has one that a local without an initializer declares, whose
        // first assignments infer it (temporary: PLAN G2976).
        var unread = (context.InExpression && BracedName(use) is not null) || (AnnotatedLocal(use) is not null && this.Declares(use));
        this.Record(use, unread ? BindingRequirement.Unsupported : BindingRequirement.MissingOrigin, []);
        return unread ? null : this.OriginOverFailure(use, scope);

        // SPEC 15.4.4 (R7-O2 O2-F): the slot's provisional Origin over its default `basis` (static, or the borrowed inputs' meet): with a
        // deferred row, the meet with its pending atom, which Final reads as `static` once proven (CompletedOrigin).
        BoundOrigin Provisional(BoundOrigin basis) => this.deferredDefaults[use] is { Atom: { } atom } ? this.Meet(basis, atom) : basis;

        // SPEC 15.4.3 rule 4: every input Owned, rule 2's pair operands at their target (their borrow cases are rule 2's) and every other
        // input whole, whose pair cases SymbolicCapability judges one by one.
        ConstraintProof OwnedWithoutConditionalBorrows()
        {
            this.failedCause = null;
            var count = InputCount(context.Owner);
            for (var i = 0; i < count; i++)
            {
                var input = this.BoundInputType(context.Owner, i);
                if (input is not null && TryPairLayer(input, out _, out var target) && this.DirectBorrowSlot(input, use, out _) is not null)
                {
                    input = target;
                }

                if (input is not null && this.ProveDefaultOwned(input, use, aggregateSlot) is not ConstraintProof.Proven and var proof)
                {
                    return proof;
                }
            }

            return ConstraintProof.Proven;
        }
    }

    // SPEC 15.4.3 rule 4, 15.4.4, 8.3.3 (R7-O2 O2-F): an input's Owned for a result slot's default. An Unknown that rests on a capability
    // asked before any answers (unreadyReads; PLAN G1994) is no verdict: the row has no atom, and JudgeHeaderDefaults judges it. A Proven
    // or Unknown whose reading met ValueIn's deferral fact (a local region of a body being bound, or a deferred slot's atom not yet
    // completed) while a body is bound is no verdict: the slot's provisional Origin takes its own pending atom (Provisional), the input
    // joins the slot's row and the slot's obligation (one per slot and body, Discharge ResultDefault) has JudgeObligations judge
    // the row at Final, in a candidate trial as at a commitment. Each resolution of the slot clears the row where it starts, so the
    // row is the slot's last resolution's: a commitment after trials replaces theirs, and a literal a trial reads and nothing commits keeps
    // the trial's. This rests on one order, which call selection keeps: within a pass no resolution of a slot follows its literal's
    // commitment (a probe after it would make the probe's inputs, for a literal with inferred parameters, the judged row). An input two
    // parameters share may be appended twice; its one verdict is judged twice at most.
    private ConstraintProof ProveDefaultOwned(BoundType input, Koto use, int slot)
    {
        var (held, unready) = (this.readsUnboundedRegion, this.unreadyReads);
        this.readsUnboundedRegion = false;
        var proof = this.ProveOwned(input, use);
        var early = proof == ConstraintProof.Unknown && !this.ProofsAnswer && this.unreadyReads != unready;
        var deferred = early || (proof is ConstraintProof.Unknown or ConstraintProof.Proven && this.readsUnboundedRegion && this.formingBody.IsBody);
        this.readsUnboundedRegion = held;
        if (!deferred)
        {
            return proof;
        }

        this.DeferDefault(use, early ? null : this.OriginAtom(use, OriginKind.Unbound, slot)).Inputs.Add(input);
        return ConstraintProof.Proven;
    }

    // The row of a result slot's default, with the atom that its first question gives it, and the obligation that has it judged. A selection query forms none: it
    // leaves the row, and the commitment resolves the slot again.
    private DeferredDefault DeferDefault(Koto use, BoundOrigin? atom)
    {
        if (!this.querying)
        {
            this.AddObligation(new(BindingObligationKind.Owned, use, BindingDeadline.BodyOrigins, Discharge: OriginDischarge.ResultDefault));
        }

        return this.deferredDefaults[use] ??= new(atom);
    }

    // SPEC 15.4.3 rules 2 and 4, 8.3.3 (PLAN G1994): the headers' deferred defaults, judged as soon as the capabilities answer, a later rank's behind its headers:
    // the headers alone are bound, and no check has compared one. A refuted one records its missing Origin at the slot, as the header does, so no verdict rests on
    // the default that it had. A closure's, which a header's length may have bound (HeaderRank), waits for Final as every other of a body.
    private void JudgeHeaderDefaults()
    {
        for (var i = 0; i < this.obligations.Count; i++)
        {
            if (this.obligations[i] is { Kind: BindingObligationKind.Owned, Discharge: OriginDischarge.ResultDefault, Body.IsBody: false } obligation)
            {
                this.JudgeDeferredDefault(obligation);
            }
        }
    }

    // SPEC 15.4.4, 8.3.3, 23.1.2 (R7-O2 O2-F): at Final, a slot whose last default resolution deferred (its row) completes as a
    // pending Origin does: proven Owned over complete candidates, its atom reads as `static` (CompletedOrigin), so the slot as its
    // default; not, it records its missing Origin as at the header and its atom stays Unbound, resting on the failed slot (UnboundCause,
    // path b), so a relation or Type that names it rests by what it names, the other operands of its meet judged (Rests, rule W; A5's
    // Dependent end and MeetNode). A slot that its signature must write (SPEC 15.4.3 rule 2) fails so too, and one written outside every body has no Type then and
    // the Types around it rest on it, as where a header fails while it binds, so a function's callers rest (IncompleteSignature). A literal of a call that selects
    // nothing, which is never published, has no verdict there: the Origins of its inputs rest on the call.
    private void JudgeDeferredDefault(in BindingObligation obligation)
    {
        var slot = obligation.Use;
        if (this.RecordedFailure(slot) != BindingRequirement.None || this.deferredDefaults[slot] is not { Proven: false } row ||
            (row.Signature is FunctionKoto { IsAnonymous: true } literal && ClosureDef.Of(literal) is null))
        {
            return;
        }

        if (row.Signature is { } signature && !this.IsTypeArguments(slot) && !this.LendsOneOrigin(signature, slot, obligation.Body))
        {
            if (!obligation.Body.IsBody)
            {
                WriteCompletion(slot, null);
                for (var (at, root) = (slot, WrittenRoot(slot)); !ReferenceEquals(at, root); at = at.Parent!)
                {
                    this.CompleteDependent(at.Parent!, at);
                }
            }

            return;
        }

        foreach (var input in row.Inputs)
        {
            this.failedCause = null;
            if (this.ProveOwned(input, slot) is not ConstraintProof.Proven and var proof)
            {
                _ = this.MissingOrigin(slot, proof);
                return;
            }
        }

        row.Proven = true;
        this.completedDefaults += row.Atom is null ? 0 : 1; // the region table's key moves: its rows store completed Origins (TableHolds)
    }

    // SPEC 8.13.2: whether the Origin that a Function Type omits at its result's `slot` is a Type argument's and no default: in a Type argument of a specialization's
    // header, and where the original of a specialization or an override has a Type parameter. A header that has not inherited its contract yet has its slots bound and
    // judged again once it has; where it never does they rest on it.
    private bool IsTypeArguments(Koto slot)
    {
        if (FunctionSignatureOwner(slot) is not { InheritsContract: true } header)
        {
            return SpecializedBy(slot) is not null;
        }

        var original = this.AwaitsNames(this.scopes[header]) ? null : header.IsOverride ? this.virtualOverrides[header].Slot.Original : (FunctionKoto)SpecializationStorageRows.Slot(header)!.Original.Declaration;
        return original is null || Stands(new FnSig(original).Result, new FnSig(header).Result) ||
            Enumerable.Range(0, header.Parameters.Count).Any(i => Stands(new FnSig(original).Input(i), new FnSig(header).Input(i)));

        bool Stands(BoundType? inherited, BoundType? written) => inherited is not null && written is not null &&
            (inherited.IsAbstract ? Holds(written) : inherited.Components.Zip(written.Components, Stands).Contains(true));

        bool Holds(BoundType type) => ReferenceEquals(type, HirTables.TypeOf(slot)) || type.Components.Any(Holds);
    }

    // SPEC 15.4.3 rule 2, 15.2.2: whether the direct borrowed inputs of `signature` lend its result's omitted `slot` one Origin: each two are proven to outlive
    // each other, where both are stored (a pair's in its borrow cases, 8.1.2), by the declaration's premises but for its result's well-formedness, which
    // completes no slot (15.4.1) and here holds the default's own meet. Those stored in every case come first, since one stands for each that is one with it.
    // Where they lend several, the slot misses its Origin: the record has the signature, then for each input that lends another one its number, with bit 1 where
    // every other one outlives it, so that it is their meet, bit 2 where it is a pair layer that has no name (LayerOf; 15.3.4),
    // and bit 0 where that can write one (no object form, 8.1.1).
    private bool LendsOneOrigin(Koto signature, Koto slot, ExecutableBody body)
    {
        var (lent, at) = (new List<(int Input, BoundType Type, BoundOrigin Origin, BorrowPattern Cases)>(), new UseScope(slot));
        var session = this.OpenPremiseSession();
        try
        {
            foreach (var presence in (ReadOnlySpan<SlotPresence>)[SlotPresence.Every, SlotPresence.Some])
            {
                for (var i = 0; i < InputCount(signature) && lent.Count < DiagnosticLimits.Related; i++)
                {
                    if (this.BoundInputType(signature, i) is { } type && this.DirectBorrowSlot(type, slot, out var stored) is { } origin && stored == presence)
                    {
                        var cases = RequiredCondition(this.PairSlotCondition(type, ref at, default));
                        if (!lent.Exists(other => Outlives(other.Origin, origin, other.Cases | cases) && Outlives(origin, other.Origin, other.Cases | cases)))
                        {
                            lent.Add((i, type, origin, cases));
                        }
                    }
                }
            }

            if (lent.Count < 2)
            {
                return true;
            }

            lent.Sort(static (a, b) => a.Input - b.Input);
            var facts = new ProblemFact[lent.Count + 1];
            facts[0] = new(ProblemFactKind.Related, this.FactSite(signature), 3);
            for (var i = 0; i < lent.Count; i++)
            {
                var (input, type, origin, _) = lent[i];
                var least = lent.TrueForAll(other => Outlives(other.Origin, origin, BorrowPattern.None));
                var unnamed = TryPairLayer(this.LayerOf(type, this.ConstraintScope(slot)), out var whole, out _); // SPEC 15.3.4: an `s/U` of one Semantics has its name.
                var nameable = unnamed && this.HasSemanticsRole(whole, ~(SemanticsMask.Object | SemanticsMask.ObjectBorrow), this.ConstraintScope(slot));
                facts[i + 1] = new(ProblemFactKind.Reason, SourceRef.Of(slot), ((long)input << 3) | (unnamed ? 4L : 0) | (least ? 2L : 0) | (nameable ? 1L : 0));
            }

            this.Record(slot, BindingRequirement.MissingOrigin, facts);
            return false;
        }
        finally
        {
            session?.Close();
        }

        bool Outlives(BoundOrigin longer, BoundOrigin shorter, BorrowPattern cases)
            => ReferenceEquals(longer, shorter) || this.ProvesOriginOutlives(longer, shorter, slot, body, default(CallableInstance), new(cases), OriginPremiseRules.Of(OriginPremiseRule.Result));
    }

    // The first deferred slot's atom that Final has not completed in `type`'s Origins (the result's, its arguments', its components'), or
    // null: before Final every deferred atom, at Final a refuted one.
    private BoundOrigin? DeferredAtomIn(BoundType type)
    {
        if (!type.CarriesOrigin)
        {
            return null;
        }

        if (type.Origin is { } origin && this.DeferredIn(origin) is { } atom)
        {
            return atom;
        }

        var parts = this.PartsOf(type);
        for (var i = 0; i < parts.Origins.Count; i++)
        {
            if (this.DeferredIn(parts.Origins[i]) is { } argument)
            {
                return argument;
            }
        }

        for (var i = 0; i < parts.Types.Count; i++)
        {
            if (this.DeferredAtomIn(parts.Types[i]) is { } component)
            {
                return component;
            }
        }

        return null;
    }

    // The first deferred atom Final has not completed in an Origin, itself or a meet's operand, or null.
    private BoundOrigin? DeferredIn(BoundOrigin origin)
    {
        if (origin.Kind == OriginKind.Unbound)
        {
            return this.DeferredAtom(origin) is { Proven: false } ? origin : null;
        }

        for (var i = 0; i < origin.Operands.Count; i++)
        {
            if (this.DeferredIn(origin.Operands[i]) is { } operand)
            {
                return operand;
            }
        }

        return null;
    }

    // The row whose pending atom `atom` is (a deferred slot's own, an operand of its provisional Origin), or null.
    private DeferredDefault? DeferredAtom(BoundOrigin atom)
        => atom is { Kind: OriginKind.Unbound, Binder: { } slot } && this.deferredDefaults[slot] is { } row && ReferenceEquals(row.Atom, atom) ? row : null;

    // SPEC 15.4.2, 23.1.2: a result Origin needs its inputs Owned; one that is not is a missing Origin, unless its Error rests on a cause.
    private BoundOrigin? MissingOrigin(Koto use, ConstraintProof unowned)
    {
        if (unowned == ConstraintProof.Error && this.TakeFailedCause().Use is { } cause)
        {
            this.CompleteDependent(use, cause);
        }
        else
        {
            this.Record(use, BindingRequirement.MissingOrigin, []);
        }

        return null;
    }

    // A lookup's answer (OriginTargetOf): its kind, the scope it ends in and what it names there, or in the Function Type `Signature`. A barred candidate has the declaration its
    // record relates (HiddenBy's form, with the role that ReportBarredOrigin reads).
    private readonly record struct OriginTarget(OriginTargetKind Kind, BindingScope? Scope = null, IdentifierNameKoto? Declared = null, BindingSymbol? Symbol = null, BoundOrigin? Scalar = null, int Input = 0, Koto? Signature = null, (Koto At, SourceSpan? Part, int Role)? Barred = null);

    /// <summary>The `deferredDefaults` family's one accessor (DECISIONS BU-220): a pass family, a result slot's deferred default
    /// (ProveDefaultOwned), kept in its node's module's NodeColumns at its SyntaxId; absent after a pass until the column's first write.</summary>
    private readonly struct DeferredDefaultRows(Binding binding)
    {
        internal DeferredDefault? this[Koto slot]
        {
            get => slot.SyntaxOwner is { } table ? HirTables.In(table).Families.DeferredDefaults.Get(slot.SyntaxId, binding) : null;
            set => HirTables.Of(slot).Families.DeferredDefaults.Ref(slot.SyntaxId, binding) = value;
        }
    }

    /// <summary>A result slot's last default resolution when it deferred (R7-O2 O2-F): the slot's own pending atom, which its provisional
    /// Origin (the default's meet with it) names until Final, none for a header's (JudgeHeaderDefaults); the inputs whose Owned it deferred; the signature that must write
    /// the slot unless its inputs lend one Origin, or null; and whether Final proved them (then CompletedOrigin reads the atom as `static`, so the provisional Origin as the default).</summary>
    internal sealed class DeferredDefault(BoundOrigin? atom)
    {
        internal BoundOrigin? Atom => atom;

        internal List<BoundType> Inputs { get; } = new(1);

        internal Koto? Signature { get; set; }

        internal bool Proven { get; set; }
    }
}
