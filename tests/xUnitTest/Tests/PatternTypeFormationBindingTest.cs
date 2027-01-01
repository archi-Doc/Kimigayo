// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Mir;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

public class PatternTypeFormationBindingTest
{
    private const string Payload = "contract HasItem\n    associate Item\nenum En<T>\n    T is HasItem\n    A(T.(HasItem).Item)\n    B\n";

    // APayloadsFormKeepsItsLoan's programs: a payload that a requirement returned, with a write to what it borrows and a read of it, and one
    // that the function stored.
    private const string Returned = "func eat<T>(t: T) => ()\ncontract Src\n    associate Item\n    func at(self: ref/Self) -> Self.Item\ncontract Mk<T>\n    func mk(v: T) -> Self\nstruct Bo {origin a}\n    Self is Src\n    Self is Mk<ref{a}/i32>\n" +
        "    associate Src.Item is ref{a}/i32\n    public let v: ref{a}/i32\n    public init(v: ref{a}/i32) => self.v = v\n    public func at(self: ref/Self) -> ref{a}/i32 => self.v\n" +
        "    public func mk(v: ref{a}/i32) -> Self => Self.init(v: v)\nenum Ep<T>\n    T is Src\n    Some(T.(Src).Item)\n    Nothing\nfunc use<V>(values: uniq{origin b}/Array<i32>, x: ref{b}/i32)\n" +
        "    V is Src\n    V.(Src).Item is ref{b}/i32\n    V is Mk<ref{b}/i32>\n    let v = V.mk(values@follow[0]@ref)\n    let p: Ep<V> = .Some(v.at())\n    var k = x\n    match p\n        .Some(let e) => k = e\n        .Nothing => ()\n    eat(v@move)\n";

    private const string ReturnedWrite = "    values@follow = [77, 78]\n";
    private const string ReturnedRead = "    Console.writeLine(\"\\(k@follow)\")\n";
    private const string ReturnedRun = "func run(values: uniq{origin b}/Array<i32>, x: ref{b}/i32) => use<Bo{b}>(values, x)\npublic func main()\n    let one: i32 = 1\n    var values: Array<i32> = [5, 6]\n    run(values@uniq, one@ref)\n";
    private const string Stored = Payload + "func use<T>(b: uniq{origin c}/i32) -> i32\n    T is HasItem\n    T.(HasItem).Item is ref{c}/i32\n    var s: i32 = 0\n    let e: En<T> = .A(b@follow@ref)\n    var k: ref{c}/i32 = b@follow@ref\n" +
        "    match e\n        .A(let v) => k = v@follow\n        _ => ()\n";

    // A Case whose payloads are a borrow by an open Semantics, which a premise makes a borrow of a borrow, and a borrow of i32.
    private const string Slot = "enum Slot<s2/U> {origin c}\n    s2 is owner or ref\n    Both(s2{c}/U, ref{c}/i32)\nfunc f<s/T, V>(v: s{origin b}/T, x: ref{origin a}/i32) -> i32\n    s is owner or ref\n";
    private const string SlotMatch = "    match Slot<s/T>.Both(v@move, x)\n        .Both(let p, let r)\n            return r@follow\n";

    // AnOmittedCaseArgumentsOriginIsTheMatchedOne's Types and the head of its function.
    private const string Matched = "enum Side<A, B>\n    Left(A)\n    Right(B)\nstruct Keep<T>\n    T is Owned\n    public let item: T\n    public init(item: T) => self.item = item@move\nstruct Bus<T>\n    public init() => ()\n    public enum Event\n        Heard(T)\n        Closed\n" +
        "struct Near {origin long, origin short}\n    long outlives short\n    public let far: ref{long}/i32\n    public let near: ref{short}/i32\n    public init(far: ref{long}/i32, near: ref{short}/i32)\n        self.far = far\n        self.near = near\n" +
        "func read(x: ref{origin a}/i32, y: ref{origin b}/i32) -> ref{a}/i32\n";

    // AMatchOverAWaitingTypeIsAskedForEveryArm's Types and the heads of its functions: a clause of each holds for a region of the body only once the body's regions have closed.
    private const string Waiting = "contract Kind\n    associate Part{origin s}\ncontract Show\n    func show(self: ref/Self) -> i32\nenum Slot<P> {origin a}\n    P is Kind\n    P.(Kind).Part{a} is Show\n    Full(ref{a}/i32)\n    Empty\n" +
        "struct Desk<P> {origin a}\n    P is Kind\n    P.(Kind).Part{a} is Show\n    public var slot: Slot<P>{a}\n    public init(slot: Slot<P>{a}) => self.slot = slot@move\nenum Keep<T>\n    T is Owned\n    Full(T)\n    Empty\n";

    private const string WaitingHead = "func read<P>(e: ref{static}/i32, near: ref/i32) -> i32\n    P is Kind\n    P.(Kind).Part{static} is Show\n";
    private const string WaitingSlot = "    var v = Slot<P>.Full(e)\n    v = .Empty\n";

