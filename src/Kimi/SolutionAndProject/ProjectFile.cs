// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kind = Kimi.ConfigurationText.Kind;

namespace Kimi;

/// <summary>Defines the common settings serialized in a <c>.kimiproj</c> file.</summary>
[TinyhandObject(ImplicitMemberNameAsKey = true)]
public partial record class ProjectFile
{
    // The settings (IMPL 20.2, in its order) and the removed names: the walk's one dispatch for a project file (ConfigurationText.Read
    // reads a name's row, then its value by the row's kind). A name without a row is not a setting. Each row but a Removed one names a member; Text is a Map row's
    // entry noun and a Removed row's note. A new setting adds a row and its member, a removal a Removed row (as KimiOptions.Table).
    private static readonly (string Name, Kind Kind, string? Text)[] Settings =
    [
        ("OutputKind", Kind.Output, null),
        ("Targets", Kind.Array, null),
        ("PackageId", Kind.Value, null),
        ("PackageVersion", Kind.Value, null),
        ("LangVersion", Kind.Value, null),
        ("Alias", Kind.Array, null),
        ("CompileTimeSettings", Kind.Map, "compile-time setting"),
        ("Dependencies", Kind.Map, "dependency reference"),
        ("PackageSources", Kind.Array, null),
        ("TestSources", Kind.Array, null),
        ("TestDependencies", Kind.Map, "dependency reference"),
        ("TestProjectId", Kind.Value, null),
        ("Test", Kind.Test, null),
        ("NativeRequirements", Kind.Native, null),
        ("NativeLibraries", Kind.Supplies, null),
        ("Optimization", Kind.Value, null),
        ("OutputPath", Kind.Value, null),
        ("KotonohaArray", Kind.Removed, "KotonohaArray is no longer supported. Replace it with Dependencies using PackageId, PackageVersion and a Project or Package source."),
        ("NativeBindings", Kind.Removed, NativeConfiguration.SupersededBindings),
        ("LlvmBin", Kind.Removed, "LlvmBin was removed: Kimi carries its toolchain. Remove the LlvmBin setting."),
    ];

    /// <summary>Gets or sets whether startup is selected for an Application or excluded for a Library.</summary>
    [IgnoreMember]
    public OutputKind OutputKind { get; set; }

    /// <summary>Gets or sets the LLVM-style target triples built by the project.</summary>
    public string[] Targets { get; set; } = [];

    /// <summary>Gets or sets this module's optional package ID.</summary>
    public string? PackageId { get; set; }

    /// <summary>Gets or sets this module's exact package version.</summary>
    public string? PackageVersion { get; set; }

