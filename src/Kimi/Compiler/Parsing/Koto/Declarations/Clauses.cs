// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Compiler.Parsing;

// The items of a declaration's body that say what its use may rely on (SPEC F.6, F.7): its Constraints, Origin clauses and effect bounds, its associated
// Types and its conditional conformances. Readers: Hover's header, and the record of written declarations, which takes their places.
// Input: a declaration's node behind its parse. Output: the nodes of its clauses, each kind in its own order.
// Invariants: a Constraint on a Type slot stands in the signature, which shows it, and is none of these (SPEC 8.2.1); what a directive excludes is none of Of's: no check reads it (SPEC 19.4); only the reader of a text as it is written asks for it (InDirectives).

/// <summary>The clauses of a declaration.</summary>
internal static class Clauses
{
    /// <summary>Gets the clauses of a declaration, or those of a clause that has some of its own.</summary>
    /// <param name="owner">The declaration, a clause with effect bounds or Origin clauses, or a conditional conformance, whose block has clauses.</param>
    /// <returns>The clauses, without those that a directive excludes.</returns>
    internal static IEnumerable<Koto> Of(Koto owner) => owner switch
    {
        FunctionKoto x => OriginClauses.Get(x).Concat<Koto>(x.TypeConstraints.Where(InBody)).Concat(x.EffectBounds),
        DeclarationContainerKoto x => OriginClauses.Get(x).Concat<Koto>(x.ConstraintNodes.Where(InBody)).Concat(x.Members.Where(IsMember)),
        PropertyKoto x => x.Accessors.SelectMany(OriginClauses.Get),
        IsKoto x => OriginClauses.Get(x).Concat<Koto>(x.EffectBounds),
        SyntaxFormKoto { Akind: KotoKind.ConditionalConformance, Operands: [_, _, CodeBlockKoto block] } => block.Items.Where(IsMember),
        _ => OriginClauses.Get(owner),
    };

    /// <summary>Gets the clauses that stand below the directives of a declaration's own list and are excluded there.</summary>
    /// <param name="owner">The declaration.</param>
    /// <returns>The clauses.</returns>
    internal static IReadOnlyList<Koto> InDirectives(Koto owner)
    {
        var found = new Excluded();
        if (owner is PropertyKoto property)
        {
            for (var i = 0; i < property.Accessors.Count; i++)
            {
                property.Accessors[i].Body?.VisitChildren(found);
            }
        }
        else
        {
            (owner is FunctionKoto function ? function.Body : owner)?.VisitChildren(found);
        }

        return found.Parts;
    }

    private static bool InBody(Koto constraint) => constraint is not IsKoto { IsSlotConstraint: true };

    // A clause that stands among the members of a Container.
    private static bool IsMember(Koto item) => item is EffectBoundKoto or IsKoto { IsAssociatedConstraint: true } || item.Akind is KotoKind.AssociatedType or KotoKind.ConditionalConformance;

    // The excluded clauses of one list: a directive's parts are its marker's, which stands in the list's source slot, or in the list itself where a #switch
    // selected no arm. What is nested in an item of the list is that item's.
    private sealed class Excluded : KotoVisitor
    {
        public List<Koto> Parts { get; } = [];

        public override void Visit(Koto node)
        {
            if (node is CompileTimeSwitchKoto)
            {
                node.VisitChildren(this);
            }
        }

        public override void VisitSource(IReadOnlyList<Koto> source)
        {
            for (var i = 0; i < source.Count; i++)
            {
                var part = source[i];
                this.Visit(part);
                if (part is OriginRelationKoto or IsKoto { IsRuntimeTest: false } || IsMember(part))
                {
                    this.Parts.Add(part);
                }
            }
        }
    }
}
