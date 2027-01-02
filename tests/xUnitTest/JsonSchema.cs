// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.Json;
using System.Text.RegularExpressions;

namespace XunitTest;

/// <summary>Validates JSON text against a schema file of the repository (JSON Schema 2020-12), for the keywords that such a file uses. A keyword that
/// this reader does not know fails the schema's load, wherever it stands, so no part of a schema is passed over in silence.</summary>
internal sealed class JsonSchema
{
    private readonly Dictionary<string, Rule> definitions = [];
    private readonly Rule rule;

    /// <summary>Initializes a new instance of the <see cref="JsonSchema"/> class.</summary>
    /// <param name="text">The schema.</param>
    /// <exception cref="NotSupportedException">The schema has a keyword, or a form of one, that is not read here.</exception>
    public JsonSchema(string text)
    {
        using var document = JsonDocument.Parse(text);
        this.rule = this.Compile(document.RootElement.Clone());
    }

    // Adds what a value at a place violates.
    private delegate void Rule(JsonElement value, string at, List<string> errors);

    /// <summary>Validates a JSON text.</summary>
    /// <param name="json">The text.</param>
    /// <returns>The violations, each with its place; empty for a valid text.</returns>
    public IReadOnlyList<string> Errors(string json)
    {
        using var document = JsonDocument.Parse(json);
        var errors = new List<string>();
        this.rule(document.RootElement, "#", errors);
        return errors;
    }

    private static Rule Test(string violation, Func<JsonElement, bool> holds)
        => (value, at, errors) =>
        {
            if (!holds(value))
            {
                errors.Add($"{at}: {violation}: {value.GetRawText()}");
            }
        };

    private static bool IsType(JsonElement value, string type) => type switch
    {
        "object" => value.ValueKind == JsonValueKind.Object,
        "array" => value.ValueKind == JsonValueKind.Array,
        "string" => value.ValueKind == JsonValueKind.String,
        "boolean" => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
        "integer" => value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out _),
        "number" => value.ValueKind == JsonValueKind.Number,
        _ => throw new NotSupportedException($"The type '{type}' is not read here."),
    };

    // A keyword constrains the values of its own kind and passes any other, which "type" refuses.
    private Rule Compile(JsonElement schema)
    {
        var rules = new List<Rule>();
        foreach (var (name, value) in schema.EnumerateObject().Select(static x => (x.Name, x.Value)))
        {
            switch (name)
            {
                case "$schema" or "$id" or "title" or "description":
                    break;
                case "$defs":
                    foreach (var definition in value.EnumerateObject())
                    {
                        this.definitions.Add("#/$defs/" + definition.Name, this.Compile(definition.Value));
                    }

                    break;
                case "$ref":
                    var target = value.GetString()!;
                    rules.Add((x, at, errors) => this.definitions[target](x, at, errors)); // A definition may name one that stands behind it.
                    break;
                case "type":
                    var type = value.GetString()!;
                    _ = IsType(value, type);
                    rules.Add(Test(type, x => IsType(x, type)));
                    break;
                case "const":
                    rules.Add(Test(value.GetRawText(), x => JsonElement.DeepEquals(x, value)));
                    break;
                case "enum":
                    rules.Add(Test(value.GetRawText(), x => value.EnumerateArray().Any(y => JsonElement.DeepEquals(x, y))));
                    break;
                case "minimum":
                    rules.Add(Test("at least " + value.GetInt64(), x => x.ValueKind != JsonValueKind.Number || x.GetDouble() >= value.GetInt64()));
                    break;
                case "pattern":
                    var pattern = new Regex(value.GetString()!, RegexOptions.CultureInvariant);
                    rules.Add(Test(value.GetRawText(), x => x.ValueKind != JsonValueKind.String || pattern.IsMatch(x.GetString()!)));
                    break;
                case "minItems":
                    rules.Add(Test("items, at least " + value.GetInt32(), x => x.ValueKind != JsonValueKind.Array || x.GetArrayLength() >= value.GetInt32()));
                    break;
                case "maxItems":
                    rules.Add(Test("items, at most " + value.GetInt32(), x => x.ValueKind != JsonValueKind.Array || x.GetArrayLength() <= value.GetInt32()));
                    break;
                case "items":
                    var item = this.Compile(value);
                    rules.Add((x, at, errors) =>
                    {
                        for (var i = 0; x.ValueKind == JsonValueKind.Array && i < x.GetArrayLength(); i++)
                        {
                            item(x[i], $"{at}/{i}", errors);
                        }
                    });
                    break;
                case "required":
                    foreach (var member in value.EnumerateArray().Select(static x => x.GetString()!))
                    {
                        rules.Add(Test("requires " + member, x => x.ValueKind != JsonValueKind.Object || x.TryGetProperty(member, out _)));
                    }

                    break;
                case "properties":
                    foreach (var property in value.EnumerateObject())
                    {
                        var (member, part) = (property.Name, this.Compile(property.Value));
                        rules.Add((x, at, errors) =>
                        {
                            if (x.ValueKind == JsonValueKind.Object && x.TryGetProperty(member, out var y))
                            {
                                part(y, $"{at}/{member}", errors);
                            }
                        });
                    }

                    break;
                case "additionalProperties" when value.ValueKind == JsonValueKind.False:
                    var known = schema.GetProperty("properties").EnumerateObject().Select(static x => x.Name).ToHashSet();
                    rules.Add(Test("no member but " + string.Join(", ", known), x => x.ValueKind != JsonValueKind.Object || x.EnumerateObject().All(y => known.Contains(y.Name))));
                    break;
                case "not":
                    var refused = this.Compile(value);
                    rules.Add(Test("not " + value.GetRawText(), x => !Holds(refused, x)));
                    break;
                case "if":
                    var (condition, then, otherwise) = (this.Compile(value), this.Compile(schema.GetProperty("then")), this.Compile(schema.GetProperty("else")));
                    rules.Add((x, at, errors) => (Holds(condition, x) ? then : otherwise)(x, at, errors));
                    break;
                case "then" or "else" when schema.TryGetProperty("if", out _):
                    break;
                default:
                    throw new NotSupportedException($"The keyword '{name}' of the schema is not read here: {value.GetRawText()}");
            }
        }

        return (value, at, errors) => rules.ForEach(x => x(value, at, errors));

        static bool Holds(Rule rule, JsonElement value)
        {
            var errors = new List<string>();
            rule(value, string.Empty, errors);
            return errors.Count == 0;
        }
    }
}
