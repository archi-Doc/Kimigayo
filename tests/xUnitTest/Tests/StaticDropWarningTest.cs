// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Xunit;

namespace XunitTest;

/// <summary>SPEC 17.5.5: a static Field whose Type can run a `drop` declared outside Kimi, which the end of the program does not run (22.4.3), gets one
/// Warning at its declaration, with the first such `drop` that the walk over its parts meets as its related location. The Type as it is written decides, not
/// the value, and what it does not show is passed by.</summary>
public class StaticDropWarningTest
{
    private const string Drop = "drop => Console.writeLine(\"log\")";

    // The Types of the forms: a Log and what holds one, each `drop` with a text of its own.
    private const string Types = "struct Log\n    public let id: i32\n    public init(id: i32) => self.id = id\n    " + Drop + "\n" +
        "struct Mark\n    public init() => ()\n    drop => ()\n" +
        "struct Holder\n    let log: Log = Log.init(1)\n    public init() => ()\n" +
        "open struct Base\n    public init() => ()\n    drop => Console.writeLine(\"base\")\nstruct Sub : Base\n    public init() : base() => ()\n" +
        "open struct Plain\n    public init() => ()\nstruct Loud : Plain\n    public init() : base() => ()\n    drop => Console.writeLine(\"loud\")\n" +
        "enum State\n    Idle\n    Open(Log)\n" +
        "struct Box<T>\n    let at: raw/T = null\n    public init() => ()\n    drop => Console.writeLine(\"box\")\n" +
        "struct Tag<T>\n    public init() => ()\nalias Diary = Log\n";

