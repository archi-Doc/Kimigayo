// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// The Origin header of a callable signature (SPEC 15.3.4): `func f {origin a} (..)`, a constructor's, a requirement's, an accessor's, and a nested one's, an anonymous
// function's and a Function Type's.
// - Responsibility: its Names are the Origins that the signature declares (IntroduceHeader, PrepareOriginDeclarations' step; DeclareHeader), are bound as a
//   declared Name of a Type is (BindOriginHeader), and are Errors where the signature says the same without them (JudgeOriginHeaders). A Function Type's inputs have
//   different Names (RepeatsInputName).
// - Inputs: the written header (HeaderOf); the signatures of the pass that have one (headers); the written uses (OriginUseWalk) that find
//   the header's Name (OriginTargetOf).
// - Outputs: each Name's Origin, a slot of the signature's schema (BindSchemas) or, in a nested signature, a per-call Origin at no input (HeaderOrigin), or its record.
// - Prohibitions: no second place that declares, and no reading of a bound Origin for the superfluous rule, which is about what is written: a
//   clause may make two Origins one where the text names one of them once.
public sealed partial class Binding
{
    // The header in judgment (JudgeHeader): the uses of each good Name.
    private readonly Dictionary<string, HeaderUses> headerUses = new(StringComparer.Ordinal);

    // The signatures of the pass that write a header (PrepareOriginDeclarations).
    private readonly List<Koto> headers = [];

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

    // Why a Name that a signature declares is an Error (InvalidOriginBinding_Kd's Reason fact, HeaderFact, ReportHeaderName).
    private enum HeaderFault : byte
    {
        Unplaced, // It stands in no input and not in the result.
        Named, // It stands once in the inputs, where the input's Name says it.
        Omitted, // It stands there and nowhere else, where an omission says the same.
        Inherited, // The signature is a specialization's or an override's, which declares none (SPEC 8.13.2).
        Misplaced, // It stands in the braces of an input or the result.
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

    // The Reason of a Name that `signature` may not declare there, null for a Function Type's outside every callable's: a specialization or an override declares none, wherever it stands.
    private ProblemFact HeaderFact(IdentifierNameKoto name, Koto? signature, HeaderFault fault)
        => new(ProblemFactKind.Reason, this.FactSite(name), (long)(signature is FunctionKoto { InheritsContract: true } ? HeaderFault.Inherited : fault));

    // The signature declares the Names of its header, each once: a second is its own Error, and references bind to the first. The header of a
    // specialization or an override declares none.
    private void IntroduceHeader(OriginEntries header, Koto signature)
    {
        foreach (var entry in header.Items)
        {
            var name = (IdentifierNameKoto)entry.Value;
            if (signature is FunctionKoto { InheritsContract: true })
            {
                this.Record(name, BindingRequirement.InvalidOrigin, [this.HeaderFact(name, signature, HeaderFault.Inherited)]);
                this.MakeKnown(name, signature);
            }
            else if (HeaderName(header, name.IdentifierName) is { } first && !ReferenceEquals(first, name))
            {
                this.RecordReusedName(name, (first, null, 1));
            }
        }
    }

