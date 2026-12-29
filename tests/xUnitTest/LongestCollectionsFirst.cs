// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;
using Xunit.Sdk;
using Xunit.v3;

[assembly: TestCollectionOrderer(typeof(XunitTest.LongestCollectionsFirst))]

namespace XunitTest;

/// <summary>
/// Starts the longest test classes first. The tests of a class run one after another, so a long class that xUnit's own order (a hash of the
/// name and the checkout's path) starts late runs on alone at the end of a whole run. A class that takes much more than a minute is parted: its
/// long tests stand in classes nested in it, each a collection of its own, and a long theory's rows in several, under the theory's one name. A
/// test that reads a clock stays in the outer class.
/// </summary>
public sealed class LongestCollectionsFirst : ITestCollectionOrderer
{
    // The classes that take about a minute or more in a whole run, each with the classes nested in it, the longest first.
    private static readonly string[] Longest =
    [
        .. new[]
        {
            typeof(NativeToolchainTest), typeof(TypeDagScalingTest), typeof(OriginProofScalingTest), typeof(TypeIdentityTest), typeof(AssociatedInferenceTest),
            typeof(ComponentSummaryTest), typeof(IntrinsicCapabilityTest), typeof(TypeHeightLimitTest), typeof(RecursiveContractTest), typeof(ClosureResultOriginTest),
        }.Select(static x => $" {x.FullName}"),
    ];

    /// <inheritdoc/>
    public IReadOnlyCollection<TTestCollection> OrderTestCollections<TTestCollection>(IReadOnlyCollection<TTestCollection> testCollections)
        where TTestCollection : ITestCollection
        => [.. testCollections.OrderBy(static x => (uint)Array.FindIndex(Longest, x.TestCollectionDisplayName.Contains))]; // the others (-1) last, as they came
}
