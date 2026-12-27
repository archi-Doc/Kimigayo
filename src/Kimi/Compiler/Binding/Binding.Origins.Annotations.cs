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
// operands are judged (rule W). Before Final, DeferredIn and DeferredAtomIn are the one reading of "names an uncompleted deferred atom"
// (a comparison's row, LeavesBodyRows; an erasure's deferral).
// Must not: publish an Origin without the pending atom for a deferred slot before Final, or complete a refuted atom.
public sealed partial class Binding
{
    private readonly DeferredDefaultRows deferredDefaults;

    // The deferred defaults Final proved this pass (CompletedOrigin's gate: no reading changes while it is 0).
    private int completedDefaults;

    // What a name's lookup finds (OriginTargetOf), one kind per arm of FindOriginCandidate.
    private enum OriginTargetKind : byte
    {
        None,
        Environment,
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

    private readonly struct CompletedImage(Binding binding) : IOriginImage
    {
        public BoundOrigin Of(BoundOrigin atom) => binding.CompletedOrigin(atom);
    }

    private static int InputCount(Koto owner) => owner is FunctionKoto f ? f.Parameters.Count : owner is PropertyAccessorKoto ? 2 : owner is FunctionTypeKoto t ? t.Parameters is TupleTypeKoto tuple ? tuple.ElementNodes.Count : 1 : 0;

    private static int InputOriginCount(Koto owner) => InputCount(owner) + (HirTables.Symbol(owner)?.AggregateInputOrigins?.Count ?? 0);

    private static Koto? InputType(Koto owner, int index) => owner is FunctionKoto f ? f.Parameters[index].Type : owner is PropertyAccessorKoto a ? index == 0 ? a.ReceiverType : a.ValueType : owner is FunctionTypeKoto t ? t.Parameters is TupleTypeKoto tuple ? tuple.ElementNodes[index] : t.Parameters : null;

    private static string InputName(Koto owner, int index) => owner is FunctionKoto f ? f.Parameters[index].InternalName : index == 0 ? "self" : "value";

    // SPEC 15.3.4: the slot a projection's name selects in the Type of its value past that Type's borrow layers (`type` becomes that
    // Type); -1 when the Type declares none.
    private static int ProjectedSlot(ref BoundType? type, string name)
    {
        while (type is { Kind: BoundTypeKind.Semantics } && IsBorrow(type.Semantics))
        {
            type = type.Components[0];
        }

        for (var i = 0; type?.Symbol?.Schema is { } schema && i < schema.Origins.Count; i++)
        {
            if (schema.Origins[i].Name == name)
            {
                return i;
            }
        }

        return -1;
    }

