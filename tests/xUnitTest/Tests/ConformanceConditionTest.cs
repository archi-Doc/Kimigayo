// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text;
using Xunit;

namespace XunitTest;

// SPEC 8.6.1, 8.8.2, 8.9.2, 15.6.1 (the owner's O-820 (B'), O-829 (D), O-831 (B); PLAN G2242; Binding.ConformanceConditions): the Origin
// conditions that a conformance's associated-Type bindings need belong to the conformance, and each use of it as evidence owes them.
public class ConformanceConditionTest
{
    private const string K = "contract K\n    associate Item\n    func mk(self: ref/Self) -> Self.Item\n    func num(self: ref/Self) -> i32\n";
    private const string Fields = "    public let x: ref/i32 during a\n    public let y: ref/i32 during b\n    public init(x: ref/i32 during a, y: ref/i32 during b)\n        self.x = x\n        self.y = y\n";
    private const string Members = "    public func mk(self: ref/Self) -> Option<ref/(ref/i32 during a) during b>\n        return .None\n    public func num(self: ref/Self) -> i32 => 0\n";

    // S is K needs `a outlives b`: mk's result gives Item its Type, whose layer stores it.
    private const string S = K + "struct S {a, b}\n    Self is K\n    Self is Equatable\n" + Fields + Members + "    public func equals(self: ref/Self, other: ref/Self) -> bool => true\n";
    private const string G = "func g<T>(t: ref/T) -> i32\n    T is K\n    return t.num()\n";
    private const string Gr = "group Gr\n    public func g<T>(t: ref/T) -> i32\n        T is K\n        return t.num()\n";
    private const string Op = "struct Op<T> {o}\n    public let v: ref/T during o\n";
    private const string OnS = "s: ref/S{t}";
    private const string OnOp = "s: ref/Op<S{t}>";
    private const string Pa = "contract PA\n    func pa(self: ref/Self) -> i32\ncontract CA: PA\ncontract CB: PA\nfunc gp<T>(t: ref/T) -> i32\n    T is PA\n    return 0\n";
    private const string Kp = "struct Rf<T> {z}\n    public let d: ref/T during z\ncontract Keep<X>\n    func size(self: ref/Self) -> i32\n";
    private const string Take = "func take<T>(t: ref/T, x: ref/i32 during a, q: ref/i32 during b) -> i32\n    T is Keep<Rf<ref/i32 during a> during b>\n    return t.size()\nfunc outer(x: ref/i32 during m, q: ref/i32 during e) -> i32\n";
    private const string Call = "    let s: H0<ref/i32 during m> during e = H0.init()\n    return take(s@ref, x, q)\n";
    private const string Wr = "contract Z\n    func z(self: ref/Self) -> i32\nfunc gz<T>(t: ref/T) -> i32\n    T is Z\n    return 0\nstruct Wr<W> {w}\n    public let v: ref/W during w\n    Self is Z when W is ";

