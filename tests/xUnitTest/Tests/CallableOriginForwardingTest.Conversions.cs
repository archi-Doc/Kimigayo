// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

// The G216 (a) acceptance tests of conversions (see OriginRelationDiagnosticTest.NestedSignatures.cs): SPEC 15.3.6, 15.3.7, 10.7 and the
// owner's (a) (2026-10-27): a conversion, an erasure or a Callable conformance proves the implementation's conditions from the
// requirement's premises, and a Function Item converted to a Function Type, as a Function value, may assume the target Type's own
// well-formedness, which each call of the target proves; a weaker target stays an error.
public partial class CallableOriginForwardingTest
{
    private const string WeakerHead = "func k(q: ref/i32, r: ref/i32, f: () -> Option<ref/(ref/i32 during q) during r>) -> i32\n    origin r outlives q\n";

    private const string StrongerHead = WeakerHead + "    origin q outlives r\n";

    private const string StaticArmType = "() -> Option<ref/i32 during static>";

    private const string JoinHead = "func k(x: ref/i32, c: bool) -> i32\n    let g: " + StaticArmType + " = ";

    private const string LeakArm = "func [] () -> Option<ref/i32 during x> => .None";

    private const string StaticArm = "func [] () -> Option<ref/i32 during static> => .None";

    private const string PairHead = "func k(s: ref/i32, c: bool) -> i32\n    let g: (ref/i32) -> (Option<ref/(ref/i32) during s>, ref/i32 during static) = ";

    private const string PairArm = "func [] (x: ref/i32) -> (Option<ref/(ref/i32 during x) during static>, ref/i32 during static) => (.None, x)";

    private const string PairTargetUnsupported = "Unsupported_Kd ref/(ref/i32) during s";

    private const string UseStatic = "func use(f: (ref/i32) -> ref/i32 during static) -> i32 => 0\nfunc k() -> i32\n";

    private const string HoldStatic = "struct S\n    public let f: (ref/i32) -> ref/i32 during static\n    public init(f: (ref/i32) -> ref/i32 during static) => self.f = f@move\n";

    private const string WeakClosure = "func [] (q: ref/i32) -> ref/i32 => q";

    private const string WeakerTarget = "() -> Option<ref/(ref/i32 during q) during q>";

    private const string UseWeaker = "func use1(q: ref/i32, g: " + WeakerTarget + ") -> i32\n    let o = g()\n    return 0\n";

    private const string WeakerReturn = "func k(q: ref/i32, r: ref/i32, f: () -> Option<ref/(ref/i32 during q) during r>) -> " + WeakerTarget + "\n    origin r outlives q\n";

    private const string WeakerField = "struct H {q}\n    var g: " + WeakerTarget + "\n    public init(g: " + WeakerTarget + ") => self.g = g@move\n";

    private const string ChainHead = "func k(a: ref/i32, b: ref/i32, c: ref/i32, f: (Option<ref/(ref/i32 during a) during c>) -> i32) -> ";

    private const string ChainTarget = "(Option<ref/(ref/i32 during a) during b>) -> i32";

    private const string MeetInputs = "Option<ref/(ref/i32 during a) during b>, Option<ref/(ref/i32 during b) during c>";

    private const string LoneInputs = "Option<ref/(ref/i32 during a) during b>, ref/i32 during c";

    private const string LeakQ = "func leak1(q: ref/i32) -> Option<ref/(ref/i32 during q) during static>\n    return .None\n";

    private const string LeakX = "func leak1(x: ref/i32) -> Option<ref/(ref/i32 during x) during static>\n    return .None\n";

    private const string StaticTarget = "(ref/i32) -> Option<ref/(ref/i32) during static>";

    private const string StaticWeaker = "(ref/i32) -> Option<ref/(ref/i32 during static) during static>";

    private const string UseTarget = "(ref/i32) -> Option<ref/(ref/i32) during q>";

    private const string StaticValue = "func k(q: ref/i32, f: " + StaticTarget + ") -> ";

    private const string ClosureR3 = "func k(q: ref/i32, r: ref/i32) -> i32\n    let c = func [q] () -> Option<ref/(ref/i32 during q) during r>\n" +
        "        let x: ref/i32 during r = q\n        return .None\n";

    private const string LeakClosure = "    let c = func [] (x: ref/i32) -> (Option<ref/(ref/i32 during x) during static>, ref/i32 during static)\n        return (.None, x)\n";

    private const string LeakTarget = "(ref/i32) -> (Option<ref/(ref/i32) during s>, ref/i32 during static)";

    private const string StaticLeakTarget = "(ref/i32) -> (Option<ref/(ref/i32) during static>, ref/i32 during static)";

    private const string LeakApply = "func apply(s: ref/i32, g: " + LeakTarget + ") -> ref/i32 during static\n    let pair = g(s)\n    return pair.1\n" +
        "func k(s: ref/i32) -> ref/i32 during static\n";

    private const string LeakLabel = "the result's well-formedness requires the omitted Origin of ref/i32 outlives static, which is not proven";

    private const string NestedHead = "func k(a: ref/i32, b: ref/i32, c: ref/i32, f: ((ref/(ref/i32 during c) during a) -> i32) -> ";

    private const string NestedTarget = "((ref/(ref/i32 during b) during a) -> i32) -> ";

    private const string Nested2Head = "func k(a: ref/i32, b: ref/i32, c: ref/i32, f: (((ref/(ref/i32 during c) during a) -> i32) -> i32) -> i32) -> i32\n";

    private const string Nested2Target = "    let g: (((ref/(ref/i32 during b) during a) -> i32) -> i32) -> i32 = f@move\n    return 0\n";

    private const string MemberHead = "func k(b: ref/i32, c: ref/i32, f: ((ref/i32 during c) -> i32) -> i32) -> i32\n";

    private const string MemberTarget = "    let g: ((ref/i32 during b) -> i32) -> i32 = f@move\n    return 0\n";

    private const string ErasedClosure = "func [] (x: ref/i32) -> Option<ref/(ref/i32 during x) during static> => .None";

    private const string FnC = "((ref/(ref/i32 during c) during a) -> i32) -> i32";

    private const string FnB = "((ref/(ref/i32 during b) during a) -> i32) -> i32";

    private const string ABCHead = "func k(a: ref/i32, b: ref/i32, c: ref/i32, ";

    private const string CB = "    origin c outlives b\n";

    private const string CBA = CB + "    origin b outlives a\n";

    private const string MkParameters = "(x: i32, a: ref/i32, b: ref/i32, c: ref/i32) -> Option<";

    private const string MkC = "func mk" + MkParameters + FnC + ">\n" + CB + "    return .None\n";

    private const string MkT = "func mk<T>(x: T, a: ref/i32, b: ref/i32, c: ref/i32) -> Option<" + FnB + ">\n    return .None\n";

    private const string KHead = "func k(a: ref/i32, b: ref/i32, c: ref/i32) -> i32\n";

    private const string CallMk = KHead + CB + "    let r: Option<" + FnB + "> = mk(1, a, b, c)\n    return 0\n";

    private const string HB = "func h(a: ref/i32, b: ref/i32, c: ref/i32, x: " + FnB + ", n: i32) -> i32\n" + CB + "    return 0\n";

    private const string HC = "func h(a: ref/i32, b: ref/i32, c: ref/i32, x: " + FnC + ", n: i64) -> i32\n    return 1\n";

    private const string KF = "func identity<T>(v: T) -> T => v@move\nfunc k(a: ref/i32, b: ref/i32, c: ref/i32, f: " + FnC + ") -> i32\n" + CB;

    private const string PairFG = "func pair<T>(x: T, y: T) -> i32 => 0\nfunc k(a: ref/i32, b: ref/i32, c: ref/i32, f: " + FnB + ", g: " + FnC + ") -> i32\n";

    private const string PairFgh = "func pair<T>(x: T, y: T) -> i32 => 0\nfunc tri<T>(x: T, y: T, z: T) -> i32 => 0\nfunc k(a: ref/i32, b: ref/i32, c: ref/i32, f: ((ref/(ref/i32 during b) during a) -> i32) -> i32, g: ((ref/(ref/i32 during c) during a) -> i32) -> i32, h: ((ref/(ref/i32 during c) during a) -> i32) -> i32) -> i32\n    origin c outlives b\n";

    private const string PairWhole = "func pair<T>(x: T, y: T) -> i32 => 0\nenum E<T>\n    P(T, T)\nfunc k(q: bool, a: ref/i32, b: ref/i32, c: ref/i32, f: " + FnB + ", g: " + FnC + ", t: (" + FnC + ", i32), t2: (" + FnC + ", i32), tb: (" + FnB + ", i32)) -> i32\n";

    private const string ContraWhole = "func pair<T>(x: T, y: T) -> i32 => 0\nfunc tri<T>(x: T, y: T, z: T) -> i32 => 0\nfunc k(a: ref/i32, b: ref/i32, c: ref/i32, f: (ref/i32 during a) -> i32, g: (ref/i32 during b) -> i32, t: ((ref/i32 during a) -> i32, i32), tc: ((ref/i32 during c) -> i32, i32), u: ((ref/i32 during b) -> i32, i32)) -> i32\n";

    // n5* to n7*: a join of a typed part `t` and a literal, whole at one slot.
    private const string BesideTyped = "func copied<T>(x: T) -> i32\n    T is Copy\n    return 0\nfunc same<T>(x: T) -> T\n    T is Copy\n    return x\nfunc run<T>(f: (T) -> i32, s: T) -> i32 => 0\nfunc one<T>(x: T) -> T => x@move\nfunc k(q: bool, a: ref/i32, b: ref/i32, c: ref/i32, g: ((ref/i32 during a, i32)) -> i32, t: (ref/i32 during b, i32), r: ref/i32 during c) -> i32\n";

    private const string LocalPair = "func id2<T>(a: T, b: T) -> T => a@move\nfunc k(b: ref/i32, t: (ref/i32 during b, i32)) -> i32\n    var m: i32 = 1\n";

    private const string SolveDeclarations = "func ord<T>(a: T, b: (T, i32)) -> i32 => 0\nfunc dro<T>(b: (T, i32), a: T) -> i32 => 0\nfunc identity<T>(v: T) -> T => v@move\nfunc k(x: i64, f: bool) -> i32\n";

    private const string InvariantSlots = "func inv<T>(s: uniq/T, v: T) -> i32 => 0\nfunc vni<T>(v: T, s: uniq/T) -> i32 => 0\nfunc two<T>(s: uniq/T, t: uniq/T) -> i32 => 0\nfunc k(p: uniq/(ref/i32 during a), q: uniq/(ref/i32 during b), w: ref/i32 during b, n: uniq/i32) -> i32\n";

    private const string ArmsHead = "func k(x: ref/i32, n: i32, y: i64, c: bool) -> i32\n";

    private const string HPre = "func h(x: (ref/i32 during b) -> i32, n: i32, b: ref/i32) -> i32 => 0\n";

    private const string KPre = "func k(b: ref/i32, c: ref/i32, f: (ref/i32 during c) -> i32) -> i32\n    origin c outlives b\n    return h(f@move, 1, b)\n";

    private const string HStatic = "func h(x: (ref/i32 during static) -> i32, n: i64, b: ref/i32) -> i32 => 1\n";

    private const string KCl = "func k(b: ref/i32, c: ref/i32) -> i32\n    origin c outlives b\n";

    private const string KClReady = "func k(b: ref/i32, c: ref/i32, ready: bool) -> i32\n    origin c outlives b\n";

    private const string LetCl = "    let cl = func [] (x: ref/i32 during c) -> i32 => 0\n";

    private const string LetCm = "    let cm = func [] (x: ref/i32 during c) -> i32 => 1\n";

    private const string ClJoin = "    return h(if ready => cl@move else => cm@move, 1, b)\n";

    private const string ClWritten = "    return h(func [] (x: ref/i32 during c) -> i32 => 0, 1, b)\n";

    private const string Gs = "func gs(x: ref/i32 during static) -> i32 => 0\n";

    private const string HNb3 = "func h(x: i32, a: ref/i32, b: ref/i32, f: (ref/i32 during a) -> i32) -> i32 => 0\nfunc h<T>(x: T, a: ref/i32, b: ref/i32, f: (ref/i32 during b) -> i32) -> i32 => 1\n";

    private const string HNb3b = "func h(x: i32, a: ref/i32, b: ref/i32, f: (ref/i32 during b) -> i32) -> i32 => 0\nfunc h<T>(x: T, a: ref/i32, b: ref/i32, f: (ref/i32 during a) -> i32) -> i32 => 1\n";

    private const string LetC = "    let c = func [] (z: ref/i32 during a) -> i32 => z@follow\n";

    private const string LetD = "    let d = func [] (z: ref/i32 during a) -> i32 => 0\n";

    private const string Nb3K = "func k(a: ref/i32, b: ref/i32) -> i32\n" + LetC + "    let v: i32 = 1\n";

    private const string Nb3KReady = "func k(a: ref/i32, b: ref/i32, ready: bool) -> i32\n" + LetC;

    private const string Rank2Uniq = "func h(f: (ref/i32 during a) -> i32, a: ref/i32, b: ref/i32, n: uniq/(uniq/i32 during q)) -> i32 => 0\n";

    private const string Rank2Ref = "func h(f: (ref/i32 during b) -> i32, a: ref/i32, b: ref/i32, n: ref/i32) -> i32 => 1\n";

    private const string Rank2bUniq = "func h(f: (ref/i32 during b) -> i32, a: ref/i32, b: ref/i32, n: uniq/(uniq/i32 during q)) -> i32 => 0\n";

    private const string Rank2bRef = "func h(f: (ref/i32 during a) -> i32, a: ref/i32, b: ref/i32, n: ref/i32) -> i32 => 1\n";

    private const string Rank2K = "func k(a: ref/i32, b: ref/i32, x: uniq/(uniq/i32 during q)) -> i32\n" + LetC;

    private const string Rank2KReady = "func k(a: ref/i32, b: ref/i32, x: uniq/(uniq/i32 during q), ready: bool) -> i32\n" + LetC + LetD;

    private const string Rank3A = "func h(f: () -> ref/i32 during a, a: ref/i32, n: uniq/(uniq/i32 during q)) -> i32 => 0\nfunc h(f: () -> ref/i32 during static, a: ref/i32, n: ref/i32) -> i32 => 1\n";

    private const string Rank3Static = "func h(f: () -> ref/i32 during static, a: ref/i32, n: uniq/(uniq/i32 during q)) -> i32 => 0\nfunc h(f: () -> ref/i32 during a, a: ref/i32, n: ref/i32) -> i32 => 1\n";

    private const string Rank3K = "func k(a: ref/i32, c: ref/i32, x: uniq/(uniq/i32 during q), ready: bool) -> i32\n    origin c outlives a\n    let g1 = func [] () -> ref/i32 during c => $abort(\"x\")\n";

    private const string LetG2 = "    let g2 = func [] () -> ref/i32 during c => $abort(\"y\")\n";

    private const string SelW = "func h(f: (ref/i32 during a) -> i32, a: ref/i32, b: ref/i32, w: ref/i32, n: i32) -> ref/i32 during w => w\n";

    private const string SelA = "func h<T>(f: (ref/i32 during b) -> i32, a: ref/i32, b: ref/i32, w: ref/i32, n: T) -> ref/i32 during a => a\n";

    private const string SelK = "func see(p: ref/i32) => ()\nfunc k(a: ref/i32, b: ref/i32)\n    origin a outlives b\n    var z: i32 = 1\n" +
        "    let c = func [] (y: ref/i32 during b) -> i32 => y@follow\n    let v: i32 = 1\n    let r = h(c@move, a, b, z@ref, v)\n    z = 2\n    see(r)\n";

    private const string RunOne = "func run(q: ref/i32, f: (ref/i32 during q) -> i32) -> i32 => 0\n";

    private const string RunF = "func run<F>(q: ref/i32, f: F) -> i32 => 1\n";

    private const string RunPair = RunOne + RunF;

    private const string OwnK = "func k(p: ref/i32, q: ref/i32) -> i32\n    var a: i32 = 1\n    let r = a@ref\n";

    private const string OwnS = "func k(p: ref/i32, q: ref/i32, s: ref/i32) -> i32\n";

    private const string OwnStatic = "func k(p: ref/i32, q: ref/i32, s: ref/i32 during static) -> i32\n";

    private const string R1aApply = "func apply(f: () -> i32) -> i32 => f()\n";

    private const string R1aConstant = "func constant() -> ref/i32 during s => $abort(\"no\")\n";

    private const string R1aPick = "func pick<T>(x: T, y: T) -> T => x@move\n";

    private const string R1aSink = "func sink() -> uniq/(ref/i32 during s) during t => $abort(\"no\")\n";

    private const string RcvK = "func k(p: ref/i32, q: ref/i32) -> i32\n    var n: i32 = 0\n";

    private const string RcvP = "    let c = func [var n] (x: ref/i32 during p) -> i32\n        n = n + 1\n        return n\n";

    private const string RcvQ = "    let c = func [var n] (x: ref/i32 during q) -> i32\n        n = n + 1\n        return n\n";

    // tw5-refc2's candidates: the first refuted by its own clause for an `i32` argument, beside a generic one; a `var` over a parameter.
    private const string RunRefuted = "func run<T>(q: ref/i32, f: (ref/i32 during q) -> i32, t: T) -> i32\n    T is i64\n    return 0\nfunc run<F, T>(q: ref/i32, f: F, t: T) -> i32 => 1\nfunc k(p: ref/i32, q: ref/i32) -> i32\n    var v = p\n";

    // The Middle's C3 (C-387) candidates: the Function Type at a Tuple literal's, a nested Tuple literal's or an Array literal's element
    // position, beside a generic one that takes the literal.
    private const string RunTupleOne = "func run(q: ref/i32, t: ((ref/i32 during q) -> i32, ref/i32 during q)) -> i32 => 0\n";

    private const string RunTuple = RunTupleOne + "func run<T>(q: ref/i32, t: T) -> i32 => 1\n";

    private const string RunTuple2 = "func run(q: ref/i32, t: (((ref/i32 during q) -> i32, ref/i32 during q), ref/i32 during q)) -> i32 => 0\nfunc run<T>(q: ref/i32, t: T) -> i32 => 1\n";

    private const string RunArray = "func run(q: ref/i32, t: Array<(ref/i32 during q) -> i32>) -> i32 => 0\nfunc run<T>(q: ref/i32, t: Array<T>) -> i32 => 1\n";

    // B's reviewer's C3 delta check (x-order-*): a direct Function argument beside a Tuple literal whose element is one.
    private const string RunOrder = "func run(q: ref/i32, f: (ref/i32 during q) -> i32, t: ((ref/i32 during q) -> i32, ref/i32 during q)) -> i32 => 0\nfunc run<A, T>(q: ref/i32, f: A, t: T) -> i32 => 1\n";

    private const string OwnCp = "    let c = func [r] (x: ref/i32 during p) -> i32 => 0\n";

    private const string OwnCq = "    let c = func [r] (x: ref/i32 during q) -> i32 => 0\n";

    private const string HOsel2 = "func h(f: (ref/i32 during a) -> i32, a: ref/i32, b: ref/i32, n: i32) -> i32 => 0\nfunc h<T>(f: (ref/i32 during b) -> i32, a: ref/i32, b: ref/i32, n: T) -> i32 => 1\n";

    private const string LetCOsel2 = "    let c = func [] (z: ref/i32 during b) -> i32 => z@follow\n    let v: i32 = 1\n";

    private const string K3Named = "func k3(q: ref/i32, f: (ref/i32 during q) -> i32) -> i32 => 0\n";

    private const string ZHost = "func host(a: ref/i32, b: ref/i32, s: ref/i32 during a, c: bool) -> i32\n";

    private const string LetCb = "    let cb = func [] (x: ref/i32 during b) -> i32 => 6\n    return k3(s, cb)\n";

    private const string NestedHn = "    origin s outlives t\n    func hn(x: ref/i32 during t) -> i32 => 5\n";

    private const string Pick = "func pick(n: ref/i32) -> ref/i32 => n\n";

    private const string UseStaticResult = "func use(f: (ref/i32) -> ref/i32 during static) -> i32 => 0\nfunc host() -> i32\n";

    private const string CallableApply = "func apply<F>(action: ref/F) -> i32\n    F is Callable<(ref/i32) -> Option<ref/(ref/i32)>>\n    return 0\nfunc k(s: ref/i32) -> i32\n";

    private const string FlatApply = "func apply<F>(f: ref/F) -> i32\n    F is Callable<() -> ref/i32>\n    return 0\n";

    private const string InnerHead = "func k(a: ref/i32, w: ref/(ref/i32 during b)) -> i32\n";

    private const string BOutlivesA = "    origin b outlives a\n";

    private const string BothWays = BOutlivesA + "    origin a outlives b\n";

    private const string InnerClosure = "func [] (p: ref/(ref/i32 during a)) -> i32 => p@follow@follow";

    private const string InnerLet = "    let f: (ref/(ref/i32 during b)) -> i32 = " + InnerClosure + "\n    return f(w)\n";

    private const string UniqHead = "func k(a: ref/i32, w: ref/(uniq/i32 during b)) -> i32\n";

    private const string UniqClosure = "func [] (p: ref/(uniq/i32 during a)) -> i32 => p@follow@follow";

    private const string UniqLet = "    let f: (ref/(uniq/i32 during b)) -> i32 = " + UniqClosure + "\n    return f(w)\n";

    private const string OuterClosure = "func [] (p: ref/i32 during a) -> i32 => p@follow";

    private const string OuterHead = "func k(a: ref/i32, w: ref/i32 during b) -> i32\n";

    private const string OuterLet = "    let f: (ref/i32 during b) -> i32 = " + OuterClosure + "\n    return f(w)\n";

    private const string ValueRun = "func run<T>(f: (T) -> i32, s: T) -> i32\n    return f(s@move)\n";

    private const string ValueRunSwapped = "func run2<T>(s: T, f: (T) -> i32) -> i32\n    return f(s@move)\n";

    private const string InnerWellFormed = "the 1st parameter's well-formedness requires a outlives w, which is not proven";

    private const string InnerBOutlivesA = "the 1st parameter requires b outlives a, which is not proven";

    private const string TwoInputsHead = "func k(a: ref/i32, b: ref/i32) -> i32\n";

    private const string MetHead = "func k(a: ref/i32, b: ref/i32) -> ref/i32 during (a and b)\n";

    private const string AHead = "func k(a: ref/i32, b: ref/i32) -> ref/i32 during a\n";

    private const string UniqPairHead = "func k(a: ref/i32, q: uniq/(ref/i32 during b)) -> i32\n";

    private const string HeaderResultFirst = "func hr<T>(f: (ref/i32) -> T, s: T) -> i32 => 0\n";

    private const string HeaderResultSecond = "func rh<T>(s: T, f: (ref/i32) -> T) -> i32 => 0\n";

    private const string HeaderResultFirstT = "func hr<T>(f: (ref/i32) -> T, s: T) -> T => s@move\n";

    private const string HeaderResultSecondT = "func rh<T>(s: T, f: (ref/i32) -> T) -> T => s@move\n";

    private const string HeaderResult = "func [] (p: ref/i32) -> ref/i32 during a => $abort(\"no\")";

    private const string DeepFirst = "func dn<T>(f: ((T) -> i32) -> i32, s: T) -> i32 => 0\n";

    private const string DeepSecond = "func nd<T>(s: T, f: ((T) -> i32) -> i32) -> i32 => 0\n";

    private const string DeepUniqFirst = "func dq<T>(f: ((T) -> i32) -> i32, s: uniq/T) -> i32 => 0\n";

    private const string DeepUniqSecond = "func qd<T>(s: uniq/T, f: ((T) -> i32) -> i32) -> i32 => 0\n";

    private const string DeepHeader = "func [] (g: (ref/i32 during a) -> i32) -> i32 => 0";

    private const string DeepTyped = "    let c: ((ref/i32 during a) -> i32) -> i32 = " + DeepHeader + "\n";

    private const string DeepAOutlivesB = "the 1st parameter's 1st parameter requires a outlives b, which is not proven";

    private const string CallableFirst = "func cf<T, F>(f: F, s: T) -> i32\n    F is Callable<() -> T>\n    return 0\n";

    private const string CallableSecond = "func fc<T, F>(s: T, f: F) -> i32\n    F is Callable<() -> T>\n    return 0\n";

    private const string CallableFirstT = "func cfr<T, F>(f: F, s: T) -> T\n    F is Callable<() -> T>\n    return s@move\n";

    private const string CallableSecondT = "func fcr<T, F>(s: T, f: F) -> T\n    F is Callable<() -> T>\n    return s@move\n";

    private const string CallableHead = "func k(a: ref/i32, b: ref/i32, x: () -> ref/i32 during a) -> i32\n";

    private const string CallableResult = "func [] () -> ref/i32 during a => $abort(\"no\")";

    private const string RequiresBOutlivesA = "requires b outlives a, which is not proven";

    private const string CallableHolder = "struct H<F, T>\n    F is Callable<(T) -> i32>\n    public init() => ()\n";

    private const string InnerHolder = "    let o: Option<H<(ref/(ref/i32 during a)) -> i32, ref/(ref/i32 during b)>> = .None\n    return 0\n";

    private const string NestedT = "struct T {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n\n" +
        "    public init(x: ref/i32 during a) => self.x = x\n\n";

    private const string NestedClauseHead = NestedT + "func k(q: ref/i32, f: (() -> Option<T during q>) -> i32) -> i32\n    return 0\n\n";

    private const string ClauseK = NestedT + "func k(q: ref/i32, f: (() -> Option<T during q>) -> i32) -> i32\n" +
        "    origin q outlives static\n    return 0\n\n";

    private const string NestedClauseK = ClauseK + NestedHost;

    private const string NestedF = "f: (() -> Option<T during q>) -> i32";

    private const string ClauseTail = ") -> i32\n    origin q outlives static\n    return 0\n\n" + NestedHost;

    private const string NestedHost = "func host(s: ref/i32) -> i32\n";

    private const string CaseRHost = "func host(s: ref/i32, r: ref/i32) -> i32\n";

    private const string CaseE = NestedT + "enum E {q}\n    origin q outlives static\n    C(ref/i32 during q, (() -> Option<T during q>) -> i32)\n" +
        "    D((() -> Option<T during q>) -> i32, ref/i32 during q)\n    N\n\n";

    private const string CaseW = NestedT + "enum W<X> {q}\n    X is Copy\n    origin q outlives static\n    C(X, ref/i32 during q, (() -> Option<T during q>) -> i32)\n    N\n\n";

    private const string NestedLet = NestedT + NestedHost + "    let f: (() -> Option<T during s>) -> i32 = ";

    // PLAN G464: k's Function parameter over a nested input naming T, with no clause of k; host's Function values of that shape.
    private const string NestedInputK = NestedT + "func k(q: ref/i32, f: (Option<T during q>) -> i32) -> i32\n    return 0\n\n";

    private const string NestedInputHost = "func host(s: ref/i32, h: (Option<T during s>) -> i32) -> i32\n";

    private const string NestedBothHost = "func host(s: ref/i32, h: (Option<T during s>) -> Option<T during s>) -> i32\n";

    private const string SlotK = NestedT + "func ku<U>(q: ref/i32, f: U) -> i32\n    return 0\n\n";

    private const string NestedWritten = "func [] (g: () -> Option<T during s>) -> i32 => 5";

    private const string StaticHost = "func host(s: ref/i32 during static) -> i32\n";

    private const string Hf = "func hf(x: () -> Option<T during static>) -> i32 => 5\n\n";

    private const string GenericK = NestedT + "func kk<U>(q: ref/U, " + NestedF + ") -> i32\n    origin q outlives static\n    return 0\n\n";

    private const string MethodK = NestedT + "struct H\n    public let n: i32\n\n    public init(n: i32) => self.n = n\n\n" +
        "    public func m(self: ref/Self, q: ref/i32, " + NestedF + ") -> i32\n        origin q outlives static\n        return 0\n\n";

    private const string PlainK = "func k3(q: ref/i32, f: (ref/i32 during q) -> i32) -> i32 => 0\n\n" +
        "func h3(x: ref/i32 during static) -> i32 => 5\n\nfunc h4(x: ref/i32) -> i32 => 5\n\n";

    private const string ClosurePlace = "func kc(f: () -> i32, q: ref/i32) -> i32 => 0\n\n" + NestedHost +
        "    let t = \"a\"\n    let c = func [t@move] () -> i32 => 1\n    let g = kc\n";

    private const string WellFormedOverS = "the 1st parameter's result's well-formedness requires s outlives static, which is not proven";

    private const string K6 = "func k6(q: ref/i32, y: string) -> i32\n    origin q outlives static\n    return 0\n\n";

    private const string TwoHost = "func host(s: ref/i32, p: ref/i32) -> i32\n";

    private const string InputOverS = "the 1st parameter requires s outlives static, which is not proven";

    private const string TupleK = "func kt(q: ref/i32, p: ((ref/i32 during q) -> i32, i32)) -> i32 => 0\n\n";

    private const string NestedTupleK = "func kn(q: ref/i32, p: (((ref/i32 during q) -> i32, i32), i32)) -> i32 => 0\n\n";

    private const string OptionK = "func ko(q: ref/i32, p: Option<(ref/i32 during q) -> i32>) -> i32 => 0\n\n";

    private const string OptionKd = "func kd(q: ref/i32, p: Option<(ref/i32 during q) -> i32>) -> i32 => 0\n\n" +
        "func kd(q: ref/i32, p: Option<(ref/i32 during static) -> i32>, n: i32 = 0) -> i32 => 1\n\n";

    private const string StaticOptionK = "func ks(p: Option<(ref/i32 during static) -> i32>) -> i32 => 0\n\n";

    private const string DirectKd = "func kdd(q: ref/i32, f: (ref/i32 during q) -> i32) -> i32 => 0\n\n" +
        "func kdd(q: ref/i32, f: (ref/i32 during static) -> i32, n: i32 = 0) -> i32 => 1\n\n";

    private const string ArrayK = "func ka(q: ref/i32, p: [2 of (ref/i32 during q) -> i32]) -> i32 => 0\n\n";

    private const string EvidenceTupleK = "func kq(p: (ref/i32 during q, (ref/i32 during q) -> i32)) -> i32 => 0\n\n";

    private const string JoinHost = "func host(s: ref/i32, c: bool) -> i32\n";

    private const string StaticJoinHost = "func host(s: ref/i32 during static, c: bool) -> i32\n";

    private const string ClosureJoinHost = "func host(a: ref/i32, b: ref/i32, s: ref/i32 during a, c: bool) -> i32\n";

    private const string ClosurePair = "    let ca = func [] (x: ref/i32 during a) -> i32 => 5\n    let cb = func [] (x: ref/i32 during b) -> i32 => 6\n";

    private const string LocalItem = "    func ha(x: ref/i32 during a) -> i32 => 5\n    let g = k3\n";

    private const string RetainedTuple = "func kr(q: ref/i32, p: (ref/i32 during q, (ref/i32 during q) -> i32)) -> ref/i32 during q => q\n\n" +
        "func use(r: ref/i32) -> i32 => 0\n\nfunc host() -> i32\n    var x = 1\n    var y = 2\n    let g = kr\n    let r = g(x@ref, (y@ref, h4))\n";

    private const string PremiseHost = "func host(s: ref/i32, t: ref/i32) -> i32\n";

    private const string RawPut = "func usep<T>(p: raw/T) => ()\nfunc put(target: uniq/(raw/u8) during a, q: raw/u8 during a) => ()\n\n";

    private const string RawPutK = "func usep<T>(p: raw/T) => ()\nfunc put(target: uniq/(raw/u8) during a, k: ref/u8, q: raw/u8 during a) => ()\n\n";

    private const string Spare = "func g(c: bool)\n    var spare: raw/u8 = null\n    var kk: u8 = 0\n";

    private const string TwoR = "func twor(x: ref/i32 during a, y: ref/i32 during a) -> ref/i32 during a => x\n\nfunc g(s: ref/i32 during b)\n";

    private const string TwoAcquisitions = "func kc2(f: () -> i32, v: Array<i32>) -> i32 => 0\n\nfunc host() -> i32\n    let t = \"a\"\n" +
        "    let c = func [t@move] () -> i32 => 1\n    let values: Array<i32> = []\n    let g = kc2\n    return g(c, values)\n";

    private const string PremiseClosure = "    let c = func [] (x: ref/i32 during t) -> i32 => 5\n    let g = k3\n    return g(s, c)\n";

    // PLAN G537, G2059 (B): q's every-case bound is a callable's `static`, its case limit z's m where s is ref (SPEC 8.15.2); `n` follows.
    private const string CaseLimitK = "func one() -> ref/i32 during static => $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\n" +
        "func g<s2/U>(x: () -> ref/i32 during q, y: s2/U during q) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\n" +
        "func gt<s2/U>(x: (() -> ref/i32 during q, i32), y: s2/U during q) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\n" +
        "func k<s/T>(z: s/i32 during m, n: ref/i32";

    private const string CaseLimitBody = ") -> i32\n    s is owner or ref\n    origin n outlives m\n";

    private const string CaseLimitUse = "    let h: (ref/i32 during t) -> i32 = use1\n    return h(n)\n";

    // PLAN G537: q is bounded only from below, by `e` (a) and by the callable at the other position.
    private const string ContraK = "func kc(a: (ref/i32 during q) -> i32, f: (ref/i32 during q) -> i32) -> Option<ref/i32 during q> => .None\n" +
        "func kct(p: ((ref/i32 during q) -> i32, (ref/i32 during q) -> i32)) -> Option<ref/i32 during q> => .None\n" +
        "func ka(p: Array<(ref/i32 during q) -> i32>, f: (ref/i32 during q) -> i32) -> Option<ref/i32 during q> => .None\n" +
        "func h3(x: ref/i32 during static) -> i32 => 5\nfunc h3b(x: ref/i32 during static) -> i32 => 6\nfunc host(a: ref/i32, b: bool) -> i32\n" +
        "    func ha(x: ref/i32 during a) -> i32 => 5\n    let e: (ref/i32 during a) -> i32 = ha\n";

