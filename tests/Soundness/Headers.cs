// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.RegularExpressions;

namespace Soundness;

// The one place that declares Origins. A composed signature only names them; when the program stands, each named function gets its header (SPEC 15.3.4):
// before the inputs, in the order of first use, the Origins that no declaration around it has. Where that header would be superfluous, the one input
// that names the Origin omits it, and the input's Name says it everywhere else. Whether a place may be omitted is read from the text; one that this rule
// does not know stays in the header, which the compiler refuses, so that a gap is no silent change of a program.

/// <summary>Writes the Origin headers of one program.</summary>
internal sealed partial class Headers
{
    private readonly Dictionary<string, string> slots; // The slot of each struct or enum that has one.
    private readonly Dictionary<string, List<string>> originals = []; // What the header of each function declares, which its overrides and specializations only name.

    private Headers(string program) => this.slots = Slot().Matches(program).ToDictionary(static x => x.Groups["type"].Value, static x => x.Groups["slot"].Value);

    /// <summary>Writes the headers.</summary>
    /// <param name="program">The program, whose signatures only name their Origins, but for those that have a header.</param>
    /// <returns>The program.</returns>
    internal static string Write(string program) => new Headers(program).Write(program, [Origins.Static]);

    // An Origin's name where it is used: alone in braces or behind its slot, or in a clause.
    [GeneratedRegex(@"(?<=\{([^{}]*: )?)\w+(?=[,}])|\w+(?= outlives )|(?<= outlives )\w+")]
    private static partial Regex Name();

    [GeneratedRegex(@"(?<=[{ ]origin )\w+(?=[,}])")]
    private static partial Regex Declared();

    [GeneratedRegex(@"(struct|enum) (?<type>\w+)(<[^{}]*>)? \{origin (?<slot>\w+)\}")]
    private static partial Regex Slot();

    [GeneratedRegex(@"^(?<indent> *)(?<head>\S.*)(?<body>(\n\k<indent> .*)*)", RegexOptions.Multiline | RegexOptions.ExplicitCapture)]
    private static partial Regex Item();

    // A named function or a constructor without a header, which has inputs.
    [GeneratedRegex(@"^(?<start>(?<restates>override |specialize )?((public|virtual) )*(func (?<name>\w+)|init)(?><(->|[^<>]|(?<o><)|(?<-o>>))*>)?)\((?<inputs>([^()]|(?<p>\()|(?<-p>\)))+)\)(?<rest>.*)$", RegexOptions.ExplicitCapture)]
    private static partial Regex Function();

    // Not in a Function Type, at a pair's layer or at an associated Type's Origin: there an omission means another Origin, or none.
    [GeneratedRegex(@"^(?!.*->)(.*\b(ref|uniq|objref|objuniq)\{\}/|(?!.*\)\.\w+\{\}).*[\w>]\{\}(?!/))")]
    private static partial Regex MayOmit();

    [GeneratedRegex(@"^((ref|uniq|objref|objuniq)\{\}/|((ref|uniq|objref|objuniq)(\{\w+\})?/\(?)*(?<type>\w+)(<.*>)?\{\}\)*$)", RegexOptions.ExplicitCapture)]
    private static partial Regex Reached();

    private static IEnumerable<string> NamesIn(string text) => Name().Matches(text).Select(static x => x.Value);

    private static string TypeOf(string input) => input[(input.IndexOf(": ", StringComparison.Ordinal) + 2)..].Split(" = ")[0];

    // The inputs, parted at the commas that no bracket holds.
    private static List<string> Split(string inputs)
    {
        var (all, depth, start) = (new List<string>(), 0, 0);
        for (var i = 0; i < inputs.Length; i++)
        {
            depth += inputs[i] switch { '(' or '<' or '[' or '{' => 1, ')' or ']' or '}' => -1, '>' when inputs[i - 1] is not ('-' or '=') => -1, _ => 0 };
            if (depth == 0 && inputs[i] == ',')
            {
                all.Add(inputs[start..i]);
                start = i + 2;
            }
        }

        return [.. all, inputs[start..]];
    }

    // Each line with the deeper ones below it.
    private string Write(string text, string[] visible) => Item().Replace(text, x =>
    {
        var (head, body) = (x.Groups["head"].Value, x.Groups["body"].Value);
        string[] inner = [.. visible, .. Declared().Matches(head).Select(static x => x.Value)];
        if (Function().Match(head) is { Success: true } function)
        {
            (head, body, inner) = this.Declare(function, body, visible);
        }

        return x.Groups["indent"].Value + head + this.Write(body, inner);
    });

    private (string Head, string Body, string[] Visible) Declare(Match function, string body, string[] visible)
    {
        var (start, rest) = (function.Groups["start"].Value, function.Groups["rest"].Value);
        var inputs = Split(function.Groups["inputs"].Value);
        var names = inputs.ConvertAll(static x => x[..x.IndexOf(':')]);
        var original = function.Groups["restates"].Success ? this.originals[function.Groups["name"].Value] : null;
        var header = new List<string>();
        var said = new Dictionary<string, string>();
        foreach (var name in inputs.SelectMany(static x => NamesIn(TypeOf(x))).Distinct().Except([.. visible, .. names]).ToArray())
        {
            var place = $"{{{name}}}";
            var i = inputs.FindIndex(x => x.Contains(place));
            if (inputs.Sum(x => NamesIn(TypeOf(x)).Count(y => y == name)) != 1 || i < 0 || !MayOmit().IsMatch(TypeOf(inputs[i]).Replace(place, "{}")))
            {
                header.Add(name);
            }
            else if (this.Reach(TypeOf(inputs[i]).Replace(place, "{}")) is { } slot)
            {
                said[name] = names[i] + slot;
                inputs[i] = inputs[i].Replace(place, string.Empty);
            }
            else if (original?.Contains(name) ?? NamesIn(string.Join('\n', [start, rest, body, .. inputs])).Count(x => x == name) > 1)
            {
                header.Add(name);
            }
            else
            {
                inputs[i] = inputs[i].Replace(place, string.Empty);
            }
        }

        if (original is null)
        {
            this.originals[function.Groups["name"].Value] = header;
        }

        var declared = original is null && header.Count != 0 ? $" {{{string.Join(", ", header.Select(static x => "origin " + x))}}} " : string.Empty;
        return (Say(start) + declared + $"({Say(string.Join(", ", inputs))})" + Say(rest), Say(body), [.. visible, .. names, .. header]);

        string Say(string text) => Name().Replace(text, x => said.GetValueOrDefault(x.Value, x.Value));
    }

    // What an input's Name adds to say the Origin at the place `{}` of its Type: nothing for the outer borrow layer, `.slot` for its own struct's or enum's; null where it does not reach.
    private string? Reach(string type)
        => Reached().Match(type) is not { Success: true } at ? null
            : at.Groups["type"] is { Success: true } own ? this.slots.TryGetValue(own.Value, out var slot) ? "." + slot : null
            : string.Empty;
}
