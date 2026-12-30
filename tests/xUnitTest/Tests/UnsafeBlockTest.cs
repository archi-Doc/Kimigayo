// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Xunit;

namespace XunitTest;

// SPEC 14.3: an Unsafe Block is a `do` whose Body has permission for unsafe operations: its value, its expected Type and its temporaries
// are a `do`'s, its permission ends with the Body, and no label names it and no transfer targets it. When its permission counts as used is
// UnnecessaryUnsafeBlockTest's.
public class UnsafeBlockTest
{
    private const string Declarations = """

        struct Node
            public var n: i32
            public init(n: i32) => self.n = n
        func three() -> i32 => 3
        func add(a: i32, b: i32) -> i32 => a + b
        func read(r: ref/i32) -> i32 => r
        func run(f: () -> ()) => f()
        unsafe func same(r: ref/i32) -> ref/i32 => r
        unsafe func bump(p: raw/i32) -> i32
            unsafe => *p += 1
            return 3
        public func main() => ()

        """;

    [Theory]
    [InlineData("func f(p: raw/i32) -> i32 => unsafe => *p")]
    [InlineData("func f(p: raw/i32) -> i32 => unsafe => return *p")]
    [InlineData("func f(p: raw/i32, n: isize) -> i32\n    return unsafe => p[0] + p[n - 1]")]
    [InlineData("func f(p: raw/i32) -> i32\n    let y = unsafe => *p\n    return y")]
    [InlineData("func f(p: raw/i32) -> i32 => add(unsafe => *p, 3)")]
    [InlineData("func f(p: raw/i32) -> i32 => 1 + unsafe => *p + 2")]
    [InlineData("func f(p: raw/i32) -> i64 => (unsafe => *p)@i64")]
    [InlineData("func f(p: raw/i32) -> i32 => if (unsafe => *p) > 5 => 1 else => 0")]
    [InlineData("func f(c: bool, p: raw/i32) -> i32 => if c => unsafe => *p else => 0")]
    [InlineData("func f(o: Option<raw/i32>) -> i32 => match o\n    .Some(let p) if (unsafe => *p@follow > 5) => unsafe => *p@follow\n    _ => 0")]
    [InlineData("func f(p: raw/i32) -> string => \"\\(unsafe => *p)!\"")]
    [InlineData("func f(p: raw/i32) -> (i32, [2 of i32]) => (unsafe => *p, [unsafe => p[0], unsafe => p[1]])")]
    // The expected Type reaches the Body's value, and so does Never.
    [InlineData("func f(p: raw/i32) -> Option<i64> => unsafe => .Some((*p)@i64)")]
    [InlineData("func f(p: raw/i32) -> i32\n    let v: i32 = unsafe\n        let q = p\n        return *q\n    ()")]
    // A Place is taken inside, a borrow of a raw Place leaves the Body.
    [InlineData("func f(p: raw/Node) -> i32\n    let r = unsafe => (*p)@ref\n    return r.n + unsafe => (*p).n")]
    [InlineData("func f<T>(p: raw/T, r: ref{origin a}/i32) -> ref{a}/T => unsafe => (*p)@ref")]
    // An `exit` goes to the construct around the block: a `do`, whose value it gives, or a loop.
    [InlineData("func f(p: raw/i32, c: bool) -> i32\n    let v = do\n        if c => exit 1\n        unsafe\n            let q = p\n            exit *q\n    return v")]
    [InlineData("func f(p: raw/i32) -> isize\n    var n: isize = 0\n    loop\n        unsafe\n            if p[n] == 0 => exit\n        n += 1\n    return n")]
    // A value nobody takes is discarded, by a line of a body and by a Unit result fixed before the body.
    [InlineData("func f(p: raw/i32)\n    unsafe => bump(p)\n    unsafe\n        bump(p)")]
    [InlineData("func f(p: raw/i32) => run(func () => unsafe => bump(p))")]
    [InlineData("group Seed\n    public let place: raw/i32 = Raw.allocate<i32>(1)\nfunc f(x: i32 = unsafe => *Seed.place) -> i32 => x + 2\nfunc g() -> i32 => f()")]
    public void TheBodyGivesItsValueWithPermission(string source)
        => Assert.Empty(DiagnosticCorpus.LocatedRecords(source.ReplaceLineEndings("\n") + Declarations.ReplaceLineEndings("\n")));

