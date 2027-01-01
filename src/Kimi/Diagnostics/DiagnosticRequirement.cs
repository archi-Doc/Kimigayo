// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

#pragma warning disable SA1402 // The requirement and its vocabulary are one unit.

using System.Diagnostics.CodeAnalysis;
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
    // owned fixed array; static storage has none (SPEC 15.1.5).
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

/// <summary>The requirement kinds of the Binding partition: the Kind of a requirement named <c>Binding.&lt;Kind&gt;</c>, each with its
/// row in the requirement table; None is the partition's own requirement (<c>Binding</c>). Invariant: the one kind enumeration of its
/// partition, which a Binding check records as its failure (DECISIONS R7-M1, RQ9). Prohibitions: no copy or mapping in a check; a member is
/// removed with its last producer, and none is added without the owner's approval (PD21).</summary>
internal enum BindingRequirement : byte
{
    None,
    MissingName,
    MissingType,
    QualificationRequired,
    Ambiguous,
    Duplicate,
    TypeMismatch,
    NotCallable,
    NoApplicableCandidate,
    Cycle,
    Unsupported,
    CaseLimit,
    TypeHeightLimit,
    AnalysisLimit,
    ResolutionWorkLimit,
    InvalidAssignment,
    InvalidLiteral,
    Access,
    Capture,
    InvalidOrigin,
    MissingOrigin,
    InvalidTypeFormation,
    InvalidConstraint,
    InvalidSelfClause,
    NotObjectPayload,
    UnprovenConstraint,
    UnsatisfiedConstraint,
    MissingImplementation,
    IncompatibleImplementation,
    InvalidAssociatedType,
    AssociatedInference,
    InvalidPattern,
    NonExhaustiveMatch,
    InvalidTestDefinition,
    InvalidLayoutAttribute,
    ConflictingLayout,
    InvalidLibraryImport,
    MissingNativeRequirement,
    InvalidImportSignature,
    ConflictingImportSignature,
    ConflictingRuntimeSymbol,
    ConflictingImportSupply,
    DirectCallFunctionValue,
    UnavailableReservedImport,
    SplitCLayoutStorage,
    InvalidInlineLayout,

    // SPEC 15.1.5 lending rule: a bare Non-Copy Place needs @move, and a directly owned Place needs @uniq.
    TransferRequired,
    ExclusiveBorrowRequired,

    // SPEC 15.1.6: a value assigned to a pattern or for binding that is a reference into a Shared or Exclusive Subject.
    SharedBindingAssignment,
    ExclusiveBindingAssignment,

    // SPEC 3.4, 15.1.5: the layer of a Place's path that denies the requested capability.
    SharedPathAccess,
    ExclusivePathTake,

    // SPEC 7.3: one receiver shape per function group fixed by member lookup.
    ReceiverShapeMismatch,

    // SPEC 11.3: an accessor receiver has the shape of its operation, ref/Self for an instance get and uniq/Self for an instance set.
    AccessorReceiverShape,

    // SPEC 7.4: the functions of one Name acquire corresponding parameters of overlapping Types in one mode.
    ParameterShapeMismatch,

    // SPEC 10.5: a reference without a fixed expected call signature needs every Type parameter bound explicitly.
    UnboundTypeArgument,

    /// <summary>Independent call evidence does not establish a required acquisition correlation.</summary>
    UnprovenAcquisitionCorrelation,

    /// <summary>Fixing inferred constructor arguments changes or cannot verify selection.</summary>
    ConstructorSelectionChanged,

    /// <summary>A virtual or override declaration violates slot eligibility.</summary>
    VirtualDeclaration,
    MissingOverrideTarget,
    AmbiguousOverrideTarget,
    OverrideContractMismatch,
    DuplicateOverride,
    UnprovenOverrideCondition,
    BaseCall,

    // SPEC 7.3: value.method without invocation forms no bound-method value.
    BoundMethodValue,

    // SPEC 15.6.1: a fit whose structural part holds and whose Origin part is Refuted or not proven.
    OriginRelation,

    // SPEC 10.7, 15.6.1: a common Function conversion whose signatures match structurally and whose Origin contract is not proven.
    OriginContract,

    // SPEC 13.5.3: a bare owning shorthand is not an operation, and @copy requires a proven-Copy operand.
    BareOwningShorthand,
    NonCopyOperand,

