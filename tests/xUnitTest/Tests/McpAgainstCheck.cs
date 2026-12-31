// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.Json;
using Xunit;

namespace XunitTest;

/// <summary>Holds an answer of <c>try</c> against the document that <c>kimi check --Format json</c> writes for the same project and target.</summary>
internal static class McpAgainstCheck
{
    /// <summary>Checks that both say the same of the Product: the verdict and every record with all of its parts, in their order.</summary>
    /// <param name="answer">The whole answer.</param>
    /// <param name="document">The document of one project.</param>
    /// <returns>The document's unit.</returns>
    public static JsonElement AssertSame(JsonElement answer, JsonElement document)
    {
        var unit = Assert.Single(document.GetProperty("units").EnumerateArray());
        var folder = Path.GetDirectoryName(unit.GetProperty("unit").GetProperty("project").GetString())!;
        var sources = unit.GetProperty("sources").EnumerateArray().Select(static x => x.GetProperty("path").GetString()!).ToArray();
        var product = answer.GetProperty("units").EnumerateArray().Single(static x => x.GetProperty("mode").GetString() == "Product");
        Assert.Equal(unit.GetProperty("unit").GetProperty("project").GetString(), answer.GetProperty("project").GetString());
        Assert.Equal((unit.GetProperty("outcome").GetString(), unit.GetProperty("accepted").GetBoolean()), (product.GetProperty("outcome").GetString(), product.GetProperty("accepted").GetBoolean()));
        Assert.Equal(
            unit.GetProperty("diagnostics").EnumerateArray().Select(OfCheck),
            answer.GetProperty("diagnostics").GetProperty("items").EnumerateArray().Where(static x => x.GetProperty("units").EnumerateArray().Any(static y => y.GetString() == "Product")).Select(OfTry));
        return unit;

        string OfCheck(JsonElement x)
        {
            var display = Part(x, "display");
            return Said(
                x,
                At(x, display),
                display.ValueKind == JsonValueKind.Undefined ? "-" : Raw(display, "excerpt"),
                string.Join('|', Each(x, "related").Select(y => $"{Text(y, "role")} {At(y, y)} {Text(y, "label")}")),
                y => At(y, y));

            string At(JsonElement place, JsonElement ranged)
            {
                var source = place.GetProperty("source").GetInt32();
                return source < 0 ? "-" : Path.GetFullPath(sources[source]) + (Part(ranged, "range") is { ValueKind: JsonValueKind.Object } range ? $":{End(range, "start")}-{End(range, "end")}" : string.Empty);
            }

            static string End(JsonElement range, string end) => $"{range.GetProperty(end).GetProperty("line").GetInt32() + 1}:{range.GetProperty(end).GetProperty("character").GetInt32() + 1}";
        }

        string OfTry(JsonElement x)
        {
            return Said(x, At(x), Raw(x, "excerpt"), string.Join('|', Each(x, "related").Select(y => $"{Text(y, "role")} {At(y)} {Text(y, "label")}")), At);

            string At(JsonElement place) => Part(place, "at") is not { ValueKind: JsonValueKind.Object } at ? "-" :
                Path.GetFullPath(at.GetProperty("file").GetString()!.StartsWith("compiler:", StringComparison.Ordinal) ? at.GetProperty("file").GetString()! : Path.Combine(folder, at.GetProperty("file").GetString()!)) +
                (at.TryGetProperty("line", out var line) ? $":{line}:{at.GetProperty("character")}-{at.GetProperty("endLine")}:{at.GetProperty("endCharacter")}" : string.Empty);
        }

        static string Said(JsonElement x, string at, string excerpt, string related, Func<JsonElement, string> edited)
            => string.Join('\n', [Text(x, "code"), Text(x, "severity"), Text(x, "category"), Text(x, "message"), Text(x, "label"), Text(x, "note"), at, excerpt, related, Raw(x, "reason"), Raw(x, "omissions"),
                .. Each(x, "repairs").Select(y => $"{Text(y, "kind")} {Text(y, "title")} {Raw(y, "facts")} {Raw(y, "verified")} {Raw(y, "required")} {string.Join('|', Each(y, "edits").Select(z => $"{edited(z)} {Text(z, "text")} {Text(z, "replaced")}"))}")]);

        static JsonElement Part(JsonElement x, string name) => x.ValueKind == JsonValueKind.Object && x.TryGetProperty(name, out var part) ? part : default;
        static IEnumerable<JsonElement> Each(JsonElement x, string name) => x.TryGetProperty(name, out var part) ? part.EnumerateArray() : [];
        static string? Text(JsonElement x, string name) => x.TryGetProperty(name, out var part) ? part.GetString() : null;

        // An empty excerpt is left out or not; escapes are written one way.
        static string Raw(JsonElement x, string name) => x.TryGetProperty(name, out var part) && part.GetArrayLength() != 0 ? JsonSerializer.Serialize(part) : "-";
    }

    /// <summary>Checks that the files that an answer lists are those that the document's check read, with their hashes.</summary>
    /// <param name="answer">The answer that begins at the files.</param>
    /// <param name="unit">The document's unit.</param>
    public static void AssertSameFiles(JsonElement answer, JsonElement unit)
    {
        var folder = Path.GetDirectoryName(unit.GetProperty("unit").GetProperty("project").GetString())!;
        Assert.Equal(
            unit.GetProperty("inputs").EnumerateArray().Select(static x => (Path.GetFullPath(x.GetProperty("path").GetString()!), x.GetProperty("sha256").GetString())),
            answer.GetProperty("files").GetProperty("items").EnumerateArray().Where(static x => x.GetProperty("units").EnumerateArray().Any(static y => y.GetString() == "Product"))
                .Select(x => (Path.GetFullPath(x.GetProperty("file").GetString()!, folder), x.GetProperty("sha256").GetString())));
    }
}
