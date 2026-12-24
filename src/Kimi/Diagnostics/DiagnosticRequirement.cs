// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

#pragma warning disable SA1402 // The requirement and its vocabulary are one unit.

using System.Diagnostics.CodeAnalysis;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;

namespace Kimi.Diagnostics;

/// <summary>The requirement kinds of the Ownership partition: the Kind of a requirement named <c>Ownership.&lt;Kind&gt;</c>, each with
/// its row in the requirement table. Invariant: the one kind enumeration of its partition, which the ownership analysis records
/// as its failure kind. Prohibitions: no copy or mapping in an analysis; a member is removed with its last producer, and none
/// is added without the owner's approval (PD21; DepthLimit: DECISIONS R4-M153;
/// PlatformStatic: the owner's O-495 (a), the Tatara plan's decision 46; SpecializationBound: a planning decision under the owner's O-894 (B),
/// O-896 (2), K 12-18 00:31).</summary>
public enum OwnershipRequirement : byte
{
    UninitializedUse,
    PossiblyMovedUse,
    ReassignedLet,
    Unsupported,
    ComparisonLoanConflict,
    DefaultArgumentMove,
    DefaultArgumentAccess,
    DefaultArgumentBorrow,
    Internal,

    // SPEC 15.4.4: an Origin obligation that neither Binding nor the ownership analysis proves, such as an Origin nothing
    // constrains.
    UnprovenOrigin,

    // SPEC 8.6, 22.2.3: the destructions an Iterator.next or BufferWriter.reserve implementation performs exceed the
    // published effect bound of its Contract.
    EffectBound,
    CallableEffectBound,
    VirtualEffectBound,

    // SPEC 4.7, 15.1.3: an element is moved only through a static Move Path: a nonnegative integer-literal index within an
    // owned fixed array.
    StaticMovePathRequired,

    StorageLimit,

    // SPEC 23.1.1, IMPL 21.3.2: a check whose verdict rests on a Type nested past an analysis bound, the Resource record
    // OwnershipDepthLimit_Kd (A4 and A5 on MIR).
    DepthLimit,

    // SPEC 22.4.5 (the Tatara plan's decision 45): a platform member and every function it calls access no static storage (A4 on MIR).
    PlatformStatic,

    // SPEC 8.13.2 (the owner's O-894 (B), O-896 (2), O-897 (A)): a specialization's body gives its result, writes or lends no argument
    // beyond what its original's contract, read with every generic slot abstract, lets that output retain (A5 on MIR).
    SpecializationBound,
}

/// <summary>
/// The requirement a fact concerns (docs/dev/DIAGNOSTICS.md §4.1): the partition of the phase that judges it and the
/// analysis-specific kind. Its stable name, such as <c>Binding.MissingName</c>, is public vocabulary like a code name.
/// </summary>
/// <param name="Partition">The owning partition.</param>
/// <param name="Kind">The kind within the partition: an analysis failure enumeration value, or zero.</param>
public readonly record struct DiagnosticRequirement(DiagnosticPartition Partition, ushort Kind)
{
    /// <summary>Gets the requirement that inputs and configuration are established.</summary>
    public static DiagnosticRequirement Input => new(DiagnosticPartition.Input, 0);

    /// <summary>Gets the requirement that the source follows the grammar, for lexical and rule checks that name no form.</summary>
    public static DiagnosticRequirement Syntax => new(DiagnosticPartition.Syntax, 0);

    /// <summary>Gets the requirement that a form of syntax is present where the parser expects it, or absent where it is not permitted.</summary>
    /// <param name="form">The form.</param>
    /// <returns>The requirement, named <c>Syntax.&lt;Form&gt;</c>.</returns>
    public static DiagnosticRequirement SyntaxOf(SyntaxForm form) => new(DiagnosticPartition.Syntax, (ushort)form);

    /// <summary>Gets the requirement of a valid startup.</summary>
    public static DiagnosticRequirement Startup => new(DiagnosticPartition.Startup, 0);

    /// <summary>Gets the requirement of the control-flow and operand checks.</summary>
    public static DiagnosticRequirement ControlFlow => new(DiagnosticPartition.ControlFlow, 0);

    /// <summary>Gets the requirement that generation succeeds.</summary>
    public static DiagnosticRequirement Emission => new(DiagnosticPartition.Emission, 0);

    /// <summary>Gets the requirement of an ownership failure.</summary>
    /// <param name="failure">The failure.</param>
    /// <returns>The requirement.</returns>
    public static DiagnosticRequirement Ownership(OwnershipRequirement failure) => new(DiagnosticPartition.Ownership, (ushort)failure);

    /// <summary>Gets the stable name.</summary>
    public string Name => DiagnosticRequirements.NameOf(this);

    public override string ToString() => this.Name;

    /// <summary>Gets the requirement of a Binding failure.</summary>
    /// <param name="failure">The failure.</param>
    /// <returns>The requirement.</returns>
    internal static DiagnosticRequirement Binding(BindingFailure failure) => new(DiagnosticPartition.Binding, (ushort)failure);
}

