// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// SPEC 15.3.6, 15.6.5 (PLAN G2973): a region whose candidate leaves out a bound that gives nothing outlives that candidate only where a reader takes the
// candidate as the region's value, and a nested body is told it only where the region has one.
public partial class LocalRegionInferenceTest
{
    private const string MatchY = "    match y\n        .Some(let z) => return c(z)\n        .None => return $abort(\"no\")\n";
    private const string Meet = "    var w: Option<D{m}> = .None\n    let x6: (Option<D{xx}>, Option<D during xx.s>) = (w, .Some(D.init(d)))\n";
    private const string ChainedMeet = "    var w: Option<D{m}> = .None\n    let w1 = w\n    let x6: (Option<D{xx}>, Option<D during xx.s>) = (w1, .Some(D.init(d)))\n";
    private const string MeetOfThree = "    var w: Option<D{m}> = .None\n    var w2: Option<D{m2}> = .None\n    let x6: (Option<D{xx}>, Option<D during xx.s>, Option<D during xx.s>) = (w, .Some(D.init(d)), w2)\n";
    private const string OwnerMeet = "    let a: Option<s/i32 during d> = .None\n    let w: (Option<D{m}>, Option<s/i32 during m.s>) = (.None, a@move)\n    let dd: Option<D during d> = .None\n    let x6: (Option<D{xx}>, Option<D during xx.s>) = (w.0, dd)\n";

    // Both stores give t's region a bound without a candidate that y outlives, beside its candidate x.
    private const string TakenPut = "    var t = x\n    put(t@uniq, y)\n";
    private const string TakenEnd = "    let g: Option<Dt{k}> = .None\n    let z: ref/i32 during k.s = y\n    var t = x\n";
    private const string TakenSlot = TakenEnd + "    t = z\n";

    private const string TakenTypes = "struct Dt {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\n" +
        "func put(slot: uniq/(ref/i32 during (a and b)), v: ref/i32 during (a and b)) -> ()\n    slot@follow = v\nfunc same(p: uniq/(ref/i32 during a), q: uniq/(ref/i32 during a)) -> () => ()\nfunc owned<X>(value: X) -> i32\n    X is Owned\n    return 0\n" +
        "func pick<X>(value: X, n: bool) -> i32\n    X is Owned\n    return 0\nfunc pick<X>(value: X, n: i32) -> i32 => 1\n";

    private const string ToldTypes = "struct Hook {input}\n    public let call: Option<(ref/i32 during input) -> i32>\n    public init() => self.call = .None\n" +
        "struct Conv {i, o}\n    public let call: (ref/i32 during i) -> ref/i32 during o\n    public init(call: (ref/i32 during i) -> ref/i32 during o) => self.call = call@move\n" +
        "struct Box {b}\n    public var v: ref/i32 during b\n    public init(v: ref/i32 during b) => self.v = v\n" +
        "func idc() -> Conv{k}\n    origin k.i outlives k.o\n    return Conv.init(func [] (y: ref/i32) -> ref/i32 during y => y)\n";

    // Without a premise the program has `records`; with `y outlives x` it has none. free-*: no reader takes t's candidate. leaves: t is given out at r, which y
    // does not outlive. The takers: a Closure, also one made before the store (15.6.5: "Statements after the nested body count"), and a
    // Constraint proof. not-chosen: the proof is another overload's, which the call does not choose; chosen: it is the call's own.
    // cycle, equal: the proof reads q, one variable with t (15.3.6), whose bound is the one left out (a native leak: 91 for 7 at O0).
    // Labels: blind .79 to .93, set 1225-m-yy (free-*, leaves).
    [Theory]
    [InlineData("free-put", "i32", "", TakenPut + "    return t@follow\n", "")]
    [InlineData("free-slot", "i32", "", TakenSlot + "    return t@follow\n", "")]
    [InlineData("leaves", "ref/i32 during r", "    origin x outlives r\n", TakenSlot + "    return t\n", "UnprovenOriginRelation_Kd: return t")]
    [InlineData("closure", "ref/i32 during x", "", TakenSlot + "    let d = func [t] () -> ref/i32 during x => t\n    return d()\n", "UnprovenOriginRelation_Kd: t = z")]
    [InlineData("closure-before", "ref/i32 during x", "", "    var t = x\n    let d = func [t] () -> ref/i32 during x => t\n    put(t@uniq, y)\n    return d()\n", "UnprovenOriginRelation_Kd: put(t@uniq, y)")]
    [InlineData("proof", "i32", "    origin x outlives static\n", TakenSlot + "    return owned(t)\n", "UnprovenOriginRelation_Kd: t = z")]
    [InlineData("cycle", "i32", "    origin x outlives static\n", TakenEnd + "    var q = t\n    t = z\n    q = t\n    t = q\n    return owned(q)\n", "UnprovenOriginRelation_Kd: t = z")]
    [InlineData("equal", "i32", "    origin x outlives static\n", TakenEnd + "    var q = t\n    same(t@uniq, q@uniq)\n    t = z\n    return owned(q)\n", "UnprovenOriginRelation_Kd: t = z")]
    [InlineData("chosen", "i32", "    origin x outlives static\n", TakenPut + "    return pick(t, true)\n", "UnprovenOriginRelation_Kd: put(t@uniq, y)")]
    [InlineData("not-chosen", "i32", "    origin x outlives static\n", TakenPut + "    return pick(t, 1)\n", "")]
    public void ARegionOutlivesItsCandidateWhereItIsTaken(string form, string result, string premise, string body, string records)
    {
        CompilationTestHelper.AssertRecordsAtLines($"{form}-i", Program(string.Empty), records);
        CompilationTestHelper.AssertRecordsAtLines($"{form}-v", Program("    origin y outlives x\n"), string.Empty);

        string Program(string more) => $"{TakenTypes}func mt(x: ref/i32, y: ref/i32, r: ref/i32) -> {result}\n{premise}{more}{body}public func main() => ()\n";
    }

