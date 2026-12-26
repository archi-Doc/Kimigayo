// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Numerics;
using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Tinyhand;
using Xunit;

namespace XunitTest;

internal static class CompilationTestHelper
{
    /// <summary>The prefix of a library document's location.</summary>
    internal const string Library = "Kimi/";

    // The seam for a test that edits the Kimi library (PLAN G949 Stage 2 U3, design 4.1, x1): the edit runs on a library of the test's own,
    // before any Binding reads it, and the test compilation is given that library (Compilation.UseLibrary), so no test writes a library
    // another compilation reads: the library is frozen through the seam (KimiLibrary.Unfrozen for the compilation's target, the edit,
    // KimiLibrary.Freeze), frozen or refused, and the test compilation reads it as it reads the process's.
    internal static KimiLibrary UseEditedLibrary(Compilation c, Action<KimiLibrary> edit)
    {
        var kimigayo = Compilation.CreateForTest().Kimigayo; // A console-less compiler service, as Of's default preparation has.
        var freeze = KimiLibrary.Unfrozen(c.TargetTriple, kimigayo, new Project(kimigayo));
        edit(freeze.Library);
        var library = KimiLibrary.Freeze(freeze);
        c.UseLibrary(library);
        return library;
    }

    // DECISIONS R7-M210: a pinned call's explicit Type arguments, its pin's, written as their Types and separated by spaces.
    internal static string PinnedTypes(InvocationKoto call) => string.Join(' ', HirTables.CallStorage(call)!.Pin!.Value.TypeArguments.Select(static x => x.ToString()));

    // DECISIONS R7-M210: a pinned call's requirement group, its pin's.
    internal static Binding.RequirementGroup? PinnedRequirements(InvocationKoto call) => HirTables.CallStorage(call)!.Pin!.Value.Requirements;

    // Preparation and parsing only: callers choose when to Bind and analyze ownership.
    internal static Compilation Parse(string source, string? path = null)
    {
        var c = Compilation.CreateForTest();
        Assert.True(c.Prepare(TargetProfile.Windows.Target));
        if (path is null)
        {
            c.Kotonoha.CreateCodeContext().Parse(c.Kotonoha.RootKoto, source);
        }
        else
        {
            c.Kotonoha.AddSource(new SourceDocument(path, source));
        }

        return c;
    }

    // SPEC 22 (O-79 (a)): validity reads isize and usize at the profile's width, so a source's Binding records are windows-x64's without
    // a target and with a narrower one (i686: 32-bit, AVR: 16-bit pointers). Returns those records' codes.
    internal static string[] BindInEveryTargetMode(string source)
    {
        string[]? profile = null;
        foreach (var target in new[] { TargetProfile.Windows.Target, null, "i686-pc-windows-msvc", "avr-unknown-unknown" })
        {
            var c = Compilation.CreateForTest();
            Assert.True(target is null || c.Prepare(target));
            c.Kotonoha.AddSource(new SourceDocument("Modes.kimi", source));
            c.Bind();
            string[] codes = [.. c.Binding.Issues.Select(static x => x.Code.ToString())];
            Assert.Equal(profile ??= codes, codes);
        }

        return profile!;
    }

    internal static Compilation ParseSuccess(string source, string? path = null)
    {
        var c = Parse(source, path);
        Assert.Empty(TestDiagnostics.Of(c));
        return c;
    }

    internal static Compilation BindSuccess(string source)
    {
        var c = ParseSuccess(source);
        Assert.True(c.Bind().IsComplete, string.Join('\n', c.Binding.Issues));
        return c;
    }

    // Restore syntax without Binding or ownership analysis so invalidation stays observable.
    internal static Compilation Reload(Compilation c)
    {
        var bytes = TinyhandSerializer.Serialize(c.Kotonoha);
        var restored = Compilation.CreateForTest();
        Assert.True(restored.Prepare(TargetProfile.Windows.Target));
        var tree = restored.Kotonoha;
        TinyhandSerializer.DeserializeObject(bytes, ref tree);
        Assert.NotNull(tree);
        Assert.Same(restored.Kotonoha, tree);
        tree.OnDeserialized(restored);
        return restored;
    }