/// <summary>The requirement vocabulary: stable names from each partition's kind enumeration with their descriptions, and for
/// syntax forms the phrase their diagnostics display, validated when loaded.</summary>
public static class DiagnosticRequirements
{
    private const string ResourceName = "Diagnostics.DiagnosticRequirement.tinyhand";

    private static readonly Dictionary<string, DiagnosticRequirementEntry> Entries;

    // The Binding rows' Inputs by failure, read at each derived test without a name lookup.
    private static readonly RequirementInputs[] BindingInputs = new RequirementInputs[byte.MaxValue + 1];

    // The Binding rows' Code by failure; null where the row states none (OriginRelation).
    private static readonly DiagnosticCode?[] BindingCodes = new DiagnosticCode?[byte.MaxValue + 1];

    static DiagnosticRequirements()
    {
        var assembly = typeof(DiagnosticRequirements).Assembly;
        using var stream = assembly.GetManifestResourceStream(assembly.GetName().Name + "." + ResourceName);
        byte[]? bytes = null;
        if (stream is not null)
        {
            bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
        }

        (Entries, Anomalies) = Load(bytes);
        foreach (var failure in Enum.GetValues<BindingFailure>())
        {
            if (Entries.TryGetValue(DiagnosticRequirement.Binding(failure).Name, out var entry))
            {
                BindingInputs[(int)failure] = entry.Inputs;
                BindingCodes[(int)failure] = Enum.IsDefined(entry.Code) ? entry.Code : null;
            }
        }
    }

    /// <summary>Gets every requirement a phase can judge.</summary>
    public static IEnumerable<DiagnosticRequirement> All
    {
        get
        {
            yield return DiagnosticRequirement.Input;
            foreach (var form in Enum.GetValues<SyntaxForm>())
            {
                yield return DiagnosticRequirement.SyntaxOf(form);
            }

            foreach (var failure in Enum.GetValues<BindingFailure>())
            {
                yield return DiagnosticRequirement.Binding(failure);
            }

            yield return DiagnosticRequirement.Startup;
            yield return DiagnosticRequirement.ControlFlow;
            foreach (var failure in Enum.GetValues<OwnershipRequirement>())
            {
                yield return DiagnosticRequirement.Ownership(failure);
            }

            yield return DiagnosticRequirement.Emission;
        }
    }

    /// <summary>Gets the anomalies found when the description table loaded; a valid table has none.</summary>
    public static IReadOnlyList<string> Anomalies { get; }

    /// <summary>Gets the stable name of a requirement.</summary>
    /// <param name="requirement">The requirement.</param>
    /// <returns>The name.</returns>
    public static string NameOf(DiagnosticRequirement requirement) => requirement.Partition switch
    {
        DiagnosticPartition.Input => "Input",
        DiagnosticPartition.Syntax => requirement.Kind == 0 ? "Syntax" : "Syntax." + (SyntaxForm)requirement.Kind,
        DiagnosticPartition.Binding => requirement.Kind == 0 ? "Binding" : "Binding." + (BindingFailure)requirement.Kind,
        DiagnosticPartition.Startup => "Startup",
        DiagnosticPartition.ControlFlow => "ControlFlow",
        DiagnosticPartition.Ownership => "Ownership." + (OwnershipRequirement)requirement.Kind,
        _ => "Emission",
    };

    /// <summary>Gets the short description of a requirement.</summary>
    /// <param name="requirement">The requirement.</param>
    /// <param name="description">The description.</param>
    /// <returns><see langword="true"/> when the table describes the requirement.</returns>
    public static bool TryGetDescription(DiagnosticRequirement requirement, [MaybeNullWhen(false)] out string description)
    {
        if (Entries.TryGetValue(requirement.Name, out var entry))
        {
            description = entry.Description;
            return true;
        }

        description = null;
        return false;
    }

    /// <summary>Gets the phrase a diagnostic displays for a syntax form, such as <c>expression</c> or <c>')'</c>.</summary>
    /// <param name="requirement">The requirement; only a syntax form has a phrase.</param>
    /// <param name="phrase">The phrase.</param>
    /// <returns><see langword="true"/> when the table gives the requirement a phrase.</returns>
    public static bool TryGetPhrase(DiagnosticRequirement requirement, [MaybeNullWhen(false)] out string phrase)
    {
        phrase = Entries.TryGetValue(requirement.Name, out var entry) ? entry.Phrase : null;
        return phrase is not null;
    }

    /// <summary>Gets what the derived test of a Binding requirement's problem reads: its row's <c>Inputs</c>.</summary>
    /// <param name="failure">The Binding requirement's kind.</param>
    /// <returns>The value.</returns>
    internal static RequirementInputs Inputs(BindingFailure failure) => BindingInputs[(int)failure];

    /// <summary>Gets the code a record of a Binding requirement publishes: its row's <c>Code</c>. A row without one (an Origin relation's,
    /// whose records state their own) is never asked.</summary>
    /// <param name="failure">The Binding requirement's kind.</param>
    /// <returns>The code.</returns>
    internal static DiagnosticCode Code(BindingFailure failure)
        => BindingCodes[(int)failure] ?? throw new InvalidOperationException($"Binding.{failure} states no code (InternalInvariant; R7-E5 b1).");

