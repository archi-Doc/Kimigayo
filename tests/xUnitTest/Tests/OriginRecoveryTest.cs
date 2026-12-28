// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Kimi.Lsp;
using Xunit;

namespace XunitTest;

public partial class OriginRecoveryTest(ITestOutputHelper output)
{
    private const string Prelude = "struct View<T> {origin source}\n    let value: ref{source}/T\n";

    // A function over two input Origins with a clause between them (AFunctionReferenceOverAnInvalidOriginContractRestsOnItsCause).
    private const string PairG = "func g(x: ref{origin a}/i32, y: ref{origin b}/i32) -> i32\n    origin ";
    private const string ZeroBody = "\n    return 0";

    // An owner whose clause fails before its own later failure (AnOwnersOwnFailureTakesTheSlotOfItsClausesRestingFailure).
    private const string Receiver = "struct S\n    public func f(self: i32, x: ref{origin a}/i32, y: ref{origin b}/i32) -> i32\n        origin a ";
    private const string D = "func d(self: ref/Self, x: ref{origin a}/i32, y: ref{origin b}/i32) -> i32\n";
    private const string Conformance = "contract D\n    " + D + "contract E: D\n    func e(self: ref/Self) -> i32\nstruct S\n    Self is E\n    public " + D;
    private const string Unsafe = "        return 0\n    public unsafe func e(self: ref/Self) -> i32\n        return 0";
    private const string Outer = "struct Outer<T> {origin source}\n    public group Helpers\n        public func identity(value: T) -> T => value@move";

    [Theory]
    [InlineData("View<i32>{}", "ExpectedSyntax_Kd")]
    [InlineData("View<i32>{_}", "ExpectedSyntax_Kd")]
    [InlineData("View<i32>{static => static}", "ExpectedSyntax_Kd")]
    [InlineData("(ref/i32){static}", "OriginBracesTarget_Kd")]
    [InlineData("[2 of i32]{origin a}", "OriginBracesTarget_Kd")]
    public void MalformedAnnotationsEstablishNoTypeAndKeepIndependentErrors(string type, string code)
    {
        var source = Prelude + "func f(x: " + type + ") => ()\nlet wrong: i32 = true";
        var c = MinimalEmissionTest.Analyze(source);
        c.Binding.ReportDiagnostics();
        var errors = c.Diagnostics.Finalize(rejected: true).Diagnostics;
        output.WriteLine(string.Join("\n", errors.Select(static x => x.Code + " " + x.Span + " " + x.Message)));
        Assert.Equal([code, "TypeMismatch_Kd"], errors.Select(static x => x.Code));
        var function = ParseTestHelper.GetChildren(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "f");
        Assert.Null(function.Parameters[0].Type.TypeOf());
        Assert.NotEqual(BindingState.Resolved, function.Parameters[0].Type.StateOf());
        Assert.False(c.Generate(TextWriter.Null));
        ParseTestHelper.VerifyParents(c.Kotonoha.RootKoto);
        c.Bind();
        c.Binding.ReportDiagnostics();
        Assert.Equal(errors, c.Diagnostics.Finalize(rejected: true).Diagnostics);
    }

    [Theory]
    [InlineData("a == b")]
    [InlineData("a = b")]
    [InlineData("a <= b")]
    [InlineData("a b")]
    [InlineData("a")]
    public void AnInvalidRelationCannotSupplyAnOutlivesPremise(string relation)
    {
        var c = MinimalEmissionTest.Analyze("func f(x: ref{origin a}/i32, y: ref{origin b}/i32)\n    origin " + relation + "\n    ()\nlet wrong: i32 = true");
        c.Binding.ReportDiagnostics();
        var errors = c.Diagnostics.Finalize(rejected: true).Diagnostics;
        output.WriteLine(string.Join("\n", errors.Select(static x => x.Code + " " + x.Span + " " + x.Message)));
        Assert.Equal(["OriginRelationOperator_Kd", "TypeMismatch_Kd"], errors.Select(static x => x.Code));
        var function = ParseTestHelper.GetChildren(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "f");
        var clause = Assert.Single(OriginClauses.Get(function));
        Assert.NotEqual(OriginJudgment.Proven, c.Binding.JudgeOriginRelation(function.Parameters[0].Type.TypeOf()!.Origin!, function.Parameters[1].Type.TypeOf()!.Origin!, function, default));
        Assert.NotEqual(BindingState.Resolved, clause.StateOf());
        Assert.NotNull(clause.CodeContext.RecoveryCause(clause));
        Assert.False(c.Generate(TextWriter.Null));
        c.Bind();
        c.Binding.ReportDiagnostics();
        Assert.Equal(errors, c.Diagnostics.Finalize(rejected: true).Diagnostics);
        Assert.NotEqual(OriginJudgment.Proven, c.Binding.JudgeOriginRelation(function.Parameters[0].Type.TypeOf()!.Origin!, function.Parameters[1].Type.TypeOf()!.Origin!, function, default));
    }

