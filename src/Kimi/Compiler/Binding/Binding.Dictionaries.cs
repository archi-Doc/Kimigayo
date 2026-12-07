// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    private readonly HashSet<PatternLiteral> dictionaryLiteralKeys = new();

    private BoundType? BindDictionaryLiteral(DictionaryLiteralKoto literal, BindingScope scope, BoundType? expected)
    {
        // SPEC 4.3.1, 15.3.6 (PLAN G1379, B's ruling 1): an expected Dictionary Type states the key and value places' fixed Origins
        // (StatedPlaceType), as an array literal's expected element Type does; an independent literal's Types state none.
        var stated = expected is { Kind: BoundTypeKind.Dictionary, Components.Count: 2 } ? expected : null;
        if ((stated ?? this.IndependentDictionaryType(literal, scope)) is not { } place)
        {
            return null;
        }

        expected = place;

        BoundType? key = null;
        BoundType? value = null;
        var complete = true;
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
            if (!ReferenceEquals(actualKey, BoundType.Never))
            {
                key = key is null ? actualKey : this.PlaceCommonType(key, actualKey, literal, out var failure) ?? this.FailMismatch(entry.Key, entry.Key, actualKey, key, failure);
                complete &= key is not null;
            }

            if (!ReferenceEquals(actualValue, BoundType.Never))
            {
                value = value is null ? actualValue : this.PlaceCommonType(value, actualValue, literal, out var failure) ?? this.FailMismatch(entry.Value, entry.Value, actualValue, value, failure);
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
                this.Fail(syntax, BindingFailure.DuplicateDictionaryKey);
                complete = false;
            }
        }

        this.dictionaryLiteralKeys.Clear();
        FormedTypeRows.Add(literal, this.formingBody); // SPEC 12.4: the literal forms its Dictionary Type from its entries (PLAN G1278's open line: at an expected Type too).
        if (stated is not null)
        {
            key = key is null ? null : this.StatedPlaceType(key, stated.Components[0]);
            value = value is null ? null : this.StatedPlaceType(value, stated.Components[1]);
        }

        return Complete(literal, complete ? this.types.Intern(BoundTypeKind.Dictionary, expected.Symbol, SemanticsKind.Owner, [key ?? expected.Components[0], value ?? expected.Components[1]]) : null);
    }

    // SPEC 4.3, 12.4.3: without a Dictionary expectation, the key and value Types its entries establish, as for an array literal's
    // element Type (BindIndependentArrayLiteral); null when the literal waits for its position's Type or fails.
    private BoundType? IndependentDictionaryType(DictionaryLiteralKoto literal, BindingScope scope)
    {
        BoundType? inferredKey = null;
        BoundType? inferredValue = null;
        BoundType? keyDefault = null;
        BoundType? valueDefault = null;
        var collecting = this.collectingElements;
        this.collectingElements = literal;
        var inferred = true;
        for (var i = 0; i < literal.Entries.Count; i++)
        {
            inferred &= this.CollectLiteralElementEvidence(literal.Entries[i].Key, scope, ref inferredKey, ref keyDefault);
            inferred &= this.CollectLiteralElementEvidence(literal.Entries[i].Value, scope, ref inferredValue, ref valueDefault);
        }

        this.collectingElements = collecting;
        if (inferred && (inferredKey is null || inferredValue is null) && this.DecidedLater(literal))
        {
            return Complete(literal, null); // SPEC 14.9.2 step 3, 4.3: a key or value Type only literals supply waits for its position's.
        }

        // Without an established Type, or when a part failed (SPEC 23.1.2: the others are still bound), the waiting parts default.
        for (var i = 0; i < literal.Entries.Count; i++)
        {
            if (!inferred || inferredKey is null)
            {
                this.DefaultWaitingPart(literal.Entries[i].Key, ref keyDefault);
            }

            if (!inferred || inferredValue is null)
            {
                this.DefaultWaitingPart(literal.Entries[i].Value, ref valueDefault);
            }
        }

        if (!inferred)
        {
            return Complete(literal, null);
        }

        inferredKey ??= keyDefault;
        inferredValue ??= valueDefault;
        if (inferredKey is null || inferredValue is null)
        {
            return this.Fail(literal, BindingFailure.MissingType, true);
        }

        var dictionary = this.Library.GetSymbol(KimiDeclarationId.Dictionary);
        return this.types.Intern(BoundTypeKind.Dictionary, dictionary, SemanticsKind.Owner, [inferredKey, inferredValue]);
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
