// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace XunitTest;

// A test's recursive Contracts as finite chains: a Contract that needs itself is its declaration's error (SPEC 8.3.3; PLAN G2978), so a
// program about the depth of a projection or about a limit states how deep its Contracts go.
// - `contract R[n]` over a body written as if R named itself declares n + 1 Contracts. The base `R` has the associated Types and every
//   other member that needs no level; `R_i: R`, for i from 1 to n, has each Constraint that names a chain, with the chain one level lower
//   (level 0 is the base), and each member that projects from a projection, from the first level on that proves its qualifiers.
// - Outside these declarations `R` is the chain's deepest level and `R[k]` its level k. A qualifier `.(R)` and a specification's
//   `R.X` are always the base, which declares the associated Types.
internal static partial class ContractChain
{
    // A Contract past the one limit on the premises of a scope (SPEC 8.3.3 Limits; Binding.PremiseLimit, DECISIONS Q104): they double at each of its 17 levels. Pq's declaration has the
    // limit's one record, and what is asked of a `T is Pq` rests on it, an identity of `T.(Pq).Up` too. The one fixture of the rows that need a limit in the analysis of premises.
    internal const string PastLimit = "contract Pq[17]\n    associate Next is Pq\n    associate Other is Pq\n    associate Up\n    Self.(Pq).Up is Self.(Pq).Next.(Pq).Next.(Pq).Up\n";

    internal static string Expand(string program)
    {
        var chains = Declaration().Matches(program);
        var levels = chains.ToDictionary(static x => x.Groups["name"].Value, static x => int.Parse(x.Groups["levels"].Value, CultureInfo.InvariantCulture));
        var text = new StringBuilder();
        var at = 0;
        foreach (Match chain in chains)
        {
            text.Append(Name(program[at..chain.Index], levels, int.MaxValue));
            Declare(text, chain, levels);
            at = chain.Index + chain.Length;
        }

        return text.Append(Name(program[at..], levels, int.MaxValue)).ToString();
    }

    private static void Declare(StringBuilder text, Match chain, Dictionary<string, int> levels)
    {
        var (access, name, parameters, parents) = (chain.Groups["access"].Value, chain.Groups["name"].Value, chain.Groups["parameters"].Value, chain.Groups["parents"].Value);
        var steps = new List<(int Depth, string Member)>();
        text.Append(CultureInfo.InvariantCulture, $"{access}contract {name}{parameters}{(parents.Length == 0 ? string.Empty : ": " + parents)}\n");
        foreach (var member in Member().Matches(chain.Groups["body"].Value).Select(static x => x.Value))
        {
            var depth = Path().Matches(member).Select(static x => x.Groups["step"].Captures.Count - (x.Groups["argument"].Success ? 0 : 1)).DefaultIfEmpty(0).Max();
            var named = Name(member, levels, 0) != Name(member, levels, 1);
            if (named && Associate().Match(member) is { Success: true } associate)
            {
                text.Append(CultureInfo.InvariantCulture, $"    associate {associate.Groups["name"].Value}\n");
                steps.Add((depth, $"    Self.({name}{parameters}).{associate.Groups["name"].Value} is {associate.Groups["bound"].Value}"));
            }
            else if (named || depth != 0)
            {
                steps.Add((depth, member));
            }
            else
            {
                text.Append(member);
            }
        }

        var chained = string.Concat(Parent().Matches(parents).Where(x => levels.ContainsKey(x.Groups["name"].Value)).Select(static x => $", {x.Value}"));
        for (var level = 1; level <= levels[name]; level++)
        {
            var (slots, body) = (parameters, string.Empty);
            foreach (var member in steps.Where(x => x.Depth <= level).Select(x => Name(x.Member, levels, level - 1)))
            {
                // A clause on a slot of the Contract stands on the slot, the first one of each slot.
                var given = Regex.Match(member, @"^    (\w+) is ") is { Success: true } clause ? Regex.Replace(slots, $"(?<=[< ]){clause.Groups[1].Value}(?=[,>])", member.Trim()) : slots;
                body += given == slots ? member : string.Empty;
                slots = given;
            }

            text.Append(CultureInfo.InvariantCulture, $"{access}contract {name}_{level}{slots}: {name}{parameters}{Name(chained, levels, level)}\n{body}");
        }
    }

    // `text` with each chain it names at its own written level, or at `level` at most.
    private static string Name(string text, Dictionary<string, int> levels, int level)
        => Reference().Replace(text, x => levels.TryGetValue(x.Groups["name"].Value, out var top)
            ? (x.Groups["level"] is { Success: true } own ? int.Parse(own.Value, CultureInfo.InvariantCulture) : Math.Min(level, top)) is var at and not 0 ? $"{x.Groups["name"].Value}_{at}" : x.Groups["name"].Value
            : x.Value);

    [GeneratedRegex(@"^(?<access>public )?contract (?<name>\w+)\[(?<levels>\d+)\](?<parameters><[^>\n]*>)?(: (?<parents>[^\n]*))?\n(?<body>(    [^\n]*\n)*)", RegexOptions.Multiline | RegexOptions.ExplicitCapture)]
    private static partial Regex Declaration();

    // A Contract of a list with its Type arguments.
    [GeneratedRegex(@"(?<name>\w+)(<((?<open><)|(?<-open>>)|[^<>])*(?(open)(?!))>)?", RegexOptions.ExplicitCapture)]
    private static partial Regex Parent();

    // A line of a declaration's body with the deeper lines that belong to it.
    [GeneratedRegex(@"    \S[^\n]*\n(     [^\n]*\n)*", RegexOptions.ExplicitCapture)]
    private static partial Regex Member();

    [GeneratedRegex(@"^    associate (?<name>\w+(\([^()]*\))?) is (?<bound>.*)$", RegexOptions.Singleline | RegexOptions.ExplicitCapture)]
    private static partial Regex Associate();

    // `.(C).X.(D<Self.(C).X>).Y`: a projection, a step for each associated Type, and one more where it starts at a Type over a projection
    // (`Box<Self.(C).X>.(D).Y`: what Box needs of its argument to conform).
    [GeneratedRegex(@"(?<argument>(?<=\.\([^()]*\)\.\w+>+))?(?<step>\.\(((?<open>\()|(?<-open>\))|[^()])*(?(open)(?!))\)\.\w+(\([^()]*\))?)+", RegexOptions.ExplicitCapture)]
    private static partial Regex Path();

    // A Name that is neither a member, a projection's qualifier nor a specification's, and the level written after it.
    [GeneratedRegex(@"(?<![\w.])(?<!\.\()(?<name>\w+)(\[(?<level>\d+)\])?(?![\w.])", RegexOptions.ExplicitCapture)]
    private static partial Regex Reference();
}
