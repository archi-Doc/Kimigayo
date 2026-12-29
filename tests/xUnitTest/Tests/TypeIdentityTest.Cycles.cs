// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Diagnostics;
using Verification;
using Xunit;

namespace XunitTest;

// PLAN G881b (SPEC 8.2.3 Cycles and grounds, 8.3.2, 8.3.3, 8.5.2, 8.10, 15.6.4): an identity cycle through a projection
// (`T.(Cy2).X.(Mid).Next is T`) is no error, and the rows of its Types are the least fixpoint of ContractSolver's walk
// (EnumerateClosed), whichever Type a request enters first or spells.
public partial class TypeIdentityTest
{
    private const string CyclePrelude =
        "func consume<X>(x: X) => ()\ncontract Inner\n    associate F\n    Self.(Inner).F is Callable<(raw/u8) -> Self>\n" +
        "    func get(self: ref/Self) -> ref/Self.(Inner).F\ncontract Inner0\n    associate F\n" +
        "    func get(self: ref/Self) -> ref/Self.(Inner0).F\ncontract Mid\n    associate Next is Inner\ncontract Mid0\n" +
        "    associate Next is Inner0\ncontract Outer3\n    associate Next is Mid\ncontract Outer30\n" +
        "    associate Next is Mid0\ncontract Other\n    associate G\n    func put(self: ref/Self) -> i32\ncontract Other0\n" +
        "    associate G\ncontract MidO\n    associate Next is Other\ncontract MidO0\n    associate Next is Other0\n" +
        "contract OuterO\n    associate Next is MidO\ncontract OuterO0\n    associate Next is MidO0\n" +
        "func need<X>(x: ref/X)\n    X is Inner\n    return\nfunc needO<X>(x: ref/X)\n    X is Other\n    return\n";

    private const string Cy =
        "contract Cy\n    associate X is Inner\ncontract Cy0\n    associate X is Inner0\ncontract Cy2\n" +
        "    associate X is Mid\ncontract Cy20\n    associate X is Mid0\n";

    private const string C3 =
        "contract Ca\n    associate X is Mid\ncontract Ca0\n    associate X is Mid0\ncontract Cb\n    associate Y is MidO\n" +
        "contract Cc\n    associate Z is Ca\ncontract Cc0\n    associate Z is Ca0\nfunc needCa<X>(x: ref/X)\n    X is Ca\n" +
        "    return\n";

    private const string Q =
        "contract Q3\ncontract MidR\n    associate Next is Q3\ncontract Q2\n    associate H is MidR\ncontract Q20\n" +
        "contract MidQ\n    associate Next is Q2\ncontract MidQ0\n    associate Next is Q20\ncontract InnerQ\n" +
        "    associate G is MidQ\ncontract InnerQ0\n    associate G is MidQ0\ncontract Mid2Q\n    associate Next is InnerQ\n" +
        "contract Mid2Q0\n    associate Next is InnerQ0\ncontract CyQ\n    associate X is Mid2Q\ncontract CyQ0\n" +
        "    associate X is Mid2Q0\nfunc needQ2<X>(x: ref/X)\n    X is Q2\n    return\nfunc needQ3<X>(x: ref/X)\n" +
        "    X is Q3\n    return\n";

    private const string Qr =
        "contract MidQI\n    associate Next is Inner\ncontract MidQI0\n    associate Next is Inner0\ncontract InnerQI\n" +
        "    associate G is MidQI\ncontract InnerQI0\n    associate G is MidQI0\ncontract Mid2QI\n" +
        "    associate Next is InnerQI\ncontract Mid2QI0\n    associate Next is InnerQI0\ncontract CyQI\n" +
        "    associate X is Mid2QI\ncontract CyQI0\n    associate X is Mid2QI0\n";

    private const string Wr =
        "contract W2\n    func absorb(self: uniq/Self, p: raw/u8)\ncontract W20\n    func absorb(self: uniq/Self, p: i32)\n" +
        "contract MidW2\n    associate Next is W2\ncontract MidW20\n    associate Next is W20\ncontract CyW\n" +
        "    associate X is MidW2\ncontract CyW0\n    associate X is MidW20\n";

    private const string Ex =
        "contract CyE\n    associate X is Mid\n    Self.(CyE).X.(Mid).Next is Self\ncontract CyE0\n    associate X is Mid0\n" +
        "    Self.(CyE0).X.(Mid0).Next is Self\n";

    private const string Named =
        "contract NamedF\n    associate F\ncontract NamedG\n    associate G\n";

    private const string Selfs =
        "contract MidS[9]\n    associate Next is InnerS\ncontract InnerS[9]\n    associate G is MidS\nfunc needS<X>(x: ref/X)\n" +
        "    X is InnerS[0]\n    return\n";

    private const string Mk =
        "contract Mk[40]\n    associate Next is Mk\n    associate Up\n    associate G\n    Self.(Mk).Next.(Mk).Up is Self\n" +
        "    Self.(Mk).G is Callable<(raw/u8) -> Self.(Mk).Up>\n    func next(self: ref/Self) -> ref/Self.(Mk).Next\n" +
        "    func getG(self: ref/Self) -> ref/Self.(Mk).G\n";

    private const string Mx =
        "contract ZC\ncontract ZC0\ncontract B2\n    associate Y\ncontract A2\n    associate X is B2\n    associate Z is ZC\n" +
        "    Self.(A2).X.(B2).Y is Self.(A2).Z\ncontract A20\n    associate X is B2\n    associate Z is ZC0\n" +
        "    Self.(A20).X.(B2).Y is Self.(A20).Z\ncontract OuterA\n    associate N is A2\ncontract OuterA0\n" +
        "    associate N is A20\nfunc needZ<X>(x: ref/X)\n    X is ZC\n    return\n";

    private const string Mz =
        "contract ZC\ncontract ZC0\ncontract A3\n    associate X\n    associate Z is ZC\n    Self.(A3).X is Self.(A3).Z\n" +
        "contract A30\n    associate X\n    associate Z is ZC0\n    Self.(A30).X is Self.(A30).Z\ncontract OuterB\n" +
        "    associate N is A3\ncontract OuterB0\n    associate N is A30\nfunc needZ<X>(x: ref/X)\n    X is ZC\n    return\n";

    // Each row is a whole program after CyclePrelude; a valid row has no error, an invalid twin its records' codes. On G881's head
    // (63c42bdf1, the skip guard): hcy2, hcy2o, hw, hext and ambcy, invalid at that text, were accepted (class 1), the valid cy2, cy2o,
    // cy2m, cyget2, ambcyv, nestu, r3, r3o, r3x, r4, r4o, hr3bare, pm, pmr and ext rejected. Two-link cycle (cy2*, ord*: either
    // spelling, side, order and check order; discovery cyget2, amb*; nosup, selfsup: no evidence from a fact that needs its own
    // judgment), three-link cycle whose root has its Contract only through the cycle (c3*), rows that need two and three rounds (r3*,
    // r4*), a cycle reached through a prefix's mate (pm*), a requirement writer (hw*), a cycle a Contract premise supplies (ext*, an
    // extension round), a parameter identity beside the cycle (nest*: the readings' nested demands), and retention through each (h*:
    // the contract hands what the cycle supplies; the bare twins hand nothing with a raw input. From A3a each h* row is valid as its
    // bare twin, its raw argument carrying no Loan (SPEC 5): V by S1-h18 and S2-h5, FIRST A3a; until then I by 15.6 Addresses, rejected
    // at `y = 5`). Guards of the extension's reach beside the rounds: a recursive Contract supplying an identity at every depth (u-*,
    // rec*: the walk ends, the base's answers) and an identity a Contract supplies at a prefix of a mate's chain (mate*).
    public static TheoryData<string, string, string> CycleRows => new()
    {
        { "cy2", Cy + "func f<T>(t: ref/T)\n    T is Cy2\n    T.(Cy2).X.(Mid).Next is T\n    need(t)\n", string.Empty },
        { "cy2o", Cy + "func f<T>(t: ref/T)\n    T.(Cy2).X.(Mid).Next is T\n    T is Cy2\n    need(t)\n", string.Empty },
        { "cy2x", Cy + "func f<T>(x: ref/T.(Cy2).X.(Mid).Next)\n    T is Cy2\n    T.(Cy2).X.(Mid).Next is T\n    need(x)\n", string.Empty },
        { "cy2n", Cy + "func f<T>(t: ref/T)\n    T is Cy20\n    T.(Cy20).X.(Mid0).Next is T\n    need(t)\n", "UnprovenConstraint_Kd" },
        { "cy2m", Cy + "func f<T>(t: ref/T)\n    T is Cy2\n    T.(Cy2).X.(Mid).Next is T\n    need(t)\n    let g = t.get()\n    need(t)\n", string.Empty },
        { "cyget2", Cy + "func f<T>(t: ref/T)\n    T is Cy2\n    T.(Cy2).X.(Mid).Next is T\n    let g = t.get()\n    return\n", string.Empty },
        { "ord1", Cy + "func f<T>(t: ref/T, x: ref/T.(Cy2).X.(Mid).Next)\n    T is Cy2\n    T.(Cy2).X.(Mid).Next is T\n    need(x)\n    need(t)\n", string.Empty },
        { "ord2", Cy + "func f<T>(t: ref/T, x: ref/T.(Cy2).X.(Mid).Next)\n    T is Cy2\n    T.(Cy2).X.(Mid).Next is T\n    need(t)\n    need(x)\n", string.Empty },
        { "nestu", Cy + "func f<T, U>(u: ref/U)\n    T is Cy2\n    T.(Cy2).X.(Mid).Next is T\n    U is T\n    need(u)\n", string.Empty },
        { "nestun", Cy + "func f<T, U>(u: ref/U)\n    T is Cy20\n    T.(Cy20).X.(Mid0).Next is T\n    U is T\n    need(u)\n", "UnprovenConstraint_Kd" },
        { "nestp", Cy + "func f<T, U>(x: ref/U.(Inner).F)\n    T is Cy2\n    T.(Cy2).X.(Mid).Next is T\n    U is T\n    return\n", string.Empty },
        { "ambcy", Cy + Named + "func f<T>(t: ref/T, e: ref/T.F)\n    T is Cy2\n    T is NamedF\n    T.(Cy2).X.(Mid).Next is T\n    return\n", "AmbiguousBinding_Kd" },
        { "ambcyv", Cy + Named + "func f<T>(t: ref/T, e: ref/T.F)\n    T is Cy2\n    T is NamedG\n    T.(Cy2).X.(Mid).Next is T\n    return\n", string.Empty },
        { "nosup", Cy + "func f<T>(t: ref/T)\n    T.(Cy2).X.(Mid).Next is T\n    need(t)\n", "UnprovenConstraint_Kd UnprovenConstraint_Kd UnprovenConstraint_Kd" }, // R7-C3 (F's C2 ruling 255, Q13): the use's proof reads neither a failed premise nor the named unproven input, so its requirement is the remainder's own (23.1.2); the input fails no premise (ruling 252)
        { "nosupc", Cy + "func needCopy<X>(x: ref/X)\n    X is Copy\n    return\nfunc f<T>(t: ref/T)\n    T.(Cy2).X.(Mid).Next is T\n    need(t)\n    needCopy(t)\n", "UnprovenConstraint_Kd UnprovenConstraint_Kd UnprovenConstraint_Kd UnprovenConstraint_Kd" }, // R7-C3 (F's C2 rulings 254, 255): `T is Copy` has no premise: an independent requirement keeps its record (23.1.2)
        { "nosupi", Cy + "func needCopyV<X>(x: X)\n    X is Copy\n    return\nfunc f<T>(t: ref/T)\n    T.(Cy2).X.(Mid).Next is T\n    need(t)\n    needCopyV(1)\n", "UnprovenConstraint_Kd UnprovenConstraint_Kd UnprovenConstraint_Kd" }, // R7-C3 (F's C2 ruling 254): `i32 is Copy` is answered in the remainder, accepted
        { "selfsup", Selfs + "func f<T>(t: ref/T)\n    T.(InnerS).G.(MidS).Next is T\n    needS(t)\n", "UnprovenConstraint_Kd UnprovenConstraint_Kd" }, // R7-C3 (F's (c), ruling 230): no record at the use; its requirement check rests on f's reported failure (8.2.3, 23.1.2)
        { "hcy2", Cy + "func fjc2<T>(dst: uniq/T, p: raw/u8)\n    T is Cy2\n    T.(Cy2).X.(Mid).Next is T\n    return\nfunc fjc2Bad<T>(x: T) -> ()\n    T is Cy2\n    T.(Cy2).X.(Mid).Next is T\n    var t = x@move\n    var y: i32 = 1\n    var w: ref/i32 = y@ref\n    fjc2<T>(t@uniq, w@raw@raw/u8)\n    y = 5\n    consume(t@move)\n", string.Empty }, // I at A4's text (15.6 Addresses: the raw argument `w@raw@raw/u8` carries y's Loan into t); V by S1-h18 and S2-h5, FIRST A3a
        { "hcy2bare", Cy + "func fjc2<T>(dst: uniq/T, p: raw/u8)\n    T is Cy20\n    T.(Cy20).X.(Mid0).Next is T\n    return\nfunc fjc2Bad<T>(x: T) -> ()\n    T is Cy20\n    T.(Cy20).X.(Mid0).Next is T\n    var t = x@move\n    var y: i32 = 1\n    var w: ref/i32 = y@ref\n    fjc2<T>(t@uniq, w@raw@raw/u8)\n    y = 5\n    consume(t@move)\n", string.Empty },
        { "hcy2o", Cy + "func fjc2<T>(dst: uniq/T, p: raw/u8)\n    T.(Cy2).X.(Mid).Next is T\n    T is Cy2\n    return\nfunc fjc2Bad<T>(x: T) -> ()\n    T.(Cy2).X.(Mid).Next is T\n    T is Cy2\n    var t = x@move\n    var y: i32 = 1\n    var w: ref/i32 = y@ref\n    fjc2<T>(t@uniq, w@raw@raw/u8)\n    y = 5\n    consume(t@move)\n", string.Empty }, // I at A4's text (15.6 Addresses: the raw argument `w@raw@raw/u8` carries y's Loan into t); V by S1-h18 and S2-h5, FIRST A3a
        { "c3", C3 + "func f<T, U, V>(t: ref/T, u: ref/U, v: ref/V)\n    U is Cb\n    V is Cc\n    V.(Cc).Z is T\n    T.(Ca).X.(Mid).Next is U\n    U.(Cb).Y.(MidO).Next is V\n    need(u)\n    needO(v)\n    needCa(t)\n", string.Empty },
        { "c3o", C3 + "func f<T, U, V>(t: ref/T, u: ref/U, v: ref/V)\n    U.(Cb).Y.(MidO).Next is V\n    T.(Ca).X.(Mid).Next is U\n    V.(Cc).Z is T\n    V is Cc\n    U is Cb\n    need(u)\n    needO(v)\n    needCa(t)\n", string.Empty },
        { "c3n", C3 + "func f<T, U, V>(t: ref/T, u: ref/U, v: ref/V)\n    U is Cb\n    V is Cc0\n    V.(Cc0).Z is T\n    T.(Ca0).X.(Mid0).Next is U\n    U.(Cb).Y.(MidO).Next is V\n    need(u)\n", "UnprovenConstraint_Kd" },
        { "c3a", C3 + "func f<T, U, V>(t: ref/T, u: ref/U, v: ref/V)\n    U is Cb\n    V is Cc\n    V.(Cc).Z is T\n    T.(Ca).X.(Mid).Next is U\n    U.(Cb).Y.(MidO).Next is V\n    return\n", string.Empty },
        { "c3b", C3 + "func f<T, U, V>(t: ref/T, u: ref/U, v: ref/V)\n    U is Cb\n    V is Cc\n    T is Ca\n    T.(Ca).X.(Mid).Next is U\n    U.(Cb).Y.(MidO).Next is V\n    need(u)\n    needO(v)\n    needCa(t)\n", string.Empty },
        { "c3c", C3 + "func f<T, U, V>(t: ref/T, u: ref/U, v: ref/V)\n    U is Cb\n    V is Cc\n    T is Ca\n    V.(Cc).Z is T\n    T.(Ca).X.(Mid).Next is U\n    U.(Cb).Y.(MidO).Next is V\n    need(u)\n    needO(v)\n    needCa(t)\n", string.Empty },
        { "c3d2", C3 + "func f<T, U, V>(t: ref/T, u: ref/U, v: ref/V)\n    U is Cb\n    V is Cc\n    V.(Cc).Z is T\n    T.(Ca).X.(Mid).Next is U\n    need(u)\n    needCa(t)\n", string.Empty },
        { "c3d", C3 + "func f<T, U, V>(t: ref/T, u: ref/U, v: ref/V)\n    U is Cb\n    V is Cc\n    V.(Cc).Z is T\n    T.(Ca).X.(Mid).Next is U\n    need(u)\n    needO(v)\n    needCa(t)\n", "UnprovenConstraint_Kd" },
        { "c3x", C3 + "func f<T, U, V>(x: ref/T.(Ca).X.(Mid).Next, y: ref/U.(Cb).Y.(MidO).Next, z: ref/V.(Cc).Z)\n    U is Cb\n    V is Cc\n    V.(Cc).Z is T\n    T.(Ca).X.(Mid).Next is U\n    U.(Cb).Y.(MidO).Next is V\n    need(x)\n    needO(y)\n    needCa(z)\n", string.Empty },
        { "hc3", C3 + "func fc3<T, U, V>(dst: uniq/U, p: raw/u8)\n    U is Cb\n    V is Cc\n    V.(Cc).Z is T\n    T.(Ca).X.(Mid).Next is U\n    U.(Cb).Y.(MidO).Next is V\n    return\nfunc fc3Bad<T, U, V>(x: U) -> ()\n    U is Cb\n    V is Cc\n    V.(Cc).Z is T\n    T.(Ca).X.(Mid).Next is U\n    U.(Cb).Y.(MidO).Next is V\n    var t = x@move\n    var y: i32 = 1\n    var w: ref/i32 = y@ref\n    fc3<T, U, V>(t@uniq, w@raw@raw/u8)\n    y = 5\n    consume(t@move)\n", string.Empty }, // I at A4's text (15.6 Addresses: the raw argument `w@raw@raw/u8` carries y's Loan into t); V by S1-h18 and S2-h5, FIRST A3a
        { "hc3bare", C3 + "func fc3<T, U, V>(dst: uniq/U, p: raw/u8)\n    U is Cb\n    V is Cc0\n    V.(Cc0).Z is T\n    T.(Ca0).X.(Mid0).Next is U\n    U.(Cb).Y.(MidO).Next is V\n    return\nfunc fc3Bad<T, U, V>(x: U) -> ()\n    U is Cb\n    V is Cc0\n    V.(Cc0).Z is T\n    T.(Ca0).X.(Mid0).Next is U\n    U.(Cb).Y.(MidO).Next is V\n    var t = x@move\n    var y: i32 = 1\n    var w: ref/i32 = y@ref\n    fc3<T, U, V>(t@uniq, w@raw@raw/u8)\n    y = 5\n    consume(t@move)\n", string.Empty },
        { "r3", Q + "func f<T>(t: ref/T)\n    T is CyQ\n    T.(CyQ).X.(Mid2Q).Next is T\n    T.(InnerQ).G.(MidQ).Next is T\n    needQ2(t)\n", string.Empty },
        { "r3o", Q + "func f<T>(t: ref/T)\n    T.(InnerQ).G.(MidQ).Next is T\n    T.(CyQ).X.(Mid2Q).Next is T\n    T is CyQ\n    needQ2(t)\n", string.Empty },
        { "r3x", Q + "func f<T>(x: ref/T.(InnerQ).G.(MidQ).Next)\n    T is CyQ\n    T.(CyQ).X.(Mid2Q).Next is T\n    T.(InnerQ).G.(MidQ).Next is T\n    needQ2(x)\n", string.Empty },
        { "r3n", Q + "func f<T>(t: ref/T)\n    T is CyQ0\n    T.(CyQ0).X.(Mid2Q0).Next is T\n    T.(InnerQ0).G.(MidQ0).Next is T\n    needQ2(t)\n", "UnprovenConstraint_Kd" },
        { "r4", Q + "func f<T>(t: ref/T)\n    T is CyQ\n    T.(CyQ).X.(Mid2Q).Next is T\n    T.(InnerQ).G.(MidQ).Next is T\n    T.(Q2).H.(MidR).Next is T\n    needQ3(t)\n", string.Empty },
        { "r4o", Q + "func f<T>(t: ref/T)\n    T.(Q2).H.(MidR).Next is T\n    T.(InnerQ).G.(MidQ).Next is T\n    T.(CyQ).X.(Mid2Q).Next is T\n    T is CyQ\n    needQ3(t)\n", string.Empty },
        { "r4n", Q + "func f<T>(t: ref/T)\n    T is CyQ\n    T.(CyQ).X.(Mid2Q).Next is T\n    T.(Q2).H.(MidR).Next is T\n    needQ3(t)\n", "UnprovenConstraint_Kd UnprovenConstraint_Kd UnprovenConstraint_Kd" }, // R7-C3 (F's C2 ruling 255, Q13): the use's proof reads neither a failed premise nor the named unproven input, so its requirement is the remainder's own (23.1.2); the input fails no premise (ruling 252): r4n's only failure is `T is Q2`, unproven
        { "hr3", Qr + "func fq<T>(dst: uniq/T, p: raw/u8)\n    T is CyQI\n    T.(CyQI).X.(Mid2QI).Next is T\n    T.(InnerQI).G.(MidQI).Next is T\n    return\nfunc fqBad<T>(x: T) -> ()\n    T is CyQI\n    T.(CyQI).X.(Mid2QI).Next is T\n    T.(InnerQI).G.(MidQI).Next is T\n    var t = x@move\n    var y: i32 = 1\n    var w: ref/i32 = y@ref\n    fq<T>(t@uniq, w@raw@raw/u8)\n    y = 5\n    consume(t@move)\n", string.Empty }, // I at A4's text (15.6 Addresses: the raw argument `w@raw@raw/u8` carries y's Loan into t); V by S1-h18 and S2-h5, FIRST A3a
        { "hr3bare", Qr + "func fq<T>(dst: uniq/T, p: raw/u8)\n    T is CyQI0\n    T.(CyQI0).X.(Mid2QI0).Next is T\n    T.(InnerQI0).G.(MidQI0).Next is T\n    return\nfunc fqBad<T>(x: T) -> ()\n    T is CyQI0\n    T.(CyQI0).X.(Mid2QI0).Next is T\n    T.(InnerQI0).G.(MidQI0).Next is T\n    var t = x@move\n    var y: i32 = 1\n    var w: ref/i32 = y@ref\n    fq<T>(t@uniq, w@raw@raw/u8)\n    y = 5\n    consume(t@move)\n", string.Empty },
        { "pm", Cy + "func f<T, W>(w: ref/W, p: raw/u8) -> T\n    T is Cy2\n    T.(Cy2).X.(Mid).Next is T\n    W is T.(Inner).F\n    return w(p)\n", string.Empty },
        { "pmr", Cy + "func f<T, W>(w: ref/W, p: raw/u8) -> T\n    T is Cy2\n    T.(Cy2).X.(Mid).Next is T\n    T.(Inner).F is W\n    return w(p)\n", string.Empty },
        { "pmn", Cy + "func f<T, W>(w: ref/W, p: raw/u8) -> T\n    T is Cy20\n    T.(Cy20).X.(Mid0).Next is T\n    W is T.(Inner).F\n    return w(p)\n", "NotCallable_Kd UnprovenConstraint_Kd" }, // R7-C3 (C2 rulings 245 (i), 250 (2), Q13): as fcn, the clause projections' records go (8.2.3 "once")
        { "hw", Wr + "func fw<T>(dst: uniq/T, p: raw/u8)\n    T is CyW\n    T.(CyW).X.(MidW2).Next is T\n    return\nfunc fwBad<T>(x: T) -> ()\n    T is CyW\n    T.(CyW).X.(MidW2).Next is T\n    var t = x@move\n    var y: i32 = 1\n    var w: ref/i32 = y@ref\n    fw<T>(t@uniq, w@raw@raw/u8)\n    y = 5\n    consume(t@move)\n", string.Empty }, // I at A4's text (15.6 Addresses: the raw argument `w@raw@raw/u8` carries y's Loan into t); V by S1-h18 and S2-h5, FIRST A3a
        { "hwbare", Wr + "func fw<T>(dst: uniq/T, p: raw/u8)\n    T is CyW0\n    T.(CyW0).X.(MidW20).Next is T\n    return\nfunc fwBad<T>(x: T) -> ()\n    T is CyW0\n    T.(CyW0).X.(MidW20).Next is T\n    var t = x@move\n    var y: i32 = 1\n    var w: ref/i32 = y@ref\n    fw<T>(t@uniq, w@raw@raw/u8)\n    y = 5\n    consume(t@move)\n", string.Empty },
        { "ext", Ex + "func f<T>(t: ref/T)\n    T is CyE\n    need(t)\n", string.Empty },
        { "extn", Ex + "func f<T>(t: ref/T)\n    T is CyE0\n    need(t)\n", "UnprovenConstraint_Kd" },
        { "hext", Ex + "func fe<T>(dst: uniq/T, p: raw/u8)\n    T is CyE\n    return\nfunc feBad<T>(x: T) -> ()\n    T is CyE\n    var t = x@move\n    var y: i32 = 1\n    var w: ref/i32 = y@ref\n    fe<T>(t@uniq, w@raw@raw/u8)\n    y = 5\n    consume(t@move)\n", string.Empty }, // I at A4's text (15.6 Addresses: the raw argument `w@raw@raw/u8` carries y's Loan into t); V by S1-h18 and S2-h5, FIRST A3a
        { "hextbare", Ex + "func fe<T>(dst: uniq/T, p: raw/u8)\n    T is CyE0\n    return\nfunc feBad<T>(x: T) -> ()\n    T is CyE0\n    var t = x@move\n    var y: i32 = 1\n    var w: ref/i32 = y@ref\n    fe<T>(t@uniq, w@raw@raw/u8)\n    y = 5\n    consume(t@move)\n", string.Empty },
        // u-callee's bound (G1406-19; predicted on 5e before any run): each root closes once per publication within one budget,
        // PremiseClosureLimit rounds and re-rootings together that a re-rooting never resets, so the row stays accepted in about commit 4's
        // time (0.015 s); 5c restarted the rounds at each re-rooting (33 x 33 rounds) and did not finish in 10 minutes. e2-7 (G1406-56,
        // SPEC 8.3.3): fu's lookups ask no judgment of T's cut closure (neither Position nor an arithmetic Contract holds a `next` or a
        // `getG`, so no PrimitiveInteger judgment is asked), so its result depends on no answer the limit cuts.
        { "u-callee", Mk + "func fu<T>(dst: uniq/T.(Mk).Next, p: raw/u8, src: ref/T)\n    T is Mk\n    let a = src.next()\n    let b = a.next()\n    let g = b.getG()\n    dst@follow = g(p)\n", string.Empty },
        { "u-bad", Mk + "func fu<T>(dst: uniq/T.(Mk).Next, p: raw/u8, src: ref/T)\n    T is Mk\n    let a = src.next()\n    let b = a.next()\n    let g = b.getG()\n    dst@follow = g(p)\nfunc fuBad<T>(x: T.(Mk).Next, s: ref/T) -> ()\n    T is Mk\n    var t = x@move\n    var y: i32 = 1\n    var w: ref/i32 = y@ref\n    fu<T>(t@uniq, w@raw@raw/u8, s)\n    y = 5\n    consume(t@move)\n", "OwnershipDepthLimit_Kd" }, // e2-7 (G1406-56, G1406-53 S5, G1406-70; SPEC 8.3.3, 15.6.4, 23.1.2): a5-calllimit's xd5y; fu is valid and clean (u-callee); fuBad's call is u-con's rule: fu's retention reads T's closure past the round bound, so its contract is Deep, a resource failure at the call (OwnershipDepthLimit_Kd); Q13: the call's record is added on a rejected program, counted. `y = 5`'s conflict, which rested on the raw argument carrying y's Loan into t, went: V at `y = 5` by S1-h18 and S2-h5, FIRST A3a
        // e2-7 (G1406-56 x1-dep; SPEC 8.7.4, 8.3.3): fu's `src.tryResolve(0)` finds HasTry's requirement, and Position's would join if T
        // were PrimitiveInteger, so the lookup's result depends on that judgment, which T's cut closure leaves Unknown: a resource failure
        // at fu's member, which the callee keeps where its call resolves it (G1406-54). Before, the Resolved callee hid it, and the call
        // published a PrerequisiteUnavailable_Kd resting on a cause with no record. fuBad's call is u-con's rule (G1406-65, G1406-66,
        // G1406-70): its Loan judgment reads fu's signature, not fu's failed body, so it is independent (SPEC 23.1.2), and fu's retention
        // reads T's cut closure, a Deep contract: a resource failure at the call (OwnershipDepthLimit_Kd), as on dev (a5-calllimit's xd1
        // without `let q`); Q13: records added on a rejected program, counted. `y = 5`'s conflict on its found rows went with the raw
        // argument's Loan (V at `y = 5` by S1-h18 and S2-h5, FIRST A3a).
        { "x1-dep", Mk + "contract HasTry\n    func tryResolve(self: ref/Self, length: isize) -> Option<isize>\nfunc fu<T>(dst: uniq/T.(Mk).Next, p: raw/u8, src: ref/T)\n    T is Mk\n    T is HasTry\n    let r = src.tryResolve(0)\n    let a = src.next()\n    let b = a.next()\n    let g = b.getG()\n    dst@follow = g(p)\nfunc fuBad<T>(x: T.(Mk).Next, s: ref/T) -> ()\n    T is Mk\n    T is HasTry\n    var t = x@move\n    var y: i32 = 1\n    var w: ref/i32 = y@ref\n    fu<T>(t@uniq, w@raw@raw/u8, s)\n    y = 5\n    consume(t@move)\n", "AnalysisLimit_Kd OwnershipDepthLimit_Kd" },
        { "u-con", Mk + "func fu<T>(dst: uniq/T.(Mk).Next, p: raw/u8, src: ref/T)\n    T is Mk\n    return\nfunc fuBad<T>(x: T.(Mk).Next, s: ref/T) -> ()\n    T is Mk\n    var t = x@move\n    var y: i32 = 1\n    var w: ref/i32 = y@ref\n    fu<T>(t@uniq, w@raw@raw/u8, s)\n    y = 5\n    consume(t@move)\n", "OwnershipDepthLimit_Kd" }, // e2-7 (G1406-53 S4, G1406-70; SPEC 8.3.3, 15.6.4, 23.1.2): a5-calllimit's xd4y. fu's handed signatures read T's closure, which the round limit cuts: the walk keeps its found rows and the cut reading's Type is a part past the bound, so the contract is Deep (BU-274, R7-M125), a resource failure at the call (OwnershipDepthLimit_Kd; the retention walk runs after the pass, where its refusal records nothing). G at `T.(Mk).Next.(Mk).Next` hands `(raw/u8) -> T.(Mk).Next.(Mk).Next.(Mk).Up`, identical with T.(Mk).Next before the limit, so the walk finds the row through which p would reach t; the call's record is added on a rejected program, counted. `y = 5`'s conflict (p's Loan of y retained in t, which 8322a93837's whole-contract Limit lost: Q13's lost independent record) went: a raw value carries no Loan, V at `y = 5` by S1-h18 and S2-h5, FIRST A3a
        // u-con's Q13 guard with a safe argument (ruling 80): fu takes w itself, a `ref/i32`, and w is used below `y = 5`, so the
        // write conflicts with w's live shared Loan on y (SPEC 15.6.2; I), a record independent of fu's whole-contract Limit (23.1.2),
        // which must not lose it.
        { "u-con-ref", Mk + "func fu<T>(dst: uniq/T.(Mk).Next, p: ref/i32, src: ref/T)\n    T is Mk\n    return\nfunc fuBad<T>(x: T.(Mk).Next, s: ref/T) -> ()\n    T is Mk\n    var t = x@move\n    var y: i32 = 1\n    var w: ref/i32 = y@ref\n    fu<T>(t@uniq, w, s)\n    y = 5\n    consume(t@move)\n    consume(w)\n", "ComparisonLoanConflict_Kd OwnershipDepthLimit_Kd" },
        { "xd6", Mk + "func fz<T>(n: i32)\n    T is Mk\n    return\nfunc fzUse<T>(s: ref/T)\n    T is Mk\n    fz<T>(1)\n", string.Empty }, // e2-7 (G1406-70, BU-274's gate; SPEC 8.3.3, 15.6.4): a5-calllimit's xd6; fz's walk reads T's cut closure, but no input carries a Loan or an address and no output can hold one, so no check reads the part past the bound and no record is allowed
        { "xd6b", Mk + "func fz2<T>(r: ref/i32)\n    T is Mk\n    return\nfunc fz2Use<T>(s: ref/T)\n    T is Mk\n    var y: i32 = 1\n    fz2<T>(y@ref)\n    y = 2\n", string.Empty }, // e2-7 (G1406-70, BU-274's gate; SPEC 8.3.3, 15.6.4, 15.6.2): a5-calllimit's xd6b; fz2's result is Unit and it may write through no input, so no holder carries and `y = 2` meets no Loan under any retention: no record (8322a93837's whole-contract Limit gave OwnershipDepthLimit_Kd at the call)
        { "recn", Mk + "func f<T>(t: ref/T)\n    T is Mk\n    need(t)\n", "AnalysisLimit_Kd" }, // e2-7 (G1406-53 S4, G1406-26 D1, SPEC 8.3.3; Q13 class 4, counted): Mk's `Self.(Mk).Next.(Mk).Up is Self` gives T a closure the round limit cuts, so `T is Inner` is Unknown over a Limited reading; D1 refuses that negative answer, a resource failure at the same use, where dev read the cut rows as a refutation (UnprovenConstraint_Kd). The program stays rejected
        { "recv", Mk + "func f<T>(x: ref/T.(Mk).Next.(Mk).Up)\n    T is Mk\n    T is Inner\n    need(x)\n", string.Empty },
        { "pathq", "contract Pq[70]\n    associate Next is Pq\n    associate Up\n    Self.(Pq).Up is Self.(Pq).Next.(Pq).Next.(Pq).Up\nfunc f<T>(x: ref/T.(Pq).Up)\n    T is Pq\n    return\n", string.Empty },
        { "pathqn", "contract Pq[70]\n    associate Next is Pq\n    associate Up\n    Self.(Pq).Up is Self.(Pq).Next.(Pq).Next.(Pq).Up\nfunc f<T>(x: ref/T.(Pq).Up)\n    T is Pq\n    need(x)\n", "AnalysisLimit_Kd" },
        { "matexf", Mx + "func f<T, U>(x: ref/U.(B2).Y)\n    T is OuterA\n    U is T.(OuterA).N.(A2).X\n    needZ(x)\n", string.Empty },
        { "matexn", Mx + "func f<T, U>(x: ref/U.(B2).Y)\n    T is OuterA0\n    T.(OuterA0).N.(A20).X is U\n    needZ(x)\n", "UnprovenConstraint_Kd" },
        { "matez", Mz + "func f<T, U>(u: ref/U)\n    T is OuterB\n    T.(OuterB).N.(A3).X is U\n    needZ(u)\n", string.Empty },
        { "matezf", Mz + "func f<T, U>(u: ref/U)\n    T is OuterB\n    U is T.(OuterB).N.(A3).X\n    needZ(u)\n", string.Empty },
        { "matezp", Mz + "func f<T, U>(x: ref/T.(OuterB).N.(A3).X)\n    T is OuterB\n    T.(OuterB).N.(A3).X is U\n    needZ(x)\n", string.Empty },
        { "matez2", Mz + "func f<T, U>(u: ref/U, x: ref/T.(OuterB).N.(A3).X)\n    T is OuterB\n    T.(OuterB).N.(A3).X is U\n    needZ(u)\n    needZ(x)\n", string.Empty },
        { "matez3", Mz + "func f<T, U>(u: ref/U, x: ref/T.(OuterB).N.(A3).X)\n    T is OuterB\n    T.(OuterB).N.(A3).X is U\n    needZ(x)\n    needZ(u)\n", string.Empty },
        { "matezn", Mz + "func f<T, U>(u: ref/U)\n    T is OuterB0\n    T.(OuterB0).N.(A30).X is U\n    needZ(u)\n", "UnprovenConstraint_Kd" },
    };