    /// <summary>Gets or sets direct product dependencies keyed by source reference name.</summary>
    public Dictionary<string, DependencyReference> Dependencies { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Gets or sets local package candidates and publication stores.</summary>
    public PackageSource[] PackageSources { get; set; } = [];

    /// <summary>Gets or sets dependencies used only by the root's tests.</summary>
    public Dictionary<string, DependencyReference> TestDependencies { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Gets or sets explicit project-relative test-only source paths.</summary>
    public string[] TestSources { get; set; } = [];

    /// <summary>Gets or sets a stable test identity independent of solution selection and absolute paths.</summary>
    public string? TestProjectId { get; set; }

    /// <summary>Gets or sets the project's test execution settings.</summary>
    public Testing.TestSettings Test { get; set; } = new();

    /// <summary>Gets or sets the project-wide alias imports.</summary>
    public string[] Alias { get; set; } = [];

    /// <summary>Gets or sets the exact language version, or null to inherit the solution/compiler default.</summary>
    public string? LangVersion { get; set; }

    /// <summary>Gets or sets the project-relative .ll destination; null selects the profile default.</summary>
    public string? OutputPath { get; set; }

    /// <summary>Gets or sets O0 or O2 for native code generation.</summary>
    public string Optimization { get; set; } = "O2";

    /// <summary>Gets or sets per-target definition-side native requirements keyed by this module's logical name.</summary>
    public Dictionary<string, Dictionary<string, NativeRequirement>> NativeRequirements { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Gets or sets per-target native supplies. kernel32 and kimi_backend are the compiler's supplies and take no entry.</summary>
    public NativeLibraryMap NativeLibraries { get; set; } = new();

    /// <summary>Gets or sets explicitly typed compile-time scalar settings.</summary>
    /// <remarks>Preserves case-sensitive names; the file loader rejects duplicate names before dictionary deserialization.</remarks>
    public Dictionary<string, CompileTimeSetting> CompileTimeSettings { get; set; } = new(StringComparer.Ordinal);

    // The load (SPEC 23.1.2, 23.2.3; IMPL 20.1, 20.2; DECISIONS R9-M12, R9-M15): the file's failures leave only as
    // ProjectConfigurationException, one note per independent failure; any other exception is the compiler's (Faulted). The text is
    // read by the configuration walk over Settings (ConfigurationText.Read); a constructed file then passes the configuration's rules.
    // A nil is no value (DECISIONS R9-M31), so no map or array of a loaded file, and no entry or element of one, is null. Read returns
    // null only with its note, so a load without a failure has its file.
    internal static ProjectFile Load(ReadOnlySpan<byte> utf8)
    {
        List<string>? failures = null;
        var file = ConfigurationText.Read<ProjectFile>(utf8, Settings, "project file", ref failures);
        if (file is not null)
        {
            foreach (var note in DependencyConfiguration.Validate(file))
            {
                (failures ??= []).Add(note);
            }
        }

        return failures is null ? file! : throw new ProjectConfigurationException(failures);
    }

    // The one mapping of OutputKind's text: the walk's rule (ConfigurationText's Output kind) and the setter's read; null for any other
    // value.
    internal static OutputKind? KindOf(string? name) => name switch
    {
        "Application" => OutputKind.Application,
        "Library" => OutputKind.Library,
        _ => null,
    };

    // IMPL 20.3's target selection, its one rule (PLAN G1364): the configured target --Target names, else the sole configured one. No
    // target configured, a --Target the project does not configure, or several without --Target is the failure, one note each; a
    // selection is never several. Its readers add no clause: the project's own result records the failure (Project.SelectTarget, for
    // check, emit, build, test preparation and run's host rule), restore's resolution makes it the root's TargetSelection failure, the
    // check document's unit.target reads it, and the language server takes the sole target from it.
    internal (string? Target, string? Failure) SelectTarget(string? selected)
        => this.Targets.Length == 0 ? (null, "At least one compilation target must be configured.") :
            string.IsNullOrEmpty(selected) && this.Targets.Length == 1 ? (this.Targets[0], null) :
            string.IsNullOrEmpty(selected) ? (null, "One of the configured targets must be selected.") :
            this.Targets.Contains(selected, StringComparer.Ordinal) ? (selected, null) :
            (null, "The selected target is not configured in this project.");

    // The target of a check that names none (DECISIONS CS-M7): the sole configured one, else the host's among several; null where there is
    // neither. A command takes the sole one alone (SelectTarget). An implicit project's is Project.ImplicitTarget.
    internal string? DefaultTarget()
        => this.SelectTarget(null).Target ?? (TargetProfile.Host is { } host && this.Targets.Contains(host.Target, StringComparer.Ordinal) ? host.Target : null);

    // Preserve the specified text format; the walk has rejected any other name.
    [Key("OutputKind")]
    private string OutputKindName
    {
        get => this.OutputKind switch
        {
            OutputKind.Application => "Application",
            OutputKind.Library => "Library",
            _ => throw new InvalidOperationException("Invalid output kind."),
        };
        set => this.OutputKind = KindOf(value) ?? throw new InvalidOperationException("Invalid output kind.");
    }
}
