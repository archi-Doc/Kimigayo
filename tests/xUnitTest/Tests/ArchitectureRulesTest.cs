// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Reflection;
using System.Reflection.Emit;
using System.Text.RegularExpressions;
using Kimi.Compiler.Lexing;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace XunitTest;

/// <summary>Structural ratchets of the compiler reduction (docs/dev/COMPILER_ARCHITECTURE.md). Each limit is the count at
/// the stage that set it; a count may fall but never rise. A deleted construct counts as zero.</summary>
public class ArchitectureRulesTest
{
    // DECISIONS BU-24's closed families (SourcePatternStaysAtItsSites).
    private const string SelfRebuild = @"\.Intern\(\s*(\w+)\.Kind,\s*\1\.Symbol,\s*\1\.Semantics\b";
    // R7-P7b-2 commit 2: LocalRegions.Types.cs's OpenPart and OriginDeclarations.cs's RewriteOrigins rebuild every part, the held row's
    // included, through RebuildParts (the count fell by two).
    private const string SelfRebuildSites = "Binding/Binding.ArrayInference.cs=1;Binding/Binding.ClosureInstances.cs=1;" +
        "Binding/Binding.Storage.cs=1;Binding/Binding.TypeRelations.Origins.cs=1;Binding/Binding.TypeRelations.cs=1;" +
        "Binding/TyCtxt.Instances.cs=1;Binding/TyCtxt.cs=1";

    // The R7-R9 plan's unit M2 (ComponentIsReadOnlyByItsReaders): Build's readers, Project and the commands, the hosts that call it, and
    // DependencyLock (ArtifactFiles.Replace only); and the host that builds for a server (Execution).
    private const string BuildReaders = "Execution/ExecutionHost.cs;Execution/PreparedProgram.cs;SolutionAndProject/DependencyLock.cs;SolutionAndProject/Project.cs;Unit/Command/BuildCommand.cs;" +
        "Unit/Command/CommandExecution.cs;Unit/Command/RunCommand.cs;Unit/Command/TataraCommand.cs;Unit/Command/TestCommand.cs;Unit/Command/ToolchainCommand.cs";

    // The R7-R9 plan's unit M1 (ComponentIsReadOnlyByItsReaders): Documentation's readers, hover's projection in check and its rendering in
    // the LSP. The compiler reads only the association, Core's DocumentationSource, which Documentation reads in turn.
    private const string DocumentationReaders = "Checking/Hover/HoverBuilder.cs;Checking/HoverFacts.cs;Checking/HoverPlacement.cs;Lsp/HoverRenderer.cs";

    // A Contract in a proposition, other than a library one (SourcePatternStaysAtItsSites' row of that name): the key in place, or the
    // second argument of its two spellings, Proposition and ProveConstraint's overload with a Contract, which its four arguments tell.
    private const string PropositionContract = @"\bnew\(ConstraintKind\.Contract, [^;]*?\bcontract: (?!this\.Library\.)|" +
        @"\bthis\.Proposition\((?:[^(),]|\([^()]*\))+, (?!this\.Library\.)|" +
        @"\bthis\.ProveConstraint\((?:[^(),]|\([^()]*\))+, (?!this\.Library\.)(?:(?:[^(),]|\([^()]*\))+, ){2}";

    private const string PropositionContractSites =
        "Binding.AdmittedForms.cs=2;" +
        "Binding.ArithmeticDiagnostics.cs=1;" +
        "Binding.ArithmeticOperators.cs=1;" +
        "Binding.AssociatedTypes.cs=3;" +
        "Binding.Capabilities.cs=6;" +
        "Binding.ComparisonProofs.cs=1;" +
        "Binding.ComponentSummaries.cs=1;" +
        "Binding.ConformanceConditions.Projections.cs=1;" +
        "Binding.ConformanceConditions.cs=7;" +
        "Binding.ConstraintValidation.cs=2;" +
        "Binding.Constraints.Requirements.cs=1;" +
        "Binding.ContractSolver.cs=2;" +
        "Binding.Contracts.cs=2;" +
        "Binding.EffectDeclarations.cs=1;" +
        "Binding.Indexers.cs=1;" +
        "Binding.InheritedConformances.cs=1;" +
        "Binding.ReadTypes.cs=1;" +
        "Binding.RequirementItems.cs=1;" +
        "Binding.RequirementWitness.cs=1;" +
        "Binding.Retention.cs=3;" +
        "Binding.Sequences.cs=3";

    // The callers of a conformance's proof (SourcePatternStaysAtItsSites' row of that name, whose comment reads each), one file a line.
    private const string ConformanceProofSites =
        "Binding.AdmittedForms.cs=2;" +
        "Binding.ArithmeticContracts.cs=1;" +
        "Binding.ArithmeticOperators.cs=1;" +
        "Binding.AssociatedTypes.cs=2;" +
        "Binding.Capabilities.Facts.cs=1;" +
        "Binding.Capabilities.cs=6;" +
        "Binding.Check.cs=3;" +
        "Binding.ComparisonProofs.cs=1;" +
        "Binding.ComponentSummaries.cs=1;" +
        "Binding.ConditionalConformances.cs=1;" +
        "Binding.ConformanceConditions.cs=5;" +
        "Binding.ConstraintValidation.cs=10;" +
        "Binding.Constraints.cs=9;" +
        "Binding.ContractAgreement.cs=1;" +
        "Binding.ContractMatching.cs=3;" +
        "Binding.Contracts.cs=3;" +
        "Binding.ExplicitAdaptations.cs=1;" +
        "Binding.Indexers.cs=1;" +
        "Binding.InheritedConformances.cs=1;" +
        "Binding.Operators.cs=1;" +
        "Binding.ReadTypes.cs=1;" +
        "Binding.RequirementItems.cs=1;" +
        "Binding.RequirementWitness.cs=1;" +
        "Binding.Retention.cs=1;" +
        "Binding.Sequences.cs=2;" +
        "Binding.SourceStates.cs=1;" +
        "Binding.VirtualOverrides.cs=3";

    // R7-N1e2-1R (LookupEntriesStayAtTheirSites): the evaluation entries and their sites, the use entries and theirs (the census).
    private const string NameEvaluations = "ResolvePath|ResolveName|ResolveValue|ResolveMember|ResolveRootName|ResolveAdaptationTarget|ProbePath|PublishPath|EvaluateUse|EvaluateName";

    private const string NameEvaluationSites = "Binding.Aliases.cs=1;Binding.BaseLayers.cs=1;Binding.Calls.cs=1;Binding.Lengths.cs=2;Binding.Qualification.cs=2;Binding.RequiredDeclarations.cs=1;Binding.ResolvePath.cs=25;" +
        "Binding.Types.cs=4";

    private const string UseLookups = "NamePath|TypeName|LookupAdaptationTarget|PublishLookup|ReadLeft";

    // Binding.Constraints.cs=4 (G2187, DECISIONS R7-M372, O-785; F's implementation review approves the row): the clause order query's two
    // sites, the Semantics row's subject lookup and NamesContract's requirement-leaf lookup, add no resolution. Under BU-144 a use's first
    // NamePath call evaluates and publishes its lookup in the use's own row, and every later read, BindConstraintClause's or
    // BindRequirement's where they look the use up, reads it. Both stay with those rows (DECISIONS R7-M640, Q39).
    private const string UseLookupSites = "Binding.Aliases.cs=1;Binding.AssociatedInference.Discovery.cs=1;Binding.AssociatedTypes.cs=3;" +
        "Binding.Constraints.Requirements.cs=1;Binding.Constraints.cs=4;Binding.ContainerReferences.cs=1;Binding.Contracts.cs=1;" +
        "Binding.Conversions.cs=1;Binding.Diagnostics.cs=1;Binding.EffectDeclarations.cs=1;" +
        "Binding.Lengths.cs=2;Binding.MemberLookup.cs=1;Binding.Patterns.cs=1;Binding.ResolvePath.cs=4;" +
        "Binding.Structs.cs=1;Binding.Types.cs=3";

    // Test-only semantic-slot ratchet; production member policy is reviewed against COMPILER_ARCHITECTURE. R6-check H14 (D7): the names
    // of the Koto semantic slots, except Formatting, Adaptation, Mode, Iteration and BasePath, whose names live members of other types share.
    private const string SemanticSlots = "Bound(?:Type|Origin|Symbol|Call|ValueCall|Constraint|RuntimeTest|Meaning|Closure)|BindingState|" +
        "HasCurrentBinding|CallStorage|ClosureStorage|ConversionBinding|FoldedConstant|CreationCall|ErasedFunctionType|" +
        "EntryCall|FormattingStorage|ArithmeticCall|ComparisonCall|IsDirectStorage|FillCount|" +
        "ClosureDefinition|ClosureAsCreated|ArithmeticStorage|ComparisonStorage|ComparisonActive|CreationStorage|AdaptationStorage";

    // R6-check H14 (D7): a read or write of a Koto semantic slot, as a member access or as a property pattern's name, nested or not (a
    // static `BoundType.X` argument is neither, and neither is the HIR table's own accessor `HirTables.X(node)`, R7-Y4's target form).
    private const string SemanticSlotReads = @"(?<!Compiler|HirTables)\.(?:" + SemanticSlots + @")\b|[{,]\s*(?:" + SemanticSlots + @")(?:\.\w+)*\s*:";

    // DECISIONS R5-M162 and R5-M163 (plan §4.9 row G10, §5.4 item 4): the old generator's components R6-gen deleted, their stems
    // included, and the old analysis's instance entry points; the R8 runtime helpers are not among them. A letter in brackets keeps the
    // pattern from matching its source.
    private const string DeletedByR6Gen =
        @"\b(?:BodyLowerin[g]|EmissionModul[e]|EmissionOpcod[e]|LlvmModuleWrite[r]|LlvmEmitte[r]|GenericStoragePla[n]|StaticScalarEntr[y]|" +
        @"(?:Object|Virtual|Default)GenerationPla[n]|CompilerFunctionAdapter[s]|WindowsLowerin[g]|(?:Failed|Failure|Analyze)Instanc[e]\b)";

    // DECISIONS R5-M189 (R6-check H10b, D8): the old ownership analysis H10b deleted, as its files' top-level types, its transitional
    // entry and its limit code. A letter in brackets keeps the pattern from matching its source.
    private const string DeletedByH10b =
        @"\b(?:Ownershi[p](?:Analysis|Body|Call|CallInput|CallReservation|CleanupPlan|CleanupStep|ComparisonLoan|ConstructionPlan|" +
        @"DeferredPlan|Edge|EdgeKind|ElementUpdate|Flow|Identity|Issue|Lending|MatchArmPlan|MatchPlan|Operation|OperationKind|PhiInput|" +
        @"Place|PlaceKind|Projection|Result|Sequence|Storage|StorageLimitException|Transfers|Value|ValueKind)|AcquisitionKin[d]|" +
        @"BorrowLivenes[s]|CallResultSourc[e]|Cleanu[p](?:Action|Reason)|InterpretationContex[t]|MovePat[h]|PackedAnalysisTabl[e]|" +
        @"Plac[e](?:State|UseKind)|PlacementKin[d]|SequenceOperatio[n]|AnalyzeLegacyOwnershi[p]|DeferredExpansionLimit_K[d])\b";

    // DECISIONS R5-M189 (R6-check H10b-2, H10b D8; H8b D9): the old control-flow analysis H10b-2 deleted, as its file's top-level types,
    // its Compilation entry and Binding's lint Error count its last stopped test read. A letter in brackets keeps the pattern from
    // matching its source.
    private const string DeletedByH10b2 = @"\b(?:ControlFlowAnalysi[s]|ControlFlowIssu[e]|ControlFlowNodeInf[o]|AnalyzeControlFlo[w]|LintError[s])\b";

    // R8-S1a (RP6): the paths the library witness table replaced, one rule and one witness kind for a built-in Type's library conformance.
    private const string ReplacedByWitnessTable = @"\w*FixedArrayEntry\b|" +
        @"\b(?:FixedArrayWitness|RentFixedArrayArguments|ReturnFixedArrayArguments|FixedArraySlots)\b|" +
        @"\b(?:Is|Instantiate)IntegerPosition\b|\bIntegerPosition(?:Witness|Slot)\b|(?:Kind|TyCtxt|this)\.IntegerPosition\b|\bComparisonTypes\.IsBuiltin\b";

    // The R7-R9 plan's §10.2 item 3 (R8-X1): the components, members, kinds and templates R8 deleted (DECISIONS R8-M6, R8-M11, R8-M12,
    // R8-M14, R8-M18, R8-M22, R8-M24, R8-M30, R8-M39, R8-M44, R8-M45, R8-M46, R8-M48, R8-M52) and its Transitional tag; no source, test or
    // project file names one. The intrinsic writer's deleted member counts only qualified, its bare name being an English word. A letter in
    // brackets keeps the pattern from matching its source.
    private const string DeletedByR8 =
        @"\bLegacyRuntimeHelper[s]|\bLegacyWrite[r]\b|\b(?:StorageKernel|Format|StringFormat|Writer)Kin[d]\b|" +
        @"\b(?:Array|Dictionary)Helpe[r](?:Row|Kind)?\b|\bDictionaryCalle[e]\b|\b(?:KimiLibrary|TyCtxt)\.DictionaryStorag[e]\b|\bLengthWor[d]\b|" +
        @"\bHelperNeed[s]\b|\bUtf8(?:Buffer|Format)Runtim[e]\b|\bCompilerFunctio[n](?:Kind|Effect)?\b|\bIntrinsicDispositio[n]\.(?:Of|Effect)\b|" +
        @"\bKimiLibraryContaine[r]\b|\bIs(?:Storage|Raw)Operatio[n]\b|\bIsUnsource[d]\b|\bRuntimeAb[i]\.(?:TextWriter|WriteLine)\b|" +
        @"\bFormattin[g](?:Helper)?Row\b|\bForma[t](?:Estimate|Fixed|Heap)\b|\bIntrinsicWriter\.Unproduce[d]\b|Transitional\(""R[8]""";

    // R9's deleted entries (its units F1, F2, F4 and B1): the three item loops, the four Type entries beside ParseType, the two helper
    // classes folded into their owners and the IR's symbol reader. A letter in brackets keeps the pattern from matching its source.
    private const string DeletedByR9 =
        @"\bParse(?:ExecutableItem|MemberItem|RootItem)[s]\b|\bParse(?:DeclarationTyp|ContainerReferenc|DelimitedTyp)[e]\b|\bParseTypeArgumen[t]\b|" +
        @"\bSymbolFromNam[e]\b|\b(?:Compiler|UnicodeIdentifier)Helpe[r]\b";

    // The same for the seven names R8 deleted that tests still use (DECISIONS R8-M11, R8-M19, R8-M24, R8-M30, R8-M44, R8-M48): six in
    // fail-before and history comments, one as the label of FunctionCodegenTest's first FormattingPrograms row, a live test name. Only the
    // sources and the project file must not name them.
    private const string DeletedByR8InSources =
        @"\bBodylessWitnes[s]\b|\bLegacyRo[w]\b|\bBuiltinForma[t]\b|\bFormattin[g]Rows\b|\bForma[t](?:Buffer|Finish|Segment)\b";

    // R7-O1 c (RP6; DECISIONS R7-M51, R7-M66, R7-M95, R7-M120): the body judge's members R7-O1 deleted, its pending list, its Origin
    // relation slot and R4-M133's supplier member, and the old names of ConstrainsRegions and of a selected call's fit row (c's renames;
    // CallFitRow since PLAN G1457 (i)) and of FormCallClauses and FormLocalClause (PLAN G1457 (iii)); no source or test names one,
    // comments included. A letter in brackets keeps the pattern from matching its source.
    private const string DeletedByO1 =
        @"\b(?:RecordOriginFitFailur[e]|OriginFitSearc[h]|OriginFitMod[e]|OriginRelationFail[s]|RecordOriginChain[s]|IsTwinRecor[d]|" +
        @"pendingRelation[s]|(?:Add|Leave|Judge|Route)PendingRelatio[n]s?|HasCallRelatio[n]|JudgeCallPositio[n]|" +
        @"RecordFurtherOriginRecor[d]|originRelation[s]|BodyChai[n]|SuppliedB[y]|JudgeCallClause[s]|JudgeLocalClaus[e]|FormCallRelatio[n])\b";

    // The R7-R9 plan's §10.1 item 2 (R7-X1a; the Front's X1-1): the names R7 deleted that were already at 0 when X1 began, and R7's mark, so
    // nothing regrows. They are Binding's requirement enumeration under its old name (R7-M1, RQ9), the synthetic Koto classes (R5-M9, R7-M203, R7-M210, R7-M214, R9-M37), the requirement
    // callee materializer (R5-M22, R7-M127), the closure context's second substitution (R5-M36), the root helpers R7-T2 moved into TyCtxt,
    // BoundType, Binding and Abi or deleted (R4-M192, BU-130, R7-M56, R7-M132, R8-M20, R8-M21, BU-177; the commits of R7-T2 U1 and U2) and the
    // storage-nesting capability row (R7-M54's c4 part, R7-T1 c4). The capability row counts only qualified, its bare name being a test name.
    // A letter in brackets keeps the pattern from matching its source. The root helper names are ordinary words a test or comment may use, so
    // they are in DeletedByR7InSources and only the sources and the project file must not name them.
    private const string DeletedByR7 =
        @"\b(?:StorageSubs[t]|InstantiateRequirementCal[l]|(?:Synthetic|RequirementCallee|Evaluated|Formatting)Kot[o]|BindingFailur[e])\b|" +
        @"\bCapabilityGap\.StorageNestin[g]\b|\bTransitional\(""R[7]\b";

    // The root helper names R7-T2 moved or deleted (R7-X1a, the Front's X1-2).
    private const string DeletedByR7InSources =
        @"\b(?:Reference|Scalar|Comparison|Formatting|Slot|SharedRead)Type[s]\b|\bDefaultParameter[s]\b|\bStrictBestCandidat[e]\b";

    // PLAN G609 (InterfaceEnumerationsStayAtTheirSites): the compiler's cold interface enumerations, by top-level type and method;
    // the library image's writer runs when a kimi.exe is published alone.
    private const string InterfaceEnumerationSites = "DeclarationContainerKoto.TryParsePropertyOrFunction=1;DeclarationContainerKoto.WriteAsBlockItem=2;" +
        "FunctionKoto.WriteDeclarationTo=2;Koto.CopyDocumentation=1;Kotonoha.AddSources=2;Kotonoha.CheckNames=1;Kotonoha.ReplaceDocumentation=1;LibraryImage.<Write=2;" +
        "MirDump.Write=2;Parser.ParseRequirementBody=1;Parser.ValidateReceiverParameters=1";

    // R7-N5 (NodeKeyedTablesStayAtTheirSites): the node-keyed tables outside Syntax, by top-level type. One string, two owners: MirBody
    // and MirBuilder the Middle's, HoverBuilder and CodeContext PLAN G1069's; Binding's count, R7-N5's, reached 0 in R7-E4 E4e (its last
    // table, `ownedConversions`), and DiagnosticOwner's in R7-E5 d (the check key's subject a SourceRef), so neither has a row. Each
    // lowering edits its own count, so whichever of two units lands second takes the merged counts.
    private const string NodeKeyedTableSites = "CodeContext=1;HoverBuilder=4;MirBody=1;MirBuilder=1";

    // The IL opcodes by value (MethodCalls).
    private static readonly Dictionary<short, OpCode> OpCodesByValue = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(static x => (OpCode)x.GetValue(null)!).ToDictionary(static x => x.Value);

    // The keyed collections' interfaces (NodeKeyedTablesStayAtTheirSites): a dictionary's or a set's, whose first type argument is its key.
    private static readonly Type[] KeyedInterfaces = [typeof(IReadOnlyDictionary<,>), typeof(IDictionary<,>), typeof(IReadOnlySet<>), typeof(ISet<>)];

    // R7-C3 C3c (TypeComparisonsOutsideTheJudgeStayAtTheirSites): the closed list of reasons an equality as written answers SPEC 8.2.3's
    // question. kind: one side is a static Type, or both are primitives, a kind test of the other side as given; unchanged: a Type
    // derived from another (rebuilt, substituted, peeled, completed, formed) against its input, so nothing changed; key: a key, memo,
    // index, slot or set member (the judge's ClassKey or an interned key), no verdict; sufficient: "identical as written" answers yes and
    // anything else asks the judge or a relation; formed: both sides passed a judgment's intake (ClassForm at J1-J4 and (ii), or the pair
    // RelationWalk.Intake published); declared: declared shapes or published Types in their own terms (signatures, a declaration's Self,
    // associated bindings, an overlap's two paths, a layout's parts: no form crosses views); representation: TyCtxt's interning and a
    // Type's own equality, below every view; record: a record's or note's selection, no verdict; finding: an operand that is not what its
    // owner publishes (a defect found, not fixed here), kept until its PLAN open issue's fix lands; the row's comment names that row.
    private static readonly string[] TypeComparisonReasons = ["kind", "unchanged", "key", "sufficient", "formed", "declared", "representation", "record", "finding"];