    [Theory]
    [InlineData("public let log: Log = Log.init(7)", Drop)]
    [InlineData("public var log: Log = Log.init(7)", Drop)]
    [InlineData("public var log: Option<Log> = .None", Drop)] // The Type, not the value.
    [InlineData("public var state: State = .Idle", Drop)]
    [InlineData("public let pair: (i32, Log) = (1, Log.init(2))", Drop)]
    [InlineData("public let logs: [2 of Log] = [Log.init(1), Log.init(2)]", Drop)]
    [InlineData("public let holder: Holder = Holder.init()", Drop)]
    [InlineData("public let sub: Sub = Sub.init()", "drop => Console.writeLine(\"base\")")]
    [InlineData("public let mark: Mark = Mark.init()", "drop => ()")]
    [InlineData("public var logs: Array<Log> = []", Drop)]
    [InlineData("public var logs: Dictionary<i32, Log> = [:]", Drop)]
    [InlineData("public var rest: Option<ArrayOwningIterator<Log>> = .None", Drop)] // Through a `drop` of Kimi's own (SPEC 4.9.6).
    [InlineData("public let log: obj/Log = Log.init(1)@obj", Drop)]
    [InlineData("public let log: rc/Log = Log.init(1)@rc", Drop)]
    [InlineData("public let item: obj/Base = Sub.init()@obj@obj/Base", "drop => Console.writeLine(\"base\")")]
    [InlineData("public let log: Diary = Log.init(1)", Drop)]
    [InlineData("public let box: Box<i32> = Box<i32>.init()", "drop => Console.writeLine(\"box\")")]
    [InlineData("public let pair: (Mark, Log) = (Mark.init(), Log.init(1))", "drop => ()")] // Two, one Warning, with the first of the walk.
    [InlineData("public var log: Log = Log.init(1)\n        set(value: Log)\n            storage = value@move", Drop)]
    public void AStaticWhoseTypeShowsADropIsWarnedAbout(string field, string drop)
    {
        var source = Of(field);
        var record = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.StaticNotDestroyed_Kd), Kimi.Diagnostics.DiagnosticSeverity.Warning), (record.Code, record.Severity));
        Assert.Equal(field["public ".Length..], source.Substring(record.Span!.Value.Start, record.Span.Value.Length)); // As every record of a declaration.
        var related = Assert.Single(record.Related!);
        Assert.Equal(("declaration", "this `drop` does not run"), (related.Role, related.Label));
        Assert.Equal(drop, source.Substring(related.Span!.Value.Start, related.Span.Value.Length));
    }

    [Theory]
    [InlineData("public var count: i32 = 0")]
    [InlineData("public var names: Array<string> = [\"a\"]")] // Kimi's own destruction alone.
    [InlineData("public var text: Text.HeapBuffer = Text.heap(16)")]
    [InlineData("public let none: [0 of Log] = []")]
    [InlineData("public var at: raw/Log = null")]
    [InlineData("public let tag: Tag<Log> = Tag<Log>.init()")] // It stores none.
    [InlineData("public var act: () -> i32 = App.make(Log.init(1))\n    func make(log: Log) -> (() -> i32) => func [log@move] () -> i32 => log.id")] // SPEC 16.3.1: an environment that the Type does not show.
    [InlineData("public let item: obj/Plain = Loud.init()@obj@obj/Plain")] // SPEC 16.3.3: a Type derived from the View Target, likewise.
    [InlineData("public computed fresh: Log\n        get() => Log.init(1)")] // No storage.
    public void AStaticWhoseTypeShowsNoDropIsNotWarnedAbout(string field) => Assert.Equal("clean", DiagnosticCorpus.RecordProfile(Of(field), "Application"));

    // SPEC 22.4.4: a generic container's static is judged as it is written, once for all its keys: its Type parameter and a projection show nothing.
    [Fact]
    public void AGenericContainersStaticIsJudgedAsWritten()
    {
        const string Source = Types + "contract Source\n    associate Item\nstruct Logs\n    Self is Source\n    associate Source.Item is Log\n" +
            "struct Cache<T>\n    T is Source\n    T is Owned\n    T.(Source).Item is Owned\n    public group Shared\n        public var log: Log = Log.init(1)\n" +
            "        public var key: Option<T> = .None\n        public var item: Option<T.(Source).Item> = .None\n" +
            "struct More\n    Self is Source\n    associate Source.Item is i32\n" +
            "public func main() => Console.writeLine(\"\\(Cache<Logs>.Shared.log.id) \\(Cache<More>.Shared.log.id)\")\n";
        Assert.Equal(["StaticNotDestroyed_Kd 41:16 var log: Log = Log.init(1), this `drop` does not run"], DiagnosticCorpus.LocatedRecords(Source));
    }

    // SPEC 23.1.2: the Warning is independent of an Error: of the static's initializer, whose Type stands, and elsewhere; a Type that Binding refused shows none.
    [Theory]
    [InlineData("public let log: Log = Log.init(\"a\")", "()", "1*NoApplicableOverload_Kd 1*StaticNotDestroyed_Kd")]
    [InlineData("public let log: Log = Log.init(1)", "_ = missing", "1*StaticNotDestroyed_Kd 1*UnresolvedBinding_Kd")]
    [InlineData("public let log: Logg = Log.init(1)", "()", "1*UnresolvedBinding_Kd")]
    public void AnErrorBesideItStands(string field, string body, string expected)
        => Assert.Equal(expected, DiagnosticCorpus.RecordProfile(Of(field).Replace("main() => ()", "main() => " + body, StringComparison.Ordinal), "Application"));

    // The walk's bound (MirTypes.Bound): a `drop` more than 32 Types below the static's gets no Warning, and the program is the same.
    [Theory]
    [InlineData(32, "1*StaticNotDestroyed_Kd")]
    [InlineData(33, "clean")]
    public void ADropPastTheWalksBoundIsNotShown(int depth, string expected)
    {
        var (type, value) = ("Log", "Log.init(1)");
        for (var i = 0; i < depth; i++)
        {
            (type, value) = ($"({type}, i32)", $"({value}, 1)");
        }

        Assert.Equal(expected, DiagnosticCorpus.RecordProfile(Of($"public let deep: {type} = {value}"), "Application"));
    }

    private static string Of(string field) => Types + "group App\n    " + field + "\npublic func main() => ()\n";
}