    // SPEC 15.3.4: `signature` declares the good Names of its header; one that is bound already (HiddenBy) is an Error and declares nothing. A named callable's are the
    // slots of its schema, in `names`, its own list, kept across passes; an anonymous function's stand in its scope; a use in a Function Type finds them in its header
    // (OriginTargetOf).
    private void DeclareHeader(OriginEntries header, Koto signature, BindingScope scope, OriginNameList? names)
    {
        names?.Clear();
        names?.Places.Clear();
        foreach (var entry in signature is FunctionKoto { InheritsContract: true } ? [] : header.Items)
        {
            var name = (IdentifierNameKoto)entry.Value;
            if (!ReferenceEquals(HeaderName(header, name.IdentifierName), name))
            {
                continue;
            }

            if (this.HiddenBy(name.IdentifierName, signature, scope) is { } hidden)
            {
                this.RecordReusedName(name, hidden);
                if (signature is not FunctionTypeKoto)
                {
                    this.MakeKnown(name, signature); // A Function Type is no scope: a use in it finds the Name in its header (OriginTargetOf).
                }
            }
            else if (names is not null)
            {
                names.Add(name.IdentifierName, name.Span);
            }
            else if (signature is FunctionKoto)
            {
                (scope.Origins ??= new(StringComparer.Ordinal)).TryAdd(name.IdentifierName, this.HeaderOrigin(signature, name));
            }
        }

        if (signature is FunctionKoto { IsAnonymous: false } function)
        {
            function.SetOrigins(names);
        }
        else if (signature is PropertyAccessorKoto accessor)
        {
            accessor.Origins = names!;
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
        foreach (var signature in this.headers)
        {
            this.JudgeHeader(signature, HeaderOf(signature)!);
        }
    }

    // The good Names of one header, by the uses of the written Names, which one walk of a part counts for all of them (CountUses): a projection of an input,
    // `{p}`, is none, whatever Origin it is. An operand of a meet is no place that an input's Name or an omission says.
    private void JudgeHeader(Koto signature, OriginEntries header)
    {
        this.headerUses.Clear();
        foreach (var entry in header.Items)
        {
            if (entry.Value is IdentifierNameKoto name && this.RefusalOf(name) is null)
            {
                this.headerUses.Add(name.IdentifierName, default);
            }
        }

        for (var i = 0; i < InputCount(signature); i++)
        {
            if (InputType(signature, i) is { } type && !this.CountUses(signature, type, i))
            {
                return;
            }
        }

        var (read, whole) = (ResultType(signature) is not { } result || this.CountUses(signature, result), (bool?)null);
        foreach (var entry in header.Items)
        {
            if (entry.Value is not IdentifierNameKoto name || this.RefusalOf(name) is not null || !this.headerUses.TryGetValue(name.IdentifierName, out var uses))
            {
                continue;
            }

            var (site, use) = (this.FactSite(name), uses.Around);
            if (read && uses is { Inputs: 0, Result: 0 })
            {
                this.Record(name, BindingRequirement.InvalidOrigin, [new(ProblemFactKind.Reason, site, (long)HeaderFault.Unplaced)]);
            }

            while (use is ParenthesizedKoto)
            {
                use = use.Parent;
            }

            // Braces that are refused have their record, and say nothing of the header (SPEC 23.1.2).
            if (uses.Inputs != 1 || use is not TypeSemanticsKoto place || this.RefusedOrigins(place) || InputType(signature, uses.Input) is not { } written || !MayOmit(place, written, signature))
            {
                continue;
            }

            var reached = Reaches(written, place);
            if (reached || ((whole ??= this.CountUses(signature, signature)) && this.headerUses[name.IdentifierName].All == 1))
            {
                var fault = reached ? HeaderFault.Named : HeaderFault.Omitted;
                this.Record(name, BindingRequirement.InvalidOrigin, [new(ProblemFactKind.Reason, site, (long)fault), new(ProblemFactKind.Related, this.FactSite(place), 0), new(ProblemFactKind.Count, site, uses.Input)]);
            }
        }
    }

    // Counts the uses of the header's Names in a part of its declaration: its input `input`, else its result or all of it. False where the parser refused some
    // of the part, which may hold any (OriginUseWalk).
    private bool CountUses(Koto signature, Koto part, int input = -1)
    {
        var uses = (this.originUseWalk ??= new()).Find(null, part);
        for (var i = 0; i < (uses?.Count ?? 0); i++)
        {
            var name = OriginParts(uses![i], out _, out _, out _)!;
            if (this.headerUses.TryGetValue(name, out var counted) && this.FindsHeader(name, uses[i], signature))
            {
                this.headerUses[name] = input >= 0 ? counted with { Inputs = counted.Inputs + 1, Input = input, Around = uses[i].Parent }
                    : ReferenceEquals(part, signature) ? counted with { All = counted.All + 1 } : counted with { Result = counted.Result + 1 };
            }
        }

        return uses is not null;
    }

    // Whether a written Name finds the one in the header of `signature`. A parameter of a nested signature and an inner local may have the Name too (SPEC
    // 15.3.4), so what it finds at the use decides.
    private bool FindsHeader(string name, Koto use, Koto signature)
        => this.OriginTargetOf(name, use, this.ConstraintScope(use)) is { Kind: OriginTargetKind.Scalar or OriginTargetKind.Duplicate } found &&
            ReferenceEquals(found.Signature ?? found.Scope!.Owner, signature);

    // The uses of a header's Name (CountUses): those in the inputs, with the last input that has one and what stands around it there, in the result, and in the
    // whole declaration, which is read where a judgment asks for it.
    private readonly record struct HeaderUses(int Inputs, int Input, Koto? Around, int Result, int All);
}
