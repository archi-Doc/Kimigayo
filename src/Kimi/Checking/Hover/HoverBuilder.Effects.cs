// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Compiler.Parsing;

namespace Kimi.Checking;

#pragma warning disable SA1204 // Projection helpers stay in execution order.

internal sealed partial class HoverBuilder
{
    // Compatibility entry point until the session adopts the common token index.
    internal static EffectHover[] CallableEffects(Compilation compilation) => Create(compilation).Effects;

    private HoverInfo? Call(InvocationKoto syntax)
    {
        HoverInfo info;
        List<EffectEvidence> evidence;
        (string Role, string Of, bool IsConfined) asked;
        if (query.CallOf(syntax) is { } call)
        {
            var presented = query.Library.PresentedTarget(call.Target).Declaration;
            var original = presented is FunctionKoto specialized && query.SpecializationOriginal(specialized) is { } originalFunction
                ? originalFunction : presented;
            info = new([this.Declaration(original)], Call: this.Selected(call, syntax), TypeIdentity: this.CallIdentity(call));
            if (call.Kind == CalleeKind.Virtual && query.TryGetObjectErasure(syntax, out var erasure))
            {
                info = info with { TypeIdentity = new("erased receiver", [info.TypeIdentity!, this.TypeIdentity(erasure.Source), this.TypeIdentity(erasure.Target), this.BinderIdentity(erasure.Entry)]) };
            }

            if (original is not FunctionKoto requirement || (!requirement.IsRequirement && !requirement.IsVirtual))
            {
                return info;
            }

            var available = query.AvailableEffectBounds(requirement, call.ConformingType, query.ConstraintScope(syntax), evidence = [], call.RequirementContract);
            asked = (requirement.IsVirtual ? "Public slot" : "Requirement", this.Owner(requirement) + "." + requirement.Name, available);
        }
        else if (query.ValueCallOf(syntax) is { } virtualItem &&
            query.CallableCore(virtualItem.CalleeType) is { Kind: BoundTypeKind.FunctionItem, Symbol.Declaration: FunctionKoto { IsVirtual: true } originalSlot } itemType)
        {
            info = new(
                [this.Declaration(originalSlot)],
                Call: this.VirtualItem(virtualItem.ReturnType, itemType, originalSlot),
                TypeIdentity: new("virtual Item call", [this.TypeIdentity(itemType), this.TypeIdentity(virtualItem.Signature)]));
            asked = ("Public slot", this.Qualified(originalSlot), query.AvailableEffectBounds(originalSlot, null, query.ConstraintScope(syntax), evidence = []));
        }
        else if (query.ValueCallOf(syntax) is { } valueCall)
        {
            info = new(
                [new("Call contract", string.Empty, this.TypeName(valueCall.DeclaredSignature), [], [])],
                TypeIdentity: new("value call;" + valueCall.ReceiverKind, [this.TypeIdentity(valueCall.Signature), this.TypeIdentity(valueCall.CalleeType)]));
            if (query.CallableCore(valueCall.CalleeType) is not { IsAbstract: true } type)
            {
                return info;
            }

            var available = query.AvailableCallableEffects(type, valueCall.DeclaredSignature, valueCall.ReceiverKind, query.ConstraintScope(syntax), evidence = []);
            var receiver = valueCall.ReceiverKind switch { SemanticsKind.Ref => string.Empty, SemanticsKind.Uniq => "uniq, ", _ => "owner, " };
            asked = ("Callable", this.TypeName(type) + " is Callable<" + receiver + this.TypeName(valueCall.DeclaredSignature) + ">", available == ConstraintProof.Proven);
        }
        else
        {
            return null;
        }

        // Arrival and hash-table enumeration do not determine provenance order. Keep distinct premises even when their text matches.
        evidence.Sort((a, b) =>
        {
            var order = CompareLocation(a.Context, b.Context);
            if (order == 0)
            {
                order = CompareLocation(a.Bound, b.Bound);
            }

            if (order == 0)
            {
                var left = a.Premise?.Contract;
                var right = b.Premise?.Contract;
                order = string.CompareOrdinal(left?.Type is { } leftType ? this.TypeName(leftType) : left?.Name, right?.Type is { } rightType ? this.TypeName(rightType) : right?.Name);
            }

            return order;
        });
        var keys = new List<HoverKey>(evidence.Count + 1) { info.TypeIdentity! };
        var grounds = new List<HoverEvidence>(evidence.Count);
        EffectEvidence? previous = null;
        foreach (var item in evidence)
        {
            if (previous == item)
            {
                continue;
            }

            previous = item;
            grounds.Add(this.Ground(item));
            keys.Add(new(
                "effect",
                [this.BinderIdentity(item.Bound), this.BinderIdentity(item.Context), this.BinderIdentity(item.Clause),
                this.ConstraintIdentity(item.Premise), this.TypeIdentity(item.Conforming), this.SymbolIdentity(item.Contract)]));
        }

        var bound = new HoverBound(CallSpelling(syntax), asked.Role, asked.Of, asked.IsConfined, grounds.ToArray());
        info = info with { Bound = bound, TypeIdentity = new("effect evidence", keys.ToArray()) };
        if (syntax.CodeContext.SourceDocument is { } source && SourceIdentity.TryFromPath(source.Path, out var identity))
        {
            this.legacyEffects.Add(new(identity, source.GetSourceRange(syntax.Span), bound.Text));
        }

        return info;
    }

