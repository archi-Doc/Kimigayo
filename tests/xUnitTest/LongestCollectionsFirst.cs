// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;
using Xunit.Sdk;
using Xunit.v3;

[assembly: TestCollectionOrderer(typeof(XunitTest.LongestCollectionsFirst))]

namespace XunitTest;

/// <summary>
/// Starts the longest test classes first. The tests of a class run one after another, so a long class that xUnit's own order (a hash of the
/// name and the checkout's path) starts late runs on alone at the end of a whole run.
/// </summary>
public sealed class LongestCollectionsFirst : ITestCollectionOrderer
{
    // The classes of more than two minutes in a whole run, the longest first.
    private static readonly string[] Longest =
    [
        .. new[]
        {
            typeof(TypeIdentityTest), typeof(TypeDagScalingTest), typeof(IntrinsicCapabilityTest), typeof(TypeIdentityTest.RoundBoundProgramTests),
            typeof(TypeHeightLimitTest.InheritedPremiseTests), typeof(TypeHeightLimitTest), typeof(TypeIdentityTest.RoundBoundRequestTests),
            typeof(NativeToolchainTest),
        }.Select(static x => $" {x.FullName} "),
    ];

    /// <inheritdoc/>
    public IReadOnlyCollection<TTestCollection> OrderTestCollections<TTestCollection>(IReadOnlyCollection<TTestCollection> testCollections)
        where TTestCollection : ITestCollection
        => [.. testCollections.OrderBy(static x => (uint)Array.FindIndex(Longest, x.TestCollectionDisplayName.Contains))]; // the others (-1) last, as they came
}
