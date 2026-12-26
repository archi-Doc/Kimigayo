// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// The occurrence of a receiver's Type that a call opens (Binding.OpenOccurrence) and an argument that is bound before its call (PLAN G3250, G834, G2252).
public partial class CallOriginRelationTest
{
    // SPEC 15.6.4 steps 1 and 3, 15.6.1, 10.8, 13.3.4 (the owner's O-1201): one contract as a method, as a function that writes the receiver's Type out, and as an
    // operator, whose literal is bound before its call, has one verdict. Each Origin of the receiver's Type is a region of the call, which the receiver
    // and the argument bound: -v uses the result at a shorter end than both, -i at the receiver's own. clause: the Type's own clause relates two of its
    // Origins. condition: a condition of its conformance does, and bounds its own Origin (own, argument); inside a Type argument it bounds none (the
    // owner's O-983; held-i). abstract: the provider holds a Type parameter. result: the Origin stands in the result of a Function Type. layers: the
    // receiver is a borrow of a borrow, which presents the Type it reaches; its Loan holds n while the result is used.
    [Theory]
    [InlineData("clause-v", "clause", "(v: ref/PP{k}, n: ref/i32 during c) -> ref/i32 during (k.a and k.b and c)\n    return CALL\n", "(n, 2)", "")]
    [InlineData("clause-i", "clause", "(v: ref/PP{k}, n: ref/i32 during c) -> ref/i32 during k.b\n    return CALL\n", "(n, 2)", "UnprovenOriginRelation_Kd: return CALL")]
    [InlineData("own-v", "own", "(v: ref/CF{k}, n: ref/i32 during c) -> ()\n    origin k.a outlives k.b\n    let r = CALL\n", "(n, 2)", "")]
    [InlineData("own-i", "own", "(v: ref/CF{k}, n: ref/i32 during c) -> Option<ref/(ref/i32 during k.a) during k.b>\n    origin k.a outlives k.b\n    return CALL\n", "(n, 2)", "UnprovenOriginRelation_Kd: return CALL")]
    [InlineData("argument-v", "argument", "(v: ref/CG<ref/i32 during t>{k}, n: ref/i32 during c) -> ()\n    origin t outlives k.b\n    let r = CALL\n", "(n, 2)", "")]
    [InlineData("argument-i", "argument", "(v: ref/CG<ref/i32 during t>{k}, n: ref/i32 during c) -> Option<ref/(ref/i32 during t) during k.b>\n    origin t outlives k.b\n    return CALL\n", "(n, 2)", "UnprovenOriginRelation_Kd: return CALL")]
    [InlineData("held-v", "held", "(v: ref/Sh<Pr{h}>, x: Pr{k}, na: ref/i32 during a, nb: ref/i32 during b) -> ()\n    origin h.a == a\n    origin h.b == b\n    origin k.a == a\n    origin k.b == b\n    origin a outlives b\n    let r = CALL\n", "(x, 2)", "")]
    [InlineData("held-i", "held", "(v: ref/Sh<Pr{h}>, x: Pr{k}, na: ref/i32 during a, nb: ref/i32 during b, nc: ref/i32 during c) -> ()\n    origin h.a == a\n    origin h.b == b\n    origin k.a == c\n    origin k.b == b\n    origin a outlives b\n    let r = CALL\n", "(x, 2)", "UnprovenOriginRelation_Kd: let r = CALL")]
    [InlineData("abstract-v", "abstract", "<T>(v: ref/(GK<T> during p), t: T) -> i32\n    let a = 1\n    let r = CALL\n    return r@follow\n", "(a@ref, t@move)", "")]
    [InlineData("abstract-i", "abstract", "<T>(v: ref/(GK<T> during p), t: T) -> ref/i32 during p\n    let a = 1\n    return CALL\n", "(a@ref, t@move)", "UnsatisfiedOriginRelation_Kd: return CALL")]
    [InlineData("result-v", "result", "(v: ref/BK<() -> ref/i32 during a>, h: () -> ref/i32 during c, oa: ref/i32 during a, oc: ref/i32 during c) -> Option<() -> ref/i32 during (a and c)>\n    return CALL\n", "(h@move, 2)", "")]
    [InlineData("result-i", "result", "(v: ref/BK<() -> ref/i32 during a>, h: () -> ref/i32 during c, oa: ref/i32 during a, oc: ref/i32 during c) -> Option<() -> ref/i32 during a>\n    return CALL\n", "(h@move, 2)", "UnprovenOriginContract_Kd: return CALL")]
    [InlineData("layers-v", "layers", "() -> i32\n    var n = 1\n    var a = 2\n    let k = CC.init(n@ref)\n    let u = k@ref\n    let v = u@ref\n    let r = CALL\n    let q = r@follow\n    n = 5\n    return q + n\n", "(a@ref, 2)", "")]
    [InlineData("layers-i", "layers", "() -> i32\n    var n = 1\n    var a = 2\n    let k = CC.init(n@ref)\n    let u = k@ref\n    let v = u@ref\n    let r = CALL\n    n = 5\n    return r@follow\n", "(a@ref, 2)", "ComparisonLoanConflict_Kd: n = 5")]
    public void AMethodAFunctionAndAnOperatorOpenTheReceiversTypeAlike(string form, string types, string body, string literal, string records)
    {
        foreach (var call in new[] { $"v.see({literal})", $"seeF(v, {literal})", $"v + {literal}" })
        {
            var text = body.Replace("CALL", call, StringComparison.Ordinal);
            CompilationTestHelper.AssertRecordsAtLines($"{form}: {call}", Provider(types) + "func f" + text + Main, records.Replace("CALL", call, StringComparison.Ordinal));
        }
    }

