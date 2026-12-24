// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Globalization;
using System.Text;
using System.Text.Json;
using Kimi.Compiler;
using Kimi.Compiler.Mir;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

/// <summary>The semantic snapshot of the compiler reduction (docs/dev/COMPILER_ARCHITECTURE.md, R2a): the Binding facts of every
/// syntax node and the published records over the Kimi library, the milestone programs and the snippets of <c>tests/diagnostics</c>,
/// so a structural change shows that it leaves every semantic result unchanged.</summary>
/// <remarks><c>KIMI_SEMANTIC_SNAPSHOT=write</c> writes one file per case into the directory <c>KIMI_SEMANTIC_BASELINE</c>;
/// <c>check</c> compares the current snapshot with that directory and, when <c>KIMI_SEMANTIC_OUTPUT</c> names a directory, writes the
/// current snapshot and its differences there. Without a mode the test reports a skip and its reason.
/// <c>KIMI_SEMANTIC_HIR=1</c> publishes the HIR columns before the ownership analysis and adds a <c>.hir.txt</c> file per case: one
/// line per node with its id, Op, Res, a jump's target, its completion, the Adjust its consumer gives it, its Place and its expansion
/// (R2b). <c>KIMI_SEMANTIC_MIR=1</c> builds the MIR before the ownership analysis and adds a <c>.mir.txt</c> file per case: the MIR dump of
/// its module's bodies, construction records and validator findings (R3).</remarks>
public sealed class SemanticSnapshotTest
{
    [Fact]
    public void SnapshotsAreDeterministic()
    {
        string[] names = ["milestone/Milestone1", "pair/" + PairCases()[0].Name];
        var first = names.Select(static x => Take(x, false).Text).ToArray();
        Assert.Equal(first, names.Select(static x => Take(x, false).Text));
        Assert.All(first, static x => Assert.Contains(" Resolved t=", x, StringComparison.Ordinal));
    }

