// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Globalization;
using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Backend;
using Kimi.Compiler.Mir;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

/// <summary>The instance collector (R5 K1, K4a, K6, K6b, K7; K package 4.3-4.6, DECISIONS R5-M35, R5-M40, R5-M60, R5-M67, R5-M70): the roots
/// are the closed bodies of the root modules, a Fn, getter, setter, default-template or closure call is a target at its site with whether a
/// runtime path reaches it, a generic callee an instance keyed by its erased substitution, a requirement call, a formatting call and an
/// erased writer the witness they run in the instance, a comparison shim its leaf witnesses, a callee only the checks reach is in the checked
/// set, a dropped value its Type's glue and a static access its initializer, the admission limits and Binding's storage bound are located
/// records, the work grows linearly and collecting again allocates nothing.</summary>
public sealed partial class InstanceCollectorTest
{
    // A generic function over a Copy T, and a generic struct over one, whose bodies the cases complete.
    private const string Outer = "func outer<T>(x: T) -> T\n    T is Copy\n";
    private const string CopyBox = "struct Box<T>\n    T is Copy\n    public var value: T\n    public init(value: T) => self.value = value\n";

    // A Field initializer whose generic call's Type argument passes the layout limit (PLAN G215's g_ twins, design probe q2c).
    private const string LayerLimit = "group Util\n    public func make<T>() -> raw/T => Raw.allocate<T>(0)\nstruct Holder {a}\n    public let p: ref/i32 during a\n" +
        "    public var n: i32 = if true\n        let q = Util.make<[2147483648 of u8]>()\n        unsafe => Raw.release(q)\n        yield 0\n    else => 0\n";

    // The F3 reproducers' nested functions (X40): one level into a generic function, one there calling a selected specialization, two
    // levels in, in a block, in a generic struct's method and in a specialization inside a generic struct; and in its getter and setter.
    private const string OneLevel = Outer + "    func middle(y: T) -> T => y\n    return middle(x)\n";

    private const string OneLevelSpecialized = "func describe<T>() -> i32 => 1\nspecialize func describe<i32>() -> i32 => 2\nfunc outer<T>(x: T) -> i32\n" +
        "    T is Copy\n    func inner() -> i32 => describe<T>()\n    return inner()\n";

    private const string TwoLevels = Outer + "    func middle(y: T) -> T\n        func inner(z: T) -> T => z\n        return inner(y)\n    return middle(x)\n";

    // An Item of a function two levels in, formed in a function declaring no slot: its substitution appends middle's chain column
    // (TyCtxt.SubstOfItem).
    private const string ItemTwoLevels = Outer + "    func middle(y: T) -> T\n        func inner(z: T) -> T => z\n        let f = inner\n        return f(y)\n    return middle(x)\n";

    private const string InBlock = Outer + "    if true\n        func inner(z: T) -> T => z\n        return inner(x)\n    return x\n";

    private const string InMethod = CopyBox + "    public func get(self: ref/Self) -> T\n        func inner(z: T) -> T => z\n        return inner(self.value)\n" +
        Outer + "    return Box<T>.init(x).get()\n";

    private const string InGetter = CopyBox + "    public computed got: T\n        get() -> T\n            func inner(z: T) -> T => z\n" +
        "            return inner(self.value)\n" + Outer + "    return Box<T>.init(x).got\n";

    private const string InSetter = CopyBox + "    public computed put: T\n        get() -> T => self.value\n        set(value: T) -> ()\n" +
        "            func inner(z: T) -> T => z\n            self.value = inner(value)\n" + Outer + "    var box = Box<T>.init(x)\n    box.put = x\n" +
        "    return box.value\n";

    // A Closure in a generic struct's getter and in its setter.
    private const string AccessorClosures = CopyBox + "    public computed got: T\n        get() -> T\n            let f = func [] (y: T) -> T => y\n" +
        "            return f(self.value)\n        set(value: T) -> ()\n            let g = func [] (y: T) -> T => y\n            self.value = g(value)\n" +
        Outer + "    var box = Box<T>.init(x)\n    box.got = x\n    return box.got\n";

    private const string InSpecialization = CopyBox + "    public func f<U>(x: U) -> i32 => 1\n    specialize func f<i32>(x: i32) -> i32\n" +
        "        func inner(y: i32) -> i32 => y\n        return inner(2)\nfunc outer<T>(x: T) -> i32\n    T is Copy\n    return Box<T>.f(5)\n";

    // An Item of a function declared in a specialization inside a generic struct (before R7-P7c: the EnclosingInstance gap at the Item and
    // its call), also formed in a Closure there and in a method's specialization with a receiver, and a member of a group in a generic
    // struct, whose declaring Type is the group's.
    private const string ItemInSpecialization = CopyBox + "    public func f<U>(x: U) -> isize => 1\n    specialize func f<i32>(x: i32) -> isize\n" +
        "        func inner() -> isize => Array<T>.init(capacity: 4).capacity\n        let g = inner\n        return g()\nfunc outer<T>(x: T) -> isize\n" +
        "    T is Copy\n    return Box<T>.f(5)\n";

    private const string ItemInClosureInSpecialization = CopyBox + "    public func f<U>(x: U) -> isize => 1\n    specialize func f<i32>(x: i32) -> isize\n" +
        "        func inner() -> isize => Array<T>.init(capacity: 4).capacity\n        let c = func [] () -> isize\n            let g = inner\n" +
        "            return g()\n        return c()\nfunc outer<T>(x: T) -> isize\n    T is Copy\n    return Box<T>.f(5)\n";

    private const string ItemInMethodSpecialization = CopyBox + "    public func f<U>(self: ref/Self, x: U) -> isize => 1\n" +
        "    specialize func f<i32>(self: ref/Self, x: i32) -> isize\n        func inner() -> isize => Array<T>.init(capacity: 4).capacity\n" +
        "        let g = inner\n        return g()\nfunc outer<T>(x: T) -> isize\n    T is Copy\n    return Box<T>.init(x).f(5)\n";

    private const string InGroup = CopyBox + "    public group G\n        public func a(x: T) -> T => x\n" + Outer + "    return Box<T>.G.a(x)\n";

    // Generic functions whose bodies make Closures (one called, with a Closure in it; one never called), a function item constant and a
    // Callable parameter that is called.
    private const string ItemSource = "func apply<T>(x: T) -> T\n    T is Copy\n    let f = func [] (y: T) -> T\n        let g = func [] (z: T) -> T => z\n" +
        "        return g(y)\n    return f(x)\nfunc make<T>(x: T) -> T\n    T is Copy\n    let unused = func [] (y: T) -> T => y\n    return x\n" +
        "func pick<T>(value: T) -> T => value@move\nfunc one<T>() -> i32 => 1\nfunc run<F>(f: ref/F) -> i32\n    F is Callable<() -> i32>\n    return f()\n" +
        "let p = pick<i32>\n";

    // The first line of CLayoutP's constructor, the subject of its instance's by-value uses.

    // Generic functions that request an arithmetic shim: a requirement call, an operator, a function item's formation and call, and a
    // requirement call in a body instantiated per tag Type.
    private const string ShimQuotient = "func quotient<T>(left: ref/T, right: ref/T) -> T\n    T is Dividable<T>\n    T.(Dividable<T>).Output is T\n" +
        "    return left.divided(right)\n";

    private const string ShimHalf = "func half<T>(value: ref/T, two: ref/T) -> T\n    T is Dividable<T>\n    T.(Dividable<T>).Output is T\n" +
        "    return value / two\n";

    private const string ShimItem = "func viaItem<T>(left: ref/T, right: ref/T) -> T\n    T is Dividable<T>\n    T.(Dividable<T>).Output is T\n" +
        "    let operation = T.divided\n    return operation(left, right)\n";

    private const string ShimTagged = "func tagged<T, U>(left: ref/T, right: ref/T, tag: U) -> T\n    T is Dividable<T>\n    T.(Dividable<T>).Output is T\n" +
        "    return left.divided(right)\n";

    // Exactly 2^63 - 1 bytes (649657 * 92737 * 153092023), every count within 2^31 - 1.
    private const string Big = "[649657 of [92737 of [153092023 of u8]]]";

    // Uses of a Type one byte over the layout bound: two functions' parameters, and two callers passing theirs to a generic function, whose
    // records are each caller's parameter and argument and the generic instance's parameter.
    private const string Over = "func over(value: (" + Big + ", u8)) => ()";
    private const string Huge = "(" + Big + ", u8)"; // One byte over the bound.
    private const string Again = "func again(value: (" + Big + ", u8)) => ()";
    private const string One = "func one(value: (" + Big + ", u8)) => pass(value@move)";
    private const string Two = "func two(value: (" + Big + ", u8)) => pass(value@move)";
    private const string PassRecords = "OversizedLayout_Kd " + Huge + "|OversizedLayout_Kd value@move|OversizedLayout_Kd " + Huge +
        "|OversizedLayout_Kd value@move|OversizedLayout_Kd T";

    // A C-layout struct over a Type parameter, which a zero-sized argument makes store a zero-sized Field.
    private const string CLayoutP = "#Layout(\"C\")\nstruct P<T>\n    public var n: i32\n    public var value: T\n" +
        "    public init(n: i32, value: T)\n        self.n = n\n        self.value = value@move\n";

    // A user Dictionary key (a built-in key's equality is C8f's shim).
    private const string DictionaryKey = "struct Key\n    Self is Equatable\n    public let code: i64\n    public init(code: i64) => self.code = code\n" +
        "    public func equals(self: ref/Self, other: ref/Self) -> bool => self.code == other.code\n";

    // A Contract property a standard witness implements by a shared borrow and a set of a Field that needs a drop, and a generic function
    // using both.
    private const string HeldSource = "contract Held\n    property items: ref/Array<i32>\n        get() -> ref/Array<i32>\n" +
        "        set(value: Array<i32>) -> ()\nstruct Bag\n    Self is Held\n    public var items: Array<i32>\n    public init() => self.items = []\n" +
        "func refill<T>(x: uniq/T) -> i32\n    T is Held\n    x.items = [1, 2]\n    let view = x.items\n    return 1\n" +
        "var bag = Bag.init()\nrequire refill(bag@uniq) == 1 else => $abort(\"held\")\n";

    // A Type function requirement called on a generic function's Type parameter, which no local of its body stores.
    private const string TagSource = "contract Tag\n    func tag() -> i32\nstruct Box<T>\n    Self is Tag\n    public var value: T\n" +
        "    public init(value: T) => self.value = value@move\n    public func tag() -> i32 => 1\nfunc f<T>() -> i32\n    T is Tag\n    return T.tag()\n";

    // A struct that formats itself, a user BufferWriter, and generic functions formatting their Type parameter through Text.toString,
    // Utf8Writer.write and Text.tryFormat, with the struct and with i32, through erased writers over the user's sink and over a fixed buffer.
    private const string FormatSource = """
        struct Box
            Self is Utf8Format
            public var v: i32
            public init(v: i32) => self.v = v
            public func format(self: ref/Self, writer: uniq/Utf8Writer) -> Result<(), BufferFull> => writer.write(self.v)
        struct Sink
            Self is BufferWriter
            public init() => ()
            public func reserve(self: uniq/Self, minimum: isize) -> Result<WriteWindow, BufferFull> => .Err(BufferFull.init())
        func show<T>(x: ref/T) -> string
            T is Utf8Format
            return Text.toString(x)
        func emit<T>(writer: uniq/Utf8Writer, x: ref/T) -> Result<(), BufferFull>
            T is Utf8Format
            return writer.write(x)
        func fill<T>(x: ref/T) -> i32
            T is Utf8Format
            var bytes = [8 of 0@u8]
            _ = Text.tryFormat(x, bytes@uniq)
            return 1
        func toSink() -> i32
            var sink = Sink.init()
            var writer = Text.writer(sink@uniq)
            _ = emit(writer@uniq, Box.init(5))
            return 1
        func toFixed() -> i32
            var bytes = [8 of 0@u8]
            var buffer = Text.fixed(bytes@uniq)
            var writer = Text.writer(buffer@uniq)
            _ = emit(writer@uniq, 6)
            return 1
        let one = show(Box.init(1))
        let two = show(2)
        require fill(Box.init(3)) + toSink() + toFixed() == 3 else => $abort("format")

        """;

    // An Equatable and a Comparable struct compared in tuples of borrows, nested, through generic functions' Contract mapping and by a tuple
    // operator in a generic function's instance.
    private const string CompareSource = """
        struct Box
            Self is Equatable
            public var v: i32
            public init(v: i32) => self.v = v
            public func equals(self: ref/Self, other: ref/Self) -> bool => self.v == other.v
        struct Rank
            Self is Comparable
            public var v: i32
            public init(v: i32) => self.v = v
            public func equals(self: ref/Self, other: ref/Self) -> bool => self.v == other.v
            public func compare(self: ref/Self, other: ref/Self) -> i32 => self.v - other.v
        func same<T>(a: ref/T, b: ref/T) -> bool
            T is Equatable
            return (a, 1) == (b, 1)
        func equal<T>(a: ref/T, b: ref/T) -> bool
            T is Equatable
            return a == b
        func differ<T>(a: ref/T, b: ref/T) -> bool
            T is Equatable
            return a != b
        func less<T>(a: ref/T, b: ref/T) -> bool
            T is Comparable
            return a < b
        let x = Box.init(1)
        let r = Rank.init(2)
        let pair = (x@ref, 1)
        let nest = ((x@ref, 2), x@ref)
        let ranked = (r@ref, 3)
        require equal(pair@ref, pair@ref) and equal(nest@ref, nest@ref) and not differ(pair@ref, pair@ref) else => $abort("equal")
        require less(ranked@ref, ranked@ref) and same(x@ref, x@ref) else => $abort("order")

        """;

    // A requirement Item of an Equatable Type parameter, called with a struct and with i32, and one of a bound Contract reference that the
    // Type conforms to twice, made, erased and called.
    private const string ItemWitnessSource = """
        struct Box
            Self is Equatable
            public var v: i32
            public init(v: i32) => self.v = v
            public func equals(self: ref/Self, other: ref/Self) -> bool => self.v == other.v
        contract Tag<R>
            func tag(x: R) -> i32
        struct Stamp
            Self is Tag<i32>
            Self is Tag<bool>
            public init() => ()
            public func tag(x: i32) -> i32 => x
            public func tag(x: bool) -> i32 => 2
        func same<T>(a: ref/T, b: ref/T) -> bool
            T is Equatable
            let f = T.equals
            return f(a, b)
        func pick<T>() -> i32
            T is Tag<bool>
            T is Owned
            let g: (bool) -> i32 = T.tag
            let h = T.tag
            return g(true) + h(false)
        let x = Box.init(1)
        require same(x@ref, x@ref) and same(1, 1) and pick<Stamp>() == 4 else => $abort("items")

        """;

    // A generic function nested in a closed function, and in a closed struct's getter, which have no instance to carry.
    private const string InClosed = "func host() -> i32\n    func pick<U>(x: U) -> U => x@move\n    return pick(1)\n" + Outer + "    _ = host()\n    return x\n";

    private const string InClosedGetter = "struct Fixed\n    public var value: i32\n    public init(value: i32) => self.value = value\n" +
        "    public computed got: i32\n        get() -> i32\n            func pick<U>(x: U) -> U => x@move\n            return pick(self.value)\n" + Outer +
        "    _ = Fixed.init(1).got\n    return x\n";

    // Closed functions, a generic one and a generic struct, a closure, calls only the checks reach, a computed property with both
    // accessors, mutually recursive defaults (template calls) and top-level statements that call them and the library.
    private const string Source = "func plain() -> i32 => 1\nfunc pick<T>(value: T) -> T => value@move\n" +
        "func host() -> i32\n    let add = func [] (x: i32) -> i32 => x + 1\n    return add(plain())\n" +
        "func after() -> i32\n    return 1\n    _ = later()\n    _ = Kimi.Time.Duration.init(microseconds: 5)\n    return 2\nfunc later() -> i32 => 3\n" +
        "func f(n: i32, value: i32 = if n == 0 => 1 else => g(n - 1)) -> i32 => value\n" +
        "func g(n: i32, value: i32 = if n == 0 => 2 else => f(n - 1)) -> i32 => value\n" +
        "struct Box<T>\n    public var value: T\n    public init(value: T) => self.value = value@move\n" +
        "struct Cell\n    var stored: i32\n    public computed value: i32\n        get(self: ref/Self) -> i32 => self.stored\n" +
        "        set(self: uniq/Self, value: i32) -> () => self.stored = value\n    public init(stored: i32) => self.stored = stored\n" +
        "var cell = Cell.init(3)\ncell.value = 4\nlet box = Box<i32>.init(cell.value)\nvar watch = Kimi.Time.Stopwatch.init()\n" +
        "require host() == 3 and pick(box.value) == 4 and after() == 1 and f(2) == 1 else => $abort(\"collect\")\n";

    // count<T> and the values its calls borrow.
    private const string Count = "func count<T>(x: ref/T) -> i32 => 1\nlet v: i32 = 5\nlet w: i64 = 6\n";

    // The F3 reproducers' shapes (X40): the declarations, the nested function, its items now and the refused call (null: none).
    public static TheoryData<string, string, int, string?> NestedCases => new()
    {
        { OneLevel, "middle", 2, null },
        { OneLevelSpecialized, "inner", 2, null },
        { TwoLevels, "inner", 2, null },
        { ItemTwoLevels, "inner", 2, null },
        { InBlock, "inner", 2, null },
        { InMethod, "inner", 2, null },
        { InSpecialization, "inner", 2, null },
        { ItemInSpecialization, "inner", 2, null },
        { ItemInClosureInSpecialization, "inner", 2, null },
        { ItemInMethodSpecialization, "inner", 2, null },
        { InGetter, "inner", 2, null },
        { InSetter, "inner", 2, null },
        { InGroup, "a", 2, null },
        { InClosed, "pick", 1, null },
        { InClosedGetter, "pick", 1, null },
    };

    // DECISIONS BU-38 (PLAN G242; designs A and B, the review's combination C): programs whose instance (a local, a Type argument, a
    // requirement Item or an Array operation's collection), composed substitution (Self or a Type argument) or bodyless callee's parameter
    // rests on storage Binding rejected, with Binding's records and the collector's; and their twins over a Type nested past Binding's
    // bound, beside a failed part in either order too, which the collector reads as instances (R7-T1: no verdict; before, the
    // storage-nesting gap), and an Array operation over such a Type, Layout's GenerationResourceLimit_Kd past its window (before C8d:
    // InternalInvariant_Kd; before R7-T1, the gap). DECISIONS R5-M151 (PLAN G285): a virtual slot whose applicability rests on a constraint Binding rejected, in
    // the clause and the Block form, which the VTable leaves undecided (before: InternalInvariant_Kd at the creation). DECISIONS R5-M155
    // (PLAN G293): a local, a parameter (with a generic subject), an Array's element (its glue's) and a captured value typed by a qualified
    // projection that names no Type after Binding's constraint error, an abstract Type Layout gives Rejected (before: Layout.Row threw,
    // CheckFaulted_Kd); the capture rests on that error (PLAN G293's BU part; before: Binding's direct Unsupported_Kd at the entry).
    public static TheoryData<string, string, string, string> RejectedCases
    {
        get
        {
            const string VirtualBase = "open struct Base<T>\n    T is Owned\n    public init() => ()\n";
            const string Slot = "    public virtual func copy(self: objref/Self, value: ref/T) -> T";
            const string Create = "func g() => Base<i32>.init()@obj\n";
            const string Inspect = "func inspect<T>(value: ref/T) => ()\n";
            const string Bad = "struct Bad\n    public var m: Missing\n";
            const string Box = "struct B<T>\n    public var v: T\n";
            const string Zero = "contract Zero\n    func zero() -> i32\nfunc call<T>() -> i32\n    T is Zero\n    return T.zero()\nstruct Bad\n    Self is Zero\n    public var m: Missing\n";
            const string Format = "    Self is Utf8Format\n    public func format(self: ref/Self, writer: uniq/Utf8Writer) -> Result<(), BufferFull> => writer.write(1)\n";
            const string Named = "contract Named\n    func name(self: ref/Self) -> i32\nfunc call<T>(x: ref/T) -> i32\n    T is Named\n    return x.name()\nstruct Bad\n    Self is Named\n";
            const string HasItem = "contract HasItem\n    associate Item\nstruct HA<S>\n    S is HasItem\n    var x: S.Item\n";
            const string NoType = HasItem + "struct A\n    Self is HasItem\n    associate HasItem.Item is A.Item\n";
            const string BaseA = HasItem + "open struct BaseA\n    Self is HasItem\n    associate HasItem.Item is BaseA.Item\n";
            const string Inherited = "InvalidConstraint_Kd InvalidConstraint_Kd InvalidConstraint_Kd " +
                "InvalidConstraint_Kd";
            const string Holder = "contract Holder<K>\n    associate Item\nstruct HB<S>\n    S is Holder<i32>\n    var x: S.Item\n";
            const string Bindings = "    associate Holder<T>.Item is i32\n    associate Holder<U>.Item is u8\n";
            const string HAdd = "struct HAdd<S>\n    S is Addable<S>\n    public var x: S.Output\n";
            const string SrcC = HasItem + "struct SrcC<T>\n    Self is HasItem when T is Copy\n        associate HasItem.Item is T\n";
            const string Iter = "contract Iter<T>\n    associate Tag\n";
            const string IterB = Iter + "struct IB\n    Self is Iter<i32>\n    associate Tag is bool\n";
            const string IterG = HasItem + Iter + "struct SrcU\n    Self is HasItem\n    associate HasItem.Item is u8\nstruct IG<S>\n    S is HasItem\n" +
                "    Self is Iter<S.(HasItem).Item>\n    associate Tag is bool\n";
            var b65 = Nest("B", 65, "i32");
            return new()
            {
                { "enum", Inspect + "enum E {s}\n    A(Missing)\n    B(ref/i32 during s)\nfunc g()\n    var v = 1\n    let e: E = .B(v@ref)\n    v = 2\n    inspect(e@ref)\n", "UnresolvedBinding_Kd", string.Empty },
                { "witness", Named + "    public var m: Missing\n    public func name(self: ref/Self) -> i32 => 1\nfunc g(b: ref/Bad) -> i32 => call(b)\n", "UnresolvedBinding_Kd", string.Empty },
                { "local", "struct Bad<T>\n    public var v: T\n    public var m: Missing\nfunc make<T>() -> i32\n    let v: Option<T> = .None\n    return 0\nfunc g() -> i32 => make<Bad<i32>>()\n", "UnresolvedBinding_Kd", string.Empty },
                { "handle", Inspect + Bad + "struct Sx\n    public var x: rc/Bad\nfunc h(s: ref/Sx) => inspect(s)\n", "UnresolvedBinding_Kd", string.Empty },
                { "static", Zero + "    public func zero() -> i32 => 1\nfunc g() -> i32 => call<Bad>()\n", "UnresolvedBinding_Kd", string.Empty },
                { "item", Zero.Replace("    return T.zero()", "    let f = T.zero\n    return f()", StringComparison.Ordinal) + "    public func zero() -> i32 => 1\nfunc g() -> i32 => call<Bad>()\n", "UnresolvedBinding_Kd", string.Empty },
                { "compose", "struct Bad<T>\n    public var v: T\n    public var m: Missing\nfunc make<T>() -> i32 => 0\nfunc outer<T>() -> i32 => make<Bad<T>>()\nfunc g() -> i32 => outer<i32>()\n", "UnresolvedBinding_Kd", string.Empty },
                { "outer", Bad + "func inner<T>() => ()\nfunc outer<T>() => inner<T>()\nfunc g() => outer<Bad>()\n", "UnresolvedBinding_Kd", string.Empty },
                { "toString", "struct Bad\n" + Format + "    public var m: Missing\nfunc g(b: ref/Bad) -> string => Text.toString(b)\n", "UnresolvedBinding_Kd", string.Empty },
                { "write", "struct Bad\n" + Format + "    public var m: Missing\nfunc g(w: uniq/Utf8Writer, b: ref/Bad) -> Result<(), BufferFull> => w.write(b)\n", "UnresolvedBinding_Kd", string.Empty },
                { "replace", Bad + "func g(slot: uniq/Option<Bad>) => Kimi.Intrinsics.replace(slot, with: .None)\n", "UnresolvedBinding_Kd", string.Empty },
                { "replaceGeneric", Bad + "func put<T>(slot: uniq/Option<T>) => Kimi.Intrinsics.replace(slot, with: .None)\nfunc g(slot: uniq/Option<Bad>) => put(slot)\n", "UnresolvedBinding_Kd", string.Empty },
                { "row", Bad + "struct Sx\n    public var x: Array<Bad>\nfunc g(s: uniq/Sx) => s.x.reserve(1)\n", "UnresolvedBinding_Kd", string.Empty },
                { "noType", NoType + "func g(b: HA<A>) => ()\n", "InvalidConstraint_Kd InvalidConstraint_Kd InvalidConstraint_Kd", string.Empty },
                { "closedPrimitive", HasItem + "func g(h: HA<i32>) => ()\n", "UnsatisfiedConstraint_Kd", string.Empty },
                { "closedTuple", HasItem + "func g(h: HA<(i32, u8)>) => ()\n", "UnprovenConstraint_Kd", string.Empty },
                { "closedArray", HasItem + "func g(h: HA<[2 of i32]>) => ()\n", "UnprovenConstraint_Kd", string.Empty },
                {
                    "closedProjection", HasItem + "struct Src\n    Self is HasItem\n    associate HasItem.Item is raw/u8\nfunc g(h: HA<Src.Item>) => ()\n",
                    "UnprovenConstraint_Kd", string.Empty
                },
                { "closedOutput", HAdd + "func g(h: HAdd<bool>) => ()\n", "UnsatisfiedConstraint_Kd", string.Empty },
                { "closedOutputValid", HAdd + "func g(h: HAdd<i32>) -> i32 => h.x\n", string.Empty, string.Empty },
                {
                    "closedRefuted", SrcC.Replace("Item is T", "Item is i32", StringComparison.Ordinal) + "func g(h: HA<SrcC<string>>) => ()\n",
                    "UnsatisfiedConstraint_Kd", string.Empty
                },
                {
                    "closedPayload", HasItem + "enum EW<S>\n    S is HasItem\n    A(S.Item)\n    B\nfunc g(e: EW<i32>) => ()\n",
                    "UnsatisfiedConstraint_Kd", string.Empty
                },
                { "inherited", BaseA + "struct DerA : BaseA\n    var m: i32\nfunc g(b: HA<DerA>) => ()\n", Inherited, string.Empty },
                {
                    "inheritedTwice", BaseA + "open struct DerA : BaseA\n    var m: i32\nstruct DerB : DerA\n    var n: i32\nfunc g(b: HA<DerB>) => ()\n",
                    "InvalidConstraint_Kd InvalidConstraint_Kd InvalidConstraint_Kd " +
                    "InvalidConstraint_Kd InvalidConstraint_Kd", string.Empty
                },
                {
                    "inheritedGeneric", HasItem + "open struct BaseG<T>\n    Self is HasItem\n    associate HasItem.Item is BaseG<T>.Item\n    var t: T\n" +
                    "struct DerG : BaseG<i32>\n    var m: i32\nfunc g(b: HA<DerG>) => ()\n", Inherited, string.Empty
                },
                {
                    "sourcesDisagree", Holder + "contract Sub<A, B> : Holder<A>, Holder<B>\nopen struct BaseP<T, U>\n    Self is Sub<T, U>\n" + Bindings +
                    "struct DerP : BaseP<i32, i32>\n    var m: i32\nfunc g(h: HB<DerP>) => ()\n",
                    "IncompatibleContractImplementation_Kd InvalidConstraint_Kd", string.Empty
                },
                {
                    "pathsDisagree", Holder + "open struct BaseP<T, U>\n    Self is Holder<T>\n    Self is Holder<U>\n" + Bindings +
                    "struct DerP : BaseP<i32, i32>\n    var m: i32\nfunc g(h: HB<DerP>) => ()\n",
                    "DuplicateBinding_Kd DuplicateBinding_Kd InvalidConstraint_Kd InvalidConstraint_Kd", string.Empty
                },
                {
                    "refinedDisagree", HasItem + "contract HasMore: HasItem\n    associate Elem\n    associate HasItem.Item is Elem\nstruct Src\n" +
                    "    Self is HasMore\n    associate HasMore.Elem is i32\nstruct WB<S>\n    S is HasItem\n    Self is HasItem\n    associate HasItem.Item is u8\n" +
                    "    Self is HasMore when S is HasMore\n        associate HasMore.Elem is i32\nfunc g(h: HA<WB<Src>>) => ()\n",
                    "InvalidConstraint_Kd InvalidAssociatedType_Kd InvalidConstraint_Kd", string.Empty
                },
                {
                    "noConformance", HasItem + "open struct BaseG<T>\n    Self is HasItem\n    associate HasItem.Item is T\n    var t: T\n" +
                    "struct DerX : BaseG\n    var m: i32\nfunc g(b: HA<DerX>) => ()\n",
                    "InvalidTypeFormation_Kd InvalidConstraint_Kd", string.Empty
                },
                {
                    "noConformanceArity", HasItem + "open struct BaseG<T>\n    Self is HasItem\n    associate HasItem.Item is T\n    var t: T\n" +
                    "struct DerX : BaseG<i32, u8>\n    var m: i32\nfunc g(b: HA<DerX>) => ()\n",
                    "InvalidTypeFormation_Kd InvalidConstraint_Kd", string.Empty
                },
                {
                    "virtualClause", VirtualBase + Slot + "\n        T is Missing\n        return value@follow\n" + Create,
                    "InvalidConstraint_Kd UnresolvedBinding_Kd", string.Empty // R7-C3 C3-1b (F's C2 rulings 284 (3), 294; DECISIONS Q13, dependent): the virtual's record over the override's unresolved `T is Missing` goes. R7-C2c2 c2-5b2 (F's CC-27 (2), superseding C2 rulings 301/308 for this form; SPEC 8.3.3): TransferRequired_Kd at `value@follow` goes, a dependent (AGENTS rule W): the Copy proof's walk reads the failed premise `T is Missing` (reported), so its open answer rests; before, a walk kept past the limit answered it, depending on who asked first
                },
                {
                    "vclause-nomiss", VirtualBase + Slot + "\n        return value@follow\n" + Create,
                    "TransferRequired_Kd", string.Empty // R7-C2c2 c2-5b2 (F's CC-27 (2)): virtualClause's twin without `T is Missing`: `T is Owned` grants no Copy (SPEC 8.7.1), so the open answer is the independent TransferRequired_Kd at `value@follow` (5:16)
                },
                {
                    "virtualBlock", "contract Marker\n" + VirtualBase + "    Self is Marker when T is Missing\n    " + Slot + " => value@follow\n" + Create,
                    "InvalidConstraint_Kd InvalidConstraint_Kd UnresolvedBinding_Kd", string.Empty // R7-C3 C3-1b (F's C2 ruling 301, DECISIONS Q13): the two `Self` records go (dependents). R7-C2c2 c2-5b2 (F's CC-27 (2), as virtualClause): TransferRequired_Kd at `value@follow` goes, a dependent of the failed premise `T is Missing` the Copy proof's walk reads
                },
                { "limitBesideError", Inspect + Box + $"func h(b: ref/{b65}) => inspect(b)\nfunc other() -> i32 => missing\n", "UnresolvedBinding_Kd", string.Empty },
                { "limitBesideField", Inspect + Box + $"struct Bad\n    public var m: Missing\n    public var big: {b65}\nfunc h(b: ref/Bad) => inspect(b)\n", "UnresolvedBinding_Kd", string.Empty },
                { "limitAfterLocal", Box + $"struct Bad<T>\n    public var v: T\n    public var m: Missing\nfunc two<T>(a: ref/Bad<T>, b: ref/{Nest("B", 65, "T")}) => ()\nfunc g(x: ref/Bad<i32>, y: ref/{b65}) => two(x, y)\n", "UnresolvedBinding_Kd", string.Empty },
                { "limitBeforeLocal", Box + $"struct Bad<T>\n    public var v: T\n    public var m: Missing\nfunc two<T>(b: ref/{Nest("B", 65, "T")}, a: ref/Bad<T>) => ()\nfunc g(x: ref/Bad<i32>, y: ref/{b65}) => two(y, x)\n", "UnresolvedBinding_Kd", string.Empty },
                { "staticLimit", Box + Zero + $"    public var b: {Nest("B", 64, "i32")}\n    public func zero() -> i32 => 1\nfunc g() -> i32 => call<Bad>()\n", "UnresolvedBinding_Kd", string.Empty },
                { "outerLimit", Box + $"func inner<T>() => ()\nfunc outer<T>() => inner<T>()\nfunc g() => outer<{b65}>()\n", string.Empty, string.Empty },
                { "toStringLimit", "struct B<T>\n" + Format + $"    public var v: T\nfunc g(b: ref/{b65}) -> string => Text.toString(b)\n", string.Empty, string.Empty },
                { "rowLimit", Box + $"func g(a: uniq/Array<{b65}>) => a.reserve(1)\n", string.Empty, "GenerationResourceLimit_Kd a.reserve(1)" },
                {
                    "localProjection", IterB + "func g() -> ()\n    let t: IB.(Iter<u8>).Tag = true\n    return\n",
                    "TypeMismatch_Kd UnsatisfiedConstraint_Kd", string.Empty
                },
                { "parameterProjection", IterG + "func g(t: IG<SrcU>.(Iter<i32>).Tag) => ()\n", "UnsatisfiedConstraint_Kd", string.Empty },
                { "elementProjection", IterB + "func g(a: Array<IB.(Iter<u8>).Tag>) => ()\n", "UnsatisfiedConstraint_Kd", string.Empty },
                {
                    "capturedProjection", IterB + "func g(t: IB.(Iter<u8>).Tag) -> ()\n    let c = func [t@move] () -> () => ()\n    return\n",
                    "UnsatisfiedConstraint_Kd", string.Empty
                },
            };
        }
    }

