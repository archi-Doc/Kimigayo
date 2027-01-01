// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text;
using Kimi.Compiler.Helper;
using SimpleCommandLine;

namespace Kimi.Command;

// The command line's commands and options (IMPL 20.3, 20.3.1, 20.3.2, 20.5, 20.6.2; PLAN G1236, G1237, G1367): two tables, a row per
// named command (Commands: its name, IMPL 20.3's synopsis, its inputs and its creation) and a row per option; one reader for every
// command; and the usage text. Inputs: a command's name (its class's Name; kimi's own, DefaultCommand's, is empty and has no row)
// and the words after it on the line, each unchanged (on kimi's own line every word, the first the command word).
// Outputs: each occurrence's value by row name, in argument order, a Boolean or a listed value in the table's spelling (a rejected
// value is its invalid option, not kept); the inputs, in order; the invalid options, then the inputs the synopsis does not take or,
// on kimi's own line, its first word when it is an input, an unknown command (IMPL 20.3), in order, each one text, which
// CommandExecution prints each of (exit 1) and TestOptions raises each of (exit 2); a command's or every
// command's usage (Usage), which DefaultCommand writes for a help request at the command word. The rule (the owner's O-525 and
// O-526): an option word (SimpleParserHelper.IsOptionName) names the row whose name equals it after their leading dashes, ignoring
// case; a word of dashes alone is an input; a value is never an option word; a Boolean value is read as bool.TryParse reads it, a
// listed value ignoring case; --locked and --no-build alone mean true; an option the command does not take, a removed one, a missing
// or invalid value, a repeated option and a word that is not well-formed UTF-16, wherever it is read (UnicodeNameHelper.IsWellFormed;
// PLAN G1624), are invalid; the inputs follow the synopsis (Read).
// Invariants: each command and each option one row; a command takes the rows naming it (IMPL's, with restore's --Target, the
// owner's O-527); each named command's row creates the command (CommandUnit.Product.Execute, which reads the command word), and the
// command hands this reader every word after its name, kimi's own command every word of a line that is no request (R9-M20);
// consumers compare values exactly, use a row's first value and run each check on every value (SPEC 23.1.2). Prohibitions: no
// command reads an option word itself, checks a word its synopsis states, or writes its synopsis or option list, and no other copy
// of the rule; a new command adds a Commands row, a new option or removal a table row.
public class KimiOptions
{
    // Each command but the default one, once, in IMPL 20.3's order: its name, the synopsis IMPL spells after it, its inputs: a
    // placeholder (<...>), which takes the inputs the command resolves (20.3.1), a word, the input in its place, or none; and its
    // creation from the line's provider (CommandUnit.Product.Execute runs it on the words after its name; generic, so trim-safe).
    internal static readonly (string Name, string Synopsis, Func<IServiceProvider, ISimpleCommand> Create)[] Commands =
    [
        (RestoreCommand.Name, "<project>", static x => ActivatorUtilities.CreateInstance<RestoreCommand>(x)),
        (CheckCommand.Name, "<input>", static x => ActivatorUtilities.CreateInstance<CheckCommand>(x)),
        (EmitCommand.Name, "<input>", static x => ActivatorUtilities.CreateInstance<EmitCommand>(x)),
        (BuildCommand.Name, "<input>", static x => ActivatorUtilities.CreateInstance<BuildCommand>(x)),
        (RunCommand.Name, "<input>", static x => ActivatorUtilities.CreateInstance<RunCommand>(x)),
        (TataraCommand.Name, string.Empty, static x => ActivatorUtilities.CreateInstance<TataraCommand>(x)),
        (TestCommand.Name, "<input>", static x => ActivatorUtilities.CreateInstance<TestCommand>(x)),
        (ToolchainCommand.Name, "verify", static x => ActivatorUtilities.CreateInstance<ToolchainCommand>(x)),
        (CspCommand.Name, string.Empty, static x => ActivatorUtilities.CreateInstance<CspCommand>(x)),
    ];

    private static readonly string[] Compiling = [CheckCommand.Name, EmitCommand.Name, BuildCommand.Name, RunCommand.Name, TestCommand.Name];
    private static readonly string[] Testing = [TestCommand.Name];

