// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

public class EnumBindingTest
{
    private const string Case = "enum E {a}\n    A(ref/i32 during a)\n    B\n";
    private const string Both = "enum Both<s2/U> {r}\n    s2 is owner or ref\n    Pair(s2/U during r)\n    Nil\n";
    private const string Signature = "func f<s/T>(wa: s/i32 during a, x: ref/i32 during c) -> i32\n";
    private const string OwnerNotRef = "s is owner or ref\n    s is not ref";
    private const string Need = "func need<A>(v: A) -> ()\n    A is Owned\n    return ()\n";
    private const string Fit = "    let e: Option<ref/i32 during t.r> = .Some(x)\n";
    private const string Read = "    let m: Option<ref/i32 during t.r> = .None\n    let e: Option<ref/i32 during c> = m\n";
    private const string Main = "public func main() => ()\n";

    [Theory]
    [InlineData("let x = Message.Quit")]
    [InlineData("let x = Message.Write(\"text\")")]
    [InlineData("let x: Message = .Quit")]
    [InlineData("let x: Message = .Write(\"text\")")]
    [InlineData("func f() -> Message => .Write(\"text\")")]
    [InlineData("let x: Option<i32> = .Some(1)")]
    [InlineData("let x: Option<i32> = .None")]
    [InlineData("let x = Option<i32>.Some(1)")]
    [InlineData("let x = Option.Some(1)")]
    [InlineData("let x: Result<i32, string> = .Ok(1)")]
    [InlineData("let x: Result<i32, string> = .Err(\"text\")")]
    [InlineData("let x: ::Kimi.Option<i32> = ::Kimi.Option<i32>.Some(1)")]
    [InlineData("let x: Option<Option<i32>> = .Some(.Some(1))")]
    [InlineData("enum P<T>\n    Pair(T, (T, T))\nfunc f(a: i64)\n    let x = P.Pair(1, (a, a))")]
    [InlineData("enum P<T>\n    Pair(T, (T, T))\nfunc f(a: i64)\n    let y: P<i64> = P.Pair(1, (a, a))")]
    public void ConstructsQualifiedAndExpectedCases(string source)
    {
        var c = CompilationTestHelper.ParseSuccess("enum Message\n    Quit\n    Write(string)\n" + source);
        Assert.True(c.Bind().IsComplete, Describe(c));
        Assert.Contains(KotoTree.Walk(c.Kotonoha.RootKoto), x => c.Binding.TryGetEnumConstruction(x, out _));
    }

    [Theory]
    [InlineData("let x = .None")]
    [InlineData("let x: Option<i32> = .Some")]
    [InlineData("let x: Option<i32> = .None()")]
    [InlineData("let x: Option<i32> = .Some()")]
    [InlineData("let x: Option<i32> = .Some(1, 2)")]
    [InlineData("let x: Option<i32> = .Some(value: 1)")]
    [InlineData("let x: Option<i32> = .Some(\"text\")")]
    [InlineData("let x: Option<i8> = .Some(128)")]
    [InlineData("let x: Option<i32> = Option<string>.Some(\"text\")")]
    [InlineData("let x = Option.None")]
    [InlineData("let x = Option<i32>.Some")]
    [InlineData("let x = Option<i32>.None()")]
    [InlineData("let x: Option<i32> = .Missing")]
    [InlineData("let x: i32 = .Some(1)")]
    [InlineData("var v: Option<i32>\nlet x = v.None")]
    [InlineData("var v: Option<i32>\nlet x = v.Some(1)")]
    public void RejectsInvalidConstruction(string source)
    {
        var c = CompilationTestHelper.ParseSuccess(source);
        Assert.False(c.Bind().IsComplete);
        foreach (var expression in KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>())
        {
            Assert.False(c.Binding.TryGetEnumConstruction(expression, out _));
        }
    }

    [Fact]
    public void PayloadOperationsKeepOrderAndAcquisition()
    {
        var c = CompilationTestHelper.ParseSuccess("enum Pair<T>\n    Pair(T, string)\nfunc f<T>(a: T, b: string) -> Pair<T> => Pair<T>.Pair(a@move, b@move)");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var invocation = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>().Single();
        Assert.True(c.Binding.TryGetEnumConstruction(invocation, out var plan));
        Assert.Null(invocation.CallOf());
        Assert.Equal(0, plan!.Case.Ordinal);
        for (var i = 0; i < 2; i++)
        {
            // SPEC 13.5.3: each payload operand Place's own acquisition, its explicit `@move` (the conversion's own Temporary is its
            // materialization, another fact).
            Assert.Equal(HirAcquire.Move, HirTables.AdjustOf(((ConversionKoto)invocation.ArgumentNodes[i]).Left).Acquire);
            Assert.Same(invocation.ArgumentNodes[i], plan.PayloadOperations[i].Source);
            Assert.Equal(i, plan.PayloadOperations[i].ParameterIndex);
        }
    }

    [Fact]
    public void CoreOptionAndResultUseConditionalCopy()
    {
        // SPEC 22.1: Option is Copy when T is Copy, Result when T and E are Copy.
        var c = CompilationTestHelper.ParseSuccess("var a: Option<i32>\nvar b: Option<string>\nvar r: Result<i32, i32>\nvar s: Result<i32, string>\nvar t: Result<string, i32>");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var variables = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FieldKoto>().ToArray();
        ConstraintProof[] expected = [ConstraintProof.Proven, ConstraintProof.Refuted, ConstraintProof.Proven, ConstraintProof.Refuted, ConstraintProof.Refuted];
        Assert.Equal(expected, variables.Select(x => c.Binding.ProveCopy(x.TypeOf()!, x)));
    }

    [Theory]
    [InlineData("enum V<T> {a}\n    Some(ref/T during a)\n    None\nfunc f<T>(x: ref/T) -> V<T>{result}\n    origin result.a == x\n    return V<T>.Some(x)")]
    [InlineData("enum V<T> {a}\n    Some(ref/T during a)\n    None\nfunc f<T>(x: ref/T)\n    let v = V<T>.Some(x)")]
    [InlineData("func f<T>(x: ref/T) -> Option<ref/T during x> => .Some(x)")]
    [InlineData("func f<T>(x: uniq/T) -> Option<uniq/T during x> => .Some(x)")]
    [InlineData("enum V<T> {a}\n    Some(ref/T during a)\nfunc f()\n    var n = 1\n    let v = V<i32>.Some(n)")]
    [InlineData("enum V<T> {a}\n    Some(ref/T during a)\n    None\nfunc f<T>(x: ref/T) -> V<T>{result}\n    origin result.a == x\n    return .None")]
    public void PreservesPayloadOriginContracts(string source)
    {
        var c = CompilationTestHelper.ParseSuccess(source);
        Assert.True(c.Bind().IsComplete, Describe(c));
        var use = KotoTree.Walk(c.Kotonoha.RootKoto).First(x => c.Binding.TryGetEnumConstruction(x, out _));
        Assert.True(c.Binding.TryGetEnumConstruction(use, out var plan));
        Assert.True(plan!.Type.OriginArguments.Count != 0 || plan.Type.Components[0].Origin is not null);
    }

