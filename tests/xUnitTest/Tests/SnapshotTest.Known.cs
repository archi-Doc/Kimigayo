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
        known.Tell(first, true, [], 1);
        Assert.Empty(known.ChangedIn(first)!);

        var unread = Close(project, static x => x.Kind == InputKind.Listing ? InputState.Unestablished(new(new UnauthorizedAccessException())) : DiskReader.Read(x));
        Assert.Contains(unread.States, static x => x.Key.Kind == InputKind.Listing && x.Value.Names is null);
        Assert.Empty(known.ChangedIn(unread)!);
        known.Tell(unread, true, [], 2);

        this.Write("App/new.kimi", Valid);
        File.Delete(this.In("t.kimi").Value);
        Assert.Equal([(this.In("new.kimi").Value, false, true), (this.In("t.kimi").Value, true, false)], known.ChangedIn(Close(project))!);
    }

    // A project that is forgotten takes with it what no other one speaks of, whatever its last state had. What another one reads, or what stands in a folder that it lists,
    // stays as it was known: also where that one does not load just now, and where it was told by the project that goes.
    [Fact]
    public void WhatNoProjectSpeaksOfIsForgotten()
    {
        var app = this.WriteProject("App", string.Empty, ("a.kimi", "// 1"), ("b.kimi", "// 1"));
        var (known, settings) = (new KnownFiles(), File.ReadAllText(app));
        var (a, b, c, lone, lib) = (this.In("a.kimi"), this.In("b.kimi"), this.In("c.kimi"), this.In("a.kimi").Value, this.In("Lib.kimiproj").Value);
        File.WriteAllText(lib, settings);
        known.Tell(Close(lone), true, [], 1);
        Assert.Equal((true, false, false), Known());
        known.Tell(Close(app), true, [], 2);
        Assert.Equal((true, true, true), Known());
        known.Forget(this.In("App.kimiproj"));
        Assert.Equal((true, false, false), Known());
        Assert.Equal((1, 0), (known.NumberOf(a), known.NumberOf(c)));

        // App does not load any more when it goes.
        known.Tell(Close(app), true, [], 3);
        File.WriteAllText(app, "Targets=");
        known.Tell(Close(app), true, [this.In("App.kimiproj")], 4);
        Assert.Equal((true, true, true), Known());
        known.Forget(this.In("App.kimiproj"));
        Assert.Equal((true, false, false), Known());
        Assert.Null(known.StateOf(this.In("App.kimiproj")));

        // Lib does not load when App goes, and c came since it was told of the folder.
        File.WriteAllText(app, settings);
        known.Tell(Close(lib), true, [], 5);
        File.WriteAllText(lib, "Targets=");
        known.Tell(Close(lib), true, [this.In("Lib.kimiproj")], 6);
        this.Write("App/c.kimi", "// 1");
        known.Tell(Close(app), true, [c], 7);
        known.Forget(this.In("App.kimiproj"));
        this.Write("App/c.kimi", "// 2");
        File.WriteAllText(lib, settings);
        Assert.Equal([(lib, true, true), (c.Value, true, true)], known.ChangedIn(Close(lib))!);

        known.Forget(this.In("Lib.kimiproj"));
        known.Forget(a);
        Assert.Equal((false, false, false), Known());
        Assert.Null(known.ChangedIn(Close(app)));

        (bool A, bool B, bool C) Known() => (known.StateOf(a) is not null, known.StateOf(b) is not null, known.StateOf(c) is not null);
    }

    // Design of stage 4a, 4.1, 4.2: with each file stands the number of the answer since which the client knows it so. What stands as before keeps its number, and so does
    // what changed and was not named; a file is known from the first answer that speaks of it; an own write has the number of its answer.
    [Fact]
    public void EachFileHasTheNumberOfTheAnswerThatToldIt()
    {
        var project = this.WriteProject("App", string.Empty, ("a.kimi", "// 1"), ("b.kimi", "// 1"));
        var (known, settings) = (new KnownFiles(), File.ReadAllText(project));
        var (a, b, c) = (this.In("a.kimi"), this.In("b.kimi"), this.In("c.kimi"));
        this.Write("App/App.kimiproj", "Targets=");
        known.Tell(Close(project), true, [], 1);
        Assert.Equal((null, 0), (known.StateOf(a), known.NumberOf(a)));

        this.Write("App/App.kimiproj", settings);
        known.Tell(Close(project), true, [SourceIdentity.FromPath(project)], 2);
        Assert.Equal((2, 2, 2), Numbers());
        known.Tell(Close(project), true, [a, b, c], 3);
        Assert.Equal((2, 2, 2), Numbers());

        this.Write("App/a.kimi", "// 2");
        this.Write("App/b.kimi", "// 2");
        this.Write("App/c.kimi", "// 2");
        var changed = Close(project);
        known.Tell(changed, true, [a], 4);
        Assert.Equal((4, 2, 2), Numbers());
        Assert.Equal(("// 2", "// 1", null), (Text(a), Text(b), Text(c)));
        known.Tell(changed, false, [c], 5); // The rest of it.
        Assert.Equal((4, 2, 5), Numbers());
        File.Delete(c.Value);
        var later = Close(project);
        known.Tell(later, true, [c], 6);
        Assert.Equal((4, 2, 6), Numbers());

        // An own write is known without an answer. It is no answer itself, so what the older one left out is still to be told; only the rest of that one tells it no more.
        var written = new InputState() { Content = SourceContent.FromText("// 3", false) };
        known.Write(a, written, 7);
        Assert.Equal((7, 2, 6), Numbers());
        Assert.Same(written, known.StateOf(a));
        known.Tell(later, false, [a, b], 7);
        Assert.Equal((7, 2, 6), Numbers());
        Assert.Equal([(a.Value, true, true), (b.Value, true, true)], known.ChangedIn(Close(project))!);

        // Where the project's settings are refused the listing names files that nobody reads: they keep what was known of them, with its number, also that one was not there.
        var d = this.In("d.kimi");
        Assert.Equal((true, 2), (known.StateOf(d)!.Absent, known.NumberOf(d)));
        this.Write("App/d.kimi", "// 1");
        this.Write("App/App.kimiproj", settings + " TestSources={\"twice.kimi\", \"twice.kimi\"}");
        var refused = Close(project);
        Assert.Equal((null, null, true), (refused.StateOf(a), refused.StateOf(d), refused.StateOf(c)?.Absent));
        known.Tell(refused, true, [SourceIdentity.FromPath(project)], 8);
        Assert.Equal((7, 2, 6), Numbers());
        Assert.Equal((true, 2), (known.StateOf(d)!.Absent, known.NumberOf(d)));

        (int A, int B, int C) Numbers() => (known.NumberOf(a), known.NumberOf(b), known.NumberOf(c));

        string? Text(SourceIdentity file) => PathChange.TextOf(known.StateOf(file)!.Content)?.SourceText;
    }
}