    // R7-C3 C3c: one row per site and reason, `File:Member=count reason`.
    private static readonly string[] TypeComparisonSites =
    [
        "Binding.Access.cs:IsReceiverType=1 declared",
        "Binding.Aliases.cs:CommonEnvironment=1 declared",
        "Binding.ArgumentKinds.Completion.cs:CompleteArguments=1 kind",
        "Binding.ArgumentKinds.Evidence.cs:InferBoundary=1 kind",
        "Binding.ArgumentKinds.Evidence.cs:InferClosureHeader=1 kind",
        "Binding.ArgumentKinds.Evidence.cs:InferComposite=1 unchanged",
        "Binding.ArgumentKinds.Evidence.cs:InferHeaderInput=1 unchanged",
        "Binding.ArgumentKinds.Fit.cs:ProbeRangeBoundary=1 formed",
        "Binding.ArgumentKinds.Fit.cs:ProbeRangeBoundary=1 kind",
        "Binding.ArgumentKinds.Positions.cs:LiteralInputType=1 unchanged",
        "Binding.ArgumentKinds.Solution.cs:RestoreSlotValues=1 unchanged",
        "Binding.ArgumentKinds.Wholes.cs:BindWholes=1 key",
        "Binding.ArgumentKinds.Wholes.cs:HoldsNeverPart=1 kind",
        "Binding.ArgumentKinds.Wholes.cs:OpenWhole=1 key",
        "Binding.ArgumentKinds.cs:IndependentRangeBoundary=1 kind",
        "Binding.ArgumentOperations.cs:AdaptInput=1 declared",
        "Binding.ArgumentOperations.cs:AdaptInput=2 kind",
        "Binding.ArgumentOperations.cs:AdaptInput=2 sufficient",
        "Binding.ArgumentOperations.cs:AdaptedAt=1 unchanged",
        "Binding.ArgumentOperations.cs:ReachesReferent=2 sufficient", // The second beside SameExceptOrigins: both sides without Origins.
        "Binding.ArithmeticContracts.cs:NotString=1 kind",
        "Binding.ArrayInference.cs:ArrayElementEvidence=1 kind",
        "Binding.ArrayInference.cs:BindContextualArrayLiteral=1 kind",
        "Binding.AsWritten.cs:Composed=3 unchanged",
        "Binding.AsWritten.cs:Written=2 unchanged",
        "Binding.AsWritten.cs:WrittenEnvironment=1 unchanged",
        "Binding.AsWritten.cs:WrittenProjection=1 kind",
        "Binding.AsWritten.cs:WrittenProjection=2 unchanged",
        "Binding.AssociatedInference.Demand.cs:SameEvidence=1 sufficient", // O-639 (e) AD: one object, else the head's HeadIdentityProven
        "Binding.AssociatedInference.Demand.cs:SuppliesInBoth=1 declared",
        "Binding.AssociatedInference.Demand.cs:SuppliesInBoth=1 key",
        "Binding.AssociatedInference.cs:JoinEvidence=4 sufficient",
        "Binding.AssociatedOrigins.cs:ConstraintAt=2 unchanged",
        "Binding.AssociatedOrigins.cs:FactAt=2 key", // Q-1666: a fact filed at the subject itself, else by a family's pattern
        "Binding.AssociatedTypes.Specification.cs:Asks=1 key", // O-639 (e) A2: an own-selection read's record found by its member (ReusableRead, WalkHolds)
        "Binding.AssociatedTypes.Specification.cs:Follow=1 unchanged", // Q-1694c: a written binding whose next form is itself ends its steps (WrittenReader)
        "Binding.AssociatedTypes.Specification.cs:InWalk=1 key", // O-639 (e) A2: a walk's read record found by its projection
        "Binding.AssociatedTypes.Specification.cs:ReadMember=1 key", // O-639 (e) A4-2: a read's instances, a repeated one once (interned)
        "Binding.AssociatedTypes.Specification.cs:ReadParts=1 unchanged", // O-639 (e) A4-2 (b): a head term rebuilt only where a part's read form changed
        "Binding.AssociatedTypes.Specification.cs:Reads=1 key", // O-639 (e) A2: a read record found by its projection (re-entry, read once)
        "Binding.AssociatedTypes.Specification.cs:TypeHeadScope=2 key", // O-639 (e) A1b: a pair's Type head found by its two references
        "Binding.AssociatedTypes.cs:InheritedBindingSource=1 declared",
        "Binding.AssociatedTypes.cs:KeepStanding=1 sufficient", // DECISIONS Q173: two names of one Type, by the search's classes where they are written apart
        "Binding.AssociatedTypes.cs:PrepareAssociatedBindings=1 declared",
        "Binding.AssociatedTypes.cs:SpecifiedForm=1 declared", // PLAN G2863: a conformance binding's one candidate as its clause wrote it (interned) against that clause's Type; no verdict: on a miss, a part of the Type included, OwedType forms it (StatedType), the same Type.
        "Binding.AssociatedTypes.cs:TakeHeldClause=1 key", // O-639 (e) A1b: a held clause's references kept distinct (interned)
        "Binding.AssociatedTypes.cs:ResolveAssociated=2 sufficient", // O-639 (e) A1b: the waited atom as written (interned); another spelling stays Undecided
        "Binding.Attributes.cs:HasNoCCounterpart=1 kind",
        "Binding.Attributes.cs:ImportAbi=1 kind",
        "Binding.BareAcquisition.cs:ReborrowedType=1 unchanged",
        "Binding.BoundContracts.cs:BoundContractReference=1 declared",
        "Binding.BoundContracts.cs:SubstituteRequirementContract=1 unchanged",
        "Binding.CallSelection.Candidates.cs:ExpectedResultRead=1 unchanged", // PLAN G1862 commit 1: the trial's `ref/U` read, moved
        "Binding.CallSlots.cs:AgreeAtTarget=1 sufficient",
        "Binding.CallSlots.cs:CalleeHead=1 unchanged", // WithHead gives the layer itself where its binder has no one Semantics
        "Binding.CallSlots.cs:FittedPattern=1 unchanged",
        "Binding.CallSlots.cs:FormedApplication=1 unchanged",
        "Binding.CallSlots.cs:Infer=3 formed",
        "Binding.CallSlots.cs:Infer=1 sufficient",
        "Binding.CallSlots.cs:Infer=1 unchanged",
        "Binding.CallSlots.cs:IsFormedLayer=1 finding", // PLAN G898 (D-next): a layer of a pair admitting only owner is its target by the pair row, read as written
        "Binding.CallSlots.cs:IsSource=1 finding", // PLAN G898 (D-next): two formed layers whose pairs admit one Semantics have one head, compared as written
        "Binding.CallSlots.cs:IsSource=1 formed",
        "Binding.CallSlots.cs:IsSource=1 kind",
        "Binding.CallSlots.cs:LayerTarget=1 finding", // PLAN G898 (D-next): two pairs' wholes compared as written where one single-Semantics head is one layer
        "Binding.CallSlots.cs:LayerUnder=1 unchanged", // the target itself, an owner binding's
        "Binding.CallSubstitution.cs:LayerBinding=1 unchanged", // the selector's own Type, which no slot of the substitution reaches
        "Binding.CallableContracts.cs:CompareCallableContracts=1 declared",
        "Binding.CallableEffects.cs:CheckCallableEffectUses=2 key",
        "Binding.CallableEffects.cs:CollectCallableEffectUses=2 key",
        "Binding.CallableSelection.cs:SameCallableSignature=1 sufficient",
        "Binding.CallableSelection.cs:SameProofPremise=1 key",
        "Binding.CallableSelection.cs:SelectValueCall=1 declared",
        "Binding.CandidateEvaluation.cs:BetterCandidate=1 declared",
        "Binding.Capabilities.cs:TryLeafCapability=2 kind",
        "Binding.Check.cs:ProduceFailures=1 record", // which of a construction and its name, one Type, records its clause
        "Binding.ClosureInstances.cs:ClosePartCore=1 unchanged",
        "Binding.ClosureResults.cs:FittedPart=1 unchanged",
        "Binding.ClosureResults.cs:PublishedParts=1 unchanged",
        "Binding.Closures.cs:ClosureSignatureFits=1 kind",
        "Binding.Closures.cs:FailClosureHeader=1 kind",
        "Binding.Comparisons.cs:CompleteComparison=9 kind",
        // R7-C6 c (DECISIONS R7-M233): WalkProjection's part-set member moved to AddPart (key); its resolved-equals-written test went with
        // the expansion. Antisubstitute (N1'): a Subject's arguments against the subterms of the Type their substitution formed, interned,
        // to invert that substitution (unchanged), never a verdict.
        "Binding.ComponentSummaries.cs:AddPart=1 key",
        "Binding.ComponentSummaries.cs:Antisubstitute=2 unchanged",
        "Binding.ConditionalConformances.cs:ConformanceTypeProof=1 sufficient",
        "Binding.ConformanceConditions.cs:PublishConformanceConditions=1 declared", // PLAN G3020: a projection's subject against the declaration's Self: another instance's binding is not the column's
        "Binding.ConformanceConditions.cs:PlacesAgree=1 sufficient", // Q-1720 (DECISIONS Q72): one Type but for Origins, whose places are related one by one; any other pair is left to the judge
        "Binding.ConformanceConditions.cs:Part=1 key", // PLAN G3471 (Q-1672): PlacesApart's parts in which no place stands, a repeated one once (interned)
        "Binding.ConstraintValidation.Proofs.cs:UnprovenInputRead=1 sufficient",
        "Binding.ConstraintValidation.cs:SameTypeOperand=1 unchanged",
        "Binding.ConstraintValidation.cs:SemanticsSubject=1 declared",
        "Binding.ConstraintValidation.cs:SpeaksOf=1 declared", // PLAN G4070: the pair that a Semantics fact names as written; a class's other member is asked of the view's table
        "Binding.Constraints.Model.cs:Equals=2 key",
        "Binding.Constraints.Model.cs:NameUnprovenInput=1 key",
        "Binding.Constraints.cs:JudgeConstraintAtom=1 unchanged",
        "Binding.Constraints.cs:NormalizeProofConstraint=2 unchanged",
        "Binding.Constraints.cs:NormalizedContract=1 unchanged",
        "Binding.ConstructorValidation.cs:AnswersFixedConstruction=1 key",
        "Binding.ConstructorValidation.cs:KeepsWaitingContexts=1 sufficient",
        "Binding.ConstructorValidation.cs:StableConstructionPremises=1 sufficient",
        "Binding.ContractAgreement.cs:AssociatedTypeAgrees=1 sufficient",
        "Binding.ContractAgreement.cs:DisjointConformanceFacts=1 declared",
        "Binding.ContractAgreement.cs:DisjointConformanceFacts=1 key",
        "Binding.ContractAgreement.cs:OneObject=1 sufficient",
        "Binding.ContractAgreement.cs:ReadsTypeHead=1 sufficient", // O-639 (e) A1b: one object is One without the Type head
        "Binding.ContractAgreement.cs:ValidateAssociatedOverlapAgreement=1 key", // Q-1666: the receivers of two premises of one bucket, whose key erases their Origins: another application is another subject
        "Binding.ContractAgreement.cs:ReferencesRelate=1 sufficient", // O-639 (e) A1b: a pair that reads no Type head is One or Apart by its forms
        "Binding.ContractFlow.cs:AbstractNames=1 unchanged", // Q-1982: a projection against its form in the view (InView); one that no premise answers keeps its own names
        "Binding.ContractMatching.cs:ProveSpecification=1 declared",
        "Binding.ContractRelations.cs:OweInput=1 sufficient",
        "Binding.ContractSolver.Rows.cs:IndexNormalized=1 key", // Q-1666: a leaf row whose subject the view reads as it is written is filed already
        "Binding.ContractSolver.cs:AddRows=1 key", // Q-1666: a subject that is its class's key has one key
        "Binding.ContractSolver.cs:SameClass=1 key",
        "Binding.ContractSolver.cs:SpokenVerdict=1 declared", // PLAN G4070: the pair binder that a failed premise names
        "Binding.ContractSolver.cs:SpokenVerdict=1 key",
        "Binding.ContractSolver.cs:SpokenVerdict=1 sufficient", // PLAN G4070: an identity whose two sides the view's form made one, which reads no set
        "Binding.ContractSolver.cs:Supply=1 sufficient", // Q-1666: an identity whose two sides the view's form made one
        "Binding.ContractTypes.cs:ContractTypeCore=3 unchanged",
        "Binding.ContractTypes.cs:InstantiatedContract=1 unchanged",
        "Binding.ContractTypes.cs:KnownConformance=1 declared", // O-869 (A), R7-M414: the Origin-free match, 8.9.1's selection key (a conformance's reference as ContractType forms it in the key's scope); goes when a record takes its conformance from the use's SelectConformance.
        "Binding.ContractTypes.cs:KnownConformance=1 representation", // O-869 (A): C12's guard, two images of one former (ContractType) in one scope, TyCtxt's interning; goes with the declared row.
        "Binding.ContractFlow.cs:FormIn=1 unchanged", // PLAN G3008: a part against the form that the view gives it (InView).
        "Binding.ControlFlow.cs:EndArrival=1 kind",
        "Binding.ControlFlow.cs:InfersUnit=1 kind",
        "Binding.ControlFlow.cs:ReadTypeUnification=1 formed",
        "Binding.ControlFlow.cs:SelectCommonType=1 kind",
        "Binding.Conversions.cs:BindConversion=6 formed",
        "Binding.Conversions.cs:BindConversion=2 kind",
        "Binding.Conversions.cs:CompleteTarget=1 unchanged", // Q-1756: a target completed from its operand against the operand's Type, its input
        "Binding.Conversions.cs:RelateOmissions=1 unchanged", // Q-1756: a written Type completed from a given one against itself, its input
        "Binding.Conversions.cs:IsNeverValue=1 kind",
        "Binding.CopiedTypes.cs:Contains=1 key",
        "Binding.Diagnostics.Operators.cs:ReportOperatorOperand=1 kind",
        "Binding.Diagnostics.cs:FailedCallableClause=1 record",
        "Binding.Diagnostics.cs:SharedObjectAuthorityMismatch=1 record",
        "Binding.Dictionaries.cs:BindDictionaryLiteral=2 kind",
        "Binding.Dictionaries.cs:TryDictionaryLiteralKey=1 kind",
        "Binding.ElementAccess.cs:IsSynthesizedAccess=2 unchanged",
        "Binding.Elements.cs:BindElement=3 kind",
        "Binding.Elements.cs:BindElement=1 unchanged",
        "Binding.Enums.cs:BindEnumConstruction=1 declared",
        "Binding.Enums.cs:FixConstructionSlots=1 kind",
        "Binding.Enums.cs:QualifiedEnumAt=1 declared",
        "Binding.Enums.cs:SolveConstructionOrigins=1 kind",
        "Binding.ExplicitAdaptations.cs:BindSemanticsAdaptation=1 kind",
        "Binding.ExplicitAdaptations.cs:BindSemanticsAdaptation=2 unchanged",
        "Binding.ExplicitAdaptations.cs:CheckAdaptationRows=2 unchanged",
        "Binding.Expressions.cs:BindAndAdaptNode=2 unchanged",
        "Binding.Expressions.cs:BindNodeCore=1 kind",
        "Binding.Expressions.cs:IsIntegerLiteralOnly=1 kind",
        "Binding.Expressions.cs:NumericLiteralDefault=2 kind",
        "Binding.FunctionReferences.cs:SolveOmittedOrigins=1 sufficient",
        "Binding.FunctionTypes.cs:ConvertFunctionValue=1 sufficient",
        "Binding.FunctionTypes.cs:SameExceptOmittedOrigins=1 sufficient",
        "Binding.FunctionWitnesses.cs:ProjectRequirementReceiver=1 declared",
        "Binding.Hir.Adjust.cs:DecidesAlike=2 key",
        "Binding.Hir.Patterns.cs:Subject=1 unchanged",
        "Binding.Hir.cs:Layers=1 unchanged",
        "Binding.InPlaceReads.cs:ElementRead=1 unchanged",
        "Binding.InPlaceReads.cs:StringThroughLayers=2 kind",
        "Binding.InferCtxt.cs:BindsDistinctTypes=1 formed",
        "Binding.InheritedConformances.cs:HeldInheritedVerdict=1 key",
        "Binding.InlineLayouts.cs:AddInlinePart=1 key",
        "Binding.InlineLayouts.cs:WithComponent=1 unchanged",
        "Binding.Interpolation.cs:BindTryWrite=1 kind",
        "Binding.Interpolation.cs:FormattingWrite=1 kind",
        "Binding.Lengths.cs:EvaluateLength=1 kind",
        "Binding.Lengths.cs:LengthTypeEvidence=1 kind",
        "Binding.Lengths.cs:SameLengthSignature=1 declared",
        "Binding.LibraryWitnesses.cs:WitnessGroup=6 kind",
        "Binding.LibraryWitnesses.cs:WitnessReceiver=6 kind",
        "Binding.Lints.cs:FailureTargetFits=2 record",
        "Binding.Lints.cs:HasValue=2 kind",
        "Binding.LocalOrigins.cs:InferLocalOrigins=1 key", // PLAN G2842: an assertion that the kept rows are those of the declared Type, no verdict
        "Binding.LocalOrigins.cs:ResolveInitializerOrigins=1 key", // PLAN G2842: the same for the local's own Type
        "Binding.LocalRegions.Exclusion.cs:GivesBesideNone=1 sufficient", // Q-1859: a part equal to the giving one gives nothing more; for any other JoinOwnRelations asks the relations
        "Binding.Materialization.cs:TemporaryAt=1 unchanged", // PLAN G2095: Materialization's position test, moved with its comparison.
        "Binding.NumericConversions.cs:BindBitConversion=3 kind",
        "Binding.NumericConversions.cs:BindWrapConversion=1 kind",
        "Binding.NumericConversions.cs:BitWidth=2 kind",
        "Binding.NumericConversions.cs:TryFloatLiteral=1 kind",
        "Binding.ObjectViews.cs:FindObjectErasure=1 declared",
        "Binding.ObjectViews.cs:FindObjectErasure=2 key",
        "Binding.OpenOrigins.cs:OpenKnownOrigins=1 unchanged",
        "Binding.OpenOrigins.cs:PerCallStandIn=1 unchanged",
        "Binding.OpenOrigins.cs:ReplaceOpenOrigins=1 unchanged",
        "Binding.OpenSlots.cs:FillOpenSlots=1 sufficient",
        "Binding.OpenSlots.cs:FillOpenSlots=1 unchanged",
        "Binding.OperandTypes.cs:BindOperands=2 kind",
        "Binding.OperandTypes.cs:OperandTypesAt=1 kind",
        "Binding.OperatorApplicability.cs:ArithmeticPairApplicability=2 kind",
        "Binding.OperatorApplicability.cs:ComparisonApplicability=3 kind",
        "Binding.OperatorApplicability.cs:OperatorApplicabilityOf=4 kind",
        "Binding.OperatorApplicability.cs:OperatorApplicabilityOf=1 unchanged",
        "Binding.OperatorApplicability.cs:RightOperatorApplicability=1 kind",
        "Binding.OperatorApplicability.cs:ShiftCountApplicability=1 kind",
        "Binding.Operators.cs:BindBinary=1 kind",
        "Binding.Operators.cs:CompleteBinary=2 kind",
        "Binding.Operators.cs:NonNumericOperand=2 kind",
        "Binding.OriginClauses.cs:AddDeclaredTypeObligations=1 unchanged", // PLAN G2863: a declared Type as its declaration owes it (OwedType) against the Type as written; the same Type states its clauses once.
        "Binding.OriginDeclarations.cs:Find=1 key", // R7-M259 (PLAN G1801 (14)): OriginPosition's place key, a part (an interned Type) by reference with its argument index, no verdict.
        "Binding.OriginDeclarations.cs:JoinAt=1 key", // R7-M259: the same place key, joining a place's groups into its own position.
        "Binding.OriginDeclarations.cs:OccurrenceOf=1 declared", // R7-P7b-2 commit 2 (B's ruling (s) 3; design-b3a §3e): a signature part against the declaration's own T (OccurrenceVariance's walk, OccurrenceOf since R7-M249).
        "Binding.OriginDiagnostics.cs:IsExcludedInputOrigin=1 record",
        "Binding.OriginInheritance.cs:CompleteImplementationOrigins=1 unchanged", // SPEC 8.13.2 (Q-1706): a layer of the original against its operand, both with the header's arguments (near SameTypeOperand's test, by reference); equal is one interned Type, so the layer is no step; a pair found unequal repeats no projection: a missing Origin at worst, no acceptance.
        "Binding.OriginInheritance.cs:RestatesType=1 formed",
        "Binding.OriginPremises.cs:Environment=2 key", // PLAN G1082: a premise session environment's key, a comparison's required signature and each enclosing one.
        "Binding.OriginPremises.cs:Cut=1 key", // PLAN G2414, Q-1767: the atoms of projections by their erasure (TyCtxt.Erase, interned; AddAtom) give up the key whose last atom is cut. The key selects the pairs whose Origins EqualOrigins proves equal position by position; no verdict: a pair it skips gets no edge, which proves nothing.
        "Binding.OriginPremises.cs:EqualOrigins=1 sufficient", // PLAN G2414: one Type as written has equal Origins; any other pair asks the premise closure for each Origin.
        "Binding.OriginPremises.cs:PublishStatedTypes=1 unchanged", // PLAN G2863: a clause's Type as its projections denote it against the Type as written; kept only where it differs.
        "Binding.SlotProperties.cs:PairOrdinal=1 key",
        "Binding.Origins.Annotations.cs:IsTypeArguments=1 key", // SPEC 8.13.2 (Q-1882): the place of an omitted result Origin within the header's Type, found by the slot's own Type (its Origins are its Function Type's inputs), no verdict.
        "Binding.Origins.Model.cs:Same=1 key", // DECISIONS BU-19 (RelationWalk.fittingParts): the Callable comparison a kept pair was related under, TypeMemo's further input.
        "Binding.OwnedConversions.cs:JudgeDeferredErasure=1 key", // R7-O2 O2-N's N-B3a: an Owned obligation's Type against the use's published subject, which deferral is the use's last
        "Binding.OwnedConversions.cs:JudgeErasedOwned=1 key",
        "Binding.PairCases.cs:CaseType=1 unchanged",
        "Binding.PairCases.cs:Numbered=1 key", // PairSlotCondition's own until PLAN G2957, which reads both numbers of a binder there.
        "Binding.PairCases.cs:OwnedImage=1 unchanged", // O-757 C1 (o757 ruling 15.4): a formation row's end keeps its owned atom where the occurrence's substitution leaves its Type as it is (the identity occurrence).
        "Binding.PairCases.cs:OwnedOrigin=2 key", // O-757 C1 (o757 ruling 15.4; PLAN G2134): the owned atom's key, slot 0 for the root parameter itself, and its interned entry's Type.
        "Binding.ParameterShapes.cs:SameBinding=1 sufficient",
        "Binding.Patterns.cs:BindPattern=1 kind",
        "Binding.Patterns.cs:BorrowsInPlace=1 kind",
        "Binding.Patterns.cs:Cover=1 kind",
        "Binding.Patterns.cs:TryPatternLiteral=3 kind",
        "Binding.PlaceAuthority.cs:BorrowableTemporary=1 kind",
        "Binding.Places.cs:SameBinding=1 sufficient",
        "Binding.Positions.cs:ArgumentOf=3 declared", // PLAN G3008, G4072: a Type a declaration writes against its own parameters (SelfType) and the projections that it keeps.
        "Binding.Positions.cs:Grows=1 unchanged", // PLAN G4072: a Type against its general form (GeneralForm).
        "Binding.Positions.cs:LeadsOn=1 unchanged", // PLAN G4072: the same.
        "Binding.Properties.cs:AccessorTypeMismatch=1 declared",
        "Binding.Properties.cs:BindAccessorBody=1 kind",
        "Binding.PropertyMatching.cs:MatchPropertyOperation=2 declared",
        "Binding.Ranges.cs:BindPositionKey=1 kind",
        "Binding.Ranges.cs:BindPositionOperand=1 kind",
        "Binding.Ranges.cs:TryBindKeyedSelection=1 kind",
        "Binding.Ranges.cs:WaitsAtPosition=1 kind",
        "Binding.ReadTypes.cs:ReadTerminal=1 unchanged",
        "Binding.ResultPremises.cs:DefinitionContractFits=1 kind",
        "Binding.ResultPremises.cs:RequireSlotSolutions=1 unchanged", // PLAN G3121: the solution is its one contributor's Type, whose nested results are owed where it was formed
        "Binding.ResultPropagation.Parts.cs:AddResultPart=1 kind",
        "Binding.ResultPropagation.Parts.cs:DeliveredSource=1 kind", // A join's Never source delivers no value (AddResults, RestValue)
        "Binding.ResultPropagation.cs:FitSources=1 kind",
        "Binding.ResultPropagation.cs:FittedTupleType=1 kind",
        "Binding.ResultPropagation.cs:LateResultType=1 kind",
        "Binding.ResultPropagation.cs:LateType=1 kind",
        "Binding.ResultPropagation.cs:PartAwaits=1 kind",
        "Binding.ResultPropagation.cs:ResultCandidates=1 kind",
        "Binding.ResultPropagation.cs:SourcesAwait=1 kind",
        "Binding.Retention.Atoms.cs:StoredForms=1 unchanged", // A stored part against the form that the view gives it (InView).
        "Binding.Retention.Declared.cs:Viewed=1 unchanged",
        "Binding.Retention.Rows.cs:Written=1 key",
        "Binding.Retention.Sources.cs:CaseFits=1 key",
        "Binding.Retention.Sources.cs:Fits=1 declared",
        "Binding.Retention.Storage.cs:CalleeForm=2 unchanged",
        "Binding.Retention.Storage.cs:CalleeFormsOf=2 sufficient", // One Type already; else each place of the two images is related.
        "Binding.Retention.Storage.cs:KnownPart=1 declared", // PLAN G3394: the paths that a use leaves agree on one formed binding, as InheritedBindingSource; bindings one only in a view give none, and the contract is limited.
        "Binding.Retention.Storage.cs:StorageWalk=1 key",
        "Binding.RequiredDeclarations.cs:IsGiven=1 record", // Q-1974: an associated Type without a Type keeps its words
        "Binding.RequiredDeclarations.cs:IsGiven=2 unchanged", // Q-1974: a part whose Type the conformance leaves as it is keeps its words
        "Binding.Retention.cs:ConformanceArguments=1 sufficient", // Q-1720: an abstract part agrees as written; any other form of it is left to the judge
        "Binding.Retention.cs:DeclaredPart=1 key",
        "Binding.Retention.cs:Answers=1 key", // Q-1666, SPEC 15.6.4: the one subject that answers for all at a Contract reference
        "Binding.Retention.cs:HandedApplications=1 key", // Q-1840, SPEC 8.5.4: two applications of one family of one interned subject; one below another subject is met there
        "Binding.Retention.cs:Name=1 key", // Q-1840: the interned part, once in the table of what is named
        "Binding.Retention.cs:IsHanded=1 key", // Q-1666: the interned subject and the premise of one list's rows; a like one read twice costs a step alone
        "Binding.RuntimeTypeTests.cs:BindRuntimeTypeTest=1 kind",
        "Binding.SemanticsAdaptations.cs:AdaptedType=1 kind",
        "Binding.SemanticsAdaptations.cs:FamilyApplication=1 unchanged",
        "Binding.SemanticsAdaptations.cs:FamilyUnder=1 unchanged",
        "Binding.SemanticsAdaptations.cs:FormedOver=1 unchanged",
        "Binding.Sequences.cs:BeginIterationStep=1 formed",
        "Binding.ShapeEvidence.cs:SameArgumentEvidence=1 kind",
        "Binding.ShapeEvidence.cs:SameArgumentEvidence=2 unchanged",
        "Binding.Signatures.cs:SignatureEquals=1 sufficient",
        "Binding.SlotVariables.cs:SkeletonOf=1 unchanged",
        "Binding.SlotVariables.cs:SlotValuesOf=1 unchanged",
        "Binding.Specializations.cs:MayMatch=1 sufficient",
        "Binding.Startup.cs:ValidMain=1 kind",
        "Binding.Storage.cs:CompletedParts=1 unchanged",
        "Binding.Storage.cs:StoredOriginParts=1 unchanged",
        "Binding.Structs.cs:PrepareTypeStorage=1 key",
        "Binding.Try.cs:ReportTry=1 record",
        "Binding.TypeHeight.cs:Mark=1 key",
        "Binding.TypeOrigins.cs:KeptSlot=1 key", // PLAN G4072: a declaration's entry found by its projection.
        "Binding.TypeOrigins.cs:LayersPart=1 unchanged", // PLAN G4338: a nested declaration's projection that this one's scope reads as no other Type.
        "Binding.TypeRelations.Origins.cs:OwnPlaceType=1 sufficient",
        "Binding.TypeRelations.Origins.cs:PlaceCommonType=1 sufficient",
        "Binding.TypeRelations.Origins.cs:PlaceCommonType=1 unchanged", // Q-1869: a place's Type is one of its parts', so its source owes its clauses
        "Binding.TypeRelations.Walk.cs:Discharged=1 formed",
        "Binding.TypeRelations.Walk.cs:FunctionFits=1 formed",
        "Binding.TypeRelations.Walk.cs:Relate=1 formed",
        "Binding.TypeRelations.cs:CompatibleResult=1 kind",
        "Binding.TypeRelations.cs:CompatibleSignature=1 unchanged",
        "Binding.TypeRelations.cs:RequiredResult=1 unchanged",
        "Binding.TypeRelations.cs:SelectorBinding=1 unchanged",
        "Binding.TypeRelations.cs:SubstituteTypeCore=1 unchanged",
        "Binding.Types.cs:BindTypeStructure=1 kind",
        "Binding.Unification.cs:ReadPartForm=1 key", // O-639 (e) A4-2 (b): a walk's read instances counted distinct (interned)
        "Binding.ValueCalls.cs:BindValueCall=1 kind",
        "Binding.ValueCalls.cs:CallableClosure=1 unchanged",
        "Binding.ValueCalls.cs:FormValueCallee=1 unchanged",
        "Binding.ValueCalls.cs:IndirectObjectCallee=1 unchanged",
        "Binding.ValueCalls.cs:TryCallable=1 unchanged",
        "Binding.ValueContext.cs:DiscardsFunctionBody=1 kind",
        "Binding.ValueContext.cs:IsUnitType=1 kind",
        "Binding.ValueFits.cs:FitOriginPart=1 sufficient", // Two Types one but for their Origins (Erase) hold the structural part; of any other pair the relation is asked (SameStructuralPart)
        "Binding.ValueFits.cs:NeverFits=1 kind",
        "Binding.VirtualOverrides.cs:SelectVirtualCall=2 declared",
        "Binding.WellFormedPremises.cs:FirstMet=1 key",
        "Binding.WellFormedPremises.cs:PatternPart=1 unchanged", // the target itself, formed in turn
        "Binding.WellFormedPremises.cs:TypeClauses=1 sufficient", // O-866 (A): the argument part's own Type covers its formation rows; any other states them
        "BindingModel.cs:Equals=1 representation",
        "BindingModel.cs:IsScalar=2 kind",
        "BindingModel.cs:IsWrappingInteger=1 representation",
        "ExplicitAdaptationPlan.cs:PointerOperation=1 formed",
        "ExplicitAdaptationPlan.cs:PointerOperation=2 kind",
        "ExplicitAdaptationPlan.cs:Select=1 formed",
        "StructuralCompletion.cs:Evaluate=1 kind",
        "TyCtxt.Comparison.cs:OperatorCompares=1 kind",
        "TyCtxt.Comparison.cs:OperatorTableRuns=2 kind",
        "TyCtxt.Contents.cs:HasArgumentsOf=1 representation", // Q-2037: the interners' comparisons, moved as they were from both Interns.
        "TyCtxt.Contents.cs:HasShapeOf=1 representation",
        "TyCtxt.Contents.cs:IsOf=2 representation",
        "TyCtxt.ContractFlow.cs:HandedBy=1 sufficient", // SPEC 15.6.4, 16.3: the declaring Type as written assumes what its own `drop` does; any other form of it hands the `drop`
        "TyCtxt.Formatting.cs:FormatBound=5 kind",
        "TyCtxt.Instances.cs:EraseParts=1 representation", // R7-P7b-2 commit 2 (design-b2a D): a held instance against Self, both erased.
        "TyCtxt.Retention.Calls.cs:HandedFunctions=1 unchanged", // PLAN G4179: a stored part whose form in the reader's view is the part itself is not read again.
        "TyCtxt.Retention.Calls.cs:Inputs=1 kind",
        "TyCtxt.Retention.Calls.cs:InstancePart=2 key", // PLAN G2301: the list's scan of its Signatures (T1's instantiated Handed scan, moved before the computation).
        "TyCtxt.Retention.Calls.cs:RecordOf=1 key", // G2401 (design-t 13.2): a bound's entry is the one whose Instance is not its Signature (Binding.Hand), the list's own Types, no verdict.
        "TyCtxt.Retention.Calls.cs:RowOf=1 key", // PLAN G2484: the same test for a Function value: a part of a Type is no value that is given where another signature is asked for.
        "TyCtxt.Retention.cs:Same=3 record", // PLAN G2301, O-869 (A): TyCtxt.Record's rounds compare two records' kept Types, storage entries and Own's storage Types (OwnTypes), no verdict; stays while retention records are memoized by value.
        "TyCtxt.Substitutions.cs:HeldContext=1 representation",
        "TyCtxt.Substitutions.cs:MapHeld=1 unchanged",
        "TyCtxt.Substitutions.cs:SameContext=1 representation", // R7-P7b-2 commit 2 (design-b2a A, B): two held instances, both erased.
        "TyCtxt.cs:CoreContent=1 kind",
        "TyCtxt.cs:Intern=1 representation",
        "TyCtxt.cs:IsStoredReference=2 kind",
        "TyCtxt.cs:StorageMatches=1 representation",
    ];

