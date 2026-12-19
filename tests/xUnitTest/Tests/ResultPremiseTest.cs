// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Diagnostics;
using Kimi.Lsp;
using Xunit;

namespace XunitTest;

// SPEC 15.3.7, 15.6.1, 15.6.5: a signature's result-Type well-formedness is a premise of its definition and an obligation at each use.
// A call solves its fresh Origins under the premise, so a result over body-local borrows is bounded by every Origin it holds; where an
// argument pins an Origin so that no solution satisfies it, the substituted result's relation is a wellFormed record at the call.
public partial class ResultPremiseTest
{
    private const string Main = "public func main() => ()\n";

    private const string Holder = "struct Holder {a}\n    public let item: ref/i32 during a\n\n    public init(item: ref/i32 during a) => self.item = item\n\n";

    // The SPEC 15.6.5 example: q outlives p is the result's well-formedness, so only the clause for the returned value is written.
    private const string PickRelated = "func pickRelated(p: ref/Holder, q: ref/i32) -> ref/(ref/i32 during q) during p\n    origin p.a outlives q\n    return p.item@ref\n\n";

    private const string Leak = "func leak(p: ref/Holder, q: ref/i32) -> (ref/(ref/i32 during q) during p, ref/i32 during p)\n    origin p.a outlives q\n    return (p.item@ref, q)\n\n";

    private const string PickInto = "func pickInto(p: ref/Holder, q: ref/i32, keep: uniq/(ref/i32 during p)) -> ref/(ref/i32 during q) during p\n    origin p.a outlives q\n    return p.item@ref\n\n";

    private const string Pinned = "func caller(h: ref/Holder during s, x: ref/i32, keep: uniq/(ref/i32 during s)) -> i32\n    origin h.a outlives x\n    let r = pickInto(p: h, q: x, keep: keep)\n    return r@follow@follow\n";

    // The body returns q at `during p` under the premise q outlives p; every use of the Function Item must prove it.
    private const string LeakItem = "func leak(p: ref/i32, q: ref/i32) -> (Option<ref/(ref/i32 during q) during p>, ref/i32 during p)\n    return (.None, q)\n\n";

    private const string LeakEscape = "func escape(x: ref/i32) -> ref/i32 during x\n    let local: i32 = 99\n    let fr = leak\n    let pair = fr(x, local@ref)\n    return pair.1\n";

    private const string Pin = "func pin(p: ref/i32) -> ref/i32 during static\n    origin p outlives static\n    return p\n\n";

    // Every Item use path that is valid under the premise or the clause: value calls through the Item and a reference to it, both
    // conversions to a common Function Type, and a Callable argument. The top-level result part keeps the Loan on `other`.
    private const string ItemUses = LeakItem +
        "func leakWritten(p: ref/i32, q: ref/i32) -> (Option<ref/(ref/i32 during q) during p>, ref/i32 during p)\n    origin q outlives p\n    return (.None, q)\n\n" +
        "func apply<F>(f: ref/F, x: ref/i32, y: ref/i32) -> i32\n    F is Callable<(ref/i32, ref/i32) -> (Option<ref/(ref/i32)>, ref/i32)>\n    return f(x, y).1@follow\n\n" +
        "func run(x: ref/i32) -> i32\n    let local: i32 = 5\n    let fr = leak\n    let g = fr@ref\n    let written = leakWritten\n" +
        "    let erased: (ref/i32, ref/i32) -> (Option<ref/(ref/i32)>, ref/i32) = fr\n    let referenced: (ref/i32, ref/i32) -> (Option<ref/(ref/i32)>, ref/i32) = leak\n" +
        "    return fr(x, local@ref).1@follow + g(x, local@ref).1@follow + written(x, local@ref).1@follow + erased(x, local@ref).1@follow + referenced(x, local@ref).1@follow + apply(leak@ref, x, local@ref)\n\n" +
        "let a: i32 = 7\nvar other: i32 = 3\nlet top = leak\nlet pair = top(a@ref, other@ref)\nlet second = pair.1\n" +
        "require second@follow == 3 else => $abort(\"second\")\nConsole.writeLine(\"\\(run(a@ref)) \\(second@follow)\")\n";

    // A result whose borrow layer stores a Function Type: the per-call input of `(ref/i32) -> ref/i32` is bound by that Type.
    private const string ActionBox = "func ident(x: ref/i32) -> ref/i32\n    return x\n\nstruct Box\n    public let action: (ref/i32) -> ref/i32\n\n" +
        "    public init(action: (ref/i32) -> ref/i32) => self.action = action@move\n\nfunc pick(b: ref/Box) -> ref/((ref/i32) -> ref/i32) during b\n    return b.action@ref\n\n";

    // Generic Function Items called as values, whose entries return an Option or a struct over a borrow: without a condition, under the
    // result premise, under the written clause, and erased to a common Function Type.
    private const string GenericItems = "struct Pair<T>\n    public let first: T\n    public let second: Option<T>\n\n" +
        "    public init(first: T, second: Option<T>)\n        self.first = first@move\n        self.second = second@move\n\n" +
        "func pairOf<T>(p: ref/T, q: ref/T) -> Pair<ref/T during p>\n    return Pair<ref/T during p>.init(first: p, second: .Some(p))\n\n" +
        "func idg<T>(p: ref/T, q: ref/T) -> (Option<ref/T during p>, ref/T during p)\n    return (.None, p)\n\n" +
        "func leakg<T>(p: ref/T, q: ref/T) -> (Option<ref/(ref/T during q) during p>, ref/T during p)\n    return (.None, q)\n\n" +
        "func leakw<T>(p: ref/T, q: ref/T) -> (Option<ref/(ref/T during q) during p>, ref/T during p)\n    origin q outlives p\n    return (.None, q)\n\n" +
        "func run(x: ref/i32) -> i32\n    let local: i32 = 5\n    let plain = idg<i32>\n    let premise = leakg<i32>\n    let written = leakw<i32>\n" +
        "    let erased: (ref/i32, ref/i32) -> (Option<ref/(ref/i32)>, ref/i32) = premise\n    let make = pairOf<i32>\n    let made = make(x, local@ref)\n" +
        "    let extra = match made.second\n        .Some(let r) => r@follow\n        .None => 0\n" +
        "    return plain(x, local@ref).1@follow + premise(x, local@ref).1@follow + written(x, local@ref).1@follow + erased(x, local@ref).1@follow + made.first@follow + extra\n\n" +
        "let a: i32 = 7\nConsole.writeLine(\"\\(run(a@ref))\")\n";

    // A result Tuple whose Function Type part the premise skips, and a result that is a well-formed Function Type.
    private const string FunctionPart = "func twice(x: ref/i32) -> i32\n    return x@follow * 2\n\n" +
        "func both(p: ref/i32, q: ref/i32, f: (ref/i32) -> i32) -> (Option<ref/(ref/i32 during q) during p>, ref/i32 during p, (ref/i32) -> i32)\n    return (.None, q, f@move)\n\n" +
        "func g0(q: ref/i32) -> Option<ref/(ref/i32 during static) during static>\n    return .None\n\n" +
        "func get() -> (ref/i32) -> Option<ref/(ref/i32 during static) during static>\n    return g0\n\n" +
        "func run(x: ref/i32) -> i32\n    let local: i32 = 5\n    let triple = both(x, local@ref, twice)\n    let g = get()\n" +
        "    let none = match g(local@ref)\n        .Some(let r) => r@follow@follow\n        .None => 0\n    return triple.1@follow + triple.2(x) + none\n\n" +
        "let a: i32 = 7\nvar other: i32 = 3\nlet top = both(a@ref, other@ref, twice)\nlet second = top.1\n" +
        "require second@follow == 3 else => $abort(\"second\")\nConsole.writeLine(\"\\(run(a@ref)) \\(second@follow)\")\n";

    // A premise over the result-only signature Origin `s` bounds it at the call, as the written clause does.
    private const string ResultOnly = "func f(q: ref/i32) -> (Option<ref/(ref/i32 during q) during s>, ref/i32 during s)\n    return (.None, q)\n\n";

    // Meets at the longer end of relations that ownership analysis judges: a join, a Type occurrence, a part of a call result under
    // written clauses or under the result premise, and two premises or a meet argument at a call that pins the outer Origin.
    private const string JoinMeet = "func g(c: bool, a: ref/i32, b: ref/i32, x: ref/i32) -> i32\n    let t = if c => a else => b\n    let k: ref/i32 during x = t\n    return k@follow\n";

    private const string TypeMeet = "func g(a: ref/i32, b: ref/i32, x: ref/i32) -> i32\n    let k: Option<ref/(ref/i32 during (a and b)) during x> = .None\n    return 0\n";

    private const string ClauseCallee = "func f(p: ref/i32, q: ref/i32, r: ref/i32) -> (ref/i32 during q, i32)\n    origin p outlives q\n    origin r outlives q\n    return (q, 0)\n\n";

    private const string ClauseMeet = ClauseCallee + "func g(a: ref/i32, x: ref/i32, b: ref/i32) -> i32\n    let t = f(a, x, b)\n    let k: ref/i32 during x = t.0\n    return k@follow\n";

    private const string PremiseMeet = Holder +
        "func f(p: ref/Holder, q: ref/i32, r: ref/Holder) -> (Option<ref/(ref/i32 during p.a) during q>, Option<ref/(ref/i32 during r.a) during q>, ref/i32 during q)\n    return (.None, .None, p.item)\n\n" +
        "func g(x: ref/i32, h: ref/Holder, j: ref/Holder) -> i32\n    let t = f(h, x, j)\n    let k: ref/i32 during x = t.2\n    return k@follow\n";

    private const string TwoPremises = "func pk(p: ref/i32, q: ref/i32, r: ref/i32, keep: uniq/(ref/i32 during p)) -> (Option<ref/(ref/i32 during q) during p>, Option<ref/(ref/i32 during r) during p>)\n    return (.None, .None)\n\n" +
        "func caller(x: ref/i32, y: ref/i32, h: ref/i32 during s, keep: uniq/(ref/i32 during s)) -> i32\n    let r = pk(h, x, y, keep)\n    return 0\n";

    private const string MeetArgument = ClauseCallee + "func pk(p: ref/i32, q: ref/i32, keep: uniq/(ref/i32 during p)) -> Option<ref/(ref/i32 during q) during p>\n    return .None\n\n" +
        "func caller(a: ref/i32, x: ref/i32, b: ref/i32, h: ref/i32 during s, keep: uniq/(ref/i32 during s)) -> i32\n    let t = f(a, x, b)\n    let r = pk(h, t.0, keep)\n    return 0\n";

    // SPEC 15.3.4 (DECISIONS R4-M162): nested signatures whose result relates the enclosing Origins q and r, with and without the clause.
    private const string Nested = "func k(q: ref/i32, r: ref/i32, f: () -> Option<ref/(ref/i32 during q) during r>) -> ref/i32 during r\n";

    private const string NestedCaller = "func caller() -> i32\n    let long = 1\n    let lr = long@ref\n    var keep = lr\n    if true\n        let short = 2\n        let sq = short@ref\n" +
        "        keep = k(sq, lr, func [] () => Option.None)\n    return keep@follow\n\n";

    private const string NestedShort = "func caller(lr: ref/i32) -> ref/i32 during lr\n    let short = 2\n    let sq = short@ref\n    return k(sq, lr, func [] () => Option.None)\n\n";

    private const string NestedLong = "func caller() -> i32\n    let long = 1\n    let lq = long@ref\n    if true\n        let short = 2\n        let sr = short@ref\n" +
        "        let got = k(lq, sr, func [] () => Option.None)\n        let v = got@follow\n    return lq@follow\n\n";

    private const string Clause = "    origin q outlives r\n";

    private const string PairClause = "struct D {a, b}\n    origin a outlives b\n    public let x: ref/i32 during a\n    public let y: ref/i32 during b\n";

    private const string Stores = "func mk(p: ref/i32, q: ref/i32, slot: uniq/(ref/i32 during q)) -> Option<D{r}>\n    origin r.a == p\n    origin r.b == q\n    slot@follow = p\n    return .None\n";

    private const string Converted = "let f: (ref/i32 during e, ref/i32 during c, uniq/(ref/i32 during c)) -> Option<D> = mk";

    private const string Give = "contract K\n    associate Item\n    func give(self: ref/Self) -> Self.Item\n";

    private const string Slots = "struct S {a, b, d}\n    origin a outlives d\n    origin b outlives d\n";

    private const string SlotFields = "    public let x: ref/i32 during a\n    public let y: ref/i32 during b\n    public let z: ref/i32 during d\n";

    private const string GiveSelf = "contract K\n    func give(self: ref/Self) -> Option<D{t}>\n        origin t.a == self\n        origin t.b == self\n";

    private const string Gives = "    public func give(self: ref/Self) -> Option<D{r}>\n        origin r.a == a\n        origin r.b == b\n        return .None\n";

    private const string PairItem = "    associate K.Item is Option<D{r}>\n        origin r.a == a\n        origin r.b == b\n";

    private const string PairFields = "    public let x: ref/i32 during a\n    public let y: ref/i32 during b\n";

    private const string ClauseType = "struct T {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n\n    public init(x: ref/i32 during a) => self.x = x\n\n";

    // A Type whose argument must be Copy: `Box<Array<i32>>` fails a closed clause wherever it is written.
    private const string BoxType = "struct Box<T>\n    T is Copy\n    public let x: T\n\n    public init(x: T) => self.x = x\n\n";

