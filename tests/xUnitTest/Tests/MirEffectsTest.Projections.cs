// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

/// <summary>A4's effects on projections (SPEC 15.6.4; docs/dev/DECISIONS.md R4-M76, R7-M583): a summary keeps a parameter-dependent effect
/// on a projection, and the caller's premises classify it.</summary>
public sealed partial class MirEffectsTest
{
    private const string DeepTree = "contract Tree[9]\n    associate Child is Tree\n    func child(self: ref/Self) -> Option<Self.Child>\n        effect confined\n";

    private const string CopyTree = DeepTree + "contract CopyTree[9]: Tree, Copy\n    Self.(Tree).Child is CopyTree\n";

    private const string BoxedItem = "contract Box\n    associate Inner\n    func inner(self: ref/Self) -> Self.Inner\n        effect confined\n" +
        "contract Tree3[9]\n    associate Child is Tree3\n    associate Item is Box\n    func item(self: ref/Self) -> Self.Item\n        effect confined\n" +
        "group G\n    public func peek<T>(node: ref/T)\n        T is Tree3\n        T.(Tree3).Item is Copy\n        let inner = node.item().inner()\n";

    // k<U: Tree> destroys U; h<T> calls k with T.Child under its premise, which follows.
    private const string Destroyer = CopyTree + "group H\n    public func k<U>(u: U)\n        U is Tree[0]\n        ()\n    public func h<T>(t: ref/T)\n";

    private const string DestroyerBody = "        match t.child()\n            .Some(let next) => H.k(next@move)\n            .None => return\n";

    private const string SelfRecursion = CopyTree + "group H\n    public func f<T>(t: ref/T, budget: i32)\n        T is Tree\n        if budget == 0 => return\n" +
        "        match t.child()\n            .Some(let next) => ()\n            .None => return\n        H.f<T>(t, budget - 1)\n";

    private const string Swap = "contract Source\n    associate Item\n    func make(self: ref/Self) -> Self.Item\n        effect confined\n" +
        "group Ping\n    public func ping<L, R>(left: ref/L, right: ref/R, budget: i32)\n        L is Source\n        R is Source\n" +
        "        if budget == 0 => return\n        let item = left.make()\n        Ping.ping(right, left, budget - 1)\n" +
        "struct Name\n    Self is Source\n    public var n: i32 = 0\n    public func make(self: ref/Self) -> string => \"name\"\n";

    private const string Chain = "contract C1\n    associate A1 is C2\n    func a(self: ref/Self) -> Self.A1\n        effect confined\n" +
        "contract C2\n    associate A2 is C3\n    func a(self: ref/Self) -> Self.A2\n        effect confined\n" +
        "contract C3\n    associate A3\n    func a(self: ref/Self) -> Self.A3\n        effect confined\n" +
        "group G\n    public func f<T>(t: ref/T, budget: i32)\n        T is C1\n        if budget == 0 => return\n        let x = t.a().a().a()\n" +
        "        G.f<T>(t, budget - 1)\nstruct L2\n    Self is C3\n    associate C3.A3 is i32\n    public var n: i32 = 0\n" +
        "    public func a(self: ref/Self) -> i32 => 1\nstruct L1\n    Self is C2\n    associate C2.A2 is L2\n    public var n: i32 = 0\n" +
        "    public func a(self: ref/Self) -> L2 => L2.init()\nstruct L0\n    Self is C1\n    associate C1.A1 is L1\n    public var n: i32 = 0\n" +
        "    public func a(self: ref/Self) -> L1 => L1.init()\n";

    // Every effect that the caller's premises classify is kept to the call: T.Item.Inner, whose base T.Item is a Box, under premises that make
    // it Copy; a destroyer of T.Child, under Tree and under CopyTree (a destruction proven Copy under the summary's premises), and a recursion
    // on T itself, under CopyTree; and effects on projections swapped between calls or along a chain of distinct Contracts.
    [Theory]
    [InlineData(BoxedItem, "        U is Tree3\n        U is Copy\n        U.(Tree3).Item is Copy\n        U.(Tree3).Item.(Box).Inner is Copy\n", "G.peek(node@ref)")]
    [InlineData(Destroyer + "        T is Tree\n" + DestroyerBody, "        U is CopyTree\n", "H.h(node@ref)")]
    [InlineData(Destroyer + "        T is CopyTree\n" + DestroyerBody, "        U is CopyTree\n", "H.h(node@ref)")]
    [InlineData(SelfRecursion, "        U is CopyTree\n", "H.f(node@ref, 2)")]
    [InlineData(Swap, "        U is Copy\n", "let a = Name.init()\n        let b = Name.init()\n        Ping.ping(a@ref, b@ref, 2)")]
    [InlineData(Chain, "        U is Copy\n", "let l = L0.init()\n        G.f(l@ref, 2)")]
    public void AnEffectOnAProjectionIsClassifiedByTheCaller(string declarations, string premises, string call)
        => Assert.Equal(
            Expected(string.Empty),
            Problems(ContractChain.Expand(declarations + "contract Visit\n    func visit<U>(self: ref/Self, node: U)\n" + premises + "        effect confined\nstruct V\n" +
                "    Self is Visit\n    public func visit<U>(self: ref/Self, node: U)\n" + premises + $"        {call}\n")));
}