    [Theory]
    [InlineData("Emission failure strings", "src/Kimi/Build", "*.cs", @"\bFail\(\$?""", 0)]
    [InlineData("Unsupported diagnostic codes", "src/Kimi/Diagnostics", "DiagnosticCode.tinyhand", @"Category=""Unsupported""", 1)]
    [InlineData("Advice in the diagnostic catalog", "src/Kimi/Diagnostics", "DiagnosticCode.tinyhand", @"(?m)^\s*Advice=", 0)]
    [InlineData("Test reads and writes of Koto semantic slots", "tests/xUnitTest", "*.cs", @"(?<!Compiler|HirTables)\.(?:" + SemanticSlots + @")\b|[{,]\s*(?:Bound(?:Type|Origin|Symbol|Call|ValueCall|Constraint|RuntimeTest|Meaning|Closure)|CallStorage|ClosureStorage|ConversionBinding|EntryCall|Iteration|IsDirectStorage|FillCount)\s*:", 0)]
    [InlineData("Operator Koto subclasses", "src/Kimi/Compiler/Parsing/Koto/Expressions", "*.cs", @"\bclass\s+\w+\s*:\s*(?:Binary|Unary)Koto\b", 9)]
    [InlineData("Semantic auto-properties on Koto classes", "src/Kimi/Compiler/Parsing/Koto", "*.cs", @"\b(?:Bound[A-Z]\w*|BindingSymbol|CallPlan)\??\s+\w+\s*\{\s*get;\s*(?:(?:internal|private|protected)\s+)?set;\s*\}", 0)]

    // R5 G199b: the collection of a collectible load context or dynamic assembly flushes the runtime's process-wide caches (the cast cache
    // among them) and charges their rebuild, 98,352 bytes, to whichever test's measuring thread inserts next. A test that needs the state
    // of a fresh process runs as an Explicit test in a child process (FreshProcess). A letter in brackets keeps this row's own pattern
    // from matching its source.
    [InlineData("Test collectible assemblies and load context unloads", "tests/xUnitTest", "*.cs", @"\bAssemblyLoad[C]ontext\b|\bRunAndCollec[t]\b|\.Unload\(\)", 0)]

    // Zero-reference rows (DECISIONS R5-M162's Q3): they replace the test-read rows of the deleted emitter's members, which no
    // reference to its type admits, and of the instance entry points; comments count, so no deleted component is named as current.
    [InlineData("Compiler references to R6-gen's deleted components", "src/Kimi", "*.cs", DeletedByR6Gen, 0)]
    [InlineData("Benchmark references to R6-gen's deleted components", "src/Benchmark", "*.cs", DeletedByR6Gen, 0)]
    [InlineData("Playground references to R6-gen's deleted components", "src/Playground", "*.cs", DeletedByR6Gen, 0)]
    [InlineData("Test references to R6-gen's deleted components", "tests", "*.cs", DeletedByR6Gen, 0)]
    // R6-check H10b (D8): the same for the deleted old ownership analysis, replacing the test-read rows of its transitional entry; the
    // compiler's row is H11a's (D8), landing when the last Binding comment naming it goes.
    [InlineData("Compiler references to the old ownership analysis", "src/Kimi", "*.cs", DeletedByH10b, 0)]
    [InlineData("Test references to the old ownership analysis", "tests", "*.cs", DeletedByH10b, 0)]
    [InlineData("Benchmark references to the old ownership analysis", "src/Benchmark", "*.cs", DeletedByH10b, 0)]
    [InlineData("Playground references to the old ownership analysis", "src/Playground", "*.cs", DeletedByH10b, 0)]
    // R6-check H10b-2 (H10b D8): the same for the deleted old control-flow analysis, replacing the test-call row of its entries
    // (R4-M13a), which PLAN G428's fix brought to 0.
    [InlineData("Compiler references to the old control-flow analysis", "src/Kimi", "*.cs", DeletedByH10b2, 0)]
    [InlineData("Test references to the old control-flow analysis", "tests", "*.cs", DeletedByH10b2, 0)]
    [InlineData("Benchmark references to the old control-flow analysis", "src/Benchmark", "*.cs", DeletedByH10b2, 0)]
    [InlineData("Playground references to the old control-flow analysis", "src/Playground", "*.cs", DeletedByH10b2, 0)]
    // R8-S1a (RP6): no second statement of a table row; the test class FixedArrayEntryTest keeps its own name.
    [InlineData("Compiler references to the paths the library witness table replaced", "src/Kimi", "*.cs", ReplacedByWitnessTable, 0)]
    // The R7-R9 plan's §10.2 item 3 (R8-X1): the same for R8's deleted components, the project file included (it lists every embedded
    // template).
    [InlineData("Source references to R8's deleted components", "src", "*.cs", DeletedByR8 + "|" + DeletedByR8InSources, 0)]
    [InlineData("Project references to R8's deleted components", "src/Kimi", "*.csproj", DeletedByR8 + "|" + DeletedByR8InSources, 0)]
    [InlineData("Test references to R8's deleted components", "tests", "*.cs", DeletedByR8, 0)]
    // R9-X1b: the same for R9's deleted entries. No declaration is exempt from a structure limit (plan §10.3): CodeRuleException, the one
    // way to state an exemption, has no user.
    [InlineData("Source references to R9's deleted components", "src", "*.cs", DeletedByR9, 0)]
    [InlineData("Test references to R9's deleted components", "tests", "*.cs", DeletedByR9, 0)]
    [InlineData("Structure-limit exemptions", "src", "*.cs", @"\[CodeRuleException\b", 0)]
    // The same plan item (DECISIONS Q41): a mark names the row of PLAN that removes it, so none names a stage of R0 to R9.
    [InlineData("Transitional marks that name no PLAN row", "src", "*.cs", @"\bTransitional(?:Attribute)?\s*\((?!string row|""PLAN [GP]\d+"")", 0)]
    // The same for R7's deleted names already at 0 (R7-X1a), over the sources, the project file and the tests as R8's rows.
    [InlineData("Source references to R7's deleted components", "src", "*.cs", DeletedByR7 + "|" + DeletedByR7InSources, 0)]
    [InlineData("Project references to R7's deleted components", "src/Kimi", "*.csproj", DeletedByR7 + "|" + DeletedByR7InSources, 0)]
    [InlineData("Test references to R7's deleted components", "tests", "*.cs", DeletedByR7, 0)]
    // R7-O1 c (RP6): the same for R7-O1's deleted body judge and the names c replaced, over every source as R8's rows (Benchmark sees
    // Kimi's internals).
    [InlineData("Source references to R7-O1's deleted body judge", "src", "*.cs", DeletedByO1, 0)]
    [InlineData("Test references to R7-O1's deleted body judge", "tests", "*.cs", DeletedByO1, 0)]
    // R7-I2 (RP6): a slot frame is private to InferCtxt (the type system admits no unlogged write); SlotSolution's trial copies of
    // its frame (PerCallCallables' stand-ins) fall to 0 with PLAN G988 (R7-I2 c keeps the copy: in place it moves constructors).
    [InlineData("SlotSolution's trial copies of a frame", "src/Kimi/Compiler/Binding", "Binding.ArgumentKinds*.cs", @"\btypeScratch\.Rent\(", 1)]
    // R6-check H14, R7-Y4, R7-E5 a1 (DECISIONS R5-M9): no source reads a semantic slot of a Koto; a fact of a node is HirTables'. Comments count.
    [InlineData("Reads of Koto semantic slots", "src", "*.cs", SemanticSlotReads, 0)]
    // DECISIONS R4-M101 E8 (2a0-D D7, D8): only the C1-F4 view decodes an Origin's slot, binder or forming body, so no Mir source reads
    // them (G163); fixed-fixed entailment has one owner, so OriginPremiseClosure.AddEdge has one caller, the premise catalog's writer
    // (AddPremiseEdge, bu20's C0d).
    [InlineData("Mir reads of an Origin's slot, binder or forming body", "src/Kimi/Compiler/Mir", "*.cs", @"(\b[Oo]rigin|[Aa]tom)\w*\??\.(Slot|Binder|Body)\b|\.DeclaringBody\b", 0)]
    [InlineData("Premise edges written outside the premise catalog's writer", "src/Kimi/Compiler", "*.cs", @"(?<!this)\.AddEdge\(", 1)]
    // DECISIONS BU-111 (amended by G478): a Binding failure fact records typed parts, and its explanation text is formed only by the
    // diagnostics adapter. None is left: R7-E3 E3b-1 records the unbound slot as a related location (UnboundSlotFact.Note went).
    [InlineData("String explanations in Binding failure facts", "src/Kimi/Compiler/Binding", "*.cs", @"\bstring (?:Condition|Reason|Note)\b(?=[,)])", 0)]
    // R7-E1b: a problem's fact keeps a Type or a closed row, and a check writes no text into one: the adapter owns each row's.
    [InlineData("Text a check keeps as a problem's fact", "src/Kimi/Compiler/Binding", "*.cs", @"\bKeep\((?:object\b|\$?"")|\bRecordMismatch\([^;\n]*\$?""", 0)]
    // R7-N1a (RP6): ResolvePath is the one evaluation of a Type name and PublishPath its one writer, so these entries stay gone.
    [InlineData("Lookup entries replaced by ResolvePath", "src/Kimi/Compiler/Binding", "*.cs", @"\b(?:RootTypeName|LookupImportedType|LookupImportedValue|StopInheritedLookup|SelectTypeCandidate)\b", 0)]
    // R7-N2d (RP6): one reading of a clause as a declaration and one walk of those readings; the guards and the copies stay gone.
    [InlineData("Base-walk guards", "src/Kimi/Compiler/Binding", "*.cs", @"\bmemberLookupVisiting\b|\bqualificationVisiting\b", 0)]
    [InlineData("A clause read as a declaration", "src/Kimi/Compiler/Binding", "*.cs", @"BoundType\?\.Symbol \?\? this\.TypeName\(", 0)]
    // G416 Q2: HoldStep absorbed RawStep, so one vocabulary names a layer's step (RP6).
    [InlineData("The RawStep vocabulary", "src/Kimi/Compiler", "*.cs", @"\bRawStep\b", 0)]
    // G416 U1: a value's parts are Holdings' entries, read by every fit and fold; the private walks stay gone (RP6).
    [InlineData("Private walks of what a value holds", "src/Kimi/Compiler/Binding", "*.cs", @"\b(?:HeldParts|BorrowShaped|BorrowTarget|PartPlace|HeldPart|Stores)\b(?=\()|\bPartPlace\b", 0)]
    // R7-N4 (RP6): Binding names no attribute by string; AttributeKoto.Classify is the one read of an attribute's Name.
    [InlineData("Attribute Name strings in Binding", "src/Kimi/Compiler/Binding", "*.cs", @"""(?:Layout|LibraryImport|Test|Lang|Intrinsic|CallerLocation|Unsupported)""", 0)]
    // PLAN G1261 (R7 §10.1 item 2), G1781, G1820: no member of the compiler is named Supports and a form; an unverified adaptation is its table's located
    // Unsupported_Kd, and a fact of the grammar (TakesConstraints) or of IMPL 20.2.2 (IsSupportedLanguageVersion) is named for what it states.
    [InlineData("Supports* gates", "src/Kimi", "*.cs", @"\bSupports[A-Z]\w*", 0)]
    // PLAN G2607 (RP6): no reading takes a Contract reference from its scope; the maker of a requirement's image applies it (RequirementPart).
    [InlineData("A scope's Contract reference", "src/Kimi/Compiler/Binding", "*.cs", @"\bConformancePath\??\.Contract\b", 0)]
    public void SourcePatternDoesNotGrow(string rule, string directory, string pattern, string regex, int limit)
    {
        var expression = new Regex(regex);
        var count = SourceFiles(directory, pattern).Sum(x => expression.Count(File.ReadAllText(x)));
        Assert.True(count <= limit, $"{rule}: {count} occurrences; the limit is {limit}.");
    }

