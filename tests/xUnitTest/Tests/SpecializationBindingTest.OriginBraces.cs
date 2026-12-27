// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

// The header of a specialization in the notation with braces (SPEC 8.13.2, 15.3.4; F.6.2, F.6.3).
public partial class SpecializationBindingTest
{
    internal const string Projected = "struct V {origin s}\n    public let r: ref{s}/i32\ncontract C\n    associate Item\nstruct Q {origin c}\n    Self is C\n    associate C.Item is V{c}\n    public let q: ref{c}/i32\n";
    internal const string View = "struct V {origin s}\n    public let r: ref{s}/i32\n";

    private const string Pick = "func pick<T>(a: ref{origin x}/T, b: ref{x}/T) -> ref{x}/T => a\n";
    private const string Two = "func two<T>(a: ref{origin x}/T, b: ref{origin y}/T) -> ref{x}/T => a\n";
    private const string Slots = "struct Pair {origin a, origin b}\n    public let u: ref{a}/i32\n    public let v: ref{b}/i32\nfunc pr<T>(k: T, p: Pair{a: origin x, b: origin y}) -> ref{x}/i32 => p.u\n";
    private const string Equal = "func eq<T>(k: T, a: ref{origin x}/i32, b: ref{origin y}/i32) -> ref{x}/i32\n    origin x == y\n    return a\n";
    private const string Meet = "func me<T>(a: ref{origin x}/T, b: ref{origin y}/T) -> ref{x and y}/T => a\n";

