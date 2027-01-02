// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

#pragma warning disable SA1402, CS1591

/// <summary>The operation of a <see cref="BoundLength"/>, Binding's closed vocabulary (SPEC 4.2): a constant, a length parameter, and
/// the unary minus and binary operators of a symbolic length, which Binding maps once from the syntax it binds (LengthOperationOf; a unary
/// plus and grouping form no operation); and the interpolation terms over value Types, which no syntax forms (TyCtxt.InterpolationBound,
/// TyCtxt.InterpolationHint). Its order is <c>CompareLength</c>'s, which orders a commutative operation's operands.</summary>
public enum LengthOperation : byte
{
    Constant,
    Parameter,
    Neg,
    Mul,
    Div,
    Rem,
    Add,
    Sub,
    InterpolationBound,
    InterpolationHint,

    // PLAN G924 AF-3b v3-A (the owner's O-499 (a)): a length atom, the length slot BoundLength.OpenSlot of the candidate at owner level
    // Value, which no evidence binds at an open position (Binding.OpenSlots); never a Parameter, nothing binds it.
    OpenSlot,
}

/// <summary>Interned checked length expression. Symbolic arithmetic is validated at instantiation.</summary>
/// <remarks>An interpolation term (R8-W2; SPEC 22.10.5) has <see cref="Value"/> its literal bytes and <see cref="Values"/> the Tuple of
/// its value Types, erased, at least one undecided: the bound term (rule L, TyCtxt.StackBound) is the stack region of a direct
/// interpolation in a generic body, the hint term (TyCtxt.HintBound) the bytes an owning interpolation's later writes may still
/// reserve. A substitution folds it again by its own operation (TyCtxt.Refold).</remarks>
public sealed class BoundLength(LengthOperation operation, long value, BindingSymbol? parameter, BoundLength? left, BoundLength? right, BoundType? values = null, BindingSymbol? openSlot = null)
{
    public LengthOperation Operation { get; } = operation;

    public long Value { get; } = value;

    public BindingSymbol? Parameter { get; } = parameter;

    public BoundLength? Left { get; } = left;

    public BoundLength? Right { get; } = right;

    /// <summary>Gets an interpolation term's value Types (a Tuple); null for every other length.</summary>
    public BoundType? Values { get; } = values;

    /// <summary>Gets a length atom's slot (LengthOperation.OpenSlot; its owner's level is <see cref="Value"/>); null for every other
    /// length.</summary>
    public BindingSymbol? OpenSlot { get; } = openSlot;

    public bool IsConstant => this.Parameter is null && this.Left is null && this.Right is null && this.Values is null && this.OpenSlot is null;

    // PLAN G924 AF-3b v3-A: whether the length is or holds a length atom (BoundType.ContainsOpenSlot reads it).
    internal bool ContainsOpenSlot { get; } = openSlot is not null || left is { ContainsOpenSlot: true } || right is { ContainsOpenSlot: true };

    /// <summary>Gets a value indicating whether it is a term whose value Types have an abstract part; a bound term is then an abstract part
    /// of the fixed array it is the length of (BoundType.HasAbstractPart, ContainsParameter): only that array's instance folds it.</summary>
    internal bool HasAbstractPart => this.Values is { HasAbstractPart: true };
}

public sealed partial class Binding
{
    private readonly Dictionary<(LengthOperation Operation, long Value, BindingSymbol? Parameter, BoundLength? Left, BoundLength? Right, BoundType? Values, BindingSymbol? OpenSlot), BoundLength> lengths = new();

    // The Constant-readable Bindings that the running reading of a Name has met (SPEC 4.2), each evaluated once, however many sums name it: its value under
    // its own Type, null while its initializer is read (a name met then closes a cycle). Emptied when that reading ends.
    private readonly Dictionary<BindingSymbol, (UInt128 Value, BoundLength? Symbolic)?> lengthConstants = new(ReferenceEqualityComparer.Instance);
    private readonly ScratchBuffers<BoundLength?> lengthScratch = new();

    // A length under a binder's substitution, its Type arguments `types` and length arguments `arguments`: a length slot's argument, an
    // interpolation term over its substituted value Types, folded again (TyCtxt.Refold), arithmetic evaluated once its operands are
    // constant; null where a slot is unbound or the arithmetic fails (SPEC 4.2, 4.4.2).
    internal BoundLength? SubstituteLength(BoundLength expression, Koto binder, ReadOnlySpan<BoundType?> types, ReadOnlySpan<BoundLength?> arguments)
        => this.SubstituteLength(expression, new CallSubstitution(binder, types, arguments) { SlotOwner = binder });