    // SPEC 8.6.1 "Every use of the conformance as evidence, directly or indirectly": each use owes `p outlives q`, one record at `use` where
    // nothing proves it, and none where the caller states it. `body` begins with its function's further clauses.
    [Theory]
    [InlineData("a bound", S + G, OnS, "    return g(s)\n", "g(s)")]
    [InlineData("a premise passed on", S + G + "func g1<U>(u: ref/U) -> i32\n    U is K\n    return g(u)\n", OnS, "    return g1(s)\n", "g1(s)")] // the generic body owes nothing
    [InlineData("a parent's path", K + "contract J: K\n    func j(self: ref/Self) -> i32\nstruct S {a, b}\n    Self is J\n" + Fields + Members + "    public func j(self: ref/Self) -> i32 => 0\n" + G, OnS, "    return g(s)\n", "g(s)")]
    [InlineData("an inherited conformance", K + "open struct B {a, b}\n    Self is K\n" + Fields + Members + "struct S {a, b}: B{v}\n    origin v.a == a\n    origin v.b == b\n    public init(x: ref/i32 during a, y: ref/i32 during b): base(x, y) => ()\n" + G, OnS, "    return g(s)\n", "g(s)")]
    [InlineData("a conditional conformance", S + G + Op + "    Self is K when T is K\n        associate K.Item is i32\n        public func mk(self: ref/Self) -> i32 => 0\n        public func num(self: ref/Self) -> i32 => 0\n", "s: ref/Op<Op<S{t}>>", "    return g(s)\n", "g(s)")] // through two conditions
    [InlineData("a condition of several atoms", S + "contract H\n    func h(self: ref/Self) -> i32\nstruct Op<T, U> {o}\n    Self is H when T is K, U is K\n        public func h(self: ref/Self) -> i32 => 0\n    public let v: ref/(Option<T>, Option<U>) during o\nfunc gh<T>(t: ref/T) -> i32\n    T is H\n    return 0\n", "x: ref/i32, y: ref/i32, s: ref/Op<S{u}, S{t}>", "    origin u.a == x\n    origin u.b == y\n    origin x outlives y\n    return gh(s)\n", "gh(s)")] // both atoms' evidence publishes
    [InlineData("a conditional member", S + Op + "    public func two(self: ref/Self) -> i32\n        T is K\n        return self.v.num()\n", OnOp, "    return s.two()\n", "s.two()")]
    [InlineData("a conditional Property read", S + "contract H\n    property pr: i32 has get\n" + Op + "    Self is H when T is K\n        public computed pr: i32\n            get() -> i32 => self.v.num()\n", OnOp, "    return s.pr\n", "s.pr")]
    [InlineData("a conditional Property write", S + "contract H\n    property pr: i32 has get, set\n" + Op + "    Self is H when T is K\n        public computed pr: i32\n            get() -> i32 => self.v.num()\n            set(value: i32) -> () => ()\n", "s: uniq/Op<S{t}>", "    s.pr = 1\n    return 0\n", "s.pr")]
    [InlineData("a function taken as a value", S + G, OnS, "    let c = g<S{u}>\n        origin u.a == p\n        origin u.b == q\n    return c(s)\n", "g<S{u}>")] // later calls of the value owe nothing more
    [InlineData("a Callable argument", S + G + "func ap<F, X>(f: F, x: ref/X) -> i32\n    F is Callable<(ref/X) -> i32>\n    return f(x)\n", OnS, "    return ap(g, s)\n", "g")]
    [InlineData("a written projection", S, OnS, "    let w: Option<(S{u}).(K).Item> = .None\n        origin u.a == p\n        origin u.b == q\n    return 0\n", "(S{u}).(K).Item")]
    [InlineData("a loop", S + "struct Cn\n    Self is Iterator\n    public init() => ()\n    public func next(self: uniq/Self) -> Option<i32> => .None\n" + Op + "    Self is IntoIterable when T is K\n        associate IntoIterable.IteratorType is Cn\n        public func intoIterator(self: Self) -> Cn => Cn.init()\n", "s: Op<S{t}>", "    for e in s@move => ()\n    return 0\n", "for e in s@move => ()")]
    [InlineData("an operator", S + Op + "    Self is Addable<i32> when T is K\n        public func added(self: ref/Self, right: ref/i32) -> i32 => 0\n", OnOp, "    return s + 1\n", "s + 1")]
    [InlineData("a composed comparison", S + Op + "    Self is Equatable when T is K\n        public func equals(self: ref/Self, other: ref/Self) -> bool => true\n", "s: ref/(Op<S{t}>, i32)", "    let w = s@follow == s@follow\n    return 0\n", "s@follow == s@follow")]
    [InlineData("an index", S + Op + "    Self is Indexable<i32> when T is K\n        public func index(self: ref/Self, key: ref/i32) -> ref/i32 during self\n            return $abort(\"no\")\n", OnOp, "    let w = s[0]\n    return 0\n", "s[0]")]
    [InlineData("a formatting write", S + Op + "    Self is Utf8Format when T is K\n        public func format(self: ref/Self, writer: uniq/Utf8Writer) -> Result<(), BufferFull> => .Ok(())\n", OnOp, "    Console.writeLine(\"\\(s@follow)\")\n    return 0\n", "\"\\(s@follow)\"")]
    [InlineData("a premise that the reference supplies", S + G + "contract Use<E>\n    E is K\n    func tag(self: ref/Self) -> i32\nstruct Us {a, b}\n    Self is Use<S{v}>\n    origin v.a == a\n    origin v.b == b\n    public let x: ref/i32 during a\n    public let y: ref/i32 during b\n    public func tag(self: ref/Self) -> i32 => 0\nfunc h<T, E>(t: ref/T, e: ref/E) -> i32\n    T is Use<E>\n    return g(e)\n", OnS + ", u: ref/Us{w}", "    origin w.a == p\n    origin w.b == q\n    return h(u, s)\n", "h(u, s)")] // Use<E> has no associated Type of its own
    [InlineData("a requirement on an associated Type", S + G + "contract E\n    associate Elem is K\n    func el(self: ref/Self) -> ref/Self.Elem\nstruct Hd {c, d}\n    Self is E\n    associate E.Elem is S{r}\n        origin r.a == c\n        origin r.b == d\n    public let s: S{r}\n        origin r.a == c\n        origin r.b == d\n    public func el(self: ref/Self) -> ref/S{r}\n        origin r.a == c\n        origin r.b == d\n        return self.s@ref\nfunc ge<T>(t: ref/T) -> i32\n    T is E\n    return g(t.el())\n", OnS + ", h: ref/Hd{w}", "    origin w.c == p\n    origin w.d == q\n    return ge(h)\n", "ge(h)")]
    [InlineData("a parent's associated Type that the child fixes to its own", "contract P\n    associate V\n    func pv(self: ref/Self) -> Self.V\ncontract C: P\n    associate I\n    associate P.V is I\n    func ci(self: ref/Self) -> Self.I\nstruct S {a, b}\n    Self is C\n" + Fields + "    public func pv(self: ref/Self) -> Option<ref/(ref/i32 during a) during b> => $abort(\"no\")\n    public func ci(self: ref/Self) -> Option<ref/(ref/i32 during a) during b> => .None\nfunc gv<T>(t: ref/T) -> i32\n    T is P\n    return 0\n", OnS, "    return gv(s)\n", "gv(s)")]
    [InlineData("the same inside a Type", "contract P\n    associate V\n    func pv(self: ref/Self) -> Self.V\ncontract C: P\n    associate I\n    associate P.V is (I, i32)\n    func ci(self: ref/Self) -> Self.I\nstruct S {a, b}\n    Self is C\n" + Fields + "    public func pv(self: ref/Self) -> (Option<ref/(ref/i32 during a) during b>, i32) => $abort(\"no\")\n    public func ci(self: ref/Self) -> Option<ref/(ref/i32 during a) during b> => .None\nfunc gv<T>(t: ref/T) -> i32\n    T is P\n    return 0\n", OnS, "    return gv(s)\n", "gv(s)")]
    [InlineData("a specification that writes a projection", "contract P\n    associate V\n    func pv(self: ref/Self) -> Self.V\ncontract C\n    associate I\n    func ci(self: ref/Self) -> Self.I\nstruct S {a, b}\n    Self is P\n    Self is C\n    associate P.V is Self.(C).I\n" + Fields + "    public func pv(self: ref/Self) -> Option<ref/(ref/i32 during a) during b> => $abort(\"no\")\n    public func ci(self: ref/Self) -> Option<ref/(ref/i32 during a) during b> => .None\nfunc gv<T>(t: ref/T) -> i32\n    T is P\n    return 0\n", OnS, "    return gv(s)\n", "gv(s)")]
    [InlineData("the library's LendingIterator of an Iterator", "struct S {a, b}\n    Self is Iterator\n" + Fields + "    public func next(self: uniq/Self) -> Option<ref/(ref/i32 during a) during b> => .None\nfunc st<I>(it: uniq/I) -> i32\n    I is LendingIterator\n    let z = it.next()\n    return 0\n", "s: uniq/S{t}", "    return st(s)\n", "st(s)")]
    [InlineData("a Type that a premise identifies", S + "func gd<U>(u: ref/U) -> i32\n    U is K\n    return 0\n", OnS + ", u: ref/U", "    U is S{v}\n    origin v.a == p\n    origin v.b == q\n    return gd(u)\n", "gd(u)", "<U>")]
    [InlineData("a Closure's body", S + G, OnS, "    let c = func [s] () -> i32 => g(s)\n    return c()\n", "g(s)")]
    [InlineData("a written specification", K + "struct S {a, b}\n    Self is K\n    associate K.Item is Option<ref/(ref/i32 during a) during b>\n" + Fields + Members + G, OnS, "    return g(s)\n", "g(s)")] // the conformance's, never S's formation (O-820 (B'))
    public void EveryUseOfAConformanceOwesItsOriginConditions(string form, string declarations, string inputs, string body, string use, string slots = "")
    {
        foreach (var given in new[] { false, true })
        {
            var head = new StringBuilder(declarations).Append("func k").Append(slots).Append("(p: ref/i32, q: ref/i32, ").Append(inputs).Append(") -> i32\n    origin t.a == p\n    origin t.b == q\n");
            if (given)
            {
                head.Append("    origin p outlives q\n");
            }

            OriginRelationDiagnosticTest.AssertRecords(form, head.Append(body).ToString(), given ? string.Empty : $"UnprovenOriginRelation_Kd {use}", null);
        }
    }

