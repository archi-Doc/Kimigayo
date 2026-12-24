// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.RegularExpressions;
using Kimi.Compiler;
using Xunit;

namespace XunitTest;

public sealed partial class RetentionTest
{
    // Contracts that supply an identity up to three steps down (PLAN G1985's metamorphic set, artifacts/units/g1985/metamorphic.md).
    internal const string MetaSupply = "contract Q0\n    associate W\ncontract Q1\n    associate N is Q0\ncontract Q2\n    associate M is Q1\ncontract R0<B>: Q0\n    Self.(Q0).W is B\ncontract R1<B>: Q1\n    Self.(Q1).N is R0<B>\ncontract R2<B>: Q2\n    Self.(Q2).M is R1<B>\n";

    internal const string MetaBox = "struct Bx<E>\n    public let e: E\n    public init(e: E) => self.e = e@move\n";

    // PLAN G1985 (DECISIONS R7-M306, the review's C1, F's ruling 10): N rows of AnIdentityOfTheDeclarationAloneDecidesRetention whose
    // finite supply is wider or deeper than the view's base table (FiniteSupply: "wide" at 7 and 8 inputs, "chain" at 9, 10 and 12 steps,
    // "fan" at 6 and 7 levels: artifacts/units/g1985/c1/fan6-v, fan7-v). Fail-before: on 8e7fc7ae6 every one, on 04958eee5 the fans met
    // the supply's bound, so the table answered yes to every pair and kept y.
    public static TheoryData<string, bool> FiniteSupplies => new()
    {
        { FiniteSupply("wide", 7), false },
        { FiniteSupply("wide", 8), false },
        { FiniteSupply("chain", 9), false },
        { FiniteSupply("chain", 10), false },
        { FiniteSupply("chain", 12), false },
        { FiniteSupply("fan", 6), false },
        { FiniteSupply("fan", 7), false },
    };

