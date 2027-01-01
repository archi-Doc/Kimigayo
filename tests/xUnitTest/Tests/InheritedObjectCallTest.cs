// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Kimi.Lsp;
using Xunit;

namespace XunitTest;

public class InheritedObjectCallTest(ITestOutputHelper output)
{
    private const string Types = "open struct Base\n    public var value: i32 = 7\n    public func read(self: objref/Self) -> i32 => self.value\n    public func view(self: objref/Self) -> ref/i32 => self.value@ref\nstruct Leaf<T> : Base\n    public init() => ()\n";

    private const string Conforming = "public contract Reads: ObjectPayload\n    func read(self: objref/Self) -> i32\n    func look(self: objref/Self) -> ref{self}/string\npublic group Uses\n    public func use<T>(v: objref/T) -> i32\n        T is Reads\n        return v.read()\nopen struct Base\n    Self is Reads\n    public let value: i32 = 7\n    public var name: string = \"base\"\n    public init() => ()\n    public virtual func read(self: objref/Self) -> i32 => self.value\n    public virtual func look(self: objref/Self) -> ref{self}/string => self.name@ref\n    public func run(self: objref/Self) -> i32 => Uses.use(self)\n";
    private const string Override = "struct Leaf : Base\n    public let own: i32 = 9\n    public var word: string = \"leaf\"\n    public init() : base() => ()\n    override func read(self: objref/Self) -> i32 => self.own + base.read()\n    override func look(self: objref/Self) -> ref{self}/string => self.word@ref\n";
    private const string Uses = "func use<T>(v: objref/T) -> i32\n    T is Reads\n    return v.read()\nfunc item<T>(v: objref/T) -> i32\n    T is Reads\n    let f = T.read\n    return f(v)\nfunc given<T>(v: objref/T, n: i32 = v.read()) -> i32\n    T is Reads\n    return n\nfunc look<T>(v: objref/T) -> ref{v}/string\n    T is Reads\n    return v.look()\nfunc shown<T>(v: objref/T, n: ref{v}/string = v.look()) -> ref{v}/string\n    T is Reads\n    return n\n";

    [Theory]
    [InlineData("Owner", "let owner = Leaf<i32>.init()@obj\nrequire owner.read() == 7 else => $abort(\"owner\")")]
    [InlineData("Rc", "let owner = Leaf<i32>.init()@rc\nrequire owner.read() == 7 else => $abort(\"rc\")")]
    [InlineData("Arc", "let owner = Leaf<i32>.init()@arc\nrequire owner.read() == 7 else => $abort(\"arc\")")]
    [InlineData("Ref", "let owner = Leaf<i32>.init()@obj\nlet r = owner@objref\nrequire r.read() == 7 else => $abort(\"ref\")")]
    [InlineData("Uniq", "var owner = Leaf<i32>.init()@obj\nlet r = owner@objuniq\nrequire r.read() == 7 else => $abort(\"uniq\")")]
    [InlineData("Result", "let owner = Leaf<i32>.init()@obj\nlet r = owner.view()\nrequire r == 7 else => $abort(\"result\")")]
    [InlineData("Erased", "let owner = Leaf<i32>.init()@obj\nlet r = owner@objref/Base\nrequire r.read() == 7 else => $abort(\"erased\")")]
    [InlineData("Tuple", "let owner = (Leaf<i32>.init()@obj, 1)\nrequire owner.0.read() == 7 else => $abort(\"tuple\")")]
    [InlineData("Stored", "func read(r: ref/(obj/Leaf<i32>)) -> i32 => r.read()\nlet owner = Leaf<i32>.init()@obj\nrequire read(owner@ref) == 7 else => $abort(\"stored\")")]
    [InlineData("StoredView", "func read(r: ref/objref{origin a}/Leaf<i32>) -> i32 => r.read()\nlet owner = Leaf<i32>.init()@obj\nlet view = owner@objref\nrequire read(view@ref) == 7 else => $abort(\"stored view\")")]
    [InlineData("Generic", "func read<T>(r: objref/Leaf<T>) -> i32\n    T is Owned\n    return r.read()\nlet owner = Leaf<i32>.init()@obj\nrequire read(owner@objref) == 7 else => $abort(\"generic\")")]
    public void SharedObjectBaseCallsUseTheOriginalHeaderAndLoan(string name, string body)
        => ScalarEmissionTest.EmitFixture("InheritedObject" + name, Types + body, string.Empty);