    // A length in the instance a substitution makes, as StorageInstance makes a Type (TyCtxt.Compose's lengths): an interpolation term over
    // its value Types' instance (declaring Type, slots, Self and normalization), folded again (TyCtxt.Refold); any other length by its slots.
    internal BoundLength? InstanceLength(BoundLength length, Subst subst)
        => length.Values is not { } values ? this.SubstituteLength(length, this.SubstitutionOf(subst))
            : this.StorageInstance(values, subst) is { } image ? this.types.Refold(length, image) : null;

    // The one interning of a length: a commutative operation's operands in CompareLength's order, then one instance per key.
    internal BoundLength InternLength(LengthOperation operation, long value = 0, BindingSymbol? parameter = null, BoundLength? left = null, BoundLength? right = null, BoundType? values = null, BindingSymbol? openSlot = null)
    {
        if (operation is LengthOperation.Add or LengthOperation.Mul && CompareLength(left, right) > 0)
        {
            (left, right) = (right, left);
        }

        // The one find over the two levels (PassPart.Levels; PLAN G949 Stage 2 U4).
        var key = (operation, value, parameter, left, right, values, openSlot);
        var levels = PassPart.Interned(this.Library, this.Library.Layer.Lengths, this.lengths);
        if (PassPart.Find(levels, key, out var result) is null)
        {
            levels.Open.Add(key, result = new(operation, value, parameter, left, right, values, openSlot));
        }

        return result!;
    }

    // SPEC 4.2: the operation of a length's binary operator, mapped once where a length is bound.
    private static LengthOperation LengthOperationOf(KotoKind operation) => operation switch
    {
        KotoKind.Plus => LengthOperation.Add,
        KotoKind.Minus => LengthOperation.Sub,
        KotoKind.Asterisk => LengthOperation.Mul,
        KotoKind.Slash => LengthOperation.Div,
        KotoKind.Percent => LengthOperation.Rem,
        _ => throw new ArgumentOutOfRangeException(nameof(operation)),
    };

    // SPEC 4.2: a BoundLength is a long, the profile's isize, so every nonnegative value is a length.
    private static bool ValidLength(long value) => value >= 0;

    // ConstantName := "::"? Name ("." Name)* (SPEC F.5): Names from end to end, `Self` being none; no group, Type arguments, Origin list or projection.
    private static bool IsConstantName(Koto syntax) => syntax switch
    {
        TypeSemanticsKoto { HasOrigin: true } => false,
        TypeSemanticsKoto { IsTransparentWrapper: true, Type: { } inner } => IsConstantName(inner),
        MemberAccessKoto member => IsConstantName(member.Left) && IsConstantName(member.Right),
        SyntaxFormKoto { Akind: KotoKind.RootName, Operands: [{ } rooted] } => IsConstantName(rooted),
        _ => TypeSpelling(syntax) is { } name and not "Self",
    };

    private static bool SameLengthSignature(BoundLength? a, BoundLength? b, Koto aBinder, Koto bBinder)
    {
        if (ReferenceEquals(a, b))
        {
            return true;
        }

        if (a is null || b is null || a.Operation != b.Operation || a.Value != b.Value || !ReferenceEquals(a.Values, b.Values) || !SameSlot(a.Parameter, b.Parameter, aBinder, bBinder))
        {
            return false;
        }

        return SameLengthSignature(a.Left, b.Left, aBinder, bBinder) && SameLengthSignature(a.Right, b.Right, aBinder, bBinder);
    }

    // SPEC 8.2.3 (Compared attributes, Refuted), 4.4.2 (PLAN G1987): whether two Types' own lengths agree, a fixed array's and a Function
    // Item's length arguments slot by slot: Proven where each pair is one normalized length (InternLength: one object; an array's constant
    // its value), Refuted where two constants differ, else Unknown (unproven agreement is no disagreement). The length domain's one rule:
    // the identity judge (IdentityClasses' SameHead, SameFamily, Decompose, Correspond) and 8.9.1's unifier (UnifyConstructors,
    // SameComparedAttributes) read it.
    private static ConstraintProof LengthsAgree(BoundType x, BoundType y)
    {
        if (!ReferenceEquals(x.LengthExpression, y.LengthExpression) || x.LengthArguments.Length != y.LengthArguments.Length)
        {
            return ConstraintProof.Unknown;
        }

        var proof = x.Length == y.Length ? ConstraintProof.Proven : ConstraintProof.Refuted;
        for (var i = 0; i < x.LengthArguments.Length && proof != ConstraintProof.Refuted; i++)
        {
            var (a, b) = (x.LengthArguments[i], y.LengthArguments[i]);
            if (!ReferenceEquals(a, b))
            {
                proof = a is { IsConstant: true } && b is { IsConstant: true } ? ConstraintProof.Refuted : ConstraintProof.Unknown;
            }
        }

        return proof;
    }

