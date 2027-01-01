// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// R7-I1 (SPEC 10.5, 10.8, 14.9.2): the acceptance rows R7-I2 and R7-I3 are judged by, each with its twin where it has one. The forms are
// revision B's list (its reviews' probes, spec-b\a-recheck), labelled from the SPEC on dev; forms only revision B's held text decides are not here.
public partial class ApplicabilityChainRegressionTest
{
    private const string Sources = "func identity<T>(v: T) -> T => v@move\nfunc g<T>(x: T) -> i32 => 0\nfunc ga<T>(x: Array<T>) -> i32 => 0\nfunc h2<T>(a: T, b: T) -> i32 => 0\nfunc p2<T>(x: (T, T)) -> i32 => 0\nfunc ha<T>(x: [2 of T]) -> i32 => 0\nfunc fi2(x: [2 of i32]) -> i32 => 0\nfunc fai(x: Array<i32>) -> i32 => 0\nfunc fd(x: Dictionary<i64, i64>) -> i32 => 0\nfunc fd(x: Dictionary<i64, bool>) -> i32 => 1\nfunc fail() -> Never => $abort(\"no\")\n";

    private const string SourcesBody = "func k(c: bool, d: bool, x: i64, b: bool, y: i32, xs: Array<i32>) -> i32\n    var r: i32 = 0\n    var u: i32 = 1\n    var v: i32 = 2\n";

    private const string RefSources = "func identity<T>(v: T) -> T => v@move\nfunc one(v: i64) -> i32 => 0\nfunc fo(v: i64) -> i32 => 0\nfunc fo(v: bool) -> i32 => 1\nfunc ft(v: (i64, i32)) -> i32 => 0\nfunc ft(v: (bool, i32)) -> i32 => 1\nfunc inspect<T>(value: ref/T) -> i32 => 0\nfunc g<T>(x: T) -> i32 => 0\nfunc h2<T>(a: T, b: T) -> i32 => 0\nfunc k(c: bool, d: bool, w: ref/i64, x: i64, s: i64) -> i32\n";

    private const string ReadSources = "func id<T>(v: T) -> T => v@move\nfunc make<T>() -> T => $abort(\"make\")\nfunc one(v: i64) -> i32 => 0\nfunc bump(q: uniq/i64) -> () => ()\nfunc k(c: bool, d: bool, w: ref/i64, v: ref/i64, u: uniq/i64, x: i64, o: Option<i64>) -> i32\n";

    private const string FlowSources = "func identity<T>(value: T) -> T => value@move\nfunc keep<T>(value: T) -> T => value@move\nfunc stop() -> Never => $abort(\"stop\")\nfunc first<T>(value: (T, i64)) -> () => ()\nfunc takeT(value: (i64, i64)) -> () => ()\nfunc applyArg<F>(value: (F, i64)) -> ()\n    F is Callable<(i64) -> i64>\n    return ()\nfunc k(c: bool, d: bool, x: i64) -> i32\n";

    private const string LengthSources = "func zeros<length N>() -> [N of i64] => [N of 0]\nfunc takeN<length M>(x: [M of i64]) -> i32 => 0\nfunc g<T>(x: T) -> i32 => 0\nfunc consume<T>(x: Array<T>) -> i32 => 0\nfunc consume<length N, T>(x: [N of T]) -> i32 => 1\nfunc k(c: bool, x: i64) -> i32\n";

    private const string FixedLengths = "func take2(x: [2 of i64]) -> i32 => 0\nfunc dec<length N>() -> [(N - 1) of i64] => [(N - 1) of 0]\n";

    private const string FieldSource = "struct P\n    public var x: i64 = 5\nfunc keep<T>(v: T) -> T => v@move\nfunc k(c: bool, p: P) -> i32\n";

    private const string NestedCalls = "func inner(x: i32) -> i32 => x\nfunc inner(x: i64) -> i64 => x\nfunc g<T>(v: T) -> i32 => 0\nfunc h2<T>(a: T, b: T) -> i32 => 0\nfunc k() -> i32\n";

    private const string LiteralAtReference = "func see(target: ref/i32) -> i32 => 0\nfunc mk() -> i32 => 1\nfunc k() -> i32\n";

    private const string ElementRanks = "func fq(p: (i32, i32)) -> bool => true\nfunc fq(p: (ref{origin a}/i32, i32)) -> i32 => 0\nfunc fg(p: (i32, i32)) -> bool => true\nfunc fg<T>(p: (T, i32)) -> i32 => 0\nfunc fb(p: (i32, i32)) -> i32 => 0\nfunc fb(p: (i32, i64)) -> i32 => 1\nfunc fo(p: (ref{origin a}/i32, i32)) -> i32 => 0\nfunc fo(p: (i32, ref{origin a}/i32)) -> bool => true\nfunc fn2(p: ((i32, i32), i32)) -> bool => true\nfunc fn2(p: ((ref{origin a}/i32, i32), i32)) -> i32 => 0\nfunc fa(x: Array<i32>) -> bool => true\nfunc fa(x: Array<ref{origin a}/i32>) -> i32 => 0\nfunc ff(x: [2 of i32]) -> bool => true\nfunc ff(x: [2 of ref{origin a}/i32]) -> i32 => 0\nfunc cc(x: Array<i32>) -> i32 => 0\nfunc cc<length N>(x: [N of i32]) -> i32 => 1\nfunc fk(! p: (i32, i32), x: i32) -> bool => true\nfunc fk(! p: (ref{origin a}/i32, i32), x: i32) -> i32 => 0\nfunc fe(p: (i32, i32)) -> bool => true\nfunc fe(p: (ref{origin a}/i32, i32), w: i32 = 0) -> i32 => 0\nfunc cd(x: Array<i32>) -> bool => true\nfunc cd<length N>(x: [N of ref{origin a}/i32]) -> i32 => 0\nfunc sel(p: (i32, i32)) -> i32 => 0\nfunc sel(p: (ref{origin a}/i32, i32)) -> i32 => 1\nfunc fg2<T>(p: (T, i32)) -> i32 => 0\nfunc fg2<T>(p: (ref{origin a}/T, i32)) -> bool => true\nfunc inc(x: i32) -> i32 => x\nfunc fy(p: (ref{origin a}/i32, (i32) -> i32)) -> i32 => 0\nfunc fy<F>(p: (i32, F)) -> bool => true\nfunc fq2(p: (ref{origin a}/i32, i32), x: (i32, i32)) -> bool => true\nfunc fq2(p: (i32, i32), x: (ref{origin a}/i32, i32)) -> i32 => 0\nfunc mr(p: (ref{origin a}/i32, i32)) -> i32 => 0\nfunc mr(p: ref{origin a}/(i32, i32)) -> bool => true\nstruct S\n    public var k: i32\n    public init(k: i32) => self.k = k\n    public func m(self: ref/Self, p: (i32, i32)) -> bool => true\n    public func m(self: ref/Self, p: (ref{origin a}/i32, i32)) -> i32 => 0\nstruct P\n    public var k: i32\n    public init(p: (i32, i32)) => self.k = 0\n    public init(p: (ref{origin a}/i32, i32)) => self.k = 1\nfunc k(c: bool, n: ref/i32, m: ref/i32, v: i32) -> i32\n";

    private const string NestedRanks = "func fn3(p: ((i32, i32), i32)) -> bool => true\nfunc fn3(p: (ref{origin a}/(ref{a}/i32, i32), i32)) -> i32 => 0\nfunc fn4(p: ((i32, i32), i32)) -> bool => true\nfunc fn4(p: (ref{origin a}/(i32, i32), i32)) -> i32 => 0\nfunc fn5(p: (ref{origin a}/(ref{a}/i32, i32), i32)) -> i32 => 0\nfunc fa1(p: (ref{origin a}/(i32, i32), i32)) -> i32 => 0\nfunc fg1<T>(p: (ref{origin a}/(T, i32), i32)) -> i32 => 0\nfunc fc1(p: (ref{origin a}/[2 of i32], i32)) -> i32 => 0\nfunc fg(p: ([2 of ref{origin a}/i32], i32)) -> bool => true\nfunc fg(p: (ref{origin a}/[2 of ref{a}/i32], i32)) -> i32 => 0\nfunc fh(p: ([2 of i32], i32)) -> bool => true\nfunc fh(p: (ref{origin a}/[2 of ref{a}/i32], i32)) -> i32 => 0\nfunc fk(p: (((i32, i32), i32), i32)) -> bool => true\nfunc fk(p: ((ref{origin a}/(ref{a}/i32, i32), i32), i32)) -> i32 => 0\nfunc fl(p: (ref{origin a}/[2 of i32], i32)) -> bool => true\nfunc fl(p: (ref{origin a}/[2 of ref{a}/i32], i32)) -> i32 => 0\nfunc fu1(p: (uniq{origin a}/(i32, i32), i32)) -> i32 => 0\nfunc fu2(p: ((i32, i32), i32)) -> bool => true\nfunc fu2(p: (uniq{origin a}/(i32, i32), i32)) -> i32 => 0\nfunc k(c: bool, n: ref/i32, m: ref/i32, v: i32) -> i32\n";

    private const string NestedTwins = "func fv(p: (ref{origin a}/(i32, i32), i32)) -> i32 => p.1\nfunc fw(p: (ref{origin a}/(ref{a}/i32, i32), i32)) -> i32 => p.1\nfunc fw2(p: (ref{origin a}/(ref{a}/i32, i32), i32), w: i32) -> i32 => p.1\nstruct S2\n    public var k: i32\n    public init(k: i32) => self.k = k\n    public func m(self: ref/Self, p: ((i32, i32), i32)) -> bool => true\n    public func m(self: ref/Self, p: (ref{origin a}/(ref{a}/i32, i32), i32)) -> i32 => 0\nstruct P3\n    public var k: i32\n    public init(p: ((i32, i32), i32)) => self.k = 0\n    public init(p: (ref{origin a}/(ref{a}/i32, i32), i32)) => self.k = 1\nfunc fgy<T>(p: (ref{origin a}/(T, i32), i32)) -> i32 => 0\nfunc fgy(p: ((i32, i32), i32)) -> bool => true\nfunc fa4(x: Array<ref{origin a}/[2 of ref{a}/i32]>) -> i32 => 0\nfunc fa4(x: Array<[2 of i32]>) -> bool => true\nfunc fgx<T>(p: (ref{origin a}/T, i32)) -> i32 => 0\nfunc fgx(p: ((i32, i32), i32)) -> bool => true\nfunc fa3(x: Array<ref{origin a}/[2 of i32]>) -> i32 => 0\nfunc fa3(x: Array<[2 of i32]>) -> bool => true\nfunc fl3(p: (ref{origin a}/[2 of ref{a}/i32], i32)) -> i32 => 0\nfunc fl3(p: ([2 of i32], i32)) -> bool => true\nfunc fgu<T>(p: (uniq{origin a}/T, i32)) -> i32 => 0\nfunc k(c: bool, n: ref/i32, m: ref/i32, v: i32) -> i32\n";

    private const string OpenPayloads = "contract Src\n    associate Item\ncontract Src2<A>\n    associate Item\nstruct Q\n    Self is Copy\n    Self is Src2<i32>\n    associate Item is i64\n    public init() => ()\n" +
        "func fs<T>(p: Option<T.(Src).Item>) -> i32\n    T is Src\n    return 0\nfunc fo<T>(p: Option<T.(Src).Item>) -> i32\n    T is Src\n    return 0\nfunc fo(p: Option<i64>) -> i32 => 1\n" +
        "func ft<T>(p: (Option<T.(Src).Item>, i32)) -> i32\n    T is Src\n    return 0\nfunc fc<T, A>(p: Option<T.(Src2<A>).Item>, t: T) -> i32\n    T is Src2<A>\n    return 0\n" +
        "func fco<T, A>(p: Option<T.(Src2<A>).Item>, t: T) -> i32\n    T is Src2<A>\n    return 0\nfunc fco(p: Option<i64>, t: Q) -> i32 => 1\n" +
        "func fa<T>(p: Option<T.(Addable<T>).Output>, t: T) -> i32\n    T is Addable<T>\n    return 0\nfunc f(b: i64, n: i32, s: Q) -> i32\n";

    private const string OpenRanks = "func fk<T>(p: (T, i32)) -> bool => true\nfunc fk(p: ((ref{origin a}/i32, i32), i32)) -> i32 => 0\nfunc ftw(q: ref/i32, t: (i32, i32)) -> i32 => 0\nfunc ftw<T>(q: ref/i32, t: T) -> bool => true\nfunc g<T>(p: (T, ref{origin a}/i32), x: (i32, i32)) -> bool => true\nfunc g(p: ((i32, i32), i32), x: (ref{origin a}/i32, i32)) -> i32 => 0\nfunc g4<T>(p: ((T, ref{origin a}/i32), i32), x: (i32, i32)) -> bool => true\nfunc g4(p: (((i32, i32), i32), i32), x: (ref{origin a}/i32, i32)) -> i32 => 0\nfunc g2<T>(p: (T, ref{origin a}/i32)) -> bool => true\nfunc g2(p: ((i32, i32), i32)) -> i32 => 0\nfunc g3<T>(p: (T, i32)) -> bool => true\nfunc g3(p: ((i32, i32), ref{origin a}/i32)) -> i32 => 0\nfunc h<T>(p: (T, bool)) -> bool => true\nfunc h(p: ((i32, i32), i32)) -> i32 => 0\nfunc h1<T>(p: (T, bool)) -> bool => true\nfunc fj<length N>(p: ([(N * 2) of i32], i32)) -> bool => true\nfunc fj(p: ([2 of i64], i32)) -> i32 => 0\nfunc fnr<T>(p: (T, i32)) -> bool => true\nfunc fnr(p: (ref{origin a}/(i32, i32), i32)) -> i32 => 0\nfunc fk5<T>(p: ((T, i32), i32)) -> bool => true\nfunc fk5(p: (((ref{origin a}/i32, i32), i32), i32)) -> i32 => 0\nfunc fj8<length N>(p: [(N * 2) of i32]) -> bool => true\nfunc fj8(p: [2 of i64]) -> i32 => 0\nfunc fs<T>(p: (T, i32)) -> bool => true\nfunc gc2(p: ((i32, i32), i32)) -> i32 => 0\nfunc gc2(p: ((i32, i32), ref{origin a}/i32)) -> bool => true\nfunc inc2(k: i32) -> i32 => k\nfunc inc2(k: i64) -> i64 => k\nfunc ap4<F>(p: (F, i32)) -> bool\n    F is Callable<(i32) -> i32>\n    return true\nfunc ap4(p: ((i32) -> i32, ref{origin a}/i32)) -> i32 => 0\nfunc inc(x: i32) -> i32 => x\nfunc fyl(p: ((i32, i32), ref{origin a}/i32, (i32) -> i32)) -> i32 => 0\nfunc fyl<T, F>(p: (T, i32, F)) -> bool => true\nfunc fyv(p: ((i32, i32), i32, (i32) -> i32)) -> i32 => 0\nfunc fyv<T>(p: (T, ref{origin a}/i32, (i32) -> i32)) -> bool => true\nfunc ga<T>(p: [2 of (T, ref{origin a}/i32)], x: (i32, i32)) -> bool => true\nfunc ga(p: [2 of ((i32, i32), i32)], x: (ref{origin a}/i32, i32)) -> i32 => 0\nfunc g5<T>(p: ((T, ref{origin a}/i32), i32)) -> bool => true\nfunc g5(p: (((i32, i32), i32), ref{origin a}/i32)) -> i32 => 0\nfunc fe2<T>(p: (T, i32)) -> Option<T> => .None\nfunc fe2(p: ((i64, i64), i32)) -> Option<(i64, i64)> => .None\nfunc fr<T>(p: ref/T) -> bool => true\nfunc g6<T>(p: (T, ref{origin a}/i32), x: (i32, i32)) -> Option<T> => .None\nfunc g6(p: ((i32, i32), i32), x: (ref{origin a}/i32, i32)) -> Option<(i32, i32)> => .None\nfunc take<U>(u: U) -> i32 => 0\ncontract Src\n    associate Item\n    func take(self: uniq/Self) -> Option<Self.Item>\nfunc fp<T>(p: (T.Item, i32)) -> bool\n    T is Src\n    return true\nfunc fp(p: (i64, i32)) -> i32 => 0\nfunc gr<T>(p: (ref{origin a}/(T, i32), i32), x: (i32, i32)) -> bool => true\nfunc gr(p: (((i32, i32), i32), i32), x: (ref{origin a}/i32, i32)) -> i32 => 0\nfunc ap4t<F>(f: F, x: (i32, i32)) -> bool\n    F is Callable<(i32) -> i32>\n    return true\nfunc ap4t(f: (i32) -> i32, x: (ref{origin a}/i32, i32)) -> i32 => 0\nfunc fm3<T>(p: (T, i32), q: (T, i32)) -> bool => true\nfunc fm3(p: ((i64, i64), i32), q: (ref{origin a}/(i64, i64), i32)) -> i32 => 0\nfunc fm2<T>(p: (T, T), x: (i32, i32)) -> bool => true\nfunc fm2(p: ((i64, i32), (i64, i32)), x: (ref{origin a}/i32, i32)) -> i32 => 0\nfunc fpd<T>(p: ((T.Item, i32), i32)) -> bool\n    T is Src\n    return true\nfunc fpd(p: ((i64, i32), i32)) -> i32 => 0\nstruct Sq\n    Self is Src\n    associate Item is i64\n    public func take(self: uniq/Self) -> Option<i64> => .None\nfunc fq<T>(t: T, p: (T.Item, i32)) -> bool\n    T is Src\n    return true\nfunc fq(t: i32, p: (i64, i32)) -> i32 => 0\nfunc fpm<T, U>(p: (T.Item, U)) -> bool\n    T is Src\n    return true\nfunc fpm(p: (i64, i32)) -> i32 => 0\nfunc mk<U>() -> U => $abort(\"mk\")\nfunc fpk2<T>(p: (T.Item, i32)) -> bool\n    T is Src\n    return true\nfunc fpk2(p: (i64, i32)) -> i32 => 0\nfunc k(c: bool, n: ref/i32, m: ref/i32, v: i32, b: i64) -> i32\n";

    private const string FixedSlots = "struct Node\n    public var weight: i32\n    public init(weight: i32) => self.weight = weight\nstruct Tool\n    public var id: i32\n    public init(id: i32) => self.id = id\n    public func pick<U>(self: ref/Self, v: U) -> U => v@move\nfunc identity<U>(value: U) -> U => value@move\nfunc hg<U>(v: U) -> U\n    U is PrimitiveInteger\n    return v\nfunc same<U>(a: U, b: U) -> U => a@move\nfunc two<A, B>(a: A, b: B) -> A => a@move\nfunc look<U>(v: ref/U) -> () => ()\n";

    private const string FixedSlotForms = FixedSlots + "struct Pair<A>\n    public var a: A\n    public init(a: A) => self.a = a@move\n    public func with<B>(self: ref/Self, x: A, y: B) -> B => y@move\nfunc keep<s/T>(x: s/T) -> () => ()\nfunc lk<length N>(v: ref/[N of i32]) -> i32 => 0\nfunc ln<length N, T>(v: ref/[N of T], w: T) -> T => w@move\nfunc app<U>(v: U, f: (U) -> U) -> U => v@move\nfunc dflt<U>(v: U, w: i32 = 0) -> U => v@move\n";

    private const string FixedViews = "struct View<T> {origin source}\n    public let data: ref{source}/T\n    public init(data: ref{source}/T) => self.data = data\n";

    private const string FixedCases = "enum R<T> {origin src}\n    A(ref{src}/T)\n    B((T, ref{src}/i32))\n    N\n";

    private const string FixedItems = "func zero() -> u32 => 0\nfunc one() -> u32 => 1\nfunc inc(value: u32) -> u32 => value + 1\nunsafe func raw() -> u32 => 0\nfunc keep<T>(value: T) -> T => value@move\nfunc both<T>(a: T, b: T) -> T => a@move\nfunc pair<T, U>(first: T, second: U) -> T => first@move\nfunc look<T>(value: ref/T) -> () => ()\nstruct Box<T>\n    public let value: T\n    public init(value: T) => self.value = value@move\n";

    private const string FunctionContracts = "func kg(c: bool, y: i32, s: ref{origin j}/i32, t: ref{origin k}/i32, fa: (ref{j}/i32) -> ref{j}/i32, fb: (ref{k}/i32) -> ref{k}/i32) -> i32\n";

    // A call's evidence of several parts whose contravariant Origins differ (PLAN G1421): `x` must outlive both parts' Origins.
    private const string LateSource = "func f(c: bool, x: ref{origin p}/i32, y: ref{origin q}/i32, a: ";

    private const string CallPlaces = "struct E {origin s}\n    public let call: Option<(ref{s}/i32) -> i32>\n    public init(call: Option<(ref{s}/i32) -> i32>) => self.call = call@move\nfunc tellAll(e: Array<E{origin m}>, x: ref{m}/i32) -> i32 => 1\nfunc tellCase(e: Option<Array<E{origin m}>>, x: ref{m}/i32) -> i32 => 1\nfunc listOf<T>(t: Array<T>) -> Array<T> => t@move\nfunc two<T>(x: T, y: T) -> T => x@move\nfunc mix<T>(x: T, y: Array<T>) -> Array<T> => y@move\nfunc over<T>(t: Array<T>) -> Array<T> => t@move\nfunc over(t: i32) -> i32 => t\nfunc f(a: E{origin p}, b: E{origin q}, d: E{origin u}, x: ref/i32, c: bool) -> i32\n";

    private const string OriginResult = "func f(c: bool, y: i32, u: ref/i32, v: ref/i32) -> (i32, ref{u}/i32)\n";

    private const string JoinPositions = "func pt(p: (i32, i32)) -> i32 => p.0\nfunc pn(p: ((i32, i32), i32)) -> i32 => p.1\nfunc pr(p: (ref{origin a}/i32, i32)) -> i32 => p.1\nfunc pu(p: (uniq{origin a}/i32, i32)) -> i32 => p.1\nfunc gr<T>(p: (ref{origin a}/T, i32)) -> i32 => p.1\nfunc gu<T>(p: (uniq{origin a}/T, i32)) -> i32 => p.1\nfunc p2<T>(x: (T, T)) -> i32 => 0\nfunc fdt(p: (Dictionary<i32, i32>, i32)) -> i32 => p.1\nfunc pick(p: (ref{origin a}/i32, i32)) -> ref{a}/i32 => p.0\nfunc k(c: bool, n: ref/i32, m: ref/i32, v: i32, r: ref/i64, s: ref/i64, u: uniq/i32, w: uniq/i32, o: Option<i32>) -> i32\n";

    private const string WaitedSource = "func use(p: Option<ref{origin a}/i32>) -> i32\n    match p\n        .Some(let r) => return r@follow\n        .None => return 0\nfunc wrap<T>(o: Option<T>) -> Option<T> => o@move\nfunc f(c: bool, c2: bool, y: ref/i32, p: Option<ref{y}/i32>, w: ref/i32) -> ";

    private const string WaitedJoin = WaitedSource + "i32\n";

    private const string SpecRecord = "func inspectRecord(record: ref/(i64, ref{origin a}/[2 of i32])) -> i32 => 0\nfunc k(ready: bool) -> i32\n";

    private const string HandleJoins = "struct Box\n    public var v: i32\n    public init(v: i32) => self.v = v\n    public func read(self: objref/Self) -> i32 => self.v\nfunc firstO(p: (objref{origin a}/Box, i32)) -> objref{a}/Box => p.0\nfunc lookO(p: (objref{origin a}/Box, i32)) -> i32 => p.1\nfunc f(c: bool) -> i32\n";

    private const string CallbackJoins = "func stop() -> Never => $abort(\"stop\")\nfunc mkNone<T>() -> Option<T> => .None\nfunc mkAny<U>() -> U => $abort(\"any\")\nfunc run<T>(f: (T) -> i32, s: T) -> i32 => 0\nfunc k(a: ref/i32, w: ref/ref{origin b}/i32, v: ref/ref{a}/i32, c: bool, d: bool) -> i32\n";

    private const string Wholes = "func put<T>(a: T, b: T) -> i32 => 0\nfunc put3<T>(a: T, b: T, c: T) -> i32 => 0\nfunc id<T>(value: T) -> T => value@move\nfunc stop() -> Never => $abort(\"stop\")\nfunc fr<T>(value: T, code: i32) -> (T, i32) => (value@move, code)\nfunc fr<T>(value: T, name: string) -> (i64, T) => (0, value@move)\nfunc w(c: bool, k: i64, f: [2 of i32], a2: [2 of i32], wide: Array<i64>) -> i32\n    var y: i32 = 1\n    var n32: i32 = 2\n";

    private const string Placed = "func put<T>(a: T, b: T) -> i32 => 0\nfunc k(y: i32, b: ref/i32, r: ref/(i32, i32), t: (ref{b}/(i32, i32), i32), ro: ref/(ref{b}/i32, i32), fr: ref/[2 of i32], ft: ([2 of i32], i32)) -> i32\n";

    private const string PickArrayFirst = "func pick(values: Array<i32>) -> i32 => 0\nfunc pick<T>(value: T) -> i32 => 1\nfunc w() -> i32\n    var y: i32 = 1\n";

    private const string PickGenericFirst = "func pick<T>(value: T) -> i32 => 1\nfunc pick(values: Array<i32>) -> i32 => 0\nfunc w() -> i32\n    var y: i32 = 1\n";

    private const string WaitingBeside = "func mkz<T>() -> T => $abort(\"mkz\")\nfunc look(x: ref/i32) -> i32 => x\nfunc keep<T>(x: ref{origin e}/T) -> ref{e}/T => x\n" +
        "func keep2<T>(x: ref{origin e}/T, y: ref{e}/T) -> ref{e}/T => y\nfunc same<T>(v: T) -> T => v@move\nfunc lent<T>(v: T) -> ref{static}/T => $abort(\"lent\")\n" +
        "func pick<T>(a: T, b: T) -> T => a@move\nfunc f(c: bool, d: bool, r: ref/i32) -> i32\n";

    private const string SlotBounds = "struct Reader<T>\n    let call: (T) -> i32\nstruct Cell<T>\n    let both: (T) -> T\nfunc exact<T>(x: Option<Cell<T>>) -> Reader<T> => $abort(\"no\")\nfunc same<T>(v: T) -> T => v@move\nfunc byv<T>(x: T) -> i32 => 0\nfunc fst<T>(a: T, b: T) -> T => a@move\n" +
        "func referents<T>(a: ref/T, b: ref/T) -> Array<T> => []\nfunc reader<T>(x: Option<T>) -> Reader<T> => $abort(\"no\")\nfunc value<T>(x: Option<T>) -> Option<T> => $abort(\"no\")\n" +
        "func both<T>(x: Option<T>) -> (Reader<T>, Option<T>) => $abort(\"no\")\nfunc beside<T>(x: Option<T>, o: ref{origin q}/i32) -> (Reader<T>, ref{q}/i32) => $abort(\"no\")\n" +
        "func takeBoth(v: (Reader<ref{origin e}/i32>, Option<ref{e}/i32>), y: ref{e}/i32) -> i32 => 0\n" +
        "func take(r: Reader<ref{origin e}/i32>, y: ref{e}/i32) -> i32 => 0\nfunc takeValue(v: Option<ref{origin e}/i32>, y: ref{e}/i32) -> i32 => 0\nfunc f(c: bool, r: ref/i32, w: ref/i32, n: ref/i32, h: Cell<ref{origin p}/i32>, i: Cell<ref{n}/i32>) -> i32\n";

    private const string ResultPlaces = "func three<T>(x: Option<T>, o: ref{origin q}/i32) -> (Reader<T>, Option<T>, ref{q}/i32) => $abort(\"no\")\nfunc turned<T>(x: Option<T>, o: ref{origin q}/i32) -> (Option<T>, Reader<T>, ref{q}/i32) => $abort(\"no\")\n" +
        "func readers<T>(x: Option<T>, y: T) -> (Reader<T>, Reader<T>) => $abort(\"no\")\nfunc none<T>() -> (Reader<T>, Reader<T>) => $abort(\"no\")\n" +
        "func opt<T>(v: T) -> Option<T> => .Some(v@move)\nfunc given(r: Reader<ref{origin e}/i32>, y: ref{e}/i32) -> ref{e}/i32 => y\n" + SlotBounds;

    private const string Handlers = "struct Log\n    public let name: i32\nstruct Handler<T>\n    public let target: T\n    public let run: (T) -> i32\n    public init(target: T, run: (T) -> i32)\n        self.target = target@move\n        self.run = run@move\n" +
        "func write(log: ref/Log) -> i32 => log.name\nfunc apart(a: ref/Log, b: ref/Log) -> i32 => a.name - b.name\n";

    private const string Names = Handlers + "func nameOf(log: ref/Log) -> ref/i32 => log.name@ref\nfunc nameOr<T, R>(first: Option<T>, f: (T) -> R, g: (T) -> R, other: Option<R>) -> R => $abort(\"no\")\n" +
        "func nameOpt<T, R>(first: Option<T>, f: (T) -> R, other: Option<R>) -> Option<R> => $abort(\"no\")\nfunc nameIn<T, R>(place: ref/Log, first: Option<T>, f: (T) -> R, other: Option<R>) -> ref{place}/Option<R> => $abort(\"no\")\n" +
        "func nameBeside<T, R>(first: Option<T>, f: (T) -> R, other: Option<R>) -> (R, T) => $abort(\"no\")\nfunc of(c: bool, main: ref/Log, spare: ref/Log, other: ref/i32) -> i32\n";

    private const string Pairs = "struct Log\n    public let name: i32\n    public init(name: i32) => self.name = name\n" +
        "func keep<s/T, X>(key: s{origin d}/T, first: Option<X>) -> (s{d}/T, Option<X>)\n    s is owner or ref\n    return $abort(\"no\")\n" +
        "func keepOf<s/T, X>(key: s{origin d}/T, first: X, other: Option<X>) -> (s{d}/T, Option<X>)\n    s is owner or ref\n    return $abort(\"no\")\n" +
        "func under<s/T, X>(key: s{origin d}/T, first: Option<X>) -> s{d}/Option<X>\n    s is owner or ref\n    return $abort(\"no\")\n" +
        "func of(c: bool, count: i64, key: ref/i64, main: ref/Log, spare: ref/Log) -> i32\n    var own = Log.init(1)\n";

    private const string Limits = "struct Log\n    public let name: i32\nfunc pick<T, R>(first: Option<T>, f: (T) -> R, other: Option<R>) -> R => $abort(\"no\")\n" +
        "func use(c: bool, main: ref{origin om}/Log, count: ref{origin oc}/i32, limit: ref{origin ol}/i32, other: ref{origin oo}/i32, x: ref{origin w}/i32, y: ref{origin v}/i32, " +
        "read: (ref/Log) -> (ref/i32, ref{ol}/i32)) -> (ref{w}/i32, ref{v}/i32)\n";

    private const string Cells = "struct Log\n    public let name: i32\n    public init(name: i32) => self.name = name\nstruct Arena\n    public let size: i32\n    public init(size: i32) => self.size = size\n    public func put<T>(self: ref/Self, first: Option<T>) -> ref{self}/Option<T> => $abort(\"no\")\n" +
        "struct Watch<T> {origin source}\n    public let owner: ref{source}/Log\n    public let last: Option<ref{source}/T>\n    public init(owner: ref{source}/Log)\n        self.owner = owner\n        self.last = .None\n" +
        "func cell<T>(arena: ref/Arena, first: Option<T>) -> ref{arena}/Option<T> => $abort(\"no\")\nfunc cellOf<T>(arena: ref/Arena, first: T, other: Option<T>) -> ref{arena}/Option<T> => $abort(\"no\")\n" +
        "func watch<T>(owner: ref{origin q}/Log, first: Option<T>) -> Watch<T>{q} => $abort(\"no\")\nfunc look(c: ref/Option<ref{origin e}/Log>) -> i32 => 0\nfunc of(c: bool, arena: ref/Arena, main: ref/Log, spare: ref/Log) -> i32\n    var own = Log.init(1)\n";

    private const string ReferenceCases = "func identity<T>(value: T) -> T => value@move\nfunc kr1(x: ref/Option<i64>) -> i32 => 0\nfunc kb1(x: ref/i64) -> i32 => 0\nfunc w(n: ref/i64, m: i64) -> i32\n";

    private const string ExpectedReferents = "struct Box<T>\n    public let value: T\n    public init(value: T) => self.value = value@move\nfunc wrap<T>(value: T) -> Box<T> => Box.init(value@move)\nfunc inspectBox(box: ref/Box<i64>) -> () => ()\nfunc w() -> i32\n";

    private const string HeldDeclarations = "func identity<T>(v: T) -> T => v@move\nfunc f(x: i64) -> i32 => 0\nfunc ft(x: (i64, i32)) -> i32 => 0\nfunc fa(x: Array<i64>) -> i32 => 0\nfunc fd(x: Dictionary<string, i64>) -> i32 => 0\nfunc k(c: bool, d: bool) -> i32\n";

    private const string ContractWaits = "func ow<T>(a: T) -> Option<T> => .Some(a@move)\nfunc ow<T>(a: T, b: i32) -> Option<T> => .Some(a@move)\nfunc idt<X>(x: X) -> X => x@move\nfunc peek<X>(x: ref/X) -> i32 => 0\nfunc tk(a: Option<Option<Option<ref{origin k}/i32>>>) -> Option<Option<Option<ref{k}/i32>>> => a\nstruct Two<T>\n    public let a: T\n    public let b: i32\n    public init(a: T)\n        self.a = a@move\n        self.b = 0\n    public init(a: T, b: i32)\n        self.a = a@move\n        self.b = b\nlet n = w()\nfunc w() -> i32\n    var m: i32 = 3\n";

    private const string ContractRecords = "func w3<T>(a: T) -> i32 => 0\nfunc w3<T>(a: T, b: i32) -> i32 => 1\nfunc ad<T>(a: T) -> T => a@move\nfunc ad<T>(a: T, b: Option<T>) -> T => a@move\nfunc idt<X>(x: X) -> X => x@move\nfunc chs(a: Option<Option<Option<i32>>>) -> i32 => 1\nfunc chs(a: Option<i64>) -> i32 => 2\nfunc ch2(a: Option<Option<i32>>, b: i32) -> i32 => 1\nfunc ch2(a: i32, b: Option<Option<i32>>) -> i32 => 2\nfunc bad(a: i32, b: i32) -> i32 => 0\nfunc g3<T>(a: T) -> Option<T> => .Some(a@move)\nfunc g3<T>(a: T, b: i32) -> Option<T> => .Some(a@move)\nfunc g3<T>(a: T, b: i32, c: i32) -> i32 => 0\nfunc h3<T>(a: T, b: i32, c: i32) -> i32 => 0\nfunc h3<T>(a: T) -> Option<T> => .Some(a@move)\nfunc h3<T>(a: T, b: i32) -> Option<T> => .Some(a@move)\nlet n = w()\nfunc w() -> i32\n    let m: i32 = 3\n    let mo: Option<i32> = .None\n";

    // A row is (unit, form, program, records). Its verdict comes from SPEC, never from a build: records is empty for a valid program, which
    // also generates, and otherwise lists each expected Error as `Code: source line` (see CompilationTestHelper.AssertRecordsAtLines). unit
    // guard: the row runs today and must keep passing. Any other marker names the unit or PLAN row that the row came with; an Explicit row
    // is Explicit until its PLAN row closes and its unit removes the marker. `dotnet xUnitTest.dll -class <class> -explicit only` runs those.
    [Theory]
    // SPEC 14.9.2 step 2 (revision B's B1; the sentence is on dev): sources that differ only in safe reference layers over one Type, or are literals of
    // it, have that common Type and are value-read, in a `let`, as a call argument, nested and in a `match`. Their twins misfit (q1n, q1fl).
    [InlineData("guard", "p41", Sources + SourcesBody + "    let t = identity(if c => u@ref else => 1)\n    return r\n", "")]
    [InlineData("guard", "q1a", Sources + SourcesBody + "    let t = identity(if c => 1 else => u@ref)\n    return r\n", "")]
    [InlineData("guard", "q1k", Sources + SourcesBody + "    let t = identity(match d\n        true => u@ref\n        false => 1\n    )\n    return r\n", "")]
    [InlineData("guard", "q1b", Sources + SourcesBody + "    r = g(if c => u@ref else => 1)\n    return r\n", "")]
    [InlineData("guard", "q1c", Sources + SourcesBody + "    r = h2(if c => u@ref else => 1, y)\n    return r\n", "")]
    [InlineData("guard", "q1d", Sources + SourcesBody + "    let j = if c => u@ref else => 1\n    return r\n", "")]
    [InlineData("guard", "q1dg", Sources + SourcesBody + "    let j = if c => (u@ref) else => 1\n    return j\n", "")]
    [InlineData("guard", "q1dc", Sources + SourcesBody + "    let j = if c => (identity(u@uniq)) else => 1\n    return j\n", "")]
    [InlineData("guard", "q1h", Sources + SourcesBody + "    let t = identity(if c => (if d => u@ref else => 1) else => y)\n    return r\n", "")]
    [InlineData("guard", "q1f", RefSources + "    return one(if c => w else => 1)\n", "")]
    [InlineData("guard", "q1e", RefSources + "    return fo(if c => w else => 1)\n", "")]
    [InlineData("guard", "q1eg", RefSources + "    let v: i64 = (identity(w))\n    return fo(v)\n", "")]
    [InlineData("guard", "q1i", RefSources + "    return inspect(if c => w else => 1)\n", "")]
    [InlineData("guard", "t01", RefSources + "    return one(if c => w else => identity(w))\n", "")]
    [InlineData("guard", "t03", RefSources + "    return one(if c => w else => x)\n", "")]
    [InlineData("guard", "t04", RefSources + "    return fo(if c => w else => identity(w))\n", "")]
    [InlineData("guard", "r_one", RefSources + "    return one(if c => w else => w)\n", "")]
    [InlineData("guard", "q1n", RefSources + "    return one(if c => w else => true)\n", "*: return one(if c => w else => true) | ...")]
    [InlineData("guard", "q1fl", RefSources + "    let j = if c => w else => 2.5\n    return 0\n", "*: let j = if c => w else => 2.5 | ...")]

    // SPEC 14.9.2 steps 1-2, 3.5.3, 10.5.1 (DECISIONS R7-M212): a join that decides at step 2 with no source awaiting its position forms
    // the common Type and each reference source is value-read at it: in a `let`, as an argument, in a Tuple element, as an anonymous
    // function's result, in a `match`, a `loop` and a nested selection, and from a `uniq` source, which adds no borrow (r2-dl ... rv3-uql;
    // before, the reference was lowered unread). Under a call's argument probe beside a part awaiting its call, the sources meet step 1's
    // Type under each candidate (r2-m1 ... r2-m8); an anonymous function fits no i64 (r2-m6).
    [InlineData("guard", "r2-dl", ReadSources + "    let y = if c => w else => id(x)\n    return one(y)\n", "")]
    [InlineData("guard", "r2-dp", ReadSources + "    return one(if c => w else => id(x))\n", "")]
    [InlineData("guard", "r2-dt", ReadSources + "    let t = (if c => w else => id(x), 1)\n    return one(t.0)\n", "")]
    [InlineData("guard", "r2-dr", ReadSources + "    let f = func [c, w, x] () => if c => w else => id(x)\n    return one(f())\n", "")]
    [InlineData("guard", "rv3-mt", ReadSources + "    let y = match o\n        .Some(let n) => n\n        .None => id(x)\n    return one(y)\n", "")]
    [InlineData("guard", "rv3-lp", ReadSources + "    let y = loop\n        if c => exit w\n        exit id(x)\n    return one(y)\n", "")]
    [InlineData("guard", "rv3-nj", ReadSources + "    let y = if c => (if d => w else => v) else => id(x)\n    return one(y)\n", "")]
    [InlineData("guard", "rv3-uql", ReadSources + "    let y = if c => u else => id(x)\n    bump(u)\n    return one(y)\n", "")]
    [InlineData("guard", "r2-m1", ReadSources + "    return one(if c => w else if d => x else => make())\n", "")]
    [InlineData("guard", "r2-m2", "func h(v: i64) -> bool => true\nfunc h(v: i32) -> i32 => 0\n" + ReadSources + "    let y = h(if c => w else if d => x else => make())\n    let z: bool = y\n    return 0\n", "")]
    [InlineData("guard", "r2-m3", ReadSources + "    return one(if c => w else => (if d => x else => make()))\n", "")]
    [InlineData("guard", "r2-m4", "func fq(p: (i64, i32)) -> i32 => 0\n" + ReadSources + "    return fq((if c => w else if d => x else => make(), 1))\n", "")]
    [InlineData("guard", "r2-m5", "func fq(p: (i64, i32)) -> bool => true\nfunc fq(p: (i32, i32)) -> i32 => 0\n" + ReadSources + "    let y = fq((if c => w else if d => x else => make(), 1))\n    let z: bool = y\n    return 0\n", "")]
    [InlineData("guard", "r2-m7", ReadSources + "    return one(if c => w else if d => x else => id(1))\n", "")]
    [InlineData("guard", "r2-m8", "func make<T>() -> T => $abort(\"make\")\nfunc fq(p: (i32, i32)) -> bool => true\nfunc fq(p: (ref{origin a}/i32, i32)) -> i32 => 0\nfunc k(c: bool, d: bool, n: ref/i32, v: i32) -> i32\n    let q = fq((if c => n else if d => v else => make(), 1))\n    let z: bool = q\n    return 0\n", "")]
    [InlineData("guard", "r2-m6", ReadSources + "    return one(if c => w else if d => x else => func [] () => 1)\n", "NoApplicableOverload_Kd: return one(if c => w else if d => x else => func [] () => 1)")]

    // SPEC 14.9.2 steps 2-4 with 10.5.1, 10.2.1, 10.5.3 (PLAN G1723, R7-M221): at a selection, `do`, `loop` or inferred anonymous-function
    // result with no step-1 Type, each source is classified as a call argument would be: an independently typable one (a typed value, a
    // call with one applicable candidate, a reference that needs no S, `keep<2>` included) forms step 2's Type, and a checked one waits
    // and is bound at it by step 3, so a typed source never becomes a checked one's Type alone (g-i, g-te, p2-ao, rv-li, r5b-jt: the join's
    // record; G1336's forms and fr-* accepted). Where a position forms no Type its waiting parts take their own Types in 10.5.1's order:
    // literal defaults, then nested calls, then anonymous functions (rv-cc, r3-tm, r3-cs, r5-tf, r5-cfj before r5-jft's checked function;
    // r5-jf, r5-mkj and r5-ncf keep the innermost join's record), each its own check (rv5-cfu, rv5-cfm: two independent records; r5-du:
    // one). A typed join waits only for a decider that reads its parts (p2-ai, p2-acn). Under a call an explicit reference that needs no
    // S is a typed part (r5b-ca, rv5b-ol: no common Type, as their controls r5b-can; r5b-pw, a partly written list, and c3-rqo, an
    // overloaded requirement, need S; c3-rq, a requirement reference, needs none). g586h6
    // leaves G443's interim: its places are formed part by part (i32, `u@ref` value-read).
    [InlineData("guard", "g-i", "func k(c: bool, w: ref/i64, x: i64, o: Option<i64>) -> i32\n    let y = if c => Option.Some(w) else => o\n    return 0\n", "TypeMismatch_Kd: let y = if c => Option.Some(w) else => o")]
    [InlineData("guard", "g-te", "func k(c: bool, w: ref/i64, x: i64, o: Option<i64>) -> i32\n    let t = (if c => Option.Some(w) else => o, 1)\n    return 0\n", "TypeMismatch_Kd: let t = (if c => Option.Some(w) else => o, 1)")]
    [InlineData("guard", "g-n", "func mk(v: ref/i64) -> Option<ref/i64> => .Some(v)\nfunc k(c: bool, w: ref/i64, x: i64, o: Option<i64>) -> i32\n    let y = if c => mk(w) else => o\n    return 0\n", "TypeMismatch_Kd: let y = if c => mk(w) else => o")]
    [InlineData("guard", "g-g", "func wrap<T>(v: T) -> Option<T> => .Some(v@move)\nfunc k(c: bool, w: ref/i64, x: i64, o: Option<i64>) -> i32\n    let y = if c => wrap(w) else => o\n    return 0\n", "TypeMismatch_Kd: let y = if c => wrap(w) else => o")]
    [InlineData("guard", "g-z", "func k(c: bool, w: ref/i64, x: i64, o: Option<i64>) -> i32\n    let y = if c => Option.Some(x) else => Option.None\n    let z: Option<i64> = y\n    return 0\n", "")]
    [InlineData("guard", "g-1336", "func k(c: bool, p: Option<i32>) -> i32\n    let y = if c => p@move else => .None\n    return 0\n", "")]
    [InlineData("guard", "g-d", "func k(c: bool, w: ref/i64, x: i64, o: Option<i64>) -> i32\n    let y = if c => .Some(w) else => o\n    let z: Option<i64> = y\n    return 0\n", "")]
    [InlineData("guard", "g-c2", "func mk2(v: ref/i64) -> Option<ref/i64> => .Some(v)\nfunc mk2<T>(v: ref/T) -> Option<i64> => .None\nfunc k(c: bool, w: ref/i64, x: i64, o: Option<i64>) -> i32\n    let y = if c => mk2(w) else => o\n    let z: Option<i64> = y\n    return 0\n", "")]
    [InlineData("guard", "g-r", "func k(c: bool, w: ref/i64, r: Result<i64, i32>) -> i32\n    let y = if c => Result.Ok(w) else => r\n    let z: Result<i64, i32> = y\n    return 0\n", "")]
    [InlineData("guard", "g-zn", "func k(c: bool, w: ref/i64, x: i64, o: Option<i64>) -> i32\n    let y = if c => o else => Option.None\n    let z: Option<i64> = y\n    return 0\n", "")]
    [InlineData("guard", "g-id", "func id<T>(v: T) -> T => v@move\nfunc k(c: bool, w: ref/i64, x: i64, o: Option<i64>) -> i32\n    let y = if c => x else => id(1)\n    let z: i64 = y\n    return 0\n", "")]
    [InlineData("guard", "g-wr", "func id<T>(v: T) -> T => v@move\nfunc k(c: bool, w: ref/i64, x: i64, o: Option<i64>) -> i32\n    let y = if c => id(w) else => x\n    let z: i64 = y\n    return 0\n", "")]
    [InlineData("guard", "g-ret", "func k(c: bool, w: ref/i64, o: Option<i64>) -> Option<i64>\n    return if c => Option.Some(w) else => o\n", "")]
    [InlineData("guard", "p2-ao", "func id<T>(v: T) -> T => v@move\nfunc k(c: bool, d: bool, w: ref/i64, x: i64, z: i64, o: Option<i64>) -> i32\n    let a = [if c => Option.Some(w) else => o, o]\n    return 0\n", "TypeMismatch_Kd: let a = [if c => Option.Some(w) else => o, o]")]
    [InlineData("guard", "p2-do", "func id<T>(v: T) -> T => v@move\nfunc k(c: bool, d: bool, w: ref/i64, x: i64, z: i64, o: Option<i64>) -> i32\n    let m = [\"a\": if c => Option.Some(w) else => o, \"b\": o]\n    return 0\n", "TypeMismatch_Kd: let m = [\"a\": if c => Option.Some(w) else => o, \"b\": o]")]
    [InlineData("guard", "p2-an", "func id<T>(v: T) -> T => v@move\nfunc k(c: bool, d: bool, w: ref/i64, x: i64, z: i64, o: Option<i64>) -> i32\n    let a = [if c => (if d => Option.Some(w) else => o) else => o, o]\n    return 0\n", "TypeMismatch_Kd: let a = [if c => (if d => Option.Some(w) else => o) else => o, o]")]
    [InlineData("guard", "p2-ad", "func id<T>(v: T) -> T => v@move\nfunc k(c: bool, d: bool, w: ref/i64, x: i64, z: i64, o: Option<i64>) -> i32\n    let a = [if c => .Some(w) else => o, o]\n    return 0\n", "")]
    [InlineData("guard", "p2-az", "func id<T>(v: T) -> T => v@move\nfunc k(c: bool, d: bool, w: ref/i64, x: i64, z: i64, o: Option<i64>) -> i32\n    let a = [if c => o else => Option.None, o]\n    return 0\n", "")]
    [InlineData("guard", "p2-al", "func id<T>(v: T) -> T => v@move\nfunc k(c: bool, d: bool, w: ref/i64, x: i64, z: i64, o: Option<i64>) -> i32\n    let a = [if c => x else => id(1), z]\n    return 0\n", "")]
    [InlineData("guard", "p2-acl", "func id<T>(v: T) -> T => v@move\nfunc k(c: bool, d: bool, w: ref/i64, x: i64, z: i64, o: Option<i64>) -> i32\n    let a = [if c => id(1) else => id(2), 1]\n    return 0\n", "")]
    [InlineData("guard", "p2-ai", "func id<T>(v: T) -> T => v@move\nfunc k(c: bool, d: bool, w: ref/i64, x: i64, z: i64, o: Option<i64>) -> i32\n    let a = [if c => x else => id(1), 1]\n    return 0\n", "")]
    [InlineData("guard", "p2-di", "func id<T>(v: T) -> T => v@move\nfunc k(c: bool, d: bool, w: ref/i64, x: i64, z: i64, o: Option<i64>) -> i32\n    let m = [\"a\": if c => x else => id(1), \"b\": 1]\n    return 0\n", "")]
    [InlineData("guard", "p2-ani", "func id<T>(v: T) -> T => v@move\nfunc k(c: bool, d: bool, w: ref/i64, x: i64, z: i64, o: Option<i64>) -> i32\n    let a = [if c => (if d => w else => id(1)) else => x, 1]\n    return 0\n", "")]
    [InlineData("guard", "p2-ati", "func id<T>(v: T) -> T => v@move\nfunc k(c: bool, d: bool, w: ref/i64, x: i64, z: i64, o: Option<i64>) -> i32\n    let a = [(if c => x else => id(1), z), (3, 4)]\n    return 0\n", "")]
    [InlineData("guard", "p2-acn", "func id<T>(v: T) -> T => v@move\nfunc k(c: bool, d: bool, w: ref/i64, x: i64, z: i64, o: Option<i64>) -> i32\n    let a = [if c => id(1) else => id(2)]\n    return 0\n", "")]
    [InlineData("guard", "p2-acc", "func id<T>(v: T) -> T => v@move\nfunc k(c: bool, d: bool, w: ref/i64, x: i64, z: i64, o: Option<i64>) -> i32\n    let a = [if c => id(1) else => id(2), x]\n    return 0\n", "")]
    [InlineData("guard", "rv-li", "func k() -> i32\n    let f = func [] (c: bool, w: ref/i64, v: Option<i64>) => if c => Option.Some(w) else => v\n    return 0\n", "TypeMismatch_Kd: let f = func [] (c: bool, w: ref/i64, v: Option<i64>) => if c => Option.Some(w) else => v")]
    [InlineData("guard", "rv-af", "func k(c: bool, g1: (i64) -> i64, x: i64) -> i64\n    let f = if c => g1@move else => func [] (v) => v\n    return f(x)\n", "")]
    [InlineData("guard", "rv-afh", "func k(c: bool, g1: (i64) -> i64, x: i64) -> i64\n    let f = if c => g1@move else => func [] (v: i32) -> i32 => v\n    return f(x)\n", "TypeMismatch_Kd: let f = if c => g1@move else => func [] (v: i32) -> i32 => v")]
    [InlineData("guard", "rv-ait", "func twice(v: i64) -> i64 => v\nfunc k(c: bool, x: i64) -> i64\n    let f = if c => twice else => func [] (v) => v\n    return f(x)\n", "TypeMismatch_Kd: let f = if c => twice else => func [] (v) => v")]
    [InlineData("guard", "rv-ls", "func ap(f: (bool, ref/i64, Option<i64>) -> Option<i64>) -> i32 => 0\nfunc k() -> i32\n    return ap(func [] (c, w, v) => if c => Option.Some(w) else => v)\n", "")]
    [InlineData("guard", "rv-lg", "func ap2<T>(x: T, f: (bool, ref/i64, T) -> T) -> T => x@move\nfunc k(o: Option<i64>) -> Option<i64>\n    return ap2(o, func [] (c, w, v) => if c => Option.Some(w) else => v)\n", "")]
    [InlineData("guard", "rv-tc", "func id<T>(v: T) -> T => v@move\nfunc k(c: bool, x: i64, t: (i64, i64)) -> i64\n    let y = if c => (x, id(1)) else => t\n    return y.1\n", "")]
    [InlineData("PLAN G2977", "mp", "func id<T>(v: T) -> T => v@move\nfunc make<T>() -> T => $abort(\"make\")\nfunc k(c: bool) -> i32\n    let y = if c => id(1) else => make()\n    let z: i32 = y\n    return z\n", "")] // SPEC 14.9.2 step 3: a default inside a call reaches the call without one, from either side (pm), through nested calls.
    [InlineData("PLAN G2977", "pm", "func id<T>(v: T) -> T => v@move\nfunc make<T>() -> T => $abort(\"make\")\nfunc k(c: bool) -> i32\n    let y = if c => make() else => id(id(1))\n    let z: i32 = y\n    return z\n", "")]
    [InlineData("PLAN G2977", "pp", "func make<T>() -> T => $abort(\"make\")\nfunc k(c: bool) -> i32\n    let y = if c\n        make()\n    else\n        (make())\n    return 0\n", "UnboundTypeArgument_Kd: make() | UnboundTypeArgument_Kd: (make())")]
    [InlineData("guard", "rv-tcn", "func id<T>(v: T) -> T => v@move\nfunc k(c: bool, x: i64) -> i64\n    let y = if c => (x, id(1)) else => (x, id(2))\n    return y.0\n", "")]
    [InlineData("guard", "rv-cc", "func id<T>(v: T) -> T => v@move\nfunc k(c: bool) -> i32\n    let y = if c => id(1) else => id(2)\n    let z: i32 = y\n    return z\n", "")]
    [InlineData("guard", "fr-clos1", "func id<T>(v: T) -> T => v@move\nfunc k(c: bool) -> i32\n    let f = func [] () => id(1)\n    let z: i32 = f()\n    return z\n", "")]
    [InlineData("guard", "fr-cons1", "func k(c: bool) -> i32\n    let f = func [] () => Option.Some(1)\n    let z: Option<i32> = f()\n    return 0\n", "")]
    [InlineData("guard", "r3-tm", "func id<T>(v: T) -> T => v@move\nfunc k(c: bool, x: i64) -> i32\n    let y = if c => (1, id(1)) else => (x, id(2))\n    let z: (i64, i32) = y\n    return 0\n", "")]
    [InlineData("guard", "r3-cs", "func id<T>(v: T) -> T => v@move\nfunc k(c: bool) -> i32\n    let y = if c => Option.Some(1) else => .None\n    let z: Option<i32> = y\n    return 0\n", "")]
    [InlineData("guard", "r3-tcc", "func id<T>(v: T) -> T => v@move\nfunc k(c: bool, x: i64) -> i32\n    let y = if c => (x, id(1)) else => (id(2), id(3))\n    let z: (i64, i32) = y\n    return 0\n", "")]
    [InlineData("guard", "r3-ft", "func id<T>(v: T) -> T => v@move\nfunc k(c: bool) -> i32\n    let f = func [] (d: bool) => if d => id(1) else => id(2)\n    let z: i32 = f(c)\n    return z\n", "")]
    [InlineData("guard", "r3-cf", "func id<T>(v: T) -> T => v@move\nfunc k(c: bool) -> i32\n    let y = if c => id(1) else => id(2.0)\n    return 0\n", "TypeMismatch_Kd: let y = if c => id(1) else => id(2.0)")]
    [InlineData("guard", "r3-lc", "func id<T>(v: T) -> T => v@move\nfunc k(c: bool) -> i32\n    let y = if c => 1 else => id(2.0)\n    return 0\n", "NoApplicableOverload_Kd: let y = if c => 1 else => id(2.0)")]
    [InlineData("guard", "r3-dcn", "func id<T>(v: T) -> T => v@move\nfunc k(c: bool) -> i32\n    let a = [\"a\": if c => id(1) else => id(2)]\n    let z: Dictionary<string, i32> = a@move\n    return 0\n", "")]
    [InlineData("guard", "fr-ref", "func idg<T>(v: T) -> T => v@move\nfunc k(c: bool, t: (i64) -> i64) -> i32\n    let y = if c => t@move else => idg\n    let z: (i64) -> i64 = y@move\n    return 0\n", "")]
    [InlineData("guard", "fr-caseo", "func k(c: bool, ow: Option<ref{origin a}/i64>) -> i32\n    let y = if c => ow else => .None\n    return 0\n", "")]
    [InlineData("guard", "fr-cl", "func k(c: bool, t: (i64) -> i64) -> i32\n    let y = if c => t@move else => func [] (v) => v\n    let z: (i64) -> i64 = y@move\n    return 0\n", "")]
    [InlineData("guard", "fr-litw", "func id<T>(v: T) -> T => v@move\nfunc k(c: bool, d: bool, w: ref/i64, x: i64, o: Option<i64>) -> i32\n    let y = if c => w else if d => 1 else => id(2)\n    let z: i64 = y\n    return 0\n", "")]
    [InlineData("guard", "fr-arri", "func k(c: bool, d: bool, w: ref/i64, x: i64, o: Option<i64>) -> i32\n    let a = [if c => Option.Some(w) else => o]\n    return 0\n", "TypeMismatch_Kd: let a = [if c => Option.Some(w) else => o]")]
    [InlineData("guard", "fr-empty", "func mk() -> Array<i64> => [1]\nfunc k(c: bool) -> i32\n    let y = if c => mk() else => []\n    let z: Array<i64> = y@move\n    return 0\n", "")]
    [InlineData("guard", "fr-emptyd", "func md() -> Dictionary<string, i64> => [\"a\": 1]\nfunc k(c: bool) -> i32\n    let y = if c => md() else => [:]\n    let z: Dictionary<string, i64> = y@move\n    return 0\n", "")]
    [InlineData("guard", "r3-ema", "func mk() -> Array<i64> => [1]\nfunc k(c: bool) -> i32\n    let y = if c => [] else => mk()\n    let z: Array<i64> = y@move\n    return 0\n", "")]
    [InlineData("guard", "r4-f3emu", "func mk() -> Array<i64> => [1]\nfunc rep<T>(v: T) -> Array<T> => [v@move]\nfunc k(c: bool, d: bool, x: i64) -> i32\n    let y = if c => mk() else if d => rep(x) else => []\n    let z: Array<i64> = y@move\n    return 0\n", "")]
    [InlineData("guard", "r4-f3emd", "func md() -> Dictionary<string, i64> => [\"a\": 1]\nfunc one<T>(v: T) -> Dictionary<string, T> => [\"a\": v@move]\nfunc k(c: bool, d: bool, x: i64) -> i32\n    let y = if c => md() else if d => one(x) else => [:]\n    let z: Dictionary<string, i64> = y@move\n    return 0\n", "")]
    [InlineData("guard", "r4-rremt", "func mkt() -> (Array<i64>, i32) => ([1], 2)\nfunc k(c: bool) -> i32\n    let y = if c => mkt() else => ([], 2)\n    let z: (Array<i64>, i32) = y@move\n    return 0\n", "")]
    [InlineData("guard", "r4-rremn", "func mkaa() -> Array<Array<i64>> => [[1]]\nfunc k(c: bool) -> i32\n    let y = if c => mkaa() else => [[]]\n    let z: Array<Array<i64>> = y@move\n    return 0\n", "")]
    [InlineData("guard", "r4-rremd", "func md() -> Dictionary<string, i64> => [\"a\": 1]\nfunc md2<T>(v: T) -> Dictionary<string, T> => [\"a\": v@move]\nfunc k(c: bool, d: bool, x: i64) -> i32\n    let y = if c => md() else if d => md2(x) else => [:]\n    let z: Dictionary<string, i64> = y@move\n    return 0\n", "")]
    [InlineData("guard", "rv4-tdk", "func one<T>(v: T) -> Dictionary<string, T> => [\"a\": v@move]\nfunc k(c: bool, x: i64) -> i32\n    let y = if c => ([:], x) else => (one(1), x)\n    let z: (Dictionary<string, i32>, i64) = y@move\n    return 0\n", "")]
    [InlineData("guard", "rv4-cje", "func k(c: bool) -> i32\n    let w = [if c => [] else => [1]]\n    let z: Array<Array<i32>> = w@move\n    return 0\n", "")]
    [InlineData("guard", "r5-tf", "func k(c: bool, x: i64) -> i32\n    let t = if c => (x, func [] () => 1) else => (x, (return 0))\n    return t.1()\n", "")]
    [InlineData("guard", "r5-cfn", "func k(c: bool) -> i32\n    let a = [if c => func [] () => 1 else => (return 0)]\n    return a[0]()\n", "")]
    [InlineData("guard", "r5-cfj", "func mkf<T>(v: T) -> () -> T => $abort(\"never\")\nfunc k(c: bool) -> i32\n    let f = if c => mkf(1) else => func [] () => 2\n    let z: () -> i32 = f@move\n    return 0\n", "")]
    [InlineData("guard", "r5-jft", "func k(c: bool, t: (i64) -> i64) -> i64\n    let y = if c => t@move else => func [] (v: i64) => v\n    let z: (i64) -> i64 = y@move\n    return z(1)\n", "")]
    [InlineData("guard", "r5-jf", "func k(c: bool) -> i32\n    let f = if c => func [] () => 1 else => func [] () => 2\n    return f()\n", "TypeMismatch_Kd: let f = if c => func [] () => 1 else => func [] () => 2")]
    [InlineData("guard", "r5-mkj", "func k(c: bool) -> i32\n    let g = func [] (d: bool) => if d => func [] () => 1 else => func [] () => 2\n    return g(c)()\n", "TypeMismatch_Kd: let g = func [] (d: bool) => if d => func [] () => 1 else => func [] () => 2")]
    [InlineData("guard", "r5-ncf", "func id<T>(v: T) -> T => v@move\nfunc k(c: bool, d: bool) -> i32\n    let y = if d => (if c => id(1) else => id(2.0)) else => (return 0)\n    return 0\n", "TypeMismatch_Kd: let y = if d => (if c => id(1) else => id(2.0)) else => (return 0)")]
    [InlineData("guard", "r5b-jt", "func idg<T>(v: T) -> T => v@move\nfunc k(c: bool, t: (i64) -> i64) -> i64\n    let y = if c => t@move else => idg<i64>\n    return 0\n", "TypeMismatch_Kd: let y = if c => t@move else => idg<i64>")]
    [InlineData("guard", "r5b-jx", "func idg<T>(v: T) -> T => v@move\nfunc k(c: bool) -> i32\n    let f = if c => idg<i32> else => idg<i64>\n    return 0\n", "TypeMismatch_Kd: let f = if c => idg<i32> else => idg<i64>")]
    [InlineData("guard", "r5b-jl", "func keep<length N>(a: [N of i32]) -> [N of i32] => a\nfunc k(c: bool) -> i32\n    let p = if c => (keep<2>, 1) else => (keep<2>, 2)\n    return p.0([4, 7])[1] + p.1\n", "")]
    [InlineData("guard", "rv5-cfu", "func k(c: bool, x: i64, s: string) -> i32\n    let t = if c => (x, func [] (v) => v) else => (s, (return 0))\n    return 0\n", "TypeMismatch_Kd: let t = if c => (x, func [] (v) => v) else => (s, (return 0)) | UnresolvedBinding_Kd: let t = if c => (x, func [] (v) => v) else => (s, (return 0))")]
    [InlineData("guard", "rv5-cfm", "func make<T>() -> T => $abort(\"make\")\nfunc k(c: bool, x: i64, s: string) -> i32\n    let t = if c => (x, make()) else => (s, (return 0))\n    return 0\n", "TypeMismatch_Kd: let t = if c => (x, make()) else => (s, (return 0)) | UnboundTypeArgument_Kd: let t = if c => (x, make()) else => (s, (return 0))")]
    [InlineData("guard", "r5-du", "func k(c: bool) -> i32\n    let f = if c => func [] (v) => v else => (return 0)\n    return 0\n", "UnresolvedBinding_Kd: let f = if c => func [] (v) => v else => (return 0)")]
    [InlineData("guard", "r5b-ca", "func idg<T>(v: T) -> T => v@move\nfunc apply<F>(f: F) -> i32 => 0\nfunc k(c: bool, t: (i64) -> i64) -> i32\n    return apply(if c => t@move else => idg<i64>)\n", "NoApplicableOverload_Kd: return apply(if c => t@move else => idg<i64>)")]
    [InlineData("guard", "r5b-can", "func inc(v: i64) -> i64 => v\nfunc apply<F>(f: F) -> i32 => 0\nfunc k(c: bool, t: (i64) -> i64) -> i32\n    return apply(if c => t@move else => inc)\n", "NoApplicableOverload_Kd: return apply(if c => t@move else => inc)")]
    [InlineData("R7-I2 G1936", "rv5b-ol", "func idg<T>(v: T) -> T => v@move\nfunc pick<F>(p: (F, i32)) -> i32 => 1\nfunc pick<F>(p: (F, string)) -> i32 => 2\nfunc k(c: bool, t: (i64) -> i64) -> i32\n    return pick(if c => (t@move, 1) else => (idg<i64>, 2))\n", "NoApplicableOverload_Kd: return pick(if c => (t@move, 1) else => (idg<i64>, 2))")] // I: the place .0 below F holds typed parts with no common Type, so each candidate is inapplicable (SPEC 10.5.1 paragraph 2), as r5b-ca at a bare slot.
    [InlineData("guard", "r5b-pw", "func two<A, B>(a: A, b: B) -> A => a@move\nfunc k(c: bool) -> i32\n    let f = if c => two<i32> else => two<i32>\n    return 0\n", "NoApplicableOverload_Kd: let f = if c => two<i32> else => two<i32>")]
    [InlineData("guard", "s-lk", "func keep<length N>(a: [N of i32]) -> [N of i32] => a\nfunc k() -> i32\n    let factory = func [] () => keep<2>\n    let f = factory()\n    return f([4, 7])[1]\n", "")]
    [InlineData("guard", "c3-rq", "func k<T>(c: bool, a: T) -> i32\n    T is Comparable\n    let f = if c => T.compare else => T.compare\n    return 0\n", "")]
    [InlineData("guard", "c3-rqo", "contract Picks\n    func pick(self: ref/Self) -> i32\n    func pick(self: ref/Self, x: i32) -> i32\nfunc k<T>(c: bool, a: T) -> i32\n    T is Picks\n    let f = if c => T.pick else => T.pick\n    return 0\n", "AmbiguousBinding_Kd: let f = if c => T.pick else => T.pick")]
    [InlineData("guard", "g586h6", Sources + SourcesBody + "    let j = if c => (identity(1), u@ref) else => (2, y)\n    return r\n", "")]

    // SPEC 4.3.1, 10.5.1, 14.9.2 step 3 (PLAN G1123 (a)): an empty list or Dictionary literal is a literal without a default: at a join it
    // waits and step 3 binds it at the Type the other sources form (d2, d2d, gdv); it is no element evidence (ArrayBindingTest's rows),
    // but it is kind evidence: beside a literal, a Tuple, a fill or a Dictionary literal it is the join's one shape mismatch (iel, ielt,
    // ief, ead; F's ruling 195).
    [InlineData("guard", "d2", "func rep<T>(v: T) -> Array<T> => [v@move]\nfunc k(c: bool) -> i32\n    let y = if c => rep(1) else => []\n    let z: Array<i32> = y@move\n    return 0\n", "")]
    [InlineData("guard", "d2d", "func one<T>(v: T) -> Dictionary<string, T> => [\"a\": v@move]\nfunc k(c: bool) -> i32\n    let y = if c => one(1) else => [:]\n    let z: Dictionary<string, i32> = y@move\n    return 0\n", "")]
    [InlineData("guard", "gdv", "func k(c: bool) -> i32\n    let y = if c => [\"a\": []] else => [\"b\": [1]]\n    let z: Dictionary<string, Array<i32>> = y@move\n    return 0\n", "")]
    [InlineData("guard", "iel", "func k(c: bool) -> i32\n    let y = if c => 1 else => []\n    return 0\n", "TypeMismatch_Kd: let y = if c => 1 else => []")]
    [InlineData("guard", "ielt", "func k(c: bool) -> i32\n    let y = if c => (1, 2) else => []\n    return 0\n", "TypeMismatch_Kd: let y = if c => (1, 2) else => []")]
    [InlineData("guard", "ief", "func k(c: bool) -> i32\n    let y = if c => [2 of 1] else => []\n    return 0\n", "TypeMismatch_Kd: let y = if c => [2 of 1] else => []")]
    [InlineData("guard", "ead", "func k(c: bool) -> i32\n    let y = if c => [] else => [:]\n    return 0\n", "TypeMismatch_Kd: let y = if c => [] else => [:]")]

    // SPEC 14.9.2 step 2: a source holding a literal default or a waiting part supplies no candidate, so the Type is formed part by part, each part as
    // the step finds one, the sentence above included.
    [InlineData("guard", "p46", Sources + SourcesBody + "    let t = identity(if c => (u@ref, 1) else => (y, 2))\n    return r\n", "")]
    [InlineData("G729", "r18", Sources + SourcesBody + "    let j = if c => (u@ref, 1) else => (1, y)\n    return r\n", "")]
    [InlineData("G729", "s07", Sources + SourcesBody + "    let t = identity(if c => (u@ref, 1) else => (1, y))\n    return r\n", "")]
    [InlineData("G729", "s08", RefSources + "    return ft(if c => (w, 1) else => (1, 2))\n", "")]

    // SPEC 14.9.2 step 2, 4.3.1 (revision B's B2-B4): an array literal source with every element typed is Array<T> and compared whole, so Array<ref/i32>
    // beside Array<i32> has no common Type and the argument waits; elements of one literal agree (4.3.1).
    [InlineData("guard", "q3b", Sources + SourcesBody + "    r = g(if c => [x] else => identity([x]))\n    return r\n", "")]
    [InlineData("guard", "p3f", LengthSources + "    return g(if c => [1@i64, 2@i64] else => zeros())\n", "*: return g(if c => [1@i64, 2@i64] else => zeros()) | ...")]
    [InlineData("guard", "q2a", Sources + SourcesBody + "    let j = if c => [u@ref] else => [y]\n    return r\n", "")] // V (O-352 (a)): the element place [u@ref, y] meets at i32 once the literals wait whole (R7-I2 d2 U3).
    [InlineData("R7-I2 G1841", "r01", Sources + SourcesBody + "    r = ha([u@ref, y])\n    return r\n", "")] // V (SPEC 10.5.1 paragraph 2, 4.3.1, the owner's O-352 (a), as p43, q2e, r09): the element place meets at i32 (PLAN G978).
    [InlineData("R7-I2 G1841", "r01p", Sources + SourcesBody + "    r = ha(([u@ref, y]))\n    return r\n", "")] // V (SPEC 12.4.1: r01 grouped, the same element place; PartsShape reads the part as AddPartsAt does).
    [InlineData("R7-I2 G1841", "r01pg", Sources + SourcesBody + "    r = ga(([u@ref, y]))\n    return r\n", "")] // V: r01p at an Array<T> slot.
    [InlineData("guard", "p43", Sources + SourcesBody + "    let t = identity([u@ref, y])\n    return r\n", "")] // SPEC 14.9.2 step 2 at every place, the owner's O-352 (a): accepted.
    [InlineData("guard", "q2d", Sources + SourcesBody + "    r = ha(if c => [u@ref, y] else => [y, u])\n    return r\n", "")] // SPEC 14.9.2 step 2 at every place (O-352 (a)); label-w5joins.md, label-p7a.md.
    [InlineData("guard", "q2e", Sources + SourcesBody + "    r = ha(if c => [u@ref, y] else => [y, y])\n    return r\n", "")] // SPEC 14.9.2 step 2 at every place (O-352 (a)); label-w5joins.md, label-p7a.md.
    [InlineData("guard", "r09", Sources + SourcesBody + "    r = ha(if c => [u@ref, u@ref] else => [y, y])\n    return r\n", "")] // SPEC 14.9.2 step 2 at every place, the owner's O-352 (a): accepted.
    [InlineData("guard", "q2f", Sources + SourcesBody + "    r = ga(if c => [u@ref] else => [y])\n    return r\n", "")] // SPEC 14.9.2 step 2 at every place, the owner's O-352 (a): accepted.
    [InlineData("guard", "p48", Sources + SourcesBody + "    let t = identity(if c => [u@ref] else => [y])\n    return r\n", "")] // SPEC 14.9.2 step 2 at every place, the owner's O-352 (a): accepted.
    [InlineData("guard", "r15", Sources + SourcesBody + "    r = ha(if c => [u@ref, identity(1)] else => [y, 2])\n    return r\n", "")] // SPEC 14.9.2 step 2 at every place, the owner's O-352 (a): accepted (label-p7a.md).

    // SPEC 14.9.2 step 2: arrays, Dictionaries, fills and selections formed part by part. w10: at a bare slot a waiting element leaves T unbound (SPEC
    // 10.5.1).
    [InlineData("guard", "w13", Sources + SourcesBody + "    let j = if c => [(u@ref, 1)] else => [(y, 2)]\n    return r\n", "")]
    [InlineData("guard", "w13a", Sources + SourcesBody + "    let t = identity(if c => [(u@ref, 1)] else => [(y, 2)])\n    return r\n", "")]
    [InlineData("guard", "a01", Sources + SourcesBody + "    let j = if c => [(u@ref, 1), (y, 2)] else => [(y, 3)]\n    return r\n", "")]
    [InlineData("G729", "x10", Sources + SourcesBody + "    let j = if c => [(u@ref, 1)] else => [(1, 2)]\n    return r\n", "")]
    [InlineData("G729", "x10a", Sources + SourcesBody + "    let t = identity(if c => [(u@ref, 1)] else => [(1, 2)])\n    return r\n", "")]
    [InlineData("guard", "a13", Sources + SourcesBody + "    let j = if c => [u@ref: 1] else => [y: 2]\n    return r\n", "")]
    [InlineData("guard", "a11", Sources + SourcesBody + "    let t = identity(if c => ([2 of (u@ref, 1)], 3) else => ([2 of (y, 2)], 4))\n    return r\n", "")]
    [InlineData("guard", "c12", Sources + SourcesBody + "    let t = identity(if c => (if d => [(u@ref, 1)] else => [(y, 2)]) else => [(y, 3)])\n    return r\n", "")]
    [InlineData("guard", "c13", Sources + SourcesBody + "    let j = if c => (if d => [(u@ref, 1)] else => [(y, 2)]) else => [(y, 3)]\n    return r\n", "")]
    [InlineData("guard", "c14", Sources + SourcesBody + "    let t = identity((if c => [(u@ref, 1)] else => [(y, 2)]))\n    return r\n", "")]
    [InlineData("guard", "c15", Sources + SourcesBody + "    let t = identity(match d\n        true => [(u@ref, 1)]\n        false => [(y, 2)]\n    )\n    return r\n", "")]
    [InlineData("guard", "w10", Sources + SourcesBody + "    let t = identity(if c => [(identity(1), u@ref)] else => [(2, y)])\n    return r\n", "")] // The owner's O-341 (a): identity(1) takes its own Type.
    [InlineData("guard", "w11", Sources + SourcesBody + "    let j = if c => [(identity(1), u@ref)] else => [(2, y)]\n    return r\n", "")]
    [InlineData("guard", "w12", Sources + SourcesBody + "    r = g(if c => [identity(1), u@ref] else => [2, y])\n    return r\n", "")]
    [InlineData("guard", "w13w", Sources + SourcesBody + "    r = g(if c => [identity(y)] else => [u@ref])\n    return r\n", "")] // SPEC 14.9.2 step 2 at every place, the owner's O-352 (a): accepted (label-p7a.md).
    [InlineData("guard", "w14", Sources + SourcesBody + "    r = g(if c => [2 of y] else => [y, y])\n    return r\n", "")] // The owner's O-346 (a), O-316 (a), O-333 R5 (a): the fill fixes the place (WholeEvidence).
    [InlineData("G924", "w08a", Sources + SourcesBody + "    let t = identity(if c => [2 of u@ref] else => [2 of y])\n    return r\n", "")] // V (O-352 (a)): the fills meet at their element place.
    [InlineData("G924", "w09a", Sources + SourcesBody + "    let t = identity(if c => [2 of u@ref] else => [2 of 1])\n    return r\n", "")] // V (O-352 (a)): the fills meet at their element place.
    [InlineData("G924", "w18a", Sources + SourcesBody + "    let t = identity(if c => ([2 of u@ref], 1) else => ([2 of y], 2))\n    return r\n", "")] // V (O-352 (a)): the fills meet at their element place.
    [InlineData("guard", "a05", Sources + SourcesBody + "    let t = identity(if c => [y, 1] else => [u@ref])\n    return r\n", "")] // SPEC 14.9.2 step 2 at every place, the owner's O-352 (a): accepted (label-p7a.md).
    [InlineData("guard", "a05m", Sources + SourcesBody + "    let t = identity(if c => [u@ref] else => [y, 1])\n    return r\n", "")] // SPEC 14.9.2 step 2 at every place, the owner's O-352 (a): accepted (label-p7a.md).

    // SPEC 10.8: evidence for one slot agrees across arguments, elements and joins in every order; o18's two positions are two parts and need not agree.
    [InlineData("guard", "o01", Sources + SourcesBody + "    r = h2([y], [u@ref])\n    return r\n", "")] // SPEC 14.9.2 step 2 at every place, the owner's O-352 (a): accepted.

    // SPEC 4.3.1 Places, 14.9.2 step 2, 10.8 (PLAN G378 P0): a Tuple literal's parts meet at their place in either order (p0-1 to p0-3); typed
    // arguments are independent evidence, so `i32` and `ref/i32` conflict (p0-4, p0-5) while Origins alone never do (p0-6, p0-7); a place with no
    // common Type rejects (p0-8, p0-9).
    [InlineData("guard", "p0-1", Sources + SourcesBody + "    r = h2((y, u), (y, u@ref))\n    return r\n", "")]
    [InlineData("guard", "p0-2", Sources + SourcesBody + "    r = h2((y, u@ref), (y, u))\n    return r\n", "")]
    [InlineData("guard", "p0-3", Sources + SourcesBody + "    r = p2(((y, u), (y, u@ref)))\n    return r\n", "")]
    [InlineData("guard", "p0-4", Sources + SourcesBody + "    r = h2(u, u@ref)\n    return r\n", "NoApplicableOverload_Kd: r = h2(u, u@ref)")]
    [InlineData("guard", "p0-5", Sources + SourcesBody + "    r = h2(u@ref, u)\n    return r\n", "NoApplicableOverload_Kd: r = h2(u@ref, u)")]
    [InlineData("guard", "p0-6", Sources + SourcesBody + "    r = h2(u@ref, v@ref)\n    return r\n", "")]
    [InlineData("guard", "p0-7", Sources + SourcesBody + "    r = h2(v@ref, u@ref)\n    return r\n", "")]
    [InlineData("guard", "p0-8", Sources + SourcesBody + "    r = h2((y, u), (y, b))\n    return r\n", "NoApplicableOverload_Kd: r = h2((y, u), (y, b))")]
    [InlineData("guard", "p0-9", Sources + SourcesBody + "    r = h2((y, b), (y, u))\n    return r\n", "NoApplicableOverload_Kd: r = h2((y, b), (y, u))")]
    [InlineData("guard", "o02", Sources + SourcesBody + "    r = h2([u@ref], [y])\n    return r\n", "")] // SPEC 14.9.2 step 2 at every place, the owner's O-352 (a): accepted.
    [InlineData("guard", "o03", Sources + SourcesBody + "    r = p2(([y], [u@ref]))\n    return r\n", "")] // SPEC 14.9.2 step 2 at every place, the owner's O-352 (a): accepted.
    [InlineData("guard", "o04", Sources + SourcesBody + "    r = p2(([u@ref], [y]))\n    return r\n", "")] // SPEC 14.9.2 step 2 at every place, the owner's O-352 (a): accepted.
    [InlineData("guard", "o05", Sources + SourcesBody + "    r = g(if c => [y] else => [u@ref])\n    return r\n", "")] // SPEC 14.9.2 step 2 at every place, the owner's O-352 (a): accepted (label-p7a.md).
    [InlineData("guard", "o06", Sources + SourcesBody + "    r = g(if c => [u@ref] else => [y])\n    return r\n", "")] // SPEC 14.9.2 step 2 at every place, the owner's O-352 (a): accepted (label-p7a.md).
    [InlineData("guard", "o07m", Sources + SourcesBody + "    r = h2(xs@move, if c => [u@ref] else => [u@ref])\n    return r\n", "*: r = h2(xs@move, if c => [u@ref] else => [u@ref]) | ...")]
    [InlineData("guard", "o09m", Sources + SourcesBody + "    r = g(if c => xs@move else => [u@ref])\n    return r\n", "*: r = g(if c => xs@move else => [u@ref]) | ...")]
    [InlineData("guard", "o10m", Sources + SourcesBody + "    r = g(if c => [u@ref] else => xs@move)\n    return r\n", "*: r = g(if c => [u@ref] else => xs@move) | ...")]
    [InlineData("guard", "o09v", Sources + SourcesBody + "    r = g(if c => xs@move else => [u@ref, y])\n    return r\n", "")] // SPEC 14.9.2 step 2 at every place (O-352 (a)); label-w5joins.md, label-p7a.md.
    [InlineData("guard", "o09vr", Sources + SourcesBody + "    r = g(if c => [u@ref, y] else => xs@move)\n    return r\n", "")] // SPEC 14.9.2 step 2 at every place (O-352 (a)); label-w5joins.md, label-p7a.md.
    [InlineData("guard", "o09w", Sources + SourcesBody + "    r = g(if c => xs@move else => [y])\n    return r\n", "")] // V: the literal's parts meet by 14.9.2 step 2 and agree with xs's pushed `i32` (4.3.1 Places; label-p7a.md).
    [InlineData("guard", "o09wr", Sources + SourcesBody + "    r = g(if c => [y] else => xs@move)\n    return r\n", "")] // V: the literal's parts meet by 14.9.2 step 2 and agree with xs's pushed `i32` (4.3.1 Places; label-p7a.md).
    [InlineData("guard", "o11m", Sources + SourcesBody + "    let j = if c => xs@move else => [u@ref]\n    return r\n", "*: let j = if c => xs@move else => [u@ref] | ...")] // I: xs's i32 stands at the element place [u@ref] (4.3.1 P1), judged at the whole join's root (R7-I2 d2 U4).
    [InlineData("guard", "o12", Sources + SourcesBody + "    r = p2(if c => ([y], [u@ref]) else => ([y], [y]))\n    return r\n", "")] // SPEC 14.9.2 step 2 at every place, the owner's O-352 (a): accepted (label-p7a.md).
    [InlineData("guard", "o16", Sources + SourcesBody + "    r = g(if c => ([y], 1) else => ([u@ref], 2))\n    return r\n", "")] // SPEC 14.9.2 step 2 at every place, the owner's O-352 (a): accepted (label-p7a.md).
    [InlineData("guard", "o18", Sources + SourcesBody + "    let t = identity(([y], [u@ref]))\n    return r\n", "")]
    [InlineData("guard", "o19", Sources + SourcesBody + "    let j = if c => ([y], [u@ref]) else => ([y], [y])\n    return r\n", "")] // V: SPEC 4.3.1 Places, 14.9.2 step 2 at every place (O-352 (a)); pinned I since R7-I1a (R7-I2 d2 U3, I2D2-26 D1).
    [InlineData("guard", "c16", Sources + SourcesBody + "    let t = identity(match d\n        true => [u@ref]\n        false => [y]\n    )\n    return r\n", "")] // The match form of o06: SPEC 14.9.2 step 2 at every place, the owner's O-352 (a) (label-p7a.md).
    [InlineData("guard", "c17", Sources + SourcesBody + "    let j = match d\n        true => [u@ref]\n        false => [y]\n    return r\n", "")] // V: SPEC 4.3.1 Places, 14.9.2 step 2 at every place (O-352 (a)); pinned I since R7-I1a (R7-I2 d2 U3, I2D2-26 D1).
    [InlineData("guard", "d10", Sources + SourcesBody + "    r = g(if c => [u@ref: y] else => [y: y])\n    return r\n", "")] // V: SPEC 4.3.1 Places, 14.9.2 step 2 at every place (O-352 (a)), the slot taking the join whole (10.5.1); pinned I since R7-I1a (R7-I2 d2 U3, I2D2-26 D1).
    [InlineData("guard", "d11", Sources + SourcesBody + "    let j = if c => [u@ref: y] else => [y: y]\n    return r\n", "")] // V: SPEC 4.3.1 Places, 14.9.2 step 2 at every place (O-352 (a)); pinned I since R7-I1a (R7-I2 d2 U3, I2D2-26 D1).
    [InlineData("guard", "d12", Sources + SourcesBody + "    r = g(if c => [y: y] else => [u@ref: y])\n    return r\n", "")] // V: SPEC 4.3.1 Places, 14.9.2 step 2 at every place (O-352 (a)), the slot taking the join whole (10.5.1); pinned I since R7-I1a (R7-I2 d2 U3, I2D2-26 D1).
    [InlineData("guard", "d13", Sources + SourcesBody + "    r = fd(if c => [1: x] else => [2: b])\n    return r\n", "*: r = fd(if c => [1: x] else => [2: b]) | ...")]

    // SPEC 14.9.2 step 1, 10.2: a fixed expectation, an explicit Type argument's or a parameter's, fits each source, a reference at a value element
    // position value-read. A source conflict only makes the argument wait for the selected candidate (SPEC 10.5.1).
    [InlineData("guard", "e10", Sources + SourcesBody + "    r = g<Array<i32>>([u@ref])\n    return r\n", "")]
    [InlineData("guard", "e11", Sources + SourcesBody + "    r = g<Array<i32>>(if c => [y] else => [u@ref])\n    return r\n", "")]
    [InlineData("guard", "e12", Sources + SourcesBody + "    r = ga<i32>([u@ref])\n    return r\n", "")]
    [InlineData("guard", "e13", Sources + SourcesBody + "    r = ga<i32>(if c => [u@ref] else => [y])\n    return r\n", "")]
    [InlineData("guard", "e14", Sources + SourcesBody + "    r = fai([u@ref])\n    return r\n", "")]
    [InlineData("guard", "e15", Sources + SourcesBody + "    r = fai(if c => [u@ref] else => [y])\n    return r\n", "")]
    [InlineData("guard", "e16", Sources + SourcesBody + "    let a: Array<i32> = [u@ref]\n    return r\n", "")]
    [InlineData("guard", "e17", Sources + SourcesBody + "    let a: Array<i32> = if c => [u@ref] else => [y]\n    return r\n", "")]
    [InlineData("guard", "e18", Sources + SourcesBody + "    r = h2<Array<i32>>([y], [u@ref])\n    return r\n", "")]

    // SPEC 14.9.2 step 2, 10.8: Never supplies no candidate, nor does a literal or fill holding it, also inside a part; a part Never in every source is
    // Never, and Never still fits its position.
    [InlineData("guard", "n10", Sources + SourcesBody + "    let t = identity(if c => (u@ref, (return 1)) else => (y, 2))\n    return r\n", "")]
    [InlineData("guard", "n11", Sources + SourcesBody + "    let j = if c => (u@ref, (return 1)) else => (y, 2)\n    return r\n", "")]
    [InlineData("guard", "n12", Sources + SourcesBody + "    let t = identity(if c => (u@ref, (return 1)) else => (y, y))\n    return r\n", "")]
    [InlineData("guard", "n13", Sources + SourcesBody + "    let j = if c => (u@ref, (return 1)) else => (y, y)\n    return r\n", "")]
    [InlineData("guard", "n14", Sources + SourcesBody + "    let t = identity(if c => [(u@ref, fail())] else => [(y, 2)])\n    return r\n", "")]
    [InlineData("guard", "n15", Sources + SourcesBody + "    let t = identity(if c => [2 of (u@ref, (return 1))] else => [2 of (y, 2)])\n    return r\n", "")]
    [InlineData("guard", "n16", Sources + SourcesBody + "    let j = if c => [2 of (u@ref, (return 1))] else => [2 of (y, 2)]\n    return r\n", "")]
    [InlineData("guard", "n17", Sources + SourcesBody + "    let j = if c => [2 of (y, (return 3))] else => [3 of ((return 4), y)]\n    return r\n", "*: let j = if c => [2 of (y, (return 3))] else => [3 of ((return 4), y)] | ...")]
    // n18, n23: the formation's verdict is acceptance; A1 reports the call's receipt of a value whose Never part no path placed (PLAN
    // G442, SPEC 14.10.3, 15.1.3; the owner's O-99 (a)).
    [InlineData("guard", "n18", FlowSources + "    first(if c => (x, stop()) else => stop())\n    return 0\n", "UninitializedPlace_Kd: first(if c => (x, stop()) else => stop())")]
    [InlineData("guard", "n19", FlowSources + "    let j = if c => (if d => (x, (return 1)) else => (return 2)) else => (x, 2)\n    return 0\n", "")]
    [InlineData("guard", "n20", FlowSources + "    let j = if c => [\"k\": (x, (return 1))] else => [\"k\": ((return 2), x)]\n    return 0\n", "")]
    [InlineData("guard", "n21", FlowSources + "    keep((x, stop()))\n    return 0\n", "UnboundTypeArgument_Kd: keep((x, stop()))")]
    [InlineData("guard", "n22", FlowSources + "    keep([x, stop()])\n    return 0\n", "UnboundTypeArgument_Kd: keep([x, stop()])")]
    [InlineData("guard", "n23", FlowSources + "    takeT((x, stop()))\n    return 0\n", "UninitializedPlace_Kd: takeT((x, stop()))")]

    // SPEC 4.4.1, 10.5.1, 10.8: lengths at fixed-array parameters. Revision B's text is not on dev: rows here are the forms both texts judge alike.
    [InlineData("guard", "u1c", LengthSources + "    return takeN(if c => [1, 2] else => [1, 2, 3])\n", "*: return takeN(if c => [1, 2] else => [1, 2, 3]) | ...")]
    [InlineData("guard", "u1t", LengthSources + "    return takeN(if c => [1, 2] else => [3, 4])\n", "")]
    [InlineData("guard", "u2n", LengthSources + "    return takeN(if c => zeros() else => zeros())\n", "UnboundTypeArgument_Kd: return takeN(if c => zeros() else => zeros())")]
    [InlineData("guard", "mjf", LengthSources + "    return takeN(if c => zeros() else => [2 of 0@i64])\n", "")]
    [InlineData("G3386", "mjl", LengthSources + "    return takeN(if c => zeros() else => [1, 2])\n", "")] // Every array literal of the position gives its length, whatever its order.
    [InlineData("G3386", "mjk", LengthSources + "    return takeN(if c => zeros() else => (if c => [2 of 1] else => [1, 2, 3]))\n", "NoApplicableOverload_Kd: return takeN(if c => zeros() else => (if c => [2 of 1] else => [1, 2, 3]))")]

    // SPEC 10.8, 10.5.1 (PLAN G587): a length slot that no evidence binds is an unbound slot as a Type slot is: the candidate stays applicable, a
    // nested call waits for its position, and a selected call's unbound length is UnboundTypeArgument_Kd. SPEC 4.4.1: a length equation is not
    // solved backward.
    [InlineData("guard", "g587a", FixedLengths + LengthSources + "    return take2(zeros())\n", "")]
    [InlineData("guard", "g587b", LengthSources + "    let j = zeros()\n    return 0\n", "UnboundTypeArgument_Kd: let j = zeros()")]
    [InlineData("guard", "g587c", LengthSources + "    return takeN(zeros())\n", "UnboundTypeArgument_Kd: return takeN(zeros())")]
    [InlineData("guard", "g587d", FixedLengths + LengthSources + "    return take2(dec())\n", "UnboundTypeArgument_Kd: return take2(dec())")]
    [InlineData("guard", "z8", LengthSources + "    let j = if c => zeros() else => [1@i64, 2@i64]\n    return 0\n", "*: let j = if c => zeros() else => [1@i64, 2@i64] | ...")]
    [InlineData("guard", "u4e", LengthSources + "    return g([])\n", "*: return g([]) | ...")]
    [InlineData("guard", "c2j", LengthSources + "    return consume(if c => [1, 2] else => [3, 4])\n", "AmbiguousBinding_Kd: return consume(if c => [1, 2] else => [3, 4])")]

    // SPEC 14.9.2 step 2 (PLAN G443): sources are compared by their structural part only; the common Type's Origins are local regions and each fit an
    // ordinary Origin relation, never a mismatch.
    [InlineData("guard", "q20", Sources + SourcesBody + "    r = g(if c => [u@ref] else => [v@ref])\n    return r\n", "")]
    [InlineData("guard", "q21", Sources + SourcesBody + "    let t = identity(if c => [u@ref] else => [v@ref])\n    return r\n", "")]
    [InlineData("guard", "q22", Sources + SourcesBody + "    let j = if c => [u@ref] else => [v@ref]\n    return r\n", "")]
    [InlineData("guard", "q23", Sources + SourcesBody + "    r = g(if c => [(u@ref, y)] else => [(v@ref, y)])\n    return r\n", "")]
    [InlineData("guard", "q25", Sources + SourcesBody + "    r = g(if c => [u@ref, v@ref] else => [v@ref])\n    return r\n", "")]
    [InlineData("guard", "q26", Sources + SourcesBody + "    r = ga(if c => [u@ref] else => [v@ref])\n    return r\n", "")]
    [InlineData("guard", "q27", Sources + SourcesBody + "    r = g(if c => [2 of u@ref] else => [2 of v@ref])\n    return r\n", "")]
    [InlineData("guard", "q28", Sources + SourcesBody + "    r = g(if c => (u@ref, y) else => (v@ref, y))\n    return r\n", "")]
    [InlineData("guard", "q29", Sources + SourcesBody + "    r = g(if c => [y: u@ref] else => [y: v@ref])\n    return r\n", "")]
    [InlineData("guard", "q30", Sources + SourcesBody + "    r = g(if c => [u@ref] else => [u@ref])\n    return r\n", "")]
    [InlineData("guard", "o20", Sources + SourcesBody + "    r = g(if c => ([u@ref], 1) else => ([v@ref], 2))\n    return r\n", "")]

    // SPEC 14.9.2 step 2, 10.5.1 (PLAN G159 (2)): `identity(5)` waits, so its Tuple supplies no candidate; the Type is formed by parts and fitted by
    // position.
    [InlineData("guard", "g159a", FlowSources + "    first(if c => (x, identity(5)) else => (stop(), x))\n    return 0\n", "")]
    [InlineData("guard", "g159b", FlowSources + "    applyArg(if c => (func [] (v) => v, identity(5)) else => (stop(), x))\n    return 0\n", "")]
    [InlineData("guard", "g159an", FlowSources + "    first(if c => (x, identity(5)) else => (stop(), true))\n    return 0\n", "*: first(if c => (x, identity(5)) else => (stop(), true)) | ...")]
    [InlineData("guard", "g159bn", FlowSources + "    applyArg(if c => (func [] (v) => v, identity(5)) else => (stop(), true))\n    return 0\n", "*: applyArg(if c => (func [] (v) => v, identity(5)) else => (stop(), true)) | ...")]

    // SPEC 14.9.2 step 2, 10.5.1 (PLAN G152): a typed source beside a literal is independently typable. x13o: a Case takes the typed
    // source's Type (step 3).
    [InlineData("guard", "g152a", FieldSource + "    let t = keep(if c => p.x else => 2)\n    return 0\n", "")]
    [InlineData("guard", "g152b", FieldSource + "    let t: i64 = keep(if c => p.x else => 2)\n    return 0\n", "")]
    [InlineData("guard", "g152c", FieldSource + "    let t = keep(if c => 2 else => p.x)\n    return 0\n", "")]
    [InlineData("guard", "g152m", FieldSource + "    let t = keep(match c\n        true => p.x\n        false => 2\n    )\n    return 0\n", "")]
    [InlineData("guard", "g152n", FieldSource + "    let t: bool = keep(if c => p.x else => 2)\n    return 0\n", "*: let t: bool = keep(if c => p.x else => 2) | ...")]
    [InlineData("guard", "g152f", FieldSource + "    let t = keep(if c => p.x else => 2.5)\n    return 0\n", "*: let t = keep(if c => p.x else => 2.5) | ...")]
    [InlineData("guard", "x13o", "func k(c: bool, w: ref/i32) -> i32\n    let j = if c => Option.Some(w) else => Option.None\n    return 0\n", "")]

    // SPEC 10.5.1, 10.8: a nested call with two candidates waits, is no evidence, and is checked at the Type another argument binds.
    [InlineData("guard", "na1", NestedCalls + "    return g(inner(1))\n", "*: return g(inner(1)) | ...")]
    [InlineData("guard", "na2", NestedCalls + "    return h2(inner(1), 5@i64)\n", "")]
    [InlineData("guard", "na3", NestedCalls + "    return h2(5@i64, inner(1))\n", "")]

    // SPEC 10.2 row 2, 10.2.2: an owner temporary at `ref/U` is materialized once and shared-borrowed, a literal's default included, at a call
    // argument (lr1) and an aggregate element (lr2); w09a above is the same fit at a fill the join's other source types.
    [InlineData("guard", "lr1", LiteralAtReference + "    return see(1)\n", "")]
    [InlineData("guard", "lr2", LiteralAtReference + "    let a: [2 of ref/i32] = [2 of mk()]\n    return 0\n", "")]

    // SPEC 14.9.2, 10.5.1 (PLAN G159): at a fixed parameter, Tuple sources differing in an element's reference layer are valid under either reading
    // of step 2: value-read to the common Type, or no common Type, so the argument waits and each source fits the selected Type. Without a fixed
    // Type the reading is open, so `g(...)` and `let j = ...` have no row here.
    [InlineData("guard", "g159t", FlowSources + "    let y: i64 = 1\n    takeT(if c => (y, x@ref) else => (y, x))\n    return 0\n", "")]
    [InlineData("guard", "g159tm", FlowSources + "    let y: i64 = 1\n    takeT(if c => (y, x) else => (y, x@ref))\n    return 0\n", "")]
    [InlineData("guard", "g159ta", FlowSources + "    let y: i64 = 1\n    let t: (i64, i64) = if c => (y, x@ref) else => (y, x)\n    return 0\n", "")]
    [InlineData("guard", "g159tn", FlowSources + "    let y: i64 = 1\n    takeT(if c => (y, x@ref) else => (y, true))\n    return 0\n", "*: takeT(if c => (y, x@ref) else => (y, true)) | ...")]

    // SPEC 14.9.2 steps 2-3, 10.2 row 1 (PLAN G394): a source holding a literal default takes the typed source's Type, and a Place at a reference
    // element is a new shared borrow, as in the plain form g394p.
    [InlineData("guard", "g394", Sources + SourcesBody + "    let j = if c => [(u@ref, y)] else => [(y, 2)]\n    return r\n", "")]
    [InlineData("guard", "g394m", Sources + SourcesBody + "    let j = if c => [(y, 2)] else => [(u@ref, y)]\n    return r\n", "")]
    [InlineData("guard", "g394a", Sources + SourcesBody + "    let t = identity(if c => [(u@ref, y)] else => [(y, 2)])\n    return r\n", "")]
    [InlineData("guard", "g394p", Sources + SourcesBody + "    let a: (ref/i32, i32) = (y, 2)\n    return r\n", "")]

    // SPEC 14.9.2 step 1, 10.2: the e rows' invalid twins: a value read reaches i32, not the fixed i64.
    [InlineData("guard", "e11n", Sources + SourcesBody + "    r = g<Array<i64>>(if c => [y] else => [u@ref])\n    return r\n", "*: r = g<Array<i64>>(if c => [y] else => [u@ref]) | ...")]
    [InlineData("guard", "e12n", Sources + SourcesBody + "    r = ga<i64>([u@ref])\n    return r\n", "*: r = ga<i64>([u@ref]) | ...")]
    [InlineData("guard", "e13n", Sources + SourcesBody + "    r = ga<i64>(if c => [u@ref] else => [y])\n    return r\n", "*: r = ga<i64>(if c => [u@ref] else => [y]) | ...")]
    [InlineData("guard", "e17n", Sources + SourcesBody + "    let a: Array<i64> = if c => [u@ref] else => [y]\n    return r\n", "*: let a: Array<i64> = if c => [u@ref] else => [y] | ...")]

    // SPEC 14.9.2 steps 2-3 (PLAN G443): sources that differ in Origins alone, in forms that need no such
    // Origin: a value read (h8), part by part (h9), a declared Type (h10). Structural misfits keep their record (h11, h13).
    // h14 is valid too (SPEC 3.8, 14.9.2 step 2, 15.3.4, 15.3.6, 15.6.5): Function values relate by subtyping, not by a contract
    // comparison (10.7), and the join's parameter Origin, an inferred region with no contravariant candidate, outlives j and k; it is
    // PLAN G1421's located Unsupported_Kd at the join, as are its both-typed (h14-tw) and bare (h14-f) twins. h12 is valid (SPEC 4.3.1
    // Places, 14.9.2 step 2, 3.5.3): its place [u@uniq, v] meets at i32, `uniq` being a safe layer, so its wholes wait and no typed
    // source's `uniq/i32` is fitted at `v` (R7-I2 d2 U3; dev pinned R7-M95's ExclusiveBorrowRequired_Kd there).
    [InlineData("guard", "g586h8", Sources + SourcesBody + "    let j = if c => (y, u) else => (2, v@ref)\n    return r\n", "")]
    [InlineData("guard", "g586h9", Sources + SourcesBody + "    let j = if c => (u@ref, 1) else => (v@ref, 2)\n    return r\n", "")]
    [InlineData("guard", "g586h10", Sources + SourcesBody + "    let j: (i32, i32) = if c => (y, u@ref) else => (2, v@ref)\n    return r\n", "")]
    [InlineData("guard", "g586h11", Sources + SourcesBody + "    let j = if c => (y, u@ref) else => (2, x)\n    return r\n", "TypeMismatch_Kd: let j = if c => (y, u@ref) else => (2, x)")]
    [InlineData("guard", "g586h12", Sources + SourcesBody + "    let j = if c => (y, u@uniq) else => (2, v)\n    return r\n", "")]
    [InlineData("guard", "g586h13", Sources + SourcesBody + "    let j = if c => (y, u@ref) else => (2, b)\n    return r\n", "TypeMismatch_Kd: let j = if c => (y, u@ref) else => (2, b)")]
    [InlineData("G1421", "g586h14", FunctionContracts + "    let w = if c => (y, fa@move) else => (2, fb@move)\n    return 0\n", "Unsupported_Kd: let w = if c => (y, fa@move) else => (2, fb@move)")]
    [InlineData("G1421", "g586h14-tw", FunctionContracts + "    let w = if c => (y, fa@move) else => (y, fb@move)\n    return 0\n", "Unsupported_Kd: let w = if c => (y, fa@move) else => (y, fb@move)")]
    [InlineData("G1421", "g586h14-f", FunctionContracts + "    let w = if c => fa@move else => fb@move\n    return 0\n", "Unsupported_Kd: let w = if c => fa@move else => fb@move")]
    // SPEC 14.9.2 steps 2 and 4 (PLAN G360, R7-I2 d3): step 4 fits every waited source at the join's Type whoever bound it, so one step 3
    // bound whole (a `match` arm, an `exit` or `yield` operand) is checked as an `if` branch is: its structural misfit is the join's record
    // (la-m, la-m3 a middle arm, la-mr the first, la-lp, la-y, la-yr), never an internal fault; la-mg and la-mgi, whose Tuples a slot
    // takes whole, are the call's inapplicable candidate instead (SPEC 4.3.1 Places, 10.5.1; R7-I2 d2 U3). r-tt, r-ttm and r-sc are the
    // Proof record (SPEC 15.6.1) that the o-mret rows below take where one source is typed.
    [InlineData("guard", "la-m", Sources + SourcesBody + "    let j = match c\n        true => (y, y)\n        false => (2, b)\n    return r\n", "TypeMismatch_Kd: let j = match c")]
    [InlineData("guard", "la-m3", Sources + SourcesBody + "    let j = match x\n        0 => (y, y)\n        1 => (2, b)\n        _ => (y, y)\n    return r\n", "TypeMismatch_Kd: let j = match x")]
    [InlineData("guard", "la-mr", Sources + SourcesBody + "    let j = match c\n        true => (2, b)\n        false => (y, y)\n    return r\n", "TypeMismatch_Kd: let j = match c")]
    [InlineData("guard", "la-lp", Sources + SourcesBody + "    let j = loop\n        exit (y, y)\n        exit (2, b)\n    return r\n", "TypeMismatch_Kd: let j = loop")]
    [InlineData("guard", "la-mg", Sources + SourcesBody + "    r = g(match c\n        true => (y, y)\n        false => (2, b)\n    )\n    return r\n", "NoApplicableOverload_Kd: r = g(match c")]
    [InlineData("guard", "la-mgi", Sources + SourcesBody + "    r = g(if c => (y, y) else => (2, b))\n    return r\n", "NoApplicableOverload_Kd: r = g(if c => (y, y) else => (2, b))")]
    [InlineData("guard", "la-y", Sources + SourcesBody + "    let j = if c\n        yield (y, y)\n    else\n        yield (2, b)\n    return r\n", "TypeMismatch_Kd: let j = if c")]
    [InlineData("guard", "la-yr", Sources + SourcesBody + "    let j = if c\n        yield (2, b)\n    else\n        yield (y, y)\n    return r\n", "TypeMismatch_Kd: let j = if c")]
    [InlineData("guard", "r-tt", OriginResult + "    let j = if c => (y, u) else => (y, v)\n    return j\n", "UnprovenOriginRelation_Kd: return j")]
    [InlineData("guard", "r-ttm", OriginResult + "    let j = match c\n        true => (y, u)\n        false => (y, v)\n    return j\n", "UnprovenOriginRelation_Kd: return j")]
    [InlineData("guard", "r-sc", OriginResult + "    let j = if c => u else => v\n    return (y, j)\n", "UnprovenOriginRelation_Kd: return (y, j)")]

    // SPEC 14.9.2 steps 2-4: x13o's other order, and its invalid twin, where no source supplies a Type.
    [InlineData("guard", "x13r", "func k(c: bool, w: ref/i32) -> i32\n    let j = if c => Option.None else => Option.Some(w)\n    return 0\n", "")]
    [InlineData("guard", "x13n", "func k(c: bool) -> i32\n    let j = if c => Option.None else => Option.None\n    return 0\n", "*: let j = if c => Option.None else => Option.None | ...")]
    // SPEC 10.5.1, 14.9.2 step 2, 10.2 (PLAN G729): a join formed part by part, at a call, is fitted as a Tuple literal argument: each
    // position's typed parts are one control-flow argument, adapted at the candidate's Type (value reads, borrows, a shared reference
    // through a uniq slot), and its borrow covers every part's Loan; a waiting Dictionary literal part fits whole (BU-43). Invalid twins:
    // a part that adapts to no common Type, an exclusive/shared mismatch. j14 (layers value-read into a common i32) passes on dev and
    // must not regress; j15 adapts each reference at the read Type where they meet (PLAN G3387; j15u, its uniq twin j15un). A position
    // whose one value, of a value Type, sits at a `ref/U` element inside the join's sources, and such a position is the sources' own
    // (SPEC 3.6, 14.2.1; PLAN G924 rule B, R8 (B1): G729's interim and its whitelist, AdaptsPerSource, deleted): each source adapts its
    // part there, so Places are borrowed in their sources and accepted (j04, j07, j09 retained, j18), layers are value-read per source
    // (j17, j26), a value beside a uniq slot is accepted (j27), as are a join inside a Tuple literal argument (j39) and bare handle
    // Places at `objref/U` (j31, j32, j35-j37); a borrow that conflicts is A5's record: an exclusive borrow of a part beside it (j28), a
    // retained Loan then written (j09n), and moved handles whose object borrow leaves its source (j33, j34, j38: the source's
    // temporary). A by-value element (j01) and a borrowed element whose common Type is itself a reference (j05, j29; uniq at uniq, j30)
    // keep their verdicts.
    [InlineData("G729", "j01", JoinPositions + "    return pt(if c => (n, 1) else => (m, 2))\n", "")]
    [InlineData("G729", "j02", JoinPositions + "    return pn(if c => ((n, 1), 2) else => ((m, 3), 4))\n", "")]
    [InlineData("G729", "j03", JoinPositions + "    return pt(match o\n        .Some(_) => (n, 1)\n        .None => (m, 2)\n    )\n", "")]
    [InlineData("G729", "j04", JoinPositions + "    var x: i32 = 1\n    var y: i32 = 2\n    return pr(if c => (x, 1) else => (y, 2))\n", "")]
    [InlineData("G729", "j05", JoinPositions + "    return pr(if c => (u, 1) else => (w, 2))\n", "")]
    [InlineData("G729", "j06", JoinPositions + "    return pt(if c => (n, 1) else => (m, (return 2)))\n", "")]
    [InlineData("G729", "j07", JoinPositions + "    var x: i32 = 1\n    var y: i32 = 2\n    return gr(if c => (x, 1) else => (y, 2))\n", "")]
    [InlineData("G729", "j08", JoinPositions + "    return pn((if c => (n, 1) else => (m, 2), 3))\n", "")]
    [InlineData("G729", "j09", JoinPositions + "    var x: i32 = 1\n    var y: i32 = 2\n    let q = pick(if c => (x, 1) else => (y, 2))\n    return q\n", "")]
    [InlineData("guard", "j14", JoinPositions + "    let nn = m@ref\n    return p2(if c => (n, 1) else => (nn, 2))\n", "")]
    [InlineData("G729", "j15", JoinPositions + "    let nn = m@ref\n    return gr(if c => (n, 1) else => (nn, 2))\n", "")]
    [InlineData("G3387", "j15u", JoinPositions + "    let nn = m@ref\n    return gr(if c => (u, 1) else => (nn, 2))\n", "")]
    [InlineData("guard", "j15un", JoinPositions + "    let nn = m@ref\n    return gu(if c => (u, 1) else => (nn, 2))\n", "NoApplicableOverload_Kd: return gu(if c => (u, 1) else => (nn, 2))")]
    [InlineData("guard", "j10", JoinPositions + "    return fdt(if c => ([1: 2], v) else => ([3: 4], 5))\n", "")]
    [InlineData("guard", "j11", JoinPositions + "    let d: Dictionary<i32, i32> = [1: 2]\n    return fdt(if c => (d@move, 1) else => ([3: 4], 2))\n", "")]
    [InlineData("guard", "j12", JoinPositions + "    return fdt(if c => ([1: 2], 1) else => ([3: 4], 2))\n", "")]
    [InlineData("guard", "j13", JoinPositions + "    return fdt(if c => ([1: v], v) else => ([3: 4], 5))\n", "")]
    [InlineData("guard", "j01n", JoinPositions + "    return pt(if c => (n, 1) else => (r, 2))\n", "NoApplicableOverload_Kd: return pt(if c => (n, 1) else => (r, 2))")]
    [InlineData("guard", "j02n", JoinPositions + "    return pn((if c => (r, 1) else => (s, 2), 3))\n", "NoApplicableOverload_Kd: return pn((if c => (r, 1) else => (s, 2), 3))")]
    [InlineData("guard", "j03n", JoinPositions + "    return pu(match o\n        .Some(_) => (u, 1)\n        .None => (n, 2)\n    )\n", "NoApplicableOverload_Kd: return pu(match o")]
    [InlineData("guard", "j07n", JoinPositions + "    return gu(if c => (u, 1) else => (n, 2))\n", "NoApplicableOverload_Kd: return gu(if c => (u, 1) else => (n, 2))")]
    [InlineData("G729", "j09n", JoinPositions + "    var x: i32 = 1\n    var y: i32 = 2\n    let q = pick(if c => (x, 1) else => (y, 2))\n    y = 3\n    return q\n", "ComparisonLoanConflict_Kd: y = 3")]
    [InlineData("G729", "j26", JoinPositions + "    var x: i32 = 1\n    var y: i32 = 2\n    let q = pick(if c => (x@ref, 1) else => (y@uniq, 2))\n    return q\n", "")]
    [InlineData("G729", "j27", JoinPositions + "    let q = pick(if c => (v, 1) else => (u, 2))\n    return q\n", "")]
    [InlineData("G729", "j28", "func both(p: (ref{origin a}/i32, i32), q: uniq/i32) -> i32 => p.1\n" + JoinPositions + "    var x: i32 = 1\n    var y: i32 = 2\n    return both(if c => (x, 1) else => (y, 2), x@uniq)\n", "CallActivationConflict_Kd: return both(if c => (x, 1) else => (y, 2), x@uniq)")]
    [InlineData("guard", "j29", JoinPositions + "    let q = pick(if c => (n, 1) else => (m, 2))\n    return q\n", "")]
    [InlineData("guard", "j30", JoinPositions + "    return pu(if c => (u, 1) else => (w, 2))\n", "")]
    [InlineData("G729", "j31", HandleJoins + "    let h1 = Box.init(v: 10)@rc\n    let h2 = Box.init(v: 20)@rc\n    let k = firstO(if c => (h1, 1) else => (h2, 2))\n    return k.read()\n", "")]
    [InlineData("G729", "j32", HandleJoins + "    let h1 = Box.init(v: 10)@obj\n    let h2 = Box.init(v: 20)@obj\n    let k = firstO(if c => (h1, 1) else => (h2, 2))\n    return k.read()\n", "")]
    [InlineData("G729", "j33", HandleJoins + "    let h1 = Box.init(v: 10)@rc\n    let h2 = Box.init(v: 20)@rc\n    return firstO(if c => (h1@move, 1) else => (h2@move, 2)).read()\n", "ComparisonLoanConflict_Kd: return firstO(if c => (h1@move, 1) else => (h2@move, 2)).read()")]
    [InlineData("G729", "j34", HandleJoins + "    let h1 = Box.init(v: 10)@obj\n    let h2 = Box.init(v: 20)@obj\n    return firstO(if c => (h1@move, 1) else => (h2@move, 2)).read()\n", "ComparisonLoanConflict_Kd: return firstO(if c => (h1@move, 1) else => (h2@move, 2)).read()")]
    [InlineData("G729", "j35", HandleJoins + "    let h1 = Box.init(v: 10)@arc\n    let h2 = Box.init(v: 20)@arc\n    let k = firstO(if c => (h1, 1) else => (h2, 2))\n    return k.read()\n", "")]
    [InlineData("G729", "j36", HandleJoins + "    let h1 = Box.init(v: 10)@arc\n    let h2 = Box.init(v: 20)@arc\n    return lookO(if c => (h1, 1) else => (h2, 2))\n", "")]
    [InlineData("G729", "j37", HandleJoins + "    let h1 = Box.init(v: 10)@rc\n    let h2 = Box.init(v: 20)@rc\n    return lookO(if c => (h1, 1) else => (h2, 2))\n", "")]
    [InlineData("G729", "j38", HandleJoins + "    let h1 = Box.init(v: 10)@arc\n    let h2 = Box.init(v: 20)@arc\n    return firstO(if c => (h1@move, 1) else => (h2@move, 2)).read()\n", "ComparisonLoanConflict_Kd: return firstO(if c => (h1@move, 1) else => (h2@move, 2)).read()")]
    [InlineData("G729", "j39", "func fe(p: ((ref{origin a}/i32, i32), i32)) -> i32 => p.1\n" + JoinPositions + "    var x: i32 = 1\n    var y: i32 = 2\n    return fe((if c => (x, 1) else => (y, 2), 3))\n", "")]
    // PLAN G729: the adaptation decides an overload (j16: no numeric conversion to i64); a shared reference beside a uniq slot, value-read
    // into one i32 (j17, the interim above); an explicit T at a ref/T slot (j18, the interim) and its twin (j18n: an i32 Place has no
    // ref/i64 row). A typed Tuple or array literal
    // part is typed whole (BU-43): its Type, not its elements, fits (j19n, j20n: no element adaptation; j19: the same Type). The join is
    // one value, ranked by the Expected-Type fitting row at both candidates, so step 2 decides (j20: SPEC 10.4 step 1, PLAN G814-V).
    [InlineData("G729", "j16", "func fo(p: (i32, i32)) -> i32 => 0\nfunc fo(p: (i64, i32)) -> i32 => 1\n" + JoinPositions + "    return fo(if c => (n, 1) else => (m, 2))\n", "")]
    [InlineData("G729", "j17", JoinPositions + "    return pr(if c => (n, 1) else => (u, 2))\n", "")]
    [InlineData("G729", "j18", JoinPositions + "    var x: i32 = 1\n    var y: i32 = 2\n    return gr<i32>(if c => (x, 1) else => (y, 2))\n", "")]
    [InlineData("guard", "j18n", JoinPositions + "    var x: i32 = 1\n    var y: i32 = 2\n    return gr<i64>(if c => (x, 1) else => (y, 2))\n", "NoApplicableOverload_Kd: return gr<i64>(if c => (x, 1) else => (y, 2))")]
    [InlineData("guard", "j19", "func pn2(p: ((ref{origin a}/i32, ref{a}/i32), i32)) -> i32 => p.1\n" + JoinPositions + "    return pn2(if c => ((n, m), 1) else => ((m, n), 2))\n", "")]
    [InlineData("guard", "j19n", JoinPositions + "    return pn(if c => ((n, m), 1) else => ((m, n), 2))\n", "")] // V by the j20n sentences (label-p7a.md).
    [InlineData("G814-V", "j20", "func fw(p: ((ref{origin a}/i32, ref{a}/i32), i32)) -> bool => true\nfunc fw(p: (ref{origin b}/(ref{origin a}/i32, ref{a}/i32), i32)) -> i32 => 0\n" + JoinPositions + "    let q2 = (n, m)\n    let q = fw(if c => ((n, m), 1) else => (q2, 2))\n    return 0\n", "AmbiguousBinding_Kd: let q = fw(if c => ((n, m), 1) else => (q2, 2))")]
    [InlineData("guard", "j20n", "func fta(p: (Array<i32>, i32)) -> i32 => p.1\n" + JoinPositions + "    return fta(if c => ([n], 1) else => ([m], 2))\n", "")] // SPEC 10.5.1 ¶2, 4.3.1 ¶1: each element is fitted at the candidate's element Type (supersedes BU-43's typed-whole part here; label-p7a.md).
    // SPEC 10.2 row 2, 4.3.1, 3.6 (R7-I2 d2 H8): a waiting aggregate at a `ref/U` position inside a join's sources is the owner temporary
    // of U, so the borrowed candidate applies too (j20d ties, as j20). A candidate only it makes applicable borrows a source's temporary,
    // which ends with the source (SPEC 3.6's inspectRecord: s36j; s36a, one temporary through the call, is valid): A5's record after
    // selection (j20s-l, s36j's second source; PLAN G1838).
    [InlineData("R7-I2 d2 H8", "j20d", "func fv(p: ((i32, i32), i32)) -> bool => true\nfunc fv(p: (ref{origin b}/(i32, i32), i32)) -> i32 => 0\n" + JoinPositions + "    let q2 = (v, v)\n    let q = fv(if c => ((v, 1), 1) else => (q2, 2))\n    return 0\n", "AmbiguousBinding_Kd: let q = fv(if c => ((v, 1), 1) else => (q2, 2))")]
    [InlineData("R7-I2 d2 H8", "j20s-l", "func fvs(p: (ref{origin b}/(i32, i32), i32)) -> i32 => p.1\n" + JoinPositions + "    let q2 = (v, v)\n    return fvs(if c => ((v, 1), 1) else => (q2, 2))\n", "ComparisonLoanConflict_Kd: return fvs(if c => ((v, 1), 1) else => (q2, 2))")]
    [InlineData("R7-I2 d2 H8", "s36j", SpecRecord + "    return inspectRecord(if ready => (1, [2 of 1]) else => (2, [2 of 2]))\n", "ComparisonLoanConflict_Kd: return inspectRecord(if ready => (1, [2 of 1]) else => (2, [2 of 2]))")] // SPEC 3.6: each source's temporary ends with the source, a record per source on the one line (PLAN G2947).
    [InlineData("R7-I2 d2 H8", "s36a", SpecRecord + "    return inspectRecord((1, if ready => [2 of 1] else => [2 of 2]))\n", "")]
    // SPEC 10.2 row 2, 4.3.1, 14.2.1 (R7-I2 d2 U3): an aggregate position at `ref/U` in a join's sources is the owner temporary of U at
    // a candidate's fit (Materialization), also where its whole waits: j20w and j20d tie as j20 does. j20s and j20s-l: I by SPEC 3.6,
    // 14.2.1 (a source's temporary at a `ref/U` position ends with the source); Loan conflicts after selection (10.4, 10.6). j20s-v: V,
    // Places borrowed in their sources (SPEC 10.2 row 1); place 0 is Typed.
    [InlineData("R7-I2 d2 U3", "j20w", "func fw(p: ((ref{origin a}/i32, ref{a}/i32), i32)) -> bool => true\nfunc fw(p: (ref{origin b}/(ref{origin a}/i32, ref{a}/i32), i32)) -> i32 => 0\n" + JoinPositions + "    let q = fw(if c => ((n, m), 1) else => ((m, n), 2))\n    return 0\n", "AmbiguousBinding_Kd: let q = fw(if c => ((n, m), 1) else => ((m, n), 2))")]
    [InlineData("R7-I2 d2 U3", "j20s", "func fws(p: (ref{origin b}/(ref{origin a}/i32, ref{a}/i32), i32)) -> i32 => p.1\n" + JoinPositions + "    let q2 = (n, m)\n    return fws(if c => ((n, m), 1) else => (q2, 2))\n", "ComparisonLoanConflict_Kd: return fws(if c => ((n, m), 1) else => (q2, 2))")] // S-j (I2D2-47 item 3): U3's T3 path; the Tuple is a temporary that ends with its source (SPEC 3.6), as with the join's Type written (PLAN G2947).
    [InlineData("R7-I2 d2 U3", "j20s-v", "func fws(p: (ref{origin b}/(ref{origin a}/i32, ref{a}/i32), i32)) -> i32 => p.1\n" + JoinPositions + "    let q1 = (n, m)\n    let q2 = (m, n)\n    return fws(if c => (q1, 1) else => (q2, 2))\n", "")]
    // SPEC 14.2.1 (PLAN G1856): its two lines. A join read by value beside a reference is valid; lent on, the call's temporary ends with its source.
    [InlineData("guard", "s1421v", "func identity<T>(value: T) -> T => value@move\nfunc takeWide(value: i64) => ()\nfunc passWide(value: ref/i64) -> ref/i64 => value\nfunc k(ready: bool, wideRef: ref/i64)\n    takeWide(if ready => passWide(identity(1)) else => wideRef)\n", "")]
    [InlineData("guard", "s1421i", "func identity<T>(value: T) -> T => value@move\nfunc inspectWide(value: ref/i64) => ()\nfunc passWide(value: ref/i64) -> ref/i64 => value\nfunc k(ready: bool, wideRef: ref/i64)\n    inspectWide(if ready => passWide(identity(1)) else => wideRef)\n", "ComparisonLoanConflict_Kd: inspectWide(if ready => passWide(identity(1)) else => wideRef)")]
    // SPEC 10.2, 14.9.2 (PLAN G1857): a declared binding's join of two Places borrows neither Place's `let`; a source's temporary ends with the source.
    [InlineData("guard", "jl-decl-v", "func k(c: bool, v: i32) -> i32\n    let q2 = (v, v)\n    let q3 = (v, 2)\n    let q: (ref/(i32, i32), i32) = if c => (q2, 1) else => (q3, 2)\n    return q.1\n", "")]
    [InlineData("guard", "jl-decl", "func k(c: bool, v: i32) -> i32\n    let q2 = (v, v)\n    let q: (ref/(i32, i32), i32) = if c => ((v, 1), 1) else => (q2, 2)\n    return q.1\n", "ComparisonLoanConflict_Kd: let q: (ref/(i32, i32), i32) = if c => ((v, 1), 1) else => (q2, 2)")]
    // SPEC 14.9.2 step 2 (PLAN G729, finding I1): a position holding literals beside safe reference layers over a read Type has that Type,
    // the references value-read, as a join's own sources do (BesideLiterals): no temporary, at a call (j21, j22 the overload it decides, j24
    // nested, j25 with no Loan after the call) and at a let (j23; j23n its twin, the position's i32 at bool).
    [InlineData("G729", "j21", JoinPositions + "    return pt(if c => (n, 1) else => (1, 2))\n", "")]
    [InlineData("G729", "j22", "func fo2(p: (i64, i32)) -> i32 => 0\nfunc fo2(p: (bool, i32)) -> i32 => 1\n" + JoinPositions + "    return fo2(if c => (r, 1) else => (1, 2))\n", "")]
    [InlineData("G729", "j23", JoinPositions + "    let q = if c => (n, 1) else => (1, 2)\n    return q.0\n", "")]
    [InlineData("guard", "t-tupt", JoinPositions + "    let t = if c => (n, v) else => (v, v)\n    return t.1\n", "")] // design-letunit P1; V by SPEC 14.9.2 step 2 at every place (O-352 (a)): accepted (R7-I2 e1).
    [InlineData("guard", "j23n", JoinPositions + "    let q = if c => (n, 1) else => (1, 2)\n    let z: bool = q.0\n    return 0\n", "TypeMismatch_Kd: let z: bool = q.0")]
    [InlineData("G729", "j24", JoinPositions + "    return pn(if c => ((n, 1), 2) else => ((1, 2), 3))\n", "")]
    [InlineData("G729", "j25", JoinPositions + "    var x: i32 = 1\n    let q = pt(if c => (x@ref, 1) else => (1, 2))\n    x = 3\n    return q\n", "")]
    // SPEC 15.6.1, 15.6.5 (PLAN G378 on G1480; M's stack RP17 §5, the twins of the corpus' s9_jtuple programs): a join of Tuple literals at a
    // callback's slot meets the callback's whole contract, so an I twin keeps UnprovenOriginContract_Kd at the callback: an unrelated region
    // (tw-ws-i; tw-wn-i beside Never), the join's meet (tw-mx-i), a nested Closure's input (tw-nc-i), a local Borrow (tw-lc-i). V twins: accepted.
    [InlineData("G378", "tw-ws-i", CallbackJoins + "    return run(func [] (p: (ref/ref{a}/i32, i32)) -> i32 => 0, if c => (w, 1) else => (w, 2))\n", "UnprovenOriginContract_Kd: return run(func [] (p: (ref/ref{a}/i32, i32)) -> i32 => 0, if c => (w, 1) else => (w, 2))")]
    [InlineData("G378", "tw-ws-v", CallbackJoins + "    b outlives a\n    return run(func [] (p: (ref/ref{a}/i32, i32)) -> i32 => 0, if c => (w, 1) else => (w, 2))\n", "")]
    [InlineData("G378", "tw-wn-i", CallbackJoins + "    return run(func [] (p: (ref/ref{a}/i32, i32)) -> i32 => 0, if c => (w, 1) else => (stop(), 2))\n", "UnprovenOriginContract_Kd: return run(func [] (p: (ref/ref{a}/i32, i32)) -> i32 => 0, if c => (w, 1) else => (stop(), 2))")]
    [InlineData("G378", "tw-mx-i", CallbackJoins + "    b outlives a\n    return run(func [] (p: (ref/ref{b}/i32, i32)) -> i32 => 0, if c => (v, 1) else => (w, 2))\n", "UnprovenOriginContract_Kd: return run(func [] (p: (ref/ref{b}/i32, i32)) -> i32 => 0, if c => (v, 1) else => (w, 2))")]
    [InlineData("G378", "tw-mx-v", CallbackJoins + "    b outlives a\n    return run(func [] (p: (ref/ref{a}/i32, i32)) -> i32 => 0, if c => (v, 1) else => (w, 2))\n", "")]
    [InlineData("G378", "tw-nc-i", CallbackJoins + "    b outlives a\n    let g = func [] (q: ref/i32, e: bool) -> i32 => run(func [] (p: (ref/ref{a}/i32, i32)) -> i32 => 0, if e => (q@ref, 1) else => (stop(), 2))\n    return g(a, c)\n", "UnprovenOriginContract_Kd: let g = func [] (q: ref/i32, e: bool) -> i32 => run(func [] (p: (ref/ref{a}/i32, i32)) -> i32 => 0, if e => (q@ref, 1) else => (stop(), 2))")]
    [InlineData("G378", "tw-nc-v", CallbackJoins + "    b outlives a\n    let g = func [] (q: ref/ref{a}/i32, e: bool) -> i32 => run(func [] (p: (ref/ref{a}/i32, i32)) -> i32 => 0, if e => (q, 1) else => (stop(), 2))\n    return g(v, c)\n", "")]
    [InlineData("G378", "tw-lc-i", CallbackJoins + "    b outlives a\n    let x: i32 = 1\n    let r = x@ref\n    return run(func [] (p: (ref/ref{a}/i32, i32)) -> i32 => 0, if c => (r@ref, 1) else => (stop(), 2))\n", "UnprovenOriginContract_Kd: return run(func [] (p: (ref/ref{a}/i32, i32)) -> i32 => 0, if c => (r@ref, 1) else => (stop(), 2))")]
    // SPEC 4.3.1 Places (P1, P3), 14.9.2 steps 1-2, 10.5.1 (R7-I2 d2 U2): a standing Type's disagreement with a place below it is judged once,
    // by the whole's root. A `let` join is its own root: tc-let, tc-i1, tc-i2, tc-i3 and u2-fi2 (Q17 class 1, closed here) and u2-sk (a
    // skeleton) are rejected at the join. A join that waits for an enclosing formation reports none, its parts meeting at the root's places
    // (nest-m1, nest-m2, nest-m3 and their call forms), nor does one whose places a decider judges (AtClassifiedPosition): at a classified
    // position, its call's probe, again on DecideTaken's re-probe (u2-fx, u2-fxa2, u2-fxc, and u2-ftw, whose `fail()` part keeps the join
    // awaiting Never after the take), or the probe it is nested in (u2-tupv). DecideTaken judges a taken join under the probe (R7-M296),
    // so u2-ftw5, whose take completes its only waiting callable at slot G, is judged there too. u2-ftw3 and u2-ftw4 decide under the
    // probe, a typed part standing at each place of their callables.
    // tc-call, tc-typed, tc-v and tc-vn keep their verdicts.
    [InlineData("R7-I2 d2 U2", "tc-let", Sources + SourcesBody + "    let pt = (y, y)\n    let j = if c => (pt, 1) else => ((u@ref, 1), 2)\n    return r\n", "TypeMismatch_Kd: let j = if c => (pt, 1) else => ((u@ref, 1), 2)")]
    [InlineData("R7-I2 d2 U2", "tc-i1", Sources + SourcesBody + "    let pt = (y, y)\n    let j = if c => (pt, 1) else => ((1, u@ref), 2)\n    return r\n", "TypeMismatch_Kd: let j = if c => (pt, 1) else => ((1, u@ref), 2)")]
    [InlineData("R7-I2 d2 U2", "tc-i2", Sources + SourcesBody + "    let pp = ((y, y), 1)\n    let j = if c => (pp, 1) else => (((u@ref, 1), 2), 3)\n    return r\n", "TypeMismatch_Kd: let j = if c => (pp, 1) else => (((u@ref, 1), 2), 3)")]
    [InlineData("R7-I2 d2 U2", "tc-i3", Sources + SourcesBody + "    let pt = (y, y)\n    let j = match c\n        true => (pt, 1)\n        false => ((u@ref, 1), 2)\n    return r\n", "TypeMismatch_Kd: let j = match c")]
    [InlineData("R7-I2 d2 U2", "u2-fi2", Sources + "func inc(v: i32) -> i32 => v\nfunc k(c: bool, d: bool, x: i64, b: bool, y: i32, xs: Array<i32>, f: (i32) -> i32) -> i32\n    var r: i32 = 0\n    var u: i32 = 1\n    var v: i32 = 2\n    let fp = (f@move, 1)\n    let j = if c => (fp@move, 1) else => ((inc, 1), 2)\n    return r\n", "TypeMismatch_Kd: let j = if c => (fp@move, 1) else => ((inc, 1), 2)")]
    [InlineData("R7-I2 d2 U2", "u2-sk", Sources + SourcesBody + "    let pt = (y, y)\n    let j = if c => (y, 1) else => ((1, 2), 3)\n    return r\n", "TypeMismatch_Kd: let j = if c => (y, 1) else => ((1, 2), 3)")]
    [InlineData("R7-I2 d2 U2", "n1g", Sources + SourcesBody + "    let pt = (y, y)\n    let j = if c => (if d => pt else => (u@ref, fail())) else => pt\n    return r\n", "TypeMismatch_Kd: let j = if c => (if d => pt else => (u@ref, fail())) else => pt")] // I (4.3.1 P1: place 0 [u@ref] against pt's i32); accepted until R7-I2 d2 U4 routed its whole joins to the root (tw15-ptl's family).
    [InlineData("R7-I2 d2 U2", "nest-m1", Sources + SourcesBody + "    let pt = (y, y)\n    let j = if c => (if d => pt else => (u@ref, 1)) else => (y, 2)\n    return r\n", "")]
    [InlineData("R7-I2 d2 U2", "nest-m2", Sources + SourcesBody + "    let pt = (y, y)\n    let j = if c => (if d => (pt, 1) else => ((u@ref, 1), 2)) else => ((y, 1), 3)\n    return r\n", "")]
    [InlineData("R7-I2 d2 U2", "nest-m3", Sources + SourcesBody + "    let pt = (y, y)\n    let j = if c => (if d => pt else => (u@ref, 1)) else => (2, 3)\n    return r\n", "")]
    [InlineData("R7-I2 d2 U2", "nest-m1-g", Sources + SourcesBody + "    let pt = (y, y)\n    r = g(if c => (if d => pt else => (u@ref, 1)) else => (y, 2))\n    return r\n", "")]
    [InlineData("R7-I2 d2 U2", "nest-m2-g", Sources + SourcesBody + "    let pt = (y, y)\n    r = g(if c => (if d => (pt, 1) else => ((u@ref, 1), 2)) else => ((y, 1), 3))\n    return r\n", "")]
    [InlineData("R7-I2 d2 U2", "nest-m3-g", Sources + SourcesBody + "    let pt = (y, y)\n    r = g(if c => (if d => pt else => (u@ref, 1)) else => (2, 3))\n    return r\n", "")]
    [InlineData("R7-I2 d2 U2", "u2-fx", Sources + "func pn(p: ((i32, i32), i32)) -> i32 => 0\n" + SourcesBody + "    let pt = (y, y)\n    r = pn(if c => (pt, 1) else => ((u@ref, 1), 2))\n    return r\n", "")]
    [InlineData("R7-I2 d2 U2", "u2-fxa2", Sources + "func fta(p: (Array<i32>, i32)) -> i32 => 0\n" + SourcesBody + "    r = fta(if c => (xs@move, 1) else => ([u@ref, v@ref], 2))\n    return r\n", "")]
    [InlineData("R7-I2 d2 U2", "u2-fxc", Sources + "func pw(p: ((i32, (i32) -> i32), (i32) -> i32)) -> i32 => 0\nfunc k(c: bool, y: i32, f: (i32) -> i32, h: (i32) -> i32) -> i32\n    var r: i32 = 0\n    var u: i32 = 1\n    var v: i32 = 2\n    r = pw(if c => ((y, f@move), func [] (a) => a) else => ((u@ref, func [] (a) => a), h@move))\n    return r\n", "")]
    [InlineData("R7-I2 d2 U2", "u2-ftw", Sources + "func pf2<F, G>(p: ((i32, F), G)) -> i32\n    F is Callable<(i32) -> i32>\n    G is Callable<(i32) -> i32>\n    return 0\nfunc k(c: bool, y: i32, f: (i32) -> i32) -> i32\n    var r: i32 = 0\n    var u: i32 = 1\n    r = pf2(if c => ((y, f@move), func (a) => a) else => ((u@ref, func (a) => a), fail()))\n    return r\n", "")]
    [InlineData("R7-I2 d2 U2", "u2-ftw3", Sources + "func pf2<F, G>(p: ((i32, F), G)) -> i32\n    F is Callable<(i32) -> i32>\n    G is Callable<(i32) -> i32>\n    return 0\nfunc k(c: bool, y: i32, f: (i32) -> i32, h: (i32) -> i32) -> i32\n    var r: i32 = 0\n    var u: i32 = 1\n    r = pf2(if c => ((y, f@move), func (a) => a) else => ((u@ref, func (a) => a), h@move))\n    return r\n", "")]
    [InlineData("R7-I2 d2 U2", "u2-ftw4", Sources + "func pfa<F>(p: Array<(i32, F)>) -> i32\n    F is Callable<(i32) -> i32>\n    return 0\nfunc k(c: bool, y: i32, f: (i32) -> i32) -> i32\n    var r: i32 = 0\n    var u: i32 = 1\n    r = pfa(if c => [(y, f@move), (u@ref, func (a) => a)] else => fail())\n    return r\n", "")]
    [InlineData("R7-I2 d2 U2", "u2-ftw5", Sources + "func pfb<F, G>(p: (Array<(i32, F)>, G)) -> i32\n    F is Callable<(i32) -> i32>\n    G is Callable<(i32) -> i32>\n    return 0\nfunc k(c: bool, y: i32, f: (i32) -> i32) -> i32\n    var r: i32 = 0\n    var u: i32 = 1\n    r = pfb(if c => ([(y, f@move), (u@ref, func (a) => a)], func (a) => a) else => fail())\n    return r\n", "")]
    [InlineData("R7-I2 d2 U2", "u2-tupv", Sources + SourcesBody + "    let pt = (y, y)\n    r = h2((if c => (pt, 1) else => ((u@ref, 1), 2), 3), (((y, 1), 4), 5))\n    return r\n", "")]
    [InlineData("R7-I2 d2 U2", "tc-v", Sources + SourcesBody + "    let pt = (y, y)\n    let j = if c => (pt, 1) else => ((y, 1), 2)\n    return r\n", "")]
    [InlineData("R7-I2 d2 U2", "tc-vn", Sources + SourcesBody + "    let pt = (y, y)\n    let j = if c => (pt, 1) else => (if d => ((u@ref, 1), 2) else => ((y, 1), 3))\n    return r\n", "")]
    [InlineData("R7-I2 d2 U2", "tc-call", Sources + SourcesBody + "    let pt = (y, y)\n    r = g(if c => (pt, 1) else => ((u@ref, 1), 2))\n    return r\n", "NoApplicableOverload_Kd: r = g(if c => (pt, 1) else => ((u@ref, 1), 2))")]
    [InlineData("R7-I2 d2 U2", "tc-typed", Sources + SourcesBody + "    let pt = (y, y)\n    let j = if c => (pt, y) else => ((u@ref, y), y)\n    return r\n", "TypeMismatch_Kd: let j = if c => (pt, y) else => ((u@ref, y), y)")]
    [InlineData("R7-I2 d2 U2", "tc-ref", Sources + "func k(c: bool, d: bool, x: i64, b: bool, y: i32, xs: Array<i32>, pr: ref/(i32, i32)) -> i32\n    var r: i32 = 0\n    var u: i32 = 1\n    var v: i32 = 2\n    let j = if c => (pr, 1) else => ((y, 1), 2)\n    return r\n", "TypeMismatch_Kd: let j = if c => (pr, 1) else => ((y, 1), 2)")] // I: `(y, 1)` meets pr's `ref/(i32, i32)` without adaptation (SPEC 4.3.1; R7-I2 d2 U1, which moved the interim Unsupported_Kd).
    // SPEC 10.5.1 ¶2, 4.3.1 Places (PLAN G1936, G1841): at a call, a join's position whose typed parts have no common Type (U1.6g (a))
    // is still met below a slot the candidate does not fix: parts that do not meet make the candidate inapplicable (g41r3-ja,
    // g41r3-jbi; g41r3-jb and g41r3-jt select the fixed candidate), and parts whose contravariant Origins differ meet at the call's
    // variable (g41r3-jc, PLAN G1421). At a place the candidate fixes, the fit fits each part (g41r3-run, g41r3-fr). Refs of two regions
    // meet at a common Type (SPEC 15.6.1), so the jcs forms are the Typed row at a call, a bare slot and a `let` (guards).
    [InlineData("R7-I2 G1936", "g41r3-jb", Sources + "func fo<T>(x: Array<T>) -> i32 => 0\nfunc fo(x: Array<(i32) -> i32>) -> i32 => 1\n" + SourcesBody + "    let f1 = func [] (a: i32) -> i32 => a\n    let f2 = func [] (a: i32) -> i32 => a + 1\n    r = fo(if c => [f1@move] else => [f2@move])\n    return r\n", "")]
    [InlineData("R7-I2 G1936", "g41r3-jt", Sources + "func pt2<T>(x: (T, i32)) -> i32 => 0\nfunc pt2(x: ((i32) -> i32, i32)) -> i32 => 1\n" + SourcesBody + "    let f1 = func [] (a: i32) -> i32 => a\n    let f2 = func [] (a: i32) -> i32 => a + 1\n    r = pt2(if c => (f1@move, 1) else => (f2@move, 2))\n    return r\n", "")]
    [InlineData("R7-I2 G1936", "g41r3-ja", Sources + SourcesBody + "    r = ga(if c => [y] else => [b])\n    return r\n", "NoApplicableOverload_Kd: r = ga(if c => [y] else => [b])")]
    [InlineData("R7-I2 G1936", "g41r3-jbi", Sources + SourcesBody + "    let f1 = func [] (a: i32) -> i32 => a\n    let f2 = func [] (a: i32) -> i32 => a + 1\n    r = ga(if c => [f1@move] else => [f2@move])\n    return r\n", "NoApplicableOverload_Kd: r = ga(if c => [f1@move] else => [f2@move])")]
    [InlineData("R7-I2 G1936", "g41r3-jc", Sources + FunctionContracts + "    let r = ga(if c => [fa@move] else => [fb@move])\n    return r\n", "")]
    [InlineData("R7-I2 G1936", "g41r3-run", Sources + "func run(x: Array<(i32) -> i32>) -> i32 => 0\n" + SourcesBody + "    let f1 = func [] (a: i32) -> i32 => a\n    let f2 = func [] (a: i32) -> i32 => a + 1\n    r = run(if c => [f1@move] else => [f2@move])\n    return r\n", "")]
    [InlineData("R7-I2 G1936", "g41r3-fr", Sources + "func fr(x: Array<ref{origin a}/i32>) -> i32 => 0\n" + FunctionContracts + "    let r = fr(if c => [s] else => [t])\n    return r\n", "")]
    [InlineData("R7-I2 G1936", "g41r3-jcs", Sources + "func h3<T>(a: T, x: Array<T>) -> i32 => 0\n" + FunctionContracts + "    let r = h3(s, if c => [s] else => [t])\n    return r\n", "")]
    [InlineData("R7-I2 G1936", "g41r3-jcsb", Sources + FunctionContracts + "    let r = h2(s, if c => s else => t)\n    return r\n", "")]
    [InlineData("R7-I2 G1936", "g41r3-jcsg", Sources + FunctionContracts + "    let r = g(if c => s else => t)\n    return r\n", "")]
    [InlineData("R7-I2 G1936", "g41r3-jcss", Sources + "func h3<T>(a: T, x: Array<T>) -> i32 => 0\n" + FunctionContracts + "    let r = h3(s, [s, t])\n    return r\n", "")]
    [InlineData("R7-I2 G1936", "g41r3-jcsl", Sources + FunctionContracts + "    let w = if c => [s] else => [t]\n    return 0\n", "")]
    [InlineData("R7-I2 G1936", "g41r3-jcsl1", Sources + FunctionContracts + "    let w = [s, t]\n    return 0\n", "")]
    [InlineData("R7-I2 G1936", "g41r3-jcslb", Sources + FunctionContracts + "    let w = if c => s else => t\n    return 0\n", "")]
    [InlineData("guard", "g41r3-rpi", "func fr2<T>(x: ref/T) -> i32 => 0\nfunc k(c: bool, pair: [2 of i32], pr: ref/[2 of i32]) -> i32 => fr2(if c => pair else => pr)\n", "")] // V: each part meets as the borrow that it is at `ref/T` (SPEC 10.5.1 paragraph 2, 10.2), so T = [2 of i32].
    [InlineData("R7-I2 G1936", "g41r3-fo2", "func fo2<T>(x: (i32) -> T) -> i32 => 0\nfunc k(c: bool) -> i32\n    let f1 = func [] (a: i32) -> i32 => a\n    let f2 = func [] (a: i32) -> i32 => a + 1\n    return fo2(if c => f1@move else => f2@move)\n", "NoApplicableOverload_Kd: return fo2(if c => f1@move else => f2@move)")] // I: the Function parts below T have no common Type (14.9.2 step 2 never erases, 7.7.4), so fo2 is inapplicable (SPEC 10.5.1 paragraph 2), as rv5b-ol at a Tuple place.
    // SPEC 10.5.1 ¶2, 4.3.1 Places (PLAN G1841, G978, G858's `[n, m]`): at a call the evidence meets an aggregate part at its places,
    // so an array literal's one element place is evidence by its parts' meet: `[u@ref, y]` meets at i32 (c2-pd), as r01 does at a
    // fixed array. Elements that do not meet make the candidate inapplicable (c2-pa, g41r3-pbi), a fixed candidate takes closures that
    // do not meet (c2-pb; g41r3-runs and g41r3-frs at a place the candidate fixes), and callables whose contravariant Origins
    // differ meet at the call's variable (c2-pc, PLAN G1421).
    [InlineData("R7-I2 G1841", "c2-pd", Sources + SourcesBody + "    r = ga([u@ref, y])\n    return r\n", "")]
    [InlineData("R7-I2 G1841", "c2-pa", Sources + SourcesBody + "    r = ga([y, b])\n    return r\n", "NoApplicableOverload_Kd: r = ga([y, b])")]
    [InlineData("R7-I2 G1841", "c2-pb", Sources + "func fo<T>(x: Array<T>) -> i32 => 0\nfunc fo(x: Array<(i32) -> i32>) -> i32 => 1\n" + SourcesBody + "    let f1 = func [] (a: i32) -> i32 => a\n    let f2 = func [] (a: i32) -> i32 => a + 1\n    r = fo([f1@move, f2@move])\n    return r\n", "")]
    [InlineData("R7-I2 G1841", "c2-pc", Sources + FunctionContracts + "    let r = ga([fa@move, fb@move])\n    return r\n", "")]
    [InlineData("R7-I2 G1841", "g41r3-pbi", Sources + SourcesBody + "    let f1 = func [] (a: i32) -> i32 => a\n    let f2 = func [] (a: i32) -> i32 => a + 1\n    r = ga([f1@move, f2@move])\n    return r\n", "NoApplicableOverload_Kd: r = ga([f1@move, f2@move])")]
    [InlineData("R7-I2 G1841", "g41r3-frs", Sources + "func fr(x: Array<ref{origin a}/i32>) -> i32 => 0\n" + FunctionContracts + "    let r = fr([s, t])\n    return r\n", "")]
    [InlineData("R7-I2 G1841", "g41r3-runs", Sources + "func run(x: Array<(i32) -> i32>) -> i32 => 0\n" + SourcesBody + "    let f1 = func [] (a: i32) -> i32 => a\n    let f2 = func [] (a: i32) -> i32 => a + 1\n    r = run([f1@move, f2@move])\n    return r\n", "")]
    // At a call, an aggregate literal beside a typed part at one position meets its Type at its places without adaptation (SPEC 10.5.1
    // ¶2, 4.3.1; PLAN G1841, Q17 class 1, closed here): below a slot (tw-pq-i) and as a whole at a bare slot (g41-pb-i); a place the
    // candidate fixes is fitted (g41-pqf-v), and parts that meet are accepted (tw-pq-v, g41-pb-v, g41-yy-v: `(y, y)` is a literal, its
    // parts meeting u@ref's at 0.0).
    [InlineData("R7-I2 G1841", "tw-pq-i", Sources + "func pq<T>(p: ((T, T), i32)) -> i32 => 0\n" + SourcesBody + "    let pt = (y, y)\n    r = pq(if c => (pt, 1) else => ((u@ref, 1), 2))\n    return r\n", "NoApplicableOverload_Kd: r = pq(if c => (pt, 1) else => ((u@ref, 1), 2))")]
    [InlineData("R7-I2 G1841", "tw-pq-v", Sources + "func pq<T>(p: ((T, T), i32)) -> i32 => 0\n" + SourcesBody + "    let pt = (y, y)\n    r = pq(if c => (pt, 1) else => (if d => ((u@ref, 1), 2) else => ((y, 1), 3)))\n    return r\n", "")]
    [InlineData("R7-I2 G1841", "g41-pb-i", Sources + "func pb<T>(p: (T, i32)) -> i32 => 0\n" + SourcesBody + "    let pt = (y, y)\n    r = pb(if c => (pt, 1) else => ((u@ref, 1), 2))\n    return r\n", "NoApplicableOverload_Kd: r = pb(if c => (pt, 1) else => ((u@ref, 1), 2))")]
    [InlineData("R7-I2 G1841", "g41-pb-v", Sources + "func pb<T>(p: (T, i32)) -> i32 => 0\n" + SourcesBody + "    let pt = (y, y)\n    r = pb(if c => (pt, 1) else => (if d => ((u@ref, 1), 2) else => ((y, 1), 3)))\n    return r\n", "")]
    [InlineData("R7-I2 G1841", "g41-pqf-v", Sources + "func pqf<T>(p: ((i32, T), i32)) -> i32 => 0\n" + SourcesBody + "    let pt = (y, y)\n    r = pqf(if c => (pt, 1) else => ((u@ref, 1), 2))\n    return r\n", "")]
    [InlineData("R7-I2 G1841", "g41-yy-v", Sources + "func pq<T>(p: ((T, T), i32)) -> i32 => 0\n" + SourcesBody + "    r = pq(if c => ((y, y), 1) else => ((u@ref, 1), 2))\n    return r\n", "")]
    // SPEC 10.5.1 bullet 2, 10.5.2, 7.7.4 (PLAN G1840; R7-I2 d2 U34 r1.4): a waiting callable at an F that other evidence binds is
    // completed at its position's Type, checked and erased there (tw-dec-v, tw-dec-v2); tw-dec-i2's inner place [(u@ref, 1), pt] at T
    // is g41-pb-i's (G1841).
    [InlineData("R7-I2 d2 U34", "tw-dec-v", Sources + "func pfg<F, G>(p: (Array<((i32, i32), F)>, G)) -> i32\n    F is Callable<(i32) -> i32>\n    G is Callable<(i32) -> i32>\n    return 0\nfunc k(c: bool, d: bool, y: i32, f: (i32) -> i32) -> i32\n    var r: i32 = 0\n    var u: i32 = 1\n    let pt = (y, y)\n    r = pfg(if c => ([((u@ref, 1), func (a) => a), (pt, f@move)], func (a) => a) else => fail())\n    return r\n", "")]
    [InlineData("R7-I2 d2 U34", "tw-dec-v2", Sources + "func pfg<F, G>(p: (Array<((i32, i32), F)>, G)) -> i32\n    F is Callable<(i32) -> i32>\n    G is Callable<(i32) -> i32>\n    return 0\nfunc k(c: bool, d: bool, y: i32, f: (i32) -> i32) -> i32\n    var r: i32 = 0\n    var u: i32 = 1\n    let pt = (y, y)\n    r = pfg(if c => (if d => [((u@ref, 1), func (a) => a)] else => [(pt, f@move)], func (a) => a) else => fail())\n    return r\n", "")]
    [InlineData("R7-I2 G1841", "tw-dec-i2", Sources + "func pfc<T, F, G>(p: (Array<(T, F)>, G)) -> i32\n    F is Callable<(i32) -> i32>\n    G is Callable<(i32) -> i32>\n    return 0\nfunc k(c: bool, d: bool, y: i32, f: (i32) -> i32) -> i32\n    var r: i32 = 0\n    var u: i32 = 1\n    let pt = (y, y)\n    r = pfc(if c => (if d => [((u@ref, 1), func (a) => a)] else => [(pt, f@move)], func (a) => a) else => fail())\n    return r\n", "NoApplicableOverload_Kd: r = pfc(if c => (if d => [((u@ref, 1), func (a) => a)] else => [(pt, f@move)], func (a) => a) else => fail())")]
    // SPEC 4.3.1 Places, 14.9.2 steps 2-3 (PLAN G394/G443; R7-I2 d2 U3): a whole at a classified position waits for its decider, so its
    // join is formed over its places from every part there, never at one typed source's Type: sources that differ in Origins alone at a
    // place meet at its common Type (g586h1-h5, h7; the `match`, `loop` and call forms o-m, o-mr, p-m, p-mr, p-mg, v-rw, v-rwr,
    // v-rw-u, lg-u, h4-nestm; p-i, h4-nest, h4-nestc, g1838-ln-u, nest-v, arr-g), as do safe reference layers over one read Type (ptyy,
    // ptyyc, ptyy-nest, dict, palv, pal; arr-gb, u3-arr, u4-arr-v and u4-arr-nest under a collecting array, whose root forms the
    // places of the joins it holds, R7-I2 e1), formerly BU-156's interim or a Type mismatch. The I forms keep their Language records: a Loan
    // conflict (o-mu, o-lpu; SPEC 15.6), the Proof record (o-mret, o-mretr, o-yret; 15.6.1) and a Shape disagreement at a place
    // (u3-i1 ... u3-i5).
    [InlineData("R7-I2 d2 U3", "g586h1", Sources + SourcesBody + "    let j = if c => (y, u@ref) else => (2, v@ref)\n    return r\n", "")]
    [InlineData("R7-I2 d2 U3", "g586h2", Sources + SourcesBody + "    let j = if c => (2, v@ref) else => (y, u@ref)\n    return r\n", "")]
    [InlineData("R7-I2 d2 U3", "g586h3", Sources + SourcesBody + "    r = g(if c => (y, u@ref) else => (2, v@ref))\n    return r\n", "")]
    [InlineData("R7-I2 d2 U3", "g586h4", Sources + SourcesBody + "    let j = if c => (y, u@ref) else => (2, y)\n    return r\n", "")]
    [InlineData("R7-I2 d2 U3", "g586h5", Sources + SourcesBody + "    let j = if c => (y, u@uniq) else => (2, v@uniq)\n    return r\n", "")]
    [InlineData("R7-I2 d2 U3", "g586h7", Sources + SourcesBody + "    let j = if c => (y, u@ref) else => (2, u@ref)\n    return r\n", "")]
    [InlineData("R7-I2 d2 U3", "o-m", Sources + SourcesBody + "    let j = match c\n        true => (y, u@ref)\n        false => (2, v@ref)\n    return r\n", "")]
    [InlineData("R7-I2 d2 U3", "o-mr", Sources + SourcesBody + "    let j = match c\n        true => (2, v@ref)\n        false => (y, u@ref)\n    return r\n", "")]
    [InlineData("R7-I2 d2 U3", "p-m", "func fp(x: (i32, ref{origin p}/i32)) -> i32 => 0\n" + Sources + SourcesBody + "    r = fp(match c\n        true => (y, u@ref)\n        false => (2, v@ref)\n    )\n    return r\n", "")]
    [InlineData("R7-I2 d2 U3", "p-mr", "func fp(x: (i32, ref{origin p}/i32)) -> i32 => 0\n" + Sources + SourcesBody + "    r = fp(match c\n        true => (2, v@ref)\n        false => (y, u@ref)\n    )\n    return r\n", "")]
    [InlineData("R7-I2 d2 U3", "p-mg", Sources + SourcesBody + "    r = g(match c\n        true => (y, u@ref)\n        false => (2, v@ref)\n    )\n    return r\n", "")]
    [InlineData("R7-I2 d2 U3", "v-rw", Sources + SourcesBody + "    let j = match c\n        true => (u@ref, u@ref)\n        false => (y, 1)\n    return r\n", "")]
    [InlineData("R7-I2 d2 U3", "v-rwr", Sources + SourcesBody + "    let j = match c\n        true => (y, 1)\n        false => (u@ref, u@ref)\n    return r\n", "")]
    [InlineData("R7-I2 d2 U3", "v-rw-u", Sources + SourcesBody + "    let j = match c\n        true => (u@ref, u@ref)\n        false => (y, 1)\n    r = g(j)\n    return r\n", "")]
    [InlineData("R7-I2 d2 U3", "lg-u", Sources + SourcesBody + "    return g(if c => (u@ref, u@ref) else => (y, 1))\n", "")]
    [InlineData("R7-I2 d2 U3", "g1838-ln-u", Sources + SourcesBody + "    let j = if c => (u@ref, u@ref) else => (if d => (y, 1) else => (y, 2))\n    return g(j)\n", "")]
    [InlineData("R7-I2 d2 U3", "nest-v", "func f(c: bool, d: bool, y: i32, u: ref/i32, v: ref/i32) -> i32\n    let j = if c => (y, u) else => (if d => (2, v) else => (3, v))\n    return 0\n", "")]
    [InlineData("R7-I2 d2 U3", "h4-nestm", Sources + SourcesBody + "    let j = match c\n        true => (if d => (y, u@ref) else => (y, u@ref))\n        false => (2, y)\n    return r\n", "")]
    [InlineData("R7-I2 d2 U3", "o-mu", Sources + SourcesBody + "    let j = match c\n        true => (y, u@ref)\n        false => (2, v@ref)\n    v = 5\n    r = g(j)\n    return r\n", "ComparisonLoanConflict_Kd: v = 5")]
    [InlineData("R7-I2 d2 U3", "o-lpu", Sources + SourcesBody + "    let j = loop\n        if c => exit (y, u@ref)\n        exit (2, v@ref)\n    v = 5\n    r = g(j)\n    return r\n", "ComparisonLoanConflict_Kd: v = 5")]
    [InlineData("R7-I2 d2 U3", "o-mret", OriginResult + "    let j = match c\n        true => (y, u)\n        false => (2, v)\n    return j\n", "UnprovenOriginRelation_Kd: return j")]
    [InlineData("R7-I2 d2 U3", "o-mretr", OriginResult + "    let j = match c\n        true => (2, v)\n        false => (y, u)\n    return j\n", "UnprovenOriginRelation_Kd: return j")]
    [InlineData("R7-I2 d2 U3", "o-yret", OriginResult + "    let j = if c\n        yield (y, u)\n    else\n        yield (2, v)\n    return j\n", "UnprovenOriginRelation_Kd: return j")]
    [InlineData("R7-I2 d2 U3", "ptyy", Sources + SourcesBody + "    let j = if c => (y, y) else => (u@ref, v@ref)\n    return r\n", "")]
    [InlineData("R7-I2 d2 U3", "ptyyc", Sources + SourcesBody + "    r = g(if c => (y, y) else => (u@ref, v@ref))\n    return r\n", "")]
    [InlineData("R7-I2 d2 U3", "ptyy-nest", Sources + SourcesBody + "    let j = if c => (y, y) else => (if d => (u@ref, v@ref) else => (u@ref, v@ref))\n    return r\n", "")]
    [InlineData("R7-I2 d2 U3", "dict", Sources + SourcesBody + "    let j = if c => [x: u@ref] else => [x: y]\n    return r\n", "")]
    [InlineData("R7-I2 d2 U3", "palv", Sources + SourcesBody + "    let j = if c => [y, y] else => [u@ref, 1]\n    return r\n", "")]
    [InlineData("R7-I2 d2 U3", "pal", Sources + SourcesBody + "    let pa = [y, y]\n    let j = if c => pa@move else => [u@ref, 1]\n    return r\n", "")]
    [InlineData("R7-I2 d2 U3", "p-i", "func fp(x: (i32, ref{origin p}/i32)) -> i32 => 0\n" + Sources + SourcesBody + "    r = fp(if c => (y, u@ref) else => (2, v@ref))\n    return r\n", "")]
    [InlineData("R7-I2 d2 U3", "h4-nest", Sources + SourcesBody + "    let j = if c => (if d => (y, u@ref) else => (y, u@ref)) else => (2, y)\n    return r\n", "")]
    [InlineData("R7-I2 d2 U3", "h4-nestc", Sources + SourcesBody + "    r = g(if c => (if d => (y, u@ref) else => (y, u@ref)) else => (2, y))\n    return r\n", "")]
    [InlineData("R7-I2 d2 U3", "arr-g", Sources + SourcesBody + "    let a = [if c => (y, u@ref) else => (2, y)]\n    return r\n", "")]
    [InlineData("R7-I2 d2 U3", "arr-gb", Sources + SourcesBody + "    let a = [if c => (y, u@ref) else => (y, y)]\n    return r\n", "")]
    [InlineData("R7-I2 d2 U3", "u3-arr", Sources + SourcesBody + "    let a = [if c => (y, y) else => (y, y)]\n    return r\n", "")]
    [InlineData("R7-I2 d2 U3", "u4-arr-v", Sources + SourcesBody + "    let pt = (y, y)\n    let a = [if c => pt else => (y, 1)]\n    return r\n", "")]
    [InlineData("R7-I2 d2 U3", "u4-arr-nest", Sources + SourcesBody + "    let pt = (y, y)\n    let a = [if c => (if d => pt else => (y, 1)) else => (u@ref, y)]\n    return r\n", "")]
    [InlineData("R7-I2 d2 U3", "u3-i1", Sources + SourcesBody + "    let j = if c => (y, u@ref) else => (\"s\", y)\n    return r\n", "TypeMismatch_Kd: let j = if c => (y, u@ref) else => (\"s\", y)")]
    [InlineData("R7-I2 d2 U3", "u3-i2", Sources + SourcesBody + "    let j = if c => [x: u@ref] else => [x: \"s\"]\n    return r\n", "TypeMismatch_Kd: let j = if c => [x: u@ref] else => [x: \"s\"]")]
    [InlineData("R7-I2 d2 U3", "u3-i3", Sources + SourcesBody + "    let a = [if c => (y, u@ref) else => (2, b)]\n    return r\n", "TypeMismatch_Kd: let a = [if c => (y, u@ref) else => (2, b)]")]
    [InlineData("R7-I2 d2 U3", "u3-i4", Sources + SourcesBody + "    r = g(if c => (y, u@ref) else => (b, y))\n    return r\n", "NoApplicableOverload_Kd: r = g(if c => (y, u@ref) else => (b, y))")]
    [InlineData("R7-I2 d2 U3", "u3-i5", Sources + SourcesBody + "    let j = match c\n        true => (y, u@ref)\n        false => (b, 2)\n    return r\n", "TypeMismatch_Kd: let j = match c")]
    // SPEC 4.3.1 Places, 14.9.2 step 2 (R7-I2 d2 U4): a join that holds a whole is formed once, at its root over its places (Whole,
    // AwaitsByParts), never at its typed sources' step-2 Type: a typed part's Type stands at each place below it (P1), so `ref/i32`
    // meets it without adaptation and disagrees, at the call as its inapplicable candidate (tw15-ptr, tw15-ptm, tw15-ptri, u4-i4,
    // u4-tup: a nested join waits for its call, ConflictWaits; b3-prc) and at a `let`, `match`, `loop`, array element or inferred
    // result as the root's Type mismatch (tw15-ptl, tw15-ptlm, tw15-ptn, u4-i1 at the outer `if`, u4-i2, u4-i3, u4-clo,
    // b3-prl, b3-nest2, n1-f3). V where every part meets at the typed part's Type (nest-typed, nest-typed-1, u4-v1, u4-dict-v, u34-tupv,
    // u34-fx; u4-arr-sib, whose sibling's `y` meets `u@ref` at .0's i32 as 4.3.1's `[n, m]`) and where an empty literal or a fill takes
    // it (n1-e, n1-ec, n1-f).
    [InlineData("R7-I2 d2 U4", "tw15-ptr", Sources + SourcesBody + "    let pt = (y, y)\n    r = g(if c => pt else => (u@ref, 1))\n    return r\n", "NoApplicableOverload_Kd: r = g(if c => pt else => (u@ref, 1))")]
    [InlineData("R7-I2 d2 U4", "tw15-ptm", Sources + SourcesBody + "    let pt = (y, y)\n    r = g(match c\n        true => pt\n        false => (u@ref, 1)\n    )\n    return r\n", "NoApplicableOverload_Kd: r = g(match c")]
    [InlineData("R7-I2 d2 U4", "tw15-ptl", Sources + SourcesBody + "    let pt = (y, y)\n    let j = if c => pt else => (u@ref, 1)\n    return r\n", "TypeMismatch_Kd: let j = if c => pt else => (u@ref, 1)")]
    [InlineData("R7-I2 d2 U4", "tw15-ptlm", Sources + SourcesBody + "    let pt = (y, y)\n    let j = match c\n        true => pt\n        false => (u@ref, 1)\n    return r\n", "TypeMismatch_Kd: let j = match c")]
    [InlineData("R7-I2 d2 U4", "tw15-ptn", Sources + SourcesBody + "    let pt = (y, y)\n    let j = if c => pt else => (u@ref, y)\n    return r\n", "TypeMismatch_Kd: let j = if c => pt else => (u@ref, y)")]
    [InlineData("R7-I2 d2 U4", "tw15-ptri", Sources + SourcesBody + "    let pt = (y, y)\n    r = g(if c => pt else => (u@ref, v@ref))\n    return r\n", "NoApplicableOverload_Kd: r = g(if c => pt else => (u@ref, v@ref))")]
    [InlineData("R7-I2 d2 U4", "u4-i1", Sources + SourcesBody + "    let pt = (y, y)\n    let j = if c => (if d => pt else => (u@ref, 1)) else => (v@ref, 2)\n    return r\n", "TypeMismatch_Kd: let j = if c => (if d => pt else => (u@ref, 1)) else => (v@ref, 2)")]
    [InlineData("R7-I2 d2 U4", "u4-i2", Sources + SourcesBody + "    let pt = (y, y)\n    let j = if c => pt else => (u@ref, u@ref)\n    return r\n", "TypeMismatch_Kd: let j = if c => pt else => (u@ref, u@ref)")]
    [InlineData("R7-I2 d2 U4", "u4-i3", Sources + SourcesBody + "    let pt = (y, y)\n    let j = loop\n        if c => exit pt\n        exit (u@ref, 1)\n    return r\n", "TypeMismatch_Kd: let j = loop")]
    [InlineData("R7-I2 d2 U4", "u4-i4", Sources + SourcesBody + "    let pt = (y, y)\n    r = g(if c => (if d => pt else => (u@ref, 1)) else => (v@ref, 2))\n    return r\n", "NoApplicableOverload_Kd: r = g(if c => (if d => pt else => (u@ref, 1)) else => (v@ref, 2))")]
    [InlineData("R7-I2 d2 U4", "u4-tup", Sources + SourcesBody + "    let pt = (y, y)\n    r = g((if c => pt else => (u@ref, 1), 2))\n    return r\n", "NoApplicableOverload_Kd: r = g((if c => pt else => (u@ref, 1), 2))")]
    [InlineData("R7-I2 d2 U4", "u4-arr-sib", Sources + SourcesBody + "    let pt = (y, y)\n    let a = [if c => pt else => (u@ref, 1), (y, 2)]\n    return r\n", "")]
    [InlineData("R7-I2 d2 U4", "u4-clo", Sources + SourcesBody + "    let pt = (y, y)\n    let f = func [u@ref] (c: bool, p: (i32, i32)) => if c => p else => (u@ref, 1)\n    return r\n", "TypeMismatch_Kd: let f = func [u@ref] (c: bool, p: (i32, i32)) => if c => p else => (u@ref, 1)")]
    [InlineData("R7-I2 d2 U4", "b3-prc", Sources + "func k(c: bool, d: bool, x: i64, b: bool, y: i32, xs: Array<i32>, pr: ref/(i32, i32)) -> i32\n    var r: i32 = 0\n    var u: i32 = 1\n    var v: i32 = 2\n    r = g(if c => pr else => (y, 1))\n    return r\n", "NoApplicableOverload_Kd: r = g(if c => pr else => (y, 1))")]
    [InlineData("R7-I2 d2 U4", "b3-prl", Sources + "func k(c: bool, d: bool, x: i64, b: bool, y: i32, xs: Array<i32>, pr: ref/(i32, i32)) -> i32\n    var r: i32 = 0\n    var u: i32 = 1\n    var v: i32 = 2\n    let j = if c => pr else => (y, 1)\n    return r\n", "TypeMismatch_Kd: let j = if c => pr else => (y, 1)")]
    [InlineData("R7-I2 d2 U4", "b3-nest2", Sources + "func k(c: bool, d: bool, x: i64, b: bool, y: i32, xs: Array<i32>, pr: ref/(i32, i32)) -> i32\n    var r: i32 = 0\n    var u: i32 = 1\n    var v: i32 = 2\n    let pt2 = (pr, 2)\n    let j = if c => pt2 else => ((y, 1), 2)\n    return r\n", "TypeMismatch_Kd: let j = if c => pt2 else => ((y, 1), 2)")]
    [InlineData("R7-I2 d2 U4", "n1-f3", Sources + SourcesBody + "    let fx: [2 of i32] = [y, y]\n    let j = if c => fx else => [3 of 1]\n    return r\n", "TypeMismatch_Kd: let j = if c => fx else => [3 of 1]")]
    [InlineData("R7-I2 d2 U4", "nest-typed", Sources + SourcesBody + "    let pt = (y, y)\n    let j = if c => (if d => pt else => (y, 1)) else => (u@ref, 2)\n    return r\n", "")]
    [InlineData("R7-I2 d2 U4", "nest-typed-1", Sources + SourcesBody + "    let pt = (y, y)\n    let j = if c => (if d => pt else => (1, 1)) else => (u@ref, 2)\n    return r\n", "")]
    [InlineData("R7-I2 d2 U4", "u4-v1", Sources + SourcesBody + "    let pt = (y, y)\n    let j = if c => pt else => (if d => (u@ref, 1) else => (y, 2))\n    return r\n", "")]
    [InlineData("R7-I2 d2 U4", "u4-dict-v", Sources + SourcesBody + "    let pt = (y, y)\n    let m = [1: if c => pt else => (y, 1)]\n    return r\n", "")]
    [InlineData("R7-I2 d2 U4", "u34-tupv", Sources + SourcesBody + "    let pt = (y, y)\n    r = h2((if c => pt else => (u@ref, 1), 3), ((y, 1), 4))\n    return r\n", "")]
    [InlineData("R7-I2 d2 U4", "u34-fx", Sources + "func pn2(p: (i32, i32)) -> i32 => 0\n" + SourcesBody + "    let pt = (y, y)\n    r = pn2(if c => pt else => (u@ref, 1))\n    return r\n", "")]
    [InlineData("R7-I2 d2 U4", "n1-e", Sources + SourcesBody + "    let j = if c => xs@move else => []\n    return r\n", "")]
    [InlineData("R7-I2 d2 U4", "n1-ec", Sources + SourcesBody + "    r = fai(if c => xs@move else => [])\n    return r\n", "")]
    [InlineData("R7-I2 d2 U4", "n1-f", Sources + SourcesBody + "    let fx: [2 of i32] = [y, y]\n    let j = if c => fx else => [2 of 1]\n    return r\n", "")]
    // SPEC 14.9.2 steps 2-4, 15.3.6 (PLAN G2947): a waiting source beside a typed one has a Type of its own (AWaitingSourceTakesPartInItsPlacesType), a region
    // at each position of the place: at an invariant one the place's own variable, which the fits equate (iv); one at each of two like positions (pt); a
    // contextual Case's two arguments apart (j1, c1: PLAN G1960; res2). con-tup: a contravariant difference is a region of the place at the waiting source too.
    // bad-*: the source is bound once and fitted once, so each failure in it has one record and no Origin record beside it (SPEC 23.1.2; bad-shape and
    // bad-two hold two failures).
    [InlineData("G2947", "iv-v", "func f(c: bool, y: ref/i32, p: Option<uniq{origin m}/Option<ref{y}/i32>>, o: uniq{origin n}/Option<ref{y}/i32>) -> i32\n    let d = if c => p@move else => .Some(o@move)\n    return 0\n", "")]
    [InlineData("guard", "iv-i", "func f(c: bool, y: ref/i32, w: ref/i32, p: Option<uniq{origin m}/Option<ref{y}/i32>>, o: uniq{origin n}/Option<ref{w}/i32>) -> i32\n    let d = if c => p@move else => .Some(o@move)\n    return 0\n", "UnprovenOriginRelation_Kd: let d = if c => p@move else => .Some(o@move)")]
    [InlineData("G2947", "pt-v", "func f(c: bool, y: ref/i32, w: ref/i32, x: ref/i32, p: Option<(ref{y}/i32, ref{y}/i32)>) -> ref{y}/i32\n    w outlives y\n    let d = if c => p else => .Some((w, x))\n    match d\n        .Some(let r) => return r.0\n        .None => return y\n", "")]
    [InlineData("G2947", "pt-i", "func f(c: bool, y: ref/i32, w: ref/i32, x: ref/i32, p: Option<(ref{y}/i32, ref{y}/i32)>) -> ref{y}/i32\n    w outlives y\n    let d = if c => p else => .Some((w, x))\n    match d\n        .Some(let r) => return r.1\n        .None => return y\n", "UnprovenOriginRelation_Kd: .Some(let r) => return r.1")]
    [InlineData("G2947", "j1", "func me(v: ref{origin a}/i64) -> Result<i64, ref{a}/i64> => .Err(v)\nfunc f(c: bool, n: ref/i64, m: ref/i64) -> ()\n    let j = if c => .Err(n) else => me(m)\n", "")]
    [InlineData("G2947", "c1", "func me(v: ref{origin a}/i64) -> Result<i64, ref{a}/i64> => .Err(v)\nfunc f(c: bool, n: ref/i64, m: ref/i64) -> ()\n    let g = func [n, m] (q: bool)\n        if q => return .Err(n)\n        return me(m)\n    let r = g(c)\n", "")]
    [InlineData("guard", "res2-v", "func f(c: bool, n: ref/i32, m: ref/i32, p: Result<ref{n}/i32, ref{m}/i32>, x: ref/i32) -> Result<ref{n}/i32, ref{m}/i32>\n    x outlives n\n    let j = if c => .Ok(x) else => p\n    return j\n", "")]
    [InlineData("G2947", "res2-i", "func f(c: bool, n: ref/i32, m: ref/i32, p: Result<ref{n}/i32, ref{m}/i32>, x: ref/i32) -> Result<ref{n}/i32, ref{m}/i32>\n    x outlives m\n    let j = if c => .Ok(x) else => p\n    return j\n", "UnprovenOriginRelation_Kd: return j")]
    [InlineData("G1421", "con-tup", "struct Con {origin a}\n    public let f: (ref{a}/i32) -> i32\n    public init(f: (ref{a}/i32) -> i32) => self.f = f@move\nfunc f(c: bool, y: ref/i32, w: ref/i32, p: (i32, Con{y}), k: Con{w}) -> i32\n    let d = if c => p@move else => (2, k@move)\n    return 0\n", "")]
    [InlineData("guard", "bad-name", WaitedJoin + "    let d = if c => p else => .Some(nope)\n    return use(d)\n", "UnresolvedBinding_Kd: let d = if c => p else => .Some(nope)")]
    [InlineData("G2947", "bad-type", WaitedJoin + "    let d = if c => p else => .Some(true)\n    return use(d)\n", "TypeMismatch_Kd: let d = if c => p else => .Some(true)")]
    [InlineData("guard", "bad-nest", WaitedJoin + "    let d = if c => p else => (if c2 => .Some(nope) else => .None)\n    return use(d)\n", "UnresolvedBinding_Kd: let d = if c => p else => (if c2 => .Some(nope) else => .None)")]
    [InlineData("G2947", "bad-nest2", WaitedJoin + "    let d = if c => p else => (if c2 => .Some(true) else => .Some(w))\n    return use(d)\n", "TypeMismatch_Kd: let d = if c => p else => (if c2 => .Some(true) else => .Some(w))")]
    [InlineData("guard", "bad-arg", WaitedJoin + "    let d = wrap(if c => p else => .Some(nope))\n    return use(d)\n", "UnresolvedBinding_Kd: let d = wrap(if c => p else => .Some(nope))")]
    [InlineData("guard", "bad-arr", WaitedJoin + "    let d = [p, if c => .Some(nope) else => .None]\n    return 0\n", "UnresolvedBinding_Kd: let d = [p, if c => .Some(nope) else => .None]")]
    [InlineData("guard", "bad-shape", WaitedJoin + "    let d = if c => (p, 1) else => (.Some(w), 2, 3)\n    return 0\n", "TypeMismatch_Kd: let d = if c => (p, 1) else => (.Some(w), 2, 3) | UnresolvedBinding_Kd: let d = if c => (p, 1) else => (.Some(w), 2, 3)")]
    [InlineData("G2947", "bad-two", WaitedJoin + "    let d = if c => p else if c2 => .Some(nope) else => .Some(true)\n    return 0\n", "UnresolvedBinding_Kd: let d = if c => p else if c2 => .Some(nope) else => .Some(true) | TypeMismatch_Kd: let d = if c => p else if c2 => .Some(nope) else => .Some(true)")]
    [InlineData("guard", "bad-case", WaitedJoin + "    let d = if c => p else => .Nope(w)\n    return 0\n", "UnresolvedBinding_Kd: let d = if c => p else => .Nope(w)")]
    [InlineData("guard", "bad-tupn", WaitedJoin + "    let d = if c => (p, 1) else => (.Some(nope), 2)\n    return 0\n", "UnresolvedBinding_Kd: let d = if c => (p, 1) else => (.Some(nope), 2)")]
    // SPEC 14.9.2 steps 3-4, 15.6.1 (PLAN G2947): a join in a waited place meets its Target by rows at its own sources, as a bound source does, so a nested join,
    // and one of parts that await an integer Type there (await-*), has the verdict and the records of its typed twin.
    [InlineData("guard", "nest-v", "func f(c: bool, d: bool, n: i32, y: ref/i32, w: ref/i32) -> ref{y}/i32\n    let j = if c => (1, y) else => (if d => (2, y) else => (3, y))\n    return j.1\n", "")]
    [InlineData("guard", "nest-i", "func f(c: bool, d: bool, n: i32, y: ref/i32, w: ref/i32) -> ref{y}/i32\n    let j = if c => (1, y) else => (if d => (2, y) else => (3, w))\n    return j.1\n", "UnprovenOriginRelation_Kd: return j.1")]
    [InlineData("guard", "nest-first-v", "func f(c: bool, d: bool, n: i32, y: ref/i32, w: ref/i32) -> ref{y}/i32\n    let j = if c => (if d => (2, y) else => (3, y)) else => (1, y)\n    return j.1\n", "")]
    [InlineData("guard", "nest-first-i", "func f(c: bool, d: bool, n: i32, y: ref/i32, w: ref/i32) -> ref{y}/i32\n    let j = if c => (if d => (2, y) else => (3, w)) else => (1, y)\n    return j.1\n", "UnprovenOriginRelation_Kd: return j.1")]
    [InlineData("guard", "nest-typed-v", "func f(c: bool, d: bool, n: i32, y: ref/i32, w: ref/i32) -> ref{y}/i32\n    let t: (i32, ref/i32) = (1, y)\n    let j = if c => t else => (if d => (2, y) else => (3, y))\n    return j.1\n", "")]
    [InlineData("G2947", "nest-typed-i", "func f(c: bool, d: bool, n: i32, y: ref/i32, w: ref/i32) -> ref{y}/i32\n    let t: (i32, ref/i32) = (1, y)\n    let j = if c => t else => (if d => (2, y) else => (3, w))\n    return j.1\n", "UnprovenOriginRelation_Kd: return j.1")]
    [InlineData("guard", "nest-deep-v", "func f(c: bool, d: bool, n: i32, y: ref/i32, w: ref/i32) -> ref{y}/i32\n    let j = if c => (1, y) else => (if d => (2, y) else => (if n > 1 => (3, y) else => (2, y)))\n    return j.1\n", "")]
    [InlineData("guard", "nest-deep-i", "func f(c: bool, d: bool, n: i32, y: ref/i32, w: ref/i32) -> ref{y}/i32\n    let j = if c => (1, y) else => (if d => (2, y) else => (if n > 1 => (3, w) else => (2, y)))\n    return j.1\n", "UnprovenOriginRelation_Kd: return j.1")]
    [InlineData("guard", "await-tuple-v", "func f(c: bool, d: bool, y: ref/i32, w: ref/i32, p: (ref{y}/i32, i64)) -> ref{y}/i32\n    let j = if c => p else => (if d => (y, 1) else => (y, 2))\n    return j.0\n", "")]
    [InlineData("guard", "await-array-v", "func f(c: bool, d: bool, y: ref/i32, w: ref/i32, p: Array<(ref{y}/i32, i64)>) -> ref{y}/i32\n    let j = if c => p@move else => [(y, 1), (y, 2)]\n    return j[0].0\n", "")]
    [InlineData("guard", "await-dictionary-v", "func f(c: bool, d: bool, y: ref/i32, w: ref/i32, p: Dictionary<i32, (ref{y}/i32, i64)>) -> ref{y}/i32\n    let j = if c => p@move else => [1: (y, 1), 2: (y, 2)]\n    return j[1].0\n", "")]
    [InlineData("G2947", "await-tuple-i", "func f(c: bool, d: bool, y: ref/i32, w: ref/i32, p: (ref{y}/i32, i64)) -> ref{y}/i32\n    let j = if c => p else => (if d => (y, 1) else => (w, 2))\n    return j.0\n", "UnprovenOriginRelation_Kd: return j.0")]
    [InlineData("G2947", "await-array-i", "func f(c: bool, d: bool, y: ref/i32, w: ref/i32, p: Array<(ref{y}/i32, i64)>) -> ref{y}/i32\n    let j = if c => p@move else => [(y, 1), (w, 2)]\n    return j[0].0\n", "UnprovenOriginRelation_Kd: return j[0].0")]
    [InlineData("G2947", "await-dictionary-i", "func f(c: bool, d: bool, y: ref/i32, w: ref/i32, p: Dictionary<i32, (ref{y}/i32, i64)>) -> ref{y}/i32\n    let j = if c => p@move else => [1: (y, 1), 2: (w, 2)]\n    return j[1].0\n", "UnprovenOriginRelation_Kd: return j[1].0")]
    // SPEC 14.9.2 step 2, 15.6.1 (PLAN G2947; DECISIONS BU-156): a waiting Tuple beside a typed one that differs in Origins alone, returned at u: the join's
    // Origin is (u and v), so the return's `v outlives u` is unproven. The rows moved here from BU-156's located limit at the source, as it foretold.
    [InlineData("G2947", "o-mret-t", OriginResult + "    let t = (y, u)\n    let j = match c\n        true => t\n        false => (2, v)\n    return j\n", "UnprovenOriginRelation_Kd: return j")]
    [InlineData("G2947", "o-mret-tr", OriginResult + "    let t = (y, u)\n    let j = match c\n        true => (2, v)\n        false => t\n    return j\n", "UnprovenOriginRelation_Kd: return j")]
    [InlineData("G2947", "o-iret-t", OriginResult + "    let t = (y, u)\n    let j = if c => t else => (2, v)\n    return j\n", "UnprovenOriginRelation_Kd: return j")]
    // SPEC 14.9.2 steps 2 and 4, 13.6, 15.6.1 (R7-I2 d S5): a source that waited fails at itself by its own fit, as a typed one does: a Function Type whose
    // input Origin differs has no place candidate, so the late Tuple's contract is unproven at it, at any depth (late-o, late-r, late-arr: an internal
    // error before); its typed twin is the join's located limit.
    [InlineData("R7-I2 d S5", "late-o", LateSource + "(Option<(ref{p}/i32) -> i32>, i32), b: Option<(ref{q}/i32) -> i32>) -> i32\n    let r = if c => a@move else => (b@move, 1)\n    return 0\n", "UnprovenOriginContract_Kd: let r = if c => a@move else => (b@move, 1)")]
    [InlineData("R7-I2 d S5", "late-r", LateSource + "(Option<(ref{p}/i32) -> i32>, i32), b: Option<(ref{q}/i32) -> i32>) -> i32\n    let r = if c => (b@move, 1) else => a@move\n    return 0\n", "UnprovenOriginContract_Kd: let r = if c => (b@move, 1) else => a@move")]
    [InlineData("R7-I2 d S5", "late-arr", LateSource + "([1 of (ref{p}/i32) -> i32], i32), b: [1 of (ref{q}/i32) -> i32]) -> i32\n    let r = if c => a@move else => (b@move, 1)\n    return 0\n", "UnprovenOriginContract_Kd: let r = if c => a@move else => (b@move, 1)")]
    [InlineData("guard", "late-fun", LateSource + "((ref{p}/i32) -> i32, i32), b: (ref{q}/i32) -> i32) -> i32\n    let r = if c => a@move else => (b@move, 1)\n    return 0\n", "UnprovenOriginContract_Kd: let r = if c => a@move else => (b@move, 1)")]
    [InlineData("guard", "late-place", LateSource + "(Option<(ref{p}/i32) -> i32>, i32), b: Option<(ref{q}/i32) -> i32>) -> i32\n    let r = [a@move, (b@move, 1)]\n    return 0\n", "UnprovenOriginContract_Kd: let r = [a@move, (b@move, 1)]")]
    [InlineData("guard", "late-typed", LateSource + "(Option<(ref{p}/i32) -> i32>, i32), b: Option<(ref{q}/i32) -> i32>) -> i32\n    let t = (b@move, 1)\n    let r = if c => a@move else => t@move\n    return 0\n", "Unsupported_Kd: let r = if c => a@move else => t@move")]
    // SPEC 4.3.1 Places, 10.5.1, 10.8, 15.3.6, 15.6.1 (PLAN G1421): in a call's or a construction's evidence, parts whose Origins differ at a contravariant
    // position meet at a variable of the call's own solve, which every part bounds: the candidate is applicable by structure, and each unproven relation is
    // its part's record after the selection. -ip lacks `x outlives p`, -iq `x outlives q`; cp-mix-i lacks the slot's other binding's.
    [InlineData("G1421", "cp-arg-v", CallPlaces + "    x outlives p\n    x outlives q\n    return tellAll(listOf([a@move, b@move]), x)\n", "")]
    [InlineData("G1421", "cp-arg-ip", CallPlaces + "    x outlives q\n    return tellAll(listOf([a@move, b@move]), x)\n", "UnprovenOriginRelation_Kd: return tellAll(listOf([a@move, b@move]), x)")]
    [InlineData("G1421", "cp-arg-iq", CallPlaces + "    x outlives p\n    return tellAll(listOf([a@move, b@move]), x)\n", "UnprovenOriginRelation_Kd: return tellAll(listOf([a@move, b@move]), x)")]
    [InlineData("G1421", "cp-if-v", CallPlaces + "    x outlives p\n    x outlives q\n    return tellAll(listOf(if c => [a@move] else => [b@move]), x)\n", "")]
    [InlineData("G1421", "cp-if-ip", CallPlaces + "    x outlives q\n    return tellAll(listOf(if c => [a@move] else => [b@move]), x)\n", "UnprovenOriginRelation_Kd: return tellAll(listOf(if c => [a@move] else => [b@move]), x)")]
    [InlineData("G1421", "cp-if-iq", CallPlaces + "    x outlives p\n    return tellAll(listOf(if c => [a@move] else => [b@move]), x)\n", "UnprovenOriginRelation_Kd: return tellAll(listOf(if c => [a@move] else => [b@move]), x)")]
    [InlineData("G1421", "cp-let-v", CallPlaces + "    x outlives p\n    x outlives q\n    let r = two([a@move], [b@move])\n    return tellAll(r@move, x)\n", "")]
    [InlineData("G1421", "cp-let-ip", CallPlaces + "    x outlives q\n    let r = two([a@move], [b@move])\n    return tellAll(r@move, x)\n", "UnprovenOriginRelation_Kd: let r = two([a@move], [b@move])")]
    [InlineData("G1421", "cp-let-iq", CallPlaces + "    x outlives p\n    let r = two([a@move], [b@move])\n    return tellAll(r@move, x)\n", "UnprovenOriginRelation_Kd: let r = two([a@move], [b@move])")]
    [InlineData("G1421", "cp-case-v", CallPlaces + "    x outlives p\n    x outlives q\n    let r = Option.Some([a@move, b@move])\n    return tellCase(r@move, x)\n", "")]
    [InlineData("G1421", "cp-case-ip", CallPlaces + "    x outlives q\n    let r = Option.Some([a@move, b@move])\n    return tellCase(r@move, x)\n", "UnprovenOriginRelation_Kd: let r = Option.Some([a@move, b@move])")]
    [InlineData("G1421", "cp-case-iq", CallPlaces + "    x outlives p\n    let r = Option.Some([a@move, b@move])\n    return tellCase(r@move, x)\n", "UnprovenOriginRelation_Kd: let r = Option.Some([a@move, b@move])")]
    [InlineData("G1421", "cp-mix-v", CallPlaces + "    x outlives p\n    x outlives q\n    x outlives u\n    return tellAll(mix(d@move, [a@move, b@move]), x)\n", "")]
    [InlineData("G1421", "cp-mix-i", CallPlaces + "    x outlives p\n    x outlives q\n    return tellAll(mix(d@move, [a@move, b@move]), x)\n", "UnprovenOriginRelation_Kd: return tellAll(mix(d@move, [a@move, b@move]), x)")]
    [InlineData("G1421", "cp-ovl-v", CallPlaces + "    x outlives p\n    x outlives q\n    return tellAll(over([a@move, b@move]), x)\n", "")]
    [InlineData("G1421", "cp-ovl-i", CallPlaces + "    x outlives p\n    return tellAll(over([a@move, b@move]), x)\n", "UnprovenOriginRelation_Kd: return tellAll(over([a@move, b@move]), x)")]
    public void ACommonTypeFormationHasItsVerdict(string unit, string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines($"{form} [{unit}]", program + "()", records);

    // SPEC 14.9.2 steps 2-3, 4.3.1 Places, 15.3.6 (PLAN G2947): a source that waits beside a typed one, in a join or at an array or Dictionary literal's
    // place, has a Type of its own, whose Origins are bounded by what it is made of, as its typed spelling has, so the place's Type is the meet of both.
    // Read while both live, it is accepted (before: refused at the source, whose `w` had to outlive y); returned at y, it needs `w outlives y`, recorded
    // at the return; and a write of what the waiting source borrows conflicts while d is used later, with no Origin record beside it.
    [Theory]
    [InlineData("if", "let d = if c => p else => .Some(«w»)", "d")]
    [InlineData("if-first", "let d = if c => .Some(«w») else => p", "d")]
    [InlineData("match", "let d = match c\n    true => p\n    false => .Some(«w»)", "d")]
    [InlineData("do", "let d = label b: do\n    if c\n        exit to b p\n    exit to b .Some(«w»)", "d")]
    [InlineData("function", "let g = func [p, «w»] (q: bool)\n    if q => return p\n    return .Some(«w»)\nlet d = g(c)", "d")]
    [InlineData("tuple", "let d = if c => (p, 1) else => (.Some(«w»), 2)", "d.0")]
    [InlineData("nested", "let d = if c => p else => (if c2 => .Some(«w») else => .None)", "d")]
    [InlineData("two", "let d = if c => p else if c2 => .Some(«w») else => .Some(y)", "d")]
    [InlineData("array", "let d = [p, if c => .Some(«w») else => .None]", "d[1]")]
    [InlineData("array-call", "let d = [p, wrap(.Some(«w»))]", "d[1]")]
    [InlineData("dictionary", "let d = [1: p, 2: if c => .Some(«w») else => .None]", "d[2]")]
    public void AWaitingSourceTakesPartInItsPlacesType(string form, string join, string read)
    {
        const string Local = "var z: i32 = 7\nlet v = z@ref\n";
        Check("read-v", "i32", string.Empty, "w", $"return use({read})", string.Empty);
        Check("return-v", "Option<ref{y}/i32>", "w outlives y\n", "w", $"return {read}", string.Empty);
        Check("return-i", "Option<ref{y}/i32>", string.Empty, "w", $"return {read}", $"UnprovenOriginRelation_Kd: return {read}");
        Check("write-v", "i32", Local, "v", $"let r = use({read})\nz = 8\nreturn r + z", string.Empty);
        Check("write-i", "i32", Local, "v", $"z = 8\nreturn use({read})", "ComparisonLoanConflict_Kd: z = 8");

        void Check(string use, string result, string before, string waiting, string after, string records)
        {
            var body = $"{before}{join.Replace("«w»", waiting, StringComparison.Ordinal)}\n{after}".Replace("\n", "\n    ", StringComparison.Ordinal);
            CompilationTestHelper.AssertRecordsAtLines($"{form}, {use}", $"{WaitedSource}{result}\n    {body}\n()", records);
        }
    }

    // SPEC 10.5.1, 14.9.2 step 2, 10.2, 10.2.2 item 1 (PLAN G3387, DECISIONS R7-M720): references of different depth over one read Type at one
    // place of an argument meet at that Type, so a `ref/T` there binds T = i32 and each is one shared reference at `ref/i32`, whatever forms
    // the place and whichever part is deeper. The borrow has every part's Origin: returned with a local's, it is refused, as a write is
    // that conflicts with it. References over two read Types do not meet.
    [Theory]
    [InlineData("if", "taken(if c => (n, 1) else => («w», 2))")]
    [InlineData("if-first", "taken(if c => («w», 1) else => (n, 2))")]
    [InlineData("if-deep", "taken(if c => (nn, 1) else => («w»@ref, 2))")]
    [InlineData("if-three", "taken(if c => (n, 1) else if d => («w», 2) else => (nn@ref, 3))")]
    [InlineData("match", "taken(match c\n    true => (n, 1)\n    false => («w», 2)\n)")]
    [InlineData("do", "taken(do => if c => (n, 1) else => («w», 2))")]
    [InlineData("loop", "taken(loop => exit if c => (n, 1) else => («w», 2))")]
    [InlineData("tuple", "nested((if c => (n, 1) else => («w», 2), 3))")]
    [InlineData("array", "list([n, «w»])")]
    [InlineData("array-first", "list([«w», n])")]
    [InlineData("fixed", "two([n, «w»])")]
    [InlineData("fixed-if", "two(if c => [n, n] else => [«w», «w»])")]
    [InlineData("fill-if", "two(if c => [2 of n] else => [2 of «w»])")]
    [InlineData("method", "taker.take(if c => (n, 1) else => («w», 2))")]
    [InlineData("overload", "either(if c => (n, 1) else => («w», 2))")]
    public void ReferencesOfDifferentDepthMeetAtTheirReadType(string form, string call)
    {
        const string Header = """
            func taken<T>(p: (ref{origin a}/T, i32)) -> ref{a}/T => p.0
            func nested<T>(p: ((ref{origin a}/T, i32), i32)) -> ref{a}/T => p.0.0
            func list<T>(p: Array<ref{origin a}/T>) -> ref{a}/T => p[0]
            func two<T>(p: [2 of ref{origin a}/T]) -> ref{a}/T => p[0]
            func either<T>(p: (ref{origin a}/T, bool)) -> bool => true
            func either<T>(p: (ref{origin a}/T, i32)) -> ref{a}/T => p.0
            struct Taker
                public init() => ()
                public func take<T>(self: ref/Self, p: (ref{origin a}/T, i32)) -> ref{a}/T => p.0
            func f(c: bool, d: bool, n: ref{origin a}/i32, m: ref{a}/i32, k: ref/i64) ->
            """;
        const string Locals = "let taker = Taker.init()\nvar x: i32 = 5\nlet y = x@ref\nlet yy = y@ref\nlet nn = m@ref\nlet kk = k@ref\n";
        Check("read-v", "i32", "yy", "let r = {0}\nreturn r@follow", string.Empty);
        Check("read-i", "i32", "kk", "let r = {0}\nreturn 0", "NoApplicableOverload_Kd: let r = {0}");
        Check("return-v", "ref{a}/i32", "nn", "return {0}", string.Empty);
        Check("return-i", "ref{a}/i32", "yy", "return {0}", "UnsatisfiedOriginRelation_Kd: return {0}");
        Check("write-v", "i32", "yy", "let r = {0}\nlet e = r@follow\nx = 8\nreturn e", string.Empty);
        Check("write-i", "i32", "yy", "let r = {0}\nx = 8\nreturn r@follow", "ComparisonLoanConflict_Kd: x = 8");

        void Check(string use, string result, string part, string body, string records)
        {
            var at = call.Replace("«w»", part, StringComparison.Ordinal);
            var program = (Locals + body.Replace("{0}", at, StringComparison.Ordinal)).Replace("\n", "\n    ", StringComparison.Ordinal);
            CompilationTestHelper.AssertRecordsAtLines($"{form}, {use}", $"{Header} {result}\n    {program}\n()", records.Replace("{0}", at.Split('\n')[0], StringComparison.Ordinal));
        }
    }

    // SPEC 10.8, 4.3.1, 10.2.2 (PLAN G3387): the meet beside the call's other evidence and beside what is no reference. A literal and an
    // owner Place at the place are borrowed at the read Type; a second argument of the slot has to give the same T; a `ref/(ref/T)` takes
    // no T from a read Type; a struct that is Copy is no read Type (SPEC 3.5.3), so references of different depth to it do not meet.
    [Theory]
    [InlineData("literal", "list([n, nn, 1])", true)]
    [InlineData("literal-i", "list([n, nn, true])", false)]
    [InlineData("one-owner", "list([x, 1])", true)] // one part of a Type of its own beside literals: they meet at its read Type (10.5.1 paragraph 2, 4.3.1)
    [InlineData("one-reference", "list([1, n, 2])", true)]
    [InlineData("one-deeper", "list([nn, 1])", true)]
    [InlineData("one-i", "list([n, true])", false)]
    [InlineData("owner", "list([x, nn])", true)]
    [InlineData("second", "beside(if c => (n, 1) else => (nn, 2), n)", true)]
    [InlineData("second-i", "beside(if c => (n, 1) else => (nn, 2), nn)", false)]
    [InlineData("same", "place(if c => (n, x) else => (nn, x))", true)]
    [InlineData("same-i", "place(if c => (n, k) else => (nn, k))", false)]
    [InlineData("layers", "layers(if c => (nn, 1) else => (nn, 2))", true)]
    [InlineData("layers-i", "layers(if c => (nn, 1) else => (nn@ref, 2))", false)]
    [InlineData("struct", "taken(if c => (s, 1) else => (s, 2))", true)]
    [InlineData("struct-i", "taken(if c => (s, 1) else => (ss, 2))", false)]
    [InlineData("mixed", "listed([nn, up], x)", true)] // up is a `uniq/(ref/i32)`: a list's places meet at i32 too, as `let b = [nn, up]` does (14.9.2 step 2)
    [InlineData("mixed-i", "listed([nn, up], n)", false)]
    [InlineData("ranked", "ranked([n, nn])", true)] // 10.4 step 1: n is Exact at `ref/T`, Read at the first overload's `T`
    public void TheMeetOfReferencesStandsBesideTheOtherEvidence(string form, string call, bool valid)
    {
        const string Header = """
            struct Cell
                Self is Copy
                let v: i32
                public init(v: i32) => self.v = v
            func taken<T>(p: (ref{origin a}/T, i32)) -> i32 => p.1
            func list<T>(p: Array<ref{origin a}/T>) -> i32 => 0
            func listed<T>(p: Array<ref{origin a}/T>, q: T) -> i32 => 0
            func ranked<T>(p: Array<T>) -> i64 => 0
            func ranked<T>(p: Array<ref{origin a}/T>) -> i32 => 0
            func beside<T>(p: (ref{origin a}/T, i32), q: ref/T) -> i32 => p.1
            func place<T>(p: (ref{origin a}/T, T)) -> i32 => 0
            func layers<T>(p: (ref{origin b}/ref{origin a}/T, i32)) -> i32 => p.1
            func f(c: bool, n: ref/i32, m: ref/i32, k: ref/i64, s: ref/Cell) -> i32
                let x: i32 = 5
                let nn = m@ref
                let ss = s@ref
                var u = m
                let up = u@uniq

            """;
        CompilationTestHelper.AssertRecordsAtLines(form, $"{Header}    return {call}\n()", valid ? string.Empty : $"NoApplicableOverload_Kd: return {call}");
    }

    // SPEC 7.4.4, 10.5.1 (PLAN G2353, DeferNestedCall of R7-M221): a nested call to a correlated group (`ow`, `Two.init`) whose argument
    // is a Case has one evidence for its contract, its expected result, so at a classified position with no expectation it is not
    // independently typable: it waits for its call, which resolves it at its expected Type, where the contract holds. In a Case payload
    // (dev-some) the probe's record stayed on the call that the payload then resolved: no record, and InternalInvariant_Kd at generation;
    // a direct or Tuple-literal argument (call.*, call-tuple.*) was refused with UnprovenAcquisitionCorrelation_Kd. Each valid row
    // generates (`w` is reached); each invalid twin writes `m` while `r`'s Loan of it is live: the Loan conflict at the write.
    [Theory]
    [InlineData("G2353", "dev-some-v", ContractWaits + "    let r: Option<Option<Option<ref/i32>>> = tk(.Some(ow(.Some(m@ref))))\n    return peek(r@ref)\n", "")]
    [InlineData("G2353", "dev-some", ContractWaits + "    let r: Option<Option<Option<ref/i32>>> = tk(.Some(ow(.Some(m@ref))))\n    m = 5\n    return peek(r@ref)\n", "ComparisonLoanConflict_Kd: m = 5")]
    [InlineData("G2353", "call.ow.case-v", ContractWaits + "    let r: Option<Option<ref/i32>> = idt(ow(.Some(m@ref)))\n    return peek(r@ref)\n", "")]
    [InlineData("G2353", "call.ow.case-i", ContractWaits + "    let r: Option<Option<ref/i32>> = idt(ow(.Some(m@ref)))\n    m = 5\n    return peek(r@ref)\n", "ComparisonLoanConflict_Kd: m = 5")]
    [InlineData("G2353", "call.two.case-v", ContractWaits + "    let r: Two<Option<ref/i32>> = idt(Two.init(.Some(m@ref)))\n    return peek(r@ref)\n", "")]
    [InlineData("G2353", "call.two.case-i", ContractWaits + "    let r: Two<Option<ref/i32>> = idt(Two.init(.Some(m@ref)))\n    m = 5\n    return peek(r@ref)\n", "ComparisonLoanConflict_Kd: m = 5")]
    [InlineData("G2353", "call-tuple.ow.case-v", ContractWaits + "    let r: (Option<Option<ref/i32>>, i32) = idt((ow(.Some(m@ref)), 1))\n    return peek(r@ref)\n", "")]
    [InlineData("G2353", "call-tuple.ow.case-i", ContractWaits + "    let r: (Option<Option<ref/i32>>, i32) = idt((ow(.Some(m@ref)), 1))\n    m = 5\n    return peek(r@ref)\n", "ComparisonLoanConflict_Kd: m = 5")]
    [InlineData("G2353", "call-tuple.two.case-v", ContractWaits + "    let r: (Two<Option<ref/i32>>, i32) = idt((Two.init(.Some(m@ref)), 1))\n    return peek(r@ref)\n", "")]
    [InlineData("G2353", "call-tuple.two.case-i", ContractWaits + "    let r: (Two<Option<ref/i32>>, i32) = idt((Two.init(.Some(m@ref)), 1))\n    m = 5\n    return peek(r@ref)\n", "ComparisonLoanConflict_Kd: m = 5")]
    public void ACallContractProvenByItsExpectedResultWaitsForItsCall(string unit, string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines($"{form} [{unit}]", program + "()", records);

    // SPEC 7.4.4, 10.5.1, 23.1.2 (PLAN G2353): a contract that no expected result can establish, `w3`'s (its result holds no T) or
    // `ad`'s (ad#2's `b` is an extra evidence source for T beside an `a` that waits, so the correlation fails), makes the call no expected-Type check: it records at
    // once, also at a classified position, so its record stands where its outer call fails or rests on it (`nope` unresolved, idt's X
    // unbound, `ch2` and `bad` resting on their failed part, `chs` ambiguous). A deferral there would never be judged: nothing completes
    // a waiting call of a failed outer call. With three candidates (g3, h3 in both declaration orders) the pair whose result holds no T
    // decides, whichever pair is judged first. `...` leaves the outer call's record open where it reads the failed part.
    [Theory]
    [InlineData("G2353", "d-nope-w3", ContractRecords + "    let r = nope(w3(.Some(5)))\n    return 0\n", "UnresolvedBinding_Kd: let r = nope(w3(.Some(5))) | UnprovenAcquisitionCorrelation_Kd: let r = nope(w3(.Some(5)))")]
    [InlineData("G2353", "d-noexp-w3", ContractRecords + "    let r = idt(.Some(w3(.Some(5))))\n    return 0\n", "UnboundTypeArgument_Kd: let r = idt(.Some(w3(.Some(5)))) | UnprovenAcquisitionCorrelation_Kd: let r = idt(.Some(w3(.Some(5))))")]
    [InlineData("G2353", "a-ch2", ContractRecords + "    let k = ch2(w3(.Some(5)), 4)\n    return k\n", "UnprovenAcquisitionCorrelation_Kd: let k = ch2(w3(.Some(5)), 4) | ...")]
    [InlineData("G2353", "a-chs", ContractRecords + "    let k = chs(.Some(w3(.Some(5))))\n    return k\n", "UnprovenAcquisitionCorrelation_Kd: let k = chs(.Some(w3(.Some(5)))) | ...")]
    [InlineData("G2353", "d-nope-ad", ContractRecords + "    let r = nope(ad(idt(5), mo))\n    return 0\n", "UnresolvedBinding_Kd: let r = nope(ad(idt(5), mo)) | UnprovenAcquisitionCorrelation_Kd: let r = nope(ad(idt(5), mo))")]
    [InlineData("G2353", "d-noexp-ad", ContractRecords + "    let r = idt(.Some(ad(idt(5), mo)))\n    return 0\n", "UnboundTypeArgument_Kd: let r = idt(.Some(ad(idt(5), mo))) | UnprovenAcquisitionCorrelation_Kd: let r = idt(.Some(ad(idt(5), mo)))")]
    [InlineData("G2353", "d-bad-ad", ContractRecords + "    let k = bad(ad(idt(5), mo), \"s\")\n    return k\n", "UnprovenAcquisitionCorrelation_Kd: let k = bad(ad(idt(5), mo), \"s\") | ...")]
    [InlineData("G2353", "t-h3-nope", ContractRecords + "    let r = nope(h3(.Some(5)))\n    return 0\n", "UnresolvedBinding_Kd: let r = nope(h3(.Some(5))) | UnprovenAcquisitionCorrelation_Kd: let r = nope(h3(.Some(5)))")]
    [InlineData("G2353", "t-h3-noexp", ContractRecords + "    let r = idt(.Some(h3(.Some(5))))\n    return 0\n", "UnboundTypeArgument_Kd: let r = idt(.Some(h3(.Some(5)))) | UnprovenAcquisitionCorrelation_Kd: let r = idt(.Some(h3(.Some(5))))")]
    [InlineData("G2353", "t-g3-nope", ContractRecords + "    let r = nope(g3(.Some(5)))\n    return 0\n", "UnresolvedBinding_Kd: let r = nope(g3(.Some(5))) | UnprovenAcquisitionCorrelation_Kd: let r = nope(g3(.Some(5)))")]
    [InlineData("G2353", "t-g3-noexp", ContractRecords + "    let r = idt(.Some(g3(.Some(5))))\n    return 0\n", "UnboundTypeArgument_Kd: let r = idt(.Some(g3(.Some(5)))) | UnprovenAcquisitionCorrelation_Kd: let r = idt(.Some(g3(.Some(5))))")]
    public void ACallContractNoExpectedResultCanProveRecordsAtOnce(string unit, string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines($"{form} [{unit}]", program + "()", records);

    // SPEC 10.5.1, 10.8 Solving, 4.3.1 Places (PLAN G924 AF-2, WholeEvidence; the owner's O-316 (a), O-341 (a), O-346 (a); F's rulings
    // 21-27): every whole a bare slot takes, from every argument, meets once with the slot's other evidence, order-free (both orders of
    // each pair): an exact part, a fill or a fixed-array Place fixes its place, and a part's Type at a place stands at each place below it
    // (c06-q09, q07, q01, push), a literal or another whole's exact part fills a hole (w2-w5, e1, t-hole*), a join's sources are its
    // wholes (j1-j11, w14), a whole holding Never gives nothing (t-nev*), and 7.4.4 reads list wholes through their parts (p1, p2, p8, W6).
    // The I rows disagree at a place (10.8: a binding pushed from above meets the place's step-2 Type without adaptation, `ref/i32`
    // against `i32`: r01, r07, m5, t-tupm5, t-ik), in a length a fill fixes (j7, t-nest3, t-3i, t-len3), or leave a hole no own Type
    // fills (u4m, t-emp2, t-fn1) or Never (t-nev1); m5 and t-tupm5 were accepted before (Q17 class 1, closed here). The parts at one place
    // meet by 14.9.2 step 2 with or without a literal (the owner's O-352 (a)): t-m5-3/-r and j6/j6r are accepted. The pick rows: the whole binds T, so the non-generic candidate is preferred
    // (10.4 step 3; ruling 26).
    [Theory]
    [InlineData("G924", "c06", Wholes + "    let r = put([[y, y], f], [[y, y]])\n    return 0\n", "")]
    [InlineData("G924", "c06r", Wholes + "    let r = put([[y, y]], [[y, y], f])\n    return 0\n", "")]
    [InlineData("G924", "c07", Wholes + "    let r = put([f, [y, y]], [[y, y]])\n    return 0\n", "")]
    [InlineData("G924", "c07r", Wholes + "    let r = put([[y, y]], [f, [y, y]])\n    return 0\n", "")]
    [InlineData("G924", "c01", Wholes + "    let r = put([[y, y], [y, y]], [[2 of y], [y, y]])\n    return 0\n", "")]
    [InlineData("G924", "c01r", Wholes + "    let r = put([[2 of y], [y, y]], [[y, y], [y, y]])\n    return 0\n", "")]
    [InlineData("G924", "q09", Wholes + "    let r = put([([y, y], n32), (f, n32)], [([y, y], n32)])\n    return 0\n", "")]
    [InlineData("G924", "q09r", Wholes + "    let r = put([([y, y], n32)], [([y, y], n32), (f, n32)])\n    return 0\n", "")]
    [InlineData("G924", "r01v", Wholes + "    let r = put([[y@ref, 1], f], [f])\n    return 0\n", "")]
    [InlineData("G924", "r01vr", Wholes + "    let r = put([f], [[y@ref, 1], f])\n    return 0\n", "")]
    [InlineData("G924", "q07", Wholes + "    let r = put([[y, y], f], [f])\n    return 0\n", "")]
    [InlineData("G924", "q07r", Wholes + "    let r = put([f], [[y, y], f])\n    return 0\n", "")]
    [InlineData("G924", "q01", Wholes + "    let r = id([[y, y], f])\n    return 0\n", "")]
    [InlineData("G924", "w1", Wholes + "    let r = id([y])\n    return 0\n", "")]
    [InlineData("G924", "w2", Wholes + "    let r = id([1, 2])\n    return 0\n", "")]
    [InlineData("G924", "w3", Wholes + "    let r = put([k, 1], [k])\n    return 0\n", "")]
    [InlineData("G924", "w3r", Wholes + "    let r = put([k], [k, 1])\n    return 0\n", "")]
    [InlineData("G924", "w4", Wholes + "    let r = put([y], [y, y])\n    return 0\n", "")]
    [InlineData("G924", "w5", Wholes + "    let r = put([1], [y])\n    return 0\n", "")]
    [InlineData("G924", "w5r", Wholes + "    let r = put([y], [1])\n    return 0\n", "")]
    [InlineData("G924", "n22v", Wholes + "    let r = id([k, 1])\n    return 0\n", "")]
    [InlineData("G924", "j1", Wholes + "    let r = put(f, if c => [y, y] else => [y, y])\n    return 0\n", "")]
    [InlineData("G924", "j1r", Wholes + "    let r = put(if c => [y, y] else => [y, y], f)\n    return 0\n", "")]
    [InlineData("G924", "j5", Wholes + "    let r = put([2 of y], if c => [y, y] else => [y, y])\n    return 0\n", "")]
    [InlineData("G924", "j5r", Wholes + "    let r = put(if c => [y, y] else => [y, y], [2 of y])\n    return 0\n", "")]
    [InlineData("G924", "j8", Wholes + "    let r = put(f, if c => [y, y] else => stop())\n    return 0\n", "")]
    [InlineData("G924", "j8r", Wholes + "    let r = put(if c => [y, y] else => stop(), f)\n    return 0\n", "")]
    [InlineData("G924", "j11", Wholes + "    let r = put(f, if c => [y, y] else => f)\n    return 0\n", "")]
    [InlineData("G924", "w14", Wholes + "    let r = id(if c => [2 of y] else => [y, y])\n    return 0\n", "")]
    [InlineData("G924", "e1", Wholes + "    let r = put([], [y])\n    return 0\n", "")]
    [InlineData("G924", "e1r", Wholes + "    let r = put([y], [])\n    return 0\n", "")]
    [InlineData("G924", "t-emp3", Wholes + "    let r = id([[], [y]])\n    return 0\n", "")]
    [InlineData("G924", "t-hole1", Wholes + "    let r = put([(1, y)], [(k, y)])\n    return 0\n", "")]
    [InlineData("G924", "t-hole2", Wholes + "    let r = put([(1, y)], [(1, y)])\n    return 0\n", "")]
    [InlineData("G924", "t-hole3", Wholes + "    let r = put([(1, y)], [(k, 2)])\n    return 0\n", "")]
    [InlineData("G924", "t-len", Wholes + "    let r = put([y, y], [y, y, y])\n    return 0\n", "")]
    [InlineData("G924", "t-ord1", Wholes + "    let r = id([[y, 1], [2]])\n    return 0\n", "")]
    [InlineData("G924", "t-ord1r", Wholes + "    let r = id([[2], [y, 1]])\n    return 0\n", "")]
    [InlineData("G924", "t-nest1", Wholes + "    let r = id([[y], [y, y]])\n    return 0\n", "")]
    [InlineData("G924", "t-nest2", Wholes + "    let r = id([[y, y], [2 of y]])\n    return 0\n", "")]
    [InlineData("G924", "t-nest2r", Wholes + "    let r = id([[2 of y], [y, y]])\n    return 0\n", "")]
    [InlineData("G924", "t-fixedp", Wholes + "    let r = id([f, a2])\n    return 0\n", "")]
    [InlineData("G924", "t-tup", Wholes + "    let r = id((y, [y]))\n    return 0\n", "")]
    [InlineData("G924", "t-o01", Wholes + "    let r = put([y, y], [2 of y])\n    return 0\n", "")]
    [InlineData("G924", "t-o01r", Wholes + "    let r = put([2 of y], [y, y])\n    return 0\n", "")]
    [InlineData("G924", "push", Wholes + "    let r = put([1, 2], wide@move)\n    return 0\n", "")] // `wide` is an owned Array, so the by-value argument is written as a move (TransferRequired_Kd otherwise).
    [InlineData("G924", "p1", Wholes + "    let r = fr([y, y], 0)\n    return 0\n", "")]
    [InlineData("guard", "p2", Wholes + "    let r = fr([1, 2], 0)\n    return 0\n", "")] // V by W6.
    [InlineData("G924", "p8", Wholes + "    let r = fr([y, 1], 0)\n    return 0\n", "")]
    [InlineData("G924", "r01", Wholes + "    let r = put([[y@ref, y@ref], f], [f])\n    return 0\n", "NoApplicableOverload_Kd: let r = put([[y@ref, y@ref], f], [f]) | ...")]
    [InlineData("G924", "r01r", Wholes + "    let r = put([f], [[y@ref, y@ref], f])\n    return 0\n", "NoApplicableOverload_Kd: let r = put([f], [[y@ref, y@ref], f]) | ...")]
    [InlineData("G924", "r07", Wholes + "    let r = put([([y@ref, y@ref], n32), (f, n32)], [(f, n32)])\n    return 0\n", "NoApplicableOverload_Kd: let r = put([([y@ref, y@ref], n32), (f, n32)], [(f, n32)]) | ...")]
    [InlineData("G924", "r07r", Wholes + "    let r = put([(f, n32)], [([y@ref, y@ref], n32), (f, n32)])\n    return 0\n", "NoApplicableOverload_Kd: let r = put([(f, n32)], [([y@ref, y@ref], n32), (f, n32)]) | ...")]
    [InlineData("G924", "m5", Wholes + "    let r = put(f, [y@ref, y@ref])\n    return 0\n", "NoApplicableOverload_Kd: let r = put(f, [y@ref, y@ref]) | ...")]
    [InlineData("G924", "m5r", Wholes + "    let r = put([y@ref, y@ref], f)\n    return 0\n", "NoApplicableOverload_Kd: let r = put([y@ref, y@ref], f) | ...")]
    [InlineData("G924", "t-tupm5", Wholes + "    let r = put((f, y), ([y@ref, y@ref], y))\n    return 0\n", "NoApplicableOverload_Kd: let r = put((f, y), ([y@ref, y@ref], y)) | ...")]
    [InlineData("G924", "t-tupm5r", Wholes + "    let r = put(([y@ref, y@ref], y), (f, y))\n    return 0\n", "NoApplicableOverload_Kd: let r = put(([y@ref, y@ref], y), (f, y)) | ...")]
    [InlineData("G924", "t-m5-3", Wholes + "    let r = put3(f, [y, y], [y@ref, y@ref])\n    return 0\n", "")] // SPEC 14.9.2 step 2 at every place, the owner's O-352 (a): accepted.
    [InlineData("G924", "t-m5-3r", Wholes + "    let r = put3([y@ref, y@ref], [y, y], f)\n    return 0\n", "")] // SPEC 14.9.2 step 2 at every place, the owner's O-352 (a): accepted.
    [InlineData("G924", "j6", Wholes + "    let r = put(f, if c => [y@ref, y@ref] else => [y, y])\n    return 0\n", "")] // SPEC 14.9.2 step 2 at every place, the owner's O-352 (a): accepted.
    [InlineData("G924", "j6r", Wholes + "    let r = put(if c => [y@ref, y@ref] else => [y, y], f)\n    return 0\n", "")] // SPEC 14.9.2 step 2 at every place, the owner's O-352 (a): accepted.
    [InlineData("G924", "j7", Wholes + "    let r = id(if c => [2 of y] else => [y, y, y])\n    return 0\n", "NoApplicableOverload_Kd: let r = id(if c => [2 of y] else => [y, y, y]) | ...")]
    [InlineData("G924", "t-ik", Wholes + "    let r = put([y], [k])\n    return 0\n", "NoApplicableOverload_Kd: let r = put([y], [k]) | ...")]
    [InlineData("G924", "t-ikr", Wholes + "    let r = put([k], [y])\n    return 0\n", "NoApplicableOverload_Kd: let r = put([k], [y]) | ...")]
    [InlineData("G924", "t-nest3", Wholes + "    let r = id([[y], [2 of y]])\n    return 0\n", "NoApplicableOverload_Kd: let r = id([[y], [2 of y]]) | ...")]
    [InlineData("G924", "t-3i", Wholes + "    let r = put3([y], [y, y], [2 of y])\n    return 0\n", "NoApplicableOverload_Kd: let r = put3([y], [y, y], [2 of y]) | ...")]
    [InlineData("G924", "t-len3", Wholes + "    let r = put([y, y], [3 of y])\n    return 0\n", "NoApplicableOverload_Kd: let r = put([y, y], [3 of y]) | ...")]
    [InlineData("G924", "u4m", Wholes + "    let r = id([])\n    return 0\n", "UnboundTypeArgument_Kd: let r = id([]) | ...")]
    [InlineData("G924", "t-emp2", Wholes + "    let r = put([], [])\n    return 0\n", "UnboundTypeArgument_Kd: let r = put([], []) | ...")]
    [InlineData("G924", "t-nev1", Wholes + "    let r = id([y, stop()])\n    return 0\n", "UnboundTypeArgument_Kd: let r = id([y, stop()]) | ...")]
    [InlineData("G924", "t-fn1", Wholes + "    let r = id([func [] (v: i64) -> i64 => v])\n    return 0\n", "UnboundTypeArgument_Kd: let r = id([func [] (v: i64) -> i64 => v]) | ...")]
    [InlineData("G924", "pick-a", PickArrayFirst + "    let r = pick([y, 1])\n    return r\n", "")]
    [InlineData("G924", "pick-g", PickGenericFirst + "    let r = pick([y, 1])\n    return r\n", "")]

    // SPEC 4.3.1 Places (PLAN G378): a standing fixed array makes a list literal a fixed array of its length (bullet 2: r1-n). A standing or
    // typed `ref/U` meets a literal whole without adaptation (bullet 1, 10.8, 10.5.1's `let` equivalence; R7-I2 d2 U1), so the candidate is
    // inapplicable (b3-h2s, b1-r, b1-rr, b1-n, b1-o, u1-cn, r1-m) and a Case construction's Type mismatches (u1-case). 10.2 row 2 borrows a
    // literal's temporary at an expected `ref/T` (b3-rt). A slot the expected result filled takes no whole, also from an input that waited
    // on its binder: its parts take their expected Type and are checked at step 5, never met (10.1 step 4, 10.5.1, 10.8: u1-b1x-da,
    // u1-b1vx-da, u1-b1vxi-da; u1-b1, u1-b1l, u1-b1o and u1-b1v do not wait). b3-arc's whole is refused where its fit was.
    [InlineData("guard", "r1-n", Placed + "    return put(ft, ([y, y], 1))\n", "")]
    [InlineData("I2", "b3-h2s", Placed + "    return put(r, (y, 1))\n", "NoApplicableOverload_Kd: return put(r, (y, 1))")]
    [InlineData("I2", "b1-r", Placed + "    return put(r, (1, 2))\n", "NoApplicableOverload_Kd: return put(r, (1, 2))")]
    [InlineData("I2", "b1-rr", Placed + "    return put((1, 2), r)\n", "NoApplicableOverload_Kd: return put((1, 2), r)")]
    [InlineData("I2", "b1-n", Placed + "    return put(t, ((1, 2), 3))\n", "NoApplicableOverload_Kd: return put(t, ((1, 2), 3))")]
    [InlineData("I2", "b1-o", Placed + "    var q: i32 = 1\n    return put(ro, (q@ref, 2))\n", "NoApplicableOverload_Kd: return put(ro, (q@ref, 2))")]
    [InlineData("I2", "u1-cn", Placed + "    return put((r, y), ((y, 1), y))\n", "NoApplicableOverload_Kd: return put((r, y), ((y, 1), y))")]
    [InlineData("I2", "r1-m", Placed + "    return put(fr, [y, y])\n", "NoApplicableOverload_Kd: return put(fr, [y, y])")]
    [InlineData("I2", "u1-case", "enum P<T>\n    Two(T, T)\nfunc k(r: ref/(i32, i32)) -> i32\n    let p = P.Two(r, (1, 2))\n    return 0\n", "TypeMismatch_Kd: let p = P.Two(r, (1, 2))")]
    [InlineData("I2", "u1-b1vx-da", "func f<s/U, T>(x: (s{origin a}/i64, T)) -> (s/U, T)\n    s is owner or ref\n    return $abort(\"f\")\nfunc k(z: ref/i32) -> i32\n    let p: (i64, (i32, i32)) = f((1, (z, 3)))\n    return 0\n", "")]
    [InlineData("guard", "u1-b1x-da", "func f<s/U, T>(x: (s{origin a}/i64, T)) -> (s/U, T)\n    s is owner or ref\n    return $abort(\"f\")\nfunc k() -> i32\n    let p: (i64, ref/(i32, i32)) = f((1, (2, 3)))\n    return 0\n", "")]
    [InlineData("guard", "u1-b1vxi-da", "func f<s/U, T>(x: (s{origin a}/i64, T)) -> (s/U, T)\n    s is owner or ref\n    return $abort(\"f\")\nfunc k(z: ref/i32) -> i32\n    let p: (i64, (i64, i32)) = f((1, (z, 3)))\n    return 0\n", "NoApplicableOverload_Kd: let p: (i64, (i64, i32)) = f((1, (z, 3)))")]
    [InlineData("guard", "u1-b1v", "func f<s/U, T>(x: (s/U, T)) -> (s/U, T)\n    s is owner or ref\n    return x@move\nfunc k(z: ref/i32) -> i32\n    let p: (i64, (i32, i32)) = f((1, (z, 3)))\n    return 0\n", "")]
    [InlineData("guard", "u1-b1", "func f<s/U, T>(x: (s/U, T)) -> (s/U, T)\n    s is owner or ref\n    return x@move\nfunc k() -> i32\n    let p: (i64, ref/(i32, i32)) = f((1, (2, 3)))\n    return 0\n", "")]
    [InlineData("guard", "u1-b1l", "func f<s/U, T>(x: (s/U, T), y: s/U) -> (T, i32)\n    s is owner or ref\n    return $abort(\"f\")\nfunc k() -> i32\n    let q: (ref/(i32, i32), i32) = f((1, (2, 3)), 5)\n    return 0\n", "")]
    [InlineData("guard", "u1-b1o", "func f<s/U, T>(x: (s/U, T)) -> (s/U, T)\n    s is owner or ref\n    return x@move\nfunc k(z: ref/i32) -> i32\n    let p: (i64, (ref/i32, i32)) = f((1, (z, 3)))\n    return 0\n", "")]
    [InlineData("guard", "b3-rt", "func f2<T>(a: ref/T, b: ref/T) -> i32 => 0\n" + Placed + "    return f2(r, (y, 1))\n", "")]
    [InlineData("guard", "b3-arc", "func g<T>(x: T) -> i32 => 0\nfunc k(c: bool, y: i32, ar: ref/Array<i32>) -> i32\n    return g(if c => ar else => [y, 1])\n", "NoApplicableOverload_Kd: return g(if c => ar else => [y, 1])")]
    public void ASlotTakesItsWholesInOneMeet(string unit, string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines($"{form} [{unit}]", program + "()", records);

    // SPEC 10.5.1 ¶2, 10.8 (WholeEvidence): a whole holding a part of Type Never gives no evidence, so the other argument binds the slot
    // and Binding accepts the call (t-nev3, t-nev3r). Asserted on Binding's records: a later phase reports UninitializedPlace_Kd at the
    // call for an argument list literal holding Never (an open issue outside G924, the bare-slot review's t-nev2 aside).
    [Theory]
    [InlineData("G924", "t-nev3", Wholes + "    let r = put([y, stop()], [y])\n    return 0\n", "")]
    [InlineData("G924", "t-nev3r", Wholes + "    let r = put([y], [y, stop()])\n    return 0\n", "")]
    public void AWholeHoldingNeverGivesNoEvidence(string unit, string form, string program, string records)
        => CompilationTestHelper.AssertBindingRecordsAtLines($"{form} [{unit}]", program + "()", records);

    // SPEC 10.5.1, 10.8 (WholeEvidence; PLAN G1516): in a self-call a whole at the callee's unbound slot is still gathered and binds
    // T' := (i32, i32) (t9-w0, V), and a slot another argument binds (T' := T) meets the whole as its other evidence, so they conflict
    // (t9-w1, I). An explicit own `T` fixes the slot, which `(1, 2)` does not fit (t9-w2, I). A Parameter that is no slot of the call
    // (Box's T at n's `a`, fixed by the receiver) gives the whole its expected Type, which `(1, 2)` does not fit, inferred or with n's
    // explicit U (t9-w3, t9-w3e, I). Guards of BU-294 (b)'s gather by slot: each row unchanged from dev.
    [Theory]
    [InlineData("G1516", "t9-w0", "func f<T>(b: T) -> i32\n    return f((1, 2))\n", "")]
    [InlineData("G1516", "t9-w1", "func f<T>(a: ref/T, b: T) -> i32\n    return f(a, (1, 2))\n", "NoApplicableOverload_Kd: return f(a, (1, 2))")]
    [InlineData("G1516", "t9-w2", "func f<T>(b: T) -> i32\n    return f<T>((1, 2))\n", "NoApplicableOverload_Kd: return f<T>((1, 2))")]
    [InlineData("G1516", "t9-w3", "struct Box<T>\n    init() => ()\n    func n<U>(self: ref/Self, a: T, u: ref/U) -> i32 => 0\n    func m(self: ref/Self, k: ref/i32) -> i32\n        return self.n((1, 2), k)\n", "NoApplicableOverload_Kd: return self.n((1, 2), k)")]
    [InlineData("G1516", "t9-w3e", "struct Box<T>\n    init() => ()\n    func n<U>(self: ref/Self, a: T, u: ref/U) -> i32 => 0\n    func m(self: ref/Self, k: ref/i32) -> i32\n        return self.n<i32>((1, 2), k)\n", "NoApplicableOverload_Kd: return self.n<i32>((1, 2), k)")]
    public void ASelfCallsWholeMeetsItsSlotsOtherEvidence(string unit, string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines($"{form} [{unit}]", program + "()", records);

    // SPEC 10.8.1, 12.3.1 (PLAN G924 s-b1): at an expected `ref/U` the expected result of a construction or call whose result is an owner Type
    // is U, which inverts nothing: `inspectBox(Box.init(1))` takes T = i64 (10.8.1's own example), as `wrap(1)` does; an argument's
    // established Type is never changed by it (b1n: `true` binds T = bool, and Box<bool> is no Box<i64>).
    [Theory]
    [InlineData("G924", "b1", ExpectedReferents + "    inspectBox(Box.init(1))\n    return 0\n", "")]
    [InlineData("G924", "b1w", ExpectedReferents + "    inspectBox(wrap(1))\n    return 0\n", "")]
    [InlineData("G924", "b1n", ExpectedReferents + "    inspectBox(Box.init(true))\n    return 0\n", "*: inspectBox(Box.init(true)) | ...")]
    public void AnExpectedReferenceGivesTheResultItsReferent(string unit, string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines($"{form} [{unit}]", program + "()", records);

    // SPEC 10.2, 10.8.1, 12.3.1 (PLAN G924 addendum, F's rulings 68 and 71): a Case construction is an owner value, so at an expected
    // `ref/U` it is checked against U and its one temporary is borrowed: contextual or qualified, at an argument or a declared Type
    // (r1-1, r1q-1, lr1, lr1q fail before the addendum). The temporary is never extended for the borrow (lr1u, 10.2 Temporaries). A
    // failed construction's own failure keeps its record: an undeclared payload name (ri1, ri1q) and a Case the qualifier's enum does
    // not declare (rn1q). A contextual Case is checked at the candidate's Type (10.5.1, 6.5.2; PLAN G924 AF-3b, ArgFlow ruling 123), so
    // one that names no Case there (rn1) leaves the call no applicable candidate, as a payload misfit does (rm1, rm1q). SPEC 10.2.2
    // item 2: a bare-slot result that no evidence binds is a returned value matched against U (bs1); an established binding stays
    // (bs2, bs3).
    [Theory]
    [InlineData("G924", "r1-1", ReferenceCases + "    return kr1(.Some(identity(1)))\n", "")]
    [InlineData("G924", "r1q-1", ReferenceCases + "    return kr1(Option.Some(identity(1)))\n", "")]
    [InlineData("G924", "r1w-1", ReferenceCases + "    return kr1(Option<i64>.Some(1))\n", "")]
    [InlineData("G924", "lr1", ReferenceCases + "    let r: ref/Option<i64> = .Some(identity(1))\n    return 0\n", "")]
    [InlineData("G924", "lr1q", ReferenceCases + "    let r: ref/Option<i64> = Option.Some(identity(1))\n    return 0\n", "")]
    [InlineData("G924", "lr1u", ReferenceCases + "    let r: ref/Option<i64> = .Some(identity(1))\n    return kr1(r)\n", "ComparisonLoanConflict_Kd: let r: ref/Option<i64> = .Some(identity(1))")]
    [InlineData("G924", "ri1", ReferenceCases + "    return kr1(.Some(nosuch))\n", "UnresolvedBinding_Kd: return kr1(.Some(nosuch))")]
    [InlineData("G924", "ri1q", ReferenceCases + "    return kr1(Option.Some(nosuch))\n", "UnresolvedBinding_Kd: return kr1(Option.Some(nosuch))")]
    [InlineData("G924", "rn1", ReferenceCases + "    return kr1(.Nope(1))\n", "NoApplicableOverload_Kd: return kr1(.Nope(1))")]
    [InlineData("G924", "rn1q", ReferenceCases + "    return kr1(Option.Nope(1))\n", "UnresolvedBinding_Kd: return kr1(Option.Nope(1))")]
    [InlineData("G924", "rm1", ReferenceCases + "    return kr1(.Some(true))\n", "NoApplicableOverload_Kd: return kr1(.Some(true))")]
    [InlineData("G924", "rm1q", ReferenceCases + "    return kr1(Option.Some(true))\n", "NoApplicableOverload_Kd: return kr1(Option.Some(true))")]
    [InlineData("G924", "bs1", ReferenceCases + "    return kb1(identity(1))\n", "")]
    [InlineData("G924", "bs2", ReferenceCases + "    return kb1(identity(n))\n", "")]
    [InlineData("G924", "bs3", ReferenceCases + "    return kb1(identity(m))\n", "")]
    public void AnOwnerValueAtAReferenceIsCheckedAgainstItsReferent(string unit, string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines($"{form} [{unit}]", program + "()", records);

    // SPEC 10.5.1 ¶1-2, 14.9.2, 4.3.1 Places (F's ruling 50, review-af2 B1): a join with a list source at a call argument reads the one
    // classification in every form (`if`, `match`, labelled `do` and `loop`), at a bare slot and at a fixed parameter, beside a typed source
    // and a fixed-array Place; the base accepts the V rows (guards). The I twins meet the pushed `i32` without adaptation (4.3.1's `e`).
    // At a call, the list sources' element place is evidence by its parts' meet (tw17-hm; PLAN G978), and beside a typed source it
    // meets that source's Type without adaptation (tw17-hai, tw17-gai; tw17-ga; PLAN G1841).
    [Theory]
    [InlineData("tw19-mplain", "func identity<T>(v: T) -> T => v@move\nfunc g<T>(x: T) -> i32 => 0\nfunc ga<T>(x: Array<T>) -> i32 => 0\nfunc h2<T>(a: T, b: T) -> i32 => 0\nfunc p2<T>(x: (T, T)) -> i32 => 0\nfunc ha<T>(x: [2 of T]) -> i32 => 0\nfunc fi2(x: [2 of i32]) -> i32 => 0\nfunc fai(x: Array<i32>) -> i32 => 0\nfunc fd(x: Dictionary<i64, i64>) -> i32 => 0\nfunc fd(x: Dictionary<i64, bool>) -> i32 => 1\nfunc fail() -> Never => $abort(\"no\")\nfunc k(c: bool, d: bool, x: i64, b: bool, y: i32, xs: Array<i32>) -> i32\n    var r: i32 = 0\n    var u: i32 = 1\n    var v: i32 = 2\n    r = fai(match c\n            true => [y]\n            false => [y, y]\n        )\n    return r\npublic func main() => ()\n", "")]
    [InlineData("tw18-mlit", "func identity<T>(v: T) -> T => v@move\nfunc g<T>(x: T) -> i32 => 0\nfunc ga<T>(x: Array<T>) -> i32 => 0\nfunc h2<T>(a: T, b: T) -> i32 => 0\nfunc p2<T>(x: (T, T)) -> i32 => 0\nfunc ha<T>(x: [2 of T]) -> i32 => 0\nfunc fi2(x: [2 of i32]) -> i32 => 0\nfunc fai(x: Array<i32>) -> i32 => 0\nfunc fd(x: Dictionary<i64, i64>) -> i32 => 0\nfunc fd(x: Dictionary<i64, bool>) -> i32 => 1\nfunc fail() -> Never => $abort(\"no\")\nfunc k(c: bool, d: bool, x: i64, b: bool, y: i32, xs: Array<i32>) -> i32\n    var r: i32 = 0\n    var u: i32 = 1\n    var v: i32 = 2\n    r = g(match c\n            true => [y]\n            false => [identity(1), y]\n        )\n    return r\npublic func main() => ()\n", "")]
    [InlineData("tw2-match", "func identity<T>(v: T) -> T => v@move\nfunc g<T>(x: T) -> i32 => 0\nfunc ga<T>(x: Array<T>) -> i32 => 0\nfunc h2<T>(a: T, b: T) -> i32 => 0\nfunc p2<T>(x: (T, T)) -> i32 => 0\nfunc ha<T>(x: [2 of T]) -> i32 => 0\nfunc fi2(x: [2 of i32]) -> i32 => 0\nfunc fai(x: Array<i32>) -> i32 => 0\nfunc fd(x: Dictionary<i64, i64>) -> i32 => 0\nfunc fd(x: Dictionary<i64, bool>) -> i32 => 1\nfunc fail() -> Never => $abort(\"no\")\nfunc k(c: bool, d: bool, x: i64, b: bool, y: i32, xs: Array<i32>) -> i32\n    var r: i32 = 0\n    var u: i32 = 1\n    var v: i32 = 2\n    r = g(match c\n            true => xs@move\n            false => [identity(1), y]\n        )\n    return r\npublic func main() => ()\n", "")]
    [InlineData("tw18-mfai", "func identity<T>(v: T) -> T => v@move\nfunc g<T>(x: T) -> i32 => 0\nfunc ga<T>(x: Array<T>) -> i32 => 0\nfunc h2<T>(a: T, b: T) -> i32 => 0\nfunc p2<T>(x: (T, T)) -> i32 => 0\nfunc ha<T>(x: [2 of T]) -> i32 => 0\nfunc fi2(x: [2 of i32]) -> i32 => 0\nfunc fai(x: Array<i32>) -> i32 => 0\nfunc fd(x: Dictionary<i64, i64>) -> i32 => 0\nfunc fd(x: Dictionary<i64, bool>) -> i32 => 1\nfunc fail() -> Never => $abort(\"no\")\nfunc k(c: bool, d: bool, x: i64, b: bool, y: i32, xs: Array<i32>) -> i32\n    var r: i32 = 0\n    var u: i32 = 1\n    var v: i32 = 2\n    r = fai(match c\n            true => xs@move\n            false => [identity(1), y]\n        )\n    return r\npublic func main() => ()\n", "")]
    [InlineData("tw3-do", "func identity<T>(v: T) -> T => v@move\nfunc g<T>(x: T) -> i32 => 0\nfunc ga<T>(x: Array<T>) -> i32 => 0\nfunc h2<T>(a: T, b: T) -> i32 => 0\nfunc p2<T>(x: (T, T)) -> i32 => 0\nfunc ha<T>(x: [2 of T]) -> i32 => 0\nfunc fi2(x: [2 of i32]) -> i32 => 0\nfunc fai(x: Array<i32>) -> i32 => 0\nfunc fd(x: Dictionary<i64, i64>) -> i32 => 0\nfunc fd(x: Dictionary<i64, bool>) -> i32 => 1\nfunc fail() -> Never => $abort(\"no\")\nfunc k(c: bool, d: bool, x: i64, b: bool, y: i32, xs: Array<i32>) -> i32\n    var r: i32 = 0\n    var u: i32 = 1\n    var v: i32 = 2\n    r = g(label j: do\n            if d => exit to j xs@move\n            exit to j [identity(1), y]\n        )\n    return r\npublic func main() => ()\n", "")]
    [InlineData("tw18-loop", "func identity<T>(v: T) -> T => v@move\nfunc g<T>(x: T) -> i32 => 0\nfunc ga<T>(x: Array<T>) -> i32 => 0\nfunc h2<T>(a: T, b: T) -> i32 => 0\nfunc p2<T>(x: (T, T)) -> i32 => 0\nfunc ha<T>(x: [2 of T]) -> i32 => 0\nfunc fi2(x: [2 of i32]) -> i32 => 0\nfunc fai(x: Array<i32>) -> i32 => 0\nfunc fd(x: Dictionary<i64, i64>) -> i32 => 0\nfunc fd(x: Dictionary<i64, bool>) -> i32 => 1\nfunc fail() -> Never => $abort(\"no\")\nfunc k(c: bool, d: bool, x: i64, b: bool, y: i32, xs: Array<i32>) -> i32\n    var r: i32 = 0\n    var u: i32 = 1\n    var v: i32 = 2\n    r = g(label j: loop\n            if d => exit to j xs@move\n            exit to j [identity(1), y]\n        )\n    return r\npublic func main() => ()\n", "")]
    [InlineData("tw16-flv", "func identity<T>(v: T) -> T => v@move\nfunc g<T>(x: T) -> i32 => 0\nfunc ga<T>(x: Array<T>) -> i32 => 0\nfunc h2<T>(a: T, b: T) -> i32 => 0\nfunc p2<T>(x: (T, T)) -> i32 => 0\nfunc ha<T>(x: [2 of T]) -> i32 => 0\nfunc fi2(x: [2 of i32]) -> i32 => 0\nfunc fai(x: Array<i32>) -> i32 => 0\nfunc fd(x: Dictionary<i64, i64>) -> i32 => 0\nfunc fd(x: Dictionary<i64, bool>) -> i32 => 1\nfunc fail() -> Never => $abort(\"no\")\nfunc k(c: bool, d: bool, x: i64, b: bool, y: i32, xs: Array<i32>) -> i32\n    var r: i32 = 0\n    var u: i32 = 1\n    var v: i32 = 2\n    let fa: [2 of i32] = [y, y]\n    r = g(if c => fa else => [u@ref, y])\n    return r\npublic func main() => ()\n", "")]
    [InlineData("tw17-fi2", "func identity<T>(v: T) -> T => v@move\nfunc g<T>(x: T) -> i32 => 0\nfunc ga<T>(x: Array<T>) -> i32 => 0\nfunc h2<T>(a: T, b: T) -> i32 => 0\nfunc p2<T>(x: (T, T)) -> i32 => 0\nfunc ha<T>(x: [2 of T]) -> i32 => 0\nfunc fi2(x: [2 of i32]) -> i32 => 0\nfunc fai(x: Array<i32>) -> i32 => 0\nfunc fd(x: Dictionary<i64, i64>) -> i32 => 0\nfunc fd(x: Dictionary<i64, bool>) -> i32 => 1\nfunc fail() -> Never => $abort(\"no\")\nfunc k(c: bool, d: bool, x: i64, b: bool, y: i32, xs: Array<i32>) -> i32\n    var r: i32 = 0\n    var u: i32 = 1\n    var v: i32 = 2\n    let fa: [2 of i32] = [y, y]\n    r = fi2(if c => fa else => [u@ref, y])\n    return r\npublic func main() => ()\n", "")]
    [InlineData("tw17-ha", "func identity<T>(v: T) -> T => v@move\nfunc g<T>(x: T) -> i32 => 0\nfunc ga<T>(x: Array<T>) -> i32 => 0\nfunc h2<T>(a: T, b: T) -> i32 => 0\nfunc p2<T>(x: (T, T)) -> i32 => 0\nfunc ha<T>(x: [2 of T]) -> i32 => 0\nfunc fi2(x: [2 of i32]) -> i32 => 0\nfunc fai(x: Array<i32>) -> i32 => 0\nfunc fd(x: Dictionary<i64, i64>) -> i32 => 0\nfunc fd(x: Dictionary<i64, bool>) -> i32 => 1\nfunc fail() -> Never => $abort(\"no\")\nfunc k(c: bool, d: bool, x: i64, b: bool, y: i32, xs: Array<i32>) -> i32\n    var r: i32 = 0\n    var u: i32 = 1\n    var v: i32 = 2\n    let fa: [2 of i32] = [y, y]\n    r = ha(if c => fa else => [u@ref, y])\n    return r\npublic func main() => ()\n", "")]
    [InlineData("tw17-hm", "func identity<T>(v: T) -> T => v@move\nfunc g<T>(x: T) -> i32 => 0\nfunc ga<T>(x: Array<T>) -> i32 => 0\nfunc h2<T>(a: T, b: T) -> i32 => 0\nfunc p2<T>(x: (T, T)) -> i32 => 0\nfunc ha<T>(x: [2 of T]) -> i32 => 0\nfunc fi2(x: [2 of i32]) -> i32 => 0\nfunc fai(x: Array<i32>) -> i32 => 0\nfunc fd(x: Dictionary<i64, i64>) -> i32 => 0\nfunc fd(x: Dictionary<i64, bool>) -> i32 => 1\nfunc fail() -> Never => $abort(\"no\")\nfunc k(c: bool, d: bool, x: i64, b: bool, y: i32, xs: Array<i32>) -> i32\n    var r: i32 = 0\n    var u: i32 = 1\n    var v: i32 = 2\n    r = ha(if c => [u@ref, u@ref] else => [u@ref, y])\n    return r\npublic func main() => ()\n", "")]
    [InlineData("tw17-ga", "func identity<T>(v: T) -> T => v@move\nfunc g<T>(x: T) -> i32 => 0\nfunc ga<T>(x: Array<T>) -> i32 => 0\nfunc h2<T>(a: T, b: T) -> i32 => 0\nfunc p2<T>(x: (T, T)) -> i32 => 0\nfunc ha<T>(x: [2 of T]) -> i32 => 0\nfunc fi2(x: [2 of i32]) -> i32 => 0\nfunc fai(x: Array<i32>) -> i32 => 0\nfunc fd(x: Dictionary<i64, i64>) -> i32 => 0\nfunc fd(x: Dictionary<i64, bool>) -> i32 => 1\nfunc fail() -> Never => $abort(\"no\")\nfunc k(c: bool, d: bool, x: i64, b: bool, y: i32, xs: Array<i32>) -> i32\n    var r: i32 = 0\n    var u: i32 = 1\n    var v: i32 = 2\n    r = ga(if c => xs@move else => [u@ref, y])\n    return r\npublic func main() => ()\n", "")]
    [InlineData("tw17-hai", "func identity<T>(v: T) -> T => v@move\nfunc g<T>(x: T) -> i32 => 0\nfunc ga<T>(x: Array<T>) -> i32 => 0\nfunc h2<T>(a: T, b: T) -> i32 => 0\nfunc p2<T>(x: (T, T)) -> i32 => 0\nfunc ha<T>(x: [2 of T]) -> i32 => 0\nfunc fi2(x: [2 of i32]) -> i32 => 0\nfunc fai(x: Array<i32>) -> i32 => 0\nfunc fd(x: Dictionary<i64, i64>) -> i32 => 0\nfunc fd(x: Dictionary<i64, bool>) -> i32 => 1\nfunc fail() -> Never => $abort(\"no\")\nfunc k(c: bool, d: bool, x: i64, b: bool, y: i32, xs: Array<i32>) -> i32\n    var r: i32 = 0\n    var u: i32 = 1\n    var v: i32 = 2\n    let fa: [2 of i32] = [y, y]\n    r = ha(if c => fa else => [u@ref, u@ref])\n    return r\npublic func main() => ()\n", "NoApplicableOverload_Kd: r = ha(if c => fa else => [u@ref, u@ref])")]
    [InlineData("tw17-gai", "func identity<T>(v: T) -> T => v@move\nfunc g<T>(x: T) -> i32 => 0\nfunc ga<T>(x: Array<T>) -> i32 => 0\nfunc h2<T>(a: T, b: T) -> i32 => 0\nfunc p2<T>(x: (T, T)) -> i32 => 0\nfunc ha<T>(x: [2 of T]) -> i32 => 0\nfunc fi2(x: [2 of i32]) -> i32 => 0\nfunc fai(x: Array<i32>) -> i32 => 0\nfunc fd(x: Dictionary<i64, i64>) -> i32 => 0\nfunc fd(x: Dictionary<i64, bool>) -> i32 => 1\nfunc fail() -> Never => $abort(\"no\")\nfunc k(c: bool, d: bool, x: i64, b: bool, y: i32, xs: Array<i32>) -> i32\n    var r: i32 = 0\n    var u: i32 = 1\n    var v: i32 = 2\n    r = ga(if c => xs@move else => [u@ref, u@ref])\n    return r\npublic func main() => ()\n", "NoApplicableOverload_Kd: r = ga(if c => xs@move else => [u@ref, u@ref])")]
    [InlineData("tw1-if", "func identity<T>(v: T) -> T => v@move\nfunc g<T>(x: T) -> i32 => 0\nfunc ga<T>(x: Array<T>) -> i32 => 0\nfunc h2<T>(a: T, b: T) -> i32 => 0\nfunc p2<T>(x: (T, T)) -> i32 => 0\nfunc ha<T>(x: [2 of T]) -> i32 => 0\nfunc fi2(x: [2 of i32]) -> i32 => 0\nfunc fai(x: Array<i32>) -> i32 => 0\nfunc fd(x: Dictionary<i64, i64>) -> i32 => 0\nfunc fd(x: Dictionary<i64, bool>) -> i32 => 1\nfunc fail() -> Never => $abort(\"no\")\nfunc k(c: bool, d: bool, x: i64, b: bool, y: i32, xs: Array<i32>) -> i32\n    var r: i32 = 0\n    var u: i32 = 1\n    var v: i32 = 2\n    r = g(if c => xs@move else => [identity(1), y])\n    return r\npublic func main() => ()\n", "")]
    [InlineData("tw19-dplain", "func identity<T>(v: T) -> T => v@move\nfunc g<T>(x: T) -> i32 => 0\nfunc ga<T>(x: Array<T>) -> i32 => 0\nfunc h2<T>(a: T, b: T) -> i32 => 0\nfunc p2<T>(x: (T, T)) -> i32 => 0\nfunc ha<T>(x: [2 of T]) -> i32 => 0\nfunc fi2(x: [2 of i32]) -> i32 => 0\nfunc fai(x: Array<i32>) -> i32 => 0\nfunc fd(x: Dictionary<i64, i64>) -> i32 => 0\nfunc fd(x: Dictionary<i64, bool>) -> i32 => 1\nfunc fail() -> Never => $abort(\"no\")\nfunc k(c: bool, d: bool, x: i64, b: bool, y: i32, xs: Array<i32>) -> i32\n    var r: i32 = 0\n    var u: i32 = 1\n    var v: i32 = 2\n    r = g(label j: do\n            if d => exit to j [y]\n            exit to j [y, y]\n        )\n    return r\npublic func main() => ()\n", "")]
    [InlineData("tw16-fl-i", "func identity<T>(v: T) -> T => v@move\nfunc g<T>(x: T) -> i32 => 0\nfunc ga<T>(x: Array<T>) -> i32 => 0\nfunc h2<T>(a: T, b: T) -> i32 => 0\nfunc p2<T>(x: (T, T)) -> i32 => 0\nfunc ha<T>(x: [2 of T]) -> i32 => 0\nfunc fi2(x: [2 of i32]) -> i32 => 0\nfunc fai(x: Array<i32>) -> i32 => 0\nfunc fd(x: Dictionary<i64, i64>) -> i32 => 0\nfunc fd(x: Dictionary<i64, bool>) -> i32 => 1\nfunc fail() -> Never => $abort(\"no\")\nfunc k(c: bool, d: bool, x: i64, b: bool, y: i32, xs: Array<i32>) -> i32\n    var r: i32 = 0\n    var u: i32 = 1\n    var v: i32 = 2\n    let fa: [2 of i32] = [y, y]\n    r = g(if c => fa else => [u@ref, u@ref])\n    return r\npublic func main() => ()\n", "NoApplicableOverload_Kd: r = g(if c => fa else => [u@ref, u@ref]) | ...")]
    [InlineData("tw16-ff-i", "func identity<T>(v: T) -> T => v@move\nfunc g<T>(x: T) -> i32 => 0\nfunc ga<T>(x: Array<T>) -> i32 => 0\nfunc h2<T>(a: T, b: T) -> i32 => 0\nfunc p2<T>(x: (T, T)) -> i32 => 0\nfunc ha<T>(x: [2 of T]) -> i32 => 0\nfunc fi2(x: [2 of i32]) -> i32 => 0\nfunc fai(x: Array<i32>) -> i32 => 0\nfunc fd(x: Dictionary<i64, i64>) -> i32 => 0\nfunc fd(x: Dictionary<i64, bool>) -> i32 => 1\nfunc fail() -> Never => $abort(\"no\")\nfunc k(c: bool, d: bool, x: i64, b: bool, y: i32, xs: Array<i32>) -> i32\n    var r: i32 = 0\n    var u: i32 = 1\n    var v: i32 = 2\n    let fa: [2 of i32] = [y, y]\n    r = g(if c => fa else => [2 of u@ref])\n    return r\npublic func main() => ()\n", "NoApplicableOverload_Kd: r = g(if c => fa else => [2 of u@ref]) | ...")]
    public void AJoinWithAListSourceReadsTheOneClassificationInEveryForm(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program, records);

    // SPEC 10.2.2 step 1, 10.2, 8.1.3 (PLAN G719): explicit Type arguments bind first and supply every slot, so each argument fits its fixed
    // parameter Type by the common adaptation: a value read at a read Type (fr1-fr4; fr5 through a caller's proven parameter), a new shared
    // borrow or one shared reference at a fixed `ref/U` (fb1-fb3), each argument alone (fs1, fs2), at a method (fm1), a join's sources and a
    // call's result (fj1, fc1). The n rows are their invalid twins: no conversion, no read of a Type that is no read Type and no implicit
    // exclusive borrow. A pair layer is read once G703 lands (fp1, fp2); a pair that does not qualify is never followed (fp1n). The same
    // holds beside the declaring Type's slot, at a `uniq` receiver, a pair slot, length slots, an anonymous function, a default, named
    // arguments, a Never source, a Tuple and an exact argument beside a borrow (fm2-ft1). A fixed slot can make a further candidate
    // applicable, and SPEC 10.4 ranks it (fo1-fo3): it is selected (fo1), opposing advantages leave none (fo1n), and the selected
    // candidate's result is the call's (fo2n).
    // The same entry serves a construction's Type (fv1: `ConstructorType` forms `source` from the adapted argument) and a Case
    // construction's payload whose Type holds the enum's own Origin (fc1, fc2), and a written Function Type takes an Item's or
    // a group member's call signature as its evidence, erased at the fit (fe1-fe5; PLAN G731 c01). An unsafe function's Item is no
    // value (fe3n), nor an import's (fe4n; SPEC 22.6, DECISIONS BU-158).
    [Theory]
    [InlineData("guard", "fr1", FixedSlots + "func k(n: ref/i32) -> i32 => identity<i32>(n)\n", "")]
    [InlineData("guard", "fr2", FixedSlots + "func k(n: ref/i32) -> i32\n    let a = identity<i32>(n)\n    return a\n", "")]
    [InlineData("guard", "fr3", FixedSlots + "func k(u: uniq/i32) -> i32 => identity<i32>(u)\n", "")]
    [InlineData("guard", "fr4", FixedSlots + "func k(n: ref/i32) -> i32\n    let rr = n@ref\n    return identity<i32>(rr)\n", "")]
    [InlineData("guard", "fr5", FixedSlots + "func k<T>(n: ref/T) -> T\n    T is PrimitiveInteger\n    return identity<T>(n)\n", "")]
    [InlineData("guard", "fb1", FixedSlots + "func k(v: i32) -> i32\n    let r = identity<ref/i32>(v)\n    return r\n", "")]
    [InlineData("guard", "fb2", FixedSlots + "func k(un: uniq/Node) -> i32\n    let r = identity<ref/Node>(un)\n    return r.weight\n", "")]
    [InlineData("guard", "fb3", FixedSlots + "func k(n: ref/i32) -> ()\n    let rr = n@ref\n    look<i32>(rr)\n", "")]
    [InlineData("guard", "fs1", FixedSlots + "func k(n: ref/i32, v: i32) -> i32 => same<i32>(v, n)\n", "")]
    [InlineData("guard", "fs2", FixedSlots + "func k(n: ref/i32, m: ref/i64) -> i32 => two<i32, i64>(n, m)\n", "")]
    [InlineData("guard", "fm1", FixedSlots + "func k(tool: ref/Tool, n: ref/i32) -> i32 => tool.pick<i32>(n)\n", "")]
    [InlineData("guard", "fj1", FixedSlots + "func k(c: bool, n: ref/i32, m: ref/i32) -> i32 => identity<i32>(if c => n else => m)\n", "")]
    [InlineData("guard", "fc1", FixedSlots + "func k(n: ref/i32) -> i32 => identity<i32>(identity(n))\n", "")]
    [InlineData("guard", "fr1n", FixedSlots + "func k(n: ref/i32) -> i64 => identity<i64>(n)\n", "NoApplicableOverload_Kd: func k(n: ref/i32) -> i64 => identity<i64>(n)")]
    [InlineData("guard", "fr5n", FixedSlots + "func k<T>(n: ref/T) -> T => identity<T>(n)\n", "NoApplicableOverload_Kd: func k<T>(n: ref/T) -> T => identity<T>(n)")]
    [InlineData("guard", "fr6n", FixedSlots + "func k(node: ref/Node) -> i32\n    let c = identity<Node>(node)\n    return c.weight\n", "NoApplicableOverload_Kd: let c = identity<Node>(node) | ...")]
    [InlineData("guard", "fb1n", FixedSlots + "func k() -> i32\n    var node = Node.init(1)\n    let r = identity<uniq/Node>(node)\n    return r.weight\n", "ExclusiveBorrowRequired_Kd: let r = identity<uniq/Node>(node) | ...")]
    [InlineData("guard", "fb3n", FixedSlots + "func k(n: ref/i32) -> () => look<i64>(n)\n", "NoApplicableOverload_Kd: func k(n: ref/i32) -> () => look<i64>(n)")]
    [InlineData("guard", "fs2n", FixedSlots + "func k(n: ref/i32, m: ref/i64) -> i64 => two<i64, i32>(n, m)\n", "NoApplicableOverload_Kd: func k(n: ref/i32, m: ref/i64) -> i64 => two<i64, i32>(n, m)")]
    [InlineData("guard", "fm1n", FixedSlots + "func k(tool: ref/Tool, n: ref/i32) -> i64 => tool.pick<i64>(n)\n", "NoApplicableOverload_Kd: func k(tool: ref/Tool, n: ref/i32) -> i64 => tool.pick<i64>(n)")]
    [InlineData("guard", "fo1", FixedSlots + "func f<U>(v: ref/U, w: ref/ref{origin b}/i64) -> i32 => 0\nfunc f<U>(v: ref/i32, w: ref/i64) -> (U, bool) => $abort(\"b\")\nfunc t(n: ref/i32, m: ref/i64) -> i32\n    let x = n@ref\n    let y = m@ref\n    let r = f<i32>(x, y)\n    return r\n", "")]
    [InlineData("guard", "fo2", FixedSlots + "func f<U>(v: U, w: ref/ref{origin b}/i64) -> i32 => 0\nfunc f<U>(v: U, w: ref/i64) -> bool => true\nfunc t(n: ref/i32, m: ref/i64) -> i32\n    let y = m@ref\n    let r = f<i32>(n, y)\n    return r\n", "")]
    [InlineData("guard", "fo3", FixedSlots + "func f<U>(v: ref/U) -> i32 => 0\nfunc f<U>(v: ref/ref{origin c}/U) -> bool => true\nfunc t(n: ref/i32) -> bool\n    let x = n@ref\n    let r = f<i32>(x)\n    return r\n", "")]
    [InlineData("guard", "fm2", FixedSlotForms + "func t(p: ref/Pair<i32>, n: ref/i32, m: ref/i64) -> i64 => p.with<i64>(n, m)\n", "")]
    [InlineData("guard", "fm3", FixedSlotForms + "func t(tool: uniq/Tool, n: ref/i32) -> i32 => tool.pick<i32>(n)\n", "")]
    [InlineData("guard", "fp3", FixedSlotForms + "func t(n: ref/i32) -> () => keep<i32>(n)\n", "")]
    [InlineData("guard", "fl1", FixedSlotForms + "func t(a: ref/[2 of i32]) -> i32\n    let rr = a@ref\n    return lk<2>(rr)\n", "")]
    [InlineData("guard", "fl2", FixedSlotForms + "func t(a: ref/[2 of i32], n: ref/i32) -> i32 => ln<2, i32>(a, n)\n", "")]
    [InlineData("guard", "fa1", FixedSlotForms + "func t(n: ref/i32) -> i32 => app<i32>(n, func (x: i32) -> i32 => x)\n", "")]
    [InlineData("guard", "fs3", FixedSlotForms + "func t(n: ref/i32, v: i32) -> i32\n    let r = same<ref/i32>(n, v)\n    return r\n", "")]
    [InlineData("guard", "fs4", FixedSlotForms + "func t(n: ref/i32, v: i32) -> i32\n    let r = same<ref/i32>(v, n)\n    return r\n", "")]
    [InlineData("guard", "fs5", FixedSlotForms + "func t(n: ref/i32, m: ref/i64) -> i32 => two<i32, i64>(b: m, a: n)\n", "")]
    [InlineData("guard", "fj2", FixedSlotForms + "func t(c: bool, n: ref/i32) -> i32 => identity<i32>(if c => n else => (return 0))\n", "")]
    [InlineData("guard", "fb4", FixedSlotForms + "func t(u: uniq/i32) -> ()\n    let ru = u@ref\n    look<i32>(ru)\n", "")]
    [InlineData("guard", "fd1", FixedSlotForms + "func t(n: ref/i32) -> i32 => dflt<i32>(n)\n", "")]
    [InlineData("guard", "ft1", FixedSlots + "func p2<T>(x: (T, T)) -> i32 => 0\nfunc t(n: ref/i32, m: ref/i32) -> i32 => p2<i32>((n, m))\n", "")]
    [InlineData("guard", "fo1n", FixedSlots + "func f<U>(v: ref/U, w: ref/ref{origin b}/i64) -> i32 => 0\nfunc f<U>(v: ref/ref{origin c}/U, w: ref/i64) -> i32 => 1\nfunc t(n: ref/i32, m: ref/i64) -> i32\n    let x = n@ref\n    let y = m@ref\n    return f<i32>(x, y)\n", "AmbiguousBinding_Kd: return f<i32>(x, y)")]
    [InlineData("guard", "fo2n", FixedSlots + "func f<U>(v: ref/U, w: ref/ref{origin b}/i64) -> i32 => 0\nfunc f<U>(v: ref/i32, w: ref/i64) -> (U, bool) => $abort(\"b\")\nfunc t(n: ref/i32, m: ref/i64) -> bool\n    let x = n@ref\n    let y = m@ref\n    let r = f<i32>(x, y)\n    return r.1\n", "TypeMismatch_Kd: return r.1")]
    [InlineData("guard", "fm2n", FixedSlotForms + "func t(p: ref/Pair<i32>, n: ref/i32, m: ref/i64) -> i64 => p.with<i64>(m, n)\n", "NoApplicableOverload_Kd: func t(p: ref/Pair<i32>, n: ref/i32, m: ref/i64) -> i64 => p.with<i64>(m, n)")]
    [InlineData("guard", "fp3n", FixedSlotForms + "func t(n: ref/i32) -> () => keep<i64>(n)\n", "NoApplicableOverload_Kd: func t(n: ref/i32) -> () => keep<i64>(n)")]
    [InlineData("guard", "fl1n", FixedSlotForms + "func t(a: ref/[2 of i32]) -> i32\n    let rr = a@ref\n    return lk<3>(rr)\n", "NoApplicableOverload_Kd: return lk<3>(rr)")]
    [InlineData("guard", "fl2n", FixedSlotForms + "func t(a: ref/[2 of i32], n: ref/i32) -> i64 => ln<2, i64>(a, n)\n", "NoApplicableOverload_Kd: func t(a: ref/[2 of i32], n: ref/i32) -> i64 => ln<2, i64>(a, n)")]
    [InlineData("guard", "fa1n", FixedSlotForms + "func t(n: ref/i32) -> i64 => app<i64>(n, func (x: i64) -> i64 => x)\n", "NoApplicableOverload_Kd: func t(n: ref/i32) -> i64 => app<i64>(n, func (x: i64) -> i64 => x)")]
    [InlineData("guard", "fx1n", FixedSlotForms + "func t(n: ref/i32) -> i32 => identity<i32, i32>(n)\n", "NoApplicableOverload_Kd: func t(n: ref/i32) -> i32 => identity<i32, i32>(n)")]
    [InlineData("guard", "fx2n", FixedSlotForms + "func t(n: ref/i32) -> i64\n    let r: i64 = identity<i32>(n)\n    return r\n", "NoApplicableOverload_Kd: let r: i64 = identity<i32>(n)")]
    [InlineData("guard", "fb5n", FixedSlotForms + "func t(n: ref/i32) -> i32\n    let r = identity<uniq/i32>(n)\n    return r\n", "NoApplicableOverload_Kd: let r = identity<uniq/i32>(n)")]
    [InlineData("guard", "fb6n", FixedSlotForms + "func t() -> () => look<bool>(1)\n", "NoApplicableOverload_Kd: func t() -> () => look<bool>(1)")]
    [InlineData("guard", "fv1", FixedViews + "func t(n: ref/i32) -> ref/i32\n    let rr = n@ref\n    let w = View<i32>.init(rr)\n    return w.data\n", "")]
    [InlineData("guard", "fc1", FixedCases + "func t(n: ref/i32) -> i32\n    let rr = n@ref\n    let e = R<i32>.A(rr)\n    return 0\n", "")]
    [InlineData("guard", "fc2", FixedCases + "func t(n: ref/i32, r: ref/i32) -> i32\n    let e = R<i32>.B((n, r))\n    return 0\n", "")]
    [InlineData("guard", "fe1", FixedItems + "func t() -> u32\n    let f = keep<() -> u32>(zero)\n    return f()\n", "")]
    [InlineData("guard", "fe2", FixedItems + "func t() -> u32\n    let b = Box<() -> u32>.init(zero)\n    return b.value()\n", "")]
    [InlineData("guard", "fe3", FixedItems + "func t() -> u32\n    let f = both<() -> u32>(zero, one)\n    return f()\n", "")]
    [InlineData("guard", "fe4", FixedItems + "func t() -> u32\n    let f = keep<(u32) -> u32>(inc)\n    return f(1)\n", "")]
    [InlineData("guard", "fe5", FixedItems + "func t() -> u32\n    let f = pair<() -> u32, u32>(zero, 1@u32)\n    return f()\n", "")]
    [InlineData("guard", "fv1n", FixedViews + "func t(n: ref/i32) -> i32\n    let rr = n@ref\n    let w = View<i64>.init(rr)\n    return 0\n", "NoApplicableOverload_Kd: let w = View<i64>.init(rr)")]
    [InlineData("guard", "fc1n", FixedCases + "func t(n: ref/i32) -> i32\n    let rr = n@ref\n    let e = R<i64>.A(rr)\n    return 0\n", "TypeMismatch_Kd: let e = R<i64>.A(rr)")]
    [InlineData("guard", "fc2n", FixedCases + "func t(n: ref/i32, r: ref/i32) -> i32\n    let e = R<i64>.B((n, r))\n    return 0\n", "TypeMismatch_Kd: let e = R<i64>.B((n, r))")]
    [InlineData("guard", "fe1n", FixedItems + "func t() -> ()\n    let f = keep<() -> i32>(zero)\n", "NoApplicableOverload_Kd: let f = keep<() -> i32>(zero)")]
    [InlineData("guard", "fe2n", FixedItems + "func t() -> ()\n    look<() -> u32>(zero)\n", "NoApplicableOverload_Kd: look<() -> u32>(zero)")]
    [InlineData("guard", "fe3n", FixedItems + "func t() -> ()\n    let f = keep<() -> u32>(raw)\n", "*: let f = keep<() -> u32>(raw)")]
    [InlineData("guard", "fe4n", FixedItems + "group Native\n    #LibraryImport(\"kernel32\", \"GetLastError\")\n    public func value() -> u32\nfunc t() -> ()\n    let f = keep<() -> u32>(Native.value)\n", "*: let f = keep<() -> u32>(Native.value)")]
    [InlineData("G703", "fp1", FixedSlots + "func k<s/T>(x: s/i32, m: s/T) -> i32\n    s is owner or ref\n    return identity<i32>(x)\n", "")]
    [InlineData("G703", "fp2", FixedSlots + "func k<s/T>(x: s/i32, m: s/T) -> i32\n    s is owner or ref\n    return hg<i32>(x)\n", "")]
    [InlineData("guard", "fp1n", FixedSlots + "func k<s/T>(x: s/i32, m: s/T) -> i32\n    return identity<i32>(x)\n", "NoApplicableOverload_Kd: return identity<i32>(x)")]
    public void AnExplicitTypeArgumentFixesItsParameterType(string unit, string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines($"{form} [{unit}]", program + "()", records);

    // Rows as CompilationTestHelper.AssertRecordsAtLines reads them: (unit, form, program, records), the verdict from SPEC. A marker other
    // than guard names the unit or PLAN row that the row came with; an Explicit row is Explicit until its PLAN row closes and its unit removes the marker.
    [Theory]
    // SPEC 14.9.2, 10.5.1 (PLAN G275 (2)): a held join has one verdict whatever delivers it, a label, an expression body, parentheses, or a Tuple, array
    // or Dictionary part: valid, beside a misfit (the `t` forms) and over a failed leaf (the `f` forms). h_dict itself waits for the Dictionary
    // question.
    [InlineData("guard", "h_lab", HeldDeclarations + "    return f(if c => (label l: if d => identity(1) else => identity(2)) else => 3)\n", "")]
    [InlineData("guard", "h_do", HeldDeclarations + "    return f(if c => (do => (if d => identity(1) else => identity(2))) else => 3)\n", "")]
    [InlineData("guard", "h_par", HeldDeclarations + "    return f(((if c => ((if d => identity(1) else => identity(2))) else => 3)))\n", "")]
    [InlineData("guard", "h_tup", HeldDeclarations + "    return ft(if c => ((if d => identity(1) else => identity(2)), 1) else => (3, 2))\n", "")]
    [InlineData("guard", "h_arr", HeldDeclarations + "    return fa(if c => [(if d => identity(1) else => identity(2)), 1] else => [3])\n", "")]
    [InlineData("guard", "h_labt", HeldDeclarations + "    return f(if c => (label l: if d => identity(1) else => identity(2)) else => true)\n", "*: return f(if c => (label l: if d => identity(1) else => identity(2)) else => true) | ...")]
    [InlineData("guard", "h_dot", HeldDeclarations + "    return f(if c => (do => (if d => identity(1) else => identity(2))) else => true)\n", "*: return f(if c => (do => (if d => identity(1) else => identity(2))) else => true) | ...")]
    [InlineData("guard", "h_part", HeldDeclarations + "    return f(((if c => ((if d => identity(1) else => identity(2))) else => true)))\n", "*: return f(((if c => ((if d => identity(1) else => identity(2))) else => true))) | ...")]
    [InlineData("guard", "h_tupt", HeldDeclarations + "    return ft(if c => ((if d => identity(1) else => identity(2)), 1) else => (true, 2))\n", "*: return ft(if c => ((if d => identity(1) else => identity(2)), 1) else => (true, 2)) | ...")]
    [InlineData("guard", "h_arrt", HeldDeclarations + "    return fa(if c => [(if d => identity(1) else => identity(2)), 1] else => [true])\n", "*: return fa(if c => [(if d => identity(1) else => identity(2)), 1] else => [true]) | ...")]
    [InlineData("guard", "h_dictt", HeldDeclarations + "    return fd(if c => [\"k\": (if d => identity(1) else => identity(2))] else => [\"k\": true])\n", "*: return fd(if c => [\"k\": (if d => identity(1) else => identity(2))] else => [\"k\": true]) | ...")]
    [InlineData("guard", "h_labf", HeldDeclarations + "    return f(if c => (label l: if d => identity(1) else => undefinedName) else => 3)\n", "UnresolvedBinding_Kd: return f(if c => (label l: if d => identity(1) else => undefinedName) else => 3) | ...")]
    [InlineData("guard", "h_dof", HeldDeclarations + "    return f(if c => (do => (if d => identity(1) else => undefinedName)) else => 3)\n", "UnresolvedBinding_Kd: return f(if c => (do => (if d => identity(1) else => undefinedName)) else => 3) | ...")]
    [InlineData("guard", "h_parf", HeldDeclarations + "    return f(((if c => ((if d => identity(1) else => undefinedName)) else => 3)))\n", "UnresolvedBinding_Kd: return f(((if c => ((if d => identity(1) else => undefinedName)) else => 3))) | ...")]
    [InlineData("guard", "h_tupf", HeldDeclarations + "    return ft(if c => ((if d => identity(1) else => undefinedName), 1) else => (3, 2))\n", "UnresolvedBinding_Kd: return ft(if c => ((if d => identity(1) else => undefinedName), 1) else => (3, 2)) | ...")]
    [InlineData("guard", "h_arrf", HeldDeclarations + "    return fa(if c => [(if d => identity(1) else => undefinedName), 1] else => [3])\n", "UnresolvedBinding_Kd: return fa(if c => [(if d => identity(1) else => undefinedName), 1] else => [3]) | ...")]
    [InlineData("guard", "h_dictf", HeldDeclarations + "    return fd(if c => [\"k\": (if d => identity(1) else => undefinedName)] else => [\"k\": 3])\n", "UnresolvedBinding_Kd: return fd(if c => [\"k\": (if d => identity(1) else => undefinedName)] else => [\"k\": 3]) | ...")]
    public void AHeldJoinKeepsItsVerdictThroughWhatDeliversIt(string unit, string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines($"{form} [{unit}]", program + "()", records);

    // SPEC 10.4 step 1 (the owner's O-162 (A), PLAN G743): a Tuple or array literal argument is ranked by each element position as an argument
    // there, recursively, beside its own fit (receivers excluded, named arguments by source, before defaults, across the Array and [N of]
    // pair, inside a nested call and an init); a fill stays one argument (e7n) and step 2 is unchanged (e6n). A join whose sources are
    // Tuple or array literals is one value (SPEC 14.9.2 step 3) and ranks as that value, by the Expected-Type fitting row, never by the
    // operations inside its sources (PLAN G814-V): where both candidates fit it so, step 2 decides (e8, e9 with its Never element, e17-e19,
    // e20 as a literal's part, e21 a `match`, e22 an array); a position elsewhere decides (e24), the borrow of its one temporary loses to
    // Expected-Type fitting (e25), and a `let` holding it is a Place (e23). e16's join of Places stays a guard (PLAN G814-L). A join of
    // Places or borrow values taken through its sources ranks by the least favourable of its sources' fits (10.4 step 1, PLAN G2058):
    // e16v's two borrow values read at `i32` lose to both passed at `ref/i32`, and gq's two Places taken at `i32` win over both borrowed
    // at `ref/i32`. The result Type shows the selected candidate; the n rows tie, oppose or meet an erasure.
    [Theory]
    [InlineData("guard", "e1", ElementRanks + "    let q = fq((n, 1))\n    let z: i32 = q\n    return z\n", "")]
    [InlineData("guard", "e2", ElementRanks + "    let q = fq((v, 1))\n    let z: bool = q\n    return 0\n", "")]
    [InlineData("guard", "e3", ElementRanks + "    let q = fg((n, 1))\n    let z: i32 = q\n    return z\n", "")]
    [InlineData("guard", "e4", ElementRanks + "    let q = fo((n, v))\n    let z: i32 = q\n    return z\n", "")]
    [InlineData("guard", "e5", ElementRanks + "    let q = fn2(((n, 1), 2))\n    let z: i32 = q\n    return z\n", "")]
    [InlineData("guard", "e6", ElementRanks + "    let q = fa([n, m])\n    let z: i32 = q\n    return z\n", "")]
    [InlineData("guard", "e7", ElementRanks + "    let q = ff([n, m])\n    let z: i32 = q\n    return z\n", "")]
    [InlineData("G814-V", "e8", ElementRanks + "    let q = fq(if c => (n, 1) else => (m, 2))\n    return 0\n", "AmbiguousBinding_Kd: let q = fq(if c => (n, 1) else => (m, 2))")]
    [InlineData("G814-V", "e9", ElementRanks + "    let q = fq(if c => (n, 1) else => ((return 0), 2))\n    return 0\n", "AmbiguousBinding_Kd: let q = fq(if c => (n, 1) else => ((return 0), 2))")]
    [InlineData("guard", "e10", ElementRanks + "    let s = S.init(1)\n    let q = s.m((n, 1))\n    let z: i32 = q\n    return z\n", "")]
    [InlineData("guard", "e11", ElementRanks + "    let q = fk(x: v, p: (n, 1))\n    let z: i32 = q\n    return z\n", "")]
    [InlineData("guard", "e12", ElementRanks + "    let q = fe((n, 1))\n    let z: i32 = q\n    return z\n", "")]
    [InlineData("guard", "e13", ElementRanks + "    let q = cd([n, m])\n    let z: i32 = q\n    return z\n", "")]
    [InlineData("guard", "e14", ElementRanks + "    let q = fq((n, sel((m, 1))))\n    let z: i32 = q\n    return z\n", "")]
    [InlineData("guard", "e15", ElementRanks + "    let s = P.init((n, 1))\n    return s.k\n", "")]
    [InlineData("guard", "e16", ElementRanks + "    let q = fq((if c => n else => v, 1))\n    let z: bool = q\n    return 0\n", "")]
    [InlineData("G2058", "e16v", ElementRanks + "    let q = fq((if c => n else => m, 1))\n    let z: i32 = q\n    return z\n", "")]
    [InlineData("G2058", "gq", ElementRanks + "    var x: i32 = 1\n    var y: i32 = 2\n    let q = fq((if c => x else => y, 1))\n    let z: bool = q\n    return 0\n", "")]
    [InlineData("G814-V", "e17", ElementRanks + "    let q = fq(if c => (n, 1) else => (v, 2))\n    return 0\n", "AmbiguousBinding_Kd: let q = fq(if c => (n, 1) else => (v, 2))")]
    [InlineData("G814-V", "e18", ElementRanks + "    let q = fq(if c => (v, 1) else => (v, 2))\n    return 0\n", "AmbiguousBinding_Kd: let q = fq(if c => (v, 1) else => (v, 2))")]
    [InlineData("G814-V", "e19", ElementRanks + "    var x: i32 = 1\n    var y: i32 = 2\n    let q = fq(if c => (x, 1) else => (y, 2))\n    return 0\n", "AmbiguousBinding_Kd: let q = fq(if c => (x, 1) else => (y, 2))")]
    [InlineData("G814-V", "e20", ElementRanks + "    let q = fn2((if c => (v, 1) else => (v, 2), 2))\n    return 0\n", "AmbiguousBinding_Kd: let q = fn2((if c => (v, 1) else => (v, 2), 2))")]
    [InlineData("G814-V", "e21", ElementRanks + "    let q = fq(match c\n        true => (v, 1)\n        false => (v, 2)\n    )\n    return 0\n", "AmbiguousBinding_Kd: let q = fq(match c")]
    [InlineData("G814-V", "e22", ElementRanks + "    let q = ff(if c => [v, v] else => [v, v])\n    return 0\n", "AmbiguousBinding_Kd: let q = ff(if c => [v, v] else => [v, v])")]
    [InlineData("guard", "e23", ElementRanks + "    let j = if c => (v, 1) else => (v, 2)\n    let q = fq(j)\n    let z: bool = q\n    return 0\n", "")]
    [InlineData("G814-V", "e24", ElementRanks + "    let q = fq2(if c => (v, 1) else => (v, 2), (v, 2))\n    let z: bool = q\n    return 0\n", "")]
    [InlineData("G814-V", "e25", ElementRanks + "    let q = mr(if c => (v, 1) else => (v, 2))\n    let z: i32 = q\n    return z\n", "")]
    [InlineData("guard", "e1n", ElementRanks + "    let q = fb((n, 1))\n    return 0\n", "AmbiguousBinding_Kd: let q = fb((n, 1))")]
    [InlineData("guard", "e4n", ElementRanks + "    let q = fo((n, n))\n    return 0\n", "AmbiguousBinding_Kd: let q = fo((n, n))")]
    [InlineData("guard", "e6n", ElementRanks + "    let q = cc([n, m])\n    return 0\n", "AmbiguousBinding_Kd: let q = cc([n, m])")]
    [InlineData("guard", "e7n", ElementRanks + "    let q = ff([2 of n])\n    return 0\n", "AmbiguousBinding_Kd: let q = ff([2 of n])")]
    [InlineData("guard", "e8n", ElementRanks + "    let q = fa([n, 1])\n    return 0\n", "AmbiguousBinding_Kd: let q = fa([n, 1])")]
    [InlineData("guard", "e10n", ElementRanks + "    let q = fy((n, inc))\n    return 0\n", "AmbiguousBinding_Kd: let q = fy((n, inc))")]
    [InlineData("guard", "e11n", ElementRanks + "    let q = fg2((n, 1))\n    return 0\n", "AmbiguousBinding_Kd: let q = fg2((n, 1))")]
    public void ALiteralArgumentRanksElementByElement(string unit, string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines($"{form} [{unit}]", program + "()", records);

    // SPEC 10.5.1, 10.4 step 1, 10.2 (PLAN G746): a literal nested in a Tuple or array literal argument fits its element position as an
    // argument there: at ref/(...) a borrowed temporary, ranked Cross-Semantics against a by-value fit's Literal (n1n-n4n oppose or tie
    // where the other candidate was inapplicable; m1n-m4n in a method, an init, a generic and an array of arrays), never an exclusive
    // borrow (n5n, m5n); its own positions follow. After selection a borrowed element is a temporary at its position, as at the root
    // (PLAN G585: n5-n8, as a function value's call m1-m3). The m1-m6 guards keep their base verdict.
    [Theory]
    [InlineData("guard", "n1", NestedRanks + "    let q = fn4(((1, 2), 3))\n    let z: bool = q\n    return 0\n", "")]
    [InlineData("guard", "n2", NestedRanks + "    let q = fn4(((v, 1), 2))\n    let z: bool = q\n    return 0\n", "")]
    [InlineData("guard", "n3", NestedRanks + "    let q = fg(([n, m], 1))\n    let z: bool = q\n    return 0\n", "")]
    [InlineData("guard", "n4", NestedRanks + "    let q = fu2(((1, 2), 3))\n    let z: bool = q\n    return 0\n", "")]
    [InlineData("G585", "n5", NestedRanks + "    let q = fn5(((n, 1), 2))\n    return q\n", "")]
    [InlineData("G585", "n6", NestedRanks + "    let q = fa1(((1, 2), 3))\n    return q\n", "")]
    [InlineData("G585", "n7", NestedRanks + "    let q = fg1(((v, 1), 2))\n    return q\n", "")]
    [InlineData("G585", "n8", NestedRanks + "    let q = fc1(([2 of 7], 3))\n    return q\n", "")]
    [InlineData("G746", "n1n", NestedRanks + "    let q = fn3(((n, 1), 2))\n    return 0\n", "AmbiguousBinding_Kd: let q = fn3(((n, 1), 2))")]
    [InlineData("G746", "n2n", NestedRanks + "    let q = fh(([n, m], 1))\n    return 0\n", "AmbiguousBinding_Kd: let q = fh(([n, m], 1))")]
    [InlineData("G746", "n3n", NestedRanks + "    let q = fk((((n, 1), 2), 3))\n    return 0\n", "AmbiguousBinding_Kd: let q = fk((((n, 1), 2), 3))")]
    [InlineData("G746", "n4n", NestedRanks + "    let q = fl(([2 of n], 1))\n    return 0\n", "AmbiguousBinding_Kd: let q = fl(([2 of n], 1))")]
    [InlineData("guard", "n5n", NestedRanks + "    let q = fu1(((1, 2), 3))\n    return q\n", "NoApplicableOverload_Kd: let q = fu1(((1, 2), 3))")]
    [InlineData("guard", "m1", NestedTwins + "    let g = fv\n    return g(((1, 2), 3))\n", "")]
    [InlineData("guard", "m2", NestedTwins + "    let g = fw\n    return g(((n, 1), 2))\n", "")]
    [InlineData("guard", "m3", NestedTwins + "    let g = fw2\n    return g(((n, 1), 2), 3)\n", "")]
    [InlineData("guard", "m4", NestedTwins + "    let q = fgx(((v, v), 3))\n    let z: bool = q\n    return 0\n", "")]
    [InlineData("guard", "m5", NestedTwins + "    let q = fa3([[1, 2], [3, 4]])\n    let z: bool = q\n    return 0\n", "")]
    [InlineData("guard", "m6", NestedTwins + "    let q = fl3(([2 of n], 1))\n    let z: bool = q\n    return 0\n", "")]
    [InlineData("G746", "m1n", NestedTwins + "    let s = S2.init(1)\n    let q = s.m(((n, 1), 2))\n    return 0\n", "AmbiguousBinding_Kd: let q = s.m(((n, 1), 2))")]
    [InlineData("G746", "m2n", NestedTwins + "    let s = P3.init(((n, 1), 2))\n    return s.k\n", "AmbiguousBinding_Kd: let s = P3.init(((n, 1), 2))")]
    [InlineData("G746", "m3n", NestedTwins + "    let q = fgy(((n, 1), 2))\n    return 0\n", "AmbiguousBinding_Kd: let q = fgy(((n, 1), 2))")]
    [InlineData("G746", "m4n", NestedTwins + "    let q = fa4([[n, m], [n, m]])\n    return 0\n", "AmbiguousBinding_Kd: let q = fa4([[n, m], [n, m]])")]
    [InlineData("guard", "m5n", NestedTwins + "    let q = fgu(((1, 2), 3))\n    return q\n", "NoApplicableOverload_Kd: let q = fgu(((1, 2), 3))")]
    public void ANestedLiteralFitsItsPositionAsAnArgument(string unit, string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines($"{form} [{unit}]", program + "()", records);

    // SPEC 10.4 step 1 and its exception, 10.5.1, 10.8 (PLAN G814): a Tuple or array literal or a join at a candidate's open position is
    // fitted and ranked at the position's open Type. Its closed positions must fit (sh1, sh1j) and are ranked (p1, p1v, p1g, k19, e10l-v,
    // a1, a3f, t-probe); a part held at an atom (an unbound slot that takes it whole, or a projection over one: o5) is ranked whole, and no
    // position within it is compared (k1, z1, tw, k5, nj1); an array literal's length agrees with a length atom (sh2, fj8); a join ranks
    // as one value at every Type, with no positions (p1j, p1jv; gc2-join at a closed Type, PLAN G814-V); a waiting callable at its own F
    // is Exact (ap4, SPEC 10.5.3). A Case payload meets such a projection as an argument does (n-*, PLAN G814-N): open in its subject or in its
    // Contract reference it is no mismatch, and it is judged where a literal default binds T after selection (n-output, SPEC 10.5.1).
    [Theory]
    [InlineData("guard", "k1-d", OpenRanks + "    let q = fk(((n, 1), 2))\n    return 0\n", "AmbiguousBinding_Kd: let q = fk(((n, 1), 2))")]
    [InlineData("guard", "k1-bool", OpenRanks + "    let q = fk(if c => ((n, 1), 2) else => ((m, 3), 4))\n    let z: bool = q\n    return 0\n", "AmbiguousBinding_Kd: let q = fk(if c => ((n, 1), 2) else => ((m, 3), 4))")]
    [InlineData("guard", "k1-int", OpenRanks + "    let q = fk(if c => ((n, 1), 2) else => ((m, 3), 4))\n    let z: i32 = q\n    return z\n", "AmbiguousBinding_Kd: let q = fk(if c => ((n, 1), 2) else => ((m, 3), 4))")]
    [InlineData("guard", "z1", OpenRanks + "    let q = fk((if c => (n, 1) else => (m, 2), v))\n    return 0\n", "AmbiguousBinding_Kd: let q = fk((if c => (n, 1) else => (m, 2), v))")]
    [InlineData("guard", "tw-lit-ctl", OpenRanks + "    let q = ftw(n, (v, 1))\n    let z: bool = q\n    return 0\n", "AmbiguousBinding_Kd: let q = ftw(n, (v, 1))")]
    [InlineData("G814", "p1-bool", OpenRanks + "    let q = g(((v, 1), v), (v, 2))\n    let z: bool = q\n    return 0\n", "AmbiguousBinding_Kd: let q = g(((v, 1), v), (v, 2))")]
    [InlineData("G814", "p1-int", OpenRanks + "    let q = g(((v, 1), v), (v, 2))\n    let z: i32 = q\n    return z\n", "AmbiguousBinding_Kd: let q = g(((v, 1), v), (v, 2))")]
    [InlineData("G814", "p1-deep-bool", OpenRanks + "    let q = g4((((v, 1), v), 2), (v, 2))\n    let z: bool = q\n    return 0\n", "AmbiguousBinding_Kd: let q = g4((((v, 1), v), 2), (v, 2))")]
    [InlineData("G814", "p1v-int", OpenRanks + "    let q = g2(((v, 1), v))\n    let z: i32 = q\n    return z\n", "")]
    [InlineData("G814", "p1v-bool", OpenRanks + "    let q = g2(((v, 1), v))\n    let z: bool = q\n    return 0\n", "TypeMismatch_Kd: let z: bool = q")]
    [InlineData("G814", "p1g-bool", OpenRanks + "    let q = g3(((v, 1), v))\n    let z: bool = q\n    return 0\n", "")]
    [InlineData("guard", "p1j-bool", OpenRanks + "    let q = g(if c => ((v, 1), v) else => ((v, 2), v), (v, 2))\n    let z: bool = q\n    return 0\n", "")]
    [InlineData("guard", "p1jv-int", OpenRanks + "    let q = g2(if c => ((v, 1), v) else => ((v, 2), v))\n    let z: i32 = q\n    return z\n", "AmbiguousBinding_Kd: let q = g2(if c => ((v, 1), v) else => ((v, 2), v))")]
    [InlineData("G814", "sh1-int", OpenRanks + "    let q = h(((v, 1), 5))\n    let z: i32 = q\n    return z\n", "")]
    [InlineData("guard", "sh1-one", OpenRanks + "    let q = h1(((v, 1), 5))\n    let z: bool = q\n    return 0\n", "NoApplicableOverload_Kd: let q = h1(((v, 1), 5))")]
    [InlineData("guard", "sh2-arr-int", OpenRanks + "    let q = fj(([1, 2], 3))\n    let z: i32 = q\n    return z\n", "AmbiguousBinding_Kd: let q = fj(([1, 2], 3))")]
    [InlineData("guard", "sh2-arr-bool", OpenRanks + "    let q = fj(([1, 2], 3))\n    let z: bool = q\n    return 0\n", "AmbiguousBinding_Kd: let q = fj(([1, 2], 3))")]
    [InlineData("G814", "k19-bool", OpenRanks + "    let q = fnr(((v, 1), 3))\n    let z: bool = q\n    return 0\n", "")]
    [InlineData("guard", "k5-deep", OpenRanks + "    let q = fk5((((n, 1), 2), 3))\n    return 0\n", "AmbiguousBinding_Kd: let q = fk5((((n, 1), 2), 3))")]
    [InlineData("guard", "nj1-int", OpenRanks + "    let q = fk5((if c => ((n, 1), 2) else => ((m, 3), 4), 5))\n    let z: i32 = q\n    return z\n", "AmbiguousBinding_Kd: let q = fk5((if c => ((n, 1), 2) else => ((m, 3), 4), 5))")]
    [InlineData("G814", "sh1j-int", OpenRanks + "    let q = h(if c => ((v, 1), 5) else => ((v, 2), 6))\n    let z: i32 = q\n    return z\n", "")]
    [InlineData("guard", "fj8-int", OpenRanks + "    let q = fj8(if c => [1, 2] else => [3, 4])\n    let z: i32 = q\n    return z\n", "AmbiguousBinding_Kd: let q = fj8(if c => [1, 2] else => [3, 4])")]
    [InlineData("guard", "k1-typed-int", OpenRanks + "    let q = fk(((n, 1@i32), 2))\n    let z: i32 = q\n    return z\n", "")]
    [InlineData("guard", "fs-one", OpenRanks + "    let q = fs(((n, 1), 2))\n    let z: bool = q\n    return 0\n", "")]
    [InlineData("guard", "gc2-lit", OpenRanks + "    let q = gc2(((v, 1), v))\n    let z: i32 = q\n    return z\n", "")]
    [InlineData("G814-V", "gc2-join", OpenRanks + "    let q = gc2(if c => ((v, 1), v) else => ((v, 2), v))\n    return 0\n", "AmbiguousBinding_Kd: let q = gc2(if c => ((v, 1), v) else => ((v, 2), v))")]
    [InlineData("guard", "ap4", OpenRanks + "    let q = ap4((inc2, v))\n    let z: bool = q\n    return 0\n", "AmbiguousBinding_Kd: let q = ap4((inc2, v))")]
    [InlineData("guard", "e10l-n", OpenRanks + "    let q = fyl(((v, 1), n, inc))\n    return 0\n", "AmbiguousBinding_Kd: let q = fyl(((v, 1), n, inc))")]
    [InlineData("G814", "e10l-v", OpenRanks + "    let q = fyv(((v, 1), v, inc))\n    let z: i32 = q\n    return z\n", "")]
    [InlineData("G814", "a1-arr", OpenRanks + "    let q = ga([((v, 1), v), ((v, 2), v)], (v, 2))\n    let z: bool = q\n    return 0\n", "AmbiguousBinding_Kd: let q = ga([((v, 1), v), ((v, 2), v)], (v, 2))")]
    [InlineData("guard", "a2-same-arg", OpenRanks + "    let q = g5((((v, 1), v), v))\n    let z: bool = q\n    return 0\n", "AmbiguousBinding_Kd: let q = g5((((v, 1), v), v))")]
    [InlineData("guard", "v2p", OpenRanks + "    let q: Option<(i64, i64)> = fe2(((1, 2), 3))\n    return 0\n", "")]
    [InlineData("guard", "v4-ref-atom", OpenRanks + "    let q = fr((v, 1))\n    let z: bool = q\n    return 0\n", "")]
    [InlineData("G814", "t-probe", OpenRanks + "    let q = take(g6(((v, 1), v), (v, 2)))\n    let z: i32 = q\n    return z\n", "NoApplicableOverload_Kd: let q = take(g6(((v, 1), v), (v, 2)))")]
    [InlineData("guard", "o5", OpenRanks + "    let q = fp((b, 1))\n    return 0\n", "AmbiguousBinding_Kd: let q = fp((b, 1))")]
    [InlineData("G814", "a3f", OpenRanks + "    let q = gr((((v, 1), 2), 0), (v, 2))\n    let z: bool = q\n    return 0\n", "AmbiguousBinding_Kd: let q = gr((((v, 1), 2), 0), (v, 2))")]
    [InlineData("G814", "a3jf", OpenRanks + "    let q = gr((if c => ((v, 1), 2) else => ((v, 2), 3), 0), (v, 2))\n    let z: bool = q\n    return 0\n", "AmbiguousBinding_Kd: let q = gr((if c => ((v, 1), 2) else => ((v, 2), 3), 0), (v, 2))")]
    [InlineData("guard", "ap4tf", OpenRanks + "    let q = ap4t(inc2, (v, 2))\n    let z: bool = q\n    return 0\n", "AmbiguousBinding_Kd: let q = ap4t(inc2, (v, 2))")]
    [InlineData("guard", "v1f", OpenRanks + "    let q = fm3(((1, 2), 3), ((b, b), 4))\n    let z: bool = q\n    return 0\n", "")]
    [InlineData("guard", "v3f", OpenRanks + "    let q = fm2(((b, 1), (2, 3)), (v, 2))\n    let z: bool = q\n    return 0\n", "")]
    [InlineData("guard", "o5j", OpenRanks + "    let q = fp(if c => (b, 1) else => (b, 2))\n    return 0\n", "AmbiguousBinding_Kd: let q = fp(if c => (b, 1) else => (b, 2))")]
    [InlineData("guard", "o5-deep", OpenRanks + "    let q = fpd(((b, 1), 2))\n    return 0\n", "AmbiguousBinding_Kd: let q = fpd(((b, 1), 2))")]
    [InlineData("guard", "o5-bound", OpenRanks + "    let q = fq(Sq.init(), (b, 1))\n    let z: bool = q\n    return 0\n", "")]
    [InlineData("guard", "o5-mixed", OpenRanks + "    let q = fpm((b, 1))\n    return 0\n", "AmbiguousBinding_Kd: let q = fpm((b, 1))")]
    [InlineData("guard", "o5-mkf", OpenRanks + "    let q = fpk2((mk(), 1))\n    return 0\n", "AmbiguousBinding_Kd: let q = fpk2((mk(), 1))")]
    [InlineData("G814-N", "n-some", OpenPayloads + "    let q = fs(.Some(b))\n    return 0\n", "UnboundTypeArgument_Kd: let q = fs(.Some(b))")]
    [InlineData("G814-N", "n-some-ov", OpenPayloads + "    let q = fo(.Some(b))\n    return 0\n", "AmbiguousBinding_Kd: let q = fo(.Some(b))")]
    [InlineData("G814-N", "n-tuple", OpenPayloads + "    let q = ft((.Some(b), 1))\n    return 0\n", "UnboundTypeArgument_Kd: let q = ft((.Some(b), 1))")]
    [InlineData("G814-N", "n-qualifier", OpenPayloads + "    let q = fc(.Some(b), s)\n    return 0\n", "UnboundTypeArgument_Kd: let q = fc(.Some(b), s)")]
    [InlineData("G814-N", "n-qualifier-ov", OpenPayloads + "    let q = fco(.Some(b), s)\n    return 0\n", "AmbiguousBinding_Kd: let q = fco(.Some(b), s)")]
    [InlineData("G814-N", "n-output", OpenPayloads + "    let q = fa(.Some(n), 1)\n    return 0\n", "")]
    [InlineData("G814-N", "n-output-i", OpenPayloads + "    let q = fa(.Some(b), 1)\n    return 0\n", "NoApplicableOverload_Kd: let q = fa(.Some(b), 1)")]
    public void AnOpenLiteralArgumentIsFittedAndRankedAtItsOpenType(string unit, string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines($"{form} [{unit}]", program + "()", records);

    // SPEC 14.9.2 step 3, 10.2.2 item 1, 3.6 (PLAN G3918, G3925): a source that waits for its Type gives no evidence and leaves the evidence of the
    // others as it is, so a reference beside it binds the referent, as it does beside a waiting argument. The selection is one owner value then,
    // whose temporary lives for the call and ends with its statement; one of references alone lends no temporary. SPEC 10.8 Solving (PLAN G3948): the
    // fit of a waiting source bounds the Origin of a slot beside the evidence of the others, as a waiting argument's does.
    [Theory]
    [InlineData("waiting-last", "keep(if c => r else => mkz())", true)]
    [InlineData("waiting-first", "keep(if c => mkz() else => r)", true)]
    [InlineData("nested", "keep(if c => r else => (if d => mkz() else => r))", true)]
    [InlineData("through-do", "keep(do => if c => r else => mkz())", true)]
    [InlineData("beside-a-reference", "keep2(r, if c => r else => mkz())", true)]
    [InlineData("before-a-reference", "keep2(if c => r else => mkz(), r)", true)]
    [InlineData("late", "keep(if c => mkz() else => lent(5))", true)]
    [InlineData("late-first", "keep(if c => lent(5) else => mkz())", true)]
    [InlineData("slot", "pick(r, if c => same(1) else => same(2))", true)]
    [InlineData("slot-first", "pick(if c => same(1) else => same(2), r)", true)]
    [InlineData("slot-nested", "pick(r, if c => (if d => same(1) else => r) else => same(3))", true)]
    [InlineData("slot-do", "pick(r, do => same(1))", true)]
    [InlineData("slot-within", "same(if c => r else => same(1))", true)]
    [InlineData("references", "keep(if c => r else => r)", false)]
    [InlineData("slot-references", "pick(r, if c => r else => r)", false)]
    public void AWaitingSourceLeavesTheEvidenceOfTheOthers(string form, string call, bool temporary)
    {
        CompilationTestHelper.AssertRecordsAtLines(form, WaitingBeside + $"    return look({call})\n()", string.Empty);
        CompilationTestHelper.AssertRecordsAtLines(form, WaitingBeside + $"    let z = {call}\n    return look(z)\n()", temporary ? $"ComparisonLoanConflict_Kd: let z = {call}" : string.Empty);
    }

    // SPEC 10.8 Solving, 15.3.6, 3.6 (PLAN G3958): the typed part of a literal bounds the slot that takes the literal whole, as a typed argument
    // does, so the slot's Origin stays open for the bound of the part that waits: the borrow of that part's temporary, which ends with its statement.
    [Theory]
    [InlineData("array", "fst([r], [same(1)])")]
    [InlineData("selection", "fst(if c => [r] else => [w], [same(1)])")]
    [InlineData("waiting-first", "fst([same(1)], [r])")]
    [InlineData("one-literal", "same([r, same(1)])")]
    [InlineData("tuple-at-a-reference", "referents((r, 1), (same(1), 2))")]
    [InlineData("nested-call", "fst(fst([r], [same(1)]), [w])")]
    public void ALiteralsTypedPartBoundsItsSlotFromAbove(string form, string call)
    {
        CompilationTestHelper.AssertRecordsAtLines(form, SlotBounds + $"    return byv({call})\n()", string.Empty);
        CompilationTestHelper.AssertRecordsAtLines(form, SlotBounds + $"    let z = {call}\n    return byv(z@move)\n()", $"ComparisonLoanConflict_Kd: let z = {call}");
    }

    // SPEC 10.8, 15.3.6 ("a result reverses the bound"; PLAN G3966, G3958, G1862): each position of the declared result bounds the Origin that stands
    // there, beside the arguments: a contravariant one from above, a covariant one from below. The waiting argument's bound is an upper one too, so an Origin
    // that has a lower one keeps the expected Type's, which the argument must outlive, in a call that itself waits the enclosing call's own region. A
    // nested call that is typed by itself is solved first and takes no bound of the enclosing one (15.6.4 step 3). An Origin that nothing bounds before the
    // waiting argument (`omitted-alone`) is the call's region alone, which that argument's Loans enter.
    [Theory]
    [InlineData("upper", "let a: Reader<ref{n}/i32> = reader(.Some(w))", "")]
    [InlineData("lower", "let a: Option<ref{n}/i32> = value(.Some(w))", "UnprovenOriginRelation_Kd: let a: Option<ref{n}/i32> = value(.Some(w))")]
    [InlineData("upper-beside-an-origin", "let a: (Reader<ref{n}/i32>, ref{n}/i32) = beside(.Some(w), n)", "")]
    [InlineData("upper-and-lower", "let a: (Reader<ref{n}/i32>, Option<ref{n}/i32>) = both(.Some(w))", "UnprovenOriginRelation_Kd: let a: (Reader<ref{n}/i32>, Option<ref{n}/i32>) = both(.Some(w))")]
    [InlineData("upper-and-fixed", "let a: Reader<ref{n}/i32> = exact(.Some(i@move))", "")]
    [InlineData("upper-and-fixed-elsewhere", "let a: Reader<ref{n}/i32> = exact(.Some(h@move))", "UnprovenOriginRelation_Kd: let a: Reader<ref{n}/i32> = exact(.Some(h@move))")]
    [InlineData("upper-nested", "let a = take(reader(.Some(w)), n)", "")]
    [InlineData("upper-and-lower-nested", "let a = takeBoth(both(.Some(w)), n)", "")]
    [InlineData("lower-nested", "let a = takeValue(value(.Some(w)), n)", "")]
    [InlineData("upper-at-a-typed-argument", "let o: Option<ref{w}/i32> = .Some(w)\n    let a: Reader<ref{n}/i32> = reader(o)", "")]
    [InlineData("a-bound-of-each-kind", "let a: (Reader<ref{n}/i32>, Option<ref{w and n}/i32>, ref{n}/i32) = three(.Some(w), n)", "")]
    [InlineData("a-bound-of-each-kind-turned", "let a: (Option<ref{w and n}/i32>, Reader<ref{n}/i32>, ref{n}/i32) = turned(.Some(w), n)", "")]
    [InlineData("beside-an-omitted-origin", "let a: (Reader<ref{w and n}/i32>, Reader<ref/i32>) = readers(.Some(w), r)", "")]
    [InlineData("omitted-alone", "var v: i32 = 5\n    let a: Option<ref/i32> = value(.Some(v@ref))\n    _ = byv(a)\n    v = 6", "")]
    [InlineData("omitted-alone-and-lent", "var v: i32 = 5\n    let a: Option<ref/i32> = value(.Some(v@ref))\n    v = 6\n    _ = byv(a)", "ComparisonLoanConflict_Kd: v = 6")]
    [InlineData("no-argument", "let a: (Reader<ref{n}/i32>, Reader<ref{w and n}/i32>) = none()", "")]
    [InlineData("upper-nested-and-given-back", "let a: ref{n}/i32 = given(reader(.Some(w)), n)", "")]
    [InlineData("upper-nested-typed-by-itself", "let a: ref{n}/i32 = given(reader(opt(w)), n)", "UnprovenOriginRelation_Kd: let a: ref{n}/i32 = given(reader(opt(w)), n)")]
    public void EachPositionOfAnExpectedResultGivesItsBound(string form, string statement, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, ResultPlaces + $"    {statement}\n    return 0\n()", records);

    // SPEC 10.8, 15.3.6 (PLAN G3966): a value kept beside a function of it. The function's Type accepts any region and the value outlives the one that the
    // expected Type names, so the slot takes that region; a value that does not outlive it is refused at the argument.
    [Theory]
    [InlineData("either-value", "func of(quiet: bool, main: ref/Log, spare: ref/Log) -> Handler<ref{main and spare}/Log>\n    if quiet\n        return Handler.init(spare, write)\n    return Handler.init(main, write)", "")]
    [InlineData("function", "func of(log: ref/Log, title: ref/string) -> Handler<ref{log and title}/Log> => Handler.init(log, write)", "")]
    [InlineData("method", "struct App {origin l}\n    public let log: ref{l}/Log\n    public func handler(self: ref/Self) -> Handler<ref/Log> => Handler.init(self.log, Logs.show)\ngroup Logs\n    public func show(log: ref/Log) -> i32 => log.name", "")]
    [InlineData("array", "func of(main: ref/Log, spare: ref/Log) -> i32\n    let table: Array<Handler<ref{main and spare}/Log>> = [Handler.init(main, write), Handler.init(spare, write)]\n    return 0", "")]
    [InlineData("argument", "func add(table: uniq/Array<Handler<ref{origin t}/Log>>, log: ref{origin l}/Log)\n    l outlives t\n    let h: Handler<ref{t}/Log> = Handler.init(log, write)\n    table.append(h@move)", "")]
    [InlineData("comparer", "struct Nearer<T>\n    public let pivot: T\n    public let distance: (T, T) -> i32\nfunc nearerTo<T>(pivot: T, distance: (T, T) -> i32) -> Nearer<T> => $abort(\"no\")\nfunc order(logs: ref/Array<Log>, pivot: ref/Log) -> Nearer<ref{logs and pivot}/Log> => nearerTo(pivot, apart)", "")]
    [InlineData("callback", "func job<T>(on: T, run: (T) -> i32) -> ((T) -> i32, T) => (run@move, on@move)\nfunc of(main: ref/Log, spare: ref/Log) -> ((ref{main and spare}/Log) -> i32, ref{main and spare}/Log) => job(main, write)", "")]
    [InlineData("pair", "func any<W>(w: W) -> i32 => 1\nfunc keep<s/T>(x: s/T) -> Handler<s/T> => Handler.init(x@move, any)\nfunc of(log: ref/Log, title: ref/string) -> Handler<ref{log and title}/Log> => keep(log)", "")]
    [InlineData("method-of-a-generic", "struct Store<K>\n    public let key: K\n    public func handler<U>(self: ref/Self, value: U, run: (U) -> i32) -> (Handler<U>, ref{self}/K) => (Handler.init(value@move, run@move), self.key@ref)\nfunc of(s: ref/Store<i32>, a: ref/Log) -> (Handler<ref{a and s}/Log>, ref{s}/i32) => s.handler(a, write)", "")]
    [InlineData("another-value", "func of(main: ref/Log, spare: ref/Log) -> Handler<ref{spare}/Log> => Handler.init(main, write)", "UnprovenOriginRelation_Kd: func of(main: ref/Log, spare: ref/Log) -> Handler<ref{spare}/Log> => Handler.init(main, write)")]
    public void AValueIsKeptBesideAFunctionOfItForTheExpectedRegion(string form, string declarations, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, Handlers + declarations + "\n()", records);

    // SPEC 10.8, 15.3.6, 15.6.4 step 3 (PLAN G3966): a declared result that holds the slot's Type under the callee's own Origin, `ref{arena}/Option<T>`, asks that
    // the slot's Origin outlives it. That fixes nothing in the slot: the waiting argument's Loans enter the slot's region, and the callee's Origin lies within it.
    [Theory]
    [InlineData("value", "let k: ref/Option<ref/Log> = cell(arena, .Some(main))", "")]
    [InlineData("none", "let k: ref/Option<ref/Log> = cell(arena, .None)", "")]
    [InlineData("selection", "let k: ref/Option<ref/Log> = cell(arena, if c => .Some(main) else => .Some(spare))", "")]
    [InlineData("selection-beside-a-value", "let k: ref/Option<ref/Log> = cellOf(arena, main, if c => .Some(spare) else => .None)", "")]
    [InlineData("method", "let k: ref/Option<ref/Log> = arena.put(.Some(main))", "")]
    [InlineData("origin-argument", "let k: Watch<ref/Log> = watch(main, .Some(spare))", "")]
    [InlineData("lent", "let k: ref/Option<ref/Log> = cell(arena, .Some(own@ref))\n    own = Log.init(2)\n    _ = look(k)", "ComparisonLoanConflict_Kd: own = Log.init(2)")]
    public void ACalleesOriginAroundAWaitingSlotLiesWithinItsRegion(string form, string statement, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, Cells + $"    {statement}\n    return own.name\n()", records);

    // SPEC 8.1.2, 10.8, 15.3.6 (PLAN G3966): each place of a declared result bounds the slots beside or below a pair layer too, which has the binder that
    // the argument fixed.
    [Theory]
    [InlineData("owner", "let r: (i64, Option<ref/Log>) = keep(count, .Some(main))", "")]
    [InlineData("borrow", "let r: (ref/i64, Option<ref/Log>) = keep(key, .Some(main))", "")]
    [InlineData("owner-around-the-slot", "let r: Option<ref/Log> = under(count, .Some(main))", "")]
    [InlineData("borrow-around-the-slot", "let r: ref/Option<ref/Log> = under(key, .Some(main))", "")]
    [InlineData("borrow-beside-a-selection", "let r: (ref/i64, Option<ref/Log>) = keepOf(key, main, if c => .Some(spare) else => .None)", "")]
    [InlineData("lent", "let r: (i64, Option<ref/Log>) = keep(count, .Some(own@ref))\n    own = Log.init(2)\n    let kept = r@move", "ComparisonLoanConflict_Kd: own = Log.init(2)")]
    public void AResultsPairLayerHasItsArgumentsBinderBesideASlot(string form, string statement, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, Pairs + $"    {statement}\n    return own.name\n()", records);

    // SPEC 15.3.6 (PLAN G3966; DECISIONS Q157, Q164): the layer around `ref{q}` stands inside the Type argument of the waiting `Box.init(.None)`, so it is an own relation of that Type and gives y no
    // candidate, as a `.None` alone gives it none: w gives y its Origin. A use that asks y to outlive q afterwards is refused there, as w's a is not known to.
    [Theory]
    [InlineData("cell-beside-a-call", "let b: (Option<D{origin y}>, Box<Option<s{y}/ref{q}/i32>>) = (.None, Box.init(.None))\n    let e: Box<Option<s{y}/ref{q}/i32>> = Box.init(.Some(w@move))", "")]
    [InlineData("cell-asked-for-more", "let b: (Option<D{origin y}>, Box<Option<s{y}/ref{q}/i32>>) = (.None, Box.init(.None))\n    let e: Box<Option<s{y}/ref{q}/i32>> = Box.init(.Some(w@move))\n    let k: Box<Option<s{q}/ref{q}/i32>> = e@move", "UnprovenOriginRelation_Kd: let k: Box<Option<s{q}/ref{q}/i32>> = e@move")]
    [InlineData("option-beside-a-call", "let b: (Option<D{origin y}>, Box<Option<s{y}/ref{q}/i32>>) = (.None, Box.init(.None))\n    let e: Option<s{y}/ref{q}/i32> = .Some(w@move)", "")]
    [InlineData("option-asked-for-more", "let b: (Option<D{origin y}>, Box<Option<s{y}/ref{q}/i32>>) = (.None, Box.init(.None))\n    let e: Option<s{y}/ref{q}/i32> = .Some(w@move)\n    let k: Option<s{q}/ref{q}/i32> = e@move", "UnprovenOriginRelation_Kd: let k: Option<s{q}/ref{q}/i32> = e@move")]
    [InlineData("cell", "let b: Option<D{origin y}> = .None\n    let e: Box<Option<s{y}/ref{q}/i32>> = Box.init(.Some(w@move))", "")]
    [InlineData("option-through-a-local", "let b: Option<D{origin y}> = .None\n    let v = Option<s{a}/ref{q}/i32>.Some(w@move)\n    let e: Option<s{y}/ref{q}/i32> = v@move", "")]
    public void AWaitingCallGivesALocalsRegionNoValue(string form, string statements, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, "struct D {origin s}\n    public let v: ref{s}/i32\nstruct Box<X>\n    public let item: X\n    public init(item: X) => self.item = item@move\nfunc f<s/T>(q: ref/i32, w: s{origin a}/ref{q}/i32) -> ()\n    s is owner or uniq\n    " + statements + "\n()", records);

    // SPEC 10.8, 15.3.6 (PLAN G3966): each place of a slot has its own bounds in every solve of the call. The function's per-call Origin stands at the first
    // place, which the waiting part alone bounds from above, and its fixed one at the second.
    [Theory]
    [InlineData("each-place", "om outlives w\n    oc outlives w\n    ol outlives v\n    oo outlives v", "")]
    [InlineData("the-first-place's", "om outlives w\n    ol outlives v\n    oo outlives v", "UnprovenOriginRelation_Kd: return pick(.Some(main), read@move, if c => .Some((count, other)) else => .None)")]
    [InlineData("the-second-place's", "om outlives w\n    oc outlives w\n    ol outlives v", "UnprovenOriginRelation_Kd: return pick(.Some(main), read@move, if c => .Some((count, other)) else => .None)")]
    public void EachPlaceOfAWaitingSlotKeepsItsOwnBounds(string form, string relations, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, Limits + $"    {relations}\n    return pick(.Some(main), read@move, if c => .Some((count, other)) else => .None)\n()", records);

    // SPEC 15.3.6 (PLAN G3966): the functions alone bound the result's slot, by the Origin of their input, which has no candidate before the waiting
    // arguments: both slots share the one region, whose bounds each waiting part gives.
    [Theory]
    [InlineData("two-functions", "let name = nameOr(.Some(main), nameOf, nameOf, .Some(other))\n    return name@follow")]
    [InlineData("two-functions-beside-a-selection", "let name = nameOr(.Some(main), nameOf, nameOf, if c => .Some(other) else => .None)\n    return name@follow")]
    [InlineData("function-in-a-result", "let names: Option<ref/i32> = nameOpt(.Some(main), nameOf, .Some(other))\n    let kept: Option<ref{main and other}/i32> = names@move\n    return 0")]
    [InlineData("function-in-a-cell", "let names: ref/Option<ref/i32> = nameIn(spare, .Some(main), nameOf, .Some(other))\n    return 0")]
    [InlineData("function-in-a-pair", "let named: (ref/i32, ref/Log) = nameBeside(.Some(main), nameOf, if c => .Some(other) else => .None)\n    return 0")]
    public void ASlotThatFunctionsOfAWaitingValueBoundSharesItsRegion(string form, string statements)
        => CompilationTestHelper.AssertRecordsAtLines(form, Names + $"    {statements}\n()", string.Empty);

    // SPEC 10.8, 15.3.6 (PLAN G3966): the waiting constructor's result bounds Z from below by the outer call's own region.
    [Fact]
    public void AWaitingConstructorsResultBoundsItsSlotByTheOuterCallsRegion()
        => CompilationTestHelper.BindSuccess("struct Sf<T, R>\n    public let call: (T) -> R\n    public init(call: (T) -> R) => self.call = call@move\nfunc idw<W>(m: W) -> W => m@move\nfunc mf<W, V>(m: W, o: Sf<W, V>) -> V => o.call(m@move)\n" +
            "func ro<X, Z, R>(f: (X, Sf<Z, R>) -> R, g: Sf<Z, R>, x: X, z: Z, r: R) -> R => f(x@move, g@move)\n" +
            "func g(x: ref{origin a}/i32) -> i32\n    var v: i32 = 5\n    let t = ro(mf, Sf.init(idw), v@ref, x, x)\n    let n = t@follow\n    v = 6\n    return n\n()");

    // SPEC 10.5.3, 10.8, 3.6 (Q-1727): a value of a generic function called in that function's own body has no Type slot to open: the T of its
    // signature is the caller's own, which a waiting argument names as any fixed Type, a typed argument beside it or none.
    [Theory]
    [InlineData("literal", "n: ref/i32, b: Array<T>", "i32", "return f(z@ref, [])", "")]
    [InlineData("case", "n: ref/i32, b: Option<T>", "i32", "return f(z@ref, .None)", "")]
    [InlineData("typed-beside", "n: ref/i32, a: Array<T>, b: Array<T>", "i32", "return f(z@ref, a@move, [])", "")]
    [InlineData("kept", "n: ref{origin e}/i32, b: Array<T>", "ref{e}/i32", "let r = f(5, [])\n    _ = r + 1\n    return n", "ComparisonLoanConflict_Kd: let r = f(5, [])")]
    public void AValueCallOfTheEnclosingGenericFunctionOpensNoTypeSlot(string form, string parameters, string result, string body, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, $"func rec<T>({parameters}) -> {result}\n    let f = rec<T>\n    let z: i32 = 0\n    {body}\n()", records);

    // SPEC 10.8 (each Origin of a slot's solution is its own variable), 15.3.6 (PLAN G4056): the functions alone bound the name's slot, by the Origins of
    // their inputs, so its variable has no value before the waiting arguments and stands in the Type of `.Some(m)`. The other counter gives the first slot
    // a second Type in the later solve, which has more variables then, and none is that one. The result holds the name and the last value, no counter.
    // A signature that a later solve alone brings (the numbered reader) has its variable behind the slots' ones.
    [Theory]
    [InlineData("two-functions", "om od", "pick(a, .Some(b), .Some(m), nameOf, near, .Some(d))", "")]
    [InlineData("two-functions-the-name's", "od", "pick(a, .Some(b), .Some(m), nameOf, near, .Some(d))", "UnprovenOriginRelation_Kd: return r")]
    [InlineData("two-functions-the-last's", "om", "pick(a, .Some(b), .Some(m), nameOf, near, .Some(d))", "UnprovenOriginRelation_Kd: return r")]
    [InlineData("several-places-of-the-first-slot", "om od", "pick((a, b), .Some((b, a)), .Some(m), nameOf, near, .Some(d))", "")]
    [InlineData("a-closure-behind", "om od", "most(a, .Some(b), .Some(m), nameOf, near, func (l) => l.name@ref, .Some(d))", "")]
    [InlineData("a-closure-behind-the-name's", "od", "most(a, .Some(b), .Some(m), nameOf, near, func (l) => l.name@ref, .Some(d))", "UnprovenOriginRelation_Kd: return r")]
    [InlineData("method", "om od", "desk.pick(a, .Some(b), .Some(m), nameOf, near, .Some(d))", "")]
    [InlineData("two-places-of-one-variable-first", "ot od", "pick(a, .Some(b), .Some((m, n, t)), tagOf, tagTo, .Some(d))", "")]
    [InlineData("two-places-of-one-variable-first-the-tag's", "od", "pick(a, .Some(b), .Some((m, n, t)), tagOf, tagTo, .Some(d))", "UnprovenOriginRelation_Kd: return r")]
    [InlineData("a-signature-of-a-later-solve", "om od", "late(.Some(m), nameOf, near, .Some(d), numbered(1, nameOf), .Some(n)).0", "")]
    [InlineData("a-signature-of-a-later-solve-the-last's", "od", "late(.Some(m), nameOf, near, .Some(d), numbered(1, nameOf), .Some(n)).0", "UnprovenOriginRelation_Kd: return r")]
    public void APlaceOfASlotIsOneVariableInEverySolveOfItsCall(string form, string outliving, string call, string records)
    {
        const string declarations = "struct Log\n    public let name: i32\nstruct Tag\n    public let label: i32\n" +
            "func nameOf(log: ref/Log) -> ref/i32 => log.name@ref\nfunc near(log: ref/Log) -> ref/i32 => log.name@ref\n" +
            "func tagOf(p: (ref{origin o}/Log, ref{o}/Log, ref{origin z}/Tag)) -> ref{z}/i32 => p.2.label@ref\n" +
            "func tagTo(p: (ref{origin o}/Log, ref{o}/Log, ref{origin z}/Tag)) -> ref{z}/i32 => p.2.label@ref\n" +
            "func pick<S, T, R>(count: S, other: Option<S>, first: Option<T>, f: (T) -> R, g: (T) -> R, last: Option<R>) -> R => $abort(\"no\")\n" +
            "func most<S, T, R>(count: S, other: Option<S>, first: Option<T>, f: (T) -> R, g: (T) -> R, h: (T) -> R, last: Option<R>) -> R => $abort(\"no\")\n" +
            "func numbered<U>(n: U, f: (ref/Log) -> ref/i32) -> (U, (ref/Log) -> ref/i32) => (n@move, f@move)\n" +
            "func late<T, R, N, V, Q>(first: Option<T>, f: (T) -> R, g: (T) -> R, last: Option<R>, more: (N, (V) -> Q), second: Option<V>) -> (R, Q) => $abort(\"no\")\n" +
            "struct Desk\n    public func pick<S, T, R>(self: ref/Self, count: S, other: Option<S>, first: Option<T>, f: (T) -> R, g: (T) -> R, last: Option<R>) -> R => $abort(\"no\")\n" +
            "func use(desk: ref/Desk, a: ref{origin oa}/i64, b: ref{origin ob}/i64, m: ref{origin om}/Log, n: ref{origin on}/Log, t: ref{origin ot}/Tag, d: ref{origin od}/i32, x: ref{origin w}/i32) -> ref{w}/i32\n";
        var relations = string.Concat(outliving.Split(' ').Select(static x => $"    {x} outlives w\n"));
        var program = declarations + relations + $"    let r = {call}\n    return r\n()";
        CompilationTestHelper.AssertRecordsAtLines(form, program, records);
        Assert.Equal(records.Length == 0 ? 0 : 1, CompilationTestHelper.PublishedErrors(MinimalEmissionTest.Analyze(program)).Length);
    }
}
