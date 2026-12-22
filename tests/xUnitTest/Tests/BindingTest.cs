// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Reflection;
using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

public class BindingTest
{
    // PLAN G375: a kept Proven is a state on the symbol, so a warm Bind's reads of a signature allocate nothing.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmBindOfSignatureReadsAllocatesNothing()
    {
        var compilation = CompilationTestHelper.ParseSuccess(
            "contract C\n    func m(self: ref/Self) -> i32\nstruct S\n    Self is C\n    public init() => ()\n    public func m(self: ref/Self) -> i32 => 1\n" +
            "struct Box<T>\n    T is C\n    public init() => ()\nfunc take(b: ref/Box<S>) -> i32 => 1\nfunc a(b: ref/Box<S>) -> i32 => take(b)\nfunc c(b: ref/Box<S>) -> i32 => take(b)");
        Assert.True(compilation.Bind().IsComplete, Describe(compilation));
        Assert.Equal(0, AllocationMeasurement.Measure(() => compilation.Bind()));
    }

    // PLAN G724, B4: a member access's side is published beside its selection in a pass family (MemberSelections, R7-N5 B1b-2), so
    // a warm Bind of Type-side, value-side, constructor and Case accesses allocates nothing.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmBindOfMemberSidesAllocatesNothing()
    {
        var compilation = CompilationTestHelper.ParseSuccess(
            "enum Message\n    Quit\n    Write(i32)\nstruct S\n    public init() => ()\n    public func m(self: ref/Self) -> i32 => 1\n" +
            "    public func make() -> S => S.init()\nfunc f(s: ref/S) -> i32 => s.m()\nfunc g() -> Message => Message.Write(1)\nfunc h() -> S => S.make()");
        Assert.True(compilation.Bind().IsComplete, Describe(compilation));
        Assert.Equal(0, AllocationMeasurement.Measure(() => compilation.Bind()));
    }

    // R7-N1 c-b (F's N1c ruling 28: K2): a member access's left read through a proved projection supplies its premises to its use scope's
    // kept layer (BindingScope.EvaluatedPremises), so a warm Bind of a Case through a concrete receiver's projection (rb47v) and through a
    // nested projection a Contract clause normalizes (dq7v) allocates nothing. R7-C2e2 e2-5b 6 (T): neither does a struct-region clause
    // whose projection's route a premise proves (third-sv), read through ContractType's answer.
    [Trait("Purpose", "Allocation")]
    [Theory]
    [InlineData("contract C<T>\n    associate Item\nenum M\n    A\n    B(i32)\n    public func f(self) -> i32 => 1\nstruct S\n    Self is C<i32>\n    associate C<i32>.Item is M\nfunc g() -> i32 => S.(C<i32>).Item.A.f()\n")]
    [InlineData("enum M\n    A\n    B(i32)\n    public func f(self) -> i32 => 1\n    public func make() -> i32 => 7\ncontract D\n    associate X\n    Self.(D).X is M\ncontract C\n    associate Item is D\nfunc g<T>() -> i32\n    T is C\n    return T.(C).Item.(D).X.A.f()\n")]
    [InlineData("contract D\ncontract C\n    associate X\nstruct Box<A>\n    Self is C when A is D\n    associate C.X is A\nstruct S<U>\n    U is D\n    Box<U>.(C).X is D\n    var u: U\n")]
    public void WarmBindOfAProjectionLeftAllocatesNothing(string source)
    {
        var compilation = CompilationTestHelper.ParseSuccess(source);
        Assert.True(compilation.Bind().IsComplete, Describe(compilation));
        Assert.Equal(0, AllocationMeasurement.Measure(() => compilation.Bind()));
    }

    [Fact]
    public void PipelineBindsExistingNodesAndRetainsCallPlans()
    {
        var compilation = CompilationTestHelper.ParseSuccess("func add(x: i32, y: i32) -> i32 => x + y\nlet result = add(1, 2)");
        var nodes = KotoTree.Walk(compilation.Kotonoha.RootKoto).ToArray();
        var call = Assert.Single(nodes.OfType<InvocationKoto>());
        Assert.True(compilation.Bind().IsComplete, Describe(compilation));
        Assert.Equal(nodes, KotoTree.Walk(compilation.Kotonoha.RootKoto));
        Assert.Equal("i32", call.TypeOf()!.Name);
        Assert.Equal("add", call.CallOf()!.Target.Name);
        Assert.Equal(new[] { 0, 1 }, call.CallOf()!.ArgumentToParameter.ToArray());
        var plan = call.CallOf();
        var symbol = call.SymbolOf();
        Assert.True(compilation.Bind().IsComplete, Describe(compilation));
        Assert.Same(symbol, call.SymbolOf());
        Assert.Same(plan, call.CallOf());
        Assert.Empty(TestDiagnostics.Of(compilation));
    }

    [Fact]
    public void UnresolvedSyntaxSurvivesUntilGeneratedDeclarationsAreIntegrated()
    {
        var compilation = CompilationTestHelper.ParseSuccess("group Demo\n    func read() -> i32 => generated()");
        var call = Assert.Single(KotoTree.Walk(compilation.Kotonoha.RootKoto).OfType<InvocationKoto>());
        var group = Assert.Single(compilation.Kotonoha.RootKoto.NestedContainers);
        var provisional = compilation.Binding.Bind(BindingMode.Provisional);
        Assert.False(provisional.IsComplete);
        Assert.Equal(BindingState.Unresolved, call.StateOf());
        Assert.Empty(compilation.Binding.Issues);
        compilation.Kotonoha.CreateCodeContext().Parse(group, "func generated() -> i32 => 42");
        Assert.True(compilation.Binding.Bind(BindingMode.Final).IsComplete, Describe(compilation));
        Assert.Same(call, Assert.Single(KotoTree.Walk(compilation.Kotonoha.RootKoto).OfType<InvocationKoto>()));
        Assert.Equal("generated", call.CallOf()!.Target.Name);
    }

    [Fact]
    public void AddedOverloadInvalidatesPreviouslySuccessfulSelection()
    {
        var compilation = CompilationTestHelper.ParseSuccess("group Demo\n    func f(x: i32) -> i32 => x\n    func read() -> i32 => f(1)");
        var call = Assert.Single(KotoTree.Walk(compilation.Kotonoha.RootKoto).OfType<InvocationKoto>());
        compilation.Binding.Bind(BindingMode.Provisional);
        Assert.Equal(BindingState.Resolved, call.StateOf());
        compilation.Kotonoha.CreateCodeContext().Parse(Assert.Single(compilation.Kotonoha.RootKoto.NestedContainers), "func f(x: i64) -> i32 => 1");
        Assert.False(compilation.Binding.Bind(BindingMode.Final).IsComplete);
        Assert.Null(call.CallOf());
        Assert.Contains(compilation.Binding.Issues, x => x.Code == DiagnosticCode.AmbiguousBinding_Kd);
    }

    [Theory]
    [InlineData("let result = absent", DiagnosticCode.UnresolvedBinding_Kd)]
    [InlineData("let x: i32 = true", DiagnosticCode.TypeMismatch_Kd)]
    [InlineData("let x = 1\nlet x = 2", DiagnosticCode.DuplicateBinding_Kd)]
    [InlineData("func f(x: i32) => x\nfunc f(y: i32) -> i64 => 1", DiagnosticCode.DuplicateBinding_Kd)]
    [InlineData("func f<T>(x: T) => x\nfunc f<U>(x: U) => x", DiagnosticCode.DuplicateBinding_Kd)]
    [InlineData("func f() -> i32 => 1\nfunc g()\n    let f = 1\n    f()", DiagnosticCode.NotCallable_Kd)]
    [InlineData("func inc(x: i32) -> i32 => x\nfunc g() -> i32\n    return inc(1)(2)", DiagnosticCode.NotCallable_Kd)] // SPEC 12.5.2: an invocation is called by its value (nc1r; dev 34d96c664 accepted it as inc(2): wrong code)
    [InlineData("func f() => return 1", DiagnosticCode.TypeMismatch_Kd)]
    [InlineData("let x: i8 = 128", DiagnosticCode.InvalidNumericLiteral_Kd)]
    [InlineData("let x: f32 = 1e100", DiagnosticCode.InvalidNumericLiteral_Kd)]
    [InlineData("let x = 1\nfunc f() => x", DiagnosticCode.InvalidCaptureBinding_Kd)]
    [InlineData("let x: u32 = 1\nlet y = -x", DiagnosticCode.OperatorNotDefined_Kd)]
    [InlineData("var x: f64 = 1.0\nx %= 2.0", DiagnosticCode.NonIntegerOperand_Kd)]
    [InlineData("var x: f64 = 1.0\nx <<= 1", DiagnosticCode.NonIntegerOperand_Kd)]
    [InlineData("let x: i32 = 1\nlet y = x << 1.0", DiagnosticCode.InvalidShiftCount_Kd)]
    [InlineData("let x = true < false", DiagnosticCode.OperatorNotDefined_Kd)]
    [InlineData("let x = true & false", DiagnosticCode.NonNumericOperand_Kd)]
    [InlineData("let x = 'a' + 'b'", DiagnosticCode.NonNumericOperand_Kd)]
    [InlineData("let x = \"a\" - \"b\"", DiagnosticCode.NonNumericOperand_Kd)]
    [InlineData("let x = \"a\" + \"b\"", DiagnosticCode.NonNumericOperand_Kd)]
    [InlineData("var s = \"a\"\ns += \"b\"", DiagnosticCode.NonNumericOperand_Kd)]
    [InlineData("let x: i32 = -1.5", DiagnosticCode.TypeMismatch_Kd)]
    public void FinalBindingRejectsInvalidProgramsWithoutDuplicatingIssues(string source, DiagnosticCode code)
    {
        var compilation = CompilationTestHelper.ParseSuccess(source);
        Assert.False(compilation.Bind().IsComplete);
        Assert.Contains(compilation.Binding.Issues, issue => issue.Code == code);
        var count = compilation.Binding.Issues.Count;
        Assert.False(compilation.Bind().IsComplete);
        Assert.Equal(count, compilation.Binding.Issues.Count);
    }

    // SPEC 11.6, 23.1.2 (DECISIONS BU-105): a cycle of inferred Properties is recorded once, at the declaration whose header started
    // first; each other declaration on it, and a dependent beside it, rests on that record (the Signature query's Error, R7-D2 d2), so
    // their derived records (DerivedIssues) are not shown beside it. The query state of a header lives one pass, so binding again gives
    // the same records.
    [Theory]
    [InlineData("group Values\n    var a = b\n    var b = a", "CyclicBinding_Kd var a = b", "var b = a")]
    [InlineData("group Values\n    var a = Values.b\n    var b = a", "CyclicBinding_Kd var a = Values.b", "var b = a")]
    [InlineData("group Values\n    var a = b\n    var b = c\n    var c = a", "CyclicBinding_Kd var a = b", "var b = c|var c = a")]
    [InlineData("group Values\n    var a = b\n    var b = a\n    var c = a + 1", "CyclicBinding_Kd var a = b", "var b = a|var c = a + 1")]
    [InlineData("group Values\n    var a = b\n    var b = a\n    var c: i32 = 1", "CyclicBinding_Kd var a = b", "var b = a")]
    [InlineData("group Values\n    let c = b + 1\n    let a = b\n    let b = a", "CyclicBinding_Kd let b = a", "let c = b + 1|let a = b")]
    [InlineData("func useB() -> i32\n    let x = Values.b\n    return x\ngroup Values\n    public let a = b\n    public let b = a", "CyclicBinding_Kd let a = b", "let x = Values.b|public let b = a")]
    [InlineData("group Values\n    var a: i32 = b\n    var b = a", "", "")]
    [InlineData("group Values\n    var a: i32 = b\n    var b = c\n    var c = a", "", "")]