    private static bool TryLengthArithmetic(LengthOperation operation, BoundType type, UInt128 left, UInt128 right, out UInt128 value)
    {
        value = 0;
        var (signed, width) = (type.IsSigned, type.Width);
        var minimum = unchecked(-(Int128)((UInt128)1 << (width - 1)));
        if (operation is LengthOperation.Div or LengthOperation.Rem && right == 0)
        {
            return false;
        }

        if (signed && (Int128)right == -1)
        {
            // SPEC 13.3.1: a % -1 is 0 for every a, and only the minimum / -1 quotient is unrepresentable.
            if (operation == LengthOperation.Rem)
            {
                return true;
            }

            if (operation == LengthOperation.Div && (Int128)left == minimum)
            {
                return false;
            }
        }

        try
        {
            if (signed)
            {
                var a = (Int128)left;
                var b = (Int128)right;
                var result = operation switch
                {
                    LengthOperation.Add => checked(a + b),
                    LengthOperation.Sub => checked(a - b),
                    LengthOperation.Mul => checked(a * b),
                    LengthOperation.Div => a / b,
                    _ => a % b,
                };
                if (result < minimum || result > ~minimum)
                {
                    return false;
                }

                value = unchecked((UInt128)result);
            }
            else
            {
                value = operation switch
                {
                    LengthOperation.Add => checked(left + right),
                    LengthOperation.Sub => checked(left - right),
                    LengthOperation.Mul => checked(left * right),
                    LengthOperation.Div => left / right,
                    _ => left % right,
                };
                if (width < 128 && value >= ((UInt128)1 << width))
                {
                    return false;
                }
            }

            return true;
        }
        catch (OverflowException)
        {
            return false;
        }
    }

    private static int CompareLength(BoundLength? left, BoundLength? right)
    {
        if (ReferenceEquals(left, right))
        {
            return 0;
        }

        if (left is null || right is null)
        {
            return left is null ? -1 : 1;
        }

        var result = ((int)left.Operation).CompareTo((int)right.Operation);
        if (result == 0)
        {
            result = left.Value.CompareTo(right.Value);
        }

        if (result == 0)
        {
            result = (left.Parameter?.Slot ?? -1).CompareTo(right.Parameter?.Slot ?? -1);
        }

        if (result == 0)
        {
            result = (left.Parameter?.Declaration.Span.Start ?? -1).CompareTo(right.Parameter?.Declaration.Span.Start ?? -1);
        }

        if (result == 0)
        {
            result = (left.OpenSlot?.Slot ?? -1).CompareTo(right.OpenSlot?.Slot ?? -1); // Two length atoms: by slot (level in Value).
        }

        if (result == 0)
        {
            result = (left.OpenSlot?.Declaration.Span.Start ?? -1).CompareTo(right.OpenSlot?.Declaration.Span.Start ?? -1);
        }

        if (result == 0)
        {
            result = CompareValues(left.Values, right.Values);
        }

        if (result == 0)
        {
            result = CompareLength(left.Left, right.Left);
        }

        return result == 0 ? CompareLength(left.Right, right.Right) : result;
    }

    // A term's value Types by a key that never reads a reference (CompareLength): their count, then each one's kind and name. Not total: two
    // Types of one kind and name (two binders' T) tie and keep their order, so two such sums intern apart; unreached, since no producer
    // forms arithmetic over a term (R8-W2 a2 uses one only as a whole length).
    private static int CompareValues(BoundType? left, BoundType? right)
    {
        var result = (left?.Components.Count ?? -1).CompareTo(right?.Components.Count ?? -1);
        for (var i = 0; result == 0 && i < (left?.Components.Count ?? 0); i++)
        {
            var (a, b) = (left!.Components[i], right!.Components[i]);
            result = a.Kind != b.Kind ? ((int)a.Kind).CompareTo((int)b.Kind) : string.CompareOrdinal(a.Name, b.Name);
        }

        return result;
    }

