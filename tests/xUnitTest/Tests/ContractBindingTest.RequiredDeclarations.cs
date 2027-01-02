// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Checking;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

// SPEC 8.6.3, 11.9, 23.3 (Q-1974): the record of an unmet requirement holds the declaration to write, whole, in the words of the Contract; a part that the conforming Type cannot write
// so is its Type there. Put into the Type with a body, it ends the record.
public partial class ContractBindingTest
{
    private const string Money = "struct Money\n    Self is Addable<Money>\n    associate Addable<Money>.Output is Money\n    public init() => ()\n";
    private const string Mapper = "public group Lib\n    public contract Mapper<V>\n        func map<F>(self: ref/Self, step: ref/F) -> V\n            F is Callable<ref, (V) -> V>\n                effect confined\n";
    private const string Mailer = "public group Lib\n    public contract Mailer\n        func send(\n            self: uniq/Self,\n            to: string, // who\n            body: string\n        ) -> bool\n";
    private const string Net = "public group Net\n    public alias Id = i64\n    public contract Sized\n    public struct Packet\n        public init() => ()\n    public contract ";
    private const string Word = "struct Words {origin source}\n    Self is Reader\n    associate Reader.Item is ref{source}/string\n    let text: ref{source}/string\n    public init(text: ref{source}/string) => self.text = text\n";