    [Theory]
    [MemberData(nameof(CycleRows))]
    [MemberData(nameof(CycleReviewRows))]
    public void ACycleThroughAProjectionHasItsLeastFixpointRows(string row, string source, string codes)
    {
        var c = MinimalEmissionTest.Analyze(ContractChain.Expand(CyclePrelude + source + "public func main() => ()\n"));
        var found = string.Join(" ", CompilationTestHelper.PublishedErrors(c).Select(static x => x.Code).Order(StringComparer.Ordinal));
        Assert.True(codes == found, row + ": " + found);
    }

    // R7-C3 C7 (rv.tp3-u, V; SPEC 8.2.3, 10.7): the Owned erasure of an anonymous function whose header names a Type identical with the
    // pair's target (`U is W`) reads the capability work its judge judged (JudgedCapabilityKey); with the written atom no longer judged
    // it read the written proposition's key and found no work: InternalInvariant_Kd. The program's remaining record is D-779's (G999).
    [Fact]
    public void AnErasureReadsTheCapabilityWorkItsJudgeJudged()
    {
        var c = MinimalEmissionTest.Analyze("func pick<s/T>(x: s/T, g: (T) -> ())\n    s is ref or uniq\n    ()\nfunc f<U, W>(x: ref{origin a}/U)\n    U is W\n" +
            "    pick(x, func (v: U) => ())\npublic func main() => ()\n");
        Assert.DoesNotContain(CompilationTestHelper.PublishedErrors(c), static x => x.Code == "InternalInvariant_Kd");
    }

    private const string ExposurePrelude =
        "func consume<X>(x: X) => ()\ncontract Inner\n    associate F\n    Self.(Inner).F is Callable<(raw/u8) -> Self>\n" +
        "    func get(self: ref/Self) -> ref/Self.(Inner).F\n";

    // PLAN G881b (the Middle's C-335 consent, B1): a cycle form above (hcy2, hw, hext, ambcy) beside a two-link mate written Q last
    // (`S.(OuterP).Next.(MidP).Next is Q`), which G881's row (5) newly proves. Before G881 each invalid program was rejected only by
    // that mate's false UnprovenConstraint_Kd, and G881's head (the skip guard) accepted it: the cycle's rows rejected it until A3a.
    // The valid partners (x-exp, the bare twins, x-cy-need-exp) stay or become accepted; a direct twin (-d: the cycle's fact also
    // written) kept its record until A3a. From A3a the raw argument carries no Loan (SPEC 5, S1-h18; S2-h5), so every retention row
    // (x-cy-ret*, x-hw*, x-hext*, with their -d twins) is valid as its bare twin (FIRST A3a; I until then by 15.6 Addresses), and
    // x-cy-amb* keep AmbiguousBinding_Kd. Each row is a whole program after ExposurePrelude.
    public static TheoryData<string, string, string> CycleExposureRows => new()
    {
        { "x-cy-ret-exp", "contract Inner0\n    associate F\n    func get(self: ref/Self) -> ref/Self.(Inner0).F\ncontract Mid\n    associate Next is Inner\ncontract Mid0\n    associate Next is Inner0\ncontract Outer3\n    associate Next is Mid\ncontract Cy2\n    associate X is Mid\ncontract Cy20\n    associate X is Mid0\ncontract NamedF\n    associate F\ncontract Plain\n    func tag(self: ref/Self) -> i32\ncontract MidP\n    associate Next is Plain\ncontract OuterP\n    associate Next is MidP\nfunc need<X>(x: ref/X)\n    X is Inner\n    return\nfunc needP<X>(x: ref/X)\n    X is Plain\n    return\nfunc fj<T, S, Q>(dst: uniq/T, p: raw/u8, q: ref/Q)\n    T is Cy2\n    T.(Cy2).X.(Mid).Next is T\n    S is OuterP\n    S.(OuterP).Next.(MidP).Next is Q\n    needP(q)\n    return\nfunc fjBad<T, S>(x: T, s: ref/S.(OuterP).Next.(MidP).Next) -> ()\n    T is Cy2\n    T.(Cy2).X.(Mid).Next is T\n    S is OuterP\n    var t = x@move\n    var y: i32 = 1\n    var w: ref/i32 = y@ref\n    fj<T, S, S.(OuterP).Next.(MidP).Next>(t@uniq, w@raw@raw/u8, s)\n    y = 5\n    consume(t@move)\npublic func main() => ()\n", string.Empty }, // I at A4's text (15.6 Addresses: the raw argument `w@raw@raw/u8` carries y's Loan into t); V by S1-h18 and S2-h5, FIRST A3a
        { "x-cy-amb-exp", "contract Inner0\n    associate F\n    func get(self: ref/Self) -> ref/Self.(Inner0).F\ncontract Mid\n    associate Next is Inner\ncontract Mid0\n    associate Next is Inner0\ncontract Outer3\n    associate Next is Mid\ncontract Cy2\n    associate X is Mid\ncontract Cy20\n    associate X is Mid0\ncontract NamedF\n    associate F\ncontract Plain\n    func tag(self: ref/Self) -> i32\ncontract MidP\n    associate Next is Plain\ncontract OuterP\n    associate Next is MidP\nfunc need<X>(x: ref/X)\n    X is Inner\n    return\nfunc needP<X>(x: ref/X)\n    X is Plain\n    return\nfunc f<T, S, Q>(t: ref/T, e: ref/T.F, q: ref/Q)\n    T is NamedF\n    T is Cy2\n    T.(Cy2).X.(Mid).Next is T\n    S is OuterP\n    S.(OuterP).Next.(MidP).Next is Q\n    needP(q)\n    return\npublic func main() => ()\n", "AmbiguousBinding_Kd" },
        { "x-cy-ret-sep", "contract Inner0\n    associate F\n    func get(self: ref/Self) -> ref/Self.(Inner0).F\ncontract Mid\n    associate Next is Inner\ncontract Mid0\n    associate Next is Inner0\ncontract Outer3\n    associate Next is Mid\ncontract Cy2\n    associate X is Mid\ncontract Cy20\n    associate X is Mid0\ncontract NamedF\n    associate F\ncontract Plain\n    func tag(self: ref/Self) -> i32\ncontract MidP\n    associate Next is Plain\ncontract OuterP\n    associate Next is MidP\nfunc need<X>(x: ref/X)\n    X is Inner\n    return\nfunc needP<X>(x: ref/X)\n    X is Plain\n    return\nfunc fj<T>(dst: uniq/T, p: raw/u8)\n    T is Cy2\n    T.(Cy2).X.(Mid).Next is T\n    return\nfunc fjBad<T>(x: T) -> ()\n    T is Cy2\n    T.(Cy2).X.(Mid).Next is T\n    var t = x@move\n    var y: i32 = 1\n    var w: ref/i32 = y@ref\n    fj<T>(t@uniq, w@raw@raw/u8)\n    y = 5\n    consume(t@move)\nfunc g<S, Q>(q: ref/Q)\n    S is OuterP\n    S.(OuterP).Next.(MidP).Next is Q\n    needP(q)\npublic func main() => ()\n", string.Empty }, // I at A4's text (15.6 Addresses: the raw argument `w@raw@raw/u8` carries y's Loan into t); V by S1-h18 and S2-h5, FIRST A3a
        { "x-hw-exp", "contract Mid\n    associate Next is Inner\ncontract W2\n    func absorb(self: uniq/Self, p: raw/u8)\ncontract W20\n    func absorb(self: uniq/Self, p: i32)\ncontract MidW2\n    associate Next is W2\ncontract MidW20\n    associate Next is W20\ncontract CyW\n    associate X is MidW2\ncontract CyW0\n    associate X is MidW20\ncontract CyE\n    associate X is Mid\n    Self.(CyE).X.(Mid).Next is Self\ncontract Plain\n    func tag(self: ref/Self) -> i32\ncontract MidP\n    associate Next is Plain\ncontract OuterP\n    associate Next is MidP\nfunc needP<X>(x: ref/X)\n    X is Plain\n    return\nfunc fj<T, S, Q>(dst: uniq/T, p: raw/u8, q: ref/Q) -> i32\n    T is CyW\n    T.(CyW).X.(MidW2).Next is T\n    S is OuterP\n    S.(OuterP).Next.(MidP).Next is Q\n    needP(q)\n    return 0\nfunc fjBad<T, S>(x: T, s: ref/S.(OuterP).Next.(MidP).Next) -> ()\n    T is CyW\n    T.(CyW).X.(MidW2).Next is T\n    S is OuterP\n    var t = x@move\n    var y: i32 = 1\n    var w: ref/i32 = y@ref\n    let k = fj<T, S, S.(OuterP).Next.(MidP).Next>(t@uniq, w@raw@raw/u8, s)\n    y = 5\n    consume(t@move)\npublic func main() => ()\n", string.Empty }, // I at A4's text (15.6 Addresses: the raw argument `w@raw@raw/u8` carries y's Loan into t); V by S1-h18 and S2-h5, FIRST A3a
        { "x-hext-exp", "contract Mid\n    associate Next is Inner\ncontract W2\n    func absorb(self: uniq/Self, p: raw/u8)\ncontract W20\n    func absorb(self: uniq/Self, p: i32)\ncontract MidW2\n    associate Next is W2\ncontract MidW20\n    associate Next is W20\ncontract CyW\n    associate X is MidW2\ncontract CyW0\n    associate X is MidW20\ncontract CyE\n    associate X is Mid\n    Self.(CyE).X.(Mid).Next is Self\ncontract Plain\n    func tag(self: ref/Self) -> i32\ncontract MidP\n    associate Next is Plain\ncontract OuterP\n    associate Next is MidP\nfunc needP<X>(x: ref/X)\n    X is Plain\n    return\nfunc fj<T, S, Q>(dst: uniq/T, p: raw/u8, q: ref/Q) -> i32\n    T is CyE\n    S is OuterP\n    S.(OuterP).Next.(MidP).Next is Q\n    needP(q)\n    return 0\nfunc fjBad<T, S>(x: T, s: ref/S.(OuterP).Next.(MidP).Next) -> ()\n    T is CyE\n    S is OuterP\n    var t = x@move\n    var y: i32 = 1\n    var w: ref/i32 = y@ref\n    let k = fj<T, S, S.(OuterP).Next.(MidP).Next>(t@uniq, w@raw@raw/u8, s)\n    y = 5\n    consume(t@move)\npublic func main() => ()\n", string.Empty }, // I at A4's text (15.6 Addresses: the raw argument `w@raw@raw/u8` carries y's Loan into t); V by S1-h18 and S2-h5, FIRST A3a
        { "x-hw-call", "contract Mid\n    associate Next is Inner\ncontract W2\n    func absorb(self: uniq/Self, p: raw/u8)\ncontract W20\n    func absorb(self: uniq/Self, p: i32)\ncontract MidW2\n    associate Next is W2\ncontract MidW20\n    associate Next is W20\ncontract CyW\n    associate X is MidW2\ncontract CyW0\n    associate X is MidW20\ncontract CyE\n    associate X is Mid\n    Self.(CyE).X.(Mid).Next is Self\ncontract Plain\n    func tag(self: ref/Self) -> i32\ncontract MidP\n    associate Next is Plain\ncontract OuterP\n    associate Next is MidP\nfunc needP<X>(x: ref/X)\n    X is Plain\n    return\nfunc fj<T, S, Q>(dst: uniq/T, p: raw/u8, q: ref/Q) -> i32\n    T is CyW\n    T.(CyW).X.(MidW2).Next is T\n    S is OuterP\n    S.(OuterP).Next.(MidP).Next is Q\n    return q.tag()\nfunc fjBad<T, S>(x: T, s: ref/S.(OuterP).Next.(MidP).Next) -> ()\n    T is CyW\n    T.(CyW).X.(MidW2).Next is T\n    S is OuterP\n    var t = x@move\n    var y: i32 = 1\n    var w: ref/i32 = y@ref\n    let k = fj<T, S, S.(OuterP).Next.(MidP).Next>(t@uniq, w@raw@raw/u8, s)\n    y = 5\n    consume(t@move)\npublic func main() => ()\n", string.Empty }, // I at A4's text (15.6 Addresses: the raw argument `w@raw@raw/u8` carries y's Loan into t); V by S1-h18 and S2-h5, FIRST A3a
        { "x-exp", "contract Inner0\n    associate F\n    func get(self: ref/Self) -> ref/Self.(Inner0).F\ncontract Mid\n    associate Next is Inner\ncontract Mid0\n    associate Next is Inner0\ncontract Outer3\n    associate Next is Mid\ncontract Cy2\n    associate X is Mid\ncontract Cy20\n    associate X is Mid0\ncontract NamedF\n    associate F\ncontract Plain\n    func tag(self: ref/Self) -> i32\ncontract MidP\n    associate Next is Plain\ncontract OuterP\n    associate Next is MidP\nfunc need<X>(x: ref/X)\n    X is Inner\n    return\nfunc needP<X>(x: ref/X)\n    X is Plain\n    return\nfunc g<S, Q>(q: ref/Q)\n    S is OuterP\n    S.(OuterP).Next.(MidP).Next is Q\n    needP(q)\npublic func main() => ()\n", string.Empty },
        { "x-cy-ret-exp-bare", "contract Inner0\n    associate F\n    func get(self: ref/Self) -> ref/Self.(Inner0).F\ncontract Mid\n    associate Next is Inner\ncontract Mid0\n    associate Next is Inner0\ncontract Outer3\n    associate Next is Mid\ncontract Cy2\n    associate X is Mid\ncontract Cy20\n    associate X is Mid0\ncontract NamedF\n    associate F\ncontract Plain\n    func tag(self: ref/Self) -> i32\ncontract MidP\n    associate Next is Plain\ncontract OuterP\n    associate Next is MidP\nfunc need<X>(x: ref/X)\n    X is Inner\n    return\nfunc needP<X>(x: ref/X)\n    X is Plain\n    return\nfunc fj<T, S, Q>(dst: uniq/T, p: raw/u8, q: ref/Q)\n    T is Cy20\n    T.(Cy20).X.(Mid0).Next is T\n    S is OuterP\n    S.(OuterP).Next.(MidP).Next is Q\n    needP(q)\n    return\nfunc fjBad<T, S>(x: T, s: ref/S.(OuterP).Next.(MidP).Next) -> ()\n    T is Cy20\n    T.(Cy20).X.(Mid0).Next is T\n    S is OuterP\n    var t = x@move\n    var y: i32 = 1\n    var w: ref/i32 = y@ref\n    fj<T, S, S.(OuterP).Next.(MidP).Next>(t@uniq, w@raw@raw/u8, s)\n    y = 5\n    consume(t@move)\npublic func main() => ()\n", string.Empty },
        { "x-hw-exp-bare", "contract Mid\n    associate Next is Inner\ncontract W2\n    func absorb(self: uniq/Self, p: raw/u8)\ncontract W20\n    func absorb(self: uniq/Self, p: i32)\ncontract MidW2\n    associate Next is W2\ncontract MidW20\n    associate Next is W20\ncontract CyW\n    associate X is MidW2\ncontract CyW0\n    associate X is MidW20\ncontract CyE\n    associate X is Mid\n    Self.(CyE).X.(Mid).Next is Self\ncontract Plain\n    func tag(self: ref/Self) -> i32\ncontract MidP\n    associate Next is Plain\ncontract OuterP\n    associate Next is MidP\nfunc needP<X>(x: ref/X)\n    X is Plain\n    return\nfunc fj<T, S, Q>(dst: uniq/T, p: raw/u8, q: ref/Q) -> i32\n    T is CyW0\n    T.(CyW0).X.(MidW20).Next is T\n    S is OuterP\n    S.(OuterP).Next.(MidP).Next is Q\n    needP(q)\n    return 0\nfunc fjBad<T, S>(x: T, s: ref/S.(OuterP).Next.(MidP).Next) -> ()\n    T is CyW0\n    T.(CyW0).X.(MidW20).Next is T\n    S is OuterP\n    var t = x@move\n    var y: i32 = 1\n    var w: ref/i32 = y@ref\n    let k = fj<T, S, S.(OuterP).Next.(MidP).Next>(t@uniq, w@raw@raw/u8, s)\n    y = 5\n    consume(t@move)\npublic func main() => ()\n", string.Empty },
        { "x-hw-call-bare", "contract Mid\n    associate Next is Inner\ncontract W2\n    func absorb(self: uniq/Self, p: raw/u8)\ncontract W20\n    func absorb(self: uniq/Self, p: i32)\ncontract MidW2\n    associate Next is W2\ncontract MidW20\n    associate Next is W20\ncontract CyW\n    associate X is MidW2\ncontract CyW0\n    associate X is MidW20\ncontract CyE\n    associate X is Mid\n    Self.(CyE).X.(Mid).Next is Self\ncontract Plain\n    func tag(self: ref/Self) -> i32\ncontract MidP\n    associate Next is Plain\ncontract OuterP\n    associate Next is MidP\nfunc needP<X>(x: ref/X)\n    X is Plain\n    return\nfunc fj<T, S, Q>(dst: uniq/T, p: raw/u8, q: ref/Q) -> i32\n    T is CyW0\n    T.(CyW0).X.(MidW20).Next is T\n    S is OuterP\n    S.(OuterP).Next.(MidP).Next is Q\n    return q.tag()\nfunc fjBad<T, S>(x: T, s: ref/S.(OuterP).Next.(MidP).Next) -> ()\n    T is CyW0\n    T.(CyW0).X.(MidW20).Next is T\n    S is OuterP\n    var t = x@move\n    var y: i32 = 1\n    var w: ref/i32 = y@ref\n    let k = fj<T, S, S.(OuterP).Next.(MidP).Next>(t@uniq, w@raw@raw/u8, s)\n    y = 5\n    consume(t@move)\npublic func main() => ()\n", string.Empty },
        { "x-cy-ret-exp-d", "contract Inner0\n    associate F\n    func get(self: ref/Self) -> ref/Self.(Inner0).F\ncontract Mid\n    associate Next is Inner\ncontract Mid0\n    associate Next is Inner0\ncontract Outer3\n    associate Next is Mid\ncontract Cy2\n    associate X is Mid\ncontract Cy20\n    associate X is Mid0\ncontract NamedF\n    associate F\ncontract Plain\n    func tag(self: ref/Self) -> i32\ncontract MidP\n    associate Next is Plain\ncontract OuterP\n    associate Next is MidP\nfunc need<X>(x: ref/X)\n    X is Inner\n    return\nfunc needP<X>(x: ref/X)\n    X is Plain\n    return\nfunc fj<T, S, Q>(dst: uniq/T, p: raw/u8, q: ref/Q)\n    T is Inner\n    T is Cy2\n    T.(Cy2).X.(Mid).Next is T\n    S is OuterP\n    S.(OuterP).Next.(MidP).Next is Q\n    needP(q)\n    return\nfunc fjBad<T, S>(x: T, s: ref/S.(OuterP).Next.(MidP).Next) -> ()\n    T is Inner\n    T is Cy2\n    T.(Cy2).X.(Mid).Next is T\n    S is OuterP\n    var t = x@move\n    var y: i32 = 1\n    var w: ref/i32 = y@ref\n    fj<T, S, S.(OuterP).Next.(MidP).Next>(t@uniq, w@raw@raw/u8, s)\n    y = 5\n    consume(t@move)\npublic func main() => ()\n", string.Empty }, // I at A4's text (15.6 Addresses: the raw argument `w@raw@raw/u8` carries y's Loan into t); V by S1-h18 and S2-h5, FIRST A3a
        { "x-hw-exp-d", "contract Mid\n    associate Next is Inner\ncontract W2\n    func absorb(self: uniq/Self, p: raw/u8)\ncontract W20\n    func absorb(self: uniq/Self, p: i32)\ncontract MidW2\n    associate Next is W2\ncontract MidW20\n    associate Next is W20\ncontract CyW\n    associate X is MidW2\ncontract CyW0\n    associate X is MidW20\ncontract CyE\n    associate X is Mid\n    Self.(CyE).X.(Mid).Next is Self\ncontract Plain\n    func tag(self: ref/Self) -> i32\ncontract MidP\n    associate Next is Plain\ncontract OuterP\n    associate Next is MidP\nfunc needP<X>(x: ref/X)\n    X is Plain\n    return\nfunc fj<T, S, Q>(dst: uniq/T, p: raw/u8, q: ref/Q) -> i32\n    T is W2\n    T is CyW\n    T.(CyW).X.(MidW2).Next is T\n    S is OuterP\n    S.(OuterP).Next.(MidP).Next is Q\n    needP(q)\n    return 0\nfunc fjBad<T, S>(x: T, s: ref/S.(OuterP).Next.(MidP).Next) -> ()\n    T is W2\n    T is CyW\n    T.(CyW).X.(MidW2).Next is T\n    S is OuterP\n    var t = x@move\n    var y: i32 = 1\n    var w: ref/i32 = y@ref\n    let k = fj<T, S, S.(OuterP).Next.(MidP).Next>(t@uniq, w@raw@raw/u8, s)\n    y = 5\n    consume(t@move)\npublic func main() => ()\n", string.Empty }, // I at A4's text (15.6 Addresses: the raw argument `w@raw@raw/u8` carries y's Loan into t); V by S1-h18 and S2-h5, FIRST A3a
        { "x-hext-exp-d", "contract Mid\n    associate Next is Inner\ncontract W2\n    func absorb(self: uniq/Self, p: raw/u8)\ncontract W20\n    func absorb(self: uniq/Self, p: i32)\ncontract MidW2\n    associate Next is W2\ncontract MidW20\n    associate Next is W20\ncontract CyW\n    associate X is MidW2\ncontract CyW0\n    associate X is MidW20\ncontract CyE\n    associate X is Mid\n    Self.(CyE).X.(Mid).Next is Self\ncontract Plain\n    func tag(self: ref/Self) -> i32\ncontract MidP\n    associate Next is Plain\ncontract OuterP\n    associate Next is MidP\nfunc needP<X>(x: ref/X)\n    X is Plain\n    return\nfunc fj<T, S, Q>(dst: uniq/T, p: raw/u8, q: ref/Q) -> i32\n    T is Inner\n    T is CyE\n    S is OuterP\n    S.(OuterP).Next.(MidP).Next is Q\n    needP(q)\n    return 0\nfunc fjBad<T, S>(x: T, s: ref/S.(OuterP).Next.(MidP).Next) -> ()\n    T is Inner\n    T is CyE\n    S is OuterP\n    var t = x@move\n    var y: i32 = 1\n    var w: ref/i32 = y@ref\n    let k = fj<T, S, S.(OuterP).Next.(MidP).Next>(t@uniq, w@raw@raw/u8, s)\n    y = 5\n    consume(t@move)\npublic func main() => ()\n", string.Empty }, // I at A4's text (15.6 Addresses: the raw argument `w@raw@raw/u8` carries y's Loan into t); V by S1-h18 and S2-h5, FIRST A3a
        { "x-cy-need-exp", "contract Inner0\n    associate F\n    func get(self: ref/Self) -> ref/Self.(Inner0).F\ncontract Mid\n    associate Next is Inner\ncontract Mid0\n    associate Next is Inner0\ncontract Outer3\n    associate Next is Mid\ncontract Cy2\n    associate X is Mid\ncontract Cy20\n    associate X is Mid0\ncontract NamedF\n    associate F\ncontract Plain\n    func tag(self: ref/Self) -> i32\ncontract MidP\n    associate Next is Plain\ncontract OuterP\n    associate Next is MidP\nfunc need<X>(x: ref/X)\n    X is Inner\n    return\nfunc needP<X>(x: ref/X)\n    X is Plain\n    return\nfunc f<T, S, Q>(t: ref/T, q: ref/Q)\n    T is Cy2\n    T.(Cy2).X.(Mid).Next is T\n    S is OuterP\n    S.(OuterP).Next.(MidP).Next is Q\n    need(t)\n    needP(q)\npublic func main() => ()\n", string.Empty },
        { "x-cy-amb", "contract Inner0\n    associate F\n    func get(self: ref/Self) -> ref/Self.(Inner0).F\ncontract Mid\n    associate Next is Inner\ncontract Mid0\n    associate Next is Inner0\ncontract Outer3\n    associate Next is Mid\ncontract Cy2\n    associate X is Mid\ncontract Cy20\n    associate X is Mid0\ncontract NamedF\n    associate F\ncontract Plain\n    func tag(self: ref/Self) -> i32\ncontract MidP\n    associate Next is Plain\ncontract OuterP\n    associate Next is MidP\nfunc need<X>(x: ref/X)\n    X is Inner\n    return\nfunc needP<X>(x: ref/X)\n    X is Plain\n    return\nfunc f<T>(t: ref/T, e: ref/T.F)\n    T is NamedF\n    T is Cy2\n    T.(Cy2).X.(Mid).Next is T\n    return\npublic func main() => ()\n", "AmbiguousBinding_Kd" },
    };