    // DECISIONS BU-24: a self-rebuild `Intern(x.Kind, x.Symbol, x.Semantics, …)` is the keep-rebuild (TyCtxt.Rebuild), the erasure (EraseParts), a
    // mapping rewriter (Storage, TypeRelations, OriginDeclarations, LocalRegions.Types, TypeRelations.Origins), a closure instance's context change
    // or an array literal's formation.
    [Theory]
    [InlineData("Self-rebuilds of a Type", "src/Kimi/Compiler", SelfRebuild, SelfRebuildSites)]
    // DECISIONS Z17 (N1): every derived Opaque value is formed by the MIR builder's gate (MirBuilder.Opaque.cs) from a producer table row;
    // an Opaque site is added only there (AddSite, its one MirBody.AddOpaque call), Site is reached only from the gate, Unsupported and
    // Invariant, and each caller of the gate is a table row, so a new producer fails here until its row is reviewed.
    [InlineData("Formers of an Opaque site", "src/Kimi/Compiler/Mir", @"\.AddOpaque\(|\bthis\.AddSite\(", "Build/MirBuilder.Opaque.cs=3")]
    [InlineData("Callers of the derived-value gate", "src/Kimi/Compiler/Mir/Build", @"\bthis\.(?:Opaque|Derived|DerivedValue|Site)\(", "MirBuilder.Acquisitions.cs=1;MirBuilder.Blocks.cs=2;MirBuilder.Constructors.cs=1;MirBuilder.Defaults.cs=1;MirBuilder.Expansions.cs=1;MirBuilder.Match.cs=1;MirBuilder.Opaque.cs=6;MirBuilder.Operators.cs=1;MirBuilder.Places.cs=2;MirBuilder.Transfers.cs=1;MirBuilder.Try.cs=1;MirBuilder.Values.cs=2;MirBuilder.cs=1")]
    // DECISIONS Z17: the readers of MirUses are the census's, each reading an Opaque site's undecided use at its root through
    // MirDescriptors.Judged, or at its Place for A1's reason (MirInit, MirMoveData), so a new reader fails here until its census row is
    // reviewed. An implementer lists IMirUses in its base list after any other; a generic constraint (where T : struct, IMirUses) is none.
    [InlineData("Readers of MirUses", "src/Kimi", @"(?<!\bwhere\s+\w+\s*):\s*(?:[\w.<>]+\s*,\s*)*IMirUses\b", "Compiler/Backend/Instances/InstanceCollector.Layouts.cs=1;Compiler/Mir/Analysis/MirBorrows.Accesses.cs=1;Compiler/Mir/Analysis/MirBorrows.Liveness.cs=1;Compiler/Mir/Analysis/MirEffects.cs=1;Compiler/Mir/Analysis/MirInit.cs=1;Compiler/Mir/Analysis/MirMoveData.cs=1;Compiler/Mir/MirValidator.Diverged.cs=1;Compiler/Mir/MirValidator.cs=1")]
    // DECISIONS BU-105: a declaration query's state has one writer, Binding.DeclQuery's transitions (R7-D2 d2's FailQuery the fourth),
    // and no reader outside the component (R7-D2 d4 took the last, BindVariableCore's guard). PLAN G949 S1-1 (B4): the
    // freeze's verify half reads the library's states in the component (LibraryQueryFault, three reads); CompleteQuery and FailQuery
    // read the prior state, QueryRecord the failed answer, QueryOpen the open state after a demand (StateClauses),
    // QueryNotStarted the not-started state that what demands nothing reads (Stated, AwaitsNames).
    [InlineData("Writes of a declaration query's state", "src/Kimi/Compiler", @"\.SetQueryState\(", "Binding/Binding.DeclQuery.cs=4")]
    [InlineData("Reads of a declaration query's state", "src/Kimi/Compiler", @"\.QueryState\(", "Binding/Binding.DeclQuery.cs=11")]
    // R7-V1 (PLAN G375): a declared signature's walk is the row's, computed at the row alone; the walk's declaration is the second count. Both
    // go with PLAN G375, in the phase of repairs (DECISIONS Q37). A conformance computes none (the owner's O-44).
    [InlineData("Computes of a declared signature", "src/Kimi/Compiler", @"\bFormSignature\(", "Binding/Binding.ConstraintValidation.Formation.cs=2")]
    // AllocationMeasurement's contract: every allocation window of the tests goes through Measure, MeasureOnce for one run that cannot
    // repeat, or MeasureHops for a compile-stack hop (DECISIONS R4-M178), which retire the thread's allocation context first; a window
    // that reads the thread's counter itself can be charged a runtime pause's unused context tail (up to ~8 KB) under load. Benchmarks
    // (src/Benchmark) are not tests. A letter in brackets keeps the pattern from matching its source.
    [InlineData("Allocation windows outside AllocationMeasurement", "tests", @"\bGC\.GetAllocatedBytesForCurrentThrea[d]\b", "xUnitTest/AllocationMeasurement.cs=7")]
    // R7-N4 (RP6): the parser classifies an attribute by its Name once, so AttributeKoto.Classify is the one read of the Name, and Binding
    // names no attribute by string (SourcePatternDoesNotGrow's row; its two hits were the deleted Kimi.Test shell's Name, R8-G1 G1-5).
    // G892: Classify stays that one read, and NameSite publishes the Name's node as a record's site (a location only, the owner's third).
    [InlineData("Reads of an attribute's Name", "src/Kimi/Compiler", @"\bIdentifierKoto\b", "Parsing/Koto/Expressions/UnaryKoto.cs=3")]
    // COMPILER_ARCHITECTURE's dependency rules (DECISIONS R5-M9; R7-M244): at R7 Syntax reads no Binding. A module's HIR store is its
    // Kotonoha's, and Syntax publishes each renumbering (SyntaxTable.PreviousIds) for HirTables to apply, so SyntaxTable names no Binding
    // table; a comment counts.
    [InlineData("Syntax's names of Binding", "src/Kimi/Compiler/Parsing", @"\b(?:HirTables|NodeColumns|BindingSymbol|BoundType|TyCtxt|SemanticQuery)\b", "Koto/Declarations/FunctionKoto.cs=1")]
    // R7-N2a (RP6): a struct has one base clause (SPEC 6.2.2), read through StructKoto.BaseClause. `.Bases` stays only where the container may
    // be an enum, which keeps its whole list until PrepareStorage fails it, or a Contract, whose refinements are many (BuildContract) and are, for a short name in one of
    // them, a list as its Constraints are (DECISIONS Q173: NameHolder, KeepStanding).
    [InlineData("A container's base clauses", "src/Kimi/Compiler/Binding", @"\.Bases\b|\{ Bases\b", "Binding.AssociatedTypes.cs=2;Binding.Contracts.cs=2;Binding.Expressions.cs=2;Binding.OriginProof.cs=2;Binding.Storage.cs=3")]
    // R7-N1a (RP6): ResolvePath reads the Type namespace; the others are the alias and module walks (R7-N1 e) and their own tables. PublishPath
    // alone writes a use's imported environment. R7-N1 f: a scope's formal parameters (BindingScope.Parameters.Types) are Type-namespace
    // reads too: TypeStage's (the root path reads its root through it) and the library witness rows' own slots. Types' second is the
    // associated Type that a refused base clause's projection names, for its record alone (IndirectBase, R7-M759).
    [InlineData("Type-namespace reads", "src/Kimi/Compiler/Binding", @"\.Types\.(?:GetValueOrDefault|TryGetValue)\(", "Binding.LibraryWitnesses.cs=1;Binding.Modules.cs=2;Binding.ResolvePath.cs=2;Binding.Types.cs=2")]
    [InlineData("Writes of a use's imported environment", "src/Kimi/Compiler/Binding", @"\.importedContainers\[", "Binding.ResolvePath.cs=1")]
    // R9-X1b: one loop reads every item list (Parser.ParseItems over an IItemList: a container's members, a document's root items or a
    // body's), and one entry every Type (Parser.ParseType, whose TypeContext is the Type's position).
    [InlineData("Lists of the one item loop", "src/Kimi/Compiler/Parsing", @"\bIItemList\b", "Koto/Declarations/DeclarationContainers/DeclarationContainerKoto.cs=1;Koto/Declarations/DeclarationContainers/GroupKoto.cs=1;Parser.Blocks.cs=6")]
    [InlineData("The one Type grammar entry", "src/Kimi/Compiler/Parsing", @"\bstatic\s+\S+\s+ParseType\(", "Parser.Types.cs=1")]
    // PLAN G647: a walk of one Type's parts has no count of its own, so a depth or count compared with a literal stays at the census's
    // sites, over the whole compiler (Mir/Build and Mir/Analysis are in scope and have none): Origin-term nesting (FunctionTypes'
    // inner Origin), a record path's length (TypeRelations.Walk) and sizes that bound no walk
    // (Attributes' stackalloc threshold, SlotSet's word count, TemporaryKotoList's inline slots). A walk over syntax has none
    // (SyntaxNesting's bound, IMPL A.4; D-932). A walk across a declaration names its bound, which this pattern does not read.
    [InlineData("A walk's own count", "src/Kimi/Compiler", @"\b(?:[dD]epth|layers|count|steps|level|fields)\s*(?:<=|>=|==|<|>)\s*(?:[2-9]|\d\d+)\b", "Binding/Binding.Attributes.cs=1;Binding/Binding.FunctionTypes.cs=1;Binding/Binding.SlotSet.cs=1;Binding/Binding.TypeRelations.Walk.cs=1;Parsing/Koto/Common/TemporaryKotoList.cs=2")]
    // DECISIONS R7-C2e1: a view's state is counted where it is written, so a ConstraintEnvironment's fact sets are written only by its own
    // members (Invalid and the flags have private setters), and a BindingScope's link only through its counting setters.
    [InlineData("Writes of a constraint environment's fact sets", "src/Kimi/Compiler", @"\b(?:Facts|DirectFacts|DerivedFacts)\.(?:Add|Remove\w*|Clear|UnionWith|ExceptWith|IntersectWith|SymmetricExceptWith|Insert|TrimExcess)\(", "Binding/Binding.Constraints.Model.cs=9")] // R7-C3 (F's C2 rulings 272-273): a failed premise stays in the sets (its state); Q-1666: a supplied row is DerivedFacts' and, once, Facts' (Supply), and ClearSupply leaves the written ones
    // RS-4b c3b (RegionTableKey's Steps; its review's take-in): while a body is being bound, each change of what a row of the region table
    // reads and no other part of its key moves regionSteps at its writer: a node bound (Expressions), a region fixed (PublishRegionValue,
    // FixAtCall, Hold), that a call's solve gives it nothing (SolveCallRegions; without an entry no publication moves the key), its
    // positions (JoinRow), a close's start and end (ClosePending) and where a settling's round or the solve of the calls that waited gives a body's own `var`
    // regions their answers and takes them back (completedBody, SettleSignatureRows, SolveWaitedCalls; PLAN G2918). The waiting changes (a closed outlives
    // variable's visit, WaitsAt, the visit's one writer; a pending member, AddPendingMember) move waitingSteps (RegionTableKey's Waits)
    // instead, which this row does not count. A removed or a further row step fails here until its row is reviewed.
    [InlineData("Moves of the region table's steps", "src/Kimi/Compiler/Binding", @"\bregionSteps\+\+", "Binding.Expressions.cs=1;Binding.LocalRegions.cs=6;Binding.OriginClauses.cs=2;Binding.OriginInference.Calls.cs=3")]
    [InlineData("Writes of a closed outlives variable's visit", "src/Kimi/Compiler/Binding", @"\bwith \{ Visit = ", "Binding.LocalRegions.cs=1")]
    [InlineData("Counts of a view's state", "src/Kimi/Compiler/Binding", @"\b(?:Version|LinkVersion)\+\+", "Binding.Constraints.Model.cs=7;BindingModel.cs=1")] // Q-1666: a supply's rows, its removal and its cut (Supply, ClearSupply, MarkCut); Q-1703: Rewrite's, a header's completion that gives its facts their Origins; R7-C3: FailPremise's change replaces Fail(Koto)'s (rulings 272-273); O-639 (e) A1a r1.5 (R7-M272): AddHeadType's, a head scope's Types (F's OE-114 item 1, OE-115 item 2)
    // R7-C3 cost (F's C2 ruling 318, C1): only the census's writers write the Failed state. ConstraintEnvironment.FailPremise is called
    // by Binding.FailPremise only, and NameUnprovenInput by FailInput only (Binding.premiseFailures). A direct call anywhere else would
    // leave the census at 0, and the per-proof readers would answer "nothing failed".
    [InlineData("Writers of the Failed state", "src/Kimi/Compiler", @"(?<!\bthis)\.(?:FailPremise|NameUnprovenInput)\(", "Binding/Binding.ConstraintValidation.cs=1;Binding/Binding.Diagnostics.Prerequisites.cs=1")]
    // Z3-B1 (SPEC 6.4.2 step 3, 8.11.4): a premise's Statements are recorded only by the two writers that hold another declaration's
    // premise under a substitution (ConstraintEnvironment's contract); a new copying writer whose premises carry bounds joins here.
    [InlineData("Writers of a premise's Statements", "src/Kimi/Compiler", @"\.AddStatement\(", "Binding/Binding.ContractMatching.cs=1;Binding/Binding.VirtualOverrides.cs=1")]
    // DECISIONS R7-C2e1: Completion's zero is Provisional and only the whitelist's members (W1-W8 and an outermost walk, the
    // ContractSolver header) give Complete, so a new route is Provisional until a reviewed row joins them: a further site fails here.
    // Every spelling of Complete is counted (an assignment, a return, an arm, an argument, a cast), the comparison in Reading included.
    // R7-C3a: W7, the identity classes' Completion member (DECISIONS R7-M20's amendment). R7-C2e2 e2-3a: W8, ReadSourceState
    // (SourceStates.cs); W6's meets in AvailableContractPremise and AvailableConstraintFact (ContractSolver.cs); and an outermost
    // look-up's start and admission (ContractSolver.Rows.cs: both FirstRows', which keeps the rows of a Complete one alone, Q-1666).
    // R7-C2c2 c2-4a (review-impl-c24a B1, a row for the review): MemberOf's Complete where the view has no identity premise (no
    // table is read); with one it gives the table's W7.
    // R7-C2c2 c2-4b (design R3.3): ClassForm's Complete where the view has no identity premise (with one it gives the table's W7, as
    // MemberOf); SubstituteIdentity's and IdentityPremise's (TypeIdentity.cs's two; W2, W3, which W7 replaces, DECISIONS R7-M20) went
    // with those members (a removed subject, not a weakened rule).
    // e2-7 (G1406-31, on G1406-30 OP-3): ContractSolver.cs's two of the walk's supply memo: ContractSupply's empty-meet start, a meet's
    // identity (W6's kind, as an outermost walk's start) before its first instance's W4 parts (InstantiatedContract and the ContractConstraint
    // `ref` overload, R7-M20's W4 list). The memo is gone (Q-1666, 6 -> 5): a scope's list is formed once.
    // G309-R C2b, G2607: ContractTypeCore's start (BoundContracts.cs 2 -> 1, ContractTypes.cs 3 -> 4), an empty meet's identity: a reading
    // substitutes no Contract reference, whose Provisional it met.
    // O-639 (e) U6 c2: NormalizeProofTypeCore's start went with its member, a removed subject (Constraints.cs 2 -> 1): J1 reads a
    // proposition's Type as ContractType's answer (W4) in its class's form (W7).
    // Q-1666 c: TypeIdentity.cs's one, ClassesOver's premise of a row that StatedClasses says: a fact available in a view whose table is Final
    // (TypeIdentity.Supply.cs's three went with the supply that it read by itself).
    // PLAN G4151: AssociatedTypes.Specification.cs's second, SelectedOutcome's selection that names a Type over final reads alone.
    // Q-1906: BuiltinArithmetic.cs's and FixedArrays.cs's, W5's gates of the two routes to a built-in row's binding, are one: BuiltinProjection's, in
    // AssociatedTypes.Specification.cs (2 -> 3).
    [InlineData("Answers given Complete", "src/Kimi/Compiler", @"\bCompletion\.Complete\b|\(Completion\)", "Binding/Binding.AssociatedTypes.Specification.cs=3;Binding/Binding.BoundContracts.cs=1;Binding/Binding.Constraints.cs=1;Binding/Binding.ContractSolver.Rows.cs=2;Binding/Binding.ContractSolver.cs=5;Binding/Binding.ContractTypes.cs=4;Binding/Binding.SourceStates.cs=1;Binding/Binding.TypeIdentity.Classes.cs=1;Binding/Binding.TypeIdentity.Keys.cs=2;Binding/Binding.TypeIdentity.cs=1")]
    // R7-C2c2 c2-4a (design §4's Owner row, review-impl-c24a N4): an identity class's Member reaches the judgments only through
    // MemberOf, which the Contract judge, the capability judge, JudgeConstraintAtom's other arms and ContractTypeCore's (E) arm read;
    // IdentityClasses.Member's other reader is Refuted; R7-C3 C7: the capability works' key reads it once more (JudgedCapabilityKey, the
    // subject the judge judged). The well-formedness walk reads none (G2871): the instance it is given is ContractTypeCore's answer.
    // A further reader fails here until its row is reviewed.
    [InlineData("Readers of a class's Member", "src/Kimi/Compiler", @"\bMemberOf\(", "Binding/Binding.Capabilities.cs=2;Binding/Binding.ConformanceConditions.cs=1;Binding/Binding.Constraints.cs=1;Binding/Binding.ContractTypes.cs=1;Binding/Binding.Contracts.cs=1;Binding/Binding.TypeIdentity.Keys.cs=1")]
    // R7-C2c2 c2-4b (design R4.12b, R4.12c; ClassForm's contract in Keys.cs): an identity class's one form reaches Types only through
    // ClassForm, read by the one intake of each judgment over identical Types: J1 a proposition's identity (Constraints.cs:
    // NormalizedForm, NormalizeProofConstraint's subject, required Type and Contract reference (NormalizedContract, which ProveConformance
    // reads too, R7-C2c2 c2-5c); Contracts.cs: ProveConformance's subject), J3 the Type relation at a use (TypeRelations.Walk.cs: the walk
    // root's two sides; CallableSelection.cs:
    // CallableContractType; ArgumentKinds.Solution.cs: SlotSolution.InView, a call's part where its candidate's solution makes it,
    // PLAN G3450; a failed fit's record and CheckTypeUse read the pair the walk's intake published, F's C2 rulings 307 (2),
    // 315), J4 a slot's bindings agree (CallSlots.cs: the evidence at Infer's head and the kept binding in its
    // bound-slot branch; J4's parameter side, a pattern's Type parameter that is no slot of the solve, a nested callee's enclosing
    // parameter: R7-C3, F's C2 rulings 276 (1), 278), and (ii) a use's binding
    // input (Expressions.cs: the expected and the bound Type, and the expected one a transfer's failed operand was bound at, PLAN G4058; Variables.cs; Conversions.cs: a conversion's written target,
    // BindConversionTarget, PLAN G1240; ControlFlow.cs: a join's common-Type sources, SelectCommonType's intake, PLAN G1226), and
    // (iii) a member step's receiver (R7-N1 c-b: MemberLookup.cs, QualifierSelection's
    // receiver Type; ResolvePath.cs, EvaluateProjection's normal form), and (v) a storage walk's reading of a projection at a by-value position (AssociatedTypes.Specification.cs:
    // ProjectionReading, which the inline walk reads, R7-C3, F's C2 ruling 304; moved from InlineLayouts.cs by R7-C6 c c-2), and (vi)
    // SPEC 15.6.4's handed callables (O-639 (e) S1-R, F's OE-111: Retention.cs, HandedSignatures): which reached Type the walk walks, one
    // per form in the callee's view; the form is the walk's set key only (the walk skips same-form duplicates),
    // and the forms by which an identity names a premise's subject (IsHanded, Name; dev's Named and Name),
    // and (vii) SPEC 8.5.5's evidence in a path's head (O-639 (e) AD, OE-27 item 4:
    // AssociatedInference.cs, HeadForm): the extraction walk, InferredEvidence's pairing and an inferred binding's stored representative,
    // each in the head its evidence is formed in, and (ix) SPEC 8.6.3's identification (PLAN G2607: Signatures.cs, SignatureRelation: a
    // requirement's part and an implementation's in the conformance scope; CallableContracts.cs: the pair the comparison's solve aligns there); Keys.cs
    // is ClassForm's own recursion. J2 reads the classes, no form. NormalizedForm, J1's reading through ClassForm, is counted with it, so its callers
    // are reviewed rows too (G563-C's implementation review N2, F's G563C-6): Constraints.cs 5 (NormalizedForm's declaration and its
    // ClassForm, NormalizeProofConstraint's subject and required Type, NormalizedContract's reference).
    // And (x) SPEC 15.6.4's Types that a contract states (Retention.Storage.cs, CalleeFormsOf): the form of each abstract one in the
    // classes that the callee's own premises give at any depth (StatedClasses).
    // And (xi) SPEC 8.3.2's bounds of what something names (Retention.cs, Name and
    // Named): a subject and the Types that a clause names are met by their forms in the callee's scope, in the walk's set key only.
    // A further reader fails here until its row is reviewed.
    [InlineData("Readers of a class's form", "src/Kimi/Compiler", @"\b(?:ClassForm|NormalizedForm)\(", "Binding/Binding.ArgumentKinds.Solution.cs=1;Binding/Binding.AssociatedInference.cs=1;Binding/Binding.AssociatedTypes.Specification.cs=1;Binding/Binding.CallSlots.cs=3;Binding/Binding.CallableContracts.cs=2;Binding/Binding.CallableSelection.cs=1;Binding/Binding.Constraints.cs=5;Binding/Binding.Contracts.cs=1;Binding/Binding.ControlFlow.cs=1;Binding/Binding.Conversions.cs=1;Binding/Binding.Expressions.cs=3;Binding/Binding.MemberLookup.cs=1;Binding/Binding.OriginInheritance.cs=2;Binding/Binding.ResolvePath.cs=1;Binding/Binding.Retention.Storage.cs=1;Binding/Binding.Retention.cs=2;Binding/Binding.Signatures.cs=2;Binding/Binding.SlotProperties.cs=1;Binding/Binding.Structs.cs=1;Binding/Binding.TypeIdentity.Keys.cs=6;Binding/Binding.TypeRelations.Walk.cs=2;Binding/Binding.Variables.cs=1")]
    // H11b-0 B0 (RP6): an Origin declaration's state is private; its formation alone names `Forming`, file by file, each occurrence
    // forming the declaration it names (the type's file: the member and its contract's three mentions). Every other read is one of
    // OriginDeclaration's read members, so the readers of a declaration, a failed one included, are those members' callers. R7-O2 A4-L:
    // `Binding.LocalOrigins.cs`'s are the initializer's and the annotation's formation alone, which give the omitted slots regions and
    // set the declarations' state (30 -> 12: SolveLocalBounds, the `let` branch's publish loop and the `Inferred` side table went); a
    // `let` region's value is published by FixDeclaredRegions (Binding.LocalRegions.cs), which reads the read members `Relations` and
    // `SubstitutionPairs`, so that file has no row.
    // PLAN G1369: `Binding.OriginDeclarations.Failures.cs` lost the dead first-failure copy (5 -> 4); `Binding.OriginDeclarations.cs`'s
    // SubstituteOriginEqualities reads the completed relations and counts a local's fixed regions (FixedRegions; 29 -> 28).
    // O-757 (A) (DECISIONS R7-M422): `Binding.OriginClauses.cs`'s two are the declaration judge's publication of a struct's or enum's
    // formation: MoveFormationRows, the formation's only writer, which forms the declaration it names, and PublishFormations' flip of
    // FormationPublished (rule W), that fact's only writer. PLAN G2242: `Binding.ConformanceConditions.cs`'s one is PublishEvidence, the only
    // writer of FormationEvidence.
    // PLAN G2498: `Binding.OriginDeclarations.cs` rises to 29 by StateDomains, the one producer of the relations that a signature's applied
    // associated Types state, formed beside its clauses. PLAN G2813 (init-regions): `Binding.LocalOrigins.cs` falls to 9, as the initializer's
    // close forms no met value (the two replacement writes of one went): every Origin it infers is a region or rests on a failed Type.
    // PLAN G2857: SubstituteOriginEqualities names its
    // formation once (29 -> 28). OB-N4: BeginOriginDeclaration lost its walk over the declared names (28 -> 27).
    // OB-N8: the binding sets' own reader and binder went (27 -> 25); a Constraint's names are declared, formed and
    // checked against what they would hide (25 -> 29). OB-N18: `Binding.OriginInheritance.cs` names each header's formation once (6 -> 2) and
    // CompletePendingOrigins its own (29 -> 28). Q-1702: a declaration keeps no body, which only a local's own clauses read (28 -> 27);
    // Q-1701: a Constraint and an associated Type's right-hand side declare none (27 -> 26).
    [InlineData("Formation of an Origin declaration", "src/Kimi/Compiler", @"\bForming\b", "Binding/Binding.ConformanceConditions.cs=1;Binding/Binding.LocalOrigins.cs=9;Binding/Binding.OriginClauses.cs=2;Binding/Binding.OriginDeclarations.Failures.cs=3;Binding/Binding.OriginDeclarations.cs=26;Binding/Binding.OriginInheritance.cs=2;Binding/Binding.Origins.Model.cs=4")]
    // RR-1 c2 design 1.2: a root comparison's verdict (OwedContract) is made by ContractRelations alone: its constructor, the named values
    // Rests, Refused and Proven, and the makers CompareContracts (the walk's refusal) and Unsolved (the solve's); every publisher reads its Proof and Failure. Each construction spells the type's name (no target-typed `new`).
    [InlineData("Makers of a root comparison's verdict", "src/Kimi/Compiler", @"\bOwedContract\(", "Binding/Binding.ContractRelations.cs=6")]
    // PLAN G949 S1-0b r2 and r3 (the library-layer dump's number rule, KimiLibraryShapeTest.LibraryLayer): a number naming a walk's or
    // memo's order, or a change counter, is read only by the walk or memo that assigns it. Each row counts every name through which the
    // number is reached, its holder and a member returning it included:
    // - a scope's view serial and the chain state it names: declared in BindingModel and read by ContractSolver's SerialOf, whose callers
    //   compare the serial for equality only (ContractSolver, its Rows, TypeIdentity's memo and ProofInRequest; Q-1562 p3: AtOwnView names the asking scope's own entry). From PLAN G949 S1-1 the library pass
    //   settles every library scope's serial before the freeze (SettleViewSerials) and the dump compares it by value, so w1 sees a later
    //   step's write to a library scope's (G949 ruling 205 C2);
    // - a slot property work's Consumer mark: read by SlotProperties' edge collection; compared by value from S1-1 too, since a
    //   frozen library work is never active, so no later call marks it;
    // - an inline summary's Tarjan Index and Low: read in InlineLayouts, the one file that names the summary, its stores or Summary, the
    //   member returning one (ComponentSummaries' own Summary shares the name and is counted too: 6 -> 7, Q-2001's question of an instance's
    //   part); the dump prints them as # and compares the rest of their row. All are Binding's private members, so only Binding's partial
    //   files, in its directory, reach them;
    // - a component summary's Tarjan Index and Low (R7-C6 c, DECISIONS R7-M233): read only in ComponentSummaries (Summary and
    //   VisitSummary, SummarizeInlineStorage's form, not shared), the dump's # rule as the inline summary's (KimiLibraryShapeTest's Number).
    // A further reader fails here until its use is reviewed (equality only for a serial or a mark; the dump's # rule for a Tarjan number).
    [InlineData("Readers of a scope's view serial and state", "src/Kimi/Compiler", @"\bView(?:Serial|State)\b|\bSerialOf\b", "Binding/Binding.ConditionalConformances.cs=1;Binding/Binding.ContractSolver.Rows.cs=4;Binding/Binding.ContractSolver.cs=12;Binding/Binding.TypeIdentity.cs=3;Binding/BindingModel.cs=3")] // Q-1666: a head's reading is its own, so TypeIdentity reads the serial once less; PLAN G3554: ProofInRequest's key (equality only, cleared with the request); O-639 (e) A1a (vi): HeadClasses' Limited reading, ReadingOf's key (TypeIdentity's memo, equality only; OE-119 item 2, OE-122 item 2); A4-2: SettleViewSerials settles each library path's head (CompleteHeads), a settle as its other calls; Q-1562: its overlaps' settle is gone with their scopes
    [InlineData("Readers of a slot property work's Consumer mark", "src/Kimi/Compiler", @"\.Consumer\b|\bConsumer:", "Binding/Binding.SlotProperties.cs=2")]
    [InlineData("Holders of an inline summary's Tarjan numbers", "src/Kimi/Compiler/Binding", @"\b(?:InlineSummary|inlineSummaries|inlineSummaryPool|inlineComponents|Summary)\b", "Binding.ComponentSummaries.cs=7;Binding.InlineLayouts.cs=43")]
    // PLAN G949 S1-0b r3 (the dump's epoch rule): the memos of one capability epoch are the program's because each pass begins with
    // ResetCapabilities: its one call is ResetPass's, which the pass driver's RunPass runs first in each pass of each run, the library
    // pass's and the program pass's, and ResetPasses for each pass on an edit (Invalidate; Binding.Passes.cs; G949 S1-r1a and S1-r1b, the
    // premise reviewed there: an epoch store a pass reads is its own part's or ends at that pass's start, so after a Bind the program
    // pass's epoch is the one the shared stores hold, and the layer's part's closure index the library pass's). A further caller fails
    // here until the epoch rule's premise is reviewed again. Binding's own ResetPass calls are this.ResetPass (a member call's spelling);
    // the conformance identities' and paths' ResetPass(ulong) (S1-b1) are other members of the name. PLAN G949 S1-1 (B4): an edit's
    // revocation resets the program pass alone, in Invalidate (Binding.cs), where S1-r1b's ResetPasses reset both passes in the driver.
    [InlineData("A pass's start ends the capability epoch", "src/Kimi/Compiler", @"\bResetCapabilities\(|\bthis\.ResetPass\(", "Binding/Binding.Capabilities.cs=1;Binding/Binding.Pass.cs=1;Binding/Binding.Passes.cs=1;Binding/Binding.cs=1")]
    // PLAN G949 S1-r1b (review-r1a RC1, review-s1r1 Re-check 3 RC-c): the running part's bounded Callable clauses are written by their
    // owner (Binding.EffectDeclarations.cs) and handed over by the driver (Binding.Passes.cs); every reader reads the pass's view
    // (selectableEffectClauses), which holds the library layer's clauses too. A read of the running part alone (CollectCallableEffectUses'
    // guard, AvailableCallableEffects) would skip a library callee's bounded clause in a program that states none, which no program
    // can show until the library declares one (KimiLibraryShapeTest.TheLibraryDeclaresNoBoundedCallableClause).
    [InlineData("The running part's Callable effect clauses are read through the pass's view", "src/Kimi/Compiler", @"\bthis\.callableEffectClauses\b", "Binding/Binding.EffectDeclarations.cs=2;Binding/Binding.Passes.cs=1")]
    // PLAN G949 S1-r1b (review-s1r1b N-c): AvailableEffectBounds reads the composed view of every pass's effect bounds, which holds the
    // program part of the previous Bind while the library pass runs, so only readers after the Bind call it: EffectObligations (MIR's
    // effect solve), SemanticQuery and the hover. An in-pass caller fails here; it takes the pass's view, as
    // selectableEffectClauses does for the Callable clauses (PassPart's in-pass rule).
    [InlineData("Every pass's effect bounds are read after the Bind", "src/Kimi", @"\bAvailableEffectBounds\(", "Checking/Hover/HoverBuilder.Effects.cs=2;Compiler/Binding/Binding.EffectDeclarations.cs=1;Compiler/Binding/Binding.EffectObligations.cs=2;Compiler/Binding/SemanticQuery.cs=2")]
    // PLAN G949 S1-r1b (F's ruling 170; R7-M640): inside a pass Binding reads a conformance identity's paths only through ImplTable.PathsOf.
    // PathStorage is ImplTable's and the model's own; the public Paths serves readers after the Bind and tests. An inference
    // batch's Paths (a batch's, not an identity's) is read through a batch (R7-C4 removed the last other match).
    [InlineData("Binding reads an identity's paths through ImplTable.PathsOf", "src/Kimi/Compiler/Binding", @"\.PathStorage\b|(?<!InPass|impls|batch)\.Paths\b|\{ (?:Paths|PathStorage)(?:\.|:)", "Binding.Contracts.Model.cs=4;ImplTable.cs=5")]
    // PLAN G949 Stage 2 (R8-L1 under O-381 (b)): a reader reaches its Binding's facts through its own Binding, never through a node's
    // compilation, so a compilation's MIR builder can read library nodes after the freeze's Binding is dropped. The route's sites, file
    // by file: the route units lowered them to CodeContext's and the parser's, which R7 owns.
    [InlineData("Routes from a node to its compilation", "src/Kimi", @"CodeContext\.Compilation|Kotonoha\.Compilation", "Compiler/Core/CodeContext.cs=1;Compiler/Parsing/Koto/Declarations/DeclarationContainers/DeclarationContainerKoto.cs=2;Compiler/Parsing/Koto/Koto.Ownership.cs=3;Compiler/Parsing/Parser.Directives.cs=3;Compiler/Parsing/Parser.PrimaryExpressions.cs=2")]
    // R7-O1 c (RP6; DECISIONS R7-M66, R7-M120, R7-M123): Binding judges no body relation, so the relation judge, internal and so within
    // reach of every source (Benchmark sees Kimi's internals; OriginRecoveryTest reads its answer, no judge), is read only by OJ1, the
    // declaration frame (JudgeDeclarationPosition's two directions, JudgeOriginObligation's two), OJ3, Owned's static check
    // (RefutedStatic), and OJ4, a Callable comparison (the walk's PositionFits, ComparedRegionLimit, LeavesBodyRows), besides its
    // declaration and its meet recursion. An Origin relation becomes a Binding record only through its entry points, counted at their
    // call sites whatever form constructs the relation (their declarations included): RecordOrigin with a relation (V5: the declaration
    // judge's JudgeDeclaredRelation and PublishCallRelations, over JudgeDeclarationPosition's callRelationScratch) and the Owned record's
    // kept OriginRecord (OJ3's judged `outlives static`, R7-M123); V6, RecordResolvedOrigin, went at raw C C1b-2b. A contract
    // record (`new(null, ...)`) and the A5 adapter's facts (Compilation.Publication) are not counted. A further site fails here until its row is reviewed.
    [InlineData("The relation judge's call sites (OJ1, OJ3, OJ4)", "src", @"\bJudgeOriginRelation\(", "Kimi/Compiler/Binding/Binding.OriginClauses.cs=2;Kimi/Compiler/Binding/Binding.OriginProof.cs=6;Kimi/Compiler/Binding/Binding.OwnedConversions.cs=1;Kimi/Compiler/Binding/Binding.TypeRelations.Walk.cs=1")]
    [InlineData("Binding's Origin relation records (V5, OJ3)", "src/Kimi/Compiler", @"\bRecordOrigin\((?![^,()]*, new\(null\b)|\bcallRelationScratch\.Add\(|\bKeep\(new OriginRecord\((?!null\b)", "Binding/Binding.CallRelations.Records.cs=2;Binding/Binding.OriginClauses.cs=2;Binding/Binding.OwnedConversions.cs=1")]
    // Who asks for an obligation's judgment in Binding: the declaration frame (OJ1), and one question about a body's row, RestsOnAnother's (PLAN G3923):
    // it decides only whether a refused use ends in its record or in the limit, forms no record, and nothing keeps its answer.
    [InlineData("Callers of an obligation's judge", "src", @"\bJudgeOriginObligation\(", "Kimi/Compiler/Binding/Binding.ConformanceConditions.cs=1;Kimi/Compiler/Binding/Binding.OriginClauses.cs=1;Kimi/Compiler/Binding/Binding.OriginProof.cs=1")]
    // The identity limit's contract (SPEC 8.3.3; G1406-64, G1406-65; Binding.TypeIdentity's ReadIdentityLimit): only a judgment's
    // record writer refuses, over the reading its own answer read, a judge in the proof channel, and a requirement's own judge outside a
    // proof (ContractAgreement's KeyRefused: no node, no frame open, so the refusal settles at once at the declaration as that requirement's
    // record); no reader or search step does. RefuseProof's
    // callers are ReadIdentityLimit, ExpandScopeContractPremises (the list that is cut at PremiseLimit, one place for every reader), TypeHeightLimit,
    // ProveWays (a proof past ProofLimit) and ContractTypeCore's closed read past PremiseClosureLimit alone. A further caller fails here until its row is reviewed.
    // O-639 (e) A2 (the owner's O-652 (a)): ContractTypes 0 -> 1, ContractTypeCore's Member arm refuses through RefuseProof at the query's scope
    // where its closed table's own-selection read passed PremiseClosureLimit (no table to record the limit; ReadIdentityLimit's third exception).
    // O-639 (e) A1b (F's review, OE-193 item 4): ContractAgreement 1 -> 4 (VerifyCollisions, ValidateBoundConformanceAgreement's pair
    // record and AssociatedTypeAgrees' key match, record writers over the relation's or the joint head's reading, design-batch-align §2,
    // recheck C1) and AssociatedTypes 2 -> 3 (Grouping, a specification clause's grouping refused).
    // O-639 (e) OE-189 (F's review of the row, OE-193 item 4, OE-199 item 1): ContractAgreement 4 -> 5, KeyRefused in place of the two per-key
    // sites and the pair's two record writers (VerifyConformanceAgreement, ValidateBoundConformanceAgreement) resting its use on a key's refusal
    // where no requirement of the pair differs.
    // R7-E5 c2-call (its implementation review's C1): Calls 3 -> 2, BindCallCore's miss arm is the FailMissing call, whose ReadIdentityLimit
    // the Diagnostics row already counts.
    // PLAN G2646, Q-1666: ContractSolver.Rows' is PremiseRefinesDeclaration, the question by declaration; ContractSolver's are Supply, the one entrance, and
    // ExpandScopeContractPremises, the list's limit. Retention's walk reads its forms as they are and refuses nothing (1 -> 0).
    // Q-1612 (PLAN G3389): Structs 0 -> 1, FailConstructorAbsence: a Type parameter has no constructor only where its reading is whole.
    // Q-1842 (PLAN G3461): ConditionalConformances 1 -> 2, ProveWays: the proof of one conformance has asked as many as it may.
    [InlineData("Callers of the identity limit", "src/Kimi/Compiler/Binding", @"\bthis\.(?:ReadIdentityLimit|RefuseProof)\(", "Binding.AssociatedTypes.Specification.cs=1;Binding.AssociatedTypes.cs=3;Binding.CallableEffects.cs=1;Binding.CallableSelection.cs=1;Binding.Calls.cs=2;Binding.ConditionalConformances.cs=2;Binding.Constraints.cs=3;Binding.ContractAgreement.cs=5;Binding.ContractSolver.Rows.cs=1;Binding.ContractSolver.cs=2;Binding.ContractTypes.cs=1;Binding.Diagnostics.cs=1;Binding.EffectDeclarations.cs=1;Binding.InferenceBoundaries.cs=1;Binding.Problems.cs=1;Binding.Structs.cs=1;Binding.TypeHeight.cs=1;Binding.TypeIdentity.cs=1;Binding.Types.cs=1")]
    // IMPL A.4, 21.3.2 (Binding.TypeHeight): a Type past the height limit is refused at three calls: a substitution's, which names its binder for
    // the run's last owner; that of an instance's part that is proven to grow (Q-2001, GrowingPart), which names the instance's declaration,
    // the binder that the part's own substitution would name; and a refused conformance's reader, which asks only where a site runs. So every
    // refusal has an owner, and a new step of a pass needs none of its own. The limit is read by the substitution, a node's Type
    // (HeightChecked) and a written Type (BindType); a further caller or reader fails here until its binder or its site is read.
    [InlineData("Callers of the height refusal", "src/Kimi/Compiler/Binding", @"\bthis\.RefuseHeight\(", "Binding.CallSubstitution.cs=1;Binding.ComponentSummaries.cs=1;Binding.TypeHeight.cs=1")]
    [InlineData("Readers of the height limit", "src/Kimi/Compiler/Binding", @"(?<!bool )\bOverHeight\(", "Binding.CallSubstitution.cs=1;Binding.TypeHeight.cs=1;Binding.Types.cs=1")]
    // SPEC 8.6.1 (PLAN G2242; Binding.ConformanceConditions): who asks whether a Type has a conformance. A caller that then uses the
    // conformance as evidence owes its Origin conditions (OweEvidence); one that only asks, or whose judgment another site's use rests on,
    // owes nothing. A further caller fails here until it is read as one of these.
    // - Uses, owed where the selected call or Item is published (PublishSelected, BindPropertyCall, CompleteFunctionItem): a callee's
    //   clauses and a member's `when` conditions (ConstraintValidation.StepFive over Constraints.Substitution, ConditionalMembers), an operator's
    //   requirement and every requirement call's at Final (RequirementWitness' RequirementPremise, ComparisonProofs, ArithmeticOperators,
    //   Indexers' ConformsHere); at their own sites, a loop's two conformances (Sequences' BindUserIteration) and a projection of a body
    //   (AssociatedTypes, ConstraintValidation's ProveProjection). A value call of an abstract callee rests on a premise (Check's RequireValueCall), which has no Origin condition.
    // - Uses that owe nothing yet (PLAN G2242's second commit): a Type's formation (ConstraintValidation), another conformance's
    //   verification (ContractMatching, InheritedConformances), an intrinsic capability that rests on a conformance (Capabilities, ComponentSummaries).
    // - Questions: the proof's own recursion (Constraints, ConditionalConformances, ConstraintValidation's fact and closed clauses, SourceStates),
    //   which form or member applies (AdmittedForms, ArithmeticContracts, ContractAgreement, ContractCalls, Operators, ReadTypes, VirtualOverrides,
    //   AssociatedTypes), a failed loop's record (Sequences' FailIterationSubject), a requirement's Item, whose call owes (RequirementItems), whether an unresolved projection has evidence (AssociatedTypes' HasEvidence: what a layout sums up after the judgment, a formation's row and
    //   what a declaration keeps; PLAN G2421, G4270), whether a `when` atom at a record's key is Refuted, Proven or open (Retention's
    //   AtomWays; PLAN G2677): the record assumes what each use owes, and is itself no use; which conditions of a path a late use still waits for (ConformanceConditions'
    //   Open, asked by OpenConditions; PLAN G2658), and whether its evidence stands without a way that fails (Open, asked by RestsOnAnother; PLAN G3923): the use owes what the path leaves; whether a call's contract, which names its Origins by number, knows the path of its Constraint
    //   (GivenEvidence): the call has owed it; which alternatives of an `or` are proven (ConformanceConditions' AlternativeRows; PLAN G3160): the use owes what they need; which regions of a call its receiver's proof names unproven
    //   (ConformanceConditions' UnprovenRegions; SPEC 15.6.4 step 1): the call proves each proposition again at Final (RequireCallVerdicts). Constraints' ninth (Q-1638): in a selection's view, whether a contradiction is one Type's own, asked in the view's own
    //   scope. Q-1666: a projection's clause and a premise's Contract are read of the list (Supply), so AssociatedTypes and ContractCalls ask once less. ConformanceConditions' fifth (Q-1720, DECISIONS Q72): whether a use's Contract clause holds at the reference that the one conformance states, so that only the relations of its Origins
    //   are left to the body (LeavesPlaces): the use owes them. Dispatch proves nothing again (RequirementWitness' WitnessPath). Contracts' third (Q-1896; SPEC 8.6.2): whether an heir inherits,
    //   under its own conditions, the conformance of which its line speaks (JudgeHeirSpecifications).
    [InlineData("Callers of a conformance's proof", "src/Kimi/Compiler/Binding", @"\bthis\.(?:ResolveConformance|ProveConformance|ProveConstraint|ProveProposition)\(", ConformanceProofSites)]
    // SPEC 8.3.2 (Q-1774): that proof's own evidence is positive alone, and a premise may state `not` beside it. The judge, JudgeConstraintAtom, asks for it,
    // and everyone else asks the judge, ProveConstraint, which looks both up.
    [InlineData("Callers of the evidence for a conformance", "src/Kimi/Compiler/Binding", @"\bthis\.ProveConformance\(", "Binding.Constraints.cs=1")]
    // PLAN G2646 (SPEC 8.6.1, 9.7.1; Binding.BoundContractReference): a question about a conformance names a reference. The compiler's own questions
    // by declaration, with any arguments: a key that the index selects by afterwards (4.7.1), an operator's operand (13.3.4), a projection's
    // rivals, each then matched by its reference (8.9.1, 8.5.1), and a loop's witness. A written Contract asks none.
    // DECISIONS R7-M659 (Q-1572): at the key of an instance one reference may name several conformances, whose paths WitnessPath reads all, each
    // matched by its reference too: RequirementWitness 0 -> 1.
    // PLAN G2658 (SPEC 8.6.1, 8.9.2): so may several at any Type, and SelectConformance gives one of them. Who reads their paths walks them all, each matched by its reference: the
    // proof and what it leaves open (ConditionalConformances 0 -> 2), the ways of evidence (ConformanceConditions' WaysTo, 0 -> 1), an index (RequirementWitness' ConformancePathAt, 1 -> 2).
    [InlineData("Questions by a Contract's declaration", "src/Kimi/Compiler/Binding", @"\bnew ConformancesTo\(|\b(?:OnlyConformanceTo|PremiseRefinesDeclaration|RefinesDeclaration)\((?!BoundType |BindingSymbol )", "Binding.ArithmeticOperators.cs=1;Binding.AssociatedTypes.Specification.cs=1;Binding.AssociatedTypes.cs=1;Binding.ConditionalConformances.cs=2;Binding.ConformanceConditions.cs=1;Binding.ContractSolver.Rows.cs=1;Binding.Contracts.cs=2;Binding.Diagnostics.cs=1;Binding.Indexers.cs=4;Binding.RequirementWitness.cs=2;Binding.Sequences.cs=2")]
    // The readers of a declaration's reference in its Contract's terms, whose Self is that Contract's: the keys of a table (a bound reference's
    // shape, an inherited conformance's, its witnesses' and associated Types'). A reference that is asked, or put in a projection, is
    // ReferenceAt's, at the conforming Type; a further reader here fails until it is read as a key's.
    [InlineData("Keys in their Contract's terms", "src/Kimi/Compiler/Binding", @"\bthis\.(?:SubstituteRequirementContract|IdentityContractUnder)\(", "Binding.AssociatedInference.Demand.cs=1;Binding.AssociatedTypes.cs=1;Binding.BoundContracts.cs=4;Binding.EffectDeclarations.cs=1;Binding.InheritedConformances.cs=3")]
    // PLAN G2646: the two rows above do not see whose terms a question's reference is in, and a miss that records nothing accepts an invalid
    // program: an inline cycle (AddInlinePart), an Origin condition not owed (AddEvidenceRows), an ambiguity not told (AlsoAssociated), a
    // relation that a record lacks (Retention's HasEvidence and AssumeEvidence). Two rows more list where such a reference is taken.
    // A member's container by its declaration: each site reads its name, its access domain, its slots, its own Self or a virtual slot's key,
    // or a library row (BuiltinTargets, FixedArrays, RequirementWitness, and AssociatedTypes.Specification, whose site is the key of
    // ConformancesTo too). It is no question's reference: AddInlinePart asked `T is P<E>`
    // for `T is P<i32>` with it. EffectDeclarations' stands for a requirement whose call recorded no reference, which then has no bound.
    [InlineData("A member's container by its declaration", "src/Kimi/Compiler/Binding", @"\bHirTables\.Symbol\((?:HirTables\.Symbol\([\w.!]+\)!?|[\w.!]+)\.Scope\.Owner\)", "AdtDef.cs=1;Binding.Access.cs=3;Binding.AssociatedTypes.Specification.cs=1;Binding.BuiltinTargets.cs=1;Binding.ConditionalMembers.cs=2;Binding.DiagnosticTypes.cs=1;Binding.Documentation.cs=1;Binding.EffectDeclarations.cs=1;Binding.ExecutableBodies.cs=1;Binding.FixedArrays.cs=1;Binding.FunctionItems.cs=2;Binding.FunctionReferences.cs=2;Binding.Functions.cs=1;Binding.Origins.Schemas.cs=1;Binding.Problems.Candidates.cs=1;Binding.Properties.cs=5;Binding.Qualification.cs=1;Binding.RequirementWitness.cs=1;Binding.Types.cs=1;Binding.VirtualOverrides.cs=1;TyCtxt.Effects.cs=1;VTableDef.cs=1")]
    // A Contract in a proposition, other than a library one: each is a written reference, a premise's or a supply's at its subject, the
    // search's or the projection's at the receiver (ReferenceAt), or the one its caller was asked with. Q-1666: who asks what the premises supply names the
    // proposition (Supply), where a row's reader named the Contract alone (Capabilities 3 -> 6, ConformanceConditions, ContractSolver, Contracts, Sequences). PLAN G3899: a clause's or a parent's name asks
    // which of its candidates stand without it (KeepStanding), which reads a parent's at the Contract's Self (AssociatedTypes 3 -> 4).
    // Contracts' second (Q-1896): an inherited path's own, asked of the heir (JudgeHeirSpecifications).
    [InlineData("A Contract in a proposition", "src/Kimi/Compiler/Binding", PropositionContract, PropositionContractSites)]
    // R9-M37 (R9 G1733 (S)-op-1, op-2; R7-M214): the argument binder reads a call's positions only through PartAt and PartCount
    // (Binding.ArgumentParts.cs), so a prepared position is a part on every binder path; ArgumentNodes is read elsewhere in Binding only
    // by a call's creators and by readers that see written calls (design-op1.md P2.2.1, group C).
    [InlineData("Reads of a call's argument nodes outside PartAt", "src/Kimi/Compiler/Binding", @"\bArgumentNodes\b", "Binding.Abort.cs=2;Binding.ArgumentParts.cs=6;Binding.Attributes.cs=2;Binding.ConstraintValidation.cs=2;Binding.Hir.Adjust.cs=2;Binding.Indexers.cs=1;Binding.Interpolation.cs=9;Binding.Lints.cs=3;Binding.ObjectCreation.cs=1;Binding.PositionWarnings.cs=2;Binding.PropertyCalls.cs=4;Binding.Ranges.cs=4;Binding.SelectedRequirements.cs=2;Binding.ValueCalls.cs=2;ExpansionPlan.cs=1;KimiLibrary.cs=2;TestDefinition.cs=1")]
    // PLAN G1623 (DECISIONS R5-M169): FileFailures (Misc, which Build, the commands and Testing read) owns a file operation's output
    // failure and sharing failure, so no other file restates either. The other two-type filters are input reads that keep their own
    // kinds: a source read the front end establishes (CheckInputSource.ReadSourceOrFailure; DECISIONS R9-M12, R9-M33) and
    // DependencyLock.Read. The row counts only the contiguous spelling, so review reads the other spellings: the reversed order, an
    // || form, two typed catches and a copy followed by "or X".
    [InlineData("The file-failure predicates' one spelling", "src/Kimi", @"\bIOException or UnauthorizedAccessException\b(?! or\b)|HResult & 0x[Ff]{4}\) is 32 or 33", "Checking/CheckInputSource.cs=1;Misc/FileFailures.cs=2;SolutionAndProject/DependencyLock.cs=1")]
    // SPEC 23.2.1: a check reads through the source that it is given, and the disk is asked for an input's state where one execution begins
    // alone: a command's ObservedInputs, one a command, and in Kimi.Csp the watch's re-validation and first reads and a Session's taking, beside an editor or not (EditorInputs). A further
    // site is a second observation of an input; the writer's is none: it compares the file that it took away, and tells what stands after a move that failed. The second row counts the host's own reads: DiskReader's, and those of what is no input of a check, the
    // selection (Solution), the walk for the projects below a folder (ProjectsBelow, whose project files are no input of the check it accompanies), the lock that restore writes (DependencyLock), the lock of a project's pipe (Pipes), the logs of a run's cases (RanCase) and artifacts (Build, Testing, Execution). A further site is a read past the supplier.
    [InlineData("The disk's observations", "src/Kimi", @"\bDiskReader\.(?:Read(?:Shared)?|Open)\b", "Checking/DiskWriter.cs=2;Csp/CheckInputs.cs=2;Csp/EditorInputs.cs=3;Csp/ProjectsBelow.cs=1;Csp/Session.cs=2;Csp/WorkspaceCheck.cs=3;Unit/Command/BuildCommand.cs=1;Unit/Command/CheckCommand.cs=1;Unit/Command/CheckJsonOutput.cs=1;Unit/Command/EmitCommand.cs=1;Unit/Command/RestoreCommand.cs=1;Unit/Command/RunCommand.cs=1;Unit/Command/TestCommand.cs=1")]
    [InlineData("The host's reads", "src/Kimi", @"\bFile\.(?:Read|Open)\w*\(|\bnew FileStream\([^;]*\bFileAccess\.Read\b|\bDirectory(?:Info\(\w+\))?\.(?:Get|Enumerate)(?:Files|Directories|FileSystemEntries|FileSystemInfos)\(", "Build/ArtifactFiles.cs=1;Build/NativeToolchain.Build.cs=6;Build/NativeToolchain.cs=1;Checking/DiskReader.cs=3;Checking/DiskWriter.cs=1;Csp/OutputPart.cs=1;Csp/ProjectsBelow.cs=2;Csp/RanCase.cs=1;Execution/ExecutionHost.cs=1;Execution/PreparedProgram.cs=3;Execution/ServerFolder.cs=3;Pipes/ProjectPipe.cs=1;SolutionAndProject/DependencyLock.cs=2;SolutionAndProject/Solution.cs=2;Testing/TestCatalog.cs=1;Testing/TestResultStore.cs=1;Unit/Command/TestCommand.cs=1")]
    // SPEC 23.4, 23.5: a check writes nothing, and the one who writes a user's source is DiskWriter; the others write artifacts, restore's lock, the files of a test run or of a server (Execution), the lock and the socket of a project's pipe where the system has none of its own (Pipes), and the library's images when a kimi.exe is published (Program).
    [InlineData("The host's writes", "src/Kimi", @"\bFile\.(?:Write|Append|Create|Copy|Move|Replace|Delete|Set)\w*\(|\bFileMode\.(?!Open\b)|\bFileAccess\.(?:Read)?Write\b|\bFileSystemRights\.|\bnew StreamWriter\(|\bFileInfo\([^)]*\)\.\w+\(|\bDirectory(?:Info\(\w+\))?\.(?:Create|Move|Delete|Set)\w*\(", "Build/ArtifactFiles.cs=2;Build/EmissionArtifacts.cs=7;Build/NativeToolchain.Build.cs=9;Build/NativeToolchain.Verification.cs=1;Build/NativeToolchain.cs=5;Checking/DiskWriter.cs=15;Execution/ExecutionHost.cs=1;Execution/ServerFolder.cs=8;Pipes/ProjectPipe.cs=5;SolutionAndProject/DependencyLock.cs=5;Testing/ChildRun.cs=2;Testing/TestCatalog.cs=2;Testing/TestResultStore.cs=4;Testing/TestWorker.cs=2;Unit/Command/TestCommand.cs=9;Unit/Program.cs=1")]
    // A source is written by an apply alone (ApplyPlan.Write), which a check never reaches, and one tool asks for it. Deciding writes nothing: the windows ask what they may offer.
    [InlineData("The writer's one site", "src/Kimi", @"\bnew DiskWriter\(|\bApplyPlan\.Decide\(|\bSession\.Apply\(", "Csp/ApplyPlan.cs=1;Csp/Session.cs=2;Mcp/ApplyAnswer.cs=1;Mcp/ApplyTool.cs=2;Mcp/ClientStates.cs=2")]
    // A server meets another one at a project's pipe alone, which one file makes and finds. The other pipe carries what a child process writes (JobProcess).
    [InlineData("The pipe's one site", "src/Kimi", @"\bNamedPipe\w*Stream\b", "Misc/JobProcess.cs=3;Pipes/ProjectPipe.cs=4")]
    // What a run may tell of the files rests on the count of their readings (ClientStates.Readings), so no tool has a session read or write them past it.
    [InlineData("The client's readings", "src/Kimi/Mcp", @"(?i:session)\.(?:Take|Apply)\(", "ApplyTool.cs=1;ClientStates.cs=1")]
    // DECISIONS BU-88: the proof of a Type's Copy after Binding is the analyses' alone, one question a file; the builder, the validator and the
    // Backend read what a body's nodes Copy (TyCtxt.Copied).
    [InlineData("The analyses' door to the Copy proof", "src/Kimi", @"(?i:types)\.Copies\(", "Compiler/Binding/Binding.ContractFlow.cs=1;Compiler/Mir/Analysis/MirBorrows.Checks.cs=1;Compiler/Mir/Analysis/MirBorrows.Deliveries.cs=1;Compiler/Mir/Analysis/MirBorrows.Reaching.cs=1;Compiler/Mir/Analysis/MirEffects.Solve.cs=1;Compiler/Mir/MirContracts.Formed.cs=1;Compiler/Mir/MirTypes.Destruction.cs=1")]
    // The same plan's §10.3 item 1 (DECISIONS Q41): the marks that outlive R9, one a file, for PLAN G2705, G1589, G2962,
    // G262 and G3360. A unit that removes or adds one edits this row; review checks that the row of PLAN which it names is open.
    [InlineData("Transitional marks", "src", @"\bTransitional(?:Attribute)?\s*\((?!string row)", "Kimi/Compiler/Binding/Binding.LocalRegions.Chains.cs=1;Kimi/Compiler/Binding/Binding.LocalRegions.cs=1;Kimi/Compiler/Binding/Binding.OriginInference.Comparisons.cs=1;Kimi/Compiler/Binding/Binding.Problems.cs=1;Kimi/Compiler/Mir/Analysis/MirBorrows.Solve.cs=1")]
    public void SourcePatternStaysAtItsSites(string rule, string directory, string regex, string sites)
    {
        var expression = new Regex(regex);
        var root = Path.Combine(Repository.Root, directory);
        var actual = SourceFiles(directory, "*.cs")
            .Select(x => (Name: Path.GetRelativePath(root, x).Replace(Path.DirectorySeparatorChar, '/'), Count: expression.Count(File.ReadAllText(x))))
            .Where(static x => x.Count != 0).Select(static x => $"{x.Name}={x.Count}").Order(StringComparer.Ordinal).ToArray();
        Assert.True(sites.Split(';').Order(StringComparer.Ordinal).SequenceEqual(actual), $"{rule}: {string.Join(";", actual)}; the sites are {sites}.");
    }