    [Fact]
    public void AnnotationRecoveryDoesNotHideAnUnknownPayloadType()
    {
        const string Source = "func f(x: View<Missing>{}) => ()";
        var c = MinimalEmissionTest.Analyze(Prelude + Source);
        c.Binding.ReportDiagnostics();
        var errors = c.Diagnostics.Finalize(rejected: true).Diagnostics;
        Assert.Equal(["UnresolvedBinding_Kd", "ExpectedSyntax_Kd"], errors.Select(static x => x.Code));
    }

    [Theory]
    [InlineData("func f(x: ref{origin a}/i32, y: ref{origin b}/i32) -> ref{b}/i32\n    origin a outlives b and\n    return x")]
    [InlineData("func f(x: [2 of i32]{origin a}) => ()\nlet values = [1, 2]\nf(values)")]
    public void UsesOfAnInvalidOriginContractRestOnItsCause(string source)
    {
        var c = MinimalEmissionTest.Analyze(source + "\nlet wrong: i32 = true");
        c.Binding.ReportDiagnostics();
        var errors = c.Diagnostics.Finalize(rejected: true).Diagnostics;
        output.WriteLine(string.Join("\n", errors.Select(static x => x.Code + " " + x.Span + " " + x.Message)));
        Assert.Equal([source.Contains("    origin ", StringComparison.Ordinal) ? "MissingSyntax_Kd" : "OriginBracesTarget_Kd", "TypeMismatch_Kd"], errors.Select(static x => x.Code));
    }

    // SPEC 23.1.2 (DECISIONS Q13 rule W; PLAN G530): a function reference whose structure fits and whose comparison names no fact read
    // the contract its failed clause made unavailable, so it rests on that clause, as a local initializer, a Tuple element, a join arm or
    // an assignment; a structure that differs, or an Origin misfit of the contract that no repair of the clause removes (a result or a
    // parameter against `static`), stays its own record, and under a valid clause the reference converts.
    [Theory]
    [InlineData(PairG + "a outlives b and" + ZeroBody, "let f: (ref/i32, ref/i32) -> i32 = g", "MissingSyntax_Kd")]
    [InlineData(PairG + "a outlives c" + ZeroBody, "let f: (ref/i32, ref/i32) -> i32 = g", "MissingOriginBinding_Kd")]
    [InlineData(PairG + "a outlives b and" + ZeroBody, "let t: ((ref/i32, ref/i32) -> i32, i32) = (g, 1)", "MissingSyntax_Kd")]
    [InlineData(PairG + "a outlives b and" + ZeroBody, "let c = true\n    let f: (ref/i32, ref/i32) -> i32 = if c => g else => g", "MissingSyntax_Kd")]
    [InlineData(PairG + "a outlives b and" + ZeroBody, "var f: (ref/i32, ref/i32) -> i32 = g\n    f = g", "MissingSyntax_Kd")]
    [InlineData(PairG + "a outlives b and" + ZeroBody, "let f: (ref/i64, ref/i32) -> i32 = g", "MissingSyntax_Kd TypeMismatch_Kd")]
    [InlineData("func g(x: ref{origin a}/i32, y: ref{origin b}/i32) -> ref{a}/i32\n    origin a outlives b and\n    return x", "let f: (ref/i32, ref/i32) -> ref{static}/i32 = g", "MissingSyntax_Kd UnprovenOriginContract_Kd")]
    [InlineData("func g(x: ref{static}/i32, y: ref{origin b}/i32) -> i32\n    origin b outlives static and" + ZeroBody, "let f: (ref/i32, ref/i32) -> i32 = g", "MissingSyntax_Kd UnprovenOriginContract_Kd")]
    [InlineData(PairG + "a outlives b\n    origin b outlives a" + ZeroBody, "let f: (ref/i32, ref/i32) -> i32 = g", "")]
    public void AFunctionReferenceOverAnInvalidOriginContractRestsOnItsCause(string declaration, string use, string codes)
    {
        var c = MinimalEmissionTest.Analyze(declaration + "\nfunc h()\n    " + use + "\nlet wrong: i32 = true");
        c.Binding.ReportDiagnostics();
        var errors = c.Diagnostics.Finalize(rejected: true).Diagnostics;
        output.WriteLine(string.Join("\n", errors.Select(static x => x.Code + " " + x.Span + " " + x.Message)));
        Assert.Equal([.. codes.Split(' ', StringSplitOptions.RemoveEmptyEntries), "TypeMismatch_Kd"], errors.Select(static x => x.Code));
    }