    // G812 ruling 173 (SPEC 11.6 with 9.6): a Name left of both readings whose value path needs the Property's own Type is a cycle, though
    // the Type path forms that Type; an annotation breaks it (the value path then fails over i32 and the Type path is the sole success).
    [InlineData("group T\n    public let b: i32 = 1\ngroup G\n    let T = T.b", "CyclicBinding_Kd let T = T.b", "")]
    [InlineData("group T\n    public let b: i32 = 1\ngroup G\n    var T = T.b", "CyclicBinding_Kd var T = T.b", "")]
    [InlineData("group T\n    public let b: i32 = 1\ngroup G\n    let T = U\n    let U = T.b", "CyclicBinding_Kd let T = U", "")]
    [InlineData("group T\n    public let b: i32 = 1\ngroup G\n    var T = U\n    var U = T.b", "CyclicBinding_Kd var T = U", "")]
    [InlineData("group T\n    public let b: i32 = 1\ngroup G\n    let T: i32 = T.b", "", "")]
    [InlineData("group T\n    public let b: i32 = 1\ngroup G\n    var T: i32 = T.b", "", "")]
    [InlineData("group T\n    public let b: i32 = 1\ngroup G\n    let T = U\n    let U: i32 = T.b", "", "")]
    [InlineData("group T\n    public let b: i32 = 1\ngroup G\n    let c = 2\n    let T = c\n    let d = T.b", "", "")]
    public void APropertyCycleIsRecordedOnceAtItsFirstHeaderInEveryPass(string source, string records, string derived)
    {
        var compilation = CompilationTestHelper.ParseSuccess(source);
        for (var pass = 0; pass < 2; pass++)
        {
            Assert.Equal(records.Length == 0, compilation.Bind().IsComplete);
            Assert.Equal(records, string.Join('|', CompilationTestHelper.BindingErrors(compilation).OrderBy(static x => x.Span.Start).Select(static x => $"{x.Code} {x.Text}")));
            Assert.Equal(derived, string.Join('|', compilation.Binding.DerivedIssues.OrderBy(static x => x.Node.Span.Start).Select(static x => x.Node.ToString())));
        }
    }

    // G812 ruling 174 (SPEC 7.7.1, 10.5.4, 11.6): typing an initializer needs an anonymous function's Type, which its header gives (a
    // written result, or the expected signature's), not its body, which the variable binding checks with the Property's parts; so a use
    // of the Property in that body is no cycle in either pass. A Closure in static storage and its call stay located limits. Its
    // environment is empty: a written `[]`, or no runtime binding visible at the literal (SPEC 9.3: a local only after its declaration,
    // so neither the local whose initializer holds the literal nor a later one; G812 ruling 182). A named function's header alone types
    // the initializer (SPEC 10.5: its result is written or Unit; PLAN G1973): neither its body nor a default is part of it.
    [Theory]
    [InlineData("group V\n    let f = func () -> i32 => V.a\n    let a = f()")]
    [InlineData("group V\n    let a = f()\n    let f = func () -> i32 => V.a")]
    [InlineData("group G\n    public let f = func () -> i32 => G.f()")]
    [InlineData("group T\n    public let b: i32 = 1\ngroup G\n    let T = func () -> i32 => T.b")]
    [InlineData("group V\n    let f = func () -> i32 => V.g()\n    let g = f")]
    [InlineData("group V\n    let a = run(func () => V.b)\n    let b = a\n    func run(f: () -> i32) -> i32 => f()")]
    [InlineData("group V\n    let a = match Option.Some(1)\n        Option.Some(let x) => (func [] () -> i32 => V.b)()\n        .None => 0\n    let b = a")]
    [InlineData("group V\n    let a = match Option.Some(1)\n        Option.Some(let x) => x\n        .None\n            let r = (func () -> i32 => V.b)()\n            yield r\n    let b = a")]
    [InlineData("group V\n    let a = match Option.Some(1)\n        Option.Some(let x) => x\n        .None\n            _ = (func () -> i32 => V.b)()\n            let z = 1\n            yield z\n    let b = a")]
    [InlineData("group V\n    let a = match Option.Some(1)\n        Option.Some(let x) => x\n        .None\n            yield (func () -> i32 => V.b)()\n    let b = a")]
    [InlineData("group V\n    let a = match Option.Some(1)\n        Option.Some(let x) => x\n        .None\n            func mid() -> i32 => V.b\n            yield mid()\n    let b = a")]
    [InlineData("group V\n    let a = match Option.Some(1)\n        Option.Some(let x) => x\n        .None\n            func mid(n: i32 = V.b) -> i32 => n\n            yield mid()\n    let b = a")]
    public void AFunctionsHeaderTypesItsPropertyWithoutItsBody(string source)
    {
        var compilation = CompilationTestHelper.ParseSuccess(source);
        for (var pass = 0; pass < 2; pass++)
        {
            compilation.Bind();
            Assert.All(CompilationTestHelper.BindingErrors(compilation), static x => Assert.Equal(nameof(DiagnosticCode.Unsupported_Kd), x.Code));
        }
    }

    // G812 rulings 174, 176 (SPEC 23.1.2): the body the header left keeps its own records, bound once with the Property's parts, in a cycle
    // too (the drain on the Error path), the literal before the re-entry or after it in the same computation. A named function's rest
    // does too (PLAN G1973), also where the initializer binds again, since it is unresolved, with the function in it (its result failed), and
    // in a literal that a failed header left (the last row: the drain itself leaves the function).
    [Theory]
    [InlineData("group V\n    let f = func () -> i32 => V.g\n    let g: bool = true", DiagnosticCode.TypeMismatch_Kd)]
    [InlineData("group V\n    let a = (b, func () -> i32 => nosuch)\n    let b = a", DiagnosticCode.UnresolvedBinding_Kd)]
    [InlineData("group V\n    let a = (func () -> i32 => nosuch, b)\n    let b = a", DiagnosticCode.UnresolvedBinding_Kd)]
    [InlineData("group V\n    let a = (func () -> i32 => V.g, b)\n    let b = a\n    let g: bool = true", DiagnosticCode.TypeMismatch_Kd)]
    [InlineData("group V\n    let a = match Option.Some(1)\n        Option.Some(let x) => x\n        .None\n            func mid() -> i32 => nosuch\n            yield V.b\n    let b = a", DiagnosticCode.UnresolvedBinding_Kd)]
    [InlineData("group V\n    let a = match Option.Some(1)\n        Option.Some(let x) => x\n        .None\n            let r = V.b\n            func mid() -> i32 => true\n            yield r\n    let b = a", DiagnosticCode.TypeMismatch_Kd)]
    [InlineData("group V\n    let a = match Option.Some(1)\n        Option.Some(let x) => x\n        .None\n            func mid() -> Missing\n                let t: string = 1\n                return 0\n            yield nosuch", DiagnosticCode.TypeMismatch_Kd)]
    [InlineData("group V\n    let a = match Option.Some(1)\n        Option.Some(let x) => x\n        .None\n            func mid() -> Missing\n                let t: string = 1\n                return 0\n            yield V.b\n    let b = a", DiagnosticCode.TypeMismatch_Kd)]
    [InlineData("group V\n    public let a = match Option.Some(1)\n        Option.Some(let x) => x\n        .None\n            let f = func () -> i32\n                func mid() -> i32 => nosuch\n                return mid()\n            yield V.b\n    public let b = a\npublic func main() => ()", DiagnosticCode.UnresolvedBinding_Kd)]
    public void ABodyTheHeaderLeftKeepsItsRecords(string source, DiagnosticCode code)
    {
        var compilation = CompilationTestHelper.ParseSuccess(source);
        for (var pass = 0; pass < 2; pass++)
        {
            compilation.Bind();
            Assert.Single(CompilationTestHelper.BindingErrors(compilation), x => x.Code == code.ToString());
        }
    }

    // G812 rulings 178, 181 (the owner's O-472 (a), widened by O-475 (a); a Q13 rule 2 exception): a capturing closure literal of an
    // inferred Property's initializer (a written capture list, or none and a runtime binding visible at it) keeps its body in the header
    // frame, since its receiver is its body's (ruling 179), so a re-entry through that body is the interim CyclicBinding_Kd at the first
    // header, on programs valid by SPEC 11.6 that dev rejects too. These rows go with the exception: when D-1007 (PLAN G1217) publishes
    // the literal's captures and receiver mode without binding its body, they expect acceptance.
    [Theory]
    [InlineData("group V\n    let a = match Option.Some(1)\n        Option.Some(let x) => (func () -> i32 => x + V.b)()\n        .None => 0\n    let b = a", "let a")]
    [InlineData("group V\n    let b = a\n    let a = match Option.Some(1)\n        Option.Some(let x) => (func () -> i32 => x + V.b)()\n        .None => 0", "let b")]
    [InlineData("group V\n    let a = match Option.Some(1)\n        Option.Some(let x) => (func [x] () -> i32 => x + V.b)()\n        .None => 0\n    let b = a", "let a")]
    [InlineData("group V\n    let a = match Option.Some(1)\n        Option.Some(let x) => (func [var x] () -> i32 => x + V.b)()\n        .None => 0\n    let b = a", "let a")]
    [InlineData("group V\n    let a = (func (y: i32) => (func () -> i32 => V.b)())(1)\n    let b = a", "let a")]
    [InlineData("group V\n    let a = match Option.Some(1)\n        Option.Some(let x) => x\n        .None\n            let z = 1\n            let r = (func () -> i32 => V.b)()\n            yield r + z\n    let b = a", "let a")]
    public void ACapturingLiteralKeepsTheInterimCycleUntilItsCapturesArePublished(string source, string declaration)
    {
        var compilation = CompilationTestHelper.ParseSuccess(source);
        for (var pass = 0; pass < 2; pass++)
        {
            compilation.Bind();
            var cycle = Assert.Single(CompilationTestHelper.BindingErrors(compilation), static x => x.Code == nameof(DiagnosticCode.CyclicBinding_Kd));
            Assert.StartsWith(declaration, cycle.Text, StringComparison.Ordinal);
        }
    }

    // G812 ruling 179 (SPEC 7.7.3, 7.7.4): a literal with a written non-empty capture list keeps its body in the header frame, as every
    // capturing literal does (a body moving a capture makes the call Consuming), so the checks the header runs read the classified
    // receiver: an Exclusive Closure (`var y`) is not erased to `() -> ()`, and a Consuming call of a Copy Closure is accepted.
    [Theory]
    [InlineData("group V\n    let a = (func (y: i32) => run(func [var y] () -> () => y += 1))(1)\n    func run(f: () -> ()) => f()", DiagnosticCode.TypeMismatch_Kd)]
    [InlineData("group V\n    let a = (func (y: i32) => (func [y] () -> i32 => y@move)())(1)", null)]
    public void AWrittenCaptureListKeepsTheReceiverItsBodyGives(string source, DiagnosticCode? code)
    {
        var compilation = CompilationTestHelper.ParseSuccess(source);
        for (var pass = 0; pass < 2; pass++)
        {
            compilation.Bind();
            var errors = CompilationTestHelper.BindingErrors(compilation);
            if (code is { } expected)
            {
                Assert.Contains(errors, x => x.Code == expected.ToString());
            }
            else
            {
                Assert.Empty(errors);
            }
        }
    }

