// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Csp;
using Xunit;

namespace XunitTest;

// Settled design 6.7: how the states of a project came about for one client, by their names alone.
public sealed class LineageTest
{
    // Each step is a state shown as the disk's (S0), one applied (S3!), one whose apply had nothing to write (S3?) or one made from another (S0>S1), in this order.
    [Theory]
    [InlineData("S0 S0>S1 S1>S2 S2>S3", "S3", "S0")] // The beginning of the chain.
    [InlineData("S0 S0>S1 S1>S2 S2>S3 S3!", "S3", "S3")] // What was written once is not written again from an older state.
    [InlineData("S0 S0>S3 S3! S3>S4", "S4", "S3")]
    [InlineData("S0 S0>S3 S3>S4 S3!", "S4", "S3")] // Both were made before the first was written.
    [InlineData("S0 S0>S3 S3! S0 S3>S4", "S4", "S3")] // The user took all of it back: still from S3, which meets the conflict.
    [InlineData("S0 S0>S3 S3! S3>S4 S4! S4>S3", "S3", "S4")] // Back to what was written before.
    [InlineData("S0 S0>S3 S3! S3>S4 S4! S4>S3 S3!", "S3", "S3")]
    [InlineData("S0 S0>S3 S3! S3>S4 S4! S4>S3 S3!", "S4", "S3")] // And forth, S4 being known from S3.
    [InlineData("S0 S0>S3 S3! S5 S5>S6", "S6", "S5")] // Another chain.
    [InlineData("S0 S0>S3 S3 S3>S4", "S4", "S3")] // The client wrote S3 with its own editor, and the disk was shown.
    [InlineData("S0 S0>S3 S5 S5>S3", "S3", "S5")] // Of two bases that were the disk's the one from which it was made last.
    [InlineData("S0 S5 S5>S3 S0>S3", "S3", "S0")]
    [InlineData("S0 S5 S0>S3 S5>S3 S0>S3", "S3", "S0")]
    [InlineData("S0 S0>S3 S3! S3 S3>S4 S4 S4>S5", "S5", "S4")] // S3 was applied, and S4 came by the client's own editor, or by an apply that the host called a failure.
    [InlineData("S0 S0>S3 S3! S3 S3>S4 S4 S3", "S4", "S4")] // The user took S4 back: S3 would write it again,
    [InlineData("S0 S0>S3 S3! S3 S3>S4 S4 S3 S4>S6", "S6", "S4")] // also as a part of what was made from it.
    [InlineData("S0 S0>S3 S3! S3 S3>S4 S4! S4 S3! S4 S4>S5", "S5", "S4")] // Whatever was applied since, what the answer shows counts.
    [InlineData("S0 S0>S3 S3! S3 S3>S4 S4! S4 S3! S4 S3", "S4", "S4")] // And then S4 was taken back.
    [InlineData("S0 S0>S3 S3! S3 S3>S4 S4! S4 S4>S3 S3! S3 S4 S4>S5", "S5", "S4")] // The client went back to S3, and the user to S4.
    [InlineData("S0 S0>S3 S3! S3 S3>S4 S4! S4 S3? S3", "S4", "S4")] // The request for S3 was sent twice, the second time where the user had taken S4 back,
    [InlineData("S0 S0>S3 S3>S4 S4! S4 S3? S3", "S4", "S4")] // also where S3 had never been there before.
    [InlineData("S0 S0>S3 S3? S7 S3>S4", "S4", "S3")] // The client wrote S3 with its own editor, and another document keeps the disk from being it.
    [InlineData("S0 S0>S0", "S0", "S0")] // An edit that leaves the state as it is.
    [InlineData("S1>S2 S2>S1", "S1", null)]
    [InlineData("S0", "S9", null)]
    public void ACandidateIsWrittenFromWhatStoodLast(string steps, string candidate, string? from)
    {
        var lineage = Lineage(steps);
        Assert.Equal(from, lineage.From(candidate, null));
        Assert.True(from is null || lineage.Stood(from));
    }

    // One that is just being made comes from its base, too, before that is recorded.
    [Fact]
    public void ACandidateInTheMakingComesFromItsBase()
    {
        var lineage = Lineage("S0 S0>S1 S5");
        Assert.Equal(("S0", null), (lineage.From("S2", "S1"), lineage.From("S2", null)));
        Assert.Equal(("S5", "S0"), (lineage.From("S1", "S5"), lineage.From("S1", null)));
        Assert.Equal("S0", lineage.From("S0", "S0"));
        Assert.False(lineage.IsCandidate("S2"));
    }

    // Rules 1 and 2: what stood, and what comes from it by the client's edits alone.
    [Fact]
    public void WhatStoodAndWhatComesFromIt()
    {
        var lineage = Lineage("S0 S0>S1 S1>S2 S2! S5 S5>S6 S6>S7 S7?");
        Assert.Equal(["S0", "S2", "S5", "S7"], new[] { "S0", "S1", "S2", "S5", "S6", "S7", "S9" }.Where(lineage.Stood));
        Assert.Equal(["S0", "S5"], new[] { "S0", "S1", "S2", "S5", "S6", "S7", "S9" }.Where(lineage.WasShown));
        Assert.Equal(["S1", "S2", "S6"], new[] { "S0", "S1", "S2", "S5", "S6", "S9" }.Where(lineage.IsCandidate));
        Assert.Equal((true, true, true), (lineage.Leads("S0", "S1"), lineage.Leads("S0", "S2"), lineage.Leads("S1", "S2")));
        Assert.Equal((false, false, false), (lineage.Leads("S2", "S0"), lineage.Leads("S0", "S6"), lineage.Leads("S0", "S0")));
    }

    private static Lineage Lineage(string steps)
    {
        var lineage = new Lineage();
        foreach (var step in steps.Split(' '))
        {
            switch (step.Split('>'))
            {
                case [var from, var made]:
                    lineage.Make(from, made, []);
                    break;
                case [[.. var applied, '!' or '?']]:
                    lineage.Apply(applied, step[^1] == '!');
                    break;
                default:
                    lineage.Show(step);
                    break;
            }
        }

        return lineage;
    }
}