    // SPEC 8.6.3, 15.3.3, 15.6.1 (owner O-866 (A), 12-17; PLAN G1459; fix1 trace-int F-INT2): an instance's evidence rests on its
    // declaration's Constraints alone. Its Origin clauses and formation rows are each use's obligations and decide no conformance, so a
    // closed Self's witness (`Op<S{t}>` is Addable when S{t} is K) is found in any scope; only S's conformance owes `p outlives q`.
    [Theory]
    [InlineData("f2-s1-v", "contract K\n    associate Item\n    func mk(self: ref/Self) -> Self.Item\n    func num(self: ref/Self) -> i32\nstruct S {a}\n    Self is K\n    public let x: ref/i32 during a\n    public func mk(self: ref/Self) -> i32 => 0\n    public func num(self: ref/Self) -> i32 => 0\nstruct Op<T> {o}\n    public let v: ref/T during o\n    Self is Addable<i32> when T is K\n        public func added(self: ref/Self, right: ref/i32) -> i32 => 0\nfunc k(p: ref/i32, s: ref/Op<S{t}>) -> i32\n    origin t.a == p\n    return s + 1\n", "")] // f2-s1-v (V): S {a}, no Origin condition
    [InlineData("f2-two-v", "contract K\n    func num(self: ref/Self) -> i32\nstruct S {a}\n    Self is K\n    public let x: ref/i32 during a\n    public func num(self: ref/Self) -> i32 => 0\nstruct Op<T> {o}\n    public let v: ref/T during o\n    Self is Addable<i32> when T is K\n        public func added(self: ref/Self, right: ref/i32) -> i32 => 0\nfunc k(p: ref/i32, q: ref/i32, s: ref/Op<S{t}>{w}) -> i32\n    origin t.a == p\n    origin w.o == q\n    origin p outlives q\n    return s + 1\n", "")] // f2-two-v (V): the row stated by k
    [InlineData("f2-gen-v", "contract K\n    func num(self: ref/Self) -> i32\nstruct S {a}\n    Self is K\n    public let x: ref/i32 during a\n    public func num(self: ref/Self) -> i32 => 0\nstruct Op<T> {o}\n    public let v: ref/T during o\n    Self is Addable<i32> when T is K\n        public func added(self: ref/Self, right: ref/i32) -> i32 => 0\nfunc h<U>(s: ref/Op<U>) -> i32\n    U is K\n    return s + 1\nfunc k(p: ref/i32, s: ref/Op<S{t}>) -> i32\n    origin t.a == p\n    return h(s)\n", "")] // f2-gen-v (V): an instance h<S{t}>
    [InlineData("f2-od-v", "contract K\n    func num(self: ref/Self) -> i32\nstruct S {a}\n    Self is K\n    public let x: ref/i32 during a\n    public func num(self: ref/Self) -> i32 => 0\nstruct Od<T> {o, c}\n    origin c outlives o\n    public let r: ref/i32 during o\n    public let e: ref/i32 during c\n    public let v: Option<T>\n    Self is Addable<i32> when T is K\n        public func added(self: ref/Self, right: ref/i32) -> i32 => 0\nfunc k(p: ref/i32, q: ref/i32, s: ref/Od<S{t}>{w}) -> i32\n    origin t.a == p\n    origin w.o == q\n    origin w.c == p\n    return s + 1\n", "")] // f2-od-v (V): a declared clause of a generic Type (dev CheckFaulted_Kd)
    [InlineData("f2-op-i", "contract K\n    associate Item\n    func mk(self: ref/Self) -> Self.Item\n    func num(self: ref/Self) -> i32\nstruct S {a, b}\n    Self is K\n    Self is Equatable\n    public let x: ref/i32 during a\n    public let y: ref/i32 during b\n    public init(x: ref/i32 during a, y: ref/i32 during b)\n        self.x = x\n        self.y = y\n    public func mk(self: ref/Self) -> Option<ref/(ref/i32 during a) during b>\n        return .None\n    public func num(self: ref/Self) -> i32 => 0\n    public func equals(self: ref/Self, other: ref/Self) -> bool => true\nstruct Op<T> {o}\n    public let v: ref/T during o\n    Self is Addable<i32> when T is K\n        public func added(self: ref/Self, right: ref/i32) -> i32 => 0\nfunc k(p: ref/i32, q: ref/i32, s: ref/Op<S{t}>) -> i32\n    origin t.a == p\n    origin t.b == q\n    return s + 1\n", "UnprovenOriginRelation_Kd s + 1")] // f2-op-i (I): S{t} is K owes p outlives q
    [InlineData("f2-call-i", "contract K\n    associate Item\n    func mk(self: ref/Self) -> Self.Item\n    func num(self: ref/Self) -> i32\nstruct S {a, b}\n    Self is K\n    Self is Equatable\n    public let x: ref/i32 during a\n    public let y: ref/i32 during b\n    public init(x: ref/i32 during a, y: ref/i32 during b)\n        self.x = x\n        self.y = y\n    public func mk(self: ref/Self) -> Option<ref/(ref/i32 during a) during b>\n        return .None\n    public func num(self: ref/Self) -> i32 => 0\n    public func equals(self: ref/Self, other: ref/Self) -> bool => true\nstruct Op<T> {o}\n    public let v: ref/T during o\n    Self is Addable<i32> when T is K\n        public func added(self: ref/Self, right: ref/i32) -> i32 => 0\nfunc k(p: ref/i32, q: ref/i32, s: ref/Op<S{t}>) -> i32\n    origin t.a == p\n    origin t.b == q\n    return s.added(1@ref)\n", "UnprovenOriginRelation_Kd s.added(1@ref)")] // f2-call-i (I): the same by name
    public void AnInstancesOriginClausesDecideNoConformance(string form, string source, string records)
        => OriginRelationDiagnosticTest.AssertRecords(form, source, records, null);

