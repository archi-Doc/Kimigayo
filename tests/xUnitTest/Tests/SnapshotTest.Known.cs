// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Checking;
using Kimi.Csp;
using Xunit;

namespace XunitTest;

// Settled design 6.7: what a client last knew of each file on the disk. What an answer makes of it stands in McpTryTest.Known.
public sealed partial class SnapshotTest
{
    // A listing that failed says nothing of its files. What was known of them stays, and with it that a file was not there.
    [Fact]
    public void AListingThatFailedLeavesWhatWasKnown()
    {
        var project = this.WriteProject("App", string.Empty, ("main.kimi", Valid), ("t.kimi", Tests));
        var known = new KnownFiles();
        var first = Close(project);
        Assert.Null(known.ChangedIn(first));
        known.Tell(first, true, []);
        Assert.Empty(known.ChangedIn(first)!);

        var unread = Close(project, static x => x.Kind == InputKind.Listing ? InputState.Unestablished(new(new UnauthorizedAccessException())) : DiskReader.Read(x));
        Assert.Contains(unread.States, static x => x.Key.Kind == InputKind.Listing && x.Value.Names is null);
        Assert.Empty(known.ChangedIn(unread)!);
        known.Tell(unread, true, []);

        this.Write("App/new.kimi", Valid);
        File.Delete(this.In("t.kimi").Value);
        Assert.Equal([(this.In("new.kimi").Value, false, true), (this.In("t.kimi").Value, true, false)], known.ChangedIn(Close(project))!);
    }
}