    // SPEC 8.13.2: the original's Origin names are in scope in the header and the body, nearer than every name around them. The header names all, some
    // or none of them, in any place: an input, the result, a Slot, a Slice, a nested Type, a Function Type; the Origin of a value beside them; an
    // intersection in any order; `static`; the Slot of the Type around; under an overload's other names; beside a local with the inherited name.
    [Theory]
    [InlineData(Pick + "specialize func pick<i32>(a: ref{x}/i32, b: ref{x}/i32) -> ref{x}/i32 => b", "ref{x}/i32, ref{x}/i32, ref{x}/i32")]
    [InlineData(Pick + "specialize func pick<i32>(a: ref/i32, b: ref{x}/i32) -> ref/i32 => b", "ref{x}/i32, ref{x}/i32, ref{x}/i32")]
    [InlineData(Pick + "specialize func pick<i32>(a: ref/i32, b: ref/i32) -> ref/i32\n    let z: ref{x}/i32 = b\n    return z", "ref{x}/i32, ref{x}/i32, ref{x}/i32")]
    [InlineData(Pick + "specialize func pick<i32>(a: ref{(x)}/i32, b: ref{x}/i32) -> ref{x}/i32 => b", "ref{x}/i32, ref{x}/i32, ref{x}/i32")]
    [InlineData(Pick + "specialize func pick<i32>(a => p: ref/i32, b: ref{p}/i32) -> ref{p}/i32 => b", "ref{x}/i32, ref{x}/i32, ref{x}/i32")]
    [InlineData(Pick + "specialize func pick<i32>(a => x: ref/i32, b: ref/i32) -> ref/i32 => b", "ref{x}/i32, ref{x}/i32, ref{x}/i32")]
    [InlineData("func st<T>(a: ref{static}/T) -> ref{static}/T => a\nspecialize func st<i32>(a: ref{static}/i32) -> ref/i32 => a", "ref{static}/i32, ref{static}/i32")]
    [InlineData(Slots + "specialize func pr<i32>(k: i32, p: Pair{a: x, b: y}) -> ref{x}/i32 => p.u", "i32, Pair{a: x, b: y}, ref{x}/i32")]
    [InlineData(Slots + "specialize func pr<i32>(k: i32, p: Pair{a: x}) -> ref/i32 => p.u", "i32, Pair{a: x, b: y}, ref{x}/i32")]
    [InlineData("func op<T>(o: Option<ref{origin x}/T>, d: ref{x}/T) -> ref{x}/T => d\nspecialize func op<i32>(o: Option<ref{x}/i32>, d: ref{x}/i32) -> ref{x}/i32 => d", "Kimi.Option<ref{x}/i32>, ref{x}/i32, ref{x}/i32")]
    [InlineData("func em<T>(k: T) -> Slice<i32>{origin s} => $abort(\"e\")\nspecialize func em<i32>(k: i32) -> Slice<i32>{s} => $abort(\"e\")", "i32, Kimi.Slice<i32>{s}")]
    [InlineData("func ex<T>(k: T) -> uniq{origin s}/i32 => $abort(\"e\")\nspecialize func ex<i32>(k: i32) -> uniq/i32 => $abort(\"e\")", "i32, uniq{s}/i32")]
    [InlineData("func sl<T>(a: Slice<T>{origin s}, k: i32) -> Slice<T>{s} => a\nspecialize func sl<i32>(a: Slice<i32>{s}, k: i32) -> Slice<i32> => a", "Kimi.Slice<i32>{s}, i32, Kimi.Slice<i32>{s}")]
    [InlineData("func fn<T>(k: T, a: ref{origin x}/i32, f: (ref{x}/i32) -> i32) -> i32 => f(a)\nspecialize func fn<i32>(k: i32, a: ref/i32, f: (ref{x}/i32) -> i32) -> i32 => f(a)", "i32, ref{x}/i32, (ref{x}/i32,) -> i32, i32")]
    [InlineData(Pick + "specialize func pick<i32>(a: ref/i32, b: ref/i32) -> ref{a and b}/i32 => b", "ref{x}/i32, ref{x}/i32, ref{x}/i32")]
    [InlineData(Meet + "specialize func me<i32>(a: ref{x}/i32, b: ref{y}/i32) -> ref{y and x}/i32 => b", "ref{x}/i32, ref{y}/i32, ref{x and y}/i32")]
    [InlineData("struct Box {origin s}\n    let v: ref{s}/i32\n    func f<T>(self: ref/Self, k: T, a: ref{s}/i32) -> ref{s}/i32 => a\n    specialize func f<i32>(self: ref/Self, k: i32, a: ref{s}/i32) -> ref{s}/i32 => self.v", "ref{self}/Box{s}, i32, ref{s}/i32, ref{s}/i32")]
    [InlineData("struct Box\n    let v: i32\n    func f<T>(self: ref{origin s}/Self, k: T) -> ref{s}/i32 => self.v\n    specialize func f<i32>(self: ref{s}/Self, k: i32) -> ref{s}/i32 => self.v", "ref{s}/Box, i32, ref{s}/i32")]
    [InlineData("func pick<T>(a: ref{origin x}/T) -> ref{x}/T => a\nfunc pick<T>(a: ref{origin x}/T, b: ref{x}/T) -> ref{x}/T => a\nspecialize func pick<i32>(a: ref{x}/i32, b: ref{x}/i32) -> ref{x}/i32 => b", "ref{x}/i32, ref{x}/i32, ref{x}/i32")]
    [InlineData(Pick + "let x: i32 = 5\nspecialize func pick<i32>(a: ref{x}/i32, b: ref{x}/i32) -> ref{x}/i32 => b", "ref{x}/i32, ref{x}/i32, ref{x}/i32")]
    [InlineData(Pick + "let n: i32 = 5\nlet x: ref/i32 = n@ref\nspecialize func pick<i32>(a: ref{x}/i32, b: ref{x}/i32) -> ref{x}/i32 => b", "ref{x}/i32, ref{x}/i32, ref{x}/i32")]
    [InlineData(Pick + "let x: i32 = 5\nspecialize func pick<i32>(a: ref/i32, b: ref/i32) -> ref/i32\n    let q: ref{x}/i32 = b\n    return q", "ref{x}/i32, ref{x}/i32, ref{x}/i32")]
    [InlineData(Pick + "specialize func pick<i32>(a: ref/i32, b: ref/i32) -> ref/i32\n    func inner(z: ref{x}/i32) -> ref{x}/i32 => z\n    return inner(b)", "ref{x}/i32, ref{x}/i32, ref{x}/i32")]
    [InlineData("contract Source\n    associate Item\nstruct V<T>\n    let v: T\n    public init(v: T) => self.v = v@move\n    Self is Source when T is Owned\n        associate Source.Item is i32\nfunc f<T>(k: T, b: ref{origin x}/i32, a: V<ref{x}/i32>.Item) -> i32\n    origin x == static\n    return 0\nspecialize func f<i32>(k: i32, b: ref{x}/i32, a: V<ref{x}/i32>.Item) -> i32 => 1", "i32, ref{static}/i32, i32, i32")]
    [InlineData("contract Source\n    associate Item\nstruct V<T>\n    let v: T\n    public init(v: T) => self.v = v@move\n    Self is Source when T is Owned\n        associate Source.Item is i32\nfunc f<T>(k: T, b: ref{origin x}/i32) -> i32\n    origin x == static\n    return 0\nspecialize func f<V<ref{x}/i32>.Item>(k: i32, b: ref{x}/i32) -> i32 => 1", "i32, ref{static}/i32, i32")]
    [InlineData(Projected + "func g<T>(t: T, x: V{origin v}) -> ref{v}/i32 => x.r\nspecialize func g<i32>(t: i32, x: Q.(C).Item) -> ref/i32 => x.r", "i32, V{v}, ref{v}/i32")]
    [InlineData(View + "func g<T>(t: T, x: V{origin v}?, k: ref{v}/i32) -> ref{v}/i32 => k\nspecialize func g<i32>(t: i32, x: V?, k: ref/i32) -> ref/i32 => k", "i32, Kimi.Option<V{v}>, ref{v}/i32, ref{v}/i32")]
    [InlineData(Projected + "func g<T>(t: T, x: ref{origin k}/V{origin v}) -> ref{v}/i32 => x.r\nspecialize func g<i32>(t: i32, x: ref/Q.(C).Item) -> ref/i32 => x.r", "i32, ref{k}/V{v}, ref{v}/i32")]
    [InlineData(Projected + "func g<T>(t: T, x: V{origin v}, y: V) -> V{v} => x@move\nspecialize func g<i32>(t: i32, x: V, y: V) -> Q.(C).Item => x@move", "i32, V{v}, V{y.s}, V{v}")]
    public void AHeaderReferencesTheInheritedNames(string program, string header) => Assert.Equal(header, InheritedHeader(program));

