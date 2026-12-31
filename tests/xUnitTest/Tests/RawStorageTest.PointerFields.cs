// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// SPEC 5.7, Storing a raw pointer: a write that fills a raw layer of a Field or of a Case's payload from any source but a `null` literal, and an
// exclusive borrow of such a Place, need an unsafe context. The declared Type decides: a raw layer, or a Tuple, a fixed array or an Option with one.
public partial class RawStorageTest
{
    // Each program is valid; with `do` for every `unsafe`, each line marked `//E` needs the context that it had, and no other line does.
    [Theory]
    [InlineData("""
        struct Block
            public var data: raw/u8
            public var pair: (raw/u8, i32)
            public var parts: [2 of raw/u8]
            public var opt: raw/u8?
            public var deep: Option<([2 of raw/u8], i32)>
            public init(p: raw/u8)
                self.data = null
                unsafe => self.data = p //E
                self.pair = (null, 0)
                unsafe => self.pair = (p, 0) //E
                self.parts = [2 of null]
                unsafe => self.parts = [2 of p] //E
                self.parts = [null, (null)]
                self.opt = .None
                self.opt = Option<raw/u8>.None
                self.opt = .Some(null)
                unsafe => self.opt = .Some(p) //E
                self.deep = .Some(([null, null], 1))
                unsafe => self.deep = .Some(([null, p], 1)) //E
            public func set(self: uniq/Self, p: raw/u8, i: isize, all: (raw/u8, i32), rows: [2 of raw/u8], opt: Option<raw/u8>)
                unsafe => self.data = p //E
                unsafe => self.data = if i == 0 => p else => null //E
                unsafe => self.pair = all //E
                self.pair = (null, all.1)
                unsafe => self.pair.0 = p //E
                self.pair.0 = null
                self.pair.1 = 2
                unsafe => self.parts = rows //E
                unsafe => self.parts[0] = p //E
                unsafe => self.parts[i] = p //E
                unsafe => self.parts[^1] = p //E
                self.parts[^1] = null
                unsafe => self.opt = opt //E
        func put(b: uniq/Block, p: raw/u8)
            unsafe => b.data = p //E
            unsafe => b@follow.pair.0 = p //E
        """)]
    [InlineData("""
        enum Cell
            Some(raw/u8)
            Two(raw/u8, i32)
            Pair((raw/u8, i32))
            Maybe(Option<raw/u8>)
            Row([2 of raw/u8])
            None
        func fill(p: raw/u8, opt: Option<raw/u8>)
            _ = Cell.Some(null)
            unsafe => _ = Cell.Some(p) //E
            _ = Cell.Two(null, 1)
            unsafe => _ = Cell.Two(p, 1) //E
            _ = Cell.Pair((null, 1))
            unsafe => _ = Cell.Pair((p, 1)) //E
            _ = Cell.Maybe(.None)
            _ = Cell.Maybe(.Some(null))
            unsafe => _ = Cell.Maybe(.Some(p)) //E
            unsafe => _ = Cell.Maybe(opt) //E
            unsafe => _ = Cell.Row([null, p]) //E
        """)]
    // A local, a parameter, an argument and a component of either keep none; nor does a Field of a Type parameter or of another declared Type.
    [InlineData("""
        struct Gen<T>
            public var one: T
            public var all: Array<T>
            public init(one: T)
                self.one = one@move
                self.all = []
            public func put(self: uniq/Self, one: T) => self.one = one@move
        enum Box<T>
            Full(T)
        struct Holds
            public var gen: Gen<raw/u8>
            public var call: (raw/u8) -> i32
            public init(p: raw/u8, call: (raw/u8) -> i32)
                self.gen = Gen<raw/u8>.init(p)
                self.call = call@move
        func f(gen: uniq/Gen<raw/u8>, out: uniq/raw/u8, p: raw/u8)
            var a = p
            a = p
            var b: (raw/u8, i32) = (p, 1)
            b.0 = p
            var c: Option<raw/u8> = .Some(p)
            c = .Some(p)
            var d = [2 of p]
            d[0] = p
            _ = a@exchange(p)
            gen.one = p
            _ = gen.one@exchange(p)
            gen.all.append(p)
            _ = Box<raw/u8>.Full(p)
            out@follow = p
        """)]
    // An exclusive borrow, whatever is written through it: explicit, typed, by a case, `@exchange`, `@swap`, a receiver's and a Pattern's.
    [InlineData("""
        struct Block
            public var data: raw/u8
            public var pair: (raw/u8, i32)
            public var parts: [2 of raw/u8]
            public var opt: Option<raw/u8>
            public var all: Array<raw/u8>
            public init()
                self.data = null
                self.pair = (null, 0)
                self.parts = [2 of null]
                self.opt = .None
                self.all = []
        func take<T>(x: uniq/T) => ()
        func lend(b: uniq/Block, c: uniq/Block)
            unsafe => take(b.data@uniq) //E
            unsafe => take(b.data@(uniq/raw/u8)) //E
            unsafe => take(b.pair@uniq) //E
            unsafe => take(b.pair.0@uniq) //E
            take(b.pair.1@uniq)
            unsafe => take(b.parts@uniq) //E
            unsafe => take(b.parts[^1]@uniq) //E
            unsafe => take(b.opt@uniq) //E
            take(b.all@uniq)
            b.all.append(null)
            unsafe => _ = b.data@exchange(null) //E
            _ = b.pair.1@exchange(1)
            unsafe => b.data@swap(c.data@uniq) //E
            unsafe => _ = b.parts.sliceUniq() //E
            _ = b.parts.slice()
            unsafe
                for x in b.parts@uniq //E
                    ()
            for x in b.parts@ref
                ()
            unsafe
                match b.opt@uniq //E
                    .Some(let x) => x@follow = null
                    .None => ()
        func pick<s/T>(w: s/T)
            s is ref or uniq
            var b = Block.init()
            unsafe => _ = b.data@s //E
        """)]
    [InlineData("""
        enum One {origin a}
            A(raw/u8)
            Two((raw/u8, i32), i32)
            Maybe(Option<raw/u8>)
            Lent(uniq{a}/Option<raw/u8>)
            Deep(Option<(i32, Option<raw/u8>)>)
        func lend(c: uniq/One, d: uniq/Option<raw/u8>)
            unsafe
                match c
                    .A((let p)) => () //E
                    .Two((let p, let n), let m) => () //E
                    .Maybe(.Some(let p)) => () //E
                    .Lent(.Some(let p)) => ()
                    .Deep(.Some((let n, .Some(let p)))) => () //E
                    .Deep(let whole) => () //E
                    _ => ()
            match c
                .Two((_, let n), let m) => m@follow = n@follow
                .Lent(let whole) => ()
                _ => ()
            match d
                .Some(let p) => p@follow = null
                .None => ()
        func see(c: ref/One)
            match c
                .A(let p) => ()
                .Maybe(.Some(let p)) => ()
                _ => ()
        """)]
    // SPEC 11.3, 11.8: a custom `set` takes an argument and writes `storage`; the same assignment in the constructor writes the storage. A static is
    // written so by its bare name too; its initializer needs none.
    [InlineData("""
        struct Slot
            public var data: raw/u8
                get
                set(value: raw/u8) => unsafe => storage = value //E
            public var pair: (raw/u8, i32)
                get
                set(value: (raw/u8, i32))
                    unsafe => storage.0 = value.0 //E
                    storage.1 = value.1
            public var lent: raw/u8
                get
                set(value: raw/u8) => unsafe => _ = storage@exchange(value) //E
            public var none: raw/u8
                get() => null
                set
            public init(p: raw/u8)
                unsafe => self.data = p //E
                self.pair = (null, 0)
                self.lent = null
                self.none = null
        func put(s: uniq/Slot, p: raw/u8)
            s.data = p
            s.pair = (p, 1)
            unsafe => s.none = p //E
        group Made
            public func fresh() -> raw/u8 => null
        group Group
            public var data: raw/u8 = Made.fresh()
            public var pair: (raw/u8, i32) = (Made.fresh(), 1)
            public var hand: raw/u8 = null
                get
                set(value: raw/u8) => unsafe => storage = value //E
            public func put(p: raw/u8)
                unsafe => data = p //E
                unsafe => pair.0 = p //E
                pair.1 = 2
                hand = p
                unsafe => _ = data@exchange(null) //E
        func putGroup(p: raw/u8)
            unsafe => Group.data = p //E
            Group.hand = p
        """)]
    // SPEC 8.2.3: a projection with a selected binding is that binding; one that a premise alone identifies stays unresolved and keeps none.
    [InlineData("""
        contract Source
            associate Item
            func get(self: ref/Self) -> Self.Item
        struct Points<A>
            Self is Source
            associate Item is raw/A
            public func get(self: ref/Self) -> raw/A => null
        struct Inferred
            Self is Source
            public func get(self: ref/Self) -> raw/u8 => null
        struct Fields<T>
            public var a: Points<T>.(Source).Item
            public var b: (Inferred.(Source).Item, i32)
            public init(p: raw/T, q: raw/u8)
                unsafe => self.a = p //E
                self.b = (null, 1)
                unsafe => self.b.0 = q //E
        enum Cases<T>
            A(Points<T>.(Source).Item)
        func make<T>(p: raw/T)
            unsafe => _ = Cases<T>.A(p) //E
        struct Premise<T>
            T is Source
            T.(Source).Item is raw/u8
            public var a: T.(Source).Item
            public init(p: raw/u8) => self.a = p
        """)]
    public void APointerIsPutInAFieldAndLentThereInAnUnsafeContextAlone(string program)
    {
        const string End = "\npublic func main() => ()\n";
        program = program.ReplaceLineEndings("\n");
        Assert.Empty(DiagnosticCorpus.LocatedRecords(program + End));

        var expected = program.Split('\n').Select(static (line, i) => (line, i)).Where(static x => x.line.EndsWith("//E")).Select(static x => $"UnsafeBlockRequired_Kd {x.i + 1}");
        Assert.Equal(expected, DiagnosticCorpus.LocatedRecords(program.Replace("unsafe", "do") + End).Select(static x => x[..x.IndexOf(':')]).Distinct());
    }

