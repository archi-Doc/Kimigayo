// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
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

    // SPEC 15.6.4 step 3, 15.6.1, 8.2.3: a clause of the receiver's Type over two whole Types, a Callable bound or a Type identity, relates two slots of the Type, regions
    // of the call. A Callable bound leaves the relation to the calling body, which judges it as its own and passes the Loan of `a` from the argument to the result (-i), also in the
    // function, where the value's slots are regions (`var`). A Type with an identity keeps the value's Origins (OpenOccurrence), so between fixed ones identity-fixed-v is refused too: a limit (PLAN G710).
    [Theory]
    [InlineData("callable-let-v", "mapped", "() -> i32\n    var n = 1\n    var a = 2\n    let p = n@ref\n    let k = MP.init(keep, .Some(p), .Some(n@ref))\n    let v = k@ref\n    let r = CALL\n    let q = r@follow\n    a = 5\n    return q + a\n", "v.see((a@ref, 2))|v + (a@ref, 2)", "")]
    [InlineData("callable-let-i", "mapped", "() -> i32\n    var n = 1\n    var a = 2\n    let p = n@ref\n    let k = MP.init(keep, .Some(p), .Some(n@ref))\n    let v = k@ref\n    let r = CALL\n    a = 5\n    return r@follow\n", "v.see((a@ref, 2))|v + (a@ref, 2)", "ComparisonLoanConflict_Kd: a = 5")]
    [InlineData("callable-var-v", "mapped", "() -> i32\n    var n = 1\n    var a = 2\n    let p = n@ref\n    var k = MP.init(keep, .Some(p), .Some(n@ref))\n    let v = k@ref\n    let r = CALL\n    let q = r@follow\n    a = 5\n    return q + a\n", "v.see((a@ref, 2))|seeF(v, (a@ref, 2))", "")]
    [InlineData("callable-var-i", "mapped", "() -> i32\n    var n = 1\n    var a = 2\n    let p = n@ref\n    var k = MP.init(keep, .Some(p), .Some(n@ref))\n    let v = k@ref\n    let r = CALL\n    a = 5\n    return r@follow\n", "v.see((a@ref, 2))|seeF(v, (a@ref, 2))", "ComparisonLoanConflict_Kd: a = 5")]
    [InlineData("identity-v", "identity", "() -> i32\n    var n = 1\n    var a = 2\n    let p = n@ref\n    let k = ZI.init(It.init(p), p)\n    let v = k@ref\n    let r = CALL\n    let q = r@follow\n    a = 5\n    return q + a\n", "v.see((a@ref, 2))|v + (a@ref, 2)", "")]
    [InlineData("identity-i", "identity", "() -> i32\n    var n = 1\n    var a = 2\n    let p = n@ref\n    let k = ZI.init(It.init(p), p)\n    let v = k@ref\n    let r = CALL\n    a = 5\n    return r@follow\n", "v.see((a@ref, 2))|v + (a@ref, 2)", "ComparisonLoanConflict_Kd: a = 5")]
    [InlineData("identity-fixed-v", "identity", "(v: ref/ZI<It during a, ref/i32 during a>, n: ref/i32 during c) -> ref/i32 during (a and c)\n    return CALL\n", "v.see((n, 2))|v + (n, 2)", "UnprovenOriginRelation_Kd: return CALL")]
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
    // declared: the order is a clause of the receiver's own Type. local-two-v, parameter-i: the method's identity is not proven before the call (PLAN G710).
    // two: two arguments of one Type state it, whichever of them a bound names. called: the order is a clause of the called signature alone (a Contract's associated Type), which no
    // argument's Type states: the regions are shortened to it.
    // part, first, built: a `.None`, which has no Type of its own, brings the layer: beside a part whose Type holds both Origins in no order; before the receiver, whose Type states it; to a constructor.
    // order: the relation of the receiver's Type is the body's own, which the Loan analysis judges. narrowed: another argument shortens the inner region, whose Loan the result keeps.
    [Theory]
    [InlineData("parameter-v", "(z: ref/i32 during e) -> i32\n    let j = z@ref\n    let k = Bw.init(j)\n    return k.eq(j@ref)\n", "")]
    [InlineData("parameter-i", "(z: ref/i32 during e, y: ref/i32 during u) -> i32\n    let j = z@ref\n    let l = y@ref\n    let k = Bw.init(j)\n    return k.eq(l@ref)\n", "UnprovenConstraint_Kd: return k.eq(l@ref)")]
    [InlineData("local-v", "() -> i32\n    let a = 2\n    let i = a@ref\n    let j = i@ref\n    let k = Bw.init(j)\n    return k.eq(j@ref)\n", "")]
    [InlineData("local-two-v", "() -> i32\n    let a = 2\n    let i = a@ref\n    let j = i@ref\n    let b = 3\n    let m = b@ref\n    let l = m@ref\n    let k = Bw.init(j)\n    return k.eq(l@ref)\n", "UnprovenConstraint_Kd: return k.eq(l@ref)")]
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

    // SPEC 8.2.3, 15.6.1 (the owner's O-851 (B), DECISIONS R7-M413): a Type identity is proven from the premises alone, before a call fixes a region, so a receiver whose member or
    // whose Type states one keeps its Origins (Binding.SelectedOccurrence), and a Contract Constraint reads no candidate of a `var`'s region. fixed-v and contract-v are valid and
    // agree only at Origins of the call or of the body: a limit, as for the function of the same contract (function-v; PLAN G710).
    [Theory]
    [InlineData("equal-v", "(k: ref/Bw<ref/i32 during n>, x: ref/i32 during n) -> i32\n    return k.at(x, .None)\n", "")]
    [InlineData("other-i", "(k: ref/Bw<ref/i32 during n>, x: ref/i32 during n, y: ref/i32 during d) -> i32\n    origin n outlives d\n    return k.at(x, .Some(y))\n", "UnprovenOriginRelation_Kd: return k.at(x, .Some(y))")]
    [InlineData("fixed-v", "(k: ref/Bw<ref/i32 during n>, x: ref/i32 during d) -> i32\n    origin n outlives d\n    return k.at(x, .None)\n", "UnprovenConstraint_Kd: return k.at(x, .None)")]
    [InlineData("function-v", "(k: ref/i32 during n, x: ref/i32 during d) -> i32\n    origin n outlives d\n    return ident(k, x)\n", "UnprovenConstraint_Kd: return ident(k, x)")]
    [InlineData("contract-v", "(r: ref/i32 during w, s: uniq/(ref/i32 during w)) -> ()\n    var f = Kr.init(s)\n    each(r, f@uniq)\n", "UnprovenConstraint_Kd: each(r, f@uniq)")]
    public void ATypeIdentityReadsNoOriginThatACallFixes(string form, string body, string records)
    {
        const string Types =
            "struct Bw<W>\n    public let o: W\n    public init(o: W) => self.o = o@move\n    public func at<T>(self: ref/Self, x: T, w: Option<W>) -> i32\n        T is W\n        return 7\n" +
            "func ident<T, W>(k: W, x: T) -> i32\n    T is W\n    return 7\n" +
            "contract Sink<E>\n    func take(self: uniq/Self, e: E) -> ()\n" +
            "struct Kr {a, o}\n    origin a outlives o\n    Self is Sink<ref/i32 during a>\n    let s: uniq/(ref/i32 during a) during o\n" +
            "    public init(s: uniq/(ref/i32 during a) during o) => self.s = s\n    public func take(self: uniq/Self, e: ref/i32 during a) -> () => self.s@follow = e\n" +
            "func each<F>(x: ref/i32 during p, cb: uniq/F) -> ()\n    F is Sink<ref/i32 during p>\n    cb.take(x)\n";
        CompilationTestHelper.AssertRecordsAtLines(form, Types + "func f" + body + Main, records);
    }

    // SPEC 8.2.3, 8.3.2, 8.6.1 (the owner's O-851 (B)): the same of every proposition that needs two Types to agree of which one relates an Origin (Binding.UnprovenRegions): an identity, also through a refined
    // Contract, and the arguments of a Contract, wherever the call proves it: a clause of the receiver's Type, of the method, or a premise of the block or of the operator's conformance. The argument is a `var`
    // whose region the body relates: valid where it holds `x` alone, at the receiver's Origin, and refused where it also holds `w`, at an unrelated one.
    [Theory]
    [InlineData("type", "", "I is Eats<X>")]
    [InlineData("type", "", "I is Same<X>")]
    [InlineData("type", "I is HasItem", "I.(HasItem).Item is X")]
    [InlineData("type", "", "I is Eats<X> or HasOther")]
    [InlineData("block", "", "I is Eats<X>")]
    [InlineData("block", "", "I is Same<X>")]
    [InlineData("block", "I is HasItem", "I.(HasItem).Item is X")]
    [InlineData("method", "", "I is Eats<X>")]
    [InlineData("method", "", "I is Same<X>")]
    [InlineData("method", "I is HasItem", "I.(HasItem).Item is X")]
    public void AProofFromThePremisesAloneOpensNoOriginOfTheReceiver(string site, string evidence, string clause)
    {
        string[] clauses = [evidence, clause];
        string Lines(string at, int indent) => at == site ? string.Concat(clauses.Where(static x => x.Length != 0).Select(x => new string(' ', indent) + x + "\n")) : string.Empty;
        var block = site == "block";
        var body = "associate Output is X\npublic func added(self: ref/Self, right: ref/(X, i32)) -> X => right.0\npublic func m(self: ref/Self, x: X) -> X => x\n".Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var fields = "    public let i: I\n    public let x: X\n    public init(i: I, x: X)\n        self.i = i@move\n        self.x = x\n";
        var types =
            "contract HasOther\ncontract HasItem\n    associate Item\ncontract Same<W>: HasItem\n    Self.(HasItem).Item is W\ncontract Eats<E>\n    func eat(self: ref/Self, e: E) -> i32\n" +
            "struct It {s}\n    Self is Copy\n    Self is Same<ref/i32 during s>\n    Self is Eats<ref/i32 during s>\n    associate HasItem.Item is ref/i32 during s\n" +
            "    public let y: ref/i32 during s\n    public init(y: ref/i32 during s) => self.y = y\n    public func eat(self: ref/Self, e: ref/i32 during s) -> i32 => 1\n" +
            $"struct V<I, X>\n{Lines("type", 4)}{(block && evidence.Length != 0 ? $"    {evidence}\n" : string.Empty)}    X is Copy\n" +
            (block ? $"{fields}    Self is Addable<(X, i32)> when {clause}\n{string.Concat(body.Select(static x => $"        {x}\n"))}" : $"    Self is Addable<(X, i32)>\n    {body[0]}\n{fields}{string.Concat(body[1..].Select(static x => $"    {x}\n"))}") +
            $"struct M<X>\n    X is Copy\n    public let x: X\n    public init(x: X) => self.x = x\n    public func m<I>(self: ref/Self, i: I, x: X) -> X\n{Lines("method", 8)}        return x\n";
        foreach (var call in site == "method" ? new[] { "k.m(i, y)" } : ["v.m(y)", "v + (y, 2)"])
        {
            foreach (var other in new[] { "x", "w" })
            {
                var use = "func f(v: ref/(V<It during a, ref/i32 during a>), k: ref/(M<ref/i32 during a>), i: It during a, x: ref/i32 during a, w: ref/i32 during b) -> ref/i32 during a\n" +
                    $"    var y = x\n    y = {other}\n    return {call}\n";
                CompilationTestHelper.AssertRecordsAtLines($"{site}: {clause}: {call}, {other}", types + use + Main, other == "x" ? string.Empty : $"UnprovenOriginRelation_Kd: return {call}");
            }
        }
    }

    // A call that no parameter, clause or relation of its method ties to the receiver's Type opens none of its Origins (Binding.NamesOccurrence): it asks what a call of a
    // method of a Type without Origins asks, also where the evidence of its signature has a declaration that holds no relation (held: T is Keeper). Its row is judged twice, in the selection's
    // view and once selected (SPEC 10.1; Binding.LeaveView), so a call asks two environments, whatever the number of calls.
    [Theory]
    [InlineData("own", "CF{k}")]
    [InlineData("held", "Sh<Pr{h}>")]
    public void ACallThatNamesNoOriginOfTheReceiverOpensNone(string types, string receiver)
    {
        var (two, four, eight) = (Environments(2), Environments(4), Environments(8));
        Assert.True((four - two, eight - four) == (4, 8), $"{types}: {two} premise environments at 2 calls, {four} at 4, {eight} at 8");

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
    // for each call, at its own regions (OweOccurrence, BoundOwnSlots): what a further call costs does not grow with the calls before it. What the call asks of the opened Type (UnprovenRegions) costs nothing,
    // also where a clause that compares two of its Types keeps the receiver's Origins (identity, KeepUnproven) and where a Callable one relates them (callable, BoundOccurrence).
    [Trait("Purpose", "Allocation")]
    [Theory]
    [InlineData("clause", "v.see((n, 1))", false)]
    [InlineData("clause", "seeF(v, (n, 1))", false)]
    [InlineData("clause", "v + (n, 1)", false)]
    [InlineData("identity", "v.see((n, 1))", false)]
    [InlineData("identity", "v + (n, 1)", false)]
    [InlineData("callable", "v.see((n, 1))", false)]
    [InlineData("own", "v.see((n, 1))", true)]
    [InlineData("own", "v + (n, 1)", true)]
    public void AWarmBindOfOpenedCallsAllocatesForTheirConditionsAlone(string types, string call, bool conditions)
    {
        var head = types switch
        {
            "own" => "func f(v: ref/CF{k}, n: ref/i32 during c) -> ()\n    origin k.a outlives k.b\n",
            "identity" => "func f(v: ref/ZI<It during c, ref/i32 during c>, n: ref/i32 during c) -> ()\n",
            "callable" => "func f(v: ref/CL<((ref/i32 during c) -> ref/i32 during c), ref/i32 during c, ref/i32 during c>, n: ref/i32 during c) -> ()\n",
            _ => "func f(v: ref/PP{k}, n: ref/i32 during c) -> ()\n",
        };
        var (one, two, four) = (Allocated(1), Allocated(2), Allocated(4));
        Assert.True(conditions ? two > one && four - two <= (two - one) * 2.2 : (one, two, four) == (0, 0, 0), $"{call}: {one} at 1, {two} at 2, {four} at 4");

        long Allocated(int n)
        {
            var c = MinimalEmissionTest.Analyze(
                Provider(types) + head +
                string.Concat(Enumerable.Range(0, n).Select(i => $"    let r{i} = {call}\n")) + Main);
            Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
            var valid = true;
            var allocated = AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete);
            Assert.True(valid);
            return allocated;
        }
    }

    // SPEC 8.2.3, 8.3.2, 8.9.2, 8.6.1, 15.6.1 (PLAN G3250, G710): the question is asked of what is proven, not of the clause that states it. relates: `K is Gives` holds by a path whose premise, or whose
    // evidence's premise, compares two Types of which one relates an Origin: K keeps its Origins, so a `var` of K's Type at the receiver's Origins alone proves it. free: no Origin is related, so the call opens
    // the receiver, whose own is unrelated to the argument's. Each has an invalid twin: the `var` also holds a value at another Origin; the result is asked at the receiver's.
    [Theory]
    [InlineData("a premise with an argument", "relates", "K is Gives", "Wh<It during a, ~>")]
    [InlineData("a premise that is an identity", "relates", "K is Gives", "Wi<It during a, ~>")]
    [InlineData("two conformances deep", "relates", "K is Gives", "Wr<Wr<Wh<It during a, ~>>>")]
    [InlineData("two paths, the first proven", "relates", "K is Gives", "Th<It during a, ~, ref/i32 during b>")]
    [InlineData("two paths, the second proven", "relates", "K is Gives", "Th<It during a, ref/i32 during b, ~>")]
    [InlineData("a Copy by a premise", "relates", "K is Copy", "Co<It during a, ~>")]
    [InlineData("a premise on one Type", "free", "K is Gives", "Wm<It during a, ~>")]
    [InlineData("a circle of premises", "free", "K is Gives", "Cy<Rn<~>, ~>")]
    [InlineData("an argument without an Origin", "free", "K is Eats<i32>", "At")]
    [InlineData("an identity without an Origin", "free", "K.(HasItem).Item is i32", "At")]
    [InlineData("an operand among several", "free", "K is Eats<i32> or HasOther", "At")]
    public void AReceiverKeepsItsOriginsWhereItsProofRelatesThem(string form, string expected, string clause, string type)
    {
        const string A = "ref/i32 during a";
        var pair = (string name, string clauses) => $"struct {name}<F, T>\n    public let f: F\n    public let t: T\n    public init(f: F, t: T)\n        self.f = f@move\n        self.t = t@move\n{clauses}";
        const string Out = "        associate Gives.Out is T\n";
        var types =
            "contract HasOther\ncontract HasItem\n    associate Item\ncontract Eats<E>\n    func eat(self: ref/Self, e: E) -> i32\ncontract Mark\ncontract Gives\n    associate Out\ncontract Ga: Gives\ncontract Gb: Gives\ncontract Keyed\n    associate Key\n" +
            "struct It {s}\n    Self is Copy\n    Self is Mark\n    Self is Eats<ref/i32 during s>\n    Self is HasItem\n    associate Item is ref/i32 during s\n    public let y: ref/i32 during s\n    public init(y: ref/i32 during s) => self.y = y\n" +
            "    public func eat(self: ref/Self, e: ref/i32 during s) -> i32 => 1\n" +
            "struct At\n    Self is Eats<i32>\n    Self is HasItem\n    associate Item is i32\n    public init() => ()\n    public func eat(self: ref/Self, e: i32) -> i32 => e\n" +
            pair("Wh", "    Self is Gives when F is Eats<T>\n" + Out) + pair("Wi", "    F is HasItem\n    Self is Gives when F.(HasItem).Item is T\n" + Out) + pair("Wm", "    Self is Gives when F is Mark\n" + Out) +
            $"struct Th<F, T, U>\n    public let f: F\n    public let t: T\n    public let u: U\n    Self is Ga when F is Eats<T>\n{Out}    Self is Gb when F is Eats<U>\n{Out}" + pair("Co", "    Self is Copy when F is Copy, T is Copy, F is Eats<T>\n") +
            "struct Wr<F>\n    public let f: F\n    public init(f: F) => self.f = f@move\n    Self is Gives when F is Gives\n        associate Out is F.(Gives).Out\n" +
            "struct Rn<T>\n    Self is Keyed\n    associate Key is Cy<Rn<T>, T>\n    public let t: Option<T>\n    public init() => self.t = .None\n" +
            pair("Cy", $"    F is Keyed\n    Self is Ga when F.(Keyed).Key is Gives\n{Out}    Self is Gb when T is Copy\n{Out}") +
            $"struct V<K, X>\n{(clause.StartsWith("K.(HasItem)", StringComparison.Ordinal) ? "    K is HasItem\n" : string.Empty)}    {clause}\n    X is Copy\n    public let k: K\n    public let x: X\n    public init(k: K, x: X)\n        self.k = k@move\n        self.x = x\n" +
            "    public func m(self: ref/Self, x: X) -> X => x\n    public func mk(self: ref/Self, k: K) -> K => k@move\n";
        var k = type.Replace("~", A, StringComparison.Ordinal);
        var receiver = $"V<{k}, {A}>";
        foreach (var valid in new[] { true, false })
        {
            var (use, line) = expected == "relates"
                ? ($"func f(v: ref/({receiver}), k0: {k}, w0: {k.Replace("during a", "during b", StringComparison.Ordinal)}) -> {k}\n    var k = k0@move\n{(valid ? string.Empty : "    k = w0@move\n")}    return v.mk(k@move)\n", "return v.mk(k@move)")
                : ($"func f(v: ref/({receiver}), x: ref/i32 during c) -> ref/i32 during {(valid ? "(a and c)" : "a")}\n    return v.m(x)\n", "return v.m(x)");
            CompilationTestHelper.AssertRecordsAtLines($"{form}, {(valid ? "valid" : "invalid")}", types + use + Main, valid ? string.Empty : $"UnprovenOriginRelation_Kd: {line}");
        }
    }

    // SPEC 8.3.2, 8.6.1, 10.7, 15.6.4 step 1 (the owner's O-1285): a call opens an Origin of its receiver's Type where what it proves of the opened Type is proven for any choice of it (Binding.UnprovenRegions).
    // callable: a clause holds by a Callable, whose Origin part Final judges: the result at c is above every choice, the input at c below none. inner: the clause stands in a part of the operand alone (inner-i: no choice makes both one well-formed Type, a limit that names no relation). copy: a
    // capability holds by the Callable. listed: beside a comparison, which keeps its own Origins alone. or: under a connective. when, block: a premise of the operator's conformance, of the method's block. part: no
    // path compares U. compared: a comparison names the argument's own Origin, so no choice of it is proven, by an operator as by a method. two: two arguments at one shortened Type, in both orders. owned: no Origin but static. premise: the caller's own premise proves the clause, at the receiver's Origins alone.
    // premises: an Origin inside a premise's identity. Each on a cold and on a warm pass.
    [Theory]
    [InlineData("callable-v", "(v: ref/(Vk<Ca<FN, RA, RA>>), k: Ca<FN, RA, RC>) -> i32", "v + (k@move, 2)|v.added((k@move, 2)@ref)", "")]
    [InlineData("callable-same-v", "(v: ref/(Vk<Ca<FN, RA, RA>>), k: Ca<FN, RA, RA>) -> i32", "v + (k@move, 2)|v.added((k@move, 2)@ref)", "")]
    [InlineData("callable-i", "(v: ref/(Vk<Ca<FN, RA, RA>>), k: Ca<FN, RC, RA>) -> i32", "v + (k@move, 2)|v.added((k@move, 2)@ref)", "UnprovenConstraint_Kd: return CALL")]
    [InlineData("inner-v", "(v: ref/(Wk<Vk<Ca<FN, RA, RA>>>), k: Vk<Ca<FN, RA, RC>>) -> i32\n    origin a outlives c", "v + (k@move, 2)|v.added((k@move, 2)@ref)", "")]
    [InlineData("inner-i", "(v: ref/(Wk<Vk<Ca<FN, RA, RA>>>), k: Vk<Ca<((RC) -> RC), RC, RC>>) -> i32", "v + (k@move, 2)|v.added((k@move, 2)@ref)", "Unsupported_Kd: return CALL")]
    [InlineData("copy-v", "(v: ref/(Vc<Cc<FN, RA, RA>>), k: Cc<FN, RA, RC>) -> i32", "v + (k@move, 2)|v.added((k@move, 2)@ref)", "")]
    [InlineData("copy-i", "(v: ref/(Vc<Cc<FN, RA, RA>>), k: Cc<FN, RC, RA>) -> i32", "v + (k@move, 2)|v.added((k@move, 2)@ref)", "UnprovenConstraint_Kd: return CALL")]
    [InlineData("listed-v", "(v: ref/(Vk<Cb<FN, RA, RA, It during a, RA>>), k: Cb<FN, RA, RC, It during a, RA>) -> i32", "v + (k@move, 2)|v.added((k@move, 2)@ref)", "")]
    [InlineData("listed-i", "(v: ref/(Vk<Cb<FN, RA, RA, It during a, RA>>), k: Cb<FN, RC, RA, It during a, RA>) -> i32", "v + (k@move, 2)|v.added((k@move, 2)@ref)", "UnprovenConstraint_Kd: return CALL")]
    [InlineData("or-v", "(v: ref/(Vo<FN, RA, RA>), g: FN, x: RA, e: RC) -> i32", "v + ((g@move, x, e), 2)|v.added(((g@move, x, e), 2)@ref)", "")]
    [InlineData("or-i", "(v: ref/(Vo<FN, RA, RA>), g: FN, x: RC, e: RA) -> i32", "v + ((g@move, x, e), 2)|v.added(((g@move, x, e), 2)@ref)", "UnprovenConstraint_Kd: return CALL")]
    [InlineData("when-v", "(v: ref/(Wn<FN, RA, RA>), g: FN, x: RA, e: RC) -> i32", "v + ((g@move, x, e), 2)|v.m(((g@move, x, e), 2)@ref)", "")]
    [InlineData("when-i", "(v: ref/(Wn<FN, RA, RA>), g: FN, x: RC, e: RA) -> i32", "v + ((g@move, x, e), 2)|v.m(((g@move, x, e), 2)@ref)", "UnprovenConstraint_Kd: return CALL")]
    [InlineData("part-v", "(v: ref/(Vp<W3<It during a, RA, RA>>), k: W3<It during a, RA, RC>) -> W3<It during a, RA, ref/i32 during (a and c)>", "v + (k, 2)|v.m(k)", "")]
    [InlineData("part-i", "(v: ref/(Vp<W3<It during a, RA, RA>>), k: W3<It during a, RA, RC>) -> W3<It during a, RA, RA>", "v + (k, 2)|v.m(k)", "UnprovenOriginRelation_Kd: return CALL")]
    [InlineData("compared-i", "(v: ref/(Zi<It during a, RA>), x: RC) -> ref/i32 during (a and c)", "v + (x, 2)|v.m(x)", "UnprovenOriginRelation_Kd: return CALL")]
    [InlineData("two-v", "(v: ref/(Vk<Ca<FN, RA, RA>>), k: ref/(Ca<FN, RA, RC>), l: ref/(Ca<FN, RA, RA>)) -> i32", "v.both(k, l)|v.both(l, k)", "")]
    [InlineData("two-i", "(v: ref/(Vk<Ca<FN, RA, RA>>), k: ref/(Ca<FN, RC, RA>), l: ref/(Ca<FN, RA, RA>)) -> i32", "v.both(k, l)|v.both(l, k)", "UnprovenConstraint_Kd: return CALL")]
    [InlineData("owned-v", "(v: ref/(Vw<ref/i32 during static>), k: ref/i32 during static) -> i32", "v + (k, 2)|v.added((k, 2)@ref)", "")]
    [InlineData("premise-v", "<S, J>(s: ref/S, v: ref/(Vq<Pr<J, RA>>), k: ref/(Pr<J, RA>)) -> bool\n    S is Src\n    S.(Src).Item is Pr<J, RA>", "v.same(k)", "")]
    public void ACallOpensWhatItsProofNeedsNoOriginOf(string form, string head, string calls, string records)
    {
        var fields = (string names) => string.Concat(names.Split(' ').Select(static x => $"    public let {x[..1]}: {x[1..]}\n"));
        const string Added = "    associate Output is i32\n    public func added(self: ref/Self, right: ref/(K, i32)) -> i32 => 1\n";
        var types =
            "contract Nope\ncontract Gives\ncontract HasItem\n    associate Item\ncontract Eats<E>\n    func eat(self: ref/Self, e: E) -> i32\ncontract Src\n    associate Item\n    Item is Equatable\n" +
            "struct It {s}\n    Self is Copy\n    Self is Eats<ref/i32 during s>\n    Self is HasItem\n    associate Item is ref/i32 during s\n    public let y: ref/i32 during s\n    public func eat(self: ref/Self, e: ref/i32 during s) -> i32 => 1\n" +
            $"struct Zi<I, X>\n    I is HasItem\n    I.(HasItem).Item is X\n    X is Copy\n    Self is Addable<(X, i32)>\n    associate Output is X\n    public func added(self: ref/Self, right: ref/(X, i32)) -> X => right.0\n    public func m(self: ref/Self, x: X) -> X => x\n{fields("iI xX")}" +
            $"struct Ca<F, X, E>\n    Self is Gives when F is Callable<(X) -> E>\n{fields("gF xX eE")}" +
            $"struct Cb<F, X, E, I, T>\n    Self is Gives when F is Callable<(X) -> E>, I is Eats<T>\n{fields("gF xX eE iI tT")}" +
            $"struct Cc<F, X, E>\n    Self is Copy when X is Copy, E is Copy, F is Callable<(X) -> E>\n{fields("xX eE")}" +
            $"struct W3<F, T, U>\n    F is Copy\n    T is Copy\n    U is Copy\n    Self is Copy\n    Self is Gives when F is Eats<T>\n{fields("fF tT uU")}" +
            $"struct Vk<K>\n    K is Gives\n    Self is Addable<(K, i32)>\n{Added}    public func both(self: ref/Self, x: ref/K, y: ref/K) -> i32 => 1\n{fields("kK")}" +
            $"struct Vc<K>\n    K is Copy\n    Self is Addable<(K, i32)>\n{Added}{fields("kK")}" +
            $"struct Vw<K>\n    K is Owned\n    Self is Addable<(K, i32)>\n{Added}{fields("kK")}" +
            $"struct Wk<K>\n    Self is Addable<(K, i32)>\n{Added}{fields("kK")}" +
            $"struct Vp<K>\n    K is Gives\n    K is Copy\n    Self is Addable<(K, i32)>\n    associate Output is K\n    public func added(self: ref/Self, right: ref/(K, i32)) -> K => right.0\n    public func m(self: ref/Self, k: K) -> K => k\n{fields("kK")}" +
            $"struct Vo<F, X, E>\n    F is Callable<(X) -> E> or Nope\n    Self is Addable<((F, X, E), i32)>\n{Added.Replace("(K, i32)", "((F, X, E), i32)", StringComparison.Ordinal)}{fields("gF xX eE")}" +
            $"struct Wn<F, X, E>\n{fields("gF xX eE")}    Self is Addable<((F, X, E), i32)> when F is Callable<(X) -> E>\n        associate Output is i32\n" +
            "        public func added(self: ref/Self, right: ref/((F, X, E), i32)) -> i32 => 1\n        public func m(self: ref/Self, right: ref/((F, X, E), i32)) -> i32 => 1\n" +
            $"struct Pr<F, T>\n{fields("fF tT")}    Self is Equatable when F is Equatable, T is Equatable\n        public func equals(self: ref/Self, other: ref/Self) -> bool => self.t == other.t\n" +
            $"struct Vq<K>\n    K is Equatable\n{fields("kK")}    public func same(self: ref/Self, k: ref/K) -> bool => self.k == k@follow\n";
        var use = head.Replace("FN", "((RA) -> RA)", StringComparison.Ordinal).Replace("RA", "ref/i32 during a", StringComparison.Ordinal).Replace("RC", "ref/i32 during c", StringComparison.Ordinal);
        foreach (var call in calls.Split('|'))
        {
            var (program, expected) = ($"{types}func f{use}\n    return {call}\n{Main}", records.Replace("CALL", call, StringComparison.Ordinal));
            CompilationTestHelper.AssertRecordsAtLines($"{form}: {call}", program, expected);
            var c = MinimalEmissionTest.Analyze(program);
            var bound = c.Bind().IsComplete;
            c.Binding.CheckStartup(OutputKind.Application);
            Assert.True((c.Analyze().IsVerified && bound) == (records.Length == 0), $"{form}: {call}, the warm pass: {MinimalEmissionTest.Describe(c)}");
        }
    }

    // SPEC 8.2.3, 8.6.1, 15.6.4 (PLAN G3250, G710): a comparison keeps the receiver's Origins at the positions that the compared Types name, and no other: X, in no compared Type, takes the argument's, by a method
    // and by an operator. evidence: the comparison is a premise of the path that proves the clause; element: the Iterator is a parameter, so its premise compares.
    [Theory]
    [InlineData("argument", "I is Eats<E>", "It during a")]
    [InlineData("identity", "I is HasItem\n    I.(HasItem).Item is E", "It during a")]
    [InlineData("evidence", "I is HasOther", "Wh<It during a, ref/i32 during a>")]
    [InlineData("element", "I is Iterator\n    I.(Iterator).Item is E", "I")]
    public void AComparisonKeepsTheOriginsOfItsOwnTypesAlone(string form, string clauses, string type)
    {
        const string A = "ref/i32 during a";
        var types = Compared + $"struct V<I, E, X>\n    {clauses}\n    X is Copy\n    Self is Addable<(X, i32)>\n    associate Output is X\n    public let i: I\n    public let e: Option<E>\n    public let x: X\n" +
            "    public init(i: I, x: X)\n        self.i = i@move\n        self.e = .None\n        self.x = x\n" +
            "    public func added(self: ref/Self, right: ref/(X, i32)) -> X => right.0\n    public func m(self: ref/Self, x: X) -> X => x\n";
        var (parameter, premises) = type == "I" ? ("<I>", $"    I is Iterator\n    I.(Iterator).Item is {A}\n") : (string.Empty, string.Empty);
        foreach (var call in new[] { "v.m(x)", "v + (x, 2)" })
        {
            foreach (var valid in new[] { true, false })
            {
                var use = $"func f{parameter}(v: ref/(V<{type}, {A}, {A}>), x: ref/i32 during c) -> ref/i32 during {(valid ? "(a and c)" : "a")}\n{premises}    return {call}\n";
                CompilationTestHelper.AssertRecordsAtLines($"{form}: {call}, {(valid ? "valid" : "invalid")}", types + use + Main, valid ? string.Empty : $"UnprovenOriginRelation_Kd: return {call}");
            }
        }
    }

    // SPEC 15.3.5, 15.3.6, 15.6.4: a relation between a position that a comparison keeps (w, by `I is Eats<ref/i32 during w>`) and one that the call opens (o) is judged at the receiver's Origin of the one and the
    // argument's of the other, whatever states it: a clause of the Type, or a Field's Type that must form. The receiver is at (p, q): the argument may shorten o to q; at c, which q does not bound, it may not, and w stays at q.
    [Theory]
    [InlineData("clause", "    origin o outlives w\n", "")]
    [InlineData("borrow", "", "    public let h: ref/(ref/i32 during o) during w\n")]
    [InlineData("field", "", "    public let h: Hold<ref/i32 during o> during w\n")]
    public void ARelationHoldsBetweenAKeptOriginAndAnOpenOne(string form, string clause, string field)
    {
        var types = Compared + "struct Hold<T> {w}\n    public let y: ref/T during w\n    public init(y: ref/T during w) => self.y = y\n" +
            $"struct S<I> {{o, w}}\n{clause}    I is Eats<ref/i32 during w>\n    Self is Addable<(ref/i32 during o, i32)>\n    associate Output is ref/i32 during w\n    public let i: I\n    public let y: ref/i32 during o\n    public let z: ref/i32 during w\n{field}" +
            "    public func added(self: ref/Self, right: ref/(ref/i32 during o, i32)) -> ref/i32 during w => right.0\n    public func m(self: ref/Self, x: ref/i32 during o) -> ref/i32 during w => x\n";
        foreach (var call in new[] { "v.m(x)", "v + (x, 2)" })
        {
            foreach (var (argument, result) in new[] { ("q", "q"), ("c", "q"), ("q", "p") })
            {
                var use = $"func f(v: ref/(S<It during q>{{k}}), u: ref/i32 during p, x: ref/i32 during {argument}) -> ref/i32 during {result}\n    origin p outlives q\n    origin k.o == p\n    origin k.w == q\n    return {call}\n";
                CompilationTestHelper.AssertRecordsAtLines($"{form}: {call}, {argument}, {result}", types + use + Main, (argument, result) == ("q", "q") ? string.Empty : $"UnprovenOriginRelation_Kd: return {call}");
            }
        }
    }

    // It compares its own Origin where a clause names Eats or HasItem, Wh where its evidence does.
    private const string Compared =
        "contract HasOther\ncontract HasItem\n    associate Item\ncontract Eats<E>\n    func eat(self: ref/Self, e: E) -> i32\n" +
        "struct It {s}\n    Self is Copy\n    Self is Eats<ref/i32 during s>\n    Self is HasItem\n    associate Item is ref/i32 during s\n    public let y: ref/i32 during s\n    public init(y: ref/i32 during s) => self.y = y\n" +
        "    public func eat(self: ref/Self, e: ref/i32 during s) -> i32 => 1\n" +
        "struct Wh<F, T>\n    Self is HasOther when F is Eats<T>\n    public let f: F\n    public let t: T\n    public init(f: F, t: T)\n        self.f = f@move\n        self.t = t@move\n";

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
        "callable" => "struct CL<F, X, R>\n    F is Callable<(X) -> R>\n    public let f: F\n    public func see(self: ref/Self, right: ref/(X, i32)) -> i32 => right.1\n",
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
