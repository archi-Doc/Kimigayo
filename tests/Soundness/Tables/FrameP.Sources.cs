// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Soundness;

// The Sources: the Type constructions whose well-formedness, clause or parts state the relation. SPEC 15.3.2 to 15.3.5, 15.6.1.
internal static partial class FrameP
{
    // A value that lends its borrow only through a requirement, so that a lender over T needs no other fact of T.
    internal const string LendingValue = """
        contract Lend
            func lend(self: ref/Self, w: Option<ref/Self during x>) -> ref/i32 during x
        struct Vv {a}
            Self is Lend
            public let r: ref/i32 during a
            public init(r: ref/i32 during a) => self.r = r
            public func lend(self: ref/Self, w: Option<ref/Self during x>) -> ref/i32 during x => self.r
        """;

    internal const string StructWithField = """
        struct Rf<T> {z}
            public let d: ref/T during z
        """;

    internal const string StructWithBase = """
        open struct Bb<T>
            public let t: T
            public init(t: T) => self.t = t@move
        struct Be<T> {z} : Bb<ref/T during z>
            public init(t: ref/T during z) : base(t) => ()
        """;

    internal const string Holder = """
        struct Hd<T>
            public let x: T
            public init(x: T) => self.x = x@move
        """;

    /// <summary>Which Type construction states "b outlives e".</summary>
    internal static readonly SourceRow[] Sources =
    [
        new("borrow", "group=stored var=+ layered") { Stored = "ref/i32 during {b}" },
        new("slotCo", "group=stored var=+ layered")
        {
            Declarations = """
                struct Co {a}
                    public let r: ref/i32 during a
                    public init(r: ref/i32 during a) => self.r = r
                """,
            Stored = "Co during {b}",
        },
        new("slotContra", "group=stored var=- layered")
        {
            Declarations = """
                struct Ct {a}
                    public let f: (ref/i32 during a) -> i32
                    public init(f: (ref/i32 during a) -> i32) => self.f = f@move
                """,
            Stored = "Ct during {b}",
        },
        new("slotInv", "group=stored var=0 layered")
        {
            Declarations = """
                struct Iv {a}
                    public let f: (ref/i32 during a) -> ref/i32 during a
                    public init(f: (ref/i32 during a) -> ref/i32 during a) => self.f = f@move
                """,
            Stored = "Iv during {b}",
        },
        new("phantom", "group=stored var=0 layered")
        {
            Declarations = """
                struct Mk<T>
                    public init() => ()
                """,
            Stored = "Mk<ref/i32 during {b}>",
        },
        new("enumPayload", "group=stored var=+ layered")
        {
            Declarations = """
                enum En {a}
                    One(ref/i32 during a)
                    Zero
                """,
            Stored = "En during {b}",
        },
        new("tuple", "group=stored var=+ layered") { Stored = "(ref/i32 during {b}, i32)" },
        new("fixedArray", "group=stored var=+ layered") { Stored = "[2 of ref/i32 during {b}]" },
        new("array", "group=stored var=+ layered") { Stored = "Array<ref/i32 during {b}>" },
        new("dictionary", "group=stored var=+ layered") { Stored = "Dictionary<i32, ref/i32 during {b}>" },
        new("raw", "group=stored var=0 layered") { Stored = "raw/(ref/i32 during {b})" },
        new("objPayload", "group=stored var=0 layered") { Declarations = Holder, Stored = "obj/Hd<ref/i32 during {b}>" },
        new("rcPayload", "group=stored var=+ layered") { Declarations = Holder, Stored = "rc/Hd<ref/i32 during {b}>" },
        new("loan", "group=stored var=+ layered") { Stored = "Loan<ref/i32 during {b}>" },
        new("heldResult", "group=held var=+ layered") { Stored = "() -> ref/i32 during {b}" },
        new("heldInput", "group=held var=- layered") { Stored = "(ref/i32 during {b}) -> i32" },
        new("abstractT", "group=abstract var=0 layered generic lentT")
        {
            Declarations = LendingValue,
            Stored = "T",
            StoredConcrete = "Vv during {b}",
            Generic = "T",
            Constraints = "T is Lend",
            Lent = "T",
            LentArgument = "Vv.init({ov})",
            Lending = "{v}.lend(.None)",
            Instance = "Vv during {b}",
        },
        new("abstractPair", "group=abstract var=0 layered generic lentT")
        {
            Declarations = LendingValue,
            Stored = "U",
            StoredConcrete = "Vv during {b}",
            Generic = "s/U",
            Constraints = """
                s is ref
                U is Lend
                """,
            Lent = "U",
            LentArgument = "Vv.init({ov})",
            Lending = "{v}.lend(.None)",
            Instance = "ref/(Vv during {b}) during {b}",
            CallerInput = "d0: s/U",
            CallerArgument = "d5@ref",
            CallerLocal = "let d5 = Vv.init({short})",
        },
        new("abstractPairLayer", "group=abstract var=0 own generic lentT")
        {
            Declarations = LendingValue,
            StoredConcrete = "Vv during {b}",
            Whole = "s/U during {e}",
            WholeConcrete = "ref/(Vv during {b}) during {e}",
            Generic = "s/U",
            Constraints = """
                s is ref
                U is Lend
                """,
            Lent = "U",
            LentArgument = "Vv.init({ov})",
            Lending = "{v}.lend(.None)",
            Instance = "ref/(Vv during {b}) during {b}",
            CallerInput = "d0: s/U",
            CallerArgument = "d5@ref",
            CallerLocal = "let d5 = Vv.init({short})",
        },
        new("abstractProjection", "group=abstract var=0 layered generic lentT")
        {
            Declarations = LendingValue + "\n" + """
                contract Src
                    associate Item
                struct St {c}
                    Self is Src
                    associate Item is Vv during c
                    public let q: ref/i32 during c
                    public init(q: ref/i32 during c) => self.q = q
                """,
            Stored = "T.(Src).Item",
            StoredConcrete = "Vv during {b}",
            Generic = "T",
            Constraints = """
                T is Src
                T.(Src).Item is Lend
                """,
            Lent = "T.(Src).Item",
            LentArgument = "Vv.init({ov})",
            Lending = "{v}.lend(.None)",
            Instance = "St during {b}",
        },
        new("projectionOfPair", "group=abstract var=0 layered generic lentT")
        {
            Declarations = LendingValue + "\n" + """
                contract Sr
                    associate Item
                    func low(x: Self.Item, w: Option<ref/Self.Item during k>) -> ref/i32 during k
                struct Sp<s/U>
                    s is owner or ref
                    U is Lend
                    Self is Sr
                    associate Item is s/U
                    public func low(x: s/U, w: Option<ref/(s/U) during k>) -> ref/i32 during k => x.lend(.None)
                """,
            Stored = "T.(Sr).Item",
            StoredConcrete = "s/U",
            Generic = "T",
            Constraints = "T is Sr",
            Lent = "T.(Sr).Item",
            LentArgument = "Vv.init({ov})",
            Lending = "T.low({v}@move, .None)",
            Instance = "Sp<s/U>",
            FrameInstance = "Sp<Vv during {b}>",
            CallerGeneric = "s/U",
            CallerConstraints = """
                s is owner or ref
                U is Lend
                """,
            CallerLent = "s/U",
        },
        new("projectionArgument", "group=premise var=0 layered generic noPremise")
        {
            Declarations = """
                contract Kx
                    associate X(step)
                struct Sx
                    Self is Kx
                    associate X(step) is i32
                """,
            Stored = "T.(Kx).X({b})",
            StoredConcrete = "i32",
            Generic = "T",
            Constraints = "T is Kx",
            Instance = "Sx",
        },
        new("typeClause", "group=clause var=+ own sets")
        {
            Declarations = """
                struct Dc {a, z}
                    origin a outlives z
                    public let x: ref/i32 during a
                    public let y: ref/i32 during z
                """,
            Whole = "Dc{{h}}",
            SetClauses = """
                origin {h}.a == {b}
                origin {h}.z == {e}
                """,
        },
        new("containerClause", "group=clause var=+ own sets")
        {
            Declarations = """
                struct Dn {a, z}
                    origin a outlives z
                    public struct In
                        public let x: ref/i32 during a
                        public let y: ref/i32 during z
                """,
            Whole = "(Dn{{h}}).In",
            SetClauses = """
                origin {h}.a == {b}
                origin {h}.z == {e}
                """,
        },
        new("fieldCondition", "group=formation var=+ own") { Declarations = StructWithField, Whole = "Rf<ref/i32 during {b}> during {e}" },
        new("fieldConditionAbstract", "group=formation var=0 own generic lentT")
        {
            Declarations = StructWithField + "\n" + LendingValue,
            StoredConcrete = "Vv during {b}",
            Whole = "Rf<T> during {e}",
            WholeConcrete = "Rf<Vv during {b}> during {e}",
            Generic = "T",
            Constraints = "T is Lend",
            Lent = "T",
            LentArgument = "Vv.init({ov})",
            Lending = "{v}.lend(.None)",
            Instance = "Vv during {b}",
        },
        new("payloadCondition", "group=formation var=+ own")
        {
            Declarations = """
                enum Ef<T> {z}
                    One(ref/T during z)
                    Zero
                """,
            Whole = "Ef<ref/i32 during {b}> during {e}",
        },
        new("baseCondition", "group=formation var=+ own") { Declarations = StructWithBase, Whole = "Be<ref/i32 during {b}> during {e}" },
        new("baseConditionAbstract", "group=formation var=0 own generic lentT")
        {
            Declarations = StructWithBase + "\n" + LendingValue,
            StoredConcrete = "Vv during {b}",
            Whole = "Be<T> during {e}",
            WholeConcrete = "Be<Vv during {b}> during {e}",
            Generic = "T",
            Constraints = "T is Lend",
            Lent = "T",
            LentArgument = "Vv.init({ov})",
            Lending = "{v}.lend(.None)",
            Instance = "Vv during {b}",
        },
        new("slice", "group=formation var=+ own") { Whole = "Slice<ref/i32 during {b}> during {e}" },
        new("ownClause", "group=own clauseOnly"),
        new("owned", "later group=capability generic lentT own constraintOnly")
        {
            Declarations = LendingValue,
            Generic = "T",
            Constraints = """
                T is Lend
                T is Owned
                """,
            Lent = "T",
            LentArgument = "Vv.init({ov})",
            Lending = "{v}.lend(.None)",
            Instance = "Vv during {b}",
        },
    ];
}