    /// <summary>Loads a requirement table and lists its anomalies: unknown, duplicate and missing names, empty descriptions,
    /// a syntax form without a phrase, a phrase on a requirement that is not a syntax form, and a Binding requirement without
    /// Inputs or Code, or another requirement with them.</summary>
    /// <param name="utf8">The table text, or <see langword="null"/> when the resource is missing.</param>
    /// <returns>The entries by stable name and the anomalies.</returns>
    internal static (Dictionary<string, DiagnosticRequirementEntry> Entries, string[] Anomalies) Load(byte[]? utf8)
    {
        var descriptions = new Dictionary<string, DiagnosticRequirementEntry>(StringComparer.Ordinal);
        var anomalies = new List<string>();
        DiagnosticRequirementEntry[]? entries = null;
        if (utf8 is null)
        {
            anomalies.Add("The requirement table is missing.");
        }
        else
        {
            try
            {
                entries = TinyhandSerializer.DeserializeFromUtf8<DiagnosticRequirementEntry[]>(utf8);
            }
            catch (Exception ex)
            {
                anomalies.Add("The requirement table cannot be read: " + ex.Message);
            }
        }

        var names = new HashSet<string>(All.Select(static x => x.Name), StringComparer.Ordinal);
        foreach (var entry in entries ?? [])
        {
            var isForm = entry.Name.StartsWith("Syntax.", StringComparison.Ordinal);
            var isBinding = entry.Name.StartsWith("Binding.", StringComparison.Ordinal);
            if (!names.Contains(entry.Name))
            {
                anomalies.Add($"{entry.Name}: no requirement has this name.");
            }
            else if (entry.Description.Length == 0)
            {
                anomalies.Add($"{entry.Name}: the requirement has no description.");
            }
            else if (isForm && string.IsNullOrWhiteSpace(entry.Phrase))
            {
                anomalies.Add($"{entry.Name}: the syntax form has no phrase.");
            }
            else if (!isForm && entry.Phrase is not null)
            {
                anomalies.Add($"{entry.Name}: only a syntax form has a phrase.");
            }
            else if (isBinding != Enum.IsDefined(entry.Inputs))
            {
                anomalies.Add(isBinding ? $"{entry.Name}: the Binding requirement has no Inputs." : $"{entry.Name}: only a Binding requirement has Inputs.");
            }
            else if ((isBinding && entry.Name != DiagnosticRequirement.Binding(BindingFailure.OriginRelation).Name) != Enum.IsDefined(entry.Code))
            {
                anomalies.Add(Enum.IsDefined(entry.Code) ? $"{entry.Name}: only a Binding requirement but Binding.OriginRelation states a Code." : $"{entry.Name}: the Binding requirement has no Code.");
            }
            else if (!descriptions.TryAdd(entry.Name, entry))
            {
                anomalies.Add($"{entry.Name}: the entry is duplicated.");
            }
        }

        if (entries is not null)
        {
            foreach (var name in names)
            {
                if (!descriptions.ContainsKey(name))
                {
                    anomalies.Add($"{name}: the requirement has no entry.");
                }
            }
        }

        return (descriptions, anomalies.ToArray());
    }
}

/// <summary>One entry of the requirement table.</summary>
[TinyhandObject(ImplicitMemberNameAsKey = true, EnumAsString = true)]
internal sealed partial class DiagnosticRequirementEntry
{
    public string Name { get; init; } = string.Empty;

    public string Description { get; init; } = string.Empty;

    /// <summary>Gets the phrase a syntax form displays in a message or label; it has no article and starts in lower case
    /// unless it is a quoted token or a capitalized term such as Type.</summary>
    public string? Phrase { get; init; }

    /// <summary>Gets what a Binding requirement's derived test reads; a Binding row must state it, and no other row may.</summary>
    public RequirementInputs Inputs { get; init; } = (RequirementInputs)byte.MaxValue;

    /// <summary>Gets the code a Binding requirement's records publish; every Binding row but <c>Binding.OriginRelation</c> must state it, and no
    /// other row may.</summary>
    public DiagnosticCode Code { get; init; } = (DiagnosticCode)int.MaxValue;
}

/// <summary>What the derived test of a Binding requirement's problem reads (SPEC 23.1.2; PLAN G1141): the requirement table's
/// <c>Inputs</c> column. Invariant: every <c>Binding.&lt;Kind&gt;</c> row states one value and no other row states one (a load
/// anomaly). Prohibitions: a new row is Stated or Declared; Node is removed with the last Node row (R7-E5 c2-rw).</summary>
internal enum RequirementInputs : byte
{
    /// <summary>The node's recorded inputs (Binding's RestsOnNodeInputs); temporary.</summary>
    Node,

    /// <summary>The inputs the problem's check names as Cause facts (Binding's InputsOf).</summary>
    Stated,

    /// <summary>None: the check compares only what declarations declare, so its problem is never derived.</summary>
    Declared,
}
