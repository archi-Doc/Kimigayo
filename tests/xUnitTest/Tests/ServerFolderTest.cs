// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Execution;
using Xunit;

namespace XunitTest;

/// <summary>The folder in which a server builds and runs (ServerFolder): what a later server deletes, and what it leaves alone.</summary>
public sealed class ServerFolderTest : IDisposable
{
    private const string NotWindows = "A file that is held against deletion is Windows'.";

    private readonly string directory = Directory.CreateTempSubdirectory("kimi-server-").FullName;

    private string Root => Path.Combine(this.directory, "root");

    public void Dispose() => Directory.Delete(this.directory, true);

    // A folder is a living server's while its `.server` is held, and a dead one's where it can be opened. Without the file it is being made, for a day, and then
    // goes if it is empty: what somebody put there is not ours. A name of another form is somebody else's, and so is what lies behind a link.
    [Theory]
    [InlineData("0123456789ab", "held", true, 2, true)]
    [InlineData("0123456789ab", "free", true, 0, false)]
    [InlineData("0123456789ab", "none", false, 0, true)]
    [InlineData("0123456789ab", "none", false, 2, false)]
    [InlineData("0123456789ab", "none", true, 2, true)]
    [InlineData("0123456789ab", "linked", true, 2, true)]
    [InlineData("0123456789AB", "free", true, 2, true)]
    [InlineData("0123456789abc", "free", true, 2, true)]
    public void TheNextServerDeletesWhatTheDeadLeft(string name, string mark, bool full, int days, bool stays)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), NotWindows);
        var folder = Path.Combine(this.Root, name);
        var real = mark == "linked" ? Path.Combine(this.directory, "real") : folder;
        Write(real, mark != "none", full);
        Directory.SetCreationTimeUtc(real, DateTime.UtcNow.AddDays(-days));
        if (mark == "linked")
        {
            Directory.CreateDirectory(this.Root);
            TestInputs.Link(folder, real);
        }

        using var held = mark == "held" ? new FileStream(Path.Combine(real, ".server"), FileMode.Open, FileAccess.ReadWrite, FileShare.None) : null;
        using (var server = new ServerFolder(this.Root))
        {
            Assert.Equal(["p1", "p2", "r1"], new[] { server.NewProgram(), server.NewProgram(), server.NewRun() }.Select(Path.GetFileName));
        }

        Assert.Equal(stays ? [folder] : [], Directory.GetDirectories(this.Root));
        Assert.Equal((stays && full, stays && mark != "none"), (File.Exists(Path.Combine(real, "p1", "native", "x")), File.Exists(Path.Combine(real, ".server"))));
    }

    // Servers that begin at one moment: each has its own folder, and the dead ones' are gone.
    [Fact]
    public async Task ServersBeginAtOneMoment()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), NotWindows);
        string[] dead = [.. Enumerable.Range(0, 5).Select(x => Path.Combine(this.Root, $"00000000000{x}"))];
        Array.ForEach(dead, static x => Write(x, true, true));
        using var together = new Barrier(8);
        var servers = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Factory.StartNew(
            () =>
            {
                together.SignalAndWait();
                return new ServerFolder(this.Root);
            },
            TestContext.Current.CancellationToken,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default)));
        Assert.DoesNotContain(dead, Directory.Exists);
        Assert.Equal(8, servers.Select(static x => Path.GetDirectoryName(x.NewRun())).Distinct().Count());
        Assert.Equal(8, Directory.GetDirectories(this.Root).Length);
        Array.ForEach(servers, static x => x.Dispose());
        Assert.Empty(Directory.GetDirectories(this.Root));
    }

    // What somebody still holds at the end stays, and `.server` with it, by which the next server finds it: one that cannot delete it either leaves both.
    [Fact]
    public void WhatIsHeldIsTheNextServers()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), NotWindows);
        var server = new ServerFolder(this.Root);
        var (held, other) = (Path.Combine(server.NewProgram(), "x.exe"), server.NewRun());
        var mark = Path.Combine(Path.GetDirectoryName(other)!, ".server");
        new ServerFolder(this.Root).Dispose();
        Assert.True(Directory.Exists(other)); // A living server's.
        File.WriteAllBytes(held, [1, 2, 3]);
        Assert.Equal(3, ServerFolder.Size(Path.GetDirectoryName(held)!));
        using (File.Open(held, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            server.Dispose();
            Assert.Equal((true, true, false), (File.Exists(held), File.Exists(mark), Directory.Exists(other)));
            new ServerFolder(this.Root).Dispose();
            Assert.Equal((true, true), (File.Exists(held), File.Exists(mark)));
        }

        new ServerFolder(this.Root).Dispose();
        Assert.Empty(Directory.GetDirectories(this.Root));
    }

    private static void Write(string folder, bool mark, bool full)
    {
        Directory.CreateDirectory(folder);
        if (mark)
        {
            File.WriteAllText(Path.Combine(folder, ".server"), string.Empty);
        }

        if (full)
        {
            File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(folder, "p1", "native")).FullName, "x"), string.Empty);
        }
    }
}