    [Theory]
    // The permission ends with the Body: at an argument's comma, at a parenthesis, at a Function Boundary.
    [InlineData("func f(p: raw/i32) -> i32 => add(unsafe => *p, *p)", "UnsafeBlockRequired_Kd 1")]
    [InlineData("func f(p: raw/i32) -> i32 => (unsafe => *p) + *p", "UnsafeBlockRequired_Kd 1")]
    [InlineData("func f(p: raw/i32)\n    let g = unsafe => func () -> i32 => *p\n    _ = g()", "UnnecessaryUnsafeBlock_Kd 2 | UnsafeBlockRequired_Kd 2")]
    [InlineData("func f(p: raw/i32) -> i32 => unsafe => 1 + unsafe => *p", "UnnecessaryUnsafeBlock_Kd 1")]
    [InlineData("func f(x: i32) -> i32 => unsafe => x + 1", "UnnecessaryUnsafeBlock_Kd 1")]
    // A Body gives a value and no Place; a borrow of one of its temporaries does not leave it (SPEC 14.2.1).
    [InlineData("func f(p: raw/Node) -> i32 => (unsafe => *p).n", "TransferRequired_Kd 1")]
    [InlineData("func f(p: raw/i32)\n    (unsafe => *p) = 5", "InvalidAssignment_Kd 2")]
    [InlineData("func f() -> i32 => read(unsafe => same(three()))", "ComparisonLoanConflict_Kd 1")]
    // An indented Body gives Unit, and its lines are discarded; no transfer targets the block (SPEC 14.2.2, 14.5.2).
    [InlineData("func f(p: raw/i32) -> i32\n    unsafe => *p", "FunctionFallthrough_Kd 2")]
    [InlineData("func f(p: raw/i32)\n    let v: i32 = unsafe\n        let q = p\n        *q", "TypeMismatch_Kd 2")]
    [InlineData("func f(p: raw/i32)\n    let v = unsafe\n        bump(p)", "DiscardedTail_Kd 3")]
    [InlineData("func f(p: raw/i32)\n    let v: i32 = unsafe\n        exit *p", "InvalidJumpTarget_Kd 3")]
    [InlineData("func f(p: raw/i32) -> i32 => label a: unsafe => *p", "LabelTargetExpected_Kd 1")]
    // Its value is used as a `do`'s is, also where a discarding Type would fit Unit.
    [InlineData("func f(p: raw/i32)\n    let u: () = unsafe => bump(p)", "NoApplicableOverload_Kd 2")]
    [InlineData("func f(p: raw/i32)\n    let g = func () => unsafe => bump(p)\n    let u: () = g()", "TypeMismatch_Kd 3")]
    // A header expression groups it (SPEC F.4.4).
    [InlineData("func f(p: raw/bool)\n    if unsafe => *p => ()", "MisplacedSyntax_Kd 2")]
    public void WhatTheBodyDoesNotGiveOrPermitIsReported(string source, string records)
        => Assert.Equal(records, string.Join(" | ", DiagnosticCorpus.LocatedRecords(source.ReplaceLineEndings("\n") + Declarations.ReplaceLineEndings("\n")).Select(static x => x[..x.IndexOf(':')]).Order(StringComparer.Ordinal)));

    // The value is delivered once and the Body's temporaries end with it: a buffer with its accessors in one line each, a Case and a string
    // taken in initializers, a default argument and a loop that an `exit` inside the block ends.
    [Fact]
    public void ValuesLeaveTheBlockAtRunTime()
    {
        ScalarEmissionTest.EmitFixture(
            "UnsafeBlockValues",
            """
            struct Buffer<T>
                let data: raw/T
                var count: isize = 0
                public init(capacity: isize) => unsafe => self.data = Raw.allocate<T>(capacity)
                public func push(self: uniq/Self, value: T)
                    unsafe => Raw.initialize(self.data + self.count, value@move)
                    self.count += 1
                public func at(self: ref/Self, index: isize) -> ref/T => unsafe => self.data[index]@ref
                public func find(self: ref/Self, index: isize) -> Option<ref/T> => if index < self.count => unsafe => .Some(self.data[index]@ref) else => .None
                public func edit(self: uniq/Self, index: isize) -> uniq/T => unsafe => self.data[index]@uniq
                public func all(self: ref/Self) -> Slice<T> => unsafe => Raw.slice(self.data, self.count)
                drop
                    while self.count > 0
                        self.count -= 1
                        unsafe => _ = self.data[self.count]@move
                    unsafe => Raw.release(self.data)
            struct Resource
                public let n: i32
                public init(n: i32) => self.n = n
                drop => Console.writeLine("drop \(self.n)")
            enum Slot
                Empty
                Used(raw/i32)
            group Pool
                public var slot: Slot = unsafe => .Used(Raw.allocate<i32>(1))
                public let seed: raw/i32 = Raw.allocate<i32>(1)
            func plus(x: i32 = unsafe => *Pool.seed) -> i32 => x + 2
            func length(p: raw/i32) -> isize
                var n: isize = 0
                loop
                    unsafe
                        if p[n] == 0 => exit
                    n += 1
                return n
            func value(r: Resource) -> i32 => r.n
            public func main()
                var b = Buffer<Resource>.init(4)
                b.push(Resource.init(1))
                b.push(Resource.init(2))
                Console.writeLine("\(b.at(1).n) \(match b.find(2)
                    .Some(let r) => r.n
                    .None => 0
                )")
                _ = b.edit(0)@follow@exchange(Resource.init(3))
                for r in b.all() => Console.writeLine("\(r.n)")
                unsafe => *Pool.seed = 5
                Console.writeLine("\(plus()) \(plus(1))")
                match Pool.slot
                    .Empty => ()
                    .Used(let p)
                        unsafe => *p@follow = 0
                        Console.writeLine("\(length(p@follow))")
                Console.writeLine("\(1 + unsafe => value(Resource.init(*Pool.seed)) + 1)")
                let kept = Raw.allocate<string>(1)
                unsafe => Raw.initialize(kept, "text \(plus())")
                let text = unsafe => (*kept)@move
                unsafe => Raw.release(kept)
                Console.writeLine(text)
            """,
            "2 0\ndrop 1\n3\n2\n7 3\n0\ndrop 5\n7\ntext 7\ndrop 2\ndrop 3\n");
    }
}
