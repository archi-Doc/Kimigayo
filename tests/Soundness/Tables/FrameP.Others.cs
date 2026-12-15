// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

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
        new("receiver", "receiver")
        {
            Lender = """
                struct Rc {a}
                    public let q9: ref/i32 during a
                    public init(q9: ref/i32 during a) => self.q9 = q9
                    public func pick(self: ref/Self during z, {par}){res}
                        {+body}
                """,
            Call = "r0.pick({args})",
            CallerInput = "r0: ref/(Rc during m) during e",
            CallerArgument = "r1",
            Locals = """
                let r8 = Rc.init(one@ref)
                let r1 = r8@ref
                """,
        },
        new("result", "type result"),
        new("resultInner", "type result"),
        new("constraint", "type")
        {
            Declarations = """
                contract Cn<E>
                    func cn(self: ref/Self) -> i32
                struct Cz<E>
                    Self is Cn<E>
                    public init() => ()
                    public func cn(self: ref/Self) -> i32 => 0
                """,
        },
        new("clause", "clause"),
        new("container", "clause container")
        {
            Lender = """
                struct M {a, z}
                    origin a outlives z
                    public func pick{gen}({par}){res}
                        {+cls}
                        {+body}
                """,
        },
        new("field", "type field")
        {
            Declarations = """
                struct Fh {a, z}
                    public let w: {W}
                        {+Wset}
                """,
        },
        new("captured", "type captured"),
    ];

    /// <summary>How the lent borrow leaves the lender, and how the frame reads it.</summary>
    internal static readonly RouteRow[] Routes =
    [
        new("returned", "R")
        {
            Target = "ref/i32 during {e}",
            Result = "ref/i32 during {e}",
            Returned = "{u}",
            Locals = "let one: i32 = 1",
            Long = "one@ref",
            Initial = "one@ref",
            Read = "d@follow",
        },
        new("stored", "store")
        {
            Target = "uniq/(ref/i32 during {e})",
            TargetField = "uniq/(ref/i32 during {e}) during s",
            Store = "{p}@follow = {u}",
            LongValue = "p@follow",
            Locals = """
                let one: i32 = 1
                var slot: ref/i32 = one@ref
                """,
            Long = "slot@uniq",
            Read = "slot@follow",
        },
        new("inStruct", "R")
        {
            Declarations = """
                struct Kp {at}
                    Self is Copy
                    public let r: ref/i32 during at
                    public init(r: ref/i32 during at) => self.r = r
                """,
            Target = "ref/i32 during {e}",
            Result = "Kp during {e}",
            Returned = "Kp.init({u})",
            Locals = "let one: i32 = 1",
            Long = "one@ref",
            Initial = "Kp.init(one@ref)",
            Read = "d.r@follow",
        },
        new("closureBody", "R")
        {
            Target = "ref/i32 during {e}",
            Result = "ref/i32 during {e}",
            Before = "let c9 = func [{v}{mv}] () -> ref/i32 during {e} => {u}",
            Returned = "c9()",
            Locals = "let one: i32 = 1",
            Long = "one@ref",
            Initial = "one@ref",
            Read = "d@follow",
        },
        new("pushed", "store")
        {
            Target = "uniq/Array<ref/i32 during {e}>",
            TargetField = "uniq/Array<ref/i32 during {e}> during s",
            Store = "{p}.append({u})",
            LongValue = "p[0]",
            Locals = """
                let one: i32 = 1
                var slot: Array<ref/i32> = [one@ref]
                """,
            Long = "slot@uniq",
            Read = "slot[1]@follow",
        },
        new("erasedSink", "R")
        {
            Declarations = "func same(x: ref/i32 during a) -> ref/i32 during a => x",
            Target = "ref/i32 during {e}",
            HelperInput = "k0: (ref/i32 during {e}) -> ref/i32 during {e}",
            HelperArgument = "same",
            HelperUse = "k0@move",
            Result = "ref/i32 during {e}",
            Returned = "k0({u})",
            Locals = "let one: i32 = 1",
            Long = "one@ref",
            Initial = "one@ref",
            Read = "d@follow",
        },
    ];

    /// <summary>The borrow layer over the Source's Type {V}.</summary>
    internal static readonly LayerRow[] Layers =
    [
        new("ref", "target=+ outer=+") { Type = "ref/({V}) during {e}" },
        new("uniq", "target=0 outer=+") { Type = "uniq/({V}) during {e}" },
        new("objref", "target=+ outer=+") { Declarations = ObjectPayload, Type = "objref/Ob<{V}> during {e}" },
        new("objuniq", "target=0 outer=+") { Declarations = ObjectPayload, Type = "objuniq/Ob<{V}> during {e}" },
        new("pairRefUniq", "target=0 outer=+ binder")
        {
            Type = "s0/({V}) during {e}",
            TypeConcrete = "ref/({V}) during {e}",
            Generic = "s0/S0",
            Constraints = "s0 is ref or uniq",
            Instance = "ref/i32 during static",
        },
        new("-"),
    ];

    /// <summary>What stands around the layered Type {W}.</summary>
    internal static readonly PartsRow[] Parts =
    [
        new("option", "var=+") { Type = "Option<{W}>", Literal = ".None" },
        new("none", "later var=+ noLiteral") { Type = "{W}" },
        new("optionInTuple", "var=+") { Type = "(Option<{W}>, i32)", Literal = "(.None, 0)" },
        new("array", "var=+") { Type = "Array<{W}>", Literal = "[]" },
        new("raw", "var=0") { Type = "raw/({W})", Literal = "null" },
        new("structArgument", "var=0")
        {
            Declarations = """
                struct Ph<T>
                    public init() => ()
                """,
            Type = "Ph<{W}>",
            Literal = "Ph.init()",
        },
        new("contraArgument", "var=-")
        {
            Declarations = """
                struct Rd<T>
                    public let call: (T) -> i32
                    public init(call: (T) -> i32) => self.call = call@move
                """,
            Type = "Option<Rd<{W}>>",
            Literal = ".None",
        },
        new("functionResult", "var=+ noPremise")
        {
            Declarations = "func noRes<T>() -> Option<() -> T> => .None",
            Type = "Option<() -> {W}>",
            Literal = ".None",
        },
        new("functionInput", "var=- noPremise") { Type = "Option<(Option<{W}>) -> i32>", Literal = ".None" },
        new("-"),
    ];

    /// <summary>The form of the short borrow's input.</summary>
    internal static readonly LentRow[] Lents =
    [
        new("shared") { Type = "ref/i32 during {b}" },
        new("fixed", "fixed") { Type = "uniq/(ref/i32 during {b})", FieldType = "uniq/(ref/i32 during {b}) during s", Lending = "{v}@follow" },
        new("omitted", "omitted") { Type = "ref/i32 during {b}" },
        new("perCall", "perCall") { Type = "ref/i32 during {b}" },
    ];

    /// <summary>The argument at the input that states the relation.</summary>
    internal static readonly EvidenceRow[] Evidences =
    [
        new("literal"),
        new("place", "weak"),
        new("join"),
        new("default", "default"),
        new("callResult"),
        new("annotatedLet"),
        new("inferredLet"),
        new("slotOfClosureInput", "slot") { Declarations = SlotOfInput, Before = "let w1 = viaInput(func [] (x7: {w}) -> i32 => 0)" },
        new("slotOfBoundInput", "slot")
        {
            Declarations = """
                func viaBound<E, F>(f: F) -> Option<E>
                    F is Callable<(E) -> i32>
                    return .None
                """,
            Before = "let w1 = viaBound(func [] (x7: {w}) -> i32 => 0)",
        },
        new("slotOfConstructor", "slot")
        {
            Declarations = """
                struct Sl<E>
                    public let f: (E) -> i32
                    public init(f: (E) -> i32) => self.f = f@move
                    public func get(self: ref/Self) -> Option<E> => .None
                """,
            Before = """
                let w2 = Sl.init(func [] (x7: {w}) -> i32 => 0)
                let w1 = w2.get()
                """,
        },
        new("slotOfParameterInput", "slot")
        {
            Declarations = SlotOfInput,
            Before = "let w1 = viaInput(f7@move)",
            CallerInput = "f7: ({w}) -> i32",
            CallerArgument = "zero7",
            Function = "func zero7(x7: {w}) -> i32 => 0",
        },
        new("slotOfArrayElement", "slot")
        {
            Declarations = "func viaArray<E>(f: Array<(E) -> i32>) -> Option<E> => .None",
            Before = "let w1 = viaArray([f7@move, g7@move])",
            CallerInput = """
                f7: ({w}) -> i32
                g7: ({w}) -> i32
                """,
            CallerArgument = """
                zero7
                zero7
                """,
            Function = "func zero7(x7: {w}) -> i32 => 0",
        },
        new("slotOfResult", "slot")
        {
            Declarations = "func viaResult<E>(f: (ref/i32 during x, ref/i32 during y) -> E, x8: ref/i32 during x, x9: ref/i32 during y) -> E => f(x8, x9)",
            Before = "let w1 = viaResult(mk7, {o8}, {q9})",
            Function = """
                func mk7(x8: ref/i32, x9: ref/i32) -> Option<{w}>
                    {+wset}
                    return .None
                """,
            FunctionOrigins = new("x8", "x9"),
        },
        new("-"),
    ];

    /// <summary>Where the use stands.</summary>
    internal static readonly CallerRow[] Callers =
    [
        new("plain"),
        new("generic") { Generic = "G", Input = "g0: G", Argument = "0" },
        new("pair") { Generic = "s1/G", Input = "g0: s1/G", Argument = "0" },
        new("method"),
        new("closure"),
        new("abstract", "abstract"),
        new("nested"),
    ];

    /// <summary>How the short storage ends.</summary>
    internal static readonly DeathRow[] Deaths =
    [
        new("frame"),
        new("block")
        {
            Text = """
                if one == 1
                    var short: i32 = 7
                    {+locals}
                    {get}{call}
                    short = 9
                """,
        },
        new("loop")
        {
            Text = """
                for i in 0..2
                    var short: i32 = 7 + i
                    {+locals}
                    {get}{call}
                    short = 9
                """,
        },
        new("heapOwner")
        {
            Short = "own[0]@ref",
            Text = """
                var own: Array<i32> = [7, 7]
                {+locals}
                {get}{call}
                own = [9, 9, 9]
                """,
        },
    ];
}
