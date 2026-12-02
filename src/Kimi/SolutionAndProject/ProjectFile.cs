// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Tinyhand.IO;

namespace Kimi;

/// <summary>Defines the common settings serialized in a <c>.kimiproj</c> file.</summary>
[TinyhandObject(ImplicitMemberNameAsKey = true)]
public partial record class ProjectFile
{
    // The removed settings, each with the note its load fails with, whatever its value (IMPL 20.2): ValidateMapNames reads it for every
    // name it does not inspect, and the file is then discarded. A later removal adds a row.
    private static readonly (string Name, string Note)[] Removed =
    [
        ("NativeBindings", NativeConfiguration.SupersededBindings),
        ("LlvmBin", "LlvmBin was removed: Kimi carries its toolchain. Remove the LlvmBin setting."),
    ];

    /// <summary>Gets or sets whether startup is selected for an Application or excluded for a Library.</summary>
    [IgnoreMember]
    public OutputKind OutputKind { get; set; }

    /// <summary>Gets or sets the LLVM-style target triples built by the project.</summary>
    public string[] Targets { get; set; } = [];

    /// <summary>Gets or sets legacy references, retained only for migration diagnostics.</summary>
    public KotonohaIdentifier[] KotonohaArray { get; set; } = [];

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
    // ProjectConfigurationException, one note per independent failure; any other exception is the compiler's (Faulted). The text's
    // parse is one library call (ConfigurationText). Then three steps: the walk (ValidateMapNames) reads the setting names, the map
    // kinds and the settings whose read runs compiler code (WalkReadsValue); the value read reads each other element alone, a setting
    // or a settings map's entry; construction reads the kept tree (Kept), with no catch, so a failed element reads as absent (a setting
    // as its default) and the configuration's rules still report. Prohibited: compiler code in a member's read (a custom formatter, a
    // rule in a setter) outside the walk, since the value read's catch would hide its defect.
    internal static ProjectFile? Load(ReadOnlySpan<byte> utf8)
    {
        byte[] bytes;
        var writer = TinyhandWriter.CreateFromThreadStaticBuffer();
        try
        {
            ConfigurationText.ToBinary(utf8, ref writer);
            bytes = writer.FlushAndGetArray();
        }
        catch (TinyhandException ex)
        {
            throw new ProjectConfigurationException([ex.Message]);
        }
        finally
        {
            writer.Dispose();
        }

        var reader = new TinyhandReader(bytes);
        if (reader.TryReadNil())
        {
            return null;
        }

        List<string>? failures = null;
        var frame = new TinyhandReader(Frame(bytes, ValidateMapNames(bytes, ref reader, ref failures)));
        var file = TinyhandSerializer.Deserialize<ProjectFile>(ref frame, TinyhandSerializerOptions.ConvertToString)!;
        foreach (var note in DependencyConfiguration.Validate(file))
        {
            (failures ??= []).Add(note);
        }

        return failures is null ? file : throw new ProjectConfigurationException(failures);
    }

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

