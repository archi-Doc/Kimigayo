// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;

namespace Kimi.Testing;

#pragma warning disable SA1402, CS1591 // Internal immutable execution metadata.

// The catalog, its cases and its sites are plain data: who keeps a test run keeps no compilation with it.
// Function: the test function, whose symbol names its entry body for code generation (Compilation.Generation).
internal sealed record TestCase(string TestId, string CaseId, string Name, string File, int Line, int Column, SourceRef Function);

internal sealed record TestSite(int Id, string File, int Line, int Column, string Expression, bool HasMessage, SourceRef Verification);

internal sealed class TestCatalog
{
    internal const string InvalidProjectId = "TestProjectId must be nonempty text without NUL.";

    private const string CasePrefix = "c1-";

    private readonly Dictionary<SourceRef, int> siteIds = new();

    internal string ProjectId { get; private set; } = string.Empty;

    internal string ArtifactId { get; private set; } = string.Empty;

    internal List<TestCase> Cases { get; } = new();

    internal List<TestSite> Sites { get; } = new();

    internal string[] ManifestFields { get; private set; } = [];

    /// <summary>Gets the program version the latest discovery numbered (Compilation.ProgramVersion; 0: none), which MIR code generation
    /// requires of a test build's catalog (DECISIONS R5-M136).</summary>
    internal ulong Version { get; private set; }

    internal static string Hash(string prefix, params string[] fields)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> size = stackalloc byte[4];
        foreach (var field in fields)
        {
            var bytes = Encoding.UTF8.GetBytes(field);
            BinaryPrimitives.WriteUInt32LittleEndian(size, (uint)bytes.Length);
            hash.AppendData(size);
            hash.AppendData(bytes);
        }

        return prefix + Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    /// <summary>Tells whether a text is written as a CaseId is.</summary>
    /// <param name="text">The text.</param>
    /// <returns><see langword="true"/> for the prefix with the digits of a hash.</returns>
    internal static bool IsCaseId(string text)
        => text.StartsWith(CasePrefix, StringComparison.Ordinal) && text.Length == CasePrefix.Length + (2 * SHA256.HashSizeInBytes) && !text.AsSpan(CasePrefix.Length).ContainsAnyExcept("0123456789abcdef");

    /// <summary>Gets the test project identity, a part of the test configuration that test preparation validates before the front end.</summary>
    /// <param name="project">The project.</param>
    /// <returns>The identity.</returns>
    /// <exception cref="InvalidDataException">The identity is empty or contains NUL.</exception>
    internal static string ProjectIdOf(Project project)
        => TryProjectIdOf(project) ?? throw new InvalidDataException(InvalidProjectId);

    /// <summary>Gets a project's test identity, or null when it is empty or contains NUL (test preparation reports it): IMPL 20.6.2's
    /// <c>TestProjectId</c>, else <c>PackageId</c>, else the file name of the project's input (the project file, or an implicit project's
    /// source file) as its path spells it; a project without an input (made in memory with no or several kimi files) takes <c>Name</c>
    /// + ".kimi". The identity is that text as given, never normalized, so identities compare as exact strings (DECISIONS R9-M27).</summary>
    /// <param name="project">The project.</param>
    /// <returns>The identity, or null.</returns>
    internal static string? TryProjectIdOf(Project project)
    {
        var id = project.ProjectFile.TestProjectId ?? project.ProjectFile.PackageId ??
            (project.Input is { } input ? Path.GetFileName(input) : project.Name + ".kimi");
        return string.IsNullOrWhiteSpace(id) || id.Contains('\0') ? null : id;
    }

    /// <summary>Gets the SiteId of a verification, which code generation passes for its site (SPEC 20.6.2, plan 5.6.7).</summary>
    /// <param name="verification">The verification's syntax.</param>
    /// <returns>The SiteId, or -1 for a verification discovery did not number.</returns>
    internal int SiteOf(SourceRef verification) => this.siteIds.GetValueOrDefault(verification, -1);

