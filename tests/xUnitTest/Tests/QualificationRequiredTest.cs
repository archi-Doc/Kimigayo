// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Diagnostics;
using Kimi.Lsp;
using Xunit;

namespace XunitTest;

public class QualificationRequiredTest
{
    private const string ReceiverV = "struct V\n    public init() => ()\n    public func x(self: ref/Self) -> i32 => 2\n";

    private const string OpenedToken = "struct Family<T>\n    public group H\n        public group Token\n            public func x() -> i32 => 1\n";

    private const string OpenedValue = "struct Family<T>\n    public group H\n        public let Token: V = V.init()\n";

    private const string LocalToken = "func f() -> i32\n    let Token = V.init()\n    return Token.x()\n";

    private const string LocalSub = "struct W\n    public let Sub: V = V.init()\n    public init() => ()\nfunc f() -> i32\n    let Token = W.init()\n    return Token.Sub.x()\n";

    [Theory]
    [InlineData("group Outer\n    func marker() -> i32 => 1\n    open struct Base\n        public func marker() -> i32 => 25\n    struct Derived: Base\n        func read() -> i32 => marker()", "marker", "Self.")]
    [InlineData("open struct Base\n    protected var count: i32 = 1\nstruct Derived: Base\n    func read(self: ref/Self) -> i32 => count", "count", "self.")]
    [InlineData("struct Node\nopen struct Base\n    public struct Node\nstruct Derived: Base\n    func read(value: Node) => ()", "Node", "Self.")]
    [InlineData("struct Item\n    var count: i32 = 1\n    func read(self: ref/Self) -> i32 => count", "count", "self.")]
    [InlineData("struct Item\n    let id: i32 = 1\n    drop\n        if id == 1 => Console.writeLine(\"first\")", "id", "self.")]
    [InlineData("struct View<T> {origin source}\n    let value: ref{source}/T\n    func f(self: ref/Self) -> ref{self.source}/T => value", "value", "self.")]
    public void AContainerStopsUnqualifiedLookup(string declarations, string name, string qualifier)
    {
        var source = declarations + "\npublic func main() => ()";
        var record = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal("QualificationRequired_Kd", record.Code);
        Assert.Equal(name, source.Substring(record.Span!.Value.Start, record.Span.Value.Length));
        Assert.Contains(record.Repairs!, x => x.Kind == "Repair.Qualify" && x.Edits.Single().Text == qualifier);
        var repair = record.Repairs!.First(x => x.Edits.Single().Text == qualifier);
        Assert.Empty(DiagnosticCorpus.Check(UnnecessaryUnsafeBlockTest.Apply(source, repair.Edits)).Diagnostics);
    }