    // Each program ends with the conforming Type, and every requirement that it lacks is one of the lines.
    [Theory]
    [InlineData("struct Point\n    Self is Equatable\n", "func equals(self: ref/Self, other: ref/Self) -> bool")]
    [InlineData("struct Down\n    Self is Iterator\n    associate Iterator.Item is i32\n", "func next(self: uniq/Self) -> Option<i32>")]
    [InlineData(Money, "func added(self: ref/Self, right: ref/Money) -> Money")]
    [InlineData("struct Count\n    Self is BufferWriter\n", "func reserve(self: uniq/Self, minimum: isize) -> Result<WriteWindow, BufferFull>")] // Its effect clause is no clause of an implementation.
    [InlineData("contract Store<K, V>\n    associate Found\n    func find(self: ref/Self, key: ref/K, other: V) -> Self.Found\nstruct Box<K>\n    Self is Store<Array<K>, K>\n    associate Store<Array<K>, K>.Found is Option<K>\n", "func find(self: ref/Self, key: ref/Array<K>, other: K) -> Option<K>")]
    [InlineData("contract Visitor<V>\n    unsafe func visit<T is Utf8Format>(self: uniq/Self, value: ref/T, to as last: V ! loud: bool) -> bool\nstruct Box<T>\n    Self is Visitor<i32>\n", "unsafe func visit<T is Utf8Format>(self: uniq/Self, value: ref/T, to as last: i32 ! loud: bool) -> bool")]
    [InlineData(Net + "Sink\n        func put(self, packet: ref/Packet, id: Id) -> bool\nstruct Log\n    Self is Net.Sink\n", "func put(self, packet: ref/Net.Packet, id: i64) -> bool")]
    [InlineData("contract Runner<F>\n    func run(self: ref/Self, step: ref/F, size: [2 of i32]) -> F?\nstruct Loop\n    Self is Runner<(i32, i32) -> i32>\n", "func run(self: ref/Self, step: ref/((i32, i32) -> i32), size: [2 of i32]) -> ((i32, i32) -> i32)?")]
    [InlineData("contract Link\n    func join(self: ref/Self, x: ref/string, y: ref/string) -> ref{y}/string\n        x outlives y\nstruct Chain\n    Self is Link\n", "func join(self: ref/Self, x: ref/string, y: ref/string) -> ref{y}/string\n    x outlives y")]
    [InlineData("contract Link<K>\n    func pick {origin a} (self: ref/Self, x: ref{a}/K, y: ref{a}/K) -> ref{a}/K\nstruct Chain\n    Self is Link<i32>\n", "func pick {origin a} (self: ref/Self, x: ref{a}/i32, y: ref{a}/i32) -> ref{a}/i32")]
    [InlineData("contract Reader\n    associate Item\n    func read(self: ref/Self, from: ref/string) -> Self.Item\n" + Word, "func read(self: ref/Self, from: ref/string) -> ref{source}/string")]
    [InlineData("struct Names\n    Self is LendingIterator\n    associate LendingIterator.LentItem{origin step} is ref{step}/string\n", "func next(self: uniq/Self) -> Option<ref{self}/string>")]
    [InlineData(Mapper + "struct Twice\n    Self is Lib.Mapper<i32>\n", "func map<F>(self: ref/Self, step: ref/F) -> i32\n    F is Callable<ref, (i32) -> i32>\n        effect confined")]
    [InlineData(Mailer + "struct Smtp\n    Self is Lib.Mailer\n", "func send(\n    self: uniq/Self,\n    to: string, // who\n    body: string\n) -> bool")]
    [InlineData("contract Counted<T>\n    property count: i32 has get\n    property title: Array<T> has get, set\nstruct Shelf\n    Self is Counted<string>\n", "computed count: i32\n    get()", "computed title: Array<string>\n    get()\n    set(value: Array<string>)")]
    [InlineData("contract Labelled<K>\n    property item: ref/string\n        get(self: ref/Self)\n        set(self: uniq/Self, value: K)\nstruct Tag\n    Self is Labelled<i32>\n", "computed item: ref/string\n    get(self: ref/Self)\n    set(self: uniq/Self, value: i32)")]
    [InlineData("contract Converter<T>\n    func convert(self: ref/Self, value: ref/T) -> bool\ncontract Both: Converter<i32>, Converter<string>\nstruct Any\n    Self is Both\n", "func convert(self: ref/Self, value: ref/i32) -> bool", "func convert(self: ref/Self, value: ref/string) -> bool")] // Two instances below one clause.
    [InlineData("struct G<T>\n    public contract K\n        func read(self: ref/Self, x: T) -> Option<T>\n    Self is G<string>.K\n", "func read(self: ref/Self, x: string) -> Option<string>")] // The Contract's T is the Type's, and the reference gives another.
    [InlineData("public contract Into<K>\npublic struct Out<T>\n    public struct In\npublic group Net\n    public struct Pack<T>\n    public contract Sink<K>\n        func put<T is Into<K> and Copy>(self: uniq/Self, one: ref/T, two: Out<K>.In, three: Pack<K>) -> bool\nstruct Log\n    Self is Net.Sink<i32>\n", "func put<T is Into<i32> and Copy>(self: uniq/Self, one: ref/T, two: Out<i32>.In, three: Net.Pack<i32>) -> bool")]
    [InlineData("contract Wants<A>\n    func f<I is Iterator>(self: ref/Self, from: uniq/I, x: I.Item) -> bool\n        I.Item is A\nstruct Cell\n    Self is Wants<Array<i32>>\n", "func f<I is Iterator>(self: ref/Self, from: uniq/I, x: I.Item) -> bool\n    I.Item is Array<i32>")] // A projection of a slot of its own.
    [InlineData("contract Source<K>\n    func read(self: ref/Self, other: ref/K) -> Option<K>\nstruct Cell<T>\n    Self is Source<T> when T is Copy\n", "func read(self: ref/Self, other: ref/T) -> Option<T>")]
    public void AnUnmetRequirementsRecordHoldsTheDeclarationToWrite(string source, params string[] lines)
    {
        source = source.Replace("\n", "\r\n", StringComparison.Ordinal); // The line ends are the Contract's file's.
        Assert.Equal(lines.Select(static x => "public " + x), Declarations(source));
        var indentation = source.Contains(" when ", StringComparison.Ordinal) ? 8 : 4;
        Assert.Equal("clean", DiagnosticCorpus.RecordProfile(source + string.Concat(lines.Select(x => WithBody("public " + x, indentation)))));
    }