    // y.input outlives the call's region a0, whose value is a where s is a borrow and which has none where s is an owner. So a nested body may be told that y.input
    // outlives a in the one case alone (a native leak: 91 for 7 at O0 and O2), and with a borrow in every case in all (-v). What a0 has beside a, of which nothing
    // is known: the region of a maker's result, in a local and in the call itself, and of a `.None` local.
    [Theory]
    [InlineData("maker", "wb: Conv{h}", "h.o", "    let e = idc()\n", "e@move", "    let c = func [h@move] (w: ref/i32 during y.input) -> ref/i32 during a => w\n    return c(p)\n")]
    [InlineData("inline", "wb: Conv{h}", "h.o", "", "idc()", "    let c = func [h@move] (w: ref/i32 during y.input) -> ref/i32 during a => w\n    return c(p)\n")]
    [InlineData("none", "wb: Option<ref/i32 during e0>", "e0", "    let b: Option<Box{y0}> = .None\n    let e: Option<ref/i32 during y0.b> = .None\n", "e", "    let u: ref/i32 during y.input = p\n    let c = func [u, h@move] () -> ref/i32 during a => u\n    return c()\n")]
    public void ANestedBodyIsToldACallsValueOnlyWhereItHasOne(string form, string parameter, string end, string locals, string argument, string use)
    {
        CompilationTestHelper.AssertRecordsAtLines($"{form}-i", Program("s/", "s/", "    s is owner or ref\n"), $"UnprovenOriginRelation_Kd: {use.Split('\n')[^3].Trim()}");
        CompilationTestHelper.AssertRecordsAtLines($"{form}-v", Program(string.Empty, "ref/", string.Empty), string.Empty);

        string Program(string layer, string spelled, string clause)
            => $"{ToldTypes}func mkh<{layer}U>(wa: {spelled}U during a0, {parameter}) -> Hook{{k}}\n{clause}    origin {end} outlives a0\n    origin k.input outlives a0\n    return Hook.init()\n" +
                $"func f<{layer}T>(p: ref/i32, wm: Option<{spelled}(ref/i32 during p) during a>, wa: {spelled}i32 during a) -> ref/i32 during a\n{clause}{locals}" +
                $"    var h: Hook{{y}} = mkh(wa@move, {argument})\n{use}public func main() => ()\n";
    }

    // h.o is a0, whose value is the maker's own region where s is an owner and a beside it where s is a borrow: the limit of the one case leaves the bound of every
    // case in the solution (8.15.2), so nothing more is asked of it. -i: p does not outlive r. Labels: blind VALID .90, .87 (`k-eo-let-let-{ret,ci}-v`).
    [Theory]
    [InlineData("result", "    return t\n")]
    [InlineData("closure", "    let c = func [t] () => t\n    return c()\n")]
    public void ALimitOfOneCaseLeavesTheBoundOfEveryCase(string form, string use)
    {
        CompilationTestHelper.AssertRecordsAtLines($"{form}-i", Program(string.Empty), "UnprovenOriginRelation_Kd: let t = join(p, wa@move, g@move, r)");
        CompilationTestHelper.AssertRecordsAtLines($"{form}-v", Program("    origin p outlives r\n"), string.Empty);

        string Program(string more)
            => $"{ToldTypes}func join<s2/U>(w: ref/i32 during p0, wa: s2/U during a0, wb: Conv{{h}}, z: ref/i32 during z0) -> ref/i32 during q\n    s2 is owner or ref\n" +
                "    origin p0 outlives h.i\n    origin h.o == a0\n    origin a0 outlives q\n    origin z0 outlives q\n    let c = wb.call@move\n    return c(w)\n" +
                $"func f<s/T>(p: ref/i32, wm: Option<s/(ref/i32 during p) during a>, wa: s/i32 during a, r: ref/i32) -> ref/i32 during r\n    s is owner or ref\n    origin a outlives r\n{more}" +
                $"    let g = idc()\n    let t = join(p, wa@move, g@move, r)\n{use}public func main() => ()\n";
    }

    // As above with nothing that says of p what the limit asks: h.o gives a0 nothing, so where s is a borrow a0 is the limit, which h.o, and so p, owes to
    // outlive (the owner's O-1126 (A)), as with `ref` written; with two limits in the case it is their meet, so either premise is enough.
    [Theory]
    [InlineData("a", "", "", "")]
    [InlineData("static", "", "", "")]
    [InlineData("a", ", wc: s2/U during a0", ", wc: s/i32 during c", ", wc@move")]
    [InlineData("c", ", wc: s2/U during a0", ", wc: s/i32 during a", ", wc@move")]
    public void ABoundOfEveryCaseThatGivesNothingOutlivesTheLimitOfOneCase(string limit, string parameter, string second, string argument)
    {
        CompilationTestHelper.AssertRecordsAtLines($"{limit}{second}-i", Program(string.Empty), $"UnprovenOriginRelation_Kd: return sink(p, wa@move{argument}, g@move)");
        CompilationTestHelper.AssertRecordsAtLines($"{limit}{second}-v", Program($"    origin p outlives {limit}\n"), string.Empty);

        string Program(string more)
            => $"{ToldTypes}func sink<s2/U>(w: ref/i32 during p0, wa: s2/U during a0{parameter}, wb: Conv{{h}}) -> i32\n    s2 is owner or ref\n    origin p0 outlives h.i\n    origin h.o == a0\n    return 7\n" +
                $"func f<s/T>(p: ref/i32, wa: s/i32 during {limit}{second}) -> i32\n    s is owner or ref\n{more}    let g = idc()\n    return sink(p, wa@move{argument}, g@move)\npublic func main() => ()\n";
    }