    // SPEC 23.1.2, 15.3.3 (R7-E1d, DIAGNOSTICS rule 4): a failed clause fails no other part of its owner, so the resting InvalidOrigin it
    // writes into the owner yields, with the clause's edge, to the owner's own later failure, reported as it is without the clause (the
    // rows with a valid clause show it for the receiver and the conformance): a receiver (direct, so the recovery clause's edge is gone), the first of
    // two (receiver, then shapes). A conformance Use is no owner of the clause and keeps its record.
    [Theory]
    [InlineData(Receiver + "outlives b and\n        return 0", "InvalidTypeFormation_Kd MissingSyntax_Kd")]
    [InlineData(Receiver + "outlives b\n        origin b outlives a\n        return 0", "InvalidTypeFormation_Kd")]
    [InlineData(
        Receiver + "outlives b and\n        return 0\n    public func f(self: uniq/Self, x: i32) -> i32\n        return 0",
        "InvalidTypeFormation_Kd MissingSyntax_Kd ParameterShapeMismatch_Kd")]
    [InlineData(Conformance + "        origin a outlives b and\n" + Unsafe, "IncompatibleContractImplementation_Kd MissingSyntax_Kd")]
    [InlineData(Conformance + Unsafe, "IncompatibleContractImplementation_Kd")]
    public void AnOwnersOwnFailureTakesTheSlotOfItsClausesRestingFailure(string source, string codes)
    {
        var c = MinimalEmissionTest.Analyze(source);
        c.Binding.ReportDiagnostics();
        var errors = c.Diagnostics.Finalize(rejected: true).Diagnostics;
        output.WriteLine(string.Join("\n", errors.Select(static x => x.Code + " " + x.Span + " " + x.Message)));
        Assert.Equal(codes.Split(' '), errors.Select(static x => x.Code).Order(StringComparer.Ordinal));
    }