    // Each option once: its name as IMPL spells it, its kind, the commands that take it, the values IMPL lists for it (a path, a
    // target, a number or a filter text has none: its consumer reads it, in its case) and IMPL's spelling of its value where IMPL
    // spells one (the usage text's; null: <value>).
    private static readonly (string Name, Kind Kind, string[] Commands, string[]? Values, string? Placeholder)[] Table =
    [
        ("--Target", Kind.Value, [.. Compiling, RestoreCommand.Name], null, null),
        ("--Debug", Kind.Boolean, Compiling, null, null),
        ("--locked", Kind.BareBoolean, Compiling, null, null),
        ("--Format", Kind.Value, [CheckCommand.Name, TestCommand.Name], ["text", "json"], null),
        ("--Manifest", Kind.Value, [BuildCommand.Name], null, "<file>"),
        ("--Native", Kind.Value, [BuildCommand.Name], null, "<Name.link.json>"),
        ("--no-build", Kind.BareBoolean, [RunCommand.Name], null, null),
        ("--Report", Kind.Value, [ToolchainCommand.Name], null, "<path>"),
        (CspCommand.Mcp, Kind.Flag, [CspCommand.Name], null, null),
        ("--list", Kind.Flag, Testing, null, null),
        ("--allow-empty", Kind.Flag, Testing, null, null),
        ("--no-parallel", Kind.Flag, Testing, null, null),
        ("--filter", Kind.Value, Testing, null, "TEXT"),
        ("--case", Kind.Value, Testing, null, "ID"),
        ("--jobs", Kind.Value, Testing, null, "N"),
        ("--timeout", Kind.Value, Testing, null, "DURATION"),
        ("--recovery-grace", Kind.Value, Testing, null, null),
        ("--results-dir", Kind.Value, Testing, null, null),
        ("--case-diagnostic-count", Kind.Value, Testing, null, null),
        ("--case-diagnostic-bytes", Kind.Value, Testing, null, null),
        ("--case-log-bytes", Kind.Value, Testing, null, null),
        ("--run-diagnostic-count", Kind.Value, Testing, null, null),
        ("--run-diagnostic-bytes", Kind.Value, Testing, null, null),
        ("--run-log-bytes", Kind.Value, Testing, null, null),
        ("--ToolchainRoot", Kind.Removed, [], null, null),
        ("--LlvmBin", Kind.Removed, [], null, null),
    ];

    private enum Kind : byte
    {
        Value, // Takes the next word.
        Boolean, // Takes the next word, true or false.
        BareBoolean, // A Boolean that alone means true: it takes the next word only when that is true or false.
        Flag, // Takes no word: its presence.
        Removed, // Invalid on every command, named by its removal, whatever its value (Tatara B6b4, decision 20; IMPL 20.3.2).
    }

    public bool Locked { get; set; }

    public string Target { get; set; } = string.Empty;

    public bool Debug { get; set; } = false;

    /// <summary>Gets or sets the output form of <c>kimi check</c>: <c>text</c> renders the records, <c>json</c> writes the document of SPEC 23.3.</summary>
    public string Format { get; set; } = "text";

    public string? Manifest { get; set; }

    public string? Native { get; set; }

    public bool NoBuild { get; set; }

    public string? Report { get; set; }

    /// <summary>Reads a command's arguments by the table (the rule at the top of this file).</summary>
    /// <param name="command">The command's name.</param>
    /// <param name="args">The words after the command's name, each unchanged.</param>
    /// <param name="inputs">The inputs, in order.</param>
    /// <param name="errors">The invalid options' and the inputs' errors, in order.</param>
    /// <returns>Each occurrence's value by row name, in argument order (none for an absent row); a flag's value is <c>true</c>.</returns>
    internal static ILookup<string, string> Read(string command, string[] args, out List<string> inputs, out List<string> errors)
    {
        var values = new List<(string Option, string Value)>();
        var seen = new bool[Table.Length];
        inputs = [];
        errors = [];
        for (var i = 0; i < args.Length; i++)
        {
            var word = args[i];
            if (!UnicodeNameHelper.IsWellFormed(word))
            {
                errors.Add(IllFormed(i));
                continue;
            }

            var name = word.AsSpan().TrimStart('-');
            if (!word.AsSpan().IsOptionName() || name.IsEmpty)
            {
                inputs.Add(word);
                continue;
            }

            var key = name.ToString();
            var row = Array.FindIndex(Table, x => x.Name.AsSpan(2).Equals(key, StringComparison.OrdinalIgnoreCase));
            if (row < 0 || (Table[row].Kind != Kind.Removed && !Table[row].Commands.Contains(command)))
            {
                errors.Add("Unknown option: " + word);
                continue;
            }

            var (option, kind, _, listed, _) = Table[row];
            if (kind == Kind.Removed)
            {
                errors.Add(option + " was removed: Kimi carries its toolchain.");
                continue;
            }

            if (seen[row])
            {
                errors.Add("Repeated option: " + option);
            }

            seen[row] = true;
            var next = i + 1 < args.Length && !args[i + 1].AsSpan().IsOptionName() ? args[i + 1] : null;
            var value = "true";
            if (kind is Kind.Value or Kind.Boolean || (kind == Kind.BareBoolean && bool.TryParse(next, out _)))
            {
                if (next is null)
                {
                    errors.Add("Missing value: " + option);
                    continue;
                }

                value = next;
                i++;
                if (!UnicodeNameHelper.IsWellFormed(value))
                {
                    errors.Add(IllFormed(i));
                    continue;
                }
            }

            // A Boolean as bool.TryParse reads it (case and surrounding white space ignored), a listed value ignoring case (the owner's
            // O-525; the Middle's D1: today's reading), each kept in the table's spelling.
            var read = kind is Kind.Boolean or Kind.BareBoolean ? (bool.TryParse(value, out var truth) ? (truth ? "true" : "false") : null) :
                listed is null ? value : Array.Find(listed, x => x.Equals(value, StringComparison.OrdinalIgnoreCase));
            if (read is null)
            {
                errors.Add($"Invalid value: {option} {value}");
            }
            else
            {
                values.Add((option, read));
            }
        }

        // The inputs, by the command's synopsis (IMPL 20.3): a word is the input in its place, a placeholder takes the rest, which the
        // command resolves (20.3.1); another input in a word's place or after the synopsis, and a word without its input, are the
        // command's input errors. kimi's own line has no row (R9-M20): its first word, the command word, is an unknown command when it
        // is an input (IMPL 20.3; PLAN G1703); no row takes the empty command, so no word there is a value, and inputs[0] is args[0]
        // exactly then.
        if (CommandRow(command) is { Synopsis: var synopsis })
        {
            var words = synopsis.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            for (var i = 0; i < Math.Max(words.Length, inputs.Count) && !(i < words.Length && words[i].StartsWith('<')); i++)
            {
                if (i >= words.Length || i >= inputs.Count || inputs[i] != words[i])
                {
                    errors.Add((i < inputs.Count ? "Unexpected input: " + inputs[i] : "Missing input: " + words[i]) + $". Use kimi help {command}.");
                }
            }
        }
        else if (inputs.Count != 0 && inputs[0] == args[0])
        {
            errors.Add($"Unknown command '{args[0]}'. Use kimi help to list the commands.");
        }

        return values.ToLookup(x => x.Option, x => x.Value, StringComparer.Ordinal);
    }