    // DECISIONS BU-105: an edit between passes binds every header again, so a declaration added beside a chain sees the chain's Types.
    [Fact]
    public void AnEditBindsTheHeadersAgain()
    {
        var compilation = CompilationTestHelper.ParseSuccess("group Values\n    var a = 1\n    var b = a");
        Assert.True(compilation.Bind().IsComplete, Describe(compilation));
        compilation.Kotonoha.CreateCodeContext().Parse(Assert.Single(compilation.Kotonoha.RootKoto.NestedContainers), "var c = b\nvar d = d");
        Assert.False(compilation.Bind().IsComplete);
        Assert.Equal([DiagnosticCode.CyclicBinding_Kd], compilation.Binding.Issues.Select(static x => x.Code));
        var c = KotoTree.Walk(compilation.Kotonoha.RootKoto).OfType<PropertyKoto>().Single(static x => x.NameKoto.IdentifierName == "c");
        Assert.Equal("i32", c.TypeOf()!.Name);
    }

    // DECISIONS BU-105, SPEC 11.6: no query state crosses a pass, so annotating the declaration that carries a cycle's record binds the
    // corrected program in the next pass.
    [Fact]
    public void AnEditThatAnnotatesACycleBindsTheCorrectedProgram()
    {
        const string Cycle = "group Values\n    var a = b\n    var b = a";
        var compilation = CompilationTestHelper.ParseSuccess(Cycle);
        Assert.False(compilation.Bind().IsComplete);
        Assert.Contains(compilation.Binding.Issues, static x => x.Code == DiagnosticCode.CyclicBinding_Kd);
        var donor = Named(CompilationTestHelper.ParseSuccess(Cycle.Replace("var a = b", "var a: i32 = b", StringComparison.Ordinal)), "a");
        ParseTestHelper.Detach(donor, new CodeBlockKoto(donor.CodeContext));
        Assert.True(KotoHelper.Replace(Assert.Single(compilation.Kotonoha.RootKoto.NestedContainers), Named(compilation, "a"), donor));
        Assert.True(compilation.Bind().IsComplete, Describe(compilation));
        Assert.Equal("i32", Named(compilation, "b").TypeOf()!.Name);

        static PropertyKoto Named(Compilation c, string name)
            => KotoTree.Walk(c.Kotonoha.RootKoto).OfType<PropertyKoto>().Single(x => x.NameKoto.IdentifierName == name);
    }

    // DECISIONS BU-105: the declaration query state is inline on the symbol and stamped by the pass, so a warm Bind of Property headers
    // and a function header allocates nothing.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmBindOfHeadersAllocatesNothing()
    {
        var compilation = CompilationTestHelper.ParseSuccess("group Values\n    var a = 1\n    var b = a\n    var c = b\n    func f(x: i32) -> i32 => x + c");
        Assert.True(compilation.Bind().IsComplete, Describe(compilation));
        Assert.Equal(0, AllocationMeasurement.Measure(() => compilation.Bind()));
    }

    [Theory]
    [InlineData("let x: u64 = 1\nlet count: u8 = 3\nlet y = x << count", "u64")]
    [InlineData("let x: i64 = 1\nlet n: u8 = 3\nlet y = if true => x << n else => x >> n", "i64")]
    [InlineData("let x: i64 = 1\nlet n: u8 = 3\nlet y = if true => x << n else => 0", "i64")]
    [InlineData("let x: i32 = 1\nlet y = x << -1", "i32")]
    [InlineData("let n: u8 = 3\nlet y = if true => 1 << n else => 0", "i32")]
    [InlineData("var x: i16 = 1\nlet count: u32 = 3\nx >>= count\nlet y = x", "i16")]
    [InlineData("let y = \"\\(\"a\")\\(\"b\")\"", "string")]
    [InlineData("var s = \"a\"\ns = \"\\(s)b\"\nlet y = s@move", "string")]
    [InlineData("let y = 'a' < 'b'", "bool")]
    [InlineData("let y = \"a\" >= \"b\"", "bool")]
    [InlineData("let y = () == ()", "bool")]
    [InlineData("let x: f32 = 1.0\nlet y = -x", "f32")]
    public void BuiltInOperatorsFollowTheirOperandCategories(string source, string type)
    {
        var compilation = CompilationTestHelper.ParseSuccess(source);
        Assert.True(compilation.Bind().IsComplete, Describe(compilation));
        var result = KotoTree.Walk(compilation.Kotonoha.RootKoto).OfType<FieldKoto>().Single(x => x.NameKoto.IdentifierName == "y");
        Assert.Equal(type, result.TypeOf()!.Name);
    }

    [Theory]
    [InlineData("i8", "3")]
    [InlineData("i16", "3")]
    [InlineData("i32", "-1")]
    [InlineData("i64", "3")]
    [InlineData("u32", "3")]
    public void UntypedShiftCountsAreTypedIndependently(string type, string count)
    {
        // SPEC 12.3: a shift count is typed independently of the shifted operand, so an untyped count defaults to i32.
        var compilation = CompilationTestHelper.ParseSuccess($"let x: {type} = 1\nlet y = x << {count}");
        Assert.True(compilation.Bind().IsComplete, Describe(compilation));
        var shift = Assert.Single(KotoTree.Walk(compilation.Kotonoha.RootKoto).OfType<BinaryKoto>(), static x => x.Akind == KotoKind.LessThanLessThan);
        Assert.Equal("i32", shift.Right.TypeOf()!.Name);
        Assert.Same(shift.Left.TypeOf(), shift.TypeOf());
    }

    [Fact]
    public void LocalsUseLexicalVisibilityAndInitializersSeeOuterBindings()
    {
        var compilation = CompilationTestHelper.ParseSuccess("func f(x: i32) -> i32\n    if true\n        let x = x + 1\n    return x");
        Assert.True(compilation.Bind().IsComplete, Describe(compilation));
        var function = Assert.Single(KotoTree.Walk(compilation.Kotonoha.RootKoto).OfType<FunctionKoto>(), x => !x.IsGenerated);
        var local = Assert.Single(KotoTree.Walk(function).OfType<FieldKoto>());
        var operand = Assert.IsType<IdentifierNameKoto>(ParseTestHelper.Binary(KotoKind.Plus, local.InitializerKoto).Left);
        Assert.Equal(BindingSymbolKind.Parameter, operand.SymbolOf()!.Kind);
        Assert.NotSame(local.SymbolOf(), operand.SymbolOf());
    }

    [Fact]
    public void SourceLocalFunctionsAreNotImportedFromAnotherDocument()
    {
        var compilation = CompilationTestHelper.ParseSuccess("func privateToSource() -> i32 => 1");
        compilation.Kotonoha.CreateCodeContext().Parse(compilation.Kotonoha.RootKoto, new SourceDocument("second.kimi", "let result = privateToSource()"));
        Assert.False(compilation.Bind().IsComplete);
        Assert.Contains(compilation.Binding.Issues, x => x.Code == DiagnosticCode.UnresolvedBinding_Kd);
    }

    [Fact]
    public void GenericCallsRetainInferredTypesAndCanonicalTupleTypes()
    {
        var compilation = CompilationTestHelper.ParseSuccess("func identity<T>(value: T) -> T => value@move\nlet a = identity(1)\nlet b = identity<i64>(2)\nlet pair: (i32, i32) = (1, 2)");
        Assert.True(compilation.Bind().IsComplete, Describe(compilation));
        var calls = KotoTree.Walk(compilation.Kotonoha.RootKoto).OfType<InvocationKoto>().ToArray();
        Assert.Equal("i32", calls[0].CallOf()!.TypeArguments[0]!.Name);
        Assert.Equal("i64", calls[1].CallOf()!.TypeArguments[0]!.Name);
        var pair = KotoTree.Walk(compilation.Kotonoha.RootKoto).OfType<FieldKoto>().Single(x => x.NameKoto.IdentifierName == "pair");
        Assert.Same(pair.TypeKoto!.TypeOf(), pair.InitializerKoto!.TypeOf());
    }

    [Fact]
    public void UntypedArgumentsAreFittedOnlyAfterUniqueCandidateSelection()
    {
        var compilation = CompilationTestHelper.ParseSuccess("func f(x: i8) -> i8 => x\nfunc f(x: i64) -> i64 => x\nlet result = f(128)");
        Assert.True(compilation.Bind().IsComplete, Describe(compilation));
        var call = Assert.Single(KotoTree.Walk(compilation.Kotonoha.RootKoto).OfType<InvocationKoto>());
        Assert.Equal("i64", call.ArgumentNodes[0].TypeOf()!.Name);
    }