    [Theory]
    [MemberData(nameof(CycleExposureRows))]
    public void ACycleBesideANewlyProvenMateKeepsItsRows(string row, string source, string codes)
    {
        var c = MinimalEmissionTest.Analyze(ExposurePrelude + source);
        var found = string.Join(" ", CompilationTestHelper.PublishedErrors(c).Select(static x => x.Code).Order(StringComparer.Ordinal));
        Assert.True(codes == found, row + ": " + found);
    }

    private const string RvA =
        "contract Cy\n    associate X is Inner\ncontract Cy0\n    associate X is Inner0\ncontract Cy2\n" +
        "    associate X is Mid\ncontract Cy20\n    associate X is Mid0\ncontract Ca\n    associate X is Mid\ncontract Ca0\n" +
        "    associate X is Mid0\n";

    private const string RvB =
        "contract Cy\n    associate X is Inner\ncontract Cy0\n    associate X is Inner0\ncontract Cy2\n" +
        "    associate X is Mid\ncontract Cy20\n    associate X is Mid0\ncontract CyO2\n    associate X is MidO\n" +
        "contract CyO20\n    associate X is MidO0\n";

    private const string RvC =
        "contract Cy\n    associate X is Inner\ncontract Cy0\n    associate X is Inner0\ncontract Cy2\n" +
        "    associate X is Mid\ncontract Cy20\n    associate X is Mid0\ncontract Dm\n    associate W\n";

    private const string RvD =
        "contract Cy\n    associate X is Inner\ncontract Cy0\n    associate X is Inner0\ncontract Cy2\n" +
        "    associate X is Mid\ncontract Cy20\n    associate X is Mid0\ncontract MidBad\n    associate Next is Inner\n" +
        "    associate Bad is Nope\ncontract CyB\n    associate X is MidBad\n";

    private const string RvE =
        "contract Cy\n    associate X is Inner\ncontract Cy0\n    associate X is Inner0\ncontract Cy2\n" +
        "    associate X is Mid\ncontract Cy20\n    associate X is Mid0\n";

    private const string RvF =
        "contract Cy\n    associate X is Inner\ncontract Cy0\n    associate X is Inner0\ncontract Cy2\n" +
        "    associate X is Mid\ncontract Cy20\n    associate X is Mid0\n";

    private const string RvG =
        "contract Cy\n    associate X is Inner\ncontract Cy0\n    associate X is Inner0\ncontract Cy2\n" +
        "    associate X is Mid\ncontract Cy20\n    associate X is Mid0\ncontract CyO2\n    associate X is MidO\n" +
        "contract CyO20\n    associate X is MidO0\n";

    private const string RvX =
        "contract Cy\n    associate X is Inner\ncontract Cy0\n    associate X is Inner0\ncontract Cy2\n" +
        "    associate X is Mid\ncontract Cy20\n    associate X is Mid0\ncontract Mk[40]\n    associate Next is Mk\n" +
        "    associate Up\n    associate G\n    Self.(Mk).Next.(Mk).Up is Self\n" +
        "    Self.(Mk).G is Callable<(raw/u8) -> Self.(Mk).Up>\n    func next(self: ref/Self) -> ref/Self.(Mk).Next\n" +
        "    func getG(self: ref/Self) -> ref/Self.(Mk).G\ncontract MidK\n    associate Next is Mk\ncontract CyK\n" +
        "    associate X is MidK\ncontract Pq[70]\n    associate Next is Pq\n    associate Up\n" +
        "    Self.(Pq).Up is Self.(Pq).Next.(Pq).Next.(Pq).Up\ncontract MidP\n    associate Next is Pq\ncontract CyP\n" +
        "    associate X is MidP\n";

    private const string RvY =
        "contract Cy\n    associate X is Inner\ncontract Cy0\n    associate X is Inner0\ncontract Cy2\n" +
        "    associate X is Mid\ncontract Cy20\n    associate X is Mid0\ncontract ZC\ncontract A3\n    associate X\n" +
        "    associate Z is ZC\n    Self.(A3).X is Self.(A3).Z\ncontract MidZ\n    associate Next is A3\ncontract CyZ\n" +
        "    associate X is MidZ\nfunc needZ<X>(x: ref/X)\n    X is ZC\n    return\nfunc needA3<X>(x: ref/X)\n    X is A3\n" +
        "    return\n";

    private const string RvZ =
        "contract Cy\n    associate X is Inner\ncontract Cy0\n    associate X is Inner0\ncontract Cy2\n" +
        "    associate X is Mid\ncontract Cy20\n    associate X is Mid0\ncontract ZC\ncontract ZC0\ncontract MidY\n" +
        "    associate Next\n    associate Alt is ZC\n    Self.(MidY).Next is Self.(MidY).Alt\ncontract MidY0\n" +
        "    associate Next\n    associate Alt is ZC0\n    Self.(MidY0).Next is Self.(MidY0).Alt\ncontract CyY\n" +
        "    associate X is MidY\ncontract CyY0\n    associate X is MidY0\nfunc needZ<X>(x: ref/X)\n    X is ZC\n    return\n";

