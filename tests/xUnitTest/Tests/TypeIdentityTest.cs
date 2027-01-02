// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

/// <summary>SPEC 8.2, 8.8.1, 8.3: an available Type-identity premise `X is U` makes X and U one Type in its scope, a
/// function body or a conditional conformance's block, by substitution.</summary>
public partial class TypeIdentityTest
{
    private const string Pair =
        "contract Pick\n    func pick(self: ref/Self) -> bool\n" +
        "struct Pair<S is PrimitiveInteger, E is PrimitiveInteger>\n    let a: S\n    let b: E\n" +
        "    public init(a: S, b: E)\n        self.a = a\n        self.b = b\n" +
        "    Self is Pick when E is S\n        public func pick(self: ref/Self) -> bool\n            return self.a < self.b\n";

    private const string Uses =
        "func same<A, B is A>(a: A, b: B) -> A\n    return b@move\n" +
        "func check<P is Pick>(p: ref/P) -> bool\n    return p.pick()\n" +
        "let p = Pair<i32, i32>.init(1, 2)\n" +
        "require p.pick() and check(p@ref) and same(3, 4) == 4 else => $abort(\"identity\")\nConsole.writeLine(\"ok\")";

    private const string Getter = "contract Getter\n    func get(self: ref/Self) -> i32\n";