    // The walk (PLAN G1606): each top-level entry's name, then its value by setting. A value the walk reads as a name-keyed map (a map
    // setting, a native map or its target) is a node, which never fails: each of its entries is an element of its own. Every other
    // element is a leaf read whole (a nil, Test, a record array, a scalar); it fails when it adds a note (a repeated name, a map header
    // that fails, its own rule or an ill-typed value), and Keep leaves out every occurrence of its name. A leaf the walk does not read
    // itself is read alone (the value read). Returns construction's input: the kept elements, a node's items under it.
    private static List<Kept> ValidateMapNames(byte[] bytes, ref TinyhandReader reader, ref List<string>? failures)
    {
        HashSet<string>? names = null;
        HashSet<string>? dependencies = null;
        HashSet<string>? tests = null;
        HashSet<(string Target, string Name)>? requirements = null;
        HashSet<(string Target, string Name)>? supplies = null;
        var entries = new List<(string? Name, Kept Item, bool Failed)>();
        var testSettingsSeen = false;
        var requirementsSeen = false;
        var suppliesSeen = false;
        var mapsSeen = 0;
        var count = ReadSettingMap(ref reader, "The project file", ref failures);
        for (var i = 0; i < count; i++)
        {
            var start = reader.Consumed;
            var before = failures?.Count ?? 0;
            var key = ReadSettingName(ref reader, "the project file", ref failures);
            if (key is null)
            {
                continue;
            }

            var at = reader.Consumed;
            List<Kept>? items = null;
            var map = key == "CompileTimeSettings" ? 1 : key == "Dependencies" ? 2 : key == "TestDependencies" ? 3 : 0;
            if (key == "Test")
            {
                if (testSettingsSeen)
                {
                    (failures ??= []).Add("Repeated Test settings record.");
                    reader.Skip();
                }
                else
                {
                    testSettingsSeen = true;
                    ValidateTestMap(ref reader, ref failures);
                }
            }
            else if (key is "NativeRequirements" or "NativeLibraries")
            {
                // A repeated key would replace the whole earlier map, even when its targets differ.
                var isRequirements = key == "NativeRequirements";
                ref var keySeen = ref isRequirements ? ref requirementsSeen : ref suppliesSeen;
                if (keySeen)
                {
                    (failures ??= []).Add($"Duplicate {key} setting.");
                    reader.Skip();
                }
                else
                {
                    keySeen = true;
                    items = ValidateNativeMap(bytes, new(start, at), ref reader, ref isRequirements ? ref requirements : ref supplies, key, ref failures);
                }
            }
            else if (key == "OutputKind")
            {
                // Nil reads as absent (Application).
                var kind = new TinyhandReader(reader.ReadRaw());
                if (!kind.TryReadNil() && (kind.NextMessagePackType != MessagePackType.String || KindOf(kind.ReadString()) is null))
                {
                    (failures ??= []).Add("OutputKind must be Application or Library.");
                }
            }
            else if (map == 0)
            {
                foreach (var (name, note) in Removed)
                {
                    if (key == name)
                    {
                        (failures ??= []).Add(note);
                    }
                }

                reader.Skip();
            }
            else if ((mapsSeen & (1 << map)) != 0)
            {
                // As for the native maps, a repeated key would replace the whole earlier map.
                (failures ??= []).Add($"Duplicate {key} setting.");
                reader.Skip();
            }
            else
            {
                mapsSeen |= 1 << map;
                if (!reader.TryReadNil() && ReadSettingMap(ref reader, key, ref failures) is var settingCount && (failures?.Count ?? 0) == before)
                {
                    ref var seen = ref (map == 1 ? ref names : ref (map == 2 ? ref dependencies : ref tests));
                    var elements = new List<(string? Name, Kept Item, bool Failed)>(settingCount);
                    for (var j = 0; j < settingCount; j++)
                    {
                        var begin = reader.Consumed;
                        var noted = failures?.Count ?? 0;
                        var name = ReadSettingName(ref reader, key, ref failures);
                        if (name is null)
                        {
                            continue;
                        }

                        seen ??= new(StringComparer.Ordinal);
                        if (!seen.Add(name))
                        {
                            (failures ??= []).Add($"Duplicate {(map == 1 ? "compile-time setting" : "dependency reference")} name: {name}");
                        }

                        reader.Skip();
                        var leaf = new Kept(new(begin, reader.Consumed), null, false);
                        if (!TryRead<ProjectFile>(Frame(bytes, [new(new(start, at), [leaf], false)]), out _))
                        {
                            (failures ??= []).Add(IllTyped($"{key} entry '{name}'"));
                        }

                        elements.Add((name, leaf, (failures?.Count ?? 0) != noted));
                    }

                    items = Keep(elements);
                }
            }

            var element = new Kept(new(start, items is null ? reader.Consumed : at), items, false);
            if (items is null && (failures?.Count ?? 0) == before && !WalkReadsValue(key) && !TryRead<ProjectFile>(Frame(bytes, [element]), out _))
            {
                (failures ??= []).Add(IllTyped(key));
            }

            entries.Add((key, element, items is null && (failures?.Count ?? 0) != before));
        }

        return Keep(entries);
    }

    // A container's elements as read, in order, without the failed ones: a failed element's name has no one value (IMPL 20.2), so every
    // occurrence of it is left out and no rule reads it; a failed element without a name (an array's) is left out alone.
    private static List<Kept> Keep(List<(string? Name, Kept Item, bool Failed)> entries)
    {
        var failed = entries.Where(static x => x.Failed && x.Name is not null).Select(static x => x.Name!).ToHashSet(StringComparer.Ordinal);
        return [.. entries.Where(x => !x.Failed && (x.Name is null || !failed.Contains(x.Name))).Select(static x => x.Item)];
    }