    // SPEC 8.13.2, 23.1.2: a name that the original lacks is one record at the name; the header declares no name; another contract is one record at the
    // first part that states it, also beside an unknown name; what a failed part leaves unread is not said: a refuted Constraint, the names of the
    // body, a Constraint that the header may not write, and a header whose original failed itself.
    [Theory]
    [InlineData(Pick + "specialize func pick<i32>(a: ref{z}/i32, b: ref/i32) -> ref/i32 => b", "MissingOriginBinding_Kd 2:34 z")]
    [InlineData(Two + "specialize func two<i32>(a: ref{z}/i32, b: ref{q}/i32) -> ref/i32 => a", "MissingOriginBinding_Kd 2:33 z | MissingOriginBinding_Kd 2:48 q")]
    [InlineData(Pick + "specialize func pick<i32>(a: ref/i32, b: ref/i32) -> ref/i32\n    func inner(k: ref{z}/i32) -> i32 => 0\n    return b", "MissingOriginBinding_Kd 3:23 z")]
    [InlineData("func pick<T>(a: ref{origin y}/T) -> ref{y}/T => a\nfunc pick<T>(a: ref{origin x}/T, b: ref{x}/T) -> ref{x}/T => a\nspecialize func pick<i32>(a: ref{x}/i32) -> ref/i32 => a", "MissingOriginBinding_Kd 3:34 x")]
    [InlineData(Pick + "specialize func pick<i32>(a: ref{z}/i32, b: ref/i32) -> ref/i32\n    let q: ref{x}/i32 = b\n    let n: bool = 1\n    return q", "MissingOriginBinding_Kd 2:34 z | TypeMismatch_Kd 4:19 1")]
    [InlineData("func tri<T>(a: ref{origin x}/T, b: ref{origin y}/T, c: ref/T) -> ref{x}/T => a\nspecialize func tri<i32>(a: ref{y}/i32, b: ref/i32, c: ref{z}/i32) -> ref/i32 => a", "UnprovenOriginContract_Kd 2:29 ref{y}/i32, the original implementation contract | MissingOriginBinding_Kd 2:60 z | UnprovenOriginRelation_Kd 2:82 a")]
    [InlineData(Pick + "specialize func pick<i32>(a: ref/i32, c: ref{z}/i32) -> ref/i32 => a", "IncompatibleContractImplementation_Kd 2:17 pick<i32>(a: ref/i32, c: ref{z}/i32) -> ref/i32 => a | MissingOriginBinding_Kd 2:46 z")]
    [InlineData(Pick + "specialize func pick<i32>(a: ref{origin x}/i32, b: ref{x}/i32) -> ref{x}/i32 => b", "InvalidOriginBinding_Kd 2:41 x")]
    [InlineData(Pick + "specialize func pick<i32>(a: ref{origin z}/i32, b: ref{z}/i32) -> ref{z}/i32 => b", "InvalidOriginBinding_Kd 2:41 z")]
    [InlineData(Slots + "specialize func pr<i32>(k: i32, p: Pair{a: origin x}) -> ref/i32 => p.u", "InvalidOriginBinding_Kd 5:51 x")]
    [InlineData(Two + "specialize func two<i32>(a: ref{y}/i32, b: ref{x}/i32) -> ref{y}/i32 => a", "UnprovenOriginContract_Kd 2:29 ref{y}/i32, the original implementation contract")]
    [InlineData(Two + "specialize func two<i32>(a => p: ref/i32, b: ref{p}/i32) -> ref/i32 => p", "UnprovenOriginContract_Kd 2:46 ref{p}/i32, the original implementation contract")]
    [InlineData(Pick + "specialize func pick<i32>(a => x: ref/i32, b: ref{x}/i32) -> ref/i32 => b", "DuplicateBinding_Kd 2:51 x")]
    [InlineData(Pick + "specialize func pick<i32>(a: ref{static}/i32, b: ref/i32) -> ref/i32 => b", "UnprovenOriginContract_Kd 2:30 ref{static}/i32, the original implementation contract")]
    [InlineData(Slots + "specialize func pr<i32>(k: i32, p: Pair{a: y, b: x}) -> ref/i32 => p.u", "UnprovenOriginContract_Kd 5:36 Pair{a: y, b: x}, the original implementation contract | UnprovenOriginRelation_Kd 5:68 p.u")]
    [InlineData(Pick + "specialize func pick<i32>(a => p: ref/i32, b: ref{p.k}/i32) -> ref/i32 => b", "InvalidOriginBinding_Kd 2:51 p.k")]
    [InlineData("func sl<T>(a: Slice<T>{origin s}, k: ref{origin t}/i32) -> Slice<T>{s} => a\nspecialize func sl<i32>(a: Slice<i32>{t}, k: ref{s}/i32) -> Slice<i32> => a", "UnprovenOriginContract_Kd 2:28 Slice<i32>{t}, the original implementation contract | UnprovenOriginRelation_Kd 2:75 a")]
    [InlineData(Meet + "specialize func me<i32>(a: ref{x}/i32, b: ref{y}/i32) -> ref{x}/i32 => a", "UnprovenOriginContract_Kd 2:58 ref{x}/i32, the original implementation contract")]
    [InlineData("func arg<T>(a: T) -> i32 => 0\nspecialize func arg<ref{x}/i32>(a: ref/i32) -> i32 => 1", "MissingOriginBinding_Kd 2:25 x")]
    [InlineData("func o2<T>(a: T) -> i32\n    T is Owned\n    return 0\nspecialize func o2<ref{z}/i32>(a: ref/i32) -> i32 => 1", "MissingOriginBinding_Kd 4:24 z")]
    [InlineData("func o2<T>(a: T, b: ref{origin z}/i32) -> i32\n    T is Owned\n    return 0\nspecialize func o2<ref{z}/i32>(a: ref/i32, b: ref{z}/i32) -> i32 => 1", "Unsupported_Kd 4:17 o2<ref{z}/i32>(a: ref/i32, b: ref{z}/i32) -> i32")]
    [InlineData("contract Source\n    associate Item\nstruct V<T>\n    let v: T\n    public init(v: T) => self.v = v@move\n    Self is Source when T is Owned\n        associate Source.Item is i32\nfunc f<T>(k: T, b: ref{origin x}/i32) -> i32\n    return 0\nspecialize func f<V<ref{x}/i32>.Item>(k: i32, b: ref{x}/i32) -> i32 => 1", "UnprovenConstraint_Kd 10:19 V<ref{x}/i32>.Item")]
    [InlineData("contract K\ncontract Source\n    associate Item\nstruct View {origin p}\n    Self is Source\n    associate Item is i32\n    let v: ref{p}/i32\nfunc o<T>(k: i32) -> i32\n    T is K\n    return 0\nspecialize func o<View.Item>(k: i32) -> i32 => 1", "UnsatisfiedConstraint_Kd 11:17 o<View.Item>(k: i32) -> i32 => 1")]
    [InlineData("contract K\ncontract Source\n    associate Item\nstruct View {origin p}\n    Self is Source\n    associate Item is i32\n    let v: ref{p}/i32\nstruct Box<T>\n    T is K\n    public init() => ()\nfunc o<T>(k: ref/Box<T>) -> i32\n    T is K\n    return 0\nspecialize func o<i32>(k: ref/Box<i32>) -> i32 => 1", "UnsatisfiedConstraint_Kd 14:17 o<i32>(k: ref/Box<i32>) -> i32 => 1 | UnsatisfiedConstraint_Kd 14:31 Box<i32>")]
    [InlineData("func pick<T>(a: ref{origin x}/T, b: ref{z}/T) -> ref{x}/T => a\nspecialize func pick<i32>(a: ref/i32, b: ref/i32) -> ref/i32 => a", "MissingOriginBinding_Kd 1:41 z")]
    [InlineData("func pick<T>(a: ref{origin x}/T, b: ref/T) -> ref{z}/T => a\nspecialize func pick<i32>(a: ref/i32, b: ref/i32) -> ref/i32 => a", "MissingOriginBinding_Kd 1:51 z")]
    [InlineData("func pick<T>(a: ref{origin x}/T, b: ref{origin x}/T) -> ref{x}/T => a\nspecialize func pick<i32>(a: ref/i32, b: ref/i32) -> ref/i32 => a", "DuplicateBinding_Kd 1:48 x, first declaration")]
    [InlineData("func pick<T>(a: ref/T, b: Nosuch) -> ref/T => a\nspecialize func pick<i32>(a: ref/i32, b: i32) -> ref/i32 => a", "UnresolvedBinding_Kd 1:27 Nosuch")]
    [InlineData("func pick<T>(k: T, a: ref{origin x}/i32) -> Nosuch => $abort(\"e\")\nspecialize func pick<i32>(k: i32, a: ref{z}/i32) -> i32 => 0", "UnresolvedBinding_Kd 1:45 Nosuch | MissingOriginBinding_Kd 2:42 z")]
    [InlineData(Pick + "specialize func pick<i32>(a: ref{z}/i64, b: ref/i32) -> ref/i32\n    func inner(k: ref{origin z}/i32) -> ref{z}/i32 => k\n    return inner(b)", "SpecializationInputMismatch_Kd 2:17 pick<i32>(a: ref{z}/i64, b: ref/i32) -> ref/i32\n    func inner(k: ref{origin z}/i32) -> ref{z}/i32 => k\n    return inner(b)")]
    [InlineData(Pick + "specialize func pick<i32>(a: ref/i32, b: ref/i32 = nosuch) -> ref/i32\n    let q: ref{x}/i32 = a\n    return q", "IncompatibleContractImplementation_Kd 2:17 pick<i32>(a: ref/i32, b: ref/i32 = nosuch) -> ref/i32\n    let q: ref{x}/i32 = a\n    return q | UnresolvedBinding_Kd 2:52 nosuch")]
    [InlineData(Pick + "specialize func pick<i32>(a: ref/i64, b: ref/i32) -> ref/i32\n    let q: ref{x}/i32 = b\n    let n: bool = 1\n    return q", "SpecializationInputMismatch_Kd 2:17 pick<i32>(a: ref/i64, b: ref/i32) -> ref/i32\n    let q: ref{x}/i32 = b\n    let n: bool = 1\n    return q | TypeMismatch_Kd 4:19 1")]
    [InlineData(Pick + "specialize func pick<i32>(a: ref{x}/i32, b: ref/i32) -> ref/i32\n    func inner(z: ref{x}/i32) -> i32 => 0\n    let n: i32 = 1\n    let k = inner(n@ref)\n    return b", "UnsatisfiedOriginRelation_Kd 5:19 n@ref, borrow that created the loan, ")]
    [InlineData(Pick + "specialize func pick<i32>(a: ref/i32, b: ref/i32) -> ref/i32\n    func inner(z: ref{x}/i32) -> i32 => 0\n    let n: i32 = 1\n    let k = inner(n@ref)\n    return b", "UnsatisfiedOriginRelation_Kd 5:19 n@ref, borrow that created the loan, ")]
    [InlineData(Two + "specialize func two<i32>(a: ref/i32, b: ref/i32) -> ref/i32\n    let q: ref{x}/i32 = b\n    return q", "UnprovenOriginRelation_Kd 3:25 b")]
    [InlineData("contract Src\n    associate Item\nstruct S<T>\n    let v: i32\n    public func f<U>(self: ref/Self, k: U, a: ref{origin x}/i32) -> i32\n        return 0\n    specialize func f<i32>(self: ref/Self, k: i32, a: ref/i32) -> i32\n        T is Src\n        T.(Src).Item is ref{z}/i32\n        return 1", "IncompatibleContractImplementation_Kd 7:21 f<i32>(self: ref/Self, k: i32, a: ref/i32) -> i32\n        T is Src\n        T.(Src).Item is ref{z}/i32\n        return 1")]
    [InlineData(Projected + "func g<T>(t: T, x: V{origin v}, y: V) -> V{v} => x@move\nspecialize func g<i32>(t: i32, x: V, y: V) -> Q.(C).Item => y@move", "UnprovenOriginRelation_Kd 10:61 y@move")]
    [InlineData(Projected + "func g<T>(t: T, x: V{origin v}, y: V) -> ref{v}/i32 => x.r\nspecialize func g<i32>(t: i32, x: Q.(C).Item, y: V) -> ref/i32 => y.r", "UnprovenOriginRelation_Kd 10:67 y.r")]
    [InlineData(View + "func m<T>(t: T, x: V{origin v}, y: V{v}) -> i32 => 0\nspecialize func m<i32>(t: i32, x: V{w.s}, y: V{u}) -> i32 => 0", "InvalidOriginBinding_Kd 4:37 w.s | MissingOriginBinding_Kd 4:48 u")]
    [InlineData(View + "func m<T>(t: T, x: V{origin v}, y: V{v}) -> ref{v}/i32 => x.r\nspecialize func m<i32>(t: i32, x: V{origin k}, y: V{u}) -> ref/i32 => $abort(\"no\")", "InvalidOriginBinding_Kd 4:44 k | MissingOriginBinding_Kd 4:53 u")]
    [InlineData(View + "func m<T>(t: T, x: V{origin v}, y: V{v}) -> ref{v}/i32 => x.r\nspecialize func m<i32>(t: i32, x: V{w.s}, y: V) -> ref/i32\n    let n: bool = 1\n    return y.r", "InvalidOriginBinding_Kd 4:37 w.s | TypeMismatch_Kd 5:19 1")]
    [InlineData(View + "func m<T>(t: T, x: V{origin v}, y: V{v}) -> ref{v}/i32 => x.r\nspecialize func m<i32>(t: i32, x: V{w.s}, y: i64) -> ref/i32 => $abort(\"no\")", "SpecializationInputMismatch_Kd 4:17 m<i32>(t: i32, x: V{w.s}, y: i64) -> ref/i32 => $abort(\"no\") | InvalidOriginBinding_Kd 4:37 w.s")]
    [InlineData(Projected + "func k<T>(x: T) -> T => x@move\nspecialize func k<Q.(C).Item>(x: Q.(C).Item) -> Q.(C).Item => x@move\nfunc h(x: V{origin w}) -> V{w} => k(x@move)", "")]
    [InlineData(Projected + "func k<T>(x: T) -> T => x@move\nspecialize func k<Q.(C).Item>(x: Q.(C).Item) -> Q.(C).Item => x@move\nfunc h(x: V{origin w}) -> V{static} => k(x@move)", "UnprovenOriginRelation_Kd 11:40 k(x@move)")]
    [InlineData(View + "contract C\n    associate Item\nstruct Q {origin c}\n    origin c outlives static\n    Self is C\n    associate C.Item is V{c}\n    public let q: ref{c}/i32\nfunc g<T>(t: T, x: V{static}) -> V{static} => x@move\nspecialize func g<i32>(t: i32, x: V{static}) -> Q.(C).Item => x@move", "")]
    [InlineData(View + "func g<T>(t: T, x: V) -> V{origin r}\n    origin r == x.s\n    return x@move\nspecialize func g<i32>(t: i32, x: V) -> V{origin r} => x@move", "InvalidOriginBinding_Kd 6:50 r")]
    [InlineData(View + "func g<T>(t: T, x: V) -> V{origin r}\n    origin r == x.s\n    return x@move\nspecialize func g<i32>(t: i32, x: V) -> V{r} => x@move", "")]
    public void AHeaderIsItsOriginalsContract(string program, string records) => Assert.Equal(records, string.Join(" | ", DiagnosticCorpus.LocatedRecords(program + "\npublic func main() => ()\n")));