    // SPEC 8.2.3, 8.3.2: U and S{t} are one Type in k, so its premise `U is K` is the evidence for Wr's `when` premise `S{t} is K`, which
    // owes nothing there (its caller does); without it, S's conformance is and owes `p outlives q`.
    [Fact]
    public void AUsePremiseProvesAClosedAtomBelowAWhen()
    {
        foreach (var premise in new[] { false, true })
        {
            var source = S + Wr + "K\n        public func z(self: ref/Self) -> i32 => 0\nfunc k<U>(p: ref/i32, q: ref/i32, s: ref/Wr<S{t}>, u: ref/U) -> i32\n    U is S{v}\n    origin v.a == p\n    origin v.b == q\n" +
                (premise ? "    U is K\n" : string.Empty) + "    origin t.a == p\n    origin t.b == q\n    return gz(s)\n";
            OriginRelationDiagnosticTest.AssertRecords($"U is K: {premise}", source, premise ? string.Empty : "UnprovenOriginRelation_Kd gz(s)", null);
        }
    }

    // SPEC 8.9.2 (O-829 (D)): CA and CB are two paths to PA, under the conditions `first` and `second` on T, U and V, whose conformances to K
    // need `p outlives q`, `x outlives y` and `z outlives w`. A path with nothing left to prove leaves nothing owed; else every path's
    // remaining conditions are owed. The order of the paths decides nothing.
    [Theory]
    [InlineData("T is Equatable", "T is K", "", "")]
    [InlineData("T is K", "T is K", "", "pq")]
    [InlineData("T is K", "T is K", "pq", "")]
    [InlineData("T is K", "U is K", "", "pq xy")]
    [InlineData("T is K", "U is K", "pq", "")]
    [InlineData("T is K", "U is K", "xy", "")]
    [InlineData("T is K", "U is K", "zw", "pq xy")]
    [InlineData("T is K", "T is K, U is K", "", "pq xy")]
    [InlineData("T is K", "T is K, U is K", "pq", "")]
    [InlineData("T is K", "T is K, U is K", "xy", "pq")]
    [InlineData("T is K, U is K", "U is K, V is K", "", "pq xy zw")]
    [InlineData("T is K, U is K", "U is K, V is K", "xy", "pq zw")]
    [InlineData("T is K, U is K", "U is K, V is K", "pq xy", "")]
    [InlineData("T is K, U is K", "U is K, V is K", "xy zw", "")]
    public void SeveralPathsOweWhatNoPathHasProven(string first, string second, string given, string owed)
    {
        foreach (var (a, b) in new[] { (first, second), (second, first) })
        {
            var source = new StringBuilder(S + Pa).Append("struct Op<T, U, V> {o}\n    Self is CA when ").Append(a).Append("\n    Self is CB when ").Append(b)
                .Append("\n    public let v: ref/(Option<T>, Option<U>, Option<V>) during o\n    public func pa(self: ref/Self) -> i32 => 0\n")
                .Append("func k(p: ref/i32, q: ref/i32, x: ref/i32, y: ref/i32, z: ref/i32, w: ref/i32, s: ref/Op<S{t}, S{u}, S{v}>) -> i32\n")
                .Append("    origin t.a == p\n    origin t.b == q\n    origin u.a == x\n    origin u.b == y\n    origin v.a == z\n    origin v.b == w\n");
            foreach (var relation in given.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                source.Append("    origin ").Append(relation[0]).Append(" outlives ").Append(relation[1]).Append('\n');
            }

            var count = owed.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
            OriginRelationDiagnosticTest.AssertRecords($"{a} | {b} | {given}", source.Append("    return gp(s)\n").ToString(), string.Join("; ", Enumerable.Repeat("UnprovenOriginRelation_Kd gp(s)", count)), null);
        }
    }