    // SPEC 6.4.5, 8.6.2, 9.6.1 (PLAN G83, G3685): a base's member implements a requirement with an `objref/Self` receiver for the derived Type. The
    // witness has the object's own header and its Loan covers the whole object: an override reaches its derived Fields, by a call, a Function
    // Item, a default argument's call and the base's own generic use.
    [Theory]
    [InlineData("Plain", "struct Leaf : Base\n    public let own: i32 = 9\n    public init() : base() => ()\n", "require use<Leaf>(owner) == 7 else => $abort(\"plain\")\nrequire owner.own == 9 else => $abort(\"own\")\n")]
    [InlineData("Override", Override, "require use<Leaf>(owner) == 16 else => $abort(\"call\")\nrequire item<Leaf>(owner) == 16 else => $abort(\"item\")\nrequire given<Leaf>(owner) == 16 else => $abort(\"default\")\nrequire owner.run() == 16 else => $abort(\"base code\")\nrequire use(owner@objref/Base) == 16 else => $abort(\"view\")\nlet whole = Base.init()@obj\nrequire use(whole@objref) == 7 else => $abort(\"base\")\n")]
    [InlineData("Middle", "open struct Middle : Base\n    public let mid: i32 = 20\n    public init() : base() => ()\n    override func read(self: objref/Self) -> i32 => self.mid\nstruct Leaf : Middle\n    public let own: i32 = 30\n    public init() : base() => ()\n    override func read(self: objref/Self) -> i32 => self.own + base.read()\n", "require use<Leaf>(owner) == 50 else => $abort(\"leaf\")\nrequire use(owner@objref/Middle) == 50 else => $abort(\"view\")\nlet middle = Middle.init()@obj\nrequire use<Middle>(middle) == 20 else => $abort(\"middle\")\n")]
    [InlineData("Lent", Override, "Console.writeLine(\"\\(look<Leaf>(owner)) \\(shown<Leaf>(owner))\")\nowner@objuniq.word = \"later\"\nConsole.writeLine(\"\\(look<Leaf>(owner)) \\(shown<Leaf>(owner))\")\n", "leaf leaf\nlater later\n")]
    public void AnInheritedConformanceRunsItsMemberOnTheWholeObject(string name, string derived, string body, string output = "")
        => ScalarEmissionTest.EmitFixture("InheritedObjectWitness" + name, Conforming + derived + Uses + "var owner = Leaf.init()@obj\n" + body, output);

    // SPEC 6.4.5, 15.6.3: what the witness lends, called or in a default argument, keeps the whole object lent, its derived Fields included.
    [Theory]
    [InlineData("let kept = look<Leaf>(owner)\nowner@objuniq.word = \"later\"\nConsole.writeLine(kept)\n")]
    [InlineData("let kept = shown<Leaf>(owner)\nowner@objuniq.word = \"later\"\nConsole.writeLine(kept)\n")]
    public void AnInheritedConformancesResultKeepsTheObjectLent(string body)
        => Assert.Equal("1*ComparisonLoanConflict_Kd", DiagnosticCorpus.RecordProfile(Conforming + Override + Uses + "var owner = Leaf.init()@obj\n" + body, "Application"));

    // SPEC 3.4.3, 9.6.1, 13.5.5 (E9, PLAN U7's R1; DECISIONS R5-M114): an inherited base getter and ref/Self method reached through
    // reference layers read the base subobject of the value or object below them, and a virtual call there dispatches on that object.
    [Theory]
    [InlineData("RefRef", "ref/ref{origin a}/Leaf", "var owner = Leaf.init()\nlet view = owner@ref\n", "view@ref", false)]
    [InlineData("UniqUniq", "uniq/uniq{origin a}/Leaf", "var owner = Leaf.init()\nvar view = owner@uniq\n", "view@uniq", false)]
    [InlineData("RefObj", "ref/(obj/Leaf)", "var owner = Leaf.init()@obj\n", "owner@ref", true)]
    [InlineData("RefRc", "ref/(rc/Leaf)", "let owner = Leaf.init()@rc\n", "owner@ref", true)]
    [InlineData("UniqObj", "uniq/(obj/Leaf)", "var owner = Leaf.init()@obj\n", "owner@uniq", true)]
    public void ReceiversThroughReferenceLayersReadTheirBaseSubobject(string name, string parameter, string setup, string argument, bool objects)
    {
        var source = "open struct Base\n    public let n: i32 = 7\n    public computed twice: i32\n        get(self: ref/Self) => self.n * 2\n" +
            "    public init() => ()\n    public func read(self: ref/Self) -> i32 => self.n\n    public virtual func slot(self: objref/Self) -> i32 => 1\n" +
            "struct Leaf : Base\n    public let m: i32 = 100\n    public init() : base() => ()\n    override func slot(self: objref/Self) -> i32 => self.m\n" +
            $"func probe(r: {parameter}) -> i32\n    require r.read() == 7 else => $abort(\"read\")\n    require r.twice == 14 else => $abort(\"getter\")\n" +
            (objects ? "    require r.slot() == 100 else => $abort(\"slot\")\n" : string.Empty) + "    return 0\n" +
            setup + $"require probe({argument}) == 0 else => $abort(\"probe\")\nConsole.writeLine(\"layers\")\n";
        ScalarEmissionTest.EmitFixture("InheritedObjectReceiverLayers" + name, source, "layers\n");
    }