    // SPEC 15.6.4, 8.2.3 (DECISIONS R7-M306; PLAN G1985's metamorphic gate, its section 4): whether f's storage or result keeps y, its last
    // input, is decided by the identities of f's declaration alone, whatever their spelling: a premise's sides swapped, a chain read in
    // either order or through an intermediate, an identity supplied two or three steps down (join2, join3, sup3), y wrapped in an Option,
    // Array, Tuple or field, `o == p` by `outlives` both ways (P rows, kept); without the identity, or with its supply removed, nothing is
    // kept (N rows). Fail-before on dev d18f230c8: assoc, join2 and join3 (groups 1, 3 and 4 of artifacts/units/g1985/attack.md).
    [Theory]
    [MemberData(nameof(FiniteSupplies))]
    [InlineData(KeyedY + "func f<X, T>(slot: uniq/X.(K<T>).Y, w: ref/X, t: T, y: X.(K<T>).Y)\n    X is K<T>\n    ()\n", true)] // P-s-none-x-id0-canon
    [InlineData(KeyedY + "func f<X, T, U>(slot: uniq/X.(K<T>).Y, w: ref/X, t: T, u: U, y: X.(K<U>).Y)\n    X is K<T>\n    X is K<U>\n    U is T\n    ()\n", true)] // P-s-none-x-tu-swap
    [InlineData(KeyedY + "func f<X, T, M, N, U>(slot: uniq/X.(K<T>).Y, w: ref/X, t: T, m: M, n: N, u: U, y: X.(K<U>).Y)\n    N is U\n    M is N\n    T is M\n    X is K<U>\n    X is K<T>\n    ()\n", true)] // P-s-none-x-ch3-rev
    [InlineData(KeyedY + "func f<X, V>(slot: uniq/X.(K<V>).Y, w: ref/X, v: V, u: ref/i32 during o, y: X.(K<ref/i32 during o>).Y)\n    X is K<V>\n    X is K<ref/i32 during o>\n    V is ref/i32 during o\n    ()\n", true)] // P-s-none-x-assoc-canon
    [InlineData(KeyedY + "func f<X, V, P>(slot: uniq/X.(K<V>).Y, w: ref/X, v: V, u: ref/i32 during o, pv: P, y: Option<X.(K<ref/i32 during o>).Y>)\n    X is K<V>\n    X is K<ref/i32 during o>\n    V is P\n    P is ref/i32 during o\n    ()\n", true)] // P-s-opt-arg-assoc-mid
    [InlineData(KeyedY + MetaBox + "func f<X, V>(slot: ref/X.(K<V>).Y, w: ref/X, v: V, u: ref/i32 during o, y: (Bx<X.(K<ref/i32 during o>).Y>, i32)) -> X.(K<V>).Y\n    V is ref/i32 during o\n    X is K<ref/i32 during o>\n    X is K<V>\n    return $abort(\"x\")\n", true)] // P-r-tupbox-arg-assoc-rev
    [InlineData(KeyedY + MetaSupply + "func f<X, T, U, Z>(slot: uniq/X.(K<T>).Y, w: ref/X, t: T, u: U, z: ref/Z, y: X.(K<U>).Y)\n    X is K<T>\n    X is K<U>\n    Z is R1<T>\n    Z is R1<U>\n    ()\n", true)] // P-s-none-x-join2-canon
    [InlineData(KeyedY + MetaSupply + MetaBox + "func f<X, T, U, Z, P>(slot: uniq/X.(K<T>).Y, w: ref/X, t: T, u: U, z: ref/Z, p: P, y: Bx<X.(K<U>).Y>)\n    X is K<T>\n    X is K<U>\n    Z is R2<T>\n    Z is R2<P>\n    P is U\n    ()\n", true)] // P-s-box-arg-join3-mid
    [InlineData(KeyedY + MetaSupply + "func f<X, T, U, Z>(slot: ref/X.(K<T>).Y, w: ref/X, t: T, u: U, z: ref/Z, y: Option<Array<X.(K<U>).Y>>) -> X.(K<T>).Y\n    Z is R1<U>\n    Z is R1<T>\n    X is K<U>\n    X is K<T>\n    return $abort(\"x\")\n", true)] // P-r-optarr-arg-join2-rev
    [InlineData(KeyedY + MetaSupply + "func f<X, T, Z, P>(slot: uniq/X.(K<T>).Y, w: ref/X, t: T, z: ref/Z, p: P, y: Array<X.(K<Z.(Q2).M.(Q1).N.(Q0).W>).Y>)\n    X is K<T>\n    X is K<Z.(Q2).M.(Q1).N.(Q0).W>\n    Z is R2<P>\n    P is T\n    ()\n", true)] // P-s-arr-arg-sup3-mid
    [InlineData(KeyedY + MetaSupply + "func f<X, T, U, Z>(slot: uniq/(X.(K<T>).Y, i32), w: ref/X, t: T, u: U, z: ref/Z, y: (X.(K<U>).Y, i32))\n    X is K<T>\n    X is K<U>\n    Z is R2<T>\n    Z is R2<U>\n    ()\n", true)] // P-s-tup-both-join3-canon
    [InlineData(KeyedY + "func f<X>(slot: uniq/X.(K<ref/i32 during p>).Y, w: ref/X, u: ref/i32 during o, t: ref/i32 during p, rr: ref/i32 during r, y: X.(K<ref/i32 during o>).Y)\n    X is K<ref/i32 during p>\n    X is K<ref/i32 during o>\n    origin o outlives r\n    origin r outlives p\n    origin p outlives o\n    ()\n", true)] // P-s-none-x-oeq-mid
    [InlineData(KeyedY + "func f<X>(slot: ref/X.(K<ref/i32 during p>).Y, w: ref/X, u: ref/i32 during o, t: ref/i32 during p, y: X.(K<ref/i32 during o>).Y) -> X.(K<ref/i32 during p>).Y\n    X is K<ref/i32 during p>\n    X is K<ref/i32 during o>\n    origin o outlives p\n    origin p outlives o\n    return $abort(\"x\")\n", true)] // P-r-none-x-oeq-canon
    [InlineData(KeyedY + "func f<X, T, U>(slot: uniq/X.(K<T>).Y, w: ref/X, t: T, u: U, y: X.(K<U>).Y)\n    X is K<T>\n    X is K<U>\n    ()\n", false)] // N-s-none-x-i2-canon
    [InlineData(KeyedY + MetaSupply + "func f<X, T, U, Z>(slot: uniq/X.(K<T>).Y, w: ref/X, t: T, u: U, z: ref/Z, y: X.(K<U>).Y)\n    X is K<T>\n    X is K<U>\n    Z is R1<T>\n    ()\n", false)] // N-s-none-x-join2-canon
    [InlineData(KeyedY + MetaSupply + "func f<X, T, Z, P>(slot: uniq/X.(K<T>).Y, w: ref/X, t: T, z: ref/Z, p: P, y: (X.(K<Z.(Q1).N.(Q0).W>).Y, i32))\n    X is K<T>\n    X is K<Z.(Q1).N.(Q0).W>\n    Z is Q1\n    ()\n", false)] // N-s-tup-arg-sup2-mid
    [InlineData(KeyedY + "func f<X, V>(slot: ref/X.(K<V>).Y, w: ref/X, v: V, u: ref/i32 during o, y: X.(K<ref/i32 during o>).Y) -> X.(K<V>).Y\n    X is K<V>\n    X is K<ref/i32 during o>\n    return $abort(\"x\")\n", false)] // N-r-none-x-assoc-canon
    [InlineData(KeyedY + MetaSupply + MetaBox + "func f<X, T, U, Z>(slot: uniq/X.(K<T>).Y, w: ref/X, t: T, u: U, z: ref/Z, y: Bx<X.(K<U>).Y>)\n    Z is R2<T>\n    X is K<U>\n    X is K<T>\n    ()\n", false)] // N-s-box-arg-join3-rev
    [InlineData(KeyedY + "func f<X, T, P, M, N, U>(slot: uniq/X.(K<T>).Y, w: ref/X, t: T, p: P, m: M, n: N, u: U, y: Option<X.(K<U>).Y>)\n    X is K<T>\n    X is K<U>\n    ()\n", false)] // N-s-opt-arg-ch3-mid
    [InlineData(KeyedY + "func f<X, T, P, U>(slot: ref/X.(K<T>).Y, w: ref/X, t: T, p: P, u: U, y: Array<X.(K<U>).Y>) -> X.(K<T>).Y\n    X is K<T>\n    X is K<U>\n    return $abort(\"x\")\n", false)] // N-r-arr-arg-tu-mid
    public void AnIdentityOfTheDeclarationAloneDecidesRetention(string program, bool keepsY)
        => Assert.Equal(keepsY, KeepsLast(Bind(program + "\n")));