    [Fact]
    public void AccessAndWrongRoleDoNotStopOuterLookup()
    {
        var compilation = CompilationTestHelper.ParseSuccess("group Outer\n    struct T\n    group Inner\n        group T\n        func f(x: T) -> T => x@move");
        Assert.True(compilation.Bind().IsComplete, Describe(compilation));
        var function = Assert.Single(KotoTree.Walk(compilation.Kotonoha.RootKoto).OfType<FunctionKoto>());
        Assert.IsType<StructKoto>(function.Parameters[0].Type.SymbolOf()!.Declaration);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EqualArgumentTypesPreferNongenericThenFewerDefaults(bool reverse)
    {
        var declarations = new[]
        {
            "func f<T>(x: T) -> T => x@move",
            "func f(x: i32, extra: i32 = 0) -> i32 => x",
            "func f(x: i32) -> i32 => x",
        };
        if (reverse)
        {
            Array.Reverse(declarations);
        }

        var compilation = CompilationTestHelper.ParseSuccess(string.Join("\n", declarations) + "\nlet result = f(1@i32)");
        Assert.True(compilation.Bind().IsComplete, Describe(compilation));
        var call = Assert.Single(KotoTree.Walk(compilation.Kotonoha.RootKoto).OfType<InvocationKoto>());
        var selected = Assert.IsType<FunctionKoto>(call.SymbolOf()!.Declaration);
        Assert.Empty(selected.GenericArguments);
        Assert.Single(selected.Parameters);
    }

    [Fact]
    public void ExpectedResultFillsUnresolvedGenericTypeBeforeLiteralDefaulting()
    {
        var compilation = CompilationTestHelper.ParseSuccess("func identity<T>(value: T) -> T => value@move\nlet result: i64 = identity(1)");
        Assert.True(compilation.Bind().IsComplete, Describe(compilation));
        var call = Assert.Single(KotoTree.Walk(compilation.Kotonoha.RootKoto).OfType<InvocationKoto>());
        Assert.Equal("i64", call.CallOf()!.TypeArguments[0]!.Name);
    }

    [Fact]
    public void NamedArgumentsPreserveSourceOrderInCommittedMapping()
    {
        var compilation = CompilationTestHelper.ParseSuccess("func f(a: i32, b: i32) -> i32 => a + b\nlet result = f(b: 2, a: 1)");
        Assert.True(compilation.Bind().IsComplete, Describe(compilation));
        var call = Assert.Single(KotoTree.Walk(compilation.Kotonoha.RootKoto).OfType<InvocationKoto>());
        Assert.Equal(new[] { 1, 0 }, call.CallOf()!.ArgumentToParameter.ToArray());
        Assert.Equal("2", Assert.IsType<NumberLiteralKoto>(call.ArgumentNodes[0]).Literal);
    }

    [Fact]
    public void DirectBorrowOriginsResolveBeforeBoundCheck()
    {
        var compilation = CompilationTestHelper.ParseSuccess("func borrow(value: ref/i32) -> ref/i32 => value");
        Assert.True(compilation.Bind().IsComplete, Describe(compilation));
        Assert.Empty(compilation.Binding.Issues);
        var count = compilation.Binding.Issues.Count;
        Assert.True(compilation.Binding.CheckBound().IsComplete);
        Assert.Equal(count, compilation.Binding.Issues.Count);
    }

    [Fact]
    public void DirectTraversalCoversTheSameChildrenAsPublicSyntaxEnumeration()
    {
        var compilation = CompilationTestHelper.ParseSuccess("group Demo\n    struct Pair<T>\n        var value: T\n        func get(self: ref/Self) -> T => value\nfunc f(x: i32)\n    if x == 0\n        return\n    let values = [1, 2]\n    let map = [1: 2]\n    let text = \"value: \\(x)\"");
        var visitor = new CollectVisitor();
        visitor.Visit(compilation.Kotonoha.RootKoto);
        Assert.Equal(KotoTree.Walk(compilation.Kotonoha.RootKoto), visitor.Nodes);
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void RebindingReusesScratchAndDoesNotAllocatePerNode()
    {
        var source = "func identity<T>(x: T) -> T => x@move\n" + string.Join("\n", Enumerable.Range(0, 256).Select(i => $"let v{i} = identity({i})"));
        var compilation = CompilationTestHelper.ParseSuccess(source);
        Assert.True(compilation.Bind().IsComplete, Describe(compilation));
        Assert.Equal(0, AllocationMeasurement.Measure(() => compilation.Binding.Bind(BindingMode.Final)));
    }

    // Closure receiver classification (12, 14, 35: a reusable visitor, the capture list without a boxed enumerator) and
    // specialization Origin inheritance (22: scratch binders) once allocated on every warm rebind.
    [Trait("Purpose", "Allocation")]
    [Theory]
    [InlineData(12)]
    [InlineData(14)]
    [InlineData(22)]
    [InlineData(35)]
    public void RebindingAMilestoneProgramDoesNotAllocate(int number)
    {
        var compilation = Compilation.CreateForTest();
        Assert.True(compilation.Prepare(TargetProfile.Windows.Target));
        compilation.Kotonoha.AddSource(new SourceDocument($"Milestone{number}.kimi", DiagnosticCorpus.Milestone(number)));
        Assert.True(compilation.Bind().IsComplete, Describe(compilation));
        Assert.Equal(0, AllocationMeasurement.Measure(() => compilation.Binding.Bind(BindingMode.Final)));
    }

    // Scratch returns in nested order: a call through a function value, a reference at a Function Type, a Function Item argument and the
    // record of a rejected reference each rent the callee's Origins and its input Origins. Returned in renting order, 17 inputs were
    // cleared over the other list's first 16-slot buffer, and these programs faulted (CheckFaulted_Kd).
    [Theory]
    [InlineData("func use() -> i32\n    let n = 7\n    let h = pick\n    return h(n@ref{0})\n", null)]
    [InlineData("func use() -> i32\n    let n = 7\n    let h: (ref/i32{1}) -> i32 = pick\n    return h(n@ref{0})\n", null)]
    [InlineData("func apply(h: (ref/i32{1}) -> i32) -> i32 => h(7{0})\nfunc use() -> i32 => apply(pick)\n", null)]
    [InlineData("func use() -> i32\n    let h: (ref/i32{1}) -> ref/i32 during static = view\n    return 0\n", nameof(DiagnosticCode.UnprovenOriginContract_Kd))]
    public void ScratchReturnsInNestedOrder(string body, string? code)
    {
        var inputs = string.Concat(Enumerable.Range(1, 16).Select(static i => $", a{i}: i32"));
        var calls = string.Format(body, string.Concat(Enumerable.Repeat(", 0", 16)), string.Concat(Enumerable.Repeat(", i32", 16)));
        var source = $"func pick(a0: ref/i32 during source{inputs}) -> i32 => a0@follow\n" +
            $"func view(a0: ref/i32 during source{inputs}) -> ref/i32 during source => a0\n" + calls + "public func main() => ()\n";
        string[] expected = code is null ? [] : [code];
        Assert.Equal(expected, DiagnosticCorpus.Check(source).Diagnostics.Select(static x => x.Code));
    }

    // The nested-order contract holds in every configuration: a return out of order is a fault, never a silent clear over another
    // buffer's length. No program reaches the pool directly, so the test drives it.
    [Fact]
    public void ScratchReturnedOutOfOrderIsAContractBreak()
    {
        var type = typeof(Binding).GetNestedType("ScratchBuffers`1", BindingFlags.NonPublic)!.MakeGenericType(typeof(int));
        var pool = Activator.CreateInstance(type, nonPublic: true)!;
        var rent = type.GetMethod("Rent", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var back = type.GetMethod("Return", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var outer = rent.Invoke(pool, [1]);
        _ = rent.Invoke(pool, [1]);
        var fault = Assert.Throws<TargetInvocationException>(() => back.Invoke(pool, [outer, false]));
        Assert.IsType<InvalidOperationException>(fault.InnerException);
    }

    // R7-D2 c: the indexer's walk empties its pooled stack when it ends, a faulted walk included, so a walk that faults with entries
    // pending faults no later Bind (a walk entered over a non-empty stack is InternalInvariant). No program faults the walk, so the test
    // drives it: a body's entry without a scope faults at its first declaration while its later statements wait on the stack.
    [Fact]
    public void AFaultedIndexWalkFaultsNoLaterBind()
    {
        const string Source = "func f()\n    let a = 1\n    let b = 2\n    ()\nf()";
        var compilation = CompilationTestHelper.ParseSuccess(Source);
        Assert.True(compilation.Bind().IsComplete, Describe(compilation));
        var body = KotoTree.Walk(compilation.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "f").Body!;
        var entry = typeof(Binding).GetNestedType("IndexEntry", BindingFlags.NonPublic)!;
        var kind = Enum.ToObject(typeof(Binding).GetNestedType("IndexEntryKind", BindingFlags.NonPublic)!, 0); // Index
        var walk = typeof(Binding).GetMethod("IndexWalk", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var fault = Assert.Throws<TargetInvocationException>(() => walk.Invoke(compilation.Binding, [Activator.CreateInstance(entry, body, null, kind, 0)]));
        Assert.IsType<NullReferenceException>(fault.InnerException);
        Assert.True(compilation.Bind().IsComplete, Describe(compilation));
        Assert.Empty(compilation.Binding.Issues);
    }

    // R7-D2 c (design section 3.1's c2): a loop's Iterable is walked in the loop's scope and its binding in the body scope, so the
    // Iterable reads the outer local its binding shadows. Valid: SPEC 9.3 (an inner block may shadow an outer local), 14.6 (each
    // iteration has a fresh body scope; the Subject is acquired once).
    [Fact]
    public void ALoopsIterableReadsTheLocalItsBindingShadows()
    {
        var compilation = CompilationTestHelper.ParseSuccess("let x: [2 of i32] = [1, 2]\nfor x in x => ()");
        Assert.True(compilation.Bind().IsComplete, Describe(compilation));
        Assert.Empty(compilation.Binding.Issues);
    }

    // R7-D2 c (design section 3.1's c7, the file contract's "the walk's depth is its stack's, not the host's"): every context pushes a
    // node's children onto the walk's one stack, so the walk's loop, not the host, holds a tree's depth. The chain of labeled `do`
    // values at the syntax nesting limit (valid: IMPL A.4, past which the tree is cut, so the design's 3,000-deep chain is the limit's)
    // binds, then the walk resets its rows (the ResetOnly context, which declares and records nothing) on a thread whose 256 KB stack a
    // host frame per level (dev's recursive RowReset and IndexVisitor) would not fit, and the next Bind finds the program as the first did.
    [Fact]
    public void TheIndexWalkHoldsATreesDepthOnItsOwnStack()
    {
        var compilation = CompilationTestHelper.ParseSuccess(IndexShape("chain"));
        Assert.True(SyntaxNestingTest.Depth(compilation.Kotonoha.RootKoto) > 1000);
        Assert.True(compilation.Bind().IsComplete, Describe(compilation));
        var entry = typeof(Binding).GetNestedType("IndexEntry", BindingFlags.NonPublic)!;
        var kind = Enum.ToObject(typeof(Binding).GetNestedType("IndexEntryKind", BindingFlags.NonPublic)!, 3); // ResetOnly
        var walk = typeof(Binding).GetMethod("IndexWalk", BindingFlags.Instance | BindingFlags.NonPublic)!;
        Exception? fault = null;
        var thread = new Thread(() => fault = Record.Exception(() => walk.Invoke(compilation.Binding, [Activator.CreateInstance(entry, compilation.Kotonoha.RootKoto, null, kind, 0)])), 256 * 1024);
        thread.Start();
        thread.Join();
        Assert.Null(fault);
        Assert.True(compilation.Bind().IsComplete, Describe(compilation));
        Assert.Empty(compilation.Binding.Issues);
    }

    // R7-D2 c (design section 8.6): the walk's stack is one array kept across passes, so a warm Bind of each form whose row pushes its
    // own entries or steps allocates nothing: an excluded test in a Product build (its subtree in the ExcludedTest context), a loop's
    // bindings (Declare steps), a guarded match (the arms' and candidates' steps), a try over Option and one over Result (the arms
    // BindMatch indexes), the chain at the syntax nesting limit, 120 guarded arms and 1,000 root functions (the stack's widest case).
    // Each valid: SPEC 6.7.2 and 18.6; 14.6; 14.8.2 and 14.8.3; 17.3; IMPL A.4; 6.1.1.
    [Trait("Purpose", "Allocation")]
    [Theory]
    [InlineData("excluded test")]
    [InlineData("for")]
    [InlineData("guarded match")]
    [InlineData("try")]
    [InlineData("chain")]
    [InlineData("arms")]
    [InlineData("functions")]
    public void AWarmBindOfTheIndexWalksFormsAllocatesNothing(string shape)
    {
        var compilation = CompilationTestHelper.ParseSuccess(IndexShape(shape));
        Assert.True(compilation.Bind().IsComplete, Describe(compilation));
        Assert.Equal(0, AllocationMeasurement.Measure(() => compilation.Bind()));
    }

    [Fact]
    public void ParenthesizedArrayLengthsBindEverySyntaxNode()
    {
        var compilation = CompilationTestHelper.ParseSuccess("func f(value: [(2) of i32]) -> [2 of i32] => value");
        Assert.True(compilation.Bind().IsComplete, Describe(compilation));
        var types = KotoTree.Walk(compilation.Kotonoha.RootKoto).OfType<FixedArrayTypeKoto>().ToArray();
        Assert.Equal(2, types.Length);
        Assert.Same(types[0].TypeOf(), types[1].TypeOf());
        Assert.Equal(2, types[0].TypeOf()!.Length);
    }

    [Fact]
    public void IndexedReplacementPreservesOwnershipAndSourceWithoutCopyingStorage()
    {
        var compilation = CompilationTestHelper.ParseSuccess("func f(x: i32) => x\nlet value = f(1)");
        var call = Assert.Single(KotoTree.Walk(compilation.Kotonoha.RootKoto).OfType<InvocationKoto>());
        var arguments = call.ArgumentNodes;
        var old = arguments[0];
        var replacement = new TestReplacement(old.CodeContext);
        call.ReplaceArgument(0, replacement);
        Assert.Same(arguments, call.ArgumentNodes);
        Assert.Same(replacement, call.ArgumentNodes[0]);
        Assert.Null(old.Parent);
        Assert.Same(call, replacement.Parent);
        Assert.Same(old.CodeContext, replacement.CodeContext);
        Assert.Equal(old.Span, replacement.Span);
        Assert.Throws<InvalidOperationException>(() => call.ReplaceArgument(0, call.Method!));
    }

    // PLAN G949 S1-r1a (s1r1-design 2.1, v8): a reader outside a pass reads each published list's composed view, the program part's
    // entries, then the library layer's (LibraryLayer.Part, empty until S1-r1b), never the list a pass writes. Every node, issue, derived
    // issue and obligation moved after a Bind from Binding's own part to the layer's is still listed, reported with its related
    // locations (a Callable selection's candidate clauses, found among the nodes: review-r1a B1), counted and read by the Origin rows as
    // in a twin compilation; a reader of the written list loses it.
    [Fact]
    public void AnEntryOfTheLayersPartReachesEveryReaderOutsideAPass()
    {
        // Missing is an issue; the header resting on the parser's error in the length slot (SPEC 4.4) a derived one; no Callable
        // signature of both's is better than the other for action(1) (SPEC 8.10, 10.4: AmbiguousBinding_Kd, each candidate at its clause).
        const string source = "func f(x: Missing) -> i32 => 1\nstruct Cursor<length N>\n    public init() => ()\n" +
            "func both<F>(action: ref/F) -> i32\n    F is Callable<(i32) -> i32>\n    F is Callable<(i64) -> i32>\n    return action(1)\n";
        var twin = CompilationTestHelper.Parse(source);
        twin.Bind();
        twin.Binding.ReportDiagnostics();
        var c = CompilationTestHelper.Parse(source);
        CompilationTestHelper.UseEditedLibrary(c, static _ => { }); // It writes the library layer's part: on a library of its own (x1, X11).
        c.Bind();
        var (issues, derived, obligations) = (c.Binding.Issues.ToArray(), c.Binding.DerivedIssues.ToArray(), c.Binding.Obligations.ToArray());
        Assert.NotEmpty(issues);
        Assert.NotEmpty(derived);
        Assert.Contains(obligations, static x => x.Body.IsBody);
        Assert.Contains(Records(twin), static x => x.StartsWith("AmbiguousBinding_Kd", StringComparison.Ordinal) && x.Contains("[candidate", StringComparison.Ordinal));
        var layer = c.Binding.Library.Layer.Part;
        Move(c, "nodes", layer.Nodes);
        Move(c, "issues", layer.Issues);
        Move(c, "derivedIssues", layer.DerivedIssues);
        Move(c, "obligations", layer.Obligations);
        try
        {
            Assert.Equal(issues, c.Binding.Issues);
            Assert.Equal(derived, c.Binding.DerivedIssues);
            Assert.Equal(obligations, c.Binding.Obligations);
            c.Binding.ReportDiagnostics();
            Assert.Equal(Records(twin), Records(c));
            Assert.Equal(Nodes(twin), Nodes(c));
            Assert.Equal(OriginRows(twin), OriginRows(c));
        }
        finally
        {
            layer.Nodes.Clear();
            layer.Issues.Clear();
            layer.DerivedIssues.Clear();
            layer.Obligations.Clear();
        }

        // Each published record with its related locations.
        static string[] Records(Compilation c) => c.Diagnostics.Finalize().Diagnostics
            .Select(static x => $"{x.Code} {x.Span} {x.Message} [{string.Join(", ", (x.Related ?? []).Select(static r => $"{r.Role} {r.Span}"))}]").ToArray();

        // The Origin rows of each body an obligation names, in the obligations' order.
        static int[] OriginRows(Compilation c) => c.Binding.Obligations.Where(static x => x.Body.IsBody).Select(x => c.Types.OriginRows(x.Body).Rows.Count).ToArray();

        // The nodes of the composed view, which the reports and the candidate clauses walk outside a pass; no member publishes its count,
        // so it is read as Move reaches the parts.
        static int Nodes(Compilation c) => ((IReadOnlyCollection<Koto>)typeof(Binding).GetField("nodesView", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(c.Binding)!).Count;
    }

    // PLAN G949 S1-r1b (s1r1-design 3.3, RC2's recorder): a pass binds the modules of its set, the library's table when it holds the
    // library module and a source module's when it holds the sources; a node of another module that it fails is a foreign failure,
    // listed with its earlier state. No pass fails another module's node today (the census: no program-pass write to a library node),
    // so both parts' lists stay empty after a Bind that fails nodes.
    [Fact]
    public void APassBindsTheModulesOfItsSet()
    {
        var c = CompilationTestHelper.Parse("let x: Missing = 1\n");
        Assert.False(c.Bind().IsComplete);
        var (library, source, part) = (c.Library.Kotonoha, c.SourceModules[0], c.Library.Layer.Part);
        var libraryPass = new Binding.BindingPass([], library, part);
        var programPass = new Binding.BindingPass([source], null, part);
        Assert.True(libraryPass.Binds(library.Syntax) && !libraryPass.Binds(source.Syntax) && libraryPass.Binds(null));
        Assert.True(programPass.Binds(source.Syntax) && !programPass.Binds(library.Syntax));
        Assert.True(new Binding.BindingPass([source], library, part).Binds(library.Syntax));
        Assert.Empty(part.ForeignFailures);
        var own = (Binding.PassPart)typeof(Binding).GetField("programPart", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(c.Binding)!;
        Assert.Empty(own.ForeignFailures);
    }

    // PLAN G949 S1-1 (k1; s11-design 2.1, DECISIONS BU-105 as S1-1 amends it): the pass driver's counters skip the Frozen image of the
    // stamps that copy them, so no run's value reads as a frozen stamp: the run counter's uint image (BindingSymbol's query stamp copies
    // the low 32 bits) skips uint.MaxValue, and the slot work counter (each pass's call, which a slot property work's Pass copies) skips
    // it too. The counters start two values before their images; a Bind of Hello advances each past it, and every Bind's Result is the
    // first's.
    [Fact]
    public void TheRunCountersSkipTheirFrozenImages()
    {
        var c = CompilationTestHelper.Parse(Repository.ReadText("docs/examples/Hello/Hello.kimi".Split('/')));
        var first = c.Bind();
        Assert.True(first.IsComplete);
        var run = typeof(Binding).GetField("storageVersion", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var call = typeof(Binding).GetField("slotWorkPass", BindingFlags.Instance | BindingFlags.NonPublic)!;
        run.SetValue(c.Binding, 0x1_FFFF_FFFEUL);
        call.SetValue(c.Binding, uint.MaxValue - 1);
        for (var bind = 0; bind < 2; bind++)
        {
            Assert.Equal(first, c.Bind());
            Assert.NotEqual(uint.MaxValue, (uint)(ulong)run.GetValue(c.Binding)!);
            Assert.NotEqual(uint.MaxValue, (uint)call.GetValue(c.Binding)!);
        }
    }

    // PLAN G949 S1-r1b (v5; s1r1-design 3.3, RC2's recorder; review-s1r1b N2), as S1-1 completes it (s11-design 3.3): a library node the
    // program pass fails is the program part's entry, listed once with the state the library pass counted it in and the state and
    // failure the program pass recorded, and its columns keep the library's final state: the recorder writes no library column. No
    // program fails one today (the census: no program-pass write to a library node over the corpus), so the row fails one through the
    // private Fail after a Final Bind, as a check of the program pass would: CheckBound then records it after the program's issues, the
    // Bind's Result counts it once by its recorded state (Resolved - 1 and Invalid + 1 against the Bind's), ReportDiagnostics publishes
    // one record of it, a second CheckBound publishes the one record again, not twice, and a second failure of the node adds no listing,
    // also after a check cleared its failure (N2: the recorder reads the entry, so a node is listed once per pass). From PLAN G949 Stage 2
    // U3 (h7b) the node is the shared frozen library's: its record is the reading compilation's (Core's StoreOf), and another compilation
    // over the same library holds none.
    [Fact]
    public void ALibraryNodeTheProgramPassFailsIsRecordedOnce()
    {
        var c = CompilationTestHelper.Parse("let x: Missing = 1\n");
        var bound = c.Bind();
        Assert.False(bound.IsComplete);
        var program = c.Binding.Issues.Select(static x => x.Node).ToArray();
        Assert.NotEmpty(program);
        Assert.DoesNotContain(c.Diagnostics.Finalize().Diagnostics, static x => x.Code == nameof(DiagnosticCode.TypeMismatch_Kd));
        Koto node = KotoTree.Walk(c.Library.Kotonoha.RootKoto).OfType<NumberLiteralKoto>().First(x => x.StateOf(c) == BindingState.Resolved);
        var fail = typeof(Binding).GetMethod("Fail", BindingFlags.Instance | BindingFlags.NonPublic)!;
        fail.Invoke(c.Binding, [node, BindingFailure.TypeMismatch, false]);
        Assert.Equal((BindingState.Resolved, BindingFailure.None), (node.StateOf(c), node.FailureOf(c)));
        fail.Invoke(c.Binding, [node, BindingFailure.TypeMismatch, false]);
        c.Binding.ClearFailure(node); // A check's retry (ClearFailure), then the node failed again in the same pass.
        Assert.Equal((BindingState.Resolved, BindingFailure.None), (node.StateOf(c), node.FailureOf(c)));
        fail.Invoke(c.Binding, [node, BindingFailure.TypeMismatch, false]);
        var own = (Binding.PassPart)typeof(Binding).GetField("programPart", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(c.Binding)!;
        Assert.Equal((node, BindingState.Resolved, BindingState.Invalid, BindingFailure.TypeMismatch), Assert.Single(own.ForeignFailures));
        Assert.Empty(c.Library.Layer.Part.ForeignFailures);
        for (var check = 0; check < 2; check++)
        {
            Assert.Equal(bound with { ResolvedCount = bound.ResolvedCount - 1, InvalidCount = bound.InvalidCount + 1 }, c.Binding.CheckBound());
            Assert.Equal(program.Append(node), c.Binding.Issues.Select(static x => x.Node));
            c.Binding.ReportDiagnostics();
            Assert.Single(c.Diagnostics.Finalize().Diagnostics, static x => x.Code == nameof(DiagnosticCode.TypeMismatch_Kd));
            Assert.Equal((BindingState.Resolved, BindingFailure.None), (node.StateOf(c), node.FailureOf(c)));
        }

        var other = CompilationTestHelper.Parse("let y = 1\n");
        Assert.True(other.Bind().IsComplete);
        Assert.Same(c.Library, other.Library);
        Assert.DoesNotContain(other.Diagnostics.Finalize().Diagnostics, static x => x.Code == nameof(DiagnosticCode.TypeMismatch_Kd));
    }

    // DECISIONS G949 S1 as R7-N5 B4 amends it (the Front's C1, B's ruling 10): the fact a failure carries is stored with the failure, by
    // the recorder's one decision, so a library node the program pass fails with a fact is the program part's entry and its fact the
    // part's foreign row, which the family's reader reads; no library column is written, and CheckBound gives the node its issue. No
    // program fails one today (the census), so the row fails one through the private writer after a Final Bind, as a check of the
    // program pass would (ALibraryNodeTheProgramPassFailsIsRecordedOnce): a rejected effect item's rejection (`effectBoundRejections`,
    // written by RejectEffectBound, a pass family stored through SetRecordedFact as every failure-fact family is; it hosts the row since
    // R7-N1 d-2 deleted `qualificationFailures`, its first host, the families' one store path unchanged). A program pass never stops a
    // library use's lookup, and the frozen library's QualificationStops column refuses such a stop (R7-N5 B1b-2), so the row writes the
    // two effects a rejecting check writes: the rejection as the failure's fact, and the failure.
    [Fact]
    public void AFactALibraryNodesFailureCarriesIsRecordedWithIt()
    {
        var c = CompilationTestHelper.Parse("struct Item\n    var count: i32 = 1\n    func read(self: ref/Self) -> i32 => count\n");
        Assert.False(c.Bind().IsComplete);
        var stops = typeof(Binding).GetField("qualificationStops", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(c.Binding)!;
        Koto failed = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<IdentifierNameKoto>().Single(x => x.FailureOf(c) == BindingFailure.QualificationRequired);
        object?[] read = [(failed, false), null];
        Assert.True((bool)stops.GetType().GetMethod("TryGetValue", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(stops, read)!);
        var stop = (Binding.QualificationFact)read[1]!;
        Koto node = KotoTree.Walk(c.Library.Kotonoha.RootKoto).OfType<IdentifierNameKoto>().First(x => x.StateOf(c) == BindingState.Resolved);
        var record = typeof(Binding).GetMethod("RecordQualificationStop", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var refused = Assert.IsType<InvalidOperationException>(Assert.Throws<TargetInvocationException>(() => record.Invoke(c.Binding, [node, stop])).InnerException);
        Assert.Contains("wrote the frozen library table", refused.Message);
        var rejection = new Binding.EffectBoundRejection(Binding.EffectRejection.NotContract, node);
        typeof(Binding).GetMethod("RejectEffectBound", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(c.Binding, [node, rejection]);
        typeof(Binding).GetMethod("Fail", BindingFlags.Instance | BindingFlags.NonPublic, [typeof(Koto), typeof(BindingFailure), typeof(bool)])!.Invoke(c.Binding, [node, BindingFailure.InvalidEffectBound, false]);
        var own = (Binding.PassPart)typeof(Binding).GetField("programPart", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(c.Binding)!;
        Assert.Equal((node, BindingFailure.InvalidEffectBound), (Assert.Single(own.ForeignFailures).Node, own.ForeignFailures[0].Failure));
        Assert.Equal((BindingState.Resolved, BindingFailure.None), (node.StateOf(c), node.FailureOf(c)));
        var rows = typeof(Binding).GetField("effectBoundRejections", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(c.Binding)!;
        object?[] kept = [node, null];
        Assert.True((bool)rows.GetType().GetMethod("TryGetValue", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(rows, kept)!);
        Assert.Equal(rejection, kept[1]);
        Assert.Equal(0, HirTables.In(c.Library.Kotonoha.Syntax).Families.EffectBoundRejections.Used);
        Assert.Empty(c.Library.Layer.Part.ForeignFailures); // So the library part's ForeignFacts has no row a reader reaches.
        c.Binding.CheckBound();
        Assert.Contains(c.Binding.Issues, x => ReferenceEquals(x.Node, node) && x.Failure == BindingFailure.InvalidEffectBound);
    }

    // R7-N5 E (B4's precedent, AFactALibraryNodesFailureCarriesIsRecordedWithIt): a node's dependence row is stored by the recorder's
    // decision, so a library node the program pass rests (CompleteDependent's foreign branch: the rest is the node's entry) keeps its
    // consultation range in the part's foreign row, which the family's reader reads; no library column is written (HirTables.Of refuses
    // the frozen table, where dev's Dictionary took the row). No program rests one today, so the row rests one through the private writer
    // after a Final Bind, on the program's failed Type name, and the publication's walk reads the range through the entry: the node's one
    // cause is that name's record.
    [Fact]
    public void ALibraryNodeTheProgramPassRestsKeepsItsRangeInItsEntry()
    {
        var c = CompilationTestHelper.Parse("let x: Missing = 1\n");
        Assert.False(c.Bind().IsComplete);
        var cause = c.Binding.Issues.Select(static x => x.Node).First(x => x.FailureOf(c) != BindingFailure.None);
        Koto node = KotoTree.Walk(c.Library.Kotonoha.RootKoto).OfType<NumberLiteralKoto>().First(x => x.StateOf(c) == BindingState.Resolved);
        typeof(Binding).GetMethod("CompleteDependent", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(c.Binding, [node, cause]);
        var own = (Binding.PassPart)typeof(Binding).GetField("programPart", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(c.Binding)!;
        var entry = Assert.Single(own.ForeignFailures);
        Assert.Equal((node, BindingState.Resolved, BindingFailure.None), (entry.Node, entry.Before, entry.Failure));
        Assert.NotEqual(BindingState.Resolved, entry.State);
        Assert.Equal((BindingState.Resolved, BindingFailure.None), (node.StateOf(c), node.FailureOf(c)));
        var rows = typeof(Binding).GetField("rests", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(c.Binding)!;
        var range = ((int Start, int Count))rows.GetType().GetProperty("Item", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(rows, [node])!;
        var store = (System.Collections.IList)typeof(Binding).GetField("restStore", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(c.Binding)!;
        Assert.Equal(1, range.Count);
        var rest = store[range.Start]!;
        Assert.Same(cause, rest.GetType().GetProperty("Input", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(rest));
        Assert.Equal(0, HirTables.In(c.Library.Kotonoha.Syntax).Families.Prerequisites.Used);
        Assert.Empty(c.Library.Layer.Part.ForeignFailures);
        Assert.Same(cause, c.SyntaxOf(Assert.Single(c.Binding.FailureCauses(node)!).Subject));
    }

    // R7-N5 E (C5's foreign row; B4's precedent): a declaration's duplicate group row is stored by the recorder's decision and listed in
    // the pass's working order of groups, so a library declaration a pairwise check pairs with a program one (RegisterConformanceDeclaration's
    // library clause) keeps its row in the program part's entry, which its Duplicate failure made; no library column is written, and
    // RecordDuplicateGroups walks it in the order it joined, recording both declarations. No program pairs one today (a conformance is
    // declared in its Type), so the row takes FailDuplicate's steps after a Final Bind through the private writers: both failures, both
    // joins, and the group's rows with the library declaration first. (FailDuplicate itself would order the two by CompareDeclarations,
    // whose KeyOf refuses a frozen library node: dev's code, which this unit leaves as it is.)
    [Fact]
    public void ALibraryDeclarationAPairwiseCheckPairsKeepsItsGroupRowInItsEntry()
    {
        var c = CompilationTestHelper.Parse("let x = 1\n");
        Assert.True(c.Bind().IsComplete);
        Koto declaration = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<VariableKoto>().Single();
        Koto library = KotoTree.Walk(c.Library.Kotonoha.RootKoto).OfType<FunctionKoto>().First(x => x.StateOf(c) == BindingState.Resolved);
        var fail = typeof(Binding).GetMethod("Fail", BindingFlags.Instance | BindingFlags.NonPublic)!;
        fail.Invoke(c.Binding, [library, BindingFailure.Duplicate, false]);
        fail.Invoke(c.Binding, [declaration, BindingFailure.Duplicate, false]);
        var rows = typeof(Binding).GetField("duplicateDeclarations", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(c.Binding)!;
        var join = rows.GetType().GetMethod("Join", BindingFlags.Instance | BindingFlags.NonPublic)!;
        join.Invoke(rows, [library]);
        join.Invoke(rows, [declaration]);
        var row = rows.GetType().GetProperty("Item", BindingFlags.Instance | BindingFlags.NonPublic)!;
        row.SetValue(rows, ((Koto?)library, (Koto?)declaration), [library]);
        row.SetValue(rows, ((Koto?)library, (Koto?)null), [declaration]);
        var own = (Binding.PassPart)typeof(Binding).GetField("programPart", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(c.Binding)!;
        Assert.Equal((library, BindingFailure.Duplicate), (Assert.Single(own.ForeignFailures).Node, own.ForeignFailures[0].Failure));
        Assert.Equal((BindingState.Resolved, BindingFailure.None), (library.StateOf(c), library.FailureOf(c)));
        Assert.Equal(((Koto?)library, (Koto?)declaration), ((Koto?, Koto?))row.GetValue(rows, [library])!);
        Assert.Equal(0, HirTables.In(c.Library.Kotonoha.Syntax).Families.DuplicateDeclarations.Used);
        var order = (List<Koto>)typeof(Binding).GetField("duplicateOrder", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(c.Binding)!;
        Assert.Collection(order, x => Assert.Same(library, x), x => Assert.Same(declaration, x));
        join.Invoke(rows, [library]); // A declaration already in a group keeps its row and its one listing.
        Assert.Equal(2, order.Count);
        Assert.Same(library, typeof(Binding).GetMethod("FirstDuplicateDeclaration", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(c.Binding, [declaration]));
        typeof(Binding).GetMethod("RecordDuplicateGroups", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(c.Binding, [0, 3]); // Every rank, DeclarationRank to BodyRank.
        c.Binding.CheckBound();
        var issues = c.Binding.Issues.Concat(c.Binding.DerivedIssues).ToArray();
        Assert.Contains(issues, x => ReferenceEquals(x.Node, library) && x.Failure == BindingFailure.Duplicate);
        Assert.Contains(issues, x => ReferenceEquals(x.Node, declaration) && x.Failure == BindingFailure.Duplicate);
    }

    // R7-E2 E2-1 (PLAN G1083, D-850): a fact-less family-1 problem a program pass records at a frozen library node goes through Core's one
    // store decision (Compilation.StoreOf; ReportProblem's Koto.ReportIn), so it is the program's record, published once, and another
    // compilation over the same library holds none. No program records one today, so the row records one through the recorder after a
    // Final Bind, as a check of the program pass would (ALibraryNodeTheProgramPassFailsIsRecordedOnce).
    [Fact]
    public void ALibraryNodesFactlessProblemIsTheProgramsRecord()
    {
        var c = CompilationTestHelper.Parse("let x: Missing = 1\n");
        Assert.False(c.Bind().IsComplete);
        Koto node = KotoTree.Walk(c.Library.Kotonoha.RootKoto).OfType<NumberLiteralKoto>().First(x => x.StateOf(c) == BindingState.Resolved);
        var record = typeof(Binding).GetMethod("Record", BindingFlags.Instance | BindingFlags.NonPublic)!
            .CreateDelegate<Func<Koto, BindingFailure, ReadOnlySpan<ProblemFact>, BoundType?>>(c.Binding);
        record(node, BindingFailure.InvalidInlineLayout, []);
        Assert.Equal((BindingState.Resolved, BindingFailure.None), (node.StateOf(c), node.FailureOf(c)));
        c.Binding.CheckBound();
        Assert.Contains(c.Binding.Issues, x => ReferenceEquals(x.Node, node) && x.Failure == BindingFailure.InvalidInlineLayout && x.Problem >= 0);
        c.Binding.ReportDiagnostics();
        Assert.Single(c.Diagnostics.Finalize().Diagnostics, static x => x.Code == nameof(DiagnosticCode.InvalidInlineLayout_Kd));
        var other = CompilationTestHelper.Parse("let y = 1\n");
        Assert.True(other.Bind().IsComplete);
        Assert.DoesNotContain(other.Diagnostics.Finalize().Diagnostics, static x => x.Code == nameof(DiagnosticCode.InvalidInlineLayout_Kd));
    }

    // R7-E2 E2-3a (D-850, Diagnostics.cs's ReportArity): an arity problem (its Related declaration and two Count facts) at a frozen
    // library Type reference is the program's one record, through Core's store decision.
    [Fact]
    public void ALibraryReferencesArityProblemIsTheProgramsRecord()
    {
        var c = CompilationTestHelper.Parse("let x: Missing = 1\n");
        Assert.False(c.Bind().IsComplete);
        var library = KotoTree.Walk(c.Library.Kotonoha.RootKoto);
        Koto node = library.OfType<GenericsKoto>().First(x => x.StateOf(c) == BindingState.Resolved);
        Koto declaration = library.OfType<StructKoto>().First(static x => x.GenericParameterNodes.Count != 0);
        var record = typeof(Binding).GetMethod("Record", BindingFlags.Instance | BindingFlags.NonPublic)!
            .CreateDelegate<Func<Koto, BindingFailure, ReadOnlySpan<ProblemFact>, BoundType?>>(c.Binding);
        record(node, BindingFailure.InvalidTypeFormation, [new(ProblemFactKind.Related, SourceRef.Of(declaration), 0), new(ProblemFactKind.Count, SourceRef.Of(node), 1), new(ProblemFactKind.Count, SourceRef.Of(node), 2)]);
        AssertTheProgramsOneRecord(c, node, DiagnosticCode.InvalidTypeFormation_Kd);
    }

    // R7-E2 E2-5b (D-850): a problem whose facts are its whole record, as each converted family's ReportProblem row reads them, at a frozen
    // library node is the program's one record, through Core's store decision (Koto.ReportIn). No library node records one, so the row
    // records it through the recorder after a Final Bind, with facts at library declarations of the kinds the row reads.
    // ConstructorAbsence.NoConstructor is 18, OwnedMemberKind.TypeArgument 1 and OwnedMemberKind.SharedLending 4, private rows.
    [Theory]
    [InlineData("ambiguity", (byte)BindingFailure.Ambiguous, DiagnosticCode.AmbiguousBinding_Kd)] // two candidates, their instances, a count
    [InlineData("agreement", (byte)BindingFailure.InvalidAssociatedType, DiagnosticCode.InvalidAssociatedType_Kd)] // two instances, each binding the associated Type
    [InlineData("mappings", (byte)BindingFailure.IncompatibleImplementation, DiagnosticCode.IncompatibleContractImplementation_Kd)] // two instances' mappings
    [InlineData("inference", (byte)BindingFailure.AssociatedInference, DiagnosticCode.AssociatedTypeInferenceFailed_Kd)] // its reason, the associated Type and its instance
    [InlineData("premise", (byte)BindingFailure.IncompatibleImplementation, DiagnosticCode.IncompatibleContractImplementation_Kd)] // the bounded clause, the requirement
    [InlineData("clause", (byte)BindingFailure.UnsatisfiedConstraint, DiagnosticCode.UnsatisfiedConstraint_Kd)] // the clause, its proposition, a called declaration
    [InlineData("absence", (byte)BindingFailure.MissingName, DiagnosticCode.UnresolvedBinding_Kd)] // its reason, the construction and its constructed Type
    [InlineData("access", (byte)BindingFailure.Access, DiagnosticCode.InaccessibleBinding_Kd)] // the inaccessible declaration, the part that shows it (E2-4a)
    [InlineData("access-use", (byte)BindingFailure.Access, DiagnosticCode.InaccessibleBinding_Kd)] // the inaccessible declaration alone (E2-4a)
    [InlineData("owned", (byte)BindingFailure.UnprovenConstraint, DiagnosticCode.UnprovenConstraint_Kd)] // `S is Owned`, its 1st Type argument's member row (E4e)
    [InlineData("lending", (byte)BindingFailure.UnprovenConstraint, DiagnosticCode.UnprovenConstraint_Kd)] // `R is Owned`, SPEC 15.5's reason row, the lending input (G2348)
    [InlineData("callable", (byte)BindingFailure.UnprovenConstraint, DiagnosticCode.UnprovenConstraint_Kd)] // the clause, its proposition, the trial's contract (E4e)
    public void ALibraryNodesFactRecordIsTheProgramsRecord(string family, byte failure, DiagnosticCode code)
    {
        var c = CompilationTestHelper.Parse("let x: i32 = true\n"); // A failed Bind whose own record shares no row's code.
        Assert.False(c.Bind().IsComplete);
        var library = KotoTree.Walk(c.Library.Kotonoha.RootKoto).Where(x => x.StateOf(c) == BindingState.Resolved).ToArray();
        var report = (BindingReport)typeof(Binding).GetField("report", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(c.Binding)!;
        var associated = library.OfType<SyntaxFormKoto>().Where(static x => x.Akind == KotoKind.AssociatedType).Take(2).ToArray();
        Koto node = library.OfType<GenericsKoto>().First();
        Koto contract = library.OfType<ContractKoto>().First();
        Koto clause = library.OfType<IsKoto>().First();
        Koto function = library.OfType<FunctionKoto>().First();
        var owned = (BoundConstraint)typeof(Binding).GetMethod("InternConstraint", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(c.Binding, [new ConstraintKey(ConstraintKind.Contract, BoundType.Boolean, contract: c.Library.Owned)])!;
        ProblemFact[] facts = family switch
        {
            "ambiguity" => [Related(associated[0]), Instance(associated[0], BoundType.Boolean), Related(associated[1]), Instance(associated[1], BoundType.Unit), new(ProblemFactKind.Count, SourceRef.Of(node), 2)],
            "agreement" => [Related(contract), Instance(contract, BoundType.Boolean), Instance(associated[0], BoundType.Unit), Related(contract), Instance(contract, BoundType.Unit), Instance(associated[0], BoundType.Boolean)],
            "mappings" => [Related(contract), Instance(contract, BoundType.Boolean), Related(contract), Instance(contract, BoundType.Unit)],
            "inference" => [new(ProblemFactKind.Reason, SourceRef.Of(associated[0]), (long)Binding.InferenceProblem.Shape), Related(associated[0]), Instance(associated[0], BoundType.Boolean)],
            "premise" => [Related(clause), Related(function, 1)],
            "clause" => [Related(clause), new(ProblemFactKind.Constraint, SourceRef.Of(clause), report.Keep(c.Semantics.ConstraintOf((IsKoto)clause)!)), Related(contract, 1)], // a declaration no function
            "absence" => [new(ProblemFactKind.Reason, SourceRef.Of(node), 18), Related(node), Instance(node, BoundType.Boolean)],
            "access" => [Related(contract), Related(node, 1)],
            "access-use" => [Related(contract)],
            "owned" => [new(ProblemFactKind.Constraint, SourceRef.Of(node), report.Keep(owned)), new(ProblemFactKind.Reason, SourceRef.Of(node), 1)],
            "lending" => [new(ProblemFactKind.Constraint, SourceRef.Of(node), report.Keep(owned)), new(ProblemFactKind.Reason, SourceRef.Of(node), 4), Related(function)],
            "callable" => [Related(clause), new(ProblemFactKind.Constraint, SourceRef.Of(clause), report.Keep(owned)),
                new(ProblemFactKind.OriginRecord, SourceRef.Of(node), report.Keep(new OriginRecord(null, new OriginContractFact(node, "the result", BoundOrigin.Static, BoundOrigin.Static, false))))],
            _ => throw new ArgumentOutOfRangeException(nameof(family)),
        };
        var record = typeof(Binding).GetMethod("Record", BindingFlags.Instance | BindingFlags.NonPublic)!
            .CreateDelegate<Func<Koto, BindingFailure, ReadOnlySpan<ProblemFact>, BoundType?>>(c.Binding);
        record(node, (BindingFailure)failure, facts);
        AssertTheProgramsOneRecord(c, node, code);

        static ProblemFact Related(Koto at, long role = 0) => new(ProblemFactKind.Related, SourceRef.Of(at), role);

        ProblemFact Instance(Koto at, BoundType type) => new(ProblemFactKind.Instance, SourceRef.Of(at), report.Keep(type));
    }

    // R7-E2 E2-5a (D-850, Diagnostics.cs's ReportConstraint): a fact-less InvalidConstraint problem, as the Contract and conformance sites
    // record, at a frozen library clause is the program's one record, through Core's store decision.
    [Fact]
    public void ALibraryClausesConstraintProblemIsTheProgramsRecord()
    {
        var c = CompilationTestHelper.Parse("let x: Missing = 1\n");
        Assert.False(c.Bind().IsComplete);
        Koto node = KotoTree.Walk(c.Library.Kotonoha.RootKoto).OfType<IsKoto>().First(x => x.StateOf(c) == BindingState.Resolved);
        var record = typeof(Binding).GetMethod("Record", BindingFlags.Instance | BindingFlags.NonPublic)!
            .CreateDelegate<Func<Koto, BindingFailure, ReadOnlySpan<ProblemFact>, BoundType?>>(c.Binding);
        record(node, BindingFailure.InvalidConstraint, []);
        AssertTheProgramsOneRecord(c, node, DiagnosticCode.InvalidConstraint_Kd);
    }

    // R7-E2 E2-5a (D-850, Diagnostics.VirtualOverrides.cs's ReportOverrideFailure): an override problem (a Condition cause with its
    // Unknown proof, the original and the clause as Related facts) at a frozen library function is the program's one record, through Core's
    // store decision. No library function overrides, so the row records one through the recorder after a Final Bind.
    [Fact]
    public void ALibraryFunctionsOverrideProblemIsTheProgramsRecord()
    {
        var c = CompilationTestHelper.Parse("let x: Missing = 1\n");
        Assert.False(c.Bind().IsComplete);
        var library = KotoTree.Walk(c.Library.Kotonoha.RootKoto);
        var functions = library.OfType<FunctionKoto>().Where(x => x.StateOf(c) == BindingState.Resolved).Take(2).ToArray();
        Koto node = functions[0];
        Koto clause = library.OfType<IsKoto>().First(x => x.StateOf(c) == BindingState.Resolved);
        var condition = 8L; // OverrideFailureCause.Condition
        var record = typeof(Binding).GetMethod("Record", BindingFlags.Instance | BindingFlags.NonPublic)!
            .CreateDelegate<Func<Koto, BindingFailure, ReadOnlySpan<ProblemFact>, BoundType?>>(c.Binding);
        record(node, BindingFailure.UnprovenOverrideCondition, [new(ProblemFactKind.Reason, SourceRef.Of(node), condition | ((long)ConstraintProof.Unknown << 8)), new(ProblemFactKind.Related, SourceRef.Of(functions[1]), 1), new(ProblemFactKind.Related, SourceRef.Of(clause), 0)]);
        AssertTheProgramsOneRecord(c, node, DiagnosticCode.UnprovenOverrideCondition_Kd);
    }

    // R7-E2 E2-1 (P1 (a); SPEC 23.1.2, rule W): each problem of a failed node is direct or derived by its own requirement (CollectProblem).
    // A Type's member whose qualifier is missing (`Missing.Inner`) is derived from that unresolved input; a further missing Name there
    // rests on the same recorded input, so it is a derived issue under its own requirement, suppressed while its cause publishes, and a
    // further problem that no recorded input explains stays direct. No check records any of them today (since R7-N1 e3, F's ruling N1-13
    // B1, a re-read of the member's published lookup records at the failing `Missing` too, so the member no longer gets the derived
    // MissingType the row first read), so the row records them through the recorder after a Final Bind.
    [Fact]
    public void ADerivedNodesFurtherProblemFollowsItsOwnRequirement()
    {
        var c = CompilationTestHelper.Parse("func f(x: Missing.Inner) -> i32 => 1\n");
        Assert.False(c.Bind().IsComplete);
        var node = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<MemberAccessKoto>().Single();
        var unresolved = CompilationTestHelper.BindingErrors(c).Count(static x => x.Code == nameof(DiagnosticCode.UnresolvedBinding_Kd));
        var record = typeof(Binding).GetMethod("Record", BindingFlags.Instance | BindingFlags.NonPublic)!
            .CreateDelegate<Func<Koto, BindingFailure, ReadOnlySpan<ProblemFact>, BoundType?>>(c.Binding);
        record(node, BindingFailure.MissingType, []);
        record(node, BindingFailure.MissingName, []);
        record(node, BindingFailure.InvalidInlineLayout, []);
        c.Binding.CheckBound();
        Assert.Contains(c.Binding.DerivedIssues, x => ReferenceEquals(x.Node, node) && x.Failure == BindingFailure.MissingType && x.Problem >= 0);
        Assert.Contains(c.Binding.DerivedIssues, x => ReferenceEquals(x.Node, node) && x.Failure == BindingFailure.MissingName && x.Problem >= 0);
        Assert.Contains(c.Binding.Issues, x => ReferenceEquals(x.Node, node) && x.Failure == BindingFailure.InvalidInlineLayout && x.Problem >= 0);
        Assert.DoesNotContain(c.Binding.Issues, x => ReferenceEquals(x.Node, node) && x.Failure != BindingFailure.InvalidInlineLayout);
        var errors = CompilationTestHelper.BindingErrors(c);
        Assert.Equal(unresolved, errors.Count(static x => x.Code == nameof(DiagnosticCode.UnresolvedBinding_Kd)));
        Assert.Single(errors, static x => x.Code == nameof(DiagnosticCode.InvalidInlineLayout_Kd));
    }

    // PLAN G949 S1-r1b (v4; s1r1-design 1.3): CheckBound reruns the program pass's Check only, on Binding's own part, and composes the
    // Result again: after a Final Bind it equals the Bind's Result and issues, and the library layer's counts stay the library pass's.
    [Fact]
    public void CheckBoundKeepsTheLibraryLayersCounts()
    {
        var c = CompilationTestHelper.Parse("let x: Missing = 1\n");
        var bound = c.Bind();
        var (issues, layer) = (c.Binding.Issues.ToArray(), c.Library.Layer.Part.Counts);
        Assert.NotEqual(0, layer.ResolvedCount);
        Assert.Equal(bound, c.Binding.CheckBound());
        Assert.Equal(issues, c.Binding.Issues);
        Assert.Equal(layer, c.Library.Layer.Part.Counts);
    }

    // PLAN G949 S1-r1b (c15 per review-s1r1 Re-check 3 RC-d: composition identities, not totals): the Bind's Result is the library
    // layer's counts plus the program part's (ComposeResult); the layer's counts, imports and obligations are the empty program's (the
    // library pass binds the library alone); each composed list is the program part's entries, then the layer's (R1.1's order), so after
    // a Provisional Bind too the obligations list the program's rows first and the library's declaration rows after them (M2's order).
    // The corpus compare of the aggregates (base against head) is an evidence run (O6).
    [Theory]
    [InlineData(BindingMode.Final)]
    [InlineData(BindingMode.Provisional)]
    public void TheBindsAggregatesAreTheProgramPartThenTheLibraryLayers(BindingMode mode)
    {
        var empty = CompilationTestHelper.Parse(string.Empty);
        empty.Binding.Bind(mode);
        // A missing Type (an issue) and a symbolic length (a program TypeFormation obligation; SPEC 4.4): invalid by the first.
        var c = CompilationTestHelper.Parse("let x: Missing = 1\ngroup Dimensions\n    private let Width: isize = 4\n" +
            "    public func f<length N>(row: [(N + Width) of u8]) => ()\n");
        var result = c.Binding.Bind(mode);
        var (layer, own) = (c.Library.Layer.Part, (Binding.PassPart)typeof(Binding).GetField("programPart", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(c.Binding)!);
        Assert.Equal(
            (mode, layer.Counts.ResolvedCount + own.Counts.ResolvedCount, layer.Counts.UnresolvedCount + own.Counts.UnresolvedCount, layer.Counts.InvalidCount + own.Counts.InvalidCount),
            (result.Mode, result.ResolvedCount, result.UnresolvedCount, result.InvalidCount));
        Assert.Equal(empty.Library.Layer.Part.Counts, layer.Counts);
        Assert.Equal(empty.Library.Layer.Part.Imports.Select(static x => (x.Decl.Name, x.Library, x.Symbol, x.Kind)), layer.Imports.Select(static x => (x.Decl.Name, x.Library, x.Symbol, x.Kind)));
        Assert.Equal(empty.Library.Layer.Part.Obligations.Select(static x => x.ToString()), layer.Obligations.Select(static x => x.ToString()));
        Assert.NotEmpty(own.Obligations);
        Assert.NotEmpty(layer.Obligations);
        Assert.Equal(own.Obligations.Concat(layer.Obligations), c.Binding.Obligations);
        Assert.Equal(own.Imports.Concat(layer.Imports), c.Binding.LibraryImports);
        Assert.Equal(own.Issues.Concat(layer.Issues), c.Binding.Issues);
    }

    // PLAN G949 (s1r1-design 8.9; n55-design 2.3 rule 2): a keyed PassPart collection's one find reads the layer's map first, so a key
    // both parts hold reads the layer's row, and the running pass's map only for a key the layer's lacks; null when neither holds it.
    [Fact]
    public void AKeyedPartCollectionIsFoundInTheLayersPartFirst()
    {
        var layer = new Dictionary<int, string> { [1] = "layer" };
        var running = new Dictionary<int, string> { [1] = "program", [2] = "program" };
        Assert.Same(layer, Binding.PassPart.Find(Binding.PassPart.Parts(layer, running), 1, out var value));
        Assert.Equal("layer", value);
        Assert.Same(running, Binding.PassPart.Find(Binding.PassPart.Parts(layer, running), 2, out value));
        Assert.Equal("program", value);
        Assert.Null(Binding.PassPart.Find(Binding.PassPart.Parts(layer, running), 3, out _));
    }

    // PLAN G949, the localRegions batch (n55-design 2.3 rules 1-3; DECISIONS BU-220's D-9 line): the local-region graph is a PassPart
    // collection. A Bind records its rows in the running pass's part, the library pass's in the layer's and the program pass's in
    // Binding's own (S1-r1b), so the layer's part holds no program row; the program's rows moved after the Bind into the layer's part
    // are found there, and each region's sources, walked again through them, equal the program part's. `held`'s region reaches b's
    // borrow only through `view`'s row, so the walk reads a moved row past its first find too.
    [Fact]
    public void ALocalRegionInTheLayersPartIsFoundThere()
    {
        // A var local's region takes the sources of every value stored in it, `held`'s through `view`'s region (SPEC 15.3.6, 15.4.4,
        // 15.6.5): valid.
        var c = CompilationTestHelper.Parse("let a = 1\nlet b = 2\nvar view = a@ref\nview = b@ref\nvar held = view\nheld = a@ref\n" +
            "require view@follow == 2 and held@follow == 1 else => $abort(\"view\")\n");
        CompilationTestHelper.UseEditedLibrary(c, static _ => { }); // It writes the library layer's part: on a library of its own (x1, X11).
        c.Bind();
        Assert.True(c.Binding.Result.IsComplete);
        var layer = c.Binding.Library.Layer.Part.Regions;
        var own = (Dictionary<BoundOrigin, Binding.LocalRegion>)typeof(Binding).GetField("localRegions", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(c.Binding)!;
        Assert.DoesNotContain(own.Keys, layer.ContainsKey);
        var sources = own.Keys.Select(x => (Origin: x, Sources: c.Binding.LocalRegionSources(x).ToArray())).ToArray();
        Assert.Contains(sources, static x => x.Origin.Binder is VariableKoto { NameKoto: var name } && name.ToString() == "held" && x.Sources.Length >= 2);
        try
        {
            foreach (var (origin, region) in own)
            {
                region.Version = -1; // Walked again, through the rows' new part.
                layer.Add(origin, region);
            }

            own.Clear();
            Assert.All(sources, x => Assert.Equal(x.Sources, c.Binding.LocalRegionSources(x.Origin).ToArray()));
        }
        finally
        {
            foreach (var (origin, _) in sources)
            {
                layer.Remove(origin);
            }
        }
    }

    // A problem the row recorded at a frozen library node: its issue, the program's one record, none in another compilation (D-850).
    private static void AssertTheProgramsOneRecord(Compilation c, Koto node, DiagnosticCode code)
    {
        c.Binding.CheckBound();
        Assert.Contains(c.Binding.Issues, x => ReferenceEquals(x.Node, node) && x.Code == code && x.Problem >= 0);
        c.Binding.ReportDiagnostics();
        Assert.Single(c.Diagnostics.Finalize().Diagnostics, x => x.Code == code.ToString());
        var other = CompilationTestHelper.Parse("let y = 1\n");
        Assert.True(other.Bind().IsComplete);
        Assert.DoesNotContain(other.Diagnostics.Finalize().Diagnostics, x => x.Code == code.ToString());
    }

    // Moves a list Binding's pass wrote, its own part's, into the library layer's part.
    private static void Move<T>(Compilation c, string field, List<T> layer)
    {
        var own = (List<T>)typeof(Binding).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(c.Binding)!;
        layer.AddRange(own);
        own.Clear();
    }

    // The index walk's row shapes (R7-D2 c), each valid.
    private static string IndexShape(string shape)
        => shape switch
        {
            "excluded test" => "Console.writeLine(\"p\")\n#Test\nfunc t()\n    let v = 1\n    $expect(v == 1)",
            "for" => "let pairs: [2 of (i32, i32)] = [(1, 2), (3, 4)]\nfor (a, b) in pairs => ()",
            "guarded match" => "func f(x: Option<i32>) => match x\n    .Some(let n) if n > 0 => ()\n    .Some(_) => ()\n    .None => ()",
            "try" => "func source() -> i32? => .Some(7)\nfunc run() -> i32? => .Some((try source()) + 1)\nfunc load() -> Result<i32, i32> => .Err(9)\n" +
                "func check() -> Result<bool, i32>\n    let n = try load()\n    return .Ok(n == 1)",
            "chain" => CompilationEntryTest.LabeledDos(SyntaxNestingTest.LevelsWithin("labeled do")),
            "arms" => "func f(x: Option<i32>) => match x\n" + string.Concat(Enumerable.Range(0, 120).Select(static i => $"    .Some(let n) if n > {i} => ()\n")) +
                "    .Some(_) => ()\n    .None => ()",
            _ => string.Concat(Enumerable.Range(0, 1000).Select(static i => $"func item{i}() => ()\n")),
        };

    private sealed class TestReplacement(CodeContext context) : ExpressionKoto(context, default)
    {
        public override KotoKind Akind => KotoKind.NumberLiteral;
    }

    private static string Describe(Compilation compilation)
        => string.Join(Environment.NewLine, compilation.Binding.Issues.Select(x => $"{x.Code}: {x.Node}")) + $" ({compilation.Binding.Result})";

    private sealed class CollectVisitor : KotoVisitor
    {
        internal List<Koto> Nodes { get; } = new();

        public override void Visit(Koto node)
        {
            this.Nodes.Add(node);
            base.Visit(node);
        }
    }
}
