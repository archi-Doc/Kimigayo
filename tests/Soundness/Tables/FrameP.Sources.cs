// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

#pragma warning disable SA1118 // Parameter should not span multiple lines: a row holds program texts.

namespace Soundness;

// The Sources: the Type constructions whose well-formedness, clause or parts state the relation. SPEC 15.3.2 to 15.3.5, 15.6.1.
internal static partial class FrameP
{
    // A value that lends its borrow only through a requirement, so that a lender over T needs no other fact of T.
    internal const string LendingValue = """
        contract Lend
            func lend {origin x} (self: ref/Self, w: Option<ref{x}/Self>) -> ref{x}/i32
        struct Vv {origin a}
            Self is Lend
            public let r: ref{a}/i32
            public init(r: ref{a}/i32) => self.r = r
            public func lend {origin x} (self: ref/Self, w: Option<ref{x}/Self>) -> ref{x}/i32 => self.r
        """;

    internal const string StructWithField = """
        struct Rf<T> {origin z}
            public let d: ref{z}/T
        """;

    internal const string StructWithBase = """
        open struct Bb<T>
            public let t: T
            public init(t: T) => self.t = t@move
        struct Be<T> {origin z} : Bb<ref{z}/T>
            public init(t: ref{z}/T) : base(t) => ()
        """;

    internal const string Holder = """
        struct Hd<T>
            public let x: T
            public init(x: T) => self.x = x@move
        """;

