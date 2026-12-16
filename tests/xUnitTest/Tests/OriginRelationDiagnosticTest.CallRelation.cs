// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// G216 (a) Part 1's U1.6g3 rows (DECISIONS BU-74): a call argument's relation to its call is the call's published fact (Taken), and a
// function name at a join source that needs no S is its Function Item (P2). The programs are BU's and R4's probes, copied as written.
public partial class OriginRelationDiagnosticTest
{
    private const string Idg = "func idg<T>(v: T) -> T => v@move\n";

    private const string Thrice = "func thrice(v: i64) -> i64 => v\n";

    // U1.6g3b (the owner's (i), 2026-10-31; SPEC 10.5.1, 14.9.2): typed parts with no common Type at a call argument wait for the call
    // until it has selected and taken the argument (CallRelation.Taken). A part a nested join's step 3 bound (the join's binding, no call
    // involved) is not taken, so the conflict still waits: the call completes it where one candidate applies (g236, g161, g090m, g038ms;
    // and g038, g038m, g038mf, g038mt, g090, which P2 alone failed), with two each source is checked at each candidate's Type (K's
    // 10.5.1, ArgFlow ruling 121), so at `(bool) -> bool` none fits and the first is selected (g254 and its twin without the inner join,
    // g254n: class-3 fixes of rows that held no candidate best), and at a generic callee the waiting callable `idg` binds T, so idg, which needs S and has none, is the one
    // record (g020, g020n; 10.5.3), the call's where no waiting callable is left (g020g, g040fix, and g040, whose closure waits
    // for the call too: DECISIONS R7-M212). Their twins without the bound part are valid (g038mg, g038msv, g038ms0, g090mv, g038mv). PLAN G924 AF-2 (SPEC 4.3.1
    // Places, 14.9.2 step 2, 10.8; F's rulings 77-78): at a generic slot the typed parts of a place meet without adaptation while the
    // candidate is tried, so a Function Type beside a Function Item makes `identity` inapplicable, whatever the expected result would
    // fill (g038, g038v1, g038v2: accepted before G924); a whole with a place of literals only binds nothing, the expected result
    // fills the slot and each part is fitted to it (p5, p4: an erasure; w8, w12: a value read; w15: through a call argument; e6: a
    // Case construction's payload), and a part that does not fit it leaves no applicable candidate (w13, w14).
    [Theory]
    [InlineData("U1.6g3b", "g236", Twice + Idg + "func g<T>(x: T) -> i32 => 0\nfunc k(c1: bool, gv2: (i64) -> i64, c3: bool, c4: bool) -> i32\n    return g<(i64) -> i64>(if c4 => (if c3 => (if c1 => idg else => func [] (v: i64) -> i64 => v) else => gv2@move) else => twice)\n", "")]
    [InlineData("U1.6g3b", "g161", Stop + Twice + Idg + "func f(x: (i64) -> i64) -> i32 => 0\nfunc k(gv1: (i64) -> i64, c2: bool, c3: bool, gv4: (i64) -> i64, c5: bool, c6: bool, c7: bool, c8: bool) -> i32\n    return f((if c7 => func [] (v) => v else if c8 => (if c5 => twice else if c6 => gv4@move else => (if c2 => idg else if c3 => stop() else => gv1@move)) else => func [] (v: i64) -> i64 => v))\n", "")]
    [InlineData("U1.6g3b", "g090m", Twice + Idg + "func g<T>(x: (T, i32)) -> i32 => 0\nfunc k(c5: bool, gv4: (i64) -> i64, c7: bool) -> i32\n    return g<(i64) -> i64>((if c7 => twice else => (if c5 => gv4@move else => idg), 3))\n", "")]
    [InlineData("U1.6g3b", "g038ms", IdentityT + Twice + Idg + "func f(x: (i64) -> i64) -> i32 => 0\nfunc k(gv1: (i64) -> i64, c2: bool, c4: bool) -> i32\n    return f(if c4 => (if c2 => idg else => gv1@move) else => twice)\n", "")]
    [InlineData("U1.6g3b", "g038", IdentityT + Twice + Idg + "func k(gv1: (i64) -> i64, c2: bool, c3: bool, c4: bool, c5: bool) -> i32\n    let v: ((i64) -> i64, i32) = identity(if c4 => ((if c2 => idg else if c3 => idg else => gv1@move), 3) else if c5 => (twice, 4) else => (twice, 5))\n    return 0\n", "NoApplicableOverload_Kd identity(if c4 => ((if c2 => idg else if c3 => idg else => gv1@move), 3) else if c5 => (twice, 4) else => (twice, 5))")]
    [InlineData("U1.6g3b", "g038m", IdentityT + Twice + Idg + "func f(x: ((i64) -> i64, i32)) -> i32 => 0\nfunc k(gv1: (i64) -> i64, c2: bool, c4: bool) -> i32\n    return f(if c4 => ((if c2 => idg else => gv1@move), 3) else => (twice, 5))\n", "")]
    [InlineData("U1.6g3b", "g038mf", IdentityT + Twice + Idg + "func f(x: ((i64) -> i64, i32)) -> i32 => 0\nfunc k(gv1: (i64) -> i64, c2: bool, c4: bool) -> i32\n    return f(if c4 => ((if c2 => func [] (v) => v else => gv1@move), 3) else => (twice, 5))\n", "")]
    [InlineData("U1.6g3b", "g038mt", IdentityT + Twice + Idg + "func f(x: ((i64) -> i64, i32)) -> i32 => 0\nfunc k(gv1: (i64) -> i64, c2: bool, c4: bool) -> i32\n    return f(if c4 => ((if c2 => func [] (v: i64) -> i64 => v else => gv1@move), 3) else => (twice, 5))\n", "")]
    [InlineData("U1.6g3b", "g090", Twice + Idg + "func g<T>(x: (T, i32)) -> i32 => 0\nfunc k(gv1: (i64) -> i64, c2: bool, c3: bool, gv4: (i64) -> i64, c5: bool, c6: bool, c7: bool, c8: bool) -> i32\n    return g<(i64) -> i64>((if c7 => twice else if c8 => (if c5 => gv4@move else if c6 => idg else => (if c2 => func [] (v: i64) -> i64 => v else if c3 => gv1@move else => idg)) else => idg, 3))\n", "")]
    [InlineData("U1.6g3b", "g254", Twice + "func f(x: (i64) -> i64) -> i32 => 0\nfunc f(x: (bool) -> bool) -> i32 => 1\nfunc k(gv1: (i64) -> i64, c2: bool, gv3: (i64) -> i64, c4: bool, c5: bool) -> i32\n    return f(label l1: do\n        if c5 => exit to l1 twice\n        exit to l1 (if c4 => gv3@move else => (if c2 => func [] (v: i64) -> i64 => v else => gv1@move))\n    )\n", "")]
    [InlineData("U1.6g3b", "g020", Stop + Twice + Idg + "func g<T>(x: T) -> i32 => 0\nfunc k(gv1: (i64) -> i64, c2: bool, c3: bool, c4: bool, c5: bool) -> i32\n    return g((if c4 => (if c2 => func [] (v) => v else if c3 => stop() else => gv1@move) else if c5 => twice else => idg))\n", "NoApplicableOverload_Kd g((if c4 => (if c2 => func [] (v) => v else if c3 => stop() else => gv1@move) else if c5 => twice else => idg))")]
    [InlineData("U1.6g3b", "g038mg", IdentityT + Twice + Idg + "func f(x: ((i64) -> i64, i32)) -> i32 => 0\nfunc k(gv1: (i64) -> i64, c2: bool, c4: bool) -> i32\n    return f(if c4 => ((if c2 => idg else => gv1@move), 3) else => (gv1@move, 5))\n", "")]
    [InlineData("U1.6g3b", "g038msv", IdentityT + Twice + Idg + "func f(x: (i64) -> i64) -> i32 => 0\nfunc k(gv1: (i64) -> i64, c2: bool, c4: bool) -> i32\n    return f(if c4 => (if c2 => gv1@move else => gv1@move) else => twice)\n", "")]
    [InlineData("U1.6g3b", "g038ms0", IdentityT + Twice + Idg + "func f(x: (i64) -> i64) -> i32 => 0\nfunc k(gv1: (i64) -> i64, c2: bool, c4: bool) -> i32\n    return f(if c4 => gv1@move else => twice)\n", "")]
    [InlineData("U1.6g3b", "g090mv", Twice + Idg + "func g<T>(x: (T, i32)) -> i32 => 0\nfunc k(c5: bool, gv4: (i64) -> i64, c7: bool) -> i32\n    return g<(i64) -> i64>((if c7 => twice else => (if c5 => gv4@move else => gv4@move), 3))\n", "")]
    [InlineData("U1.6g3b", "g038v1", IdentityT + Twice + Idg + "func k(gv1: (i64) -> i64, c2: bool, c3: bool, c4: bool, c5: bool) -> i32\n    let v: ((i64) -> i64, i32) = identity(if c4 => (gv1@move, 3) else if c5 => (twice, 4) else => (twice, 5))\n    return 0\n", "NoApplicableOverload_Kd identity(if c4 => (gv1@move, 3) else if c5 => (twice, 4) else => (twice, 5))")]
    [InlineData("U1.6g3b", "g038v2", IdentityT + Twice + Idg + "func k(gv1: (i64) -> i64, c2: bool, c3: bool, c4: bool, c5: bool) -> i32\n    let v: ((i64) -> i64, i32) = identity(if c4 => ((if c2 => gv1@move else => gv1@move), 3) else if c5 => (twice, 4) else => (twice, 5))\n    return 0\n", "NoApplicableOverload_Kd identity(if c4 => ((if c2 => gv1@move else => gv1@move), 3) else if c5 => (twice, 4) else => (twice, 5))")]
    [InlineData("G924 AF-2", "p5", IdentityT + Twice + "func k() -> i32\n    let v: ((i64) -> i64, i32) = identity((twice, 4))\n    return 0\n", "")]
    [InlineData("G924 AF-2", "p4", IdentityT + Twice + "func k(c: bool) -> i32\n    let v: ((i64) -> i64, i32) = identity(if c => (twice, 4) else => (twice, 5))\n    return 0\n", "")]
    [InlineData("G924 AF-2", "w8", IdentityT + "func k(ri: ref/i64) -> i32\n    let v: (i64, i32) = identity((ri, 3))\n    return 0\n", "")]
    [InlineData("G924 AF-2", "w12", IdentityT + "func k(ri: ref/i64, c: bool) -> i32\n    let v: (i64, i32) = identity(if c => (ri, 3) else => (ri, 4))\n    return 0\n", "")]
    [InlineData("G924 AF-2", "w13", IdentityT + "func k(n: i32) -> i32\n    let v: (i64, i32) = identity((n, 3))\n    return 0\n", "NoApplicableOverload_Kd identity((n, 3))")]
    [InlineData("G924 AF-2", "w14", IdentityT + "func k(b: bool) -> i32\n    let v: ((i64) -> i64, i32) = identity((b, 4))\n    return 0\n", "NoApplicableOverload_Kd identity((b, 4))")]
    [InlineData("G924 AF-2", "w15", IdentityT + "func kt(x: (i64, i32)) -> i32 => 0\nfunc k(ri: ref/i64) -> i32\n    return kt(identity((ri, 3)))\n", "")]
    [InlineData("G924 AF-2", "e6", Twice + "func k() -> i32\n    let o: Option<((i64) -> i64, i32)> = Option.Some((twice, 4))\n    return 0\n", "")]
    [InlineData("U1.6g3b", "g038mv", IdentityT + Twice + Idg + "func f(x: ((i64) -> i64, i32)) -> i32 => 0\nfunc k(gv1: (i64) -> i64, c2: bool, c4: bool) -> i32\n    return f(if c4 => ((if c2 => gv1@move else => gv1@move), 3) else => (twice, 5))\n", "")]
    [InlineData("U1.6g3b", "g020g", Stop + Twice + Idg + "func g<T>(x: T) -> i32 => 0\nfunc k(gv1: (i64) -> i64, c2: bool, c3: bool, c4: bool, c5: bool) -> i32\n    return g((if c4 => (if c2 => func [] (v) => v else if c3 => stop() else => gv1@move) else if c5 => twice else => gv1@move))\n", "NoApplicableOverload_Kd g((if c4 => (if c2 => func [] (v) => v else if c3 => stop() else => gv1@move) else if c5 => twice else => gv1@move))")]
    [InlineData("U1.6g3b", "g020n", Stop + Twice + Idg + "func g<T>(x: T) -> i32 => 0\nfunc k(gv1: (i64) -> i64, c2: bool, c3: bool, c4: bool, c5: bool) -> i32\n    return g((if c4 => gv1@move else if c5 => twice else => idg))\n", "NoApplicableOverload_Kd g((if c4 => gv1@move else if c5 => twice else => idg))")]
    [InlineData("U1.6g3b", "g254n", Twice + "func f(x: (i64) -> i64) -> i32 => 0\nfunc f(x: (bool) -> bool) -> i32 => 1\nfunc k(gv1: (i64) -> i64, c2: bool, gv3: (i64) -> i64, c4: bool, c5: bool) -> i32\n    return f(if c5 => twice else => (if c4 => gv3@move else => gv1@move))\n", "")]
    [InlineData("U1.6g3b", "g040", Twice + "func g<T>(x: T) -> i32 => 0\nfunc k(c1: bool, c2: bool, gv3: (i64) -> i64, c4: bool) -> i32\n    return g((if c4 => (if c2 => func [] (v) => v else => (if c1 => twice else => twice)) else => gv3@move))\n", "NoApplicableOverload_Kd g((if c4 => (if c2 => func [] (v) => v else => (if c1 => twice else => twice)) else => gv3@move))")]
    [InlineData("U1.6g3b", "g040fix", Twice + "func g<T>(x: T) -> i32 => 0\nfunc k(c1: bool, c2: bool, gv3: (i64) -> i64, c4: bool) -> i32\n    return g((if c4 => (if c2 => twice else => (if c1 => twice else => twice)) else => gv3@move))\n", "NoApplicableOverload_Kd g((if c4 => (if c2 => twice else => (if c1 => twice else => twice)) else => gv3@move))")]
    public void AConflictWaitsUntilItsCallTakesTheArgument(string unit, string form, string body, string records)
        => AssertRecords($"{form} [{unit}]", body, records, null);

