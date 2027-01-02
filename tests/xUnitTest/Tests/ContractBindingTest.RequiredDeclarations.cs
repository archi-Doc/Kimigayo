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
    private const string Shop = "struct Shop\n    Self is Lender\n    associate Lender.View{origin a} is ref{a}/string\n";
    private const string Mapper = "public group Lib\n    public contract Mapper<V>\n        func map<F>(self: ref/Self, step: ref/F) -> V\n            F is Callable<ref, (V) -> V>\n                effect confined\n";
    private const string Mailer = "public group Lib\n    public contract Mailer\n        func send(\n            self: uniq/Self,\n            to: string, // who\n            body: string\n        ) -> bool\n";
    private const string Net = "public group Net\n    public alias Id = i64\n    public contract Sized\n    public struct Packet\n        public init() => ()\n    public contract ";
    private const string View = "public group Net\n    public struct View {origin s}\n        public let text: ref{s}/string\n        public init(text: ref{s}/string) => self.text = text\n    public contract ";
    private const string Word = "struct Words {origin source}\n    Self is Reader\n    associate Reader.Item is ref{source}/string\n    let text: ref{source}/string\n    public init(text: ref{source}/string) => self.text = text\n";

    // Each program ends with the conforming Type, and every requirement that it lacks is one of the lines.
    [Theory]
    [InlineData("struct Point\n    Self is Equatable\n", "public func equals(self: ref/Self, other: ref/Self) -> bool")]
    [InlineData("struct Down\n    Self is Iterator\n    associate Iterator.Item is i32\n", "public func next(self: uniq/Self) -> Option<i32>")]
    [InlineData(Money, "public func added(self: ref/Self, right: ref/Money) -> Money")]
    [InlineData("struct Count\n    Self is BufferWriter\n", "public func reserve(self: uniq/Self, minimum: isize) -> Result<WriteWindow, BufferFull>")] // Its effect clause is no clause of an implementation.
    [InlineData("contract Store<K, V>\n    associate Found\n    func find(self: ref/Self, key: ref/K, other: V) -> Self.Found\nstruct Box<K>\n    Self is Store<Array<K>, K>\n    associate Store<Array<K>, K>.Found is Option<K>\n", "internal func find(self: ref/Self, key: ref/Kimi.Array<K>, other: K) -> Kimi.Option<K>")]
    [InlineData("contract Visitor<V>\n    unsafe func visit<T is Utf8Format>(self: uniq/Self, value: ref/T, to as last: V ! loud: bool) -> bool\nstruct Box<T>\n    Self is Visitor<i32>\n", "internal unsafe func visit<T is Utf8Format>(self: uniq/Self, value: ref/T, to as last: i32 ! loud: bool) -> bool")]
    [InlineData(Net + "Sink\n        func put(self, packet: ref/Packet, id: Id) -> bool\nstruct Log\n    Self is Net.Sink\n", "public func put(self, packet: ref/Net.Packet, id: i64) -> bool")]
    [InlineData("contract Runner<F>\n    func run(self: ref/Self, step: ref/F, size: [2 of i32]) -> F?\nstruct Loop\n    Self is Runner<(i32, i32) -> i32>\n", "internal func run(self: ref/Self, step: ref/((i32, i32) -> i32), size: [2 of i32]) -> ((i32, i32) -> i32)?")]
    [InlineData("contract Link\n    func join(self: ref/Self, x: ref/string, y: ref/string) -> ref{y}/string\n        x outlives y\nstruct Chain\n    Self is Link\n", "internal func join(self: ref/Self, x: ref/string, y: ref/string) -> ref{y}/string\n    x outlives y")]
    [InlineData("contract Link<K>\n    func pick {origin a} (self: ref/Self, x: ref{a}/K, y: ref{a}/K) -> ref{a}/K\nstruct Chain\n    Self is Link<i32>\n", "internal func pick {origin a} (self: ref/Self, x: ref{a}/i32, y: ref{a}/i32) -> ref{a}/i32")]
    [InlineData("contract Reader\n    associate Item\n    func read(self: ref/Self, from: ref/string) -> Self.Item\n" + Word, "internal func read(self: ref/Self, from: ref/string) -> ref{source}/string")]
    [InlineData("struct Names\n    Self is LendingIterator\n    associate LendingIterator.LentItem{origin step} is ref{step}/string\n", "public func next(self: uniq/Self) -> Option<ref{self}/string>")]
    [InlineData(Mapper + "struct Twice\n    Self is Lib.Mapper<i32>\n", "public func map<F>(self: ref/Self, step: ref/F) -> i32\n    F is Callable<ref, (i32) -> i32>\n        effect confined")]
    [InlineData(Mailer + "struct Smtp\n    Self is Lib.Mailer\n", "public func send(\n    self: uniq/Self,\n    to: string, // who\n    body: string\n) -> bool")]
    [InlineData("contract Counted<T>\n    property count: i32 has get\n    property title: Array<T> has get, set\nstruct Shelf\n    Self is Counted<string>\n", "internal computed count: i32\n    get()", "internal computed title: Array<string>\n    get()\n    set(value: Array<string>)")]
    [InlineData("contract Front\n    associate Item\n    property front: Self.Item has get\n    property rest: Item has get\nstruct Line\n    Self is Front\n    associate Front.Item is i32\n", "internal computed front: i32\n    get()", "internal computed rest: i32\n    get()")]
    [InlineData("contract Labelled<K>\n    property item: ref/string\n        get(self: ref/Self)\n        set(self: uniq/Self, value: K)\nstruct Tag\n    Self is Labelled<i32>\n", "internal computed item: ref/string\n    get(self: ref/Self)\n    set(self: uniq/Self, value: i32)")]
    [InlineData("contract Converter<T>\n    func convert(self: ref/Self, value: ref/T) -> bool\ncontract Both: Converter<i32>, Converter<string>\nstruct Any\n    Self is Both\n", "internal func convert(self: ref/Self, value: ref/i32) -> bool", "internal func convert(self: ref/Self, value: ref/string) -> bool")] // Two instances below one clause.
    [InlineData("struct G<T>\n    public contract K\n        func read(self: ref/Self, x: T) -> Option<T>\n    Self is G<string>.K\n", "internal func read(self: ref/Self, x: string) -> Option<string>")] // The Contract's T is the Type's, and the reference gives another.
    [InlineData("public contract Into<K>\npublic struct Out<T>\n    public struct In\npublic group Net\n    public struct Pack<T>\n    public contract Sink<K>\n        func put<T is Into<K> and Copy>(self: uniq/Self, one: ref/T, two: Out<K>.In, three: Pack<K>) -> bool\nstruct Log\n    Self is Net.Sink<i32>\n", "public func put<T is Into<i32> and Copy>(self: uniq/Self, one: ref/T, two: Out<i32>.In, three: Net.Pack<i32>) -> bool")]
    [InlineData(View + "Screen\n        func draw(self: uniq/Self, view: ref/View, one: View, all: ref/Array<View>, step: (View) -> bool) -> bool\nstruct Window\n    Self is Net.Screen\n", "public func draw(self: uniq/Self, view: ref/Net.View, one: Net.View, all: ref/Array<Net.View>, step: (Net.View) -> bool) -> bool")] // An Origin that is omitted stays so.
    [InlineData(View + "Shown\n        func view<F is Callable<(View) -> bool>>(self: ref/Self, step: F) -> View\nstruct Window\n    Self is Net.Shown\n", "public func view<F is Callable<(Net.View) -> bool>>(self: ref/Self, step: F) -> Net.View")]
    [InlineData("contract Checks\n    func all<length N>(self: ref/Self, names: ref/[N of ref/string]) -> bool\nstruct Rules\n    Self is Checks\n", "internal func all<length N>(self: ref/Self, names: ref/[N of ref/string]) -> bool")]
    [InlineData("public group Net\n    public let Size: isize = 4\n    public contract Sink\n        func put(self: uniq/Self, one: [Size of i32]) -> bool\nstruct Log\n    Self is Net.Sink\n", "public func put(self: uniq/Self, one: [4 of i32]) -> bool")]
    [InlineData("struct Out<T>\n    public struct In\n    public struct Box<U>\n    public contract Sink\n        func put(self: uniq/Self, one: In, two: Box<string>) -> bool\nstruct Log\n    Self is Out<i32>.Sink\n", "internal func put(self: uniq/Self, one: Out<i32>.In, two: Out<i32>.Box<string>) -> bool")]
    [InlineData("struct Packet\ncontract Sink\n    func put(self: uniq/Self, packet: ref/Packet) -> bool\npublic struct Log\n    Self is Sink\n", "internal func put(self: uniq/Self, packet: ref/Packet) -> bool")] // No wider than what it names (SPEC 9.4.4, 9.4.6).
    [InlineData("contract Sink<K>\n    func put(self: uniq/Self, value: K) -> bool\nstruct Log\n    Self is Sink<ref{origin k}/string>\n", "internal func put(self: uniq/Self, value: ref{k}/string) -> bool")]
    [InlineData("contract Looker<s/T>\n    func look(self: ref/Self, value: s/T) -> bool\nstruct Eye\n    Self is Looker<ref{static}/string>\n", "internal func look(self: ref/Self, value: ref{static}/string) -> bool")]
    [InlineData("contract Lender\n    associate View{origin a}\n    func all(self: ref/Self, step: (at: i32, of: i32, item: ref/string) -> Self.View{item}) -> bool\n" + Shop, "internal func all(self: ref/Self, step: (at: i32, of: i32, item: ref/string) -> ref{item}/string) -> bool")] // An input of a nested signature.
    [InlineData("contract Lender\n    associate View{origin a}\n    func one(self: ref/Self, step: (item: ref/string) -> Self.View{item}) -> bool\n    func any<F is Callable<(at: i32, of: i32, item: ref/string) -> Self.View{item}>>(self: ref/Self, step: F) -> bool\n    func inner(self: ref/Self, step: (at: i32, of: i32, show: (n: i32, m: i32, item: ref/string) -> Self.View{item}) -> bool) -> bool\n    func outer(self: ref/Self, step: (at: i32, of: i32, item: ref/string, show: (n: i32) -> Self.View{item}) -> bool) -> bool\n    func longer {origin k} (self: ref/Self, x: ref{k}/string, y: ref{k}/string) -> Self.View{k}\n    property step: (at: i32, of: i32, item: ref/string) -> Self.View{item} has get\n" + Shop, "internal computed step: (at: i32, of: i32, item: ref/string) -> ref{item}/string\n    get()", "internal func one(self: ref/Self, step: (item: ref/string) -> ref{item}/string) -> bool", "internal func any<F is Callable<(at: i32, of: i32, item: ref/string) -> ref{item}/string>>(self: ref/Self, step: F) -> bool", "internal func inner(self: ref/Self, step: (at: i32, of: i32, show: (n: i32, m: i32, item: ref/string) -> ref{item}/string) -> bool) -> bool", "internal func outer(self: ref/Self, step: (at: i32, of: i32, item: ref/string, show: (n: i32) -> ref{item}/string) -> bool) -> bool", "internal func longer {origin k} (self: ref/Self, x: ref{k}/string, y: ref{k}/string) -> ref{k}/string")]
    [InlineData("contract Looker<s/T>\n    func named(self: ref/Self, step: (text: ref/string) -> s/string) -> bool\n    func tied(self: ref/Self, step: {origin q} (a: s{q}/i32, b: s{q}/i32) -> bool) -> bool\nstruct Eye\n    Self is Looker<ref{static}/string>\n", "internal func named(self: ref/Self, step: (text: ref/string) -> ref{text}/string) -> bool", "internal func tied(self: ref/Self, step: {origin q} (a: ref{q}/i32, b: ref{q}/i32) -> bool) -> bool")]
    [InlineData("contract Loader<K>\n    func load(self: ref/Self, from: ref/string) -> Result<K, Option<string>>\nstruct Disk\n    public struct Result\n    Self is Loader<Kimi.Result<i32, string>>\n", "internal func load(self: ref/Self, from: ref/string) -> Kimi.Result<Kimi.Result<i32, string>, Option<string>>")]
    [InlineData("contract Wants<A>\n    func f<I is Iterator>(self: ref/Self, from: uniq/I, x: I.Item) -> bool\n        I.Item is A\nstruct Cell\n    Self is Wants<Array<i32>>\n", "internal func f<I is Iterator>(self: ref/Self, from: uniq/I, x: I.Item) -> bool\n    I.Item is Kimi.Array<i32>")] // A projection of a slot of its own.
    [InlineData("contract Source<K>\n    func read(self: ref/Self, other: ref/K) -> Option<K>\nstruct Cell<T>\n    Self is Source<T> when T is Copy\n", "internal func read(self: ref/Self, other: ref/T) -> Option<T>")]
    public void AnUnmetRequirementsRecordHoldsTheDeclarationToWrite(string source, params string[] lines)
    {
        source = source.Replace("\n", "\r\n", StringComparison.Ordinal); // The line ends are the Contract's file's.
        Assert.Equal(lines, Declarations(source));
        var indentation = source.Contains(" when ", StringComparison.Ordinal) ? 8 : 4;
        Assert.Equal("clean", DiagnosticCorpus.RecordProfile(source + string.Concat(lines.Select(x => WithBody(x, indentation)))));
    }

    // A Type is whole however long it is, and the facts beside it keep their bounds.
    [Fact]
    public void ADeclarationIsNeverCut()
    {
        const string Half = "Kimi.Dictionary<string, Kimi.Array<Kimi.Option<Kimi.Result<Kimi.Array<string>, Kimi.Dictionary<i64, string>>>>>";
        const string Long = "Kimi.Result<" + Half + ", " + Half + ">";
        const string Source = "contract Sink<K>\n    func put(self: uniq/Self, value: ref/K) -> bool\nstruct Log\n    Self is Sink<" + Long + ">\n";
        var line = $"internal func put(self: uniq/Self, value: ref/{Long}) -> bool";
        Assert.Equal(new DiagnosticValue("declaration", DiagnosticValueKind.Declaration, line), Assert.Single(DiagnosticCorpus.Check(Source, "Library").Diagnostics).Reason![^1]);
        Assert.Equal("clean", DiagnosticCorpus.RecordProfile(Source + WithBody(line, 4)));
    }

    // A Type past the limits of a display gives no declaration, and its record stays.
    [Fact]
    public void ATypePastTheDisplaysLimitsGivesNone()
    {
        var deep = string.Concat(Enumerable.Repeat("Option<", 70)) + "i32" + new string('>', 70);
        Assert.Equal("requirement", Assert.Single(Assert.Single(DiagnosticCorpus.Check("contract Sink<K>\n    func put(self: uniq/Self, value: ref/K) -> bool\nstruct Log\n    Self is Sink<" + deep + ">\n", "Library").Diagnostics).Reason!).Name);
    }

    // What is there and does not fit gives way to the line: a result, an access, a Property's Type.
    [Theory]
    [InlineData("struct Point\n    Self is Equatable\n", "public func equals(self: ref/Self, other: ref/Self) -> i32 => 1", "public func equals(self: ref/Self, other: ref/Self) -> bool")]
    [InlineData("struct Point\n    Self is Equatable\n", "func equals(self: ref/Self, other: ref/Self) -> bool => true", "public func equals(self: ref/Self, other: ref/Self) -> bool")]
    [InlineData("contract Sized\n    property size: i32 has get\nstruct Point\n    Self is Sized\n", "public computed size: string\n        get() => \"\"", "internal computed size: i32\n    get()")]
    public void TheDeclarationStandsInThePlaceOfTheOneThatIsThere(string source, string member, string line)
    {
        var record = Assert.Single(DiagnosticCorpus.Check(source + "    " + member + "\n", "Library").Diagnostics);
        Assert.Equal(nameof(Kimi.DiagnosticCode.IncompatibleContractImplementation_Kd), record.Code);
        Assert.Equal(["reason", "requirement", "declaration"], record.Reason!.Select(static x => x.Name));
        Assert.Equal(line, record.Reason![^1].Value);
        Assert.Equal("clean", DiagnosticCorpus.RecordProfile(source + WithBody(line, 4)));
    }

    // An associated Type without a Type stays as the Contract writes it: what it asks for is its own record's.
    [Theory]
    [InlineData("struct Down\n    Self is Iterator\n", "public func next(self: uniq/Self) -> Option<Self.LentItem{self}>")]
    [InlineData("struct Shelf\n    Self is Indexable<isize>\n", "public func index(self: ref/Self, key: ref/isize) -> ref{self}/Self.Element")]
    public void AnOpenAssociatedTypeStaysOneOfSelf(string source, string line)
    {
        Assert.Equal([line], Declarations(source));
        Assert.Equal("1*AssociatedTypeInferenceFailed_Kd", DiagnosticCorpus.RecordProfile(source + WithBody(line, 4)));
    }

    // No declaration where a Name of it would be another one in the conforming Type, or none: a slot, an input, `value` or a nested Type takes it, a clause names a Contract of a generic
    // Type; where an Origin is another one there, is omitted in a part that the conformance gives, or is declared again; where a base has the Name; nor for several candidates.
    [Theory]
    [InlineData("contract Foldable\n    associate Item\n    func fold<T>(self: ref/Self, start: T, last: ref/Self.Item) -> T\nstruct Shelf<T>\n    Self is Foldable\n    associate Foldable.Item is T\n")]
    [InlineData("struct T\ncontract Foldable<K>\n    func fold<T>(self: ref/Self, start: T, last: ref/K) -> T\nstruct Shelf\n    Self is Foldable<T>\n")]
    [InlineData("contract Reader\n    associate Item\n    func read(self: ref/Self, source: ref/string) -> Self.Item\n" + Word)]
    [InlineData("struct Packet\ncontract Sink\n    func put(self: uniq/Self, packet: ref/Packet) -> bool\nstruct Log\n    Self is Sink\n    public struct Packet\n")]
    [InlineData("struct Out<T>\n    public contract Sized\n    public contract Sink\n        func put<X is Sized>(self: uniq/Self, one: ref/X) -> bool\nstruct Log\n    Self is Out<i32>.Sink\n")]
    [InlineData("contract Picker\n    func pick {origin a} (self: ref/Self, x: ref{a}/Array<ref{a}/string>, y: ref{a}/string) -> ref{a}/string\nstruct Words {origin a}\n    Self is Picker\n    let text: ref{a}/string\n    public init(text: ref{a}/string) => self.text = text\n")]
    [InlineData("struct Words {origin source}\n    public contract Reader\n        func read(self: ref/Self) -> ref{source}/string\n    public let text: ref{source}/string\n    public init(text: ref{source}/string) => self.text = text\nstruct Copyist {origin o}\n    Self is Words{o}.Reader\n    let text: ref{o}/string\n    public init(text: ref{o}/string) => self.text = text\n")]
    [InlineData("contract Looker<s/T>\n    func look(self: ref/Self, value: s/i64) -> bool\nstruct Eye\n    Self is Looker<ref{static}/string>\n")]
    [InlineData("contract Looker<s/T>\n    func third(self: ref/Self, step: (i32, i32, s/i64) -> bool) -> bool\n    func first(self: ref/Self, step: (s/i64) -> bool) -> bool\n    func given(self: ref/Self, step: (ref/string) -> s/string) -> bool\n    func inner(self: ref/Self, step: (show: (i32, i32, s/i64) -> bool) -> bool) -> bool\n    property step: (s/i64) -> bool has get\nstruct Eye\n    Self is Looker<ref{static}/string>\n")]
    [InlineData("contract Walker<K>\n    func each(self: ref/Self, step: (source: i32, item: K) -> bool) -> i32\n    func pairs(self: ref/Self, step: {origin source} (x: ref{source}/string, y: ref{source}/string) -> bool) -> i32\n    property size: i32\n        get(self: ref/Self)\n        set {origin source} (self: uniq/Self, value: Result<ref{source}/string, ref{source}/string>)\nstruct Words {origin source}\n    Self is Walker<ref{source}/string>\n    let text: ref{source}/string\n    public init(text: ref{source}/string) => self.text = text\n")]
    [InlineData("contract Looker<K>\n    func look<s/U>(self: ref/Self, value: K, other: s/U) -> bool\nstruct Eye<s/T>\n    Self is Looker<s/T>\n    let held: s/T\n    public init(held: s/T) => self.held = held@move\n")]
    [InlineData("contract Labelled<K>\n    property item: i32\n        get(self: ref/Self)\n        set(self: uniq/Self, value: K)\nstruct Tag {origin value}\n    Self is Labelled<ref{value}/string>\n    let text: ref{value}/string\n    public init(text: ref{value}/string) => self.text = text\n")]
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
        if (lines[0].Contains(" computed ", StringComparison.Ordinal))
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