    // PLAN G464 (SPEC 15.6.1, 15.3.4): a pattern's Type holding a Function Type is formed without the nested signature, whose input is
    // its premise, so the plan is Proven (dev: UnprovenConstraint_Kd at each pattern and Unsupported_Kd at each arm of the Pending plan).
    [Theory]
    [InlineData("struct T {origin a}\n    a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\nfunc host(s: ref/i32, o: Option<(Option<T{s}>) -> i32>) -> i32\n    return match o\n        .Some(let f) => 0\n        .None => 1\n", "clean")] // c1p
    public void ANestedSignatureInAPatternTypeIsNotFormedThere(string source, string records) => Assert.Equal(records, DiagnosticCorpus.RecordProfile(source));

    // SPEC 8.2.3, 14.8 (PLAN G2644): a payload's pattern and the Place below it read the payload's Type in the form that the function's premises give it
    // (Binding.PartTypeIn, MirBuilder.FollowTo). Fail-before: InvalidPattern_Kd at each valid destructuring and at the Boolean literal, which is
    // not exhaustive; InternalInvariant_Kd where a bound reference is followed.
    [Theory]
    [InlineData("tuple-v", "(i32, bool)", ".A((let a, true)) => return a@follow", "_", "")]
    [InlineData("case-v", "Option<i32>", ".A(.Some(let w)) => return w@follow", "_", "")]
    [InlineData("layer-v", "ref{q}/(i32, bool)", ".A((let a, true)) => return a@follow", "_", "")]
    [InlineData("follow-v", "ref{q}/i32", ".A(let v) => return v@follow@follow", "_", "")]
    [InlineData("arity-i", "(i32, bool)", ".A((let a, _, _)) => return 1", "_", "InvalidPattern_Kd: .A((let a, _, _)) => return 1")]
    [InlineData("case-i", "Option<i32>", ".A(.Ok(let a)) => return 1", "_", "UnresolvedBinding_Kd: .A(.Ok(let a)) => return 1 | InvalidPattern_Kd: .A(.Ok(let a)) => return 1")]
    [InlineData("cover-i", "bool", ".A(true) => return 1", ".B", "NonExhaustiveMatch_Kd: match x")]
    public void APayloadIsMatchedInTheFormItsPremiseGives(string form, string item, string arm, string rest, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, Payload + "func use<T>(x: En<T>, o: ref{origin q}/i32) -> i32\n    T is HasItem\n    T.(HasItem).Item is " + item + "\n    match x\n        " + arm + "\n        " + rest + " => return 0\npublic func main() => ()\n", records);

    // SPEC 6.5.2 item 3, 8.2.3, 15.3.4 (PLAN G4068): a written Type argument of a Case Pattern's qualifier equals the matched Type's where the two are
    // one Type at the match: two spellings of a Function Type, each with per-call Origins of its own, or two names that a premise makes one.
    // Fail-before: InvalidPattern_Kd at the first four rows too. SPEC 6.5.2 item 3, 15.4.2 (PLAN G4095): an Origin that it omits outside a nested signature is
    // the matched Type's at the same position, so another Type there is the one InvalidPattern_Kd. Fail-before, from `ref/i32`: MissingOriginBinding_Kd at each.
    [Theory]
    [InlineData("(ref/i32) -> ()", "(ref/i32) -> ()", true)]
    [InlineData("(ref/T, ref/T) -> bool", "(ref/U, ref/U) -> bool", true)]
    [InlineData("(string, [2 of (ref/i32) -> ref/i32])", "(string, [2 of (ref/i32) -> ref/i32])", true)]
    [InlineData("T", "U", true)]
    [InlineData("(ref/i32) -> ()", "(ref/i64) -> ()", false)]
    [InlineData("(ref/i32) -> ()", "(ref{static}/i32) -> ()", false)]
    [InlineData("(ref/i32) -> ref/i32", "(ref/i32) -> ref{static}/i32", false)]
    [InlineData("T", "V", false)]
    [InlineData("ref/i32", "ref/i32", true)]
    [InlineData("uniq/ref/string", "uniq/ref/string", true)]
    [InlineData("(T, Option<ref/i32>)", "(U, Option<ref/i32>)", true)]
    [InlineData("((ref/i32) -> (), Slice<i32>)", "((ref/i32) -> (), Slice<i32>)", true)]
    [InlineData("ref/i32", "ref/i64", false)]
    [InlineData("ref/i32", "uniq/i32", false)]
    [InlineData("ref/i32", "ref/ref/i32", false)]
    [InlineData("(ref/i32, ref/i32)", "(ref/i64, ref/i32)", false)]
    [InlineData("((ref/i32) -> (), ref/i32)", "((uniq/i32) -> (), ref/i32)", false)]
    public void AWrittenCaseArgumentIsTheMatchedOne(string matched, string written, bool same)
        => CompilationTestHelper.AssertRecordsAtLines(
            matched + " / " + written,
            "func f<T, U, V>(o: Option<" + matched + ">)\n    T is U\n    match o\n        Option<" + written + ">.Some(_) => ()\n        .None => ()\npublic func main() => ()\n",
            same ? string.Empty : "InvalidPattern_Kd: Option<" + written + ">.Some(_) => ()");

