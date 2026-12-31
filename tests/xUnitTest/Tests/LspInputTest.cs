// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Security.Cryptography;
using System.Text;
using Kimi.Checking;
using Kimi.Csp;
using Kimi.Diagnostics;
using Kimi.Lsp;
using Xunit;

namespace XunitTest;

public sealed class LspInputTest
{
    [Fact]
    public void AdoptionDoesNotMutateTheWorkersRecordedInputs()
    {
        var key = InputKey.File(Path.Combine(Path.GetTempPath(), "kimi-recorded.kimi"));
        var state = new InputState { Content = SourceContent.FromText("text", false) };
        RecordedInput[] observed = [new(key, 0, state)];
        var item = new DiscoveryRecord { Inputs = observed };
        var store = new InputStore();
        Assert.True(store.TryRegister(item, store.Begin()));
        Assert.Equal(0, observed[0].Revision);
        Assert.Same(state, observed[0].FirstRead);
        Assert.NotSame(observed, item.Inputs);
        Assert.Equal(store.Find(key)!.Revision, item.Inputs[0].Revision);
        Assert.Null(item.Inputs[0].FirstRead);

        var reused = new DiscoveryRecord { Inputs = item.Inputs };
        Assert.True(store.TryRegister(reused, store.Begin()));
        Assert.Same(item.Inputs, reused.Inputs); // Committed records need no copy.
    }