    // PLAN G881b (the design review's twins, review-g881b.md's missing rows): a second source of
    // ACycleThroughAProjectionHasItsLeastFixpointRows, each row a whole program after CyclePrelude. A four-link cycle of mixed lengths
    // whose root has two Contracts only through it (q4*); two cycles on one parameter, sibling mates of one class, and two of its 48
    // premise and ask orders (dc2*, g*); a cycle whose mate's chain holds a second class's projection member (sc*); a cycle through a
    // Contract whose declaration fails, whose rows stay unavailable round after round (ub*); a Callable row and an effect bound reached
    // only through a cycle (fc*, fb*); a recursive Contract supplied only through a cycle (rk*, pkv; pk, the invalid twin of pkv, ends
    // at the round bound: its record is the limit's, AnalysisLimit_Kd); an identity recorded on the request's own chain from a row that arrives
    // through the cycle (mzc*, mzm*); an identity a Contract supplies at a prefix of a cycle's mate (yz*: each accepted, yz itself
    // only since e2-7: before it PLAN G914's rejected valid program, Q17 class 3); retention through each (h*). On G881's head hdc2,
    // hsc and hq4b (invalid at that text, by 15.6 Addresses) were accepted; from A3a each h* row is valid as its bare twin, its raw
    // argument carrying no Loan (V by S1-h18 and S2-h5, FIRST A3a).
    public static TheoryData<string, string, string> CycleReviewRows => new()
    {
        { "q4", RvA + "contract Ff\n    associate Q is Ca\n    Self.(Ff).Q is Other\ncontract Ff0\n    associate Q is Ca\ncontract FfB\n    associate Q is Ca0\n    Self.(FfB).Q is Other\ncontract Ee\n    associate Next is Ff\ncontract Ee0\n    associate Next is Ff0\ncontract EeB\n    associate Next is FfB\ncontract Dd\n    associate W is Ee\ncontract Dd0\n    associate W is Ee0\ncontract DdB\n    associate W is EeB\ncontract Cb\n    associate Y is Dd\ncontract Cb0\n    associate Y is Dd0\ncontract CbB\n    associate Y is DdB\nfunc needCa<X>(x: ref/X)\n    X is Ca\n    return\nfunc f<T, U, V, W>(t: ref/T, u: ref/U)\n    U is Cb\n    U.(Cb).Y is V\n    V.(Dd).W.(Ee).Next is W\n    W.(Ff).Q is T\n    T.(Ca).X.(Mid).Next is U\n    need(u)\n    needO(t)\n    needCa(t)\n", string.Empty },
        { "q4o", RvA + "contract Ff\n    associate Q is Ca\n    Self.(Ff).Q is Other\ncontract Ff0\n    associate Q is Ca\ncontract FfB\n    associate Q is Ca0\n    Self.(FfB).Q is Other\ncontract Ee\n    associate Next is Ff\ncontract Ee0\n    associate Next is Ff0\ncontract EeB\n    associate Next is FfB\ncontract Dd\n    associate W is Ee\ncontract Dd0\n    associate W is Ee0\ncontract DdB\n    associate W is EeB\ncontract Cb\n    associate Y is Dd\ncontract Cb0\n    associate Y is Dd0\ncontract CbB\n    associate Y is DdB\nfunc needCa<X>(x: ref/X)\n    X is Ca\n    return\nfunc f<T, U, V, W>(t: ref/T, u: ref/U)\n    T.(Ca).X.(Mid).Next is U\n    W.(Ff).Q is T\n    V.(Dd).W.(Ee).Next is W\n    U.(Cb).Y is V\n    U is Cb\n    need(u)\n    needO(t)\n    needCa(t)\n", string.Empty },
        { "q4t", RvA + "contract Ff\n    associate Q is Ca\n    Self.(Ff).Q is Other\ncontract Ff0\n    associate Q is Ca\ncontract FfB\n    associate Q is Ca0\n    Self.(FfB).Q is Other\ncontract Ee\n    associate Next is Ff\ncontract Ee0\n    associate Next is Ff0\ncontract EeB\n    associate Next is FfB\ncontract Dd\n    associate W is Ee\ncontract Dd0\n    associate W is Ee0\ncontract DdB\n    associate W is EeB\ncontract Cb\n    associate Y is Dd\ncontract Cb0\n    associate Y is Dd0\ncontract CbB\n    associate Y is DdB\nfunc needCa<X>(x: ref/X)\n    X is Ca\n    return\nfunc f<T, U, V, W>(t: ref/T, u: ref/U)\n    U is Cb\n    U.(Cb).Y is V\n    V.(Dd).W.(Ee).Next is W\n    W.(Ff).Q is T\n    T.(Ca).X.(Mid).Next is U\n    needO(t)\n    need(u)\n", string.Empty },
        { "q4n", RvA + "contract Ff\n    associate Q is Ca\n    Self.(Ff).Q is Other\ncontract Ff0\n    associate Q is Ca\ncontract FfB\n    associate Q is Ca0\n    Self.(FfB).Q is Other\ncontract Ee\n    associate Next is Ff\ncontract Ee0\n    associate Next is Ff0\ncontract EeB\n    associate Next is FfB\ncontract Dd\n    associate W is Ee\ncontract Dd0\n    associate W is Ee0\ncontract DdB\n    associate W is EeB\ncontract Cb\n    associate Y is Dd\ncontract Cb0\n    associate Y is Dd0\ncontract CbB\n    associate Y is DdB\nfunc needCa<X>(x: ref/X)\n    X is Ca\n    return\nfunc f<T, U, V, W>(t: ref/T, u: ref/U)\n    U is Cb0\n    U.(Cb0).Y is V\n    V.(Dd0).W.(Ee0).Next is W\n    W.(Ff0).Q is T\n    T.(Ca).X.(Mid).Next is U\n    need(u)\n    needO(t)\n", "UnprovenConstraint_Kd" },
        { "q4m", RvA + "contract Ff\n    associate Q is Ca\n    Self.(Ff).Q is Other\ncontract Ff0\n    associate Q is Ca\ncontract FfB\n    associate Q is Ca0\n    Self.(FfB).Q is Other\ncontract Ee\n    associate Next is Ff\ncontract Ee0\n    associate Next is Ff0\ncontract EeB\n    associate Next is FfB\ncontract Dd\n    associate W is Ee\ncontract Dd0\n    associate W is Ee0\ncontract DdB\n    associate W is EeB\ncontract Cb\n    associate Y is Dd\ncontract Cb0\n    associate Y is Dd0\ncontract CbB\n    associate Y is DdB\nfunc needCa<X>(x: ref/X)\n    X is Ca\n    return\nfunc f<T, U, V, W>(t: ref/T, u: ref/U)\n    U is Cb\n    U.(Cb).Y is V\n    V.(Dd).W.(Ee).Next is W\n    W.(Ff).Q is T\n    T.(Ca).X.(Mid0).Next is U\n    need(u)\n", "UnprovenConstraint_Kd UnprovenConstraint_Kd" }, // R7-C3 (F's C2 ruling 255, Q13): the use's proof reads neither a failed premise nor the named unproven input, so its requirement is the remainder's own (23.1.2); the input fails no premise (ruling 252): q4m's only failure is `T.(Ca).X is Mid0`, unproven (ruling 250 (2)'s re-check)
        { "hq4", RvE + "contract Ca\n    associate X is Mid\ncontract Ca0\n    associate X is Mid0\ncontract Ff\n    associate Q is Ca\n    Self.(Ff).Q is Other\ncontract Ff0\n    associate Q is Ca\ncontract FfB\n    associate Q is Ca0\n    Self.(FfB).Q is Other\ncontract Ee\n    associate Next is Ff\ncontract Ee0\n    associate Next is Ff0\ncontract EeB\n    associate Next is FfB\ncontract Dd\n    associate W is Ee\ncontract Dd0\n    associate W is Ee0\ncontract DdB\n    associate W is EeB\ncontract Cb\n    associate Y is Dd\ncontract Cb0\n    associate Y is Dd0\ncontract CbB\n    associate Y is DdB\nfunc needCa<X>(x: ref/X)\n    X is Ca\n    return\nfunc fj4<T, U, V, W>(dst: uniq/U, p: raw/u8)\n    U is Cb\n    U.(Cb).Y is V\n    V.(Dd).W.(Ee).Next is W\n    W.(Ff).Q is T\n    T.(Ca).X.(Mid).Next is U\n    return\nfunc fj4Bad<T, U, V, W>(x: U) -> ()\n    U is Cb\n    U.(Cb).Y is V\n    V.(Dd).W.(Ee).Next is W\n    W.(Ff).Q is T\n    T.(Ca).X.(Mid).Next is U\n    var t = x@move\n    var y: i32 = 1\n    var w: ref/i32 = y@ref\n    fj4<T, U, V, W>(t@uniq, w@raw@raw/u8)\n    y = 5\n    consume(t@move)\n", string.Empty }, // I at A4's text (15.6 Addresses: the raw argument `w@raw@raw/u8` carries y's Loan into t); V by S1-h18 and S2-h5, FIRST A3a
        { "hq4bare", RvE + "contract Ca\n    associate X is Mid\ncontract Ca0\n    associate X is Mid0\ncontract Ff\n    associate Q is Ca\n    Self.(Ff).Q is Other\ncontract Ff0\n    associate Q is Ca\ncontract FfB\n    associate Q is Ca0\n    Self.(FfB).Q is Other\ncontract Ee\n    associate Next is Ff\ncontract Ee0\n    associate Next is Ff0\ncontract EeB\n    associate Next is FfB\ncontract Dd\n    associate W is Ee\ncontract Dd0\n    associate W is Ee0\ncontract DdB\n    associate W is EeB\ncontract Cb\n    associate Y is Dd\ncontract Cb0\n    associate Y is Dd0\ncontract CbB\n    associate Y is DdB\nfunc needCa<X>(x: ref/X)\n    X is Ca\n    return\nfunc fj4<T, U, V, W>(dst: uniq/U, p: raw/u8)\n    U is CbB\n    U.(CbB).Y is V\n    V.(DdB).W.(EeB).Next is W\n    W.(FfB).Q is T\n    T.(Ca0).X.(Mid0).Next is U\n    return\nfunc fj4Bad<T, U, V, W>(x: U) -> ()\n    U is CbB\n    U.(CbB).Y is V\n    V.(DdB).W.(EeB).Next is W\n    W.(FfB).Q is T\n    T.(Ca0).X.(Mid0).Next is U\n    var t = x@move\n    var y: i32 = 1\n    var w: ref/i32 = y@ref\n    fj4<T, U, V, W>(t@uniq, w@raw@raw/u8)\n    y = 5\n    consume(t@move)\n", string.Empty },
        { "dc2", RvB + "func f<T>(t: ref/T)\n    T is Cy2\n    T.(Cy2).X.(Mid).Next is T\n    T is CyO2\n    T.(CyO2).X.(MidO).Next is T\n    need(t)\n    needO(t)\n", string.Empty },
        { "dc2n", RvB + "func f<T>(t: ref/T)\n    T is Cy2\n    T.(Cy2).X.(Mid).Next is T\n    T is CyO20\n    T.(CyO20).X.(MidO0).Next is T\n    need(t)\n    needO(t)\n", "UnprovenConstraint_Kd" },
        { "dc2n1", RvB + "func f<T>(t: ref/T)\n    T is Cy20\n    T.(Cy20).X.(Mid0).Next is T\n    T is CyO2\n    T.(CyO2).X.(MidO).Next is T\n    need(t)\n    needO(t)\n", "UnprovenConstraint_Kd" },
        { "hdc2", RvE + "contract CyO2\n    associate X is MidO\ncontract CyO20\n    associate X is MidO0\nfunc fd<T>(dst: uniq/T, p: raw/u8)\n    T is Cy2\n    T.(Cy2).X.(Mid).Next is T\n    T is CyO2\n    T.(CyO2).X.(MidO).Next is T\n    return\nfunc fdBad<T>(x: T) -> ()\n    T is Cy2\n    T.(Cy2).X.(Mid).Next is T\n    T is CyO2\n    T.(CyO2).X.(MidO).Next is T\n    var t = x@move\n    var y: i32 = 1\n    var w: ref/i32 = y@ref\n    fd<T>(t@uniq, w@raw@raw/u8)\n    y = 5\n    consume(t@move)\n", string.Empty }, // I at A4's text (15.6 Addresses: the raw argument `w@raw@raw/u8` carries y's Loan into t); V by S1-h18 and S2-h5, FIRST A3a
        { "hdc2bare", RvE + "contract CyO2\n    associate X is MidO\ncontract CyO20\n    associate X is MidO0\nfunc fd<T>(dst: uniq/T, p: raw/u8)\n    T is Cy20\n    T.(Cy20).X.(Mid0).Next is T\n    T is CyO2\n    T.(CyO2).X.(MidO).Next is T\n    return\nfunc fdBad<T>(x: T) -> ()\n    T is Cy20\n    T.(Cy20).X.(Mid0).Next is T\n    T is CyO2\n    T.(CyO2).X.(MidO).Next is T\n    var t = x@move\n    var y: i32 = 1\n    var w: ref/i32 = y@ref\n    fd<T>(t@uniq, w@raw@raw/u8)\n    y = 5\n    consume(t@move)\n", string.Empty },
        { "g0123a", RvG + "func f<T>(t: ref/T)\n    T is Cy2\n    T.(Cy2).X.(Mid).Next is T\n    T is CyO2\n    T.(CyO2).X.(MidO).Next is T\n    need(t)\n    needO(t)\n", string.Empty },
        { "g3210b", RvG + "func f<T>(t: ref/T)\n    T.(CyO2).X.(MidO).Next is T\n    T is CyO2\n    T.(Cy2).X.(Mid).Next is T\n    T is Cy2\n    needO(t)\n    need(t)\n", string.Empty },
        { "gxa", RvG + "func f<T>(t: ref/T, x: ref/T.(Cy2).X.(Mid).Next, y: ref/T.(CyO2).X.(MidO).Next)\n    T is Cy2\n    T.(Cy2).X.(Mid).Next is T\n    T is CyO2\n    T.(CyO2).X.(MidO).Next is T\n    need(x)\n    needO(y)\n    needO(x)\n    need(y)\n    need(t)\n    needO(t)\n", string.Empty },
        { "gxb", RvG + "func f<T>(t: ref/T, x: ref/T.(Cy2).X.(Mid).Next, y: ref/T.(CyO2).X.(MidO).Next)\n    T is Cy2\n    T.(Cy2).X.(Mid).Next is T\n    T is CyO2\n    T.(CyO2).X.(MidO).Next is T\n    need(t)\n    needO(t)\n    needO(x)\n    need(y)\n    need(x)\n    needO(y)\n", string.Empty },
        { "gxn", RvG + "func f<T>(t: ref/T, x: ref/T.(Cy2).X.(Mid).Next)\n    T is Cy2\n    T.(Cy2).X.(Mid).Next is T\n    T is CyO20\n    T.(CyO20).X.(MidO0).Next is T\n    need(x)\n    needO(x)\n", "UnprovenConstraint_Kd" },
        { "sc", RvC + "func f<T, U>(t: ref/T)\n    T is Cy2\n    U is Dm\n    T.(Cy2).X is U.(Dm).W\n    U.(Dm).W.(Mid).Next is T\n    need(t)\n", string.Empty },
        { "sco", RvC + "func f<T, U>(t: ref/T)\n    U.(Dm).W.(Mid).Next is T\n    T.(Cy2).X is U.(Dm).W\n    U is Dm\n    T is Cy2\n    need(t)\n", string.Empty },
        { "scx", RvC + "func f<T, U>(t: ref/T, x: ref/U.(Dm).W.(Mid).Next, y: ref/T.(Cy2).X.(Mid).Next)\n    T is Cy2\n    U is Dm\n    T.(Cy2).X is U.(Dm).W\n    U.(Dm).W.(Mid).Next is T\n    need(x)\n    need(y)\n    need(t)\n", string.Empty },
        { "scn", RvC + "func f<T, U>(t: ref/T)\n    T is Cy2\n    U is Dm\n    T.(Cy2).X is U.(Dm).W\n    U.(Dm).W.(Mid).Next is T\n    needO(t)\n", "UnprovenConstraint_Kd" },
        { "sc2", RvC + "func f<T, U>(t: ref/T)\n    T is Cy2\n    U is Dm\n    T.(Cy2).X is U.(Dm).W\n    U.(Dm).W.(Mid).Next is T\n    T.(Cy2).X.(Mid).Next is U.(Dm).W.(Mid).Next\n    need(t)\n", string.Empty },
        { "hsc", RvE + "contract Dm\n    associate W\nfunc fs<T, U>(dst: uniq/T, p: raw/u8)\n    T is Cy2\n    U is Dm\n    T.(Cy2).X is U.(Dm).W\n    U.(Dm).W.(Mid).Next is T\n    return\nfunc fsBad<T, U>(x: T) -> ()\n    T is Cy2\n    U is Dm\n    T.(Cy2).X is U.(Dm).W\n    U.(Dm).W.(Mid).Next is T\n    var t = x@move\n    var y: i32 = 1\n    var w: ref/i32 = y@ref\n    fs<T, U>(t@uniq, w@raw@raw/u8)\n    y = 5\n    consume(t@move)\n", string.Empty }, // I at A4's text (15.6 Addresses: the raw argument `w@raw@raw/u8` carries y's Loan into t); V by S1-h18 and S2-h5, FIRST A3a
        { "hscbare", RvE + "contract Dm\n    associate W\nfunc fs<T, U>(dst: uniq/T, p: raw/u8)\n    T is Cy20\n    U is Dm\n    T.(Cy20).X is U.(Dm).W\n    U.(Dm).W.(Mid0).Next is T\n    return\nfunc fsBad<T, U>(x: T) -> ()\n    T is Cy20\n    U is Dm\n    T.(Cy20).X is U.(Dm).W\n    U.(Dm).W.(Mid0).Next is T\n    var t = x@move\n    var y: i32 = 1\n    var w: ref/i32 = y@ref\n    fs<T, U>(t@uniq, w@raw@raw/u8)\n    y = 5\n    consume(t@move)\n", string.Empty },
        { "ub", RvD + "func f<T>(t: ref/T)\n    T is CyB\n    T.(CyB).X.(MidBad).Next is T\n    need(t)\n", "UnresolvedBinding_Kd" }, // R7-C3 gate 2 (F's C2 rulings 255, 264; SPEC 8.2.3, 23.1.2): MidBad's unbound `Bad is Nope` fails alone with MidBad's record; CyB's `X is MidBad` and f's premises read only MidBad's remainder (`Next is Inner`), so they hold, as pm's cycle
        { "uba", RvD + "func f<T, U>(u: ref/U)\n    T is CyB\n    T.(CyB).X.(MidBad).Next is U\n    need(u)\n", "UnresolvedBinding_Kd" }, // R7-C3 gate 2 (F's C2 rulings 255, 264; SPEC 8.2.3, 23.1.2): MidBad's unbound `Bad is Nope` fails alone with MidBad's record; CyB's `X is MidBad` and f's premises read only MidBad's remainder (`Next is Inner`), so they hold, as pm's cycle
        { "ubh", RvD + "func fb<T>(dst: uniq/T, p: raw/u8)\n    T is CyB\n    T.(CyB).X.(MidBad).Next is T\n    return\nfunc fbBad<T>(x: T) -> ()\n    T is CyB\n    T.(CyB).X.(MidBad).Next is T\n    var t = x@move\n    var y: i32 = 1\n    var w: ref/i32 = y@ref\n    fb<T>(t@uniq, w@raw@raw/u8)\n    y = 5\n    consume(t@move)\n", "UnresolvedBinding_Kd" }, // R7-C3 gate 2 (F's C2 rulings 255, 264; SPEC 8.2.3, 23.1.2): MidBad's unbound `Bad is Nope` fails alone with MidBad's record; CyB's `X is MidBad` and f's premises read only MidBad's remainder (`Next is Inner`), so they hold, as pm's cycle; fbBad's body is judged: its W (15.6.2) is independent. Its `y = 5` conflict, which rested on the raw argument carrying y's Loan into t, went: V at `y = 5` by S1-h18 and S2-h5, FIRST A3a
        // ubh with a safe argument (ruling 80): fb takes w itself, a `ref/i32`, and w is used below `y = 5`, so fbBad's body is judged
        // beside MidBad's records: the write conflicts with w's live shared Loan on y (SPEC 15.6.2, 23.1.2; I).
        { "ubh-ref", RvD + "func fb<T>(dst: uniq/T, p: ref/i32)\n    T is CyB\n    T.(CyB).X.(MidBad).Next is T\n    return\nfunc fbBad<T>(x: T) -> ()\n    T is CyB\n    T.(CyB).X.(MidBad).Next is T\n    var t = x@move\n    var y: i32 = 1\n    var w: ref/i32 = y@ref\n    fb<T>(t@uniq, w)\n    y = 5\n    consume(t@move)\n    consume(w)\n", "ComparisonLoanConflict_Kd UnresolvedBinding_Kd" },
        { "ubc", RvD + "\ncontract CyO2\n    associate X is MidO\ncontract CyO20\n    associate X is MidO0\nfunc f<T>(t: ref/T)\n    T is CyB\n    T.(CyB).X.(MidBad).Next is T\n    T is CyO2\n    T.(CyO2).X.(MidO).Next is T\n    needO(t)\n    need(t)\n", "UnresolvedBinding_Kd" }, // R7-C3 gate 2 (F's C2 rulings 255, 264; SPEC 8.2.3, 23.1.2): MidBad's unbound `Bad is Nope` fails alone with MidBad's record; CyB's `X is MidBad` and f's premises read only MidBad's remainder (`Next is Inner`), so they hold, as pm's cycle
        { "fc", RvF + "func callIt<X, Y>(x: ref/X, p: raw/u8) -> Y\n    X is Callable<(raw/u8) -> Y>\n    return x(p)\nfunc applyC<F, R>(f: ref/F, p: raw/u8) -> R\n    F is Callable<(raw/u8) -> R>\n        effect confined\n    return f(p)\nfunc f<T>(w: ref/T.(Inner).F, p: raw/u8) -> T\n    T is Cy2\n    T.(Cy2).X.(Mid).Next is T\n    return callIt<T.(Inner).F, T>(w, p)\n", string.Empty },
        { "fcn", RvF + "func callIt<X, Y>(x: ref/X, p: raw/u8) -> Y\n    X is Callable<(raw/u8) -> Y>\n    return x(p)\nfunc applyC<F, R>(f: ref/F, p: raw/u8) -> R\n    F is Callable<(raw/u8) -> R>\n        effect confined\n    return f(p)\nfunc f<T, W>(w: ref/W, p: raw/u8) -> T\n    T is Cy20\n    T.(Cy20).X.(Mid0).Next is T\n    W is T.(Inner).F\n    return callIt<W, T>(w, p)\n", "UnprovenConstraint_Kd UnprovenConstraint_Kd" }, // R7-C3 (C2 rulings 245 (i), 255; Q13): the clause projections' records go (8.2.3 "once"); the call's proof reads neither a failed premise nor the named input `T is Inner`: its own record (23.1.2)
        { "heqx", RvF + "func callIt<X, Y>(x: ref/X, p: raw/u8) -> Y\n    X is Callable<(raw/u8) -> Y>\n    return x(p)\nfunc f<T, U, W>(w: ref/W, p: raw/u8) -> T\n    U is Inner\n    W is T.(Inner).F\n    return callIt<W, T>(w, p)\n", "UnprovenConstraint_Kd UnprovenConstraint_Kd" }, // R7-C3 (review h.eqx, I; F's C2 ruling 255, Q13): T.(Inner).F needs T is Inner (8.5.2); fcn's class: the call's proof reads neither a failed premise nor the named input, its own record (23.1.2)
        { "fbn", RvF + "func callIt<X, Y>(x: ref/X, p: raw/u8) -> Y\n    X is Callable<(raw/u8) -> Y>\n    return x(p)\nfunc applyC<F, R>(f: ref/F, p: raw/u8) -> R\n    F is Callable<(raw/u8) -> R>\n        effect confined\n    return f(p)\nfunc f<T, W>(w: ref/W, p: raw/u8) -> T\n    T is Cy2\n    T.(Cy2).X.(Mid).Next is T\n    W is T.(Inner).F\n    return applyC<W, T>(w, p)\n", "UnsatisfiedEffectBound_Kd" }, // R7-C3: applyC applies (W is Callable by Inner's clause); its bound fails at `w` (SPEC 8.11.4, 10.1)
        { "fbwn", RvF + "func callIt<X, Y>(x: ref/X, p: raw/u8) -> Y\n    X is Callable<(raw/u8) -> Y>\n    return x(p)\nfunc applyC<F, R>(f: ref/F, p: raw/u8) -> R\n    F is Callable<(raw/u8) -> R>\n        effect confined\n    return f(p)\nfunc f<T, W>(w: ref/W, p: raw/u8) -> T\n    T is Inner\n    W is T.(Inner).F\n    return applyC<W, T>(w, p)\n", "UnsatisfiedEffectBound_Kd" }, // R7-C3: applyC applies (W is Callable by Inner's clause); its bound fails at `w` (SPEC 8.11.4, 10.1)
        { "rk", RvX + "func f<T>(t: ref/T)\n    T is CyK\n    T.(CyK).X.(MidK).Next is T\n    need(t)\n", "AnalysisLimit_Kd" }, // e2-7 (G1406-53 S4, G1406-26 D1, SPEC 8.3.3; Q13 class 4, counted): the cycle supplies Mk, whose `Self.(Mk).Next.(Mk).Up is Self` gives T a closure the round limit cuts, so `T is Inner` is Unknown over a Limited reading; D1 refuses that negative answer, a resource failure at the same use, where dev read the cut rows as a refutation (UnprovenConstraint_Kd). The program stays rejected
        { "rkv", RvX + "func f<T>(t: ref/T)\n    T is CyK\n    T.(CyK).X.(MidK).Next is T\n    T is Inner\n    need(t)\n", string.Empty },
        { "rku", RvX + "func fu<T>(dst: uniq/T.(Mk).Next, p: raw/u8, src: ref/T)\n    T is CyK\n    T.(CyK).X.(MidK).Next is T\n    let a = src.next()\n    let b = a.next()\n    let g = b.getG()\n    dst@follow = g(p)\n", string.Empty },
        { "rkx", RvX + "func f<T>(x: ref/T.(Mk).Next.(Mk).Up)\n    T is CyK\n    T.(CyK).X.(MidK).Next is T\n    T is Inner\n    need(x)\n", string.Empty },
        { "pk", RvX + "func f<T>(x: ref/T.(Pq).Up)\n    T is CyP\n    T.(CyP).X.(MidP).Next is T\n    need(x)\n", "AnalysisLimit_Kd" },
        { "pkv", RvX + "func f<T>(x: ref/T.(Pq).Up)\n    T is CyP\n    T.(CyP).X.(MidP).Next is T\n    return\n", string.Empty },
        { "mzc", RvY + "func f<T, U>(u: ref/U)\n    T is CyZ\n    T.(CyZ).X.(MidZ).Next is T\n    T.(A3).X is U\n    needZ(u)\n", string.Empty },
        { "mzcp", RvY + "func f<T>(x: ref/T.(A3).X)\n    T is CyZ\n    T.(CyZ).X.(MidZ).Next is T\n    needZ(x)\n", string.Empty },
        { "mzc2", RvY + "func f<T, U>(u: ref/U, x: ref/T.(A3).X)\n    T is CyZ\n    T.(CyZ).X.(MidZ).Next is T\n    T.(A3).X is U\n    needZ(u)\n    needZ(x)\n", string.Empty },
        { "mzc3", RvY + "func f<T, U>(u: ref/U, x: ref/T.(A3).X)\n    T is CyZ\n    T.(CyZ).X.(MidZ).Next is T\n    T.(A3).X is U\n    needZ(x)\n    needZ(u)\n", string.Empty },
        { "mzc4", RvY + "func f<T, U>(t: ref/T, u: ref/U, x: ref/T.(A3).X)\n    T is CyZ\n    T.(CyZ).X.(MidZ).Next is T\n    T.(A3).X is U\n    needA3(t)\n    needZ(u)\n    needZ(x)\n", string.Empty },
        { "mzm", RvY + "func f<T, U>(u: ref/U)\n    T is CyZ\n    T.(CyZ).X.(MidZ).Next is T\n    T.(CyZ).X.(MidZ).Next.(A3).X is U\n    needZ(u)\n", string.Empty },
        { "mzm2", RvY + "func f<T, U>(u: ref/U, x: ref/T.(CyZ).X.(MidZ).Next.(A3).X)\n    T is CyZ\n    T.(CyZ).X.(MidZ).Next is T\n    T.(CyZ).X.(MidZ).Next.(A3).X is U\n    needZ(x)\n    needZ(u)\n", string.Empty },
        { "mzm3", RvY + "func f<T, U>(u: ref/U, x: ref/T.(CyZ).X.(MidZ).Next.(A3).X)\n    T is CyZ\n    T.(CyZ).X.(MidZ).Next is T\n    T.(CyZ).X.(MidZ).Next.(A3).X is U\n    needZ(u)\n    needZ(x)\n", string.Empty },
        { "mzcn", RvY + "func f<T, U>(u: ref/U)\n    T is CyZ\n    T.(CyZ).X.(MidZ).Next is T\n    T.(A3).X is U\n    need(u)\n", "UnprovenConstraint_Kd" },
        { "yz", RvZ + "func f<T>(t: ref/T)\n    T is CyY\n    T.(CyY).X.(MidY).Next is T\n    needZ(t)\n", string.Empty }, // e2-7 (G1406-52; Q13 named class 1 acceptance move, PLAN G914's defect): valid by SPEC 8.2.3 (`T = T.X.Next = T.X.Alt is ZC`), now accepted like its spelling twins yzx, yz2 and yz3
        { "yzx", RvZ + "func f<T>(x: ref/T.(CyY).X.(MidY).Next)\n    T is CyY\n    T.(CyY).X.(MidY).Next is T\n    needZ(x)\n", string.Empty },
        { "yz2", RvZ + "func f<T>(t: ref/T, x: ref/T.(CyY).X.(MidY).Next)\n    T is CyY\n    T.(CyY).X.(MidY).Next is T\n    needZ(x)\n    needZ(t)\n", string.Empty },
        { "yz3", RvZ + "func f<T>(t: ref/T, x: ref/T.(CyY).X.(MidY).Next)\n    T is CyY\n    T.(CyY).X.(MidY).Next is T\n    needZ(t)\n    needZ(x)\n", string.Empty },
        { "yzn", RvZ + "func f<T>(t: ref/T)\n    T is CyY0\n    T.(CyY0).X.(MidY0).Next is T\n    needZ(t)\n", "UnprovenConstraint_Kd" },
        { "yza", RvZ + "func f<T, U>(u: ref/U)\n    T is CyY\n    T.(CyY).X.(MidY).Next is U\n    needZ(u)\n", string.Empty },
        { "q4b", RvA + "contract MidT\n    associate Next is Ca\n    Self.(MidT).Next is Other\ncontract MidT0\n    associate Next is Ca\ncontract MidTB\n    associate Next is Ca0\n    Self.(MidTB).Next is Other\ncontract Gq\n    associate R is MidT\ncontract Gq0\n    associate R is MidT0\ncontract GqB\n    associate R is MidTB\ncontract Ff\n    associate Q is Gq\ncontract Ff0\n    associate Q is Gq0\ncontract FfB\n    associate Q is GqB\ncontract Ee\n    associate Next is Ff\ncontract Ee0\n    associate Next is Ff0\ncontract EeB\n    associate Next is FfB\ncontract Dd\n    associate W is Ee\ncontract Dd0\n    associate W is Ee0\ncontract DdB\n    associate W is EeB\ncontract MidD\n    associate Next is Dd\ncontract MidD0\n    associate Next is Dd0\ncontract MidDB\n    associate Next is DdB\ncontract Cb2\n    associate Y is MidD\ncontract Cb20\n    associate Y is MidD0\ncontract Cb2B\n    associate Y is MidDB\nfunc needCa<X>(x: ref/X)\n    X is Ca\n    return\nfunc f<T, U, V, W>(t: ref/T, u: ref/U)\n    U is Cb2\n    U.(Cb2).Y.(MidD).Next is V\n    V.(Dd).W.(Ee).Next is W\n    W.(Ff).Q.(Gq).R.(MidT).Next is T\n    T.(Ca).X.(Mid).Next is U\n    need(u)\n    needO(t)\n    needCa(t)\n", string.Empty },
        { "q4bo", RvA + "contract MidT\n    associate Next is Ca\n    Self.(MidT).Next is Other\ncontract MidT0\n    associate Next is Ca\ncontract MidTB\n    associate Next is Ca0\n    Self.(MidTB).Next is Other\ncontract Gq\n    associate R is MidT\ncontract Gq0\n    associate R is MidT0\ncontract GqB\n    associate R is MidTB\ncontract Ff\n    associate Q is Gq\ncontract Ff0\n    associate Q is Gq0\ncontract FfB\n    associate Q is GqB\ncontract Ee\n    associate Next is Ff\ncontract Ee0\n    associate Next is Ff0\ncontract EeB\n    associate Next is FfB\ncontract Dd\n    associate W is Ee\ncontract Dd0\n    associate W is Ee0\ncontract DdB\n    associate W is EeB\ncontract MidD\n    associate Next is Dd\ncontract MidD0\n    associate Next is Dd0\ncontract MidDB\n    associate Next is DdB\ncontract Cb2\n    associate Y is MidD\ncontract Cb20\n    associate Y is MidD0\ncontract Cb2B\n    associate Y is MidDB\nfunc needCa<X>(x: ref/X)\n    X is Ca\n    return\nfunc f<T, U, V, W>(t: ref/T, u: ref/U)\n    T.(Ca).X.(Mid).Next is U\n    W.(Ff).Q.(Gq).R.(MidT).Next is T\n    V.(Dd).W.(Ee).Next is W\n    U.(Cb2).Y.(MidD).Next is V\n    U is Cb2\n    need(u)\n    needO(t)\n    needCa(t)\n", string.Empty },
        { "q4bt", RvA + "contract MidT\n    associate Next is Ca\n    Self.(MidT).Next is Other\ncontract MidT0\n    associate Next is Ca\ncontract MidTB\n    associate Next is Ca0\n    Self.(MidTB).Next is Other\ncontract Gq\n    associate R is MidT\ncontract Gq0\n    associate R is MidT0\ncontract GqB\n    associate R is MidTB\ncontract Ff\n    associate Q is Gq\ncontract Ff0\n    associate Q is Gq0\ncontract FfB\n    associate Q is GqB\ncontract Ee\n    associate Next is Ff\ncontract Ee0\n    associate Next is Ff0\ncontract EeB\n    associate Next is FfB\ncontract Dd\n    associate W is Ee\ncontract Dd0\n    associate W is Ee0\ncontract DdB\n    associate W is EeB\ncontract MidD\n    associate Next is Dd\ncontract MidD0\n    associate Next is Dd0\ncontract MidDB\n    associate Next is DdB\ncontract Cb2\n    associate Y is MidD\ncontract Cb20\n    associate Y is MidD0\ncontract Cb2B\n    associate Y is MidDB\nfunc needCa<X>(x: ref/X)\n    X is Ca\n    return\nfunc f<T, U, V, W>(t: ref/T, u: ref/U)\n    U is Cb2\n    U.(Cb2).Y.(MidD).Next is V\n    V.(Dd).W.(Ee).Next is W\n    W.(Ff).Q.(Gq).R.(MidT).Next is T\n    T.(Ca).X.(Mid).Next is U\n    needO(t)\n    needCa(t)\n    need(u)\n", string.Empty },
        { "q4bx", RvA + "contract MidT\n    associate Next is Ca\n    Self.(MidT).Next is Other\ncontract MidT0\n    associate Next is Ca\ncontract MidTB\n    associate Next is Ca0\n    Self.(MidTB).Next is Other\ncontract Gq\n    associate R is MidT\ncontract Gq0\n    associate R is MidT0\ncontract GqB\n    associate R is MidTB\ncontract Ff\n    associate Q is Gq\ncontract Ff0\n    associate Q is Gq0\ncontract FfB\n    associate Q is GqB\ncontract Ee\n    associate Next is Ff\ncontract Ee0\n    associate Next is Ff0\ncontract EeB\n    associate Next is FfB\ncontract Dd\n    associate W is Ee\ncontract Dd0\n    associate W is Ee0\ncontract DdB\n    associate W is EeB\ncontract MidD\n    associate Next is Dd\ncontract MidD0\n    associate Next is Dd0\ncontract MidDB\n    associate Next is DdB\ncontract Cb2\n    associate Y is MidD\ncontract Cb20\n    associate Y is MidD0\ncontract Cb2B\n    associate Y is MidDB\nfunc needCa<X>(x: ref/X)\n    X is Ca\n    return\nfunc f<T, U, V, W>(t: ref/T, u: ref/U, v: ref/U.(Cb2).Y.(MidD).Next)\n    U is Cb2\n    U.(Cb2).Y.(MidD).Next is V\n    V.(Dd).W.(Ee).Next is W\n    W.(Ff).Q.(Gq).R.(MidT).Next is T\n    T.(Ca).X.(Mid).Next is U\n    need(u)\n    needO(t)\n", string.Empty },
        { "q4bn", RvA + "contract MidT\n    associate Next is Ca\n    Self.(MidT).Next is Other\ncontract MidT0\n    associate Next is Ca\ncontract MidTB\n    associate Next is Ca0\n    Self.(MidTB).Next is Other\ncontract Gq\n    associate R is MidT\ncontract Gq0\n    associate R is MidT0\ncontract GqB\n    associate R is MidTB\ncontract Ff\n    associate Q is Gq\ncontract Ff0\n    associate Q is Gq0\ncontract FfB\n    associate Q is GqB\ncontract Ee\n    associate Next is Ff\ncontract Ee0\n    associate Next is Ff0\ncontract EeB\n    associate Next is FfB\ncontract Dd\n    associate W is Ee\ncontract Dd0\n    associate W is Ee0\ncontract DdB\n    associate W is EeB\ncontract MidD\n    associate Next is Dd\ncontract MidD0\n    associate Next is Dd0\ncontract MidDB\n    associate Next is DdB\ncontract Cb2\n    associate Y is MidD\ncontract Cb20\n    associate Y is MidD0\ncontract Cb2B\n    associate Y is MidDB\nfunc needCa<X>(x: ref/X)\n    X is Ca\n    return\nfunc f<T, U, V, W>(t: ref/T, u: ref/U)\n    U is Cb20\n    U.(Cb20).Y.(MidD0).Next is V\n    V.(Dd0).W.(Ee0).Next is W\n    W.(Ff0).Q.(Gq0).R.(MidT0).Next is T\n    T.(Ca).X.(Mid).Next is U\n    need(u)\n    needO(t)\n", "UnprovenConstraint_Kd" },
        { "hq4b", RvE + "contract Ca\n    associate X is Mid\ncontract Ca0\n    associate X is Mid0\ncontract MidT\n    associate Next is Ca\n    Self.(MidT).Next is Other\ncontract MidT0\n    associate Next is Ca\ncontract MidTB\n    associate Next is Ca0\n    Self.(MidTB).Next is Other\ncontract Gq\n    associate R is MidT\ncontract Gq0\n    associate R is MidT0\ncontract GqB\n    associate R is MidTB\ncontract Ff\n    associate Q is Gq\ncontract Ff0\n    associate Q is Gq0\ncontract FfB\n    associate Q is GqB\ncontract Ee\n    associate Next is Ff\ncontract Ee0\n    associate Next is Ff0\ncontract EeB\n    associate Next is FfB\ncontract Dd\n    associate W is Ee\ncontract Dd0\n    associate W is Ee0\ncontract DdB\n    associate W is EeB\ncontract MidD\n    associate Next is Dd\ncontract MidD0\n    associate Next is Dd0\ncontract MidDB\n    associate Next is DdB\ncontract Cb2\n    associate Y is MidD\ncontract Cb20\n    associate Y is MidD0\ncontract Cb2B\n    associate Y is MidDB\nfunc needCa<X>(x: ref/X)\n    X is Ca\n    return\nfunc fj4<T, U, V, W>(dst: uniq/U, p: raw/u8)\n    U is Cb2\n    U.(Cb2).Y.(MidD).Next is V\n    V.(Dd).W.(Ee).Next is W\n    W.(Ff).Q.(Gq).R.(MidT).Next is T\n    T.(Ca).X.(Mid).Next is U\n    return\nfunc fj4Bad<T, U, V, W>(x: U) -> ()\n    U is Cb2\n    U.(Cb2).Y.(MidD).Next is V\n    V.(Dd).W.(Ee).Next is W\n    W.(Ff).Q.(Gq).R.(MidT).Next is T\n    T.(Ca).X.(Mid).Next is U\n    var t = x@move\n    var y: i32 = 1\n    var w: ref/i32 = y@ref\n    fj4<T, U, V, W>(t@uniq, w@raw@raw/u8)\n    y = 5\n    consume(t@move)\n", string.Empty }, // I at A4's text (15.6 Addresses: the raw argument `w@raw@raw/u8` carries y's Loan into t); V by S1-h18 and S2-h5, FIRST A3a
        { "hq4bbare", RvE + "contract Ca\n    associate X is Mid\ncontract Ca0\n    associate X is Mid0\ncontract MidT\n    associate Next is Ca\n    Self.(MidT).Next is Other\ncontract MidT0\n    associate Next is Ca\ncontract MidTB\n    associate Next is Ca0\n    Self.(MidTB).Next is Other\ncontract Gq\n    associate R is MidT\ncontract Gq0\n    associate R is MidT0\ncontract GqB\n    associate R is MidTB\ncontract Ff\n    associate Q is Gq\ncontract Ff0\n    associate Q is Gq0\ncontract FfB\n    associate Q is GqB\ncontract Ee\n    associate Next is Ff\ncontract Ee0\n    associate Next is Ff0\ncontract EeB\n    associate Next is FfB\ncontract Dd\n    associate W is Ee\ncontract Dd0\n    associate W is Ee0\ncontract DdB\n    associate W is EeB\ncontract MidD\n    associate Next is Dd\ncontract MidD0\n    associate Next is Dd0\ncontract MidDB\n    associate Next is DdB\ncontract Cb2\n    associate Y is MidD\ncontract Cb20\n    associate Y is MidD0\ncontract Cb2B\n    associate Y is MidDB\nfunc needCa<X>(x: ref/X)\n    X is Ca\n    return\nfunc fj4<T, U, V, W>(dst: uniq/U, p: raw/u8)\n    U is Cb2B\n    U.(Cb2B).Y.(MidDB).Next is V\n    V.(DdB).W.(EeB).Next is W\n    W.(FfB).Q.(GqB).R.(MidTB).Next is T\n    T.(Ca0).X.(Mid0).Next is U\n    return\nfunc fj4Bad<T, U, V, W>(x: U) -> ()\n    U is Cb2B\n    U.(Cb2B).Y.(MidDB).Next is V\n    V.(DdB).W.(EeB).Next is W\n    W.(FfB).Q.(GqB).R.(MidTB).Next is T\n    T.(Ca0).X.(Mid0).Next is U\n    var t = x@move\n    var y: i32 = 1\n    var w: ref/i32 = y@ref\n    fj4<T, U, V, W>(t@uniq, w@raw@raw/u8)\n    y = 5\n    consume(t@move)\n", string.Empty },
        { "fbi", RvF + "func applyC<F>(f: ref/F, p: raw/u8) -> ()\n    F is Callable<(raw/u8) -> ()>\n        effect confined\n    f(p)\n    return\ncontract InnerU\n    associate F\n    Self.(InnerU).F is Callable<(raw/u8) -> ()>\ncontract MidU\n    associate Next is InnerU\ncontract CyU\n    associate X is MidU\nfunc f<T>(w: ref/T.(InnerU).F, p: raw/u8) -> ()\n    T is CyU\n    T.(CyU).X.(MidU).Next is T\n    T.(InnerU).F is Callable<(raw/u8) -> ()>\n        effect confined\n    applyC(w, p)\n", string.Empty },
        { "fbin", RvF + "func applyC<F>(f: ref/F, p: raw/u8) -> ()\n    F is Callable<(raw/u8) -> ()>\n        effect confined\n    f(p)\n    return\ncontract InnerU\n    associate F\n    Self.(InnerU).F is Callable<(raw/u8) -> ()>\ncontract MidU\n    associate Next is InnerU\ncontract CyU\n    associate X is MidU\nfunc f<T>(w: ref/T.(InnerU).F, p: raw/u8) -> ()\n    T is CyU\n    T.(CyU).X.(MidU).Next is T\n    applyC(w, p)\n", "UnsatisfiedEffectBound_Kd" },
        { "fbiw", RvF + "func applyC<F>(f: ref/F, p: raw/u8) -> ()\n    F is Callable<(raw/u8) -> ()>\n        effect confined\n    f(p)\n    return\ncontract InnerU\n    associate F\n    Self.(InnerU).F is Callable<(raw/u8) -> ()>\ncontract MidU\n    associate Next is InnerU\ncontract CyU\n    associate X is MidU\nfunc f<T>(w: ref/T.(InnerU).F, p: raw/u8) -> ()\n    T is InnerU\n    T.(InnerU).F is Callable<(raw/u8) -> ()>\n        effect confined\n    applyC(w, p)\n", string.Empty },
        { "fbiwn", RvF + "func applyC<F>(f: ref/F, p: raw/u8) -> ()\n    F is Callable<(raw/u8) -> ()>\n        effect confined\n    f(p)\n    return\ncontract InnerU\n    associate F\n    Self.(InnerU).F is Callable<(raw/u8) -> ()>\ncontract MidU\n    associate Next is InnerU\ncontract CyU\n    associate X is MidU\nfunc f<T>(w: ref/T.(InnerU).F, p: raw/u8) -> ()\n    T is InnerU\n    applyC(w, p)\n", "UnsatisfiedEffectBound_Kd" },
        { "fci", RvF + "func applyC<F>(f: ref/F, p: raw/u8) -> ()\n    F is Callable<(raw/u8) -> ()>\n        effect confined\n    f(p)\n    return\ncontract InnerU\n    associate F\n    Self.(InnerU).F is Callable<(raw/u8) -> ()>\ncontract MidU\n    associate Next is InnerU\ncontract CyU\n    associate X is MidU\nfunc f<T>(w: ref/T.(InnerU).F, p: raw/u8) -> ()\n    T is CyU\n    T.(CyU).X.(MidU).Next is T\n    w(p)\n", string.Empty },
    };

    private const string Pq =
        "contract Pq[70]\n    associate Next is Pq\n    associate Up\n    Self.(Pq).Up is Self.(Pq).Next.(Pq).Next.(Pq).Up\n";

    // Pq with a generic integer Up (G1406-61): a literal at Up is at a generic literal position (SPEC 12.3.1, 8.7.4). The path equation is
    // Way's, not Up's: a use of `T.(Pq).Up` reads the closure of T's projections, which spends its rounds on Way (Limited from 34 levels
    // on; g-lim), while Up's class stays one Type. A class of 34 Types with PrimitiveInteger's operators takes minutes (UNSETTLED_CODE).
    private const string Gq =
        "contract Pq[36]\n    associate Next is Pq\n    associate Up is PrimitiveInteger\n    associate Way\n    Self.(Pq).Way is Self.(Pq).Next.(Pq).Way\n";

    // Pq of stride 1 (Called's form).
    private const string PqStride1 = "contract Pq[70]\n    associate Next is Pq\n    associate Up\n    Self.(Pq).Up is Self.(Pq).Next.(Pq).Up\n";

    // Mk's path equation alone (the b-pfx rows, G1406-72).
    private const string MkPfx = "contract Mk[9]\n    associate Next is Mk\n    associate Up\n    Self.(Mk).Next.(Mk).Up is Self\n";

    // The akp-nofk and ak-keep rows' program up to fkBad's body: a `uniq/T.(Mk).Next` of Mk's class (G1406-75).
    private const string Fk = "public func main() => ()\ncontract Inner\n" + Mk + Pq + "func consume<X>(x: X)\n    return\nfunc needIn<X>(x: ref/X)\n    X is Inner\n    return\n" +
        "func fk<T>(dst: uniq/T.(Mk).Next, src: ref/T) -> uniq{dst}/T.(Mk).Next\n    T is Mk\n    return dst@move\nfunc fkBad<T>(x: T.(Mk).Next, s: ref/T) -> ()\n    T is Mk\n    var t = x@move\n";

    private const string PqNeeds =
        "func needIO<X>(x: ref/X)\n    X is Inner or Other\n    return\nfunc needOI<X>(x: ref/X)\n    X is Other or Inner\n" +
        "    return\nfunc needB<X>(x: ref/X)\n    X is Other\n    X is Inner\n    return\n";

    private const string Mark = "func mark<Y>()\n    return\n";

    private const string MemberTurn =
        "contract Maker\n    associate Item\nstruct Two {origin a, origin b}\n    Self is Maker\n    associate Item is Option<ref{b}/ref{a}/i32>\n    public init() => ()\n" +
        "struct Hold<T>\n    T is Maker\n    public init() => ()\ncontract C<X>\n    X is Maker\n    associate V\n    Self.V is Hold<X>\n";

