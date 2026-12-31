// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// The Origin header of a named callable's signature (SPEC 15.3.4): `func f {origin a} (..)`, a constructor's, a requirement's, an accessor's.
// - Responsibility: its Names join the names that the signature declares (IntroduceHeader, PrepareOriginDeclarations' step), are bound as a
//   declared Name of a Type is (BindOriginHeader), and are Errors where the signature says the same without them (JudgeOriginHeaders).
// - Inputs: the written header (HeaderOf); the names that the pass kept of a signature (discoveredOrigins); the written uses (OriginUseWalk).
// - Outputs: each Name's Origin, a slot of the signature's schema (BindSchemas), or its record.
// - Prohibitions: no second place that declares, and no reading of a bound Type for the superfluous rule, which is about what is written: a
//   clause may make two Origins one where the text names one of them once.
public sealed partial class Binding
{
    // Why a Name of a header is an Error (InvalidOriginBinding_Kd's Reason fact, ReportHeaderName).
    private enum HeaderFault : byte
    {
        Unplaced, // It stands in no input and not in the result.
        Named, // It stands once in the inputs, where the input's Name says it.
        Omitted, // It stands there and nowhere else, where an omission says the same.
        Inherited, // The header is a specialization's or an override's, which declares none (SPEC 8.13.2).
    }

    // Whether the input Name `input` reaches `place`, the layer or the Type name in whose braces an Origin stands (SPEC 15.3.4): the outer layer of
    // the input, or a slot of its own Type, a path's qualifier included, behind safe-borrow layers. Grouping and `owner/` are no layer.
    private static bool Reaches(Koto input, TypeSemanticsKoto place)
    {
        for (Koto at = place; !ReferenceEquals(at, input); at = at.Parent!)
        {
            var behind = at.Parent is TypeSemanticsKoto around ? IsBorrow(around.SemanticsKind)
                : at.Parent is MemberAccessKoto path && ReferenceEquals(path.Left, at) && HirTables.Symbol(path)?.Declaration is DeclarationContainerKoto;
            if (!ReferenceEquals(TypeKoto.TransparentInner(at.Parent!), at) && (IsLayer(place) || !behind))
            {
                return false;
            }
        }

        return true;
    }

    // Whether the braces of a written Type are a layer's, no Type name's.
    private static bool IsLayer(TypeSemanticsKoto written) => written is { Type: not null, IsTransparentWrapper: false };

    // The entry of a list that names or declares the Origin of `name` alone, once in the list.
    private static int EntryOf(OriginEntries list, IdentifierNameKoto name)
        => Array.FindIndex(list.Items, x => KotoHelper.UnwrapParentheses(x.Value) is IdentifierNameKoto value && value.IdentifierName == name.IdentifierName);

    // SPEC 15.4.2, 15.3.4: whether an omission at `place`, in the input `type` of `signature`, means what a header's Name there does: one Origin for each
    // call of the signature. It means another in a nested signature, at a slot of `Self`, at a pair's layer and in the `value` of a stored Property's
    // setter; an argument of an associated Type and the path of a Contract reference may not omit one.
    private static bool MayOmit(TypeSemanticsKoto place, Koto type, Koto signature)
    {
        Koto path = place;
        while (path.Parent is MemberAccessKoto next && ReferenceEquals(next.Left, path))
        {
            path = next;
        }

        return (IsLayer(place) ? place.SemanticsParameter is null : OwnOrigins(place).Count != 0 && UseNode(place) is not TypeKoto { Identifier: "Self" }) &&
            HirTables.Symbol(path)?.Declaration is not ContractKoto &&
            FormationEnd(place).Parent is not FunctionTypeKoto &&
            !(signature is PropertyAccessorKoto accessor && ReferenceEquals(RestatedType(Accessor(accessor)), type));
    }

    // The signature declares the Names of its header, each once (Introduce); the header of a specialization or an override declares none.
    private void IntroduceHeader(OriginEntries header, Koto signature)
    {
        foreach (var entry in header.Items)
        {
            var name = (IdentifierNameKoto)entry.Value;
            if (signature is FunctionKoto { InheritsContract: true })
            {
                this.Record(name, BindingRequirement.InvalidOrigin, [new(ProblemFactKind.Reason, this.FactSite(name), (long)HeaderFault.Inherited)]);
                this.MakeKnown(name, signature);
            }
            else
            {
                this.Introduce(name, signature);
            }
        }
    }

    private void BindOriginHeader(Koto signature, BindingScope scope)
    {
        foreach (var entry in HeaderOf(signature)?.Items ?? [])
        {
            _ = this.WrittenOrigin(entry, scope);
        }
    }

    // SPEC 15.3.4 (Superfluous declarations): the headers' good Names, judged behind the bodies, which may use one.
    private void JudgeOriginHeaders()
    {
        foreach (var names in this.discoveredOrigins.Values.In(this.pass))
        {
            foreach (var (_, declared) in ((OriginNameList)names!).Places)
            {
                if (declared is IdentifierNameKoto { Parent: not TypeSemanticsKoto } name && this.RefusalOf(name) is null)
                {
                    this.JudgeHeaderName(name, this.originUseWalk ??= new());
                }
            }
        }
    }

    // One such Name, by the uses of the written Name: a projection of an input, `{p}`, is none, whatever Origin it is. An operand of a meet is no place
    // that an input's Name or an omission says.
    private void JudgeHeaderName(IdentifierNameKoto name, OriginUseWalk walk)
    {
        var (text, signature, site) = (name.IdentifierName, name.Parent!, this.FactSite(name));
        var (count, input, use) = (0, -1, (Koto?)null);
        for (var i = 0; i < InputCount(signature); i++)
        {
            if (InputType(signature, i) is { } type && walk.Count(text, type) is > 0 and var uses)
            {
                (count, input, use) = (count + uses, i, uses == 1 ? walk.Places[0].Parent : null);
            }
        }

        if (count == 0)
        {
            if (signature is not FunctionKoto { ReturnType: { } result } || walk.Count(text, result) == 0)
            {
                this.Record(name, BindingRequirement.InvalidOrigin, [new(ProblemFactKind.Reason, site, (long)HeaderFault.Unplaced)]);
            }

            return;
        }

        while (use is ParenthesizedKoto)
        {
            use = use.Parent;
        }

        if (count != 1 || use is not TypeSemanticsKoto place || InputType(signature, input) is not { } written || !MayOmit(place, written, signature))
        {
            return;
        }

        var reached = Reaches(written, place);
        if (reached || walk.Count(text, signature) == 1)
        {
            var fault = reached ? HeaderFault.Named : HeaderFault.Omitted;
            this.Record(name, BindingRequirement.InvalidOrigin, [new(ProblemFactKind.Reason, site, (long)fault), new(ProblemFactKind.Related, this.FactSite(place), 0), new(ProblemFactKind.Count, site, input)]);
        }
    }
}