    // The forms reaching one instance by a call and by an Item, a VTable or a base call: the program, the labels of its generic function
    // instances and its Closure items.
    public static TheoryData<string, string, string, int> ReachedTwiceCases => new()
    {
        { "item", Count + "let f = count<i32>\nlet k = count<i64>\nrequire count<i32>(v@ref) + f(v@ref) + count<i64>(w@ref) + k(w@ref) == 4 else => $abort(\"item\")\n", "Fn count [i32] | Fn count [i64]", 0 },
        { "control", Count + "require count<i32>(v@ref) + count<i64>(w@ref) == 2 else => $abort(\"control\")\n", "Fn count [i32] | Fn count [i64]", 0 },
        { "closure", TwoWays("let f = func [x] () -> i32 => 1\n    return f()"), "Fn make [i32]", 1 },
        { "nested", TwoWays("let f = func [] () -> i32\n        let h = func [] () -> i32 => 1\n        return h()\n    return f()"), "Fn make [i32]", 2 },
        {
            "vtable",
            "open struct Box<T>\n    T is Owned\n    public init() => ()\n    public virtual func size(self: objref/Self) -> i32 => 1\n" +
                "struct Leaf<T> : Box<T>\n    T is Owned\n    public init() => ()\n    override func size(self: objref/Self) -> i32 => base.size() + 1\n" +
                "let leaf = Leaf<i32>.init()@obj\nlet box = Box<i32>.init()@obj\nrequire leaf.size() + box.size() == 3 else => $abort(\"vtable\")\n",
            "Fn init [Box<i32>] | Fn init [Leaf<i32>] | Fn size [Box<i32>] | Fn size [Leaf<i32>]", 0
        },
        {
            "held", Program(GenericClosureIdentityTest.HeldContextRef) + "let o = outer<A>\nrequire o(y@ref) == 1 else => $abort(\"held\")\n",
            "Fn init [Holder<closure () -> isize>] | Fn init [Holder<closure () -> isize>] | Fn outer [A] | Fn outer [B]", 4
        },
    };

    // K 4.4: every body of the root module whose definition does not instantiate, the top-level statements, the closure of a closed
    // function, both accessors of a closed struct and the default templates among them; generic bodies and library bodies only as the
    // targets of calls.
    [Fact]
    public void TheRootsAreTheClosedBodiesOfTheRootModules()
    {
        var (program, set) = Collect(Source);
        Assert.Equal(
            [
                "Closure host", "DefaultTemplate f", "DefaultTemplate g", "Fn after", "Fn f", "Fn g", "Fn host", "Fn init", "Fn later", "Fn plain",
                "Fn top", "Getter value.Get", "Setter value.Set",
            ],
            set.Items[..set.RootCount].ToArray().Select(x => Label(program, x)).Order(StringComparer.Ordinal));
        Assert.Equal(
            ["Fn init [Box<i32>]", "Fn pick [i32]", "library Fn init in struct Duration", "library Fn init in struct Stopwatch"],
            set.Items[set.RootCount..].ToArray().Select(x => Label(program, x)).Order(StringComparer.Ordinal));
    }

    // K 4.5 rows 1, 5 and 11: each callee is a target at its call, in location order (a default omitted by a call of f is its template's
    // call, the Closure is a target where its environment is made and where it is called through a borrow, pick and Box's init are
    // instances); every target is at a call or at one of the statements rows 11-13 name.
    [Fact]
    public void ClosedCallsAreTargetsInLocationOrder()
    {
        var (program, set) = Collect(Source);
        Assert.Equal(["Closure host", "Fn plain", "Closure host"], Targets(program, set, "Fn host"));
        Assert.Equal(["DefaultTemplate g", "Fn g"], Targets(program, set, "DefaultTemplate f"));
        Assert.Equal(
            [
                "Fn init", "Setter value.Set", "Getter value.Get", "Fn init [Box<i32>]", "library Fn init in struct Stopwatch", "Fn host", "Fn pick [i32]",
                "Fn after", "DefaultTemplate f", "Fn f",
            ],
            Targets(program, set, "Fn top"));
        for (var item = 0; item < set.Items.Length; item++)
        {
            var targets = set.Targets(item).ToArray();
            Assert.Equal(targets.OrderBy(static x => x.At.Block).ThenBy(static x => x.At.Index), targets);
            var body = program.Body(set.Items[item].BodyOrdinal);
            Assert.All(targets, x => Assert.True(x.At.Index == body.Blocks[x.At.Block].Count
                ? body.Blocks[x.At.Block].Terminator.Kind == MirTerminatorKind.Call
                : body.Statements[body.Blocks[x.At.Block].Start + x.At.Index] is
                    { Kind: MirStatementKind.Assign, Rvalue.Kind: MirRvalueKind.Aggregate or MirRvalueKind.Cast or MirRvalueKind.Use }));
        }
    }

    // SPEC 8.15.3, K 4.5: a call only the checks reach (after a return) is a target without the runtime bit, and a library body only such a
    // call reaches is in the checked set.
    [Fact]
    public void ACheckOnlyCallKeepsItsCalleeInTheCheckedSet()
    {
        var (program, set) = Collect(Source);
        Assert.Equal(["Fn later (check)", "library Fn init in struct Duration (check)"], Targets(program, set, "Fn after"));
        Assert.All(set.Targets(Item(program, set, "Fn top")).ToArray(), static x => Assert.True(x.Runtime));
    }

    // K 4.10 (DECISIONS R5-M77): the Generated column holds exactly the roots Mark is given and the items their runtime targets reach,
    // transitively; a callee only the checks reach stays checked only, a mark replaces the previous one and a new collection has none.
    [Fact]
    public void TheMarkIsTheRuntimeClosureOfItsRoots()
    {
        var c = MirBuildTest.Compile(Source);
        var program = c.BuildMir();
        var collector = new InstanceCollector(c.Types, c.Layout);
        var set = collector.Run(program, 1);
        set.Mark([Item(program, set, "Fn top")]);
        Assert.Equal(["Fn later", "library Fn init in struct Duration"], Marked(false));
        set.Mark([Item(program, set, "Fn after")]);
        Assert.Equal(["Fn after"], Marked(true));
        set.Mark([]);
        Assert.Empty(Marked(true));
        set.Mark([0]);
        program.Version++;
        Assert.DoesNotContain(Enumerable.Range(0, collector.Run(program, 1).Items.Length), set.IsGenerated);

        // The labels of the items whose Generated mark is the given one.
        string[] Marked(bool generated)
            => [.. Enumerable.Range(0, set.Items.Length).Where(x => set.IsGenerated(x) == generated).Select(x => Label(program, set.Items[x]))
                .Order(StringComparer.Ordinal)];
    }

    // K 4.3: a repeated run of a program version keeps its set. DECISIONS R5-M183 (the owner's (a), replacing "a program with validator
    // findings has an empty set"): a body with a finding is no root (the root loop) and no item of a call (Admit: host calls plain), and
    // every other item stays.
    [Fact]
    public void AVersionIsCollectedOnceAndABodyWithAFindingIsNoItem()
    {
        var c = MirBuildTest.Compile(Source);
        var program = c.BuildMir();
        var collector = new InstanceCollector(c.Types, c.Layout);
        var set = collector.Run(program, 1);
        var items = set.Items.Length;
        Assert.Same(set, collector.Run(program, 1));
        Assert.Equal(items, set.Items.Length);
        var labels = set.Items.ToArray().Select(x => Label(program, x)).ToArray();
        Assert.Contains("Fn plain", labels);
        Break(program, "plain", MirBodyKind.Fn);
        var broken = new InstanceCollector(c.Types, c.Layout).Run(program, 1);
        Assert.Equal(labels.Where(static x => x != "Fn plain"), broken.Items.ToArray().Select(x => Label(program, x)));
    }

    // SPEC 23.1.2, DECISIONS R5-M183 (the owner's (a)): what rests on a body with a finding has no record: f's own uses and the instance
    // of h that f alone requests (OversizedLayout_Kd at its T); every other record stays: static k's InvalidCLayout_Kd use and its
    // static-storage gap (A3b's declaration row; an i128 division is Binding's Opaque until H7), and broken j's own gap, whose declaration
    // row reads no body (R5-M183's G157 (1) amendment). Fail-before: the findings emptied the set; then j's gap was dropped.
    [Fact]
    public void ABodyWithAFindingDropsOnlyWhatRestsOnIt()
    {
        var c = MirBuildTest.Compile(CLayoutP + "func h<T>(value: T) => ()\nfunc f(value: " + Huge + ") => h(value@move)\n" +
            "group J\n    public var j: i32 = 0\ngroup K\n    public var k: i32 = P.init(1, ()).n\n");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var program = new MirBuilder(c).Build(SyntaxTable.LibraryModule + 1); // Uncollected: a version's records are reset only with its bodies (MirProgram.Clear).
        new MirAnalysis(c.Types).Run(program, 1); // The collector replays stepped bodies (its input contract, PLAN G951).
        Assert.Empty(program.Findings);
        Break(program, "f", MirBodyKind.Fn);
        Break(program, "j", MirBodyKind.StaticInit);
        var set = new InstanceCollector(c.Types, c.Layout).Run(program, 1);
        Assert.Equal(
            "InvalidCLayout_Kd P.init(1, ())|Unsupported_Kd public var j: i32 = 0|Unsupported_Kd public var k: i32 = P.init(1, ()).n",
            string.Join("|", program.Records(MirRecordClass.Collection).Select(x => $"{x.Code} {c.SyntaxOf(x.Subject).ToString().Split('\n')[0]}").Order(StringComparer.Ordinal)));
    }

    // DECISIONS R5-M183: Admit refuses a target with a finding only after the checks that read the request alone, so the EnclosingInstance
    // gap at the call of a generic container's group static's Closure (P42's member of the row, AGroupStaticsClosureIsTheGap's program),
    // whose body has one, stays, beside the static-storage gap at the declaration (the records rest on the request, not on the body);
    // Binding's state is its one record at the access. Before R7-P7c the test used an Item formed in a specialization's body, which R7-P7c
    // admits. Fail-before: the findings emptied the set.
    [Fact]
    public void ARequestsOwnGapAtABodyWithAFindingStays()
    {
        var c = MirBuildTest.Compile("struct Box<T>\n    T is Owned\n    public init() => ()\n    public group G\n        public let s = " + Four + GroupStaticCall);
        Assert.Equal([(DiagnosticCode.Unsupported_Kd, "Box<i32>.G.s")], c.Binding.Issues.Select(static x => (x.Code, x.Node.ToString())));
        var program = new MirBuilder(c).Build(SyntaxTable.LibraryModule + 1); // Uncollected: a version's records are reset only with its bodies (MirProgram.Clear).
        new MirAnalysis(c.Types).Run(program, 1); // The collector replays stepped bodies (its input contract, PLAN G951).
        var closure = program.Bodies.ToArray().Single(static x => x.Key.Kind == MirBodyKind.Closure); // Its Decl has no name for Break.
        program.Findings.Add(new(MirViolation.Callee, closure.Source));
        closure.HasFinding = true;
        var set = new InstanceCollector(c.Types, c.Layout).Run(program, 1);
        Assert.Equal(
            [(DiagnosticCode.Unsupported_Kd, "public let s = func []() -> isize => 4"), (DiagnosticCode.Unsupported_Kd, "Box<i32>.G.s()")],
            program.Records(MirRecordClass.Collection).Select(x => (x.Code, c.SyntaxOf(x.Subject).ToString())));
        Assert.DoesNotContain(set.Items.ToArray(), static x => x.Key.Body.Def.Kind == MirBodyKind.Closure);
    }

    // KD1, KD3: a generic callee is an instance keyed by its definition and erased substitution, represented by the substitution that first
    // admitted it, in the one view it selects; every item's key is erased exactly when its definition instantiates; Origin-only variants
    // are one item.
    [Fact]
    public void AGenericCalleeIsAnInstanceOfItsErasedSubstitution()
    {
        var c = MirBuildTest.Compile("func pick<T>(value: T) -> T => value@move\nfunc keep<T>(value: T) -> T\n    T is Copy\n    return value\n" +
            "func host(a: ref/i32, b: ref/i32) -> i32\n    _ = keep(a)\n    _ = keep(b)\n    return 0\nlet x = 1\nlet y = 2\n" +
            "require host(x@ref, y@ref) == 0 and pick(3) == 3 and pick(true) else => $abort(\"pick\")\n");
        var program = c.BuildMir();
        var set = new InstanceCollector(c.Types, c.Layout).Run(program, 1);
        Assert.Empty(program.Records(MirRecordClass.Collection));
        Assert.All(set.Items.ToArray(), x => Assert.Equal(x.Key.Body.Def.Decl is { } decl && c.Types.Instantiates(decl), x.Key.Body.Erased is not null));
        Assert.All(set.Items.ToArray(), x => Assert.Same(x.Key.Body.Erased, x.Representative is null ? null : c.Types.Erase(x.Representative)));
        Assert.Equal(["Fn keep [ref/i32]", "Fn pick [bool]", "Fn pick [i32]"], set.Items[set.RootCount..].ToArray().Select(x => Label(program, x)).Order(StringComparer.Ordinal));
        var keep = Item(program, set, "Fn keep [ref/i32]");
        Assert.Equal([keep, keep], set.Targets(Item(program, set, "Fn host")).ToArray().Select(static x => x.Item).Where(x => x == keep));
    }

    // SPEC 8.13.3, DECISIONS R4-M180 (PLAN G157 (30)): an erased substitution binds no Origin, so an instance reached by a call (whose
    // substitution binds the callee's Origins) and by an Item, a VTable or a base call (whose substitutions bind none) is one item, with
    // one item per Closure of it, nested and held ones (BU-60's held representative) included; count<i32> and count<i64> stay two.
    // Fail-before: every form but the control was two items (two per Closure).
    [Theory]
    [MemberData(nameof(ReachedTwiceCases))]
    public void AnInstanceReachedTwoWaysIsOneItem(string form, string source, string instances, int closures)
    {
        var c = MirBuildTest.Compile(source);
        Assert.True(c.Binding.Result.IsComplete, form + ": " + MinimalEmissionTest.Describe(c));
        var program = c.BuildMir();
        var set = new InstanceCollector(c.Types, c.Layout).Run(program, 1);
        Assert.Empty(program.Records(MirRecordClass.Collection));
        var items = set.Items[set.RootCount..].ToArray().Where(x => x.BodyOrdinal >= 0 && program.Body(x.BodyOrdinal).Source.Module == 0).ToArray();
        Assert.Equal(instances, string.Join(" | ", items.Where(static x => x.Key.Body.Def.Kind == MirBodyKind.Fn && x.Representative is not null)
            .Select(x => Label(program, x)).Order(StringComparer.Ordinal)));
        Assert.Equal(closures, items.Count(static x => x.Key.Body.Def.Kind == MirBodyKind.Closure));
    }

    // K 4.6: a recursion under one substitution reuses its item; one whose key grows stops when 16 items of its definition are on the chain,
    // with GenerationResourceLimit_Kd at the recursive call, and collection goes on.
    [Fact]
    public void RecursionReusesItsItemAndAGrowingKeyStopsAtItsCall()
    {
        var c = MirBuildTest.Compile(GenericStorageEmissionTest.Box + "func count<T>(n: i32, value: T) -> i32\n    T is Copy\n    if n == 0 => return 0\n" +
            "    return count(n - 1, value) + 1\nfunc grow<T>(value: T, n: i32) -> i32 => if n == 0 => 0 else => grow<Box<T>>(Box<T>.init(value@move), n - 1)\n" +
            "require count(2, 7) == 2 and grow<i32>(1, 3) == 0 else => $abort(\"recursion\")\n");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var program = c.BuildMir();
        var set = new InstanceCollector(c.Types, c.Layout).Run(program, 1);
        var count = Item(program, set, "Fn count [i32]");
        Assert.Contains(set.Targets(count).ToArray(), x => x.Item == count);
        Assert.Equal(16, set.Items.ToArray().Count(x => Label(program, x).StartsWith("Fn grow", StringComparison.Ordinal)));
        var record = Assert.Single(program.Records(MirRecordClass.Collection));
        Assert.Equal((DiagnosticCode.GenerationResourceLimit_Kd, "grow<Box<T>>(Box<T>.init(value@move), n - 1)"), (record.Code, c.SyntaxOf(record.Subject).ToString()));
    }

    // PLAN G128, PD30 (R7-T1; the owner's RQ12): the collector reads no storage verdict, so an instance whose stored Types nest past
    // Binding's bound is an instance like its twin one level below, with no collector record: Option^31<ref/i32> (storage depth 63) and
    // Array^64<i32>, Option^32<ref/i32> (65) and Array^65<i32> (before: the storage-nesting gap, Unsupported_Kd at the call). A5's
    // retention meets Binding's bound at the call (OwnershipDepthLimit_Kd, MirPublicationTest.ChainsBoundIsA5sRecordAtTheCall).
    [Theory]
    [InlineData("Option", 31)]
    [InlineData("Option", 32)]
    [InlineData("Array", 64)]
    [InlineData("Array", 65)]
    public void StorageNestingPastTheBoundIsAnInstance(string wrapper, int depth)
    {
        var type = string.Concat(Enumerable.Repeat(wrapper + "<", depth)) + (wrapper == "Option" ? "ref/i32" : "i32") + new string('>', depth);
        var value = wrapper == "Option" ? ".None" : "[]";
        var c = MirBuildTest.Compile($"func pick<T>(value: T) -> T => value@move\npublic func main() -> ()\n    let v: {type} = {value}\n    let w = pick(v@move)\n    return\n");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var program = c.BuildMir();
        var set = new InstanceCollector(c.Types, c.Layout).Run(program, 1);
        Assert.Contains(set.Items.ToArray(), x => Label(program, x).StartsWith("Fn pick", StringComparison.Ordinal));
        Assert.Empty(program.Records(MirRecordClass.Collection));
    }

    // SPEC 8.15.3 (R8-A1d; R7-T1): a generic owning iteration over Array^61<i32> and over Array^62<i32>, past Binding's bound, is an
    // instance with no collector record (before R7-T1: the storage-nesting gap, Unsupported_Kd at the requesting call, from 62).
    [Theory]
    [InlineData("    var it = a@move.intoIterator()\n    _ = it.next()\n")]
    [InlineData("    for x in a@move\n        Console.writeLine(\"x\")\n")]
    public void GenericOwningIterationsPastTheBoundAreInstances(string operation)
    {
        foreach (var depth in new[] { 61, 62 })
        {
            var type = string.Concat(Enumerable.Repeat("Array<", depth)) + "i32" + new string('>', depth);
            var c = MirBuildTest.Compile($"func f<T>(a: Array<T>)\n{operation}public func main() -> ()\n    var a: {type} = []\n    f(a@move)\n    return\n");
            Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
            var program = c.BuildMir();
            _ = new InstanceCollector(c.Types, c.Layout).Run(program, 1);
            Assert.Empty(program.Records(MirRecordClass.Collection));
        }
    }

    // SPEC 22.9.4 (R8-W1a, ending R5-M146's buffer half): FixedBuffer's and HeapBuffer's reserve are Kimigayo bodies, so a requirement call
    // and a requirement Item of BufferWriter.reserve at either buffer admit that body as their target and record nothing.
    [Theory]
    [InlineData("Text.FixedBuffer", "    match w.reserve(4)\n")]
    [InlineData("Text.FixedBuffer", "    let reserve = W.reserve\n    match reserve(w, 4)\n")]
    [InlineData("Text.HeapBuffer", "    match w.reserve(4)\n")]
    [InlineData("Text.HeapBuffer", "    let reserve = W.reserve\n    match reserve(w, 4)\n")]
    public void AStandardBufferReserveIsABodyWitness(string buffer, string reserve)
    {
        var c = MirBuildTest.Compile(
            "func room<W>(w: uniq/W) -> i32\n    W is BufferWriter\n" + reserve + "        .Ok(_) => return 1\n        .Err(_) => return 0\n" +
            $"func use(buffer: uniq/{buffer}) -> i32 => room(buffer)\npublic func main() -> () => ()\n");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var program = c.BuildMir();
        var set = new InstanceCollector(c.Types, c.Layout).Run(program, 1);
        Assert.Empty(program.Records(MirRecordClass.Collection));
        var body = Assert.Single(set.Items.ToArray().Select(x => Label(program, x)), static x => x.StartsWith("library Fn reserve ", StringComparison.Ordinal));
        Assert.Contains(buffer["Text.".Length..], body, StringComparison.Ordinal);
    }

    // SPEC 22.6, 8.6.4 (DECISIONS R8-M19, ending R5-M146's BodylessWitness gap): a #LibraryImport function that is a requirement's witness
    // is the Import item a requirement call and a requirement Item target, where the Item is formed and where it is called, with no record:
    // the one item of the import, which its direct call targets too.
    [Theory]
    [InlineData("    return C.now()\n", 2)]
    [InlineData("    let now = C.now\n    return now()\n", 3)]
    public void AnImportWitnessIsItsCallsTarget(string body, int sites)
    {
        var c = MirBuildTest.Compile(
            "contract Clock\n    func now() -> u32\nstruct Win\n    Self is Clock\n    #LibraryImport(\"kernel32\", \"GetLastError\")\n" +
            "    public func now() -> u32\nfunc tick<C>() -> u32\n    C is Clock\n" + body +
            "func use() -> u32 => tick<Win>() + Win.now()\npublic func main() -> () => ()\n");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var program = c.BuildMir();
        var set = new InstanceCollector(c.Types, c.Layout).Run(program, 1);
        Assert.Empty(program.Records(MirRecordClass.Collection));
        var import = Assert.Single(Enumerable.Range(0, set.Items.Length), x => set.Items[x].Key.Kind == MonoKind.Import);
        Assert.Equal("now", set.Items[import].Key.Symbol!.Name);
        Assert.Empty(set.Targets(import).ToArray());
        Assert.Equal(sites, Enumerable.Range(0, set.Items.Length).Sum(x => set.Targets(x).ToArray().Count(t => t.Item == import)));
    }

    // SPEC 22.6 ¶2, 8.6.3 (OSF3b's row 29; T's ruling 196, PLAN G1454 folded into OSF3b): a handler whose `handle` is a #LibraryImport
    // witness, a receiverless struct Type function, is valid: check has no record, and its interrupt entry's one target is the import's
    // item, which has none of its own (the import's own rule, Imported).
    [Fact]
    public void AnImportHandlerIsItsEntrysTarget()
    {
        const string Source = "#if os == \"none\"\n    struct TimerTick\n        Self is X86.InterruptHandler\n\n" +
            "        #LibraryImport(\"board\", \"on_tick\")\n        public func handle(frame: ref/X86.InterruptFrame)\n\n" +
            "    group Interrupts\n        func install(table: raw/u64)\n            unsafe\n                table[64] = X86.entry<TimerTick>()@u64\n";
        var c = Compilation.CreateForTest();
        c.Project.ProjectFile.OutputKind = OutputKind.Library;
        c.Project.ProjectFile.NativeRequirements[TargetProfile.None.Target] = new(StringComparer.Ordinal) { ["board"] = new() { Kind = "static" } };
        Assert.True(c.Prepare(TargetProfile.None.Target));
        c.Kotonoha.AddSource(new SourceDocument("Board.kimi", Source));
        c.Check();
        Assert.Equal(string.Empty, TimeLibraryTest.Errors(c));
        var set = c.Instances!;
        var entry = Assert.Single(Enumerable.Range(0, set.Items.Length), x => set.Items[x].Key.Kind == MonoKind.InterruptEntry);
        var import = Assert.Single(set.Targets(entry).ToArray()).Item;
        Assert.Equal((MonoKind.Import, "handle"), (set.Items[import].Key.Kind, set.Items[import].Key.Symbol!.Name));
        Assert.Empty(set.Targets(import).ToArray());
        Assert.Empty(c.BuildMir().Records(MirRecordClass.Collection));
    }

    // DECISIONS BU-11 (PLAN G153 (2)), R7-T1 (the owner's RQ12): Binding's storage bound is a property of each instance, whatever was
    // prepared before it and in whatever order its parts are walked, and the collector reads none of it, so each is an instance with no
    // collector record in every order. `h` places its Type argument 3 levels down, so Box^61 (i32 at level 64) is within Binding's bound
    // and Box^62 past it, alone and before or after the other; AB and BA store Box^57 in one Field and 4 levels deeper in the other, in
    // either Field order (AB^56 within the bound); Tag stores no Field, so its Type argument alone passes it. Before R7-T1: the
    // storage-nesting gap (Unsupported_Kd) at each requesting call past the bound.
    [Theory]
    [InlineData("Box^61", "")]
    [InlineData("Box^62", "")]
    [InlineData("Box^61 Box^62", "")]
    [InlineData("Box^62 Box^61", "")]
    [InlineData("AB^56", "")]
    [InlineData("AB^57", "")]
    [InlineData("BA^57", "")]
    [InlineData("Tag^61 Tag^61", "")]
    public void StorageNestingIsAPropertyOfTheInstance(string arguments, string refused)
    {
        var c = MirBuildTest.Compile(
            "struct Box<T>\n    public let value: T\nstruct AB<A, B>\n    public let a: A\n    public let b: B\nstruct BA<A, B>\n    public let b: B\n" +
            "    public let a: A\nstruct Tag<T>\nfunc h<T>(x: Option<raw/T>) => ()\npublic func main() -> ()\n" +
            string.Concat(arguments.Split(' ').Select(x => $"    h<{Text(x)}>(.None)\n")) + "    return\n");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var program = c.BuildMir();
        var set = new InstanceCollector(c.Types, c.Layout).Run(program, 1);
        Assert.Equal(
            refused.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(x => (DiagnosticCode.Unsupported_Kd, $"h<{Text(x)}>(.None)")),
            program.Records(MirRecordClass.Collection).Select(x => (x.Code, c.SyntaxOf(x.Subject).ToString())));

        static string Text(string argument)
        {
            var depth = int.Parse(argument[(argument.IndexOf('^') + 1)..], CultureInfo.InvariantCulture);
            var box = Nest("Box", depth, "i32");
            return argument[..argument.IndexOf('^')] switch
            {
                "Box" => box,
                "Tag" => $"Tag<{Nest("Array", depth, "i32")}>",
                var holder => $"{holder}<{box}, {Nest("Box", 4, box)}>",
            };
        }
    }

    // DECISIONS BU-12 (PLAN G153 (2)), R7-T1 (the owner's RQ12): the Types of one strongly connected component of storage share its
    // height, the largest exit, so Binding's walk decides a cycle by its exits in every order, and the collector reads none of it: each is
    // an instance with no collector record in every order. R and X (X stores R through a handle, R stores Box^200) pass Binding's bound;
    // `L`, which stores itself through Option<rc/L<T>>, is within it with Box^59 (h's 3 levels + 60) and past it with Box^61, either way
    // round; a ring of 16, 17 or 63 structs is within it, a ring of 64 passes the 256 Types the walk's path may hold. A growing G reaches
    // that cap in every order, G2 repeats; N stores its T, a Tuple tree as deep as the growth, before its growth Field, so the walk reaches
    // the cap only because it enters each Type once (RetentionTest.GrowingRecursiveContractsAreTheLimit guards the same through A5's
    // retention); behind raw, nothing the collector generates grows. Over the cap Binding's verdict may depend on the other Types the
    // program prepares (a 63-ring behind Box^4 alone, and once S1 is prepared: the owner's accepted residual), which no collector record
    // reads any more. Before R7-T1: the storage-nesting gap (Unsupported_Kd) at each call past the bound.
    [Theory]
    [InlineData(0, "R X", "")]
    [InlineData(0, "X R", "")]
    [InlineData(0, "X", "")]
    [InlineData(0, "OL59", "")]
    [InlineData(0, "L59 OL59", "")]
    [InlineData(0, "OL59 L59", "")]
    [InlineData(0, "OL61 L61", "")]
    [InlineData(16, "S1", "")]
    [InlineData(17, "S1", "")]
    [InlineData(17, "S9 OS1", "")]
    [InlineData(63, "S1", "")]
    [InlineData(64, "S1", "")]
    [InlineData(63, "W4", "")]
    [InlineData(63, "W4 W4", "")]
    [InlineData(63, "W4 S1 W4", "")]
    [InlineData(0, "G", "")]
    [InlineData(0, "G2 G", "")]
    [InlineData(0, "G G2", "")]
    [InlineData(0, "N", "")]
    public void StorageNestingIsAPropertyOfTheComponent(int ring, string arguments, string refused)
    {
        var c = MirBuildTest.Compile(
            $"struct Box<T>\n    public let value: T\nstruct R<T>\n    public let x: X<T>\n    public let y: {Nest("Box", 200, "T")}\nstruct X<T>\n" +
            "    public let r: Option<rc/R<T>>\nstruct L<T>\n    public let next: Option<rc/L<T>>\n    public let v: T\nstruct G<T>\n" +
            "    public let next: Option<rc/G<(T, T)>>\nstruct G2<T>\n    public let next: Option<rc/G2<T>>\nstruct N<T>\n    public let v: T\n" +
            "    public let next: Option<rc/N<(T, T)>>\n" + Ring(ring) + "func h<T>(x: Option<raw/T>) => ()\npublic func main() -> ()\n" +
            string.Concat(arguments.Split(' ').Select(x => $"    h<{Text(x)}>(.None)\n")) + "    return\n");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var program = c.BuildMir();
        // The collector walks on the compile stack, as its pipeline site does (CompilerThread.Run; DECISIONS R4-M178).
        CompilerThread.Run((c.Types, c.Layout, program), static s => new InstanceCollector(s.Types, s.Layout).Run(s.program, 1));
        Assert.Equal(
            refused.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(x => (DiagnosticCode.Unsupported_Kd, $"h<{Text(x)}>(.None)")),
            program.Records(MirRecordClass.Collection).Select(x => (x.Code, c.SyntaxOf(x.Subject).ToString())));

        static string Text(string argument) => argument switch
        {
            "R" or "X" or "G" or "G2" or "N" => argument + "<i32>",
            "OS1" => "Option<rc/S1>",
            "W4" => Nest("Box", 4, "S1"),
            ['O', 'L', ..] => $"Option<rc/{Text(argument[1..])}>",
            ['L', ..] => $"L<{Nest("Box", int.Parse(argument[1..], CultureInfo.InvariantCulture), "i32")}>",
            _ => argument,
        };
    }

    // DECISIONS BU-12, R5-M170 (the owner's approval names this row; R7-T1, RQ12's for its 65): a ring of structs linked by Option<rc/…>
    // is an instance, so a value of it reaches the collector's drop glue; its glue items repeat Option at one height, no growth, so 50
    // structs, past K 4.6's former depth of 128 items, have no record, and so do 64, the largest ring under Binding's storage walk's cap,
    // and 65, past it (the collector reads no storage verdict; before R7-T1, the storage-nesting gap at the call, PLAN G128).
    [Theory]
    [InlineData(50, "")]
    [InlineData(64, "")]
    [InlineData(65, "")]
    public void StorageRingsHaveNoGrowth(int ring, string records)
    {
        var c = MirBuildTest.Compile(
            Ring(ring) + "func pick<T>(value: T) -> T => value@move\npublic func main() -> ()\n    let v: Option<rc/S1> = .None\n    let w = pick(v@move)\n" +
            "    return\n");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var program = c.BuildMir();
        var set = new InstanceCollector(c.Types, c.Layout).Run(program, 1);
        Assert.Equal(records, string.Join(" | ", program.Records(MirRecordClass.Collection).Select(x => $"{x.Code} {c.SyntaxOf(x.Subject)}")));
    }

    // DECISIONS R5-M170: nesting without growth has no limit, where K 4.6's depth counted every admission: an 80-deep generic chain comparing
    // a closed 50-deep Tuple nest (R5-M166's parts), the chain ending in 50 nested generic constructors, and 20 Runner structs each run
    // through one shared generic helper, whose items repeat at one substitution height.
    [Theory]
    [InlineData("compare")]
    [InlineData("constructors")]
    [InlineData("helper")]
    public void NestingWithoutGrowthHasNoLimit(string shape)
    {
        var c = MirBuildTest.Compile(shape switch
        {
            "compare" => Chain("    let x = " + new string('(', 50) + "\"s\"" + string.Concat(Enumerable.Repeat(", 1)", 50)) + "\n    return x == x\n"),
            "constructors" => string.Concat(Enumerable.Range(1, 49).Select(static k => $"struct D{k}<T>\n    T is Copy\n    public var x: D{k + 1}<T>\n" +
                $"    public init(value: T) => self.x = D{k + 1}<T>.init(value)\n    drop => ()\n")) +
                "struct D50<T>\n    T is Copy\n    public var v: T\n    public init(value: T) => self.v = value\n    drop => ()\n" +
                Chain("    let x = D1<T>.init(a)\n    return true\n"),
            _ => "contract Runner\n    func run(self: ref/Self) -> i32\ngroup Helpers\n    public func wrap<T>(x: T) -> i32\n        T is Runner\n" +
                "        return x.run()\n" + string.Concat(Enumerable.Range(1, 20).Select(static k =>
                $"struct A{k}<T>\n    Self is Runner\n    public init() => ()\n" +
                $"    public func run(self: ref/Self) -> i32 => {(k == 20 ? "0" : $"Helpers.wrap(A{k + 1}<T>.init())")}\n")) +
                "public func main() -> ()\n    let r = Helpers.wrap(A1<i32>.init())\n    return\n",
        });
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var set = new InstanceCollector(c.Types, c.Layout).Run(c.BuildMir(), 1);
        Assert.Equal(string.Empty, string.Join(" | ", c.BuildMir().Records(MirRecordClass.Collection).Select(x => $"{x.Code} {c.SyntaxOf(x.Subject)}")));

        static string Chain(string last)
            => string.Concat(Enumerable.Range(1, 79).Select(static i => $"func g{i}<T>(a: T) -> bool\n    T is Copy\n    return g{i + 1}(a)\n")) +
                "func g80<T>(a: T) -> bool\n    T is Copy\n" + last + "func start() -> bool => g1(1)\n";
    }