    /// <summary>The compiler options among a command's values: each row's first value.</summary>
    /// <param name="values">The values <see cref="Read"/> returned.</param>
    /// <returns>The options.</returns>
    internal static KimiOptions From(ILookup<string, string> values)
    {
        return new()
        {
            Target = First("--Target") ?? string.Empty,
            Debug = Boolean("--Debug"),
            Locked = Boolean("--locked"),
            Format = First("--Format") ?? "text",
            Manifest = First("--Manifest"),
            Native = First("--Native"),
            NoBuild = Boolean("--no-build"),
            Report = First("--Report"),
        };

        string? First(string name) => values[name].FirstOrDefault();

        bool Boolean(string name) => First(name) == "true";
    }

    /// <summary>The usage text, from the tables: for the command a Commands row names, or for every row in order when none does (a help
    /// request naming no command), the line <c>kimi name synopsis</c>, then a line per option row naming the command, in the table's
    /// order, its name and value form; one empty line between two commands.</summary>
    /// <param name="command">The command's name, as the line spells it.</param>
    /// <returns>The text, without a final line end.</returns>
    internal static string Usage(string command)
    {
        var text = new StringBuilder();
        foreach (var (name, synopsis, _) in CommandRow(command) is { } one ? [one] : Commands)
        {
            text.Append(text.Length == 0 ? string.Empty : Environment.NewLine + Environment.NewLine).Append("kimi ").Append(name);
            text.Append(synopsis.Length == 0 ? string.Empty : " " + synopsis);
            foreach (var (option, kind, commands, listed, placeholder) in Table)
            {
                if (commands.Contains(name))
                {
                    text.AppendLine().Append("  ").Append(option).Append(kind switch
                    {
                        Kind.Value => " " + (listed is null ? placeholder ?? "<value>" : string.Join('|', listed)),
                        Kind.Boolean => " true|false",
                        Kind.BareBoolean => " [true|false]",
                        Kind.Flag => string.Empty,
                        _ => throw new InvalidOperationException($"No usage form for the option kind '{kind}'."), // A Removed row names no command, so none reaches here.
                    });
                }
            }
        }

        return text.ToString();
    }

    // The Commands row a word names, ignoring case (R9-M13: IMPL is silent on a command name's case); none for any other word, the
    // empty one included (the default command's, and a help request's for every command).
    internal static (string Name, string Synopsis, Func<IServiceProvider, ISimpleCommand> Create)? CommandRow(string command)
    {
        var i = Array.FindIndex(Commands, x => x.Name.Equals(command, StringComparison.OrdinalIgnoreCase));
        return i < 0 ? null : Commands[i];
    }

    // A word that is not well-formed UTF-16 (IMPL 20.3), read at the loop's head or as a value: named by its position among the
    // command's words (from 1), never interpreted or echoed.
    private static string IllFormed(int index) => $"Invalid argument {index + 1}: not well-formed UTF-16";
}
