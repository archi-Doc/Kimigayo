// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Kimi.Checking;
using Kimi.Csp;
using Kimi.Diagnostics;
using static System.FormattableString;

#pragma warning disable SA1402 // The arguments and the edits among them are one unit.

namespace Kimi.Mcp;

/// <summary>A request that an answer hands out: the arguments of a call that goes on.</summary>
/// <param name="Tool">The name of the tool.</param>
[JsonDerivedType(typeof(TryArguments))]
[JsonDerivedType(typeof(LookArguments))]
[JsonDerivedType(typeof(RunArguments))]
internal abstract record ToolRequest([property: JsonIgnore] string Tool);

/// <summary>An argument of a call, and what it can hold.</summary>
/// <param name="Name">Its name.</param>
/// <param name="Value">Its value.</param>
internal readonly record struct ToolArgument(string Name, JsonElement Value)
{
    /// <summary>Gets a text.</summary>
    /// <exception cref="TryException">It is none.</exception>
    public string Text => this.Value.ValueKind == JsonValueKind.String ? this.Value.GetString()! : throw this.Bad("a text");

    /// <summary>Gets a value indicating whether it is true.</summary>
    /// <exception cref="TryException">It is neither.</exception>
    public bool Flag => this.Value.ValueKind switch { JsonValueKind.True => true, JsonValueKind.False => false, _ => throw this.Bad("true or false") };

    /// <summary>Gets the number of a state.</summary>
    /// <exception cref="TryException">It can be none.</exception>
    public string State => TryArguments.IsNumber(this.Text) ? this.Text : throw this.Bad("a number that an answer showed");

    /// <summary>Gets the number of a run.</summary>
    /// <exception cref="TryException">It can be none.</exception>
    public string Execution => Regex.IsMatch(this.Text, "^[0-9a-f]{4}-[1-9][0-9]*$") ? this.Text : throw this.Bad("the number of a run that an answer showed, such as 7c1e-2");

    /// <summary>Gets texts.</summary>
    /// <exception cref="TryException">It is no list of them.</exception>
    public string[] Texts => this.Value.ValueKind == JsonValueKind.Array && this.Value.EnumerateArray().All(static x => x.ValueKind == JsonValueKind.String) ? [.. this.Value.EnumerateArray().Select(static x => x.GetString()!)] : throw this.Bad("a list of texts");

    /// <summary>Gets a place of an answer.</summary>
    /// <exception cref="TryException">It is none.</exception>
    public string Start => AnswerPlace.Read(this.Text) is { } place ? place.ToString() : throw this.Bad("a place that an answer showed, such as diagnostics:41");

    /// <summary>Refuses the argument.</summary>
    /// <param name="wanted">What it needs.</param>
    /// <returns>The exception.</returns>
    public TryException Bad(string wanted) => TryException.Refuse(RefusalReason.BadArgument, this.Name, $"The argument \"{this.Name}\" needs {wanted}.");
}

/// <summary>The arguments of <c>try</c>, which are also how an answer names the request that goes on; <c>try.input.schema.json</c> describes them.</summary>
internal sealed record TryArguments(string? Project = null, string? Target = null, bool? Debug = null, CheckMode? Mode = null, string? Base = null, string? From = null, string? Start = null) : ToolRequest(TryTool.Name)
{
    /// <summary>The most proposals of a call.</summary>
    public const int MaximumProposals = 4;

    /// <summary>Gets the proposals, each with its edits; null for none. A request that goes on names a candidate instead.</summary>
    [JsonIgnore]
    public WrittenEdit[][]? Edits { get; init; }