    // SPEC 8.13.2: a specialization writes no relation: each clause is one syntax record, whatever it names.
    [Theory]
    [InlineData(Two + "specialize func two<i32>(a: ref{x}/i32, b: ref{y}/i32) -> ref{x}/i32\n    origin x outlives y\n    return a", "MisplacedSyntax_Kd 3:5 origin x outlives y")]
    [InlineData(Equal + "specialize func eq<i32>(k: i32, a: ref{x}/i32, b: ref{y}/i32) -> ref{y}/i32\n    origin x == y\n    return a", "MisplacedSyntax_Kd 5:5 origin x == y")]
    [InlineData(Equal + "specialize func eq<i32>(k: i32, a: ref/i32, b: ref/i32) -> ref/i32\n    origin x == y\n    return a", "MisplacedSyntax_Kd 5:5 origin x == y")]
    [InlineData(Two + "specialize func two<i32>(a: ref/i32, b: ref/i32) -> ref/i32\n    origin z outlives x\n    origin q outlives y\n    return a", "MisplacedSyntax_Kd 3:5 origin z outlives x | MisplacedSyntax_Kd 4:5 origin q outlives y")]
    public void ASpecializationWritesNoRelation(string program, string records) => Assert.Equal(records, string.Join(" | ", DiagnosticCorpus.LocatedRecords(program + "\npublic func main() => ()\n")));