    // PLAN G1985 (DECISIONS R7-M306, F's ruling 10: a limit never decides retention): a call of FiniteSupply's "fan" f, then a write of
    // y, the storage's input. Below Binding.OriginsAsideBudget the supply is read whole and nothing keeps y (fan7-v, accepted); past it
    // the table is Limited and the call is the located Unsupported_Kd, no Language record (on 04958eee5: ComparisonLoanConflict_Kd at
    // `y = 3`).
    // Rule R (SPEC 15.6.4; DECISIONS Q34) reads no supply: at X = SK the slot's projection and y's are both `ref/i32 during a`, so h keeps y at
    // every size, and no budget is met.
    [Theory]
    [InlineData(7, "ComparisonLoanConflict_Kd y = 3")]
    [InlineData(10, "ComparisonLoanConflict_Kd y = 3")]
    public void ASupplyPastTheBudgetIsUnsupportedAtTheCall(int n, string expected)
    {
        static string Each(int count, Func<int, string> part) => string.Concat(Enumerable.Range(0, count).Select(part));
        var program = FiniteSupply("fan", n) +
            "struct G0\n    Self is R0<ref/i32 during static>\n    associate Q0.W is ref/i32 during static\n    public init() => ()\n" +
            Each(n, static i => $"struct G{i + 1}\n    Self is T{i + 1}<ref/i32 during static>\n    associate P{i + 1}.L is G{i}\n    associate P{i + 1}.R is G{i}\n    public init() => ()\n") +
            "struct SK {a}\n    Self is K<ref/i32 during static>\n    associate K<ref/i32 during static>.Y is ref/i32 during a\n    let q: ref/i32 during a\n" +
            "    public init(q: ref/i32 during a) => self.q = q\nfunc st() -> ref/i32 during static => $abort(\"x\")\nfunc inspect<E>(v: ref/E) => ()\n" +
            $"func g()\n    var x = 1\n    var y = 2\n    let z = 4\n    let w = SK.init(z@ref)\n    let gz = G{n}.init()\n    var h = x@ref\n" +
            "    f(h@uniq, w@ref, st(), st(), gz@ref, gz@ref, y@ref)\n    y = 3\n    inspect(h@ref)\npublic func main() => ()\n";
        Assert.Equal(expected, MirBorrowsTest.Records(program));
    }

