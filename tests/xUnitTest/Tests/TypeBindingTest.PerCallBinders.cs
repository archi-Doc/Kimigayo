// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// PLAN G904 (SPEC 8.10, 10.7, 15.3.4): a Function Type quantifies only the omitted Origin of its own direct inputs, under the syntax
// that declares it (BoundType.Binder). When a named function's `b` is solved to a required signature's per-call Origin, or to a
// written Type argument's, a nested Function Type that names `b` holds a fixed Origin, even where it sits at its own slot index:
// `(ref/i32 during b) -> i32` (FX(b)) is not `(ref/i32) -> i32` (PC). The rows are the unit's coverage table by id (slot indexes,
// layers, entries, generic forms, Closures; the o rows are the Owned judgment of a Function Type, SPEC 15.2.3, whose call signature is
// its own at every instance). Each invalid row has one record at the converted function or the call. The rows under an invariant
// layer (`uniq/`, `raw/`) also need PLAN G900's two-way comparison and join this table when both rules are on one base. The rows
// marked PLAN G913 (SPEC 15.3.4) cover the call's bounds: a nested Function Type's own per-call Origins are never a bound of the
// call's Origins, with `b` or the caller's Origin at slot 0 or 1, at depths 0 to 3, in both orders, at a local, a call and a generic,
// in a mixed nested Type, a result meet and with an Origin introduced by the result.
// The rows marked PLAN G2243 (SPEC 15.3.4): one Function Type syntax (a generic result Type or an associated Type) forms
// signatures at several levels of one Type, and each level's own per-call Origins are its own in a substitution.
// The rows marked PLAN G2248 (SPEC 15.3.7): a comparison's required per-call Origins are rigid and its own, at whatever level
// and on whatever side the same syntax formed them; a pair layer's per-call Origin corresponds as a borrow's does.
public partial class TypeBindingTest
{
    public static TheoryData<string, string, string> PerCallBinderRows => new()
    {
        // s0v (valid, SPEC 10.7, 15.3.5): the valid twin: both fixed at an enclosing Origin c (f1v).
        {
            "s0v",
            """
            func h(b: ref/i32, u: uniq/((ref/i32 during b) -> i32)) -> i32 => 0

            func f(c: ref/i32) -> i32
                let k: (ref/i32 during c, uniq/((ref/i32 during c) -> i32)) -> i32 = h
                return 0
            """,
            string.Empty
        },
        // s0p (valid, SPEC 10.7, 8.10): control: the nested Function Type's own per-call input on both sides.
        {
            "s0p",
            """
            func h(b: ref/i32, u: uniq/((ref/i32) -> i32)) -> i32 => 0

            func f() -> i32
                let k: (ref/i32, uniq/((ref/i32) -> i32)) -> i32 = h
                return 0
            """,
            string.Empty
        },
        // s1i (invalid, SPEC 10.7, 15.3.5, 8.10): outer per-call at slot 1, nested fixed input at slot 0 (f1k).
        {
            "s1i",
            """
            func h(x: i32, b: ref/i32, u: uniq/((ref/i32 during b) -> i32)) -> i32 => 0

            func f() -> i32
                let k: (i32, ref/i32, uniq/((ref/i32) -> i32)) -> i32 = h
                return 0
            """,
            "UnprovenOriginContract_Kd h"
        },
        // s1v (valid, SPEC 10.7, 15.3.5): the valid twin of s1j at an enclosing Origin c.
        {
            "s1v",
            """
            func h(x: i32, b: ref/i32, u: uniq/((i32, ref/i32 during b) -> i32)) -> i32 => 0

            func f(c: ref/i32) -> i32
                let k: (i32, ref/i32 during c, uniq/((i32, ref/i32 during c) -> i32)) -> i32 = h
                return 0
            """,
            string.Empty
        },
        // s3j (invalid, SPEC 10.7, 15.3.5, 8.10): two outer per-call Origins; the nested input fixed at the second (slot 1 at index 0).
        {
            "s3j",
            """
            func h(a: ref/i32, b: ref/i32, u: uniq/((ref/i32 during b) -> i32)) -> i32 => 0

            func f() -> i32
                let k: (ref/i32, ref/i32, uniq/((ref/i32) -> i32)) -> i32 = h
                return 0
            """,
            "UnprovenOriginContract_Kd h"
        },
        // s5i (invalid, SPEC 10.7, 15.3.5, 8.10): two levels: uniq/((uniq/FX(b)) -> i32).
        {
            "s5i",
            """
            func h(b: ref/i32, u: uniq/((uniq/((ref/i32 during b) -> i32)) -> i32)) -> i32 => 0

            func f() -> i32
                let k: (ref/i32, uniq/((uniq/((ref/i32) -> i32)) -> i32)) -> i32 = h
                return 0
            """,
            "UnprovenOriginContract_Kd h"
        },
        // l0v (valid, SPEC 10.7, 3.8): a bare (owned) nested Function input: required PC, implementation FX(b).
        {
            "l0v",
            """
            func h(b: ref/i32, u: (ref/i32 during b) -> i32) -> i32 => 0

            func f() -> i32
                let k: (ref/i32, (ref/i32) -> i32) -> i32 = h
                return 0
            """,
            string.Empty
        },
        // l1v (valid, SPEC 10.7, 3.8): ref/ layer: required ref/PC, implementation ref/FX(b).
        {
            "l1v",
            """
            func h(b: ref/i32, u: ref/((ref/i32 during b) -> i32)) -> i32 => 0

            func f() -> i32
                let k: (ref/i32, ref/((ref/i32) -> i32)) -> i32 = h
                return 0
            """,
            string.Empty
        },
        // l3i (invalid, SPEC 10.7, 8.10): the result: implementation returns FX(b), required result PC.
        {
            "l3i",
            """
            func h(b: ref/i32, u: (ref/i32 during b) -> i32) -> (ref/i32 during b) -> i32 => u@move

            func f() -> i32
                let k: (ref/i32, (ref/i32) -> i32) -> (ref/i32) -> i32 = h
                return 0
            """,
            "UnprovenOriginContract_Kd h"
        },
        // l3v (valid, SPEC 10.7): the result: implementation returns PC, required result PC.
        {
            "l3v",
            """
            func h(b: ref/i32, u: (ref/i32) -> i32) -> (ref/i32) -> i32 => u@move

            func f() -> i32
                let k: (ref/i32, (ref/i32) -> i32) -> (ref/i32) -> i32 = h
                return 0
            """,
            string.Empty
        },
        // a0v (valid, SPEC 10.7, 15.3.5): call argument, the valid twin at c.
        {
            "a0v",
            """
            func h(b: ref/i32, u: uniq/((ref/i32 during b) -> i32)) -> i32 => 0

            func take(c: ref/i32, k: (ref/i32 during c, uniq/((ref/i32 during c) -> i32)) -> i32) -> i32 => 0

            func f(c: ref/i32) -> i32 => take(c, h)
            """,
            string.Empty
        },
        // g1v (valid, SPEC 10.7, 15.3.5): a generic implementation, the valid twin at c.
        {
            "g1v",
            """
            func h<T>(b: ref/T, u: uniq/((ref/T during b) -> i32)) -> i32 => 0

            func f(c: ref/i32) -> i32
                let k: (ref/i32 during c, uniq/((ref/i32 during c) -> i32)) -> i32 = h
                return 0
            """,
            string.Empty
        },
        // g2v (valid, SPEC 10.7, 8.10): a generic Function Type parameter bound to PC by a written Type argument: the nested Type keeps its own per-call input.
        {
            "g2v",
            """
            func g<T>(k: (ref/i32, uniq/T) -> i32) -> i32 => 0

            func h(b: ref/i32, u: uniq/((ref/i32) -> i32)) -> i32 => 0

            func f() -> i32 => g<(ref/i32) -> i32>(h)
            """,
            string.Empty
        },
        // n3i (invalid, SPEC 10.7, 8.10, 3.8): three levels, no invariant layer: u: (((FX(b)) -> i32) -> i32) -> i32 against (((PC) -> i32) -> i32) -> i32.
        {
            "n3i",
            """
            func h(b: ref/i32, u: ((((ref/i32 during b) -> i32) -> i32) -> i32) -> i32) -> i32 => 0

            func f() -> i32
                let k: (ref/i32, ((((ref/i32) -> i32) -> i32) -> i32) -> i32) -> i32 = h
                return 0
            """,
            "UnprovenOriginContract_Kd h"
        },
        // n4i (invalid, SPEC 10.7, 8.10, 3.8): the result three levels deep: ((FX(b)) -> i32) -> i32 against ((PC) -> i32) -> i32 (the parameter u as n0i's, valid).
        {
            "n4i",
            """
            func h(b: ref/i32, u: (((ref/i32 during b) -> i32) -> i32) -> i32) -> (((ref/i32 during b) -> i32) -> i32) -> i32 => u@move

            func f() -> i32
                let k: (ref/i32, (((ref/i32) -> i32) -> i32) -> i32) -> (((ref/i32) -> i32) -> i32) -> i32 = h
                return 0
            """,
            "UnprovenOriginContract_Kd h"
        },
        // n0i (valid, SPEC 10.7, 8.10, 3.8): two levels, no invariant layer: u: ((FX(b)) -> i32) -> i32 against ((PC) -> i32) -> i32.
        {
            "n0i",
            """
            func h(b: ref/i32, u: (((ref/i32 during b) -> i32) -> i32) -> i32) -> i32 => 0

            func f() -> i32
                let k: (ref/i32, (((ref/i32) -> i32) -> i32) -> i32) -> i32 = h
                return 0
            """,
            string.Empty
        },
        // n0v (valid, SPEC 10.7, 3.8): the valid twin of n0i at c.
        {
            "n0v",
            """
            func h(b: ref/i32, u: (((ref/i32 during b) -> i32) -> i32) -> i32) -> i32 => 0

            func f(c: ref/i32) -> i32
                let k: (ref/i32 during c, (((ref/i32 during c) -> i32) -> i32) -> i32) -> i32 = h
                return 0
            """,
            string.Empty
        },
        // n1v (valid, SPEC 10.7, 8.10): control: ((PC) -> i32) -> i32 on both sides.
        {
            "n1v",
            """
            func h(b: ref/i32, u: (((ref/i32) -> i32) -> i32) -> i32) -> i32 => 0

            func f() -> i32
                let k: (ref/i32, (((ref/i32) -> i32) -> i32) -> i32) -> i32 = h
                return 0
            """,
            string.Empty
        },
        // n2i (invalid, SPEC 10.7, 8.10, 3.8): the result holds FX(b) in a Tuple against PC.
        {
            "n2i",
            """
            func h(b: ref/i32, u: (ref/i32 during b) -> i32) -> ((ref/i32 during b) -> i32, i32) => (u@move, 0)

            func f() -> i32
                let k: (ref/i32, (ref/i32) -> i32) -> ((ref/i32) -> i32, i32) = h
                return 0
            """,
            "UnprovenOriginContract_Kd h"
        },
        // d0v (valid, SPEC 15.3.5): a direct call: argument uniq/FX(a).
        {
            "d0v",
            """
            func h(b: ref/i32, u: uniq/((ref/i32 during b) -> i32)) -> i32 => 0

            func f(a: ref/i32, w: uniq/((ref/i32 during a) -> i32)) -> i32 => h(a, w)
            """,
            string.Empty
        },
        // s0i (invalid, SPEC 10.7, 15.3.5, 8.10; with PLAN G900): outer per-call at slot 0, nested fixed input at slot 0, uniq/ (f1j, the PLAN row).
        {
            "s0i",
            """
            func h(b: ref/i32, u: uniq/((ref/i32 during b) -> i32)) -> i32 => 0

            func f() -> i32
                let k: (ref/i32, uniq/((ref/i32) -> i32)) -> i32 = h
                return 0
            """,
            "UnprovenOriginContract_Kd h"
        },
        // s1j (invalid, SPEC 10.7, 15.3.5, 8.10; with PLAN G900): outer per-call at slot 1, nested fixed input at slot 1.
        {
            "s1j",
            """
            func h(x: i32, b: ref/i32, u: uniq/((i32, ref/i32 during b) -> i32)) -> i32 => 0

            func f() -> i32
                let k: (i32, ref/i32, uniq/((i32, ref/i32) -> i32)) -> i32 = h
                return 0
            """,
            "UnprovenOriginContract_Kd h"
        },
        // s2i (invalid, SPEC 10.7, 15.3.5, 8.10; with PLAN G900): nested Function Type of the outer one's arity (2 and 2), slot 0.
        {
            "s2i",
            """
            func h(b: ref/i32, u: uniq/((ref/i32 during b, i32) -> i32)) -> i32 => 0

            func f() -> i32
                let k: (ref/i32, uniq/((ref/i32, i32) -> i32)) -> i32 = h
                return 0
            """,
            "UnprovenOriginContract_Kd h"
        },
        // s3i (invalid, SPEC 10.7, 15.3.5, 8.10; with PLAN G900): two outer per-call Origins; the nested input fixed at the first (slot 0).
        {
            "s3i",
            """
            func h(a: ref/i32, b: ref/i32, u: uniq/((ref/i32 during a) -> i32)) -> i32 => 0

            func f() -> i32
                let k: (ref/i32, ref/i32, uniq/((ref/i32) -> i32)) -> i32 = h
                return 0
            """,
            "UnprovenOriginContract_Kd h"
        },
        // s4i (invalid, SPEC 10.7, 15.3.5, 8.10; with PLAN G900): an Origin restriction on the implementation (origin a outlives b), nested fixed at a.
        {
            "s4i",
            """
            func h(a: ref/i32, b: ref/i32, u: uniq/((ref/i32 during a) -> i32)) -> i32
                origin a outlives b
                return 0

            func f() -> i32
                let k: (ref/i32, ref/i32, uniq/((ref/i32) -> i32)) -> i32 = h
                return 0
            """,
            "UnprovenOriginContract_Kd h"
        },
        // l2i (invalid, SPEC 10.7, 15.3.5, 8.10; with PLAN G900): raw/ layer: required raw/PC, implementation raw/FX(b).
        {
            "l2i",
            """
            func h(b: ref/i32, u: raw/((ref/i32 during b) -> i32)) -> i32 => 0

            func f() -> i32
                let k: (ref/i32, raw/((ref/i32) -> i32)) -> i32 = h
                return 0
            """,
            "UnprovenOriginContract_Kd h"
        },
        // l4i (invalid, SPEC 10.7, 15.3.5, 8.10; with PLAN G900): a Tuple under uniq/: uniq/(FX(b), i32).
        {
            "l4i",
            """
            func h(b: ref/i32, u: uniq/((ref/i32 during b) -> i32, i32)) -> i32 => 0

            func f() -> i32
                let k: (ref/i32, uniq/((ref/i32) -> i32, i32)) -> i32 = h
                return 0
            """,
            "UnprovenOriginContract_Kd h"
        },
        // a0i (invalid, SPEC 10.7, 15.3.5, 8.10; with PLAN G900): call argument.
        {
            "a0i",
            """
            func h(b: ref/i32, u: uniq/((ref/i32 during b) -> i32)) -> i32 => 0

            func take(k: (ref/i32, uniq/((ref/i32) -> i32)) -> i32) -> i32 => 0

            func f() -> i32 => take(h)
            """,
            "UnprovenOriginContract_Kd h"
        },
        // a1i (invalid, SPEC 10.7, 15.3.5, 8.10; with PLAN G900): return.
        {
            "a1i",
            """
            func h(b: ref/i32, u: uniq/((ref/i32 during b) -> i32)) -> i32 => 0

            func f() -> (ref/i32, uniq/((ref/i32) -> i32)) -> i32 => h
            """,
            "UnprovenOriginContract_Kd h"
        },
        // g0i (invalid, SPEC 10.7, 15.3.5, 8.10; with PLAN G900): inside a generic function.
        {
            "g0i",
            """
            func h(b: ref/i32, u: uniq/((ref/i32 during b) -> i32)) -> i32 => 0

            func f<T>(t: T) -> i32
                let k: (ref/i32, uniq/((ref/i32) -> i32)) -> i32 = h
                return 0
            """,
            "UnprovenOriginContract_Kd h"
        },
        // g1i (invalid, SPEC 10.7, 15.3.5, 8.10; with PLAN G900): a generic implementation, T bound to i32.
        {
            "g1i",
            """
            func h<T>(b: ref/T, u: uniq/((ref/T during b) -> i32)) -> i32 => 0

            func f() -> i32
                let k: (ref/i32, uniq/((ref/i32) -> i32)) -> i32 = h
                return 0
            """,
            "UnprovenOriginContract_Kd h"
        },
        // g3i (invalid, SPEC 10.7, 15.3.5, 8.10; with PLAN G900): a generic Function Type parameter bound to PC by a written Type argument, the implementation's nested input fixed.
        {
            "g3i",
            """
            func g<T>(k: (ref/i32, uniq/T) -> i32) -> i32 => 0

            func h(b: ref/i32, u: uniq/((ref/i32 during b) -> i32)) -> i32 => 0

            func f() -> i32 => g<(ref/i32) -> i32>(h)
            """,
            "UnprovenOriginContract_Kd h"
        },
        // m0i (invalid, SPEC 10.7, 15.3.5, 8.10; with PLAN G900): a nested Type with its own per-call input and a fixed `during b` input, required uniq/PC2, b at the outer slot 1 (the fixed input at its own index 1).
        {
            "m0i",
            """
            func h(x: ref/i32, b: ref/i32, u: uniq/((ref/i32, ref/i32 during b) -> i32)) -> i32 => 0

            func f() -> i32
                let k: (ref/i32, ref/i32, uniq/((ref/i32, ref/i32) -> i32)) -> i32 = h
                return 0
            """,
            "UnprovenOriginContract_Kd h"
        },
        // c1v (valid, SPEC 15.2.3, 3.2.1): Owned: o1v with the instance built from a Function Item and called through its Field.
        {
            "c1v",
            """
            func need<T>(value: T) -> i32
                T is Owned
                return 1

            struct S<T>
                public let call: (ref/i32, T) -> i32

                public init(call: (ref/i32, T) -> i32)
                    self.call = call@move

            func add(a: ref/i32, x: i32) -> i32 => a@follow + x

            func f(s: S<i32>) -> i32 => need(s.call@move)

            func run(s: S<i32>) -> i32
                let n: i32 = 40
                return s.call(n@ref, 2)
            """,
            string.Empty
        },
        // c2v (valid, SPEC 15.2.3, 7.7.4): Owned: the instance's Function Type Field captured by a Closure erased to () -> i32.
        {
            "c2v",
            """
            struct S<T>
                public let call: (ref/i32, T) -> i32

                public init(call: (ref/i32, T) -> i32)
                    self.call = call@move

            func add(a: ref/i32, x: i32) -> i32 => a@follow + x

            func f(s: S<i32>) -> () -> i32
                let call = s.call@move
                return func [call@move] () -> i32 => 7
            """,
            string.Empty
        },
        // c2i (invalid, SPEC 15.2.3, 7.7.4): c2v at S<ref/i32 during c>: the environment holds the fixed c (the record names c, not the per-call input).
        {
            "c2i",
            """
            struct S<T>
                public let call: (ref/i32, T) -> i32

                public init(call: (ref/i32, T) -> i32)
                    self.call = call@move

            func f(c: ref/i32, s: S<ref/i32 during c>) -> () -> i32
                let call = s.call@move
                return func [call@move] () -> i32 => 7
            """,
            "UnprovenConstraint_Kd func [call@move] () -> i32 => 7"
        },
        // c4v (valid, SPEC 15.2.3, 8.15): Owned: a generic body's S<T>.call under the premise T is Owned.
        {
            "c4v",
            """
            func need<T>(value: T) -> i32
                T is Owned
                return 1

            struct S<T>
                public let call: (ref/i32, T) -> i32

                public init(call: (ref/i32, T) -> i32)
                    self.call = call@move

            func add(a: ref/i32, x: i32) -> i32 => a@follow + x

            func g<T>(s: S<T>) -> i32
                T is Owned
                return need(s.call@move)
            """,
            string.Empty
        },
        // c5v (valid, SPEC 15.2.3, 15.3.4): Owned: S<(ref/i32) -> i32>.call, the nested Function Type's input its own per-call Origin.
        {
            "c5v",
            """
            func need<T>(value: T) -> i32
                T is Owned
                return 1

            struct S<T>
                public let call: (ref/i32, T) -> i32

                public init(call: (ref/i32, T) -> i32)
                    self.call = call@move

            func f(s: S<(ref/i32) -> i32>) -> i32 => need(s.call@move)
            """,
            string.Empty
        },
        // c6v (valid, SPEC 15.2.3): Owned: S2<i32>.call, (T, ref/i32) -> i32 with the per-call input at slot 1.
        {
            "c6v",
            """
            func need<T>(value: T) -> i32
                T is Owned
                return 1

            struct S2<T>
                public let call: (T, ref/i32) -> i32

            func f(s: S2<i32>) -> i32 => need(s.call@move)
            """,
            string.Empty
        },
        // c8v (valid, SPEC 15.2.3, 8.15, 7.7.4): Owned: c2v in a generic body under the premise T is Owned.
        {
            "c8v",
            """
            struct S<T>
                public let call: (ref/i32, T) -> i32

                public init(call: (ref/i32, T) -> i32)
                    self.call = call@move

            func add(a: ref/i32, x: i32) -> i32 => a@follow + x

            func g<T>(s: S<T>) -> () -> i32
                T is Owned
                let call = s.call@move
                return func [call@move] () -> i32 => 7
            """,
            string.Empty
        },
        // t01i (invalid, SPEC 10.7, 3.8, 15.3.4): the result (ref/i32 during b, ref/i32) -> i32 against (ref/i32, ref/i32) -> i32, b at slot 0 (the record names the result's 1st parameter, the fixed input).
        {
            "t01i",
            """
            func h(b: ref/i32, u: (ref/i32 during b, ref/i32) -> i32) -> (ref/i32 during b, ref/i32) -> i32 => u@move

            func f() -> i32
                let k: (ref/i32, (ref/i32, ref/i32) -> i32) -> (ref/i32, ref/i32) -> i32 = h
                return 0
            """,
            "UnprovenOriginContract_Kd h"
        },
        // t05i (invalid, SPEC 10.7, 3.8): the input ((ref/i32 during b, ref/i32) -> i32) -> i32 against ((ref/i32, ref/i32) -> i32) -> i32, b at slot 0 (the record names the fixed input).
        {
            "t05i",
            """
            func h(b: ref/i32, u: ((ref/i32 during b, ref/i32) -> i32) -> i32) -> i32 => 0

            func f() -> i32
                let k: (ref/i32, ((ref/i32, ref/i32) -> i32) -> i32) -> i32 = h
                return 0
            """,
            "UnprovenOriginContract_Kd h"
        },
        // t06i (invalid, SPEC 10.7, 3.8, 15.3.5): the result Option<FX(b)> against Option<PC> (a covariant payload).
        {
            "t06i",
            """
            func h(b: ref/i32, u: (ref/i32 during b) -> i32) -> Option<(ref/i32 during b) -> i32> => .Some(u@move)

            func f() -> i32
                let k: (ref/i32, (ref/i32) -> i32) -> Option<(ref/i32) -> i32> = h
                return 0
            """,
            "UnprovenOriginContract_Kd h"
        },
        // t08i (invalid, SPEC 10.7, 10.8): x0i with one input: T written PC, h's result FX(b).
        {
            "t08i",
            """
            func g<T>(k: (ref/i32, T) -> T) -> i32 => 0

            func h(b: ref/i32, u: (ref/i32 during b) -> i32) -> (ref/i32 during b) -> i32 => u@move

            func f() -> i32 => g<(ref/i32) -> i32>(h)
            """,
            "UnprovenOriginContract_Kd h"
        },
        // t09i (invalid, SPEC 10.7, 10.8.1): t08i at a constructor's Function Type parameter, Box<PC>.init(h).
        {
            "t09i",
            """
            struct Box<T>
                public let k: (ref/i32, T) -> T

                public init(k: (ref/i32, T) -> T)
                    self.k = k@move

            func h(b: ref/i32, u: (ref/i32 during b) -> i32) -> (ref/i32 during b) -> i32 => u@move

            func f() -> i32
                let box = Box<(ref/i32) -> i32>.init(h)
                return 0
            """,
            "UnprovenOriginContract_Kd h"
        },
        // t10i (invalid, SPEC 10.8, 10.7): t08i with T inferred from a second argument w: PC (no T makes h fit).
        {
            "t10i",
            """
            func g<T>(k: (ref/i32, T) -> T, t: T) -> i32 => 0

            func h(b: ref/i32, u: (ref/i32 during b) -> i32) -> (ref/i32 during b) -> i32 => u@move

            func f(w: (ref/i32) -> i32) -> i32 => g(h, w@move)
            """,
            "UnprovenOriginContract_Kd h"
        },
        // cb1i (invalid, SPEC 8.10, 10.7): l3i's h through F is Callable<(ref/i32, PC) -> PC>.
        {
            "cb1i",
            """
            func use<F>(f: ref/F) -> i32
                F is Callable<(ref/i32, (ref/i32) -> i32) -> (ref/i32) -> i32>
                return 0

            func h(b: ref/i32, u: (ref/i32 during b) -> i32) -> (ref/i32 during b) -> i32 => u@move

            func f() -> i32
                let item = h
                return use(item@ref)
            """,
            "UnprovenConstraint_Kd use(item@ref)"
        },
        // a2i (invalid, SPEC 10.7, 15.3.5, 8.10): call argument, the outer per-call Origin at slot 1 (s1i at an argument).
        {
            "a2i",
            """
            func h(x: i32, b: ref/i32, u: uniq/((ref/i32 during b) -> i32)) -> i32 => 0

            func take(k: (i32, ref/i32, uniq/((ref/i32) -> i32)) -> i32) -> i32 => 0

            func f() -> i32 => take(h)
            """,
            "UnprovenOriginContract_Kd h"
        },
        // x0i (invalid, SPEC 10.7, 8.10, 3.8): generic O, T written as (ref/i32, i32) -> i32; the implementation returns (ref/i32 during b, i32) -> i32.
        {
            "x0i",
            """
            func g<T>(k: (ref/i32, T) -> T) -> i32 => 0

            func h(b: ref/i32, u: (ref/i32 during b, i32) -> i32) -> (ref/i32 during b, i32) -> i32 => u@move

            func f() -> i32 => g<(ref/i32, i32) -> i32>(h)
            """,
            "UnprovenOriginContract_Kd h"
        },
        // x0v (valid, SPEC 10.7, 8.10): generic O, the valid twin: the implementation's nested Types keep their own per-call input.
        {
            "x0v",
            """
            func g<T>(k: (ref/i32, T) -> T) -> i32 => 0

            func h(b: ref/i32, u: (ref/i32, i32) -> i32) -> (ref/i32, i32) -> i32 => u@move

            func f() -> i32 => g<(ref/i32, i32) -> i32>(h)
            """,
            string.Empty
        },
        // m1i (invalid, SPEC 10.7, 8.10): a nested Type with its own per-call input and a fixed `during b` input as the result, required PC2, b at the outer slot 1.
        {
            "m1i",
            """
            func h(x: ref/i32, b: ref/i32, u: (ref/i32, ref/i32 during b) -> i32) -> (ref/i32, ref/i32 during b) -> i32 => u@move

            func f() -> i32
                let k: (ref/i32, ref/i32, (ref/i32, ref/i32) -> i32) -> (ref/i32, ref/i32) -> i32 = h
                return 0
            """,
            "UnprovenOriginContract_Kd h"
        },
        // m4v (valid, SPEC 10.7, 8.10): nested (i32, ref/i32 during b) -> i32 (no own per-call input), b at the outer slot 1 = its index, b fixed at c.
        {
            "m4v",
            """
            func h(x: ref/i32, b: ref/i32, u: (i32, ref/i32 during b) -> i32) -> i32 => 0

            func f(c: ref/i32) -> i32
                let k: (ref/i32, ref/i32 during c, (i32, ref/i32 during c) -> i32) -> i32 = h
                return 0
            """,
            string.Empty
        },
        // r1v (valid, SPEC 10.7, 10.5): a contextual Closure against a required signature with a nested uniq/PC.
        {
            "r1v",
            """
            func f() -> i32
                let k: (ref/i32, uniq/((ref/i32) -> i32)) -> i32 = func (a, w) => 0
                return 0
            """,
            string.Empty
        },
        // r2v (valid, SPEC 10.7, 8.10): a contextual Closure calling through its nested input.
        {
            "r2v",
            """
            func f() -> i32
                let k: (ref/i32, ref/((ref/i32) -> i32)) -> i32 = func (a, w) => w(a)
                return 0
            """,
            string.Empty
        },
        // r3v (valid, SPEC 10.7, 15.3.5): a written Closure with a nested uniq/PC parameter.
        {
            "r3v",
            """
            func f() -> i32
                let k: (ref/i32, uniq/((ref/i32) -> i32)) -> i32 = func (a: ref/i32, w: uniq/((ref/i32) -> i32)) => 0
                return 0
            """,
            string.Empty
        },
        // e0v (valid, SPEC 10.7, 10.8, 3.8): generic inference: T written PC, the implementation's nested input FX(b), no invariant layer.
        {
            "e0v",
            """
            func g<T>(k: (ref/i32, T) -> i32) -> i32 => 0

            func h(b: ref/i32, u: (ref/i32 during b) -> i32) -> i32 => 0

            func f() -> i32 => g<(ref/i32) -> i32>(h)
            """,
            string.Empty
        },
        // e1v (valid, SPEC 10.7, 10.8, 15.3.5): e0v under ref/.
        {
            "e1v",
            """
            func g<T>(k: (ref/i32, ref/T) -> i32) -> i32 => 0

            func h(b: ref/i32, u: ref/((ref/i32 during b) -> i32)) -> i32 => 0

            func f() -> i32 => g<(ref/i32) -> i32>(h)
            """,
            string.Empty
        },
        // b2v (valid, SPEC 10.7, 15.3.5): s0v with the required side's fixed Origin c at f's slot 1 (no slot coincidence on the required side).
        {
            "b2v",
            """
            func h(b: ref/i32, u: uniq/((ref/i32 during b) -> i32)) -> i32 => 0

            func f(x: i32, c: ref/i32) -> i32
                let k: (ref/i32 during c, uniq/((ref/i32 during c) -> i32)) -> i32 = h
                return 0
            """,
            string.Empty
        },
        // b3i (invalid, SPEC 10.7, 8.10, 3.8): the result FX(b) against PC with the outer per-call Origin at slot 1 (l3i without slot coincidence).
        {
            "b3i",
            """
            func h(x: i32, b: ref/i32, u: (ref/i32 during b) -> i32) -> (ref/i32 during b) -> i32 => u@move

            func f() -> i32
                let k: (i32, ref/i32, (ref/i32) -> i32) -> (ref/i32) -> i32 = h
                return 0
            """,
            "UnprovenOriginContract_Kd h"
        },
        // o0v (valid, SPEC 15.2.3, 15.3.4): Owned: a written Function Type with its own per-call input.
        {
            "o0v",
            """
            func need<T>(value: T) -> i32
                T is Owned
                return 1

            func f(k: (ref/i32) -> i32) -> i32 => need(k@move)
            """,
            string.Empty
        },
        // o0i (invalid, SPEC 15.2.3, 15.3.4): Owned: a written Function Type with a fixed input Origin c.
        {
            "o0i",
            """
            func need<T>(value: T) -> i32
                T is Owned
                return 1

            func f(c: ref/i32, k: (ref/i32 during c) -> i32) -> i32 => need(k@move)
            """,
            "UnprovenConstraint_Kd need(k@move)"
        },
        // o1v (valid, SPEC 15.2.3, 15.3.4, 3.8): Owned: a generic struct's Function Type field at an instance (T := i32), which keeps its binder.
        {
            "o1v",
            """
            func need<T>(value: T) -> i32
                T is Owned
                return 1

            struct S<T>
                public let call: (ref/i32, T) -> i32

            func f(s: S<i32>) -> i32 => need(s.call@move)
            """,
            string.Empty
        },
        // o1i (invalid, SPEC 15.2.3, 15.3.4, 3.8): Owned: the same field at T := ref/i32 during c, a fixed Origin beside its own per-call input.
        {
            "o1i",
            """
            func need<T>(value: T) -> i32
                T is Owned
                return 1

            struct S<T>
                public let call: (ref/i32, T) -> i32

            func f(c: ref/i32, s: S<ref/i32 during c>) -> i32 => need(s.call@move)
            """,
            "UnprovenConstraint_Kd need(s.call@move)"
        },
        // o2v (valid, SPEC 15.2.3, 15.3.4, 10.8): Owned: a generic function's Function Type parameter under the premise T is Owned.
        {
            "o2v",
            """
            func need<T>(value: T) -> i32
                T is Owned
                return 1

            func g<T>(k: (ref/i32, T) -> i32) -> i32
                T is Owned
                return need(k@move)

            func h(a: ref/i32, x: i32) -> i32 => 0

            func f() -> i32 => g<i32>(h)
            """,
            string.Empty
        },
        // o3v (valid, SPEC 15.2.3, 15.3.4): Owned: a Function Type with a static fixed Origin, in a Tuple.
        {
            "o3v",
            """
            func need<T>(value: T) -> i32
                T is Owned
                return 1

            func f(k: (ref/i32, ref/i32 during static) -> i32) -> i32 => need((k@move, 1))
            """,
            string.Empty
        },
        // n3j (invalid, SPEC 10.7, 8.10, 3.8; PLAN G913): n3i with the outer per-call Origin at slot 1 (no slot coincidence: the collector descends).
        {
            "n3j",
            """
            func h(x: i32, b: ref/i32, u: ((((ref/i32 during b) -> i32) -> i32) -> i32) -> i32) -> i32 => 0

            func f() -> i32
                let k: (i32, ref/i32, ((((ref/i32) -> i32) -> i32) -> i32) -> i32) -> i32 = h
                return 0
            """,
            "UnprovenOriginContract_Kd h"
        },
        // n0j (valid, SPEC 10.7, 8.10, 3.8; PLAN G913): n0i with the outer per-call Origin at slot 1.
        {
            "n0j",
            """
            func h(x: i32, b: ref/i32, u: (((ref/i32 during b) -> i32) -> i32) -> i32) -> i32 => 0

            func f() -> i32
                let k: (i32, ref/i32, (((ref/i32) -> i32) -> i32) -> i32) -> i32 = h
                return 0
            """,
            string.Empty
        },
        // t02i (invalid, SPEC 10.7, 3.8; PLAN G913): the input (ref/i32, ref/i32 during b) -> i32 holds against (ref/i32, ref/i32) -> i32, the same result does not, b at slot 0 (the record names the result's 2nd parameter).
        {
            "t02i",
            """
            func h(b: ref/i32, u: (ref/i32, ref/i32 during b) -> i32) -> (ref/i32, ref/i32 during b) -> i32 => u@move

            func f() -> i32
                let k: (ref/i32, (ref/i32, ref/i32) -> i32) -> (ref/i32, ref/i32) -> i32 = h
                return 0
            """,
            "UnprovenOriginContract_Kd h"
        },
        // t03i (invalid, SPEC 10.7, 3.8; PLAN G913): t02i with (ref/i32 during b, ref/i32) -> i32 and b at slot 1 (the record names the result's 1st parameter).
        {
            "t03i",
            """
            func h(x: ref/i32, b: ref/i32, u: (ref/i32 during b, ref/i32) -> i32) -> (ref/i32 during b, ref/i32) -> i32 => u@move

            func f() -> i32
                let k: (ref/i32, ref/i32, (ref/i32, ref/i32) -> i32) -> (ref/i32, ref/i32) -> i32 = h
                return 0
            """,
            "UnprovenOriginContract_Kd h"
        },
        // t12v (valid, SPEC 10.7, 3.8, 15.2.3; PLAN G913): the required ((ref/i32 during static, ref/i32) -> i32) -> i32 against ((ref/i32 during b, ref/i32) -> i32) -> i32, b at slot 0: `static` outlives b's Origin.
        {
            "t12v",
            """
            func h(b: ref/i32, u: ((ref/i32 during b, ref/i32) -> i32) -> i32) -> i32 => 0

            func f() -> i32
                let k: (ref/i32, ((ref/i32 during static, ref/i32) -> i32) -> i32) -> i32 = h
                return 0
            """,
            string.Empty
        },
        // ob2v (valid, SPEC 10.7, 3.8, 15.3.7; the owner's O-348 (a)): b between d and c (`d outlives b`, `b outlives c`) under `origin d outlives c`: a choice exists, so the conversion holds.
        {
            "ob2v",
            """
            func h(b: ref/i32, u: (ref/i32 during b) -> i32) -> i32 => 0

            func f(c: ref/i32, d: ref/i32) -> i32
                origin d outlives c
                let k: (ref/i32 during d, (ref/i32 during c) -> i32) -> i32 = h
                return 0
            """,
            string.Empty
        },
        // ob1v (valid, SPEC 10.7, 3.8, 15.3.7): ob2v with the result `ref/i32 during b` at `ref/i32 during c`.
        {
            "ob1v",
            """
            func h(b: ref/i32, u: (ref/i32 during b) -> i32) -> ref/i32 during b => b

            func f(c: ref/i32, d: ref/i32) -> i32
                origin d outlives c
                let k: (ref/i32 during d, (ref/i32 during c) -> i32) -> ref/i32 during c = h
                return 0
            """,
            string.Empty
        },
        // ob2r (valid, SPEC 7.7.4, 10.7, 15.3.7): ob2v's h returned as f's result.
        {
            "ob2r",
            """
            func h(b: ref/i32, u: (ref/i32 during b) -> i32) -> i32 => 0

            func f(c: ref/i32, d: ref/i32) -> (ref/i32 during d, (ref/i32 during c) -> i32) -> i32
                origin d outlives c
                return h
            """,
            string.Empty
        },
        // ob4v (valid, SPEC 10.7, 3.8, 15.3.7): ob2v with the nested input three Function levels deep.
        {
            "ob4v",
            """
            func h(b: ref/i32, u: (((ref/i32 during b) -> i32) -> i32) -> i32) -> i32 => 0

            func f(c: ref/i32, d: ref/i32) -> i32
                origin d outlives c
                let k: (ref/i32 during d, (((ref/i32 during c) -> i32) -> i32) -> i32) -> i32 = h
                return 0
            """,
            string.Empty
        },
        // ob2h (valid, SPEC 10.7, 3.8, 15.3.7): ob2v with b at h's slot 1 and c at f's slot 1.
        {
            "ob2h",
            """
            func h(x: i32, b: ref/i32, u: (ref/i32 during b) -> i32) -> i32 => 0

            func f(d: ref/i32, c: ref/i32) -> i32
                origin d outlives c
                let k: (i32, ref/i32 during d, (ref/i32 during c) -> i32) -> i32 = h
                return 0
            """,
            string.Empty
        },
        // ob2a (valid, SPEC 7.7.4, 10.7, 15.3.7): ob2v's h passed as an argument of that Function Type.
        {
            "ob2a",
            """
            func h(b: ref/i32, u: (ref/i32 during b) -> i32) -> i32 => 0

            func take(c: ref/i32, d: ref/i32, k: (ref/i32 during d, (ref/i32 during c) -> i32) -> i32) -> i32
                origin d outlives c
                return 0

            func f(c: ref/i32, d: ref/i32) -> i32
                origin d outlives c
                return take(c, d, h)
            """,
            string.Empty
        },
        // ob2c (valid, SPEC 15.6.4, 10.7): ob2v as a direct call: b := d.
        {
            "ob2c",
            """
            func h(b: ref/i32, u: (ref/i32 during b) -> i32) -> i32 => 0

            func f(c: ref/i32, d: ref/i32, g: (ref/i32 during c) -> i32) -> i32
                origin d outlives c
                return h(d, g@move)
            """,
            string.Empty
        },
        // ob2i (invalid, SPEC 10.7, 3.8): ob2v without `origin d outlives c` (the record: the 2nd parameter requires d outlives c).
        {
            "ob2i",
            """
            func h(b: ref/i32, u: (ref/i32 during b) -> i32) -> i32 => 0

            func f(c: ref/i32, d: ref/i32) -> i32
                let k: (ref/i32 during d, (ref/i32 during c) -> i32) -> i32 = h
                return 0
            """,
            "UnprovenOriginContract_Kd h"
        },
        // t11x (valid, SPEC 10.7, 3.8): a result Function Type's input at `static`: both of b's bounds are upper bounds, so b takes the first input's Origin (PLAN G913's t11v).
        {
            "t11x",
            """
            func h(b: ref/i32, u: i32) -> (ref/i32 during b) -> i32 => $abort("no")

            func f() -> i32
                let k: (ref/i32, i32) -> (ref/i32 during static) -> i32 = h
                return 0
            """,
            string.Empty
        },
        // t11v (valid, SPEC 10.7, 3.8, 15.2.3): t02i's shape with (ref/i32 during b, ref/i32) -> i32 and the required result (ref/i32 during static, ref/i32) -> i32.
        {
            "t11v",
            """
            func h(b: ref/i32, u: (ref/i32 during b, ref/i32) -> i32) -> (ref/i32 during b, ref/i32) -> i32 => u@move

            func f() -> i32
                let k: (ref/i32, (ref/i32, ref/i32) -> i32) -> (ref/i32 during static, ref/i32) -> i32 = h
                return 0
            """,
            string.Empty
        },
        // rv1v (valid, SPEC 10.7, 3.8, 15.3.7; the owner's O-348 (a), O-350 (a)): upper bounds d and e (`d outlives e`), lower bound c (`e outlives c`): the meet of the upper bounds is a choice.
        {
            "rv1v",
            """
            func h(b: ref/i32, x: ref/i32 during b, u: (ref/i32 during b) -> i32) -> i32 => 0

            func f(c: ref/i32, d: ref/i32, e: ref/i32) -> i32
                origin d outlives e
                origin e outlives c
                let k: (ref/i32 during d, ref/i32 during e, (ref/i32 during c) -> i32) -> i32 = h
                return 0
            """,
            string.Empty
        },
        // rv2v (valid, SPEC 10.7, 3.8, 15.3.7): rv1v with k's first two inputs swapped: the same verdict, whatever the order.
        {
            "rv2v",
            """
            func h(b: ref/i32, x: ref/i32 during b, u: (ref/i32 during b) -> i32) -> i32 => 0

            func f(c: ref/i32, d: ref/i32, e: ref/i32) -> i32
                origin d outlives e
                origin e outlives c
                let k: (ref/i32 during e, ref/i32 during d, (ref/i32 during c) -> i32) -> i32 = h
                return 0
            """,
            string.Empty
        },
        // rv3v (valid, SPEC 10.7, 3.8, 15.3.7): incomparable upper bounds d and e, both outliving the lower bound c.
        {
            "rv3v",
            """
            func h(b: ref/i32, x: ref/i32 during b, u: (ref/i32 during b) -> i32) -> i32 => 0

            func f(c: ref/i32, d: ref/i32, e: ref/i32) -> i32
                origin d outlives c
                origin e outlives c
                let k: (ref/i32 during d, ref/i32 during e, (ref/i32 during c) -> i32) -> i32 = h
                return 0
            """,
            string.Empty
        },
        // rv5i (invalid, SPEC 10.7, 3.8, 15.3.6): rv3v without `origin e outlives c`: no Origin under d and e and over c (the record: the 3rd parameter's bound).
        {
            "rv5i",
            """
            func h(b: ref/i32, x: ref/i32 during b, u: (ref/i32 during b) -> i32) -> i32 => 0

            func f(c: ref/i32, d: ref/i32, e: ref/i32) -> i32
                origin d outlives c
                let k: (ref/i32 during d, ref/i32 during e, (ref/i32 during c) -> i32) -> i32 = h
                return 0
            """,
            "UnprovenOriginContract_Kd h"
        },
        // rv10v (valid, SPEC 10.8, 10.5.2, 10.7, 15.3.7): rv1v's Types at a generic call's argument.
        {
            "rv10v",
            """
            func h(b: ref/i32, x: ref/i32 during b, u: (ref/i32 during b) -> i32) -> i32 => 0

            func take<T>(c: ref/i32, d: ref/i32, e: ref/i32, k: (ref/i32 during d, ref/i32 during e, (ref/i32 during c) -> i32) -> T) -> i32
                origin d outlives e
                origin e outlives c
                return 0

            func f(c: ref/i32, d: ref/i32, e: ref/i32) -> i32
                origin d outlives e
                origin e outlives c
                return take(c, d, e, h)
            """,
            string.Empty
        },
        // rv18v (valid, SPEC 10.7, 3.8, 15.3.7): two lower bounds, c (u's input) and d (the result), no upper bound, `d outlives c`: the strongest lower bound d.
        {
            "rv18v",
            """
            func h(u: (ref/i32 during b) -> i32) -> ref/i32 during b => $abort("no")

            func f(c: ref/i32, d: ref/i32) -> i32
                origin d outlives c
                let k: ((ref/i32 during c) -> i32) -> ref/i32 during d = h
                return 0
            """,
            string.Empty
        },
        // rv18u (unsettled: SPEC 15.3.6 "no candidate" against 15.3.7 with b := static): rv18v without the clause: no lower bound outlives the other, so b has no representative; the row pins the failing pair's record.
        {
            "rv18u",
            """
            func h(u: (ref/i32 during b) -> i32) -> ref/i32 during b => $abort("no")

            func f(c: ref/i32, d: ref/i32) -> i32
                let k: ((ref/i32 during c) -> i32) -> ref/i32 during d = h
                return 0
            """,
            "UnprovenOriginContract_Kd h"
        },
        // rv14u (unsettled, as rv18u): an Origin named only by the result at two incomparable Origins.
        {
            "rv14u",
            """
            func h(x: i32) -> (ref/i32 during b, ref/i32 during b) => $abort("no")

            func f(c: ref/i32, d: ref/i32) -> i32
                let k: (i32) -> (ref/i32 during c, ref/i32 during d) = h
                return 0
            """,
            "UnprovenOriginContract_Kd h"
        },
        // rv17v (valid, SPEC 15.3.6, 15.6.5): rv14u's h called: b has no candidate, so in a body it is a local region whose chains are not Refuted.
        {
            "rv17v",
            """
            func h(x: i32) -> (ref/i32 during b, ref/i32 during b) => $abort("no")

            func f(c: ref/i32, d: ref/i32) -> i32
                let r: (ref/i32 during c, ref/i32 during d) = h(1)
                return 0
            """,
            string.Empty
        },
        // mo3a (valid, SPEC 15.3.7, 15.2.2; O-350 (a)): three incomparable upper bounds d, e, g, each outliving the lower bound c: their meet.
        {
            "mo3a",
            """
            func h(b: ref/i32, x: ref/i32 during b, y: ref/i32 during b, u: (ref/i32 during b) -> i32) -> i32 => 0

            func f(c: ref/i32, d: ref/i32, e: ref/i32, g: ref/i32) -> i32
                origin d outlives c
                origin e outlives c
                origin g outlives c
                let k: (ref/i32 during d, ref/i32 during e, ref/i32 during g, (ref/i32 during c) -> i32) -> i32 = h
                return 0
            """,
            string.Empty
        },
        // mo3b (valid, SPEC 15.3.7): mo3a with k's inputs written g, d, e.
        {
            "mo3b",
            """
            func h(b: ref/i32, x: ref/i32 during b, y: ref/i32 during b, u: (ref/i32 during b) -> i32) -> i32 => 0

            func f(c: ref/i32, d: ref/i32, e: ref/i32, g: ref/i32) -> i32
                origin d outlives c
                origin e outlives c
                origin g outlives c
                let k: (ref/i32 during g, ref/i32 during d, ref/i32 during e, (ref/i32 during c) -> i32) -> i32 = h
                return 0
            """,
            string.Empty
        },
        // mo3c (valid, SPEC 15.3.7): mo3a with the nested input first in h and k.
        {
            "mo3c",
            """
            func h(u: (ref/i32 during b) -> i32, b: ref/i32, x: ref/i32 during b, y: ref/i32 during b) -> i32 => 0

            func f(c: ref/i32, d: ref/i32, e: ref/i32, g: ref/i32) -> i32
                origin d outlives c
                origin e outlives c
                origin g outlives c
                let k: ((ref/i32 during c) -> i32, ref/i32 during d, ref/i32 during e, ref/i32 during g) -> i32 = h
                return 0
            """,
            string.Empty
        },
        // mo3i (invalid, SPEC 15.3.7): mo3a without `origin g outlives c` (the record: the 4th parameter requires (d and e and g) outlives c).
        {
            "mo3i",
            """
            func h(b: ref/i32, x: ref/i32 during b, y: ref/i32 during b, u: (ref/i32 during b) -> i32) -> i32 => 0

            func f(c: ref/i32, d: ref/i32, e: ref/i32, g: ref/i32) -> i32
                origin d outlives c
                origin e outlives c
                let k: (ref/i32 during d, ref/i32 during e, ref/i32 during g, (ref/i32 during c) -> i32) -> i32 = h
                return 0
            """,
            "UnprovenOriginContract_Kd h"
        },
        // mo2s (valid, SPEC 15.3.7): rv3v with h's inputs swapped.
        {
            "mo2s",
            """
            func h(x: ref/i32 during b, b: ref/i32, u: (ref/i32 during b) -> i32) -> i32 => 0

            func f(c: ref/i32, d: ref/i32, e: ref/i32) -> i32
                origin d outlives c
                origin e outlives c
                let k: (ref/i32 during d, ref/i32 during e, (ref/i32 during c) -> i32) -> i32 = h
                return 0
            """,
            string.Empty
        },
        // meq1 (valid, SPEC 15.3.7, 15.3.5): an equality partner c (`uniq/`) beside the upper bounds d and e, each outliving c.
        {
            "meq1",
            """
            func h(b: ref/i32, x: ref/i32 during b, u: uniq/((ref/i32 during b) -> i32)) -> i32 => 0

            func f(c: ref/i32, d: ref/i32, e: ref/i32) -> i32
                origin d outlives c
                origin e outlives c
                let k: (ref/i32 during d, ref/i32 during e, uniq/((ref/i32 during c) -> i32)) -> i32 = h
                return 0
            """,
            string.Empty
        },
        // meq2 (valid, SPEC 15.3.7): meq1 with the `uniq/` input first.
        {
            "meq2",
            """
            func h(u: uniq/((ref/i32 during b) -> i32), b: ref/i32, x: ref/i32 during b) -> i32 => 0

            func f(c: ref/i32, d: ref/i32, e: ref/i32) -> i32
                origin d outlives c
                origin e outlives c
                let k: (uniq/((ref/i32 during c) -> i32), ref/i32 during d, ref/i32 during e) -> i32 = h
                return 0
            """,
            string.Empty
        },
        // meqi (invalid, SPEC 15.3.7): meq1 without `origin e outlives c` (the record: the 2nd parameter requires e outlives c).
        {
            "meqi",
            """
            func h(b: ref/i32, x: ref/i32 during b, u: uniq/((ref/i32 during b) -> i32)) -> i32 => 0

            func f(c: ref/i32, d: ref/i32, e: ref/i32) -> i32
                origin d outlives c
                let k: (ref/i32 during d, ref/i32 during e, uniq/((ref/i32 during c) -> i32)) -> i32 = h
                return 0
            """,
            "UnprovenOriginContract_Kd h"
        },
        // rv19v (valid, SPEC 10.7, 3.8, 15.3.7; O-348 (a)): b introduced in x's meet `(b and e)`, lower bounds c (u) and d (w), `d outlives c`: the strongest lower bound d.
        {
            "rv19v",
            """
            func h(e: ref/i32, x: ref/i32 during (b and e), u: (ref/i32 during b) -> i32, w: (ref/i32 during b) -> i32) -> i32 => 0

            func f(c: ref/i32, d: ref/i32, g: ref/i32) -> i32
                origin d outlives c
                let k: (ref/i32 during g, ref/i32 during g, (ref/i32 during c) -> i32, (ref/i32 during d) -> i32) -> i32 = h
                return 0
            """,
            string.Empty
        },
        // rv19u (unsettled: SPEC 15.3.6 "no candidate" against 15.3.7 with b := static): rv19v without the clause: b, open inside the meet, fails at its incomparable lower pair (never InternalInvariant_Kd).
        {
            "rv19u",
            """
            func h(e: ref/i32, x: ref/i32 during (b and e), u: (ref/i32 during b) -> i32, w: (ref/i32 during b) -> i32) -> i32 => 0

            func f(c: ref/i32, d: ref/i32, g: ref/i32) -> i32
                let k: (ref/i32 during g, ref/i32 during g, (ref/i32 during c) -> i32, (ref/i32 during d) -> i32) -> i32 = h
                return 0
            """,
            "UnprovenOriginContract_Kd h"
        },
        // n4j (invalid, SPEC 10.7, 8.10, 3.8; PLAN G913): n4i with b at slot 1.
        {
            "n4j",
            """
            func h(x: i32, b: ref/i32, u: (((ref/i32 during b) -> i32) -> i32) -> i32) -> (((ref/i32 during b) -> i32) -> i32) -> i32 => u@move

            func f() -> i32
                let k: (i32, ref/i32, (((ref/i32) -> i32) -> i32) -> i32) -> (((ref/i32) -> i32) -> i32) -> i32 = h
                return 0
            """,
            "UnprovenOriginContract_Kd h"
        },
        // b0v (valid, SPEC 10.7, 3.8, 8.10; PLAN G913): l0v with the outer per-call Origin at slot 1 (the nested fixed input at index 0: no slot coincidence).
        {
            "b0v",
            """
            func h(x: i32, b: ref/i32, u: (ref/i32 during b) -> i32) -> i32 => 0

            func f() -> i32
                let k: (i32, ref/i32, (ref/i32) -> i32) -> i32 = h
                return 0
            """,
            string.Empty
        },
        // b1v (valid, SPEC 10.7, 3.8, 8.10; PLAN G913): b0v under ref/.
        {
            "b1v",
            """
            func h(x: i32, b: ref/i32, u: ref/((ref/i32 during b) -> i32)) -> i32 => 0

            func f() -> i32
                let k: (i32, ref/i32, ref/((ref/i32) -> i32)) -> i32 = h
                return 0
            """,
            string.Empty
        },
        // m0v (valid, SPEC 10.7, 15.3.5, 8.10; PLAN G913): a nested Function Type with its own per-call input AND a fixed during b input, uniq/, b fixed at c.
        {
            "m0v",
            """
            func h(x: ref/i32, b: ref/i32, u: uniq/((ref/i32, ref/i32 during b) -> i32)) -> i32 => 0

            func f(c: ref/i32) -> i32
                let k: (ref/i32, ref/i32 during c, uniq/((ref/i32, ref/i32 during c) -> i32)) -> i32 = h
                return 0
            """,
            string.Empty
        },
        // m1v (valid, SPEC 10.7, 8.10; PLAN G913): MX(b) as the result, no invariant layer, b fixed at c.
        {
            "m1v",
            """
            func h(x: ref/i32, b: ref/i32, u: (ref/i32, ref/i32 during b) -> i32) -> (ref/i32, ref/i32 during b) -> i32 => u@move

            func f(c: ref/i32) -> i32
                let k: (ref/i32, ref/i32 during c, (ref/i32, ref/i32 during c) -> i32) -> (ref/i32, ref/i32 during c) -> i32 = h
                return 0
            """,
            string.Empty
        },
        // m2v (valid, SPEC 10.7, 8.10; PLAN G913): MX-like nested Type, own input at 0, fixed during b at 1, b at the outer slot 0 (index mismatch), b fixed at c, no invariant layer.
        {
            "m2v",
            """
            func h(b: ref/i32, x: ref/i32, u: (ref/i32, ref/i32 during b) -> i32) -> i32 => 0

            func f(c: ref/i32) -> i32
                let k: (ref/i32 during c, ref/i32, (ref/i32, ref/i32 during c) -> i32) -> i32 = h
                return 0
            """,
            string.Empty
        },
        // m3v (valid, SPEC 10.7, 8.10; PLAN G913): nested (ref/i32 during b, ref/i32) -> i32 (fixed at 0, own at 1), b at the outer slot 1, b fixed at c.
        {
            "m3v",
            """
            func h(x: ref/i32, b: ref/i32, u: (ref/i32 during b, ref/i32) -> i32) -> i32 => 0

            func f(c: ref/i32) -> i32
                let k: (ref/i32, ref/i32 during c, (ref/i32 during c, ref/i32) -> i32) -> i32 = h
                return 0
            """,
            string.Empty
        },
        // s5v (valid, SPEC 10.7, 15.3.5; PLAN G913): two levels, the valid twin at c.
        {
            "s5v",
            """
            func h(b: ref/i32, u: uniq/((uniq/((ref/i32 during b) -> i32)) -> i32)) -> i32 => 0

            func f(c: ref/i32) -> i32
                let k: (ref/i32 during c, uniq/((uniq/((ref/i32 during c) -> i32)) -> i32)) -> i32 = h
                return 0
            """,
            string.Empty
        },
        // q1i0 (invalid, SPEC 10.7, 8.10, 3.8; PLAN G913): parameter, d = 1, b at slot 0: u: (FX(b)) -> i32 against (PC) -> i32.
        {
            "q1i0",
            """
            func h(b: ref/i32, u: ((ref/i32 during b) -> i32) -> i32) -> i32 => 0

            func f() -> i32
                let k: (ref/i32, ((ref/i32) -> i32) -> i32) -> i32 = h
                return 0
            """,
            "UnprovenOriginContract_Kd h"
        },
        // q1i1 (invalid, SPEC 10.7, 8.10, 3.8; PLAN G913): q1i0 with b at slot 1.
        {
            "q1i1",
            """
            func h(x: i32, b: ref/i32, u: ((ref/i32 during b) -> i32) -> i32) -> i32 => 0

            func f() -> i32
                let k: (i32, ref/i32, ((ref/i32) -> i32) -> i32) -> i32 = h
                return 0
            """,
            "UnprovenOriginContract_Kd h"
        },
        // q1v1 (valid, SPEC 10.7, 3.8; PLAN G913): q1i1 with both sides fixed at c (b := c).
        {
            "q1v1",
            """
            func h(x: i32, b: ref/i32, u: ((ref/i32 during b) -> i32) -> i32) -> i32 => 0

            func f(c: ref/i32) -> i32
                let k: (i32, ref/i32 during c, ((ref/i32 during c) -> i32) -> i32) -> i32 = h
                return 0
            """,
            string.Empty
        },
        // q3v1 (valid, SPEC 10.7, 3.8; PLAN G913): n3j with both sides fixed at c.
        {
            "q3v1",
            """
            func h(x: i32, b: ref/i32, u: ((((ref/i32 during b) -> i32) -> i32) -> i32) -> i32) -> i32 => 0

            func f(c: ref/i32) -> i32
                let k: (i32, ref/i32 during c, ((((ref/i32 during c) -> i32) -> i32) -> i32) -> i32) -> i32 = h
                return 0
            """,
            string.Empty
        },
        // q4v1 (valid, SPEC 10.7, 3.8; PLAN G913): n4j (result d = 2, parameter d = 2) with both sides fixed at c.
        {
            "q4v1",
            """
            func h(x: i32, b: ref/i32, u: (((ref/i32 during b) -> i32) -> i32) -> i32) -> (((ref/i32 during b) -> i32) -> i32) -> i32 => u@move

            func f(c: ref/i32) -> i32
                let k: (i32, ref/i32 during c, (((ref/i32 during c) -> i32) -> i32) -> i32) -> (((ref/i32 during c) -> i32) -> i32) -> i32 = h
                return 0
            """,
            string.Empty
        },
        // q6i (invalid, SPEC 10.7, 3.8, 8.10; PLAN G913): the reverse order: h's nested input is its own (u: PC), O's fixed (FX(c)), d = 0, c at f's slot 0.
        {
            "q6i",
            """
            func h(b: ref/i32, u: (ref/i32) -> i32) -> i32 => 0

            func f(c: ref/i32) -> i32
                let k: (ref/i32 during c, (ref/i32 during c) -> i32) -> i32 = h
                return 0
            """,
            "UnprovenOriginContract_Kd h"
        },
        // q6j (invalid, SPEC 10.7, 3.8, 8.10; PLAN G913): q6i with c at f's slot 1.
        {
            "q6j",
            """
            func h(b: ref/i32, u: (ref/i32) -> i32) -> i32 => 0

            func f(x: i32, c: ref/i32) -> i32
                let k: (ref/i32 during c, (ref/i32 during c) -> i32) -> i32 = h
                return 0
            """,
            "UnprovenOriginContract_Kd h"
        },
        // q6v (valid, SPEC 10.7, 3.8, 8.10; PLAN G913): the reverse order at d = 1: u: (PC) -> i32 against (FX(c)) -> i32, c at f's slot 0.
        {
            "q6v",
            """
            func h(b: ref/i32, u: ((ref/i32) -> i32) -> i32) -> i32 => 0

            func f(c: ref/i32) -> i32
                let k: (ref/i32 during c, ((ref/i32 during c) -> i32) -> i32) -> i32 = h
                return 0
            """,
            string.Empty
        },
        // q6w (valid, SPEC 10.7, 3.8, 8.10; PLAN G913): q6v with c at f's slot 1.
        {
            "q6w",
            """
            func h(b: ref/i32, u: ((ref/i32) -> i32) -> i32) -> i32 => 0

            func f(x: i32, c: ref/i32) -> i32
                let k: (ref/i32 during c, ((ref/i32 during c) -> i32) -> i32) -> i32 = h
                return 0
            """,
            string.Empty
        },
        // q7i (invalid, SPEC 15.6.4, 10.7, 3.8; PLAN G913): a direct call h(1, c, k@move), h's u at d = 3 with b at slot 1, k's Type the PC form.
        {
            "q7i",
            """
            func h(x: i32, b: ref/i32, u: ((((ref/i32 during b) -> i32) -> i32) -> i32) -> i32) -> i32 => 0

            func f(c: ref/i32, k: ((((ref/i32) -> i32) -> i32) -> i32) -> i32) -> i32 => h(1, c, k@move)
            """,
            "UnprovenOriginContract_Kd k@move"
        },
        // q7v (valid, SPEC 15.6.4, 10.7, 3.8; PLAN G913): the same call at d = 2.
        {
            "q7v",
            """
            func h(x: i32, b: ref/i32, u: (((ref/i32 during b) -> i32) -> i32) -> i32) -> i32 => 0

            func f(c: ref/i32, k: (((ref/i32) -> i32) -> i32) -> i32) -> i32 => h(1, c, k@move)
            """,
            string.Empty
        },
        // q8v (valid, SPEC 10.8, 10.7, 3.8; PLAN G913): generic g<T>(k: (i32, ref/i32, T) -> i32), T written PC, given h with u: FX(b), b at slot 1 (e0v at slot 1).
        {
            "q8v",
            """
            func g<T>(k: (i32, ref/i32, T) -> i32) -> i32 => 0

            func h(x: i32, b: ref/i32, u: (ref/i32 during b) -> i32) -> i32 => 0

            func f() -> i32 => g<(ref/i32) -> i32>(h)
            """,
            string.Empty
        },
        // ra2v (valid, SPEC 10.7, 3.8, 8.10; PLAN G913): a mixed nested Type MX(b) = (ref/i32, ref/i32 during b) -> i32 at d = 2, b at slot 0: its own per-call input beside the solved Origin.
        {
            "ra2v",
            """
            func h(b: ref/i32, u: (((ref/i32, ref/i32 during b) -> i32) -> i32) -> i32) -> i32 => 0

            func f() -> i32
                let k: (ref/i32, (((ref/i32, ref/i32) -> i32) -> i32) -> i32) -> i32 = h
                return 0
            """,
            string.Empty
        },
        // rm0w (valid, SPEC 15.4, 10.7, 3.8; PLAN G913): a result meet holding a nested own per-call Origin and the solved one: u: (ref/i32, ref/i32 during b) -> ref/i32, b at slot 1.
        {
            "rm0w",
            """
            func h(x: i32, b: ref/i32, u: (ref/i32, ref/i32 during b) -> ref/i32) -> i32 => 0

            func f() -> i32
                let k: (i32, ref/i32, (ref/i32, ref/i32) -> ref/i32) -> i32 = h
                return 0
            """,
            string.Empty
        },
        // rg1j (invalid, SPEC 10.7, 8.10, 3.8, 10.8; PLAN G913): q1i1 as a generic implementation h<T>(x: T, ...) (T := i32).
        {
            "rg1j",
            """
            func h<T>(x: T, b: ref/i32, u: ((ref/i32 during b) -> i32) -> i32) -> i32 => 0

            func f() -> i32
                let k: (i32, ref/i32, ((ref/i32) -> i32) -> i32) -> i32 = h
                return 0
            """,
            "UnprovenOriginContract_Kd h"
        },
        // rg2w (valid, SPEC 10.7, 8.10, 3.8, 10.8; PLAN G913): rg1j at d = 2.
        {
            "rg2w",
            """
            func h<T>(x: T, b: ref/i32, u: (((ref/i32 during b) -> i32) -> i32) -> i32) -> i32 => 0

            func f() -> i32
                let k: (i32, ref/i32, (((ref/i32) -> i32) -> i32) -> i32) -> i32 = h
                return 0
            """,
            string.Empty
        },
        // rg3j (invalid, SPEC 10.7, 8.10, 3.8, 10.8; PLAN G913): n3j as a generic implementation, the nested Type over ref/T (T := i32).
        {
            "rg3j",
            """
            func h<T>(x: i32, b: ref/T, u: ((((ref/T during b) -> i32) -> i32) -> i32) -> i32) -> i32 => 0

            func f() -> i32
                let k: (i32, ref/i32, ((((ref/i32) -> i32) -> i32) -> i32) -> i32) -> i32 = h
                return 0
            """,
            "UnprovenOriginContract_Kd h"
        },
        // ru4v (valid, SPEC 15.3.4, 10.7, 3.8; PLAN G913): o introduced by the result and named inside a nested Type at d = 2: bounded only at the result (o := c).
        {
            "ru4v",
            """
            func h(u: (((ref/i32 during o) -> i32) -> i32) -> i32) -> ref/i32 during o => $abort("no")

            func f(c: ref/i32) -> i32
                let k: ((((ref/i32) -> i32) -> i32) -> i32) -> ref/i32 during c = h
                return 0
            """,
            string.Empty
        },
        // call-i (invalid, SPEC 15.3.4, 15.6.4; PLAN G2243): a value call reads its parameter at its argument's Origin, and the nested signature that the same syntax formed keeps its own per-call Origin.
        {
            "call-i",
            """
            func mk<U>(x: U) -> ((ref/U) -> ref/i32) => mk(x@move)

            func f(b: ref/i32, g: (ref/i32) -> ref/i32 during b)
                let h = mk((mk(0), b))
                let t = (g@move, b)
                let r = h(t@ref)
            """,
            "UnprovenOriginContract_Kd t@ref"
        },
        // call-v (valid, SPEC 15.3.4, 15.6.4; PLAN G2243): call-i given the nested signature's own form.
        {
            "call-v",
            """
            func mk<U>(x: U) -> ((ref/U) -> ref/i32) => mk(x@move)

            func f(b: ref/i32, g: (ref/i32) -> ref/i32)
                let h = mk((mk(0), b))
                let t = (g@move, b)
                let r = h(t@ref)
            """,
            string.Empty
        },
        // arg-v (valid, SPEC 3.8, 15.3.4; PLAN G2243): the identical argument, the nested signature one contravariant step deeper.
        {
            "arg-v",
            """
            func mk<U>(x: U) -> ((ref/U) -> ref/i32) => mk(x@move)

            func take<V>(x: V) -> ((V) -> i32) => take(x@move)

            func f(b: ref/i32)
                let h = mk((take(mk(0)), b))
                let t = (take(mk(0)), b)
                let r = h(t@ref)
            """,
            string.Empty
        },
        // res-i (invalid, SPEC 15.3.4, 15.6.4; PLAN G2243): a value call's result: the callable in it takes the nested signature, not its image at this call.
        {
            "res-i",
            """
            func mk<U, R>(x: U, y: R) -> ((ref/U) -> (R, ref/i32)) => mk(x@move, y@move)

            func take<V>(x: V) -> ((V) -> i32) => take(x@move)

            func f(b: ref/i32, g: (ref/i32) -> (i32, ref/i32 during b)) -> i32
                let h = mk(0, take(mk(0, 0)))
                let s = h(b)
                return s.0(g@move)
            """,
            "UnprovenOriginContract_Kd g@move"
        },
        // res-v (valid, SPEC 15.3.4, 15.6.4; PLAN G2243): a value call's result that is a signature of the callee's syntax, at that Type written again.
        {
            "res-v",
            """
            func mk<U>(x: U) -> ((ref/i32) -> U) => mk(x@move)

            func f(p: ref/i32)
                let h = mk(mk(0))
                let r: (ref/i32) -> i32 = h(p)
            """,
            string.Empty
        },
        // lit-i (invalid, SPEC 10.5, 15.6.4; PLAN G2243): an expected Type restated over an anonymous function: its parameter's nested signature keeps its own.
        {
            "lit-i",
            """
            contract Fn
                associate T0

            struct W<U, V>
                Self is Fn
                associate Fn.T0 is (ref/U, V) -> Option<ref/i32>

            func g(x: ref/i32, z: (ref/i32 during m, i32)) -> Option<ref/i32 during m> => .None

            func f(b: ref/i32)
                let h: W<((W<i32, (ref/i32 during b, i32)>.(Fn).T0) -> i32, (ref/i32 during b, i32)), i32>.(Fn).T0 = func [] (p, i)
                    let r = p.0(g)
                    return .None
            """,
            "UnprovenOriginContract_Kd g"
        },
        // lit-v (valid, SPEC 10.5, 15.6.4; PLAN G2243): lit-i given a function whose result follows its own input.
        {
            "lit-v",
            """
            contract Fn
                associate T0

            struct W<U, V>
                Self is Fn
                associate Fn.T0 is (ref/U, V) -> Option<ref/i32>

            func g(x: ref/i32, z: (ref/i32 during m, i32)) -> Option<ref/i32 during x> => .None

            func f(b: ref/i32)
                let h: W<((W<i32, (ref/i32 during b, i32)>.(Fn).T0) -> i32, (ref/i32 during b, i32)), i32>.(Fn).T0 = func [] (p, i)
                    let r = p.0(g)
                    return .None
            """,
            string.Empty
        },
        // proof-v (valid, SPEC 10.7, 10.8; PLAN G2243): a Function value under a Callable: the evidence's nested signature is not opened with the outer one.
        {
            "proof-v",
            """
            func mk<U, R>(x: U, y: R) -> ((ref/U) -> (R, ref/i32)) => mk(x@move, y@move)

            func take<V>(x: V) -> ((V) -> i32) => take(x@move)

            func app<F, A, R>(f: F, x: A) -> R
                F is Callable<(A) -> R>
                return f(x@move)

            func f(b: ref/i32, n: (ref/i32) -> (i32, ref/i32)) -> i32
                let h = mk(0, take(mk(0, 0)))
                let s = app(h@move, b)
                return s.0(n@move)
            """,
            string.Empty
        },
        // own-v (valid, SPEC 15.2.3; PLAN G2243): Owned of two levels: each level's own per-call Origins are closed where it is visited.
        {
            "own-v",
            """
            func mk<U, V>(x: U, y: V) -> ((ref/U, V) -> Option<ref/i32>) => mk(x@move, y@move)

            func own<F>(f: F) -> i32
                F is Owned
                return 0

            func f(b: ref/i32) -> i32 => own(mk(mk(0, 0), 0))
            """,
            string.Empty
        },
        // own-i (invalid, SPEC 15.2.3; PLAN G2243): own-v with a fixed Origin in the nested level.
        {
            "own-i",
            """
            func mk<U, V>(x: U, y: V) -> ((ref/U, V) -> Option<ref/i32>) => mk(x@move, y@move)

            func own<F>(f: F) -> i32
                F is Owned
                return 0

            func f(b: ref/i32) -> i32 => own(mk(mk(0, (b, 0)), 0))
            """,
            "UnprovenConstraint_Kd own(mk(mk(0, (b, 0)), 0))"
        },
        // layer-v (valid, SPEC 15.2.3, 15.6.1; PLAN G2243): two levels below a borrow layer store no Origin.
        {
            "layer-v",
            """
            contract Fn
                associate T0

            struct W<U>
                Self is Fn
                associate Fn.T0 is (ref/U) -> ref/i32

            func f(h: ref/(W<W<i32>.(Fn).T0>.(Fn).T0)) -> Option<ref/(W<W<i32>.(Fn).T0>.(Fn).T0)> => .Some(h)
            """,
            string.Empty
        },
        // slot-v (valid, SPEC 15.3.4, 15.6.4; PLAN G2243): the nested level quantifies a slot that the outer level of its syntax does not.
        {
            "slot-v",
            """
            contract Fn
                associate T0

            struct W<s/T, R>
                Self is Fn
                associate Fn.T0 is (s/i32, ref/i32) -> R

            func f(x: ref/i32, h: W<i32, W<ref/i32 during x, i32>.(Fn).T0>.(Fn).T0) -> i32
                let n = h(0, x)
                return n(x, x)
            """,
            string.Empty
        },
        // encl-i (invalid, SPEC 15.3.7, 15.6.1; PLAN G2248): two contravariant steps: the enclosing signature's input premise says nothing of the nested one's own per-call Origin.
        {
            "encl-i",
            """
            func mk<U>(x: U) -> ((ref/U) -> ref/i32) => mk(x@move)

            func take<V>(x: V) -> ((V) -> i32) => take(x@move)

            func f(b: ref/i32, g: (ref/(((ref/i32) -> ref/i32 during b) -> i32, ref/i32 during b)) -> ref/i32)
                var h = mk((take(mk(0)), b))
                h = g@move
            """,
            "UnprovenOriginContract_Kd g@move"
        },
        // encl-v (valid, SPEC 15.3.7; PLAN G2248): encl-i given the nested signature's own form.
        {
            "encl-v",
            """
            func mk<U>(x: U) -> ((ref/U) -> ref/i32) => mk(x@move)

            func take<V>(x: V) -> ((V) -> i32) => take(x@move)

            func f(b: ref/i32, g: (ref/(((ref/i32) -> ref/i32) -> i32, ref/i32 during b)) -> ref/i32)
                var h = mk((take(mk(0)), b))
                h = g@move
            """,
            string.Empty
        },
        // step-i (invalid, SPEC 15.3.7, 15.6.1; PLAN G2248): one step, the syntax once on each side.
        {
            "step-i",
            """
            contract Fn
                associate T0

            struct W<U>
                Self is Fn
                associate Fn.T0 is (ref/U) -> ref/i32

            func g(p: ref/(W<i32>.(Fn).T0, ref/i32 during b)) -> ref/i32 during p => $abort("no")

            func f(b: ref/i32)
                let h: W<((ref/i32) -> ref/i32 during b, ref/i32 during b)>.(Fn).T0 = g
            """,
            "UnprovenOriginContract_Kd g"
        },
        // step-v (valid, SPEC 15.3.7; PLAN G2248): step-i with the required nested signature in its own form.
        {
            "step-v",
            """
            contract Fn
                associate T0

            struct W<U>
                Self is Fn
                associate Fn.T0 is (ref/U) -> ref/i32

            func g(p: ref/(W<i32>.(Fn).T0, ref/i32 during b)) -> ref/i32 during p => $abort("no")

            func f(b: ref/i32)
                let h: W<((ref/i32) -> ref/i32, ref/i32 during b)>.(Fn).T0 = g
            """,
            string.Empty
        },
        // res2-i (invalid, SPEC 15.3.7; PLAN G2248): the implementation's Origin, solved to the outer required one, is not the nested required one.
        {
            "res2-i",
            """
            contract Fn
                associate T0

            struct W<U, R>
                Self is Fn
                associate Fn.T0 is (ref/U) -> (R, ref/i32)

            func g(x: ref/(ref/i32 during b)) -> ((ref/i32) -> (i32, ref/i32 during x), ref/i32 during x) => $abort("no")

            func f(b: ref/i32)
                let h: W<ref/i32 during b, W<i32, i32>.(Fn).T0>.(Fn).T0 = g
            """,
            "UnprovenOriginContract_Kd g"
        },
        // res2-v (valid, SPEC 15.3.7; PLAN G2248): res2-i whose nested result follows its own input.
        {
            "res2-v",
            """
            contract Fn
                associate T0

            struct W<U, R>
                Self is Fn
                associate Fn.T0 is (ref/U) -> (R, ref/i32)

            func g(x: ref/(ref/i32 during b)) -> ((ref/i32) -> (i32, ref/i32), ref/i32 during x) => $abort("no")

            func f(b: ref/i32)
                let h: W<ref/i32 during b, W<i32, i32>.(Fn).T0>.(Fn).T0 = g
            """,
            string.Empty
        },
        // img-i (invalid, SPEC 15.3.7; PLAN G2248): the solved Origin is not the nested implementation's own.
        {
            "img-i",
            """
            contract Fn
                associate T0

            struct W<U, R>
                Self is Fn
                associate Fn.T0 is (ref/U) -> (R, ref/i32)

            func g(x: ref/(ref/i32 during b)) -> (W<i32, ref/i32 during x>.(Fn).T0, ref/i32 during x) => $abort("no")

            func f(b: ref/i32)
                let h: W<ref/i32 during b, (ref/i32) -> (ref/i32, ref/i32)>.(Fn).T0 = g
            """,
            "UnprovenOriginContract_Kd g"
        },
        // img-v (valid, SPEC 15.3.7; PLAN G2248): img-i whose nested result follows its own input.
        {
            "img-v",
            """
            contract Fn
                associate T0

            struct W<U, R>
                Self is Fn
                associate Fn.T0 is (ref/U) -> (R, ref/i32)

            func g(x: ref/(ref/i32 during b)) -> ((ref/i32) -> (ref/i32, ref/i32), ref/i32 during x) => $abort("no")

            func f(b: ref/i32)
                let h: W<ref/i32 during b, (ref/i32) -> (ref/i32, ref/i32)>.(Fn).T0 = g
            """,
            string.Empty
        },
        // conf-i (invalid, SPEC 8.6.3, 15.3.7; PLAN G2248): step-i's relation at a requirement's input.
        {
            "conf-i",
            """
            contract Fn
                associate T0

            struct W<U>
                Self is Fn
                associate Fn.T0 is (ref/U) -> ref/i32

            contract Maker
                func make(self: ref/Self, b: ref/i32, h: W<(W<i32>.(Fn).T0, ref/i32 during b)>.(Fn).T0) -> i32
                    origin b outlives self

            struct S
                Self is Maker
                public init() => ()
                public func make(self: ref/Self, b: ref/i32, h: W<((ref/i32) -> ref/i32 during b, ref/i32 during b)>.(Fn).T0) -> i32 => 0
            """,
            "IncompatibleContractImplementation_Kd Self is Maker"
        },
        // conf-v (valid, SPEC 8.6.3, 15.3.7; PLAN G2248): its valid twin.
        {
            "conf-v",
            """
            contract Fn
                associate T0

            struct W<U>
                Self is Fn
                associate Fn.T0 is (ref/U) -> ref/i32

            contract Maker
                func make(self: ref/Self, b: ref/i32, h: W<(W<i32>.(Fn).T0, ref/i32 during b)>.(Fn).T0) -> i32
                    origin b outlives self

            struct S
                Self is Maker
                public init() => ()
                public func make(self: ref/Self, b: ref/i32, h: W<((ref/i32) -> ref/i32, ref/i32 during b)>.(Fn).T0) -> i32 => 0
            """,
            string.Empty
        },
        // chain-i (invalid, SPEC 15.3.7; PLAN G2248): three signatures of one syntax in one chain.
        {
            "chain-i",
            """
            contract Fn
                associate T0

            struct W<U>
                Self is Fn
                associate Fn.T0 is (ref/U) -> ref/i32

            func f(b: ref/i32, g: W<(W<((ref/i32) -> ref/i32 during b, ref/i32 during b)>.(Fn).T0, ref/i32 during b)>.(Fn).T0)
                let h: W<(W<(W<i32>.(Fn).T0, ref/i32 during b)>.(Fn).T0, ref/i32 during b)>.(Fn).T0 = g@move
            """,
            "UnprovenOriginContract_Kd g@move"
        },
        // chain-v (valid, SPEC 15.3.7; PLAN G2248): its valid twin.
        {
            "chain-v",
            """
            contract Fn
                associate T0

            struct W<U>
                Self is Fn
                associate Fn.T0 is (ref/U) -> ref/i32

            func f(b: ref/i32, g: W<(W<((ref/i32) -> ref/i32, ref/i32 during b)>.(Fn).T0, ref/i32 during b)>.(Fn).T0)
                let h: W<(W<(W<i32>.(Fn).T0, ref/i32 during b)>.(Fn).T0, ref/i32 during b)>.(Fn).T0 = g@move
            """,
            string.Empty
        },
        // clo-i (invalid, SPEC 7.7.4, 15.3.7; PLAN G2248): step-i with a Closure in a local.
        {
            "clo-i",
            """
            contract Fn
                associate T0

            struct W<U>
                Self is Fn
                associate Fn.T0 is (ref/U) -> ref/i32

            func f(b: ref/i32)
                let r = func [] (p: ref/(W<i32>.(Fn).T0, ref/i32 during b)) -> ref/i32 during p => p.1
                let h: W<((ref/i32) -> ref/i32 during b, ref/i32 during b)>.(Fn).T0 = r
            """,
            "UnprovenOriginContract_Kd r"
        },
        // clo-v (valid, SPEC 7.7.4, 15.3.7; PLAN G2248): its valid twin.
        {
            "clo-v",
            """
            contract Fn
                associate T0

            struct W<U>
                Self is Fn
                associate Fn.T0 is (ref/U) -> ref/i32

            func f(b: ref/i32)
                let r = func [] (p: ref/(W<i32>.(Fn).T0, ref/i32 during b)) -> ref/i32 during p => p.1
                let h: W<((ref/i32) -> ref/i32, ref/i32 during b)>.(Fn).T0 = r
            """,
            string.Empty
        },
        // cla-i (invalid, SPEC 7.7.4, 15.3.7; PLAN G2248): img-i with a Closure whose written result names its parameter.
        {
            "cla-i",
            """
            contract Fn
                associate T0

            struct W<U, R>
                Self is Fn
                associate Fn.T0 is (ref/U) -> (R, ref/i32)

            func f(b: ref/i32)
                let r = func [] (p: ref/(ref/i32 during b)) -> (W<i32, ref/i32 during p>.(Fn).T0, ref/i32 during p) => $abort("no")
                let h: W<ref/i32 during b, (ref/i32) -> (ref/i32, ref/i32)>.(Fn).T0 = r
            """,
            "UnprovenOriginContract_Kd r"
        },
        // cla-v (valid, SPEC 7.7.4, 15.3.7; PLAN G2248): its valid twin.
        {
            "cla-v",
            """
            contract Fn
                associate T0

            struct W<U, R>
                Self is Fn
                associate Fn.T0 is (ref/U) -> (R, ref/i32)

            func f(b: ref/i32)
                let r = func [] (p: ref/(ref/i32 during b)) -> ((ref/i32) -> (ref/i32, ref/i32), ref/i32 during p) => $abort("no")
                let h: W<ref/i32 during b, (ref/i32) -> (ref/i32, ref/i32)>.(Fn).T0 = r
            """,
            string.Empty
        },
        // gen-i (invalid, SPEC 10.5, 15.3.7; PLAN G2248): step-i with a generic function's reference.
        {
            "gen-i",
            """
            contract Fn
                associate T0

            struct W<U>
                Self is Fn
                associate Fn.T0 is (ref/U) -> ref/i32

            func g<U>(p: ref/(W<i32>.(Fn).T0, ref/i32 during b, U)) -> ref/i32 during p => $abort("no")

            func f(b: ref/i32)
                let h: W<((ref/i32) -> ref/i32 during b, ref/i32 during b, i32)>.(Fn).T0 = g
            """,
            "UnprovenOriginContract_Kd g"
        },
        // gen-v (valid, SPEC 10.5, 15.3.7; PLAN G2248): its valid twin.
        {
            "gen-v",
            """
            contract Fn
                associate T0

            struct W<U>
                Self is Fn
                associate Fn.T0 is (ref/U) -> ref/i32

            func g<U>(p: ref/(W<i32>.(Fn).T0, ref/i32 during b, U)) -> ref/i32 during p => $abort("no")

            func f(b: ref/i32)
                let h: W<((ref/i32) -> ref/i32, ref/i32 during b, i32)>.(Fn).T0 = g
            """,
            string.Empty
        },
        // prem-i (invalid, SPEC 15.6.1, 15.3.7; PLAN G2248): the enclosing input gives b outlives the outer per-call Origin, not the nested one.
        {
            "prem-i",
            """
            contract Fn
                associate T0

            struct W<U, V, R>
                Self is Fn
                associate Fn.T0 is (ref/U, V) -> (R, ref/i32)

            func g(x: ref/(ref/i32 during b), u: W<i32, i32, ref/i32 during x>.(Fn).T0) -> (i32, ref/i32 during x) => $abort("no")

            func f(b: ref/i32)
                let h: W<ref/i32 during b, (ref/i32, i32) -> (ref/i32 during b, ref/i32 during b), i32>.(Fn).T0 = g
            """,
            "UnprovenOriginContract_Kd g"
        },
        // prem-v (valid, SPEC 15.6.1, 15.3.7; PLAN G2248): a nested relation that the enclosing input's well-formedness proves.
        {
            "prem-v",
            """
            contract Fn
                associate T0

            struct W<U, V, R>
                Self is Fn
                associate Fn.T0 is (ref/U, V) -> (R, ref/i32)

            func g(x: ref/(ref/i32 during b), u: W<i32, i32, ref/i32 during x>.(Fn).T0) -> (i32, ref/i32 during x) => $abort("no")

            func f(b: ref/i32)
                let h: W<ref/i32 during b, (ref/i32, i32) -> (ref/i32 during b, ref/i32), i32>.(Fn).T0 = g
            """,
            string.Empty
        },
        // ref-v (valid, SPEC 10.6, 15.3.6; PLAN G2248): a generic reference whose slot's solution quantifies its own per-call Origin.
        {
            "ref-v",
            """
            contract Fn
                associate T0

            struct W<U>
                Self is Fn
                associate Fn.T0 is (ref/U) -> ref/i32

            func g<U>(x: ref/U) -> ref/i32 => $abort("no")

            func f()
                let h: W<W<i32>.(Fn).T0>.(Fn).T0 = g
            """,
            string.Empty
        },
        // pair-v (valid, SPEC 8.1.2, 15.3.5; PLAN G2248): a pair layer as the per-call input, one syntax on both sides.
        {
            "pair-v",
            """
            contract Fn
                associate T0

            struct W<s/T, V>
                Self is Fn
                associate Fn.T0 is (s/i32, V) -> i32

            func f<s/T>(t: s/T, b: ref/i32, g: W<s/T, ref/i32 during b>.(Fn).T0)
                s is owner or ref
                let h: W<s/T, ref/i32 during static>.(Fn).T0 = g@move
            """,
            string.Empty
        },
        // pairo-v (valid, SPEC 8.1.2, 15.4.3; PLAN G2248): pair-v with a result that follows it.
        {
            "pairo-v",
            """
            contract Fn
                associate T0

            struct W<s/T, V>
                Self is Fn
                associate Fn.T0 is (s/i32, V) -> Option<s/i32>

            func f<s/T>(t: s/T, b: ref/i32, g: W<s/T, (ref/i32 during b, i32)>.(Fn).T0)
                s is owner or ref
                let h: W<s/T, (ref/i32 during static, i32)>.(Fn).T0 = g@move
            """,
            string.Empty
        },
        // pair-d-v (valid, SPEC 8.1.2, 15.3.7; PLAN G2248): pair-v over two syntaxes.
        {
            "pair-d-v",
            """
            func f<s/T>(t: s/T, b: ref/i32, g: (s/i32, ref/i32 during b) -> i32)
                s is owner or ref
                let h: (s/i32, ref/i32 during static) -> i32 = g@move
            """,
            string.Empty
        },
        // pair-i (invalid, SPEC 8.1.2, 15.3.5; PLAN G2248): pair-d-v reversed: b does not outlive static.
        {
            "pair-i",
            """
            func f<s/T>(t: s/T, b: ref/i32, g: (s/i32, ref/i32 during static) -> i32)
                s is owner or ref
                let h: (s/i32, ref/i32 during b) -> i32 = g@move
            """,
            "UnprovenOriginContract_Kd g@move"
        },
        // fix-v (valid, SPEC 10.7, 8.1.2; PLAN G2248): a pair layer's per-call Origin solved to a fixed one.
        {
            "fix-v",
            """
            func f<s/T>(t: s/T, b: ref/i32, g: (s/i32) -> Option<s/i32>)
                s is owner or ref
                let h: (s/i32 during b) -> Option<s/i32 during b> = g@move
            """,
            string.Empty
        },
        // fix-i (invalid, SPEC 10.7, 8.1.2; PLAN G2248): fix-v whose required result is static.
        {
            "fix-i",
            """
            func f<s/T>(t: s/T, b: ref/i32, g: (s/i32) -> Option<s/i32>)
                s is owner or ref
                let h: (s/i32 during b) -> Option<s/i32 during static> = g@move
            """,
            "UnprovenOriginContract_Kd g@move"
        },
        // bare-v (valid, SPEC 10.7, 15.3.7; PLAN G2248): fix-v without a result that follows the input.
        {
            "bare-v",
            """
            func f<s/T>(t: s/T, b: ref/i32, g: (s/i32) -> i32)
                s is owner or ref
                let h: (s/i32 during b) -> i32 = g@move
            """,
            string.Empty
        },
        // bare-i (invalid, SPEC 15.3.7; PLAN G2248): bare-v reversed: the required per-call Origin does not outlive b.
        {
            "bare-i",
            """
            func f<s/T>(t: s/T, b: ref/i32, g: (s/i32 during b) -> i32)
                s is owner or ref
                let h: (s/i32) -> i32 = g@move
            """,
            "UnprovenOriginContract_Kd g@move"
        },
        // tw-v (valid, SPEC 15.3.5, 15.3.7; PLAN G2248): a pair layer's per-call Origin solved to a local region r, which the Origin of x outlives by the call of c.
        {
            "tw-v",
            """
            func k<s/T>(p: ref/i32 during static, x: s/i32 during o, w: (s/i32) -> i32) -> i32
                s is owner or ref
                var r = p
                let c = func [] (y: s/i32 during r) -> i32 => 0
                r = p
                let e = c(x@move)
                let b: (s/i32 during r) -> i32 = w@move
                let d: (s/i32 during o) -> i32 = b@move
                return 0
            """,
            string.Empty
        },
        // tw-i (invalid, SPEC 15.3.7; PLAN G2248): tw-v at a fixed q, which nothing makes o outlive.
        {
            "tw-i",
            """
            func k<s/T>(p: ref/i32 during q, x: s/i32 during o, w: (s/i32) -> i32) -> i32
                s is owner or ref
                let b: (s/i32 during q) -> i32 = w@move
                let d: (s/i32 during o) -> i32 = b@move
                return 0
            """,
            "UnprovenOriginContract_Kd b@move"
        },
        // an-i (invalid, SPEC 15.3.4, 15.3.7; PLAN G2248): a named function could hand its own local to a parameter whose result it returns: its Origin a is the outer required one, not the nested.
        {
            "an-i",
            """
            contract Fn
                associate T0

            struct W<U, V>
                Self is Fn
                associate Fn.T0 is (ref/U, V) -> Option<ref/i32>

            func f(x: ref/i32 during a, g: (ref/i32, i32) -> Option<ref/i32 during a>) -> Option<ref/i32 during a> => .None

            func k()
                let h: W<i32, W<i32, i32>.(Fn).T0>.(Fn).T0 = f
            """,
            "UnprovenOriginContract_Kd f"
        },
        // an-v (valid, SPEC 15.3.4, 15.3.7; PLAN G2248): an-i whose parameter's result follows that parameter's own input.
        {
            "an-v",
            """
            contract Fn
                associate T0

            struct W<U, V>
                Self is Fn
                associate Fn.T0 is (ref/U, V) -> Option<ref/i32>

            func f(x: ref/i32 during a, g: (ref/i32, i32) -> Option<ref/i32>) -> Option<ref/i32 during a> => .None

            func k()
                let h: W<i32, W<i32, i32>.(Fn).T0>.(Fn).T0 = f
            """,
            string.Empty
        },
        // fr-i (invalid, SPEC 10.5, 15.3.4, 15.6.1; PLAN G2248, G379 (b)): a generic reference whose slot would hold the nested signature's own
        // per-call Origin: it fits in structure, so it is selected and its contract fails.
        {
            "fr-i",
            """
            contract Fn
                associate T0

            struct W<U, V>
                Self is Fn
                associate Fn.T0 is (ref/U, V) -> Option<ref/i32>

            func pull<U>(x: ref/i32, g: (ref/i32, i32) -> Option<U>) -> Option<U> => .None

            func k()
                let h: W<i32, W<i32, i32>.(Fn).T0>.(Fn).T0 = pull
            """,
            "UnprovenOriginContract_Kd pull"
        },
        // fr-v (valid, SPEC 10.5, 15.3.7; PLAN G2248): a generic reference whose slot is the nested signature.
        {
            "fr-v",
            """
            contract Fn
                associate T0

            struct W<U, V>
                Self is Fn
                associate Fn.T0 is (ref/U, V) -> Option<ref/i32>

            func hold<U>(x: ref/i32, y: U) -> Option<ref/i32 during x> => .Some(x)

            func k()
                let h: W<i32, W<i32, i32>.(Fn).T0>.(Fn).T0 = hold
            """,
            string.Empty
        },
        // an-min-i (invalid, SPEC 15.3.4, 15.3.7; PLAN G2248): an-i with one input: the shortest form with a native dead read.
        {
            "an-min-i",
            """
            contract Fn
                associate T0

            struct W<U>
                Self is Fn
                associate Fn.T0 is (ref/U) -> ref/i32

            func f(p: ref/((ref/i32) -> ref/i32 during a) during a) -> ref/i32 during a => $abort("no")

            func k()
                let h: W<W<i32>.(Fn).T0>.(Fn).T0 = f
            """,
            "UnprovenOriginContract_Kd f"
        },
    };

    [Theory]
    [MemberData(nameof(PerCallBinderRows))]
    public void AFunctionTypeBindsOnlyItsOwnPerCallInputs(string row, string source, string records)
    {
        var c = Parse(source);
        _ = c.Bind();
        var found = c.Binding.Issues.Select(x => $"{x.Code} {source.Substring(x.Node.Span.Start, x.Node.Span.Length)}").Order(StringComparer.Ordinal).ToArray();
        Assert.True(records.Split('|', StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal).SequenceEqual(found), $"{row}: {string.Join(" | ", found)}");
    }
}
