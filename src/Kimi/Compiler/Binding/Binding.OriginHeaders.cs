// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// The Origin header of a callable signature (SPEC 15.3.4): `func f {origin a} (..)`, a constructor's, a requirement's, an accessor's, and a nested one's, an anonymous
// function's and a Function Type's.
// - Responsibility: its Names join the names that the signature declares (IntroduceHeader, PrepareOriginDeclarations' step), are bound as a
//   declared Name of a Type is (BindOriginHeader), and are Errors where the signature says the same without them (JudgeOriginHeaders). A Function Type's inputs have
//   different Names (RepeatsInputName).
// - Inputs: the written header (HeaderOf); the names that the pass kept of a signature (discoveredOrigins); the written uses (OriginUseWalk) that find
//   the header's Name (OriginTargetOf).
// - Outputs: each Name's Origin, a slot of the signature's schema (BindSchemas) or, in a nested signature, a per-call Origin at no input (HeaderOrigin), or its record.
// - Prohibitions: no second place that declares, and no reading of a bound Origin for the superfluous rule, which is about what is written: a
//   clause may make two Origins one where the text names one of them once.
public sealed partial class Binding
{
    // The Name that a header declares as `name`, the first of two, or null.
    private static IdentifierNameKoto? HeaderName(OriginEntries header, string name)
    {
        foreach (var entry in header.Items)
        {
            if (entry.Value is IdentifierNameKoto declared && declared.IdentifierName == name)
            {
                return declared;
            }
        }

        return null;
    }

    // Why a Name of a header is an Error (InvalidOriginBinding_Kd's Reason fact, ReportHeaderName).
    private enum HeaderFault : byte
    {
        Unplaced, // It stands in no input and not in the result.
        Named, // It stands once in the inputs, where the input's Name says it.
        Omitted, // It stands there and nowhere else, where an omission says the same.
        Inherited, // The header is a specialization's or an override's, which declares none (SPEC 8.13.2).
    }

    // Whether the input Name `input` reaches `place`, the layer or the Type name in whose braces an Origin stands (SPEC 15.3.4): the outer layer of
    // the input where it is a safe borrow, or a slot of its own Type, whose path may name it at any segment, behind safe-borrow layers. Grouping,
    // `owner/` and `::` are no layer.
    private static bool Reaches(Koto input, TypeSemanticsKoto place)
    {
        var (layer, at) = (IsLayer(place), PathFrom(place));
        if (layer ? !IsBorrow(place.SemanticsKind) : HirTables.Symbol(UseNode(at))?.Declaration is not DeclarationContainerKoto)
        {
            return false;
        }

        while (!ReferenceEquals(at, input) && (ReferenceEquals(TypeKoto.TransparentInner(at.Parent!), at) || at.Parent is SyntaxFormKoto { Akind: KotoKind.RootName } ||
            (!layer && at.Parent is TypeSemanticsKoto around && IsBorrow(around.SemanticsKind))))
        {
            at = at.Parent!;
        }

        return ReferenceEquals(at, input);
    }

    // Whether the braces of a written Type are a layer's, no Type name's.
    private static bool IsLayer(TypeSemanticsKoto written) => written is { Type: not null, IsTransparentWrapper: false };

    // The entry of a list that names or declares the Origin of `name` alone, once in the list.
    private static int EntryOf(OriginEntries list, IdentifierNameKoto name)
        => Array.FindIndex(list.Items, x => KotoHelper.UnwrapParentheses(x.Value) is IdentifierNameKoto value && value.IdentifierName == name.IdentifierName);

    // SPEC 15.4.2, 15.3.4: whether an omission at `place`, in the input `type` of `signature`, means what a header's Name there does: one Origin for each
    // call of the signature. It means another in a nested signature, at a slot of `Self`, at the layer of an original `s/T`, no rebuilt `s/U` (SPEC
    // 8.1.2), and in the `value` of a stored Property's setter; an argument of an associated Type and the path of a Contract reference may not omit one.
    private static bool MayOmit(TypeSemanticsKoto place, Koto type, Koto signature)
        => (IsLayer(place) ? place.SemanticsParameter is null || HirTables.TypeOf(place)?.Kind == BoundTypeKind.SemanticsApplication
                : OwnOrigins(place).Count != 0 && UseNode(place) is not TypeKoto { Identifier: "Self" } && HirTables.Symbol(UseNode(PathFrom(place)))?.Declaration is not ContractKoto) &&
            !(FormationEnd(place).Parent is FunctionTypeKoto nested && !ReferenceEquals(nested, signature)) &&
            !(signature is PropertyAccessorKoto accessor && ReferenceEquals(RestatedType(Accessor(accessor)), type));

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