    internal static string WriteIr(Compilation c)
    {
        using var writer = new StringWriter();
        if (!c.Generate(writer))
        {
            Assert.Fail(MinimalEmissionTest.Describe(c));
        }

        return writer.ToString();
    }

    // Binding's warnings of the latest final pass, such as its HIR lints (SPEC 17.5), as ReportDiagnostics publishes them.
    internal static TestDiagnostic[] BindingWarnings(Compilation c)
    {
        c.Binding.ReportDiagnostics();
        return [.. TestDiagnostics.Of(c).Where(static x => x.Severity == Kimi.Diagnostics.DiagnosticSeverity.Warning)];
    }

    // The Errors published once Binding reports the latest final pass, its HIR lints included (SPEC 14.3, 14.4, 14.5.2).
    internal static TestDiagnostic[] BindingErrors(Compilation c)
    {
        c.Binding.ReportDiagnostics();
        return [.. TestDiagnostics.Of(c).Where(static x => x.Severity == Kimi.Diagnostics.DiagnosticSeverity.Error)];
    }

    // What `type is Transferable` (SPEC 15.2.4) answers under `premises`, U a Type parameter where they name it, as a call that requires it
    // publishes it: no Error, a refuted or an unproven Constraint, or the one located limit the proof rests on. An argument of Type Never
    // binds no Type parameter, so that Type is written.
    internal static ConstraintProof Transferable(string declarations, string type, string premises = "")
    {
        var generic = premises.Contains('U', StringComparison.Ordinal) ? "<U>" : string.Empty;
        var c = ParseSuccess(ContractChain.Expand($"{declarations}func needTransferable<T>(x: T)\n    T is Transferable\n    ()\n" +
            $"func ask{generic}(x: {type})\n    {(premises.Length == 0 ? string.Empty : premises + "\n    ")}needTransferable{(type == "Never" ? "<Never>" : string.Empty)}(x@move)\n"));
        var complete = c.Bind().IsComplete;
        var records = BindingErrors(c);
        Assert.Equal(complete, records.Length == 0);
        return complete ? ConstraintProof.Proven : Assert.Single(records).Code switch
        {
            "NoApplicableOverload_Kd" => ConstraintProof.Refuted, // The only candidate's refuted Constraint (SPEC 10.8).
            "UnprovenConstraint_Kd" => ConstraintProof.Unknown,
            "Unsupported_Kd" => ConstraintProof.Error,
            var code => throw new InvalidOperationException(code),
        };
    }

    // The Errors a check publishes for an analyzed program: Binding's (its HIR lints included), the startup check's and the analysis's
    // (SPEC 23.1.2). The MIR must exist, so a caller that did not analyze fails instead of passing vacuously.
    internal static TestDiagnostic[] PublishedErrors(Compilation c)
    {
        Assert.NotEqual(0UL, c.ProgramVersion);
        c.Binding.ReportDiagnostics();
        c.Binding.ReportStartupDiagnostics();
        c.ReportAnalysis();
        return [.. TestDiagnostics.Of(c).Where(static x => x.Severity == Kimi.Diagnostics.DiagnosticSeverity.Error)];
    }

    // An acceptance row's verdict (SPEC 8.3, 23.1.2): `records` is empty for a valid program, which has no Error and generates. Otherwise it
    // lists the program's Errors as `Code: source line`, trimmed and separated by ` | `, each pair once: SPEC 23 fixes neither the span inside
    // a line nor how many records one failed rule gives. `*` for a code or a line leaves it to the implementation, `Resource` for a code is
    // any code of that category, and a last entry `...` leaves open the records resting on the listed ones. Neither wildcard admits
    // Unsupported_Kd (the form is valid, SPEC 23.1.1) or InternalInvariant_Kd (a defect): an entry must name them.
    internal static void AssertRecordsAtLines(string form, string program, string records)
    {
        var c = MinimalEmissionTest.Analyze(program);
        AssertLines(form, program, records, PublishedErrors(c));
        if (records.Length == 0)
        {
            Assert.True(c.Generate(TextWriter.Null), $"{form}: {MinimalEmissionTest.Describe(c)}");
        }
    }

