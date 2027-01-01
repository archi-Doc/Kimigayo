// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// SPEC 8.1.1, 8.2.3, 8.3.2 (PLAN G4291): what a Contract says of a pair's target is said of the target of the Type that its argument names, whatever the name: a projection
// that a binding selects is normalized before the split, and `Show<W>` is `Show<s/U>` where a clause makes `W` one with `s/U`.
public partial class TypeIdentityTest
{
    private const string SaidTargets = "contract Source\n    associate Item\ncontract Tag\n    func tag(self: ref/Self) -> i32\nstruct Plain\n    public init() => ()\n" +
        "struct Inner<s/U>\n    Self is Source\n    associate Item is s/U\n    public init() => ()\nstruct Ask\n    public func tagged<T is Tag>(x: ref/T) -> ()\n        return\n" +
        "    public func whole<T is i32>(x: ref/T) -> ()\n        return\n    public func same<T>(a: ref/T, b: ref/T) -> ()\n        return\n";

    // Fail-before: UnprovenConstraint_Kd at the clause where the name is a projection that a binding selects, and at each use where any name but `s/U` stands.
    [Theory]
    [InlineData("    U is i32\n", "let y: i32 = u@follow + 1")]
    [InlineData("    U is i32\n", "Ask.whole(u)")]
    [InlineData("    U is Tag\n", "let y = u.tag()")]
    [InlineData("    U is Tag\n", "Ask.tagged(u)")]
    [InlineData("    U is Copy\n", "let y: U = u@follow")]
    [InlineData("    U is ObjectPayload\n", "let y: Option<obj/U> = .None")]
    [InlineData("    U is Owned\n", "let y: Option<ref{static}/U> = .None")]
    [InlineData("    U is V\n", "let y: ref/V = u")]
    [InlineData("    U is V\n", "Ask.same(u, v)")]
    [InlineData("    U is Option<V>\n", "let y: ref/Option<V> = u")]
    public void WhatIsSaidOfATargetIsSaidByEveryName(string said, string use)
    {
        foreach (var (name, slots, part) in SaidNames)
        {
            foreach (var body in new[] { "return", use })
            {
                var source = Said(said, name, slots, part, body);
                Assert.Equal((source, string.Empty), (source, SaidCodes(source)));
            }
        }
    }

    // The use needs what is said, and of this pair; a clause of the scope that says otherwise is contradictory evidence. Every name has the record of `s/U`.
    [Theory]
    [InlineData("U is i32", "let y: i32 = u@follow + 1", "UnprovenConstraint_Kd", "U is string")]
    [InlineData("U is Tag", "let y = u.tag()", "UnresolvedBinding_Kd", "U is Plain")]
    [InlineData("U is Copy", "let y: U = u@follow", "TransferRequired_Kd", "U is string")]
    [InlineData("U is Owned", "let y: Option<ref{static}/U> = .None", "UnprovenOriginRelation_Kd", null)]
    [InlineData("U is V", "let y: ref/V = u", "TypeMismatch_Kd", null)]
    [InlineData("U is Option<V>", "let y: ref/Option<V> = u", "TypeMismatch_Kd", "U is Plain")]
    public void WhatIsSaidOfATargetIsSaidOfNoOther(string said, string use, string code, string? other)
    {
        foreach (var (name, slots, part) in SaidNames)
        {
            var none = Said(string.Empty, name, slots, part, use);
            Assert.Equal((none, code), (none, SaidCodes(none)));
            if (name != "Self.Item")
            {
                var apart = Said($"    {said}\n", name.Replace("s/U", "t/N", StringComparison.Ordinal), slots.Replace("s/U", "t/N", StringComparison.Ordinal), part.Replace("s/U", "t/N", StringComparison.Ordinal), use);
                Assert.Equal((apart, code), (apart, SaidCodes(apart)));
            }

            if (other is not null)
            {
                var both = Said($"    {said}\n", name, slots, part, "return", $"{other}\n");
                Assert.Equal((both, "InvalidConstraint_Kd"), (both, SaidCodes(both)));
            }
        }
    }