    // SPEC 15.3.1: the Origin a written name selects in its candidate's Type: a projection's (`use` a member access) declared slot past
    // the Type's borrow layers (`type` becomes that Type; `slot` -1 when it declares none), a name's borrow layer's own Origin.
    private static BoundOrigin? SelectedOrigin(Koto use, ref BoundType? type, out int slot)
    {
        if (use is not MemberAccessKoto { Right: IdentifierNameKoto target })
        {
            slot = -1;
            return type is { Origin: { } origin } && IsBorrow(type.Semantics) ? origin : null;
        }

        slot = ProjectedSlot(ref type, target.IdentifierName);
        return slot < 0 ? null : QualifierSlot(type!, slot);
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

    // Whether a node lies in a `specialize func` header's Type argument (the nearest enclosing function's).
    private static bool InSpecializationArgument(Koto node)
    {
        for (var current = node; current.Parent is { } parent; current = parent)
        {
            if (parent is FunctionKoto function)
            {
                return IsSpecializationArgument(function, current);
            }
        }

        return false;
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
    // the parts of a written Origin node, the one decomposition its binder (BindOrigin), OriginDeclarations' discovery and EntersBody's walk
    // (PLAN G2497) read. A name reads itself; a projection `input.slot` reads its input's name (`first`: the input, `target`: the slot); a
    // parenthesis has one operand (`first`) and a meet two (`first`, `second`); any other node has none of them.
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

    // Whether a literal's scope holds the written entry `name` as a declared binding (an entry the closure header or a formation declared).
    private static bool DeclaredEntry(BindingScope scope, string name)
        => scope.Owner is FunctionKoto { IsAnonymous: true } literal && CaptureEntryOf(literal, name) is not null &&
            scope.Values.GetValueOrDefault(name) is { Kind: BindingSymbolKind.Capture };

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

    private BoundType? BoundInputType(Koto owner, int index)
        => ReferenceEquals(owner, this.closureHeader) && InputType(owner, index) is SyntaxFormKoto { Akind: KotoKind.InferredType }
            ? this.closureHeaderInputs!.Components[index]
            : owner is PropertyAccessorKoto accessor ? index == 0 ? Accessor(accessor).Receiver : Accessor(accessor).Input : InputType(owner, index) is { } inputType ? HirTables.TypeOf(inputType) : null;

    private TypeBindingContext TypeContext(Koto syntax, BindingScope scope)
    {
        // SPEC 15.4.2, 13.5.1: a conversion target in an Explicit, Expression, InstanceStorage or StaticStorage declaration row (a static
        // initializer's target takes the operand's Origins, but an object target's omission, which is the row's located limit (PLAN G203))
        // reads AdaptationTarget; Local (R4-M112, SPEC 15.4.4), Result and Parameter keep their rows.
        var row = this.DeclarationContext(syntax, scope);
        return row.Position is TypePosition.Explicit or TypePosition.Expression or TypePosition.InstanceStorage or TypePosition.StaticStorage && AdaptationTargetOf(syntax) is { } conversion
            ? new(TypePosition.AdaptationTarget, conversion) : row;
    }

    // The one decision of a Type's declaration row (SPEC 15.4.2). A Type reached from a function's or an accessor's body, outside a local
    // and a Pattern (SPEC 14.8.1; PLAN G2783), is in an expression of the body: Expression, owned by the expression that introduces it
    // (PLAN G2771); every other child of a function, its clauses included (DECISIONS BU-100), is Explicit.
    private TypeBindingContext DeclarationContext(Koto syntax, BindingScope scope)
    {
        var pattern = false;
        for (var current = syntax; current.Parent is { } parent; current = parent)
        {
            if (parent is PropertyAccessorKoto accessor)
            {
                if (ReferenceEquals(accessor.ReturnType, current))
                {
                    return new(TypePosition.Result, accessor);
                }

                if (ReferenceEquals(accessor.Body, current) && !pattern)
                {
                    return new(TypePosition.Expression, IntroducingExpression(syntax));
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

                for (var i = 0; i < function.Parameters.Count; i++)
                {
                    if (ReferenceEquals(function.Parameters[i].Type, current))
                    {
                        return new(TypePosition.Parameter, function, i, true);
                    }
                }

                if ((ReferenceEquals(function.Body, current) || ReferenceEquals(function.ExpressionBody, current)) && !pattern)
                {
                    return new(TypePosition.Expression, IntroducingExpression(syntax));
                }

                // SPEC 8.13.2, 15.4.2 ("Accessor or specialization: the inherited contract first"): a specialization's Type argument
                // is the original's T, whose Origins each call supplies: an omitted aggregate slot is the header's universal input
                // Origin, which the restated contract then inherits (CompleteImplementationOrigins); none is written
                // (PrepareSpecializations' Unwritten). It is no parameter: InputIndex stays -1.
                return IsSpecializationArgument(function, current) ? new(TypePosition.Parameter, function, -1) : new(TypePosition.Explicit, function);
            }

            if (parent is VariableKoto variable)
            {
                if (variable is PropertyKoto { DeclarationKind: PropertyDeclarationKind.Computed or PropertyDeclarationKind.Requirement } property && property.GetAccessor(PropertyAccessorKind.Get) is { } getter)
                {
                    return new(TypePosition.Result, getter);
                }

                return new(variable is PropertyKoto ? scope.Owner is GroupKoto ? TypePosition.StaticStorage : TypePosition.InstanceStorage : TypePosition.Local, variable);
            }

            pattern |= parent is MatchKoto && current.SelectionRole == SelectionRole.Pattern;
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
        var (scope, end) = (this.ConstraintScope(syntax), FormationEnd(syntax));
        while (end.Parent is FunctionTypeKoto signature && scope.Owner is ContractKoto)
        {
            end = FormationEnd(signature);
        }

        return end.Parent is not FunctionTypeKoto && FormationRoot(end) is null &&
            this.TypeContext(end, scope) is { Position: TypePosition.InstanceStorage } or { Position: TypePosition.Explicit, Owner: not (FunctionKoto or PropertyAccessorKoto) };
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

            if (SelectedOrigin(use, ref carrier, out _) is { } origin)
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
    // A node bound again is decided again, as a header bound ahead of its locals is at its function's statement (BindFunction's Q-B row):
    // the earlier attempt's failure leaves first, so the node keeps this attempt's outcome alone and a Resolved node no failure
    // (Binding.Problems' invariant). Only this binder's own checks record at a written Origin node while it can be bound again.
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
                result = SelectedOrigin(syntax, ref type, out var slot);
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
    // local: in the header of a nested function, or in another local, that the local's own clause or initializer demanded. Only the local's Type gets its
    // solution (InferLocalOrigins), so the name has no Origin yet: a located limit. A slot that rests on a failed part names no Origin at all.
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
    // the one it rests on (ReportedRecord, the test of dependence on an input), which stays failed when a header binds the part again
    // (a located limit leaves its Type Resolved, DIAGNOSTICS 4.3). Otherwise it keeps its own record, as a value whose Type has no borrow
    // Origin does (SPEC 15.2.1). Its two callers name it, so the record rests on the part
    // whatever the name's lookup read (PLAN G2190: a capture's reads nothing).
    // Temporary (PLAN G2183): an Origin whose nearest Origin owner is a named function (the owner test BindType's Signature demand
    // makes) keeps its own record: in its header, which is bound again at its function's statement (BindFunction), where an input its
    // first binding's demand began, a cycle through the header included, reads as final; and in its body's positions outside any local,
    // accessor or literal (a Type argument in a `return`), which that second binding never reaches. A Constraint binds once, so its Origins
    // rest. It goes when a named header binds once (G230-H (rest)); the input's state at the demand then decides those Origins too.
    private Koto? FailedTypeSource(Koto name, BoundType? carrier)
        => carrier is null && (this.bindingConstraintTypes || OriginOwner(name) is not FunctionKoto { IsAnonymous: false }) && HirTables.Symbol(name) is { } value &&
            TypeSource(value) is { } source ? this.ReportedRecord(source) : null;

    // True when the name has an Origin-context candidate (its Origin, carrier or set in the outputs), false when it has none, and null when
    // the lookup itself failed the use: a same-scope conflict between value and Origin roles, its DuplicateBinding_Kd, or a name that a named
    // nested function may not use (Barred), its InvalidOriginBinding_Kd (SPEC 15.3.4).
    // A declared Name without an Origin yields one that is not known (UnknownOrigin), or the node that failed as `refused` (RestOnRefusedOrigins), which binds nothing.
    // SPEC 15.3.4, 15.4.4 (PLAN G230-H, rule D): a name of a local, its value or its set, outside that local's own declaration reads the
    // local's declared Type, so it demands the declaration as a value use does (QueryValueType); the local forms in its declaring body
    // (FormingBodyOf), so a header bound before that body (R4-M101 E3) selects the Type and the regions the body forms. A local's own
    // declaration (its Type and clauses) reads its declared Type as it forms and is never demanded from inside it (SPEC 9.3). Asked once,
    // where the name's candidate is found (G230H-6, G230H-8, G230H-11 C-2): a name that a not-ready literal itself declares (its
    // parameter, a body local, set or Origin, a written entry not yet formed), for a header bound ahead of that literal's environment
    // (EnvironmentPending, which it demands), rests. The name selects nothing, so the header fails there and is bound again at the function's statement
    // (BindFunction); a clause keeps that failure (Q-B's class). A formed written entry selects its environment binding, whose Type its
    // entry fixes (SPEC 7.7.2, C-1), and a name of a named function's scope is selected normally (SPEC 9.3, 15.3.4).
    private bool? OriginCandidate(string name, Koto use, BindingScope scope, out BoundOrigin? scalar, out BoundType? carrier, out Koto? refused)
    {
        // What a name in a body's function's clause demands (a local, a set, a parameter, a literal's environment) is its own declaration's,
        // no clause's Type, so it binds outside the clause's state (PLAN G2437).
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
        FunctionKoto? formed = null;
        while (target.Kind == OriginTargetKind.Environment)
        {
            formed = target.Scope!.Function!;
            if (this.FormEnvironment(formed) == DeclState.NotStarted && !DeclaredEntry(target.Scope, name))
            {
                return true; // G230H-6: the demand rests; nothing the environment forms is read before it is ready (a formed entry is, C-1).
            }

            target = this.OriginTargetOf(name, use, scope); // Formed, forming or its entry declared: the lookup reads on.
        }

        if (target.Forms is { } literal && !ReferenceEquals(literal, formed))
        {
            _ = this.FormEnvironment(literal); // AheadOfEnvironment's demand where the entry is already declared: the lookup reads on.
        }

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
            scalar = target.Scalar;
            return true;
        }

        if (target.Kind == OriginTargetKind.Input)
        {
            if (target.Symbol is { } parameter)
            {
                HirTables.WriteSymbol(nameNode, parameter);
            }

            carrier = this.BoundInputType(current.Owner, target.Input) ?? (InputType(current.Owner, target.Input) is { } syntax ? this.BindType(syntax, current) : null);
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

    // SPEC 15.3.4, 15.4.4 (PLAN G2869): whether a local's written Type states each of its Origins: it has no clause, it is no array
    // annotation (InferArrayAnnotation) and it omits and declares none, so the initializer gives it nothing and a name of the local reads the Type alone. This
    // binds that Type, since only its binding tells an omitted Origin (OmittedOrigin's atom at a part of the annotation: the local's row in
    // originDeclarations is kept across passes, so it tells none); EntersBody, which binds nothing, takes every local as one whose declaration is
    // demanded.
    private bool WrittenLocal(BindingSymbol local)
    {
        if (local is not { Kind: BindingSymbolKind.Local, Type: null, Declaration: FieldKoto { TypeKoto: { } annotation } variable } ||
            OriginClauses.Get(variable).Count != 0 || ArrayShapeSyntax(annotation) is FixedArrayTypeKoto)
        {
            return false;
        }

        this.StateAround(variable); // As BindVariable's demand.
        return this.WrittenLocalType(annotation, local.Scope) is { } written && this.SummaryOf(written) is var origins &&
            !Omits(origins.Nodes, annotation) && !Omits(origins.RawNodes, annotation);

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

    // FindOriginCandidate's lookup, which demands and writes nothing (one lookup, so a reader that asks only where a name leads reads the
    // same answer: EntersBody, PLAN G2497): the candidate a name finds and the scope it finds it in, by OriginCandidate's rule. A name that the
    // use's own Origin owner declares; else, from the innermost scope out: Environment where that scope holds a candidate and is a literal's whose
    // environment the owner's header would be bound ahead of (EnvironmentPending; FindOriginCandidate demands it and reads again), a
    // same-scope conflict (Duplicate), a candidate that a named function between it and the use may not name (Barred), a scalar Origin, a declared
    // name (Symbol: the local that a local's one demands), an input of the scope's owner (Symbol: the scope's binding of the name), or a visible
    // local, parameter or capture; else none. While a root specialization awaits its inherited
    // names, the lookup ends at its scope: they are nearer than a local around it (SPEC 8.13.2). Around a member's header stand no locals, and a slot of
    // the Type around, which an inherited name may hide in the second binding, is read in the first one as well.
    private OriginTarget OriginTargetOf(string name, Koto use, BindingScope scope)
    {
        var owner = OriginOwner(use);
        if (owner is not null && !ReferenceEquals(owner, scope.Owner) &&
            this.originDeclarations.GetValueOrDefault(owner)?.DeclaredAt(name) is { } own && Sees(owner))
        {
            return new(OriginTargetKind.Declared, scope, own);
        }

        FunctionKoto? forms = null;
        var outside = false; // Whether a named function lies between the use and the scope (SPEC 15.3.4).
        for (var current = scope; current is not null; outside |= current.Owner is FunctionKoto { IsAnonymous: false }, current = this.AwaitsNames(current) && HeaderRank(HirTables.Symbol(current.Owner)!) == RootRank ? null : current.Parent)
        {
            var visibleValue = current.Values.TryGetValue(name, out var competing) &&
                competing.Kind is BindingSymbolKind.Local or BindingSymbolKind.Parameter or BindingSymbolKind.Capture && Visible(competing);
            var origin = current.Origins?.GetValueOrDefault(name);
            var declared = this.originDeclarations.GetValueOrDefault(current.Owner)?.DeclaredAt(name);
            if ((origin is not null || declared is not null) && !IsWithin(use, current.Owner))
            {
                // SPEC 15.3.4: what a declaration declares is visible inside it alone. An accessor's scope also binds its Property's Type, which
                // sees the receiver there (SPEC 11.4) and no Origin of the accessor.
                (origin, declared) = (null, null);
            }

            // SPEC 15.3.4, 8.13.2: a name that a header inherits from a Constraint alone is visible in its clauses and its body, not in its Types.
            if (current.ConstraintNames?.Contains(name) == true && current.Owner is FunctionKoto heir && InHeaderType(HeaderPart(use, heir), heir))
            {
                origin = null;
            }

            // SPEC 15.3.4: a signature's names come before what the same declaration declares elsewhere, and that before what a local's annotation declares
            // in its block, a name less near than the local that the use's own clauses name (15.4.4).
            Koto? demanded = null;
            if (declared is null && current.DeclaredOrigins?.TryGetValue(name, out var local) == true && OriginOwner(local) is { } declarer && Sees(declarer) &&
                !(visibleValue && ReferenceEquals(competing!.Declaration, owner)))
            {
                (declared, demanded) = (local, ReferenceEquals(declarer, owner) ? null : declarer);
            }

            var literal = current.Owner is FunctionKoto { IsAnonymous: true } closure ? closure : null;
            var entry = literal is null ? null : CaptureEntryOf(literal, name);
            if (outside)
            {
                // SPEC 15.3.4: a named nested function names no Origin of a local around it (role 2: the local, or a name that its annotation
                // declares) and none of a Closure around it (role 3: a written entry, a parameter, a name of the header). The candidate ends the
                // lookup and demands nothing, so an entry is read from the list, formed or not; what an omitted list captures is none (Visible).
                (Koto At, SourceSpan? Part, int Role)? barred = entry is not null ? (entry, null, 3)
                    : demanded is not null ? (declared!, null, 2)
                    : visibleValue && competing!.Kind == BindingSymbolKind.Local ? (competing.Declaration, null, 2)
                    : literal is null ? null
                    : declared is not null ? (declared, null, 3)
                    : visibleValue ? (literal, literal.Parameters[competing!.Slot].InternalNameSpan, 3) : null;
                if (barred is not null)
                {
                    return visibleValue && (origin is not null || declared is not null) ? new(OriginTargetKind.Duplicate, current) : new(OriginTargetKind.Barred, current, Barred: barred);
                }
            }

            var pending = (entry is not null || visibleValue || declared is not null || origin is not null) && this.EnvironmentPending(owner, current);
            if (pending && !DeclaredEntry(current, name))
            {
                return new(OriginTargetKind.Environment, current);
            }

            // A written entry the closure header already declared (BindClosureArgument) is read on, after the environment is demanded.
            forms ??= pending ? current.Function : null;

            // A refused name rests on its record alone, whatever value of the scope it would clash with.
            var declaring = demanded is null ? null : HirTables.Symbol(demanded);
            if (visibleValue && (origin is not null || (declared is not null && this.RefusalOf(declared) is null)))
            {
                return new(OriginTargetKind.Duplicate, current, declared, declaring) { Forms = forms };
            }

            if (origin is not null)
            {
                return new(OriginTargetKind.Scalar, current, Scalar: origin) { Forms = forms };
            }

            if (declared is not null)
            {
                return new(OriginTargetKind.Declared, current, declared, declaring) { Forms = forms };
            }

            // SPEC 7.2.3 with 15.3.4 (the owner's D-1236 (A)): a parameter the position may not name, a later one in its function's
            // default, is no candidate, as for a value (ParameterVisible).
            if (competing is not null && !ParameterVisible(competing, use))
            {
                continue;
            }

            var count = InputCount(current.Owner);
            for (var i = 0; i < count; i++)
            {
                if (InputName(current.Owner, i) == name)
                {
                    return new(OriginTargetKind.Input, current, Symbol: current.Values.GetValueOrDefault(name), Input: i) { Forms = forms };
                }
            }

            if (competing is { Kind: BindingSymbolKind.Local or BindingSymbolKind.Parameter or BindingSymbolKind.Capture })
            {
                if (!Visible(competing))
                {
                    continue;
                }

                return new(OriginTargetKind.Value, current, Symbol: competing) { Forms = forms };
            }
        }

        return new(OriginTargetKind.None) { Forms = forms };

        // SPEC 15.3.4, 9.3: whether the use sees what the annotation of `local` declares: in its Type, its clauses and the following scope, not in its
        // initializer. Every other owner's names are visible throughout it.
        bool Sees(Koto local) => !ReferenceEquals(local, owner) ? local.Span.End <= use.Span.Start : local is not VariableKoto { InitializerKoto: { } initializer } || !IsWithin(use, initializer);

        // The lookup's visibility (VisibleAt; SPEC 15.8.2: the literal's own header never sees its environment bindings, and a named function in
        // its body none at all: whether they are formed yet decides no name, 15.3.4), and SPEC 15.4.4's
        // Origin-name rule: a local's own attached clauses name its declared Type's slots ("in them, `view.source` names the declared Type's
        // slot"). In its annotation the local's Name only bars a declared Origin (SPEC 15.3.4, HiddenBy).
        bool Visible(BindingSymbol candidate)
            => candidate is { Kind: BindingSymbolKind.Local, Declaration: VariableKoto variable } && ReferenceEquals(variable, owner)
                ? Sees(variable) && (variable.TypeKoto is not { } annotation || !IsWithin(use, annotation))
                : !(outside && candidate.Kind == BindingSymbolKind.Capture) && this.VisibleAt(candidate, use);
    }

    private BoundOrigin? OmittedOrigin(Koto use, BindingScope scope, TypeBindingContext context, bool exclusive, int aggregateSlot, BindingSymbol? borrowCondition = null)
    {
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

        if (aggregateSlot >= 0 && context.Position == TypePosition.Parameter &&
            context.Owner is FunctionKoto { IsAnonymous: false } or PropertyAccessorKoto)
        {
            var slots = HirTables.Symbol(context.Owner)!.AggregateInputOrigins ??= new();
            foreach (var slot in slots)
            {
                if (ReferenceEquals(slot.Occurrence, use) && slot.TargetSlot == aggregateSlot)
                {
                    return slot;
                }
            }

            var origin = new BoundOrigin(OriginKind.Input, context.Owner, InputCount(context.Owner) + slots.Count)
            {
                InputIndex = context.Slot,
                Occurrence = use,
                TargetSlot = aggregateSlot,
            };
            slots.Add(origin);
            return origin;
        }

        if (context is { Position: TypePosition.Parameter, Direct: false, Owner: FunctionKoto { IsSpecialization: true } })
        {
            // SPEC 8.13.2, 15.4.2 (PLAN G863): an omitted borrow layer in a specialization's Type argument, or nested in a restated
            // input (where T's binding or the original's written layer puts one, which this probe cannot read before the target), is
            // the inherited contract's, which the input row above cannot give (an input's nested layer is an error): a located limit
            // until a Type argument position of its own completes it. A restated input whose target is found inherits the layer
            // instead (CompleteImplementationOrigins rebinds it).
            this.Record(use, BindingRequirement.Unsupported, []);
            return null;
        }

        if (context.Position == TypePosition.Parameter && context.Direct)
        {
            var origin = this.OriginAtom(context.Owner, OriginKind.Input, context.Slot);
            origin.BorrowCondition = null;
            return origin;
        }

        if (context.Position == TypePosition.Parameter && (context.Owner is FunctionKoto { IsAnonymous: true } ||
            (context.Owner is FunctionTypeKoto && OriginOwner(context.Owner) is VariableKoto { InitializerKoto: not null, TypeKoto: { } annotation } && IsWithin(context.Owner, annotation))))
        {
            // SPEC 15.3.4: nested anonymous/local Function input slots are body regions fixed once, never per-call inputs.
            return this.OpenOrigin(use, aggregateSlot, localInput: true);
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

            // SPEC 15.4.3 rule 1: a borrowed receiver's outer Origin alone, for every layer and slot, whatever the other inputs borrow (an
            // accessor's result has no other input: rule 2 gives the same).
            if (HirTables.Symbol(context.Owner) is { ReceiverIndex: >= 0 and var receiver } && this.BoundInputType(context.Owner, receiver) is { Origin: { } lent } self && IsBorrow(self.Semantics))
            {
                return lent;
            }

            BoundOrigin? meet = null;
            var guaranteedBorrow = false;
            var inputCount = InputCount(context.Owner);
            for (var i = 0; i < inputCount; i++)
            {
                if (this.BoundInputType(context.Owner, i) is not { } type)
                {
                    continue;
                }

                if (DirectBorrowSlot(type, out var cases) is { } input)
                {
                    meet = meet is null ? input : this.Meet(meet, input);
                    guaranteedBorrow |= cases == SlotPresence.Every || (borrowCondition is not null && ReferenceEquals(type.Symbol, borrowCondition));
                }
                else if (cases == SlotPresence.Unsettled)
                {
                    // DECISIONS R7-M372, R7-M640 (kept): an input whose cases clause binding has not settled (PairSlotCases) leaves
                    // the default unknown: a located limit, as a specialization argument's below.
                    this.Record(use, BindingRequirement.Unsupported, []);
                    return null;
                }
            }

            if (meet is not null)
            {
                if (!guaranteedBorrow && exclusive)
                {
                    this.Record(use, BindingRequirement.MissingOrigin, []);
                    return null;
                }

                return !guaranteedBorrow && aggregateSlot >= 0 && OwnedWithoutConditionalBorrows() is not ConstraintProof.Proven and var unowned
                    ? this.MissingOrigin(use, unowned) : Provisional(meet);
            }

            if (InSpecializationArgument(context.Owner))
            {
                // SPEC 8.13.2, 15.4.2 (PLAN G863): a Function Type result in a specialization's Type argument that no input of its own
                // gives is the call's T-Origin, not a default (the key excludes Origins): the borrow layer's located limit above. Removed
                // with it when the Type argument has a TypePosition of its own (PLAN G863's remainder), which TypeContext decides once
                // instead of this syntax walk (InSpecializationArgument).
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

        // Not a conforming Type's specification: what it leaves open is a hidden Origin (SPEC 15.3.4), missing below.
        if (context.Position == TypePosition.Explicit && ClauseOf(use) is { } clause && clause is not IsKoto { IsAssociatedConstraint: true, Parent: not ContractKoto } &&
            (this.Declares(use) || (LeavesOwnSlot(use, aggregateSlot) && !(AssociatedFormationSyntax(clause) is { } formation && IsWithin(use, formation)))))
        {
            // SPEC 8.5.4: what a Contract's clause leaves open for an associated Type, its formation Type included, is one unknown Origin for each
            // projection, not one of the clause: Binding has none yet (temporary: PLAN G3690). It stays unbound, and what reads it rests on this record.
            if (clause is not IsKoto constraint || (constraint.Parent is ContractKoto && HirTables.TypeOf(constraint.Left)?.Kind == BoundTypeKind.AssociatedProjection))
            {
                this.Record(use, BindingRequirement.Unsupported, []);
                return this.OriginAtom(use, OriginKind.Unbound, aggregateSlot);
            }

            // SPEC 15.3.4, 15.4.2: an Origin that a Constraint declares and no relation fixes is quantified, a fixed Origin that no caller substitutes, and
            // so is an own slot that braces leave unwritten there, outside a Function Type.
            return this.OriginAtom(use, OriginKind.ConstraintSet, aggregateSlot, (use as IdentifierNameKoto)?.IdentifierName);
        }

        if (context.Position == TypePosition.AdaptationTarget)
        {
            // SPEC 13.5.1, 15.4.2, 15.3.6, 8.14: an open stand-in of the body for an Origin the conversion supplies: the operation's, which
            // BindCaseAdaptation selects with, or the operand's, which NamesOperand's table takes (the pointer step, the typed borrow and
            // the general path) and a reinterpretation leaves inferred (SPEC 5.4); an object target's is not supported yet (PLAN G203 (1)).
            if (SuppliesOrigin(use, aggregateSlot, (ConversionKoto)context.Owner))
            {
                return this.OpenOrigin(use, aggregateSlot);
            }

            _ = this.Record(use, BindingRequirement.Unsupported, []);
            return null;
        }

        // Explicit, and Expression until PLAN G2771 c2 gives a body expression's Type the Origins its expression infers. A slot beside written braces has
        // its rule in a nested signature's input, a new Origin for each call, and in an expression, inferred (SPEC 15.3.4, 15.4.4; temporary: PLAN G2974,
        // OB-N10); so has one that a local without an initializer declares, whose first assignments infer it (temporary: PLAN G2976).
        var unread = (context.Position is TypePosition.Parameter or TypePosition.Expression && BracedName(use) is not null) || (AnnotatedLocal(use) is not null && this.Declares(use));
        this.Record(use, unread ? BindingRequirement.Unsupported : BindingRequirement.MissingOrigin, []);
        return null;

        // SPEC 15.4.4 (R7-O2 O2-F): the slot's provisional Origin over its default `basis` (static, or the borrowed inputs' meet): with a
        // deferred row, the meet with its pending atom, which Final reads as `static` once proven (CompletedOrigin).
        BoundOrigin Provisional(BoundOrigin basis) => this.deferredDefaults[use] is { } row ? this.Meet(basis, row.Atom) : basis;

        // SPEC 15.4.3 rule 2, 8.1.2, 15.6.5: a direct borrowed input's outer Origin and the cases it is stored in, by
        // PairCases.PairSlotCases (a borrow's in every case; a pair layer's, the original's o included, in its binder's borrow cases, which
        // needs no number), or null for any other input, a layer stored in no case and one whose cases are Unsettled.
        BoundOrigin? DirectBorrowSlot(BoundType type, out SlotPresence cases)
        {
            var at = new UseScope(use);
            cases = IsBorrow(type.Semantics) || TryPairLayer(type, out _, out _) ? this.PairSlotCases(type, ref at, default) : SlotPresence.Never;
            return cases is SlotPresence.Every or SlotPresence.Some ? this.OuterOrigin(type) : null;
        }

        // SPEC 15.4.3 rule 4: every input Owned, rule 2's pair operands at their target (their borrow cases are rule 2's) and every other
        // input whole, whose pair cases SymbolicCapability judges one by one.
        ConstraintProof OwnedWithoutConditionalBorrows()
        {
            this.failedCause = null;
            var count = InputCount(context.Owner);
            for (var i = 0; i < count; i++)
            {
                var input = this.BoundInputType(context.Owner, i);
                if (input is not null && TryPairLayer(input, out _, out var target) && DirectBorrowSlot(input, out _) is not null)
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

    // SPEC 15.4.3 rule 4, 15.4.4, 8.3.3 (R7-O2 O2-F): an input's Owned for a result slot's default. A Proven or Unknown whose
    // reading met ValueIn's deferral fact (a local region of a body being bound, or a deferred slot's atom not yet completed) while a body
    // is bound is no verdict: the slot's provisional Origin takes its own pending atom (Provisional), the input joins the slot's row and the slot's obligation (one per slot and body, Discharge ResultDefault) has JudgeObligations judge
    // the row at Final, in a candidate trial as at a commitment. Each resolution of the slot clears the row where it starts, so the
    // row is the slot's last resolution's: a commitment after trials replaces theirs, and a literal a trial reads and nothing commits keeps
    // the trial's. This rests on one order, which call selection keeps: within a pass no resolution of a slot follows its literal's
    // commitment (a probe after it would make the probe's inputs, for a literal with inferred parameters, the judged row). An input two
    // parameters share may be appended twice; its one verdict is judged twice at most.
    private ConstraintProof ProveDefaultOwned(BoundType input, Koto use, int slot)
    {
        var held = this.readsUnboundedRegion;
        this.readsUnboundedRegion = false;
        var proof = this.ProveOwned(input, use);
        var deferred = proof is ConstraintProof.Unknown or ConstraintProof.Proven && this.readsUnboundedRegion && this.formingBody.IsBody;
        this.readsUnboundedRegion = held;
        if (!deferred)
        {
            return proof;
        }

        var row = this.deferredDefaults[use] ??= new(this.OriginAtom(use, OriginKind.Unbound, slot));
        row.Inputs.Add(input);
        this.AddObligation(new(BindingObligationKind.Owned, use, BindingDeadline.BodyOrigins, Discharge: OriginDischarge.ResultDefault));
        return ConstraintProof.Proven;
    }

    // SPEC 15.4.4, 8.3.3, 23.1.2 (R7-O2 O2-F): at Final, a slot whose last default resolution deferred (its row) completes as a
    // pending Origin does: proven Owned over complete candidates, its atom reads as `static` (CompletedOrigin), so the slot as its
    // default; not, it records its missing Origin as at the header and its atom stays Unbound, resting on the failed slot (UnboundCause,
    // path b), so a relation or Type that names it rests by what it names, the other operands of its meet judged (Rests, rule W; A5's
    // Dependent end and MeetNode).
    private void JudgeDeferredDefault(in BindingObligation obligation)
    {
        var slot = obligation.Use;
        if (this.RecordedFailure(slot) != BindingRequirement.None || this.deferredDefaults[slot] is not { } row)
        {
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
        this.completedDefaults++; // the region table's key moves: its rows store completed Origins (TableHolds)
    }

    // The first deferred slot's atom that Final has not completed in `type`'s Origins (the result's, its arguments', its components'), or
    // null: before Final every deferred atom, at Final a refuted one.
    private BoundOrigin? DeferredAtomIn(BoundType type)
    {
        if (!type.CarriesAnyOrigin)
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

    // A lookup's answer (OriginTargetOf): its kind, the scope it ends in, what it names there, and the literal whose environment it
    // demands before it reads on (Forms: a scope whose written entry the closure header already declared, AheadOfEnvironment's demand). A
    // refused candidate has the declaration its record relates (Barred: HiddenBy's form, with the role that ReportBarredOrigin reads).
    private readonly record struct OriginTarget(OriginTargetKind Kind, BindingScope? Scope = null, IdentifierNameKoto? Declared = null, BindingSymbol? Symbol = null, BoundOrigin? Scalar = null, int Input = 0, FunctionKoto? Forms = null, (Koto At, SourceSpan? Part, int Role)? Barred = null);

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
    /// Origin (the default's meet with it) names until Final; the inputs whose Owned it deferred; and whether Final proved them (then
    /// CompletedOrigin reads the atom as `static`, so the provisional Origin as the default).</summary>
    internal sealed class DeferredDefault(BoundOrigin atom)
    {
        internal BoundOrigin Atom => atom;

        internal List<BoundType> Inputs { get; } = new(1);

        internal bool Proven { get; set; }
    }
}