    // SPEC 8.15.2, 15.3.6, 15.6.4 step 3: such a relation is asked of the one value a0 has for every case. Asking it of each Origin that bounds a0, in the cases where
    // it does, loses a debt: `y outlives a` leaves y, or a chain up to it, out of that value, and where s is an owner y owes to outlive the callee's m.input, or z, the
    // whole of a0 there (wf, value, equal, result: native leaks, 91). a0 may be held by the result too (result). The twins that state it are valid and refused too (PLAN G834-b).
    [Theory]
    [InlineData("wf", "wy: ref/i32 during w0", "ref/i32 during m.input", "", "return sink(z, y, wa@move, g@move, wd@move)")]
    [InlineData("value", "wy: ref/i32 during w0", "ref/i32 during m.input", "", "let k = sink<s/i32>\n    return k(z, y, wa@move, g@move, wd@move)")]
    [InlineData("equal", "wp: ref/i32 during p0", "ref/i32 during m.input", "    origin p0 outlives h.i\n", "return sink(z, y, wa@move, g@move, wd@move)")]
    [InlineData("turn", "wl: u2/X during x0, wq: v2/W during x0", "u2/X during m.input", "    origin a0 outlives x0\n    origin x0 outlives m.input\n", "return sink(z, wl@move, wq@move, wa@move, g@move, wd@move)")]
    [InlineData("result", "wq: ref/i32", "Conv{r}", "    origin r.i == a0\n    origin r.o == m.input\n", "let k = sink(z, z@follow, wa@move, g@move, wd@move)\n    let c = k.call@ref\n    return c@follow(y)", "return c@follow(y)")] // SPEC 15.3.6: r.i is a0, wa's a where s is a borrow, and z's own bound where not, so the call holds and y fails where it is given to c (blind .88, 1225dz)
    public void ARelationIsAskedOfAFoldedVariablesWholeValue(string name, string input, string result, string relations, string body, string at = "(z, ")
        => CompilationTestHelper.AssertRecordsAtLines(name, FoldedVariable(name == "turn", input, result, relations, string.Empty, body), $"UnprovenOriginRelation_Kd: {body.Split('\n').First(x => x.Contains(at, StringComparison.Ordinal)).Trim()}");

    // SPEC 15.3.6, 15.6.5: a region of the `var` d (uniq), or of e, which a later call ties to d's (late), is an upper bound of a0 too. It has the candidate c.input, and in a0 it "stays
    // that variable, whose own candidate is read in turn", so what y owes to a0 "for each choice of one fixed or finite Origin per operand" it owes to a meet that holds c.input. The
    // premise that y outlives c.input proves it (-v); without the premise the read through d is not proven where s is an owner (-i). Labels, blind (b1225eg): late VALID .85,
    // uniq VALID .86, the twins INVALID .93.
    [Theory]
    [InlineData("late", "wk: uniq/Cell{t}", "    origin t.r outlives a0\n", "var e = Cell.init()\n    let n = sink(z, e@uniq, wa@move, g@move, wd@move)\n    let n0 = tie(d@uniq, e@uniq)\n    let c = d.call@ref\n    return c@follow(y)")]
    [InlineData("uniq", "wk: uniq/Conv{j}", "    origin j.i outlives a0\n", "let n = sink(z, d@uniq, wa@move, g@move, wd@move)\n    let c = d.call@ref\n    return c@follow(y)")]
    public void AFoldedVariablesValueReadsAVarRegionsCandidateInTurn(string name, string input, string relations, string body)
    {
        CompilationTestHelper.AssertRecordsAtLines($"{name}-v", FoldedVariable(false, input, "i32", relations, "    origin y outlives c.input\n", body), string.Empty);
        CompilationTestHelper.AssertRecordsAtLines($"{name}-i", FoldedVariable(false, input, "i32", relations, string.Empty, body), "UnprovenOriginRelation_Kd: return c@follow(y) | ...");
    }

    // SPEC 15.3.6 ("In a meet that is an upper bound, such an operand gives nothing as well: the other operands give the candidate"), 15.6.5: xx.s is the meet of d's region and w's,
    // which has no candidate, so what a later relation bounds xx.s by bounds d's region too, and the Closure may not read a value of xx.s as p. -i: n does not outlive e (native leak, 91).
    // Every program's twin that says so is valid. Labels: blind INVALID .78 to .93.
    [Theory]
    [InlineData("nv-np", Meet, "", "let c = func [y] (z: ref/i32 during xx.s) -> ref/i32 during e => z", "    let y: Option<ref/i32 during xx.s> = .Some(n)\n", MatchY)]
    [InlineData("na-own", OwnerMeet, "    let y: Option<ref/i32 during xx.s> = .Some(n)\n", "let c = func [y] (z: ref/i32 during xx.s) -> ref/i32 during e => z", "", MatchY)]
    [InlineData("u-arg2", Meet, "", "let k = func [x6] (z: ref/i32 during xx.s) -> ref/i32 during e => z", "", "    return k(n)\n")]
    [InlineData("u-ctor2", Meet, "    let b: D during xx.s = D.init(n)\n", "let c = func [x6] (z: D during xx.s) -> ref/i32 during e => z.v", "", "    return c(b)\n")]
    [InlineData("u-if2", Meet, "    let y: ref/i32 during xx.s = if e0@follow == 1 => n else => n\n", "let c = func [x6] (z: ref/i32 during xx.s) -> ref/i32 during e => z", "", "    return c(y)\n")]
    [InlineData("u-match", Meet, "    let y: Option<ref/i32 during xx.s> = match w\n        .Some(_) => .None\n        .None => .Some(n)\n", "let c = func [y] (z: ref/i32 during xx.s) -> ref/i32 during e => z", "", MatchY)]
    [InlineData("u-chain2", ChainedMeet, "", "let k = func [x6] (z: ref/i32 during xx.s) -> ref/i32 during e => z", "", "    return k(n)\n")]
    [InlineData("u-three", MeetOfThree, "    let y: Option<ref/i32 during xx.s> = .Some(n)\n", "let c = func [y] (z: ref/i32 during xx.s) -> ref/i32 during e => z", "", MatchY)]
    public void ABoundOfAMeetIsTheOneOperandsThatGives(string form, string meet, string use, string closure, string early, string end)
    {
        CompilationTestHelper.AssertRecordsAtLines($"{form}-i", Program(string.Empty), $"UnprovenOriginRelation_Kd: {closure}");
        CompilationTestHelper.AssertRecordsAtLines($"{form}-v", Program("    origin n outlives e\n"), string.Empty);

        string Program(string premise)
        {
            var generic = meet == OwnerMeet;
            return $"{CopyD}func leak{(generic ? "<s/T>" : string.Empty)}(p: ref/i32, {(generic ? "m0: s/T, " : string.Empty)}n: ref/i32, e0: ref/i32 during e) -> ref/i32 during e\n{(generic ? "    s is owner or ref\n" : string.Empty)}" +
                $"    origin p outlives e\n{premise}    var d = p\n{meet}{early}{use}    {closure}\n{end}public func main() => ()\n";
        }
    }