    // A Type is whole however long it is, and the facts beside it keep their bounds.
    [Fact]
    public void ADeclarationIsNeverCut()
    {
        const string Long = "Result<Dictionary<string, Array<Option<Result<Array<string>, Dictionary<i64, string>>>>>, Dictionary<string, Array<Option<Result<Array<string>, Dictionary<i64, string>>>>>>";
        const string Source = "contract Sink<K>\n    func put(self: uniq/Self, value: ref/K) -> bool\nstruct Log\n    Self is Sink<" + Long + ">\n";
        var line = $"public func put(self: uniq/Self, value: ref/{Long}) -> bool";
        Assert.Equal(new DiagnosticValue("declaration", DiagnosticValueKind.Declaration, line), Assert.Single(DiagnosticCorpus.Check(Source, "Library").Diagnostics).Reason![^1]);
        Assert.Equal("clean", DiagnosticCorpus.RecordProfile(Source + WithBody(line, 4)));
    }

    // What is there and does not fit gives way to the line: a result, an access, a Property's Type.
    [Theory]
    [InlineData("struct Point\n    Self is Equatable\n", "public func equals(self: ref/Self, other: ref/Self) -> i32 => 1", "public func equals(self: ref/Self, other: ref/Self) -> bool")]
    [InlineData("struct Point\n    Self is Equatable\n", "func equals(self: ref/Self, other: ref/Self) -> bool => true", "public func equals(self: ref/Self, other: ref/Self) -> bool")]
    [InlineData("contract Sized\n    property size: i32 has get\nstruct Point\n    Self is Sized\n", "public computed size: string\n        get() => \"\"", "public computed size: i32\n    get()")]
    public void TheDeclarationStandsInThePlaceOfTheOneThatIsThere(string source, string member, string line)
    {
        var record = Assert.Single(DiagnosticCorpus.Check(source + "    " + member + "\n", "Library").Diagnostics);
        Assert.Equal(nameof(Kimi.DiagnosticCode.IncompatibleContractImplementation_Kd), record.Code);
        Assert.Equal(["reason", "requirement", "declaration"], record.Reason!.Select(static x => x.Name));
        Assert.Equal(line, record.Reason![^1].Value);
        Assert.Equal("clean", DiagnosticCorpus.RecordProfile(source + WithBody(line, 4)));
    }

    // An associated Type without a Type stays one of Self: what it asks for is its own record's.
    [Theory]
    [InlineData("struct Down\n    Self is Iterator\n", "public func next(self: uniq/Self) -> Option<Self.Item>")]
    [InlineData("struct Shelf\n    Self is Indexable<isize>\n", "public func index(self: ref/Self, key: ref/isize) -> ref{self}/Self.Element")]
    public void AnOpenAssociatedTypeStaysOneOfSelf(string source, string line)
    {
        Assert.Equal([line], Declarations(source));
        Assert.Equal("1*AssociatedTypeInferenceFailed_Kd", DiagnosticCorpus.RecordProfile(source + WithBody(line, 4)));
    }