    internal void Discover(Compilation compilation)
    {
        if (!CompilerThread.IsCurrent)
        {
            CompilerThread.Run((this, compilation), static s =>
            {
                s.Item1.Discover(s.compilation);
                return default(ValueTuple);
            });
            return;
        }

        this.Cases.Clear();
        this.Sites.Clear();
        this.siteIds.Clear();
        this.Version = 0;
        if (!compilation.IsTestBuild || !compilation.Binding.Result.IsComplete || !compilation.Analysis.IsVerified)
        {
            throw new InvalidOperationException("Discovery requires complete test semantic verification.");
        }

        var project = compilation.Project;
        this.ProjectId = ProjectIdOf(project);

        new Collector(this, compilation).Visit(compilation.Kotonoha.RootKoto);
        this.Cases.Sort(static (a, b) => Compare(a.Name, a.File, a.CaseId, b.Name, b.File, b.CaseId));
        this.Sites.Sort(static (a, b) =>
        {
            var order = string.CompareOrdinal(a.File, b.File);
            if (order == 0)
            {
                order = a.Line.CompareTo(b.Line);
            }

            return order == 0 ? a.Column.CompareTo(b.Column) : order;
        });
        for (var i = 0; i < this.Sites.Count; i++)
        {
            this.siteIds[this.Sites[i].Verification] = i;
            this.Sites[i] = this.Sites[i] with { Id = i };
        }

        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var test in this.Cases)
        {
            if (!ids.Add(test.CaseId))
            {
                throw new InvalidDataException("Duplicate test identity: " + test.Name);
            }
        }

        var inputs = new List<string>
        {
            "kimi-test-artifact-v1", Compilation.CompilerVersion, compilation.BuildMetadata!.TargetTriple,
            compilation.BuildMetadata.LanguageVersion, this.ProjectId, project.KimiOptions.Debug.ToString(), project.ProjectFile.Optimization,
        };
        var aliases = Compilation.EffectiveAliases(project.ProjectFile.Alias).ToArray();
        Section("aliases", aliases.Length);
        inputs.AddRange(aliases);
        Section("settings", project.ProjectFile.CompileTimeSettings.Count);
        foreach (var setting in project.ProjectFile.CompileTimeSettings.OrderBy(x => x.Key, StringComparer.Ordinal))
        {
            inputs.Add(setting.Key);
            inputs.Add(Convert.ToHexStringLower(SHA256.HashData(TinyhandSerializer.SerializeToUtf8(setting.Value))));
        }

