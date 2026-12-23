// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Compiler;

// Queries: the parts checked against an expected Type that started a query (SPEC 10.5.1; a memo hit is no query), which a query's own
// counters do not hold (EndSelectionQuery restores them).
internal readonly record struct CallInferenceMetrics(long Mappings, long Comparisons, long CandidateChecks, long Correlations, long FixedChecks, long FixedReuses, int Contracts, int ContractCapacity, int DependencyCapacity, int SlotWordCapacity, long Queries);

public sealed partial class Binding
{
    private long inferenceMappings;
    private long inferenceComparisons;
    private long inferenceCandidateChecks;
    private long inferenceCorrelations;
    private long inferenceFixedChecks;
    private long inferenceFixedReuses;
    private long evidenceNameReads;
    private long inferenceQueries;
    private long layerReads;

    internal bool MeasureCallInference { get; set; }

    /// <summary>Gets the rows premise discovery's evidence names read in the latest pass (EvidenceNames), which a scaling check reads.</summary>
    internal long EvidenceNameWork => this.evidenceNameReads;

    /// <summary>Gets the parts whose pair layers comparisons and pair slots' arguments read so far, each once a read (ReadLayers, SameLayers), which a
    /// scaling check reads.</summary>
    internal long LayerReadWork => this.layerReads;

    /// <summary>Gets the runs of checks judged in combinations of split cases so far (RestsOnSplitCases), which a scaling check reads.</summary>
    internal long SplitCaseRuns => this.splitCaseRuns;

    /// <summary>Gets the formations of the open formed Type so far (OpenMarked: each declared component formed below its mark), which a
    /// scaling check reads.</summary>
    internal long OpenMarkedWork => this.openMarkedFormations;

    /// <summary>Gets the Type heads compared so far by the scan that finds a reference pair's head (TypeHeadScope), which a scaling check
    /// reads.</summary>
    internal long TypeHeadWork => this.typeHeadScans;

    /// <summary>Gets the reads discovery's walks checked so far (a node's Reads, an entry's request edges: one check each), which a scaling
    /// check reads.</summary>
    internal long InferenceReadWork => this.inferenceReadChecks;

    /// <summary>Gets the held entries the latest discovery made (agreement, reference and eligibility entries), which a scaling check
    /// reads.</summary>
    internal int HeldEntryCount => this.heldEntryCount;

    internal CallInferenceMetrics InferenceMetrics => new(this.inferenceMappings, this.inferenceComparisons, this.inferenceCandidateChecks, this.inferenceCorrelations, this.inferenceFixedChecks, this.inferenceFixedReuses, this.shapeContracts.Count, this.shapeContracts.Capacity, this.shapeDependencies.Capacity, this.slotWordScratch.RetainedCapacity, this.inferenceQueries);

    private void ResetInferenceMetrics()
    {
        this.inferenceMappings = this.inferenceComparisons = this.inferenceCandidateChecks = 0;
        this.inferenceCorrelations = this.inferenceFixedChecks = this.inferenceFixedReuses = 0;
        this.evidenceNameReads = 0;
        this.inferenceQueries = 0;
    }
}