    // SPEC 13.2, 13.3.1: an arithmetic, bitwise, shift or sign operand is numeric; bool, Unit, char and
    // string have no such operators. %, the bitwise and shift operators also need an integer or
    // wrapping integer operand, and a shift count an integer Type.
    NonNumericOperand,
    NonIntegerOperand,
    OperatorNotDefined,
    InvalidShiftCount,

    // SPEC 13.5.4-4: @wrap converts integer and wrapping integer values only; @bits pairs a floating-point Type with a
    // same-width integer Type and needs both Types fixed.
    InvalidWrapConversion,
    InvalidBitConversion,
    GenericBitConversion,

    MissingSpecializationTarget,
    SpecializationInputMismatch,
    DuplicateDictionaryKey,

    // SPEC 8.7: the conforming Types of an intrinsic or closed Contract are fixed by the language.
    ClosedContractConformance,
    ArithmeticConformance,
    ArithmeticSelection,
    ArithmeticDirection,

    // SPEC 4.7.1: element indexing needs an Indexable conformance, and range indexing applies only to the sequence Types.
    NotIndexable,

    // SPEC 8.11.1, 8.11.4: an effect item that declares no bound.
    InvalidEffectBound,

    // SPEC 4.3.1: an initialized local annotation obtains every written hole from consistent initializer evidence.
    ArrayAnnotationInference,
    NoInit,

    // SPEC 21.3.2: a state that valid input never reaches, such as a library declaration the catalog guarantees; a compiler fault.
    Internal,

    // SPEC 17.3 (the owner's O-563 (a)): a try's checks, each its own requirement: its operand, its failure path's return target, and the
    // fit of its normal value into its use. The error's fit into F is an ordinary TypeMismatch.
    TryOperand,
    TryReturnTarget,
    TryPayload,

    // SPEC 7.2.3 (O-563 (a)): a default's bare Move of a preceding argument.
    DefaultArgumentMove,

    // SPEC 12.7 (the owner's O-982 (A)): the body of a `uniq/Self` receiver of an open struct uses the whole of `self` exclusively only to
    // reach a part of it or as a receiver.
    WholeReceiverUse,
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
    internal static DiagnosticRequirement Binding(BindingRequirement failure) => new(DiagnosticPartition.Binding, (ushort)failure);
}

/// <summary>The requirement vocabulary: stable names from each partition's kind enumeration with their descriptions, and for
/// syntax forms the phrase their diagnostics display, validated when loaded.</summary>
public static class DiagnosticRequirements
{
    private const string ResourceName = "Diagnostics.DiagnosticRequirement.tinyhand";

    private static readonly Dictionary<string, DiagnosticRequirementEntry> Entries;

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
        foreach (var failure in Enum.GetValues<BindingRequirement>())
        {
            if (Entries.TryGetValue(DiagnosticRequirement.Binding(failure).Name, out var entry))
            {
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

            foreach (var failure in Enum.GetValues<BindingRequirement>())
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
        DiagnosticPartition.Binding => requirement.Kind == 0 ? "Binding" : "Binding." + (BindingRequirement)requirement.Kind,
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

    /// <summary>Gets the code a record of a Binding requirement publishes: its row's <c>Code</c>. A row without one (an Origin relation's,
    /// whose records state their own) is never asked.</summary>
    /// <param name="failure">The Binding requirement's kind.</param>
    /// <returns>The code.</returns>
    internal static DiagnosticCode Code(BindingRequirement failure)
        => BindingCodes[(int)failure] ?? throw new InvalidOperationException($"Binding.{failure} states no code (InternalInvariant; R7-E5 b1).");

    /// <summary>Loads a requirement table and lists its anomalies: unknown, duplicate and missing names, empty descriptions,
    /// a syntax form without a phrase, a phrase on a requirement that is not a syntax form, and a Binding requirement without
    /// a Code, or another requirement with one.</summary>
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
            else if ((isBinding && entry.Name != DiagnosticRequirement.Binding(BindingRequirement.OriginRelation).Name) != Enum.IsDefined(entry.Code))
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

    /// <summary>Gets the code a Binding requirement's records publish; every Binding row but <c>Binding.OriginRelation</c> must state it, and no
    /// other row may.</summary>
    public DiagnosticCode Code { get; init; } = (DiagnosticCode)int.MaxValue;
}