    // The R7-R9 plan's unit M2 (§5.3): a component moved out of the compiler is read only by its listed readers, so the compiler, check,
    // LSP, Testing and Diagnostics read none of its types. A reader is a file of src/Kimi outside the component's folder that names a
    // type the folder declares, however the name reaches it (a using, a namespace or type alias, a qualified name), that imports the
    // component's namespace, or that declares it. Roslyn reads the tokens, so comments and strings do not count; the component's own
    // files are not readers; build output (bin, obj) is not source. A further reader fails here until its row is reviewed. Not seen,
    // so review reads them (COMPILER_ARCHITECTURE, "Dependency rules"): a type reached without its name (a var over a member's result,
    // reflection); a delegate type the folder declares (the types are its class, struct, record, interface and enum declarations); an
    // attribute class used by its short name ([Foo] for FooAttribute). Build and Documentation declare neither today. The types are the
    // folder's top-level ones (the plan's unit M1): a nested type is named through its containing type, so a nested name that another file
    // spells for its own member (Container, Bracket, Parts) reads nothing.
    [Theory]
    [InlineData("src/Kimi/Build", "Kimi.Build", BuildReaders)]
    [InlineData("src/Kimi/Documentation", "Kimi.Documentation", DocumentationReaders)]
    public void ComponentIsReadOnlyByItsReaders(string folder, string name, string readers)
    {
        var inside = Path.GetRelativePath(Path.Combine(Repository.Root, "src/Kimi"), Path.Combine(Repository.Root, folder)).Replace(Path.DirectorySeparatorChar, '/') + "/";
        var files = KimiFiles();
        var types = files.Where(x => x.Name.StartsWith(inside, StringComparison.Ordinal))
            .SelectMany(static x => CSharpSyntaxTree.ParseText(File.ReadAllText(x.Path)).GetRoot().DescendantNodes().OfType<BaseTypeDeclarationSyntax>())
            .Where(static x => x.Parent is BaseNamespaceDeclarationSyntax or CompilationUnitSyntax)
            .Select(static x => x.Identifier.ValueText).ToHashSet(StringComparer.Ordinal);
        Assert.NotEmpty(types);

        // Only a file that spells a type's name or the namespace's last part can read or declare it.
        var spelled = new Regex(@"\b(?:" + string.Join("|", types.Append(name[(name.LastIndexOf('.') + 1)..]).Select(Regex.Escape)) + @")\b");
        var actual = files.Where(x => !x.Name.StartsWith(inside, StringComparison.Ordinal))
            .Where(x => File.ReadAllText(x.Path) is var text && spelled.IsMatch(text) && Reads(CSharpSyntaxTree.ParseText(text).GetRoot()))
            .Select(static x => x.Name).Order(StringComparer.Ordinal).ToArray();
        Assert.True(
            readers.Split(';').Order(StringComparer.Ordinal).SequenceEqual(actual),
            $"{folder}: {string.Join(";", actual)}; the readers are {readers}.");

        bool Reads(SyntaxNode unit)
            => unit.DescendantTokens().Any(x => x.IsKind(SyntaxKind.IdentifierToken) && types.Contains(x.ValueText)) || Opens(unit, name);
    }

