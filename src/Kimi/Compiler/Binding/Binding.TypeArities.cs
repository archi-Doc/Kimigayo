// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// SPEC 9.5, 9.7: the one owner of a Type name use's selection within a lookup stage.
// - Inputs: each source of one stage adds its same-name candidates (AddTypeCandidates) into one stack-local TypeCandidates, with the
//   use and its own-list row: a count is 9.7 ¶1's exact filter; `Omitted` is ¶2 before `.init` (ConstructorMember) or a Case Pattern's
//   Name (CaseQualifier: F.10.3 makes a qualified Pattern Name a Case reference); `OmittedBeforeMember` is an expression's member-access
//   left, ¶2 when the member after it (MemberAfter) is a Case of every admitted candidate of the stage, else ¶1's zero (branch W,
//   temporary until O-568, PLAN G<c>, as CaseMissed).
// - Outputs: the stage's answer, Match, Ambiguous and Import, read where the stage ends (SelectedPath, ResolveMember,
//   EvaluateRootPath, the Qualify repair); First only says the stage is populated.
// - Invariants: candidates are counted after the role and access filter; a stage settles once.
// - Prohibitions: arguments, the expected Type and declaration order never decide; no caller re-judges the answer.
public sealed partial class Binding
{
    private const int Omitted = -1;
    private const int OmittedBeforeMember = -2;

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
        internal bool BeforeMember;
        internal bool CaseSeen;

        // Branch W, temporary until O-568 (PLAN G<c>): a stage whose candidates disagree on the Case answers as ¶1's zero.
        internal bool CaseMissed;

        internal readonly BindingSymbol? Match => this.Exact ? null : this.Kept;

        internal readonly bool Ambiguous => !this.Exact && this.Several;

        internal readonly AliasImport Import => this.Exact ? default : this.Witness;

        // ¶1's zero for a left before no Case reference: with no zero-arity candidate nothing matches 0, and with one ¶2 keeps the same.
        private readonly bool Exact => this.BeforeMember && !this.NonGeneric && (!this.CaseSeen || this.CaseMissed);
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
        var omitted = arity is Omitted or OmittedBeforeMember;
        result.BeforeMember = arity == OmittedBeforeMember;
        var member = result.BeforeMember && head is not null ? MemberAfter(use) : null;
        for (var candidate = head; candidate is not null; candidate = candidate.Next)
        {
            if (!HasLookupRole(candidate, role) || !this.Accessible(candidate, scope))
            {
                continue;
            }

            result.First ??= candidate;
            if (member is not null)
            {
                var isCase = this.CaseIn(candidate, member);
                result.CaseSeen |= isCase;
                result.CaseMissed |= !isCase;
            }

            var count = candidate.GenericArity;
            // An omitted list prefers own arity zero within this stage; otherwise one distinct generic reference must remain.
            // Evidence never reopens lookup.
            if (omitted && count == 0 && !result.NonGeneric)
            {
                result.Kept = null;
                result.Several = false;
                result.NonGeneric = true;
            }

            if (omitted ? result.NonGeneric && count != 0 : count != arity)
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

    // SPEC 9.7 ¶2 "before a Case reference": `name` is a Case of the enum `candidate` declares (its scope's Value row, as the Case role
    // admits it).
    private bool CaseIn(BindingSymbol candidate, string name)
        => candidate.Declaration is EnumKoto && this.scopes.TryGetValue(candidate.Declaration, out var members) &&
            members.Values.TryGetValue(name, out var value) && HasLookupRole(value, LookupRole.EnumCase);
}