    // SPEC 23.1.2 (R7-E4 E4c: readers of an Origin input that failed first): a meet whose operand `q` names nothing (15.2.1) records at
    // `q` alone, since the meet rests on that operand (Origins.Annotations' BindOrigin); braces on a
    // Contract, which declares no slots (15.3.2), record at the reference, and BoundContracts' reader of that failed reference returns with no
    // record of its own; a name that is a signature's Origin and a body local (parameters share the body's
    // space, SPEC 9), of one scope (15.3.4's same-scope role conflict) records its DuplicateBinding_Kd at the use, and BindOriginName,
    // reading that failed lookup, records nothing beside it; a projection does the same, and one whose input names nothing, or whose Type
    // has no slots, records its own failure at the projection. An alias whose qualifier names an unbound Origin has only that
    // record, while an alias whose parent slot no braces bind records its own failure (SPEC 18.2.1). The valid counterparts record nothing.
    [Theory]
    [InlineData("func f(x: ref/i32, y: ref/i32) -> i32\n    let z: ref{x and q}/i32 = x\n    return 0\n", "MissingOriginBinding_Kd q")]
    [InlineData("contract C<U>\n    func get(self: ref/Self) -> U\nstruct S<T>\n    T is C<i32>{static}\n", "InvalidOriginBinding_Kd C<i32>{static}")]
    [InlineData("func f(x: ref{origin a}/i32) -> i32\n    let a = 1\n    let y: ref{a}/i32 = x\n    return 0\n", "DuplicateBinding_Kd a")]
    [InlineData("func f(x: ref/i32, y: ref{x.z}/i32) -> i32 => 0\n", "InvalidOriginBinding_Kd x.z")]
    [InlineData("func f(x: ref/i32, y: ref{w.z}/i32) -> i32 => 0\n", "InvalidOriginBinding_Kd w.z")]
    [InlineData("func f(x: ref/i32, y: ref{origin q}/i32) -> i32 => 0\n", "")]
    [InlineData("alias H => Outer<i32>{missing}.Helpers\n" + Outer + "\n", "MissingOriginBinding_Kd missing")]
    [InlineData("alias H => Outer<i32>.Helpers\n" + Outer + "\n", "InvalidOriginBinding_Kd alias")]
    [InlineData("alias H => Outer<i32>{s: missing, t: static}.Helpers\nstruct Outer<T> {origin s, origin t}\n    public group Helpers\n        public func identity(value: T) -> T => value@move\n", "MissingOriginBinding_Kd missing")]
    [InlineData("alias H => Outer<i32>{s: missing}.Helpers\nstruct Outer<T> {origin s, origin t}\n    public group Helpers\n        public func identity(value: T) -> T => value@move\n", "InvalidOriginBinding_Kd alias; MissingOriginBinding_Kd missing")]
    [InlineData("alias H => Outer<i32>{static}.Helpers\n" + Outer + "\n", "")]
    public void AnOriginInputThatFailedFirstGivesItsReaderNoRecord(string declarations, string records)
    {
        var source = declarations + "public func main() => ()\n";
        // Not pinned: P148's InvalidConstraint_Kd at `struct` belongs to the row "a Constraint over a premise whose Type failed".
        var errors = DiagnosticCorpus.Check(source).Diagnostics.Where(x => x.Code != nameof(DiagnosticCode.InvalidConstraint_Kd));
        Assert.Equal(
            records.Split("; ", StringSplitOptions.RemoveEmptyEntries),
            errors.Select(x => x.Code + " " + (x.Span is { } span ? source.Substring(span.Start, span.Length) : string.Empty)));
    }