    [Fact]
    public void DirectBaseCallsAndCapturesUseTheSameObjectProjection()
    {
        const string Source = "open struct Base\n    public var value: i32 = 7\n    public func read(self: objref/Self) -> i32 => self.value\nstruct Leaf : Base\n    public init() => ()\n    public func readAgain(self: objref/Self) -> i32\n        let f = func[self]() -> i32 => base.read() + 1\n        return f()\nlet owner = Leaf.init()@obj\nrequire owner.readAgain() == 8 else => $abort(\"base\")";
        NativeAllocationAudit.WriteFixture("InheritedObjectBaseCapture", Source, 1, 1, 20);
    }

    [Fact]
    public void UnboundCallsStillRequireAnExplicitBaseView()
    {
        var c = MinimalEmissionTest.Analyze(Types + "func read(r: objref/Leaf<i32>) -> i32 => Base.read(r)");
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Equal(DiagnosticCode.NoApplicableOverload_Kd, Assert.Single(c.Binding.Issues).Code);
        ScalarEmissionTest.EmitFixture("InheritedObjectUnbound", Types + "func read(r: objref/Leaf<i32>) -> i32 => Base.read(r@objref/Base)\nlet owner = Leaf<i32>.init()@obj\nrequire read(owner@objref) == 7 else => $abort(\"unbound\")", string.Empty);
    }

    [Fact]
    public void TransitiveObjectBaseCallsKeepTheCompleteBoundPath()
        => ScalarEmissionTest.EmitFixture("InheritedObjectTransitive", Types.Replace("struct Leaf<T> : Base", "open struct Middle : Base\n    protected init() => ()\nstruct Leaf<T> : Middle", StringComparison.Ordinal) + "let owner = Leaf<i32>.init()@obj\nrequire owner.read() == 7 else => $abort(\"transitive\")", string.Empty);

    [Theory]
    [InlineData("func bad<T>(r: objref/Leaf<T>) -> i32 => r.read()", "UnprovenConstraint_Kd")]
    [InlineData("func bad(n: ref/i32, r: objref/Leaf<ref{n}/i32>) -> i32 => r.read()", "UnprovenConstraint_Kd")]
    public void ErasureRequiresOwnedAfterSelectingTheMember(string source, string code)
    {
        var path = Path.GetFullPath("object-base-erasure.kimi");
        var c = MinimalEmissionTest.Analyze(Types + source, path);
        c.Binding.ReportDiagnostics();
        var shown = Assert.Single(TestDiagnostics.Of(c));
        Assert.Equal(code, shown.Code);
        Assert.Equal("r.read()", shown.Text);
        Assert.Contains("Owned", shown.Explanation, StringComparison.Ordinal);
        Assert.DoesNotContain("NoApplicable", shown.Code, StringComparison.Ordinal);
        c.Diagnostics.AddInput(c.Diagnostics.FindDocument(path)!, c.Kotonoha);
        var result = c.Diagnostics.Finalize();
        var record = Assert.Single(result.Diagnostics);
        Assert.Equal(DiagnosticCategory.Proof, record.Category);
        var console = new DiagnosticContractTest.DiagnosticConsole();
        new Kimigayo(console).Render(result, string.Empty);
        Assert.Contains("Owned", console.Text, StringComparison.Ordinal);
        output.WriteLine(console.Text);
        var identity = SourceIdentity.FromPath(path);
        foreach (var related in new[] { false, true })
        {
            var sent = Assert.Single(DiagnosticPlacement.Place(new(CheckOutcome.Completed, false, TestPresence.No, result), [identity], identity, related)[identity]);
            Assert.Equal(record.Display!.Range, sent.Range);
            Assert.Contains("Owned", sent.Message, StringComparison.Ordinal);
            output.WriteLine(System.Text.Json.JsonSerializer.Serialize(sent));
        }

        Assert.False(c.Generate(TextWriter.Null));
    }

