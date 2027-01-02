// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.Json;
using System.Text.Json.Serialization;
using Kimi.Checking;
using Kimi.Csp;
using Kimi.Diagnostics;

#pragma warning disable SA1402 // The arguments and the place among them are one unit.

namespace Kimi.Mcp;

/// <summary>A place that is asked about, named as an edit of <c>try</c> names its place.</summary>
/// <param name="Document">The source, named from the project's folder.</param>
/// <param name="Declaration">The name of a declaration.</param>
/// <param name="Part">The part of it.</param>
/// <param name="Quote">A text in the source or the part.</param>
/// <param name="Module">In place of all these the library or a dependency, by its reference name.</param>
internal sealed record LookPlace(string? Document = null, string? Declaration = null, string? Part = null, string? Quote = null, string? Module = null)
{
    /// <summary>The parts that have a text of their own.</summary>
    public static readonly string[] Parts = WrittenEdit.Parts[..((int)DeclarationPart.Body + 1)];

    /// <summary>Gets the part, by default the whole.</summary>
    [JsonIgnore]
    public DeclarationPart PartOf => this.Part is null ? DeclarationPart.Whole : (DeclarationPart)Array.IndexOf(WrittenEdit.Parts, this.Part);

    /// <summary>Gets a value indicating whether its own words name the library, which is there without a project: as the module, by a document of it, or by a name that begins with the
    /// library's.</summary>
    [JsonIgnore]
    public bool IsOfLibrary => this.Module == WrittenProject.Library ||
        (this.Document is { } source ? source.StartsWith(SourceIdentity.BuiltInPrefix, StringComparison.Ordinal) : this.Declaration is { } name && WrittenModule.FirstOf(name) == WrittenProject.Library);

    /// <summary>Reads a place.</summary>
    /// <param name="given">The argument.</param>
    /// <returns>The place.</returns>
    /// <exception cref="TryException">It has a member or a combination of members that no place has.</exception>
    public static LookPlace Read(ToolArgument given)
    {
        var read = new LookPlace();
        foreach (var member in given.Value.ValueKind == JsonValueKind.Object ? given.Value.EnumerateObject() : throw given.Bad("an object, such as {\"declaration\":\"Type.member\"} or {\"document\":\"main.kimi\"}"))
        {
            var text = member.Value.ValueKind == JsonValueKind.String && member.Value.GetString() is { Length: > 0 } some ? some : null;
            read = member.Name switch
            {
                "document" or "declaration" or "part" or "quote" or "module" when text is null => throw given.Bad($"in \"{member.Name}\" a text that is not empty"),
                "document" => read with { Document = text },
                "declaration" => read with { Declaration = text },
                "part" => Parts.Contains(text) ? read with { Part = text } : throw given.Bad($"in \"part\" one of {string.Join(", ", Parts)}: the others are places between lines"),
                "quote" => read with { Quote = text },
                "module" => read with { Module = text },
                var name => throw TryException.Refuse(RefusalReason.UnknownArgument, given.Name, $"A place has no member \"{DiagnosticText.Bound(name).Text}\"; it has document, declaration, part, quote and module."),
            };
        }

        return read switch
        {
            { Module: not null } when read != new LookPlace(Module: read.Module) => throw given.Bad("\"module\" alone; a declaration of it has its name first, as in {\"declaration\":\"Kimi.Array\"}"),
            { Document: null, Declaration: null, Module: null } => throw given.Bad("\"document\", \"declaration\" or \"module\"; without \"place\" the whole project is looked at"),
            { Declaration: null, Part: not null } => throw given.Bad("\"declaration\" beside \"part\", which is a part of it"),
            _ => read,
        };
    }
}