    // SPEC 6.5.2 item 3, 8.2.3, 15.2.2: the same for an Origin: under `a outlives b` the meet `{a and b}` is b, the matched one; without the premise
    // it is another. Fail-before: InvalidPattern_Kd with the premise too.
    [Theory]
    [InlineData("    a outlives b\n", "")]
    [InlineData("", "InvalidPattern_Kd: Option<ref{a and b}/i32>.Some(let n) => return n@follow")]
    public void AWrittenCaseArgumentsOriginIsTheMatchedOne(string premise, string records)
        => CompilationTestHelper.AssertRecordsAtLines(
            premise,
            "func read(x: ref{origin a}/i32, o: Option<ref{origin b}/i32>) -> i32\n" + premise + "    match o@move\n        Option<ref{a and b}/i32>.Some(let n) => return n@follow\n        .None => return x@follow\npublic func main() => ()\n",
            records);

    // SPEC 6.5.2 item 3, 14.8.1, 15.4.2 (PLAN G4095): the omitted Origin is the matched Type's wherever the match stands and whatever Origin that is, an enclosing
    // Container's argument's included, beside a written one, which stays what it says; the payload keeps it. Fail-before: MissingOriginBinding_Kd and
    // InvalidPattern_Kd at each Pattern (InvalidPattern_Kd alone in the initializer).
    [Theory]
    [InlineData("half", "    let side: Side<ref{a}/i32, ref{b}/i32> = .Left(x)\n    match side@move\n        Side<ref{a}/i32, ref/i32>.Left(let n) => return n\n        _ => return x\n", "")]
    [InlineData("half-other", "    let side: Side<ref{a}/i32, ref{b}/i32> = .Left(x)\n    match side@move\n        Side<ref{b}/i32, ref/i32>.Left(let n) => return n\n        _ => return x\n", "InvalidPattern_Kd: Side<ref{b}/i32, ref/i32>.Left(let n) => return n")]
    [InlineData("kept", "    let side: Side<ref{b}/i32, i32> = .Left(y)\n    match side@move\n        Side<ref/i32, i32>.Left(let n) => return n\n        _ => return x\n", "UnprovenOriginRelation_Kd: Side<ref/i32, i32>.Left(let n) => return n")]
    [InlineData("outer", "    let event: Bus<ref{a}/i32>.Event = .Heard(x)\n    match event@move\n        Bus<ref/i32>.Event.Heard(let n) => return n\n        _ => return x\n", "")]
    [InlineData("outer-other", "    let event: Bus<ref{a}/i32>.Event = .Heard(x)\n    match event@move\n        Bus<ref/i64>.Event.Heard(_) => return x\n        _ => return x\n", "InvalidPattern_Kd: Bus<ref/i64>.Event.Heard(_) => return x")]
    [InlineData("inferred", "    var found = Option.Some(x)\n    match found@move\n        Option<ref/i32>.Some(let n) => return n\n        .None => return x\n", "")]
    [InlineData("initializer", "    let kept = match Option.Some(x)\n        Option<ref/i32>.Some(let n) => n\n        .None => x\n    return kept\n", "")]
    [InlineData("owned", "    let lasting: Option<Keep<ref{static}/i32>> = .None\n    match lasting@move\n        Option<Keep<ref/i32>>.Some(let v) => return v.item\n        .None => return x\n", "")]
    [InlineData("related", "    let pair: Option<Near{long: a, short: a}> = .None\n    match pair@move\n        Option<Near{short: a}>.Some(let v) => return v.far\n        .None => return x\n", "")]
    public void AnOmittedCaseArgumentsOriginIsTheMatchedOne(string form, string body, string records)
        => CompilationTestHelper.AssertRecordsAtLines(
            form,
            Matched + body + "public func main() => ()\n",
            records);

    // A payload's form, run.
    [Fact]
    public void APayloadsFormIsMatchedAtRunTime()
    {
        const string Source = Payload + "struct It\n    Self is HasItem\n    associate HasItem.Item is (i32, bool)\n" +
            "func use<T>(x: En<T>) -> i32\n    T is HasItem\n    T.(HasItem).Item is (i32, bool)\n    match x\n        .A((let a, true)) => return a@follow\n        _ => return 0\n" +
            "func mk<T>(x: (i32, bool)) -> En<T>\n    T is HasItem\n    T.(HasItem).Item is (i32, bool)\n    return .A(x@move)\n" +
            "let e = mk<It>((7, true))\nlet f = mk<It>((8, false))\nConsole.writeLine(\"\\(use<It>(e@move)) \\(use<It>(f@move))\")\n";
        ScalarEmissionTest.EmitFixture("PatternPayloadPremise", Source, "7 0\n");
    }