    [Fact]
    public void ExactViewTargetsNeedNoOwnedErasure()
    {
        var source = "struct Box<T>\n    public let item: T\n    public init(item: T) => self.item = item@move\n    public func read(self: objref/Self) -> i32 => 7\nfunc read<T>(r: objref/Box<T>) -> i32 => r.read()\nlet n: i32 = 1\nlet owner = Box<ref/i32>.init(n@ref)@obj\nrequire read(owner@objref) == 7 else => $abort(\"exact\")";
        ScalarEmissionTest.EmitFixture("InheritedObjectExact", source, string.Empty);
    }

    [Fact]
    public void EditingTheOwnedPremiseRevokesAndRebuildsErasureEvidence()
    {
        const string Operation = "func read<T>(r: objref/Leaf<T>) -> i32\n    T is Owned\n    return r.read()";
        var c = MinimalEmissionTest.Analyze(Types + Operation);
        var clause = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<IsKoto>());
        var call = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>(), x => x.Method is MemberAccessKoto);
        var original = clause.Right;
        var donor = MinimalEmissionTest.Analyze(Types + Operation.Replace("T is Owned", "T is Copy", StringComparison.Ordinal));
        var changed = Assert.Single(KotoTree.Walk(donor.Kotonoha.RootKoto).OfType<IsKoto>()).Right;
        ParseTestHelper.Detach(changed, new CodeBlockKoto(changed.CodeContext));
        Assert.True(KotoHelper.Replace(clause, original, changed));
        Assert.Null(call.CallOf());
        Assert.False(c.Bind().IsComplete);
        Assert.Equal(DiagnosticCode.UnprovenConstraint_Kd, Assert.Single(c.Binding.Issues).Code);
        Assert.True(KotoHelper.Replace(clause, changed, original));
        Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
        Assert.NotNull(call.CallOf());
    }

    [Fact]
    public void ALocalPayloadBorrowCannotBeHiddenByErasure()
    {
        var source = Types.Replace("public init() => ()", "public let item: T\n    public init(item: T) => self.item = item@move", StringComparison.Ordinal) + "let n: i32 = 1\nlet owner = Leaf<ref/i32>.init(n@ref)@obj\n_ = owner.read()";
        var c = MinimalEmissionTest.Analyze(source);
        c.Binding.ReportDiagnostics();
        var shown = Assert.Single(TestDiagnostics.Of(c));
        // The inferred local Origin has no static proof at Binding's erasure deadline.
        Assert.Equal("UnprovenConstraint_Kd", shown.Code);
        Assert.Equal("owner.read()", shown.Text);
        Assert.Contains("Owned", shown.Explanation, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("owner = Leaf<i32>.init()@obj")]
    [InlineData("owner.value = 9")]
    public void ReturnedLoansStillProtectTheCompletePayload(string update)
    {
        var records = DiagnosticCorpus.Check(Types + "var owner = Leaf<i32>.init()@obj\nlet r = owner.view()\n" + update + "\n_ = r").Diagnostics;
        Assert.Equal("ComparisonLoanConflict_Kd", Assert.Single(records).Code);
    }

    // SPEC 6.4.5, 15.6.4: a virtual receiver borrow covers the derived Fields, which the view's own Type does not show, so what the override
    // lends keeps the object. Fail-before on 429ace819: accepted, and the native program read the freed object.
    [Theory]
    [InlineData("_ = o@move", "ComparisonLoanConflict_Kd")]
    [InlineData("o = Square.init(91)@obj@obj/Shape", "ComparisonLoanConflict_Kd")]
    [InlineData("()", null)]
    public void AVirtualResultProtectsTheFieldsItsViewHides(string update, string? expected)
    {
        const string Shapes = "open struct Shape\n    public init() => ()\n    public virtual func side(self: objref/Self) -> ref/i32 => $abort(\"none\")\n" +
            "struct Square : Shape\n    var a: i32\n    public init(a: i32) : base() => self.a = a\n    override func side(self: objref/Self) -> ref/i32 => self.a@ref\n";
        var records = DiagnosticCorpus.Check(Shapes + $"var o = Square.init(7)@obj@obj/Shape\nlet r = o.side()\n{update}\nlet s = r@follow").Diagnostics;
        Assert.Equal(expected, records.SingleOrDefault()?.Code);
    }

    // SPEC 3.4.2 ("for an object borrow: the object"), 6.4.5, 7.3.3, 15.6.2, 15.6.4 (PLAN G2617): a base method's object borrow, of a nonvirtual
    // method or a direct base call too, lends the whole object, since its body reaches the derived Fields (a virtual call, the view it
    // returns); the method's contract decides, not its body, so one that reads base Fields alone keeps the object too. A `ref/Self` method
    // lends the base subobject (SPEC 9.6.1). Fail-before on bb7bcf58f: the first ten were accepted, and the native programs of all but the eighth
    // read the freed array.
    [Theory]
    [InlineData("let r = o.look()\no.items = [9]\n_ = r@follow", "ComparisonLoanConflict_Kd")]
    [InlineData("_ = o.both(o.items@uniq)", "CallActivationConflict_Kd")]
    [InlineData("let v = o.me()\nlet r = v.side()\no.items = [9]\n_ = r@follow", "ComparisonLoanConflict_Kd")]
    [InlineData("let v = o@objuniq\nlet r = v.look()\nv.items = [9]\n_ = r@follow", "ComparisonLoanConflict_Kd")]
    [InlineData("_ = o.inner()", "ComparisonLoanConflict_Kd", "self.look()")]
    [InlineData("_ = o.inner()", "ComparisonLoanConflict_Kd", "base.look()")]
    [InlineData("_ = o.inner()", "ComparisonLoanConflict_Kd", "base.relay()")]
    [InlineData("let r = o.view()\no.items = [9]\n_ = r@follow", "ComparisonLoanConflict_Kd")]
    [InlineData("let r = o.pick()\no.items = [9]\n_ = r@follow", "ComparisonLoanConflict_Kd")]
    [InlineData("var bag: Array<ref/i32> = []\no.keep(bag@uniq)\no.items = [9]\n_ = bag[0]@follow", "ComparisonLoanConflict_Kd")]
    [InlineData("let r = o.peek()\no.items = [9]\n_ = r@follow", null)]
    [InlineData("let r = o.look()\nlet q = o.items[0]@ref\n_ = r@follow + q@follow\no.items = [9]", null)]
    [InlineData("let c = Square.init()@rc\nlet r = c.look()\nlet d = c@clone\n_ = r@follow + d.look()@follow", null)]
    [InlineData("var c = Square.init()@arc\nlet r = c.look()\nc = Square.init()@arc\n_ = r@follow", "ComparisonLoanConflict_Kd")]
    public void AnObjectReceiverOfABaseMethodLendsTheWholeObject(string body, string? expected, string inner = "self.side()@follow")
    {
        var shapes = "open struct Shape\n    public var count: i32 = 3\n    public init() => ()\n" +
            "    public virtual func side(self: objref/Self) -> ref/i32 => $abort(\"none\")\n    public virtual func relay(self: objref/Self) -> ref/i32 => self.side()\n" +
            "    public func look(self: objref/Self) -> ref/i32 => self.side()\n    public func me(self: objref/Self) -> objref/Shape => self\n" +
            "    public func pick(self: objref/Self, r: ref{self}/i32 = self.look()) -> ref{self}/i32 => r\n" +
            "    public func keep(self: objref/Self, bag: uniq/Array<ref{self}/i32>) => bag.append(self.side())\n" +
            "    public func view(self: objref/Self) -> ref/i32 => self.count@ref\n    public func peek(self: ref/Self) -> ref/i32 => self.count@ref\n" +
            "    public func both(self: objref/Self, other: uniq/Array<i32>) -> i32\n        let r = self.side()\n        other@follow = [9]\n        return r@follow\n" +
            "struct Square : Shape\n    public var items: Array<i32>\n    public init() : base() => self.items = [7]\n    override func side(self: objref/Self) -> ref/i32 => self.items[0]@ref\n" +
            $"    public func inner(self: objuniq/Self) -> i32\n        let r = {inner}\n        self.items = [9]\n        return r\n";
        var records = DiagnosticCorpus.Check(shapes + "var o = Square.init()@obj\n" + body).Diagnostics;
        Assert.Equal(expected, records.SingleOrDefault()?.Code);
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmObjectBaseCallsReuseAllPlans()
    {
        var c = MinimalEmissionTest.Analyze(Types + "let owner = Leaf<i32>.init()@obj\nlet r = owner.view()\n_ = r\n_ = owner.read()");
        Assert.True(c.Generate(TextWriter.Null), MinimalEmissionTest.Describe(c));
        var valid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete));
        c.Binding.CheckStartup(OutputKind.Application);
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Analyze().IsVerified));
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Generate(TextWriter.Null)));
        Assert.True(valid);
    }
}