    // PLAN G881 with G881b (the owner's O-321 (b); SPEC 8.3.3 Limits, 23.1.1): a request whose extension rounds pass
    // Binding.PremiseClosureLimit is refused, and a judgment that rests on it is a resource failure, never Unknown or Refuted. Pq's
    // path equation to a deeper projection (allowed) supplies one deeper identity a round, so `T.(Pq).Up is Inner` never ends by
    // itself (pathqn above; before the bound it did not finish). Each row is a whole program after CyclePrelude. A declaration
    // whose requests are refused has the limit's record, AnalysisLimit_Kd, once (SPEC 8.3.3 Limits: "reported once ... at
    // the declaration that reaches it"), at its first refused use, and a later refused use rests on it (pq2: two uses, one record;
    // F's ruling 206), alone (pqmix beside a proven use, pqorn, pqand, pqdn, pqodd); a bare acquisition's Copy, judged at HIR
    // publication in a site frame at the Place it acquires (R7-C6 a), has it at that use (pqcopy, and pqcopy2's first read);
    // a judgment other evidence proves stands and nothing is
    // recorded (pqor, pqoro: a disjunction's Proven operand; before the bound they did not finish); a request proven within the
    // bound is proven (pqd1, pqd2, pqcopyv); a value that is moved needs no such judgment (pqmovev, pqletv, pqrefv ask none;
    // pqcallv's is MIR's Copy question after the pass, which keeps Unknown and fails no node; before the bound it did not finish).
    // The owner's O-335 (a) (SPEC 10.1, 10.4): a refusal a candidate trial reads is held to the selection and settled only by the
    // selected candidate's obligation, so a losing candidate whose `X is Inner` reaches the bound refuses nothing (xov, xovr: step 4
    // selects the candidate without the default, in either declaration order; xov0 the same loser without Pq), and the selected one's
    // is the limit's record at the call (xovn), also under ko's argument probe at `ko(mid(x, mkNone()))` (rf1n). rf1r (V: step 4
    // selects the `mid` without the default) pins today's record, the limit's at `mid(` (dev's UnprovenConstraint_Kd): a held refusal
    // nothing settles is later read as a plain Unknown, a pre-existing defect of the refusal channel, a PLAN open issue to come
    // (board D-1180; ArgFlow ruling 176), whose unit moves rf1r to accepted. Twins of other judgments a check reads: a bare owned
    // Place to `ref/X` asks no Copy (xbare), a signature's struct Constraint (xstruct, xstructv) and a conditional conformance's
    // `when` premise (xcond, xcondv).
    public static TheoryData<string, string, string> RoundBoundRows => new()
    {
        { "xov", Pq + "func pick<X, K>(x: ref/X, k: K) -> () => ()\nfunc pick<X>(x: ref/X, k: i32, tag: i32 = 0) -> ()\n    X is Inner\n    return\nfunc f<T>(x: ref/T.(Pq).Up)\n    T is Pq\n    pick(x, 0@i32)\n", string.Empty },
        { "xovr", Pq + "func pick<X>(x: ref/X, k: i32, tag: i32 = 0) -> ()\n    X is Inner\n    return\nfunc pick<X, K>(x: ref/X, k: K) -> () => ()\nfunc f<T>(x: ref/T.(Pq).Up)\n    T is Pq\n    pick(x, 0@i32)\n", string.Empty },
        { "xovn", Pq + "func pick<X>(x: ref/X, tag: i32 = 0) -> ()\n    X is Inner\n    return\nfunc f<T>(x: ref/T.(Pq).Up)\n    T is Pq\n    pick(x)\n", "AnalysisLimit_Kd" },
        { "xov0", Pq + "func pick<X, K>(x: ref/X, k: K) -> () => ()\nfunc pick<X>(x: ref/X, k: i32, tag: i32 = 0) -> ()\n    X is Inner0\n    return\nfunc f<T, U>(x: ref/U)\n    U is Mid\n    pick(x, 0@i32)\n", string.Empty },
        { "rf1r", Pq + "func mkNone<T>() -> Option<T> => .None\nfunc mid<X, R, K>(x: ref/X, o: Option<R>, k: K) -> R => $abort(\"n\")\nfunc mid<X, R>(x: ref/X, o: Option<R>, k: i32, tag: i32 = 0) -> R\n    X is Inner\n    return $abort(\"m\")\nfunc ko(y: i64) -> i32 => 1\nfunc f<T>(x: ref/T.(Pq).Up) -> i32\n    T is Pq\n    return ko(mid(x, mkNone(), 0@i32))\n", "AnalysisLimit_Kd" },
        { "rf1n", Pq + "func mkNone<T>() -> Option<T> => .None\nfunc mid<X, R>(x: ref/X, o: Option<R>, tag: i32 = 0) -> R\n    X is Inner\n    return $abort(\"m\")\nfunc ko(y: i64) -> i32 => 1\nfunc f<T>(x: ref/T.(Pq).Up) -> i32\n    T is Pq\n    return ko(mid(x, mkNone()))\n", "AnalysisLimit_Kd" },
        { "xbare", Pq + "func g<X>(x: ref/X) => ()\nfunc f<T>(x: T.(Pq).Up)\n    T is Pq\n    g(x)\n", string.Empty },
        { "xstruct", Pq + "struct Box<X>\n    X is Inner\n    var v: X\nfunc f<T>(x: ref/Box<T.(Pq).Up>)\n    T is Pq\n    return\n", "AnalysisLimit_Kd" },
        { "xstructv", Pq + "struct Box<X>\n    X is Inner\n    var v: X\nfunc f<T>(x: ref/Box<T.(Pq).Up>)\n    T is Pq\n    T.(Pq).Next.(Pq).Next.(Pq).Up is Inner\n    return\n", string.Empty },
        { "xcond", Pq + "contract Flag\nfunc needF<X>(x: ref/X)\n    X is Flag\n    return\nstruct Wrap<X>\n    var v: X\n    Self is Flag when X is Inner\nfunc f<T>(w: ref/Wrap<T.(Pq).Up>)\n    T is Pq\n    needF(w)\n", "AnalysisLimit_Kd" },
        { "xcondv", Pq + "contract Flag\nfunc needF<X>(x: ref/X)\n    X is Flag\n    return\nstruct Wrap<X>\n    var v: X\n    Self is Flag when X is Inner\nfunc f<T>(w: ref/Wrap<T.(Pq).Up>)\n    T is Pq\n    T.(Pq).Next.(Pq).Next.(Pq).Up is Inner\n    needF(w)\n", string.Empty },
        { "pq2", Pq + "func f<T>(x: ref/T.(Pq).Up)\n    T is Pq\n    need(x)\n    need(x)\n", "AnalysisLimit_Kd" },
        { "pqmix", Pq + "func f<T, V>(x: ref/T.(Pq).Up, o: ref/V)\n    T is Pq\n    V is Other\n    needO(o)\n    need(x)\n", "AnalysisLimit_Kd" },
        { "pqcopy", Pq + "func f<T>(x: T.(Pq).Up) -> T.(Pq).Up\n    T is Pq\n    return x\n", "AnalysisLimit_Kd" },
        { "pqcopyv", Pq + "func f<T>(x: T.(Pq).Up) -> T.(Pq).Up\n    T is Pq\n    T.(Pq).Next.(Pq).Next.(Pq).Up is Copy\n    return x\n", string.Empty },
        { "pqcopy2", Pq + "func f<T>(x: T.(Pq).Up) -> T.(Pq).Up\n    T is Pq\n    let y = x\n    return x\n", "AnalysisLimit_Kd" },
        { "pqor", Pq + PqNeeds + "func f<T>(x: ref/T.(Pq).Up)\n    T is Pq\n    T.(Pq).Up is Other\n    needIO(x)\n", string.Empty },
        { "pqoro", Pq + PqNeeds + "func f<T>(x: ref/T.(Pq).Up)\n    T is Pq\n    T.(Pq).Up is Other\n    needOI(x)\n", string.Empty },
        { "pqorn", Pq + PqNeeds + "func f<T>(x: ref/T.(Pq).Up)\n    T is Pq\n    needIO(x)\n", "AnalysisLimit_Kd" },
        { "pqand", Pq + PqNeeds + "func f<T>(x: ref/T.(Pq).Up)\n    T is Pq\n    T.(Pq).Up is Other\n    needB(x)\n", "AnalysisLimit_Kd" },
        { "pqmovev", Pq + "func f<T>(x: T.(Pq).Up) -> T.(Pq).Up\n    T is Pq\n    return x@move\n", string.Empty },
        { "pqletv", Pq + "func f<T>(x: T.(Pq).Up) -> T.(Pq).Up\n    T is Pq\n    let y = x@move\n    return y@move\n", string.Empty },
        { "pqrefv", Pq + "func f<T>(x: ref/T.(Pq).Up) -> ref/T.(Pq).Up\n    T is Pq\n    return x\n", string.Empty },
        { "pqcallv", Pq + "func f<T>(x: T.(Pq).Up)\n    T is Pq\n    consume(x@move)\n", string.Empty },
        { "pqd1", Pq + "func f<T>(x: ref/T.(Pq).Up)\n    T is Pq\n    T.(Pq).Next.(Pq).Next.(Pq).Up is Inner\n    need(x)\n", string.Empty },
        { "pqd2", Pq + "func f<T>(x: ref/T.(Pq).Up)\n    T is Pq\n    T.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Up is Inner\n    need(x)\n", string.Empty },
        { "pqdn", Pq + "func f<T>(x: ref/T.(Pq).Up)\n    T is Pq\n    T.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Up is Inner0\n    need(x)\n", "AnalysisLimit_Kd" },
        { "pqodd", Pq + "func f<T>(x: ref/T.(Pq).Up)\n    T is Pq\n    T.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Up is Inner\n    need(x)\n", "AnalysisLimit_Kd" },
        // The Middle's C-335 re-check (F1, F2). F1, the owner's O-345 (b) (R7-C2c2 c2-4b R4.13): one declaration that asks both
        // spellings of the Type gets one verdict for both, in either order (sp34-ab, sp34-ba), and premise order changes nothing
        // (sp34-p). F2: a member call found through Inner or Mkr at `T.Next^4.Up` or deeper (dg-*, dm-*; dev gives
        // UnresolvedBinding_Kd), and `need(x)` at the same depths (dn-*). e2-7 (F's G1406-39, G1406-19, G1406-20; SPEC 8.2.3, 8.3.3):
        // each is VALID (the premise path's Pq prefixes ground x's class in the first table, so a found row stands) and accepted:
        // sp34-* and dm-* a named Q13 class 3 move against the limit's record; dg-* as the run records them, which G1406-20 allows.
        { "sp34-p", Pq + "func f<T>(x: ref/T.(Pq).Up)\n    T.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Up is Inner\n    T is Pq\n    need(x)\n", string.Empty }, // G1406-39: class 3 (G1406-19, G1406-20)
        { "sp34-ab", Pq + "func f<T>(x: ref/T.(Pq).Up, z: ref/T.(Pq).Next.(Pq).Next.(Pq).Up)\n    T is Pq\n    T.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Up is Inner\n    need(x)\n    need(z)\n", string.Empty }, // G1406-39: class 3 (G1406-19, G1406-20)
        { "sp34-ba", Pq + "func f<T>(x: ref/T.(Pq).Up, z: ref/T.(Pq).Next.(Pq).Next.(Pq).Up)\n    T is Pq\n    T.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Up is Inner\n    need(z)\n    need(x)\n", string.Empty }, // G1406-39: class 3 (G1406-19, G1406-20)
        { "dg-2", Pq + "func f<T>(x: ref/T.(Pq).Up)\n    T is Pq\n    T.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Up is Inner\n    let g = x.get()\n    return\n", string.Empty }, // G1406-39: as the run records it (G1406-20)
        { "dg-3", Pq + "func f<T>(x: ref/T.(Pq).Up)\n    T is Pq\n    T.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Up is Inner\n    let g = x.get()\n    return\n", string.Empty }, // G1406-39: as the run records it (G1406-20)
        { "dg-8", Pq + "func f<T>(x: ref/T.(Pq).Up)\n    T is Pq\n    T.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Up is Inner\n    let g = x.get()\n    return\n", string.Empty }, // G1406-39: as the run records it (G1406-20)
        { "dm-2", Pq + "contract Mkr\n    func make(self: ref/Self) -> Self\nfunc f<T>(x: ref/T.(Pq).Up) -> T.(Pq).Up\n    T is Pq\n    T.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Up is Mkr\n    return x.make()\n", string.Empty }, // G1406-39: class 3 (G1406-19, G1406-20)
        { "dm-3", Pq + "contract Mkr\n    func make(self: ref/Self) -> Self\nfunc f<T>(x: ref/T.(Pq).Up) -> T.(Pq).Up\n    T is Pq\n    T.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Up is Mkr\n    return x.make()\n", string.Empty }, // G1406-39: class 3 (G1406-19, G1406-20)
        { "dm-8", Pq + "contract Mkr\n    func make(self: ref/Self) -> Self\nfunc f<T>(x: ref/T.(Pq).Up) -> T.(Pq).Up\n    T is Pq\n    T.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Up is Mkr\n    return x.make()\n", string.Empty }, // G1406-39: class 3 (G1406-19, G1406-20)
        { "dn-2", Pq + "func f<T>(x: ref/T.(Pq).Up)\n    T is Pq\n    T.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Up is Inner\n    need(x)\n", string.Empty },
        { "dn-3", Pq + "func f<T>(x: ref/T.(Pq).Up)\n    T is Pq\n    T.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Up is Inner\n    need(x)\n", string.Empty },
        { "dn-8", Pq + "func f<T>(x: ref/T.(Pq).Up)\n    T is Pq\n    T.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Up is Inner\n    need(x)\n", string.Empty },
    };

    // A class, so a collection, of its own, as RoundBoundProgramTests is: its programs of 70 levels take minutes together, and run beside the others.
    public sealed class RoundBoundRequestTests
    {
        [Theory]
        [MemberData(nameof(RoundBoundRows), MemberType = typeof(TypeIdentityTest))]
        public void ARequestPastTheRoundBoundIsAResourceFailure(string row, string source, string codes)
        {
            var c = MinimalEmissionTest.Analyze(ContractChain.Expand(CyclePrelude + source + "public func main() => ()\n"));
            var found = string.Join(" ", CompilationTestHelper.PublishedErrors(c).Select(static x => x.Code).Order(StringComparer.Ordinal));
            Assert.True(codes == found, row + ": " + found);
            Assert.True(DiagnosticEntries.TryGet(DiagnosticCode.AnalysisLimit_Kd, out var limit) && limit.Category == DiagnosticCategory.Resource);
        }
    }

    // The Middle's C-335 re-check, whole programs (no prelude). F1, the owner's O-345 (b) (SPEC 8.3.3 Limits: whether a limit is
    // reached never depends on spelling; R7-C2c2 c2-4b, DECISIONS R4.13: an extending request is its class's closure over the
    // declaration's grounds): x at `T.(Pq).Up` (spm-a; asking `need(x)` twice, spm-a2), `T.Next^2.Up` (spm-b), `T.Next^4.Up` (spm-c),
    // `T.Next^16.Up` (spm-e16), `T.Next^32.Up` (spm-e32), `T.Next^64.Up` (spm-d), spm-a beside an unused parameter spelled
    // `T.Next^2.Up` (spm-ay), Pq1's (stride 1, the premise at 34 links) s1-a and s1-d32 (x at `T.Next^32.Up`), and the dg and dm forms
    // without another Contract declaring the member (-solo, the premise at `T.Next^2k.Up`) are VALID (SPEC 8.2.3: the premise's path
    // is in the grounds, each Pq prefix of it supplying its identity, so x's class joins the premise's in the first table, and a found
    // row stands, 8.3.3) and accepted: F's G1406-19, a named Q13 class 3 move against dev, which gives them the limit's record. x's
    // prefix requests are first walks that prove (8.3.2), so f without `need(x)` is accepted (pfx-b, pfx-e16). The body's order
    // changes nothing (8.3.3): s1-a after a statement naming `T.Next^34` (bd-before) and before it (bd-after) are both accepted, and so
    // is s1-a beside an unused y at `T.Next^33.Up` (s1-ay33). The owner's O-413 (a) known limit (STATUS: whether an extending request
    // extends stays its first walk's, R7-M44) is unchanged; these programs no longer reach it. Each family's twins pin the
    // refusal: under stride 2 a premise at an odd depth, 3 or 67 links, joins `T.Next.Up`'s class, not x's (spm-, dg-, dm-o3 and -o67),
    // and no family's x has a premise without one (-np): INVALID (SPEC 8.2.3), x's class never closes, so the limit's record (8.3.3).
    // Under stride 1 every depth joins x's class, so s1- and bd-o3 and -o67 are VALID: -o3 is accepted, and -o67 has the limit's
    // record at the use, which 8.3.3 allows (F's G1406-39 and G1406-22: record selection, a Q13 class 4 move). e2-7 (G1406-26 D1;
    // SPEC 8.2.3, 8.3.3): Bt's closure (two recursive associates) is Limited under O-532 (b); a call asking `Option<T> is Result<T, i32>` differs
    // at known heads, an answer that reads no closure, so the clause is Refuted and excludes the call (10.1 step 5; G3390): NoApplicableOverload_Kd (bt-indep0), beside a let the closure
    // leaves open, whose record is the limit's (bt-indep). G1406-57 (SPEC 8.5.2, 8.3.3): the fa- form reads `T.(Pq).Up.F`
    // unqualified, so F is discovered over x's rows: at `T.Next^4.Up` it is found (fa-2, VALID, accepted); at 3 links x's class never
    // closes (fa-o3, INVALID), so the miss is the limit's record, not a Language miss. G1406-58/-59/-60 (SPEC 8.2.3, 8.3.3): a mismatch
    // under Pq's cut closure whose heads differ reads no closure, so it keeps its TypeMismatch_Kd: Option against Result (b1o, b1p), a literal
    // (b1q) or a closure (f3) at Option, a closure's arity at a Function Type (f-clo); a literal at Up itself reads Up's class, so it
    // is the limit's record (f-lit). d1v's clause is reflexive after substitution, so it is accepted. G1406-65 (SPEC 8.2.3, 10.8;
    // acceptance moves against fe99a67df5, as dev): with U explicit no callable evidence is needed, so a choice refuses nothing and the
    // clause's Proven stands (d1v, p2-proj, p5-joined, whose Option<T.Next^2.Up> is Option<T.Up> by Pq's own clause); p4-inferred is
    // invalid, T in no argument, and keeps its UnboundTypeArgument_Kd; d1v-na, d1v-np, p2-na and p5-na (no U slot evidence, the
    // subject's Member judged, R7-C2c2 c2-4) are accepted. G1406-61 (SPEC 12.3.1, 8.7.4):
    // under Gq, Up is proven PrimitiveInteger (a Proven stands at a limit), so a floating-point literal at Up, unsigned or signed,
    // is decided by the literal alone and keeps its TypeMismatch_Kd (g-flt, g-neg), and an integer literal is accepted (g-int);
    // g-lim shows the limit there: a Contract that nothing supplies at Up is the limit's record.
    public static TheoryData<string, string, string> RoundBoundProgramRows => new()
    {
        { "spm-a", "contract Inner\ncontract Pq[70]\n    associate Next is Pq\n    associate Up\n    Self.(Pq).Up is Self.(Pq).Next.(Pq).Next.(Pq).Up\nfunc need<X>(x: ref/X)\n    X is Inner\n    return\nfunc f<T>(x: ref/T.(Pq).Up)\n    T is Pq\n    T.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Up is Inner\n    need(x)\npublic func main() => ()\n", string.Empty },
        { "spm-a2", "contract Inner\ncontract Pq[70]\n    associate Next is Pq\n    associate Up\n    Self.(Pq).Up is Self.(Pq).Next.(Pq).Next.(Pq).Up\nfunc need<X>(x: ref/X)\n    X is Inner\n    return\nfunc f<T>(x: ref/T.(Pq).Up)\n    T is Pq\n    T.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Up is Inner\n    need(x)\n    need(x)\npublic func main() => ()\n", string.Empty },
        { "spm-b", "contract Inner\ncontract Pq[70]\n    associate Next is Pq\n    associate Up\n    Self.(Pq).Up is Self.(Pq).Next.(Pq).Next.(Pq).Up\nfunc need<X>(x: ref/X)\n    X is Inner\n    return\nfunc f<T>(x: ref/T.(Pq).Next.(Pq).Next.(Pq).Up)\n    T is Pq\n    T.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Up is Inner\n    need(x)\npublic func main() => ()\n", string.Empty },
        { "spm-c", "contract Inner\ncontract Pq[70]\n    associate Next is Pq\n    associate Up\n    Self.(Pq).Up is Self.(Pq).Next.(Pq).Next.(Pq).Up\nfunc need<X>(x: ref/X)\n    X is Inner\n    return\nfunc f<T>(x: ref/T.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Up)\n    T is Pq\n    T.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Up is Inner\n    need(x)\npublic func main() => ()\n", string.Empty },
        { "spm-e16", "contract Inner\ncontract Pq[70]\n    associate Next is Pq\n    associate Up\n    Self.(Pq).Up is Self.(Pq).Next.(Pq).Next.(Pq).Up\nfunc need<X>(x: ref/X)\n    X is Inner\n    return\nfunc f<T>(x: ref/T.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Up)\n    T is Pq\n    T.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Up is Inner\n    need(x)\npublic func main() => ()\n", string.Empty },
        { "spm-e32", "contract Inner\ncontract Pq[70]\n    associate Next is Pq\n    associate Up\n    Self.(Pq).Up is Self.(Pq).Next.(Pq).Next.(Pq).Up\nfunc need<X>(x: ref/X)\n    X is Inner\n    return\nfunc f<T>(x: ref/T.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Up)\n    T is Pq\n    T.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Up is Inner\n    need(x)\npublic func main() => ()\n", string.Empty },
        { "spm-d", "contract Inner\ncontract Pq[70]\n    associate Next is Pq\n    associate Up\n    Self.(Pq).Up is Self.(Pq).Next.(Pq).Next.(Pq).Up\nfunc need<X>(x: ref/X)\n    X is Inner\n    return\nfunc f<T>(x: ref/T.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Up)\n    T is Pq\n    T.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Up is Inner\n    need(x)\npublic func main() => ()\n", string.Empty },
        { "spm-ay", "contract Inner\ncontract Pq[70]\n    associate Next is Pq\n    associate Up\n    Self.(Pq).Up is Self.(Pq).Next.(Pq).Next.(Pq).Up\nfunc need<X>(x: ref/X)\n    X is Inner\n    return\nfunc f<T>(x: ref/T.(Pq).Up, y: ref/T.(Pq).Next.(Pq).Next.(Pq).Up)\n    T is Pq\n    T.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Next.(Pq).Up is Inner\n    need(x)\npublic func main() => ()\n", string.Empty },
        { "pfx-b", Spm(2, string.Empty, "    return\n"), string.Empty },
        { "pfx-e16", Spm(16, string.Empty, "    return\n"), string.Empty },
        { "s1-a", Pq1(0, string.Empty, "    need(x)\n"), string.Empty },
        { "s1-d32", Pq1(32, string.Empty, "    need(x)\n"), string.Empty },
        { "s1-ay33", Pq1(0, ", y: ref/T" + Next(33) + ".(Pq).Up", "    need(x)\n"), string.Empty },
        { "bd-before", PqProgram(1, Mark, 0, string.Empty, Up(34, "Inner"), "    mark<T" + Next(34) + ">()\n    need(x)\n"), string.Empty },
        { "bd-after", PqProgram(1, Mark, 0, string.Empty, Up(34, "Inner"), "    need(x)\n    mark<T" + Next(34) + ">()\n"), string.Empty },
        { "dg-2-solo", Dg(Up(4, "Inner")), string.Empty },
        { "dg-3-solo", Dg(Up(6, "Inner")), string.Empty },
        { "dg-8-solo", Dg(Up(16, "Inner")), string.Empty },
        { "dm-2-solo", Dm(Up(4, "Mkr")), string.Empty },
        { "dm-3-solo", Dm(Up(6, "Mkr")), string.Empty },
        { "dm-8-solo", Dm(Up(16, "Mkr")), string.Empty },
        { "spm-o3", PqProgram(2, string.Empty, 0, string.Empty, Up(3, "Inner"), "    need(x)\n"), "AnalysisLimit_Kd" },
        { "spm-o67", PqProgram(2, string.Empty, 0, string.Empty, Up(67, "Inner"), "    need(x)\n"), "AnalysisLimit_Kd" },
        { "spm-np", PqProgram(2, string.Empty, 0, string.Empty, string.Empty, "    need(x)\n"), "AnalysisLimit_Kd" },
        { "s1-o3", PqProgram(1, string.Empty, 0, string.Empty, Up(3, "Inner"), "    need(x)\n"), string.Empty },
        { "s1-o67", PqProgram(1, string.Empty, 0, string.Empty, Up(67, "Inner"), "    need(x)\n"), string.Empty }, // V, accepted (Q13 class 3, counted)
        { "s1-np", PqProgram(1, string.Empty, 0, string.Empty, string.Empty, "    need(x)\n"), "AnalysisLimit_Kd" },
        { "bd-o3", PqProgram(1, Mark, 0, string.Empty, Up(3, "Inner"), "    need(x)\n    mark<T" + Next(34) + ">()\n"), string.Empty },
        { "bd-o67", PqProgram(1, Mark, 0, string.Empty, Up(67, "Inner"), "    need(x)\n    mark<T" + Next(34) + ">()\n"), string.Empty }, // V, accepted (Q13 class 3, counted)
        { "bd-np", PqProgram(1, Mark, 0, string.Empty, string.Empty, "    need(x)\n    mark<T" + Next(34) + ">()\n"), "AnalysisLimit_Kd" },
        { "dg-o3", Dg(Up(3, "Inner")), "AnalysisLimit_Kd" },
        { "dg-o67", Dg(Up(67, "Inner")), "AnalysisLimit_Kd" },
        { "dg-np", Dg(string.Empty), "AnalysisLimit_Kd" },
        { "dm-o3", Dm(Up(3, "Mkr")), "AnalysisLimit_Kd" },
        { "dm-o67", Dm(Up(67, "Mkr")), "AnalysisLimit_Kd" },
        { "dm-np", Dm(string.Empty), "AnalysisLimit_Kd" },
        { "fa-o3", Fa(Up(3, "Inner")), "AnalysisLimit_Kd" }, // G1406-57: before, UnresolvedBinding_Kd at the name (dev's too)
        { "fa-2", Fa(Up(4, "Inner")), string.Empty },
        { "bt-indep", "contract Bt[9]\n    associate L is Bt\n    associate R is Bt\n    associate Up\n    Self.(Bt).L.(Bt).Up is Self\n    Self.(Bt).R.(Bt).Up is Self\nfunc same<A, B>(x: ref/A, y: ref/B) -> i32\n    A is B\n    return 0\nfunc probe<T>(a: ref/T.(Bt).L.(Bt).Up, o: ref/Option<T>, r: ref/Result<T, i32>) -> i32\n    T is Bt\n    let x: ref/T.(Bt).R = a\n    return same(o, r)\npublic func main() => ()\n", "AnalysisLimit_Kd NoApplicableOverload_Kd" },
        { "bt-indep0", "contract Bt[9]\n    associate L is Bt\n    associate R is Bt\n    associate Up\n    Self.(Bt).L.(Bt).Up is Self\n    Self.(Bt).R.(Bt).Up is Self\nfunc same<A, B>(x: ref/A, y: ref/B) -> i32\n    A is B\n    return 0\nfunc probe<T>(o: ref/Option<T>, r: ref/Result<T, i32>) -> i32\n    T is Bt\n    return same(o, r)\npublic func main() => ()\n", "NoApplicableOverload_Kd" },
        { "b1o", Pq + "func f<T>(o: Option<T.(Pq).Up>) -> i32\n    T is Pq\n    let r: Result<i32, i32> = o@move\n    return 0\npublic func main() => ()\n", "TypeMismatch_Kd" },
        { "b1p", Pq + "func f<T>(o: ref/Option<T.(Pq).Up>) -> i32\n    T is Pq\n    let r: ref/Result<i32, i32> = o\n    return 0\npublic func main() => ()\n", "TypeMismatch_Kd" },
        { "b1q", Pq + "func f<T>(x: ref/T.(Pq).Up) -> i32\n    T is Pq\n    let r: Option<T.(Pq).Up> = 1\n    return 0\npublic func main() => ()\n", "TypeMismatch_Kd" },
        { "f3", Pq + "func f<T>(x: ref/T.(Pq).Up) -> i32\n    T is Pq\n    let g: Option<T.(Pq).Up> = func () => 1\n    return 0\npublic func main() => ()\n", "TypeMismatch_Kd" },
        { "f-clo", Pq + "func f<T>(x: ref/T.(Pq).Up) -> i32\n    T is Pq\n    let g: (T.(Pq).Up) -> i32 = func (a, b) => 1\n    return 0\npublic func main() => ()\n", "TypeMismatch_Kd" },
        { "f-lit", Pq + "func f<T>(x: ref/T.(Pq).Up) -> i32\n    T is Pq\n    let r: T.(Pq).Up = 1\n    return 0\npublic func main() => ()\n", "AnalysisLimit_Kd" },
        { "d1v", Pq + "func need<U, T>(u: ref/U) -> i32\n    T is Pq\n    U is Option<T.(Pq).Up>\n    return 0\nfunc f<T>(o: ref/Option<T.(Pq).Up>) -> i32\n    T is Pq\n    return need<Option<T.(Pq).Up>, T>(o)\npublic func main() => ()\n", string.Empty },
        { "p2-proj", Pq + "func need<U, T>(u: ref/U) -> i32\n    T is Pq\n    U is T.(Pq).Up\n    return 0\nfunc f<T>(o: ref/T.(Pq).Up) -> i32\n    T is Pq\n    return need<T.(Pq).Up, T>(o)\npublic func main() => ()\n", string.Empty },
        { "p5-joined", Pq + "func need<U, T>(u: ref/U) -> i32\n    T is Pq\n    U is Option<T.(Pq).Up>\n    return 0\nfunc f<T>(o: ref/Option<T.(Pq).Next.(Pq).Next.(Pq).Up>) -> i32\n    T is Pq\n    return need<Option<T.(Pq).Next.(Pq).Next.(Pq).Up>, T>(o)\npublic func main() => ()\n", string.Empty },
        { "p4-inferred", Pq + "func need<U, T>(u: ref/U) -> i32\n    T is Pq\n    U is Option<T.(Pq).Up>\n    return 0\nfunc f<T>(o: ref/Option<T.(Pq).Up>) -> i32\n    T is Pq\n    return need(o)\npublic func main() => ()\n", "UnboundTypeArgument_Kd" },
        // G1406-67 (SPEC 10.5.2, 10.8, 8.3.3): U's Callable Constraint, at T.Next^40.Up in U's class (8.2.3), gives the fixed expected
        // call signature S = `() -> X`, and x's `() -> i32` binds X through S; X is in no parameter and S's Constraint needs no slot
        // the call leaves unbound. t1: S past the round bound, so "X unbound" rests on the cut, the limit at the call; t1b: S inside
        // the bound, X = i32, accepted.
        { "t1", Called("func need<U, X, T>(u: ref/U, t: ref/T) -> i32\n    T is Pq\n    U is T.(Pq).Up\n" + Up(40, "Callable<() -> X>") + "    return 0\n", "x: ref/T.(Pq).Up, t: ref/T) -> i32", "    T.(Pq).Up is Callable<() -> i32>\n    return need(x, t)\n"), "AnalysisLimit_Kd" },
        { "t1b", Called("func need<U, X, T>(u: ref/U, t: ref/T) -> i32\n    T is Pq\n    U is T.(Pq).Up\n" + Up(1, "Callable<() -> X>") + "    return 0\n", "x: ref/T.(Pq).Up, t: ref/T) -> i32", "    T.(Pq).Up is Callable<() -> i32>\n    return need(x, t)\n"), string.Empty },
        // G1406-72 (SPEC 10.5.2, 10.8, 8.3.3): a Limited S is the limit's record only where a judged Callable Constraint of the callee
        // (its subject no unbound slot) names an unbound slot in its signature. U's class never closes (Mk's), but b-pfx and b-pfx-u
        // have no Callable Constraint, and b-pfx-z's is Z's, unbound and not judged: X's Language record, as on dev (before, the limit's,
        // a lost independent record). s-bound's is W's, bound by `o`, and whether W is in U's class (stride 2, an odd depth) is read over
        // a class that never closes: the limit, as t1.
        { "b-pfx", MkPfx + "func need<U, X>(u: ref/U) -> i32\n    X is Mk\n    U is X.(Mk).Next.(Mk).Up\n    return 0\nfunc f(v: ref/i32) -> i32\n    return need(v)\npublic func main() => ()\n", "UnboundTypeArgument_Kd" },
        { "b-pfx-u", MkPfx + "func need<U, X>(u: ref/U) -> i32\n    U is Mk\n    X is U.(Mk).Next\n    return 0\nfunc f<T>(t: ref/T) -> i32\n    T is Mk\n    return need(t)\npublic func main() => ()\n", "UnboundTypeArgument_Kd" },
        { "b-pfx-z", MkPfx + "func need<U, X, Z>(u: ref/U) -> i32\n    X is Mk\n    U is X.(Mk).Next.(Mk).Up\n    Z is Callable<() -> X>\n    return 0\nfunc f(v: ref/i32) -> i32\n    return need(v)\npublic func main() => ()\n", "UnboundTypeArgument_Kd" },
        { "s-bound", Pq + "func need<U, W, X, T>(u: ref/U, t: ref/T, w: ref/Option<W>) -> i32\n    T is Pq\n    U is T.(Pq).Up\n    W is T" + Next(3) + ".(Pq).Up\n    W is Callable<() -> X>\n    return 0\nfunc f<T>(x: ref/T.(Pq).Up, t: ref/T, o: ref/Option<T" + Next(3) + ".(Pq).Up>) -> i32\n    T is Pq\n    T.(Pq).Up is Callable<() -> i32>\n    return need(x, t, o)\npublic func main() => ()\n", "AnalysisLimit_Kd" },
        // G1406-74, G1406-75 (SPEC 10.2, 3.5.3, 10.8, 8.2.3, 8.3.3): consume's X fits neither `uniq/T.(Mk).Next` nor its terminal, so
        // whether the terminal is a read Type (a proof over Mk's class, which never closes) is not asked: akp-nofk is accepted and
        // ak-keep, its invalid counterpart, keeps its two independent records (before, each also the limit's at consume's call).
        // b-pfx-zp's Callable Constraint is Z's, unbound and linked to no bound slot, so it is not judged: X's Language record (before,
        // the limit's). t2's X is linked to U by `U is X.(Pq).Up`, so its Constraint is judged over the cut: the limit, as t1.
        { "akp-nofk", Fk + "    let k = t@uniq\n    consume(k@move)\n", string.Empty },
        { "ak-keep", Fk + "    let k = fk<T>(t@uniq, s)\n    consume(t@move)\n    consume(k@move)\n", "ComparisonLoanConflict_Kd OwnershipDepthLimit_Kd" },
        { "b-pfx-zp", MkPfx + "func need<U, X, Z>(u: ref/U) -> i32\n    X is Mk\n    U is X.(Mk).Next.(Mk).Up\n    Z is Mk\n    Z.(Mk).Up is Callable<() -> X>\n    return 0\nfunc f(v: ref/i32) -> i32\n    return need(v)\npublic func main() => ()\n", "UnboundTypeArgument_Kd" },
        { "t2", PqStride1 + "func need<U, X>(u: ref/U) -> i32\n    X is Pq\n    U is X.(Pq).Up\n    X" + Next(40) + ".(Pq).Up is Callable<() -> X>\n    return 0\nfunc f<T>(x: ref/T.(Pq).Up) -> i32\n    T is Pq\n    T.(Pq).Up is Callable<() -> T>\n    return need(x)\npublic func main() => ()\n", "AnalysisLimit_Kd" },
        // G1406-68 (SPEC 10.5.2, 10.8, 8.3.3): the callee's T is bound only through S = `() -> T` against x's known call signature,
        // T.(Pq).Up's, identical to T.Next^40.Up's only past the round bound, so "T unbound" rests on the cut: the limit at the call.
        // r2 calls f itself and r2c Box's constructor from Box's Type function (a constructor's slots are its structure's, 10.8.1), so
        // the caller's T is the callee's by symbol; r2n calls a separate g, and r2m's g also carries the premise over its own A.
        { "r2", PqStride1 + "func f<T, U>(u: ref/U, x: ref/T.(Pq).Up) -> i32\n    T is Pq\n    U is Callable<() -> T>\n" + Up(40, "Callable<() -> T>") + "    return f(x, x)\npublic func main() => ()\n", "AnalysisLimit_Kd" },
        { "r2n", PqStride1 + "func g<A, U>(u: ref/U, x: ref/A.(Pq).Up) -> i32\n    A is Pq\n    U is Callable<() -> A>\n    return 0\nfunc f<T, V>(v: ref/V, x: ref/T.(Pq).Up) -> i32\n    T is Pq\n" + Up(40, "Callable<() -> T>") + "    return g(x, x)\npublic func main() => ()\n", "AnalysisLimit_Kd" },
        { "r2m", PqStride1 + "func g<A, U>(u: ref/U, x: ref/A.(Pq).Up) -> i32\n    A is Pq\n    U is Callable<() -> A>\n    A" + Next(40) + ".(Pq).Up is Callable<() -> A>\n    return 0\nfunc f<T, V>(v: ref/V, x: ref/T.(Pq).Up) -> i32\n    T is Pq\n" + Up(40, "Callable<() -> T>") + "    return g(x, x)\npublic func main() => ()\n", "AnalysisLimit_Kd" },
        { "r2c", PqStride1 + "struct Box<T, U>\n    T is Pq\n    U is Callable<() -> T>\n" + Up(40, "Callable<() -> T>") + "    init(u: ref/U, x: ref/T.(Pq).Up) => ()\n    func make(x: ref/T.(Pq).Up) -> i32\n        let b = Box.init(x, x)\n        return 0\npublic func main() => ()\n", "AnalysisLimit_Kd" },
        // G1516 (SPEC 10.8, 8.2.3, 8.3.3): within the round bound (the premise states T.(Pq).Up's signature directly), r2's and r2c's
        // self-calls bind U' := U and T' := T part by part from the caller's own `ref/T.(Pq).Up`, so both are accepted (r2-in, r2c-in, V;
        // UnboundTypeArgument_Kd before, Q13 named class 1 acceptance moves); a premise whose signature refutes U's Callable Constraint
        // leaves no applicable candidate (r2-inx, r2c-inx, I).
        { "r2-in", PqStride1 + "func f<T, U>(u: ref/U, x: ref/T.(Pq).Up) -> i32\n    T is Pq\n    U is Callable<() -> T>\n" + Up(0, "Callable<() -> T>") + "    return f(x, x)\npublic func main() => ()\n", string.Empty },
        { "r2-inx", PqStride1 + "func f<T, U>(u: ref/U, x: ref/T.(Pq).Up) -> i32\n    T is Pq\n    U is Callable<() -> T>\n" + Up(0, "Callable<() -> i32>") + "    return f(x, x)\npublic func main() => ()\n", "NoApplicableOverload_Kd" },
        { "r2c-in", PqStride1 + "struct Box<T, U>\n    T is Pq\n    U is Callable<() -> T>\n" + Up(0, "Callable<() -> T>") + "    init(u: ref/U, x: ref/T.(Pq).Up) => ()\n    func make(x: ref/T.(Pq).Up) -> i32\n        let b = Box.init(x, x)\n        return 0\npublic func main() => ()\n", string.Empty },
        { "r2c-inx", PqStride1 + "struct Box<T, U>\n    T is Pq\n    U is Callable<() -> T>\n" + Up(0, "Callable<() -> i32>") + "    init(u: ref/U, x: ref/T.(Pq).Up) => ()\n    func make(x: ref/T.(Pq).Up) -> i32\n        let b = Box.init(x, x)\n        return 0\npublic func main() => ()\n", "NoApplicableOverload_Kd" },
        { "d1v-na", Pq + "func need<U, T>() -> i32\n    T is Pq\n    U is Option<T.(Pq).Up>\n    return 0\nfunc f<T>() -> i32\n    T is Pq\n    return need<Option<T.(Pq).Up>, T>()\npublic func main() => ()\n", string.Empty },
        { "d1v-np", Pq + "func need<U, T>(u: ref/Option<T.(Pq).Up>) -> i32\n    T is Pq\n    U is Option<T.(Pq).Up>\n    return 0\nfunc f<T>(o: ref/Option<T.(Pq).Up>) -> i32\n    T is Pq\n    return need<Option<T.(Pq).Up>, T>(o)\npublic func main() => ()\n", string.Empty },
        { "p2-na", Pq + "func need<U, T>() -> i32\n    T is Pq\n    U is T.(Pq).Up\n    return 0\nfunc f<T>() -> i32\n    T is Pq\n    return need<T.(Pq).Up, T>()\npublic func main() => ()\n", string.Empty },
        { "p5-na", Pq + "func need<U, T>() -> i32\n    T is Pq\n    U is Option<T.(Pq).Up>\n    return 0\nfunc f<T>() -> i32\n    T is Pq\n    return need<Option<T.(Pq).Next.(Pq).Next.(Pq).Up>, T>()\npublic func main() => ()\n", string.Empty },
        { "g-lim", Gq + "contract Inner\nfunc need<X>(x: ref/X)\n    X is Inner\n    return\nfunc f<T>(x: ref/T.(Pq).Up)\n    T is Pq\n    need(x)\npublic func main() => ()\n", "AnalysisLimit_Kd" },
        { "g-flt", Gq + "func f<T>(x: ref/T.(Pq).Up) -> i32\n    T is Pq\n    let r: T.(Pq).Up = 1.5\n    return 0\npublic func main() => ()\n", "TypeMismatch_Kd" },
        { "g-neg", Gq + "func f<T>(x: ref/T.(Pq).Up) -> i32\n    T is Pq\n    let r: T.(Pq).Up = -1.5\n    return 0\npublic func main() => ()\n", "TypeMismatch_Kd" },
        { "g-int", Gq + "func f<T>(x: ref/T.(Pq).Up) -> i32\n    T is Pq\n    let r: T.(Pq).Up = 1\n    return 0\npublic func main() => ()\n", string.Empty },
    };