    // A length under a substitution (Binding.CallSubstitution): its slot owner's length arguments, else its chain's (R7-M153), and its
    // value Types under the substitution's Type and length columns, chain and declaring occurrence.
    private BoundLength? SubstituteLength(BoundLength expression, in CallSubstitution substitution)
    {
        if (expression.Parameter is { } parameter)
        {
            return ReferenceEquals(parameter.Scope.Owner, substitution.SlotOwner) ? substitution.Lengths[parameter.Slot]
                : substitution.ChainSlot(parameter, substitution.Lengths.Length) is >= 0 and var at ? substitution.Lengths[at] : expression;
        }

        if (expression.IsConstant)
        {
            return expression;
        }

        if (expression.Values is { } values)
        {
            // A term's rebuilt slots carry no open substitution: Refold substitutes declared parameter patterns only,
            // and a term forms only in MIR build. If an open substitution ever reaches this arm (G814's rule, folded
            // into R7-I2), an unbound slot must keep itself here.
            var slots = new CallSubstitution(substitution.SlotOwner, substitution.Types, substitution.Lengths) { SlotOwner = substitution.SlotOwner, Declaring = substitution.Declaring, Self = substitution.Self, Chain = substitution.Chain };
            return this.Substitute(values, slots) is { } image ? this.types.Refold(expression, image) : null;
        }

        var left = this.SubstituteLength(expression.Left!, substitution);
        var right = expression.Right is { } operand ? this.SubstituteLength(operand, substitution) : null;
        if (left is null || (expression.Right is not null && right is null))
        {
            return null;
        }

        if (!left.IsConstant || right is { IsConstant: false })
        {
            return this.InternLength(expression.Operation, left: left, right: right);
        }

        if (expression.Operation == LengthOperation.Neg)
        {
            return left.Value == long.MinValue ? null : this.InternLength(LengthOperation.Constant, -left.Value);
        }

        return TryLengthArithmetic(expression.Operation, BoundType.ISize, unchecked((UInt128)(Int128)left.Value), unchecked((UInt128)(Int128)right!.Value), out var value)
            ? this.InternLength(LengthOperation.Constant, unchecked((long)value)) : null;
    }

    private bool IsLengthArgument(Koto syntax, BindingScope scope)
    {
        syntax = UnwrapTypeSyntax(syntax);
        if (syntax is ParenthesizedTypeKoto grouped)
        {
            return this.IsLengthArgument(grouped.Type, scope);
        }

        if (syntax is NumberLiteralKoto or ParenthesizedKoto ||
            syntax is UnaryKoto { Akind: KotoKind.PrefixMinus or KotoKind.PrefixPlus } ||
            syntax is BinaryKoto { Akind: KotoKind.Plus or KotoKind.Minus or KotoKind.Asterisk or KotoKind.Slash or KotoKind.Percent })
        {
            return true;
        }

        var name = TypeSpelling(syntax);
        if (syntax is MemberAccessKoto member)
        {
            // A path that names a group's Property, accessible or not (SPEC 9.6, 9.4): a question, whose record is the length's. A module's root, as `Kimi` in
            // `Kimi.End`, has none (SPEC 6.1.1): its members are Containers and aliases.
            return TypeSpelling(member.Right) is { } right && this.TypeName(member.Left, scope) is { Declaration: GroupKoto { IsRoot: false } } group &&
                this.scopes.ContainsKey(group.Declaration) &&
                this.LookupMember(this.OwnType(group)!, right, scope, LookupRole.Value) is var found && (found.Member ?? found.Hidden)?.Kind == BindingSymbolKind.Property;
        }

        return name is not null && this.Lookup(name, scope, syntax).Symbol is { Kind: BindingSymbolKind.LengthParameter or BindingSymbolKind.Local or BindingSymbolKind.Property or BindingSymbolKind.Parameter };
    }

    // A fixed array's length as one expression: its expression, or its constant interned.
    private BoundLength LengthOf(BoundType type) => type.LengthExpression ?? this.InternLength(LengthOperation.Constant, type.Length);

    // SPEC 4.4.2, 10.8: a length pattern against a supplied length, the length-specific part of Infer's match. The binder's own length slot
    // is returned (`slot`), whose bindings Infer's slot arm agrees by the Type slot's rule; any other pattern holds while not yet
    // substitutable, when equal, or when either length holds an atom.
    private bool InferLength(BoundLength pattern, BoundLength supplied, Koto binder, SlotFrame frame, out int slot)
    {
        slot = pattern is { Parameter: { } parameter } && ReferenceEquals(parameter.Scope.Owner, binder) ? parameter.Slot : -1;
        if (slot >= 0)
        {
            return true;
        }

        var required = this.SubstituteLength(pattern, binder, default, frame.Lengths); // A declared length holds no interpolation term.
        // A later input may establish slots used by a compound expression. The
        // completed signature is checked after all direct-slot evidence is known. A length that holds an atom holds against any length and
        // binds nothing (Binding.OpenSlots), on either side: S's own, or the pattern's over a slot that an open length of S binds, so the
        // answer hangs on no order of the parameters; the walk compares them alike (SameShape).
        return required is null || ReferenceEquals(required, supplied) || required.ContainsOpenSlot || supplied.ContainsOpenSlot;
    }