    // P2 (SPEC 10.5.3, 14.9.2 steps 1 and 3, 10.5.1, 7.7.4; DECISIONS R7-M212, PLAN G957): a function name at a join source that needs no
    // S is its Function Item, a typed part; at a call argument the join's Target Result Type is still the parameter Type under each
    // candidate (step 1), never its typed parts' step-2 Type, so a part beside it that awaits its call is checked there and the Item is
    // erased: an anonymous function (fs1, fs2, fs3, fs9, g180, c6, v1f) or `idg`, which needs S and takes it there (fs6, fs7, v1, v1n), at
    // a named call, overloaded or not, at a value call `h` (the fs rows at h, g036, g064, g203), nested, in a labelled `do` and in a Tuple
    // element, and where the expected result fills the slot (g189). BU's landing B2 row: twice's Item at a child position is erased only
    // at `(i64) -> i64` (7.7.4), so that candidate is selected (fs_joinChildTuple_refNoS_refNoS_fov).
    [Theory]
    [InlineData("R7-P8c", "fs1", Twice + Idg + "func f(x: (i64) -> i64) -> i32 => 0\nfunc f(x: (bool) -> bool) -> i32 => 1\nfunc k(c: bool) -> i32\n    return f(if c => func [] (v: i64) -> i64 => v else => twice)\n", "")]
    [InlineData("R7-P8c", "fs2", Twice + Idg + "func f(x: (i64) -> i64) -> i32 => 0\nfunc f(x: (bool) -> bool) -> i32 => 1\nfunc k(c: bool) -> i32\n    return f(if c => func [] (v) => v else => twice)\n", "")]
    [InlineData("R7-P8c", "fs3", Twice + Idg + "func f(x: (i64) -> i64) -> i32 => 0\nfunc k(c: bool) -> i32\n    return f(if c => func [] (v) => v else => twice)\n", "")]
    [InlineData("R7-P8c", "fs6", Twice + Idg + "func f(x: (i64) -> i64) -> i32 => 0\nfunc f(x: (bool) -> bool) -> i32 => 1\nfunc k(c: bool) -> i32\n    return f(if c => twice else => idg)\n", "")]
    [InlineData("R7-P8c", "fs7", Twice + Idg + "func f(x: (i64) -> i64) -> i32 => 0\nfunc k(c: bool) -> i32\n    return f(if c => twice else => idg)\n", "")]
    [InlineData("R7-P8c", "fs9", Twice + Idg + "func f(x: (i64) -> i64) -> i32 => 0\nfunc f(x: (bool) -> bool) -> i32 => 1\nfunc k(c: bool) -> i32\n    return f((if c => func [] (v: i64) -> i64 => v else => twice))\n", "")]
    [InlineData("R7-P8c", "g180", Twice + "func f(x: (i64) -> i64) -> i32 => 0\nfunc f(x: (bool) -> bool) -> i32 => 1\nfunc k(m1: u8) -> i32\n    return f(match m1\n        0 => func [] (v) => v\n        _ => twice\n    )\n", "")]
    [InlineData("R7-P8c", "c6", Twice + "func f(x: ((i64) -> i64, i32)) -> i32 => 0\nfunc k(c: bool, gv: (i64) -> i64) -> i32\n    return f(if c => (twice, 3) else => (func [] (v) => v, 4))\n", "")]
    [InlineData("R7-P8c", "v1", Twice + Idg + "func fh(x: (i64) -> i64) -> i32 => 0\nfunc k(c: bool, d: bool) -> i32\n    let h = fh\n    return h(if c => (if d => twice else => twice) else => idg)\n", "")]
    [InlineData("R7-P8c", "v1n", Twice + Idg + "func fh(x: (i64) -> i64) -> i32 => 0\nfunc k(c: bool, d: bool) -> i32\n    return fh(if c => (if d => twice else => twice) else => idg)\n", "")]
    [InlineData("R7-P8c", "v1f", Twice + "func fh(x: (i64) -> i64) -> i32 => 0\nfunc k(c: bool, d: bool) -> i32\n    let h = fh\n    return h(if c => (if d => twice else => twice) else => func [] (v: i64) -> i64 => v)\n", "")]
    [InlineData("R7-P8c", "g036", Twice + Idg + "func fh(x: (i64) -> i64) -> i32 => 0\nfunc k(c1: bool, c2: bool, c3: bool, c4: bool, c5: bool, c6: bool) -> i32\n    let h = fh\n    return h(label lp: if c5 => twice else if c6 => func [] (v: i64) -> i64 => v else => (if c3 => (if c1 => twice else if c2 => twice else => twice) else if c4 => idg else => func [] (v: i64) -> i64 => v))\n", "")]
    [InlineData("R7-P8c", "g064", Twice + Idg + "func fh(x: (i64) -> i64) -> i32 => 0\nfunc k(c1: bool, c2: bool, c3: bool, c4: bool) -> i32\n    let h = fh\n    return h(label l1: do\n        if c3 => exit to l1 (if c1 => idg else if c2 => idg else => twice)\n        if c4 => exit to l1 func [] (v: i64) -> i64 => v\n        exit to l1 twice\n    )\n", "")]
    [InlineData("R7-P8c", "g189", IdentityT + Twice + "func k(c1: bool, c2: bool) -> i32\n    let v: ((i64) -> i64, i32) = identity(if c1 => (func [] (v: i64) -> i64 => v, 3) else if c2 => (twice, 4) else => (func [] (v) => v, 5))\n    return 0\n", "")]
    [InlineData("R7-P8c", "g203", Twice + Idg + "func fh(x: (i64) -> i64) -> i32 => 0\nfunc k(c1: bool, c2: bool, c3: bool, c4: bool, gv5: (i64) -> i64, c6: bool, c7: bool) -> i32\n    let h = fh\n    return h(label lp: if c6 => func [] (v: i64) -> i64 => v else if c7 => gv5@move else => (if c3 => (if c1 => idg else if c2 => twice else => twice) else if c4 => func [] (v) => v else => idg))\n", "")]
    [InlineData("R7-P8c", "fs_root_refNoS_anonHeader_h", Twice + Thrice + Idg + "func fh(x: (i64) -> i64) -> i32 => 0\nfunc k(c: bool) -> i32\n    let h = fh\n    return h(if c => twice else => func [] (v: i64) -> i64 => v)\n", "")]
    [InlineData("R7-P8c", "fs_root_refNoS_anonOmitted_h", Twice + Thrice + Idg + "func fh(x: (i64) -> i64) -> i32 => 0\nfunc k(c: bool) -> i32\n    let h = fh\n    return h(if c => twice else => func [] (v) => v)\n", "")]
    [InlineData("R7-P8c", "fs_root_refNoS_refS_h", Twice + Thrice + Idg + "func fh(x: (i64) -> i64) -> i32 => 0\nfunc k(c: bool) -> i32\n    let h = fh\n    return h(if c => twice else => idg)\n", "")]
    [InlineData("R7-P8c", "fs_root_refNoS2_anonHeader_h", Twice + Thrice + Idg + "func fh(x: (i64) -> i64) -> i32 => 0\nfunc k(c: bool) -> i32\n    let h = fh\n    return h(if c => thrice else => func [] (v: i64) -> i64 => v)\n", "")]
    [InlineData("R7-P8c", "fs_root_refNoS2_anonOmitted_h", Twice + Thrice + Idg + "func fh(x: (i64) -> i64) -> i32 => 0\nfunc k(c: bool) -> i32\n    let h = fh\n    return h(if c => thrice else => func [] (v) => v)\n", "")]
    [InlineData("R7-P8c", "fs_root_refNoS2_refS_h", Twice + Thrice + Idg + "func fh(x: (i64) -> i64) -> i32 => 0\nfunc k(c: bool) -> i32\n    let h = fh\n    return h(if c => thrice else => idg)\n", "")]
    [InlineData("R7-P8c", "fs_tupleElem_refNoS_anonHeader_h", Twice + Thrice + Idg + "func fh(x: ((i64) -> i64, i32)) -> i32 => 0\nfunc k(c: bool) -> i32\n    let h = fh\n    return h((if c => twice else => func [] (v: i64) -> i64 => v, 3))\n", "")]
    [InlineData("R7-P8c", "fs_tupleElem_refNoS_anonOmitted_h", Twice + Thrice + Idg + "func fh(x: ((i64) -> i64, i32)) -> i32 => 0\nfunc k(c: bool) -> i32\n    let h = fh\n    return h((if c => twice else => func [] (v) => v, 3))\n", "")]
    [InlineData("R7-P8c", "fs_tupleElem_refNoS_refS_h", Twice + Thrice + Idg + "func fh(x: ((i64) -> i64, i32)) -> i32 => 0\nfunc k(c: bool) -> i32\n    let h = fh\n    return h((if c => twice else => idg, 3))\n", "")]
    [InlineData("R7-P8c", "fs_tupleElem_refNoS2_anonHeader_h", Twice + Thrice + Idg + "func fh(x: ((i64) -> i64, i32)) -> i32 => 0\nfunc k(c: bool) -> i32\n    let h = fh\n    return h((if c => thrice else => func [] (v: i64) -> i64 => v, 3))\n", "")]
    [InlineData("R7-P8c", "fs_tupleElem_refNoS2_anonOmitted_h", Twice + Thrice + Idg + "func fh(x: ((i64) -> i64, i32)) -> i32 => 0\nfunc k(c: bool) -> i32\n    let h = fh\n    return h((if c => thrice else => func [] (v) => v, 3))\n", "")]
    [InlineData("R7-P8c", "fs_tupleElem_refNoS2_refS_h", Twice + Thrice + Idg + "func fh(x: ((i64) -> i64, i32)) -> i32 => 0\nfunc k(c: bool) -> i32\n    let h = fh\n    return h((if c => thrice else => idg, 3))\n", "")]
    [InlineData("R7-P8c", "fs_joinChildTuple_refNoS_anonHeader_h", Twice + Thrice + Idg + "func fh(x: ((i64) -> i64, i32)) -> i32 => 0\nfunc k(c: bool) -> i32\n    let h = fh\n    return h(if c => (twice, 3) else => (func [] (v: i64) -> i64 => v, 4))\n", "")]
    [InlineData("R7-P8c", "fs_joinChildTuple_refNoS_anonOmitted_h", Twice + Thrice + Idg + "func fh(x: ((i64) -> i64, i32)) -> i32 => 0\nfunc k(c: bool) -> i32\n    let h = fh\n    return h(if c => (twice, 3) else => (func [] (v) => v, 4))\n", "")]
    [InlineData("R7-P8c", "fs_joinChildTuple_refNoS_refS_h", Twice + Thrice + Idg + "func fh(x: ((i64) -> i64, i32)) -> i32 => 0\nfunc k(c: bool) -> i32\n    let h = fh\n    return h(if c => (twice, 3) else => (idg, 4))\n", "")]
    [InlineData("R7-P8c", "fs_joinChildTuple_refNoS2_anonHeader_h", Twice + Thrice + Idg + "func fh(x: ((i64) -> i64, i32)) -> i32 => 0\nfunc k(c: bool) -> i32\n    let h = fh\n    return h(if c => (thrice, 3) else => (func [] (v: i64) -> i64 => v, 4))\n", "")]
    [InlineData("R7-P8c", "fs_joinChildTuple_refNoS2_anonOmitted_h", Twice + Thrice + Idg + "func fh(x: ((i64) -> i64, i32)) -> i32 => 0\nfunc k(c: bool) -> i32\n    let h = fh\n    return h(if c => (thrice, 3) else => (func [] (v) => v, 4))\n", "")]
    [InlineData("R7-P8c", "fs_joinChildTuple_refNoS2_refS_h", Twice + Thrice + Idg + "func fh(x: ((i64) -> i64, i32)) -> i32 => 0\nfunc k(c: bool) -> i32\n    let h = fh\n    return h(if c => (thrice, 3) else => (idg, 4))\n", "")]
    [InlineData("U1.6g3b", "fs_joinChildTuple_refNoS_refNoS_fov", Twice + Thrice + Idg + "func f(x: ((i64) -> i64, i32)) -> i32 => 0\nfunc f(x: ((bool) -> bool, i32)) -> i32 => 1\n" + KHead + "    return f(if c => (twice, 3) else => (twice, 4))\n", "")]
    public void ANoSFunctionNameAtAJoinSourceIsItsFunctionItem(string unit, string form, string body, string records)
        => AssertRecords($"{form} [{unit}]", body, records, null);