    // SPEC 15.3.4, 23.1.2: a name that a signature declares at a slot or in its result rests on a failed clause that names it, as the place does where
    // its Origin is omitted (the third row beside the second), so its uses record nothing. An input's own borrow does not rest, nor does a name that an
    // equality fixes to one, or to an Origin that an input states and no failed clause writes; what no failed clause names is judged. In the last rows the
    // clause writes the input's name, the equality gives a meet, and it joins two names of the result: they rest.
    [Theory]
    [InlineData("struct V {origin s}\n    public let r: ref{s}/i32\nfunc f(v: V) -> V{origin r}\n    origin r outlives v.zz\n    return v@move", "InvalidOriginBinding_Kd 4:25 zz, the Origin header")]
    [InlineData("struct V {origin s}\n    public let r: ref{s}/i32\nfunc f(a: V{origin p}, b: ref/i32) -> ref{b}/i32\n    origin p outlives zz\n    return a.r", "MissingOriginBinding_Kd 4:23 zz")]
    [InlineData("struct V {origin s}\n    public let r: ref{s}/i32\nfunc f(a: V, b: ref/i32) -> ref{b}/i32\n    origin a.s outlives zz\n    return a.r", "MissingOriginBinding_Kd 4:25 zz")]
    [InlineData("struct V {origin s}\n    public let r: ref{s}/i32\nfunc f(v: V) -> Option<V{origin r}>\n    origin r outlives zz\n    return .Some(v@move)", "MissingOriginBinding_Kd 4:23 zz")]
    [InlineData("func f(v: ref/i32) -> ref{origin r}/i32\n    origin r outlives zz\n    return v", "MissingOriginBinding_Kd 2:23 zz")]
    [InlineData("func f(v: ref/i32) -> ref{origin r}/i32\n    origin r outlives zz\n    let q: ref{r}/i32 = v\n    return q", "MissingOriginBinding_Kd 2:23 zz")]
    [InlineData("func f(a: ref/i32, b: ref/i32, c: ref/i32) -> ref{b}/i32\n    origin a outlives zz\n    return c", "MissingOriginBinding_Kd 2:23 zz | UnprovenOriginRelation_Kd 3:12 c")]
    [InlineData("struct V {origin s}\n    public let r: ref{s}/i32\nfunc f(v: V, w: V) -> V{origin r}\n    origin r outlives v.zz\n    let k: ref{r}/i32 = w.r\n    let n: bool = 1\n    return v@move", "InvalidOriginBinding_Kd 4:25 zz, the Origin header | TypeMismatch_Kd 6:19 1")]
    [InlineData("func f(v: ref/i32) -> ref{origin r}/i32\n    origin r outlives v\n    origin v outlives r\n    return v", "")]
    [InlineData("func f(v: ref/i32, w: ref/i32) -> ref{origin r}/i32\n    origin r outlives v\n    origin v outlives r\n    return w", "UnprovenOriginRelation_Kd 4:12 w")]
    [InlineData("struct V {origin s}\n    public let r: ref{s}/i32\nopen struct Base\n    public init() => ()\n    public virtual func m(self: objref/Self, x: V, y: V) -> V{origin r}\n        origin r outlives zz\n        return x@move\nstruct Leaf : Base\n    public init() : base() => ()\n    override func m(self: objref/Self, x: V, y: V) -> V{x.s} => x@move", "MissingOriginBinding_Kd 6:27 zz")]
    [InlineData("struct V {origin s}\n    public let r: ref{s}/i32\nopen struct Base\n    public init() => ()\n    public virtual func m(self: objref/Self, x: V{origin p}, y: V) -> i32\n        origin p outlives zz\n        return 0\nstruct Leaf : Base\n    public init() : base() => ()\n    override func m(self: objref/Self, x: V{y.s}, y: V) -> i32 => 0", "MissingOriginBinding_Kd 6:27 zz")]
    [InlineData("struct V {origin s}\n    public let r: ref{s}/i32\nopen struct Base\n    public init() => ()\n    public virtual func m(self: objref/Self, x: V, y: V) -> Option<V{origin r}>\n        origin r outlives zz\n        return .Some(x@move)\nstruct Leaf : Base\n    public init() : base() => ()\n    override func m(self: objref/Self, x: V, y: V) -> Option<V{x.s}> => .Some(x@move)", "MissingOriginBinding_Kd 6:27 zz")]
    [InlineData("struct V {origin s}\n    public let r: ref{s}/i32\nopen struct Base\n    public init() => ()\n    public virtual func m(self: objref/Self, x: V, y: V) -> V{origin r}\n        origin r outlives zz\n        return x@move\nstruct Leaf : Base\n    public init() : base() => ()\n    override func m(self: objref/Self, x: V{y.s}, y: V) -> V{x.s} => x@move", "MissingOriginBinding_Kd 6:27 zz | UnprovenOriginContract_Kd 10:43 V{y.s}, the original implementation contract")]
    [InlineData("struct V {origin s}\n    public let r: ref{s}/i32\nfunc g<T>(t: T, x: V) -> V{origin r}\n    origin r outlives zz\n    return x@move\nspecialize func g<i32>(t: i32, x: V) -> V{x.s} => x@move", "MissingOriginBinding_Kd 4:23 zz")]
    [InlineData("func f(x: ref/i32, y: ref/i32) -> ref{origin r}/i32\n    origin r outlives x\n    origin x outlives r\n    origin r outlives zz\n    return y", "MissingOriginBinding_Kd 4:23 zz | UnprovenOriginRelation_Kd 5:12 y")]
    [InlineData("struct V {origin s}\n    public let r: ref{s}/i32\n    public init(r: ref{s}/i32) => self.r = r\nfunc f(x: ref/i32, y: ref/i32) -> V{origin r}\n    origin r outlives x\n    origin x outlives r\n    origin r outlives zz\n    return V.init(y)", "MissingOriginBinding_Kd 7:23 zz | UnprovenOriginRelation_Kd 8:12 V.init(y)")]
    [InlineData("struct V {origin s}\n    public let r: ref{s}/i32\n    public init(r: ref{s}/i32) => self.r = r\nfunc f(x: ref/i32, y: ref/i32) -> V{origin r}\n    origin r outlives zz\n    origin r outlives x\n    origin x outlives r\n    return V.init(y)", "MissingOriginBinding_Kd 5:23 zz | UnprovenOriginRelation_Kd 8:12 V.init(y)")]
    [InlineData("func f(x: ref/i32, y: ref/i32) -> ref{origin r}/i32\n    origin r outlives x\n    origin x outlives r\n    origin r outlives zz\n    let k: ref{y}/i32 = x\n    return x", "MissingOriginBinding_Kd 4:23 zz | UnprovenOriginRelation_Kd 5:25 x")]
    [InlineData("func f(x: ref/i32, y: ref/i32) -> ref{origin r}/i32\n    origin r outlives x\n    origin x outlives r\n    origin x outlives zz\n    return y", "MissingOriginBinding_Kd 4:23 zz | UnprovenOriginRelation_Kd 5:12 y")]
    [InlineData("struct V {origin s}\n    public let r: ref{s}/i32\nfunc f(v: V{origin r}, x: ref{origin p}/i32, y: ref/i32) -> ref{r}/i32\n    origin r outlives p\n    origin p outlives r\n    origin r outlives zz\n    return y", "MissingOriginBinding_Kd 6:23 zz | UnprovenOriginRelation_Kd 7:12 y")]
    [InlineData("struct V {origin s}\n    public let r: ref{s}/i32\n    public init(r: ref{s}/i32) => self.r = r\nfunc f(v: V{origin p}, y: ref{p}/i32, z: ref/i32) -> V{origin r}\n    origin r outlives p\n    origin p outlives r\n    origin r outlives zz\n    return V.init(z)", "MissingOriginBinding_Kd 7:23 zz | UnprovenOriginRelation_Kd 8:12 V.init(z)")]
    [InlineData("func f(x: ref/i32, y: ref/i32) -> ref{origin r}/i32\n    origin r outlives x\n    origin x outlives r\n    origin r outlives x\n    return x", "")]
    [InlineData("struct V {origin s}\n    public let r: ref{s}/i32\nfunc f(x: V, y: V) -> V{origin r}\n    origin r outlives x.s\n    origin x.s outlives r\n    origin r outlives zz\n    return y@move", "MissingOriginBinding_Kd 6:23 zz | UnprovenOriginRelation_Kd 7:12 y@move")]
    [InlineData("struct V {origin s}\n    Self is Copy\n    public let r: ref{s}/i32\nfunc f(x: V{origin a}, y: V) -> V{origin r}\n    origin r outlives zz\n    origin r outlives a\n    origin a outlives r\n    let k: V{a} = y\n    return x", "MissingOriginBinding_Kd 5:23 zz | UnprovenOriginRelation_Kd 8:19 y")]
    [InlineData("struct V {origin s}\n    public let r: ref{s}/i32\ncontract K\n    func f(self: ref/Self, x: V, y: V) -> V{origin r}\n        origin r outlives x.s\n        origin x.s outlives r\n        origin r outlives zz\nstruct S\n    Self is K\n    public func f(self: ref/Self, x: V, y: V) -> V{y.s} => y@move", "MissingOriginBinding_Kd 7:27 zz | IncompatibleContractImplementation_Kd 9:5 Self is K, ")]
    [InlineData("struct V {origin s}\n    public let r: ref{s}/i32\nfunc f(x: V{origin a}, y: V) -> V{origin r}\n    origin r outlives a\n    origin a outlives r\n    origin a outlives zz\n    return y@move", "MissingOriginBinding_Kd 6:23 zz")]
    [InlineData("struct V {origin s}\n    Self is Copy\n    public let r: ref{s}/i32\nfunc f(x: V, w: V, y: V) -> V{origin r}\n    origin r outlives (x.s and w.s)\n    origin (x.s and w.s) outlives r\n    origin r outlives zz\n    return y", "MissingOriginBinding_Kd 7:23 zz | UnprovenOriginRelation_Kd 8:12 y")]
    [InlineData("func f(x: ref/i32) -> (ref{origin r}/i32, ref{origin s}/i32)\n    origin r outlives s\n    origin s outlives r\n    origin s outlives zz\n    return (x, x)", "MissingOriginBinding_Kd 4:23 zz")]
    public void ADeclaredNameRestsOnAFailedClauseThatNamesIt(string program, string records) => Assert.Equal(records, string.Join(" | ", DiagnosticCorpus.LocatedRecords(program + "\npublic func main() => ()\n")));