    // SPEC 8.13.2, 15.3.4: the inherited names are in scope in the body, whether or not the header writes them, so a nested function that declares one
    // again is an Error at its name, at any depth, also inside a Closure or in its own Constraint; another name is free, and so is each name where the
    // header inherits nothing. The last row: a reference of the nested header is the inherited Origin, which a local's Loan does not reach.
    [Theory]
    [InlineData("func pick<T>(a: ref{origin x}/T, b: ref{x}/T) -> ref{x}/T => a\nspecialize func pick<i32>(a: ref/i32, b: ref/i32) -> ref/i32\n    func inner(y: ref{origin x}/i32) -> ref{x}/i32 => y\n    let n: i32 = 1\n    return inner(n@ref)", "DuplicateBinding_Kd 3:30 x, first declaration")]
    [InlineData("func pick<T>(a: ref{origin x}/T, b: ref{x}/T) -> ref{x}/T => a\nspecialize func pick<i32>(a: ref/i32, b: ref/i32) -> ref/i32\n    func inner(y: ref{origin x}/i32, z: ref{origin w}/i32) -> ref{w}/i32\n        origin x outlives w\n        return y\n    return a", "DuplicateBinding_Kd 3:30 x, first declaration")]
    [InlineData("func pick<T>(a: ref{origin x}/T, b: ref/T) -> ref{x}/T => a\nspecialize func pick<i32>(a: ref/i32, b: ref/i32) -> ref/i32\n    func inner(y: ref{origin x}/i32) -> i32 => 0\n    _ = inner(b)\n    return a", "DuplicateBinding_Kd 3:30 x, first declaration")]
    [InlineData("func pick<T>(a: ref{origin x}/T, b: ref/T) -> ref{x}/T => a\nspecialize func pick<i32>(a: ref/i32, b: ref/i32) -> ref/i32\n    func inner(y: ref{origin w}/i32) -> i32 => 0\n    _ = inner(b)\n    return a", "")]
    [InlineData("func pick<T>(a: ref{origin x}/T, b: ref/T) -> ref{x}/T => a\nspecialize func pick<i32>(a: ref/i32, b: ref/i32) -> ref/i32\n    func inner(y: ref{origin x}/i32) -> ref{x}/i32 => y\n    let n: i32 = 1\n    _ = inner(n@ref)\n    return a", "DuplicateBinding_Kd 3:30 x, first declaration")]
    [InlineData("func pick<T>(a: ref{origin x}/T, b: ref/T) -> ref{x}/T => a\nspecialize func pick<i32>(a: ref/i32, b: ref/i32) -> ref/i32\n    func inner(y: ref{origin w}/i32) -> ref{w}/i32 => y\n    let n: i32 = 1\n    _ = inner(n@ref)\n    return a", "")]
    [InlineData("func pick<T>(a: ref{origin x}/T, b: ref/T) -> ref{x}/T => a\nspecialize func pick<i32>(a: ref/i32, b: ref/i32) -> ref/i32\n    let g = func [] (r: ref/i32) -> i32\n        func inner(y: ref{origin x}/i32) -> i32 => 0\n        return inner(r)\n    _ = g(b)\n    return a", "DuplicateBinding_Kd 4:34 x, first declaration")]
    [InlineData("func pick<T>(a: ref{origin x}/T, b: ref/T) -> ref{x}/T => a\nspecialize func pick<i32>(a: ref/i32, b: ref/i32) -> ref/i32\n    let g = func [] (r: ref/i32) -> i32\n        func inner(y: ref{origin w}/i32) -> i32 => 0\n        return inner(r)\n    _ = g(b)\n    return a", "")]
    [InlineData("struct Cursor {origin at}\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item\nfunc pick<T>(a: ref{origin x}/T, b: ref/T) -> ref{x}/T => a\nspecialize func pick<i32>(a: ref/i32, b: ref/i32) -> ref/i32\n    func inner(y: Cursor{origin x}) -> i32 => 0\n    return a", "DuplicateBinding_Kd 6:33 x, first declaration")]
    [InlineData("struct Cursor {origin at}\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item\nfunc pick<T>(a: ref{origin x}/T, b: ref/T) -> ref{x}/T => a\nspecialize func pick<i32>(a: ref/i32, b: ref/i32) -> ref/i32\n    func inner(y: Cursor{origin w}) -> i32 => 0\n    return a", "")]
    [InlineData("func pick<T>(a: ref{origin x}/T, b: ref/T) -> ref{x}/T => a\nspecialize func pick<i32>(a: ref{x}/i32, b: ref/i32) -> ref{x}/i32\n    func inner(y: ref{origin x}/i32) -> i32 => 0\n    _ = inner(b)\n    return a", "DuplicateBinding_Kd 3:30 x, first declaration")]
    [InlineData("func pick<T>(a: ref{origin x}/T, b: ref/T) -> ref{x}/T => a\nspecialize func pick<i32>(a: ref{x}/i32, b: ref/i32) -> ref{x}/i32\n    func inner(y: ref{origin w}/i32) -> i32 => 0\n    _ = inner(b)\n    return a", "")]
    [InlineData("func pick<T>(a: ref{origin x}/T, b: ref/T) -> ref{x}/T => a\nspecialize func pick<i32>(a: ref/i32, b: ref/i32) -> ref/i32\n    func outer(p: ref/i32) -> i32\n        func inner(y: ref{origin x}/i32) -> i32 => 0\n        return inner(p)\n    _ = outer(b)\n    return a", "DuplicateBinding_Kd 4:34 x, first declaration")]
    [InlineData("func pick<T>(a: ref{origin x}/T, b: ref/T) -> ref{x}/T => a\nspecialize func pick<i32>(a: ref/i32, b: ref/i32) -> ref/i32\n    func outer(p: ref{origin w}/i32) -> ref{w}/i32\n        func inner(y: ref{x}/i32) -> i32 => 0\n        return p\n    _ = outer(b)\n    return a", "")]
    [InlineData(Two + "specialize func two<i32>(a: ref/i32, b: ref/i32) -> ref/i32\n    func inner(p: ref{origin x}/i32, q: ref{origin y}/i32) -> ref{x}/i32 => p\n    return a", "DuplicateBinding_Kd 3:30 x, first declaration | DuplicateBinding_Kd 3:52 y, first declaration")]
    [InlineData("struct S\n    let v: i32\n    public func f<T>(self: ref{origin s}/Self, k: T) -> ref{s}/i32 => self.v\n    specialize func f<i32>(self: ref/Self, k: i32) -> ref/i32\n        func inner(p: ref{origin s}/i32) -> ref{s}/i32 => p\n        return self.v", "DuplicateBinding_Kd 5:34 s, first declaration")]
    [InlineData("struct S\n    let v: i32\n    public func f<T>(self: ref{origin s}/Self, k: T) -> ref{s}/i32 => self.v\n    specialize func f<i32>(self: ref/Self, k: i32) -> ref/i32\n        func inner(p: ref{origin w}/i32) -> ref{w}/i32 => p\n        return self.v", "")]
    [InlineData("func pick<T>(a: ref{origin x}/T, b: ref/T) -> ref{x}/T => a\nspecialize func pick<i32>(a: ref{x}/i64, b: ref/i32) -> ref/i32\n    func inner(y: ref{origin x}/i32) -> i32 => 0\n    return b", "SpecializationInputMismatch_Kd 2:17 pick<i32>(a: ref{x}/i64, b: ref/i32) -> ref/i32\n    func inner(y: ref{origin x}/i32) -> i32 => 0\n    return b")]
    [InlineData("func pick<T>(a: ref{origin x}/T, b: ref/T) -> ref{x}/T => a\nspecialize func pick<i32>(a: ref{z}/i32, b: ref/i32) -> ref/i32\n    func inner(y: ref{origin z}/i32, w: ref{origin x}/i32) -> i32 => 0\n    return a", "MissingOriginBinding_Kd 2:34 z | DuplicateBinding_Kd 3:52 x, first declaration")]
    [InlineData("contract Src\n    associate Item\nfunc pick<T>(a: ref{origin x}/T, b: ref/T) -> ref{x}/T => a\nspecialize func pick<i32>(a: ref/i32, b: ref/i32) -> ref/i32\n    func inner<U>(u: ref/U) -> i32\n        U is Src\n        U.(Src).Item is ref{origin x}/i32\n        return 0\n    return a", "DuplicateBinding_Kd 7:36 x, first declaration")]
    [InlineData("contract Src\n    associate Item\nfunc pick<T>(a: ref{origin x}/T, b: ref/T) -> ref{x}/T => a\nspecialize func pick<i32>(a: ref/i32, b: ref/i32) -> ref/i32\n    func inner<U>(u: ref/U) -> i32\n        U is Src\n        U.(Src).Item is ref{origin w}/i32\n        return 0\n    return a", "")]
    [InlineData("contract Src\n    associate Item\nfunc pick<T>(a: ref{origin x}/T, b: ref/T) -> ref{x}/T => a\nspecialize func pick<i32>(a: ref{x}/i64, b: ref/i32) -> ref/i32\n    func inner<U>(u: ref/U) -> i32\n        U is Src\n        U.(Src).Item is ref{origin x}/i32\n        return 0\n    return b", "SpecializationInputMismatch_Kd 4:17 pick<i32>(a: ref{x}/i64, b: ref/i32) -> ref/i32\n    func inner<U>(u: ref/U) -> i32\n        U is Src\n        U.(Src).Item is ref{origin x}/i32\n        return 0\n    return b")]
    [InlineData("func pick<T>(a: ref{origin x}/T, b: ref{x}/T) -> ref{x}/T => a\nspecialize func pick<i32>(a: ref{x}/i32, b: ref/i32) -> ref/i32\n    func inner(z: ref{x}/i32) -> i32 => 0\n    let n: i32 = 1\n    let k = inner(n@ref)\n    return b", "UnsatisfiedOriginRelation_Kd 5:19 n@ref, borrow that created the loan, ")]
    public void ANestedFunctionCannotDeclareAnInheritedName(string program, string records) => Assert.Equal(records, string.Join(" | ", DiagnosticCorpus.LocatedRecords(program + "\npublic func main() => ()\n")));