    // Q-1839: a component whose type names other components use too is ruled by its namespace. The windows, the editors' (Kimi.Lsp) and
    // the AI clients' (Kimi.Mcp), are read by their command and its registration alone, so the core that they call (Kimi.Csp) knows no type of them. Kimi.Execution, which starts programs, is read by the one that prepares them, the list of those that run and the tool that asks for them. Kimi.Pipes, at which two servers meet, is read by both their hosts and not by the core. A reader is a file of
    // src/Kimi outside the namespace's folder that imports or declares the namespace (Opens) or writes a name qualified through it, in full
    // or from Kimi on (Kimi.Lsp.X, Lsp.X). Roslyn reads the syntax, so comments and strings do not count.
    [Theory]
    [InlineData("Kimi.Lsp", "Unit/Command/CspCommand.cs;Unit/CommandUnit.cs")]
    [InlineData("Kimi.Mcp", "Unit/Command/CspCommand.cs")]
    [InlineData("Kimi.Execution", "Csp/Executions.cs;Csp/Session.cs;Mcp/McpProtocol.cs;Mcp/RunAnswer.cs;Mcp/RunArguments.cs;Mcp/RunTool.cs")]
    [InlineData("Kimi.Pipes", "Lsp/LspServer.cs;Mcp/ApplyTool.cs;Mcp/ClientStates.cs;Mcp/EditorView.cs")]
    public void ANamespaceIsReadOnlyByItsReaders(string name, string readers)
    {
        var last = name["Kimi.".Length..];
        var actual = KimiFiles().Where(x => !x.Name.StartsWith(last.Replace('.', '/') + "/", StringComparison.Ordinal))
            .Where(x => File.ReadAllText(x.Path) is var text && text.Contains(last, StringComparison.Ordinal) && Reads(CSharpSyntaxTree.ParseText(text).GetRoot(), name))
            .Select(static x => x.Name).Order(StringComparer.Ordinal).ToArray();
        Assert.True(
            readers.Split(';').Order(StringComparer.Ordinal).SequenceEqual(actual),
            $"{name}: {string.Join(";", actual)}; the readers are {readers}.");
    }