    private const string StaticClosure = "    let c = func [] (x: ref/i32 during static) -> i32 => 5\n";

    private const string MovedClosure = "func host(s: ref/i32) -> i32\n    let t = \"a\"\n    let c = func [t@move] () -> ref/i32 during static => $abort(\"no\")\n";

    private const string LeakMk = "func mk(x: ref/i32) -> (Option<ref/(ref/i32 during x) during static>, ref/i32 during static) => (.None, x)\n";

    private const string LeakUse = "func use(g: " + StaticLeakTarget + ") -> ref/i32 during static\n    let local: i32 = 5\n    let pair = g(local@ref)\n    return pair.1\n";

    private const string LeakUseOk = "func use(g: " + StaticLeakTarget + ", s: ref/i32 during static) -> ref/i32 during static\n    let pair = g(s)\n    return pair.1\n";

    private const string LeakFrom = "func leak() -> ref/i32 during static\n";

    private const string LeakFromStatic = "func leak(s: ref/i32 during static) -> ref/i32 during static\n";

    private const string LocalCall = "    let local: i32 = 5\n    let pair = g(local@ref)\n    return pair.1\n";

    private const string ResultClosure = "    let c = func [] (x: ref/i32) -> (Option<ref/(ref/i32 during x) during static>, i32)\n        return (.None, 1)\n    let pair = c(s)\n    return pair.1\n";

    private const string StaticResultClosure = "    let c = func [] (x: ref/i32 during static) -> (Option<ref/(ref/i32 during x) during static>, i32)\n        return (.None, 1)\n    let pair = c(s)\n    return pair.1\n";

    private const string FixedLeakTarget = "(ref/i32 during static) -> (Option<ref/(ref/i32 during static) during static>, ref/i32 during static)";

    private const string FixedLeakClosure = "    let c = func [] (x: ref/i32 during static) -> (Option<ref/(ref/i32 during x) during static>, ref/i32 during static)\n        return (.None, x)\n";

    private const string FixedUseOk = "func use(g: " + FixedLeakTarget + ", s: ref/i32 during static) -> ref/i32 during static\n    let pair = g(s)\n    return pair.1\n";

    private const string LocalNone = "    let local: i32 = 5\n    let o = g(local@ref)\n    return 0\n";

    private const string NestedLabel = "the 1st parameter's 1st parameter's well-formedness requires b outlives a, which is not proven";

    private const string UniqInputHead = "func k(h: (uniq/(ref/i32 during b)) -> i32, x: ref/i32 during a, y: ref/i32 during b) -> i32\n";

    private const string UniqInputTarget = "    let g: (uniq/(ref/i32 during a)) -> i32 = h@move\n    return 0\n";

    private const string StoredD = "struct D {p}\n    Self is Copy\n    public let v: Option<ref/i32 during p>\n    public init(v: Option<ref/i32 during p>) => self.v = v\n";

    private const string StaticF = "func f(q: ref/i32 during b) -> i32\n    origin b outlives static\n    var w: D{r} = D.init(.None)\n";

    private const string KeepK = "    let c = func [w] (k: ref/i32 during r.p) -> Option<ref/i32 during static> => .Some(k)\n";

    private const string EraseK = "    let g: (ref/i32 during b) -> Option<ref/i32 during static> = c@move\n";

    private const string JointF = "func f(pa: ref/i32 during a, ps: ref/i32 during s) -> Option<ref/i32 during s>\n";

    private const string JointH = "    var w: D{r} = D.init(.Some(ps))\n    let h = func [] (o: Option<ref/(ref/i32 during r.p) during s>) -> i32 => 0\n";

    private const string JointC = "    let c = func [w] (k: ref/i32 during r.p) -> Option<ref/i32 during s> => .Some(k)\n    return c(ps)\n";

    private const string JointBody = JointH + "    let g: (Option<ref/(ref/i32 during a) during s>) -> i32 = h@move\n" + JointC;

    private const string HolderH = "struct H {s}\n    public var call: (ref/i32 during s) -> Option<ref/i32 during static>\n" +
        "    public init(call: (ref/i32 during s) -> Option<ref/i32 during static>) => self.call = call@move\n";

    private const string KeepD = StoredD + "    public func keep(self: ref/Self, g: (ref/(ref/i32 during a) during s) -> ref/i32 during s, pa: ref/i32 during a, ps: ref/i32 during s) -> i32 => 0\n";

    // Conversions of Function values and Items: a relation the converted signature needs follows from the target's own well-formedness by
    // transitivity (t1c, t1d, t1o, t1j) or by a meet (t1p). A written result relating a per-call Origin beyond its inputs (UseTarget,
    // StaticTarget: e1, e1a, e1f, e1r, cz5, cz6, cz7, cz13) or an enclosing Origin without a clause (ClosureR3: rv1, rv1_call) is
    // recorded where it is written, and a Closure body never assumes it (SPEC 15.3.4, 15.6.1; DECISIONS R4-M162). The invalid twins drop the use premise, take a target that does not
    // give the relation (t1j_n, t1p_n, cz11, cz12, cz14_n; a header that differs from the target only in its Origins is judged by its
    // erasure, SPEC 7.7.4, design-r2 Amendment 3: cz14) or convert under `origin r outlives q` alone (c2b, c2d, c2e, c2f; inside a tuple or array
    // literal the conversion's own record at the converted value, c2, c4). A conversion at a call argument is the selected
    // candidate's comparison record at the argument after selection (t1d_n; dev: NoApplicableOverload_Kd; landing review B1), a Function
    // Item's too (e1a_n, ArgFlow rulings 181, 182: its erasure fits by its structural part before selection). A head
    // whose result relates Origins no clause relates (WeakerHead, LoneInputs) is also its declaration's record (R4-M162); its
    // well-formed form is the valid twin (c2b_c, t1j). Since H5 the MIR decides and publishes its records directly (DECISIONS R5-M184,
    // until A6's 2g-1): rv1's body relation is at its declaration, the MIR's span; on rejected programs (class 4, counted by code under
    // Q13) a record at the annotation's written nested relation (e1n, e1f, e1fn; cz12 at the Closure's; Binding's, below). An annotation's
    // result that its own inputs prove has none (t1j, t1j_n: `a outlives b` gives `a outlives (c and b)`; SPEC 15.3.4, PLAN G216 (b), G974, G2309, G2414).
    // A written nested relation of a per-call Origin is its nested signature's declaration row, Binding's UnprovenOriginRelation_Kd at
    // the written relation (R7-O3 U-O3; SPEC 15.3.4; each record's text occurs once in its program, so it is the exact span); from H5 until
    // U-O3 it was A5's located Unsupported_Kd there (F-a, H5's (e) list, the owner's O-2, PLAN G216 (b)).
    [Theory]
    // rv1's local annotation fit is at its initializer (H11b D5, R7-O1 H).
    [InlineData("rv1", ClosureR3 + "    return 0\n", "UnprovenOriginRelation_Kd q; UnprovenOriginRelation_Kd ref/(ref/i32 during q) during r")]
    [InlineData("rv1_call", ClosureR3 + "    let o = c()\n    return 0\n", "UnprovenOriginRelation_Kd q; UnprovenOriginRelation_Kd ref/(ref/i32 during q) during r")]
    [InlineData("t1c", ChainHead + "i32\n    origin b outlives c\n    let g: " + ChainTarget + " = f@move\n    return 0\n", "")]
    [InlineData("t1c_n", ChainHead + "i32\n    let g: " + ChainTarget + " = f@move\n    return 0\n", "UnprovenOriginContract_Kd f@move")]
    [InlineData("t1d", ChainHead + "i32\n    origin b outlives c\n    func use(g: " + ChainTarget + ") -> i32 => 0\n    return use(f@move)\n", "")]
    [InlineData("t1d_n", ChainHead + "i32\n    func use(g: " + ChainTarget + ") -> i32 => 0\n    return use(f@move)\n", "UnprovenOriginContract_Kd f@move")]
    [InlineData("t1o", ChainHead + ChainTarget + "\n    origin b outlives c\n    return f@move\n", "")]
    [InlineData("t1o_n", ChainHead + ChainTarget + "\n    return f@move\n", "UnprovenOriginContract_Kd f@move")]
    [InlineData("t1j", "func k(a: ref/i32, b: ref/i32, c: ref/i32, f: (" + MeetInputs + ") -> Option<ref/(ref/i32 during a) during c>) -> i32\n    let g: (" + MeetInputs + ") -> Option<ref/(ref/i32 during a) during (c and b)> = f@move\n    return 0\n", "")] // the nested result's meet follows from the nested signature's own inputs (SPEC 15.3.4; PLAN G216 (b), G2414)
    [InlineData("t1j_n", "func k(a: ref/i32, b: ref/i32, c: ref/i32, f: (" + LoneInputs + ") -> Option<ref/(ref/i32 during a) during c>) -> i32\n    let g: (" + LoneInputs + ") -> Option<ref/(ref/i32 during a) during (c and b)> = f@move\n    return 0\n", "UnprovenOriginContract_Kd f@move; UnprovenOriginRelation_Kd ref/(ref/i32 during a) during c")]
    [InlineData("t1p", "func k(a: ref/i32, b: ref/i32, c: ref/i32, f: (Option<ref/(ref/i32 during a) during (b and c)>) -> i32) -> i32\n    let g: " + ChainTarget + " = f@move\n    return 0\n", "")]
    [InlineData("t1p_n", "func k(a: ref/i32, b: ref/i32, c: ref/i32, f: (Option<ref/(ref/i32 during (a and c)) during b>) -> i32) -> i32\n    let g: " + ChainTarget + " = f@move\n    return 0\n", "UnprovenOriginContract_Kd f@move")]
    [InlineData("e1", LeakX + "func k(q: ref/i32) -> i32\n    origin q outlives static\n    let g: " + UseTarget + " = leak1\n    return 0\n", "UnprovenOriginRelation_Kd ref/(ref/i32) during q")]
    [InlineData("e1n", LeakX + "func k(q: ref/i32) -> i32\n    let g: " + UseTarget + " = leak1\n    return 0\n", "UnprovenOriginContract_Kd leak1; UnprovenOriginRelation_Kd ref/(ref/i32) during q")]
    [InlineData("e1a", LeakX + "func use(q: ref/i32, g: " + UseTarget + ") -> i32 => 0\nfunc k(q: ref/i32) -> i32\n    origin q outlives static\n    return use(q, leak1)\n", "UnprovenOriginRelation_Kd ref/(ref/i32) during q")]
    [InlineData("e1a_n", LeakX + "func use(q: ref/i32, g: " + UseTarget + ") -> i32 => 0\nfunc k(q: ref/i32) -> i32\n    return use(q, leak1)\n", "UnprovenOriginContract_Kd leak1; UnprovenOriginRelation_Kd ref/(ref/i32) during q")]
    [InlineData("e1f", StaticValue + "i32\n    origin q outlives static\n    let g: " + UseTarget + " = f@move\n    return 0\n", "UnprovenOriginRelation_Kd ref/(ref/i32) during q; UnprovenOriginRelation_Kd ref/(ref/i32) during static")]
    [InlineData("e1fn", StaticValue + "i32\n    let g: " + UseTarget + " = f@move\n    return 0\n", "UnprovenOriginContract_Kd f@move; UnprovenOriginRelation_Kd ref/(ref/i32) during q; UnprovenOriginRelation_Kd ref/(ref/i32) during static")]
    [InlineData("e1r", StaticValue + UseTarget + "\n    origin q outlives static\n    return f@move\n", "UnprovenOriginRelation_Kd ref/(ref/i32) during q; UnprovenOriginRelation_Kd ref/(ref/i32) during static")]
    [InlineData("e1r_n", StaticValue + UseTarget + "\n    return f@move\n", "UnprovenOriginContract_Kd f@move; UnprovenOriginRelation_Kd ref/(ref/i32) during q; UnprovenOriginRelation_Kd ref/(ref/i32) during static")]
    [InlineData("cz5", LeakQ + "func mk(b: ref/i32) -> i32\n    let g: " + StaticTarget + " = leak1\n    return 0\n", "UnprovenOriginRelation_Kd ref/(ref/i32) during static")]
    [InlineData("cz6", LeakQ + "func mk() -> i32\n    let fr = leak1\n    let g: " + StaticTarget + " = fr\n    return 0\n", "UnprovenOriginRelation_Kd ref/(ref/i32) during static")]
    [InlineData("cz7", LeakQ + "func use(g: " + StaticTarget + ") -> i32 => 0\nfunc mk() -> i32\n    return use(leak1)\n", "UnprovenOriginRelation_Kd ref/(ref/i32) during static")]
    [InlineData("cz13", LeakQ + "func mk() -> " + StaticTarget + "\n    return leak1\n", "UnprovenOriginRelation_Kd ref/(ref/i32) during static")]
    [InlineData("cz11", LeakQ + "func mk() -> i32\n    let g: " + StaticWeaker + " = leak1\n    return 0\n", "UnprovenOriginContract_Kd leak1")]
    [InlineData("cz12", "func mk() -> i32\n    let g: " + StaticWeaker + " = func [] (q: ref/i32) -> Option<ref/(ref/i32 during q) during static> => .None\n    return 0\n", "UnprovenOriginContract_Kd func [] (q: ref/i32) -> Option<ref/(ref/i32 during q) during static> => .None; UnprovenOriginRelation_Kd ref/(ref/i32 during q) during static")]
    [InlineData("cz14", "func k(x: ref/i32) -> i32\n    let g: (ref/i32) -> Option<ref/i32 during x> = func [] (q: ref/i32) -> Option<ref/i32 during static> => .None\n    return 0\n", "")]
    [InlineData("cz14_n", "func k(x: ref/i32) -> i32\n    let g: (ref/i32) -> Option<ref/i32 during static> = func [] (q: ref/i32) -> Option<ref/i32 during x> => .None\n    return 0\n", "UnprovenOriginContract_Kd func [] (q: ref/i32) -> Option<ref/i32 during x> => .None")]
    [InlineData("c2b", WeakerHead + "    let g: " + WeakerTarget + " = f@move\n    return 0\n", "UnprovenOriginContract_Kd f@move; UnprovenOriginRelation_Kd ref/(ref/i32 during q) during r")]
    [InlineData("c2b_c", StrongerHead + "    let g: " + WeakerTarget + " = f@move\n    return 0\n", "")]
    [InlineData("c2d", UseWeaker + WeakerHead + "    return use1(q, f@move)\n", "UnprovenOriginContract_Kd f@move; UnprovenOriginRelation_Kd ref/(ref/i32 during q) during r")]
    [InlineData("c2d_c", UseWeaker + StrongerHead + "    return use1(q, f@move)\n", "")]
    [InlineData("c2e", WeakerReturn + "    return f@move\n", "UnprovenOriginContract_Kd f@move; UnprovenOriginRelation_Kd ref/(ref/i32 during q) during r")]
    [InlineData("c2e_c", WeakerReturn + "    origin q outlives r\n    return f@move\n", "")]
    [InlineData("c2f", WeakerField + WeakerHead + "    let h = H.init(g: f@move)\n    return 0\n", "UnprovenOriginContract_Kd f@move; UnprovenOriginRelation_Kd ref/(ref/i32 during q) during r")]
    [InlineData("c2f_c", WeakerField + StrongerHead + "    let h = H.init(g: f@move)\n    return 0\n", "")]
    [InlineData("c2", WeakerHead + "    let t: (" + WeakerTarget + ", i32) = (f@move, 1)\n    return 0\n", "UnprovenOriginContract_Kd f@move; UnprovenOriginRelation_Kd ref/(ref/i32 during q) during r")]
    [InlineData("c2_c", StrongerHead + "    let t: (" + WeakerTarget + ", i32) = (f@move, 1)\n    return 0\n", "")]
    [InlineData("c4", WeakerHead + "    let a: Array<" + WeakerTarget + "> = [f@move]\n    return 0\n", "UnprovenOriginContract_Kd f@move; UnprovenOriginRelation_Kd ref/(ref/i32 during q) during r")]
    [InlineData("c4_c", StrongerHead + "    let a: Array<" + WeakerTarget + "> = [f@move]\n    return 0\n", "")]
    public void AConversionAssumesItsTargetsOwnWellFormedness(string form, string body, string records)
        => OriginRelationDiagnosticTest.AssertRecords(form, body, records, null);

    // R7-T3 M2 (SPEC 3.8, 15.3.5, 15.6.1, 15.6.5): a uniq target is invariant, so every Origin position below it relates `==` and its
    // Callable comparison fits both directions whatever the other answers. Under `a outlives b` alone, `b outlives a` is Unknown between
    // fixed Origins: one Proof record naming the failed direction first, at a parameter's uniq target (m2_1), inside a uniq Function Type
    // (m2_f) and below a contravariant Reader (m2_f_r), never the located limit the proven direction gave; `origin a == b` holds (m2_1v)
    // and without a clause the record names the ends in the walk's order, the implementation's input first (m2_2; R7-T3 R2). A
    // `var` region of `a` equal to `b` leaves both directions as rows (PLAN G1476, the owner's O-655 (a)); the comparison's solve meets the
    // target's omitted outer Origin with `b` (its input's well-formedness, O-802 (A)), so the comparison holds with those rows. The record
    // is then the relation that fails, where it fails (SPEC 23.1.2): the body's row `a outlives b`, the chain a -> z -> b (m2_b), which
    // the contract's record before the solve named only as its input's well-formedness; never the located limit (a Q13 record move,
    // F's ruling of 12-17 04:5x). A region of `b` holds both ways (m2_bv).
    [Theory]
    [InlineData("m2_1", UniqInputHead + "    origin a outlives b\n" + UniqInputTarget, "UnprovenOriginContract_Kd h@move", "the 1st parameter requires b == a, which is not proven")]
    [InlineData("m2_1v", UniqInputHead + "    origin a == b\n" + UniqInputTarget, "", null)]
    [InlineData("m2_2", UniqInputHead + UniqInputTarget, "UnprovenOriginContract_Kd h@move", "the 1st parameter requires b == a, which is not proven")]
    [InlineData("m2_b", UniqInputHead + "    var z = x\n    let g: (uniq/(ref/i32 during z)) -> i32 = h@move\n    return 0\n", "UnprovenOriginRelation_Kd h@move", "requires a outlives b, which is not proven")]
    [InlineData("m2_bv", UniqInputHead + "    var z = y\n    let g: (uniq/(ref/i32 during z)) -> i32 = h@move\n    return 0\n", "", null)]
    [InlineData("m2_f", "func k(p: uniq/((ref/i32 during b) -> i32) during o, x: ref/i32 during a, w: ref/i32 during b) -> i32\n    origin a outlives b\n    let y: uniq/((ref/i32 during a) -> i32) during o = p@move\n    return 0\n", "UnprovenOriginContract_Kd p@move", "the 1st parameter requires b == a, which is not proven")]
    [InlineData("m2_f_r", "struct Reader<T>\n    let call: (T) -> i32\n\nfunc k(p: Reader<uniq/((ref/i32 during b) -> i32) during o>, x: ref/i32 during a, w: ref/i32 during b) -> i32\n    origin a outlives b\n    let y: Reader<uniq/((ref/i32 during a) -> i32) during o> = p@move\n    return 0\n", "UnprovenOriginContract_Kd p@move", "the 1st parameter requires b == a, which is not proven")]
    public void AnEqualityMemberFitsBothDirections(string form, string body, string records, string? label)
        => OriginRelationDiagnosticTest.AssertRecords(form, body, records, label);

    // G216 (a) T2, U2.1 (G216a-PLAN.md §3; ported from held/g216a-r3's rows and R4's implementation reviews 1-3): SPEC 15.3.7, 15.6.1,
    // 10.7 and the owner's (a): every Callable comparison judges the implementation's own well-formedness from the target's own
    // well-formedness and the use's premises, a Closure's at its erasure after selection: an initialization (e1x), a return (e1ret), a
    // named call's argument (e1arg2) and a value call's argument (v1, R2-N1: at its argument, as e1arg2), each an UnprovenOriginContract_Kd
    // at the Closure. Under DECISIONS R4-M162 the Closure's body records `(.None, x)` and a written target relating a per-call Origin
    // beyond its inputs is recorded where it is written, so the twins e1x_c, e1ret_c, e1arg2_c, v1_c and e1c (PLAN G277 (2)) are invalid,
    // and nest1 needs its head's clause. A comparison nested in another assumes the enclosing required
    // signature's well-formedness (nest1); without it the conversion's one record is Proof class (SPEC 15.6.1: a whole-contract
    // comparison's Origin part is Proven or Unknown, never a Type mismatch) naming the member inside the nested Function Type (nest1_n,
    // R2-B1), a nested member Origin (nest2) and depth 2 (nest2_n). Each twin takes a target or premise that gives the relation.
    // G216 (a) T2b, U2.1 (design-r2 §6; R4's design reviews 1 B1 and 2 D2-B1): a nested comparison inside an aggregate is recorded at the
    // aggregate value, its members named from the nearest comparison, at every fit root: an initialization (o1, o1t), a return (o1ret), a
    // Case construction (o1some, at `.Some(f@move)`, the value whose fit fails), an assignment (o1asg), a value call's argument (vo1, at
    // the argument as v1) and a getter's expression body (pg1); each Proof class (SPEC 15.6.1), never TypeMismatch_Kd or
    // NoApplicableOverload_Kd. The Callable proof of a Closure subject judges its well-formedness (cal2) and a whole-contract comparison's
    // Origin part is Unknown at the argument (q3_flat, q6_flat: the owner's G326 answer, 2026-10-31, 「すべて推奨の内容でお願いします」);
    // a conversion failing in several conditions is one record naming the first (two). Since H5 the MIR's records on these rejected
    // programs are published directly (DECISIONS R5-M184, until A6's 2g-1; class 4, counted by code under Q13): a record at the
    // Closure's written nested relation (e1x to v1_c, cal2, e1c_n) and at the annotation's (e1x, e1x_c, e1c_n; Binding's, below), and at nest1's
    // annotation the relation its head lacks, judged under the body root's oracle (PLAN G216 (b), as t1j).
    // A written nested relation of a per-call Origin is its nested signature's declaration row, Binding's UnprovenOriginRelation_Kd at
    // the written relation (R7-O3 U-O3; SPEC 15.3.4; each record's text occurs once in its program, so it is the exact span); from H5 until
    // U-O3 it was A5's located Unsupported_Kd there (F-a, H5's (e) list, the owner's O-2, PLAN G216 (b)).
    [Theory]
    [InlineData("U2.1", "e1x", "func k(s: ref/i32) -> ref/i32 during static\n" + LeakClosure + "    let g: " + LeakTarget + " = c\n    let pair = g(s)\n    return pair.1\n", "UnprovenOriginContract_Kd c; UnprovenOriginRelation_Kd (.None, x); UnprovenOriginRelation_Kd ref/(ref/i32 during x) during static; UnprovenOriginRelation_Kd ref/(ref/i32) during s", LeakLabel)]
    [InlineData("U2.1", "e1x_c", "func k(s: ref/i32 during static) -> ref/i32 during static\n" + LeakClosure + "    let g: " + StaticLeakTarget + " = c\n    let pair = g(s)\n    return pair.1\n", "UnprovenOriginRelation_Kd (.None, x); UnprovenOriginRelation_Kd ref/(ref/i32 during x) during static; UnprovenOriginRelation_Kd ref/(ref/i32) during static", null)]
    [InlineData("U2.1", "e1ret", "func mk(s: ref/i32) -> " + LeakTarget + "\n" + LeakClosure + "    return c\n", "UnprovenOriginContract_Kd c; UnprovenOriginRelation_Kd (.None, x); UnprovenOriginRelation_Kd ref/(ref/i32 during x) during static; UnprovenOriginRelation_Kd ref/(ref/i32) during s", LeakLabel)]
    [InlineData("U2.1", "e1ret_c", "func mk(s: ref/i32) -> " + StaticLeakTarget + "\n" + LeakClosure + "    return c\n", "UnprovenOriginRelation_Kd (.None, x); UnprovenOriginRelation_Kd ref/(ref/i32 during x) during static; UnprovenOriginRelation_Kd ref/(ref/i32) during static", null)]
    [InlineData("U2.1", "e1arg2", LeakApply + LeakClosure + "    return apply(s, c@move)\n", "UnprovenOriginContract_Kd c@move; UnprovenOriginRelation_Kd (.None, x); UnprovenOriginRelation_Kd ref/(ref/i32 during x) during static; UnprovenOriginRelation_Kd ref/(ref/i32) during s", LeakLabel)]
    [InlineData("U2.1", "e1arg2_c", "func apply(s: ref/i32 during static, g: " + StaticLeakTarget + ") -> ref/i32 during static\n    let pair = g(s)\n    return pair.1\nfunc k(s: ref/i32 during static) -> ref/i32 during static\n" + LeakClosure + "    return apply(s, c@move)\n", "UnprovenOriginRelation_Kd (.None, x); UnprovenOriginRelation_Kd ref/(ref/i32 during x) during static; UnprovenOriginRelation_Kd ref/(ref/i32) during static", null)]
    [InlineData("U2.1", "v1", "func k(s: ref/i32, h: (ref/i32, " + LeakTarget + ") -> ref/i32 during static) -> ref/i32 during static\n" + LeakClosure + "    return h(s, c@move)\n", "UnprovenOriginContract_Kd c@move; UnprovenOriginRelation_Kd (.None, x); UnprovenOriginRelation_Kd ref/(ref/i32 during x) during static; UnprovenOriginRelation_Kd ref/(ref/i32) during s", LeakLabel)]
    [InlineData("U2.1", "v1_c", "func k(s: ref/i32 during static, h: (ref/i32, " + StaticLeakTarget + ") -> ref/i32 during static) -> ref/i32 during static\n" + LeakClosure + "    return h(s, c@move)\n", "UnprovenOriginRelation_Kd (.None, x); UnprovenOriginRelation_Kd ref/(ref/i32 during x) during static; UnprovenOriginRelation_Kd ref/(ref/i32) during static", null)]
    [InlineData("U2.1", "e1c", "func k(q: ref/i32) -> i32\n    origin q outlives static\n    let g: (ref/i32) -> Option<ref/(ref/i32) during q> = " + ErasedClosure + "\n    return 0\n", "UnprovenOriginRelation_Kd ref/(ref/i32 during x) during static; UnprovenOriginRelation_Kd ref/(ref/i32) during q", null)]
    [InlineData("U2.1", "e1c_n", "func k(q: ref/i32) -> i32\n    let g: (ref/i32) -> Option<ref/(ref/i32) during q> = " + ErasedClosure + "\n    return 0\n", "UnprovenOriginContract_Kd func [] (x: ref/i32) -> Option<ref/(ref/i32 during x) during static> => .None; UnprovenOriginRelation_Kd ref/(ref/i32 during x) during static; UnprovenOriginRelation_Kd ref/(ref/i32) during q", null)]
    [InlineData("U2.1", "nest1", NestedHead + "Option<ref/(ref/i32 during b) during a>) -> i32\n    origin c outlives b\n    let g: " + NestedTarget + "Option<ref/(ref/i32 during b) during a> = f@move\n    return 0\n", "UnprovenOriginRelation_Kd ref/(ref/i32 during b) during a; UnprovenOriginRelation_Kd ref/(ref/i32 during b) during a", null)]
    [InlineData("U2.1", "nest1_n", NestedHead + "i32) -> i32\n    origin c outlives b\n    let g: " + NestedTarget + "i32 = f@move\n    return 0\n", "UnprovenOriginContract_Kd f@move", "the 1st parameter's 1st parameter's well-formedness requires b outlives a, which is not proven")]
    [InlineData("U2.1", "nest2", MemberHead + MemberTarget, "UnprovenOriginContract_Kd f@move", null)]
    [InlineData("U2.1", "nest2_ok", MemberHead + "    origin c outlives b\n" + MemberTarget, "", null)]
    [InlineData("U2.1", "nest2_n", Nested2Head + "    origin c outlives b\n" + Nested2Target, "UnprovenOriginContract_Kd f@move", "the 1st parameter's 1st parameter's 1st parameter requires b outlives c, which is not proven")]
    [InlineData("U2.1", "nest2_c", Nested2Head + "    origin c outlives b\n    origin b outlives c\n" + Nested2Target, "", null)]
    [InlineData("U2.1", "o1", ABCHead + "o: Option<" + FnC + ">) -> i32\n" + CB + "    let g: Option<" + FnB + "> = o@move\n    return 0\n", "UnprovenOriginContract_Kd o@move", NestedLabel)]
    [InlineData("U2.1", "o1_c", ABCHead + "o: Option<" + FnC + ">) -> i32\n" + CBA + "    let g: Option<" + FnB + "> = o@move\n    return 0\n", "", null)]
    [InlineData("U2.1", "o1t", ABCHead + "t: (" + FnC + ", i32)) -> i32\n" + CB + "    let g: (" + FnB + ", i32) = t@move\n    return 0\n", "UnprovenOriginContract_Kd t@move", null)]
    [InlineData("U2.1", "o1t_c", ABCHead + "t: (" + FnC + ", i32)) -> i32\n" + CBA + "    let g: (" + FnB + ", i32) = t@move\n    return 0\n", "", null)]
    [InlineData("U2.1", "o1ret", ABCHead + "o: Option<" + FnC + ">) -> Option<" + FnB + ">\n" + CB + "    return o@move\n", "UnprovenOriginContract_Kd o@move", null)]
    [InlineData("U2.1", "o1ret_c", ABCHead + "o: Option<" + FnC + ">) -> Option<" + FnB + ">\n" + CBA + "    return o@move\n", "", null)]
    [InlineData("U2.1", "o1some", ABCHead + "f: " + FnC + ") -> i32\n" + CB + "    let g: Option<" + FnB + "> = .Some(f@move)\n    return 0\n", "UnprovenOriginContract_Kd f@move", null)] // D-1's site (the argument `.Some(f@move)`, with the payload related) comes with U2.2; the T2 branch keeps that expectation
    [InlineData("U2.1", "o1some_c", ABCHead + "f: " + FnC + ") -> i32\n" + CBA + "    let g: Option<" + FnB + "> = .Some(f@move)\n    return 0\n", "", null)]
    [InlineData("U2.1", "o1asg", ABCHead + "o: Option<" + FnC + ">, p: Option<" + FnB + ">) -> i32\n" + CB + "    var g = p@move\n    g = o@move\n    return 0\n", "UnprovenOriginContract_Kd o@move", null)]
    [InlineData("U2.1", "o1asg_c", ABCHead + "o: Option<" + FnC + ">, p: Option<" + FnB + ">) -> i32\n" + CBA + "    var g = p@move\n    g = o@move\n    return 0\n", "", null)]
    [InlineData("U2.1", "vo1", ABCHead + "o: Option<" + FnC + ">, h: (Option<" + FnB + ">) -> i32) -> i32\n" + CB + "    return h(o@move)\n", "UnprovenOriginContract_Kd o@move", null)]
    [InlineData("U2.1", "vo1_c", ABCHead + "o: Option<" + FnC + ">, h: (Option<" + FnB + ">) -> i32) -> i32\n" + CBA + "    return h(o@move)\n", "", null)]
    [InlineData("U2.1", "pg1", "struct S {a, b, c}\n" + CB + "    public computed p: Option<" + FnB + ">\n        get() -> Option<" + FnB + "> => self.mk()\n    public init() => ()\n    public func mk(self: ref/Self) -> Option<" + FnC + "> => .None\n", "UnprovenOriginContract_Kd self.mk()", null)] // the selected candidate's comparison record (landing review B1; closes PLAN G376)
    [InlineData("U2.1", "pg1_c", "struct S {a, b, c}\n" + CBA + "    public computed p: Option<" + FnB + ">\n        get() -> Option<" + FnB + "> => self.mk()\n    public init() => ()\n    public func mk(self: ref/Self) -> Option<" + FnC + "> => .None\n", "", null)]
    [InlineData("U2.1", "cal2", CallableApply + "    let c = " + ErasedClosure + "\n    return apply(c@ref)\n", "UnprovenConstraint_Kd c@ref; UnprovenOriginRelation_Kd ref/(ref/i32 during x) during static", null)]
    [InlineData("U2.1", "cal2_c", CallableApply + "    let c = func [] (x: ref/i32) -> Option<ref/(ref/i32 during static) during x> => .None\n    return apply(c@ref)\n", "", null)]
    [InlineData("U2.1", "q3_flat", FlatApply + "func use()\n    var local: i32 = 1\n    let p = local@ref\n    let c = func [p] () => p\n    let r = apply(c@ref)\n", "UnprovenConstraint_Kd c@ref", null)]
    [InlineData("U2.1", "q6_flat", FlatApply + "func use()\n    let n: i32 = 1\n    let c = func [n@ref] () => n\n    let r = apply(c@ref)\n", "UnprovenConstraint_Kd c@ref", null)]
    [InlineData("U2.1", "q3_flat_c", FlatApply + "func use(p: ref/i32 during static)\n    let c = func [p] () => p\n    let r = apply(c@ref)\n", "", null)]
    [InlineData("U2.1", "two", "func k(q: ref/i32, r: ref/i32, f: (ref/i32 during q) -> Option<ref/(ref/i32 during q) during r>) -> i32\n    let g: (ref/i32 during r) -> Option<ref/(ref/i32 during q) during q> = f@move\n    return 0\n", "UnprovenOriginContract_Kd f@move; UnprovenOriginRelation_Kd ref/(ref/i32 during q) during r", "the 1st parameter requires r outlives q, which is not proven")]
    [InlineData("U2.1", "two_c", "func k(q: ref/i32, r: ref/i32, f: (ref/i32 during q) -> Option<ref/(ref/i32 during q) during r>) -> i32\n    origin r outlives q\n    origin q outlives r\n    let g: (ref/i32 during r) -> Option<ref/(ref/i32 during q) during q> = f@move\n    return 0\n", "", null)]
    public void EveryCallableComparisonJudgesTheImplementationsWellFormedness(string unit, string form, string body, string records, string? label)
        => OriginRelationDiagnosticTest.AssertRecords($"{form} [{unit}]", body, records, label);