    // SPEC 15.6.1, 15.6.4 (PLAN G2644): a reference taken out of such a payload keeps the Loan of what it was made from: what a requirement
    // returns and what the function itself put there. Fail-before: InternalInvariant_Kd at the match, which hid the conflicts.
    [Theory]
    [InlineData("returned-i", Returned + ReturnedWrite + ReturnedRead + ReturnedRun, "ComparisonLoanConflict_Kd: values@follow = [77, 78]")]
    [InlineData("stored-i", Stored + "    b@follow = 5\n    s = k@follow\n    return s\npublic func main() => ()\n", "ComparisonLoanConflict_Kd: b@follow = 5")]
    [InlineData("stored-v", Stored + "    s = k@follow\n    b@follow = 5\n    return s\npublic func main() => ()\n", "")]
    public void APayloadsFormKeepsItsLoan(string form, string program, string records) => CompilationTestHelper.AssertRecordsAtLines(form, program, records);

    // The valid counterpart of "returned-i", run: the array's element is read before it is written.
    [Fact]
    public void APayloadsLoanIsReadAtRunTime() => ScalarEmissionTest.EmitFixture("PatternPayloadLoan", Returned + ReturnedRead + ReturnedWrite + ReturnedRun, "5\n");

    // SPEC 8.2.3 (PLAN G2644): a static's Place has the form of its Type in the body that names it (MirBuilder.StaticRoot): an element of a static of a
    // generic Type's group is read under a premise as where the form is written. Fail-before: InternalInvariant_Kd at each element read under a premise.
    [Theory]
    [InlineData("tuple", "    X is (i32, bool)\n", "X", "(3, true)", "hold.0")]
    [InlineData("array", "    X is [2 of i32]\n", "X", "[3, 4]", "hold[0]")]
    [InlineData("written", "", "(i32, bool)", "(3, true)", "hold.0")]
    public void AGroupsStaticIsReadInTheFormItsPremiseGives(string form, string premise, string type, string value, string read)
        => CompilationTestHelper.AssertRecordsAtLines(form, $"struct D<X>\n{premise}    public init() => ()\n    public group G\n        public let hold: {type} = {value}\n        public func get() -> i32 => {read}\npublic func main() => ()\n", string.Empty);

    // SPEC 8.2.3, 8.14, 15.6 (PLAN G3375): a payload of an open Semantics is read in the form that a premise on its Type gives it, and a borrow stored beside
    // it keeps its Loan. Fail-before: InternalInvariant_Kd at each pattern.
    [Theory]
    [InlineData("written-v", Slot + "    T is ref{a}/i32\n" + SlotMatch, "")]
    [InlineData("open-v", Slot + "    T is ref{a}/V\n" + SlotMatch, "")]
    [InlineData("loan-i", Slot + "    T is ref{a}/i32\n    var n: i32 = 1\n    match Slot<s/T>.Both(v@move, n@ref)\n        .Both(let p, let r)\n            n = 5\n            return r@follow\n", "ComparisonLoanConflict_Kd: n = 5")]
    public void AnOpenSemanticsPayloadIsMatchedInTheFormItsPremiseGives(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + "public func main() => ()\n", records);

    // Such a payload's form, run.
    [Fact]
    public void AnOpenSemanticsPayloadIsMatchedAtRunTime()
        => ScalarEmissionTest.EmitFixture(
            "PatternPayloadOpenSemantics",
            Slot.Replace("<s/T, V>", "<s/T>", StringComparison.Ordinal) + "    T is ref{a}/i32\n" + SlotMatch + "public func main()\n    let n: i32 = 7\n    let m = n@ref\n    Console.writeLine(\"\\(f(m@ref, m))\")\n",
            "7\n");