    [Theory]
    [InlineData("enum V<T> {a}\n    Some(ref/T during a)\nfunc f<T>(x: ref/T) -> V<T>{result}\n    origin result.a == static\n    return .Some(x)")]
    [InlineData("enum V\n    Some(ref/i32)")]
    [InlineData("enum E\n    A\n    A(i32)")]
    [InlineData("enum E\n    A\n    func A() => ()")]
    [InlineData("enum E\n    func A() => ()\n    A")]
    [InlineData("struct Hidden\npublic enum E\n    A(Hidden)")]
    [InlineData("enum E\n    A\nenum E\n    B")]
    [InlineData("enum E<T>\n    A(T)\nenum E<T>\n    B")]
    [InlineData("enum E<T>\n    T is Copy\n    A(T)\nlet x = E.A(\"text\")")]
    [InlineData("enum E<T>\n    A(T)\n    public func f() => ()\nE.f()")]
    public void RejectsInvalidDeclarationsAndOriginContracts(string source)
    {
        var c = MinimalEmissionTest.Analyze(source, output: OutputKind.Library);
        Assert.False(c.Binding.Result.IsComplete && c.Analysis.IsVerified); // R7-O1 H: the analysis rejects it (A5's record; Binding judges no body relation, F-H1-5).
    }

    // SPEC 6.5.2, 15.3.6 (O-1054 (L)): a Case construction's Origins are inferred from the expected Type and the payloads as any
    // construction's; in an executable body an Origin neither determines is the construction's local region, for a payload-free Case too, and
    // nothing here reads it (MissingOriginBinding_Kd at the construction before, each V); a stored Property's initializer is such a body too,
    // whose region may not leave into the stored Type (O-1066 (B); PropertyBindingTest). Rows: an Application's top-level `let` (its startup
    // body); `E.B` at a `var`, in an `if` block, in an anonymous function's, a nested function's, a group function's and a constructor's body,
    // in a `do`, captured by a Closure and as a `match` Subject; a nested Case and a nested Never payload; a Case as a generic and as a typed
    // argument; a written Type argument and a generic body's. ConstructorTypeInferenceTest holds the Never payload, the `let` and the concrete
    // Pair (PLAN G463's rows).
    [Theory]
    [InlineData("enum V<T> {a}\n    Some(ref/T during a)\n    None\nlet v = V<i32>.None")]
    [InlineData(Case + "func f() -> i32\n    var e = E.B\n    return 0\n" + Main)]
    [InlineData(Case + "func f(b: bool) -> i32\n    if b\n        let e = E.B\n    return 0\n" + Main)]
    [InlineData(Case + "func f() -> i32\n    let k = func () -> i32\n        let e = E.B\n        return 0\n    return k()\n" + Main)]
    [InlineData(Case + "func f() -> i32\n    func g() -> i32\n        let e = E.B\n        return 0\n    return g()\n" + Main)]
    [InlineData("enum E2<T> {a}\n    A(ref/T during a)\n    B\nfunc f() -> i32\n    let e = E2<i32>.B\n    return 0\n" + Main)]
    [InlineData("enum G2<T> {a}\n    Some(ref/T during a)\n    None\nfunc g<T>() -> i32\n    let e = G2<T>.None\n    return 0\n" + Main)]
    [InlineData(Case + "group G\n    public func h() -> i32\n        let e = E.B\n        return 0\n" + Main)]
    [InlineData(Case + "struct S\n    public let n: i32\n    public init()\n        let e = E.B\n        self.n = 1\n" + Main)]
    [InlineData(Case + "func f() -> i32\n    let n = label w: do\n        let e = E.B\n        exit to w 0\n    return n\n" + Main)]
    [InlineData(Case + "func f() -> i32\n    let e = E.B\n    let k = func [e@move] () -> i32 => 0\n    return k()\n" + Main)]
    [InlineData(Case + "func f() -> i32\n    return match E.B\n        .A(let r) => 0\n        .B => 1\n" + Main)]
    [InlineData(Case + "func f() -> i32\n    let o = Option.Some(E.B)\n    return 0\n" + Main)]
    [InlineData(Case + "func f() -> i32\n    let o = Option.Some(E.A($abort(\"x\")))\n    return 0\n" + Main)]
    [InlineData(Case + "func take<T>(x: T) -> i32\n    return 0\nfunc f() -> i32\n    return take(E.B)\n" + Main)]
    [InlineData(Case + "func takeE(e: E) -> i32 => 0\nfunc f() -> i32\n    return takeE(E.B)\n" + Main)]
    public void AnUnsolvedCaseOriginIsALocalRegionOfTheConstruction(string source)
    {
        var check = DiagnosticCorpus.Check(source);
        Assert.True(check.Accepted, string.Join("\n", check.Diagnostics.Select(static x => $"{x.Code}: {x.Label}")));
    }

    // SPEC 6.5.2, 8.15.2, 15.3.6 (O-1054 (L)): per Semantics case, as any call's: where `s` is owner the payload `wa@move` gives `r` no
    // bound, so there `r` is the construction's local region, at a `let` and at a `var`, with no clause or with one that relates the
    // other Origins, fitted by `.Some(x)` (F) or read through a `.None` local (L): the sixteen E-a-{n,o}-*-{F,L}-v (MissingOriginBinding_Kd
    // before; dev accepted the ten with a `var` or a clause, and refused the six with neither by UnprovenOriginRelation_Kd at the reader).
    // The owner's `one` is ("s is owner", "let", none, F), and the owner's `two` (`s` owner or ref, no `not ref`) is the last row.
    [Theory]
    [InlineData(OwnerNotRef, "let", "", 'F')]
    [InlineData(OwnerNotRef, "let", "", 'L')]
    [InlineData(OwnerNotRef, "var", "", 'L')]
    [InlineData("s is owner", "let", "", 'F')]
    [InlineData("s is owner", "let", "", 'L')]
    [InlineData("s is owner", "var", "", 'L')]
    [InlineData(OwnerNotRef, "var", "", 'F')]
    [InlineData(OwnerNotRef, "let", "origin c outlives a", 'F')]
    [InlineData(OwnerNotRef, "var", "origin c outlives a", 'F')]
    [InlineData(OwnerNotRef, "let", "origin a outlives c", 'L')]
    [InlineData(OwnerNotRef, "var", "origin a outlives c", 'L')]
    [InlineData("s is owner", "var", "", 'F')]
    [InlineData("s is owner", "let", "origin c outlives a", 'F')]
    [InlineData("s is owner", "var", "origin c outlives a", 'F')]
    [InlineData("s is owner", "let", "origin a outlives c", 'L')]
    [InlineData("s is owner", "var", "origin a outlives c", 'L')]
    [InlineData("s is owner or ref", "let", "origin c outlives a", 'F')]
    public void AnUnsolvedCaseOriginIsALocalRegionInEachSemanticsCase(string constraints, string declaration, string clause, char tail)
    {
        var check = DiagnosticCorpus.Check(PerCase(constraints, clause, declaration, tail == 'F' ? Fit : Read));
        Assert.True(check.Accepted, string.Join("\n", check.Diagnostics.Select(static x => $"{x.Code}: {x.Label}")));
    }