    // SPEC 8.9.2 inside the evidence for a `when` premise: Wr<W> is Z when W is PA, and Op reaches PA by CA (`p outlives q`) and by CB
    // (`x outlives y`). A path with nothing left leaves nothing owed, whatever the order.
    [Theory]
    [InlineData("", "pq xy")]
    [InlineData("pq", "")]
    [InlineData("xy", "")]
    public void APremisesEvidenceOwesWhatNoPathHasProven(string given, string owed)
    {
        foreach (var paths in new[] { "    Self is CA when T is K\n    Self is CB when U is K\n", "    Self is CB when U is K\n    Self is CA when T is K\n" })
        {
            var source = new StringBuilder(S + Pa + Wr + "PA\n        public func z(self: ref/Self) -> i32 => 0\nstruct Op<T, U> {o}\n").Append(paths)
                .Append("    public let v: ref/(Option<T>, Option<U>) during o\n    public func pa(self: ref/Self) -> i32 => 0\n")
                .Append("func k(p: ref/i32, q: ref/i32, x: ref/i32, y: ref/i32, s: ref/Wr<Op<S{t}, S{u}>>) -> i32\n    origin t.a == p\n    origin t.b == q\n    origin u.a == x\n    origin u.b == y\n");
            foreach (var relation in given.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                source.Append("    origin ").Append(relation[0]).Append(" outlives ").Append(relation[1]).Append('\n');
            }

            var count = owed.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
            OriginRelationDiagnosticTest.AssertRecords($"{paths} | {given}", source.Append("    return gz(s)\n").ToString(), string.Join("; ", Enumerable.Repeat("UnprovenOriginRelation_Kd gz(s)", count)), null);
        }
    }

