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
    // closure-storage, -inferred, -out: a Closure in an accessor forms its own Borrows of a static var's `storage` (7.7.2), which its body
    // bounds as it bounds a Borrow of `G.n` there, however they leave it (a match's binding: ClosureResultOriginTest).
    // written, implicit, part: any other Borrow of a static is lent alike (11.8's `limitRef`); so is one that leaves by a declared
    // Type (expected), a Case payload, a case adaptation, a generic call's result, a store through a parameter, a default, whose own body
    // bounds it, another static's initializer (stored), an owning handle's payload (15.6.2: an own step) or an upcast (15.6.4: a relation
    // that carries a `var` one to a fixed Origin is Refuted).
    // Unsupported at a declaration is the storage limit of a static whose Type needs a drop or that stands in a generic container's group (PLAN P42).
    [Theory]
    [InlineData("match-v", StaticKeep + "group G\n    public let k: i32 = 4\nfunc f() -> i32\n    match G.k\n        let x => return H.st(x)\n", "")]
    [InlineData("match-i", StaticKeep + "group G\n    public var k: i32 = 4\nfunc f() -> i32\n    match G.k\n        let x => return H.st(x)\n", "UnsatisfiedOriginRelation@7:30")]
    [InlineData("for-v", StaticKeep + "group G\n    public let a: [2 of i32] = [4, 5]\nfunc f() -> i32\n    for x in G.a => return H.st(x)\n    return 0\n", "")]
    [InlineData("for-i", StaticKeep + "group G\n    public var a: [2 of i32] = [4, 5]\nfunc f() -> i32\n    for x in G.a => return H.st(x)\n    return 0\n", "UnsatisfiedOriginRelation@6:33")]
    [InlineData("storage-v", StaticKeep + "group G\n    public let k: i32 = 4\n        get() -> i32\n            match storage\n                let x => return H.st(x)\n", "")]
    [InlineData("storage-i", StaticKeep + "group G\n    public var k: i32 = 4\n        get() -> i32\n            match storage\n                let x => return H.st(x)\n        set(value: i32) -> () => storage = value\n", "UnsatisfiedOriginRelation@7:38")]
    [InlineData("payload-v", "group G\n    public let o: Option<i32> = .Some(4)\nfunc f() -> ref/i32 during static\n    match G.o\n        .Some(let x) => return x\n        .None => $abort(\"none\")\n", "")]
    [InlineData("payload-i", "group G\n    public var o: Option<i32> = .Some(4)\nfunc f() -> ref/i32 during static\n    match G.o\n        .Some(let x) => return x\n        .None => $abort(\"none\")\n", "UnsatisfiedOriginRelation@5:32")]
    [InlineData("handle-v", "struct S\n    public var x: i32\n    public init(x: i32) => self.x = x\ngroup G\n    public let h: rc/S = S.init(4)@rc\nfunc f() -> ref/i32 during static\n    match G.h.x\n        let x => return x\n", "Unsupported@5:12")]
    [InlineData("handle-i", "struct S\n    public var x: i32\n    public init(x: i32) => self.x = x\ngroup G\n    public var h: rc/S = S.init(4)@rc\nfunc f() -> ref/i32 during static\n    match G.h.x\n        let x => return x\n", "Unsupported@5:12 UnsatisfiedOriginRelation@8:25")]
    [InlineData("capture-v", "group G\n    public let k: i32 = 4\nfunc g() -> () -> i32\n    match G.k\n        let x\n            let c = func [x] () -> i32 => x@follow\n            return c@move\n", "")]
    [InlineData("capture-i", "group G\n    public var k: i32 = 4\nfunc g() -> () -> i32\n    match G.k\n        let x\n            let c = func [x] () -> i32 => x@follow\n            return c@move\n", "UnsatisfiedConstraint@7:20")]
    [InlineData("initializer-v", StaticKeep + "group P\n    public let k: i32 = 4\ngroup G\n    public let j: i32 = match P.k\n        let x => H.st(x)\n", "")]
    [InlineData("initializer-i", StaticKeep + "group P\n    public var k: i32 = 4\ngroup G\n    public let j: i32 = match P.k\n        let x => H.st(x)\n", "UnsatisfiedOriginRelation@7:23")]
    [InlineData("initializer-option-v", "group P\n    public let opt: Option<i32> = .Some(1)\ngroup G\n    public let k: Option<ref/i32 during static> = match P.opt\n        .Some(let r) => .Some(r)\n        .None => .None\n", "")]
    [InlineData("initializer-option-i", "group P\n    public var opt: Option<i32> = .Some(1)\ngroup G\n    public let k: Option<ref/i32 during static> = match P.opt\n        .Some(let r) => .Some(r)\n        .None => .None\n", "UnsatisfiedOriginRelation@5:31")]
    [InlineData("container-v", "struct C<T>\n    public init() => ()\n    public group S\n        public let k: i32 = 3\nfunc f() -> ref/i32 during static\n    match C<i32>.S.k\n        let x => return x\n", "Unsupported@4:16")]
    [InlineData("container-i", "struct C<T>\n    public init() => ()\n    public group S\n        public var k: i32 = 3\nfunc f() -> ref/i32 during static\n    match C<i32>.S.k\n        let x => return x\n", "Unsupported@4:16 UnsatisfiedOriginRelation@7:25")]
    [InlineData("getter-i", "group G\n    public let k: i32 = 4\n        get() -> i32 => 5\nfunc f() -> ref/i32 during static => G.k@ref\n", "UnsatisfiedOriginRelation@4:38")]
    [InlineData("slot-v", "open struct D\n    public init() => ()\ngroup G\n    public let r: ref/i32 during static = $abort(\"no\")\n        get() -> ref/i32 during static\n            let x: ref/(ref/i32 during static) during static = storage@ref\n            return storage\n", "")]
    [InlineData("slot-i", "open struct D\n    public init() => ()\ngroup G\n    public var r: ref/i32 during static = $abort(\"no\")\n        get() -> ref/i32 during static\n            let x: ref/(ref/i32 during static) during static = storage@ref\n            return storage\n", "UnsatisfiedOriginRelation@6:64")]
    [InlineData("slot-view-v", "open struct D\n    public init() => ()\ngroup G\n    public let r: objref/D during static = $abort(\"no\")\n        get() -> objref/D during static\n            let x: ref/(objref/D during static) during static = storage@ref\n            return storage\n", "")]
    [InlineData("slot-view-i", "open struct D\n    public init() => ()\ngroup G\n    public var r: objref/D during static = $abort(\"no\")\n        get() -> objref/D during static\n            let x: ref/(objref/D during static) during static = storage@ref\n            return storage\n", "UnsatisfiedOriginRelation@6:65")]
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
    [InlineData("metadata-field-v", "func rd(x: ref/isize) -> isize => x@follow\nfunc f(p: Slice<i32> during static) -> isize => rd(p.indices.start@ref)\n", "")]
    [InlineData("metadata-field-i", "func mk(x: ref/isize during static) -> () -> isize => func [x] () -> isize => x@follow\nfunc f(p: ref/Array<i32> during static) -> () -> isize => mk(p.indices.start@ref)\n", "UnsatisfiedOriginRelation@2:62")]
    [InlineData("metadata-typed-i", "func mk(x: ref/isize during static) -> () -> isize => func [x] () -> isize => x@follow\nfunc f(p: ref/([2 of i32]) during static) -> () -> isize => mk(p.indices.end@ref/isize)\n", "UnsatisfiedOriginRelation@2:64")]
    [InlineData("length-case-i", "func mk(x: ref/isize during static) -> () -> i32 => func [x] () -> i32 => 1\ngroup G\n    public let a: [2 of i32] = [4, 5]\nfunc f<s/T>(d: s/T) -> () -> i32\n    s is ref\n    return mk(G.a.length@s)\n", "UnsatisfiedOriginRelation@6:15")]
    [InlineData("range-typed-i", "func mk(x: ref/(Slice<i32> during static) during static) -> () -> i32 => func [x] () -> i32 => 1\ngroup G\n    public let a: [2 of i32] = [4, 5]\nfunc f() -> () -> i32 => mk(G.a[0..1]@ref/(Slice<i32>))\n", "UnsatisfiedOriginRelation@4:29")]
    [InlineData("range-array-i", "func mk(x: ref/(Slice<i32> during static) during static) -> () -> i32 => func [x] () -> i32 => 1\ngroup G\n    public let a: Array<i32> = [4, 5]\nfunc f() -> () -> i32 => mk(G.a[0..1]@ref/(Slice<i32>))\n", "Unsupported@3:12 UnsatisfiedOriginRelation@4:29")]
    [InlineData("range-case-i", "func mk(x: ref/(Slice<i32> during static) during static) -> () -> i32 => func [x] () -> i32 => 1\ngroup G\n    public let a: [2 of i32] = [4, 5]\nfunc f<s/T>(d: s/T) -> () -> i32\n    s is ref\n    return mk(G.a[0..1]@s)\n", "UnsatisfiedOriginRelation@6:15")]
    [InlineData("written-v", "group G\n    public let k: i32 = 4\nfunc f() -> ref/i32 during static => G.k@ref\n", "")]
    [InlineData("written-i", "group G\n    public var k: i32 = 4\nfunc f() -> ref/i32 during static => G.k@ref\n", "UnsatisfiedOriginRelation@3:38")]
    [InlineData("implicit-v", StaticKeep + "group G\n    public let k: i32 = 4\nfunc f() -> i32 => H.st(G.k)\n", "")]
    [InlineData("implicit-i", StaticKeep + "group G\n    public var k: i32 = 4\nfunc f() -> i32 => H.st(G.k)\n", "UnsatisfiedOriginRelation@5:25")]
    [InlineData("closure-storage-v", "group G\n    public let n: i32 = 4\n        get() -> i32\n            let g = func () -> ref/i32 during static => storage@ref\n            return g()@follow\n", "")]
    [InlineData("closure-storage-i", "group G\n    public var n: i32 = 4\n        get() -> i32\n            let g = func () -> ref/i32 during static => storage@ref\n            return g()@follow\n        set(value: i32) -> () => storage = value\n", "UnsatisfiedOriginRelation@4:57")]
    [InlineData("closure-inferred-i", "group G\n    public var n: i32 = 4\n        get() -> i32\n            let c = func [] () => storage@ref\n            let p = c()\n            storage = 5\n            return p@follow\n", "UnsatisfiedOriginRelation@4:35")]
    [InlineData("closure-inferred-v", "group G\n    public var n: i32 = 4\n        get() -> i32\n            let c = func [] () => storage@ref@follow\n            let p = c()\n            storage = 5\n            return p\n", "")]
    [InlineData("closure-out-i", "group G\n    public var n: i32 = 4\n        get() -> i32\n            let z: i32 = 0\n            var r = z@ref\n            let w = r@uniq\n            var c = func [w] () => w@follow = storage@ref\n            c()\n            storage = 5\n            return r@follow\n", "UnsatisfiedOriginRelation@7:47")]
    [InlineData("part-v", "struct S\n    public var x: i32 = 4\n    public init() => ()\ngroup G\n    public let p: S = S.init()\nfunc f() -> ref/i32 during static => G.p.x@ref\n", "")]
    [InlineData("part-i", "struct S\n    public var x: i32 = 4\n    public init() => ()\ngroup G\n    public var p: S = S.init()\nfunc f() -> ref/i32 during static => G.p.x@ref\n", "UnsatisfiedOriginRelation@6:38")]
    [InlineData("expected-v", "group G\n    public let k: i32 = 4\nfunc f() -> ref/i32 during static\n    let x: ref/i32 during static = G.k\n    return x\n", "")]
    [InlineData("expected-i", "group G\n    public var k: i32 = 4\nfunc f() -> ref/i32 during static\n    let x: ref/i32 during static = G.k\n    return x\n", "UnsatisfiedOriginRelation@4:36")]
    [InlineData("case-v", "group G\n    public let k: i32 = 4\nfunc f() -> Option<ref/i32 during static> => .Some(G.k)\n", "")]
    [InlineData("case-i", "group G\n    public var k: i32 = 4\nfunc f() -> Option<ref/i32 during static> => .Some(G.k)\n", "UnsatisfiedOriginRelation@3:52")]
    [InlineData("adaptation-v", "group G\n    public let k: i32 = 4\nfunc f<s/T>(a: s/T) -> ref/i32 during static\n    s is ref\n    return G.k@s\n", "")]
    [InlineData("adaptation-i", "group G\n    public var k: i32 = 4\nfunc f<s/T>(a: s/T) -> ref/i32 during static\n    s is ref\n    return G.k@s\n", "UnsatisfiedOriginRelation@5:12")]
    [InlineData("generic-v", "group G\n    public let k: i32 = 4\nfunc id<T>(x: T) -> T => x@move\nfunc f() -> ref/i32 during static => id(G.k@ref)\n", "")]
    [InlineData("generic-i", "group G\n    public var k: i32 = 4\nfunc id<T>(x: T) -> T => x@move\nfunc f() -> ref/i32 during static => id(G.k@ref)\n", "UnsatisfiedOriginRelation@4:38")]
    [InlineData("parameter-v", "group G\n    public let k: i32 = 4\nfunc f(a: ref/i32, t: uniq/(ref/i32 during a)) => t@follow = G.k@ref\n", "")]
    [InlineData("parameter-i", "group G\n    public var k: i32 = 4\nfunc f(a: ref/i32, t: uniq/(ref/i32 during a)) => t@follow = G.k@ref\n", "UnsatisfiedOriginRelation@3:62")]
    [InlineData("default-v", "group G\n    public let k: i32 = 4\nfunc f(x: ref/i32 = G.k@ref) -> i32 => x@follow\n", "")]
    [InlineData("default-i", "group G\n    public var k: i32 = 4\nfunc f(x: ref/i32 = G.k@ref) -> i32 => x@follow\n", "UnsatisfiedOriginRelation@3:21")]
    [InlineData("stored-v", "group G\n    public let k: i32 = 4\ngroup P\n    public let r: ref/i32 during static = G.k@ref\n", "")]
    [InlineData("stored-i", "group G\n    public var k: i32 = 4\ngroup P\n    public let r: ref/i32 during static = G.k@ref\n", "UnsatisfiedOriginRelation@4:43")]
    [InlineData("owned-payload-v", "struct S\n    public var x: i32\n    public init(x: i32) => self.x = x\ngroup G\n    public let h: rc/S = S.init(4)@rc\nfunc f() -> ref/i32 during static => G.h.x@ref\n", "Unsupported@5:12")]
    [InlineData("owned-payload-i", "struct S\n    public var x: i32\n    public init(x: i32) => self.x = x\ngroup G\n    public var h: rc/S = S.init(4)@rc\nfunc f() -> ref/i32 during static => G.h.x@ref\n", "Unsupported@5:12 UnsatisfiedOriginRelation@6:38")]
    [InlineData("upcast-v", "open struct Shape\n    public init() => ()\nstruct Circle: Shape\n    public init() => ()\ngroup G\n    public let h: obj/Circle = Circle.init()@obj\nfunc f() -> objref/Shape during static => G.h@objref/Shape\n", "Unsupported@6:12")]
    [InlineData("upcast-i", "open struct Shape\n    public init() => ()\nstruct Circle: Shape\n    public init() => ()\ngroup G\n    public var h: obj/Circle = Circle.init()@obj\nfunc f() -> objref/Shape during static => G.h@objref/Shape\n", "Unsupported@6:12 UnsatisfiedOriginRelation@7:43")]
    [InlineData("getter-part-i", "struct S\n    public var x: i32 = 4\n    public init() => ()\ngroup G\n    public computed p: S\n        get() -> S => S.init()\nfunc f() -> ref/i32 during static => G.p.x@ref\n", "UnsatisfiedOriginRelation@7:38")]
    public void AStaticAnchorsTheBorrowsOfItsStorage(string form, string source, string records)
        => AssertPositions(form, source, records);

    // SPEC 14.8.3: a guard candidate is `ref/T during g`, whatever Origin the Subject has: a static's, a parameter's or a local's `static` is the arm's
    // body's binding alone (body-v), and what the guard takes from the candidate, its referent or its own slot (13.5.6), is for the guard. A common
    // Function that keeps the slot has no Origin that shows it (native). The reference stored behind a candidate keeps its own Origin (stored-v).
    [Theory]
    [InlineData("static-i", StaticKeep + "group G\n    public let k: i32 = 4\nfunc f() -> i32\n    match G.k\n        let x if H.st(x) == 4 => return 1\n        _ => return 2\n", "UnsatisfiedOriginRelation@7:23")]
    [InlineData("parameter-i", StaticKeep + "func f(p: ref/i32 during static) -> i32\n    match p\n        let x if H.st(x) == 4 => return 1\n        _ => return 2\n", "UnsatisfiedOriginRelation@5:23")]
    [InlineData("field-i", StaticKeep + "struct S\n    public let n: i32 = 1\n    public init() => ()\nfunc f(p: ref/S during static) -> i32\n    match p\n        let x if H.st(x.n@ref) == 1 => return 1\n        _ => return 2\n", "UnsatisfiedOriginRelation@8:23")]
    [InlineData("follow-i", StaticKeep + "func f(p: ref/i32 during static) -> i32\n    match p\n        let x if H.st(x@follow@ref) == 4 => return 1\n        _ => return 2\n", "UnsatisfiedOriginRelation@5:23")]
    [InlineData("var-i", StaticKeep + "func f(p: ref/i32 during static) -> i32\n    match p\n        var x if H.st(x) == 4 => return 1\n        _ => return 2\n", "UnsatisfiedOriginRelation@5:23")]
    [InlineData("match-i", StaticKeep + "func f(p: ref/i32 during static) -> i32\n    match p\n        let x if (\n            match x\n                let y => H.st(y) == 4\n        ) => return 1\n        _ => return 2\n", "UnsatisfiedOriginRelation@7:31")]
    [InlineData("match-guard-i", StaticKeep + "func f(p: ref/i32 during static) -> i32\n    match p\n        let x if (\n            match p\n                let y if H.st(y) == 4 => true\n                _ => false\n        ) => return 1\n        _ => return 2\n", "UnsatisfiedOriginRelation@7:31")]
    [InlineData("kept-i", "func mk(x: ref/i32 during static) -> () -> i32 => func [x] () -> i32 => x@follow\nfunc keep(slot: uniq/Option<() -> i32>, f: () -> i32) -> bool\n    slot@follow = .Some(f@move)\n    return true\nfunc f(p: ref/i32 during static) -> Option<() -> i32>\n    var o: Option<() -> i32> = .None\n    match p\n        let x if keep(o@uniq, mk(x)) => ()\n        _ => ()\n    return o@move\n", "UnsatisfiedOriginRelation@8:34")]
    [InlineData("slot-i", "func mk(x: ref/(ref/i32 during static) during static) -> () -> i32 => func [x] () -> i32 => x@follow@follow\nfunc keep(slot: uniq/Option<() -> i32>, f: () -> i32) -> bool\n    slot@follow = .Some(f@move)\n    return true\ngroup G\n    public let k: i32 = 4\nfunc f() -> Option<() -> i32>\n    var o: Option<() -> i32> = .None\n    match G.k\n        let x if keep(o@uniq, mk(x@ref)) => ()\n        _ => ()\n    return o@move\n", "UnsatisfiedOriginRelation@10:34")]
    [InlineData("slot-call-i", "func mk(x: ref/(ref/i32 during static) during static) -> () -> i32 => func [x] () -> i32 => x@follow@follow\nfunc keep(slot: uniq/Option<() -> i32>, f: () -> i32) -> bool\n    slot@follow = .Some(f@move)\n    return true\ngroup G\n    public let k: i32 = 4\nfunc one() -> ref/i32 during static => G.k@ref\nfunc f() -> Option<() -> i32>\n    var o: Option<() -> i32> = .None\n    match one()\n        let x if keep(o@uniq, mk(x@ref)) => ()\n        _ => ()\n    return o@move\n", "UnsatisfiedOriginRelation@11:34")]
    [InlineData("slot-parameter-i", "func mk(x: ref/(ref/i32 during static) during static) -> () -> i32 => func [x] () -> i32 => x@follow@follow\nfunc keep(slot: uniq/Option<() -> i32>, f: () -> i32) -> bool\n    slot@follow = .Some(f@move)\n    return true\nfunc f(p: ref/i32 during static) -> Option<() -> i32>\n    var o: Option<() -> i32> = .None\n    match p\n        let x if keep(o@uniq, mk(x@ref)) => ()\n        _ => ()\n    return o@move\n", "UnsatisfiedOriginRelation@8:34")]
    [InlineData("slot-local-i", "func mk(x: ref/(ref/i32 during static) during static) -> () -> i32 => func [x] () -> i32 => x@follow@follow\nfunc keep(slot: uniq/Option<() -> i32>, f: () -> i32) -> bool\n    slot@follow = .Some(f@move)\n    return true\ngroup G\n    public let k: i32 = 4\nfunc f() -> Option<() -> i32>\n    var o: Option<() -> i32> = .None\n    let r = G.k@ref\n    match r\n        let x if keep(o@uniq, mk(x@ref)) => ()\n        _ => ()\n    return o@move\n", "UnsatisfiedOriginRelation@11:34")]
    [InlineData("slot-typed-i", "func mk(x: ref/(ref/i32 during static) during static) -> () -> i32 => func [x] () -> i32 => x@follow@follow\nfunc keep(slot: uniq/Option<() -> i32>, f: () -> i32) -> bool\n    slot@follow = .Some(f@move)\n    return true\ngroup G\n    public let k: i32 = 4\nfunc f() -> Option<() -> i32>\n    var o: Option<() -> i32> = .None\n    match G.k\n        let x if keep(o@uniq, mk(x@ref/(ref/i32))) => ()\n        _ => ()\n    return o@move\n", "UnsatisfiedOriginRelation@10:34")]
    [InlineData("slot-parentheses-i", "func mk(x: ref/(ref/i32 during static) during static) -> () -> i32 => func [x] () -> i32 => x@follow@follow\nfunc keep(slot: uniq/Option<() -> i32>, f: () -> i32) -> bool\n    slot@follow = .Some(f@move)\n    return true\ngroup G\n    public let k: i32 = 4\nfunc f() -> Option<() -> i32>\n    var o: Option<() -> i32> = .None\n    match G.k\n        let x if keep(o@uniq, mk((x)@ref)) => ()\n        _ => ()\n    return o@move\n", "UnsatisfiedOriginRelation@10:34")]
    [InlineData("read-v", "group G\n    public let k: i32 = 4\nfunc f() -> i32\n    match G.k\n        let x if x@follow == 4 => return 1\n        _ => return 2\n", "")]
    [InlineData("call-v", "func rd(x: ref/i32) -> bool => x@follow > 0\nfunc f(p: ref/i32 during static) -> i32\n    match p\n        let x if rd(x) => return 1\n        _ => return 2\n", "")]
    [InlineData("stored-v", "func keep(slot: uniq/Option<ref/i32 during a>, value: ref/i32 during a) -> bool\n    slot@follow = .Some(value)\n    return true\nfunc f(p: ref/(ref/i32 during a)) -> Option<ref/i32 during a>\n    var o: Option<ref/i32 during a> = .None\n    match p\n        let x if keep(o@uniq, x@follow@copy) => ()\n        _ => ()\n    return o\n", "")]
    [InlineData("beside-v", "func same(x: ref/i32 during a, y: ref/i32 during a) -> bool => x@follow == y@follow\nfunc f(p: ref/i32 during static) -> i32\n    match p\n        let x if same(p, x) => return 1\n        _ => return 2\n", "")]
    [InlineData("body-v", StaticKeep + "group G\n    public let k: i32 = 4\nfunc f() -> i32\n    match G.k\n        let x if x@follow == 4 => return H.st(x)\n        _ => return 2\n", "")]
    [InlineData("exclusive-v", "func rd(x: ref/i32) -> bool => x@follow > 0\nfunc f(p: uniq/i32) -> i32\n    match p\n        let x if rd(x) => x@follow = 5\n        _ => ()\n    return p@follow\n", "")]
    [InlineData("object-v", "open struct O\n    public let n: i32 = 3\n    public init() => ()\nfunc f(p: objref/O during a) -> objref/O during a\n    match p\n        let x if x.n == 3 => return x\n        _ => return p\n", "")]
    public void AGuardCandidateBorrowsForItsGuard(string form, string source, string records)
        => AssertPositions(form, source, records);
}
