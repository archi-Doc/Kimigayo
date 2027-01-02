// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.IO.Pipes;
using System.Net.Sockets;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using Kimi.Checking;
using Kimi.Pipes;
using Xunit;

namespace XunitTest;

// Settled design 2.5: the pipe at which a server for editors waits for a project. Each test has a name that no other has.
public sealed class ProjectPipeTest
{
    private readonly SourceIdentity project = SourceIdentity.FromPath(Path.Combine(Path.GetTempPath(), "kimi-pipe-" + Guid.NewGuid().ToString("N"), "Shop.kimiproj"));

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string Name => ProjectPipe.NameOf(this.project);

    // Compilers of different versions make it, so it is fixed. A project has one name by whatever case its path is written where the system tells no cases apart, and another
    // one for each user.
    [Fact]
    public void TheNameIsMadeOfTheUserAndTheProject()
    {
        var made = $"{Environment.UserDomainName}\n{Environment.UserName}\n{this.project.Value}";
        made = OperatingSystem.IsWindows() ? made.ToUpperInvariant() : made;
        Assert.Equal("kimi-csp-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(made)))[..32], this.Name);
        var folder = Path.GetDirectoryName(this.project.Value)!;
        Assert.Equal(this.Name, ProjectPipe.NameOf(SourceIdentity.FromPath(Path.Combine(folder, "..", Path.GetFileName(folder), "Shop.kimiproj"))));
        Assert.Equal(OperatingSystem.IsWindows(), this.Name == ProjectPipe.NameOf(SourceIdentity.FromPath(this.project.Value.ToUpperInvariant())));
        Assert.NotEqual(this.Name, ProjectPipe.NameOf(SourceIdentity.FromPath(Path.Combine(folder, "Shop2.kimiproj"))));
    }

    // Who comes second ends at once and disturbs nobody; behind the first one's end the name is free, and the next one has it.
    [Fact]
    public async Task OneHolderAtATimeHasTheName()
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var first = ProjectPipe.Hold(this.Name, x => Say(x, 1), stop.Token);
        Assert.Equal(1, await this.Ask());
        await ProjectPipe.Hold(this.Name, x => Say(x, 2), Token).WaitAsync(LspTestClient.Patience, Token);
        Assert.Equal(1, await this.Ask());
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        Assert.Null(await this.Ask());

        using var next = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var second = ProjectPipe.Hold(this.Name, x => Say(x, 2), next.Token);
        Assert.Equal(2, await this.Ask());
        await next.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second);
    }

    // A client that the holder does not take is no proof that nobody is there. The question is stopped before it is asked, so only who has somebody to wait for is.
    [Fact]
    public async Task NobodyIsNotTakenForAHolderThatHangs()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Elsewhere the system lets a client in though the holder hangs.");
        using var stopped = new CancellationTokenSource();
        await stopped.CancelAsync();
        Assert.Null(ProjectPipe.Connect(this.Name, stopped.Token, out var never));
        Assert.Null(never);
        using (var one = Instance())
        using (var two = Instance())
        {
            using var first = ProjectPipe.Connect(this.Name, Token, out _);
            using var second = ProjectPipe.Connect(this.Name, Token, out never);
            Assert.NotNull(first);
            Assert.NotNull(second);
            Assert.ThrowsAny<OperationCanceledException>(() => ProjectPipe.Connect(this.Name, stopped.Token, out _));
            Assert.Null(never);
        }

        Assert.Null(ProjectPipe.Connect(this.Name, stopped.Token, out _));

        NamedPipeServerStream Instance() => new(this.Name, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
    }

    // The pipe is the user's, and its one rule lets him in alone. Where it is somebody else's, no time is waited: the two can never speak.
    [Fact]
    public async Task TheSameUserAloneIsLetIn()
    {
        if (!OperatingSystem.IsWindows())
        {
            return; // The rights of the folder say it here.
        }

        var user = WindowsIdentity.GetCurrent().Owner!;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var holder = ProjectPipe.Hold(this.Name, static x => Say(x, 1), stop.Token);
        using (var pipe = (PipeStream)ProjectPipe.Connect(this.Name, Token, out _)!)
        {
            var rights = pipe.GetAccessControl();
            var rule = (PipeAccessRule)Assert.Single(rights.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<AuthorizationRule>());
            Assert.Equal((user, user, AccessControlType.Allow, PipeAccessRights.FullControl), (rights.GetOwner(typeof(SecurityIdentifier)), rule.IdentityReference, rule.AccessControlType, rule.PipeAccessRights));
            Assert.Equal(1, pipe.ReadByte());
        }

        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => holder);

        var others = new PipeSecurity();
        others.AddAccessRule(new(user, PipeAccessRights.ReadPermissions, AccessControlType.Allow));
        using var other = NamedPipeServerStreamAcl.Create(this.Name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, others);
        Assert.Null(ProjectPipe.Connect(this.Name, Token, out var never));
        Assert.Equal("access was refused, so one of the two runs as administrator, or another user holds its name", never);
    }

    // Two instances wait, and three clients come all the time: each is answered, and none finds nobody.
    [Fact]
    public async Task EveryClientFindsTheHolder()
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var holder = ProjectPipe.Hold(this.Name, static x => Say(x, 7), stop.Token);
        var clients = Enumerable.Range(0, 3).Select(_ => Task.Run(
            async () =>
            {
                for (var i = 0; i < 100; i++)
                {
                    Assert.Equal(7, await this.Ask());
                }
            },
            Token));
        await Task.WhenAll(clients);
        Assert.False(holder.IsCompleted);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => holder);
    }

    // A holder that was killed leaves its socket and its lock file, of which neither keeps the next one out nor says that somebody is there.
    [Fact]
    public async Task ADeadHolderIsNobody()
    {
        if (OperatingSystem.IsWindows())
        {
            return; // The name goes with the process here, and no file stays.
        }

        using (var stop = CancellationTokenSource.CreateLinkedTokenSource(Token))
        {
            var holder = ProjectPipe.Hold(this.Name, static x => Say(x, 1), stop.Token);
            await stop.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => holder);
        }

        var path = Path.Combine(ProjectPipe.Folder, this.Name);
        using (var dead = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified))
        {
            dead.Bind(new UnixDomainSocketEndPoint(path + ".dead"));
            File.Move(path + ".dead", path);
        }

        Assert.Equal((true, true), (File.Exists(path), File.Exists(path + ".lock")));
        Assert.Null(await this.Ask());
        using var end = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var next = ProjectPipe.Hold(this.Name, static x => Say(x, 2), end.Token);
        Assert.Equal(2, await this.Ask());
        await end.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => next);
        Assert.False(File.Exists(path));
        File.Delete(path + ".lock");
    }

    private static async Task Say(Stream pipe, byte what)
    {
        using (pipe)
        {
            await pipe.WriteAsync(new[] { what }, Token);
        }
    }

    // What the holder says; null where nobody is there.
    private async Task<int?> Ask()
    {
        using var pipe = ProjectPipe.Connect(this.Name, Token, out _);
        var said = new byte[1];
        return pipe is null ? null : await pipe.ReadAsync(said, Token) == 1 ? said[0] : -1;
    }
}