    // SPEC 15.6.4 step 3, 15.6.1, 8.2.3: a clause of the receiver's Type that compares two whole Types, a Callable bound or a Type identity, relates two slots of the Type, regions
    // of the call. A Callable bound leaves the relation to the calling body, which judges it as its own and passes the Loan of `a` from the argument to the result (-i), also in the
    // function, where the value's slots are regions (`var`); an identity makes the two slots one. Between fixed Origins an identity's result lives as long as both (-fixed-v) and no longer.
    [Theory]
    [InlineData("callable-let-v", "mapped", "() -> i32\n    var n = 1\n    var a = 2\n    let p = n@ref\n    let k = MP.init(keep, .Some(p), .Some(n@ref))\n    let v = k@ref\n    let r = CALL\n    let q = r@follow\n    a = 5\n    return q + a\n", "v.see((a@ref, 2))|v + (a@ref, 2)", "")]
    [InlineData("callable-let-i", "mapped", "() -> i32\n    var n = 1\n    var a = 2\n    let p = n@ref\n    let k = MP.init(keep, .Some(p), .Some(n@ref))\n    let v = k@ref\n    let r = CALL\n    a = 5\n    return r@follow\n", "v.see((a@ref, 2))|v + (a@ref, 2)", "ComparisonLoanConflict_Kd: a = 5")]
    [InlineData("callable-var-v", "mapped", "() -> i32\n    var n = 1\n    var a = 2\n    let p = n@ref\n    var k = MP.init(keep, .Some(p), .Some(n@ref))\n    let v = k@ref\n    let r = CALL\n    let q = r@follow\n    a = 5\n    return q + a\n", "v.see((a@ref, 2))|seeF(v, (a@ref, 2))", "")]
    [InlineData("callable-var-i", "mapped", "() -> i32\n    var n = 1\n    var a = 2\n    let p = n@ref\n    var k = MP.init(keep, .Some(p), .Some(n@ref))\n    let v = k@ref\n    let r = CALL\n    a = 5\n    return r@follow\n", "v.see((a@ref, 2))|seeF(v, (a@ref, 2))", "ComparisonLoanConflict_Kd: a = 5")]
    [InlineData("identity-v", "identity", "() -> i32\n    var n = 1\n    var a = 2\n    let p = n@ref\n    let k = ZI.init(It.init(p), p)\n    let v = k@ref\n    let r = CALL\n    let q = r@follow\n    a = 5\n    return q + a\n", "v.see((a@ref, 2))|v + (a@ref, 2)", "")]
    [InlineData("identity-i", "identity", "() -> i32\n    var n = 1\n    var a = 2\n    let p = n@ref\n    let k = ZI.init(It.init(p), p)\n    let v = k@ref\n    let r = CALL\n    a = 5\n    return r@follow\n", "v.see((a@ref, 2))|v + (a@ref, 2)", "ComparisonLoanConflict_Kd: a = 5")]
    [InlineData("identity-fixed-v", "identity", "(v: ref/ZI<It during a, ref/i32 during a>, n: ref/i32 during c) -> ref/i32 during (a and c)\n    return CALL\n", "v.see((n, 2))|v + (n, 2)", "")]
    [InlineData("identity-fixed-i", "identity", "(v: ref/ZI<It during a, ref/i32 during a>, n: ref/i32 during c) -> ref/i32 during a\n    return CALL\n", "v.see((n, 2))|v + (n, 2)", "UnprovenOriginRelation_Kd: return CALL")]
    [InlineData("callable-fixed-i", "mapped", "(v: ref/MP<(ref/i32 during a) -> ref/i32 during a, ref/i32 during a, ref/i32 during a>, n: ref/i32 during c) -> ref/i32 during a\n    return CALL\n", "v.see((n, 2))|v + (n, 2)", "UnprovenOriginRelation_Kd: return CALL")]
    public void AClauseOverWholeTypesLeavesItsRelationsToTheBody(string form, string types, string body, string calls, string records)
    {
        foreach (var call in calls.Split('|'))
        {
            CompilationTestHelper.AssertRecordsAtLines($"{form}: {call}", Provider(types) + "func f" + body.Replace("CALL", call, StringComparison.Ordinal) + Main, records.Replace("CALL", call, StringComparison.Ordinal));
        }
    }

    // SPEC 15.6.4 step 1, 15.2.1 (PLAN G2252): a slot of a method's own Type is a fresh region of the call, not the receiver's Origin.
    [Theory]
    [InlineData("method-v", true, "r0.pick(o, p)", "")]
    [InlineData("function-v", true, "pick(r0, o, p)", "")]
    [InlineData("method-i", false, "r0.pick(o, p)", "UnprovenOriginRelation_Kd: return r0.pick(o, p)")]
    [InlineData("function-i", false, "pick(r0, o, p)", "UnprovenOriginRelation_Kd: return pick(r0, o, p)")]
    public void ASlotOfAMethodsTypeIsARegionOfTheCall(string form, bool held, string call, string records)
    {
        var program =
            "struct Rc {a}\n    public let q9: ref/i32 during a\n    public init(q9: ref/i32 during a) => self.q9 = q9\n" +
            "    public func pick(self: ref/Self during z, v: ref/i32 during a, p: ref/i32 during z) -> ref/i32 during z\n        return v\n" +
            "func pick(self0: ref/(Rc during a) during z, v: ref/i32 during a, p: ref/i32 during z) -> ref/i32 during z\n    return v\n" +
            $"func carry(o: ref/i32 during b, p: ref/i32 during e, r0: ref/(Rc during m) during e) -> ref/i32 during e\n{(held ? "    origin b outlives e\n" : string.Empty)}    return {call}\n" + Main;
        CompilationTestHelper.AssertRecordsAtLines(form, program, records);
    }

    // SPEC 15.3.6, 15.6.4 steps 1 and 3: a relation that a method states between two slots of its own Type bounds the region of the second by the first's, with no
    // argument beside the receiver, as in a function: h.a and h.b are unrelated, so the result lives as long as both (call-v, both-v) and no longer (own-i).
    [Theory]
    [InlineData("call-v", "()\n    let r = CALL\n", "")]
    [InlineData("both-v", "ref/i32 during (h.a and h.b)\n    return CALL\n", "")]
    [InlineData("own-i", "ref/i32 during h.b\n    return CALL\n", "UnprovenOriginRelation_Kd: return CALL")]
    public void ARelationThatAMethodStatesBoundsASlotByAnother(string form, string body, string records)
    {
        foreach (var call in new[] { "v.least()", "least(v)" })
        {
            var program =
                "struct Sh {a, b}\n    public let x: ref/i32 during a\n    public let y: ref/i32 during b\n    public init(x: ref/i32 during a, y: ref/i32 during b)\n        self.x = x\n        self.y = y\n" +
                "    public func least(self: ref/Self) -> ref/i32 during b\n        origin a outlives b\n        return self.y\n" +
                "func least(v: ref/Sh{k}) -> ref/i32 during k.b\n    origin k.a outlives k.b\n    return v.y\n" +
                "func f(v: ref/Sh{h}) -> " + body.Replace("CALL", call, StringComparison.Ordinal) + Main;
            CompilationTestHelper.AssertRecordsAtLines($"{form}: {call}", program, records.Replace("CALL", call, StringComparison.Ordinal));
        }
    }

    // SPEC 15.3.6, 15.6.4 step 1, 15.6.5: a slot of the receiver's Type at a contravariant position is a region of the call too, bounded from below by the receiver and
    // by each argument that names it. two: it takes the lower bound that outlives the other. chain: of a and c neither does, and x must outlive the slot, so
    // both chains are judged. both: T at two variances is invariant, so its Origin stays the receiver's. uniq: so does each Origin behind an exclusive receiver.
    [Theory]
    [InlineData("two-v", "h", "    origin c outlives a\n", "v.see((h@move, 2))|seeF(v, (h@move, 2))|v + (h@move, 2)", "")]
    [InlineData("chain-v", "hx", "    origin q outlives a\n    origin q outlives c\n", "v.call(h@move, x)|callF(v, h@move, x)", "")]
    [InlineData("chain-a-i", "hx", "    origin q outlives c\n", "v.call(h@move, x)|callF(v, h@move, x)", "UnprovenOriginRelation_Kd")]
    [InlineData("chain-c-i", "hx", "    origin q outlives a\n", "v.call(h@move, x)", "UnprovenOriginRelation_Kd")]
    [InlineData("chain-c-f-i", "hx", "    origin q outlives a\n", "callF(v, h@move, x)", "UnprovenOriginContract_Kd")]
    [InlineData("both-v", "n", "    origin c outlives a\n", "v.see((n, 2))|seeV(v, (n, 2))|v + (n, 2)", "")]
    [InlineData("both-i", "n", "    origin a outlives c\n", "v.see((n, 2))|seeV(v, (n, 2))|v + (n, 2)", "UnprovenOriginRelation_Kd")]
    [InlineData("uniq-v", "u", "    origin a outlives c\n", "v.put(h@move)|putF(v, h@move)", "")]
    [InlineData("uniq-i", "u", "    origin c outlives a\n", "v.put(h@move)|putF(v, h@move)", "UnprovenOriginContract_Kd")]
    public void AContravariantSlotOfTheReceiversTypeIsARegionOfTheCall(string form, string inputs, string relations, string calls, string code)
    {
        const string Reader = "(ref/i32 during c) -> i32, oa: ref/i32 during a, oc: ref/i32 during c";
        var parameters = inputs switch
        {
            "h" => "v: ref/(FN during a), h: " + Reader,
            "hx" => "v: ref/(FN during a), x: ref/i32 during q, h: " + Reader,
            "u" => "v: uniq/(FN during a), h: " + Reader,
            _ => "v: ref/BV<ref/i32 during a>, n: ref/i32 during c",
        };
        foreach (var call in calls.Split('|'))
        {
            var program = Provider("reader") + $"func f({parameters}) -> {(inputs == "u" ? "()" : "i32")}\n{relations}    {(inputs == "u" ? string.Empty : "return ")}{call}\n" + Main;
            CompilationTestHelper.AssertRecordsAtLines($"{form}: {call}", program, code.Length == 0 ? code : $"{code}: {(inputs == "u" ? string.Empty : "return ")}{call}");
        }
    }