    // SPEC 8.1.1: the target of a written layer is its referent, that of a value Type the Type itself; two names of one Type have one target and one head, and a Type that a
    // clause builds over its own target is infinite where it is a value (8.2.3, Cycles).
    [Theory]
    [InlineData("<U, Q is Source, P is Show<Q.Item>>(l: ref/U, u: ref/U, p: ref/P)", "Q.Item is ref{l}/U\n    let y: i32 = u@follow", "U is i32", "")]
    [InlineData("<U, Q is Source, P is Show<Q.Item>>(u: ref/U, p: ref/P)", "Q.Item is raw/U\n    let y: i32 = u@follow", "U is i32", "")]
    [InlineData("<Q is Source, P is Show<Q.Item>>(p: ref/P)", "Q.Item is i32\n    return", "U is i32", "")]
    [InlineData("<Q is Source, P is Show<Q.Item>>(p: ref/P)", "Q.Item is string\n    return", "U is i32", "InvalidConstraint_Kd")]
    [InlineData("<U, Q is Source, P is Show<Q.Item>>(u: ref/U, p: ref/P)", "Q.Item is U\n    let y: i32 = u@follow", "U is i32", "TypeMismatch_Kd")]
    [InlineData("<W is X, X, P is Show<W>, R is Make<X>>(p: ref/P, r: ref/R)", "let y: i32 = r.make()@follow", "U is i32", "")]
    [InlineData("<W, X, P is Show<W>, R is Make<X>>(p: ref/P, r: ref/R)", "let y: i32 = r.make()@follow", "U is i32", "TypeMismatch_Kd")]
    [InlineData("<W is X, X, V, P is Both<W, V>, R is Both<X, V>>(p: ref/P, r: ref/R, v: V) -> V", "return v@move", "U is i32", "")]
    [InlineData("<X, Y, P is Knot<X, Y>, R is Knot<Y, X>>(p: ref/P, r: ref/R)", "return", "U is i32", "")]
    [InlineData("<X, P is Grow<X, X>>(p: ref/P)", "return", "U is i32", "InvalidConstraint_Kd")]
    [InlineData("<V, P is Deeper<Q.Item>, Q is Source>(l: ref/i32, m: ref/i32, v: ref/V, p: ref/P)", "Q.Item is ref{l}/ref{m}/V\n    let y: i32 = v@follow", "U is i32", "")]
    [InlineData("<V, P is Deeper<Q.Item>, Q is Source>(l: ref/i32, v: ref/V, p: ref/P)", "Q.Item is ref{l}/V\n    let y: i32 = v@follow", "U is i32", "TypeMismatch_Kd")]
    [InlineData("<T is Lender, P is Show<T.Lent{a}>>(t: ref/T, a: ref/i32, p: ref/P)", "let y: i32 = t.see()@follow", "U is i32", "")]
    public void ATargetIsThatOfWhatItsTypeIs(string signature, string body, string said, string codes)
        => Assert.Equal(codes, SaidCodes($"contract Show<s/U>\n    {said}\n    func show(self: ref/Self, x: s/U) -> ()\ncontract Make<s/U>\n    s is ref\n    func make(self: ref/Self) -> ref{{self}}/U\n" +
            "contract Both<s/U, V is s/Plain>\n    s is obj or rc\ncontract Knot<s/A, t/B>\n    s is ref\n    A is t/B\ncontract Grow<s/A, X is Option<A>>\n    s is owner or ref\n" +
            "contract Deep<t/B>\n    B is i32\ncontract Deeper<s/U>: Deep<U>\n    s is ref\n" +
            "contract Lender\n    associate Thing\n    associate Lent{origin o} is ref{o}/Self.Thing\n    func see(self: ref/Self) -> ref{self}/Self.Thing\n" +
            $"func f{signature}\n    {body}\n"));