    /// <summary>Which Type construction states "b outlives e".</summary>
    internal static readonly SourceRow[] Sources =
    [
        new("borrow", "group=stored layered", Stored: "ref{$(b)}/i32"),
        new(
            "slotCo",
            "group=stored layered",
            Declarations: """
                struct Co {origin a}
                    public let r: ref{a}/i32
                    public init(r: ref{a}/i32) => self.r = r
                """,
            Stored: "Co{$(b)}"),
        new(
            "slotContra",
            "group=stored var=- layered",
            Declarations: """
                struct Ct {origin a}
                    public let f: (ref{a}/i32) -> i32
                    public init(f: (ref{a}/i32) -> i32) => self.f = f@move
                """,
            Stored: "Ct{$(b)}"),
        new(
            "slotInv",
            "group=stored var=0 layered",
            Declarations: """
                struct Iv {origin a}
                    public let f: (ref{a}/i32) -> ref{a}/i32
                    public init(f: (ref{a}/i32) -> ref{a}/i32) => self.f = f@move
                """,
            Stored: "Iv{$(b)}"),
        new(
            "phantom",
            "group=stored var=0 layered",
            Declarations: """
                struct Mk<T>
                    public init() => ()
                """,
            Stored: "Mk<ref{$(b)}/i32>"),
        new(
            "enumPayload",
            "group=stored layered",
            Declarations: """
                enum En {origin a}
                    One(ref{a}/i32)
                    Zero
                """,
            Stored: "En{$(b)}"),
        new("tuple", "group=stored layered", Stored: "(ref{$(b)}/i32, i32)"),
        new("fixedArray", "group=stored layered", Stored: "[2 of ref{$(b)}/i32]"),
        new("array", "group=stored layered", Stored: "Array<ref{$(b)}/i32>"),
        new("dictionary", "group=stored layered", Stored: "Dictionary<i32, ref{$(b)}/i32>"),
        new("raw", "group=stored var=0 layered", Stored: "raw/ref{$(b)}/i32"),
        new("objPayload", "group=stored var=0 layered", Declarations: Holder, Stored: "obj/Hd<ref{$(b)}/i32>"),
        new("rcPayload", "group=stored layered", Declarations: Holder, Stored: "rc/Hd<ref{$(b)}/i32>"),
        new("loan", "group=stored layered", Stored: "Loan<ref{$(b)}/i32>"),
        new("heldResult", "group=held layered", Stored: "() -> ref{$(b)}/i32"),
        new("heldInput", "group=held var=- layered", Stored: "(ref{$(b)}/i32) -> i32"),
        new(
            "abstractT",
            "group=abstract var=0 layered generic lentT",
            Declarations: LendingValue,
            Stored: "T",
            StoredConcrete: "Vv{$(b)}",
            Generic: "T",
            Constraints: "T is Lend",
            Lent: "T",
            Instance: "Vv{$(b)}"),
        new(
            "abstractPair",
            "group=abstract var=0 layered generic lentT",
            Declarations: LendingValue,
            Stored: "U",
            StoredConcrete: "Vv{$(b)}",
            Generic: "s/U",
            Constraints: """
                s is ref
                U is Lend
                """,
            Lent: "U",
            Instance: "ref{$(b)}/Vv{$(b)}",
            CallerInputs: [new("d0", "s/U", "d5@ref")],
            CallerLocal: "let d5 = Vv.init($(short))"),
        new(
            "abstractPairLayer",
            "group=abstract var=0 generic lentT",
            Declarations: LendingValue,
            StoredConcrete: "Vv{$(b)}",
            Whole: "s{$(e)}/U",
            WholeConcrete: "ref{$(e)}/Vv{$(b)}",
            Generic: "s/U",
            Constraints: """
                s is ref
                U is Lend
                """,
            Lent: "U",
            Instance: "ref{$(b)}/Vv{$(b)}",
            CallerInputs: [new("d0", "s/U", "d5@ref")],
            CallerLocal: "let d5 = Vv.init($(short))"),
        new(
            "abstractProjection",
            "group=abstract var=0 layered generic lentT",
            Declarations: LendingValue + "\n" + """
                contract Src
                    associate Item
                struct St {origin c}
                    Self is Src
                    associate Item is Vv{c}
                    public let q: ref{c}/i32
                    public init(q: ref{c}/i32) => self.q = q
                """,
            Stored: "T.(Src).Item",
            StoredConcrete: "Vv{$(b)}",
            Generic: "T",
            Constraints: """
                T is Src
                T.(Src).Item is Lend
                """,
            Lent: "T.(Src).Item",
            Instance: "St{$(b)}"),
        new(
            "projectionOfPair",
            "group=abstract var=0 layered generic lentT",
            Declarations: LendingValue + "\n" + """
                contract Sr
                    associate Item
                    func low {origin k} (x: Self.Item, w: Option<ref{k}/Self.Item>) -> ref{k}/i32
                struct Sp<s/U>
                    s is owner or ref
                    U is Lend
                    Self is Sr
                    associate Item is s/U
                    public func low {origin k} (x: s/U, w: Option<ref{k}/(s/U)>) -> ref{k}/i32 => x.lend(.None)
                """,
            Stored: "T.(Sr).Item",
            StoredConcrete: "s/U",
            Generic: "T",
            Constraints: "T is Sr",
            Lent: "T.(Sr).Item",
            Lending: "T.low($(v)@move, .None)",
            Instance: "Sp<s/U>",
            FrameInstance: "Sp<Vv{$(b)}>",
            CallerGeneric: "s/U",
            CallerConstraints: """
                s is owner or ref
                U is Lend
                """,
            CallerLent: "s/U"),
        new(
            "projectionArgument",
            "group=premise var=0 layered generic noPremise",
            Declarations: """
                contract Kx
                    associate X{origin step}
                struct Sx
                    Self is Kx
                    associate X{_} is i32
                """,
            Stored: "T.(Kx).X{$(b)}",
            StoredConcrete: "i32",
            Generic: "T",
            Constraints: "T is Kx",
            Instance: "Sx"),
        new(
            "typeClause",
            "group=clause slots",
            Declarations: """
                struct Dc {origin a, origin z}
                    a outlives z
                    public let x: ref{a}/i32
                    public let y: ref{z}/i32
                """,
            Whole: "Dc$(h)",
            Slots: "{a: $(b), z: $(e)}"),
        new(
            "containerClause",
            "group=clause slots",
            Declarations: """
                struct Dn {origin a, origin z}
                    a outlives z
                    public struct In
                        public let x: ref{a}/i32
                        public let y: ref{z}/i32
                """,
            Whole: "Dn$(h).In",
            Slots: "{a: $(b), z: $(e)}"),
        new("fieldCondition", "group=formation", Declarations: StructWithField, Whole: "Rf<ref{$(b)}/i32>{$(e)}"),
        new(
            "fieldConditionAbstract",
            "group=formation var=0 generic lentT",
            Declarations: StructWithField + "\n" + LendingValue,
            StoredConcrete: "Vv{$(b)}",
            Whole: "Rf<T>{$(e)}",
            WholeConcrete: "Rf<Vv{$(b)}>{$(e)}",
            Generic: "T",
            Constraints: "T is Lend",
            Lent: "T",
            Instance: "Vv{$(b)}"),
        new(
            "payloadCondition",
            "group=formation",
            Declarations: """
                enum Ef<T> {origin z}
                    One(ref{z}/T)
                    Zero
                """,
            Whole: "Ef<ref{$(b)}/i32>{$(e)}"),
        new("baseCondition", "group=formation", Declarations: StructWithBase, Whole: "Be<ref{$(b)}/i32>{$(e)}"),
        new(
            "baseConditionAbstract",
            "group=formation var=0 generic lentT",
            Declarations: StructWithBase + "\n" + LendingValue,
            StoredConcrete: "Vv{$(b)}",
            Whole: "Be<T>{$(e)}",
            WholeConcrete: "Be<Vv{$(b)}>{$(e)}",
            Generic: "T",
            Constraints: "T is Lend",
            Lent: "T",
            Instance: "Vv{$(b)}"),
        new("slice", "group=formation", Whole: "Slice<ref{$(b)}/i32>{$(e)}"),
        new("ownClause", "group=own"),
    ];
}