    // SPEC 15.3.4: the header of a nested signature declares its good Names (DiscoverOriginNames), an anonymous function's in its scope; a use in a Function Type
    // finds them in its header (OriginTargetOf).
    private void DeclareNestedHeader(Koto signature)
    {
        if (HeaderOf(signature) is not { } header)
        {
            return;
        }

        var scope = signature is FunctionKoto ? this.scopes[signature] : this.ConstraintScope(signature);
        var names = this.DiscoverOriginNames(signature, [], scope);
        for (var i = 0; signature is FunctionKoto && i < names.Count; i++)
        {
            (scope.Origins ??= new(StringComparer.Ordinal)).TryAdd(names[i], this.HeaderOrigin(signature, HeaderName(header, names[i])!));
        }
    }

    private void BindOriginHeader(Koto signature, BindingScope scope)
    {
        foreach (var entry in HeaderOf(signature)?.Items ?? [])
        {
            _ = this.WrittenOrigin(entry, scope);
        }
    }

    // SPEC 15.3.4: whether two inputs of a Function Type have one Name: one Error at the first Name that repeats another. A lookup finds the first (InputNamed).
    private bool RepeatsInputName(FunctionTypeKoto signature)
    {
        for (var i = 1; i < (signature.InputNames?.Length ?? 0); i++)
        {
            if (signature.InputNames![i] is { Name: { } name } repeated && InputNamed(signature, name) is var first && first < i)
            {
                this.Record(signature, BindingRequirement.Duplicate, [new(ProblemFactKind.Related, this.FactSite(InputType(signature, first)!), 0), LocatedFact(signature, repeated.Span)]);
                return true;
            }
        }

        return false;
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
                    this.JudgeHeaderName(name);
                }
            }
        }
    }

    // The uses of a header's good Name in a part of its declaration, or null where the parser refused some of the part, which may hold any (OriginUseWalk). A
    // parameter of a nested signature and an inner local may have the Name too (SPEC 15.3.4), so what the Name finds at the use decides. The list is the
    // walk's own, the next question's too.
    private List<Koto>? UsesOf(IdentifierNameKoto name, Koto part)
    {
        var uses = (this.originUseWalk ??= new()).Find(name.IdentifierName, part);
        uses?.RemoveAll(use => this.OriginTargetOf(name.IdentifierName, use, this.ConstraintScope(use)) is not { Kind: OriginTargetKind.Scalar or OriginTargetKind.Duplicate } found ||
            !ReferenceEquals(found.Signature ?? found.Scope!.Owner, name.Parent));
        return uses;
    }

    // One such Name, by the uses of the written Name: a projection of an input, `{p}`, is none, whatever Origin it is. An operand of a meet is no place
    // that an input's Name or an omission says.
    private void JudgeHeaderName(IdentifierNameKoto name)
    {
        var (signature, site) = (name.Parent!, this.FactSite(name));
        var (count, input, use) = (0, -1, (Koto?)null);
        for (var i = 0; i < InputCount(signature); i++)
        {
            if (InputType(signature, i) is not { } type)
            {
                continue;
            }

            if (this.UsesOf(name, type) is not { } uses)
            {
                return;
            }

            if (uses.Count != 0)
            {
                (count, input, use) = (count + uses.Count, i, uses[0].Parent);
            }
        }

        if (count == 0)
        {
            if (ResultType(signature) is not { } result || this.UsesOf(name, result) is { Count: 0 })
            {
                this.Record(name, BindingRequirement.InvalidOrigin, [new(ProblemFactKind.Reason, site, (long)HeaderFault.Unplaced)]);
            }

            return;
        }

        while (use is ParenthesizedKoto)
        {
            use = use.Parent;
        }

        // Braces that are refused have their record, and say nothing of the header (SPEC 23.1.2).
        if (count != 1 || use is not TypeSemanticsKoto place || this.RefusedOrigins(place) || InputType(signature, input) is not { } written || !MayOmit(place, written, signature))
        {
            return;
        }

        var reached = Reaches(written, place);
        if (reached || this.UsesOf(name, signature) is [_])
        {
            var fault = reached ? HeaderFault.Named : HeaderFault.Omitted;
            this.Record(name, BindingRequirement.InvalidOrigin, [new(ProblemFactKind.Reason, site, (long)fault), new(ProblemFactKind.Related, this.FactSite(place), 0), new(ProblemFactKind.Count, site, input)]);
        }
    }
}
