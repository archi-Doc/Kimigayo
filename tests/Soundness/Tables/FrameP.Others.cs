// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

#pragma warning disable SA1118 // Parameter should not span multiple lines: a row holds program texts.

namespace Soundness;

// The axes beside Source and Use. The row "-" is the value of an axis that does not apply.
internal static partial class FrameP
{
    internal const string ObjectPayload = """
        struct Ob<T>
            public let x: T
            public init(x: T) => self.x = x@move
        """;

    internal const string SlotOfInput = "func viaInput<E>(f: (E) -> i32) -> Option<E> => .None";

    /// <summary>The term of the contract that states the relation.</summary>
    internal static readonly PositionRow[] Positions =
    [
        new("input", "type"),
        new(
            "receiver",
            Lender: """
                struct Rc {origin a}
                    public let q9: ref{a}/i32
                    public init(q9: ref{a}/i32) => self.q9 = q9
                    public func pick(self: ref{z}/Self, $(par))$(res)
                        $(+body)
                """,
            Call: "r0.pick($(args))",
            CallerInputs: [new("r0", "ref{e}/Rc{m}", "r1")],
            Locals: """
                let r8 = Rc.init(one@ref)
                let r1 = r8@ref
                """),
        new("result", "type result"),
        new("resultInner", "type result"),
        new(
            "constraint",
            "type",
            Declarations: """
                contract Cn<E>
                    func cn(self: ref/Self) -> i32
                struct Cz<E>
                    Self is Cn<E>
                    public init() => ()
                    public func cn(self: ref/Self) -> i32 => 0
                """),
        new("clause", "clause"),
        new(
            "container",
            "clause",
            Lender: """
                struct M {origin a, origin z}
                    origin a outlives z
                    public func pick$(gen)($(par))$(res)
                        $(+cls)
                        $(+body)
                """,
            Pick: "M.pick"),
        new(
            "field",
            "type",
            Declarations: """
                struct Fh {origin a, origin z}
                    public let w: $(W)
                """),
        new("captured", "type"),
    ];

    /// <summary>How the lent borrow leaves the lender, and how the frame reads it.</summary>
    internal static readonly RouteRow[] Routes =
    [
        new("returned", Target: "ref{$(e)}/i32", Result: "ref{$(e)}/i32", Returned: "$(u)", Locals: "let one: i32 = 1", Long: "one@ref", Initial: "one@ref", Read: "d@follow"),
        new(
            "stored",
            "store",
            Target: "uniq/ref{$(e)}/i32",
            TargetField: "uniq{s}/ref{$(e)}/i32",
            Store: "$(p)@follow = $(u)",
            LongValue: "p@follow",
            Locals: """
                let one: i32 = 1
                var slot: ref/i32 = one@ref
                """,
            Long: "slot@uniq",
            Read: "slot@follow"),
        new(
            "inStruct",
            Declarations: """
                struct Kp {origin at}
                    Self is Copy
                    public let r: ref{at}/i32
                    public init(r: ref{at}/i32) => self.r = r
                """,
            Target: "ref{$(e)}/i32",
            Result: "Kp{$(e)}",
            Returned: "Kp.init($(u))",
            Locals: "let one: i32 = 1",
            Long: "one@ref",
            Initial: "Kp.init(one@ref)",
            Read: "d.r@follow"),
        new(
            "closureBody",
            Target: "ref{$(e)}/i32",
            Result: "ref{$(e)}/i32",
            Before: "let c9 = func [$(v)$(mv)] () -> ref{$(e)}/i32 => $(u)",
            Returned: "c9()",
            Locals: "let one: i32 = 1",
            Long: "one@ref",
            Initial: "one@ref",
            Read: "d@follow"),
        new(
            "pushed",
            "store",
            Target: "uniq/Array<ref{$(e)}/i32>",
            TargetField: "uniq{s}/Array<ref{$(e)}/i32>",
            Store: "$(p).append($(u))",
            LongValue: "p[0]",
            Locals: """
                let one: i32 = 1
                var slot: Array<ref/i32> = [one@ref]
                """,
            Long: "slot@uniq",
            Read: "slot[1]@follow"),
        new(
            "erasedSink",
            Declarations: "func same(x: ref{origin a}/i32) -> ref{a}/i32 => x",
            Target: "ref{$(e)}/i32",
            Helper: new("k0", "(ref{$(e)}/i32) -> ref{$(e)}/i32", "same"),
            HelperUse: "k0@move",
            Result: "ref{$(e)}/i32",
            Returned: "k0($(u))",
            Locals: "let one: i32 = 1",
            Long: "one@ref",
            Initial: "one@ref",
            Read: "d@follow"),
    ];

    /// <summary>The borrow layer over the Source's Type $(V).</summary>
    internal static readonly LayerRow[] Layers =
    [
        new("ref", Type: "ref{$(e)}/($(V))"),
        new("uniq", "target=0", Type: "uniq{$(e)}/($(V))"),
        new("objref", Declarations: ObjectPayload, Type: "objref{$(e)}/Ob<$(V)>"),
        new("objuniq", "target=0", Declarations: ObjectPayload, Type: "objuniq{$(e)}/Ob<$(V)>"),
        new(
            "pairRefUniq",
            "target=0 binder",
            Type: "s0{$(e)}/($(V))",
            TypeConcrete: "ref{$(e)}/($(V))",
            Generic: "s0/S0",
            Constraints: "s0 is ref or uniq",
            Instance: "ref{static}/i32"),
        new("-"),
    ];

