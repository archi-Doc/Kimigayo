// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Kimi.Mcp;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, UseStringEnumConverter = true)]
[JsonSerializable(typeof(TryAnswer))]
[JsonSerializable(typeof(ProposalsAnswer))]
[JsonSerializable(typeof(GuideAnswer))]
[JsonSerializable(typeof(LookAnswer))]
[JsonSerializable(typeof(ApplyAnswer))]
[JsonSerializable(typeof(RunAnswer))]
[JsonSerializable(typeof(TryFailure))]
[JsonSerializable(typeof(ToolRequest))]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(JsonElement))]
internal sealed partial class McpJsonContext : JsonSerializerContext
{
    /// <summary>Gets the context that escapes only what JSON asks for: an answer goes to a program, not into a page, and its size counts.</summary>
    public static McpJsonContext Plain => field ??= new(new(Default.Options) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
}