    // SPEC 23.1.2: three independent records. R7-O1 H: the relation is A5's one record (Binding's twin went), so the analysis's records
    // are published beside Binding's (ReportAnalysis).
    [Fact]
    public void AnInvalidContractCannotHideAnIndependentlyRefutedLifetime()
    {
        const string Source = """
            func f(x: ref{origin a}/i32, y: ref{origin b}/i32) -> ref{static}/i32
                origin a outlives b and
                let local = 1
                return local@ref
            let wrong: i32 = true
            """;
        var c = MinimalEmissionTest.Analyze(Source);
        c.Binding.ReportDiagnostics();
        c.ReportAnalysis();
        Assert.Equal(["MissingSyntax_Kd", "UnsatisfiedOriginRelation_Kd", "TypeMismatch_Kd"], c.Diagnostics.Finalize(rejected: true).Diagnostics.Select(static x => x.Code));
    }

    [Fact]
    public void ValidAnnotationsAndRelationsExecute()
    {
        const string Source = """
            func f(x: ref{origin a}/i32, y: ref{origin b}/i32)
                origin a outlives b
                Console.writeLine("\(x) \(y)")
            let x = 1
            let y = 2
            f(x@ref, y@ref)
            """;
        ScalarEmissionTest.EmitFixture("OriginRecoveryValid", Source, "1 2\n");
    }