    // SPEC 13.3.4, 15.6.4: a condition of a provider's conformance over the Origins of a construction's own regions, of a value in a body (let) and
    // of Borrows of its locals (local). Fail first: the let was TypeMismatch_Kd; the local was InternalInvariant_Kd until W-666.
    [Theory]
    [InlineData("let", "func f(x: ref/i32 during a, y: ref/i32 during b, n: ref/i32 during a) -> ref/i32 during b\n    origin a outlives b\n    let v = PP.init(x, y)\n    let t = (n, 2)\n    return v + t\n" + Main)]
    [InlineData("local", "public func main()\n    let x = 1\n    let y = 2\n    let v = PP.init(x@ref, y@ref)\n    let t = (x@ref, 2)\n    let r = v + t\n")]
    public void AProviderThatABodyConstructsMeetsItsConditions(string form, string program)
        => CompilationTestHelper.AssertRecordsAtLines(form, Provider("clause") + program, string.Empty);

    // SPEC 8.6.1, 8.6.4, 10.7: a conformance whose reference holds a Function Type with a per-call Origin is the one that its requirement call names, by a premise
    // and as an operator, whatever Origins the call opened (Binding.InstanceContract). Fail first: InternalInvariant_Kd, and CheckFaulted_Kd for the operator.
    [Theory]
    [InlineData("premise", "contract Ap<F>\n    func ap(self: ref/Self, x: i32) -> i32\nstruct S\n    Self is Ap<(ref/i32) -> i32>\n    public let i: i32\n    public init(i: i32) => self.i = i\n    public func ap(self: ref/Self, x: i32) -> i32 => self.i + x\nfunc go<T>(t: ref/T) -> i32\n    T is Ap<(ref/i32) -> i32>\n    return t.ap(5)\nfunc f(s: ref/S) -> i32 => go(s)\n")]
    [InlineData("operator", "struct S\n    Self is Addable<((ref/i32) -> i32, i32)>\n    associate Output is i32\n    public let i: i32\n    public init(i: i32) => self.i = i\n    public func added(self: ref/Self, right: ref/((ref/i32) -> i32, i32)) -> i32 => (right.0)(self.i@ref) + right.1\nfunc f(s: ref/S) -> i32 => s + (func (x: ref/i32) => x@follow, 5)\n")]
    public void AReferenceThatHoldsAPerCallOriginNamesItsConformance(string form, string program)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + Main, string.Empty);

    // SPEC 10.7, 15.6.4 step 3, 15.3.6: a function value whose signature lends its input into its result bounds the Origin that the callee's result names by
    // the argument that stands at that input: -v returns the caller's own p, -i a Borrow of a local.
    [Theory]
    [InlineData("held-res-v", "    return take(h@move, p)\n", "")]
    [InlineData("held-res-i", "    let n: i32 = 4\n    return take(h@move, n@ref)\n", "UnsatisfiedOriginRelation_Kd: return take(h@move, n@ref)")]
    public void AFunctionArgumentsResultIsBoundedByItsInput(string form, string body, string records)
    {
        var program =
            "func take(h: (ref/i32 during d) -> ref/i32 during c, x: ref/i32 during d) -> ref/i32 during c => h(x)\n" +
            "func go(p: ref/i32, h: (ref/i32) -> ref/i32) -> ref/i32 during p\n" + body + Main;
        CompilationTestHelper.AssertRecordsAtLines(form, program, records);
    }

    // SPEC 15.6.1, 15.6.5: a literal that is bound before its call is judged by its own Type as any other argument is. Each row returned the Borrow of `u` at
    // the provider's Origin and, with `a` assigned while `r` is used, read 9 for 5 natively at O0 and O2.
    [Theory]
    [InlineData("slot", "slot", "ref/(Keep during z)", "(u, 1)", "Keep.init(one@ref)")]
    [InlineData("clause", "clause", "ref/PP{k}", "(u, 1)", "PP.init(one@ref, one@ref)", "k.b")]
    [InlineData("array", "array", "ref/(KeepA during z)", "[u]", "KeepA.init(one@ref)")]
    [InlineData("generic", "generic", "ref/Box<ref/i32 during z>", "(u, 1)", "Box<ref/i32>.init(one@ref)")]
    [InlineData("base", "slot", "ref/(D during z)", "(u, 1)", "D.init(one@ref)")]
    public void ALiteralBoundBeforeItsCallCannotOutliveItsParts(string form, string types, string type, string literal, string value, string end = "z")
    {
        var program =
            Provider(types) + $"func pick(u: ref/i32 during y, v: {type}) -> ref/i32 during {end}\n    return v + {literal}\n" +
            $"public func main()\n    let one = 1\n    let keep = {value}\n    var a = 5\n    let r = pick(a@ref, keep@ref)\n    a = 9\n    require r == 5 else => $abort(\"the borrowed value changed\")\n";
        CompilationTestHelper.AssertRecordsAtLines(form, program, "UnprovenOriginRelation_Kd: return v + " + literal);
    }

    [Fact]
    public void ALiteralBoundBeforeItsCallKeepsItsOwnOrigin()
    {
        var program =
            Provider("slot") + "func pick(u: ref/i32 during y, k: i32, v: ref/(Keep during z), n: ref/i32 during z) -> ref/i32 during (y and z)\n    return v + (u, k)\n" +
            "public func main() -> ()\n    let one = 1\n    let keep = Keep.init(one@ref)\n    var a = 5\n    let r = pick(a@ref, 1, keep@ref, one@ref)\n    require r == 5 else => $abort(\"the borrowed value changed\")\n";
        ScalarEmissionTest.EmitFixture("CallOriginRelationLiteralOperand", program, string.Empty);
    }

    // SPEC 10.1 step 5, 10.5, 15.3.6: a clause of the callee that names a slot of the receiver's Type at its required side is asked of the slot's region, which has no value while an
    // argument waits: it is no Unknown then, and the selected call's obligation judges it. bound: the slot inside a Contract's argument. callable, result: inside a Function Type.
    [Theory]
    [InlineData("bound-v", "T is Wk<W>", "Pg<ref/i32 during c>", "c", "")]
    [InlineData("bound-i", "T is Wk<W>", "Pg<ref/i32 during c>", "q", "UnprovenConstraint_Kd: return CALL")]
    [InlineData("callable-v", "T is Callable<(W) -> i32>", "((ref/i32 during c) -> i32)", "c", "")]
    [InlineData("callable-i", "T is Callable<(W) -> i32>", "((ref/i32 during c) -> i32)", "q", "UnprovenConstraint_Kd: return CALL")]
    [InlineData("result-v", "T is Callable<(i32) -> W>", "((i32) -> ref/i32 during c)", "c", "")]
    public void AClauseOverASlotWaitsForTheCallThatGivesItsValue(string form, string clause, string supplied, string slot, string records)
    {
        foreach (var call in new[] { "b.runw(p, .None)", "runF(b, p, .None)" })
        {
            var program =
                "contract Wk<W>\nstruct Pg<X>\n    Self is Wk<X>\n    public let x: X\n    public init(x: X) => self.x = x@move\n" +
                $"struct Bw<W>\n    public let o: W\n    public init(o: W) => self.o = o@move\n    public func runw<T>(self: ref/Self, x: ref/T, w: Option<W>) -> i32\n        {clause}\n        return 7\n" +
                $"func runF<W, T>(b: ref/Bw<W>, x: ref/T, w: Option<W>) -> i32\n    {clause}\n    return 7\n" +
                $"func g(p: ref/{supplied}, b: ref/Bw<ref/i32 during {slot}>, r: ref/i32 during c) -> i32\n    return {call}\n" + Main;
            CompilationTestHelper.AssertRecordsAtLines($"{form}: {call}", program, records.Replace("CALL", call, StringComparison.Ordinal));
        }
    }

    // SPEC 15.3.6, 15.6.1, 15.6.4 step 3: where the receiver alone gives the regions of a borrow of a borrow, each has the Origin that the receiver's Type has there, not its meet with the inner
    // one: that Type states their order already. parameter: the outer Origin is a parameter's place; local, var: a local's, over a fixed and an inferred one; clause: a Contract's argument;
    // declared: the order is a clause of the receiver's own Type.
    // two: two arguments of one Type state it, whichever of them a bound names. called: the order is a clause of the called signature alone (a Contract's associated Type), which no
    // argument's Type states: the regions are shortened to it.
    // part, first, built: a `.None`, which has no Type of its own, brings the layer: beside a part whose Type holds both Origins in no order; before the receiver, whose Type states it; to a constructor.
    // order: the relation of the receiver's Type is the body's own, which the Loan analysis judges. narrowed: another argument shortens the inner region, whose Loan the result keeps.
    [Theory]
    [InlineData("parameter-v", "(z: ref/i32 during e) -> i32\n    let j = z@ref\n    let k = Bw.init(j)\n    return k.eq(j@ref)\n", "")]
    [InlineData("parameter-i", "(z: ref/i32 during e, y: ref/i32 during u) -> i32\n    let j = z@ref\n    let l = y@ref\n    let k = Bw.init(j)\n    return k.eq(l@ref)\n", "UnprovenConstraint_Kd: return k.eq(l@ref)")]
    [InlineData("local-v", "() -> i32\n    let a = 2\n    let i = a@ref\n    let j = i@ref\n    let k = Bw.init(j)\n    return k.eq(j@ref)\n", "")]
    [InlineData("local-i", "() -> i32\n    let a = 2\n    let i = a@ref\n    let j = i@ref\n    let b = 3\n    let m = b@ref\n    let l = m@ref\n    let k = Bw.init(j)\n    return k.eq(l@ref)\n", "UnprovenConstraint_Kd: return k.eq(l@ref)")]
    [InlineData("var-v", "() -> i32\n    let a = 2\n    var i = a@ref\n    let j = i@ref\n    let k = Bw.init(j)\n    return k.eq(j@ref)\n", "")]
    [InlineData("clause-v", "() -> i32\n    let a = 2\n    let i = a@ref\n    let j = i@ref\n    let q = Pg.init(j)\n    let k = Bw.init(j)\n    return k.wk(q@ref)\n", "")]
    [InlineData("declared-v", "() -> i32\n    let a = 2\n    let i = a@ref\n    let j = i@ref\n    let q = Pg.init(j)\n    let k = Sl.init(j)\n    return k.run(q@ref)\n", "")]
    [InlineData("order-v", "() -> i32\n    var n = 1\n    var a = 2\n    let m = n@ref\n    let p: Pw{s} = Pw.init(a@ref, m)\n    let b: Bn<Option<ref/(ref/i32 during s.a) during s.b>> = Bn.init(.None)\n    let r = b.runw(p@ref, .None, m)\n    let e = r@follow\n    a = 5\n    return e\n", "")]
    [InlineData("order-i", "() -> i32\n    var n = 1\n    var a = 2\n    let m = n@ref\n    let p: Pw{s} = Pw.init(a@ref, m)\n    let b: Bn<Option<ref/(ref/i32 during s.a) during s.b>> = Bn.init(.None)\n    let r = b.runw(p@ref, .None, m)\n    a = 5\n    return r@follow\n", "ComparisonLoanConflict_Kd: a = 5")]
    [InlineData("narrowed-v", "() -> i32\n    var n = 4\n    var m = 6\n    let i = n@ref\n    let j = i@ref\n    let k = L.init(j@ref)\n    let r = k.top(m@ref)\n    let q = r@follow\n    m = 5\n    return q\n", "")]
    [InlineData("narrowed-i", "() -> i32\n    var n = 4\n    var m = 6\n    let i = n@ref\n    let j = i@ref\n    let k = L.init(j@ref)\n    let r = k.top(m@ref)\n    m = 5\n    return r@follow\n", "ComparisonLoanConflict_Kd: m = 5")]
    [InlineData("two-v", "() -> i32\n    let a = 2\n    let i = a@ref\n    let j = i@ref\n    let q = Pg.init(j)\n    let k = Bw.init(j)\n    let w = Option.Some(j)\n    return k.ow(q@ref, w)\n", "")]
    [InlineData("two-i", "() -> i32\n    let a = 2\n    let i = a@ref\n    let j = i@ref\n    let b = 3\n    let m = b@ref\n    let l = m@ref\n    let q = Pg.init(l)\n    let k = Bw.init(j)\n    let w = Option.Some(j)\n    return k.ow(q@ref, w)\n", "UnprovenConstraint_Kd: return k.ow(q@ref, w)")]
    [InlineData("called-v", "(y: ref/i32 during e) -> i32\n    let n = 1\n    let k = Vm.init(Plain.init(), n@ref, y)\n    let r = k.m(.None)\n    return r@follow\n", "")]
    [InlineData("called-i", "(y: ref/i32 during e) -> ref/i32 during e\n    let n = 1\n    let k = Vm.init(Plain.init(), n@ref, y)\n    let r = k.m(.None)\n    return r\n", "UnsatisfiedOriginRelation_Kd: return r")]
    [InlineData("called-write-v", "() -> i32\n    var n = 1\n    let g = 3\n    let k = Vm.init(Plain.init(), n@ref, g@ref)\n    let r = k.m(.None)\n    let e = r@follow\n    n = 5\n    return e\n", "")]
    [InlineData("called-write-i", "() -> i32\n    var n = 1\n    let g = 3\n    let k = Vm.init(Plain.init(), n@ref, g@ref)\n    let r = k.m(.None)\n    n = 5\n    return r@follow\n", "ComparisonLoanConflict_Kd: n = 5")]
    [InlineData("part-v", "(p: ref/i32 during c, q: ref/i32 during d) -> i32\n    let k = Pw.init(p, q)\n    return k.part((.None, (q, p)))\n", "")]
    [InlineData("part-i", "() -> i32\n    var n = 1\n    let g = 3\n    let k = Pw.init(n@ref, g@ref)\n    let r = k.part((.None, (g@ref, n@ref)))\n    n = 5\n    return r + k.x@follow\n", "ComparisonLoanConflict_Kd: n = 5")]
    [InlineData("first-v", "() -> i32\n    let a = 2\n    let i = a@ref\n    let j = i@ref\n    let q = Pg.init(j)\n    let k = Sl.init(j)\n    return k.first(q@ref, .None)\n", "")]
    [InlineData("built-v", "(p: ref/i32 during c, q: ref/i32 during d) -> i32\n    let r = Vu.init((.None, p, q))\n    return r.inn()@follow\n", "")]
    [InlineData("built-i", "() -> i32\n    var n = 1\n    let g = 3\n    let r = Vu.init((.None, n@ref, g@ref))\n    n = 5\n    return r.inn()@follow\n", "ComparisonLoanConflict_Kd: n = 5")]
    public void ALayerOfTheReceiversTypeGivesEachRegionItsOwnOrigin(string form, string body, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, LayerTypes + "func f" + body + Main, records);

    // SPEC 10.1 step 5, 10.5.1, 15.2.2, 15.3.6: before selection a clause reads the receiver's Type at the receiver's own Origins, so `T is not W` is refuted where T is W there and the second
    // overload is selected, unless an argument with a Type of its own (typed, let; part: a literal's; fnb, fnv: what the header of an anonymous function writes, fnr: never its own per-call Origin) or the
    // receiver's own borrow (self) shortens one of them: it is Unknown then, and neither overload is better.
    // Nothing else shortens one: a `var` local's region (var, van; lmo, lmt, lmj: a `let` that holds it; vre: the receiver's own), whatever a later line gives it (lmo-late), whose Type's written Origins
    // and whose fellow operands of a meet are asked all the same (mxr, mxt, mxm), a leading-dot Case, another clause, a declared `outlives` relation, which bounds the selected call
    // alone (`==` makes the parameter's Type name the Origin itself). fnj: each source of a join is asked. owed: the selected call owes its clause at its regions.
    [Theory]
    [InlineData("typed-v", "", "", "w: ref/i32 during a", "", "return k.nz(x, z)", "")]
    [InlineData("typed-i", "", "", "w: ref/i32 during a", "", "return k.nz(x, y)", "AmbiguousBinding_Kd: return k.nz(x, y)")]
    [InlineData("let-i", "", "", "w: ref/i32 during a", "", "let l = y\n    return k.nz(x, l)", "AmbiguousBinding_Kd: return k.nz(x, l)")]
    [InlineData("self-i", " during a", "", "w: ref/i32 during e", "", "return k.nz(x, y)", "AmbiguousBinding_Kd: return k.nz(x, y)")]
    [InlineData("var-v", "", "", "w: ref/i32 during a", "", "var l = z\n    l = z\n    return k.nz(x, l)", "")]
    [InlineData("van-v", "", "", "w: ref/(ref/i32 during a) during e", "", "var l = x\n    l = x\n    return k.nz(x, l)", "")]
    [InlineData("mxr-i", "", "", "w: ref/(ref/i32 during a) during e", "", "var l: ref/(ref/i32 during d) = y@ref\n    l = y@ref\n    return k.nz(x, l)", "AmbiguousBinding_Kd: return k.nz(x, l)")]
    [InlineData("mxt-i", "", "", "w: (ref/i32 during e, ref/i32 during a)", "", "var l: (ref/i32, ref/i32 during d) = (z, y)\n    l = (z, y)\n    return k.nz(x, l)", "AmbiguousBinding_Kd: return k.nz(x, l)")]
    [InlineData("mxm-i", "", "", "w: ref/i32 during a", "", "var l = z\n    l = z\n    return k.nz(x, two(l, y))", "AmbiguousBinding_Kd: return k.nz(x, two(l, y))")]
    [InlineData("mxm-v", "", "", "w: ref/i32 during a", "", "var l = z\n    l = z\n    return k.nz(x, two(l, z))", "")]
    [InlineData("lmo-v", "", "", "w: ref/i32 during a", "", "var l = z\n    l = z\n    let m = l\n    return k.nz(x, m)", "")]
    [InlineData("lmo-late-v", "", "", "w: ref/i32 during a", "", "var l = z\n    let m = l\n    let r = k.nz(x, m)\n    l = y\n    return r", "")]
    [InlineData("lmt-v", "", "", "w: ref/i32 during a", "", "var l = z\n    l = z\n    let m = two(l, z)\n    return k.nz(x, m)", "")]
    [InlineData("lmt-i", "", "", "w: ref/i32 during a", "", "var l = z\n    l = z\n    let m = two(l, y)\n    return k.nz(x, m)", "AmbiguousBinding_Kd: return k.nz(x, m)")]
    [InlineData("lmj-v", "", "", "w: ref/i32 during a", "", "var l = z\n    l = z\n    let m = if z@follow > 3 => l else => z\n    return k.nz(x, m)", "")]
    [InlineData("lmj-i", "", "", "w: ref/i32 during a", "", "var l = z\n    l = z\n    let m = if z@follow > 3 => l else => y\n    return k.nz(x, m)", "AmbiguousBinding_Kd: return k.nz(x, m)")]
    [InlineData("vre-v", "", "", "w: ref/i32 during a", "", "var q = Nz.init(z)\n    q = Nz.init(z)\n    return q.nz(x, z)", "")]
    [InlineData("vre-i", "", "", "w: ref/i32 during a", "", "var q = Nz.init(z)\n    q = Nz.init(z)\n    return q.nz(x, y)", "AmbiguousBinding_Kd: return q.nz(x, y)")]
    [InlineData("case-v", "", "", "w: Option<ref/i32 during a>", "", "return k.nz(x, .Some(y))", "")]
    [InlineData("clause-v", "", ", U", "w: U", "U is ref/i32 during a", "return k.nz(x, y)", "")]
    [InlineData("relation-v", "", "", "w: ref/i32 during e", "origin e outlives a", "return k.nz(x, z)", "")]
    [InlineData("relation-d-v", "", "", "w: ref/i32 during e", "origin e outlives a", "return k.nz(x, y)", "")]
    [InlineData("relation-same-i", "", "", "w: ref/i32 during e", "origin e == a", "return k.nz(x, y)", "AmbiguousBinding_Kd: return k.nz(x, y)")]
    [InlineData("part-i", "", "", "w: (i32, ref/i32 during a)", "", "return k.nz(x, (1, y))", "AmbiguousBinding_Kd: return k.nz(x, (1, y))")]
    [InlineData("fnb-i", "", "", "w: () -> ref/i32 during a", "", "return k.nz(x, func () -> ref/i32 during d => $abort(\"x\"))", "AmbiguousBinding_Kd: return k.nz(x, func () -> ref/i32 during d => $abort(\"x\"))")]
    [InlineData("fnb-v", "", "", "w: () -> ref/i32 during a", "", "return k.nz(x, func () -> ref/i32 during n.a => $abort(\"x\"))", "")]
    [InlineData("fnr-v", "", "", "w: (ref/i32 during a) -> ref/i32 during a", "", "return k.nz(x, func (v: ref/i32) -> ref/i32 => v)", "")]
    [InlineData("fnv-i", "", "", "w: (uniq/(ref/i32 during a)) -> i32", "", "return k.nz(x, func (v: uniq/(ref/i32 during d)) -> i32 => 1)", "AmbiguousBinding_Kd: return k.nz(x, func (v: uniq/(ref/i32 during d)) -> i32 => 1)")]
    [InlineData("fnv-v", "", "", "w: (uniq/(ref/i32 during a)) -> i32", "", "return k.nz(x, func (v: uniq/(ref/i32 during n.a)) -> i32 => 1)", "")]
    [InlineData("fnj-i", "", "", "w: () -> ref/i32 during a", "", "return k.nz(x, (if z@follow > 3 => func () -> ref/i32 during n.a => $abort(\"x\") else => func () -> ref/i32 during d => $abort(\"x\")))", "AmbiguousBinding_Kd: return k.nz(x, (if z@follow > 3 => func () -> ref/i32 during n.a => $abort(\"x\") else => func () -> ref/i32 during d => $abort(\"x\")))")]
    [InlineData("fnj-v", "", "", "w: () -> ref/i32 during a", "", "return k.nz(x, (if z@follow > 3 => func () -> ref/i32 during n.a => $abort(\"x\") else => func () -> ref/i32 during n.a => $abort(\"x\")))", "")]
    [InlineData("owed-i", "", "", "w: i32", "", "return k.eq(x, .Some(y))", "UnprovenConstraint_Kd: return k.eq(x, .Some(y))")]
    public void AnArgumentOfItsOwnTypeAloneShortensAnOriginThatAClauseReads(string form, string self, string slots, string parameter, string clause, string body, string records)
    {
        var program =
            "struct Nz {a}\n    public let r: ref/i32 during a\n    public init(r: ref/i32 during a) => self.r = r\n" +
            $"    public func nz<T{slots}>(self: ref/Self{self}, x: ref/T, {parameter}) -> i32\n        T is not ref/i32 during a\n        {clause}\n        return 7\n" +
            $"    public func nz<Y{slots}>(self: ref/Self, x: ref/(ref/Y during v), {parameter}) -> i32 => 8\n" +
            "    public func eq<T>(self: ref/Self, x: ref/T, w: Option<ref/i32 during a>) -> i32\n        T is ref/i32 during a\n        return 7\n" +
            "func two(v: ref/i32 during e, u: ref/i32 during e) -> ref/i32 during e => v\n" +
            "func h(k: ref/Nz{n}, x: ref/(ref/i32 during n.a), y: ref/i32 during d, z: ref/i32 during n.a) -> i32\n    origin n.a outlives d\n" + $"    {body}\n" + Main;
        CompilationTestHelper.AssertRecordsAtLines(form, program, records);
    }

    // SPEC 10.1 step 5, 15.3.6: each region of the receiver's Type has its own value before selection, whether the declaration names it (two) or a Type argument does (own), and in a contravariant slot
    // (contra), where the receiver bounds it from below. lower: a function's input, written or of a typed value, is a lower bound, which shortens nothing (its twins: fnv-i, fnb-i above). again: what a clause was given before selection is judged at the selected call's regions.
    [Theory]
    [InlineData("two-v", Two, "b", "k: ref/Two{n}, x: ref/(ref/i32 during n.a), y: ref/i32 during d) -> i32\n    origin n.b outlives d\n    return k.nx(x, y)", "")]
    [InlineData("two-i", Two, "a", "k: ref/Two{n}, x: ref/(ref/i32 during n.a), y: ref/i32 during d) -> i32\n    origin n.a outlives d\n    return k.nx(x, y)", "AmbiguousBinding_Kd: return k.nx(x, y)")]
    [InlineData("own-v", Own, "V", "k: ref/Own<ref/i32 during c, ref/i32 during c>, x: ref/(ref/i32 during c), y: ref/i32 during d) -> i32\n    origin c outlives d\n    return k.nx(x, y)", "")]
    [InlineData("own-i", Own, "W", "k: ref/Own<ref/i32 during c, ref/i32 during c>, x: ref/(ref/i32 during c), y: ref/i32 during d) -> i32\n    origin c outlives d\n    return k.nx(x, y)", "AmbiguousBinding_Kd: return k.nx(x, y)")]
    [InlineData("contra-v", Contra, "W", "k: ref/Contra<ref/i32 during c>, x: ref/(ref/i32 during c), y: ref/i32 during c) -> i32\n    return k.nx(x, y)", "")]
    [InlineData("contra-i", Contra, "W", "k: ref/Contra<ref/i32 during c>, x: ref/(ref/i32 during c), y: ref/i32 during b) -> i32\n    origin b outlives c\n    return k.nx(x, y)", "AmbiguousBinding_Kd: return k.nx(x, y)")]
    [InlineData("lower-v", Lower, "ref/i32", "k: ref/Lower{n}, x: ref/(ref/i32 during n.a), y: ref/i32 during d, f: (ref/i32 during d) -> i32) -> i32\n    return k.nx(x, y, func (v: ref/i32 during d) -> i32 => 1)", "")]
    [InlineData("lower-value-v", Lower, "ref/i32", "k: ref/Lower{n}, x: ref/(ref/i32 during n.a), y: ref/i32 during d, f: (ref/i32 during d) -> i32) -> i32\n    return k.nx(x, y, f@move)", "")]
    [InlineData("again-v", Again, "W", "k: ref/Again<ref/i32 during c>, q: ref/i32 during c, z: ref/i32 during d) -> ref/i32 during c\n    return k.tk(q, q)", "")]
    [InlineData("again-i", Again, "W", "k: ref/Again<ref/i32 during c>, q: ref/i32 during c, z: ref/i32 during d) -> ref/i32 during c\n    return k.tk(q, z)", "UnprovenConstraint_Kd: return k.tk(q, z)")]
    public void ARegionThatNoArgumentBoundsKeepsTheReceiversOrigin(string form, string type, string parameter, string body, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, type.Replace("PARAMETER", parameter is "a" or "b" ? "ref/i32 during " + parameter : parameter, StringComparison.Ordinal) + "func h(" + body + "\n" + Main, records);

    // A call that no parameter, clause or relation of its method ties to the receiver's Type opens none of its Origins (Binding.NamesOccurrence): it asks what a call of a
    // method of a Type without Origins asks, also where the evidence of its signature has a declaration that holds no relation (held: T is Keeper).
    [Theory]
    [InlineData("own", "CF{k}")]
    [InlineData("held", "Sh<Pr{h}>")]
    public void ACallThatNamesNoOriginOfTheReceiverOpensNone(string types, string receiver)
    {
        var (two, four) = (Environments(2), Environments(4));
        Assert.True(four - two == 2, $"{types}: {two} premise environments at 2 calls, {four} at 4");

        long Environments(int n)
        {
            var c = MinimalEmissionTest.Analyze(
                Provider(types).Replace("    public func added(", "    public func plain(self: ref/Self, i: i32) -> i32 => i\n    public func added(", StringComparison.Ordinal) +
                $"func f(v: ref/{receiver}) -> ()\n" + string.Concat(Enumerable.Range(0, n).Select(i => $"    let r{i} = v.plain(1)\n")) + Main);
            Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
            var metrics = c.Binding.OriginProofMetrics = new();
            Assert.True(c.Bind().IsComplete);
            return metrics.Environments;
        }
    }

    // A warm Bind of N opened calls allocates nothing where no conformance has a condition. The conditions of a conformance that the opened Type uses are formed
    // for each call, at its own regions (OweOccurrence, BoundOwnSlots): what a further call costs does not grow with the calls before it.
    [Trait("Purpose", "Allocation")]
    [Theory]
    [InlineData("clause", "v.see((n, 1))", false)]
    [InlineData("clause", "seeF(v, (n, 1))", false)]
    [InlineData("clause", "v + (n, 1)", false)]
    [InlineData("own", "v.see((n, 1))", true)]
    [InlineData("own", "v + (n, 1)", true)]
    public void AWarmBindOfOpenedCallsAllocatesForTheirConditionsAlone(string types, string call, bool conditions)
    {
        var (one, two, four) = (Allocated(1), Allocated(2), Allocated(4));
        Assert.True(conditions ? two > one && four - two <= (two - one) * 2.2 : (one, two, four) == (0, 0, 0), $"{call}: {one} at 1, {two} at 2, {four} at 4");

        long Allocated(int n)
        {
            var c = MinimalEmissionTest.Analyze(
                Provider(types) + (conditions ? "func f(v: ref/CF{k}, n: ref/i32 during c) -> ()\n    origin k.a outlives k.b\n" : "func f(v: ref/PP{k}, n: ref/i32 during c) -> ()\n") +
                string.Concat(Enumerable.Range(0, n).Select(i => $"    let r{i} = {call}\n")) + Main);
            Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
            var valid = true;
            var allocated = AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete);
            Assert.True(valid);
            return allocated;
        }
    }

    private const string Two =
        "struct Two {a, b}\n    public let r: ref/i32 during a\n    public let q: ref/i32 during b\n    public init(r: ref/i32 during a, q: ref/i32 during b)\n        self.r = r\n        self.q = q\n    public func nx<T>(self: ref/Self, x: ref/T, w: PARAMETER) -> i32\n        T is not ref/i32 during a\n        return 7\n" +
        "    public func nx<Y>(self: ref/Self, x: ref/(ref/Y during v), w: PARAMETER) -> i32 => 8\n";

    private const string Own =
        "struct Own<V, W>\n    public let o: Option<W>\n    public let p: Option<V>\n    public init(o: Option<W>, p: Option<V>)\n        self.o = o@move\n        self.p = p@move\n    public func nx<T>(self: ref/Self, x: ref/T, w: PARAMETER) -> i32\n        T is not W\n        return 7\n" +
        "    public func nx<Y>(self: ref/Self, x: ref/(ref/Y during v), w: PARAMETER) -> i32 => 8\n";

    private const string Contra =
        "struct Contra<W>\n    public let f: (W) -> i32\n    public init(f: (W) -> i32) => self.f = f@move\n    public func nx<T>(self: ref/Self, x: ref/T, w: PARAMETER) -> i32\n        T is not W\n        return 7\n" +
        "    public func nx<Y>(self: ref/Self, x: ref/(ref/Y during v), w: PARAMETER) -> i32 => 8\n";

    private const string Lower =
        "struct Lower {a}\n    public let r: ref/i32 during a\n    public init(r: ref/i32 during a) => self.r = r\n" +
        "    public func nx<T>(self: ref/Self, x: ref/T, u: ref/i32 during e, w: (PARAMETER during a) -> i32) -> i32\n        T is not ref/i32 during a\n        return 7\n" +
        "    public func nx<Y>(self: ref/Self, x: ref/(ref/Y during v), u: ref/i32 during e, w: (PARAMETER during e) -> i32) -> i32 => 8\n";

    private const string Again =
        "struct Again<W>\n    public let o: Option<W>\n    public init(o: Option<W>) => self.o = o@move\n    public func tk<T>(self: ref/Self, x: T, y: W) -> T\n        T is W\n        T is Copy\n        W is Copy\n        return y\n";

    private const string LayerTypes =
        "contract Wk<W>\nstruct Pg<X>\n    Self is Wk<X>\n    public let x: X\n    public init(x: X) => self.x = x@move\n" +
        "struct Bw<W>\n    public let o: W\n    public init(o: W) => self.o = o@move\n    public func eq<T>(self: ref/Self, x: ref/T) -> i32\n        T is W\n        return 7\n" +
        "    public func wk<T>(self: ref/Self, x: ref/T) -> i32\n        T is Wk<W>\n        return 7\n" +
        "    public func ow<T>(self: ref/Self, x: ref/T, w: Option<W>) -> i32\n        T is Wk<W>\n        return 7\n" +
        "contract Gv<W, O>\n    func give(self: ref/Self, w: W) -> O\n" +
        "struct Pw {a, b}\n    Self is Gv<Option<ref/(ref/i32 during a) during b>, ref/i32 during b>\n    public let x: ref/i32 during a\n    public let y: ref/i32 during b\n" +
        "    public init(x: ref/i32 during a, y: ref/i32 during b)\n        self.x = x\n        self.y = y\n    public func give(self: ref/Self, w: Option<ref/(ref/i32 during a) during b>) -> ref/i32 during b => self.x\n" +
        "    public func part<U>(self: ref/Self, t: (Option<ref/(ref/i32 during a) during b>, U)) -> i32 => 7\n" +
        "struct Bn<W>\n    public let o: Option<W>\n    public init(o: Option<W>) => self.o = o@move\n    public func runw<T, O>(self: ref/Self, x: ref/T, w: W, y: O) -> O\n        T is Gv<W, O>\n        return x.give(w@move)\n" +
        "struct Sl {c, d}\n    origin c outlives d\n    public let y: ref/(ref/i32 during c) during d\n    public init(y: ref/(ref/i32 during c) during d) => self.y = y\n" +
        "    public func run<T>(self: ref/Self, x: ref/T) -> i32\n        T is Wk<ref/(ref/i32 during c) during d>\n        return 7\n" +
        "    public func first<T>(self: ref/Self, x: ref/T, w: Option<ref/(ref/i32 during c) during d>) -> i32\n        T is Wk<ref/(ref/i32 during c) during d>\n        return 7\n" +
        "struct Vu {a, b}\n    public let o: Option<ref/(ref/i32 during a) during b>\n    public let x: ref/i32 during a\n" +
        "    public init(t: (Option<ref/(ref/i32 during a) during b>, ref/i32 during a, ref/i32 during b))\n        self.o = t.0\n        self.x = t.1\n    public func inn(self: ref/Self) -> ref/i32 during b => self.x\n" +
        "struct L {a, b, c}\n    public let o: ref/(ref/(ref/i32 during a) during b) during c\n    public init(o: ref/(ref/(ref/i32 during a) during b) during c) => self.o = o\n" +
        "    public func top(self: ref/Self, z: ref/i32 during a) -> ref/i32 during c => z\n" +
        "contract Viewed\n    associate View(a, b)\n        origin a outlives b\nstruct Plain\n    Self is Viewed\n    associate View(a, b) is i32\n    public init() => ()\n" +
        "struct Vm<X> {a, b}\n    X is Viewed\n    public let x: ref/i32 during a\n    public let y: ref/i32 during b\n    public let k: X\n" +
        "    public init(k: X, x: ref/i32 during a, y: ref/i32 during b)\n        self.k = k@move\n        self.x = x\n        self.y = y\n" +
        "    public func m(self: ref/Self, w: Option<X.(Viewed).View(a, b)>) -> ref/i32 during b => self.x\n";

    // One provider with its requirement, the same contract as a method (see) and as a function (seeF).
    private static string Provider(string types) => types switch
    {
        "clause" => "struct PP {a, b}\n    origin a outlives b\n    Self is Addable<(ref/i32 during a, i32)>\n    associate Output is ref/i32 during b\n    public let x: ref/i32 during a\n    public let y: ref/i32 during b\n" +
            "    public init(x: ref/i32 during a, y: ref/i32 during b)\n        self.x = x\n        self.y = y\n" +
            "    public func added(self: ref/Self, right: ref/(ref/i32 during a, i32)) -> ref/i32 during b => right.0\n    public func see(self: ref/Self, right: ref/(ref/i32 during a, i32)) -> ref/i32 during b => right.0\n" +
            "func seeF(v: ref/PP{m}, right: ref/(ref/i32 during m.a, i32)) -> ref/i32 during m.b => right.0\n",
        "own" => "struct CF {a, b}\n    Self is Copy\n    Self is Addable<(ref/i32 during a, i32)>\n    associate Output is Option<ref/(ref/i32 during a) during b>\n    public let x: ref/i32 during a\n    public let y: ref/i32 during b\n" +
            "    public init(x: ref/i32 during a, y: ref/i32 during b)\n        self.x = x\n        self.y = y\n" +
            "    public func added(self: ref/Self, right: ref/(ref/i32 during a, i32)) -> Option<ref/(ref/i32 during a) during b> => .None\n    public func see(self: ref/Self, right: ref/(ref/i32 during a, i32)) -> Option<ref/(ref/i32 during a) during b> => .None\n" +
            "func seeF(v: ref/CF{m}, right: ref/(ref/i32 during m.a, i32)) -> Option<ref/(ref/i32 during m.a) during m.b> => .None\n",
        "argument" => "struct CG<T> {b}\n    T is Copy\n    Self is Copy\n    Self is Addable<(T, i32)>\n    associate Output is Option<ref/T during b>\n    public let x: T\n    public let y: ref/i32 during b\n" +
            "    public init(x: T, y: ref/i32 during b)\n        self.x = x\n        self.y = y\n" +
            "    public func added(self: ref/Self, right: ref/(T, i32)) -> Option<ref/T during b> => .None\n    public func see(self: ref/Self, right: ref/(T, i32)) -> Option<ref/T during b> => .None\n" +
            "func seeF<T>(v: ref/CG<T>{m}, right: ref/(T, i32)) -> Option<ref/T during m.b>\n    T is Copy\n    return .None\n",
        "held" => "contract Keeper\n    associate Kept\n    func kept(self: ref/Self) -> Self.Kept\n" +
            "struct Pr {a, b}\n    Self is Copy\n    Self is Keeper\n    associate Kept is Option<ref/(ref/i32 during a) during b>\n    public let x: ref/i32 during a\n    public let y: ref/i32 during b\n" +
            "    public init(x: ref/i32 during a, y: ref/i32 during b)\n        self.x = x\n        self.y = y\n    public func kept(self: ref/Self) -> Option<ref/(ref/i32 during a) during b> => .None\n" +
            "struct Sh<T>\n    T is Copy\n    T is Keeper\n    Self is Copy\n    Self is Addable<(T, i32)>\n    associate Output is i32\n    public let item: T\n    public init(item: T) => self.item = item\n" +
            "    public func added(self: ref/Self, right: ref/(T, i32)) -> i32 => right.1\n    public func see(self: ref/Self, right: ref/(T, i32)) -> i32 => right.1\n" +
            "func seeF<T>(v: ref/Sh<T>, right: ref/(T, i32)) -> i32\n    T is Copy\n    T is Keeper\n    return right.1\n",
        "abstract" => "struct GK<T> {z}\n    Self is Addable<(ref/i32 during z, T)>\n    associate Output is ref/i32 during z\n    public let n: ref/i32 during z\n    public let t: Option<T>\n    public init(n: ref/i32 during z)\n        self.n = n\n        self.t = .None\n" +
            "    public func added(self: ref/Self, right: ref/(ref/i32 during z, T)) -> ref/i32 during z => right.0\n    public func see(self: ref/Self, right: ref/(ref/i32 during z, T)) -> ref/i32 during z => right.0\n" +
            "func seeF<T>(v: ref/(GK<T> during z), right: ref/(ref/i32 during z, T)) -> ref/i32 during z => right.0\n",
        "result" => "struct BK<T>\n    Self is Addable<(T, i32)>\n    associate Output is Option<T>\n    public let t: T\n    public init(t: T) => self.t = t@move\n" +
            "    public func added(self: ref/Self, right: ref/(T, i32)) -> Option<T> => .None\n    public func see(self: ref/Self, right: ref/(T, i32)) -> Option<T> => .None\n" +
            "func seeF<T>(v: ref/BK<T>, right: ref/(T, i32)) -> Option<T> => .None\n",
        "layers" => "struct CC {s}\n    Self is Copy\n    Self is Addable<(ref/i32 during s, i32)>\n    associate Output is ref/i32 during s\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\n" +
            "    public func added(self: ref/Self, right: ref/(ref/i32 during s, i32)) -> ref/i32 during s => right.0\n    public func see(self: ref/Self, right: ref/(ref/i32 during s, i32)) -> ref/i32 during s => right.0\n" +
            "func seeF(v: ref/(CC during s), right: ref/(ref/i32 during s, i32)) -> ref/i32 during s => right.0\n",
        "mapped" => "func keep(x: ref/i32 during p) -> ref/i32 during p => x\nstruct MP<F, X, R>\n    F is Callable<(X) -> R>\n    X is Copy\n    Self is Addable<(X, i32)>\n    associate Output is R\n" +
            "    public let f: F\n    public let x: Option<X>\n    public let r: Option<R>\n    public init(f: F, x: Option<X>, r: Option<R>)\n        self.f = f@move\n        self.x = x\n        self.r = r@move\n" +
            "    public func added(self: ref/Self, right: ref/(X, i32)) -> R => self.f(right.0)\n    public func see(self: ref/Self, right: ref/(X, i32)) -> R => self.f(right.0)\n" +
            "func seeF<F, X, R>(v: ref/MP<F, X, R>, right: ref/(X, i32)) -> R\n    F is Callable<(X) -> R>\n    X is Copy\n    return v.f(right.0)\n",
        "identity" => "contract HasItem\n    associate Item\nstruct It {s}\n    Self is Copy\n    Self is HasItem\n    associate Item is ref/i32 during s\n    public let y: ref/i32 during s\n    public init(y: ref/i32 during s) => self.y = y\n" +
            "struct ZI<I, X>\n    I is HasItem\n    I.Item is X\n    X is Copy\n    Self is Addable<(X, i32)>\n    associate Output is X\n    public let i: I\n    public let x: X\n    public init(i: I, x: X)\n        self.i = i@move\n        self.x = x\n" +
            "    public func added(self: ref/Self, right: ref/(X, i32)) -> X => right.0\n    public func see(self: ref/Self, right: ref/(X, i32)) -> X => right.0\n",
        "reader" => "struct FN {s}\n    Self is Addable<((ref/i32 during s) -> i32, i32)>\n    associate Output is i32\n    public var g: (ref/i32 during s) -> i32\n    public init(g: (ref/i32 during s) -> i32) => self.g = g@move\n" +
            "    public func added(self: ref/Self, right: ref/((ref/i32 during s) -> i32, i32)) -> i32 => right.1\n    public func see(self: ref/Self, right: ref/((ref/i32 during s) -> i32, i32)) -> i32 => right.1\n" +
            "    public func put(self: uniq/Self, h: (ref/i32 during s) -> i32) -> () => self.g = h@move\n    public func call(self: ref/Self, h: (ref/i32 during s) -> i32, x: ref/i32 during s) -> i32 => h(x) + self.g(x)\n" +
            "func seeF(v: ref/(FN during s), right: ref/((ref/i32 during s) -> i32, i32)) -> i32 => right.1\nfunc putF(v: uniq/(FN during s), h: (ref/i32 during s) -> i32) -> () => v.g = h@move\n" +
            "func callF(v: ref/(FN during s), h: (ref/i32 during s) -> i32, x: ref/i32 during s) -> i32 => h(x) + v.g(x)\n" +
            "struct BV<T>\n    T is Copy\n    Self is Addable<(T, i32)>\n    associate Output is i32\n    public let t: T\n    public let g: Option<(T) -> i32>\n    public init(t: T)\n        self.t = t\n        self.g = .None\n" +
            "    public func added(self: ref/Self, right: ref/(T, i32)) -> i32 => right.1\n    public func see(self: ref/Self, right: ref/(T, i32)) -> i32 => right.1\nfunc seeV<T>(v: ref/BV<T>, right: ref/(T, i32)) -> i32\n    T is Copy\n    return right.1\n",
        "slot" => "open struct Keep {z}\n    Self is Addable<(ref/i32 during z, i32)>\n    associate Output is ref/i32 during z\n    let n: ref/i32 during z\n    public init(n: ref/i32 during z) => self.n = n\n" +
            "    public func added(self: ref/Self, right: ref/(ref/i32 during z, i32)) -> ref/i32 during z => right.0\n" +
            "struct D {w}: Keep during w\n    public init(n: ref/i32 during w): base(n) => ()\n",
        "array" => "struct KeepA {z}\n    Self is Addable<Array<ref/i32 during z>>\n    associate Output is ref/i32 during z\n    let n: ref/i32 during z\n    public init(n: ref/i32 during z) => self.n = n\n" +
            "    public func added(self: ref/Self, right: ref/Array<ref/i32 during z>) -> ref/i32 during z => right[0]\n",
        _ => "struct Box<T>\n    T is Copy\n    Self is Addable<(T, i32)>\n    associate Output is T\n    let t: T\n    public init(t: T) => self.t = t\n    public func added(self: ref/Self, right: ref/(T, i32)) -> T => right.0\n",
    };
}
