// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Tinyhand.IO;

namespace Kimi;

/// <summary>
/// A user's configuration text, a project or solution file (IMPL 20.1, 20.2, 20.3.1): its one reader, <see cref="Read{T}"/>, shared by
/// both kinds (<see cref="ProjectFile.Load"/> and the selection's read of a solution, Solution.ReadFile). Inputs: the file's bytes, its
/// kind's settings table (ProjectFile.Settings, SolutionFile.Settings: one row per name the walk knows, each but a Removed one naming a
/// member of the kind's record) and that record's type. Outputs: the record constructed from the kept elements, or null for a
/// text that does not parse or a nil text, and one note per independent failure (SPEC 23.1.2); a nil is no value (DECISIONS R9-M31), so
/// the record holds no null map, array, entry or element. Steps: the parse (ToBinary); the walk
/// (ValidateMapNames), whose one dispatch is the table: one verdict at each key (unknown, removed, repeated), then the value by the
/// row's Kind, the kinds whose read runs compiler code (Output, Supplies) read by the walk itself; the value read, Tinyhand alone over
/// one element's path (TryRead); construction from the kept tree (Kept) with no catch, so a failed element reads as absent (a setting
/// as its default). Prohibited: a second walk or name list for a file kind (the Test map's names are that map's own keys, read by
/// ValidateTestMap, as each map's entries are its own); compiler code in a member's read (a custom formatter, a rule in a setter)
/// outside the walk (DECISIONS R9-M15), since the value read's catch would hide its defect; any other catch. Tinyhand's text reader is
/// one library call over the user's bytes with no compiler code inside, so whatever it raises is the file's failure: ToBinary surfaces
/// it as a <see cref="TinyhandException"/>, and Read makes it the file's one note. The catch spans that one call only, so it hides no
/// compiler defect (PLAN G984).
/// </summary>
internal static class ConfigurationText
{
    // How the walk reads a setting's value, one arm each. Output and Supplies are the kinds whose read runs compiler code (OutputKind's
    // setter, NativeLibraries' reader): the walk reads their values and the value read never does (DECISIONS R9-M15); a member whose
    // read gains compiler code takes a kind the walk reads.
    internal enum Kind : byte
    {
        Value, // A leaf, read alone (the value read).
        Array, // An array value is a node of its elements, each read alone; any other value is a leaf.
        Map, // A name-keyed settings map: a node of its entries, each read alone.
        Native, // A per-target map of native requirements (ValidateNativeMap).
        Supplies, // A per-target map of native supplies (ValidateNativeMap), its records read by the walk.
        Test, // The Test settings: the walk reads the map's own names (ValidateTestMap), then the value alone as a leaf.
        Output, // OutputKind's text, read by the walk.
        Removed, // Not a setting: its note, whatever its value (IMPL 20.2).
    }