    // SPEC 23.1.2: three independent records. R7-O1 H: the relation is A5's one record (Binding's twin went), so the analysis's records
    // are published beside Binding's (ReportAnalysis).
    [Fact]
    public void AnAbsentProjectionDoesNotHideAnIndependentlyRefutedLifetime()
    {
        const string Source = Prelude + "func f<T>(value: View<T>) -> ref{static}/i32\n    origin value.sorce outlives static\n    let local = 1\n    return local@ref\nlet wrong: i32 = true";
        var c = MinimalEmissionTest.Analyze(Source);
        c.Binding.ReportDiagnostics();
        c.ReportAnalysis();
        var errors = c.Diagnostics.Finalize(rejected: true).Diagnostics;
        output.WriteLine(string.Join("\n", errors.Select(static x => x.Code + " " + x.Span)));
        Assert.Equal(["InvalidOriginBinding_Kd", "UnsatisfiedOriginRelation_Kd", "TypeMismatch_Kd"], errors.Select(static x => x.Code));
        Assert.Equal(new SourceSpan(Source.IndexOf("sorce", StringComparison.Ordinal), 5), errors[0].Span);
        Assert.Equal(new SourceSpan(Source.IndexOf("local@ref", StringComparison.Ordinal), 9), errors[1].Span);
        Assert.False(c.Binding.Result.IsComplete);
        Assert.False(c.Generate(TextWriter.Null));
        c.Bind();
        c.Binding.CheckStartup(OutputKind.Application);
        c.Analyze();
        c.Binding.ReportDiagnostics();
        c.ReportAnalysis();
        Assert.Equal(errors, c.Diagnostics.Finalize(rejected: true).Diagnostics);
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void FailedOriginClausesReuseTheirCauseStorage()
    {
        var c = MinimalEmissionTest.Analyze(Prelude + "func f<T>(value: View<T>, other: View<T>) -> View<T>{value.sorce}\n    origin value.sorce outlives other.sorce\n    return value\nlet next = 1");
        var invalid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            c.Bind();
            invalid &= !c.Binding.Result.IsComplete;
        }));
        Assert.True(invalid);
    }

    [Fact]
    public void CliAndLspLocateTheFailedProjectionAndIndependentMismatch()
    {
        const string Source = Prelude + "func f<T>(value: View<T>) -> i32\n    origin value.sorce outlives static\n    return true\nlet next = 2";
        var path = Path.GetFullPath("origin-projection.kimi");
        var c = MinimalEmissionTest.Analyze(Source, path);
        c.Binding.ReportDiagnostics();
        c.Diagnostics.AddInput(c.Diagnostics.FindDocument(path)!, c.Kotonoha);
        var result = c.Diagnostics.Finalize(rejected: true);
        Assert.Equal(["InvalidOriginBinding_Kd", "TypeMismatch_Kd"], result.Diagnostics.Select(static x => x.Code));
        var projection = result.Diagnostics[0];
        Assert.Equal(new SourceSpan(Source.IndexOf("sorce", StringComparison.Ordinal), 5), projection.Span);
        Assert.Equal("View has no Origin slot sorce", projection.Label);
        Assert.Equal("The Origin slots of View are source", projection.Note);
        Assert.Equal(new SourceSpan(Source.IndexOf("{origin source}", StringComparison.Ordinal), 15), Assert.Single(projection.Related!).Span);
        Assert.Empty(projection.Repairs ?? []);
        var console = new DiagnosticContractTest.DiagnosticConsole();
        new Kimigayo(console).Render(result, string.Empty);
        output.WriteLine(console.Text);
        var identity = SourceIdentity.FromPath(path);
        foreach (var related in new[] { false, true })
        {
            var sent = WorkspaceCheck.Place(new(CheckOutcome.Completed, false, TestPresence.No, result), [identity], identity, related)[identity];
            Assert.Equal(result.Diagnostics.Select(static x => x.Display!.Range!.Value), sent.Select(static x => x.Range));
            output.WriteLine(System.Text.Json.JsonSerializer.Serialize(sent));
        }
    }

    [Fact]
    public void CliAndLspExplainTheAnnotationCause()
    {
        const string Source = "func f(x: [2 of i32]{origin a}) => ()\nlet wrong: i32 = true";
        var path = Path.GetFullPath("origin-recovery.kimi");
        var c = MinimalEmissionTest.Analyze(Source, path);
        c.Binding.ReportDiagnostics();
        c.Diagnostics.AddInput(c.Diagnostics.FindDocument(path)!, c.Kotonoha);
        var result = c.Diagnostics.Finalize(rejected: true);
        Assert.Equal(["OriginBracesTarget_Kd", "TypeMismatch_Kd"], result.Diagnostics.Select(static x => x.Code));
        Assert.Equal(new SourceSpan(Source.IndexOf("{origin a}", StringComparison.Ordinal), 10), result.Diagnostics[0].Span);
        var console = new DiagnosticContractTest.DiagnosticConsole();
        new Kimigayo(console).Render(result, string.Empty);
        output.WriteLine(console.Text);
        var identity = SourceIdentity.FromPath(path);
        foreach (var related in new[] { false, true })
        {
            var sent = WorkspaceCheck.Place(new(CheckOutcome.Completed, false, TestPresence.No, result), [identity], identity, related)[identity];
            Assert.Equal(result.Diagnostics.Select(static x => x.Display!.Range!.Value), sent.Select(static x => x.Range));
            output.WriteLine(System.Text.Json.JsonSerializer.Serialize(sent));
        }
    }
}
