// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    private readonly HashSet<PatternLiteral> dictionaryLiteralKeys = new();

    private BoundType? BindDictionaryLiteral(DictionaryLiteralKoto literal, BindingScope scope, BoundType? expected)
    {
        if (expected is null && this.WaitsAsWhole(literal, scope))
        {
            return null; // SPEC 4.3.1 Places: a whole at a classified position waits, its keys and values bound on their own.
        }

        // SPEC 4.3.1, 15.3.6 (PLAN G1379, B's ruling 1): an expected Dictionary Type states the key and value places' fixed Origins
        // (StatedPlaceType), as an array literal's expected element Type does; an independent literal's Types state none. Without a
        // Dictionary expectation the literal is a whole's root, whose key and value places form its Dictionary Type (RootType, 12.4.3).
        var stated = expected is { Kind: BoundTypeKind.Dictionary, Components.Count: 2 } ? expected : null;
        if ((stated ?? this.RootType(literal, scope)) is not { } place)
        {
            return null;
        }

        expected = place;

        // The parts' common Type at each place of a stated Type; an own literal's is its root's, at which each part is bound.
        BoundType? key = null;
        BoundType? value = null;
        var complete = true;
        var adapted = this.RentTypes(2 * literal.Entries.Count);
        for (var i = 0; i < literal.Entries.Count; i++)
        {
            var entry = literal.Entries[i];
            var actualKey = this.RequireAtPosition(entry.Key, scope, expected.Components[0]);
            var actualValue = this.RequireAtPosition(entry.Value, scope, expected.Components[1]);
            if (actualKey is null || actualValue is null || HirTables.State(entry.Key) == BindingState.Invalid || HirTables.State(entry.Value) == BindingState.Invalid)
            {
                complete = false;
                continue;
            }

            // SPEC 4.3.1 Places (PLAN G1379): each part fitted its place's Type above; the literal's Type takes the parts' common Type, whose
            // failure is the part's record.
            if (stated is not null && !ReferenceEquals(actualKey, BoundType.Never))
            {
                adapted[2 * i] = actualKey;
                key = key is null ? actualKey : this.PlaceCommonType(key, actualKey, this.ChildOf(PlaceAt(literal), 1), out var failure) ?? this.FailMismatch(entry.Key, entry.Key, actualKey, key, failure);
                complete &= key is not null;
            }

            if (stated is not null && !ReferenceEquals(actualValue, BoundType.Never))
            {
                adapted[(2 * i) + 1] = actualValue;
                value = value is null ? actualValue : this.PlaceCommonType(value, actualValue, this.ChildOf(PlaceAt(literal), 2), out var failure) ?? this.FailMismatch(entry.Value, entry.Value, actualValue, value, failure);
                complete &= value is not null;
            }
        }

        // Check only the syntax required by SPEC 12.4.3, after all children have
        // bound so nested literals can reuse this scratch set without interference.
        this.dictionaryLiteralKeys.Clear();
        for (var i = 0; i < literal.Entries.Count; i++)
        {
            var syntax = literal.Entries[i].Key;
            if (HirTables.TypeOf(syntax) is { } actual && this.TryDictionaryLiteralKey(syntax, actual, scope, out var constant) && !this.dictionaryLiteralKeys.Add(constant))
            {
                this.Record(syntax, BindingRequirement.DuplicateDictionaryKey, []);
                complete = false;
            }
        }

        this.dictionaryLiteralKeys.Clear();
        FormedTypeRows.Add(literal, this.formingBody); // SPEC 12.4: the literal forms its Dictionary Type from its entries (PLAN G1278's open line: at an expected Type too).
        if (stated is not null)
        {
            key = key is null ? null : this.StatedPlaceType(key, stated.Components[0]);
            value = value is null ? null : this.StatedPlaceType(value, stated.Components[1]);
            for (var i = 0; i < 2 * literal.Entries.Count; i++)
            {
                var part = LiteralPart(literal, i, out _);
                if (adapted[i] is { } actual && (i % 2 == 0 ? key : value) is { } type && !this.FitsValueAt(actual, type, part, out var failure))
                {
                    complete = this.FailMismatch(part, part, actual, type, failure) is not null; // As an array literal's elements at an expected Type.
                }
            }
        }

        this.typeScratch.Return(adapted, clearArray: true);

        if (!complete)
        {
            return this.CompleteUntyped(literal);
        }

        var formed = this.types.Intern(BoundTypeKind.Dictionary, expected.Symbol, SemanticsKind.Owner, [key ?? expected.Components[0], value ?? expected.Components[1]]);
        this.FormOwnClauses(formed, literal, stated: true); // SPEC 4.9.1, 15.6.1: the literal, which forms the Type, owes the conditions of `K is Equatable`, as a construction does.
        return Complete(literal, this.EndPlace(literal, formed)!);
    }

    private bool TryDictionaryLiteralKey(Koto syntax, BoundType type, BindingScope scope, out PatternLiteral literal)
    {
        syntax = KotoHelper.UnwrapParentheses(syntax);
        if (ReferenceEquals(type, BoundType.Unit) && syntax is UnitLiteralKoto or TupleLiteralKoto { Elements.Count: 0 })
        {
            literal = default;
            return true;
        }

        if (syntax is UnaryKoto { Akind: KotoKind.PrefixPlus, Operand: NumberLiteralKoto number })
        {
            syntax = number;
        }

        return this.TryPatternLiteral(syntax, type, scope, out literal);
    }
}