    // SPEC 5.7, 11.8: an instance Field's initializer fills a raw layer with `null` or from an Unsafe Block, whose permission the write uses. A
    // source that failed is no evidence that the write needs none: both records stand (SPEC 23.1.2).
    [Theory]
    [InlineData("data: raw/u8 = null", "")]
    [InlineData("data: raw/u8 = Raw.allocate<u8>(1)", "UnsafeBlockRequired_Kd 2")]
    [InlineData("data: (raw/u8, i32) = (null, 1)", "")]
    [InlineData("data: Option<raw/u8> = .Some(null)", "")]
    [InlineData("data: Option<raw/u8> = .Some(Raw.allocate<u8>(1))", "UnsafeBlockRequired_Kd 2")]
    [InlineData("data: [2 of raw/u8] = [2 of null]", "")]
    [InlineData("data: Array<raw/u8> = []", "")]
    [InlineData("data: raw/u8 = unsafe => Raw.allocate<u8>(1)", "")]
    [InlineData("data: raw/u8 = (unsafe => if true => Raw.allocate<u8>(1) else => null)", "")]
    [InlineData("data: Option<raw/u8> = unsafe => .Some(Raw.allocate<u8>(1))", "")]
    [InlineData("data: (raw/u8, Option<raw/u8>) = (unsafe => Raw.allocate<u8>(1), .Some(unsafe => Raw.allocate<u8>(1)))", "")]
    [InlineData("data: (raw/u8, raw/u8) = (unsafe => Raw.allocate<u8>(1), Raw.allocate<u8>(1))", "UnsafeBlockRequired_Kd 2")]
    [InlineData("data: [2 of raw/u8] = [2 of unsafe => Raw.allocate<u8>(1)]", "")]
    [InlineData("data: raw/u8 = if true => unsafe => Raw.allocate<u8>(1) else => null", "UnnecessaryUnsafeBlock_Kd 2 | UnsafeBlockRequired_Kd 2")]
    [InlineData("data: raw/u8 = do => Raw.allocate<u8>(1)", "UnsafeBlockRequired_Kd 2")]
    [InlineData("data: raw/u8 = unsafe => nope", "UnresolvedBinding_Kd 2")]
    [InlineData("data: raw/u8 = nope", "UnresolvedBinding_Kd 2 | UnsafeBlockRequired_Kd 2")]
    [InlineData("data: raw/u8 = 5", "TypeMismatch_Kd 2 | UnsafeBlockRequired_Kd 2")]
    public void AFieldInitializerFillsARawLayerWithNullOrFromAnUnsafeBlock(string field, string records)
        => Assert.Equal(records, string.Join(" | ", DiagnosticCorpus.LocatedRecords($"struct D\n    internal var {field}\n    public init() => ()\npublic func main() => ()\n").Select(static x => x[..x.IndexOf(':')]).Order()));