    // O-829 (D) point 2, SPEC 15.6.5: a fixed Origin contains every point of the body, so `p outlives n` for a Borrow of a local needs no premise
    // and constrains nothing: that path has none left. The relation of two local Borrows constrains the body's Loans, so it is left.
    [Theory]
    [InlineData("p, n@ref", "")]
    [InlineData("n@ref, m@ref", "UnprovenOriginRelation_Kd gp(s@ref)")]
    [InlineData("p, q", "UnprovenOriginRelation_Kd gp(s@ref); UnprovenOriginRelation_Kd gp(s@ref)")]
    public void WhatHoldsInEveryBodyIsNoCondition(string first, string records)
    {
        foreach (var paths in new[] { "    Self is CA when T is K\n    Self is CB when U is K\n", "    Self is CB when U is K\n    Self is CA when T is K\n" })
        {
            var source = S + Pa + "struct Op<T, U> {o}\n" + paths + "    public let v: ref/(Option<T>, Option<U>) during o\n    public init(v: ref/(Option<T>, Option<U>) during o) => self.v = v\n" +
                "    public func pa(self: ref/Self) -> i32 => 0\nfunc k(p: ref/i32, q: ref/i32, x: ref/i32, y: ref/i32) -> i32\n    let n: i32 = 1\n    let m: i32 = 1\n" +
                $"    let e: (Option<S>, Option<S>) = (.Some(S.init({first})), .Some(S.init(x, y)))\n    let s = Op<S, S>.init(e@ref)\n    return gp(s@ref)\n";
            OriginRelationDiagnosticTest.AssertRecords($"{first} | {paths}", source, records, null);
        }
    }

    // SPEC 8.3.3, 8.9.2: a path that rests on the evidence that it is to give is none, whatever the order: CB's condition holds because
    // `Op<S> is PA` does, which is CA's. A supply that grows along such a path (`Op<Op<Op<T>>>` from `T`) ends.
    [Theory]
    [InlineData("    Self is Dep<Op<S{v}>>\n    origin v.a == a\n    origin v.b == b\n", "Op<T>", "", "Op<S{t}>")]
    [InlineData("", "Op<Op<T>>", "    Self is Dep<Op<Op<Op<T>>>> when T is K\n    Self is K when T is K\n        associate K.Item is i32\n        public func mk(self: ref/Self) -> i32 => 0\n        public func num(self: ref/Self) -> i32 => 0\n", "Op<Op<S{t}>>")]
    public void APathThatRestsOnItselfIsNone(string ofS, string supplied, string ofOp, string input)
    {
        foreach (var given in new[] { false, true })
        {
            foreach (var order in new[] { false, true })
            {
                var (a, b) = ("    Self is CA when T is K\n", $"    Self is CB when T is Dep<{supplied}>\n");
                var source = S.Replace("    Self is Equatable\n", "    Self is Equatable\n" + ofS, StringComparison.Ordinal) + Pa + "contract Dep<E>\n    E is PA\nstruct Op<T>\n" + (order ? a + b : b + a) + ofOp +
                    "    public let v: Option<T>\n    public init() => self.v = .None\n    public func pa(self: ref/Self) -> i32 => 0\n" +
                    $"func k(p: ref/i32, q: ref/i32, s: ref/{input}) -> i32\n    origin t.a == p\n    origin t.b == q\n" + (given ? "    origin p outlives q\n" : string.Empty) + "    return gp(s)\n";
                OriginRelationDiagnosticTest.AssertRecords($"{supplied} | {order}", source, given ? string.Empty : "UnprovenOriginRelation_Kd gp(s)", null);
            }
        }
    }