    // A native map's targets (the walk's node), or null when the setting is a nil or its header fails (a leaf). A target is a node of its
    // entries, each read alone, or a leaf: a nil, a repeated target, a header that fails or a NativeLibraries record array. A repeated
    // target/name would be silently overwritten by the dictionary formatter. NativeLibraries' records are read here with a self-targeted
    // array record's rules; a shorthand record's rules are ValidateSupply's (its reader keeps it as read), so a shorthand record is only
    // read.
    private static List<Kept>? ValidateNativeMap(byte[] bytes, Range head, ref TinyhandReader reader, ref HashSet<(string Target, string Name)>? seen, string map, ref List<string>? failures)
    {
        var before = failures?.Count ?? 0;
        if (reader.TryReadNil() || (ReadSettingMap(ref reader, map, ref failures) is var targets && (failures?.Count ?? 0) != before))
        {
            return null;
        }

        var records = WalkReadsValue(map);
        var elements = new List<(string? Name, Kept Item, bool Failed)>(targets);
        for (var i = 0; i < targets; i++)
        {
            var start = reader.Consumed;
            var target = ReadSettingName(ref reader, map, ref failures);
            if (target is null)
            {
                continue;
            }

            var at = reader.Consumed;
            var position = $"{map} target '{target}'";
            List<Kept>? items = null;
            before = failures?.Count ?? 0;
            seen ??= new();
            if (!seen.Add((target, "\0")))
            {
                (failures ??= []).Add($"Duplicate native target: {target}");
                reader.Skip();
            }
            else if (records && reader.NextMessagePackType == MessagePackType.Array)
            {
                var count = reader.ReadArrayHeader();
                for (var j = 0; j < count; j++)
                {
                    if (!TryRead<NativeLibraryInput>(reader.ReadRaw(), out var record) || record is null)
                    {
                        (failures ??= []).Add(IllTyped(map));
                    }
                    else if (record.Package is null && record.Name is null)
                    {
                        (failures ??= []).Add("A self-targeted NativeLibraries record requires a Name.");
                    }
                    else if (record.Package is null && !seen.Add((target, record.Name!)))
                    {
                        (failures ??= []).Add($"Duplicate native entry: {target}/{record.Name}");
                    }
                }
            }
            else if (!reader.TryReadNil() && ReadSettingMap(ref reader, position, ref failures) is var entries && (failures?.Count ?? 0) == before)
            {
                var entryElements = new List<(string? Name, Kept Item, bool Failed)>(entries);
                for (var j = 0; j < entries; j++)
                {
                    var begin = reader.Consumed;
                    var noted = failures?.Count ?? 0;
                    var name = ReadSettingName(ref reader, map, ref failures);
                    if (name is null)
                    {
                        continue;
                    }

                    if (!seen.Add((target, name)))
                    {
                        (failures ??= []).Add($"Duplicate native entry: {target}/{name}");
                    }

                    var value = reader.ReadRaw();
                    var leaf = new Kept(new(begin, reader.Consumed), null, false);
                    if (records ? !TryRead<NativeLibraryInput>(value, out _) :
                        !TryRead<ProjectFile>(Frame(bytes, [new(head, [new(new(start, at), [leaf], false)], false)]), out _))
                    {
                        (failures ??= []).Add(IllTyped($"{position} entry '{name}'"));
                    }

                    entryElements.Add((name, leaf, (failures?.Count ?? 0) != noted));
                }

                items = Keep(entryElements);
            }

            var element = new Kept(new(start, items is null ? reader.Consumed : at), items, false);
            elements.Add((target, element, items is null && (failures?.Count ?? 0) != before));
        }

        return Keep(elements);
    }