    private bool ProveLength(BoundLength expression, FunctionKoto? function)
    {
        // PLAN G924 AF-3b v3-A (Binding.OpenSlots; SPEC 4.4.2: a dependent obligation is checked at a concrete call after inference): a
        // length holding an open atom is an unbound slot's, so its obligation is not judged while candidates are compared: the prover's
        // intake rule, as at JudgeConstraintAtom; the completed Type after selection is judged here again.
        if (expression.ContainsOpenSlot)
        {
            return true;
        }

        if (expression.IsConstant)
        {
            return ValidLength(expression.Value);
        }

        if (expression.Parameter is not null)
        {
            return true; // Every length slot is inherently nonnegative isize.
        }

        if (function is null)
        {
            return false;
        }

        // SPEC 4.4.2: whether the declaration states the same normalized length, each distinct part of its Types asked once (DECISIONS BU-19, BU-55).
        var query = this.visitedParts.Begin(this.storageVersion);
        var stated = Contains(HirTables.Symbol(function)?.Type);
        for (var i = 0; i < function.Parameters.Count && !stated; i++)
        {
            stated = Contains(HirTables.TypeOf(function.Parameters[i].Type));
        }

        this.visitedParts.End(query);
        return stated;

        bool Contains(BoundType? type)
        {
            if (type is null || !this.FirstVisit(type, query))
            {
                return false;
            }

            if (ReferenceEquals(type.LengthExpression, expression))
            {
                return true;
            }

            for (var i = 0; i < type.Components.Count; i++)
            {
                if (Contains(type.Components[i]))
                {
                    return true;
                }
            }

            return false;
        }
    }

    // Whether every length of a Type's parts is proven in `function` (ProveLength); an existence walk for an unproven one, each distinct
    // part visited once (DECISIONS BU-19, BU-55).
    private bool ProveTypeLengths(BoundType type, FunctionKoto? function)
    {
        var query = this.visitedParts.Begin(this.storageVersion);
        try
        {
            return this.ProveTypeLengths(type, function, query);
        }
        finally
        {
            this.visitedParts.End(query);
        }
    }

    private bool ProveTypeLengths(BoundType type, FunctionKoto? function, uint query)
    {
        if (type.LengthExpression is { } expression && !this.ProveLength(expression, function))
        {
            return false;
        }

        foreach (var argument in type.LengthArguments)
        {
            if (argument is not null && !this.ProveLength(argument, function))
            {
                return false;
            }
        }

        for (var i = 0; i < type.Components.Count; i++)
        {
            if (this.FirstVisit(type.Components[i], query) && !this.ProveTypeLengths(type.Components[i], function, query))
            {
                return false;
            }
        }

        return true;
    }

    private BoundLength? CorrespondingLength(BoundLength? length, Koto from, Koto to)
    {
        if (length is null)
        {
            return null;
        }

        var parameter = length.Parameter;
        if (parameter is not null && ReferenceEquals(parameter.Scope.Owner, from))
        {
            parameter = HirTables.Symbol(to)!.Schema!.GenericSlots[parameter.Slot].Symbol;
        }

        return this.InternLength(length.Operation, length.Value, parameter, this.CorrespondingLength(length.Left, from, to), this.CorrespondingLength(length.Right, from, to), length.Values);
    }