    // SPEC 8.9.2, 8.3.2 (G2389): the evidence walk over a `when` chain is linear in its depth. Op reaches PA by CA, with nothing left, and by
    // CB when T is PA, the next level; a closed atom n levels deep (k) and a generic one whose last level a premise proves (h), in both
    // orders: the walk stops at CA or reads the chain's paths once (EvidencePathWork).
    [Fact]
    public void TheEvidenceWalkIsLinearInAWhenChain()
    {
        foreach (var paths in new[] { "    Self is CA\n    Self is CB when T is PA\n", "    Self is CB when T is PA\n    Self is CA\n" })
        {
            long[] work = [.. new[] { 8, 16, 32, 64 }.Select(n => Work(paths, n))];
            Assert.True(work[0] > 0 && MirBorrowsTest.Grows(work[..3], 2) && MirBorrowsTest.Grows(work[1..], 2), $"{paths}: {string.Join(' ', work)}");
        }

        static long Work(string paths, int n)
        {
            string Nest(string inner) => string.Concat(Enumerable.Repeat("Op<", n)) + inner + new string('>', n);
            var c = CompilationTestHelper.ParseSuccess(S + Pa + "struct Op<T> {o}\n" + paths + "    public let v: ref/T during o\n    public func pa(self: ref/Self) -> i32 => 0\n" +
                $"func k(p: ref/i32, q: ref/i32, s: ref/{Nest("S{t}")}) -> i32\n    origin t.a == p\n    origin t.b == q\n    return gp(s)\nfunc h<U>(u: ref/{Nest("U")}) -> i32\n    U is PA\n    return gp(u)\n");
            Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
            return c.Binding.EvidencePathWork;
        }
    }

    // SPEC 10.8, 15.6.1 (O-831 (B)): a conformance's conditions are checked against the Type argument that ordinary inference gave and never
    // shorten it: g5's T takes b from q and r, use's from q alone, also beside an argument that waits for T.
    [Theory]
    [InlineData("", true, true)]
    [InlineData("    origin p outlives q\n", false, false)]
    [InlineData("    origin p outlives r\n", true, false)]
    public void AConditionNeverBoundsTheSolve(string given, bool one, bool two)
    {
        const string declarations = S + "func use<T>(t: ref/T) -> i32\n    T is K\n    return 0\nfunc g5<T>(t: ref/T, u: ref/T) -> i32\n    T is K\n    return 0\nfunc g2<T>(t: ref/T, f: (ref/T) -> i32) -> i32\n    T is K\n    return f(t)\n" +
            "func k(p: ref/i32, q: ref/i32, r: ref/i32, s: ref/S{t}, z: ref/S{v}) -> i32\n    origin t.a == p\n    origin t.b == q\n    origin v.a == p\n    origin v.b == r\n";
        OriginRelationDiagnosticTest.AssertRecords("use(s)", declarations + given + "    return use(s)\n", one ? "UnprovenOriginRelation_Kd use(s)" : string.Empty, null);
        OriginRelationDiagnosticTest.AssertRecords("g2(s, x)", declarations + given + "    return g2(s, func (x) => 0)\n", one ? "UnprovenOriginRelation_Kd g2(s, func (x) => 0)" : string.Empty, null);
        OriginRelationDiagnosticTest.AssertRecords("g5(s, z)", declarations + given + "    return g5(s, z)\n", two ? "UnprovenOriginRelation_Kd g5(s, z)" : string.Empty, null);
    }

    // SPEC 8.6.1: what uses no evidence owes nothing: the Type alone, its own member, a candidate that is not selected, a disjunction, whose
    // callee can read no binding, and a conformance whose condition does not hold. A member gets no premise from the conformance, so it owes what it uses.
    [Theory]
    [InlineData("the Type", S, "    let w: Option<S{u}> = .None\n        origin u.a == p\n        origin u.b == q\n    return 0\n", "")]
    [InlineData("its own member", S, "    return s.num()\n", "")]
    [InlineData("an unselected candidate", S + G + "func g(t: ref/S{u}) -> i32 => 0\n", "    return g(s)\n", "")]
    [InlineData("a family's requirement", S + "contract E\n    associate El(step) is K for ref/Self during step\nstruct H {c}\n    Self is E\n    associate E.El(step) is S{r}\n        origin r.a == c\n        origin r.b == step\n    public let x: ref/i32 during c\nfunc ge<T>(t: ref/T) -> i32\n    T is E\n    return 0\nfunc u(h: ref/H) -> i32 => ge(h)\n", "    return 0\n", "")] // SPEC 8.5.4: `c outlives step` is the specification's, which has `ref/Self during step`.
    [InlineData("a disjunction", S + "func d<T>(t: ref/T) -> i32\n    T is K or Owned\n    return 0\n", "    return d(s)\n", "")]
    [InlineData("a member of the Type", S + Gr + "struct L {a, b}\n    Self is K\n" + Fields + Members + "    public func me(self: ref/Self) -> i32 => Gr.g(self)\n", "    return 0\n", "UnprovenOriginRelation_Kd Gr.g(self)")]
    [InlineData("a member of a Type that states it", S + Gr + "struct L {a, b}\n    Self is K\n    origin a outlives b\n" + Fields + Members + "    public func me(self: ref/Self) -> i32 => Gr.g(self)\n", "    return 0\n", "")]
    public void WhatUsesNoEvidenceOwesNothing(string form, string declarations, string body, string records)
        => OriginRelationDiagnosticTest.AssertRecords(form, declarations + "func k(p: ref/i32, q: ref/i32, s: ref/S{t}) -> i32\n    origin t.a == p\n    origin t.b == q\n" + body, records, null);