    // The same verdict in every order of the program's definitions and functions (ProgramOrders), and one record set in all of them, the open
    // ones included: each record as its code, its definition and its line (SPEC 8.3.3 Finality, IMPL A.1).
    internal static void AssertRecordsInEveryOrder(string form, string program, string records)
    {
        string? whole = null;
        foreach (var ordered in ProgramOrders(program))
        {
            var c = MinimalEmissionTest.Analyze(ordered);
            var errors = PublishedErrors(c);
            AssertLines(form, ordered, records, errors);
            var found = string.Join(" | ", errors.Select(x => $"{x.Code} at {DefinitionAt(ordered, x.Span.Start)}: {LineAt(ordered, x.Span.Start)}").Order(StringComparer.Ordinal));
            Assert.True((whole ??= found) == found, $"{form}: written [{whole}], found [{found}] in\n{ordered}");
            if (records.Length == 0)
            {
                Assert.True(c.Generate(TextWriter.Null), $"{form}: {MinimalEmissionTest.Describe(c)}");
            }
        }
    }

    // The same verdict over Binding's own records, for a rule a later phase's Unsupported_Kd would hide.
    internal static void AssertBindingRecordsAtLines(string form, string program, string records)
        => AssertLines(form, program, records, BindingErrors(MinimalEmissionTest.Analyze(program)));

    // A program's published Errors as AssertRecordsAtLines reads them: `Code: source line`, each pair once, sorted.
    internal static string[] RecordsAtLines(string program)
        => [.. PublishedErrors(MinimalEmissionTest.Analyze(program)).Select(x => $"{x.Code}: {LineAt(program, x.Span.Start)}").Distinct().Order(StringComparer.Ordinal)];

    // The problem codes of a Comparison Loan conflict: the conflicting access decides the code (DIAGNOSTICS' A6 code table, MirAnalysisTest.A6Rows).
    internal static bool IsLoanConflict(this DiagnosticCode code)
        => code is DiagnosticCode.ComparisonLoanConflict_Kd or DiagnosticCode.CallReservationConflict_Kd or DiagnosticCode.CallActivationConflict_Kd or DiagnosticCode.PlacementActivationConflict_Kd;

    // The problem codes of an unproven Origin obligation: what is unproven decides the code (DIAGNOSTICS' A6 code table, MirAnalysisTest.A6Rows).
    internal static bool IsUnprovenOrigin(this DiagnosticCode code)
        => code is DiagnosticCode.UnsatisfiedOriginRelation_Kd or DiagnosticCode.UnprovenOriginRelation_Kd;

    // Every order of up to four declarations, else each rotation of the declarations and of their reverse.
    internal static IEnumerable<int[]> Orders(int count)
    {
        if (count <= 4)
        {
            return Permutations(Enumerable.Range(0, count).ToArray());
        }

        return Enumerable.Range(0, count).SelectMany(r => new[] { false, true }.Select(reverse =>
            Enumerable.Range(0, count).Select(i => reverse ? count - 1 - ((i + r) % count) : (i + r) % count).ToArray()));
    }

    /// <summary>Gets a node's location as its document and start offset; a library document is <c>Kimi/</c> and its file name.</summary>
    /// <param name="node">The node.</param>
    /// <returns>The location, or <c>?</c> without a node.</returns>
    internal static string Location(Koto? node)
        => node is null ? "?" : Document(node) + ":" + node.Span.Start;

    private static IEnumerable<int[]> Permutations(int[] items)
        => items.Length <= 1 ? [items] : items.SelectMany((x, i) => Permutations([.. items.Where((_, j) => j != i)]).Select(rest => (int[])[x, .. rest]));