    private BoundLength? BindLength(Koto syntax, BindingScope scope)
    {
        if (IsRecovery(syntax, out _))
        {
            this.BindNode(syntax, scope);
            this.RecordFirst(syntax, BindingRequirement.InvalidTypeFormation); // SPEC 23.1.2: rests on the recovery's record.
            return null;
        }

        if (IsArrayHole(syntax))
        {
            return this.inferredArrayLengths.GetValueOrDefault(syntax);
        }

        BoundType? type = null;
        Koto? failed = null;
        if (!this.LengthTypeEvidence(syntax, scope, ref type, ref failed) ||
            !this.EvaluateLength(syntax, scope, type ?? BoundType.ISize, out var value, out var symbolic))
        {
            // SPEC 23.1.2: a length whose name failed rests on that name's record, also below a group or an operator; else the verdict is its own.
            if (failed is null || (ReferenceEquals(failed, syntax) && this.RecordedFailure(syntax) != BindingRequirement.None))
            {
                this.RecordFirst(syntax, BindingRequirement.InvalidTypeFormation);
            }
            else
            {
                // Each node from the name up to the length rests on it: a reader steps through a group to its operand (RestInput).
                var node = failed;
                do
                {
                    node = ReferenceEquals(node, syntax) ? node : node.Parent!;
                    this.CompleteUntyped(node, failed);
                }
                while (!ReferenceEquals(node, syntax));
            }

            return null;
        }

        if (symbolic is not null)
        {
            // SPEC 4.4.1, 4.4.2: a length follows from its declaration where it is formed. Only functions have length slots, so outside
            // a Function scope (a misplaced length list's recovery) nothing proves a compound length: it fails here, and no length
            // obligation reaches Final unproven (DECISIONS BU-85).
            if ((scope.Function is not { } function || !InSignature(syntax, function)) && !this.ProveLength(symbolic, scope.Function))
            {
                this.Record(syntax, BindingRequirement.InvalidTypeFormation, []);
                return null;
            }

            this.AddObligation(new(BindingObligationKind.TypeFormation, syntax, BindingDeadline.Instantiation, Length: symbolic));
            return symbolic;
        }

        if (!TryLiteral(BoundType.ISize, value, false, out _))
        {
            this.Record(syntax, BindingRequirement.InvalidTypeFormation, []);
            return null;
        }

        return this.InternLength(LengthOperation.Constant, (long)value);
    }

    // Probe established integer Types before fitting any literal-only subtree.
    // Normal name/member binding supplies lookup, accessibility and capture checks. `failed` is the name whose record explains that there is no
    // length; null where a part is no length by itself, which is the length's own verdict.
    private bool LengthTypeEvidence(Koto syntax, BindingScope scope, ref BoundType? type, ref Koto? failed)
    {
        if (syntax is TypeSemanticsKoto { IsTransparentWrapper: true, Type: { } inner } wrapper)
        {
            var evidence = this.LengthTypeEvidence(inner, scope, ref type, ref failed);
            if (!wrapper.HasOrigin)
            {
                return evidence;
            }

            failed = null;
            return false;
        }

        if (syntax is ParenthesizedTypeKoto grouped)
        {
            return this.LengthTypeEvidence(grouped.Type, scope, ref type, ref failed);
        }

        if (syntax is ParenthesizedKoto parent)
        {
            return this.LengthTypeEvidence(parent.Operand, scope, ref type, ref failed);
        }

        if (syntax is NumberLiteralKoto { IsInteger: true })
        {
            return true;
        }

        if (syntax is UnaryKoto unary && unary.Akind is KotoKind.PrefixPlus or KotoKind.PrefixMinus)
        {
            return this.LengthTypeEvidence(unary.Operand, scope, ref type, ref failed);
        }

        if (syntax is BinaryKoto binary && binary.Akind is KotoKind.Plus or KotoKind.Minus or KotoKind.Asterisk or KotoKind.Slash or KotoKind.Percent)
        {
            // SPEC 23.1.2: each operand is judged, also beside a name that failed; one that is no length leaves the verdict to the length.
            var left = this.LengthTypeEvidence(binary.Left, scope, ref type, ref failed);
            Koto? other = null;
            var right = this.LengthTypeEvidence(binary.Right, scope, ref type, ref other);
            if (left != right)
            {
                failed = this.EvaluateLength(left ? binary.Left : binary.Right, scope, type ?? BoundType.ISize, out _, out _) ? failed ?? other : null;
            }
            else if (other is null)
            {
                failed = null;
            }

            return left && right;
        }

        if (syntax is not (IdentifierNameKoto or MemberAccessKoto or TypeSemanticsKoto { Type: null }))
        {
            return false;
        }

        var established = this.BindLengthName(syntax, scope);
        if (!IsConstantName(syntax))
        {
            return false; // Its own verdict, beside what the lookup recorded of the path's parts.
        }

        if (established is not { IsInteger: true, Semantics: SemanticsKind.Owner } || this.RecordedFailure(syntax) != BindingRequirement.None ||
            (type is not null && !ReferenceEquals(type, established)))
        {
            failed = this.FailureReported(syntax) ? syntax : null; // A name that stands and gives no length leaves the verdict to the length.
            return false;
        }

        type = established;
        return true;
    }

