// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Linq;
using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;
using static XunitTest.ParseTestHelper;

namespace XunitTest;

/// <summary>SPEC 13.5.3: E@copy Copies a proven-Copy value and never transfers or borrows. Bare @owner remains invalid;
/// object adaptations and complete targets keep the ordinary acquisition rules.</summary>
public class CopyOperationTest
{
    private const string Point =
        "struct Point\n    Self is Copy\n    public var x: i32\n    public var y: i32\n    public init(x: i32, y: i32)\n        self.x = x\n        self.y = y\n";

    // Scalars, aggregates, references and referents are copied, and every source stays usable.
    private const string ValuesSource =
        Point + "var n: i32 = 5\nlet a = n@copy\nn += 1\nrequire a == 5 and n == 6 else => $abort(\"scalar\")\n" +
        "let pair = (1, true)\nlet b = pair@copy\nrequire b.0 == 1 and pair.1 else => $abort(\"tuple\")\n" +
        "var fixed: [2 of i32] = [1, 2]\nlet c = fixed@copy\nfixed[0] = 9\nrequire c[0] == 1 and fixed[0] == 9 else => $abort(\"array\")\n" +
        "var p = Point.init(1, 2)\nlet q = p@copy\np.x = 5\nlet y = p@copy.y\nrequire q.x == 1 and p.x == 5 and y == 2 else => $abort(\"struct\")\n" +
        "let o: Option<i32> = .Some(3)\nlet u = o@copy\nmatch u\n    .Some(3) => ()\n    _ => $abort(\"option\")\n" +
        "let unit = ()@copy\nrequire unit == () else => $abort(\"unit\")\nrequire p.x@copy + 1 == 6 and (n@copy) / 2 == 3 else => $abort(\"chain\")\n" +
        "let r = n@ref\nlet s = r@copy\nlet t = r@follow@copy\nrequire s == 6 and t == 6 else => $abort(\"reference\")\nConsole.writeLine(\"ok\")";

    // A copied Subject is label ByValue: match bindings and for items are owned, and the original stays unchanged.
    private const string SubjectsSource =
        "var count: i32 = 5\nmatch count@copy\n    var m\n        m += 1\n        require m == 6 else => $abort(\"match\")\nrequire count == 5 else => $abort(\"count\")\n" +
        "var fixed: [3 of i32] = [1, 2, 3]\nvar total: i32 = 0\nfor var v in fixed@copy\n    v += 10\n    total += v\n" +
        "require total == 36 and fixed[0] == 1 else => $abort(\"for\")\nConsole.writeLine(\"ok\")";

    // A generic Type is copied only with Copy evidence.
    private const string GenericSource =
        "func twice<T>(value: ref/T) -> (T, T)\n    T is Copy\n    return (value@follow@copy, value@follow@copy)\n" +
        "let pair = twice(7)\nrequire pair.0 == 7 and pair.1 == 7 else => $abort(\"generic\")\nConsole.writeLine(\"ok\")";

    private const string MovedStructMemberSource =
        "struct Tracked\n    public var n: i32\n    public init(n: i32) => self.n = n\n    drop\n        Console.writeLine(\"drop\")\n" +
        "var t = Tracked.init(7)\nlet a = t@move.n\nrequire a == 7 else => $abort(\"move\")\nConsole.writeLine(\"after\")";