    // The other direction (Q-1839): a window asks the core and reads no part of the compiler itself, neither its namespace nor the Types by which a
    // check is run. A file of src/Kimi/Lsp or src/Kimi/Mcp reads one where Reads says so or where it writes the last part of the name alone or at the
    // beginning of another (Project, Project.Load), so DocumentRole.Project and a member of the window's own that is named Project are none. Not seen, so review
    // reads them: a member whose Type is the compiler's, reached without that name (HoverDocument.Source, HoverDocumentation.Source and
    // HoverInfo.Copy, until the projection goes in stage 3b).
    [Theory]
    [InlineData("Kimi.Compiler")]
    [InlineData("Kimi.Kimigayo")]
    [InlineData("Kimi.Project")]
    [InlineData("Kimi.Checking.CheckService")]
    public void NoWindowReadsTheCompiler(string name)
    {
        var last = name[(name.LastIndexOf('.') + 1)..];
        var actual = KimiFiles().Where(static x => x.Name.StartsWith("Lsp/", StringComparison.Ordinal) || x.Name.StartsWith("Mcp/", StringComparison.Ordinal))
            .Where(x => CSharpSyntaxTree.ParseText(File.ReadAllText(x.Path)).GetRoot() is var unit && (Reads(unit, name) ||
                unit.DescendantTokens().Any(y => y.IsKind(SyntaxKind.IdentifierToken) && y.ValueText == last && !y.GetPreviousToken().IsKind(SyntaxKind.DotToken) && !NamesAMember(y))))
            .Select(static x => x.Name).ToArray();
        Assert.True(actual.Length == 0, $"{name}: read by {string.Join(";", actual)}.");

        // Where a member is declared or set, not a Type written.
        static bool NamesAMember(SyntaxToken token) => token.Parent is PropertyDeclarationSyntax or ParameterSyntax ||
            (token.Parent is IdentifierNameSyntax { Parent: AssignmentExpressionSyntax { Parent: InitializerExpressionSyntax } assignment } written && assignment.Left == written);
    }

    // R7-N1e2-1R (the owner's O-111 (a)): a written Type name is evaluated only by name resolution's own file (ResolvePath) and named
    // exceptions, each publishing nothing: BaseLayers' DirectBase and Aliases' AliasTarget, each found by its names (R7-M759), Types'
    // IndirectBase (what a refused base clause's component names, for its record alone: its Contract and its left),
    // Qualification's repair probe of a Container's own name, RequiredDeclarations' question whether the conforming Type finds a requirement's
    // Name (Q-1974: a text to write, no use), Constraints' Container question and Calls' question whether a length
    // argument's spelling also names a Type (questions about another reading, not the use's lookup), Lengths' question whether a static's
    // initializer is written in a constant's forms (MayBeConstant, SPEC 4.2: before the initializer is bound; its own binding looks the names
    // up; the owner's O-1164 (A)), and Types' semantics parameter name (a first lookup). A use is looked up only through NamePath, at the
    // census's sites: its first call resolves and publishes the use, every later one reads it in the same row (HirTables.Lookups). A further
    // site fails here until its row is reviewed. Roslyn reads the invocations on any receiver, so comments and strings do not count.
    [Theory]
    [InlineData("Evaluations of a written name", NameEvaluations, NameEvaluationSites)]
    [InlineData("Lookups of a Type-name use", UseLookups, UseLookupSites)]
    public void LookupEntriesStayAtTheirSites(string rule, string entries, string sites)
    {
        var names = entries.Split('|');
        var actual = SourceFiles("src/Kimi/Compiler/Binding", "*.cs")
            .Select(x => (Name: Path.GetFileName(x), Count: CSharpSyntaxTree.ParseText(File.ReadAllText(x)).GetRoot().DescendantNodes()
                .OfType<InvocationExpressionSyntax>().Count(i => CalledName(i.Expression) is { } name && names.Contains(name))))
            .Where(static x => x.Count != 0).Select(static x => $"{x.Name}={x.Count}").Order(StringComparer.Ordinal).ToArray();
        Assert.True(sites.Split(';').Order(StringComparer.Ordinal).SequenceEqual(actual), $"{rule}: {string.Join(";", actual)}; the sites are {sites}.");
    }

    // R9-F4 (the owner's O-98, O-99, O-100 and O-106, (a)): TokenHelper's spelling table is the one statement of an F.3 keyword, so no
    // other Lexing or Parsing literal starts with one, alone or after '#' (SPEC F.11 writes "#" "if" and "#" "switch" with the keyword
    // tokens). Roslyn reads every literal token, those in interpolation holes included: string, UTF-8 string, char, raw string and the
    // text parts of interpolated strings, each by its value. The spellings come from the table itself (TokenKind.ToText over the keyword
    // kinds). A '$' name inside the quotes does not start with a spelling: after '$', F.3 matches a Composition Root operation name by
    // spelling ($require, $expect), and $try.value and $try.error are synthesized names. Each allowed site is a file, its member and the
    // literal, with the reason SPEC fixes its text. Bounded: the two folders only.
    [Fact]
    public void KeywordSpellingsStayInTheTable()
    {
        string[] sites =
        [
            // '_' as a Name character (SPEC 2.5), not the keyword.
            "Lexing/Tokenizer.cs|ScanAsciiIdentifierLength|'_'",

            // The destructor's Name (SPEC 16.2.1).
            "Parsing/Koto/Declarations/DeclarationContainers/DeclarationContainerKoto.cs|TryParsePropertyOrFunction|\"drop\"",

            // A constructor's Name (SPEC 6.3).
            "Parsing/Koto/Declarations/FunctionKoto.cs|FunctionKoto|\"init\"",
            "Parsing/Parser.Functions.cs|TryParseFunctionName|\"init\"",

            // The discard Name (SPEC 14.8.1).
            "Parsing/Parser.ControlFlow.cs|ParseForSlot|\"_\"",
            "Parsing/Parser.Syntax.cs|ParsePattern|\"_\"",

            // The Origin names static and _ (SPEC 15.2.1, 15.2.3).
            "Parsing/Parser.Origins.cs|ParseOriginEntry|\"_\"",
            "Parsing/Parser.Origins.cs|WritesName|\"static\"",
        ];
        SyntaxKind[] literals =
        [
            SyntaxKind.StringLiteralToken, SyntaxKind.Utf8StringLiteralToken, SyntaxKind.CharacterLiteralToken,
            SyntaxKind.SingleLineRawStringLiteralToken, SyntaxKind.MultiLineRawStringLiteralToken, SyntaxKind.Utf8SingleLineRawStringLiteralToken,
            SyntaxKind.Utf8MultiLineRawStringLiteralToken, SyntaxKind.InterpolatedStringTextToken,
        ];
        var spellings = Enumerable.Range(1, (int)TokenKind.Identifier - 1).Select(static x => ((TokenKind)x).ToText()).Where(static x => x.Length > 0);
        var spelling = new Regex(@"^\s*#?(?:" + string.Join("|", spellings.OrderByDescending(static x => x.Length).Select(Regex.Escape)) + @")(?!\w)");
        var root = Path.Combine(Repository.Root, "src/Kimi/Compiler");
        var actual = SourceFiles("src/Kimi/Compiler/Lexing", "*.cs").Concat(SourceFiles("src/Kimi/Compiler/Parsing", "*.cs"))
            .Where(static x => Path.GetFileName(x) != "TokenHelper.cs")
            .SelectMany(file => CSharpSyntaxTree.ParseText(File.ReadAllText(file), new CSharpParseOptions(LanguageVersion.Preview)).GetRoot()
                .DescendantTokens().Where(x => literals.Contains(x.Kind()) && spelling.IsMatch(x.ValueText))
                .Select(x => $"{Path.GetRelativePath(root, file).Replace(Path.DirectorySeparatorChar, '/')}|{Member(x)}|" +
                    (x.IsKind(SyntaxKind.CharacterLiteralToken) ? $"'{x.ValueText}'" : $"\"{x.ValueText}\"")))
            .Order(StringComparer.Ordinal).ToArray();
        Assert.True(sites.Order(StringComparer.Ordinal).SequenceEqual(actual), $"Keyword spellings outside the table: {string.Join("; ", actual)}.");

        // The nearest named declaration around a token: its method, constructor, property, field or type.
        static string Member(SyntaxToken token) => token.Parent!.AncestorsAndSelf().Select(static x => x switch
        {
            MethodDeclarationSyntax method => method.Identifier.Text,
            ConstructorDeclarationSyntax constructor => constructor.Identifier.Text,
            PropertyDeclarationSyntax property => property.Identifier.Text,
            FieldDeclarationSyntax field => field.Declaration.Variables[0].Identifier.Text,
            BaseTypeDeclarationSyntax type => type.Identifier.Text,
            _ => null,
        }).FirstOrDefault(static x => x is not null) ?? string.Empty;
    }

    // PLAN G609 (RP6): the compiler reads a published list by index and a node's children through the one walk (Koto.VisitChildren), so a
    // warm rebind allocates nothing: `foreach` over an interface calls its GetEnumerator, which boxes a List<T>'s enumerator or allocates
    // an array's whenever the list is nonempty. The compiler's IL calls an interface's GetEnumerator only at these cold sites (parsing and
    // printing syntax, adding sources, dumping MIR), counted by top-level type and method, a lambda's, local function's or state machine's
    // in its declaring method's; every other Kimi.Compiler method calls none (52dc76fd1's site was Compilation's pipeline, not Binding).
    // Not seen: an enumeration a library method makes for the compiler (LINQ over an interface, AddRange, string.Join or a constructor
    // over an IEnumerable<T>); review reads those.
    [Theory]
    [InlineData("Kimi.Compiler", InterfaceEnumerationSites)]
    public void InterfaceEnumerationsStayAtTheirSites(string prefix, string sites)
    {
        var actual = typeof(Kimi.Compiler.Compilation).Assembly.GetTypes().Where(x => x.Namespace?.StartsWith(prefix, StringComparison.Ordinal) == true)
            .SelectMany(MethodCalls).Where(static x => x.Called is { Name: "GetEnumerator", DeclaringType.IsInterface: true }).Select(static x => x.Site)
            .GroupBy(static x => x, StringComparer.Ordinal).Select(static x => $"{x.Key}={x.Count()}")
            .Order(StringComparer.Ordinal).ToArray();
        Assert.True(sites.Split(';').Order(StringComparer.Ordinal).SequenceEqual(actual), $"Interface enumerations: {string.Join(";", actual)}; the sites are {sites}.");
    }

    // R7-N5, PLAN G949 S1-N5 and G1314 (DECISIONS BU-220; COMPILER_ARCHITECTURE's Syntax identity): a node-keyed table outside Syntax is a
    // field of a keyed collection (a dictionary, a set or a weak table) whose key's equality reaches a node: a Koto type or an interface
    // one implements, object, or a Kimi type, value tuple or Nullable that is a value type or has its own Equals, one of whose fields
    // reaches one (ShapePair, BindingObligation). Read from the compiled fields, so a named key type hides no node; a field of
    // a constructed Kimi generic type is read through its fields. A class with reference equality (BindingSymbol, BoundType) is its own
    // identity and a SourceRef key a node's value identity, no node; a BCL struct's internals never count. Not seen: a node in a BCL key's
    // generic arguments (KeyValuePair, Tuple) or a node-keyed collection held as a value or an element; review reads those. Counted by
    // top-level type (NodeKeyedTableSites); each batch lowers its type's count, and R7-N5's exit, Binding's types at 0, was reached by R7-E4 E4e.
    [Theory]
    [InlineData("Kimi", NodeKeyedTableSites)]
    public void NodeKeyedTablesStayAtTheirSites(string prefix, string sites)
    {
        const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        const BindingFlags Fields = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        var assembly = typeof(Kimi.Compiler.Compilation).Assembly;
        var types = assembly.GetTypes();
        var nodes = types.Where(static x => typeof(Kimi.Compiler.Parsing.Koto).IsAssignableFrom(x)).SelectMany(static x => x.GetInterfaces().Append(x)).ToHashSet();
        var actual = types
            .Where(x => x.Namespace?.StartsWith(prefix, StringComparison.Ordinal) == true && x.Namespace?.StartsWith("Kimi.Compiler.Parsing", StringComparison.Ordinal) != true && !x.Name.StartsWith('<'))
            .SelectMany(x => x.GetFields(Declared).Where(f => HoldsNodeKeys(f.FieldType, 0)).Select(_ => TopLevel(x).Name))
            .GroupBy(static x => x, StringComparer.Ordinal).Select(static x => $"{x.Key}={x.Count()}").Order(StringComparer.Ordinal).ToArray();
        Assert.True(sites.Split(';').Order(StringComparer.Ordinal).SequenceEqual(actual), $"Node-keyed tables: {string.Join(";", actual)}; the sites are {sites}.");

        static Type TopLevel(Type type) => type.DeclaringType is { } outer ? TopLevel(outer) : type;

        // A keyed collection whose key reaches a node, or a constructed Kimi generic type holding one (two levels: TypeMemo, StampedColumn).
        bool HoldsNodeKeys(Type type, int depth)
            => KeyOf(type) is { } key ? ReachesNode(key, [])
                : depth < 2 && type.IsConstructedGenericType && type.Assembly == assembly && type.GetFields(Fields).Any(x => HoldsNodeKeys(x.FieldType, depth + 1));

        static Type? KeyOf(Type type)
            => !type.IsConstructedGenericType ? null
                : type.GetGenericTypeDefinition() == typeof(System.Runtime.CompilerServices.ConditionalWeakTable<,>) ? type.GetGenericArguments()[0]
                : type.GetInterfaces().Append(type).FirstOrDefault(static x => x.IsConstructedGenericType && KeyedInterfaces.Contains(x.GetGenericTypeDefinition()))?.GetGenericArguments()[0];

        bool ReachesNode(Type key, HashSet<Type> seen)
            => key == typeof(object) || nodes.Contains(key) ||
                (!key.IsGenericParameter && !key.IsPrimitive && !key.IsEnum &&
                    (key.Assembly == assembly || key.FullName?.StartsWith("System.ValueTuple", StringComparison.Ordinal) == true || Nullable.GetUnderlyingType(key) is not null) &&
                    (key.IsValueType || key.GetMethod("Equals", [typeof(object)])?.DeclaringType != typeof(object)) && seen.Add(key) &&
                    key.GetFields(Fields).Any(x => ReachesNode(x.FieldType, seen)));
    }

    // A name that only its owner's folders of src/Kimi may spell: NodeColumns holds Binding's private node families, read and written only
    // through each family's accessor (DECISIONS BU-220); UnwrapParentheses is Syntax's and Binding's (COMPILER_ARCHITECTURE, R7).
    [Theory]
    [InlineData("NodeColumns", "Compiler/Binding")]
    [InlineData("UnwrapParentheses", "Compiler/Binding;Compiler/Parsing")]
    public void ANameStaysInItsFolders(string name, string folders)
    {
        var inside = folders.Split(';').Select(static x => Path.Combine(Repository.Root, "src", "Kimi", x.Replace('/', Path.DirectorySeparatorChar)) + Path.DirectorySeparatorChar).ToArray();
        var word = new Regex($@"\b{name}\b");
        Assert.DoesNotContain(SourceFiles("src", "*.cs"), x => !inside.Any(y => x.StartsWith(y, StringComparison.OrdinalIgnoreCase)) && word.IsMatch(File.ReadAllText(x)));
    }

    // PLAN G949 S1-b2 (d11; DECISIONS BU-220): every Type carries the dense id its maker gave it, so only TyCtxt, which numbers each Type it
    // makes (Intern, Parameter), and BoundType, whose statics hold one fixed list of ids (its type initializer, CreatePrimitives and
    // CreateWrappingScalars), construct one, each site as many times as listed (the type initializer's four: Unit, Never, Boolean, Range),
    // so a construction added inside an allowed method fails too. Read from the IL, where a target-typed `new(...)` is a constructor
    // call like any other.
    [Fact]
    public void OnlyTyCtxtAndBoundTypeConstructTypes()
    {
        var sites = typeof(Kimi.Compiler.Compilation).Assembly.GetTypes().SelectMany(MethodCalls)
            .Where(static x => x.Called is ConstructorInfo && x.Called.DeclaringType == typeof(Kimi.Compiler.BoundType))
            .GroupBy(static x => x.Site, StringComparer.Ordinal).Select(static x => $"{x.Key}={x.Count()}").Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(
            new[] { "BoundType..cctor=4", "BoundType.CreatePrimitives=1", "BoundType.CreateWrappingScalars=1", "TyCtxt.Intern=1", "TyCtxt.Parameter=1" }, sites);
    }

