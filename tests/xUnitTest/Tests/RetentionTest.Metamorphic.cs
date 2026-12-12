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

    // PLAN G1985 (DECISIONS R7-M306, the review's C1): N rows of AnIdentityOfTheDeclarationAloneDecidesRetention whose finite supply is
    // wider or deeper than the view's base table (FiniteSupply: "wide" at 7 and 8 inputs, "chain" at 9, 10 and 12 steps). Fail-before on
    // 8e7fc7ae6: the supply met its bound, so the table answered yes to every pair and kept y.
    public static TheoryData<string, bool> FiniteSupplies => new()
    {
        { FiniteSupply("wide", 7), false },
        { FiniteSupply("wide", 8), false },
        { FiniteSupply("chain", 9), false },
        { FiniteSupply("chain", 10), false },
        { FiniteSupply("chain", 12), false },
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

    // Whether f's storage or result keeps its last input (Declared).
    internal static bool KeepsLast(Compilation c)
        => Regex.IsMatch(Declared(c, "f"), $@"(own|result) \{{[^}}]*(?<![0-9]){Function(c, "f").Parameters.Count - 1} [A-Z]");

    // A finite supply two steps down on n subjects ("wide": `Zi is R1<Ti>` beside `X is K<Ti>`) or n + 1 steps down on two ("chain":
    // `Z is Rn<T>`, `Z2 is Rn<U>`). slot's Type is `X.(K<T>).Y` and y's, the last input, `X.(K<U>).Y` (T0, T1 in "wide"): nothing joins
    // T and U (SPEC 8.2.3), so nothing keeps y (15.6.4).
    internal static string FiniteSupply(string shape, int n)
    {
        static string Each(int count, Func<int, string> part) => string.Concat(Enumerable.Range(0, count).Select(part));
        var wide = shape == "wide";
        return KeyedY + "contract Q0\n    associate W\ncontract R0<B>: Q0\n    Self.(Q0).W is B\n" +
            Each(wide ? 1 : n, static i => $"contract Q{i + 1}\n    associate N is Q{i}\ncontract R{i + 1}<B>: Q{i + 1}\n    Self.(Q{i + 1}).N is R{i}<B>\n") + (wide
            ? $"func f<X{Each(n, static i => $", T{i}, Z{i}")}>(slot: uniq/X.(K<T0>).Y, w: ref/X{Each(n, static i => $", t{i}: T{i}, z{i}: ref/Z{i}")}, y: X.(K<T1>).Y)\n" +
                Each(n, static i => $"    X is K<T{i}>\n    Z{i} is R1<T{i}>\n")
            : $"func f<X, T, U, Z, Z2>(slot: uniq/X.(K<T>).Y, w: ref/X, t: T, u: U, z: ref/Z, z2: ref/Z2, y: X.(K<U>).Y)\n    X is K<T>\n    X is K<U>\n    Z is R{n}<T>\n    Z2 is R{n}<U>\n") +
            "    ()\n";
    }
}