    private const string ClauseResult = "func k(q: ref/i32, f: () -> Option<T during q>) -> i32\n    return 0\n\n";

    private const string SelfReturning = ClauseType + "struct R {a}\n    origin a outlives static\n    public let next: () -> Option<R during a>\n\n" +
        "    public init(next: () -> Option<R during a>) => self.next = next@move\n\nfunc walk(q: ref/i32, r: () -> Option<R during q>) -> i32\n    return 0\n\n";

    // lpfix: the per-call input fixed at `static`, which the outlives-outer direction needs; the named `mk` still converts.
    private const string FixedInput = "func use(g: (ref/i32 during static) -> (Option<ref/(ref/i32 during static) during static>, ref/i32 during static), s: ref/i32 during static) -> ref/i32 during static\n" +
        "    let pair = g(s)\n    return pair.1\n\nfunc mk(x: ref/i32) -> (Option<ref/(ref/i32 during x) during static>, ref/i32 during static) => (.None, x)\n\n" +
        "func caller(s: ref/i32 during static) -> ref/i32 during static\n    return use(mk, s)\n\n";

    // A result holding a Function Type that writes a fixed Origin, b, below a borrow layer during q: OwnedOrigins of the Function Type is
    // {b} (SPEC 15.2.3), so the result's well-formedness is b outlives q.
    private const string HeldFixed = "func mk(b: ref/i32, q: ref/i32) -> Option<ref/((ref/i32 during b) -> i32) during q>\n";

    // HeldFixed's control: the same well-formedness without a Function Type.
    private const string StoredFixed = "func mk(b: ref/i32, q: ref/i32) -> Option<ref/(ref/i32 during b) during q>\n";

    private const string Loan = nameof(DiagnosticCode.ComparisonLoanConflict_Kd) + "|";

    // leak_mk: mk stores b in the caller's array as `during q` on its result premise; leak_use calls it with a local borrow.
    private const string HeldLeak = "func mk(b: ref/i32, q: ref/i32, slot: uniq/Array<ref/i32 during q>) -> Option<ref/((ref/i32 during b) -> i32) during q>\n    slot@follow.append(b)\n    return .None\n\n";

    private const string StoredLeak = "func mk(b: ref/i32, q: ref/i32, slot: uniq/Array<ref/i32 during q>) -> Option<ref/(ref/i32 during b) during q>\n    slot@follow.append(b)\n    return .None\n\n";

    private const string LeakUse = "func use(x: ref/i32) -> i32\n    var arr: Array<ref/i32 during x> = []\n    arr.append(x)\n    if true\n        let local: i32 = 41\n" +
        "        let o: Option<ref/((ref/i32 during x) -> i32) during x> = mk(local@ref, x, arr@uniq)\n    let old: i32 = arr[1]@follow\n    return old\n\n";

    private const string StoredLeakUse = "func use(x: ref/i32) -> i32\n    var arr: Array<ref/i32 during x> = []\n    arr.append(x)\n    if true\n        let local: i32 = 41\n" +
        "        let o: Option<ref/(ref/i32 during x) during x> = mk(local@ref, x, arr@uniq)\n    let old: i32 = arr[1]@follow\n    return old\n\n";

    // ret_mk: mk returns b as `during q` on its result premise; ret_use calls it with a local borrow.
    private const string HeldPair = "func mk(b: ref/i32, q: ref/i32) -> (Option<ref/((ref/i32 during b) -> i32) during q>, ref/i32 during q)\n    return (.None, b)\n\n";

    private const string StoredPair = "func mk(b: ref/i32, q: ref/i32) -> (Option<ref/(ref/i32 during b) during q>, ref/i32 during q)\n    return (.None, b)\n\n";

    private const string PairUse = "func use(x: ref/i32) -> ref/i32 during x\n    let local: i32 = 41\n    let t = mk(local@ref, x)\n    return t.1\n\n";

    private const string Unproven = nameof(DiagnosticCode.UnprovenOriginRelation_Kd) + "|";

    private const string Constraint = nameof(DiagnosticCode.UnprovenConstraint_Kd) + "|";

    private const string Mismatch = nameof(DiagnosticCode.TypeMismatch_Kd) + "|";

    private const string Unsatisfied = nameof(DiagnosticCode.UnsatisfiedConstraint_Kd) + "|";

    // PairLayerRows' parts: a result whose pair layer stores q below `static` where s is ref, a body that needs x.s Owned with x.s's upper
    // bounds r (every case) and q (where s is ref), and a caller that keeps the call's result.
    private const string PairResult = "func f<s/T>(q: ref/i32) -> Option<s/(ref/i32 during q) during static>\n    s is owner or ref\n    return .None\n";

    private const string NeedsSlot = "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc need<T>(t: T) -> ()\n    T is Owned\n";

    private const string SlotBounds = "    s is owner or ref\n    origin r outlives static\n    var h: Option<D{x}> = .None\n    let k: Option<s/(ref/i32 during q) during x.s> = .None\n    let k2: Option<ref/(ref/i32 during r) during x.s> = .None\n    need(h@move)\n    return .None\n";

    private const string Keeps = PairResult + "func use1<T>(t: T) -> () => ()\n";

    private const string Required = "func impl<s/T>(a: ref/i32) -> Option<s/(ref/i32 during a) during static>\n    s is owner or ref\n    return .None\nfunc k<s2/U>(z: s2/U, p: ref/i32) -> i32\n    s2 is owner or ref\n";

    // SPEC 15.6.5: pickRelated is valid and runs; the call's result keeps the Loans of both borrows, so writing either referent while
    // it lives is a Loan conflict.
    [Fact]
    public void TheSpecExampleRunsAndKeepsBothLoans()
    {
        var source = Holder + PickRelated + "var value: i32 = 7\nlet h = Holder.init(item: value@ref)\nvar other: i32 = 3\nlet r = pickRelated(p: h@ref, q: other@ref)\n" +
            "require r@follow@follow == 7 else => $abort(\"r\")\nConsole.writeLine(\"\\(r@follow@follow)\")\n";
        ScalarEmissionTest.EmitFixture("ResultPremisePickRelated", source, "7\n");
        foreach (var write in new[] { "other = 4\n", "value = 8\n" })
        {
            var invalid = MinimalEmissionTest.Analyze(source.Replace("require r@follow@follow", write + "require r@follow@follow", StringComparison.Ordinal));
            Assert.True(invalid.Binding.Result.IsComplete, MinimalEmissionTest.Describe(invalid));
            Assert.Contains(invalid.Problems, static issue => issue.Code.IsLoanConflict());
        }
    }

