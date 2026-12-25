// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// SPEC 11.8, 15.6, 15.6.5: a shared Borrow anchored in immutable static storage has Origin `static`, and one of a mutable static's storage a finite Origin.
public partial class OriginRelationDiagnosticTest
{
    private const string StaticKeep = "group H\n    public func st(x: ref/i32 during static) -> i32 => x@follow\n";

    // A Borrow that `match` or `for` makes of a static, each `let` form with its `var` twin: the Field, its `storage` in its own accessor, a part (an
    // element, a payload, a handle's payload: own steps, 15.6.2), a generic container's Field, and in another static's initializer. `static` satisfies the
    // `during static` that each form asks, and the Owned environment of a returned Closure (capture). A getter's result is no static storage (getter-i).
    // slot: the Origin is the slot's, whatever the slot stores (13.5.6), so `storage@ref` of a `var` that stores a reference is finite too, and one of an
    // instance Property's lasts as long as its receiver, not as long as the stored reference.
    // temporary: so is the Temporary Place of a value (a copy, an `if`, a getter's result, a range, a length) read from what outlives it. A common Function
    // made from the Borrow would keep it with no Origin that shows it (native); one for its statement alone is valid.
    // written, implicit, closure-storage, part: any other Borrow of a `let` static is lent alike (11.8's `limitRef`); of a `var` one it is P42's limit.
    // Unsupported at a declaration is the storage limit of statics that are mutable or not scalar (PLAN G197).
    [Theory]
    [InlineData("match-v", StaticKeep + "group G\n    public let k: i32 = 4\nfunc f() -> i32\n    match G.k\n        let x => return H.st(x)\n", "")]
    [InlineData("match-i", StaticKeep + "group G\n    public var k: i32 = 4\nfunc f() -> i32\n    match G.k\n        let x => return H.st(x)\n", "Unsupported@4:12 UnsatisfiedOriginRelation@7:30")]
    [InlineData("for-v", StaticKeep + "group G\n    public let a: [2 of i32] = [4, 5]\nfunc f() -> i32\n    for x in G.a => return H.st(x)\n    return 0\n", "Unsupported@4:12")]
    [InlineData("for-i", StaticKeep + "group G\n    public var a: [2 of i32] = [4, 5]\nfunc f() -> i32\n    for x in G.a => return H.st(x)\n    return 0\n", "Unsupported@4:12 UnsatisfiedOriginRelation@6:33")]
    [InlineData("storage-v", StaticKeep + "group G\n    public let k: i32 = 4\n        get() -> i32\n            match storage\n                let x => return H.st(x)\n", "")]
    [InlineData("storage-i", StaticKeep + "group G\n    public var k: i32 = 4\n        get() -> i32\n            match storage\n                let x => return H.st(x)\n        set(value: i32) -> () => storage = value\n", "Unsupported@4:12 UnsatisfiedOriginRelation@7:38")]
    [InlineData("payload-v", "group G\n    public let o: Option<i32> = .Some(4)\nfunc f() -> ref/i32 during static\n    match G.o\n        .Some(let x) => return x\n        .None => $abort(\"none\")\n", "Unsupported@2:12")]
    [InlineData("payload-i", "group G\n    public var o: Option<i32> = .Some(4)\nfunc f() -> ref/i32 during static\n    match G.o\n        .Some(let x) => return x\n        .None => $abort(\"none\")\n", "Unsupported@2:12 UnsatisfiedOriginRelation@5:32")]
    [InlineData("handle-v", "struct S\n    public var x: i32\n    public init(x: i32) => self.x = x\ngroup G\n    public let h: rc/S = S.init(4)@rc\nfunc f() -> ref/i32 during static\n    match G.h.x\n        let x => return x\n", "Unsupported@5:12")]
    [InlineData("handle-i", "struct S\n    public var x: i32\n    public init(x: i32) => self.x = x\ngroup G\n    public var h: rc/S = S.init(4)@rc\nfunc f() -> ref/i32 during static\n    match G.h.x\n        let x => return x\n", "Unsupported@5:12 UnsatisfiedOriginRelation@8:25")]
    [InlineData("capture-v", "group G\n    public let k: i32 = 4\nfunc g() -> () -> i32\n    match G.k\n        let x\n            let c = func [x] () -> i32 => x@follow\n            return c@move\n", "")]
    [InlineData("capture-i", "group G\n    public var k: i32 = 4\nfunc g() -> () -> i32\n    match G.k\n        let x\n            let c = func [x] () -> i32 => x@follow\n            return c@move\n", "Unsupported@2:12 UnsatisfiedConstraint@7:20")]
    [InlineData("initializer-v", StaticKeep + "group P\n    public let k: i32 = 4\ngroup G\n    public let j: i32 = match P.k\n        let x => H.st(x)\n", "")]
    [InlineData("initializer-i", StaticKeep + "group P\n    public var k: i32 = 4\ngroup G\n    public let j: i32 = match P.k\n        let x => H.st(x)\n", "Unsupported@4:12 UnsatisfiedOriginRelation@7:23")]
    [InlineData("initializer-option-v", "group P\n    public let opt: Option<i32> = .Some(1)\ngroup G\n    public let k: Option<ref/i32 during static> = match P.opt\n        .Some(let r) => .Some(r)\n        .None => .None\n", "Unsupported@2:12 Unsupported@4:12")]
    [InlineData("initializer-option-i", "group P\n    public var opt: Option<i32> = .Some(1)\ngroup G\n    public let k: Option<ref/i32 during static> = match P.opt\n        .Some(let r) => .Some(r)\n        .None => .None\n", "Unsupported@2:12 Unsupported@4:12 UnsatisfiedOriginRelation@5:31")]
    [InlineData("container-v", "struct C<T>\n    public init() => ()\n    public group S\n        public let k: i32 = 3\nfunc f() -> ref/i32 during static\n    match C<i32>.S.k\n        let x => return x\n", "Unsupported@4:16")]
    [InlineData("container-i", "struct C<T>\n    public init() => ()\n    public group S\n        public var k: i32 = 3\nfunc f() -> ref/i32 during static\n    match C<i32>.S.k\n        let x => return x\n", "Unsupported@4:16 UnsatisfiedOriginRelation@7:25")]
    [InlineData("getter-i", "group G\n    public let k: i32 = 4\n        get() -> i32 => 5\nfunc f() -> ref/i32 during static => G.k@ref\n", "UnsatisfiedOriginRelation@4:38")]
    [InlineData("slot-v", "open struct D\n    public init() => ()\ngroup G\n    public let r: ref/i32 during static = $abort(\"no\")\n        get() -> ref/i32 during static\n            let x: ref/(ref/i32 during static) during static = storage@ref\n            return storage\n", "Unsupported@4:12")]
    [InlineData("slot-i", "open struct D\n    public init() => ()\ngroup G\n    public var r: ref/i32 during static = $abort(\"no\")\n        get() -> ref/i32 during static\n            let x: ref/(ref/i32 during static) during static = storage@ref\n            return storage\n", "Unsupported@4:12 UnsatisfiedOriginRelation@6:64")]
    [InlineData("slot-view-v", "open struct D\n    public init() => ()\ngroup G\n    public let r: objref/D during static = $abort(\"no\")\n        get() -> objref/D during static\n            let x: ref/(objref/D during static) during static = storage@ref\n            return storage\n", "Unsupported@4:12")]
    [InlineData("slot-view-i", "open struct D\n    public init() => ()\ngroup G\n    public var r: objref/D during static = $abort(\"no\")\n        get() -> objref/D during static\n            let x: ref/(objref/D during static) during static = storage@ref\n            return storage\n", "Unsupported@4:12 UnsatisfiedOriginRelation@6:65")]
    [InlineData("slot-instance-v", "struct H {s}\n    public var r: ref/i32 during s\n        get(self: ref/Self) -> ref/i32 during s\n            let x: ref/(ref/i32 during s) during self = storage@ref\n            return storage\n    public init(r: ref/i32 during s) => self.r = r\n", "")]
    [InlineData("slot-instance-i", "struct H {s}\n    public var r: ref/i32 during s\n        get(self: ref/Self) -> ref/i32 during s\n            let x: ref/(ref/i32 during s) during s = storage@ref\n            return storage\n    public init(r: ref/i32 during s) => self.r = r\n", "UnprovenOriginRelation@4:54")]
    [InlineData("temporary-copy-v", "func mk(x: ref/(ref/i32 during s) during a) -> ref/(ref/i32 during s) during a => x\nfunc f(p: ref/i32 during static) -> i32 => mk(p@copy@ref)@follow@follow\n", "")]
    [InlineData("temporary-copy-i", "func mk(x: ref/(ref/i32 during static) during static) -> () -> i32 => func [x] () -> i32 => x@follow@follow\nfunc f(p: ref/i32 during static) -> () -> i32 => mk(p@copy@ref)\n", "UnsatisfiedOriginRelation@2:53")]
    [InlineData("temporary-if-v", "func mk(x: ref/(ref/i32 during s) during a) -> ref/(ref/i32 during s) during a => x\nfunc f(p: ref/i32 during static, b: bool) -> i32 => mk((if b => p else => p)@ref)@follow@follow\n", "")]
    [InlineData("temporary-if-i", "func mk(x: ref/(ref/i32 during static) during static) -> () -> i32 => func [x] () -> i32 => x@follow@follow\nfunc f(p: ref/i32 during static, b: bool) -> () -> i32 => mk((if b => p else => p)@ref)\n", "UnsatisfiedOriginRelation@2:62")]
    [InlineData("temporary-getter-v", "func mk(x: ref/(ref/i32 during s) during a) -> ref/(ref/i32 during s) during a => x\ngroup G\n    public computed c: ref/i32 during static\n        get() -> ref/i32 during static\n            return $abort(\"no\")\nfunc f() -> i32 => mk(G.c@ref)@follow@follow\n", "")]
    [InlineData("temporary-getter-i", "func mk(x: ref/(ref/i32 during static) during static) -> () -> i32 => func [x] () -> i32 => x@follow@follow\ngroup G\n    public computed c: ref/i32 during static\n        get() -> ref/i32 during static\n            return $abort(\"no\")\nfunc f() -> () -> i32 => mk(G.c@ref)\n", "UnsatisfiedOriginRelation@6:29")]
    [InlineData("temporary-range-v", "func mk(x: ref/(Slice<i32> during s) during a) -> i32 => 1\nfunc f(p: Slice<i32> during static) -> i32 => mk(p[0..1]@ref)\n", "")]
    [InlineData("temporary-range-i", "func mk(x: ref/(Slice<i32> during static) during static) -> () -> i32 => func [x] () -> i32 => 1\nfunc f(p: Slice<i32> during static) -> () -> i32 => mk(p[0..1]@ref)\n", "UnsatisfiedOriginRelation@2:56")]
    [InlineData("temporary-length-v", "func mk(x: ref/isize during a) -> i32 => 1\nfunc f(p: Slice<i32> during static) -> i32 => mk(p.length@ref)\n", "")]
    [InlineData("temporary-length-i", "func mk(x: ref/isize during static) -> () -> i32 => func [x] () -> i32 => 1\nfunc f(p: Slice<i32> during static) -> () -> i32 => mk(p.length@ref)\n", "UnsatisfiedOriginRelation@2:56")]
    [InlineData("written-v", "group G\n    public let k: i32 = 4\nfunc f() -> ref/i32 during static => G.k@ref\n", "")]
    [InlineData("written-i", "group G\n    public var k: i32 = 4\nfunc f() -> ref/i32 during static => G.k@ref\n", "Unsupported@2:12 Unsupported@3:38")]
    [InlineData("implicit-v", StaticKeep + "group G\n    public let k: i32 = 4\nfunc f() -> i32 => H.st(G.k)\n", "")]
    [InlineData("implicit-i", StaticKeep + "group G\n    public var k: i32 = 4\nfunc f() -> i32 => H.st(G.k)\n", "Unsupported@4:12 Unsupported@5:25")]
    [InlineData("closure-storage-v", "group G\n    public let n: i32 = 4\n        get() -> i32\n            let g = func () -> ref/i32 during static => storage@ref\n            return g()@follow\n", "")]
    [InlineData("closure-storage-i", "group G\n    public var n: i32 = 4\n        get() -> i32\n            let g = func () -> ref/i32 during static => storage@ref\n            return g()@follow\n        set(value: i32) -> () => storage = value\n", "Unsupported@2:12 Unsupported@4:57")]
    [InlineData("part-v", "struct S\n    public var x: i32 = 4\n    public init() => ()\ngroup G\n    public let p: S = S.init()\nfunc f() -> ref/i32 during static => G.p.x@ref\n", "Unsupported@5:12")]
    [InlineData("part-i", "struct S\n    public var x: i32 = 4\n    public init() => ()\ngroup G\n    public var p: S = S.init()\nfunc f() -> ref/i32 during static => G.p.x@ref\n", "Unsupported@5:12 Unsupported@6:38")]
    [InlineData("getter-part-i", "struct S\n    public var x: i32 = 4\n    public init() => ()\ngroup G\n    public computed p: S\n        get() -> S => S.init()\nfunc f() -> ref/i32 during static => G.p.x@ref\n", "UnsatisfiedOriginRelation@7:38")]
    public void AStaticAnchorsTheBorrowsOfItsStorage(string form, string source, string records)
        => AssertPositions(form, source, records);
}