    // DECISIONS R5-M170: growth stops at its site with GenerationResourceLimit_Kd: a mutual cycle adding Option, at its 17th generation;
    // a non-regular value behind an object handle, its drop glue at the destroyed local (its creating call an instance, R7-T1); a drop
    // glue cycle through 130 structs growing once per lap; a written nest of 130 behind a handle, past the height cap
    // of 128; a branching non-regular Type, at the 1,025th glue item of its declaration; and the Known limit, growth written into a chain
    // of distinct functions (each adding Option), at its 17th generation, though nothing recurs. A refused key is refused once: a
    // destructor creating a growing object requests its glue key from the descriptor and the local's handle glue (the creation's temp is
    // moved into the object, so its Drop destroys nothing and asks none, PLAN G641), one record at the first request. The cap is the
    // requested Type's: a handle past it is refused though an earlier handle admitted the release key its glue shares (U11).
    [Theory]
    [InlineData("requested", "GenerationResourceLimit_Kd Kimi.Intrinsics.makeObj(Expanding<Marker<T>>.init())")]
    [InlineData("mutual", "GenerationResourceLimit_Kd f(value@move, n)")]
    [InlineData("handle", "GenerationResourceLimit_Kd let c = Chain<i32>.init()")]
    [InlineData("cycle", "GenerationResourceLimit_Kd let v: Option<obj/C1<i32>> = .None")]
    [InlineData("height", "GenerationResourceLimit_Kd let v")]
    [InlineData("shared", "GenerationResourceLimit_Kd rc/W<W<")]
    [InlineData("breadth", "GenerationResourceLimit_Kd let v: Option<obj/Nest<i32>> = .None")]
    [InlineData("written", "GenerationResourceLimit_Kd Helpers.wrap(A17<Option<T>>.init())")]
    public void GrowthStopsAtItsSite(string shape, string records)
    {
        var c = MirBuildTest.Compile(shape switch
        {
            "requested" => "struct Marker<T>\nstruct Expanding<T>\n    drop\n        let next = Kimi.Intrinsics.makeObj(Expanding<Marker<T>>.init())\n" +
                "let root = Expanding<i32>.init()\n",
            "mutual" =>"func f<T>(value: T, n: i32) -> i32\n    require n > 0 else => return 0\n    return g<Option<T>>(.Some(value@move), n - 1)\n" +
                "func g<T>(value: T, n: i32) -> i32 => h(value@move, n)\nfunc h<T>(value: T, n: i32) -> i32 => f(value@move, n)\n" +
                "func start() -> i32 => f(1, 3)\n",
            "handle" => "struct Chain<T>\n    public let next: Option<obj/Chain<(T, T)>>\n    public init()\n        self.next = .None\n" +
                "public func main() -> ()\n    let c = Chain<i32>.init()\n    return\n",
            "cycle" => string.Concat(Enumerable.Range(1, 130).Select(static k =>
                $"struct C{k}<T>\n    public var next: obj/C{(k % 130) + 1}<{(k == 130 ? "(T, T)" : "T")}>\n")) +
                "public func main() -> ()\n    let v: Option<obj/C1<i32>> = .None\n    return\n",
            "height" => "struct W<T>\n    public var next: Option<obj/T>\npublic func main() -> ()\n    let v: Option<obj/" +
                string.Concat(Enumerable.Repeat("W<", 130)) + "i32" + new string('>', 130) + "> = .None\n    return\n",
            "shared" => "struct W<T>\n    public var p: raw/T\nfunc use(v: rc/" + string.Concat(Enumerable.Repeat("W<", 130)) + "i32" +
                new string('>', 130) + ", s: rc/W<i32>) -> ()\n    return\n",
            "breadth" => "struct Nest<T>\n    public let a: Option<obj/Nest<(T, i8)>>\n    public let b: Option<obj/Nest<(i8, T)>>\n" +
                "public func main() -> ()\n    let v: Option<obj/Nest<i32>> = .None\n    return\n",
            _ => "contract Runner\n    func run(self: ref/Self) -> i32\ngroup Helpers\n    public func wrap<T>(x: T) -> i32\n        T is Runner\n" +
                "        return x.run()\n" + string.Concat(Enumerable.Range(1, 20).Select(static k =>
                $"struct A{k}<T>\n    Self is Runner\n    public init() => ()\n" +
                $"    public func run(self: ref/Self) -> i32 => {(k == 20 ? "0" : $"Helpers.wrap(A{k + 1}<Option<T>>.init())")}\n")) +
                "public func main() -> ()\n    let r = Helpers.wrap(A1<i32>.init())\n    return\n",
        });
        var program = c.BuildMir();
        var set = new InstanceCollector(c.Types, c.Layout).Run(program, 1);
        var actual = string.Join(" | ", program.Records(MirRecordClass.Collection).Select(x => $"{x.Code} {c.SyntaxOf(x.Subject)}"));
        Assert.True(
            shape is "height" or "shared" ? actual.StartsWith(records, StringComparison.Ordinal) && program.Records(MirRecordClass.Collection).Count() == 1 : actual == records,
            actual);
        if (shape == "breadth")
        {
            Assert.Equal(1024, set.Items.ToArray().Count(x => Label(program, x).StartsWith("DropGlue Nest<", StringComparison.Ordinal)));
        }
    }

    // DECISIONS R5-M170, V16: a chain of 200, 400 and 800 distinct generic functions has no record, and the collector's items and Work grow
    // in proportion; Work counts admission's walk, which a key of an identity without an admitted item skips (no ancestor can share it).
    [Fact]
    public void AChainWithoutGrowthScalesLinearly()
    {
        var work = new[] { 200, 400, 800 }.Select(static n =>
        {
            var c = MirBuildTest.Compile(string.Concat(Enumerable.Range(0, n).Select(i =>
                $"func step{i}<T>(value: T) -> T => {(i == n - 1 ? "value@move" : $"step{i + 1}<T>(value@move)")}\n")) + "let x = step0<i32>(1)\n");
            var collector = new InstanceCollector(c.Types, c.Layout);
            var set = collector.Run(c.BuildMir(), 1);
            Assert.Empty(c.BuildMir().Records(MirRecordClass.Collection));
            return (Items: (double)set.Items.Length, Work: (double)collector.Work);
        }).ToArray();
        Assert.InRange(work[1].Items / work[0].Items, 1.8, 2.2);
        Assert.InRange(work[2].Items / work[0].Items, 3.6, 4.4);
        Assert.InRange(work[1].Work / work[0].Work, 1.8, 2.2);
        Assert.InRange(work[2].Work / work[0].Work, 3.6, 4.4);
    }