    private const string ProjectionH = "contract H\n    associate Y\n    func pick(v: Self.Y) -> Self.Y\n";

    private const string CarryH = "func carry<C>(t: ref/C, o: ref/i32 during b, w: ref/i32) -> ref/i32 during b\n    C is H\n    C.(H).Y is ref/i32 during b\n";

    // PLAN G2258's sweep (SPEC 8.2.3, 15.6.4 step 3): a parameter spelled through a projection that an identity premise makes an
    // Origin-carrying Type is that Type at the call's fit, so the argument's Origin is related to the premise's Origin: at a requirement
    // call (req), a generic call (gen), a nested function's own parameter (nest) and a composite argument (opt); the premise's Origin
    // itself holds (req-v). Before, the fit read the written parameter, which relates no Origin, and these read a dead local natively.
    [Theory]
    [InlineData("req", ProjectionH + CarryH + "    return C.pick(w)\n", "UnprovenOriginRelation_Kd w")]
    [InlineData("req-v", ProjectionH + CarryH + "    return C.pick(o)\n", "")]
    [InlineData("gen", ProjectionH + "func use<D>(d: ref/D, v: D.(H).Y) -> D.(H).Y\n    D is H\n    return v@move\n" + CarryH + "    return use(t, w)\n", "UnprovenOriginRelation_Kd w")]
    [InlineData("nest", ProjectionH + CarryH + "    func id2(v: C.(H).Y) -> C.(H).Y => v@move\n    return id2(w)\n", "UnprovenOriginRelation_Kd w")]
    [InlineData("opt", ProjectionH + "func use2<D>(d: ref/D, v: Option<D.(H).Y>, f: D.(H).Y) -> D.(H).Y\n    D is H\n    return match v@move\n        .Some(let x) => x@move\n        .None => f@move\n" + CarryH + "    let ow: Option<ref/i32> = .Some(w)\n    return use2(t, ow, o)\n", "UnprovenOriginRelation_Kd ow")]
    public void AProjectionParameterUnderAnIdentityPremiseBoundsItsArgument(string form, string body, string records)
        => AssertRecords(form, body, records, null);
}
