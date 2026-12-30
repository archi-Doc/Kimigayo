// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.RegularExpressions;
using Kimi.Compiler.Mir;
using Xunit;

namespace XunitTest;

/// <summary>A try lowered from its plan (SPEC 17.3; MirBuilder.Try, R7-P11e-2).</summary>
public sealed partial class MirBuildTest
{
    // SPEC 17.3 (M's A5 consent plan 3, C1-C3): one test of the Subject's success Case; the success payload moved into `$try.value` and
    // used; the failure value an Aggregate of the plan's failure Type, `.Err` holding `$try.error` as its ErrorFit converts it (an erased
    // error's Erasure; a read one's Copy below its layers), delivered to the target, whose check continuation is `unreachable check`; a Never payload or
    // error read so (NeverRead), its path ending there. Rows: Option; Result with droppable T and E; T Never; E Never; a read error; an erased one (errerase-v);
    // one erased where the value and the error are one Type and its Owned part is deferred (same-def-v).
    [Theory]
    [InlineData(
        "func source() -> i32? => .Some(7)\nfunc run() -> i32?\n    let n = try source()\n    return .Some(n + 1)\n",
        "S = source() ->|_ = discriminant(S)|_ = Adt case 1(): Option<i32>|v = move (S as case 0).0|_ = move v|unreachable check")]
    [InlineData(
        "func source() -> Result<string, string> => .Ok(\"a\")\nfunc run() -> Result<string, string>\n    let s = try source()\n    return .Ok(s@move)\n",
        "S = source() ->|_ = discriminant(S)|e = move (S as case 1).0|_ = Adt case 1(move e): Result<string, string>|v = move (S as case 0).0|_ = move v|unreachable check")]
    [InlineData(
        "func source() -> Result<Never, i32> => .Err(1)\nfunc run() -> Result<(), i32>\n    let x = try source()\n    return .Ok(())\n",
        "S = source() ->|_ = discriminant(S)|e = move (S as case 1).0|_ = Adt case 1(move e): Result<(), i32>|v = move (S as case 0).0|_ = move v|unreachable check|unreachable check")]
    [InlineData(
        "func source() -> Result<i32, Never> => .Ok(1)\nfunc run() -> Result<bool, i32> => .Ok((try source()) == 1)\n",
        "S = source() ->|_ = discriminant(S)|e = move (S as case 1).0|_ = move e|unreachable check|v = move (S as case 0).0|_ = move v|_ = Adt case 1(move _): Result<bool, i32>|unreachable check")]
    [InlineData(
        "func source(n: ref/i32) -> Result<(), ref{n}/i32> => .Err(n)\nfunc run(n: ref/i32) -> Result<(), i32>\n    try source(n)\n    return .Ok(())\n",
        "S = source(copy _) ->|_ = discriminant(S)|e = move (S as case 1).0|_ = Adt case 1(copy (*e)): Result<(), i32>|v = move (S as case 0).0|_ = move v|unreachable check")]
    [InlineData(
        "func fail<E>(error: E) -> Result<i32, E> => .Err(error@move)\nfunc run() -> Result<i32, () -> ()>\n    let c = func () => ()\n    return .Ok(try fail(c@move))\n",
        "S = fail<closure () -> ()>(move _) ->|_ = discriminant(S)|e = move (S as case 1).0|_ = move e as () -> () (Erasure) proven|_ = Adt case 1(move _): Result<i32, () -> ()>|v = move (S as case 0).0|_ = move v|unreachable check")]
    [InlineData(
        "func same<X>(x: X) -> Result<X, X> => .Err(x@move)\nfunc run(p: ref{static}/i32) -> Result<i32, () -> i32>\n    let n: i32 = 1\n    var r = p\n    let c = func [r] () -> i32 => r@follow\n    let f = try same(c@move)\n    r = p\n    return .Ok(f())\n",
        "S = same<closure () -> i32>(move _) ->|_ = discriminant(S)|e = move (S as case 1).0|_ = move e as () -> i32 (Erasure) proven|_ = Adt case 1(move _): Result<i32, () -> i32>|v = move (S as case 0).0|_ = move v|unreachable check")]
    public void ATryLowersFromItsPlan(string source, string expected)
    {
        var c = Compile(source);
        Assert.Empty(c.Binding.Issues);
        var program = c.BuildMir();
        Assert.Empty(program.Findings);
        Assert.Equal(expected, TryLines(MirDumpTest.Unsited(program, Run(program))));
    }

    // SPEC 23.1.2 (DECISIONS R4-M232; M's read of P11e-2, C1): a rejected failure path's value is derived over the Subject, a part built
    // already: an Opaque of the try's syntax would name the operand's local, which the Subject moved (a false MovedPlace_Kd), and not the
    // Subject the failed step goes below. So the try's record is the program's only one, and its site's one use is the Subject.
    [Fact]
    public void ARejectedFailurePathIsDerivedOverItsSubject()
    {
        const string Source = "func run(o: string?) -> i32\n    let x = try o@move\n    return 0\n";
        Assert.Equal("InvalidTryReturn_Kd@2:13", LocalOriginClauseTest.Records(Source, "Library"));
        var c = Compile(Source);
        var program = c.BuildMir();
        Assert.Empty(program.Findings);
        var body = Run(program);
        var site = Assert.Single(body.OpaqueSites.ToArray());
        Assert.Equal("try o@move", c.SyntaxOf(site.Source).ToString());
        var use = Assert.Single(body.OpaqueUses.Slice(site.Start, site.Count).ToArray());
        Assert.Equal((MirLocalRole.Subject, 0), (body.Locals[use.Root].Role, use.Projection));
        Assert.Equal("S = move _|_ = discriminant(S)|_ = opaque 0: string|v = move (S as case 0).0|_ = move v", TryLines(MirDumpTest.Unsited(program, body)));
    }

    private static MirBody Run(MirProgram program) => program.Bodies.ToArray().Single(static x => x.Key is { Kind: MirBodyKind.Fn, Decl.Name: "run" } && x.Source.Module == 0);

    // A body's try lines: its writes that read the Subject (S) or a try local (v, e), form a failure value (`Adt case 1`) or derive one
    // (opaque), and its check continuations, in block order, without scopes, drop annotations and block numbers; other locals are `_`.
    private static string TryLines(string dump)
    {
        Dictionary<string, string> names = [];
        List<string> lines = [];
        foreach (var raw in dump.Split('\n'))
        {
            var line = Regex.Replace(raw.Trim(' ', '*'), @" s\d+$| \[[^\]]*\]| bb\d+", string.Empty);
            if (Regex.Match(line, @"^(_\d+): .*(\(Subject\)|\$try\.(value|error))") is { Success: true } local)
            {
                names[local.Groups[1].Value] = local.Groups[2].Value == "(Subject)" ? "S" : local.Groups[3].Value[..1];
            }
            else if (line.StartsWith("unreachable check", StringComparison.Ordinal) || (Regex.IsMatch(line, @"^_\d+ = ") &&
                (line.Contains("Adt case 1(", StringComparison.Ordinal) || line.Contains("opaque", StringComparison.Ordinal) ||
                 Regex.Matches(line, @"\b_\d+\b").Any(x => names.ContainsKey(x.Value)))))
            {
                lines.Add(Regex.Replace(line, @"\b_\d+\b", x => names.GetValueOrDefault(x.Value, "_")));
            }
        }

        return string.Join('|', lines);
    }
}