    /// <summary>Reads the arguments of a call.</summary>
    /// <param name="arguments">The object, or nothing.</param>
    /// <returns>The arguments.</returns>
    /// <exception cref="TryException">One is unknown or has no value that it can have.</exception>
    public static TryArguments Read(JsonElement arguments)
    {
        var read = new TryArguments();
        foreach (var given in arguments.ValueKind == JsonValueKind.Undefined ? default : arguments.EnumerateObject())
        {
            var argument = new ToolArgument(given.Name, given.Value);
            read = argument.Name switch
            {
                "project" => read with { Project = argument.Text },
                "target" => read with { Target = argument.Text },
                "debug" => read with { Debug = argument.Flag },
                "mode" => read with { Mode = argument.Text switch { "Product" => CheckMode.Product, "Test" => CheckMode.Test, _ => throw argument.Bad("Product or Test") } },
                "base" => read with { Base = argument.State },
                "from" => read with { From = argument.State },
                "start" => read with { Start = argument.Start },
                "edits" => read with { Edits = Proposals() },
                var name => throw TryException.Refuse(RefusalReason.UnknownArgument, name, $"try has no argument \"{DiagnosticText.Bound(name).Text}\"; it has project, target, debug, mode, base, from, edits and start."),
            };

            WrittenEdit[][] Proposals()
            {
                var value = argument.Value;
                if (value.ValueKind != JsonValueKind.Array || value.EnumerateArray().Any(static x => x.ValueKind != JsonValueKind.Array || x.GetArrayLength() == 0))
                {
                    throw argument.Bad("a list of proposals, each a list of at least one edit: [[{\"document\":\"main.kimi\",\"quote\":\"…\",\"new\":\"…\"}]]");
                }

                var count = value.GetArrayLength();
                return count is > 0 and <= MaximumProposals ? [.. value.EnumerateArray().Select((x, i) => x.EnumerateArray().Select((y, j) => WrittenEdit.Read(y, EditName(j + 1, count == 1 ? null : i + 1))).ToArray())] :
                    throw argument.Bad(Invariant($"1 to {MaximumProposals} proposals") + ". Edits that belong together stand in one list, [[a,b]]; alternatives, each of which is checked alone, in several, [[a],[b]]");
            }
        }

        return read switch
        {
            { Edits: not null, Base: null } => throw TryException.Refuse(RefusalReason.EditsWithoutBase, "edits", "\"edits\" needs \"base\", the number of the state that you have seen and edit: without it a change that somebody made since would be edited unseen."),
            { Edits: not null, Start: not null } => throw TryException.Refuse(RefusalReason.EditsWithStart, "start", "\"start\" goes on in an earlier answer and never stands with \"edits\": ask for the rest of an answer about edits with the candidate's number as \"base\"."),
            { Start: not null, Base: null } => throw TryException.Refuse(RefusalReason.StartWithoutBase, "start", "\"start\" goes on in an earlier answer, so it needs that answer's \"base\"."),
            _ => read,
        };
    }

    /// <summary>Names an edit as an answer does.</summary>
    /// <param name="edit">Its number in its proposal, counted from 1.</param>
    /// <param name="proposal">The number of the proposal; null for the only one of the call.</param>
    /// <returns>The name.</returns>
    public static string EditName(int edit, int? proposal) => proposal is null ? Invariant($"Edit {edit}") : Invariant($"Edit {edit} of proposal {proposal}");

    /// <summary>Tells whether a text can be a state's number.</summary>
    /// <param name="text">The text.</param>
    /// <returns><see langword="true"/> for 12 to 64 digits of a state's identity.</returns>
    public static bool IsNumber(string text) => text.Length is >= HeldStates.Digits and <= 64 && !text.AsSpan().ContainsAnyExcept("0123456789abcdef");
}

/// <summary>A repair that an answer offers, as a client asks for it: with all that it rests on, in one text such as
/// <c>0570a0227154:x86_64-pc-windows-msvc:false:Product:17:1</c>.</summary>
/// <param name="State">The number of the state.</param>
/// <param name="Target">The target.</param>
/// <param name="Debug">The <c>Debug</c> setting.</param>
/// <param name="Unit">The unit whose result offers it.</param>
/// <param name="Record">The record's number in that result, whatever the answer shows of it, counted from 1.</param>
/// <param name="Repair">The repair's number in the record, counted from 1.</param>
internal sealed record RepairName(string State, string Target, bool Debug, CheckMode Unit, int Record, int Repair)
{
    /// <summary>Reads a repair's name.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The name, or null where the text is not written as an answer writes one.</returns>
    public static RepairName? Read(string text)
        => text.Split(':') is [var state, var target, var debug, var unit, var record, var repair] && TryArguments.IsNumber(state) && Counted(record) is { } x && Counted(repair) is { } y &&
            new RepairName(state, target, debug == "true", unit == "Test" ? CheckMode.Test : CheckMode.Product, x, y) is var read && read.ToString() == text ? read : null;

    /// <inheritdoc/>
    public override string ToString() => Invariant($"{this.State}:{this.Target}:{(this.Debug ? "true" : "false")}:{this.Unit}:{this.Record}:{this.Repair}");

    private static int? Counted(string text) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number > 0 ? number : null;
}

/// <summary>An edit as a client writes it: a document, named from the project's folder, and the one thing that becomes of it, or of a declaration; or a repair.</summary>
internal sealed record WrittenEdit(string? Document = null, string? Quote = null, string? New = null, string? Content = null, string? Create = null, bool Delete = false, string? As = null, RepairName? Repair = null, string? Declaration = null, DeclarationPart? Part = null)
{
    /// <summary>The parts of a declaration as a client and an answer write them, in the order of <see cref="DeclarationPart"/>.</summary>
    public static readonly string[] Parts = Array.ConvertAll(Enum.GetNames<DeclarationPart>(), static x => x.ToLowerInvariant());

