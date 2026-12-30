// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// The Types that one body Copies by Binding's decision (SPEC 3.5.2; DECISIONS BU-88).
// - Responsibility: gathering them where Binding published each decision, for the readers that check what the builder makes of it.
// - Inputs: each node's Type with its Adjust and its plan row's (HirTables.AdjustOf, PlanOf); the Type of the Place that an Error reads by a Copy at
//   a kept operand (KeptCopy), whatever its form's take; a try's error, which has no node, with its plan's ErrorFit; a Closure's Storage.
// - Not among them: a case site's Type, and the Copies that no node decides, an operand of a built-in integer operation and a default's
//   copy at a call, which MirValidator judges by the operation and by the template.
// - Prohibitions: no proof and no decision of its own.
public sealed partial class Binding
{
    /// <summary>The Types that the nodes of one body Copy, gathered at the first question.</summary>
    /// <param name="binding">The Binding that published the decisions.</param>
    /// <param name="body">The body's syntax (MirBody.Source).</param>
    internal sealed class CopiedTypes(Binding binding, SourceRef body) : KotoVisitor
    {
        private readonly HashSet<BoundType> types = [];
        private Koto? definition; // The definition walked; null before the first question.

        public override void Visit(Koto node)
        {
            var type = HirTables.TypeOf(node);
            this.Add(type, HirTables.AdjustOf(node));
            this.Add(type, HirTables.PlanOf(node).Adjust);
            if (HirTables.KeptCopy(node))
            {
                this.types.Add(TyCtxt.Below(type, HirTables.PlaceOf(node).Layers)!);
            }

            if (node is TryKoto attempt && HirTables.TryPlanOf(attempt) is { } plan)
            {
                this.Add(plan.Error, plan.ErrorFit);
            }

            if (node is FunctionKoto function && ClosureDef.Of(function) is { } closure)
            {
                foreach (var row in closure.Storage)
                {
                    if (row.Environment.CaptureAcquisition == CaptureAcquisition.Copy)
                    {
                        this.types.Add(row.Acquired);
                    }
                }
            }

            // A definition inside is a body of its own, a Closure's but for its captures.
            if (ReferenceEquals(node, this.definition) || node is not (FunctionKoto or PropertyAccessorKoto or DeclarationContainerKoto))
            {
                node.VisitChildren(this);
            }
        }

        internal bool Contains(BoundType type)
        {
            // SPEC 6.3.3: a constructor's body runs its struct's Field initializers.
            for (var next = this.definition is null ? binding.compilation.SyntaxOf(body) : null; next is not null;
                next = next is FunctionKoto { IsConstructor: true } ? HirTables.Symbol(next)!.Scope.Owner : null)
            {
                this.definition = next;
                this.Visit(next);
            }

            return this.types.Contains(type);
        }

        private void Add(BoundType? type, HirAdjust adjust)
        {
            if (type is not null && adjust.Acquire == HirAcquire.Copy)
            {
                this.types.Add(type);
            }
            else if (adjust.Adaptation == HirAdaptation.ReferentRead)
            {
                // SPEC 13.5.2: the read follows each layer below the node's Type.
                while (TyCtxt.Layer(type, out type, out _) != HirPlaceKind.Value)
                {
                    this.types.Add(type!);
                }
            }
        }
    }
}