    [Fact]
    public void ExplicitQualificationAndLexicalLocalsRemainValid()
    {
        const string source = "group Outer\n    func marker() -> i32 => 1\n    open struct Base\n        public func marker() -> i32 => 25\n    struct Derived: Base\n        func read() -> i32 => Self.marker() + ::Outer.marker()\n        func local() -> i32\n            let marker = 4\n            return marker\npublic func main() => ()";
        Assert.Empty(DiagnosticCorpus.Check(source).Diagnostics);
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete);
    }

    [Theory]
    [InlineData("open struct Base<T>\n    public func marker() -> i32 => 1\nstruct Derived<U>: Base<U>\n    func read() -> i32 => marker()", "Self.")]
    [InlineData("open struct Base\n    public func marker() -> i32 => 1\nstruct Derived: Base\n    struct Nested\n        func read() -> i32 => marker()", "Derived.")]
    [InlineData("open struct Base\n    public var count: i32 = 1\nopen struct Middle: Base\nstruct Derived: Middle\n    func read(self) -> i32 => count", "self.")]
    public void GenericTransitiveAndEnclosingContainersKeepTheLookupBoundary(string declarations, string qualifier)
    {
        var source = declarations + "\npublic func main() => ()";
        var record = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal("QualificationRequired_Kd", record.Code);
        var repair = Assert.Single(record.Repairs!, x => x.Edits.Single().Text == qualifier);
        Assert.Empty(DiagnosticCorpus.Check(UnnecessaryUnsafeBlockTest.Apply(source, repair.Edits)).Diagnostics);
    }

    [Fact]
    public void OuterDeclarationsAreExplicitAlternativesOnly()
    {
        const string source = "group Outer\n    func marker() -> i32 => 1\n    open struct Base\n        public func marker() -> i32 => 25\n    struct Derived: Base\n        func read() -> i32 => marker()\npublic func main() => ()";
        var output = DiagnosticCorpus.Check(source);
        var record = Assert.Single(output.Diagnostics);
        Assert.Equal("QualificationRequired_Kd", record.Code);
        Assert.Equal(["Self.", "::Outer."], record.Repairs!.Select(static x => x.Edits.Single().Text));
        Assert.Equal(["marker", "Derived", "Value", "Inherited", "false", "Base"], record.Reason!.Select(static x => x.Value));
        Assert.Equal(["base", "declaration"], record.Related!.Select(static x => x.Role).Order(StringComparer.Ordinal));
        foreach (var repair in record.Repairs!)
        {
            Assert.Empty(repair.Verified);
            Assert.Equal([RepairCondition.UsageLegality, RepairCondition.Selection], repair.Required.Select(static x => x.Condition));
            Assert.Empty(DiagnosticCorpus.Check(UnnecessaryUnsafeBlockTest.Apply(source, repair.Edits)).Diagnostics);
        }

        var console = new DiagnosticContractTest.DiagnosticConsole();
        new Kimigayo(console).Render(new(output.Diagnostics, output.Sources), string.Empty);
        Assert.Contains(record.Message, console.Text, StringComparison.Ordinal);
        var identity = SourceIdentity.FromPath(output.Sources[record.Source].Path);
        foreach (var related in new[] { false, true })
        {
            var sent = Assert.Single(WorkspaceCheck.Place(output, [identity], identity, related)[identity]);
            Assert.Equal((record.Display!.Range, record.Code), (sent.Range, sent.Code));
        }
    }

    [Theory]
    [InlineData("group Outer\n    func marker() -> i32 => 1\n    open struct Base\n        private func marker() -> i32 => 25\n    struct Derived: Base\n        func read() -> i32 => marker()")]
    [InlineData("struct Base\nopen struct Parent<T>\nstruct Derived<T>: Parent<Base>")]
    public void InaccessibleBaseNamesAndBaseClauseArgumentsDoNotStopLookup(string declarations)
        => Assert.Empty(DiagnosticCorpus.Check(declarations + "\npublic func main() => ()").Diagnostics);

    [Fact]
    public void AStoppedTypePathDoesNotRejectAValidValuePath()
    {
        const string source = "struct Value\n    public var item: i32 = 1\nopen struct Base\n    public struct Name\nstruct Derived: Base\n    func read(Name: ref/Value) -> i32 => Name.item\npublic func main() => ()";
        Assert.Empty(DiagnosticCorpus.Check(source).Diagnostics);
    }

    [Fact]
    public void ATypeRepairHasNoUsageConditionAndRefutedArityOffersNoRepair()
    {
        const string declaration = "open struct Base\n    public struct Item<T>\nstruct Derived: Base\n    func read(x: Item<i32>) => ()\npublic func main() => ()";
        var record = Assert.Single(DiagnosticCorpus.Check(declaration).Diagnostics);
        var repair = Assert.Single(record.Repairs!);
        Assert.Equal([RepairCondition.Selection], repair.Verified);
        Assert.Empty(repair.Required);
        var wrongArity = Assert.Single(DiagnosticCorpus.Check(declaration.Replace("Item<i32>", "Item<i32, bool>", StringComparison.Ordinal)).Diagnostics);
        Assert.Equal("QualificationRequired_Kd", wrongArity.Code);
        Assert.Null(wrongArity.Repairs);
    }

    [Fact]
    public void ADeclarationFragmentSharesTheBaseBoundary()
    {
        var c = MinimalEmissionTest.Analyze("open struct Base\n    public func marker() -> i32 => 1\nstruct Derived: Base");
        c.Kotonoha.AddSource(new SourceDocument("fragment.kimi", "struct Derived\n    func read() -> i32 => marker()"));
        Assert.False(c.Bind().IsComplete);
        Assert.Contains(c.Binding.Issues, static x => x.Code == DiagnosticCode.QualificationRequired_Kd);
        Assert.False(CompilationTestHelper.Reload(c).Bind().IsComplete);
    }

    [Fact]
    public void AConditionalMemberReservesItsNameBeforeConditionChecking()
    {
        const string source = "contract C\nopen struct Base<T>\n    Self is C when T is Copy\n        public func marker() -> i32 => 1\nstruct Derived<T>: Base<T>\n    func read() -> i32 => marker()\npublic func main() => ()";
        var record = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal("QualificationRequired_Kd", record.Code);
    }

    [Fact]
    public void ABaseDependencyCycleTerminatesWithARejection()
        => Assert.NotEmpty(DiagnosticCorpus.Check("struct S: S.N\n    open struct N: S\npublic func main() => ()").Diagnostics);

    // Since the MIR decides acceptance (R6-check H5), the constructor whose write Binding rejects also has A1's UninitializedPlace_Kd,
    // since the rejected write initializes nothing (PLAN G1184): published directly until A6's 2g-1 (DECISIONS R5-M184; H3b T51, class 4).
    [Fact]
    public void AnOwnStoredFieldCanBeQualifiedInAConstructorBody()
    {
        const string source = "struct Item\n    var value: i32\n    public init() => value = 1\npublic func main() => ()";
        var records = DiagnosticCorpus.Check(source).Diagnostics;
        Assert.Equal(
            [(nameof(DiagnosticCode.UninitializedPlace_Kd), "init() => value = 1"), (nameof(DiagnosticCode.QualificationRequired_Kd), "value")],
            records.Select(x => (x.Code, source.Substring(x.Span!.Value.Start, x.Span.Value.Length))));
        var record = records[1];
        Assert.Equal(["value", "Item", "Value", "Receiver", "true"], record.Reason!.Select(static x => x.Value));
        Assert.Equal("declaration", Assert.Single(record.Related!).Role);
        var repair = Assert.Single(record.Repairs!);
        Assert.Equal("self.", repair.Edits.Single().Text);
        Assert.Empty(DiagnosticCorpus.Check(UnnecessaryUnsafeBlockTest.Apply(source, repair.Edits)).Diagnostics);
    }

    [Fact]
    public void ExplicitRepairsPreserveTheChosenMemberAtRuntime()
        => ScalarEmissionTest.EmitFixture("QualificationSelectedMember", "group Outer\n    public func marker() -> i32 => 1\n    public open struct Base\n        public func marker() -> i32 => 25\n    public struct Derived: Base\n        public func read() -> i32 => Self.marker() + ::Outer.marker()\nrequire Outer.Derived.read() == 26 else => $abort(\"selection\")", string.Empty);

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void ValidAndRejectedLookupsReuseTheirStorage()
    {
        // The third form's stop records its parties at each miss (R7-N1 d-2): `Self.`, an enclosing Container's and an opened alias target's path.
        const string Derived = "open struct Base\n    public func marker() -> i32 => 1\nstruct Derived: Base\n    func read() -> i32 => ";
        const string Candidates = "alias Tools\ngroup Tools\n    public func marker() -> i32 => 2\ngroup Outer\n    public func marker() -> i32 => 3\n    open struct Base\n        public func marker() -> i32 => 1\n    struct Derived: Base\n        func read() -> i32 => marker()";
        foreach (var (source, valid) in new[] { (Derived + "marker()", false), (Derived + "Self.marker()", true), (Candidates, false) })
        {
            var c = MinimalEmissionTest.Analyze(source);
            var expected = true;
            Assert.Equal(0, AllocationMeasurement.Measure(() => expected &= c.Bind().IsComplete == valid));
            Assert.True(expected);
            Assert.Equal(valid, CompilationTestHelper.Reload(c).Bind().IsComplete);
        }
    }

    // SPEC 9.5, 18.2.1 (PLAN G632; R7-N1 c2): an unqualified Name never selects an enum Case or a member that needs a receiver, at the
    // scope stages and at the import stages 5 (document aliases) and 6 (default aliases) alike, so the stop is the use's one record, at
    // the Name, with the found member's cause. Before, the forbidden selection was made and its consumer's verdict recorded instead
    // (PrerequisiteUnavailable_Kd, NotCallable_Kd, NoApplicableOverload_Kd, InvalidAssignment_Kd, Unsupported_Kd or InternalInvariant_Kd).
    [Theory]
    [InlineData("enum Message\n    Quit\n    Write(string)\n    func bad() -> Message => Quit", "", "Quit", "Case")]
    [InlineData("enum Message\n    Quit\n    Write(string)\n    func f() -> i32\n        let n = Quit\n        let Quit = 1\n        return Quit", "", "Quit", "Case")]
    [InlineData("enum Box<T>\n    Empty\n    Full(T)\n    func wrap(x: T) -> Box<T> => Full(x@move)", "", "Full", "Case")]
    [InlineData("alias Message\nenum Message\n    Quit\n    Write(string)\nfunc f() -> Message => Quit", "", "Quit", "Case")]
    [InlineData("alias Message\nenum Message\n    Quit\n    Write(string)\nfunc f() -> Message => Write(\"a\")", "", "Write", "Case")]
    [InlineData("alias Kimi.Option<i32>\nfunc pick() -> Option<i32>\n    return Some(1)", "", "Some", "Case")]
    [InlineData("alias S\nstruct S\n    public var count: i32 = 0\n    public init() => ()\n    public func make() -> i32 => 1\n    public func read(self) -> i32 => 2\nfunc f() -> i32 => read()", "", "read", "Receiver")]
    [InlineData("alias Counter\nstruct Counter\n    public var count: i32 = 0\n    public func zero() -> i32 => 0\nfunc g() -> i32 => count", "", "count", "Receiver")]
    [InlineData("alias P\ncontract P\n    func m(self: ref/Self, x: i32) -> i32\nfunc g() -> i32 => m(1)", "", "m", "Receiver")]
    [InlineData("alias Counter\nalias Meter\nstruct Counter\n    public var count: i32 = 0\n    public func read(self: ref/Self) -> i32 => self.count\nstruct Meter\n    public var value: i32 = 0\n    public func read(self: ref/Self) -> i32 => self.value\nfunc f() -> i32 => read()", "", "read", "Receiver")]
    [InlineData("alias Message\nalias Tools\nenum Message\n    Quit\n    Write(string)\ngroup Tools\n    private func Quit() -> i32 => 1\nfunc f() -> Message => Quit", "", "Quit", "Case")]
    [InlineData("alias Message\nenum Message\n    Quit\n    Write(string)\ngroup Tools\n    public func Quit() -> i32 => 1\nfunc f() -> i32 => Quit()", "Alias=\n  \"Tools\"", "Quit", "Case")]
    [InlineData("enum Message\n    Quit\n    Write(string)\nfunc f() -> Message => Quit", "Alias=\n  \"Message\"", "Quit", "Case")]
    [InlineData("struct Counter\n    public var count: i32 = 0\nfunc g() -> i32 => count", "Alias=\n  \"Counter\"", "count", "Receiver")]
    [InlineData("alias Counter\nstruct Counter\n    public var Message: i32 = 0\nenum Message\n    Quit\n    Write(string)\nfunc f() -> Message => Message.Nope", "", "Message", "Receiver")]
    [InlineData("enum Message\n    Quit\n    Write(string)\nstruct Counter\n    var Message: i32 = 0\n    func f() -> Message => Message.Nope", "", "Message", "Receiver")]
    [InlineData("alias Counter\nstruct Counter\n    var stored: i32 = 0\n    public init() => ()\n    public computed total: i32\n        get(self: ref/Self) -> i32 => self.stored\nfunc g() -> i32 => total", "", "total", "Receiver")]
    [InlineData("enum Message\n    Quit\n    Write(string)\nfunc g() -> Message => Write(\"a\")", "Alias=\n  \"Message\"", "Write", "Case")]
    [InlineData("alias Counter\nstruct Counter\n    public var count: i32 = 0\n    public init() => ()\n    public func read(self: ref/Self) -> i32 => self.count\nfunc g() -> i32\n    let f = read\n    return 0", "", "read", "Receiver")]
    [InlineData("alias Counter\nstruct Counter\n    public var count: i32 = 0\n    public init() => ()\nfunc g() -> i32\n    count = 1\n    return 0", "", "count", "Receiver")]
    [InlineData("alias P\ncontract P\n    property value: i32 has get\nfunc g() -> i32 => value", "", "value", "Receiver")]
    [InlineData("alias Message\nenum Message\n    Quit\nfunc g() -> i32\n    let n = Quit\n    let Quit = 1\n    return Quit", "", "Quit", "Case")]
    [InlineData("alias Box<i32>\nstruct Box<T>\n    public var item: i32 = 0\n    public init() => ()\nfunc g() -> i32 => item", "", "item", "Receiver")]
    public void AnUnqualifiedNameNeverSelectsACaseOrAReceiverMember(string source, string settings, string name, string cause)
    {
        var record = Assert.Single(DiagnosticCorpus.Check(source, "Library", settings).Diagnostics);
        Assert.Equal("QualificationRequired_Kd", record.Code);
        Assert.Equal(name, source.Substring(record.Span!.Value.Start, record.Span.Value.Length));
        Assert.Equal(cause, record.Reason![3].Value);
    }

    // SPEC 9.6 (R7-N1 c-b; F's N1c rulings 37, 38, 41): a Type path's static or instance use. An instance member a Type path reaches has
    // no receiver, so the path fails and the access records QualificationRequired_Kd with its own cause, TypePath (the member and the
    // Type as its facts, no Label and no repair: the use is written qualified, so the 9.5 stop's qualifying text does not apply), whether the Type path is the sole one (`T.n`) or the value path fails beside it (`T: ref/H`, H has no `n`).
    // The programs are invalid. Fail-before: Binding accepted the access and `kimi check`'s MIR builder met a Type as a Field's
    // receiver: InternalInvariant_Kd at `T` (rb30i on Q-584's head too). R7-D1's p8 (the Middle's C-359 r3 N2, G812 ruling 170): `static`
    // is no modifier (SPEC 6.1: MisplacedSyntax_Kd at it), so `b` is an instance Field and `T.b` in a Field's initializer is the same
    // static use (fail-before: InternalInvariant_Kd at `T.b` on dev a585b50a5 and the joint head). PLAN G1156 (F's ruling G1156-3 P1): a
    // Property requirement a Type parameter's path reaches is the same instance use (SPEC 11.9), beside a value `T` with no `size`
    // (`T: ref/Plain`) or through two identities (`T is Reader`, `T is Sized`); fail-before: CheckFaulted_Kd on the first,
    // UnresolvedBinding_Kd on the second (the sole path: PropertyWitnessEmissionTest.ARequirementPropertyIsNoTypeMember).
    [Theory]
    [InlineData("struct T\n    public let n: i32\n    public init() => self.n = 1\nfunc f() -> i32 => T.n\n", "QualificationRequired_Kd T.n")]
    [InlineData("struct H\n    public init() => ()\nstruct T\n    public let n: i32\n    public init() => self.n = 1\nfunc f(T: ref/H) -> i32 => T.n\n", "QualificationRequired_Kd T.n")]
    [InlineData("struct T\n    public let n: i32\n    public init() => self.n = 1\n    public func zero() -> i32 => 0\nstruct H\n    public init() => ()\nfunc a() -> i32 => T.n\n", "QualificationRequired_Kd T.n")]
    [InlineData("struct T\n    public let n: i32\n    public init() => self.n = 1\n    public func zero() -> i32 => 0\nstruct H\n    public init() => ()\nfunc b(T: ref/H) -> i32 => T.n\n", "QualificationRequired_Kd T.n")]
    [InlineData("struct T\n    var a: i32 = T.b\n    static var b: i32 = 1\n", "MisplacedSyntax_Kd static; QualificationRequired_Kd T.b")]
    [InlineData(ContainerNestingTest.ReaderPlain + "func f<T>(T: ref/Plain) -> i32\n    T is Reader\n    return T.size\n", "QualificationRequired_Kd T.size")]
    [InlineData(ContainerNestingTest.ReaderPlain + "func f<T>() -> i32\n    T is Reader\n    T is Sized\n    return T.size\n", "QualificationRequired_Kd T.size")]
    public void AnInstanceMemberReachedByATypePathRequiresAReceiver(string source, string records)
    {
        var diagnostics = DiagnosticCorpus.Check(source, "Library", string.Empty).Diagnostics;
        Assert.Equal(records, string.Join("; ", diagnostics.Select(x => $"{x.Code} {source.Substring(x.Span!.Value.Start, x.Span.Value.Length)}").Order(StringComparer.Ordinal)));
        var record = Assert.Single(diagnostics, static x => x.Code == "QualificationRequired_Kd");
        Assert.Equal("TypePath", Assert.Single(record.Reason!, static x => x.Name == "cause").Value);
        Assert.Empty(record.Repairs ?? []);
    }

    // SPEC 6.1, 9.6: a Type function (no receiver) through the same Type paths is a static use: valid and accepted, as the sole path and
    // beside a value path that fails (`T: ref/H`, H has no `zero`), or beside a value path whose member is a Type function too, or the
    // same group (the value path fails at it, SPEC 9.6 ¶2; PLAN G1557).
    [Theory]
    [InlineData("struct T\n    public let n: i32\n    public init() => self.n = 1\n    public func zero() -> i32 => 0\nstruct H\n    public init() => ()\nfunc c() -> i32 => T.zero()\n")]
    [InlineData("struct T\n    public let n: i32\n    public init() => self.n = 1\n    public func zero() -> i32 => 0\nstruct H\n    public init() => ()\nfunc d(T: ref/H) -> i32 => T.zero()\n")]
    [InlineData("struct T\n    public let n: i32\n    public init() => self.n = 1\n    public func zero() -> i32 => 0\nstruct H\n    public init() => ()\n    public func zero() -> i32 => 0\nfunc d(T: ref/H) -> i32 => T.zero()\n")] // T4 (fail-before: AmbiguousBinding_Kd T.zero)
    [InlineData("struct A\n    public func B(x: i32) -> i32 => x\nfunc f(A: A) -> i32 => A.B(1)\n")] // p11: one group through both paths
    [InlineData("func f(A: A) -> i32 => A.B(1)\nstruct A\n    public func B(x: i32) -> i32 => x\n")] // p12
    public void ATypeFunctionReachedByATypePathIsAStaticUse(string source)
        => Assert.Empty(DiagnosticCorpus.Check(source, "Library", string.Empty).Diagnostics);

    // SPEC 9.6 ¶2, 7.3.2 (O-569 (a); PLAN G1557): a value path's static or instance use. A function group none of whose candidates takes a
    // receiver, reached through a value (a Name, a member access, `self`, a parenthesized callee; called, with Type arguments or not
    // called), fails the path: QualificationRequired_Kd at the access with its own cause, ValuePath, the scope declaring the member as
    // its container (Base for an inherited member, the Contract for a requirement: PLAN G1197's Message), and no repair (`V.B` would
    // drop the receiver's evaluation). Fail-before: NoApplicableOverload_Kd at the call, and the uncalled forms accepted. A member of a
    // conditional block keeps the path's record alone: its condition is judged only over a member the lookup selected (SPEC 8.8.1; Q13
    // rule W; fail-before: UnsatisfiedConstraint_Kd at the access). The group is the call's, whatever its head: a group with a receiver
    // shape passes (p9 and its swap keep the call's record, a Constraint-gathered group its group's own), and two paths to one function never count once (a mixed group through a value named as its Type, in both
    // orders; fail-before: the instance function first was accepted, its lookup head the Type function), as two paths to two functions do not (an instance function on H).
    // An uncalled mixed group through a value is SPEC 7.3.4's bound method in both orders, with or without an expected Function Type,
    // relating the receiver function (mg1-mg4; fail-before: Unsupported_Kd with the receiver function first, the lookup head the Type
    // function: mg2, mg4); called, it selects it (mg7).
    [Theory]
    [InlineData("struct V\n    public func B(x: i32) -> i32 => x\nfunc f(A: V) -> i32 => A.B(1)\n", "QualificationRequired_Kd A.B", "V")] // p1
    [InlineData("struct V\n    public func B(x: i32) -> i32 => x\nstruct W\n    public var v: V = V.init()\nfunc f(w: W) -> i32 => w.v.B(1)\n", "QualificationRequired_Kd w.v.B", "V")] // p3
    [InlineData("struct V\n    public func B(x: i32) -> i32 => x\n    public func C(self) -> i32 => self.B(1)\n", "QualificationRequired_Kd self.B", "V")] // p4
    [InlineData("func f(v: V) -> i32 => v.B(1)\nstruct V\n    public func B(x: i32) -> i32 => x\n", "QualificationRequired_Kd v.B", "V")] // p8
    [InlineData("struct V\n    public func B(x: i32) -> i32 => x\nfunc f(v: V) -> i32\n    let h = v.B\n    return 0\n", "QualificationRequired_Kd v.B", "V")] // p10
    [InlineData("struct V\n    public func B(x: i32) -> i32 => x\n    public func C(self) -> i32\n        let h = self.B\n        return 0\n", "QualificationRequired_Kd self.B", "V")] // T3
    [InlineData("struct V\n    public func B(x: i32) -> i32 => x\nfunc f(v: V) -> i32\n    let h: (i32) -> i32 = v.B\n    return h(1)\n", "QualificationRequired_Kd v.B", "V")] // T3b
    [InlineData("struct V\n    public func B(x: i32) -> i32 => x\n    public func B(x: i32, y: i32) -> i32 => x\nstruct W\n    public var v: V = V.init()\nfunc f(w: W) -> i32 => w.v.B(1)\n", "QualificationRequired_Kd w.v.B", "V")] // T1
    [InlineData("struct V\n    public func B<T>(x: T) -> i32 => 0\nfunc f(v: V) -> i32 => v.B<i32>(1)\n", "QualificationRequired_Kd v.B", "V")] // T2a
    [InlineData("struct V<T>\n    public func B(x: T) -> i32 => 0\nfunc f(v: V<i32>) -> i32 => v.B(1)\n", "QualificationRequired_Kd v.B", "V")] // T2b
    [InlineData("contract Empty\n    func empty() -> Self\nfunc f<T>(t: T) -> T\n    T is Empty\n    return t.empty()\n", "QualificationRequired_Kd t.empty", "Empty")] // T6
    [InlineData("open struct Base\n    public init() => ()\n    public func B(x: i32) -> i32 => x\nstruct D : Base\n    public init() : base() => ()\nfunc f(d: D) -> i32 => d.B(1)\n", "QualificationRequired_Kd d.B", "Base")] // T8
    [InlineData("struct V\n    public func B(x: i32) -> i32 => x\nfunc f(v: V) -> i32 => (v.B)(1)\n", "QualificationRequired_Kd v.B", "V")] // T10
    [InlineData("contract C\nstruct S<T>\n    Self is C when T is Copy\n        public func f() -> i32 => 1\nfunc use(x: ref/S<string>) => x.f\n", "QualificationRequired_Kd x.f", "S")] // R2
    [InlineData("struct V\n    public func B(self, x: i32) -> i32 => x\n    public func B(x: i32, y: i32) -> i32 => x\nfunc f(v: V) -> i32 => v.B(1, 2)\n", "NoApplicableOverload_Kd v.B(1, 2)", "")] // p9
    [InlineData("struct V\n    public func B(x: i32, y: i32) -> i32 => x\n    public func B(self, x: i32) -> i32 => x\nfunc f(v: V) -> i32 => v.B(1, 2)\n", "NoApplicableOverload_Kd v.B(1, 2)", "")] // T11
    [InlineData("contract C1\n    func B(x: i32) -> i32\ncontract C2\n    func B(self, x: i32, y: i32) -> i32\nfunc f<T>(t: T) -> i32\n    T is C1\n    T is C2\n    return t.B(1, 2)\n", "ParameterShapeMismatch_Kd B", "")] // T7
    [InlineData("struct A\n    public func B(x: i32) -> i32 => x\n    public func B(self, x: i32, y: i32) -> i32 => x\nfunc f(A: A) -> i32 => A.B(1)\n", "AmbiguousBinding_Kd A.B", "")] // T9a
    [InlineData("struct A\n    public func B(self, x: i32, y: i32) -> i32 => x\n    public func B(x: i32) -> i32 => x\nfunc f(A: A) -> i32 => A.B(1)\n", "AmbiguousBinding_Kd A.B", "")] // T9b
    [InlineData("struct T\n    public let n: i32\n    public init() => self.n = 1\n    public func zero() -> i32 => 0\nstruct H\n    public init() => ()\n    public func zero(self) -> i32 => 0\nfunc d(T: ref/H) -> i32 => T.zero()\n", "AmbiguousBinding_Kd T.zero", "")] // T4's control
    [InlineData("struct V\n    public func m(x: i32) -> i32 => x\n    public func m(self) -> i32 => 0\nfunc f(v: V) -> i32\n    let h = v.m\n    return 0\n", "BoundMethodValue_Kd v.m", "")] // mg1
    [InlineData("struct V\n    public func m(self) -> i32 => 0\n    public func m(x: i32) -> i32 => x\nfunc f(v: V) -> i32\n    let h = v.m\n    return 0\n", "BoundMethodValue_Kd v.m", "")] // mg2
    [InlineData("struct V\n    public func m(x: i32) -> i32 => x\n    public func m(self) -> i32 => 0\nfunc f(v: V) -> i32\n    let h: (i32) -> i32 = v.m\n    return 0\n", "BoundMethodValue_Kd v.m", "")] // mg3
    [InlineData("struct V\n    public func m(self) -> i32 => 0\n    public func m(x: i32) -> i32 => x\nfunc f(v: V) -> i32\n    let h: (i32) -> i32 = v.m\n    return 0\n", "BoundMethodValue_Kd v.m", "")] // mg4
    [InlineData("struct V\n    public func m(x: i32) -> i32 => x\n    public func m(self) -> i32 => 0\nfunc f(v: V) -> i32 => v.m()\n", "", "")] // mg7
    public void AValuePathToAGroupWithNoReceiverShapeFails(string source, string records, string container)
    {
        var diagnostics = DiagnosticCorpus.Check(source, "Library", string.Empty).Diagnostics;
        Assert.Equal(records, string.Join("; ", diagnostics.Select(x => $"{x.Code} {source.Substring(x.Span!.Value.Start, x.Span.Value.Length)}").Order(StringComparer.Ordinal)));
        foreach (var record in diagnostics.Where(static x => x.Code == "QualificationRequired_Kd"))
        {
            Assert.Equal("ValuePath", Assert.Single(record.Reason!, static x => x.Name == "cause").Value);
            Assert.Equal(container, Assert.Single(record.Reason!, static x => x.Name == "container").Value);
            Assert.Empty(record.Repairs ?? []);
        }

        foreach (var record in diagnostics.Where(static x => x.Code == "BoundMethodValue_Kd"))
        {
            // SPEC 7.3.4: the related declaration is the group's receiver function (FunctionGroup.ReceiverShape), whatever the head.
            var related = Assert.Single(record.Related!, static x => x.Role == "declaration").Span!.Value.Start;
            Assert.Equal(source.LastIndexOf('\n', source.IndexOf("(self", StringComparison.Ordinal)), source.LastIndexOf('\n', related));
        }
    }

    // SPEC 9.6, 9.5, 23.1.2 (R7-N1 c-b, Q2 (b)): when no reading of a member access's left succeeds, a reading that failed at its own
    // stage keeps its record and the other's failure is not reported: an ambiguous import stage (k18i, rb42i, rb52i; rb42v its valid
    // twin) and a stopped value path (rb09i, rb11i, rb43i, rb51i: the value reading's failure published through its lookup, B3).
    [Theory]
    [InlineData("alias A\nalias B\ngroup A\n    public let X: i32 = 1\ngroup B\n    public let X: i32 = 2\nstruct X\n    public func k() -> i32 => 1\nfunc f() -> i32 => X.m()\n", "AmbiguousBinding_Kd X")]
    [InlineData("alias A\nalias C\ngroup A\n    public let B: i32 = 1\ngroup C\n    public let B: i32 = 2\nstruct B<T>\n    public func k() -> i32 => 1\nfunc f() -> i32 => B<i32>.m()\n", "AmbiguousBinding_Kd B")]
    [InlineData("alias A\nalias C\ngroup A\n    public let B: i32 = 1\ngroup C\n    public let B: i32 = 2\nfunc f() -> i32 => B<i32>.m()\n", "AmbiguousBinding_Kd B")]
    [InlineData("alias A\nalias C\ngroup A\n    public let B: i32 = 1\ngroup C\n    public let B: i32 = 2\nstruct B<T>\n    public func k() -> i32 => 1\nfunc f() -> i32 => B<i32>.k()\n", "")]
    [InlineData("struct T\n    public func m() -> i32 => 1\nstruct S\n    public let T: i32\n    public init() => self.T = 1\n    public func g() -> i32 => T.zz()\n", "QualificationRequired_Kd T.zz")]
    [InlineData("struct H\n    public init() => ()\n    public func k(self) -> i32 => 2\nopen struct Base\n    public init() => ()\n    public struct T\n        public init() => ()\n        public func k() -> i32 => 1\nstruct D : Base\n    public init() : base() => ()\n    public func g(T: ref/H) -> i32 => T.zz()\n", "QualificationRequired_Kd T.zz")]
    [InlineData("struct H\n    public init() => ()\n    public func k(self) -> i32 => 2\nopen struct Base\n    public init() => ()\n    public struct T\n        public init() => ()\n        public func k() -> i32 => 1\nstruct D : Base\n    public init() : base() => ()\n    public func g(T: ref/H) -> i32 => T.k()\n", "")] // T5's control: the value path is the sole success (PLAN G1557)
    [InlineData("struct B<T>\n    public func k() -> i32 => 1\nstruct S\n    public let B: i32\n    public init() => self.B = 1\n    public func g() -> i32 => B<i32>.m()\n", "QualificationRequired_Kd B<i32>.m")]
    [InlineData("struct T\n    public group G\n        public let n: i32 = 1\nstruct S\n    public let T: i32\n    public init() => self.T = 1\n    public func g() -> i32 => T.G.m\n", "QualificationRequired_Kd T.G.m")]
    // PLAN G1156's t7 (F's ruling G1156-4; fail-before: CheckFaulted_Kd): the selected reading is the value path's 9.5 stop at Box's
    // instance Field `T`, whose record is QualificationRequired_Kd at `T.size`. The row pins head's Unsupported_Kd, the open issue:
    // MissingFailure (Binding.Diagnostics.cs) reads the requirementGroups row the Type reading's evaluation filled, which the
    // selected reading did not gather. Its fix moves the row to QualificationRequired_Kd T.size, a counted class 4 move (Q13).
    [InlineData(ContainerNestingTest.ReaderPlain + "struct Box\n    public let T: i32\n    public init() => self.T = 1\n    public func g<T>(self) -> i32\n        T is Reader\n        return T.size\n", "Unsupported_Kd T.size")]
    public void AFailedLeftKeepsItsOwnStagesRecord(string source, string records)
    {
        var c = CompilationTestHelper.Parse(source);
        Assert.Equal(records.Length == 0, c.Bind().IsComplete);
        Assert.Equal(records, string.Join('|', c.Binding.Issues.Select(static x => $"{x.Code} {x.Node}").Order(StringComparer.Ordinal)));
    }

    // SPEC 9.6, 9.5.1, 18.2.2 (DECISIONS R7-M159, R7-M759): a Name that two opening aliases give with different arguments is ambiguous in its
    // namespace, which fails that path alone: the other namespace's path is taken, whichever it is, also where the Name opens a longer left.
    // One alias leaves both paths standing; no path left keeps the record of the failed one (a value from two such aliases is PLAN G3520's limit).
    [Theory]
    [InlineData("i32 string", OpenedToken + LocalToken, "")]
    [InlineData("i32", OpenedToken + LocalToken, "AmbiguousBinding_Kd Token.x")]
    [InlineData("i32 string", OpenedToken + "func f() -> i32 => Token.x()\n", "AmbiguousBinding_Kd Token")]
    [InlineData("i32 string i32", OpenedToken + LocalToken, "")]
    [InlineData("i32 string", OpenedValue + "group Token\n    public func x() -> i32 => 1\nfunc f() -> i32 => Token.x()\n", "")]
    [InlineData("i32", OpenedValue + "group Token\n    public func x() -> i32 => 1\nfunc f() -> i32 => Token.x()\n", "AmbiguousBinding_Kd Token.x")]
    [InlineData("i32 string", OpenedValue + "group Token\n    public func y() -> i32 => 1\nfunc f() -> i32 => Token.x()\n", "Unsupported_Kd Token")]
    [InlineData("i32 string", OpenedValue + "        public group Token\n            public func x() -> i32 => 1\nfunc f() -> i32 => Token.x()\n", "AmbiguousBinding_Kd Token")]
    [InlineData("i32 string", OpenedToken + "            public group Sub\n                public func x() -> i32 => 1\n" + LocalSub, "")]
    [InlineData("i32", OpenedToken + "            public group Sub\n                public func x() -> i32 => 1\n" + LocalSub, "Unsupported_Kd Token.Sub")]
    public void AnAmbiguityInsideOneNamespaceFailsThatPathAlone(string arguments, string declarations, string records)
    {
        string[] aliases = [.. arguments.Split(' ').Select(static x => $"alias Family<{x}>.H\n")];
        foreach (var opened in new[] { string.Concat(aliases), string.Concat(aliases.Reverse()) })
        {
            var c = CompilationTestHelper.Parse(opened + ReceiverV + declarations);
            Assert.Equal(records.Length == 0, c.Bind().IsComplete);
            Assert.Equal(records, string.Join('|', c.Binding.Issues.Select(static x => $"{x.Code} {x.Node}").Order(StringComparer.Ordinal)));
        }
    }

    // T5 (PLAN G1557; fail-before: NoApplicableOverload_Kd T.k()): H's `k` is a Type function, so the value path `T: ref/H` fails at it
    // (SPEC 9.6 ¶2) and the Type walk's 9.5 stop at the inherited `Base.T` keeps its record, cause Inherited, as `T.zz` does above (the
    // `T.k()` row above with `k(self)` is its control: the value path is the sole success).
    [Fact]
    public void AValuePathFailedAtATypeFunctionKeepsTheTypeWalksStop()
    {
        const string source = "struct H\n    public init() => ()\n    public func k() -> i32 => 2\nopen struct Base\n    public init() => ()\n    public struct T\n        public init() => ()\n        public func k() -> i32 => 1\nstruct D : Base\n    public init() : base() => ()\n    public func g(T: ref/H) -> i32 => T.k()\n";
        var record = Assert.Single(DiagnosticCorpus.Check(source, "Library", string.Empty).Diagnostics);
        Assert.Equal("QualificationRequired_Kd", record.Code);
        Assert.Equal("Inherited", Assert.Single(record.Reason!, static x => x.Name == "cause").Value);
    }

    // SPEC 9.5, 9.5.1, 18.2.2 (R7-N1 c2): an import stage's same-name declarations are checked for a conflict before 9.5's stop, Cases
    // and receiver members among them (9.2's Value role admits them), so a stage mixing them with a function or another value, or two
    // sources' Cases, is the ordinary same-name ambiguity at the Name.
    [Theory]
    [InlineData("alias Message\nalias Tools\nenum Message\n    Quit\n    Write(string)\ngroup Tools\n    public func Quit() -> i32 => 1\nfunc f() -> i32 => Quit()", "", "Quit")]
    [InlineData("alias Message\nalias Tools\nenum Message\n    Quit\n    Write(string)\ngroup Tools\n    public func Write(s: string) -> i32 => 1\nfunc f() -> i32 => Write(\"a\")", "", "Write")]
    [InlineData("alias Counter\nalias Config\nstruct Counter\n    public var count: i32 = 0\ngroup Config\n    public var count: i32 = 3\nfunc f() -> i32 => count", "", "count")]
    [InlineData("alias A\nalias B\nenum A\n    Quit\nenum B\n    Quit\nfunc f() -> A => Quit", "", "Quit")]
    [InlineData("alias Message\nalias Counter\nenum Message\n    Quit\n    Write(string)\nstruct Counter\n    public var count: i32 = 0\n    public func Quit(self: ref/Self) -> i32 => 1\nfunc f() -> i32 => Quit()", "", "Quit")]
    [InlineData("alias Counter\nalias Tools\nstruct Counter\n    public var count: i32 = 0\ngroup Tools\n    public func count() -> i32 => 1\nfunc f() -> i32 => count()", "", "count")]
    [InlineData("enum Message\n    Quit\n    Write(string)\ngroup Tools\n    public func Quit() -> i32 => 1\nfunc f() -> i32 => Quit()", "Alias=\n  \"Message\"\n  \"Tools\"", "Quit")]
    public void AnImportStageChecksItsConflictBeforeTheStop(string source, string settings, string name)
    {
        var records = DiagnosticCorpus.Check(source, "Library", settings).Diagnostics;
        Assert.Contains(records, x => x.Code == "AmbiguousBinding_Kd" && source.Substring(x.Span!.Value.Start, x.Span.Value.Length) == name);
        Assert.DoesNotContain(records, static x => x.Code == "QualificationRequired_Kd");
    }

    // SPEC 9.5, 7.4, 18.2.1 (R7-N1 c2): a stage with a selectable candidate selects; its members needing a receiver are never selected
    // (one group's, or another opened source's beside a free function), and an opened or default-aliased Type function is selectable.
    [Theory]
    [InlineData("struct S\n    func f(self: ref/Self) -> i32 => 1\n    func f(x: i32) -> i32 => x\n    func g() -> i32 => f(2)", "")]
    [InlineData("alias Message\nenum Message\n    Quit\n    public func make() -> Message => .Quit\nfunc f() -> Message => make()", "")]
    [InlineData("enum Message\n    Quit\n    Write(string)\n    public func make() -> Message => .Quit\nfunc f() -> Message => make()", "Alias=\n  \"Message\"")]
    [InlineData("alias Counter\nalias Tools\nstruct Counter\n    public var count: i32 = 0\n    public func read(self: ref/Self) -> i32 => self.count\ngroup Tools\n    public func read() -> i32 => 1\nfunc g() -> i32 => read()", "")]
    public void AStageWithASelectableCandidateSelectsIt(string source, string settings)
        => Assert.Empty(DiagnosticCorpus.Check(source, "Library", settings).Diagnostics);

    // SPEC 9.5, 7.4, 10 (R7-N1 c2): at a stage with a selectable candidate the receiver members of another opened source join the group
    // but are never selected, so a call no selectable candidate fits has no applicable overload; never 9.5's stop.
    [Theory]
    [InlineData("alias Counter\nalias Tools\nstruct Counter\n    public var count: i32 = 0\n    public func read(self: ref/Self) -> i32 => self.count\ngroup Tools\n    public func read(x: i32) -> i32 => x\nfunc g() -> i32 => read()", "read()")]
    [InlineData("alias Counter\nalias Tools\nstruct Counter\n    public var count: i32 = 0\n    public func read(self: ref/Self) -> i32 => self.count\ngroup Tools\n    public func read() -> i32 => 1\nfunc g(c: ref/Counter) -> i32 => read(c)", "read(c)")]
    public void AStageWithASelectableCandidateNeverSelectsItsReceiverMembers(string source, string call)
    {
        var record = Assert.Single(DiagnosticCorpus.Check(source, "Library").Diagnostics);
        Assert.Equal("NoApplicableOverload_Kd", record.Code);
        Assert.Equal(call, source.Substring(record.Span!.Value.Start, record.Span.Value.Length));
    }

    // SPEC 9.6, 9.5 (R7-N1 c2): a stop under 9.5 fails the value path of `X.m`, so the Type path is the sole success, at an import stage
    // as at a scope stage, wherever the Type path finds `X` (stage 6's default alias in the last row). Before, the value path selected the
    // opened member or Case and BU-117's found-both interim rejected the access with Unsupported_Kd; the invalid twin (neither path finds
    // `Nope`) keeps the stop's record at `Message`, as at stage 2.
    [Theory]
    [InlineData("alias Counter\nstruct Counter\n    public var Message: i32 = 0\nenum Message\n    Quit\n    Write(string)\nfunc f() -> Message => Message.Quit", "")]
    [InlineData("alias Kinds\nenum Kinds\n    Message\n    Other\nenum Message\n    Quit\n    Write(string)\nfunc f() -> Message => Message.Quit", "")]
    [InlineData("struct Counter\n    public var Message: i32 = 0\nenum Message\n    Quit\n    Write(string)\nfunc f() -> Message => Message.Quit", "Alias=\n  \"Counter\"")]
    [InlineData("enum Message\n    Quit\n    Write(string)\nstruct Counter\n    var Message: i32 = 0\n    func f() -> Message => Message.Quit", "")]
    [InlineData("alias Counter\nstruct Counter\n    public var Tools: i32 = 0\n    public init() => ()\ngroup Tools\n    public func make() -> i32 => 1\nfunc g() -> i32 => Tools.make()", "")]
    [InlineData("alias Counter\nstruct Counter\n    public var Tools: i32 = 0\n    public init() => ()\ngroup Lib\n    public group Tools\n        public func make() -> i32 => 1\nfunc g() -> i32 => Tools.make()", "Alias=\n  \"Lib\"")]
    public void AValuePathStoppedAtAnImportStageLeavesTheTypePath(string source, string settings)
        => Assert.Empty(DiagnosticCorpus.Check(source, "Library", settings).Diagnostics);

    // SPEC 9.5, 9.6, 9.7, 6.5.2 (R7-E2 E2-0, the Front's B1 on Q-545): a stop fails only its own path. When the Type path selects the
    // enum and its Case, the sole success, a later failure of the construction is the construction's own record, at the construction.
    // Before E2-0 the recorder applied the discarded Value path's stop to it: QualificationRequired_Kd at `Opt` with a `self.` repair after
    // which `self.Opt.None` (the i32 field has no member `None`) still fails.
    [Theory]
    [InlineData("enum Opt<T>\n    Some(T)\n    None\nstruct Holder\n    var Opt: i32 = 0\n    func make(self) -> i32\n        let x = Opt.None\n        return 0")] // INVALID: 9.5 stops the Value path at the field `Opt`, so it fails; the Type path selects `Opt<T>` (9.7) and `None` (9.6); no expected Type or payload leaves T unbound (6.5.2 step 2).
    [InlineData("enum Opt<T>\n    Some(T)\n    None\nstruct Holder\n    var Other: i32 = 0\n    func make(self) -> i32\n        let x = Opt.None\n        return 0")] // INVALID, the twin with no stop: the same unbound T at `Opt.None`.
    public void AStoppedValuePathLeavesTheTypePathItsConstructionsRecord(string declarations)
    {
        var source = declarations + "\npublic func main() => ()";
        var record = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal(("UnresolvedBinding_Kd", "Opt.None"), (record.Code, source.Substring(record.Span!.Value.Start, record.Span.Value.Length)));
    }

    // SPEC 9.4, 9.5, 9.6, 12.5.2, 18.2.1, 18.2.3, 23.1.2, 23.3 (R7-N1 d-2; design 1's rows, labelled from SPEC before any run; records and
    // repairs are dev 6cc6a7c6f's, but r09i's ::C., P2's named Q13 class 4 move by SPEC 9.6's inherited lookup): the resolver's miss
    // records a stop's QualificationRequired_Kd once, with the repairs the walk selects at the miss (`self.` in a constructor only for an
    // own stored Field, none from a closure; an opened or default alias target's and an enclosing Container's path; none for a mismatched
    // arity or an inaccessible candidate), and nothing beside a record its lookup made
    // (an ambiguity, an access, a dependent's rest). The repairs are decided with no site open, so a later Container's
    // failed base clause is no prerequisite of the stopped use (M's B1: b1c, b1r, b1r2). Repairs: text, then verified/required conditions.
    [Theory]
    [InlineData("struct S\n    public var count: i32 = 0\n    public init()\n        let k: i32 = count\n", "", "QualificationRequired_Kd count", "self. Selection/UsageLegality")] // r01i
    [InlineData("struct S\n    public var count: i32 = 0\n    public computed total: i32\n        get(self: ref/Self) -> i32 => self.count\n    public init()\n        let k: i32 = total\n", "", "QualificationRequired_Kd total", "")] // r01c
    [InlineData("alias Color\nenum Color\n    Red\n    Green\nfunc f() -> Color => Red\n", "", "QualificationRequired_Kd Red", "Color. /UsageLegality,Selection|::Color. /UsageLegality,Selection")] // r02i
    [InlineData("alias Outer.Inner\ngroup Outer\n    public group Inner\n        public func marker() -> i32 => 1\nstruct S\n    public init() => ()\n    public func marker(self) -> i32 => 2\n    func f() -> i32 => marker()\n", "", "QualificationRequired_Kd marker", "::Outer.Inner. /UsageLegality,Selection")] // r04i
    [InlineData("group Outer\n    public struct Item\n        public init() => ()\n    open struct Base\n        public struct Item<T>\n            public init() => ()\n        public init() => ()\n    struct Derived: Base\n        public init(): base() => ()\n        func read(x: Item<i32>) => ()\n", "", "QualificationRequired_Kd Item", "Self. Selection/")] // r05i
    [InlineData("alias Tools\ngroup Tools\n    private func marker() -> i32 => 1\nstruct S\n    public init() => ()\n    public func marker(self) -> i32 => 2\n    func f() -> i32 => marker()\n", "", "QualificationRequired_Kd marker", "")] // r06i
    [InlineData("group Outer\n    public func marker() -> i32 => 1\nstruct S\n    public init() => ()\n    public func marker(self) -> i32 => 2\n    func f() -> i32 => marker()\n", "Alias=\n  \"Outer\"\n", "QualificationRequired_Kd marker", "::Outer. /UsageLegality,Selection")] // r07i
    [InlineData("struct S\n    public var count: i32 = 0\n    public init() => ()\n    func f(self: ref/Self) -> i32\n        let g = func () -> i32 => count\n        return 0\n", "", "QualificationRequired_Kd count", "")] // r08i
    [InlineData("open struct B\n    public init() => ()\n    public func m() -> i32 => 1\nstruct C: B\n    public init(): base() => ()\n    struct S\n        public init() => ()\n        public func m(self) -> i32 => 2\n        func f() -> i32 => m()\n", "", "QualificationRequired_Kd m", "::C. /UsageLegality,Selection")] // r09i
    [InlineData("struct S\n    private var p: i32 = 0\n    public init() => ()\nfunc f(o: S) -> i32 => o.p\n", "", "InaccessibleBinding_Kd o.p", "")] // f01i
    [InlineData("struct S\n    public init() => ()\n    func g<T>(self: ref/Self) -> i32 => 0\n    func h(self: ref/Self) -> i32 => g<i32>()\n", "", "QualificationRequired_Kd g", "self. /UsageLegality,Selection")] // f04i
    [InlineData("func f<T>(v: T.(Nope).X) -> () => ()\n", "", "UnresolvedBinding_Kd T.(Nope)", "")] // f05i
    [InlineData("struct P\n    public var x: i32 = 0\n    public init() => ()\nstruct S\n    public var count: P = P.init()\n    public init() => ()\n    func second(self: ref/Self) -> i32 => count.x\n", "", "QualificationRequired_Kd count", "self. Selection/UsageLegality")] // f06i
    [InlineData("func f(x: i32) -> i32\n    return (x)(1)\n", "", "UnresolvedBinding_Kd (x)", "")] // p1
    [InlineData("func f() -> i32\n    return (1)(2)\n", "", "UnresolvedBinding_Kd (1)", "")] // p2
    [InlineData("func h(x: i32) -> i32 => x\nfunc f() -> i32\n    return (h)(1)\n", "", "", "")] // p3
    [InlineData("alias G1\nalias G2\ngroup G1\n    public struct A\n        public struct B\n            public init() => ()\ngroup G2\n    public struct A\n        public struct B\n            public init() => ()\nfunc f(v: A.B) -> () => ()\n", "", "AmbiguousBinding_Kd A", "")] // p4
    [InlineData("func f() -> i32\n    return (missing)(1)\n", "", "UnresolvedBinding_Kd missing", "")] // p6
    [InlineData("func g() -> i32 => f(1)\n", "", "UnresolvedBinding_Kd f", "")] // f1 (R7-E5 c2-call's twins: f1 to bref)
    [InlineData("enum Color\n    Red\nfunc f() -> i32 => .Red(1)\n", "", "UnresolvedBinding_Kd .Red", "")] // ic
    [InlineData("struct S\n    public var pair: (i32, i32) = (1, 2)\n    public init()\n        let k: i32 = pair.0(1)\n", "", "QualificationRequired_Kd pair", "self. Selection/UsageLegality")] // nrest
    [InlineData("func f(pair: (i32, i32)) -> i32 => pair.5(1)\n", "", "TypeMismatch_Kd pair.5", "")] // nrec
    [InlineData("open struct B\n    public init() => ()\nstruct C: B\n    public init(): base() => ()\n    func m(self) -> i32 => base(1)\n", "", "InvalidBaseCall_Kd base", "")] // bref
    [InlineData("struct A\n    public init() => ()\nfunc f() -> i32 => A(1)\n", "", "UnresolvedBinding_Kd A", "")] // amb1 (SPEC 12.5.2's T(args): the Value role finds no A, 9.2; design-g1817)
    [InlineData("alias G1\nalias G2\ngroup G1\n    public struct A\n        public init() => ()\ngroup G2\n    public struct A\n        public init() => ()\nfunc f() -> i32 => A(1)\n", "", "UnresolvedBinding_Kd A", "")] // amb (opened Types join stage 5 in their own namespace, 18.2.1: no ambiguity; p4 is the Type role's)
    [InlineData("func f() -> i32\n    return (missing)(other)\n", "", "UnresolvedBinding_Kd missing; UnresolvedBinding_Kd other", "")] // ind (R7-E5 b2-sel's twins: ind to icr)
    [InlineData("func f() -> i32\n    return (1 +)(2)\n", "", "ExpectedSyntax_Kd )", "")] // rec
    [InlineData("func f() -> i32\n    return ([])(1)\n", "", "UnresolvedBinding_Kd []", "")] // c46
    [InlineData("func f() -> i32\n    let x: Missing = .Some(1)\n    return 0\n", "", "UnresolvedBinding_Kd Missing", "")] // icr (SPEC 9.5: the inferred Case reads its failed expected Type)
    [InlineData("alias G1\nalias G2\ngroup G1\n    public struct A\n        public struct W<T>\n            public init() => ()\ngroup G2\n    public struct A\n        public struct W<T>\n            public init() => ()\nfunc f(v: A.W<i32>) -> () => ()\n", "", "AmbiguousBinding_Kd A", "")] // par-aw (R7-E5 b2-sel's dependents, SPEC 23.1.2 rule W: a site, its clause, its owner and a call add no record of their own: par-aw to copy-arg)
    [InlineData("alias G1\nalias G2\ngroup G1\n    public struct A\n        public struct B\n            public init() => ()\ngroup G2\n    public struct A\n        public struct B\n            public init() => ()\nfunc f<T>(v: T) -> i32\n    T is A.B\n    return 0\n", "", "AmbiguousBinding_Kd A", "")] // con-ab (the function's record is dev's, as over a missing name)
    [InlineData("alias G1\nalias G2\ngroup G1\n    public struct A\n        public struct B\n            public init() => ()\ngroup G2\n    public struct A\n        public struct B\n            public init() => ()\nstruct F<T>\n    Self is A.B\n    public init() => ()\n", "", "AmbiguousBinding_Kd A", "")] // self-ab
    [InlineData("alias G1\nalias G2\ngroup G1\n    public struct A\n        public struct B\n            public init() => ()\ngroup G2\n    public struct A\n        public struct B\n            public init() => ()\nfunc f<F>(v: F) -> i32\n    F is Callable<ref, (A.B) -> i32>\n    return v(1)\n", "", "AmbiguousBinding_Kd A", "")] // call-ab
    [InlineData("alias G1\nalias G2\ngroup G1\n    public struct A\n        public init() => ()\ngroup G2\n    public struct A\n        public init() => ()\nfunc f<F>(v: F) -> i32\n    F is Callable<ref, (A) -> i32>\n    return v(1)\n", "", "AmbiguousBinding_Kd A", "")] // call-amb (a Callable whose part fails itself)
    [InlineData("struct F<T>\n    Self is T.(Nope).X\n    public init() => ()\n", "", "UnresolvedBinding_Kd T.(Nope)", "")] // self-pq
    [InlineData("contract K\n    associate X\nstruct F<T>\n    Self is K\n    associate X is T.(Nope).X\n    public init() => ()\n", "", "UnresolvedBinding_Kd T.(Nope)", "")] // assoc-pq
    [InlineData("struct S<T>\n    public init() => ()\nstruct F<T>\n    Self is S<Missing>\n    public init() => ()\n", "", "UnresolvedBinding_Kd Missing", "")] // self-ctl-arg (`S<Missing>` only rests)
    [InlineData("struct S<T>\n    public init() => ()\nstruct F<T>\n    Self is ((S<Missing>))\n    public init() => ()\n", "", "UnresolvedBinding_Kd Missing", "")] // self-sm-gg (a group records what its operand records: self-sm-gg to ass-sm-g)
    [InlineData("contract Mark\ncontract Box<T>\n    T is Mark\nstruct F<T>\n    Self is (Box<Missing>)\n    public init() => ()\n", "", "UnresolvedBinding_Kd Missing", "")] // self-boxmiss-g (a Contract Reference that formed nothing)
    [InlineData("func f<T>(x: ref/T) -> i32\n    T is (Callable<ref, (Missing) -> i32>)\n    return 0\n", "", "UnresolvedBinding_Kd Missing", "")] // req-call-g
    [InlineData("contract K\n    associate X\nstruct S<T>\n    public init() => ()\nstruct F<T>\n    Self is K\n    associate X is (S<Missing>)\n    public init() => ()\n", "", "UnresolvedBinding_Kd Missing", "")] // ass-sm-g (the conformance reads the group, which rests)
    [InlineData("func f<T>(v: T) -> i32 => T.(Nope).X.mk()\n", "", "UnresolvedBinding_Kd T.(Nope)", "")] // tpx
    [InlineData("func f<T>(v: T) -> i32\n    let x = T.(Nope).X.mk()\n    return 0\n", "", "UnresolvedBinding_Kd T.(Nope)", "")] // tpx-let
    [InlineData("struct S<T>\n    public init() => ()\nstruct F\n    Self is Copy\n    var a: S<Missing>\n    public init(v: S<Missing>) => self.a = v\nfunc use(x: F) -> i32\n    let y = x\n    let z = x\n    return 0\n", "", "UnresolvedBinding_Kd Missing; UnresolvedBinding_Kd Missing", "")] // copy-arg (no record at the opt-in and no TransferRequired_Kd at the uses, as over a stored Type `Missing`)
    [InlineData("alias Nowhere\nfunc f() -> i32 => foo\n", "", "UnresolvedBinding_Kd Nowhere", "")] // s2m
    [InlineData("struct C: Missing\n    public init() => ()\n    struct S\n        public init() => ()\n        public func m(self) -> i32 => 2\n        func f() -> ()\n            let k = m()\n", "", "QualificationRequired_Kd m; UnresolvedBinding_Kd Missing", "")] // b1c
    [InlineData("struct C:\n    public init() => ()\n    struct S\n        public var count: i32 = 0\n        public init() => ()\n        func g() -> i32 => count\n", "", "MissingSyntax_Kd ; QualificationRequired_Kd count", "")] // b1r
    [InlineData("struct C: ,\n    public init() => ()\n    struct S\n        public var count: i32 = 0\n        public init() => ()\n        func g() -> i32 => count\n", "", "ExpectedSyntax_Kd ,; MissingSyntax_Kd ; QualificationRequired_Kd count", "")] // b1r2
    public void TheMissRecordsOnceWithTheRepairsTheWalkSelects(string source, string settings, string records, string repairs)
    {
        var diagnostics = DiagnosticCorpus.Check(source, "Library", settings).Diagnostics;
        Assert.Equal(records, string.Join("; ", diagnostics.Select(x => $"{x.Code} {source.Substring(x.Span!.Value.Start, x.Span.Value.Length)}").Order(StringComparer.Ordinal)));
        Assert.Equal(repairs, string.Join("|", diagnostics.SelectMany(static x => x.Repairs ?? []).Select(static x => $"{x.Edits.Single().Text} {string.Join(",", x.Verified)}/{string.Join(",", x.Required.Select(static c => c.Condition))}")));
    }

    // r03i (SPEC 9.5, 18.1, 18.2.1; R7-N1 d-2): the candidate in a direct dependency's group, opened by an alias: its path repair spells
    // the use module's reference name (dev 6cc6a7c6f's repair).
    [Fact]
    public void ADependencysCandidateIsQualifiedByItsReferenceName()
    {
        var c = ModuleBindingTest.Create("alias Lib.Outer\nstruct S\n    public init() => ()\n    public func marker(self) -> i32 => 2\n    func f() -> i32 => marker()", "public group Outer\n    public func marker() -> i32 => 1");
        Assert.False(c.Bind().IsComplete);
        c.Binding.ReportDiagnostics();
        var record = Assert.Single(c.Diagnostics.Finalize().Diagnostics);
        Assert.Equal(("QualificationRequired_Kd", "::Lib.Outer."), (record.Code, Assert.Single(record.Repairs!).Edits.Single().Text));
    }

    // SPEC 9.5, 8.6.4 (PLAN G656): an opened Type-function requirement needs no receiver and is no Case, so 9.5 does not stop it; its
    // call is rejected after selection, by the requirement call's record (G656's unit).
    [Fact]
    public void AnOpenedTypeFunctionRequirementIsNoQualificationStop()
    {
        var records = DiagnosticCorpus.Check("alias P\ncontract P\n    func make() -> i32\nfunc g() -> i32 => make()", "Library", string.Empty).Diagnostics;
        Assert.NotEmpty(records);
        Assert.DoesNotContain(records, static x => x.Code == "QualificationRequired_Kd");
    }
}