/// <summary>The arguments of <c>look</c>, which are also how an answer names the request that goes on; <c>look.input.schema.json</c> describes them.</summary>
internal sealed record LookArguments(string? Project = null, string? Target = null, bool? Debug = null, string? At = null, LookPlace? Place = null, string? Want = null, string? Name = null, string? Detail = null, string? Section = null, string? Start = null)
    : ToolRequest(LookTool.Name)
{
    public const string Outline = "outline";

    public const string Text = "text";

    public const string Guide = "guide";

    public const string Tests = "tests";

    public const string Minimal = "minimal";

    public const string Full = "full";

    /// <summary>What can be asked for.</summary>
    public static readonly string[] Wants = [Outline, Text, Guide, Tests];

    /// <summary>The words of <see cref="OutlineDetail"/>, in its order.</summary>
    public static readonly string[] Details = [Minimal, "normal", Full];

    /// <summary>Gets how much an outline tells.</summary>
    [JsonIgnore]
    public OutlineDetail DetailOf => this.Detail is null ? OutlineDetail.Normal : (OutlineDetail)Array.IndexOf(Details, this.Detail);

    /// <summary>Reads the arguments of a call.</summary>
    /// <param name="arguments">The object, or nothing.</param>
    /// <returns>The arguments.</returns>
    /// <exception cref="TryException">One is unknown, has no value that it can have or does not go with another one.</exception>
    public static LookArguments Read(JsonElement arguments)
    {
        var read = new LookArguments();
        foreach (var given in arguments.ValueKind == JsonValueKind.Undefined ? default : arguments.EnumerateObject())
        {
            var argument = new ToolArgument(given.Name, given.Value);
            read = argument.Name switch
            {
                "project" => read with { Project = argument.Text },
                "target" => read with { Target = argument.Text },
                "debug" => read with { Debug = argument.Flag },
                "at" => read with { At = argument.State },
                "place" => read with { Place = LookPlace.Read(argument) },
                "want" => read with { Want = OneOf(Wants) },
                "name" => read with { Name = argument.Text.Length != 0 ? argument.Text : throw argument.Bad("a part of a Name, or of a test's full name") },
                "detail" => read with { Detail = OneOf(Details) },
                "section" => read with { Section = argument.Text },
                "start" => read with { Start = argument.Start },
                var name => throw TryException.Refuse(RefusalReason.UnknownArgument, name, $"look has no argument \"{DiagnosticText.Bound(name).Text}\"; it has project, target, debug, at, place, want, name, detail, section and start."),
            };

            string OneOf(string[] words) => words.Contains(argument.Text) ? argument.Text : throw argument.Bad($"one of {string.Join(", ", words)}");
        }

        return read switch
        {
            { Want: Tests } when read is not { Place: null, Detail: null, Section: null } => throw Bad(read.Place is not null ? "place" : read.Detail is not null ? "detail" : "section", "The list of tests is of the whole project: narrow it with \"name\"."),
            { Want: Guide } or { Want: null, Section: not null } when read is { Place: null, Name: null, Detail: null } => read with { Want = Guide },
            { Want: Guide } or { Section: not null } => throw Bad(read.Want is not (null or Guide) ? "section" : read.Place is not null ? "place" : read.Name is not null ? "name" : "detail", "The guide is of no project: \"section\" goes with \"want\":\"guide\", and both without \"place\", \"name\" and \"detail\"."),
            { Start: not null, At: null, Place: not { IsOfLibrary: true } } => throw Bad("start", "\"start\" goes on in an earlier answer, so it needs that answer's state in \"at\"."),
            { Want: Tests } => read,
            { Want: Text, Place: null or { Module: not null } } => throw Bad("want", "A text is that of a document, a declaration or a quotation: name it in \"place\"."),
            { Want: Outline, Place: { Part: not null } or { Quote: not null } } => throw Bad("want", "An outline is of the project, a module, a document or a whole declaration: leave out \"part\" and \"quote\", or ask for the text."),
            { Name: not null, Want: Text } or { Name: not null, Place: { Part: not null } or { Quote: not null } } => throw Bad("name", "\"name\" looks for declarations, in the project, a module, a document or a whole declaration: leave out \"want\", \"part\" and \"quote\"."),
            { Name: not null } => read with { Want = Outline },
            { Place: { Part: not null } or { Quote: not null } } => read with { Want = Text },
            _ => read,
        };

        static TryException Bad(string argument, string message) => TryException.Refuse(RefusalReason.BadArgument, argument, message);
    }
}