    [Fact]
    public void WhatIsSaidOfATargetExecutes()
    {
        const string Things = "contract Show<s/U>\n    s is ref\n    U is i32\n    func show(self: ref/Self, x: s/U) -> ()\ncontract Named<s/U>\n    s is ref\n    U is Tag\n" +
            "struct Card\n    Self is Tag\n    let n: i32\n    public init(n: i32) => self.n = n\n    public func tag(self: ref/Self) -> i32 => self.n\n" +
            "struct Queue<s/U>\n    Self is Source\n    associate Item is s/U\n    public let first: s/U\n    public init(x: s/U) => self.first = x@move\n" +
            "    public func sum<P is Show<Self.Item>>(self: ref/Self, x: s/U, p: ref/P) -> i32\n        p.show(x)\n        p.show(x)\n        return x@follow + self.first@follow\n" +
            "    public func name<P is Named<Self.Item>>(self: ref/Self, x: s/U, p: ref/P) -> i32\n        return x.tag() * 10 + self.first.tag()\n" +
            "struct Printer {origin a}\n    Self is Show<ref{a}/i32>\n    public init() => ()\n    public func show(self: ref/Self, x: ref{a}/i32) -> () => Console.writeLine(\"\\(x@follow)\")\n" +
            "struct Label {origin a}\n    Self is Named<ref{a}/Card>\n    public init() => ()\n" +
            "func total<s/U, Q is Source, P is Show<Q.Item>>(q: ref/Q, x: s/U, p: ref/P) -> i32\n    Q.Item is s/U\n    p.show(x)\n    return x@follow + 1\n" +
            "func run(a: ref/i32, b: ref/Card) -> ()\n    let q = Queue.init(a)\n    let p = Printer{a}.init()\n    let c = Queue.init(b)\n    let l = Label{b}.init()\n" +
            "    Console.writeLine(\"\\(q.sum(a, p@ref)) \\(total(q@ref, a, p@ref)) \\(c.name(b, l@ref))\")\n";
        ScalarEmissionTest.EmitFixture("TypeIdentitySaidTargets", SaidTargets + Things + "let a: i32 = 7\nlet b = Card.init(3)\nrun(a@ref, b@ref)", "7\n7\n7\n14 8 33\n");
    }

    // The names of `s/U` at the clause, each with the clauses that make it one: what they ask of Q, W and X, and of the Item.
    private static readonly (string Name, string Slots, string Part)[] SaidNames =
    [
        ("s/U", "Q, W, X", string.Empty),
        ("Self.Item", "Q, W, X", string.Empty),
        ("Inner<s/U>.Item", "Q, W, X", string.Empty),
        ("Q.Item", "Q is Source, W, X", "    Q.Item is s/U\n"),
        ("W", "Q, W is s/U, X", string.Empty),
        ("X", "Q, W is s/U, X is W", string.Empty),
        ("Q.Item", "Q is Source, W, X", "    Q.Item is Inner<s/U>.Item\n"),
    ];

    private static string Said(string said, string name, string slots, string part, string body, string other = "")
    {
        const string Inputs = "x: s/U, n: t/N, u: ref/U, v: ref/V, p: ref/P";
        var contract = $"contract Show<s/U, V>\n    s is ref or uniq\n{said}    func show(self: ref/Self, x: s/U) -> ()\n";
        return contract + (name == "Self.Item"
            ? $"struct Queue<s/U>\n    s is ref or uniq\n{(other.Length == 0 ? string.Empty : "    " + other)}    Self is Source\n    associate Item is s/U\n    public init() => ()\n" +
                $"    public func go<V, P is Show<Self.Item, V>>(self: ref/Self, x: s/U, u: ref/U, v: ref/V, p: ref/P) -> ()\n        {body}\n"
            : $"func go<s/U, t/N, {slots}, V, P is Show<{name}, V>>({Inputs}) -> ()\n    s is ref or uniq\n    t is ref or uniq\n{(other.Length == 0 ? string.Empty : "    " + other)}{part}    {body}\n");
    }

    private static string SaidCodes(string source)
        => string.Join(" ", TestDiagnostics.Of(MinimalEmissionTest.Check(SaidTargets + source + "public func main() => ()\n")).Select(static x => x.Code));
}