    // A program in every order of its definitions and of each declaration's functions, the written one first; past 32 orders, 32 spread over
    // all of them (by a step near the golden ratio with no factor in common with their number, so none comes twice).
    private static IEnumerable<string> ProgramOrders(string program)
    {
        var groups = new List<int[][]>();
        _ = Verification.AssociatedInferenceWorkloads.Arranged(program, count =>
        {
            groups.Add([.. Orders(count)]);
            return groups[^1][0];
        });
        var total = groups.Aggregate(BigInteger.One, static (x, group) => x * group.Length);
        var step = total * 618 / 1000;
        while (!BigInteger.GreatestCommonDivisor(step, total).IsOne)
        {
            step++;
        }

        for (var i = 0; i < 32 && i < total; i++)
        {
            var (at, next) = ((i * step) % total, 0);
            yield return Verification.AssociatedInferenceWorkloads.Arranged(program, _ =>
            {
                var group = groups[next++];
                at = BigInteger.DivRem(at, group.Length, out var order);
                return group[(int)order];
            });
        }
    }

    private static string Document(Koto? node)
    {
        var path = node?.CodeContext?.SourceDocument?.Path;
        return path is null ? "?" : path.StartsWith("compiler://", StringComparison.Ordinal) ? Library + path[(path.LastIndexOf('/') + 1)..] : path;
    }

    private static void AssertLines(string form, string program, string records, TestDiagnostic[] errors)
    {
        // SPEC 8.2.3: a premise error's record relates the premises that linked it (role `premise`); an entry naming them after ` <- `
        // asserts them, in source order.
        var actual = errors.GroupBy(x => (x.Code, Line: LineAt(program, x.Span.Start)))
            .Select(g => (g.Key.Code, g.Key.Line, Premises: string.Join("; ", g.Select(x => LinkedPremises(program, x)).Where(static x => x.Length != 0).Distinct()))).ToArray();
        var entries = records.Split(" | ", StringSplitOptions.RemoveEmptyEntries);
        var expected = entries.Where(static x => x != "...").ToArray();
        var named = expected.All(e => actual.Any(a => NamesRecord(e, a.Code, a.Line, a.Premises)));
        var unnamed = actual.Any(a => a.Code is nameof(DiagnosticCode.Unsupported_Kd) or nameof(DiagnosticCode.InternalInvariant_Kd) && !expected.Any(e => e.StartsWith($"{a.Code}: ", StringComparison.Ordinal)));
        var counted = entries.LastOrDefault() == "..." || actual.Length == expected.Length;
        Assert.True(named && !unnamed && counted, $"{form}: expected [{records}], found [{string.Join(" | ", actual.Select(static x => $"{x.Code}: {x.Line}{(x.Premises.Length == 0 ? null : " <- " + x.Premises)}"))}]");
    }

    private static string LinkedPremises(string program, TestDiagnostic record)
        => string.Join("; ", record.Related?.Where(static r => r.Role == "premise" && r.Span is not null).Select(r => LineAt(program, r.Span!.Value.Start)) ?? []);

    private static bool NamesRecord(string entry, string code, string line, string premises)
    {
        var colon = entry.IndexOf(": ", StringComparison.Ordinal);
        var (wanted, at) = (entry[..colon], entry[(colon + 2)..]);
        var linked = at.IndexOf(" <- ", StringComparison.Ordinal);
        if (linked >= 0 && at[(linked + 4)..] != premises)
        {
            return false;
        }

        at = linked < 0 ? at : at[..linked];
        var category = wanted == "Resource" && Enum.TryParse<DiagnosticCode>(code, out var parsed) && DiagnosticEntries.TryGet(parsed, out var written) &&
            written.Category == Kimi.Diagnostics.DiagnosticCategory.Resource;
        return (wanted == code || wanted == "*" || category) && (at == "*" || at == line);
    }

    // The name line of the top-level declaration that holds the offset.
    private static string DefinitionAt(string text, int offset)
    {
        offset = Math.Min(offset, text.Length - 1);
        while (offset > 0 && (text[offset - 1] != '\n' || text[offset] is ' ' or '\n'))
        {
            offset--;
        }

        return LineAt(text, offset);
    }

    private static string LineAt(string text, int offset)
    {
        var start = text.LastIndexOf('\n', Math.Max(offset - 1, 0)) + 1;
        var end = text.IndexOf('\n', offset);
        return text[start..(end < 0 ? text.Length : end)].Trim();
    }
}