    // SPEC 15.3.4, 8.13.2: an Origin that only a Constraint of the original's declares is in scope in the clauses, the body and the nested headers, as
    // what the original's relations fix or as the one that they leave to every choice; it is no name of the header,
    // whoever binds the header's Types: a body that names their Origins asks for them again (the last rows).
    [Theory]
    [InlineData("contract Src\n    associate Item\nstruct Fix\n    Self is Src\n    associate Item is ref{static}/i32\n    let n: i32\nfunc g<T>(v: ref/T, y: ref/i32) -> i32\n    origin k == static\n    T is Src\n    T.(Src).Item is ref{origin k}/i32\n    return 0\nspecialize func g<Fix>(v: ref/Fix, y: ref/i32) -> i32\n    func inner(p: ref{k}/i32) -> ref{static}/i32 => p\n    return 1", "")]
    [InlineData("contract Src\n    associate Item\nstruct Fix\n    Self is Src\n    associate Item is ref{static}/i32\n    let n: i32\nfunc g<T>(v: ref/T, y: ref/i32) -> i32\n    origin k == static\n    T is Src\n    T.(Src).Item is ref{origin k}/i32\n    return 0\nspecialize func g<Fix>(v: ref/Fix, y: ref/i32) -> i32\n    func inner(p: ref{k}/i32) -> i32 => 0\n    let n: i32 = 1\n    _ = inner(n@ref)\n    return 1", "UnsatisfiedOriginRelation_Kd 15:15 n@ref, borrow that created the loan, ")]
    [InlineData("contract Src\n    associate Item\nstruct Fix\n    Self is Src\n    associate Item is ref{static}/i32\n    let n: i32\nfunc g<T>(v: ref/T, y: ref/i32) -> i32\n    origin k == static\n    T is Src\n    T.(Src).Item is ref{origin k}/i32\n    return 0\nspecialize func g<Fix>(v: ref/Fix, y => k: ref/i32) -> i32\n    func inner(p: ref{k}/i32) -> ref{static}/i32 => p\n    return 1", "DuplicateBinding_Kd 13:23 k")]
    [InlineData("contract Src\n    associate Item\nstruct Fix\n    Self is Src\n    associate Item is ref{static}/i32\n    let n: i32\nfunc g<T>(v: ref/T, y: ref{static}/i32) -> i32\n    origin k == static\n    T is Src\n    T.(Src).Item is ref{origin k}/i32\n    return 0\nspecialize func g<Fix>(v: ref/Fix, y: ref{k}/i32) -> i32\n    return 1", "MissingOriginBinding_Kd 12:43 k")]
    [InlineData("contract Src\n    associate Item\nstruct Fix\n    Self is Src\n    associate Item is ref{static}/i32\n    let n: i32\nfunc g<T>(v: ref/T, y: ref/i32) -> i32\n    origin k == static\n    T is Src\n    T.(Src).Item is ref{origin k}/i32\n    return 0\nspecialize func g<Fix>(v: ref/Fix, y: ref/i32) -> i32\n    func inner(p: ref{origin k}/i32) -> ref{k}/i32 => p\n    return 1", "DuplicateBinding_Kd 13:30 k, first declaration")]
    [InlineData("contract Src\n    associate Item\nstruct Fix\n    Self is Src\n    associate Item is ref{static}/i32\n    let n: i32\nfunc g<T>(v: ref/T, y: ref/i32) -> i32\n    origin k == static\n    T is Src\n    T.(Src).Item is ref{origin k}/i32\n    return 0\nspecialize func g<Fix>(v: ref/Fix, y: ref/i32) -> i32\n    func inner<U>(u: ref/U) -> i32\n        U is Src\n        U.(Src).Item is ref{origin k}/i32\n        return 0\n    return 1", "DuplicateBinding_Kd 15:36 k, first declaration")]
    [InlineData("contract Src\n    associate Item\nstruct Fix\n    Self is Src\n    associate Item is ref{static}/i32\n    let n: i32\nfunc g<T>(v: ref/T, y: ref/i32) -> i32\n    origin k == static\n    T is Src\n    T.(Src).Item is ref{origin k}/i32\n    return 0\nspecialize func g<Fix>(v: ref/Fix, y: ref/i32) -> i32\n    func inner(p: ref{origin w}/i32) -> ref{w}/i32 => p\n    return 1", "")]
    [InlineData("contract Src\n    associate Item\nstruct Fix\n    Self is Src\n    associate Item is ref{static}/i32\n    let n: i32\nstruct Cur {origin s}\n    let v: ref{s}/i32\nstruct Wr<T>\n    Self is Src\n    associate Item is Fix\n    let n: i32\nfunc g<T>(v: ref/T, y: ref{static}/i32) -> i32\n    origin k == static\n    T is Src\n    T.(Src).Item is ref{origin k}/i32\n    return 0\nspecialize func g<Fix>(v: ref/Fix, y: ref{k}/i32) -> i32\n    let q: Option<ref{y}/i32> = .None\n    return 1", "MissingOriginBinding_Kd 18:43 k")]
    [InlineData("contract Src\n    associate Item\nstruct Fix\n    Self is Src\n    associate Item is ref{static}/i32\n    let n: i32\nstruct Cur {origin s}\n    let v: ref{s}/i32\nstruct Wr<T>\n    Self is Src\n    associate Item is Fix\n    let n: i32\nfunc g<T>(v: ref/T, y: ref{static}/i32) -> i32\n    origin k == static\n    T is Src\n    T.(Src).Item is ref{origin k}/i32\n    return 0\nspecialize func g<Fix>(v: ref/Fix, y: ref/i32) -> i32\n    let q: Option<ref{y}/i32> = .None\n    return 1", "")]
    [InlineData("contract Src\n    associate Item\nstruct Fix\n    Self is Src\n    associate Item is ref{static}/i32\n    let n: i32\nstruct Cur {origin s}\n    let v: ref{s}/i32\nstruct Wr<T>\n    Self is Src\n    associate Item is Fix\n    let n: i32\nfunc g<T>(v: ref/T, y: i32) -> i32\n    origin k == static\n    T is Src\n    T.(Src).Item is ref{origin k}/i32\n    return 0\nspecialize func g<Wr<ref{k}/i32>.Item>(v: ref/Fix, y: i32) -> i32\n    return 1", "MissingOriginBinding_Kd 18:26 k")]
    [InlineData("contract Src\n    associate Item\nstruct Fix\n    Self is Src\n    associate Item is ref{static}/i32\n    let n: i32\nstruct Cur {origin s}\n    let v: ref{s}/i32\nstruct Wr<T>\n    Self is Src\n    associate Item is Fix\n    let n: i32\nfunc g<T>(v: ref/T, y: i32) -> i32\n    origin k == static\n    T is Src\n    T.(Src).Item is ref{origin k}/i32\n    return 0\nspecialize func g<Wr<ref{static}/i32>.Item>(v: ref/Fix, y: i32) -> i32\n    return 1", "")]
    public void TheNamesOfTheOriginalsConstraintsStandBehindTheHeader(string program, string records) => Assert.Equal(records, string.Join(" | ", DiagnosticCorpus.LocatedRecords(program + "\npublic func main() => ()\n")));

    // The Types of the last header of 8.13.2 in a program that is complete.
    internal static string InheritedHeader(string program)
    {
        var c = MinimalEmissionTest.Analyze(program + "\n()");
        Assert.True(c.Binding.Result.IsComplete && c.Analysis.IsVerified, program + "\n" + MinimalEmissionTest.Describe(c));
        var function = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Last(static x => x.InheritsContract);
        return string.Join(", ", function.Parameters.Select(static x => x.Type).Append(function.ReturnType!).Select(x => c.Binding.HoverTypeName(x.TypeOf()!)));
    }
}
