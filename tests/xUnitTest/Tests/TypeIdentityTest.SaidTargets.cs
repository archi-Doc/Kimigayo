// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// SPEC 8.1.1, 8.2.3, 8.3.2 (PLAN G4291): what a Contract says of a pair's target is said of the target of the Type that its argument names, whatever the name: a projection
// that a binding selects is normalized before the split, and `Show<W>` is `Show<s/U>` where a clause makes `W` one with `s/U`.
public partial class TypeIdentityTest
{
    private const string SaidTargets = "contract Source\n    associate Item\ncontract Tag\n    func tag(self: ref/Self) -> i32\nstruct Plain\n    public init() => ()\n" +
        "struct Inner<s/U>\n    Self is Source\n    associate Item is s/U\n    public init() => ()\nstruct Ask\n    public func tagged<T>(x: ref/T) -> ()\n        T is Tag\n        return\n" +
        "    public func whole<T>(x: ref/T) -> ()\n        T is i32\n        return\n    public func same<T>(a: ref/T, b: ref/T) -> ()\n        return\n";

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
        foreach (var (name, clauses) in SaidNames)
        {
            foreach (var body in new[] { "return", use })
            {
                var source = Said(said, name, clauses, body);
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
        foreach (var (name, clauses) in SaidNames)
        {
            var none = Said(string.Empty, name, clauses, use);
            Assert.Equal((none, code), (none, SaidCodes(none)));
            if (name != "Self.Item")
            {
                var apart = Said($"    {said}\n", name.Replace("s/U", "t/N", StringComparison.Ordinal), clauses.Replace("s/U", "t/N", StringComparison.Ordinal), use);
                Assert.Equal((apart, code), (apart, SaidCodes(apart)));
            }

            if (other is not null)
            {
                var both = Said($"    {said}\n", name, clauses, "return", $"{other}\n");
                Assert.Equal((both, "InvalidConstraint_Kd"), (both, SaidCodes(both)));
            }
        }
    }

    // SPEC 8.1.1: the target of a written layer is its referent, that of a value Type the Type itself; two names of one Type have one target and one head, and a Type that a
    // clause builds over its own target is infinite where it is a value (8.2.3, Cycles).
    [Theory]
    [InlineData("<U, Q, P>(l: ref/U, u: ref/U, p: ref/P)", "Q is Source\n    Q.Item is ref{l}/U\n    P is Show<Q.Item>\n    let y: i32 = u@follow", "U is i32", "")]
    [InlineData("<U, Q, P>(u: ref/U, p: ref/P)", "Q is Source\n    Q.Item is raw/U\n    P is Show<Q.Item>\n    let y: i32 = u@follow", "U is i32", "")]
    [InlineData("<Q, P>(p: ref/P)", "Q is Source\n    Q.Item is i32\n    P is Show<Q.Item>\n    return", "U is i32", "")]
    [InlineData("<Q, P>(p: ref/P)", "Q is Source\n    Q.Item is string\n    P is Show<Q.Item>\n    return", "U is i32", "InvalidConstraint_Kd")]
    [InlineData("<U, Q, P>(u: ref/U, p: ref/P)", "Q is Source\n    Q.Item is U\n    P is Show<Q.Item>\n    let y: i32 = u@follow", "U is i32", "TypeMismatch_Kd")]
    [InlineData("<W, X, P, R>(p: ref/P, r: ref/R)", "W is X\n    P is Show<W>\n    R is Make<X>\n    let y: i32 = r.make()@follow", "U is i32", "")]
    [InlineData("<W, X, P, R>(p: ref/P, r: ref/R)", "P is Show<W>\n    R is Make<X>\n    let y: i32 = r.make()@follow", "U is i32", "TypeMismatch_Kd")]
    [InlineData("<W, X, V, P, R>(p: ref/P, r: ref/R, v: V) -> V", "W is X\n    P is Both<W, V>\n    R is Both<X, V>\n    return v@move", "U is i32", "")]
    [InlineData("<X, Y, P, R>(p: ref/P, r: ref/R)", "P is Knot<X, Y>\n    R is Knot<Y, X>\n    return", "U is i32", "")]
    [InlineData("<X, P>(p: ref/P)", "P is Grow<X, X>\n    return", "U is i32", "InvalidConstraint_Kd")]
    [InlineData("<V, P, Q>(l: ref/i32, m: ref/i32, v: ref/V, p: ref/P)", "Q is Source\n    Q.Item is ref{l}/ref{m}/V\n    P is Deeper<Q.Item>\n    let y: i32 = v@follow", "U is i32", "")]
    [InlineData("<V, P, Q>(l: ref/i32, v: ref/V, p: ref/P)", "Q is Source\n    Q.Item is ref{l}/V\n    P is Deeper<Q.Item>\n    let y: i32 = v@follow", "U is i32", "TypeMismatch_Kd")]
    [InlineData("<T, P>(t: ref/T, a: ref/i32, p: ref/P)", "T is Lender\n    P is Show<T.Lent{a}>\n    let y: i32 = t.see()@follow", "U is i32", "")]
    public void ATargetIsThatOfWhatItsTypeIs(string signature, string body, string said, string codes)
        => Assert.Equal(codes, SaidCodes($"contract Show<s/U>\n    {said}\n    func show(self: ref/Self, x: s/U) -> ()\ncontract Make<s/U>\n    s is ref\n    func make(self: ref/Self) -> ref{{self}}/U\n" +
            "contract Both<s/U, V>\n    s is obj or rc\n    V is s/Plain\ncontract Knot<s/A, t/B>\n    s is ref\n    A is t/B\ncontract Grow<s/A, X>\n    s is owner or ref\n    X is Option<A>\n" +
            "contract Deep<t/B>\n    B is i32\ncontract Deeper<s/U>: Deep<U>\n    s is ref\n" +
            "contract Lender\n    associate Thing\n    associate Lent{origin o} is ref{o}/Self.Thing\n    func see(self: ref/Self) -> ref{self}/Self.Thing\n" +
            $"func f{signature}\n    {body}\n"));

    [Fact]
    public void WhatIsSaidOfATargetExecutes()
    {
        const string Things = "contract Show<s/U>\n    s is ref\n    U is i32\n    func show(self: ref/Self, x: s/U) -> ()\ncontract Named<s/U>\n    s is ref\n    U is Tag\n" +
            "struct Card\n    Self is Tag\n    let n: i32\n    public init(n: i32) => self.n = n\n    public func tag(self: ref/Self) -> i32 => self.n\n" +
            "struct Queue<s/U>\n    Self is Source\n    associate Item is s/U\n    public let first: s/U\n    public init(x: s/U) => self.first = x@move\n" +
            "    public func sum<P>(self: ref/Self, x: s/U, p: ref/P) -> i32\n        P is Show<Self.Item>\n        p.show(x)\n        p.show(x)\n        return x@follow + self.first@follow\n" +
            "    public func name<P>(self: ref/Self, x: s/U, p: ref/P) -> i32\n        P is Named<Self.Item>\n        return x.tag() * 10 + self.first.tag()\n" +
            "struct Printer {origin a}\n    Self is Show<ref{a}/i32>\n    public init() => ()\n    public func show(self: ref/Self, x: ref{a}/i32) -> () => Console.writeLine(\"\\(x@follow)\")\n" +
            "struct Label {origin a}\n    Self is Named<ref{a}/Card>\n    public init() => ()\n" +
            "func total<s/U, Q, P>(q: ref/Q, x: s/U, p: ref/P) -> i32\n    Q is Source\n    Q.Item is s/U\n    P is Show<Q.Item>\n    p.show(x)\n    return x@follow + 1\n" +
            "func run(a: ref/i32, b: ref/Card) -> ()\n    let q = Queue.init(a)\n    let p = Printer{a}.init()\n    let c = Queue.init(b)\n    let l = Label{b}.init()\n" +
            "    Console.writeLine(\"\\(q.sum(a, p@ref)) \\(total(q@ref, a, p@ref)) \\(c.name(b, l@ref))\")\n";
        ScalarEmissionTest.EmitFixture("TypeIdentitySaidTargets", SaidTargets + Things + "let a: i32 = 7\nlet b = Card.init(3)\nrun(a@ref, b@ref)", "7\n7\n7\n14 8 33\n");
    }

    // The names of `s/U` at the clause, each with the clauses that make it one.
    private static readonly (string Name, string Clauses)[] SaidNames =
    [
        ("s/U", string.Empty),
        ("Self.Item", string.Empty),
        ("Inner<s/U>.Item", string.Empty),
        ("Q.Item", "Q is Source\n    Q.Item is s/U\n"),
        ("W", "W is s/U\n"),
        ("X", "X is W\n    W is s/U\n"),
        ("Q.Item", "Q is Source\n    Q.Item is Inner<s/U>.Item\n"),
    ];

    private static string Said(string said, string name, string clauses, string body, string other = "")
    {
        const string Slots = "s/U, t/N, Q, W, X, V, P";
        const string Inputs = "x: s/U, n: t/N, u: ref/U, v: ref/V, p: ref/P";
        var contract = $"contract Show<s/U, V>\n    s is ref or uniq\n{said}    func show(self: ref/Self, x: s/U) -> ()\n";
        return contract + (name == "Self.Item"
            ? $"struct Queue<s/U>\n    s is ref or uniq\n{(other.Length == 0 ? string.Empty : "    " + other)}    Self is Source\n    associate Item is s/U\n    public init() => ()\n" +
                $"    public func go<V, P>(self: ref/Self, x: s/U, u: ref/U, v: ref/V, p: ref/P) -> ()\n        P is Show<Self.Item, V>\n        {body}\n"
            : $"func go<{Slots}>({Inputs}) -> ()\n    s is ref or uniq\n    t is ref or uniq\n{(other.Length == 0 ? string.Empty : "    " + other)}{(clauses.Length == 0 ? string.Empty : "    " + clauses)}    P is Show<{name}, V>\n    {body}\n");
    }

    private static string SaidCodes(string source)
        => string.Join(" ", TestDiagnostics.Of(MinimalEmissionTest.Check(SaidTargets + source + "public func main() => ()\n")).Select(static x => x.Code));
}