    // The declarations that the table of the Copy rule asks about, one for each way to declare Copy or not to.
    private const string CopyTypes =
        "contract Dup: Copy\ncontract Keeper<K>\n    K is Copy\ncontract Sub<A>: Keeper<(A, i32)>\ncontract Box\n    associate Item\n" +
        "struct None<A>\n    public let a: raw/A\nstruct Always<A>\n    Self is Copy\n    public let a: raw/A\n" +
        "struct If<A>\n    Self is Copy when A is Copy\n    public let a: A\nenum Either<A>\n    Self is Copy when A is Copy\n    One(A)\n    Neither\n" +
        "struct Both<A, B>\n    Self is Copy when A is Copy, B is Copy\n    public let a: A\n    public let b: B\n" +
        "struct Second<A, B>\n    Self is Copy when B is Copy\n    public let a: raw/A\n    public let b: B\n" +
        "struct Whole<s/A>\n    Self is Copy when s is ref\n    public let a: s/A\nstruct Target<s/A>\n    Self is Copy when A is Copy\n    public let a: i32\n" +
        "struct Outer<A>\n    public struct Inner\n        Self is Copy when A is Copy\n        public let a: A\n" +
        "struct Item<A>\n    A is Box\n    Self is Copy when A.Item is Copy\n    public let a: A.Item\n" +
        "struct Holds<V>\n    Self is Box\n    associate Box.Item is V\nstruct Requires<A>\n    Self is Copy when A is Dup\n    public let a: A\n" +
        "struct Dups\n    Self is Dup\n    Self is Copy\nstruct Owner\n    drop => ()\n" +
        "struct Owns<A>\n    Self is Copy when A is Owned\n    public let a: raw/A\nstruct Twos<A>\n    Self is Copy when A is [2 of i32]\n    public let a: raw/A\n" +
        "open struct Base<T>\n    public init() => ()\n    public virtual func f(self: objref/Self, x: ref/T) -> T\n        T is Copy\n        return x@follow\n";

    private const string Asks = "func f<T, U>(x: ";

    [Theory]
    [InlineData("Values", ValuesSource)]
    [InlineData("Subjects", SubjectsSource)]
    [InlineData("Generic", GenericSource)]
    public void CopiesExecute(string name, string source)
        => ScalarEmissionTest.EmitFixture("CopyOperation" + name, source, "ok\n");

    // A struct acquired by @move is a temporary receiver: its member is read, and the temporary is destroyed once at the
    // end of the full expression while the moved local is not destroyed again.
    [Fact]
    public void AMemberOfAMovedStructTemporaryIsReadOnce()
        => ScalarEmissionTest.EmitFixture("CopyOperationMovedStructMember", MovedStructMemberSource, "drop\nafter\n");

    [Fact]
    public void ACopyIsAnIdentityAcquisitionThatKeepsItsPlace()
    {
        var c = MinimalEmissionTest.Analyze("var n: i32 = 1\nlet a = n@copy\nn = 2\nlet b = n");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var conversion = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<ConversionKoto>().Single();
        Assert.Equal(ConversionBinding.Identity, conversion.ConversionOf().Kind);
        Assert.Equal(BoundType.I32, conversion.TypeOf());
        Assert.True(c.Analysis.IsVerified, string.Join("\n", c.Problems));
    }

    [Fact]
    public void ACopiedSubjectIsByValue()
    {
        var c = MinimalEmissionTest.Analyze("var count: i32 = 1\nmatch count@copy\n    var n => n += 5");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var match = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<MatchKoto>().Single();
        Assert.True(c.Binding.TryGetMatch(match, out var plan));
        Assert.Equal(SubjectMode.ByValue, plan!.Mode);
    }