    /// <summary>What stands around the layered Type $(W).</summary>
    internal static readonly PartsRow[] Parts =
    [
        new("option", Type: "Option<$(W)>", Literal: ".None"),
        new("optionInTuple", Type: "(Option<$(W)>, i32)", Literal: "(.None, 0)"),
        new("array", Type: "Array<$(W)>", Literal: "[]"),
        new("raw", "var=0", Type: "raw/($(W))", Literal: "null"),
        new(
            "structArgument",
            "var=0",
            Declarations: """
                struct Ph<T>
                    public init() => ()
                """,
            Type: "Ph<$(W)>",
            Literal: "Ph.init()"),
        new(
            "contraArgument",
            "var=-",
            Declarations: """
                struct Rd<T>
                    public let call: (T) -> i32
                    public init(call: (T) -> i32) => self.call = call@move
                """,
            Type: "Option<Rd<$(W)>>",
            Literal: ".None"),
        new("functionResult", "noPremise", Type: "Option<() -> $(W)>", Literal: ".None"),
        new("functionInput", "var=- noPremise nestedInput", Type: "Option<(Option<$(W)>) -> i32>", Literal: ".None"),
        new("-"),
    ];

    /// <summary>The form of the short borrow's input.</summary>
    internal static readonly LentRow[] Lents =
    [
        new("shared", "ref{$(b)}/i32"),
        new("fixed", "uniq/ref{$(b)}/i32", FieldType: "uniq{s}/ref{$(b)}/i32", Lending: "$(v)@follow"),
        new("omitted", "ref{$(b)}/i32"),
        new("perCall", "ref{$(b)}/i32"),
    ];

    /// <summary>The argument at the input that states the relation.</summary>
    internal static readonly EvidenceRow[] Evidences =
    [
        new("literal"),
        new("place"),
        new("join"),
        new("default"),
        new("callResult"),
        new("annotatedLet"),
        new("inferredLet"),
        new("slotOfClosureInput", "slot", Declarations: SlotOfInput, Before: "let w1 = viaInput(func [] (x7: $(w)) -> i32 => 0)"),
        new(
            "slotOfBoundInput",
            "slot",
            Declarations: """
                func viaBound<E, F>(f: F) -> Option<E>
                    F is Callable<(E) -> i32>
                    return .None
                """,
            Before: "let w1 = viaBound(func [] (x7: $(w)) -> i32 => 0)"),
        new(
            "slotOfConstructor",
            "slot",
            Declarations: """
                struct Sl<E>
                    public let f: (E) -> i32
                    public init(f: (E) -> i32) => self.f = f@move
                    public func get(self: ref/Self) -> Option<E> => .None
                """,
            Before: """
                let w2 = Sl.init(func [] (x7: $(w)) -> i32 => 0)
                let w1 = w2.get()
                """),
        new(
            "slotOfParameterInput",
            "slot",
            Declarations: SlotOfInput,
            Before: "let w1 = viaInput(f7@move)",
            CallerInputs: [new("f7", "($(w)) -> i32", "zero7")],
            Function: "func zero7(x7: $(w)) -> i32 => 0"),
        new(
            "slotOfArrayElement",
            "slot",
            Declarations: "func viaArray<E>(f: Array<(E) -> i32>) -> Option<E> => .None",
            Before: "let w1 = viaArray([f7@move, g7@move])",
            CallerInputs: [new("f7", "($(w)) -> i32", "zero7"), new("g7", "($(w)) -> i32", "zero7")],
            Function: "func zero7(x7: $(w)) -> i32 => 0"),
        new(
            "slotOfResult",
            "slot",
            Declarations: "func viaResult<E>(f: (ref{x}/i32, ref{y}/i32) -> E, x8: ref{origin x}/i32, x9: ref{origin y}/i32) -> E => f(x8, x9)",
            Before: "let w1 = viaResult(mk7, $(o8), $(q9))",
            Function: "func mk7(x8: ref/i32, x9: ref/i32) -> Option<$(w)> => .None",
            FunctionOrigins: new("x8", "x9")),
        new("-"),
    ];

    /// <summary>Where the use stands.</summary>
    internal static readonly CallerRow[] Callers =
    [
        new("plain"),
        new("generic", "G", new("g0", "G", "0")),
        new("pair", "s1/G", new("g0", "s1/G", "0")),
        new("method"),
        new("closure"),
        new("abstract"),
        new("nested"),
    ];

    /// <summary>How the short storage ends.</summary>
    internal static readonly DeathRow[] Deaths =
    [
        new("frame"),
        new(
            "block",
            Text: """
                if one == 1
                    var short: i32 = 7
                    $(+locals)
                    $(get)$(call)
                    short = 9
                """),
        new(
            "loop",
            Text: """
                for i in 0..2
                    var short: i32 = 7 + i
                    $(+locals)
                    $(get)$(call)
                    short = 9
                """),
        new(
            "heapOwner",
            Short: "own[0]@ref",
            Text: """
                var own: Array<i32> = [7, 7]
                $(+locals)
                $(get)$(call)
                own = [9, 9, 9]
                """),
    ];
}