    /// <summary>Reads an edit.</summary>
    /// <param name="edit">The object.</param>
    /// <param name="called">How a refusal names it.</param>
    /// <returns>The edit with its document or declaration and the one thing, or with a repair alone.</returns>
    /// <exception cref="TryException">It has a member or a combination of members that no edit has.</exception>
    public static WrittenEdit Read(JsonElement edit, string called)
    {
        var read = new WrittenEdit();
        foreach (var member in edit.ValueKind == JsonValueKind.Object ? edit.EnumerateObject() : throw Bad("must be an object"))
        {
            var (name, value) = (member.Name, member.Value);
            read = name switch
            {
                "document" => read with { Document = Text() },
                "declaration" => read with { Declaration = Text() },
                "part" => read with { Part = Array.IndexOf(Parts, Text()) is >= 0 and var part ? (DeclarationPart)part : throw Bad($"needs in \"part\" one of {string.Join(", ", Parts)}") },
                "quote" => read with { Quote = Text() },
                "new" => read with { New = Text() },
                "content" => read with { Content = Text() },
                "create" => read with { Create = Text() },
                "delete" => value.ValueKind == JsonValueKind.True ? read with { Delete = true } : throw Bad($"has \"delete\":{DiagnosticText.Bound(value.GetRawText()).Text}: send \"delete\":true, or leave it out"),
                "as" => read with { As = TryArguments.IsNumber(Text()) ? value.GetString() : throw Bad("needs in \"as\" the number of a state that an answer showed") },
                "repair" => read with { Repair = RepairName.Read(Text()) ?? throw Bad("needs in \"repair\" the text that an answer gives with a repair, such as 0570a0227154:x86_64-pc-windows-msvc:false:Product:17:1") },
                _ => throw TryException.Refuse(RefusalReason.UnknownArgument, "edits", $"{called} has a member \"{DiagnosticText.Bound(name).Text}\", which try does not know; an edit has document with quote and new, content, create, delete or as; or declaration with new, and where they are wanted part, quote and document; or repair alone."),
            };

            string Text() => value.ValueKind == JsonValueKind.String ? value.GetString()! : throw Bad($"needs a text in \"{name}\"");
        }

        var whole = (read.Content is null ? 0 : 1) + (read.Create is null ? 0 : 1) + (read.Delete ? 1 : 0) + (read.As is null ? 0 : 1);
        return read switch
        {
            { Repair: not null } => read == new WrittenEdit(Repair: read.Repair) ? read : throw Bad("has \"repair\" with another member: a repair holds its document, its places and its texts"),
            { Document: null, Declaration: null } or { Document: "" } => throw Bad("names no \"document\""),
            { Declaration: "" } => throw Bad("has an empty \"declaration\": name one from the outermost on, as in Group.Type.member"),
            { Declaration: null, Part: not null } => throw Bad("has \"part\" without \"declaration\", of which it is a part"),
            { Declaration: not null } when whole != 0 => throw Bad("has \"declaration\" with \"content\", \"create\", \"delete\" or \"as\", which are of a whole document: \"new\" takes the place of a declaration, and an empty one deletes it"),
            { Declaration: not null, New: null } => throw Bad("has \"declaration\" without \"new\": say what takes its place, an empty text to delete it"),
            { Part: DeclarationPart.Before or DeclarationPart.After or DeclarationPart.End, Quote: not null } => throw Bad($"has \"quote\" with \"part\":\"{Parts[(int)read.Part]}\", which is a place between lines, without a text"),
            { Declaration: null, Quote: null, New: not null } when whole == 0 => throw Bad("has \"new\" without \"quote\" or \"declaration\", whose place it takes. To replace the whole document send \"content\""),
            { Quote: not null, New: null } when whole == 0 => throw Bad("has \"quote\" without \"new\": say what takes its place, an empty text to delete it"),
            { Quote: "" } => throw Bad("has an empty \"quote\", which stands everywhere: quote some text"),
            _ when whole + (read is { Quote: null, New: null, Declaration: null } ? 0 : 1) != 1 => throw Bad("must do exactly one thing: \"quote\" or \"declaration\" with \"new\", \"content\", \"create\", \"delete\" or \"as\""),
            _ => read,
        };

        TryException Bad(string wrong) => TryException.Refuse(RefusalReason.BadArgument, "edits", $"{called} {wrong}.");
    }
}