    // SPEC 23.2.1, 2.1: a content is the bytes that the compiler reads. An open text is its UTF-8 bytes behind the file's byte order mark; its own
    // leading U+FEFF is that mark where the file has none. A text that UTF-8 cannot hold is equal to the same text alone and has no digest.
    [Theory]
    [InlineData("x", false, "x")]
    [InlineData("x", true, "\uFEFFx")]
    [InlineData("\uFEFFx", false, "\uFEFFx")]
    [InlineData("\uFEFFx", true, "\uFEFF\uFEFFx")]
    [InlineData("\uFFFD", false, "\uFFFD")]
    [InlineData("<D800>", false, null)]
    [InlineData("<D800>", true, null)]
    public void AnOpenTextIsTheContentOfItsBytes(string text, bool hasBom, string? file)
    {
        text = text.Replace("<D800>", "\uD800", StringComparison.Ordinal);
        var open = SourceContent.FromText(text, hasBom);
        Assert.True(open.SameBytes(SourceContent.FromText(new string(text), hasBom)));
        Assert.False(open.SameBytes(SourceContent.FromText(text + "y", hasBom)));
        Assert.False(open.SameBytes(SourceContent.FromText(text.Replace('\uD800', '\uD801') + (file is null ? string.Empty : "y"), hasBom)));

        // The same content as another version of the document gives it: the mark in the file, or in the text.
        Assert.True(open.SameBytes(hasBom ? SourceContent.FromText("\uFEFF" + text, false) : text[0] == '\uFEFF' ? SourceContent.FromText(text[1..], true) : open));
        Assert.False(open.SameBytes(SourceContent.FromText(text, !hasBom)));

        var stored = SourceContent.FromBytes(Encoding.UTF8.GetBytes(file ?? (hasBom ? "\uFEFF" : string.Empty) + "\uFFFD"));
        Assert.Equal(file is not null, open.SameBytes(stored));
        Assert.Equal(file is not null, stored.SameBytes(open));
        Assert.Equal(file is null ? null : Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(file))), open.Digest);
        Assert.Equal(file is not null, open.Digest == stored.Digest);
        Assert.Same(stored.Digest, stored.Digest);
    }

    // SPEC 23.2.1, 23.2.2: closed inputs give what was asked for before and observe nothing more; a further question is the compiler's fault and no
    // failure to read an input.
    [Fact]
    public void ClosedInputsObserveNothingMore()
    {
        var folder = Path.Combine(Path.GetTempPath(), "kimi-closed");
        var observed = 0;
        var inputs = new ObservedInputs(_ => new() { Stamp = ++observed });
        var state = inputs.Read(InputKey.File(folder));
        Assert.Same(state, Assert.Single(inputs.Close()).Value);
        Assert.Same(state, inputs.Read(InputKey.File(folder)));
        var ex = Assert.Throws<InvalidOperationException>(() => inputs.Read(InputKey.Listing(folder, InputKey.SourcePattern)));
        Assert.False(CheckInputSource.IsReadFailure(ex));
        Assert.Equal(1, observed);
    }

    [Fact]
    public void AnExistingOverlayReusesTheDiskListing()
    {
        var directory = Path.Combine(Path.GetTempPath(), "kimi-listing");
        var file = Path.Combine(directory, "File.kimi");
        var key = InputKey.Listing(directory, InputKey.SourcePattern);
        string[] names = [file];
        var disk = new InputState { Names = names, DiskNames = names };
        Assert.Same(disk, DiskReader.MergeListing(key, disk, [file, Path.Combine(directory, "Other.txt")]));
        if (OperatingSystem.IsWindows())
        {
            Assert.Same(disk, DiskReader.MergeListing(key, disk, [file.ToUpperInvariant()]));
        }
    }

    [Fact]
    public void NewOverlaysAreDistinctSortedAndRemovedOnClose()
    {
        var directory = Path.Combine(Path.GetTempPath(), "kimi-listing");
        var key = InputKey.Listing(directory, InputKey.SourcePattern);
        var paths = new[] { "A.kimi", "B.kimi", "C.kimi", "D.kimi" }.Select(x => Path.Combine(directory, x)).ToArray();
        string[] names = [paths[1], paths[3]];
        var disk = new InputState { Names = names, DiskNames = names, Stamp = 42 };
        var merged = DiskReader.MergeListing(key, disk, [paths[2], paths[0], paths[1], paths[2]]);
        Assert.Equal(paths, merged.Names);
        Assert.Same(names, merged.DiskNames);
        Assert.Equal(42, merged.Stamp);

        var closed = DiskReader.MergeListing(key, merged, []);
        Assert.Same(names, closed.Names);
        Assert.Equal(paths, merged.Names); // Earlier snapshots stay immutable.
    }

    [Fact]
    public void PlacementOrdersByRangeAndKeepsCheckedSourcesWithoutDiagnostics()
    {
        var directory = Path.Combine(Path.GetTempPath(), "kimi-place");
        var clean = SourceIdentity.FromPath(Path.Combine(directory, "Clean.kimi"));
        var broken = SourceIdentity.FromPath(Path.Combine(directory, "Broken.kimi"));
        var project = SourceIdentity.FromPath(Path.Combine(directory, "App.kimiproj"));
        var builtIn = SourceIdentity.FromPath(SourceIdentity.BuiltInPrefix + "src/Kimi/Core.kimi");
        var later = new SourceRange(new(2, 0), new(2, 1));
        DiagnosticSource[] sources = [new(broken.Value, true), new(builtIn.Value, false)];
        CheckDiagnostic[] diagnostics =
        [
            Record("B_Kd", "second", 0, later),
            Record("A_Kd", "first", 0, new SourceRange(new(0, 0), new(0, 1))),
            Record("B_Kd", "second", 0, later),
            Record("D_Kd", "built-in", 1, later),
            Record("C_Kd", "unlocated", -1, null),
        ];
        var output = new CheckOutput(CheckOutcome.Completed, false, TestPresence.No, diagnostics, sources);

        // SPEC 23.4: distinct problems of one result never merge; a record outside a recorded input moves to the project file.
        var reports = DiagnosticPlacement.Place(output, [clean, broken, clean, builtIn], project);
        Assert.Equal(3, reports.Count);
        Assert.Empty(reports[clean]);
        Assert.Equal(["first", "second", "second"], reports[broken].Select(static x => x.Message));
        Assert.Equal(["built-in\nat compiler://src/Kimi/Core.kimi:3:1", "unlocated"], reports[project].Select(static x => x.Message));
        Assert.All(reports[project], static x => Assert.Equal(default, x.Range));
        Assert.Same(reports[clean], DiagnosticPlacement.Place(new(CheckOutcome.Completed, true, TestPresence.No, DiagnosticResult.Empty), [clean], project)[clean]);

        static CheckDiagnostic Record(string code, string message, int source, SourceRange? range)
            => new(code, DiagnosticSeverity.Error, DiagnosticCategory.Language, message, source, range is null ? null : new SourceSpan(0, 1)) { Display = range is null ? null : new(range, []) };
    }

    // SPEC 23.4: a related location in a recorded input is sent as relatedInformation when the client declares it; its
    // text is appended to the message otherwise, and always for a location the client cannot open.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RelatedLocationsAreSentWhenTheClientAcceptsThem(bool accepted)
    {
        var directory = Path.Combine(Path.GetTempPath(), "kimi-related");
        var main = SourceIdentity.FromPath(Path.Combine(directory, "Main.kimi"));
        var project = SourceIdentity.FromPath(Path.Combine(directory, "App.kimiproj"));
        var range = new SourceRange(new(1, 4), new(1, 7));
        DiagnosticSource[] sources = [new(main.Value, true), new(SourceIdentity.BuiltInPrefix + "src/Kimi/Core.kimi", false)];
        var record = new CheckDiagnostic("PrerequisiteUnavailable_Kd", DiagnosticSeverity.Error, DiagnosticCategory.Proof, "undecided", 0, new SourceSpan(0, 1))
        {
            Display = new(new(new(0, 0), new(0, 1)), []),
            Related = [new("prerequisite", 0, new SourceSpan(9, 3), range, "the Type is formed"), new("prerequisite", 1, new SourceSpan(0, 1), range, null)],
        };
        var output = new CheckOutput(CheckOutcome.Completed, false, TestPresence.No, [record], sources);

        var diagnostic = Assert.Single(DiagnosticPlacement.Place(output, [main], project, accepted)[main]);
        var builtIn = "prerequisite: compiler://src/Kimi/Core.kimi:2:5";
        if (accepted)
        {
            var sent = Assert.Single(diagnostic.RelatedInformation!);
            Assert.Equal(new LspRelatedInformation(new(main, range), "prerequisite: the Type is formed"), sent); // The session spells it.
            Assert.Equal("undecided\n" + builtIn, diagnostic.Message);
        }
        else
        {
            Assert.Null(diagnostic.RelatedInformation);
            Assert.Equal($"undecided\nprerequisite: {main.Value}:2:5: the Type is formed\n{builtIn}", diagnostic.Message);
        }
    }

    [Fact]
    public void ContributorsMergeByRangeContributorAndLargestCount()
    {
        LspDiagnostic At(int line, string message) => new(new(new(line, 0), new(line, 1)), 1, "A_Kd", "kimigayo", message);

        // The product unit sends one "shared" and the test unit two: two remain, in range and contributor order.
        var merged = DiagnosticPlacement.Merge([[At(0, "shared"), At(1, "product")], [At(0, "shared"), At(0, "shared"), At(1, "test")]]);
        Assert.Equal(["shared", "shared", "product", "test"], merged.Select(static x => x.Message));
    }

    // SPEC 23.2.1: a failed read is identified by the exception's type and code, never by its text, which holds the path: two missing files are
    // one failure, a missing file and a missing folder two, both absences.
    [Fact]
    public void AFailedReadIsIdentifiedWithoutItsText()
    {
        var folder = Path.GetTempPath();
        var missing = DiskReader.Read(InputKey.File(Path.Combine(folder, "kimi-missing-1.kimi")));
        var another = DiskReader.Read(InputKey.File(Path.Combine(folder, "kimi-missing-2.kimi")));
        var noFolder = DiskReader.Read(InputKey.File(Path.Combine(folder, "kimi-missing", "1.kimi")));
        Assert.All([missing, another, noFolder], static x => Assert.True(x is { Absent: true, Established: true }));
        Assert.NotEqual(missing.Failure!.Exception.Message, another.Failure!.Exception.Message);
        Assert.True(missing.SameIdentity(another));
        Assert.False(missing.SameIdentity(noFolder));
        Assert.False(missing.SameIdentity(DiskReader.Read(InputKey.File(folder))));
        Assert.False(missing.SameIdentity(new() { Content = SourceContent.FromBytes([]) }));
        Assert.False(new InputState { Content = SourceContent.FromBytes([]) }.SameIdentity(missing));
    }

    // A file is read again only where its stamp or its length moved: the read and the question without a read give the same of both.
    [Fact]
    public void AReadHasTheStampOfTheQuestion()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "text");
            File.SetLastWriteTimeUtc(path, new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc).AddTicks(1234567));
            var state = DiskReader.Read(InputKey.File(path));
            Assert.Equal(DiskReader.Stat(path), (state.Stamp, state.Length));
            Assert.Equal(4, state.Length);
        }
        finally
        {
            File.Delete(path);
        }
    }

    // A kept failure is thrown to every reader that asks: the one exception, whose stack trace begins anew each time.
    [Fact]
    public void AKeptFailureIsThrownAgainWithoutGrowing()
    {
        var state = DiskReader.Read(InputKey.File(Path.Combine(Path.GetTempPath(), "kimi-missing-1.kimi")));
        var unit = new UnitInputs(_ => state);
        var traces = new HashSet<int>();
        for (var i = 0; i < 100; i++)
        {
            var thrown = Assert.Throws<FileNotFoundException>(() => unit.ReadAllBytes("kimi-missing-1.kimi"));
            Assert.Same(state.Failure!.Exception, thrown);
            traces.Add(thrown.StackTrace!.Length);
        }

        Assert.Single(traces);
    }

    [Fact]
    public void AnUnreadableListingStaysUnestablished()
    {
        var directory = Path.Combine(Path.GetTempPath(), "kimi-listing");
        var disk = InputState.Unestablished(new(new IOException("unreadable")));
        Assert.Same(disk, DiskReader.MergeListing(InputKey.Listing(directory, InputKey.SourcePattern), disk, [Path.Combine(directory, "A.kimi")]));
    }
}