    // SPEC 14.8.4, 15.3.6, 23.1.2 (PLAN G4231): a match over a Type whose clause is proven only once the regions of the body have closed needs every arm, as one over a
    // Type proven before does. The Origin that a written Type omits is the local's own region (15.4.4), so `written` and `written part` wait too. Fail-before: no record at any row, and the match read the payload of a Case that
    // the value has not; at the two written ones the Type was refused, with all its arms too.
    [Theory]
    [InlineData("inferred", WaitingSlot + "    match v\n        .Full(let y) => return y@follow\n<arm>", "        .Empty => return 0\n", "match v")]
    [InlineData("value", WaitingSlot + "    return match v\n        .Full(let y) => y@follow\n<arm>", "        .Empty => 0\n", "return match v")]
    [InlineData("moved", WaitingSlot + "    match v@move\n        let w if e@follow > 9 => return 1\n<arm>", "        let w => return 0\n", "match v@move")]
    [InlineData("option", "    var v = Option.Some(Slot<P>.Full(e))\n    v = .None\n    match v@ref\n        .Some(let s) => return 1\n<arm>", "        .None => return 0\n", "match v@ref")]
    [InlineData("nested", WaitingSlot + "    var o = Option.Some(Slot<P>.Full(e))\n    o = .Some(v@move)\n    match o@ref\n        .None => return 0\n        .Some(let s) => match s\n            .Full(let y) => return y@follow@follow\n<arm>", "            .Empty => return 1\n", ".Some(let s) => match s")]
    [InlineData("part", "    var d = Desk<P>.init(Slot<P>.Full(e))\n    d.slot = .Empty\n    match d.slot\n        .Full(let y) => return y@follow\n<arm>", "        .Empty => return 0\n", "match d.slot")]
    [InlineData("element", "    var row = [Slot<P>.Full(e)]\n    row[0] = .Empty\n    match row[0]\n        .Full(let y) => return y@follow\n<arm>", "        .Empty => return 0\n", "match row[0]")]
    [InlineData("choice", WaitingSlot + "    var u = Slot<P>.Full(e)\n    let w = if e@follow > 9 => u@move else => v@move\n    match w\n        .Full(let y) => return y@follow\n<arm>", "        .Empty => return 0\n", "match w")]
    [InlineData("closure", WaitingSlot + "    let f = func [v@ref] () -> i32\n        match v\n            .Full(let y) => return y@follow@follow\n<arm>    return f()\n", "            .Empty => return 0\n", "match v")]
    [InlineData("let", "    let v = Slot<P>.Full(e)\n    match v\n        .Full(let y) => return y@follow\n<arm>", "        .Empty => return 0\n", "match v")]
    [InlineData("owned", "    var v: Keep<ref/i32> = .Full(e)\n    v = .Empty\n    match v\n        .Full(let y) => return y@follow\n<arm>", "        .Empty => return 0\n", "match v")]
    [InlineData("written", "    var v: Slot<P> = .Full(e)\n    v = .Empty\n    match v\n        .Full(let y) => return y@follow\n<arm>", "        .Empty => return 0\n", "match v")]
    [InlineData("written part", "    var v: Option<Slot<P>> = .None\n    if e@follow > 9 => v = .Some(Slot<P>.Full(e))\n    match v@ref\n        .Some(let s) => return 1\n<arm>", "        .None => return 0\n", "match v@ref")]
    public void AMatchOverAWaitingTypeIsAskedForEveryArm(string form, string body, string arm, string match)
    {
        var program = Waiting + WaitingHead + body + "public func main() => ()\n";
        CompilationTestHelper.AssertRecordsAtLines(form, program.Replace("<arm>", arm, StringComparison.Ordinal), string.Empty);
        CompilationTestHelper.AssertRecordsAtLines(form + " without its last arm", program.Replace("<arm>", string.Empty, StringComparison.Ordinal), "NonExhaustiveMatch_Kd: " + match);
    }

    // SPEC 23.1.2: where the clause fails at last, the Type's record and the match's are two failures.
    [Fact]
    public void AMatchOverATypeThatFailsAtLastIsAskedForEveryArm()
        => CompilationTestHelper.AssertRecordsAtLines(
            "late",
            Waiting + WaitingHead + "    var v = Slot<P>.Full(e)\n    v = .Full(near)\n    match v\n        .Full(let y) => return y@follow\npublic func main() => ()\n",
            "UnprovenConstraint_Kd: var v = Slot<P>.Full(e) | NonExhaustiveMatch_Kd: match v");

    // Each arm of such a match, run, a whole-Subject binding's too.
    [Fact]
    public void AMatchOverAWaitingTypeRuns()
    {
        const string Source = Waiting + "struct Tag {origin c}\n    Self is Show\n    public let n: ref{c}/i32\n    public init(n: ref{c}/i32) => self.n = n\n    public func show(self: ref/Self) -> i32 => self.n@follow\nstruct Word\n    Self is Kind\n    associate Part{origin s} is Tag{s}\n" + WaitingHead +
            "    var v = Slot<P>.Full(e)\n    if e@follow > 9 => v = .Empty\n    match v@move\n        let w => match w@ref\n            .Full(let y) => return y@follow@follow\n            .Empty => return 0\n" +
            "group Store\n    public let small: i32 = 7\n    public let large: i32 = 10\npublic func main() => Console.writeLine(\"\\(read<Word>(Store.small@ref, Store.small@ref)) \\(read<Word>(Store.large@ref, Store.small@ref))\")\n";
        ScalarEmissionTest.EmitFixture("PatternWaitingType", Source, "7 0\n");
    }

    [Theory]
    [InlineData("Box<string>", "_")]
    [InlineData("raw/Box<string>", "_")]
    [InlineData("Option<Box<string>>", ".Some(_)\n    .None")]
    [InlineData("Option<Box<string>>", ".Some(_)")]
    [InlineData("Box<string>", "_\n    _")]
    [InlineData("Box<string>", "let item")]
    public void InvalidSubjectTypesCannotPublishCoverage(string type, string pattern)
    {
        var c = MinimalEmissionTest.Analyze("struct Box<T>\n    T is i32\nfunc f(value: " + type + ") => match value\n    " + pattern.Replace("\n", " => ()\n", StringComparison.Ordinal) + " => ()");
        Assert.Empty(TestDiagnostics.Of(c, "Hello.kimi"));
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Equal(MatchCoverageState.Invalid, Plan(c).Coverage.State);
        Assert.Empty(c.Binding.PatternWarnings);
        Assert.DoesNotContain(c.Binding.Issues, x => x.Node.FailureOf() == BindingRequirement.NonExhaustiveMatch);
        Assert.False(c.Bind().IsComplete);
        Assert.Equal(MatchCoverageState.Invalid, Plan(c).Coverage.State);
        var restored = CompilationTestHelper.Reload(c);
        Assert.False(restored.Bind().IsComplete);
        Assert.Equal(MatchCoverageState.Invalid, Plan(restored).Coverage.State);
    }