    // SPEC 15.3.6, 15.2.3, 15.6 (O-1054 (L)): the invalid twins: the construction's local region is never static, so Owned over it is not
    // proven (`need`, also where `s` is owner under `a outlives static`), and a capture's result `t.r` from `c` fails there, where
    // `c outlives a` gives `r` no bound: each record at its reader (MissingOriginBinding_Kd at the construction before; dev accepted the
    // two per-case twins).
    [Theory]
    [InlineData(Case + Need + "func f() -> i32\n    let e = E.B\n    need(e@move)\n    return 0\n", nameof(DiagnosticCode.UnprovenConstraint_Kd))]
    [InlineData(Both + Need + Signature + "    " + OwnerNotRef + "\n    origin a outlives static\n    let t = Both<s/i32>.Pair(wa@move)\n    let m: Option<ref/i32 during t.r> = .None\n    need(m)\n    return 0\n", nameof(DiagnosticCode.UnprovenConstraint_Kd))]
    [InlineData(Both + Signature + "    s is owner\n    origin c outlives a\n    var t = Both<s/i32>.Pair(wa@move)\n    let h = func [t@move] (z: ref/i32 during c) -> ref/i32 during t.r => z\n    return 0\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd))]
    public void TheInvalidTwinsOfAnUnsolvedCaseOriginFailAtTheirReader(string body, string code)
        => Assert.Equal([code], DiagnosticCorpus.Check(body + Main).Diagnostics.Select(static x => x.Code));

    // SPEC 15.3.6 Equalities, 15.2.3 (O-1054 (L), O-1048 (D′)): as a callee's and a constructor's owner's, the enum's declared relations are
    // its construction's solve's bounds with no evidence too, so `origin a outlives static` makes the payload-free Case's `a` `static`
    // and Owned holds, directly and through a `let` (UnprovenConstraint_Kd at `need` on the first revision of commit L; MissingOriginBinding_Kd
    // before, both V). The relation stays an obligation: a payload from `c` does not outlive `static` (UnprovenOriginRelation_Kd, I).
    [Theory]
    [InlineData("func f() -> i32\n    need(K.B)\n    return 0\n", "")]
    [InlineData("func f() -> i32\n    let e = K.B\n    need(e@move)\n    return 0\n", "")]
    [InlineData("func f(x: ref/i32 during c) -> i32\n    let e = K.A(x)\n    return 0\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd))]
    public void TheEnumsOwnClauseFixesACaseOriginNoEvidenceGives(string body, string code)
    {
        const string Static = "enum K {a}\n    origin a outlives static\n    A(ref/i32 during a)\n    B\n";
        Assert.Equal(code.Length == 0 ? Array.Empty<string>() : new[] { code }, DiagnosticCorpus.Check(Static + Need + body + Main).Diagnostics.Select(static x => x.Code));
    }

    // SPEC 15.3.6, 6.5.2: a Case without payload is a construction as any other, its Origins solved at its own node. The solve took the call for that node,
    // which such a Case has none of (CheckFaulted_Kd). Each row has the same answer for `E.B` and for `E.C(1)`, whose payload names no Origin.
    [Theory]
    [InlineData("func f(x: ref/i32) -> i32\n    let e = §\n    let m: Option<ref/i32 during e.a> = .Some(x)\n    return 0\n", "")]
    [InlineData("func f(x: ref/i32, y: ref/i32) -> ref/i32 during y\n    let e = §\n    let k = func [e] (z: ref/i32 during e.a) -> ref/i32 during e.b => z\n    return k(x)\n", "UnprovenOriginRelation_Kd 11:12")]
    public void ACaseWithoutPayloadSolvesItsOriginsAsOneWithAPayload(string body, string record)
    {
        const string Related = "enum E {a, b}\n    Self is Copy\n    origin a outlives b\n    A(ref/i32 during a)\n    D(ref/i32 during b)\n    B\n    C(i32)\n";
        foreach (var construction in (string[])["E.B", "E.C(1)"])
        {
            var records = DiagnosticCorpus.LocatedRecords(Related + body.Replace("§", construction, StringComparison.Ordinal) + Main);
            Assert.Equal((construction, record), (construction, string.Join(" | ", records.Select(static x => string.Join(' ', x.Split(' ', 3).Take(2))))));
        }
    }

    // SPEC 6.5.2, 3.5: a bare Non-Copy or Copy-unproven Place never Moves into a payload.
    [Theory]
    [InlineData("enum Pair<T>\n    Pair(T, string)\nfunc f<T>(a: T, b: string) -> Pair<T> => Pair<T>.Pair(a, b@move)")]
    [InlineData("enum Pair<T>\n    Pair(T, string)\nfunc f<T>(a: T, b: string) -> Pair<T> => Pair<T>.Pair(a@move, b)")]
    [InlineData("enum Message\n    Write(string)\nlet text = \"text\"\nlet x = Message.Write(text)")]
    public void BarePayloadPlacesRequireATransfer(string source)
    {
        var c = CompilationTestHelper.ParseSuccess(source);
        Assert.False(c.Bind().IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code == DiagnosticCode.TransferRequired_Kd);
    }

    // SPEC 6.5.2, 3.5, 8.14 (DECISIONS BU-45): a payload Place is acquired by its bare acquisition, so a pair layer Copies or
    // Reborrows by case, and only a case without a plan (an owner whose target is not proven Copy, the exclusive case through a shared
    // path) fails. Each row: Binding's errors.
    [Theory]
    [InlineData("value: s/T", "s is owner or uniq\n    T is Copy", "s/T", "value", "")]
    [InlineData("value: s/T", "s is ref or uniq", "s/T", "value", "")]
    [InlineData("value: s/T", "s is owner or uniq", "s/T", "value", "TransferRequired_Kd value")]
    [InlineData("x: ref/(s/T during a) during b", "s is ref or uniq", "s/T during a", "x@follow", "TransferRequired_Kd x@follow")]
    public void APairPayloadIsAcquiredByCase(string parameters, string constraints, string payloadType, string payload, string errors)
    {
        var source = $"func f<s/T>({parameters}) -> ()\n    {constraints}\n    let o: Option<{payloadType}> = .Some({payload})\n    _ = o@move\n";
        var c = CompilationTestHelper.ParseSuccess(source);
        c.Bind();
        Assert.Equal(errors, string.Join("; ", CompilationTestHelper.BindingErrors(c).Select(x => $"{x.Code} {source.Substring(x.Span.Start, x.Span.Length)}")));
    }

    [Theory]
    [InlineData("enum E<T>\n    Both(T, T)\nvar b: i8\nlet x = E.Both(1, b)")]
    [InlineData("enum E<T>\n    Both(T, T)\nvar b: i8\nlet x = E.Both(b, 1)")]
    [InlineData("enum E<T>\n    T is Copy\n    A(T)\nlet x = E.A(1)")]
    [InlineData("enum E\n    A\n    public func f() -> i32 => 1\nlet x = E.f()")]
    [InlineData("enum Option<T>\n    Mine(T)\nlet x = Option<i32>.Mine(1)\nlet y: ::Kimi.Option<i32> = .Some(1)")]
    public void SharesInferenceConstraintsAndMemberLookup(string source)
    {
        var c = CompilationTestHelper.ParseSuccess(source);
        Assert.True(c.Bind().IsComplete, Describe(c));
    }

    [Fact]
    public void RebindInvalidatesConstructionAfterCaseCollision()
    {
        var c = CompilationTestHelper.ParseSuccess("enum E\n    A(i32)\nlet x = E.A(1)");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var call = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>().Single();
        Assert.True(c.Binding.TryGetEnumConstruction(call, out var plan));
        var declaration = (EnumKoto)plan!.Case.Owner.Declaration;
        c.Kotonoha.CreateCodeContext().Parse(declaration, "func A() => ()");
        Assert.False(c.Bind().IsComplete);
        Assert.False(c.Binding.TryGetEnumConstruction(call, out _));
    }

    // SPEC 10.5.1, 6.5.2 (owner decision (1)): a contextual Case argument waits: it resolves only in the selected candidate's expected
    // enum, and is completed there without committing a loser; an unfitted literal, an aggregate literal's elements and nested Case
    // syntax take the payload Type, so a Tuple of literals fits as its literals do.
    [Theory]
    [InlineData("func f(x: Option<i32>) => ()\nf(.Some(1))", true)]
    [InlineData("func f(x: Option<i32>) => ()\nf(.None)", true)]
    [InlineData("func f(x: Option<Option<i8>>) => ()\nf(.Some(.Some(127)))", true)]
    [InlineData("func f(x: Option<i8>) => ()\nf(.Some(128))", false)]
    [InlineData("func f(x: Option<i32>) => ()\nfunc f(x: Option<i8>) => ()\nf(.None)", false)]
    [InlineData("func f<T>(x: Option<T>, y: T) => ()\nf(.Some(1), 2)", true)]
    [InlineData("func f<T>(x: T) => ()\nfunc f(x: Option<i32>) => ()\nf(.None)", false)]
    [InlineData("func f(x: Option<(i64, i64)>) => ()\nf(.Some((1, 2)))", true)]
    [InlineData("func f(x: Option<(i8, i64)>) => ()\nf(.Some((128, 2)))", false)]
    [InlineData("func f(x: Option<Option<(i64, i64)>>) => ()\nf(.Some(.Some((1, 2))))", true)]
    [InlineData("func f(x: Option<(i64, Option<i8>)>) => ()\nf(.Some((1, .None)))", true)]
    [InlineData("func f(x: Option<[2 of i64]>) => ()\nf(.Some([1, 2]))", true)]
    public void AContextualCaseArgumentWaitsForTheSelectedCandidate(string source, bool valid)
    {
        var c = CompilationTestHelper.ParseSuccess(source);
        Assert.Equal(valid, c.Bind().IsComplete);
        var call = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>().First();
        Assert.Equal(valid, call.CallOf() is not null);
        if (!valid)
        {
            Assert.DoesNotContain(KotoTree.Walk(c.Kotonoha.RootKoto), x => c.Binding.TryGetEnumConstruction(x, out _));
        }
    }

    // SPEC 10.5.1, 6.5.2, 10.1 (K's G924 text; the owner's O-333 R3 (a), superseding BU-2's owner decision (1), "never probed per
    // candidate"; PLAN G924 AF-3b, ArgFlow ruling 121): a contextual Case is checked against the expected Type under each remaining
    // candidate, so a candidate whose payload Type takes no payload is inapplicable: `128` is no `i8` (12.3), so the `i32` candidate is
    // selected (its result `i32` is the one `s` takes), in either declaration order and inside a Tuple payload; where both
    // payload Types take it, step 2 of 10.4 finds no candidate best (the invalid twin).
    [Theory]
    [InlineData("func f(x: Option<i8>) -> bool => true\nfunc f(x: Option<i32>) -> i32 => 1\nlet r = f(.Some(128))\nlet s: i32 = r", null)]
    [InlineData("func f(x: Option<i32>) -> i32 => 1\nfunc f(x: Option<i8>) -> bool => true\nlet r = f(.Some(128))\nlet s: i32 = r", null)]
    [InlineData("func f(x: Option<(i8, i8)>) -> bool => true\nfunc f(x: Option<(i32, i32)>) -> i32 => 1\nlet r = f(.Some((128, 1)))\nlet s: i32 = r", null)]
    [InlineData("func f(x: Option<i32>) => ()\nfunc f(x: Option<i64>) => ()\nf(.Some(1))", "f(.Some(1))")]
    public void AContextualCaseIsCheckedPerCandidate(string source, string? ambiguous)
    {
        var check = DiagnosticCorpus.Check(source);
        if (ambiguous is null)
        {
            Assert.True(check.Accepted, string.Join("; ", check.Diagnostics.Select(static x => x.Code)));
            return;
        }

        var error = Assert.Single(check.Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.AmbiguousBinding_Kd), ambiguous), (error.Code, source.Substring(error.Span!.Value.Start, error.Span.Value.Length)));
    }

    // SPEC 6.5.2 item 2, 10.8.1, 10.5.1: a Case construction takes the expected Type's slots first, then its payloads' evidence by kind,
    // element by element, then the Literal defaults; under the argument probe a construction with an unbound slot waits for its call.
    // An anonymous payload's written header is evidence at a callable position (SPEC 10.5.4), and a waiting callable at an F binds it and
    // is completed once every other slot is bound (SPEC 10.5). A Field's initializer constructs a Case at the Field's Type, also of an enum
    // declared later. An enum's own inferred Case construction
    // inside the enum leaves T open and takes T' := T from its payload part by part (c2-case, PLAN G1516, SPEC 10.8: V,
    // UnresolvedBinding_Kd before, a Q13 named class 1 acceptance move), as at the expected `Wrap<T>` (c2-casee).
    [Theory]
    [InlineData("struct S\n    public let x: Option<i32> = Option.Some(1)")]
    [InlineData("struct S\n    public var x: P<i32> = P.Pair(1, (2, 3))\nenum P<T>\n    Pair(T, (T, T))")]
    [InlineData("enum Two<T>\n    Both(T, (T) -> i64)\nfunc f(a: i64)\n    let x = Two.Both(a, func (v) => v)")]
    [InlineData("enum Two<T>\n    Both(T, (T) -> i64)\nfunc f(a: i64)\n    let x = Two.Both(a, func (v: i64) -> i64 => v)")]
    [InlineData("enum F<T>\n    Pair(T, (T, (T) -> T))\nfunc f()\n    let x = F.Pair(1@i32, (2, func (v) => v))")]
    [InlineData("enum H<T>\n    Make((T) -> T)\nfunc f()\n    let x = H.Make(func (v: i64) -> i64 => v)")]
    [InlineData("enum F<T>\n    Pair(T, (T, (T) -> T))\nfunc takeF(value: F<i64>) => ()\nfunc f() => takeF(F.Pair(1, (2, func (v) => v)))")]
    [InlineData("func f()\n    let x = Option.Some(func (v: i64) -> i64 => v)")]
    [InlineData("enum W<T>\n    Wrap(T, i64)\nfunc f()\n    let x = W.Wrap(func (v: i64) -> i64 => v, 1)")]
    [InlineData("func inc(v: i64) -> i64 => v + 1\nfunc f()\n    let x = Option.Some(inc)")]
    [InlineData("func takeF(value: Option<(i64) -> i64>) => ()\nfunc f() => takeF(Option.Some(func (v) => v))")]
    [InlineData("enum Two<T>\n    Both(T, T)\nfunc f(w: (i64, i64)) -> Two<(i64, i64)> => Two.Both((1, 2), w)")]
    [InlineData("enum Two<T>\n    Both(T, T)\nfunc f(a: i64) -> Two<(i64, i64)> => Two.Both((1, 2), (a, a))")]
    [InlineData("enum P<T>\n    Pair(T, (T, T))\nfunc f(a: i64) -> P<i64> => P.Pair(1, (1, a))")]
    [InlineData("enum P<T>\n    Pair(T, (T, T))\nfunc identity<T>(value: T) -> T => value@move\nfunc f(a: (i64, i64)) -> P<i64> => P.Pair(identity(1), a)")]
    [InlineData("enum F<T>\n    Pair(T, (T, (T) -> T))\nfunc f() -> F<i32> => F.Pair(1, (2, func (v: i32) -> i32 => v))")]
    [InlineData("enum Q<T>\n    Items(T, [2 of T])\nfunc f(a: i64) -> Q<i64> => Q.Items(1, [a, a])")]
    [InlineData("func takeOpt(value: Option<i64>) => ()\nfunc f() => takeOpt(Option.Some(1))")]
    [InlineData("func takeOpt(value: Option<i64>) => ()\nfunc f() => takeOpt(Option.None)")]
    [InlineData("func f()\n    var values: Array<Option<i64>> = []\n    values@uniq.append(Option.Some(1))")]
    [InlineData("func identity<T>(value: T) -> T => value@move\nfunc f()\n    let o: Option<i64> = Option.Some(identity(1))")]
    [InlineData("enum E\n    A((i32) -> i32)\n    B\nstruct S\n    public let e: E = E.A(func (x: i32) -> i32 => x)")]
    [InlineData("enum E\n    A((i32) -> i32)\n    B\nfunc f()\n    let e = E.A(func (x: i32) -> i32 => x)")]
    [InlineData("enum E\n    A((i32) -> i32)\n    B\ngroup K\n    public func idg<T>(x: i32) -> i32 => x\nstruct S\n    public let e: E = E.A(K.idg<i32>)")]
    [InlineData("enum Wrap<T>\n    One(Option<T>)\n    Zero\n    func again(self: ref/Self, x: Option<T>) -> i32\n        let w = Wrap.One(x@move)\n        return 0")] // c2-case
    [InlineData("enum Wrap<T>\n    One(Option<T>)\n    Zero\n    func again(self: ref/Self, x: Option<T>) -> i32\n        let w: Wrap<T> = Wrap.One(x@move)\n        return 0")] // c2-casee
    public void ACaseConstructionSolvesItsSlotsFromItsPayloads(string source)
    {
        var c = CompilationTestHelper.ParseSuccess(source);
        Assert.True(c.Bind().IsComplete, Describe(c));
        Assert.Contains(KotoTree.Walk(c.Kotonoha.RootKoto), x => c.Binding.TryGetEnumConstruction(x, out _));
    }

    // SPEC 6.5.2 item 2, 10.8 ("Once `s` is bound, such a layer is formed"; PLAN G886): a payload at an application whose binder another
    // payload fixes, before or after it, by its Type or by its literal's default, is read again, as a call's argument
    // (PairAnnotationBindingTest.ASourceIsReadAgainOnceItsLayerIsFormed).
    [Theory]
    [InlineData("case-v", "enum E<s/T, X> {a}\n    s is owner or ref\n    P(s/Option<X> during a, s/T, ref/i32 during a)\n    N\nfunc use(r: ref/i32, o: Option<i32>) -> i32\n    let k: i64 = 1\n    let e = E.P(o@move, k@move, r)\n    return 0\n", "clean")]
    [InlineData("case-vs", "enum E<s/T, X> {a}\n    s is owner or ref\n    P(s/T, s/Option<X> during a, ref/i32 during a)\n    N\nfunc use(r: ref/i32, o: Option<i32>) -> i32\n    let k: i64 = 1\n    let e = E.P(k@move, o@move, r)\n    return 0\n", "clean")]
    [InlineData("case-i", "enum E<s/T, X> {a}\n    s is owner or ref\n    P(s/Option<X> during a, s/T, ref/i32 during a)\n    N\nfunc use(r: ref/i32, o: bool) -> i32\n    let k: i64 = 1\n    let e = E.P(o@move, k@move, r)\n    return 0\n", "1*TypeMismatch_Kd")]
    [InlineData("case-is", "enum E<s/T, X> {a}\n    s is owner or ref\n    P(s/T, s/Option<X> during a, ref/i32 during a)\n    N\nfunc use(r: ref/i32, o: bool) -> i32\n    let k: i64 = 1\n    let e = E.P(k@move, o@move, r)\n    return 0\n", "1*TypeMismatch_Kd")]
    [InlineData("case-ref-v", "enum E<s/T, X> {a}\n    s is owner or ref\n    P(s/(ref/Option<X> during a) during a, s/T, ref/i32 during a)\n    N\nfunc use(r: ref/i32, o: ref/Option<i32>) -> i32\n    let k: i64 = 1\n    let e = E.P(o, k@move, r)\n    return 0\n", "clean")]
    [InlineData("case-ref-i", "enum E<s/T, X> {a}\n    s is owner or ref\n    P(s/(ref/Option<X> during a) during a, s/T, ref/i32 during a)\n    N\nfunc use(r: ref/i32, o: ref/bool) -> i32\n    let k: i64 = 1\n    let e = E.P(o, k@move, r)\n    return 0\n", "1*TypeMismatch_Kd")]
    [InlineData("case-tuple-v", "enum E<s/T, X> {a}\n    s is owner or ref\n    P((s/Option<X> during a, s/T), ref/i32 during a)\n    N\nfunc use(r: ref/i32, o: Option<i32>) -> i32\n    let k: i64 = 1\n    let e = E.P((o@move, k@move), r)\n    return 0\n", "clean")]
    [InlineData("case-tuple-i", "enum E<s/T, X> {a}\n    s is owner or ref\n    P((s/Option<X> during a, s/T), ref/i32 during a)\n    N\nfunc use(r: ref/i32, o: bool) -> i32\n    let k: i64 = 1\n    let e = E.P((o@move, k@move), r)\n    return 0\n", "1*TypeMismatch_Kd")]
    [InlineData("case-head-v", "enum E<F, s/T, X>\n    s is owner or ref\n    F is Callable<(s/Option<X>) -> i32>\n    P(F, s/T)\n    N\nfunc use() -> i32\n    let k: i64 = 1\n    let e = E.P(func (a: Option<i32>) -> i32 => 0, k@move)\n    return 0\n", "clean")]
    [InlineData("case-head-vs", "enum E<F, s/T, X>\n    s is owner or ref\n    F is Callable<(s/Option<X>) -> i32>\n    P(s/T, F)\n    N\nfunc use() -> i32\n    let k: i64 = 1\n    let e = E.P(k@move, func (a: Option<i32>) -> i32 => 0)\n    return 0\n", "clean")]
    [InlineData("case-head-i", "enum E<F, s/T, X>\n    s is owner or ref\n    F is Callable<(s/Option<X>) -> i32>\n    P(F, s/T)\n    N\nfunc use() -> i32\n    let k: i64 = 1\n    let e = E.P(func (a: bool) -> i32 => 0, k@move)\n    return 0\n", "1*TypeMismatch_Kd")]
    [InlineData("case-join-v", "enum E<s/T, X> {a}\n    s is owner or ref\n    P(s/Option<X> during a, s/T, ref/i32 during a)\n    N\nfunc use(r: ref/i32, c: bool, o: Option<i32>, q: Option<i32>) -> i32\n    let k: i64 = 1\n    let e = E.P(if c => o@move else => q@move, k@move, r)\n    return 0\n", "clean")]
    [InlineData("case-join-i", "enum E<s/T, X> {a}\n    s is owner or ref\n    P(s/Option<X> during a, s/T, ref/i32 during a)\n    N\nfunc use(r: ref/i32, c: bool, o: bool, q: bool) -> i32\n    let k: i64 = 1\n    let e = E.P(if c => o else => q, k@move, r)\n    return 0\n", "1*TypeMismatch_Kd")]
    [InlineData("chain-case-v", "enum E<s/S, t/T, u/U, X>{a}\n    s is owner or ref\n    t is owner or ref\n    u is owner or ref\n    P(s/Option<X> during a, t/Option<s/S during a> during a, u/Option<t/T during a> during a, u/U, ref/i32 during a)\n    N\nfunc use(r: ref/i32, a0: Option<i32>, a1: Option<i64>, a2: Option<i16>, a3: i8) -> i32\n    let e = E.P(a0@move, a1@move, a2@move, a3, r)\n    return 0\n", "clean")]
    [InlineData("chain-case-vs", "enum E<s/S, t/T, u/U, X>{a}\n    s is owner or ref\n    t is owner or ref\n    u is owner or ref\n    P(u/U, u/Option<t/T during a> during a, t/Option<s/S during a> during a, s/Option<X> during a, ref/i32 during a)\n    N\nfunc use(r: ref/i32, a3: i8, a2: Option<i16>, a1: Option<i64>, a0: Option<i32>) -> i32\n    let e = E.P(a3, a2@move, a1@move, a0@move, r)\n    return 0\n", "clean")]
    [InlineData("chain-case-i", "enum E<s/S, t/T, u/U, X>{a}\n    s is owner or ref\n    t is owner or ref\n    u is owner or ref\n    P(s/Option<X> during a, t/Option<s/S during a> during a, u/Option<t/T during a> during a, u/U, ref/i32 during a)\n    N\nfunc use(r: ref/i32, a0: bool, a1: Option<i64>, a2: Option<i16>, a3: i8) -> i32\n    let e = E.P(a0, a1@move, a2@move, a3, r)\n    return 0\n", "1*TypeMismatch_Kd")]
    [InlineData("case-lit-v", "enum E<s/T, X> {a}\n    s is owner or ref\n    P(s/Option<X> during a, s/T, ref/i32 during a)\n    N\nfunc use(r: ref/i32, o: Option<i32>) -> i32\n    let k: i64 = 1\n    let e = E.P(o@move, 5, r)\n    return 0\n", "clean")]
    [InlineData("case-lit-vs", "enum E<s/T, X> {a}\n    s is owner or ref\n    P(s/T, s/Option<X> during a, ref/i32 during a)\n    N\nfunc use(r: ref/i32, o: Option<i32>) -> i32\n    let k: i64 = 1\n    let e = E.P(5, o@move, r)\n    return 0\n", "clean")]
    [InlineData("case-lit-i", "enum E<s/T, X> {a}\n    s is owner or ref\n    P(s/Option<X> during a, s/T, ref/i32 during a)\n    N\nfunc use(r: ref/i32, o: bool) -> i32\n    let k: i64 = 1\n    let e = E.P(o@move, 5, r)\n    return 0\n", "1*TypeMismatch_Kd")]
    [InlineData("case-lit-is", "enum E<s/T, X> {a}\n    s is owner or ref\n    P(s/T, s/Option<X> during a, ref/i32 during a)\n    N\nfunc use(r: ref/i32, o: bool) -> i32\n    let k: i64 = 1\n    let e = E.P(5, o@move, r)\n    return 0\n", "1*TypeMismatch_Kd")]
    [InlineData("case-ref-pair", "func stop() -> Never => $abort(\"stop\")\nfunc some<A>(v: A) -> Option<A> => .Some(v@move)\nfunc wo<A>(v: A) -> Option<Wrapping<A>>\n    A is PrimitiveInteger\n    return stop()\nfunc same<A>(v: A) -> A => v@move\nfunc wrap<A>(v: A) -> Wrapping<A>\n    A is PrimitiveInteger\n    return stop()\nenum F<s/T, X> {c}\n    s is owner or ref\n    P(s/Option<X> during c, X, s/T during c)\nfunc use(k: i32, q: ref/i32, o: Option<i32>) -> i32\n    let e = F.P(o@move, 6, q)\n    return 0\n", "clean")]
    [InlineData("case-ref-pair-s", "func stop() -> Never => $abort(\"stop\")\nfunc some<A>(v: A) -> Option<A> => .Some(v@move)\nfunc wo<A>(v: A) -> Option<Wrapping<A>>\n    A is PrimitiveInteger\n    return stop()\nfunc same<A>(v: A) -> A => v@move\nfunc wrap<A>(v: A) -> Wrapping<A>\n    A is PrimitiveInteger\n    return stop()\nenum F<s/T, X> {c}\n    s is owner or ref\n    P(s/T during c, X, s/Option<X> during c)\nfunc use(k: i32, q: ref/i32, o: Option<i32>) -> i32\n    let e = F.P(q, 6, o@move)\n    return 0\n", "clean")]
    public void APayloadIsReadAgainOnceItsLayerIsFormed(string form, string source, string records)
        => Assert.Equal((form, records), (form, DiagnosticCorpus.RecordProfile(source)));

    // SPEC 6.5.2 item 2, 10.8, 15.6.1 (owner O-27 (a)): an explicit Type argument that differs from the expected Type's only in its
    // Origins is kept, and the result's fit judges the Origin relation: under the clause, through `let`, nested and in a user enum.
    [Theory]
    [InlineData("func f(x: ref/i32 during a, y: ref/i32 during c) -> Option<ref/i32 during c>\n    origin a outlives c\n    return Option<ref/i32 during a>.Some(x)\n")]
    [InlineData("func f(x: ref/i32 during a, y: ref/i32 during c) -> Option<ref/i32 during c>\n    origin a outlives c\n    return Option<ref/i32 during a>.None\n")]
    [InlineData("func f<s/T>(x: s/T during a, y: ref/i32 during c) -> Option<s/T during c>\n    s is ref\n    origin a outlives c\n    return Option<s/T during a>.Some(x)\n")]
    [InlineData("func f<s/T>(x: s/T during a, y: ref/i32 during c) -> Option<s/T during c>\n    s is ref\n    origin a outlives c\n    return Option<s/T during a>.None\n")]
    [InlineData("func f(x: ref/i32 during a, y: ref/i32 during c) -> ()\n    origin a outlives c\n    let o: Option<ref/i32 during c> = Option<ref/i32 during a>.Some(x)\n    _ = o\n")]
    [InlineData("enum E<T>\n    A(T, i32)\n    N\nfunc f(x: ref/i32 during a, y: ref/i32 during c) -> E<ref/i32 during c>\n    origin a outlives c\n    return E<ref/i32 during a>.A(x, 1)\n")]
    [InlineData("func f(x: ref/i32 during static, y: ref/i32 during c) -> Option<ref/i32 during c>\n    return Option<ref/i32 during static>.Some(x)\n")]
    [InlineData("func f(x: ref/i32 during a, y: ref/i32 during c) -> Option<Option<ref/i32 during c>>\n    origin a outlives c\n    return .Some(Option<ref/i32 during a>.Some(x))\n")]
    [InlineData("func f(x: ref/i32 during a, y: ref/i32 during c) -> Option<Option<ref/i32 during c>>\n    origin a outlives c\n    return Option<Option<ref/i32 during a>>.Some(.Some(x))\n")]
    public void AnExplicitCaseArgumentKeepsItsOriginsAgainstTheExpectedType(string source)
        => Assert.Empty(DiagnosticCorpus.Check(source + "public func main() -> () => ()\n").Diagnostics);

    // SPEC 6.5.2, 10.8.1, 23.1: a payload that does not fit its decided payload Type is the construction's one Type mismatch, settled,
    // typed or Literal alike, as a call's misfit is the call's; a slot no evidence or default binds is the construction's own record, on
    // which its waiting payloads depend; a waiting callable's own failure is its record (SPEC 10.5). An explicit Type argument that
    // differs from the expected Type's in structure or Semantics is the construction's Type mismatch; one that differs only in its
    // Origins is the result's Origin relation, and a payload against the kept argument is the payload's record (SPEC 6.5.2 item 2, 15.6.1).
    // In an invariant position (under `uniq/`, or a `uniq/T` Field) the clause `a outlives c` does not prove the required `a == c`.
    [Theory]
    [InlineData("enum P<T>\n    Pair(T, (T, T))\nfunc f(a: i64)\n    let x = P.Pair(1, [a, a])\n", nameof(DiagnosticCode.TypeMismatch_Kd), "P.Pair(1, [a, a])")]
    [InlineData("func f()\n    let x: Option<i64> = Option.Some(true)\n", nameof(DiagnosticCode.TypeMismatch_Kd), "Option.Some(true)")]
    [InlineData("func f() -> Option<i64> => .Some(true)\n", nameof(DiagnosticCode.TypeMismatch_Kd), ".Some(true)")]
    [InlineData("enum Two<T>\n    Both(T, T)\nfunc f() -> Two<i64> => Two.Both(\"a\", \"b\")\n", nameof(DiagnosticCode.TypeMismatch_Kd), "Two.Both(\"a\", \"b\")")]
    [InlineData("func takeOpt(value: Option<i64>) => ()\nfunc f() => takeOpt(.Some(true))\n", nameof(DiagnosticCode.NoApplicableOverload_Kd), "takeOpt(.Some(true))")]
    [InlineData("enum Two<T>\n    Both(T, T)\nfunc f(b: bool)\n    let x: Two<i64> = Two.Both(b, 1)\n", nameof(DiagnosticCode.TypeMismatch_Kd), "Two.Both(b, 1)")]
    [InlineData("enum Two<T>\n    Both(T, T)\nfunc f() => Two.Both(1, 2.0)\n", nameof(DiagnosticCode.TypeMismatch_Kd), "Two.Both(1, 2.0)")]
    [InlineData("enum Two<T>\n    Both(T, (T) -> i64)\nfunc f(a: i64)\n    let x = Two.Both(a, func (v: bool) -> i64 => 1)\n", nameof(DiagnosticCode.TypeMismatch_Kd), "Two.Both(a, func (v: bool) -> i64 => 1)")]
    [InlineData("func identity<T>(value: T) -> T => value@move\nfunc f()\n    let x = Option.Some(identity)\n", nameof(DiagnosticCode.UnboundTypeArgument_Kd), "identity")]
    [InlineData("func f()\n    let x = Option.Some(func (v) => v)\n", nameof(DiagnosticCode.UnresolvedBinding_Kd), "v")]
    [InlineData("func f()\n    let x = Option<bool>.Some(1)\n", nameof(DiagnosticCode.TypeMismatch_Kd), "1")]
    [InlineData("func f(x: ref/i32 during a, y: ref/i32 during c) -> Option<ref/i32 during c>\n    return Option<ref/i32 during a>.Some(x)\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "Option<ref/i32 during a>.Some(x)")]
    [InlineData("func f(x: ref/i32 during a, y: ref/i32 during c) -> Option<ref/i32 during c>\n    return Option<ref/i32 during a>.None\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "Option<ref/i32 during a>.None")]
    [InlineData("func f<s/T>(x: s/T during a, y: ref/i32 during c) -> Option<s/T during c>\n    s is ref\n    return Option<s/T during a>.Some(x)\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "Option<s/T during a>.Some(x)")]
    [InlineData("func f(x: ref/i32 during a, y: ref/i32 during c) -> Option<ref/i32 during c>\n    origin c outlives a\n    return Option<ref/i32 during a>.Some(x)\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "Option<ref/i32 during a>.Some(x)")]
    [InlineData("func f(x: ref/i32 during a) -> Option<ref/i32 during static>\n    return Option<ref/i32 during a>.Some(x)\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "Option<ref/i32 during a>.Some(x)")]
    [InlineData("func f(x: ref/i32 during a, y: ref/i32 during c) -> Option<ref/i32 during c>\n    origin a outlives c\n    return Option<ref/i32 during a>.Some(y)\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "y")]
    [InlineData("func f(x: ref/i32 during a, y: ref/i32 during c) -> Option<ref/i32 during c>\n    origin a outlives c\n    return Option<ref/i64 during a>.None\n", nameof(DiagnosticCode.TypeMismatch_Kd), "Option<ref/i64 during a>.None")]
    [InlineData("func f(x: uniq/i32 during a, y: ref/i32 during c) -> Option<ref/i32 during c>\n    origin a outlives c\n    return Option<uniq/i32 during a>.Some(x)\n", nameof(DiagnosticCode.TypeMismatch_Kd), "Option<uniq/i32 during a>.Some(x)")]
    [InlineData("func f(x: ref/i32 during a, y: ref/i32 during c) -> Option<ref/i32 during c>\n    origin a outlives c\n    return Option<uniq/i32 during a>.None\n", nameof(DiagnosticCode.TypeMismatch_Kd), "Option<uniq/i32 during a>.None")]
    [InlineData("func f(x: uniq/(ref/i32 during a) during u, y: ref/i32 during c) -> Option<uniq/(ref/i32 during c) during u>\n    origin a outlives c\n    return Option<uniq/(ref/i32 during a) during u>.Some(x)\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "Option<uniq/(ref/i32 during a) during u>.Some(x)")]
    [InlineData("struct Slot<T> {w}\n    public let value: uniq/T during w\n\nfunc f(x: Slot<ref/i32 during a> during u, y: ref/i32 during c) -> Option<Slot<ref/i32 during c> during u>\n    origin a outlives c\n    return Option<Slot<ref/i32 during a> during u>.Some(x@move)\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "Option<Slot<ref/i32 during a> during u>.Some(x@move)")]
    [InlineData("enum W<T>\n    Make(T, T)\n    Empty\n\nfunc mk<U>(u: U) -> Option<U>\n    return Option.Some(u@move)\n\nfunc f<T>(w: W<T>) -> i32\n    return 0\n\nfunc g() -> i32\n    return f(W.Make(.Some(1), mk(true)))\n\n", nameof(DiagnosticCode.TypeMismatch_Kd), "1")]
    [InlineData("enum W<T>\n    Make(T, T)\n    Empty\n\nfunc mk<U>(u: U) -> Option<U>\n    return Option.Some(u@move)\n\nfunc f<T>(w: W<T>) -> i32\n    return 0\n\nfunc g() -> i32\n    return f(W.Make(.Some(nope), mk(2)))\n\n", nameof(DiagnosticCode.UnresolvedBinding_Kd), "nope")]
    public void ACaseConstructionReportsItsOwnFailure(string source, string code, string at)
    {
        var error = Assert.Single(DiagnosticCorpus.Check(source + "public func main() -> () => ()\n").Diagnostics);
        Assert.Equal((code, at), (error.Code, source.Substring(error.Span!.Value.Start, error.Span.Value.Length)));
    }

    // SPEC 10.5.1, 6.5.2 (PLAN G924, the owner's O-341 (a)): after selection a part that no expected Type reaches takes its own Type: a
    // nested call or construction is resolved with no expected result, its literals defaulting, and that Type binds the slot. Both
    // were ACaseConstructionReportsItsOwnFailure's rows before G924 (UnresolvedBinding_Kd, UnboundTypeArgument_Kd).
    [Theory]
    [InlineData("func identity<T>(value: T) -> T => value@move\nfunc f()\n    let o = Option.Some(identity(1))\n")]
    [InlineData("func takeGeneric<T>(value: Option<T>) => ()\nfunc f() => takeGeneric(Option.Some(1))\n")]
    [InlineData("enum W<T>\n    Make(T, T)\n    Empty\n\nfunc id<U>(u: U) -> U\n    return u@move\n\nfunc f<T>(w: W<T>) -> i32\n    return 0\n\nfunc g(c: bool) -> i32\n    return f(W.Make(if c => id(1) else => id(3), id(2)))\n\n")]
    [InlineData("enum W<T>\n    Make(T, T)\n    Empty\n\nfunc mk<U>(u: U) -> Option<U>\n    return Option.Some(u@move)\n\nfunc f<T>(w: W<T>) -> i32\n    return 0\n\nfunc g() -> i32\n    return f(W.Make(.Some(1), mk(2)))\n\n")]
    public void ANestedPartAtAnUnboundSlotTakesItsOwnType(string source)
        => Assert.Empty(DiagnosticCorpus.Check(source + "public func main() -> () => ()\n").Diagnostics);

    // SPEC 15.6.1, 10.2 row 2 (PLAN G585, G430; DECISIONS Q13, R4-M108, R4-M111): a payload borrowed from a body Place, a literal's
    // temporary or a local, that does not outlive the Case's Origin is UnsatisfiedOriginRelation_Kd at the payload, once; the failed relation
    // passes no Loan (15.6.5; DECISIONS Q34), so the borrowed Place's end has no record.
    [Theory]
    [InlineData("    return Option<ref/i32 during a>.Some(1)\n", "1")]
    [InlineData("    let n = 1\n    return Option<ref/i32 during a>.Some(n)\n", "n")]
    public void ABorrowedPayloadThatDoesNotOutliveItsCaseIsOneRecord(string body, string at)
    {
        var source = "func f(x: ref/i32 during a, y: ref/i32 during c) -> Option<ref/i32 during c>\n    origin a outlives c\n" + body + "public func main() -> () => ()\n";
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd), at), (error.Code, source.Substring(error.Span!.Value.Start, error.Span.Value.Length)));
    }

    // SPEC 6.5.2, 10.8.1 (PLAN G381): a Case constructed in a Field initializer reports its own Type mismatch, and only it.
    [Fact]
    public void ACaseConstructionInAFieldInitializerReportsItsOwnFailure()
    {
        const string Source = "struct S\n    public let x: Option<bool> = Option<bool>.Some(1)\npublic func main() -> () => ()\n";
        var errors = DiagnosticCorpus.Check(Source).Diagnostics.OrderBy(static x => x.Span!.Value.Start);
        (string Code, string Text)[] expected = [(nameof(DiagnosticCode.TypeMismatch_Kd), "1")];
        Assert.Equal(expected, errors.Select(x => (x.Code, Source.Substring(x.Span!.Value.Start, x.Span.Value.Length))));
    }

    // SPEC 6.5.2, 7.7.4 (PLAN G381, G826): a payload erased in the initializer of a group's Property, which is static storage: its Closure
    // storage limit sits at the `let`, with the located limit at a use (v45). A Field's payload is valid: h2t in PropertyBindingTest.
    [Fact]
    public void APayloadErasedInAStaticPropertyHasTheStorageLimit()
    {
        const string Source = "enum E\n    A((i32) -> i32)\n    B\ngroup S5\n    public let e: E = E.A(func (x: i32) -> i32 => x)\nfunc h() -> i32\n    let r = S5.e@ref\n    return 0\npublic func main() -> () => ()\n";
        var errors = DiagnosticCorpus.Check(Source).Diagnostics.OrderBy(static x => x.Span!.Value.Start);
        (string Code, string Text)[] expected = [(nameof(DiagnosticCode.Unsupported_Kd), "let e: E = E.A(func (x: i32) -> i32 => x)"), (nameof(DiagnosticCode.Unsupported_Kd), "S5.e@ref")];
        Assert.Equal(expected, errors.Select(x => (x.Code, Source.Substring(x.Span!.Value.Start, x.Span.Value.Length))));
    }

    // SPEC 10.8, 3.8 (DECISIONS BU-2, R11): a Never element is no evidence, while a Never component of a typed part's Type is.
    [Theory]
    [InlineData("let x = P.Pair(1, ((return 1), a))")]
    [InlineData("let x = P.Pair(1, (a, (return 1)))")]
    public void ANeverElementOfAPayloadIsNoEvidence(string statement)
    {
        var c = CompilationTestHelper.ParseSuccess("enum P<T>\n    Pair(T, (T, T))\nfunc f(a: i64) -> i32\n    " + statement + "\n    return 0\n");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var construction = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>().Select(x => BoundEnumConstruction.Of(c.Binding, x)).Single(x => x is not null)!;
        Assert.Equal("i64", construction.Type.Components[0].Name);
    }

    [Fact]
    public void BindingConstructionDoesNotCertifyOwnership()
    {
        var c = CompilationTestHelper.ParseSuccess("let x: Option<i32> = .Some(1)");
        Assert.True(c.Bind().IsComplete, Describe(c));
        Assert.False(c.Analysis.IsVerified);
        Assert.True(c.Analyze().IsVerified);
    }

    [Theory]
    [InlineData("    let value: i32")]
    [InlineData("    property value: i32 { get }")]
    [InlineData("    init() => ()")]
    [InlineData("    drop() => ()")]
    [InlineData("    struct Nested")]
    public void ForbiddenEnumMembersCannotPassParsingAndBinding(string member)
    {
        var c = Compilation.CreateForTest();
        c.Kotonoha.CreateCodeContext().Parse(c.Kotonoha.RootKoto, "enum E\n    A\n" + member);
        Assert.True(TestDiagnostics.Of(c).Length != 0 || !c.Bind().IsComplete);
    }

    // A per-case construction `Both<s/i32>.Pair(wa@move)` in `f` (O-1054 (L)'s `one` and `two`): its constraints, clause, declaration and tail.
    private static string PerCase(string constraints, string clause, string declaration, string tail)
        => Both + Signature + "    " + constraints + "\n" + (clause.Length == 0 ? string.Empty : "    " + clause + "\n") + "    " + declaration +
            " t = Both<s/i32>.Pair(wa@move)\n" + tail + "    return 0\n" + Main;

    private static string Describe(Compilation c) => string.Join("\n", c.Binding.Issues.Select(x => $"{x.Code}: {x.Node} ({x.Node.GetType().Name}, parent {x.Node.Parent?.GetType().Name})"));

    [Collection<AllocationIsolationCollection>]
    [Trait("Purpose", "Allocation")]
    public class AllocationTests
    {
        [Fact]
        public void WarmEnumBindingReusesIdentitiesAndPlanStorage()
        {
            var c = CompilationTestHelper.ParseSuccess("enum E<T>\n    Both(T, string)\n" + string.Join('\n', Enumerable.Range(0, 128).Select(i => $"let v{i} = E<i32>.Both({i}, \"x\")")));
            Assert.True(c.Bind().IsComplete, Describe(c));
            var call = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>().First();
            Assert.True(c.Binding.TryGetEnumConstruction(call, out var plan));
            Assert.Equal(0, AllocationMeasurement.Measure(() => c.Bind()));
            Assert.True(c.Binding.TryGetEnumConstruction(call, out var rebound));
            Assert.Same(plan, rebound);
        }

        [Fact]
        public void WarmPayloadEvidenceAndWaitingConstructionsAllocateNothing()
        {
            var c = CompilationTestHelper.ParseSuccess(
                "enum P<T>\n    Pair(T, (T, T))\nfunc takeOpt(value: Option<i64>) => ()\nfunc f(a: i64)\n    let x = P.Pair(1, (1, a))\n    takeOpt(Option.Some(1))");
            Assert.True(c.Bind().IsComplete, Describe(c));
            Assert.Equal(0, AllocationMeasurement.Measure(() => c.Bind()));
        }

        [Fact]
        public void WarmContextualConstructionPreservesBorrowOperations()
        {
            var c = CompilationTestHelper.ParseSuccess("func take(x: Option<ref/i32 during static>) => ()\nfunc f(x: ref/i32 during static)\n    take(.Some(x))");
            Assert.True(c.Bind().IsComplete, Describe(c));
            Assert.Equal(0, AllocationMeasurement.Measure(() => c.Bind()));
        }
    }
}
