// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Soundness;

// The Uses: how a program reaches the lender's contract, and with it the obligation to prove the relation. SPEC 15.3.7, 15.6.4.
internal static partial class FrameP
{
    // The lender as a function of the group.
    internal const string NamedLender = """
        func pick{gen}({par}){res}
            {+cls}
            {+body}
        """;

    /// <summary>The contract's form and the operation that reaches it.</summary>
    internal static readonly UseRow[] Uses =
    [
        new("call", "named defaults") { Lender = NamedLender, Call = "pick{inst}({args})" },
        new("method", "named defaults")
        {
            Lender = """
                struct M
                    public init() => ()
                    public func pick{gen}(self: ref/Self, {par}){res}
                        {+cls}
                        {+body}
                """,
            Call = "M.init().pick{inst}({args})",
        },
        new("typeFunction", "named defaults")
        {
            Lender = """
                struct M
                    public func pick{gen}({par}){res}
                        {+cls}
                        {+body}
                """,
            Call = "M.pick{inst}({args})",
        },
        new("init", "named defaults needsR noResultPlace noGen")
        {
            Lender = """
                struct H {z}
                    public let r: {R}
                    public init({par})
                        {+cls}
                        {+pre}
                        self.r = {val}
                """,
            Call = "H.init({args}).r",
        },
        new("initStore", "named defaults needsStore noResultPlace noGen")
        {
            Lender = """
                struct H
                    public init({par})
                        {+cls}
                        {+body}
                """,
            Call = "H.init({args})",
        },
        new("initGeneric", "named noResultPlace needsR genericOnly")
        {
            Lender = """
                struct H{gen} {z}
                    {+tcons}
                    public let r: {R}
                    public init({par})
                        {+rel}
                        {+pre}
                        self.r = {val}
                """,
            Call = "H{inst}.init({args}).r",
        },
        new("selfRequirement", "named selfOnly") { Call = "{va}.lend({aw})" },
        new("itemValue", "value") { Lender = NamedLender, Before = "let g = pick{inst}", Call = "g({args})" },
        new("erasedValue", "value types")
        {
            Lender = NamedLender,
            Before = """
                let g: ({ptypes}) -> {resc} = pick{inst}
                    {+tset}
                """,
            Call = "g({args})",
        },
        new("parameterValue", "value types")
        {
            Lender = NamedLender,
            Helper = """
                func app({apar}, g: ({ptypes}) -> {resc}){ares}
                    {+acls}
                    {+abody}
                """,
            Before = """
                let g: ({ptypes}) -> {resc} = pick{inst}
                    {+tset}
                """,
            Call = "app({aargs}, g@move)",
        },
        new("signatureParameter", "value types concreteLender step")
        {
            Lender = NamedLender,
            Call = "g({args})",
            CallerInput = "g: ({ptypes}) -> {resc}",
            CallerArgument = "pick",
            CallerSets = "{+tset}",
        },
        new("selfSolved", "named needsStore")
        {
            Lender = NamedLender,
            Helper = """
                func app<E>(f: ({ptypes}) -> E, {apar})
                    let r9 = f({anames})
                """,
            Call = "app(pick, {aargs})",
        },
        new("requirement", "named")
        {
            Lender = """
                contract K
                    func pick{gen}({par}){res}
                        {+cls}
                struct M
                    Self is K
                    public init() => ()
                    public func pick{gen}({par}){res}
                        {+cls}
                        {+body}
                """,
            Call = "C.pick{inst}({args})",
            CallerGeneric = "C",
            CallerInput = "t: ref/C",
            CallerArgument = "M.init()@ref",
            CallerConstraints = "C is K",
        },
        new("virtualCall", "named noGen")
        {
            Lender = """
                open struct Vb
                    public init() => ()
                    public virtual func pick(self: objref/Self, {par}){res}
                        {+cls}
                        {+body}
                """,
            Before = "let d0 = Vb.init()@obj",
            Call = "d0.pick({args})",
        },
        new("override", "named noGen")
        {
            Lender = """
                open struct Vb
                    public init() => ()
                    public virtual func pick(self: objref/Self, {par}){res}
                        {+cls}
                        {+body}
                struct Vd : Vb
                    public init() : base() => ()
                    override func pick(self: objref/Self, {par}){res}
                        {+cls}
                        {+body}
                """,
            Before = "let d0 = Vd.init()@obj",
            Call = "d0.pick({args})",
        },
        new("specialization", "named noGen")
        {
            Lender = """
                func pick<G0>(s0: G0, {par}){res}
                    {+cls}
                    {+body}
                specialize func pick<i32>(s0: i32, {par}){res}
                    {+body}
                """,
            Call = "pick(0, {args})",
        },
        new("defaultArgument", "named inHeader needsR")
        {
            Lender = NamedLender,
            Call = "rd@move",
            CallerInput = "rd: {Re} = pick{inst}({args}){dot}",
        },
        new("drop", "drop needsStore noResultPlace noGen")
        {
            Lender = """
                struct H {b, e, s}
                    origin e outlives s
                    origin b outlives s
                    {+dcls}
                    {+fields}
                    public init({cfpar})
                        {+inits}
                    drop
                        {+dbody}
                """,
            Call = "H.init({args})",
        },
        new("functionReference", "compare")
        {
            Lender = NamedLender,
            Before = """
                let g: ({rptypes}) -> {rresc} = pick{inst}
                    {+rtset}
                """,
            Call = "g({rargs})",
        },
        new("conformance", "compare")
        {
            Lender = """
                contract K
                    func pick{gen}({rpar}){rres}
                        {+rcls}
                struct M
                    Self is K
                    public init() => ()
                    public func pick{gen}({par}){res}
                        {+cls}
                        {+body}
                """,
            Call = "C.pick{inst}({rargs})",
            CallerGeneric = "C",
            CallerInput = "t: ref/C",
            CallerArgument = "M.init()@ref",
            CallerConstraints = "C is K",
        },
        new("conformanceGeneric", "compare genericOnly step")
        {
            Lender = """
                contract K{gen}
                    {+tcons}
                    func pick({rpar}){rres}
                        {+rrel}
                struct M{gen}
                    {+tcons}
                    Self is K{gen}
                    public init() => ()
                    public func pick({par}){res}
                        {+rel}
                        {+body}
                """,
            Call = "C.pick({rargs})",
            CallerGeneric = "C",
            CallerInput = "t: ref/C",
            CallerArgument = "M{cinst}.init()@ref",
            CallerConstraints = "C is K{inst}",
        },
        new("getter", "getter compare noGen oneOrigin")
        {
            Lender = """
                contract K
                    associate Item
                    property value: Self.Item has get
                struct H {b, e, q}
                    origin b outlives q
                    origin e outlives q
                    {+hcls}
                    Self is K
                    associate K.Item is ({rw}, ref/i32 during e)
                        {+rwset}
                    public let x: ref/i32 during b
                    public let y: ref/i32 during e
                    public let z: ref/i32 during q
                    public init(x: ref/i32 during b, y: ref/i32 during e, z: ref/i32 during q)
                        self.x = x
                        self.y = y
                        self.z = z
                    public computed value: ({cw}, ref/i32 during e)
                        {+cwset}
                        get() -> ({cw2}, ref/i32 during e)
                            {+cw2set}
                            return ({lit}, self.x)
                func readValue<T>(t: ref/T) -> T.(K).Item
                    T is K
                    return t.value
                """,
            Before = """
                let s0 = H.init({ov}, p, {ov})
                let i0 = readValue(s0@ref)
                """,
            Call = "i0.1",
        },
        new("closureCall", "closure")
        {
            Before = """
                let g = func [{caps}] ({par}) -> {cresc}
                    {+cbody}
                """,
            Call = "g({args})",
        },
        new("closureInPlace", "closure compare")
        {
            Before = """
                let g: ({rptypes}) -> {rresc} = func [{caps}] ({par}) -> {cresc}
                    {+cbody}
                """,
            Call = "g({rargs})",
        },
        new("closureFromLocal", "closure compare")
        {
            Before = """
                let c0 = func [{caps}] ({par}) -> {cresc}
                    {+cbody}
                let g: ({rptypes}) -> {rresc} = c0@move
                """,
            Call = "g({rargs})",
        },
    ];
}