    // No declaration where a Name of it would be another one in the conforming Type, or none: a slot, an input or a nested Type takes it, the program's own Result hides the library's, a
    // clause names a Contract beside the requirement's; nor where a base has the Name, and for several candidates.
    [Theory]
    [InlineData("contract Foldable\n    associate Item\n    func fold<T>(self: ref/Self, start: T, last: ref/Self.Item) -> T\nstruct Shelf<T>\n    Self is Foldable\n    associate Foldable.Item is T\n")]
    [InlineData("struct T\ncontract Foldable<K>\n    func fold<T>(self: ref/Self, start: T, last: ref/K) -> T\nstruct Shelf\n    Self is Foldable<T>\n")]
    [InlineData("contract Reader\n    associate Item\n    func read(self: ref/Self, source: ref/string) -> Self.Item\n" + Word)]
    [InlineData("struct Packet\ncontract Sink\n    func put(self: uniq/Self, packet: ref/Packet) -> bool\nstruct Log\n    Self is Sink\n    public struct Packet\n")]
    [InlineData("contract Loader<K>\n    func load(self: ref/Self) -> K\nstruct Result\nstruct Disk\n    Self is Loader<Kimi.Result<i32, string>>\n")]
    [InlineData(Net + "Sink\n        func put<T is Sized>(self, packet: ref/T) -> bool\nstruct Log\n    Self is Net.Sink\n")]
    [InlineData("contract Named\n    func name(self: ref/Self) -> string\nopen struct Animal\n    public init() => ()\n    public func name(self: ref/Self) -> i32 => 1\nstruct Dog: Animal\n    Self is Named\n    public init(): base() => ()\n")]
    [InlineData("open struct Animal\n    public init() => ()\n    public func equals(self: ref/Self, other: ref/Self) -> bool => true\nstruct Dog: Animal\n    Self is Equatable\n    public init(): base() => ()\n")]
    [InlineData("contract C\n    func one(self: ref/Self, x: i32) -> i32\nstruct S<T>\n    Self is C when T is i32\n    public func one(self: ref/Self, x: i32) -> i32 => 1\n    public func one(self: ref/Self, x: T) -> i32 => 2\n")]
    public void ADeclarationThatWouldSayAnotherThingIsNotGiven(string source)
    {
        Assert.Contains(DiagnosticCorpus.Check(source, "Library").Diagnostics, static x => x.Related?.Any(static y => y.Role == "requirement") == true);
        Assert.Empty(Declarations(source));
    }

    // A Contract of a dependency gives its line; where the line would name a root Type of the dependency, which the Type finds by no Name alone, there is none.
    [Fact]
    public void ADependencysContractGivesItsDeclaration()
    {
        const string Library = "public struct Order\n    public init() => ()\npublic contract Store<K>\n    func save(self: uniq/Self, key: ref/K, note: Option<string>) -> bool\npublic contract Shop\n    func save(self: uniq/Self, order: ref/Order) -> bool\n";
        const string Root = "public func main() => ()\nstruct Memory\n    Self is Lib.Store<i32>\n    public init() => ()\n";
        const string Line = "public func save(self: uniq/Self, key: ref/i32, note: Option<string>) -> bool";
        Assert.Equal([Line], Lines(Root));
        Assert.True(ModuleBindingTest.Create(Root + WithBody(Line, 4), Library).Check());
        Assert.Empty(Lines(Root.Replace("Store<i32>", "Shop", StringComparison.Ordinal)));

        static string[] Lines(string root)
        {
            var c = ModuleBindingTest.Create(root, Library);
            Assert.False(c.Check());
            return Declarations(c.Diagnostics.Finalize(DiagnosticPartition.Input, DiagnosticPartition.Emission).Diagnostics);
        }
    }

    private static string[] Declarations(string source) => Declarations(DiagnosticCorpus.Check(source, "Library").Diagnostics);

    private static string[] Declarations(IEnumerable<CheckDiagnostic> records) => [.. records.SelectMany(static x => x.Reason ?? []).Where(static x => x.Name == "declaration").Select(static x => x.Value)];

    // A declaration as a member with a body at `indentation`: behind the header's last line, or on a line below the clauses; behind each accessor.
    private static string WithBody(string declaration, int indentation)
    {
        const string Body = "$abort(\"\")";
        var lines = declaration.Split('\n').ToList();
        if (lines[0].StartsWith("public computed ", StringComparison.Ordinal))
        {
            lines = [lines[0], .. lines[1..].Select(static x => x + " => " + Body)];
        }
        else if (lines.Count == 1 || lines[^1][0] == ')')
        {
            lines[^1] += " => " + Body;
        }
        else
        {
            lines.Add("    " + Body);
        }

        return string.Concat(lines.Select(x => new string(' ', indentation) + x + "\n"));
    }
}
