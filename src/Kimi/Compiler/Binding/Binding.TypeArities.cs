// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// SPEC 9.5, 9.7: the one owner of a Type name use's selection within a lookup stage.
// - Inputs: each source of one stage adds its same-name candidates (AddTypeCandidates) into one stack-local TypeCandidates, with the
//   use and its own-list row: a count is 9.7 ¶1's exact filter; `Omitted` is ¶2 before `.init` (ConstructorMember).
// - Outputs: the stage's answer, Match, Ambiguous and Import, read where the stage ends (SelectedPath, ResolveMember,
//   EvaluateRootPath, the Qualify repair); First only says the stage is populated.
// - Invariants: candidates are counted after the role and access filter; a stage settles once.
// - Prohibitions: arguments, the expected Type and declaration order never decide; no caller re-judges the answer.
public sealed partial class Binding
{
    private const int Omitted = -1;

    private static bool DistinctTypeArities(DeclarationContainerKoto declaration, BindingSymbol head)
    {
        for (var candidate = head; candidate is not null; candidate = candidate.Next)
        {
            if (candidate.Kind != BindingSymbolKind.Type || candidate.Declaration is not DeclarationContainerKoto other ||
                declaration.TokenKind != other.TokenKind || declaration.GenericParameterNodes.Count == other.GenericParameterNodes.Count)
            {
                return false;
            }
        }

        return true;
    }

    // A stack-local summary of one lookup stage; its answer is Match, Ambiguous and Import.
    private struct TypeCandidates
    {
        internal BindingSymbol? First;
        internal BindingSymbol? Kept;
        internal bool Several;
        internal bool NonGeneric;
        internal AliasImport Witness;

        internal readonly BindingSymbol? Match => this.Kept;

        internal readonly bool Ambiguous => this.Several;

        internal readonly AliasImport Import => this.Witness;
    }

    private void AddTypeCandidates(
        ref TypeCandidates result,
        BindingSymbol? head,
        BindingScope scope,
        LookupRole role,
        int arity,
        Koto? use,
        AliasImport import = default)
    {
        for (var candidate = head; candidate is not null; candidate = candidate.Next)
        {
            if (!HasLookupRole(candidate, role) || !this.Accessible(candidate, scope))
            {
                continue;
            }

            result.First ??= candidate;
            var count = candidate.GenericArity;
            // An omitted list prefers own arity zero within this stage; otherwise one distinct generic reference must remain.
            // Evidence never reopens lookup.
            if (arity == Omitted && count == 0 && !result.NonGeneric)
            {
                result.Kept = null;
                result.Several = false;
                result.NonGeneric = true;
            }

            if (arity == Omitted ? result.NonGeneric && count != 0 : count != arity)
            {
                continue;
            }

            var same = ReferenceEquals(result.Kept, candidate) && ReferenceEquals(result.Witness.Environment, import.Environment);
            if (result.Kept is not null && !same)
            {
                result.Several = true;
            }

            result.Witness = same ? result.Witness.MergeWitness(import) : import;
            result.Kept = candidate;
        }
    }
}