    // Landing review B1 and its re-check (SPEC 10.1, 10.3, 10.4 step 2, 15.6.1; DECISIONS R4-M155): every fit before selection, of a
    // candidate's result, argument (also a waiting part's late Type) or slot, judges the structural part alone, so neither the
    // implementation's own well-formedness nor an Origin inside a Function Type drops a candidate for another to win; after selection the
    // whole contract is the record at the result or the argument. sel2 (its method form sel1) and asel (its waiting form aselw) stay
    // ambiguous, as their controls sel2ctl, sel2cba and aselcba; a lone candidate (sel2one, asel1, aselw1, apre1) and the strictly best
    // i32 candidate (sel4run, as dev selects it) are selected and their comparison is the record; pre1b and apre, a Function Type's member
    // Origin, are ambiguous (dev accepted them); two Function values at one slot (slot1) differ only in Origins, so T takes the first and
    // the second's comparison is the record, and with `b outlives a` it holds (slot1cba; dev rejected it).
    // PLAN G379 (a) (SPEC 15.6.1, 10.8, 10.4, 10.7): a Closure's erasure fits by its structural part alone, its Origin part judged once
    // after selection at the argument: ambiguous where only an Origin differs (clsel, as its Function-value control clfv; a join with a
    // Never source clselif1, a join of two Closures clselif, a literal clselw, a payload clselarr), and with a lone candidate the
    // erasure's Proof record at the argument (clselctl1n, nb1n, the literal's clselctl1nw, the join's sources clselctl1nif, escc) or
    // nothing where a premise proves it (clselctl1, nb1, clselctl1w, clselctl1if; G519's r04n and z02n). Ranking reads no Origin: step 3
    // picks the non-generic (nb3, its join nb3if and Never-source join nb3if1 valid; nb3b, nb3bif, nb3bif1 its Proof record) and step 1
    // the `uniq` or the `a` candidate (rank2*, rank3*), its failing erasure then the record; the Front's twins put the Origin in the result
    // (tw-res), on another parameter (tw-osel2, tw-joinsel1; tw-osel2-ok's selection is AClosuresOriginPartNeverSelectsACandidate's
    // fixture) and the stand-in at one candidate only (tw-mixsel). Dev accepted clsel, clselif1, nb3b, nb3bif1, rank2bc, rank3i1, tw-res,
    // tw-osel2, tw-joinsel1 and tw-mixsel and rejected clselctl1, nb1, r04n and z02n. A Function Item's erasure fits by its structural
    // part alone too, its contract the conversion's after selection (R4-M213 for Items, ArgFlow ruling 181; PLAN G379 (b)'s Item arm):
    // ambiguous where only an Origin differs (itsel, frsel; dev accepted them), and with a lone or the selected candidate the
    // conversion's record at the Item (itselctl1n, frselctl1n, G514's t4q, kt_bad, the defaulted pair's kdd_bad, which dev accepted;
    // dev's records were NoApplicableOverload_Kd), as at a Case payload (xd_bad, kd_bad; ks3, ks4, kd_ok, xd_ok and the Closure payload
    // xcl_ok valid, xcl_bad its record); itselctl1 and G519's Item forms r06n and r06 are accepted. A function reference that needs S
    // is judged so too, by its slots or its erasure (u2, u2g; R7-P4 T2). The Middle's consent rows (C-387): the selected callee's result decides the Loan (d-selI
    // its conflict, d-selR none; dev selected the generic one), an erasure beside a generic `F` candidate is incomparable (e-owv; dev
    // accepted it; e-owu, a `var` region, likewise), and an Origin nested in an input's result or referent is proven by premises (c-nfnv, c-nrefv2). G379 (a)
    // Revision 3 (SPEC 7.7.4, 10.1 step 5, 10.2, 15.6.1, 15.6.5; the owner's O-404, O-1242 (A)): an erasure's receiver condition decides its row, and `Owned`,
    // which asks Origins alone, is what the selected conversion owes. An Exclusive-receiver Closure leaves `run<F>` selected (e-rcv, e-rcv0; dev rejected e-rcv0; e-rcvg the generic one alone), alone
    // no candidate applies (e-rcvl) and at an initialization it is the Type mismatch (e-rcvi); a Shared one is incomparable (e-rcvsh,
    // e-rcvsh0). A Closure holding a borrow of a body local is not Owned: beside `run<F>` the call is ambiguous (e-owr, e-owr0, e-owra), alone
    // the conversion's Constraint is the record at the argument (e-owr0-lone; f-cap, beside its contract's), as at an initialization (e-owri). An Owned
    // Unknown (e-owp, a parameter) or Proven (e-ows, `static`; e-owe, no capture) leaves the erasure incomparable (dev accepted them; e-owe
    // and e-ows are the Closure form of t_b5 and t_b6, shape from the 11-07 board, sources lost); alone, the Unknown is the obligation's
    // record (e-owpl) and the Proven valid (e-owsl). PLAN G492-a (ii) (B's rulings 28 (1), 30 (1); the Front's C-395 twins): a `let`
    // region's value is read where the judged Origin is a value the program stores, a capture's part (e-owsl) or a capture's unwritten slot
    // inside a nested body (e-owsinx), and in x's own body a written `during x` reads as x's value (e-owsly valid; e-owply, `x = p`, the
    // Unknown's record), also as a Closure's fixed signature Origin (e-owsig, 15.3.4: like any value whose Type names it). e-owsin, an
    // Owned judgment inside c of a capture whose Type names x through c's signature, is invalid: a region a signature names stays the
    // region there, which c does not carry (SPEC 15.3.4, 15.6.5's Closure sentence; R7-O2 A1's CarriedRegion closes D-862). Its
    // relation form (C-488, the Front's O3 census): a_nf_lift_clo returns v, whose Type names r through lift's signature, as `during p`;
    // lift carries nothing, so `r outlives p` has no premise there (R8-M56, O-443 (a)).
    [Theory]
    [InlineData("sel2", MkC + MkT + CallMk, "AmbiguousBinding_Kd mk(1, a, b, c)")]
    [InlineData("sel1", "struct S {a, b, c}\n" + CB + "    public func p(self: ref/Self) -> i32\n        let r: Option<" + FnB + "> = self.mk(1)\n        return 0\n    public init() => ()\n    public func mk(self: ref/Self, x: i32) -> Option<" + FnC + "> => .None\n    public func mk<T>(self: ref/Self, x: T) -> Option<" + FnB + "> => .None\n", "AmbiguousBinding_Kd self.mk(1)")]
    [InlineData("sel2ctl", "func mk" + MkParameters + FnB + ">\n" + CB + "    return .None\n" + MkT + CallMk, "AmbiguousBinding_Kd mk(1, a, b, c)")]
    [InlineData("sel2cba", MkC + MkT + KHead + CBA + "    let r: Option<" + FnB + "> = mk(1, a, b, c)\n    return 0\n", "AmbiguousBinding_Kd mk(1, a, b, c)")]
    [InlineData("sel2one", MkC + CallMk, "UnprovenOriginContract_Kd mk(1, a, b, c)")]
    [InlineData("sel4run", MkC + MkT + KHead + CB + "    let v: i32 = 1\n    let r: Option<" + FnB + "> = mk(v, a, b, c)\n    return 0\n", "UnprovenOriginContract_Kd mk(v, a, b, c)")]
    [InlineData("pre1b", "func mk(x: i32, b: ref/i32, c: ref/i32) -> Option<(ref/i32 during b) -> i32>\n    return .None\nfunc mk<T>(x: T, b: ref/i32, c: ref/i32) -> Option<(ref/i32 during c) -> i32>\n    return .None\nfunc k(b: ref/i32, c: ref/i32) -> i32\n    origin c outlives b\n    let r2: Option<(ref/i32 during b) -> i32> = mk(1, b, c)\n    return 0\n", "AmbiguousBinding_Kd mk(1, b, c)")]
    [InlineData("asel", HB + HC + KF + "    return h(a, b, c, f@move, 1)\n", "AmbiguousBinding_Kd h(a, b, c, f@move, 1)")]
    [InlineData("aselcba", HB + HC + KF + "    origin b outlives a\n    return h(a, b, c, f@move, 1)\n", "AmbiguousBinding_Kd h(a, b, c, f@move, 1)")]
    [InlineData("asel1", HB + KF + "    return h(a, b, c, f@move, 1)\n", "UnprovenOriginContract_Kd f@move")]
    [InlineData("aselw", HB + HC + KF + "    return h(a, b, c, identity(f@move), 1)\n", "AmbiguousBinding_Kd h(a, b, c, identity(f@move), 1)")]
    [InlineData("aselw1", HB + KF + "    return h(a, b, c, identity(f@move), 1)\n", "UnprovenOriginContract_Kd identity(f@move)")]
    [InlineData("apre", HPre + "func h(x: (ref/i32 during static) -> i32, n: i64, b: ref/i32) -> i32 => 1\n" + KPre, "AmbiguousBinding_Kd h(f@move, 1, b)")]
    [InlineData("apre1", HPre + KPre, "UnprovenOriginContract_Kd f@move")]
    [InlineData("slot1", PairFG + CB + "    return pair(f@move, g@move)\n", "UnprovenOriginContract_Kd g@move")]
    [InlineData("slot1cba", PairFG + CBA + "    return pair(f@move, g@move)\n", "")]
    [InlineData("clsel", HPre + HStatic + KCl + LetCl + "    return h(cl@move, 1, b)\n", "AmbiguousBinding_Kd h(cl@move, 1, b)")]
    [InlineData("clfv", HPre + HStatic + KCl + LetCl + "    let fv: (ref/i32 during c) -> i32 = cl@move\n    return h(fv@move, 1, b)\n", "AmbiguousBinding_Kd h(fv@move, 1, b)")]
    [InlineData("clselctl1", HPre + KCl + "    origin b outlives c\n" + LetCl + "    return h(cl@move, 1, b)\n", "")]
    [InlineData("clselctl1n", HPre + KCl + LetCl + "    return h(cl@move, 1, b)\n", "UnprovenOriginContract_Kd cl@move")]
    [InlineData("clselif1", HPre + HStatic + KClReady + LetCl + "    return h(if ready => cl@move else => $abort(\"x\"), 1, b)\n", "AmbiguousBinding_Kd h(if ready => cl@move else => $abort(\"x\"), 1, b)")]
    [InlineData("clselif", HPre + HStatic + KClReady + LetCl + LetCm + ClJoin, "AmbiguousBinding_Kd h(if ready => cl@move else => cm@move, 1, b)")]
    [InlineData("clselctl1if", HPre + KClReady + "    origin b outlives c\n" + LetCl + LetCm + ClJoin, "")]
    [InlineData("clselctl1nif", HPre + KClReady + LetCl + LetCm + ClJoin, "UnprovenOriginContract_Kd cl@move; UnprovenOriginContract_Kd cm@move")]
    // ArgFlow rulings 184, 185 (B1, one level above cause A): before selection a Tuple, array or Dictionary literal part of a waiting
    // join position is fitted by its own parts (rule A at every position kind), its erasure by the structural part (LateAdaptation
    // reads ErasureSignatureFits), the contract the conversion's after selection, the join resting on its failure (ja3n, ja7n).
    [InlineData("ja1", "func h(x: ((ref/i32 during b) -> i32, i32), n: i32, b: ref/i32) -> i32 => 0\nfunc h(x: ((ref/i32 during static) -> i32, i32), n: i64, b: ref/i32) -> i32 => 1\nfunc mk<T>() -> T => $abort(\"x\")\nfunc k(b: ref/i32, c: ref/i32, ready: bool) -> i32\n    origin c outlives b\n    let cl = func [] (x: ref/i32 during c) -> i32 => 0\n    return h(if ready => (cl@move, 1) else => mk(), 1, b)\n", "AmbiguousBinding_Kd h(if ready => (cl@move, 1) else => mk(), 1, b)")]
    [InlineData("ja5", "func h(x: ((ref/i32 during b) -> i32, i32), n: i32, b: ref/i32) -> i32 => 0\nfunc h(x: ((ref/i32 during static) -> i32, i32), n: i64, b: ref/i32) -> i32 => 1\nfunc mk<T>() -> T => $abort(\"x\")\nfunc k(b: ref/i32, c: ref/i32, ready: bool) -> i32\n    origin c outlives b\n    func it(x: ref/i32 during c) -> i32 => 0\n    return h(if ready => (it, 1) else => mk(), 1, b)\n", "AmbiguousBinding_Kd h(if ready => (it, 1) else => mk(), 1, b)")]
    [InlineData("ja1n", "func h(x: ((ref/i32 during b) -> i32, i32), n: i32, b: ref/i32) -> i32 => 0\nfunc mk<T>() -> T => $abort(\"x\")\nfunc k(b: ref/i32, c: ref/i32, ready: bool) -> i32\n    origin c outlives b\n    let cl = func [] (x: ref/i32 during c) -> i32 => 0\n    return h(if ready => (cl@move, 1) else => mk(), 1, b)\n", "UnprovenOriginContract_Kd cl@move")]
    [InlineData("ja1v", "func h(x: ((ref/i32 during b) -> i32, i32), n: i32, b: ref/i32) -> i32 => 0\nfunc mk<T>() -> T => $abort(\"x\")\nfunc k(b: ref/i32, c: ref/i32, ready: bool) -> i32\n    origin c outlives b\n    origin b outlives c\n    let cl = func [] (x: ref/i32 during c) -> i32 => 0\n    return h(if ready => (cl@move, 1) else => mk(), 1, b)\n", "")]
    [InlineData("ja2n", "func h(x: ((ref/i32 during b) -> i32, i32), n: i32, b: ref/i32) -> i32 => 0\nfunc mk<T>() -> T => $abort(\"x\")\nfunc k(b: ref/i32, c: ref/i32, ready: bool) -> i32\n    origin c outlives b\n    func it(x: ref/i32 during c) -> i32 => 0\n    return h(if ready => (it, 1) else => mk(), 1, b)\n", "UnprovenOriginContract_Kd it")]
    [InlineData("ja2v", "func h(x: ((ref/i32 during b) -> i32, i32), n: i32, b: ref/i32) -> i32 => 0\nfunc mk<T>() -> T => $abort(\"x\")\nfunc k(b: ref/i32, c: ref/i32, ready: bool) -> i32\n    origin c outlives b\n    origin b outlives c\n    func it(x: ref/i32 during c) -> i32 => 0\n    return h(if ready => (it, 1) else => mk(), 1, b)\n", "")]
    [InlineData("ja4n", "func h(x: [1 of (ref/i32 during b) -> i32], n: i32, b: ref/i32) -> i32 => 0\nfunc mk<T>() -> T => $abort(\"x\")\nfunc k(b: ref/i32, c: ref/i32, ready: bool) -> i32\n    origin c outlives b\n    let cl = func [] (x: ref/i32 during c) -> i32 => 0\n    return h(if ready => [cl@move] else => mk(), 1, b)\n", "UnprovenOriginContract_Kd cl@move")]
    [InlineData("ja3n", "func h(x: (ref/i32 during b) -> i32, n: i32, b: ref/i32) -> i32 => 0\nfunc mk<T>() -> T => $abort(\"x\")\nfunc k(b: ref/i32, c: ref/i32, ready: bool) -> i32\n    origin c outlives b\n    let cl = func [] (x: ref/i32 during c) -> i32 => 0\n    let cm = func [] (x: ref/i32 during c) -> i32 => 1\n    return h(if ready => (if ready => cl@move else => cm@move) else => mk(), 1, b)\n", "UnprovenOriginContract_Kd cl@move; UnprovenOriginContract_Kd cm@move")]
    [InlineData("ja3v", "func h(x: (ref/i32 during b) -> i32, n: i32, b: ref/i32) -> i32 => 0\nfunc mk<T>() -> T => $abort(\"x\")\nfunc k(b: ref/i32, c: ref/i32, ready: bool) -> i32\n    origin c outlives b\n    origin b outlives c\n    let cl = func [] (x: ref/i32 during c) -> i32 => 0\n    let cm = func [] (x: ref/i32 during c) -> i32 => 1\n    return h(if ready => (if ready => cl@move else => cm@move) else => mk(), 1, b)\n", "")]
    [InlineData("ja3i", "func h(x: (ref/i32 during b) -> i32, n: i32, b: ref/i32) -> i32 => 0\nfunc mk<T>() -> T => $abort(\"x\")\nfunc k(b: ref/i32, c: ref/i32, ready: bool) -> i32\n    origin c outlives b\n    func it(x: ref/i32 during c) -> i32 => 0\n    func it2(x: ref/i32 during c) -> i32 => 1\n    return h(if ready => (if ready => it else => it2) else => mk(), 1, b)\n", "UnprovenOriginContract_Kd it; UnprovenOriginContract_Kd it2")]
    [InlineData("ja7n", "func h(x: ((ref/i32 during b) -> i32, i32), n: i32, b: ref/i32) -> i32 => 0\nfunc mk<T>() -> T => $abort(\"x\")\nfunc k(b: ref/i32, c: ref/i32, ready: bool) -> i32\n    origin c outlives b\n    let cl = func [] (x: ref/i32 during c) -> i32 => 0\n    let cm = func [] (x: ref/i32 during c) -> i32 => 1\n    return h(if ready => (if ready => cl@move else => cm@move, 1) else => mk(), 1, b)\n", "UnprovenOriginContract_Kd cl@move; UnprovenOriginContract_Kd cm@move")]
    [InlineData("jo1", "func h(x: (ref/i32 during b, i32), n: i32, b: ref/i32) -> i32 => 0\nfunc h(x: (ref/i32 during static, i32), n: i64, b: ref/i32) -> i32 => 1\nfunc mk<T>() -> T => $abort(\"x\")\nfunc k(b: ref/i32, c: ref/i32, ready: bool) -> i32\n    origin c outlives b\n    return h(if ready => (c, 1) else => mk(), 1, b)\n", "AmbiguousBinding_Kd h(if ready => (c, 1) else => mk(), 1, b)")]
    [InlineData("jo1v", "func h(x: (ref/i32 during b, i32), n: i32, b: ref/i32) -> i32 => 0\nfunc mk<T>() -> T => $abort(\"x\")\nfunc k(b: ref/i32, c: ref/i32, ready: bool) -> i32\n    origin c outlives b\n    return h(if ready => (c, 1) else => mk(), 1, b)\n", "")]
    [InlineData("jo1n", "func h(x: (ref/i32 during b, i32), n: i32, b: ref/i32) -> i32 => 0\nfunc mk<T>() -> T => $abort(\"x\")\nfunc k(b: ref/i32, c: ref/i32, ready: bool) -> i32\n    return h(if ready => (c, 1) else => mk(), 1, b)\n", "")] // PLAN G2551: the waiting position's places are evidence, so (c, 1) bounds h's b as jo4n's [c] does (BU-156's interim before)
    // PLAN G1379 (B's rulings 9 and 10; DECISIONS BU-223 as amended): J2 names a per-call input too, so h's `b` is a region of the call
    // that `[c]`'s element and the argument `b` both bound, their meet (SPEC 15.3.4, 15.6.4 steps 1-3, 15.3.6): jo4n, jo4o (reordered),
    // jo4r and jg1 (a Type slot) are valid (BU-156's interim before); jo4s's fixed `static` keeps one record at the element. The Front's
    // twins (C-567 C1, C2): an input at an invariant position (jo4i), a written clause that the late source breaks (jo4w), an input the
    // waiting position names only inside a Function Type (jo4f: opened since PLAN G942, where the Closure's fixed input still needs
    // `b outlives c`), and an input both unsolved (the Never argument)
    // and waited in one call, one region (jo4z). jo4w records SPEC's one failure, `e outlives c` at the join, related to the clause; its
    // second record, `e outlives (b and c)` at the waited element (J2's record selection: PLAN G1379, B's ruling 11), read the same clause
    // through the region fixed at its limits, where `b outlives c` makes `(b and c)` c: the same unproven premise, gone with PLAN G1921
    // as jc1w's (SPEC 23.1.2; DECISIONS Q13). jo4i's one failure, `b outlives p`, is recorded once: the call's region reads as its value
    // b from the call's end (PLAN G2334), so its second record, the same relation over the region (PLAN G2102), is gone; since the
    // waiting position's element is evidence (PLAN G2551), `c@move`'s p bounds the region first and the argument `b` carries it.
    [InlineData("jo4n", "func h(x: [1 of ref/i32 during b], n: i32, b: ref/i32) -> i32 => 0\nfunc mk<T>() -> T => $abort(\"x\")\nfunc k(b: ref/i32, c: ref/i32, ready: bool) -> i32\n    return h(if ready => [c] else => mk(), 1, b)\n", "")]
    [InlineData("jo4o", "func h(b: ref/i32, x: [1 of ref/i32 during b]) -> i32 => 0\nfunc mk<T>() -> T => $abort(\"x\")\nfunc k(b: ref/i32, c: ref/i32, ready: bool) -> i32\n    return h(b, if ready => [c] else => mk())\n", "")]
    [InlineData("jo4r", "func h(x: [1 of ref/i32 during b], n: i32, b: ref/i32) -> i32 => 0\nfunc mk<T>() -> T => $abort(\"x\")\nfunc k(bb: ref/i32, c: ref/i32, ready: bool) -> i32\n    return h(if ready => [c] else => mk(), 1, bb)\n", "")]
    [InlineData("jo4s", "func h(x: [1 of ref/i32 during static], n: i32, b: ref/i32) -> i32 => 0\nfunc mk<T>() -> T => $abort(\"x\")\nfunc k(b: ref/i32, c: ref/i32, ready: bool) -> i32\n    return h(if ready => [c] else => mk(), 1, b)\n", "UnprovenOriginRelation_Kd c")]
    [InlineData("jg1", "func hg<T>(x: [1 of T], y: T) -> i32 => 0\nfunc mk<T>() -> T => $abort(\"x\")\nfunc k(b: ref/i32, c: ref/i32, ready: bool) -> i32\n    return hg(if ready => [c] else => mk(), b)\n", "")]
    [InlineData("jo4i", "func h(x: [1 of uniq/(ref/i32 during b) during u], n: i32, b: ref/i32) -> i32 => 0\nfunc mk<T>() -> T => $abort(\"x\")\nfunc k(b: ref/i32, c: uniq/(ref/i32 during p) during r, ready: bool) -> i32\n    return h(if ready => [c@move] else => mk(), 1, b)\n", "UnprovenOriginRelation_Kd b")]
    [InlineData("jo4w", "func mk<T>() -> T => $abort(\"x\")\nfunc k(b: ref/i32, c: ref/i32, e: ref/i32, ready: bool) -> i32\n    origin b outlives c\n    func h(x: [1 of ref/i32 during bb], n: i32, bb: ref/i32) -> i32\n        origin bb outlives c\n        return 0\n    return h(if ready => [e] else => mk(), 1, b)\n", "UnprovenOriginRelation_Kd if ready => [e] else => mk()")]
    [InlineData("jo4f", "func h(x: [1 of (ref/i32 during b) -> i32], n: i32, b: ref/i32) -> i32 => 0\nfunc mk<T>() -> T => $abort(\"x\")\nfunc k(b: ref/i32, c: ref/i32, ready: bool) -> i32\n    let cl = func [] (x: ref/i32 during c) -> i32 => 0\n    return h(if ready => [cl@move] else => mk(), 1, b)\n", "UnprovenOriginContract_Kd cl@move")]
    [InlineData("jo4z", "func h(x: [1 of ref/i32 during b], n: i32, b: ref/i32) -> i32 => 0\nfunc mk<T>() -> T => $abort(\"x\")\nfunc k(c: ref/i32, ready: bool) -> i32\n    return h(if ready => [c] else => mk(), 1, $abort(\"x\"))\n", "")]
    [InlineData("jo4v", "func h(x: [1 of ref/i32 during b], n: i32, b: ref/i32) -> i32 => 0\nfunc mk<T>() -> T => $abort(\"x\")\nfunc k(b: ref/i32, c: ref/i32, ready: bool) -> i32\n    origin c outlives b\n    return h(if ready => [c] else => mk(), 1, b)\n", "")]
    [InlineData("jd1n", "func h(x: Dictionary<i32, (ref/i32 during b) -> i32>, n: i32, b: ref/i32) -> i32 => 0\nfunc mk<T>() -> T => $abort(\"x\")\nfunc k(b: ref/i32, c: ref/i32, ready: bool) -> i32\n    origin c outlives b\n    let cl = func [] (x: ref/i32 during c) -> i32 => 0\n    return h(if ready => [1: cl@move] else => mk(), 1, b)\n", "UnprovenOriginContract_Kd cl@move")]
    [InlineData("jd1v", "func h(x: Dictionary<i32, (ref/i32 during b) -> i32>, n: i32, b: ref/i32) -> i32 => 0\nfunc mk<T>() -> T => $abort(\"x\")\nfunc k(b: ref/i32, c: ref/i32, ready: bool) -> i32\n    origin c outlives b\n    origin b outlives c\n    let cl = func [] (x: ref/i32 during c) -> i32 => 0\n    return h(if ready => [1: cl@move] else => mk(), 1, b)\n", "")]
    [InlineData("jo5", "func h(x: Option<ref/i32 during b>, n: i32, b: ref/i32) -> i32 => 0\nfunc h(x: Option<ref/i32 during static>, n: i64, b: ref/i32) -> i32 => 1\nfunc mk<T>() -> T => $abort(\"x\")\nfunc k(b: ref/i32, c: ref/i32, o: Option<ref/i32 during c>, ready: bool) -> i32\n    return h(if ready => o else => mk(), 1, b)\n", "AmbiguousBinding_Kd h(if ready => o else => mk(), 1, b)")]
    // ArgFlow ruling 186 (jo2s): a borrowed owner temporary of a literal, an aggregate or a value join carries its borrow Type
    // (TemporaryBorrow), so the selected call judges it at a fixed Origin (SPEC 10.2 Temporaries, 3.6, 14.9.2 step 3); a join
    // whose Target Result Type step 1 fixed judges each source once, at its value (step 4: jo5s at o; jo5j, step 2, at the join).
    [InlineData("jo2s", "func h(x: ref/i32 during static, n: i32, b: ref/i32) -> i32 => 0\nfunc mk<T>() -> T => $abort(\"x\")\nfunc k(b: ref/i32, c: ref/i32, ready: bool) -> i32\n    return h(if ready => c else => mk(), 1, b)\n", "UnsatisfiedOriginRelation_Kd if ready => c else => mk()")]
    [InlineData("jo2sv", "func h(x: ref/i32 during static, n: i32, b: ref/i32) -> i32 => 0\nfunc mk<T>() -> T => $abort(\"x\")\nfunc k(b: ref/i32, c: ref/i32, ready: bool) -> i32\n    origin c outlives static\n    return h(if ready => c else => mk(), 1, b)\n", "UnsatisfiedOriginRelation_Kd if ready => c else => mk()")]
    [InlineData("jt1", "func h(x: ref/i32 during static, n: i32, b: ref/i32) -> i32 => 0\nfunc mk<T>() -> T => $abort(\"x\")\nfunc k(b: ref/i32, c: ref/i32, ready: bool) -> i32\n    return h(5, 1, b)\n", "UnsatisfiedOriginRelation_Kd 5")]
    [InlineData("jt2", "func h(x: ref/i32 during static, n: i32, b: ref/i32) -> i32 => 0\nfunc mk<T>() -> T => $abort(\"x\")\nfunc k(b: ref/i32, c: ref/i32, ready: bool) -> i32\n    return h(if ready => 5 else => mk(), 1, b)\n", "UnsatisfiedOriginRelation_Kd if ready => 5 else => mk()")]
    [InlineData("jt6", "func h(x: ref/(i32, i32) during static, n: i32, b: ref/i32) -> i32 => 0\nfunc mk<T>() -> T => $abort(\"x\")\nfunc k(b: ref/i32, c: ref/i32, ready: bool) -> i32\n    return h((1, 2), 1, b)\n", "UnsatisfiedOriginRelation_Kd (1, 2)")]
    [InlineData("jt9", "func h(x: ref/[2 of i32] during static, n: i32, b: ref/i32) -> i32 => 0\nfunc mk<T>() -> T => $abort(\"x\")\nfunc k(b: ref/i32, c: ref/i32, ready: bool) -> i32\n    return h([1, 2], 1, b)\n", "UnsatisfiedOriginRelation_Kd [1, 2]")]
    [InlineData("jo5s", "func h(x: Option<ref/i32 during static>, n: i32, b: ref/i32) -> i32 => 0\nfunc mk<T>() -> T => $abort(\"x\")\nfunc k(b: ref/i32, c: ref/i32, o: Option<ref/i32 during c>, ready: bool) -> i32\n    return h(if ready => o else => mk(), 1, b)\n", "UnprovenOriginRelation_Kd o")]
    [InlineData("jo5s0", "func h(x: Option<ref/i32 during static>, n: i32, b: ref/i32) -> i32 => 0\nfunc k(b: ref/i32, c: ref/i32, o: Option<ref/i32 during c>, ready: bool) -> i32\n    return h(o, 1, b)\n", "UnprovenOriginRelation_Kd o")]
    [InlineData("jo5j", "func h(x: Option<ref/i32 during static>, n: i32, b: ref/i32) -> i32 => 0\nfunc k(b: ref/i32, c: ref/i32, o: Option<ref/i32 during c>, s: Option<ref/i32 during static>, ready: bool) -> i32\n    return h(if ready => o else => s, 1, b)\n", "UnprovenOriginRelation_Kd if ready => o else => s")]
    [InlineData("jo5v", "func h(x: Option<ref/i32 during static>, n: i32, b: ref/i32) -> i32 => 0\nfunc mk<T>() -> T => $abort(\"x\")\nfunc k(b: ref/i32, c: ref/i32, o: Option<ref/i32 during c>, ready: bool) -> i32\n    origin c outlives static\n    return h(if ready => o else => mk(), 1, b)\n", "")]
    [InlineData("clselw", HPre + HStatic + KCl + ClWritten, "AmbiguousBinding_Kd h(func [] (x: ref/i32 during c) -> i32 => 0, 1, b)")]
    [InlineData("clselctl1w", HPre + KCl + "    origin b outlives c\n" + ClWritten, "")]
    [InlineData("clselctl1nw", HPre + KCl + ClWritten, "UnprovenOriginContract_Kd func [] (x: ref/i32 during c) -> i32 => 0")]
    [InlineData("clselarr", "func h(x: Option<(ref/i32 during b) -> i32>, n: i32, b: ref/i32) -> i32 => 0\nfunc h(x: Option<(ref/i32 during static) -> i32>, n: i64, b: ref/i32) -> i32 => 1\n" + KCl + LetCl + "    return h(.Some(cl@move), 1, b)\n", "AmbiguousBinding_Kd h(.Some(cl@move), 1, b)")]
    [InlineData("nb1", "func use(q: ref/i32, f: (ref/i32 during q) -> i32) -> i32 => f(q)\nfunc k(p: ref/i32, q: ref/i32) -> i32\n    origin q outlives p\n    let c = func [] (x: ref/i32 during p) -> i32 => x@follow\n    return use(q, c@move)\n", "")]
    [InlineData("nb1n", "func use(q: ref/i32, f: (ref/i32 during q) -> i32) -> i32 => f(q)\nfunc k(p: ref/i32, q: ref/i32) -> i32\n    let c = func [] (x: ref/i32 during p) -> i32 => x@follow\n    return use(q, c@move)\n", "UnprovenOriginContract_Kd c@move")]
    [InlineData("escc", "func make<T>(v: ref/i32 during x, action: (ref/i32 during x) -> T) -> T => action(v)\nfunc g() -> ref/i32 during static\n    let local: i32 = 6\n    let c = func (k: ref/i32) => k\n    return make(local@ref, c)\n", "UnsatisfiedOriginRelation_Kd make(local@ref, c)")] // SPEC 10.8 sentence 2: the record moves to the call (PLAN G2342)
    [InlineData("nb3", HNb3 + Nb3K + "    return h(v, a, b, c@move)\n", "")]
    [InlineData("nb3b", HNb3b + Nb3K + "    return h(v, a, b, c@move)\n", "UnprovenOriginContract_Kd c@move")]
    [InlineData("nb3if", HNb3 + Nb3KReady + LetD + "    let v: i32 = 1\n    return h(v, a, b, if ready => c@move else => d@move)\n", "")]
    [InlineData("nb3bif", HNb3b + Nb3KReady + LetD + "    let v: i32 = 1\n    return h(v, a, b, if ready => c@move else => d@move)\n", "UnprovenOriginContract_Kd c@move; UnprovenOriginContract_Kd d@move")]
    [InlineData("nb3if1", HNb3 + Nb3KReady + "    let v: i32 = 1\n    return h(v, a, b, if ready => c@move else => $abort(\"x\"))\n", "")]
    [InlineData("nb3bif1", HNb3b + Nb3KReady + "    let v: i32 = 1\n    return h(v, a, b, if ready => c@move else => $abort(\"x\"))\n", "UnprovenOriginContract_Kd if ready => c@move else => $abort(\"x\")")]
    [InlineData("rank2if", Rank2Uniq + Rank2Ref + Rank2KReady + "    return h(if ready => c@move else => d@move, a, b, x)\n", "")]
    [InlineData("rank2bif", Rank2bUniq + Rank2bRef + Rank2KReady + "    return h(if ready => c@move else => d@move, a, b, x)\n", "UnprovenOriginContract_Kd c@move; UnprovenOriginContract_Kd d@move")]
    [InlineData("rank2c", Rank2Uniq + Rank2Ref + Rank2K + "    return h(c@move, a, b, x)\n", "")]
    [InlineData("rank2bc", Rank2bUniq + Rank2bRef + Rank2K + "    return h(c@move, a, b, x)\n", "UnprovenOriginContract_Kd c@move")]
    [InlineData("rank3v", Rank3A + Rank3K + LetG2 + "    return h(if ready => g1@move else => g2@move, a, x)\n", "")]
    [InlineData("rank3v1", Rank3A + Rank3K + "    return h(if ready => g1@move else => $abort(\"y\"), a, x)\n", "")]
    [InlineData("rank3vc", Rank3A + Rank3K + "    return h(g1@move, a, x)\n", "")]
    [InlineData("rank3i", Rank3Static + Rank3K + LetG2 + "    return h(if ready => g1@move else => g2@move, a, x)\n", "UnprovenOriginContract_Kd g1@move; UnprovenOriginContract_Kd g2@move")]
    [InlineData("rank3i1", Rank3Static + Rank3K + "    return h(if ready => g1@move else => $abort(\"y\"), a, x)\n", "UnprovenOriginContract_Kd if ready => g1@move else => $abort(\"y\")")]
    [InlineData("r04n", K3Named + PremiseHost + "    origin s outlives t\n    let c = func [] (x: ref/i32 during t) -> i32 => 5\n    return k3(s, c)\n", "")]
    [InlineData("r04n_bad", K3Named + PremiseHost + "    let c = func [] (x: ref/i32 during t) -> i32 => 5\n    return k3(s, c)\n", "UnprovenOriginContract_Kd c")]
    [InlineData("z02n", K3Named + ZHost + "    origin a outlives b\n" + LetCb, "")]
    [InlineData("z02n_bad", K3Named + ZHost + "    origin b outlives a\n" + LetCb, "UnprovenOriginContract_Kd cb")]
    [InlineData("r06n", K3Named + PremiseHost + NestedHn + "    return k3(s, hn)\n", "")]
    [InlineData("r06", K3Named + PremiseHost + NestedHn + "    let g = k3\n    return g(s, hn)\n", "")]
    [InlineData("t4q_ok", "func h3(x: ref/i32 during static) -> i32 => 5\nfunc host(s: ref/i32 during static) -> i32\n    func run(q: ref/i32, f: (ref/i32 during q) -> i32) -> i32 => 0\n    return run(s, h3)\n", "")]
    [InlineData("itsel", HPre + HStatic + KCl + "    func it(x: ref/i32 during c) -> i32 => 0\n    return h(it, 1, b)\n", "AmbiguousBinding_Kd h(it, 1, b)")]
    [InlineData("itselctl1", HPre + KCl + "    origin b outlives c\n    func it(x: ref/i32 during c) -> i32 => 0\n    return h(it, 1, b)\n", "")]
    [InlineData("itselctl1n", HPre + KCl + "    func it(x: ref/i32 during c) -> i32 => 0\n    return h(it, 1, b)\n", "UnprovenOriginContract_Kd it")]
    [InlineData("tw-res", "func h(f: (ref/i32 during a) -> ref/i32 during a, n: i32, a: ref/i32) -> i32 => 0\nfunc h(f: (ref/i32 during a) -> ref/i32 during static, n: i64, a: ref/i32) -> i32 => 1\nfunc k(a: ref/i32) -> i32\n    let c = func [] (z: ref/i32 during a) -> ref/i32 during a => z\n    return h(c@move, 1, a)\n", "AmbiguousBinding_Kd h(c@move, 1, a)")]
    [InlineData("tw-osel2", HOsel2 + "func k(a: ref/i32, b: ref/i32) -> i32\n" + LetCOsel2 + "    return h(c@move, a, b, v)\n", "UnprovenOriginContract_Kd c@move")]
    [InlineData("tw-osel2-ok", HOsel2 + "func k(a: ref/i32, b: ref/i32) -> i32\n    origin a outlives b\n" + LetCOsel2 + "    return h(c@move, a, b, v)\n", "")]
    [InlineData("tw-joinsel1", HOsel2 + "func k(a: ref/i32, b: ref/i32, ready: bool) -> i32\n" + LetCOsel2 + "    return h(if ready => c@move else => $abort(\"x\"), a, b, v)\n", "UnprovenOriginContract_Kd if ready => c@move else => $abort(\"x\")")]
    [InlineData("tw-mixsel", "func make<T>(v: ref/i32 during x, action: (ref/i32 during x) -> T, n: i32) -> i32 => 0\nfunc make(v: ref/i32 during x, action: (ref/i32 during x) -> ref/i32 during static, n: i64) -> i32 => 1\nfunc run()\n    let n: i32 = 6\n    let c = func (k: ref/i32) => k\n    let r = make(n@ref, c, 1)\n", "AmbiguousBinding_Kd make(n@ref, c, 1)")]
    [InlineData("frsel", HPre + HStatic + Gs + KCl + "    return h(gs, 1, b)\n", "AmbiguousBinding_Kd h(gs, 1, b)")]
    [InlineData("frselctl1n", HPre + Gs + KCl + "    return h(gs, 1, b)\n", "UnprovenOriginContract_Kd gs")]
    [InlineData("t4q", "func h3(x: ref/i32 during static) -> i32 => 5\nfunc host(s: ref/i32) -> i32\n    func run(q: ref/i32, f: (ref/i32 during q) -> i32) -> i32 => 0\n    return run(s, h3)\n", "UnprovenOriginContract_Kd h3")]
    [InlineData("kdd_bad", PlainK + DirectKd + NestedHost + "    return kdd(s, h3)\n", "UnprovenOriginContract_Kd h3")]
    [InlineData("kt_bad", PlainK + TupleK + NestedHost + "    return kt(s, (h3, 1))\n", "UnprovenOriginContract_Kd h3")]
    [InlineData("xd_ok", PlainK + OptionK + NestedHost + "    return ko(s, .Some(h4))\n", "")]
    [InlineData("xd_bad", PlainK + OptionK + NestedHost + "    return ko(s, .Some(h3))\n", "UnprovenOriginContract_Kd h3")]
    [InlineData("kd_ok", PlainK + OptionKd + NestedHost + "    return kd(s, .Some(h4))\n", "")]
    [InlineData("kd_bad", PlainK + OptionKd + NestedHost + "    return kd(s, .Some(h3))\n", "UnprovenOriginContract_Kd h3")]
    [InlineData("ks3", PlainK + StaticOptionK + NestedHost + "    return ks(.Some(h3))\n", "")]
    [InlineData("ks4", PlainK + StaticOptionK + NestedHost + "    return ks(.Some(h4))\n", "")]
    [InlineData("xcl_ok", PlainK + OptionK + NestedHost + "    let c = func (x: ref/i32) -> i32 => 5\n    return ko(s, .Some(c@move))\n", "")]
    [InlineData("xcl_bad", PlainK + OptionK + NestedHost + "    let c = func (x: ref/i32 during static) -> i32 => 5\n    return ko(s, .Some(c@move))\n", "UnprovenOriginContract_Kd c@move")]
    [InlineData("u2 [T2]", Pick + UseStaticResult + "    return use(pick)\n", "UnprovenOriginContract_Kd pick")]
    [InlineData("u2g [T2]", "func identity<T>(v: T) -> T => v@move\n" + UseStaticResult + "    return use(identity)\n", "UnprovenOriginContract_Kd identity")]
    [InlineData("d-selI", SelW + SelA + SelK, "ComparisonLoanConflict_Kd z = 2")]
    [InlineData("d-selR", "func h(f: (ref/i32 during a) -> i32, a: ref/i32, b: ref/i32, w: ref/i32, n: i32) -> ref/i32 during a => a\nfunc h<T>(f: (ref/i32 during b) -> i32, a: ref/i32, b: ref/i32, w: ref/i32, n: T) -> ref/i32 during w => w\n" + SelK, "")]
    [InlineData("e-owu", "func run(f: () -> ref/i32 during static) -> i32 => 0\nfunc run<F>(f: F) -> i32 => 1\nfunc t(x: ref/i32 during static) -> i32\n    var s = x\n    let c = func [s] () => s\n    return run(c@move)\n", "AmbiguousBinding_Kd run(c@move)")] // an erasure beside an Exact match (SPEC 10.4), whatever is assigned later (10.1); O-406 (a)'s limit until PLAN G2331
    [InlineData("e-owv", RunPair + "func k(p: ref/i32, q: ref/i32) -> i32\n    origin q outlives p\n    let c = func [] (x: ref/i32 during p) -> i32 => x@follow\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("c-nfnv", "func two(p: ref/i32, f: (() -> ref/i32 during p) -> i32) -> i32 => 0\nfunc k(p: ref/i32, q: ref/i32) -> i32\n    origin p outlives q\n    let c = func [] (g: () -> ref/i32 during q) -> i32 => 0\n    return two(p, c@move)\n", "")]
    [InlineData("c-nrefv2", "func use(p: ref/i32, f: (ref/(ref/i32 during p)) -> i32) -> i32 => 0\nfunc k(p: ref/i32, q: ref/i32) -> i32\n    origin p outlives q\n    origin q outlives p\n    let c = func [] (x: ref/(ref/i32 during q)) -> i32 => 0\n    return use(p, c@move)\n", "")]
    [InlineData("f-cap", "func keep(q: ref/i32, f: (ref/i32 during q) -> i32) -> (ref/i32 during q) -> i32 => f@move\n" + OwnK + "    let c = func [r] (x: ref/i32 during p) -> i32 => r@follow\n    let h = keep(q, c@move)\n    a = 2\n    return h(q)\n", "UnprovenOriginContract_Kd c@move; UnsatisfiedConstraint_Kd c@move")]
    [InlineData("e-owr", RunPair + OwnK + "    let c = func [r] (x: ref/i32 during p) -> i32 => r@follow\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("e-owr0", RunPair + OwnK + "    let c = func [r] (x: ref/i32 during q) -> i32 => r@follow\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("e-owra", RunPair + "func k(p: ref/i32, q: ref/i32) -> i32\n    var a: i32 = 1\n    let c = func [a@ref] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("e-owr0-lone", RunOne + OwnK + "    let c = func [r] (x: ref/i32 during q) -> i32 => r@follow\n    return run(q, c@move)\n", "UnsatisfiedConstraint_Kd c@move")]
    [InlineData("e-owri", OwnK + "    let c = func [r] (x: ref/i32 during q) -> i32 => r@follow\n    let g: (ref/i32 during q) -> i32 = c@move\n    return 0\n", "UnsatisfiedConstraint_Kd c@move")]
    [InlineData("e-owp", RunPair + OwnS + "    let c = func [s] (x: ref/i32 during p) -> i32 => s@follow\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("e-owpl", RunOne + OwnS + "    let c = func [s] (x: ref/i32 during q) -> i32 => s@follow\n    return run(q, c@move)\n", "UnprovenConstraint_Kd c@move")]
    [InlineData("e-ows", RunPair + OwnStatic + "    let c = func [s] (x: ref/i32 during p) -> i32 => s@follow\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")] // t_b5/t_b6's Closure form (shape from the 11-07 board, sources lost)
    [InlineData("e-owsl", RunOne + OwnStatic + "    let c = func [s] (x: ref/i32 during q) -> i32 => s@follow\n    return run(q, c@move)\n", "")]
    [InlineData("e-owsly", RunOne + OwnStatic + "    let x = s\n    let y: ref/i32 during x = x\n    let c = func [y] (v: ref/i32 during q) -> i32 => y@follow\n    let g: (ref/i32 during q) -> i32 = c@move\n    return g(q)\n", "")]
    [InlineData("e-owply", RunOne + OwnStatic + "    let x = p\n    let y: ref/i32 during x = x\n    let c = func [y] (v: ref/i32 during q) -> i32 => y@follow\n    let g: (ref/i32 during q) -> i32 = c@move\n    return g(q)\n", "UnprovenConstraint_Kd c@move")]
    [InlineData("e-owsig", RunOne + OwnStatic + "    let x = s\n    let c = func [] (v: ref/(ref/i32 during x)) -> i32 => 0\n    let g: (ref/(ref/i32 during static)) -> i32 = c@move\n    return 0\n", "")]
    [InlineData("e-owsinx", RunOne + OwnStatic + "    let x = s\n    let c = func [x] () -> i32\n        let d = func [x] () -> i32 => x@follow\n        let g: () -> i32 = d@move\n        return g()\n    return c()\n", "")]
    [InlineData("e-owsin", RunOne + OwnStatic + "    let x = s\n    let c = func [] (v: ref/i32 during x) -> i32\n        let d = func [v] () -> i32 => v@follow\n        let g: () -> i32 = d@move\n        return g()\n    return c(x)\n", "")] // PLAN G2514 (the owner's O-948 (3); R7-M500): x's region is a fixed Origin equal to `static`, so v's Type is Owned in the nested body (SPEC 15.6.5), Q13: invalid before
    [InlineData("a_nf_lift_clo", "func f(p: ref/i32) -> ref/i32 during p\n    let r = p\n    let lift = func (v: ref/i32 during r) -> ref/i32 during p => v\n    return lift(r)\n", "")] // PLAN G2514 (the owner's O-948 (3); R7-M500): r's region is a fixed Origin equal to p in the nested body (SPEC 15.6.5), Q13: invalid before
    [InlineData("a_nf_lift", "func f(p: ref/i32) -> ref/i32 during p\n    let r = p\n    func lift(v: ref/i32 during r) -> ref/i32 during p => v\n    return lift(r)\n", "")] // PLAN G2514 (the owner's O-948 (3); R7-M500): r's region is a fixed Origin equal to p in the nested body (SPEC 15.6.5), Q13: invalid before
    [InlineData("a_nf_lift_blk", "func f(p: ref/i32) -> ref/i32 during p\n    let r = p\n    func lift(v: ref/i32 during r) -> ref/i32 during p\n        return v\n    return lift(r)\n", "")] // PLAN G2514 (the owner's O-948 (3); R7-M500): r's region is a fixed Origin equal to p in the nested body (SPEC 15.6.5), Q13: invalid before
    [InlineData("e-owe", RunPair + "func k(p: ref/i32, q: ref/i32) -> i32\n    let c = func [] (x: ref/i32 during p) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")] // t_b5/t_b6's Closure form (shape from the 11-07 board, sources lost)
    [InlineData("s2_runpair", "func h3(x: ref/i32 during static) -> i32 => 5\nfunc h4(x: ref/i32) -> i32 => 5\nfunc h5(x: ref/i32) -> i32 => 6\nfunc run(q: ref/i32, f: (ref/i32 during q) -> i32) -> i32 => 0\nfunc run<F>(q: ref/i32, f: F) -> i32 => 1\nfunc host(s: ref/i32, ready: bool) -> i32\n    return run(s, h3)\n", "AmbiguousBinding_Kd run(s, h3)")] // e-owe's Function Item form (t_b5); dev accepted it
    [InlineData("s2_runpair_ok", "func h3(x: ref/i32 during static) -> i32 => 5\nfunc h4(x: ref/i32) -> i32 => 5\nfunc h5(x: ref/i32) -> i32 => 6\nfunc run(q: ref/i32, f: (ref/i32 during q) -> i32) -> i32 => 0\nfunc run<F>(q: ref/i32, f: F) -> i32 => 1\nfunc host(s: ref/i32, ready: bool) -> i32\n    return run(s, h4)\n", "AmbiguousBinding_Kd run(s, h4)")] // the fitting Item: incomparable too
    [InlineData("e-rcv", RunPair + RcvK + RcvP + "    return run(q, c@move)\n", "")]
    [InlineData("e-rcv0", RunPair + RcvK + RcvQ + "    return run(q, c@move)\n", "")]
    [InlineData("e-rcvg", RunF + RcvK + RcvP + "    return run(q, c@move)\n", "")]
    [InlineData("e-rcvl", RunOne + RcvK + RcvQ + "    return run(q, c@move)\n", "NoApplicableOverload_Kd run(q, c@move)")]
    [InlineData("e-rcvi", RcvK + RcvQ + "    let g: (ref/i32 during q) -> i32 = c@move\n    return 0\n", "TypeMismatch_Kd c@move")]
    [InlineData("e-rcvsh", RunPair + RcvK + "    let c = func [n] (x: ref/i32 during p) -> i32 => n\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("e-rcvsh0", RunPair + RcvK + "    let c = func [n] (x: ref/i32 during q) -> i32 => n\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    // The owner's O-1242 (A) (Q-1638; SPEC 10.1): the environment's verdict takes no part in applicability, so beside `run<F>` every row below whose Closure's structure and receiver
    // fit is ambiguous, whatever its environment holds, and alone the conversion's Constraint is the record at the argument. The verdict itself is as follows.
    // G379 (a) Revisions 4-5 (SPEC 7.7.4's second bullet, 10.2, 15.2.3, 15.6.5; the owner's O-406 (a) and O-411 (a)): the
    // erasure row's environment verdict is one fact, Owned over every part at any depth, each leaf judged by 15.6.5 at the call, with the
    // result's independence of the receiver. A Closure over a borrow of a body local, at any depth and in either order (through a captured
    // Closure, n-*, n3-*; a Tuple, t-*; a struct's Type or Origin argument, s2-*, g2-*, d1-q, d2-*; an enum payload or Case argument, o-*,
    // e2-*, ge-*; a nested Type argument, st-*; an Array element, a-*; a stored projection, pj-*; a `var` region bounded by such a borrow,
    // v-owr-*, reg1-q) and a raw storage Type the engine refutes (fb-q) are
    // Refuted. A result whose raw layer states no Origin retains nothing (S1-h12, S2-h2/h3), so it keeps no receiver and the
    // erasure row applies (e-dep-*, which rule A kept from it): alone it is selected (e-dep-lone, e-dep-nl), and beside `run<F>` the call
    // is ambiguous, an erasure and an Exact match being incomparable (e-dep-q, e-dep-p, e-dep-n, as sarc2-*; valid while rule A held,
    // invalid from B1a). A Closure whose result borrows what its environment owns (`func [values@move] () => values@ref`) depends on
    // the call receiver (SPEC 15.8.2's "Borrow of environment-owned data"), so its erasure row is Refuted at applicability (SPEC 7.7.4,
    // ReceiverIndependence): alone no candidate applies (dpe-lone, I), and beside `run<F>`, whose F binds the Closure's own Type (SPEC
    // 10.8, an Exact match), `run<F>` is selected (dpe-q, V; without the Refuted verdict it would be ambiguous, as e-dep-q is). Both hold
    // on A2 and from B1a alike (RC-F46): that is the Closure's structure, no Origin. Refuted wins over a part decided only once the body is bound
    // (finref-q, x2-fr). A `var` region with no refuting bound recorded before the call is decided once the body is bound, for the selected
    // conversion alone (v-nolate-lone; e-owul, valid by the region's candidate `static`, PLAN G2331, the owner's O-481 (b)); beside `run<F>` it is
    // ambiguous at once (v-late-q, v-nolate-q, fin1-q; the located limit of O-406 (a) before). Parameters alone stay Unknown, so ambiguous (n-ps-q, t-ss-q, sym-g; cs-*-q, fv-*-q, where
    // the captured callable's signature alone names the local's borrow, which the environment does not hold: the owner's O-1202 (A), DECISIONS
    // R7-M595; valid before); an inherited Type argument is no part (inh-*); a relation a
    // premise decides is its own record (pj-rp-q; e-dep-ok-lone and e-dep-ok-q, which equalled e-dep-lone and e-dep-q once their raw
    // results stated no Origin, went with raw C C1b-2b, S1-h44); an annotated `let` was accepted already (l-owr-*). A pair layer is judged
    // once over every admitted case (SPEC 8.15.2, the owner's O-417 (a); SymbolicCapability): a case borrowing a body local or an owner
    // parameter's own slot refutes it (sa-*, sax-*, sau2-*); every case Owned proves it (sarc2-*, sao2-*: ambiguous beside `run<F>`, an
    // erasure and an Exact match being incomparable; their lone forms accepted); a borrow case of the caller's Origin stays Unknown
    // (sam-*). Explicit: fb-init's record kind (SPEC's
    // UnsatisfiedConstraint_Kd; the record's kind does not yet read the engine's own Refuted: G1032, its open issue).
    [InlineData("e-dep-lone", "func run(q: ref/i32, f: (ref/i32 during q) -> raw/u8) -> i32 => 0\nfunc k(p: ref/i32, q: ref/i32, address: usize) -> i32\n    let c = func [address] (x: ref/i32 during q) -> raw/u8 => address@raw/u8\n    return run(q, c@move)\n", "")] // V from B1a (S1-h12, S2-h2/h3)
    [InlineData("e-dep-n", "func conv(a: usize) -> raw/u8 => a@raw/u8\nfunc run(q: ref/i32, f: (ref/i32 during q) -> raw/u8) -> i32 => 0\nfunc run<F>(q: ref/i32, f: F) -> i32 => 1\nfunc k(p: ref/i32, q: ref/i32, address: usize) -> i32\n    let c = func [address] (x: ref/i32 during q) -> raw/u8 => conv(address)\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")] // I from B1a (S1-h12, S2-h2/h3)
    [InlineData("e-dep-nl", "func conv(a: usize) -> raw/u8 => a@raw/u8\nfunc run(q: ref/i32, f: (ref/i32 during q) -> raw/u8) -> i32 => 0\nfunc k(p: ref/i32, q: ref/i32, address: usize) -> i32\n    let c = func [address] (x: ref/i32 during q) -> raw/u8 => conv(address)\n    return run(q, c@move)\n", "")] // V from B1a (S1-h12, S2-h2/h3)
    [InlineData("e-dep-p", "func run(q: ref/i32, f: (ref/i32 during q) -> raw/u8) -> i32 => 0\nfunc run<F>(q: ref/i32, f: F) -> i32 => 1\nfunc k(p: ref/i32, q: ref/i32, address: usize) -> i32\n    let c = func [address] (x: ref/i32 during p) -> raw/u8 => address@raw/u8\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")] // I from B1a (S1-h12, S2-h2/h3)
    [InlineData("e-dep-q", "func run(q: ref/i32, f: (ref/i32 during q) -> raw/u8) -> i32 => 0\nfunc run<F>(q: ref/i32, f: F) -> i32 => 1\nfunc k(p: ref/i32, q: ref/i32, address: usize) -> i32\n    let c = func [address] (x: ref/i32 during q) -> raw/u8 => address@raw/u8\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")] // I from B1a (S1-h12, S2-h2/h3)
    [InlineData("dpe-lone", "func run(f: () -> ref/Array<i32>) -> i32 => 0\nfunc k() -> i32\n    let values: Array<i32> = [11, 22]\n    let c = func [values@move] () => values@ref\n    return run(c@move)\n", "NoApplicableOverload_Kd run(c@move)")] // I (SPEC 15.8.2, 7.7.4, 10.1 step 5)
    [InlineData("dpe-q", "func run(f: () -> ref/Array<i32>) -> i32 => 0\nfunc run<F>(f: F) -> i32 => 1\nfunc k() -> i32\n    let values: Array<i32> = [11, 22]\n    let c = func [values@move] () => values@ref\n    return run(c@move)\n", "")] // V (SPEC 15.8.2, 7.7.4, 10.8)
    [InlineData("e-owul", "func run(f: () -> ref/i32 during static) -> i32 => 0\nfunc t(x: ref/i32 during static) -> i32\n    var s = x\n    let c = func [s] () => s\n    return run(c@move)\n", "")]
    [InlineData("inh-t", RunPair + "func k<T>(p: ref/i32, q: ref/i32, v: T) -> i32\n    let c = func [] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("inh-tl", RunOne + "func k<T>(p: ref/i32, q: ref/i32, v: T) -> i32\n    let c = func [] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "")]
    [InlineData("inh-to", RunPair + "func k<T>(p: ref/i32, q: ref/i32, v: T) -> i32\n    T is Owned\n    let c = func [] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("inh-tol", RunOne + "func k<T>(p: ref/i32, q: ref/i32, v: T) -> i32\n    T is Owned\n    let c = func [] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "")]
    [InlineData("l-owr-lone", RunOne + "func k(p: ref/i32, q: ref/i32) -> i32\n    var a: i32 = 1\n    let r: ref/i32 = a@ref\n    let c = func [r] (x: ref/i32 during q) -> i32 => r@follow\n    return run(q, c@move)\n", "UnsatisfiedConstraint_Kd c@move")]
    [InlineData("l-owr-q", RunPair + "func k(p: ref/i32, q: ref/i32) -> i32\n    var a: i32 = 1\n    let r: ref/i32 = a@ref\n    let c = func [r] (x: ref/i32 during q) -> i32 => r@follow\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("n-pr-lone", RunOne + OwnK + "    let inner = func [p, r] () -> i32 => 0\n    let c = func [inner@move] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "UnsatisfiedConstraint_Kd c@move")]
    [InlineData("n-pr-p", RunPair + OwnK + "    let inner = func [p, r] () -> i32 => 0\n    let c = func [inner@move] (x: ref/i32 during p) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("n-pr-q", RunPair + OwnK + "    let inner = func [p, r] () -> i32 => 0\n    let c = func [inner@move] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("n-ps-q", RunPair + "func k(p: ref/i32, q: ref/i32, s: ref/i32) -> i32\n    let inner = func [p, s] () -> i32 => 0\n    let c = func [inner@move] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("n-rp-p", RunPair + OwnK + "    let inner = func [r, p] () -> i32 => 0\n    let c = func [inner@move] (x: ref/i32 during p) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("n-rp-q", RunPair + OwnK + "    let inner = func [r, p] () -> i32 => 0\n    let c = func [inner@move] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("n3-pr-lone", RunOne + OwnK + "    let inner = func [p, r] () -> i32 => 0\n    let mid = func [inner@move] () -> i32 => 0\n    let c = func [mid@move] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "UnsatisfiedConstraint_Kd c@move")]
    [InlineData("n3-pr-q", RunPair + OwnK + "    let inner = func [p, r] () -> i32 => 0\n    let mid = func [inner@move] () -> i32 => 0\n    let c = func [mid@move] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("n3-rp-q", RunPair + OwnK + "    let inner = func [r, p] () -> i32 => 0\n    let mid = func [inner@move] () -> i32 => 0\n    let c = func [mid@move] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("t-ap-lone", RunOne + "func k(p: ref/i32, q: ref/i32) -> i32\n    var a: i32 = 1\n    let t = (a@ref, p)\n    let c = func [t] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "UnsatisfiedConstraint_Kd c@move")]
    [InlineData("t-ap-q", RunPair + "func k(p: ref/i32, q: ref/i32) -> i32\n    var a: i32 = 1\n    let t = (a@ref, p)\n    let c = func [t] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("t-pa-lone", RunOne + "func k(p: ref/i32, q: ref/i32) -> i32\n    var a: i32 = 1\n    let t = (p, a@ref)\n    let c = func [t] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "UnsatisfiedConstraint_Kd c@move")]
    [InlineData("t-pa-p", RunPair + "func k(p: ref/i32, q: ref/i32) -> i32\n    var a: i32 = 1\n    let t = (p, a@ref)\n    let c = func [t] (x: ref/i32 during p) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("t-pa-q", RunPair + "func k(p: ref/i32, q: ref/i32) -> i32\n    var a: i32 = 1\n    let t = (p, a@ref)\n    let c = func [t] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("t-ss-q", RunPair + "func k(p: ref/i32, q: ref/i32, s: ref/i32) -> i32\n    let t = (p, s)\n    let c = func [t] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("v-late-q", RunPair + "func k(p: ref/i32, q: ref/i32) -> i32\n    var a: i32 = 1\n    var r = p\n    let c = func [r] (x: ref/i32 during q) -> i32 => 0\n    let n = run(q, c@move)\n    r = a@ref\n    return n\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("v-nolate-lone", RunOne + "func k(p: ref/i32, q: ref/i32) -> i32\n    var a: i32 = 1\n    var r = p\n    let c = func [r] (x: ref/i32 during q) -> i32 => 0\n    let n = run(q, c@move)\n    return n\n", "UnprovenConstraint_Kd c@move")]
    [InlineData("v-nolate-q", RunPair + "func k(p: ref/i32, q: ref/i32) -> i32\n    var a: i32 = 1\n    var r = p\n    let c = func [r] (x: ref/i32 during q) -> i32 => 0\n    let n = run(q, c@move)\n    return n\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("v-owr-lone", RunOne + "func k(p: ref/i32, q: ref/i32) -> i32\n    var a: i32 = 1\n    var r = a@ref\n    let c = func [r] (x: ref/i32 during q) -> i32 => r@follow\n    return run(q, c@move)\n", "UnsatisfiedConstraint_Kd c@move")]
    [InlineData("v-owr-p", RunPair + "func k(p: ref/i32, q: ref/i32) -> i32\n    var a: i32 = 1\n    var r = a@ref\n    let c = func [r] (x: ref/i32 during p) -> i32 => r@follow\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("v-owr-q", RunPair + "func k(p: ref/i32, q: ref/i32) -> i32\n    var a: i32 = 1\n    var r = a@ref\n    let c = func [r] (x: ref/i32 during q) -> i32 => r@follow\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("o-pr-q", RunPair + OwnK + "    let t = Option.Some((p, r))\n    let c = func [t] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("o-rp-q", RunPair + OwnK + "    let t = Option.Some((r, p))\n    let c = func [t] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("fb-init [G1032]", "func k(q: ref/i32, storage: uniq/[8 of u8]) -> i32\n    let buffer = Text.fixed(storage)\n    let c = func [buffer@move] (x: ref/i32 during q) -> i32 => 0\n    let g: (ref/i32 during q) -> i32 = c@move\n    return 0\n", "UnsatisfiedConstraint_Kd c@move", Explicit = true)] // until G1032 (the record's kind reads the engine's own Refuted)
    [InlineData("fb-lone", RunOne + "func k(q: ref/i32, storage: uniq/[8 of u8]) -> i32\n    let buffer = Text.fixed(storage)\n    let c = func [buffer@move] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "UnprovenConstraint_Kd c@move")]
    [InlineData("fb-q", RunPair + "func k(q: ref/i32, storage: uniq/[8 of u8]) -> i32\n    let buffer = Text.fixed(storage)\n    let c = func [buffer@move] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("g2-pr-lonem", "struct Pair<T, U>\n    public let x: T\n    public let y: U\n    public init(x: T, y: U)\n        self.x = x@move\n        self.y = y@move\nfunc run(q: ref/i32, f: (ref/i32 during q) -> i32) -> i32 => 0\nfunc k(p: ref/i32, q: ref/i32) -> i32\n    var a: i32 = 1\n    let r = a@ref\n    let t = Pair.init(p, r)\n    let c = func [t@move] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "UnsatisfiedConstraint_Kd c@move")]
    [InlineData("g2-pr-qm", "struct Pair<T, U>\n    public let x: T\n    public let y: U\n    public init(x: T, y: U)\n        self.x = x@move\n        self.y = y@move\nfunc run(q: ref/i32, f: (ref/i32 during q) -> i32) -> i32 => 0\nfunc run<F>(q: ref/i32, f: F) -> i32 => 1\nfunc k(p: ref/i32, q: ref/i32) -> i32\n    var a: i32 = 1\n    let r = a@ref\n    let t = Pair.init(p, r)\n    let c = func [t@move] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("g2-rp-qm", "struct Pair<T, U>\n    public let x: T\n    public let y: U\n    public init(x: T, y: U)\n        self.x = x@move\n        self.y = y@move\nfunc run(q: ref/i32, f: (ref/i32 during q) -> i32) -> i32 => 0\nfunc run<F>(q: ref/i32, f: F) -> i32 => 1\nfunc k(p: ref/i32, q: ref/i32) -> i32\n    var a: i32 = 1\n    let r = a@ref\n    let t = Pair.init(r, p)\n    let c = func [t@move] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("o-pr-lone", RunOne + OwnK + "    let t = Option.Some((p, r))\n    let c = func [t] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "UnsatisfiedConstraint_Kd c@move")]
    [InlineData("o-pr-p", RunPair + OwnK + "    let t = Option.Some((p, r))\n    let c = func [t] (x: ref/i32 during p) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("s2-pr-lonem", "struct Two {u, w}\n    public let x: ref/i32 during u\n    public let y: ref/i32 during w\n    public init(x: ref/i32 during u, y: ref/i32 during w)\n        self.x = x\n        self.y = y\nfunc run(q: ref/i32, f: (ref/i32 during q) -> i32) -> i32 => 0\nfunc k(p: ref/i32, q: ref/i32) -> i32\n    var a: i32 = 1\n    let r = a@ref\n    let t = Two.init(p, r)\n    let c = func [t@move] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "UnsatisfiedConstraint_Kd c@move")]
    [InlineData("s2-pr-pm", "struct Two {u, w}\n    public let x: ref/i32 during u\n    public let y: ref/i32 during w\n    public init(x: ref/i32 during u, y: ref/i32 during w)\n        self.x = x\n        self.y = y\nfunc run(q: ref/i32, f: (ref/i32 during q) -> i32) -> i32 => 0\nfunc run<F>(q: ref/i32, f: F) -> i32 => 1\nfunc k(p: ref/i32, q: ref/i32) -> i32\n    var a: i32 = 1\n    let r = a@ref\n    let t = Two.init(p, r)\n    let c = func [t@move] (x: ref/i32 during p) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("s2-pr-qm", "struct Two {u, w}\n    public let x: ref/i32 during u\n    public let y: ref/i32 during w\n    public init(x: ref/i32 during u, y: ref/i32 during w)\n        self.x = x\n        self.y = y\nfunc run(q: ref/i32, f: (ref/i32 during q) -> i32) -> i32 => 0\nfunc run<F>(q: ref/i32, f: F) -> i32 => 1\nfunc k(p: ref/i32, q: ref/i32) -> i32\n    var a: i32 = 1\n    let r = a@ref\n    let t = Two.init(p, r)\n    let c = func [t@move] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("s2-rp-qm", "struct Two {u, w}\n    public let x: ref/i32 during u\n    public let y: ref/i32 during w\n    public init(x: ref/i32 during u, y: ref/i32 during w)\n        self.x = x\n        self.y = y\nfunc run(q: ref/i32, f: (ref/i32 during q) -> i32) -> i32 => 0\nfunc run<F>(q: ref/i32, f: F) -> i32 => 1\nfunc k(p: ref/i32, q: ref/i32) -> i32\n    var a: i32 = 1\n    let r = a@ref\n    let t = Two.init(r, p)\n    let c = func [t@move] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("a-pr-lone", RunOne + OwnK + "    let t = [(p, r)]\n    let c = func [t@move] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "UnsatisfiedConstraint_Kd c@move")]
    [InlineData("a-pr-p", RunPair + OwnK + "    let t = [(p, r)]\n    let c = func [t@move] (x: ref/i32 during p) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("a-pr-q", RunPair + OwnK + "    let t = [(p, r)]\n    let c = func [t@move] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("a-rp-p", RunPair + OwnK + "    let t = [(r, p)]\n    let c = func [t@move] (x: ref/i32 during p) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("a-rp-q", RunPair + OwnK + "    let t = [(r, p)]\n    let c = func [t@move] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("cs-pr-lone", RunOne + OwnK + "    let t = func [] (y: ref/i32 during r) -> i32 => 0\n    let c = func [p, t@move] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "UnprovenConstraint_Kd c@move")]
    [InlineData("cs-pr-q", RunPair + OwnK + "    let t = func [] (y: ref/i32 during r) -> i32 => 0\n    let c = func [p, t@move] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("cs-rp-q", RunPair + OwnK + "    let t = func [] (y: ref/i32 during r) -> i32 => 0\n    let c = func [t@move, p] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("e2-pr-lone", "enum E2 {u, w}\n    A(ref/i32 during u, ref/i32 during w)\n    B\nfunc run(q: ref/i32, f: (ref/i32 during q) -> i32) -> i32 => 0\nfunc k(p: ref/i32, q: ref/i32) -> i32\n    var a: i32 = 1\n    let r = a@ref\n    let t = E2.A(p, r)\n    let c = func [t@move] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "UnsatisfiedConstraint_Kd c@move")]
    [InlineData("e2-pr-p", "enum E2 {u, w}\n    A(ref/i32 during u, ref/i32 during w)\n    B\nfunc run(q: ref/i32, f: (ref/i32 during q) -> i32) -> i32 => 0\nfunc run<F>(q: ref/i32, f: F) -> i32 => 1\nfunc k(p: ref/i32, q: ref/i32) -> i32\n    var a: i32 = 1\n    let r = a@ref\n    let t = E2.A(p, r)\n    let c = func [t@move] (x: ref/i32 during p) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("e2-pr-q", "enum E2 {u, w}\n    A(ref/i32 during u, ref/i32 during w)\n    B\nfunc run(q: ref/i32, f: (ref/i32 during q) -> i32) -> i32 => 0\nfunc run<F>(q: ref/i32, f: F) -> i32 => 1\nfunc k(p: ref/i32, q: ref/i32) -> i32\n    var a: i32 = 1\n    let r = a@ref\n    let t = E2.A(p, r)\n    let c = func [t@move] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("e2-rp-p", "enum E2 {u, w}\n    A(ref/i32 during u, ref/i32 during w)\n    B\nfunc run(q: ref/i32, f: (ref/i32 during q) -> i32) -> i32 => 0\nfunc run<F>(q: ref/i32, f: F) -> i32 => 1\nfunc k(p: ref/i32, q: ref/i32) -> i32\n    var a: i32 = 1\n    let r = a@ref\n    let t = E2.A(r, p)\n    let c = func [t@move] (x: ref/i32 during p) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("e2-rp-q", "enum E2 {u, w}\n    A(ref/i32 during u, ref/i32 during w)\n    B\nfunc run(q: ref/i32, f: (ref/i32 during q) -> i32) -> i32 => 0\nfunc run<F>(q: ref/i32, f: F) -> i32 => 1\nfunc k(p: ref/i32, q: ref/i32) -> i32\n    var a: i32 = 1\n    let r = a@ref\n    let t = E2.A(r, p)\n    let c = func [t@move] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("fv-pr-q", RunPair + OwnK + "    let g: (ref/i32 during r) -> i32 = func [] (y: ref/i32 during r) -> i32 => 0\n    let t = g@move\n    let c = func [p, t@move] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("fv-rp-q", RunPair + OwnK + "    let g: (ref/i32 during r) -> i32 = func [] (y: ref/i32 during r) -> i32 => 0\n    let t = g@move\n    let c = func [t@move, p] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("g2-pr-pm", "struct Pair<T, U>\n    public let x: T\n    public let y: U\n    public init(x: T, y: U)\n        self.x = x@move\n        self.y = y@move\nfunc run(q: ref/i32, f: (ref/i32 during q) -> i32) -> i32 => 0\nfunc run<F>(q: ref/i32, f: F) -> i32 => 1\nfunc k(p: ref/i32, q: ref/i32) -> i32\n    var a: i32 = 1\n    let r = a@ref\n    let t = Pair.init(p, r)\n    let c = func [t@move] (x: ref/i32 during p) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("g2-rp-pm", "struct Pair<T, U>\n    public let x: T\n    public let y: U\n    public init(x: T, y: U)\n        self.x = x@move\n        self.y = y@move\nfunc run(q: ref/i32, f: (ref/i32 during q) -> i32) -> i32 => 0\nfunc run<F>(q: ref/i32, f: F) -> i32 => 1\nfunc k(p: ref/i32, q: ref/i32) -> i32\n    var a: i32 = 1\n    let r = a@ref\n    let t = Pair.init(r, p)\n    let c = func [t@move] (x: ref/i32 during p) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("ge-pr-lone", "enum G2<T, U>\n    A(T, U)\n    B\nfunc run(q: ref/i32, f: (ref/i32 during q) -> i32) -> i32 => 0\nfunc k(p: ref/i32, q: ref/i32) -> i32\n    var a: i32 = 1\n    let r = a@ref\n    let t = G2.A(p, r)\n    let c = func [t@move] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "UnsatisfiedConstraint_Kd c@move")]
    [InlineData("ge-pr-p", "enum G2<T, U>\n    A(T, U)\n    B\nfunc run(q: ref/i32, f: (ref/i32 during q) -> i32) -> i32 => 0\nfunc run<F>(q: ref/i32, f: F) -> i32 => 1\nfunc k(p: ref/i32, q: ref/i32) -> i32\n    var a: i32 = 1\n    let r = a@ref\n    let t = G2.A(p, r)\n    let c = func [t@move] (x: ref/i32 during p) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("ge-pr-q", "enum G2<T, U>\n    A(T, U)\n    B\nfunc run(q: ref/i32, f: (ref/i32 during q) -> i32) -> i32 => 0\nfunc run<F>(q: ref/i32, f: F) -> i32 => 1\nfunc k(p: ref/i32, q: ref/i32) -> i32\n    var a: i32 = 1\n    let r = a@ref\n    let t = G2.A(p, r)\n    let c = func [t@move] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("ge-rp-p", "enum G2<T, U>\n    A(T, U)\n    B\nfunc run(q: ref/i32, f: (ref/i32 during q) -> i32) -> i32 => 0\nfunc run<F>(q: ref/i32, f: F) -> i32 => 1\nfunc k(p: ref/i32, q: ref/i32) -> i32\n    var a: i32 = 1\n    let r = a@ref\n    let t = G2.A(r, p)\n    let c = func [t@move] (x: ref/i32 during p) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("ge-rp-q", "enum G2<T, U>\n    A(T, U)\n    B\nfunc run(q: ref/i32, f: (ref/i32 during q) -> i32) -> i32 => 0\nfunc run<F>(q: ref/i32, f: F) -> i32 => 1\nfunc k(p: ref/i32, q: ref/i32) -> i32\n    var a: i32 = 1\n    let r = a@ref\n    let t = G2.A(r, p)\n    let c = func [t@move] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("o-rp-p", RunPair + OwnK + "    let t = Option.Some((r, p))\n    let c = func [t] (x: ref/i32 during p) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("s2-rp-pm", "struct Two {u, w}\n    public let x: ref/i32 during u\n    public let y: ref/i32 during w\n    public init(x: ref/i32 during u, y: ref/i32 during w)\n        self.x = x\n        self.y = y\nfunc run(q: ref/i32, f: (ref/i32 during q) -> i32) -> i32 => 0\nfunc run<F>(q: ref/i32, f: F) -> i32 => 1\nfunc k(p: ref/i32, q: ref/i32) -> i32\n    var a: i32 = 1\n    let r = a@ref\n    let t = Two.init(r, p)\n    let c = func [t@move] (x: ref/i32 during p) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("st-pr-lone", "struct Pair<T, U>\n    public let x: T\n    public let y: U\n    public init(x: T, y: U)\n        self.x = x@move\n        self.y = y@move\nstruct Outer<T, U>\n    public let inner: Pair<T, U>\n    public init(inner: Pair<T, U>)\n        self.inner = inner@move\nfunc run(q: ref/i32, f: (ref/i32 during q) -> i32) -> i32 => 0\nfunc k(p: ref/i32, q: ref/i32) -> i32\n    var a: i32 = 1\n    let r = a@ref\n    let t = Outer.init(Pair.init(p, r))\n    let c = func [t@move] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "UnsatisfiedConstraint_Kd c@move")]
    [InlineData("st-pr-p", "struct Pair<T, U>\n    public let x: T\n    public let y: U\n    public init(x: T, y: U)\n        self.x = x@move\n        self.y = y@move\nstruct Outer<T, U>\n    public let inner: Pair<T, U>\n    public init(inner: Pair<T, U>)\n        self.inner = inner@move\nfunc run(q: ref/i32, f: (ref/i32 during q) -> i32) -> i32 => 0\nfunc run<F>(q: ref/i32, f: F) -> i32 => 1\nfunc k(p: ref/i32, q: ref/i32) -> i32\n    var a: i32 = 1\n    let r = a@ref\n    let t = Outer.init(Pair.init(p, r))\n    let c = func [t@move] (x: ref/i32 during p) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("st-pr-q", "struct Pair<T, U>\n    public let x: T\n    public let y: U\n    public init(x: T, y: U)\n        self.x = x@move\n        self.y = y@move\nstruct Outer<T, U>\n    public let inner: Pair<T, U>\n    public init(inner: Pair<T, U>)\n        self.inner = inner@move\nfunc run(q: ref/i32, f: (ref/i32 during q) -> i32) -> i32 => 0\nfunc run<F>(q: ref/i32, f: F) -> i32 => 1\nfunc k(p: ref/i32, q: ref/i32) -> i32\n    var a: i32 = 1\n    let r = a@ref\n    let t = Outer.init(Pair.init(p, r))\n    let c = func [t@move] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("st-rp-p", "struct Pair<T, U>\n    public let x: T\n    public let y: U\n    public init(x: T, y: U)\n        self.x = x@move\n        self.y = y@move\nstruct Outer<T, U>\n    public let inner: Pair<T, U>\n    public init(inner: Pair<T, U>)\n        self.inner = inner@move\nfunc run(q: ref/i32, f: (ref/i32 during q) -> i32) -> i32 => 0\nfunc run<F>(q: ref/i32, f: F) -> i32 => 1\nfunc k(p: ref/i32, q: ref/i32) -> i32\n    var a: i32 = 1\n    let r = a@ref\n    let t = Outer.init(Pair.init(r, p))\n    let c = func [t@move] (x: ref/i32 during p) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("st-rp-q", "struct Pair<T, U>\n    public let x: T\n    public let y: U\n    public init(x: T, y: U)\n        self.x = x@move\n        self.y = y@move\nstruct Outer<T, U>\n    public let inner: Pair<T, U>\n    public init(inner: Pair<T, U>)\n        self.inner = inner@move\nfunc run(q: ref/i32, f: (ref/i32 during q) -> i32) -> i32 => 0\nfunc run<F>(q: ref/i32, f: F) -> i32 => 1\nfunc k(p: ref/i32, q: ref/i32) -> i32\n    var a: i32 = 1\n    let r = a@ref\n    let t = Outer.init(Pair.init(r, p))\n    let c = func [t@move] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("pj-lone", "contract Box\n    associate Item\nstruct One<U>\n    Self is Box\n    associate Box.Item is U\n    public let u: U\n    public init(u: U)\n        self.u = u@move\nstruct Holder<T>\n    T is Box\n    public let x: T.Item\n    public let y: T\n    public init(x: T.Item, y: T)\n        self.x = x@move\n        self.y = y@move\nfunc run(q: ref/i32, f: (ref/i32 during q) -> i32) -> i32 => 0\nfunc k(p: ref/i32, q: ref/i32) -> i32\n    var a: i32 = 1\n    let r = a@ref\n    let t = Holder.init(r, One.init(r))\n    let c = func [t@move] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "UnsatisfiedConstraint_Kd c@move")]
    [InlineData("pj-p", "contract Box\n    associate Item\nstruct One<U>\n    Self is Box\n    associate Box.Item is U\n    public let u: U\n    public init(u: U)\n        self.u = u@move\nstruct Holder<T>\n    T is Box\n    public let x: T.Item\n    public let y: T\n    public init(x: T.Item, y: T)\n        self.x = x@move\n        self.y = y@move\nfunc run(q: ref/i32, f: (ref/i32 during q) -> i32) -> i32 => 0\nfunc run<F>(q: ref/i32, f: F) -> i32 => 1\nfunc k(p: ref/i32, q: ref/i32) -> i32\n    var a: i32 = 1\n    let r = a@ref\n    let t = Holder.init(r, One.init(r))\n    let c = func [t@move] (x: ref/i32 during p) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("pj-pr-q", "contract Box\n    associate Item\nstruct One<U>\n    Self is Box\n    associate Box.Item is U\n    public let u: U\n    public init(u: U)\n        self.u = u@move\nstruct Holder<T>\n    T is Box\n    public let x: T.Item\n    public let y: T\n    public init(x: T.Item, y: T)\n        self.x = x@move\n        self.y = y@move\nfunc run(q: ref/i32, f: (ref/i32 during q) -> i32) -> i32 => 0\nfunc run<F>(q: ref/i32, f: F) -> i32 => 1\nfunc k(p: ref/i32, q: ref/i32) -> i32\n    var a: i32 = 1\n    let r = a@ref\n    let t = Holder.init(p, One.init(r))\n    let c = func [t@move] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("pj-q", "contract Box\n    associate Item\nstruct One<U>\n    Self is Box\n    associate Box.Item is U\n    public let u: U\n    public init(u: U)\n        self.u = u@move\nstruct Holder<T>\n    T is Box\n    public let x: T.Item\n    public let y: T\n    public init(x: T.Item, y: T)\n        self.x = x@move\n        self.y = y@move\nfunc run(q: ref/i32, f: (ref/i32 during q) -> i32) -> i32 => 0\nfunc run<F>(q: ref/i32, f: F) -> i32 => 1\nfunc k(p: ref/i32, q: ref/i32) -> i32\n    var a: i32 = 1\n    let r = a@ref\n    let t = Holder.init(r, One.init(r))\n    let c = func [t@move] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("pj-rp-q", "contract Box\n    associate Item\nstruct One<U>\n    Self is Box\n    associate Box.Item is U\n    public let u: U\n    public init(u: U)\n        self.u = u@move\nstruct Holder<T>\n    T is Box\n    public let x: T.Item\n    public let y: T\n    public init(x: T.Item, y: T)\n        self.x = x@move\n        self.y = y@move\nfunc run(q: ref/i32, f: (ref/i32 during q) -> i32) -> i32 => 0\nfunc run<F>(q: ref/i32, f: F) -> i32 => 1\nfunc k(p: ref/i32, q: ref/i32) -> i32\n    var a: i32 = 1\n    let r = a@ref\n    let t = Holder.init(r, One.init(p))\n    let c = func [t@move] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move); UnsatisfiedOriginRelation_Kd r")]
    [InlineData("sa-lone", RunOne + "func k<s/T>(p: ref/i32, q: ref/i32, marker: s/T) -> i32\n    s is owner or ref\n    var a: i32 = 1\n    let t = a@s\n    let c = func [t] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "UnsatisfiedConstraint_Kd c@move")]
    [InlineData("sa-p", RunPair + "func k<s/T>(p: ref/i32, q: ref/i32, marker: s/T) -> i32\n    s is owner or ref\n    var a: i32 = 1\n    let t = a@s\n    let c = func [t] (x: ref/i32 during p) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("sa-pr-p", RunPair + "func k<s/T>(p: ref/i32, q: ref/i32, marker: s/T) -> i32\n    s is owner or ref\n    var a: i32 = 1\n    let t = (p, a@s)\n    let c = func [t] (x: ref/i32 during p) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("sa-pr-q", RunPair + "func k<s/T>(p: ref/i32, q: ref/i32, marker: s/T) -> i32\n    s is owner or ref\n    var a: i32 = 1\n    let t = (p, a@s)\n    let c = func [t] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("sa-q", RunPair + "func k<s/T>(p: ref/i32, q: ref/i32, marker: s/T) -> i32\n    s is owner or ref\n    var a: i32 = 1\n    let t = a@s\n    let c = func [t] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("sa-rp-q", RunPair + "func k<s/T>(p: ref/i32, q: ref/i32, marker: s/T) -> i32\n    s is owner or ref\n    var a: i32 = 1\n    let t = (a@s, p)\n    let c = func [t] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("sax-q", RunPair + "func k<s/T>(p: ref/i32, q: ref/i32, marker: s/T, x: i32) -> i32\n    s is owner or ref\n    let t = x@s\n    let c = func [t] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("sax-lone", RunOne + "func k<s/T>(p: ref/i32, q: ref/i32, marker: s/T, x: i32) -> i32\n    s is owner or ref\n    let t = x@s\n    let c = func [t] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "UnsatisfiedConstraint_Kd c@move")]
    [InlineData("sau2-q", RunPair + "func k<s/T>(p: ref/i32, q: ref/i32, marker: s/T) -> i32\n    s is ref\n    var a: i32 = 1\n    let t = a@s\n    let c = func [t] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("sau2-lone", RunOne + "func k<s/T>(p: ref/i32, q: ref/i32, marker: s/T) -> i32\n    s is ref\n    var a: i32 = 1\n    let t = a@s\n    let c = func [t] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "UnsatisfiedConstraint_Kd c@move")]
    [InlineData("sarc2-q", RunPair + "func k<s/T>(p: ref/i32, q: ref/i32, marker: s/T) -> i32\n    s is owner or rc\n    T is Owned\n    var a: i32 = 1\n    let t = a@s\n    let c = func [t@move] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("sarc2-lone", RunOne + "func k<s/T>(p: ref/i32, q: ref/i32, marker: s/T) -> i32\n    s is owner or rc\n    T is Owned\n    var a: i32 = 1\n    let t = a@s\n    let c = func [t@move] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "")]
    [InlineData("sao2-q", RunPair + "func k<s/T>(p: ref/i32, q: ref/i32, marker: s/T) -> i32\n    s is owner\n    T is Owned\n    var a: i32 = 1\n    let t = a@s\n    let c = func [t@move] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("sao2-lone", RunOne + "func k<s/T>(p: ref/i32, q: ref/i32, marker: s/T) -> i32\n    s is owner\n    T is Owned\n    var a: i32 = 1\n    let t = a@s\n    let c = func [t@move] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "")]
    [InlineData("sam-q", RunPair + "func k<s/T>(p: ref/i32, q: ref/i32, marker: s/T, m: s/i32) -> i32\n    s is owner or ref\n    let c = func [m] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("sam-lone", RunOne + "func k<s/T>(p: ref/i32, q: ref/i32, marker: s/T, m: s/i32) -> i32\n    s is owner or ref\n    let c = func [m] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "UnprovenConstraint_Kd c@move")]
    // SPEC 8.15.2, 15.2.3, 15.6.1 (the Front's C-397): a layer's `ref` case holds its owner case's OwnedOrigins and the outer Origin, so
    // a layer refuted at `owner` is refuted at `ref` too, and two layers of one `owner or ref` binder are never refuted in opposite
    // cases: the per-layer judgement then equals the joint one. The nearest shape, X = a@s refuted only at `ref` beside Y = d@s (a Copy
    // Closure over a body local's Borrow) refuted in both: the erasure is refuted as sa-lone's (ow-xy-e); beside run<F> it is ambiguous (ow-xy-q; the owner's O-1242 (A));
    // 9485340f9 (G379 before this unit) gave UnprovenConstraint_Kd at c@move and AmbiguousBinding_Kd at the call.
    [InlineData("ow-xy-e", RunOne + "func k<s/T>(p: ref/i32, q: ref/i32, marker: s/T) -> i32\n    s is owner or ref\n    var a: i32 = 1\n    var b: i32 = 2\n    let r = b@ref\n    let d = func [r] () -> i32 => 0\n    let t = (a@s, d@s)\n    let c = func [t] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "UnsatisfiedConstraint_Kd c@move")]
    [InlineData("ow-xy-q", RunPair + "func k<s/T>(p: ref/i32, q: ref/i32, marker: s/T) -> i32\n    s is owner or ref\n    var a: i32 = 1\n    var b: i32 = 2\n    let r = b@ref\n    let d = func [r] () -> i32 => 0\n    let t = (a@s, d@s)\n    let c = func [t] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("sym-g", RunPair + "func k<T>(p: ref/i32, q: ref/i32, t: T) -> i32\n    T is ref/i32 during p\n    let c = func [t] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("d1-q", "struct Two {u, w}\n    public let x: ref/i32 during u\n    public let y: ref/i32 during w\n    public init(x: ref/i32 during u, y: ref/i32 during w)\n        self.x = x\n        self.y = y\nfunc run(q: ref/i32, f: (ref/i32 during q) -> i32) -> i32 => 0\nfunc run<F>(q: ref/i32, f: F) -> i32 => 1\nfunc k(p: ref/i32, q: ref/i32) -> i32\n    var a: i32 = 1\n    let r = a@ref\n    let t = (p, Two.init(p, r))\n    let c = func [t@move] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("d2-p", "struct Pair<T, U>\n    public let x: T\n    public let y: U\n    public init(x: T, y: U)\n        self.x = x@move\n        self.y = y@move\nfunc run(q: ref/i32, f: (ref/i32 during q) -> i32) -> i32 => 0\nfunc run<F>(q: ref/i32, f: F) -> i32 => 1\nfunc k(p: ref/i32, q: ref/i32) -> i32\n    var a: i32 = 1\n    let r = a@ref\n    let t = Pair.init(p, Option.Some(r))\n    let c = func [t@move] (x: ref/i32 during p) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("d2-q", "struct Pair<T, U>\n    public let x: T\n    public let y: U\n    public init(x: T, y: U)\n        self.x = x@move\n        self.y = y@move\nfunc run(q: ref/i32, f: (ref/i32 during q) -> i32) -> i32 => 0\nfunc run<F>(q: ref/i32, f: F) -> i32 => 1\nfunc k(p: ref/i32, q: ref/i32) -> i32\n    var a: i32 = 1\n    let r = a@ref\n    let t = Pair.init(p, Option.Some(r))\n    let c = func [t@move] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("fin1-q", "struct Two {u, w}\n    public let x: ref/i32 during u\n    public let y: ref/i32 during w\n    public init(x: ref/i32 during u, y: ref/i32 during w)\n        self.x = x\n        self.y = y\nfunc run(q: ref/i32, f: (ref/i32 during q) -> i32) -> i32 => 0\nfunc run<F>(q: ref/i32, f: F) -> i32 => 1\nfunc k(p: ref/i32, q: ref/i32) -> i32\n    var v = p\n    let t = Two.init(p, v)\n    let c = func [t@move] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("finref-q", "struct Two {u, w}\n    public let x: ref/i32 during u\n    public let y: ref/i32 during w\n    public init(x: ref/i32 during u, y: ref/i32 during w)\n        self.x = x\n        self.y = y\nfunc run(q: ref/i32, f: (ref/i32 during q) -> i32) -> i32 => 0\nfunc run<F>(q: ref/i32, f: F) -> i32 => 1\nfunc k(p: ref/i32, q: ref/i32) -> i32\n    var a: i32 = 1\n    let r = a@ref\n    var v = p\n    let t = Two.init(v, r)\n    let c = func [t@move] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("reg1-q", "struct Two {u, w}\n    public let x: ref/i32 during u\n    public let y: ref/i32 during w\n    public init(x: ref/i32 during u, y: ref/i32 during w)\n        self.x = x\n        self.y = y\nfunc run(q: ref/i32, f: (ref/i32 during q) -> i32) -> i32 => 0\nfunc run<F>(q: ref/i32, f: F) -> i32 => 1\nfunc k(p: ref/i32, q: ref/i32) -> i32\n    var a: i32 = 1\n    var v = a@ref\n    let t = Two.init(p, v)\n    let c = func [t@move] (x: ref/i32 during q) -> i32 => 0\n    return run(q, c@move)\n", "AmbiguousBinding_Kd run(q, c@move)")]
    [InlineData("x2-fr-lone", "func run2(q: ref/i32, f: (ref/i32 during q) -> i32, g: (ref/i32 during q) -> i32) -> i32 => 0\nfunc k(p: ref/i32, q: ref/i32) -> i32\n    var a: i32 = 1\n    let r = a@ref\n    var v = p\n    let f = func [v] (x: ref/i32 during q) -> i32 => 0\n    let g = func [r] (x: ref/i32 during q) -> i32 => 0\n    return run2(q, f@move, g@move)\n", "UnprovenConstraint_Kd f@move; UnsatisfiedConstraint_Kd g@move")]
    [InlineData("x2-fr", "func run2(q: ref/i32, f: (ref/i32 during q) -> i32, g: (ref/i32 during q) -> i32) -> i32 => 0\nfunc run2<F, G>(q: ref/i32, f: F, g: G) -> i32 => 1\nfunc k(p: ref/i32, q: ref/i32) -> i32\n    var a: i32 = 1\n    let r = a@ref\n    var v = p\n    let f = func [v] (x: ref/i32 during q) -> i32 => 0\n    let g = func [r] (x: ref/i32 during q) -> i32 => 0\n    return run2(q, f@move, g@move)\n", "AmbiguousBinding_Kd run2(q, f@move, g@move)")]
    // SPEC 10.1 step 5, 8.2.3 (the Front's review of G379 (a) R5, B1; B's rulings-j 1): step 5 decides with one ordering, so a candidate
    // its own Constraint refutes (`i32 is i64`) is inapplicable whatever an erased argument's `Final` part says and run<F, T> is selected
    // (tw5-refc2; dev accepted it, 780e4d16a gave the located limit; tw5-refc2-ok, the control with no `Final` part); where nothing
    // but an Origin speaks against the candidate the call is ambiguous (tw5-refc2-i).
    [InlineData("tw5-refc2", RunRefuted + "    let c = func [v] (x: ref/i32 during q) -> i32 => 0\n    let n: i32 = 3\n    return run(q, c@move, n)\n", "")]
    [InlineData("tw5-refc2-ok", RunRefuted + "    let c = func [] (x: ref/i32 during q) -> i32 => 0\n    let n: i32 = 3\n    return run(q, c@move, n)\n", "")]
    [InlineData("tw5-refc2-i", RunRefuted + "    let c = func [v] (x: ref/i32 during q) -> i32 => 0\n    let n: i64 = 3\n    return run(q, c@move, n)\n", "AmbiguousBinding_Kd run(q, c@move, n)")]
    // SPEC 10.5.1, 10.1 step 5, 7.7.4 (the Middle's C3 on C-387; B's rulings-j 10): each element of a Tuple or array literal argument,
    // recursively, is an argument at its element position, so its erasure takes part there as at a direct
    // argument (e-owr, e-owr0): a Closure holding a borrow of a body local is not Owned, which drops no candidate (SPEC 10.1; the owner's O-1242 (A)), so the call is
    // ambiguous (n-tup-*, n-arr-*, n-tup2-*, and n-tupF-q over a `var` region), and alone the conversion's Constraint is the record at the element
    // (n-tup-lone); c-ntup, the Middle's s2c at an element, is valid by the region's candidate `static` (the owner's O-481 (b), PLAN G2331).
    [InlineData("n-tup-p", RunTuple + OwnK + OwnCp + "    return run(q, (c@move, q))\n", "AmbiguousBinding_Kd run(q, (c@move, q))")]
    [InlineData("n-arr-p", RunArray + OwnK + OwnCp + "    return run(q, [c@move])\n", "AmbiguousBinding_Kd run(q, [c@move])")]
    [InlineData("n-tup2-p", RunTuple2 + OwnK + OwnCp + "    return run(q, ((c@move, q), q))\n", "AmbiguousBinding_Kd run(q, ((c@move, q), q))")]
    [InlineData("n-tup-q", RunTuple + OwnK + OwnCq + "    return run(q, (c@move, q))\n", "AmbiguousBinding_Kd run(q, (c@move, q))")]
    [InlineData("n-arr-q", RunArray + OwnK + OwnCq + "    return run(q, [c@move])\n", "AmbiguousBinding_Kd run(q, [c@move])")]
    [InlineData("n-tup2-q", RunTuple2 + OwnK + OwnCq + "    return run(q, ((c@move, q), q))\n", "AmbiguousBinding_Kd run(q, ((c@move, q), q))")]
    [InlineData("n-tupF-q", RunTuple + "func k(p: ref/i32, q: ref/i32) -> i32\n    var a: i32 = 1\n    var r = p\n" + OwnCq + "    return run(q, (c@move, q))\n", "AmbiguousBinding_Kd run(q, (c@move, q))")]
    [InlineData("n-tup-lone", RunTupleOne + OwnK + OwnCq + "    return run(q, (c@move, q))\n", "UnsatisfiedConstraint_Kd c@move")]
    [InlineData("c-ntup", "func two(t: (() -> ref/i32 during static, i32)) => ()\nfunc t(x: ref/i32 during static)\n    var s = x\n    let c = func [s] () => s\n    two((c@move, 1))\n", "")]
    // One ordering across positions (B's reviewer's C3 delta check, C1): neither a refuted element nor one that a `var` region leaves open drops the first run,
    // wherever it stands, so both are one ambiguity at the call (x-order-q, x-order-i).
    [InlineData("x-order-q", RunOrder + OwnK + OwnCq + "    var r2 = p\n    let e = func [r2] (x: ref/i32 during q) -> i32 => 0\n    return run(q, e@move, (c@move, q))\n", "AmbiguousBinding_Kd run(q, e@move, (c@move, q))")]
    [InlineData("x-order-i", RunOrder + "func k(p: ref/i32, q: ref/i32) -> i32\n    var r2 = p\n    let e = func [r2] (x: ref/i32 during q) -> i32 => 0\n    var r3 = p\n    let e2 = func [r3] (x: ref/i32 during q) -> i32 => 0\n    return run(q, e@move, (e2@move, q))\n", "AmbiguousBinding_Kd run(q, e@move, (e2@move, q))")]
    // R1-a (PLAN G1030's call-region part; SPEC 15.3.6, 15.4.4, 15.6.4, 10.1, 15.2.3, 8.3.1): a call's region that its bound call's result
    // names only covariantly and that has no recorded bound is complete (CallRegionComplete): with no source it has no answer, so the
    // erasure's Owned is Unknown, the candidate applicable, and its Constraint record at the argument after selection (the class: an
    // erasure at a call argument over a call region complete at the use, G1030's located limit before: r1a-ocall, a covariant Type
    // argument r1a-gen, a nested generic call r1a-idt, a recorded lower bound r1a-fill-ord); a later slot solve that keeps it beside
    // another open region does not reopen it (r1a-fill-later; r1a-fill-inv, the
    // `let` declaration having fixed it, 15.4.4, though `u@follow = g` makes that open region static). So is a `let` local's region whose
    // declaration reaches nothing, which no later write gives a candidate (SPEC 15.3.6; PLAN G1974, DECISIONS R7-M305; G1030's limit
    // before): under `uniq` (r1a-inv, whose missing transfer is its record, and r1a-inv-move) and over two such (r1a-fill-before, pick's
    // slot region). A `var` region a later
    // assignment may still refute drops no candidate (r1a-var-late, ambiguous as v-late-q), and at a call's erased result (DECISIONS R7-M194) the
    // obligation is judged once the body is bound: refuted (rv, rv2), or unproven where the region has no candidate, which is never `static` (rv-v; SPEC 15.3.6).
    [InlineData("r1a-ocall", R1aApply + R1aConstant + "func use()\n    let v = constant()\n    let k = func [v] () -> i32 => v@follow\n    let r = apply(k)\n", "UnprovenConstraint_Kd k")]
    [InlineData("r1a-ocall-ok", "func applyG<F>(f: ref/F) -> i32\n    F is Callable<() -> i32>\n    return 0\n" + R1aConstant + "func use()\n    let v = constant()\n    let k = func [v] () -> i32 => v@follow\n    let r = applyG(k@ref)\n", "")]
    [InlineData("r1a-gen", R1aApply + "func mko() -> Option<ref/i32 during s> => $abort(\"no\")\nfunc use()\n    let o = mko()\n    let k = func [o] () -> i32 => 0\n    let r = apply(k)\n", "UnprovenConstraint_Kd k")]
    [InlineData("r1a-idt", R1aApply + R1aConstant + "func idt<T>(x: T) -> T => x@move\nfunc use()\n    let v = idt(constant())\n    let k = func [v] () -> i32 => v@follow\n    let r = apply(k)\n", "UnprovenConstraint_Kd k")]
    [InlineData("r1a-fill-ord", R1aApply + R1aConstant + R1aPick + "func use(q: ref/i32)\n    let v = constant()\n    let z = pick(v, q)\n    let k = func [v] () -> i32 => v@follow\n    let r = apply(k)\n", "UnprovenConstraint_Kd k")]
    [InlineData("r1a-fill-later", R1aApply + R1aConstant + R1aPick + "func use()\n    let v = constant()\n    let k = func [v] () -> i32 => v@follow\n    let r = apply(k)\n    let w = constant()\n    let z = pick(v, w)\n", "UnprovenConstraint_Kd k")]
    [InlineData("r1a-fill-inv", R1aApply + R1aConstant + R1aPick + R1aSink + "func use(g: ref/i32 during static)\n    let v = constant()\n    let k = func [v] () -> i32 => v@follow\n    let r = apply(k)\n    let u = sink()\n    let z = pick(v, u@follow)\n    u@follow = g\n", "UnprovenConstraint_Kd k")]
    [InlineData("r1a-fill-before", R1aApply + R1aConstant + R1aPick + "func use()\n    let v = constant()\n    let w = constant()\n    let z = pick(v, w)\n    let k = func [z] () -> i32 => z@follow\n    let r = apply(k)\n", "UnprovenConstraint_Kd k")]
    [InlineData("r1a-inv", R1aApply + R1aSink + "func use()\n    let u = sink()\n    let k = func [u@move] () -> i32 => 0\n    let r = apply(k)\n", "TransferRequired_Kd k")]
    [InlineData("r1a-inv-move", R1aApply + R1aSink + "func use()\n    let u = sink()\n    let k = func [u@move] () -> i32 => 0\n    let r = apply(k@move)\n", "UnprovenConstraint_Kd k@move")]
    [InlineData("r1a-var-late", "func run(f: () -> i32) -> i32 => 0\nfunc run<F>(f: F) -> i32 => 1\n" + R1aConstant + "func use()\n    var x: i32 = 1\n    var r = constant()\n    let c = func [r] () -> i32 => r@follow\n    let n = run(c@move)\n    r = x@ref\n", "AmbiguousBinding_Kd run(c@move)")]
    [InlineData("rv-v", "func identity<T>(value: T) -> T => value@move\n" + R1aConstant + "func use()\n    var x: i32 = 1\n    var r = constant()\n    let c = func [r] () -> i32 => r@follow\n    let v: () -> i32 = identity(c@move)\n", "UnprovenConstraint_Kd identity(c@move)")]
    [InlineData("rv2", "func zero() -> i32 => 0\nfunc sel<T>(value: T) -> T => value@move\nfunc sel<T>(value: T, tag: i32 = 0) -> () -> i32 => zero\n" + R1aConstant + "func use()\n    var x: i32 = 1\n    var r = constant()\n    let c = func [r] () -> i32 => r@follow\n    let v: () -> i32 = sel(c@move)\n    r = x@ref\n", "UnsatisfiedConstraint_Kd sel(c@move)")]
    [InlineData("rv", "func identity<T>(value: T) -> T => value@move\n" + R1aConstant + "func use()\n    var x: i32 = 1\n    var r = constant()\n    let c = func [r] () -> i32 => r@follow\n    let v: () -> i32 = identity(c@move)\n    r = x@ref\n", "UnsatisfiedConstraint_Kd identity(c@move)")]
    [InlineData("rvb", "func identity<T>(value: T) -> T => value@move\n" + R1aConstant + "func use()\n    var x: i32 = 1\n    var r = constant()\n    r = x@ref\n    let c = func [r] () -> i32 => r@follow\n    let v: () -> i32 = identity(c@move)\n", "UnsatisfiedConstraint_Kd identity(c@move)")]
    public void ApplicabilityJudgesTheErasureRowsConditions(string form, string body, string records)
        => OriginRelationDiagnosticTest.AssertRecords(form, body, records, null);

    // A row is (unit, form, program, records). Its verdict comes from SPEC, never from a build: records is empty for a valid program, which
    // also generates, and otherwise lists each expected Error as `Code: source line` (see CompilationTestHelper.AssertRecordsAtLines). unit
    // guard: the row runs today and must keep passing. Any other marker names the unit or PLAN row that the row came with; an Explicit row
    // is Explicit until its PLAN row closes and its unit removes the marker. `dotnet xUnitTest.dll -class <class> -explicit only` runs those.
    [Theory]
    // SPEC 10.8 (PLAN G378): the solution is the meet of the covariant bindings whatever the argument order. slot1cba is the first order. g378n: slot1's
    // clauses leave the fit unproven in this order too.
    [InlineData("guard", "g378a", PairFgh + "    origin b outlives a\n    return pair(g@move, f@move)\n", "")]
    [InlineData("guard", "g378b", PairFgh + "    origin b outlives a\n    return tri(g@move, h@move, f@move)\n", "")]
    [InlineData("guard", "g378c", PairFgh + "    origin b outlives a\n    return tri(g@move, f@move, h@move)\n", "")]
    [InlineData("guard", "g378n", PairFgh + "    return pair(g@move, f@move)\n", "UnprovenOriginContract_Kd: return pair(g@move, f@move)")]

    // SPEC 4.3.1 Places, 10.5.1, 10.8 (PLAN G378): a whole's formed Type is one of its slot's bindings, so its parts' Origins meet the slot's other
    // bindings in either order, in a call (w-a, w-b) as in a construction (e-a); FnB used as FnC needs `(b and c)` at param-of-param, which `origin b
    // outlives a` proves, and w-n without it keeps the record. Parts that differ in a contravariant Origin meet at the call's variable
    // (PLAN G1421), which is `c` where it is proven to outlive the others (b2v-*, 15.3.6; as c-1v), and a single typed part differing from
    // the standing binding at a contravariant position binds as the typed twin c-1t's argument does. Lower bounds in no order give no candidate and fail no chain (15.3.6, 15.6.5), so
    // b2-*, c-1, c-1r and c-1t are valid (the located limit until Q-1589: CollectFitBounds leaves such a fit as rows of the body), and c-1u, which hands the result a value that one of them does not admit, is not. a5-*: the result carries the local
    // Loan in both orders. n4, n4r, n4n: the Type a literal forms beside a typed part at one place is a binding too, in a construction as well
    // (n4c), and at every bare slot: one a Constraint reads (n5*; n5t: a source's own temporary ends with it, SPEC 3.6, and its Loan alone
    // refuses it), one a contravariant binding bounds (n6*; n8: that binding's Origin never becomes the empty place's, whichever argument stands
    // first), and a plain one (n7*), where such a join is no waiting position. n4, n4r and n4c are valid as w-a is (PLAN G3124).
    [InlineData("guard", "w-a", PairWhole + CBA + "    return pair(t@move, (f@move, 2))\n", "")]
    [InlineData("guard", "w-b", PairWhole + CBA + "    return pair((f@move, 2), t@move)\n", "")]
    [InlineData("guard", "w-g", PairWhole + CBA + "    return pair(tb@move, (g@move, 2))\n", "")]
    [InlineData("guard", "w-n", PairWhole + CB + "    return pair(t@move, (f@move, 2))\n", "UnprovenOriginContract_Kd: return pair(t@move, (f@move, 2))")]
    [InlineData("guard", "w-o", "func h2<T>(a: T, b: T) -> i32 => 0\nfunc k(b: ref/i32, c: ref/i32, t: (ref/i32 during b, i32), r: ref/i32 during c) -> i32\n" + CB + "    return h2(t, (r, 2))\n", "")]
    [InlineData("guard", "e-a", PairWhole + CBA + "    let e = E.P(t@move, (f@move, 2))\n    return 0\n", "")]
    [InlineData("guard", "e-g", PairWhole + CBA + "    let e = E.P(tb@move, (g@move, 2))\n    return 0\n", "")]
    [InlineData("guard", "n4", PairWhole + CBA + "    return pair(t@move, if q => t2@move else => (f@move, 2))\n", "")]
    [InlineData("guard", "n4r", PairWhole + CBA + "    return pair(if q => (f@move, 2) else => t2@move, t@move)\n", "")]
    [InlineData("guard", "n4n", PairWhole + CB + "    return pair(t@move, if q => t2@move else => (f@move, 2))\n", "UnprovenOriginContract_Kd: return pair(t@move, if q => t2@move else => (f@move, 2))")]
    [InlineData("guard", "n4c", PairWhole + CBA + "    let e = E.P(t@move, if q => t2@move else => (f@move, 2))\n    return 0\n", "")]
    [InlineData("guard", "n5", BesideTyped + "    return copied(if q => t else => (r, 2))\n", "")]
    [InlineData("guard", "n5n", BesideTyped + "    let s: ref/i32 during b = same(if q => t else => (r, 2)).0\n    return 0\n", "UnprovenOriginRelation_Kd: let s: ref/i32 during b = same(if q => t else => (r, 2)).0")]
    [InlineData("guard", "n5l", BesideTyped + "    var m: i32 = 1\n    let x = same(if q => t else => (m@ref, 2))\n    m = 3\n    return x.0@follow\n", "ComparisonLoanConflict_Kd: m = 3")]
    [InlineData("guard", "n5t", BesideTyped + "    return copied(if q => t else => (make()@ref, 2))\nfunc make() -> i32 => 4\n", "ComparisonLoanConflict_Kd: return copied(if q => t else => (make()@ref, 2))")]
    [InlineData("guard", "n6", BesideTyped + "    origin b outlives a\n    origin c outlives a\n    return run(g@move, if q => t else => (r, 2))\n", "")]
    [InlineData("guard", "n6n", BesideTyped + "    origin b outlives a\n    return run(g@move, if q => t else => (r, 2))\n", "UnprovenOriginContract_Kd: return run(g@move, if q => t else => (r, 2))")]
    [InlineData("guard", "n7", BesideTyped + "    let x = one(if q => t else => (r, 2))\n    return 0\n", "")]
    [InlineData("guard", "n7l", BesideTyped + "    var m: i32 = 1\n    let x = one(if q => t else => (m@ref, 2))\n    m = 3\n    return x.0@follow\n", "ComparisonLoanConflict_Kd: m = 3")]
    [InlineData("guard", "n8", "func run<T>(f: (T) -> i32, s: T) -> T => s@move\nfunc k(q: bool, a: ref/i32, b: ref/i32, g: ((Option<ref/i32 during a>, i32)) -> i32, t: (Option<ref/i32 during b>, i32)) -> Option<ref/i32 during b>\n    origin b outlives a\n    return run(g@move, if q => t@move else => (.None, 2)).0\n", "")]
    [InlineData("guard", "b2-a", ContraWhole + "    return tri(t@move, (f@move, 1), (g@move, 2))\n", "")]
    [InlineData("guard", "b2-b", ContraWhole + "    return tri(t@move, (g@move, 2), (f@move, 1))\n", "")]
    [InlineData("guard", "b2v-a", ContraWhole + "    origin c outlives a\n    origin c outlives b\n    return tri(tc@move, (f@move, 1), (g@move, 2))\n", "")]
    [InlineData("guard", "b2v-b", ContraWhole + "    origin c outlives a\n    origin c outlives b\n    return tri(tc@move, (g@move, 2), (f@move, 1))\n", "")]
    [InlineData("guard", "c-1", ContraWhole + "    return pair(t@move, (g@move, 2))\n", "")]
    [InlineData("guard", "c-1r", ContraWhole + "    return pair((g@move, 2), t@move)\n", "")]
    [InlineData("guard", "c-1v", ContraWhole + "    origin c outlives b\n    return pair(tc@move, (g@move, 2))\n", "")]
    [InlineData("guard", "c-1t", ContraWhole + "    return pair(t@move, u@move)\n", "")]
    [InlineData("guard", "c-1u", "func one<T>(x: T, y: T) -> T => x@move\n" + ContraWhole + "    return one(t@move, (g@move, 2)).0(a)\n", "UnprovenOriginRelation_Kd: return one(t@move, (g@move, 2)).0(a)")]
    [InlineData("guard", "a5-v", LocalPair + "    let x = id2(t, (m@ref, 2))\n    return x.0@follow\n", "")]
    [InlineData("guard", "a5-vr", LocalPair + "    let x = id2((m@ref, 2), t)\n    return x.0@follow\n", "")]
    [InlineData("guard", "a5-i", LocalPair + "    let x = id2(t, (m@ref, 2))\n    m = 3\n    return x.0@follow\n", "ComparisonLoanConflict_Kd: m = 3")]
    [InlineData("guard", "a5-ir", LocalPair + "    let x = id2((m@ref, 2), t)\n    m = 3\n    return x.0@follow\n", "ComparisonLoanConflict_Kd: m = 3")]

    // SPEC 10.8, 10.5.4: arguments are processed together, in any order; conflicting structure evidence rejects in either order.
    [InlineData("guard", "ord1", SolveDeclarations + "    return ord(x, (identity(1), 2))\n", "")]
    [InlineData("guard", "ord2", SolveDeclarations + "    return dro((identity(1), 2), x)\n", "")]
    [InlineData("guard", "ord3", SolveDeclarations + "    return ord(1, (x, 2))\n", "")]
    [InlineData("guard", "ord1n", SolveDeclarations + "    return ord(x, (f, 2))\n", "NoApplicableOverload_Kd: return ord(x, (f, 2))")]
    [InlineData("guard", "ord2n", SolveDeclarations + "    return dro((f, 2), x)\n", "NoApplicableOverload_Kd: return dro((f, 2), x)")]

    // SPEC 10.8: a binding at an invariant position is the solution whatever the argument order; an Origin failure is a record after selection, a
    // structure disagreement rejects the candidate.
    [InlineData("guard", "inv1", InvariantSlots + "    origin b outlives a\n    return inv(p, w)\n", "")]
    [InlineData("guard", "inv2", InvariantSlots + "    origin b outlives a\n    return vni(w, p)\n", "")]
    [InlineData("guard", "inv1n", InvariantSlots + "    return inv(p, w)\n", "UnprovenOriginRelation_Kd: return inv(p, w)")]
    [InlineData("guard", "inv2n", InvariantSlots + "    return vni(w, p)\n", "UnprovenOriginRelation_Kd: return vni(w, p)")]
    [InlineData("guard", "inv3", InvariantSlots + "    origin a outlives b\n    origin b outlives a\n    return two(p, q)\n", "")]
    [InlineData("guard", "inv3n", InvariantSlots + "    origin a outlives b\n    return two(p, q)\n", "*: return two(p, q) | ...")]
    [InlineData("guard", "inv4", InvariantSlots + "    return two(p, n)\n", "NoApplicableOverload_Kd: return two(p, n)")]

    // SPEC 15.3.6, 15.6.2 (PLAN G913, the owner's O-350 (a)): a call's variable at both covariant and contravariant positions takes the
    // meet of its upper bounds, so the result keeps both inputs' Loans, as in the direct twin m4xd, whose variable has the principal meet.
    [InlineData("guard", "m4x", "func add1(a: ref/i32) -> i32 => a@follow + 1\nfunc h(x: ref/i32 during b, y: ref/i32 during b, u: (ref/i32 during b) -> i32) -> ref/i32 during b => x\nfunc g(p: ref/i32, q: ref/i32, c: ref/i32, w: (ref/i32 during c) -> i32) -> ref/i32 during (p and q)\n    origin p outlives c\n    origin q outlives c\n    return h(p, q, w@move)\nfunc run()\n    let n: i32 = 40\n    var m: i32 = 2\n    let z: i32 = 0\n    let r = g(n@ref, m@ref, z@ref, add1)\n    m = 5\n    require r@follow == 40 else => $abort(\"g\")\npublic func main() => ", "ComparisonLoanConflict_Kd: m = 5")]
    [InlineData("guard", "m4xd", "func add1(a: ref/i32) -> i32 => a@follow + 1\nfunc h2(x: ref/i32 during b, y: ref/i32 during b) -> ref/i32 during b => x\nfunc g(p: ref/i32, q: ref/i32, c: ref/i32, w: (ref/i32 during c) -> i32) -> ref/i32 during (p and q)\n    origin p outlives c\n    origin q outlives c\n    return h2(p, q)\nfunc run()\n    let n: i32 = 40\n    var m: i32 = 2\n    let z: i32 = 0\n    let r = g(n@ref, m@ref, z@ref, add1)\n    m = 5\n    require r@follow == 40 else => $abort(\"g\")\npublic func main() => ", "ComparisonLoanConflict_Kd: m = 5")]
    public void ASlotsSolutionIsIndependentOfArgumentOrder(string unit, string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines($"{form} [{unit}]", program + "()", records);

    // Rows as CompilationTestHelper.AssertRecordsAtLines reads them: (unit, form, program, records), the verdict from SPEC. A marker other
    // than guard names the unit or PLAN row that the row came with; an Explicit row is Explicit until its PLAN row closes and its unit removes the marker.
    [Theory]
    // SPEC 23.1.2, 14.9.2 step 4 (PLAN G360): a typed sibling's misfit stands beside a Closure's failed contract, in a `match` (r3b, q3) as in an `if`
    // (r3i).
    [InlineData("guard", "r3a", ArmsHead + "    let g: () -> Option<ref/i32 during static> = match n\n        0 => func [] () -> Option<ref/i32 during static> => .None\n        _ => y\n    return 0\n", "TypeMismatch_Kd: *")]
    [InlineData("guard", "r3b", ArmsHead + "    let g: () -> Option<ref/i32 during static> = match n\n        0 => func [] () -> Option<ref/i32 during x> => .None\n        _ => y\n    return 0\n", "UnprovenOriginContract_Kd: 0 => func [] () -> Option<ref/i32 during x> => .None | TypeMismatch_Kd: *")]
    [InlineData("guard", "q3", ArmsHead + "    let g: () -> Option<ref/i32 during static> = match n\n        0 => func [] () -> Option<ref/i32 during x> => .None\n        1 => func [] () -> Option<ref/i32 during static> => .None\n        _ => y\n    return 0\n", "UnprovenOriginContract_Kd: 0 => func [] () -> Option<ref/i32 during x> => .None | TypeMismatch_Kd: *")]
    [InlineData("guard", "r3i", ArmsHead + "    let g: () -> Option<ref/i32 during static> = if c => func [] () -> Option<ref/i32 during x> => .None else => y\n    return 0\n", "UnprovenOriginContract_Kd: let g: () -> Option<ref/i32 during static> = if c => func [] () -> Option<ref/i32 during x> => .None else => y | TypeMismatch_Kd: let g: () -> Option<ref/i32 during static> = if c => func [] () -> Option<ref/i32 during x> => .None else => y")]
    public void ATypedSiblingsMisfitStandsBesideAFailedClosure(string unit, string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines($"{form} [{unit}]", program + "()", records);

    // G216 (a) T2b, U2.1, under DECISIONS R4-M162 (the strict form, superseding the owner's (A) result half): a nested signature's result
    // relating a per-call Origin to `static` beyond its inputs is recorded where it is written, never at a value call (SPEC 15.3.4,
    // 15.6.1): d1 (a Closure's own call), lp and lpn (a Function value parameter, from a Closure or a named function), lc and ln (a
    // converted local), ann and ann2 (an annotated local); a Closure's body records `(.None, x)`. A twin that passes a `static` value
    // keeps its meaning with the input fixed at `static` (d1_c, lp_ok, lc_ok, ln_ok; lpn_ok's valid form is ResultPremiseTest's lpfix),
    // and its wide form is invalid (d1_cw, lp_okw, lc_okw, ln_okw). Since H5 the MIR's records on these rejected programs are published
    // directly (DECISIONS R5-M184, until A6's 2g-1; class 4, counted by code under Q13): a record at a written nested relation (ann,
    // ann_n, lp, lp_okw, lc, lc_okw; Binding's, below). A call of the value, which returns past `local`, adds none (lp, lpn, lc, ln): the
    // relation fails where it is written and passes no Loan (SPEC 15.6.1, 15.6.5; DECISIONS Q34).
    // A written nested relation of a per-call Origin is its nested signature's declaration row, Binding's UnprovenOriginRelation_Kd at
    // the written relation (R7-O3 U-O3; SPEC 15.3.4; each record's text occurs once in its program, so it is the exact span); from H5 until
    // U-O3 it was A5's located Unsupported_Kd there (F-a, H5's (e) list, the owner's O-2, PLAN G216 (b)).
    [Theory]
    [InlineData("U2.1", "d1", "func k(s: ref/i32) -> i32\n" + ResultClosure, "UnprovenOriginRelation_Kd ref/(ref/i32 during x) during static", null)]
    [InlineData("U2.1", "d1_c", "func k(s: ref/i32 during static) -> i32\n" + StaticResultClosure, "", null)]
    [InlineData("U2.1", "d1_cw", "func k(s: ref/i32 during static) -> i32\n" + ResultClosure, "UnprovenOriginRelation_Kd ref/(ref/i32 during x) during static", null)]
    [InlineData("U2.1", "lp", LeakUse + LeakFrom + LeakClosure + "    return use(c)\n", "UnprovenOriginRelation_Kd (.None, x); UnprovenOriginRelation_Kd ref/(ref/i32 during x) during static; UnprovenOriginRelation_Kd ref/(ref/i32) during static", null)]
    [InlineData("U2.1", "lp_ok", FixedUseOk + LeakFromStatic + FixedLeakClosure + "    return use(c, s)\n", "", null)]
    [InlineData("U2.1", "lp_okw", LeakUseOk + LeakFromStatic + LeakClosure + "    return use(c, s)\n", "UnprovenOriginRelation_Kd (.None, x); UnprovenOriginRelation_Kd ref/(ref/i32 during x) during static; UnprovenOriginRelation_Kd ref/(ref/i32) during static", null)]
    [InlineData("U2.1", "lpn", LeakMk + LeakUse + LeakFrom + "    return use(mk)\n", "UnprovenOriginRelation_Kd ref/(ref/i32) during static", null)]
    [InlineData("U2.1", "lpn_ok", LeakMk + LeakUseOk + LeakFromStatic + "    return use(mk, s)\n", "UnprovenOriginRelation_Kd ref/(ref/i32) during static", null)]
    [InlineData("U2.1", "lc", LeakFrom + LeakClosure + "    let g: " + StaticLeakTarget + " = c\n" + LocalCall, "UnprovenOriginRelation_Kd (.None, x); UnprovenOriginRelation_Kd ref/(ref/i32 during x) during static; UnprovenOriginRelation_Kd ref/(ref/i32) during static", null)]
    [InlineData("U2.1", "lc_ok", LeakFromStatic + FixedLeakClosure + "    let g: " + FixedLeakTarget + " = c\n    let pair = g(s)\n    return pair.1\n", "", null)]
    [InlineData("U2.1", "lc_okw", LeakFromStatic + LeakClosure + "    let g: " + StaticLeakTarget + " = c\n    let pair = g(s)\n    return pair.1\n", "UnprovenOriginRelation_Kd (.None, x); UnprovenOriginRelation_Kd ref/(ref/i32 during x) during static; UnprovenOriginRelation_Kd ref/(ref/i32) during static", null)]
    [InlineData("U2.1", "ln", LeakMk + LeakFrom + "    let g: " + StaticLeakTarget + " = mk\n" + LocalCall, "UnprovenOriginRelation_Kd ref/(ref/i32) during static", null)]
    [InlineData("U2.1", "ln_ok", LeakMk + LeakFromStatic + "    let g: " + FixedLeakTarget + " = mk\n    let pair = g(s)\n    return pair.1\n", "", null)]
    [InlineData("U2.1", "ln_okw", LeakMk + LeakFromStatic + "    let g: " + StaticLeakTarget + " = mk\n    let pair = g(s)\n    return pair.1\n", "UnprovenOriginRelation_Kd ref/(ref/i32) during static", null)]
    [InlineData("U2.1", "ann", "func k(f: " + StaticTarget + ") -> i32\n    let g: " + StaticTarget + " = f@move\n    return 0\n", "UnprovenOriginRelation_Kd ref/(ref/i32) during static; UnprovenOriginRelation_Kd ref/(ref/i32) during static", null)]
    [InlineData("U2.1", "ann_n", "func k(f: " + StaticTarget + ") -> i32\n    let g: " + StaticTarget + " = f@move\n" + LocalNone, "UnprovenOriginRelation_Kd ref/(ref/i32) during static; UnprovenOriginRelation_Kd ref/(ref/i32) during static", null)]
    [InlineData("U2.1", "ann2", "func k() -> i32\n    let g: " + StaticTarget + " = " + ErasedClosure + "\n    return 0\n", "UnprovenOriginRelation_Kd ref/(ref/i32 during x) during static; UnprovenOriginRelation_Kd ref/(ref/i32) during static", null)]
    [InlineData("U2.1", "ann2_n", "func k() -> i32\n    let g: " + StaticTarget + " = " + ErasedClosure + "\n" + LocalNone, "UnprovenOriginRelation_Kd ref/(ref/i32 during x) during static; UnprovenOriginRelation_Kd ref/(ref/i32) during static", null)]
    public void ANestedSignaturesPerCallRelationIsRecordedWhereItIsWritten(string unit, string form, string body, string records, string? label)
        => OriginRelationDiagnosticTest.AssertRecords($"{form} [{unit}]", body, records, label);

    // G216 (a) U2.1 r2-2 (DECISIONS BU-43 amendment): SPEC 14.9.2, 23.1.2: a join's source that failed with its own record and kept its
    // Type (a Closure or a Function value whose conversion's condition failed) is no candidate of the join, which rests on it: the one
    // record is the source's contract at the converted value (j9, j9b, j11, j6 at each Closure, j12 at `f@move`), with no TypeMismatch_Kd
    // or contract copy at the `if`, and j4's independent capture records stay. Remaining sources that misfit keep the join's own record
    // (j9m, Conflict prevails); a `match` of two Closures (j10) and a lone Closure (j6s) are unchanged. Since H5 the MIR's records are
    // published directly (DECISIONS R5-M184, until A6's 2g-1; class 4, counted under Q13): j6 and j6s add a record at each arm's written
    // nested relation and at the annotation's, Binding's UnprovenOriginRelation_Kd since R7-O3 U-O3 (A5's located Unsupported_Kd before).
    [Theory]
    [InlineData("j9", JoinHead + "if c => " + LeakArm + " else => " + StaticArm + "\n    return 0\n", "UnprovenOriginContract_Kd " + LeakArm)]
    [InlineData("j9b", JoinHead + "if c => " + StaticArm + " else => " + LeakArm + "\n    return 0\n", "UnprovenOriginContract_Kd " + LeakArm)]
    [InlineData("j11", "func k(x: ref/i32, c: bool) -> Option<ref/i32 during static>\n    let g: " + StaticArmType + " = if c => " + LeakArm + " else => " + StaticArm + "\n    return g()\n", "UnprovenOriginContract_Kd " + LeakArm)]
    [InlineData("j6", PairHead + "if c => " + PairArm + " else => " + PairArm + "\n    return 0\n", "UnprovenOriginContract_Kd func [] (x: ref/i32) -> (Option<ref/(ref/i32 during x) during static>, ref/i32 during static) => (.None, x); UnprovenOriginContract_Kd func [] (x: ref/i32) -> (Option<ref/(ref/i32 during x) during static>, ref/i32 during static) => (.None, x); UnprovenOriginRelation_Kd (.None, x); UnprovenOriginRelation_Kd (.None, x); UnprovenOriginRelation_Kd ref/(ref/i32 during x) during static; UnprovenOriginRelation_Kd ref/(ref/i32 during x) during static; UnprovenOriginRelation_Kd ref/(ref/i32) during s")]
    [InlineData("j12", "func k(x: ref/i32, c: bool, f: () -> Option<ref/i32 during x>, g: " + StaticArmType + ") -> i32\n    let h: " + StaticArmType + " = if c => f@move else => g@move\n    return 0\n", "UnprovenOriginContract_Kd f@move")]
    [InlineData("j4", "func k(x: ref/i32, y: ref/i32, c: bool) -> i32\n    let g: (ref/i32) -> ref/i32 during y = if c => func [] (p: ref/i32) -> ref/i32 during x => x else => func [] (p: ref/i32) -> ref/i32 during y => y\n    return 0\n", "InvalidCaptureBinding_Kd x; InvalidCaptureBinding_Kd y; UnprovenOriginContract_Kd func [] (p: ref/i32) -> ref/i32 during x => x")]
    [InlineData("j9m", "func k(x: ref/i32, n: i32) -> i32\n    let g: " + StaticArmType + " = match n\n        0 => " + LeakArm + "\n        1 => " + StaticArm + "\n        _ => 1\n    return 0\n", "TypeMismatch_Kd 1; UnprovenOriginContract_Kd " + LeakArm)]
    [InlineData("j10", JoinHead + "match c\n        true => " + LeakArm + "\n        false => " + StaticArm + "\n    return 0\n", "UnprovenOriginContract_Kd " + LeakArm)]
    [InlineData("j6s", PairHead + PairArm + "\n    return 0\n", "UnprovenOriginContract_Kd func [] (x: ref/i32) -> (Option<ref/(ref/i32 during x) during static>, ref/i32 during static) => (.None, x); UnprovenOriginRelation_Kd (.None, x); UnprovenOriginRelation_Kd ref/(ref/i32 during x) during static; UnprovenOriginRelation_Kd ref/(ref/i32) during s")]
    public void AJoinRestsOnASourceWhoseConversionFailed(string form, string body, string records)
        => OriginRelationDiagnosticTest.AssertRecords(form, body, records, null);

    // G216 (a) U2.1 r2-3 (DECISIONS BU-43 amendment): SPEC 23.1.2, 10.5: a call's fit takes an argument that failed with its own record
    // as fitting every candidate the evidence walk keeps, so a later use of the call's result (a selection made again) adds no
    // NoApplicableOverload_Kd beside the argument's one contract (na5a, na5, na5b, st1). A call no candidate admits by another argument
    // keeps its own record (na5d; its Closure is never judged); na1, na5c and st1b (no later use) are unchanged. An untyped failed part
    // is not this row's (ar2: an operator's untyped Closure keeps the call's NoApplicableOverload_Kd, U1.6h's). The operand is bound
    // once before selection without its counterpart (SPEC 13.3.4), so its body's independent `missing` is its own record (ar2m), while
    // its omitted `x` has a Type only from the failed selection and rests on it (SPEC 7.7.1, 23.1.2; PLAN G924 AF-2, F's ruling 100).
    [Theory]
    [InlineData("ar2", "struct Value\n    Self is Addable<(i32) -> i32>\n    associate Output is i32\n    public func added(self: ref/Self, right: ref/((i32) -> i32)) -> i32 => 1\nfunc k() -> i32\n    return Value.init() + func [] (x) => x\n", "NoApplicableOverload_Kd Value.init() + func [] (x) => x")]
    [InlineData("ar2m", "struct Value\n    Self is Addable<(i32) -> i32>\n    associate Output is i32\n    public func added(self: ref/Self, right: ref/((i32) -> i32)) -> i32 => 1\nfunc k() -> i32\n    return Value.init() + func [] (x) => missing\n", "NoApplicableOverload_Kd Value.init() + func [] (x) => missing; UnresolvedBinding_Kd missing")]
    [InlineData("na5a", UseStatic + "    let n = use(" + WeakClosure + ")\n    return n\n", "UnprovenOriginContract_Kd " + WeakClosure)]
    [InlineData("na5", UseStatic + "    let n = use(" + WeakClosure + ")\n    let local = 1\n    let r = local@ref\n    return n\n", "UnprovenOriginContract_Kd " + WeakClosure)]
    [InlineData("na5b", UseStatic + "    let n = use(" + WeakClosure + ")\n    let local = 1\n    return n\n", "UnprovenOriginContract_Kd " + WeakClosure)]
    [InlineData("st1", HoldStatic + "func k() -> ref/i32 during static\n    let s = S.init(" + WeakClosure + ")\n    let local = 1\n    return s.f(local@ref)\n", "UnprovenOriginContract_Kd " + WeakClosure)]
    [InlineData("na5d", "func use(f: (ref/i32) -> ref/i32 during static, n: i32) -> i32 => 0\nfunc k() -> i32\n    let n = use(" + WeakClosure + ", true)\n    return n\n", "NoApplicableOverload_Kd use(" + WeakClosure + ", true)")]
    [InlineData("na1", UseStatic + "    return use(" + WeakClosure + ")\n", "UnprovenOriginContract_Kd " + WeakClosure)]
    [InlineData("na5c", UseStatic + "    let n = use(" + WeakClosure + ")\n    return 0\n", "UnprovenOriginContract_Kd " + WeakClosure)]
    [InlineData("st1b", HoldStatic + "func k() -> i32\n    let s = S.init(" + WeakClosure + ")\n    return 0\n", "UnprovenOriginContract_Kd " + WeakClosure)]
    public void ACallFitsAnArgumentWhoseConversionFailed(string form, string body, string records)
        => OriginRelationDiagnosticTest.AssertRecords(form, body, records, null);

    // G216 (a) U2.1 r2-2 (R3): an element of an array literal with an expected array Type that misfits the element Type the earlier
    // elements established is the element's record with the comparison's fact, as every other element misfit (FailMismatch); it was a
    // record without its Types.
    [Theory]
    [InlineData("a13", "func k(x: i32, s: string) -> i32\n    let a: Array<i32> = [x, s]\n    return 0\n", "TypeMismatch_Kd s", "expected i32, found string")]
    [InlineData("a15", "func k(x: i64, y: i32) -> i32\n    let a: [2 of i64] = [x, y]\n    return 0\n", "TypeMismatch_Kd y", "expected i64, found i32")]
    public void AnArrayElementMisfitStatesItsTypes(string form, string body, string records, string label)
        => OriginRelationDiagnosticTest.AssertRecords(form, body, records, label);

    // WeakerHead's result needs `q outlives r`, which no clause states, so it is its declaration's record (DECISIONS R4-M162), a
    // Binding-level record beside which an independent TransferRequired_Kd is lost until R7 (R4-M162's lost records; PLAN G56). Since
    // H5 the MIR decides and publishes its records directly (R5-M184, until A6's 2g-1), so the independent Loan conflict at `x = 2` is
    // kept beside it (c2bg, c2dg, c15). Each twin's head is well-formed, its conversion holds and it keeps the independent record.
    [Theory]
    [InlineData("c2bg", WeakerHead + OriginRelationDiagnosticTest.IndependentConflict + "    let g: " + WeakerTarget + " = f@move\n    return 0\n", "ComparisonLoanConflict_Kd x = 2; UnprovenOriginContract_Kd f@move; UnprovenOriginRelation_Kd ref/(ref/i32 during q) during r")]
    [InlineData("c2bg_c", StrongerHead + OriginRelationDiagnosticTest.IndependentConflict + "    let g: " + WeakerTarget + " = f@move\n    return 0\n", "ComparisonLoanConflict_Kd x = 2")]
    [InlineData("c2dg", UseWeaker + WeakerHead + OriginRelationDiagnosticTest.IndependentConflict + "    return use1(q, f@move)\n", "ComparisonLoanConflict_Kd x = 2; UnprovenOriginContract_Kd f@move; UnprovenOriginRelation_Kd ref/(ref/i32 during q) during r")]
    [InlineData("c2dg_c", UseWeaker + StrongerHead + OriginRelationDiagnosticTest.IndependentConflict + "    return use1(q, f@move)\n", "ComparisonLoanConflict_Kd x = 2")]
    [InlineData("c2_fnvalue_converted_weaker", WeakerHead + "    let g: " + WeakerTarget + " = f\n    let o = g()\n    return 0\n", "UnprovenOriginContract_Kd f; UnprovenOriginRelation_Kd ref/(ref/i32 during q) during r")]
    [InlineData("c2_fnvalue_converted_weaker_c", StrongerHead + "    let g: " + WeakerTarget + " = f\n    let o = g()\n    return 0\n", "TransferRequired_Kd f")]
    [InlineData("c15", WeakerHead + OriginRelationDiagnosticTest.IndependentConflict + "    let t: (" + WeakerTarget + ", i32) = (f@move, 1)\n    return 0\n", "ComparisonLoanConflict_Kd x = 2; UnprovenOriginContract_Kd f@move; UnprovenOriginRelation_Kd ref/(ref/i32 during q) during r")]
    [InlineData("c15_c", StrongerHead + OriginRelationDiagnosticTest.IndependentConflict + "    let t: (" + WeakerTarget + ", i32) = (f@move, 1)\n    return 0\n", "ComparisonLoanConflict_Kd x = 2")]
    public void AnIllFormedHeadLosesTheIndependentRecordUntilH11(string form, string body, string records)
        => OriginRelationDiagnosticTest.AssertRecords(form, body, records, null);

    // PLAN G404 (SPEC 10.7, 15.3.7; DECISIONS BU-93): a Closure's or a Function Type's whole-contract comparison, at a conversion and
    // in a Callable proof, is judged at its use with the use's premises, as a Function value's is (nest2_c): a member Origin that a
    // clause relates (one1, `b outlives a`), a member and the Closure's own well-formedness each related by one of two clauses (two2), an
    // invariant member equal through two clauses (uniq2), the Closure converted at an argument after selection (arg2) and a Function
    // Type proven Callable at a Type argument (cal2) are valid. Equality by one clause (eq2) holds without premises. two2_n and uniq2_n are
    // valid too (the owner's O-802 (A), SPEC 15.3.7): the Closure's per-call input is bounded by its input's well-formedness, which the
    // comparison's solve reads (RR-1 c2 commit 3), and so is cal2_n's Function Type in its Callable proof, a nested comparison, which
    // solves as a root does (RR-1 c2 commit 3b). The holder's T has an omitted outer Origin t whose only relation is its own layer's, so t has no
    // candidate (SPEC 15.3.6, the owner's O-984 (A)); the comparison's per-call input then takes t and its own well-formedness a as recorded,
    // (t and a), never leaving t out: a contract comparison's variable is no variable of the local's declaration (15.3.6's exclusion, 15.3.7;
    // RS-7f c1b-1 round 7). So cal2_n and its smallest form cal2_min, and the same Constraint at a call over a Function Type (cal2_gen) or a
    // Closure (cal2_clo), are valid; without `b outlives a` each is not (the _none rows). So is a Function value's at a conversion (b1-st-i, rr1c2/fix2/b1/; b1-st-v adds
    // `b outlives e`): its per-call input is solved as the meet of e and b, its own input's well-formedness among the bounds (O-802 (A),
    // k-owner/owner-answers-o802.md), a gain of RR-1 c2's 3b that dev refuses. The invalid twins lack a clause the relation needs (one1_n,
    // two2_none).
    // An inferred parameter's Function Type, identical to the required one, keeps its condition, its result's well-formedness at the use
    // (pnest1, as ResultPremiseTest's n1a at the root; dev: a fact-less UnprovenConstraint_Kd at the call); a `static` argument proves it
    // (pnest1_c).
    [Theory]
    [InlineData("one1", OuterHead + BOutlivesA + OuterLet, "")]
    [InlineData("one1_n", OuterHead + "    origin a outlives b\n" + OuterLet, "UnprovenOriginContract_Kd " + OuterClosure)]
    [InlineData("two2", InnerHead + BothWays + InnerLet, "")]
    [InlineData("two2_n", InnerHead + BOutlivesA + InnerLet, "")]
    [InlineData("two2_none", InnerHead + InnerLet, "UnprovenOriginContract_Kd " + InnerClosure)]
    [InlineData("eq2", InnerHead + "    origin a == b\n" + InnerLet, "")]
    [InlineData("uniq2", UniqHead + BothWays + UniqLet, "")]
    [InlineData("uniq2_n", UniqHead + BOutlivesA + UniqLet, "")]
    [InlineData("arg2", ValueRun + InnerHead + BothWays + "    return run(" + InnerClosure + ", w)\n", "")]
    [InlineData("cal2", CallableHolder + InnerHead + BothWays + InnerHolder, "")]
    [InlineData("cal2_n", CallableHolder + InnerHead + BOutlivesA + InnerHolder, "")]
    [InlineData("cal2_min", CallableHolder + "func k(x: ref/i32 during b, y: ref/i32 during a) -> i32\n" + BOutlivesA + InnerHolder, "")]
    [InlineData("cal2_min_none", CallableHolder + "func k(x: ref/i32 during b, y: ref/i32 during a) -> i32\n" + InnerHolder, "UnprovenConstraint_Kd H<(ref/(ref/i32 during a)) -> i32, ref/(ref/i32 during b)>")]
    [InlineData("cal2_gen", "func use<F, T>(f: F, t: Option<T>) -> i32\n    F is Callable<(T) -> i32>\n    return 0\n" + "func k(h: (ref/(ref/i32 during a)) -> i32, x: ref/i32 during b, y: ref/i32 during a) -> i32\n" + BOutlivesA + "    let o: Option<ref/(ref/i32 during b)> = .None\n" + "    return use(h@move, o)\n", "")]
    [InlineData("cal2_gen_none", "func use<F, T>(f: F, t: Option<T>) -> i32\n    F is Callable<(T) -> i32>\n    return 0\n" + "func k(h: (ref/(ref/i32 during a)) -> i32, x: ref/i32 during b, y: ref/i32 during a) -> i32\n" + "    let o: Option<ref/(ref/i32 during b)> = .None\n" + "    return use(h@move, o)\n", "UnprovenConstraint_Kd h@move")]
    [InlineData("cal2_clo", "func use<F, T>(f: F, t: Option<T>) -> i32\n    F is Callable<(T) -> i32>\n    return 0\n" + "func k(x: ref/i32 during b, y: ref/i32 during a) -> i32\n" + BOutlivesA + "    let o: Option<ref/(ref/i32 during b)> = .None\n" + "    let c = func (p: ref/(ref/i32 during a)) -> i32 => 0\n    return use(c, o)\n", "")]
    [InlineData("cal2_clo_none", "func use<F, T>(f: F, t: Option<T>) -> i32\n    F is Callable<(T) -> i32>\n    return 0\n" + "func k(x: ref/i32 during b, y: ref/i32 during a) -> i32\n" + "    let o: Option<ref/(ref/i32 during b)> = .None\n" + "    let c = func (p: ref/(ref/i32 during a)) -> i32 => 0\n    return use(c, o)\n", "UnprovenConstraint_Kd c")]
    [InlineData("b1-st-i", "func f(h: (ref/(ref/i32 during b)) -> i32, x: ref/i32 during b, y: ref/i32 during d, w: ref/i32 during e) -> i32\n    origin d outlives b\n    let g: (ref/(ref/i32 during d) during e) -> i32 = h@move\n    return 0\n", "")]
    [InlineData("b1-st-v", "func f(h: (ref/(ref/i32 during b)) -> i32, x: ref/i32 during b, y: ref/i32 during d, w: ref/i32 during e) -> i32\n    origin d outlives b\n    origin b outlives e\n    let g: (ref/(ref/i32 during d) during e) -> i32 = h@move\n    return 0\n", "")]
    [InlineData("pnest1", NestedClauseHead + "func host() -> i32\n    let a = 1\n    return k(a@ref, func [] (g) => 5)\n", "UnprovenOriginContract_Kd func [] (g) => 5; UnprovenOriginRelation_Kd Option<T during q>")]
    [InlineData("pnest1_c", NestedClauseHead + "func host(s: ref/i32 during static) -> i32\n    return k(s, func [] (g) => 5)\n", "UnprovenOriginRelation_Kd Option<T during q>")]
    public void AClosuresContractIsJudgedWithItsUsesPremises(string form, string body, string records)
        => OriginRelationDiagnosticTest.AssertRecords(form, body, records, null);

    // G1128 (SPEC 10.8 as revised, 15.3.5, 15.3.6; G147 rulings 52, 59): an anonymous function's written parameter Type is a binding at
    // the polarity of its position in the parameter Type that holds the slot, in `f: (T) -> i32` a Function Type's parameter (-1): the
    // Closure's `a` is a lower bound of T's inner Origin and `w`'s `b` an upper bound. The header is T's first binding in arg2_n and
    // arg2_nn and its second in arg2_n-sw and arg2_nn-sw (a second one is recorded since ruling 59; before, it was dropped, so the -sw
    // rows held at any polarity). At both the variable is invariant, and without a proven equality it takes the covariant candidate
    // `b`, checked against `a`. Without a clause that check is the one record, `b outlives a` (arg2_nn, arg2_nn-sw; with the header
    // recorded as an upper bound it read `(b and a) outlives a`). With `b outlives a` T is `ref/(ref/i32 during b) during w` (arg2_n,
    // arg2_n-sw, valid by SPEC 15.3.7: the Closure's per-call input is bounded by its input's well-formedness), which the Closure's
    // comparison's solve reads (the owner's O-802 (A), RR-1 c2 commit 3; before it, that well-formedness, `a outlives w`, was judged at
    // the per-call input, one record in both orders).
    [Theory]
    [InlineData("arg2_n", ValueRun + InnerHead + BOutlivesA + "    return run(" + InnerClosure + ", w)\n", "", null)]
    [InlineData("arg2_n-sw", ValueRunSwapped + InnerHead + BOutlivesA + "    return run2(w, " + InnerClosure + ")\n", "", null)]
    [InlineData("arg2_nn", ValueRun + InnerHead + "    return run(" + InnerClosure + ", w)\n", "UnprovenOriginContract_Kd " + InnerClosure, InnerBOutlivesA)]
    [InlineData("arg2_nn-sw", ValueRunSwapped + InnerHead + "    return run2(w, " + InnerClosure + ")\n", "UnprovenOriginContract_Kd " + InnerClosure, InnerBOutlivesA)]
    public void AClosuresWrittenParameterBoundsTheSlotAtItsPolarity(string form, string body, string records, string? label)
        => OriginRelationDiagnosticTest.AssertRecords(form, body, records, label);

    // G1128 (SPEC 10.8 as revised: traversal order never chooses a solution; 10.5.4; G147 ruling 59): a known signature's binding of a
    // slot, an anonymous function's written header (hr, dn, dq: its result, or a parameter of its parameter at +1) or the signature an
    // `F` slot's Callable Constraint gives an anonymous function or a typed value there (cf-anon, cf-t: InferCallableSignature), bounds
    // the slot whether it is the slot's first binding or a later one. T meets the header's `a` and s's `b`, `ref/i32 during (a and b)`,
    // in both orders (before ruling 59 a later known-signature binding was dropped, so T was s's Type alone and the -sw forms and cf-t
    // were rejected: dev rejected them too, as NoApplicableOverload_Kd). dn and dn-t take the binding two reversals deep (ruling 52's composition: ba2365da9 rejected dn). The invalid twins return T `during a`, which needs
    // `b outlives a` (hr-ret-n, cf-ret-n, each order); under `uniq/T` T's Origin is b's, checked against the header's `a` (dq, dq-sw), and
    // `origin a outlives b` proves it (dq-c, dq-c-sw).
    [Theory]
    [InlineData("hr", HeaderResultFirst + TwoInputsHead + "    return hr(" + HeaderResult + ", b)\n", "", null)]
    [InlineData("hr-sw", HeaderResultSecond + TwoInputsHead + "    return rh(b, " + HeaderResult + ")\n", "", null)]
    [InlineData("hr-ret-f", HeaderResultFirstT + MetHead + "    return hr(" + HeaderResult + ", b)\n", "", null)]
    [InlineData("hr-ret", HeaderResultSecondT + MetHead + "    return rh(b, " + HeaderResult + ")\n", "", null)]
    [InlineData("hr-ret-n-f", HeaderResultFirstT + AHead + "    return hr(" + HeaderResult + ", b)\n", "UnprovenOriginRelation_Kd hr(" + HeaderResult + ", b)", RequiresBOutlivesA)]
    [InlineData("hr-ret-n", HeaderResultSecondT + AHead + "    return rh(b, " + HeaderResult + ")\n", "UnprovenOriginRelation_Kd rh(b, " + HeaderResult + ")", RequiresBOutlivesA)]
    [InlineData("dn", DeepFirst + TwoInputsHead + "    return dn(" + DeepHeader + ", b)\n", "", null)]
    [InlineData("dn-sw", DeepSecond + TwoInputsHead + "    return nd(b, " + DeepHeader + ")\n", "", null)]
    [InlineData("dn-t", DeepFirst + TwoInputsHead + DeepTyped + "    return dn(c@move, b)\n", "", null)]
    [InlineData("dn-t-sw", DeepSecond + TwoInputsHead + DeepTyped + "    return nd(b, c@move)\n", "", null)]
    [InlineData("dq", DeepUniqFirst + UniqPairHead + "    return dq(" + DeepHeader + ", q)\n", "UnprovenOriginContract_Kd " + DeepHeader, DeepAOutlivesB)]
    [InlineData("dq-sw", DeepUniqSecond + UniqPairHead + "    return qd(q, " + DeepHeader + ")\n", "UnprovenOriginContract_Kd " + DeepHeader, DeepAOutlivesB)]
    [InlineData("dq-c", DeepUniqFirst + UniqPairHead + "    origin a outlives b\n    return dq(" + DeepHeader + ", q)\n", "", null)]
    [InlineData("dq-c-sw", DeepUniqSecond + UniqPairHead + "    origin a outlives b\n    return qd(q, " + DeepHeader + ")\n", "", null)]
    [InlineData("cf-anon", CallableFirst + CallableHead + "    return cf(" + CallableResult + ", b)\n", "", null)]
    [InlineData("cf-anon-sw", CallableSecond + CallableHead + "    return fc(b, " + CallableResult + ")\n", "", null)]
    [InlineData("cf-t", CallableFirst + CallableHead + "    return cf(x@move, b)\n", "", null)]
    [InlineData("cf-t-sw", CallableSecond + CallableHead + "    return fc(b, x@move)\n", "", null)]
    [InlineData("cf-ret-n", CallableFirstT + AHead + "    return cfr(" + CallableResult + ", b)\n", "UnprovenOriginRelation_Kd cfr(" + CallableResult + ", b)", RequiresBOutlivesA)]
    [InlineData("cf-ret-n-sw", CallableSecondT + AHead + "    return fcr(b, " + CallableResult + ")\n", "UnprovenOriginRelation_Kd fcr(b, " + CallableResult + ")", RequiresBOutlivesA)]
    public void AKnownSignaturesBindingBoundsTheSlotInEveryOrder(string form, string body, string records, string? label)
        => OriginRelationDiagnosticTest.AssertRecords(form, body, records, label);

    // PLAN G404 (DECISIONS BU-93, R4-M162): a nested Function Type identical to the required one keeps its implementation's condition,
    // so the Closure records UnprovenOriginContract_Kd, a Binding-level relation record. The old ownership analysis stops beside that
    // record (PLAN G56's owner-accepted limit, R4-M162's lost records), so before H5 these independent records were lost: the let
    // annotation's UnprovenOriginRelation_Kd (pl_n at 8:19, p3_n at 8:20), that one and the Closure parameter annotation's (pl_n_written
    // at 8:19 and 8:66), and the second `v@move`'s MovedPlace_Kd at 10:13 with the annotation's UnprovenOriginRelation_Kd at 11:19
    // (pmv_let). Since the MIR decides acceptance (H5) its records are published beside Binding's (R6-check H3-2, DECISIONS R5-M184), so
    // they stay (SPEC 23.1.2; class 1r), each pinned at its site with the Closure's record (`sites`, line:column). A non-identical form
    // already recorded only the Closure (pl_nonid).
    [Theory]
    [InlineData("pl_n", NestedLet + "func [] (g) => 5\n    return 0\n", "UnprovenOriginContract_Kd func [] (g) => 5; UnprovenOriginRelation_Kd Option<T during s>", "UnprovenOriginContract_Kd 8:48; UnprovenOriginRelation_Kd 8:19")]
    [InlineData("p3_n", NestedT + NestedHost + "    let f: ((() -> Option<T during s>) -> i32) -> i32 = func [] (h) => 5\n    return 0\n", "UnprovenOriginContract_Kd func [] (h) => 5; UnprovenOriginRelation_Kd Option<T during s>", "UnprovenOriginContract_Kd 8:57; UnprovenOriginRelation_Kd 8:20")]
    [InlineData("pl_n_written", NestedLet + NestedWritten + "\n    return 0\n", "UnprovenOriginContract_Kd " + NestedWritten + "; UnprovenOriginRelation_Kd Option<T during s>; UnprovenOriginRelation_Kd Option<T during s>", "UnprovenOriginContract_Kd 8:48; UnprovenOriginRelation_Kd 8:19; UnprovenOriginRelation_Kd 8:66")]
    [InlineData("pmv_let", NestedT + NestedHost + "    var v = [1, 2]\n    let m = v@move\n    let n = v@move\n    let f: (() -> Option<T during s>) -> i32 = func [] (g) => 5\n    return 0\n", "MovedPlace_Kd v; UnprovenOriginContract_Kd func [] (g) => 5; UnprovenOriginRelation_Kd Option<T during s>", "MovedPlace_Kd 10:13; UnprovenOriginContract_Kd 11:48; UnprovenOriginRelation_Kd 11:19")]
    public void ANestedIdenticalContractKeepsTheIndependentRecords(string form, string body, string records, string sites)
    {
        OriginRelationDiagnosticTest.AssertRecords(form, body, records, null);
        Assert.Equal($"{form}: {sites}", $"{form}: {Sites(body + Main)}");
    }

    // PLAN G418 (SPEC 23.1.2, 10.7, 15.6.1; DECISIONS BU-96, BU-93): a Closure argument whose contract fails after selection is its own
    // record (UnprovenOriginContract_Kd), and the call still judges its clauses over the selected solution, which the Closure's verdict
    // does not enter: k's clause record at `s` stays beside it for a nested identical Function Type (pk_noclause, written in
    // pk_noclause_int), a non-identical one (pk_nonid) and a body TypeMismatch (pk_tm), and a body-local input refutes it (pk_local). A
    // `static` input proves the clause (pk_static, valid; pk_static_nonid keeps only the Closure's annotation record). pk_noclause_int's
    // annotation record at `Option<T during s>` is the Closure's own (DECISIONS R5-M184). Neither completion stops at a failed part:
    // a contextual Case beside the Closure (s_first_q, t_none; r_case's failed `.Some(undefinedName)` keeps the Closure's own record),
    // a second Closure (r_two) and another input's fit (r_fit) keep theirs. A clause located at the failed Closure is published with its
    // record (pk_first). PLAN G464 (SPEC 15.6.1, 15.3.4, 15.6.4 step 3): a nested signature's inputs are its premises, proven at its
    // calls, and its result is judged where it is written, so no use forms either: a Function value argument over a nested input or
    // result (g464v, g464v2), a Type slot bound to its Type (g464u, g464u2) and a Case payload (g464e) are valid, as through a value
    // (g464vv), beside an input premise (g464s) and in a local annotation (g464l); g464 keeps host's record at its written
    // `Option<T during s>` and k's clause record at `s`, and the call's UnprovenConstraint_Kd that restated the first goes (DECISIONS
    // Q13, rule W); a value call proves its input (g464c: its UnprovenOriginRelation_Kd at `.None`, which carries the call's instantiated
    // input, so its UnprovenConstraint_Kd, the same clause's second record there, goes: PLAN G1278, G1278-A, Q13, F-2, as r4 below).
    // A Case construction is a call (PLAN G418 (2)): after a failed payload it still judges its Constraints over the solution it fixed,
    // so its own UnprovenConstraint_Kd stays beside the payload's record where it infers an Origin (c_closure, c_first, the inner one of
    // c_nested); where the expected Type fixes every Origin (r4, r4v, c_expected and the no-failure twin r4n) it carries that Type and
    // its record, which restated the annotation's relation, goes (PLAN G1278, G1278-A, Q13; F's G1278-5 C3), and a Refuted
    // `X is Copy` is UnsatisfiedConstraint_Kd (c_constraint2). The construction still forms no result, so c_dep's TypeMismatch at `e`
    // stays lost (PLAN G495); a waiting callable's failure (r7) stops before the solution is fixed and judges no Constraint. The owner's
    // O-835 (A) (SPEC 15.3.6): the callee's or the enum's own `origin q outlives static` (k's, k2's, k4's, k7's, E's, W's; T stands only
    // in a nested signature's input, which fixes nothing) makes the call's or Case's q `static`, so in pk_noclause, pk_noclause_int,
    // pk_nonid, pk_tm, pk_local, pk_first, s_first_q, t_none, r_case, r_two, c_closure, c_first, c_nested, c_constraint2, c_value and c_dep
    // the Closure's or value's part fits it, its UnprovenOriginContract_Kd goes and the call's or Case's UnprovenConstraint_Kd moves to the
    // argument's fit (s, t, a@ref): one record per failure (DECISIONS Q13). A call's fit relates that clause (CallFitRow); a Case
    // payload's relates none (class 4, PLAN row pending). c_dep's construction now forms its result, so its TypeMismatch at `e` is
    // recorded (PLAN G495's loss gone).
    [Theory]
    [InlineData("pk_noclause", NestedClauseK + "    return k(s, func [] (g) => 5)\n", "UnprovenOriginRelation_Kd s")]
    [InlineData("g464", ClauseK + "func host(s: ref/i32, h: (() -> Option<T during s>) -> i32) -> i32\n    return k(s, h@move)\n", "UnprovenOriginRelation_Kd Option<T during s>; UnprovenOriginRelation_Kd s")]
    [InlineData("g464v", NestedInputK + NestedInputHost + "    return k(s, h@move)\n", "")]
    [InlineData("g464v2", NestedT + "func k(q: ref/i32, f: (Option<T during q>) -> Option<T during q>) -> i32\n    return 0\n\n" + NestedBothHost + "    return k(s, h@move)\n", "")]
    [InlineData("g464vv", NestedInputK + NestedInputHost + "    let g = k\n    return g(s, h@move)\n", "")]
    [InlineData("g464s", NestedInputK + "func host(s: ref/i32, h: (Option<T during s>) -> i32, o: Option<T during s>) -> i32\n    return k(s, h@move)\n", "")]
    [InlineData("g464u", SlotK + NestedInputHost + "    return ku(s, h@move)\n", "")]
    [InlineData("g464u2", SlotK + NestedBothHost + "    return ku(s, h@move)\n", "")]
    [InlineData("g464l", NestedT + NestedInputHost + "    let g: (Option<T during s>) -> i32 = h@move\n    return 0\n", "")]
    [InlineData("g464c", NestedT + NestedInputHost + "    return h(.None)\n", "UnprovenOriginRelation_Kd .None")]
    [InlineData("g464e", NestedT + "enum E {q}\n    C(ref/i32 during q, (Option<T during q>) -> i32)\n    N\n\n" + NestedInputHost + "    let e = E.C(s, h@move)\n    return 0\n", "")]
    [InlineData("pk_noclause_int", NestedClauseK + "    return k(s, " + NestedWritten + ")\n", "UnprovenOriginRelation_Kd Option<T during s>; UnprovenOriginRelation_Kd s")]
    [InlineData("pk_nonid", ClauseK + "func host(s: ref/i32, t: ref/i32 during static) -> i32\n    return k(s, func [] (g: () -> Option<T during t>) -> i32 => 5)\n", "UnprovenOriginRelation_Kd s")]
    [InlineData("pk_tm", NestedClauseK + "    return k(s, func [] (g) => true)\n", "TypeMismatch_Kd true; UnprovenOriginRelation_Kd s")]
    [InlineData("pk_local", ClauseK + "func host() -> i32\n    let a = 1\n    return k(a@ref, func [] (g) => 5)\n", "UnsatisfiedOriginRelation_Kd a@ref")]
    [InlineData("pk_static", ClauseK + "func host(s: ref/i32 during static) -> i32\n    return k(s, func [] (g) => 5)\n", "")]
    [InlineData("pk_static_nonid", ClauseK + "func host(s: ref/i32 during static, t: ref/i32) -> i32\n    return k(s, func [] (g: () -> Option<T during t>) -> i32 => 5)\n", "UnprovenOriginRelation_Kd Option<T during t>")]
    [InlineData("s_first_q", NestedT + "func k7(q: ref/i32, o: Option<i32>, " + NestedF + ClauseTail + "    return k7(s, .Some(1), func [] (g) => 5)\n", "UnprovenOriginRelation_Kd s")]
    [InlineData("t_none", NestedT + "func k7(o: Option<i32>, q: ref/i32, " + NestedF + ClauseTail + "    return k7(.None, s, func [] (g) => 5)\n", "UnprovenOriginRelation_Kd s")]
    [InlineData("r_case", NestedT + "func k7(o: Option<i32>, q: ref/i32, " + NestedF + ClauseTail + "    return k7(.Some(undefinedName), s, func [] (g) => 5)\n", "UnprovenOriginRelation_Kd s; UnresolvedBinding_Kd undefinedName")]
    [InlineData("r_two", NestedT + "func k2(q: ref/i32, " + NestedF + ", e: (() -> Option<T during q>) -> i32" + ClauseTail + "    return k2(s, func [] (g) => 5, func [] (g) => 6)\n", "UnprovenOriginRelation_Kd s")]
    [InlineData("r_fit", NestedT + "func k3(q: ref/i32, " + NestedF + ", r: ref/i32 during static) -> i32\n    return 0\n\n" + NestedHost + "    return k3(s, func [] (g) => 5, s)\n", "UnprovenOriginContract_Kd func [] (g) => 5; UnprovenOriginRelation_Kd Option<T during q>; UnprovenOriginRelation_Kd s")]
    [InlineData("pk_first", NestedT + "func k4(" + NestedF + ", q: ref/i32" + ClauseTail + "    return k4(func [] (g) => 5, s)\n", "UnprovenOriginRelation_Kd s")]
    [InlineData("c_closure", CaseE + NestedHost + "    let e = E.C(s, func [] (g) => 5)\n    return 0\n\n", "UnprovenOriginRelation_Kd s")]
    [InlineData("c_first", CaseE + NestedHost + "    let e = E.D(func [] (g) => 5, s)\n    return 0\n\n", "UnprovenOriginRelation_Kd s")]
    [InlineData("c_constraint2", CaseW + "func host(s: ref/i32 during static, t: ref/i32) -> i32\n    let w = W.C(\"text\", t, func [] (g) => 5)\n    return 0\n\n", "UnprovenOriginRelation_Kd t; UnsatisfiedConstraint_Kd W.C(\"text\", t, func [] (g) => 5)")]
    // R7-O1 H (Q13 rule 3, the Middle's (iii)): the closure's contract record (T's well-formedness, `r outlives static`), as c_closure has
    // it, which the failed annotation fit's node hid.
    [InlineData("r4", CaseE + CaseRHost + "    let e: E during r = E.C(s, func [] (g) => 5)\n    return 0\n\n", "UnprovenOriginContract_Kd func [] (g) => 5; UnprovenOriginRelation_Kd E during r; UnprovenOriginRelation_Kd s")]
    [InlineData("r4v", CaseE + "func host(s: ref/i32, r: ref/i32, h: (() -> Option<T during r>) -> i32) -> i32\n    let e: E during r = E.C(s, h@move)\n    return 0\n\n", "UnprovenOriginRelation_Kd E during r; UnprovenOriginRelation_Kd Option<T during r>; UnprovenOriginRelation_Kd s")]
    [InlineData("r4n", CaseE + CaseRHost + "    let e: E during r = E.N\n    return 0\n\n", "UnprovenOriginRelation_Kd E during r")]
    [InlineData("r4b", CaseE + "func host(s: ref/i32, r: ref/i32 during static) -> i32\n    let e: E during r = E.C(s, func [] (g) => 5)\n    return 0\n\n", "UnprovenOriginRelation_Kd s")]
    [InlineData("r4c", CaseE + "func host(s: ref/i32 during static, r: ref/i32 during static) -> i32\n    let e: E during r = E.D(func [] (g) => 5, s)\n    return 0\n\n", "")]
    [InlineData("c_value", CaseE + "func host(s: ref/i32, h: (() -> Option<T during s>) -> i32) -> i32\n    let e = E.C(s, h@move)\n    return 0\n\n", "UnprovenOriginRelation_Kd Option<T during s>; UnprovenOriginRelation_Kd s")]
    [InlineData("c_ok", CaseE + "func host(s: ref/i32 during static) -> i32\n    let e = E.C(s, func [] (g) => 5)\n    return 0\n\n", "")]
    [InlineData("c_static_nonid", CaseE + "func host(s: ref/i32 during static, t: ref/i32) -> i32\n    let e = E.C(s, func [] (g: () -> Option<T during t>) -> i32 => 5)\n    return 0\n\n", "UnprovenOriginRelation_Kd Option<T during t>")]
    [InlineData("c_dep", CaseE + NestedHost + "    let e = E.C(s, func [] (g) => 5)\n    let n: i32 = e\n    return 0\n\n", "TypeMismatch_Kd e; UnprovenOriginRelation_Kd s")]
    [InlineData("r7", "enum Holder<F>\n    F is Callable<() -> i32>\n    H(F)\n    N\n\nfunc host() -> i32\n    let h = Holder.H(func [] () => true)\n    return 0\n\n", "TypeMismatch_Kd true")]
    [InlineData("c_nested", CaseE + NestedHost + "    let o = Option.Some(E.C(s, func [] (g) => 5))\n    return 0\n\n", "UnprovenOriginRelation_Kd s")]
    [InlineData("c_expected", CaseE + "func host(s: ref/i32 during static, t: ref/i32) -> i32\n    let e: E during t = E.C(s, func [] (g) => 5)\n    return 0\n\n", "UnprovenOriginContract_Kd func [] (g) => 5; UnprovenOriginRelation_Kd E during t")]
    public void AFailedClosureContractKeepsTheCallsClauseRecords(string form, string body, string records)
        => OriginRelationDiagnosticTest.AssertRecords(form, body, records, null);

    // PLAN G494 (SPEC 10.5.1, 10.5.4, 7.7.4, 15.6.4 steps 1-3): a value call completes its waiting parts and erases its callables at its
    // instantiated parameters, after solving the callee's Origins, as a named call does after selection; no Type of the caller names the
    // callee's own `q`. Valid at a generic instance (gv), a method value (mv), a Function Item (fi, k3), a Closure value (cl) and an
    // anonymous function, also without a clause (v8: `(ref/i32 during q) -> i32` at a free `s`) and through a join of Items (vj); dev
    // crashed (InternalInvariant_Kd) on v_fi_ok, gv_fi_ok, mv_fi_ok, v3_ok and vcl2_ok. A written header keeps only its own annotation
    // record (v_static_nonid, as pk_static_nonid). An erasure is decided once, under the use's premises (r04_cvprem: the caller's clause
    // admits a Closure value; dev crashed). The invalid twins keep their records, now over `s`, and beside a failed fit k's clause
    // record at `s` too. Rule W (unit 2): a failed or misfitting part is a wildcard, so the solve, the other fits and the clauses are
    // judged (w04, w12, w17), an anonymous body's record stays (vd, vd3), and an erasure over a q whose only evidence failed keeps only
    // the record it rests on (vfb: board D-822's B1, the one contract entry compares the Item with the call's region for q as the
    // call's Origin, which the fit bounds, where the premise-free arm reported a dependent Contract; DECISIONS BU-115's sentence on
    // vfb_bad superseded); of two acquisitions the call records the evidence part's, as its named twin does
    // (r17). PLAN G504 (SPEC 10.5.1, 14.9.2): a Tuple, array or nested Tuple argument and a join its call classifies wait for the solve,
    // which reads their typed parts at their positions (the rows, DECISIONS BU-104), so their waiting parts are completed at the
    // instantiated parameter: valid through Items, an anonymous function, a Closure value, Items with different Origin rows (x05) and a
    // typed part that is q's only evidence (x09); the invalid twins' records name `s`, not the callee's `q`, and a borrow the result
    // retains through such a Tuple is the MIR's Loan conflict (a03). A waiting Case (x01) and a join whose anonymous source is
    // checked at the instantiated parameter Type (x04, SPEC 14.9.2 step 1, 10.5.1; DECISIONS R7-M212) are guards. A join source's erasure is decided once, under
    // the use's premises (ErasureFits): Closure values admitted only by the caller's clause are valid at a value and a named call (y02c,
    // y02cn; fcd84d01e and the base crashed), and with the clause reversed the record is at `cb` (z01). PLAN G584 (SPEC 5.7 Fits,
    // 10.5.1, 15.6.4 steps 1-2): a Literal waits too, so a `null` at a raw layer stating the callee's Origin takes the instantiated
    // Origin, not the callee's own atom: valid alone, in a join, through a parameter, at a `uniq/u8` target, at a generic Item, beside a
    // borrowed literal and beside a borrow kk is written after (the base: a located Unsupported_Kd at the `null`). The written and read
    // twins, which kept their direct twins' Loan records while rule A retained `put`'s arguments in `spare`, are valid with them from
    // B1a: `spare` is a `raw/u8` stating no Origin, which retains nothing (S1-h12, S2-h2/h3), so it keeps neither kk's Loan nor its own
    // borrow's. From raw C C1b-2b the callee's raw layer stating its Origin is one InvalidOriginBinding_Kd (S1-h44), so each G584 row is
    // I (V -> I under plan I11), its records resting on the failed parameter Type dependent (SPEC 23.1.2): the call's
    // UnprovenConstraint_Kd where a Value call reads the callee, and no mismatch of the numeric literal.
    // A borrowed literal beside an argument at the caller's fixed Origin keeps its temporary's bound (SPEC 10.2 row 2, PLAN G585's
    // AddTemporaryBound): valid with its result read inside the statement, the direct twin's Loan conflict when kept past it, the
    // literal second (fixed) or first (fixed_first).
    // PLAN G942: a q only a waiting part names in its Function Type opens, so x04, x01, v8d, vc, gv and mv name its 15.3.6 value (s and the call).
    // The owner's O-835 (A) (SPEC 15.3.6): k's, kk's and m's own `origin q outlives static` makes q `static` in vc_closure, gv_bad, mv_bad
    // and v_fi, so the waiting part fits it and their one failure is s's fit (the part's UnprovenOriginContract_Kd before: -1 each,
    // DECISIONS Q13); a value call's fit relates no clause (class 4, PLAN row pending).
    [Theory]
    [InlineData("v_ok", ClauseK + StaticHost + "    let g = k\n    return g(s, func [] (x) => 5)\n", "", null)]
    [InlineData("v_fi_ok", ClauseK + Hf + StaticHost + "    let g = k\n    return g(s, hf)\n", "", null)]
    [InlineData("gv_ok", GenericK + StaticHost + "    let g = kk<i32>\n    return g(s, func [] (x) => 5)\n", "", null)]
    [InlineData("gv_fi_ok", GenericK + Hf + StaticHost + "    let g = kk<i32>\n    return g(s, hf)\n", "", null)]
    [InlineData("mv_ok", MethodK + "func host(h: ref/H, s: ref/i32 during static) -> i32\n    let g = H.m\n    return g(h, s, func [] (x) => 5)\n", "", null)]
    [InlineData("mv_fi_ok", MethodK + Hf + "func host(h: ref/H, s: ref/i32 during static) -> i32\n    let g = H.m\n    return g(h, s, hf)\n", "", null)]
    [InlineData("v3_ok", PlainK + StaticHost + "    let g = k3\n    return g(s, h3)\n", "", null)]
    [InlineData("v8b_ok", PlainK + NestedHost + "    let g = k3\n    return g(s, h4)\n", "", null)]
    [InlineData("v8c_ok", PlainK + NestedHost + "    let g = k3\n    return g(s, func [] (x) => 5)\n", "", null)]
    [InlineData("vcl_ok", PlainK + NestedHost + "    let c = func [] (x: ref/i32) -> i32 => 5\n    let g = k3\n    return g(s, c)\n", "", null)]
    [InlineData("vcl2_ok", PlainK + StaticHost + "    let c = func [] (x: ref/i32 during static) -> i32 => 5\n    let g = k3\n    return g(s, c)\n", "", null)]
    [InlineData("vj_ok", PlainK + "func host(s: ref/i32, c: bool) -> i32\n    let g = k3\n    return g(s, if c => h4 else => h4)\n", "", null)]
    [InlineData("r10b_join_same_bad", PlainK + "func host(s: ref/i32, c: bool) -> i32\n    let g = k3\n    return g(s, if c => h3 else => h3)\n", "UnprovenOriginContract_Kd if c => h3 else => h3", InputOverS)]
    [InlineData("r04_cvprem_ok", PlainK + PremiseHost + "    origin s outlives t\n" + PremiseClosure, "", null)]
    [InlineData("r04_cvprem_bad", PlainK + PremiseHost + PremiseClosure, "UnprovenOriginContract_Kd c", "the 1st parameter requires s outlives t, which is not proven")]
    [InlineData("v_static_nonid", ClauseK + "func host(s: ref/i32 during static, t: ref/i32) -> i32\n    let g = k\n    return g(s, func [] (x: () -> Option<T during t>) -> i32 => 5)\n", "UnprovenOriginRelation_Kd Option<T during t>", null)]
    [InlineData("vc_closure", NestedClauseK + "    let g = k\n    return g(s, func [] (x) => 5)\n", "UnprovenOriginRelation_Kd s", "requires s outlives static, which is not proven")]
    [InlineData("gv_bad", GenericK + NestedHost + "    let g = kk<i32>\n    return g(s, func [] (x) => 5)\n", "UnprovenOriginRelation_Kd s", "requires s outlives static, which is not proven")]
    [InlineData("mv_bad", MethodK + "func host(h: ref/H, s: ref/i32) -> i32\n    let g = H.m\n    return g(h, s, func [] (x) => 5)\n", "UnprovenOriginRelation_Kd s", "requires s outlives static, which is not proven")]
    [InlineData("v_fi", ClauseK + Hf + NestedHost + "    let g = k\n    return g(s, hf)\n", "UnprovenOriginRelation_Kd s", null)]
    [InlineData("v3_bad", PlainK + NestedHost + "    let g = k3\n    return g(s, h3)\n", "UnprovenOriginContract_Kd h3", InputOverS)]
    [InlineData("v8d_bad", PlainK + NestedHost + "    let g = k3\n    return g(s, func [] (x: ref/i32 during static) -> i32 => 5)\n", "UnprovenOriginContract_Kd func [] (x: ref/i32 during static) -> i32 => 5", "the 1st parameter requires (s and g(s, func [](x: ref/i32 during static) -> i32 => 5)) outlives static, which is not proven")]
    [InlineData("vcl_bad", PlainK + NestedHost + "    let c = func [] (x: ref/i32 during static) -> i32 => 5\n    let g = k3\n    return g(s, c)\n", "UnprovenOriginContract_Kd c", InputOverS)]
    [InlineData("vd_bad", "func kd(f: (i32) -> i32, q: ref/i32) -> i32 => 0\n\n" + NestedHost + "    let g = kd\n    return g(func [] (x) => undefinedName2, undefinedName)\n", "UnresolvedBinding_Kd undefinedName; UnresolvedBinding_Kd undefinedName2", null)]
    [InlineData("va_bad", ClosurePlace + "    return g(c, undefinedName)\n", "TransferRequired_Kd c; UnresolvedBinding_Kd undefinedName", null)]
    [InlineData("va2_bad", ClosurePlace + "    return g(c, s)\n", "TransferRequired_Kd c", null)]
    [InlineData("va3_bad", ClosurePlace + "    return g(c, true)\n", "NoApplicableOverload_Kd g(c, true); TransferRequired_Kd c", null)] // R7-E5 b2-else: a misfit reads its argument alone (SPEC 10.2, 23.1.2).
    [InlineData("r17_two_acq_bad", TwoAcquisitions, "TransferRequired_Kd c; TransferRequired_Kd values", null)]
    [InlineData("w04_cl", K6 + NestedHost + "    let g = k6\n    return g(s, undefinedName)\n", "UnprovenOriginRelation_Kd s; UnresolvedBinding_Kd undefinedName", null)]
    [InlineData("w12_fit", "func k9(q: ref/i32, f: (ref/i32) -> i32, x: ref/i32 during static) -> i32\n    origin q outlives static\n    return 0\n\nfunc hf2(x: ref/i32 during static) -> i32 => 5\n\n" + TwoHost + "    let g = k9\n    return g(s, hf2, p)\n", "UnprovenOriginContract_Kd hf2; UnprovenOriginRelation_Kd p; UnprovenOriginRelation_Kd s", null)]
    [InlineData("w17_case", "func k10(q: ref/i32, o: Option<i32>, x: ref/i32 during static) -> i32\n    origin q outlives static\n    return 0\n\n" + TwoHost + "    let g = k10\n    return g(s, .Some(undefinedName), p)\n", "UnprovenOriginRelation_Kd p; UnprovenOriginRelation_Kd s; UnresolvedBinding_Kd undefinedName", null)]
    [InlineData("vd3_bad", "func kd(f: (i32) -> i32, q: ref/i32) -> i32 => 0\n\n" + NestedHost + "    let g = kd\n    return g(func [] (x) => undefinedName2, true)\n", "NoApplicableOverload_Kd g(func [] (x) => undefinedName2, true); UnresolvedBinding_Kd undefinedName2", null)]
    [InlineData("vfb_bad", "func k5(f: (ref/i32 during q) -> i32, q: ref/i32) -> i32 => 0\nfunc h3(x: ref/i32 during static) -> i32 => 5\n\n" + NestedHost + "    let g = k5\n    return g(h3, undefinedName)\n", "UnresolvedBinding_Kd undefinedName", null)] // B1 (board D-822): h3's comparison holds with q's call region, its only evidence failed (rule W)
    [InlineData("vfb_s", "func k5(f: (ref/i32 during q) -> i32, q: ref/i32) -> i32 => 0\nfunc h3(x: ref/i32 during static) -> i32 => 5\n\n" + "func host(s: ref/i32, p: ref/i32) -> i32\n    origin s outlives static\n    let g = k5\n    return g(h3, s)\n", "", null)] // vfb_bad's valid twin (labels-delta.md, V): q = s, `s outlives static` a premise of host
    [InlineData("vfb_p", "func k5(f: (ref/i32 during q) -> i32, q: ref/i32) -> i32 => 0\nfunc h3(x: ref/i32 during static) -> i32 => 5\n\n" + "func host(s: ref/i32, p: ref/i32) -> i32\n    origin s outlives static\n    let g = k5\n    return g(h3, p)\n", "UnprovenOriginContract_Kd h3", null)] // vfb_bad's invalid twin (labels-delta.md, I): q = p, a valid argument, so h3's Contract is independent
    [InlineData("vt_ok", PlainK + TupleK + NestedHost + "    let g = kt\n    return g(s, (h4, 1))\n", "", null)]
    [InlineData("vtc_ok", PlainK + TupleK + NestedHost + "    let g = kt\n    return g(s, (func [] (x) => 5, 1))\n", "", null)]
    [InlineData("x08_tup_bad", PlainK + TupleK + NestedHost + "    let g = kt\n    return g(s, (h3, 1))\n", "UnprovenOriginContract_Kd h3", InputOverS)]
    [InlineData("r10_join_ok", PlainK + StaticJoinHost + "    let g = k3\n    return g(s, if c => h4 else => h3)\n", "", null)]
    [InlineData("r10_join_bad", PlainK + JoinHost + "    let g = k3\n    return g(s, if c => h4 else => h3)\n", "UnprovenOriginContract_Kd h3", InputOverS)]
    [InlineData("x01_opt_ok", PlainK + OptionK + NestedHost + "    let g = ko\n    return g(s, .Some(h4))\n", "", null)]
    [InlineData("x01_opt_bad", PlainK + OptionK + NestedHost + "    let g = ko\n    return g(s, .Some(h3))\n", "UnprovenOriginContract_Kd h3", "the 1st parameter requires (s and g(s, .Some(h3))) outlives static, which is not proven")]
    [InlineData("x02_arr_ok", PlainK + ArrayK + StaticHost + "    let g = ka\n    return g(s, [h4, h3])\n", "", null)]
    [InlineData("x02_arr_bad", PlainK + ArrayK + NestedHost + "    let g = ka\n    return g(s, [h4, h3])\n", "UnprovenOriginContract_Kd h3", InputOverS)]
    [InlineData("x03_nest_ok", PlainK + NestedTupleK + NestedHost + "    let g = kn\n    return g(s, ((h4, 1), 2))\n", "", null)]
    [InlineData("x03_nest_bad", PlainK + NestedTupleK + NestedHost + "    let g = kn\n    return g(s, ((h3, 1), 2))\n", "UnprovenOriginContract_Kd h3", InputOverS)]
    [InlineData("x04_jtw_ok", PlainK + JoinHost + "    let g = k3\n    return g(s, if c => h4 else => func [] (x) => 5)\n", "", null)]
    [InlineData("x04_jtw_bad", PlainK + JoinHost + "    let g = k3\n    return g(s, if c => h3 else => func [] (x) => 5)\n", "UnprovenOriginContract_Kd h3", "the 1st parameter requires (s and g(s, if c => h3\nelse => func [](x) => 5)) outlives static, which is not proven")] // PLAN G537's rest: h3 is its place's one typed part, so its static bounds q and q is s, as at r10_join_bad
    [InlineData("x05_jrow_ok", PlainK + "func host(a: ref/i32, s: ref/i32 during a, c: bool) -> i32\n" + LocalItem + "    return g(s, if c => ha else => h4)\n", "", null)]
    [InlineData("x05_jrow_bad", PlainK + "func host(a: ref/i32, s: ref/i32, c: bool) -> i32\n" + LocalItem + "    return g(s, if c => ha else => h4)\n", "UnprovenOriginContract_Kd ha", "the 1st parameter requires s outlives a, which is not proven")]
    [InlineData("x06_clo_ok", PlainK + TupleK + NestedHost + "    let cl = func [] (x: ref/i32) -> i32 => 5\n    let g = kt\n    return g(s, (cl, 1))\n", "", null)]
    [InlineData("x06_clo_bad", PlainK + TupleK + NestedHost + "    let cl = func [] (x: ref/i32 during static) -> i32 => 5\n    let g = kt\n    return g(s, (cl, 1))\n", "UnprovenOriginContract_Kd cl", InputOverS)]
    [InlineData("x09_tev_ok", PlainK + EvidenceTupleK + StaticHost + "    let g = kq\n    return g((s, h3))\n", "", null)]
    [InlineData("x09_tev_bad", PlainK + EvidenceTupleK + NestedHost + "    let g = kq\n    return g((s, h3))\n", "UnprovenOriginContract_Kd h3", InputOverS)]
    [InlineData("a03_tupw_loan_ok", PlainK + RetainedTuple + "    let v = use(r)\n    y = 3\n    return v\n", "", null)]
    [InlineData("a03_tupw_loan_bad", PlainK + RetainedTuple + "    y = 3\n    return use(r)\n", "ComparisonLoanConflict_Kd y = 3", null)]
    [InlineData("y02c_join_conf_cl_ok", PlainK + ClosureJoinHost + "    origin a outlives b\n" + ClosurePair + "    let g = k3\n    return g(s, if c => ca else => cb)\n", "", null)]
    [InlineData("y02cn_join_conf_cl_ok", PlainK + ClosureJoinHost + "    origin a outlives b\n" + ClosurePair + "    return k3(s, if c => ca else => cb)\n", "", null)]
    [InlineData("z01_join_cl_rev_bad", PlainK + ClosureJoinHost + "    origin b outlives a\n" + ClosurePair + "    let g = k3\n    return g(s, if c => ca else => cb)\n", "UnprovenOriginContract_Kd cb", "the 1st parameter requires a outlives b, which is not proven")]
    [InlineData("g584_null_ok", RawPut + Spare + "    let f = put\n    f(spare@uniq, null)\n", "InvalidOriginBinding_Kd raw/u8 during a; UnprovenConstraint_Kd put", null)]
    [InlineData("g584_join_ok", RawPut + Spare + "    let f = put\n    f(spare@uniq, if c => null else => null)\n", "InvalidOriginBinding_Kd raw/u8 during a; UnprovenConstraint_Kd put", null)]
    [InlineData("g584_param_ok", RawPut + "func h(x: uniq/(raw/u8) during b)\n    let f = put\n    f(x, null)\n", "InvalidOriginBinding_Kd raw/u8 during a; UnprovenConstraint_Kd put", null)]
    [InlineData("g584_u8_ok", "func put(target: uniq/u8 during a, q: raw/u8 during a) => ()\n\nfunc g()\n    var v: u8 = 0\n    let f = put\n    f(v@uniq, null)\n", "InvalidOriginBinding_Kd raw/u8 during a; UnprovenConstraint_Kd put", null)]
    [InlineData("g584_generic_ok", "func put<T>(target: uniq/(raw/T) during a, q: raw/T during a) => ()\n\n" + Spare + "    let f = put<u8>\n    f(spare@uniq, null)\n", "InvalidOriginBinding_Kd raw/T during a; UnprovenConstraint_Kd put<u8>", null)]
    [InlineData("g584_literals_ok", "func r2(x: ref/i32 during a, q: raw/u8 during a) => ()\n\nfunc g()\n    let f = r2\n    f(5, null)\n", "InvalidOriginBinding_Kd raw/u8 during a; UnprovenConstraint_Kd r2", null)]
    [InlineData("g584_written_ok", RawPutK + Spare + "    let f = put\n    f(spare@uniq, kk@ref, null)\n    kk = 1\n", "InvalidOriginBinding_Kd raw/u8 during a; UnprovenConstraint_Kd put", null)]
    [InlineData("g584_written_bad", RawPutK + Spare + "    let f = put\n    f(spare@uniq, kk@ref, null)\n    kk = 1\n    usep(spare)\n", "InvalidOriginBinding_Kd raw/u8 during a; UnprovenConstraint_Kd put", null)] // V from B1a (S1-h12, S2-h2/h3)
    [InlineData("g584_written_direct_bad", RawPutK + Spare + "    put(spare@uniq, kk@ref, null)\n    kk = 1\n    usep(spare)\n", "InvalidOriginBinding_Kd raw/u8 during a", null)] // V from B1a (S1-h12, S2-h2/h3)
    [InlineData("g584_read_bad", RawPut + Spare + "    let f = put\n    f(spare@uniq, null)\n    usep(spare)\n", "InvalidOriginBinding_Kd raw/u8 during a; UnprovenConstraint_Kd put", null)] // V from B1a (S1-h12, S2-h2/h3)
    [InlineData("g584_read_direct_bad", RawPut + Spare + "    put(spare@uniq, null)\n    usep(spare)\n", "InvalidOriginBinding_Kd raw/u8 during a", null)] // V from B1a (S1-h12, S2-h2/h3)
    [InlineData("g584_number_bad", RawPut + Spare + "    let f = put\n    f(spare@uniq, 5)\n", "InvalidOriginBinding_Kd raw/u8 during a; UnprovenConstraint_Kd put", null)]
    [InlineData("g584_fixed_ok", TwoR + "    let f = twor\n    let k = f(s, 7)@follow\n", "", null)]
    [InlineData("g584_fixed_direct_ok", TwoR + "    let k = twor(s, 7)@follow\n", "", null)]
    [InlineData("g584_fixed_bad", TwoR + "    let f = twor\n    let r = f(s, 7)\n    let k = r@follow\n", "ComparisonLoanConflict_Kd 7", null)]
    [InlineData("g584_fixed_direct_bad", TwoR + "    let r = twor(s, 7)\n    let k = r@follow\n", "ComparisonLoanConflict_Kd 7", null)]
    [InlineData("g584_fixed_first_ok", TwoR + "    let f = twor\n    let k = f(7, s)@follow\n", "", null)]
    [InlineData("g584_fixed_first_direct_ok", TwoR + "    let k = twor(7, s)@follow\n", "", null)]
    [InlineData("g584_fixed_first_bad", TwoR + "    let f = twor\n    let r = f(7, s)\n    let k = r@follow\n", "ComparisonLoanConflict_Kd 7", null)]
    [InlineData("g584_fixed_first_direct_bad", TwoR + "    let r = twor(7, s)\n    let k = r@follow\n", "ComparisonLoanConflict_Kd 7", null)]
    public void AValueCallCompletesItsWaitingPartsAtTheInstantiatedParameter(string form, string body, string records, string? label)
        => OriginRelationDiagnosticTest.AssertRecords(form, body, records, label);

    // PLAN G537 (SPEC 10.5.1, 10.5.2, 15.3.6, 8.15.2): a Function Item or a Closure value at a Function Type, erased after the solve, is
    // independently typable: its known call signature is the value call's evidence, at the root and at a Tuple leaf, as at a named call
    // (InferFrom). With the callable's static as q's every-case bound beside z's case limit, q is fixed at its call (DECISIONS R7-M256)
    // and `h(n)` is judged where s is owner (G2059 (B): the `_i` rows were accepted); with q bounded from below by `e` and the callable,
    // q is static and both erasures hold (the `_ok` rows were rejected at the callable). A Closure in k's generic body does not erase
    // (SPEC 7.7.4), so the Closure's I rows are vcl_bad and x06_clo_bad above. A bare Closure Place with an Owned capture keeps its one
    // acquisition record (acq rows), which the solve's leaf adaptation does not repeat. At a place of several parts (a join's sources, an
    // array's elements) the evidence is their meet, not each part's Type (SPEC 10.5.1 ¶2, 4.3.1), and distinct callables have none
    // (SPEC 7.7.4): q keeps only e's a and both erasures fail (the `_bad` join and array rows), or q has no bound where s is owner and
    // `h(n)` only bounds it (fi_join_v), as at the named call. A join of one callable is typed by it, as at the named call (jsame rows);
    // the same callable's meet at an array's element place is G537's rest.
    [Theory]
    [InlineData("fi_root_i", CaseLimitK + CaseLimitBody + "    let fv = g<s/i32>\n    let t = fv(one, z@move)\n" + CaseLimitUse, "UnprovenOriginRelation_Kd n")]
    [InlineData("fi_root_v", CaseLimitK + " during static" + CaseLimitBody + "    let fv = g<s/i32>\n    let t = fv(one, z@move)\n" + CaseLimitUse, "")]
    [InlineData("fi_leaf_i", CaseLimitK + CaseLimitBody + "    let fv = gt<s/i32>\n    let t = fv((one, 1), z@move)\n" + CaseLimitUse, "UnprovenOriginRelation_Kd n")]
    [InlineData("fi_leaf_v", CaseLimitK + " during static" + CaseLimitBody + "    let fv = gt<s/i32>\n    let t = fv((one, 1), z@move)\n" + CaseLimitUse, "")]
    [InlineData("fi_root_ok", ContraK + "    let g = kc\n    let r = g(e@move, h3)\n    return 0\n", "")]
    [InlineData("fi_leaf_ok", ContraK + "    let g = kct\n    let r = g((e@move, h3))\n    return 0\n", "")]
    [InlineData("cl_root_ok", ContraK + StaticClosure + "    let g = kc\n    let r = g(e@move, c)\n    return 0\n", "")]
    [InlineData("cl_leaf_ok", ContraK + StaticClosure + "    let g = kct\n    let r = g((e@move, c))\n    return 0\n", "")]
    [InlineData("fi_join_bad", ContraK + "    let g = kc\n    let r = g(e@move, if b => h3 else => h3b)\n    return 0\n", "UnprovenOriginContract_Kd h3; UnprovenOriginContract_Kd h3b")]
    [InlineData("cl_join_bad", ContraK + StaticClosure + "    let g = kc\n    let r = g(e@move, if b => h3 else => c)\n    return 0\n", "UnprovenOriginContract_Kd c; UnprovenOriginContract_Kd h3")]
    [InlineData("fi_array_bad", ContraK + "    let g = ka\n    let r = g([h3, h3b], e@move)\n    return 0\n", "UnprovenOriginContract_Kd h3; UnprovenOriginContract_Kd h3b")]
    [InlineData("fi_join_v", "func one2() -> ref/i32 during static => $abort(\"no\")\n" + CaseLimitK + ", c: bool" + CaseLimitBody + "    let fv = g<s/i32>\n    let t = fv(if c => one else => one2, z@move)\n" + CaseLimitUse, "")]
    [InlineData("fi_jsame_ok", ContraK + "    let g = kc\n    let r = g(e@move, if b => h3 else => h3)\n    return 0\n", "")]
    [InlineData("fi_jsame_i", CaseLimitK + ", c: bool" + CaseLimitBody + "    let fv = g<s/i32>\n    let t = fv(if c => one else => one, z@move)\n" + CaseLimitUse, "UnprovenOriginRelation_Kd n")]
    [InlineData("acq_root", "func kv(f: () -> ref/i32 during q, x: ref/i32 during q) -> i32 => 0\n" + MovedClosure + "    let g = kv\n    return g(c, s)\n", "TransferRequired_Kd c")]
    [InlineData("acq_leaf", "func kv(p: (() -> ref/i32 during q, ref/i32 during q)) -> i32 => 0\n" + MovedClosure + "    let g = kv\n    return g((c, s))\n", "TransferRequired_Kd c")]
    public void AValueCallReadsATypedCallableAsEvidence(string form, string body, string records)
        => OriginRelationDiagnosticTest.AssertRecords(form, body, records, null);

    // PLAN G584 (DIAGNOSTICS 4.4, SPEC 23.1.2): a recovered literal argument, an unclosed call's last argument, waits for the solve as
    // any Literal, so a Value call keeps its direct twin's records, the parse Error only (the base: a located Unsupported_Kd at the
    // `null` beside it), and a literal beside an argument at the caller's fixed Origin keeps its temporary's bound (rec_fixed, PLAN
    // G585). The unclosed call ends the source (`sites`, line:column). From raw C C1b-2b (S1-h44) RawPut's `q` layer is its own
    // InvalidOriginBinding_Kd (3:45), and the Value call keeps the g584 rows' UnprovenConstraint_Kd at `put` (8:13), which rests on
    // that layer (records added on rejected programs, counted: DECISIONS Q13).
    [Theory]
    [InlineData("rec_null", RawPut + Spare + "    let f = put\n    f(spare@uniq, null\n", "InvalidOriginBinding_Kd 3:45; MissingSyntax_Kd 9:23; UnprovenConstraint_Kd 8:13")]
    [InlineData("rec_null_direct", RawPut + Spare + "    put(spare@uniq, null\n", "InvalidOriginBinding_Kd 3:45; MissingSyntax_Kd 8:25")]
    [InlineData("rec_fixed", TwoR + "    let f = twor\n    let k = f(s, 7\n", "MissingSyntax_Kd 6:19")]
    [InlineData("rec_fixed_direct", TwoR + "    let k = twor(s, 7\n", "MissingSyntax_Kd 5:22")]
    public void ARecoveredLiteralArgumentWaitsForTheValueCallSolve(string form, string body, string sites)
        => Assert.Equal($"{form}: {sites}", $"{form}: {Sites(Main + body)}");

    // PLAN G2819, G2827 (DECISIONS R7-M516; SPEC 15.6.1, 15.4.4, 15.6.5): a comparison's conjunct over a region of the body is that body's
    // relation, which bounds the region as a later use does, whether or not the premises at the use prove it, unless the requirement's own
    // premises do (CallableInstance.RequirementAlone). `var w: D{r} = D.init(.None)` gives r.p no bound but such a conjunct, and c's
    // `.Some(k)` into `during static` needs r.p outlives static. With `origin b outlives static` the conjunct `b outlives r.p` that an
    // erasure (erase), a Field store (field), a capture-free literal (free), an invariant position (eq: `b == r.p`) or a nested signature
    // (nested) forms bounds r.p by b, as a direct call's fit does (R7-M170): dev let f's premise prove it with no row, so r.p had no
    // candidate and these VALID programs were refused. A conjunct proven at the use only with a relation of the body is no more exempt
    // (joint_i, rc_i, and at a Case payload and a local Closure's call argument, pay_i and aparg_i: J1's `s outlives r.p` joined with the
    // requirement's `a outlives s`; INVALID, accepted on dev: PLAN G2827), and is VALID where f states the bound's premise (joint_v).
    // Guards that stay refused: the requirement's own well-formedness exempts (wf_i), `static outlives r.p` is premise-free and exempt
    // (erasest_i), a nested body's comparison bounds no enclosing region (nest_i), a local Borrow stored before (storeleak_i), a per-call
    // Origin at the longer end (pc_i), a meet at the shorter end bounds no operand (meet_i).
    [Theory]
    [InlineData("erase", StoredD + "func f(q: ref/i32 during b) -> Option<ref/i32 during b>\n    origin b outlives static\n    var w: D{r} = D.init(.None)\n" + KeepK + EraseK + "    return g(q)\n", "")]
    [InlineData("free", StoredD + StaticF + "    let h = func [] (k: ref/i32 during r.p) -> i32 => 0\n    let g: (ref/i32 during b) -> i32 = h@move\n" + KeepK + "    return 0\n", "")]
    [InlineData("field", StoredD + HolderH + StaticF + KeepK + "    let d = func [] (k: ref/i32 during b) -> Option<ref/i32 during static> => .None\n    var h: H during b = H.init(d@move)\n    h.call = c@move\n    return 0\n", "")]
    [InlineData("eq", StoredD + StaticF + "    let c = func [w] (k: uniq/(ref/i32 during r.p)) -> Option<ref/i32 during static> => .None\n    let g: (uniq/(ref/i32 during b)) -> Option<ref/i32 during static> = c@move\n    return 0\n", "")]
    [InlineData("nested", StoredD + StaticF + "    let m = func [] () -> (ref/i32 during r.p) -> i32 => func [] (k: ref/i32 during r.p) -> i32 => 0\n    let g: () -> (ref/i32 during b) -> i32 = m@move\n" + KeepK + "    return 0\n", "")]
    [InlineData("joint_i", StoredD + JointF + JointBody, "UnprovenOriginRelation_Kd h@move; UnprovenOriginRelation_Kd k")]
    [InlineData("joint_v", StoredD + JointF + "    origin a outlives s\n" + JointBody, "")]
    [InlineData("pay_i", StoredD + JointF + JointH + "    let o: Option<(Option<ref/(ref/i32 during a) during s>) -> i32> = .Some(h@move)\n" + JointC, "UnprovenOriginRelation_Kd h@move; UnprovenOriginRelation_Kd k")]
    [InlineData("aparg_i", StoredD + JointF + JointH + "    let ap = func [] (g: (Option<ref/(ref/i32 during a) during s>) -> i32) -> i32 => 0\n    let n = ap(h@move)\n" + JointC, "UnprovenOriginRelation_Kd h@move; UnprovenOriginRelation_Kd k")]
    [InlineData("rc_i", KeepD + "func f(pa: ref/i32 during a, ps: ref/i32 during s) -> i32\n    var w: D{r} = D.init(.Some(ps))\n    let h = func [] (o: ref/(ref/i32 during r.p) during s) -> ref/i32 during s => o@follow\n    let c = func [w] (k: ref/i32 during r.p) -> Option<ref/i32 during s> => .Some(k)\n    return w.keep(h@move, pa, ps)\n", "UnprovenOriginRelation_Kd h@move; UnprovenOriginRelation_Kd k")]
    [InlineData("wf_i", StoredD + StaticF + "    let h = func [w] (o: Option<ref/(ref/i32 during b) during r.p>) -> i32 => 0\n    let g: (Option<ref/(ref/i32 during b) during r.p>) -> i32 = h@move\n    return 0\n", "UnprovenConstraint_Kd h@move")]
    [InlineData("erasest_i", StoredD + "func f(q: ref/i32 during static) -> Option<ref/i32 during static>\n    var w: D{r} = D.init(.None)\n" + KeepK + "    let g: (ref/i32 during static) -> Option<ref/i32 during static> = c@move\n    return g(q)\n", "UnprovenConstraint_Kd c@move; UnprovenOriginRelation_Kd k")]
    [InlineData("nest_i", StoredD + StaticF + KeepK + "    let c2 = func [w] (y: ref/i32 during b) -> i32\n        let h = func [] (k: ref/i32 during r.p) -> i32 => 0\n        let g: (ref/i32 during b) -> i32 = h@move\n        return g(y)\n    return 0\n", "UnprovenOriginRelation_Kd k")]
    [InlineData("storeleak_i", StoredD + StaticF + "    let x: i32 = 7\n    w = D.init(.Some(x@ref))\n    let c = func [w] (k: ref/i32 during r.p) -> Option<ref/i32 during static> => w.v\n" + EraseK + "    return 0\n", "UnprovenOriginRelation_Kd w.v; UnsatisfiedConstraint_Kd c@move")]
    [InlineData("pc_i", StoredD + StaticF + KeepK + "    let g: (ref/i32) -> Option<ref/i32 during static> = c@move\n    return 0\n", "UnprovenOriginContract_Kd c@move; UnprovenOriginRelation_Kd k")]
    [InlineData("meet_i", StoredD + "func f(q: ref/i32 during b, ps: ref/i32 during s) -> i32\n    origin b outlives static\n    var w: D{r} = D.init(.None)\n    let h = func [] (k: ref/i32 during (r.p and s)) -> i32 => 0\n    let g: (ref/i32 during b) -> i32 = h@move\n" + KeepK + "    return 0\n", "UnprovenOriginRelation_Kd k")]
    public void AComparisonsConjunctOverABodyRegionIsTheBodysRelation(string form, string body, string records)
        => OriginRelationDiagnosticTest.AssertRecords(form, body, records, null);

    // PLAN G2819 (DECISIONS R7-M516; design r2.1 N1): a request of the requirement alone has its own premise environment at the use, keyed
    // apart from its full comparison's (OriginPremiseSession's key), in either order of the two requests: o_first asks the requirement
    // alone first (an input meet at the shorter end), then f's premise `b outlives s` proves the result's fixed conjunct; o_second asks the
    // full comparison first (a fixed input), then `b outlives r.p` is the body's row. One shared environment would refuse o_first (the
    // result loses f's premise) or leave o_second refused (the exemption would read f's premise). The session's retained environments
    // count the separate one: 3, where a key without the marker (or dev, which has no such request) retains 2.
    [Theory]
    [InlineData("o_first", "func f(q: ref/i32 during b, ps: ref/i32 during s) -> i32\n    origin b outlives s\n    var w: D{r} = D.init(.Some(q))\n    let h = func [] (k: ref/i32 during (r.p and s)) -> Option<ref/i32 during b> => .None\n    let g: (ref/i32 during b) -> Option<ref/i32 during s> = h@move\n    return 0\n", 3)]
    [InlineData("o_second", "func f(q: ref/i32 during b, ps: ref/i32 during s) -> i32\n    origin b outlives static\n    var w: D{r} = D.init(.None)\n    let c = func [w] (j: ref/i32 during s, k: ref/i32 during r.p) -> Option<ref/i32 during static> => .Some(k)\n    let g: (ref/i32 during b, ref/i32 during b) -> Option<ref/i32 during static> = c@move\n    return 0\n", 3)]
    public void TheRequirementAloneHasItsOwnPremiseEnvironment(string form, string body, int environments)
    {
        var c = MinimalEmissionTest.Analyze(StoredD + body + Main);
        Assert.Equal((form, environments), (form, c.Binding.OriginPremiseStorage.Environments));
        OriginRelationDiagnosticTest.AssertRecords(form, StoredD + body, string.Empty, null);
    }

    // The published Error records of a source: each code and its span's start as line:column (1-based), in ordinal order.
    private static string Sites(string source)
        => string.Join("; ", ContextualCaptureTest.PublishedRecords(source).Where(static x => x.Severity == DiagnosticSeverity.Error)
            .Select(x => $"{x.Code} {source.AsSpan(0, x.Span.Start).Count('\n') + 1}:{x.Span.Start - source.LastIndexOf('\n', Math.Max(x.Span.Start - 1, 0))}")
            .Order(StringComparer.Ordinal));
}