    // R7-C2a, Q-1666, Q-1854: the look-up of a subject's rows calls no judgment (Binding.ContractSolver.cs's contract) but the one question what a pair layer is, which the
    // table asks (IdentityClasses.Target, below ProjectionMembers, OneClass and ClassKey) while neither the entry nor the rows are open (AddRows). Its members call exactly
    // the names listed here, none of which proves, resolves a binding, normalizes or requests a capability (ProveConformance, ProveConstraint,
    // ResolveAssociated, NormalizeProof*, ClassForm, RequestCapability). A new callee is read for judgments before it joins the list. FirstRows,
    // Supply and the indexes are the request boundary (Binding.ContractSolver.Rows.cs), not the look-up. A fact is confirmed at its key by FactAt
    // (Binding.AssociatedOrigins.cs) or by the classes (SameClass: OneClass, which reads the table's classes); the key reads the class keys (SubjectKey; ClassKey and
    // CongruentKey, which read the built table, KeyOf and Representative, and intern, Rebuild). Q-1768: a Function Type's form over a binder of its shape (Spelled) is a member too: it looks the binder up (SignatureBinder), restates
    // the per-call Origins (RestatedSignature) and interns (Intern). R7-Y4 e, k15: a clause's bound constraint and a node's symbol are read through their
    // row accessors (HirTables.Constraint, HirTables.Symbol), which judge nothing.
    [Fact]
    public void TheLookUpOfRowsCallsNoJudgment()
    {
        string[] walk =
        [
            "AddRows", "FindFacts", "AddFactRow", "AddPremiseRow", "AddSpellings", "AvailableContractPremise", "AvailableConstraintFact", "StandingPremise", "SameClass", "SubjectKey", "ClassKey", "CongruentKey", "Spelled", "RowAtom",
        ];
        string[] allowed =
        [
            "Add", "AddFactRow", "AddPremiseRow", "AddSpellings", "Applied", "AsSpan", "AvailableConstraintFact", "AvailableContractPremise", "ChecksOwnSite", "ClassKey", "Clear",
            "Combine", "CongruentKey", "Contains", "Erase", "FactAt", "FindFacts", "FirstRow", "GetValueOrDefault", "GetValueRefOrAddDefault", "Holds", "IndexOf", "Intern", "InvalidDeclarationContext", "IsContractSelf",
            "IsFailed", "KeyOf", "Meet", "NextRow", "OneClass", "Over", "ProjectionMembers", "ReadSourceState", "Rebuild", "ReferenceEquals", "RefusedSupply", "RemoveRange", "RentTypes", "Representative",
            "RestatedSignature", "Return", "RowAtom", "SameClass", "SetKey", "SignatureBinder", "Spelled", "StandingPremise", "SubjectKey", "Symbol", "UnresolvedTypeDeclarationContext", "WalkAvailable",
        ];
        var members = new[] { "Binding.ContractSolver.cs", "Binding.TypeIdentity.Keys.cs" }
            .Select(static x => File.ReadAllText(Path.Combine(Repository.Root, "src/Kimi/Compiler/Binding", x)))
            .SelectMany(static source => CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Preview), cancellationToken: TestContext.Current.CancellationToken).GetRoot(TestContext.Current.CancellationToken).DescendantNodes())
            .Where(x => (x is MethodDeclarationSyntax method && walk.Contains(method.Identifier.Text)) || (x is StructDeclarationSyntax type && walk.Contains(type.Identifier.Text))).ToArray();
        Assert.Equal(walk.Length, members.Length);
        var calls = members.SelectMany(static x => x.DescendantNodes().OfType<InvocationExpressionSyntax>()).ToArray();
        var actual = calls.Select(static x => CalledName(x.Expression)).Distinct().Order(StringComparer.Ordinal).ToArray();
        Assert.True(allowed.SequenceEqual<string?>(actual), $"The look-up of rows calls: {string.Join(", ", actual)}.");
    }

    // G668-R c5 (DECISIONS R7-M130; the owner's O-555 (a), 2026-11-28): Mir, and since R9-X1a the folders R9 moved (Build,
    // Documentation), and Execution keep COMPILER_ARCHITECTURE's code rules at zero findings with no baseline, a subset of the rules the analyzer CR-R1
    // removed checked (KR2001, KR2002, KR2004, KR2005, KR2007, KR2008, KR2010, KR3002 and KR3003), read by Roslyn from the syntax alone
    // (CodeRuleFindings), so comments and strings do not count. Each finding is `File:line rule`. Not seen, so review reads them: an
    // attribute's argument and every other area.
    [Theory]
    [InlineData("src/Kimi/Compiler/Mir")]
    [InlineData("src/Kimi/Build")]
    [InlineData("src/Kimi/Documentation")]
    [InlineData("src/Kimi/Execution")]
    public void FolderKeepsTheCodeRules(string folder)
    {
        var root = Path.Combine(Repository.Root, folder);
        var options = new CSharpParseOptions(LanguageVersion.Preview);
        var findings = SourceFiles(folder, "*.cs")
            .SelectMany(file => CodeRuleFindings(CSharpSyntaxTree.ParseText(File.ReadAllText(file), options, cancellationToken: TestContext.Current.CancellationToken).GetRoot(TestContext.Current.CancellationToken))
                .Select(x => $"{Path.GetRelativePath(root, file).Replace(Path.DirectorySeparatorChar, '/')}:{x}"))
            .Order(StringComparer.Ordinal).ToArray();
        Assert.True(findings.Length == 0, $"{folder}'s code rules: {string.Join("; ", findings)}.");
    }

    // R7-C3 C3c (RP6; DECISIONS R7-M24, R7-M63; the Front's C3 design §3 and §7 item 2): SPEC 8.2.3's identity of two Types in a view
    // is the judge's (Binding.TypeIdentity: IdentityProven, IdentityRefuted, and ClassForm at the intakes of the judgments over
    // identical Types). Types are interned, so every other comparison of two Types is an equality as written, which answers SPEC's
    // question only where its reason holds. Each comparison outside the judge's files stays at its site under one reason
    // (TypeComparisonReasons); a further site fails here until its row is reviewed. Read by the semantic model: `==`, `!=`,
    // ReferenceEquals and Equals whose two operands are Types (a null literal is none), SameCompleteType, and a library search of Types
    // for a Type (Contains, IndexOf, LastIndexOf, SequenceEqual, Remove), each counted at its file and member (a lambda's or local
    // function's in its declaring member), a conditional access's too (`a?.Equals(b)`, `xs?.Contains(t)`). A candidate the model does
    // not resolve (an error-typed operand, or an Equals, ReferenceEquals or search call without its method) fails here, naming its site.
    // Not seen, so review reads them: a Type as a key (a Dictionary's or HashSet's lookup, a tuple's or record's generated equality), an
    // equality through a comparer or an object-typed operand.
    [Fact]
    public void TypeComparisonsOutsideTheJudgeStayAtTheirSites()
    {
        var rows = TypeComparisonSites.Select(static x => x.Split(' ')).ToArray();
        Assert.All(rows, static x => Assert.True(x.Length == 2 && TypeComparisonReasons.Contains(x[1]), $"A row names one reason: {string.Join(' ', x)}."));
        var expected = rows.Select(static x => x[0].Split('=')).GroupBy(static x => x[0], StringComparer.Ordinal)
            .Select(static x => $"{x.Key}={x.Sum(static y => int.Parse(y[1], System.Globalization.CultureInfo.InvariantCulture))}").Order(StringComparer.Ordinal).ToArray();
        var sites = TypeComparisons();
        var unresolved = sites.Where(static x => x.Unresolved).Select(static x => x.Site).Distinct().Order(StringComparer.Ordinal).ToArray();
        Assert.True(unresolved.Length == 0, $"Candidate Type comparisons the semantic model does not resolve: {string.Join(";", unresolved)}.");
        var actual = sites.GroupBy(static x => x.Site, StringComparer.Ordinal).Select(static x => $"{x.Key}={x.Count()}").Order(StringComparer.Ordinal).ToArray();
        Assert.True(
            expected.SequenceEqual(actual),
            $"Type comparisons outside the judge: new or changed {string.Join(";", actual.Except(expected))}; the rows say {string.Join(";", expected.Except(actual))}.");
    }

    // The comparisons of two Types in Binding outside the judge's files (Binding.TypeIdentity.cs and its Binding.TypeIdentity.<Concern>.cs),
    // one `File:Member` per comparison, read by Roslyn's semantic model over the compiler's sources; Unresolved marks a candidate the model
    // does not resolve (the source generators' members are absent, so an operand that is one is error-typed).
    private static (string Site, bool Unresolved)[] TypeComparisons()
    {
        var options = new CSharpParseOptions(LanguageVersion.Preview);
        var root = Path.GetFullPath(Path.Combine(Repository.Root, "src", "Kimi"));
        var trees = SourceFiles("src/Kimi", "*.cs").Select(Path.GetFullPath)
            .Where(x => Path.GetRelativePath(root, x).Split(Path.DirectorySeparatorChar)[0] is not ("bin" or "obj"))
            .AsParallel().Select(x => CSharpSyntaxTree.ParseText(File.ReadAllText(x), options, x, cancellationToken: TestContext.Current.CancellationToken))
            .Append(CSharpSyntaxTree.ParseText(
                "global using System; global using System.Collections.Generic; global using System.IO; global using System.Linq; " +
                "global using System.Net.Http; global using System.Threading; global using System.Threading.Tasks;",
                options,
                cancellationToken: TestContext.Current.CancellationToken))
            .ToArray();
        var kimi = typeof(Kimi.Compiler.Compilation).Assembly.Location;
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(x => !string.Equals(x, kimi, StringComparison.OrdinalIgnoreCase)).Select(static x => MetadataReference.CreateFromFile(x));
        var compilation = CSharpCompilation.Create(
            "Kimi", trees, references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true, nullableContextOptions: NullableContextOptions.Enable));
        var type = compilation.GetTypeByMetadataName("Kimi.Compiler.BoundType") ?? throw new InvalidOperationException("No BoundType.");
        var binding = Path.Combine(Repository.Root, "src", "Kimi", "Compiler", "Binding") + Path.DirectorySeparatorChar;
        return trees.Where(x => x.FilePath.StartsWith(binding, StringComparison.OrdinalIgnoreCase) && !Path.GetFileName(x.FilePath).StartsWith("Binding.TypeIdentity.", StringComparison.Ordinal))
            .AsParallel().SelectMany(x => Sites(x, compilation.GetSemanticModel(x))).ToArray();

        IEnumerable<(string Site, bool Unresolved)> Sites(SyntaxTree tree, SemanticModel model)
        {
            foreach (var node in tree.GetRoot(TestContext.Current.CancellationToken).DescendantNodes())
            {
                // Null: a candidate the model does not resolve.
                bool? compares = node switch
                {
                    BinaryExpressionSyntax x when x.IsKind(SyntaxKind.EqualsExpression) || x.IsKind(SyntaxKind.NotEqualsExpression) => Types(x.Left, x.Right),
                    InvocationExpressionSyntax { ArgumentList.Arguments: [var a, var b] } x when Name(x.Expression) is "ReferenceEquals" or "Equals" => Resolved(x, Types(a.Expression, b.Expression)),
                    InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax or MemberBindingExpressionSyntax, ArgumentList.Arguments: [var a] } x when Name(x.Expression) is "Equals" =>
                        Resolved(x, Types(Receiver(x.Expression), a.Expression)),
                    InvocationExpressionSyntax x when Name(x.Expression) is "SameCompleteType" => true,
                    InvocationExpressionSyntax x when Name(x.Expression) is "Contains" or "IndexOf" or "LastIndexOf" or "SequenceEqual" or "Remove" =>
                        model.GetSymbolInfo(x, TestContext.Current.CancellationToken).Symbol is IMethodSymbol method
                            ? !SymbolEqualityComparer.Default.Equals(method.ContainingAssembly, compilation.Assembly) && (method.TypeArguments.Any(Is) || method.ContainingType.TypeArguments.Any(Is) || method.Parameters.Any(p => Is(p.Type)))
                            : null,
                    _ => false,
                };
                if (compares is not false)
                {
                    yield return ($"{Path.GetFileName(tree.FilePath)}:{Member(node)}", compares is null);
                }
            }

            bool? Types(ExpressionSyntax left, ExpressionSyntax right)
            {
                if (left.IsKind(SyntaxKind.NullLiteralExpression) || right.IsKind(SyntaxKind.NullLiteralExpression))
                {
                    return false;
                }

                var leftType = model.GetTypeInfo(left, TestContext.Current.CancellationToken).Type;
                var rightType = model.GetTypeInfo(right, TestContext.Current.CancellationToken).Type;
                return leftType is { TypeKind: TypeKind.Error } || rightType is { TypeKind: TypeKind.Error } ? null : Is(leftType) && Is(rightType);
            }

            bool? Resolved(InvocationExpressionSyntax call, bool? compares) => model.GetSymbolInfo(call, TestContext.Current.CancellationToken).Symbol is null ? null : compares;
        }

        bool Is(ITypeSymbol? candidate) => SymbolEqualityComparer.Default.Equals(candidate, type);

        // A called name, a conditional access's member binding (`a?.Equals(b)`) included.
        static string? Name(ExpressionSyntax called) => called is MemberBindingExpressionSyntax binding ? binding.Name.Identifier.Text : CalledName(called);

        // An instance call's receiver: its member access's, or for a member binding its conditional access's.
        static ExpressionSyntax Receiver(ExpressionSyntax called) => called is MemberAccessExpressionSyntax access ? access.Expression
            : called.Ancestors().OfType<ConditionalAccessExpressionSyntax>().First(x => x.WhenNotNull.Span.Contains(called.Span)).Expression;

        static string Member(SyntaxNode node) => node.Ancestors().FirstOrDefault(static x => x is BaseMethodDeclarationSyntax or BasePropertyDeclarationSyntax or BaseFieldDeclarationSyntax) switch
        {
            MethodDeclarationSyntax x => x.Identifier.Text,
            ConstructorDeclarationSyntax x => x.Identifier.Text,
            PropertyDeclarationSyntax x => x.Identifier.Text,
            OperatorDeclarationSyntax x => "operator " + x.OperatorToken.Text,
            BaseFieldDeclarationSyntax x => x.Declaration.Variables[0].Identifier.Text,
            _ => "this[]",
        };
    }

    // FolderKeepsTheCodeRules' findings in one file, each `line rule` (the analyzer's definitions: draft/Changes/2026-10-11 Code Rules
    // Analyzer.md §4.2-4.3):
    // - params>6, out>1, bool>1, default>2: a method's, constructor's, operator's, local function's, indexer's or delegate's parameters (a
    //   primary constructor's are data, not counted): over 6 (a constructor's count has no limit, CR-R2), over 1 `out`, over 1 by-value
    //   `bool` or `bool?`, over 2 with a default;
    // - literal: an unnamed `true` or `false` argument of a call, a creation or a constructor initializer, once per argument list;
    // - nesting: a body inside more than 4 control statements (if, for, foreach, while, do, switch, try, using, lock; an else-if is its
    //   if's level), at its first such body, once per member, accessor, local function or lambda, each counting from 0; a
    //   CodeRuleException's Limit is the bound in its declaration and those inside it (COMPILER_ARCHITECTURE: the one limit it admits);
    // - chain: 5 or more operands of one `&&`, `||`, pattern `and` or pattern `or` (a parenthesized part is its own chain);
    // - nested conditional: a conditional expression with another in its condition or a branch, once at the outer (a lambda between them
    //   separates them);
    // - deconstruction: one into new locals only (`var (a, b) = ..`, `(var a, var b) = ..`) of a tuple literal with an element that is not
    //   a name, a literal, a negative literal, `this`, `default(T)` or a member access of one.
    private static IEnumerable<string> CodeRuleFindings(SyntaxNode root)
    {
        foreach (var node in root.DescendantNodes())
        {
            if (node is BaseParameterListSyntax { Parent: BaseMethodDeclarationSyntax or LocalFunctionStatementSyntax or IndexerDeclarationSyntax or DelegateDeclarationSyntax } list)
            {
                var parameters = list.Parameters;
                if (parameters.Count > 6 && list.Parent is not ConstructorDeclarationSyntax)
                {
                    yield return $"{Line(list)} params>6";
                }

                if (parameters.Count(static x => x.Modifiers.Any(SyntaxKind.OutKeyword)) > 1)
                {
                    yield return $"{Line(list)} out>1";
                }

                if (parameters.Count(static x => x.Type?.ToString() is "bool" or "bool?" && !x.Modifiers.Any(static m => m.Kind() is SyntaxKind.RefKeyword or SyntaxKind.OutKeyword or SyntaxKind.InKeyword)) > 1)
                {
                    yield return $"{Line(list)} bool>1";
                }

                if (parameters.Count(static x => x.Default is not null) > 2)
                {
                    yield return $"{Line(list)} default>2";
                }
            }
            else if (node is ArgumentListSyntax arguments &&
                arguments.Arguments.FirstOrDefault(static x => x.NameColon is null && x.Expression.Kind() is SyntaxKind.TrueLiteralExpression or SyntaxKind.FalseLiteralExpression) is { } literal)
            {
                yield return $"{Line(literal)} literal";
            }
            else if (node.Kind() is SyntaxKind.LogicalAndExpression or SyntaxKind.LogicalOrExpression or SyntaxKind.AndPattern or SyntaxKind.OrPattern &&
                !node.Parent!.IsKind(node.Kind()) && Operands(node, node.Kind()) >= 5)
            {
                yield return $"{Line(node)} chain";
            }
            else if (node is ConditionalExpressionSyntax &&
                !node.Ancestors().TakeWhile(static x => x is not AnonymousFunctionExpressionSyntax).Any(static x => x is ConditionalExpressionSyntax) &&
                node.DescendantNodes(static x => x is not AnonymousFunctionExpressionSyntax).Any(static x => x is ConditionalExpressionSyntax))
            {
                yield return $"{Line(node)} nested conditional";
            }
            else if (node is AssignmentExpressionSyntax { Right: TupleExpressionSyntax tuple } assignment && NewLocals(assignment.Left) && !tuple.Arguments.All(static x => Simple(x.Expression)))
            {
                yield return $"{Line(node)} deconstruction";
            }
            else if (Unit(node) && Bound(node) is var bound &&
                node.DescendantNodes(x => x == node || !Unit(x)).FirstOrDefault(x => Control(x) && x.Ancestors().TakeWhile(y => y != node).Count(Control) >= bound) is { } deep)
            {
                yield return $"{Line(deep is SwitchStatementSyntax block ? (SyntaxNodeOrToken)block.OpenBraceToken : deep.ChildNodes().OfType<StatementSyntax>().First())} nesting";
            }
        }

        static int Line(SyntaxNodeOrToken at) => at.GetLocation()!.GetLineSpan().StartLinePosition.Line + 1;

        // A chain's operands: a part of another kind, a parenthesized part included, is one.
        static int Operands(SyntaxNode part, SyntaxKind kind) => part.IsKind(kind) ? part.ChildNodes().Sum(x => Operands(x, kind)) : 1;

        // A deconstruction's target of new locals only.
        static bool NewLocals(ExpressionSyntax target)
            => target is DeclarationExpressionSyntax || (target is TupleExpressionSyntax parts && parts.Arguments.All(static x => NewLocals(x.Expression)));

        // KR3003's simple element.
        static bool Simple(ExpressionSyntax element) => element switch
        {
            IdentifierNameSyntax or PredefinedTypeSyntax or LiteralExpressionSyntax or ThisExpressionSyntax or DefaultExpressionSyntax => true,
            PrefixUnaryExpressionSyntax { Operand: LiteralExpressionSyntax } negative => negative.IsKind(SyntaxKind.UnaryMinusExpression),
            MemberAccessExpressionSyntax access => Simple(access.Expression),
            _ => false,
        };

        // A body whose nesting counts from 0.
        static bool Unit(SyntaxNode body) => body is BaseMethodDeclarationSyntax or AccessorDeclarationSyntax or LocalFunctionStatementSyntax or AnonymousFunctionExpressionSyntax;

        // A control statement that adds a level (an else-if is on its if's).
        static bool Control(SyntaxNode statement) => statement is IfStatementSyntax { Parent: not ElseClauseSyntax } or ForStatementSyntax or CommonForEachStatementSyntax or
            WhileStatementSyntax or DoStatementSyntax or SwitchStatementSyntax or TryStatementSyntax or UsingStatementSyntax or LockStatementSyntax;

        // A body's nesting bound: 4, or the Limit of a CodeRuleException on its declaration or one around it.
        static int Bound(SyntaxNode body) => body.AncestorsAndSelf().SelectMany(static x => x.ChildNodes().OfType<AttributeListSyntax>()).SelectMany(static x => x.Attributes)
            .Where(static x => x.Name.ToString() is "CodeRuleException" or "CodeRuleExceptionAttribute").SelectMany(static x => x.ArgumentList?.Arguments ?? default)
            .Where(static x => x.NameEquals?.Name.Identifier.Text == "Limit").Select(static x => int.Parse(x.Expression.ToString(), System.Globalization.CultureInfo.InvariantCulture))
            .DefaultIfEmpty(4).First();
    }

    // Any receiver: a nested visitor calls its Binding by a field (`binding.TypeName`), which a `this.`-only match missed (round 2).
    private static string? CalledName(ExpressionSyntax called) => called switch
    {
        MemberAccessExpressionSyntax member => member.Name.Identifier.Text,
        MemberBindingExpressionSyntax binding => binding.Name.Identifier.Text, // `a?.M()`
        IdentifierNameSyntax name => name.Identifier.Text,
        _ => null,
    };

    // The methods and constructors a type's own method bodies call, construct or load, read from their IL, each with its site
    // `TopLevelType.Method`.
    private static IEnumerable<(string Site, MethodBase Called)> MethodCalls(Type type)
    {
        const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        var top = type;
        while (top.DeclaringType is { } outer)
        {
            top = outer;
        }

        foreach (var method in type.GetMethods(Declared).Concat<MethodBase>(type.GetConstructors(Declared)))
        {
            // A compiler-generated member (<Name>b__0, <Name>g__Local|0) or state machine (<Name>d__0.MoveNext) names its declaring method.
            var name = method.Name.StartsWith('<') ? method.Name : type.Name.StartsWith('<') && !type.Name.StartsWith("<>", StringComparison.Ordinal) ? type.Name : method.Name;
            name = name.StartsWith('<') ? name[1..name.IndexOf('>')] : name;
            var il = method.GetMethodBody()?.GetILAsByteArray() ?? [];
            for (var i = 0; i < il.Length;)
            {
                var code = OpCodesByValue[il[i] == 0xFE ? (short)(0xFE00 | il[i + 1]) : il[i]];
                i += code.Size;
                if (code.OperandType == OperandType.InlineMethod && type.Module.ResolveMethod(
                    BitConverter.ToInt32(il, i), type.IsGenericType ? type.GetGenericArguments() : null, method.IsGenericMethod ? method.GetGenericArguments() : null)
                    is { } called)
                {
                    yield return ($"{top.Name}.{name}", called);
                }

                i += code.OperandType switch
                {
                    OperandType.InlineNone => 0,
                    OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                    OperandType.InlineVar => 2,
                    OperandType.InlineI8 or OperandType.InlineR => 8,
                    OperandType.InlineSwitch => 4 + (4 * BitConverter.ToInt32(il, i)),
                    _ => 4,
                };
            }
        }
    }

    // Whether a file imports or declares a name, or writes a name qualified through it, in full or from Kimi on.
    private static bool Reads(SyntaxNode unit, string name)
    {
        var last = name["Kimi.".Length..];
        return Opens(unit, name) || Opens(unit, last) ||
            unit.DescendantNodes().Any(x => x is QualifiedNameSyntax or MemberAccessExpressionSyntax && x.ToString() is var written && (Within(written, name) || Within(written, last)));
    }

    // Whether a file imports a namespace, or a part of it, or declares it.
    private static bool Opens(SyntaxNode unit, string name)
        => unit.DescendantNodes().OfType<UsingDirectiveSyntax>().Any(x => Within(x.NamespaceOrType.ToString(), name)) ||
            unit.DescendantNodes().OfType<BaseNamespaceDeclarationSyntax>().Any(x => Within(
                string.Join(".", x.AncestorsAndSelf().OfType<BaseNamespaceDeclarationSyntax>().Reverse().Select(static y => y.Name.ToString())), name));

    private static bool Within(string written, string name)
    {
        written = written.Replace(" ", string.Empty, StringComparison.Ordinal);
        written = written.StartsWith("global::", StringComparison.Ordinal) ? written["global::".Length..] : written;
        return written == name || written.StartsWith(name + ".", StringComparison.Ordinal);
    }

    // The files of src/Kimi, named from there; build output (bin, obj) is not source.
    private static (string Name, string Path)[] KimiFiles()
    {
        var root = Path.Combine(Repository.Root, "src/Kimi");
        return SourceFiles("src/Kimi", "*.cs")
            .Select(x => (Name: Path.GetRelativePath(root, x).Replace(Path.DirectorySeparatorChar, '/'), Path: x))
            .Where(static x => !x.Name.StartsWith("bin/", StringComparison.Ordinal) && !x.Name.StartsWith("obj/", StringComparison.Ordinal))
            .ToArray();
    }

    // A directory that does not exist (deleted, or not yet created) has no files.
    private static IEnumerable<string> SourceFiles(string directory, string pattern)
    {
        var path = Path.Combine(Repository.Root, directory);
        return Directory.Exists(path) ? Directory.EnumerateFiles(path, pattern, SearchOption.AllDirectories) : [];
    }
}