        Section("modules", compilation.SourceModules.Count());
        foreach (var module in compilation.SourceModules)
        {
            inputs.Add(module.Name);
            Section("sources", module.SourceDocuments.Count);
            // In logical declaration order (SPEC 6.2.1), whatever the read order.
            foreach (var source in module.SourceDocuments)
            {
                inputs.Add(module.LogicalName(source));
                inputs.Add(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(source.SourceText))));
                inputs.Add(source.IsTestOnly.ToString());
            }
        }

        Section("cases", this.Cases.Count);
        foreach (var test in this.Cases)
        {
            inputs.Add(test.TestId);
            inputs.Add(test.CaseId);
            inputs.Add(test.Name);
            inputs.Add(test.File);
            inputs.Add(test.Line.ToString(System.Globalization.CultureInfo.InvariantCulture));
            inputs.Add(test.Column.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        Section("sites", this.Sites.Count);
        foreach (var site in this.Sites)
        {
            inputs.Add(site.File);
            inputs.Add(site.Line.ToString(System.Globalization.CultureInfo.InvariantCulture));
            inputs.Add(site.Column.ToString(System.Globalization.CultureInfo.InvariantCulture));
            inputs.Add(site.Expression);
        }

        this.ManifestFields = inputs.ToArray();
        this.ArtifactId = Hash("a1-", this.ManifestFields);
        this.Version = compilation.ProgramVersion;

        void Section(string name, int count)
        {
            inputs.Add(name);
            inputs.Add(count.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
    }

    internal void WriteManifest(string path, string executable)
    {
        using var binary = new FileStream(executable, FileMode.Open, FileAccess.Read, FileShare.Read);
        var digest = Convert.ToHexStringLower(SHA256.HashData(binary));
        using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
        using var writer = new Utf8JsonWriter(output, new() { Indented = true });
        writer.WriteStartObject();
        writer.WriteNumber("schemaVersion", 1);
        writer.WriteString("artifactId", this.ArtifactId);
        writer.WriteString("executableSha256", digest);
        writer.WriteStartArray("canonicalFields");
        foreach (var field in this.ManifestFields)
        {
            writer.WriteStringValue(field);
        }

        writer.WriteEndArray();
        writer.WriteStartArray("cases");
        foreach (var test in this.Cases)
        {
            writer.WriteStartObject();
            writer.WriteString("testId", test.TestId);
            writer.WriteString("caseId", test.CaseId);
            writer.WriteString("name", test.Name);
            writer.WriteString("file", test.File);
            writer.WriteNumber("line", test.Line);
            writer.WriteNumber("column", test.Column);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteStartArray("sites");
        foreach (var site in this.Sites)
        {
            writer.WriteStartObject();
            writer.WriteNumber("siteId", site.Id);
            writer.WriteString("file", site.File);
            writer.WriteNumber("line", site.Line);
            writer.WriteNumber("column", site.Column);
            writer.WriteString("expression", site.Expression);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    private static int Compare(string a, string b, string c, string x, string y, string z)
    {
        var order = string.CompareOrdinal(a, x);
        if (order == 0)
        {
            order = string.CompareOrdinal(b, y);
        }

        return order == 0 ? string.CompareOrdinal(c, z) : order;
    }

    private sealed class Collector(TestCatalog catalog, Compilation compilation) : KotoVisitor
    {
        public override void Visit(Koto node)
        {
            var source = node.CodeContext.SourceDocument;
            if (node is FunctionKoto function && TestDefinition.Marker(function) is not null)
            {
                if (!TestDefinition.IsIncluded(compilation, function))
                {
                    return;
                }

                if (!TestDefinition.IsValidSyntax(function) || HirTables.Symbol(function) is not { Type: var type, ReceiverIndex: < 0 } ||
                    !ReferenceEquals(type, BoundType.Unit))
                {
                    throw new InvalidDataException("Invalid test signature: " + function.Name);
                }

                var names = new List<string>();
                for (var parent = function.Parent; parent is not null; parent = parent.Parent)
                {
                    if (parent is DeclarationContainerKoto { IsRoot: false } container)
                    {
                        names.Add(container.Name);
                    }
                }

                names.Reverse();
                var containerName = string.Join('.', names);
                var name = containerName.Length == 0 ? function.Name : containerName + "." + function.Name;
                var position = source!.GetPosition(function.Span.Start);
                var file = node.CodeContext.SourceName!;
                var testId = Hash("t1-", "kimi-test-v1", catalog.ProjectId, containerName, function.Name + "()->()", file);
                catalog.Cases.Add(new(testId, Hash(CasePrefix, "kimi-case-v1", testId, "default"), name, file, position.Line + 1, position.Character + 1, SourceRef.Of(function)));
            }

            if (node is TestVerificationKoto verification && source is not null)
            {
                var position = source.GetPosition(verification.Span.Start);
                var expression = source.SourceText.Substring(verification.Condition.Span.Start, verification.Condition.Span.Length);
                catalog.Sites.Add(new(-1, node.CodeContext.SourceName!, position.Line + 1, position.Character + 1, expression, verification.Message is not null, SourceRef.Of(verification)));
            }

            node.VisitChildren(this);
        }
    }
}