    [Theory]
    [InlineData("func same<A, B is A>(a: A, b: B) -> A\n    return b@move")]
    [InlineData("func same<A, B is A>(a: A, b: B) -> A\n    let x: A = b@move\n    return x@move")]
    [InlineData("func same<A, B is A>(a: A, b: B) -> B\n    let y: B = a@move\n    return y@move")]
    [InlineData("func less<A is PrimitiveInteger, B is A>(a: A, b: B) -> bool\n    return a < b")]
    [InlineData("func take<T>(x: T, y: T) -> () => ()\nfunc pass<A is Copy, B is A>(a: A, b: B) -> ()\n    take(a, b)")]
    [InlineData("func same<A is B, B is A>(b: B) -> A\n    return b@move")]
    [InlineData("func same<A is B and C, B, C>(b: B) -> C\n    return b@move")]
    [InlineData("func less<A is B and C, B, C is PrimitiveInteger>(b: B, c: C) -> bool\n    return b < c")]
    [InlineData("func less<A is C and B, B is PrimitiveInteger, C>(b: B, c: C) -> bool\n    return b < c")]
    [InlineData("func same<A is B and C, B, C>(b: Array<B>) -> Array<C>\n    return b@move")]
    // R7-C3 (F's C2 ruling 276 (1)): a nested callee's signature names the enclosing parameters, Types of the call's view, so its
    // parameter meets the formed argument in their class's form (Infer; MirBorrowsTest's nestOuterIdBad is the MIR twin).
    [InlineData("func nest<T is U, U>(t: T)\n    func g(y: (U, i32)) -> ()\n        return\n    g((t@move, 1))")]
    [InlineData("func nest<T is U, U, S>(wr: (uniq/S, (U, raw/u8)) -> ())\n    func g(set: (uniq/S, (U, raw/u8)) -> ()) -> ()\n        return\n    g(wr@move)")]
    public void PremiseMakesOneTypeInItsFunction(string source)
    {
        var c = MinimalEmissionTest.Analyze(source + "\n()");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.True(c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
    }

    // SPEC 8.2.3, 3.4.3, 8.5.2, 8.6.4: `U is S` makes S one Type with U, so name lookup on S reads U's Contracts (identity Constraints
    // provide declarations): beside S's own premise a second same-named associated Type or requirement is ambiguous (r18, r21: accepted
    // before R7-C2c2 c2-3a's name discovery read Enumerate's rows), whichever side the identity names first (r19) and for two
    // instances of one generic Contract (n-r18-other-n: SPEC 8.5.1); alone U's requirement is S's (x1, the counterpart).
    [Theory]
    [InlineData("contract Named2\n    associate Element\nfunc g<S is Named2, U is Indexable<isize> and S>(items: ref/S, e: ref/S.Element) -> i32\n    return 0", "AmbiguousBinding_Kd")]
    [InlineData(Getter + "contract Getter2\n    func get(self: ref/Self) -> i32\nfunc g<S is Getter2, U is Getter and S>(v: ref/S) -> i32\n    return v.get()", "AmbiguousBinding_Kd")]
    [InlineData(Getter + "func g<S, U is Getter and S>(v: ref/S) -> i32\n    return v.get()", "")]
    [InlineData("contract Named2\n    associate Element\nfunc g<S is U and Named2, U is Indexable<isize>>(items: ref/S, e: ref/S.Element) -> i32\n    return 0", "AmbiguousBinding_Kd")]
    [InlineData("func g<S is Indexable<i32>, U is Indexable<isize> and S>(items: ref/S, e: ref/S.Element) -> i32\n    return 0", "AmbiguousBinding_Kd")]
    public void NameLookupReadsTheIdenticalTypesContracts(string source, string codes)
    {
        var c = MinimalEmissionTest.Check(source + "\n()");
        Assert.Equal(codes, string.Join(" ", TestDiagnostics.Of(c).Select(static x => x.Code)));
    }

    // PLAN G881 (SPEC 8.2.3, 8.3.2): a premise's supply along a projection's chain is evidence for every Type identical with the
    // projection, however deep and whatever the identity's side or order, so `need(u)` proves `U is Inner` at one, two and three
    // links, through a chain of one-link identities and where the class key is a shallower projection (nkp). Fails on 0d79855e3
    // (ContractSolver's row (5) missing; `UnprovenConstraint_Kd`): m2r, m2ro, m3r, mchr, the identities written with U last (with U
    // first the proof reads the projection itself). Each invalid twin reaches Inner0, not Inner.
    [Theory]
    [InlineData("m1", "U", "T is Outer1, V, U is T.(Outer1).Next", "", "")]
    [InlineData("m1r", "U", "T is Outer1, V, U", "T.(Outer1).Next is U", "")]
    [InlineData("m2", "U", "T is Outer3, V, U is T.(Outer3).Next.(Mid).Next", "", "")]
    [InlineData("m2r", "U", "T is Outer3, V, U", "T.(Outer3).Next.(Mid).Next is U", "")]
    [InlineData("m2ro", "U", "U, V, T is Outer3", "T.(Outer3).Next.(Mid).Next is U", "")]
    [InlineData("m3r", "U", "T is Top, V, U", "T.(Top).Next.(Outer3).Next.(Mid).Next is U", "")]
    [InlineData("mchr", "U", "T is Outer3, V, U", "T.(Outer3).Next is V\n    V.(Mid).Next is U", "")]
    [InlineData("nkp", "T.(K).Next", "T is K, V is Outer3, U", "T.(K).Next is V.(Outer3).Next.(Mid).Next", "")]
    [InlineData("m0", "U", "T is Outer30, V, U is T.(Outer30).Next.(Mid0).Next", "", "UnprovenConstraint_Kd")]
    [InlineData("m0r", "U", "T is Outer30, V, U", "T.(Outer30).Next.(Mid0).Next is U", "UnprovenConstraint_Kd")]
    [InlineData("mch0r", "U", "T is Outer30, V, U", "T.(Outer30).Next is V\n    V.(Mid0).Next is U", "UnprovenConstraint_Kd")]
    public void AProjectionsSupplyIsEvidenceForItsIdenticalTypes(string row, string subject, string slots, string premises, string codes)
    {
        const string Chain = "contract Inner\n    associate F\ncontract Inner0\n    associate F\ncontract Mid\n    associate Next is Inner\n" +
            "contract Mid0\n    associate Next is Inner0\ncontract Outer1\n    associate Next is Inner\ncontract Outer3\n    associate Next is Mid\n" +
            "contract Outer30\n    associate Next is Mid0\ncontract Top\n    associate Next is Outer3\ncontract K\n    associate Next\n" +
            "func need<X is Inner>(x: ref/X)\n    return\n";
        var c = MinimalEmissionTest.Check(Chain + $"func f<{slots}>(u: ref/{subject})\n{(premises.Length == 0 ? string.Empty : $"    {premises}\n")}    need(u)\n()");
        Assert.True(codes == string.Join(" ", TestDiagnostics.Of(c).Select(static x => x.Code)), row + ": " + MinimalEmissionTest.Describe(c));
    }

    // PLAN G881 (design review rows R21-R26, R28, R30; SPEC 8.2.3, 8.3.2, 8.5.2, 8.10, 8.11, 15.6.4): ContractSolver's row (5) over whole
    // programs. A mate of a prefix three links below the query (up3*), two projection mates with different clauses (two*), discovery
    // across a mate (amb, ambf: AmbiguousBinding_Kd, accepted on c2-3), a generic Contract and an Origin-applied projection behind the
    // identity (genm, ori), c2-3b's kd2 and ebd2 behind it (kdi, ebi), mutual two-link identities (mu; hmu, hmuu accepted on c2-3) and
    // a projection node keyed by a parameter (keyw*: the request's key walk). The invalid twins keep their records. hmu and hmuu hand a
    // raw value, which carries no Loan (SPEC 5, S1-h18; S2-h5), so `y = 5` is valid in each (FIRST A3a; it conflicted until then by 15.6
    // Addresses). A cycle through a projection is ACycleThroughAProjectionHasItsLeastFixpointRows (PLAN G881b).
    [Theory]
    [InlineData("up3r", "func consume<X>(x: X) => ()\ncontract Inner\n    associate F\n    Self.(Inner).F is Callable<(raw/u8) -> Self>\n    func get(self: ref/Self) -> ref/Self.(Inner).F\ncontract Inner0\n    associate F\n    func get(self: ref/Self) -> ref/Self.(Inner0).F\ncontract Mid\n    associate Next is Inner\ncontract Mid0\n    associate Next is Inner0\ncontract Outer3\n    associate Next is Mid\ncontract Outer30\n    associate Next is Mid0\ncontract Other\n    associate G\n    func put(self: ref/Self) -> i32\ncontract Other0\n    associate G\ncontract MidO\n    associate Next is Other\ncontract MidO0\n    associate Next is Other0\ncontract OuterO\n    associate Next is MidO\ncontract OuterO0\n    associate Next is MidO0\nfunc need<X is Inner>(x: ref/X)\n    return\nfunc needO<X is Other>(x: ref/X)\n    return\ncontract A3\ncontract A2\n    associate N is A3\ncontract A1\n    associate N is A2\ncontract InnerD\n    associate N is A1\ncontract InnerD0\n    associate N\ncontract Mid2\n    associate Next is InnerD\ncontract Mid20\n    associate Next is InnerD0\ncontract Outer32\n    associate Next is Mid2\ncontract Outer320\n    associate Next is Mid20\nfunc needA3<X is A3>(x: ref/X)\n    return\nfunc f<T is Outer32, U>(x: ref/U.(InnerD).N.(A1).N.(A2).N)\n    T.(Outer32).Next.(Mid2).Next is U\n    needA3(x)\npublic func main() => ()\n", "")]
    [InlineData("up3f", "func consume<X>(x: X) => ()\ncontract Inner\n    associate F\n    Self.(Inner).F is Callable<(raw/u8) -> Self>\n    func get(self: ref/Self) -> ref/Self.(Inner).F\ncontract Inner0\n    associate F\n    func get(self: ref/Self) -> ref/Self.(Inner0).F\ncontract Mid\n    associate Next is Inner\ncontract Mid0\n    associate Next is Inner0\ncontract Outer3\n    associate Next is Mid\ncontract Outer30\n    associate Next is Mid0\ncontract Other\n    associate G\n    func put(self: ref/Self) -> i32\ncontract Other0\n    associate G\ncontract MidO\n    associate Next is Other\ncontract MidO0\n    associate Next is Other0\ncontract OuterO\n    associate Next is MidO\ncontract OuterO0\n    associate Next is MidO0\nfunc need<X is Inner>(x: ref/X)\n    return\nfunc needO<X is Other>(x: ref/X)\n    return\ncontract A3\ncontract A2\n    associate N is A3\ncontract A1\n    associate N is A2\ncontract InnerD\n    associate N is A1\ncontract InnerD0\n    associate N\ncontract Mid2\n    associate Next is InnerD\ncontract Mid20\n    associate Next is InnerD0\ncontract Outer32\n    associate Next is Mid2\ncontract Outer320\n    associate Next is Mid20\nfunc needA3<X is A3>(x: ref/X)\n    return\nfunc f<T is Outer32, U is T.(Outer32).Next.(Mid2).Next>(x: ref/U.(InnerD).N.(A1).N.(A2).N)\n    needA3(x)\npublic func main() => ()\n", "")]
    [InlineData("up3n", "func consume<X>(x: X) => ()\ncontract Inner\n    associate F\n    Self.(Inner).F is Callable<(raw/u8) -> Self>\n    func get(self: ref/Self) -> ref/Self.(Inner).F\ncontract Inner0\n    associate F\n    func get(self: ref/Self) -> ref/Self.(Inner0).F\ncontract Mid\n    associate Next is Inner\ncontract Mid0\n    associate Next is Inner0\ncontract Outer3\n    associate Next is Mid\ncontract Outer30\n    associate Next is Mid0\ncontract Other\n    associate G\n    func put(self: ref/Self) -> i32\ncontract Other0\n    associate G\ncontract MidO\n    associate Next is Other\ncontract MidO0\n    associate Next is Other0\ncontract OuterO\n    associate Next is MidO\ncontract OuterO0\n    associate Next is MidO0\nfunc need<X is Inner>(x: ref/X)\n    return\nfunc needO<X is Other>(x: ref/X)\n    return\ncontract A3\ncontract A2\n    associate N is A3\ncontract A1\n    associate N is A2\ncontract InnerD\n    associate N is A1\ncontract InnerD0\n    associate N\ncontract Mid2\n    associate Next is InnerD\ncontract Mid20\n    associate Next is InnerD0\ncontract Outer32\n    associate Next is Mid2\ncontract Outer320\n    associate Next is Mid20\nfunc needA3<X is A3>(x: ref/X)\n    return\nfunc f<T is Outer320, U>(x: ref/U.(InnerD).N.(A1).N.(A2).N)\n    T.(Outer320).Next.(Mid20).Next is U\n    needA3(x)\npublic func main() => ()\n", "UnprovenConstraint_Kd UnprovenConstraint_Kd UnprovenConstraint_Kd UnprovenConstraint_Kd")]
    [InlineData("two", "func consume<X>(x: X) => ()\ncontract Inner\n    associate F\n    Self.(Inner).F is Callable<(raw/u8) -> Self>\n    func get(self: ref/Self) -> ref/Self.(Inner).F\ncontract Inner0\n    associate F\n    func get(self: ref/Self) -> ref/Self.(Inner0).F\ncontract Mid\n    associate Next is Inner\ncontract Mid0\n    associate Next is Inner0\ncontract Outer3\n    associate Next is Mid\ncontract Outer30\n    associate Next is Mid0\ncontract Other\n    associate G\n    func put(self: ref/Self) -> i32\ncontract Other0\n    associate G\ncontract MidO\n    associate Next is Other\ncontract MidO0\n    associate Next is Other0\ncontract OuterO\n    associate Next is MidO\ncontract OuterO0\n    associate Next is MidO0\nfunc need<X is Inner>(x: ref/X)\n    return\nfunc needO<X is Other>(x: ref/X)\n    return\nfunc f<T is Outer3, S is OuterO, U>(u: ref/U) -> i32\n    T.(Outer3).Next.(Mid).Next is U\n    S.(OuterO).Next.(MidO).Next is U\n    need(u)\n    needO(u)\n    let g = u.get()\n    return u.put()\npublic func main() => ()\n", "")]
    [InlineData("twof", "func consume<X>(x: X) => ()\ncontract Inner\n    associate F\n    Self.(Inner).F is Callable<(raw/u8) -> Self>\n    func get(self: ref/Self) -> ref/Self.(Inner).F\ncontract Inner0\n    associate F\n    func get(self: ref/Self) -> ref/Self.(Inner0).F\ncontract Mid\n    associate Next is Inner\ncontract Mid0\n    associate Next is Inner0\ncontract Outer3\n    associate Next is Mid\ncontract Outer30\n    associate Next is Mid0\ncontract Other\n    associate G\n    func put(self: ref/Self) -> i32\ncontract Other0\n    associate G\ncontract MidO\n    associate Next is Other\ncontract MidO0\n    associate Next is Other0\ncontract OuterO\n    associate Next is MidO\ncontract OuterO0\n    associate Next is MidO0\nfunc need<X is Inner>(x: ref/X)\n    return\nfunc needO<X is Other>(x: ref/X)\n    return\nfunc f<T is Outer3, S is OuterO, U is T.(Outer3).Next.(Mid).Next and S.(OuterO).Next.(MidO).Next>(u: ref/U) -> i32\n    need(u)\n    needO(u)\n    let g = u.get()\n    return u.put()\npublic func main() => ()\n", "")]
    [InlineData("twon", "func consume<X>(x: X) => ()\ncontract Inner\n    associate F\n    Self.(Inner).F is Callable<(raw/u8) -> Self>\n    func get(self: ref/Self) -> ref/Self.(Inner).F\ncontract Inner0\n    associate F\n    func get(self: ref/Self) -> ref/Self.(Inner0).F\ncontract Mid\n    associate Next is Inner\ncontract Mid0\n    associate Next is Inner0\ncontract Outer3\n    associate Next is Mid\ncontract Outer30\n    associate Next is Mid0\ncontract Other\n    associate G\n    func put(self: ref/Self) -> i32\ncontract Other0\n    associate G\ncontract MidO\n    associate Next is Other\ncontract MidO0\n    associate Next is Other0\ncontract OuterO\n    associate Next is MidO\ncontract OuterO0\n    associate Next is MidO0\nfunc need<X is Inner>(x: ref/X)\n    return\nfunc needO<X is Other>(x: ref/X)\n    return\nfunc f<T is Outer3, S is OuterO0, U>(u: ref/U)\n    T.(Outer3).Next.(Mid).Next is U\n    S.(OuterO0).Next.(MidO0).Next is U\n    need(u)\n    needO(u)\npublic func main() => ()\n", "UnprovenConstraint_Kd")]
    [InlineData("amb", "func consume<X>(x: X) => ()\ncontract Inner\n    associate F\n    Self.(Inner).F is Callable<(raw/u8) -> Self>\n    func get(self: ref/Self) -> ref/Self.(Inner).F\ncontract Inner0\n    associate F\n    func get(self: ref/Self) -> ref/Self.(Inner0).F\ncontract Mid\n    associate Next is Inner\ncontract Mid0\n    associate Next is Inner0\ncontract Outer3\n    associate Next is Mid\ncontract Outer30\n    associate Next is Mid0\ncontract Other\n    associate G\n    func put(self: ref/Self) -> i32\ncontract Other0\n    associate G\ncontract MidO\n    associate Next is Other\ncontract MidO0\n    associate Next is Other0\ncontract OuterO\n    associate Next is MidO\ncontract OuterO0\n    associate Next is MidO0\nfunc need<X is Inner>(x: ref/X)\n    return\nfunc needO<X is Other>(x: ref/X)\n    return\ncontract NamedF\n    associate F\ncontract NamedG\n    associate G\nfunc f<T is Outer3, U is NamedF>(u: ref/U, e: ref/U.F)\n    T.(Outer3).Next.(Mid).Next is U\n    return\npublic func main() => ()\n", "AmbiguousBinding_Kd")]
    [InlineData("ambf", "func consume<X>(x: X) => ()\ncontract Inner\n    associate F\n    Self.(Inner).F is Callable<(raw/u8) -> Self>\n    func get(self: ref/Self) -> ref/Self.(Inner).F\ncontract Inner0\n    associate F\n    func get(self: ref/Self) -> ref/Self.(Inner0).F\ncontract Mid\n    associate Next is Inner\ncontract Mid0\n    associate Next is Inner0\ncontract Outer3\n    associate Next is Mid\ncontract Outer30\n    associate Next is Mid0\ncontract Other\n    associate G\n    func put(self: ref/Self) -> i32\ncontract Other0\n    associate G\ncontract MidO\n    associate Next is Other\ncontract MidO0\n    associate Next is Other0\ncontract OuterO\n    associate Next is MidO\ncontract OuterO0\n    associate Next is MidO0\nfunc need<X is Inner>(x: ref/X)\n    return\nfunc needO<X is Other>(x: ref/X)\n    return\ncontract NamedF\n    associate F\ncontract NamedG\n    associate G\nfunc f<T is Outer3, U is NamedF and T.(Outer3).Next.(Mid).Next>(u: ref/U, e: ref/U.F)\n    return\npublic func main() => ()\n", "AmbiguousBinding_Kd")]
    [InlineData("twoa", "func consume<X>(x: X) => ()\ncontract Inner\n    associate F\n    Self.(Inner).F is Callable<(raw/u8) -> Self>\n    func get(self: ref/Self) -> ref/Self.(Inner).F\ncontract Inner0\n    associate F\n    func get(self: ref/Self) -> ref/Self.(Inner0).F\ncontract Mid\n    associate Next is Inner\ncontract Mid0\n    associate Next is Inner0\ncontract Outer3\n    associate Next is Mid\ncontract Outer30\n    associate Next is Mid0\ncontract Other\n    associate G\n    func put(self: ref/Self) -> i32\ncontract Other0\n    associate G\ncontract MidO\n    associate Next is Other\ncontract MidO0\n    associate Next is Other0\ncontract OuterO\n    associate Next is MidO\ncontract OuterO0\n    associate Next is MidO0\nfunc need<X is Inner>(x: ref/X)\n    return\nfunc needO<X is Other>(x: ref/X)\n    return\nfunc f<T is Outer3, S is Outer30, U>(u: ref/U, e: ref/U.F)\n    T.(Outer3).Next.(Mid).Next is U\n    S.(Outer30).Next.(Mid0).Next is U\n    return\npublic func main() => ()\n", "AmbiguousBinding_Kd")]
    [InlineData("ambv", "func consume<X>(x: X) => ()\ncontract Inner\n    associate F\n    Self.(Inner).F is Callable<(raw/u8) -> Self>\n    func get(self: ref/Self) -> ref/Self.(Inner).F\ncontract Inner0\n    associate F\n    func get(self: ref/Self) -> ref/Self.(Inner0).F\ncontract Mid\n    associate Next is Inner\ncontract Mid0\n    associate Next is Inner0\ncontract Outer3\n    associate Next is Mid\ncontract Outer30\n    associate Next is Mid0\ncontract Other\n    associate G\n    func put(self: ref/Self) -> i32\ncontract Other0\n    associate G\ncontract MidO\n    associate Next is Other\ncontract MidO0\n    associate Next is Other0\ncontract OuterO\n    associate Next is MidO\ncontract OuterO0\n    associate Next is MidO0\nfunc need<X is Inner>(x: ref/X)\n    return\nfunc needO<X is Other>(x: ref/X)\n    return\ncontract NamedF\n    associate F\ncontract NamedG\n    associate G\nfunc f<T is Outer3, U is NamedG>(u: ref/U, e: ref/U.F)\n    T.(Outer3).Next.(Mid).Next is U\n    return\npublic func main() => ()\n", "")]
    [InlineData("ambs", "func consume<X>(x: X) => ()\ncontract Inner\n    associate F\n    Self.(Inner).F is Callable<(raw/u8) -> Self>\n    func get(self: ref/Self) -> ref/Self.(Inner).F\ncontract Inner0\n    associate F\n    func get(self: ref/Self) -> ref/Self.(Inner0).F\ncontract Mid\n    associate Next is Inner\ncontract Mid0\n    associate Next is Inner0\ncontract Outer3\n    associate Next is Mid\ncontract Outer30\n    associate Next is Mid0\ncontract Other\n    associate G\n    func put(self: ref/Self) -> i32\ncontract Other0\n    associate G\ncontract MidO\n    associate Next is Other\ncontract MidO0\n    associate Next is Other0\ncontract OuterO\n    associate Next is MidO\ncontract OuterO0\n    associate Next is MidO0\nfunc need<X is Inner>(x: ref/X)\n    return\nfunc needO<X is Other>(x: ref/X)\n    return\ncontract NamedF\n    associate F\ncontract NamedG\n    associate G\nfunc f<T is Outer3, U is Inner>(u: ref/U, e: ref/U.F)\n    T.(Outer3).Next.(Mid).Next is U\n    return\npublic func main() => ()\n", "")]
    [InlineData("genm", "func consume<X>(x: X) => ()\ncontract Inner\n    associate F\n    Self.(Inner).F is Callable<(raw/u8) -> Self>\n    func get(self: ref/Self) -> ref/Self.(Inner).F\ncontract Inner0\n    associate F\n    func get(self: ref/Self) -> ref/Self.(Inner0).F\ncontract Mid\n    associate Next is Inner\ncontract Mid0\n    associate Next is Inner0\ncontract Outer3\n    associate Next is Mid\ncontract Outer30\n    associate Next is Mid0\ncontract Other\n    associate G\n    func put(self: ref/Self) -> i32\ncontract Other0\n    associate G\ncontract MidO\n    associate Next is Other\ncontract MidO0\n    associate Next is Other0\ncontract OuterO\n    associate Next is MidO\ncontract OuterO0\n    associate Next is MidO0\nfunc need<X is Inner>(x: ref/X)\n    return\nfunc needO<X is Other>(x: ref/X)\n    return\ncontract Same<X>\n    func same(self: ref/Self, other: ref/X) -> i32\ncontract MidS\n    associate Next\n    Self.(MidS).Next is Same<Self.(MidS).Next>\ncontract MidS0\n    associate Next\ncontract OuterS\n    associate Next is MidS\ncontract OuterS0\n    associate Next is MidS0\nfunc needS<X is Same<X>>(x: ref/X)\n    return\nfunc f<T is OuterS, U>(u: ref/U) -> i32\n    T.(OuterS).Next.(MidS).Next is U\n    return u.same(u)\npublic func main() => ()\n", "")]
    [InlineData("genn", "func consume<X>(x: X) => ()\ncontract Inner\n    associate F\n    Self.(Inner).F is Callable<(raw/u8) -> Self>\n    func get(self: ref/Self) -> ref/Self.(Inner).F\ncontract Inner0\n    associate F\n    func get(self: ref/Self) -> ref/Self.(Inner0).F\ncontract Mid\n    associate Next is Inner\ncontract Mid0\n    associate Next is Inner0\ncontract Outer3\n    associate Next is Mid\ncontract Outer30\n    associate Next is Mid0\ncontract Other\n    associate G\n    func put(self: ref/Self) -> i32\ncontract Other0\n    associate G\ncontract MidO\n    associate Next is Other\ncontract MidO0\n    associate Next is Other0\ncontract OuterO\n    associate Next is MidO\ncontract OuterO0\n    associate Next is MidO0\nfunc need<X is Inner>(x: ref/X)\n    return\nfunc needO<X is Other>(x: ref/X)\n    return\ncontract Same<X>\n    func same(self: ref/Self, other: ref/X) -> i32\ncontract MidS\n    associate Next\n    Self.(MidS).Next is Same<Self.(MidS).Next>\ncontract MidS0\n    associate Next\ncontract OuterS\n    associate Next is MidS\ncontract OuterS0\n    associate Next is MidS0\nfunc needS<X is Same<X>>(x: ref/X)\n    return\nfunc f<T is OuterS0, U>(u: ref/U)\n    T.(OuterS0).Next.(MidS0).Next is U\n    needS(u)\npublic func main() => ()\n", "UnprovenConstraint_Kd")]
    [InlineData("ori", "func consume<X>(x: X) => ()\ncontract Inner\n    associate F\n    Self.(Inner).F is Callable<(raw/u8) -> Self>\n    func get(self: ref/Self) -> ref/Self.(Inner).F\ncontract Inner0\n    associate F\n    func get(self: ref/Self) -> ref/Self.(Inner0).F\ncontract Mid\n    associate Next is Inner\ncontract Mid0\n    associate Next is Inner0\ncontract Outer3\n    associate Next is Mid\ncontract Outer30\n    associate Next is Mid0\ncontract Other\n    associate G\n    func put(self: ref/Self) -> i32\ncontract Other0\n    associate G\ncontract MidO\n    associate Next is Other\ncontract MidO0\n    associate Next is Other0\ncontract OuterO\n    associate Next is MidO\ncontract OuterO0\n    associate Next is MidO0\nfunc need<X is Inner>(x: ref/X)\n    return\nfunc needO<X is Other>(x: ref/X)\n    return\ncontract MidL\n    associate L{origin a} is Inner\ncontract MidL0\n    associate L{origin a} is Inner0\ncontract OuterL\n    associate Next is MidL\ncontract OuterL0\n    associate Next is MidL0\nfunc f<T is OuterL, U>(t: ref/T, u: ref/U)\n    T.(OuterL).Next.(MidL).L{t} is U\n    need(u)\npublic func main() => ()\n", "")]
    [InlineData("orin", "func consume<X>(x: X) => ()\ncontract Inner\n    associate F\n    Self.(Inner).F is Callable<(raw/u8) -> Self>\n    func get(self: ref/Self) -> ref/Self.(Inner).F\ncontract Inner0\n    associate F\n    func get(self: ref/Self) -> ref/Self.(Inner0).F\ncontract Mid\n    associate Next is Inner\ncontract Mid0\n    associate Next is Inner0\ncontract Outer3\n    associate Next is Mid\ncontract Outer30\n    associate Next is Mid0\ncontract Other\n    associate G\n    func put(self: ref/Self) -> i32\ncontract Other0\n    associate G\ncontract MidO\n    associate Next is Other\ncontract MidO0\n    associate Next is Other0\ncontract OuterO\n    associate Next is MidO\ncontract OuterO0\n    associate Next is MidO0\nfunc need<X is Inner>(x: ref/X)\n    return\nfunc needO<X is Other>(x: ref/X)\n    return\ncontract MidL\n    associate L{origin a} is Inner\ncontract MidL0\n    associate L{origin a} is Inner0\ncontract OuterL\n    associate Next is MidL\ncontract OuterL0\n    associate Next is MidL0\nfunc f<T is OuterL0, U>(t: ref/T, u: ref/U)\n    T.(OuterL0).Next.(MidL0).L{t} is U\n    need(u)\npublic func main() => ()\n", "UnprovenConstraint_Kd")]
    [InlineData("kdi", "contract Holder[9]\n    associate Next is Holder\n    associate Other\n    associate F\n    Self.(Holder).F is Callable<(i32) -> i32>\n    func deep(self: ref/Self) -> ref/Self.(Holder).Next.(Holder).F\ncontract Holder0[9]\n    associate Next is Holder0\n    associate F\n    func deep(self: ref/Self) -> ref/Self.(Holder0).Next.(Holder0).F\ncontract MidH\n    associate Next is Holder\ncontract MidH0\n    associate Next is Holder0\ncontract OuterH\n    associate Next is MidH\ncontract OuterH0\n    associate Next is MidH0\nfunc probe<T is OuterH, U>(u: ref/U) -> i32\n    T.(OuterH).Next.(MidH).Next is U\n    let g = u.deep()\n    return g(1)\npublic func main() => ()\n", "")]
    [InlineData("kdin", "contract Holder[9]\n    associate Next is Holder\n    associate Other\n    associate F\n    Self.(Holder).F is Callable<(i32) -> i32>\n    func deep(self: ref/Self) -> ref/Self.(Holder).Next.(Holder).F\ncontract Holder0[9]\n    associate Next is Holder0\n    associate F\n    func deep(self: ref/Self) -> ref/Self.(Holder0).Next.(Holder0).F\ncontract MidH\n    associate Next is Holder\ncontract MidH0\n    associate Next is Holder0\ncontract OuterH\n    associate Next is MidH\ncontract OuterH0\n    associate Next is MidH0\nfunc probe<T is OuterH0, U>(u: ref/U) -> i32\n    T.(OuterH0).Next.(MidH0).Next is U\n    let g = u.deep()\n    return g(1)\npublic func main() => ()\n", "NotCallable_Kd")]
    [InlineData("ebi", "contract Quiet\n    func ping(self: ref/Self) -> i32\n        effect confined\ncontract Loud\n    func ping(self: ref/Self) -> i32\ncontract Node[9]\n    associate Next is Node\n    associate Item is Quiet\n    func deep(self: ref/Self) -> ref/Self.(Node).Next.(Node).Item\n        effect confined\ncontract NodeL[9]\n    associate Next is NodeL\n    associate Item is Loud\n    func deep(self: ref/Self) -> ref/Self.(NodeL).Next.(NodeL).Item\n        effect confined\ncontract MidN\n    associate Next is Node\ncontract MidNL\n    associate Next is NodeL\ncontract OuterN\n    associate Next is MidN\ncontract OuterNL\n    associate Next is MidNL\ncontract Report\n    func report(self: ref/Self) -> i32\n        effect confined\nstruct Meter<T is OuterN, U>\n    T.(OuterN).Next.(MidN).Next is U\n    Self is Report\n    var reading: U\n    public func report(self: ref/Self) -> i32\n        return self.reading.deep().ping()\npublic func main() => ()\n", "")]
    [InlineData("ebin", "contract Quiet\n    func ping(self: ref/Self) -> i32\n        effect confined\ncontract Loud\n    func ping(self: ref/Self) -> i32\ncontract Node[9]\n    associate Next is Node\n    associate Item is Quiet\n    func deep(self: ref/Self) -> ref/Self.(Node).Next.(Node).Item\n        effect confined\ncontract NodeL[9]\n    associate Next is NodeL\n    associate Item is Loud\n    func deep(self: ref/Self) -> ref/Self.(NodeL).Next.(NodeL).Item\n        effect confined\ncontract MidN\n    associate Next is Node\ncontract MidNL\n    associate Next is NodeL\ncontract OuterN\n    associate Next is MidN\ncontract OuterNL\n    associate Next is MidNL\ncontract Report\n    func report(self: ref/Self) -> i32\n        effect confined\nstruct Meter<T is OuterNL, U>\n    T.(OuterNL).Next.(MidNL).Next is U\n    Self is Report\n    var reading: U\n    public func report(self: ref/Self) -> i32\n        return self.reading.deep().ping()\npublic func main() => ()\n", "IncompatibleContractImplementation_Kd")]
    [InlineData("mu", "func consume<X>(x: X) => ()\ncontract Inner\n    associate F\n    Self.(Inner).F is Callable<(raw/u8) -> Self>\n    func get(self: ref/Self) -> ref/Self.(Inner).F\ncontract Inner0\n    associate F\n    func get(self: ref/Self) -> ref/Self.(Inner0).F\ncontract Mid\n    associate Next is Inner\ncontract Mid0\n    associate Next is Inner0\ncontract Outer3\n    associate Next is Mid\ncontract Outer30\n    associate Next is Mid0\ncontract Other\n    associate G\n    func put(self: ref/Self) -> i32\ncontract Other0\n    associate G\ncontract MidO\n    associate Next is Other\ncontract MidO0\n    associate Next is Other0\ncontract OuterO\n    associate Next is MidO\ncontract OuterO0\n    associate Next is MidO0\nfunc need<X is Inner>(x: ref/X)\n    return\nfunc needO<X is Other>(x: ref/X)\n    return\ncontract Ca\n    associate X is Mid\ncontract Cb\n    associate Y is MidO\ncontract Cb0\n    associate Y is MidO0\nfunc f<T is Ca, U is Cb>(t: ref/T, u: ref/U)\n    T.(Ca).X.(Mid).Next is U\n    U.(Cb).Y.(MidO).Next is T\n    need(u)\n    needO(t)\npublic func main() => ()\n", "")]
    [InlineData("mun", "func consume<X>(x: X) => ()\ncontract Inner\n    associate F\n    Self.(Inner).F is Callable<(raw/u8) -> Self>\n    func get(self: ref/Self) -> ref/Self.(Inner).F\ncontract Inner0\n    associate F\n    func get(self: ref/Self) -> ref/Self.(Inner0).F\ncontract Mid\n    associate Next is Inner\ncontract Mid0\n    associate Next is Inner0\ncontract Outer3\n    associate Next is Mid\ncontract Outer30\n    associate Next is Mid0\ncontract Other\n    associate G\n    func put(self: ref/Self) -> i32\ncontract Other0\n    associate G\ncontract MidO\n    associate Next is Other\ncontract MidO0\n    associate Next is Other0\ncontract OuterO\n    associate Next is MidO\ncontract OuterO0\n    associate Next is MidO0\nfunc need<X is Inner>(x: ref/X)\n    return\nfunc needO<X is Other>(x: ref/X)\n    return\ncontract Ca\n    associate X is Mid\ncontract Cb\n    associate Y is MidO\ncontract Cb0\n    associate Y is MidO0\nfunc f<T is Ca, U is Cb0>(t: ref/T, u: ref/U)\n    T.(Ca).X.(Mid).Next is U\n    U.(Cb0).Y.(MidO0).Next is T\n    need(u)\n    needO(t)\npublic func main() => ()\n", "UnprovenConstraint_Kd")]
    [InlineData("hmu", "func consume<X>(x: X) => ()\ncontract Inner\n    associate F\n    Self.(Inner).F is Callable<(raw/u8) -> Self>\n    func get(self: ref/Self) -> ref/Self.(Inner).F\ncontract Inner0\n    associate F\n    func get(self: ref/Self) -> ref/Self.(Inner0).F\ncontract Mid\n    associate Next is Inner\ncontract Mid0\n    associate Next is Inner0\ncontract Outer3\n    associate Next is Mid\ncontract Outer30\n    associate Next is Mid0\ncontract Other\n    associate G\n    func put(self: ref/Self) -> i32\ncontract Other0\n    associate G\ncontract MidO\n    associate Next is Other\ncontract MidO0\n    associate Next is Other0\ncontract OuterO\n    associate Next is MidO\ncontract OuterO0\n    associate Next is MidO0\nfunc need<X is Inner>(x: ref/X)\n    return\nfunc needO<X is Other>(x: ref/X)\n    return\ncontract Ca\n    associate X is Mid\ncontract Cb\n    associate Y is MidO\ncontract Cb0\n    associate Y is MidO0\nfunc fjm<T is Ca, U is Cb>(dst: uniq/U, p: raw/u8)\n    T.(Ca).X.(Mid).Next is U\n    U.(Cb).Y.(MidO).Next is T\n    return\nfunc fjmBad<T is Ca, U is Cb>(x: U) -> ()\n    T.(Ca).X.(Mid).Next is U\n    U.(Cb).Y.(MidO).Next is T\n    var t = x@move\n    var y: i32 = 1\n    var w: ref/i32 = y@ref\n    fjm<T, U>(t@uniq, w@raw@raw/u8)\n    y = 5\n    consume(t@move)\npublic func main() => ()\n", "")] // I at A4's text (15.6 Addresses: the raw argument `w@raw@raw/u8` carries y's Loan into t); V by S1-h18 and S2-h5, FIRST A3a
    [InlineData("hmuu", "func consume<X>(x: X) => ()\ncontract Inner\n    associate F\n    Self.(Inner).F is Callable<(raw/u8) -> Self>\n    func get(self: ref/Self) -> ref/Self.(Inner).F\ncontract Inner0\n    associate F\n    func get(self: ref/Self) -> ref/Self.(Inner0).F\ncontract Mid\n    associate Next is Inner\ncontract Mid0\n    associate Next is Inner0\ncontract Outer3\n    associate Next is Mid\ncontract Outer30\n    associate Next is Mid0\ncontract Other\n    associate G\n    func put(self: ref/Self) -> i32\ncontract Other0\n    associate G\ncontract MidO\n    associate Next is Other\ncontract MidO0\n    associate Next is Other0\ncontract OuterO\n    associate Next is MidO\ncontract OuterO0\n    associate Next is MidO0\nfunc need<X is Inner>(x: ref/X)\n    return\nfunc needO<X is Other>(x: ref/X)\n    return\ncontract Ca\n    associate X is Mid\ncontract Cb\n    associate Y is MidO\ncontract Cb0\n    associate Y is MidO0\nfunc fjm<T is Ca, U is Cb>(dst: uniq/U, p: raw/u8)\n    T.(Ca).X.(Mid).Next is U\n    U.(Cb).Y.(MidO).Next is T\n    return\nfunc fjmBad<T is Ca, U is Cb>(x: T.(Ca).X.(Mid).Next) -> ()\n    T.(Ca).X.(Mid).Next is U\n    U.(Cb).Y.(MidO).Next is T\n    var t = x@move\n    var y: i32 = 1\n    var w: ref/i32 = y@ref\n    fjm<T, T.(Ca).X.(Mid).Next>(t@uniq, w@raw@raw/u8)\n    y = 5\n    consume(t@move)\npublic func main() => ()\n", "")] // I at A4's text (15.6 Addresses: the raw argument `w@raw@raw/u8` carries y's Loan into t); V by S1-h18 and S2-h5, FIRST A3a
    [InlineData("keyw", "func consume<X>(x: X) => ()\ncontract Inner\n    associate F\n    Self.(Inner).F is Callable<(raw/u8) -> Self>\n    func get(self: ref/Self) -> ref/Self.(Inner).F\ncontract Inner0\n    associate F\n    func get(self: ref/Self) -> ref/Self.(Inner0).F\ncontract Mid\n    associate Next is Inner\ncontract Mid0\n    associate Next is Inner0\ncontract Outer3\n    associate Next is Mid\ncontract Outer30\n    associate Next is Mid0\ncontract Other\n    associate G\n    func put(self: ref/Self) -> i32\ncontract Other0\n    associate G\ncontract MidO\n    associate Next is Other\ncontract MidO0\n    associate Next is Other0\ncontract OuterO\n    associate Next is MidO\ncontract OuterO0\n    associate Next is MidO0\nfunc need<X is Inner>(x: ref/X)\n    return\nfunc needO<X is Other>(x: ref/X)\n    return\nfunc f<T is Outer30, U is Inner>(x: ref/T.(Outer30).Next.(Mid0).Next)\n    T.(Outer30).Next.(Mid0).Next is U\n    need(x)\npublic func main() => ()\n", "")]
    [InlineData("keywf", "func consume<X>(x: X) => ()\ncontract Inner\n    associate F\n    Self.(Inner).F is Callable<(raw/u8) -> Self>\n    func get(self: ref/Self) -> ref/Self.(Inner).F\ncontract Inner0\n    associate F\n    func get(self: ref/Self) -> ref/Self.(Inner0).F\ncontract Mid\n    associate Next is Inner\ncontract Mid0\n    associate Next is Inner0\ncontract Outer3\n    associate Next is Mid\ncontract Outer30\n    associate Next is Mid0\ncontract Other\n    associate G\n    func put(self: ref/Self) -> i32\ncontract Other0\n    associate G\ncontract MidO\n    associate Next is Other\ncontract MidO0\n    associate Next is Other0\ncontract OuterO\n    associate Next is MidO\ncontract OuterO0\n    associate Next is MidO0\nfunc need<X is Inner>(x: ref/X)\n    return\nfunc needO<X is Other>(x: ref/X)\n    return\nfunc f<T is Outer30, U is Inner and T.(Outer30).Next.(Mid0).Next>(x: ref/T.(Outer30).Next.(Mid0).Next)\n    need(x)\npublic func main() => ()\n", "")]
    [InlineData("keywd", "func consume<X>(x: X) => ()\ncontract Inner\n    associate F\n    Self.(Inner).F is Callable<(raw/u8) -> Self>\n    func get(self: ref/Self) -> ref/Self.(Inner).F\ncontract Inner0\n    associate F\n    func get(self: ref/Self) -> ref/Self.(Inner0).F\ncontract Mid\n    associate Next is Inner\ncontract Mid0\n    associate Next is Inner0\ncontract Outer3\n    associate Next is Mid\ncontract Outer30\n    associate Next is Mid0\ncontract Other\n    associate G\n    func put(self: ref/Self) -> i32\ncontract Other0\n    associate G\ncontract MidO\n    associate Next is Other\ncontract MidO0\n    associate Next is Other0\ncontract OuterO\n    associate Next is MidO\ncontract OuterO0\n    associate Next is MidO0\nfunc need<X is Inner>(x: ref/X)\n    return\nfunc needO<X is Other>(x: ref/X)\n    return\nfunc f<T is Outer30, U is Other>(x: ref/T.(Outer30).Next.(Mid0).Next.(Other).G)\n    T.(Outer30).Next.(Mid0).Next is U\n    return\npublic func main() => ()\n", "")]
    public void AnIdentityThroughAProjectionHasTheProjectionsRows(string row, string source, string codes)
    {
        var c = MinimalEmissionTest.Analyze(ContractChain.Expand(source));
        var found = string.Join(" ", CompilationTestHelper.PublishedErrors(c).Select(static x => x.Code).Order(StringComparer.Ordinal));
        Assert.True(codes == found, row + ": " + found);
    }

    // SPEC 8.2.3, 8.5.1, 8.6.4: identity is closed under replacing a Type inside Contract arguments, so under `U is S` the references
    // `Getter<U>` and `Getter<S>` are one and name one requirement or associated Type (v2, v3; v1 the non-generic control); `Boxed<i32>`
    // and `Boxed<i64>` stay two (v11: accepted before R7-C2c2 c2-3a). So are two written spellings under `U is i32` (w1, w2), a
    // projection argument a premise completes (w3, fa1, ar15) and arguments a decomposed identity joins (z1): PLAN G302's false
    // AmbiguousBinding_Kd before c2-3a published one candidate per Contract (ContractSolver's PremiseRows).
    [Theory]
    [InlineData("contract Getter<X>\n    func get(self: ref/Self) -> i32\nfunc g<S is Getter<S>, U is Getter<U> and S>(v: ref/S) -> i32\n    return v.get()", "")]
    [InlineData("contract Boxed<X>\n    associate Item\nfunc g<S is Boxed<S>, U is Boxed<U> and S>(items: ref/S, e: ref/S.Item) -> i32\n    return 0", "")]
    [InlineData(Getter + "func g<S is Getter, U is Getter and S>(v: ref/S) -> i32\n    return v.get()", "")]
    [InlineData("contract Boxed<X>\n    associate Item\nfunc g<S is Boxed<i64>, U is Boxed<i32> and S>(items: ref/S, e: ref/S.Item) -> i32\n    return 0", "AmbiguousBinding_Kd")]
    [InlineData("contract Getter<X>\n    func get(self: ref/Self) -> i32\nfunc g<T is Getter<U> and Getter<i32>, U is i32>(v: ref/T) -> i32\n    return v.get()", "")]
    [InlineData("contract Boxed<X>\n    associate Item\nfunc g<T is Boxed<U> and Boxed<i32>, U is i32>(e: ref/T.Item) -> i32\n    return 0", "")]
    [InlineData("contract Getter<X>\n    func get(self: ref/Self) -> i32\ncontract K\n    associate Y\nfunc g<S is K and Getter<S.(K).Y>, U is Getter<i32> and S>(v: ref/S) -> i32\n    S.(K).Y is i32\n    return v.get()", "")]
    [InlineData("contract Getter<X>\n    func get(self: ref/Self) -> i32\nfunc g<T is ref{first}/U and ref{second}/S, U, S is Getter<U> and Getter<S>>(first: ref/U, second: ref/S, v: ref/S) -> i32\n    first outlives second\n    second outlives first\n    return v.get()", "")]
    [InlineData("contract HasItem\n    associate Item\ncontract Iter<T>\n    associate Tag\nfunc f<T is Iter<i32> and Iter<U.(HasItem).Item>, U is HasItem>(x: ref/T, t: T.Tag) -> ()\n    U.(HasItem).Item is i32\n    ()", "")]
    [InlineData("contract HasItem\n    associate Item\nfunc f<T is Addable<i32> and Addable<U.(HasItem).Item>, U is HasItem>(a: T, b: i32) -> T.Output\n    U.(HasItem).Item is i32\n    return a + b", "")]
    public void IdenticalContractReferencesNameOneCandidate(string source, string codes)
    {
        var c = MinimalEmissionTest.Check(source + "\n()");
        Assert.Equal(codes, string.Join(" ", TestDiagnostics.Of(c).Select(static x => x.Code)));
    }

    // SPEC 8.2.3, 14.9.2 step 2 (PLAN G1226): a join's sources meet in their classes' form in the join's view, so under `T is i32` a
    // selection's or a loop's exit sources T (or ref/T, value-read by 3.5.3) and i32 have the common Type i32 (g.sel, g.selrp, g.loop);
    // without the premise, or under `T is i64`, they have none (g.sel-x, g.sel-d, g.selrp-x, g.loop-x).
    [Theory]
    [InlineData("func f<T is i32>(c: bool, a: T, b: i32) -> i32\n    let r = if c => a else => b\n    return r", "")]
    [InlineData("func f<T is i32>(c: bool, a: ref/T, b: i32) -> i32\n    let r = if c => a else => b\n    return r", "")]
    [InlineData("func f<T is i32>(c: bool, a: T, b: i32) -> i32\n    let r = loop\n        if c => exit a\n        exit b\n    return r", "")]
    [InlineData("func f<T>(c: bool, a: T, b: i32) -> i32\n    let r = if c => a else => b\n    return r", "TypeMismatch_Kd")]
    [InlineData("func f<T is i64>(c: bool, a: T, b: i32) -> i32\n    let r = if c => a else => b\n    return r", "TypeMismatch_Kd")]
    [InlineData("func f<T>(c: bool, a: ref/T, b: i32) -> i32\n    let r = if c => a else => b\n    return r", "TypeMismatch_Kd")]
    [InlineData("func f<T>(c: bool, a: T, b: i32) -> i32\n    let r = loop\n        if c => exit a\n        exit b\n    return r", "TypeMismatch_Kd")]
    public void AJoinsSourcesMeetInTheirClassesForm(string source, string codes)
    {
        var c = MinimalEmissionTest.Check(source + "\n()");
        Assert.Equal(codes, string.Join(" ", TestDiagnostics.Of(c).Select(static x => x.Code)));
    }

    [Fact]
    public void DifferentParametersStayDifferentWithoutAPremise()
    {
        var c = MinimalEmissionTest.Analyze("func same<A, B>(a: A, b: B) -> A\n    return b@move\n()");
        Assert.Contains(c.Binding.Issues, x => x.Code == DiagnosticCode.TypeMismatch_Kd);
    }

    [Fact]
    public void ConditionalConformanceUsesItsIdentityCondition()
        => ScalarEmissionTest.EmitFixture("TypeIdentityConformance", Pair + Uses, "ok\n");

    [Fact]
    public void EquivalentBoundaryTypesKeepTheirIntegerCapability()
    {
        const string Source = "func total<A is B and C, B, C is PrimitiveInteger>(a: B, b: C) -> B\n" +
            "" +
            "    var sum: B = a\n    for i in a..=b\n        sum = sum + i\n    return sum\n" +
            "require total<i32, i32, i32>(0, 3) == 6 else => $abort(\"equivalent boundaries\")\nConsole.writeLine(\"ok\")";
        ScalarEmissionTest.EmitFixture("TypeIdentityRange", Source, "ok\n");
    }

    // SPEC 8.2: an expression Type with an identity premise substituted keeps its stored fields, so a field of a substituted
    // range keeps its substituted Type in every instance.
    [Fact]
    public void SubstitutedTypesKeepTheirFields()
    {
        const string Source = "func last<A is PrimitiveInteger, B is A>(r: Range<A, B>) -> B\n    return r.end\n" +
            "func first<A is PrimitiveInteger, B is A>(r: ClosedRange<A, B>) -> A\n    let copy = r\n    return copy.start\n" +
            "require last(1..4) == 4 and last(2@u8..9@u8) == 9 and first(3@i64..=5) == 3 else => $abort(\"fields\")\nConsole.writeLine(\"ok\")";
        ScalarEmissionTest.EmitFixture("TypeIdentityFields", Source, "ok\n");
    }

    [Fact]
    public void IdentityChainsAreNotLimitedToSixteenSteps()
    {
        var parameters = string.Join(", ", Enumerable.Range(0, 24).Select(static i => i == 23 ? "T23" : $"T{i} is T{i + 1}"));
        var c = MinimalEmissionTest.Analyze($"func same<{parameters}>(x: T0) -> T23\n    return x@move\n()");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.True(c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void IdentityClosureReusesItsScratchStorage()
    {
        var c = CompilationTestHelper.ParseSuccess("func same<A is B and C, B, C>(b: B) -> C\n    return b@move\n()");
        Assert.True(c.Bind().IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() => c.Binding.Bind(BindingMode.Final)));
    }

    // SPEC 8.2, 8.2.3 (DECISIONS R7-M157): a member or element access whose receiver's Type, through its Semantics layers, is a Type
    // parameter that the premises make a complete Type, directly or through a chain, a parenthesized receiver included, has that complete
    // Type as its receiver's published Type (BindAndAdaptNode's class form).
    [Theory]
    [InlineData("func f<T is Pair>(s: ref/T) -> i32\n    return s.a", "s.a", BoundTypeKind.Nominal)]
    [InlineData("func f<T is Pair>(s: T) -> i32\n    return (s).a", "(s).a", BoundTypeKind.Nominal)]
    [InlineData("func f<T is U, U is Pair>(s: ref/T) -> i32\n    return s.a", "s.a", BoundTypeKind.Nominal)]
    [InlineData("func f<T is Array<Pair>>(s: ref/T, i: isize) -> i32\n    return s[i].a", "s[i]", BoundTypeKind.Array)]
    [InlineData("func f<T is (Pair, i32)>(s: ref/T) -> i32\n    return s.0.a", "s.0", BoundTypeKind.Tuple)]
    public void AnAccessReceiverHasTheCompleteTypeItsIdentityPremisesMake(string source, string access, BoundTypeKind identical)
    {
        var c = CompilationTestHelper.BindSuccess("struct Pair\n    public var a: i32 = 1\n    public init() => ()\n" + source + "\n()");
        var node = (BinaryKoto)KotoTree.Walk(c.Kotonoha.RootKoto).Single(x => x is MemberAccessKoto or IndexKoto && x.ToString() == access);
        var receiver = HirTables.TypeOf(KotoHelper.UnwrapParentheses(node.Left));
        while (receiver is { Kind: BoundTypeKind.Semantics, Components.Count: 1 })
        {
            receiver = receiver.Components[0];
        }

        Assert.Equal(identical, receiver?.Kind);
    }

    // SPEC 8.2.3 (DECISIONS R7-M157): a warm rebind of an access whose receiver's Type an identity chain makes a complete Type allocates
    // nothing.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void AWarmRebindOfAnAccessThroughAnIdentityChainAllocatesNothing()
    {
        var c = CompilationTestHelper.BindSuccess(
            "struct Pair\n    public var a: i32 = 1\n    public init() => ()\n" +
            "func f<T is U, U is Array<Pair>>(s: ref/T, i: isize) -> i32\n    return s[i].a\n()");
        Assert.Equal(0, AllocationMeasurement.Measure(() => c.Binding.Bind(BindingMode.Final)));
    }

    [Fact]
    public void RefutedIdentityLeavesTheMemberInapplicable()
    {
        var c = MinimalEmissionTest.Analyze(Pair + "let p = Pair<i32, i64>.init(1, 2)\nlet r = p.pick()");
        Assert.Contains(c.Binding.Issues, x => x.Code == DiagnosticCode.NoApplicableOverload_Kd);
    }
}