    private bool EvaluateLength(Koto syntax, BindingScope scope, BoundType type, out UInt128 value, out BoundLength? symbolic)
    {
        value = 0;
        symbolic = null;
        var width = type.Width;
        var signed = type.IsSigned;
        if (syntax is TypeSemanticsKoto { IsTransparentWrapper: true, Type: { } inner })
        {
            if (!this.EvaluateLength(inner, scope, type, out value, out symbolic))
            {
                return false;
            }
        }
        else if (syntax is ParenthesizedTypeKoto grouped)
        {
            if (!this.EvaluateLength(grouped.Type, scope, type, out value, out symbolic))
            {
                return false;
            }
        }
        else if (syntax is ParenthesizedKoto parent)
        {
            if (!this.EvaluateLength(parent.Operand, scope, type, out value, out symbolic))
            {
                return false;
            }
        }
        else if (KotoHelper.SignedNumber(syntax, out var negative) is { } literal)
        {
            if (!literal.IsInteger || !literal.TryGetIntegerMagnitude(out var magnitude) ||
                !TryLiteral(type, magnitude, negative, out _))
            {
                return false;
            }

            value = negative ? unchecked((UInt128)0 - magnitude) : magnitude;
            Complete(literal, type);
        }
        else if (syntax is IdentifierNameKoto or MemberAccessKoto or TypeSemanticsKoto { Type: null })
        {
            if (!ReferenceEquals(this.BindLengthName(syntax, scope), type) || HirTables.Symbol(syntax) is not { } symbol || this.RecordedFailure(syntax) != BindingRequirement.None)
            {
                return false;
            }

            if (symbol.Kind == BindingSymbolKind.LengthParameter)
            {
                symbolic = this.InternLength(LengthOperation.Parameter, parameter: symbol);
            }
            else if (this.lengthConstants.TryGetValue(symbol, out var met))
            {
                if (met is not { } constant)
                {
                    return false;
                }

                (value, symbolic) = constant;
            }
            else
            {
                if (symbol.Declaration is not VariableKoto { VariableKind: VariableKind.Let, InitializerKoto: { } initializer } variable ||
                    !(symbol.Kind == BindingSymbolKind.Local ||
                    (symbol.Property is { IsStored: true, Getter.IsStandard: true } && symbol.Scope.Owner is GroupKoto)))
                {
                    return false;
                }

                var outermost = this.lengthConstants.Count == 0;
                this.lengthConstants.Add(symbol, null);
                try
                {
                    // Bind a forward static initializer with its declared Type first.
                    // Its ordinary arithmetic Types must remain fixed during evaluation.
                    if (HirTables.State(variable) != BindingState.Resolved)
                    {
                        if (!this.MayBeConstant(initializer, symbol.Scope))
                        {
                            return false; // The length's own failure; the initializer binds with the bodies.
                        }

                        this.BindNode(variable, symbol.Scope);
                    }

                    // An initializer without a Type failed as the expression it is (SPEC 4.2), whose names are not read again as a length's.
                    if (this.RecordedFailure(variable) != BindingRequirement.None || HirTables.TypeOf(initializer) is null ||
                        !this.EvaluateLength(initializer, symbol.Scope, type, out value, out symbolic))
                    {
                        return false;
                    }

                    this.lengthConstants[symbol] = (value, symbolic);
                }
                finally
                {
                    if (outermost)
                    {
                        this.lengthConstants.Clear();
                    }
                    else if (this.lengthConstants[symbol] is null)
                    {
                        this.lengthConstants.Remove(symbol); // It failed here, which may be a name's cycle: it is asked again.
                    }
                }
            }
        }
        else if (syntax is UnaryKoto unary && unary.Akind is KotoKind.PrefixPlus or KotoKind.PrefixMinus)
        {
            if (!this.EvaluateLength(unary.Operand, scope, type, out value, out symbolic))
            {
                return false;
            }

            if (unary.Akind == KotoKind.PrefixMinus)
            {
                if (!signed)
                {
                    return false;
                }

                if (symbolic is not null)
                {
                    symbolic = this.InternLength(LengthOperation.Neg, left: symbolic);
                }
                else if ((Int128)value == -(Int128)((UInt128)1 << (width - 1)))
                {
                    return false;
                }
                else
                {
                    value = unchecked((UInt128)0 - value);
                }
            }
        }
        else if (syntax is BinaryKoto binary && binary.Akind is KotoKind.Plus or KotoKind.Minus or KotoKind.Asterisk or KotoKind.Slash or KotoKind.Percent)
        {
            if (!this.EvaluateLength(binary.Left, scope, type, out var left, out var leftSymbolic) ||
                !this.EvaluateLength(binary.Right, scope, type, out var right, out var rightSymbolic))
            {
                return false;
            }

            if (leftSymbolic is not null || rightSymbolic is not null)
            {
                symbolic = this.InternLength(
                    LengthOperationOf(binary.Akind),
                    left: leftSymbolic ?? this.InternLength(LengthOperation.Constant, unchecked((long)left)),
                    right: rightSymbolic ?? this.InternLength(LengthOperation.Constant, unchecked((long)right)));
            }
            else if (!TryLengthArithmetic(LengthOperationOf(binary.Akind), type, left, right, out value))
            {
                return false;
            }
        }
        else
        {
            return false;
        }

        Complete(syntax, type);
        return true;
    }

