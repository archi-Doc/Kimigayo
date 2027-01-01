// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.RegularExpressions;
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
    [InlineData("clause-v", "clause", "(v: ref/PP, n: ref/i32) -> ref{v.a and v.b and n}/i32\n    return CALL\n", "(n, 2)", "")]
    [InlineData("clause-i", "clause", "(v: ref/PP, n: ref/i32) -> ref{v.b}/i32\n    return CALL\n", "(n, 2)", "UnprovenOriginRelation_Kd: return CALL")]
    [InlineData("own-v", "own", "(v: ref/CF, n: ref/i32) -> ()\n    v.a outlives v.b\n    let r = CALL\n", "(n, 2)", "")]
    [InlineData("own-i", "own", "(v: ref/CF, n: ref/i32) -> Option<ref{v.b}/ref{v.a}/i32>\n    v.a outlives v.b\n    return CALL\n", "(n, 2)", "UnprovenOriginRelation_Kd: return CALL")]
    [InlineData("argument-v", "argument", " {origin t} (v: ref/CG<ref{t}/i32>, n: ref/i32) -> ()\n    t outlives v.b\n    let r = CALL\n", "(n, 2)", "")]
    [InlineData("argument-i", "argument", " {origin t} (v: ref/CG<ref{t}/i32>, n: ref/i32) -> Option<ref{v.b}/ref{t}/i32>\n    t outlives v.b\n    return CALL\n", "(n, 2)", "UnprovenOriginRelation_Kd: return CALL")]
    [InlineData("held-v", "held", " {origin a, origin b} (v: ref/Sh<Pr{a: a, b: b}>, x: Pr{a: a, b: b}, na: ref{a}/i32, nb: ref{b}/i32) -> ()\n    a outlives b\n    let r = CALL\n", "(x, 2)", "")]
    [InlineData("held-i", "held", " {origin a, origin b, origin c} (v: ref/Sh<Pr{a: a, b: b}>, x: Pr{a: c, b: b}, na: ref{a}/i32, nb: ref{b}/i32, nc: ref{c}/i32) -> ()\n    a outlives b\n    let r = CALL\n", "(x, 2)", "UnprovenOriginRelation_Kd: let r = CALL")]
    [InlineData("abstract-v", "abstract", "<T>(v: ref/GK<T>, t: T) -> i32\n    let a = 1\n    let r = CALL\n    return r@follow\n", "(a@ref, t@move)", "")]
    [InlineData("abstract-i", "abstract", "<T>(v: ref/GK<T>, t: T) -> ref{v.z}/i32\n    let a = 1\n    return CALL\n", "(a@ref, t@move)", "UnsatisfiedOriginRelation_Kd: return CALL")]
    [InlineData("result-v", "result", " {origin a, origin c} (v: ref/BK<() -> ref{a}/i32>, h: () -> ref{c}/i32, oa: ref{a}/i32, oc: ref{c}/i32) -> Option<() -> ref{a and c}/i32>\n    return CALL\n", "(h@move, 2)", "")]
    [InlineData("result-i", "result", " {origin a, origin c} (v: ref/BK<() -> ref{a}/i32>, h: () -> ref{c}/i32, oa: ref{a}/i32, oc: ref{c}/i32) -> Option<() -> ref{a}/i32>\n    return CALL\n", "(h@move, 2)", "UnprovenOriginContract_Kd: return CALL")]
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
    [InlineData("identity-fixed-v", "identity", " {origin a} (v: ref/ZI<It{a}, ref{a}/i32>, n: ref/i32) -> ref{a and n}/i32\n    return CALL\n", "v.see((n, 2))|v + (n, 2)", "UnprovenOriginRelation_Kd: return CALL")]
    [InlineData("identity-fixed-i", "identity", " {origin a} (v: ref/ZI<It{a}, ref{a}/i32>, n: ref/i32) -> ref{a}/i32\n    return CALL\n", "v.see((n, 2))|v + (n, 2)", "UnprovenOriginRelation_Kd: return CALL")]
    [InlineData("callable-fixed-i", "mapped", " {origin a} (v: ref/MP<(ref{a}/i32) -> ref{a}/i32, ref{a}/i32, ref{a}/i32>, n: ref/i32) -> ref{a}/i32\n    return CALL\n", "v.see((n, 2))|v + (n, 2)", "UnprovenOriginRelation_Kd: return CALL")]
    public void AClauseOverWholeTypesLeavesItsRelationsToTheBody(string form, string types, string body, string calls, string records)
    {
        foreach (var call in calls.Split('|'))
        {
            CompilationTestHelper.AssertRecordsAtLines($"{form}: {call}", Provider(types) + "func f" + body.Replace("CALL", call, StringComparison.Ordinal) + Main, records.Replace("CALL", call, StringComparison.Ordinal));
        }
    }

    // SPEC 15.6.4 steps 1 and 3, 15.6.1, 8.2.3 (PLAN G4061): a use of a member proves the clauses of its receiver's Type again, over the regions of the local that holds the
    // value also where the member names no slot of the Type, so nothing opens: a Callable bound, an identity, a Contract's argument or a path's condition leaves its relation to the body, whose
    // judge refuses a borrow of a local that was put in (-i) and another input's (far-i).
    [Theory]
    [InlineData("let-v", "    let t = Kept.init(f@move, v)\n    return t.run()\n", "")]
    [InlineData("var-v", "    var t = Kept.init(f@move, v)\n    t.v = w\n    return t.run()\n", "")]
    [InlineData("var-i", "    var t = Kept.init(f@move, v)\n    let own = 5\n    t.v = own@ref\n    return t.run()\n", "UnsatisfiedOriginRelation_Kd: var t = Kept.init(f@move, v) | UnsatisfiedOriginRelation_Kd: return t.run()")]
    [InlineData("getter-v", "    var t = Kept.init(f@move, v)\n    t.v = w\n    return t.out\n", "")]
    [InlineData("getter-i", "    var t = Kept.init(f@move, v)\n    let own = 5\n    t.v = own@ref\n    return t.out\n", "UnsatisfiedOriginRelation_Kd: var t = Kept.init(f@move, v) | UnsatisfiedOriginRelation_Kd: return t.out")]
    [InlineData("exclusive-v", "    var t = Kept.init(f@move, v)\n    t.put(w)\n    return t.run()\n", "")]
    [InlineData("exclusive-i", "    var t = Kept.init(f@move, v)\n    let own = 5\n    t.put(own@ref)\n    return v\n", "UnsatisfiedOriginRelation_Kd: var t = Kept.init(f@move, v) | UnsatisfiedOriginRelation_Kd: t.put(own@ref)")]
    [InlineData("far-i", "    var t = Kept.init(f@move, v)\n    t.v = far\n    return t.run()\n", "UnprovenOriginRelation_Kd: var t = Kept.init(f@move, v) | UnprovenOriginRelation_Kd: return t.run()")]
    [InlineData("identity-v", "    var t = Twin.init(v, w)\n    let n = t.count() + t.size\n    return v\n", "")]
    [InlineData("argument-v", "    var t = Desk.init(It.init(v), w)\n    let n = t.count() + t.size\n    return v\n", "")]
    [InlineData("condition-v", "    var t = Shelf.init(Wrap.init(f@move, v, w))\n    let n = t.count() + t.size\n    return v\n", "")]
    [InlineData("condition-i", "    var t = Shelf.init(Wrap.init(f@move, v, w))\n    let own = 5\n    t.kept.v = own@ref\n    let n = t.count()\n    return v\n", "UnsatisfiedOriginRelation_Kd: var t = Shelf.init(Wrap.init(f@move, v, w)) | UnsatisfiedOriginRelation_Kd: let n = t.count()")]
    public void AMemberOwesTheClausesOfItsReceiversType(string form, string body, string records)
    {
        const string declarations =
            "struct Kept<F is Callable<(X) -> R>, X is Copy, R>\n    public let f: F\n    public var v: X\n    public computed out: R\n        get() => self.f(self.v)\n" +
            "    public init(f: F, v: X)\n        self.f = f@move\n        self.v = v\n    public func put(self: uniq/Self, v: X) => self.v = v\n    public func run(self: ref/Self) -> R => self.f(self.v)\n" +
            "struct Twin<A is B, B>\n" + PairMembers +
            "contract Reads<X>\n    func read(self: ref/Self, x: X) -> i32\nstruct It {origin a}\n    Self is Reads<ref{a}/i32>\n    public let kept: ref{a}/i32\n    public init(kept: ref{a}/i32) => self.kept = kept\n" +
            "    public func read(self: ref/Self, x: ref{a}/i32) -> i32 => x@follow\nstruct Desk<A is Reads<B>, B>\n" + PairMembers +
            "contract Told\nstruct Wrap<F, X, R>\n    Self is Told when F is Callable<(X) -> R>\n    public let f: F\n    public var v: X\n    public let r: R\n    public init(f: F, v: X, r: R)\n        self.f = f@move\n        self.v = v@move\n        self.r = r@move\n" +
            "struct Shelf<T is Told>\n    public var kept: T\n    public computed size: i32\n        get() => 1\n    public init(kept: T) => self.kept = kept@move\n    public func count(self: ref/Self) -> i32 => 2\n" +
            "func use {origin e} (f: ((ref{e}/i32) -> ref{e}/i32), v: ref{e}/i32, w: ref{e}/i32, far: ref/i32) -> ref{e}/i32\n";
        CompilationTestHelper.AssertRecordsAtLines(form, declarations + body + Main, records);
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
            "struct Rc {origin a}\n    public let q9: ref{a}/i32\n    public init(q9: ref{a}/i32) => self.q9 = q9\n" +
            "    public func pick {origin z} (self: ref{z}/Self, v: ref{a}/i32, p: ref{z}/i32) -> ref{z}/i32\n        return v\n" +
            "func pick {origin z, origin a} (self0: ref{z}/Rc{a}, v: ref{a}/i32, p: ref{z}/i32) -> ref{z}/i32\n    return v\n" +
            $"func carry {{origin e}} (o: ref/i32, p: ref{{e}}/i32, r0: ref{{e}}/Rc) -> ref{{e}}/i32\n{(held ? "    o outlives e\n" : string.Empty)}    return {call}\n" + Main;
        CompilationTestHelper.AssertRecordsAtLines(form, program, records);
    }

    // SPEC 15.3.6, 15.6.4 steps 1 and 3: a relation that a method states between two slots of its own Type bounds the region of the second by the first's, with no
    // argument beside the receiver, as in a function: hA and hB are unrelated, so the result lives as long as both (call-v, both-v) and no longer (own-i).
    [Theory]
    [InlineData("call-v", "()\n    let r = CALL\n", "")]
    [InlineData("both-v", "ref{v.a and v.b}/i32\n    return CALL\n", "")]
    [InlineData("own-i", "ref{v.b}/i32\n    return CALL\n", "UnprovenOriginRelation_Kd: return CALL")]
    public void ARelationThatAMethodStatesBoundsASlotByAnother(string form, string body, string records)
    {
        foreach (var call in new[] { "v.least()", "least(v)" })
        {
            var program =
                "struct Sh {origin a, origin b}\n    public let x: ref{a}/i32\n    public let y: ref{b}/i32\n    public init(x: ref{a}/i32, y: ref{b}/i32)\n        self.x = x\n        self.y = y\n" +
                "    public func least(self: ref/Self) -> ref{b}/i32\n        a outlives b\n        return self.y\n" +
                "func least(v: ref/Sh) -> ref{v.b}/i32\n    v.a outlives v.b\n    return v.y\n" +
                "func f(v: ref/Sh) -> " + body.Replace("CALL", call, StringComparison.Ordinal) + Main;
            CompilationTestHelper.AssertRecordsAtLines($"{form}: {call}", program, records.Replace("CALL", call, StringComparison.Ordinal));
        }
    }

    // SPEC 15.3.6, 15.6.4 step 1, 15.6.5: a slot of the receiver's Type at a contravariant position is a region of the call too, bounded from below by the receiver and
    // by each argument that names it. two: it takes the lower bound that outlives the other. chain: of a and c neither does, and x must outlive the slot, so
    // both chains are judged. both: T at two variances is invariant, so its Origin stays the receiver's. uniq: so does each Origin behind an exclusive receiver.
    [Theory]
    [InlineData("two-v", "h", "    c outlives a\n", "v.see((h@move, 2))|seeF(v, (h@move, 2))|v + (h@move, 2)", "")]
    [InlineData("chain-v", "hx", "    x outlives a\n    x outlives c\n", "v.call(h@move, x)|callF(v, h@move, x)", "")]
    [InlineData("chain-a-i", "hx", "    x outlives c\n", "v.call(h@move, x)|callF(v, h@move, x)", "UnprovenOriginRelation_Kd")]
    [InlineData("chain-c-i", "hx", "    x outlives a\n", "v.call(h@move, x)", "UnprovenOriginRelation_Kd")]
    [InlineData("chain-c-f-i", "hx", "    x outlives a\n", "callF(v, h@move, x)", "UnprovenOriginContract_Kd")]
    [InlineData("both-v", "n", "    n outlives a\n", "v.see((n, 2))|seeV(v, (n, 2))|v + (n, 2)", "")]
    [InlineData("both-i", "n", "    a outlives n\n", "v.see((n, 2))|seeV(v, (n, 2))|v + (n, 2)", "UnprovenOriginRelation_Kd")]
    [InlineData("uniq-v", "u", "    a outlives c\n", "v.put(h@move)|putF(v, h@move)", "")]
    [InlineData("uniq-i", "u", "    c outlives a\n", "v.put(h@move)|putF(v, h@move)", "UnprovenOriginContract_Kd")]
    public void AContravariantSlotOfTheReceiversTypeIsARegionOfTheCall(string form, string inputs, string relations, string calls, string code)
    {
        const string Reader = "(ref{c}/i32) -> i32, oa: ref{a}/i32, oc: ref{c}/i32";
        var parameters = inputs switch
        {
            "h" => "v: ref/FN{a}, h: " + Reader,
            "hx" => "v: ref/FN{a}, x: ref/i32, h: " + Reader,
            "u" => "v: uniq/FN{a}, h: " + Reader,
            _ => "v: ref/BV<ref{a}/i32>, n: ref/i32",
        };
        foreach (var call in calls.Split('|'))
        {
            var program = Provider("reader") + $"func f {{origin a, origin c}} ({parameters}) -> {(inputs == "u" ? "()" : "i32")}\n{relations}    {(inputs == "u" ? string.Empty : "return ")}{call}\n" + Main;
            CompilationTestHelper.AssertRecordsAtLines($"{form}: {call}", Headed(program), code.Length == 0 ? code : $"{code}: {(inputs == "u" ? string.Empty : "return ")}{call}");
        }
    }

    // SPEC 13.3.4, 15.6.4: a condition of a provider's conformance over the Origins of a construction's own regions, of a value in a body (let) and
    // of Borrows of its locals (local). Fail first: the let was TypeMismatch_Kd; the local was InternalInvariant_Kd until W-666.
    [Theory]
    [InlineData("let", "func f {origin a} (x: ref{a}/i32, y: ref/i32, n: ref{a}/i32) -> ref{y}/i32\n    a outlives y\n    let v = PP.init(x, y)\n    let t = (n, 2)\n    return v + t\n" + Main)]
    [InlineData("local", "public func main()\n    let x = 1\n    let y = 2\n    let v = PP.init(x@ref, y@ref)\n    let t = (x@ref, 2)\n    let r = v + t\n")]
    public void AProviderThatABodyConstructsMeetsItsConditions(string form, string program)
        => CompilationTestHelper.AssertRecordsAtLines(form, Provider("clause") + program, string.Empty);

    // SPEC 8.6.1, 8.6.4, 10.7: a conformance whose reference holds a Function Type with a per-call Origin is the one that its requirement call names, by a premise
    // and as an operator, whatever Origins the call opened (Binding.InstanceContract). Fail first: InternalInvariant_Kd, and CheckFaulted_Kd for the operator.
    [Theory]
    [InlineData("premise", "contract Ap<F>\n    func ap(self: ref/Self, x: i32) -> i32\nstruct S\n    Self is Ap<(ref/i32) -> i32>\n    public let i: i32\n    public init(i: i32) => self.i = i\n    public func ap(self: ref/Self, x: i32) -> i32 => self.i + x\nfunc go<T is Ap<(ref/i32) -> i32>>(t: ref/T) -> i32\n    return t.ap(5)\nfunc f(s: ref/S) -> i32 => go(s)\n")]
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
            "func take {origin d, origin c} (h: (ref{d}/i32) -> ref{c}/i32, x: ref{d}/i32) -> ref{c}/i32 => h(x)\n" +
            "func go(p: ref/i32, h: (ref/i32) -> ref/i32) -> ref{p}/i32\n" + body + Main;
        CompilationTestHelper.AssertRecordsAtLines(form, program, records);
    }

    // SPEC 15.6.1, 15.6.5: a literal that is bound before its call is judged by its own Type as any other argument is. Each row returned the Borrow of `u` at
    // the provider's Origin and, with `a` assigned while `r` is used, read 9 for 5 natively at O0 and O2.
    [Theory]
    [InlineData("slot", "slot", "ref/Keep", "(u, 1)", "Keep.init(one@ref)", "v.z")]
    [InlineData("clause", "clause", "ref/PP", "(u, 1)", "PP.init(one@ref, one@ref)", "v.b")]
    [InlineData("array", "array", "ref/KeepA", "[u]", "KeepA.init(one@ref)", "v.z")]
    [InlineData("generic", "generic", "ref/Box<ref{z}/i32>", "(u, 1)", "Box<ref/i32>.init(one@ref)", "z")]
    [InlineData("base", "slot", "ref/D", "(u, 1)", "D.init(one@ref)", "v.w")]
    public void ALiteralBoundBeforeItsCallCannotOutliveItsParts(string form, string types, string type, string literal, string value, string end)
    {
        var program =
            Provider(types) + $"func pick{(end == "z" ? " {origin z} " : string.Empty)}(u: ref/i32, v: {type}) -> ref{{{end}}}/i32\n    return v + {literal}\n" +
            $"public func main()\n    let one = 1\n    let keep = {value}\n    var a = 5\n    let r = pick(a@ref, keep@ref)\n    a = 9\n    require r == 5 else => $abort(\"the borrowed value changed\")\n";
        CompilationTestHelper.AssertRecordsAtLines(form, program, "UnprovenOriginRelation_Kd: return v + " + literal);
    }

    [Fact]
    public void ALiteralBoundBeforeItsCallKeepsItsOwnOrigin()
    {
        var program =
            Provider("slot") + "func pick {origin z} (u: ref/i32, k: i32, v: ref/Keep{z}, n: ref{z}/i32) -> ref{u and z}/i32\n    return v + (u, k)\n" +
            "public func main() -> ()\n    let one = 1\n    let keep = Keep.init(one@ref)\n    var a = 5\n    let r = pick(a@ref, 1, keep@ref, one@ref)\n    require r == 5 else => $abort(\"the borrowed value changed\")\n";
        ScalarEmissionTest.EmitFixture("CallOriginRelationLiteralOperand", program, string.Empty);
    }

    // SPEC 10.1 step 5, 10.5, 15.3.6: a clause of the callee that names a slot of the receiver's Type at its required side is asked of the slot's region, which has no value while an
    // argument waits: it is no Unknown then, and the selected call's obligation judges it. bound: the slot inside a Contract's argument. callable, result: inside a Function Type.
    [Theory]
    [InlineData("bound-v", "T is Wk<W>", "Pg<ref{c}/i32>", "c", "")]
    [InlineData("bound-i", "T is Wk<W>", "Pg<ref{c}/i32>", "q", "UnprovenConstraint_Kd: return CALL")]
    [InlineData("callable-v", "T is Callable<(W) -> i32>", "((ref{c}/i32) -> i32)", "c", "")]
    [InlineData("callable-i", "T is Callable<(W) -> i32>", "((ref{c}/i32) -> i32)", "q", "UnprovenConstraint_Kd: return CALL")]
    [InlineData("result-v", "T is Callable<(i32) -> W>", "((i32) -> ref{c}/i32)", "c", "")]
    public void AClauseOverASlotWaitsForTheCallThatGivesItsValue(string form, string clause, string supplied, string slot, string records)
    {
        foreach (var call in new[] { "b.runw(p, .None)", "runF(b, p, .None)" })
        {
            var program =
                "contract Wk<W>\nstruct Pg<X>\n    Self is Wk<X>\n    public let x: X\n    public init(x: X) => self.x = x@move\n" +
                $"struct Bw<W>\n    public let o: W\n    public init(o: W) => self.o = o@move\n    public func runw<{clause}>(self: ref/Self, x: ref/T, w: Option<W>) -> i32\n        return 7\n" +
                $"func runF<W, {clause}>(b: ref/Bw<W>, x: ref/T, w: Option<W>) -> i32\n    return 7\n" +
                $"func g {{origin c, origin q}} (r: ref{{c}}/i32, p: ref/{supplied}, b: ref/Bw<ref{{{slot}}}/i32>) -> i32\n    return {call}\n" + Main;
            CompilationTestHelper.AssertRecordsAtLines($"{form}: {call}", Headed(program), records.Replace("CALL", call, StringComparison.Ordinal));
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
    [InlineData("parameter-v", "(z: ref/i32) -> i32\n    let j = z@ref\n    let k = Bw.init(j)\n    return k.eq(j@ref)\n", "")]
    [InlineData("parameter-i", "(z: ref/i32, y: ref/i32) -> i32\n    let j = z@ref\n    let l = y@ref\n    let k = Bw.init(j)\n    return k.eq(l@ref)\n", "UnprovenConstraint_Kd: return k.eq(l@ref)")]
    [InlineData("local-v", "() -> i32\n    let a = 2\n    let i = a@ref\n    let j = i@ref\n    let k = Bw.init(j)\n    return k.eq(j@ref)\n", "")]
    [InlineData("local-two-v", "() -> i32\n    let a = 2\n    let i = a@ref\n    let j = i@ref\n    let b = 3\n    let m = b@ref\n    let l = m@ref\n    let k = Bw.init(j)\n    return k.eq(l@ref)\n", "UnprovenConstraint_Kd: return k.eq(l@ref)")]
    [InlineData("var-v", "() -> i32\n    let a = 2\n    var i = a@ref\n    let j = i@ref\n    let k = Bw.init(j)\n    return k.eq(j@ref)\n", "")]
    [InlineData("clause-v", "() -> i32\n    let a = 2\n    let i = a@ref\n    let j = i@ref\n    let q = Pg.init(j)\n    let k = Bw.init(j)\n    return k.wk(q@ref)\n", "")]
    [InlineData("declared-v", "() -> i32\n    let a = 2\n    let i = a@ref\n    let j = i@ref\n    let q = Pg.init(j)\n    let k = Sl.init(j)\n    return k.run(q@ref)\n", "")]
    [InlineData("order-v", "() -> i32\n    var n = 1\n    var a = 2\n    let m = n@ref\n    let p: Pw{a: origin sA, b: origin sB} = Pw.init(a@ref, m)\n    let b: Bn<Option<ref{sB}/ref{sA}/i32>> = Bn.init(.None)\n    let r = b.runw(p@ref, .None, m)\n    let e = r@follow\n    a = 5\n    return e\n", "")]
    [InlineData("order-i", "() -> i32\n    var n = 1\n    var a = 2\n    let m = n@ref\n    let p: Pw{a: origin sA, b: origin sB} = Pw.init(a@ref, m)\n    let b: Bn<Option<ref{sB}/ref{sA}/i32>> = Bn.init(.None)\n    let r = b.runw(p@ref, .None, m)\n    a = 5\n    return r@follow\n", "ComparisonLoanConflict_Kd: a = 5")]
    [InlineData("narrowed-v", "() -> i32\n    var n = 4\n    var m = 6\n    let i = n@ref\n    let j = i@ref\n    let k = L.init(j@ref)\n    let r = k.top(m@ref)\n    let q = r@follow\n    m = 5\n    return q\n", "")]
    [InlineData("narrowed-i", "() -> i32\n    var n = 4\n    var m = 6\n    let i = n@ref\n    let j = i@ref\n    let k = L.init(j@ref)\n    let r = k.top(m@ref)\n    m = 5\n    return r@follow\n", "ComparisonLoanConflict_Kd: m = 5")]
    [InlineData("two-v", "() -> i32\n    let a = 2\n    let i = a@ref\n    let j = i@ref\n    let q = Pg.init(j)\n    let k = Bw.init(j)\n    let w = Option.Some(j)\n    return k.ow(q@ref, w)\n", "")]
    [InlineData("two-i", "() -> i32\n    let a = 2\n    let i = a@ref\n    let j = i@ref\n    let b = 3\n    let m = b@ref\n    let l = m@ref\n    let q = Pg.init(l)\n    let k = Bw.init(j)\n    let w = Option.Some(j)\n    return k.ow(q@ref, w)\n", "UnprovenConstraint_Kd: return k.ow(q@ref, w)")]
    [InlineData("called-v", "(y: ref/i32) -> i32\n    let n = 1\n    let k = Vm.init(Plain.init(), n@ref, y)\n    let r = k.m(.None)\n    return r@follow\n", "")]
    [InlineData("called-i", "(y: ref/i32) -> ref{y}/i32\n    let n = 1\n    let k = Vm.init(Plain.init(), n@ref, y)\n    let r = k.m(.None)\n    return r\n", "UnsatisfiedOriginRelation_Kd: return r")]
    [InlineData("called-write-v", "() -> i32\n    var n = 1\n    let g = 3\n    let k = Vm.init(Plain.init(), n@ref, g@ref)\n    let r = k.m(.None)\n    let e = r@follow\n    n = 5\n    return e\n", "")]
    [InlineData("called-write-i", "() -> i32\n    var n = 1\n    let g = 3\n    let k = Vm.init(Plain.init(), n@ref, g@ref)\n    let r = k.m(.None)\n    n = 5\n    return r@follow\n", "ComparisonLoanConflict_Kd: n = 5")]
    [InlineData("part-v", "(p: ref/i32, q: ref/i32) -> i32\n    let k = Pw.init(p, q)\n    return k.part((.None, (q, p)))\n", "")]
    [InlineData("part-i", "() -> i32\n    var n = 1\n    let g = 3\n    let k = Pw.init(n@ref, g@ref)\n    let r = k.part((.None, (g@ref, n@ref)))\n    n = 5\n    return r + k.x@follow\n", "ComparisonLoanConflict_Kd: n = 5")]
    [InlineData("first-v", "() -> i32\n    let a = 2\n    let i = a@ref\n    let j = i@ref\n    let q = Pg.init(j)\n    let k = Sl.init(j)\n    return k.first(q@ref, .None)\n", "")]
    [InlineData("built-v", "(p: ref/i32, q: ref/i32) -> i32\n    let r = Vu.init((.None, p, q))\n    return r.inn()@follow\n", "")]
    [InlineData("built-i", "() -> i32\n    var n = 1\n    let g = 3\n    let r = Vu.init((.None, n@ref, g@ref))\n    n = 5\n    return r.inn()@follow\n", "ComparisonLoanConflict_Kd: n = 5")]
    public void ALayerOfTheReceiversTypeGivesEachRegionItsOwnOrigin(string form, string body, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, LayerTypes + "func f" + body + Main, records);

    // SPEC 8.2.3, 15.6.1 (the owner's O-851 (B), DECISIONS R7-M413): a Type identity between two finite Origins is proven from the premises alone, before a call fixes a region, so a receiver
    // whose member or whose Type states one keeps its Origins (Binding.SelectedOccurrence). fixed-v is valid and agrees only at Origins of the call: a limit, as for the function of the same
    // contract (function-v; PLAN G710). contract-v relates a `var`'s region, which its body judges (DECISIONS Q72; TypeIdentityTest.BodyRegions).
    [Theory]
    [InlineData("equal-v", " {origin n} (k: ref/Bw<ref{n}/i32>, x: ref{n}/i32) -> i32\n    return k.at(x, .None)\n", "")]
    [InlineData("other-i", " {origin n} (k: ref/Bw<ref{n}/i32>, x: ref{n}/i32, y: ref/i32) -> i32\n    n outlives y\n    return k.at(x, .Some(y))\n", "UnprovenOriginRelation_Kd: return k.at(x, .Some(y))")]
    [InlineData("fixed-v", " {origin n} (k: ref/Bw<ref{n}/i32>, x: ref/i32) -> i32\n    n outlives x\n    return k.at(x, .None)\n", "UnprovenConstraint_Kd: return k.at(x, .None)")]
    [InlineData("function-v", "(k: ref/i32, x: ref/i32) -> i32\n    k outlives x\n    return ident(k, x)\n", "UnprovenConstraint_Kd: return ident(k, x)")]
    [InlineData("contract-v", " {origin w} (r: ref{w}/i32, s: uniq/ref{w}/i32) -> ()\n    var f = Kr.init(s)\n    each(r, f@uniq)\n", "")]
    public void ATypeIdentityReadsNoOriginThatACallFixes(string form, string body, string records)
    {
        const string Types =
            "struct Bw<W>\n    public let o: W\n    public init(o: W) => self.o = o@move\n    public func at<T is W>(self: ref/Self, x: T, w: Option<W>) -> i32\n        return 7\n" +
            "func ident<T is W, W>(k: W, x: T) -> i32\n    return 7\n" +
            "contract Sink<E>\n    func take(self: uniq/Self, e: E) -> ()\n" +
            "struct Kr {origin a, origin o}\n    a outlives o\n    Self is Sink<ref{a}/i32>\n    let s: uniq{o}/ref{a}/i32\n" +
            "    public init(s: uniq{o}/ref{a}/i32) => self.s = s\n    public func take(self: uniq/Self, e: ref{a}/i32) -> () => self.s@follow = e\n" +
            "func each<F is Sink<ref{x}/i32>>(x: ref/i32, cb: uniq/F) -> ()\n    cb.take(x)\n";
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
        // SPEC 8.2.1: what is asked of I stands on its slot, and the identity of its item in the body of the same declaration.
        var block = site == "block";
        var identity = clause.StartsWith("I.", StringComparison.Ordinal);
        string Slot(string at) => at == site ? identity ? evidence : clause : at == "type" && block && evidence.Length != 0 ? evidence : "I";
        string Line(string at, int indent) => at == site && identity ? new string(' ', indent) + clause + "\n" : string.Empty;
        var body = "associate Output is X\npublic func added(self: ref/Self, right: ref/(X, i32)) -> X => right.0\npublic func m(self: ref/Self, x: X) -> X => x\n".Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var fields = "    public let i: I\n    public let x: X\n    public init(i: I, x: X)\n        self.i = i@move\n        self.x = x\n";
        var types =
            "contract HasOther\ncontract HasItem\n    associate Item\ncontract Same<W>: HasItem\n    Self.(HasItem).Item is W\ncontract Eats<E>\n    func eat(self: ref/Self, e: E) -> i32\n" +
            "struct It {origin s}\n    Self is Copy\n    Self is Same<ref{s}/i32>\n    Self is Eats<ref{s}/i32>\n    associate HasItem.Item is ref{s}/i32\n" +
            "    public let y: ref{s}/i32\n    public init(y: ref{s}/i32) => self.y = y\n    public func eat(self: ref/Self, e: ref{s}/i32) -> i32 => 1\n" +
            $"struct V<{Slot("type")}, X is Copy>\n{Line("type", 4)}" +
            (block ? $"{fields}    Self is Addable<(X, i32)> when {clause}\n{string.Concat(body.Select(static x => $"        {x}\n"))}" : $"    Self is Addable<(X, i32)>\n    {body[0]}\n{fields}{string.Concat(body[1..].Select(static x => $"    {x}\n"))}") +
            $"struct M<X is Copy>\n    public let x: X\n    public init(x: X) => self.x = x\n    public func m<{Slot("method")}>(self: ref/Self, i: I, x: X) -> X\n{Line("method", 8)}        return x\n";
        foreach (var call in site == "method" ? new[] { "k.m(i, y)" } : ["v.m(y)", "v + (y, 2)"])
        {
            foreach (var other in new[] { "x", "w" })
            {
                var use = "func f {origin a} (v: ref/(V<It{a}, ref{a}/i32>), k: ref/(M<ref{a}/i32>), i: It{a}, x: ref{a}/i32, w: ref/i32) -> ref{a}/i32\n" +
                    $"    var y = x\n    y = {other}\n    return {call}\n";
                CompilationTestHelper.AssertRecordsAtLines($"{site}: {clause}: {call}, {other}", types + use + Main, other == "x" ? string.Empty : $"UnprovenOriginRelation_Kd: return {call}");
            }
        }
    }

    // A call that no parameter, clause or relation of its method ties to the receiver's Type opens none of its Origins (Binding.NamesOccurrence): it asks what a call of a
    // method of a Type without Origins asks, also where the evidence of its signature has a declaration that holds no relation (held: T is Keeper). Its row stands alone and is
    // judged once, at the Origins of its use (SPEC 10.1), so a call asks one environment, whatever the number of calls.
    [Theory]
    [InlineData("own", "CF")]
    [InlineData("held", "Sh<Pr>")]
    public void ACallThatNamesNoOriginOfTheReceiverOpensNone(string types, string receiver)
    {
        var (two, four, eight) = (Environments(2), Environments(4), Environments(8));
        Assert.True((four - two, eight - four) == (2, 4), $"{types}: {two} premise environments at 2 calls, {four} at 4, {eight} at 8");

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
            "own" => "func f(v: ref/CF, n: ref/i32) -> ()\n    v.a outlives v.b\n",
            "identity" => "func f {origin c} (v: ref/ZI<It{c}, ref{c}/i32>, n: ref{c}/i32) -> ()\n",
            "callable" => "func f {origin c} (v: ref/CL<((ref{c}/i32) -> ref{c}/i32), ref{c}/i32, ref{c}/i32>, n: ref{c}/i32) -> ()\n",
            _ => "func f(v: ref/PP, n: ref/i32) -> ()\n",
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

            // Under load one allocation of up to 6.8 KB may stand in a window beside the calls' (PLAN G4017): a count that is compared is the least of three windows.
            var allocated = Enumerable.Range(0, conditions ? 3 : 1).Min(_ => AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete));
            Assert.True(valid);
            return allocated;
        }
    }

    // SPEC 8.2.3, 8.3.2, 8.9.2, 8.6.1, 15.6.1 (PLAN G3250, G710): the question is asked of what is proven, not of the clause that states it. relates: `K is Gives` holds by a path whose premise, or whose
    // evidence's premise, compares two Types of which one relates an Origin: K keeps its Origins, so a `var` of K's Type at the receiver's Origins alone proves it. free: no Origin is related, so the call opens
    // the receiver, whose own is unrelated to the argument's. Each has an invalid twin: the `var` also holds a value at another Origin; the result is asked at the receiver's.
    [Theory]
    [InlineData("a premise with an argument", "relates", "K is Gives", "Wh<It{a}, ~>")]
    [InlineData("a premise that is an identity", "relates", "K is Gives", "Wi<It{a}, ~>")]
    [InlineData("two conformances deep", "relates", "K is Gives", "Wr<Wr<Wh<It{a}, ~>>>")]
    [InlineData("two paths, the first proven", "relates", "K is Gives", "Th<It{a}, ~, ref{b}/i32>")]
    [InlineData("two paths, the second proven", "relates", "K is Gives", "Th<It{a}, ref{b}/i32, ~>")]
    [InlineData("a Copy by a premise", "relates", "K is Copy", "Co<It{a}, ~>")]
    [InlineData("a premise on one Type", "free", "K is Gives", "Wm<It{a}, ~>")]
    [InlineData("a circle of premises", "free", "K is Gives", "Cy<Rn<~>, ~>")]
    [InlineData("an argument without an Origin", "free", "K is Eats<i32>", "At")]
    [InlineData("an identity without an Origin", "free", "K.(HasItem).Item is i32", "At")]
    [InlineData("an operand among several", "free", "K is Eats<i32> or HasOther", "At")]
    public void AReceiverKeepsItsOriginsWhereItsProofRelatesThem(string form, string expected, string clause, string type)
    {
        const string A = "ref{a}/i32";
        var pair = (string name, string clauses, string slot = "F") => $"struct {name}<{slot}, T>\n    public let f: F\n    public let t: T\n    public init(f: F, t: T)\n        self.f = f@move\n        self.t = t@move\n{clauses}";
        const string Out = "        associate Gives.Out is T\n";
        var identity = clause.StartsWith("K.(HasItem)", StringComparison.Ordinal);
        var types =
            "contract HasOther\ncontract HasItem\n    associate Item\ncontract Eats<E>\n    func eat(self: ref/Self, e: E) -> i32\ncontract Mark\ncontract Gives\n    associate Out\ncontract Ga: Gives\ncontract Gb: Gives\ncontract Keyed\n    associate Key\n" +
            "struct It {origin s}\n    Self is Copy\n    Self is Mark\n    Self is Eats<ref{s}/i32>\n    Self is HasItem\n    associate Item is ref{s}/i32\n    public let y: ref{s}/i32\n    public init(y: ref{s}/i32) => self.y = y\n" +
            "    public func eat(self: ref/Self, e: ref{s}/i32) -> i32 => 1\n" +
            "struct At\n    Self is Eats<i32>\n    Self is HasItem\n    associate Item is i32\n    public init() => ()\n    public func eat(self: ref/Self, e: i32) -> i32 => e\n" +
            pair("Wh", "    Self is Gives when F is Eats<T>\n" + Out) + pair("Wi", "    Self is Gives when F.(HasItem).Item is T\n" + Out, "F is HasItem") + pair("Wm", "    Self is Gives when F is Mark\n" + Out) +
            $"struct Th<F, T, U>\n    public let f: F\n    public let t: T\n    public let u: U\n    Self is Ga when F is Eats<T>\n{Out}    Self is Gb when F is Eats<U>\n{Out}" + pair("Co", "    Self is Copy when F is Copy, T is Copy, F is Eats<T>\n") +
            "struct Wr<F>\n    public let f: F\n    public init(f: F) => self.f = f@move\n    Self is Gives when F is Gives\n        associate Out is F.(Gives).Out\n" +
            "struct Rn<T>\n    Self is Keyed\n    associate Key is Cy<Rn<T>, T>\n    public let t: Option<T>\n    public init() => self.t = .None\n" +
            pair("Cy", $"    Self is Ga when F.(Keyed).Key is Gives\n{Out}    Self is Gb when T is Copy\n{Out}", "F is Keyed") +
            $"struct V<{(identity ? "K is HasItem" : clause)}, X is Copy>\n{(identity ? $"    {clause}\n" : string.Empty)}    public let k: K\n    public let x: X\n    public init(k: K, x: X)\n        self.k = k@move\n        self.x = x\n" +
            "    public func m(self: ref/Self, x: X) -> X => x\n    public func mk(self: ref/Self, k: K) -> K => k@move\n";
        var k = type.Replace("~", A, StringComparison.Ordinal);
        var receiver = $"V<{k}, {A}>";
        var inputs = $"v: ref/({receiver}), k0: {k}, w0: {k.Replace("{a}", "{b}", StringComparison.Ordinal)}";
        foreach (var valid in new[] { true, false })
        {
            var (use, line) = expected == "relates"
                ? ($"func f {{origin a, origin b}} ({inputs}) -> {k}\n    var k = k0@move\n{(valid ? string.Empty : "    k = w0@move\n")}    return v.mk(k@move)\n", "return v.mk(k@move)")
                : ($"func f {{origin a}} (v: ref/({receiver}), x: ref/i32) -> ref{{{(valid ? "a and x" : "a")}}}/i32\n    return v.m(x)\n", "return v.m(x)");
            CompilationTestHelper.AssertRecordsAtLines($"{form}, {(valid ? "valid" : "invalid")}", types + use + Main, valid ? string.Empty : $"UnprovenOriginRelation_Kd: {line}");
        }
    }

    // SPEC 8.3.2, 8.6.1, 10.7, 15.6.4 step 1 (the owner's O-1285): a call opens an Origin of its receiver's Type where what it proves of the opened Type is proven for any choice of it (Binding.UnprovenRegions).
    // callable: a clause holds by a Callable, whose Origin part Final judges: the result at c is above every choice, the input at c below none. inner: the clause stands in a part of the operand alone (inner-i: no choice makes both one well-formed Type). copy: a
    // capability holds by the Callable. listed: beside a comparison, which keeps its own Origins alone. or: under a connective. when, block: a premise of the operator's conformance, of the method's block. part: no
    // path compares U. compared: a comparison names the argument's own Origin, so no choice of it is proven, by an operator as by a method. two: two arguments at one shortened Type, in both orders. owned: no Origin but static. premise: the caller's own premise proves the clause, at the receiver's Origins alone.
    // premises: an Origin inside a premise's identity. Each on a cold and on a warm pass.
    [Theory]
    [InlineData("callable-v", "(v: ref/(Vk<Ca<FN, OA, RA>>), k: Ca<FN, RA, OC>) -> i32", "v + (k@move, 2)|v.added((k@move, 2)@ref)", "")]
    [InlineData("callable-same-v", "(v: ref/(Vk<Ca<FN, OA, RA>>), k: Ca<FN, RA, RA>) -> i32", "v + (k@move, 2)|v.added((k@move, 2)@ref)", "")]
    [InlineData("callable-i", "(v: ref/(Vk<Ca<FN, OA, RA>>), k: Ca<FN, OC, RA>) -> i32", "v + (k@move, 2)|v.added((k@move, 2)@ref)", "UnprovenConstraint_Kd: return CALL")]
    [InlineData("inner-v", "(v: ref/(Wk<Vk<Ca<FN, OA, RA>>>), k: Vk<Ca<FN, RA, OC>>) -> i32\n    a outlives c", "v + (k@move, 2)|v.added((k@move, 2)@ref)", "")]
    [InlineData("inner-i", "(v: ref/(Wk<Vk<Ca<FN, OA, RA>>>), k: Vk<Ca<((RC) -> RC), OC, RC>>) -> i32", "v + (k@move, 2)|v.added((k@move, 2)@ref)", "UnprovenOriginRelation_Kd: return CALL")]
    [InlineData("copy-v", "(v: ref/(Vc<Cc<FN, OA, RA>>), k: Cc<FN, RA, OC>) -> i32", "v + (k@move, 2)|v.added((k@move, 2)@ref)", "")]
    [InlineData("copy-i", "(v: ref/(Vc<Cc<FN, OA, RA>>), k: Cc<FN, OC, RA>) -> i32", "v + (k@move, 2)|v.added((k@move, 2)@ref)", "UnprovenConstraint_Kd: return CALL")]
    [InlineData("listed-v", "(v: ref/(Vk<Cb<FN, OA, RA, It{a}, RA>>), k: Cb<FN, RA, OC, It{a}, RA>) -> i32", "v + (k@move, 2)|v.added((k@move, 2)@ref)", "")]
    [InlineData("listed-i", "(v: ref/(Vk<Cb<FN, OA, RA, It{a}, RA>>), k: Cb<FN, OC, RA, It{a}, RA>) -> i32", "v + (k@move, 2)|v.added((k@move, 2)@ref)", "UnprovenConstraint_Kd: return CALL")]
    [InlineData("or-v", "(v: ref/(Vo<FN, OA, RA>), g: FN, x: RA, e: OC) -> i32", "v + ((g@move, x, e), 2)|v.added(((g@move, x, e), 2)@ref)", "")]
    [InlineData("or-i", "(v: ref/(Vo<FN, OA, RA>), g: FN, x: OC, e: RA) -> i32", "v + ((g@move, x, e), 2)|v.added(((g@move, x, e), 2)@ref)", "UnprovenConstraint_Kd: return CALL")]
    [InlineData("when-v", "(v: ref/(Wn<FN, OA, RA>), g: FN, x: RA, e: OC) -> i32", "v + ((g@move, x, e), 2)|v.m(((g@move, x, e), 2)@ref)", "")]
    [InlineData("when-i", "(v: ref/(Wn<FN, OA, RA>), g: FN, x: OC, e: RA) -> i32", "v + ((g@move, x, e), 2)|v.m(((g@move, x, e), 2)@ref)", "UnprovenConstraint_Kd: return CALL")]
    [InlineData("part-v", "(v: ref/(Vp<W3<It{a}, RA, RA>>), k: W3<It{a}, RA, OC>) -> W3<It{a}, RA, ref{a and c}/i32>", "v + (k, 2)|v.m(k)", "")]
    [InlineData("part-i", "(v: ref/(Vp<W3<It{a}, RA, RA>>), k: W3<It{a}, RA, OC>) -> W3<It{a}, RA, RA>", "v + (k, 2)|v.m(k)", "UnprovenOriginRelation_Kd: return CALL")]
    [InlineData("compared-i", "(v: ref/(Zi<It{a}, RA>), x: OC) -> ref{a and x}/i32", "v + (x, 2)|v.m(x)", "UnprovenOriginRelation_Kd: return CALL")]
    [InlineData("two-v", "(v: ref/(Vk<Ca<FN, OA, RA>>), k: ref/(Ca<FN, RA, OC>), l: ref/(Ca<FN, RA, RA>)) -> i32", "v.both(k, l)|v.both(l, k)", "")]
    [InlineData("two-i", "(v: ref/(Vk<Ca<FN, OA, RA>>), k: ref/(Ca<FN, OC, RA>), l: ref/(Ca<FN, RA, RA>)) -> i32", "v.both(k, l)|v.both(l, k)", "UnprovenConstraint_Kd: return CALL")]
    [InlineData("owned-v", "(v: ref/(Vw<ref{static}/i32>), k: ref{static}/i32) -> i32", "v + (k, 2)|v.added((k, 2)@ref)", "")]
    [InlineData("premise-v", "<S is Src, J>(s: ref/S, v: ref/(Vq<Pr<J, OA>>), k: ref/(Pr<J, RA>)) -> bool\n    S.(Src).Item is Pr<J, RA>", "v.same(k)", "")]
    public void ACallOpensWhatItsProofNeedsNoOriginOf(string form, string head, string calls, string records)
    {
        var fields = (string names) => string.Concat(names.Split(' ').Select(static x => $"    public let {x[..1]}: {x[1..]}\n"));
        const string Added = "    associate Output is i32\n    public func added(self: ref/Self, right: ref/(K, i32)) -> i32 => 1\n";
        var types =
            "contract Nope\ncontract Gives\ncontract HasItem\n    associate Item\ncontract Eats<E>\n    func eat(self: ref/Self, e: E) -> i32\ncontract Src\n    associate Item\n    Item is Equatable\n" +
            "struct It {origin s}\n    Self is Copy\n    Self is Eats<ref{s}/i32>\n    Self is HasItem\n    associate Item is ref{s}/i32\n    public let y: ref{s}/i32\n    public func eat(self: ref/Self, e: ref{s}/i32) -> i32 => 1\n" +
            $"struct Zi<I is HasItem, X is Copy>\n    I.(HasItem).Item is X\n    Self is Addable<(X, i32)>\n    associate Output is X\n    public func added(self: ref/Self, right: ref/(X, i32)) -> X => right.0\n    public func m(self: ref/Self, x: X) -> X => x\n{fields("iI xX")}" +
            $"struct Ca<F, X, E>\n    Self is Gives when F is Callable<(X) -> E>\n{fields("gF xX eE")}" +
            $"struct Cb<F, X, E, I, T>\n    Self is Gives when F is Callable<(X) -> E>, I is Eats<T>\n{fields("gF xX eE iI tT")}" +
            $"struct Cc<F, X, E>\n    Self is Copy when X is Copy, E is Copy, F is Callable<(X) -> E>\n{fields("xX eE")}" +
            $"struct W3<F is Copy, T is Copy, U is Copy>\n    Self is Copy\n    Self is Gives when F is Eats<T>\n{fields("fF tT uU")}" +
            $"struct Vk<K is Gives>\n    Self is Addable<(K, i32)>\n{Added}    public func both(self: ref/Self, x: ref/K, y: ref/K) -> i32 => 1\n{fields("kK")}" +
            $"struct Vc<K is Copy>\n    Self is Addable<(K, i32)>\n{Added}{fields("kK")}" +
            $"struct Vw<K is Owned>\n    Self is Addable<(K, i32)>\n{Added}{fields("kK")}" +
            $"struct Wk<K>\n    Self is Addable<(K, i32)>\n{Added}{fields("kK")}" +
            $"struct Vp<K is Gives and Copy>\n    Self is Addable<(K, i32)>\n    associate Output is K\n    public func added(self: ref/Self, right: ref/(K, i32)) -> K => right.0\n    public func m(self: ref/Self, k: K) -> K => k\n{fields("kK")}" +
            $"struct Vo<F is Callable<(X) -> E> or Nope, X, E>\n    Self is Addable<((F, X, E), i32)>\n{Added.Replace("(K, i32)", "((F, X, E), i32)", StringComparison.Ordinal)}{fields("gF xX eE")}" +
            $"struct Wn<F, X, E>\n{fields("gF xX eE")}    Self is Addable<((F, X, E), i32)> when F is Callable<(X) -> E>\n        associate Output is i32\n" +
            "        public func added(self: ref/Self, right: ref/((F, X, E), i32)) -> i32 => 1\n        public func m(self: ref/Self, right: ref/((F, X, E), i32)) -> i32 => 1\n" +
            $"struct Pr<F, T>\n{fields("fF tT")}    Self is Equatable when F is Equatable, T is Equatable\n        public func equals(self: ref/Self, other: ref/Self) -> bool => self.t == other.t\n" +
            $"struct Vq<K is Equatable>\n{fields("kK")}    public func same(self: ref/Self, k: ref/K) -> bool => self.k == k@follow\n";
        var use = head.Insert(head.IndexOf('(', StringComparison.Ordinal), " {origin a, origin c} ").Replace("FN", "((RA) -> RA)", StringComparison.Ordinal).Replace("RA", "ref{a}/i32", StringComparison.Ordinal).Replace("RC", "ref{c}/i32", StringComparison.Ordinal)
            .Replace("OA", "ref{a}/i32", StringComparison.Ordinal).Replace("OC", "ref{c}/i32", StringComparison.Ordinal);
        foreach (var call in calls.Split('|'))
        {
            var (program, expected) = (Headed($"{types}func f{use}\n    return {call}\n{Main}"), records.Replace("CALL", call, StringComparison.Ordinal));
            CompilationTestHelper.AssertRecordsAtLines($"{form}: {call}", program, expected);
            var c = MinimalEmissionTest.Analyze(program);
            var bound = c.Bind().IsComplete;
            c.Binding.CheckStartup(OutputKind.Application);
            Assert.True((c.Analyze().IsVerified && bound) == (records.Length == 0), $"{form}: {call}, the warm pass: {MinimalEmissionTest.Describe(c)}");
        }
    }

    // SPEC 8.3.3, 15.6.1 (Q-1720's join with Q-1719): a Callable's relation that one condition left to the body proves every condition that needs it, whichever the Type's formation asked and whichever the
    // use asks. Fail-before: every -v was refused at Held.init, while a proof found the relation by the condition that left it.
    [Theory]
    [InlineData("the use asks for uniq-v", "Gives", "Gives2", "G.ten@ref", "")]
    [InlineData("the formation asks for uniq-v", "Gives2", "Gives", "G.ten@ref", "")]
    [InlineData("the use asks for uniq-i", "Gives", "Gives2", "own[0]@ref", "UnsatisfiedOriginRelation_Kd: let w = Held.init(W.init(s@move, c)) | UnsatisfiedOriginRelation_Kd: let n = use(w.k@ref)")]
    [InlineData("the formation asks for uniq-i", "Gives2", "Gives", "own[0]@ref", "UnsatisfiedOriginRelation_Kd: let w = Held.init(W.init(s@move, c)) | UnsatisfiedOriginRelation_Kd: let n = use(w.k@ref)")]
    public void ARelationLeftToTheBodyProvesEveryConditionThatNeedsIt(string form, string held, string used, string given, string records)
    {
        var program = "func sink(x: ref{static}/i32) -> i32 => 1\ngroup G\n    public let ten: i32 = 10\ncontract Gives\n    func go(self: ref/Self) -> i32\ncontract Gives2\n    func go2(self: ref/Self) -> i32\n" +
            "struct W<F, X>\n    Self is Gives when F is Callable<(X) -> i32>, X is Copy\n        public func go(self: ref/Self) -> i32 => self.f(self.x)\n" +
            "    Self is Gives2 when F is Callable<uniq, (X) -> i32>, X is Copy\n        public func go2(self: ref/Self) -> i32 => 2\n    public let f: F\n    public let x: X\n    public init(f: F, x: X)\n        self.x = x@move\n        self.f = f@move\n" +
            $"struct Held<K is {held}>\n    public let k: K\n    public init(k: K) => self.k = k@move\nfunc use<K is {used}>(k: ref/K) -> i32\n    return k.{(used == "Gives" ? "go" : "go2")}()\n" +
            $"public func main()\n    let own: Array<i32> = [343, 7]\n    let s: (ref{{static}}/i32) -> i32 = sink\n    var c = {given}\n    let w = Held.init(W.init(s@move, c))\n    let n = use(w.k@ref)\n";
        CompilationTestHelper.AssertRecordsAtLines(form, program, records);
    }

    // SPEC 15.6.1, 15.8.2 (PLAN G4012): a body that forms a Type whose clause is a Callable owes what it needs over the regions of the body, by a path too, as a call does, and a written Type of a `let` once
    // the declaration has fixed its Origins. The formation supplies nothing: who runs the callback does, which stores the Borrow of `near`, refused where `near` ends before `keep` is read.
    [Theory]
    [InlineData("a construction", "var o = Once.init(put@move, n)\no.run()")]
    [InlineData("the result of a call", "var o = wrap(put@move, n)\no.run()")]
    [InlineData("a Type that makes another of itself", "var o = Once.init(put@move, n).again()\no.run()")]
    [InlineData("a Field of another Type", "var r = Room.init(Once.init(put@move, n))\nr.held.run()")]
    [InlineData("a Pattern", "match Option.Some(Once.init(put@move, n))\n    .Some(var o) => o.run()\n    .None => ()")]
    [InlineData("a path of another Type", "var g = Gun.init(Shot.init(put@move, n))\ng.shoot()")]
    [InlineData("a written Type of a let", "var slots: Option<(ref{origin t}/i32, ref{origin x}/i32)> = .None\nlet give: (ref{t}/i32) -> ref{t}/i32 = same\nlet m: Map<((ref{x}/i32) -> ref{x}/i32), ref{origin y}/i32, ref{origin z}/i32> = Map.init(give@move, n)\nkeep = m.run()")]
    [InlineData("a written Type of a let, from a call", "var slots: Option<(ref{origin t}/i32, ref{origin x}/i32)> = .None\nlet give: (ref{t}/i32) -> ref{t}/i32 = same\nlet m: Map<((ref{x}/i32) -> ref{x}/i32), ref{origin y}/i32, ref{origin z}/i32> = made(give@move, n)\nkeep = m.run()")]
    public void ACallbackThatABodyKeepsIsJudgedWithTheBody(string form, string body)
    {
        const string Init = "    public init(f: F, x: X)\n        self.x = x@move\n        self.f = f@move\n";
        const string Slots = "F is Callable<uniq, (X) -> ()>, X is Copy";
        const string Run = "(self: uniq/Self) -> ()\n        let x = self.x\n        self.f(x)\n";
        const string Types = $"struct Once<{Slots}>\n    public var f: F\n    public let x: X\n{Init}    public func run{Run}    public func again(self: owner/Self) -> Once<F, X> => Once.init(self.f@move, self.x)\n" +
            "struct Room<T>\n    public var held: T\n    public init(held: T) => self.held = held@move\n" + $"func wrap<{Slots}>(f: F, x: X) -> Once<F, X>\n    return Once.init(f@move, x)\n" +
            "contract Fires\n    func fire(self: uniq/Self) -> ()\nstruct Shot<F, X>\n    Self is Fires when F is Callable<uniq, (X) -> ()>, X is Copy\n        public func fire(self: uniq/Self) -> ()\n            let x = self.x\n            self.f(x)\n" +
            $"    public var f: F\n    public let x: X\n{Init}struct Gun<S is Fires>\n    public var s: S\n    public init(s: S) => self.s = s@move\n    public func shoot(self: uniq/Self) -> () => self.s.fire()\n" +
            $"struct Map<F is Callable<(X) -> R>, X is Copy, R>\n    public let f: F\n    public let x: X\n{Init}    public func run(self: ref/Self) -> R => self.f(self.x)\n" +
            "func made<F is Callable<(X) -> R>, X is Copy, R>(f: F, x: X) -> Map<F, X, R>\n    return Map.init(f@move, x)\nfunc same(x: ref/i32) -> ref/i32 => x\n";
        const string Near = "let near: Array<i32> = [11, 12]\n";
        foreach (var ends in new[] { false, true })
        {
            var program = Types + "public func main()\n    let far: Array<i32> = [343, 7]\n" + (ends ? string.Empty : "    " + Near) + "    var keep: ref{origin k}/i32 = far[1]@ref\n    if far.length == 2\n" + (ends ? "        " + Near : string.Empty) +
                "        var n = near[0]@ref\n        let put = func [keep@uniq] (x: ref{k}/i32) -> () => keep@follow = x\n" + $"        {body.Replace("\n", "\n        ", StringComparison.Ordinal)}\n    Console.writeLine(\"\\(keep@follow)\")\n";
            CompilationTestHelper.AssertRecordsAtLines($"{form}, {(ends ? "near ends" : "near stays")}", program, ends ? "ComparisonLoanConflict_Kd: " + Near.TrimEnd() : string.Empty);
        }
    }

    // SPEC 15.6.1, 23.1.2 (PLAN G4012): each Type that the body forms and each use has its own record of a clause that fails, and a written one no second record beside it.
    [Fact]
    public void AWrittenTypeTellsItsClauseOnce()
    {
        const string Program = "func sink(x: ref{static}/i32) -> i32 => 1\ncontract Gives\n    func go(self: ref/Self) -> i32\nstruct W<F, X>\n    Self is Gives when F is Callable<(X) -> i32>, X is Copy\n        public func go(self: ref/Self) -> i32 => self.f(self.x)\n" +
            "    public let f: F\n    public let x: X\n    public init(f: F, x: X)\n        self.x = x@move\n        self.f = f@move\nstruct Vk<K is Gives>\n    public let k: K\n    public init(k: K) => self.k = k@move\nfunc use<K is Gives>(v: ref/Vk<K>) -> i32\n    return v.k.go()\n" +
            "func f(own: ref/i32) -> i32\n    let s: (ref{static}/i32) -> i32 = sink\n    var c = own\n    let w: Vk<W<((ref{static}/i32) -> i32), ref{origin x}/i32>> = Vk.init(W.init(s@move, c))\n    return use(w@ref)\n";
        OriginRelationDiagnosticTest.AssertRecords("own", Program, "UnprovenConstraint_Kd Vk<W<((ref{static}/i32) -> i32), ref{origin x}/i32>>; UnprovenOriginRelation_Kd Vk.init(W.init(s@move, c)); UnprovenOriginRelation_Kd use(w@ref)", null);
    }

    // SPEC 8.8.2, 8.9.2, 10.8, 15.6.1 (DECISIONS R7-M390): the relations that proving a path's `when` condition or an alternative of an `or` needs bound no region of the call; it owes them against the solution, each way's, unless a
    // way that is Proven needs nothing. So a `var`, whose regions the body decides, proves the receiver's clause at the receiver's Origins (needed), and one that also holds a value at an unrelated Origin does not, but where another way
    // is free. `~` is the Origin of the second value. The clause stands on the receiver's Type, for an operator and a method, on the method and on a function; with no path (alternative, own) no conformance publishes a condition.
    [Theory]
    [InlineData("one way", "needed", "K is Gives", "Gives when F is Callable<(X) -> i32>", "FN, ~, It")]
    [InlineData("a way that fails after it", "needed", "K is Gives", "Ga when F is Callable<(X) -> i32>|Gb when T is Nope", "FN, ~, It")]
    [InlineData("a way that fails before it", "needed", "K is Gives", "Ga when T is Nope|Gb when F is Callable<(X) -> i32>", "FN, ~, It")]
    [InlineData("a free way after it", "free", "K is Gives", "Ga when F is Callable<(X) -> i32>|Gb when T is Mark", "FN, ~, It")]
    [InlineData("a free way before it", "free", "K is Gives", "Ga when T is Mark|Gb when F is Callable<(X) -> i32>", "FN, ~, It")]
    [InlineData("two Callables", "needed", "K is Gives", "Ga when F is Callable<(X) -> i32>|Gb when T is Callable<(X) -> i32>", "FN, ~, FN")]
    [InlineData("a result at static", "needed", "K is Gives", "Gives when F is Callable<(X) -> T>", "((RA) -> ref{static}/i32), ~, RA")]
    [InlineData("alternative, by a path", "needed", "K is Gives or Nope", "Gives when F is Callable<(X) -> i32>", "FN, ~, It")]
    [InlineData("alternative, own", "needed", "F is Callable<(X) -> i32> or Nope", "", "FN, ~, It")]
    public void ACallOwesTheCallableThatAWayOfItsReceiverNeeds(string form, string expected, string clause, string paths, string arguments)
    {
        var stage = string.Concat(paths.Split('|', StringSplitOptions.RemoveEmptyEntries).Select(static x => $"    Self is {x}\n"));
        var types = "contract Mark\ncontract Nope\ncontract Gives\ncontract Ga: Gives\ncontract Gb: Gives\nstruct It\n    Self is Mark\n    public let n: i32\n" +
            $"struct W<F, X, T>\n{stage}    public let f: F\n    public let x: X\n    public let t: T\n";
        const string Fields = "    public let k: K\n    public let f: F\n    public let x: X\n";
        const string Taken = "(self: ref/Self, k: K, f: F, x: X) -> i32";
        var slots = clause[0] == 'K' ? $"{clause}, F, X" : $"K, {clause}, X";
        foreach (var (at, declared, call) in new[]
        {
            ("the operator", $"struct V<{slots}>\n    Self is Addable<((K, F, X), i32)>\n    associate Output is i32\n{Fields}    public func added(self: ref/Self, right: ref/((K, F, X), i32)) -> i32 => right.1\n", "v + ((k@move, g@move, x), 2)"),
            ("the Type", $"struct V<{slots}>\n{Fields}    public func mk{Taken} => 1\n", "v.mk(k@move, g@move, x)"),
            ("the method", $"struct V<K, F, X>\n{Fields}    public func mk{Taken}\n        {clause}\n        return 1\n", "v.mk(k@move, g@move, x)"),
            ("a function", $"struct V<K, F, X>\n{Fields}func mk<{slots}>(k: K, f: F, x: X) -> i32\n    return 1\n", "mk(k@move, g@move, x)"),
        })
        {
            foreach (var other in new[] { false, true })
            {
                var stated = (string origin) => $"W<{arguments.Replace("FN", "((RA) -> i32)", StringComparison.Ordinal).Replace("RA", "ref{a}/i32", StringComparison.Ordinal).Replace("~", $"ref{{{origin}}}/i32", StringComparison.Ordinal)}>";
                var inputs = $"v: ref/(V<{stated("a")}, ((ref{{a}}/i32) -> i32), ref{{a}}/i32>), k0: {stated("a")}, k1: {stated("c")}, g: ((ref{{a}}/i32) -> i32), x0: ref{{a}}/i32, x1: ref{{c}}/i32";
                var use = $"func f {{origin a, origin c}} ({inputs}) -> i32\n    var k = k0@move\n    var x = x0\n{(other ? "    k = k1@move\n    x = x1\n" : string.Empty)}    return {call}\n";
                CompilationTestHelper.AssertRecordsAtLines($"{form}, {at}, {(other ? "two values" : "one value")}", types + declared + use + Main, other && expected == "needed" ? $"UnprovenOriginRelation_Kd: return {call}" : string.Empty);
            }
        }
    }

    // The everyday form of the first row (the Coordinator's e4): a stage pushed into a pipe over references, by a `var`; the twin's stage may also hold a value at another Origin.
    [Theory]
    [InlineData("", "")]
    [InlineData("    k = n@move\n", "UnprovenOriginRelation_Kd: return p.push(k@move)")]
    public void AStageIsPushedIntoAPipeOverReferences(string second, string expected)
    {
        var program = "contract Stage\nstruct Map<F, X, E>\n    Self is Stage when F is Callable<(X) -> E>\n    public let f: F\n    public let x: X\n    public let e: E\n" +
            "struct Pipe<K is Stage>\n    public let k: K\n    public func push(self: ref/Self, k: K) -> i32 => 1\n" +
            "func use {origin a} (p: ref/Pipe<Map<((ref{a}/i32) -> i32), ref{a}/i32, i32>>, m: Map<((ref{a}/i32) -> i32), ref{a}/i32, i32>, n: Map<((ref{a}/i32) -> i32), ref/i32, i32>) -> i32\n" +
            $"    var k = m@move\n{second}    return p.push(k@move)\n{Main}";
        CompilationTestHelper.AssertRecordsAtLines(second, program, expected);
    }

    // SPEC 8.9.2, 15.6.4 step 3 (PLAN G3923, G3921 (2)): a Type meets its Contract by a Callable or by an Origin relation, and the value of a `var` has the second way alone. The regions of the `var` serve the first before one is known to hold, so the
    // use is at a limit; it is a fault of the program only where the relation is not known either. By an operator, whose use owes its premise beside the formation, alike. `let` in place of `var`: accepted.
    [Theory]
    [InlineData("var", "    p outlives q\n", "Unsupported_Kd")]
    [InlineData("var", "", "UnprovenOriginRelation_Kd")]
    [InlineData("let", "    p outlives q\n", "")]
    [InlineData("let", "", "UnprovenOriginRelation_Kd")]
    public void AUseWhoseOtherWayHoldsEndsInTheLimit(string kept, string relation, string expected)
    {
        const string ByCall = "ByCall when F is Callable<(X) -> i32>";
        const string ByRead = "ByRead when R is Reader";
        foreach (var (first, last) in new[] { (ByCall, ByRead), (ByRead, ByCall) })
        {
            foreach (var call in new[] { "pipe.push(k@move)", "pipe + (k@move, 2)" })
            {
                var program = "contract Reader\n    associate Item\nstruct Row {origin a, origin b}\n    Self is Reader\n    associate Item is ref{b}/ref{a}/i32\n    public let name: ref{a}/i32\n    public let key: ref{b}/i32\n" +
                    "contract Stage\ncontract ByCall: Stage\ncontract ByRead: Stage\n" +
                    $"struct Step<F, X, R>\n    Self is {first}\n    Self is {last}\n    public let f: F\n    public let x: X\n    public let r: R\n" +
                    "struct Pipe<K is Stage>\n    Self is Addable<(K, i32)>\n    associate Output is i32\n    public let k: K\n    public func push(self: ref/Self, k: K) -> i32 => 1\n" +
                    "    public func added(self: ref/Self, right: ref/(K, i32)) -> i32 => right.1\n" +
                    "func use {origin a} (p: ref/i32, q: ref/i32, pipe: ref/Pipe<Step<((ref{a}/i32) -> i32), ref{a}/i32, Row{a: p, b: q}>>, next: Step<((ref{a}/i32) -> i32), ref/i32, Row{a: p, b: q}>) -> i32\n" +
                    $"{relation}    {kept} k = next@move\n    return {call}\n{Main}";
                CompilationTestHelper.AssertRecordsAtLines($"{first}, then {last}: {kept}, {relation}, {call}", program, expected.Length == 0 ? string.Empty : $"{expected}: return {call}");
            }
        }
    }

    // SPEC 8.9.2: a way that is itself open at the call (I is a PA in two ways, one by a relation, one over regions that have not closed) needs something yet, so the call owes the Callable of the way beside it.
    [Theory]
    [InlineData("    c outlives a\n", "")]
    [InlineData("", "UnprovenOriginRelation_Kd: return mk(k@move)")]
    public void AWayThatIsOpenFreesNoOther(string relation, string expected)
    {
        const string Called = "Ga when F is Callable<(X) -> i32>";
        const string Open = "Gb when I is PA";
        foreach (var (first, last) in new[] { (Called, Open), (Open, Called) })
        {
            var program = "contract HasItem\n    associate Item\ncontract Eats<E>\ncontract PA\ncontract CA: PA\ncontract CB: PA\ncontract Gives\ncontract Ga: Gives\ncontract Gb: Gives\n" +
                "struct Two {origin p, origin q}\n    Self is HasItem\n    associate Item is ref{q}/ref{p}/i32\n    public let x: ((ref{p}/i32) -> ref{p}/i32)\n    public let y: ((ref{q}/i32) -> ref{q}/i32)\n" +
                "struct It {origin s}\n    Self is Eats<ref{s}/i32>\n    public let y: ((ref{s}/i32) -> ref{s}/i32)\n" +
                "struct In<T, G, X>\n    Self is CA when T is HasItem\n    Self is CB when G is Eats<X>\n    public let t: T\n    public let g: G\n    public let x: X\n" +
                $"struct W<F, X, I>\n    Self is {first}\n    Self is {last}\n    public let f: F\n    public let x: X\n    public let i: I\n" +
                "func mk<K is Gives>(k: K) -> i32\n    return 1\n" +
                "func f {origin a, origin c, origin p, origin q, origin e} (k0: W<((ref{a}/i32) -> i32), ref{a}/i32, In<Two{p: p, q: q}, It{e}, ref{a}/i32>>, k1: W<((ref{a}/i32) -> i32), ref{c}/i32, In<Two{p: p, q: q}, It{e}, ref{a}/i32>>, " +
                $"u: ref{{p}}/i32, w: ref{{q}}/i32, z: ref{{e}}/i32) -> i32\n{relation}    var k = k0@move\n    k = k1@move\n    return mk(k@move)\n{Main}";
            CompilationTestHelper.AssertRecordsAtLines($"{first}, then {last}: {relation}", Headed(program), expected);
        }
    }

    // SPEC 8.2.3, 8.6.1, 15.6.4 (PLAN G3250, G710): a comparison keeps the receiver's Origins at the positions that the compared Types name, and no other: X, in no compared Type, takes the argument's, by a method
    // and by an operator. evidence: the comparison is a premise of the path that proves the clause; element: the Iterator is a parameter, so its premise compares.
    [Theory]
    [InlineData("argument", "I is Eats<E>", "", "It{a}")]
    [InlineData("identity", "I is HasItem", "    I.(HasItem).Item is E\n", "It{a}")]
    [InlineData("evidence", "I is HasOther", "", "Wh<It{a}, ref{a}/i32>")]
    [InlineData("element", "I is Iterator", "    I.(Iterator).Item is E\n", "I")]
    public void AComparisonKeepsTheOriginsOfItsOwnTypesAlone(string form, string slot, string identity, string type)
    {
        const string A = "ref{a}/i32";
        var types = Compared + $"struct V<{slot}, E, X is Copy>\n{identity}    Self is Addable<(X, i32)>\n    associate Output is X\n    public let i: I\n    public let e: Option<E>\n    public let x: X\n" +
            "    public init(i: I, x: X)\n        self.i = i@move\n        self.e = .None\n        self.x = x\n" +
            "    public func added(self: ref/Self, right: ref/(X, i32)) -> X => right.0\n    public func m(self: ref/Self, x: X) -> X => x\n";
        var (parameter, premises) = type == "I" ? ("<I is Iterator>", $"    I.(Iterator).Item is {A}\n") : (string.Empty, string.Empty);
        foreach (var call in new[] { "v.m(x)", "v + (x, 2)" })
        {
            foreach (var valid in new[] { true, false })
            {
                var use = $"func f{parameter} {{origin a}} (v: ref/(V<{type}, {A}, {A}>), x: ref/i32) -> ref{{{(valid ? "a and x" : "a")}}}/i32\n{premises}    return {call}\n";
                CompilationTestHelper.AssertRecordsAtLines($"{form}: {call}, {(valid ? "valid" : "invalid")}", types + use + Main, valid ? string.Empty : $"UnprovenOriginRelation_Kd: return {call}");
            }
        }
    }

    // SPEC 15.3.5, 15.3.6, 15.6.4: a relation between a position that a comparison keeps (w, by `I is Eats<ref{w}/i32>`) and one that the call opens (o) is judged at the receiver's Origin of the one and the
    // argument's of the other, whatever states it: a clause of the Type, or a Field's Type that must form. The receiver is at (p, q): the argument may shorten o to q; at c, which q does not bound, it may not, and w stays at q.
    [Theory]
    [InlineData("clause", "    o outlives w\n", "")]
    [InlineData("borrow", "", "    public let h: ref{w}/ref{o}/i32\n")]
    [InlineData("field", "", "    public let h: Hold<ref{o}/i32>{w}\n")]
    public void ARelationHoldsBetweenAKeptOriginAndAnOpenOne(string form, string clause, string field)
    {
        var types = Compared + "struct Hold<T> {origin w}\n    public let y: ref{w}/T\n    public init(y: ref{w}/T) => self.y = y\n" +
            $"struct S<I is Eats<ref{{w}}/i32>> {{origin o, origin w}}\n{clause}    Self is Addable<(ref{{o}}/i32, i32)>\n    associate Output is ref{{w}}/i32\n    public let i: I\n    public let y: ref{{o}}/i32\n    public let z: ref{{w}}/i32\n{field}" +
            "    public func added(self: ref/Self, right: ref/(ref{o}/i32, i32)) -> ref{w}/i32 => right.0\n    public func m(self: ref/Self, x: ref{o}/i32) -> ref{w}/i32 => x\n";
        foreach (var call in new[] { "v.m(x)", "v + (x, 2)" })
        {
            foreach (var (argument, result) in new[] { ("q", "q"), ("c", "q"), ("q", "p") })
            {
                var use = $"func f {{origin q, origin p, origin c}} (v: ref/S<It{{q}}>{{o: p, w: q}}, u: ref{{p}}/i32, x: ref{{{argument}}}/i32) -> ref{{{result}}}/i32\n    p outlives q\n    return {call}\n";
                CompilationTestHelper.AssertRecordsAtLines($"{form}: {call}, {argument}, {result}", types + Headed(use) + Main, (argument, result) == ("q", "q") ? string.Empty : $"UnprovenOriginRelation_Kd: return {call}");
            }
        }
    }

    // The program without each header Origin that one place of its function alone names, which is an Error (SPEC 15.3.4): one template serves rows that name it again and rows that do not.
    private static string Headed(string program)
    {
        foreach (var header in FunctionHeader().Matches(program).Reverse())
        {
            // The function's text ends at the next line that stands no deeper than its own.
            var start = program.LastIndexOf('\n', header.Index) + 1;
            var indent = Indent(start);
            var end = program.IndexOf('\n', header.Index);
            while (end >= 0 && Indent(end + 1) > indent)
            {
                end = program.IndexOf('\n', end + 1);
            }

            var (slots, text, rest) = (program[(start + indent)..header.Index], program[(header.Index + header.Length)..(end < 0 ? program.Length : end)], end < 0 ? string.Empty : program[end..]);
            var kept = new List<string>();
            foreach (var name in header.Groups["names"].Value.Replace("origin ", string.Empty, StringComparison.Ordinal).Split(", "))
            {
                if (Regex.Count(slots + text, $@"(?<![\w.]){name}(?![\w:(])") > 1)
                {
                    kept.Add($"origin {name}");
                }
                else
                {
                    text = text.Replace($"{{{name}}}", string.Empty, StringComparison.Ordinal);
                }
            }

            program = program[..header.Index] + (kept.Count == 0 ? "(" : $" {{{string.Join(", ", kept)}}} (") + text + rest;
        }

        return program;

        int Indent(int at)
        {
            var i = at;
            while (i < program.Length && program[i] == ' ')
            {
                i++;
            }

            return i - at;
        }
    }

    [GeneratedRegex(@"(?<=(?:func \w+|init)(?:<[^\n]*>)?) \{(?<names>origin [^}\n]*)\} \(")]
    private static partial Regex FunctionHeader();

    // It compares its own Origin where a clause names Eats or HasItem, Wh where its evidence does.
    private const string PairMembers =
        "    public let a: A\n    public let b: B\n    public computed size: i32\n        get() => 1\n    public init(a: A, b: B)\n        self.a = a@move\n        self.b = b@move\n    public func count(self: ref/Self) -> i32 => 2\n";

    private const string Compared =
        "contract HasOther\ncontract HasItem\n    associate Item\ncontract Eats<E>\n    func eat(self: ref/Self, e: E) -> i32\n" +
        "struct It {origin s}\n    Self is Copy\n    Self is Eats<ref{s}/i32>\n    Self is HasItem\n    associate Item is ref{s}/i32\n    public let y: ref{s}/i32\n    public init(y: ref{s}/i32) => self.y = y\n" +
        "    public func eat(self: ref/Self, e: ref{s}/i32) -> i32 => 1\n" +
        "struct Wh<F, T>\n    Self is HasOther when F is Eats<T>\n    public let f: F\n    public let t: T\n    public init(f: F, t: T)\n        self.f = f@move\n        self.t = t@move\n";

    private const string LayerTypes =
        "contract Wk<W>\nstruct Pg<X>\n    Self is Wk<X>\n    public let x: X\n    public init(x: X) => self.x = x@move\n" +
        "struct Bw<W>\n    public let o: W\n    public init(o: W) => self.o = o@move\n    public func eq<T is W>(self: ref/Self, x: ref/T) -> i32\n        return 7\n" +
        "    public func wk<T is Wk<W>>(self: ref/Self, x: ref/T) -> i32\n        return 7\n" +
        "    public func ow<T is Wk<W>>(self: ref/Self, x: ref/T, w: Option<W>) -> i32\n        return 7\n" +
        "contract Gv<W, O>\n    func give(self: ref/Self, w: W) -> O\n" +
        "struct Pw {origin a, origin b}\n    Self is Gv<Option<ref{b}/ref{a}/i32>, ref{b}/i32>\n    public let x: ref{a}/i32\n    public let y: ref{b}/i32\n" +
        "    public init(x: ref{a}/i32, y: ref{b}/i32)\n        self.x = x\n        self.y = y\n    public func give(self: ref/Self, w: Option<ref{b}/ref{a}/i32>) -> ref{b}/i32 => self.x\n" +
        "    public func part<U>(self: ref/Self, t: (Option<ref{b}/ref{a}/i32>, U)) -> i32 => 7\n" +
        "struct Bn<W>\n    public let o: Option<W>\n    public init(o: Option<W>) => self.o = o@move\n    public func runw<T is Gv<W, O>, O>(self: ref/Self, x: ref/T, w: W, y: O) -> O\n        return x.give(w@move)\n" +
        "struct Sl {origin c, origin d}\n    c outlives d\n    public let y: ref{d}/ref{c}/i32\n    public init(y: ref{d}/ref{c}/i32) => self.y = y\n" +
        "    public func run<T is Wk<ref{d}/ref{c}/i32>>(self: ref/Self, x: ref/T) -> i32\n        return 7\n" +
        "    public func first<T is Wk<ref{d}/ref{c}/i32>>(self: ref/Self, x: ref/T, w: Option<ref{d}/ref{c}/i32>) -> i32\n        return 7\n" +
        "struct Vu {origin a, origin b}\n    public let o: Option<ref{b}/ref{a}/i32>\n    public let x: ref{a}/i32\n" +
        "    public init(t: (Option<ref{b}/ref{a}/i32>, ref{a}/i32, ref{b}/i32))\n        self.o = t.0\n        self.x = t.1\n    public func inn(self: ref/Self) -> ref{b}/i32 => self.x\n" +
        "struct L {origin a, origin b, origin c}\n    public let o: ref{c}/ref{b}/ref{a}/i32\n    public init(o: ref{c}/ref{b}/ref{a}/i32) => self.o = o\n" +
        "    public func top(self: ref/Self, z: ref{a}/i32) -> ref{c}/i32 => z\n" +
        "contract Viewed\n    associate View{origin a, origin b}\n        a outlives b\nstruct Plain\n    Self is Viewed\n    associate View{_, _} is i32\n    public init() => ()\n" +
        "struct Vm<X is Viewed> {origin a, origin b}\n    public let x: ref{a}/i32\n    public let y: ref{b}/i32\n    public let k: X\n" +
        "    public init(k: X, x: ref{a}/i32, y: ref{b}/i32)\n        self.k = k@move\n        self.x = x\n        self.y = y\n" +
        "    public func m(self: ref/Self, w: Option<X.(Viewed).View{a, b}>) -> ref{b}/i32 => self.x\n";

    // One provider with its requirement, the same contract as a method (see) and as a function (seeF).
    private static string Provider(string types) => types switch
    {
        "clause" => "struct PP {origin a, origin b}\n    a outlives b\n    Self is Addable<(ref{a}/i32, i32)>\n    associate Output is ref{b}/i32\n    public let x: ref{a}/i32\n    public let y: ref{b}/i32\n" +
            "    public init(x: ref{a}/i32, y: ref{b}/i32)\n        self.x = x\n        self.y = y\n" +
            "    public func added(self: ref/Self, right: ref/(ref{a}/i32, i32)) -> ref{b}/i32 => right.0\n    public func see(self: ref/Self, right: ref/(ref{a}/i32, i32)) -> ref{b}/i32 => right.0\n" +
            "func seeF {origin mA} (v: ref/PP{a: mA}, right: ref/(ref{mA}/i32, i32)) -> ref{v.b}/i32 => right.0\n",
        "own" => "struct CF {origin a, origin b}\n    Self is Copy\n    Self is Addable<(ref{a}/i32, i32)>\n    associate Output is Option<ref{b}/ref{a}/i32>\n    public let x: ref{a}/i32\n    public let y: ref{b}/i32\n" +
            "    public init(x: ref{a}/i32, y: ref{b}/i32)\n        self.x = x\n        self.y = y\n" +
            "    public func added(self: ref/Self, right: ref/(ref{a}/i32, i32)) -> Option<ref{b}/ref{a}/i32> => .None\n    public func see(self: ref/Self, right: ref/(ref{a}/i32, i32)) -> Option<ref{b}/ref{a}/i32> => .None\n" +
            "func seeF {origin mA} (v: ref/CF{a: mA}, right: ref/(ref{mA}/i32, i32)) -> Option<ref{v.b}/ref{mA}/i32> => .None\n",
        "argument" => "struct CG<T is Copy> {origin b}\n    Self is Copy\n    Self is Addable<(T, i32)>\n    associate Output is Option<ref{b}/T>\n    public let x: T\n    public let y: ref{b}/i32\n" +
            "    public init(x: T, y: ref{b}/i32)\n        self.x = x\n        self.y = y\n" +
            "    public func added(self: ref/Self, right: ref/(T, i32)) -> Option<ref{b}/T> => .None\n    public func see(self: ref/Self, right: ref/(T, i32)) -> Option<ref{b}/T> => .None\n" +
            "func seeF<T is Copy>(v: ref/CG<T>, right: ref/(T, i32)) -> Option<ref{v.b}/T>\n    return .None\n",
        "held" => "contract Keeper\n    associate Kept\n    func kept(self: ref/Self) -> Self.Kept\n" +
            "struct Pr {origin a, origin b}\n    Self is Copy\n    Self is Keeper\n    associate Kept is Option<ref{b}/ref{a}/i32>\n    public let x: ref{a}/i32\n    public let y: ref{b}/i32\n" +
            "    public init(x: ref{a}/i32, y: ref{b}/i32)\n        self.x = x\n        self.y = y\n    public func kept(self: ref/Self) -> Option<ref{b}/ref{a}/i32> => .None\n" +
            "struct Sh<T is Copy and Keeper>\n    Self is Copy\n    Self is Addable<(T, i32)>\n    associate Output is i32\n    public let item: T\n    public init(item: T) => self.item = item\n" +
            "    public func added(self: ref/Self, right: ref/(T, i32)) -> i32 => right.1\n    public func see(self: ref/Self, right: ref/(T, i32)) -> i32 => right.1\n" +
            "func seeF<T is Copy and Keeper>(v: ref/Sh<T>, right: ref/(T, i32)) -> i32\n    return right.1\n",
        "abstract" => "struct GK<T> {origin z}\n    Self is Addable<(ref{z}/i32, T)>\n    associate Output is ref{z}/i32\n    public let n: ref{z}/i32\n    public let t: Option<T>\n    public init(n: ref{z}/i32)\n        self.n = n\n        self.t = .None\n" +
            "    public func added(self: ref/Self, right: ref/(ref{z}/i32, T)) -> ref{z}/i32 => right.0\n    public func see(self: ref/Self, right: ref/(ref{z}/i32, T)) -> ref{z}/i32 => right.0\n" +
            "func seeF<T> {origin z} (v: ref/GK<T>{z}, right: ref/(ref{z}/i32, T)) -> ref{z}/i32 => right.0\n",
        "result" => "struct BK<T>\n    Self is Addable<(T, i32)>\n    associate Output is Option<T>\n    public let t: T\n    public init(t: T) => self.t = t@move\n" +
            "    public func added(self: ref/Self, right: ref/(T, i32)) -> Option<T> => .None\n    public func see(self: ref/Self, right: ref/(T, i32)) -> Option<T> => .None\n" +
            "func seeF<T>(v: ref/BK<T>, right: ref/(T, i32)) -> Option<T> => .None\n",
        "layers" => "struct CC {origin s}\n    Self is Copy\n    Self is Addable<(ref{s}/i32, i32)>\n    associate Output is ref{s}/i32\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\n" +
            "    public func added(self: ref/Self, right: ref/(ref{s}/i32, i32)) -> ref{s}/i32 => right.0\n    public func see(self: ref/Self, right: ref/(ref{s}/i32, i32)) -> ref{s}/i32 => right.0\n" +
            "func seeF {origin s} (v: ref/CC{s}, right: ref/(ref{s}/i32, i32)) -> ref{s}/i32 => right.0\n",
        "mapped" => "func keep(x: ref/i32) -> ref{x}/i32 => x\nstruct MP<F is Callable<(X) -> R>, X is Copy, R>\n    Self is Addable<(X, i32)>\n    associate Output is R\n" +
            "    public let f: F\n    public let x: Option<X>\n    public let r: Option<R>\n    public init(f: F, x: Option<X>, r: Option<R>)\n        self.f = f@move\n        self.x = x\n        self.r = r@move\n" +
            "    public func added(self: ref/Self, right: ref/(X, i32)) -> R => self.f(right.0)\n    public func see(self: ref/Self, right: ref/(X, i32)) -> R => self.f(right.0)\n" +
            "func seeF<F is Callable<(X) -> R>, X is Copy, R>(v: ref/MP<F, X, R>, right: ref/(X, i32)) -> R\n    return v.f(right.0)\n",
        "identity" => "contract HasItem\n    associate Item\nstruct It {origin s}\n    Self is Copy\n    Self is HasItem\n    associate Item is ref{s}/i32\n    public let y: ref{s}/i32\n    public init(y: ref{s}/i32) => self.y = y\n" +
            "struct ZI<I is HasItem, X is Copy>\n    I.Item is X\n    Self is Addable<(X, i32)>\n    associate Output is X\n    public let i: I\n    public let x: X\n    public init(i: I, x: X)\n        self.i = i@move\n        self.x = x\n" +
            "    public func added(self: ref/Self, right: ref/(X, i32)) -> X => right.0\n    public func see(self: ref/Self, right: ref/(X, i32)) -> X => right.0\n",
        "callable" => "struct CL<F is Callable<(X) -> R>, X, R>\n    public let f: F\n    public func see(self: ref/Self, right: ref/(X, i32)) -> i32 => right.1\n",
        "reader" => "struct FN {origin s}\n    Self is Addable<((ref{s}/i32) -> i32, i32)>\n    associate Output is i32\n    public var g: (ref{s}/i32) -> i32\n    public init(g: (ref{s}/i32) -> i32) => self.g = g@move\n" +
            "    public func added(self: ref/Self, right: ref/((ref{s}/i32) -> i32, i32)) -> i32 => right.1\n    public func see(self: ref/Self, right: ref/((ref{s}/i32) -> i32, i32)) -> i32 => right.1\n" +
            "    public func put(self: uniq/Self, h: (ref{s}/i32) -> i32) -> () => self.g = h@move\n    public func call(self: ref/Self, h: (ref{s}/i32) -> i32, x: ref{s}/i32) -> i32 => h(x) + self.g(x)\n" +
            "func seeF {origin s} (v: ref/FN{s}, right: ref/((ref{s}/i32) -> i32, i32)) -> i32 => right.1\nfunc putF {origin s} (v: uniq/FN{s}, h: (ref{s}/i32) -> i32) -> () => v.g = h@move\n" +
            "func callF {origin s} (v: ref/FN{s}, h: (ref{s}/i32) -> i32, x: ref{s}/i32) -> i32 => h(x) + v.g(x)\n" +
            "struct BV<T is Copy>\n    Self is Addable<(T, i32)>\n    associate Output is i32\n    public let t: T\n    public let g: Option<(T) -> i32>\n    public init(t: T)\n        self.t = t\n        self.g = .None\n" +
            "    public func added(self: ref/Self, right: ref/(T, i32)) -> i32 => right.1\n    public func see(self: ref/Self, right: ref/(T, i32)) -> i32 => right.1\nfunc seeV<T is Copy>(v: ref/BV<T>, right: ref/(T, i32)) -> i32\n    return right.1\n",
        "slot" => "open struct Keep {origin z}\n    Self is Addable<(ref{z}/i32, i32)>\n    associate Output is ref{z}/i32\n    let n: ref{z}/i32\n    public init(n: ref{z}/i32) => self.n = n\n" +
            "    public func added(self: ref/Self, right: ref/(ref{z}/i32, i32)) -> ref{z}/i32 => right.0\n" +
            "struct D {origin w}: Keep{w}\n    public init(n: ref{w}/i32): base(n) => ()\n",
        "array" => "struct KeepA {origin z}\n    Self is Addable<Array<ref{z}/i32>>\n    associate Output is ref{z}/i32\n    let n: ref{z}/i32\n    public init(n: ref{z}/i32) => self.n = n\n" +
            "    public func added(self: ref/Self, right: ref/Array<ref{z}/i32>) -> ref{z}/i32 => right[0]\n",
        _ => "struct Box<T is Copy>\n    Self is Addable<(T, i32)>\n    associate Output is T\n    let t: T\n    public init(t: T) => self.t = t\n    public func added(self: ref/Self, right: ref/(T, i32)) -> T => right.0\n",
    };
}
