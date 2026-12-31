// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Diagnostics;
using System.Runtime.InteropServices;
using Kimi;
using Kimi.Checking;
using Kimi.Csp;
using Microsoft.Win32.SafeHandles;
using Xunit;

namespace XunitTest;

// SPEC 23.4: which project a client of the AI window means, and which projects below its folder name one as a dependency.
public sealed class ProjectsBelowTest : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "kimi-below-" + Guid.NewGuid().ToString("N"));

    public ProjectsBelowTest()
    {
        Directory.CreateDirectory(this.directory);
    }

    public void Dispose() => Directory.Delete(this.directory, true);

    // Breadth first and in ordinal order; output folders, hidden folders and links are not looked into, and a name that only begins like them is.
    [Fact]
    public void TheWalkIsBreadthFirstAndLeavesOutOutputHiddenAndLinkedFolders()
    {
        foreach (var file in (string[])["b/B.kimiproj", "a/deep/D.kimiproj", "a/A.kimiproj", "Root.kimiproj", "bin/X.kimiproj", "OBJ/X.kimiproj", ".git/X.kimiproj", "a/bin/X.kimiproj", "binary/N.kimiproj", "a/notes.txt"])
        {
            this.Write(file, "Targets={}");
        }

        List<string> expected = ["Root.kimiproj", "a/A.kimiproj", "b/B.kimiproj", "binary/N.kimiproj", "a/deep/D.kimiproj"];
        if (OperatingSystem.IsWindows())
        {
            // A junction needs no right that a symbolic link does.
            using var link = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{Path.Combine(this.directory, "a", "loop")}\" \"{this.directory}\"") { RedirectStandardOutput = true })!;
            link.WaitForExit();
            Assert.Equal(0, link.ExitCode);
        }
        else
        {
            Directory.CreateSymbolicLink(Path.Combine(this.directory, "a", "loop"), this.directory);
            expected.Insert(1, "OBJ/X.kimiproj");
        }

        var below = this.Look();
        Assert.Equal(expected.Order(), this.Names(below.Projects).Order());
        Assert.Equal(["Root.kimiproj", "a/deep/D.kimiproj"], new[] { this.Names(below.Projects)[0], this.Names(below.Projects)[^1] });
        Assert.Null(below.Stopped);
        Assert.Empty(below.Unread);
    }

    // Not every folder with the reparse attribute is a link: one of OneDrive whose files are fetched on demand has it, too. No driver knows the tag of this
    // one, so it cannot be looked into, and the walk says so; it would leave out a link in silence.
    [Fact]
    public void AFolderWithTheReparseAttributeAloneIsNoLink()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The attribute is Windows'.");
        var folder = Directory.CreateDirectory(Path.Combine(this.directory, "demand")).FullName;
        using (var handle = CreateFileW(folder, 0x4000_0000, 7, 0, 3, 0x0220_0000, 0)) // GENERIC_WRITE, shared, OPEN_EXISTING, the folder itself.
        {
            byte[] point = [0x99, 0, 0, 0, 4, 0, 0, 0, .. Guid.NewGuid().ToByteArray(), 1, 2, 3, 4]; // A maker's tag, the length of the data, the maker, the data.
            Assert.True(DeviceIoControl(handle, 0x900A4, point, point.Length, 0, 0, out _, 0), Marshal.GetLastPInvokeErrorMessage()); // FSCTL_SET_REPARSE_POINT.
        }

        var below = this.Look();
        Directory.Delete(folder); // Dispose cannot look into it either.
        Assert.Equal([folder], below.Unread);
    }

    // The project may be named by the Product's dependencies or by the tests', in another spelling of its path; a package is no project file.
    [Fact]
    public void UsersNameTheProjectAsADependency()
    {
        this.Write("Lib/Lib.kimiproj", "PackageId=\"lib\" PackageVersion=\"1\"");
        this.Write("App/App.kimiproj", "Dependencies={" + Dependency("../Lib/Lib.kimiproj") + "}");
        this.Write("Tool/Tool.kimiproj", "TestDependencies={" + Dependency("./../App/../Lib/" + (OperatingSystem.IsWindows() ? "LIB" : "Lib") + ".kimiproj") + "}");
        this.Write("Other/Other.kimiproj", "Dependencies={" + Dependency("../App/App.kimiproj") + "}");
        this.Write("Packed/Packed.kimiproj", "Dependencies={Lib={PackageId=\"lib\" PackageVersion=\"1\" Package=\"../Lib/Lib.kimipkg\"}}");
        var below = this.Look();
        Assert.Equal(["App/App.kimiproj", "Tool/Tool.kimiproj"], this.Names(below.UsersOf(this.Identity("Lib/Lib.kimiproj"))));
        Assert.Equal(["Other/Other.kimiproj"], this.Names(below.UsersOf(this.Identity("App/App.kimiproj"))));
        Assert.Empty(below.UsersOf(this.Identity("Tool/Tool.kimiproj")));
        Assert.Empty(below.Unread);
    }

    // A project file that does not load may name the project all the same, so what is known of the users is not all; it is a project that a client can name.
    [Fact]
    public void AProjectFileThatCannotBeToldIsNamed()
    {
        this.Write("Lib/Lib.kimiproj", string.Empty);
        this.Write("A/A.kimiproj", "Targets={");
        this.Write("B/B.kimiproj", "Dependencies={" + Dependency("../Lib/Lib.kimiproj") + "} Alias={\"\"}");
        this.Write("C/C.kimiproj", "TestDependencies={" + Dependency("../Lib/Lib.txt") + " Good={PackageId=\"lib\" PackageVersion=\"1\" Project=\"../Lib/Lib.kimiproj\"}}");
        var below = this.Look();
        Assert.Equal(["A/A.kimiproj", "B/B.kimiproj", "C/C.kimiproj"], this.Names(below.Unread.Select(SourceIdentity.FromPath)));
        Assert.Equal(["C/C.kimiproj"], this.Names(below.UsersOf(this.Identity("Lib/Lib.kimiproj"))));
        Assert.Equal(4, below.Projects.Count());

        var gone = ProjectsBelow.Look(Path.Combine(this.directory, "none"), CancellationToken.None);
        Assert.Equal([Path.Combine(this.directory, "none")], gone.Unread);
    }

    // The walk has an end, and says which.
    [Theory]
    [InlineData(999, 0, null)]
    [InlineData(1000, 0, "Folders")]
    [InlineData(0, 200, null)]
    [InlineData(0, 201, "Projects")]
    public void TheWalkEndsAtItsBounds(int folders, int projects, string? stopped)
    {
        for (var i = 0; i < folders; i++)
        {
            Directory.CreateDirectory(Path.Combine(this.directory, "f" + i));
        }

        for (var i = 0; i < projects; i++)
        {
            this.Write($"P{i}.kimiproj", string.Empty);
        }

        var below = this.Look();
        Assert.Equal(stopped, below.Stopped?.ToString());
        Assert.Equal(Math.Min(projects, 200), below.Projects.Count());
        Assert.Throws<OperationCanceledException>(() => ProjectsBelow.Look(this.directory, new(true)));
    }

    // IMPL 20.3.1: the selection is the commands' own, with their words, read from the client's folder and not from the process's.
    [Fact]
    public void TheSelectionIsTheCommands()
    {
        Assert.Equal(["No solution or project files found in directory: " + this.directory], ProjectSelection.Select(this.directory, null).Reasons);
        this.Write("App/App.kimiproj", string.Empty);
        this.Write("App/main.kimi", string.Empty);
        this.Write("Two/A.kimiproj", string.Empty);
        this.Write("Two/B.kimiproj", string.Empty);
        this.Write("All.kimisln", "Projects={\"App/App.kimiproj\" \"Two/A.kimiproj\"}");
        this.Write("None/None.kimisln", "Projects={}");
        Assert.Equal(["App/App.kimiproj", "Two/A.kimiproj"], Selected(null));
        Assert.Equal(["App/App.kimiproj"], Selected("App"));
        Assert.Equal(["App/App.kimiproj"], Selected("App/App"));
        Assert.Equal(["App/main.kimi"], Selected("App/main.kimi"));
        Assert.Equal(["Two/A.kimiproj", "Two/B.kimiproj"], Selected("Two"));
        Assert.Equal(["App/App.kimiproj", "Two/A.kimiproj"], Selected("All.kimisln"));
        Assert.Equal(["App/App.kimiproj"], Selected(Path.Combine(this.directory, "App")));
        Assert.Empty(Selected("App/Missing.kimiproj"));
        Assert.Equal([Solution.EmptySelection], ProjectSelection.Select(this.directory, "None").Reasons);

        string[] Selected(string? word) => this.Names(ProjectSelection.Select(this.directory, word).Projects);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, uint share, nint security, uint disposition, uint flags, nint template);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeFileHandle handle, uint code, byte[] input, int inputLength, nint output, int outputLength, out int returned, nint overlapped);

    private static string Dependency(string project) => $"Lib={{PackageId=\"lib\" PackageVersion=\"1\" Project=\"{project}\"}}";

    private ProjectsBelow Look() => ProjectsBelow.Look(this.directory, TestContext.Current.CancellationToken);

    private SourceIdentity Identity(string file) => SourceIdentity.FromPath(Path.Combine(this.directory, file));

    private string[] Names(IEnumerable<SourceIdentity> projects)
        => [.. projects.Select(x => Path.GetRelativePath(this.directory, x.Value).Replace('\\', '/'))];

    private void Write(string file, string text)
    {
        var path = Path.Combine(this.directory, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }
}