    public sealed class RoundBoundProgramTests
    {
        [Theory]
        [MemberData(nameof(RoundBoundProgramRows), MemberType = typeof(TypeIdentityTest))]
        public void ARoundBoundProgramHasItsRecords(string row, string source, string codes)
        {
            var c = MinimalEmissionTest.Analyze(ContractChain.Expand(source));
            var found = string.Join(" ", CompilationTestHelper.PublishedErrors(c).Select(static x => x.Code).Order(StringComparer.Ordinal));
            Assert.True(codes == found, row + ": " + found);
        }
    }

    // R7-C2c2 c2-4b commit (2) (design R3.5, R4.12; SPEC 8.2.3 Cycles and Identity premises): Triage8's rows, a parameter identical
    // to its own projection (`T is T.(C).X`, either side) and its twins: every use reads the Types in the class's form in its view,
    // so each valid row is accepted with no record (before: InternalInvariant_Kd from MIR's Type agreement for t00, t07-t12, t15,
    // t16, NoApplicableOverload_Kd for t14's call, TypeMismatch_Kd for t17's return); t13-ownbare, a bare owned value used as a
    // value, keeps its TransferRequired_Kd (SPEC 3.5).
    [Theory]
    [InlineData("t8.t00-cyc2", "contract C\n    associate X\nfunc f<T>(x: ref/T)\n    T is C\n    T is T.(C).X\n    let y = x\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("t8.t01-nolet", "contract C\n    associate X\nfunc f<T>(x: ref/T)\n    T is C\n    T is T.(C).X\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("t8.t02-nocycle", "contract C\n    associate X\nfunc f<T>(x: ref/T)\n    T is C\n    let y = x\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("t8.t03-swap", "contract C\n    associate X\nfunc f<T>(x: ref/T)\n    T is C\n    T.(C).X is T\n    let y = x\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("t8.t05-paramid", "contract C\n    associate X\nfunc f<T, U>(x: ref/T)\n    T is C\n    T is U\n    let y = x\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("t8.t06-projparam", "contract C\n    associate X\nfunc f<T, U>(x: ref/U)\n    T is C\n    U is T.(C).X\n    let y = x\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("t8.t07-projx", "contract C\n    associate X\nfunc f<T>(x: ref/T.(C).X)\n    T is C\n    T is T.(C).X\n    let y = x\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("t8.t08-annot", "contract C\n    associate X\nfunc f<T>(x: ref/T)\n    T is C\n    T is T.(C).X\n    let y: ref/T = x\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("t8.t09-discard", "contract C\n    associate X\nfunc f<T>(x: ref/T)\n    T is C\n    T is T.(C).X\n    _ = x\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("t8.t10-copy", "contract C\n    associate X\nfunc f<T>(x: ref/T)\n    T is C\n    T is T.(C).X\n    let y = x@copy\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("t8.t11-move", "contract C\n    associate X\nfunc f<T>(x: ref/T)\n    T is C\n    T is T.(C).X\n    let y = x@move\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("t8.t12-ownmove", "contract C\n    associate X\nfunc f<T>(x: T)\n    T is C\n    T is T.(C).X\n    let y = x@move\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("t8.t13-ownbare", "contract C\n    associate X\nfunc f<T>(x: T)\n    T is C\n    T is T.(C).X\n    let y = x\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "TransferRequired_Kd: let y = x")]
    [InlineData("t8.t14-call", "contract C\n    associate X\nfunc g<U>(v: ref/U)\n    ()\nfunc f<T>(x: ref/T)\n    T is C\n    T is T.(C).X\n    g(x)\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("t8.t15-uniq", "contract C\n    associate X\nfunc f<T>(x: uniq/T)\n    T is C\n    T is T.(C).X\n    let y = x\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("t8.t16-var", "contract C\n    associate X\nfunc f<T>(x: ref/T)\n    T is C\n    T is T.(C).X\n    var y = x\n    ()\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("t8.t17-rv", "contract C\n    associate X\nfunc f<T>(x: T) -> T\n    T is C\n    T is T.(C).X\n    return x@move\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("t8.t18-ownret", "contract C\n    associate X\nfunc f<T>(x: T) -> T\n    T is C\n    return x@move\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    [InlineData("t8.t19-refret", "contract C\n    associate X\nfunc f<T>(x: ref/T) -> ref/T\n    T is C\n    T is T.(C).X\n    return x\npublic func main() -> ()\n    Console.writeLine(\"ok\")\n", "")]
    // A class whose Member writes a projection of a constructed Type (`Op<U>.(K).A` beside a borrow): the projection is its binding there too
    // (SPEC 8.2.3 Projections), so the class has one form, which a use at another Origin meets (before: InternalInvariant_Kd at a call,
    // TypeMismatch_Kd at a relation). A projection that no path selects stays unresolved, with its premise's record.
    [InlineData("selected.levels", "contract K\n    associate A\nstruct Lv<E, G>\n    Self is K\n    associate K.A is (ref/E) -> (ref/E, G)\n    public init() => ()\nfunc f<T, U>(x: ref/T, u: ref/U, v: ref/U) -> ref{v}/U\n    T is Lv<U, Lv<U, i32>.(K).A>.(K).A\n    let p = x(u)\n    return p.1(v).0\npublic func main() => ()\n", "")]
    [InlineData("selected.levels-i", "contract K\n    associate A\nstruct Lv<E, G>\n    Self is K\n    associate K.A is (ref/E) -> (ref/E, G)\n    public init() => ()\nfunc f<T, U>(x: ref/T, u: ref/U, v: ref/U) -> ref{u}/U\n    T is Lv<U, Lv<U, i32>.(K).A>.(K).A\n    let p = x(u)\n    return p.1(v).0\npublic func main() => ()\n", "UnprovenOriginRelation_Kd: return p.1(v).0")]
    [InlineData("selected.three", "contract K\n    associate A\nstruct Lv<E, G>\n    Self is K\n    associate K.A is (ref/E) -> (ref/E, G)\n    public init() => ()\nfunc f<T, U>(x: ref/T, u: ref/U, v: ref/U, w: ref/U) -> ref{w}/U\n    T is Lv<U, Lv<U, Lv<U, i32>.(K).A>.(K).A>.(K).A\n    let p = x(u)\n    let q = p.1(v)\n    return q.1(w).0\npublic func main() => ()\n", "")]
    [InlineData("selected.nominal", "struct Two<X, Y>\n    public let a: X\n    public let b: Y\n    public init(a: X, b: Y)\n        self.a = a@move\n        self.b = b@move\ncontract K\n    associate A\nstruct Ln<E, G>\n    Self is K\n    associate K.A is (ref/E) -> Two<ref/E, G>\n    public init() => ()\nfunc f<T, U>(x: ref/T, u: ref/U, v: ref/U) -> ref{v}/U\n    T is Ln<U, Ln<U, i32>.(K).A>.(K).A\n    let p = x(u)\n    let h = p.b@ref\n    let q = h(v)\n    return q.a\npublic func main() => ()\n", "")]
    [InlineData("selected.written", "contract K\n    associate A\nstruct Lv<E, G>\n    Self is K\n    associate K.A is (ref/E) -> (ref/E, G)\n    public init() => ()\nstruct Op<E>\n    Self is K\n    associate K.A is Option<E>\n    public init() => ()\nfunc f<T, U>(x: ref/T, u: ref/U) -> Option<U>\n    T is (ref/U) -> (ref/U, Op<U>.(K).A)\n    let p = x(u)\n    return p.1@move\npublic func main() => ()\n", "")]
    [InlineData("selected.unselected-i", "contract K\n    associate A\ncontract Mark\nstruct Cn<E>\n    Self is K when E is Mark\n        associate K.A is Option<E>\n    public init() => ()\nfunc f<T, U>(x: ref/T, u: ref/U) -> Option<U>\n    T is (ref/U) -> (ref/U, Cn<U>.(K).A)\n    let p = x(u)\n    return p.1@move\npublic func main() => ()\n", "UnprovenConstraint_Kd: T is (ref/U) -> (ref/U, Cn<U>.(K).A)")]
    [InlineData("selected.abstract", "contract K\n    associate A\nstruct Id<E>\n    Self is K\n    associate K.A is E\n    public init() => ()\nfunc f<T, U>(x: ref/T, u: ref/U, w: U) -> U\n    T is (ref/U) -> (ref/U, Id<U>.(K).A)\n    let p = x(u)\n    return p.1@move\npublic func main() => ()\n", "")]
    [InlineData("selected.abstract-i", "contract K\n    associate A\nstruct Id<E>\n    Self is K\n    associate K.A is E\n    public init() => ()\nfunc f<T, U, V>(x: ref/T, u: ref/U) -> V\n    T is (ref/U) -> (ref/U, Id<U>.(K).A)\n    let p = x(u)\n    return p.1@move\npublic func main() => ()\n", "TypeMismatch_Kd: return p.1@move")]
    [InlineData("selected.related", "contract K\n    associate A\nstruct Lv<E, G>\n    Self is K\n    associate K.A is (ref/E) -> (ref/E, G)\n    public init() => ()\nfunc f<T, U>(x: T) -> ()\n    T is Lv<U, Lv<U, i32>.(K).A>.(K).A\n    let g: (ref/U) -> (ref/U, (ref/U) -> (ref/U, i32)) = x@move\n    ()\npublic func main() => ()\n", "")]
    [InlineData("selected.related-i", "contract K\n    associate A\nstruct Lv<E, G>\n    Self is K\n    associate K.A is (ref/E) -> (ref/E, G)\n    public init() => ()\nfunc f<T, U>(x: T) -> ()\n    T is Lv<U, Lv<U, i32>.(K).A>.(K).A\n    let g: (ref/U) -> (ref/U, (ref/U) -> (ref/U, i64)) = x@move\n    ()\npublic func main() => ()\n", "TypeMismatch_Kd: let g: (ref/U) -> (ref/U, (ref/U) -> (ref/U, i64)) = x@move")]
    [InlineData("selected.fixed", "contract K\n    associate A\nstruct Pr<E, G>\n    Self is K\n    associate K.A is (E, G)\n    public init() => ()\nfunc f<T, U>(u: ref{origin b}/U, w: (U, i32), z: ref{origin a}/U) -> T\n    T is Pr<ref{a}/U, Pr<U, i32>.(K).A>.(K).A\n    b outlives a\n    let t = (u, w@move)\n    return t@move\npublic func main() => ()\n", "")]
    [InlineData("selected.fixed-i", "contract K\n    associate A\nstruct Pr<E, G>\n    Self is K\n    associate K.A is (E, G)\n    public init() => ()\nfunc f<T, U>(u: ref{origin b}/U, w: (U, i32), z: ref{origin a}/U) -> T\n    T is Pr<ref{a}/U, Pr<U, i32>.(K).A>.(K).A\n    let t = (u, w@move)\n    return t@move\npublic func main() => ()\n", "UnprovenOriginRelation_Kd: return t@move")]
    [InlineData("selected.family", "contract K\n    associate A\nstruct Op<E>\n    Self is K\n    associate K.A is Option<E>\n    public init() => ()\ncontract L\n    associate Lent{origin a}\ncontract Lb<U>: L\n    U is Owned\n    associate L.Lent{origin a} is (ref{a}/U, Op<U>.(K).A)\nfunc f<T, U>(u: ref/U, w: Option<U>) -> T.(L).Lent{u}\n    T is Lb<U>\n    U is Owned\n    return (u, w@move)\npublic func main() => ()\n", "")]
    // PLAN G3573 (Q-1765; SPEC 8.2.3): beside `E is Store<K>`, `K is i32` the Types `E.V`, `Option<K>` and `Option<i32>` are one. The atom's judge asked for its
    // Member's Member; each asked Type has a table of its own, and the two constructed ones named each other, until the stack ended (exit 0xC00000FD, dev W-723).
    // An atom is judged on its Member, read once; a relation that the body needs is asked as before.
    [InlineData("member.turn-v", MemberTurn + "func run<E, Q>(e: ref/E, k: ref/Q, x: uniq/ref{origin b}/i32, y: ref{origin a}/i32)\n    E is C<Q>\n    Q is Two{a: a, b: b}\n    a outlives b\n    x@follow = y\npublic func main() => ()\n", "")]
    [InlineData("member.turn-plain-v", "contract Store<K>\n    associate V\n    Self.V is Option<K>\n    func at(self: ref/Self, key: K) -> Self.V\nfunc f<E, K>(e: ref/E, k: K) -> E.(Store<K>).V\n    E is Store<K>\n    K is i32\n    return e.at(k)\npublic func main() => ()\n", "")]
    [InlineData("member.turn-i", MemberTurn + "func run<E, Q>(e: ref/E, k: ref/Q, x: uniq/ref{origin a}/i32, y: ref{origin b}/i32)\n    E is C<Q>\n    Q is Two{a: a, b: b}\n    x@follow = y\npublic func main() => ()\n", "UnprovenOriginRelation_Kd: x@follow = y")]
    public void ATriage8UseReadsItsClassesForm(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines($"{form} [c2-4b]", program, records);

    // R7-C2c2 c2-4b (DECISIONS R4.13; the owner's O-345 (b)): an extending request re-roots whenever its class's table keys its root
    // lower, and starts its closure again from that key (Binding.IdentityRestarts, exact). mate: `T.(Q).C.(Q).Up` is `T.(Q).B.(Q).Up`
    // (T's clause) and that is `T.(Q).B.(Q).A` (T.B's clause, joined by a round), where the premise proves `need(x)` (mate-v, valid:
    // SPEC 8.2.3's grounds include the identities `T is Q` supplies at every depth); with the premise at `T.(Q).B.(Q).B.(Q).A` no
    // identity reaches x's class (mate-i, invalid: the proof is missing, SPEC 8.3.2). e2-7 (G1406-55 S3, G1406-49 (4)): a re-root is
    // counted once per view and serial, and a filed class's member reads its key's closure, so no request closes a filed class again
    // (FileClosure). A publication forgets an earlier serial's filings (E27-BOUND (P), R7-M20), so a later serial's request re-roots
    // again. Term by term: Q's view (serial 1, at contract Q) re-roots `Self.(Q).X.(Q).Up` to `Self.(Q).X.(Q).A` for X = A, B, C (3);
    // f's validation request (serial 2) closes its part `T.(Q).C.(Q).C.(Q).Up` in two steps, to `T.(Q).C.(Q).C.(Q).A` and then
    // `T.(Q).C.(Q).B.(Q).A` (R7-M44: an extending request counts its own closure's re-roots, 2). PLAN G2588 (rule O): f's header
    // binds after the gates; the use supply in x's Type first proves `T.(Q).C is Q` in serial 1, which re-roots `T.(Q).B.(Q).Up` to
    // `T.(Q).B.(Q).A` (1), then supplies Q at `T.(Q).C`, which moves f's view to serial 2; the document-local cut before
    // SettlePremiseFailures (E27-BOUND (P)) forgets the filing kept for serial 1, so the validation's two steps are serial 2's and Check
    // reads its filing (0). PLAN G2863: f's stated Types are read before its header (PublishStatedTypes), which closes T, so the
    // header's use supply reads the premise `T.(Q).B.(Q).A is Inner` outside T's closure (first inside it before, kept as written) and
    // closes its Type, which files the class's member `T.(Q).B.(Q).Up` under it (S3): the header still asks `T.(Q).B.(Q).Up`, reads
    // that filing and re-roots nothing (0 for 1). mate-v: 3 + 0 + 2 = 5 (6 without the cut: the final publication forgets the serial-1
    // filing the validation read, and Check re-roots `T.(Q).B.(Q).Up`). The others keep the header's 1: mate-i's premise is of another
    // class, and in mate-sel F's closure reads the premise first, as written. mate-i re-roots `T.(Q).B.(Q).Up` in serial 1 and again in
    // its validation's serial 2 (1 + 1): 3 + 2 + 2 = 7.
    // mate-sel (f with a Callable parameter whose effect item selects P at `T.(Q).A.(Q).B`, a projection
    // the header does not use; misplaced, SPEC 8.11.1): the selector's use supply proves its use in serial 2, re-rooting x's part in its
    // two steps (2), and moves f's view to serial 3; after the cut the validation (serial 3) closes that class and `T.(Q).A.(Q).C.(Q).Up`
    // (2 + 2): 3 + 1 + 2 + 4 = 10 (11 without the cut: 3 + 1 + 2, the validation's 2 for `T.(Q).A.(Q).C.(Q).Up` alone as it reads the
    // serial-2 filing, and Check's 3, that class again and `T.(Q).B.(Q).Up`). spm-a's x at `T.(Pq).Up` re-roots once: the
    // premise's member `T.Next^68.Up`, first seen at round 68, to `T.Up`, its class's least key (serial 1). spm-b (x at `T.Next^2.Up`)
    // re-roots that member in its signature's serial 1 and again in its validation's serial 3: 2. Dev's 2, 2, 0 and 0 counted one
    // request's steps alone; e2-7's head before the fix measured 9, 9, 1 and 5, a class closed again by a later request of the same
    // serial (a defect, fixed and not counted). R7-C2c3 k32fix: one closure serves each Dec component of T(G), filed under each key
    // on its members' chains with its own S3 (FileClosure), so spm's member reads that closure and no request re-roots it (0, 0).
    // PLAN G2978 (SPEC 8.3.3): Q, which required itself, is a finite chain, so the terms above, a recursive Q's, are history. A row counts
    // what the program adds to its Contracts alone: 0, 2 and 2, measured alike with this text on the compiler before G2978 and after it.
    // `need(x)` in f's body stands alone, so it is asked at the Origins of its use (SPEC 10.1), not in the selection's view, whose closures are its own;
    // a second call in the body adds none (mate-v2).
    [Theory]
    [MemberData(nameof(ReRootRows))]
    public void AnExtendingRequestReRootsToItsClassesLeastKey(string row, string source, int restarts, string codes)
    {
        var c = MinimalEmissionTest.Analyze(ContractChain.Expand(source));
        Assert.Equal(codes, string.Join(" ", CompilationTestHelper.PublishedErrors(c).Select(static x => x.Code)));
        var contracts = MinimalEmissionTest.Analyze(ContractChain.Expand(source[..source.IndexOf("func f<", StringComparison.Ordinal)] + "public func main() => ()\n"));
        var found = c.Binding.IdentityRestarts - contracts.Binding.IdentityRestarts;
        Assert.True(restarts == found, $"{row}: {found} re-rootings");
    }

    public static TheoryData<string, string, int, string> ReRootRows => new()
    {
        { "mate-v", Mate("T.(Q).B.(Q).A"), 0, string.Empty }, // G2978: f reads filed classes alone
        { "mate-v2", Mate("T.(Q).B.(Q).A").Replace("    need(x)\n", "    need(x)\n    need(x)\n", StringComparison.Ordinal), 0, string.Empty }, // Q-1638: a second call in the body, no re-root more
        { "mate-i", Mate("T.(Q).B.(Q).B.(Q).A"), 2, "UnprovenConstraint_Kd" }, // G2978
        { "mate-sel", MateSelector, 2, "InvalidEffectBound_Kd" }, // G2978
        { "spm-a", Spm(0, string.Empty, "    need(x)\n"), 0, string.Empty }, // R7-C3 (C-c): keyed by its class from the start; e2-7 (G1406-20, G1406-53 S3; Q13 named class 1 acceptance move): valid by SPEC 8.2.3 and accepted, as RoundBoundProgramRows' spm-a; its one re-root was `T.Next^68.Up`'s to `T.Up`, which dev's limit stopped before (0) and k32fix's shared closure leaves none (0)
        { "spm-b", Spm(2, string.Empty, "    need(x)\n"), 0, string.Empty }, // e2-7 (G1406-20; Q13 named class 1 acceptance move): valid by SPEC 8.2.3 and accepted, as RoundBoundProgramRows' spm-b; 2 re-roots before k32fix, derived above (G1406-55 S3 (a)), 0 since
    };

    private const string PqUses = "func f<T>(x: ref/T.(Pq).Up, y: ref/T.(Pq).Up)\n    T is Pq\n";

    private const string MateSelector = "contract Inner\ncontract P<T>\n    func value(self: ref/Self, x: T) -> T\ncontract Q[9]\n    associate A is Q\n" +
        "    associate B is Q\n    associate C is Q\n    associate Up\n    Self.(Q).C.(Q).Up is Self.(Q).B.(Q).Up\n    Self.(Q).Up is Self.(Q).A\n" +
        "func need<X>(x: ref/X)\n    X is Inner\n    return\nfunc f<T, F>(x: ref/T.(Q).C.(Q).Up, g: ref/F)\n    T is Q\n    T.(Q).B.(Q).A is Inner\n" +
        "    F is Callable<() -> i32>\n        effect (P<T.(Q).A.(Q).B>).value confined\n    need(x)\npublic func main() => ()\n";

    private const string HasItems = "contract Has1\n    associate Item is Inner\ncontract Has2\n    associate Item is Inner\ncontract Has3\n    associate Item is Inner\n";

    private const string BoxWhen = HasItems + "struct Box<T>\n    var v: i32\n    Self is Has1 when T is Pq\n        associate Has1.Item is T.(Pq).Up\n" +
        "    Self is Has2 when T is Pq\n        associate Has2.Item is T.(Pq).Up\n";

    private const string Below = "T.(H0).X.(A1).Y";

    private const string Shows = "contract S1\n    func show(self: ref/Self) -> i32\ncontract S2\n    func show(self: ref/Self) -> i32\n";

    private const string Makes = "contract S1\n    func mk() -> i32\ncontract S2\n    func mk() -> i32\n";

    private const string Associates = "contract S1\n    associate El\ncontract S2\n    associate El\n";

    private const string NeedG = "func needG<X>() -> i32\n    X is G\n    return 0\n";

    private const string NeedCall = "func need<X>(x: ref/X) -> i32\n    X is Callable<() -> i32>\n    return 0\n";

    private const string FanMate = "contract Pr\n    associate X\n";

    private const string Mates = "T is Pr\n    S is Pr\n    T.(Pr).X is M\n    S.(Pr).X is M";

    // The delta re-check's ov3, line for line: two paths to one conformance (D: C), C's under `T.Next^68.Up is Inner`, D's under that,
    // `T.Next^69.Up is Inner` and `T is Copy`; the agreement of C's two paths reaches the bound where their mappings are compared (G1406-53).
    private static readonly string Ov3SelfC = "    Self is C when T is Pq_70, T" + string.Concat(Enumerable.Repeat(".(Pq).Next", 68)) + ".(Pq).Up is Inner";

    private static readonly string Ov3SelfD = "    Self is D when T is Pq_70, T" + string.Concat(Enumerable.Repeat(".(Pq).Next", 68)) + ".(Pq).Up is Inner, T" +
        string.Concat(Enumerable.Repeat(".(Pq).Next", 69)) + ".(Pq).Up is Inner, T is Copy";

    private static readonly string Ov3 = "contract Inner\n    associate Z\n" + Pq + "contract C\n    associate Item\ncontract D: C\nstruct Box<T>\n    var v: i32\n" + Ov3SelfC + "\n" +
        "        associate C.Item is T.(Pq).Up.(Inner).Z\n" + Ov3SelfD + "\n        associate C.Item is T.(Pq).Next.(Pq).Up.(Inner).Z\npublic func main() => ()\n";

    private static readonly string Ov3Same = Ov3.Replace("T.(Pq).Next.(Pq).Up.(Inner).Z", "T.(Pq).Up.(Inner).Z", StringComparison.Ordinal);

    private static readonly string Ov3Sup = "contract K\n    associate E\ncontract Ki: K\n    Self.(K).E is i32\ncontract Ks: K\n    Self.(K).E is string\n" +
        Ov3Same.Replace(Ov3SelfC, Ov3SelfC + ", T is Ki", StringComparison.Ordinal).Replace(Ov3SelfD, Ov3SelfD + ", T is Ks", StringComparison.Ordinal);

    private static readonly string Ov3Pair2 = string.Concat(new[] { Ov3SelfC, Ov3SelfD }.Select(static x => x.Replace(" when", "2 when", StringComparison.Ordinal) + "\n        associate C2.Item is T.(Pq).Up.(Inner).Z\n"));

    private static readonly string Ov3Two = Ov3Same.Replace("contract C\n", "contract C2\n    associate Item\ncontract D2: C2\ncontract C\n", StringComparison.Ordinal)
        .Replace("public func main", Ov3Pair2 + "public func main", StringComparison.Ordinal);

    // PLAN G881b, F's ruling 216 (SPEC 8.3.3 Limits: the limit "is reported once ... at the declaration that reaches it"; 8.2.1,
    // 7.5): the declaration whose premise closure reaches the bound is the nearest one with a Constraint region, so a refused use in
    // an `if`, `do`, `while` or `for` body, a match arm or a Closure (none states premises: a Closure's body is an ExecutableBody,
    // F.9.1) is its definition's and rests on the definition's one record, at its first refused use (the review's tw-blk, tw-blk2,
    // tw-do, tw-while with the nested use on `y`, so the record's line names the use: N1); a named function written in the body is
    // its own declaration (tw-local: two records); a bare acquisition's Copy, judged at HIR publication in a site frame at the Place
    // (R7-C6 a), records at its first refused use (tw-copyblk; before, with no frame open, at the declaration).
    // Each row is a whole declaration after CyclePrelude and Pq; b0cec6e90 gave the block's, arm's or Closure's own record too.
    // F's ruling 220 (SPEC 8.2.3, 8.8.1: a conditional conformance's scope is a constrained declaration of its own): a conformance
    // path's requests extend the closure of the declaration whose premises it extends, so each conditional conformance has its own
    // record (tw-cc2, tw-cc3; de975db32 gave the Type's one) and a direct conformance's are its Type's (tw-ccdir: one record).
    public static TheoryData<string, string, string> RoundBoundDeclarationRows => new()
    {
        { "tw-blk", PqUses + "    need(x)\n    if true\n        need(y)\n", "AnalysisLimit_Kd: need(x)" },
        { "tw-blk2", PqUses + "    if true\n        need(y)\n    need(x)\n", "AnalysisLimit_Kd: need(y)" },
        { "tw-do", PqUses + "    need(x)\n    do\n        need(y)\n", "AnalysisLimit_Kd: need(x)" },
        { "tw-while", PqUses + "    need(x)\n    while true\n        need(y)\n", "AnalysisLimit_Kd: need(x)" },
        { "tw-for", PqUses + "    need(x)\n    for _ in 0..2\n        need(y)\n", "AnalysisLimit_Kd: need(x)" },
        { "tw-arm", PqUses + "    need(x)\n    match 1\n        1 => need(y)\n        _ => ()\n", "AnalysisLimit_Kd: need(x)" },
        { "tw-closure", PqUses + "    need(x)\n    let g = func () => need(y)\n", "AnalysisLimit_Kd: need(x)" },
        { "tw-local", PqUses + "    need(x)\n    func g<U>(z: ref/U.(Pq).Up)\n        U is Pq\n        need(z)\n", "AnalysisLimit_Kd: need(x) | AnalysisLimit_Kd: need(z)" },
        { "tw-copyblk", "func f<T>(x: T.(Pq).Up) -> T.(Pq).Up\n    T is Pq\n    if true\n        return x\n    return x\n", "AnalysisLimit_Kd: return x" },
        { "tw-cc2", BoxWhen, "AnalysisLimit_Kd: Self is Has1 when T is Pq_70 | AnalysisLimit_Kd: Self is Has2 when T is Pq_70" },
        { "tw-cc3", BoxWhen + "    Self is Has3 when T is Pq\n        associate Has3.Item is T.(Pq).Up\n", "AnalysisLimit_Kd: Self is Has1 when T is Pq_70 | AnalysisLimit_Kd: Self is Has2 when T is Pq_70 | AnalysisLimit_Kd: Self is Has3 when T is Pq_70" },
        { "tw-ccdir", HasItems + "struct Box<T>\n    T is Pq\n    var v: i32\n    Self is Has1\n    associate Has1.Item is T.(Pq).Up\n    Self is Has2\n    associate Has2.Item is T.(Pq).Up\n", "AnalysisLimit_Kd: Self is Has1" },
    };

    [Theory]
    [MemberData(nameof(RoundBoundDeclarationRows))]
    public void ADeclarationsLimitIsRecordedOnceAtItsFirstRefusedUse(string row, string source, string records)
        => CompilationTestHelper.AssertRecordsAtLines(row, ContractChain.Expand(CyclePrelude + Pq + source + "public func main() => ()\n"), records);

    // F's ruling 222 (SPEC 8.3.3 Limits, 23.1.2): a check that reads a declaration the premise-closure limit refused rests on the
    // limit's record and keeps none of its own (8d4e74206 gave each reader an InvalidConstraint_Kd beside the limit). ov3 is invalid
    // (G1406-52, SPEC 8.9.2): C's own path and D's refinement give C.Item `T.Up.Z` and `T.Next.Up.Z`, never one Type in the paths'
    // joint head scope, which holds no Contract atom, so the disagreement is both clauses' record before any condition is asked (R7-C9, F5;
    // the limit met on the way hid it). ov3-same: with one Type the mappings are compared under both conditions, whose closure reaches
    // the bound. e2-7 (G1406-53; Q13 class 4, counted): D's judgments are Proven within the cut,
    // and Proven results stand (8.3.3), so D records nothing (dev's limit at `Self is D` was D's closure stopping before the proof);
    // the agreement's refusal is at C's path `Self is C`, the declaration that reaches it. ov3-own: C's specification names no associate
    // of Inner, an independent failure whose record stays (23.1.2); `Self is C` rests on that specification and keeps no
    // InvalidAssociatedType_Kd of its own (PLAN G1405 with G1386's unit; Q13 rule W: one dependent record), and the agreement's refusal
    // reaches that already-failed `Self is C` (rule W), so the specification's record is the program's one. ov3-sup: the two conditions also
    // supply facts that cannot both hold (Ki's E is i32, Ks's string), and the conditions' proofs still reach the bound. ov3-two: a second
    // such pair, of another Contract, reaches it too: the pairs' agreement is the Type's (8.9.2), so the program has the Type's one refusal.
    public static TheoryData<string, string, string> RefusedDeclarationReadRows => new()
    {
        { "ov3", Ov3, "IncompatibleContractImplementation_Kd: " + Ov3SelfC.Trim() + " | IncompatibleContractImplementation_Kd: " + Ov3SelfD.Trim() },
        { "ov3-same", Ov3Same, "AnalysisLimit_Kd: " + Ov3SelfC.Trim() },
        {
            "ov3-own", Ov3.Replace("(Inner).Z\n    Self is D", "(Inner).Zz\n    Self is D", StringComparison.Ordinal),
            "UnresolvedBinding_Kd: associate C.Item is T.(Pq).Up.(Inner).Zz"
        },
        { "ov3-sup", Ov3Sup, "AnalysisLimit_Kd: " + Ov3SelfC.Trim() + ", T is Ki" },
        { "ov3-two", Ov3Two, "AnalysisLimit_Kd: " + Ov3SelfC.Trim() },
    };

    [Theory]
    [MemberData(nameof(RefusedDeclarationReadRows))]
    public void ACheckReadingARefusedDeclarationRestsOnItsLimit(string row, string source, string records)
        => CompilationTestHelper.AssertRecordsAtLines(row, ContractChain.Expand(source), records);

    // G1406-18 C1 (SPEC 8.3.3 Limits, 23.1.2; twins-c5c's c5c-nc and the selection and effect twins): a reader whose answer the cut
    // rows of a Limited reading could make negative is refused, and its check's later records rest on that limit. Each program is
    // valid: by the grounds (8.2.3) x at `T.(Pq).Up` is x at `T.Next^k.Up` for every k, so the premise at 40 links, past the round
    // bound, applies; the allowed outcomes are acceptance or the limit once at the use or at the declaration that reaches it (8.3.3),
    // never a Language record from the cut rows (one failed requirement, the callee's premise, which the limit answers: 23.1.2).
    // c5c-nc: x's one Callable premise past the
    // bound, the not-callable record's writer refusing over the callable rows' reading (Calls.cs; G1406-64, G1406-65: PLAN G1495
    // closes, no NotCallable_Kd beside the limit); c5c-sel: two premises within the bound and the applicable one past it
    // (FailCallableCandidates); c5c-ef: a confined Callable premise past the bound used through a confined requirement
    // (UnsatisfiedEffectBound_Kd). G1406-65 (the writers of a reader's miss; SPEC 8.3.3): e12-inf and e12-exp, F's Callable clause
    // judged over x's cut rows (10.8; the judge's own Unknown, 12a (i)); e12-noexp, R bound only by F's call signature, which the
    // cut rows hide (the unbound-slot record's writer, 12a (ii)); e7-req, Hm's requirement `get` through Up's premise (8.4; the
    // requirement miss's writer); e1-unq, `Up.Z` naming Hz's Z unqualified (8.5.2), and e1-assoc, the
    // qualified `.(Hz).Z`, whose late check asks the judge (Q-1774): its look-up reads the premise in its class's form, x's own Type, so
    // both are accepted. Each -in twin has its premise within the bound and is accepted. Against dev (Q13
    // class 3, counted, to 8.3.3): c5c-nc NotCallable_Kd, e12-inf and e12-exp UnprovenConstraint_Kd, e12-noexp UnboundTypeArgument_Kd,
    // e1-unq UnresolvedBinding_Kd. R7-C2c3 Dec (K1; Q13, counted): e12-inf and e12-exp are accepted (class 3, both labelled V before
    // the run): E as Dec links the premise at 40 to x's class. e7-req is accepted (PLAN G2863; class 3, counted; V: x's Type and the
    // premise's subject are one Type, 8.2.3, so x has Hm's `get`, 8.4): f's stated Types are read before its header, which closes T, so
    // the header's supply first reads the premise outside T's closure, in its class's form `T.(Pq).Up is Hm`, and the premise's
    // judgment (JudgeFacts) and the use prove it there; read first inside T's closure, it was kept as written, and the judgment over
    // the Limited closure recorded the limit at the header. e7-req-i, its adversarial twin (I: the premise at 40 gives Hn, which has
    // no `get`): the limit at the use, never acceptance. e12-inf-i, e12-inf's adversarial twin (I: the premise gives
    // R = bool where f's result is i32): the limit or the mismatch, never acceptance. R7-C2c3 (F's C2C3-31 item 3): c5c-nc, c5c-sel and
    // c5c-ef stay at the limit at their use, where acceptance is possible: since K1, FirstRows does not reach a linked fact that
    // Supply reaches (the PLAN open issue; never a Language record, never an acceptance). Their move to acceptance (Q13 class 3) is
    // the Front's c5c-read's, the unit that removes the issue.
    public static TheoryData<string, string, string> RefusedReadingReaderRows => new()
    {
        { "c5c-nc", Called(string.Empty, "x: ref/T.(Pq).Up) -> i32", $"    T{Next(40)}.(Pq).Up is Callable<() -> i32>\n    return x()\n"), "AnalysisLimit_Kd: return x()" }, // PLAN G1495 closes (G1406-65; Q13 class 3, counted: dev records NotCallable_Kd alone on this valid program, fe99a67df5 the limit beside it; 23.1.2, one failed requirement)
        {
            "c5c-sel", Called(
                string.Empty,
                "x: ref/T.(Pq).Up) -> i32",
                $"    T{Next(2)}.(Pq).Up is Callable<() -> i32>\n    T{Next(3)}.(Pq).Up is Callable<(i32) -> i32>\n    T{Next(40)}.(Pq).Up is Callable<(bool) -> i32>\n    return x(true)\n"),
            "AnalysisLimit_Kd: return x(true)"
        },
        {
            "c5c-ef", Called(
                "func applyC<F>(f: ref/F, p: raw/u8) -> ()\n    F is Callable<(raw/u8) -> ()>\n        effect confined\n    f(p)\n    return\n",
                "w: ref/T.(Pq).Up, p: raw/u8) -> ()",
                $"    T{Next(40)}.(Pq).Up is Callable<(raw/u8) -> ()>\n        effect confined\n    applyC(w, p)\n"),
            "AnalysisLimit_Kd: applyC(w, p)"
        },
        { "e12-inf", Called("func call<F, R>(f: ref/F) -> R\n    F is Callable<() -> R>\n    return f()\n", "x: ref/T.(Pq).Up) -> i32", Up(40, "Callable<() -> i32>") + "    return call(x)\n"), string.Empty }, // R7-C2c3 Dec (K1; Q13 class 3, counted): V, accepted
        { "e12-exp", Called("func call<F, R>(f: ref/F) -> R\n    F is Callable<() -> R>\n    return f()\n", "x: ref/T.(Pq).Up) -> i32", Up(40, "Callable<() -> i32>") + "    return call<T.(Pq).Up, i32>(x)\n"), string.Empty }, // R7-C2c3 Dec (K1; Q13 class 3, counted): V, accepted
        { "e12-inf-i", Called("func call<F, R>(f: ref/F) -> R\n    F is Callable<() -> R>\n    return f()\n", "x: ref/T.(Pq).Up) -> i32", Up(40, "Callable<() -> bool>") + "    return call(x)\n"), "AnalysisLimit_Kd: return call(x)" }, // e12-inf's adversarial twin (I, SPEC 8.3.3: R = bool, f's result i32): the limit or the mismatch, never ""
        { "e12-noexp", Called("func call<F, R>(f: ref/F) -> R\n    F is Callable<() -> R>\n    return f()\n", "x: ref/T.(Pq).Up) -> i32", Up(40, "Callable<() -> i32>") + "    let r = call(x)\n    return 0\n"), "AnalysisLimit_Kd: let r = call(x)" },
        { "e12-inf-in", Called("func call<F, R>(f: ref/F) -> R\n    F is Callable<() -> R>\n    return f()\n", "x: ref/T.(Pq).Up) -> i32", Up(1, "Callable<() -> i32>") + "    return call(x)\n"), string.Empty },
        { "e7-req", Called("contract Hm\n    func get(self: ref/Self) -> i32\n", "x: ref/T.(Pq).Up) -> i32", Up(40, "Hm") + "    return x.get()\n"), string.Empty }, // PLAN G2863 (Q13 class 3, counted): V, accepted; the limit at the header before
        { "e7-req-i", Called("contract Hm\n    func get(self: ref/Self) -> i32\ncontract Hn\n    func got(self: ref/Self) -> i32\n", "x: ref/T.(Pq).Up) -> i32", Up(40, "Hn") + "    return x.get()\n"), "AnalysisLimit_Kd: return x.get()" }, // e7-req's adversarial twin (I, SPEC 8.4: no premise gives x Hm): the limit or the miss, never ""
        { "e7-req-in", Called("contract Hm\n    func get(self: ref/Self) -> i32\n", "x: ref/T.(Pq).Up) -> i32", Up(1, "Hm") + "    return x.get()\n"), string.Empty },
        { "e1-unq", Called("contract Hz\n    associate Z\n", "x: ref/T.(Pq).Up.Z) -> i32", Up(40, "Hz") + "    return 0\n"), string.Empty }, // Q-1774 (Q13 class 3, counted): V, accepted
        { "e1-unq-in", Called("contract Hz\n    associate Z\n", "x: ref/T.(Pq).Up.Z) -> i32", Up(1, "Hz") + "    return 0\n"), string.Empty },
        { "e1-assoc", Called("contract Hz\n    associate Z\n", "x: ref/T.(Pq).Up.(Hz).Z) -> i32", Up(40, "Hz") + "    return 0\n"), string.Empty }, // Q-1774 (Q13 class 3, counted): V, accepted
        { "e1-assoc-in", Called("contract Hz\n    associate Z\n", "x: ref/T.(Pq).Up.(Hz).Z) -> i32", Up(1, "Hz") + "    return 0\n"), string.Empty },
    };

    [Theory]
    [MemberData(nameof(RefusedReadingReaderRows))]
    public void AReaderOverACutReadingRestsOnItsLimit(string row, string source, string records)
        => CompilationTestHelper.AssertRecordsAtLines(row, ContractChain.Expand(source), records);

    // R7-C2c3 (SPEC 8.3.3 Limits and Finality, 23.1.1): a link past Binding.LinkRowLimit premises ends every supply of its request, which
    // walks once more over the listed facts, so its declaration has the limit's one record whatever the order of its clauses and of its
    // uses: never an acceptance of an invalid program, nor a Language record a dropped premise answers. fan-*: a finite chain of Contracts
    // (Fan), the largest supply within the limit (in: its answers stand) and one level more (out, and every other row). Labels: -v valid
    // (refused at the limit, which 8.3.3 allows), the others invalid. recursive-*: a Contract over its own argument is its declaration's
    // error, CyclicBinding_Kd at each such Contract (SPEC 8.3.3, PLAN G2978). The link's walk (SupplyOf) reads no clause's state, so it
    // still meets the limit where one link repeats: the record at f, which goes with the walk (PLAN G170). It ends whatever the growth:
    // one argument, a shared one (dag), two links by turns (swing), three Contracts in either order of their clauses (flip).
    public static TheoryData<string, string, string> LinkRowRows => new()
    {
        { "fan-in-v", Fan(-1, "G") + NeedG + FanOf("T", "T"), string.Empty },
        { "fan-in-i", Fan(-1) + NeedG + FanOf("T", "T"), "UnprovenConstraint_Kd: let p = needG<T>()" },
        { "fan-out-v", Fan(0, "G") + NeedG + FanOf("T", "T"), "AnalysisLimit_Kd: func f<T>() -> i32" },
        { "fan-out-i", Fan(0) + NeedG + FanOf("T", "T"), "AnalysisLimit_Kd: func f<T>() -> i32" },
        { "fan-after-i", Fan(0) + NeedG + FanOf("T, S", "T", "S", "S is G"), "AnalysisLimit_Kd: func f<T, S>() -> i32" },
        { "fan-before-i", Fan(0) + NeedG + FanOf("T, S", "S", "T", "S is G"), "AnalysisLimit_Kd: func f<T, S>() -> i32" },
        { "fan-mate-i", Fan(0) + NeedG + FanMate + FanOf("M, T, S", "T.(Pr).X", "S.(Pr).X", Mates), "AnalysisLimit_Kd: func f<M, T, S>() -> i32" },
        { "fan-mate-back-i", Fan(0) + NeedG + FanMate + FanOf("M, T, S", "S.(Pr).X", "T.(Pr).X", Mates), "AnalysisLimit_Kd: func f<M, T, S>() -> i32" },
        { "fan-mate-v", Fan(0) + NeedG + FanMate + FanOf("M, T, S", "T.(Pr).X", "S.(Pr).X", Mates + "\n    M is G"), "AnalysisLimit_Kd: func f<M, T, S>() -> i32" },
        { "fan-copy-i", Fan(0) + TwoBelow("Copy") + FanOf("T", null, null, "T is Two<T>\n    T is not Copy"), "AnalysisLimit_Kd: func f<T>() -> i32" },
        { "fan-call-v", Fan(0) + TwoBelow("Callable<() -> i32>") + NeedCall + "func f<T>(x: ref/T) -> i32\n    T is F0<T, i32>\n    T is Two<T>\n    return need(x)\n", "AnalysisLimit_Kd: func f<T>(x: ref/T) -> i32" },
        { "fan-call-i", Fan(0) + TwoBelow("Callable<() -> i64>") + NeedCall + "func f<T>(x: ref/T) -> i32\n    T is F0<T, i32>\n    T is Two<T>\n    return need(x)\n", "AnalysisLimit_Kd: func f<T>(x: ref/T) -> i32" },
        { "fan-silent-v", Fan(0) + "group K\n    public func needs<X>(x: ref/X)\n        X is G\n        ()\nstruct S<T>\n    T is F0<T, i32>\n    T is G\n    public func a(self: ref/Self, x: ref/T) => K.needs(x)\n    public func b(self: ref/Self, x: ref/T) => K.needs(x)\n", "AnalysisLimit_Kd: struct S<T> | AnalysisLimit_Kd: public func a(self: ref/Self, x: ref/T) => K.needs(x) | AnalysisLimit_Kd: public func b(self: ref/Self, x: ref/T) => K.needs(x)" }, // Q-1562 p3: a and b read the view of S, and the limit is each one's own, though its answer is proven
        { "recursive-own-i", "contract F0<A, B>\n    A is F0<Self, Option<B>>\ncontract G\n" + NeedG + FanOf("T", "T"), "CyclicBinding_Kd: contract F0<A, B> | AnalysisLimit_Kd: func f<T>() -> i32" },
        { "recursive-dag-i", "contract F0<A, B>\n    A is F0<Self, (B, B)>\ncontract G\n" + NeedG + FanOf("T", "T"), "CyclicBinding_Kd: contract F0<A, B> | AnalysisLimit_Kd: func f<T>() -> i32" },
        { "recursive-swing-i", Swing("A, B", "Self.(H).N.(H).N is K2<A, (Self, B)>", "U, E"), "CyclicBinding_Kd: contract K2<A, B>: H | CyclicBinding_Kd: contract K3<A, B>: H | AnalysisLimit_Kd: func f<U, E>() -> i32" },
        { "recursive-swing-param-i", Swing("A, B, C", "C is K2<A, (Self, B), Self>", "U, E, U"), "CyclicBinding_Kd: contract K2<A, B, C>: H | CyclicBinding_Kd: contract K3<A, B, C>: H | AnalysisLimit_Kd: func f<U, E>() -> i32" },
        { "recursive-flip-i", Flip(true), "CyclicBinding_Kd: contract D0<A, B> | CyclicBinding_Kd: contract D1<A, B> | CyclicBinding_Kd: contract D2<A, B> | AnalysisLimit_Kd: func f<T>() -> i32" },
        { "recursive-flip-back-i", Flip(false), "CyclicBinding_Kd: contract D0<A, B> | CyclicBinding_Kd: contract D1<A, B> | CyclicBinding_Kd: contract D2<A, B> | AnalysisLimit_Kd: func f<T>() -> i32" },
    };

    // A reader that finds one candidate has an answer, not a miss: with the second candidate behind the cut (`cut`) its use has the limit's
    // record, and with both listed (small) its own rule's: 8.6.4 (member, type-member, property), 8.5.2 (associate, and in a Contract's own
    // scope: contract), 8.10 (receiver), 4.7.1 (index). Each with its valid twin (-v), whose third chain states nothing more: refused at the
    // limit alone. signature*: 10.5.2, one signature found over the cut is no S of the candidate, whose Constraint is then Unknown (10.1): with
    // another candidate (signature-i, ambiguous whatever its Constraint gives) and alone, where the row behind the cut proves it (-v) or no row
    // does (-i). joined-*: the cut is in the walk of an identity's other member (T is that of U.(E).El.(H).Y), whose closure is filed.
    public static TheoryData<string, string, string> OneCandidateRows()
    {
        var rows = new TheoryData<string, string, string>();
        foreach (var (form, contracts, first, last, body, use, failure) in new[]
        {
            ("member", Shows, "S1", "S2", $"    let x = make<{Below}>()\n", "return x.show()", "AmbiguousBinding_Kd"),
            ("type-member", Makes, "S1", "S2", string.Empty, $"return {Below}.mk()", "AmbiguousBinding_Kd"),
            ("associate", Associates, "S1", "S2", string.Empty, $"let x = make<{Below}.El>()", "AmbiguousBinding_Kd"),
            ("receiver", string.Empty, "Callable<ref, () -> i32>", "Callable<uniq, () -> i64>", $"    var x = make<{Below}>()\n", "return x()", "ReceiverShapeMismatch_Kd"),
            ("property", "contract S1\n    property count: i32 has get\ncontract S2\n    property count: i32 has get\n", "S1", "S2", $"    let x = make<{Below}>()\n", "return x.count", "Unsupported_Kd"),
            ("index", string.Empty, "Indexable<i32>", "Indexable<i64>", $"    let x = make<{Below}>()\n", "let y = x[1]@ref", "AmbiguousBinding_Kd"),
            ("contract", Associates, "S1", "S2", "    return 0\ncontract Z: K1, K2, K3\n", "Self.(H0).X.(A1).Y.El is i32", "AmbiguousBinding_Kd"),
        })
        {
            foreach (var cut in new[] { true, false })
            {
                var tail = $"{body}    {use}\n{(use.StartsWith("let", StringComparison.Ordinal) ? "    return 0\n" : string.Empty)}";
                var (row, limit) = (cut ? form : form + "-small", $"AnalysisLimit_Kd: {use}");
                rows.Add(row + "-i", Three(cut, contracts, first, last, tail), cut ? limit : string.Join(" | ", failure.Split(' ').Select(x => $"{x}: {use}")));
                rows.Add(row + "-v", Three(cut, contracts, first, string.Empty, tail), cut ? limit : string.Empty);
            }
        }

        const string Picks = "internal group One\n    internal func pick<F, R>(f: ref/F, a: ref/R, c: i32 = 0) -> i32\n        F is Callable<ref, () -> Option<R>>\n        return 1\n";
        const string Other = "internal group Two\n    internal func pick<F, R>(f: ref/F, a: ref/R, d: i64 = 0) -> i32\n        return 2\n";
        const string Use = "return pick(x, v@ref)";
        const string Listed = "Callable<ref, () -> i32>";
        const string Behind = "Callable<ref, () -> Option<i64>>";
        const string Declared = "AnalysisLimit_Kd: func f<T, U, V>(x: ref/T) -> i32";
        foreach (var cut in new[] { true, false })
        {
            var small = cut ? string.Empty : "-small";
            var call = $"    let x = make<{Below}>()\n    let v: i64 = 1\n    {Use}\n";
            rows.Add($"signature{small}-i", Three(cut, "alias One\nalias Two\n" + Picks + Other, Listed, Behind, call), cut ? $"AnalysisLimit_Kd: {Use}" : $"AmbiguousBinding_Kd: {Use}");
            rows.Add($"signature-alone{small}-v", Three(cut, "alias One\n" + Picks, Listed, Behind, call), cut ? $"AnalysisLimit_Kd: {Use}" : string.Empty);
            rows.Add($"signature-alone{small}-i", Three(cut, "alias One\n" + Picks, Listed, string.Empty, call), cut ? $"AnalysisLimit_Kd: {Use}" : $"NoApplicableOverload_Kd: {Use}");
            rows.Add($"joined{small}-i", Joined(cut, "    V is S2\n"), cut ? Declared : "AmbiguousBinding_Kd: return x.show()");
            rows.Add($"joined{small}-v", Joined(cut, string.Empty), cut ? Declared : string.Empty);
        }

        return rows;
    }

    // Contradictory evidence for a queried proposition (SPEC 8.3.2, 8.2.3) whose second half lies behind the cut: the proof is Proven by the
    // first half, so the limit is the declaration's whatever a proof answers (RefuseCut). `lost` asks by a candidate that loses (10.4 step 4),
    // `nested` by one in an argument of an overloaded call. One valid twin (-v), whose third chain states nothing more. With both listed (small)
    // the use has the one record: the halves stand two Contracts away, so the declaration obtains neither directly (O-1255 (A)).
    public static TheoryData<string, string, string> CutContradictionRows()
    {
        var rows = new TheoryData<string, string, string>();
        foreach (var cut in new[] { true, false })
        {
            foreach (var (name, clause) in new[] { ("copy", "Copy"), ("payload", "ObjectPayload"), ("contract", "G"), ("callable", "Callable<ref, () -> i32>") })
            {
                Add($"{name}-i", clause, "not " + clause, "return need(x@ref)");
            }

            Add("copy-v", "Copy", string.Empty, "return need(x@ref)");
            Add("lost-i", "Copy", "not Copy", "return pick(x@ref)");
            Add("nested-i", "Copy", "not Copy", "return wrap(pick(x@ref))");

            void Add(string row, string first, string last, string use)
            {
                var asks = $"alias One\nalias Two\ncontract G\nfunc need<Z>(z: ref/Z) -> i32\n    Z is {first}\n    return 0\ninternal group One\n    internal func pick<Z>(z: ref/Z, c: i32 = 0) -> i32\n        Z is {first}\n        return 1\n" +
                    "    internal func wrap(a: i32) -> i32 => a\ninternal group Two\n    internal func pick<Z>(z: ref/Z) -> i32\n        return 2\n    internal func wrap(a: i32, b: i32 = 0) -> i32 => a\n";
                var records = cut ? $"AnalysisLimit_Kd: {use}" : last.Length == 0 ? string.Empty : $"InvalidConstraint_Kd: {use}";
                rows.Add(cut ? row : "small-" + row, Three(cut, asks, first, last, $"    let x = make<{Below}>()\n    {use}\n"), records);
            }
        }

        return rows;
    }

    // SPEC 8.3.2, 8.2.3 (Q-1774): `T.X.Y is C` holds two Contracts below `T is K1`, and its negative two below `T is K2`, so no
    // declaration states both and each use that takes C asks both itself: a use marked ` !` has its record, whichever reader it is.
    // Each -v twin has the positive alone. The rows behind them: a class of two parameters, a condition of a conformance, a premise of an
    // inner function, and one Contract down (declared), where the declaration's own record stands beside the use's; and the valid
    // neighbours, which ask nothing of C (move, ref, case-ref) or ask it of another Type (other-type) or signature (several-v).
    public static TheoryData<string, string, string> AskedContradictionRows()
    {
        const string Call = "Callable<ref, () -> i32>";
        const string Pair = "struct Pair<T>\n    public let v: T\n    public init(v: T) => self.v = v@move\n    Self is Copy when T is Copy\n";
        const string Source = "contract Reader\n    associate Part\n    func read(self: ref/Self) -> Self.Part\ncontract Source\n    associate Input is Reader\n    func open(self: ref/Self) -> Self.Input\n" +
            "contract Counts: Reader\n    Self.Part is Copy\ncontract Owns: Reader\n    Self.Part is not Copy\ncontract Fast: Source\n    Self.Input is Counts\ncontract Safe: Source\n    Self.Input is Owns\n";
        const string Twice = "    let part = s.open().read()\n    return (part, part) !\n";
        var rows = new TheoryData<string, string, string>();
        foreach (var (row, capability, parameters, body) in new[]
        {
            ("let", "Copy", string.Empty, "let p = x !\nlet q = x !\nreturn 0"),
            ("part", "Copy", string.Empty, "let p = (x, 1) !\nreturn 0"),
            ("discard", "Copy", string.Empty, "x !\nreturn 0"),
            ("assign", "Copy", string.Empty, "var y = make<T.X.Y>()\ny = x !\nreturn 0"),
            ("follow", "Copy", string.Empty, "let r = x@ref\nlet p = r@follow !\nreturn 0"),
            ("member", "G", string.Empty, "return x.g() !"),
            ("property", "G", string.Empty, "return x.tag !"),
            ("setter", "G", string.Empty, "var y = x@move\ny.mark = 1 !\nreturn 0"),
            ("item", "G", string.Empty, "let h = T.X.Y.g !\nreturn 0"),
            ("operator", "Addable<i32>", string.Empty, "let p = x@move + 1 !\nreturn 0"),
            ("negation", "Negatable", string.Empty, "let p = -(x@move) !\nreturn 0"),
            ("projection", "G", string.Empty, "let p = make<T.X.Y.(G).Q>() !\nreturn 0"),
            ("signature", "G", "p: ref/T.X.Y.(G).Q", "return 0"),
            ("value", Call, string.Empty, "return x() !"),
            ("through-ref", Call, string.Empty, "let r = x@ref\nreturn r() !"),
            ("object-type", "ObjectPayload", "p: obj/T.X.Y", "return 0"),
        })
        {
            var signature = $"func f<T>({parameters}) -> i32" + (parameters.Length == 0 ? string.Empty : " !");
            var f = $"{signature}\n    T is K1\n    T is K2\n    let x = make<T.X.Y>()\n    {body.Replace("\n", "\n    ", StringComparison.Ordinal)}\n";
            Add(row + "-i", Two(capability, "not " + capability), f, row == "object-type" ? "UnprovenConstraint_Kd" : "InvalidConstraint_Kd");
            Add(row + "-v", Two(capability, "Flag"), f, string.Empty);
        }

        const string Copies = "    let p = x !\n    let q = x !\n    return 0\n";
        const string Calls = "func f<T>(x: ref/T.X.Y) -> i32\n    T is K1\n    T is K2\n    return x() !\n";
        var both = Two("Copy", "not Copy");
        Add("several-i", Two(Call + " and Callable<ref, (i32) -> i32>", "not " + Call), Calls);
        Add("several-v", Two(Call + " and Callable<ref, (i32) -> i32>", "not Callable<ref, (string) -> i32>"), Calls, string.Empty);
        Add("real-i", Source, "func twice<S>(s: ref/S) -> (S.Input.Part, S.Input.Part)\n    S is Fast\n    S is Safe\n" + Twice);
        Add("real-v", Source, "func twice<S>(s: ref/S) -> (S.Input.Part, S.Input.Part)\n    S is Fast\n" + Twice, string.Empty);
        Add("same-type-i", both, "func f<T, U>(x: T.X.Y) -> i32\n    T is K1\n    U is K2\n    T is U\n" + Copies);
        Add("cond-deep-i", both + Pair, "func f<T>(x: Pair<T.X.Y>) -> i32\n    T is K1\n    T is K2\n" + Copies);
        Add("nested-i", both, "struct S<T>\n    T is K1\n    public init() => ()\n    public func g(self: ref/Self, u: T.X.Y) -> i32\n        T is K2\n        let w = u !\n        return 0\n");
        Add("declared-i", "contract H\n    associate Y\ncontract A1: H\n    Self.(H).Y is Copy\ncontract A2: H\n    Self.(H).Y is not Copy\n", "func f<T>(x: T.Y) -> i32 !\n    T is A1\n    T is A2\n" + Copies);
        Add("move-v", both, "func f<T>(x: T.X.Y) -> i32\n    T is K1\n    T is K2\n    let p = x@move\n    return 0\n", string.Empty);
        Add("ref-v", both, "func f<T>(x: ref/T.X.Y) -> i32\n    T is K1\n    T is K2\n" + Copies, string.Empty);
        Add("case-ref-v", string.Empty, "func f<s/T>(x: s/T) -> i32\n    s is ref\n    T is not Copy\n" + Copies, string.Empty);
        Add("other-type-v", both, "func f<T, U>(x: T.X.Y, u: U.X.Y) -> i32\n    T is K1\n    U is K2\n" + Copies, string.Empty);
        return rows;

        static string Two(string first, string second)
            => "contract G\n    associate Q\n    property tag: i32 has get\n    property mark: i32 has get, set\n    func g(self: ref/Self) -> i32\ncontract Flag\ncontract H\n    associate Y\ncontract H0\n    associate X is H\n" +
                $"contract A1: H\n    Self.(H).Y is {first}\ncontract A2: H\n    Self.(H).Y is {second}\ncontract K1: H0\n    Self.(H0).X is A1\ncontract K2: H0\n    Self.(H0).X is A2\nfunc make<Z>() -> Z\n    return make<Z>()\n";

        void Add(string row, string contracts, string uses, string code = "InvalidConstraint_Kd")
        {
            var asked = uses.Split('\n').Where(static x => x.EndsWith(" !", StringComparison.Ordinal)).Select(x => $"{code}: {x[..^2].Trim()}");
            rows.Add(row, contracts + uses.Replace(" !\n", "\n", StringComparison.Ordinal), code.Length == 0 ? string.Empty : string.Join(" | ", asked));
        }
    }

    // Programs for AnEmptiedCacheAnswersAsAKeptOne: every axis of PremiseWorkloads and rows of the tables above, those at a limit among them.
    public static TheoryData<string, string> CacheRows()
    {
        var rows = new TheoryData<string, string>();
        foreach (var (axis, _) in PremiseWorkloads.Axes)
        {
            rows.Add(axis, PremiseWorkloads.Create(axis, 8) + "public func main() => ()\n");
        }

        Add(CycleRows, CyclePrelude, "cy2", "cy2n", "ambcy", "c3d", "r4", "r4n");
        Add(RoundBoundRows, CyclePrelude, "pq2", "xov"); // Two alone: each has 70 levels and takes seconds a pass.
        Add(LinkRowRows, string.Empty, "fan-out-i", "fan-mate-v", "recursive-own-i");
        Add(OneCandidateRows(), string.Empty, "member-i", "member-small-i", "signature-alone-v", "signature-alone-i", "joined-i");
        Add(CutContradictionRows(), string.Empty, "copy-i", "small-copy-i", "copy-v", "small-copy-v", "lost-i", "nested-i");
        return rows;

        void Add(TheoryData<string, string, string> table, string prelude, params string[] names)
        {
            foreach (var name in names)
            {
                rows.Add(name, ContractChain.Expand(prelude + table.Single(x => x.Data.Item1 == name).Data.Item2 + "public func main() => ()\n"));
            }
        }
    }

    [Theory]
    [MemberData(nameof(AskedContradictionRows))]
    public void AUseThatTakesACapabilityAsksForItsNegative(string row, string source, string records)
        => CompilationTestHelper.AssertRecordsAtLines(row, source + "public func main() => ()\n", records);

    [Theory(Timeout = 120000)]
    [MemberData(nameof(LinkRowRows))]
    [MemberData(nameof(OneCandidateRows))]
    [MemberData(nameof(CutContradictionRows))]
    public async Task ALinkPastItsRowsIsItsDeclarationsLimit(string row, string source, string records)
        => await Task.Run(() => CompilationTestHelper.AssertRecordsAtLines(row, source + "public func main() => ()\n", records), TestContext.Current.CancellationToken);

    // SPEC 8.3.3 Finality (DECISIONS Q95): a cache decides no answer. A program's first pass, which finds every cache empty, one that keeps what the
    // first left, and one after an edit that changes nothing, whose revocation empties them, have one verdict and the same records, limits included.
    [Theory]
    [MemberData(nameof(CacheRows))]
    public void AnEmptiedCacheAnswersAsAKeptOne(string row, string program)
    {
        var c = MinimalEmissionTest.Analyze(program);
        var (verdict, records) = (c.Binding.Result.IsComplete, CompilationTestHelper.PublishedErrors(c));
        AssertAgain("kept");
        c.NoteSyntaxEdit(c.Kotonoha.RootKoto);
        AssertAgain("emptied");

        void AssertAgain(string caches)
        {
            c.Bind();
            c.Binding.CheckStartup(OutputKind.Application);
            c.Analyze();
            var found = CompilationTestHelper.PublishedErrors(c);
            Assert.True(verdict == c.Binding.Result.IsComplete && records.SequenceEqual(found), $"{row}, {caches}: {string.Join(", ", records.AsEnumerable())} became {string.Join(", ", found.AsEnumerable())}");
        }
    }

    // PLAN G881 with G881b: a query made after the pass has counted its failures fails no node. MIR's destruction analysis asks Copy
    // of `T.(Pq).Up` (pqcallv, valid), a request that reaches the round bound: it keeps Unknown, as before the bound's rounds, and a
    // re-check finds the pass as it was counted (a version that failed `func f` there left a node failed after the count).
    [Fact]
    public void ARequestAfterThePassFailsNoNode()
    {
        var c = MinimalEmissionTest.Analyze(ContractChain.Expand(CyclePrelude + Pq + "func f<T>(x: T.(Pq).Up)\n    T is Pq\n    consume(x@move)\npublic func main() => ()\n"));
        Assert.True(CompilationTestHelper.PublishedErrors(c).Length == 0, MinimalEmissionTest.Describe(c));
        Assert.True(c.Binding.IdentityRounds >= Binding.PremiseClosureLimit, $"{c.Binding.IdentityRounds} rounds");
        Assert.True(c.Binding.CheckBound().IsComplete, MinimalEmissionTest.Describe(c));
    }

    // PLAN G881 with G881b (the owner's O-335 (a); RP8's warm bytes): a refused request's Refusal is its node's, kept across passes,
    // so a warm rebind whose losing candidate's request reaches the round bound again allocates nothing (xovm; a new Refusal each
    // pass was 40 bytes). IdentityRounds only grows, so the measured Binds' own rounds are its growth across the measurement: each
    // of its operations (warm-up and measured) makes the refused request again, the bound's rounds each time.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void AWarmRebindPastTheRoundBoundAllocatesNothing()
    {
        var c = CompilationTestHelper.ParseSuccess(
            ContractChain.Expand("alias One\nalias Two\ncontract Inner\n" + Pq + "internal group One\n    internal func pick<X>(x: ref/X) -> () => ()\ninternal group Two\n    internal func pick<X>(x: ref/X, tag: i32 = 0) -> ()\n        X is Inner\n        return\n" +
            "func f<T>(x: ref/T.(Pq).Up)\n    T is Pq\n    pick(x)\npublic func main() => ()\n"));
        Assert.True(c.Bind().IsComplete);
        var before = c.Binding.IdentityRounds;
        Assert.Equal(0, AllocationMeasurement.Measure(() => c.Binding.Bind(BindingMode.Final)));
        var grown = c.Binding.IdentityRounds - before;
        const int Operations = AllocationMeasurement.WarmupOperations + AllocationMeasurement.MeasuredOperations;
        Assert.True(grown >= Binding.PremiseClosureLimit * Operations, $"{grown} rounds in the measured Binds");
    }

    // Contracts F0 to Fn, each stating both references of the next of its own argument, so `T is F0<T, i32>` supplies 2^(n + 1) - 1 premises
    // of T: LinkRowLimit - 1 at `more` -1, past the limit from 0. The last one states `A is last`. No Contract refers to itself.
    internal static string Fan(int more, string last = "")
        => "contract G\n" + Chain("F", int.Log2(Binding.LinkRowLimit) + more) + (last.Length == 0 ? string.Empty : $"    A is {last}\n");

    private static string Chain(string name, int levels)
        => string.Concat(Enumerable.Range(0, levels).Select(i => $"contract {name}{i}<A, B>\n    A is {name}{i + 1}<Self, Option<B>>\n    A is {name}{i + 1}<Self, (B, i32)>\n")) + $"contract {name}{levels}<A, B>\n";

    // f<T> with `body`, whose Type `T.(H0).X.(A1).Y` (Below) stands in the body alone and has the premises of three chains: the first states
    // `first` of it, the last `last`. With `cut` each chain is within the limit and their sum past it, so `last` lies behind the cut.
    private static string Three(bool cut, string contracts, string first, string last, string body)
        => contracts + "contract H\n    associate Y\ncontract H0\n    associate X is H\n" +
            string.Concat(new[] { first, string.Empty, last }.Select((clause, c) => Chain($"C{c}L", cut ? int.Log2(Binding.LinkRowLimit) - 2 : 2) +
                $"contract A{c + 1}: H\n    Self.(H).Y is C{c}L0<Self.(H).Y, i32>\n" + (clause.Length == 0 ? string.Empty : $"    Self.(H).Y is {clause}\n") +
                $"contract K{c + 1}: H0\n    Self.(H0).X is A{c + 1}\n")) +
            "func make<Z>() -> Z\n    return make<Z>()\nfunc f<T>() -> i32\n    T is K1\n    T is K2\n    T is K3\n" + body;

    // f<T, U, V> with `T is S1` and `last`, whose T and V are one class through the third chain of U's associate alone (Three's chains).
    private static string Joined(bool cut, string last)
        => Shows + "contract H\n    associate Y\ncontract E\n    associate El is H\ncontract D1<A, W>\n    A is H\n    A.(H).Y is Option<W>\ncontract D0<A, W>\n    A is D1<A, W>\n" +
            string.Concat(Enumerable.Range(0, 3).Select(c => Chain($"C{c}L", cut ? int.Log2(Binding.LinkRowLimit) - 2 : 2) +
                $"contract K{c + 1}{(c == 2 ? "<W>" : string.Empty)}: E\n    Self.(E).El is C{c}L0<Self.(E).El, i32>\n" + (c == 2 ? "    Self.(E).El is D0<Self.(E).El, W>\n" : string.Empty))) +
            $"func f<T, U, V>(x: ref/T) -> i32\n    T is S1\n{last}    U is K1\n    U is K2\n    U is K3<V>\n    U.(E).El.(H).Y is Option<T>\n    return x.show()\n";

    // f over the first parameter's F0 premise and `premises`, asking `X is G` of `first`, then of `second`.
    private static string FanOf(string parameters, string? first, string? second = null, string premises = "")
    {
        var fanned = parameters.Split(',')[0];
        return $"func f<{parameters}>() -> i32\n    {fanned} is F0<{fanned}, i32>\n" + (premises.Length == 0 ? string.Empty : $"    {premises}\n") +
            (first is null ? string.Empty : $"    let p = needG<{first}>()\n") + (second is null ? string.Empty : $"    let q = needG<{second}>()\n") + "    return 0\n";
    }

    // `what` two Contracts below its premise `A is Two<A>`, of its argument.
    private static string TwoBelow(string what) => $"contract Two<A>\n    A is Three<A>\ncontract Three<A>\n    A is {what}\n";

    // The growth between two links: K2 and K3 supply each other, K3 by `clause`, at H's associate, which K0 makes Self two steps on.
    private static string Swing(string parameters, string clause, string arguments)
        => $"contract G\ncontract H\n    associate N\ncontract K0: H\n    Self.(H).N is H\n    Self.(H).N.(H).N is Self\ncontract K2<{parameters}>: H\n    Self.(H).N is K3<B, A{parameters[4..]}>\n" +
            $"contract K3<{parameters}>: H\n    Self.(H).N is H\n    {clause}\n" + NeedG + $"func f<U, E>() -> i32\n    U is K2<{arguments}>\n    U is K0\n    return needG<U>()\n";

    // Three Contracts that each grow of their own argument and state the next one, before (`near`) or after the growing clause.
    private static string Flip(bool near)
    {
        string Of(int i)
        {
            var (next, grow) = (i == 2 ? string.Empty : $"    A is D{i + 1}<Self, B>\n", $"    A is D{i}<Self, Option<B>>\n");
            return $"contract D{i}<A, B>\n" + (near ? next + grow : grow + next);
        }

        return "contract G\n" + Of(0) + Of(1) + Of(2) + NeedG + "func f<T>() -> i32\n    T is D0<T, i32>\n    return needG<T>()\n";
    }

    // The rows' programs: Pq's chains (n links of `.(Pq).Next`); Pq of stride 2 with the premise at 68 links (spm) or of stride 1 at
    // 34 links (Pq1), `f`'s x at `T.Next^x.Up`, more parameters, its premise, its body and declarations before it (Mark: bd's
    // `mark`); mate (Q's two clauses, the premise `supplied is Inner`).
    private static string Next(int n) => string.Concat(Enumerable.Repeat(".(Pq).Next", n));

    private static string Spm(int x, string parameters, string body) => PqProgram(2, string.Empty, x, parameters, Up(68, "Inner"), body);

    private static string Pq1(int x, string parameters, string body) => PqProgram(1, string.Empty, x, parameters, Up(34, "Inner"), body);

    // Pq of stride 1, the declarations before `f<T>`, f's signature after `(` and the rest of f after `T is Pq`.
    private static string Called(string declarations, string signature, string rest)
        => PqStride1 + declarations + $"func f<T>({signature}\n    T is Pq\n" + rest + "public func main() => ()\n";

    private static string PqProgram(int stride, string declarations, int x, string parameters, string premise, string body)
        => "contract Inner\ncontract Pq[70]\n    associate Next is Pq\n    associate Up\n    Self.(Pq).Up is Self" + Next(stride) + ".(Pq).Up\n" +
            "func need<X>(x: ref/X)\n    X is Inner\n    return\n" + declarations + "func f<T>(x: ref/T" + Next(x) + ".(Pq).Up" + parameters + ")\n" +
            "    T is Pq\n" + premise + body + "public func main() => ()\n";

    // f's premise `T.Next^links.Up is contract`.
    private static string Up(int links, string contract) => "    T" + Next(links) + ".(Pq).Up is " + contract + "\n";

    // Stride 2's dg and dm forms without another Contract declaring the member: `x.get()` through Inner, `x.make()` through Mkr.
    private static string Dg(string premise)
        => "contract Inner\n    associate F\n    Self.(Inner).F is Callable<(raw/u8) -> Self>\n    func get(self: ref/Self) -> ref/Self.(Inner).F\n" + Pq +
            "func f<T>(x: ref/T.(Pq).Up)\n    T is Pq\n" + premise + "    let g = x.get()\n    return\npublic func main() => ()\n";

    private static string Dm(string premise)
        => Pq + "contract Mkr\n    func make(self: ref/Self) -> Self\nfunc f<T>(x: ref/T.(Pq).Up) -> T.(Pq).Up\n    T is Pq\n" + premise +
            "    return x.make()\npublic func main() => ()\n";

    // Dg's form with Inner's F read off x's Type as a Type argument, `mark<T.(Pq).Up.F>()`, instead of a member call.
    private static string Fa(string premise)
        => "contract Inner\n    associate F\n    Self.(Inner).F is Callable<(raw/u8) -> Self>\n    func get(self: ref/Self) -> ref/Self.(Inner).F\n" + Pq +
            Mark + "func f<T>(x: ref/T.(Pq).Up)\n    T is Pq\n" + premise + "    mark<T.(Pq).Up.F>()\n    return\npublic func main() => ()\n";

    private static string Mate(string supplied)
        => "contract Inner\ncontract Q[9]\n    associate A is Q\n    associate B is Q\n    associate C is Q\n    associate Up\n" +
            "    Self.(Q).C.(Q).Up is Self.(Q).B.(Q).Up\n    Self.(Q).Up is Self.(Q).A\nfunc need<X>(x: ref/X)\n    X is Inner\n    return\n" +
            $"func f<T>(x: ref/T.(Q).C.(Q).Up)\n    T is Q\n    {supplied} is Inner\n    need(x)\npublic func main() => ()\n";
}