    [Fact]
    public void InvalidEnumContextCannotPublishWildcardCoverage()
    {
        var c = MinimalEmissionTest.Analyze("#Unknown\ngroup Invalid\n    public enum E\n        A\nfunc f(value: Invalid.E) => match value\n    _ => ()");
        Assert.Empty(TestDiagnostics.Of(c, "Hello.kimi"));
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Equal(MatchCoverageState.Invalid, Plan(c).Coverage.State);
    }

    [Theory]
    [InlineData("Box<i32>", "_")]
    [InlineData("raw/Box<i32>", "_")]
    [InlineData("Option<Box<i32>>", ".Some(_)\n    .None")]
    public void ValidSubjectTypesRetainCoverage(string type, string pattern)
    {
        // A structural pattern decomposes an owned Non-Copy subject only under `match value@move` (SPEC 15.1.6).
        var c = MinimalEmissionTest.Analyze("struct Box<T>\n    T is i32\nfunc f(value: " + type + ") => match value@move\n    " + pattern.Replace("\n", " => ()\n", StringComparison.Ordinal) + " => ()");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.Equal(MatchCoverageState.Exhaustive, Plan(c).Coverage.State);
        var restored = CompilationTestHelper.Reload(c);
        Assert.True(restored.Bind().IsComplete);
        Assert.Equal(MatchCoverageState.Exhaustive, Plan(restored).Coverage.State);
    }

    [Fact]
    public void DependentSubjectUsesDefinitionEvidence()
    {
        var c = MinimalEmissionTest.Analyze("struct Box<T>\n    T is i32\nfunc f<U>(value: Box<U>)\n    U is i32\n    match value\n        _ => ()");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    [Fact]
    public void RemovingInvalidOwnerRestoresRetainedPlan()
    {
        var c = MinimalEmissionTest.Analyze("group Types\n    public enum E\n        A\nfunc f(value: Types.E) => match value\n    _ => ()");
        Assert.True(c.Binding.Result.IsComplete);
        var plan = Plan(c);
        c.Kotonoha.AddSource(new SourceDocument("marker.kimi", "#Unknown\ngroup Types"));
        Assert.False(c.Bind().IsComplete);
        Assert.Same(plan, Plan(c));
        Assert.Equal(MatchCoverageState.Invalid, plan.Coverage.State);
        var owner = c.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "Types");
        Assert.True(owner.RemoveAttribute(Assert.IsType<AttributeKoto>(owner.AttributeChain)));
        Assert.True(c.Bind().IsComplete);
        Assert.Same(plan, Plan(c));
        Assert.Equal(MatchCoverageState.Exhaustive, plan.Coverage.State);
    }

    [Fact]
    public void LateEnumApiFailureInvalidatesEarlierCoverage()
    {
        var c = MinimalEmissionTest.Analyze("contract Hidden\npublic struct Source\n    Self is Hidden\npublic enum E<T>\n    T is Hidden\n    A\nfunc f(value: E<Source>) => match value\n    _ => ()");
        Assert.Empty(TestDiagnostics.Of(c, "Hello.kimi"));
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Node.FailureOf() == BindingRequirement.Access);
        Assert.Equal(MatchCoverageState.Invalid, Plan(c).Coverage.State);