    // PLAN G1985 (F's ruling 10.2 (c)): a clause its Contract's declaration refuses (an expanding supply, SPEC 8.3.3) is not read into f's
    // table, a dependent failure: the program's one record is the Contract's own, none at the call, and f keeps no y
    // (artifacts/units/g1985/c1/exp-i, exp-c). Fail-before on 04958eee5: the table read the supply to its bound and kept y.
    [Fact]
    public void ARefusedSupplyIsNotRead()
    {
        var program = KeyedY + "contract E<B>\n    associate W\n    associate N\n    Self.(E<B>).W is B\n    Self.(E<B>).N is E<(B, i32)>\n" +
            "func f<X, T, U>(slot: uniq/X.(K<T>).Y, w: ref/X, t: T, u: U, y: X.(K<U>).Y)\n    X is K<T>\n    X is K<U>\n    X is E<T>\n    ()\n" +
            "struct SK {a}\n    Self is K<ref/i32 during static>\n    associate K<ref/i32 during static>.Y is ref/i32 during a\n    let q: ref/i32 during a\n" +
            "    public init(q: ref/i32 during a) => self.q = q\nfunc st() -> ref/i32 during static => $abort(\"x\")\nfunc inspect<E>(v: ref/E) => ()\n" +
            "func g()\n    var x = 1\n    var y = 2\n    let z = 4\n    let w = SK.init(z@ref)\n    var h = x@ref\n    f(h@uniq, w@ref, st(), st(), y@ref)\n" +
            "    y = 3\n    inspect(h@ref)\npublic func main() => ()\n";
        Assert.Equal("InvalidConstraint_Kd contract", MirBorrowsTest.Records(program)); // At `contract E<B>`'s keyword.
        Assert.False(KeepsLast(MinimalEmissionTest.Analyze(program)));
    }

    // Whether f's storage or result keeps its last input (Declared).
    internal static bool KeepsLast(Compilation c)
        => Regex.IsMatch(Declared(c, "f"), $@"(own|result) \{{[^}}]*(?<![0-9]){Function(c, "f").Parameters.Count - 1} [A-Z]");

    // A finite supply two steps down on n subjects ("wide": `Zi is R1<Ti>` beside `X is K<Ti>`), n + 1 steps down on two ("chain":
    // `Z is Rn<T>`, `Z2 is Rn<U>`), or n + 1 levels of a fan-out on two ("fan": `Z is Tn<T>`, `Z2 is Tn<U>`, each Ti supplying
    // `Self.(Pi).L` and `Self.(Pi).R` as T(i-1), 2^n premises from n Contracts). slot's Type is `X.(K<T>).Y` and y's, the last input,
    // `X.(K<U>).Y` (T0, T1 in "wide"): nothing joins T and U (SPEC 8.2.3), so nothing keeps y (15.6.4).
    internal static string FiniteSupply(string shape, int n)
    {
        static string Each(int count, Func<int, string> part) => string.Concat(Enumerable.Range(0, count).Select(part));
        static string Fan(int i) => $"contract P{i + 1}\n    associate L is {(i == 0 ? "Q0" : $"P{i}")}\n    associate R is {(i == 0 ? "Q0" : $"P{i}")}\n" +
            $"contract T{i + 1}<B>: P{i + 1}\n    Self.(P{i + 1}).L is {(i == 0 ? "R0" : $"T{i}")}<B>\n    Self.(P{i + 1}).R is {(i == 0 ? "R0" : $"T{i}")}<B>\n";
        var (wide, fan) = (shape == "wide", shape == "fan");
        return KeyedY + "contract Q0\n    associate W\ncontract R0<B>: Q0\n    Self.(Q0).W is B\n" +
            (fan ? Each(n, Fan) : Each(wide ? 1 : n, static i => $"contract Q{i + 1}\n    associate N is Q{i}\ncontract R{i + 1}<B>: Q{i + 1}\n    Self.(Q{i + 1}).N is R{i}<B>\n")) + (wide
            ? $"func f<X{Each(n, static i => $", T{i}, Z{i}")}>(slot: uniq/X.(K<T0>).Y, w: ref/X{Each(n, static i => $", t{i}: T{i}, z{i}: ref/Z{i}")}, y: X.(K<T1>).Y)\n" +
                Each(n, static i => $"    X is K<T{i}>\n    Z{i} is R1<T{i}>\n")
            : $"func f<X, T, U, Z, Z2>(slot: uniq/X.(K<T>).Y, w: ref/X, t: T, u: U, z: ref/Z, z2: ref/Z2, y: X.(K<U>).Y)\n    X is K<T>\n    X is K<U>\n    Z is {(fan ? 'T' : 'R')}{n}<T>\n    Z2 is {(fan ? 'T' : 'R')}{n}<U>\n") +
            "    ()\n";
    }
}
