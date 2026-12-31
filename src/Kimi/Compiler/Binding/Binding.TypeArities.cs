// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// SPEC 9.5, 9.7: the one owner of a Type name use's selection within a lookup stage.
// - Inputs: each source of one stage adds its same-name candidates (AddTypeCandidates) into one stack-local TypeCandidates, with the
//   use and its own-list row: a count is 9.7 ¶1's exact filter; `Omitted` is ¶2 before `.init` (ConstructorMember) or a Case Pattern's
//   Name (CaseQualifier: F.10.3 makes a qualified Pattern Name a Case reference); `OmittedBeforeMember` is an expression's member-access
//   left, ¶2 when the member after it (MemberAfter) is a Case of some admitted candidate of the stage, else ¶1's zero.
// - Outputs: the stage's answer, Match, Ambiguous and Import, read where the stage ends (SelectedPath, ResolveMember,
//   the Qualify repair); First only says the stage is populated.
// - Invariants: candidates are counted after the role and access filter; a stage settles once.
// - Prohibitions: arguments, the expected Type and declaration order never decide; no caller re-judges the answer.
public sealed partial class Binding
{
    private const int Omitted = -1;
    private const int OmittedBeforeMember = -2;

    // SPEC 9.7.3: whether a declaration may repeat an earlier one's Name: two Types of one kind whose arities differ.
    private static bool DistinctTypeArities(Koto node, BindingSymbol earlier)
        => node is DeclarationContainerKoto declaration && earlier is { Kind: BindingSymbolKind.Type, Declaration: DeclarationContainerKoto other } &&
            declaration.TokenKind == other.TokenKind && declaration.GenericParameterNodes.Count != other.GenericParameterNodes.Count;

    // A stack-local summary of one lookup stage; its answer is Match, Ambiguous and Import. An alias is a candidate as it stands (Declared) and is
    // kept as its target with itself as the import. It has all its bindings (SPEC 18.2.2), so own arity zero.
    private struct TypeCandidates
    {
        internal BindingSymbol? First;
        internal BindingSymbol? Kept;
        internal BindingSymbol? Declared;
        internal bool Several;
        internal BindingSymbol? Repeated; // Several only because this one and others of its scope may not share their Name (SPEC 9.1).
        internal bool NonGeneric;
        internal AliasImport Witness;
        internal bool BeforeMember;
        internal bool CaseSeen;

        internal readonly BindingSymbol? Match => this.Exact ? null : this.Kept;

        internal readonly bool Ambiguous => !this.Exact && this.Several;

        internal readonly AliasImport Import => this.Exact ? default : this.Witness;

        // ¶1's zero for a left before no Case reference: with no zero-arity candidate nothing matches 0, and with one ¶2 keeps the same.
        private readonly bool Exact => this.BeforeMember && !this.NonGeneric && !this.CaseSeen;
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
        // SPEC 6.2.2: a path that is found by its names reads no access of a later name, and a base clause's first name never reads a derivation.
        var path = head is null ? null : NamedBy(use);
        var finding = this.FoundByNames(path);
        for (var candidate = head; candidate is not null; candidate = candidate.Next)
        {
            var alias = candidate.Declaration as AliasKoto;
            if (alias is not null && AliasAround(use!, scope) is { Name: null })
            {
                continue; // SPEC 18.2.1: an opening target reads no alias.
            }

            if (alias is not null && this.RecordedFailure(alias) != BindingRequirement.None)
            {
                // A repeated one, or a circle's: the use rests on that record, whatever stands beside it.
                (result.First, result.Kept, result.Declared, result.Several, result.NonGeneric, result.Witness) = (candidate, candidate, candidate, false, true, ImportOf(alias, import));
                return;
            }

            if (!this.HasLookupRole(candidate, role) ||
                !(use is MemberAccessKoto ? finding || this.Accessible(candidate, AccessScope(candidate, use, scope))
                    : this.Accessible(candidate, AccessScope(candidate, use!, scope), underived: finding || path is StructKoto)))
            {
                continue;
            }

            var selected = this.Handed(candidate);
            result.First ??= alias is null ? selected : candidate; // A mismatch names the alias itself.
            if (member is not null && !result.CaseSeen)
            {
                result.CaseSeen = this.CaseIn(selected, member);
            }

            var count = alias is null ? selected.GenericArity : 0;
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

            var same = ReferenceEquals(result.Declared, candidate); // Its imports' environments are compared where the reference forms (ImportEnvironment).
            if (result.Kept is not null && !same)
            {
                var repeats = ReferenceEquals(result.Declared!.Scope, candidate.Scope) && !DistinctTypeArities(candidate.Declaration, result.Declared);
                result.Repeated = repeats && (!result.Several || result.Repeated is not null) ? candidate : null;
                result.Several = true;
            }

            var taken = alias is null ? import : ImportOf(alias, import);
            result.Witness = same ? this.MergeWitness(result.Witness, taken) : taken;
            (result.Kept, result.Declared) = (selected, candidate);
        }
    }

    // What lookup hands on for a declaration: a named alias's target, any other itself.
    private BindingSymbol Handed(BindingSymbol candidate) => candidate.Declaration is AliasKoto alias ? this.AliasTarget(alias)! : candidate;

    // SPEC 9.7 ¶2 "before a Case reference": `name` is a Case of the enum `candidate` declares (its scope's Value row, as the Case role
    // admits it).
    private bool CaseIn(BindingSymbol candidate, string name)
        => candidate.Declaration is EnumKoto && this.scopes.TryGetValue(candidate.Declaration, out var members) &&
            members.Values.TryGetValue(name, out var value) && this.HasLookupRole(value, LookupRole.EnumCase);
}
