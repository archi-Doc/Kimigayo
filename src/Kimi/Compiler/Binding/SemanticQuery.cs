// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Owns the read contract for Binding facts used by Hover, LSP and tests.
// Input: the current compilation and Binding-owned tables. Output: semantic facts through queries.
// Readers use this contract rather than semantic slots or private Binding state. An Origin it publishes, and every Origin its printer
// prints, passes Binding's completion (CompletedOrigin): a deferred result slot's atom Final proved reads as its completion (R7-O2
// O2-F); a Type is published as Binding holds it, so a reader shows it through TypeName.
// Must not repeat inference or create independent copies of Binding decisions.

using Kimi.Checking;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

/// <summary>The facts one Binding publishes to Hover, the LSP and tests (docs/dev/COMPILER_ARCHITECTURE.md). Readers outside
/// Binding ask these members instead of Koto semantic slots or Binding state, so the slots can move without changing them.</summary>
internal sealed class SemanticQuery(Compilation compilation, Binding binding, List<Koto> nodes, Binding.DeclaredSymbols declarations, ImplTable impls)
{
    internal Compilation Compilation => compilation;

    internal KimiLibrary Library => binding.Library;

    /// <summary>Gets every syntax node of the current pass.</summary>
    internal IReadOnlyList<Koto> BoundNodes => nodes;

    /// <summary>Gets every declared symbol; a parameter's is its function's at its slot.</summary>
    internal Binding.KeptValues<BindingSymbol, BindingSymbol?> Declarations => declarations.Values;

    internal BoundType? TypeOf(Koto node) => HirTables.TypeOf(node);

    internal BoundOrigin? OriginOf(Koto node) => HirTables.Meaning(node) is BoundOrigin origin ? binding.CompletedOrigin(origin) : null;

    // The Name that declares what a written Origin's Name means, with the syntax whose text has it.
    internal (Koto At, SourceSpan Name)? OriginNameOf(IdentifierNameKoto name) => binding.OriginNameOf(name);

    // The slot of the Origin that a symbol's schema declares as `name`, or -1.
    internal int OriginSlotOf(BindingSymbol symbol, string name) => Binding.OriginSlotOf(symbol, name);

    internal OriginEntries? HeaderOf(Koto signature) => Binding.HeaderOf(signature);

    internal Koto? JumpTargetOf(JumpKoto jump) => HirTables.JumpTarget(jump);

    internal BindingSymbol? SymbolOf(Koto node) => HirTables.Symbol(node);

    internal AliasKoto? AliasOf(Koto use) => binding.NamedAliasOf(use);

    internal BoundType? AliasTypeOf(AliasKoto alias, Koto node) => binding.NamedAliasType(alias, node);

    internal CallPlan? CallOf(InvocationKoto node) => binding.CallOf(node);

    internal CallPlan? ValueCallOf(InvocationKoto node) => binding.ValueCallOf(node);

    // The function that a call selected, also where a part failed afterwards, so that it has no plan.
    internal BindingSymbol? SelectedBy(InvocationKoto node) => binding.SelectionOf(node)?.Target;

    // The functions that a use's Name denotes, whatever it selected.
    internal IReadOnlyList<BindingSymbol> FunctionsAt(Koto use) => binding.FunctionsAt(use);

    internal BindingState StateOf(Koto node) => HirTables.State(node);

    internal BindingRequirement FailureOf(Koto node) => binding.RecordedFailure(node);

    // Resolved by the running or the last completed pass, not by an earlier one.
    internal bool IsCurrent(Koto node) => binding.IsCurrent(node);

    internal BoundConstraint? ConstraintOf(IsKoto node) => HirTables.Constraint(node);

    internal BoundRuntimeTypeTest? RuntimeTestOf(IsKoto node) => HirTables.RuntimeTest(node);

    internal ClosureDef? ClosureOf(FunctionKoto node) => HirTables.State(node) == BindingState.Resolved ? ClosureDef.Of(node) : null;

    // The captures that the pass formed for a literal, whatever became of its creation.
    internal IReadOnlyList<BoundCapture> CapturesOf(FunctionKoto literal) => HirTables.ClosureStorage(literal)?.Captures ?? [];

    // The kind and the folded constant are the conversion's plan row; the creation and the adaptation count only for their kind.
    internal (ConversionBinding Kind, InvocationKoto? Creation, ExplicitAdaptationPlan? Adaptation, Int128? Folded) ConversionOf(ConversionKoto node)
        => (HirTables.Conversion(node), binding.CreationOf(node), binding.AdaptationOf(node), HirTables.PlanOf(node).Folded);

    internal (InvocationKoto? Entry, BoundIteration? Plan) IterationOf(ForKoto node) => (HirTables.EntryCall(node), HirTables.Iteration(node));

    internal BoundType? ErasedTypeOf(Koto node) => HirTables.ErasedType(node);

    // A recovery node stands for its syntax error, never for a semantic result.
    internal bool IsRecovery(Koto node) => Binding.IsRecovery(node, out _);

    internal IReadOnlyList<BoundConformance>? Conformances(BindingSymbol type) => impls.OfType(type);

    internal BindingScope ConstraintScope(Koto node) => binding.ConstraintScope(node);

    internal bool TryGetVirtualOverride(FunctionKoto function, out Binding.VirtualOverride result) => binding.TryGetVirtualOverride(function, out result);

    internal bool TryGetObjectErasure(Koto use, out Binding.ObjectErasureEvidence evidence) => binding.TryGetObjectErasure(use, out evidence);

    internal FunctionKoto? SpecializationOriginal(FunctionKoto function) => binding.GetSpecializationOriginal(function);

    internal bool AvailableEffectBounds(FunctionKoto requirement, BoundType? conforming, BindingScope scope, List<EffectEvidence>? evidence, BindingSymbol? reference = null)
        => binding.AvailableEffectBounds(requirement, conforming, scope, evidence, reference);

    internal ConstraintProof AvailableCallableEffects(BoundType type, BoundType signature, SemanticsKind receiver, BindingScope scope, List<EffectEvidence>? evidence)
        => binding.AvailableCallableEffects(type, signature, receiver, scope, evidence);

    internal BoundType SelfType(BindingSymbol symbol) => binding.SelfType(symbol);

    internal ConstraintProof ProveCopy(BoundType type, Koto context) => binding.ProveCopy(type, context);

    // The complete contextual spelling, including every Origin; diagnostics share the printer. The one intake of every Type Hover prints,
    // whatever its source: the printer completes each Origin it prints, a Closure's signature included.
    internal string TypeName(BoundType type) => binding.HoverTypeName(type);

    internal string LengthName(BoundLength length, HoverBudget budget) => Binding.DiagnosticLengthName(length, budget);

    internal BoundType? CallableCore(BoundType? type) => Binding.CallableCore(type);

    internal ContractKoto? DeclaringContract(EffectBoundKoto effect) => Binding.DeclaringContract(effect);

    internal BoundType? ItemDeclaringType(BoundType item, FunctionKoto function) => Binding.ItemDeclaringType(item, function);

    // Normalized K after Binding, or -1 for an unverified specialization.
    internal int PositionalParameterCount(FunctionKoto function)
    {
        if (function.IsSpecialization)
        {
            return binding.GetSpecializationOriginal(function) is { } original ? this.PositionalParameterCount(original) : -1;
        }

        var limit = function.NameBoundaryIndex < 0 ? function.Parameters.Count : function.NameBoundaryIndex;
        var receiver = HirTables.Symbol(function)?.ReceiverIndex ?? -1;
        return limit - (receiver >= 0 && receiver < limit ? 1 : 0);
    }
}
