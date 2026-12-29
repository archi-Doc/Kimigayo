// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics.CodeAnalysis;
using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    private readonly CopyDeclarationRows copyDeclarations;
    private readonly CopyByTypeRows copyByType;

    // SPEC 3.5.2: what decides whether a Type is Copy: its parts, the premises of the definition that asks, or the opt-ins of its declaration, which
    // its form does not say. None: a kind that no value has in MIR (Open, OpenSlot).
    internal enum CopyGround : byte
    {
        None,
        No,
        Yes,
        Parts,
        Premises,
        Declaration,
    }

    // SPEC 3.5.2 (DECISIONS BU-88): the one rule of Copy for every reader after Binding: Yes, No, Parts or Premises. Of a declaration it reads the
    // opt-in that stands and judges none, which is NominalCopy's part. CopyOperationTest's table holds the two together.
    internal CopyGround CopyGroundOf(BoundType type, out IReadOnlyList<BoundType> parts)
    {
        parts = type.Components;
        var ground = CopyByForm(type);
        if (ground != CopyGround.Declaration)
        {
            return ground != CopyGround.None ? ground : throw new InvalidOperationException($"A {type.Kind} Type has no Copy after Binding (InternalInvariant).");
        }

        // At most one opt-in stands: a second is refused, and neither stands.
        var declaration = this.copyByType.TryGetValue((DeclarationContainerKoto)type.Symbol!.Declaration, out var list) ? list.Find(static x => HirTables.State(x.Clause) != BindingState.Invalid) : null;
        if (declaration?.Premises is not { } conditions)
        {
            return declaration is null ? CopyGround.No : CopyGround.Yes;
        }

        // SPEC 8.8: a condition `X is Copy` of a Type parameter asks the argument there; any other is the proof's.
        var arguments = new BoundType[conditions.Operands.Length];
        for (var i = 0; i < arguments.Length; i++)
        {
            if (HirTables.Constraint((IsKoto)conditions.Operands[i]) is not { Kind: ConstraintKind.Contract, Subject: { Kind: BoundTypeKind.Parameter } parameter } condition ||
                !ReferenceEquals(condition.Contract, this.Library.Copy) || this.StoredType(parameter, type) is not { } argument)
            {
                return CopyGround.Premises;
            }

            arguments[i] = argument;
        }

        parts = arguments;
        return CopyGround.Parts;
    }

    // SPEC 3.5.2: the rule by a Type's form alone, which the proof reads too (TryLeafCapability); its other readers ask CopyGroundOf.
    private static CopyGround CopyByForm(BoundType type) => type switch
    {
        { Kind: BoundTypeKind.Primitive } => type.Name == "string" ? CopyGround.No : CopyGround.Yes,
        { Kind: BoundTypeKind.Slice or BoundTypeKind.FunctionItem } => CopyGround.Yes, // SPEC 7.7.4: an Item stores nothing.
        { Kind: BoundTypeKind.Array or BoundTypeKind.Dictionary or BoundTypeKind.Function } => CopyGround.No, // Whatever an element is; a common Function hides what it holds.
        { Kind: BoundTypeKind.Semantics } => type.Semantics is SemanticsKind.Ref or SemanticsKind.ObjRef or SemanticsKind.Raw ? CopyGround.Yes : CopyGround.No,
        { IsAbstract: true } => CopyGround.Premises,
        { Symbol.Declaration: DeclarationContainerKoto } => CopyGround.Declaration,
        { Kind: BoundTypeKind.Tuple or BoundTypeKind.FixedArray or BoundTypeKind.Closure or BoundTypeKind.Range } => CopyGround.Parts, // A Closure's are its captures.
        _ => CopyGround.None,
    };

    // A pending atom (Provisional: its name is missing) names a Contract or a complete Type once found, both positive (SPEC 8.8.1).
    private static bool PositiveRequirement(BoundConstraint constraint)
        => constraint.Kind == ConstraintKind.And ? PositiveRequirement(constraint.Left!) && PositiveRequirement(constraint.Right!) : constraint.Kind is ConstraintKind.TypeIdentity or ConstraintKind.Semantics or ConstraintKind.Contract or ConstraintKind.Callable or ConstraintKind.Unresolved;

    // SPEC 3.5.2, 23.1.2: whether the Place that an Error's form reads at a kept operand, below the layers followed there, is of a Copy Type, by the
    // rule and, where premises decide, by those at the operand (PlanRow.KeptCopy): a take that borrows it says nothing of that.
    private bool IsKeptCopy(Koto kept, int layers)
        => TyCtxt.Below(HirTables.TypeOf(kept), layers) is { } type && new TyCtxt.CopyFacts(this, x => this.ProveCopy(x, kept) == ConstraintProof.Proven).Copy(type);

    // SPEC 3.5.2, 8.7.1: only the Type's own `Self is Copy` opts in; a Contract that requires Copy never does.
    private bool DeclaresCopy(BoundConstraint constraint)
        => constraint.Kind == ConstraintKind.And ? this.DeclaresCopy(constraint.Left!) || this.DeclaresCopy(constraint.Right!) : constraint.Kind == ConstraintKind.Contract && ReferenceEquals(constraint.Contract, this.Library.Copy);

    private void BindCopyDeclarations()
    {
        foreach (var declaration in this.copyDeclarations.Values.In(this.pass))
        {
            declaration!.Active = false;
        }

        foreach (var declarations in this.copyByType.Values.In(this.pass))
        {
            declarations!.Clear();
        }

        for (var n = 0; n < this.nodes.Count; n++)
        {
            if (this.nodes[n] is not DeclarationContainerKoto container)
            {
                continue;
            }

            for (var i = 0; i < container.ConstraintNodes.Count; i++)
            {
                var clause = container.ConstraintNodes[i];
                if (DeclaresConformance(clause) && HirTables.Constraint(clause) is { } bound && this.DeclaresCopy(bound))
                {
                    this.RegisterCopy(clause, container, this.scopes[container], null);
                }
            }
        }
    }

    private void RegisterCopy(IsKoto clause, DeclarationContainerKoto container, BindingScope scope, SyntaxFormKoto? premises)
    {
        if (!this.copyDeclarations.TryGetValue(clause, out var declaration))
        {
            CopyDeclarationRows.Slot(clause) = declaration = new(clause, container, scope, premises);
        }

        if (!this.copyByType.TryGetValue(container, out var list))
        {
            CopyByTypeRows.Slot(container) = list = new();
        }

        declaration.Active = true;
        declaration.Container = container;
        declaration.Scope = scope;
        declaration.Premises = premises;
        list.Add(declaration);
    }

    private void ValidateCopyDeclarations(BindingMode mode)
    {
        // D2b-d's d8 order: the source modules by ordinal, then the library, each by ascending id (the walk's order on a cold compile).
        foreach (var declarations in this.copyByType.Values.In(this.pass))
        {
            for (var i = 0; i < declarations!.Count; i++)
            {
                this.ValidateCopyDeclaration(declarations[i], mode);
            }
        }
    }

    // SPEC 3.5.2, 8.7.1: a `Self is Copy` declaration's own check, Validity's for one declaration (R7-D2 R-a): the Type's Copy
    // capability by derivation in the clause's scope, required at the clause in `mode`, an Error with the container's conformance
    // cause. ValidateCopyDeclarations calls it in D2b-d's d8 order.
    private void ValidateCopyDeclaration(CopyDeclaration declaration, BindingMode mode)
    {
        var proof = this.RequestCapability(this.SelfType(HirTables.Symbol(declaration.Container)!), this.Library.Copy, declaration.Scope, declaration.Clause, derivation: true);
        if (this.RequireConstraint(declaration.Clause, proof, mode, proof == ConstraintProof.Error ? this.ConformanceDiagnosticCause(declaration.Container) : null))
        {
            HirTables.WriteClauseFailed(declaration.Clause, true); // G1141-B2 W-o: the same proposition `S is Copy` as the clause's conformance
        }
    }

    internal sealed class CopyDeclaration(IsKoto clause, DeclarationContainerKoto container, BindingScope scope, SyntaxFormKoto? premises)
    {
        private PremiseFailure? failed;

        internal IsKoto Clause { get; } = clause;

        // What a proof reading the opt-in once its clause failed rests on: the clause's own record (NominalCopy; SPEC 23.1.2; R7-C6 a,
        // F's C8 rulings 25 and 29: a limit's record makes the reader its dependent, a Language one leaves the reader's own), made once,
        // as an environment's PremiseFailure is.
        internal PremiseFailure Failed => this.failed ??= new(this.Clause);

        internal DeclarationContainerKoto Container { get; set; } = container;

        internal BindingScope Scope { get; set; } = scope;

        internal SyntaxFormKoto? Premises { get; set; } = premises;

        internal bool Active { get; set; }
    }

    /// <summary>The `copyDeclarations` family's one accessor (DECISIONS BU-220): a kept family, a `Self is Copy` clause's declaration kept in its
    /// clause's module's NodeColumns at its SyntaxId, made once and reset in place by each pass (BindCopyDeclarations' Active). Its members
    /// keep the names its readers use.</summary>
    private readonly struct CopyDeclarationRows(Binding binding)
    {
        internal FamilyRows<CopyDeclaration?> Values => new(binding, static (table, _) => HirTables.In(table).Families.CopyDeclarations.Enumerate());

        internal static ref CopyDeclaration? Slot(Koto clause) => ref HirTables.Of(clause).Families.CopyDeclarations.Ref(clause.SyntaxId);

        internal bool TryGetValue(Koto clause, [NotNullWhen(true)] out CopyDeclaration? declaration)
            => (declaration = clause.SyntaxOwner is { } table ? HirTables.In(table).Families.CopyDeclarations.Get(clause.SyntaxId) : null) is not null;
    }

    /// <summary>The `copyByType` family's one accessor (DECISIONS BU-220): a kept family, a container's Copy declarations kept in its module's
    /// NodeColumns at its SyntaxId, the list made once and refilled by each pass (BindCopyDeclarations). Its members keep the names its
    /// readers use.</summary>
    private readonly struct CopyByTypeRows(Binding binding)
    {
        internal FamilyRows<List<CopyDeclaration>?> Values => new(binding, static (table, _) => HirTables.In(table).Families.CopyByType.Enumerate());

        internal static ref List<CopyDeclaration>? Slot(DeclarationContainerKoto container) => ref HirTables.Of(container).Families.CopyByType.Ref(container.SyntaxId);

        internal bool TryGetValue(DeclarationContainerKoto container, [NotNullWhen(true)] out List<CopyDeclaration>? declarations)
            => (declarations = container.SyntaxOwner is { } table ? HirTables.In(table).Families.CopyByType.Get(container.SyntaxId) : null) is not null;
    }
}