    /// <summary>Reads a configuration file of one kind: the parse, the walk over the kind's settings table, then construction.</summary>
    /// <typeparam name="T">The file kind's record.</typeparam>
    /// <param name="utf8">The file's bytes.</param>
    /// <param name="settings">The file kind's settings table.</param>
    /// <param name="file">The file kind's noun ("project file"), which names the top-level position in its notes.</param>
    /// <param name="failures">Receives one note per independent failure.</param>
    /// <returns>The record constructed from the kept elements; null for a text that does not parse (its one note) or a nil text.</returns>
    internal static T? Read<T>(ReadOnlySpan<byte> utf8, (string Name, Kind Kind, string? Text)[] settings, string file, ref List<string>? failures)
        where T : class
    {
        byte[] bytes;
        var writer = TinyhandWriter.CreateFromThreadStaticBuffer();
        try
        {
            ToBinary(utf8, ref writer);
            bytes = writer.FlushAndGetArray();
        }
        catch (TinyhandException ex)
        {
            (failures ??= []).Add(ex.Message);
            return null;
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

        var frame = new TinyhandReader(Frame(bytes, ValidateMapNames<T>(bytes, ref reader, settings, file, ref failures)));
        return TinyhandSerializer.Deserialize<T>(ref frame, TinyhandSerializerOptions.ConvertToString)!;
    }

    // Converts the text to Tinyhand's binary form; a text that is not a valid configuration text raises a TinyhandException.
    private static void ToBinary(ReadOnlySpan<byte> utf8, ref TinyhandWriter writer)
    {
        try
        {
            TinyhandTreeConverter.FromUtf8ToBinary(utf8, ref writer, true);
        }
        catch (Exception ex) when (ex is not TinyhandException)
        {
            // Tinyhand's reader raises InvalidOperationException for a nesting deeper than it reads, for example.
            throw new TinyhandException(ex.Message);
        }
    }

    // The walk (PLAN G1606, G1642, G1643, G1253, G1644): every element of a container passes one sequence. Its key: a setting's or
    // entry's name (an array element has none), a setting's one verdict by its row in the file kind's settings table, in KimiOptions.Read's
    // order: a name that is not a setting (no row, or a Removed one) is its note and fails there; a setting's repeat (one per occurrence)
    // adds the duplicate note, as an entry's repeat against its container's own name set does (so a repeated setting's entries are
    // compared only with each other). Its value: a nil is no value (IMPL 20.2, DECISIONS R9-M31), so a nil setting or Test field is not
    // written (a leaf with no value read), and a nil entry or element is an ill-typed value of its position (a nil target, like any target
    // that is not a map, ReadSettingMap's note). Any other value, by the row's kind (the member's type): a name-keyed map (a map setting,
    // a native map or its target) is a node of its entries; an array (the table's Array kind, a NativeLibraries target's record array)
    // whose header is an array is a node of its elements; anything else (Test, a scalar, a header of the wrong kind) is a leaf. A
    // repeated element's value is walked as a first occurrence's. A leaf the walk does not read itself is read alone over its path (the
    // value read) when its value added no note. An element fails when its key repeats or, as a leaf, its value adds a note; Keep leaves
    // out every occurrence of a failed name and a failed element without a name alone. Returns construction's input: the kept elements,
    // a node's items under it.
    private static List<Kept> ValidateMapNames<T>(byte[] bytes, ref TinyhandReader reader, (string Name, Kind Kind, string? Text)[] settings, string file, ref List<string>? failures)
    {
        Span<bool> seen = stackalloc bool[settings.Length];
        var entries = new List<(string? Name, Kept Item, bool Failed)>();
        var count = ReadSettingMap(ref reader, "The " + file, ref failures);
        var position = "the " + file;
        for (var i = 0; i < count; i++)
        {
            var start = reader.Consumed;
            var key = ReadSettingName(ref reader, position, ref failures);
            if (key is null)
            {
                continue;
            }

            var row = Row(settings, key);
            if (row < 0 || settings[row].Kind == Kind.Removed)
            {
                // IMPL 20.2: not a setting; its note at each occurrence, whatever its value, which is never read.
                (failures ??= []).Add(row < 0 ? $"Unknown setting: {key}" : settings[row].Text!);
                reader.Skip();
                entries.Add((key, new(new(start, reader.Consumed), null, false), true));
                continue;
            }

            var at = reader.Consumed;
            var repeated = seen[row];
            seen[row] = true;
            if (repeated)
            {
                // IMPL 20.2: a setting written twice has no one value.
                (failures ??= []).Add($"Duplicate {key} setting.");
            }

            if (reader.TryReadNil())
            {
                // A nil setting is not written: a leaf with no value read, which construction reads as absent (Tinyhand's member rule).
                entries.Add((key, new(new(start, reader.Consumed), null, false), repeated));
                continue;
            }

            var before = failures?.Count ?? 0;
            List<Kept>? items = null;
            var array = false;
            var kind = settings[row].Kind;
            if (kind == Kind.Test)
            {
                ValidateTestMap(ref reader, ref failures);
            }
            else if (kind is Kind.Native or Kind.Supplies)
            {
                items = ValidateNativeMap<T>(bytes, new(start, at), ref reader, settings[row], ref failures);
            }
            else if (kind == Kind.Output)
            {
                var output = new TinyhandReader(reader.ReadRaw());
                if (output.NextMessagePackType != MessagePackType.String || ProjectFile.KindOf(output.ReadString()) is null)
                {
                    (failures ??= []).Add("OutputKind must be Application or Library.");
                }
            }
            else if (kind == Kind.Map)
            {
                if (ReadSettingMap(ref reader, key, ref failures) is var settingCount && (failures?.Count ?? 0) == before)
                {
                    var names = new HashSet<string>(StringComparer.Ordinal);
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

                        if (!names.Add(name))
                        {
                            (failures ??= []).Add($"Duplicate {settings[row].Text} name: {name}");
                        }

                        var nil = reader.IsNil;
                        reader.Skip();
                        var leaf = new Kept(new(begin, reader.Consumed), null, false);
                        if (nil || !TryRead<T>(Frame(bytes, [new(new(start, at), [leaf], false)]), out _))
                        {
                            (failures ??= []).Add(IllTyped($"{key} entry '{name}'"));
                        }

                        elements.Add((name, leaf, (failures?.Count ?? 0) != noted));
                    }

                    items = Keep(elements);
                }
            }
            else if (kind == Kind.Array && reader.NextMessagePackType == MessagePackType.Array)
            {
                array = true;
                var length = reader.ReadArrayHeader();
                var elements = new List<(string? Name, Kept Item, bool Failed)>(length);
                for (var j = 0; j < length; j++)
                {
                    var begin = reader.Consumed;
                    var nil = reader.IsNil;
                    reader.Skip();
                    var leaf = new Kept(new(begin, reader.Consumed), null, false);
                    var failed = nil || !TryRead<T>(Frame(bytes, [new(new(start, at), [leaf], true)]), out _);
                    if (failed)
                    {
                        (failures ??= []).Add(IllTyped($"{key} element {j + 1}"));
                    }

                    elements.Add((null, leaf, failed));
                }

                items = Keep(elements);
            }
            else
            {
                reader.Skip();
            }

            var element = new Kept(new(start, items is null ? reader.Consumed : at), items, array);
            if (items is null && (failures?.Count ?? 0) == before && kind is not (Kind.Output or Kind.Supplies) && !TryRead<T>(Frame(bytes, [element]), out _))
            {
                (failures ??= []).Add(IllTyped(key));
            }

            entries.Add((key, element, repeated || (items is null && (failures?.Count ?? 0) != before)));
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

    // A native map's targets (the walk's node), or null when its header fails (a leaf). A target is a node of its entries, each read
    // alone, or of its NativeLibraries records, each read alone with a self-targeted record's rules, its name its Name (the key its
    // target's dictionary reads), or a leaf: a header that fails, a nil among them. One target set per setting occurrence and one name
    // set per target occurrence: a repeated target or name would be silently overwritten by the dictionary formatter. A shorthand
    // record's rules are ValidateSupply's (its reader keeps it as read), so a shorthand record is only read.
    private static List<Kept>? ValidateNativeMap<T>(byte[] bytes, Range head, ref TinyhandReader reader, (string Name, Kind Kind, string? Text) setting, ref List<string>? failures)
    {
        var map = setting.Name;
        var before = failures?.Count ?? 0;
        if (ReadSettingMap(ref reader, map, ref failures) is var targets && (failures?.Count ?? 0) != before)
        {
            return null;
        }

        var records = setting.Kind == Kind.Supplies;
        var seen = new HashSet<string>(StringComparer.Ordinal);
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
            var repeated = !seen.Add(target);
            if (repeated)
            {
                (failures ??= []).Add($"Duplicate native target: {target}");
            }

            List<Kept>? items = null;
            var array = false;
            var names = new HashSet<string>(StringComparer.Ordinal);
            before = failures?.Count ?? 0;
            if (records && reader.NextMessagePackType == MessagePackType.Array)
            {
                array = true;
                var count = reader.ReadArrayHeader();
                var recordElements = new List<(string? Name, Kept Item, bool Failed)>(count);
                for (var j = 0; j < count; j++)
                {
                    var noted = failures?.Count ?? 0;
                    var begin = reader.Consumed;
                    var value = reader.ReadRaw();
                    string? name = null;
                    if (!TryRead<NativeLibraryInput>(value, out var record) || record is null)
                    {
                        (failures ??= []).Add(IllTyped($"{position} record {j + 1}"));
                    }
                    else if (record.Package is null && record.Name is null)
                    {
                        (failures ??= []).Add("A self-targeted NativeLibraries record requires a Name.");
                    }
                    else if (record.Package is null && !names.Add(name = record.Name!))
                    {
                        (failures ??= []).Add($"Duplicate native entry: {target}/{name}");
                    }

                    recordElements.Add((name, new(new(begin, reader.Consumed), null, false), (failures?.Count ?? 0) != noted));
                }

                items = Keep(recordElements);
            }
            else if (ReadSettingMap(ref reader, position, ref failures) is var entries && (failures?.Count ?? 0) == before)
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

                    if (!names.Add(name))
                    {
                        (failures ??= []).Add($"Duplicate native entry: {target}/{name}");
                    }

                    var nil = reader.IsNil;
                    var value = reader.ReadRaw();
                    var leaf = new Kept(new(begin, reader.Consumed), null, false);
                    if (nil || (records ? !TryRead<NativeLibraryInput>(value, out _) :
                        !TryRead<T>(Frame(bytes, [new(head, [new(new(start, at), [leaf], false)], false)]), out _)))
                    {
                        (failures ??= []).Add(IllTyped($"{position} entry '{name}'"));
                    }

                    entryElements.Add((name, leaf, (failures?.Count ?? 0) != noted));
                }

                items = Keep(entryElements);
            }

            var element = new Kept(new(start, items is null ? reader.Consumed : at), items, array);
            elements.Add((target, element, repeated || (items is null && (failures?.Count ?? 0) != before)));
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

            // A nil field is not written: construction reads it as absent (Tinyhand's member rule).
            if (reader.TryReadNil())
            {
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

                if (reader.IsNil)
                {
                    (failures ??= []).Add(IllTyped($"Test.Environment entry '{variable}'"));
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

    // A name's row in a settings table, or -1 for a name that is not a setting: names compare ordinally, as the members' keys are read.
    private static int Row((string Name, Kind Kind, string? Text)[] settings, string name)
    {
        for (var i = 0; i < settings.Length; i++)
        {
            if (settings[i].Name == name)
            {
                return i;
            }
        }

        return -1;
    }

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

    // The one spelling of a value read's failure (IMPL 20.2), naming its position: a setting, a map's entry, an array's element or a
    // NativeLibraries record (1-based).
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
}