    [Fact]
    public void RequestedSnapshotMatchesTheBaseline()
    {
        var mode = Environment.GetEnvironmentVariable("KIMI_SEMANTIC_SNAPSHOT");
        Assert.SkipWhen(string.IsNullOrEmpty(mode), "semantic comparison not configured");

        Assert.True(mode is "write" or "check", $"KIMI_SEMANTIC_SNAPSHOT is write or check, not '{mode}'.");
        var baseline = Environment.GetEnvironmentVariable("KIMI_SEMANTIC_BASELINE");
        Assert.False(string.IsNullOrEmpty(baseline), "KIMI_SEMANTIC_BASELINE names the baseline directory.");
        var hir = Environment.GetEnvironmentVariable("KIMI_SEMANTIC_HIR") == "1";
        var mir = Environment.GetEnvironmentVariable("KIMI_SEMANTIC_MIR") == "1";
        var names = CaseNames();
        var snapshots = new (string Text, string Hir, string Mir)[names.Length];
        Parallel.For(0, names.Length, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) }, i => snapshots[i] = Take(names[i], hir, mir));
        var files = names.Select(static (x, i) => (File: FileName(x), Index: i, Kind: 0))
            .Concat(hir ? names.Select(static (x, i) => (File: FileName(x)[..^4] + ".hir.txt", Index: i, Kind: 1)) : [])
            .Concat(mir ? names.Select(static (x, i) => (File: FileName(x)[..^4] + ".mir.txt", Index: i, Kind: 2)) : []).ToArray();
        if (mode == "write")
        {
            Write(baseline, files, snapshots);
            return;
        }

        var output = Environment.GetEnvironmentVariable("KIMI_SEMANTIC_OUTPUT");
        if (!string.IsNullOrEmpty(output))
        {
            Write(output, files, snapshots);
        }

        var differences = new List<string>();
        var expected = Directory.GetFiles(baseline, "*.txt", SearchOption.AllDirectories)
            .Select(x => Path.GetRelativePath(baseline, x).Replace('\\', '/'))
            .Where(x => (hir || !x.EndsWith(".hir.txt", StringComparison.Ordinal)) && (mir || !x.EndsWith(".mir.txt", StringComparison.Ordinal))).ToHashSet(StringComparer.Ordinal);
        foreach (var (file, index, kind) in files)
        {
            if (!expected.Remove(file))
            {
                differences.Add($"{file}: added");
                continue;
            }

            if (FirstDifference(File.ReadAllText(Path.Combine(baseline, file)), Of(snapshots[index], kind)) is { } difference)
            {
                differences.Add($"{file}:{difference}");
            }
        }

        differences.AddRange(expected.Order(StringComparer.Ordinal).Select(static x => $"{x}: removed"));
        if (!string.IsNullOrEmpty(output))
        {
            File.WriteAllLines(Path.Combine(output, "differences.txt"), differences, new UTF8Encoding(false));
        }

        Assert.True(differences.Count == 0, $"{differences.Count} of {names.Length} cases differ:\n{string.Join('\n', differences.Take(50))}");
    }

    /// <summary>Lists the corpus: the library, every milestone program and every mutation, syntax and pair case of <c>tests/diagnostics</c>.</summary>
    /// <returns>The case names.</returns>
    internal static string[] CaseNames()
    {
        var milestones = Directory.GetFiles(DiagnosticCorpus.RepositoryPath("tests", "milestones"), "Milestone*.kimi")
            .Select(static x => "milestone/" + Path.GetFileNameWithoutExtension(x));
        var mutations = DiagnosticCorpus.Mutations.Select(static x => "mutation/" + x.Name);
        var syntax = DiagnosticCorpus.SyntaxCases.Select(static x => "syntax/" + x.Name);
        var pairs = PairCases().Select(static x => "pair/" + x.Name);
        string[] names = ["library", .. milestones.Concat(mutations).Concat(syntax).Concat(pairs).Order(StringComparer.Ordinal)];
        Assert.Equal(names.Length, names.Select(FileName).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        return names;
    }

    /// <summary>Binds a case of the corpus, as every snapshot does: the library case binds an empty program.</summary>
    /// <param name="name">The case name.</param>
    /// <returns>The bound compilation and the module the case prints: the library for the library case, else the program.</returns>
    internal static (Compilation Compilation, Kotonoha Module) Bind(string name)
    {
        var c = Compilation.CreateForTest();
        Assert.True(c.Prepare(TargetProfile.Windows.Target));
        c.Kotonoha.AddSource(new SourceDocument("Program.kimi", Source(name)));
        c.Bind();
        c.Binding.CheckStartup(OutputKind.Application);
        return (c, name == "library" ? c.Library.Kotonoha : c.Kotonoha);
    }

    /// <summary>Gets the source of a case of the corpus or of the diagnostic snapshot's (<see cref="DiagnosticSnapshotTest.CaseNames"/>):
    /// the library case's is empty and a pair case's its row's; every other kind's is the diagnostic snapshot's
    /// (<see cref="DiagnosticSnapshotTest.Source"/>).</summary>
    /// <param name="name">The case name.</param>
    /// <returns>The source text.</returns>
    internal static string Source(string name)
        => name == "library" ? string.Empty
            : name.StartsWith("pair/", StringComparison.Ordinal) ? PairCases().Single(x => x.Name == name[5..]).Source : DiagnosticSnapshotTest.Source(name);

    /// <summary>Gets the first line at which two texts differ, as <c>line: before -> after</c> (<c>&lt;end&gt;</c> past a text's last
    /// line), or null when they are equal.</summary>
    /// <param name="before">The expected text.</param>
    /// <param name="after">The actual text.</param>
    /// <returns>The first difference, or null.</returns>
    internal static string? FirstDifference(string before, string after)
    {
        var (earlier, later) = (before.Split('\n'), after.Split('\n'));
        var line = 0;
        while (line < earlier.Length && line < later.Length && earlier[line] == later[line])
        {
            line++;
        }

        return line < earlier.Length || line < later.Length
            ? $"{line + 1}: {(line < earlier.Length ? earlier[line] : "<end>")} -> {(line < later.Length ? later[line] : "<end>")}" : null;
    }

    /// <summary>Takes the snapshot of a case; with <paramref name="hir"/> the HIR columns are published before the ownership analysis
    /// and printed too, and with <paramref name="mir"/> the MIR is built before it and dumped.</summary>
    /// <param name="name">The case name.</param>
    /// <param name="hir">Whether to publish and print the HIR columns.</param>
    /// <param name="mir">Whether to build and dump the MIR.</param>
    /// <returns>The semantic snapshot, the HIR snapshot and the MIR dump (each empty when not requested).</returns>
    internal static (string Text, string Hir, string Mir) Take(string name, bool hir, bool mir = false)
    {
        var printer = new SemanticPrinter(hir);
        var dump = new StringBuilder();
        try
        {
            var (c, module) = Bind(name);
            if (hir)
            {
                HirTables.Publish(c);
            }

            // The library case dumps every library body, as the library check builds them (PLAN G951 U2-T: Compilation's own build holds
            // only the library bodies its program reaches); a program's case dumps Compilation's build.
            var program = !mir ? null : module == c.Library.Kotonoha ? MirBuildTest.LibraryRange(c) : c.BuildMir();
            c.Analyze();
            if (program is not null)
            {
                MirDump.Write(program, module.Syntax.Module, dump);
            }

            printer.Print(c, module);
        }
        catch (Exception exception)
        {
            printer.Fail(exception);
        }

        return (printer.ToString(), printer.Hir, dump.ToString());
    }

    private static PairCaseRow[] PairCases()
        => JsonSerializer.Deserialize<PairCaseRow[]>(File.ReadAllText(DiagnosticCorpus.RepositoryPath("tests", "diagnostics", "pair-cases.json")))!;

    private static string FileName(string name)
    {
        var builder = new StringBuilder(name.Length + 4);
        foreach (var c in name)
        {
            builder.Append(char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or '/' ? c : '_');
        }

        return builder.Append(".txt").ToString();
    }

    private static void Write(string directory, (string File, int Index, int Kind)[] files, (string Text, string Hir, string Mir)[] snapshots)
    {
        foreach (var (file, index, kind) in files)
        {
            var path = Path.Combine(directory, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, Of(snapshots[index], kind), new UTF8Encoding(false));
        }
    }

    // A case's semantic snapshot (kind 0), HIR snapshot (1) or MIR dump (2).
    private static string Of((string Text, string Hir, string Mir) snapshot, int kind) => kind switch { 0 => snapshot.Text, 1 => snapshot.Hir, _ => snapshot.Mir };

    /// <summary>Prints one line per node in pre-order and then the published records. Every fact the snapshot compares is read here,
    /// so a change of where the compiler stores a fact changes only this printer.</summary>
    internal sealed class SemanticPrinter(bool hir) : KotoVisitor
    {
        private readonly StringBuilder text = new();
        private readonly StringBuilder? hir = hir ? new() : null;
        private readonly Dictionary<object, string> types = new(ReferenceEqualityComparer.Instance);
        private int depth;
        private Koto? generated;
        private Binding? binding; // The printed compilation's, whose facts a node's line and whose HIR plans its row read; written only by Attach.

        internal string Hir => this.hir?.ToString() ?? string.Empty;

        // The printed compilation's published facts (PLAN G949 Stage 2 U3, B's U3 ruling 34 (a)): every node's, a library node's included,
        // is read through the compilation the printer is attached to, never through the node's own compilation (a frozen library node has
        // none).
        private SemanticQuery Query => (this.binding ?? throw new InvalidOperationException("A node is printed before Attach.")).Semantics;

        public override void Visit(Koto node)
        {
            if (ReferenceEquals(node, this.generated))
            {
                this.generated = null;
            }

            this.Node(node);
            this.depth++;
            base.Visit(node);
            this.depth--;
        }

        public override string ToString()
            => this.text.ToString();

        internal static string Origin(BoundOrigin origin)
        {
            var builder = new StringBuilder();
            builder.Append(origin.Kind);
            if (origin.Name != origin.Kind.ToString())
            {
                builder.Append(':').Append(origin.Name);
            }

            if (origin.Binder is { } binder)
            {
                builder.Append('@').Append(CompilationTestHelper.Location(binder)).Append('#').Append(origin.Slot);
            }

            if (origin.Operands.Count != 0)
            {
                builder.Append('(').AppendJoin('&', origin.Operands.Select(Origin)).Append(')');
            }

            return builder.ToString();
        }

        // Attaches the compilation whose nodes the printer visits: a node's line reads that compilation's published facts (Query) and a
        // HIR row its Binding's plans. Print attaches its compilation; a caller printing nodes directly attaches first.
        internal void Attach(Compilation compilation) => this.binding = compilation.Binding;

        // The tree, the outcome of each phase, the MIR side (MirTargetSide.MirSide: Binding's records without the twins, then the MIR's
        // rows; R6-check H10a D8) and the published records.
        internal void Print(Compilation compilation, Kotonoha kotonoha)
        {
            this.Attach(compilation);

            // The generated function of top-level statements is printed once: where the tree holds it, or else after the tree.
            this.generated = kotonoha.GeneratedFunction;
            this.Visit(kotonoha.RootKoto);
            if (this.generated is { } generated)
            {
                this.text.Append("# generated\n");
                this.Visit(generated);
            }

            var text = this.text;
            var (binding, startup, ownership) = (compilation.Binding.Result, compilation.Binding.Startup, compilation.Analysis);
            var body = startup.Kind == StartupKind.Implicit ? compilation.Kotonoha.GeneratedFunction : startup.Symbol?.Declaration;
            text.Append("= binding ").Append(binding.Mode).Append(' ').Append(binding.ResolvedCount).Append('/').Append(binding.UnresolvedCount).Append('/').Append(binding.InvalidCount)
                .Append(" startup ").Append(startup.Kind).Append(' ').Append(startup.IsComplete).Append(' ').Append(CompilationTestHelper.Location(body))
                .Append(" ownership ").Append(ownership.IsVerified).Append(' ').Append(ownership.ErrorCount).Append('\n');
            foreach (var (requirement, code, node) in MirTargetSide.MirSide(compilation))
            {
                text.Append(requirement is { } failure ? $"? binding {code} {(BindingRequirement)failure.Kind} " : $"? mir {code} ")
                    .Append(CompilationTestHelper.Location(node)).Append('+').Append(node.Span.Length).Append('\n');
            }

            foreach (var diagnostic in TestDiagnostics.Of(compilation))
            {
                text.Append("! ").Append(diagnostic).Append('\n');
            }
        }

        internal void Fail(Exception exception)
            => this.text.Append("exception ").Append(exception.GetType().Name).Append(": ").Append(exception.Message.Split('\n')[0]).Append('\n');

        internal string Type(BoundType? type)
        {
            if (type is null)
            {
                return "-";
            }

            if (this.types.TryGetValue(type, out var known))
            {
                return known;
            }

            var builder = new StringBuilder();
            if (type.Kind != BoundTypeKind.Primitive)
            {
                builder.Append(type.Kind).Append(':');
            }

            builder.Append(type.Name);
            if (type.Kind != BoundTypeKind.Primitive && type.Symbol is { } symbol)
            {
                builder.Append('@').Append(CompilationTestHelper.Location(symbol.Declaration));
            }

            if (type.Semantics != SemanticsKind.Owner)
            {
                builder.Append('/').Append(type.Semantics);
            }

            if (type.Components.Count != 0)
            {
                builder.Append('<').AppendJoin(',', type.Components.Select(this.Type)).Append('>');
            }

            if (type.Length != 0 || type.LengthExpression is not null)
            {
                builder.Append('[').Append(type.LengthExpression is { } expression ? Length(expression) : type.Length.ToString(CultureInfo.InvariantCulture)).Append(']');
            }

            if (type.LengthArguments.Length != 0)
            {
                builder.Append("[[").AppendJoin(',', type.LengthArguments.Select(Length)).Append("]]");
            }

            if (type.Origin is { } origin)
            {
                builder.Append(" @").Append(Origin(origin));
            }

            if (type.OriginArguments.Count != 0)
            {
                builder.Append('{').AppendJoin(',', type.OriginArguments.Select(Origin)).Append('}');
            }

            known = builder.ToString();
            this.types.Add(type, known);
            return known;
        }

        internal void Node(Koto node)
        {
            if (this.hir is { } hir)
            {
                hir.Append(node.SyntaxId).Append(' ').Append(HirTables.Op(node));
                if (HirTables.ResOf(node) is not HirRes.None and var res)
                {
                    hir.Append(' ').Append(res);
                }

                if (HirTables.Op(node) is HirOp.Jump or HirOp.Continue && HirTables.PlanOf(node).Plan is Koto target)
                {
                    hir.Append(" ->").Append(target.SyntaxId);
                }

                if (HirTables.CompletionOf(node) is not HirCompletion.Unset and var completion)
                {
                    hir.Append(' ').Append(completion);
                }

                if (HirTables.AdjustOf(node) is { Acquire: not HirAcquire.Unset } adjust)
                {
                    hir.Append(" @").Append(adjust.Acquire);
                    if (adjust.Adaptation != HirAdaptation.None)
                    {
                        hir.Append('/').Append(adjust.Adaptation);
                    }
                }

                if (HirTables.PlaceOf(node) is { Kind: not HirPlaceKind.Unset } place)
                {
                    hir.Append(" ^").Append(place.Kind);
                    if (place.Layers != 0)
                    {
                        hir.Append('+').Append(place.Layers);
                    }
                }

                if (ExpansionPlan.Of(this.binding ?? throw new InvalidOperationException("A HIR row is printed before Attach."), node) is { } expansion)
                {
                    hir.Append(" !").Append(expansion.Kind);
                    if (expansion.First is not null || expansion.Second is not null)
                    {
                        hir.Append(':').Append(expansion.First?.Target.Name).Append('/').Append(expansion.Second?.Target.Name);
                    }

                    // A selection by case: its index call and its decider (HirTables.CaseDecider).
                    if (expansion.Shared is { } shared)
                    {
                        hir.Append('|').Append(shared.Target.Name).Append('?').Append(this.Type(HirTables.CaseDecider(this.binding!, node)));
                    }

                    // Max(First, Second) is the prepared position only while an interpolation's ExpansionPlan has no First (C3 publishes 0 on its calls); giving it one moves this golden and HirFormsTest's.
                    var prepared = Math.Max(expansion.First?.Prepared ?? -1, expansion.Second?.Prepared ?? -1); // Its call's (CallPlan.Prepared).
                    hir.Append(prepared >= 0 ? "#" + prepared : string.Empty).Append(expansion.Direct ? "*" : string.Empty);
                }

                // A value call by case: its decider (HirTables.CaseDecider; PLAN G13).
                if (node is InvocationKoto && HirTables.CaseDecider(this.binding!, node) is { } caseDecider)
                {
                    hir.Append(" ?").Append(this.Type(caseDecider));
                }

                hir.Append('\n');
            }

            var text = this.text;
            text.Append(this.depth).Append(' ').Append(CompilationTestHelper.Location(node)).Append('+').Append(node.Span.Length).Append(' ').Append(node.Akind);
            if (this.Query.StateOf(node) != BindingState.Unvisited)
            {
                text.Append(' ').Append(this.Query.StateOf(node));
            }

            if (this.Query.FailureOf(node) != BindingRequirement.None)
            {
                text.Append('/').Append(this.Query.FailureOf(node));
            }

            if (this.Query.TypeOf(node) is { } type)
            {
                text.Append(" t=").Append(this.Type(type));
            }
            else if (this.Query.OriginOf(node) is { } origin)
            {
                text.Append(" o=").Append(Origin(origin));
            }

            if (this.Query.SymbolOf(node) is { } symbol)
            {
                text.Append(" s=").Append(Symbol(symbol));
            }

            if (this.Query.ErasedTypeOf(node) is { } erased)
            {
                text.Append(" erased=").Append(this.Type(erased));
            }

            if (HirTables.PlanOf(node).Formatting is { } formatting)
            {
                text.Append(" format=").Append(formatting.Active);
            }

            if (node is InvocationKoto invocation)
            {
                this.Call(" call", invocation);
            }

            if (node is BinaryKoto binary && HirTables.State(binary) == BindingState.Resolved)
            {
                this.Call(" arithmetic", HirTables.ArithmeticStorage(binary) is { Active: true } arithmetic ? arithmetic.Call : null);
                this.Call(" comparison", HirTables.ComparisonActive(binary) ? HirTables.ComparisonStorage(binary) : null);
            }

            if (node is UnaryKoto unary && HirTables.State(unary) == BindingState.Resolved)
            {
                this.Call(" arithmetic", HirTables.ArithmeticStorage(unary) is { Active: true } arithmetic ? arithmetic.Call : null);
            }

            if (node is ConversionKoto conversion)
            {
                text.Append(" conversion=").Append(this.Query.ConversionOf(conversion).Kind);
                this.Call(" creation", this.Query.ConversionOf(conversion).Creation);
                if (this.Query.ConversionOf(conversion).Folded is { } folded)
                {
                    text.Append(" folded=").Append(folded.ToString(CultureInfo.InvariantCulture));
                }
            }

            if (node is IsKoto test)
            {
                text.Append(" constraint=").Append(this.Query.ConstraintOf(test)?.Kind.ToString() ?? "-");
                if (test.IsRuntimeTest)
                {
                    text.Append(" runtime").Append(test.IsNegated ? "-not" : string.Empty).Append(this.Query.RuntimeTestOf(test) is null ? string.Empty : "-bound");
                }
            }

            if (node is MemberAccessKoto access && HirTables.IsDirectStorage(access))
            {
                text.Append(" direct");
            }

            if (node is ForKoto loop && this.Query.IterationOf(loop).Plan is { } iteration)
            {
                this.Call(" next", iteration.Next);
            }

            if (node is FunctionKoto function && HirTables.ClosureStorage(function) is { } closure)
            {
                text.Append(" closure=").Append(this.Type(closure.Signature)).Append(" environment=").Append(this.Type(closure.EnvironmentType))
                    .Append(" receiver=").Append(closure.Receiver).Append(" captures=").Append(closure.Captures.Count);
            }

            if (node is ArrayLiteralKoto array && HirTables.FillCount(array) is { } fill)
            {
                text.Append(" fill=").Append(Length(fill));
            }

            text.Append('\n');
        }

        private static string Symbol(BindingSymbol? symbol)
            => symbol is null ? "-" : $"{symbol.Kind}:{symbol.Name}@{CompilationTestHelper.Location(symbol.Declaration)}";

        private static string Length(BoundLength? length)
            => length is null ? "_" : length.IsConstant ? length.Value.ToString(CultureInfo.InvariantCulture) :
                length.Parameter is { } parameter ? "$" + parameter.Name + "@" + CompilationTestHelper.Location(parameter.Declaration) : $"({Length(length.Left)} {length.Operation} {Length(length.Right)})";

        // The call facts: callee kind, target, result Type and mode, Type and length arguments, and the argument mapping.
        private void Call(string label, InvocationKoto? invocation)
        {
            if (invocation is null)
            {
                return;
            }

            var text = this.text;
            if (this.Query.CallOf(invocation) is { } call)
            {
                text.Append(label).Append('=').Append(call.Kind == CalleeKind.Virtual ? call.VirtualIsDirect ? "virtual-direct" : "virtual" : "direct")
                    .Append(' ').Append(Symbol(call.Target)).Append(" -> ").Append(this.Type(call.ReturnType));
                if (call.TypeArguments.Length != 0)
                {
                    text.Append(" types=[").AppendJoin(',', call.TypeArguments.ToArray().Select(this.Type)).Append(']');
                }

                if (call.LengthArguments.Length != 0)
                {
                    text.Append(" lengths=[").AppendJoin(',', call.LengthArguments.ToArray().Select(Length)).Append(']');
                }

                text.Append(" map=[").AppendJoin(',', call.ArgumentToParameter.ToArray().Select(static x => x.ToString(CultureInfo.InvariantCulture))).Append(']');
                // A selected requirement's call: its pin carries the group (DECISIONS R7-M210).
                if (call.Pin?.Requirements is not null)
                {
                    text.Append(" requirement=").Append(Symbol(call.Target));
                }
            }
            else if (this.Query.ValueCallOf(invocation) is { } value)
            {
                text.Append(label).Append("=value ").Append(this.Type(value.Signature)).Append(" receiver=").Append(value.ReceiverKind);
            }
        }
    }

    /// <summary>One row of <c>tests/diagnostics/pair-cases.json</c>; only its name and source are read here.</summary>
    /// <param name="Name">The case name.</param>
    /// <param name="Source">The source text.</param>
    private sealed record PairCaseRow(string Name, string Source);
}