    // R7-T1 (R1.2), DECISIONS R5-M151, BU-38: the collector's one reading of a substitution's cause at a site (Formed) makes the instance
    // for Formed and refuses the request otherwise. Incomplete, a substitution that does not complete, is a broken contract, which the
    // collector's one record path keeps only where TyCtxt.BindingComplete holds: in an incomplete compilation it may rest on a part Binding
    // rejected, a dependent without a record; no source reaches it in a complete one, so it is read directly here. HeightLimit is a use in
    // MirReport's limit table, made in the collector's run alone, its TypeHeightLimit_Kd at the run's end
    // (AHeightPastTheLimitIsAResourceRecordAtItsFormingSite): read here, outside a run, it is a broken contract that throws (PLAN G651 U2b,
    // B's ruling 16; before, the use was dropped silently). Layout's Rejected row maps a part Binding rejected to the same broken contract.
    [Theory]
    [InlineData(false, "")]
    [InlineData(true, "InternalInvariant_Kd")]
    public void AnIncompleteSubstitutionIsABrokenContractInACompleteCompilation(bool complete, string records)
    {
        var c = MirBuildTest.Compile((complete ? string.Empty : "struct Bad\n    public var m: Missing\n") + "public func main() -> () => ()\n");
        Assert.Equal(complete, c.Binding.Result.IsComplete);
        var collector = new InstanceCollector(c.Types, c.Layout);
        var program = c.BuildMir();
        var set = collector.Run(program, 1); // The program whose report takes the records.
        Assert.NotEqual(0, set.Items.Length);
        var collected = program.Records(MirRecordClass.Collection).Count();
        var site = SourceRef.Of(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "main"));
        var causes = new[] { TyCtxt.Formation.Formed, TyCtxt.Formation.Incomplete };
        Assert.Equal([true, false], causes.Select(x => collector.Formed(x, 0, site, site)));
        Assert.Throws<InvalidOperationException>(() => collector.Formed(TyCtxt.Formation.HeightLimit, 0, site, site));
        Assert.Equal(records, string.Join(' ', program.Records(MirRecordClass.Collection).Skip(collected).Select(static x => x.Code)));
        Assert.Equal(DiagnosticCode.InternalInvariant_Kd, collector.RecordOf(Layout.Outcome.Rejected));
    }

    // IMPL A.4, 21.3.2 (R7-T1; DECISIONS R5-M171): a substitution a site requests past IMPL A.4's Type height (8,192) is one Resource record,
    // TypeHeightLimit_Kd with its limit, at the site whose Type forms it, and nothing else: a call's composition, by growth adding 900
    // layers a generation (grow450, before R5-M170's 17th generation) or in a chain of distinct functions whose 19th call forms 8,551
    // (chain20); a body local's written Type in its instance (localh: f19's local forms 8,553), at the local, not at the requesting call;
    // a Closure's result in its instance (clores150, the Front's twin t2-clores-over: 8,252, at the Closure's local) and a nested
    // function's local (nest150, t2-nest-over: at inner's local). Before: the storage-nesting gap (Unsupported_Kd) at the first call past
    // Binding's bound; without the answer frame, InternalInvariant_Kd at the project.
    [Theory]
    [InlineData("grow450", "mid<Box<")]
    [InlineData("chain20", "f20<Box<")]
    [InlineData("local450", "let x: Option<raw/Box<")]
    [InlineData("clores150", "let g = func")]
    [InlineData("nest150", "let y: Option<raw/Box<")]
    public void AHeightPastTheLimitIsAResourceRecordAtItsFormingSite(string shape, string site)
    {
        var c = MinimalEmissionTest.Check(DeepSource(shape));
        var record = Assert.Single(TestDiagnostics.Of(c), static x => x.Severity == Kimi.Diagnostics.DiagnosticSeverity.Error);
        Assert.Equal((nameof(DiagnosticCode.TypeHeightLimit_Kd), "A Type formed here is higher than the implementation limit of 8192"), (record.Code, record.Message));
        Assert.StartsWith(site, record.Text, StringComparison.Ordinal);
    }

    // IMPL A.4, 21.3.2 (R7-T1; DECISIONS R5-M171): an instance whose stored Type passes IMPL A.4's height (f19's W<Box^8100<i32>>, its Field
    // or Case payload Option<raw/Box^150<T>> forming 8,252) is its own cause, published with the instance: one TypeHeightLimit_Kd per
    // instance and declaration, at its least use (the local; the `.None` beside it and a second Type holding the instance are uses of it),
    // never Rejected's InternalInvariant_Kd and never at a call whose composition only names the instance (wboth: g<W<T>>() reads none of
    // its storage); two instances are two records (wpair). The Front's twins t2-field-over, t2-case-over, t3-fieldboth-over.
    [Theory]
    [InlineData("wfield150", 1)]
    [InlineData("wcase150", 1)]
    [InlineData("wboth150", 1)]
    [InlineData("wtwo150", 1)]
    [InlineData("wpair150", 2)]
    public void AStoredTypePastTheLimitIsOneResourceRecordPerInstance(string shape, int count)
    {
        var c = MinimalEmissionTest.Check(DeepSource(shape));
        var records = TestDiagnostics.Of(c).Where(static x => x.Severity == Kimi.Diagnostics.DiagnosticSeverity.Error).ToArray();
        Assert.Equal(Enumerable.Repeat(nameof(DiagnosticCode.TypeHeightLimit_Kd), count), records.Select(static x => x.Code));
        Assert.All(records, static x => Assert.StartsWith("let ", x.Text, StringComparison.Ordinal));
    }

    // R7-T1 (N1; PLAN G651 U2b R1-R3): after Binding's run a requesting site's height refusal is answered to the formation owning it
    // (TyCtxt.Answered) under the innermost after-run owner, which the read of it answers to. On chain20, f19's call composed with f19's
    // instance (T = Box^8100<i32>) forms 8,551: the collector's run records it at the call and Binding nothing. In a body site, Answered
    // gives HeightLimit and marks the site once at its subject as a fallback, with no record. In the collector's answer frame, Answered
    // gives HeightLimit again without a record, while TyCtxt.Compose, which owns no refusal, gives Incomplete and the frame's close reports
    // it with no record (R7-T1's broken contract, which the collector's run throws after the close); outside every owner Answered's
    // formation still owns the refusal and its read throws (R13.1): never a silent null and no record.
    [Fact]
    public void OnlyTheCollectorsRunAnswersASitesAfterRunHeightRefusal()
    {
        var c = MirBuildTest.Compile(DeepSource("chain20"));
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var program = c.BuildMir();
        var set = new InstanceCollector(c.Types, c.Layout).Run(program, 1);
        var record = Assert.Single(program.Records(MirRecordClass.Collection));
        Assert.Equal((DiagnosticCode.TypeHeightLimit_Kd, true), (record.Code, c.SyntaxOf(record.Subject).ToString().StartsWith("f20<", StringComparison.Ordinal)));
        var f19 = set.Items.ToArray().Single(x => x.BodyOrdinal >= 0 && program.Body(x.BodyOrdinal).Key.Decl?.Name == "f19");
        var call = program.Body(f19.BodyOrdinal).Blocks.ToArray().Select(static x => x.Terminator).Single(static x => x is { Kind: MirTerminatorKind.Call, Callee.Subst: not null });
        Assert.Empty(TestDiagnostics.Of(c));
        var subject = program.Body(f19.BodyOrdinal).Source;
        var site = c.Types.OpenBodySite(subject);
        var sited = c.Types.Answered(call.Callee.Subst!, f19.Representative!);
        Assert.Equal(new[] { new SiteMark(null, subject, true) }, c.Types.CloseBodySite(site).ToArray());
        Assert.Equal(((Subst?)null, TyCtxt.Formation.HeightLimit), (sited.Subst, sited.Cause));
        Assert.Empty(TestDiagnostics.Of(c));
        var frame = c.Types.OpenAnswer();
        var answered = c.Types.Answered(call.Callee.Subst!, f19.Representative!);
        Assert.Equal(((Subst?)null, TyCtxt.Formation.HeightLimit), (answered.Subst, answered.Cause));
        var composed = c.Types.Compose(call.Callee.Subst!, f19.Representative!);
        Assert.Equal(((Subst?)null, TyCtxt.Formation.Incomplete), (composed.Subst, composed.Cause));
        Assert.Empty(TestDiagnostics.Of(c));
        Assert.True(c.Types.CloseAnswer(frame));
        Assert.Empty(TestDiagnostics.Of(c));
        Assert.Throws<InvalidOperationException>(() => c.Types.Answered(call.Callee.Subst!, f19.Representative!));
        Assert.Empty(TestDiagnostics.Of(c));
    }

    // PLAN G651 U2a, U2b (IMPL A.4, 21.3.2; R7-T1): an instance whose stored Type passes IMPL A.4's height, first formed after Binding's
    // run outside the collector's answer frame (main's MIR reads D<W^8000<i32>>, main's p40 lifted 40 times, its Field W^250<T> forming
    // 8,250), publishes the refusal as its HeightLimit under every owner, so Layout records TypeHeightLimit_Kd at each least use (count's
    // parameter, noneD's result, the call forming the instance), never Rejected's located InternalInvariant_Kd; its Field behind raw
    // (raw192: raw/W^192<T>, 8,193) the same; at exactly H (raw191: 8,192) the instance forms and the program is accepted. The MIR
    // readers' reads mark their sites (U2b), whose uses merge with Layout's in each declaration: no site-less record. The default's copy
    // (copy250, f-stored), built since PLAN G396 (3)'s B3, records the same at its least uses, the copy's `.None` at its operation in the
    // template (before B3 it was B3's Unsupported_Kd at the omitting call). In a Closure literal's body (clo250) the same records (beside
    // A4's own limit at the lifted locals, which only its row leaves out). The Front's f-stored and f-stored-direct (C-485 B1). In a
    // generic body never instantiated (open250, U2a's f-open) the builder's read of the refused instance is one record in that declaration,
    // one per declaration that reads it (opentwo250, the Middle's f-open-2d); behind a handle (obj250, U2a's f-obj) A4's payload walk forms
    // D past the height at `let o`, its record beside the handle key's own limit (ruling 25's rows). The Front's lint-g (openlint250: the
    // statement a discarded Case construction `Option.Some(noneD(p40))`, SPEC 17.5.3: a call argument, no warning) and lint-gc
    // (openlintc250: W and D derived Copy, SPEC 3.5.2, so the lint walk's Copy proof may read D's stored Field first): one record in g at
    // its least use, the construction (every read of D past the height is the builder's), never Rejected's InternalInvariant_Kd (R8 Rev 2).
    // Fail-before: dev gives InternalInvariant_Kd at each use.
    [Theory]
    [InlineData("stored250", "TypeHeightLimit_Kd@U|TypeHeightLimit_Kd@Option<D<T>>|TypeHeightLimit_Kd@noneD(p40)")]
    [InlineData("raw192", "TypeHeightLimit_Kd@U|TypeHeightLimit_Kd@Option<D<T>>|TypeHeightLimit_Kd@noneD(p40)")]
    [InlineData("raw191", "")]
    [InlineData("copy250", "TypeHeightLimit_Kd@U|TypeHeightLimit_Kd@Option<D<T>>.None")]
    [InlineData("clo250", "TypeHeightLimit_Kd@U|TypeHeightLimit_Kd@Option<D<T>>|TypeHeightLimit_Kd@noneD(p40)")]
    [InlineData("open250", "TypeHeightLimit_Kd@noneD(p40)")]
    [InlineData("opentwo250", "TypeHeightLimit_Kd@noneD(p40)|TypeHeightLimit_Kd@noneD(p40)")]
    [InlineData("obj250", "GenerationResourceLimit_Kd@let o = noneO(p40)|TypeHeightLimit_Kd@let o = noneO(p40)")]
    [InlineData("openlint250", "TypeHeightLimit_Kd@Option.Some(noneD(p40))")]
    [InlineData("openlintc250", "TypeHeightLimit_Kd@Option.Some(noneD(p40))")]
    public void AStoredTypeFirstFormedAfterTheRunIsItsInstancesHeightLimitInEveryFrame(string shape, string records)
    {
        var n = int.Parse(shape.AsSpan(shape.IndexOfAny("0123456789".ToCharArray())), CultureInfo.InvariantCulture);
        var name = shape[..shape.IndexOfAny("0123456789".ToCharArray())];
        var statement = name switch
        {
            "copy" => "taked(p40)",
            "stored" => "taked(p40, count(noneD(p40)))", // The copy's written twin.
            "clo" => "let c = func () -> i32 => count(noneD(p40))\n    _ = c()",
            "obj" => "let o = noneO(p40)",
            "openlint" or "openlintc" => "Option.Some(noneD(p40))",
            _ => "_ = count(noneD(p40))",
        };
        var source = Lifted(name == "raw" ? $"raw/{Nest("W", n, "T")}" : Nest("W", n, "T"), statement);
        if (name == "openlintc")
        {
            source = source.Replace("struct W<T>\n", "struct W<T>\n    Self is Copy when T is Copy\n", StringComparison.Ordinal)
                .Replace("struct D<T>\n", "struct D<T>\n    Self is Copy when T is Copy\n", StringComparison.Ordinal);
        }

        if (name.StartsWith("open", StringComparison.Ordinal))
        {
            // The lifts and the statement in a generic function never instantiated (twice for opentwo), main empty.
            var start = source.IndexOf("public func main() -> ()\n    let p0: raw/i32 = null\n", StringComparison.Ordinal);
            var lifts = source[(start + "public func main() -> ()\n    let p0: raw/i32 = null\n".Length)..];
            source = source[..start] + "func g<U>(p0: raw/U) -> ()\n" + lifts + (name == "opentwo" ? "func g2<U>(p0: raw/U) -> ()\n" + lifts : string.Empty) +
                "public func main() -> ()\n    return\n";
        }

        var c = MinimalEmissionTest.Check(name == "obj" ? source.Replace("public func main", "func noneO<T>(p: raw/T) -> Option<obj/D<T>> => .None\npublic func main", StringComparison.Ordinal) : source);
        var seen = TestDiagnostics.Of(c).Where(x => name != "clo" || x.Code != nameof(DiagnosticCode.OwnershipDepthLimit_Kd)); // A4's own, clo250's alone.
        Assert.Equal(records.Split('|', StringSplitOptions.RemoveEmptyEntries), seen.Select(static x => $"{x.Code}@{x.Text ?? "-"}"));

        // W^8000<i32> by 40 lifts of 200 levels, each within the height and within its frame.
        static string Lifted(string stored, string statement)
            => $"struct W<T>\n    public var v: T\nstruct D<T>\n    public var v: {stored}\nfunc lift<T>(p: raw/T) -> raw/{Nest("W", 200, "T")} => null\n" +
                "func count<U>(u: U) -> i32 => 0\nfunc noneD<T>(p: raw/T) -> Option<D<T>> => .None\n" +
                "func taked<T>(p: raw/T, k: i32 = count(Option<D<T>>.None)) => ()\npublic func main() -> ()\n    let p0: raw/i32 = null\n" +
                string.Concat(Enumerable.Range(1, 40).Select(static i => $"    let p{i} = lift(p{i - 1})\n")) + $"    {statement}\n    return\n";
    }

    // R7-T1 (IMPL 21.3.1, SPEC 6.1; the owner's RQ12): a finite Type past Binding's storage bound that no called signature carries is an
    // instance, whose growth alone R5-M170 bounds: a body local behind raw or ref over Box^n<i32> (61, the bound's twin, to 450) or over S1
    // of a 65-ring, a handle in a generic struct's Field, a by-value local over the ring through rc, a chain of distinct functions within
    // the height limit (f17's call forming 7,651, f18's 8,101) and its last function's local within it (8,153); pick<T>(value: T) over
    // Option^32<ref/i32> in a body holding no Loan (labelled V, c3\labels.tsv W1a; SPEC 8.13.3, 8.15.3: a closed generic call over a
    // finite Type), which A5 does not check (A3 6.1 D5: only a body holding a Loan), so A5's own limit is not met (its twin whose body holds
    // a Loan keeps A5's record, APickPastTheBoundInABodyHoldingALoanMeetsA5sOwnLimit); and the Front's twins (c3de\labels.tsv): a Closure
    // literal's result or parameter past the bound (closure61/65, B1, and clopar65, called), and within IMPL A.4's height after the chain a
    // Closure's result (clores50), a nested function's local (nest50), a generic struct's Field and enum's Case payload (wfield50, wcase50),
    // each also at f18 with Box^500 written (the Early shapes, the Front's t-*-under), and an instance past it named only as a Type
    // argument (warg150: no reader needs its storage). Before: from Box^62 on, the
    // storage-nesting gap (Unsupported_Kd) at the call. GenericStorageEmissionTest.DeepTypesExecute runs one program per form.
    [Theory]
    [InlineData("raw61")]
    [InlineData("raw62")]
    [InlineData("raw63")]
    [InlineData("raw65")]
    [InlineData("raw200")]
    [InlineData("raw450")]
    [InlineData("ref61")]
    [InlineData("ref64")]
    [InlineData("rawRing65")]
    [InlineData("refRing65")]
    [InlineData("field61")]
    [InlineData("field64")]
    [InlineData("valRing65")]
    [InlineData("chain18")]
    [InlineData("chain19")]
    [InlineData("local50")]
    [InlineData("pick32")]
    [InlineData("closure61")]
    [InlineData("closure65")]
    [InlineData("clopar65")]
    [InlineData("clores50")]
    [InlineData("cloresEarly500")]
    [InlineData("nest50")]
    [InlineData("nestEarly500")]
    [InlineData("wfield50")]
    [InlineData("wfieldEarly500")]
    [InlineData("wcase50")]
    [InlineData("wcaseEarly500")]
    [InlineData("warg150")]
    public void AFiniteTypePastBindingsBoundIsAnInstance(string shape)
    {
        var c = MinimalEmissionTest.Check(DeepSource(shape));
        Assert.DoesNotContain(TestDiagnostics.Of(c), static x => x.Severity == Kimi.Diagnostics.DiagnosticSeverity.Error);
    }

    // R7-T1 (B's ruling 15; labelled V, c3\labels.tsv W1b: SPEC 8.13.3, 8.15.3; IMPL 21.3.2): pick<T>(value: T) over Option^32<ref/i32>
    // in a body holding a Loan (pickThen32's: the literal of the statement after the call) meets A5's own limit: A5 checks a body only
    // where it holds a Loan (A3 6.1 D5), and its call-store check joins the call's retention limit at the call (DECISIONS R4-M51,
    // R4-M153), so its OwnershipDepthLimit_Kd at pick(v@move) is the program's one record (before R7-T1 the collector's Unsupported_Kd
    // beside it, m2); the twin whose body holds no Loan has none (AFiniteTypePastBindingsBoundIsAnInstance's pick32; the Middle's RP17).
    [Fact]
    public void APickPastTheBoundInABodyHoldingALoanMeetsA5sOwnLimit()
    {
        var c = MinimalEmissionTest.Check(DeepSource("pickThen32"));
        var record = Assert.Single(TestDiagnostics.Of(c), static x => x.Severity == Kimi.Diagnostics.DiagnosticSeverity.Error);
        Assert.Equal((nameof(DiagnosticCode.OwnershipDepthLimit_Kd), "pick(v@move)"), (record.Code, record.Text));
    }

    // R7-T1 (the Front's twins, c3de\labels.tsv; IMPL A.4, 21.3.2; SPEC 23.1.2): where a twin's body holds a Loan past Binding's bound, A5's
    // own OwnershipDepthLimit_Kd stays (on dev too), and a Type past IMPL A.4's height is one TypeHeightLimit_Kd at its forming site beside
    // it, never InternalInvariant_Kd: a called Closure's parameter (clo150, t2-clo-over: the argument `.None` forms 8,252; cloEarly500,
    // t-clo-under: f18's Box^500 written, within the height, A5's record alone) and a generic struct's method holding a Closure (cap92,
    // t2-cap-over: the local h's H<Box^8192<i32>> forms 8,193; cap91, t2-cap-under: the receiver h's ref/H<Box^8191<i32>> forms 8,193).
    // Each record as its code and its text up to the first '<'.
    [Theory]
    [InlineData("clo150", "OwnershipDepthLimit_Kd g(.None)|TypeHeightLimit_Kd .None")]
    [InlineData("cloEarly500", "OwnershipDepthLimit_Kd g(.None)")]
    [InlineData("cap92", "TypeHeightLimit_Kd let h = H|OwnershipDepthLimit_Kd H|OwnershipDepthLimit_Kd h.run()")]
    [InlineData("cap91", "OwnershipDepthLimit_Kd H|TypeHeightLimit_Kd h|OwnershipDepthLimit_Kd h.run()")]
    public void ATwinMeetingA5sOwnLimitKeepsItsRecord(string shape, string records)
        => Assert.Equal(records, ErrorsUpToTheType(shape));

    // R7-T1 c4 (IMPL A.4, 21.3.2; SPEC 8.6.1, 8.8.2, 8.9.1; c4\labels.tsv, c4-fix\labels.tsv; the Front's design review C1a, C2 and its
    // implementation review C1, C2; B's review C1): a requirement call's witness resolution is the call's formation. After f19's chain (T = Box^8100<i32>), U.get()
    // through `U is C<i32>` at S<Box^90<T>>, whose S declares `Self is C<Box<Box<T>>>` beside `Self is C<i32>`, forms that other
    // conformance's formal past the height (8,193): the selection judges every member (SPEC 8.6.1, 8.9.1's selection has no clause order;
    // R7-C3 b's SelectConformance), so both clause orders record one TypeHeightLimit_Kd at the call (names90, namesSwap90; F's C3b ruling
    // (A), C-481) and at Box^80, within the height, both accept (names80, namesSwap80); w == w over W<Box^90<T>>, Equatable when T is
    // Eqv<Box^8<T>>, forms that conditional conformance's premise past the height (8,198) with its operands within (8,192): one
    // TypeHeightLimit_Kd at the call (premise90), none at Box^80 (premise80); the same comparison in a second declaration h2 (PLAN G651 U2b
    // R8 Rev 2's Witness twin: the resolution the builder's Witnessed and the collector read) is that declaration's own record, one per
    // forming site and declaration (premiseTwo90; DECISIONS R5-M171, SPEC 23.1.2) (c4's fail-before of names90, namesSwap90, premise90 and
    // premise80: Dispatch's storage gate, Unsupported_Kd at the call; without the resolution's formation, names' record is
    // the frame's site-less InternalInvariant_Kd). Through a requirement Item (namesItem: `let f = U.get`) the record at `f` is the Item's own Type
    // formation's (In, through TyCtxt.Answered, before Callee's Witness), on dev too: a control, no fail-before of Callee's reading. A
    // standard property witness over Ph<Box^90<T>> agrees with no refusal and meets R5-M170's type-driven key limit at the call (prop90;
    // fail-before: the gate's Unsupported_Kd); one level deeper the receiver refuses at the receiver `x` before any witness (prop91, as
    // before).
    [Theory]
    [InlineData("names80", "")]
    [InlineData("names90", "TypeHeightLimit_Kd U.get()")]
    [InlineData("namesItem90", "TypeHeightLimit_Kd f")]
    [InlineData("namesSwap80", "")]
    [InlineData("namesSwap90", "TypeHeightLimit_Kd U.get()")]
    [InlineData("premise90", "TypeHeightLimit_Kd w == w")]
    [InlineData("premise80", "")]
    [InlineData("premiseTwo90", "TypeHeightLimit_Kd w == w|TypeHeightLimit_Kd w == w")]
    [InlineData("prop90", "GenerationResourceLimit_Kd x.n")]
    [InlineData("prop91", "TypeHeightLimit_Kd x")]
    public void AWitnessResolutionIsTheCallsFormation(string shape, string records)
        => Assert.Equal(records, ErrorsUpToTheType(shape));

    // SPEC 8.6.1, 8.2.3, IMPL 21.1 (DECISIONS BU-50, PLAN G271): an instance whose stored part is an associated projection is collected and
    // laid out with the Type its subject's conformance binds (W<Src>'s `e: S.Element` as i32), and a body reads the part as that Type, the
    // one producer's: a Field read (`w.e`) and a Case payload read (`.A(let n)`) give an i32 local, and so does a subject inheriting its
    // base's binding (`DerI : BaseI`, the valid twin of the inherited rejection). Before, the uncompleted projection
    // reached Layout through AdtDef's view or a read's local (the collection threw "Layout has no row for the Type Element", sel's
    // `check` CheckFaulted_Kd), and a payload read's `n + 1` was TypeMismatch_Kd.
    [Theory]
    [InlineData("    let w = W<Src>.init(e: 1)\n    let p = (w@move, 2)\n")]
    [InlineData("    let w = W<Src>.init(e: 1)\n    let v = w.e\n")]
    [InlineData("    let e: EM<Src> = .A(1)\n    let y = match e@move\n        .A(let n) => n + 1\n        .B => 0\n")]
    [InlineData("    let w = W<DerI>.init(e: 1)\n    let v = w.e\n")]
    public void AProjectionPartIsLaidOutAndReadCompleted(string body)
    {
        var (program, set) = Collect("contract HasElem\n    associate Element\nstruct Src\n    Self is HasElem\n    associate Element is i32\nstruct W<S>\n" +
            "    S is HasElem\n    public var e: S.Element\n    public init(e: S.Element) => self.e = e@move\nenum EM<S>\n    S is HasElem\n" +
            "    A(S.Element)\n    B\nopen struct BaseI\n    Self is HasElem\n    associate Element is i32\nstruct DerI : BaseI\n    var m: i32\n" +
            "public func main() -> ()\n" + body + "    return\n");
        Assert.Empty(program.Records(MirRecordClass.Collection));
        Assert.NotEqual(0, set.Items.Length);
    }

    // SPEC 8.3.3, 6.4.3: a checked program's instance asks no relation of Origins, over a body's region or a virtual's own Origin alike: the
    // slot of a virtual exists unless its premise is Refuted (the last row: i32 is no reference, so the slot has no body), whatever T's
    // Origin, also for a root's own struct (fail-before: InternalInvariant_Kd at the creation, but for `T is Copy`).
    [Theory]
    [InlineData("T is Copy", "ref/i32 during c", "Fn put [Sv<ref/i32>]")]
    [InlineData("T is Owned", "ref/i32 during c", "Fn put [Sv<ref/i32>]")]
    [InlineData("T is ref/i32 during a", "ref/i32 during c", "Fn put [Sv<ref/i32>]")]
    [InlineData("T is (ref/i32 during a, i32)", "(ref/i32 during c, i32)", "Fn put [Sv<(ref/i32, i32)>]")]
    [InlineData("T is HasItem\n        T.(HasItem).Item is ref/i32 during a", "(Hs during c)", "Fn put [Sv<Hs>]")]
    [InlineData("T is i32", "ref/i32 during c", "")]
    [InlineData("T is ref/i32 during a", "i32", "")]
    public void AnInstancesSlotIsItsPremisesWhateverItsOrigins(string premise, string argument, string slots)
    {
        var (program, set) = Collect("contract HasItem\n    associate Item\nstruct Hs {k}\n    Self is HasItem\n    associate HasItem.Item is ref/i32 during k\n" +
            "    public init() => ()\nopen struct Sv<T>\n    public init() => ()\n    public virtual func put(self: objref/Self, w: ref/i32 during a) -> i32\n" +
            $"        {premise}\n        return 3\nfunc make(x: ref/i32 during c)\n    let m = Sv<{argument}>.init()@obj\npublic func main()\n    let y: i32 = 5\n    make(y@ref)\n");
        Assert.Empty(program.Records(MirRecordClass.Collection));
        var table = set.Items.ToArray().Single(static x => x.Key.Kind == MonoKind.VTable);
        Assert.Equal(slots.Length == 0 ? [] : [slots], Targets(program, set, Label(program, table)));
    }

    // SPEC 8.3.3, 8.6.1, 8.8.2, 8.2.3: the same for what selects a conformance: its condition over a variable's region (owned), a
    // reference's Type argument that names the conforming Type's Origin, in a Field's Closure (field), and a projection's binding under the
    // Type's `origin` clause (layout) (fail-before: InternalInvariant_Kd at the call, at the projection's uses). The collector meets no
    // invalid twin: Binding refuses a relation that the use does not prove (UnprovenConstraint_Kd, UnprovenOriginRelation_Kd).
    [Theory]
    [InlineData(
        "contract Shh\n    func mk(self: ref/Self) -> i32\nstruct Bc<T>\n    public init(v: T) => ()\n    Self is Shh when T is Owned\n" +
        "        public func mk(self: ref/Self) -> i32 => 8\nfunc via<X>(x: X) -> i32\n    X is Shh\n    return x.mk()\n" +
        "func owned(p: ref/i32 during static) -> i32\n    var t = p\n    return via(Bc.init(t))\npublic func main() => ()\n",
        "Fn via [Bc<ref/i32>]",
        "Fn mk [Bc<ref/i32>]")]
    [InlineData(
        "contract Put<E>\n    func put(self: ref/Self, v: E) -> i32\nstruct W {k}\n    Self is Put<ref/i32 during k>\n    public init(p: ref/i32 during k) => ()\n" +
        "    public func put(self: ref/Self, v: ref/i32 during k) -> i32 => v@follow\nstruct Hk<X, E>\n    X is Put<E>\n    public init() => ()\n" +
        "    public let call = func [] (x: ref/X, v: E) -> i32 => x.put(v@move)\nfunc field(w: ref/i32 during c) -> i32\n    let k = W.init(w)\n" +
        "    let h = Hk<W during c, ref/i32 during c>.init()\n    return (h.call)(k@ref, w)\npublic func main() => ()\n",
        "Closure call [Hk<W, ref/i32>]",
        "Fn put")]
    [InlineData(
        "contract HasItem\n    associate Item\nstruct Ky {c, d}\n    origin c outlives d\n    Self is HasItem\n    associate HasItem.Item is ref/(ref/i32 during c) during d\n" +
        "    public init() => ()\nfunc eat<Q>(x: Q) => ()\nfunc use<E>(e: ref/E, x: E.(HasItem).Item)\n    E is HasItem\n    eat(x@move)\n" +
        "func layout(e: ref/Ky {u}, s: ref/(ref/i32 during t) during w)\n    origin u.c == t\n    origin u.d == w\n    use(e, s)\npublic func main() => ()\n",
        "Fn use [Ky]",
        "Fn eat [ref/ref/i32]")]
    [InlineData(
        "contract Shw\n    func sh(self: ref/Self) -> i32\nstruct Bc<T>\n    public init() => ()\n    Self is Shw when T is Owned\n        public func sh(self: ref/Self) -> i32 => 8\n" +
        "group Gq\n    public func via<X>(x: X) -> i32\n        X is Shw\n        return x.sh()\nopen struct Sv<F>\n    public init() => ()\n    public virtual func put(self: objref/Self, f: ref/F) -> i32\n" +
        "        F is Owned\n        return Gq.via(Bc<F>.init())\nfunc nw<F>(f: ref/F) -> obj/Sv<F> => Sv<F>.init()@obj\nfunc k(p: ref/i32 during a)\n" +
        "    let c = func [] (x: Option<ref/i32 during a>) -> i32 => 2\n    let m = nw(c@ref)\npublic func main()\n    var y: i32 = 5\n    k(y@ref)\n",
        "Fn put [Sv<closure (Option<ref/i32>) -> i32>]",
        "Fn via [Gq, Bc<closure (Option<ref/i32>) -> i32>]")]
    [InlineData(
        "struct Cnt\n    Self is Iterator\n    var n: i32\n    public init() => self.n = 0\n    public func next(self: uniq/Self) -> Option<i32> => .None\n" +
        "struct Map<I, F, R>\n    Self is Iterator when I is Iterator, F is Callable<(I.(Iterator).Item) -> R>\n        associate Iterator.Item is R\n" +
        "        public func next(self: uniq/Self) -> Option<R>\n            match self.it.next()\n                .Some(let e) => return .Some((self.f)(e@move))\n" +
        "                .None => return .None\n    var it: I\n    let f: F\n    let r: Option<R>\n    public init(it: I, f: F, r: Option<R>)\n        self.it = it@move\n" +
        "        self.f = f@move\n        self.r = r@move\nfunc count<I>(it: uniq/I)\n    I is Iterator\n    let e = it.next()\nfunc k(p: ref/i32 during a)\n" +
        "    let n: Option<ref/i32 during a> = .None\n    var m = Map.init(Cnt.init(), func [p] (x: i32) -> ref/i32 during a => p, n@move)\n    count(m@uniq)\n" +
        "public func main()\n    let y: i32 = 5\n    k(y@ref)\n",
        "Fn count [Map<Cnt, closure (i32) -> ref/i32, ref/i32>]",
        "Fn next [Map<Cnt, closure (i32) -> ref/i32, ref/i32>]")]
    public void AnInstancesConformanceIsTheUsesWhateverItsOrigins(string source, string item, string target)
    {
        var (program, set) = Collect(source);
        Assert.Empty(program.Records(MirRecordClass.Collection));
        Assert.Contains(target, Targets(program, set, item));
    }

    // SPEC 8.3.3, 8.8.2, 8.10: a condition that the use proved selects the conformance in its instance, which proves nothing again: where the
    // Closure's signature names an Origin of the function around it, which no argument of its Type holds (DECISIONS R4-M159), in the
    // result, written or inferred, at any depth, as an input, under a Constraint of the Type, in a generic function, a nested Closure and a `uniq`
    // call; through a property; nested in another conformance's condition; and for a conformance that a derived Type inherits.
    [Theory]
    [InlineData("<(i32) -> R>", "ref/i32 during a", "let c = func [p] (x: i32) -> ref/i32 during a => p")]
    [InlineData("<(i32) -> R>", "ref/i32 during a", "let c = func [p] (x: i32) => p")]
    [InlineData("<(i32) -> R>", "Option<ref/i32 during a>", "let c = func [p] (x: i32) -> Option<ref/i32 during a> => .Some(p)")]
    [InlineData("<(i32) -> R>", "(ref/i32 during a, i32)", "let c = func [p] (x: i32) -> (ref/i32 during a, i32) => (p, x)")]
    [InlineData("<(R) -> R>", "ref/i32 during a", "let c = func [] (x: ref/i32 during a) -> ref/i32 during a => x")]
    [InlineData("<uniq, (i32) -> R>", "ref/i32 during a", "var q: i32 = 0\n    let c = func [p, var q] (x: i32) -> ref/i32 during a\n        q += 1\n        return p")]
    public void AConditionThatTheUseProvedSelectsInItsInstance(string required, string result, string closure)
    {
        var run = "        public func run(self: ref/Self) -> i32 => 6\n";
        var when = $"    Self is Run when F is Callable{required}\n";
        (string Source, string Runs)[] forms =
        [
            (Source(when + run), "Fn run"),
            (Source($"    F is Callable{required}\n    Self is Run\n" + run[4..]), "Fn run"),
            (Source(when + "        public computed count: i32\n            get() -> i32 => 6\n", contract: "property count: i32 has get", call: "x.count"), "Getter count.Get"),
            (Source(when.Replace("Run", "Mark", StringComparison.Ordinal), "Ou.init({0})", "contract Mark\nstruct Ou<X>\n    public let x: X\n    public init(x: X) => self.x = x@move\n    Self is Run when X is Mark\n" + run), "Fn run"),
            (Source(when + run, "Dv.init(c@move, n@move)", "struct Dv<F, R> : Fx<F, R>\n    public init(f: F, k: Option<R>): base(f@move, k@move) => ()\n"), "Fn run"),
        ];
        foreach (var (source, runs) in forms)
        {
            foreach (var kept in new[] { source, source.Replace("func k(p: ref/i32", "func k<T>(p: ref/T", StringComparison.Ordinal).Replace("ref/i32 during a", "ref/T during a", StringComparison.Ordinal) })
            {
                var (program, set) = Collect(kept);
                Assert.Empty(program.Records(MirRecordClass.Collection));
                Assert.Contains(set.Items.ToArray().Select(x => Label(program, x)), x => x.StartsWith(runs, StringComparison.Ordinal));
            }
        }

        string Source(string members, string made = "{0}", string more = "", string contract = "func run(self: ref/Self) -> i32", string call = "x.run()")
            => $"contract Run\n    {contract}\nopen struct Fx<F, R>\n    public var f: F\n    public let k: Option<R>\n    public init(f: F, k: Option<R>)\n" +
                $"        self.f = f@move\n        self.k = k@move\n{members}{more}func go<X>(x: ref/X) -> i32\n    X is Run\n    return {call}\n" +
                $"func k(p: ref/i32 during a) -> i32\n    {closure}\n    let n: Option<{result}> = .None\n" +
                $"    let m = {string.Format(null, made, "Fx.init(c@move, n@move)")}\n    return go(m@ref)\npublic func main()\n    let y: i32 = 5\n    let r = k(y@ref)\n";
    }

    // SPEC 8.10, 8.3.3, 6.4.3: two instances that differ by a Function Type's quantifier alone have one key, and the first formed, of either,
    // represents both: the slot exists and its body's conformance is selected, since the premise that the first does not prove is never
    // Refuted by what the key does not keep (fail-before: InternalInvariant_Kd in the slot's body, in both orders). A specialization is
    // selected by the key (8.13.3), for both alike.
    [Theory]
    [InlineData("(ref/i32 during static) -> i32", "(ref/i32) -> i32")]
    [InlineData("(ref/i32) -> i32", "(ref/i32 during static) -> i32")]
    public void AnInstanceOfAQuantifierAloneIsItsKeys(string first, string second)
    {
        var (program, set) = Collect("contract Shw\n    func sh(self: ref/Self) -> i32\nstruct Bc<T>\n    public init() => ()\n" +
            "    Self is Shw when T is Callable<(ref/i32) -> i32>\n        public func sh(self: ref/Self) -> i32 => 8\ngroup Gq\n    public func via<X>(x: X) -> i32\n        X is Shw\n        return x.sh()\n" +
            "open struct Sv<F>\n    public init() => ()\n    public virtual func put(self: objref/Self) -> i32\n        F is Callable<(ref/i32) -> i32>\n" +
            "        return Gq.via(Bc<F>.init())\nfunc dd<T>() -> i32 => 1\nspecialize func dd<(ref/i32) -> i32>() -> i32 => 2\nfunc gg<T>() -> i32 => dd<T>()\n" +
            $"public func main()\n    let m = Sv<{first}>.init()@obj\n    let n = Sv<{second}>.init()@obj\n    let r = gg<{first}>() + gg<{second}>()\n");
        Assert.Empty(program.Records(MirRecordClass.Collection));
        Assert.Contains("Fn sh [Bc<(ref/i32) -> i32>]", Targets(program, set, "Fn via [Gq, Bc<(ref/i32) -> i32>]"));
        Assert.Equal(["Fn dd"], Targets(program, set, "Fn gg [(ref/i32) -> i32]"));
    }

    // SPEC 23.1.2, 23.1.1 (DECISIONS BU-38): a part Binding rejected is a dependent, never a limit. A program whose instance, composed
    // substitution or bodyless callee's parameter rests on storage Binding rejected keeps exactly its Binding record and gains no generation
    // record (before: the storage-nesting gap at the requesting call, C8d's LegacyRow item InternalInvariant_Kd), and so does a requirement
    // call over a Self nested past the bound, beside a failed part (staticLimit) or alone (toStringLimit), since Dispatch reads no storage
    // (R7-T1 c4; before: the gap at the call, "the limit wins"). A Field whose projection finally names no
    // Type is such a part, whatever its subject and reason (DECISIONS BU-50): its specification rejected by SPEC 8.3.3 (noType), also
    // through an inherited conformance one or two levels down or under a generic base (inherited*), two inherited sources or two
    // conformance paths disagreeing (sourcesDisagree, pathsDisagree; refinedDisagree, a direct and a refinement path binding u8 and i32
    // for the receiver, unlike TyCtxtTest.ProvenPathsBindTheirCommonType's), a subject whose base clause gives it no conformance
    // (noConformance*), a closed subject that is no struct or enum (closed*: a primitive, a Tuple, an array, a completed `Src.Item`,
    // `bool` without Addable, a Case payload) or whose conformance's condition is refuted (closedRefuted); before, Layout's "no row for the
    // Type Item" ("Output"). A builtin output names its Type (closedOutputValid). The valid twins whose projection stays pending in a
    // generic declaration's storage are MirBorrowsTest.APendingProjectionIsCompletedByTheInstanceAUseForms, at the MIR problem layer that
    // observed them. G1141-in B1 (DECISIONS Q13 class 4): a struct's InvalidTypeFormation_Kd over its failed base clause names it and is derived.
    [Theory]
    [MemberData(nameof(RejectedCases))]
    public void APartBindingRejectedIsNoGenerationRecord(string name, string source, string issues, string records)
    {
        var c = MirBuildTest.Compile(source + "public func main() -> () => ()\n");
        Assert.Equal(issues, string.Join(' ', c.Binding.Issues.Select(static x => x.Code)));
        var program = c.BuildMir();
        Assert.True(program.Findings.Count == 0, name); // A body with a finding is no item (DECISIONS R5-M183).
        var set = new InstanceCollector(c.Types, c.Layout).Run(program, 1);
        Assert.Equal(records, string.Join(" | ", program.Records(MirRecordClass.Collection).Select(x => $"{x.Code} {c.SyntaxOf(x.Subject)}")));
    }

    // SPEC 6.1.3, 8.13.3, DECISIONS R5-M40 (the F3 reproducers, X40), R7-M153: an instance of a nested function holds its enclosing
    // instance, its chain's columns after its own (TyCtxt.Chain), so each instance of the enclosing function has its own item: a call one
    // level into a generic function, two levels in (also through an Item formed in a function declaring no slot), from a block, in a
    // generic struct's method or accessor (SPEC 11.3: an accessor's body is its executing function's; before PLAN G157 (49),
    // InternalInvariant_Kd at the getter's and the setter's call) or in a specialization inside a generic struct (before R7-M153: the
    // EnclosingInstance gap at the call), or an Item formed there (R7-P7c: the specialization is a zero-column holder level), and a group
    // member in a generic struct. Every admitted representative closes its body; a closed enclosing function or accessor has no instance
    // to carry.
    [Theory]
    [MemberData(nameof(NestedCases))]
    public void NestedFunctionsNeedTheirEnclosingInstance(string declarations, string nested, int items, string? refused)
    {
        var c = MirBuildTest.Compile(declarations + "require outer(3) == outer(3) and outer(true) == outer(true) else => $abort(\"nested\")\n");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var program = c.BuildMir();
        var set = new InstanceCollector(c.Types, c.Layout).Run(program, 1);
        Assert.Equal(items, set.Items.ToArray().Count(x => Label(program, x).StartsWith("Fn " + nested + " [", StringComparison.Ordinal)));
        Assert.Equal(refused is null ? [] : [(DiagnosticCode.Unsupported_Kd, refused)], program.Records(MirRecordClass.Collection).Select(x => (x.Code, c.SyntaxOf(x.Subject).ToString())));
        Assert.All(set.Items.ToArray(), x => Assert.True(Closed(c, program, x), Label(program, x)));
    }

    // SPEC 4.4.1, 6.1.3, 9 (PLAN G149-w, DECISIONS R7-M153): an instance of a function nested in a length-generic function holds the
    // enclosing instance's length among its chain's columns (TyCtxt.Chain), so each instance of outer has its own item, whether its
    // parameter, its result, a local, its body's read of the slot's value (R8-W2 c2a's v9, SPEC 4.4.1) or nothing names the slot, and for
    // a nested function generic in a length of its own (before R7-M153: the EnclosingInstance gap at the call, a declaring Type holding no
    // length argument; earlier, one item for both instances of outer, its lengths open, so the parameter form printed 0 0 and the value
    // read was InternalInvariant_Kd in code generation).
    [Theory]
    [InlineData("    func inner(v: [N of i32]) -> isize => v.length\n    return inner(values)\n")]
    [InlineData("    func inner(v: [N of i32]) -> [N of i32] => v\n    return inner(values).length\n")]
    [InlineData("    func inner() -> isize\n        let a: [N of u8] = [N of 0]\n        return a.length\n    return inner()\n")]
    [InlineData("    func inner() -> isize => N\n    return inner()\n")]
    [InlineData("    func inner() -> isize => 1\n    return inner()\n")]
    [InlineData("    func inner<length M>(v: [M of i32]) -> isize => v.length\n    return inner(values)\n")]
    public void FunctionsNestedInALengthGenericFunctionHoldTheEnclosingLength(string nested)
    {
        var c = MirBuildTest.Compile("func outer<length N>(values: [N of i32]) -> isize\n" + nested +
            "require outer([1, 2, 3]) == 3 and outer([1, 2]) == 2 else => $abort(\"w5\")\n");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var program = c.BuildMir();
        var set = new InstanceCollector(c.Types, c.Layout).Run(program, 1);
        Assert.Equal(2, set.Items.ToArray().Count(x => Label(program, x).StartsWith("Fn outer [", StringComparison.Ordinal)));
        Assert.Equal(2, set.Items.ToArray().Count(x => Label(program, x).StartsWith("Fn inner [", StringComparison.Ordinal)));
        Assert.Empty(program.Records(MirRecordClass.Collection));
    }

    // K 4.5 rows 5, 11 and 12, DECISIONS R5-M43: a Closure of an instance is an instance of its body under the instance's substitution,
    // where its environment is made (also when it is never called) and where it is called, one per enclosing instance and a Closure in a
    // Closure among them; a function item constant and an Item called through a Callable parameter are their function's instances.
    [Fact]
    public void ClosuresAndItemsOfInstancesAreTheirBodies()
    {
        var c = MirBuildTest.Compile(
            ItemSource + "require apply(3) == 3 and apply(true) and make(1) == 1 and p(4) == 4 and run(one<bool>) == 1 else => $abort(\"k5\")\n");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var program = c.BuildMir();
        var set = new InstanceCollector(c.Types, c.Layout).Run(program, 1);
        Assert.Empty(program.Records(MirRecordClass.Collection));
        Assert.Equal(
            [
                "Closure apply [bool]", "Closure apply [bool]", "Closure apply [i32]", "Closure apply [i32]", "Closure make [i32]", "Fn apply [bool]",
                "Fn apply [i32]", "Fn make [i32]", "Fn one [bool]", "Fn pick [i32]", "Fn run [function item one<bool>]",
            ],
            set.Items[set.RootCount..].ToArray().Select(x => Label(program, x)).Order(StringComparer.Ordinal));
        Assert.Equal(
            ["Fn pick [i32]", "Fn apply [i32]", "Fn apply [bool]", "Fn make [i32]", "Fn pick [i32]", "Fn one [bool]", "Fn run [function item one<bool>]"],
            Targets(program, set, "Fn top"));
        Assert.Equal(["Fn one [bool]"], Targets(program, set, "Fn run [function item one<bool>]"));
        Assert.All(set.Items.ToArray(), x => Assert.True(Closed(c, program, x), Label(program, x)));
    }

    // DECISIONS R5-M36, R5-M43, S2-S4 X10: two closures of equal result Type in one generic function are two items per enclosing
    // instance, each the instance of its own body.
    [Fact]
    public void TwoClosuresOfOneInstanceAreItsTwoItems()
    {
        var c = MirBuildTest.Compile(GenericClosureIdentityTest.TwoClosures);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var program = c.BuildMir();
        var set = new InstanceCollector(c.Types, c.Layout).Run(program, 1);
        Assert.Empty(program.Records(MirRecordClass.Collection));
        var closures = set.Items.ToArray().Where(x => Label(program, x).StartsWith("Closure ", StringComparison.Ordinal)).ToArray();
        Assert.Equal(
            ["Closure pair [bool]", "Closure pair [bool]", "Closure pair [i32]", "Closure pair [i32]"],
            closures.Select(x => Label(program, x)).Order(StringComparer.Ordinal));
        Assert.Equal(4, closures.Select(x => (Label(program, x), x.BodyOrdinal)).Distinct().Count());
        Assert.Equal(2, closures.Select(static x => x.BodyOrdinal).Distinct().Count());
    }

    // SPEC 11.3, 6.1.3 (PLAN G157 (49)): a Closure in a generic struct's accessor is an instance of its body under the accessor's instance,
    // as one in a function is: one per instance of the getter and of the setter, with no record (before: InternalInvariant_Kd where it is
    // made and where it is called, since no context carried the accessor's instance).
    [Fact]
    public void ClosuresOfAccessorInstancesAreTheirBodies()
    {
        var c = MirBuildTest.Compile(AccessorClosures + "require outer(3) == 3 and outer(true) else => $abort(\"accessor\")\n");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var program = c.BuildMir();
        var set = new InstanceCollector(c.Types, c.Layout).Run(program, 1);
        Assert.Empty(program.Records(MirRecordClass.Collection));
        var closures = set.Items.ToArray().Select(x => Label(program, x)).Where(static x => x.StartsWith("Closure ", StringComparison.Ordinal));
        Assert.Equal(
            ["Closure got.Get [Box<bool>]", "Closure got.Get [Box<i32>]", "Closure got.Set [Box<bool>]", "Closure got.Set [Box<i32>]"],
            closures.Order(StringComparer.Ordinal));
        Assert.All(set.Items.ToArray(), x => Assert.True(Closed(c, program, x), Label(program, x)));
    }

    // SPEC 3.2.1, 6.1.3, 15.2.3, 7.7.4 (the owner's O-249 Q4 (a); PLAN G856): a Closure erased in `adder<T>` holds T in its instantiation,
    // so `T is Copy` alone leaves the erasure invalid (AnErasureIsItsAdapterItem's program until G856, accepted then).
    [Fact]
    public void AnErasureInAGenericFunctionNeedsItsParameterOwned()
        => Assert.Equal(
            "UnprovenConstraint_Kd f",
            CheckRecords("func adder<T>(x: T) -> T\n    T is Copy\n    let f = func [] (y: T) -> T => y\n    let e: (T) -> T = f\n    return e(x)\nrequire adder(1) == 1 else => $abort(\"erasure\")\n"));

    // K 4.5 row 13: an erasure of a Closure or function item to its Function Type is its ClosureErasure or ItemAdapter item, keyed by the
    // erased Type and the erased Function Type (DECISIONS R5-M108) and represented by the first Type that requests it, whose target is the
    // body the Closure or Item runs; a call of the Function Type value has no target.
    [Fact]
    public void AnErasureIsItsAdapterItem()
    {
        var c = MirBuildTest.Compile("func adder<T>(x: T) -> T\n    T is Copy and Owned\n    let f = func [] (y: T) -> T => y\n    let e: (T) -> T = f\n" +
            "    return e(x)\n" +
            "func pick<T>(value: T) -> T => value@move\nlet h: (i32) -> i32 = pick<i32>\nrequire adder(1) == 1 and h(2) == 2 else => $abort(\"erasure\")\n");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var program = c.BuildMir();
        var set = new InstanceCollector(c.Types, c.Layout).Run(program, 1);
        Assert.Empty(program.Records(MirRecordClass.Collection));
        var adapters = Enumerable.Range(0, set.Items.Length).Where(x => set.Items[x].Key.Kind is MonoKind.ClosureErasure or MonoKind.ItemAdapter).ToArray();
        Assert.Equal([MonoKind.ClosureErasure, MonoKind.ItemAdapter], adapters.Select(x => set.Items[x].Key.Kind).Order());
        Assert.All(adapters, x => Assert.Same(c.Types.Erase(set.Items[x].RepresentativeType!), set.Items[x].Key.Type));
        Assert.All(adapters, x => Assert.Equal("(i32) -> i32", TyCtxt.Name(set.Items[x].Key.Function!)));
        Assert.Equal(
            ["Closure adder [i32]", "Fn pick [i32]"],
            adapters.SelectMany(x => set.Targets(x).ToArray()).Select(x => Label(program, set.Items[x.Item])).Order(StringComparer.Ordinal));
        var adder = set.Targets(Item(program, set, "Fn adder [i32]")).ToArray();
        Assert.DoesNotContain(adder, x => Label(program, set.Items[x.Item]).StartsWith("Fn pick", StringComparison.Ordinal));
    }

    // SPEC 10.7 (DECISIONS R5-M108): a Never-result source fits Function Types of other results, so it has one adapter item per erased
    // target Function Type, each running the source's body: two items for three erasures into two Types.
    [Fact]
    public void ANeverSourceHasAnAdapterPerTargetFunctionType()
    {
        var (program, set) = Collect("func fail() -> Never => $abort(\"x\")\nfunc i() -> () -> i32 => fail\nfunc s() -> () -> string => fail\n" +
            "func j() -> () -> i32 => fail\nlet x = 1\n");
        Assert.Empty(program.Records(MirRecordClass.Collection));
        var adapters = set.Items.ToArray().Where(static x => x.Key.Kind == MonoKind.ItemAdapter).ToArray();
        Assert.Equal(["() -> i32", "() -> string"], adapters.Select(static x => TyCtxt.Name(x.Key.Function!)).Order(StringComparer.Ordinal));
        Assert.Single(adapters.Select(static x => x.Key.Type).Distinct());
        Assert.All(adapters, x => Assert.Equal(["Fn fail"], set.Targets(Array.IndexOf(set.Items.ToArray(), x)).ToArray()
            .Select(y => Label(program, set.Items[y.Item]))));
    }

    // K 4.5 rows 4 and 12 (X5): the Item of a virtual slot, whose calls dispatch, is no target where it is made: its receiver's VTable holds
    // the entries, and a program that makes no object has neither.
    [Fact]
    public void AVirtualSlotsItemHasNoTarget()
    {
        var (program, set) = Collect("open struct Base\n    public virtual func value(self: objref/Self) -> i32 => 1\nlet v = Base.value\n");
        Assert.Empty(program.Records(MirRecordClass.Collection));
        Assert.Empty(Targets(program, set, "Fn top"));
        Assert.DoesNotContain(set.Items.ToArray(), static x => x.Key.Kind is MonoKind.ObjectDescriptor or MonoKind.VTable);
    }

    // K 4.5 row 8, K 4.3, DECISIONS R5-M62, R5-M74 (VirtualGenericDispatchTest's closed tables): a creation is its payload's descriptor, one
    // per erased payload whatever the handle, whose targets are the payload's glue and its VTable; the VTable's are each slot's
    // implementation in the first layer that owns it, in slot order, and a Virtual call has no target; the bodies a table reaches call
    // their bases directly.
    [Fact]
    public void ACreationIsItsPayloadsDescriptorAndItsTableTheSlotsBodies()
    {
        var (program, set) = Collect(VirtualGenericDispatchTest.Hierarchy + "let a = Leaf<i32>.init()@obj\nlet b = Leaf<string>.init()@rc\n" +
            "let c = Leaf<i32>.init()@arc\nrequire a.read() == 31 and b.nested() == 132 and a.direct() == 11 else => $abort(\"dispatch\")\n");
        Assert.Empty(program.Records(MirRecordClass.Collection));
        Assert.Equal(1, set.Items.ToArray().Count(x => Label(program, x) == "ObjectDescriptor Leaf<i32>"));
        Assert.Equal(2, Targets(program, set, "Fn top").Count(static x => x == "ObjectDescriptor Leaf<i32>"));
        Assert.Equal(["VTable Leaf<i32>"], Targets(program, set, "ObjectDescriptor Leaf<i32>"));
        Assert.Equal(["Fn read [Leaf<i32>]", "Fn nested [Base<i32>]"], Targets(program, set, "VTable Leaf<i32>"));
        Assert.Equal(["Fn read [Leaf<string>]", "Fn nested [Base<string>]"], Targets(program, set, "VTable Leaf<string>"));
        Assert.Equal(["Fn read [Middle<i32>]"], Calls(program, set, "Fn read [Leaf<i32>]"));
        Assert.Equal(["Fn read [Base<i32>]"], Calls(program, set, "Fn read [Middle<i32>]"));
        Assert.Empty(Calls(program, set, "Fn nested [Base<i32>]"));
    }

    // K 4.5 rows 5, 8, 12 and 13 (VirtualGenericDispatchTest's factory Item): an Item of a handle operation's function runs what its call
    // does, so in an instance it is the descriptor of its payload where it is made, called and erased, and that VTable holds the bodies
    // the instance's object dispatches to.
    [Fact]
    public void AFactoryItemIsItsPayloadsDescriptorInTheInstance()
    {
        var (program, set) = Collect(VirtualGenericDispatchTest.Hierarchy + "func build<T>() -> obj/Leaf<T>\n    T is Owned\n" +
            "    let factory = Kimi.Intrinsics.makeObj<Leaf<T>>\n    return factory(Leaf<T>.init())\nlet a = build<i32>()\n" +
            "let erased: (Leaf<string>) -> obj/Leaf<string> = Kimi.Intrinsics.makeObj<Leaf<string>>\nlet b = erased(Leaf<string>.init())\n" +
            "require a.nested() == 132 and b.nested() == 132 else => $abort(\"factory item\")\n");
        Assert.Empty(program.Records(MirRecordClass.Collection));
        Assert.Equal(
            ["ObjectDescriptor Leaf<i32>", "ObjectDescriptor Leaf<i32>"],
            Calls(program, set, "Fn build [i32]").Where(static x => x.StartsWith("Object", StringComparison.Ordinal)));
        Assert.Equal(["ObjectDescriptor Leaf<string>"], Targets(program, set, "ItemAdapter function item Kimi.Intrinsics.makeObj<Leaf<string>>"));
        Assert.Equal(["Fn read [Leaf<i32>]", "Fn nested [Base<i32>]"], Targets(program, set, "VTable Leaf<i32>"));
        Assert.Equal(["Fn read [Leaf<string>]", "Fn nested [Base<string>]"], Targets(program, set, "VTable Leaf<string>"));
    }

    // K 4.5 row 8, SPEC 13.6.2, 8.14 (DECISIONS R5-M111): a case adaptation whose instance's case creates an object is a creation, its
    // payload's descriptor, one for the obj and rc instances; its owner instance, an identity, has none.
    [Fact]
    public void ACaseAdaptationThatCreatesIsItsPayloadsDescriptor()
    {
        var (program, set) = Collect("func box<s/T>(value: T) -> s/T\n    s is owner or object\n    T is ObjectPayload\n    return value@move@s\n" +
            "let a = box<i32>(6)\nlet b = box<obj/i32>(7)\nlet c = box<rc/i32>(8)\n");
        Assert.Empty(program.Records(MirRecordClass.Collection));
        var boxes = Enumerable.Range(0, set.Items.Length).Select(x => Label(program, set.Items[x])).Where(static x => x.StartsWith("Fn box", StringComparison.Ordinal));
        Assert.Equal([0, 1, 1], boxes.Select(x => Calls(program, set, x).Count(static y => y == "ObjectDescriptor i32")));
        Assert.Single(set.Items.ToArray(), x => Label(program, x) == "ObjectDescriptor i32");
    }

    // SPEC 15.7.1, 16.3.2, 5.2.3 (R8-U1, R8-M17): replace is a body whose discarded Take `_ = (*place)@move` destroys the old value in
    // place, so each of its instances over a Type that may need a drop targets that Type's glue, each instance checked on its own (the one
    // its direct calls and its Item's Value call reach, and the one its erased adapter reaches), and its i32 instance none; exchange's and
    // swap's instances destroy nothing.
    [Fact]
    public void ReplacesBodyTargetsTheGlueOfTheValueItDestroysInPlace()
    {
        var (program, set) = Collect("struct Res\n    public let id: i32\n    public init(id: i32) => self.id = id\n    drop => ()\n" +
            "func r(t: uniq/Res, v: Res) => Kimi.Intrinsics.replace(t, with: v@move)\nfunc n(t: uniq/i32) => Kimi.Intrinsics.replace(t, with: 2)\n" +
            "func e(t: uniq/Res, v: Res) -> Res => Kimi.Intrinsics.exchange(t, with: v@move)\n" +
            "func s(a: uniq/Res, b: uniq/Res) => Kimi.Intrinsics.swap(a, b)\n" +
            "func v(t: uniq/Res, w: Res)\n    let f = Kimi.Intrinsics.replace<Res>\n    f(t, w@move)\n" +
            "func a() -> (uniq/Res, Res) -> () => Kimi.Intrinsics.replace\n");
        Assert.Empty(program.Records(MirRecordClass.Collection));
        var replaces = Instances("replace");
        Assert.Contains(replaces, static x => x.Label.EndsWith("i32]", StringComparison.Ordinal));
        Assert.Contains(replaces, static x => x.Label.EndsWith("Res]", StringComparison.Ordinal));
        Assert.All(replaces, static x => Assert.Equal(x.Label.EndsWith("Res]", StringComparison.Ordinal) ? "DropGlue Res" : string.Empty, x.Glue));
        var others = Instances("exchange").Concat(Instances("swap")).ToArray();
        Assert.Equal(2, others.Length);
        Assert.All(others, static x => Assert.Empty(x.Glue));

        // Each instance of a library function by its label, with the glue items it targets.
        (string Label, string Glue)[] Instances(string name) => [.. Enumerable.Range(0, set.Items.Length)
            .Select(x => (Label: Label(program, set.Items[x]), Item: x))
            .Where(x => x.Label.StartsWith($"library Fn {name} in ", StringComparison.Ordinal))
            .Select(x => (x.Label, string.Join(", ", set.Targets(x.Item).ToArray().Select(y => Label(program, set.Items[y.Item])).Where(static y => y.StartsWith("DropGlue", StringComparison.Ordinal)))))];
    }

    // K 4.3 (R8-A1d): a call of an Array storage function targets the body of its function's instance, as any call; an Array<isize> is
    // another instance.
    [Fact]
    public void AnArrayStorageFunctionIsItsFunctionInstancesBody()
    {
        var (program, set) = Collect("func p(values: ref/Array<i32>) => values.iterate()\nfunc w(values: ref/Array<isize>) => values.iterate()\n");
        Assert.Empty(program.Records(MirRecordClass.Collection));
        var labels = set.Items.ToArray().Select(x => Label(program, x)).ToArray();
        Assert.Equal(2, labels.Count(static x => x.StartsWith("library Fn borrowStorage", StringComparison.Ordinal)));
    }

    // SPEC 4.9.7, 16.3.2 (PLAN G126): an Array's destruction reaches its element's glue through the bodies: `clear` and destroyArray each hold
    // one destroyValues call, which targets the glue of an element that may need a drop and nothing else, and an Array's glue targets the
    // destroyArray instance over its element, whatever the element.
    [Theory]
    [InlineData("Res", new[] { "DropGlue Res" })]
    [InlineData("string", new[] { "DropGlue string" })]
    [InlineData("i32", new string[0])]
    public void AnArraysDestructionReachesItsElementsGlueThroughItsBodies(string element, string[] glue)
    {
        var (program, set) = Collect("struct Res\n    public let id: i32\n    public init(id: i32) => self.id = id\n    drop => ()\n" +
            $"func c(values: uniq/Array<{element}>) => values.clear()\nfunc d(values: Array<{element}>) => ()\n");
        Assert.Empty(program.Records(MirRecordClass.Collection));
        var clear = set.Items.ToArray().Select(x => Label(program, x)).Single(static x => x.Contains("Fn clear in", StringComparison.Ordinal));
        Assert.Equal(glue, Targets(program, set, clear).Where(static x => x.StartsWith("DropGlue", StringComparison.Ordinal)));
        Assert.Equal([$"library Fn destroyArray in group Storage [{element}]"], Targets(program, set, $"DropGlue Array<{element}>"));
        Assert.Equal(glue, Targets(program, set, $"library Fn destroyArray in group Storage [{element}]").Where(static x => x.StartsWith("DropGlue", StringComparison.Ordinal)));
    }

    // K 4.8, X34 (DECISIONS R5-M121): an Array operation's body lays out its collection's element, as the Array's glue does: an element whose
    // layout is oversized (OversizedLayout_Kd), rejected (InvalidCLayout_Kd) or over a limit (the erased Type's one GenerationResourceLimit_Kd)
    // is the record at the call.
    [Theory]
    [InlineData(Huge, "OversizedLayout_Kd values.clear()")]
    [InlineData("P<()>", "InvalidCLayout_Kd values.clear()")]
    [InlineData("[2147483648 of u8]", "GenerationResourceLimit_Kd values.clear()")]
    public void AnArrayOperationsBodyLaysOutItsElement(string element, string records)
    {
        var c = MirBuildTest.Compile(CLayoutP + $"func c(values: uniq/Array<{element}>) => values.clear()\n");
        _ = new InstanceCollector(c.Types, c.Layout).Run(c.BuildMir(), 1);
        Assert.Equal(records, string.Join("|", c.BuildMir().Records(MirRecordClass.Collection).Select(x => $"{x.Code} {c.SyntaxOf(x.Subject).ToString().Split('\n')[0]}")));
    }

    // K 4.8, X34 (DECISIONS R5-M124, R8-K1b-2): a literal's entry placement, the placeEntry body instance over the Dictionary's K and V,
    // lays out the value: an oversized or rejected value refuses it at its entry's key, where the entry's insertion is (SPEC 22.5.1;
    // DECISIONS R5-M144), after the literal's own records, the collector's admission order (the records of its other uses are at the same
    // sites; the literal's temp is moved into `d`, so its Drop destroys nothing and records none, PLAN G641); an i64 value admits it (the
    // counterpart).
    [Theory]
    [InlineData(Huge, "OversizedLayout_Kd")]
    [InlineData("P<()>", "InvalidCLayout_Kd")]
    [InlineData("i64", null)]
    public void APlacementLaysOutADictionarysValue(string value, string? code)
    {
        var c = MirBuildTest.Compile(CLayoutP + DictionaryKey + $"func put(v: {value})\n    let d: Dictionary<Key, {value}> = [Key.init(1): v@move]\n");
        _ = new InstanceCollector(c.Types, c.Layout).Run(c.BuildMir(), 1);
        var records = code is null ? Array.Empty<string>()
            : [$"{code} {value}", $"{code} v@move", $"{code} let d: Dictionary<Key, {value}> = [Key.init(1): v@move]", $"{code} Key.init(1)"];
        Assert.Equal(records, c.BuildMir().Records(MirRecordClass.Collection).Select(x => $"{x.Code} {c.SyntaxOf(x.Subject).ToString().Split('\n')[0]}"));
    }

    // SPEC 13.6.4, 8.15.3 (DECISIONS R5-M74): a runtime Type test and a clone acquire nothing and need no layout, so neither has a target:
    // a test of a struct no creation makes, oversized or with a table, collects nothing of it, and a clone of a handle to an oversized
    // payload records nothing; only creations are descriptors.
    [Fact]
    public void ATypeTestAndACloneHaveNoTarget()
    {
        const string Huge = "struct Huge\n    public var v: (" + Big + ", u8)\n";
        var (program, set) = Collect(Huge + VirtualGenericDispatchTest.Hierarchy + "open struct S\n    public init() => ()\n" +
            "let s = S.init()@obj\nlet t = s is Huge\nlet a = Middle<i32>.init()@obj\nlet u = a is Leaf<i32>\n");
        Assert.Empty(program.Records(MirRecordClass.Collection));
        Assert.Equal(
            ["ObjectDescriptor S", "ObjectDescriptor Middle<i32>"],
            Targets(program, set, "Fn top").Where(static x => x.StartsWith("Object", StringComparison.Ordinal)));
        Assert.DoesNotContain(set.Items.ToArray(), x => Label(program, x) is var label && (label.Contains("Huge", StringComparison.Ordinal) ||
            label.Contains("Leaf<i32>", StringComparison.Ordinal)));
        (program, set) = Collect(Huge + "func f(x: ref/(rc/Huge)) -> rc/Huge => Kimi.Intrinsics.clone(x)\n");
        Assert.Empty(program.Records(MirRecordClass.Collection));
        Assert.Empty(Targets(program, set, "Fn f"));
    }

    // K 4.5 rows 8, 12 (DECISIONS R5-M74): an Item of a function without a MIR body runs what its call does, what its intrinsic's row names
    // (a creation's payload descriptor, at the Item and at its Value call; Text.writer's row until R8-W2 b2-1 made it a body).
    [Fact]
    public void ABodylessFunctionsItemIsWhatItsCallRuns()
    {
        var (program, set) = Collect("struct P\n    public var v: i32\n    public init(v: i32) => self.v = v\n" +
            "func f() -> rc/P\n    let make = Kimi.Intrinsics.makeRc<P>\n    return make(P.init(1))\nfunc g() -> rc/P => Kimi.Intrinsics.makeRc(P.init(2))\n");
        Assert.Empty(program.Records(MirRecordClass.Collection));
        var descriptor = Assert.Single(Targets(program, set, "Fn g"), static x => x.StartsWith("Object", StringComparison.Ordinal));
        Assert.Equal([descriptor, descriptor], Targets(program, set, "Fn f").Where(static x => x.StartsWith("Object", StringComparison.Ordinal)));
    }

    // K 4.5 rows 2, 12 and 13 (DECISIONS R5-M136): an intrinsic's Type argument is read only where its row reads one
    // (IntrinsicRow.ReadsTypeArgument). Test.tempDirectory's function has no Type parameter and its row neither lays out nor targets one, so its
    // Item's Value call and its adapter (an erasure to `() -> string`) have no target and no record (fail-before: an index outside the Item's
    // substitution, a fault that ended the check).
    [Fact]
    public void AnIntrinsicsItemReadsATypeArgumentOnlyWhereItsRowDoes()
    {
        var c = MirBuildTest.Compile(
            "#Test\nfunc t()\n    let make = Test.tempDirectory\n    Console.writeLine(make())\n    Console.writeLine(run(Test.tempDirectory))\n" +
            "func run(make: () -> string) -> string => make()\n",
            test: true);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var program = c.BuildMir();
        Assert.Empty(program.Findings);
        var set = new InstanceCollector(c.Types, c.Layout).Run(program, 1);
        Assert.Empty(program.Records(MirRecordClass.Collection));
        var adapter = Assert.Single(Enumerable.Range(0, set.Items.Length), x => set.Items[x].Key.Kind == MonoKind.ItemAdapter);
        Assert.Empty(set.Targets(adapter).ToArray());
    }

    // K 4.6 for tables (VirtualGenericDispatchTest's dependency programs): an override that creates an object of its own struct's instance
    // reuses the descriptor of a finite cycle, and one of a growing instance stops when 16 bodies of its definition are on the chain,
    // GenerationResourceLimit_Kd at the creation, a root-module site.
    [Fact]
    public void ATablesDependenciesReuseAFiniteCycleAndStopAGrowingKey()
    {
        var (program, set) = Collect(VirtualGenericDispatchTest.DependencyProgram("i32"));
        Assert.Empty(program.Records(MirRecordClass.Collection));
        Assert.Equal(["Fn read [Leaf<i32>]"], Targets(program, set, "VTable Leaf<i32>"));
        Assert.Contains("ObjectDescriptor Leaf<i32>", Calls(program, set, "Fn read [Leaf<i32>]"));
        var c = MirBuildTest.Compile(VirtualGenericDispatchTest.DependencyProgram("Next<T>"));
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var growing = c.BuildMir();
        var records = new InstanceCollector(c.Types, c.Layout).Run(growing, 1);
        Assert.Equal(16, records.Items.ToArray().Count(x => Label(growing, x).StartsWith("Fn read [Leaf<", StringComparison.Ordinal)));
        Assert.Equal(
            [(DiagnosticCode.GenerationResourceLimit_Kd, "Leaf<Next<T>>.init()@obj")],
            growing.Records(MirRecordClass.Collection).Select(x => (x.Code, c.SyntaxOf(x.Subject).ToString())));
    }

    // K 4.3 (VirtualGenericDispatchTest): an original that a table replaces adds nothing the table does not reach, and a program that makes
    // no object has no object item and no instance of a slot's body.
    [Fact]
    public void OnlyTheTablesSlotBodiesAreInstances()
    {
        var (program, set) = Collect("struct Next<T>\n    T is Owned\nopen struct Base<T>\n    T is Owned\n    public init() => ()\n" +
            "    public virtual func read(self: objref/Self) -> i32\n        let child = Base<Next<T>>.init()@obj\n        return 1\n" +
            "struct Leaf<T> : Base<T>\n    T is Owned\n    public init() => ()\n    override func read(self: objref/Self) -> i32 => 7\n" +
            "let a = Leaf<string>.init()@obj\nrequire a.read() == 7 else => $abort(\"replaced\")\n");
        Assert.Empty(program.Records(MirRecordClass.Collection));
        Assert.Equal(["Fn read [Leaf<string>]"], Targets(program, set, "VTable Leaf<string>"));
        Assert.DoesNotContain(set.Items.ToArray(), x => Label(program, x).StartsWith("ObjectDescriptor Base<", StringComparison.Ordinal));
        (program, set) = Collect(VirtualGenericDispatchTest.Hierarchy + "()");
        Assert.DoesNotContain(set.Items.ToArray(), static x => x.Key.Kind is MonoKind.ObjectDescriptor or MonoKind.VTable || x.Representative is not null);
    }

    // R4-M28, F 4.3 (VirtualConditionalDispatchTest): a conditional slot, a Block member or a clause, that Applies refutes at its layer has no
    // target in that instance's table, the other slots keep theirs in slot order, and the override's body is not an instance there; an
    // inapplicable body's own creations add nothing.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARefutedSlotHasNoTarget(bool block)
    {
        var (program, set) = Collect(VirtualConditionalDispatchTest.Program(block));
        Assert.Empty(program.Records(MirRecordClass.Collection));
        Assert.Equal(["Fn first [Base<i32>]", "Fn copy [Leaf<i32>]", "Fn last [Leaf<i32>]"], Targets(program, set, "VTable Leaf<i32>"));
        Assert.Equal(["Fn first [Base<NonCopy>]", "Fn last [Leaf<NonCopy>]"], Targets(program, set, "VTable Leaf<NonCopy>"));
        Assert.DoesNotContain(set.Items.ToArray(), x => Label(program, x) == "Fn copy [Leaf<NonCopy>]");
        const string Copy = "override func copy(self: objref/Self, value: ref/T) -> T";
        var (growing, inapplicable) = Collect(VirtualConditionalDispatchTest.Program(block)
            .Replace(Copy + " => value@follow", Copy + "\n        let child = Leaf<(T, T)>.init()@obj\n        return value@follow", StringComparison.Ordinal)
            .Replace("let a = Leaf<i32>.init()@obj\n", string.Empty, StringComparison.Ordinal)
            .Replace("a.copy(7) == 7 and a.last() == 30 and ", string.Empty, StringComparison.Ordinal));
        Assert.Empty(growing.Records(MirRecordClass.Collection));
        Assert.Equal(
            ["VTable Leaf<NonCopy>"],
            inapplicable.Items.ToArray().Where(static x => x.Key.Kind == MonoKind.VTable).Select(x => Label(growing, x)));
    }

    // F4's two published outcomes of a failed override (DECISIONS R5-M62, R4-M18): a struct whose override failed at slot selection has no
    // table, so its descriptor has no VTable; a definition that failed later stays in the table without a MIR body, so its slot has no
    // target. Both are Binding's errors, so the collector records nothing.
    [Fact]
    public void AFailedOverrideIsNoTargetAndNoRecord()
    {
        var unresolved = MirBuildTest.Compile(VirtualConditionalDispatchTest.Program(false).Replace(
            "override func last(self: objref/Self) -> i32 => 30", "override func last(self: objref/Self) -> i64 => 30", StringComparison.Ordinal));
        Assert.False(unresolved.Binding.Result.IsComplete);
        var program = unresolved.BuildMir();
        var set = new InstanceCollector(unresolved.Types, unresolved.Layout).Run(program, 1);
        Assert.Empty(program.Records(MirRecordClass.Collection));
        Assert.Empty(Targets(program, set, "ObjectDescriptor Leaf<i32>"));
        var later = MirBuildTest.Compile("open struct Base\n    public init() => ()\n    public virtual func one(self: objref/Self) -> i32 => 1\n" +
            "    public virtual func bump(self: objuniq/Self) -> i32 => 2\nlet a = Base.init()@obj\n");
        Assert.False(later.Binding.Result.IsComplete);
        program = later.BuildMir();
        set = new InstanceCollector(later.Types, later.Layout).Run(program, 1);
        Assert.Empty(program.Records(MirRecordClass.Collection));
        Assert.Equal(["Fn one"], Targets(program, set, "VTable Base"));
    }

    // K 4.5 rows 5, 12 and 13, DECISIONS R5-M70: a requirement's function item is, in the instance, the item of the witness its requirement
    // runs on the Item's Self through the Contract reference it records (TyCtxt.Witness(item)), where it is made, where it is called and as
    // its adapter's target: a user conformance's body, a built-in Type's Builtin shim, and through a bound reference the witness of the
    // conformance it names (Tag<bool>, not Tag<i32>). Binding's Item context is the requirement's call on the Item's Self, and
    // Witness(item) runs that body from that call.
    [Fact]
    public void ARequirementItemIsItsWitnessInTheInstance()
    {
        var c = MirBuildTest.Compile(ItemWitnessSource);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var program = c.BuildMir();
        var set = new InstanceCollector(c.Types, c.Layout).Run(program, 1);
        Assert.Empty(program.Records(MirRecordClass.Collection));
        Assert.Equal(["Fn equals", "Fn equals"], Targets(program, set, "Fn same [Box]"));
        Assert.Equal(["Builtin i32 BuiltinEquals", "Builtin i32 BuiltinEquals"], Targets(program, set, "Fn same [i32]"));
        Assert.Equal(["Fn tag", "ItemAdapter function item Tag.tag<Stamp, Tag<bool>>", "Fn tag", "Fn tag"], Calls(program, set, "Fn pick [Stamp]"));
        var adapter = Item(program, set, "ItemAdapter function item Tag.tag<Stamp, Tag<bool>>");
        var witness = set.Targets(adapter).ToArray().Single().Item;
        Assert.All(
            set.Targets(Item(program, set, "Fn pick [Stamp]")).ToArray().Where(x => set.Items[x.Item].BodyOrdinal >= 0),
            x => Assert.Equal(witness, x.Item));
        Assert.Equal("bool", TyCtxt.Name(((FunctionKoto)program.Body(set.Items[witness].BodyOrdinal).Key.Decl!.Declaration).Parameters[0].Type.TypeOf()!));
        var item = set.Items[adapter].RepresentativeType!;
        Assert.Same(item.Symbol, c.Types.SubstOfItem(item)!.Target); // SPEC 7.3, R5-M70: the Item's call is the requirement's.
        var runs = c.Types.Witness(item)!.Value; // SPEC 8.6.1: what that call runs, the body the collector's adapter targets.
        Assert.Equal(RequirementTargetKind.Body, runs.Kind);
        Assert.Same(program.Body(set.Items[witness].BodyOrdinal).Key.Decl, runs.Target);
    }

    // K 4.5 row 3, F package 4.5 (DECISIONS R5-M61, R5-M67): a requirement call in an instance is the item of its witness there. A conformance
    // witness, an inherited one, one of a generic Type's instance, one through a bound Contract reference, an accessor-call witness's
    // accessors, a fixed array's entry member and the integer Position (its i32 specialization) are body items; a standard property
    // witness's operations are property-witness items keyed by the Field and a built-in comparison or arithmetic a Builtin item keyed by
    // its compiler function, each with the erased Self.
    [Fact]
    public void ARequirementCallIsItsWitnessInTheInstance()
    {
        var c = MirBuildTest.Compile(TyCtxtTest.WitnessSource);
        var program = c.BuildMir();
        var set = new InstanceCollector(c.Types, c.Layout).Run(program, 1);
        Assert.Empty(program.Records(MirRecordClass.Collection));
        Assert.Equal(["Fn area"], Targets(program, set, "Fn measure [Square]"));
        Assert.Equal(["Fn area"], Targets(program, set, "Fn measure [Leaf]"));
        Assert.Equal(["Fn area [Held<i32>]"], Targets(program, set, "Fn measure [Held<i32>]"));
        var inherited = set.Items[set.Targets(Item(program, set, "Fn measure [Leaf]"))[0].Item];
        Assert.Equal("struct Base", $"{program.Body(inherited.BodyOrdinal).Key.Decl!.Scope.Owner}");
        Assert.Equal(
            ["PropertyWitness Tally StorageCopy", "PropertyWitness Tally StorageSet", "PropertyWitness Tally StorageCopy"],
            Targets(program, set, "Fn bump [Tally]"));
        Assert.Equal(["Getter count.Get", "Setter count.Set", "Getter count.Get"], Targets(program, set, "Fn bump [Gauge]"));
        Assert.Equal(["Fn added"], Targets(program, set, "Fn add [Plain]"));
        Assert.Equal(["Fn added [Wrap<i32>]"], Targets(program, set, "Fn add [Wrap<i32>]"));
        Assert.Equal(["Builtin i32 BuiltinArithmetic"], Targets(program, set, "Fn add [i32]"));
        Assert.Equal(["Builtin i32 BuiltinEquals"], Targets(program, set, "Fn same [i32]"));
        Assert.Equal(
            ["library Fn iterate in group FixedArrayEntries [i32, ]", "library Fn next in struct ArrayIterator [ArrayIterator<i32>]"],
            Targets(program, set, "Fn count [[3 of i32]]"));
        Assert.Equal(["library Fn tryResolve in group IntegerPosition"], Targets(program, set, "Fn at [i32]"));
        var shims = set.Items.ToArray().Where(static x => x.Key.Kind is MonoKind.Builtin or MonoKind.PropertyWitness).ToArray();
        Assert.Equal(4, shims.Length);
        Assert.All(shims, x => Assert.Same(c.Types.Erase(x.RepresentativeType!), x.Key.Type));
        Assert.All(shims, static x => Assert.Equal(-1, x.BodyOrdinal));
    }

    // K 4.5 row 3, S2-S4 X14: a standard property witness's operations are items keyed by the Field, the erased Self and the operation, whose
    // requirement signatures agree with the key's; a set drops the Field's old value, so its item targets the Field Type's glue. The key's
    // signature (StorageSignature, the one statement the agreement and the shim's function read) is the requirement's in the instance:
    // `set(self: uniq/Self, value: Array<i32>) -> ()` and `get(self: ref/Self) -> ref/Array<i32>` (SPEC 11.3.1) on Bag.
    [Fact]
    public void AStandardPropertyWitnessIsItsFieldsShim()
    {
        var c = MirBuildTest.Compile(HeldSource);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var program = c.BuildMir();
        var collector = new InstanceCollector(c.Types, c.Layout);
        var set = collector.Run(program, 1);
        Assert.Equal(["()", "uniq/Bag", "Array<i32>"], Signature(Item(program, set, "PropertyWitness Bag StorageSet")));
        Assert.Equal(["ref/Array<i32>", "ref/Bag"], Signature(Item(program, set, "PropertyWitness Bag StorageBorrow")));
        Assert.Empty(program.Records(MirRecordClass.Collection));
        // `[1, 2]` is one Array aggregate, which targets growArray's body (R8-A1d); it is moved into the set, so its Drop destroys nothing
        // and asks no glue (PLAN G641).
        Assert.Equal(
            ["library Fn growArray in group Storage", "PropertyWitness Bag StorageSet", "PropertyWitness Bag StorageBorrow"],
            Targets(program, set, "Fn refill [Bag]"));
        Assert.Equal(["DropGlue Array<i32>"], Targets(program, set, "PropertyWitness Bag StorageSet"));
        Assert.Empty(Targets(program, set, "PropertyWitness Bag StorageBorrow"));
        Assert.All(set.Items.ToArray().Where(static x => x.Key.Kind == MonoKind.PropertyWitness), static x => Assert.Equal("items", x.Key.Symbol!.Name));

        // The result, then each parameter slot.
        string[] Signature(int item)
        {
            var result = TyCtxt.Name(collector.StorageSignature(item, -1, out var count)!);
            return [result, .. Enumerable.Range(0, count).Select(slot => TyCtxt.Name(collector.StorageSignature(item, slot, out _)!))];
        }
    }

    // K 4.5 row 2, DECISIONS R5-M30, R5-M70, R8-M18: Utf8Writer.write is a body (R8-W1b-4): one instance per value Type, shared by its
    // callers, whose requirement call is its Type's Utf8Format witness in the instance: a user Type's format body, an integer's the witness
    // table's IntegerFormat body at its Type (R8-S2b1), i128's and u128's its specialization, which writes through the leaf (R8-S2b2;
    // fail-before: the BuiltinFormat shim, which called no witness). Text.toString and Text.tryFormat are bodies (R8-W1c-2): one instance per value Type, whose
    // interpolation or write calls that write instance, the interpolation after Text.heap, its buffer's body (R8-W2 c3b), and before its
    // end's bodies, Utf8Writer.finish and HeapBuffer.intoString (R8-W2 c3a; before: the FormatFinish intrinsic).
    [Fact]
    public void AFormattingCallIsItsValuesFormatWitness()
    {
        var (program, set) = Collect(FormatSource);
        Assert.Empty(program.Records(MirRecordClass.Collection));
        const string WriteI32 = "library Fn write in struct Utf8Writer [Utf8Writer, i32]";
        const string WriteBox = "library Fn write in struct Utf8Writer [Utf8Writer, Box]";
        const string Status = "library Fn status in struct Utf8Writer"; // The body's guard, the recorded failure (R8-W2 b1).
        const string Failure = "library Fn init in struct BufferFull"; // The body's failure recording.
        const string WideFormat = "library Fn format in group IntegerFormat"; // u128's specialization (R8-S2b2).
        const string ShowI32 = "library Fn toString in group Text [Text, i32]";
        const string ShowBox = "library Fn toString in group Text [Text, Box]";
        const string FillBox = "library Fn tryFormat in group Text [Text, Box, ]";
        const string Heap = "library Fn heap in group Text"; // An owning interpolation's buffer (R8-W2 c3b; before: the FormatBuffer intrinsic).
        const string Writer = "library Fn writer in group Text"; // Its adapter, a specialization's body (R8-W2 b2-1; before: the ErasedWriter intrinsic).
        const string Finish = "library Fn finish in struct Utf8Writer";
        const string IntoString = "library Fn intoString in struct HeapBuffer";
        Assert.Equal([ShowBox], Calls(program, set, "Fn show [Box]"));
        Assert.Equal([ShowI32], Calls(program, set, "Fn show [i32]"));
        Assert.Equal([Heap, Writer, WriteBox, Finish, IntoString], Calls(program, set, ShowBox));
        Assert.Equal([Heap, Writer, WriteI32, Finish, IntoString], Calls(program, set, ShowI32));
        Assert.Equal([WriteI32], Calls(program, set, "Fn format"));
        const string FormatI32 = "library Fn format in group IntegerFormat [i32]";
        Assert.Equal([Status, FormatI32, Failure], Calls(program, set, WriteI32));
        Assert.Contains("library Fn writeUtf8 in struct Utf8Writer", Calls(program, set, FormatI32));
        Assert.Equal([FillBox], Calls(program, set, "Fn fill [Box]"));
        Assert.Equal(["library Fn fixed in group Text [Text, ]", Writer, WriteBox, "library Fn intoText in struct FixedBuffer"], Calls(program, set, FillBox));
        Assert.Equal([WriteBox], Calls(program, set, "Fn emit [Box]"));
        Assert.Equal([Status, "Fn format", Failure], Calls(program, set, WriteBox));
        Assert.Equal([WriteI32], Calls(program, set, "Fn emit [i32]"));
        var (wide, wideSet) = Collect("func emitWide(writer: uniq/Utf8Writer, x: u128) -> Result<(), BufferFull> => writer.write(x)\n");
        Assert.Equal([Status, WideFormat, Failure], Calls(wide, wideSet, "library Fn write in struct Utf8Writer [Utf8Writer, u128]"));
        Assert.Contains("library Fn writeUtf8 in struct Utf8Writer", Calls(wide, wideSet, WideFormat));
    }

    // SPEC 22.10.2, 8.13.3 (R8-S2a, R8-S2c, R8-S2d1, R8-S2b1, R8-S2b2): bool's, char's, Unit's, f32's, f64's, string's and an integer's
    // format witness is the witness table's library body, i128's and u128's IntegerFormat's specialization (which declares no slot), not
    // the BuiltinFormat routine, and the body writes through the writer's leaf (fail-before: Builtin <Type> BuiltinFormat).
    [Theory]
    [InlineData("bool", "BoolFormat")]
    [InlineData("char", "CharFormat")]
    [InlineData("()", "UnitFormat")]
    [InlineData("f32", "F32Format")]
    [InlineData("f64", "F64Format")]
    [InlineData("string", "StringWitness")]
    [InlineData("i32", "IntegerFormat [i32]")]
    [InlineData("u8", "IntegerFormat [u8]")]
    [InlineData("isize", "IntegerFormat [isize]")]
    [InlineData("i128", "IntegerFormat")]
    [InlineData("u128", "IntegerFormat")]
    public void ABuiltinFormatCallIsItsTablesBody(string type, string group)
    {
        var (program, set) = Collect($"func emit(writer: uniq/Utf8Writer, value: {type}) -> Result<(), BufferFull> => writer.write(value)\n");
        Assert.Empty(program.Records(MirRecordClass.Collection));
        var body = $"library Fn format in group {group}";
        Assert.Contains(body, Calls(program, set, $"library Fn write in struct Utf8Writer [Utf8Writer, {type}]"));
        Assert.Contains("library Fn writeUtf8 in struct Utf8Writer", Calls(program, set, body));
    }

    // SPEC 22.10.2, 3.1.1, 8.6.4 (R8-S2d1): a view's format witness is the witness table's Utf8SliceFormat body, written and called
    // through a `T is Utf8Format` body, each on the writer's leaf; Wrapping<u8>'s is the witness table's WrappingFormat body at u8, which
    // writes its integer through the IntegerFormat body at u8 (R8-S2b1; fail-before: Builtin Utf8Slice and Builtin Wrapping<u8>
    // BuiltinFormat, then Builtin u8 BuiltinFormat; the view's then its declared member).
    [Fact]
    public void AViewAndAWrappingIntegerFormatThroughTheirWitnesses()
    {
        var (program, set) = Collect(
            "func emit(writer: uniq/Utf8Writer, view: Text.Utf8Slice, wrapped: Wrapping<u8>) -> Result<(), BufferFull>\n" +
            "    try writer.write(view)\n    try show(view, writer)\n    return writer.write(wrapped)\n" +
            "func show<T>(value: ref/T, writer: uniq/Utf8Writer) -> Result<(), BufferFull>\n    T is Utf8Format\n" +
            "    return value.format(writer)\n");
        Assert.Empty(program.Records(MirRecordClass.Collection));
        const string View = "library Fn format in group Utf8SliceFormat";
        Assert.Contains(View, Calls(program, set, "library Fn write in struct Utf8Writer [Utf8Writer, Utf8Slice]"));
        Assert.Contains(View, Calls(program, set, "Fn show [Utf8Slice]"));
        Assert.Contains("library Fn writeUtf8 in struct Utf8Writer", Calls(program, set, View));
        const string Wrapped = "library Fn format in group WrappingFormat [u8]";
        Assert.Equal([Wrapped], Calls(program, set, "library Fn write in struct Utf8Writer [Utf8Writer, Wrapping<u8>]").Where(static x => x.Contains("format", StringComparison.OrdinalIgnoreCase)));
        Assert.Contains("library Fn write in struct Utf8Writer [Utf8Writer, u8]", Calls(program, set, Wrapped));
        Assert.Contains("library Fn format in group IntegerFormat [u8]", Calls(program, set, "library Fn write in struct Utf8Writer [Utf8Writer, u8]"));
    }

    // K 4.5 row 6, SPEC 22.10.1, 8.13.3 (R8-W2 b2-1): an adapter over a user BufferWriter is Text.writer's generic body, whose
    // reserveDispatch is the item of its destination's reserve witness; one over a fixed buffer is the FixedBuffer specialization, selected
    // for its call, which names no reserve target, Utf8Writer.reserve's Fixed arm reserving for it (fail-before: the ErasedWriter
    // intrinsic's item, without a target for a fixed buffer by W1a's clause on the legacy writer kind).
    [Fact]
    public void AnErasedWriterIsItsDestinationsReserveWitness()
    {
        var (program, set) = Collect(FormatSource);
        const string User = "library Fn writer in group Text [Text, Sink]";
        Assert.Equal(["Fn init", User, "Fn init", "Fn emit [Box]"], Calls(program, set, "Fn toSink"));
        var reserve = set.Items[set.Targets(Item(program, set, User))[0].Item];
        Assert.Equal("struct Sink", $"{program.Body(reserve.BodyOrdinal).Key.Decl!.Scope.Owner}");
        const string Standard = "library Fn writer in group Text"; // A specialization: no Type parameter of its own.
        Assert.Equal(["library Fn fixed in group Text [Text, ]", Standard, "Fn emit [i32]"], Calls(program, set, "Fn toFixed")); // Text.fixed is a body (R8-W1c).
        var standard = Enumerable.Range(0, set.Items.Length).Where(x => Label(program, set.Items[x]) == Standard).ToArray();
        Assert.Equal(2, standard.Length); // FixedBuffer's (toFixed) and HeapBuffer's (show's Text.toString).
        Assert.All(standard, x => Assert.DoesNotContain(set.Targets(x).ToArray(), y => Label(program, set.Items[y.Item]).Contains("reserve", StringComparison.Ordinal)));
    }

    // K 4.3, F package 4.6, DECISIONS R5-M166: a built-in comparison of a composite Self, a generic instance's comparison over its Type
    // parameter, is its Builtin item, keyed by its compiler function, its mode and the erased Self, whose targets are its direct parts'
    // (TyCtxt.Comparison under the Contract's mapping): a composite part's own item, shared by every Self that has that part, a user leaf's
    // equals or compare body, none for a built-in leaf; two instances comparing one erased Self share its item. A tuple operator is one
    // such item under its operator mode, keyed at the template while its Type has a parameter (same's (ref/T, i32) at T = Box), whose T
    // leaf runs its Contract mapping in the instance (Box's equals).
    [Fact]
    public void AComparisonItemsTargetsAreItsDirectParts()
    {
        var (program, set) = Collect(CompareSource);
        Assert.Empty(program.Records(MirRecordClass.Collection));
        Assert.Equal(["Builtin ref/Box BuiltinEquals"], Targets(program, set, "Builtin (ref/Box, i32) BuiltinEquals"));
        Assert.Equal(
            ["Builtin (ref/Box, i32) BuiltinEquals", "Builtin ref/Box BuiltinEquals"],
            Targets(program, set, "Builtin ((ref/Box, i32), ref/Box) BuiltinEquals"));
        Assert.Equal(["Builtin ref/Rank BuiltinCompare"], Targets(program, set, "Builtin (ref/Rank, i32) BuiltinCompare"));
        Assert.Equal(["Fn equals"], Targets(program, set, "Builtin ref/Box BuiltinEquals"));
        Assert.Equal(["Fn compare"], Targets(program, set, "Builtin ref/Rank BuiltinCompare"));
        Assert.Equal(["Builtin (ref/Box, i32) BuiltinEquals"], Targets(program, set, "Fn equal [(ref/Box, i32)]"));
        Assert.Equal(
            set.Targets(Item(program, set, "Fn equal [(ref/Box, i32)]"))[0].Item,
            set.Targets(Item(program, set, "Fn differ [(ref/Box, i32)]"))[0].Item);
        Assert.Equal(["Builtin (ref/Box, i32) BuiltinEquals Operator"], Targets(program, set, "Fn same [Box]"));
        Assert.Equal(["Builtin ref/Box BuiltinEquals Operator"], Targets(program, set, "Builtin (ref/Box, i32) BuiltinEquals Operator"));
        Assert.Equal(["Fn equals"], Targets(program, set, "Builtin ref/Box BuiltinEquals Operator"));
        Assert.Equal(
            ["struct Box", "struct Rank", "struct Box"],
            new[] { "Builtin ref/Box BuiltinEquals", "Builtin ref/Rank BuiltinCompare", "Builtin ref/Box BuiltinEquals Operator" }
                .SelectMany(x => set.Targets(Item(program, set, x)).ToArray())
                .Select(x => $"{program.Body(set.Items[x.Item].BodyOrdinal).Key.Decl!.Scope.Owner}"));
        var template = set.Items[Item(program, set, "Builtin (ref/Box, i32) BuiltinEquals Operator")].Key;
        Assert.True(template.Type!.ContainsParameter && template.Body.Erased is not null, $"{template}");
    }

    // K 4.3, DECISIONS R5-M70: a Builtin item is keyed by its compiler function and the erased Self, so two built-in operations on one Self
    // (i32's addition and subtraction) are two items, each its operation's Contract's.
    [Fact]
    public void TwoBuiltinOperationsOnOneSelfAreTwoItems()
    {
        var (program, set) = Collect("func both<T>(left: ref/T, right: ref/i32) -> i32\n    T is Addable<i32>\n    T is Subtractable<i32>\n" +
            "    T.(Addable<i32>).Output is i32\n    T.(Subtractable<i32>).Output is i32\n    return left.added(right) + left.subtracted(right)\n" +
            "let five = 5\nrequire both(five, 2) == 10 else => $abort(\"both\")\n");
        Assert.Empty(program.Records(MirRecordClass.Collection));
        var shims = set.Targets(Item(program, set, "Fn both [i32]")).ToArray().Select(x => set.Items[x.Item]).ToArray();
        Assert.Equal(["Builtin i32 BuiltinArithmetic", "Builtin i32 BuiltinArithmetic"], shims.Select(x => Label(program, x)));
        Assert.Equal(["contract Addable", "contract Subtractable"], shims.Select(static x => $"{x.Key.Symbol!.Scope.Owner}"));
        Assert.Equal(2, shims.Select(x => set.Find(x.Key)).Distinct().Count());
    }

    // K 4.3 (DECISIONS R5-M126, its departure (i)): a shim item is represented by its Self and by the substitution of the call that first
    // admits it, so its requirement's signature in its instance (TyCtxt.Signature through TypeOf) is closed, also a binary arithmetic
    // requirement's, whose Rhs and Output its Self alone leaves open; a second call of one key keeps the item (fail-before: no representative,
    // added's right operand ref/Rhs and its result open).
    [Fact]
    public void AShimItemIsRepresentedByItsAdmittingCall()
    {
        var c = MirBuildTest.Compile(
            "func sum<T>(left: ref/T, right: ref/T) -> T\n    T is Addable<T>\n    T.(Addable<T>).Output is T\n    return left + right\n" +
            "func same<T>(left: ref/T, right: ref/T) -> bool\n    T is Equatable\n    return left == right\n" +
            "let a = 2\nlet b = 3\nrequire sum(a@ref, b@ref) == 5 and same(a@ref, a@ref) and not same(b@ref, a@ref) else => $abort(\"shims\")\n");
        var program = c.BuildMir();
        var collector = new InstanceCollector(c.Types, c.Layout);
        var set = collector.Run(program, 1);
        Assert.Empty(program.Records(MirRecordClass.Collection));
        var shims = Enumerable.Range(0, set.Items.Length).Where(x => set.Items[x].Key.Kind == MonoKind.Builtin).ToArray();
        var labels = shims.Select(x => Label(program, set.Items[x])).Order(StringComparer.Ordinal);
        Assert.Equal(["Builtin i32 BuiltinArithmetic", "Builtin i32 BuiltinEquals"], labels);
        foreach (var shim in shims)
        {
            var (function, representative) = (set.Items[shim].Key.Symbol!, set.Items[shim].Representative);
            Assert.Same(set.Items[shim].RepresentativeType, representative?.Self);
            _ = c.Types.Signature(function, null, int.MaxValue, out var count);
            var expected = TyCtxt.Contract(function).LibraryDeclaration == KimiDeclarationId.Equatable ? "bool" : "i32";
            var types = Enumerable.Range(-1, count + 1).Select(x => TyCtxt.Name(collector.TypeOf(shim, c.Types.Signature(function, null, x, out _)!)!));
            Assert.Equal([expected, "ref/i32", "ref/i32"], types);
        }
    }

    // PLAN G157 (4), G128; DECISIONS R7-M54 (R7-T1 c4; RQ12): a requirement call whose Self nests past Binding's storage bound in the
    // instance (Box^65<i32>, storage depth 65, and Box^80<i32>; no local of the body stores it) is its witness's instance, as the twin one
    // level below is: what a call runs does not depend on its Self's storage (fail-before: past the bound, Dispatch's Limit target, the
    // storage-nesting gap Unsupported_Kd at the call).
    [Theory]
    [InlineData(64)]
    [InlineData(65)]
    [InlineData(80)]
    public void ADeepSelfRunsItsWitnessAtTheRequirementCall(int depth)
    {
        var type = string.Concat(Enumerable.Repeat("Box<", depth)) + "i32" + new string('>', depth);
        var c = MirBuildTest.Compile(TagSource + $"require f<{type}>() == 1 else => $abort(\"tag\")\n");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var program = c.BuildMir();
        var set = new InstanceCollector(c.Types, c.Layout).Run(program, 1);
        Assert.Contains(set.Items.ToArray(), x => Label(program, x).StartsWith("Fn tag [", StringComparison.Ordinal));
        Assert.Empty(program.Records(MirRecordClass.Collection));
    }

    // R5-M61: a requirement call of a closed Self has a witness; none is a broken contract, InternalInvariant_Kd at the call. Binding never
    // gives one, so the test drops the Contract reference of measure's requirement call.
    [Fact]
    public void NoWitnessForAClosedSelfIsABrokenContract()
    {
        var c = MirBuildTest.Compile(TyCtxtTest.WitnessSource);
        var program = c.BuildMir();
        var measure = program.Bodies.ToArray().Single(static x => x.Key.Decl?.Name == "measure");
        var block = Enumerable.Range(0, measure.Blocks.Length).Single(x => measure.Blocks[x].Terminator.Callee.Kind == MirCalleeKind.Requirement);
        var call = measure.Blocks[block].Terminator;
        measure.Terminate(block, call with { Callee = call.Callee with { Contract = null } });
        var set = new InstanceCollector(c.Types, c.Layout).Run(program, 1);
        Assert.Equal([(DiagnosticCode.InternalInvariant_Kd, "x.area()")], program.Records(MirRecordClass.Collection).Select(x => (x.Code, c.SyntaxOf(x.Subject).ToString())));
        Assert.Empty(Targets(program, set, "Fn measure [Square]"));
    }

    // K 4.3: a type-driven item's representative is closed; an open one is a broken contract, InternalInvariant_Kd at its request. Binding
    // never gives one, so the test appends an erasure of an open function item to the top-level body in a new unreachable block, into a
    // Function Type (a parameter's) as the validator requires of an erasure's target.
    [Fact]
    public void AnOpenAdapterTypeIsABrokenContract()
    {
        var c = MirBuildTest.Compile("func pick<T>(value: T) -> T => value@move\nfunc hold<T>(value: T) -> i32\n    let item = pick<T>\n    return 1\n" +
            "func take(f: (i32) -> i32) => ()\nlet z = 1\n");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var program = c.BuildMir();
        var hold = program.Bodies.ToArray().Single(static x => x.Key.Decl?.Name == "hold");
        var open = hold.Consts.ToArray().Single(static x => x.Kind == MirConstKind.FnItem).Type;
        var top = program.Bodies.ToArray().Single(static x => x.Key.Decl is null && x.Source.Module == 0);
        var statement = top.Statements.ToArray().First(static x => x.Kind == MirStatementKind.Assign);
        var operand = top.AddOperand(MirOperand.Const(top.Const(new(MirConstKind.FnItem, open))));
        var block = top.AddBlock();
        var function = program.Bodies.ToArray().Single(static x => x.Key.Decl?.Name == "take").Locals[1].Type;
        top.Push(block, statement with { Rvalue = new(MirRvalueKind.Cast, (byte)MirCastKind.Erasure, Start: operand, Count: 1, Type: function) });
        top.Terminate(block, MirTerminator.Unreachable(statement.Source));
        var set = new InstanceCollector(c.Types, c.Layout).Run(program, 1);
        Assert.Equal([(DiagnosticCode.InternalInvariant_Kd, statement.Source.Syntax)], program.Records(MirRecordClass.Collection).Select(static x => (x.Code, x.Subject)));
        Assert.DoesNotContain(set.Items.ToArray(), static x => x.Key.Kind == MonoKind.ItemAdapter);
    }

    // K 4.5 row 10, SPEC 16.3.2 (S2-S4 X3): a Drop is its dropped Type's DropGlue item, whose targets are the glues of its direct parts that
    // need a drop, in destruction order: a struct's Fields last to first (an i32 Field none), then its base; a Tuple's elements in
    // decreasing index; an enum's Case payloads, each Case's last to first. A Type with nothing to destroy has no glue.
    [Fact]
    public void AGluesTargetsAreItsPartsInDestructionOrder()
    {
        var (program, set) = Collect("open struct Base\n    public var log: Array<u8> = []\n    public init() => ()\nstruct Triple: Base\n" +
            "    public var a: string = \"a\"\n    public var n: i32 = 0\n    public var b: Array<i32> = []\n" +
            "    public var c: (Array<bool>, string) = ([], \"c\")\n    public init() : base() => ()\n" +
            "enum Shape\n    Pair(string, Array<i32>)\n    Single(Array<bool>)\n    Empty\nstruct Plain\n    public var n: i32 = 1\n    public init() => ()\n" +
            "func use() -> ()\n    let t = Triple.init()\n    let s = Shape.Pair(\"a\", [1])\n    let p = Plain.init()\n    return\n");
        Assert.Empty(program.Records(MirRecordClass.Collection));
        Assert.Equal(["DropGlue (Array<bool>, string)", "DropGlue Array<i32>", "DropGlue string", "DropGlue Base"], Targets(program, set, "DropGlue Triple"));
        Assert.Equal(["DropGlue string", "DropGlue Array<bool>"], Targets(program, set, "DropGlue (Array<bool>, string)"));
        Assert.Equal(["DropGlue Array<u8>"], Targets(program, set, "DropGlue Base"));
        Assert.Equal(["DropGlue Array<i32>", "DropGlue string", "DropGlue Array<bool>"], Targets(program, set, "DropGlue Shape"));
        Assert.Contains("DropGlue Triple", Targets(program, set, "Fn use"));
        Assert.DoesNotContain(set.Items.ToArray(), x => Label(program, x) == "DropGlue Plain");
    }

    // PLAN G157 (6), K 4.5 "DropGlue" (X27; DECISIONS R5-M95): DropGlue.Level, which the collector targets and code generation writes from,
    // and MirTypes.Destruction, which drop elaboration and the effects walk, decompose a Type alike. Over a glue Type of each kind (a struct
    // with a base, its base, a Tuple, an enum, a struct that declares a drop, a nested generic struct, a fixed array, an Array, a Dictionary, a
    // Sealed rc handle and a Closure environment) the walk's direct descents are the parts in reverse, a struct's base last and an enum's Case
    // payloads each reversed; a struct that declares a drop and a handle are not descended, their part the destructor and the Sealed payload.
    // Each part's position names its component in the aggregate writer's numbering (a struct's base 0, its Fields after it).
    [Fact]
    public void DropGluePartsAgreeWithTheDestructionWalk()
    {
        var c = MirBuildTest.Compile("open struct Base\n    public var log: Array<u8> = []\n    public init() => ()\nstruct Triple: Base\n" +
            "    public var a: string = \"a\"\n    public var n: i32 = 0\n    public var b: Array<i32> = []\n" +
            "    public var c: (Array<bool>, string) = ([], \"c\")\n    public init() : base() => ()\n" +
            "enum Shape\n    Pair(string, Array<i32>)\n    Single(Array<bool>)\n    Empty\n" +
            "struct Res\n    public var s: string = \"s\"\n    public init() => ()\n    drop => ()\n" +
            "struct Holder<T>\n    public var value: T\n    public var n: i32 = 0\n    public init(value: T) => self.value = value@move\n" +
            "struct Leaf\n    public var name: string\n    public init(name: string) => self.name = name@move\n" +
            "func use(text: string) -> ()\n    let t = Triple.init()\n    let s = Shape.Pair(\"a\", [1])\n    let r = Res.init()\n" +
            "    let h = Holder<(string, Holder<string>)>.init((\"a\", Holder<string>.init(\"b\")))\n    let f: [2 of string] = [\"x\", \"y\"]\n" +
            "    let d: Dictionary<string, Array<i32>> = [:]\n    let o = Kimi.Intrinsics.makeRc(Leaf.init(\"o\"))\n" +
            "    let e = func [text@move] () -> i32 => 1\n    return\n");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var set = new InstanceCollector(c.Types, c.Layout).Run(c.BuildMir(), 1);
        var (parts, descents, names) = (new List<DropPart>(), new List<BoundType>(), new HashSet<string>());
        foreach (var type in set.Items.ToArray().Where(static x => x.Key.Kind == MonoKind.DropGlue).Select(static x => x.RepresentativeType!))
        {
            parts.Clear();
            descents.Clear();
            List<DropStep> steps = [];
            DropGlue.Level(c.Types, type, [], [], steps); // A glue function's level: Mir's level of an aggregate, the Backend's own parts.
            parts.AddRange(steps.Where(static x => x.Kind is MirDropStepKind.Whole or MirDropStepKind.Run).Select(static x => x.Part));
            var walk = new Descents(descents);
            _ = MirTypes.Destruction(c.Types, type, [], ref walk);
            Assert.Equal(Expected(c.Types, type, descents), parts.Select(static x => x.Type));
            Assert.All(parts, x => Assert.Same(Component(c.Types, type, x), x.Type));
            names.Add(TyCtxt.Name(type));
        }

        Assert.Subset(names, new HashSet<string>(["Triple", "Base", "(Array<bool>, string)", "Shape", "Res", "Holder<(string, Holder<string>)>",
            "[2 of string]", "Array<i32>", "Dictionary<string, Array<i32>>", "rc/Leaf", "closure () -> i32"]));
    }

    // K 4.5 "DropGlue", SPEC 16.3.2: a fixed array's glue destroys its elements through its element Type's glue, and a fixed array of
    // elements that need no drop has none, nor has one without an element (SPEC 4.1: it destroys nothing; R8-X1 U3), so no glue of Tok,
    // which only it holds, is requested (Tok's drop stays a checked body, as every nongeneric body is); a derived struct's glue ends with
    // its base's, which is the base's declared destructor alone, as a base without one ends with its Fields.
    [Fact]
    public void AFixedArraysAndADerivedStructsGluesEndWithTheirParts()
    {
        var (program, set) = Collect("open struct Res\n    public var id: i32\n    public init(id: i32) => self.id = id\n    drop => ()\n" +
            "struct Derived: Res\n    public var name: string = \"d\"\n    public var count: i32 = 0\n    public init() : base(1) => ()\n" +
            "struct Tok\n    public var n: i32 = 0\n    drop => ()\n" +
            "func use() -> ()\n    let f: [2 of string] = [\"x\", \"y\"]\n    let g: [2 of i32] = [1, 2]\n    let none: [0 of Tok] = []\n" +
            "    let d = Derived.init()\n    return\n");
        Assert.Empty(program.Records(MirRecordClass.Collection));
        Assert.Equal(["DropGlue string"], Targets(program, set, "DropGlue [2 of string]"));
        Assert.DoesNotContain(set.Items.ToArray(), x => Label(program, x) is "DropGlue [2 of i32]" or "DropGlue [0 of Tok]" or "DropGlue Tok");
        Assert.Equal(["DropGlue string", "DropGlue Res"], Targets(program, set, "DropGlue Derived"));
        Assert.Equal(["Fn drop"], Targets(program, set, "DropGlue Res"));
    }

    // SPEC 4.1, 8.15.3 (R8-X1 U3): a generic body's Drop of `[N of T]` targets, per instance, its closed Type's glue: none at N = 0, whose
    // array destroys nothing (hold<0, Tok>), the one-pass Run's glue at N = 1, which reaches Tok's glue and its drop (hold<1, Tok>). A
    // non-regular Type behind an array without an element (G<T>'s `[0 of rc/G<(T, T)>]`) has no glue item to grow, so no instance is
    // required past the generation limit (growlocal: no GenerationResourceLimit_Kd).
    [Fact]
    public void AnInstancesArrayWithoutAnElementRequestsNoGlue()
    {
        var (program, set) = Collect("struct Tok\n    public var n: i32 = 0\n    public init() => ()\n    drop => ()\n" +
            "struct G<T>\n    public var kids: [0 of rc/G<(T, T)>]\n    public init() => self.kids = []\n" +
            "func hold<length N, T>(a: [N of T]) => ()\nfunc use() -> ()\n    let empty: [0 of Tok] = []\n    let one: [1 of Tok] = [Tok.init()]\n" +
            "    hold(empty@move)\n    hold(one@move)\n    let k: [0 of rc/G<(i32, i32)>] = []\n    return\n");
        Assert.Empty(program.Records(MirRecordClass.Collection));
        var holds = Enumerable.Range(0, set.Items.Length).Where(x => Label(program, set.Items[x]).StartsWith("Fn hold", StringComparison.Ordinal));
        Assert.Equal(
            [string.Empty, "DropGlue [1 of Tok]"],
            holds.Select(x => string.Join(", ", set.Targets(x).ToArray().Select(t => Label(program, set.Items[t.Item])))).Order(StringComparer.Ordinal));
        Assert.DoesNotContain(
            set.Items.ToArray(), x => Label(program, x) is var label && (label == "DropGlue [0 of Tok]" || label.StartsWith("DropGlue G<", StringComparison.Ordinal)));
        Assert.Equal(["DropGlue Tok"], Targets(program, set, "DropGlue [1 of Tok]"));
        Assert.Equal(["Fn drop"], Targets(program, set, "DropGlue Tok"));
    }

    // PLAN G641 kind 4 (R3-U2a, R3-U2b), SPEC 16.3.2, 8.15.3: an Open Drop's site targets what its group destroys, in DropGlue.Destroyed's
    // order, the walk code generation writes it by, not the dropped Type's whole glue: a struct's Fields from the last (an i32 none), an
    // Open Field by its own rows (a Tuple's elements from the last), a Flag Field whole; a fixed array's elements from the last, each run
    // without a row through the element's glue, an Open element by its rows; an Open base by its rows after the Fields; an enum's Case
    // payload elements by their Case's rows (G220, design §0.2 (b), (d), DECISIONS R5-M100: on each arm's edge the other Case is vacuous,
    // so case 0's payload 0 and case 1's payload elide and only case 0's payload 1 is destroyed). An Elide row (the part moved out on
    // every path in partly, elements and based, or on its arm's edge in cases) destroys nothing and requests no glue; no whole glue is
    // requested.
    [Fact]
    public void AnOpenDropTargetsWhatItsGroupDestroysInWalkOrder()
    {
        var (program, set) = Collect("struct Pair\n    public var a: string\n    public var b: (string, Array<i32>)\n    public var n: i32\n" +
            "    public init(a: string, b: (string, Array<i32>), n: i32)\n        self.a = a@move\n        self.b = b@move\n        self.n = n\n" +
            "open struct Base\n    public var p: string\n    public var q: Array<i32>\n    protected init(p: string, q: Array<i32>)\n" +
            "        self.p = p@move\n        self.q = q@move\nstruct Leaf : Base\n    public var x: string\n" +
            "    public init(x: string, p: string, q: Array<i32>) : base(p@move, q@move)\n        self.x = x@move\n" +
            "enum Two\n    A(string, Array<i32>)\n    B(string)\n" +
            "func take(s: string) => ()\nfunc partly(c: bool, p: Pair)\n    if c => take(p.a@move)\n    take(p.b.0@move)\n" +
            "func elements(a: [3 of (string, string)])\n    take(a[1].0@move)\nfunc based(l: Leaf)\n    take(l.p@move)\n" +
            "func cases(t: Two)\n    match t@move\n        .A(let r, _) => take(r@move)\n        .B(let s) => take(s@move)\n");
        Assert.Empty(program.Records(MirRecordClass.Collection));
        string[] Glues(string label) => [.. Targets(program, set, label).Where(static x => x.StartsWith("DropGlue", StringComparison.Ordinal))];
        Assert.Equal(["DropGlue Array<i32>", "DropGlue string"], Glues("Fn partly"));
        Assert.Equal(["DropGlue (string, string)", "DropGlue string", "DropGlue (string, string)"], Glues("Fn elements"));
        Assert.Equal(["DropGlue string", "DropGlue Array<i32>"], Glues("Fn based"));
        Assert.Equal(["DropGlue Array<i32>"], Glues("Fn cases"));
        Assert.DoesNotContain(set.Items.ToArray(), x => Label(program, x) is "DropGlue Pair" or "DropGlue [3 of (string, string)]" or "DropGlue Two");
    }

    // K 4.5 "DropGlue", R4-M6b, SPEC 16.3.2: a struct that declares a drop is destroyed by its destructor alone, the Body of the struct's
    // instance (TyCtxt.Synthesized), which drops the struct's own Fields: one destructor item per instance of a generic struct, the root
    // for a closed one.
    [Fact]
    public void ADestructorIsItsStructsGlue()
    {
        var (program, set) = Collect("struct Holder<T>\n    public var value: T\n    public init(value: T) => self.value = value@move\n    drop => ()\n" +
            "struct Res\n    public var id: i32\n    public init(id: i32) => self.id = id\n    drop => ()\n" +
            "func use() -> ()\n    let h = Holder<i32>.init(1)\n    let g = Holder<string>.init(\"s\")\n    let r = Res.init(1)\n    return\n");
        Assert.Empty(program.Records(MirRecordClass.Collection));
        Assert.Equal(["Fn drop [Holder<i32>]"], Targets(program, set, "DropGlue Holder<i32>"));
        Assert.Equal(["Fn drop [Holder<string>]"], Targets(program, set, "DropGlue Holder<string>"));
        Assert.Equal(["Fn drop"], Targets(program, set, "DropGlue Res"));
        Assert.InRange(Item(program, set, "Fn drop"), 0, set.RootCount - 1);
        Assert.Empty(Targets(program, set, "Fn drop [Holder<i32>]"));
        Assert.Equal(["DropGlue string"], Targets(program, set, "Fn drop [Holder<string>]"));
    }

    // K 4.6 for destructors: a destructor that destroys a value of a growing instance of its struct stops when 16 destructor items of its
    // definition are on the chain, GenerationResourceLimit_Kd at the destroyed local in the destructor, a root-module site.
    [Fact]
    public void AGrowingDestructorStopsAtItsDrop()
    {
        var c = MirBuildTest.Compile("struct Grow<T>\n    public var value: Option<T>\n    public init(value: Option<T>) => self.value = value@move\n" +
            "    drop\n        let next = Grow<(T,)>.init(.None)\nfunc use() -> ()\n    let g = Grow<i32>.init(.None)\n    return\n");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var program = c.BuildMir();
        var set = new InstanceCollector(c.Types, c.Layout).Run(program, 1);
        Assert.Equal(16, set.Items.ToArray().Count(x => Label(program, x).StartsWith("Fn drop [", StringComparison.Ordinal)));
        Assert.Equal(
            [(DiagnosticCode.GenerationResourceLimit_Kd, "let next = Grow<(T,)>.init(.None)")],
            program.Records(MirRecordClass.Collection).Select(x => (x.Code, c.SyntaxOf(x.Subject).ToString())));
    }

    // K 4.5 "DropGlue", SPEC 16.3.3: an owning handle's glue destroys a Sealed payload through the payload's glue; an open payload is destroyed
    // as its actual Type, which the object descriptor's finalizer runs (K8), so that glue has no target.
    [Fact]
    public void AHandlesGlueDestroysASealedPayload()
    {
        var (program, set) = Collect("struct Leaf\n    public var name: string\n    public init(name: string) => self.name = name@move\nopen struct Node\n" +
            "    public var name: string\n    public init(name: string) => self.name = name@move\nfunc use() -> ()\n" +
            "    let a = Kimi.Intrinsics.makeRc(Leaf.init(\"a\"))\n    let b = Kimi.Intrinsics.makeArc(Leaf.init(\"b\"))\n" +
            "    let c = Kimi.Intrinsics.makeRc(Node.init(\"c\"))\n    return\n");
        Assert.Equal(["DropGlue Leaf"], Targets(program, set, "DropGlue rc/Leaf"));
        Assert.Equal(["DropGlue Leaf"], Targets(program, set, "DropGlue arc/Leaf"));
        Assert.Empty(Targets(program, set, "DropGlue rc/Node"));
    }

    // DECISIONS R5-M60 (amended by U11), K 4.5 "DropGlue": an owning handle's glue is keyed by its release, the counting and the payload's
    // glue or the descriptor's finalizer: Sealed payloads without a drop share one glue per counting whatever their size, open payloads
    // (the finalizer's) one apart from them, with or without a drop, and a Sealed payload with a drop keeps its own.
    [Fact]
    public void HandleGluesShareTheirRelease()
    {
        var (program, set) = Collect("struct Small\n    public var a: i32\n    public init(a: i32) => self.a = a\nstruct Large\n" +
            "    public var a: i64\n    public init(a: i64) => self.a = a\nstruct Leaf\n    public var name: string\n" +
            "    public init(name: string) => self.name = name@move\nopen struct Node\n    public var a: i32\n    public init(a: i32) => self.a = a\n" +
            "open struct Twig\n    public var name: string\n    public init(name: string) => self.name = name@move\nfunc use() -> ()\n" +
            "    let a = Kimi.Intrinsics.makeRc(Small.init(1))\n    let b = Kimi.Intrinsics.makeRc(Large.init(2))\n" +
            "    let c = Kimi.Intrinsics.makeArc(Small.init(3))\n    let d = Kimi.Intrinsics.makeRc(Leaf.init(\"d\"))\n" +
            "    let e = Kimi.Intrinsics.makeRc(Node.init(4))\n    let f = Kimi.Intrinsics.makeRc(Twig.init(\"f\"))\n    return\n");
        var handles = set.Items.ToArray().Where(static x => x.Key.Kind == MonoKind.DropGlue && x.RepresentativeType!.HandleMode is not null);
        // Requested last local first; a shared item's label names its first requester: rc/Twig for rc/Node, rc/Large for rc/Small.
        Assert.Equal(
            ["DropGlue rc/Twig", "DropGlue rc/Leaf", "DropGlue arc/Small", "DropGlue rc/Large"], handles.Select(x => Label(program, x)));
        Assert.Empty(Targets(program, set, "DropGlue rc/Twig"));
        Assert.Equal(["DropGlue Leaf"], Targets(program, set, "DropGlue rc/Leaf"));
        Assert.Empty(Targets(program, set, "DropGlue rc/Large"));
    }

    // K 4.5 "DropGlue" (X23), rows 10 and 13: a Closure environment's glue destroys its captures last to first, and the Closure's erasure
    // targets the environment's glue after its body; a Function value's glue has no target, since its environment's destruction is erased.
    [Fact]
    public void AClosuresGlueDestroysItsCapturesLastToFirst()
    {
        var (program, set) = Collect("func capture(text: string, names: Array<i32>) -> i32\n    let f = func [text@move, names@move] () -> i32 => 1\n" +
            "    let e: () -> i32 = f@move\n    return e()\n");
        Assert.Equal(["Closure capture", "DropGlue closure () -> i32"], Targets(program, set, "ClosureErasure closure () -> i32"));
        Assert.Equal(["DropGlue Array<i32>", "DropGlue string"], Targets(program, set, "DropGlue closure () -> i32"));
        Assert.Empty(Targets(program, set, "DropGlue () -> i32"));
    }

    // DECISIONS R5-M60 (amended by G372): a Function value's glue calls its table's drop entry and reads only the Function value layout,
    // one row for every Function Type, so one glue serves every signature; a Closure environment's glue, of its captures, stays its own.
    [Fact]
    public void FunctionValueGluesShareOneGlue()
    {
        var (program, set) = Collect("func one(x: i32) -> i32 => x\nfunc two(x: i64) -> i32 => 2\nfunc use(text: string) -> i32\n" +
            "    let a: (i32) -> i32 = one\n    let b: (i64) -> i32 = two\n    let c = func [text@move] () -> i32 => 1\n" +
            "    let d: () -> i32 = c@move\n    return a(1) + b(2) + d()\n");
        var functions = set.Items.ToArray().Where(static x => x.Key.Kind == MonoKind.DropGlue && x.RepresentativeType!.Kind == BoundTypeKind.Function);
        Assert.Equal(["DropGlue () -> i32"], functions.Select(x => Label(program, x))); // Requested last local first: its first requester.
        Assert.Empty(Targets(program, set, "DropGlue () -> i32"));
        Assert.Equal(["DropGlue string"], Targets(program, set, "DropGlue closure () -> i32"));
    }

    // SPEC 8.10 (DECISIONS R5-M102): an owner Callable call whose callee borrows its environment destroys the operand after the call, so the
    // operand Type's glue is the call's second target, after the body; a common Function value, whose entries borrow, has the glue as its one
    // target; a Consuming body destroys it itself, and a call through a borrow transfers nothing, so neither has one.
    [Fact]
    public void AnOwnerCallOfABorrowingCalleeTargetsItsOperandsGlue()
    {
        var (program, set) = Collect("func invoke<F>(action: F) -> i32\n    F is Callable<owner, () -> i32>\n    return action@move()\n" +
            "func lend<F>(action: ref/F) -> i32\n    F is Callable<() -> i32>\n    return action()\nfunc take(s: string) -> i32 => 2\n" +
            "func host(a: string, b: string, c: string) -> i32\n    let shared = func [a@move] () -> i32 => 1\n" +
            "    let consuming = func [b@move] () -> i32 => take(b@move)\n    let lent = func [c@move] () -> i32 => 3\n" +
            "    return invoke(shared@move) + invoke(consuming@move) + lend(lent@ref)\nfunc erased(f: () -> i32) -> i32 => invoke(f@move)\n");
        var calls = Enumerable.Range(0, set.Items.Length).Where(x => Label(program, set.Items[x]).StartsWith("Fn invoke", StringComparison.Ordinal) ||
            Label(program, set.Items[x]).StartsWith("Fn lend", StringComparison.Ordinal)).Select(x => AtValueCall(x)).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(["Closure host", "Closure host", "Closure host|DropGlue closure () -> i32", "DropGlue () -> i32"], calls);

        // The labels of an item's targets at its one Value call, joined.
        string AtValueCall(int item)
        {
            var body = program.Body(set.Items[item].BodyOrdinal);
            var block = Enumerable.Range(0, body.Blocks.Length)
                .Single(x => body.Blocks[x].Terminator is { Kind: MirTerminatorKind.Call, Callee.Kind: MirCalleeKind.Value });
            return string.Join("|", set.Targets(item).ToArray().Where(x => x.At == new MirLocation(block, body.Blocks[block].Count))
                .Select(x => Label(program, set.Items[x.Item])));
        }
    }

    // K 4.5 "DropGlue" (DECISIONS R8-M5, R8-K1c): an Array's glue targets the destroyArray instance, whose body reaches the glues of its
    // element Types that need a drop; a Dictionary's the destroyDictionary instance, whose body reaches the entries' glues (their
    // destroyDictionaryEntries).
    [Fact]
    public void ACollectionsGlueDestroysItsElements()
    {
        var (program, set) = Collect("func use() -> ()\n    let names: Array<string> = []\n    let counts: Array<i32> = []\n" +
            "    let table: Dictionary<string, Array<i32>> = [:]\n    return\n");
        Assert.Equal(["library Fn destroyArray in group Storage [string]"], Targets(program, set, "DropGlue Array<string>"));
        Assert.Contains("DropGlue string", Targets(program, set, "library Fn destroyArray in group Storage [string]"));
        Assert.DoesNotContain(Targets(program, set, "library Fn destroyArray in group Storage [i32]"), static x => x.StartsWith("DropGlue", StringComparison.Ordinal));
        const string Destroy = "library Fn destroyDictionary in group Storage [string, Array<i32>]";
        Assert.Equal([Destroy], Targets(program, set, "DropGlue Dictionary<string, Array<i32>>"));
        Assert.Contains(Calls(program, set, Destroy), static x => x.StartsWith("library Fn destroyDictionaryEntries", StringComparison.Ordinal));
    }

    // G157 (6), SPEC 4.9.7, 16.3.2 (DECISIONS R8-K1c): a Dictionary's glue targets exactly one body: destroyDictionary over its entry Types
    // when an entry may need a drop, else releaseDictionary, which visits no entry; a value or a key that needs one is enough.
    [Theory]
    [InlineData("i32, Res", true)]
    [InlineData("string, i32", true)]
    [InlineData("i32, i64", false)]
    public void ADictionarysGlueTargetsItsDestructionBody(string entry, bool destroys)
    {
        var (program, set) = Collect("struct Res\n    public let id: i32\n    public init(id: i32) => self.id = id\n    drop => ()\n" +
            $"func d(values: Dictionary<{entry}>) => ()\n");
        Assert.Empty(program.Records(MirRecordClass.Collection));
        var glue = Targets(program, set, $"DropGlue Dictionary<{entry}>");
        Assert.Equal([destroys ? $"library Fn destroyDictionary in group Storage [{entry}]" : "library Fn releaseDictionary in group Storage"], glue);
    }

    // K 4.3, 4.5 rows 2 and 11, X4, F2c (DECISIONS R5-M124, R8-K1b-2): placeEntry is a DictionaryStorage body, one instance per K and V,
    // each calling append's one item; a Dictionary from none targets the body of the
    // function the Dictionary runtime declares for construction, initialize; neither append nor initialize instantiates, so each has one
    // item.
    [Fact]
    public void PlaceEntryAndADictionaryFromNoneTargetTheirDeclaredBodies()
    {
        var (program, set) = Collect(DictionaryKey + "func put(d: uniq/Dictionary<Key, i64>)\n    _ = d.tryInsert(Key.init(1), 2)\n" +
            "func text(d: uniq/Dictionary<Key, string>)\n    _ = d.tryInsert(Key.init(1), \"a\")\n" +
            "func make() -> Dictionary<Key, i64> => [:]\n");
        Assert.Empty(program.Records(MirRecordClass.Collection));
        const string Append = "library Fn append in group DictionaryStorage";
        Assert.Contains(Append, Calls(program, set, "library Fn placeEntry in group DictionaryStorage [DictionaryStorage, Key, i64]"));
        Assert.Contains(Append, Calls(program, set, "library Fn placeEntry in group DictionaryStorage [DictionaryStorage, Key, string]"));
        Assert.Equal(["library Fn initialize in group DictionaryStorage"], Calls(program, set, "Fn make"));
        Assert.Single(set.Items.ToArray(), x => Label(program, x) == Append);
    }

    // K 4.8, S2-S4 X34: a collection's own layout is its handle words, but its glue lays out its element Types, also those that need no drop,
    // whose verdicts join the glue item's: a C-layout element storing a zero-sized Field is InvalidCLayout_Kd at each request of the glue,
    // an empty local's declaration (written or inferred alike; Binding reports none, DECISIONS R4-M134 Q8), and a limit element the erased
    // Type's one Resource record in the declaration, at its least request (DECISIONS R5-M171), not the first in drop order; such a glue has
    // no item. Records by code and the subject's first line, in record order.
    [Theory]
    [InlineData(
        "func use() -> ()\n    let a: Array<P<()>> = []\n    let b: Array<P<()>> = []\n    return\n",
        "InvalidCLayout_Kd let b: Array<P<()>> = []|InvalidCLayout_Kd let a: Array<P<()>> = []")]
    [InlineData("func g<T>(value: T) -> i32\n    let a: Array<P<T>> = []\n    return 0\nlet r = g(())\n", "InvalidCLayout_Kd let a: Array<P<T>> = []")]
    [InlineData("func g<T>(value: T) -> i32\n    let a: Array<P<T>> = []\n    return 0\nlet r = g(1)\n", "")]
    [InlineData(
        "func use() -> ()\n    let a: Array<[2147483648 of u8]> = []\n    let b: Array<[2147483648 of u8]> = []\n    return\n",
        "GenerationResourceLimit_Kd let a: Array<[2147483648 of u8]> = []")]
    public void ACollectionsGlueLaysOutItsElements(string uses, string records)
    {
        var c = MirBuildTest.Compile(CLayoutP + uses);
        var program = c.BuildMir();
        var set = new InstanceCollector(c.Types, c.Layout).Run(program, 1);
        Assert.Equal(records, string.Join("|", program.Records(MirRecordClass.Collection).Select(x => $"{x.Code} {c.SyntaxOf(x.Subject).ToString().Split('\n')[0]}")));
        Assert.Equal(records.Length == 0, set.Items.ToArray().Any(x => Label(program, x).StartsWith("DropGlue Array<", StringComparison.Ordinal)));
    }

    // K 4.5 row 7: a static's access is its initializer's StaticInit body (MirProgram.StaticInit), a root in the root module, also from an
    // instance; a static of a generic container's group has no instance key (X33 (a): generic storage keys are P42's), so its accesses admit
    // nothing and its declaration is the static-storage gap once (DECISIONS R5-M82, superseding R5-M60's record at each access), which the
    // old path accepted for this immutable scalar until H10b deleted it (an R5-M18 (e) row).
    [Fact]
    public void AStaticAccessIsItsInitializer()
    {
        var c = MirBuildTest.Compile("struct Cache<T>\n    public group Statistics\n        public let count: i32 = 0\n" +
            "group Registry\n    public let total: i32 = 5\nfunc use() -> i32 => Cache<i32>.Statistics.count + Registry.total\n" +
            "func read<T>() -> i32 => Cache<T>.Statistics.count + Registry.total\nlet n = read<bool>()\n");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var program = c.BuildMir();
        var set = new InstanceCollector(c.Types, c.Layout).Run(program, 1);
        Assert.Equal(["StaticInit total"], Targets(program, set, "Fn use"));
        Assert.Equal(["StaticInit total"], Targets(program, set, "Fn read [bool]"));
        Assert.InRange(Item(program, set, "StaticInit total"), 0, set.RootCount - 1);
        Assert.Equal([(DiagnosticCode.Unsupported_Kd, "public let count: i32 = 0")], program.Records(MirRecordClass.Collection).Select(x => (x.Code, c.SyntaxOf(x.Subject).ToString())));
    }

    // DECISIONS R5-M82: a root-module static of storage P42 has not brought (a var, a Type that is not a scalar, a static of a generic
    // container's group, a literal one included) is the capability table's static-storage gap, Unsupported_Kd at its declaration, whether or
    // not anything reads it (K11 generates only what an output requires); an immutable scalar of a closed group is none, also one with a
    // first-access initializer.
    [Theory]
    [InlineData("group State\n    public var counter: i32 = 0\nlet x = 1\n", "public var counter: i32 = 0")]
    [InlineData("group State\n    public var counter: i32 = 0\nlet x = State.counter\n", "public var counter: i32 = 0")]
    [InlineData("group State\n    public let pair: (i32, i32) = (1, 2)\nlet x = 1\n", "public let pair: (i32, i32) = (1, 2)")]
    [InlineData("group State\n    public let counter: i32 = 0\nlet x = State.counter\n", null)]
    [InlineData("group State\n    public let counter: i32 = 0\nlet x = 1\n", null)]
    [InlineData("group State\n    public let counter: i32 = State.start()\n    public func start() -> i32 => 3\nlet x = State.counter\n", null)]
    [InlineData("struct Cache<T>\n    public group Statistics\n        public let count: i32 = 0\nlet x = 1\n", "public let count: i32 = 0")]
    public void UnsupportedStaticStorageIsAGapAtItsDeclaration(string source, string? declaration)
    {
        var c = MirBuildTest.Compile(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var set = new InstanceCollector(c.Types, c.Layout).Run(c.BuildMir(), 1);
        Assert.Equal(
            declaration is null ? [] : [(DiagnosticCode.Unsupported_Kd, declaration)],
            c.BuildMir().Records(MirRecordClass.Collection).Select(x => (x.Code, c.SyntaxOf(x.Subject).ToString())));
    }

    // K 4.8, IMPL 21.3.2, DECISIONS R5-M44, R5-M171: a by-value use whose Type passes a layout limit is GenerationResourceLimit_Kd at the
    // Type's least use in its declaration: a parameter (at its Type occurrence, SPEC 8.15.3), a generic instance's intrinsic Type argument, a Closure local
    // whose environment holds the Type (its erasure then has no adapter item); a struct whose storage Binding rejected derives from Binding's
    // error and Option<Never> is laid out (X31), neither with a record; a Field initializer's instance in its constructor's body and in a
    // constructorless layer's body, which is checked only (DECISIONS R7-M115, the owner's (a2)). Subjects by their first line.
    [Theory]
    [InlineData("func f(value: [2147483648 of u8]) -> i32 => 1\n", "[2147483648 of u8]")]
    [InlineData("func f(value: [2147483648 of ()]) -> i32 => 1\n", "[2147483648 of ()]")]
    [InlineData("func make<T>() -> raw/T => Raw.allocate<T>(0)\nlet p = make<[2147483648 of u8]>()\nunsafe => Raw.release(p)\n", "Raw.allocate<T>(0)")]
    [InlineData(LayerLimit + "    public init(p: ref/i32 during a) => self.p = p\npublic func main() => ()\n", "Raw.allocate<T>(0)")] // g_ctor
    [InlineData(LayerLimit + "public func main() => ()\n", "Raw.allocate<T>(0)")] // g_noctor: the layer body, a checked-only root (the owner's (a2))
    [InlineData(
        "func host(big: [1073741824 of i32]) -> i32\n    let f = func [big] () -> i32 => 1\n    let e: () -> i32 = f\n    return e()\n",
        "[1073741824 of i32]|let f = func [big]() -> i32 => 1")]
    [InlineData("struct A\n    let b: B\nstruct B\n    let a: A\nfunc f(a: A) -> i32 => 1\n", "")]
    [InlineData("let a: Option<Never> = .None\n", "")]
    public void ALayoutLimitIsARecordAtItsTypesFirstUse(string source, string subjects)
    {
        var c = MirBuildTest.Compile(source);
        var program = c.BuildMir();
        var set = new InstanceCollector(c.Types, c.Layout).Run(program, 1);
        var expected = subjects.Length == 0 ? [] : subjects.Split('|').Select(static x => (DiagnosticCode.GenerationResourceLimit_Kd, x)).ToArray();
        Assert.Equal(expected, program.Records(MirRecordClass.Collection).Select(x => (x.Code, c.SyntaxOf(x.Subject).ToString().Split('\n')[0])));
        Assert.DoesNotContain(set.Items.ToArray(), static x => x.Key.Kind == MonoKind.ClosureErasure);
    }

    // DECISIONS R5-M44 (P7c's Q6, R5-M6): the depth bound counts placed levels (R5-M37) for a struct chain and a one-component Tuple chain,
    // read down to the scalar leaf, at 64 and 65 levels; the height-64 difference R5-M37 anticipated does not arise. Code generation, which
    // reads Layout's verdicts, agrees: it generates the 64-level program check accepts, and check rejects the 65-level one before it
    // (DECISIONS R5-M156; R5-M73's half on the old generator moved to MIR code generation at G4, R5-M160).
    [Theory]
    [InlineData("Struct", 64, false)]
    [InlineData("Struct", 65, true)]
    [InlineData("Tuple", 64, false)]
    [InlineData("Tuple", 65, true)]
    public void TheDepthLimitCountsPlacedLevels(string shape, int height, bool limited)
    {
        var source = new System.Text.StringBuilder();
        string type;
        if (shape == "Struct")
        {
            source.Append("struct S1\n    public let v: i32\n");
            for (var i = 2; i <= height; i++)
            {
                source.Append("struct S").Append(i).Append("\n    public let v: S").Append(i - 1).Append('\n');
            }

            type = "S" + height.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        else
        {
            type = new string('(', height) + "i32" + string.Concat(Enumerable.Repeat(",)", height));
        }

        var leaf = string.Concat(Enumerable.Repeat(shape == "Struct" ? ".v" : ".0", height));
        source.Append("func f(value: ").Append(type).Append(") -> i32 => value").Append(leaf).Append("\nConsole.writeLine(\"deep\")\n");
        var c = MirBuildTest.Compile(source.ToString());
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var set = new InstanceCollector(c.Types, c.Layout).Run(c.BuildMir(), 1);
        var records = c.BuildMir().Records(MirRecordClass.Collection).Select(x => (x.Code, c.SyntaxOf(x.Subject).ToString().Split('\n')[0]));
        Assert.Equal(limited ? [(DiagnosticCode.GenerationResourceLimit_Kd, type)] : [], records);
        if (!limited)
        {
            var generated = MinimalEmissionTest.Analyze(source.ToString());
            Assert.True(generated.Generate(TextWriter.Null), MinimalEmissionTest.Describe(generated));
        }
    }

    // K 4.7, IMPL 21.3.3, DECISIONS R5-M53: Binding refuses a closed 128-bit division, remainder (compound forms included) or float
    // conversion at the node, which MIR builds as an Opaque value, so the definition-stage check (A3b) does not repeat its record; a direct
    // literal conversion is a constant and no record at all.
    [Theory]
    [InlineData("let x: i128 = 10\nlet y = x / 3\n", "x / 3")]
    [InlineData("var x: i128 = 10\nx /= 3\n", "x /= 3")]
    [InlineData("var x: u128 = 10\nx %= 3\n", "x %= 3")]
    [InlineData("let x: i128 = 1\nlet y = x@f64\n", "x@f64")]
    [InlineData("let x: f64 = 3.9\nlet y = x@i128\n", "x@i128")]
    [InlineData("let a = 170141183460469231731687303715884105727@f64\nlet c = 3.5e10@i128\n", null)]
    public void BindingsRefusalsAreNotRepeated(string source, string? refused)
    {
        var c = MirBuildTest.Compile(source);
        Assert.Equal(refused is null ? [] : [(DiagnosticCode.Unsupported_Kd, refused)], c.Binding.Issues.Select(static x => (x.Code, x.Node.ToString())));
        var program = c.BuildMir();
        Assert.Empty(program.Findings); // A body with a finding is no template, so the check would not run in it (DECISIONS R5-M183).
        var set = new InstanceCollector(c.Types, c.Layout).Run(program, 1);
        Assert.NotEqual(0, set.Items.Length);
        Assert.Empty(program.Records(MirRecordClass.Collection));
    }

    // A3b (R4-M8): once Binding's gate is gone (H7), a closed operation of the table is Unsupported_Kd at its own location, in any block,
    // an unreachable one included, and its supported twin is none; an operation whose Types depend on slots is left to the instance stage.
    // The tests append the operation, rebuilt from an addition the program has, in a new unreachable block of the top-level body.
    [Theory]
    [InlineData("let x: i128 = 10\nlet y = x + 3\n", "Div", true)]
    [InlineData("let x: u128 = 10\nlet y = x + 3\n", "Rem", true)]
    [InlineData("let x: i64 = 10\nlet y = x + 3\n", "Div", false)]
    [InlineData("let x: i128 = 10\nlet y = x + 3\n", "f64", true)]
    [InlineData("let x: f32 = 1.5\nlet y = x + 1.0\n", "i128", true)]
    [InlineData("let x: i64 = 10\nlet y = x + 3\n", "f64", false)]
    public void AClosedOperationOfTheTableIsAGapAtItsLocation(string source, string form, bool gap)
    {
        var c = MirBuildTest.Compile(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var program = c.BuildMir();
        var top = program.Bodies.ToArray().Single(static x => x.Key.Decl is null && x.Source.Module == 0);
        var add = top.Statements.ToArray().Single(static x => x.Rvalue is { Kind: MirRvalueKind.BinaryOp, Op: (byte)MirBinaryOp.Add });
        var rvalue = form is "Div" or "Rem"
            ? add.Rvalue with { Op = (byte)(form == "Div" ? MirBinaryOp.Div : MirBinaryOp.Rem) }
            : new MirRvalue(MirRvalueKind.Cast, (byte)MirCastKind.Numeric, Start: add.Rvalue.Start, Count: 1, Type: BoundType.Primitives[form]);
        var block = top.AddBlock();
        top.Push(block, add with { Rvalue = rvalue });
        top.Terminate(block, MirTerminator.Unreachable(add.Source));
        var set = new InstanceCollector(c.Types, c.Layout).Run(program, 1);
        Assert.Equal(gap ? [(DiagnosticCode.Unsupported_Kd, add.Source.Syntax)] : [], program.Records(MirRecordClass.Collection).Select(static x => (x.Code, x.Subject)));
    }

    // PLAN G950 (the Back's C-378 (2); design §R1.4's M3 with a record, G950-0's review N1): A3b is judged work, run in the root loop every
    // version and never kept with a library body's template: under the library's root range, one collector over two versions records a
    // closed operation of the table seeded into a library body after each build (an i128 division of a new local in a new unreachable
    // block, as above) in each version, at its location, once.
    [Fact]
    public void TheLibraryRangeChecksALibraryBodyInEveryVersion()
    {
        var c = Compilation.CreateForTest();
        var (builder, analysis, collector) = (new MirBuilder(c), new MirAnalysis(c.Types), new InstanceCollector(c.Types, c.Layout));
        var wide = BoundType.Primitives["i128"];
        for (var version = 1; version <= 2; version++)
        {
            Assert.True(c.Bind().IsComplete, string.Join('\n', c.Binding.Issues));
            var program = analysis.Run(builder.Build(SyntaxTable.LibraryModule + 1), 1); // The collector replays stepped bodies (PLAN G951).
            var body = program.LibraryBodies[0];
            var source = body.Blocks[0].Terminator.Source;
            var operand = MirOperand.Copy(new(body.AddLocal(c.Types, new(wide, MirLocalKind.Temp, source)))); // A stored body interns nothing.
            var first = body.AddOperand(operand);
            _ = body.AddOperand(operand);
            var block = body.AddBlock();
            body.Push(block, MirStatement.Assign(new(0), new(MirRvalueKind.BinaryOp, (byte)MirBinaryOp.Div, Start: first, Count: 2, Type: wide), source));
            body.Terminate(block, MirTerminator.Unreachable(source));
            _ = collector.Run(program, SyntaxTable.LibraryModule + 1);
            Assert.Equal([(version, DiagnosticCode.Unsupported_Kd, body.Subject(source))], program.Records(MirRecordClass.Collection).Select(x => (version, x.Code, x.Subject)));
        }
    }

    // K 4.7: an operation whose Types depend on slots is no definition-stage record; without an instance it has none.
    [Fact]
    public void AnOpenOperationIsNoDefinitionStageRecord()
    {
        var c = MirBuildTest.Compile("func half<T>(value: T) -> T\n    T is PrimitiveInteger\n    return value / 2\nfunc keep() -> i32 => 1\n");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var program = c.BuildMir();
        Assert.Empty(program.Findings); // A body with a finding is no template, so the check would not run in it (DECISIONS R5-M183).
        var set = new InstanceCollector(c.Types, c.Layout).Run(program, 1);
        Assert.NotEqual(0, set.Items.Length);
        Assert.Empty(program.Records(MirRecordClass.Collection));
    }

    // K 4.7 instance stage, IMPL 21.3.3, DECISIONS R5-M54: an operation whose Types depend on slots is checked in each instance of the
    // checked set; a division or remainder of an i128 or u128 instance is Unsupported_Kd at its own location in the generic body, once
    // however many instances or forwarding calls reach it, also after a return; the i64 instance has none; independent operations keep their
    // own locations.
    [Theory]
    [InlineData("    return value / 2\n", "let result = half(10@i128)\n", "value / 2")]
    [InlineData("    return value % 2\n", "let result = half(10@u128)\nlet other = half(20@i128)\n", "value % 2")]
    [InlineData("    return value / 2\n", "func forward<T>(value: T) -> T\n    T is PrimitiveInteger\n    return half(value)\nlet result = forward(10@i128)\n", "value / 2")]
    [InlineData("    return value\n    return value / 2\n", "let result = half(10@i128)\n", "value / 2")]
    [InlineData("    let first = value / 2\n    return value % 2\n", "let result = half(10@i128)\n", "value / 2|value % 2")]
    [InlineData("    return value / 2\n", "let result = half(10@i64)\n", "")]
    public void AnInstanceOperationOfTheTableIsAGapAtItsLocation(string body, string uses, string refused)
    {
        var c = MirBuildTest.Compile("func half<T>(value: T) -> T\n    T is PrimitiveInteger\n" + body + uses);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var set = new InstanceCollector(c.Types, c.Layout).Run(c.BuildMir(), 1);
        var expected = refused.Length == 0 ? [] : refused.Split('|').Select(static x => (DiagnosticCode.Unsupported_Kd, x)).ToArray();
        Assert.Equal(expected, c.BuildMir().Records(MirRecordClass.Collection).Select(x => (x.Code, c.SyntaxOf(x.Subject).ToString())));
    }

    // K 4.7 instance stage, IMPL 21.3.3 (DECISIONS R5-M54, R5-M126): an arithmetic shim's operation, its Contract's MIR operator
    // (MirTypes.ArithmeticOperation) on its Self, is checked at each site that requests the shim, in Requirement's refusal decision: a
    // division or remainder of an i128, u128 or Wrapping<u128> Self is Unsupported_Kd at the requesting site (K 4.9), also when only an
    // unused function reaches it. Two sites requesting one key are two records, as two statements' divisions are: a requirement call and an
    // operator; a function item's formation and its call (SPEC 23.1.2 leaves a dependent failure's report implementation-defined); one site
    // in two instances is one (fail-before: once per item, at its first site). A refused edge admits no item, so a gap key has none; an
    // addition of i128 and a division of i64 have no record and their shim is admitted.
    [Theory]
    [InlineData(ShimQuotient + "func unused(a: ref/i128, b: ref/i128) -> i128 => quotient(a, b)\n", "left.divided(right)")]
    [InlineData(
        "func rest<T>(left: ref/T, right: ref/T) -> T\n    T is RemainderProvider<T>\n    T.(RemainderProvider<T>).Output is T\n    return left % right\n" +
        "let a: u128 = 7\nlet b: u128 = 2\nlet r = rest(a@ref, b@ref)\n",
        "left % right")]
    [InlineData(ShimQuotient + "let a: Wrapping<u128> = 7\nlet r = quotient(a@ref, a@ref)\n", "left.divided(right)")]
    [InlineData(ShimQuotient + ShimHalf + "func unused(a: ref/i128, b: ref/i128) -> i128 => quotient(a, b) + half(a, b)\n", "left.divided(right)|value / two")]
    [InlineData(ShimItem + "func unused(a: ref/i128, b: ref/i128) -> i128 => viaItem(a, b)\n", "T.divided|operation(left, right)")]
    [InlineData(
        ShimQuotient + ShimItem + "func unused(a: ref/i128, b: ref/i128) -> i128 => quotient(a, b) + viaItem(a, b)\n",
        "left.divided(right)|T.divided|operation(left, right)")]
    [InlineData(ShimTagged + "func unused(a: ref/i128, b: ref/i128) -> i128 => tagged(a, b, 1) + tagged(a, b, true)\n", "left.divided(right)")]
    [InlineData(
        "func third<T>(value: T) -> T\n    T is PrimitiveInteger\n    return value / 3\nfunc fifth<T>(value: T) -> T\n    T is PrimitiveInteger\n" +
        "    return value / 5\nfunc unused(a: i128) -> i128 => third(a) + fifth(a)\n",
        "value / 3|value / 5")]
    [InlineData(
        "func sum<T>(left: ref/T, right: ref/T) -> T\n    T is Addable<T>\n    T.(Addable<T>).Output is T\n    return left.added(right)\n" +
        "func unused(a: ref/i128, b: ref/i128) -> i128 => sum(a, b)\n",
        "")]
    [InlineData(ShimQuotient + ShimHalf + "func unused(a: ref/i64, b: ref/i64) -> i64 => quotient(a, b) + half(a, b)\n", "")]
    public void AnArithmeticShimsOperationOfTheTableIsAGapAtEachRequestingSite(string source, string refused)
    {
        var c = MirBuildTest.Compile(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var set = new InstanceCollector(c.Types, c.Layout).Run(c.BuildMir(), 1);
        var expected = refused.Length == 0 ? [] : refused.Split('|').Select(static x => (DiagnosticCode.Unsupported_Kd, x)).Order().ToArray();
        Assert.Equal(expected, c.BuildMir().Records(MirRecordClass.Collection).Select(x => (x.Code, c.SyntaxOf(x.Subject).ToString())).Order());
        var shims = set.Items.ToArray().Where(static x => x.Key.Kind == MonoKind.Builtin);
        Assert.Equal(refused.Length == 0, shims.Any(static x => KimiLibraryCatalog.IsArithmeticContract(TyCtxt.Contract(x.Key.Symbol!).LibraryDeclaration)));
    }

    // K 4.8, SPEC 6.7.1, 8.15.3, DECISIONS R5-M55: a by-value use whose Type places a C-layout instance storing a zero-sized Field, at any
    // depth, is InvalidCLayout_Kd at each such use (one record per subject): an inferred instance in a generic body (make(())) and at the
    // top level (P.init(1, ()), P.init(1, Q.init()) for a zero-sized struct Q), a written parameter of an unused function (at its Type
    // occurrence), nested in an Option and through an inferred Option<P<T>>, with the .None that makes it; each valid twin has none. The
    // instance's constructor is none: its construction receiver is storage the construction expression made (SPEC 6.3.2-6.3.4; DECISIONS
    // BU-48, superseding R5-M55's "with the instance's constructor"). Binding reports no instance, written or inferred (DECISIONS R4-M134
    // Q8). Subjects by their first line.
    [Theory]
    [InlineData("func make<T>(value: T) -> i32\n    let p = P<T>.init(1, value@move)\n    return p.n\nlet r = make(())\n", "let p = P<T>.init(1, value@move)")]
    [InlineData("func make<T>(value: T) -> i32\n    let p = P<T>.init(1, value@move)\n    return p.n\nlet r = make(5)\n", "")]
    [InlineData("let q = P.init(1, ())\n", "let q = P.init(1, ())")]
    [InlineData("let q = P.init(1, 2)\n", "")]
    [InlineData("struct Q\n    public init() => ()\nlet q = P.init(1, Q.init())\n", "let q = P.init(1, Q.init())")]
    [InlineData("struct Q\n    public var n: i32 = 1\n    public init() => ()\nlet q = P.init(1, Q.init())\n", "")]
    [InlineData("func f(p: P<()>) -> i32 => 1\n", "P<()>")]
    [InlineData("func f(p: P<i32>) -> i32 => 1\n", "")]
    [InlineData("let x: Option<P<()>> = .None\n", "let x: Option<P<()>> = .None|.None")]
    [InlineData("func g<T>(value: T) -> i32\n    let x: Option<P<T>> = .None\n    return 0\nlet r = g(())\n", "let x: Option<P<T>> = .None|.None")]
    [InlineData("func g<T>(value: T) -> i32\n    let x: Option<P<T>> = .None\n    return 0\nlet r = g(1)\n", "")]
    [InlineData("func g<T>(value: T) -> i32\n    let x: Option<ref/P<T>> = .None\n    return 0\nlet r = g(())\n", "")]
    public void AZeroSizedFieldOfACLayoutInstanceIsARecordAtEachUse(string uses, string subjects)
    {
        var c = MirBuildTest.Compile(CLayoutP + uses);
        Assert.DoesNotContain(c.Binding.Issues, static x => x.Code == DiagnosticCode.InvalidCLayout_Kd);
        var set = new InstanceCollector(c.Types, c.Layout).Run(c.BuildMir(), 1);
        var expected = subjects.Length == 0 ? [] : subjects.Split('|').Select(static x => (DiagnosticCode.InvalidCLayout_Kd, x)).ToArray();
        Assert.Equal(expected, c.BuildMir().Records(MirRecordClass.Collection).Select(x => (x.Code, c.SyntaxOf(x.Subject).ToString().Split('\n')[0])));
    }

    // IMPL 21.1.1, SPEC 8.15.3, DECISIONS R5-M52: a by-value use needing a layout over 2^63 - 1 bytes is OversizedLayout_Kd at each
    // use (one record per subject), not a Resource record: a parameter (at its Type occurrence), two functions' parameters, a generic instance's
    // parameter and each caller's uses, a generic instance's Raw.allocate Type argument, an erasure's target Function Type's inputs and
    // result (a Never source's, a body's beside its own result local, a compiler function Item's) and Raw.allocate's Type argument through
    // its Item, erased or called as a value (DECISIONS R5-M108); M, exactly at the bound, and a 2^31-byte array are one Resource record
    // each. Subjects by their first line, codes in record order.
    [Theory]
    [InlineData(Over + "\n", "OversizedLayout_Kd " + Huge)]
    [InlineData(Over + "\n" + Again + "\n", "OversizedLayout_Kd " + Huge + "|OversizedLayout_Kd " + Huge)]
    [InlineData("func pass<T>(value: T) => ()\n" + One + "\n" + Two + "\n", PassRecords)]
    [InlineData("func make<T>() -> raw/T => Raw.allocate<T>(0)\nlet p = make<(" + Big + ", u8)>()\nunsafe => Raw.release(p)\n", "OversizedLayout_Kd Raw.allocate<T>(0)")]
    [InlineData("func fail() -> Never => $abort(\"x\")\nfunc big() -> () -> " + Huge + " => fail\n", "OversizedLayout_Kd fail")]
    [InlineData(
        "func make() -> " + Huge + " => $abort(\"x\")\nfunc get() -> () -> " + Huge + " => make\n",
        "OversizedLayout_Kd " + Huge + "|OversizedLayout_Kd make")] // The result's record at its result Type (settled (a)).
    [InlineData("func swap() -> (uniq/" + Huge + ", " + Huge + ") -> " + Huge + " => Kimi.Intrinsics.exchange\n", "OversizedLayout_Kd Kimi.Intrinsics.exchange")]
    [InlineData("func huge() -> (isize) -> raw/" + Huge + " => Raw.allocate\n", "OversizedLayout_Kd Raw.allocate")]
    [InlineData(
        "func huge() -> raw/" + Huge + "\n    let f = Raw.allocate<" + Huge + ">\n    return f(1)\n",
        "OversizedLayout_Kd Raw.allocate<" + Huge + ">|OversizedLayout_Kd f(1)")]
    [InlineData("func at(value: " + Big + ") => ()\n", "GenerationResourceLimit_Kd " + Big)]
    [InlineData("func at(value: [2 of [1073741824 of u8]]) => ()\n", "GenerationResourceLimit_Kd [2 of [1073741824 of u8]]")]
    public void ALayoutOverTheBoundIsARecordAtEachUse(string source, string records)
    {
        var c = MirBuildTest.Compile(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var set = new InstanceCollector(c.Types, c.Layout).Run(c.BuildMir(), 1);
        Assert.Equal(records, string.Join("|", c.BuildMir().Records(MirRecordClass.Collection).Select(x => $"{x.Code} {c.SyntaxOf(x.Subject).ToString().Split('\n')[0]}")));
    }

    // IMPL 21.1.1, SPEC 23.1.2 (G242; DECISIONS R5-M52, BU-37): an oversized Case beside a Case whose payload Binding did not bind is the
    // use's OversizedLayout_Kd, as in its repair: it rests on the oversized Case alone (fail-before: no record, the enum Rejected).
    [Theory]
    [InlineData("Missing")]
    [InlineData("i32")]
    public void AnOversizedCaseBesideAFailedOneIsARecord(string payload)
    {
        var c = MirBuildTest.Compile("enum E\n    A(" + payload + ")\n    B(" + Huge + ")\nfunc h(e: E) => ()\n");
        Assert.Equal(payload == "i32", c.Binding.Result.IsComplete);
        var set = new InstanceCollector(c.Types, c.Layout).Run(c.BuildMir(), 1);
        Assert.Equal("OversizedLayout_Kd E", string.Join("|", c.BuildMir().Records(MirRecordClass.Collection).Select(x => $"{x.Code} {c.SyntaxOf(x.Subject).ToString().Split('\n')[0]}")));
    }

    // SPEC 8.15.3, DECISIONS R5-M52: a Type formed only behind a borrow or a raw pointer, or by a struct nothing uses by value, is no use.
    [Theory]
    [InlineData("func r(value: ref/(" + Big + ", u8)) => ()\n")]
    [InlineData("func p(value: raw/(" + Big + ", u8)) => ()\n")]
    [InlineData("struct Huge\n    var a: " + Big + "\n    var b: u8\n")]
    public void AnOversizedTypeBehindAnIndirectionIsNoUse(string source)
    {
        var c = MirBuildTest.Compile(source + "let x = 1\n");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        new InstanceCollector(c.Types, c.Layout).Run(c.BuildMir(), 1);
        Assert.Empty(c.BuildMir().Records(MirRecordClass.Collection));
    }

    // DECISIONS R5-M52 (KC6): one use of a Type that places a C-layout instance storing a zero-sized Field and needs a layout over
    // 2^63 - 1 bytes reports both Language errors there.
    [Fact]
    public void BothLanguageLayoutErrorsAtOneUse()
    {
        var c = MirBuildTest.Compile(CLayoutP + "func both(value: (P<()>, (" + Big + ", u8))) => ()\n");
        new InstanceCollector(c.Types, c.Layout).Run(c.BuildMir(), 1);
        var records = c.BuildMir().Records(MirRecordClass.Collection);
        var use = "(P<()>, (" + Big + ", u8))";
        Assert.Equal(
            [(DiagnosticCode.OversizedLayout_Kd, use), (DiagnosticCode.InvalidCLayout_Kd, use)],
            records.Select(x => (x.Code, c.SyntaxOf(x.Subject).ToString().Split('\n')[0])));
    }

    // K 4.3: a representative that leaves its body open is a broken contract, InternalInvariant_Kd at the call and no item. Binding never
    // gives such a call, so the test forges one: its substitution becomes the callee's own identity.
    [Fact]
    public void AnOpenRepresentativeIsABrokenContract()
    {
        var c = MirBuildTest.Compile("func pick<T>(value: T) -> T => value@move\nlet x = pick(1)\n");
        var program = c.BuildMir();
        var top = program.Bodies.ToArray().Single(static x => x.Key.Decl is null && x.Source.Module == 0);
        var block = Enumerable.Range(0, top.Blocks.Length)
            .Single(b => top.Blocks[b].Terminator is { Kind: MirTerminatorKind.Call, Callee: { Kind: MirCalleeKind.Fn, Symbol.Name: "pick" } });
        var call = top.Blocks[block].Terminator;
        top.Terminate(block, call with { Callee = call.Callee with { Subst = c.Types.Identity(call.Callee.Symbol!.Declaration) } });
        var set = new InstanceCollector(c.Types, c.Layout).Run(program, 1);
        Assert.Equal([(DiagnosticCode.InternalInvariant_Kd, "pick(1)")], program.Records(MirRecordClass.Collection).Select(x => (x.Code, c.SyntaxOf(x.Subject).ToString())));
        Assert.DoesNotContain(set.Items.ToArray(), x => Label(program, x).StartsWith("Fn pick", StringComparison.Ordinal));
    }

    // DECISIONS R5-M155 (PLAN G187's R5 half): in a complete compilation an abstract Type reaching Layout is a broken contract, a located
    // InternalInvariant_Kd at its use, never a fault. Binding and the builder never give a closed body such a local, so the test forges one:
    // main's `x` typed by probe's slot T.
    [Fact]
    public void AnAbstractLocalIsABrokenContractInACompleteCompilation()
    {
        var c = MirBuildTest.Compile("func probe<T>(value: T) => ()\npublic func main() -> ()\n    let x = 1\n    return\n");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var program = c.BuildMir();
        var main = program.Bodies.ToArray().Single(static x => x.Key.Decl?.Name == "main");
        var slot = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "probe").Parameters[0].Type.TypeOf()!;
        main.AddLocal(c.Types, main.Locals.ToArray().Single(static x => x.Name == "x") with { Type = slot });
        var set = new InstanceCollector(c.Types, c.Layout).Run(program, 1);
        Assert.Equal([(DiagnosticCode.InternalInvariant_Kd, "let x = 1")], program.Records(MirRecordClass.Collection).Select(x => (x.Code, c.SyntaxOf(x.Subject).ToString())));
    }

    // PLAN G867 (DECISIONS R5-M151): a complete compilation rejected no declaration, so a called Closure Type without a body is a broken
    // contract, InternalInvariant_Kd at the call, never a silent refusal or a fault. Binding and the builder never give one, so the test
    // forges it: the call's operand becomes a local of a Closure Type on `plain`, which has no Closure body (MirValidatorTest's forged
    // Closure aggregate).
    [Fact]
    public void ACalledClosureWithoutABodyIsABrokenContractInACompleteCompilation()
    {
        var c = MirBuildTest.Compile("func plain() -> isize => 4\npublic func main() -> ()\n    let f = func [] () -> isize => 4\n    let n = f()\n    return\n");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var program = c.BuildMir();
        var main = program.Bodies.ToArray().Single(static x => x.Key.Decl?.Name == "main");
        var plain = program.Bodies.ToArray().Single(static x => x.Key.Decl?.Name == "plain").Key.Decl!;
        var block = Enumerable.Range(0, main.Blocks.Length).Single(b => main.Blocks[b].Terminator is { Kind: MirTerminatorKind.Call, Callee.Kind: MirCalleeKind.Value });
        var call = main.Blocks[block].Terminator;
        Assert.Equal(0, call.Operand.Place.Projection);
        var forged = main.AddLocal(c.Types, main.Locals[call.Operand.Place.Root] with { Type = c.Types.Intern(BoundTypeKind.Closure, plain, SemanticsKind.Owner, []) });
        main.Terminate(block, call with { Operand = call.Operand with { Place = new(forged) } });
        new InstanceCollector(c.Types, c.Layout).Run(program, 1);
        Assert.Equal([(DiagnosticCode.InternalInvariant_Kd, "f()")], program.Records(MirRecordClass.Collection).Select(x => (x.Code, c.SyntaxOf(x.Subject).ToString())));
    }

    // X19, DECISIONS R5-M170 (superseding K 4.6's depth 128): a chain of 130 distinct generic functions has no growth, so no limit; the
    // 1,025th item of one definition is GenerationResourceLimit_Kd at its call.
    [Fact]
    public void AChainWithoutGrowthHasNoLimitAndTheSetLimitStopsAtItsCall()
    {
        var chain = string.Concat(Enumerable.Range(0, 130).Select(static i => $"func step{i}<T>(value: T) -> T => {(i == 129 ? "value@move" : $"step{i + 1}<T>(value@move)")}\n"));
        var c = MirBuildTest.Compile(chain + "let x = step0<i32>(1)\n");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var steps = c.BuildMir();
        var set = new InstanceCollector(c.Types, c.Layout).Run(steps, 1);
        Assert.Empty(steps.Records(MirRecordClass.Collection));
        Assert.Equal(130, set.Items.ToArray().Count(x => Label(steps, x).StartsWith("Fn step", StringComparison.Ordinal)));

        var sizes = string.Concat(Enumerable.Range(1, 1025).Select(static n => $"_ = size<{n}>()\n"));
        c = MirBuildTest.Compile("func size<length N>() -> isize => N\n" + sizes);
        var program = c.BuildMir();
        set = new InstanceCollector(c.Types, c.Layout).Run(program, 1);
        Assert.Equal([(DiagnosticCode.GenerationResourceLimit_Kd, "size<1025>()")], program.Records(MirRecordClass.Collection).Select(x => (x.Code, c.SyntaxOf(x.Subject).ToString())));
        Assert.Equal(1024, set.Items.ToArray().Count(x => Label(program, x).StartsWith("Fn size", StringComparison.Ordinal)));
    }

    // K 4.9 with a second, non-root module: a record caused in its inlined default moves to the root module's omitting call, and one caused
    // in its body to the root-module call that first admitted the chain. take's default, grow<u8>(1, 3), instantiates under the call, so
    // the builder copies it (DECISIONS R4-M127) with no record of its own, and its resource limit arises inside the copy, at its call in
    // main's Inlined scope at the library's location; a default over an instance past Binding's storage bound is such a copy too
    // (MirBuildTest.ACopyOverAnInstancePastBindingsBoundIsBuilt, this test's former probe<Array<…65…>> default).
    [Fact]
    public void TheLocationRuleLeavesNonRootModules()
    {
        var library = "public struct Box<T>\n    let value: T\n    public init(value: T) => self.value = value@move\npublic group Api\n" +
            "    public func take(x: i32, extra: i32 = grow<u8>(1, 3)) -> i32 => x + extra\n" +
            "    public func grow<T>(value: T, n: i32) -> i32 => if n == 0 => 0 else => grow<Box<T>>(Box<T>.init(value@move), n - 1)\n";
        var c = ModuleBindingTest.Create("public func main() -> ()\n    _ = Lib.Api.take(1)\n    _ = Lib.Api.grow<i32>(1, 3)\n    return\n", library);
        Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
        Assert.True(c.Binding.CheckStartup(OutputKind.Application).IsComplete);
        var program = new MirBuilder(c).Build(SyntaxTable.LibraryModule + 1); // Uncollected: the compilation's own collection roots both modules.
        new MirAnalysis(c.Types).Run(program, 1); // The collector replays stepped bodies (its input contract, PLAN G951).
        Assert.Empty(program.Records(MirRecordClass.Construction));
        var main = program.Bodies.ToArray().Single(static x => x.Key is { Kind: MirBodyKind.Fn, Decl.Name: "main" });
        Assert.Contains(
            main.Blocks.ToArray(),
            x => x.Terminator is { Kind: MirTerminatorKind.Call, Callee.Symbol.Name: "grow", Source.Syntax.Module: 1 } &&
                main.Scopes[x.Terminator.Source.Scope].Kind == MirScopeKind.Inlined);
        var set = new InstanceCollector(c.Types, c.Layout).Run(program, 1);
        Assert.Equal(
            [(DiagnosticCode.GenerationResourceLimit_Kd, "Lib.Api.take(1)"), (DiagnosticCode.GenerationResourceLimit_Kd, "Lib.Api.grow<i32>(1, 3)")],
            program.Records(MirRecordClass.Collection).Select(x => (x.Code, c.SyntaxOf(x.Subject).ToString())));
        Assert.All(program.Records(MirRecordClass.Collection), static x => Assert.Equal(0, x.Subject.Module));
    }

    // K 4.6, the K package's 2x/4x counters: with twice and four times the item Types, the collector admits and replays twice and four times
    // as much.
    [Fact]
    public void TheWorkGrowsLinearlyWithTheInstances()
    {
        var work = new[] { 8, 16, 32 }.Select(static n =>
        {
            var c = MirBuildTest.Compile(Shape(n));
            var collector = new InstanceCollector(c.Types, c.Layout);
            var set = collector.Run(c.BuildMir(), 1);
            Assert.Empty(c.BuildMir().Records(MirRecordClass.Collection));
            return (Items: (double)set.Items.Length, Work: (double)collector.Work);
        }).ToArray();
        Assert.InRange(work[1].Items / work[0].Items, 1.8, 2.2);
        Assert.InRange(work[2].Items / work[0].Items, 3.6, 4.4);
        Assert.InRange(work[1].Work / work[0].Work, 1.8, 2.2);
        Assert.InRange(work[2].Work / work[0].Work, 3.6, 4.4);

        // N struct Types, each passed through a chain of three generic functions.
        static string Shape(int n) => "func first<T>(value: T) -> T => second(value@move)\nfunc second<T>(value: T) -> T => third(value@move)\n" +
            "func third<T>(value: T) -> T => value@move\n" + string.Concat(Enumerable.Range(0, n).Select(static i =>
                $"struct S{i}\n    public var value: i32\n    public init(value: i32) => self.value = value\nlet s{i} = first(S{i}.init({i}))\n"));
    }

    // G308 S4 (a generic equality whose T is P_n's compared Tuple, MirBuildTest.Dag), S6 (a Dictionary keyed by that Tuple: insert and
    // tryGet; V16): at n = 8, 12, 16 the collector's Work and the checked set's items grow linearly in n, the distinct Types (the ratio rule
    // of MirBuildTest.DropTreesScaleLinearly). F rows as stated, but they pass on dev 9613a512e (items 4 and Work 4, items 18 and Work 72 at
    // every n: the checked set admits no item per leaf), which the planning session was told; they guard the collector's linearity.
    [Theory]
    [InlineData(MirBuildTest.DagContract)]
    [InlineData(MirBuildTest.DagKey)]
    public void AContractMappingOnADagGrowsWithItsDistinctTypes(string form)
    {
        var sizes = new[] { 8, 12, 16 };
        var work = sizes.Select(n =>
        {
            var c = MirBuildTest.Compile(MirBuildTest.Dag(n, form));
            var collector = new InstanceCollector(c.Types, c.Layout);
            var set = collector.Run(c.BuildMir(), 1);
            Assert.Empty(c.BuildMir().Records(MirRecordClass.Collection));
            return (Items: (long)set.Items.Length, Work: (long)collector.Work);
        }).ToArray();
        var (items, steps) = (work.Select(static x => x.Items).ToArray(), work.Select(static x => x.Work).ToArray());
        TestContext.Current.TestOutputHelper?.WriteLine($"N {string.Join(", ", sizes)}: items {string.Join(", ", items)}; work {string.Join(", ", steps)}");
        Assert.True(items[2] - items[1] <= (2 * (items[1] - items[0])) + 8, $"items {string.Join(", ", items)}; work {string.Join(", ", steps)}");
        Assert.True(steps[2] - steps[1] <= (2 * (steps[1] - steps[0])) + 8, $"work {string.Join(", ", steps)}; items {string.Join(", ", items)}");
    }

    // K4b, K7: every milestone analyzed under MIR code generation has a checked set without a record, but Milestone 42 (P42's completion
    // program, which the old analysis rejected at the same accesses), whose statics of P42's storage (vars, Resource lets, the unused one
    // included, and the static of a generic container's group, X33 (a)) are the static-storage gap at their declarations (DECISIONS R5-M82).
    [Theory]
    [MemberData(nameof(HirColumnsTest.Corpus), MemberType = typeof(HirColumnsTest))]
    public void TheMilestonesHaveNoCollectorRecordUnderMirCodegen(string name)
    {
        if (!name.StartsWith("milestone/", StringComparison.Ordinal))
        {
            return;
        }

        string[] statics =
        [
            "public var count: i32 = Registry.initialCount()", "public let primary: Resource = Registry.makeResource(1)",
            "public var replaced: Resource = Registry.makeResource(2)", "public let unused: Resource = Resource.init(9)", "public var hits: i32 = 0",
        ];
        string[] expected = name != "milestone/Milestone42" ? [] : [.. statics.Select(static x => "Unsupported_Kd " + x)];

        var c = Compilation.CreateForTest();
        Assert.True(c.Prepare(TargetProfile.Windows.Target));
        c.Kotonoha.AddSource(new SourceDocument("Main.kimi", File.ReadAllText(DiagnosticCorpus.RepositoryPath("tests", "milestones", name["milestone/".Length..] + ".kimi"))));
        c.Bind();
        c.Binding.CheckStartup(OutputKind.Application);
        c.Analyze();
        var set = c.Instances;
        Assert.NotNull(set);
        Assert.NotEqual(0, set.Items.Length);
        Assert.Equal(expected, c.BuildMir().Records(MirRecordClass.Collection).Select(x => $"{x.Code} {c.SyntaxOf(x.Subject)}"));
    }

    // A warm rebind rebuilds the MIR and collects it again with the same items and targets, instances included, and no allocation.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void AWarmRunAllocatesNothing()
    {
        var c = SemanticSnapshotTest.Bind("milestone/Milestone30").Compilation;
        var collector = new InstanceCollector(c.Types, c.Layout);
        var set = collector.Run(c.BuildMir(), 1);
        var (items, targets) = (set.Items.Length, Enumerable.Range(0, set.Items.Length).Sum(x => set.Targets(x).Length));
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            c.Binding.Bind(BindingMode.Final);
            collector.Run(c.BuildMir(), 1);
        }));
        Assert.True(set.Items.ToArray().Count(static x => x.Representative is not null) > 40);
        Assert.True(items > 50 && targets > 20, $"{items} items, {targets} targets");
        Assert.Equal((items, targets), (set.Items.Length, Enumerable.Range(0, set.Items.Length).Sum(x => set.Targets(x).Length)));
    }

    // A warm rebind collects a program's descriptors and tables again (VirtualGenericDispatchTest's warm closed tables) with no allocation.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void AWarmRunOfTablesAllocatesNothing()
    {
        var c = MirBuildTest.Compile(
            VirtualGenericDispatchTest.Hierarchy + "let a = Leaf<i32>.init()@obj\nrequire a.nested() == 132 else => $abort(\"dispatch\")\n");
        var collector = new InstanceCollector(c.Types, c.Layout);
        var set = collector.Run(c.BuildMir(), 1);
        var tables = set.Items.ToArray().Count(static x => x.Key.Kind is MonoKind.ObjectDescriptor or MonoKind.VTable);
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            c.Binding.Bind(BindingMode.Final);
            collector.Run(c.BuildMir(), 1);
        }));
        Assert.Equal(2, tables);
        Assert.Equal(tables, set.Items.ToArray().Count(static x => x.Key.Kind is MonoKind.ObjectDescriptor or MonoKind.VTable));
    }

    // A warm rebind collects a program's Dictionary paths again (DECISIONS R5-M124, R8-K1b-2): the placeEntry body's instances (tryInsert's,
    // in its group, and the literal's) and the append they call, a Dictionary from none's initialize and the destroyDictionary a glue
    // targets, with no allocation.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void AWarmRunOfDictionariesAllocatesNothing()
    {
        var c = MirBuildTest.Compile(DictionaryKey + "struct Res\n    public let id: i32\n    public init(id: i32) => self.id = id\n    drop => ()\n" +
            "func put(d: uniq/Dictionary<Key, Res>)\n    _ = d.tryInsert(Key.init(1), Res.init(2))\nfunc make() -> Dictionary<Key, Res> => [:]\n" +
            "func keep(d: Dictionary<Key, Res>) => ()\nlet table: Dictionary<Key, i64> = [Key.init(1): 2]\n");
        var collector = new InstanceCollector(c.Types, c.Layout);
        var program = c.BuildMir();
        var set = collector.Run(program, 1);
        var reached = Reached();
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            c.Binding.Bind(BindingMode.Final);
            collector.Run(c.BuildMir(), 1);
        }));
        Assert.Equal(
            ["library Fn append in group DictionaryStorage", "library Fn destroyDictionary in group Storage [Key, Res]",
                "library Fn initialize in group DictionaryStorage", "library Fn placeEntry in group DictionaryStorage [DictionaryStorage, Key, Res]",
                "library Fn placeEntry in group DictionaryStorage [Key, i64]"],
            reached);
        c.Binding.Bind(BindingMode.Final);
        program = c.BuildMir();
        set = collector.Run(program, 1);
        Assert.Empty(program.Records(MirRecordClass.Collection));
        Assert.Equal(reached, Reached());

        // The items of the Dictionary paths, each once (G157 (30)'s duplicates are of the same function reached two ways, none here).
        string[] Reached() => set.Items.ToArray().Select(x => Label(program, x))
            .Where(static x => x.StartsWith("library Fn placeEntry ", StringComparison.Ordinal) || x.StartsWith("library Fn append ", StringComparison.Ordinal) ||
                x.StartsWith("library Fn initialize ", StringComparison.Ordinal) || x.StartsWith("library Fn destroyDictionary ", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal).ToArray();
    }

    // S2-S4 X15 with DECISIONS R5-M74: one row per intrinsic, and only ReserveDispatch, StaticEnsure, the creations, DestroyValues and
    // InterruptEntry (its thunk, IMPL 21.6) name a target (a type test and a clone acquire nothing, SPEC 13.6.4).
    [Fact]
    public void OnlyTheWhitelistedIntrinsicsCarryATarget()
    {
        var targets = Enum.GetValues<IntrinsicId>().Where(static x => x != IntrinsicId.None && IntrinsicRows.Of(x).Target != IntrinsicTarget.None);
        Assert.Equal(
            [
                IntrinsicId.DestroyValues, IntrinsicId.ReserveDispatch, IntrinsicId.MakeObj, IntrinsicId.MakeRc, IntrinsicId.MakeArc,
                IntrinsicId.StaticEnsure, IntrinsicId.InterruptEntry,
            ],
            targets);
        Assert.Throws<InvalidOperationException>(static () => IntrinsicRows.Of(IntrinsicId.None));
    }

    // R7-T1's programs over Types past Binding's storage bound (the design's probes), a shape and its number n: a body local f<T>'s Option
    // behind raw or ref over Box^n<i32> (raw, ref) or over S1 of an n-ring (rawRing, refRing), a handle in a generic struct's Field (field),
    // a by-value local over the ring through rc (valRing); pick<T>(value: T) over Option^n<ref/i32> in a body holding no Loan (pick) or
    // one whose statement after the call holds one (pickThen); a Closure literal in f<Box^n<i32>> over T, its result (closure) or its
    // parameter, called (clopar); after f19's chain (T = Box^8100<i32>), a Closure's result (clores) or parameter, called (clo), a nested
    // function's local (nest), each over Box^n<T>, or a local of H<Box^n<T>> whose method holds a Closure (cap); a chain's shape ending
    // "Early" ends the chain at f18 (T = Box^7650<i32>) instead; a chain of n distinct
    // functions each adding 450 layers (chain), the 19th, at T = Box^8100<i32>, with a body local adding n more (local) or making an
    // Array<Box^n<T>> with a capacity, the library's Array.initCapacity (capacity); growth by 2n layers a generation, grow -> mid -> grow
    // (grow); R7-T1 c4's: a requirement call U.tag() at Wrap^n<i32> (req), a Tuple of Wrap<T> compared at T = Wrap^n<i32> (cmpGen) and
    // nested in a Tuple (cmpNest), and after f19's chain U.tag() at Ph<Box^n<T>> (dispatch), U.get() at S<Box^n<T>> by its call (names,
    // namesSwap: the clause orders) or its Item (namesItem), w == w at W<Box^n<T>> under a conditional conformance's premise (premise), and
    // a property witness's x.n at Ph<Box^n<T>> (prop).
    internal static string DeepSource(string shape)
    {
        const string Box = "struct Box<T>\n    public let value: T\n";
        const string End = "Console.writeLine(\"ok\")\n";
        const string G = "func g<U>() -> i32 => 0\n"; // A generic function reading none of its parameter's storage.
        const string Wrap = "contract Tag\n    func tag() -> i32\nstruct Wrap<V>\n    Self is Equatable\n    Self is Tag\n    public init() => ()\n" +
            "    public func equals(self: ref/Self, other: ref/Self) -> bool => false\n    public func tag() -> i32 => 1\n"; // Stores nothing.
        const string Ph = "contract Tag\n    func tag() -> i32\nstruct Ph<T>\n    Self is Tag\n    public var n: i32 = 1\n    public init() => ()\n" +
            "    public func tag() -> i32 => 1\nfunc g<U>() -> i32\n    U is Tag\n    return U.tag()\n"; // Stores an i32 only.
        const string HasN = "contract HasN\n    property n: i32 has get\nstruct Ph<T>\n    Self is HasN\n    public var n: i32 = 1\n    public init() => ()\n" +
            "func g<U>(x: U) -> i32\n    U is HasN\n    return x.n\n"; // A standard property witness, its receiver by value.
        const string Get = "    return U.get()\n";
        const string H = "struct H<T>\n    public var n: i32 = 1\n    public init() => ()\n    public func run(self: ref/Self) -> i32\n" +
            "        let g = func [] () -> i32 => 0\n        return g()\n"; // A generic struct's method holding a Closure.
        var n = int.Parse(shape.AsSpan(shape.IndexOfAny("0123456789".ToCharArray())), CultureInfo.InvariantCulture);
        var name = shape[..shape.IndexOfAny("0123456789".ToCharArray())];
        var last = name.EndsWith("Early", StringComparison.Ordinal) ? 18 : 19; // The chain's last function, f18 for a shape ending "Early".
        return name[..(last == 18 ? ^5 : ^0)] switch
        {
            "raw" => Box + Local("Option<raw/T>") + $"f<{Nest("Box", n, "i32")}>()\n" + End,
            "ref" => Box + Local("Option<ref/T>") + $"f<{Nest("Box", n, "i32")}>()\n" + End,
            "rawRing" => Ring(n) + Local("Option<raw/T>") + "f<S1>()\n" + End,
            "refRing" => Ring(n) + Local("Option<ref/T>") + "f<S1>()\n" + End,
            "valRing" => Ring(n) + Local("Option<T>") + "f<S1>()\n" + End,
            "field" => Box + "struct W<T>\n    public let p: Option<raw/T>\n" + Local("Option<W<T>>") + $"f<{Nest("Box", n, "i32")}>()\n" + End,
            "pick" => Pick(n),
            "pickThen" => Pick(n) + End,
            "chain" => Chain(n, " => 0\n"),
            "local" => Chain(last, $"\n    let x: Option<raw/{Nest("Box", n, "T")}> = .None\n    return 0\n"),
            "capacity" => Chain(last, $"\n    let a = Array<{Nest("Box", n, "T")}>.init(capacity: 1)\n    return 0\n"),
            "closure" => Box + $"func f<T>() -> ()\n    let g = func [] () -> Option<raw/T> => .None\n    return\nf<{Nest("Box", n, "i32")}>()\n" + End,
            "clopar" => Box + "func f<T>() -> i32\n    let g = func [] (y: Option<raw/T>) -> i32 => 0\n    return g(.None)\n" +
                $"require f<{Nest("Box", n, "i32")}>() == 0 else => $abort(\"f\")\n" + End,
            "clores" => Chain(last, $"\n    let g = func [] () -> Option<raw/{Nest("Box", n, "T")}> => .None\n    return 0\n"),
            "clo" => Chain(last, $"\n    let g = func [] (y: Option<raw/{Nest("Box", n, "T")}>) -> i32 => 0\n    return g(.None)\n"),
            "req" => Wrap + $"func g<U>() -> i32\n    U is Tag\n    return U.tag()\nrequire g<{Nest("Wrap", n, "i32")}>() == 1 else => $abort(\"tag\")\n" + End,
            "cmpGen" => Compared(n, "(Wrap<T>.init(), 1)"),
            "cmpNest" => Compared(n, "((Wrap<T>.init(), 1), 2)"),
            "dispatch" => Chain(last, $"\n    return g<Ph<{Nest("Box", n, "T")}>>() - 1\n", Ph),
            "names" => Chain(last, $"\n    return g<S<{Nest("Box", n, "T")}>>() - 1\n", Names("C<Box<Box<T>>>", "C<i32>", Get)),
            "namesSwap" => Chain(last, $"\n    return g<S<{Nest("Box", n, "T")}>>() - 1\n", Names("C<i32>", "C<Box<Box<T>>>", Get)),
            "namesItem" => Chain(last, $"\n    return g<S<{Nest("Box", n, "T")}>>() - 1\n", Names("C<Box<Box<T>>>", "C<i32>", "    let f = U.get\n    return f()\n")),
            "premise" => Chain(last, $" => if h<{Nest("Box", n, "T")}>() => 0 else => 1\n", Premise()),
            "premiseTwo" => Chain(last, $"\n    _ = h2<{Nest("Box", n, "T")}>()\n    return if h<{Nest("Box", n, "T")}>() => 0 else => 1\n", PremiseTwo()),
            "prop" => Chain(last, $"\n    return g<Ph<{Nest("Box", n, "T")}>>(Ph<{Nest("Box", n, "T")}>.init()) - 1\n", HasN),
            "nest" => Chain(last, $"\n    func inner() -> i32\n        let y: Option<raw/{Nest("Box", n, "T")}> = .None\n        return 0\n    return inner()\n"),
            "cap" => Chain(last, $"\n    let h = H<{Nest("Box", n, "T")}>.init()\n    return h.run()\n", H),
            "wfield" => Chain(last, "\n    let x: Option<W<T>> = .None\n    return 0\n", W(n)),
            "wcase" => Chain(last, "\n    let x: Option<E<T>> = .None\n    return 0\n", E(n)),
            "warg" => Chain(last, " => g<W<T>>()\n", W(n) + G),
            "wboth" => Chain(last, "\n    let x: Option<W<T>> = .None\n    return g<W<T>>()\n", W(n) + G),
            "wtwo" => Chain(last, "\n    let x: Option<W<T>> = .None\n    let y: Option<Option<W<T>>> = .None\n    return 0\n", W(n)),
            "wpair" => Chain(last, "\n    let x: Option<W<T>> = .None\n    let y: Option<E<T>> = .None\n    return 0\n", W(n) + E(n)),
            _ => Box + $"func grow<T>(n: i32) -> i32 => if n == 0 => 0 else => mid<{Nest("Box", n, "T")}>(n - 1)\n" +
                $"func mid<U>(n: i32) -> i32 => grow<{Nest("Box", n, "U")}>(n)\nrequire grow<i32>(3) == 0 else => $abort(\"grow\")\n" + End,
        };

        static string Local(string type) => $"func f<T>() -> ()\n    let x: {type} = .None\n    return\n";

        // A tuple of Wrap<T> (storing nothing, its equals false) compared in a generic body, at T = Wrap^n<i32>: `not (w == w)` holds only
        // where the comparison runs Wrap's witness.
        static string Compared(int n, string tuple)
            => Wrap + $"func f<T>() -> bool\n    let w = {tuple}\n    return not (w == w)\nrequire f<{Nest("Wrap", n, "i32")}>() else => $abort(\"eq\")\n" + End;

        // S with two conformances to C, in either order, and g calling U.get() through `U is C<i32>`, by its call or its Item.
        static string Names(string first, string second, string call)
            => $"contract C<X>\n    func get() -> i32\nstruct S<T>\n    Self is {first}\n    Self is {second}\n    public var n: i32 = 1\n" +
                $"    public init() => ()\n    public func get() -> i32 => 1\nfunc g<U>() -> i32\n    U is C<i32>\n{call}";

        // Box's conformance to Eqv<Box^8<Self>>, in Box's body (Chain's declarations follow Box), and W<T>, Equatable when T is
        // Eqv<Box^8<T>> (its equals false), compared in h<T> under that premise: `not (w == w)` holds where W's equals runs.
        static string Premise()
            => $"    Self is Eqv<{Nest("Box", 8, "Self")}>\ncontract Eqv<X>\nstruct W<T>\n    Self is Equatable when T is Eqv<{Nest("Box", 8, "T")}>\n" +
                "        public func equals(self: ref/Self, other: ref/Self) -> bool => false\n    public init() => ()\n" +
                $"func h<T>() -> bool\n    T is Eqv<{Nest("Box", 8, "T")}>\n    let w = W<T>.init()\n    return not (w == w)\n";

        // Premise's declarations and h's twin h2, the same comparison in a second declaration.
        static string PremiseTwo() => Premise() + Premise()[Premise().IndexOf("func h<", StringComparison.Ordinal)..].Replace("func h<", "func h2<", StringComparison.Ordinal);

        // A generic struct's Field and a generic enum's Case payload over Box^n of the parameter, behind raw (R7-T1: an instance's stored
        // Types).
        static string W(int n) => $"struct W<T>\n    public let p: Option<raw/{Nest("Box", n, "T")}>\n";

        static string E(int n) => $"enum E<T>\n    A(Option<raw/{Nest("Box", n, "T")}>)\n    B\n";

        static string Pick(int n) => $"func pick<T>(value: T) -> T => value@move\nlet v: {Nest("Option", n, "ref/i32")} = .None\nlet w = pick(v@move)\n";

        // The chain's last function's body follows its signature, after the declarations it reads.
        static string Chain(int functions, string last, string declarations = "")
            => Box + declarations + string.Concat(Enumerable.Range(1, functions - 1).Select(static i => $"func f{i}<T>() -> i32 => f{i + 1}<{Nest("Box", 450, "T")}>()\n")) +
                $"func f{functions}<T>() -> i32" + last + "require f1<i32>() == 0 else => $abort(\"chain\")\n" + End;
    }

    // A program's Error records (MinimalEmissionTest.Check), each as its code and its text up to the first '<'.
    private static string ErrorsUpToTheType(string shape)
    {
        var c = MinimalEmissionTest.Check(DeepSource(shape));
        var errors = TestDiagnostics.Of(c).Where(static x => x.Severity == Kimi.Diagnostics.DiagnosticSeverity.Error);
        return string.Join('|', errors.Select(static x => x.Code + " " + (x.Text!.IndexOf('<') is var at and >= 0 ? x.Text[..at] : x.Text)));
    }

    // K 4.3: a representative is closed and makes every local Type of its body closed.
    private static bool Closes(TyCtxt types, MirBody body, Subst representative)
        => representative.Types.ToArray().Append(representative.Declaring).Append(representative.Self).All(static x => x is not { ContainsParameter: true }) &&
            body.Locals.ToArray().All(x => types.Apply(x.Type!, representative).Type is { ContainsParameter: false });

    private static (MirProgram Program, CheckedSet Set) Collect(string source)
    {
        var c = MirBuildTest.Compile(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var program = c.BuildMir();
        Assert.Empty(program.Findings);
        return (program, new InstanceCollector(c.Types, c.Layout).Run(program, 1));
    }

    private static int Item(MirProgram program, CheckedSet set, string label)
        => Enumerable.Range(0, set.Items.Length).Single(x => Label(program, set.Items[x]) == label);

    // A validator finding located in a body of a built program and the body's verdict, as MirValidator gives them (DECISIONS R5-M183).
    private static void Break(MirProgram program, string name, MirBodyKind kind)
    {
        var body = program.Bodies.ToArray().Single(x => x.Key.Kind == kind && x.Key.Decl?.Name == name);
        program.Findings.Add(new(MirViolation.Callee, body.Source));
        body.HasFinding = true;
    }

    // make<T> with a body returning 1, called and called through its Item.
    private static string TwoWays(string body)
        => $"func make<T>(x: ref/T) -> i32\n    {body}\nlet v: i32 = 5\nlet g = make<i32>\nrequire make<i32>(v@ref) + g(v@ref) == 2 else => $abort(\"make\")\n";

    // A Type of `depth` nested wrappers around a leaf, as Box^3<i32> = Box<Box<Box<i32>>>.
    private static string Nest(string wrapper, int depth, string leaf)
        => string.Concat(Enumerable.Repeat(wrapper + "<", depth)) + leaf + new string('>', depth);

    // A ring of `count` structs S1, S2, ..., each storing the next through Option<rc/…>, the last S1.
    private static string Ring(int count)
        => string.Concat(Enumerable.Range(1, count).Select(k => $"struct S{k}\n    public let next: Option<rc/S{(k % count) + 1}>\n"));

    private static string[] Targets(MirProgram program, CheckedSet set, string label)
        => set.Targets(Item(program, set, label)).ToArray().Select(x => Label(program, set.Items[x.Item]) + (x.Runtime ? string.Empty : " (check)")).ToArray();

    // An item's targets but the glue of the values its body drops.
    private static string[] Calls(MirProgram program, CheckedSet set, string label)
        => Targets(program, set, label).Where(static x => !x.StartsWith("DropGlue ", StringComparison.Ordinal)).ToArray();

    // Whether an item's representative closes its body (Closes), a body item's being the one that has a body (BodyOrdinal; a type-driven
    // item has none).
    private static bool Closed(Compilation c, MirProgram program, in MonoItem item)
        => item.Representative is not { } representative || item.BodyOrdinal < 0 || Closes(c.Types, program.Body(item.BodyOrdinal), representative);

    // A body's kind and definition, a closure by the named function enclosing it, a module's top-level statements as top, a library body with
    // the declaration it is in, an instance with its representative's declaring Type and Type arguments; a type-driven item's kind and Type.
    private static string Label(MirProgram program, in MonoItem item)
    {
        if (item.Key.Kind == MonoKind.Import)
        {
            return "Import " + item.Key.Symbol!.Name;
        }

        if (item.BodyOrdinal < 0)
        {
            var variant = item.Key.Kind switch
            {
                MonoKind.Builtin when item.Key.Variant != 0 => $" {Shim(item.Key.Symbol!)} {(ComparisonMode)item.Key.Variant}",
                MonoKind.Builtin => " " + Shim(item.Key.Symbol!),
                MonoKind.PropertyWitness => " " + (PropertyWitnessKind)item.Key.Variant,
                _ => string.Empty,
            };
            return $"{item.Key.Kind} {TyCtxt.Name(item.RepresentativeType!)}{variant}";
        }

        var body = program.Body(item.BodyOrdinal);
        var name = body.Key.Decl?.Declaration switch
        {
            null => "top",
            FunctionKoto { IsAnonymous: true } closure => Enclosing(closure.Parent!),
            FunctionKoto function => function.Name,
            _ => body.Key.Decl!.Name, // A static's initializer.
        };
        var instance = item.Representative is { } subst
            ? " [" + string.Join(", ", (subst.Declaring is { } owner ? [owner] : Array.Empty<BoundType?>()).Concat(subst.Types.ToArray()).Select(static x => TyCtxt.Name(x!))) + "]"
            : string.Empty;
        return (body.Source.Module == 0 ? $"{body.Key.Kind} {name}" : $"library {body.Key.Kind} {name} in {body.Key.Decl!.Scope.Owner}") + instance;

        // The named function or accessor whose body holds a node (an accessor as its executing function is named, SPEC 11.3).
        static string Enclosing(Koto node) => node switch
        {
            FunctionKoto { IsAnonymous: false } named => named.Name,
            PropertyAccessorKoto accessor => ((PropertyKoto)accessor.Parent!).NameKoto.IdentifierName + "." + accessor.AccessorKind,
            PropertyKoto field => field.NameKoto.IdentifierName, // A Field's initializer's.
            _ => Enclosing(node.Parent!),
        };

        // A Builtin item's shim by its function's Contract (Binding.PrepareBuiltinTargets).
        static string Shim(BindingSymbol function) => TyCtxt.Contract(function).LibraryDeclaration switch
        {
            KimiDeclarationId.Equatable => "BuiltinEquals",
            KimiDeclarationId.Comparable => "BuiltinCompare",
            var contract when KimiLibraryCatalog.IsArithmeticContract(contract) => "BuiltinArithmetic",
            var contract => throw new InvalidOperationException($"{function.Name} of {contract} is no shim."),
        };
    }

    // The parts the destruction walk's direct descents give: a destructor's struct and a handle are not descended (the destructor; a Sealed
    // payload), an enum's Case payloads each last to first, any other Type's descents last to first with a struct's base, the last, kept last.
    private static IEnumerable<BoundType> Expected(TyCtxt types, BoundType type, List<BoundType> descents)
    {
        if (AdtDef.Destructor(type) is not null || type.Kind == BoundTypeKind.Semantics)
        {
            Assert.Empty(descents);
            return AdtDef.Destructor(type) is not null ? [type] : types.Sealed(null, type.Components[0]) ? [type.Components[0]] : [];
        }

        if (AdtDef.IsEnum(type))
        {
            return descents.SelectMany(static x => x.Components.Reverse());
        }

        var fields = AdtDef.Base(types, type) is null ? descents.Count : descents.Count - 1;
        return descents.Take(fields).Reverse().Concat(descents.Skip(fields));
    }

    // The component a part's position names in the aggregate writer's numbering (FunctionCodegen.Component), or the part's own Type for a
    // part without one (Index -1).
    private static BoundType Component(TyCtxt types, BoundType type, DropPart part)
    {
        if (part.Index < 0)
        {
            return part.Type;
        }

        if (AdtDef.IsEnum(type))
        {
            return AdtDef.CaseTypes(types, type)![part.Ordinal]!.Components[part.Index];
        }

        if (!AdtDef.IsStruct(type))
        {
            return type.Components[part.Index];
        }

        var parent = AdtDef.Base(types, type);
        return parent is not null && part.Index == 0 ? parent : AdtDef.FieldType(types, type, parent is null ? part.Index : part.Index - 1)!;
    }

    // The destruction walk's direct descents below its root: each Type it enters after the root, none entered further.
    private struct Descents(List<BoundType> into) : IMirDestruction
    {
        private bool root;

        public bool First(BoundType type, int depth)
        {
            if (!this.root)
            {
                return this.root = true;
            }

            into.Add(type);
            return false;
        }

        public readonly bool Visit(BoundType type, int depth) => false;

        public readonly bool Deep(BoundType type) => false;
    }
}