    private static void ValidateTestMap(ref TinyhandReader reader, ref List<string>? failures)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        var count = ReadSettingMap(ref reader, "Test", ref failures);
        for (var i = 0; i < count; i++)
        {
            var name = ReadSettingName(ref reader, "Test", ref failures);
            if (name is null)
            {
                continue;
            }

            if (!names.Add(name) || name is not ("Timeout" or "RecoveryGrace" or "DiagnosticCount" or "DiagnosticBytes" or "LogBytes" or "Environment"))
            {
                (failures ??= []).Add("Unknown or duplicate Test setting: " + name);
                reader.Skip();
                continue;
            }

            if (name != "Environment")
            {
                reader.Skip();
                continue;
            }

            var environment = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
            var entries = ReadSettingMap(ref reader, "Test.Environment", ref failures);
            for (var j = 0; j < entries; j++)
            {
                var variable = ReadSettingName(ref reader, "Test.Environment", ref failures);
                if (variable is null)
                {
                    continue;
                }

                if (!environment.Add(variable))
                {
                    (failures ??= []).Add("Duplicate test environment name: " + variable);
                }

                reader.Skip();
            }
        }
    }

    // The one reader of a setting name, every key the map checks read (IMPL 20.1: a settings map's keys are names). Tinyhand's text
    // accepts a key that is not a name (`2="a"`), and its string reads cannot read one, so such a key is the configuration's failure:
    // its own note (SPEC 23.1.2), the key and its value skipped, null returned. The walk leaves its entry out of its map; in Test, read
    // whole, the note fails the setting.
    private static string? ReadSettingName(ref TinyhandReader reader, string map, ref List<string>? failures)
    {
        var name = reader.ReadStringIfPresent();
        if (name is null)
        {
            (failures ??= []).Add($"A setting name in {map} must be a name.");
            reader.Skip();
            reader.Skip();
        }

        return name;
    }

    // The one reader of a settings map's header (IMPL 20.1): a map, or the empty array Tinyhand's text reads `{}` as. Any other value is
    // the configuration's failure (IMPL 20.2): its own note naming the position (SPEC 23.1.2), the value skipped, no entry read.
    private static int ReadSettingMap(ref TinyhandReader reader, string map, ref List<string>? failures)
    {
        var probe = reader;
        if (probe.NextMessagePackType == MessagePackType.Map || (probe.NextMessagePackType == MessagePackType.Array && probe.ReadArrayHeader() == 0))
        {
            return reader.ReadMapHeaderOrEmptyArray();
        }

        (failures ??= []).Add($"{map} must be a map.");
        reader.Skip();
        return 0;
    }

    // The settings whose read runs compiler code (OutputKind's setter, NativeLibraries' reader), named once: the walk reads their values
    // and the value read never does (DECISIONS R9-M15). A member whose read gains compiler code joins them.
    private static bool WalkReadsValue(string setting) => setting is "OutputKind" or "NativeLibraries";

    // The value read (IMPL 20.2): Tinyhand alone reads the value, so its failure is the value's own, an ill-typed value. The members it
    // reaches are Tinyhand's formatters and plain records (DECISIONS R9-M15); a member whose read runs compiler code is the walk's.
    private static bool TryRead<T>(ReadOnlySpan<byte> value, out T? result)
    {
        var reader = new TinyhandReader(value);
        try
        {
            result = TinyhandSerializer.Deserialize<T>(ref reader, TinyhandSerializerOptions.ConvertToString);
            return true;
        }
        catch (TinyhandException)
        {
            result = default;
            return false;
        }
    }

    // The one spelling of a value read's failure (IMPL 20.2), naming its position: a setting (a NativeLibraries record's too) or a
    // map's entry.
    private static string IllTyped(string position) => $"{position} has an ill-typed value.";

    // An element of construction's input as read: a leaf (no Items) is its key and value, read whole, an array item its value; a node
    // is its key and the items of its map or array (Array, the position's shape, never the header as read) that read alone.
    private readonly record struct Kept(Range Raw, List<Kept>? Items, bool Array);

    // Writes elements as one settings map, a node's items under its key with the node's header: the frame of the value read and of
    // construction.
    private static byte[] Frame(byte[] bytes, List<Kept> elements)
    {
        var writer = TinyhandWriter.CreateFromBytePool();
        try
        {
            writer.WriteMapHeader(elements.Count);
            Write(ref writer, bytes, elements);
            return writer.FlushAndGetArray();
        }
        finally
        {
            writer.Dispose();
        }

        static void Write(ref TinyhandWriter writer, byte[] bytes, List<Kept> elements)
        {
            foreach (var (raw, items, array) in elements)
            {
                writer.WriteRaw(bytes.AsSpan(raw));
                if (items is null)
                {
                    continue;
                }

                if (array)
                {
                    writer.WriteArrayHeader(items.Count);
                }
                else
                {
                    writer.WriteMapHeader(items.Count);
                }

                Write(ref writer, bytes, items);
            }
        }
    }

    // The one mapping of OutputKind's text: the walk's rule and the setter's read; null for any other value.
    private static OutputKind? KindOf(string? name) => name switch
    {
        "Application" => OutputKind.Application,
        "Library" => OutputKind.Library,
        _ => null,
    };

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