    // SPEC 4.2, 8.3.3: whether an initializer uses only the forms of a Constant-readable Binding, asked before it is bound: a header's length may name its
    // static before the proofs answer, and integer constants and their arithmetic ask none. A question only: it publishes and records nothing of the use
    // (ProbePath), since a member's left may be a value (SPEC 9.6), which its own binding decides. Each name's declared Type is read (DeclaredValueType, which
    // may bind its header), not its value; a cycle is the header's (ReenterHeader) or the evaluation's (lengthConstants). A recovery node's binding
    // keeps its record's place.
    private bool MayBeConstant(Koto initializer, BindingScope scope) => initializer switch
    {
        NumberLiteralKoto number => number.IsInteger,
        ParenthesizedKoto grouped => this.MayBeConstant(grouped.Operand, scope),
        UnaryKoto { Akind: KotoKind.PrefixPlus or KotoKind.PrefixMinus } unary => this.MayBeConstant(unary.Operand, scope),
        BinaryKoto { Akind: KotoKind.Plus or KotoKind.Minus or KotoKind.Asterisk or KotoKind.Slash or KotoKind.Percent } binary =>
            this.MayBeConstant(binary.Left, scope) && this.MayBeConstant(binary.Right, scope),
        IdentifierNameKoto name => this.NamesInteger(this.ProbePath(name.IdentifierName, scope, name, LookupRole.Value, 0)),
        MemberAccessKoto { Right: IdentifierNameKoto right } member => this.MemberMayBeConstant(member.Left, right.IdentifierName, scope),
        _ => IsRecovery(initializer, out _),
    };

    // MayBeConstant of a member access, by the end of its left's Type path (SPEC 9.6), an arm per PathEnd: the constant a member names is a group's (SPEC 4.2).
    private bool MemberMayBeConstant(Koto left, string name, BindingScope scope)
    {
        var path = this.ProbePath(left, scope, LookupRole.Qualifier, OmittedBeforeMember);
        return path.End switch
        {
            // Another declaration's member is no constant: a Type's is a Case, a function (SPEC 6.1) or needs a receiver, a module's root binding is no
            // Constant-readable one.
            PathEnd.Selected => path.Symbol is { Declaration: GroupKoto { IsRoot: false } } group &&
                this.NamesInteger(this.LookupMember(this.OwnType(group)!, name, scope, LookupRole.Value).Member),
            PathEnd.Projection => true, // In an associated Type, which only the binding forms (SPEC 8.5.2): it may name a group; EvaluateLength refuses the rest.
            PathEnd.Unresolved => false, // No Type or group: at most a value, whose member is no constant; or a name not readable yet, which the next length asks again.
            PathEnd.Ambiguous or PathEnd.QualificationStop or PathEnd.Refused => false, // The Type path fails, so again at most a value's member.
            _ => throw new UnreachableException(), // None: a use without a lookup, never an evaluation's end.
        };
    }

    private bool NamesInteger(BindingSymbol? symbol)
        => symbol is not null && this.DeclaredValueType(symbol) is { IsInteger: true, Semantics: SemanticsKind.Owner };

    // SPEC 4.2: the one binder of a Name in a length, wherever the length stands: an annotation, a fill, a length argument or a Case Pattern's Type argument. A
    // path is a Type path alone (SPEC 9.6), an expression's rule with no value reading, so no variable is asked for its Type ahead of its statement. What is
    // no path is an expression, bound for its own failures; a path bound already, as a constant's initializer is, keeps its reading.
    private BoundType? BindLengthName(Koto syntax, BindingScope scope)
    {
        if (syntax is TypeSemanticsKoto { Type: null } name)
        {
            return this.Lookup(name.Identifier, scope, syntax).Symbol is { } value ? this.BindReference(syntax, value, scope) : null;
        }

        if (syntax is not MemberAccessKoto member || !IsPath(member) || TypeSpelling(member.Right) is not { } right)
        {
            return this.BindNode(syntax, scope);
        }

        if (HirTables.State(member) is BindingState.Resolved or BindingState.Invalid)
        {
            return HirTables.TypeOf(member);
        }

        return this.TypePath(member, right, this.NamePath(member.Left, scope, OmittedBeforeMember), scope, null, out var recorded) is { } constant
            ? this.BindReference(member, constant, scope) : this.FailMissing(member, scope, BindingRequirement.MissingName, this.RequirementRead(member), recorded);
    }
}
