// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// The projections written in a declaration, as uses of a conformance (SPEC 8.5.2, 8.6.1, 15.6.1, 15.6.4 step 3; PLAN G2242 part (d)): the Type
// that a projection stands for need not name the Origins that its conformance relates, so no reader of the declaration's Types meets them.
// - Responsibility: the conditions of the conformance that each written projection uses, as rows of the contract that its Type belongs to: a
//   struct's or enum's formation, a conformance's column (both in the publication's fixed point), or a signature's clauses, which its definition
//   assumes and each use of it owes as every clause.
// - Inputs: each projection bound outside a body, with its subject and the Contract that it names (BindAssociatedProjection); one written in a
//   body owes where it stands.
// - Invariants: a projection among the inputs of the innermost nested signature around it counts as one outside every nested signature; one in its
//   result, and one that no contract publishes (an alias's), is proven where it is written (SPEC 15.3.4, 15.6.1).
// - Must not: form or judge the projection or its subject (a written Type of its own, StateDomains).
public sealed partial class Binding
{
    // Each with the signature that it is written in (SignatureOf), whose statement publishes what it uses (StateProjections).
    private readonly List<(Koto Use, BoundType Subject, BindingSymbol Contract, Koto? Signature)> writtenProjections = [];

    // The root of the written Type that holds `projection` outside every nested signature, as it counts there; null in a nested result.
    private static Koto? OutsideRoot(Koto projection)
    {
        var (root, end) = (projection, FormationEnd(projection));
        if (end.Parent is FunctionTypeKoto innermost && ReferenceEquals(innermost.ReturnType, end))
        {
            return null;
        }

        for (; end.Parent is FunctionTypeKoto signature; end = FormationEnd(signature))
        {
            root = signature;
        }

        return root;
    }

    // SPEC 8.13.2, 15.6.1: whether `projection` may state a premise of its signature. A header that restates its original's contract writes none: the
    // original's projections, filed at the header itself (CompleteImplementationOrigins), state what they use, and its own owe it where they are written.
    private static bool StatesPremise(in (Koto Use, BoundType Subject, BindingSymbol Contract, Koto? Signature) projection)
        => projection.Signature is not FunctionKoto { InheritsContract: true } header || ReferenceEquals(projection.Use, header);

    // The signature that the written Type of `projection` is a part of: a function's or an accessor's own, and the getter's for the Type of a
    // computed or required Property (SPEC 11.3, 11.4); null for a Type of no signature (an alias's).
    private Koto? SignatureOf(Koto projection)
    {
        var end = FormationEnd(projection);
        while (end.Parent is FunctionTypeKoto nested)
        {
            end = FormationEnd(nested);
        }

        return end.Parent switch
        {
            PropertyAccessorKoto accessor => accessor,
            PropertyKoto header when HirTables.Symbol(header)?.Property is { IsStored: false } property => property.Getter.Declaration,
            _ => this.ConstraintScope(projection).Function is { } function ? OriginBinder(function) : null,
        };
    }

    // What `projection` uses at `use`: the conformance of its subject, and those that its subject's own formation uses.
    private void AddProjectionParts(in (Koto Use, BoundType Subject, BindingSymbol Contract, Koto? Signature) projection, BoundConformancePath? path, Koto owner, Koto use)
    {
        var subject = this.CompletedSubject(projection.Use, projection.Subject);
        this.evidenceParts.Add((path, owner, use, subject, this.Proposition(subject, this.CompletedContract(projection.Use, projection.Contract)), null, null));
        this.AddEvidenceParts(path, owner, use, subject);
    }

    // Those of a formation and of a conformance, whose rows the publication's fixed point joins (PublishEvidence).
    private void AddProjectionParts()
    {
        foreach (var projection in this.writtenProjections)
        {
            if (OutsideRoot(projection.Use) is not { } root || FormationOwner(root) is not (var owner, var conformance))
            {
                continue;
            }

            var at = OutsideInputs(projection.Use); // No other input of a nested signature gives what its projection needs (SPEC 15.6.1).
            if (!conformance)
            {
                this.AddProjectionParts(projection, null, owner, at);
                continue;
            }

            foreach (var identity in this.ConformancesOf(HirTables.Symbol(owner)!) ?? [])
            {
                foreach (var path in this.impls.PathsOf(identity))
                {
                    if (path.InheritedFrom is null && !path.Invalid && this.Writes(path, projection.Use))
                    {
                        this.AddProjectionParts(projection, path, owner, at);
                    }
                }
            }
        }
    }

    // Whether `use` stands in the bound reference of `path` or in the specification of one of its associated Types.
    private bool Writes(BoundConformancePath path, Koto use)
    {
        var writes = IsWithin(use, path.Declaration);
        foreach (var associated in path.Contract.Contract!.AssociatedStorage)
        {
            writes |= this.SpecificationPart(path, associated) is { } specification && IsWithin(use, specification);
        }

        return writes;
    }

    // Those of `signature`, as its Types' (StateEvidence), or at the publication (null) of each signature stated by then; any other waits for its
    // own signature's statement, which reads that signature's complete premises. One in a nested result, or in no signature, is owed where it
    // is written, at the publication (HoldEvidence), or at once after it. Each written projection is stated once.
    private void StateProjections(Koto? signature)
    {
        var waiting = 0;
        for (var i = 0; i < this.writtenProjections.Count; i++)
        {
            var projection = this.writtenProjections[i];
            var owner = projection.Signature;
            if (owner is not null && !(signature is null ? this.Stated(owner) : ReferenceEquals(owner, signature)))
            {
                this.writtenProjections[waiting++] = projection;
                continue;
            }

            var root = OutsideRoot(projection.Use);
            var stated = root is not null && FormationOwner(root) is not null; // With its root's own (AddProjectionParts).
            this.evidenceParts.Clear();
            if (!stated && root is not null && owner is not null && StatesPremise(projection))
            {
                var clauses = this.FormingEvidence(owner, false);
                var count = clauses.Count;
                this.AddProjectionParts(projection, null, owner, owner);
                this.StateParts();
                this.FormingEvidence(owner, true).AddRange(clauses.Skip(count)); // What a call's solve takes as bounds (CollectDeclaredRelations).
                this.evidenceParts.Clear();
                stated = true;
            }

            // One in a nested signature's input is owed where it stands too: what is on a per-call Origin of that signature is stated by none (PartRows).
            if (stated && FormationEnd(projection.Use).Parent is not FunctionTypeKoto)
            {
                continue;
            }

            var scope = this.ConstraintScope(projection.Use);
            this.AddProjectionParts(projection, null, projection.Use, projection.Use);
            foreach (var (_, _, use, part, proven, _, _) in this.evidenceParts.ToArray()) // An owe may state another signature, whose parts take the list (StateEvidence).
            {
                if (this.publishesConditions is null)
                {
                    this.HoldEvidence(proven, proven is null ? part : null, new(scope, use));
                }
                else
                {
                    this.OweHeld(proven, proven is null ? part : null, new(scope, use)); // Written after the publication.
                }
            }
        }

        this.writtenProjections.RemoveRange(waiting, this.writtenProjections.Count - waiting);
    }
}