    // SPEC 15.6.4: the body may return q at `during p` under the premise, so the call's outer Origin is solved as the meet with the
    // inner one; the Tuple part typed by it keeps the inner borrow's Loan after the Tuple is taken apart.
    [Fact]
    public void AResultPartOverTheOuterOriginKeepsTheInnerLoan()
    {
        var source = Holder + Leak + "let value: i32 = 7\nlet h = Holder.init(item: value@ref)\nvar other: i32 = 3\nlet pair = leak(p: h@ref, q: other@ref)\nlet second = pair.1\n" +
            "require second@follow == 3 else => $abort(\"second\")\nConsole.writeLine(\"\\(second@follow)\")\n";
        ScalarEmissionTest.EmitFixture("ResultPremiseLeakPart", source, "3\n");
        var invalid = MinimalEmissionTest.Analyze(source.Replace("require second@follow", "other = 5\nrequire second@follow", StringComparison.Ordinal));
        Assert.True(invalid.Binding.Result.IsComplete, MinimalEmissionTest.Describe(invalid));
        Assert.Contains(invalid.Problems, static issue => issue.Code.IsLoanConflict());

        // A fixed caller cannot pass that part off as bounded by the outer input alone: its return is the fit failure.
        var escape = Holder + Leak + "func escape(h: ref/Holder, x: ref/i32) -> ref/i32 during h\n    origin h.a outlives x\n    return leak(p: h, q: x).1\n" + Main;
        var error = Assert.Single(DiagnosticCorpus.Check(escape).Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "leak(p: h, q: x).1", "fit"), (error.Code, Text(escape, error.Span), error.Reason![3].Value));
        Assert.Equal("requires x outlives h, which is not proven", error.Label); // The failing operand of the meet (h and x and h.a).
    }

    // SPEC 15.3.7: a method's premise may name its container's slot; the call relates the receiver Type's argument instead. viaSlot's
    // result `ref/(ref/i32 during a) during q` can hold neither q's own value nor a borrow formed through q at its own layer, and the
    // storage behind its own shared layer is lent, not filled by the call, so it keeps q's Content and `other = 4` is valid (the owner's
    // 「SPEC 15.6.4 の読み (iii) と (β)」; DECISIONS R4-M154, design-r2 §9c).
    [Fact]
    public void AMethodPremiseUsesTheReceiverTypesSlots()
    {
        const string methods = "struct Holder {a}\n    public let item: ref/i32 during a\n\n    public init(item: ref/i32 during a) => self.item = item\n\n" +
            "    public func pickWith(self: ref/Self, q: ref/i32) -> ref/(ref/i32 during q) during self\n        origin a outlives q\n        return self.item@ref\n\n" +
            "    public func viaSlot(self: ref/Self, q: ref/i32) -> ref/(ref/i32 during a) during q\n        $abort(\"unused\")\n\n";
        var source = methods + "func run(flag: bool) -> ()\n    let value: i32 = 7\n    let h = Holder.init(item: value@ref)\n    var other: i32 = 3\n    let r = h.pickWith(other@ref)\n" +
            "    require r@follow@follow == 7 else => $abort(\"r\")\n    Console.writeLine(\"\\(r@follow@follow)\")\n    if flag\n        let z = h.viaSlot(other@ref)\n        Console.writeLine(\"\\(z@follow@follow)\")\nrun(false)\n";
        ScalarEmissionTest.EmitFixture("ResultPremiseMethod", source, "7\n");
        var written = MinimalEmissionTest.Analyze(source.Replace("        Console.writeLine(\"\\(z@follow@follow)\")", "        other = 4\n        Console.writeLine(\"\\(z@follow@follow)\")", StringComparison.Ordinal));
        Assert.True(written.Binding.Result.IsComplete, MinimalEmissionTest.Describe(written));
        MirTargetSide.Check(written);
    }

    // SPEC 15.3.7, 15.6.1: a fixed caller whose arguments leave the outer Origin free is valid, since the call's Origins satisfy the
    // premise; one whose argument pins it at an invariant position must prove the substituted relation, and an Unknown one is a
    // wellFormed record at the call. The premise stated by the caller proves it.
    [Fact]
    public void ACallProvesItsCalleesResultPremise()
    {
        Assert.True(DiagnosticCorpus.Check(Holder + PickRelated + "func caller(h: ref/Holder, x: ref/i32) -> i32\n    origin h.a outlives x\n    let r = pickRelated(p: h, q: x)\n    return r@follow@follow\n" + Main).Accepted);

        var source = Holder + PickInto + Pinned + Main;
        var output = DiagnosticCorpus.Check(source);
        var error = Assert.Single(output.Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.UnprovenOriginRelation_Kd), DiagnosticCategory.Proof), (error.Code, error.Category));
        Assert.Equal("pickInto(p: h, q: x, keep: keep)", Text(source, error.Span));
        Assert.Equal("requires x outlives s, which is not proven", error.Label);
        Assert.Equal(["outlives", "x", "s", "wellFormed"], error.Reason!.Select(static x => x.Value));
        Assert.Null(error.Related);

        // The console and the language server publish the same record at the call.
        var console = new DiagnosticContractTest.DiagnosticConsole();
        new Kimigayo(console).Render(new DiagnosticResult(output.Diagnostics, output.Sources), string.Empty);
        Assert.Contains("requires x outlives s, which is not proven", console.Text, StringComparison.Ordinal);
        var identity = SourceIdentity.FromPath(output.Sources[error.Source].Path);
        var published = Assert.Single(WorkspaceCheck.Place(output, [identity], identity, true)[identity]);
        Assert.Equal((error.Code, error.Display!.Range), (published.Code, published.Range));

        // An independent Loan conflict in the same body stays visible beside it.
        var independent = DiagnosticCorpus.Check(source.Replace("    let r = pickInto", "    var n: i32 = 1\n    let m = n@ref\n    n = 2\n    Console.writeLine(\"\\(m@follow)\")\n    let r = pickInto", StringComparison.Ordinal)).Diagnostics;
        Assert.Equal([nameof(DiagnosticCode.ComparisonLoanConflict_Kd), nameof(DiagnosticCode.UnprovenOriginRelation_Kd)], independent.Select(static x => x.Code));

        Assert.True(DiagnosticCorpus.Check(source.Replace("    origin h.a outlives x\n", "    origin h.a outlives x\n    origin x outlives s\n", StringComparison.Ordinal)).Accepted);
    }

    // SPEC 15.3.7 (PLAN G778): a recursive call's result premises are proven without the definition's own (DefinitionProves: without the rule Result), each
    // a request at the definition; each one the definition does not prove becomes an obligation of the call, which changes the Origin
    // state, so the next request rebuilds the definition's premise environment in place. Three nested layers give three such premises:
    // the call passing its inputs in order is valid, and its twin passing q for p needs q outlives p, which is unproven.
    [Theory]
    [InlineData("p, q, r", true)]
    [InlineData("q, p, r", false)]
    public void ARecursiveCallsResultPremisesRebuildItsEnvironment(string arguments, bool valid)
    {
        var output = DiagnosticCorpus.Check(
            "func leak(p: ref/i32, q: ref/i32, r: ref/i32, n: i32) -> (Option<ref/(ref/(ref/i32 during r) during q) during p>, ref/i32 during p)\n" +
            $"    if n == 0\n        return (.None, p)\n    return leak({arguments}, n - 1)\n" + Main);
        Assert.Equal(valid ? [] : [nameof(DiagnosticCode.UnprovenOriginRelation_Kd)], output.Diagnostics.Select(static x => x.Code).Distinct());
    }

    // SPEC 15.6.4 step 3, 15.3.7: a call through a Function Item, or through a reference to one, solves the named callee's fresh Origins
    // under its result premises and declared relations, as a direct call does. The valid uses run; a result part that would outlive the
    // local borrow is the fit record at the return, related at that borrow (these calls were accepted and read a dead stack slot).
    [Fact]
    public void AValueCallThroughAFunctionItemProvesTheCalleesConditions()
    {
        ScalarEmissionTest.EmitFixture("ResultPremiseItemUses", ItemUses, "30 3\n");
        var conflict = MinimalEmissionTest.Analyze(ItemUses.Replace("require second@follow", "other = 5\nrequire second@follow", StringComparison.Ordinal));
        Assert.True(conflict.Binding.Result.IsComplete, MinimalEmissionTest.Describe(conflict));
        Assert.Contains(conflict.Problems, static issue => issue.Code.IsLoanConflict());

        var direct = LeakItem + LeakEscape + Main;
        var throughReference = direct.Replace("    let pair = fr(x, local@ref)", "    let g = fr@ref\n    let pair = g(x, local@ref)", StringComparison.Ordinal);
        var written = direct.Replace("    return (.None, q)", "    origin q outlives p\n    return (.None, q)", StringComparison.Ordinal);
        foreach (var source in new[] { direct, throughReference, written })
        {
            // R7-O1 H: A5's one record at the value (H5's twin at the return statement went with Binding's record, R4-M108).
            AssertOneRecordAtTheValue(source);
            var errors = DiagnosticCorpus.Check(source).Diagnostics;
            var error = Assert.Single(errors, x => Text(source, x.Span) == "pair.1");
            Assert.Equal(["outlives", "local@ref", "x", "fit", "ref/i32 during x"], error.Reason!.Select(static x => x.Value));
            Assert.Equal([("borrow", "local@ref"), ("origin", "local@ref")], error.Related!.Select(x => (x.Role, Text(source, x.Span))));
        }

        // A premise over static is refuted at the call that pins it with a local borrow, as at a direct call. H3b F-b (R4's ruling: class 4,
        // counted by code under Q13): A5 also records the ComparisonLoanConflict_Kd at `local`, whose end the returned `pair.1` still
        // borrows (SPEC 15.6.5 rule W's letter; r4-notes h3b-round2.md).
        var pinned = "func f(q: ref/i32) -> (Option<ref/(ref/i32 during q) during static>, ref/i32 during static)\n    return (.None, q)\n\n" +
            "func g() -> ref/i32 during static\n    let local: i32 = 5\n    let fr = f\n    let pair = fr(local@ref)\n    return pair.1\n" + Main;
        var records = DiagnosticCorpus.Check(pinned).Diagnostics;
        Assert.Equal([nameof(DiagnosticCode.ComparisonLoanConflict_Kd), nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd)], records.Select(static x => x.Code));
        var loan = Assert.Single(records, static x => x.Code == nameof(DiagnosticCode.ComparisonLoanConflict_Kd));
        Assert.Equal("let local: i32 = 5", Text(pinned, loan.Span));
        // Its `loan` is A6's `Use`, the next use of g's result in transit: the delivery to the caller, which U-T1 sites at g's declaration
        // (DECISIONS R5-M50's amendment; R4's verdict on U-T2's witness, 2026-11-04; T-28 pinned `return pair.1` before U-T1). The
        // whole-declaration span is PLAN G311's open issue; this row moves when G311 narrows it.
        var declaration = pinned[pinned.IndexOf("g() ->", StringComparison.Ordinal)..(pinned.LastIndexOf("return pair.1", StringComparison.Ordinal) + "return pair.1".Length)];
        Assert.Equal(
            [("borrow", "local@ref", "borrow that created the loan"), ("loan", declaration, "later use of the value retaining the conflicting loan")],
            loan.Related!.Select(x => (x.Role, Text(pinned, x.Span), x.Label)));
        var call = Assert.Single(records, static x => x.Code == nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd));
        Assert.Equal((nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd), "fr(local@ref)"), (call.Code, Text(pinned, call.Span)));
        Assert.Equal("requires the borrow local@ref outlives static, which is false", call.Label);
        Assert.Equal("wellFormed", call.Reason![3].Value);

        // Origin conditions belong to the selected Item, at the argument supplying the failed relation.
        var clause = Pin + "func escape() -> ref/i32 during static\n    let local: i32 = 5\n    let fr = pin\n    return fr(local@ref)\n" + Main;
        var failure = Assert.Single(DiagnosticCorpus.Check(clause).Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd), "local@ref"), (failure.Code, Text(clause, failure.Span)));
        Assert.Equal("requires the borrow local@ref outlives static, which is false", failure.Label);
        // The owner's O-835 (A) (SPEC 15.3.6): pin's clause makes p `static`, so the record is the argument's fit to it; a value call's fit
        // relates no clause yet (class 4, PLAN row pending).
        Assert.Equal("fit", failure.Reason!.Single(x => x.Name == "source").Value);
        Assert.DoesNotContain(failure.Related ?? [], x => x.Role == "relation");
        Assert.True(DiagnosticCorpus.Check(written.Replace("func escape(x: ref/i32) -> ref/i32 during x", "func escape(x: ref/i32) -> i32", StringComparison.Ordinal)
            .Replace("    return pair.1\n", "    return pair.1@follow\n", StringComparison.Ordinal)).Accepted);
    }

    // SPEC 15.3.7, 10.7: a conversion of a Function Item or a reference, and a Callable proof, solve the implementation's call Origins under
    // its conditions and prove them from the required contract; a failure names the condition, never a parameter that fits.
    [Fact]
    public void AConversionProvesTheImplementationsConditions()
    {
        // The premise shapes the instantiation, as the written clause does (the premise-only form blamed the 1st parameter).
        var erased = LeakItem + "func escape(x: ref/i32) -> i32\n    let local: i32 = 99\n    let fr: (ref/i32, ref/i32) -> (Option<ref/(ref/i32)>, ref/i32) = leak\n    let pair = fr(x, local@ref)\n    return pair.1@follow\n" + Main;
        Assert.True(DiagnosticCorpus.Check(erased).Accepted);

        var item = Pin + "func forward(x: ref/i32 during static) -> ref/i32 during static\n    let fr = pin\n    let g: (ref/i32) -> ref/i32 during static = fr\n    return g(x)\n" + Main;
        var reference = item.Replace("    let fr = pin\n    let g: (ref/i32) -> ref/i32 during static = fr\n", "    let g: (ref/i32) -> ref/i32 during static = pin\n", StringComparison.Ordinal);
        foreach (var (source, at) in new[] { (item, "fr"), (reference, "pin") })
        {
            var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
            Assert.Equal((nameof(DiagnosticCode.UnprovenOriginContract_Kd), DiagnosticCategory.Proof), (error.Code, error.Category));
            Assert.Equal(at, Text(source, error.Span));
            Assert.Equal("the clause 'origin p outlives static' requires the omitted Origin of ref/i32 outlives static, which is not proven", error.Label);
            Assert.Equal(["conversion", "the clause 'origin p outlives static'", "outlives", "ref/i32", "static"], error.Reason!.Select(static x => x.Value));
            var related = Assert.Single(error.Related!);
            Assert.Equal(("origin", "ref/i32"), (related.Role, Text(source, related.Span)));
            Assert.True(DiagnosticCorpus.Check(source.Replace("let g: (ref/i32) ->", "let g: (ref/i32 during static) ->", StringComparison.Ordinal)).Accepted);
        }

        var premise = "func f(q: ref/i32) -> (Option<ref/(ref/i32 during q) during static>, ref/i32 during static)\n    return (.None, q)\n\n" +
            "func use() -> i32\n    let g: (ref/i32) -> (Option<ref/(ref/i32) during static>, ref/i32 during static) = f\n    return 0\n" + Main;
        // The owner's (a) (2026-10-27): the conversion assumes the target's own well-formedness and adds no record (it was
        // UnprovenOriginContract_Kd at f); the target relates its per-call Origin to static beyond its input, which is the annotation's
        // record where it is written (SPEC 15.3.4, DECISIONS R4-M162): Binding's, the nested signature's declaration row (R7-O3 U-O3; A5's
        // located Unsupported_Kd there until then, F-a of H5's (e) list).
        var result = Assert.Single(DiagnosticCorpus.Check(premise).Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.UnprovenOriginRelation_Kd), DiagnosticCategory.Proof, "ref/(ref/i32) during static"), (result.Code, result.Category, Text(premise, result.Span)));
        Assert.Equal("requires the omitted Origin of ref/i32 outlives static, which is not proven", result.Label);
        Assert.True(DiagnosticCorpus.Check(premise.Replace("let g: (ref/i32) ->", "let g: (ref/i32 during static) ->", StringComparison.Ordinal)).Accepted);

        // A Callable argument proves the clause too: an Item whose clause the requirement cannot prove fails the Callable proof in its
        // Origin part, which is Unknown (SPEC 8.3, 15.6.1), so the call is the Constraint record at the argument naming the clause (it was
        // NoApplicableOverload_Kd at the call); an implementation without that clause is accepted.
        var callable = Pin + "func apply<F>(f: ref/F, x: ref/i32) -> i32\n    F is Callable<(ref/i32) -> ref/i32>\n    return f(x)@follow\n\n" +
            "func run() -> i32\n    let local: i32 = 5\n    return apply(pin@ref, local@ref)\n" + Main;
        var argument = Assert.Single(DiagnosticCorpus.Check(callable).Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.UnprovenConstraint_Kd), DiagnosticCategory.Proof, "pin@ref"), (argument.Code, argument.Category, Text(callable, argument.Span)));
        Assert.Equal(["F is Callable<(ref/i32) -> ref/i32>", "the clause 'origin p outlives static'", "outlives", "ref/i32", "static"], argument.Reason!.Skip(1).Select(static x => x.Value));
 // SPEC 8.10: a Callable signature writes no `during`.
        Assert.Equal([("constraint", "F is Callable<(ref/i32) -> ref/i32>"), ("origin", "ref/i32")], argument.Related!.Select(x => (x.Role, Text(callable, x.Span))));
        Assert.True(DiagnosticCorpus.Check(callable.Replace(Pin, "func pin(p: ref/i32) -> ref/i32 during p => p\n\n", StringComparison.Ordinal)).Accepted);
    }

    // SPEC 15.3.7: a conformance solves the implementation's call Origins under its result premise, so a requirement whose result is
    // bounded by both inputs admits it; one whose result part is bounded by `p` alone cannot prove `q outlives p`. Contract comparisons
    // do not report UnprovenOriginContract_Kd yet (G56 U4), so that failure is the comparison record at the conformance.
    [Fact]
    public void AConformanceProvesTheImplementationsResultPremise()
    {
        const string implementation = "struct S\n    Self is Leaker\n\n    public func leak(self: ref/Self, p: ref/i32, q: ref/i32) -> (Option<ref/(ref/i32 during q) during p>, ref/i32 during p)\n        return (.None, q)\n\n";
        var admitted = "contract Leaker\n    func leak(self: ref/Self, p: ref/i32, q: ref/i32) -> (Option<ref/(ref/i32 during q) during (p and q)>, ref/i32 during (p and q))\n\n" + implementation + Main;
        Assert.True(DiagnosticCorpus.Check(admitted).Accepted);

        var refused = "contract Leaker\n    func leak(self: ref/Self, p: ref/i32, q: ref/i32) -> (Option<ref/(ref/i32 during (p and q)) during (p and q)>, ref/i32 during p)\n\n" + implementation + Main;
        var error = Assert.Single(DiagnosticCorpus.Check(refused).Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.IncompatibleContractImplementation_Kd), "Self is Leaker"), (error.Code, Text(refused, error.Span)));
    }

    // SPEC 15.3.7, 15.6.1, 15.3.3, 11.9.1 (PLAN G2223, G2229): a definition assumes its result Type well formed, its Types' clauses included,
    // so a whole-contract comparison proves each such relation that the definition's other premises do not: a reference, a conformance's
    // method, its getter, a component of the result and an equality's failing direction. The relation follows from the definition's own
    // container (set-aside), from a premise of the requirement, or from the conforming Type's well-formedness (SPEC 8.6.3): its clauses, for
    // an inherited implementation, alone or beside a premise of the requirement (mixed), or from what the conformance's own associated-Type
    // bindings need, those that the Contract declaring the requirement declares or inherits (SPEC 8.6.1, 8.5.5; parent, parent-own): neither
    // another conformance's, conditional or not (published-other, published-later, published-conditional), nor a child Contract's, which a
    // use through the parent does not owe (child). A pair binder's layer is the layer its binding forms (SPEC 8.1.2; PLAN G2249: pair).
    // Labels from SPEC before the runs:
    // `artifacts/units/root-relations/rr1c1/labels.md`. Fail first: every `-i` row was accepted.
    public static TheoryData<string, string, string> ComparedResultRows => new()
    {
        { "reference-i", PairClause + Stores + Reference(string.Empty), "UnprovenOriginContract_Kd: " + Converted },
        { "reference-v", PairClause + Stores + Reference("    origin e outlives c\n"), string.Empty },
        { "equality-i", "struct D {a, b}\n    origin a == b\n    public let x: ref/i32 during a\n    public let y: ref/i32 during b\n" + Stores + Reference("    origin e outlives c\n"), "UnprovenOriginContract_Kd: " + Converted },
        { "method-i", ClauseConformance(string.Empty, "d"), "IncompatibleContractImplementation_Kd: Self is K" },
        { "method-v", ClauseConformance("    origin a outlives b\n", "d"), string.Empty },
        { "set-aside-v", ClauseConformance("    origin a outlives b\n", "b"), string.Empty },
        { "inherited-v", Inheriting(Give, Gives, "    origin a outlives b\n", PairItem), string.Empty },
        { "conforming-v", Inheriting(GiveSelf, Gives, "    origin a outlives b\n", string.Empty), string.Empty },
        { "conforming-i", Inheriting(GiveSelf, Gives, string.Empty, string.Empty), "IncompatibleContractImplementation_Kd: Self is K" },
        { "reverse-i", Inheriting(GiveSelf, Gives, "    origin b outlives a\n", string.Empty), "IncompatibleContractImplementation_Kd: Self is K" },
        { "mixed-v", Mixed("    origin a outlives b\n"), string.Empty },
        { "mixed-i", Mixed(string.Empty), "IncompatibleContractImplementation_Kd: Self is K" },
        { "inferred-v", PairClause + Give + Publishing("    Self is K\n") + Gives, string.Empty },
        { "published-v", PairClause + Give + Other(GiveSelf).Replace("contract L\n", string.Empty, StringComparison.Ordinal) + Publishing("    Self is K\n") + Gives + Other(Gives), string.Empty },
        { "published-other-i", PairClause + Give + Other(GiveSelf) + Publishing("    Self is K\n    Self is L\n") + Gives + Other(Gives), "IncompatibleContractImplementation_Kd: Self is L" },
        { "published-conditional-i", PairClause + Give + Other(GiveSelf) + Publishing("    Self is K when T is Copy\n    Self is L when T is Copy\n    public let t: T\n").Replace("struct S ", "struct S<T> ", StringComparison.Ordinal) + Gives + Other(Gives), "IncompatibleContractImplementation_Kd: Self is L when T is Copy" },
        { "parent-v", PairClause + Give + Other(GiveSelf).Replace("contract L\n", "contract L: K\n", StringComparison.Ordinal) + Publishing("    Self is L\n") + Gives + Other(Gives), string.Empty },
        { "parent-own-v", PairClause + Give + Other(GiveSelf).Replace("contract L\n", string.Empty, StringComparison.Ordinal) + "contract L: K\n" + Publishing("    Self is L\n") + Gives + Other(Gives), string.Empty },
        { "child-i", PairClause + GiveSelf + Other(Give).Replace("contract L\n", "contract L: K\n", StringComparison.Ordinal) + Publishing("    Self is L\n") + Gives + Other(Gives), "IncompatibleContractImplementation_Kd: Self is L" },
        { "child-v", PairClause + GiveSelf + Other(Give).Replace("contract L\n", "contract L: K\n", StringComparison.Ordinal) + Publishing("    origin a outlives b\n    Self is L\n") + Gives + Other(Gives), string.Empty },
        { "published-later-i", PairClause + Give + Other(GiveSelf) + Publishing("    Self is L\n    Self is K\n") + Gives + Other(Gives), "IncompatibleContractImplementation_Kd: Self is L" },
        { "conditional-i", PairClause + Give + Other(GiveSelf) + Publishing("    Self is K when T is Copy\n    Self is L\n    public let t: T\n").Replace("struct S ", "struct S<T> ", StringComparison.Ordinal) + Gives + Other(Gives), "IncompatibleContractImplementation_Kd: Self is L" },
        { "unpublished-i", PairClause + GiveSelf + Publishing("    Self is K\n") + Gives, "IncompatibleContractImplementation_Kd: Self is K" },
        { "getter-i", GetterConformance(string.Empty), "IncompatibleContractImplementation_Kd: Self is Src" },
        { "getter-v", GetterConformance("    origin a outlives b\n"), string.Empty },
        { "inherited-getter-v", InheritedGetter("    origin a outlives b\n"), string.Empty },
        { "inherited-getter-i", InheritedGetter(string.Empty), "IncompatibleContractImplementation_Kd: Self is K" },
        { "pair-i", PairReference("Option<s0/(ref/i32 during a) during z>", "Option<ref/(ref/i32 during b) during q>", string.Empty), "UnprovenOriginContract_Kd: *" },
        { "pair-v", PairReference("Option<s0/(ref/i32 during a) during z>", "Option<ref/(ref/i32 during b) during q>", "    origin b outlives e\n"), string.Empty },
        { "pair-below-i", PairReference("Option<ref/(s0/(ref/i32 during a) during z) during y>", "Option<ref/(ref/(ref/i32 during b) during q) during q>", string.Empty), "UnprovenOriginContract_Kd: *" },
        { "pair-below-v", PairReference("Option<ref/(s0/(ref/i32 during a) during z) during y>", "Option<ref/(ref/(ref/i32 during b) during q) during q>", "    origin b outlives e\n"), string.Empty },
        { "pair-inherited-i", PairInherited("Option<s/(ref/i32 during a) during b>", string.Empty), "IncompatibleContractImplementation_Kd: Self is K" },
        { "pair-inherited-v", PairInherited("Option<s/(ref/i32 during a) during b>", "    origin a outlives b\n"), string.Empty },
        { "pair-stored-inherited-i", PairInherited("Option<ref/(s/i32 during a) during b>", string.Empty), "IncompatibleContractImplementation_Kd: Self is K" },
        { "pair-stored-inherited-v", PairInherited("Option<ref/(s/i32 during a) during b>", "    origin a outlives b\n"), string.Empty },
    };

    [Theory]
    [MemberData(nameof(ComparedResultRows))]
    public void AComparisonProvesTheResultItsImplementationAssumes(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + Main, records);

    // SPEC 8.6.3, 15.3.7 (owner O-882, O-885): a conformance's solve reads the implementation's inputs as written, each binder at its own
    // signature's clauses (G801), and their well-formedness over the requirement's Type parameters, so a method Type parameter's owned atom
    // below a layer (PLAN G2134) is the required input's, whose well-formedness the comparison assumes: cf-plain-v's identical signature
    // conforms, as with `T is Owned` (cf-own-v) and a projection (cf-proj-v) on both sides. An implementation's own Constraint that no
    // premise of the requirement gives keeps the conformance's Constraint record (cf-where-i, cf-wnot-i: 8.6.3's Constraints row). Controls:
    // the Contract's own Type parameter, one binder on both sides (cf-tl-v), a per-call layer (cf-gen2-v) and no layer (cf-nob-v).
    [Theory]
    [InlineData("cf-plain-v", "contract C\n    func m<T>(self: ref/Self, t: Option<ref/T during b>, a: ref/i32 during b, y: ref/i32) -> ref/i32 during b\nstruct S\n    Self is C\n    public init() => ()\n    public func m<T>(self: ref/Self, t: Option<ref/T during b>, a: ref/i32 during b, y: ref/i32) -> ref/i32 during b\n        return a\n", "")]
    [InlineData("cf-where-i", "contract C\n    func m<T>(self: ref/Self, t: Option<ref/T during b>, a: ref/i32 during b, y: ref/i32) -> ref/i32 during b\nstruct S\n    Self is C\n    public init() => ()\n    public func m<T>(self: ref/Self, t: Option<ref/T during b>, a: ref/i32 during b, y: ref/i32) -> ref/i32 during b\n        T is ref/i32 during y\n        return a\n", "UnprovenConstraint_Kd: Self is C")]
    [InlineData("cf-wnot-i", "contract C\n    func m<T>(self: ref/Self, t: Option<ref/T during b>, a: ref/i32 during b, y: ref/i32) -> ref/i32 during b\nstruct S\n    Self is C\n    public init() => ()\n    public func m<T>(self: ref/Self, t: Option<ref/T during b>, a: ref/i32 during b, y: ref/i32) -> ref/i32 during b\n        T is Owned\n        return a\n", "UnprovenConstraint_Kd: Self is C")]
    [InlineData("cf-own-v", "contract C\n    func m<T>(self: ref/Self, t: Option<ref/T during b>, a: ref/i32 during b) -> ref/i32 during b\n        T is Owned\nstruct S\n    Self is C\n    public init() => ()\n    public func m<T>(self: ref/Self, t: Option<ref/T during b>, a: ref/i32 during b) -> ref/i32 during b\n        T is Owned\n        return a\n", "")]
    [InlineData("cf-proj-v", "contract K\n    associate X\ncontract C\n    func m<T>(self: ref/Self, t: Option<ref/T.(K).X during b>, a: ref/i32 during b) -> ref/i32 during b\n        T is K\nstruct S\n    Self is C\n    public init() => ()\n    public func m<T>(self: ref/Self, t: Option<ref/T.(K).X during b>, a: ref/i32 during b) -> ref/i32 during b\n        T is K\n        return a\n", "")]
    [InlineData("cf-tl-v", "contract C<T>\n    func m(self: ref/Self, t: Option<ref/T during b>, a: ref/i32 during b) -> ref/i32 during b\nstruct S<U>\n    Self is C<U>\n    public init() => ()\n    public func m(self: ref/Self, t: Option<ref/U during b>, a: ref/i32 during b) -> ref/i32 during b\n        return a\n", "")]
    [InlineData("cf-gen2-v", "contract C\n    func m<T>(self: ref/Self, t: ref/T, a: ref/i32 during b) -> ref/i32 during b\nstruct S\n    Self is C\n    public init() => ()\n    public func m<T>(self: ref/Self, t: ref/T, a: ref/i32 during b) -> ref/i32 during b\n        return a\n", "")]
    [InlineData("cf-nob-v", "contract C\n    func m<T>(self: ref/Self, t: Option<T>, a: ref/i32 during b) -> ref/i32 during b\nstruct S\n    Self is C\n    public init() => ()\n    public func m<T>(self: ref/Self, t: Option<T>, a: ref/i32 during b) -> ref/i32 during b\n        return a\n", "")]
    public void AConformanceSolvesUnderTheRequirementsTypeParameters(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + Main, records);

    // SPEC 10.7, 8.6.3 (owner O-885; F1 of F's (C) check): a reference's comparison (ContractFits) reads each input's well-formedness over
    // its member, already the image under the reference's Type arguments, with no second application: `f<U, T>` within `f<T, U>` is never
    // substituted back. fs-swaprn-i keeps 7.7.4's Owned record (one more application gave UnprovenOriginContract_Kd in its place); with
    // `T is Owned` and `U is Owned` fs-swap-v and fs-swapr-v fit, and fs-swapr-i's result is not proven (no premise gives b outlives a).
    [Theory]
    [InlineData("fs-swap-v", "func f<T, U>(x: ref/T during a, y: ref/U during b) -> i32\n    T is Owned\n    U is Owned\n    let g: (ref/U during b, ref/T during a) -> i32 = f<U, T>\n    return 0\n", "")]
    [InlineData("fs-swapr-v", "func f<T, U>(x: ref/T during a, y: ref/U during b) -> ref/T during a\n    T is Owned\n    U is Owned\n    let g: (ref/U during b, ref/T during a) -> ref/U during b = f<U, T>\n    return x\n", "")]
    [InlineData("fs-swapr-i", "func f<T, U>(x: ref/T during a, y: ref/U during b) -> ref/T during a\n    T is Owned\n    U is Owned\n    let g: (ref/U during b, ref/T during a) -> ref/U during a = f<U, T>\n    return x\n", "UnprovenOriginContract_Kd: let g: (ref/U during b, ref/T during a) -> ref/U during a = f<U, T>")]
    [InlineData("fs-swaprn-i", "func f<T, U>(x: ref/T during a, y: ref/U during b) -> ref/T during a\n    let g: (ref/U during b, ref/T during a) -> ref/U during b = f<U, T>\n    return x\n", "UnprovenConstraint_Kd: let g: (ref/U during b, ref/T during a) -> ref/U during b = f<U, T>")]
    public void AReferenceReadsItsInputsUnderItsTypeArgumentsOnce(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + Main, records);

    // SPEC 8.1.2, 8.6.3 (PLAN G2249): a layer that a pair's binding formed and the same layer as written are two parts, whose rows rest on
    // other premises (WellFormedPremise.ByBinding): the answer does not depend on which of them the result Type names first.
    [Fact]
    public void APairsLayerAndTheWrittenOneAreTwoPartsInEitherOrder()
    {
        const string Bound = "s/(ref/(ref/i32 during a) during b) during b";
        const string Written = "ref/(ref/i32 during a) during b";
        const string Stored = "ref/(ref/i32 during self) during self";
        Assert.Equal(Records(Bound, Written, $"ref/({Stored}) during self, {Stored}"), Records(Written, Bound, $"{Stored}, ref/({Stored}) during self"));

        static string[] Records(string first, string second, string required)
            => CompilationTestHelper.RecordsAtLines(PairInherited($"Option<({first}, {second})>", "    origin a outlives b\n").Replace($"Option<{Stored}>", $"Option<({required})>", StringComparison.Ordinal) + Main);
    }

    // The record names the clause's relation, an equality's failing direction (DIAGNOSTICS; PLAN G1084's result half).
    [Fact]
    public void AResultClausesFailureNamesItsRelation()
    {
        foreach (var (clause, premise, label) in new[]
        {
            ("origin a outlives b", string.Empty, "the result's well-formedness requires e outlives c, which is not proven"),
            ("origin a == b", "    origin e outlives c\n", "the result's well-formedness requires c outlives e, which is not proven"),
        })
        {
            var error = Assert.Single(DiagnosticCorpus.Check(PairClause.Replace("origin a outlives b", clause, StringComparison.Ordinal) + Stores + Reference(premise) + Main).Diagnostics);
            Assert.Equal((nameof(DiagnosticCode.UnprovenOriginContract_Kd), label), (error.Code, error.Label));
        }
    }

    // SPEC 15.3.7 (PLAN G1084's input half): a reference's comparison that fails an input's clause, here `s.m outlives s.n` read as
    // `h.m outlives h.n` with h's Origins only equal to t's, is the comparison's record, as the result's is; never an internal error.
    [Fact]
    public void AnInputClausesFailureIsTheComparisonsRecord()
    {
        const string Source = "struct Two {m, n}\n    origin m outlives n\n    public let x: ref/i32 during m\n    public let y: ref/i32 during n\n" +
            "func pickt(r: Two{s}, v: ref/i32 during s.m) -> ref/i32 during s.n\n    return v\n" +
            "func k(t: Two, o: ref/i32 during b) -> i32\n    let f: (Two{h}, ref/i32 during b) -> ref/i32 during t.n = pickt\n        origin h.m == t.m\n" +
            "        origin h.n == t.n\n    return 0\n" + Main;
        var error = Assert.Single(DiagnosticCorpus.Check(Source).Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.UnprovenOriginContract_Kd), "pickt"), (error.Code, Text(Source, error.Span))); // At the reference (8:63).
    }

    // SPEC 15.3.6, 15.6.1: a meet at the longer end of a fit is decomposed; the record names its failing operand, and either a premise
    // for that operand or the whole meet as the result bound makes the program valid.
    [Fact]
    public void AMeetAtTheLongerEndNamesItsFailingOperand()
    {
        var source = Holder + "func f(p: ref/Holder, q: ref/i32) -> (Option<ref/(ref/i32 during p.a) during q>, ref/i32 during q)\n    return (.None, p.item)\n\n" +
            "func g(x: ref/i32, h: ref/Holder) -> ref/i32 during x\n    let pair = f(h, x)\n    return pair.1\n" + Main;
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "pair.1"), (error.Code, Text(source, error.Span)));
        Assert.Equal("requires h.a outlives x, which is not proven", error.Label);
        Assert.Equal(["outlives", "h.a", "x", "fit", "ref/i32 during x"], error.Reason!.Select(static x => x.Value));
        Assert.True(DiagnosticCorpus.Check(source.Replace("    let pair = f(h, x)", "    origin h.a outlives x\n    let pair = f(h, x)", StringComparison.Ordinal)).Accepted);
        Assert.True(DiagnosticCorpus.Check(source.Replace("-> ref/i32 during x\n    let pair", "-> ref/i32 during (x and h.a)\n    let pair", StringComparison.Ordinal)).Accepted);

        // A local annotation's fit, which ownership analysis judges, decomposes the meet too, under the premise or the written clause;
        // it is no result value, so only the premise applies, and it makes the program valid.
        var local = source.Replace("-> ref/i32 during x\n    let pair = f(h, x)\n    return pair.1\n", "-> i32\n    let pair = f(h, x)\n    let k: ref/i32 during x = pair.1\n    return k@follow\n", StringComparison.Ordinal);
        var written = local.Replace("    return (.None, p.item)", "    origin p.a outlives q\n    return (.None, p.item)", StringComparison.Ordinal);
        foreach (var program in new[] { local, written })
        {
            var record = Assert.Single(DiagnosticCorpus.Check(program).Diagnostics); // At the initializer (H11b D5, R7-O1 H; H5 had the declaration).
            Assert.Equal((nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "pair.1"), (record.Code, Text(program, record.Span)));
            Assert.Equal("requires h.a outlives x, which is not proven", record.Label);
            Assert.Equal(["outlives", "h.a", "x", "fit", "ref/i32 during x"], record.Reason!.Select(static x => x.Value));
            Assert.True(DiagnosticCorpus.Check(program.Replace("    let pair = f(h, x)", "    origin h.a outlives x\n    let pair = f(h, x)", StringComparison.Ordinal)).Accepted);
        }
    }

    // SPEC 15.6.1 Identity: a problem is its location, its relation's source and its longer end, and every failed chain is reported, so
    // the failing operands of a meet that ownership analysis judges, and the failing relations substituted at one call, are separate
    // records at one location, each with its own repair; a proven operand adds none. These faulted check with CheckFaulted_Kd ("one
    // problem was reported with different facts"), also for the join, Type-occurrence and clause forms that dev reported as one meet.
    // Since H5 the MIR judges the local annotations: a fit is recorded at the declaration, not its initializer (H3b T45), and the
    // Type occurrence's records give the source wellFormed (BU's U-W: a Type occurrence's relation is WellFormed; H3b T47 had fit).
    [Theory]
    [InlineData(JoinMeet, "let k: ref/i32 during x = t", "fit", "a outlives x", "b outlives x")]
    [InlineData(TypeMeet, "ref/(ref/i32 during (a and b)) during x", "wellFormed", "a outlives x", "b outlives x")]
    [InlineData(ClauseMeet, "let k: ref/i32 during x = t.0", "fit", "a outlives x", "b outlives x")]
    [InlineData(PremiseMeet, "let k: ref/i32 during x = t.2", "fit", "h.a outlives x", "j.a outlives x")]
    [InlineData(TwoPremises, "pk(h, x, y, keep)", "wellFormed", "x outlives s", "y outlives s")]
    [InlineData(MeetArgument, "pk(h, t.0, keep)", "wellFormed", "a outlives s", "x outlives s", "b outlives s")]
    public void EachFailedChainAtOneLocationIsItsOwnRecord(string program, string at, string source, params string[] relations)
    {
        var text = program + Main;
        var output = DiagnosticCorpus.Check(text);
        // A local annotation's fit is recorded at its initializer (H11b D5, R7-O1 H), inside the declaration `at` names.
        var initializer = source == "fit" ? at.IndexOf(" = ", StringComparison.Ordinal) + 3 : 0;
        var start = text.LastIndexOf(at, StringComparison.Ordinal) + initializer;
        Assert.Equal(relations.Select(static x => $"requires {x}, which is not proven"), output.Diagnostics.Select(static x => x.Label));
        foreach (var error in output.Diagnostics)
        {
            Assert.Equal((nameof(DiagnosticCode.UnprovenOriginRelation_Kd), at[initializer..], start, source), (error.Code, Text(text, error.Span), error.Span!.Value.Start, error.Reason![3].Value));
            var label = error.Label!;
            var relation = label["requires ".Length..label.IndexOf(',', StringComparison.Ordinal)];
        }

        // Both outputs publish every record at that location, and adding each failing relation as a premise makes the program valid.
        var console = new DiagnosticContractTest.DiagnosticConsole();
        new Kimigayo(console).Render(new DiagnosticResult(output.Diagnostics, output.Sources), string.Empty);
        Assert.All(relations, x => Assert.Contains($"requires {x}, which is not proven", console.Text, StringComparison.Ordinal));
        var identity = SourceIdentity.FromPath(output.Sources[output.Diagnostics[0].Source].Path);
        var published = WorkspaceCheck.Place(output, [identity], identity, true)[identity];
        Assert.Equal(relations.Length, published.Count(x => x.Code == nameof(DiagnosticCode.UnprovenOriginRelation_Kd) && x.Range == output.Diagnostics[0].Display!.Range));
        var header = text.IndexOf('\n', text.LastIndexOf("\nfunc ", StringComparison.Ordinal) + 1);
        var repaired = text.Insert(header + 1, string.Concat(relations.Select(static x => $"    origin {x}\n")));
        Assert.True(DiagnosticCorpus.Check(repaired).Accepted, string.Join("\n", DiagnosticCorpus.Check(repaired).Diagnostics.Select(static x => $"{x.Code}: {x.Label}")));
    }

    // A Refuted chain and an Unknown one at one location are two records, each with its own code and label, the Borrow related. A5
    // records them at the initializer (H11b D5, R7-O1 H; H5 had the declaration); its label names the Borrow that supplied the end
    // (R4-M133, F-H1-3), which is the `borrow` and the `origin` role.
    [Fact]
    public void ARefutedAndAnUnknownOperandAtOneLocationAreTwoRecords()
    {
        var source = ClauseCallee + "func g(x: ref/i32, b: ref/i32) -> i32\n    let local: i32 = 3\n    let t = f(local@ref, x, b)\n    let k: ref/i32 during x = t.0\n    return k@follow\n" + Main;
        var output = DiagnosticCorpus.Check(source).Diagnostics;
        var at = source.IndexOf("let k: ref/i32 during x = t.0", StringComparison.Ordinal) + "let k: ref/i32 during x = ".Length;
        Assert.Equal(
            [(nameof(DiagnosticCode.UnprovenOriginRelation_Kd), at, "requires b outlives x, which is not proven"), (nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd), at, "requires the borrow local@ref outlives x, which is false")],
            output.Select(static x => (x.Code, x.Span!.Value.Start, x.Label)));
        Assert.Equal([("borrow", "local@ref"), ("origin", "local@ref")], output[1].Related!.Select(x => (x.Role, Text(source, x.Span))));
    }

    // SPEC 15.6.5: a Binding fit's own record names the failing operand that decides the judgment, and each other failing operand is a
    // record of its own: a Refuted Borrow before an Unknown
    // parameter, whatever their order, under a written clause or the result premise, and also after the Unknown one is proven. It named
    // the first failing operand, an Unknown `b`. With no body-local operand, a premise for `b` or the meet as the result bound makes the
    // program valid.
    [Theory]
    [InlineData("    let local: i32 = 3\n    let t = f(b, x, local@ref)\n    return t.0\n", "t.0")]
    [InlineData("    let local: i32 = 3\n    let t = f(local@ref, x, b)\n    return t.0\n", "t.0")]
    [InlineData("    origin b outlives x\n    let local: i32 = 3\n    let t = f(b, x, local@ref)\n    return t.0\n", "t.0")]
    [InlineData("    let local: i32 = 3\n    let t = w(b, x, local@ref)\n    return t.2\n", "t.2")]
    public void TheNamedOperandFollowsTheJudgment(string body, string at)
    {
        const string callees = ClauseCallee + "func w(p: ref/i32, q: ref/i32, r: ref/i32) -> (Option<ref/(ref/i32 during p) during q>, Option<ref/(ref/i32 during r) during q>, ref/i32 during q)\n    return (.None, .None, q)\n\n";
        var source = callees + "func h(x: ref/i32, b: ref/i32) -> ref/i32 during x\n" + body + Main;
        var errors = DiagnosticCorpus.Check(source).Diagnostics;
        var statement = source.IndexOf("return " + at, StringComparison.Ordinal);
        var borrow = source.IndexOf("local@ref", StringComparison.Ordinal);
        var error = Assert.Single(errors, x => x.Code == nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd) && x.Span!.Value.Start == statement + 7);
        Assert.Equal((nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd), DiagnosticCategory.Language), (error.Code, error.Category));
        Assert.Equal((at, statement + 7), (Text(source, error.Span), error.Span!.Value.Start));
        Assert.Equal("requires the borrow local@ref outlives x, which is false", error.Label);
        Assert.Equal(["outlives", "local@ref", "x", "fit", "ref/i32 during x"], error.Reason!.Select(static x => x.Value));
        Assert.Equal([("borrow", borrow), ("origin", borrow)], error.Related!.Select(static x => (x.Role, x.Span!.Value.Start)));

        // R7-O1 H: no twin at the return statement (H5's, R4-M108): A5's record at the value is the one. The Tuple `t` keeps `local`'s
        // Loan past its end: A5's ComparisonLoanConflict_Kd at its declaration (F-H1-1's aggregate class, SPEC 15.6.5 rule W).
        Assert.DoesNotContain(errors, x => x.Span!.Value.Start == statement);
        var conflict = Assert.Single(errors, static x => x.Code == nameof(DiagnosticCode.ComparisonLoanConflict_Kd));
        Assert.Equal("let local: i32 = 3", Text(source, conflict.Span));

        // SPEC 15.6.1: every failed chain is reported, so an Unknown `b` that no premise proves is its own record at that value (U3-B).
        if (body.Contains("origin b", StringComparison.Ordinal))
        {
            Assert.Equal([conflict, error], errors);
        }
        else
        {
            Assert.Equal(
                [(nameof(DiagnosticCode.UnprovenOriginRelation_Kd), error.Span, "requires b outlives x, which is not proven")],
                errors.Where(static x => x.Code is not (nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd) or nameof(DiagnosticCode.ComparisonLoanConflict_Kd))).Select(static x => (x.Code, x.Span, x.Label)));
            Assert.Equal(3, errors.Length);
        }

        var valid = source.Replace("local@ref", "x", StringComparison.Ordinal);
        if (!body.Contains("origin b", StringComparison.Ordinal))
        {
            var unknown = Assert.Single(DiagnosticCorpus.Check(valid).Diagnostics);
            Assert.Equal((nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "requires b outlives x, which is not proven"), (unknown.Code, unknown.Label));
            Assert.True(DiagnosticCorpus.Check(valid.Replace("-> ref/i32 during x\n", "-> ref/i32 during (x and b)\n", StringComparison.Ordinal)).Accepted);
            valid = valid.Replace("    let local: i32 = 3\n", "    origin b outlives x\n    let local: i32 = 3\n", StringComparison.Ordinal);
        }

        Assert.True(DiagnosticCorpus.Check(valid).Accepted);
    }

    // SPEC 15.3.4, 15.3.7: a nested Function Type's per-call Origins cannot leave their binder, so the result premise stops at it. The
    // nested signature's own result row stays the definition's obligation at its Type occurrence, as before the premise existed, never a
    // call obligation no caller can prove or a bound that leaks the per-call Origin into the caller's Types. A borrow layer holding a
    // Function Type relates only its fixed Origins (SPEC 15.2.3, 15.6.1), so `pick`'s result is well formed.
    [Fact]
    public void ANestedFunctionTypeKeepsItsWellFormednessAtTheDefinition()
    {
        var getter = "func g0(q: ref/i32) -> Option<ref/(ref/i32 during static) during static>\n    return .None\n\n" +
            "func get() -> (ref/i32) -> Option<ref/(ref/i32) during static>\n    return g0\n\n" +
            "func make() -> i32\n    let local: i32 = 41\n    let g = get()\n    match g(local@ref)\n        .Some(let r) => return r@follow@follow\n        .None => return 0\n" + Main;
        var definition = Assert.Single(DiagnosticCorpus.Check(getter).Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "ref/(ref/i32) during static"), (definition.Code, Text(getter, definition.Span)));
        Assert.Equal(getter.IndexOf("Option<ref/(ref/i32) during static>", StringComparison.Ordinal) + 7, definition.Span!.Value.Start); // In get's result, never at the call.
        Assert.Equal("requires the omitted Origin of ref/i32 outlives static, which is not proven", definition.Label);
        Assert.Equal(["outlives", "ref/i32", "static", "wellFormed"], definition.Reason!.Select(static x => x.Value));
        var input = Assert.Single(definition.Related!);
        Assert.Equal("origin", input.Role);
        Assert.Equal(getter.IndexOf("-> (ref/i32) ->", StringComparison.Ordinal) + 4, input.Span!.Value.Start);

        // valid: two signatures with the same Function Type part under a borrow layer, and the forwarding call (SPEC 15.2.3: the per-call
        // Origins of `(ref/i32) -> ref/i32` are no part of its OwnedOrigins).
        var forward = ActionBox + "func forward(bx: ref/Box) -> ref/((ref/i32) -> ref/i32) during bx\n    return pick(bx)\n\n" +
            "func run() -> i32\n    let box = Box.init(action: ident)\n    let f = forward(box@ref)\n    return 0\n" + Main;
        Assert.Empty(DiagnosticCorpus.Check(forward).Diagnostics);

        // valid: a caller's annotation of the call result is judged by its own Type occurrence; no meet with the per-call Origin reaches it
        // (PLAN G56's recorded limit until R7-O3: pick's record and the annotation's located Unsupported_Kd).
        var annotated = ActionBox + "func use(bx: ref/Box) -> i32\n    let f = pick(bx)\n    let g: ref/((ref/i32) -> ref/i32) during bx = f\n    return 0\n" + Main;
        Assert.Empty(DiagnosticCorpus.Check(annotated).Diagnostics);

        // A Function Item converted to a nested Function Type assumes that Type's own well-formedness (the owner's (a)), so leak's
        // premise adds no conversion record; mk's result Type relates a per-call input to `b`, which is mk's record where it is written
        // (SPEC 15.3.4, DECISIONS R4-M162). Writing the input over `b` converts.
        var converted = LeakItem + "func mk(b: ref/i32) -> (ref/i32 during b, ref/i32) -> (Option<ref/(ref/i32) during b>, ref/i32 during b)\n    return leak\n" + Main;
        var record = Assert.Single(DiagnosticCorpus.Check(converted).Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "ref/(ref/i32) during b"), (record.Code, Text(converted, record.Span)));
        Assert.True(DiagnosticCorpus.Check(converted.Replace("(ref/i32 during b, ref/i32) ->", "(ref/i32 during b, ref/i32 during b) ->", StringComparison.Ordinal)).Accepted);
    }

    // SPEC 15.3.4, 15.6.1 (DECISIONS R4-M162): a nested signature's result is a written Type of the declaration that contains it, judged
    // where it is written under that declaration's premises and the nested signature's own inputs, and never a premise of the body. Its
    // borrow layers and its Types' own clauses (SPEC 15.3.3) are judged in a parameter, a Type argument, a Closure parameter, a local
    // annotation and a Field, whatever the declaration order. A relation among the enclosing Origins is an `origin` clause, which each
    // call proves; a per-call Origin's relation must follow from the inputs, so r3's form is unwritable and lpfix fixes the input.
    [Theory]
    [InlineData(Nested + "    return q\n\n" + NestedCaller, Unproven + "ref/(ref/i32 during q) during r|requires q outlives r, which is not proven", Unproven + "q|requires q outlives r, which is not proven")] // z1
    [InlineData("func k(q: ref/i32, r: ref/i32, f: () -> Option<ref/(ref/i32 during q) during r>) -> i32\n    return 1\n\n", Unproven + "ref/(ref/i32 during q) during r|requires q outlives r, which is not proven")] // z1n
    [InlineData("func k(q: ref/i32, r: ref/i32, f: () -> Option<ref/(ref/i32 during q) during r>) -> i32\n    return 0\n\nfunc mover() -> i32\n    var s = [1, 2]\n    let t = s@move\n    let u = s@move\n    return 0\n\n", Unproven + "ref/(ref/i32 during q) during r|requires q outlives r, which is not proven", nameof(DiagnosticCode.MovedPlace_Kd) + "|s|")] // z1nmv: dev's MovedPlace_Kd at the second `s@move`, lost beside this Binding-level record until H5, is the MIR's record published directly (R5-M184, H3b T51; DECISIONS R4-M162, BU-45)
    [InlineData("func g(q: ref/i32, cb: (ref/i32) -> Option<ref/(ref/i32 during q)>) -> i32 => 0\n\n", Unproven + "ref/(ref/i32 during q)|requires q outlives the omitted Origin of ref/i32, which is not proven")] // r3
    [InlineData("func host(q: ref/i32) -> i32\n    let g = func [q] (p: ref/i32) -> Option<ref/(ref/i32 during q)> => Option.None\n    return 0\n\n", Unproven + "ref/(ref/i32 during q)|requires q outlives p, which is not proven")] // G216 (b), a Closure's written result: the nested signature's declaration row (R7-O3 U-O3; A5's located Unsupported_Kd before, F-a)
    [InlineData("func host(q: ref/i32) -> i32\n    var f: (ref/i32) -> Option<ref/(ref/i32 during q)> = func [] (p: ref/i32) => Option.None\n    return 0\n\n", Unproven + "ref/(ref/i32 during q)|requires q outlives the omitted Origin of ref/i32, which is not proven")] // G216 (b), a local annotation: the nested signature's declaration row (R7-O3 U-O3; A5's located Unsupported_Kd before, F-a)
    [InlineData("func use(g: (ref/i32) -> (Option<ref/(ref/i32) during static>, ref/i32 during static), s: ref/i32 during static) -> ref/i32 during static\n    let pair = g(s)\n    return pair.1\n\n", Unproven + "ref/(ref/i32) during static|requires the omitted Origin of ref/i32 outlives static, which is not proven")] // lpok
    [InlineData("func k(q: ref/i32, r: ref/i32, fs: Array<() -> Option<ref/(ref/i32 during q) during r>>) -> i32\n    return 0\n\n", Unproven + "ref/(ref/i32 during q) during r|requires q outlives r, which is not proven")] // arr
    [InlineData(ClauseType + ClauseResult, Unproven + "Option<T during q>|requires q outlives static, which is not proven")] // t7
    [InlineData(ClauseResult + ClauseType, Unproven + "Option<T during q>|requires q outlives static, which is not proven")] // t7, the Type declared after
    [InlineData(ClauseType + ClauseResult + "func host() -> i32\n    let a = 1\n    return k(a@ref, func [] () => 5)\n\n", Unproven + "Option<T during q>|requires q outlives static, which is not proven", nameof(DiagnosticCode.UnprovenOriginContract_Kd) + "|func [] () => 5|the result's well-formedness requires the borrow a outlives static, which is not proven", Mismatch + "5|expected Option<T>, found integer literal")] // n1a: a call keeps judging its Closure argument, recording at it (the owner's D-1, 「記録は引数に」)
    [InlineData(ClauseType + ClauseResult + "func host(s: ref/i32 during static) -> i32\n    return k(s, func [] () => 5)\n\n", Unproven + "Option<T during q>|requires q outlives static, which is not proven", Mismatch + "5|expected Option<T>, found integer literal")] // n1s: and adds no call record
    [InlineData(ClauseType + "func k(q: ref/i32, f: (T during q) -> i32) -> i32\n    return 0\n\nfunc host(s: ref/i32 during static) -> i32\n    return k(s, func [] (t) => true)\n\n", Mismatch + "true|expected i32, found bool")] // b2in: an input's clause is that signature's premise (R4-M137), so the callee's declaration walk does not enter it and the Closure keeps its own TypeMismatch_Kd (G374, closed by G375's structural core, DECISIONS R4-M163)
    [InlineData(BoxType + "func k(f: (Box<Array<i32>>) -> i32) -> i32\n    return 0\n\nfunc host() -> i32\n    return k(func [] (b) => 0)\n\n", Unsatisfied + "Box<Array<i32>>|")] // nin: a closed failing input keeps its declaration records; the call's re-proof (dev: NoApplicableOverload_Kd) goes (DECISIONS R4-M163, Q13); the Closure's parameter `b` carries the expected input's Type, so its restating record goes (G1278-A, Q13; F's G1278-3); the selected call no longer forms its instantiated input, whose record restated the declaration's (PLAN G464, SPEC 15.6.4 step 3; Q13, dependent); the parenthesized input `(Box<Array<i32>>)` is the written Type it holds, one occurrence and one record (R7-V1c, SPEC 8.3.1, Q13)
    [InlineData(ClauseType + "func k(q: ref/i32, f: (T during q) -> i32) -> i32\n    return 0\n\nfunc host(s: ref/i32 during static) -> i32\n    return k(s, func [] (t) => 0)\n\n")] // b2valid: b2in's valid twin is accepted at the call (dev: UnprovenConstraint_Kd at the call; an acceptance move, DECISIONS R4-M163)
    [InlineData(ClauseType + "func k(q: ref/i32, f: (T during q) -> i32) -> i32\n    return 0\n\nfunc host() -> i32\n    let g = k\n    _ = g\n    return 0\n\n")] // refvalid: and at a function reference (dev: UnprovenConstraint_Kd at `k`; an acceptance move, R4-M163)
    [InlineData("public struct T {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n\n    public init(x: ref/i32 during a) => self.x = x\n\npublic contract C\n    func m(self: ref/Self, q: ref/i32, f: (T during q) -> i32) -> i32\n\npublic struct S\n    Self is C\n    public func m(self: ref/Self, q: ref/i32, f: (T during q) -> i32) -> i32 => 0\n\n")] // ctrvalid: and in contract matching (dev: UnprovenConstraint_Kd at the conformance; an acceptance move, R4-M163)
    [InlineData(ClauseType + "func k(q: ref/i32) -> i32\n    let c = func [] (f: () -> Option<T during q>) -> i32 => 0\n    return 0\n\n", Unproven + "Option<T during q>|requires q outlives static, which is not proven")] // t7 in a Closure parameter
    [InlineData(ClauseType + "func k(q: ref/i32, h: () -> Option<T during static>) -> i32\n    let g: () -> Option<T during q> = h@move\n    return 0\n\n", Unproven + "Option<T during q>|requires q outlives static, which is not proven")] // t7 in a local annotation
    [InlineData(SelfReturning, Unproven + "Option<R during q>|requires q outlives static, which is not proven")] // a Type whose Field returns itself
    [InlineData(Nested + Clause + "    return q\n\n" + NestedShort, nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd) + "|k(sq, lr, func [] () => Option.None)|requires the borrow short outlives lr, which is false", nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd) + "|sq|requires the borrow short@ref outlives lr, which is false")] // z1d: A5's record at the call (R7-O1 H; its twin at the return statement, H3b T50, R4-M108, went with Binding's); since PLAN G942 k's q, named only by the waiting Closure, opens, and the same failed relation (k's clause) is recorded again at `sq`, a record SPEC does not give (rule W (2), rv09's Front PLAN row; Q13)
    [InlineData(Nested + Clause + "    return q\n\n" + NestedLong)] // z1t
    [InlineData(Nested + Clause + "    let c = func [f@move] () -> i32 => 0\n    return q\n\n")] // cap
    [InlineData("func g(q: ref/i32, cb: (ref/(ref/i32 during q)) -> ref/(ref/i32 during q)) -> i32 => 0\n\n")] // inwf
    [InlineData(FixedInput)] // lpfix
    [InlineData(ClauseType + "func k(q: ref/i32, f: () -> Option<T during q>) -> i32\n    origin q outlives static\n    return 0\n\n")] // t7 with the clause
    [InlineData(ClauseType + "struct H {q}\n    origin q outlives static\n    public let f: () -> Option<T during q>\n\n")] // a Field with the clause
    [InlineData(ClauseType + "struct H {q}\n    public let f: (Option<T during q>) -> i32\n    public init(f: (Option<T during q>) -> i32) => self.f = f@move\n\n")] // c1f: a Field's nested input is that signature's premise (SPEC 15.3.2, 15.6.1; PLAN G464: dev's UnprovenConstraint_Kd at the Field, an acceptance move)
    [InlineData(ClauseType + "struct H {q}\n    public let g: (Option<T during q>) -> Option<T during q>\n    public init(g: (Option<T during q>) -> Option<T during q>) => self.g = g@move\n\n")] // c1fr: and its nested result is judged under it (SPEC 15.3.4; PLAN G464, an acceptance move)
    [InlineData(ClauseType + "struct H {q}\n    public let g: () -> Option<T during q>\n    public init(g: () -> Option<T during q>) => self.g = g@move\n\n", Unproven + "Option<T during q>|requires q outlives static, which is not proven", Unproven + "Option<T during q>|requires self.q outlives static, which is not proven")] // c1fi: each written nested result keeps its record, the Field's and the init parameter's; the Field's UnprovenConstraint_Kd, which restated the first, goes (PLAN G464; DECISIONS Q13, rule W); the Field's names H's Origin as written there (the Hold, H19; Q13 Text)
    [InlineData("struct S {q}\n    origin q outlives static\n    public let f: () -> Option<S during q>\n\n    public init(f: () -> Option<S during q>) => self.f = f@move\n\n")] // a Field returning its own Type
    [InlineData("func f(u0: ref/((ref/i32) -> i32)) -> ref/((ref/i32) -> i32) during u0\n    return u0\n\n")] // f_sig_res_ok: a borrow layer holding a Function Type relates only its fixed Origins (SPEC 15.2.3, 15.6.1; none here)
    [InlineData("struct S {a}\n    public let call: ref/((ref/i32) -> i32) during a\n\n")] // f_fld_ok: as f_sig_res_ok in a Field
    public void ANestedSignaturesResultIsJudgedWhereItIsWritten(string program, params string[] records)
    {
        var text = program + Main;
        Assert.Equal(records, DiagnosticCorpus.Check(text).Diagnostics.Select(x => $"{x.Code}|{Text(text, x.Span)}|{x.Label}"));
    }

    // SPEC 15.6.1, 15.2.3, 15.6.4 step 3 (DECISIONS BU-73's amendment, R7-O3 O3-27; PLAN G1337, RR-1 c2 commit 4): a definition's result
    // premise holds a held Function Type's fixed Origins, a premise of its body, which every use proves: each call its instantiated result's
    // held part, and each whole-contract comparison the implementation's (ContractRelations.OweResult). So each row is its _ctl twin's:
    // sres_fix, sres_use, leak_mk, ret_mk and call_ok (valid) are accepted; call_bad, leak_use and ret_use (invalid, SPEC 15.6.4 step 3)
    // keep the call's own records; sres_bad keeps its record at `g`. tw_pair's second component and tw_a1's element store b below q (valid,
    // accepted; F's ruling O3-29 C1). The controls without a Function Type and the input premise (in_prem, in_prem_bad) are unchanged.
    // h_nres_fixed_bad's nested result is judged where it occurs (SPEC 15.3.4), and s_local_hide's local Type is not assumed (SPEC 15.3.3,
    // 15.6.1). rp_conv and rp_con are invalid (the result premise needs o outlives e, b outlives e): the conversion's and the conformance's
    // comparison owe the held part (UnprovenOriginContract_Kd, IncompatibleContractImplementation_Kd).
    [Theory]
    [InlineData(HeldFixed + "    return .None\n\n")] // sres_fix
    [InlineData(HeldFixed + "    let r: ref/i32 during q = b\n    return .None\n\n")] // sres_use: the premise decides the initializer
    [InlineData(StoredFixed + "    return .None\n\n")] // sres_fix_ctl
    [InlineData(StoredFixed + "    let r: ref/i32 during q = b\n    return .None\n\n")] // sres_use_ctl
    [InlineData("func mk(b: ref/i32, q: ref/i32) -> (Option<ref/((ref/i32 during b) -> i32) during q>, Option<ref/(ref/i32 during b) during q>)\n    return (.None, .None)\n\n")] // tw_pair
    [InlineData("func mk(b: ref/i32, q: ref/i32) -> Option<ref/(((ref/i32 during b) -> i32), ref/i32 during b) during q>\n    return .None\n\n")] // tw_a1
    [InlineData("func mk(b: ref/i32, q: ref/i32, g: ref/((ref/i32 during b) -> i32)) -> Option<ref/((ref/i32 during b) -> i32) during q>\n    return .Some(g)\n\n", Unproven + "g|requires g outlives q, which is not proven")] // sres_bad
    [InlineData("func mk(b: ref/i32, c: ref/i32, q: ref/i32) -> Option<ref/(() -> ref/(ref/i32 during b) during c) during q>\n    return .None\n\n", Unproven + "ref/(ref/i32 during b) during c|requires b outlives c, which is not proven")] // h_nres_fixed_bad
    [InlineData("func mk(b: ref/i32, q: ref/i32, x: ref/i32) -> Option<ref/((ref/i32 during b) -> i32) during q>\n    let g: Option<ref/((ref/i32 during x) -> i32) during q> = .None\n    return .None\n\n", Unproven + "ref/((ref/i32 during x) -> i32) during q|requires x outlives q, which is not proven")] // s_local_hide
    [InlineData("func f(b: ref/i32, q: ref/i32, g: ref/((ref/i32 during b) -> i32) during q) -> ref/i32 during q\n    return b\n\n")] // in_prem: the input's premise b outlives q
    [InlineData("func f(b: ref/i32, q: ref/i32, g: ref/(ref/i32 during b) during q) -> ref/i32 during q\n    return b\n\n")] // in_prem_ctl
    [InlineData("func f(b: ref/i32, q: ref/i32, g: ref/((ref/i32) -> i32) during q) -> ref/i32 during q\n    return b\n\n", Unproven + "b|requires b outlives q, which is not proven")] // in_prem_bad: per-call Origins relate nothing
    [InlineData(HeldFixed + "    return .None\n\nfunc use(x: ref/i32) -> i32\n    let local: i32 = 1\n    let o = mk(local@ref, x)\n    return 0\n\n")] // call_ok: mk's limit
    [InlineData(StoredFixed + "    return .None\n\nfunc use(x: ref/i32) -> i32\n    let local: i32 = 1\n    let o = mk(local@ref, x)\n    return 0\n\n")] // call_ok_ctl
    [InlineData(HeldFixed + "    return .None\n\nfunc use(x: ref/i32) -> Option<ref/((ref/i32 during x) -> i32) during x>\n    let local: i32 = 1\n    return mk(local@ref, x)\n\n", nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd) + "|mk(local@ref, x)|requires the borrow local@ref outlives x, which is false")] // call_bad: mk's limit and call_bad_ctl's record
    [InlineData(StoredFixed + "    return .None\n\nfunc use(x: ref/i32) -> Option<ref/(ref/i32 during x) during x>\n    let local: i32 = 1\n    return mk(local@ref, x)\n\n", nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd) + "|mk(local@ref, x)|requires the borrow local@ref outlives x, which is false")] // call_bad_ctl: the return's fit itself
    [InlineData(HeldLeak)] // leak_mk: the premise decides the store
    [InlineData(HeldLeak + LeakUse, Loan + "let local: i32 = 41|", nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd) + "|mk(local@ref, x, arr@uniq)|requires the borrow local@ref outlives x, which is false")] // leak_use: and leak_use_ctl's
    [InlineData(StoredLeak + StoredLeakUse, Loan + "let local: i32 = 41|", nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd) + "|mk(local@ref, x, arr@uniq)|requires the borrow local@ref outlives x, which is false")] // leak_use_ctl
    [InlineData(HeldPair)] // ret_mk: the premise decides the return
    [InlineData(HeldPair + PairUse, Loan + "let local: i32 = 41|", nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd) + "|t.1|requires the borrow local@ref outlives x, which is false")] // ret_use: and ret_use_ctl's
    [InlineData(StoredPair + PairUse, Loan + "let local: i32 = 41|", nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd) + "|t.1|requires the borrow local@ref outlives x, which is false")] // ret_use_ctl
    [InlineData("func mk(v: ref/i32 during b, q: ref/i32) -> (Option<ref/((ref/i32 during b) -> i32) during q>, ref/i32 during q) => (.None, v)\n\nfunc k(o: ref/i32, e: ref/i32, g: ref/i32) -> i32\n    origin g outlives o\n    origin g outlives e\n    let f: (ref/i32 during o, ref/i32 during e) -> (Option<ref/((ref/i32 during g) -> i32) during e>, ref/i32 during e) = mk\n    return 0\n\n", nameof(DiagnosticCode.UnprovenOriginContract_Kd) + "|mk|the result requires (o and e and g) outlives e, which is not proven")] // rp_conv: the conversion's record
    [InlineData("contract M\n    func mk(self: ref/Self, v: ref/i32 during b, q: ref/i32 during e, y: ref/i32 during g) -> (Option<ref/((ref/i32 during g) -> i32) during e>, ref/i32 during e)\n        origin g outlives b\n\nstruct H\n    Self is M\n    public init() => ()\n    public func mk(self: ref/Self, v: ref/i32 during c, q: ref/i32 during d, y: ref/i32) -> (Option<ref/((ref/i32 during c) -> i32) during d>, ref/i32 during d) => (.None, v)\n\n", nameof(DiagnosticCode.IncompatibleContractImplementation_Kd) + "|Self is M|")] // rp_con: the conformance's record
    public void AHeldFunctionTypeInADefinitionsResultIsAPremiseEachUseProves(string program, params string[] records)
    {
        var text = program + Main;
        Assert.Equal(records, DiagnosticCorpus.Check(text).Diagnostics.Select(x => $"{x.Code}|{Text(text, x.Span)}|{x.Label}"));
    }

    // The local annotations that dev already judged at their occurrence keep their records (ann2, loc), and a Field's Function Type result
    // keeps its own record where it is written; the Field's formation enters no Function Type (SPEC 15.6.1, 15.3.4; PLAN G464), so its
    // UnprovenConstraint_Kd, which restated that record, goes (DECISIONS Q13, rule W).
    // ann2's two per-call relations are their nested signatures' declaration rows, Binding's records (R7-O3 U-O3; A5's located
    // Unsupported_Kd at each until then, F-a of H5's (e) list).
    [Fact]
    public void WrittenFunctionTypeResultsKeepTheirOtherRecords()
    {
        var ann2 = "func k() -> i32\n    let g: (ref/i32) -> Option<ref/(ref/i32) during static> = func [] (x: ref/i32) -> Option<ref/(ref/i32 during x) during static> => .None\n    return 0\n\n" + Main;
        Assert.Equal(
            [Unproven + "ref/(ref/i32) during static|requires the omitted Origin of ref/i32 outlives static, which is not proven", Unproven + "ref/(ref/i32 during x) during static|requires x outlives static, which is not proven"],
            DiagnosticCorpus.Check(ann2).Diagnostics.Select(x => $"{x.Code}|{Text(ann2, x.Span)}|{x.Label}"));
        var loc = "func k(q: ref/i32, r: ref/i32) -> i32\n    let g: () -> Option<ref/(ref/i32 during q) during r> = func [] () -> Option<ref/(ref/i32 during q) during r> => .None\n    return 0\n\n" + Main;
        Assert.Equal(
            [Unproven + "ref/(ref/i32 during q) during r|requires q outlives r, which is not proven", Unproven + "ref/(ref/i32 during q) during r|requires q outlives r, which is not proven"],
            DiagnosticCorpus.Check(loc).Diagnostics.Select(x => $"{x.Code}|{Text(loc, x.Span)}|{x.Label}"));
        var field = ClauseType + "struct H {q}\n    public let f: () -> Option<T during q>\n\n" + Main;
        Assert.Equal(
            [Unproven + "Option<T during q>|requires q outlives static, which is not proven"],
            DiagnosticCorpus.Check(field).Diagnostics.Select(x => $"{x.Code}|{Text(field, x.Span)}|{x.Label}"));
    }

    // A result that holds a Function Type beside a premise keeps the premise outside it: the valid uses run, and the top-level result
    // part keeps the Loan on `other`.
    [Fact]
    public void APremiseBesideAFunctionTypePartStillBoundsTheCall()
    {
        ScalarEmissionTest.EmitFixture("ResultPremiseFunctionPart", FunctionPart, "19 3\n");
        var conflict = MinimalEmissionTest.Analyze(FunctionPart.Replace("require second@follow", "other = 4\nrequire second@follow", StringComparison.Ordinal));
        Assert.True(conflict.Binding.Result.IsComplete, MinimalEmissionTest.Describe(conflict));
        Assert.Contains(conflict.Problems, static issue => issue.Code.IsLoanConflict());
    }

    // SPEC 7.7.4, 15.3.7: a value call through a generic Function Item enters the instance of its bound arguments, whose result keeps the
    // Item's per-call Origins; an Option or struct over a borrow there has a concrete representation (generation failed with "Generic
    // entry result has no concrete representation", also without any premise). The premise form still refutes an escaping part.
    [Fact]
    public void AGenericFunctionItemValueCallRuns()
    {
        ScalarEmissionTest.EmitFixture("ResultPremiseGenericItem", GenericItems, "36\n");
        var escape = "func leakg<T>(p: ref/T, q: ref/T) -> (Option<ref/(ref/T during q) during p>, ref/T during p)\n    return (.None, q)\n\n" +
            "func escape(x: ref/i32) -> ref/i32 during x\n    let local: i32 = 99\n    let fr = leakg<i32>\n    let pair = fr(x, local@ref)\n    return pair.1\n" + Main;
        AssertOneRecordAtTheValue(escape);
    }

    // SPEC 15.3.6, 15.6.4: a premise over a result-only signature Origin bounds it at the call, as the written clause does, so the call
    // runs, keeps the argument's Loan and is refuted where the part would outlive a local borrow (it was UnprovenConstraint_Kd).
    [Fact]
    public void APremiseBoundsAResultOnlyOrigin()
    {
        var valid = ResultOnly + "func run(x: ref/i32) -> i32\n    let second = f(x).1\n    return second@follow\n\n" +
            "func forward(x: ref/i32) -> ref/i32 during x\n    return f(x).1\n\nlet a: i32 = 7\nConsole.writeLine(\"\\(run(a@ref)) \\(forward(a@ref)@follow)\")\n";
        ScalarEmissionTest.EmitFixture("ResultPremiseResultOnly", valid, "7 7\n");

        var write = ResultOnly + "func run() -> i32\n    var local: i32 = 99\n    let second = f(local@ref).1\n    local = 5\n    return second@follow\n" + Main;
        var conflict = Assert.Single(DiagnosticCorpus.Check(write).Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.ComparisonLoanConflict_Kd), "local = 5"), (conflict.Code, Text(write, conflict.Span)));

        AssertOneRecordAtTheValue(ResultOnly + "func run(x: ref/i32) -> ref/i32 during x\n    let local: i32 = 99\n    let pair = f(local@ref)\n    return pair.1\n" + Main);
    }

    // SPEC 15.6.1, 15.6.5, 8.15.2 (PLAN G1945, G503; DECISIONS R7-M358): a definition assumes its result's pair layer well formed in the
    // layer's borrow cases, as an input's (WellFormedLayer): `Option<s/(ref/i32 during q) during static>` gives `q outlives static` where s
    // is ref, so the result Type has no record (decl, every, method, nested, and a pair target's own layer: pair-target, X-5 N3's H0) and
    // need's case proof reads it (slot). It is no premise of a case without the slot (every-i: e's Type needs it where s is owner), nor of
    // another Origin (slot-i: r2's), nor of the body's return (pair-target-i: `b outlives a`). A call's retention environment reads it by
    // the same walk (RetentionPremises): owner, ref and a caller's pair binder are accepted, and a write under the retained shared Loan
    // (keep-owner-i) and a finite Origin at `static` (keep-ref-i) keep their records. A comparison assumes its required result alike
    // (AddRequiredPremises): required's Origin contract is proven, leaving its conversion's own failure (SPEC 7.7.4: the inherited `s2/i32`
    // is not Owned) and its annotation's (15.6.1), and required-i's is not (its required result gives `p outlives p`). A plain layer
    // (plain) and a Closure literal's written result (closure-i, judged where it occurs, SPEC 15.3.4) are unchanged. Labels from SPEC
    // before the runs: `artifacts/units/rs-6h/labels.md`, `x5-n3/probes.txt`. Fail first: every row but plain and closure-i had a record at
    // the result Type (UnprovenOriginRelation_Kd), a removed false record on slot-i, every-i, pair-target-i, keep-owner-i, keep-ref-i and
    // required-i.
    public static TheoryData<string, string, string> PairLayerRows => new()
    {
        { "slot", NeedsSlot + "func f<s/T>(q: ref/i32, r: ref/i32) -> Option<s/(ref/i32 during q) during static>\n" + SlotBounds, string.Empty },
        { "slot-i", NeedsSlot + "func f<s/T>(q: ref/i32, r: ref/i32, r2: ref/i32) -> Option<s/(ref/i32 during r2) during static>\n" + SlotBounds, "UnprovenConstraint_Kd: need(h@move)" },
        { "decl", PairResult, string.Empty },
        { "every", "func f<s/T>(q: ref/i32) -> Option<s/(ref/i32 during q) during static>\n    s is ref\n    let e: Option<ref/(ref/i32 during q) during static> = .None\n    return .None\n", string.Empty },
        { "every-i", "func f<s/T>(q: ref/i32) -> Option<s/(ref/i32 during q) during static>\n    s is owner or ref\n    let e: Option<ref/(ref/i32 during q) during static> = .None\n    return .None\n", "UnprovenOriginRelation_Kd: let e: Option<ref/(ref/i32 during q) during static> = .None" },
        { "method", "struct M\n    public init() => ()\n    public func m<s/T>(self: ref/Self, q: ref/i32) -> Option<s/(ref/i32 during q) during static>\n        s is owner or ref\n        return .None\n", string.Empty },
        { "nested", "func f() -> i32\n    func g<s/T>(q: ref/i32) -> Option<s/(ref/i32 during q) during static>\n        s is owner or ref\n        return .None\n    return 0\n", string.Empty },
        { "pair-target", "func run<m/T>(value: m/(ref/i32 during b) during c) -> m/(ref/i32 during a) during c\n    m is owner or ref\n    origin b outlives a\n    return value@move\n", string.Empty },
        { "pair-target-i", "func run<m/T>(value: m/(ref/i32 during b) during c) -> m/(ref/i32 during a) during c\n    m is owner or ref\n    return value@move\n", "UnprovenOriginRelation_Kd: return value@move" },
        { "keep-owner", Keeps + "func k() -> i32\n    var x: i32 = 1\n    let r = f<owner/i32>(x@ref)\n    let y = x\n    use1(r)\n    return y\n", string.Empty },
        { "keep-owner-i", Keeps + "func k() -> i32\n    var x: i32 = 1\n    let r = f<owner/i32>(x@ref)\n    x = 2\n    use1(r)\n    return 0\n", "ComparisonLoanConflict_Kd: x = 2" },
        { "keep-ref", Keeps + "func k(g: ref/i32 during static) -> i32\n    let r = f<ref/i32>(g)\n    use1(r)\n    return 0\n", string.Empty },
        { "keep-ref-i", Keeps + "func k() -> i32\n    var x: i32 = 1\n    let r = f<ref/i32>(x@ref)\n    use1(r)\n    return 0\n", "UnsatisfiedOriginRelation_Kd: let r = f<ref/i32>(x@ref)" },
        { "keep-pair", Keeps + "func k<s2/U>(z: s2/U, g: ref/i32 during static) -> i32\n    s2 is owner or ref\n    let r = f<s2/i32>(g)\n    use1(r)\n    return 0\n", string.Empty },
        { "required", Required + "    let h: (ref/i32 during p) -> Option<s2/(ref/i32 during p) during static> = impl<s2/i32>\n    return 0\n", "UnprovenOriginRelation_Kd: let h: (ref/i32 during p) -> Option<s2/(ref/i32 during p) during static> = impl<s2/i32> | UnprovenConstraint_Kd: let h: (ref/i32 during p) -> Option<s2/(ref/i32 during p) during static> = impl<s2/i32>" },
        { "required-i", Required + "    let h: (ref/i32 during p) -> Option<s2/(ref/i32 during p) during p> = impl<s2/i32>\n    return 0\n", "UnprovenOriginContract_Kd: let h: (ref/i32 during p) -> Option<s2/(ref/i32 during p) during p> = impl<s2/i32>" },
        { "plain", "func need<T>(t: T) -> ()\n    T is Owned\nfunc f(q: ref/i32) -> Option<ref/(ref/i32 during q) during static>\n    need(q)\n    return .None\n", string.Empty },
        { "closure-i", "func f<s/T>(q: ref/i32) -> i32\n    s is owner or ref\n    let k = func [] () -> Option<s/(ref/i32 during q) during static> => .None\n    return 0\n", "UnprovenOriginRelation_Kd: let k = func [] () -> Option<s/(ref/i32 during q) during static> => .None" },
    };

    [Theory]
    [MemberData(nameof(PairLayerRows))]
    public void ADefinitionAssumesItsResultsPairLayerInItsBorrowCases(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + Main, records);

    [Trait("Purpose", "Allocation")]
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void WarmBindingOfResultPremiseCallsAllocatesNothing(int form)
    {
        var c = MinimalEmissionTest.Analyze(form switch
        {
            1 => ItemUses,
            2 => ResultOnly + "func forward(x: ref/i32) -> ref/i32 during x\n    return f(x).1\n\n" + FunctionPart,
            _ => Holder + PickRelated + PickInto + Pinned.Replace("    origin h.a outlives x\n", "    origin h.a outlives x\n    origin x outlives s\n", StringComparison.Ordinal) +
                "let value: i32 = 7\nlet h = Holder.init(item: value@ref)\nlet other: i32 = 3\nlet r = pickRelated(p: h@ref, q: other@ref)\nrequire r@follow@follow == 7 else => $abort(\"r\")\n",
        });
        Assert.True(c.Bind().IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            if (!c.Bind().IsComplete)
            {
                throw new InvalidOperationException("Result premise binding failed.");
            }
        }));
    }

    // R7-O1 H: A5's one record at `pair.1`, showing the Borrow that supplied its end (it was Binding's fit record there beside A5's twin
    // at the return statement, H5, H3b T50, R4-M108), and the Loan conflict at `local`'s end that the Tuple `pair` keeps (F-H1-1's
    // aggregate class, SPEC 15.6.5 rule W).
    private static void AssertOneRecordAtTheValue(string escape)
        => Assert.Equal(
            [(nameof(DiagnosticCode.ComparisonLoanConflict_Kd), "let local: i32 = 99", null), (nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd), "pair.1", "requires the borrow local@ref outlives x, which is false")],
            DiagnosticCorpus.Check(escape).Diagnostics.Select(x => (x.Code, Text(escape, x.Span), x.Label)));

    private static string Reference(string clause)
        => "func k(p: ref/i32 during e, o: ref/i32 during c) -> i32\n" + clause + "    " + Converted + "\n    return 0\n";

    private static string ClauseConformance(string clause, string item)
        => PairClause + Give + Slots + clause + $"    Self is K\n    associate K.Item is Option<D{{t}}>\n        origin t.a == a\n        origin t.b == {item}\n" + SlotFields +
            "    public func give(self: ref/Self) -> Option<D{r}>\n        origin r.a == a\n        origin r.b == b\n        return .None\n";

    private static string Inheriting(string contract, string member, string clause, string item)
        => PairClause + contract + "open struct Base {a, b}\n" + PairFields + "    public init(x: ref/i32 during a, y: ref/i32 during b)\n        self.x = x\n        self.y = y\n" + member +
            "struct S {a, b}: Base{h}\n    origin h.a == a\n    origin h.b == b\n" + clause + "    Self is K\n" + item + "    public init(x: ref/i32 during a, y: ref/i32 during b) : base(x, y) => ()\n";

    private static string Mixed(string clause)
        => Inheriting(
            "contract K\n    associate Item\n    func give(self: ref/Self, s: uniq/(ref/i32 during q), p: ref/Self.Item during q) -> Option<D{t}>\n        origin t.a == t.b\n        origin self outlives t.a\n        origin q outlives t.b\n",
            "    public func give(self: ref/Self, s: uniq/(ref/i32 during q), p: ref/(ref/i32 during b) during q) -> Option<D{r}>\n        origin r.a == a\n        origin r.b == q\n        return .None\n",
            clause,
            "    associate K.Item is ref/i32 during b\n");

    private static string InheritedGetter(string clause)
        => Inheriting(
            "contract K\n    property value: Option<ref/(ref/i32 during self) during self> has get\n",
            "    public computed value: Option<ref/(ref/i32 during a) during b>\n        get() -> Option<ref/(ref/i32 during a) during b> => .None\n",
            clause,
            string.Empty);

    private static string PairReference(string result, string required, string clause)
        => "func pick<s0/S0>(v: ref/i32 during a, p: uniq/(ref/i32 during z)) -> " + result + "\n    s0 is ref or uniq\n    p@follow = v\n    return .None\n" +
            "func k(o: ref/i32 during b, p: uniq/(ref/i32 during e), m: ref/i32 during q)\n    origin b outlives q\n    origin e outlives q\n" + clause +
            $"    let g: (ref/i32 during b, uniq/(ref/i32 during e)) -> {required} = pick<ref/i32 during static>\n";

    private static string PairInherited(string result, string clause)
        => Inheriting(
            "contract K\n    func give(self: ref/Self) -> Option<ref/(ref/i32 during self) during self>\n",
            $"    public func give(self: ref/Self) -> {result} => .None\n",
            clause,
            string.Empty).Replace("Base {a, b}\n", "Base<s/T> {a, b}\n    s is ref or uniq\n", StringComparison.Ordinal).Replace("Base{h}", "Base<ref/i32 during static>{h}", StringComparison.Ordinal);

    private static string Other(string text) => text.Replace("K", "L", StringComparison.Ordinal).Replace("give", "other", StringComparison.Ordinal);

    private static string Publishing(string conformances) => "struct S {a, b}\n" + conformances + PairFields;

    private static string GetterConformance(string clause)
        => "contract Src\n    associate Item\n    property value: Self.Item has get\n" + Slots + clause +
            "    Self is Src\n    associate Src.Item is (Option<ref/(ref/i32 during a) during d>, ref/i32 during b)\n" + SlotFields +
            "    public computed value: (Option<ref/(ref/i32 during a) during b>, ref/i32 during b)\n" +
            "        get() -> (Option<ref/(ref/i32 during a) during b>, ref/i32 during b) => (.None, self.x)\n";

    private static string Text(string source, SourceSpan? span) => span is { } value ? source.Substring(value.Start, value.Length) : string.Empty;
}
