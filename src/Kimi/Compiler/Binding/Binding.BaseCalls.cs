// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    // SPEC 6.4.4's use rules, in check order: the rule each cause breaks, its record's Reason (R7-E3 E3c-2); the adapter explains each
    // (DECISIONS BU-111).
    internal enum BaseCallCause : byte
    {
        NotCall,
        NoReceiver,
        NoBase,
        OutsideBody,
        NoSelfCapture,
        NotInstanceFunction,
    }

    private BoundType? BindBaseReference(BaseReferenceKoto reference, BindingScope scope)
    {
        HirTables.WriteBasePath(reference, null);
        if (reference.Parent is not MemberAccessKoto { Right: IdentifierNameKoto } member || !ReferenceEquals(member.Left, reference) || !IsCallee(member))
        {
            return this.FailBaseCall(reference, BaseCallCause.NotCall);
        }

        // SPEC 6.4.4: lexical self is the receiver of the function whose body holds the reference, an instance accessor's included (DECISIONS
        // BU-53), and the lexical declaring struct is that function's.
        if (this.types.EnclosingDeclaration(scope) is not
            { ReceiverIndex: >= 0, Declaration: FunctionKoto lexical, Scope.Owner: StructKoto structure } || HirTables.Symbol(structure) is not { } type)
        {
            return this.FailBaseCall(reference, BaseCallCause.NoReceiver);
        }

        if (structure.BaseClause is not { } clause)
        {
            return this.FailBaseCall(reference, BaseCallCause.NoBase);
        }

        if (!(lexical.Body is { } body && IsWithin(reference, body)) && !(lexical.ExpressionBody is { } expression && IsWithin(reference, expression)))
        {
            return this.FailBaseCall(reference, BaseCallCause.OutsideBody);
        }

        var receiver = this.BaseReceiver(scope.Function, lexical);
        if (receiver is null)
        {
            return this.FailBaseCall(reference, BaseCallCause.NoSelfCapture);
        }

        var self = this.SelfType(type);
        if (HirTables.State(structure) == BindingState.Invalid || AdtDef.BaseNotStored(this.types, self))
        {
            return this.CompleteDependent(reference, structure);
        }

        HirTables.WriteBasePath(reference, this.MemberPath(null, clause, AdtDef.Base(this.types, self)!));
        return this.BindReference(reference, receiver, scope);
    }

    // Lexical self as `function`, the innermost activation (a scope's Function), reads it: through the explicit self capture of each
    // anonymous function between them. `lexical` is TyCtxt.EnclosingDeclaration of that scope, for both callers (base calls, ObjectViews);
    // the first activation that is not anonymous is lexical's own, or null in an accessor's body, whose scopes record no Function.
    private BindingSymbol? BaseReceiver(FunctionKoto? function, FunctionKoto lexical)
    {
        if (function is not { IsAnonymous: true })
        {
            return this.ParameterSymbol(lexical, HirTables.Symbol(lexical)!.ReceiverIndex);
        }

        if (function.Captures is null || this.BaseReceiver(this.scopes[function].Parent?.Function, lexical) is not { } source ||
            HirTables.ClosureStorage(function) is not { } closure)
        {
            return null;
        }

        for (var i = 0; i < closure.Captures.Count; i++)
        {
            if (ReferenceEquals(closure.Captures[i].Source, source))
            {
                return closure.Captures[i].Environment;
            }
        }

        return null;
    }

    // `recorded` as Member's: the access (an ambiguity, a hidden member), the `base` reference (its binding, a pending selection, a
    // function that takes no receiver), or none (a plain miss, a member that is no identifier).
    private BindingSymbol? BaseMember(MemberAccessKoto member, BaseReferenceKoto reference, BindingScope scope, out Koto? recorded)
    {
        recorded = reference;
        if (this.BindNode(reference, scope) is not { } actual || !this.IsCurrent(reference) || HirTables.BasePath(reference) is not { } path)
        {
            return null;
        }

        if (member.Right is not IdentifierNameKoto name)
        {
            recorded = null; // Nothing is recorded, so the miss records its own problem (R7-M239).
            return null;
        }

        var selection = this.LookupMember(path.Type, name.IdentifierName, scope, LookupRole.Value, actual, path);
        var selected = selection.Member;
        if (selection.Pending)
        {
            this.RecordPending(reference, BindingRequirement.Unsupported, this.EndingInputs(selection));
            return null;
        }

        if (selection.Ambiguous)
        {
            this.RecordPending(member, BindingRequirement.Ambiguous, []); // MemberSelection keeps a flag, not the candidates.
            recorded = member;
            return null;
        }

        if (selected is null && selection.Hidden is { } hidden)
        {
            this.PublishHiddenMember(member, hidden);
            recorded = member;
            return null;
        }

        if (selected is not null)
        {
            if (selected.Kind != BindingSymbolKind.Function || selected.ReceiverIndex < 0)
            {
                this.FailBaseCall(reference, BaseCallCause.NotInstanceFunction);
                return null;
            }

            recorded = null;
            return this.PublishMemberAccess(member, selected, null, LookupRole.Value, selection);
        }

        recorded = null;
        return selected;
    }

    // SPEC 6.4.4: the family's one record, its cause a Reason (R7-E3 E3c-2). B1 none at each site: each returns at once, no earlier
    // statement fails `reference`, and BaseMember's runs after BindNode(reference) returned a Type with the reference current.
    private BoundType? FailBaseCall(BaseReferenceKoto reference, BaseCallCause cause)
        => this.Record(reference, BindingRequirement.BaseCall, [new(ProblemFactKind.Reason, SourceRef.Of(reference), (long)cause)]);
}