    // SPEC 5.7: an assignment and a Case construction from an Unsafe Block use its permission as the initialization does, each layer by its own
    // element; a write that fills no raw layer uses none, and another source, though it holds a block, gives none.
    [Theory]
    [InlineData("self.data = unsafe => p", "")]
    [InlineData("self.data = (unsafe => p)", "")]
    [InlineData("self.cell = .Some(unsafe => p)", "")]
    [InlineData("self.cell = unsafe => .Some(p)", "")]
    [InlineData("let c = Cell.Two(unsafe => p, 1)", "")]
    [InlineData("self.pair = (1, unsafe => p)", "")]
    [InlineData("self.pair.1 = unsafe => p", "")]
    [InlineData("unsafe => self.data = unsafe => p", "UnnecessaryUnsafeBlock_Kd 9")]
    [InlineData("self.data = if true => unsafe => p else => null", "UnnecessaryUnsafeBlock_Kd 9 | UnsafeBlockRequired_Kd 9")]
    [InlineData("self.pair = (unsafe => 1, unsafe => p)", "UnnecessaryUnsafeBlock_Kd 9")]
    [InlineData("self.pair = (unsafe => 1, p)", "UnnecessaryUnsafeBlock_Kd 9 | UnsafeBlockRequired_Kd 9")]
    [InlineData("let q = unsafe => p", "UnnecessaryUnsafeBlock_Kd 9")]
    [InlineData("let o: Option<raw/u8> = .Some(unsafe => p)", "UnnecessaryUnsafeBlock_Kd 9")]
    public void AWriteFromAnUnsafeBlockUsesItsPermission(string write, string records)
        => Assert.Equal(records, string.Join(" | ", DiagnosticCorpus.LocatedRecords(
            "enum Cell\n    Some(raw/u8)\n    Two(raw/u8, i32)\nstruct D\n    var data: raw/u8 = null\n    var cell: Cell = .Some(null)\n    var pair: (i32, raw/u8) = (1, null)\n" +
            $"    public func set(self: uniq/Self, p: raw/u8)\n        {write}\n    public init() => ()\npublic func main() => ()\n").Select(static x => x[..x.IndexOf(':')]).Order(StringComparer.Ordinal)));
}