    // SPEC 8.15.2, 15.6.5 ("a relation on the Origin so obtained"): a meet that a relation names itself, `(t and b)`, is b's region alone in a case where t is b, so a later use there bounds b, whatever
    // the Closure's place (late). -i: n does not outlive e where s is an owner (blind INVALID .88 of `self`); -v says so. The same with `s is owner` alone (one).
    [Theory]
    [InlineData("self", "owner or ref", "(t and b)", "n", false)]
    [InlineData("one", "owner", "(t and b)", "n", false)]
    [InlineData("slots", "owner or ref", "(t and u)", "n", false)]
    [InlineData("var", "owner or ref", "(t and b)", "x", false)]
    [InlineData("late", "owner or ref", "(t and b)", "n", true)]
    public void AMeetThatIsOneRegionInACaseBoundsItThere(string form, string cases, string meet, string argument, bool late)
    {
        const string Closure = "let c = func [b] () -> ref/i32 during e => b";
        CompilationTestHelper.AssertRecordsAtLines($"{form}-i", Program(string.Empty), $"UnprovenOriginRelation_Kd: {Closure}");
        CompilationTestHelper.AssertRecordsAtLines($"{form}-v", Program("    origin n outlives e\n"), string.Empty);

        string Program(string premise)
            => "func g<s2/U>(x: Option<ref/i32 during q>, y: s2/U during q) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\n" +
                $"func k<s/T>(p: ref/i32, z: s/i32 during m, n: ref/i32) -> ref/i32 during e\n    s is {cases}\n    origin p outlives e\n    origin n outlives m\n{premise}    var b = p\n    var x = n\n" +
                $"{(late ? $"    {Closure}\n" : string.Empty)}    let t = g<s/i32>(.Some(b), z@move)\n    let u = t\n    let h: (ref/i32 during {meet}) -> i32 = use1\n    let r = h({argument})\n" +
                $"{(late ? string.Empty : $"    {Closure}\n")}    return c()\npublic func main() => ()\n";
    }

    // Where the other operand has a candidate too, "a meet on the right is never split": neither takes the bound, whether a later statement gives it (late, late2) or it is given in the same
    // case (only-v); and where none has one, the meet is read as recorded (none).
    [Theory]
    [InlineData("only-i", "    let c = func () -> ref/i32 during e => d\n    return c()\n", "UnprovenOriginRelation_Kd: let c = func () -> ref/i32 during e => d")]
    [InlineData("only-v", "    w = .Some(D.init(q))\n    let c = func () -> ref/i32 during e => d\n    return c()\n", "")]
    [InlineData("late-v", "    w = .Some(D.init(n))\n    return e0\n", "")]
    [InlineData("late2-v", "    w = .Some(D.init(q))\n    return e0\n", "")]
    public void ABoundOfAMeetOfWhichTwoOperandsGiveIsNoneOfEither(string form, string use, string records)
    {
        var program = $"{CopyD}func leak(p: ref/i32, n: ref/i32, q: ref/i32, e0: ref/i32 during e) -> ref/i32 during e\n    origin p outlives e\n    origin n outlives q\n    var d = p\n{Meet}" +
            $"    let y: Option<ref/i32 during xx.s> = .Some(n)\n{use}public func main() => ()\n";
        CompilationTestHelper.AssertRecordsAtLines(form, program, records);
    }