        // A Pattern whose Type fails the late recheck keeps its kind and its test (this Wildcard tests nothing), so its match is built
        // with its coverage Invalid, no longer an Opaque (DECISIONS R4-M179 as D-1163 amends it).
        var program = c.BuildMir();
        Assert.Empty(program.Findings);
        var body = program.Bodies.ToArray().Single(static x => x.Key is { Kind: MirBodyKind.Fn } && x.Key.Decl?.Name == "f");
        Assert.DoesNotContain(body.Statements.ToArray(), static x => x is { Kind: MirStatementKind.Assign, Rvalue.Kind: MirRvalueKind.Opaque });
    }

    // SPEC 9.4.4, 15.1.6, 23.1.2 (PLAN G1321, the Middle's C-551 K1): public Wrap's and E's requirement `T is Hidden` expose the
    // non-public contract Hidden (their own records); E<Source> passes BindMatch's judgment and the late recheck refutes it at the root
    // only, so `.A(let x)` keeps its kind and x, an owned part of the `@move` Subject below the root, is acquired without a proof:
    // Moved (before: the per-position recheck refuted x's own Type Wrap<Source> and left x unacquired). The plan is built.
    [Fact]
    public void ALateRefutedRootAcquiresItsBindingsBelow()
    {
        var c = MinimalEmissionTest.Analyze("contract Hidden\npublic struct Source\n    Self is Hidden\npublic struct Wrap<T>\n    T is Hidden\npublic enum E<T>\n    T is Hidden\n    A(Wrap<T>)\n    B\nfunc f(value: E<Source>) => match value@move\n    .A(let x) => ()\n    .B => ()");
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Node.FailureOf() == BindingRequirement.Access);
        var plan = Plan(c);
        Assert.Equal(MatchCoverageState.Invalid, plan.Coverage.State);
        Assert.Equal(BoundPatternKind.Case, plan.Positions[0].Kind);
        var binding = Assert.Single(plan.Positions, static x => x.Kind == BoundPatternKind.Binding);
        Assert.Equal(0, binding.Parent);
        Assert.Equal(PatternAcquisition.Move, binding.Acquisition);
        Assert.Empty(c.BuildMir().Findings);
    }

    [Fact]
    public void UnrelatedInvalidContextPreservesValidPattern()
    {
        var c = MinimalEmissionTest.Analyze("#Unknown\ngroup Invalid\nfunc f(value: bool) => match value\n    _ => ()");
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Equal(MatchCoverageState.Exhaustive, Plan(c).Coverage.State);
    }

    // SPEC 8.6.3, 23.1.2 (PLAN G1278, G1321), 8.3, 17.3: a match never judges its Subject Type's formation: the Subject carries that
    // Type, judged at its formation site (the written `Box<string>`, 3:18), and the plan reads the verdict with no record (Q13: the root's
    // restating record at 5:9 is gone); every arm binds, so a body's own failure (`b.nope`, 12.5.1) is reported. An unproven one (8.3.3)
    // is the coverage's prerequisite as a refuted one is (PLAN G2104): its arms and guards bind, and no arm rests on it (dev: Unsupported_Kd
    // at each arm body and guard, and their own records lost). Each published error as Code@line:column. Controls: a valid Subject Type
    // keeps the `try`'s 17.3 record, and its `@move` twin is valid.
    [Theory]
    [InlineData("func f(o: Option<Box<string>>) -> i32\n    return match o\n        .Some(_) => 1\n        .None => 0", "UnsatisfiedConstraint_Kd@3:18")]
    [InlineData("func f(o: Option<Box<string>>) -> i32\n    return match o\n        .Some(let b) => b.nope\n        .None => 0", "UnsatisfiedConstraint_Kd@3:18 | UnresolvedBinding_Kd@5:25")]
    [InlineData("func f<U>(o: Option<Box<U>>) -> i32\n    return match o\n        .Some(_) => 1\n        .None => 0", "UnprovenConstraint_Kd@3:21")]
    [InlineData("func f<U>(o: Option<Box<U>>) -> i32\n    return match o\n        .Some(let b) => b.nope\n        .None => 0", "UnprovenConstraint_Kd@3:21 | UnresolvedBinding_Kd@5:25")]
    [InlineData("func f<U>(o: Option<Box<U>>) -> i32\n    return match o\n        _ if nope => 1\n        _ => 0", "UnprovenConstraint_Kd@3:21 | UnresolvedBinding_Kd@5:14")]
    [InlineData("func f(o: Option<Box<i32>>) -> Option<i32>\n    let b = try o\n    return .Some(1)", "TransferRequired_Kd@4:17")]
    [InlineData("func f(o: Option<Box<i32>>) -> Option<i32>\n    let b = try o@move\n    return .Some(1)", "")]
    public void ASubjectTypeIsJudgedOnlyAtItsFormationSite(string function, string expected)
    {
        var source = "struct Box<T>\n    T is i32\n" + function + "\n\npublic func main()\n    Console.writeLine(\"x\")";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.Equal(expected.Length == 0, c.Binding.Result.IsComplete);
        c.Binding.ReportDiagnostics();
        Assert.Equal(expected, TestDiagnostics.ErrorSites(c, source));
    }

    // SPEC 8.3.3, 14.8.4, 23.1.2 (PLAN G2104): an unproven Subject Type (`T is i32` at `Box<U>`) leaves the coverage Invalid and the plan
    // built, as a refuted one does: the root-level `item` stays unacquired (CompletePatternAcquisitions), and MIR builds the match with
    // no finding and no broken contract (dev: the plan was Pending, the arm unbound).
    [Fact]
    public void AnUnprovenSubjectTypeIsOnlyTheCoveragesPrerequisite()
    {
        var c = MinimalEmissionTest.Analyze("struct Box<T>\n    T is i32\nfunc f<U>(value: Box<U>) => match value\n    let item => ()");
        Assert.False(c.Binding.Result.IsComplete);
        var plan = Plan(c);
        Assert.Equal(MatchCoverageState.Invalid, plan.Coverage.State);
        Assert.Equal(PatternAcquisition.None, Assert.Single(plan.Positions, static x => x.Kind == BoundPatternKind.Binding).Acquisition);
        var program = c.BuildMir();
        Assert.Empty(program.Findings);
        Assert.DoesNotContain(program.Records(MirRecordClass.Construction), static x => x.Code == DiagnosticCode.InternalInvariant_Kd);
    }

    // The same rule at a `try`, whose two synthesized arms share its span: a `try` over a failed operand Type records nothing of its
    // Subject Type, whose failure is recorded at its formation site, so its site holds no two equal records and no internal fault
    // (before G1321: two equal records at one site, CheckFaulted_Kd). Each row asserts that and the records its SPEC labels give that this rule keeps
    // (`required`); it pins no exact list. Labels (SPEC 17.3, 23.1.2): gtrymin is invalid by one independent failure, its written
    // Constraint's subject `I.Iterator.Item` (3:5: I declares no member Iterator; 8.5.2 spells the projection `I.(Iterator).Item`); its
    // operand, a call's temporary, is transferred and its return target `Option<i64>` takes `.None`, so the `try` (6:18) and its operand
    // (6:22) read only that failed Constraint and rest on it. gtryinv and gtryres are invalid by `Box<string>` where the parameter Type is
    // written (3:18, 8.3) and by the bare non-Copy Place operand moved without `@move` (4:17, 17.3); gtryres's return target
    // `Result<i32, i32>` takes `.Err(error)`, error `i32` fitting `i32`, so it holds. The `try` and its synthesized nodes carry the
    // Subject Type and are not failed by it (PLAN G1278: G1321-C's restating 4:13 is gone, Q13), so the operand's 17.3 record is reported.
    // PLAN G1356 (B's ruling 7): gtrymin's `try` as the operand of each other single-requirement operator decision (the integer row,
    // Negatable's `-`, a shift count, a non-composite comparison) keeps 3:5 and builds, whether its operation's record rests or stays.
    [Theory]
    [InlineData("func drain<I>(iterator: uniq/I) -> Option<i64>\n    I is Iterator\n    I.Iterator.Item is i64\n    var total: i64 = 0\n    loop\n        total += try iterator.next()\n        if total > 10\n            exit\n    return .Some(total)", "UnresolvedBinding_Kd@3:5")]
    [InlineData("func drain<I>(iterator: uniq/I) -> Option<i64>\n    I is Iterator\n    I.Iterator.Item is i64\n    _ = (try iterator.next()) % 2\n    return .None", "UnresolvedBinding_Kd@3:5")]
    [InlineData("func drain<I>(iterator: uniq/I) -> Option<i64>\n    I is Iterator\n    I.Iterator.Item is i64\n    _ = -(try iterator.next())\n    return .None", "UnresolvedBinding_Kd@3:5")]
    [InlineData("func drain<I>(iterator: uniq/I) -> Option<i64>\n    I is Iterator\n    I.Iterator.Item is i64\n    var total: i64 = 0\n    loop\n        total <<= try iterator.next()\n        if total > 10\n            exit\n    return .Some(total)", "UnresolvedBinding_Kd@3:5")]
    [InlineData("func drain<I>(iterator: uniq/I) -> Option<i64>\n    I is Iterator\n    I.Iterator.Item is i64\n    _ = (try iterator.next()) < 1\n    return .None", "UnresolvedBinding_Kd@3:5")]
    [InlineData("struct Box<T>\n    T is i32\nfunc f(o: Option<Box<string>>) -> Option<i32>\n    let b = try o\n    return .Some(1)", "UnsatisfiedConstraint_Kd@3:18 | TransferRequired_Kd@4:17")]
    [InlineData("struct Box<T>\n    T is i32\nfunc f(o: Result<Box<string>, i32>) -> Result<i32, i32>\n    let b = try o\n    return .Ok(1)", "UnsatisfiedConstraint_Kd@3:18 | TransferRequired_Kd@4:17")]
    public void ATryOverAFailedOperandTypeRecordsOncePerSite(string function, string required)
    {
        var source = function + "\n\npublic func main()\n    Console.writeLine(\"x\")";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete);
        c.Binding.ReportDiagnostics();
        var errors = TestDiagnostics.ErrorSites(c, source).Split(" | ");
        Assert.Equal(errors.Length, errors.Distinct().Count());
        Assert.DoesNotContain(errors, static x => x.StartsWith("CheckFaulted_Kd", StringComparison.Ordinal) || x.StartsWith("InternalInvariant_Kd", StringComparison.Ordinal));
        Assert.Empty(required.Split(" | ").Except(errors));

        // MIR is built for these programs (the fault ended the check before it): the builder meets no broken contract (C-551 K2).
        var program = c.BuildMir();
        Assert.Empty(program.Findings);
        Assert.DoesNotContain(program.Records(MirRecordClass.Construction), static x => x.Code == DiagnosticCode.InternalInvariant_Kd);
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmPatternFormationChecksAllocateNothing()
    {
        var c = MinimalEmissionTest.Analyze("struct Box<T>\n    T is i32\nfunc f(value: Option<Box<i32>>) => match value@move\n    .Some(_) => ()\n    .None => ()");
        Assert.True(c.Bind().IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            if (!c.Bind().IsComplete)
            {
                throw new InvalidOperationException("Pattern formation failed.");
            }
        }));
    }

    private static PatternPlan Plan(Compilation c)
    {
        var function = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(x => x.Name == "f");
        var match = Assert.IsType<MatchKoto>(function.ExpressionBody);
        Assert.True(c.Binding.TryGetMatch(match, out var plan));
        return Assert.IsType<PatternPlan>(plan);
    }
}