    private HoverEvidence Ground(EffectEvidence item)
    {
        // A virtual slot's public guarantee (AvailableEffectBounds) is the one evidence without a premise or a clause: its Context is the
        // slot. A premise's evidence names its declaration, which may be a virtual function too.
        var premise = item switch
        {
            { Premise: null, Clause: null } => null,
            { Clause: IsKoto clause, Premise.Kind: ConstraintKind.Callable } => $"{clause.Left} is {clause.Right}",
            { Premise: { Subject: { } subject, Contract: { } contract } } => this.TypeName(subject) + " is " + (contract.Type is { } applied ? this.TypeName(applied) : this.Qualified(contract.Declaration)),
            _ => this.TypeName(item.Conforming!) + " is " + this.Qualified(item.Contract!.Declaration),
        };
        var place = item.Bound.CodeContext.SourceDocument is { } source ? this.Origin(item.Bound.CodeContext.SourceModule, source, item.Bound.Span) : null;
        return new(this.Qualified((Koto?)query.DeclaringContract(item.Bound) ?? item.Context), premise, this.Qualified(item.Context), place);
    }

    private static int CompareLocation(Koto a, Koto b)
    {
        var result = string.CompareOrdinal(a.Kotonoha.Url, b.Kotonoha.Url);
        if (result == 0)
        {
            result = string.CompareOrdinal(a.CodeContext.SourceDocument?.Path, b.CodeContext.SourceDocument?.Path);
        }

        return result != 0 ? result : a.Span.Start.CompareTo(b.Span.Start);
    }

    private static string CallSpelling(InvocationKoto syntax)
    {
        if (syntax.Span.Length > HoverLimits.Input)
        {
            throw new HoverLimitException("Hover call description input limit exceeded");
        }

        return syntax.CodeContext.SourceDocument?.SourceText.Substring(syntax.Span.Start, syntax.Span.Length) ?? "selected call";
    }

    private string Qualified(Koto declaration)
    {
        var owner = this.Owner(declaration);
        var name = query.SymbolOf(declaration)?.Name ?? "the enclosing declaration";
        return owner.Length == 0 ? name : owner + "." + name;
    }

    private HoverKey ConstraintIdentity(BoundConstraint? fact)
    {
        using var guard = this.budget.Enter();
        if (fact is null)
        {
            return HoverKey.Missing;
        }

        if (!this.identities.TryGetValue(fact, out var key))
        {
            key = new(
                $"constraint;{fact.Kind};{fact.Mask}",
                [this.TypeIdentity(fact.Subject), this.TypeIdentity(fact.RequiredType), this.SymbolIdentity(fact.Contract),
                this.ConstraintIdentity(fact.Left), this.ConstraintIdentity(fact.Right)]);
            this.identities.Add(fact, key);
        }

        return key;
    }
}