    // 15.4.4: a `let` slot bounds such an operand only once its declaration has published it: x2.s, which reads y.s's meet as its lower bound, is x1.s in the case owner and a where s is a borrow.
    // -i: a outlives b, so b, which x2.s is where s is an owner, does not outlive a; the written cases o and r are judged alike (8.15.2).
    [Theory]
    [InlineData("s", "s/i32 during a", "s/i32 during x0.s", "(s/i32 during a) -> s/i32 during a", "(s/i32 during x2.s) -> s/i32 during x2.s", "UnprovenOriginRelation_Kd: let e0: Option<ref/(ref/i32 during x2.s) during a> = .None")]
    [InlineData("o", "i32", "i32", "(i32) -> i32", "(i32) -> i32", "UnprovenOriginRelation_Kd: let e0: Option<ref/(ref/i32 during x2.s) during a> = .None")]
    [InlineData("r", "ref/i32 during a", "ref/i32 during x0.s", "(ref/i32 during a) -> ref/i32 during a", "(ref/i32 during x2.s) -> ref/i32 during x2.s", "")]
    public void ASlotStillDeclaredIsNoBoundOfTheMeetItReads(string form, string first, string firstSlot, string both, string bothSlot, string records)
    {
        var program = "struct C {s}\n    public let f: (ref/i32 during s) -> i32\n    public init(f: (ref/i32 during s) -> i32) => self.f = f@move\nstruct S {s}\n    Self is Copy\n    public let f: ref/i32 during s\n" +
            "    public init(f: ref/i32 during s) => self.f = f\nstruct D {s}\n    public let f: (ref/i32 during s) -> ref/i32 during s\n    public init(f: (ref/i32 during s) -> ref/i32 during s) => self.f = f@move\n" +
            $"func leak{(form == "s" ? "<s/T>(m0: s/T, " : "(")}na: ref/i32 during a, nb: ref/i32 during b, nc: ref/i32 during c, nm: ref/i32 during m) -> i32\n{(form == "s" ? "    s is owner or ref\n" : string.Empty)}" +
            $"    origin a outlives m\n    origin m outlives b\n    origin c outlives b\n    let j0: Option<{first}> = .None\n    let t0: (Option<S{{x0}}>, Option<{firstSlot}>) = (.None, j0@move)\n    let i1: Option<S during c> = .None\n" +
            "    let j1: Option<D during b> = .None\n    var t1: (Option<S{x1}>, Option<D during x1.s>) = (i1@move, j1@move)\n    let i: Option<S during (x0.s and x1.s)> = .None\n    let v: Option<S{y}> = i\n" +
            $"    let i2: Option<C during y.s> = .None\n    let j2: Option<{both}> = .None\n    let t2: (Option<C{{x2}}>, Option<{bothSlot}>) = (i2@move, j2@move)\n    let e0: Option<ref/(ref/i32 during x2.s) during a> = .None\n    return 1\npublic func main() => ()\n";
        CompilationTestHelper.AssertRecordsAtLines(form, program, records);
    }

    // SPEC 15.3.6 ("Lower bounds in an executable body"), 15.6.5 (PLAN G3212): c.s, contravariant, is read from below, with b among its lower bounds, and w proves its relation by `b == c.s`. But h.s
    // bounds r, which a reader takes as o, so c.s leads to o as well: no premise orders b and o, so c.s has no candidate and w no such premise (native leaks at O0 and O2: 99 for 7). With
    // `b outlives o` each is valid. What w proves counts, and not what it captures: with w unused, or handing out o's value alone, nothing is asked (captured-only; ClosureResultOriginTest's stated
    // rows). The end may be reached behind w, by w's target or beside it, through a second such region, or named by w's own input. Labels: blind INVALID .85 to .96, VALID .84 to .92, sets
    // 1225-m-tm and 1225-m-tt; own-, nested- and meet-of-two on the author's.
    [Theory]
    [InlineData("call", "let e0: Option<ref/(ref/i32 during c.s) during b> = .None\n    let e4: Option<ref/(ref/i32 during c.s) during h.s> = .None\n    let w = func [e4] (z: ref/i32 during b) -> ref/i32 during h.s => z\n    let q = w(b)", "var r = pk(o, .Some(q))\n    let get = func [r] () -> ref/i32 during o => r\n    return get()", "let w = func [e4] (z: ref/i32 during b) -> ref/i32 during h.s => z")]
    [InlineData("callable", "let e0: Option<ref/(ref/i32 during c.s) during b> = .None\n    let cv: (ref/i32 during c.s) -> ref/i32 during h.s = func (x: ref/i32 during c.s) -> ref/i32 during c.s => x\n    let w = func [cv@move] (z: ref/i32 during b) -> ref/i32 during h.s => cv(z)\n    let q = w(b)", "var r = pk(o, .Some(q))\n    let get = func [r] () -> ref/i32 during o => r\n    return get()", "let w = func [cv@move] (z: ref/i32 during b) -> ref/i32 during h.s => cv(z)")]
    [InlineData("through", "var mm: Option<C{m}> = .None\n    let e1: Option<ref/(ref/i32 during c.s) during m.s> = .None\n    let e2: Option<ref/(ref/i32 during m.s) during b> = .None\n    let e4: Option<ref/(ref/i32 during c.s) during h.s> = .None\n    let w = func [e4] (z: ref/i32 during b) -> ref/i32 during h.s => z\n    let q = w(b)", "var r = pk(o, .Some(q))\n    let get = func [r] () -> ref/i32 during o => r\n    return get()", "let w = func [e4] (z: ref/i32 during b) -> ref/i32 during h.s => z")]
    [InlineData("nested", "let e0: Option<ref/(ref/i32 during c.s) during b> = .None\n    let e4: Option<ref/(ref/i32 during c.s) during h.s> = .None\n    let w = func [e4] (z: ref/i32 during b) -> ref/i32 during h.s\n        let w2 = func [e4] (y: ref/i32 during b) -> ref/i32 during h.s => y\n        return w2(z)\n    let q = w(b)", "var r = pk(o, .Some(q))\n    let get = func [r] () -> ref/i32 during o => r\n    return get()", "let w2 = func [e4] (y: ref/i32 during b) -> ref/i32 during h.s => y")]
    [InlineData("source-without-a-value", "let e0: Option<ref/(ref/i32 during c.s) during b> = .None\n    let e4: Option<ref/(ref/i32 during c.s) during h.s> = .None\n    let d2: Option<D{h2}> = .None\n    let e5: Option<ref/(ref/i32 during h2.s) during b> = .None\n    let w = func [e4, e5] (z: ref/i32 during h2.s) -> ref/i32 during h.s => z\n    let q = w(b)", "var r = pk(o, .Some(q))\n    let get = func [r] () -> ref/i32 during o => r\n    return get()", "let w = func [e4, e5] (z: ref/i32 during h2.s) -> ref/i32 during h.s => z")]
    [InlineData("stored", "let e0: Option<ref/(ref/i32 during c.s) during b> = .None\n    let e4: Option<ref/(ref/i32 during c.s) during h.s> = .None\n    let w = func [e4] (z: ref/i32 during b, t: uniq/(ref/i32 during h.s)) => t@follow = z\n    var q: ref/i32 during h.s = o\n    w(b, q@uniq)", "var r = pk(o, .Some(q))\n    let get = func [r] () -> ref/i32 during o => r\n    return get()", "let w = func [e4] (z: ref/i32 during b, t: uniq/(ref/i32 during h.s)) => t@follow = z")]
    [InlineData("nested-meet-twice", "let e0: Option<ref/(ref/i32 during c.s) during b> = .None\n    let e4: Option<ref/(ref/i32 during c.s) during h.s> = .None\n    let f = func [e4] (z: ref/i32 during b) -> ref/i32 during h.s\n        var ii: Option<C{i}> = .None\n        let g = func [e4] (y: ref/i32 during b) -> ref/i32 during (i.s and h.s)\n            var jj: Option<C{j}> = .None\n            let w = func [e4] (x: ref/i32 during b) -> ref/i32 during (i.s and j.s and h.s) => x\n            return w(y)\n        return g(z)\n    let q = f(b)", "var r = pk(o, .Some(q))\n    let get = func [r] () -> ref/i32 during o => r\n    return get()", "let w = func [e4] (x: ref/i32 during b) -> ref/i32 during (i.s and j.s and h.s) => x")]
    [InlineData("meet-of-two", "let e0: Option<ref/(ref/i32 during c.s) during b> = .None\n    let e4: Option<ref/(ref/i32 during c.s) during h.s> = .None\n    var hx: Option<D{h2}> = .None\n    let e9: Option<ref/(ref/i32 during h2.s) during o> = .None\n    let w = func [e4] (z: ref/i32 during b) -> ref/i32 during (h.s and h2.s) => z\n    let q = w(b)", "var r = pk(o, .Some(q))\n    let get = func [r] () -> ref/i32 during o => r\n    return get()", "let w = func [e4] (z: ref/i32 during b) -> ref/i32 during (h.s and h2.s) => z")]
    [InlineData("fixed-target", "let e0: Option<ref/(ref/i32 during c.s) during b> = .None\n    let e4: Option<ref/(ref/i32 during c.s) during h.s> = .None\n    var rr: Option<D{r}> = .Some(D.init(o))\n    let e7: Option<ref/(ref/i32 during h.s) during r.s> = .None\n    let w = func [e4, e7] (z: ref/i32 during b) -> ref/i32 during o => z", "return w(b)", "let w = func [e4, e7] (z: ref/i32 during b) -> ref/i32 during o => z")]
    [InlineData("source-read-from-above", "let e0: Option<ref/(ref/i32 during c.s) during b> = .None\n    let e4: Option<ref/(ref/i32 during c.s) during h.s> = .None\n    var h2: Option<C{g}> = .None\n    var r2: Option<D{t}> = .Some(D.init(b))\n    let e5: Option<ref/(ref/i32 during g.s) during t.s> = .None\n    let w = func [e4, e5] (z: ref/i32 during g.s) -> ref/i32 during h.s => z\n    let zz: ref/i32 during g.s = b\n    let q = w(zz)", "var r = pk(o, .Some(q))\n    let get = func [r] () -> ref/i32 during o => r\n    return get()", "let w = func [e4, e5] (z: ref/i32 during g.s) -> ref/i32 during h.s => z")]
    [InlineData("own-input", "let e0: Option<ref/(ref/i32 during c.s) during b> = .None\n    let e4: Option<ref/(ref/i32 during c.s) during h.s> = .None\n    var rr: Option<D{r}> = .Some(D.init(o))\n    let e7: Option<ref/(ref/i32 during h.s) during r.s> = .None\n    let dr: D during r.s = D.init(o)\n    let w = func [e4] (z: ref/i32 during b, d: ref/D, e: Option<ref/(ref/i32 during h.s) during d.s>) -> ref/i32 during d.s => z\n    rr = .Some(D.init(w(b, dr@ref, e7)))", "let get = func [rr@move] () -> ref/i32 during o\n        match rr\n            .Some(let d) => return d.v\n            .None => return $abort(\"no\")\n    return get()", "let w = func [e4] (z: ref/i32 during b, d: ref/D, e: Option<ref/(ref/i32 during h.s) during d.s>) -> ref/i32 during d.s => z")]
    [InlineData("behind", "let e0: Option<ref/(ref/i32 during c.s) during b> = .None\n    let e4: Option<ref/(ref/i32 during c.s) during h.s> = .None\n    let w = func [e4] (z: ref/i32 during b) -> ref/i32 during h.s => z\n    let q = w(b)", "var r = o\n    let get = func [r] () -> ref/i32 during o => r\n    var r3 = o\n    r3 = q\n    let get3 = func [r3] () -> ref/i32 during o => r3\n    return get3()", "let w = func [e4] (z: ref/i32 during b) -> ref/i32 during h.s => z")]
    [InlineData("loop", "let e0: Option<ref/(ref/i32 during c.s) during b> = .None\n    let e4: Option<ref/(ref/i32 during c.s) during h.s> = .None\n    let w = func [e4] (z: ref/i32 during b) -> ref/i32 during h.s => z", "var r = o\n    var t = o\n    var i = 0\n    while i < 3\n        let get = func [t] () -> ref/i32 during o => t\n        r = get()\n        t = w(b)\n        i += 1\n    return r", "let w = func [e4] (z: ref/i32 during b) -> ref/i32 during h.s => z")]
    [InlineData("own-region", "let e0: Option<ref/(ref/i32 during c.s) during b> = .None\n    let e4: Option<ref/(ref/i32 during c.s) during h.s> = .None\n    let w = func [e4] (z: ref/i32 during c.s) -> ref/i32 during h.s => z@follow@ref\n    let q = w(b)", "var r = pk(o, .Some(q))\n    let get = func [r] () -> ref/i32 during o => r\n    return get()", "var r = pk(o, .Some(q))")]
    [InlineData("empty-result", "let e0: Option<ref/(ref/i32 during c.s) during b> = .None\n    let e4: Option<ref/(ref/i32 during c.s) during h.s> = .None\n    let w = func [e4] () -> Option<ref/(ref/i32 during b) during h.s> => .None\n    let e9 = w()\n    let w2 = func [e9] (z: ref/i32 during b) -> ref/i32 during h.s => z\n    let q = w2(b)", "var r = pk(o, .Some(q))\n    let get = func [r] () -> ref/i32 during o => r\n    return get()", "var r = pk(o, .Some(q))")]
    [InlineData("stated-equal", "var c2: Option<C{d}> = .None\n        origin d.s == b\n    let e9: Option<ref/(ref/i32 during d.s) during h.s> = .None\n    let w = func [e9] (z: ref/i32 during b) -> ref/i32 during h.s => z\n    let q = w(b)", "var r = pk(o, .Some(q))\n    let get = func [r] () -> ref/i32 during o => r\n    return get()", "var r = pk(o, .Some(q))")]
    public void WhatARegionReadFromBelowLeadsToIsOutlivedByItsValue(string form, string evidence, string body, string line)
    {
        CompilationTestHelper.AssertRecordsAtLines(form, Program(string.Empty), $"UnprovenOriginRelation_Kd: {line}");
        CompilationTestHelper.AssertRecordsAtLines($"{form}-v", Program("    origin b outlives o\n"), string.Empty);

        string Program(string premise) => FromBelow($"func k(b: ref/i32, o: ref/i32) -> ref/i32 during o\n{premise}", $"    {evidence}\n    {body}\n");
    }

    // The callable's own input names the region: its call asks it of b, and e7's Type of h.s, whose end is o. Label: blind INVALID .94, set 1225-m-uh.
    [Theory]
    [InlineData("", "UnprovenOriginRelation_Kd: let e7: Option<ref/(ref/i32 during h.s) during r.s> = .None | UnprovenOriginRelation_Kd: let w = func [e4, e7] (z: ref/i32 during c.s) -> ref/i32 during o => z")]
    [InlineData("    origin b outlives o\n", "")]
    public void ACalledClosureThatNamesTheRegionProvesNoMore(string premise, string records)
    {
        var body = "    let e0: Option<ref/(ref/i32 during c.s) during b> = .None\n    let e4: Option<ref/(ref/i32 during c.s) during h.s> = .None\n    var rr: Option<D{r}> = .Some(D.init(o))\n    let e7: Option<ref/(ref/i32 during h.s) during r.s> = .None\n" +
            "    let w = func [e4, e7] (z: ref/i32 during c.s) -> ref/i32 during o => z\n    return w(b)\n";
        CompilationTestHelper.AssertRecordsAtLines(premise, FromBelow($"func k(b: ref/i32, o: ref/i32) -> ref/i32 during o\n{premise}", body), records);
    }

    // d.s is c.s through a call, whose region c.s's bound b reaches before the call or behind it. Labels: blind INVALID .91 and .92, set 1225-m-uh.
    [Theory]
    [InlineData("before", "    {0}    {1}")]
    [InlineData("behind", "    {1}    {0}")]
    public void ARegionThatACallMakesOneWithAnotherHasItsBounds(string form, string order)
    {
        var body = string.Format(order, "let e0: Option<ref/(ref/i32 during c.s) during b> = .None\n", "let dd: Option<C{d}> = idc(cc@move)\n") +
            "    let e4: Option<ref/(ref/i32 during d.s) during h.s> = .None\n    let w = func [e4] (z: ref/i32 during b) -> ref/i32 during h.s => z\n    let q = w(b)\n    var r = pk(o, .Some(q))\n    let get = func [r] () -> ref/i32 during o => r\n    return get()\n";
        CompilationTestHelper.AssertRecordsAtLines(form, Program(string.Empty), "UnprovenOriginRelation_Kd: var r = pk(o, .Some(q))");
        CompilationTestHelper.AssertRecordsAtLines($"{form}-v", Program("    origin b outlives o\n"), string.Empty);

        string Program(string premise) => FromBelow($"func idc(c: Option<C{{x}}>) -> Option<C during x.s> => c@move\nfunc k(b: ref/i32, o: ref/i32) -> ref/i32 during o\n{premise}", body);
    }

    // Two such regions in a row: d.s has p and o, c.s has b and p. Labels: blind INVALID .95, set 1225-m-tt; the twin on the author's.
    [Theory]
    [InlineData("two-steps", "", "UnprovenOriginRelation_Kd: let w = func [e4, e7, f4] (z: ref/i32 during b) -> ref/i32 during g.s => z")]
    [InlineData("two-steps-v", "    origin b outlives p\n    origin p outlives o\n", "")]
    public void TwoRegionsReadFromBelowInARowEachHaveACandidate(string form, string premises, string records)
    {
        var body = "    var h2: Option<C{g}> = .None\n    var c2: Option<C{d}> = .None\n    let e0: Option<ref/(ref/i32 during c.s) during b> = .None\n    let e4: Option<ref/(ref/i32 during c.s) during h.s> = .None\n    var rr: Option<D{r}> = .Some(D.init(p))\n" +
            "    let e7: Option<ref/(ref/i32 during h.s) during r.s> = .None\n    let f0: Option<ref/(ref/i32 during d.s) during p> = .None\n    let f4: Option<ref/(ref/i32 during d.s) during g.s> = .None\n    let w = func [e4, e7, f4] (z: ref/i32 during b) -> ref/i32 during g.s => z\n" +
            "    let q = w(b)\n    var r = pk(o, .Some(q))\n    let get = func [r] () -> ref/i32 during o => r\n    return get()\n";
        CompilationTestHelper.AssertRecordsAtLines(form, FromBelow($"func k(b: ref/i32, o: ref/i32, p: ref/i32) -> ref/i32 during o\n{premises}", body), records);
    }

    // A body further out: f reads d.s of k as b only where k shows it, and without that f does not show `b outlives g.s` for its own c.s, so w's relation in f falls too. Labels: the author's.
    [Theory]
    [InlineData("", "UnprovenOriginRelation_Kd: let w = func [e4] (z: ref/i32 during b) -> ref/i32 during h.s => z")]
    [InlineData("    origin b outlives o\n", "")]
    public void ABodyShowsARegionsCandidateByWhatTheBodiesAroundItShow(string premise, string records)
    {
        var body = "    var gg: Option<C{g}> = .None\n    var dd: Option<C{d}> = .None\n    let u0: Option<ref/(ref/i32 during d.s) during b> = .None\n    let u4: Option<ref/(ref/i32 during d.s) during g.s> = .None\n    let m: ref/i32 during g.s = o\n" +
            "    let f = func [u4, b, m] () -> ref/i32 during g.s\n        var hh: Option<C{h}> = .None\n        var cc: Option<C{c}> = .None\n        let e0: Option<ref/(ref/i32 during c.s) during b> = .None\n        let e4: Option<ref/(ref/i32 during c.s) during h.s> = .None\n" +
            "        let w = func [e4] (z: ref/i32 during b) -> ref/i32 during h.s => z\n        let q = w(b)\n        var r = pk(m, .Some(q))\n        let get = func [r] () -> ref/i32 during g.s => r\n        return get()\n" +
            "    var r2 = pk(o, .Some(f()))\n    let get2 = func [r2] () -> ref/i32 during o => r2\n    return get2()\n";
        CompilationTestHelper.AssertRecordsAtLines(premise, FromBelow($"func k(b: ref/i32, o: ref/i32) -> ref/i32 during o\n{premise}", body, string.Empty), records);
    }

    // A meet gives a lower bound once for each choice of an end per operand, and h.s reaches none, so (h.s and o) and (h.s and p) give c.s none; an inferred result's Origin is none either.
    // Label: blind VALID .84, set 1225-m-tt.
    [Fact]
    public void AMeetWithAnOperandThatReachesNoEndIsNoLowerBound()
    {
        var body = "    let f = func [o, b, p] ()\n        var hh: Option<C{h}> = .None\n        let tt: Option<C{t}> = .None\n            origin t.s outlives h.s\n        var cc: Option<C{c}> = .None\n" +
            "        let e0: Option<ref/(ref/i32 during c.s) during b> = .None\n        let e4: Option<ref/(ref/i32 during c.s) during t.s> = .None\n        let w = func [e4] (z: ref/i32 during b) -> ref/i32 during t.s => z\n        let r = w(b)\n" +
            "        let r2: ref/i32 during (h.s and o) = r\n        return func [r2] (s: uniq/(ref/i32 during (h.s and o)), u: uniq/(ref/i32 during (h.s and p))) => s@follow = r2\n" +
            "    let g = f@move()\n    var x: ref/i32 = o\n    var y: ref/i32 = p\n    g(x@uniq, y@uniq)\n    return x\n";
        CompilationTestHelper.AssertRecordsAtLines("choices", FromBelow("func k(b: ref/i32, o: ref/i32, p: ref/i32) -> ref/i32 during o\n    origin b outlives o\n    origin b outlives p\n", body, string.Empty), string.Empty);
    }

    [Fact]
    public void WhatANestedBodyOnlyCapturesFormsNoRelation()
    {
        var body = "    let e0: Option<ref/(ref/i32 during c.s) during b> = .None\n    let e4: Option<ref/(ref/i32 during c.s) during h.s> = .None\n    let w = func [e4] () -> i32 => 1\n    let g: ref/i32 during h.s = q\n    var r = pk(o, .Some(g))\n    let get = func [r] () -> ref/i32 during o => r\n    return get()\n";
        CompilationTestHelper.AssertRecordsAtLines("captured-only", FromBelow("func k(b: ref/i32, o: ref/i32, q: ref/i32) -> ref/i32 during o\n    origin q outlives o\n", body), string.Empty);
    }

    // As above for a Constraint proof (15.2.3): the erased Closure is Owned, so r is read as `static`, and h.s leads there.
    [Theory]
    [InlineData("", "UnprovenOriginRelation_Kd: let w = func [e4] (z: ref/i32 during b) -> ref/i32 during h.s => z")]
    [InlineData("    origin b outlives static\n", "")]
    public void WhatARegionReadFromBelowLeadsToByAProofIsOutlivedByItsValue(string premise, string records)
    {
        var body = "    let e0: Option<ref/(ref/i32 during c.s) during b> = .None\n    let e4: Option<ref/(ref/i32 during c.s) during h.s> = .None\n    let w = func [e4] (z: ref/i32 during b) -> ref/i32 during h.s => z\n    let q = w(b)\n    var r = o\n    r = .Some(q)\n" +
            "    return func [r] () -> i32\n        match r\n            .Some(let x) => return x@follow\n            .None => return 0\n";
        CompilationTestHelper.AssertRecordsAtLines(premise, FromBelow($"func k(b: ref/i32, o: Option<ref/i32 during static>) -> () -> i32\n{premise}", body), records);
    }

    // d reads x.s as k, and x.s leads to (o.s and t) as well; nothing reads o.s as its candidate q, so o.s reaches no end and the meet gives none. Label: blind VALID .79 (hcown-v).
    [Fact]
    public void AMeetWithARegionThatNoReaderTakesIsNoLowerBound()
    {
        var body = "    var h: Option<C{x}> = .None\n    var g: (Option<C{w}>, Option<ref/(ref/i32 during w.s) during q>) = (.None, .None)\n    var m: Option<D{o}> = .None\n" +
            "    let e0: Option<ref/(ref/i32 during w.s) during o.s> = .None\n    let e1: Option<ref/(ref/i32 during x.s) during (o.s and t)> = .None\n" +
            "    let e2: Option<ref/(ref/i32 during x.s) during k> = .None\n    let d = func [h@move] (w1: ref/i32 during k) -> ref/i32 during x.s => w1\n    return 0\n";
        CompilationTestHelper.AssertRecordsAtLines("untaken-meet", FromBelow("func f(q: ref/i32, t: ref/i32, k: ref/i32) -> i32\n", body, string.Empty), string.Empty);
    }

    // A program over C, contravariant, and D, covariant, with the regions h.s and c.s of two `.None` locals.
    private static string FromBelow(string head, string body, string regions = "    var hh: Option<C{h}> = .None\n    var cc: Option<C{c}> = .None\n")
        => "struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\n" +
            "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\n" +
            "func pk(own: ref/i32 during a, other: Option<ref/i32 during c>) -> ref/i32 during (a and c)\n    match other\n        .Some(let x) => return x\n        .None => return own\n" +
            $"{head}{regions}{body}public func main() => ()\n";

    // A generic f that calls sink, whose a0 bounds its w0 and is outlived by its m.input, with y's borrow, which outlives a alone.
    private static string FoldedVariable(bool turn, string input, string result, string relations, string premise, string body)
        => $"{ToldTypes}struct Cell {{r}}\n    public var v: Option<ref/i32 during r>\n    public init() => self.v = .None\nfunc tie(wk: uniq/Conv{{j}}, wt: uniq/Cell{{t}}) -> i32\n    origin j.i outlives t.r\n    return 1\n" +
            $"func sink<s2/U{(turn ? ", u2/X, v2/W" : string.Empty)}>(wz: ref/(ref/i32 during w0) during a0, {input}, wa: s2/U during a0, wb: Conv{{h}}, wd: Hook{{m}}) -> {result}\n    s2 is owner or ref\n{(turn ? "    u2 is owner or ref\n    v2 is owner or ref\n" : string.Empty)}" +
            $"    origin h.o == a0\n    origin a0 outlives m.input\n{relations}    return $abort(\"no\")\n" +
            $"func f<s/T{(turn ? ", u/X, v/W" : string.Empty)}>(z: ref/(ref/i32 during w), y: ref/i32, wa: s/i32 during a, wm: Option<s/(ref/i32 during a) during c.input>, wd: Hook{{c}}{(turn ? ", wl: u/i32 during l, wq: v/i32 during static" : string.Empty)}) -> " +
            $"{(turn ? "u/i32" : "ref/i32")} during c.input\n    s is owner or ref\n{(turn ? "    u is owner or ref\n    v is owner or ref\n    origin l outlives a\n" : string.Empty)}    origin z outlives c.input\n    origin y outlives a\n{premise}" +
            $"    let g = idc()\n    var d = idc()\n    {body}\npublic func main() => ()\n";
}