    // SPEC 8.6.1 (O-833 (A), O-820 (B'); PLAN G2242 (7); DECISIONS R7-M<g2242c2>): the Origin conditions of a conformance's bound Contract
    // reference, its Type arguments', are the conformance's column and owed at each use, a fixed one as an abstract Type's owned atom: the
    // reference judges none of them, and a use that cannot prove one is refused at the call (conf-nog-v and conf-ref2-v, V, refused at the
    // reference before G2242's second commit).
    [Theory]
    [InlineData("conf-v", "struct H0<Y> {c}\n    Self is Keep<Rf<Y> during c>\n", "", "")]
    [InlineData("conf-opt-v", "struct H0<Y> {c}\n    Self is Keep<Option<Rf<Y> during c>>\n", "", "")]
    [InlineData("conf-ref-v", "struct H0<Y> {c}\n    Self is Keep<ref/Y during c>\n", "", "")]
    [InlineData("conf-use-v", "struct H0<Y> {c}\n    Self is Keep<Rf<Y> during c>\n", Take + "    origin m outlives e\n" + Call, "")]
    [InlineData("conf-use-i", "struct H0<Y> {c}\n    Self is Keep<Rf<Y> during c>\n", Take + Call, "UnprovenOriginRelation_Kd take(s@ref, x, q)")]
    [InlineData("conf-nog-v", "struct H1 {x, c}\n    Self is Keep<Rf<ref/i32 during x> during c>\n", "", "")]
    [InlineData("conf-ref2-v", "struct H1 {x, c}\n    Self is Keep<ref/(ref/i32 during x) during c>\n", "", "")]
    public void ABoundReferencesConditionsAreOwedAtEachUse(string form, string conformance, string use, string records)
        => OriginRelationDiagnosticTest.AssertRecords(form, Kp + conformance + "    public init() => ()\n    public func size(self: ref/Self) -> i32 => 0\n" + use, records, null);

    // SPEC 8.5.4, 8.6.1 (O-820 (B'); M's o757 ruling 31's g79 guard at its use, PLAN G2242): a family specification's row that names no
    // parameter of the family, the uniq case's `U outlives static`, belongs to the conformance, so forming H owes nothing (g79-uniq-v) and
    // each use of `H<uniq/i32, ref/string during c> is Peek` owes it (`g2242/c2/p/g79-use-i`, I; `g79-use-v`, V; labelled before their run).
    [Theory]
    [InlineData("g79-use-i", "c", "UnprovenOriginRelation_Kd gp(h)")]
    [InlineData("g79-use-v", "static", "")]
    public void AFamilysRowNamingNoParameterOfItIsOwedAtEachUse(string form, string origin, string records)
        => OriginRelationDiagnosticTest.AssertRecords(form, "contract Peek\n    associate Item(a) for ref/Self during a\nstruct H<s/T, U>\n    s is owner or uniq\n    Self is Peek\n    associate Peek.Item(a) is s/U during static\n    var item: s/T\nfunc gp<P>(p: ref/P) -> i32\n    P is Peek\n    return 0\nfunc f(h: ref/H<uniq/i32 during d, ref/string during " + origin + ">) -> i32\n    return gp(h)\n", records, null);

    // SPEC 8.6.1, 11.6 (PLAN G2242, G2426): an inferred stored Property's initializer binds with its header, which the publication's own
    // inputs may demand, so before the pass publishes its conformances' conditions; what it owes is owed at the publication, as in any body
    // (`g2242/c2/p/sp-fld-i`, I, accepted on dev 4bb46f279; `sp-fld-v`, V; labelled before their cells).
    [Theory]
    [InlineData("sp-fld-i", "p", "UnprovenOriginRelation_Kd A.tag<S during p>()")]
    [InlineData("sp-fld-v", "static", "")]
    public void AnInferredPropertysInitializerOwesTheConditionsItUses(string form, string origin, string records)
        => OriginRelationDiagnosticTest.AssertRecords(form, "contract K\n    associate Item\n    func mk(self: ref/Self) -> Self.Item\nstruct S {a}\n    Self is K\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n    public func mk(self: ref/Self) -> Option<ref/(ref/i32 during a) during static>\n        return .None\ngroup A\n    public func tag<T>() -> i32\n        T is K\n        return 0\nstruct H {p}\n    public let r: ref/i32 during p\n    public let n = A.tag<S during " + origin + ">()\n    public init(r: ref/i32 during p) => self.r = r\n", records, null);
}