    [Theory]
    [InlineData("let text = \"a\"\nlet b = text@copy", DiagnosticCode.NonCopyOperand_Kd)]
    [InlineData("let b = \"a\"@copy", DiagnosticCode.NonCopyOperand_Kd)]
    [InlineData("func same<T>(value: T) -> T => value@copy", DiagnosticCode.NonCopyOperand_Kd)]
    [InlineData("var n: i32 = 1\nlet r = n@uniq\nlet s = r@copy", DiagnosticCode.NonCopyOperand_Kd)]
    [InlineData("let n: i32 = 1\nlet m = n@owner", DiagnosticCode.BareOwningShorthand_Kd)]
    [InlineData("let text = \"a\"\nlet m = text@move@owner", DiagnosticCode.BareOwningShorthand_Kd)]
    [InlineData("let n: i32 = 1\nlet m = n@((owner))", DiagnosticCode.BareOwningShorthand_Kd)]
    [InlineData("struct Node\n    public var v: i32 = 0\nlet h = Kimi.Intrinsics.makeObj(Node.init())\nlet g = h@obj", DiagnosticCode.TransferRequired_Kd)]
    [InlineData("struct Node\n    public var v: i32 = 0\nfunc f(h: rc/Node)\n    let g = h@rc", DiagnosticCode.TransferRequired_Kd)]
    [InlineData("struct Node\n    public var v: i32 = 0\nfunc f(h: arc/Node)\n    let g = h@arc", DiagnosticCode.TransferRequired_Kd)]
    [InlineData("struct Node\n    public var v: i32 = 0\nfunc take(h: rc/Node) => ()\nfunc f(h: rc/Node) => take(h)", DiagnosticCode.TransferRequired_Kd)]
    [InlineData("struct Node\n    public var v: i32 = 0\nfunc f(h: rc/Node)\n    let alias = h@copy", DiagnosticCode.NonCopyOperand_Kd)]
    [InlineData("struct Node\n    public var v: i32 = 0\nfunc f(h: arc/Node)\n    let alias = h@copy", DiagnosticCode.NonCopyOperand_Kd)]
    public void InvalidCopiesAndBareOwningShorthandsAreDiagnosed(string source, DiagnosticCode code)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code == code);
        Assert.False(c.Generate(TextWriter.Null));
    }

    [Theory]
    [InlineData("let n: i32 = 1\nlet m = n@owner/i32")]
    [InlineData("let n: i32 = 1\nlet m = n@(owner/i32)")]
    [InlineData("let text = \"a\"\nlet m = text@move@owner/string")]
    public void CompleteOwningTargetsRemainIdentityAcquisitions(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.Contains(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<ConversionKoto>(), x => x.ConversionOf().Kind == ConversionBinding.Identity);
    }

    [Fact]
    public void CopyEndsTheTargetAndContinuesThePostfixChain()
    {
        var tree = ParseSuccess("let value = point@copy.x");
        var access = Assert.IsType<MemberAccessKoto>(Assert.IsType<FieldKoto>(Assert.Single(tree.GeneratedFunction!.Body!.Items)).InitializerKoto);
        var conversion = Assert.IsType<ConversionKoto>(access.Left);
        Assert.Equal("copy", conversion.Right.ToString());
    }

    // The same for an enum whose Case has the layer beside another payload element.
    [Theory]
    [InlineData("{own}", "UnsatisfiedConstraint_Kd: Self is Copy|NonCopyOperand_Kd: c@copy")]
    [InlineData("", null)]
    public void ASelfLayerAmongAPayloadsElementsMakesItsTypeNonCopy(string annotation, string? records)
        => Assert.Equal(
            records is null ? [] : records.Split('|'),
            RawPointerSyntaxTest.Records("enum C\n    Self is Copy\n    Two(i32, raw" + annotation + "/i32)\n    None\nfunc f(c: C) -> C => c@copy"));

    [Fact]
    public void CopyIsNotASemanticsPrefix()
    {
        var tree = Parse("let value = source@copy/i32\nlet after = 1");
        Assert.Contains(TestDiagnostics.Of(tree), x => x.Code == nameof(DiagnosticCode.MisplacedSyntax_Kd));
        Assert.Equal("after", Assert.IsType<FieldKoto>(tree.GeneratedFunction!.Body!.Items.Last()).NameKoto.IdentifierName);
    }

    // DECISIONS BU-88 (SPEC 3.5.2, 8.3.2, 8.8; Q-1748 U1): every reader after Binding asks one rule (Binding.CopyGroundOf, through TyCtxt.Copies), and its
    // answer is the proof's (ProveCopy) for every row of SPEC 3.5.2's table, every way to declare Copy, and every way by which a premise names a
    // composed Type whose parts are not Copy. Each row: the program, whose last `f` has the Type of `x` (a borrowed parameter's referent in an override);
    // what decides it; the answer under f's premises.
    [Theory]
    [InlineData(Asks + "i32) => ()", "Yes", true)]
    [InlineData(Asks + "Wrapping<i32>) => ()", "Yes", true)]
    [InlineData(Asks + "f64) => ()", "Yes", true)]
    [InlineData(Asks + "bool) => ()", "Yes", true)]
    [InlineData(Asks + "char) => ()", "Yes", true)]
    [InlineData(Asks + "()) => ()", "Yes", true)]
    [InlineData(Asks + "Never) => ()", "Yes", true)]
    [InlineData(Asks + "ref/T) => ()", "Yes", true)]
    [InlineData(Asks + "raw/T) => ()", "Yes", true)]
    [InlineData(Asks + "Slice<T>) => ()", "Yes", true)]
    [InlineData(Asks + "objref/Owner) => ()", "Yes", true)]
    [InlineData(Asks + "FromEnd<i32>) => ()", "Yes", true)]
    [InlineData(Asks + "Start) => ()", "Yes", true)]
    [InlineData(Asks + "End) => ()", "Yes", true)]
    [InlineData(Asks + "Range<i32, End>) => ()", "Yes", true)]
    [InlineData(Asks + "ClosedRange<i32, i32>) => ()", "Yes", true)]
    [InlineData(Asks + "ResolvedRange) => ()", "Yes", true)]
    [InlineData(Asks + "uniq/T) => ()", "No", false)]
    [InlineData(Asks + "objuniq/Owner) => ()", "No", false)]
    [InlineData(Asks + "obj/Owner) => ()", "No", false)]
    [InlineData(Asks + "rc/Owner) => ()", "No", false)]
    [InlineData(Asks + "arc/Owner) => ()", "No", false)]
    [InlineData(Asks + "UniqSlice<T>) => ()", "No", false)]
    [InlineData(Asks + "(T) -> i32) => ()", "No", false)]
    [InlineData(Asks + "Array<i32>) => ()", "No", false)]
    [InlineData(Asks + "Dictionary<i32, i32>) => ()", "No", false)]
    [InlineData(Asks + "string) => ()", "No", false)]
    [InlineData(Asks + "T) => ()", "Premises", false)]
    [InlineData(Asks + "T)\n    T is Copy\n    ()", "Premises", true)]
    [InlineData(Asks + "T)\n    T is Dup\n    ()", "Premises", true)]
    [InlineData(Asks + "T.Item)\n    T is Box\n    T.Item is Copy\n    ()", "Premises", true)]
    [InlineData(Asks + "(i32, bool)) => ()", "Parts", true)]
    [InlineData(Asks + "(i32, string)) => ()", "Parts", false)]
    [InlineData(Asks + "(T, i32)) => ()", "Parts", false)]
    [InlineData(Asks + "(T, i32))\n    T is Copy\n    ()", "Parts", true)]
    [InlineData(Asks + "[2 of T])\n    T is Copy\n    ()", "Parts", true)]
    [InlineData(Asks + "[0 of string]) => ()", "Parts", false)]
    [InlineData(Asks + "Loan<ref{origin a}/T>) => ()", "Parts", true)]
    [InlineData(Asks + "Loan<uniq{origin a}/T>) => ()", "Parts", false)]
    [InlineData(Asks + "Option<ref{origin a}/T>) => ()", "Parts", true)]
    [InlineData(Asks + "Option<(T, U)>)\n    T is Copy\n    ()", "Parts", false)]
    [InlineData(Asks + "None<i32>) => ()", "No", false)]
    [InlineData(Asks + "Always<string>) => ()", "Yes", true)]
    [InlineData(Asks + "Dups) => ()", "Yes", true)]
    [InlineData(Asks + "If<i32>) => ()", "Parts", true)]
    [InlineData(Asks + "If<T>) => ()", "Parts", false)]
    [InlineData(Asks + "If<T>)\n    T is Copy\n    ()", "Parts", true)]
    [InlineData(Asks + "Either<string>) => ()", "Parts", false)]
    [InlineData(Asks + "Either<i32>) => ()", "Parts", true)]
    [InlineData(Asks + "Both<T, i32>)\n    T is Copy\n    ()", "Parts", true)]
    [InlineData(Asks + "Both<T, U>)\n    T is Copy\n    ()", "Parts", false)]
    [InlineData(Asks + "Second<string, i32>) => ()", "Parts", true)]
    [InlineData(Asks + "Second<i32, string>) => ()", "Parts", false)]
    [InlineData(Asks + "Whole<ref{origin a}/T>) => ()", "Premises", true)]
    [InlineData(Asks + "Whole<string>) => ()", "Premises", false)]
    [InlineData(Asks + "Target<uniq{origin a}/i32>) => ()", "Premises", true)]
    [InlineData(Asks + "Target<ref{origin a}/string>) => ()", "Premises", false)]
    [InlineData(Asks + "Outer<i32>.Inner) => ()", "Parts", true)]
    [InlineData(Asks + "Outer<string>.Inner) => ()", "Parts", false)]
    [InlineData(Asks + "Item<Holds<i32>>) => ()", "Premises", true)]
    [InlineData(Asks + "Item<Holds<string>>) => ()", "Premises", false)]
    [InlineData(Asks + "Requires<Dups>) => ()", "Premises", true)]
    [InlineData(Asks + "Requires<i32>) => ()", "Premises", false)]
    [InlineData("func h<T>(y: T) => ()\nfunc f()\n    let x = h<i32>", "Yes", true)] // a Function Item
    [InlineData("func f(y: i32)\n    let x = func [y] () -> i32 => y", "Parts", true)] // a Closure
    [InlineData("func f(y: string)\n    let x = func [y@move] () => ()", "Parts", false)]
    [InlineData(Asks + "(T, i32))\n    U is Copy\n    U is (T, i32)\n    ()", "Parts", true)] // an identity
    [InlineData(Asks + "[2 of T])\n    U is Copy\n    U is [2 of T]\n    ()", "Parts", true)]
    [InlineData(Asks + "If<T>)\n    U is Copy\n    U is If<T>\n    ()", "Parts", true)]
    [InlineData(Asks + "(T, i32))\n    U is Keeper<(T, i32)>\n    ()", "Parts", true)] // a Contract on its parameter
    [InlineData(Asks + "If<(T, i32)>)\n    U is Keeper<(T, i32)>\n    ()", "Parts", true)]
    [InlineData(Asks + "[2 of T])\n    U is Keeper<[2 of T]>\n    ()", "Parts", true)]
    [InlineData(Asks + "(T, i32))\n    U is Sub<T>\n    ()", "Parts", true)]
    [InlineData("struct Derived<U> : Base<(U, i32)>\n    public init() : base() => ()\n    override func f(self: objref/Self, x: ref/(U, i32)) -> (U, i32) => x@follow", "Parts", true)] // an override under its original's premises
    [InlineData("struct Derived<U> : Base<[2 of U]>\n    public init() : base() => ()\n    override func f(self: objref/Self, x: ref/[2 of U]) -> [2 of U] => x@follow", "Parts", true)]
    [InlineData("struct Derived<U> : Base<If<U>>\n    public init() : base() => ()\n    override func f(self: objref/Self, x: ref/If<U>) -> If<U> => x@follow", "Parts", true)]
    [InlineData("open struct Lend<T>\n    T is Box\n    public init() => ()\n    public virtual func f(self: objref/Self, x: ref/T.Item) -> T.Item\n        T.Item is Copy\n        return x@follow\nstruct K<U>\n    Self is Box\n    associate Box.Item is (U, i32)\nstruct Derived<U> : Lend<K<U>>\n    public init() : base() => ()\n    override func f(self: objref/Self, x: ref/(U, i32)) -> (U, i32) => x@follow", "Parts", true)] // a projection: d10 and e9 of Q-1748
    [InlineData("struct K<V>\n    Self is Box\n    associate Box.Item is (V, i32)\ncontract Keep<X>\n    X is Box\n    X.Item is Copy\n" + Asks + "(T, i32))\n    U is Keep<K<T>>\n    ()", "Parts", true)]
    [InlineData(Asks + "(i32, Owns<ref{origin a}/i32>)) => ()", "Parts", false)] // closed Types: a part's condition reads an Origin or a length
    [InlineData(Asks + "(i32, Owns<ref{origin a}/i32>))\n    U is Copy\n    U is (i32, Owns<ref{a}/i32>)\n    ()", "Parts", true)]
    [InlineData(Asks + "(i32, Owns<ref{origin a}/i32>))\n    U is Keeper<(i32, Owns<ref{a}/i32>)>\n    ()", "Parts", true)]
    [InlineData("struct Derived {origin a} : Base<(i32, Owns<ref{a}/i32>)>\n    public init() : base() => ()\n    override func f(self: objref/Self, x: ref/(i32, Owns<ref{a}/i32>)) -> (i32, Owns<ref{a}/i32>) => x@follow", "Parts", true)]
    [InlineData("func f<length N, U>(x: (i32, Twos<[N of i32]>))\n    U is Copy\n    U is (i32, Twos<[N of i32]>)\n    ()", "Parts", true)]
    public void TheCopyRuleGivesTheProofsAnswer(string program, string ground, bool copy)
    {
        var (c, definition, type) = CopyQuestion(program);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.Equal((ground, copy), (c.Binding.CopyGroundOf(type, []).ToString(), c.Types.Copies(definition).Copy(type)));
        Assert.Equal(copy, c.Binding.ProveCopy(type, c.Binding.EffectPremises(definition), Binding.QuerySite.AfterPass) == ConstraintProof.Proven);
    }

    // SPEC 3.5.2, 8.7.1, 23.1.2: a failed `Self is Copy` opts in nothing, and its record stands. A second opt-in is refused, and neither stands, in
    // either order: each is validated by the proof that reads them both. The proof keeps the failure for its reader's record; neither says yes.
    [Theory]
    [InlineData("struct S<A>\n    Self is Copy\n    public let a: string\n")]
    [InlineData("struct S<A>\n    Self is Dup\n")]
    [InlineData("struct S<A>\n    Self is Copy when A is Nope\n")]
    [InlineData("struct S<A>\n    Self is Copy\n    Self is Copy when A is Nope\n")]
    [InlineData("struct S<A>\n    Self is Copy when A is Nope\n    Self is Copy\n")]
    [InlineData("struct S<A>\n    Self is Copy\n    Self is Copy when A is Copy\n")]
    [InlineData("struct S<A>\n    Self is Copy when A is Copy\n    Self is Copy\n")]
    [InlineData("struct S<A>\n    Self is Copy when A is Copy\n    Self is Copy when A is Dup\n")]
    public void AFailedOptInOptsInNothing(string declaration)
    {
        var (c, definition, type) = CopyQuestion(declaration + Asks + "S<i32>) => ()");
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Equal(("No", false), (c.Binding.CopyGroundOf(type, []).ToString(), c.Types.Copies(definition).Copy(type)));
        Assert.NotEqual(ConstraintProof.Proven, c.Binding.ProveCopy(type, c.Binding.EffectPremises(definition), Binding.QuerySite.AfterPass));
    }

    // SPEC 8.2.3, 8.3.2: a premise that a Type is Copy which its form refuses fails its declaration, so the rule's No contradicts no premise that stands.
    [Theory]
    [InlineData("Array<T>")]
    [InlineData("string")]
    [InlineData("((T) -> i32)")]
    [InlineData("(T, string)")]
    [InlineData("None<T>")]
    public void ACopyPremiseOnATypeThatIsNoneFailsItsDeclaration(string type)
        => Assert.StartsWith("InvalidConstraint_Kd: f<T, U>(x: ", Assert.Single(RawPointerSyntaxTest.Records(CopyTypes + Asks + type + ")\n    U is Copy\n    U is " + type + "\n    ()")), StringComparison.Ordinal);

    // SPEC 5.7: a `raw{own}` layer makes its Type non-Copy, while the pointer it holds is Copy; the same Field without `{own}`
    // keeps the Type Copy.
    [Theory]
    [InlineData("{own}", "UnsatisfiedConstraint_Kd: Self is Copy|NonCopyOperand_Kd: c@copy")]
    [InlineData("", null)]
    public void ASelfLayerMakesItsTypeNonCopy(string annotation, string? records)
        => Assert.Equal(
            records is null ? [] : records.Split('|'),
            RawPointerSyntaxTest.Records("struct C\n    Self is Copy\n    let p: raw" + annotation + "/i32\n    public init() => self.p = null\nfunc f(c: C) -> C => c@copy"));

    // PLAN G1141: a copy whose Copy proof rests on a failed premise derives from the premise's declaration (SPEC 13.5.3, 8.2.3, 23.1.2); a
    // copy beside a failed premise is valid where a valid premise proves it (8.3.2); a Non-Copy operand the premise does not name keeps the
    // copy's own record (13.5.3, 3.5.2).
    [Theory]
    [InlineData("T is Copyy\n    return v@copy", "UnresolvedBinding_Kd: Copyy")]
    [InlineData("T is Copy\n    T is Missing\n    return v@copy", "UnresolvedBinding_Kd: Missing")]
    [InlineData("T is Missing\n    let text = \"a\"\n    let b = text@copy\n    return v", "UnresolvedBinding_Kd: Missing|NonCopyOperand_Kd: text@copy")]
    public void ACopyOverAFailedPremiseIsThatPremisesDependent(string body, string records)
        => Assert.Equal(records.Split('|'), RawPointerSyntaxTest.Records("func f<T>(v: T) -> T\n    " + body));

    // G949 S1-r2 (s1r1-design's v13; SPEC 3.5.2, 8.7.1): a program's Copy proof of a library container reads the library's Copy
    // declaration, Option's `Self is Copy when T is Copy` (the copyByType family), which each pass resets over its own modules only, so the
    // proof holds after a second Bind and, from PLAN G949 S1-r1b, after a program pass. Labelled from SPEC first: Option<Point> is Copy
    // (Point declares Copy): no record; Option<Node> is not (Node declares none): NonCopyOperand_Kd at the copy.
    [Theory]
    [InlineData("Point", "")]
    [InlineData("Node", nameof(DiagnosticCode.NonCopyOperand_Kd))]
    public void ALibraryContainersCopyProofHoldsAcrossBinds(string element, string records)
    {
        var c = MinimalEmissionTest.Analyze("struct Point\n    Self is Copy\n    public var x: i32 = 1\nstruct Node\n    public var v: i32 = 0\nfunc f(o: Option<" + element + ">) -> Option<" + element + "> => o@copy\npublic func main() => ()\n");
        var first = Records(c);
        c.Bind();
        Assert.Equal(records, first);
        Assert.Equal(first, Records(c));

        static string Records(Compilation c) => string.Join('|', c.Binding.Issues.Select(static x => x.Code.ToString()));
    }

    // The last `f` of a program behind CopyTypes, and the Type of its `x`: its parameter's, an override's by its referent, or its local's.
    private static (Compilation Compilation, BindingSymbol Definition, BoundType Type) CopyQuestion(string program)
    {
        var c = MinimalEmissionTest.Analyze(CopyTypes + program + "\npublic func main() => ()\n");
        var f = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Last(static x => x.Name == "f");
        var type = f.Parameters.SingleOrDefault(static x => x.InternalName == "x") is { } parameter ? parameter.Type.TypeOf()!
            : KotoTree.Walk(f).OfType<FieldKoto>().Single(static x => x.NameKoto.IdentifierName == "x").InitializerKoto!.TypeOf()!;
        return (c, f.SymbolOf()!, f.Parameters.Count > 1 ? type.Components[0] : type);
    }
}
